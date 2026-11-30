using Pharma.Application.Commun;
using Pharma.Application.Gardes;

namespace Pharma.Api.Taches;

/// <summary>
/// Lot RSG (pharmacies de garde) : relit au serveur central les gardes du jour de la zone de l'officine et ses gardes à venir, et les garde en
/// mémoire (ticket de caisse, afficheur client, écran du poste : jamais d'attente du central à ce moment-là). Toutes les 30 minutes, et dès que
/// la lecture du jour manque (nouveau jour, démarrage) avec un nouvel essai toutes les 5 minutes tant que le central ne répond pas ; synchronisation
/// non activée : rien n'est tenté. Après chaque lecture réussie, le rappel de la veille d'une garde de l'officine est mis en file (e-mail, une fois
/// par garde). Le journal ne dit que des nombres : aucun nom de pharmacie.
/// </summary>
public sealed class ActualisationGardes(IServiceProvider services, ILogger<ActualisationGardes> logger) : BackgroundService
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan NouvelEssai = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        DateTime? dernierEssai = null, dernierSucces = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                var horloge = scope.ServiceProvider.GetRequiredService<IHorloge>();
                var maintenant = horloge.MaintenantUtc;
                var memoire = scope.ServiceProvider.GetRequiredService<MemoireGardes>();
                var duree = memoire.Lire(horloge.Aujourdhui) is null ? NouvelEssai : Intervalle;
                var echu = dernierSucces is null || maintenant - dernierSucces >= Intervalle || memoire.Lire(horloge.Aujourdhui) is null;
                if (echu && (dernierEssai is null || maintenant - dernierEssai >= NouvelEssai))
                {
                    dernierEssai = maintenant;
                    var r = await scope.ServiceProvider.GetRequiredService<ActualiserGardes>().ExecuterAsync(stoppingToken);
                    if (r is { Etat: { } etat, DeLaMemoire: false })
                    {
                        dernierSucces = maintenant;
                        var rappels = await scope.ServiceProvider.GetRequiredService<RappelsGarde>().ExecuterAsync(etat, stoppingToken);
                        logger.LogInformation("Pharmacies de garde : {Jour} garde(s) du jour, {Mes} garde(s) de l'officine à venir, {Rappels} rappel(s) mis en file",
                            etat.Jour.Count, etat.Mes.Count, rappels);
                    }
                    else if (r.Indisponible == ResultatGardes.Injoignable)
                    {
                        logger.LogWarning("Pharmacies de garde : serveur central injoignable, nouvel essai dans {Minutes} minutes", (int)duree.TotalMinutes);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Pharmacies de garde : lecture ou rappel impossible, nouvel essai plus tard");
            }
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
