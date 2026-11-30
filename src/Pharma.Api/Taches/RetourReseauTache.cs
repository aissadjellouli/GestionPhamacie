using Pharma.Application.Caisse;
using Pharma.Application.Reseau;

namespace Pharma.Api.Taches;

/// <summary>
/// Retour des réseaux d'officines (décision du titulaire du 2026-11-30) : toutes les 60 s, SEULEMENT s'il y a des recherches refusées pour
/// indisponibilité, essai léger de l'état de zone au central (aucune recherche). Réponse reçue : signal « reseau_dispo » (sans donnée) aux seuls
/// postes concernés ; le vendeur décide de relancer. Aucun sondage permanent ; une erreur est journalisée et le passage suivant réessaie.
/// </summary>
public sealed class RetourReseauTache(IServiceProvider services, DemandesReseauEnAttente demandes, DiffuseurCaisse diffuseur, ILogger<RetourReseauTache> journal)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var minuterie = new PeriodicTimer(SonderRetourReseau.Intervalle);
        try
        {
            while (await minuterie.WaitForNextTickAsync(stoppingToken))
            {
                if (!demandes.EnAttente) continue;
                try
                {
                    using var scope = services.CreateScope();
                    var postes = await scope.ServiceProvider.GetRequiredService<SonderRetourReseau>().ExecuterAsync(stoppingToken);
                    if (postes.Count == 0) continue;
                    diffuseur.SignalerPostes(SortesSignal.ReseauDispo, postes);
                    journal.LogInformation("Réseaux d'officines de nouveau joignables : {Nombre} poste(s) prévenu(s)", postes.Count);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    journal.LogWarning(e, "Retour des réseaux d'officines : essai impossible, nouvel essai dans 60 s");
                }
            }
        }
        catch (OperationCanceledException) { }
    }
}
