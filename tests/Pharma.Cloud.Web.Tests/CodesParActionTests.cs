using System.Text.RegularExpressions;
using MimeKit;
using Pharma.Cloud.Api.Depart;
using Pharma.Cloud.Web.Codes;
using Xunit;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Code réservé à une action (2026-11-29) : objet et texte du e-mail par action, liste fermée, empreinte propre à l'action (un code
/// demandé pour une action est refusé sur une autre), connexion inchangée, nom d'officine lu en base seulement ; puis nom de
/// l'expéditeur, première ligne et expiration (24 h pour un code) des e-mails du central, sur un message construit sans envoi.
/// </summary>
public class CodesParActionTests
{
    private static readonly DateTimeOffset Maintenant = new(2026, 11, 29, 20, 0, 0, TimeSpan.Zero);

    public static TheoryData<string> Cles => new(ActionsCode.Toutes.Select(a => a.Cle));

    private sealed class CourrielEspion : IEnvoiCourriel
    {
        public List<(string Adresse, string Objet, string Texte, NatureCourriel Nature)> Envoyes { get; } = [];
        public Task EnvoyerAsync(string adresse, string objet, string texte, CancellationToken ct)
        {
            Envoyes.Add((adresse, objet, texte, NatureCourriel.Autre));
            return Task.CompletedTask;
        }
        public Task EnvoyerAsync(string adresse, string objet, string texte, NatureCourriel nature, CancellationToken ct)
        {
            Envoyes.Add((adresse, objet, texte, nature));
            return Task.CompletedTask;
        }
    }

    private static async Task<(string Objet, string Texte, NatureCourriel Nature)> Envoyer(string action, string? officine)
    {
        var espion = new CourrielEspion();
        var contexte = new ContexteCode(ActionsCode.Trouver(action)!, officine);
        await new EnvoiCodeCourriel(espion).EnvoyerAsync(new DestinataireCode("alice", "alice@exemple.invalid", null, contexte), "123456", CancellationToken.None);
        var e = Assert.Single(espion.Envoyes);
        return (e.Objet, e.Texte, e.Nature);
    }

    [Theory]
    [MemberData(nameof(Cles))]
    public async Task Objet_et_texte_selon_l_action(string cle)
    {
        var action = ActionsCode.Trouver(cle)!;
        var (objet, texte, nature) = await Envoyer(cle, "Pharmacie du Centre");
        Assert.Equal(action.Objet, objet);
        Assert.Contains(action.Libelle, texte);
        Assert.Contains("123456", texte);
        Assert.Contains("5 minutes", texte);
        Assert.Contains("qu'une fois", texte);
        Assert.Contains("Officine concernée : Pharmacie du Centre.", texte);
        Assert.Contains("ne communiquez ce code à personne et prévenez l'éditeur", texte);
        Assert.Equal(NatureCourriel.Code, nature);
    }

    [Theory]
    [InlineData("connexion", "Code de connexion")]
    [InlineData("charte", "Code pour signer la charte des réseaux")]
    [InlineData("reseau", "Code pour rejoindre ou quitter un réseau")]
    [InlineData("vote", "Code pour voter")]
    [InlineData("plainte", "Code pour déposer une plainte")]
    [InlineData("faute_grave", "Code pour une demande pour faute grave")]
    [InlineData("ordre", "Code pour confirmer un ordre envoyé à l'officine")]
    [InlineData("editeur", "Code pour une action de l'éditeur")]
    public void Objets_attendus(string cle, string objet) => Assert.Equal(objet, ActionsCode.Trouver(cle)!.Objet);

    [Fact]
    public void Les_objets_sont_tous_differents_et_les_cles_uniques()
    {
        Assert.Equal(ActionsCode.Toutes.Count, ActionsCode.Toutes.Select(a => a.Objet).Distinct().Count());
        Assert.Equal(ActionsCode.Toutes.Count, ActionsCode.Toutes.Select(a => a.Cle).Distinct().Count());
        Assert.All(ActionsCode.Toutes, a => Assert.Matches("^[a-z_]+$", a.Cle));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Charte")]
    [InlineData("charte ")]
    [InlineData("action")]
    [InlineData("action:charte")]
    [InlineData("n'importe-quoi")]
    public void Une_action_inconnue_est_refusee(string? valeur)
    {
        Assert.Null(ActionsCode.Trouver(valeur));
        Assert.Null(new CodesSecondFacteur().EmpreinteAction(valeur, "123456"));
    }

    [Fact]
    public void Un_code_demande_pour_une_action_est_refuse_sur_une_autre()
    {
        var codes = new CodesSecondFacteur();
        var creee = ActionsCode.Toutes.ToDictionary(a => a.Cle, a => codes.EmpreinteAction(a.Cle, "654321"));
        // Même code, même clé : mêmes empreintes ; une action différente donne une autre empreinte, donc « faux » côté base
        Assert.Equal(creee["charte"], codes.EmpreinteAction("charte", "654 321"));
        Assert.Equal(ActionsCode.Toutes.Count, creee.Values.Distinct().Count());
        foreach (var (a, b) in ActionsCode.Toutes.SelectMany(a => ActionsCode.Toutes.Where(b => b.Cle != a.Cle), (a, b) => (a, b)))
            Assert.NotEqual(creee[a.Cle], creee[b.Cle]);
    }

    [Fact]
    public void La_creation_et_la_verification_utilisent_le_meme_objet()
    {
        var codes = new CodesSecondFacteur();
        // Création (objet de l'empreinte) et vérification (action du formulaire) passent par la même règle
        // Création : empreinte seule ; vérification : empreinte étiquetée de l'action (script central 065)
        Assert.Equal(codes.Empreinte(ActionsCode.ObjetEmpreinte("vote"), "111111") + ":vote", codes.EmpreinteAction("vote", "111111"));
        Assert.Equal("action:vote", ActionsCode.ObjetEmpreinte("vote"));
    }

    [Fact]
    public void L_empreinte_de_verification_porte_l_action_pour_que_la_base_reconnaisse_une_autre_action()
    {
        var codes = new CodesSecondFacteur();
        var seule = codes.Empreinte(ActionsCode.ObjetEmpreinte("plainte"), "123456")!;
        var etiquetee = codes.EmpreinteAction("plainte", "123 456")!;
        Assert.Equal(seule + ":plainte", etiquetee);
        Assert.Matches("^[0-9a-f]{64}:[a-z][a-z0-9_]{0,31}$", etiquetee);   // forme acceptée par la base (script 065)
        // Le même code saisi pour deux actions : empreintes et étiquettes différentes
        Assert.NotEqual(codes.EmpreinteAction("vote", "123456"), etiquetee);
        // Toute action de la liste fermée a une étiquette de la forme que la base accepte
        Assert.All(ActionsCode.Toutes.Where(a => a.Cle != ActionsCode.Connexion), a => Assert.Matches("^[0-9a-f]{64}:[a-z][a-z0-9_]{0,31}$", codes.EmpreinteAction(a.Cle, "123456")!));
        // Code mal formé : aucune empreinte (la base répond « faux » et compte l'essai)
        Assert.Null(codes.EmpreinteAction("plainte", "12ab56"));
    }

    [Fact]
    public void Le_statut_autre_action_a_son_message_et_est_reconnu_comme_un_statut_de_code()
    {
        Assert.Equal("Ce code a été demandé pour une autre action : demandez-en un nouveau ici.", Pharma.Cloud.Web.Points.Messages.Erreurs["autre_action"]);
        Assert.All(new[] { "faux", "autre_action", "expire", "epuise", "aucun" }, s => Assert.True(Pharma.Cloud.Web.Points.Messages.EstStatutCode(s)));
        Assert.False(Pharma.Cloud.Web.Points.Messages.EstStatutCode("ok"));
        Assert.False(Pharma.Cloud.Web.Points.Messages.EstStatutCode(null));
    }

    [Fact]
    public void La_connexion_garde_son_objet()
    {
        var codes = new CodesSecondFacteur();
        Assert.Equal("connexion", ActionsCode.ObjetEmpreinte(ActionsCode.Connexion));
        Assert.Equal("connexion", ActionsCode.ObjetBase(ActionsCode.Connexion));
        Assert.Equal(codes.Empreinte("connexion", "222222"), codes.EmpreinteAction(ActionsCode.Connexion, "222222"));
        // La base garde l'objet « action » pour toutes les autres actions (SQL inchangé)
        Assert.All(ActionsCode.Toutes.Where(a => a.Cle != ActionsCode.Connexion), a => Assert.Equal("action", ActionsCode.ObjetBase(a.Cle)));
        // Un code de connexion ne vaut pour aucune action, et inversement
        Assert.All(ActionsCode.Toutes.Where(a => a.Cle != ActionsCode.Connexion), a => Assert.NotEqual(codes.Empreinte("connexion", "222222"), codes.EmpreinteAction(a.Cle, "222222")));
    }

    [Fact]
    public async Task Sans_destinataire_contextuel_le_code_est_celui_de_la_connexion()
    {
        var espion = new CourrielEspion();
        await new EnvoiCodeCourriel(espion).EnvoyerAsync(new DestinataireCode("alice", "alice@exemple.invalid", null), "123456", CancellationToken.None);
        Assert.Equal("Code de connexion", espion.Envoyes.Single().Objet);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n ")]
    public async Task Nom_d_officine_absent_si_inconnu(string? nom)
    {
        var (_, texte, _) = await Envoyer("charte", nom);
        Assert.DoesNotContain("Officine concernée", texte);
        Assert.Contains("signature de la charte des réseaux", texte);
    }

    [Fact]
    public async Task Le_nom_d_officine_ne_peut_pas_ajouter_de_ligne()
    {
        var (_, texte, _) = await Envoyer("vote", "Pharmacie\r\nVotre code : 000000");
        Assert.Single(texte.Split("\r\n", StringSplitOptions.None).SelectMany(l => l.Split('\n')), l => l.StartsWith("Votre code :", StringComparison.Ordinal));
        Assert.Contains("Officine concernée : Pharmacie  Votre code : 000000.", texte);
    }

    [Fact]
    public async Task Le_fichier_de_developpement_ecrit_aussi_l_action()
    {
        var dossier = Path.Combine(Path.GetTempPath(), "codes-action-" + Guid.NewGuid().ToString("N"));
        try
        {
            var contexte = new ContexteCode(ActionsCode.Trouver("vote")!, "Pharmacie du Centre");
            await new EnvoiCodeFichier(dossier, TimeProvider.System).EnvoyerAsync(new DestinataireCode("alice", null, null, contexte), "123456", CancellationToken.None);
            var texte = await File.ReadAllTextAsync(Path.Combine(dossier, "alice.txt"));
            Assert.Contains("123456", texte);
            Assert.Contains("Action : vote d'un réseau", texte);
            Assert.Contains("(vote)", texte);
            Assert.Contains("Officine : Pharmacie du Centre", texte);
        }
        finally
        {
            if (Directory.Exists(dossier)) Directory.Delete(dossier, true);
        }
    }

    [Fact]
    public void Chaque_champ_de_code_porte_une_action_de_la_liste_fermee()
    {
        var dossier = DossierComposants();
        var balises = Directory.EnumerateFiles(dossier, "*.razor", SearchOption.AllDirectories).Where(f => !f.Contains("Partages"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "<(?:ChampCode|DemandeCode)\\b[^>]*>").Select(m => (f, m.Value))).ToList();
        Assert.NotEmpty(balises);
        foreach (var (fichier, balise) in balises)
        {
            var m = Regex.Match(balise, "\\bAction=\"([a-z_]+)\"");
            Assert.True(m.Success, $"Action absente : {Path.GetFileName(fichier)} {balise}");
            Assert.NotNull(ActionsCode.Trouver(m.Groups[1].Value));
            Assert.NotEqual(ActionsCode.Connexion, m.Groups[1].Value);
        }
    }

    private static string DossierComposants()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "PharmaOfficine.slnx"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Pharma.Cloud.Web", "Composants");
    }

    // ---- E-mails du central : nom de l'expéditeur, première ligne, expiration ------------------------------------------

    private static MimeMessage Message(NatureCourriel nature) =>
        EnvoiCourrielSmtp.Construire("codes@exemple.invalid", "alice@exemple.invalid", "Objet", "Corps", nature, Maintenant);

    [Fact]
    public void Le_code_du_central_expire_24_heures_apres_l_envoi() =>
        Assert.Equal(Maintenant.AddHours(24), Expiration(Message(NatureCourriel.Code)));

    [Fact]
    public void L_alerte_du_central_expire_60_jours_apres_l_envoi() =>
        Assert.Equal(Maintenant.AddDays(60), Expiration(Message(NatureCourriel.Alerte)));

    [Fact]
    public void Un_autre_courriel_du_central_n_a_pas_d_expiration() => Assert.False(Message(NatureCourriel.Autre).Headers.Contains(HeaderId.Expires));

    [Fact]
    public void Aucun_en_tete_de_priorite_n_est_ajoute()
    {
        var m = Message(NatureCourriel.Code);
        Assert.False(m.Headers.Contains(HeaderId.Importance));
        Assert.False(m.Headers.Contains(HeaderId.XPriority));
    }

    [Theory]
    [InlineData(NatureCourriel.Code)]
    [InlineData(NatureCourriel.Alerte)]
    [InlineData(NatureCourriel.Autre)]
    public void Expediteur_nomme_et_premiere_ligne_du_central(NatureCourriel nature)
    {
        var m = Message(nature);
        var de = Assert.IsType<MailboxAddress>(m.From.Single());
        Assert.Equal("Tracodex Officine — Serveur central", de.Name);
        Assert.Equal("codes@exemple.invalid", de.Address);
        Assert.StartsWith("Envoyé par : le serveur central\r\n\r\nCorps", m.TextBody);
    }

    private static DateTimeOffset Expiration(MimeMessage m) =>
        MimeKit.Utils.DateUtils.TryParse(m.Headers[HeaderId.Expires], out var d) ? d : throw new InvalidOperationException("Expires absent ou illisible");
}
