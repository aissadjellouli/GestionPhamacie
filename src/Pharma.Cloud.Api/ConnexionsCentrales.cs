using Npgsql;

namespace Pharma.Cloud.Api;

/// <summary>
/// Connexions de l'API centrale à la base (« go pool central », 2026-11-30). Essai de charge HTTP (13 000 officines, 256 clients
/// simultanés) : le pool Npgsql non borné (100 par défaut) a demandé plus de connexions que PostgreSQL n'en accepte
/// (max_connections 100, partagé avec les écrans et l'administration) : erreurs 500 « remaining connection slots are reserved ».
/// Désormais : pool borné (Cloud:ConnexionsMax, 40 par défaut, à garder sous max_connections moins les autres services) ; une requête en
/// trop ATTEND une connexion libre (Cloud:AttenteConnexionSecondes, 30 par défaut) au lieu d'échouer ; si la base reste saturée, réponse
/// 503 « nouvel essai dans quelques secondes » (Retry-After), jamais 500. Une valeur posée dans la chaîne de connexion l'emporte.
/// </summary>
public static class ConnexionsCentrales
{
    public const int MaxDefaut = 40, AttenteDefautSecondes = 30, RetryAfterSecondes = 5;
    public const string MessageSature = "Serveur central momentanément saturé : nouvel essai dans quelques secondes.";

    /// <summary>Chaîne de connexion avec le pool borné et l'attente d'une connexion libre, sauf valeurs déjà choisies dans la chaîne.</summary>
    public static string Borner(string connexion, int max, int attenteSecondes)
    {
        if (max < 1) throw new ArgumentOutOfRangeException(nameof(max), "Cloud:ConnexionsMax : 1 au moins.");
        if (attenteSecondes < 1) throw new ArgumentOutOfRangeException(nameof(attenteSecondes), "Cloud:AttenteConnexionSecondes : 1 au moins.");
        var cles = connexion.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)[0].Replace(" ", "", StringComparison.Ordinal).Trim().ToLowerInvariant()).ToHashSet();
        var b = new NpgsqlConnectionStringBuilder(connexion);
        if (!cles.Overlaps(["maximumpoolsize", "maxpoolsize"])) b.MaxPoolSize = max;   // mots-clés reconnus par Npgsql
        if (!cles.Contains("timeout")) b.Timeout = attenteSecondes;
        return b.ConnectionString;
    }

    /// <summary>Base saturée : pool épuisé ou délai dépassé (exception Npgsql sur délai), connexions refusées par PostgreSQL (53300, 53400).</summary>
    public static bool Sature(Exception e) => e switch
    {
        PostgresException p => p.SqlState is "53300" or "53400",
        NpgsqlException { InnerException: TimeoutException } => true,
        _ => false
    };
}
