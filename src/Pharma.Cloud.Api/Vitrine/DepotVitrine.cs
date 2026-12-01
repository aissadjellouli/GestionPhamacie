using Npgsql;

namespace Pharma.Cloud.Api.Vitrine;

/// <summary>Dernier instantané reçu par la vitrine (cloud_vitrine_dernier_applique).</summary>
public sealed record DernierEnvoiApplique(long Numero, string Empreinte, string Etat, DateTimeOffset GenereLe, DateTimeOffset AppliqueLe);

/// <summary>Un essai d'envoi à noter au journal (cloud_vitrine_envoi_noter).</summary>
public sealed record EssaiEnvoi(long Numero, DateTimeOffset GenereLe, string Empreinte, string Etat, int NbOfficines, int NbGardes, long Octets,
    string Resultat, int? CodeHttp, int DureeMs);

/// <summary>Accès à la base centrale pour la publication (fonctions du script 080 ; purge et date de visibilité : script 082).</summary>
public interface IDepotVitrine
{
    /// <summary>Instantané « vitrine-v1 » (numéro 0) tel que le construit la base : JSON à liste fermée de colonnes.</summary>
    Task<string> InstantaneJsonAsync(CancellationToken ct);

    /// <summary>Numéro d'envoi suivant (séquence croissante, des trous sont permis).</summary>
    Task<long> NumeroSuivantAsync(CancellationToken ct);

    Task NoterAsync(EssaiEnvoi essai, CancellationToken ct);

    Task<DernierEnvoiApplique?> DernierAppliqueAsync(CancellationToken ct);

    /// <summary>Purge du journal des envois (92 jours ; le dernier appliqué est toujours gardé) ; rend le nombre d'envois effacés.</summary>
    Task<long> PurgerAsync(int jours, CancellationToken ct);

    /// <summary>Pouls de la publication et état de l'alerte (script 088) ; null si le script n'est pas passé (par défaut : rien à surveiller).</summary>
    Task<EtatAlertePublication?> PoulsAsync(bool adresseReglee, CancellationToken ct) => Task.FromResult<EtatAlertePublication?>(null);

    /// <summary>Note la tentative d'e-mail d'alerte (script 088).</summary>
    Task CourrielNoterAsync(bool envoye, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Implémentation PostgreSQL : rôle de l'API centrale (pharma_cloud_api) ou, pour la console, propriétaire de la base.</summary>
public sealed class DepotVitrineSql(NpgsqlDataSource db) : IDepotVitrine
{
    public async Task<string> InstantaneJsonAsync(CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_vitrine_instantane()::text");
        cmd.CommandTimeout = 300;
        return (string)(await cmd.ExecuteScalarAsync(ct) ?? throw new InvalidOperationException("instantané vide"));
    }

    public async Task<long> NumeroSuivantAsync(CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_vitrine_numero_suivant()");
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task NoterAsync(EssaiEnvoi e, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_vitrine_envoi_noter($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)");
        cmd.Parameters.AddWithValue(e.Numero);
        cmd.Parameters.AddWithValue(e.GenereLe);
        cmd.Parameters.AddWithValue(e.Empreinte);
        cmd.Parameters.AddWithValue(e.Etat);
        cmd.Parameters.AddWithValue(e.NbOfficines);
        cmd.Parameters.AddWithValue(e.NbGardes);
        cmd.Parameters.AddWithValue(e.Octets);
        cmd.Parameters.AddWithValue(e.Resultat);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.CodeHttp ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Integer });
        cmd.Parameters.AddWithValue(e.DureeMs);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<DernierEnvoiApplique?> DernierAppliqueAsync(CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT numero, empreinte, etat, genere_le, applique_le FROM cloud_vitrine_dernier_applique()");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new DernierEnvoiApplique(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateTimeOffset>(3), r.GetFieldValue<DateTimeOffset>(4))
            : null;
    }

    public async Task<EtatAlertePublication?> PoulsAsync(bool adresseReglee, CancellationToken ct)
    {
        try
        {
            await using var cmd = db.CreateCommand("SELECT alerte, cause, dernier_succes_le, a_notifier, destinataires FROM cloud_vitrine_alerte_pouls($1)");
            cmd.Parameters.AddWithValue(adresseReglee);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            return new EtatAlertePublication(r.GetBoolean(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetFieldValue<DateTimeOffset>(2),
                r.GetBoolean(3), r.GetFieldValue<string[]>(4));
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UndefinedFunction)
        {
            return null;   // script 088 pas encore passé : la publication fonctionne sans surveillance
        }
    }

    public async Task CourrielNoterAsync(bool envoye, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_vitrine_alerte_courriel_noter($1)");
        cmd.Parameters.AddWithValue(envoye);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<long> PurgerAsync(int jours, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_vitrine_envoi_purger($1)");
        cmd.Parameters.AddWithValue(jours);
        cmd.CommandTimeout = 300;
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
