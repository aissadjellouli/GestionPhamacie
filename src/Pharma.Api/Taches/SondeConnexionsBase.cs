using Pharma.Application.SecuriteBase;

namespace Pharma.Api.Taches;

/// <summary>
/// Sonde des connexions à la base qui ne viennent pas de l'API (lot « export », 2026-12-13) : relève pg_stat_activity toutes les 5 secondes.
/// Limite connue : une connexion plus courte que l'intervalle peut échapper au relevé. Un échec est inscrit au journal du serveur (une fois
/// sur soixante en cas de panne durable) ; la sonde ne s'arrête jamais. Suspendue sur un serveur écarté (base en lecture seule).
/// </summary>
public sealed class SondeConnexionsBase(IServiceProvider services, ILogger<SondeConnexionsBase> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var echecs = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                var signalees = await scope.ServiceProvider.GetRequiredService<SurveillerConnexionsBase>().ExecuterAsync(stoppingToken);
                if (signalees > 0) logger.LogWarning("Connexion(s) à la base hors du logiciel signalée(s) au titulaire : {Nombre}", signalees);
                echecs = 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (echecs++ % 60 == 0) logger.LogError(ex, "Sonde des connexions à la base : échec du relevé");
            }
            await Task.Delay(EtatSondeBase.Intervalle, stoppingToken);
        }
    }
}
