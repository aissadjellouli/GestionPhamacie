using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Chifa;
using Pharma.Domain.Ventes;

namespace Pharma.Infrastructure.Chifa;

/// <summary>
/// Durée et posologie Chifa (script 261) : durée générale (parametre_traitement_chifa, une ligne), réglage par produit
/// (traitement_defaut_produit) et valeurs retenues pour une vente (vente_traitement_chifa, écrites dans la transaction de la vente).
/// </summary>
public sealed class TraitementsChifaSql(NpgsqlDataSource db) : ITraitementsChifa
{
    public async Task<int?> DureeGeneraleAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT duree_defaut FROM parametre_traitement_chifa WHERE id = 1");
        return await cmd.ExecuteScalarAsync(ct) is int d ? d : null;
    }

    public async Task ReglerDureeGeneraleAsync(int? duree, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO parametre_traitement_chifa (id, duree_defaut, modifie_le, modifie_par) VALUES (1, $1, now(), $2)
            ON CONFLICT (id) DO UPDATE SET duree_defaut = EXCLUDED.duree_defaut, modifie_le = now(), modifie_par = EXCLUDED.modifie_par
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)duree ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private const string SelectDefaut = """
        SELECT d.produit_id, p.nom_commercial, d.duree_jours, d.par_prise, d.unite, d.prises_par_jour
        FROM traitement_defaut_produit d JOIN produit p ON p.id = d.produit_id
        """;

    public async Task<IReadOnlyList<DefautTraitementProduit>> ListerDefautsAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(SelectDefaut + " ORDER BY p.nom_commercial, d.produit_id");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<DefautTraitementProduit>();
        while (await r.ReadAsync(ct)) liste.Add(LireDefaut(r));
        return liste;
    }

    public async Task<DefautTraitementProduit?> DefautAsync(long produitId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(SelectDefaut + " WHERE d.produit_id = $1");
        cmd.Parameters.AddWithValue(produitId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireDefaut(r) : null;
    }

    public async Task<bool> ReglerDefautAsync(long produitId, int? duree, PosologieChifa? posologie, long utilisateurId, CancellationToken ct = default)
    {
        await using var existe = db.CreateCommand("SELECT EXISTS (SELECT 1 FROM produit WHERE id = $1)");
        existe.Parameters.AddWithValue(produitId);
        if (await existe.ExecuteScalarAsync(ct) is not true) return false;
        if (duree is null && posologie is null)
        {
            await using var suppr = db.CreateCommand("DELETE FROM traitement_defaut_produit WHERE produit_id = $1");
            suppr.Parameters.AddWithValue(produitId);
            await suppr.ExecuteNonQueryAsync(ct);
            return true;
        }
        await using var cmd = db.CreateCommand("""
            INSERT INTO traitement_defaut_produit (produit_id, duree_jours, par_prise, unite, prises_par_jour, modifie_le, modifie_par)
            VALUES ($1, $2, $3, $4, $5, now(), $6)
            ON CONFLICT (produit_id) DO UPDATE SET duree_jours = EXCLUDED.duree_jours, par_prise = EXCLUDED.par_prise, unite = EXCLUDED.unite,
                prises_par_jour = EXCLUDED.prises_par_jour, modifie_le = now(), modifie_par = EXCLUDED.modifie_par
            """);
        cmd.Parameters.AddWithValue(produitId);
        AjouterTraitement(cmd, duree, posologie);
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<TraitementChifa>> LireVenteAsync(long venteId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT produit_id, duree_jours, par_prise, unite, prises_par_jour, source_duree FROM vente_traitement_chifa WHERE vente_id = $1 ORDER BY produit_id
            """);
        cmd.Parameters.AddWithValue(venteId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<TraitementChifa>();
        while (await r.ReadAsync(ct))
            liste.Add(new TraitementChifa(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt32(1), Posologie(r, 2), r.IsDBNull(5) ? null : r.GetString(5)));
        return liste;
    }

    /// <summary>Écrit la durée et la posologie de chaque produit d'une vente, dans sa transaction.</summary>
    public static async Task EcrireVenteAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long venteId, IReadOnlyList<TraitementChifa> traitements,
        CancellationToken ct)
    {
        foreach (var t in traitements)
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO vente_traitement_chifa (vente_id, produit_id, duree_jours, par_prise, unite, prises_par_jour, source_duree)
                VALUES ($1, $2, $3, $4, $5, $6, $7)
                """, cx, tx);
            cmd.Parameters.AddWithValue(venteId);
            cmd.Parameters.AddWithValue(t.ProduitId);
            AjouterTraitement(cmd, t.DureeJours, t.Posologie);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)t.SourceDuree ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static void AjouterTraitement(NpgsqlCommand cmd, int? duree, PosologieChifa? p)
    {
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)duree ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)p?.ParPrise ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Numeric });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)p?.Unite ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)p?.PrisesParJour ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
    }

    private static PosologieChifa? Posologie(NpgsqlDataReader r, int i) =>
        r.IsDBNull(i) ? null : new PosologieChifa(r.GetDecimal(i), r.GetString(i + 1), r.GetInt32(i + 2));

    private static DefautTraitementProduit LireDefaut(NpgsqlDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetInt32(2), Posologie(r, 3));
}
