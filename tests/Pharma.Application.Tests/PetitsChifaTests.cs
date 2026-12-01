using Pharma.Application.Caisse;
using Pharma.Application.Patients;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>
/// Lot A « petits Chifa » (go du titulaire du 2026-12-01) : vignettes à coller (aperçu de la caisse, ticket), « Saisie dans Chifa par »
/// choisie à la caisse (défaut : le vendeur), pastilles « +75 ans » et « MC » envoyées avec la recherche de patients. Exemples fabriqués.
/// </summary>
public class PetitsChifaTests
{
    private const long Vendeur = 5;

    private static (Encaisser Cas, VentesEspion Ventes, JournalEspion Journal) CasCaisse()
    {
        var volets = new VoletsChifaEnMemoire();
        volets.EmployesActifs[7] = "Karima Fictive";
        var ventes = new VentesEspion();
        var journal = new JournalEspion();
        var cas = new Encaisser(new CatalogueEnMemoire(), new PatientsEnMemoire(), ventes, new SessionsEnMemoire(), new DroitsFactices("caisse.vendre"),
            new HorlogeFixe(CatalogueEnMemoire.Aujourdhui), new ScansEnMemoire(), journal: journal, voletsChifa: volets);
        return (cas, ventes, journal);
    }

    /// <summary>Tiers payant (organisme 1 : CNAS ; 3 : autre organisme), 2 boîtes d'un produit remboursable.</summary>
    private static CommandeVente Commande(long organisme = 1, bool factureeChifa = true, long? saisiePar = null) =>
        new([new LigneCommande(2, 20, 2)], true, organisme, 80, 12, new OrdonnanceSaisie(1, CatalogueEnMemoire.Aujourdhui, null), 0,
            ModePaiement.Especes, 100_000m, FactureeParChifa: factureeChifa, NumeroFactureChifa: factureeChifa ? "06931126" : null,
            SaisieChifaParId: saisiePar);

    [Fact]
    public async Task Apercu_donne_le_nombre_de_vignettes_boites_remboursees()
    {
        var (cas, _, _) = CasCaisse();
        var a = await cas.CalculerAsync(Commande(), Vendeur);
        Assert.Equal(2, a.Vignettes);
    }

    [Fact]
    public async Task Saisie_dans_Chifa_par_defaut_le_vendeur_sans_journal()
    {
        var (cas, ventes, journal) = CasCaisse();
        await cas.ExecuterAsync(Commande(), Vendeur, "Caisse 1");
        Assert.Equal(Vendeur, ventes.Recu!.SaisieChifaPar);
        Assert.DoesNotContain(Encaisser.ActionSaisieChifaPar, journal.Actions);
    }

    [Fact]
    public async Task Saisie_dans_Chifa_par_un_autre_employe_actif_enregistree_et_journalisee()
    {
        var (cas, ventes, journal) = CasCaisse();
        await cas.ExecuterAsync(Commande(saisiePar: 7), Vendeur, "Caisse 1");
        Assert.Equal(7, ventes.Recu!.SaisieChifaPar);
        var i = journal.Actions.IndexOf(Encaisser.ActionSaisieChifaPar);
        Assert.True(i >= 0);
        Assert.Equal("Karima Fictive", journal.Details[i]["saisi_par"]);
        Assert.Equal("T-000001", journal.Details[i]["ticket"]);
    }

    [Fact]
    public async Task Saisie_dans_Chifa_par_un_employe_inconnu_ou_desactive_refusee()
    {
        var (cas, ventes, _) = CasCaisse();
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Commande(saisiePar: 8), Vendeur, "Caisse 1"));
        Assert.Equal("saisie_chifa_par", ex.Champ);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Facturee_par_Chifa_sans_numero_employe_choisi_au_rattachement_du_volet()
    {
        var (_, ventes, _) = CasCaisse();
        var motifs = new MotifsEnMemoire();
        motifs.Motifs.Add(new(101, "volet_absent", "carte_absente", "Pas de carte Chifa présentée", true, false, 10));
        var cas2 = new Encaisser(new CatalogueEnMemoire(), new PatientsEnMemoire(), ventes, new SessionsEnMemoire(), new DroitsFactices("caisse.vendre"),
            new HorlogeFixe(CatalogueEnMemoire.Aujourdhui), new ScansEnMemoire(), voletsChifa: new VoletsChifaEnMemoire(), motifs: motifs);
        await cas2.ExecuterAsync(Commande() with { NumeroFactureChifa = null, MotifSansVoletCode = "carte_absente", SaisieChifaParId = 7 }, Vendeur, "Caisse 1");
        Assert.Null(ventes.Recu!.SaisieChifaPar);
    }

    [Fact]
    public async Task Vente_non_facturee_par_Chifa_aucune_saisie_dans_Chifa()
    {
        var (cas, ventes, journal) = CasCaisse();
        await cas.ExecuterAsync(Commande(factureeChifa: false, saisiePar: 7), Vendeur, "Caisse 1");
        Assert.Null(ventes.Recu!.SaisieChifaPar);
        Assert.DoesNotContain(Encaisser.ActionSaisieChifaPar, journal.Actions);
    }

    private static TicketVente Ticket(string? organisme) => new("T-000001", DateTime.UtcNow, "Vendeur", "Caisse 1", "validee", organisme, 80,
        [
            new LigneTicket("Remboursé fictif", 3, 300, 900, 720),
            new LigneTicket("Parapharmacie fictive", 2, 500, 1000, 0, Medicament: false),
            new LigneTicket("Injection", 1, 200, 200, 160, TauxTva: 0)   // prestation : sans vignette
        ], 2100, 0, 880, 1220, "especes", null, null, null, null);

    [Theory]
    [InlineData("CNAS", 3)]
    [InlineData("CASNOS", 3)]
    [InlineData("MIL", 0)]
    [InlineData(null, 0)]
    public void Ticket_vignettes_a_coller_pour_une_vente_CNAS_ou_CASNOS(string? organisme, int attendu) =>
        Assert.Equal(attendu, Ticket(organisme).Vignettes);

    [Fact]
    public async Task Recherche_de_patients_pastilles_avec_le_droit_de_vendre_seulement()
    {
        var patients = new PatientsEnMemoire();
        patients.Resultats.Add(new PatientResume(1, "Ancien", "Fictif", null, null, 1, "CNAS", 0, 0, null,
            DateNaissance: CatalogueEnMemoire.Aujourdhui.AddYears(-80), Chronique: true));
        patients.Resultats.Add(new PatientResume(2, "Jeune", "Fictif", null, null, null, null, 0, 0, null,
            DateNaissance: CatalogueEnMemoire.Aujourdhui.AddYears(-30)));
        var horloge = new HorlogeFixe(CatalogueEnMemoire.Aujourdhui);

        var vendeur = await new RechercherPatients(patients, new DroitsFactices("caisse.vendre"), horloge).PourEmployeAsync("Fictif", Vendeur);
        Assert.Equal((true, true), (vendeur[0].PlusDe75Ans, vendeur[0].Chronique));
        Assert.Equal((false, false), (vendeur[1].PlusDe75Ans, vendeur[1].Chronique));

        // Sans le droit de vendre (recherche depuis Factures) : aucune pastille, comme l'organisme et la dette
        var factures = await new RechercherPatients(patients, new DroitsFactices("factures.gerer"), horloge).PourEmployeAsync("Fictif", Vendeur);
        Assert.All(factures, p => Assert.Equal((false, false), (p.PlusDe75Ans, p.Chronique)));
    }
}
