using Pharma.Application.Notifications;
using Pharma.Domain.Notifications;

namespace Pharma.Application.Tests;

/// <summary>
/// Lot C (décision du titulaire du 2026-12-15) : sans modem ou SMS en échec, l'alerte du titulaire part par e-mail si le destinataire a
/// une adresse vérifiée ; sinon elle est signalée au bandeau de l'accueil au lieu de disparaître.
/// </summary>
public class RelaisAlertesTitulaireTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 15, 20, 0, 0, DateTimeKind.Utc);

    /// <summary>Destinataire abonné aux écarts de caisse par SMS seulement (e-mail sur la fiche, canal e-mail non coché).</summary>
    private static Destinataire SmsSeul(long id, string? email, bool valide = true) =>
        new(id, $"Titulaire {id}", email, "0661000000", CanalEmail: false, CanalSms: true, new HashSet<TypeNotification> { TypeNotification.EcartCaisse }, valide, true);

    private static readonly ContenuNotification Ecart = new(TypeNotification.EcartCaisse, "Manque de caisse -500,00 DA", "Manque à la clôture.", null, "Manque de caisse");

    private static NotificationsEnMemoire SansModem(params Destinataire[] d)
    {
        var depot = new NotificationsEnMemoire { Reglages = new NotificationsEnMemoire().Reglages with { ModemPort = null } };
        depot.Destinataires.AddRange(d);
        return depot;
    }

    [Fact]
    public async Task Sans_modem_le_sms_part_par_email_vers_l_adresse_verifiee()
    {
        var depot = SansModem(SmsSeul(1, "titulaire@pharmacie.dz"));
        var nonEnvoyees = new AlertesNonEnvoyeesEnMemoire();

        var n = await new NotificationService(depot, null, nonEnvoyees).MettreEnFileAsync(Ecart);

        Assert.Equal(1, n);
        var m = Assert.Single(depot.Ajoutes);
        Assert.Equal((CanalNotification.Email, "titulaire@pharmacie.dz", "Manque de caisse -500,00 DA"), (m.Canal, m.Adresse, m.Objet));
        Assert.Empty(nonEnvoyees.Notees);
    }

    [Theory]
    [InlineData(null, true)]                 // aucune adresse
    [InlineData("pas-une-adresse", true)]    // adresse invalide
    [InlineData("titulaire@pharmacie.dz", false)]   // fiche non vérifiée
    public async Task Sans_modem_ni_adresse_verifiee_l_alerte_est_signalee_au_bandeau(string? email, bool valide)
    {
        var depot = SansModem(SmsSeul(1, email, valide));
        var nonEnvoyees = new AlertesNonEnvoyeesEnMemoire();

        await new NotificationService(depot, null, nonEnvoyees).MettreEnFileAsync(Ecart);

        Assert.Empty(depot.Ajoutes);
        if (!valide) { Assert.Empty(nonEnvoyees.Notees); return; }   // fiche non vérifiée : elle ne reçoit rien d'ordinaire (règle d'avant)
        var (type, objet, raison) = Assert.Single(nonEnvoyees.Notees);
        Assert.Equal(TypeNotification.EcartCaisse, type);
        Assert.Contains("Titulaire 1", objet);
        Assert.StartsWith("SMS impossible (modem GSM non configuré)", raison);
    }

    [Fact]
    public async Task Destinataire_qui_recoit_deja_l_email_n_a_pas_de_doublon()
    {
        var d = SmsSeul(1, "titulaire@pharmacie.dz") with { CanalEmail = true };
        var depot = SansModem(d);

        await new NotificationService(depot).MettreEnFileAsync(Ecart);

        Assert.Single(depot.Ajoutes);
    }

    [Fact]
    public void Message_de_test_jamais_relaye()
    {
        var d = SmsSeul(1, "titulaire@pharmacie.dz");
        var (messages, perdus) = NotificationService.ConstruireAvecRepli(
            new ContenuNotification(TypeNotification.Test, "Test", "Test", null, "Test"), [d], smsActifs: false);
        Assert.Empty(messages);
        Assert.Empty(perdus);
    }

    private static MessageEnFile Sms(long id, long destinataireId, int tentatives = 0, bool signale = false) =>
        new(id, CanalNotification.Sms, $"Titulaire {destinataireId}", "0661000000", TypeNotification.EcartCaisse, null, "Manque de caisse", null,
            "en_attente", tentatives, Maintenant, null, Maintenant.AddMinutes(-5), null, signale, destinataireId);

    [Fact]
    public async Task Sms_en_echec_relaye_par_email_une_fois_et_les_essais_continuent()
    {
        var depot = new NotificationsEnMemoire { File = { Sms(5, 1) } };
        depot.Destinataires.Add(SmsSeul(1, "titulaire@pharmacie.dz"));
        var nonEnvoyees = new AlertesNonEnvoyeesEnMemoire();

        await new TraiterFileAttente(depot, new EmailEspion(), new SmsEnPanneLot7(), new SecretsFactices(), nonEnvoyees).ExecuterAsync(Maintenant);

        var relais = Assert.Single(depot.Ajoutes);
        Assert.Equal((CanalNotification.Email, "titulaire@pharmacie.dz"), (relais.Canal, relais.Adresse));
        Assert.Contains("relayé par e-mail", relais.Corps);
        Assert.Contains("modem absent", relais.Corps);
        Assert.Equal([5L], depot.Signales);                          // relais fait une seule fois
        Assert.NotNull(depot.Echecs.Single().Prochaine);             // le SMS sera réessayé
        Assert.Empty(nonEnvoyees.Notees);
    }

    [Fact]
    public async Task Sms_en_echec_sans_adresse_signale_au_bandeau_tout_de_suite()
    {
        var depot = new NotificationsEnMemoire { File = { Sms(5, 1) } };
        depot.Destinataires.Add(SmsSeul(1, null));
        var nonEnvoyees = new AlertesNonEnvoyeesEnMemoire();

        await new TraiterFileAttente(depot, new EmailEspion(), new SmsEnPanneLot7(), new SecretsFactices(), nonEnvoyees).ExecuterAsync(Maintenant);

        Assert.Empty(depot.Ajoutes);
        Assert.StartsWith("SMS impossible (modem absent)", Assert.Single(nonEnvoyees.Notees).Raison);
        Assert.Equal([5L], depot.Signales);
    }

    [Fact]
    public async Task Sms_deja_relaye_ou_deja_essaye_n_est_pas_relaye_de_nouveau()
    {
        var depot = new NotificationsEnMemoire { File = { Sms(5, 1, tentatives: 0, signale: true), Sms(6, 1, tentatives: 2) } };
        depot.Destinataires.Add(SmsSeul(1, "titulaire@pharmacie.dz"));

        await new TraiterFileAttente(depot, new EmailEspion(), new SmsEnPanneLot7(), new SecretsFactices(), new AlertesNonEnvoyeesEnMemoire())
            .ExecuterAsync(Maintenant);

        Assert.Empty(depot.Ajoutes);
    }

    [Fact]
    public async Task Modem_absent_du_pc_relais_par_email_aussi()
    {
        var depot = new NotificationsEnMemoire { File = { Sms(5, 1) } };
        depot.Destinataires.Add(SmsSeul(1, "titulaire@pharmacie.dz"));

        await new TraiterFileAttente(depot, new EmailEspion(), new SmsSansPort(), new SecretsFactices()).ExecuterAsync(Maintenant);

        Assert.Contains("indisponible", Assert.Single(depot.Ajoutes).Corps);
    }
}
