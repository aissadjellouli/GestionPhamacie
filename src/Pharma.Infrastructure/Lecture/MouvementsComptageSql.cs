using Npgsql;
using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Mouvements de stock notés pendant le comptage (table ligne_inventaire_mouvement, déclencheur du script 234). Sans le script 234 :
/// aucune question.
/// </summary>
public sealed class MouvementsComptageSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null)
    : IMouvementsComptage
{
    /// <summary>
    /// Boîtes du mouvement scannées à cet inventaire et comptées : sortie, scannées avant le mouvement ; entrée, scannées après.
    /// Mouvements retenus : avant le dernier compte de la ligne (ceux d'après sont déjà dans le stock théorique relu à ce compte).
    /// </summary>
    internal const string Notes = """
        FROM ligne_inventaire_mouvement m
        JOIN ligne_inventaire li ON li.id = m.ligne_id
        CROSS JOIN LATERAL (
            SELECT count(*)::int AS n FROM boite_evenement e
            WHERE e.boite_id = ANY (m.boites) AND e.type = 'inventaire' AND e.inventaire_id = li.inventaire_id
              AND CASE WHEN m.quantite < 0 THEN e.cree_le < m.le ELSE e.cree_le > m.le END) sc
        """;

    internal const string Filtre = "WHERE li.inventaire_id = $1 AND li.compte IS NOT NULL AND m.le < li.compte_le";

    /// <summary>Réponse automatique : toutes les boîtes du mouvement sont identifiées.</summary>
    internal const string Identifiees = "cardinality(m.boites) = abs(m.quantite)";
    internal const string ReponseAuto = "CASE WHEN sc.n = 0 THEN 'non_comptees' WHEN sc.n = abs(m.quantite) THEN 'comptees' ELSE 'en_partie' END";

    internal static async Task<bool> PresentAsync(NpgsqlConnection cx, NpgsqlTransaction? tx, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT to_regclass('public.ligne_inventaire_mouvement') IS NOT NULL", cx, tx);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Script 238 passé : lots ouverts (saisie à la main) notés.</summary>
    internal static async Task<bool> OuverturePresenteAsync(NpgsqlConnection cx, NpgsqlTransaction? tx, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT to_regclass('public.ligne_inventaire_ouverture') IS NOT NULL", cx, tx);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>
    /// Employés dont la réponse est attendue (décision du titulaire du 2026-12-12) : ceux qui ont compté la ligne et l'avaient ouverte ou
    /// comptée avant le mouvement ; s'il n'y en a aucun, tous ceux qui ont compté la ligne. JSON [{id, nom}] trié par nom.
    /// </summary>
    private const string OuvertAvant = """
         OR EXISTS (SELECT 1 FROM ligne_inventaire_ouverture o WHERE o.ligne_id = c.ligne_id AND o.utilisateur_id = c.utilisateur_id AND o.ouvert_le < m.le)
        """;

    private static string AttenduDe(bool ouverture) => $"""
        coalesce(
            (SELECT jsonb_agg(jsonb_build_object('id', u.id, 'nom', u.nom_complet) ORDER BY u.nom_complet, u.id)
             FROM ligne_inventaire_compte c JOIN utilisateur u ON u.id = c.utilisateur_id
             WHERE c.ligne_id = m.ligne_id AND (c.compte_le < m.le {(ouverture ? OuvertAvant : "")})),
            (SELECT jsonb_agg(jsonb_build_object('id', u.id, 'nom', u.nom_complet) ORDER BY u.nom_complet, u.id)
             FROM ligne_inventaire_compte c JOIN utilisateur u ON u.id = c.utilisateur_id WHERE c.ligne_id = m.ligne_id),
            '[]'::jsonb)::text
        """;

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    private sealed record Attendu(long Id, string Nom);
    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<MouvementPendantComptage>> ListerAsync(long inventaireId, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        if (!await PresentAsync(cx, null, ct)) return [];
        var ouverture = await OuverturePresenteAsync(cx, null, ct);
        await using var cmd = new NpgsqlCommand($"""
            SELECT m.id, m.ligne_id, l.produit_id, p.nom_commercial, l.numero_lot, m.quantite, m.types,
                   to_char(m.le AT TIME ZONE COALESCE((SELECT fuseau FROM parametre_fiscal WHERE id = 1), 'Africa/Algiers'), 'HH24:MI'),
                   CASE WHEN m.reponse IS NULL AND {Identifiees} THEN {ReponseAuto} ELSE m.reponse END,
                   CASE WHEN m.reponse IS NULL AND {Identifiees} THEN sc.n ELSE m.comptees END,
                   m.automatique OR (m.reponse IS NULL AND {Identifiees}),
                   {AttenduDe(ouverture)}
            {Notes}
            JOIN lot l ON l.id = li.lot_id
            JOIN produit p ON p.id = l.produit_id
            {Filtre}
            ORDER BY m.le, m.id
            """, cx);
        cmd.Parameters.AddWithValue(inventaireId);
        var liste = new List<MouvementPendantComptage>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new MouvementPendantComptage(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetString(4), r.GetInt32(5),
                r.GetFieldValue<string[]>(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.IsDBNull(9) ? null : r.GetInt32(9),
                r.GetBoolean(10),
                (System.Text.Json.JsonSerializer.Deserialize<List<Attendu>>(r.GetString(11), Json) ?? []).Select(a => new EmployeInventaire(a.Id, a.Nom)).ToList()));
        return liste;
    }

    public async Task NoterOuvertureAsync(long ligneId, long utilisateurId, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        if (!await OuverturePresenteAsync(cx, null, ct)) return;
        // Première ouverture gardée (heure à partir de laquelle les mouvements du lot sont notés) ; inventaire en cours seulement
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO ligne_inventaire_ouverture (ligne_id, utilisateur_id)
            SELECT li.id, $2 FROM ligne_inventaire li JOIN inventaire i ON i.id = li.inventaire_id WHERE li.id = $1 AND i.statut = 'en_cours'
            ON CONFLICT (ligne_id, utilisateur_id) DO NOTHING
            """, cx);
        cmd.Parameters.AddWithValue(ligneId);
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RepondreAsync(long inventaireId, long mouvementId, string reponse, int comptees, long utilisateurId,
        JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Inventaire partagé (la clôture, qui le prend FOR UPDATE, attend) ; question encore en attente de cet inventaire
        await using (var inv = new NpgsqlCommand("SELECT 1 FROM inventaire WHERE id = $1 AND statut = 'en_cours' FOR SHARE", cx, tx))
        {
            inv.Parameters.AddWithValue(inventaireId);
            if (await inv.ExecuteScalarAsync(ct) is null) throw new RegleMetierException("Cet inventaire est terminé.");
        }
        await using (var cmd = new NpgsqlCommand("""
            UPDATE ligne_inventaire_mouvement m SET reponse = $3, comptees = $4, repondu_par = $5, repondu_le = now()
            WHERE m.id = $2 AND m.reponse IS NULL
              AND m.ligne_id IN (SELECT id FROM ligne_inventaire WHERE inventaire_id = $1)
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(inventaireId);
            cmd.Parameters.AddWithValue(mouvementId);
            cmd.Parameters.AddWithValue(reponse);
            cmd.Parameters.AddWithValue(comptees);
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) throw new RegleMetierException("Cette question a déjà sa réponse.");
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Clôture, sous les verrous de l'inventaire et de ses lots (relecture du 2026-12-11) : refus s'il reste une question sans réponse
    /// (mouvement arrivé après la lecture qui a autorisé la clôture) ou si la correction d'une ligne n'est plus celle qui a servi à
    /// calculer son écart. <paramref name="corrections"/> : correction utilisée pour chaque ligne (écart − (compte − stock relu)).
    /// </summary>
    internal static async Task VerifierSousVerrouAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long inventaireId,
        IReadOnlyDictionary<long, int> corrections, CancellationToken ct)
    {
        if (!await PresentAsync(cx, tx, ct)) return;
        var relues = new Dictionary<long, int>();
        var enAttente = 0;
        await using (var cmd = new NpgsqlCommand($"""
            SELECT m.ligne_id,
                   count(*) FILTER (WHERE m.reponse IS NULL AND NOT ({Identifiees}))::int,
                   coalesce(sum(CASE WHEN m.reponse IS NULL AND NOT ({Identifiees})
                                     THEN 0
                                     WHEN m.quantite < 0 THEN -(CASE WHEN m.reponse IS NULL THEN sc.n ELSE m.comptees END)
                                     ELSE m.quantite - (CASE WHEN m.reponse IS NULL THEN sc.n ELSE m.comptees END) END), 0)::int
            {Notes}
            {Filtre}
            GROUP BY m.ligne_id
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(inventaireId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) { enAttente += r.GetInt32(1); relues[r.GetInt64(0)] = r.GetInt32(2); }
        }
        if (enAttente > 0)
            throw new RegleMetierException($"{enAttente} question(s) sur des boîtes vendues ou entrées pendant le comptage attendent votre réponse.",
                RegleMouvementsComptage.ChampQuestions);
        // Lignes qui ont des mouvements retenus : un mouvement arrivé après le calcul des écarts y figure forcément
        foreach (var (ligne, correction) in relues)
            if (corrections.TryGetValue(ligne, out var utilisee) && utilisee != correction)
                throw new RegleMetierException("Un mouvement de stock est arrivé pendant la clôture : rouvrez l’inventaire et terminez-le à nouveau.");
    }

    /// <summary>Clôture : les réponses automatiques (boîtes toutes identifiées) sont figées, dans la transaction de la clôture.</summary>
    internal static async Task FigerAutomatiquesAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long inventaireId, CancellationToken ct)
    {
        if (!await PresentAsync(cx, tx, ct)) return;
        await using var cmd = new NpgsqlCommand($"""
            UPDATE ligne_inventaire_mouvement u SET reponse = x.reponse, comptees = x.n, automatique = true, repondu_le = now()
            FROM (SELECT m.id, {ReponseAuto} AS reponse, sc.n {Notes} {Filtre} AND m.reponse IS NULL AND {Identifiees}) x
            WHERE u.id = x.id
            """, cx, tx);
        cmd.Parameters.AddWithValue(inventaireId);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
