using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Patients;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>
/// Obligations de caisse (décisions du titulaire, 2026-12-01) : psychotrope ou stupéfiant (n° et image d'ordonnance, wilaya du médecin),
/// tiers payant (wilaya du médecin). Reproduit le défaut signalé : un psychotrope s'encaissait avec un médecin seul, sans n° d'ordonnance,
/// sans image ni wilaya.
/// </summary>
public class ObligationsCaisseTests
{
    private const string Jeton = "0123456789abcdef0123456789abcdef.jpg";
    private static readonly DateOnly Jour = CatalogueEnMemoire.Aujourdhui;

    private static (Encaisser Cas, VentesEspion Ventes, JournalEspion Journal) Caisse(string? wilayaMedecin = "16", params string[] droitsEnPlus)
    {
        var medecins = new MedecinsEnMemoire();
        medecins.Liste.Add(new Medecin(1, "Dr Fictif", null, Wilaya: wilayaMedecin));
        var ventes = new VentesEspion();
        var journal = new JournalEspion();
        var droits = new DroitsFactices(["caisse.vendre", "psychotropes.delivrer", .. droitsEnPlus]);
        return (new Encaisser(new CatalogueEnMemoire(), new PatientsEnMemoire(new Patient { Id = 3, Nom = "Fictif", OrganismeId = 1 }), ventes,
            new SessionsEnMemoire(), droits, new HorlogeFixe(Jour), new ScansEnMemoire(), journal: journal, medecins: medecins), ventes, journal);
    }

    private static CommandeVente Psychotrope(string? numero, string? jeton, long? medecin = 1) =>
        new([new LigneCommande(7, 70, 1)], false, null, null, 3, new OrdonnanceSaisie(medecin, Jour, numero, jeton, DureeTraitementJours: 30),
            0, ModePaiement.Especes, 100_000m);

    // ---- Défaut signalé : médecin seul, sans n° ni image ni wilaya ----

    [Fact]
    public async Task Psychotrope_avec_un_medecin_seul_sans_numero_ni_image_ni_wilaya_n_est_plus_encaisse()
    {
        var (cas, ventes, _) = Caisse(wilayaMedecin: null);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Psychotrope(null, null), 5, "Caisse 1"));
        Assert.Equal("numero_ordonnance", e.Champ);
        Assert.Null(ventes.Recu);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Psychotrope_sans_numero_d_ordonnance_refuse(string? numero)
    {
        var (cas, ventes, _) = Caisse();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Psychotrope(numero, Jeton), 5, "Caisse 1"));
        Assert.Equal("numero_ordonnance", e.Champ);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Psychotrope_sans_wilaya_du_medecin_refuse_meme_avec_numero_et_image()
    {
        var (cas, ventes, _) = Caisse(wilayaMedecin: null);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Psychotrope("ORD-1", Jeton), 5, "Caisse 1"));
        Assert.Equal("wilaya_medecin", e.Champ);
        Assert.Contains("Dr Fictif", e.Message);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Psychotrope_sans_image_demande_la_validation_d_un_ayant_droit()
    {
        var (cas, ventes, _) = Caisse();
        var refus = await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(Psychotrope("ORD-1", null), 5, "Caisse 1"));
        Assert.Equal(CodeComptoir.ActionOrdonnanceSansImage, refus.Permission);
        Assert.True(CodeComptoir.AutorisableParCollegue(refus.Permission));
        Assert.Equal(Permissions.CaisseVendreSansOrdonnance, CodeComptoir.DroitDuValideur(refus.Permission));
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Psychotrope_sans_image_valide_par_un_ayant_droit_est_encaisse_et_journalise()
    {
        var (cas, ventes, journal) = Caisse("16", CodeComptoir.ActionOrdonnanceSansImage);
        await cas.ExecuterAsync(Psychotrope("ORD-1", null), 5, "Caisse 1");
        Assert.NotNull(ventes.Recu);
        Assert.Contains("vente_ordonnance_sans_image", journal.Actions);
    }

    [Fact]
    public async Task Psychotrope_complet_numero_image_et_wilaya_est_encaisse_sans_validation()
    {
        var (cas, ventes, journal) = Caisse();
        await cas.ExecuterAsync(Psychotrope("ORD-1", Jeton), 5, "Caisse 1");
        Assert.Equal("ORD-1", ventes.Recu!.Ordonnance!.Numero);
        Assert.DoesNotContain("vente_ordonnance_sans_image", journal.Actions);
    }

    [Fact]
    public async Task Psychotrope_sans_ordonnance_du_tout_reste_refuse()
    {
        var (cas, ventes, _) = Caisse();
        var commande = Psychotrope("ORD-1", Jeton) with { Ordonnance = null };
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(commande, 5, "Caisse 1"));
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Vente_hors_registre_ne_demande_ni_numero_ni_image()
    {
        var (cas, ventes, _) = Caisse();
        var commande = new CommandeVente([new LigneCommande(2, 20, 1)], false, null, null, 3, null, 0, ModePaiement.Especes, 100_000m);
        await cas.ExecuterAsync(commande, 5, "Caisse 1");
        Assert.NotNull(ventes.Recu);
    }

    // ---- Tiers payant : wilaya du médecin ----

    private static CommandeVente TiersPayant(long medecin = 1) =>
        new([new LigneCommande(2, 20, 1)], true, 1, 80, 3, new OrdonnanceSaisie(medecin, Jour, null), 0, ModePaiement.Especes, 100_000m);

    [Fact]
    public async Task Tiers_payant_avec_un_medecin_sans_wilaya_refuse_puis_accepte_une_fois_la_wilaya_saisie()
    {
        var (cas, ventes, _) = Caisse(wilayaMedecin: null);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(TiersPayant(), 5, "Caisse 1"));
        Assert.Equal("wilaya_medecin", e.Champ);
        Assert.Null(ventes.Recu);
        var (avec, ventesAvec, _) = Caisse("16");
        await avec.ExecuterAsync(TiersPayant(), 5, "Caisse 1");
        Assert.NotNull(ventesAvec.Recu);
    }

    [Fact]
    public async Task Vente_libre_avec_un_medecin_sans_wilaya_reste_acceptee()
    {
        var (cas, ventes, _) = Caisse(wilayaMedecin: null);
        var commande = new CommandeVente([new LigneCommande(9, 90, 1)], false, null, null, 3, new OrdonnanceSaisie(1, Jour, null), 0, ModePaiement.Especes, 100_000m);
        await cas.ExecuterAsync(commande, 5, "Caisse 1");
        Assert.NotNull(ventes.Recu);
    }

    // ---- Règles pures ----

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, " ", true)]
    [InlineData(true, "N1", false)]
    [InlineData(false, null, false)]
    public void Numero_manquant_seulement_sous_registre(bool sousRegistre, string? numero, bool attendu) =>
        Assert.Equal(attendu, ObligationsCaisse.NumeroManquant(sousRegistre, numero));

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, Jeton, false)]
    [InlineData(false, null, false)]
    public void Image_manquante_seulement_sous_registre(bool sousRegistre, string? jeton, bool attendu) =>
        Assert.Equal(attendu, ObligationsCaisse.ImageManquante(sousRegistre, jeton));

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void Wilaya_exigee_en_tiers_payant_ou_sous_registre(bool tiersPayant, bool sousRegistre, bool attendu) =>
        Assert.Equal(attendu, ObligationsCaisse.WilayaExigee(tiersPayant, sousRegistre));
}
