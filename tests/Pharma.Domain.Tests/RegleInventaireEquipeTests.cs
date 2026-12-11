using Pharma.Domain.Commun;
using Pharma.Domain.Stock;

namespace Pharma.Domain.Tests;

/// <summary>Inventaire à plusieurs employés et répartition des rayons (script 230, décisions du titulaire du 2026-12-11).</summary>
public class RegleInventaireEquipeTests
{
    [Fact]
    public void Reglages_limites_aux_deux_choix_de_chaque_liste()
    {
        RegleInventaireEquipe.VerifierReglages("plusieurs", "conseilles");
        RegleInventaireEquipe.VerifierReglages("un_seul", "imposes");
        Assert.Throws<RegleMetierException>(() => RegleInventaireEquipe.VerifierReglages("tous", "conseilles"));
        Assert.Throws<RegleMetierException>(() => RegleInventaireEquipe.VerifierReglages("plusieurs", null));
    }

    [Fact]
    public void Un_seul_employe_par_produit_refuse_le_collegue_avec_son_nom()
    {
        var e = Assert.Throws<RegleMetierException>(() => RegleInventaireEquipe.VerifierReservation("un_seul", 15, "Karim Mansouri", 14));
        Assert.Equal("En cours de comptage par Karim Mansouri.", e.Message);
        RegleInventaireEquipe.VerifierReservation("un_seul", 14, "Amina Haddad", 14);   // son propre produit
        RegleInventaireEquipe.VerifierReservation("un_seul", null, null, 14);           // produit libre
    }

    [Fact]
    public void Plusieurs_employes_ne_reservent_rien()
    {
        RegleInventaireEquipe.VerifierReservation("plusieurs", 15, "Karim Mansouri", 14);
    }

    [Theory]
    // repartition, inventaire complet, attribué, aide notée, attribué à un autre, accès attendu
    [InlineData("imposes", false, false, false, true, AccesRayon.Autorise)]       // inventaire tournant : la répartition ne joue pas
    [InlineData("imposes", true, true, false, false, AccesRayon.Autorise)]
    [InlineData("imposes", true, false, false, true, AccesRayon.Refuse)]
    [InlineData("imposes", true, false, false, false, AccesRayon.Refuse)]         // imposés inchangé : rayon attribué à personne, comptable par personne
    [InlineData("imposes", true, false, true, true, AccesRayon.Refuse)]           // une aide notée avant le passage en « imposés » ne suffit plus
    [InlineData("conseilles", true, true, false, true, AccesRayon.Autorise)]
    [InlineData("conseilles", true, false, false, true, AccesRayon.AvertirAide)]  // rayon d'un collègue : avertissement
    [InlineData("conseilles", true, false, true, true, AccesRayon.Autorise)]
    [InlineData("conseilles", true, false, false, false, AccesRayon.Autorise)]    // 2026-12-11 : rayon attribué à personne, libre
    public void Acces_aux_rayons_de_l_inventaire_complet(string repartition, bool complet, bool attribue, bool aide, bool autre, AccesRayon attendu) =>
        Assert.Equal(attendu, RegleInventaireEquipe.Acces(repartition, complet, attribue, aide, autre));

    [Fact]
    public void Terminer_demande_confirmation_si_un_collegue_a_compte_depuis_moins_de_10_minutes()
    {
        var maintenant = new DateTime(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc);
        (long, string, DateTime)[] comptes =
        [
            (14, "Amina Haddad", maintenant.AddMinutes(-1)),          // soi-même : jamais
            (15, "Karim Mansouri", maintenant.AddMinutes(-4.5)),
            (16, "Sara Benali", maintenant.AddMinutes(-8))
        ];
        Assert.Equal("Karim Mansouri a compté il y a 4 min : terminer quand même ?", RegleInventaireEquipe.ConfirmationTerminer(comptes, 14, maintenant));
        Assert.Null(RegleInventaireEquipe.ConfirmationTerminer([(15, "Karim Mansouri", maintenant.AddMinutes(-10))], 14, maintenant));
        Assert.Null(RegleInventaireEquipe.ConfirmationTerminer([(14, "Amina Haddad", maintenant)], 14, maintenant));
        Assert.Equal("Karim Mansouri a compté il y a 1 min : terminer quand même ?",
            RegleInventaireEquipe.ConfirmationTerminer([(15, "Karim Mansouri", maintenant.AddSeconds(-20))], 14, maintenant));
    }

    [Fact]
    public void Repartir_de_zero_seulement_en_un_seul_employe_et_sur_le_compte_d_un_collegue()
    {
        RegleInventaireEquipe.VerifierRepartirDeZero("un_seul", true);
        Assert.Throws<RegleMetierException>(() => RegleInventaireEquipe.VerifierRepartirDeZero("plusieurs", true));
        Assert.Throws<RegleMetierException>(() => RegleInventaireEquipe.VerifierRepartirDeZero("un_seul", false));
        Assert.Equal("Déjà compté : 7, par Karim Mansouri, Sara Benali",
            RegleInventaireEquipe.DejaCompte([(14, "Amina Haddad", 2), (15, "Karim Mansouri", 3), (16, "Sara Benali", 4)], 14));
        Assert.Null(RegleInventaireEquipe.DejaCompte([(14, "Amina Haddad", 2)], 14));
    }

    [Fact]
    public void Refus_explique_selon_l_acces()
    {
        Assert.Null(RegleInventaireEquipe.Refus(AccesRayon.Autorise));
        Assert.Contains("Rayons imposés", RegleInventaireEquipe.Refus(AccesRayon.Refuse)!.Message);
        Assert.Contains("noté au journal", RegleInventaireEquipe.Refus(AccesRayon.AvertirAide)!.Message);
        Assert.Contains("attribué à un collègue", RegleInventaireEquipe.MessageAide);
    }

    [Fact]
    public void Total_de_la_ligne_somme_des_comptes_borne()
    {
        Assert.Equal(5, RegleInventaireEquipe.Total([3, 2]));
        Assert.Equal(0, RegleInventaireEquipe.Total([]));
        Assert.Throws<RegleMetierException>(() => RegleInventaireEquipe.Total([RegleInventaire.QuantiteMax, 1]));
    }
}
