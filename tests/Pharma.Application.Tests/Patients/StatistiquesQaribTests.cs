using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Shared;

namespace Pharma.Application.Tests.Patients;

/// <summary>
/// Statistiques Qarib du poste (2026-12-06) : droits (rapports.ventes, noms d'employés au titulaire seul), bornes de période, calculs (chiffre d'affaires net des retours,
/// panier moyen, part du CA, taux d'annulation), classement de la fin d'une réservation, miroir sans montant (jamais de prix, 2026-12-13), purge par lots, transmission de l'employé à l'annulation.
/// </summary>
public class StatistiquesQaribTests
{
    private const long Titulaire = 1, Assistant = 2, Sans = 3;
    private static readonly DateOnly Du = new(2026, 11, 1), Au = new(2026, 11, 30);

    private sealed class Droits : IPermissionService
    {
        public Task<bool> APermissionAsync(long u, string permission, CancellationToken ct = default) => Task.FromResult(u != Sans);
        public Task<IReadOnlyList<string>> ListerAsync(long u, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<decimal> RemiseMaxAsync(long u, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<bool> EstTitulaireAsync(long u, CancellationToken ct = default) => Task.FromResult(u == Titulaire);
    }

    private sealed class Depot : IStatistiquesQaribDepot
    {
        public int[] Purges { get; set; } = [];
        public List<int> LotsDemandes { get; } = [];
        public bool? AvecNoms { get; private set; }
        public FiltreDetailQarib? Detail { get; private set; }

        public Task<LectureStatistiquesQarib> LireAsync(FiltreStatistiquesQarib f, bool avecNoms, CancellationToken ct = default)
        {
            AvecNoms = avecNoms;
            return Task.FromResult(new LectureStatistiquesQarib(new DateOnly(2026, 10, 15),
                [
                    new("recue", null, null, null, 40), new("conforme", null, "employe", 7, 30), new("non_conforme", "illisible", "employe", 7, 3),
                    new("non_conforme", "expiree", "employe", 8, 2), new("declinee", "surcharge", "employe", 8, 4), new("signalee", null, "employe", 7, 1),
                    new("reservee", null, null, null, 28), new("retiree", null, "employe", 7, 22),
                    new("annulee", null, "patient", null, 2), new("annulee", null, "employe", 7, 1), new("echue", null, "echeance", null, 2)
                ],
                new Dictionary<long, string> { [7] = "Employé A", [8] = "Employé B" },
                new FamilleBrute(22, 41000m, 2, 9, 1, 1000m, 0m), new FamilleBrute(610, 905000m, 9, 440, 20, 5000m, 450m), new FamilleBrute(900, 1_200_000m, 30, 500, 40, 10000m, 450m),
                [new PointBrut(new DateOnly(2026, 11, 2), "qarib", 5, 9000m), new PointBrut(new DateOnly(2026, 11, 9), "autres", 140, 210000m)]));
        }

        public Task<Page<LigneStatQarib>> DetailAsync(FiltreDetailQarib f, DemandePage page, CancellationToken ct = default)
        {
            Detail = f;
            return Task.FromResult(new Page<LigneStatQarib>([], 0, page.Page, page.Taille));
        }

        public Task<int> PurgerEvenementsAsync(int lot, CancellationToken ct = default)
        {
            LotsDemandes.Add(lot);
            return Task.FromResult(Purges[Math.Min(LotsDemandes.Count - 1, Purges.Length - 1)]);
        }
    }

    private static ObtenirStatistiquesQarib Service(Depot d) => new(d, new Droits());

    [Fact]
    public async Task Sans_le_droit_rapports_ventes_la_lecture_est_refusee()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => Service(new Depot()).ExecuterAsync(Du, Au, null, "semaine", Sans));
        await Assert.ThrowsAnyAsync<Exception>(() => new ListerDetailStatistiquesQarib(new Depot(), new Droits()).ExecuterAsync("recues", Du, Au, null, null, null, null, 1, 20, Sans));
    }

    [Fact]
    public async Task Les_noms_d_employes_ne_sont_donnes_qu_au_titulaire()
    {
        var d = new Depot();
        var t = await Service(d).ExecuterAsync(Du, Au, null, null, Titulaire);
        Assert.True(d.AvecNoms);
        Assert.False(t.RejetsNominatifsMasques);
        Assert.Equal(["Employé A", "Employé B"], t.RejetsParEmploye.Select(e => e.Nom).Order());
        Assert.Equal(("Employé A", 1), (t.AnnulationsParEmploye.Single().Nom, t.AnnulationsParEmploye.Single().Nombre));

        var a = await Service(d).ExecuterAsync(Du, Au, null, null, Assistant);
        Assert.False(d.AvecNoms);
        Assert.True(a.RejetsNominatifsMasques);
        Assert.Empty(a.RejetsParEmploye);
        Assert.Empty(a.AnnulationsParEmploye);
        Assert.Equal(a.RejetsParMotif.Count, t.RejetsParMotif.Count);   // les motifs restent visibles
    }

    [Fact]
    public async Task Entonnoir_rejets_annulations_sans_aucun_montant_annonce()
    {
        var r = await Service(new Depot()).ExecuterAsync(Du, Au, null, "semaine", Titulaire);
        Assert.Equal(new EntonnoirQarib(40, 30, 5, 1, 4, 28, 22, 3, 2), r.Entonnoir);
        Assert.Equal(new ReservationsNonHonorees(3, 2), r.ReservationsNonHonorees);
        Assert.Equal("non_conforme:illisible", r.RejetsParMotif.First(c => c.Nombre == 3).Code);
        Assert.Contains(r.RejetsParMotif, c => c.Code == "declinee:surcharge" && c.Libelle == "Surcharge");
        Assert.Equal([("echeance", 2), ("patient", 2), ("employe", 1)], r.AnnulationsParAuteur.Select(c => (c.Code, c.Nombre)));
        Assert.Equal(new DateOnly(2026, 10, 15), r.DonneesDepuis);
        Assert.False(r.AttributionPartielle);
        Assert.True((await Service(new Depot()).ExecuterAsync(Du, Au, 7, "semaine", Titulaire)).AttributionPartielle);
    }

    [Fact]
    public async Task Chiffre_d_affaires_net_des_retours_panier_moyen_part_du_ca_et_taux_d_annulation()
    {
        var r = await Service(new Depot()).ExecuterAsync(Du, Au, null, "semaine", Titulaire);
        // CA = ventes validées - montants rendus (définition de l'écran Rapports) ; part = CA famille / CA de la pharmacie (1 190 000)
        Assert.Equal(40000m, r.Qarib.ChiffreAffaires);
        Assert.Equal(1863.64m, r.Qarib.PanierMoyen);
        Assert.Equal(3.4m, r.Qarib.PartCaPct);
        Assert.Equal(8.3m, r.Qarib.TauxAnnulationPct);   // 2 / (22 + 2)
        Assert.Equal(40.9m, r.Qarib.PartTiersPayantPct);
        Assert.Equal((1, 1000m, 0m), (r.Qarib.Retours, r.Qarib.MontantRendu, r.Qarib.PerteDetruite));
        Assert.Equal(900000m, r.AutresOrdonnances.ChiffreAffaires);
        Assert.Equal(450m, r.AutresOrdonnances.PerteDetruite);
        // Évolution : semaines (lundis) de la période, seaux vides à zéro
        Assert.Equal(new DateOnly(2026, 10, 26), r.Evolution[0].Debut);
        Assert.Equal(5, r.Evolution.Single(p => p.Debut == new DateOnly(2026, 11, 2)).Qarib);
        Assert.Equal(140, r.Evolution.Single(p => p.Debut == new DateOnly(2026, 11, 9)).AutresOrdonnances);
        Assert.Equal(0, r.Evolution.Single(p => p.Debut == new DateOnly(2026, 11, 16)).Qarib);
        var mois = await Service(new Depot()).ExecuterAsync(Du, Au, null, "mois", Titulaire);
        Assert.Equal(new DateOnly(2026, 11, 1), Assert.Single(mois.Evolution).Debut);
    }

    [Fact]
    public async Task Division_par_zero_et_parametres_invalides()
    {
        Assert.Equal((0m, 0m), (RegleStatistiquesQarib.Pct(5, 0), RegleStatistiquesQarib.Moyenne(5, 0)));
        await Assert.ThrowsAsync<RegleMetierException>(() => Service(new Depot()).ExecuterAsync(Au, Du, null, null, Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => Service(new Depot()).ExecuterAsync(Du, Du.AddDays(366), null, null, Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => Service(new Depot()).ExecuterAsync(Du, Au, null, "annee", Titulaire));
        await Service(new Depot()).ExecuterAsync(Du, Du.AddDays(365), null, null, Titulaire);   // 366 jours : accepté
    }

    [Fact]
    public async Task Detail_controle_l_indicateur_la_famille_et_les_filtres_et_transmet_la_visibilite_des_noms()
    {
        var d = new Depot();
        var s = new ListerDetailStatistiquesQarib(d, new Droits());
        await Assert.ThrowsAsync<RegleMetierException>(() => s.ExecuterAsync("inconnu", Du, Au, null, null, null, null, 1, 20, Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => s.ExecuterAsync("retours", Du, Au, null, null, null, "zzz", 1, 20, Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => s.ExecuterAsync("recues", Du, Au, null, "x'; DROP", null, null, 1, 20, Titulaire));
        await s.ExecuterAsync("retours", Du, Au, null, "illisible", null, "Qarib", 1, 20, Assistant);
        Assert.Equal(("retours", "illisible", "qarib", false), (d.Detail!.Indicateur, d.Detail.Motif, d.Detail.Famille, d.Detail.NomsVisibles));
    }

    [Fact]
    public async Task Le_filtre_par_employe_est_reserve_au_titulaire_pour_la_synthese_et_le_detail()
    {
        var d = new Depot();
        await Assert.ThrowsAsync<DroitRefuseException>(() => Service(d).ExecuterAsync(Du, Au, 7, null, Assistant));
        await Assert.ThrowsAsync<DroitRefuseException>(() => new ListerDetailStatistiquesQarib(d, new Droits()).ExecuterAsync("retours", Du, Au, 7, null, null, null, 1, 20, Assistant));
        Assert.Null(d.AvecNoms);   // refusé avant toute lecture
        Assert.Null(d.Detail);
        // Le titulaire filtre ; sans filtre, l'assistant garde l'accès
        Assert.True((await Service(d).ExecuterAsync(Du, Au, 7, null, Titulaire)).AttributionPartielle);
        await new ListerDetailStatistiquesQarib(d, new Droits()).ExecuterAsync("retours", Du, Au, 7, null, null, null, 1, 20, Titulaire);
        Assert.Equal(7, d.Detail!.UtilisateurId);
        await Service(d).ExecuterAsync(Du, Au, null, null, Assistant);
    }

    [Fact]
    public async Task Purge_par_lots_jusqu_au_dernier_lot_incomplet_avec_un_plafond()
    {
        var d = new Depot { Purges = [5000, 5000, 12] };
        Assert.Equal(10012, await new PurgerStatistiquesQarib(d).ExecuterAsync());
        Assert.Equal([5000, 5000, 5000], d.LotsDemandes);
        var vide = new Depot { Purges = [0] };
        Assert.Equal(0, await new PurgerStatistiquesQarib(vide).ExecuterAsync());
        Assert.Single(vide.LotsDemandes);
        var sans_fin = new Depot { Purges = [5000] };
        await new PurgerStatistiquesQarib(sans_fin).ExecuterAsync();
        Assert.Equal(PurgerStatistiquesQarib.PassesMax, sans_fin.LotsDemandes.Count);
    }

    [Fact]
    public void Fin_de_reservation_cause_du_central_ou_heuristique_de_l_echeance()
    {
        var maintenant = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
        ReservationTerminee T(string auteur, long? employe = null) => new("r", "d", "annulee", auteur, employe, maintenant.AddMinutes(-3));
        Assert.Equal(("echue", "echeance"), Cle(RegleStockReserveQarib.ClasserFin(maintenant.AddMinutes(-1), maintenant, null)));
        Assert.Equal(("annulee", "inconnu"), Cle(RegleStockReserveQarib.ClasserFin(maintenant.AddHours(2), maintenant, null)));
        Assert.Equal(("annulee", "patient"), Cle(RegleStockReserveQarib.ClasserFin(maintenant.AddHours(2), maintenant, T("patient"))));
        Assert.Equal(("annulee", "signalement"), Cle(RegleStockReserveQarib.ClasserFin(maintenant.AddHours(2), maintenant, T("signalement", 4))));
        Assert.Equal(("annulee", "compte_supprime"), Cle(RegleStockReserveQarib.ClasserFin(maintenant.AddHours(2), maintenant, T("compte_supprime"))));
        Assert.Equal(("echue", "echeance"), Cle(RegleStockReserveQarib.ClasserFin(maintenant.AddHours(2), maintenant, T("echeance"))));
        var employe = RegleStockReserveQarib.ClasserFin(maintenant.AddHours(2), maintenant, T("employe", 9));
        Assert.Equal(("annulee", "employe", 9L), (employe.Evenement, employe.Auteur, employe.UtilisateurId));
        Assert.Equal("inconnu", RegleStockReserveQarib.ClasserFin(maintenant.AddHours(2), maintenant, T("employe")).Auteur);   // employé non identifié
        Assert.Equal("inconnu", RegleStockReserveQarib.ClasserFin(maintenant.AddHours(2), maintenant, T("autre_chose")).Auteur);
        static (string, string) Cle(FinReservationQarib f) => (f.Evenement, f.Auteur);
    }

    [Fact]
    public void Le_miroir_garde_les_quantites_reservees_sans_aucun_montant()
    {
        var lues = new List<ReservationCentrale>
        {
            new("0b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b11", "7f1d2c3b-4a59-4e6f-8a90-123456069171", "principale", "Karim", "AB12", DateTime.UtcNow.AddHours(5),
                [new(1, 1, 2), new(2, 2, 1), new(3, 3, 0)])
        };
        var m = Assert.Single(RegleStockReserveQarib.Miroir(lues));
        Assert.Null(typeof(ReservationAMiroiter).GetProperty("MontantAnnonce"));
        Assert.Equal(3, m.Lignes.Sum(l => l.Quantite));
    }

    // ---- Annulation par l'employé : l'employé n'est transmis au journal que si le central a confirmé ----
    private sealed class StockEspion : IStockReserveQarib
    {
        public List<(string Reservation, long? Employe)> Annulations { get; } = [];
        public Task<IReadOnlyDictionary<long, int>> StockLibreAsync(IReadOnlyCollection<long> produits, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<long, int>> MettreDeCoteAsync(string dossierId, IReadOnlyList<LigneAMettreDeCote> lignes, DateTime expireLeUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task LibererNonTransmiseAsync(string dossierId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RaccourcirProvisoireAsync(string dossierId, DateTime expireLeUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task LibererNonTransmiseSaufRecenteAsync(string dossierId, TimeSpan recente, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> MiseDeCoteExisteAsync(string dossierId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyCollection<long>> ProduitsReliesActifsAsync(string dossierId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task MiroiterAsync(IReadOnlyList<ReservationAMiroiter> reservations, bool listeComplete, CancellationToken ct = default, Func<CancellationToken, Task<IReadOnlyDictionary<string, ReservationTerminee>?>>? terminees = null, DateTime? maintenantUtc = null, DateTime? lectureDebutUtc = null) => throw new NotSupportedException();
        public Task AnnulerAsync(string reservationId, CancellationToken ct = default, long? utilisateurId = null) { Annulations.Add((reservationId, utilisateurId)); return Task.CompletedTask; }
    }

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc => new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private sealed class Certificat : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => new("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'));
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    private sealed class Central(string statut) : IClientQaribReservations
    {
        public Task<IReadOnlyList<ReservationCentrale>> ReservationsAsync(string adresse, string? dossierId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ReservationCentrale>>([]);
        public Task<ResultatAnnulationCentral> AnnulerReservationAsync(string adresse, string reservationId, long employeId, CancellationToken ct = default) => Task.FromResult(new ResultatAnnulationCentral(statut, "annule", "aucune"));
    }

    private sealed class JournalMuet : IJournal
    {
        public Task EcrireAsync(long u, string action, string? table, long? id, IReadOnlyDictionary<string, object?> details, string? droit, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Theory]
    [InlineData("ok", true)]
    [InlineData("annulee", false)]
    [InlineData("expiree", false)]
    [InlineData("inconnu", false)]
    public async Task L_employe_n_est_transmis_que_si_le_central_confirme_l_annulation(string statut, bool transmis)
    {
        var s = System.Reflection.DispatchProxy.Create<IEnvoiSyncDepot, ReseauxDuPosteTests.DepotParametres>();
        ((ReseauxDuPosteTests.DepotParametres)(object)s).Parametres = new ParametresEnvoiSync(true, Guid.NewGuid(), 1, ContratSync.VersionV1, 0, 0,
            "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
        var stock = new StockEspion();
        const string reservation = "0b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b11";
        await new AnnulerReservationQarib(s, new Certificat(), new Central(statut), new Droits(), new Horloge(), new JournalMuet(), stock).ExecuterAsync(reservation, Assistant);
        Assert.Equal((reservation, transmis ? Assistant : (long?)null), Assert.Single(stock.Annulations));
    }
}
