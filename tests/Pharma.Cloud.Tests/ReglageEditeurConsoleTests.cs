using Pharma.Cloud.Api;
using Pharma.Cloud.Api.Reglages;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Réglage de l'éditeur (script central 135) : commande --reglage-editeur (langue du ticket, droit de timbre), lecture des options sans
/// base ; « global » réservé à une officine ; auteur obligatoire pour un changement ; texte affiché.
/// </summary>
public class ReglageEditeurConsoleTests
{
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-555555555555");

    [Fact]
    public void Commande_connue_de_la_console() => Assert.Contains(ReglageEditeurAdministration.Commande, ConsoleAdministration.Commandes);

    [Fact]
    public void Sans_option_c_est_une_lecture_sans_auteur()
    {
        var d = ReglageEditeurAdministration.Lire(["--reglage-editeur"], null);
        Assert.True(d.Lecture);
    }

    [Fact]
    public void Arabe_pour_une_officine_et_timbre_des_tickets()
    {
        var d = ReglageEditeurAdministration.Lire(
            ["--reglage-editeur", "--officine", Officine.ToString(), "--langue-ticket", "ar", "--timbre-tickets", "oui", "--auteur", "Éditeur"], Officine);
        Assert.False(d.Lecture);
        Assert.Equal("ar", d.Langue.Valeur);
        Assert.True(d.Tickets is { Donne: true, Global: false, Valeur: true });
        Assert.False(d.Factures.Donne);
    }

    [Theory]
    [InlineData("--langue-ticket", "en")]
    [InlineData("--timbre-factures", "peut-etre")]
    [InlineData("--timbre-tickets", "1")]
    public void Valeur_illisible_refusee(string option, string valeur) =>
        Assert.Throws<ArgumentException>(() => ReglageEditeurAdministration.Lire(["--reglage-editeur", option, valeur, "--auteur", "x"], null));

    [Fact]
    public void Global_refuse_sans_officine() =>
        Assert.Throws<ArgumentException>(() => ReglageEditeurAdministration.Lire(["--reglage-editeur", "--langue-ticket", "global", "--auteur", "x"], null));

    [Fact]
    public void Global_accepte_pour_une_officine()
    {
        var d = ReglageEditeurAdministration.Lire(["--reglage-editeur", "--langue-ticket", "global", "--auteur", "x"], Officine);
        Assert.True(d.Langue is { Donne: true, Global: true });
    }

    [Fact]
    public void Changement_sans_auteur_refuse() =>
        Assert.Throws<ArgumentException>(() => ReglageEditeurAdministration.Lire(["--reglage-editeur", "--timbre-factures", "oui"], null));

    [Fact]
    public void Bareme_absent_ou_illisible_refuse()
    {
        Assert.Throws<ArgumentException>(() => ReglageEditeurAdministration.LireBareme(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json")));
        var chemin = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        File.WriteAllText(chemin, "[1, 2]");
        try { Assert.Throws<ArgumentException>(() => ReglageEditeurAdministration.LireBareme(chemin)); }
        finally { File.Delete(chemin); }
    }

    [Fact]
    public void Texte_affiche_par_defaut_francais_et_timbre_desactive()
    {
        var texte = ReglageEditeurAdministration.Decrire(
            """{"format":"editeur-v1","langue_ticket":"fr","droit_timbre":{"factures":false,"tickets":false,"bareme":{"seuil":300}}}""", null);
        Assert.Contains("toutes les officines", texte);
        Assert.Contains("langue du ticket français", texte);
        Assert.Contains("factures payées en espèces désactivé", texte);
        Assert.Contains("tickets payés en espèces désactivé", texte);
    }
}
