using Pharma.Application.Contacts;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Notifications;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Contrôle commun des coordonnées (lots A et D, 2026-12-15) : la copie du poste (Pharma.Shared.FormatsCoordonnees) répond comme le
/// domaine, et les fiches (contacts, confrère) l'utilisent.
/// </summary>
public class ControleCoordonneesCommunTests
{
    public static TheoryData<string?> Valeurs => new()
    {
        null, "", "0550123456", "06 61 23 45 12", "+213770123456", "021234567", "+21331234567", "0812345678", "05501234", "abc",
        "patient@exemple.dz", " p@x.dz ", "patient@exemple", "a@b@c.dz", "@x.dz", "x @y.dz", new string('a', 250) + "@x.dz"
    };

    [Theory]
    [MemberData(nameof(Valeurs))]
    public void La_copie_du_poste_repond_comme_le_domaine(string? v)
    {
        Assert.Equal(RegleDestinataire.EstMobile(v), FormatsCoordonnees.EstMobile(v));
        Assert.Equal(RegleDestinataire.EstTelephone(v), FormatsCoordonnees.EstTelephone(v));
        Assert.Equal(RegleDestinataire.EstEmail(v), FormatsCoordonnees.EstEmail(v));
    }

    [Theory]
    [InlineData("pharmacie@exemple.dz", true)]
    [InlineData("pharmacie@exemple", false)]     // accepté avant le 2026-12-15 (seul « @ » contrôlé)
    [InlineData("a@b@c.dz", false)]
    public void Fiche_confrere_vrai_controle_de_l_email(string email, bool valable)
    {
        var s = new SaisieConfrere("Pharmacie Essai", null, null, null, null, null, email, false, null);
        if (valable) Assert.Equal(email, RegleEchanges.Confrere(s).Email);
        else Assert.Equal("email", Assert.Throws<RegleMetierException>(() => RegleEchanges.Confrere(s)).Champ);
    }

    [Fact]
    public void Fiche_contact_meme_controle_de_l_email()
    {
        Assert.Equal("p@x.dz", RegleContact.Email(" p@x.dz "));
        Assert.Throws<RegleMetierException>(() => RegleContact.Email("p@x"));
    }
}
