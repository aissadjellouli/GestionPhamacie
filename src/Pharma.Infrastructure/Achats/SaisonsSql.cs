using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Achats;
using Pharma.Domain.Achats;

namespace Pharma.Infrastructure.Achats;

/// <summary>
/// Réglages des saisons et données du calcul saisonnier (PostgreSQL, script 191). Lectures seules sur les ventes, les lots, les commandes et les
/// ruptures chez les grossistes ; écritures seulement dans les quatre tables de réglage. Requêtes paramétrées.
/// </summary>
public sealed class SaisonsSql(NpgsqlDataSource db) : ISaisons
{
    // ---- Réglages ------------------------------------------------------------------------------------------------------------

    public async Task<ParametresSaisons> ParametresAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT coefficient_min, coefficient_max, avance_defaut_jours, rupture_fenetre_jours, rupture_plafond_jours, annees_historique, ventes_min_reference
            FROM parametre_saison WHERE id = 1
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new ParametresSaisons(r.GetDecimal(0), r.GetDecimal(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6))
            : new ParametresSaisons();
    }

    public async Task<ReglagesStockSaison> ReglagesStockAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT delai_fournisseur_jours, jours_securite FROM parametre_alerte WHERE id = 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new ReglagesStockSaison(r.GetInt32(0), r.GetInt32(1)) : new ReglagesStockSaison(2, 7);
    }

    public async Task<IReadOnlyList<DefinitionSaison>> SaisonsAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT code, libelle, description, actif, type_dates, debut_mois, debut_jour, fin_mois, fin_jour, evenement, decalage_jours, duree_jours, avance_jours, ordre
            FROM saison ORDER BY ordre, libelle
            """);
        var liste = new List<DefinitionSaison>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new DefinitionSaison(r.GetString(0), r.GetString(1), Texte(r, 2), r.GetBoolean(3), r.GetString(4),
                Entier(r, 5), Entier(r, 6), Entier(r, 7), Entier(r, 8), Texte(r, 9), Entier(r, 10), Entier(r, 11), Entier(r, 12), r.GetInt32(13)));
        return liste;
    }

    public async Task<IReadOnlyList<CorrectionSaison>> CorrectionsAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT saison_code, annee_hegirienne, jour_evenement FROM saison_correction ORDER BY saison_code, annee_hegirienne");
        var liste = new List<CorrectionSaison>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new CorrectionSaison(r.GetString(0), r.GetInt32(1), r.GetFieldValue<DateOnly>(2)));
        return liste;
    }

    public async Task<IReadOnlyList<CoefficientFamille>> CoefficientsFamilleAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT saison_code, categorie_code, classe_code, coefficient FROM saison_famille_coefficient ORDER BY saison_code, categorie_code, classe_code
            """);
        var liste = new List<CoefficientFamille>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(r.IsDBNull(1)
                ? new CoefficientFamille(r.GetString(0), FamilleProduit.Classe, r.GetString(2), r.GetDecimal(3))
                : new CoefficientFamille(r.GetString(0), FamilleProduit.Categorie, r.GetString(1), r.GetDecimal(3)));
        return liste;
    }

    public async Task<IReadOnlyList<FamilleProduit>> FamillesAsync(CancellationToken ct = default)
    {
        // Catégories actives, puis classes suivies actives avec le nombre de produits actifs qui en relèvent (par leur DCI)
        await using var cmd = db.CreateCommand("""
            SELECT 'categorie', c.code, c.libelle,
                   (SELECT count(*) FROM produit p WHERE p.actif AND p.categorie = c.code)::int
            FROM categorie_produit c WHERE c.actif
            UNION ALL
            SELECT 'classe', k.code, k.libelle,
                   (SELECT count(DISTINCT p.id) FROM classe_suivie_dci d JOIN produit p ON p.dci_id = d.dci_id AND p.actif WHERE d.classe_code = k.code)::int
            FROM classe_suivie k WHERE k.active
            """);
        var liste = new List<FamilleProduit>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new FamilleProduit(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3)));
        return liste;
    }

    // ---- Données du calcul ---------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<ProduitPlanifie>> ProduitsAsync(ParametresSaisons parametres, CancellationToken ct = default)
    {
        // Stock vendable (ni périmé ni bloqué), commandes en cours (brouillon, envoyée, reçue en partie : reste à recevoir), plus court délai
        // annoncé par les catalogues des grossistes pour ce produit, plus longue rupture chez un grossiste sur la fenêtre réglée, classes suivies
        await using var cmd = db.CreateCommand("""
            WITH stock AS (
                SELECT produit_id, SUM(quantite_disponible)::int AS qte FROM lot
                WHERE date_peremption > current_date AND NOT bloque GROUP BY produit_id),
            en_cours AS (
                SELECT l.produit_id, SUM(l.qte_commandee - l.qte_recue)::int AS qte
                FROM ligne_commande l JOIN commande_fournisseur c ON c.id = l.commande_id
                WHERE c.statut IN ('brouillon', 'envoyee', 'recue_partielle') AND l.qte_commandee > l.qte_recue GROUP BY l.produit_id),
            delai AS (
                SELECT produit_id, MIN(delai_jours)::int AS jours FROM catalogue_grossiste
                WHERE delai_jours IS NOT NULL AND disponible IS NOT FALSE GROUP BY produit_id),
            rupture AS (
                SELECT produit_id, MAX(COALESCE(fin::date, current_date) - debut::date)::int AS jours FROM rupture_grossiste
                WHERE COALESCE(fin, now()) >= now() - make_interval(days => $1) GROUP BY produit_id),
            classes AS (
                SELECT p.id AS produit_id, array_agg(DISTINCT k.code ORDER BY k.code) AS codes
                FROM produit p JOIN classe_suivie_dci d ON d.dci_id = p.dci_id JOIN classe_suivie k ON k.code = d.classe_code AND k.active
                GROUP BY p.id)
            SELECT p.id, p.nom_commercial, p.categorie, c.conso_jour, COALESCE(s.qte, 0), COALESCE(e.qte, 0), d.jours, COALESCE(r.jours, 0),
                   COALESCE(cl.codes, '{}'::text[])
            FROM produit p
            JOIN v_consommation c ON c.produit_id = p.id
            LEFT JOIN stock s ON s.produit_id = p.id
            LEFT JOIN en_cours e ON e.produit_id = p.id
            LEFT JOIN delai d ON d.produit_id = p.id
            LEFT JOIN rupture r ON r.produit_id = p.id
            LEFT JOIN classes cl ON cl.produit_id = p.id
            WHERE p.actif AND NOT p.bloque_achat AND c.conso_jour > 0
            ORDER BY p.nom_commercial, p.id
            """);
        cmd.Parameters.AddWithValue(parametres.RuptureFenetreJours);
        var liste = new List<ProduitPlanifie>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new ProduitPlanifie(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetFieldValue<string[]>(8), r.GetDecimal(3), r.GetInt32(4), r.GetInt32(5),
                r.IsDBNull(6) ? null : r.GetInt32(6), r.GetInt32(7)));
        return liste;
    }

    public async Task<DateOnly?> PremiereVenteOfficineAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT MIN(date_vente)::date FROM vente WHERE statut = 'validee'");
        return await cmd.ExecuteScalarAsync(ct) switch
        {
            DateTime d => DateOnly.FromDateTime(d),
            DateOnly d => d,
            _ => null
        };
    }

    public async Task<IReadOnlyList<VentesFenetre>> HistoriqueAsync(IReadOnlyList<FenetreHistorique> fenetres, CancellationToken ct = default)
    {
        if (fenetres.Count == 0) return [];
        // Ventes validées des lignes de produit sur l'étendue des fenêtres, regroupées par produit et fenêtre ; la première vente du produit se lit sur tout l'historique
        await using var cmd = db.CreateCommand("""
            WITH w AS (
                SELECT * FROM unnest($1::int[], $2::date[], $3::date[], $4::date[]) AS t(idx, debut, fin, ref_debut)),
            b AS (SELECT MIN(ref_debut) AS mini, MAX(fin) AS maxi FROM w),
            ventes AS (
                SELECT lv.produit_id, v.date_vente::date AS jour, lv.quantite
                FROM ligne_vente lv JOIN vente v ON v.id = lv.vente_id CROSS JOIN b
                WHERE v.statut = 'validee' AND lv.produit_id IS NOT NULL AND v.date_vente >= b.mini AND v.date_vente < b.maxi + 1),
            premiere AS (
                SELECT lv.produit_id, MIN(v.date_vente)::date AS jour
                FROM ligne_vente lv JOIN vente v ON v.id = lv.vente_id
                WHERE v.statut = 'validee' AND lv.produit_id IS NOT NULL GROUP BY lv.produit_id)
            SELECT x.produit_id, w.idx,
                   COALESCE(SUM(x.quantite) FILTER (WHERE x.jour >= w.debut), 0)::numeric AS saison,
                   SUM(x.quantite)::numeric AS reference,
                   pr.jour
            FROM ventes x
            JOIN w ON x.jour >= w.ref_debut AND x.jour <= w.fin
            JOIN premiere pr ON pr.produit_id = x.produit_id
            GROUP BY x.produit_id, w.idx, pr.jour
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = fenetres.Select(f => f.Index).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = fenetres.Select(f => f.Debut).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = fenetres.Select(f => f.Fin).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = fenetres.Select(f => f.DebutReference).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Date });
        var liste = new List<VentesFenetre>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new VentesFenetre(r.GetInt64(0), r.GetInt32(1), r.GetDecimal(2), r.GetDecimal(3), r.IsDBNull(4) ? null : r.GetFieldValue<DateOnly>(4)));
        return liste;
    }

    public async Task<IReadOnlyList<DernierAchatProduit>> DerniersAchatsAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default)
    {
        if (produitIds.Count == 0) return [];
        // Même règle que la liste « À commander » : dernier achat réel du produit (lot reçu le plus récemment)
        await using var cmd = db.CreateCommand($"""
            SELECT p.id, d.prix_achat_ht, d.fournisseur_id, d.raison_sociale
            FROM unnest($1::bigint[]) AS p(id)
            LEFT JOIN LATERAL (
                SELECT a.prix_achat_ht, a.fournisseur_id, f.raison_sociale
                FROM ({AchatsSql.AchatsDuProduit("p.id")}) a JOIN fournisseur f ON f.id = a.fournisseur_id
                ORDER BY a.date_reception DESC, a.ordre DESC LIMIT 1) d ON true
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = produitIds.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
        var liste = new List<DernierAchatProduit>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new DernierAchatProduit(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetDecimal(1), r.IsDBNull(2) ? null : r.GetInt64(2), Texte(r, 3)));
        return liste;
    }

    // ---- Écritures -----------------------------------------------------------------------------------------------------------

    public async Task EnregistrerParametresAsync(ParametresSaisons p, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE parametre_saison SET coefficient_min = $1, coefficient_max = $2, avance_defaut_jours = $3, rupture_fenetre_jours = $4,
                   rupture_plafond_jours = $5, annees_historique = $6, ventes_min_reference = $7, modifie_le = now()
            WHERE id = 1
            """);
        foreach (var v in new object[] { p.CoefficientMin, p.CoefficientMax, p.AvanceDefautJours, p.RuptureFenetreJours, p.RupturePlafondJours, p.AnneesHistorique, p.VentesMinReference })
            cmd.Parameters.AddWithValue(v);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task EnregistrerSaisonAsync(DefinitionSaison s, CancellationToken ct = default)
    {
        // Les dates d'un autre type sont remises à vide : la base exige l'un ou l'autre jeu de colonnes
        await using var cmd = db.CreateCommand("""
            UPDATE saison SET libelle = $2, actif = $3, type_dates = $4, debut_mois = $5, debut_jour = $6, fin_mois = $7, fin_jour = $8,
                   evenement = $9, decalage_jours = $10, duree_jours = $11, avance_jours = $12, modifie_le = now()
            WHERE code = $1
            """);
        cmd.Parameters.AddWithValue(s.Code);
        cmd.Parameters.AddWithValue(s.Libelle);
        cmd.Parameters.AddWithValue(s.Actif);
        cmd.Parameters.AddWithValue(s.TypeDates);
        var mobile = s.EstMobile;
        cmd.Parameters.Add(Petit(mobile ? null : s.DebutMois));
        cmd.Parameters.Add(Petit(mobile ? null : s.DebutJour));
        cmd.Parameters.Add(Petit(mobile ? null : s.FinMois));
        cmd.Parameters.Add(Petit(mobile ? null : s.FinJour));
        // Saison à dates fixes : aucun événement (DBNull, jamais une valeur null brute refusée par Npgsql)
        cmd.Parameters.Add(new NpgsqlParameter { Value = mobile && s.Evenement is { } ev ? ev : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(Grand(mobile ? s.DecalageJours : null));
        cmd.Parameters.Add(Grand(mobile ? s.DureeJours : null));
        cmd.Parameters.Add(Grand(s.AvanceJours));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task EnregistrerCorrectionAsync(CorrectionSaison c, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO saison_correction (saison_code, annee_hegirienne, jour_evenement, modifie_par) VALUES ($1, $2, $3, $4)
            ON CONFLICT (saison_code, annee_hegirienne) DO UPDATE SET jour_evenement = EXCLUDED.jour_evenement, modifie_par = EXCLUDED.modifie_par, modifie_le = now()
            """);
        cmd.Parameters.AddWithValue(c.SaisonCode);
        cmd.Parameters.AddWithValue(c.AnneeHegirienne);
        cmd.Parameters.AddWithValue(c.JourEvenement);
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SupprimerCorrectionAsync(string saisonCode, int anneeHegirienne, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("DELETE FROM saison_correction WHERE saison_code = $1 AND annee_hegirienne = $2");
        cmd.Parameters.AddWithValue(saisonCode);
        cmd.Parameters.AddWithValue(anneeHegirienne);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RemplacerCoefficientsAsync(string saisonCode, IReadOnlyList<CoefficientFamille> coefficients, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await using (var suppression = new NpgsqlCommand("DELETE FROM saison_famille_coefficient WHERE saison_code = $1", cnx, tx))
        {
            suppression.Parameters.AddWithValue(saisonCode);
            await suppression.ExecuteNonQueryAsync(ct);
        }
        foreach (var c in coefficients)
        {
            await using var ajout = new NpgsqlCommand("""
                INSERT INTO saison_famille_coefficient (saison_code, categorie_code, classe_code, coefficient)
                VALUES ($1, CASE WHEN $2 = 'categorie' THEN $3 END, CASE WHEN $2 = 'classe' THEN $3 END, $4)
                """, cnx, tx);
            ajout.Parameters.AddWithValue(saisonCode);
            ajout.Parameters.AddWithValue(c.Type);
            ajout.Parameters.AddWithValue(c.Code);
            ajout.Parameters.AddWithValue(c.Coefficient);
            await ajout.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    private static string? Texte(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static int? Entier(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : Convert.ToInt32(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture);
    private static NpgsqlParameter Petit(int? v) => new() { Value = v is null ? DBNull.Value : (short)v.Value, NpgsqlDbType = NpgsqlDbType.Smallint };
    private static NpgsqlParameter Grand(int? v) => new() { Value = v is null ? DBNull.Value : v.Value, NpgsqlDbType = NpgsqlDbType.Integer };
}
