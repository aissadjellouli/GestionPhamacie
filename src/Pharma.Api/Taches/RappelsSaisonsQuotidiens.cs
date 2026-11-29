using Pharma.Application.Achats;

namespace Pharma.Api.Taches;

/// <summary>
/// Alerte avant chaque saison (script 191) : au démarrage de l'API puis chaque matin à 7 h 30, met en file l'e-mail « Ramadan dans 4 semaines :
/// N produits à renforcer » pour les saisons dont des produits sont à renforcer (une seule fois par saison et occurrence). Le même calcul
/// alimente la pastille de la barre d'état des postes. Jamais bloquant : une erreur est inscrite au journal du serveur.
/// </summary>
public sealed class RappelsSaisonsQuotidiens(IServiceProvider services, ILogger<RappelsSaisonsQuotidiens> logger) : BackgroundService
{
    private static readonly TimeSpan HeureQuotidienne = new(7, 30, 0);
    private static readonly TimeSpan DelaiDemarrage = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(DelaiDemarrage, stoppingToken);   // la base et les destinataires sont prêts
        await RappelerAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            var maintenant = DateTime.Now;
            var prochain = maintenant.Date + HeureQuotidienne;
            if (prochain <= maintenant) prochain = prochain.AddDays(1);
            await Task.Delay(prochain - maintenant, stoppingToken);
            await RappelerAsync(stoppingToken);
        }
    }

    private async Task RappelerAsync(CancellationToken ct)
    {
        try
        {
            using var scope = services.CreateScope();
            var n = await scope.ServiceProvider.GetRequiredService<RappelsSaisons>().ExecuterAsync(ct);
            logger.LogInformation("Alertes de saison mises en file : {Nombre}", n);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Échec de l'alerte avant saison");
        }
    }
}
