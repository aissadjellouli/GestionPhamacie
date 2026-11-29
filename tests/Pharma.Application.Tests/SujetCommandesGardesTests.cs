using Pharma.Application.Notifications;
using Pharma.Domain.Notifications;

namespace Pharma.Application.Tests;

/// <summary>Décision du titulaire du 2026-11-29 : l'alerte avant saison et le rappel de garde ont leur sujet « Commandes et gardes » (script 193).</summary>
public class SujetCommandesGardesTests
{
    private static Destinataire Dest(long id, params TypeNotification[] types) =>
        new(id, $"Destinataire {id}", $"d{id}@pharmacie.dz", "0661000000", true, true, types.ToHashSet(), true, true);

    [Fact]
    public void Le_sujet_est_abonnable_et_a_son_code()
    {
        Assert.Contains(TypeNotification.CommandesGardes, CodesNotification.Abonnables);
        Assert.Equal("commandes_gardes", TypeNotification.CommandesGardes.Code());
        Assert.Equal(TypeNotification.CommandesGardes, CodesNotification.TypeDepuisCode("commandes_gardes"));
    }

    [Fact]
    public async Task Le_rappel_de_garde_va_aux_abonnes_du_sujet_seulement_par_e_mail()
    {
        var depot = new NotificationsEnMemoire { Destinataires = { Dest(1, TypeNotification.CommandesGardes), Dest(2, TypeNotification.Synchronisation) } };
        Assert.Equal(1, await new AlertesTitulaire(depot, new NotificationService(depot)).GardeAsync("Garde demain : nuit", "Détail"));

        var message = Assert.Single(depot.Ajoutes);
        Assert.Equal((TypeNotification.CommandesGardes, 1L, CanalNotification.Email), (message.Type, message.DestinataireId, message.Canal));
    }

    [Fact]
    public async Task L_alerte_de_saison_va_aux_abonnes_du_sujet_seulement_par_e_mail()
    {
        var depot = new NotificationsEnMemoire { Destinataires = { Dest(1, TypeNotification.CommandesGardes), Dest(2, TypeNotification.Synchronisation) } };
        Assert.Equal(1, await new AlertesTitulaire(depot, new NotificationService(depot)).SaisonAsync("Ramadan dans 3 semaines : 4 produits à renforcer", "Détail"));

        var message = Assert.Single(depot.Ajoutes);
        Assert.Equal((TypeNotification.CommandesGardes, 1L, CanalNotification.Email), (message.Type, message.DestinataireId, message.Canal));
    }

    [Fact]
    public async Task Un_abonne_a_la_seule_synchronisation_ne_recoit_plus_ni_garde_ni_saison()
    {
        var depot = new NotificationsEnMemoire { Destinataires = { Dest(1, TypeNotification.Synchronisation) } };
        var alertes = new AlertesTitulaire(depot, new NotificationService(depot));
        Assert.Equal(0, await alertes.GardeAsync("Garde demain", "Détail"));
        Assert.Equal(0, await alertes.SaisonAsync("Ramadan", "Détail"));
        Assert.Empty(depot.Ajoutes);
    }

    [Fact]
    public async Task L_alerte_de_synchronisation_ne_va_plus_aux_seuls_abonnes_du_sujet_commandes_et_gardes()
    {
        var depot = new NotificationsEnMemoire { Destinataires = { Dest(1, TypeNotification.CommandesGardes) } };
        await new AlertesTitulaire(depot, new NotificationService(depot)).SynchronisationAsync("Retard", "Détail", "Retard");
        Assert.Empty(depot.Ajoutes);
    }
}
