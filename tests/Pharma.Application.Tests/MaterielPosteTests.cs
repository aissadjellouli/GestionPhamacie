using System.Text.RegularExpressions;
using Pharma.Application.Materiel;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests;

/// <summary>
/// Service matériel, lot 5 (script central 108) : règles du poste avant l'envoi au central (demande de devis, panne signalée) et un message
/// pour chaque statut de refus que le central peut rendre au poste.
/// </summary>
public class MaterielPosteTests
{
    private static LigneDemandeDevis L(string genre, long id, int quantite) => new(genre, id, quantite);

    private static string Champ(Action a) => Assert.Throws<RegleMetierException>(a).Champ ?? "";

    [Fact]
    public void Demande_avec_lignes_ou_message_acceptee_message_remis_sur_une_ligne()
    {
        var (m, l) = RegleMateriel.VerifierDemande("  Besoin   d'un\n second poste  ", [L("formule", 1, 2), L("article", 1, 1)]);
        Assert.Equal("Besoin d'un second poste", m);
        Assert.Equal(2, l.Count);   // une formule et un article de même n° sont deux lignes différentes
        Assert.Null(RegleMateriel.VerifierDemande(null, [L("article", 3, RegleMateriel.QuantiteMax)]).Message);
        Assert.Empty(RegleMateriel.VerifierDemande("Un devis pour un onduleur", null).Lignes);
    }

    [Fact]
    public void Demande_refusee_vide_doublon_quantite_genre_trop_de_lignes_ou_message_invalide()
    {
        Assert.Equal("lignes", Champ(() => RegleMateriel.VerifierDemande("  ", [])));
        Assert.Equal("lignes", Champ(() => RegleMateriel.VerifierDemande(null, [L("article", 4, 1), L("article", 4, 2)])));
        Assert.Equal("lignes", Champ(() => RegleMateriel.VerifierDemande(null, [L("service", 4, 1)])));
        Assert.Equal("lignes", Champ(() => RegleMateriel.VerifierDemande(null, [L("article", 0, 1)])));
        Assert.Equal("quantite", Champ(() => RegleMateriel.VerifierDemande(null, [L("article", 4, 0)])));
        Assert.Equal("quantite", Champ(() => RegleMateriel.VerifierDemande(null, [L("article", 4, RegleMateriel.QuantiteMax + 1)])));
        Assert.Equal("lignes", Champ(() => RegleMateriel.VerifierDemande(null,
            Enumerable.Range(1, RegleMateriel.LignesMax + 1).Select(i => L("article", i, 1)).ToList())));
        Assert.Equal("message", Champ(() => RegleMateriel.VerifierDemande("ok", [])));
        Assert.Equal("message", Champ(() => RegleMateriel.VerifierDemande("<b>devis</b>", [])));
        Assert.Equal("message", Champ(() => RegleMateriel.VerifierDemande(new string('a', 501), [])));
    }

    [Fact]
    public void Panne_nature_connue_ordinateur_exige_pour_un_remplacement_textes_bornes()
    {
        Assert.Equal(("panne", "Écran noir", null), RegleMateriel.VerifierPanne(null, "panne", "  Écran noir ", "  "));
        Assert.Equal(("remplacement_poste", "Disque mort", "Mme B."), RegleMateriel.VerifierPanne(7, "remplacement_poste", "Disque mort", " Mme B. "));
        Assert.Equal("nature", Champ(() => RegleMateriel.VerifierPanne(null, null, "Écran noir", null)));
        Assert.Equal("nature", Champ(() => RegleMateriel.VerifierPanne(null, "vol", "Écran noir", null)));
        Assert.Equal("parc", Champ(() => RegleMateriel.VerifierPanne(null, "remplacement_poste", "Disque mort", null)));
        Assert.Equal("description", Champ(() => RegleMateriel.VerifierPanne(null, "panne", "ab", null)));
        Assert.Equal("description", Champ(() => RegleMateriel.VerifierPanne(null, "panne", "<script>", null)));
        Assert.Equal("contact", Champ(() => RegleMateriel.VerifierPanne(null, "panne", "Écran noir", "x")));
    }

    /// <summary>Chaque statut de refus des deux fonctions du poste (script 108) a son propre message, jamais celui de la réponse inattendue.</summary>
    [Theory]
    [InlineData("cloud_poste_materiel_demander_devis", "")]
    [InlineData("cloud_poste_materiel_signaler", "_pannes")]
    public void Chaque_statut_de_refus_du_central_a_son_message(string fonction, string suffixeLimite)
    {
        var script = File.ReadAllText(Path.Combine(Racine(), "database", "migration", "cloud", "108_materiel_demandes_poste.sql"));
        var debut = script.IndexOf("CREATE OR REPLACE FUNCTION " + fonction + "(", StringComparison.Ordinal);
        Assert.True(debut >= 0, fonction);
        var corps = script[debut..script.IndexOf("END $$;", debut, StringComparison.Ordinal)];
        var statuts = Regex.Matches(corps, @"r := '([a-z_]+)'|THEN '([a-z_]+)'|SELECT '([a-z_]+)'::text")
            .Select(m => m.Groups.Values.Skip(1).First(g => g.Success).Value).Where(s => s != "ok").Distinct().ToList();
        Assert.Contains("limite", statuts);
        var inattendu = RegleMateriel.Refus("inattendu").Message;
        foreach (var s in statuts)
            Assert.NotEqual(inattendu, RegleMateriel.Refus(s == "limite" ? "limite" + suffixeLimite : s).Message);
    }

    private static string Racine()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "database"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }
}
