using MimeKit;
using Pharma.Application.Notifications;
using Pharma.Infrastructure.Notifications;

namespace Pharma.Architecture.Tests;

/// <summary>
/// E-mails de l'officine (2026-11-29) : nom affiché de l'expéditeur, première ligne du texte, expiration (en-tête « Expires »,
/// RFC 4021) selon la nature. Le message est construit par MailKit sans aucun envoi réel.
/// </summary>
public class CourrielsOfficineTests
{
    private static readonly DateTimeOffset Maintenant = new(2026, 11, 29, 20, 0, 0, TimeSpan.Zero);

    private static ConnexionSmtp Connexion(NatureCourriel nature, string? nom) =>
        new("smtp.pharmacie.dz", 587, true, "alertes@pharmacie.dz", "alertes", "x", nature, nom);

    private static MimeMessage Message(NatureCourriel nature, string? nom = "Pharmacie du Centre", string? html = null) =>
        EnvoiEmailMailKit.Construire(Connexion(nature, nom), "titulaire@exemple.invalid", "Objet", new BodyBuilder { TextBody = "Corps du message", HtmlBody = html }, Maintenant);

    [Fact]
    public void Le_code_expire_24_heures_apres_l_envoi()
    {
        var m = Message(NatureCourriel.Code);
        Assert.Equal(Maintenant.AddHours(24), MimeKit.Utils.DateUtils.TryParse(m.Headers[HeaderId.Expires], out var d) ? d : default);
    }

    [Fact]
    public void L_alerte_expire_60_jours_apres_l_envoi()
    {
        var m = Message(NatureCourriel.Alerte);
        Assert.Equal(Maintenant.AddDays(60), MimeKit.Utils.DateUtils.TryParse(m.Headers[HeaderId.Expires], out var d) ? d : default);
    }

    [Fact]
    public void Un_autre_courriel_n_a_pas_d_expiration() => Assert.False(Message(NatureCourriel.Autre).Headers.Contains(HeaderId.Expires));

    [Fact]
    public void Aucun_en_tete_de_priorite_n_est_ajoute()
    {
        var m = Message(NatureCourriel.Code);
        Assert.False(m.Headers.Contains(HeaderId.Importance));
        Assert.False(m.Headers.Contains(HeaderId.XPriority));
    }

    [Fact]
    public void Expediteur_nomme_avec_le_nom_de_l_officine_et_adresse_du_compte_inchangee()
    {
        var de = Assert.IsType<MailboxAddress>(Message(NatureCourriel.Alerte).From.Single());
        Assert.Equal("Logiciel de l'officine — Pharmacie du Centre", de.Name);
        Assert.Equal("alertes@pharmacie.dz", de.Address);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Expediteur_sans_nom_d_officine_connu(string? nom)
    {
        var m = Message(NatureCourriel.Alerte, nom);
        Assert.Equal("Logiciel de l'officine", ((MailboxAddress)m.From.Single()).Name);
        Assert.StartsWith("Envoyé par : le logiciel de l'officine\r\n\r\nCorps du message", m.TextBody);
    }

    [Fact]
    public void Premiere_ligne_du_texte_avec_le_nom_de_l_officine()
    {
        var m = Message(NatureCourriel.Code);
        Assert.StartsWith("Envoyé par : le logiciel de l'officine Pharmacie du Centre\r\n\r\nCorps du message", m.TextBody);
    }

    [Fact]
    public void Premiere_ligne_aussi_dans_la_version_html_apres_l_ouverture_du_corps()
    {
        var m = Message(NatureCourriel.Alerte, html: "<html><body style=\"x\"><h1>Titre</h1></body></html>");
        var ligne = System.Net.WebUtility.HtmlEncode("Envoyé par : le logiciel de l'officine Pharmacie du Centre");
        Assert.Contains($"<body style=\"x\"><p>{ligne}</p><h1>Titre</h1>", m.HtmlBody);
    }

    [Fact]
    public void Un_nom_avec_retour_a_la_ligne_ne_casse_ni_l_expediteur_ni_le_texte()
    {
        var m = Message(NatureCourriel.Code, "Pharmacie\r\nBcc: autre@exemple.invalid");
        Assert.DoesNotContain(m.Headers, h => h.Id == HeaderId.Bcc);
        Assert.Equal("Logiciel de l'officine — Pharmacie  Bcc: autre@exemple.invalid", ((MailboxAddress)m.From.Single()).Name);
    }
}
