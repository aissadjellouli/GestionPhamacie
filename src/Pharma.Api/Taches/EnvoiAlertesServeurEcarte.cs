using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.SecondServeur;

namespace Pharma.Api.Taches;

/// <summary>
/// Revue n° 8 : sur un serveur écarté (lecture seule), l'envoi ordinaire de la file est suspendu ; les messages du sujet « second_serveur »
/// (serveur écarté, isolé, promotion à faire à la main…) partent quand même, par la source sans verrou (file limitée à ce sujet).
/// Ne tourne que pendant l'écart, après le délai d'arrêt de l'envoi ordinaire, pour qu'un message ne parte jamais deux fois.
/// </summary>
public sealed class EnvoiAlertesServeurEcarte(IServiceProvider services, IServeurEcarteDetecte ecarte, NotificationsSansVerrou sansVerrou,
    ILogger<EnvoiAlertesServeurEcarte> logger) : BackgroundService
{
    private static readonly TimeSpan Periode = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Écart vu au passage précédent : l'envoi ordinaire a eu le temps de s'arrêter (TacheSuspendueSiEcarte, 30 s au plus)
        var ecartVu = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            var ecart = ecarte.Ecart is not null;
            if (ecart && ecartVu)
            {
                try
                {
                    using var scope = services.CreateScope();
                    var sp = scope.ServiceProvider;
                    var bilan = await new TraiterFileAttente(sansVerrou.Depot, sp.GetRequiredService<IEnvoiEmail>(), sp.GetRequiredService<IEnvoiSms>(),
                            sp.GetRequiredService<IProtectionSecret>(), sansVerrou.NonEnvoyees, sp.GetService<ITraceErreurs>(),
                            sp.GetService<Pharma.Application.Administration.IPharmacie>())
                        .ExecuterAsync(DateTime.UtcNow, stoppingToken);
                    if (bilan.Envoyes + bilan.Echecs > 0)
                        logger.LogInformation("Serveur écarté, alertes du 2e serveur : {Envoyes} envoyée(s), {Echecs} en échec", bilan.Envoyes, bilan.Echecs);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Serveur écarté : échec de l'envoi des alertes du 2e serveur");
                }
            }
            ecartVu = ecart;
            await Task.Delay(Periode, stoppingToken);
        }
    }
}
