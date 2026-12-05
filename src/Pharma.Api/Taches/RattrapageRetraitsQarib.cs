using Pharma.Application.Patients.Qarib;

namespace Pharma.Api.Taches;

/// <summary>
/// Tracodex Qarib, étape « Ordonnance et réservation » (lot E3) : rattrapage des retraits encaissés dont le serveur central n'a pas encore été prévenu (central
/// injoignable au moment de la vente). Un passage toutes les 30 secondes (réglage Qarib:Rattrapage:IntervalleSecondes, 10 à 600) ; sans ligne en file, une seule
/// lecture de base. Active par défaut, indépendante de la relève (Qarib:Releve:Actif) : une vente déjà faite ne doit jamais rester sans suite parce qu'une autre
/// tâche est éteinte. Le journal ne dit que des nombres : ni code, ni référence, ni prénom.
/// </summary>
public sealed class RattrapageRetraitsQaribTache(IServiceProvider services, IConfiguration configuration, ILogger<RattrapageRetraitsQaribTache> logger) : BackgroundService
{
    public const string Reglage = "Qarib:Rattrapage:Actif";

    public static bool Active(IConfiguration c) => c.GetValue(Reglage, true);

    public static TimeSpan Intervalle(IConfiguration c) => TimeSpan.FromSeconds(Math.Clamp(c.GetValue("Qarib:Rattrapage:IntervalleSecondes", 30), 10, 600));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalle = Intervalle(configuration);
        await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                var n = await scope.ServiceProvider.GetRequiredService<RattraperRetraitsQarib>().ExecuterAsync(stoppingToken);
                if (n > 0) logger.LogInformation("Qarib : {Nombre} retrait(s) encaissé(s) signalé(s) au serveur central après coup", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Qarib : rattrapage des retraits impossible, nouvel essai plus tard");
            }
            await Task.Delay(intervalle, stoppingToken);
        }
    }
}
