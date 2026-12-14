using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Psychotropes;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Tables du script 250 (registre des psychotropes conforme au décret 19-379) : identité réglementaire, éditions légales tracées, « à risque
/// avéré », justifications d'écarts, dépôts trimestriels, décharges, service fait, signalements à la DSP. Les tables en ajout seul sont
/// protégées par leurs déclencheurs ; chaque écriture porte son entrée du journal des actions dans la même transaction.
/// </summary>
public sealed class RegistreLegalSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null)
    : IRegistreLegal, IRisqueAvere
{
    /// <summary>Produits sous registre (classes du registre des psychotropes et stupéfiants).</summary>
    private const string SousRegistre = "p.classe IN ('psychotrope', 'stupefiant')";

    private static NpgsqlParameter P(object? valeur, NpgsqlDbType type) => new() { Value = valeur ?? DBNull.Value, NpgsqlDbType = type };
    private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static DateTime DebutLocal(DateOnly d) => d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
    private static string? Texte(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateOnly? Jour(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateOnly>(i);

    /// <summary>Fuseau IANA du poste serveur, pour couper les jours en heure locale (comme le registre).</summary>
    private static string FuseauLocal() =>
        TimeZoneInfo.Local.HasIanaId ? TimeZoneInfo.Local.Id
        : TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? iana : "UTC";

    private Task JournalAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long utilisateurId, JournalDansTransaction j, CancellationToken ct, long? id = null) =>
        Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, j.Action, j.TableCible, id ?? j.EnregistrementId, j.Details, j.PermissionCode, ct,
            autorisation?.AutoriseParId);

    private async Task EcrireAsync(string sql, long utilisateurId, JournalDansTransaction journal, CancellationToken ct, string? refus,
        params NpgsqlParameter[] parametres)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand(sql, cx, tx))
        {
            foreach (var p in parametres) cmd.Parameters.Add(p);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0 && refus is not null) throw new RegleMetierException(refus);
        }
        await JournalAsync(cx, tx, utilisateurId, journal, ct);
        await tx.CommitAsync(ct);
    }

    private static NpgsqlParameter V(object? valeur) => new() { Value = valeur ?? DBNull.Value };

    // ---- Identité réglementaire, réglages -----------------------------------------------------------------------------------------

    public async Task<IdentiteReglementaire> IdentiteAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT numero_agrement, numero_ordre, modifie_le FROM identite_reglementaire WHERE id = 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new IdentiteReglementaire(Texte(r, 0), Texte(r, 1), r.IsDBNull(2) ? null : Utc(r.GetDateTime(2)))
            : new IdentiteReglementaire(null, null);
    }

    public Task EnregistrerIdentiteAsync(IdentiteReglementaire identite, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default) =>
        EcrireAsync("""
            INSERT INTO identite_reglementaire (id, numero_agrement, numero_ordre, modifie_le, modifie_par) VALUES (1, $1, $2, now(), $3)
            ON CONFLICT (id) DO UPDATE SET numero_agrement = EXCLUDED.numero_agrement, numero_ordre = EXCLUDED.numero_ordre,
                modifie_le = EXCLUDED.modifie_le, modifie_par = EXCLUDED.modifie_par
            """, utilisateurId, journal, ct, null, P(identite.NumeroAgrement, NpgsqlDbType.Text), P(identite.NumeroOrdre, NpgsqlDbType.Text), V(utilisateurId));

    public async Task<ParametresRegistreLegal> ParametresAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT rappels_depuis, recapitulatif_mensuel FROM parametre_registre_legal WHERE id = 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new ParametresRegistreLegal(r.GetFieldValue<DateOnly>(0), r.GetBoolean(1))
            : new ParametresRegistreLegal(DateOnly.FromDateTime(DateTime.Today), false);
    }

    public Task EnregistrerParametresAsync(ParametresRegistreLegal p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default) =>
        EcrireAsync("""
            INSERT INTO parametre_registre_legal (id, rappels_depuis, recapitulatif_mensuel, modifie_le, modifie_par) VALUES (1, $1, $2, now(), $3)
            ON CONFLICT (id) DO UPDATE SET rappels_depuis = EXCLUDED.rappels_depuis, recapitulatif_mensuel = EXCLUDED.recapitulatif_mensuel,
                modifie_le = EXCLUDED.modifie_le, modifie_par = EXCLUDED.modifie_par
            """, utilisateurId, journal, ct, null, V(p.RappelsDepuis), V(p.RecapitulatifMensuel), V(utilisateurId));

    public async Task<(string? Code, string? Nom)> WilayaOfficineAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT ph.wilaya_code, w.nom FROM pharmacie ph LEFT JOIN wilaya w ON w.code = ph.wilaya_code ORDER BY ph.id LIMIT 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (Texte(r, 0), Texte(r, 1)) : (null, null);
    }

    public async Task<string?> NomEmployeAsync(long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT nom_complet FROM utilisateur WHERE id = $1");
        cmd.Parameters.AddWithValue(utilisateurId);
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    // ---- Éditions du registre (annexes 12 et 13) ----------------------------------------------------------------------------------

    public async Task<IReadOnlyList<EntreeAnnexe12>> EntreesAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT r.numero_ordre, r.cree_le, rc.numero_facture, f.raison_sociale,
                   concat_ws(' ', p.nom_commercial, p.dosage, p.forme, p.conditionnement), r.quantite, l.numero_lot, l.date_peremption, l.ppa,
                   concat_ws(' · ', CASE WHEN rc.numero_facture IS NULL AND rc.numero_bl IS NOT NULL THEN 'BL ' || rc.numero_bl END,
                             CASE WHEN r.type_mouvement = 'echange_recu' THEN r.reference END)
            FROM registre_psychotrope r
            JOIN lot l ON l.id = r.lot_id
            JOIN produit p ON p.id = l.produit_id
            LEFT JOIN mouvement_stock ms ON ms.id = r.mouvement_id
            LEFT JOIN reception rc ON rc.id = ms.reception_id
            LEFT JOIN fournisseur f ON f.id = rc.fournisseur_id
            WHERE r.type_mouvement IN ('entree', 'echange_recu') AND r.cree_le >= $1 AND r.cree_le < $2
            ORDER BY r.numero_ordre
            """);
        cmd.Parameters.AddWithValue(DebutLocal(du));
        cmd.Parameters.AddWithValue(DebutLocal(au.AddDays(1)));
        var liste = new List<EntreeAnnexe12>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new EntreeAnnexe12(r.GetInt64(0), Utc(r.GetDateTime(1)), Texte(r, 2), Texte(r, 3), r.GetString(4), r.GetInt32(5), r.GetString(6),
                r.GetFieldValue<DateOnly>(7), r.IsDBNull(8) ? null : r.GetDecimal(8), Texte(r, 9) is { Length: > 0 } o ? o : null));
        return liste;
    }

    public async Task<IReadOnlyList<SortieAnnexe13>> SortiesAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        // Date de soin : date de prescription de l'ordonnance [À VÉRIFIER auprès de la DSP] ; conditionnement en unité de prise : contenance
        await using var cmd = db.CreateCommand("""
            SELECT r.numero_ordre, r.cree_le, concat_ws(' ', p.nom_commercial, p.dosage), p.forme,
                   concat_ws(' · ', p.conditionnement, CASE WHEN p.contenance IS NOT NULL THEN p.contenance || ' unités' END),
                   r.quantite, o.date_prescription, NULLIF(btrim(concat_ws(' ', pa.nom, pa.prenom)), ''),
                   r.porteur_adresse, r.porteur_piece, r.porteur_nom, m.nom, m.adresse, o.numero
            FROM registre_psychotrope r
            JOIN lot l ON l.id = r.lot_id
            JOIN produit p ON p.id = l.produit_id
            LEFT JOIN patient pa ON pa.id = r.patient_id
            LEFT JOIN medecin m ON m.id = r.medecin_id
            LEFT JOIN ordonnance o ON o.id = r.ordonnance_id
            WHERE r.type_mouvement = 'sortie' AND r.cree_le >= $1 AND r.cree_le < $2
            ORDER BY r.numero_ordre
            """);
        cmd.Parameters.AddWithValue(DebutLocal(du));
        cmd.Parameters.AddWithValue(DebutLocal(au.AddDays(1)));
        var liste = new List<SortieAnnexe13>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new SortieAnnexe13(r.GetInt64(0), Utc(r.GetDateTime(1)), r.GetString(2), Texte(r, 3), Texte(r, 4) is { Length: > 0 } c ? c : null,
                r.GetInt32(5), Jour(r, 6), Texte(r, 7), Texte(r, 8), Texte(r, 9), Texte(r, 10), Texte(r, 11), Texte(r, 12), Texte(r, 13)));
        return liste;
    }

    public async Task<IReadOnlyList<AutreMouvement>> AutresAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT numero, cree_le, produit, numero_lot, type_mouvement, entree, sortie, reference
            FROM v_registre_psychotrope
            WHERE type_mouvement NOT IN ('entree', 'echange_recu', 'sortie') AND cree_le >= $1 AND cree_le < $2
            ORDER BY numero
            """);
        cmd.Parameters.AddWithValue(DebutLocal(du));
        cmd.Parameters.AddWithValue(DebutLocal(au.AddDays(1)));
        var liste = new List<AutreMouvement>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new AutreMouvement(r.GetInt64(0), Utc(r.GetDateTime(1)), r.GetString(2), r.GetString(3), r.GetString(4),
                r.IsDBNull(5) ? null : r.GetInt32(5), r.IsDBNull(6) ? null : r.GetInt32(6), Texte(r, 7)));
        return liste;
    }

    public async Task<IReadOnlyList<DateOnly>> JoursNonImprimesAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT DISTINCT (cree_le AT TIME ZONE $3)::date AS jour FROM registre_psychotrope WHERE cree_le >= $1 AND cree_le < $2
            EXCEPT SELECT jour FROM edition_registre_legal WHERE nature = 'quotidienne' AND jour IS NOT NULL
            ORDER BY jour
            """);
        cmd.Parameters.AddWithValue(DebutLocal(du));
        cmd.Parameters.AddWithValue(DebutLocal(au.AddDays(1)));
        cmd.Parameters.AddWithValue(FuseauLocal());
        var liste = new List<DateOnly>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(r.GetFieldValue<DateOnly>(0));
        return liste;
    }

    public async Task<long> EnregistrerEditionAsync(EditionAEcrire e, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        long id;
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO edition_registre_legal (nature, jour, du, au, objet_id, lignes, empreinte, noms_abreges, utilisateur_id, poste)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10) RETURNING id
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(e.Nature);
            cmd.Parameters.Add(P(e.Jour, NpgsqlDbType.Date));
            cmd.Parameters.Add(P(e.Du, NpgsqlDbType.Date));
            cmd.Parameters.Add(P(e.Au, NpgsqlDbType.Date));
            cmd.Parameters.Add(P(e.ObjetId, NpgsqlDbType.Bigint));
            cmd.Parameters.AddWithValue(e.Lignes);
            cmd.Parameters.AddWithValue(e.Empreinte);
            cmd.Parameters.AddWithValue(e.NomsAbreges);
            cmd.Parameters.AddWithValue(e.UtilisateurId);
            cmd.Parameters.Add(P(e.Poste is { Length: > 100 } p ? p[..100] : e.Poste, NpgsqlDbType.Text));
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await JournalAsync(cx, tx, e.UtilisateurId, journal, ct, id);
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<Page<EditionLegale>> EditionsAsync(string? nature, DateOnly du, DateOnly au, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT e.id, e.nature, e.jour, e.du, e.au, e.objet_id, e.lignes, e.empreinte, e.noms_abreges, u.nom_complet, e.poste, e.cree_le,
                   count(*) OVER ()
            FROM edition_registre_legal e JOIN utilisateur u ON u.id = e.utilisateur_id
            WHERE ($1::text IS NULL OR e.nature = $1) AND e.cree_le >= $2 AND e.cree_le < $3
            ORDER BY e.id DESC LIMIT $4 OFFSET $5
            """);
        cmd.Parameters.Add(P(nature, NpgsqlDbType.Text));
        cmd.Parameters.AddWithValue(DebutLocal(du));
        cmd.Parameters.AddWithValue(DebutLocal(au.AddDays(1)));
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var liste = new List<EditionLegale>();
        var total = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            liste.Add(new EditionLegale(r.GetInt64(0), r.GetString(1), Jour(r, 2), Jour(r, 3), Jour(r, 4), r.IsDBNull(5) ? null : r.GetInt64(5),
                r.GetInt32(6), r.GetString(7), r.GetBoolean(8), r.GetString(9), Texte(r, 10), Utc(r.GetDateTime(11))));
            total = (int)r.GetInt64(12);
        }
        return new Page<EditionLegale>(liste, total, page.Page, page.Taille);
    }

    // ---- « À risque avéré » (arrêté du 11/08/2021) ---------------------------------------------------------------------------------

    private const string ColonnesRisque = """
        p.id, p.nom_commercial, p.num_enregistrement, c.code, ra.dci, m.risque_avere, m.motif, COALESCE(m.risque_avere, c.code IS NOT NULL) AS effectif
        FROM produit p
        CROSS JOIN LATERAL (SELECT produit_risque_avere_code(p.id) AS code) c
        LEFT JOIN psychotrope_risque_avere ra ON ra.code = c.code
        LEFT JOIN produit_risque_avere_marque m ON m.produit_id = p.id
        """;

    private static ProduitRisqueAvere LireRisque(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), Texte(r, 2), Texte(r, 3), Texte(r, 4),
        r.IsDBNull(5) ? null : r.GetBoolean(5), Texte(r, 6), r.GetBoolean(7));

    public async Task<IReadOnlyList<ProduitRisqueAvere>> ParmiAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default)
    {
        if (produitIds.Count == 0) return [];
        await using var cmd = db.CreateCommand($"SELECT {ColonnesRisque} WHERE p.id = ANY($1) AND {SousRegistre}");
        cmd.Parameters.AddWithValue(produitIds.ToArray());
        var liste = new List<ProduitRisqueAvere>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(LireRisque(r));
        return liste;
    }

    public async Task<Page<ProduitRisqueAvere>> ProduitsRisqueAvereAsync(string? texte, bool seulementRisque, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT * , count(*) OVER () FROM (
                SELECT {ColonnesRisque}
                WHERE {SousRegistre} AND p.actif
                  AND ($1::text IS NULL OR p.nom_commercial ILIKE '%' || $1 || '%' OR p.num_enregistrement ILIKE '%' || $1 || '%')
            ) x
            WHERE NOT $2 OR x.effectif
            ORDER BY x.nom_commercial, x.id LIMIT $3 OFFSET $4
            """);
        cmd.Parameters.Add(P(texte?.Replace("%", "").Replace("_", ""), NpgsqlDbType.Text));
        cmd.Parameters.AddWithValue(seulementRisque);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var liste = new List<ProduitRisqueAvere>();
        var total = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            liste.Add(LireRisque(r));
            total = (int)r.GetInt64(8);
        }
        return new Page<ProduitRisqueAvere>(liste, total, page.Page, page.Taille);
    }

    public async Task MarquerRisqueAvereAsync(long produitId, bool? choix, string? motif, long utilisateurId, JournalDansTransaction journal,
        CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var existe = new NpgsqlCommand($"SELECT 1 FROM produit p WHERE p.id = $1 AND {SousRegistre}", cx, tx))
        {
            existe.Parameters.AddWithValue(produitId);
            if (await existe.ExecuteScalarAsync(ct) is null) throw new RegleMetierException("Produit introuvable ou hors registre des psychotropes.");
        }
        await using (var cmd = choix is null
            ? new NpgsqlCommand("DELETE FROM produit_risque_avere_marque WHERE produit_id = $1", cx, tx)
            : new NpgsqlCommand("""
                INSERT INTO produit_risque_avere_marque (produit_id, risque_avere, motif, utilisateur_id) VALUES ($1, $2, $3, $4)
                ON CONFLICT (produit_id) DO UPDATE SET risque_avere = EXCLUDED.risque_avere, motif = EXCLUDED.motif,
                    utilisateur_id = EXCLUDED.utilisateur_id, modifie_le = now()
                """, cx, tx))
        {
            cmd.Parameters.AddWithValue(produitId);
            if (choix is { } c)
            {
                cmd.Parameters.AddWithValue(c);
                cmd.Parameters.AddWithValue(motif!);
                cmd.Parameters.AddWithValue(utilisateurId);
            }
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await JournalAsync(cx, tx, utilisateurId, journal, ct);
        await tx.CommitAsync(ct);
    }

    // ---- Inventaire trimestriel et écarts (art. 35 et 36) -----------------------------------------------------------------------

    public async Task<long?> CreerInventairePsychotropesAsync(long utilisateurId, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        // Mêmes verrous que les autres inventaires : un seul comptage des psychotropes en cours, même lancé sur deux postes
        await using (var verrou = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext('inventaire_psychotropes'))", cnx, tx))
            await verrou.ExecuteNonQueryAsync(ct);
        await using (var verrou = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext('inventaire_creation'))", cnx, tx))
            await verrou.ExecuteNonQueryAsync(ct);
        await using (var enCours = new NpgsqlCommand("SELECT id FROM inventaire WHERE rayon = $1 AND statut = 'en_cours' ORDER BY id DESC LIMIT 1", cnx, tx))
        {
            enCours.Parameters.AddWithValue(InventairePsychotropes.Rayon);
            if (await enCours.ExecuteScalarAsync(ct) is long existant) return existant;
        }
        long id;
        await using (var cmd = new NpgsqlCommand("INSERT INTO inventaire (rayon, commence_par) VALUES ($1, $2) RETURNING id", cnx, tx))
        {
            cmd.Parameters.AddWithValue(InventairePsychotropes.Rayon);
            cmd.Parameters.AddWithValue(utilisateurId);
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await using (var cmd = new NpgsqlCommand($"""
            INSERT INTO ligne_inventaire (inventaire_id, lot_id)
            SELECT $1, l.id FROM lot l JOIN produit p ON p.id = l.produit_id WHERE {SousRegistre} AND l.quantite_disponible > 0
              AND NOT EXISTS (SELECT 1 FROM ligne_inventaire x JOIN inventaire i ON i.id = x.inventaire_id
                              WHERE x.lot_id = l.id AND (i.statut = 'en_cours' OR x.statut = 'a_valider'))
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) return null;   // rien à compter : la transaction est abandonnée
        }
        await tx.CommitAsync(ct);
        return id;
    }

    private const string ColonnesEcart = """
        li.id, i.id, i.termine_le, p.nom_commercial, l.numero_lot, li.theorique, li.compte, li.compte - li.theorique,
        j.justification, uj.nom_complet, j.cree_le
        """;

    private const string DepuisEcart = $"""
        FROM ligne_inventaire li
        JOIN inventaire i ON i.id = li.inventaire_id
        JOIN lot l ON l.id = li.lot_id
        JOIN produit p ON p.id = l.produit_id
        LEFT JOIN justification_ecart_psychotrope j ON j.ligne_inventaire_id = li.id
        LEFT JOIN utilisateur uj ON uj.id = j.utilisateur_id
        WHERE {SousRegistre} AND i.statut = 'termine' AND li.compte IS NOT NULL AND li.theorique IS NOT NULL AND li.compte <> li.theorique
        """;

    private static EcartPsychotrope LireEcart(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetInt64(1), Utc(r.GetDateTime(2)), r.GetString(3),
        r.GetString(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), Texte(r, 8), Texte(r, 9), r.IsDBNull(10) ? null : Utc(r.GetDateTime(10)));

    public async Task<Page<EcartPsychotrope>> EcartsAsync(bool seulementAJustifier, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT {ColonnesEcart}, count(*) OVER () {DepuisEcart} AND (NOT $1 OR j.ligne_inventaire_id IS NULL)
            ORDER BY i.termine_le DESC, li.id LIMIT $2 OFFSET $3
            """);
        cmd.Parameters.AddWithValue(seulementAJustifier);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var liste = new List<EcartPsychotrope>();
        var total = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            liste.Add(LireEcart(r));
            total = (int)r.GetInt64(11);
        }
        return new Page<EcartPsychotrope>(liste, total, page.Page, page.Taille);
    }

    public async Task<EcartPsychotrope?> EcartAsync(long ligneInventaireId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {ColonnesEcart} {DepuisEcart} AND li.id = $1");
        cmd.Parameters.AddWithValue(ligneInventaireId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireEcart(r) : null;
    }

    public Task JustifierEcartAsync(long ligneInventaireId, string justification, long utilisateurId, JournalDansTransaction journal,
        CancellationToken ct = default) =>
        EcrireAsync("""
            INSERT INTO justification_ecart_psychotrope (ligne_inventaire_id, justification, utilisateur_id) VALUES ($1, $2, $3)
            ON CONFLICT (ligne_inventaire_id) DO NOTHING
            """, utilisateurId, journal, ct, "Cet écart vient d’être justifié par un collègue : rechargez.", V(ligneInventaireId), V(justification), V(utilisateurId));

    public async Task<InventaireTrimestriel> InventaireTrimestrielAsync(int annee, int trimestre, CancellationToken ct = default)
    {
        var debut = RegleOrdonnancePsychotrope.DebutTrimestre(annee, trimestre);
        var fin = RegleOrdonnancePsychotrope.FinTrimestre(annee, trimestre);
        // Dernier comptage terminé de chaque lot de psychotrope dans le trimestre (inventaire trimestriel, complet ou d'un rayon)
        await using var cmd = db.CreateCommand($"""
            SELECT DISTINCT ON (li.lot_id) p.nom_commercial, l.numero_lot, l.date_peremption, li.theorique, li.compte, li.compte - li.theorique,
                   j.justification, i.id
            FROM ligne_inventaire li
            JOIN inventaire i ON i.id = li.inventaire_id
            JOIN lot l ON l.id = li.lot_id
            JOIN produit p ON p.id = l.produit_id
            LEFT JOIN justification_ecart_psychotrope j ON j.ligne_inventaire_id = li.id
            WHERE {SousRegistre} AND i.statut = 'termine' AND li.compte IS NOT NULL AND li.theorique IS NOT NULL
              AND i.termine_le >= $1 AND i.termine_le < $2
            ORDER BY li.lot_id, i.termine_le DESC
            """);
        cmd.Parameters.AddWithValue(DebutLocal(debut));
        cmd.Parameters.AddWithValue(DebutLocal(fin.AddDays(1)));
        var lignes = new List<LignePsychotropeInventorie>();
        var inventaires = new HashSet<long>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                lignes.Add(new LignePsychotropeInventorie(r.GetString(0), r.GetString(1), r.GetFieldValue<DateOnly>(2), r.GetInt32(3), r.GetInt32(4),
                    r.GetInt32(5), Texte(r, 6)));
                inventaires.Add(r.GetInt64(7));
            }
        await using var depot = db.CreateCommand("SELECT depose_le FROM depot_inventaire_psychotrope WHERE annee = $1 AND trimestre = $2");
        depot.Parameters.AddWithValue((short)annee);
        depot.Parameters.AddWithValue((short)trimestre);
        var depose = await depot.ExecuteScalarAsync(ct) is DateOnly d ? d : (DateOnly?)null;
        return new InventaireTrimestriel(annee, trimestre, debut, fin, lignes.OrderBy(l => l.Produit).ThenBy(l => l.NumeroLot).ToList(), depose,
            inventaires.Count);
    }

    public Task NoterDepotTrimestreAsync(int annee, int trimestre, DateOnly le, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default) =>
        EcrireAsync("""
            INSERT INTO depot_inventaire_psychotrope (annee, trimestre, depose_le, utilisateur_id) VALUES ($1, $2, $3, $4)
            ON CONFLICT (annee, trimestre) DO NOTHING
            """, utilisateurId, journal, ct, "Le dépôt vient d’être noté par un collègue : rechargez.", V((short)annee), V((short)trimestre), V(le), V(utilisateurId));

    // ---- Décharges des échanges (art. 29) ----------------------------------------------------------------------------------------

    private const string DepuisDecharge = """
        FROM decharge_psychotrope d
        JOIN echange_officine e ON e.id = d.echange_id
        JOIN confrere c ON c.id = e.confrere_id
        JOIN utilisateur u ON u.id = e.utilisateur_id
        LEFT JOIN wilaya w ON w.code = c.wilaya_code
        LEFT JOIN commune co ON co.id = c.commune_id
        LEFT JOIN utilisateur us ON us.id = d.signee_par
        """;

    private const string ColonnesDecharge = """
        d.echange_id, e.numero, d.numero, e.cree_le, e.sens, e.commentaire, u.nom_complet, c.id, c.nom, c.pharmacien,
        NULLIF(concat_ws(', ', c.adresse, co.nom), ''), c.wilaya_code, w.nom, c.numero_agrement, c.numero_ordre, e.notifie_commission_le,
        d.signee_le, us.nom_complet
        """;

    private async Task<List<Decharge>> LireDechargesAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var entetes = new List<(long Id, Func<IReadOnlyList<LigneDecharge>, Decharge> Creer)>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                var (id, numEch, num, le, sens, motif, employe, cid, conf, pharm, adr, wc, wn, agr, ord, notif, signee, signePar) =
                    (r.GetInt64(0), r.GetString(1), r.GetString(2), Utc(r.GetDateTime(3)), r.GetString(4), Texte(r, 5), r.GetString(6), r.GetInt64(7),
                     r.GetString(8), Texte(r, 9), Texte(r, 10), Texte(r, 11), Texte(r, 12), Texte(r, 13), Texte(r, 14), Jour(r, 15), Jour(r, 16), Texte(r, 17));
                entetes.Add((id, l => new Decharge(id, numEch, num, le, sens, motif, employe, cid, conf, pharm, adr, wc, wn, agr, ord, notif, signee, signePar, l)));
            }
        if (entetes.Count == 0) return [];
        await using var lignes = db.CreateCommand("""
            SELECT el.echange_id, p.nom_commercial, dc.nom, p.dosage, p.forme, p.num_enregistrement, l.numero_lot, l.date_peremption, el.quantite
            FROM echange_ligne el JOIN lot l ON l.id = el.lot_id JOIN produit p ON p.id = l.produit_id LEFT JOIN dci dc ON dc.id = p.dci_id
            WHERE el.echange_id = ANY($1) ORDER BY el.echange_id, el.id
            """);
        lignes.Parameters.AddWithValue(entetes.Select(e => e.Id).ToArray());
        var parEchange = new Dictionary<long, List<LigneDecharge>>();
        await using (var r = await lignes.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                if (!parEchange.TryGetValue(r.GetInt64(0), out var liste)) parEchange[r.GetInt64(0)] = liste = [];
                liste.Add(new LigneDecharge(r.GetString(1), Texte(r, 2), Texte(r, 3), Texte(r, 4), Texte(r, 5), r.GetString(6),
                    r.GetFieldValue<DateOnly>(7), r.GetInt32(8)));
            }
        return entetes.Select(e => e.Creer(parEchange.GetValueOrDefault(e.Id) ?? [])).ToList();
    }

    public async Task<Decharge?> DechargeAsync(long echangeId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {ColonnesDecharge} {DepuisDecharge} WHERE d.echange_id = $1");
        cmd.Parameters.AddWithValue(echangeId);
        return (await LireDechargesAsync(cmd, ct)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<Decharge>> DechargesDuMoisAsync(int annee, int mois, CancellationToken ct = default)
    {
        var debut = new DateOnly(annee, mois, 1);
        await using var cmd = db.CreateCommand($"SELECT {ColonnesDecharge} {DepuisDecharge} WHERE e.cree_le >= $1 AND e.cree_le < $2 ORDER BY d.numero");
        cmd.Parameters.AddWithValue(DebutLocal(debut));
        cmd.Parameters.AddWithValue(DebutLocal(debut.AddMonths(1)));
        return await LireDechargesAsync(cmd, ct);
    }

    public async Task<Page<SuiviDecharge>> SuiviDechargesAsync(bool seulementEnAttente, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT d.echange_id, e.numero, d.numero, e.cree_le, e.sens, c.nom, d.signee_le, e.notifie_commission_le, count(*) OVER ()
            FROM decharge_psychotrope d JOIN echange_officine e ON e.id = d.echange_id JOIN confrere c ON c.id = e.confrere_id
            WHERE NOT $1 OR d.signee_le IS NULL OR e.notifie_commission_le IS NULL
            ORDER BY d.numero DESC LIMIT $2 OFFSET $3
            """);
        cmd.Parameters.AddWithValue(seulementEnAttente);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var liste = new List<SuiviDecharge>();
        var total = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            liste.Add(new SuiviDecharge(r.GetInt64(0), r.GetString(1), r.GetString(2), Utc(r.GetDateTime(3)), r.GetString(4), r.GetString(5),
                Jour(r, 6), Jour(r, 7)));
            total = (int)r.GetInt64(8);
        }
        return new Page<SuiviDecharge>(liste, total, page.Page, page.Taille);
    }

    public Task SignerDechargeAsync(long echangeId, DateOnly le, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default) =>
        EcrireAsync("UPDATE decharge_psychotrope SET signee_le = $2, signee_par = $3 WHERE echange_id = $1 AND signee_le IS NULL",
            utilisateurId, journal, ct, "La signature vient d’être notée par un collègue : rechargez.", V(echangeId), V(le), V(utilisateurId));

    // ---- Service fait (art. 11) --------------------------------------------------------------------------------------------------

    private const string RequeteReceptions = """
        SELECT rc.id, rc.date_reception, f.raison_sociale, rc.numero_facture, rc.numero_bl, x.produits, x.boites,
               s.cree_le, us.nom_complet,
               CASE WHEN s.reception_id IS NULL THEN NULL
                    ELSE s.facture_conforme AND s.lots_conformes AND s.quantites_conformes AND s.peremptions_conformes END,
               s.observation, count(*) OVER ()
        FROM (SELECT ms.reception_id, count(DISTINCT l.produit_id)::int AS produits, sum(r.quantite)::int AS boites
              FROM registre_psychotrope r JOIN mouvement_stock ms ON ms.id = r.mouvement_id JOIN lot l ON l.id = r.lot_id
              WHERE r.type_mouvement = 'entree' AND ms.reception_id IS NOT NULL
              GROUP BY ms.reception_id) x
        JOIN reception rc ON rc.id = x.reception_id
        JOIN fournisseur f ON f.id = rc.fournisseur_id
        LEFT JOIN service_fait_reception s ON s.reception_id = rc.id
        LEFT JOIN utilisateur us ON us.id = s.utilisateur_id
        WHERE NOT EXISTS (SELECT 1 FROM echange_officine e WHERE e.reception_id = rc.id)
        """;

    private static ReceptionPsychotropes LireReception(NpgsqlDataReader r) => new(r.GetInt64(0), Utc(r.GetDateTime(1)), r.GetString(2), Texte(r, 3),
        Texte(r, 4), r.GetInt32(5), r.GetInt32(6), r.IsDBNull(7) ? null : Utc(r.GetDateTime(7)), Texte(r, 8), r.IsDBNull(9) ? null : r.GetBoolean(9),
        Texte(r, 10));

    public async Task<Page<ReceptionPsychotropes>> ReceptionsAsync(bool seulementSansServiceFait, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{RequeteReceptions} AND (NOT $1 OR s.reception_id IS NULL) ORDER BY rc.date_reception DESC, rc.id DESC LIMIT $2 OFFSET $3");
        cmd.Parameters.AddWithValue(seulementSansServiceFait);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var liste = new List<ReceptionPsychotropes>();
        var total = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            liste.Add(LireReception(r));
            total = (int)r.GetInt64(11);
        }
        return new Page<ReceptionPsychotropes>(liste, total, page.Page, page.Taille);
    }

    public async Task<ReceptionPsychotropes?> ReceptionAsync(long receptionId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{RequeteReceptions} AND rc.id = $1");
        cmd.Parameters.AddWithValue(receptionId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireReception(r) : null;
    }

    public Task NoterServiceFaitAsync(long receptionId, SaisieServiceFait s, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default) =>
        EcrireAsync("""
            INSERT INTO service_fait_reception (reception_id, facture_conforme, lots_conformes, quantites_conformes, peremptions_conformes,
                observation, utilisateur_id)
            VALUES ($1, $2, $3, $4, $5, $6, $7) ON CONFLICT (reception_id) DO NOTHING
            """, utilisateurId, journal, ct, "Le contrôle vient d’être noté par un collègue : rechargez.", V(receptionId), V(s.FactureConforme),
            V(s.LotsConformes), V(s.QuantitesConformes), V(s.PeremptionsConformes), P(s.Observation, NpgsqlDbType.Text), V(utilisateurId));

    // ---- Signalements à la DSP (loi 23-05) ---------------------------------------------------------------------------------------

    private const string RequeteSignalements = """
        SELECT s.id, s.motif, s.description, s.numero_ordonnance, s.date_prescription, s.medecin_id,
               COALESCE(m.nom || COALESCE(' · ' || m.adresse, ''), s.prescripteur_texte), s.patient_id,
               NULLIF(btrim(concat_ws(' ', pa.nom, pa.prenom)), ''), s.constate_le, u.nom_complet, s.transmis_le, ut.nom_complet,
               s.mode_transmission, count(*) OVER ()
        FROM signalement_dsp s
        JOIN utilisateur u ON u.id = s.utilisateur_id
        LEFT JOIN utilisateur ut ON ut.id = s.transmis_par
        LEFT JOIN medecin m ON m.id = s.medecin_id
        LEFT JOIN patient pa ON pa.id = s.patient_id
        """;

    private static SignalementDsp LireSignalement(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), Texte(r, 3), Jour(r, 4),
        r.IsDBNull(5) ? null : r.GetInt64(5), Texte(r, 6), r.IsDBNull(7) ? null : r.GetInt64(7), Texte(r, 8), Utc(r.GetDateTime(9)), r.GetString(10),
        Jour(r, 11), Texte(r, 12), Texte(r, 13));

    public async Task<Page<SignalementDsp>> SignalementsAsync(bool seulementNonTransmis, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{RequeteSignalements} WHERE NOT $1 OR s.transmis_le IS NULL ORDER BY s.id DESC LIMIT $2 OFFSET $3");
        cmd.Parameters.AddWithValue(seulementNonTransmis);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var liste = new List<SignalementDsp>();
        var total = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            liste.Add(LireSignalement(r));
            total = (int)r.GetInt64(14);
        }
        return new Page<SignalementDsp>(liste, total, page.Page, page.Taille);
    }

    public async Task<SignalementDsp?> SignalementAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{RequeteSignalements} WHERE s.id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireSignalement(r) : null;
    }

    public async Task<long> CreerSignalementAsync(SaisieSignalementDsp s, long utilisateurId, Func<long, JournalDansTransaction> journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        long id;
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO signalement_dsp (motif, description, numero_ordonnance, date_prescription, medecin_id, prescripteur_texte, patient_id,
                constate_le, utilisateur_id)
            VALUES ($1, $2, $3, $4, (SELECT id FROM medecin WHERE id = $5), $6, (SELECT id FROM patient WHERE id = $7), now(), $8) RETURNING id
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(s.Motif!);
            cmd.Parameters.AddWithValue(s.Description!);
            cmd.Parameters.Add(P(s.NumeroOrdonnance, NpgsqlDbType.Text));
            cmd.Parameters.Add(P(s.DatePrescription, NpgsqlDbType.Date));
            cmd.Parameters.Add(P(s.MedecinId, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(P(s.PrescripteurTexte, NpgsqlDbType.Text));
            cmd.Parameters.Add(P(s.PatientId, NpgsqlDbType.Bigint));
            cmd.Parameters.AddWithValue(utilisateurId);
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await JournalAsync(cx, tx, utilisateurId, journal(id), ct);
        await tx.CommitAsync(ct);
        return id;
    }

    public Task NoterTransmissionAsync(long id, DateOnly le, string mode, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default) =>
        EcrireAsync("UPDATE signalement_dsp SET transmis_le = $2, transmis_par = $3, mode_transmission = $4 WHERE id = $1 AND transmis_le IS NULL",
            utilisateurId, journal, ct, "La transmission vient d’être notée par un collègue : rechargez.", V(id), V(le), V(utilisateurId), V(mode));

    public async Task<IReadOnlySet<long>> ProduitsSousRegistreAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default)
    {
        var ids = new HashSet<long>();
        if (produitIds.Count == 0) return ids;
        await using var cmd = db.CreateCommand($"SELECT p.id FROM produit p WHERE p.id = ANY($1) AND {SousRegistre}");
        cmd.Parameters.AddWithValue(produitIds.ToArray());
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) ids.Add(r.GetInt64(0));
        return ids;
    }

    // ---- Rappels -----------------------------------------------------------------------------------------------------------------

    public async Task<(int DechargesASigner, int NotificationsADeposer, int ReceptionsSansServiceFait, int EcartsAJustifier, int SignalementsNonTransmis,
        IReadOnlyList<(int Annee, int Trimestre)> TrimestresDeposes)> CompteursAsync(DateOnly depuis, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT
              (SELECT count(*) FROM decharge_psychotrope d WHERE d.signee_le IS NULL AND d.cree_le >= $1)::int,
              (SELECT count(*) FROM decharge_psychotrope d JOIN echange_officine e ON e.id = d.echange_id
                 WHERE e.notifie_commission_le IS NULL AND d.cree_le >= $1)::int,
              (SELECT count(DISTINCT ms.reception_id) FROM registre_psychotrope r JOIN mouvement_stock ms ON ms.id = r.mouvement_id
                 WHERE r.type_mouvement = 'entree' AND ms.reception_id IS NOT NULL AND r.cree_le >= $1
                   AND NOT EXISTS (SELECT 1 FROM service_fait_reception s WHERE s.reception_id = ms.reception_id)
                   AND NOT EXISTS (SELECT 1 FROM echange_officine e WHERE e.reception_id = ms.reception_id))::int,
              (SELECT count(*) FROM ligne_inventaire li JOIN inventaire i ON i.id = li.inventaire_id JOIN lot l ON l.id = li.lot_id
                 JOIN produit p ON p.id = l.produit_id
                 WHERE {SousRegistre} AND i.statut = 'termine' AND li.compte IS NOT NULL AND li.theorique IS NOT NULL AND li.compte <> li.theorique
                   AND i.termine_le >= $1
                   AND NOT EXISTS (SELECT 1 FROM justification_ecart_psychotrope j WHERE j.ligne_inventaire_id = li.id))::int,
              (SELECT count(*) FROM signalement_dsp WHERE transmis_le IS NULL)::int,
              (SELECT COALESCE(array_agg(annee * 10 + trimestre), ARRAY[]::int[]) FROM depot_inventaire_psychotrope)
            """);
        cmd.Parameters.AddWithValue(DebutLocal(depuis));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        var deposes = r.GetFieldValue<int[]>(5).Select(v => (v / 10, v % 10)).ToList();
        return (r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), deposes);
    }
}
