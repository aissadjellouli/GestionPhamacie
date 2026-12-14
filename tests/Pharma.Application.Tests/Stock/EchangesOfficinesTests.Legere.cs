using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Referentiels;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests.Stock;

/// <summary>
/// H2-1 (« go all H2 » du 2026-12-11, scripts 235 et central 121) : mise en relation d'une fiche confrère avec une officine légère par son
/// n° d'agrément ; refus (fiche du groupe, relation déjà ouverte, agrément vide, réponse du central sans énumération) ; retrait ; relève des
/// relations ; liste du groupe sans les légères ; psychotropes toujours refusés avec une officine légère, même permis par le titulaire.
/// </summary>
public partial class EchangesOfficinesTests
{
    private static (GererDemandesRecues Cas, ReseauFaux Depot, CentralConfreres Central, Faux Base) CreerRelations()
    {
        var (depot, central, b) = (new ReseauFaux(), new CentralConfreres(), new Faux());
        return (new GererDemandesRecues(depot, central, SyncReseau(), new CertificatReseau(true), new Horloge(), new Droits(), new MotifsActifs(new MotifsRefus()),
            b, new Signaux()), depot, central, b);
    }

    [Fact]
    public async Task Demande_de_relation_par_agrement_enregistree_et_journalisee()
    {
        var (cas, depot, central, _) = CreerRelations();
        await cas.DemanderRelationAsync(10, "  AG-16-0042 ", Assistant);
        Assert.Equal("AG-16-0042", central.AgrementDemande);
        Assert.Equal(10, depot.RelationEnregistree!.Value.Confrere);
        Assert.Equal("confrere_relation_legere_demandee", depot.RelationEnregistree.Value.J.Action);
        Assert.Equal("AG-16-0042", depot.RelationEnregistree.Value.J.Details!["agrement"]);
    }

    [Theory]
    [InlineData("non_trouvee", "Aucune officine légère")]
    [InlineData("deja_reliee", "déjà en attente ou acceptée")]
    [InlineData("limite", "10 au plus")]
    public async Task Demande_de_relation_refusee_par_le_central_rien_enregistre(string statut, string attendu)
    {
        var (cas, depot, central, _) = CreerRelations();
        central.StatutRelation = statut;
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.DemanderRelationAsync(10, "AG-1", Assistant));
        Assert.Contains(attendu, e.Message);
        Assert.Equal("agrement", e.Champ);
        Assert.Null(depot.RelationEnregistree);
    }

    [Fact]
    public async Task Demande_de_relation_refusee_avant_le_central()
    {
        var (cas, _, central, b) = CreerRelations();
        Assert.Equal("agrement", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.DemanderRelationAsync(10, "  ", Assistant))).Champ);
        Assert.Equal("agrement", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.DemanderRelationAsync(10, new string('A', 41), Assistant))).Champ);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.DemanderRelationAsync(11, "AG-1", Assistant));   // fiche désactivée
        b.Confreres[12] = b.Confreres[10] with { Id = 12, OfficineReseau = OfficineGroupeA };                      // reliée au groupe
        Assert.Contains("déliez-la", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.DemanderRelationAsync(12, "AG-1", Assistant))).Message);
        b.Confreres[13] = b.Confreres[10] with { Id = 13, RelationEtat = "demandee", RelationLegere = Guid.NewGuid() };
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.DemanderRelationAsync(13, "AG-1", Assistant));
        await Assert.ThrowsAnyAsync<Exception>(() => cas.DemanderRelationAsync(10, "AG-1", Vendeur));
        Assert.Empty(central.Appels);
    }

    [Fact]
    public async Task Retrait_de_la_relation_part_au_central_puis_delie_la_fiche()
    {
        var (cas, depot, central, b) = CreerRelations();
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RetirerRelationAsync(10, Assistant));   // aucune relation
        Assert.Empty(central.Appels);
        b.Confreres[10] = b.Confreres[10] with { OfficineReseau = OfficineLegereA, OfficineLegere = true, RelationEtat = "acceptee", RelationLegere = Guid.NewGuid() };
        central.StatutEcriture = "inconnu";   // déjà retirée par l'officine légère : la fiche est déliée quand même
        await cas.RetirerRelationAsync(10, Assistant);
        Assert.Contains("retrait_relation", central.Appels);
        Assert.Equal("confrere_relation_legere_retiree", depot.RelationRetiree!.Value.J.Action);
        Assert.Equal(true, depot.RelationRetiree.Value.J.Details!["deja_close_au_central"]);
    }

    // ---- Script central 131 (décision du titulaire du 2026-12-12) : l'ancienne légère retire une relation reprise depuis la fiche ----

    [Fact]
    public async Task Ancienne_legere_retire_une_relation_reprise_au_central_puis_delie_la_fiche()
    {
        var (cas, depot, central, b) = CreerRelations();
        var relation = Guid.NewGuid();
        central.Passees.Add(new RelationPasseeCentrale(Guid.NewGuid(), OfficineGroupeA, "Autre", "16", null));
        central.Passees.Add(new RelationPasseeCentrale(relation, OfficineLegereA, "Pharmacie A", "16", "Alger-Centre"));
        b.Confreres[10] = b.Confreres[10] with { OfficineReseau = OfficineLegereA };   // fiche reprise : reliée sans mise en relation
        central.StatutEcriture = "ok";
        Assert.Equal(2, (await cas.RelationsPasseesAsync(Assistant)).Count);
        await cas.RetirerRelationPasseeAsync(10, Assistant);
        Assert.Equal(relation, central.PasseeRetiree);   // relation retrouvée au central par l'officine de la fiche
        Assert.Equal((10L, OfficineLegereA), (depot.RelationPasseeRetiree!.Value.Confrere, depot.RelationPasseeRetiree.Value.Officine));
        Assert.Equal("confrere_relation_passee_retiree", depot.RelationPasseeRetiree.Value.J.Action);
        Assert.Equal(Pharma.Domain.Securite.Permissions.StockEchanger, depot.RelationPasseeRetiree.Value.J.PermissionCode);
    }

    [Fact]
    public async Task Retrait_d_une_relation_reprise_refuse_sans_relation_passee_ou_sans_droit()
    {
        var (cas, depot, central, b) = CreerRelations();
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RetirerRelationPasseeAsync(10, Assistant));   // fiche non reliée
        Assert.Empty(central.Appels);
        b.Confreres[10] = b.Confreres[10] with { OfficineReseau = OfficineGroupeA };
        // Reliée à une officine sans relation reprise (groupe) : refusé, rien retiré
        Assert.Contains("version légère", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.RetirerRelationPasseeAsync(10, Assistant))).Message);
        Assert.DoesNotContain("retrait_relation_passee", central.Appels);
        // Le central ne la reconnaît plus (déjà retirée ailleurs) : refusé, fiche gardée
        central.Passees.Add(new RelationPasseeCentrale(Guid.NewGuid(), OfficineGroupeA, "Autre", "16", null));
        central.StatutEcriture = "inconnu";
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RetirerRelationPasseeAsync(10, Assistant));
        Assert.Null(depot.RelationPasseeRetiree);
        // Sans le droit des échanges : refusé avant le central
        await Assert.ThrowsAnyAsync<Exception>(() => cas.RetirerRelationPasseeAsync(10, Vendeur));
        await Assert.ThrowsAnyAsync<Exception>(() => cas.RelationsPasseesAsync(Vendeur));
    }

    [Fact]
    public async Task Liste_du_groupe_sans_les_officines_legeres_et_lien_groupe_refuse_pour_une_fiche_legere()
    {
        var (cas, _, _, b) = CreerRelations();
        var groupe = await cas.OfficinesGroupeAsync(Assistant);
        Assert.Equal([OfficineGroupeA], groupe.Select(o => o.Id));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RelierAsync(10, OfficineLegereA, Assistant));   // légère : jamais par le lien du groupe
        b.Confreres[10] = b.Confreres[10] with { OfficineReseau = OfficineLegereA, OfficineLegere = true, RelationEtat = "acceptee", RelationLegere = Guid.NewGuid() };
        Assert.Contains("retirez-la", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.RelierAsync(10, null, Assistant))).Message);
    }

    [Fact]
    public async Task Releve_lit_les_relations_seulement_si_une_fiche_en_attend()
    {
        var (cas, depot, central, _) = CreerReleve();
        await cas.ExecuterAsync();
        Assert.DoesNotContain("relations", central.Appels);
        depot.ASuivre = true;
        central.Relations.Add(new(Guid.NewGuid(), "acceptee", OfficineLegereA, "Pharmacie Légère", null, "31", null, null, MaintenantReseau));
        var r = await cas.ExecuterAsync();
        Assert.Contains("relations", central.Appels);
        Assert.Single(depot.RelationsAppliquees);
        Assert.Equal(1, r.Changees);
    }

    [Theory]
    [InlineData("relation", "retirée ou pas encore acceptée")]
    [InlineData("service_ferme", "fermés pour le moment")]
    public void Demande_vers_une_legere_refusee_raison_claire(string statut, string attendu) =>
        Assert.Contains(attendu, RegleDemandesReseau.RaisonNonTransmise(statut));

    [Fact]
    public async Task Psychotrope_jamais_echange_avec_une_officine_legere_meme_permis()
    {
        var (cas, b, _) = Creer();
        b.Parametres = new(true, "achat");
        b.Confreres[10] = b.Confreres[10] with { OfficineReseau = OfficineLegereA, OfficineLegere = true, RelationEtat = "acceptee", RelationLegere = Guid.NewGuid() };
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Don(Lot(101, 1)), Assistant));
        Assert.Contains("officine légère", e.Message);
        Assert.Null(b.Ecrit);
        await cas.ExecuterAsync(Don(Lot(100, 1)), Assistant);   // hors psychotropes : permis
        Assert.NotNull(b.Ecrit);
    }

    [Fact]
    public async Task Psychotrope_jamais_demande_a_une_officine_legere_meme_permis()
    {
        var (cas, paniers, b) = Caisse();
        b.Parametres = b.Parametres with { PsychotropesAutorises = true };
        b.Confreres[10] = b.Confreres[10] with { OfficineReseau = OfficineLegereA, OfficineLegere = true, RelationEtat = "acceptee", RelationLegere = Guid.NewGuid() };
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.MettreEnAttenteAsync("Caisse 1", 5, "P", 1, 0, "{}", default, "demande_confrere", null,
            [new ProduitDu(2, "Rivotril 2 mg", 1)], demande: new DemandeAConfrere(10, true)));
        Assert.Equal("produits_dus", e.Champ);
        Assert.Contains("officine légère", e.Message);
        Assert.Empty(paniers.Paniers);
    }

    [Fact]
    public async Task Psychotrope_jamais_relance_vers_une_officine_legere()
    {
        var (cas, d, b, _) = CreerDemandes();
        b.Parametres = b.Parametres with { PsychotropesAutorises = true };
        d.Demandes[5] = Demande(produit: 2);
        b.Confreres[12] = b.Confreres[10] with { Id = 12, Nom = "Légère", OfficineReseau = OfficineLegereA, OfficineLegere = true, RelationEtat = "acceptee",
            RelationLegere = Guid.NewGuid() };
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.RelancerAsync(5, 12, Assistant));
        Assert.Contains("officine légère", e.Message);
    }
}
