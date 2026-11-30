using Pharma.Application.Synchronisation;

namespace Pharma.Api.Taches;

/// <summary>
/// Lot RS3d : une fois par jour, envoie au serveur central l'empreinte des référentiels géographiques de l'officine (région, wilaya,
/// daïra, commune : données publiques), pour qu'il voie les écarts avec sa référence. Seulement si la synchronisation est utilisable et
/// le pack G inclus ; échec (central injoignable) : nouvel essai une heure plus tard. Journal : statut et nombre d'écarts seulement.
/// </summary>
public sealed class EmpreintesReferentiels(IServiceProvider services, ILogger<EmpreintesReferentiels> logger) : BackgroundService
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromDays(1);
    public static readonly TimeSpan NouvelEssai = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            var attente = Intervalle;
            try
            {
                using var scope = services.CreateScope();
                var r = await scope.ServiceProvider.GetRequiredService<EnvoyerEmpreintesReferentiels>().ExecuterAsync(stoppingToken);
                if (r is { } x) logger.LogInformation("Référentiels : empreintes envoyées au serveur central ({Statut}, {Ecarts} écart(s))", x.Statut, x.Ecarts);
            }
            // Délai dépassé du central (TaskCanceledException sans arrêt demandé) : un échec comme un autre, nouvel essai dans une heure
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Référentiels : envoi des empreintes au serveur central impossible, nouvel essai dans une heure");
                attente = NouvelEssai;
            }
            await Task.Delay(attente, stoppingToken);
        }
    }
}
