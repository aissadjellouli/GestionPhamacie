using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Reprise;
using Pharma.Domain.Reprise;

namespace Pharma.Infrastructure.Reprise;

/// <summary>Tables de transit et fonctions du schéma import (database/migration/officine/008_reprise_donnees.sql).</summary>
public sealed class RepriseSql(NpgsqlDataSource db) : IRepriseImport
{
    private const int Paquet = 500;

    /// <summary>Table de transit, colonnes autorisées (codes des champs de DetectionReprise) et colonnes obligatoires.</summary>
    private static readonly IReadOnlyDictionary<CibleReprise, (string Table, string[] Colonnes, string[] Requises)> Transit =
        new Dictionary<CibleReprise, (string, string[], string[])>
        {
            [CibleReprise.Produits] = ("import.produit_src", ["ref_source", "code_barre", "num_enregistrement", "nom", "dosage", "forme", "prix_vente", "prix_achat", "classe"], ["ref_source", "nom"]),
            [CibleReprise.Stock] = ("import.stock_src", ["ref_produit", "numero_lot", "date_peremption", "quantite", "fournisseur_ref", "prix_achat"], ["ref_produit"]),
            [CibleReprise.Fournisseurs] = ("import.fournisseur_src", ["ref_source", "raison_sociale", "telephone", "solde"], ["ref_source", "raison_sociale"]),
            [CibleReprise.Clients] = ("import.client_src", ["ref_source", "nom", "prenom", "telephone", "num_assure", "solde_credit"], ["ref_source", "nom"]),
            // Historique des ventes Chifa : lecture seule après chargement (114)
            [CibleReprise.HistoriqueChifa] = ("import.historique_chifa_src", ["num_facture", "date_facture", "num_assure", "nom_assure", "montant_total", "part_chifa", "part_assure", "organisme"], ["num_facture", "date_facture"]),
            // Factures MDN : même historique des organismes (121)
            [CibleReprise.HistoriqueMdn] = ("import.historique_mdn_src", ["num_facture", "date_facture", "num_affilie", "nom_affilie", "montant_total", "part_mdn", "part_assure"], ["num_facture", "date_facture"])
        };

    public async Task<long> CreerSessionAsync(string logiciel, string lancePar, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("INSERT INTO import.session (logiciel_source, lance_par) VALUES ($1, $2) RETURNING id");
        cmd.Parameters.AddWithValue(logiciel);
        cmd.Parameters.AddWithValue(lancePar);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<(int Inserees, int Doublons)> InsererAsync(long session, CibleReprise cible, IReadOnlyList<string> champs,
        IAsyncEnumerable<string?[]> lignes, CancellationToken ct = default)
    {
        var (table, autorisees, requises) = Transit[cible];
        if (champs.Any(c => !autorisees.Contains(c))) throw new ArgumentException("Champ de reprise inconnu.", nameof(champs));
        var idxRequis = requises.Select(r => champs.ToList().IndexOf(r)).Where(i => i >= 0).ToArray();

        // INSERT … SELECT unnest(tableaux) : un aller-retour par paquet de lignes
        var colonnes = string.Join(", ", champs);
        var tableaux = string.Join(", ", champs.Select((_, i) => $"${i + 2}::text[]"));
        var conflit = cible == CibleReprise.Stock ? "" : "ON CONFLICT DO NOTHING";
        // Identifiant dont le doublon est ignoré (ON CONFLICT) : renvoyé par l'INSERT pour retrouver les lignes ignorées (rapport de reprise)
        var cleDoublon = cible switch
        {
            CibleReprise.Stock => null,
            CibleReprise.HistoriqueChifa or CibleReprise.HistoriqueMdn => "num_facture",
            _ => "ref_source"
        };
        var idxCle = cleDoublon is null ? -1 : champs.ToList().IndexOf(cleDoublon);
        var retour = idxCle >= 0 ? $" RETURNING {cleDoublon}" : "";
        // Clients : rang de chaque ligne dans la table source (premier patient d'un n° d'assuré, compte rendu des doublons, 092)
        var avecLigne = cible == CibleReprise.Clients;
        var sql = (avecLigne
            ? $"INSERT INTO {table} (session_id, ligne, {colonnes}) SELECT $1, * FROM unnest(${champs.Count + 2}::int[], {tableaux}) {conflit}"
            : $"INSERT INTO {table} (session_id, {colonnes}) SELECT $1, * FROM unnest({tableaux}) {conflit}") + retour;

        // Rapport de reprise : lignes lues, retenues, rejetées (n° de ligne de données et raison, jamais la valeur de la ligne)
        var rejets = new List<(int Ligne, string Raison)>();
        int inserees = 0, retenues = 0, rang = 0, rejetees = 0;
        var paquet = new List<string?[]>(Paquet);
        var rangs = new List<int>(Paquet);
        void Rejeter(int ligne, string raison)
        {
            rejetees++;
            if (rejets.Count < RapportsReprise.RejetsCsvMax) rejets.Add((ligne, raison));
        }
        async Task Envoyer()
        {
            if (paquet.Count == 0) return;
            await using var cmd = db.CreateCommand(sql);
            cmd.Parameters.AddWithValue(session);
            for (var i = 0; i < champs.Count; i++)
                cmd.Parameters.Add(new NpgsqlParameter { Value = paquet.Select(l => Nettoyer(l[i])).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
            if (avecLigne) cmd.Parameters.Add(new NpgsqlParameter { Value = rangs.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer });
            if (idxCle < 0) inserees += await cmd.ExecuteNonQueryAsync(ct);
            else
            {
                // Identifiants réellement insérés ; une ligne dont l'identifiant n'est pas (ou plus) dans cette liste est un doublon ignoré
                var inseres = new Dictionary<string, int>();
                await using (var r = await cmd.ExecuteReaderAsync(ct))
                    while (await r.ReadAsync(ct))
                    {
                        var cle = r.GetString(0);
                        inseres[cle] = inseres.GetValueOrDefault(cle) + 1;
                        inserees++;
                    }
                for (var i = 0; i < paquet.Count; i++)
                {
                    var cle = Nettoyer(paquet[i][idxCle]) ?? "";
                    if (inseres.TryGetValue(cle, out var restant) && restant > 0) inseres[cle] = restant - 1;
                    else Rejeter(rangs[i], "Identifiant déjà lu à une ligne précédente du fichier (ligne en double ignorée)");
                }
            }
            paquet.Clear();
            rangs.Clear();
        }

        var libelles = DetectionReprise.Champs[cible].ToDictionary(c => c.Code, c => c.Libelle);
        await foreach (var l in lignes.WithCancellation(ct))
        {
            rang++;
            if (idxRequis.Any(i => string.IsNullOrWhiteSpace(l[i])))   // ligne sans identifiant ou sans nom : ignorée
            {
                var vides = requises.Where(r => champs.ToList().IndexOf(r) is var i && i >= 0 && string.IsNullOrWhiteSpace(l[i]))
                    .Select(r => libelles.GetValueOrDefault(r, r));
                Rejeter(rang, $"Donnée obligatoire vide : {string.Join(", ", vides)}");
                continue;
            }
            retenues++;
            paquet.Add(l);
            rangs.Add(rang);
            if (paquet.Count == Paquet) await Envoyer();
        }
        await Envoyer();
        await EnregistrerLectureAsync(session, RapportsReprise.Code(cible), rang, inserees, rejetees, rejets, ct);
        return (inserees, retenues - inserees);
    }

    /// <summary>Relevé de la lecture d'une catégorie, pour le rapport de reprise (script 190) ; remplace celui d'une extraction précédente.</summary>
    private async Task EnregistrerLectureAsync(long session, string cible, int lues, int inserees, int rejetees, List<(int Ligne, string Raison)> rejets,
        CancellationToken ct)
    {
        await using (var cmd = db.CreateCommand("""
            INSERT INTO import.session_lecture (session_id, cible, lues, importees, rejetees) VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (session_id, cible) DO UPDATE SET lues = EXCLUDED.lues, importees = EXCLUDED.importees, rejetees = EXCLUDED.rejetees
            """))
        {
            cmd.Parameters.AddWithValue(session);
            cmd.Parameters.AddWithValue(cible);
            cmd.Parameters.AddWithValue(lues);
            cmd.Parameters.AddWithValue(inserees);
            cmd.Parameters.AddWithValue(rejetees);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await using (var cmd = db.CreateCommand("DELETE FROM import.ligne_rejetee WHERE session_id = $1 AND cible = $2"))
        {
            cmd.Parameters.AddWithValue(session);
            cmd.Parameters.AddWithValue(cible);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        for (var debut = 0; debut < rejets.Count; debut += Paquet)
        {
            var morceau = rejets.Skip(debut).Take(Paquet).ToList();
            await using var cmd = db.CreateCommand("INSERT INTO import.ligne_rejetee (session_id, cible, ligne, raison) SELECT $1, $2, * FROM unnest($3::int[], $4::text[])");
            cmd.Parameters.AddWithValue(session);
            cmd.Parameters.AddWithValue(cible);
            cmd.Parameters.Add(new NpgsqlParameter { Value = morceau.Select(m => m.Ligne).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = morceau.Select(m => m.Raison).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static string? Nettoyer(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    public async Task<int> RapprocherEtControlerAsync(long session, CancellationToken ct = default)
    {
        await using (var cmd = db.CreateCommand("SELECT import.rapprocher_produits($1)"))
        {
            cmd.Parameters.AddWithValue(session);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        return await ControlerAsync(session, ct);
    }

    public async Task<int> ControlerAsync(long session, CancellationToken ct = default)
    {
        int bloquants;
        await using (var cmd = db.CreateCommand("SELECT import.controler($1)"))
        {
            cmd.Parameters.AddWithValue(session);
            bloquants = (int)(await cmd.ExecuteScalarAsync(ct))!;
        }
        // import.controler vide les anomalies de la session : avertissements de l'historique Chifa ajoutés ensuite (114, jamais bloquants)
        await using (var cmd = db.CreateCommand("SELECT import.controler_historique_chifa($1)"))
        {
            cmd.Parameters.AddWithValue(session);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        return bloquants;
    }

    public async Task<IReadOnlyList<SessionReprise>> SessionsAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT id, logiciel_source, debut, statut, lance_par, charge_le, charge_par FROM import.session ORDER BY id DESC LIMIT 50");
        var liste = new List<SessionReprise>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(LireSession(r));
        return liste;
    }

    public async Task<EtatReprise?> EtatAsync(long session, CancellationToken ct = default)
    {
        SessionReprise? s;
        await using (var cmd = db.CreateCommand("SELECT id, logiciel_source, debut, statut, lance_par, charge_le, charge_par FROM import.session WHERE id = $1"))
        {
            cmd.Parameters.AddWithValue(session);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            s = LireSession(r);
        }

        var lignes = await Comptes("""
            SELECT 'produits', count(*)::int FROM import.produit_src WHERE session_id = $1
            UNION ALL SELECT 'stock', count(*)::int FROM import.stock_src WHERE session_id = $1
            UNION ALL SELECT 'grossistes', count(*)::int FROM import.fournisseur_src WHERE session_id = $1
            UNION ALL SELECT 'clients', count(*)::int FROM import.client_src WHERE session_id = $1
            UNION ALL SELECT 'historique_chifa', count(*)::int FROM import.historique_chifa_src WHERE session_id = $1
            UNION ALL SELECT 'historique_mdn', count(*)::int FROM import.historique_mdn_src WHERE session_id = $1
            """, session, ct);
        var rapprochement = await Comptes("""
            SELECT CASE WHEN c.ref_source IS NULL THEN 'aucune'
                        WHEN c.methode = 'nom_approche' AND NOT c.valide THEN 'nom_a_confirmer'
                        ELSE c.methode END, count(*)::int
            FROM import.produit_src p
            LEFT JOIN import.correspondance_produit c ON c.session_id = p.session_id AND c.ref_source = p.ref_source
            WHERE p.session_id = $1 GROUP BY 1
            """, session, ct);

        var aConfirmer = new List<ProduitAConfirmer>();
        await using (var cmd = db.CreateCommand("""
            SELECT p.ref_source, p.nom, p.dosage, p.code_barre, c.produit_id, pr.nom_commercial, c.score
            FROM import.produit_src p
            LEFT JOIN import.correspondance_produit c ON c.session_id = p.session_id AND c.ref_source = p.ref_source
            LEFT JOIN produit pr ON pr.id = c.produit_id
            WHERE p.session_id = $1 AND (c.ref_source IS NULL OR NOT c.valide)
            ORDER BY c.score DESC NULLS LAST, p.nom LIMIT 300
            """))
        {
            cmd.Parameters.AddWithValue(session);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                aConfirmer.Add(new ProduitAConfirmer(r.GetString(0), r.GetString(1), T(r, 2), T(r, 3),
                    r.IsDBNull(4) ? null : r.GetInt64(4), T(r, 5), r.IsDBNull(6) ? null : r.GetDecimal(6)));
        }

        var anomalies = new List<AnomalieReprise>();
        await using (var cmd = db.CreateCommand("""
            SELECT entite, ref_source, gravite, message FROM import.anomalie WHERE session_id = $1
            ORDER BY gravite = 'bloquant' DESC, entite, id LIMIT 500
            """))
        {
            cmd.Parameters.AddWithValue(session);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) anomalies.Add(new AnomalieReprise(r.GetString(0), T(r, 1), r.GetString(2), r.GetString(3)));
        }

        var verification = new List<LigneVerification>();
        if (s.Statut == "charge")
        {
            await using var cmd = db.CreateCommand("SELECT indicateur, ancien, nouveau, ecart FROM import.controle_apres_chargement($1)");
            cmd.Parameters.AddWithValue(session);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) verification.Add(new LigneVerification(r.GetString(0), r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3)));
        }
        return new EtatReprise(s, lignes, rapprochement, aConfirmer, anomalies, verification);
    }

    public async Task DeciderAsync(long session, string refSource, DecisionProduit decision, long? produitId, CancellationToken ct = default)
    {
        // « Autre » : le produit choisi doit exister dans le catalogue (sinon message clair, pas d'erreur technique)
        if (decision == DecisionProduit.Autre)
            await using (var existe = db.CreateCommand("SELECT EXISTS (SELECT 1 FROM produit WHERE id = $1)"))
            {
                existe.Parameters.AddWithValue(produitId ?? 0L);
                if (await existe.ExecuteScalarAsync(ct) is not true)
                    throw new Pharma.Domain.Commun.RegleMetierException("Produit introuvable dans le catalogue : choisissez un produit existant.", "produit");
            }
        await using var cmd = db.CreateCommand(decision == DecisionProduit.Confirmer
            ? "UPDATE import.correspondance_produit SET valide = true WHERE session_id = $1 AND ref_source = $2 AND produit_id IS NOT NULL"
            : """
              INSERT INTO import.correspondance_produit (session_id, ref_source, produit_id, methode, score, valide)
              VALUES ($1, $2, $3, $4, NULL, true)
              ON CONFLICT (session_id, ref_source) DO UPDATE SET produit_id = EXCLUDED.produit_id, methode = EXCLUDED.methode, score = NULL, valide = true
              """);
        cmd.Parameters.AddWithValue(session);
        cmd.Parameters.AddWithValue(refSource);
        if (decision != DecisionProduit.Confirmer)
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = decision == DecisionProduit.Autre ? produitId! : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.AddWithValue(decision == DecisionProduit.Autre ? "manuel" : "nouveau");
        }
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task ChargerAsync(long session, long utilisateurId, string chargePar, CancellationToken ct = default)
    {
        // Chargement et date de chargement dans la même transaction
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("SELECT import.charger($1, $2)", cx, tx))
        {
            cmd.CommandTimeout = 600;
            cmd.Parameters.AddWithValue(session);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Historique des ventes Chifa : copié en lecture seule, dans la même transaction (114)
        await using (var cmd = new NpgsqlCommand("SELECT import.charger_historique_chifa($1)", cx, tx))
        {
            cmd.CommandTimeout = 600;
            cmd.Parameters.AddWithValue(session);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await using (var cmd = new NpgsqlCommand("UPDATE import.session SET charge_le = now(), charge_par = $2 WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(session);
            cmd.Parameters.AddWithValue(chargePar);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    private static SessionReprise LireSession(NpgsqlDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.GetDateTime(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetDateTime(5), r.IsDBNull(6) ? null : r.GetString(6));

    public async Task AnnulerAsync(long session, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE import.session SET statut = 'annule' WHERE id = $1 AND statut = 'en_cours'");
        cmd.Parameters.AddWithValue(session);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<IReadOnlyDictionary<string, int>> Comptes(string sql, long session, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue(session);
        var d = new Dictionary<string, int>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) d[r.GetString(0)] = r.GetInt32(1);
        return d;
    }

    private static string? T(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
