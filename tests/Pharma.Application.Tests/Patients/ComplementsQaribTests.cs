using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Application.Tests.Patients;

/// <summary>
/// Tracodex Qarib : proposition d'officine pour compléter une ordonnance, compléments à confirmer, activation d'un compte au comptoir. Central, base et
/// journal simulés en mémoire ; droits « patients.juger », « patients.completer » et « patients.activer » ; rien de personnel dans les journaux.
/// </summary>
public class ComplementsQaribTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000212");
    private const long Pharmacien = 7, Vendeur = 9, Autre = 8;
    private const string Dossier = "6f1c2e3a-0000-4000-8000-000000000001";
    private const string Jeton = "AbCdEfGhIjKlMnOpQrStUv";   // 22 caractères
    private static readonly string OfficineA = "aaaaaaaa-0000-4000-8000-00000000000a", OfficineB = "bbbbbbbb-0000-4000-8000-00000000000b", OfficineC = "cccccccc-0000-4000-8000-00000000000c";

    // ---------------------------------------------------------------- Faux

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = Maintenant;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private sealed class Droits : IPermissionService
    {
        public HashSet<(long, string)> Refus { get; } = [];
        public Task<bool> APermissionAsync(long u, string permission, CancellationToken ct = default) => Task.FromResult(u != Vendeur && !Refus.Contains((u, permission)));
        public Task<IReadOnlyList<string>> ListerAsync(long u, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<decimal> RemiseMaxAsync(long u, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<bool> EstTitulaireAsync(long u, CancellationToken ct = default) => Task.FromResult(u == Pharmacien);
    }

    private sealed class Signaux : ISignauxCaisse
    {
        public List<string> Envoyes { get; } = [];
        public void Signaler(string sorte) => Envoyes.Add(sorte);
    }

    private sealed class Journal : IJournal
    {
        public List<(long Utilisateur, string Action, IReadOnlyDictionary<string, object?> Details, string? Droit)> Entrees { get; } = [];
        public Task EcrireAsync(long u, string action, string? table, long? id, IReadOnlyDictionary<string, object?> details, string? droit, CancellationToken ct = default)
        {
            Entrees.Add((u, action, details, droit));
            return Task.CompletedTask;
        }
    }

    private sealed class Certificat : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => new("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'));
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    /// <summary>Base de l'officine : seule la lecture d'une demande sert ici.</summary>
    public class DepotDemandes : DispatchProxy
    {
        public Dictionary<string, DemandeQarib> Demandes { get; } = [];
        protected override object? Invoke(MethodInfo? m, object?[]? args) => m?.Name == nameof(IQaribDepot.LireAsync)
            ? Task.FromResult(Demandes.GetValueOrDefault((string)args![0]!))
            : throw new NotSupportedException(m?.Name);
    }

    private sealed class Classes : IClasseProduitsQarib
    {
        public Dictionary<long, ClasseProduitQarib> Produits { get; } = new()
        {
            [1] = new(1, "DOLIPRANE 1000", "libre", false),
            [2] = new(2, "AMOXICILLINE 500", "liste_i", false),
            [3] = new(3, "XANAX 0.5", "psychotrope", false),
            [4] = new(4, "CREME CHERE", "libre", true)
        };
        public Task<IReadOnlyList<ClasseProduitQarib>> LireAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ClasseProduitQarib>>(ids.Where(Produits.ContainsKey).Select(i => Produits[i]).ToList());
    }

    private sealed class ProduitsCle : IProduitsParCleQarib
    {
        public List<ProduitParCleQarib> Connus { get; } = [new("N:DZ123", 1, 250.50m), new("C:6130001", 2, null)];
        public List<IReadOnlyCollection<string>> Demandes { get; } = [];
        public Task<IReadOnlyList<ProduitParCleQarib>> LireAsync(IReadOnlyCollection<string> cles, CancellationToken ct = default)
        {
            Demandes.Add(cles);
            return Task.FromResult<IReadOnlyList<ProduitParCleQarib>>(Connus.Where(p => cles.Contains(p.Cle)).ToList());
        }
    }

    private sealed class Central : IClientQaribCentral
    {
        public Exception? Panne { get; set; }
        public PropositionCentrale Proposition { get; set; } = new([], [], null);
        public ResultatProposerCentral ResultatProposer { get; set; } = new("ok", "en_confirmation", null);
        public List<ComplementCentral> Complements { get; } = [];
        public ResultatReponseCentral ResultatReponse { get; set; } = new("ok", "reserve");
        public ActivationLueCentrale Lecture { get; set; } = new("ok", "Fatima", "4821");
        public ResultatActivationCentral Confirmation { get; set; } = new("ok");
        public List<(string Dossier, string Officine, long Employe)> Propositions { get; } = [];
        public List<(long Complement, bool Confirme, string? Motif, IReadOnlyList<LigneReponseCentrale>? Lignes, long Employe)> Reponses { get; } = [];
        public List<string> Lectures { get; } = [];
        public List<(string Jeton, long Employe)> Confirmations { get; } = [];

        private void Verifier() { if (Panne is not null) throw Panne; }
        public Task<IReadOnlyList<DemandeCentrale>> ReleverAsync(string adresse, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<byte[]> TelechargerEnveloppeAsync(string adresse, string dossierId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AccuserReceptionAsync(string adresse, string dossierId, string empreinteHex, CancellationToken ct = default) => throw new NotSupportedException();
        public Task EnvoyerJugementAsync(string adresse, JugementCentral jugement, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SignalerAsync(string adresse, string dossierId, string motif, string? commentaire, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<RetraitOuvertCentral> OuvrirRetraitAsync(string adresse, string code, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> ConsommerRetraitAsync(string adresse, string reservationId, string reference, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> OrdresEffacementAsync(string adresse, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> AccuserEffacementAsync(string adresse, string dossierId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CharteQarib> CharteAsync(string adresse, string langue, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PropositionCentrale> OfficinesProposablesAsync(string adresse, string dossierId, CancellationToken ct = default)
        {
            Verifier();
            return Task.FromResult(Proposition);
        }
        public Task<ResultatProposerCentral> ProposerAsync(string adresse, string dossierId, string officineId, long employeId, CancellationToken ct = default)
        {
            Verifier();
            Propositions.Add((dossierId, officineId, employeId));
            return Task.FromResult(ResultatProposer);
        }
        public Task<IReadOnlyList<ComplementCentral>> ComplementsAsync(string adresse, CancellationToken ct = default)
        {
            Verifier();
            return Task.FromResult<IReadOnlyList<ComplementCentral>>(Complements.ToList());
        }
        public Task<ResultatReponseCentral> RepondreComplementAsync(string adresse, long complementId, bool confirme, string? motif, IReadOnlyList<LigneReponseCentrale>? lignes,
            long employeId, CancellationToken ct = default)
        {
            Verifier();
            Reponses.Add((complementId, confirme, motif, lignes, employeId));
            return Task.FromResult(ResultatReponse);
        }
        public Task<ActivationLueCentrale> LireActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default)
        {
            Verifier();
            Lectures.Add(jeton);
            return Task.FromResult(Lecture);
        }
        public Task<ResultatActivationCentral> ConfirmerActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default)
        {
            Verifier();
            Confirmations.Add((jeton, employeId));
            return Task.FromResult(Confirmation);
        }
    }

    private sealed class Monde
    {
        public Horloge Horloge { get; } = new();
        public Droits Droits { get; } = new();
        public Signaux Signaux { get; } = new();
        public Journal Journal { get; } = new();
        public Certificat Certificat { get; } = new();
        public Central Central { get; } = new();
        public Classes Classes { get; } = new();
        public ProduitsCle Produits { get; } = new();
        public BilletsActivationQarib Billets { get; }
        public IQaribDepot Depot { get; }
        public IEnvoiSyncDepot Sync { get; }
        private readonly DepotDemandes demandes;

        public Monde(bool synchro = true, string etat = RegleQarib.EtatConforme)
        {
            Billets = new BilletsActivationQarib(Horloge);
            var depot = DispatchProxy.Create<IQaribDepot, DepotDemandes>();
            demandes = (DepotDemandes)(object)depot;
            demandes.Demandes[Dossier] = new DemandeQarib(Dossier, 1, "Patient 4F2A", "Fatima", etat, Maintenant, null, Maintenant.AddDays(2), null, null, "conforme", null);
            Depot = depot;
            var sync = DispatchProxy.Create<IEnvoiSyncDepot, ReseauxDuPosteTests.DepotParametres>();
            ((ReseauxDuPosteTests.DepotParametres)(object)sync).Parametres = new ParametresEnvoiSync(synchro, Officine, 1, ContratSync.VersionV1, 0, 0,
                "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
            Sync = sync;
        }

        public ListerOfficinesProposablesQarib Lister() => new(Depot, Sync, Certificat, Central, Droits, Horloge);
        public ProposerOfficineQarib Proposer() => new(Depot, Sync, Certificat, Central, Journal, Droits, Horloge, Signaux);
        public ListerComplementsQarib Complements() => new(Sync, Certificat, Central, Produits, Droits, Horloge);
        public RepondreComplementQarib Repondre() => new(Sync, Certificat, Central, Classes, Journal, Droits, Horloge, Signaux);
        public LireActivationQarib Lire() => new(Sync, Certificat, Central, Billets, Droits, Horloge);
        public DeciderActivationQarib Decider() => new(Sync, Certificat, Central, Billets, Journal, Droits, Horloge);
    }

    private static OfficineProposableCentrale Officine_(string id, string nom, bool choix = false, int? rang = null, decimal? km = null, string? wilaya = "16", string? wilayaNom = "Alger",
        bool hors = false) =>
        new(id, nom, "Rue 1", "Bab Ezzouar", wilaya, wilayaNom, km, choix, rang, choix ? null : "groupe", 1, true, hors, [1]);

    private static ComplementCentral Complement(long id = 41, string prenom = "Fatima", DateTime? echeance = null, params LigneComplementCentrale[] lignes) =>
        new(id, prenom, "en_confirmation", Maintenant, echeance ?? Maintenant.AddMinutes(30),
            lignes.Length > 0 ? lignes : [new(1, "DOLIPRANE 1000", 2, "N:DZ123"), new(2, "AMOXICILLINE 500", 1, "C:6130001"), new(3, "INCONNU", 1, "N:ZZ")]);

    // ---------------------------------------------------------------- Règles pures

    [Theory]
    [InlineData("QARIB-ACT:AbCdEfGhIjKlMnOpQrStUv", "AbCdEfGhIjKlMnOpQrStUv")]
    [InlineData("  QARIB-ACT:AbCdEfGhIjKlMnOpQrSt_-  ", "AbCdEfGhIjKlMnOpQrSt_-")]
    [InlineData("QARIB-ACT:AbCdEfGhIjKlMnOpQrStU", null)]
    [InlineData("QARIB-ACT:AbCdEfGhIjKlMnOpQrStUvW", null)]
    [InlineData("QARIB-ACT:AbCdEfGhIjKlMnOpQrSt+/", null)]
    [InlineData("qarib-act:AbCdEfGhIjKlMnOpQrStUv", null)]
    [InlineData("AbCdEfGhIjKlMnOpQrStUv", "AbCdEfGhIjKlMnOpQrStUv")]   // tapé au comptoir sans lecteur de QR (2026-12-05)
    [InlineData("AbCd EfGh IjKl MnOp QrSt Uv", "AbCdEfGhIjKlMnOpQrStUv")]   // tel qu'affiché par Qarib, groupes de 4
    [InlineData("AbCd EfGh IjKl MnOp QrSt U", null)]
    [InlineData("QARIB-RET:AbCdEfGhIjKlMnOpQrStUv", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Le_jeton_du_QR_a_la_forme_exacte_ou_est_refuse(string? qr, string? attendu) => Assert.Equal(attendu, RegleComplementQarib.JetonDuQr(qr));

    [Theory]
    [InlineData("4821", true)]
    [InlineData("482", false)]
    [InlineData("48211", false)]
    [InlineData("48a1", false)]
    [InlineData(null, false)]
    public void Les_quatre_derniers_chiffres_sont_quatre_chiffres(string? v, bool ok) => Assert.Equal(ok, RegleComplementQarib.QuatreDerniersValides(v));

    [Theory]
    [InlineData("16", true)]
    [InlineData("09", true)]
    [InlineData("9", false)]
    [InlineData("1a", false)]
    [InlineData(null, false)]
    public void Le_code_de_wilaya_est_sur_deux_chiffres(string? v, bool ok) => Assert.Equal(ok, RegleComplementQarib.WilayaCodeValide(v));

    [Theory]
    [InlineData("0", true)]
    [InlineData("250.50", true)]
    [InlineData("9999999.99", true)]
    [InlineData("10000000", false)]
    [InlineData("-1", false)]
    [InlineData("1.234", false)]
    public void Le_prix_est_de_zero_a_neuf_millions_avec_deux_decimales(string v, bool ok) =>
        Assert.Equal(ok, RegleComplementQarib.PrixValide(decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture)));

    // ---------------------------------------------------------------- Billets d'activation

    [Fact]
    public void Un_billet_ne_sert_qu_a_l_employe_qui_a_scanne_et_expire_apres_dix_minutes()
    {
        var m = new Monde();
        var id = m.Billets.Emettre(Jeton, Pharmacien);
        Assert.DoesNotContain(Jeton, id);
        Assert.Equal(Jeton, m.Billets.Lire(id, Pharmacien));
        Assert.Null(m.Billets.Lire(id, Autre));
        Assert.Null(m.Billets.Lire("inconnu", Pharmacien));
        Assert.Null(m.Billets.Lire(null, Pharmacien));
        m.Horloge.MaintenantUtc = Maintenant.AddMinutes(RegleComplementQarib.BilletMinutes).AddSeconds(1);
        Assert.Null(m.Billets.Lire(id, Pharmacien));
    }

    [Fact]
    public void Un_billet_retire_ne_sert_plus_et_la_memoire_est_plafonnee()
    {
        var m = new Monde();
        var id = m.Billets.Emettre(Jeton, Pharmacien);
        m.Billets.Retirer(id);
        Assert.Null(m.Billets.Lire(id, Pharmacien));
        for (var i = 0; i < RegleComplementQarib.BilletsMax + 50; i++) { m.Horloge.MaintenantUtc = m.Horloge.MaintenantUtc.AddMilliseconds(1); m.Billets.Emettre(Jeton, Pharmacien); }
        Assert.True(m.Billets.Nombre <= RegleComplementQarib.BilletsMax);
    }

    // ---------------------------------------------------------------- Officines proposables

    [Fact]
    public async Task Les_officines_proposables_mettent_les_choix_du_patient_en_tete_et_ecartent_les_lignes_douteuses()
    {
        var m = new Monde();
        m.Central.Proposition = new PropositionCentrale(
        [
            Officine_(OfficineA, "Pharmacie A", km: 3.5m),
            Officine_(OfficineB, "Pharmacie B", choix: true, rang: 3, km: 12m, hors: true),
            Officine_(OfficineC, "Pharmacie C", choix: true, rang: 2, km: 40m),
            Officine_("pas-un-uuid", "Pharmacie D"),
            Officine_(Guid.NewGuid().ToString(), "Pharmacie E", wilaya: null),
            Officine_(Guid.NewGuid().ToString(), "Pharmacie F", wilayaNom: "<b>")
        ], [new(1, "DOLIPRANE 1000", 2, "N:DZ123"), new(2, "", 1, null), new(3, "AUTRE", 0, null)], Maintenant.AddMinutes(15));

        var r = await m.Lister().ExecuterAsync(Dossier, Pharmacien);

        Assert.Null(r.Indisponible);
        Assert.Equal([OfficineC, OfficineB, OfficineA], r.Donnees!.Officines.Select(o => o.OfficineId));
        Assert.All(r.Donnees.Officines, o => Assert.True(RegleComplementQarib.WilayaCodeValide(o.WilayaCode) && !string.IsNullOrEmpty(o.WilayaNom)));
        Assert.Single(r.Donnees.Manquants);
        Assert.Equal(Maintenant.AddMinutes(15), r.Donnees.EcheanceUtc);
    }

    [Fact]
    public async Task Les_officines_proposables_exigent_le_droit_juger_et_une_ordonnance_conforme()
    {
        var m = new Monde();
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Lister().ExecuterAsync(Dossier, Vendeur));
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Lister().ExecuterAsync("inconnu", Pharmacien));
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Lister().ExecuterAsync("a/b", Pharmacien));
        var pasConforme = new Monde(etat: RegleQarib.EtatAJuger);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => pasConforme.Lister().ExecuterAsync(Dossier, Pharmacien));
        Assert.Equal(ListerOfficinesProposablesQarib.RefusEtat, e.Message);
    }

    [Fact]
    public async Task Les_officines_proposables_disent_pourquoi_le_central_n_est_pas_joignable()
    {
        Assert.Equal(CentralVitrine.NonActivee, (await new Monde(synchro: false).Lister().ExecuterAsync(Dossier, Pharmacien)).Indisponible);
        var m = new Monde();
        m.Central.Panne = new ServeurCentralException("absent", 404);
        Assert.Equal(CentralVitrine.ServiceAbsent, (await m.Lister().ExecuterAsync(Dossier, Pharmacien)).Indisponible);
        m.Central.Panne = new HttpRequestException("réseau");
        Assert.Equal(CentralVitrine.Injoignable, (await m.Lister().ExecuterAsync(Dossier, Pharmacien)).Indisponible);
        m.Central.Panne = new InvalidOperationException("bogue");
        await Assert.ThrowsAsync<InvalidOperationException>(() => m.Lister().ExecuterAsync(Dossier, Pharmacien));
    }

    // ---------------------------------------------------------------- Proposer

    private static Monde MondeAvecProposables()
    {
        var m = new Monde();
        m.Central.Proposition = new PropositionCentrale([Officine_(OfficineA, "Pharmacie A"), Officine_(OfficineB, "Pharmacie B", choix: true, rang: 2, hors: true)], [], null);
        return m;
    }

    [Fact]
    public async Task Proposer_une_officine_de_la_liste_previent_le_central_journalise_et_signale()
    {
        var m = MondeAvecProposables();
        m.Central.ResultatProposer = new("ok", "attente_patient", "proposition");

        var r = await m.Proposer().ExecuterAsync(Dossier, OfficineA, Pharmacien);

        Assert.Equal((ResultatProposerQarib.Ok, "attente_patient", "proposition"), (r.Statut, r.EtatComplement, r.AccordRequis));
        Assert.Equal([(Dossier, OfficineA, Pharmacien)], m.Central.Propositions);
        var j = Assert.Single(m.Journal.Entrees);
        Assert.Equal((ProposerOfficineQarib.Action, Permissions.PatientsJuger), (j.Action, j.Droit));
        Assert.Equal(["accord_requis", "dossier", "officine"], j.Details.Keys.Order());
        Assert.Equal([SortesSignal.QaribFile], m.Signaux.Envoyes);
    }

    [Fact]
    public async Task Proposer_une_officine_hors_de_la_liste_est_refuse_sans_appeler_le_central()
    {
        var m = MondeAvecProposables();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Proposer().ExecuterAsync(Dossier, OfficineC, Pharmacien));
        Assert.Equal((ProposerOfficineQarib.RefusOfficine, "officineId"), (e.Message, e.Champ));
        Assert.Empty(m.Central.Propositions);
        Assert.Empty(m.Journal.Entrees);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("pas-un-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Proposer_exige_un_identifiant_d_officine_valide(string? id)
    {
        var m = MondeAvecProposables();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Proposer().ExecuterAsync(Dossier, id, Pharmacien));
        Assert.Equal("officineId", e.Champ);
        Assert.Empty(m.Central.Propositions);
    }

    [Fact]
    public async Task Proposer_exige_le_droit_juger_et_une_ordonnance_conforme()
    {
        var m = MondeAvecProposables();
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Proposer().ExecuterAsync(Dossier, OfficineA, Vendeur));
        m.Droits.Refus.Add((Autre, Permissions.PatientsJuger));
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Proposer().ExecuterAsync(Dossier, OfficineA, Autre));
        var pasConforme = new Monde(etat: RegleQarib.EtatPrise);
        await Assert.ThrowsAsync<RegleMetierException>(() => pasConforme.Proposer().ExecuterAsync(Dossier, OfficineA, Pharmacien));
        Assert.Empty(m.Central.Propositions);
    }

    [Theory]
    [InlineData("candidat", ProposerOfficineQarib.RefusOfficine)]
    [InlineData("etat", ProposerOfficineQarib.RefusEtat)]
    [InlineData("inconnu", PrendreDemandeQarib.RefusInconnue)]
    public async Task Un_refus_du_central_devient_un_refus_metier_sans_journal(string statut, string message)
    {
        var m = MondeAvecProposables();
        m.Central.ResultatProposer = new(statut, null, null);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Proposer().ExecuterAsync(Dossier, OfficineA, Pharmacien));
        Assert.Equal(message, e.Message);
        Assert.Empty(m.Journal.Entrees);
        Assert.Empty(m.Signaux.Envoyes);
    }

    [Fact]
    public async Task Proposer_sans_central_ne_change_rien()
    {
        var m = MondeAvecProposables();
        m.Central.Panne = new HttpRequestException("réseau");
        var r = await m.Proposer().ExecuterAsync(Dossier, OfficineA, Pharmacien);
        Assert.Equal((ResultatProposerQarib.CentralIndisponible, CentralVitrine.Injoignable), (r.Statut, r.Motif));
        Assert.Empty(m.Journal.Entrees);
        var sans = await new Monde(synchro: false).Proposer().ExecuterAsync(Dossier, OfficineA, Pharmacien);
        Assert.Equal(CentralVitrine.NonActivee, sans.Motif);
    }

    // ---------------------------------------------------------------- Liste des compléments

    [Fact]
    public async Task Les_complements_sont_tries_par_echeance_pagines_et_rapproches_du_catalogue()
    {
        var m = new Monde();
        m.Central.Complements.AddRange([Complement(43, echeance: Maintenant.AddMinutes(25)), Complement(41, echeance: Maintenant.AddMinutes(5)), Complement(42, echeance: Maintenant.AddMinutes(10))]);

        var r = await m.Complements().ExecuterAsync(new DemandePage(1, 2), Pharmacien);

        Assert.Equal([41L, 42L], r.Page!.Lignes.Select(c => c.ComplementId));
        Assert.Equal((3, 1, 2), (r.Page.Total, r.Page.Numero, r.Page.Taille));
        var lignes = r.Page.Lignes[0].Lignes;
        Assert.Equal((1L, 250.50m), (lignes[0].ProduitId!.Value, lignes[0].Prix!.Value));
        Assert.Equal((2L, (decimal?)null), (lignes[1].ProduitId!.Value, lignes[1].Prix));
        Assert.Null(lignes[2].ProduitId);
        Assert.Equal(3, m.Produits.Demandes.Single().Count);   // une seule lecture pour les clés de la page, sans doublon
    }

    [Fact]
    public async Task La_page_suivante_des_complements_rend_le_reste()
    {
        var m = new Monde();
        m.Central.Complements.AddRange([Complement(41), Complement(42), Complement(43)]);
        var r = await m.Complements().ExecuterAsync(new DemandePage(2, 2), Pharmacien);
        Assert.Equal([43L], r.Page!.Lignes.Select(c => c.ComplementId));
        var vide = await m.Complements().ExecuterAsync(new DemandePage(9, 2), Pharmacien);
        Assert.Empty(vide.Page!.Lignes);
        Assert.Equal(3, vide.Page.Total);
    }

    [Fact]
    public async Task Les_complements_ecartent_un_prenom_douteux_et_exigent_le_droit_completer()
    {
        var m = new Monde();
        m.Central.Complements.AddRange([Complement(41), Complement(42, prenom: "<script>"), Complement(0)]);
        var r = await m.Complements().ExecuterAsync(new DemandePage(), Pharmacien);
        Assert.Equal([41L], r.Page!.Lignes.Select(c => c.ComplementId));
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Complements().ExecuterAsync(new DemandePage(), Vendeur));
        m.Droits.Refus.Add((Autre, Permissions.PatientsCompleter));
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Complements().ExecuterAsync(new DemandePage(), Autre));
    }

    [Fact]
    public async Task Les_complements_sans_central_disent_pourquoi_et_ne_lisent_pas_le_catalogue()
    {
        var m = new Monde();
        m.Central.Panne = new ServeurCentralException("absent", 404);
        var r = await m.Complements().ExecuterAsync(new DemandePage(), Pharmacien);
        Assert.Null(r.Page);
        Assert.Equal(CentralVitrine.ServiceAbsent, r.Indisponible);
        Assert.Empty(m.Produits.Demandes);
        Assert.Equal(CentralVitrine.NonActivee, (await new Monde(synchro: false).Complements().ExecuterAsync(new DemandePage(), Pharmacien)).Indisponible);
    }

    // ---------------------------------------------------------------- Répondre à un complément

    private static Monde MondeAvecComplement()
    {
        var m = new Monde();
        m.Central.Complements.Add(Complement(41));
        return m;
    }

    [Fact]
    public async Task Confirmer_envoie_les_lignes_au_central_journalise_sans_produit_ni_prenom_et_signale()
    {
        var m = MondeAvecComplement();
        var r = await m.Repondre().ExecuterAsync(41, true, null, [new(1, 1, 250.50m), new(2, 2, 90m)], Pharmacien);

        Assert.Equal((ResultatReponseComplementQarib.Ok, "reserve"), (r.Statut, r.EtatDossier));
        var (id, confirme, motif, lignes, employe) = Assert.Single(m.Central.Reponses);
        Assert.Equal((41L, true, (string?)null, Pharmacien), (id, confirme, motif, employe));
        // Prix annoncé SHP INCLUS (décision du 2026-12-05) : le produit 2 (liste I) reçoit son SHP de 2,50 DA, le produit 1 (sans SHP) est inchangé
        Assert.Equal([(1, 1L, 250.50m), (2, 2L, 92.50m)], lignes!.Select(l => (l.Ligne, l.ProduitId, l.Prix)));
        var j = Assert.Single(m.Journal.Entrees);
        Assert.Equal((RepondreComplementQarib.ActionConfirme, Permissions.PatientsCompleter), (j.Action, j.Droit));
        Assert.Equal(2, j.Details["lignes"]);
        Assert.DoesNotContain(j.Details, d => d.Value is string s && (s.Contains("Fatima") || s.Contains("DOLIPRANE")));
        Assert.Equal([SortesSignal.QaribFile], m.Signaux.Envoyes);
    }

    [Theory]
    [InlineData("rupture")]
    [InlineData("ferme")]
    [InlineData("autre")]
    public async Task Refuser_envoie_le_motif_au_central_et_journalise(string motif)
    {
        var m = MondeAvecComplement();
        var r = await m.Repondre().ExecuterAsync(41, false, motif, null, Pharmacien);
        Assert.Equal(ResultatReponseComplementQarib.Ok, r.Statut);
        var rep = Assert.Single(m.Central.Reponses);
        Assert.Equal((false, motif, (IReadOnlyList<LigneReponseCentrale>?)null), (rep.Confirme, rep.Motif, rep.Lignes));
        Assert.Equal(RepondreComplementQarib.ActionRefuse, Assert.Single(m.Journal.Entrees).Action);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("reserve")]
    [InlineData("<b>")]
    public async Task Refuser_exige_un_motif_de_la_liste_fermee_sans_appeler_le_central(string? motif)
    {
        var m = MondeAvecComplement();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Repondre().ExecuterAsync(41, false, motif, null, Pharmacien));
        Assert.Equal("motif", e.Champ);
        Assert.Empty(m.Central.Reponses);
    }

    public static TheoryData<List<LigneReponseCentrale>?> LignesInvalides() => new()
    {
        null,
        new List<LigneReponseCentrale>(),
        new List<LigneReponseCentrale> { new(1, 1, 10m), new(1, 2, 10m) },        // ligne en double
        new List<LigneReponseCentrale> { new(1, 0, 10m) },                       // produit invalide
        new List<LigneReponseCentrale> { new(1, 1, -1m) },                       // prix négatif
        new List<LigneReponseCentrale> { new(1, 1, 10.123m) },                   // trois décimales
        new List<LigneReponseCentrale> { new(1, 1, 10_000_000m) },               // prix trop grand
        new List<LigneReponseCentrale> { new(1, 99, 10m) },                      // produit introuvable
        new List<LigneReponseCentrale> { new(1, 3, 10m) },                       // psychotrope
        new List<LigneReponseCentrale> { new(2, 4, 10m) },                       // sensible
        new List<LigneReponseCentrale> { new(7, 1, 10m) },                       // ligne hors complément
    };

    [Theory]
    [MemberData(nameof(LignesInvalides))]
    public async Task Confirmer_refuse_des_lignes_invalides_sans_appeler_le_central_pour_repondre(List<LigneReponseCentrale>? lignes)
    {
        var m = MondeAvecComplement();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Repondre().ExecuterAsync(41, true, null, lignes, Pharmacien));
        Assert.Equal("lignes", e.Champ);
        Assert.Empty(m.Central.Reponses);
        Assert.Empty(m.Journal.Entrees);
    }

    [Fact]
    public async Task Confirmer_plus_de_trente_lignes_est_refuse()
    {
        var m = MondeAvecComplement();
        var trop = Enumerable.Range(0, 31).Select(i => new LigneReponseCentrale(i, 1, 1m)).ToList();
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Repondre().ExecuterAsync(41, true, null, trop, Pharmacien));
    }

    [Fact]
    public async Task Repondre_a_un_complement_inconnu_ou_sans_droit_est_refuse()
    {
        var m = MondeAvecComplement();
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Repondre().ExecuterAsync(41, false, "rupture", null, Vendeur));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Repondre().ExecuterAsync(99, false, "rupture", null, Pharmacien));
        Assert.Equal(RepondreComplementQarib.RefusInconnu, e.Message);
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Repondre().ExecuterAsync(0, false, "rupture", null, Pharmacien));
        Assert.Empty(m.Central.Reponses);
    }

    [Theory]
    [InlineData("etat", RepondreComplementQarib.RefusEtat)]
    [InlineData("inconnu", RepondreComplementQarib.RefusInconnu)]
    [InlineData("prix", "Prix invalide.")]
    public async Task Un_refus_du_central_sur_une_reponse_devient_un_refus_metier_sans_journal(string statut, string message)
    {
        var m = MondeAvecComplement();
        m.Central.ResultatReponse = new(statut, null);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Repondre().ExecuterAsync(41, true, null, [new(1, 1, 10m)], Pharmacien));
        Assert.Equal(message, e.Message);
        Assert.Empty(m.Journal.Entrees);
    }

    [Fact]
    public async Task Repondre_sans_central_ne_change_rien()
    {
        var m = MondeAvecComplement();
        m.Central.Panne = new HttpRequestException("réseau");
        var r = await m.Repondre().ExecuterAsync(41, false, "rupture", null, Pharmacien);
        Assert.Equal((ResultatReponseComplementQarib.CentralIndisponible, CentralVitrine.Injoignable), (r.Statut, r.Motif));
        Assert.Empty(m.Journal.Entrees);
        Assert.Empty(m.Signaux.Envoyes);
        Assert.Equal(CentralVitrine.NonActivee, (await new Monde(synchro: false).Repondre().ExecuterAsync(41, false, "rupture", null, Pharmacien)).Motif);
    }

    // ---------------------------------------------------------------- Activation : lecture du QR

    [Fact]
    public async Task Lire_le_QR_ne_montre_que_le_prenom_et_les_quatre_derniers_chiffres()
    {
        var m = new Monde();
        var r = await m.Lire().ExecuterAsync("QARIB-ACT:" + Jeton, Pharmacien);

        Assert.Null(r.Indisponible);
        Assert.Equal(("Fatima", "4821"), (r.Lue!.Prenom, r.Lue.QuatreDerniers));
        Assert.Equal([Jeton], m.Central.Lectures);
        Assert.DoesNotContain(Jeton, r.Lue.ActivationId);
        Assert.Equal(Jeton, m.Billets.Lire(r.Lue.ActivationId, Pharmacien));
        Assert.Empty(m.Journal.Entrees);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("QARIB-ACT:court")]
    [InlineData("QARIB-ACT:AbCdEfGhIjKlMnOpQrStUv; DROP")]
    public async Task Un_QR_de_mauvaise_forme_est_refuse_sans_aller_au_central(string? qr)
    {
        var m = new Monde();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Lire().ExecuterAsync(qr, Pharmacien));
        Assert.Equal(("qr", LireActivationQarib.RefusForme), (e.Champ, e.Message));
        Assert.Empty(m.Central.Lectures);
        Assert.Equal(0, m.Billets.Nombre);
    }

    [Fact]
    public async Task Lire_le_QR_exige_le_droit_activer()
    {
        var m = new Monde();
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Lire().ExecuterAsync("QARIB-ACT:" + Jeton, Vendeur));
        Assert.Empty(m.Central.Lectures);
    }

    [Theory]
    [InlineData("code_inconnu", "Code d'activation inconnu")]
    [InlineData("code_expire", "a expiré")]
    [InlineData("code_utilise", "déjà été utilisé")]
    [InlineData("compte_non_activable", "ne peut pas être activé")]
    public async Task Un_refus_du_central_sur_le_QR_est_dit_en_clair_et_ne_cree_pas_de_billet(string statut, string extrait)
    {
        var m = new Monde();
        m.Central.Lecture = new(statut, null, null);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Lire().ExecuterAsync("QARIB-ACT:" + Jeton, Pharmacien));
        Assert.Contains(extrait, e.Message);
        Assert.Equal(0, m.Billets.Nombre);
    }

    [Theory]
    [InlineData("Fatima", "48a1")]
    [InlineData("Fatima", "123")]
    [InlineData("Fatima", "+213555124821")]   // jamais le numéro entier
    [InlineData("<b>", "4821")]
    [InlineData(null, "4821")]
    public async Task Une_reponse_du_central_hors_format_n_est_jamais_affichee(string? prenom, string? quatre)
    {
        var m = new Monde();
        m.Central.Lecture = new("ok", prenom, quatre);
        var r = await m.Lire().ExecuterAsync("QARIB-ACT:" + Jeton, Pharmacien);
        Assert.Null(r.Lue);
        Assert.Equal(CentralVitrine.Injoignable, r.Indisponible);
        Assert.Equal(0, m.Billets.Nombre);
    }

    [Fact]
    public async Task Lire_le_QR_sans_central_dit_pourquoi()
    {
        var m = new Monde();
        m.Central.Panne = new ServeurCentralException("absent", 404);
        Assert.Equal(CentralVitrine.ServiceAbsent, (await m.Lire().ExecuterAsync("QARIB-ACT:" + Jeton, Pharmacien)).Indisponible);
        Assert.Equal(CentralVitrine.NonActivee, (await new Monde(synchro: false).Lire().ExecuterAsync("QARIB-ACT:" + Jeton, Pharmacien)).Indisponible);
        Assert.Equal(0, m.Billets.Nombre);
    }

    // ---------------------------------------------------------------- Activation : décision

    private static async Task<(Monde Monde, string Billet)> MondeAvecBilletAsync()
    {
        var m = new Monde();
        var r = await m.Lire().ExecuterAsync("QARIB-ACT:" + Jeton, Pharmacien);
        return (m, r.Lue!.ActivationId);
    }

    [Fact]
    public async Task Confirmer_l_activation_envoie_le_jeton_au_central_retire_le_billet_et_journalise_sans_donnee_personnelle()
    {
        var (m, billet) = await MondeAvecBilletAsync();
        var r = await m.Decider().ExecuterAsync(billet, true, Pharmacien);

        Assert.Equal(ResultatDecisionActivationQarib.Ok, r.Statut);
        Assert.Equal([(Jeton, Pharmacien)], m.Central.Confirmations);
        Assert.Null(m.Billets.Lire(billet, Pharmacien));
        var j = Assert.Single(m.Journal.Entrees);
        Assert.Equal((DeciderActivationQarib.Action, Permissions.PatientsActiver), (j.Action, j.Droit));
        Assert.Equal("decision", Assert.Single(j.Details.Keys));
        Assert.Equal("accepte", j.Details["decision"]);
        Assert.DoesNotContain(j.Details.Values, v => v is string s && (s.Contains(Jeton) || s.Contains("Fatima") || s.Contains("4821")));
    }

    [Fact]
    public async Task Refuser_l_activation_n_envoie_rien_au_central()
    {
        var (m, billet) = await MondeAvecBilletAsync();
        var r = await m.Decider().ExecuterAsync(billet, false, Pharmacien);
        Assert.Equal(ResultatDecisionActivationQarib.Ok, r.Statut);
        Assert.Empty(m.Central.Confirmations);
        Assert.Null(m.Billets.Lire(billet, Pharmacien));
        Assert.Equal("refuse", Assert.Single(m.Journal.Entrees).Details["decision"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("inconnu")]
    public async Task Decider_sans_billet_valable_est_refuse(string? billet)
    {
        var m = new Monde();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Decider().ExecuterAsync(billet, true, Pharmacien));
        Assert.Equal(("activationId", DeciderActivationQarib.RefusBillet), (e.Champ, e.Message));
        Assert.Empty(m.Central.Confirmations);
    }

    [Fact]
    public async Task Un_billet_ne_peut_pas_etre_decide_par_un_autre_employe_ni_apres_expiration()
    {
        var (m, billet) = await MondeAvecBilletAsync();
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Decider().ExecuterAsync(billet, true, Autre));
        m.Horloge.MaintenantUtc = Maintenant.AddMinutes(11);
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Decider().ExecuterAsync(billet, true, Pharmacien));
        Assert.Empty(m.Central.Confirmations);
        Assert.Empty(m.Journal.Entrees);
    }

    [Fact]
    public async Task Decider_exige_le_droit_activer()
    {
        var (m, billet) = await MondeAvecBilletAsync();
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Decider().ExecuterAsync(billet, true, Vendeur));
        Assert.Empty(m.Central.Confirmations);
    }

    [Fact]
    public async Task Sans_central_le_billet_est_garde_pour_reessayer()
    {
        var (m, billet) = await MondeAvecBilletAsync();
        m.Central.Panne = new HttpRequestException("réseau");
        var r = await m.Decider().ExecuterAsync(billet, true, Pharmacien);
        Assert.Equal((ResultatDecisionActivationQarib.CentralIndisponible, CentralVitrine.Injoignable), (r.Statut, r.Motif));
        Assert.Equal(Jeton, m.Billets.Lire(billet, Pharmacien));
        Assert.Empty(m.Journal.Entrees);

        m.Central.Panne = null;
        Assert.Equal(ResultatDecisionActivationQarib.Ok, (await m.Decider().ExecuterAsync(billet, true, Pharmacien)).Statut);
        Assert.Single(m.Journal.Entrees);
    }

    [Theory]
    [InlineData("code_utilise", "déjà été utilisé")]
    [InlineData("code_expire", "a expiré")]
    public async Task Un_refus_du_central_a_la_confirmation_est_dit_en_clair_et_le_billet_est_retire(string statut, string extrait)
    {
        var (m, billet) = await MondeAvecBilletAsync();
        m.Central.Confirmation = new(statut);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Decider().ExecuterAsync(billet, true, Pharmacien));
        Assert.Contains(extrait, e.Message);
        Assert.Null(m.Billets.Lire(billet, Pharmacien));
        Assert.Empty(m.Journal.Entrees);
    }

    [Fact]
    public async Task Confirmer_sans_synchronisation_garde_le_billet()
    {
        var m = new Monde(synchro: false);
        var billet = m.Billets.Emettre(Jeton, Pharmacien);
        var r = await m.Decider().ExecuterAsync(billet, true, Pharmacien);
        Assert.Equal(CentralVitrine.NonActivee, r.Motif);
        Assert.Equal(Jeton, m.Billets.Lire(billet, Pharmacien));
    }
}
