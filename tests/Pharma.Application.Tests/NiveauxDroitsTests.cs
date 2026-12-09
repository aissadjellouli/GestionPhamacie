using Pharma.Desktop.Services;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>Droits par rôle en quatre niveaux (simplification S5, décision du titulaire du 2026-12-08, option « Raccourci »).</summary>
public class NiveauxDroitsTests
{
    private static readonly PermissionAdminDto[] Stock =
    [
        new("stock.consulter", "Stock", "Voir le stock", false),
        new("stock.ajuster", "Stock", "Ajuster le stock", true),
        new("catalogue.creer", "Stock", "Créer un produit", false),
        new("prix.modifier", "Stock", "Modifier un prix", true),
        new("stock.par_personne", "Stock", "Réglé par personne", false, ParPersonne: true)
    ];

    private static HashSet<string> Avec(params string[] codes) => new(codes, StringComparer.Ordinal);

    [Fact]
    public void Chaque_niveau_coche_les_cases_attendues_du_module()
    {
        Assert.Empty(NiveauxDroits.Codes(Stock, NiveauDroit.Rien)!);
        Assert.Equal(Avec("stock.consulter"), NiveauxDroits.Codes(Stock, NiveauDroit.Regarder));
        Assert.Equal(Avec("stock.consulter", "catalogue.creer"), NiveauxDroits.Codes(Stock, NiveauDroit.Travailler));
        Assert.Equal(Avec("stock.consulter", "catalogue.creer", "stock.ajuster", "prix.modifier"), NiveauxDroits.Codes(Stock, NiveauDroit.Tout));
        Assert.Null(NiveauxDroits.Codes(Stock, NiveauDroit.SurMesure));
    }

    [Fact]
    public void Le_niveau_se_lit_sur_les_cases_et_sinon_sur_mesure()
    {
        Assert.Equal(NiveauDroit.Rien, NiveauxDroits.Niveau(Stock, Avec("caisse.vendre")));   // un autre module ne compte pas
        Assert.Equal(NiveauDroit.Regarder, NiveauxDroits.Niveau(Stock, Avec("stock.consulter")));
        Assert.Equal(NiveauDroit.Travailler, NiveauxDroits.Niveau(Stock, Avec("stock.consulter", "catalogue.creer")));
        Assert.Equal(NiveauDroit.Tout, NiveauxDroits.Niveau(Stock, Avec("stock.consulter", "catalogue.creer", "stock.ajuster", "prix.modifier")));
        Assert.Equal(NiveauDroit.SurMesure, NiveauxDroits.Niveau(Stock, Avec("stock.ajuster")));
    }

    [Fact]
    public void Appliquer_un_niveau_ne_touche_pas_aux_autres_modules_ni_aux_droits_par_personne()
    {
        var accordes = Avec("caisse.vendre", "stock.ajuster", "stock.par_personne");
        NiveauxDroits.Appliquer(accordes, Stock, NiveauDroit.Regarder);
        Assert.Equal(Avec("caisse.vendre", "stock.consulter", "stock.par_personne"), accordes);
        NiveauxDroits.Appliquer(accordes, Stock, NiveauDroit.SurMesure);   // sans effet
        Assert.Equal(Avec("caisse.vendre", "stock.consulter", "stock.par_personne"), accordes);
    }

    [Fact]
    public void Un_module_sans_consultation_ni_droit_sensible_n_offre_que_rien_et_tout()
    {
        PermissionAdminDto[] factures = [new("factures.gerer", "Factures", "Gérer les factures", false)];
        Assert.True(NiveauxDroits.Possible(factures, NiveauDroit.Rien));
        Assert.False(NiveauxDroits.Possible(factures, NiveauDroit.Regarder));
        Assert.False(NiveauxDroits.Possible(factures, NiveauDroit.Travailler));   // mêmes cases que Tout
        Assert.True(NiveauxDroits.Possible(factures, NiveauDroit.Tout));
        Assert.Equal(NiveauDroit.Tout, NiveauxDroits.Niveau(factures, Avec("factures.gerer")));
        Assert.True(NiveauxDroits.Possible(Stock, NiveauDroit.Regarder) && NiveauxDroits.Possible(Stock, NiveauDroit.Travailler));
    }

    [Fact]
    public void Sans_droit_courant_en_plus_de_la_consultation_regarder_est_propose_et_travailler_non()
    {
        PermissionAdminDto[] module = [new("stock.consulter", "Stock", "Voir", false), new("stock.ajuster", "Stock", "Ajuster", true)];
        Assert.True(NiveauxDroits.Possible(module, NiveauDroit.Regarder));
        Assert.False(NiveauxDroits.Possible(module, NiveauDroit.Travailler));
        Assert.Equal(NiveauDroit.Regarder, NiveauxDroits.Niveau(module, Avec("stock.consulter")));
    }

    [Fact]
    public void Les_droits_de_consultation_hors_suffixe_sont_listes()
    {
        Assert.True(NiveauxDroits.EstConsultation(new("rapports.ventes", "Rapports", "Voir les ventes", true)));
        Assert.True(NiveauxDroits.EstConsultation(new("patients.consulter", "Patients", "Voir", false)));
        Assert.False(NiveauxDroits.EstConsultation(new("rapports.marges", "Rapports", "Voir les marges", true)));
    }
}
