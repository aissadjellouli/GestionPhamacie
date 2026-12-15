using Pharma.Domain.Commun;
using Pharma.Domain.Notifications;

namespace Pharma.Domain.Tests;

/// <summary>Contrôle commun des coordonnées (décision du 2026-12-15) : aucun canal choisi sans sa coordonnée valable.</summary>
public class ControleCoordonneesTests
{
    [Theory]
    [InlineData("0550123456", true, true)]      // mobile : SMS et appel
    [InlineData("06 61 23 45 12", true, true)]  // espaces acceptés
    [InlineData("+213770123456", true, true)]
    [InlineData("021234567", false, true)]      // fixe d'Alger : appel seulement
    [InlineData("+21331234567", false, true)]   // fixe en +213
    [InlineData("0812345678", false, false)]    // ni mobile ni fixe
    [InlineData("05501234", false, false)]      // trop court
    [InlineData("", false, false)]
    [InlineData(null, false, false)]
    public void Sms_exige_un_mobile_et_l_appel_accepte_un_fixe(string? telephone, bool sms, bool appel)
    {
        Assert.Equal(sms, ControleCoordonnees.Possible(CanalContact.Sms, telephone, null));
        Assert.Equal(appel, ControleCoordonnees.Possible(CanalContact.Appel, telephone, null));
    }

    [Theory]
    [InlineData("patient@exemple.dz", true)]
    [InlineData("  patient@exemple.dz ", true)]
    [InlineData("patient@exemple", false)]
    [InlineData("patient exemple.dz", false)]
    [InlineData("@exemple.dz", false)]
    [InlineData("a@b@c.dz", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Email_exige_une_adresse_valable(string? email, bool attendu) =>
        Assert.Equal(attendu, ControleCoordonnees.Possible(CanalContact.Email, null, email));

    [Fact]
    public void Email_trop_long_refuse() =>
        Assert.False(ControleCoordonnees.PeutRecevoirEmail(new string('a', 250) + "@x.dz"));

    [Fact]
    public void Refus_nomme_le_canal_le_manque_et_le_champ()
    {
        var ex = Assert.Throws<RegleMetierException>(() => ControleCoordonnees.Exiger(CanalContact.Sms, null, "p@x.dz"));
        Assert.Contains("SMS impossible", ex.Message);
        Assert.Contains("numéro de mobile manquant", ex.Message);
        Assert.Equal("telephone", ex.Champ);

        var fixe = Assert.Throws<RegleMetierException>(() => ControleCoordonnees.Exiger(CanalContact.Sms, "021234567", null));
        Assert.Contains("ne peut pas recevoir de SMS", fixe.Message);

        var mail = Assert.Throws<RegleMetierException>(() => ControleCoordonnees.Exiger(CanalContact.Email, "0550123456", "x"));
        Assert.Equal("email", mail.Champ);

        ControleCoordonnees.Exiger(CanalContact.Appel, "021234567", null);   // fixe accepté pour l'appel
    }

    [Fact]
    public void Codes_des_canaux() =>
        Assert.Equal(["sms", "email", "appel"], Enum.GetValues<CanalContact>().Select(c => c.Code()));
}
