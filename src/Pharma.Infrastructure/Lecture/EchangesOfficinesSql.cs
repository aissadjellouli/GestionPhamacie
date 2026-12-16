using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Échanges entre officines (script 222) : fiches des confrères, échanges (don : lot, mouvement « echange_donne », boîtes cédées ;
/// réception : réception et lot chez le grossiste technique, mouvement « echange_recu »), règlements, balance. Le registre des
/// psychotropes est tenu par le déclencheur des mouvements. Tables en ajout seul (déclencheurs du 222).
/// </summary>
public sealed class EchangesOfficinesSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null) : IEchangesOfficines
{
    private static readonly System.Text.Json.JsonSerializerOptions JsonRemise =
        new(System.Text.Json.JsonSerializerDefaults.Web) { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower };

    private const string ColonnesConfrere = """
        c.id, c.nom, c.pharmacien, c.adresse, c.wilaya_code, w.nom, c.commune_id, co.nom, c.telephone, c.email, c.equipe_tracodex, c.note, c.actif,
        echange_solde(c.id, 'infinity'), c.officine_reseau, c.officine_legere, c.relation_etat, c.relation_legere,
        (SELECT x.nom FROM confrere x WHERE x.id = (to_jsonb(c) ->> 'relation_conflit_id')::bigint),
        c.numero_agrement, c.numero_ordre
        """;
    private const string DepuisConfrere = "FROM confrere c LEFT JOIN wilaya w ON w.code = c.wilaya_code LEFT JOIN commune co ON co.id = c.commune_id";

    private static Confrere LireConfrere(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), Texte(r, 2), Texte(r, 3), Texte(r, 4), Texte(r, 5),
        r.IsDBNull(6) ? null : r.GetInt32(6), Texte(r, 7), Texte(r, 8), Texte(r, 9), r.GetBoolean(10), Texte(r, 11), r.GetBoolean(12), r.GetDecimal(13),
        r.IsDBNull(14) ? null : r.GetGuid(14), r.GetBoolean(15), Texte(r, 16), r.IsDBNull(17) ? null : r.GetGuid(17), Texte(r, 18), Texte(r, 19), Texte(r, 20));

    private static string? Texte(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static NpgsqlParameter P(object? valeur, NpgsqlDbType type) => new() { Value = valeur ?? DBNull.Value, NpgsqlDbType = type };

    public async Task<Page<Confrere>> ConfreresAsync(string? texte, bool inactifs, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT {ColonnesConfrere}, {PaginationSql.Total}
            {DepuisConfrere}
            WHERE ($1::text IS NULL OR c.nom ILIKE '%' || $1 || '%' OR c.pharmacien ILIKE '%' || $1 || '%' OR co.nom ILIKE '%' || $1 || '%'
                   OR w.nom ILIKE '%' || $1 || '%' OR c.wilaya_code = $1)
              AND ($2 OR c.actif)
            ORDER BY c.actif DESC, lower(c.nom), c.id {PaginationSql.Limite(3)}
            """);
        cmd.Parameters.Add(P(texte, NpgsqlDbType.Text));
        cmd.Parameters.Add(P(inactifs, NpgsqlDbType.Boolean));
        PaginationSql.Parametres(cmd, page);
        return await PaginationSql.LireAsync(cmd, page, 21, LireConfrere, ct);   // colonne du total après les 21 colonnes de la fiche (scripts 235, 238 et 250)
    }

    public async Task<Confrere?> ConfrereAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {ColonnesConfrere} {DepuisConfrere} WHERE c.id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireConfrere(r) : null;
    }

    public async Task<long> EnregistrerConfrereAsync(long? id, SaisieConfrere s, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        long cle;
        try
        {
            await using var cmd = new NpgsqlCommand(id is null
                ? """
                  INSERT INTO confrere (nom, pharmacien, adresse, wilaya_code, commune_id, telephone, email, equipe_tracodex, note, cree_par,
                      numero_agrement, numero_ordre)
                  VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $12, $13) RETURNING id
                  """
                : """
                  UPDATE confrere SET nom = $1, pharmacien = $2, adresse = $3, wilaya_code = $4, commune_id = $5, telephone = $6, email = $7,
                         equipe_tracodex = $8, note = $9, modifie_par = $10, modifie_le = now(), numero_agrement = $12, numero_ordre = $13
                  WHERE id = $11 RETURNING id
                  """, cx, tx);
            cmd.Parameters.Add(P(s.Nom, NpgsqlDbType.Text));
            cmd.Parameters.Add(P(s.Pharmacien, NpgsqlDbType.Text));
            cmd.Parameters.Add(P(s.Adresse, NpgsqlDbType.Text));
            cmd.Parameters.Add(P(s.WilayaCode, NpgsqlDbType.Text));
            cmd.Parameters.Add(P(s.CommuneId, NpgsqlDbType.Integer));
            cmd.Parameters.Add(P(s.Telephone, NpgsqlDbType.Text));
            cmd.Parameters.Add(P(s.Email, NpgsqlDbType.Text));
            cmd.Parameters.Add(P(s.EquipeTracodex, NpgsqlDbType.Boolean));
            cmd.Parameters.Add(P(s.Note, NpgsqlDbType.Text));
            cmd.Parameters.Add(P(utilisateurId, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(P(id, NpgsqlDbType.Bigint));   // $11 : sans objet à la création
            cmd.Parameters.Add(P(s.NumeroAgrement, NpgsqlDbType.Text));
            cmd.Parameters.Add(P(s.NumeroOrdre, NpgsqlDbType.Text));
            cle = (long)(await cmd.ExecuteScalarAsync(ct) ?? throw new RegleMetierException("Confrère introuvable."));
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new RegleMetierException("Une fiche de ce nom existe déjà dans cette wilaya.", "nom");
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new RegleMetierException("Wilaya ou commune inconnue.", "wilaya");
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, cle, journal.Details, journal.PermissionCode, ct,
            autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
        return cle;
    }

    public async Task ActiverConfrereAsync(long id, bool actif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("UPDATE confrere SET actif = $2, modifie_par = $3, modifie_le = now() WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(actif);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    private const string RequeteLot = """
        SELECT l.id, l.produit_id, p.nom_commercial, l.numero_lot, l.date_peremption, l.quantite_disponible, l.bloque,
               p.classe IN ('psychotrope', 'stupefiant'), l.prix_achat_ht, p.prix_public
        FROM lot l JOIN produit p ON p.id = l.produit_id
        """;

    private static LotEchangeable LireLot(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3),
        r.GetFieldValue<DateOnly>(4), r.GetInt32(5), r.GetBoolean(6), r.GetBoolean(7), r.GetDecimal(8), r.IsDBNull(9) ? null : r.GetDecimal(9));

    public async Task<IReadOnlyList<LotEchangeable>> LotsAsync(long produitId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(RequeteLot + " WHERE l.produit_id = $1 AND l.quantite_disponible > 0 ORDER BY l.date_peremption, l.id");
        cmd.Parameters.AddWithValue(produitId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<LotEchangeable>();
        while (await r.ReadAsync(ct)) liste.Add(LireLot(r));
        return liste;
    }

    public async Task<LotEchangeable?> LotAsync(long lotId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(RequeteLot + " WHERE l.id = $1");
        cmd.Parameters.AddWithValue(lotId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireLot(r) : null;
    }

    public async Task<IReadOnlyList<Pharma.Application.Achats.BoiteEnStock>> BoitesEnStockAsync(long lotId, CancellationToken ct = default) =>
        await new SortiesStockSql(db).BoitesEnStockAsync(lotId, ct);

    public async Task<ProduitEchangeable?> ProduitAsync(long produitId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT p.id, p.nom_commercial, p.classe IN ('psychotrope', 'stupefiant'),
                   (SELECT l.prix_achat_ht FROM lot l WHERE l.produit_id = p.id AND l.prix_achat_ht > 0 ORDER BY l.reception_id DESC, l.id DESC LIMIT 1),
                   p.prix_public,
                   (SELECT COALESCE(sum(l.quantite_disponible), 0)::int FROM lot l WHERE l.produit_id = p.id AND l.date_peremption > current_date AND NOT l.bloque)
            FROM produit p WHERE p.id = $1
            """);
        cmd.Parameters.AddWithValue(produitId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new ProduitEchangeable(r.GetInt64(0), r.GetString(1), r.GetBoolean(2), r.IsDBNull(3) ? null : r.GetDecimal(3), r.IsDBNull(4) ? null : r.GetDecimal(4), r.GetInt32(5))
            : null;
    }

    public async Task<EchangeEcrit> EcrireEchangeAsync(EchangeAEcrire e, Func<EchangeEcrit, JournalDansTransaction> journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var recu = e.Sens == RegleEchanges.Recu;
        long? receptionId = null, fournisseurId = null;
        if (recu)
        {
            await using (var f = new NpgsqlCommand("SELECT fournisseur_id FROM parametre_echange WHERE id = 1", cx, tx))
                fournisseurId = await f.ExecuteScalarAsync(ct) as long?
                    ?? throw new InvalidOperationException("Grossiste technique des échanges absent (script 222).");
            await using var rec = new NpgsqlCommand("INSERT INTO reception (fournisseur_id, utilisateur_id) VALUES ($1, $2) RETURNING id", cx, tx);
            rec.Parameters.AddWithValue(fournisseurId.Value);
            rec.Parameters.AddWithValue(e.UtilisateurId);
            receptionId = (long)(await rec.ExecuteScalarAsync(ct))!;
        }

        long id;
        string numero;
        await using (var ins = new NpgsqlCommand("""
            INSERT INTO echange_officine (confrere_id, sens, valorisation, commentaire, reception_id, sous_registre, utilisateur_id)
            VALUES ($1, $2, $3, $4, $5, $6, $7) RETURNING id, numero
            """, cx, tx))
        {
            ins.Parameters.AddWithValue(e.ConfrereId);
            ins.Parameters.AddWithValue(e.Sens);
            ins.Parameters.AddWithValue(e.Valorisation);
            ins.Parameters.Add(P(e.Commentaire, NpgsqlDbType.Text));
            ins.Parameters.Add(P(receptionId, NpgsqlDbType.Bigint));
            ins.Parameters.AddWithValue(e.SousRegistre);
            ins.Parameters.AddWithValue(e.UtilisateurId);
            await using var r = await ins.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            id = r.GetInt64(0);
            numero = r.GetString(1);
        }
        if (receptionId is { } rid)
        {
            await using var bl = new NpgsqlCommand("UPDATE reception SET numero_bl = $2 WHERE id = $1", cx, tx);
            bl.Parameters.AddWithValue(rid);
            bl.Parameters.AddWithValue(numero);
            await bl.ExecuteNonQueryAsync(ct);
        }

        // Script 250 (décret 19-379, art. 29) : échange de psychotropes = décharge numérotée DEC-AAAA-NNNN (sans trou), reprise au registre
        string? decharge = null;
        if (e.SousRegistre)
        {
            await using var dec = new NpgsqlCommand("INSERT INTO decharge_psychotrope (echange_id) VALUES ($1) RETURNING numero", cx, tx);
            dec.Parameters.AddWithValue(id);
            decharge = (string)(await dec.ExecuteScalarAsync(ct))!;
        }
        var reference = decharge is null ? $"Échange {numero} : {e.Confrere}" : $"Échange {numero} · décharge {decharge} : {e.Confrere}";
        reference = reference.Length > 200 ? reference[..200] : reference;
        foreach (var l in e.Lignes)
        {
            long lotId;
            if (recu)
            {
                // Même produit, même n° de lot et même péremption déjà reçus d'un confrère : le lot est complété
                await using (var lot = new NpgsqlCommand("""
                    WITH existant AS (
                        SELECT id FROM lot WHERE produit_id = $1 AND fournisseur_id = $2 AND numero_lot = $3 AND date_peremption = $4 FOR UPDATE),
                    maj AS (UPDATE lot SET quantite_disponible = quantite_disponible + $5 WHERE id IN (SELECT id FROM existant) RETURNING id),
                    nouveau AS (
                        INSERT INTO lot (produit_id, reception_id, fournisseur_id, numero_lot, date_peremption, quantite_disponible, prix_achat_ht, ppa)
                        SELECT $1, $6, $2, $3, $4, $5, $7, p.prix_public FROM produit p WHERE p.id = $1 AND NOT EXISTS (SELECT 1 FROM existant)
                        RETURNING id)
                    SELECT id FROM maj UNION ALL SELECT id FROM nouveau
                    """, cx, tx))
                {
                    lot.Parameters.AddWithValue(l.ProduitId);
                    lot.Parameters.AddWithValue(fournisseurId!.Value);
                    lot.Parameters.AddWithValue(l.NumeroLot!);
                    lot.Parameters.AddWithValue(l.DatePeremption!.Value);
                    lot.Parameters.AddWithValue(l.Quantite);
                    lot.Parameters.AddWithValue(receptionId!.Value);
                    lot.Parameters.AddWithValue(l.PrixAchatLot);
                    lotId = (long)(await lot.ExecuteScalarAsync(ct) ?? throw new RegleMetierException($"{l.Produit} : produit introuvable."));
                }
            }
            else
            {
                lotId = l.LotId!.Value;
                // Relu sous verrou : le stock, le blocage ou la péremption ont pu changer depuis la saisie
                await using (var controle = new NpgsqlCommand("""
                    SELECT l.quantite_disponible, l.bloque, l.date_peremption <= current_date FROM lot l WHERE l.id = $1 FOR UPDATE
                    """, cx, tx))
                {
                    controle.Parameters.AddWithValue(lotId);
                    await using var r = await controle.ExecuteReaderAsync(ct);
                    if (!await r.ReadAsync(ct)) throw new RegleMetierException($"{l.Produit} : lot introuvable.");
                    if (r.GetBoolean(1)) throw new RegleMetierException($"{l.Produit}, lot {l.NumeroLot} : lot bloqué, il ne peut pas être donné.", "lot");
                    if (r.GetBoolean(2)) throw new RegleMetierException($"{l.Produit}, lot {l.NumeroLot} : lot périmé, il ne peut pas être donné.", "lot");
                    if (r.GetInt32(0) < l.Quantite)
                        throw new RegleMetierException($"{l.Produit}, lot {l.NumeroLot} : le stock vient de changer ({r.GetInt32(0)} boîte(s)). Rechargez la liste.", "quantite");
                }
                await using var dec = new NpgsqlCommand("UPDATE lot SET quantite_disponible = quantite_disponible - $2 WHERE id = $1", cx, tx);
                dec.Parameters.AddWithValue(lotId);
                dec.Parameters.AddWithValue(l.Quantite);
                await dec.ExecuteNonQueryAsync(ct);
            }

            // Mouvement : le déclencheur inscrit au registre des psychotropes l'entrée ou la sortie (décret 19-379, art. 29)
            long mouvementId;
            await using (var mvt = new NpgsqlCommand("""
                INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id, reception_id) VALUES ($1, $2, $3, $4, $5, $6) RETURNING id
                """, cx, tx))
            {
                mvt.Parameters.AddWithValue(lotId);
                mvt.Parameters.AddWithValue(recu ? "echange_recu" : "echange_donne");
                mvt.Parameters.AddWithValue(recu ? l.Quantite : -l.Quantite);
                mvt.Parameters.AddWithValue(reference);
                mvt.Parameters.AddWithValue(e.UtilisateurId);
                mvt.Parameters.Add(P(receptionId, NpgsqlDbType.Bigint));
                mouvementId = (long)(await mvt.ExecuteScalarAsync(ct))!;
            }

            // Boîtes suivies une à une d'un lot cédé (revue du 2026-12-16) : seules les boîtes scannées partent, « cédées » avec un événement ;
            // tout le lot cédé (Boites null) : toutes ses boîtes identifiées. Une boîte scannée qui n'est plus en stock : refus
            if (!recu && (l.Boites is null || l.Boites.Count > 0))
            {
                await using var boites = new NpgsqlCommand("""
                    WITH choisies AS (SELECT id FROM boite WHERE lot_id = $1 AND statut = 'en_stock' AND ($4::bigint[] IS NULL OR id = ANY($4))
                                      ORDER BY id FOR UPDATE),
                    ev AS (INSERT INTO boite_evenement (boite_id, type, utilisateur_id, commentaire) SELECT id, 'echange', $2, $3 FROM choisies),
                    maj AS (UPDATE boite SET statut = 'cedee' WHERE id IN (SELECT id FROM choisies) RETURNING id)
                    SELECT count(*)::int FROM maj
                    """, cx, tx);
                boites.Parameters.AddWithValue(lotId);
                boites.Parameters.AddWithValue(e.UtilisateurId);
                boites.Parameters.AddWithValue(reference);
                boites.Parameters.Add(new NpgsqlParameter { Value = (object?)l.Boites?.ToArray() ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
                var cedees = (int)(await boites.ExecuteScalarAsync(ct))!;
                if (l.Boites is { } scannees && cedees != scannees.Count)
                    throw new RegleMetierException($"{l.Produit}, lot {l.NumeroLot} : une boîte scannée vient de quitter le stock. Rechargez et scannez à nouveau.", "boites_sortie");
            }

            await using var ligne = new NpgsqlCommand("""
                INSERT INTO echange_ligne (echange_id, lot_id, quantite, prix_unitaire, mouvement_id) VALUES ($1, $2, $3, $4, $5)
                """, cx, tx);
            ligne.Parameters.AddWithValue(id);
            ligne.Parameters.AddWithValue(lotId);
            ligne.Parameters.AddWithValue(l.Quantite);
            ligne.Parameters.AddWithValue(l.PrixUnitaire);
            ligne.Parameters.AddWithValue(mouvementId);
            await ligne.ExecuteNonQueryAsync(ct);
        }

        // Script 223 : échange reçu d'un produit demandé au confrère : la demande est close dans la même transaction (refus si elle ne
        // l'est plus entre-temps : rien n'est écrit)
        if (e.DemandeId is { } demandeId)
        {
            await using var dem = new NpgsqlCommand("""
                UPDATE demande_confrere SET statut = 'recue', arrivee = 'echange', echange_id = $2, cloturee_le = now(), cloturee_par = $3
                WHERE id = $1 AND statut = 'ouverte' AND confrere_id = $4
                """, cx, tx);
            dem.Parameters.AddWithValue(demandeId);
            dem.Parameters.AddWithValue(id);
            dem.Parameters.AddWithValue(e.UtilisateurId);
            dem.Parameters.AddWithValue(e.ConfrereId);
            if (await dem.ExecuteNonQueryAsync(ct) == 0)
                throw new RegleMetierException("La demande au confrère n’est plus ouverte (reçue ou annulée entre-temps) : rien n’a été enregistré.");
        }

        // Lot 2c-4 : remise d'une demande reçue d'une officine du groupe : la demande (acceptée, pas encore servie, adressée par ce confrère)
        // est reliée à l'échange avec les lots à annoncer au central, dans la même transaction (sinon rien n'est écrit)
        if (e.Remise is { } remise)
        {
            await using var rem = new NpgsqlCommand("""
                UPDATE demande_confrere_recue SET echange_id = $2, remise = $3, remise_par = $4, remise_le = now()
                WHERE id = $1 AND etat = 'acceptee' AND echange_id IS NULL AND confrere_id = $5 AND echeance > now()
                """, cx, tx);
            rem.Parameters.AddWithValue(remise.DemandeRecueId);
            rem.Parameters.AddWithValue(id);
            rem.Parameters.Add(new NpgsqlParameter { Value = System.Text.Json.JsonSerializer.Serialize(remise.Lots, JsonRemise), NpgsqlDbType = NpgsqlDbType.Jsonb });
            rem.Parameters.AddWithValue(e.UtilisateurId);
            rem.Parameters.AddWithValue(e.ConfrereId);
            if (await rem.ExecuteNonQueryAsync(ct) == 0)
                throw new RegleMetierException($"La demande {remise.Numero} n’est plus à servir (servie, annulée ou expirée entre-temps) : rien n’a été enregistré.");
        }

        var ecrit = new EchangeEcrit(id, numero, e.Lignes.Sum(l => l.Quantite * l.PrixUnitaire));
        var j = journal(ecrit);
        await Securite.JournalSql.EcrireAsync(cx, tx, e.UtilisateurId, j.Action, j.TableCible, j.EnregistrementId, j.Details, j.PermissionCode, ct,
            autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
        return ecrit;
    }

    /// <summary>Motif des bons de sortie du tiroir d'un règlement de confrère (script 223) : corrigé seulement par l'annulation du règlement.</summary>
    public const string MotifTiroirConfrere = Pharma.Application.Caisse.CorrigerMouvementTiroir.MotifReglementConfrere;

    public async Task<long> EcrireReglementAsync(ReglementEchangeAEcrire e, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        var r = e.Saisie;
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var (tiroir, coffre) = r.Source is { } source
            ? await ArgentAsync(cx, tx, r.ConfrereId, source, r.Sens == "verse", r.Montant, r.PartTiroir, e.SessionId, e.Poste, r.Reference, null, null,
                utilisateurId, ct)
            : (null, null);
        var id = await InsererReglementAsync(cx, tx, r.ConfrereId, r.Sens!, r.Mode!, r.Montant, r.Reference, r.Commentaire, utilisateurId, r.Source,
            e.SessionId, r.PartTiroir, tiroir, coffre, null, null, ct);
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<long> AnnulerReglementAsync(ReglementEchange o, string motif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Règlement verrouillé : deux annulations en même temps, la seconde est refusée (index unique en dernier recours)
        long? tiroirOrigine;
        string? poste;
        await using (var cmd = new NpgsqlCommand("""
            SELECT r.mouvement_tiroir_id, m.poste FROM echange_reglement r LEFT JOIN mouvement_tiroir m ON m.id = r.mouvement_tiroir_id
            WHERE r.id = $1 AND NOT EXISTS (SELECT 1 FROM echange_reglement x WHERE x.annule_id = r.id) FOR UPDATE OF r
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(o.Id);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException("Ce règlement vient d’être annulé.");
            (tiroirOrigine, poste) = (rd.IsDBNull(0) ? null : rd.GetInt64(0), Texte(rd, 1));
        }
        // Revue du 2026-12-13 : relu sous le verrou (la relève a pu noter le passage de la légère depuis l'affichage)
        await using (var fige = new NpgsqlCommand(FigeLegereSql, cx, tx))
        {
            fige.Parameters.AddWithValue(o.Id);
            if (await fige.ExecuteScalarAsync(ct) is true) throw new RegleMetierException(MessageFigeLegere);
        }
        var inverse = o.Sens == "verse" ? "recu" : "verse";
        var (tiroir, coffre) = o.Source is { } source
            ? await ArgentAsync(cx, tx, o.ConfrereId, source, inverse == "verse", o.Montant, 0, o.SessionId, poste, null, tiroirOrigine, motif,
                utilisateurId, ct)
            : (null, null);
        var id = await InsererReglementAsync(cx, tx, o.ConfrereId, inverse, o.Mode, o.Montant, null, null, utilisateurId, o.Source,
            o.Source == RegleEchanges.Tiroir ? o.SessionId : null, 0, tiroir, coffre, o.Id, motif, ct);
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
        return id;
    }

    /// <summary>
    /// Espèces d'un règlement de confrère (script 223). Tiroir : caisse verrouillée et ouverte, une sortie ne dépasse pas le contenu présumé du
    /// tiroir ; bon de sortie ou d'entrée (BS-), compté dans l'attendu ; une annulation est l'écriture inverse du bon d'origine. Coffre : le
    /// complément du tiroir est d'abord porté au coffre (versement de caisse pendant la session), puis le règlement entre au coffre ou en sort
    /// (solde relu sous verrou).
    /// </summary>
    private static async Task<(long? Tiroir, long? Coffre)> ArgentAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long confrereId, string source,
        bool verse, decimal montant, decimal partTiroir, long? sessionId, string? poste, string? reference, long? corrige, string? motifCorrection,
        long utilisateurId, CancellationToken ct)
    {
        string nom;
        await using (var cmd = new NpgsqlCommand("SELECT nom FROM confrere WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(confrereId);
            nom = (string)(await cmd.ExecuteScalarAsync(ct) ?? throw new RegleMetierException("Confrère introuvable."));
        }
        if (source == RegleEchanges.Tiroir)
        {
            var session = sessionId ?? throw new RegleMetierException("Ouvrez la caisse de ce poste pour régler avec le tiroir.", "source");
            await Caisse.TiroirSql.ExigerDansTiroirAsync(cx, tx, session, verse ? montant : 0, ct);
            var bon = await Caisse.TiroirSql.InsererAsync(cx, tx, null, session, utilisateurId, poste ?? "", MotifTiroirConfrere, "Règlement d’un confrère",
                verse ? "sortie" : "entree", "confrere", montant, null, null, null, nom, reference, null, null, null, null, null, corrige, motifCorrection, ct);
            return (bon.Id, null);
        }
        var coffre = await Achats.ReglementsFournisseursSql.CoffreAsync(cx, tx, ct);
        if (partTiroir > 0)
        {
            var session = sessionId ?? throw new RegleMetierException("Ouvrez la caisse de ce poste pour prendre un complément dans le tiroir.", "tiroir");
            await Caisse.TiroirSql.ExigerDansTiroirAsync(cx, tx, session, partTiroir, ct);
            await MouvementCoffreAsync(cx, tx, coffre, "entree", partTiroir, "versement_caisse", $"Complément du tiroir : règlement à {nom}", null, session,
                utilisateurId, ct);
        }
        if (verse)
            await Tresorerie.SoldeTresorerie.ExigerAsync(cx, tx, coffre, montant, ct,
                corrige is null && motifCorrection is null ? " : complétez avec l’argent du tiroir de la caisse" : null);
        var libelle = (motifCorrection is null ? "" : "Annulation : ") + (verse ? $"règlement versé à {nom}" : $"règlement reçu de {nom}");
        return (null, await MouvementCoffreAsync(cx, tx, coffre, verse ? "sortie" : "entree", montant, "reglement_confrere",
            char.ToUpperInvariant(libelle[0]) + libelle[1..], reference, null, utilisateurId, ct));
    }

    private static async Task<long> MouvementCoffreAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long coffre, string sens, decimal montant, string nature,
        string libelle, string? reference, long? sessionId, long utilisateurId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO mouvement_tresorerie (compte_id, date_mouvement, sens, montant, nature, libelle, reference, session_caisse_id, pendant_session, utilisateur_id)
            VALUES ($1, current_date, $2, $3, $4, $5, $6, $7, $7 IS NOT NULL, $8) RETURNING id
            """, cx, tx);
        cmd.Parameters.AddWithValue(coffre);
        cmd.Parameters.AddWithValue(sens);
        cmd.Parameters.AddWithValue(montant);
        cmd.Parameters.AddWithValue(nature);
        cmd.Parameters.AddWithValue(libelle);
        cmd.Parameters.Add(P(reference, NpgsqlDbType.Text));
        cmd.Parameters.Add(P(sessionId, NpgsqlDbType.Bigint));
        cmd.Parameters.AddWithValue(utilisateurId);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static async Task<long> InsererReglementAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long confrereId, string sens, string mode, decimal montant,
        string? reference, string? commentaire, long utilisateurId, string? source, long? sessionId, decimal partTiroir, long? tiroir, long? coffre,
        long? annule, string? motifAnnulation, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO echange_reglement (confrere_id, sens, mode, montant, reference, commentaire, utilisateur_id, source, session_caisse_id, part_tiroir,
                                           mouvement_tiroir_id, mouvement_tresorerie_id, annule_id, motif_annulation)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14) RETURNING id
            """, cx, tx);
        cmd.Parameters.AddWithValue(confrereId);
        cmd.Parameters.AddWithValue(sens);
        cmd.Parameters.AddWithValue(mode);
        cmd.Parameters.AddWithValue(montant);
        cmd.Parameters.Add(P(reference, NpgsqlDbType.Text));
        cmd.Parameters.Add(P(commentaire, NpgsqlDbType.Text));
        cmd.Parameters.AddWithValue(utilisateurId);
        cmd.Parameters.Add(P(source, NpgsqlDbType.Text));
        cmd.Parameters.Add(P(sessionId, NpgsqlDbType.Bigint));
        cmd.Parameters.AddWithValue(partTiroir);
        cmd.Parameters.Add(P(tiroir, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(P(coffre, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(P(annule, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(P(motifAnnulation, NpgsqlDbType.Text));
        try { return (long)(await cmd.ExecuteScalarAsync(ct))!; }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && annule is not null)
        {
            throw new RegleMetierException("Ce règlement vient d’être annulé.");
        }
    }

    public async Task NoterNotificationAsync(long echangeId, DateOnly le, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE echange_officine SET notifie_commission_le = $2, notifie_par = $3 WHERE id = $1 AND notifie_commission_le IS NULL
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(echangeId);
            cmd.Parameters.AddWithValue(le);
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) throw new RegleMetierException("La notification vient d’être notée par un collègue : rechargez.");
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    private const string ColonnesEchange = """
        e.id, e.numero, e.cree_le, e.confrere_id, c.nom, e.sens, e.valorisation,
        (SELECT COALESCE(sum(l.quantite * l.prix_unitaire), 0) FROM echange_ligne l WHERE l.echange_id = e.id),
        (SELECT COALESCE(sum(l.quantite), 0)::int FROM echange_ligne l WHERE l.echange_id = e.id),
        e.sous_registre, e.notifie_commission_le, u.nom_complet, e.commentaire
        """;
    private const string DepuisEchange = "FROM echange_officine e JOIN confrere c ON c.id = e.confrere_id JOIN utilisateur u ON u.id = e.utilisateur_id";

    private static Echange LireEchange(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetDateTime(2), r.GetInt64(3), r.GetString(4),
        r.GetString(5), r.GetString(6), r.GetDecimal(7), r.GetInt32(8), r.GetBoolean(9), r.IsDBNull(10) ? null : r.GetFieldValue<DateOnly>(10),
        r.GetString(11), Texte(r, 12), []);

    public async Task<Page<Echange>> EchangesAsync(FiltreEchanges f, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT {ColonnesEchange}, {PaginationSql.Total}
            {DepuisEchange}
            WHERE ($1::bigint IS NULL OR e.confrere_id = $1) AND ($2::text IS NULL OR e.sens = $2)
              AND ($3::date IS NULL OR e.cree_le >= $3::date) AND ($4::date IS NULL OR e.cree_le < $4::date + 1)
              AND ($5::text IS NULL OR EXISTS (SELECT 1 FROM echange_ligne l JOIN lot lo ON lo.id = l.lot_id JOIN produit p ON p.id = lo.produit_id
                                               WHERE l.echange_id = e.id AND p.nom_commercial ILIKE '%' || $5 || '%'))
              AND (NOT $6 OR (e.sous_registre AND e.notifie_commission_le IS NULL))
            ORDER BY e.cree_le DESC, e.id DESC {PaginationSql.Limite(7)}
            """);
        cmd.Parameters.Add(P(f.ConfrereId, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(P(f.Sens, NpgsqlDbType.Text));
        cmd.Parameters.Add(P(f.Du, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(f.Au, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(f.Produit, NpgsqlDbType.Text));
        cmd.Parameters.Add(P(f.ANotifier, NpgsqlDbType.Boolean));
        PaginationSql.Parametres(cmd, page);
        var p = await PaginationSql.LireAsync(cmd, page, 13, LireEchange, ct);
        if (p.Lignes.Count == 0) return p;
        var lignes = await LignesAsync(p.Lignes.Select(x => x.Id).ToArray(), ct);
        return p with { Lignes = p.Lignes.Select(x => x with { Lignes = lignes.TryGetValue(x.Id, out var l) ? l : [] }).ToList() };
    }

    public async Task<Echange?> EchangeAsync(long id, CancellationToken ct = default)
    {
        Echange? e;
        await using (var cmd = db.CreateCommand($"SELECT {ColonnesEchange} {DepuisEchange} WHERE e.id = $1"))
        {
            cmd.Parameters.AddWithValue(id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            e = await r.ReadAsync(ct) ? LireEchange(r) : null;
        }
        if (e is null) return null;
        var lignes = await LignesAsync([id], ct);
        return e with { Lignes = lignes.TryGetValue(id, out var l) ? l : [] };
    }

    private async Task<Dictionary<long, List<LigneEchange>>> LignesAsync(long[] ids, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT l.echange_id, p.nom_commercial, lo.numero_lot, lo.date_peremption, l.quantite, l.prix_unitaire
            FROM echange_ligne l JOIN lot lo ON lo.id = l.lot_id JOIN produit p ON p.id = lo.produit_id
            WHERE l.echange_id = ANY($1) ORDER BY l.echange_id, l.id
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = ids, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var d = new Dictionary<long, List<LigneEchange>>();
        while (await r.ReadAsync(ct))
        {
            if (!d.TryGetValue(r.GetInt64(0), out var liste)) d[r.GetInt64(0)] = liste = [];
            liste.Add(new LigneEchange(r.GetString(1), r.GetString(2), r.GetFieldValue<DateOnly>(3), r.GetInt32(4), r.GetDecimal(5)));
        }
        return d;
    }

    private const string ColonnesReglement = """
        SELECT r.id, r.cree_le, r.confrere_id, c.nom, r.sens, r.mode, r.montant, r.reference, u.nom_complet, r.source, r.part_tiroir, r.session_caisse_id,
               COALESCE(s.fermee_le IS NULL, false), r.annule_id, r.motif_annulation, EXISTS (SELECT 1 FROM echange_reglement x WHERE x.annule_id = r.id),
               mt.numero, (c.relation_legere IS NOT NULL AND c.relation_etat = 'acceptee' AND NOT c.officine_legere
                           AND EXISTS (SELECT 1 FROM legere_mouvement lm WHERE lm.reglement_id = r.id AND lm.etat = 'annonce'))
        """;

    /// <summary>
    /// Règlement annoncé à une officine légère, encore « à confirmer » au serveur central, alors que cette légère est passée au logiciel
    /// complet (fiche reliée, acceptée, plus « officine légère » : relève du script central 129) : il ne s'annule plus (revue du 2026-12-13 ;
    /// le central refuse aussi, script central 136). Même condition relue sous le verrou de l'annulation.
    /// </summary>
    private const string FigeLegereSql = """
        SELECT c.relation_legere IS NOT NULL AND c.relation_etat = 'acceptee' AND NOT c.officine_legere
               AND EXISTS (SELECT 1 FROM legere_mouvement lm WHERE lm.reglement_id = r.id AND lm.etat = 'annonce')
        FROM echange_reglement r JOIN confrere c ON c.id = r.confrere_id WHERE r.id = $1
        """;

    private const string MessageFigeLegere = RegleEchanges.MessageFigeLegere;
    private const string SourceReglement = """
        FROM echange_reglement r JOIN confrere c ON c.id = r.confrere_id JOIN utilisateur u ON u.id = r.utilisateur_id
        LEFT JOIN session_caisse s ON s.id = r.session_caisse_id LEFT JOIN mouvement_tiroir mt ON mt.id = r.mouvement_tiroir_id
        """;

    private static ReglementEchange LireReglement(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetDateTime(1), r.GetInt64(2), r.GetString(3),
        r.GetString(4), r.GetString(5), r.GetDecimal(6), Texte(r, 7), r.GetString(8), Texte(r, 9), r.GetDecimal(10), r.IsDBNull(11) ? null : r.GetInt64(11),
        r.GetBoolean(12), r.IsDBNull(13) ? null : r.GetInt64(13), Texte(r, 14), r.GetBoolean(15), Texte(r, 16), FigeLegere: r.GetBoolean(17));

    public async Task<ReglementEchange?> ReglementAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{ColonnesReglement} {SourceReglement} WHERE r.id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireReglement(r) : null;
    }

    public async Task<Page<ReglementEchange>> ReglementsAsync(long? confrereId, DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            {ColonnesReglement}, {PaginationSql.Total}
            {SourceReglement}
            WHERE ($1::bigint IS NULL OR r.confrere_id = $1)
              AND ($2::date IS NULL OR r.cree_le >= $2::date) AND ($3::date IS NULL OR r.cree_le < $3::date + 1)
            ORDER BY r.cree_le DESC, r.id DESC {PaginationSql.Limite(4)}
            """);
        cmd.Parameters.Add(P(confrereId, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(P(du, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(au, NpgsqlDbType.Date));
        PaginationSql.Parametres(cmd, page);
        return await PaginationSql.LireAsync(cmd, page, 17, LireReglement, ct);
    }

    public async Task<BalanceEchanges> BalanceAsync(long? confrereId, DateOnly du, DateOnly au, string pas, CancellationToken ct = default)
    {
        var unite = pas switch { "jour" => "day", "annee" => "year", _ => "month" };
        decimal soldeDebut;
        await using (var s = db.CreateCommand("""
            SELECT COALESCE(sum(echange_solde(c.id, $2::date::timestamptz)), 0) FROM confrere c WHERE $1::bigint IS NULL OR c.id = $1
            """))
        {
            s.Parameters.Add(P(confrereId, NpgsqlDbType.Bigint));
            s.Parameters.Add(P(du, NpgsqlDbType.Date));
            soldeDebut = (decimal)(await s.ExecuteScalarAsync(ct))!;
        }

        await using var cmd = db.CreateCommand("""
            WITH mv AS (
                SELECT date_trunc($4, e.cree_le)::date AS p,
                       sum(CASE WHEN e.sens = 'donne' THEN l.quantite * l.prix_unitaire ELSE 0 END) AS donne,
                       sum(CASE WHEN e.sens = 'recu' THEN l.quantite * l.prix_unitaire ELSE 0 END) AS recu,
                       0::numeric AS argent_recu, 0::numeric AS argent_verse
                FROM echange_officine e JOIN echange_ligne l ON l.echange_id = e.id
                WHERE ($1::bigint IS NULL OR e.confrere_id = $1) AND e.cree_le >= $2::date AND e.cree_le < $3::date + 1
                GROUP BY 1
                UNION ALL
                SELECT date_trunc($4, r.cree_le)::date, 0, 0,
                       sum(CASE WHEN r.sens = 'recu' THEN r.montant ELSE 0 END), sum(CASE WHEN r.sens = 'verse' THEN r.montant ELSE 0 END)
                FROM echange_reglement r
                WHERE ($1::bigint IS NULL OR r.confrere_id = $1) AND r.cree_le >= $2::date AND r.cree_le < $3::date + 1
                GROUP BY 1)
            SELECT s.p::date, COALESCE(sum(mv.donne), 0), COALESCE(sum(mv.recu), 0), COALESCE(sum(mv.argent_recu), 0), COALESCE(sum(mv.argent_verse), 0)
            FROM generate_series(date_trunc($4, $2::date), $3::date, ('1 ' || $4)::interval) AS s(p)
            LEFT JOIN mv ON mv.p = s.p::date
            GROUP BY s.p ORDER BY s.p
            """);
        cmd.Parameters.Add(P(confrereId, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(P(du, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(au, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(unite, NpgsqlDbType.Text));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var periodes = new List<PeriodeBalance>();
        var solde = soldeDebut;
        while (await r.ReadAsync(ct))
        {
            var (donne, recu, argentRecu, argentVerse) = (r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4));
            solde += donne - recu - argentRecu + argentVerse;
            periodes.Add(new PeriodeBalance(r.GetFieldValue<DateOnly>(0), donne, recu, argentRecu, argentVerse, solde));
        }
        return new BalanceEchanges(soldeDebut, periodes, solde);
    }

    // Décision du 2026-12-09 : balance de chaque confrère sur la période ; soldes non nuls en tête (les plus forts d'abord) ; totaux sur tout le filtre
    public async Task<BalanceParConfrere> BalanceParConfrereAsync(DateOnly du, DateOnly au, bool nonRegles, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            WITH b AS (
                SELECT c.id, c.nom, c.actif, echange_solde(c.id, $1::date::timestamptz) AS debut,
                       COALESCE((SELECT sum(l.quantite * l.prix_unitaire) FROM echange_officine e JOIN echange_ligne l ON l.echange_id = e.id
                                 WHERE e.confrere_id = c.id AND e.sens = 'donne' AND e.cree_le >= $1::date AND e.cree_le < $2::date + 1), 0) AS donne,
                       COALESCE((SELECT sum(l.quantite * l.prix_unitaire) FROM echange_officine e JOIN echange_ligne l ON l.echange_id = e.id
                                 WHERE e.confrere_id = c.id AND e.sens = 'recu' AND e.cree_le >= $1::date AND e.cree_le < $2::date + 1), 0) AS recu,
                       COALESCE((SELECT sum(r.montant) FROM echange_reglement r
                                 WHERE r.confrere_id = c.id AND r.sens = 'recu' AND r.cree_le >= $1::date AND r.cree_le < $2::date + 1), 0) AS argent_recu,
                       COALESCE((SELECT sum(r.montant) FROM echange_reglement r
                                 WHERE r.confrere_id = c.id AND r.sens = 'verse' AND r.cree_le >= $1::date AND r.cree_le < $2::date + 1), 0) AS argent_verse
                FROM confrere c),
            f AS (SELECT *, debut + donne - recu - argent_recu + argent_verse AS fin FROM b
                  WHERE (NOT $3 OR debut + donne - recu - argent_recu + argent_verse <> 0)
                    AND (actif OR debut <> 0 OR donne <> 0 OR recu <> 0 OR argent_recu <> 0 OR argent_verse <> 0))
            SELECT id, nom, debut, donne, recu, argent_recu, argent_verse, fin,
                   count(*) OVER (), sum(debut) OVER (), sum(donne) OVER (), sum(recu) OVER (), sum(argent_recu) OVER (), sum(argent_verse) OVER (), sum(fin) OVER ()
            FROM f ORDER BY (fin <> 0) DESC, abs(fin) DESC, lower(nom), id
            LIMIT $4 OFFSET $5
            """);
        cmd.Parameters.Add(P(du, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(au, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(nonRegles, NpgsqlDbType.Boolean));
        cmd.Parameters.Add(P(page.Taille, NpgsqlDbType.Integer));
        cmd.Parameters.Add(P(page.Decalage, NpgsqlDbType.Integer));
        var lignes = new List<BalanceConfrere>();
        var (total, totaux) = (0, new BalanceConfrere(0, "Total", 0, 0, 0, 0, 0, 0));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            lignes.Add(new BalanceConfrere(r.GetInt64(0), r.GetString(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5),
                r.GetDecimal(6), r.GetDecimal(7)));
            total = (int)r.GetInt64(8);
            totaux = new BalanceConfrere(0, "Total", r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13), r.GetDecimal(14));
        }
        // Page au-delà de la fin : totaux relus sans page
        if (lignes.Count == 0 && page.Page > 1)
            return new BalanceParConfrere(new Page<BalanceConfrere>([], (await BalanceParConfrereAsync(du, au, nonRegles, new DemandePage(1, page.Taille), ct)).Confreres.Total,
                page.Page, page.Taille), totaux);
        return new BalanceParConfrere(new Page<BalanceConfrere>(lignes, total, page.Page, page.Taille), totaux);
    }

    // Point 1 du 2026-12-09 : totaux du filtre de la liste (mêmes conditions que EchangesAsync)
    public async Task<TotauxEchanges> TotauxEchangesAsync(FiltreEchanges f, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT count(DISTINCT e.id)::int,
                   COALESCE(sum(l.quantite) FILTER (WHERE e.sens = 'donne'), 0)::int, COALESCE(sum(l.quantite * l.prix_unitaire) FILTER (WHERE e.sens = 'donne'), 0),
                   COALESCE(sum(l.quantite) FILTER (WHERE e.sens = 'recu'), 0)::int, COALESCE(sum(l.quantite * l.prix_unitaire) FILTER (WHERE e.sens = 'recu'), 0)
            FROM echange_officine e JOIN echange_ligne l ON l.echange_id = e.id
            WHERE ($1::bigint IS NULL OR e.confrere_id = $1) AND ($2::text IS NULL OR e.sens = $2)
              AND ($3::date IS NULL OR e.cree_le >= $3::date) AND ($4::date IS NULL OR e.cree_le < $4::date + 1)
              AND ($5::text IS NULL OR EXISTS (SELECT 1 FROM echange_ligne x JOIN lot lo ON lo.id = x.lot_id JOIN produit p ON p.id = lo.produit_id
                                               WHERE x.echange_id = e.id AND p.nom_commercial ILIKE '%' || $5 || '%'))
              AND (NOT $6 OR (e.sous_registre AND e.notifie_commission_le IS NULL))
            """);
        cmd.Parameters.Add(P(f.ConfrereId, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(P(f.Sens, NpgsqlDbType.Text));
        cmd.Parameters.Add(P(f.Du, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(f.Au, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(f.Produit, NpgsqlDbType.Text));
        cmd.Parameters.Add(P(f.ANotifier, NpgsqlDbType.Boolean));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new TotauxEchanges(r.GetInt32(0), r.GetInt32(1), r.GetDecimal(2), r.GetInt32(3), r.GetDecimal(4));
    }

    // Point 2 : historique d'un confrère ; solde après chaque ligne = cumul depuis le premier mouvement (même calcul que echange_solde, script 222)
    public async Task<HistoriqueConfrere?> HistoriqueAsync(long confrereId, DateOnly du, DateOnly au, DemandePage page, CancellationToken ct = default)
    {
        string nom; decimal debut, fin;
        await using (var c = db.CreateCommand("SELECT c.nom, echange_solde(c.id, $2::date::timestamptz), echange_solde(c.id, ($3::date + 1)::timestamptz) FROM confrere c WHERE c.id = $1"))
        {
            c.Parameters.AddWithValue(confrereId);
            c.Parameters.Add(P(du, NpgsqlDbType.Date));
            c.Parameters.Add(P(au, NpgsqlDbType.Date));
            await using var lc = await c.ExecuteReaderAsync(ct);
            if (!await lc.ReadAsync(ct)) return null;
            (nom, debut, fin) = (lc.GetString(0), lc.GetDecimal(1), lc.GetDecimal(2));
        }
        await using var cmd = db.CreateCommand("""
            WITH m AS (
                SELECT e.cree_le AS le, 1 AS ordre, e.id, e.sens AS nature, e.numero AS ref,
                       (SELECT string_agg(p.nom_commercial || ' (' || l.quantite || ')', ' · ' ORDER BY l.id)
                        FROM echange_ligne l JOIN lot lo ON lo.id = l.lot_id JOIN produit p ON p.id = lo.produit_id WHERE l.echange_id = e.id) AS detail,
                       (SELECT sum(l.quantite) FROM echange_ligne l WHERE l.echange_id = e.id)::int AS boites,
                       COALESCE((SELECT sum(l.quantite * l.prix_unitaire) FROM echange_ligne l WHERE l.echange_id = e.id), 0) AS montant,
                       CASE WHEN e.sens = 'donne' THEN 1 ELSE -1 END AS signe
                FROM echange_officine e WHERE e.confrere_id = $1 AND e.cree_le < $3::date + 1
                UNION ALL
                SELECT r.cree_le, 2, r.id, 'argent_' || r.sens, COALESCE(r.reference, ''),
                       r.mode || CASE WHEN r.annule_id IS NOT NULL THEN ':annulation' ELSE '' END, NULL, r.montant,
                       CASE WHEN r.sens = 'verse' THEN 1 ELSE -1 END
                FROM echange_reglement r WHERE r.confrere_id = $1 AND r.cree_le < $3::date + 1),
            s AS (SELECT *, sum(signe * montant) OVER (ORDER BY le, ordre, id ROWS UNBOUNDED PRECEDING) AS solde FROM m)
            SELECT le, nature, ref, detail, boites, montant, solde, count(*) OVER ()
            FROM s WHERE le >= $2::date
            ORDER BY le DESC, ordre DESC, id DESC LIMIT $4 OFFSET $5
            """);
        cmd.Parameters.AddWithValue(confrereId);
        cmd.Parameters.Add(P(du, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(au, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(page.Taille, NpgsqlDbType.Integer));
        cmd.Parameters.Add(P(page.Decalage, NpgsqlDbType.Integer));
        var lignes = new List<MouvementConfrere>();
        var total = 0;
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                lignes.Add(new MouvementConfrere(r.GetDateTime(0), r.GetString(1), r.GetString(2), Texte(r, 3), r.IsDBNull(4) ? null : r.GetInt32(4),
                    r.GetDecimal(5), r.GetDecimal(6)));
                total = (int)r.GetInt64(7);
            }
        if (lignes.Count == 0 && page.Page > 1)
            total = (await HistoriqueAsync(confrereId, du, au, new DemandePage(1, page.Taille), ct))!.Mouvements.Total;
        return new HistoriqueConfrere(confrereId, nom, debut, new Page<MouvementConfrere>(lignes, total, page.Page, page.Taille), fin);
    }

    // Point 3 : balance par confrère et par produit ; plus forte valeur échangée d'abord ; totaux sur tout le filtre
    public async Task<BalanceParProduit> BalanceParProduitAsync(long? confrereId, DateOnly du, DateOnly au, string? produit, DemandePage page,
        CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            WITH b AS (
                SELECT c.id AS cid, c.nom AS confrere, p.id AS pid, p.nom_commercial AS produit,
                       COALESCE(sum(l.quantite) FILTER (WHERE e.sens = 'donne'), 0)::int AS bd,
                       COALESCE(sum(l.quantite * l.prix_unitaire) FILTER (WHERE e.sens = 'donne'), 0) AS vd,
                       COALESCE(sum(l.quantite) FILTER (WHERE e.sens = 'recu'), 0)::int AS br,
                       COALESCE(sum(l.quantite * l.prix_unitaire) FILTER (WHERE e.sens = 'recu'), 0) AS vr
                FROM echange_officine e JOIN echange_ligne l ON l.echange_id = e.id JOIN lot lo ON lo.id = l.lot_id
                JOIN produit p ON p.id = lo.produit_id JOIN confrere c ON c.id = e.confrere_id
                WHERE ($1::bigint IS NULL OR e.confrere_id = $1) AND e.cree_le >= $2::date AND e.cree_le < $3::date + 1
                  AND ($4::text IS NULL OR p.nom_commercial ILIKE '%' || $4 || '%')
                GROUP BY c.id, c.nom, p.id, p.nom_commercial)
            SELECT cid, confrere, pid, produit, bd, vd, br, vr,
                   count(*) OVER (), sum(bd) OVER ()::int, sum(vd) OVER (), sum(br) OVER ()::int, sum(vr) OVER ()
            FROM b ORDER BY lower(confrere), cid, vd + vr DESC, lower(produit), pid
            LIMIT $5 OFFSET $6
            """);
        cmd.Parameters.Add(P(confrereId, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(P(du, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(au, NpgsqlDbType.Date));
        cmd.Parameters.Add(P(produit, NpgsqlDbType.Text));
        cmd.Parameters.Add(P(page.Taille, NpgsqlDbType.Integer));
        cmd.Parameters.Add(P(page.Decalage, NpgsqlDbType.Integer));
        var lignes = new List<BalanceProduit>();
        var (total, totaux) = (0, new BalanceProduit(0, "Total", 0, "", 0, 0, 0, 0));
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                lignes.Add(new BalanceProduit(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.GetInt32(4), r.GetDecimal(5), r.GetInt32(6), r.GetDecimal(7)));
                total = (int)r.GetInt64(8);
                totaux = new BalanceProduit(0, "Total", 0, "", r.GetInt32(9), r.GetDecimal(10), r.GetInt32(11), r.GetDecimal(12));
            }
        if (lignes.Count == 0 && page.Page > 1)
            return (await BalanceParProduitAsync(confrereId, du, au, produit, new DemandePage(1, page.Taille), ct)) is var p1
                ? new BalanceParProduit(new Page<BalanceProduit>([], p1.Lignes.Total, page.Page, page.Taille), p1.Totaux) : default!;
        return new BalanceParProduit(new Page<BalanceProduit>(lignes, total, page.Page, page.Taille), totaux);
    }

    public async Task<(string Confrere, decimal Solde, IReadOnlyList<EchangeValeur> Echanges)?> SoldeEtEchangesAsync(long confrereId, string sens, int limite,
        CancellationToken ct = default)
    {
        string nom; decimal solde;
        await using (var c = db.CreateCommand("SELECT c.nom, echange_solde(c.id, now()) FROM confrere c WHERE c.id = $1"))
        {
            c.Parameters.AddWithValue(confrereId);
            await using var lc = await c.ExecuteReaderAsync(ct);
            if (!await lc.ReadAsync(ct)) return null;
            (nom, solde) = (lc.GetString(0), lc.GetDecimal(1));
        }
        var liste = new List<EchangeValeur>();
        if (limite <= 0) return (nom, solde, liste);
        await using var cmd = db.CreateCommand("""
            SELECT e.id, e.numero, e.cree_le, e.sens, COALESCE((SELECT sum(l.quantite * l.prix_unitaire) FROM echange_ligne l WHERE l.echange_id = e.id), 0)
            FROM echange_officine e WHERE e.confrere_id = $1 AND e.sens = $2 ORDER BY e.cree_le DESC, e.id DESC LIMIT $3
            """);
        cmd.Parameters.AddWithValue(confrereId);
        cmd.Parameters.AddWithValue(sens);
        cmd.Parameters.AddWithValue(limite);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new EchangeValeur(r.GetInt64(0), r.GetString(1), r.GetDateTime(2), r.GetString(3), r.GetDecimal(4)));
        return (nom, solde, liste);
    }

    public async Task<ParametresEchange> ParametresAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT psychotropes_autorises, valorisation_defaut, entree_demande FROM parametre_echange WHERE id = 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new ParametresEchange(r.GetBoolean(0), r.GetString(1), r.GetString(2)) : new ParametresEchange(false, RegleEchanges.Achat);
    }

    public async Task EnregistrerParametresAsync(ParametresEchange p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE parametre_echange SET psychotropes_autorises = $1, valorisation_defaut = $2, modifie_le = now(), modifie_par = $3, entree_demande = $4 WHERE id = 1
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(p.PsychotropesAutorises);
            cmd.Parameters.AddWithValue(p.ValorisationDefaut);
            cmd.Parameters.AddWithValue(utilisateurId);
            cmd.Parameters.AddWithValue(p.EntreeDemande);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }
}
