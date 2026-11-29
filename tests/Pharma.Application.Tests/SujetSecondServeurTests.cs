using Pharma.Application.Notifications;
using Pharma.Domain.Notifications;

namespace Pharma.Application.Tests;

/// <summary>Décision du titulaire du 2026-11-29 : les alertes du 2e serveur ont leur sujet « second_serveur », réglable comme les autres.</summary>
public class SujetSecondServeurTests
{
    private static Destinataire Dest(long id, params TypeNotification[] types) =>
        new(id, $"Destinataire {id}", $"d{id}@pharmacie.dz", "0661000000", true, true, types.ToHashSet(), true, true);

    [Fact]
    public void Le_sujet_est_abonnable_et_a_son_code()
    {
        Assert.Contains(TypeNotification.SecondServeur, CodesNotification.Abonnables);
        Assert.Equal("second_serveur", TypeNotification.SecondServeur.Code());
        Assert.Equal(TypeNotification.SecondServeur, CodesNotification.TypeDepuisCode("second_serveur"));
    }

    [Fact]
    public async Task L_alerte_du_2e_serveur_va_aux_abonnes_du_sujet_seulement()
    {
        var depot = new NotificationsEnMemoire { Destinataires = { Dest(1, TypeNotification.SecondServeur), Dest(2, TypeNotification.Synchronisation) } };
        await new AlertesTitulaire(depot, new NotificationService(depot)).SecondServeurAsync("Panne", "Détail", "Panne");

        Assert.NotEmpty(depot.Ajoutes);
        Assert.All(depot.Ajoutes, m => { Assert.Equal(TypeNotification.SecondServeur, m.Type); Assert.Equal(1, m.DestinataireId); });
    }

    [Fact]
    public async Task L_alerte_de_synchronisation_ne_va_plus_aux_seuls_abonnes_du_2e_serveur()
    {
        var depot = new NotificationsEnMemoire { Destinataires = { Dest(1, TypeNotification.SecondServeur) } };
        await new AlertesTitulaire(depot, new NotificationService(depot)).SynchronisationAsync("Retard", "Détail", "Retard");
        Assert.Empty(depot.Ajoutes);
    }

    [Fact]
    public async Task Le_sms_suit_le_reglage_sms_sauvegarde()
    {
        var depot = new NotificationsEnMemoire { Destinataires = { Dest(1, TypeNotification.SecondServeur) } };
        await new AlertesTitulaire(depot, new NotificationService(depot)).SecondServeurAsync("Panne", "Détail", "Panne");
        Assert.Contains(depot.Ajoutes, m => m.Canal == CanalNotification.Sms);
        Assert.Contains(depot.Ajoutes, m => m.Canal == CanalNotification.Email);
    }
}
