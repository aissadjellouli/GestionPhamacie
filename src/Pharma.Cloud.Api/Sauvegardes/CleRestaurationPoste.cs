using Npgsql;
using NpgsqlTypes;
using Pharma.Shared;

namespace Pharma.Cloud.Api.Sauvegardes;

/// <summary>
/// Script central 138 : 3e copie de la clé de restauration des sauvegardes d'une officine (fichier de clé chiffré par le mot de passe et par
/// le code de secours du titulaire, ILLISIBLE ici). Officine = celle du certificat (posée par l'API puis revérifiée par la base), jamais un
/// champ de la demande. Le contenu n'est jamais journalisé (empreinte seulement, au journal de sécurité, par la base).
/// </summary>
public static class CleRestaurationPoste
{
    public const int TailleMax = 16_384;

    /// <summary>Empreinte (64 hexadécimaux minuscules) et fichier (200 à 16 Kio) ; null si la demande est mal formée.</summary>
    public static (string Empreinte, byte[] Fichier)? Lire(DepotCleRestaurationDto? d)
    {
        if (d?.Empreinte is not { Length: 64 } e || !e.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') || d.FichierBase64 is null
            || d.FichierBase64.Length > TailleMax * 4 / 3 + 8) return null;
        try
        {
            var f = Convert.FromBase64String(d.FichierBase64);
            return f.Length is >= 200 and <= TailleMax ? (e, f) : null;
        }
        catch (FormatException) { return null; }
    }

    public static async Task<string> DeposerAsync(NpgsqlDataSource db, Guid officine, string certificat, string empreinte, byte[] fichier, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        await using var cmd = new NpgsqlCommand("SELECT cloud_poste_cle_restauration_deposer($1, $2, $3)", cnx, tx);
        cmd.Parameters.AddWithValue(certificat);
        cmd.Parameters.AddWithValue(empreinte);
        cmd.Parameters.Add(new NpgsqlParameter { Value = fichier, NpgsqlDbType = NpgsqlDbType.Bytea });
        var statut = (string)(await cmd.ExecuteScalarAsync(ct))!;
        await tx.CommitAsync(ct);
        return statut;
    }

    public static async Task<List<CleRestaurationCentraleDto>> LireAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var liste = new List<CleRestaurationCentraleDto>();
        await using (var cmd = new NpgsqlCommand("SELECT empreinte, fichier, deposee_le FROM cloud_poste_cle_restauration_lire($1)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                liste.Add(new CleRestaurationCentraleDto(r.GetString(0), Convert.ToBase64String(r.GetFieldValue<byte[]>(1)), r.GetFieldValue<DateTimeOffset>(2)));
        }
        await tx.CommitAsync(ct);   // la lecture est notée au journal de sécurité
        return liste;
    }

    private static async Task PoserOfficineAsync(NpgsqlConnection cnx, NpgsqlTransaction tx, Guid officine, CancellationToken ct)
    {
        await using var poser = new NpgsqlCommand("SELECT set_config('app.officine_id', $1, true)", cnx, tx);
        poser.Parameters.AddWithValue(officine.ToString("D"));
        await poser.ExecuteScalarAsync(ct);
    }
}
