using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Demandes à un confrère (script 223) : lecture, annulation, relance, fiche fournisseur du confrère, rattachement d'un achat. La création
/// se fait avec la mise en attente (VentesEnAttenteSql) ; la réception par échange, avec l'échange (EchangesOfficinesSql). Expirée :
/// ouverte et expire_le passé, comptée par l'horloge de la base.
/// </summary>
public sealed class DemandesConfrereSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null) : IDemandesConfrere
{
    private const string Colonnes = """
        d.id, d.numero, d.cree_le, d.panier_attente_id, d.vente_libelle, d.confrere_id, c.nom, c.telephone, d.patient_attend, d.statut,
        d.expire_le, d.arrivee, e.numero, d.reception_id, d.raison_annulation, u.nom_complet,
        (SELECT coalesce(jsonb_agg(jsonb_build_array(l.produit_id, p.nom_commercial, l.quantite,
             coalesce((SELECT x.prix_achat_ht FROM lot x WHERE x.produit_id = p.id AND x.prix_achat_ht > 0 ORDER BY x.reception_id DESC, x.id DESC LIMIT 1), p.prix_public),
             (SELECT coalesce(sum(x.quantite_disponible), 0) FROM lot x WHERE x.produit_id = p.id)) ORDER BY l.id), '[]'::jsonb)::text
         FROM demande_confrere_ligne l JOIN produit p ON p.id = l.produit_id WHERE l.demande_id = d.id),
        d.raison_malgre_stock, d.stock_vu, d.canal, d.central_etat, d.central_raison, d.central_reponse::text, d.central_remise::text
        """;
    private static readonly System.Text.Json.JsonSerializerOptions JsonCentral =
        new(System.Text.Json.JsonSerializerDefaults.Web) { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower };

    private const string Depuis = """
        FROM demande_confrere d JOIN confrere c ON c.id = d.confrere_id JOIN utilisateur u ON u.id = d.utilisateur_id
        LEFT JOIN echange_officine e ON e.id = d.echange_id
        """;

    public async Task<IReadOnlyList<ConfrereProposable>> ConfreresAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT c.id, c.nom, c.wilaya_code, w.nom, c.telephone, c.officine_reseau IS NOT NULL, c.officine_legere FROM confrere c LEFT JOIN wilaya w ON w.code = c.wilaya_code
            WHERE c.actif ORDER BY lower(c.nom), c.id LIMIT $1
            """);
        cmd.Parameters.AddWithValue(RegleDemandesConfrere.ConfreresMax);
        var liste = new List<ConfrereProposable>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.GetBoolean(5), r.GetBoolean(6)));
        return liste;
    }

    public async Task<Page<DemandeConfrere>> PageAsync(FiltreDemandesConfrere f, DemandePage page, CancellationToken ct = default)
    {
        // Etat : ouvertes (encore dans les 24 heures), expirees, recues, annulees ; dates de création en heure locale de la base
        const string Filtre = """
            WHERE ($1::text IS NULL
                   OR ($1 = 'ouvertes' AND d.statut = 'ouverte' AND d.expire_le > now())
                   OR ($1 = 'expirees' AND d.statut = 'ouverte' AND d.expire_le <= now())
                   OR ($1 = 'recues' AND d.statut = 'recue')
                   OR ($1 = 'annulees' AND d.statut = 'annulee'))
              AND ($2::bigint IS NULL OR d.confrere_id = $2)
              AND ($3::date IS NULL OR d.cree_le >= $3::date)
              AND ($4::date IS NULL OR d.cree_le < $4::date + 1)
            """;
        void Parametres(NpgsqlCommand c)
        {
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Etat ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)f.ConfrereId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Du ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Au ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        }
        int total;
        await using (var compte = db.CreateCommand("SELECT count(*)::int " + Depuis + " " + Filtre))
        {
            Parametres(compte);
            total = (int)(await compte.ExecuteScalarAsync(ct))!;
        }
        // Ouvertes d'abord (les plus proches de l'expiration en tête), puis les closes, les plus récentes d'abord
        await using var cmd = db.CreateCommand("SELECT " + Colonnes + " " + Depuis + " " + Filtre + " " + """
             ORDER BY (d.statut = 'ouverte') DESC, CASE WHEN d.statut = 'ouverte' THEN d.expire_le END, d.cree_le DESC, d.id DESC
             LIMIT $5 OFFSET $6
            """);
        Parametres(cmd);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        return new Page<DemandeConfrere>(await LireAsync(cmd, ct), total, page.Page, page.Taille);
    }

    public async Task<DemandeConfrere?> LireAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT " + Colonnes + " " + Depuis + " WHERE d.id = $1");
        cmd.Parameters.AddWithValue(id);
        return (await LireAsync(cmd, ct)).FirstOrDefault();
    }

    private static async Task<List<DemandeConfrere>> LireAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var liste = new List<DemandeConfrere>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var lignes = System.Text.Json.JsonDocument.Parse(r.GetString(16)).RootElement.EnumerateArray()
                .Select(x => new LigneDemandeConfrere(x[0].GetInt64(), x[1].GetString() ?? "", x[2].GetInt32(),
                    x[3].ValueKind == System.Text.Json.JsonValueKind.Null ? null : x[3].GetDecimal(), x[4].GetInt32())).ToList();
            liste.Add(new DemandeConfrere(r.GetInt64(0), r.GetString(1), r.GetDateTime(2), r.IsDBNull(3) ? null : r.GetInt64(3), r.GetString(4),
                r.GetInt64(5), r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7), r.GetBoolean(8), r.GetString(9), r.GetDateTime(10),
                r.IsDBNull(11) ? null : r.GetString(11), r.IsDBNull(12) ? null : r.GetString(12), r.IsDBNull(13) ? null : r.GetInt64(13),
                r.IsDBNull(14) ? null : r.GetString(14), r.GetString(15), lignes,
                r.IsDBNull(17) ? null : r.GetString(17), r.IsDBNull(18) ? null : r.GetString(18), r.GetString(19), r.IsDBNull(20) ? null : r.GetString(20),
                r.IsDBNull(21) ? null : r.GetString(21),
                r.IsDBNull(22) ? null : System.Text.Json.JsonSerializer.Deserialize<List<QuantiteAccordee>>(r.GetString(22), JsonCentral),
                r.IsDBNull(23) ? null : System.Text.Json.JsonSerializer.Deserialize<List<LotRemis>>(r.GetString(23), JsonCentral)));
        }
        return liste;
    }

    public async Task<int> ExpireesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT count(*)::int FROM demande_confrere WHERE statut = 'ouverte' AND expire_le <= now()");
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<int> ServiesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "SELECT count(*)::int FROM demande_confrere WHERE statut = 'ouverte' AND canal = 'reseau' AND central_etat = 'remise'");
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task AnnulerAsync(long id, string raison, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE demande_confrere SET statut = 'annulee', raison_annulation = $2, cloturee_le = now(), cloturee_par = $3
            WHERE id = $1 AND statut = 'ouverte'
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(raison);
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) throw new RegleMetierException("La demande est déjà close.");
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    public async Task<(long Id, string Numero)> RelancerAsync(long id, long confrereId, long utilisateurId,
        Func<(long Id, string Numero), JournalDansTransaction> journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        long? panier;
        string libelle;
        bool attend;
        string? raisonStock, stockVu;
        // La demande ouverte est verrouillée puis close : deux relances simultanées ne créent jamais deux demandes
        await using (var lire = new NpgsqlCommand("""
            SELECT panier_attente_id, vente_libelle, patient_attend, raison_malgre_stock, stock_vu FROM demande_confrere WHERE id = $1 AND statut = 'ouverte' FOR UPDATE
            """, cx, tx))
        {
            lire.Parameters.AddWithValue(id);
            await using var r = await lire.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new RegleMetierException("La demande est déjà close.");
            (panier, libelle, attend) = (r.IsDBNull(0) ? null : r.GetInt64(0), r.GetString(1), r.GetBoolean(2));
            (raisonStock, stockVu) = (r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4));
        }
        if (panier is null) throw new RegleMetierException("La vente en attente n’existe plus : rien à relancer.");
        await using (var clore = new NpgsqlCommand("""
            UPDATE demande_confrere SET statut = 'annulee', raison_annulation = $2, cloturee_le = now(), cloturee_par = $3 WHERE id = $1
            """, cx, tx))
        {
            clore.Parameters.AddWithValue(id);
            clore.Parameters.AddWithValue("Relancée chez un confrère");
            clore.Parameters.AddWithValue(utilisateurId);
            await clore.ExecuteNonQueryAsync(ct);
        }
        (long Id, string Numero) nouvelle;
        await using (var creer = new NpgsqlCommand("""
            INSERT INTO demande_confrere (panier_attente_id, vente_libelle, confrere_id, patient_attend, expire_le, utilisateur_id, raison_malgre_stock, stock_vu,
                                          canal, central_etat)
            SELECT $1, $2, $3, $4, now() + $5, $6, $7, $8,
                   CASE WHEN c.officine_reseau IS NULL THEN 'local' ELSE 'reseau' END, CASE WHEN c.officine_reseau IS NULL THEN NULL ELSE 'a_envoyer' END
            FROM confrere c WHERE c.id = $3
            RETURNING id, numero
            """, cx, tx))
        {
            creer.Parameters.AddWithValue(panier.Value);
            creer.Parameters.AddWithValue(libelle);
            creer.Parameters.AddWithValue(confrereId);
            creer.Parameters.AddWithValue(attend);
            creer.Parameters.AddWithValue(RegleDemandesConfrere.Validite);
            creer.Parameters.AddWithValue(utilisateurId);
            // Raison de demander malgré le stock (décision du 2026-12-09) : suit la relance
            creer.Parameters.Add(new NpgsqlParameter { Value = (object?)raisonStock ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            creer.Parameters.Add(new NpgsqlParameter { Value = (object?)stockVu ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            await using var r = await creer.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new RegleMetierException("Choisissez le confrère.", "confrere");
            nouvelle = (r.GetInt64(0), r.GetString(1));
        }
        await using (var lignes = new NpgsqlCommand("""
            INSERT INTO demande_confrere_ligne (demande_id, produit_id, quantite)
            SELECT $2, produit_id, quantite FROM demande_confrere_ligne WHERE demande_id = $1 ORDER BY id
            """, cx, tx))
        {
            lignes.Parameters.AddWithValue(id);
            lignes.Parameters.AddWithValue(nouvelle.Id);
            await lignes.ExecuteNonQueryAsync(ct);
        }
        var j = journal(nouvelle);
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, j.Action, j.TableCible, j.EnregistrementId, j.Details, j.PermissionCode, ct,
            autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
        return nouvelle;
    }

    public async Task<IReadOnlyDictionary<long, int>> StockAsync(IReadOnlyCollection<long> produits, CancellationToken ct = default)
    {
        var stock = produits.ToDictionary(p => p, _ => 0);
        if (stock.Count == 0) return stock;
        await using var cmd = db.CreateCommand("""
            SELECT l.produit_id, sum(l.quantite_disponible)::int FROM lot l WHERE l.produit_id = ANY($1) GROUP BY l.produit_id
            """);
        cmd.Parameters.AddWithValue(stock.Keys.ToArray());
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) stock[r.GetInt64(0)] = r.GetInt32(1);
        return stock;
    }

    public async Task<long> FournisseurDuConfrereAsync(long confrereId, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        string nom;
        string? telephone, adresse;
        long? existant;
        await using (var lire = new NpgsqlCommand("SELECT fournisseur_id, nom, telephone, adresse FROM confrere WHERE id = $1 FOR UPDATE", cx, tx))
        {
            lire.Parameters.AddWithValue(confrereId);
            await using var r = await lire.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new RegleMetierException("Confrère introuvable.");
            (existant, nom, telephone, adresse) = (r.IsDBNull(0) ? null : r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3));
        }
        if (existant is { } deja)
        {
            await tx.CommitAsync(ct);
            return deja;
        }
        // Raison sociale unique (contrôle des grossistes) : « nom (confrère) », numérotée si elle est déjà prise
        var baseNom = $"{nom} (confrère)";
        var raison = baseNom;
        for (var i = 2; ; i++)
        {
            await using var existe = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM fournisseur WHERE lower(raison_sociale) = lower($1))", cx, tx);
            existe.Parameters.AddWithValue(raison);
            if (!(bool)(await existe.ExecuteScalarAsync(ct))!) break;
            raison = $"{baseNom} {i}";
        }
        long id;
        await using (var creer = new NpgsqlCommand("""
            INSERT INTO fournisseur (raison_sociale, telephone, adresse, actif) VALUES ($1, $2, $3, true) RETURNING id
            """, cx, tx))
        {
            creer.Parameters.AddWithValue(raison);
            creer.Parameters.Add(new NpgsqlParameter { Value = (object?)telephone ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            creer.Parameters.Add(new NpgsqlParameter { Value = (object?)adresse ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            id = (long)(await creer.ExecuteScalarAsync(ct))!;
        }
        await using (var lier = new NpgsqlCommand("UPDATE confrere SET fournisseur_id = $2 WHERE id = $1", cx, tx))
        {
            lier.Parameters.AddWithValue(confrereId);
            lier.Parameters.AddWithValue(id);
            await lier.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<bool> RattacherReceptionAsync(long id, long receptionId, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE demande_confrere SET statut = 'recue', arrivee = 'achat', reception_id = $2, cloturee_le = now(), cloturee_par = $3
            WHERE id = $1 AND statut = 'ouverte'
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(receptionId);
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) return false;
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
        return true;
    }
}
