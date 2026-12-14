using Pharma.Application.Commun;

namespace Pharma.Api.Taches;

/// <summary>
/// Carnet des opérations (loi 25-11, script 252) : chaînage DIFFÉRÉ du journal des actions, chaque minute (lignes récentes), hors du
/// chemin des écrans ; chaque nuit à 3 h 30, chaînage complet puis vérification de la chaîne (rupture : journal et alerte urgente).
/// </summary>
public sealed class ChainageCarnetTache(IServiceProvider services, ILogger<ChainageCarnetTache> logger) : BackgroundService
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromMinutes(1);
    private DateOnly? derniereVerification;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                var maintenant = DateTime.Now;
                if (maintenant.Hour == 3 && maintenant.Minute >= 30 && derniereVerification != DateOnly.FromDateTime(maintenant))
                {
                    derniereVerification = DateOnly.FromDateTime(maintenant);
                    var etat = await scope.ServiceProvider.GetRequiredService<VerifierCarnet>().ExecuterAsync(stoppingToken);
                    if (etat.RangRupture is null && etat.NonChainees == 0)
                        logger.LogInformation("Carnet des opérations : chaîne intacte ({Lignes} ligne(s))", etat.Lignes);
                    else logger.LogWarning("Carnet des opérations : rupture au rang {Rang}, {NonChainees} ligne(s) non chaînée(s)", etat.RangRupture, etat.NonChainees);
                }
                else
                    await scope.ServiceProvider.GetRequiredService<ICarnetDepot>().ChainerAsync(5_000, false, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Carnet des opérations : chaînage impossible, nouvel essai dans une minute");
            }
            await Task.Delay(Intervalle, stoppingToken);
        }
    }
}
