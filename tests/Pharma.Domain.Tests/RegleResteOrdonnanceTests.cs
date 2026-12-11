using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>Reste d'ordonnance à délivrer (script 231, Q5 du 2026-12-09).</summary>
public class RegleResteOrdonnanceTests
{
    [Theory]
    [InlineData(3, 1, true)]
    [InlineData(3, 3, false)]   // tout délivré : rien à garder
    [InlineData(3, 4, false)]
    [InlineData(0, 0, false)]
    [InlineData(1001, 1, false)]
    public void Creation_seulement_s_il_reste_quelque_chose(int prescrit, int delivre, bool accepte)
    {
        var e = Record.Exception(() => RegleResteOrdonnance.VerifierCreation("P", prescrit, delivre));
        Assert.Equal(accepte, e is null);
        if (!accepte) Assert.Equal("prescrit", Assert.IsType<RegleMetierException>(e).Champ);
    }

    [Fact]
    public void Delivrance_au_plus_ce_qui_reste_et_reste_ouvert_seulement()
    {
        RegleResteOrdonnance.VerifierDelivrance("P", RegleResteOrdonnance.Ouvert, 5, 2, 3);
        RegleResteOrdonnance.VerifierDelivrance("P", RegleResteOrdonnance.Ouvert, 5, 2, 1);   // nouvelle délivrance partielle
        Assert.Throws<RegleMetierException>(() => RegleResteOrdonnance.VerifierDelivrance("P", RegleResteOrdonnance.Ouvert, 5, 2, 4));
        Assert.Throws<RegleMetierException>(() => RegleResteOrdonnance.VerifierDelivrance("P", RegleResteOrdonnance.Ouvert, 5, 2, 0));
        Assert.Throws<RegleMetierException>(() => RegleResteOrdonnance.VerifierDelivrance("P", RegleResteOrdonnance.Clos, 5, 2, 1));
        Assert.Equal(RegleResteOrdonnance.Delivre, RegleResteOrdonnance.StatutApres(5, 2, 3));
        Assert.Equal(RegleResteOrdonnance.Ouvert, RegleResteOrdonnance.StatutApres(5, 2, 1));
    }

    [Fact]
    public void Cloture_avec_motif()
    {
        Assert.Equal("Servi ailleurs", RegleResteOrdonnance.Motif("  Servi ailleurs "));
        Assert.Throws<RegleMetierException>(() => RegleResteOrdonnance.Motif(" "));
        Assert.Throws<RegleMetierException>(() => RegleResteOrdonnance.Motif("ok"));
        Assert.Throws<RegleMetierException>(() => RegleResteOrdonnance.Motif(new string('x', 301)));
    }

    // ---- Script 232 (décisions du titulaire du 2026-12-11) ----

    [Theory]
    [InlineData(false, false, false)]   // vente sans tiers payant : rien à imposer
    [InlineData(true, false, true)]     // réglage désactivé (défaut) : payé par le patient, volet ou non
    [InlineData(true, true, false)]     // réglage activé : contrôles Chifa habituels
    public void Tiers_payant_sur_un_reste_selon_le_reglage(bool tiersPayant, bool reglage, bool payeParLePatient) =>
        Assert.Equal(payeParLePatient, RegleResteOrdonnance.PayeParLePatient(tiersPayant, reglage));

    [Theory]
    // statut, délivré, délivré par la vente, déjà remis de la vente, rendu, remis attendu
    [InlineData("delivre", 3, 2, 0, 1, 1)]
    [InlineData("delivre", 3, 2, 0, 5, 2)]     // jamais plus que ce que la vente a délivré sur ce reste
    [InlineData("delivre", 3, 2, 1, 2, 1)]     // moins ce qui en a déjà été remis
    [InlineData("ouvert", 1, 1, 0, 3, 1)]
    [InlineData("ouvert", 0, 1, 0, 1, 0)]      // jamais sous 0 délivré (jamais au-delà du prescrit)
    [InlineData("clos", 2, 2, 0, 1, 0)]        // reste clos avec motif : rien
    [InlineData("delivre", 3, 2, 0, 0, 0)]
    public void Remise_des_boites_rendues_bornee(string statut, int delivre, int parLaVente, int dejaRemis, int rendu, int attendu) =>
        Assert.Equal(attendu, RegleResteOrdonnance.QuantiteRemise(statut, delivre, parLaVente, dejaRemis, rendu));

    [Fact]
    public void Remise_rouvre_un_reste_delivre_et_garde_l_etat_sans_remise()
    {
        Assert.Equal(RegleResteOrdonnance.Ouvert, RegleResteOrdonnance.StatutApresRemise("delivre", 3, 3, 1));
        Assert.Equal(RegleResteOrdonnance.Ouvert, RegleResteOrdonnance.StatutApresRemise("ouvert", 3, 2, 2));
        Assert.Equal(RegleResteOrdonnance.Delivre, RegleResteOrdonnance.StatutApresRemise("delivre", 3, 3, 0));
        Assert.Equal(RegleResteOrdonnance.Clos, RegleResteOrdonnance.StatutApresRemise("clos", 3, 1, 0));
        Assert.Contains("clos avec motif", RegleResteOrdonnance.MessageResteClos("Amoxicilline"));
    }
}
