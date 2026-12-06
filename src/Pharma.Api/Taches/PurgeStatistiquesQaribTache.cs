using Pharma.Application.Patients.Qarib;

namespace Pharma.Api.Taches;

/// <summary>
/// Tracodex Qarib, statistiques : purge QUOTIDIENNE du journal des événements (patient_qarib_evenement, script 217), indépendante de la tâche Qarib
/// (éteinte par défaut). Supprime par lots les lignes dont l'année civile + 6 ans est terminée ; sans effet si rien n'est échu ou si la table est vide.
/// Le journal ne dit que des nombres : aucun identifiant, aucun nom.
/// </summary>
public sealed class PurgeStatistiquesQaribTache(IServiceProvider services, ILogger<PurgeStatistiquesQaribTache> logger) : BackgroundService
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                var n = await scope.ServiceProvider.GetRequiredService<PurgerStatistiquesQarib>().ExecuterAsync(stoppingToken);
                if (n > 0) logger.LogInformation("Qarib : {Nombre} événement(s) de statistiques purgé(s)", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Qarib : purge des statistiques impossible, nouvel essai demain");
            }
            await Task.Delay(Intervalle, stoppingToken);
        }
    }
}
