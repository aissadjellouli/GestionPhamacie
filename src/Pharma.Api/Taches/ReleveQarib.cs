using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;

namespace Pharma.Api.Taches;

/// <summary>
/// Tracodex Qarib, étape « Ordonnance et réservation » (lot L1) : relève du serveur central toutes les 15 secondes (réglage Qarib:Releve:IntervalleSecondes,
/// 5 à 300) et entretien chaque heure (enveloppes échues effacées, 7 jours au plus). DÉSACTIVÉE PAR DÉFAUT : la tâche n'est lancée que si le réglage
/// <c>Qarib:Releve:Actif</c> est vrai (le central n'est pas encore livré). Même alors, rien ne sort tant que le titulaire n'a pas donné son accord et allumé
/// l'interrupteur (script 212). Le journal ne dit que des nombres : aucune adresse, aucun identifiant de dossier, aucun nom.
/// </summary>
public sealed class ReleveQaribTache(IServiceProvider services, IConfiguration configuration, ILogger<ReleveQaribTache> logger) : BackgroundService
{
    public const string Reglage = "Qarib:Releve:Actif";
    public static readonly TimeSpan IntervalleEntretien = TimeSpan.FromHours(1);

    public static bool Active(IConfiguration c) => c.GetValue<bool>(Reglage);

    public static TimeSpan Intervalle(IConfiguration c) => TimeSpan.FromSeconds(Math.Clamp(c.GetValue("Qarib:Releve:IntervalleSecondes", 15), 5, 300));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalle = Intervalle(configuration);
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        DateTime? dernierEntretien = null;
        string? dernierArret = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                var maintenant = scope.ServiceProvider.GetRequiredService<IHorloge>().MaintenantUtc;
                // Relève d'abord (script 221) : un ordre d'effacement du central confirme un refus resté en cours AVANT que le filet ne libère
                // l'ordonnance (et ne vide la raison gardée), même après un arrêt de l'API de plus de 10 minutes.
                ResultatReleveQarib? r = null;
                Exception? echecReleve = null;
                try { r = await scope.ServiceProvider.GetRequiredService<ReleverQarib>().ExecuterAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested) { echecReleve = ex; }
                // Filet des refus interrompus : à chaque passage, que la relève ait abouti ou non (central muet, erreur).
                // Isolé : son échec ne fait sauter ni le stock mis de côté, ni l'entretien.
                try
                {
                    var liberees = await scope.ServiceProvider.GetRequiredService<LibererRefusInterrompusQarib>().ExecuterAsync(stoppingToken);
                    if (liberees > 0) logger.LogWarning("Qarib : {Nombre} refus interrompu(s), ordonnance(s) remise(s) à juger", liberees);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "Qarib : filet des refus interrompus impossible, nouvel essai au prochain passage");
                }
                if (echecReleve is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(echecReleve);
                if (r is null) throw new InvalidOperationException("Relève Qarib sans résultat.");
                if (r.Recues > 0 || r.Refusees > 0) logger.LogInformation("Qarib : relève, {Recues} demande(s) reçue(s), {Refusees} refusée(s)", r.Recues, r.Refusees);
                if (r.Arret != dernierArret && r.Arret is not (null or ResultatReleveQarib.Inactif))
                    logger.LogWarning("Qarib : relève interrompue ({Motif}), nouvel essai plus tard", r.Arret);
                dernierArret = r.Arret;
                // Script 215 : stock mis de côté aligné sur les réservations actives du central (annulation par le patient, retrait, échéance)
                if (r.Arret is not ResultatReleveQarib.Inactif) await scope.ServiceProvider.GetRequiredService<SynchroniserStockReserveQarib>().ExecuterAsync(stoppingToken);
                if (dernierEntretien is null || maintenant - dernierEntretien >= IntervalleEntretien)
                {
                    dernierEntretien = maintenant;
                    var n = await scope.ServiceProvider.GetRequiredService<EntretenirQarib>().ExecuterAsync(stoppingToken);
                    if (n > 0) logger.LogInformation("Qarib : {Nombre} photo(s) effacée(s) à l'échéance", n);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Qarib : relève impossible, nouvel essai plus tard");
            }
            await Task.Delay(intervalle, stoppingToken);
        }
    }
}
