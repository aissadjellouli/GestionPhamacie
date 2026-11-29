using Pharma.Application.SecondServeur;

namespace Pharma.Application.Tests;

/// <summary>Décision Q12 : --lever-ecart refusé si l'autre serveur est encore principal avec une timeline plus grande, sauf --forcer.</summary>
public class RefusLeveeEcartTests
{
    private static ReleveServeur Ecriture(long timeline) => new(false, timeline, 1);

    [Fact]
    public void Autre_encore_principal_avec_timeline_plus_grande_est_refuse()
    {
        var c = RefusLeveeEcart.Evaluer(Ecriture(1), Ecriture(2), 1);
        Assert.Equal(RefusLeveeEcart.Constat.AutreEncorePrincipal, c);
        Assert.True(RefusLeveeEcart.Refuse(c, forcer: false));
    }

    [Fact]
    public void L_option_forcer_leve_le_refus()
    {
        var c = RefusLeveeEcart.Evaluer(Ecriture(1), Ecriture(2), 1);
        Assert.False(RefusLeveeEcart.Refuse(c, forcer: true));
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    public void Timeline_de_l_autre_egale_ou_plus_petite_n_est_pas_refusee(long local, long autre) =>
        Assert.Equal(RefusLeveeEcart.Constat.Aucun, RefusLeveeEcart.Evaluer(Ecriture(local), Ecriture(autre), local));

    [Fact]
    public void Autre_en_copie_lecture_seule_n_est_pas_refuse() =>
        Assert.Equal(RefusLeveeEcart.Constat.Aucun, RefusLeveeEcart.Evaluer(Ecriture(1), new ReleveServeur(true, null, 1), 1));

    [Fact]
    public void Autre_injoignable_n_est_pas_refuse_mais_signale()
    {
        var c = RefusLeveeEcart.Evaluer(Ecriture(1), null, 1);
        Assert.Equal(RefusLeveeEcart.Constat.AutreNonVerifie, c);
        Assert.False(RefusLeveeEcart.Refuse(c, forcer: false));
    }

    [Fact]
    public void Releve_local_illisible_se_repere_sur_la_timeline_de_la_ligne_d_ecart()
    {
        Assert.Equal(RefusLeveeEcart.Constat.AutreEncorePrincipal, RefusLeveeEcart.Evaluer(null, Ecriture(3), 2));
        Assert.Equal(RefusLeveeEcart.Constat.AutreNonVerifie, RefusLeveeEcart.Evaluer(null, Ecriture(3), 0));
    }
}
