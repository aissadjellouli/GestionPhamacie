using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;
using Xunit;

namespace Pharma.Domain.Tests;

/// <summary>Chèque client (script 258) : saisie obligatoire, patient exigé, impayé et rattachement de la dette aux ventes.</summary>
public class ChequeClientTests
{
    private static readonly DateOnly Jour = new(2026, 12, 16);

    [Fact]
    public void Un_cheque_complet_est_accepte_et_nettoye()
    {
        var c = ChequeClient.Verifier(" 1234567 ", " BNA ", Jour, " Benali Karim ");
        Assert.Equal(new ChequeClient("1234567", "BNA", Jour, "Benali Karim"), c);
    }

    [Theory]
    [InlineData(null, "BNA", "Tireur", ChequeClient.ChampNumero)]
    [InlineData("12", " ", "Tireur", ChequeClient.ChampBanque)]
    [InlineData("12", "BNA", "", ChequeClient.ChampTireur)]
    public void Un_champ_manquant_est_refuse_sur_son_champ(string? numero, string? banque, string? tireur, string champ)
    {
        var e = Assert.Throws<RegleMetierException>(() => ChequeClient.Verifier(numero, banque, Jour, tireur));
        Assert.Equal(champ, e.Champ);
    }

    [Fact]
    public void Date_obligatoire_et_longueurs_bornees()
    {
        Assert.Equal(ChequeClient.ChampDate, Assert.Throws<RegleMetierException>(() => ChequeClient.Verifier("1", "BNA", null, "T")).Champ);
        Assert.Throws<RegleMetierException>(() => ChequeClient.Verifier(new string('1', 31), "BNA", Jour, "T"));
        Assert.Throws<RegleMetierException>(() => ChequeClient.Verifier("1", new string('b', 81), Jour, "T"));
        Assert.Throws<RegleMetierException>(() => ChequeClient.Verifier("1", "BNA", Jour, new string('t', 121)));
    }

    [Fact]
    public void Rien_de_saisi_aucun_cheque_sinon_controle_complet()
    {
        // Vente sans rien à payer (tiers payant à 100 %, avoir) : le poste n'envoie que des champs vides, aucun chèque n'est exigé
        Assert.Null(ChequeClient.VerifierSiSaisi(null, " ", Jour, ""));
        Assert.Equal(ChequeClient.ChampBanque,
            Assert.Throws<RegleMetierException>(() => ChequeClient.VerifierSiSaisi("123", null, Jour, "T")).Champ);
        Assert.NotNull(ChequeClient.VerifierSiSaisi("123", "BNA", Jour, "T"));
    }

    [Fact]
    public void Le_patient_est_exige()
    {
        Assert.Throws<RegleMetierException>(() => ChequeClient.ExigerPatient(null));
        ChequeClient.ExigerPatient(5);
    }

    [Fact]
    public void Impaye_dates_frais_et_motif_controles()
    {
        var remise = new DateOnly(2026, 12, 10);
        Assert.Equal(("Sans provision", 200m), RegleChequeImpaye.Verifier(Jour, remise, Jour, 200, " Sans provision "));
        Assert.Throws<RegleMetierException>(() => RegleChequeImpaye.Verifier(new DateOnly(2026, 12, 9), remise, Jour, 0, "x"));
        Assert.Throws<RegleMetierException>(() => RegleChequeImpaye.Verifier(Jour.AddDays(1), remise, Jour, 0, "x"));
        Assert.Throws<RegleMetierException>(() => RegleChequeImpaye.Verifier(Jour, remise, Jour, -1, "x"));
        Assert.Throws<RegleMetierException>(() => RegleChequeImpaye.Verifier(Jour, remise, Jour, 0, " "));
        Assert.Throws<RegleMetierException>(() => RegleChequeImpaye.Verifier(Jour, remise, Jour, 0, new string('m', 301)));
    }

    [Fact]
    public void La_dette_se_rattache_a_la_vente_payee_ou_aux_ventes_soldees()
    {
        Assert.Equal([(7L, 1500m)], RegleChequeImpaye.Rattacher(1500, 7, []));
        // Encaissement de dette : ventes soldées par ce règlement, dans l'ordre ; le surplus non imputé n'est rattaché à aucune
        Assert.Equal([(3L, 400m), (4L, 600m)], RegleChequeImpaye.Rattacher(1200, null, [(3, 400), (4, 600)]));
        Assert.Equal([(3L, 400m), (4L, 100m)], RegleChequeImpaye.Rattacher(500, null, [(3, 400), (4, 600)]));
        Assert.Empty(RegleChequeImpaye.Rattacher(500, null, []));
    }
}
