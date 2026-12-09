using Pharma.Application.Stock;

namespace Pharma.Api.Taches;

/// <summary>
/// Lot 2c (script 225, central 109) : relève des demandes entre officines du groupe toutes les 15 secondes (réglage Confreres:Releve:IntervalleSecondes,
/// 5 à 300). Active par défaut (réglage <c>Confreres:Releve:Actif</c>) ; sans effet tant que la synchronisation n'est pas activée ; un central sans
/// la route répond « service absent » (écrit une seule fois au journal). Le journal ne dit que des nombres : ni officine, ni produit, ni nom.
/// </summary>
public sealed class ReleveConfreresTache(IServiceProvider services, IConfiguration configuration, ILogger<ReleveConfreresTache> logger) : BackgroundService
{
    public const string Reglage = "Confreres:Releve:Actif";

    public static bool Active(IConfiguration c) => c.GetValue(Reglage, true);

    public static TimeSpan Intervalle(IConfiguration c) => TimeSpan.FromSeconds(Math.Clamp(c.GetValue("Confreres:Releve:IntervalleSecondes", 15), 5, 300));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalle = Intervalle(configuration);
        await Task.Delay(TimeSpan.FromSeconds(25), stoppingToken);
        string? dernierArret = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                var r = await scope.ServiceProvider.GetRequiredService<ReleverDemandesConfrere>().ExecuterAsync(stoppingToken);
                if (r.Envoyees > 0 || r.Recues > 0 || r.Changees > 0)
                    logger.LogInformation("Demandes entre officines : {Envoyees} transmise(s), {Recues} reçue(s), {Changees} changement(s)", r.Envoyees, r.Recues, r.Changees);
                if (r.Arret != dernierArret && r.Arret is not (null or ResultatReleveConfreres.NonActivee))
                    logger.LogWarning("Demandes entre officines : relève interrompue ({Motif}), nouvel essai plus tard", r.Arret);
                dernierArret = r.Arret;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Demandes entre officines : relève impossible, nouvel essai plus tard");
            }
            await Task.Delay(intervalle, stoppingToken);
        }
    }
}
