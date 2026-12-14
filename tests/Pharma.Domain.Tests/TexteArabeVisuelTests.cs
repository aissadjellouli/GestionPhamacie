using Pharma.Domain.Commun;

namespace Pharma.Domain.Tests;

/// <summary>Mise en forme de l'arabe pour le ticket PDF (lot « petits correctifs », 2026-12-13) : formes des lettres et ordre visuel.</summary>
public class TexteArabeVisuelTests
{
    [Fact]
    public void Texte_sans_arabe_inchange()
    {
        Assert.Equal("  2 × 150,00 DA", TexteArabeVisuel.Visuel("  2 × 150,00 DA"));
        Assert.Equal("", TexteArabeVisuel.Visuel(null));
    }

    [Fact]
    public void Formes_initiale_mediane_finale()
    {
        // بنت : ب initiale, ن médiane, ت finale
        Assert.Equal("ﺑﻨﺖ", TexteArabeVisuel.Former("بنت"));
        // Lettre seule : forme isolée
        Assert.Equal("ﺏ", TexteArabeVisuel.Former("ب"));
    }

    [Fact]
    public void Lettre_qui_ne_lie_pas_la_suivante_coupe_le_mot()
    {
        // دار : د isolée (rien avant), ا finale (liée au د ? non : le د ne lie pas la suivante) → isolée, ر isolée
        Assert.Equal("ﺩﺍﺭ", TexteArabeVisuel.Former("دار"));
        // باب : ب initiale, ا finale, ب isolée (l'alif ne lie pas la suivante)
        Assert.Equal("ﺑﺎﺏ", TexteArabeVisuel.Former("باب"));
    }

    [Fact]
    public void Ligature_lam_alif()
    {
        // لا seul : ligature isolée ; سلام : س initiale, لا finale (ligature), م isolée
        Assert.Equal("ﻻ", TexteArabeVisuel.Former("لا"));
        Assert.Equal("ﺳﻼﻡ", TexteArabeVisuel.Former("سلام"));
    }

    [Fact]
    public void Ordre_visuel_de_droite_a_gauche_chiffres_gardes()
    {
        // Logique « ab 12,50 » écrit en arabe puis un montant : le montant garde son ordre, le mot arabe est retourné et placé à gauche
        var visuel = TexteArabeVisuel.OrdreVisuel("ﺑﻨﺖ 1 234,56");
        Assert.Equal("1 234,56 ﺖﻨﺑ", visuel);
    }

    [Fact]
    public void Montant_suivi_de_dinar_en_arabe()
    {
        // « 150,00 دج » : le nombre reste lisible, « دج » à sa gauche (lu après lui) ; د ne lie pas la suivante : deux formes isolées
        Assert.Equal("\uFE9D\uFEA9 150,00", TexteArabeVisuel.Visuel("150,00 دج"));
    }

    [Fact]
    public void Parentheses_inversees_dans_le_texte_arabe()
    {
        Assert.Equal("(ﺏ)", TexteArabeVisuel.OrdreVisuel("(ﺏ)"));
    }
}
