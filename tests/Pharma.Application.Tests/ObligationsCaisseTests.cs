using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Patients;
using Pharma.Application.Securite;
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

    private static (Encaisser Cas, VentesEspion Ventes, JournalEspion Journal) Caisse(string? wilayaMedecin = "16", params string[] droitsEnPlus) =>
        CaisseAvecValideur(wilayaMedecin, null, droitsEnPlus);

    /// <param name="valideur">Employé dont le code comptoir a été accepté par le serveur pour cette requête (AutorisationCourante), ou null.</param>
    private static (Encaisser Cas, VentesEspion Ventes, JournalEspion Journal) CaisseAvecValideur(string? wilayaMedecin, (long Id, string Nom)? valideur, params string[] droitsEnPlus)
    {
        var autorisation = new Pharma.Application.Securite.AutorisationCourante();
        if (valideur is { } v) (autorisation.AutoriseParId, autorisation.AutoriseParNom) = (v.Id, v.Nom);
        var medecins = new MedecinsEnMemoire();
        medecins.Liste.Add(new Medecin(1, "Dr Fictif", null, Wilaya: wilayaMedecin));
        var ventes = new VentesEspion();
        var journal = new JournalEspion();
        var droits = new DroitsFactices(["caisse.vendre", "psychotropes.delivrer", .. droitsEnPlus]);
        return (new Encaisser(new CatalogueEnMemoire(), new PatientsEnMemoire(new Patient { Id = 3, Nom = "Fictif", OrganismeId = 1 }), ventes,
            new SessionsEnMemoire(), droits, new HorlogeFixe(Jour), new ScansEnMemoire(), journal: journal, autorisation: autorisation, medecins: medecins), ventes, journal);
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
    public async Task Psychotrope_sans_image_valide_par_un_autre_employe_est_encaisse_et_journalise_avec_vendeur_et_valideur()
    {
        var (cas, ventes, journal) = CaisseAvecValideur("16", (9, "Valideur B"), CodeComptoir.ActionOrdonnanceSansImage);
        await cas.ExecuterAsync(Psychotrope("ORD-1", null), 5, "Caisse 1");
        Assert.NotNull(ventes.Recu);
        Assert.Equal(9, ventes.Recu!.ValideurSansImageId);   // inscrit au registre avec la ligne de sortie
        Assert.Contains("vente_ordonnance_sans_image", journal.Actions);
        var detail = journal.Details[journal.Actions.IndexOf("vente_ordonnance_sans_image")];
        Assert.Equal(5L, detail["vendeur_id"]);
        Assert.Equal(9L, detail["valideur_id"]);
        Assert.Equal("Valideur B", detail["valide_par"]);
    }

    [Fact]
    public async Task Le_vendeur_qui_a_le_droit_vendre_sans_ordonnance_ne_valide_pas_seul()
    {
        // Décision du titulaire (2026-12-01) : le droit du vendeur ne suffit jamais pour un psychotrope sans image
        var (cas, ventes, journal) = CaisseAvecValideur("16", null, Permissions.CaisseVendreSansOrdonnance);
        var refus = await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(Psychotrope("ORD-1", null), 5, "Caisse 1"));
        Assert.Equal(CodeComptoir.ActionOrdonnanceSansImage, refus.Permission);
        Assert.Contains("AUTRE employé", refus.Message);
        Assert.Null(ventes.Recu);
        Assert.DoesNotContain("vente_ordonnance_sans_image", journal.Actions);
    }

    [Fact]
    public async Task Le_code_du_vendeur_lui_meme_est_refuse_meme_si_l_action_est_accordee()
    {
        // Filet côté application : si le code accepté est celui du vendeur (ou n'est pas identifié), la vente est refusée
        var (cas, ventes, _) = CaisseAvecValideur("16", (5, "Vendeur"), CodeComptoir.ActionOrdonnanceSansImage);
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(Psychotrope("ORD-1", null), 5, "Caisse 1"));
        Assert.Null(ventes.Recu);
        var (sansValideur, ventes2, _) = CaisseAvecValideur("16", null, CodeComptoir.ActionOrdonnanceSansImage);
        await Assert.ThrowsAsync<DroitRefuseException>(() => sansValideur.ExecuterAsync(Psychotrope("ORD-1", null), 5, "Caisse 1"));
        Assert.Null(ventes2.Recu);
    }

    [Fact]
    public void L_action_sans_image_exige_un_autre_employe_les_autres_actions_non()
    {
        Assert.True(CodeComptoir.ExigeAutreEmploye(CodeComptoir.ActionOrdonnanceSansImage));
        Assert.False(CodeComptoir.ExigeAutreEmploye(CodeComptoir.ActionDroitsChifaExpires));
        Assert.False(CodeComptoir.ExigeAutreEmploye(Permissions.CaisseVendreSansOrdonnance));
        Assert.False(CodeComptoir.ExigeAutreEmploye(null));
    }

    [Fact]
    public async Task Valideurs_proposes_pour_le_psychotrope_sans_image_jamais_le_vendeur_ni_un_employe_sans_le_droit()
    {
        var codes = new CodesEnMemoire();
        codes.Comptes[5] = new CompteComptoir(5, "vendeur", "Vendeur A", "hash:2580", 0, null);        // le vendeur, avec le droit : écarté
        codes.Comptes[9] = new CompteComptoir(9, "valideur.b", "Valideur B", "hash:2580", 0, null);   // un autre employé actif avec le droit
        // Un employé inactif n'a pas de compte actif : il n'est pas dans la liste des comptes avec code (AvecCodeAsync)
        var droits = new DroitsFactices(Permissions.CaisseVendreSansOrdonnance);
        var liste = await new ListerValidateurs(codes, droits).AutorisablesAsync(CodeComptoir.ActionOrdonnanceSansImage, sauf: 5, remisePct: null);
        Assert.Equal([9L], liste.Select(v => v.Id).ToArray());
        // Sans le droit « vendre sans ordonnance » : personne n'est proposé
        Assert.Empty(await new ListerValidateurs(codes, new DroitsFactices("caisse.vendre")).AutorisablesAsync(CodeComptoir.ActionOrdonnanceSansImage, sauf: 5, remisePct: null));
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
