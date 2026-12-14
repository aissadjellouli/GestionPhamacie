using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Patients.Qarib;

/// <summary>
/// Tracodex Qarib, étape « Ordonnance et réservation » (script 212) : réglage et accord (patient_reglage, copiée au central), clé publique
/// (patient_cle, copiée au central ; la clé privée n'est jamais en base), enveloppes reçues (patient_ordonnance_locale : jamais synchronisée, hors
/// sauvegardes) et journal des ouvertures (patient_ordonnance_ouverture, en ajout seul). Chaque écriture porte son entrée du journal des actions dans
/// la même transaction.
/// </summary>
public sealed class QaribSql(NpgsqlDataSource db, ILogger<QaribSql>? log = null) : IQaribDepot
{
    // ---- Réglage et accord ----
    public async Task<ReglageQarib> LireReglageAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT p.active, p.delai_retrait_minutes, p.reserve_boites, p.accord, p.charte_version, p.accord_le, u.nom_complet, p.retrait_le
            FROM patient_reglage p LEFT JOIN utilisateur u ON u.id = p.accord_par WHERE p.id = 1
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return ReglageQarib.Vide;
        return new ReglageQarib(r.GetBoolean(0), r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2), r.GetBoolean(3), r.IsDBNull(4) ? null : r.GetInt32(4),
            Date(r, 5), r.IsDBNull(6) ? null : r.GetString(6), Date(r, 7));
    }

    public async Task EnregistrerReglageAsync(bool active, int delaiRetraitMinutes, int? reserveBoites, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Une ligne inchangée n'est pas réécrite (la synchronisation n'envoie rien de plus). La base refuse « actif » sans accord (ck_patient_reglage_active) :
        // mise à jour d'abord (les contrôles d'une insertion s'appliquent avant la résolution d'un conflit), création de la ligne si elle n'existe pas encore
        bool existe;
        await using (var maj = new NpgsqlCommand("""
            UPDATE patient_reglage SET active = $1, delai_retrait_minutes = $2, reserve_boites = $3, modifie_le = now(), modifie_par = $4
            WHERE id = 1
              AND (active, delai_retrait_minutes, reserve_boites) IS DISTINCT FROM ($1, $2, $3::integer)
            RETURNING 1
            """, cx, tx))
        {
            maj.Parameters.AddWithValue(active);
            maj.Parameters.AddWithValue(delaiRetraitMinutes);
            maj.Parameters.Add(new NpgsqlParameter { Value = (object?)reserveBoites ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            maj.Parameters.AddWithValue(utilisateurId);
            existe = await maj.ExecuteScalarAsync(ct) is not null;
        }
        if (!existe)
        {
            await using var cree = new NpgsqlCommand("""
                INSERT INTO patient_reglage (id, active, delai_retrait_minutes, reserve_boites, modifie_par)
                SELECT 1, $1, $2, $3::integer, $4 WHERE NOT EXISTS (SELECT 1 FROM patient_reglage WHERE id = 1)
                """, cx, tx);
            cree.Parameters.AddWithValue(active);
            cree.Parameters.AddWithValue(delaiRetraitMinutes);
            cree.Parameters.Add(new NpgsqlParameter { Value = (object?)reserveBoites ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            cree.Parameters.AddWithValue(utilisateurId);
            await cree.ExecuteNonQueryAsync(ct);
        }
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, ct);
        await tx.CommitAsync(ct);
    }

    public async Task EnregistrerAccordAsync(int charteVersion, string charteEmpreinte, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Titulaire contrôlé aussi par la base (trg_patient_reglage_accord, erreur P0001) ; accord complet exigé (ck_patient_reglage_accord)
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO patient_reglage (id, accord, charte_version, charte_empreinte, accord_le, accord_par, modifie_par)
            VALUES (1, true, $1, $2, now(), $3, $3)
            ON CONFLICT (id) DO UPDATE SET accord = true, charte_version = EXCLUDED.charte_version, charte_empreinte = EXCLUDED.charte_empreinte,
                accord_le = now(), accord_par = EXCLUDED.accord_par, modifie_le = now(), modifie_par = EXCLUDED.modifie_par
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(charteVersion);
            cmd.Parameters.AddWithValue(charteEmpreinte);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, ct);
        await tx.CommitAsync(ct);
    }

    public async Task<bool> RetirerAccordAsync(long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE patient_reglage SET accord = false, active = false, retrait_le = now(), modifie_le = now(), modifie_par = $1 WHERE id = 1 AND accord
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            {
                await tx.RollbackAsync(ct);
                return false;
            }
        }
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    // ---- Clé publique ----
    public async Task<CleQarib?> LireCleEnServiceAsync(CancellationToken ct = default) =>
        (await ListerClesAsync(ct)).FirstOrDefault(c => c.RetireeLeUtc is null);

    public async Task<IReadOnlyList<CleQarib>> ListerClesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT cle_id, cle_publique, version, cree_le, retiree_le FROM patient_cle ORDER BY version DESC");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<CleQarib>();
        while (await r.ReadAsync(ct))
            liste.Add(new CleQarib(r.GetString(0), r.GetString(1), r.GetInt32(2), DateTime.SpecifyKind(r.GetDateTime(3), DateTimeKind.Utc), Date(r, 4)));
        return liste;
    }

    public async Task EnregistrerCleAsync(string cleId, string clePublique, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var retire = new NpgsqlCommand("UPDATE patient_cle SET retiree_le = now() WHERE retiree_le IS NULL", cx, tx))
            await retire.ExecuteNonQueryAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO patient_cle (cle_id, cle_publique, version, cree_par)
            VALUES ($1, $2, COALESCE((SELECT max(version) FROM patient_cle), 0) + 1, $3)
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(cleId);
            cmd.Parameters.AddWithValue(clePublique);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, ct);
        await tx.CommitAsync(ct);
    }

    public async Task<int> CompterEnveloppesAsync(string cleId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT count(*)::int FROM patient_ordonnance_locale WHERE cle_id = $1 AND enveloppe IS NOT NULL");
        cmd.Parameters.AddWithValue(cleId);
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ---- Ordonnances reçues ----
    public async Task<bool> RecevoirAsync(DemandeRecue d, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO patient_ordonnance_locale (dossier_id, rang_choix, cle_id, pseudonyme, prenom, enveloppe, enveloppe_empreinte, taille_octets, recu_le, efface_avant, echeance_reponse)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
            ON CONFLICT (dossier_id) DO NOTHING
            """, cx, tx);
        cmd.Parameters.AddWithValue(d.DossierId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (short)d.RangChoix, NpgsqlDbType = NpgsqlDbType.Smallint });
        cmd.Parameters.AddWithValue(d.CleId);
        cmd.Parameters.AddWithValue(d.Pseudonyme);
        cmd.Parameters.AddWithValue(d.Prenom);
        cmd.Parameters.Add(new NpgsqlParameter { Value = d.Enveloppe, NpgsqlDbType = NpgsqlDbType.Bytea });
        cmd.Parameters.AddWithValue(d.EmpreinteHex);
        cmd.Parameters.AddWithValue(d.Enveloppe.Length);
        cmd.Parameters.Add(new NpgsqlParameter { Value = Utc(d.RecueLeUtc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(new NpgsqlParameter { Value = Utc(d.EffacerAvantUtc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(new NpgsqlParameter { Value = d.EcheanceReponseUtc is { } e ? Utc(e) : DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        var inseree = await cmd.ExecuteNonQueryAsync(ct) == 1;
        // Statistiques (script 217) : une seule fois par dossier (un rejeu après accusé perdu n'insère rien)
        if (inseree) await JournalQaribSql.NoterAsync(cx, tx, log, d.DossierId, null, "recue", null, null, null, null, null, ct);
        await tx.CommitAsync(ct);
        return inseree;
    }

    private const string ColonnesDemande = """
        o.dossier_id, o.rang_choix, o.pseudonyme, o.prenom, o.etat, o.recu_le, o.echeance_reponse, o.efface_avant, u.nom_complet, o.prise_jusqua, o.jugement, o.motif_refus, o.pris_par
        """;

    public async Task<Page<DemandeQarib>> ListerAsync(string? etat, DemandePage page, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        int total;
        await using (var c = new NpgsqlCommand("SELECT count(*)::int FROM patient_ordonnance_locale WHERE $1::text IS NULL OR etat = $1", cx))
        {
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)etat ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            total = (int)(await c.ExecuteScalarAsync(ct))!;
        }
        var lignes = new List<DemandeQarib>();
        await using (var cmd = new NpgsqlCommand($"""
            SELECT {ColonnesDemande} FROM patient_ordonnance_locale o LEFT JOIN utilisateur u ON u.id = o.pris_par
            WHERE $1::text IS NULL OR o.etat = $1
            ORDER BY o.recu_le DESC, o.id DESC LIMIT $2 OFFSET $3
            """, cx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)etat ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(page.Taille);
            cmd.Parameters.AddWithValue(page.Decalage);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) lignes.Add(Lire(r));
        }
        return new Page<DemandeQarib>(lignes, total, page.Page, page.Taille);
    }

    public async Task<DemandeQarib?> LireAsync(string dossierId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT {ColonnesDemande} FROM patient_ordonnance_locale o LEFT JOIN utilisateur u ON u.id = o.pris_par WHERE o.dossier_id = $1
            """);
        cmd.Parameters.AddWithValue(dossierId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lire(r) : null;
    }

    public async Task<(byte[] Enveloppe, string CleId)?> LireEnveloppeAsync(string dossierId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT enveloppe, cle_id FROM patient_ordonnance_locale WHERE dossier_id = $1 AND enveloppe IS NOT NULL");
        cmd.Parameters.AddWithValue(dossierId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetFieldValue<byte[]>(0), r.GetString(1)) : null;
    }

    public async Task<ResultatPrise> PrendreAsync(string dossierId, long utilisateurId, int minutes, DateTime maintenantUtc, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Libre, déjà pris par cet employé, ou prise d'un autre échue ; l'état « jugee_conforme » ne se reprend pas
        await using (var cmd = new NpgsqlCommand("""
            UPDATE patient_ordonnance_locale SET pris_par = $2, pris_le = CASE WHEN pris_par = $2 THEN pris_le ELSE $3 END, prise_jusqua = $3 + make_interval(mins => $4),
                   etat = 'prise'
            WHERE dossier_id = $1 AND enveloppe IS NOT NULL AND etat IN ('a_juger', 'prise')
              AND (pris_par IS NULL OR pris_par = $2 OR prise_jusqua <= $3)
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(dossierId);
            cmd.Parameters.AddWithValue(utilisateurId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = Utc(maintenantUtc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
            cmd.Parameters.AddWithValue(minutes);
            if (await cmd.ExecuteNonQueryAsync(ct) == 1)
            {
                await tx.CommitAsync(ct);
                return new ResultatPrise(true, null, Utc(maintenantUtc).AddMinutes(minutes));
            }
        }
        await tx.RollbackAsync(ct);
        var d = await LireAsync(dossierId, ct);
        return new ResultatPrise(false, d?.PrisParNom, d?.PriseJusquaUtc);
    }

    public async Task<bool> RelacherAsync(string dossierId, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE patient_ordonnance_locale SET pris_par = NULL, pris_le = NULL, prise_jusqua = NULL, etat = 'a_juger'
            WHERE dossier_id = $1 AND pris_par = $2 AND etat = 'prise' AND enveloppe IS NOT NULL
            """);
        cmd.Parameters.AddWithValue(dossierId);
        cmd.Parameters.AddWithValue(utilisateurId);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> PriseParAsync(string dossierId, long utilisateurId, DateTime maintenantUtc, CancellationToken ct = default)
    {
        // État « prise » exigé : la retenue d'un refus à la réception (état resté « à juger ») ne donne jamais accès à la photo
        await using var cmd = db.CreateCommand("""
            SELECT 1 FROM patient_ordonnance_locale
            WHERE dossier_id = $1 AND pris_par = $2 AND etat = 'prise' AND prise_jusqua > $3 AND enveloppe IS NOT NULL
            """);
        cmd.Parameters.AddWithValue(dossierId);
        cmd.Parameters.AddWithValue(utilisateurId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = Utc(maintenantUtc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    public async Task EcrireOuvertureAsync(string dossierId, long utilisateurId, string? poste, string action, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("INSERT INTO patient_ordonnance_ouverture (dossier_id, utilisateur_id, poste, action) VALUES ($1, $2, $3, $4)");
        cmd.Parameters.AddWithValue(dossierId);
        cmd.Parameters.AddWithValue(utilisateurId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)poste ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(action);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> MarquerConformeAsync(string dossierId, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE patient_ordonnance_locale SET etat = 'jugee_conforme', jugement = 'conforme', juge_le = now(), juge_par = $2,
                   pris_par = NULL, pris_le = NULL, prise_jusqua = NULL
            WHERE dossier_id = $1 AND etat = 'prise' AND pris_par = $2 AND enveloppe IS NOT NULL
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(dossierId);
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) != 1)
            {
                await tx.RollbackAsync(ct);
                return false;
            }
        }
        await EcrireOuvertureAsync(cx, tx, dossierId, utilisateurId, "jugement", ct);
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, ct);
        await JournalQaribSql.NoterAsync(cx, tx, log, dossierId, null, "conforme", null, "employe", utilisateurId, null, null, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> RefuserAsync(string dossierId, long utilisateurId, string motif, JournalDansTransaction journal, CancellationToken ct = default, bool parSignalement = false)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Jugement et motif gardés, photo effacée dans la même instruction
        await using (var cmd = new NpgsqlCommand("""
            UPDATE patient_ordonnance_locale SET enveloppe = NULL, etat = 'effacee', efface_le = now(), jugement = 'non_conforme', motif_refus = $3, juge_le = now(), juge_par = $2,
                   pris_par = NULL, pris_le = NULL, prise_jusqua = NULL
            WHERE dossier_id = $1 AND etat IN ('prise', 'a_juger') AND enveloppe IS NOT NULL
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(dossierId);
            cmd.Parameters.AddWithValue(utilisateurId);
            cmd.Parameters.AddWithValue(motif);
            if (await cmd.ExecuteNonQueryAsync(ct) != 1)
            {
                await tx.RollbackAsync(ct);
                return false;
            }
        }
        await EcrireOuvertureAsync(cx, tx, dossierId, utilisateurId, "jugement", ct);
        await EcrireOuvertureAsync(cx, tx, dossierId, utilisateurId, "effacement", ct);
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, ct);
        // Statistiques (script 217) : un signalement s'écrit « signalee » seul, un refus « non_conforme » avec son motif de liste
        await JournalQaribSql.NoterAsync(cx, tx, log, dossierId, null, parSignalement ? "signalee" : "non_conforme", parSignalement ? null : motif, "employe", utilisateurId, null, null, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> EffacerAsync(string dossierId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT patient_ordonnance_effacer($1)");
        cmd.Parameters.AddWithValue(dossierId);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<int> PurgerAsync(DateTime maintenantUtc, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT patient_ordonnance_purger($1)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = Utc(maintenantUtc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<(int Enveloppes, int Lignes)> PurgerDetailAsync(DateTime maintenantUtc, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT enveloppes, lignes FROM patient_ordonnance_purger_detail($1)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = Utc(maintenantUtc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetInt32(0), r.GetInt32(1));
    }

    public async Task<IReadOnlyList<RefusInterrompuQarib>> LibererRefusEchusAsync(DateTime maintenantUtc, string actionJournal, CancellationToken ct = default)
    {
        // Une retenue de refus = état « a_juger » avec une prise (une vraie prise passe l'état à « prise »). FOR UPDATE + recontrôle : deux postes qui passent en
        // même temps ne libèrent jamais la même ligne, donc une seule alerte. L'échéance est comparée à l'horloge de la BASE, celle qui a posé la
        // retenue (now() + 10 minutes) : un serveur d'API en avance ne libère plus une retenue en cours. maintenantUtc ne sert qu'aux doublures de tests.
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var liberees = new List<RefusInterrompuQarib>();
        await using (var cmd = new NpgsqlCommand("""
            WITH echues AS (
                SELECT id, pris_par FROM patient_ordonnance_locale
                WHERE etat = 'a_juger' AND enveloppe IS NOT NULL AND pris_par IS NOT NULL AND prise_jusqua <= now()
                FOR UPDATE)
            UPDATE patient_ordonnance_locale o SET pris_par = NULL, pris_le = NULL, prise_jusqua = NULL
            FROM echues e WHERE o.id = e.id
            RETURNING o.dossier_id, e.pris_par
            """, cx, tx))
        {
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) liberees.Add(new RefusInterrompuQarib(r.GetString(0), r.GetInt64(1)));
        }
        // Journal dans la même transaction : pas de libération sans trace, pas de trace sans libération
        foreach (var l in liberees)
            await Securite.JournalSql.EcrireAsync(cx, tx, l.UtilisateurId, actionJournal, "patient_ordonnance_locale", null,
                new Dictionary<string, object?> { ["dossier"] = l.DossierId }, null, ct);
        await tx.CommitAsync(ct);
        return liberees;
    }

    // ---- Utilitaires ----
    private static async Task EcrireOuvertureAsync(NpgsqlConnection cx, NpgsqlTransaction tx, string dossierId, long utilisateurId, string action, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("INSERT INTO patient_ordonnance_ouverture (dossier_id, utilisateur_id, action) VALUES ($1, $2, $3)", cx, tx);
        cmd.Parameters.AddWithValue(dossierId);
        cmd.Parameters.AddWithValue(utilisateurId);
        cmd.Parameters.AddWithValue(action);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static Task EcrireJournalAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long utilisateurId, JournalDansTransaction j, CancellationToken ct) =>
        Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, j.Action, j.TableCible, j.EnregistrementId, j.Details, j.PermissionCode, ct);

    private static DemandeQarib Lire(NpgsqlDataReader r) => new(r.GetString(0), r.GetInt16(1), r.GetString(2), r.GetString(3), r.GetString(4), Utc(r.GetDateTime(5)),
        Date(r, 6), Utc(r.GetDateTime(7)), r.IsDBNull(8) ? null : r.GetString(8), Date(r, 9), r.IsDBNull(10) ? null : r.GetString(10), r.IsDBNull(11) ? null : r.GetString(11),
        r.IsDBNull(12) ? null : r.GetInt64(12));

    private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static DateTime? Date(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : Utc(r.GetDateTime(i));
}

/// <summary>Classement des produits désignés (colonnes <c>produit.classe</c> et <c>produit.sensible</c> du catalogue) : contrôle psychotrope ou sensible.</summary>
public sealed class ClasseProduitsQaribSql(NpgsqlDataSource db) : IClasseProduitsQarib
{
    public async Task<IReadOnlyList<ClasseProduitQarib>> LireAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT id, nom_commercial, classe, sensible FROM produit WHERE id = ANY($1)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = produitIds.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<ClasseProduitQarib>();
        while (await r.ReadAsync(ct)) liste.Add(new ClasseProduitQarib(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetBoolean(3)));
        return liste;
    }
}

/// <summary>
/// Retrouve les produits du catalogue par la clé produit commune (même formule que cloud_reseau_cle, script central 045 : N:&lt;n° d'enregistrement, lettres
/// et chiffres en majuscules&gt;, sinon C:&lt;code-barres, chiffres&gt;). Plusieurs produits pour une clé : le plus petit identifiant. Lecture seule.
/// </summary>
public sealed class ProduitsParCleQaribSql(NpgsqlDataSource db) : IProduitsParCleQarib
{
    public async Task<IReadOnlyList<ProduitParCleQarib>> LireAsync(IReadOnlyCollection<string> cles, CancellationToken ct = default)
    {
        if (cles.Count == 0) return [];
        await using var cmd = db.CreateCommand(
            "SELECT DISTINCT ON (x.cle) x.cle, x.id FROM (" +
            " SELECT id, coalesce('N:' || nullif(upper(regexp_replace(num_enregistrement, '[^0-9A-Za-z]', '', 'g')), ''), 'C:' || nullif(regexp_replace(code_barre, '[^0-9]', '', 'g'), '')) AS cle" +
            " FROM produit) x WHERE x.cle = ANY($1) ORDER BY x.cle, x.id");
        cmd.Parameters.Add(new NpgsqlParameter { Value = cles.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<ProduitParCleQarib>();
        while (await r.ReadAsync(ct)) liste.Add(new ProduitParCleQarib(r.GetString(0), r.GetInt64(1)));
        return liste;
    }
}
