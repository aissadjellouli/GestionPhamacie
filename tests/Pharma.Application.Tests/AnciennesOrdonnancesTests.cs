using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>
/// Délivrance sur une ancienne ordonnance du patient (script 233, décisions du titulaire du 2026-12-09, A1 à A4) : ordonnance d'une vente
/// passée du même patient, dans l'âge maximal, sous le maximum de délivrances, produits de liste I ou II de l'ordonnance (jamais un
/// psychotrope), au plus la quantité d'origine, toujours en vente libre, droit ou code d'un ayant droit, journal.
/// </summary>
public class AnciennesOrdonnancesTests
{
    private const long Patient = 50, Vendeur = 9, Ordo = 40;
    private static readonly DateOnly Jour = CatalogueEnMemoire.Aujourdhui;

    private sealed class Faux : IAnciennesOrdonnances
    {
        public ParametresAncienneOrdonnance Parametres { get; set; } = new();
        public List<AncienneOrdonnance> Ordonnances { get; } = [];
        public (ParametresAncienneOrdonnance P, JournalDansTransaction J)? Enregistre;
        public Task<ParametresAncienneOrdonnance> ParametresAsync(CancellationToken ct = default) => Task.FromResult(Parametres);
        public Task EnregistrerParametresAsync(ParametresAncienneOrdonnance p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            Enregistre = (p, journal);
            return Task.CompletedTask;
        }
        public Task<AncienneOrdonnance?> OrdonnanceAsync(long id, CancellationToken ct = default) => Task.FromResult(Ordonnances.FirstOrDefault(o => o.Id == id));
        public Task<IReadOnlyList<AncienneOrdonnance>> PatientAsync(long patientId, DateOnly dateMin, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AncienneOrdonnance>>(Ordonnances.Where(o => o.PatientId == patientId && o.DatePrescription >= dateMin).ToList());
    }

    /// <summary>Ordonnance du patient : Sintrom (liste I) × 2, Alprazolam (psychotrope) × 1, Amoxicilline (sans liste) × 1.</summary>
    private static AncienneOrdonnance Ancienne(long id = Ordo, long patient = Patient, int moisAvant = 3, int delivrances = 0, long? medecin = 1,
        bool resteOuvert = false) =>
        new(id, patient, Jour.AddMonths(-moisAvant), "N-1", medecin, "Dr ESSAI", false, 900, "T-000900", DateTime.UtcNow.AddMonths(-moisAvant),
            [new(9, "Sintrom", 2, resteOuvert), new(7, "Alprazolam", 1, false), new(2, "Amoxicilline", 1, false)], delivrances, null);

    private static (Encaisser Cas, VentesEspion Ventes) Caisse(Faux f, params string[] droits) => Caisse(f, new CatalogueEnMemoire(), droits);

    private static (Encaisser Cas, VentesEspion Ventes) Caisse(Faux f, CatalogueEnMemoire catalogue, params string[] droits)
    {
        var ventes = new VentesEspion();
        var patients = new PatientsEnMemoire
        {
            Fiche = new Pharma.Application.Patients.FichePatient(Patient, "ESSAI", null, null, null, null, "690755008888/02", 1, false, 0,
                DateFinDroit: Jour.AddDays(200))
        };
        return (new Encaisser(catalogue, patients, ventes, new SessionsEnMemoire(),
            new DroitsFactices(droits.Length == 0 ? ["caisse.vendre", Permissions.CaisseAncienneOrdonnance] : droits),
            new HorlogeFixe(Jour), new ScansEnMemoire(), journal: new JournalEspion(), voletsChifa: new VoletsChifaEnMemoire(), anciennes: f), ventes);
    }

    private static CommandeVente Vente(int quantite = 2, long produit = 9, long lot = 90, bool tiersPayant = false, bool ordonnance = false,
        long? ancienne = Ordo, params LigneCommande[] autres) =>
        new([new LigneCommande(produit, lot, quantite), .. autres], tiersPayant, tiersPayant ? 1 : null, tiersPayant ? 80 : null, Patient,
            ordonnance ? new OrdonnanceSaisie(1, Jour, null) : null, 0, ModePaiement.Especes, 100_000m,
            MotifSansVoletCode: tiersPayant ? "carte_absente" : null, AncienneOrdonnanceId: ancienne);

    private static Faux Avec(AncienneOrdonnance o, ParametresAncienneOrdonnance? p = null)
    {
        var f = new Faux { Parametres = p ?? new() };
        f.Ordonnances.Add(o);
        return f;
    }

    [Fact]
    public async Task Delivrance_acceptee_vente_libre_rattachee_a_l_ordonnance_et_journalisee_sans_le_droit_vendre_sans_ordonnance()
    {
        var (cas, ventes) = Caisse(Avec(Ancienne(delivrances: 1), new(12, 3)));
        await cas.ExecuterAsync(Vente(quantite: 2), Vendeur, "Caisse 1");
        var r = ventes.Recu!;
        Assert.Equal(TypeVente.Libre, r.Vente.Type);
        Assert.Equal(0m, r.Vente.PartOrganisme);
        Assert.Null(r.Ordonnance);   // aucune nouvelle ordonnance : la vente est rattachée à l'ancienne
        var a = r.AncienneOrdonnance!;
        Assert.Equal((Ordo, Patient, (int?)3), (a.OrdonnanceId, a.PatientId, a.DelivrancesMax));
        Assert.Equal(Jour.AddMonths(-12), a.DateMin);
        var l = Assert.Single(a.Lignes);
        Assert.Equal((9L, 2), (l.ProduitId, l.Quantite));
        var j = r.Journaux!.Single(x => x.Action == Encaisser.ActionAncienneOrdonnance);
        Assert.Equal(Permissions.CaisseAncienneOrdonnance, j.PermissionCode);
        var d = j.Details(new ContexteJournal(1, "T-000001"));
        Assert.Equal(2, d["delivrance_n"]);
        Assert.Equal(true, d["vente_libre"]);
        Assert.DoesNotContain(r.Journaux!, x => x.Action == "vente_sans_ordonnance");
    }

    [Fact]
    public async Task Tiers_payant_refuse_A4_des_l_apercu()
    {
        var (cas, ventes) = Caisse(Avec(Ancienne()));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.CalculerAsync(Vente(tiersPayant: true), Vendeur));
        Assert.Equal("tiers_payant", e.Champ);
        e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(tiersPayant: true), Vendeur, "Caisse 1"));
        Assert.Equal("tiers_payant", e.Champ);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Age_depasse_ou_maximum_atteint_refuse()
    {
        var (cas, ventes) = Caisse(Avec(Ancienne(moisAvant: 13)));
        Assert.Contains("12 mois", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(), Vendeur, "Caisse 1"))).Message);
        (cas, ventes) = Caisse(Avec(Ancienne(delivrances: 2), new(12, 2)));
        Assert.Contains("maximum 2", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(), Vendeur, "Caisse 1"))).Message);
        Assert.Null(ventes.Recu);
        // Sans maximum (vide) : toujours acceptée
        (cas, ventes) = Caisse(Avec(Ancienne(delivrances: 40)));
        await cas.ExecuterAsync(Vente(), Vendeur, "Caisse 1");
        Assert.NotNull(ventes.Recu);
    }

    [Fact]
    public async Task Psychotrope_de_l_ancienne_ordonnance_refuse()
    {
        var (cas, ventes) = Caisse(Avec(Ancienne()));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(Vente(autres: new LigneCommande(7, 70, 1)), Vendeur, "Caisse 1"));
        Assert.Contains("psychotrope", e.Message);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Sans_le_droit_code_demande_a_l_encaissement_seulement()
    {
        var (cas, ventes) = Caisse(Avec(Ancienne()), "caisse.vendre");
        await cas.CalculerAsync(Vente(), Vendeur);   // l'aperçu ne demande pas le droit
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(Vente(), Vendeur, "Caisse 1"));
        Assert.Equal(Permissions.CaisseAncienneOrdonnance, e.Permission);
        Assert.True(CodeComptoir.AutorisableParCollegue(e.Permission));   // « Faire autoriser » : code d'un ayant droit
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Quantite_patient_ordonnance_nouvelle_et_reste_ouvert_refuses()
    {
        var (cas, _) = Caisse(Avec(Ancienne()));
        Assert.Contains("au plus 2", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(quantite: 3), Vendeur, "Caisse 1"))).Message);
        Assert.Equal("ordonnance", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(Vente(ordonnance: true), Vendeur, "Caisse 1"))).Champ);
        (cas, _) = Caisse(Avec(Ancienne(patient: 51)));
        Assert.Equal("patient", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(), Vendeur, "Caisse 1"))).Champ);
        (cas, _) = Caisse(Avec(Ancienne(medecin: null)));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(), Vendeur, "Caisse 1"));
        (cas, _) = Caisse(Avec(Ancienne(resteOuvert: true)));
        Assert.Contains("Délivrer le reste", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(), Vendeur, "Caisse 1"))).Message);
        // Ordonnance introuvable (ou vente d'origine annulée)
        (cas, _) = Caisse(new Faux());
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(), Vendeur, "Caisse 1"));
    }

    [Fact]
    public async Task Produit_absent_de_l_ancienne_ordonnance_reste_sans_ordonnance()
    {
        // Seul un produit sans liste de l'ordonnance au panier : rien à couvrir, refus clair
        var (cas, _) = Caisse(Avec(Ancienne()));
        Assert.Contains("au moins un produit de liste I ou II",
            (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(produit: 2, lot: 20, quantite: 1), Vendeur, "Caisse 1"))).Message);
        // Produit de liste II hors de l'ancienne ordonnance : le droit « vendre sans ordonnance » reste exigé pour lui
        var catalogue = new CatalogueEnMemoire()
            .AvecProduit(new Pharma.Domain.Catalogue.Produit { Id = 15, NomCommercial = "Augmentin", PrixPublic = 500, Classe = Pharma.Domain.Catalogue.ClasseReglementaire.ListeII })
            .AvecLot(new Pharma.Domain.Stock.Lot { Id = 150, ProduitId = 15, NumeroLot = "AU1", QuantiteDisponible = 10, DatePeremption = Jour.AddDays(300) });
        var (avecAutre, ventes) = Caisse(Avec(Ancienne()), catalogue);
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() =>
            avecAutre.ExecuterAsync(Vente(autres: new LigneCommande(15, 150, 1)), Vendeur, "Caisse 1"));
        Assert.Equal(Permissions.CaisseVendreSansOrdonnance, e.Permission);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Consultation_ordonnances_eligibles_du_patient_avec_compteur_et_raisons()
    {
        var f = new Faux { Parametres = new(12, 2) };
        f.Ordonnances.Add(Ancienne(delivrances: 2));
        f.Ordonnances.Add(Ancienne(id: 41, moisAvant: 14));   // trop ancienne : jamais proposée
        f.Ordonnances.Add(Ancienne(id: 42) with { Lignes = [new(7, "Alprazolam", 1, false)] });   // psychotrope seul : jamais proposée
        f.Ordonnances.Add(Ancienne(id: 43, medecin: null));   // ni médecin ni image
        var liste = await new ConsulterAnciennesOrdonnances(f, new CatalogueEnMemoire(), new HorlogeFixe(Jour)).PatientAsync(Patient);
        var o = Assert.Single(liste);
        Assert.Equal(Ordo, o.Ordonnance.Id);
        Assert.True(o.MaximumAtteint);
        Assert.Equal(2, o.DelivrancesMax);
        Assert.True(o.Produits.Single(p => p.ProduitId == 9).Delivrable);
        Assert.Contains("psychotrope", o.Produits.Single(p => p.ProduitId == 7).Raison);
        Assert.False(o.Produits.Single(p => p.ProduitId == 2).Delivrable);
    }

    [Fact]
    public async Task Reglages_droit_admin_bornes_et_journal_avant_apres()
    {
        var f = new Faux();
        await Assert.ThrowsAsync<DroitRefuseException>(() => new ReglerAnciennesOrdonnances(f, new DroitsFactices("caisse.vendre")).EnregistrerAsync(6, 3, Vendeur));
        var regler = new ReglerAnciennesOrdonnances(f, new DroitsFactices(Permissions.AdminParametres));
        await Assert.ThrowsAsync<RegleMetierException>(() => regler.EnregistrerAsync(30, null, Vendeur));
        Assert.Null(f.Enregistre);
        await regler.EnregistrerAsync(6, 3, Vendeur);
        Assert.Equal(new ParametresAncienneOrdonnance(6, 3), f.Enregistre!.Value.P);
        Assert.Equal(ReglerAnciennesOrdonnances.ActionJournal, f.Enregistre.Value.J.Action);
        Assert.True(f.Enregistre.Value.J.Details.ContainsKey("avant") && f.Enregistre.Value.J.Details.ContainsKey("apres"));
    }
}
