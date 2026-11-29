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
    /// <summary>
    /// Taille maximale du corps reçu : 110 395 octets mesurés le 2026-11-29 pour les 1 541 communes (environ 72 octets par commune), donc 300 000
    /// laisse plus de deux fois la taille réelle (test : au moins 2 × 110 395) sans ouvrir la mémoire du serveur à un corps énorme.
    /// </summary>
    public const int OctetsMax = 300_000;

    /// <summary>
    /// Corps lu en flux, par blocs de 8 Kio, et refusé (null) dès que <see cref="OctetsMax"/> est dépassé : jamais de tampon de la taille maximale
    /// réservé d'avance, et un corps trop gros n'est lu que jusqu'à la limite. Texte UTF-8 ; un octet invalide devient un caractère de
    /// remplacement (le contrôle du format JSON qui suit le refuse).
    /// </summary>
    public static async Task<string?> LireCorpsAsync(Stream flux, CancellationToken ct)
    {
        using var memoire = new MemoryStream();
        var bloc = System.Buffers.ArrayPool<byte>.Shared.Rent(8 * 1024);
        try
        {
            int lus;
            while ((lus = await flux.ReadAsync(bloc.AsMemory(), ct)) > 0)
            {
                if (memoire.Length + lus > OctetsMax) return null;
                memoire.Write(bloc, 0, lus);
            }
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(bloc); }
        return System.Text.Encoding.UTF8.GetString(memoire.GetBuffer(), 0, (int)memoire.Length);
    }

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
