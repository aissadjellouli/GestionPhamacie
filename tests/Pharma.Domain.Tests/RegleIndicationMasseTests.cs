using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;

namespace Pharma.Domain.Tests;

/// <summary>Ajout et retrait en masse des produits d'une indication (lot C, 2026-12-01) : <see cref="RegleIndication"/>.</summary>
public class RegleIndicationMasseTests
{
    private static readonly Indication Toux = new(1, "Toux", true);

    private static EtatProduitIndication Etat(long id, int nb = 0, bool associe = false) => new(id, "Produit " + id, nb, associe);

    [Fact]
    public void Deja_associes_ignores_et_doublons_retires()
    {
        var ids = RegleIndication.VerifierAjoutEnMasse(Toux, [10, 11, 10, 12], [Etat(10), Etat(11, 3, associe: true), Etat(12, 19)]);
        Assert.Equal([10L, 12L], ids);
    }

    [Fact]
    public void Indication_desactivee_refusee_meme_pour_un_seul_produit()
    {
        var e = Assert.Throws<RegleMetierException>(() =>
            RegleIndication.VerifierAjoutEnMasse(Toux with { Actif = false }, [10], [Etat(10)]));
        Assert.Contains("désactivée", e.Message);
    }

    [Fact]
    public void Aucun_produit_trop_de_produits_ou_produit_inconnu_refuses()
    {
        Assert.Throws<RegleMetierException>(() => RegleIndication.VerifierAjoutEnMasse(Toux, [], []));
        Assert.Throws<RegleMetierException>(() => RegleIndication.VerifierAjoutEnMasse(Toux, null, []));
        var trop = Enumerable.Range(1, RegleIndication.EnMasseMax + 1).Select(i => (long)i).ToList();
        Assert.Throws<RegleMetierException>(() => RegleIndication.VerifierAjoutEnMasse(Toux, trop, trop.Select(i => Etat(i)).ToList()));
        Assert.Throws<RegleMetierException>(() => RegleIndication.VerifierAjoutEnMasse(Toux, [10, 99], [Etat(10)]));
    }

    [Fact]
    public void Produit_deja_a_vingt_indications_refuse_tout_l_ajout_sauf_s_il_est_deja_associe()
    {
        var plein = Etat(12, RegleIndication.ParProduitMax);
        var e = Assert.Throws<RegleMetierException>(() => RegleIndication.VerifierAjoutEnMasse(Toux, [10, 12], [Etat(10), plein]));
        Assert.Contains("Produit 12", e.Message);
        Assert.Contains("Aucun produit", e.Message);

        // Déjà associé à cette indication : il est simplement ignoré
        Assert.Equal([10L], RegleIndication.VerifierAjoutEnMasse(Toux, [10, 12], [Etat(10), plein with { Associe = true }]));
    }

    [Fact]
    public void Retrait_un_a_cinq_cents_produits_sans_doublon()
    {
        Assert.Equal([5L, 6L], RegleIndication.VerifierRetraitEnMasse([5, 6, 5]));
        Assert.Throws<RegleMetierException>(() => RegleIndication.VerifierRetraitEnMasse([]));
        Assert.Throws<RegleMetierException>(() =>
            RegleIndication.VerifierRetraitEnMasse(Enumerable.Range(1, RegleIndication.EnMasseMax + 1).Select(i => (long)i)));
    }
}
