using Pharma.Application.Notifications;
using Pharma.Application.Sauvegardes;

namespace Pharma.Api.Taches;

/// <summary>
/// Vide la file des messages toutes les 30 secondes (nouvelles tentatives à délai croissant)
/// et met en file le rapport quotidien une fois l'heure réglée passée.
/// </summary>
public sealed class EnvoiNotifications(IServiceProvider services, ILogger<EnvoiNotifications> logger) : BackgroundService
{
    private static readonly TimeSpan Periode = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Première passe 45 s après le démarrage (2026-12-02, mesure du démarrage de l'API) : les envois (SMTP, modem) ne retardent jamais
    /// l'ouverture du port de l'API, même sous le débogueur ; comme les tâches des gardes (1 min) et des saisons (2 min).
    /// </summary>
    public static readonly TimeSpan DelaiDemarrage = TimeSpan.FromSeconds(45);

    private DateOnly? rappelsOffreVerifiesLe;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(DelaiDemarrage, stoppingToken); }
        catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                // Lot O6 : le rapport quotidien par e-mail fait partie du pack E (pilotage et notifications) ; la file part toujours
                // (alertes de sécurité comprises)
                if (await scope.ServiceProvider.GetRequiredService<Pharma.Application.Offre.IPacksOffre>()
                        .InclusAsync(Pharma.Application.Offre.PacksOffre.Pilotage, stoppingToken)
                    && await scope.ServiceProvider.GetRequiredService<EnvoyerRapportQuotidien>().ExecuterAsync(scope.ServiceProvider.GetRequiredService<Pharma.Application.Commun.IHorloge>().MaintenantLocal, stoppingToken))
                    logger.LogInformation("Rapport quotidien mis en file");
                // Rappels de fin d'offre (90, 60, 30, 15, 7, 1 jours, délai de grâce ; une fois chacun) : une vérification par jour,
                // jamais bloquant pour la file ; refaite au jour suivant ou au redémarrage de l'API
                try
                {
                    var jour = scope.ServiceProvider.GetRequiredService<Pharma.Application.Commun.IHorloge>().Aujourdhui;
                    if (rappelsOffreVerifiesLe != jour)
                    {
                        if (await scope.ServiceProvider.GetRequiredService<Pharma.Application.Offre.RappelsOffre>().ExecuterAsync(stoppingToken) is { } rappel)
                            logger.LogInformation("Rappel de fin d'offre mis en file ({Etape})", rappel);
                        rappelsOffreVerifiesLe = jour;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Rappel de fin d'offre non envoyé");
                }
                var bilan = await scope.ServiceProvider.GetRequiredService<TraiterFileAttente>().ExecuterAsync(DateTime.UtcNow, stoppingToken);
                if (bilan.Envoyes + bilan.Echecs > 0)
                    logger.LogInformation("Notifications : {Envoyes} envoyée(s), {Echecs} en échec (nouvel essai prévu)", bilan.Envoyes, bilan.Echecs);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Échec du traitement de la file des notifications");
            }
            await Task.Delay(Periode, stoppingToken);
        }
    }
}

/// <summary>Sauvegarde automatique quotidienne de la base, vérifiée chaque minute.</summary>
public sealed class SauvegardesAutomatiques(IServiceProvider services, ILogger<SauvegardesAutomatiques> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                if (await scope.ServiceProvider.GetRequiredService<SauvegardeAutomatique>().ExecuterAsync(scope.ServiceProvider.GetRequiredService<Pharma.Application.Commun.IHorloge>().MaintenantLocal, stoppingToken) is { } r)
                    logger.Log(r.Statut == "reussie" ? LogLevel.Information : LogLevel.Error, "Sauvegarde automatique : {Statut} · {Message}", r.Statut, r.Message);
                // Copie de secours trop ancienne : titulaire prévenu (une alerte par période réglée)
                if (await scope.ServiceProvider.GetRequiredService<SurveillerCopieSecours>().ExecuterAsync(stoppingToken))
                    logger.LogWarning("Copie de secours en retard : titulaire prévenu");
                // Aucune sauvegarde réussie sur le disque externe depuis N jours : titulaire prévenu (une alerte par période)
                if (await scope.ServiceProvider.GetRequiredService<SurveillerSauvegardeDisque>().ExecuterAsync(stoppingToken))
                    logger.LogWarning("Aucune sauvegarde sur disque externe depuis le délai réglé : titulaire prévenu");
                // Sauvegardes non chiffrées (clé de restauration pas encore créée) et essai de restauration trimestriel : une alerte par semaine (script 251)
                var (nonChiffree, essai) = await scope.ServiceProvider.GetRequiredService<SurveillerChiffrementSauvegardes>().ExecuterAsync(stoppingToken);
                if (nonChiffree) logger.LogWarning("Sauvegardes non chiffrées (clé de restauration absente) : titulaire prévenu");
                if (essai) logger.LogWarning("Essai de restauration trimestriel en retard : titulaire prévenu");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Échec de la sauvegarde automatique");
            }
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
