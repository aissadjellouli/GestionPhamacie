using Pharma.Application.Commun;
using Pharma.Application.Vitrine;

namespace Pharma.Api.Taches;

/// <summary>
/// Tracodex Qarib, chantier « Diffusion » : relit au serveur central l'adresse publique officielle, l'option « QR sur les tickets de caisse », les
/// textes et l'état de publication de l'officine, et GARDE la dernière valeur en base (table vitrine_diffusion_locale, script 209) : le ticket de
/// caisse et l'affiche s'impriment sans jamais attendre le central. Toutes les 30 minutes après une lecture réussie, un nouvel essai toutes les
/// 5 minutes sinon (central injoignable, route absente) ; synchronisation non activée : rien n'est tenté. Le journal ne dit que « réussie » ou
/// « impossible » : aucune adresse ni identifiant.
/// </summary>
public sealed class ActualisationDiffusionVitrine(IServiceProvider services, ILogger<ActualisationDiffusionVitrine> logger) : BackgroundService
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan NouvelEssai = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        DateTime? dernierEssai = null;
        var reussi = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                var maintenant = scope.ServiceProvider.GetRequiredService<IHorloge>().MaintenantUtc;
                if (dernierEssai is null || maintenant - dernierEssai >= (reussi ? Intervalle : NouvelEssai))
                {
                    dernierEssai = maintenant;
                    var avant = reussi;
                    reussi = await scope.ServiceProvider.GetRequiredService<ActualiserDiffusionVitrine>().ExecuterAsync(stoppingToken);
                    if (reussi && !avant) logger.LogInformation("Tracodex Qarib : diffusion lue au serveur central et gardée");
                    else if (!reussi && avant) logger.LogWarning("Tracodex Qarib : diffusion illisible au serveur central, dernière valeur gardée conservée");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                reussi = false;
                logger.LogWarning(ex, "Tracodex Qarib : lecture de la diffusion impossible, nouvel essai plus tard");
            }
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
