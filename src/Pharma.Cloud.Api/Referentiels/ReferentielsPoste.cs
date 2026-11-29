using Npgsql;
using NpgsqlTypes;
using Pharma.Shared;

namespace Pharma.Cloud.Api.Referentiels;

/// <summary>
/// Référentiels proposés par le serveur central (lot RS3d, script central 051) : réception des empreintes des référentiels géographiques
/// d'une officine et calcul des écarts avec la référence du central. Officine = celle du certificat (posée par l'API puis revérifiée par
/// la base), jamais un champ de la demande. Contrôle du format, limites et calcul dans la base ; données publiques seulement.
/// </summary>
public static class ReferentielsPoste
{
    /// <summary>Taille maximale du corps reçu (environ 2 200 lignes de 40 octets en pratique).</summary>
    public const int OctetsMax = 1_000_000;

    public static async Task<ReponseEmpreintesReferentielsDto> EmpreintesAsync(NpgsqlDataSource db, Guid officine, string certificat, string empreintesJson,
        CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await using (var poser = new NpgsqlCommand("SELECT set_config('app.officine_id', $1, true)", cnx, tx))
        {
            poser.Parameters.AddWithValue(officine.ToString("D"));
            await poser.ExecuteScalarAsync(ct);
        }
        ReponseEmpreintesReferentielsDto rep;
        await using (var cmd = new NpgsqlCommand("SELECT statut, ecarts FROM cloud_poste_referentiels_empreintes($1, $2)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.Add(new NpgsqlParameter { Value = empreintesJson, NpgsqlDbType = NpgsqlDbType.Jsonb });
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            rep = new ReponseEmpreintesReferentielsDto(r.GetString(0), r.GetInt32(1));
        }
        await tx.CommitAsync(ct);
        return rep;
    }
}
