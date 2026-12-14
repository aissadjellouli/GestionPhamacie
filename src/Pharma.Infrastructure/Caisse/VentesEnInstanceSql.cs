using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;
using Pharma.Infrastructure.Lecture;

namespace Pharma.Infrastructure.Caisse;

/// <summary>
/// Vente en instance d'ordonnance (script 229) : instances, lignes, sortie et remise en stock (mouvements « instance_sortie » et
/// « instance_retour »), réglages ; chaque écriture et son journal en une transaction.
/// </summary>
public sealed class VentesEnInstanceSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null) : IVentesEnInstance
{
    private static NpgsqlParameter P(object? valeur, NpgsqlDbType type) => new() { Value = valeur ?? DBNull.Value, NpgsqlDbType = type };
    /// <summary>Texte cherché dans un LIKE : \, % et _ pris à la lettre.</summary>
    private static string? Like(string? t) => t?.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public async Task<ParametresInstance> ParametresAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT instances_max_par_patient, montant_max_par_patient, duree_max_jours, tiers_payant_avant_ordonnance, tiers_payant_reste_ordonnance
            FROM parametre_instance WHERE id = 1
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new ParametresInstance(r.GetInt32(0), r.GetDecimal(1), r.GetInt32(2), r.GetBoolean(3), r.GetBoolean(4)) : new ParametresInstance();
    }

    public async Task EnregistrerParametresAsync(ParametresInstance p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO parametre_instance (id, instances_max_par_patient, montant_max_par_patient, duree_max_jours, tiers_payant_avant_ordonnance,
                                            tiers_payant_reste_ordonnance, modifie_le, modifie_par)
            VALUES (1, $1, $2, $3, $4, $6, now(), $5)
            ON CONFLICT (id) DO UPDATE SET instances_max_par_patient = $1, montant_max_par_patient = $2, duree_max_jours = $3,
                tiers_payant_avant_ordonnance = $4, tiers_payant_reste_ordonnance = $6, modifie_le = now(), modifie_par = $5
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(p.InstancesMaxParPatient);
            cmd.Parameters.AddWithValue(p.MontantMaxParPatient);
            cmd.Parameters.AddWithValue(p.DureeMaxJours);
            cmd.Parameters.AddWithValue(p.TiersPayantAvantOrdonnance);
            cmd.Parameters.AddWithValue(utilisateurId);
            cmd.Parameters.AddWithValue(p.TiersPayantResteOrdonnance);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    public async Task<bool> PatientExisteAsync(long patientId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT EXISTS (SELECT 1 FROM patient WHERE id = $1)");
        cmd.Parameters.AddWithValue(patientId);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<SituationPatientInstance> SituationPatientAsync(long patientId, CancellationToken ct = default)
    {
        var liste = await LireAsync("WHERE i.patient_id = $1 AND i.statut = 'ouverte'", c => c.Parameters.AddWithValue(patientId), "ORDER BY i.date_limite, i.id", ct);
        return new SituationPatientInstance(liste.Count, liste.Sum(i => i.Valeur), liste);
    }

    public async Task<Instance?> InstanceAsync(long id, CancellationToken ct = default) =>
        (await LireAsync("WHERE i.id = $1", c => c.Parameters.AddWithValue(id), "", ct)).FirstOrDefault();

    public async Task<int> EchuesAsync(DateOnly aujourdhui, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT count(*)::int FROM vente_instance WHERE statut = 'ouverte' AND date_limite < $1");
        cmd.Parameters.AddWithValue(aujourdhui);
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // Colonnes d'une instance ; la valeur et les boîtes sont celles des lignes encore en instance (toutes, pour une instance close)
    private const string Colonnes = """
        i.id, i.numero, i.patient_id, trim(concat_ws(' ', pa.nom, pa.prenom)), i.statut, i.date_limite, i.prolongations,
        coalesce((SELECT sum(l.quantite * l.prix_unitaire) FROM vente_instance_ligne l WHERE l.instance_id = i.id), 0),
        coalesce((SELECT sum(l.quantite) FROM vente_instance_ligne l WHERE l.instance_id = i.id), 0)::int,
        i.cree_le, i.utilisateur_id, u.nom_complet, i.commentaire, i.motif_cloture, i.cloture_le, i.vente_id, v.numero
        """;
    private const string Jointures = """
        FROM vente_instance i
        JOIN patient pa ON pa.id = i.patient_id
        JOIN utilisateur u ON u.id = i.utilisateur_id
        LEFT JOIN vente v ON v.id = i.vente_id
        """;

    private static Instance Lire(NpgsqlDataReader r, IReadOnlyList<LigneInstance> lignes) => new(
        r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.GetString(4), r.GetFieldValue<DateOnly>(5), r.GetInt32(6),
        r.GetDecimal(7), r.GetInt32(8), r.GetDateTime(9), r.GetInt64(10), r.GetString(11), r.IsDBNull(12) ? null : r.GetString(12),
        r.IsDBNull(13) ? null : r.GetString(13), r.IsDBNull(14) ? null : r.GetDateTime(14), r.IsDBNull(15) ? null : r.GetInt64(15),
        r.IsDBNull(16) ? null : r.GetString(16), lignes);

    private async Task<List<Instance>> LireAsync(string where, Action<NpgsqlCommand> parametres, string ordre, CancellationToken ct)
    {
        var bruts = new List<(long Id, Func<IReadOnlyList<LigneInstance>, Instance> Fabriquer)>();
        await using (var cmd = db.CreateCommand($"SELECT {Colonnes} {Jointures} {where} {ordre}"))
        {
            parametres(cmd);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var id = r.GetInt64(0);
                var instance = Lire(r, []);
                bruts.Add((id, lignes => instance with { Lignes = lignes }));
            }
        }
        var parInstance = await LignesAsync(bruts.Select(b => b.Id).ToList(), ct);
        return bruts.Select(b => b.Fabriquer(parInstance.GetValueOrDefault(b.Id) ?? [])).ToList();
    }

    private async Task<Dictionary<long, List<LigneInstance>>> LignesAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        var resultat = new Dictionary<long, List<LigneInstance>>();
        if (ids.Count == 0) return resultat;
        await using var cmd = db.CreateCommand("""
            SELECT l.instance_id, l.id, l.produit_id, p.nom_commercial, l.lot_id, lo.numero_lot, lo.date_peremption, l.quantite, l.prix_unitaire,
                   l.cree_le, l.sort, l.motif_sort
            FROM vente_instance_ligne l
            JOIN produit p ON p.id = l.produit_id
            JOIN lot lo ON lo.id = l.lot_id
            WHERE l.instance_id = ANY ($1)
            ORDER BY l.instance_id, l.id
            """);
        cmd.Parameters.AddWithValue(ids.ToArray());
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var id = r.GetInt64(0);
            if (!resultat.TryGetValue(id, out var liste)) resultat[id] = liste = [];
            liste.Add(new LigneInstance(r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetInt64(4), r.GetString(5), r.GetFieldValue<DateOnly>(6),
                r.GetInt32(7), r.GetDecimal(8), r.GetDateTime(9), r.IsDBNull(10) ? null : r.GetString(10), r.IsDBNull(11) ? null : r.GetString(11)));
        }
        return resultat;
    }

    public async Task<PageInstances> InstancesAsync(FiltreInstances f, DateOnly aujourdhui, DemandePage page, CancellationToken ct = default)
    {
        // $1 aujourd'hui ; filtres facultatifs en paramètres typés (NULL : sans filtre)
        const string Filtre = """
            WHERE CASE $2::text WHEN 'ouvertes' THEN i.statut = 'ouverte'
                                WHEN 'echues' THEN i.statut = 'ouverte' AND i.date_limite < $1
                                WHEN 'closes' THEN i.statut <> 'ouverte'
                                ELSE true END
              AND ($3::bigint IS NULL OR i.patient_id = $3)
              AND ($4::text IS NULL OR sans_accent(pa.nom || ' ' || coalesce(pa.prenom, '')) ILIKE '%' || sans_accent($4) || '%' ESCAPE '\')
              AND ($5::text IS NULL OR EXISTS (SELECT 1 FROM vente_instance_ligne l JOIN produit p ON p.id = l.produit_id
                                               WHERE l.instance_id = i.id AND sans_accent(p.nom_commercial) ILIKE '%' || sans_accent($5) || '%' ESCAPE '\'))
              AND ($6::date IS NULL OR i.cree_le::date >= $6)
              AND ($7::date IS NULL OR i.cree_le::date <= $7)
            """;
        void Parametres(NpgsqlCommand c)
        {
            c.Parameters.AddWithValue(aujourdhui);
            c.Parameters.Add(P(f.Etat, NpgsqlDbType.Text));
            c.Parameters.Add(P(f.PatientId, NpgsqlDbType.Bigint));
            c.Parameters.Add(P(Like(f.Patient), NpgsqlDbType.Text));
            c.Parameters.Add(P(Like(f.Produit), NpgsqlDbType.Text));
            c.Parameters.Add(P(f.Du, NpgsqlDbType.Date));
            c.Parameters.Add(P(f.Au, NpgsqlDbType.Date));
        }

        // Ouvertes en tête, la date limite la plus proche d'abord ; puis les closes, les plus récentes d'abord
        var ids = new List<long>();
        var total = 0;
        await using (var cmd = db.CreateCommand($"""
            SELECT i.id, {PaginationSql.Total} {Jointures} {Filtre}
            ORDER BY (i.statut = 'ouverte') DESC, CASE WHEN i.statut = 'ouverte' THEN i.date_limite END, i.cree_le DESC, i.id DESC
            {PaginationSql.Limite(8)}
            """))
        {
            Parametres(cmd);
            PaginationSql.Parametres(cmd, page);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) { ids.Add(r.GetInt64(0)); total = r.GetInt32(1); }
        }
        var lues = ids.Count == 0 ? [] : await LireAsync("WHERE i.id = ANY ($1)", c => c.Parameters.AddWithValue(ids.ToArray()), "", ct);
        var ordonnees = ids.Select(id => lues.First(x => x.Id == id)).ToList();

        decimal encoursFiltre, encoursTotal;
        int ouvertes, echues;
        await using (var cmd = db.CreateCommand($"""
            SELECT coalesce(sum(l.quantite * l.prix_unitaire) FILTER (WHERE i.statut = 'ouverte'), 0)
            {Jointures} JOIN vente_instance_ligne l ON l.instance_id = i.id {Filtre}
            """))
        {
            Parametres(cmd);
            encoursFiltre = (decimal)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await using (var cmd = db.CreateCommand("""
            SELECT coalesce((SELECT sum(l.quantite * l.prix_unitaire) FROM vente_instance i JOIN vente_instance_ligne l ON l.instance_id = i.id WHERE i.statut = 'ouverte'), 0),
                   (SELECT count(*)::int FROM vente_instance WHERE statut = 'ouverte'),
                   (SELECT count(*)::int FROM vente_instance WHERE statut = 'ouverte' AND date_limite < $1)
            """))
        {
            cmd.Parameters.AddWithValue(aujourdhui);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            (encoursTotal, ouvertes, echues) = (r.GetDecimal(0), r.GetInt32(1), r.GetInt32(2));
        }
        return new PageInstances(new Page<Instance>(ordonnees, total, page.Page, page.Taille), encoursFiltre, encoursTotal, ouvertes, echues);
    }

    public async Task<PriseEcrite> EcrirePriseAsync(PriseAEcrire p, Func<PriseEcrite, JournalDansTransaction> journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);

        // Vente en attente reprise par ce poste, prise en instance (correction du 2026-12-11) : supprimée dans cette transaction, comme à
        // l'encaissement (même verrou, en premier comme dans VentesEcritureSql) ; tenue par un autre poste : refus, rien n'est pris
        if (p.RepriseAttenteId is { } reprise)
            await VentesEcritureSql.TerminerRepriseAsync(cx, tx, reprise, p.Poste, ct);

        // Même ordre de verrous que l'encaissement (VentesEcritureSql) : produits par id croissant, puis lots par id croissant, puis
        // l'instance, puis la fiche du patient. qarib_stock_libre est ainsi lu sous verrou du produit, et une prise ne peut pas
        // s'interbloquer (40P01) avec une vente des mêmes produits (correction du 2026-12-11, relecture des lots 3 et 5).
        await using (var verrou = new NpgsqlCommand("SELECT id FROM produit WHERE id = ANY($1) ORDER BY id FOR UPDATE", cx, tx))
        {
            verrou.Parameters.AddWithValue(p.Lignes.Select(l => l.ProduitId).Distinct().ToArray());
            await verrou.ExecuteNonQueryAsync(ct);
        }
        await using (var verrou = new NpgsqlCommand("SELECT id FROM lot WHERE id = ANY($1) ORDER BY id FOR UPDATE", cx, tx))
        {
            verrou.Parameters.AddWithValue(p.Lignes.Select(l => l.LotId).Distinct().ToArray());
            await verrou.ExecuteNonQueryAsync(ct);
        }
        var aujourdhui = p.Aujourdhui ?? DateOnly.FromDateTime(DateTime.Now);
        (long, string, DateOnly)? existante = null;
        if (p.InstanceId is { } instanceId)
        {
            await using var cmd = new NpgsqlCommand(
                "SELECT numero, date_limite, statut FROM vente_instance WHERE id = $1 AND patient_id = $2 FOR UPDATE", cx, tx);
            cmd.Parameters.AddWithValue(instanceId);
            cmd.Parameters.AddWithValue(p.PatientId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new RegleMetierException("Instance introuvable pour ce patient.", "instance");
            existante = (instanceId, r.GetString(0), r.GetFieldValue<DateOnly>(1));
            RegleInstance.VerifierOuverte(r.GetString(2), r.GetString(0));
            // Relue sous verrou (relecture du 2026-12-11) : échue entre la lecture et l'écriture, elle n'accepte plus de boîtes
            RegleInstance.VerifierAjoutPossible(r.GetString(0), r.GetFieldValue<DateOnly>(1), aujourdhui);
        }

        // Fiche du patient verrouillée : deux prises simultanées pour le même patient ne dépassent pas ensemble les limites du titulaire
        await using (var verrou = new NpgsqlCommand("SELECT 1 FROM patient WHERE id = $1 FOR UPDATE", cx, tx))
        {
            verrou.Parameters.AddWithValue(p.PatientId);
            if (await verrou.ExecuteScalarAsync(ct) is null) throw new RegleMetierException("Patient introuvable.", "patient");
        }
        int ouvertes;
        decimal encours;
        (string Numero, DateOnly Limite)? echue;
        await using (var relire = new NpgsqlCommand("""
            SELECT (SELECT count(*)::int FROM vente_instance WHERE patient_id = $1 AND statut = 'ouverte'),
                   coalesce((SELECT sum(l.quantite * l.prix_unitaire) FROM vente_instance i JOIN vente_instance_ligne l ON l.instance_id = i.id
                             WHERE i.patient_id = $1 AND i.statut = 'ouverte'), 0),
                   (SELECT numero FROM vente_instance WHERE patient_id = $1 AND statut = 'ouverte' AND date_limite < $2 ORDER BY date_limite, id LIMIT 1),
                   (SELECT min(date_limite) FROM vente_instance WHERE patient_id = $1 AND statut = 'ouverte' AND date_limite < $2)
            """, cx, tx))
        {
            relire.Parameters.AddWithValue(p.PatientId);
            relire.Parameters.AddWithValue(aujourdhui);
            await using var r = await relire.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            (ouvertes, encours) = (r.GetInt32(0), r.GetDecimal(1));
            echue = r.IsDBNull(2) ? null : (r.GetString(2), r.GetFieldValue<DateOnly>(3));
        }
        var valeur = p.Lignes.Sum(l => l.PrixUnitaire * l.Quantite);
        // Instance échue relue sous verrou (relecture du 2026-12-11) : le refus renvoie vers elle, comme à la lecture
        RegleInstance.VerifierLimites(p.Limites, ouvertes, p.InstanceId is null, encours, valeur, echue);

        long id;
        string numero;
        DateOnly limite;
        if (existante is { } e)
            (id, numero, limite) = e;
        else
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO vente_instance (patient_id, date_limite, commentaire, utilisateur_id) VALUES ($1, $2, $3, $4) RETURNING id, numero
                """, cx, tx);
            cmd.Parameters.AddWithValue(p.PatientId);
            cmd.Parameters.AddWithValue(p.DateLimite);
            cmd.Parameters.Add(P(p.Commentaire, NpgsqlDbType.Text));
            cmd.Parameters.AddWithValue(p.UtilisateurId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            (id, numero, limite) = (r.GetInt64(0), r.GetString(1), p.DateLimite);
        }

        var reference = $"Instance d'ordonnance {numero}";
        // Base sans le script 234 (pas de table vente_instance_boite, pas de statut « en_instance ») : boîtes scannées ignorées, sauf si
        // le scan est obligatoire (refus clair plutôt qu'une erreur de la base ; relecture du 2026-12-11)
        bool boitesGardees;
        await using (var present = new NpgsqlCommand("SELECT to_regclass('public.vente_instance_boite') IS NOT NULL", cx, tx))
            boitesGardees = (bool)(await present.ExecuteScalarAsync(ct))!;
        // Scan obligatoire (réglage du titulaire, parametre_tracabilite.boite_obligatoire) : chaque boîte prise en instance est scannée,
        // comme à la vente (script 234)
        await using (var obligatoire = new NpgsqlCommand("SELECT COALESCE((SELECT boite_obligatoire FROM parametre_tracabilite WHERE id = 1), false)", cx, tx))
        {
            var scanObligatoire = (bool)(await obligatoire.ExecuteScalarAsync(ct))!;
            if (scanObligatoire && p.Lignes.FirstOrDefault(l => (l.Boites?.Count ?? 0) != l.Quantite) is { } nonScannee)
                throw new RegleMetierException($"{nonScannee.Produit} : chaque boîte prise en instance doit être scannée (réglage du titulaire).", "boites");
            if (scanObligatoire && !boitesGardees)
                throw new RegleMetierException("Les boîtes scannées ne peuvent pas encore être gardées avec une instance : la base de la pharmacie "
                    + "n’est pas à jour (script 234). Faites mettre à jour la base, ou retirez le scan obligatoire le temps de la mise à jour.", "boites");
        }
        foreach (var l in p.Lignes)
        {
            // Relu sous verrou : le stock, le blocage ou la péremption ont pu changer depuis la saisie
            await using (var controle = new NpgsqlCommand("""
                SELECT quantite_disponible, bloque, date_peremption < current_date FROM lot WHERE id = $1 AND produit_id = $2 FOR UPDATE
                """, cx, tx))
            {
                controle.Parameters.AddWithValue(l.LotId);
                controle.Parameters.AddWithValue(l.ProduitId);
                await using var r = await controle.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) throw new RegleMetierException($"{l.Produit} : lot introuvable.", "lot");
                if (r.GetBoolean(1)) throw new RegleMetierException($"{l.Produit}, lot {l.NumeroLot} : lot bloqué.", "lot");
                if (r.GetBoolean(2)) throw new RegleMetierException($"{l.Produit}, lot {l.NumeroLot} : lot périmé.", "lot");
                if (r.GetInt32(0) < l.Quantite)
                    throw new RegleMetierException($"{l.Produit}, lot {l.NumeroLot} : le stock vient de changer ({r.GetInt32(0)} boîte(s)).", "quantite");
            }
            // Boîtes identifiées (script 234) : relues sous verrou (du lot, en stock), « en_instance », événement tracé avant le mouvement de stock
            foreach (var b in boitesGardees ? l.Boites ?? [] : [])
            {
                await using (var lire = new NpgsqlCommand("SELECT lot_id, statut FROM boite WHERE id = $1 FOR UPDATE", cx, tx))
                {
                    lire.Parameters.AddWithValue(b);
                    await using var r = await lire.ExecuteReaderAsync(ct);
                    if (!await r.ReadAsync(ct) || r.GetInt64(0) != l.LotId)
                        throw new RegleMetierException($"{l.Produit} : une boîte scannée n’appartient pas au lot {l.NumeroLot}.", "boites");
                    if (r.GetString(1) != "en_stock")
                        throw new RegleMetierException($"{l.Produit} : une boîte scannée n’est plus en stock ({r.GetString(1)}) : rescannez.", "boites");
                }
                await using var maj = new NpgsqlCommand("""
                    WITH b AS (UPDATE boite SET statut = 'en_instance' WHERE id = $1 RETURNING id)
                    INSERT INTO boite_evenement (boite_id, type, patient_id, utilisateur_id, commentaire) SELECT id, 'instance', $2, $3, $4 FROM b
                    """, cx, tx);
                maj.Parameters.AddWithValue(b);
                maj.Parameters.AddWithValue(p.PatientId);
                maj.Parameters.AddWithValue(p.UtilisateurId);
                maj.Parameters.AddWithValue($"Prise en instance d'ordonnance {numero}");
                await maj.ExecuteNonQueryAsync(ct);
            }
            await using (var dec = new NpgsqlCommand("UPDATE lot SET quantite_disponible = quantite_disponible - $2 WHERE id = $1", cx, tx))
            {
                dec.Parameters.AddWithValue(l.LotId);
                dec.Parameters.AddWithValue(l.Quantite);
                await dec.ExecuteNonQueryAsync(ct);
            }
            long mouvement;
            await using (var mv = new NpgsqlCommand("""
                INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES ($1, 'instance_sortie', $2, $3, $4) RETURNING id
                """, cx, tx))
            {
                mv.Parameters.AddWithValue(l.LotId);
                mv.Parameters.AddWithValue(-l.Quantite);
                mv.Parameters.AddWithValue(reference);
                mv.Parameters.AddWithValue(p.UtilisateurId);
                mouvement = (long)(await mv.ExecuteScalarAsync(ct))!;
            }
            long ligneId;
            // Raison du lot servi (script 238) : colonne écrite seulement quand une raison est donnée
            await using (var ins = new NpgsqlCommand(l.RaisonLot is null ? """
                INSERT INTO vente_instance_ligne (instance_id, lot_id, produit_id, quantite, prix_unitaire, mouvement_id, utilisateur_id)
                VALUES ($1, $2, $3, $4, $5, $6, $7) RETURNING id
                """ : """
                INSERT INTO vente_instance_ligne (instance_id, lot_id, produit_id, quantite, prix_unitaire, mouvement_id, utilisateur_id, raison_lot)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8) RETURNING id
                """, cx, tx))
            {
                ins.Parameters.AddWithValue(id);
                ins.Parameters.AddWithValue(l.LotId);
                ins.Parameters.AddWithValue(l.ProduitId);
                ins.Parameters.AddWithValue(l.Quantite);
                ins.Parameters.AddWithValue(l.PrixUnitaire);
                ins.Parameters.AddWithValue(mouvement);
                ins.Parameters.AddWithValue(p.UtilisateurId);
                if (l.RaisonLot is { } raison) ins.Parameters.AddWithValue(raison);
                ligneId = (long)(await ins.ExecuteScalarAsync(ct))!;
            }
            if (boitesGardees && l.Boites is { Count: > 0 } boites)
            {
                await using var lien = new NpgsqlCommand("INSERT INTO vente_instance_boite (ligne_id, boite_id) SELECT $1, unnest($2)", cx, tx);
                lien.Parameters.AddWithValue(ligneId);
                lien.Parameters.AddWithValue(boites.ToArray());
                await lien.ExecuteNonQueryAsync(ct);
            }
        }

        // Stock mis de côté pour une ordonnance Tracodex Qarib (script 215) : jamais pris en instance
        await using (var qarib = new NpgsqlCommand("""
            SELECT p.nom_commercial FROM produit p WHERE p.id = ANY ($1) AND qarib_stock_libre(p.id) < 0 ORDER BY p.nom_commercial LIMIT 1
            """, cx, tx))
        {
            qarib.Parameters.AddWithValue(p.Lignes.Select(l => l.ProduitId).Distinct().ToArray());
            if (await qarib.ExecuteScalarAsync(ct) is string nom)
                throw new RegleMetierException($"{nom} : boîtes réservées pour une ordonnance Tracodex Qarib, elles ne peuvent pas être prises en instance.", "quantite");
        }

        var ecrite = new PriseEcrite(id, numero, p.InstanceId is null, valeur, limite);
        var j = journal(ecrite);
        await Securite.JournalSql.EcrireAsync(cx, tx, p.UtilisateurId, j.Action, j.TableCible, j.EnregistrementId, j.Details, j.PermissionCode, ct,
            autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
        return ecrite;
    }

    public async Task ProlongerAsync(long id, DateOnly nouvelleLimite, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE vente_instance SET date_limite = $2, prolongations = prolongations + 1 WHERE id = $1 AND statut = 'ouverte'
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(nouvelleLimite);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) throw new RegleMetierException("Cette instance vient d’être close.", "statut");
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    public async Task CloreAsync(ClotureAEcrire c, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        string numero;
        await using (var cmd = new NpgsqlCommand("SELECT numero, statut FROM vente_instance WHERE id = $1 FOR UPDATE", cx, tx))
        {
            cmd.Parameters.AddWithValue(c.InstanceId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new RegleMetierException("Instance introuvable.");
            numero = r.GetString(0);
            RegleInstance.VerifierOuverte(r.GetString(1), numero);
        }
        var sortRemise = c.Statut == RegleInstance.Annulee ? RegleInstance.SortAnnulee : RegleInstance.SortRendue;
        await RemettreEtSolderAsync(cx, tx, c.InstanceId, numero, c.LignesRemisesEnStock, sortRemise, RegleInstance.SortPerdue, c.Motif, c.UtilisateurId, ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE vente_instance SET statut = $2, motif_cloture = $3, cloture_le = now(), cloture_par = $4 WHERE id = $1
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(c.InstanceId);
            cmd.Parameters.AddWithValue(c.Statut);
            cmd.Parameters.AddWithValue(c.Motif);
            cmd.Parameters.AddWithValue(c.UtilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, c.UtilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Sort de chaque ligne encore en instance : remise en stock (mouvement « instance_retour ») pour les lignes choisies, sinon l'autre
    /// sort (perte avec motif). Aussi appelé par l'encaissement de la reprise, dans sa transaction. Boîtes identifiées (script 234) : de
    /// nouveau « en_stock » avec la ligne remise, « perdue » sinon ; renvoyées par lot (la reprise les rattache aux lignes de la vente).
    /// </summary>
    internal static async Task<Dictionary<long, List<long>>> RemettreEtSolderAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long instanceId,
        string numero, IReadOnlySet<long> remises, string sortRemise, string sortAutre, string? motif, long utilisateurId, CancellationToken ct)
    {
        var boitesRemises = new Dictionary<long, List<long>>();
        // Script 234 pas encore passé : aucune boîte gardée avec une instance
        bool avecBoites;
        await using (var existe = new NpgsqlCommand("SELECT to_regclass('public.vente_instance_boite') IS NOT NULL", cx, tx))
            avecBoites = (bool)(await existe.ExecuteScalarAsync(ct))!;
        var lignes = new List<(long Id, long LotId, int Quantite)>();
        await using (var cmd = new NpgsqlCommand("SELECT id, lot_id, quantite FROM vente_instance_ligne WHERE instance_id = $1 AND sort IS NULL ORDER BY id FOR UPDATE", cx, tx))
        {
            cmd.Parameters.AddWithValue(instanceId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) lignes.Add((r.GetInt64(0), r.GetInt64(1), r.GetInt32(2)));
        }
        foreach (var l in lignes)
        {
            long? retour = null;
            var remise = remises.Contains(l.Id);
            // Boîtes de la ligne encore en instance : en stock (remise) ou perdues, événement tracé avant le mouvement de stock
            if (avecBoites)
            await using (var boites = new NpgsqlCommand("""
                WITH b AS (UPDATE boite SET statut = $2
                           WHERE id IN (SELECT boite_id FROM vente_instance_boite WHERE ligne_id = $1) AND statut = 'en_instance' RETURNING id),
                     e AS (INSERT INTO boite_evenement (boite_id, type, utilisateur_id, commentaire) SELECT id, 'instance', $3, $4 FROM b)
                SELECT coalesce(array_agg(id ORDER BY id), '{}') FROM b
                """, cx, tx))
            {
                boites.Parameters.AddWithValue(l.Id);
                boites.Parameters.AddWithValue(remise ? "en_stock" : "perdue");
                boites.Parameters.AddWithValue(utilisateurId);
                boites.Parameters.AddWithValue(remise ? $"Remise en stock, instance d'ordonnance {numero}" : $"Perdue, instance d'ordonnance {numero}");
                if (await boites.ExecuteScalarAsync(ct) is long[] { Length: > 0 } ids && remise)
                {
                    if (!boitesRemises.TryGetValue(l.LotId, out var liste)) boitesRemises[l.LotId] = liste = [];
                    liste.AddRange(ids);
                }
            }
            if (remise)
            {
                await using (var inc = new NpgsqlCommand("UPDATE lot SET quantite_disponible = quantite_disponible + $2 WHERE id = $1", cx, tx))
                {
                    inc.Parameters.AddWithValue(l.LotId);
                    inc.Parameters.AddWithValue(l.Quantite);
                    await inc.ExecuteNonQueryAsync(ct);
                }
                await using var mv = new NpgsqlCommand("""
                    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES ($1, 'instance_retour', $2, $3, $4) RETURNING id
                    """, cx, tx);
                mv.Parameters.AddWithValue(l.LotId);
                mv.Parameters.AddWithValue(l.Quantite);
                mv.Parameters.AddWithValue($"Instance d'ordonnance {numero}");
                mv.Parameters.AddWithValue(utilisateurId);
                retour = (long)(await mv.ExecuteScalarAsync(ct))!;
            }
            await using var maj = new NpgsqlCommand("""
                UPDATE vente_instance_ligne SET sort = $2, mouvement_retour_id = $3, motif_sort = $4, sort_le = now(), sort_par = $5 WHERE id = $1
                """, cx, tx);
            maj.Parameters.AddWithValue(l.Id);
            maj.Parameters.AddWithValue(remise ? sortRemise : sortAutre);
            maj.Parameters.Add(P(retour, NpgsqlDbType.Bigint));
            maj.Parameters.Add(P(remise ? null : motif, NpgsqlDbType.Text));
            maj.Parameters.AddWithValue(utilisateurId);
            await maj.ExecuteNonQueryAsync(ct);
        }
        return boitesRemises;
    }
}
