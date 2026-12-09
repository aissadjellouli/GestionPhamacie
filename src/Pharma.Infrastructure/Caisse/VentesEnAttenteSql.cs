using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Caisse;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Caisse;

/// <summary>Table panier_attente (026_ventes_attente.sql ; motif et produits dus : 094_motifs_reglables.sql).</summary>
public sealed class VentesEnAttenteSql(NpgsqlDataSource db) : IVentesEnAttente
{
    // Motif affiché : « Autre : texte », sinon le libellé réglé (même désactivé depuis), sinon le code
    private const string Selection = """
        SELECT a.id, a.libelle, a.lignes, a.total, u.nom_complet, a.cree_le,
               CASE WHEN a.motif_code IS NULL THEN NULL
                    WHEN a.motif_code = 'autre' AND a.motif_texte IS NOT NULL THEN 'Autre : ' || a.motif_texte
                    ELSE COALESCE(m.libelle, a.motif_code) END,
               a.produits_dus::text, a.poste,
               CASE WHEN a.reprise_jusqua >= now() THEN a.reprise_poste END,
               CASE WHEN a.reprise_jusqua >= now() THEN a.reprise_depuis END,
               dc.numero, dc.confrere, dc.patient_attend, dc.expire_le, dc.statut, dc.id, dc.servie
        FROM panier_attente a JOIN utilisateur u ON u.id = a.utilisateur_id
        LEFT JOIN motif_reglable m ON m.liste = 'attente' AND m.code = a.motif_code
        -- Script 223 : dernière demande à un confrère de la vente en attente
        LEFT JOIN LATERAL (SELECT d.id, d.numero, c.nom AS confrere, d.patient_attend, d.expire_le, d.statut,
                                  (d.statut = 'ouverte' AND d.canal = 'reseau' AND d.central_etat = 'remise') AS servie
                           FROM demande_confrere d JOIN confrere c ON c.id = d.confrere_id
                           WHERE d.panier_attente_id = a.id ORDER BY d.id DESC LIMIT 1) dc ON true
        """;

    /// <summary>Vente en attente visible de tous les postes : pas reprise, ou réservation de la reprise passée (script 176).</summary>
    internal const string Visible = "(a.reprise_jusqua IS NULL OR a.reprise_jusqua < now())";

    public async Task<IReadOnlyList<VenteEnAttente>> ListerAsync(string poste, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(Selection + " WHERE a.poste = $1 ORDER BY a.cree_le");
        cmd.Parameters.AddWithValue(poste);
        return await LireAsync(cmd, ct);
    }

    public async Task<IReadOnlyList<VenteEnAttente>> ListerToutesAsync(CancellationToken ct = default)
    {
        // Vente reprise (scripts 176 et 177) : rendue avec le poste qui la tient et l'heure de la reprise tant que sa réservation court
        // (affichée grisée sur les autres postes) ; réservation passée (poste fermé ou planté) : de nouveau libre
        await using var cmd = db.CreateCommand(Selection + " ORDER BY a.cree_le");
        return await LireAsync(cmd, ct);
    }

    private static async Task<IReadOnlyList<VenteEnAttente>> LireAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var liste = new List<VenteEnAttente>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new VenteEnAttente(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetDecimal(3), r.GetString(4), r.GetDateTime(5),
                r.IsDBNull(6) ? null : r.GetString(6),
                r.IsDBNull(7) ? null : JsonSerializer.Deserialize<List<ProduitDu>>(r.GetString(7)),
                r.GetString(8),
                r.IsDBNull(9) ? null : r.GetString(9),
                r.IsDBNull(10) ? null : r.GetDateTime(10),
                r.IsDBNull(11) ? null : new DemandeDeLaVente(r.GetString(11), r.GetString(12), r.GetBoolean(13), r.GetDateTime(14), r.GetString(15), r.GetInt64(16), r.GetBoolean(17))));
        return liste;
    }

    public async Task<long> EnregistrerAsync(string poste, long utilisateurId, string libelle, int lignes, decimal total, string contenu,
        MotifAttente? motif, CancellationToken ct = default, int maxParPoste = int.MaxValue, long? repriseDe = null, Guid? cle = null)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Verrou du poste, levé à la fin de la transaction : le compte et l'insertion ne se croisent pas avec un autre envoi du même poste
        await using (var verrou = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended('panier_attente:' || $1, 0))", cx, tx))
        {
            verrou.Parameters.AddWithValue(poste);
            await verrou.ExecuteNonQueryAsync(ct);
        }
        // Revue n° 17 (script 201) : clé de la mise en attente ; un nouvel essai du même panier (réponse perdue, « Réessayer ») rend la vente
        // en attente déjà enregistrée, sans en créer une seconde (verrou de la clé : deux envois simultanés se suivent)
        if (cle is { } k)
        {
            await using (var verrouCle = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended($1::text, 201))", cx, tx))
            {
                verrouCle.Parameters.AddWithValue(k);
                await verrouCle.ExecuteNonQueryAsync(ct);
            }
            await using var deja = new NpgsqlCommand("SELECT id FROM panier_attente WHERE cle_idempotence = $1", cx, tx);
            deja.Parameters.AddWithValue(k);
            if (await deja.ExecuteScalarAsync(ct) is long existante)
            {
                await tx.CommitAsync(ct);
                return existante;
            }
        }
        // La vente reprise remise en attente ne compte pas deux fois
        await using (var compte = new NpgsqlCommand("SELECT count(*) FROM panier_attente WHERE poste = $1 AND id IS DISTINCT FROM $2", cx, tx))
        {
            compte.Parameters.AddWithValue(poste);
            compte.Parameters.Add(new NpgsqlParameter { Value = (object?)repriseDe ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            if ((long)(await compte.ExecuteScalarAsync(ct))! >= maxParPoste)
                throw new RegleMetierException(GererVentesEnAttente.MessageTropDAttente(maxParPoste));
        }
        if (repriseDe is { } reprise)
        {
            // Vente reprise par ce poste (script 176), remise en attente sur la même ligne : nom, heure et employé d'origine gardés,
            // panier modifié enregistré, motif gardé sauf nouveau motif, rattachée au poste qui la remet, de nouveau visible partout
            await using var maj = new NpgsqlCommand("""
                UPDATE panier_attente SET poste = $2, lignes = $3, total = $4, contenu = $5,
                       motif_code = CASE WHEN $6::text IS NULL THEN motif_code ELSE $6 END,
                       motif_texte = CASE WHEN $6::text IS NULL THEN motif_texte ELSE $7 END,
                       produits_dus = CASE WHEN $6::text IS NULL THEN produits_dus ELSE $8 END,
                       reprise_poste = NULL, reprise_jusqua = NULL, reprise_depuis = NULL,
                       attente_depuis = now(), mises_en_attente = mises_en_attente + 1,
                       cle_idempotence = COALESCE($9::uuid, cle_idempotence)
                WHERE id = $1 AND reprise_poste = $2 RETURNING id
                """, cx, tx);
            maj.Parameters.AddWithValue(reprise);
            maj.Parameters.AddWithValue(poste);
            maj.Parameters.AddWithValue(lignes);
            maj.Parameters.AddWithValue(total);
            maj.Parameters.Add(new NpgsqlParameter { Value = contenu, NpgsqlDbType = NpgsqlDbType.Jsonb });
            AjouterMotif(maj, motif);
            maj.Parameters.Add(new NpgsqlParameter { Value = (object?)cle ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            if (await maj.ExecuteScalarAsync(ct) is long remise)
            {
                await CreerDemandeAsync(cx, tx, remise, libelle, utilisateurId, motif, ct);
                await tx.CommitAsync(ct);
                return remise;
            }
            // Plus réservée par ce poste (réservation passée puis reprise ailleurs, ou supprimée) : nouvelle vente en attente, rien n'est perdu
        }
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu, motif_code, motif_texte, produits_dus, cle_idempotence)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10) RETURNING id
            """, cx, tx);
        cmd.Parameters.AddWithValue(poste);
        cmd.Parameters.AddWithValue(utilisateurId);
        cmd.Parameters.AddWithValue(libelle);
        cmd.Parameters.AddWithValue(lignes);
        cmd.Parameters.AddWithValue(total);
        cmd.Parameters.Add(new NpgsqlParameter { Value = contenu, NpgsqlDbType = NpgsqlDbType.Jsonb });
        AjouterMotif(cmd, motif);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)cle ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
        var id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        await CreerDemandeAsync(cx, tx, id, libelle, utilisateurId, motif, ct);
        await tx.CommitAsync(ct);
        return id;
    }

    /// <summary>
    /// Script 223 : motif « Demandé à un confrère » : demande de 24 heures (horloge de la base) au confrère choisi, produits dus demandés,
    /// journal, dans la transaction de la mise en attente. Une demande déjà ouverte pour cette vente (remise en attente) est gardée telle
    /// quelle : aucune seconde demande. Script 225 : confrère relié à une officine du groupe : demande « réseau », envoyée au central par la relève.
    /// </summary>
    private static async Task CreerDemandeAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long panierId, string libelle, long utilisateurId,
        MotifAttente? motif, CancellationToken ct)
    {
        if (motif?.Demande is not { } demande || motif.ProduitsDus is not { Count: > 0 } dus) return;
        long demandeId;
        string numero;
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO demande_confrere (panier_attente_id, vente_libelle, confrere_id, patient_attend, expire_le, utilisateur_id, raison_malgre_stock, stock_vu,
                                          canal, central_etat)
            SELECT $1, $2, $3, $4, now() + $5, $6, $7, $8,
                   CASE WHEN c.officine_reseau IS NULL THEN 'local' ELSE 'reseau' END, CASE WHEN c.officine_reseau IS NULL THEN NULL ELSE 'a_envoyer' END
            FROM confrere c
            WHERE c.id = $3 AND NOT EXISTS (SELECT 1 FROM demande_confrere WHERE panier_attente_id = $1 AND statut = 'ouverte')
            RETURNING id, numero
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(panierId);
            cmd.Parameters.AddWithValue(libelle.Length > 80 ? libelle[..80] : libelle);
            cmd.Parameters.AddWithValue(demande.ConfrereId);
            cmd.Parameters.AddWithValue(demande.PatientAttend);
            cmd.Parameters.AddWithValue(Pharma.Application.Stock.RegleDemandesConfrere.Validite);
            cmd.Parameters.AddWithValue(utilisateurId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)demande.RaisonMalgreStock ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)demande.StockVu ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return;
            (demandeId, numero) = (r.GetInt64(0), r.GetString(1));
        }
        foreach (var g in dus.GroupBy(d => d.ProduitId))
        {
            await using var ligne = new NpgsqlCommand("INSERT INTO demande_confrere_ligne (demande_id, produit_id, quantite) VALUES ($1, $2, $3)", cx, tx);
            ligne.Parameters.AddWithValue(demandeId);
            ligne.Parameters.AddWithValue(g.Key);
            ligne.Parameters.AddWithValue(Math.Min(g.Sum(d => d.Quantite), 100_000));
            await ligne.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, "demande_confrere_creee", "demande_confrere", demandeId,
            new Dictionary<string, object?>
            {
                ["numero"] = numero, ["confrere_id"] = demande.ConfrereId, ["patient_attend"] = demande.PatientAttend, ["produits"] = dus.Count,
                ["panier_attente_id"] = panierId, ["raison_malgre_stock"] = demande.RaisonMalgreStock, ["stock_vu"] = demande.StockVu
            }, Pharma.Domain.Securite.Permissions.CaisseVendre, ct);
    }

    private static void AjouterMotif(NpgsqlCommand cmd, MotifAttente? motif)
    {
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)motif?.Code ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)motif?.Texte ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter
        {
            Value = motif?.ProduitsDus is { Count: > 0 } dus ? JsonSerializer.Serialize(dus) : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Jsonb
        });
    }

    public async Task<string?> ReprendreAsync(long id, string poste, TimeSpan duree, CancellationToken ct = default)
    {
        // Réservée en une seule requête (script 176) : deux employés (de n'importe quel poste) ne peuvent pas reprendre le même panier ;
        // une réservation passée (poste fermé ou planté) se reprend. Fin de réservation comptée par l'horloge de la base.
        await using var cmd = db.CreateCommand("""
            UPDATE panier_attente a SET reprise_poste = $2, reprise_jusqua = now() + $3, reprise_depuis = now(),
                   -- Script 220 : l'attente en cours est close et cumulée (réservation passée d'un poste planté : comptée depuis sa fin)
                   attente_secondes = a.attente_secondes
                       + GREATEST(0, EXTRACT(EPOCH FROM now() - COALESCE(a.attente_depuis, a.reprise_jusqua, now())))::integer,
                   attente_depuis = NULL
            WHERE a.id = $1 AND (a.reprise_jusqua IS NULL OR a.reprise_jusqua < now()) RETURNING a.contenu::text
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(poste);
        cmd.Parameters.AddWithValue(duree);
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    public async Task<bool> ProlongerAsync(long id, string poste, TimeSpan duree, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE panier_attente SET reprise_jusqua = now() + $3 WHERE id = $1 AND reprise_poste = $2");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(poste);
        cmd.Parameters.AddWithValue(duree);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<decimal?> TerminerAsync(long id, string poste, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("DELETE FROM panier_attente WHERE id = $1 AND reprise_poste = $2 RETURNING COALESCE(total, 0)");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(poste);
        return await cmd.ExecuteScalarAsync(ct) as decimal?;
    }

    public async Task<decimal?> LibererAsync(long id, string posteTenant, CancellationToken ct = default)
    {
        // Seulement si la réservation court encore ET est toujours celle de ce poste (un autre poste n'a pas pu la prendre entre-temps)
        await using var cmd = db.CreateCommand("""
            UPDATE panier_attente a SET reprise_poste = NULL, reprise_jusqua = NULL, reprise_depuis = NULL, attente_depuis = now()
            WHERE a.id = $1 AND a.reprise_poste = $2 AND a.reprise_jusqua >= now() RETURNING COALESCE(a.total, 0)
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(posteTenant);
        return await cmd.ExecuteScalarAsync(ct) as decimal?;
    }

    public async Task<decimal?> SupprimerAsync(long id, string poste, CancellationToken ct = default)
    {
        // Annulation depuis la liste, de n'importe quel poste (décision du titulaire du 2026-11-29) ; jamais une vente reprise en cours
        // (réservée) sur un poste. Le poste qui annule est inscrit par la surveillance (GererVentesEnAttente).
        await using var cmd = db.CreateCommand("DELETE FROM panier_attente a WHERE a.id = $1 AND " + Visible + " RETURNING COALESCE(a.total, 0)");
        cmd.Parameters.AddWithValue(id);
        return await cmd.ExecuteScalarAsync(ct) as decimal?;
    }
}
