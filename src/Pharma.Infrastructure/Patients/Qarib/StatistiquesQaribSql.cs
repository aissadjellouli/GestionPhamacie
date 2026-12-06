using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;

namespace Pharma.Infrastructure.Patients.Qarib;

/// <summary>
/// Lecture des statistiques Qarib du poste : journal patient_qarib_evenement (script 217) et tables de vente. Lecture seule, SQL paramétré (les fragments
/// de texte concaténés sont des constantes). Période : du premier jour (inclus) au dernier jour (inclus), dans le fuseau de PostgreSQL comme l'écran des Rapports.
/// Familles de vente : « qarib » = vente liée à un retrait de réservation (patient_retrait_local) ; « autres » = hors retrait Qarib ET (tiers payant OU vente
/// libre avec ordonnance et médecin saisis) ; les autres ventes n'entrent dans aucune famille.
/// </summary>
public sealed class StatistiquesQaribSql(NpgsqlDataSource db) : IStatistiquesQaribDepot
{
    private static string Famille(string v) => $"""
        (CASE WHEN EXISTS (SELECT 1 FROM patient_retrait_local pr WHERE pr.vente_id = {v}.id) THEN 'qarib'
              WHEN {v}.type = 'tiers_payant'
                   OR ({v}.type = 'libre' AND EXISTS (SELECT 1 FROM ordonnance od WHERE od.id = {v}.ordonnance_id AND od.medecin_id IS NOT NULL)) THEN 'autres'
              ELSE NULL END)
        """;

    private static NpgsqlParameter Utilisateur(long? id) => new() { Value = (object?)id ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint };

    public async Task<LectureStatistiquesQarib> LireAsync(FiltreStatistiquesQarib f, bool avecNoms, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);

        // 1. Journal : événements regroupés
        var evenements = new List<EvenementAgrege>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT evenement, motif, auteur, utilisateur_id, count(*)::int, COALESCE(sum(montant_annonce), 0)
            FROM patient_qarib_evenement
            WHERE survenu_le >= $1::date AND survenu_le < ($2::date + 1) AND ($3::bigint IS NULL OR utilisateur_id = $3)
            GROUP BY evenement, motif, auteur, utilisateur_id
            """, cx))
        {
            cmd.Parameters.AddWithValue(f.Du);
            cmd.Parameters.AddWithValue(f.Au);
            cmd.Parameters.Add(Utilisateur(f.UtilisateurId));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                evenements.Add(new EvenementAgrege(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                    r.IsDBNull(3) ? null : r.GetInt64(3), r.GetInt32(4), r.GetDecimal(5)));
        }
        DateOnly? depuis = null;
        await using (var cmd = new NpgsqlCommand("SELECT min(survenu_le)::date FROM patient_qarib_evenement", cx))
            if (await cmd.ExecuteScalarAsync(ct) is DateTime d) depuis = DateOnly.FromDateTime(d);

        // Noms des employés : seulement pour qui a le droit de les voir
        var noms = new Dictionary<long, string>();
        if (avecNoms)
        {
            var ids = evenements.Where(e => e.UtilisateurId is not null).Select(e => e.UtilisateurId!.Value).Distinct().ToArray();
            if (ids.Length > 0)
            {
                await using var cmd = new NpgsqlCommand("SELECT id, nom_complet FROM utilisateur WHERE id = ANY($1)", cx);
                cmd.Parameters.Add(new NpgsqlParameter { Value = ids, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) noms[r.GetInt64(0)] = r.GetString(1);
            }
        }

        // 2. Ventes par famille (la ligne sans famille sert au total de la pharmacie)
        var familles = new Dictionary<string, (int Nombre, decimal Brut, int Annulees, int Tp)>();
        await using (var cmd = new NpgsqlCommand($"""
            SELECT COALESCE({Famille("v")}, '-'),
                   count(*) FILTER (WHERE v.statut = 'validee')::int, COALESCE(sum(v.montant_total) FILTER (WHERE v.statut = 'validee'), 0),
                   count(*) FILTER (WHERE v.statut = 'annulee')::int, count(*) FILTER (WHERE v.statut = 'validee' AND v.type = 'tiers_payant')::int
            FROM vente v
            WHERE v.date_vente >= $1::date AND v.date_vente < ($2::date + 1) AND ($3::bigint IS NULL OR v.utilisateur_id = $3)
            GROUP BY 1
            """, cx))
        {
            cmd.Parameters.AddWithValue(f.Du);
            cmd.Parameters.AddWithValue(f.Au);
            cmd.Parameters.Add(Utilisateur(f.UtilisateurId));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) familles[r.GetString(0)] = (r.GetInt32(1), r.GetDecimal(2), r.GetInt32(3), r.GetInt32(4));
        }

        // 3. Retours clients de la période (date du retour), comme l'écran des Rapports : ventes validées seulement
        var retours = new Dictionary<string, (int Nombre, decimal Rendu)>();
        await using (var cmd = new NpgsqlCommand($"""
            SELECT COALESCE({Famille("vr")}, '-'), count(*)::int, COALESCE(sum(rc.montant_rembourse), 0)
            FROM retour_client rc JOIN vente vr ON vr.id = rc.vente_id AND vr.statut = 'validee'
            WHERE rc.cree_le >= $1::date AND rc.cree_le < ($2::date + 1) AND ($3::bigint IS NULL OR rc.utilisateur_id = $3)
            GROUP BY 1
            """, cx))
        {
            cmd.Parameters.AddWithValue(f.Du);
            cmd.Parameters.AddWithValue(f.Au);
            cmd.Parameters.Add(Utilisateur(f.UtilisateurId));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) retours[r.GetString(0)] = (r.GetInt32(1), r.GetDecimal(2));
        }

        // 4. Perte : boîtes rendues puis détruites, à la valeur d'achat du lot (prix de la première livraison du lot)
        var pertes = new Dictionary<string, decimal>();
        await using (var cmd = new NpgsqlCommand($"""
            SELECT COALESCE({Famille("vr")}, '-'), COALESCE(sum(rl.quantite * l.prix_achat_ht), 0)
            FROM retour_client_ligne rl
            JOIN retour_client rc ON rc.id = rl.retour_id
            JOIN vente vr ON vr.id = rc.vente_id AND vr.statut = 'validee'
            JOIN ligne_vente lv ON lv.id = rl.ligne_vente_id
            JOIN lot l ON l.id = lv.lot_id
            WHERE rl.destination = 'destruction' AND rc.cree_le >= $1::date AND rc.cree_le < ($2::date + 1) AND ($3::bigint IS NULL OR rc.utilisateur_id = $3)
            GROUP BY 1
            """, cx))
        {
            cmd.Parameters.AddWithValue(f.Du);
            cmd.Parameters.AddWithValue(f.Au);
            cmd.Parameters.Add(Utilisateur(f.UtilisateurId));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) pertes[r.GetString(0)] = r.GetDecimal(1);
        }

        FamilleBrute Lire(string cle) => !familles.TryGetValue(cle, out var v) && !retours.ContainsKey(cle) && !pertes.ContainsKey(cle) ? FamilleBrute.Vide
            : new FamilleBrute(familles.GetValueOrDefault(cle).Nombre, familles.GetValueOrDefault(cle).Brut, familles.GetValueOrDefault(cle).Annulees, familles.GetValueOrDefault(cle).Tp,
                retours.GetValueOrDefault(cle).Nombre, retours.GetValueOrDefault(cle).Rendu, pertes.GetValueOrDefault(cle));
        var ensemble = new FamilleBrute(familles.Values.Sum(v => v.Nombre), familles.Values.Sum(v => v.Brut), familles.Values.Sum(v => v.Annulees), familles.Values.Sum(v => v.Tp),
            retours.Values.Sum(v => v.Nombre), retours.Values.Sum(v => v.Rendu), pertes.Values.Sum());

        // 5. Évolution : ventes validées par semaine (lundi) ou par mois
        var points = new List<PointBrut>();
        await using (var cmd = new NpgsqlCommand($"""
            SELECT date_trunc($4, v.date_vente)::date, {Famille("v")} AS famille, count(*)::int, COALESCE(sum(v.montant_total), 0)
            FROM vente v
            WHERE v.statut = 'validee' AND v.date_vente >= $1::date AND v.date_vente < ($2::date + 1) AND ($3::bigint IS NULL OR v.utilisateur_id = $3)
            GROUP BY 1, 2 HAVING {Famille("v")} IS NOT NULL
            """, cx))
        {
            cmd.Parameters.AddWithValue(f.Du);
            cmd.Parameters.AddWithValue(f.Au);
            cmd.Parameters.Add(Utilisateur(f.UtilisateurId));
            cmd.Parameters.AddWithValue(f.Grain == "mois" ? "month" : "week");
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) points.Add(new PointBrut(DateOnly.FromDateTime(r.GetDateTime(0)), r.GetString(1), r.GetInt32(2), r.GetDecimal(3)));
        }
        return new LectureStatistiquesQarib(depuis, evenements, noms, Lire("qarib"), Lire("autres"), ensemble, points);
    }

    public async Task<Page<LigneStatQarib>> DetailAsync(FiltreDetailQarib f, DemandePage page, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        // Chaque indicateur : une source, des colonnes alignées (date, évènement, motif, auteur, employé, n° de vente, montant) et des conditions fixes
        string source, condition;
        switch (f.Indicateur)
        {
            case "recues" or "conformes" or "non_conformes" or "signalees" or "declinees" or "reservees" or "retirees" or "annulees" or "echues":
                var type = f.Indicateur switch
                {
                    "recues" => "recue", "conformes" => "conforme", "non_conformes" => "non_conforme", "signalees" => "signalee", "declinees" => "declinee",
                    "reservees" => "reservee", "retirees" => "retiree", "annulees" => "annulee", _ => "echue"
                };
                source = $"""
                    FROM patient_qarib_evenement e
                    LEFT JOIN utilisateur u ON u.id = e.utilisateur_id AND $6::boolean
                    LEFT JOIN vente v ON v.id = e.vente_id
                    """;
                condition = $"e.evenement = '{type}' AND e.survenu_le >= $1::date AND e.survenu_le < ($2::date + 1) AND ($3::bigint IS NULL OR e.utilisateur_id = $3) AND ($4::text IS NULL OR e.motif = $4 OR ($4 = $8 AND e.motif IS NULL)) AND ($5::text IS NULL OR e.auteur = $5)";
                break;
            case "ventes_qarib" or "ventes_autres" or "ventes_annulees":
                var fam = f.Indicateur == "ventes_qarib" ? "'qarib'" : f.Indicateur == "ventes_autres" ? "'autres'" : null;
                source = "FROM vente v LEFT JOIN utilisateur u ON u.id = v.utilisateur_id AND $6::boolean";
                condition = $"v.date_vente >= $1::date AND v.date_vente < ($2::date + 1) AND ($3::bigint IS NULL OR v.utilisateur_id = $3) AND $4::text IS NULL AND $5::text IS NULL AND "
                    + (fam is not null ? $"v.statut = 'validee' AND {Famille("v")} = {fam}"
                        : $"v.statut = 'annulee' AND {Famille("v")} IN ('qarib', 'autres') AND ($7::text IS NULL OR {Famille("v")} = $7)");
                break;
            case "retours":
                source = "FROM retour_client rc JOIN vente v ON v.id = rc.vente_id AND v.statut = 'validee' LEFT JOIN utilisateur u ON u.id = rc.utilisateur_id AND $6::boolean";
                condition = $"rc.cree_le >= $1::date AND rc.cree_le < ($2::date + 1) AND ($3::bigint IS NULL OR rc.utilisateur_id = $3) AND $4::text IS NULL AND $5::text IS NULL AND {Famille("v")} IN ('qarib', 'autres') AND ($7::text IS NULL OR {Famille("v")} = $7)";
                break;
            default: // pertes
                source = """
                    FROM retour_client_ligne rl JOIN retour_client rc ON rc.id = rl.retour_id JOIN vente v ON v.id = rc.vente_id AND v.statut = 'validee'
                    JOIN ligne_vente lv ON lv.id = rl.ligne_vente_id JOIN lot l ON l.id = lv.lot_id LEFT JOIN utilisateur u ON u.id = rc.utilisateur_id AND $6::boolean
                    """;
                condition = $"rl.destination = 'destruction' AND rc.cree_le >= $1::date AND rc.cree_le < ($2::date + 1) AND ($3::bigint IS NULL OR rc.utilisateur_id = $3) AND $4::text IS NULL AND $5::text IS NULL AND {Famille("v")} IN ('qarib', 'autres') AND ($7::text IS NULL OR {Famille("v")} = $7)";
                break;
        }
        var colonnes = f.Indicateur switch
        {
            "recues" or "conformes" or "non_conformes" or "signalees" or "declinees" or "reservees" or "retirees" or "annulees" or "echues"
                => "e.survenu_le AS le, e.evenement, e.motif, e.auteur, u.nom_complet, v.numero, e.montant_annonce, e.id AS cle",
            "ventes_qarib" or "ventes_autres" or "ventes_annulees" => "v.date_vente AS le, 'vente', NULL::text, NULL::text, u.nom_complet, v.numero, v.montant_total, v.id AS cle",
            "retours" => "rc.cree_le AS le, 'retour', rc.motif_code, NULL::text, u.nom_complet, v.numero, rc.montant_rembourse, rc.id AS cle",
            _ => "rc.cree_le AS le, 'perte', NULL::text, NULL::text, u.nom_complet, v.numero, rl.quantite * l.prix_achat_ht, rl.id AS cle"
        };
        var utilisateur = f.UtilisateurId;
        void Params(NpgsqlCommand c)
        {
            c.Parameters.AddWithValue(f.Du);
            c.Parameters.AddWithValue(f.Au);
            c.Parameters.Add(Utilisateur(utilisateur));
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Motif ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Auteur ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            c.Parameters.AddWithValue(f.NomsVisibles);
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Famille ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            c.Parameters.Add(new NpgsqlParameter { Value = RegleStatistiquesQarib.MotifAbsent, NpgsqlDbType = NpgsqlDbType.Text });
        }
        // Un paramètre non utilisé par une requête est refusé par PostgreSQL : le décompte et la page déclarent les mêmes huit
        var utilise7 = source.Contains("$7") || condition.Contains("$7");
        var utilise8 = source.Contains("$8") || condition.Contains("$8");
        string Fixer(string sql) => (utilise7 ? sql : sql + " AND ($7::text IS NULL OR true)") + (utilise8 ? "" : " AND ($8::text IS NULL OR true)");
        int total;
        await using (var c = new NpgsqlCommand(Fixer($"SELECT count(*)::int {source} WHERE {condition}"), cx))
        {
            Params(c);
            total = (int)(await c.ExecuteScalarAsync(ct))!;
        }
        var lignes = new List<LigneStatQarib>();
        await using (var c = new NpgsqlCommand(Fixer($"SELECT {colonnes} {source} WHERE {condition}") + " ORDER BY 1 DESC, 8 DESC LIMIT $9 OFFSET $10", cx))
        {
            Params(c);
            c.Parameters.AddWithValue(page.Taille);
            c.Parameters.AddWithValue(page.Decalage);
            await using var r = await c.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                lignes.Add(new LigneStatQarib(DateTime.SpecifyKind(r.GetDateTime(0), DateTimeKind.Utc), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                    r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetDecimal(6)));
        }
        return new Page<LigneStatQarib>(lignes, total, page.Page, page.Taille);
    }

    public async Task<int> PurgerEvenementsAsync(int lot, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT patient_qarib_evenement_purger($1)");
        cmd.Parameters.AddWithValue(lot);
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
