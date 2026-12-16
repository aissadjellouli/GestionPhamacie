using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Infrastructure.Caisse;

/// <summary>
/// Délivrance sur une ancienne ordonnance du patient (script 233) : réglages, lectures ; délivrance écrite dans la transaction de la vente
/// (VentesEcritureSql, après le verrou des produits puis des lots : aucun chemin d'écriture de stock parallèle).
/// </summary>
public sealed class AnciennesOrdonnancesSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null) : IAnciennesOrdonnances
{
    /// <summary>
    /// Délivrances comptées sur une ancienne ordonnance (décisions du titulaire du 2026-12-11 et du 2026-12-12) : seulement celles dont la
    /// vente est validée (une vente annulée ne compte plus) et dont au moins une boîte n'est pas revenue : une vente rendue par avoir
    /// (retour client) dont TOUTES les boîtes sont revenues ne compte plus ; un retour partiel reste compté. Même règle pour le compteur
    /// affiché, la dernière délivrance et le contrôle du maximum à l'écriture.
    /// </summary>
    internal const string DelivrancesComptees = """
        delivrance_ancienne_ordonnance d JOIN vente dv ON dv.id = d.vente_id AND dv.statut = 'validee'
            AND (NOT EXISTS (SELECT 1 FROM ligne_vente lv WHERE lv.vente_id = dv.id AND lv.produit_id IS NOT NULL)
                 OR EXISTS (SELECT 1 FROM ligne_vente lv WHERE lv.vente_id = dv.id AND lv.produit_id IS NOT NULL
                            AND lv.quantite > coalesce((SELECT sum(rl.quantite) FROM retour_client_ligne rl WHERE rl.ligne_vente_id = lv.id), 0)))
        """;

    // Vente d'origine : la plus ancienne vente validée qui porte l'ordonnance (une vente annulée ne compte pas)
    private const string Requete = $"""
        SELECT o.id, o.patient_id, o.date_prescription, o.numero, o.medecin_id, m.nom, o.chemin_scan IS NOT NULL,
               v.id, v.numero, v.date_vente,
               (SELECT count(*)::int FROM {DelivrancesComptees} WHERE d.ordonnance_id = o.id),
               (SELECT max(d.le) FROM {DelivrancesComptees} WHERE d.ordonnance_id = o.id)
        FROM ordonnance o
        JOIN LATERAL (SELECT x.id, x.numero, x.date_vente FROM vente x WHERE x.ordonnance_id = o.id AND x.statut = 'validee' ORDER BY x.id LIMIT 1) v ON true
        LEFT JOIN medecin m ON m.id = o.medecin_id
        """;

    public async Task<ParametresAncienneOrdonnance> ParametresAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT age_max_mois, delivrances_max FROM parametre_ancienne_ordonnance WHERE id = 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new ParametresAncienneOrdonnance(r.GetInt32(0), r.IsDBNull(1) ? null : r.GetInt32(1)) : new ParametresAncienneOrdonnance();
    }

    public async Task EnregistrerParametresAsync(ParametresAncienneOrdonnance p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO parametre_ancienne_ordonnance (id, age_max_mois, delivrances_max, modifie_le, modifie_par)
            VALUES (1, $1, $2, now(), $3)
            ON CONFLICT (id) DO UPDATE SET age_max_mois = $1, delivrances_max = $2, modifie_le = now(), modifie_par = $3
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(p.AgeMaxMois);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)p.DelivrancesMax ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    public async Task<AncienneOrdonnance?> OrdonnanceAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{Requete} WHERE o.id = $1");
        cmd.Parameters.AddWithValue(id);
        return (await LireAsync(cmd, ct)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<AncienneOrdonnance>> PatientAsync(long patientId, DateOnly dateMin, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            {Requete}
            WHERE o.patient_id = $1 AND o.date_prescription >= $2 AND (o.medecin_id IS NOT NULL OR o.chemin_scan IS NOT NULL)
            ORDER BY o.date_prescription DESC, o.id DESC LIMIT 50
            """);
        cmd.Parameters.AddWithValue(patientId);
        cmd.Parameters.AddWithValue(dateMin);
        return await LireAsync(cmd, ct);
    }

    private async Task<List<AncienneOrdonnance>> LireAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var lues = new List<(long Id, long Patient, DateOnly Date, string? Numero, long? MedecinId, string? Medecin, bool Image, long Vente,
            string VenteNumero, DateTime VenteLe, int Delivrances, DateTime? Derniere)>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                lues.Add((r.GetInt64(0), r.GetInt64(1), r.GetFieldValue<DateOnly>(2), r.IsDBNull(3) ? null : r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetInt64(4), r.IsDBNull(5) ? null : r.GetString(5), r.GetBoolean(6), r.GetInt64(7), r.GetString(8),
                    r.GetDateTime(9), r.GetInt32(10), r.IsDBNull(11) ? null : r.GetDateTime(11)));
        if (lues.Count == 0) return [];
        // Produits de chaque vente d'origine (cumulés par produit) et reste d'ordonnance ouvert sur la même ordonnance
        var lignes = new Dictionary<long, List<LigneAncienneOrdonnance>>();
        await using (var l = db.CreateCommand("""
            -- Ligne vendue au détail (script 257, relecture du 2026-12-16) : reprise en boîtes, arrondie au-dessus (10 unités d'une boîte de 30 : 1 boîte)
            SELECT lv.vente_id, lv.produit_id, p.nom_commercial, sum(ceil(lv.quantite::numeric / COALESCE(NULLIF(lv.unites_par_boite, 0), 1)))::int,
                   EXISTS (SELECT 1 FROM reste_ordonnance r WHERE r.ordonnance_id = v.ordonnance_id AND r.produit_id = lv.produit_id AND r.statut = 'ouvert')
            FROM ligne_vente lv
            JOIN vente v ON v.id = lv.vente_id
            JOIN produit p ON p.id = lv.produit_id
            WHERE lv.vente_id = ANY($1)
            GROUP BY lv.vente_id, v.ordonnance_id, lv.produit_id, p.nom_commercial
            ORDER BY p.nom_commercial
            """))
        {
            l.Parameters.AddWithValue(lues.Select(x => x.Vente).Distinct().ToArray());
            await using var r = await l.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!lignes.TryGetValue(r.GetInt64(0), out var liste)) lignes[r.GetInt64(0)] = liste = [];
                liste.Add(new LigneAncienneOrdonnance(r.GetInt64(1), r.GetString(2), r.GetInt32(3), r.GetBoolean(4)));
            }
        }
        return lues.Select(x => new AncienneOrdonnance(x.Id, x.Patient, x.Date, x.Numero, x.MedecinId, x.Medecin, x.Image, x.Vente, x.VenteNumero,
            x.VenteLe, lignes.GetValueOrDefault(x.Vente) ?? [], x.Delivrances, x.Derniere)).ToList();
    }

    /// <summary>
    /// Dans la transaction de la vente : ordonnance verrouillée (FOR NO KEY UPDATE : deux ventes sur la même ordonnance s'attendent), relue
    /// (même patient, toujours dans l'âge), compteur recompté après le verrou (sous le maximum), puis délivrance et ses produits.
    /// </summary>
    internal static async Task EcrireAsync(NpgsqlConnection cx, NpgsqlTransaction tx, AncienneOrdonnanceAEcrire a, long venteId, long utilisateurId,
        long? autorisePar, CancellationToken ct)
    {
        await using (var cmd = new NpgsqlCommand("SELECT patient_id, date_prescription FROM ordonnance WHERE id = $1 FOR NO KEY UPDATE", cx, tx))
        {
            cmd.Parameters.AddWithValue(a.OrdonnanceId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct) || r.GetInt64(0) != a.PatientId)
                throw new RegleMetierException("Ancienne ordonnance introuvable pour ce patient.", RegleAncienneOrdonnance.Champ);
            if (r.GetFieldValue<DateOnly>(1) < a.DateMin)
                throw new RegleMetierException("Cette ancienne ordonnance a dépassé l’âge maximal réglé par le titulaire.", RegleAncienneOrdonnance.Champ);
        }
        // Compté dans une requête à part, après le verrou : une délivrance validée entre-temps par un autre poste est vue ; vente annulée :
        // délivrance non comptée (décision du titulaire du 2026-12-11)
        int deja;
        await using (var cmd = new NpgsqlCommand($"SELECT count(*)::int FROM {DelivrancesComptees} WHERE d.ordonnance_id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(a.OrdonnanceId);
            deja = (int)(await cmd.ExecuteScalarAsync(ct))!;
        }
        if (RegleAncienneOrdonnance.MaximumAtteint(deja, a.DelivrancesMax))
            throw new RegleMetierException(
                $"Maximum de {a.DelivrancesMax} délivrance(s) atteint sur cette ancienne ordonnance (une autre vente vient d’être enregistrée).", RegleAncienneOrdonnance.Champ);
        long id;
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO delivrance_ancienne_ordonnance (ordonnance_id, vente_id, patient_id, par, autorise_par) VALUES ($1, $2, $3, $4, $5) RETURNING id
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.OrdonnanceId);
            cmd.Parameters.AddWithValue(venteId);
            cmd.Parameters.AddWithValue(a.PatientId);
            cmd.Parameters.AddWithValue(utilisateurId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)autorisePar ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        foreach (var l in a.Lignes.OrderBy(l => l.ProduitId))
        {
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO delivrance_ancienne_ordonnance_ligne (delivrance_id, produit_id, quantite) VALUES ($1, $2, $3)", cx, tx);
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(l.ProduitId);
            cmd.Parameters.AddWithValue(l.Quantite);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }
}
