using Pharma.Application.Administration;
using Pharma.Application.Caisse;

namespace Pharma.Api.Taches;

/// <summary>
/// Guetteur des signaux du flux des postes (2026-11-29) : un passage toutes les 30 s tant qu'au moins un poste est abonné ; aucune lecture
/// sinon. Une erreur est journalisée (sans donnée de patient) et le passage suivant réessaie.
/// </summary>
public sealed class GuetteurSignauxTache(IServiceProvider services, GuetteurSignaux guetteur, DiffuseurCaisse diffuseur, ILogger<GuetteurSignauxTache> journal)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var minuterie = new PeriodicTimer(GuetteurSignaux.Intervalle);
        try
        {
            while (await minuterie.WaitForNextTickAsync(stoppingToken))
            {
                if (diffuseur.Nombre == 0)
                {
                    guetteur.Oublier();
                    continue;
                }
                try
                {
                    using var scope = services.CreateScope();
                    var sp = scope.ServiceProvider;
                    await guetteur.ExecuterAsync(sp.GetRequiredService<IVentesEnAttente>(), sp.GetRequiredService<ConsulterCompteursBarre>(),
                        sp.GetRequiredService<MemoireCompteursBarre>(), stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    journal.LogWarning(e, "Guetteur des signaux des postes : passage impossible, nouvel essai dans 30 s");
                }
            }
        }
        catch (OperationCanceledException) { }
    }
}
