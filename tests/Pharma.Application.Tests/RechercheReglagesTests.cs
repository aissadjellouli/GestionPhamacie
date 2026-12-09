using Pharma.Desktop.Services;

namespace Pharma.Application.Tests;

/// <summary>
/// Recherche de l'accueil des Réglages (simplification S1, décision du titulaire du 2026-12-08) : l'employé tape ce qu'il veut régler,
/// sans connaître le nom de l'écran ; un onglet trouvé mène à lui.
/// </summary>
public class RechercheReglagesTests
{
    private static readonly RechercheReglages.Ecran[] Ecrans =
    [
        new("Caisse et contrôle", "Règles de la caisse", "admin/caisse", "fond de caisse clôture écart",
            [("regles", "Règles"), ("chifa", "Chifa : délais et seuils"), ("journal", "Journal des actions sensibles")]),
        new("Matériel et sauvegardes", "Imprimantes et étiquettes", "admin/imprimantes", "imprimante ticket afficheur",
            [("tickets", "Tickets et afficheur"), ("etiquettes", "Étiquettes")]),
        new("Équipe", "Utilisateurs et droits", "admin/droits", "employé mot de passe", [("utilisateurs", "Utilisateurs"), ("roles", "Droits par rôle")]),
        new("Fiscal", "Taux de TVA", "admin/taux-tva", "tva taxe", [])
    ];

    [Fact]
    public void Un_mot_cle_mene_a_l_ecran_sans_tenir_compte_des_majuscules_ni_des_accents()
    {
        var r = Assert.Single(RechercheReglages.Chercher(Ecrans, "  FOND de Caisse "));
        Assert.Equal(new RechercheReglages.Resultat("Caisse et contrôle", "Règles de la caisse", null, "admin/caisse"), r);
        Assert.Equal("admin/droits", Assert.Single(RechercheReglages.Chercher(Ecrans, "employe")).Lien);
    }

    [Fact]
    public void Un_onglet_trouve_mene_a_son_adresse_le_premier_onglet_a_l_ecran()
    {
        var r = Assert.Single(RechercheReglages.Chercher(Ecrans, "journal"));
        Assert.Equal(("Journal des actions sensibles", "admin/caisse?rubrique=journal"), (r.Onglet, r.Lien));
        Assert.Equal("admin/droits", RechercheReglages.LienOnglet("admin/droits", Ecrans[2].Onglets, "utilisateurs"));
        Assert.Equal("admin/droits?rubrique=roles", RechercheReglages.LienOnglet("admin/droits", Ecrans[2].Onglets, "roles"));
    }

    [Fact]
    public void Chaque_mot_doit_etre_trouve_meme_dans_le_desordre()
    {
        Assert.Equal("admin/caisse", Assert.Single(RechercheReglages.Chercher(Ecrans, "caisse fond")).Lien);
        // Mots répartis entre l'écran et un onglet : l'écran entier
        Assert.Equal("admin/imprimantes", Assert.Single(RechercheReglages.Chercher(Ecrans, "imprimantes tickets")).Lien);
        Assert.Empty(RechercheReglages.Chercher(Ecrans, "caisse imprimante tva"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Une_saisie_vide_ne_donne_rien(string? saisie) => Assert.Empty(RechercheReglages.Chercher(Ecrans, saisie));

    [Fact]
    public void Un_ecran_sans_onglet_est_trouve_par_son_theme()
    {
        Assert.Equal("admin/taux-tva", Assert.Single(RechercheReglages.Chercher(Ecrans, "fiscal")).Lien);
    }
}
