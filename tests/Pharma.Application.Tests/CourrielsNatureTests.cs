using Pharma.Application.Administration;
using Pharma.Application.Notifications;
using Pharma.Domain.Notifications;

namespace Pharma.Application.Tests;

/// <summary>Nature (expiration) et nom de l'officine transmis à l'envoi des e-mails de la file (2026-11-29).</summary>
public class CourrielsNatureTests
{
    private static readonly DateTime Maintenant = new(2026, 11, 29, 20, 0, 0, DateTimeKind.Utc);

    private sealed class EspionConnexions : IEnvoiEmail
    {
        public List<ConnexionSmtp> Connexions { get; } = [];
        public Task EnvoyerAsync(ConnexionSmtp c, string adresse, string objet, string texte, string? html, CancellationToken ct = default)
        {
            Connexions.Add(c);
            return Task.CompletedTask;
        }
    }

    private static MessageEnFile Message(long id, TypeNotification type) =>
        new(id, CanalNotification.Email, "Titulaire", "t@pharmacie.dz", type, "Objet", "Corps", null, "en_attente", 0, null, null, Maintenant, null);

    [Theory]
    [InlineData(TypeNotification.EcartCaisse)]
    [InlineData(TypeNotification.LotBloque)]
    [InlineData(TypeNotification.Sauvegarde)]
    [InlineData(TypeNotification.EcartInventaire)]
    [InlineData(TypeNotification.LotDelaisse)]
    [InlineData(TypeNotification.Surveillance)]
    [InlineData(TypeNotification.Synchronisation)]
    [InlineData(TypeNotification.ReglagesCentraux)]
    [InlineData(TypeNotification.SecondServeur)]
    [InlineData(TypeNotification.CommandesGardes)]
    [InlineData(TypeNotification.RapportQuotidien)]
    public void Les_notifications_de_la_file_sont_des_alertes(TypeNotification type) =>
        Assert.Equal(NatureCourriel.Alerte, TraiterFileAttente.NatureDe(type));

    [Fact]
    public void L_essai_d_envoi_n_expire_pas() => Assert.Equal(NatureCourriel.Autre, TraiterFileAttente.NatureDe(TypeNotification.Test));

    [Fact]
    public async Task La_file_transmet_la_nature_et_le_nom_de_l_officine()
    {
        var depot = new NotificationsEnMemoire { File = { Message(1, TypeNotification.LotBloque), Message(2, TypeNotification.Test) } };
        var espion = new EspionConnexions();
        var pharmacie = new PharmacieEnMemoire();
        await pharmacie.EnregistrerAsync(new IdentitePharmacie("Pharmacie du Centre", null, null, null, null, null, "fr"));

        await new TraiterFileAttente(depot, espion, new SmsEspion(), new SecretsFactices(), pharmacie: pharmacie).ExecuterAsync(Maintenant);

        Assert.Equal([NatureCourriel.Alerte, NatureCourriel.Autre], espion.Connexions.Select(c => c.Nature));
        Assert.All(espion.Connexions, c => Assert.Equal("Pharmacie du Centre", c.NomOfficine));
    }

    [Fact]
    public async Task Sans_nom_d_officine_connu_le_nom_reste_absent()
    {
        var depot = new NotificationsEnMemoire { File = { Message(1, TypeNotification.LotBloque) } };
        var espion = new EspionConnexions();

        await new TraiterFileAttente(depot, espion, new SmsEspion(), new SecretsFactices(), pharmacie: new PharmacieEnMemoire()).ExecuterAsync(Maintenant);
        await new TraiterFileAttente(depot, espion, new SmsEspion(), new SecretsFactices()).ExecuterAsync(Maintenant);

        Assert.All(espion.Connexions, c => Assert.Null(c.NomOfficine));
    }
}
