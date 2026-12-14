using Pharma.Application.Patients;

namespace Pharma.Api.Taches;

/// <summary>
/// Patients inactifs (script 248) : passage QUOTIDIEN d'anonymisation, sans effet tant que le titulaire ne l'a pas activée (désactivée
/// par défaut, à valider par le juriste). Au plus 1 000 fiches par passage ; le journal ne dit que le nombre, aucun nom.
/// </summary>
public sealed class AnonymisationPatientsTache(IServiceProvider services, ILogger<AnonymisationPatientsTache> logger) : BackgroundService
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                var n = await scope.ServiceProvider.GetRequiredService<AnonymiserPatientsInactifs>().ExecuterAutomatiqueAsync(stoppingToken);
                if (n > 0) logger.LogInformation("Patients inactifs : {Nombre} fiche(s) anonymisée(s)", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Patients inactifs : anonymisation impossible, nouvel essai demain");
            }
            await Task.Delay(Intervalle, stoppingToken);
        }
    }
}
