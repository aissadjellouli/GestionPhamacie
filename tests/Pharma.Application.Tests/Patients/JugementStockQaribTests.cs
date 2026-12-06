using System.Reflection;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Patients.Qarib;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Shared;

namespace Pharma.Application.Tests.Patients;

/// <summary>
/// Jugement conforme avec stock mis de côté (revue du 2026-12-06) : au nouvel essai, la réservation que le central a déjà acceptée est reliée sans renvoi ;
/// sinon la mise de côté provisoire d'un essai précédent est supprimée et le produit repart « en stock » ; lecture du central en échec : rien n'est libéré ;
/// après un échec incertain, date limite courte ; plafond des 200 réservations à la lecture ; classement des échecs « certainement non reçu ».
/// </summary>
public class JugementStockQaribTests
{
    private const long Pharmacien = 7;
    private const string Dossier = "D-001";
    private const string ReservationId = "0b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b11";
    private static readonly DateTime Maintenant = new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc => Maintenant;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(Maintenant);
    }

    private sealed class Droits : IPermissionService
    {
        public Task<bool> APermissionAsync(long u, string permission, CancellationToken ct = default) => Task.FromResult(true);
        public Task<IReadOnlyList<string>> ListerAsync(long u, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<decimal> RemiseMaxAsync(long u, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<bool> EstTitulaireAsync(long u, CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class Certificat : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => new("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'));
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public System.Security.Cryptography.X509Certificates.X509Certificate2? CertificatClient() => null;
        public System.Security.Cryptography.X509Certificates.X509Certificate2? Autorite() => null;
    }

    private sealed class Classes : IClasseProduitsQarib
    {
        public Task<IReadOnlyList<ClasseProduitQarib>> LireAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ClasseProduitQarib>>(ids.Select(i => new ClasseProduitQarib(i, $"PRODUIT {i}", "libre", false)).ToList());
    }

    /// <summary>
    /// Stock local simulé : 5 boîtes du produit 1 ; la mise de côté provisoire de CE dossier compte comme libre pour lui (comme en base) ; une provisoire annulée par la relève
    /// n'est jamais rouverte ; une provisoire récente (moins de 15 minutes) n'est pas supprimée par le nouvel essai.
    /// </summary>
    private sealed class Stock : IStockReserveQarib
    {
        public int Boites { get; set; } = 5;
        public int Provisoire { get; set; }
        public bool Annulee { get; set; }
        public bool Recente { get; set; }
        public HashSet<long> Relies { get; } = [];
        public List<string> Appels { get; } = [];
        public DateTime? DateLimiteProvisoire { get; private set; }
        public List<ReservationAMiroiter> Miroirs { get; } = [];

        public Task<IReadOnlyDictionary<long, int>> StockLibreAsync(IReadOnlyCollection<long> produits, CancellationToken ct = default)
        {
            Appels.Add("libre");
            return Task.FromResult<IReadOnlyDictionary<long, int>>(produits.ToDictionary(p => p, _ => Boites - Provisoire));
        }

        public Task<IReadOnlyDictionary<long, int>> MettreDeCoteAsync(string dossierId, IReadOnlyList<LigneAMettreDeCote> lignes, DateTime expireLeUtc, CancellationToken ct = default)
        {
            Appels.Add("mettre");
            var retenues = Annulee ? [] : lignes.Where(l => Boites >= l.Quantite).ToDictionary(l => l.ProduitId, l => l.Quantite);
            if (!Annulee) Provisoire = retenues.Values.Sum();   // la ligne active du dossier est REMPLACÉE, jamais doublée
            DateLimiteProvisoire = expireLeUtc;
            return Task.FromResult<IReadOnlyDictionary<long, int>>(retenues);
        }

        public Task LibererNonTransmiseAsync(string dossierId, CancellationToken ct = default)
        {
            Appels.Add("liberer");
            Provisoire = 0;
            Annulee = false;
            return Task.CompletedTask;
        }

        public Task LibererNonTransmiseSaufRecenteAsync(string dossierId, TimeSpan recente, CancellationToken ct = default)
        {
            Appels.Add("liberer_sauf_recente");
            Annulee = false;
            if (!Recente) Provisoire = 0;
            return Task.CompletedTask;
        }

        public Task<bool> MiseDeCoteExisteAsync(string dossierId, CancellationToken ct = default)
        {
            Appels.Add("existe");
            return Task.FromResult(Provisoire > 0 || Annulee || Relies.Count > 0);
        }

        public Task<IReadOnlyCollection<long>> ProduitsReliesActifsAsync(string dossierId, CancellationToken ct = default)
        {
            Appels.Add("relies");
            return Task.FromResult<IReadOnlyCollection<long>>(Relies.ToList());
        }

        public Task RaccourcirProvisoireAsync(string dossierId, DateTime expireLeUtc, CancellationToken ct = default)
        {
            Appels.Add("raccourcir");
            DateLimiteProvisoire = expireLeUtc;
            return Task.CompletedTask;
        }

        public Task MiroiterAsync(IReadOnlyList<ReservationAMiroiter> reservations, bool listeComplete, CancellationToken ct = default,
            Func<CancellationToken, Task<IReadOnlyDictionary<string, ReservationTerminee>?>>? terminees = null, DateTime? maintenantUtc = null, DateTime? lectureDebutUtc = null)
        {
            Appels.Add(listeComplete ? "miroir_complet" : "miroir");
            Miroirs.AddRange(reservations);
            if (!Annulee)   // une mise de côté annulée n'est jamais rouverte : la liaison n'aboutit pas
                foreach (var l in reservations.SelectMany(r => r.Lignes)) Relies.Add(l.ProduitId);
            return Task.CompletedTask;
        }

        public Task AnnulerAsync(string reservationId, CancellationToken ct = default, long? utilisateurId = null) => throw new NotSupportedException();
    }

    private sealed class Reservations : IClientQaribReservations
    {
        public List<ReservationCentrale> Actives { get; } = [];
        public Exception? Panne { get; set; }
        public int Lectures { get; private set; }
        public Task<IReadOnlyList<ReservationCentrale>> ReservationsAsync(string adresse, string? dossierId, CancellationToken ct = default)
        {
            Lectures++;
            if (Panne is not null) throw Panne;
            return Task.FromResult<IReadOnlyList<ReservationCentrale>>(Actives.Where(r => dossierId is null || r.DossierId == dossierId).ToList());
        }
        public Task<ResultatAnnulationCentral> AnnulerReservationAsync(string adresse, string reservationId, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Monde
    {
        public Stock Stock { get; } = new();
        public Reservations Reservations { get; } = new();
        public Exception? PanneJugement { get; set; }
        public List<JugementCentral> Jugements { get; } = [];
        public List<string> Conformes { get; } = [];
        public List<string> Signaux { get; } = [];
        public List<string> Alertes { get; } = [];

        public JugerDemandeQarib Cas()
        {
            var depot = RefusReceptionQaribTests.Proxy.Creer<IQaribDepot>((m, a) => m.Name switch
            {
                nameof(IQaribDepot.LireAsync) => Task.FromResult<DemandeQarib?>(new DemandeQarib(Dossier, 1, "Patient 4F2A", "Fatima", RegleQarib.EtatPrise, Maintenant, null, Maintenant.AddDays(2), null, null, null, null)),
                nameof(IQaribDepot.PriseParAsync) => Task.FromResult(true),
                nameof(IQaribDepot.MarquerConformeAsync) => Conforme((string)a![0]!),
                _ => throw new NotSupportedException(m.Name)
            });
            var sync = DispatchProxy.Create<IEnvoiSyncDepot, ReseauxDuPosteTests.DepotParametres>();
            ((ReseauxDuPosteTests.DepotParametres)(object)sync).Parametres = new ParametresEnvoiSync(true, Guid.NewGuid(), 1, ContratSync.VersionV1, 0, 0,
                "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
            var central = RefusReceptionQaribTests.Proxy.Creer<IClientQaribCentral>((m, a) =>
            {
                if (m.Name != nameof(IClientQaribCentral.EnvoyerJugementAsync)) throw new NotSupportedException(m.Name);
                if (PanneJugement is not null) throw PanneJugement;
                Jugements.Add((JugementCentral)a![1]!);
                return Task.CompletedTask;
            });
            var signaux = RefusReceptionQaribTests.Proxy.Creer<ISignauxCaisse>((m, a) => { Signaux.Add((string)a![0]!); return null; });
            var alertes = RefusReceptionQaribTests.Proxy.Creer<IAlertesTitulaire>((m, a) =>
            {
                if (m.Name != nameof(IAlertesTitulaire.SurveillanceAsync)) throw new NotSupportedException(m.Name);
                Alertes.Add((string)a![0]!);
                return Task.CompletedTask;
            });
            return new JugerDemandeQarib(depot, new Classes(), sync, new Certificat(), central, new Droits(), new Horloge(), signaux, Stock, Reservations, alertes: alertes);
        }

        private Task<bool> Conforme(string dossier) { Conformes.Add(dossier); return Task.FromResult(true); }

        public Task<ResultatJugementQarib> JugerAsync() =>
            Cas().ExecuterAsync(Dossier, true, null, [new LigneProposee(1, 2, true, 100m)], false, Pharmacien);

        public static ReservationCentrale ReservationDuCentral() =>
            new(ReservationId, Dossier, "principale", "Fatima", "AB12", Maintenant.AddHours(20), [new LigneRetraitCentrale(1, 1, 2, 100m)]);
    }

    [Fact]
    public async Task Reservation_deja_acceptee_par_le_central_reliee_sans_renvoyer_le_jugement()
    {
        var m = new Monde();
        m.Reservations.Actives.Add(Monde.ReservationDuCentral());
        m.Stock.Provisoire = 2;   // mise de côté provisoire gardée d'un essai incertain

        var r = await m.JugerAsync();

        Assert.Equal((ResultatJugementQarib.Ok, true), (r.Statut, r.CentralPrevenu));
        Assert.Empty(m.Jugements);   // jamais renvoyé : le patient n'est pas prévenu deux fois
        Assert.Equal(Dossier, Assert.Single(m.Conformes));
        var miroir = Assert.Single(m.Stock.Miroirs);
        Assert.Equal((ReservationId, Dossier), (miroir.ReservationId, miroir.DossierId));
        Assert.Equal(new[] { "existe", "miroir", "relies" }, m.Stock.Appels);   // rien n'est libéré, rien n'est remis de côté : la ligne est reliée et active
        Assert.Contains("qarib_file", m.Signaux);
    }

    [Fact]
    public async Task Sans_reservation_au_central_la_mise_de_cote_provisoire_est_supprimee_et_le_produit_repart_en_stock()
    {
        var m = new Monde { Stock = { Boites = 2, Provisoire = 2 } };   // sans suppression : 0 libre, la boîte partirait « pas en stock »

        var r = await m.JugerAsync();

        Assert.Equal(ResultatJugementQarib.Ok, r.Statut);
        Assert.Equal(new[] { "existe", "liberer_sauf_recente", "mettre", "miroir" }, m.Stock.Appels);   // supprimée AVANT la mise de côté ; "miroir" : liaison habituelle après succès
        var lignes = Assert.Single(m.Jugements).Lignes!;
        Assert.True(Assert.Single(lignes).EnStock);
        Assert.Equal(2, m.Stock.Provisoire);
    }

    [Fact]
    public async Task Lecture_du_central_en_echec_rien_n_est_libere_ni_envoye()
    {
        var m = new Monde { Stock = { Provisoire = 2 } };
        m.Reservations.Panne = new HttpRequestException("central injoignable");

        var r = await m.JugerAsync();

        Assert.Equal(ResultatJugementQarib.CentralIndisponible, r.Statut);
        Assert.False(r.CentralPrevenu);
        Assert.Equal(new[] { "existe" }, m.Stock.Appels);   // seule la trace locale est lue
        Assert.Equal(2, m.Stock.Provisoire);
        Assert.Empty(m.Jugements);
        Assert.Empty(m.Conformes);
    }

    [Fact]
    public async Task Echec_incertain_la_mise_de_cote_est_gardee_avec_une_date_limite_courte()
    {
        var m = new Monde { PanneJugement = new TaskCanceledException() };

        var r = await m.JugerAsync();

        Assert.Equal(ResultatJugementQarib.CentralIndisponible, r.Statut);
        Assert.Equal(new[] { "existe", "mettre", "raccourcir" }, m.Stock.Appels);
        Assert.Equal(2, m.Stock.Provisoire);   // gardée : le central a peut-être accepté
        Assert.Equal(Maintenant + RegleStockReserveQarib.DelaiProvisoireIncertain, m.Stock.DateLimiteProvisoire);
        Assert.True(RegleStockReserveQarib.DelaiProvisoireIncertain < TimeSpan.FromHours(1));
        Assert.Empty(m.Conformes);
    }

    [Fact]
    public async Task Echec_certain_la_mise_de_cote_est_rendue_a_la_vente()
    {
        var m = new Monde { PanneJugement = new ServeurCentralException("refus", 409) };

        var r = await m.JugerAsync();

        Assert.Equal(ResultatJugementQarib.CentralIndisponible, r.Statut);
        Assert.Equal(new[] { "existe", "mettre", "liberer" }, m.Stock.Appels);
        Assert.Equal(0, m.Stock.Provisoire);
    }

    [Fact]
    public async Task Essai_incertain_puis_nouvel_essai_accepte_par_le_central_pas_de_double_envoi()
    {
        var m = new Monde { PanneJugement = new TaskCanceledException() };
        await m.JugerAsync();   // le central a en fait enregistré le jugement et sa réservation
        m.PanneJugement = null;
        m.Reservations.Actives.Add(Monde.ReservationDuCentral());

        var r = await m.JugerAsync();

        Assert.Equal(ResultatJugementQarib.Ok, r.Statut);
        Assert.Empty(m.Jugements);
        Assert.Equal(2, m.Stock.Provisoire);   // la mise de côté de l'essai précédent est reliée, jamais libérée
        Assert.Equal(Dossier, Assert.Single(m.Conformes));
    }

    // ---- Revue du 2026-12-06 (corrections 3 et 4) ----

    [Fact]
    public async Task Nouvel_essai_avec_provisoire_annulee_par_la_releve_le_central_a_deja_accepte_la_mise_de_cote_est_reprise_sans_renvoi()
    {
        var m = new Monde { Stock = { Annulee = true } };   // la relève a annulé la provisoire du premier essai (jamais rouverte)
        m.Reservations.Actives.Add(Monde.ReservationDuCentral());

        var r = await m.JugerAsync();

        Assert.Equal(ResultatJugementQarib.Ok, r.Statut);
        Assert.Empty(m.Jugements);   // pas de double envoi
        Assert.Equal(Dossier, Assert.Single(m.Conformes));
        // la liaison n'a pas abouti (ligne annulée) : supprimée, remise de côté AVEC contrôle du libre, puis reliée
        Assert.Equal(new[] { "existe", "miroir", "relies", "liberer_sauf_recente", "mettre", "miroir" }, m.Stock.Appels);
        Assert.Contains(1L, m.Stock.Relies);
        Assert.Equal(2, m.Stock.Provisoire);
        Assert.Empty(m.Alertes);
    }

    [Fact]
    public async Task Nouvel_essai_provisoire_annulee_et_stock_epuise_le_titulaire_est_alerte_sans_donnee_de_patient()
    {
        var m = new Monde { Stock = { Annulee = true, Boites = 1 } };   // la dernière boîte a été vendue entre-temps
        m.Reservations.Actives.Add(Monde.ReservationDuCentral());

        var r = await m.JugerAsync();

        Assert.Equal(ResultatJugementQarib.Ok, r.Statut);   // le central a accepté : le jugement reste un succès
        Assert.Empty(m.Jugements);
        var alerte = Assert.Single(m.Alertes);
        Assert.DoesNotContain(Dossier, alerte);
        Assert.DoesNotContain("Fatima", alerte);
        Assert.Equal(0, m.Stock.Provisoire);   // rien n'a été mis de côté faute de stock
    }

    [Fact]
    public async Task Nouvel_essai_pendant_que_le_central_traite_le_premier_envoi_la_mise_de_cote_recente_est_mise_a_jour_pas_supprimee()
    {
        var m = new Monde { Stock = { Boites = 2, Provisoire = 2, Recente = true } };   // aucune réservation au central pour l'instant : l'envoi précédent est peut-être en cours

        var r = await m.JugerAsync();

        Assert.Equal(ResultatJugementQarib.Ok, r.Statut);
        Assert.Equal(new[] { "existe", "liberer_sauf_recente", "mettre", "miroir" }, m.Stock.Appels);
        Assert.DoesNotContain("liberer", m.Stock.Appels);   // jamais la suppression complète
        Assert.Equal(2, m.Stock.Provisoire);                // mise à jour (remplacée), jamais doublée
        Assert.True(Assert.Single(Assert.Single(m.Jugements).Lignes!).EnStock);   // la boîte compte pour son propre dossier : toujours « en stock »
    }

    [Fact]
    public async Task Sans_trace_d_un_essai_precedent_le_central_n_est_pas_interroge()
    {
        var m = new Monde();

        await m.JugerAsync();

        Assert.Equal(1, m.Reservations.Lectures);   // une seule lecture : la liaison qui suit le succès, jamais avant l'envoi
        Assert.DoesNotContain("liberer_sauf_recente", m.Stock.Appels);
    }

    [Fact]
    public void Alerte_stock_insuffisant_sans_donnee_de_patient()
    {
        var texte = RegleStockReserveQarib.AlerteStockInsuffisant(2);
        Assert.Contains("2 produit(s)", texte);
        Assert.DoesNotContain("Dossier", texte, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Classement_des_echecs_certainement_non_recus()
    {
        Assert.True(JugerDemandeQarib.JugementCertainementNonRecu(new HttpRequestException(HttpRequestError.SecureConnectionError)));
        Assert.True(JugerDemandeQarib.JugementCertainementNonRecu(new HttpRequestException(HttpRequestError.NameResolutionError)));
        Assert.True(JugerDemandeQarib.JugementCertainementNonRecu(new HttpRequestException(HttpRequestError.ConnectionError, "refusée", new System.Net.Sockets.SocketException())));
        // Coupure en cours d'écriture, délai de connexion rendu comme un délai de requête : incertains
        Assert.False(JugerDemandeQarib.JugementCertainementNonRecu(new HttpRequestException(HttpRequestError.ConnectionError, "coupée", new IOException())));
        Assert.False(JugerDemandeQarib.JugementCertainementNonRecu(new TaskCanceledException("délai", new TimeoutException())));
    }

    // ---- Lecture des réservations : liste complète seulement sans filtre de dossier ET sous le plafond de 200 ----
    private sealed class Central200(int nombre) : IClientQaribReservations
    {
        public Task<IReadOnlyList<ReservationCentrale>> ReservationsAsync(string adresse, string? dossierId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ReservationCentrale>>(Enumerable.Range(0, nombre).Select(i =>
                new ReservationCentrale(Guid.NewGuid().ToString(), $"D-{i}", "principale", null, null, Maintenant.AddHours(5), [new LigneRetraitCentrale(1, 1, 1, 10m)])).ToList());
        public Task<ResultatAnnulationCentral> AnnulerReservationAsync(string adresse, string reservationId, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(199, null, true)]
    [InlineData(200, null, false)]
    [InlineData(250, null, false)]
    [InlineData(5, "D-1", false)]
    public async Task La_liste_complete_n_est_declaree_que_sans_dossier_et_sous_le_plafond(int nombre, string? dossier, bool attendue)
    {
        var stock = new Stock();
        var sync = DispatchProxy.Create<IEnvoiSyncDepot, ReseauxDuPosteTests.DepotParametres>();
        ((ReseauxDuPosteTests.DepotParametres)(object)sync).Parametres = new ParametresEnvoiSync(true, Guid.NewGuid(), 1, ContratSync.VersionV1, 0, 0,
            "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
        var lister = new ListerReservationsQarib(new Classes(), sync, new Certificat(), new Central200(nombre), new Droits(), new Horloge(), stock);

        await lister.ExecuterAsync(dossier, null, Pharmacien);

        Assert.Equal(attendue ? "miroir_complet" : "miroir", Assert.Single(stock.Appels));
    }
}
