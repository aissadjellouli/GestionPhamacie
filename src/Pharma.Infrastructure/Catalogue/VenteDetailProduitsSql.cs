using Npgsql;
using Pharma.Application.Catalogue;
using Pharma.Application.Commun;

namespace Pharma.Infrastructure.Catalogue;

/// <summary>Table produit_vente_detail (database/migration/officine/256_vente_au_detail.sql).</summary>
public sealed class VenteDetailProduitsSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null) : IVenteDetailProduits
{
    public async Task<EtatVenteDetail?> LireAsync(long produitId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT p.nom_commercial, p.contenance, p.classe IN ('psychotrope', 'stupefiant'),
                   EXISTS (SELECT 1 FROM produit_vente_detail d WHERE d.produit_id = p.id)
            FROM produit p WHERE p.id = $1
            """);
        cmd.Parameters.AddWithValue(produitId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new EtatVenteDetail(r.GetString(0), r.IsDBNull(1) ? null : r.GetInt32(1), r.GetBoolean(2), r.GetBoolean(3))
            : null;
    }

    /// <summary>
    /// Contenance changée (fiche produit, contenances des produits) : refusée tant que le produit est autorisé au détail ou que des boîtes
    /// ouvertes ont des unités (RegleVenteDetail.VerifierChangementContenance). La ligne du produit reste verrouillée jusqu'à la fin de la
    /// transaction appelante.
    /// </summary>
    internal static async Task ExigerContenanceModifiableAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long produitId, int? nouvelle, CancellationToken ct)
    {
        string nom;
        bool autorise;
        int unites;
        await using (var cmd = new NpgsqlCommand("""
            SELECT p.nom_commercial, p.contenance IS DISTINCT FROM $2,
                   EXISTS (SELECT 1 FROM produit_vente_detail d WHERE d.produit_id = p.id),
                   COALESCE((SELECT sum(l.unites_entamees) FROM lot l WHERE l.produit_id = p.id), 0)::int
            FROM produit p WHERE p.id = $1 FOR UPDATE OF p
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(produitId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)nouvelle ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Integer });
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct) || !r.GetBoolean(1)) return;
            (nom, autorise, unites) = (r.GetString(0), r.GetBoolean(2), r.GetInt32(3));
        }
        Pharma.Domain.Ventes.RegleVenteDetail.VerifierChangementContenance(nom, autorise, unites);
    }

    /// <summary>
    /// Produit classé sous registre (psychotrope, stupéfiant ; fiche produit, nomenclature, classement du titulaire) : l'autorisation au
    /// détail est retirée dans la même transaction (relecture du 2026-12-16, décret 19-379 : registre tenu à la boîte). Les unités des
    /// boîtes ouvertes restent au lot, invendables (vente au détail refusée sous registre) : elles ne sortent que par une sortie de stock
    /// (périmé ou cassé). Inscrit au journal (vente_detail_retiree, raison, unités ouvertes) quand il y avait une autorisation ou des unités.
    /// </summary>
    internal static async Task RetirerSousRegistreAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long produitId, long utilisateurId, CancellationToken ct)
    {
        bool retiree;
        await using (var del = new NpgsqlCommand("DELETE FROM produit_vente_detail WHERE produit_id = $1", cx, tx))
        {
            del.Parameters.AddWithValue(produitId);
            retiree = await del.ExecuteNonQueryAsync(ct) > 0;
        }
        int unites;
        string nom;
        await using (var cmd = new NpgsqlCommand("""
            SELECT p.nom_commercial, COALESCE((SELECT sum(l.unites_entamees) FROM lot l WHERE l.produit_id = p.id), 0)::int
            FROM produit p WHERE p.id = $1
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(produitId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return;
            (nom, unites) = (r.GetString(0), r.GetInt32(1));
        }
        if (!retiree && unites == 0) return;
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, AutoriserVenteDetail.ActionRetiree, "produit", produitId,
            new Dictionary<string, object?>
            {
                ["produit"] = nom, ["raison"] = "produit classé sous registre (psychotrope ou stupéfiant)", ["unites_ouvertes"] = unites,
                ["suite"] = unites > 0 ? "unités des boîtes ouvertes invendables : à sortir du stock (périmé ou cassé)" : null
            }, null, ct);
    }

    public async Task EnregistrerAsync(long produitId, bool autorise, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = autorise
            ? new NpgsqlCommand("INSERT INTO produit_vente_detail (produit_id, modifie_par) VALUES ($1, $2) ON CONFLICT (produit_id) DO NOTHING", cx, tx)
            : new NpgsqlCommand("DELETE FROM produit_vente_detail WHERE produit_id = $1 AND $2::bigint IS NOT NULL", cx, tx))
        {
            cmd.Parameters.AddWithValue(produitId);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }
}
