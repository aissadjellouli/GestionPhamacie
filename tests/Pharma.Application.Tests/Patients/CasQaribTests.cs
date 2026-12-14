using System.Reflection;
using System.Security.Cryptography;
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
/// Tracodex Qarib, lot L1 : relève (rangement, accusé après rangement seulement, contrôles, central simulé), ouverture de la photo (prise exigée,
/// journal des ouvertures), contrôle psychotrope ou sensible (bascule), jugement, signalement, droits, réglage et entretien. Central, base et clé
/// privée sont simulés en mémoire ; le déchiffrement est le vrai (vecteurs communs avec la PWA).
/// </summary>
public class CasQaribTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000212");
    private const long Titulaire = 7, Assistant = 8, Vendeur = 9;

    // ---------------------------------------------------------------- Faux

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = Maintenant;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private sealed class Droits : IPermissionService
    {
        public Task<bool> APermissionAsync(long u, string permission, CancellationToken ct = default) => Task.FromResult(u != Vendeur);
        public Task<IReadOnlyList<string>> ListerAsync(long u, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<decimal> RemiseMaxAsync(long u, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<bool> EstTitulaireAsync(long u, CancellationToken ct = default) => Task.FromResult(u == Titulaire);
    }

    private sealed class Signaux : ISignauxCaisse
    {
        public List<string> Envoyes { get; } = [];
        public void Signaler(string sorte) => Envoyes.Add(sorte);
    }

    private sealed class Ligne
    {
        public string Dossier = "", Pseudo = "", Prenom = "", CleId = "", Etat = RegleQarib.EtatAJuger, Jugement = "", Motif = "";
        public int Rang;
        public byte[]? Enveloppe;
        public DateTime Recu, EffacerAvant;
        public long? PrisPar;
        public DateTime? PriseJusqua;
        public bool Juge;
    }

    private sealed class Depot : IQaribDepot
    {
        public ReglageQarib Reglage { get; set; } = new(true, 1440, null, true, 1, Maintenant, "Titulaire", null);
        public List<CleQarib> Cles { get; } = [];
        public Dictionary<string, Ligne> Lignes { get; } = [];
        public List<(string Dossier, long Utilisateur, string? Poste, string Action)> Ouvertures { get; } = [];
        public List<string> Journal { get; } = [];

        public Task<ReglageQarib> LireReglageAsync(CancellationToken ct = default) => Task.FromResult(Reglage);
        public Task EnregistrerReglageAsync(bool active, int delai, int? reserve, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            Reglage = Reglage with { Active = active, DelaiRetraitMinutes = delai, ReserveBoites = reserve };
            Journal.Add(j.Action);
            return Task.CompletedTask;
        }
        public Task EnregistrerAccordAsync(int version, string empreinte, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            Reglage = Reglage with { Accord = true, CharteVersion = version };
            Journal.Add(j.Action);
            return Task.CompletedTask;
        }
        public Task<bool> RetirerAccordAsync(long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            var avait = Reglage.Accord;
            Reglage = Reglage with { Accord = false, Active = false };
            Journal.Add(j.Action);
            return Task.FromResult(avait);
        }
        public Task<CleQarib?> LireCleEnServiceAsync(CancellationToken ct = default) => Task.FromResult(Cles.FirstOrDefault(c => c.RetireeLeUtc is null));
        public Task<IReadOnlyList<CleQarib>> ListerClesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CleQarib>>(Cles.ToList());
        public Task EnregistrerCleAsync(string cleId, string clePublique, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            for (var i = 0; i < Cles.Count; i++) if (Cles[i].RetireeLeUtc is null) Cles[i] = Cles[i] with { RetireeLeUtc = Maintenant };
            Cles.Add(new CleQarib(cleId, clePublique, Cles.Count + 1, Maintenant, null));
            Journal.Add(j.Action);
            return Task.CompletedTask;
        }
        public Task<int> CompterEnveloppesAsync(string cleId, CancellationToken ct = default) =>
            Task.FromResult(Lignes.Values.Count(l => l.CleId == cleId && l.Enveloppe is not null));
        public Task<bool> RecevoirAsync(DemandeRecue d, CancellationToken ct = default)
        {
            if (Lignes.ContainsKey(d.DossierId)) return Task.FromResult(false);
            Lignes[d.DossierId] = new Ligne
            {
                Dossier = d.DossierId, Rang = d.RangChoix, CleId = d.CleId, Pseudo = d.Pseudonyme, Prenom = d.Prenom, Enveloppe = d.Enveloppe,
                Recu = d.RecueLeUtc, EffacerAvant = d.EffacerAvantUtc
            };
            return Task.FromResult(true);
        }
        private static DemandeQarib Vue(Ligne l) => new(l.Dossier, l.Rang, l.Pseudo, l.Prenom, l.Etat, l.Recu, null, l.EffacerAvant, l.PrisPar is null ? null : "Pharmacien",
            l.PriseJusqua, l.Juge ? l.Jugement : null, l.Motif.Length == 0 ? null : l.Motif);
        public Task<Page<DemandeQarib>> ListerAsync(string? etat, DemandePage page, CancellationToken ct = default)
        {
            var l = Lignes.Values.Where(x => etat is null || x.Etat == etat).Select(Vue).ToList();
            return Task.FromResult(new Page<DemandeQarib>(l, l.Count, page.Page, page.Taille));
        }
        public Task<DemandeQarib?> LireAsync(string dossierId, CancellationToken ct = default) =>
            Task.FromResult(Lignes.TryGetValue(dossierId, out var l) ? Vue(l) : null);
        public Task<(byte[] Enveloppe, string CleId)?> LireEnveloppeAsync(string dossierId, CancellationToken ct = default) =>
            Task.FromResult(Lignes.TryGetValue(dossierId, out var l) && l.Enveloppe is not null ? ((byte[], string)?)(l.Enveloppe, l.CleId) : null);
        public Task<ResultatPrise> PrendreAsync(string dossierId, long u, int minutes, DateTime maintenant, CancellationToken ct = default)
        {
            var l = Lignes[dossierId];
            if (l.Enveloppe is null || (l.PrisPar is not null && l.PrisPar != u && l.PriseJusqua > maintenant)) return Task.FromResult(new ResultatPrise(false, "Autre", l.PriseJusqua));
            l.PrisPar = u;
            l.PriseJusqua = maintenant.AddMinutes(minutes);
            l.Etat = RegleQarib.EtatPrise;
            return Task.FromResult(new ResultatPrise(true, null, l.PriseJusqua));
        }
        public Task<bool> RelacherAsync(string dossierId, long u, CancellationToken ct = default)
        {
            var l = Lignes[dossierId];
            if (l.PrisPar != u) return Task.FromResult(false);
            l.PrisPar = null;
            l.PriseJusqua = null;
            l.Etat = RegleQarib.EtatAJuger;
            return Task.FromResult(true);
        }
        public Task<bool> PriseParAsync(string dossierId, long u, DateTime maintenant, CancellationToken ct = default) =>
            Task.FromResult(Lignes.TryGetValue(dossierId, out var l) && l.PrisPar == u && l.PriseJusqua > maintenant && l.Enveloppe is not null);
        public Task EcrireOuvertureAsync(string dossierId, long u, string? poste, string action, CancellationToken ct = default)
        {
            Ouvertures.Add((dossierId, u, poste, action));
            return Task.CompletedTask;
        }
        public Task<bool> MarquerConformeAsync(string dossierId, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            var l = Lignes[dossierId];
            l.Etat = RegleQarib.EtatConforme; l.Jugement = "conforme"; l.Juge = true; l.PrisPar = null; l.PriseJusqua = null;
            Journal.Add(j.Action);
            return Task.FromResult(true);
        }
        public Task<bool> RefuserAsync(string dossierId, long u, string motif, JournalDansTransaction j, CancellationToken ct = default, bool parSignalement = false)
        {
            var l = Lignes[dossierId];
            l.Enveloppe = null; l.Etat = RegleQarib.EtatEffacee; l.Jugement = "non_conforme"; l.Motif = motif; l.Juge = true; l.PrisPar = null; l.PriseJusqua = null;
            Journal.Add(j.Action + ":" + string.Join(",", j.Details.Select(d => d.Key + "=" + d.Value)));
            return Task.FromResult(true);
        }
        public Task<bool> EffacerAsync(string dossierId, CancellationToken ct = default)
        {
            if (!Lignes.TryGetValue(dossierId, out var l) || l.Enveloppe is null) return Task.FromResult(false);
            (l.Enveloppe, l.Etat) = (null, RegleQarib.EtatEffacee);
            return Task.FromResult(true);
        }
        public Task<int> PurgerAsync(DateTime maintenant, CancellationToken ct = default)
        {
            var n = 0;
            foreach (var l in Lignes.Values.Where(l => l.Enveloppe is not null && l.EffacerAvant <= maintenant)) { l.Enveloppe = null; l.Etat = RegleQarib.EtatEffacee; n++; }
            return Task.FromResult(n);
        }
        /// <summary>Lignes effacées depuis plus de 30 jours, supprimées par la purge (script 253) : fixées par le test.</summary>
        public int LignesPurgees { get; set; }
        public async Task<(int Enveloppes, int Lignes)> PurgerDetailAsync(DateTime maintenant, CancellationToken ct = default) =>
            (await PurgerAsync(maintenant, ct), LignesPurgees);
        public Task<IReadOnlyList<RefusInterrompuQarib>> LibererRefusEchusAsync(DateTime maintenant, string actionJournal, CancellationToken ct = default)
        {
            var liberees = new List<RefusInterrompuQarib>();
            foreach (var l in Lignes.Values.Where(l => l.Etat == RegleQarib.EtatAJuger && l.Enveloppe is not null && l.PrisPar is not null && l.PriseJusqua <= maintenant))
            {
                liberees.Add(new RefusInterrompuQarib(l.Dossier, l.PrisPar!.Value));
                Journal.Add(actionJournal + ":" + l.PrisPar + ":" + l.Dossier);
                l.PrisPar = null;
                l.PriseJusqua = null;
            }
            return Task.FromResult<IReadOnlyList<RefusInterrompuQarib>>(liberees);
        }
    }

    /// <summary>Magasin de clés : la clé des vecteurs, déchiffrement réel ; l'identifiant déclaré est celui des vecteurs.</summary>
    private sealed class Magasin : IMagasinCleQarib
    {
        public HashSet<string> Presentes { get; } = [CleId];
        public List<string> Supprimees { get; } = [];
        public (string CleId, string ClePublique) Generer()
        {
            using var k = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var p = k.ExportParameters(false);
            var pt = new byte[] { 4 }.Concat(p.Q.X!).Concat(p.Q.Y!).ToArray();
            var id = EnveloppeQarib.IdentifiantCle(pt);
            Presentes.Add(id);
            return (id, EnveloppeQarib.VersBase64Url(pt));
        }
        public bool Existe(string cleId) => Presentes.Contains(cleId);
        public ContenuOrdonnance Dechiffrer(string cleId, byte[] enveloppe)
        {
            using var k = EnveloppeQaribTests.CleOfficineDesVecteurs();
            return EnveloppeQarib.Dechiffrer(enveloppe, k);
        }
        public void Supprimer(string cleId) { Presentes.Remove(cleId); Supprimees.Add(cleId); }
    }

    private sealed class Central : IClientQaribCentral
    {
        public List<DemandeCentrale> Annoncees { get; } = [];
        public Dictionary<string, byte[]> Enveloppes { get; } = [];
        public Exception? Panne { get; set; }
        public List<string> Accuses { get; } = [];
        public List<string> Telechargements { get; } = [];
        public List<JugementCentral> Jugements { get; } = [];
        public List<(string Dossier, string Motif, string? Commentaire)> Signalements { get; } = [];
        public CharteQarib Charte { get; set; } = new(3, "fr", "Texte de la charte", new string('c', 64));

        private void Verifier() { if (Panne is not null) throw Panne; }
        public Task<IReadOnlyList<DemandeCentrale>> ReleverAsync(string adresse, CancellationToken ct = default)
        {
            Verifier();
            return Task.FromResult<IReadOnlyList<DemandeCentrale>>(Annoncees.ToList());
        }
        public Task<byte[]> TelechargerEnveloppeAsync(string adresse, string dossierId, CancellationToken ct = default)
        {
            Verifier();
            Telechargements.Add(dossierId);
            return Task.FromResult(Enveloppes[dossierId]);
        }
        public Task AccuserReceptionAsync(string adresse, string dossierId, string empreinteHex, CancellationToken ct = default)
        {
            Verifier();
            Accuses.Add(dossierId);
            return Task.CompletedTask;
        }
        public Task EnvoyerJugementAsync(string adresse, JugementCentral j, CancellationToken ct = default)
        {
            Verifier();
            Jugements.Add(j);
            return Task.CompletedTask;
        }
        public Task SignalerAsync(string adresse, string dossierId, string motif, string? commentaire, long employeId, CancellationToken ct = default)
        {
            Verifier();
            Signalements.Add((dossierId, motif, commentaire));
            return Task.CompletedTask;
        }
        public Task<CharteQarib> CharteAsync(string adresse, string langue, CancellationToken ct = default)
        {
            Verifier();
            return Task.FromResult(Charte);
        }
        // Proposition, compléments et activation : testés dans ComplementsQaribTests
        public Task<PropositionCentrale> OfficinesProposablesAsync(string adresse, string dossierId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ResultatProposerCentral> ProposerAsync(string adresse, string dossierId, string officineId, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ComplementCentral>> ComplementsAsync(string adresse, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ResultatReponseCentral> RepondreComplementAsync(string adresse, long complementId, bool confirme, string? motif, IReadOnlyList<LigneReponseCentrale>? lignes,
            long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ActivationLueCentrale> LireActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ResultatActivationCentral> ConfirmerActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        // Retrait par code : testé dans RetraitQaribTests ; ordres et accusés d'effacement : ici
        public Task<RetraitOuvertCentral> OuvrirRetraitAsync(string adresse, string code, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> ConsommerRetraitAsync(string adresse, string reservationId, string reference, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public List<string> Ordres { get; } = [];
        public List<string> AccusesEffacement { get; } = [];
        public Task<IReadOnlyList<string>> OrdresEffacementAsync(string adresse, CancellationToken ct = default)
        {
            Verifier();
            return Task.FromResult<IReadOnlyList<string>>(Ordres.ToList());
        }
        public Task<string> AccuserEffacementAsync(string adresse, string dossierId, CancellationToken ct = default)
        {
            Verifier();
            AccusesEffacement.Add(dossierId);
            return Task.FromResult("ok");
        }
    }

    private sealed class Classes : IClasseProduitsQarib
    {
        public Dictionary<long, ClasseProduitQarib> Produits { get; } = new()
        {
            [1] = new(1, "DOLIPRANE 1000", "libre", false),
            [2] = new(2, "AMOXICILLINE 500", "liste_i", false),
            [3] = new(3, "XANAX 0.5", "psychotrope", false),
            [4] = new(4, "CREME CHERE", "libre", true),
            [5] = new(5, "MORPHINE", "stupefiant", false)
        };
        public Task<IReadOnlyList<ClasseProduitQarib>> LireAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ClasseProduitQarib>>(ids.Where(Produits.ContainsKey).Select(i => Produits[i]).ToList());
    }

    private sealed class Certificat : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => new("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'));
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    private sealed class Comptes : IComptesLecture
    {
        private readonly Utilisateur compte = new() { Id = Titulaire, NomComplet = "Titulaire Essai", Identifiant = "titulaire", MotDePasseHash = "bon", Actif = true };
        public Task<Utilisateur?> TrouverActifAsync(string identifiant, CancellationToken ct = default) => Task.FromResult<Utilisateur?>(compte);
        public Task NoterConnexionAsync(long utilisateurId, string? poste, string methode, CancellationToken ct = default) => Task.CompletedTask;
        public Task<Utilisateur?> ParIdAsync(long utilisateurId, CancellationToken ct = default) => Task.FromResult<Utilisateur?>(utilisateurId == Titulaire ? compte : null);
        public Task ChangerMotDePasseAsync(long utilisateurId, string hash, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Verificateur : IVerificateurMotDePasse
    {
        public bool Verifier(string motDePasse, string hash) => motDePasse == hash;
    }

    private sealed class JournalEspion : IJournal
    {
        public List<string> Actions { get; } = [];
        public Task EcrireAsync(long u, string action, string? table, long? id, IReadOnlyDictionary<string, object?> details, string? droit, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
        public Task EcrireSansUtilisateurAsync(string action, string? table, long? id, IReadOnlyDictionary<string, object?> details, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }

    private sealed class AlertesRefusInterrompu : Notifications.IAlertesTitulaire
    {
        public int Interrompus => Appels.Count;
        public List<int> Appels { get; } = [];
        public bool Panne { get; set; }
        public Task RefusQaribInterrompuAsync(int nombre, CancellationToken ct = default)
        {
            if (Panne) throw new InvalidOperationException("messagerie indisponible");
            Appels.Add(nombre);
            return Task.CompletedTask;
        }
        public Task EcartCaisseAsync(string e, string p, decimal ec, decimal s, CancellationToken ct = default, bool r = false) => throw new NotSupportedException();
        public Task LotBloqueAsync(string p, string n, int s, int v, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SauvegardeEnEchecAsync(bool d, string x, CancellationToken ct = default) => throw new NotSupportedException();
        public Task EcartsInventaireAsync(string r, int l, int b, decimal v, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AnnulationsAsync(string p, int a, int s, CancellationToken ct = default) => throw new NotSupportedException();
        public Task LotDelaisseAsync(string m, bool u, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SurveillanceAsync(string m, bool u, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static string CleId => EnveloppeQaribTests.Vecteurs().GetProperty("officine").GetProperty("cle_id").GetString()!;

    private sealed class Monde
    {
        public Depot Depot { get; } = new();
        public Magasin Magasin { get; } = new();
        public Central Central { get; } = new();
        public Classes Classes { get; } = new();
        public Signaux Signaux { get; } = new();
        public Horloge Horloge { get; } = new();
        public Droits Droits { get; } = new();
        public Certificat Certificat { get; } = new();
        public IEnvoiSyncDepot Sync { get; }

        public Monde(bool synchro = true)
        {
            var sync = DispatchProxy.Create<IEnvoiSyncDepot, ReseauxDuPosteTests.DepotParametres>();
            ((ReseauxDuPosteTests.DepotParametres)(object)sync).Parametres = new ParametresEnvoiSync(synchro, Officine, 1, ContratSync.VersionV1, 0, 0,
                "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
            Sync = sync;
            Depot.Cles.Add(new CleQarib(CleId, "x", 1, Maintenant, null));
        }

        public ReleverQarib Releve() => new(Depot, Magasin, Sync, Certificat, Central, Horloge, Signaux);
        public OuvrirOrdonnanceQarib Ouvrir() => new(Depot, Magasin, Droits, Horloge);
        public PrendreDemandeQarib Prendre() => new(Depot, Droits, Horloge, Signaux);
        public JugerDemandeQarib Juger() => new(Depot, Classes, Sync, Certificat, Central, Droits, Horloge, Signaux);
        public SignalerDemandeQarib Signaler() => new(Depot, Sync, Certificat, Central, Droits, Horloge, Signaux);
        public VerificationMotDePasseActuel Verif() => new(new Comptes(), new Verificateur(), new JournalEspion());

        /// <summary>Annonce au central une demande dont l'enveloppe est celle du premier vecteur (déchiffrable avec la clé des vecteurs).</summary>
        public void Annoncer(string dossier = "D-001", Func<DemandeCentrale, DemandeCentrale>? modifier = null)
        {
            var env = Convert.FromHexString(EnveloppeQaribTests.Vecteurs().GetProperty("cas_valides")[0].GetProperty("enveloppe_hex").GetString()!);
            var d = new DemandeCentrale(dossier, 1, CleId, "Patient 4F2A", "Fatima", Maintenant.AddDays(2), Maintenant.AddMinutes(30), env.Length,
                Convert.ToHexStringLower(SHA256.HashData(env)));
            d = modifier?.Invoke(d) ?? d;
            Central.Annoncees.Add(d);
            Central.Enveloppes[dossier] = env;
        }

        public async Task RecevoirEtPrendreAsync(string dossier = "D-001", long u = Titulaire)
        {
            Annoncer(dossier);
            await Releve().ExecuterAsync();
            await Prendre().ExecuterAsync(dossier, u);
        }
    }

    // ---------------------------------------------------------------- Relève

    [Fact]
    public async Task La_releve_range_la_demande_puis_accuse_et_previent_les_postes()
    {
        var m = new Monde();
        m.Annoncer();
        var r = await m.Releve().ExecuterAsync();
        Assert.Equal((1, 0, (string?)null), (r.Recues, r.Refusees, r.Arret));
        Assert.Equal(["D-001"], m.Central.Accuses);
        var l = m.Depot.Lignes["D-001"];
        Assert.NotNull(l.Enveloppe);
        Assert.Equal((RegleQarib.EtatAJuger, "Patient 4F2A", "Fatima"), (l.Etat, l.Pseudo, l.Prenom));
        Assert.Equal([SortesSignal.QaribFile], m.Signaux.Envoyes);
    }

    [Fact]
    public async Task Une_demande_deja_rangee_n_est_pas_telechargee_de_nouveau_mais_son_accuse_est_renvoye()
    {
        var m = new Monde();
        m.Annoncer();
        await m.Releve().ExecuterAsync();
        var r = await m.Releve().ExecuterAsync();
        Assert.Equal(0, r.Recues);
        Assert.Single(m.Central.Telechargements);
        Assert.Equal(2, m.Central.Accuses.Count);
        Assert.Single(m.Depot.Lignes);
        Assert.Single(m.Signaux.Envoyes);   // aucun signal sans nouveauté
    }

    [Fact]
    public async Task La_releve_est_inactive_sans_accord_ni_interrupteur_et_sans_synchronisation()
    {
        var m = new Monde();
        m.Annoncer();
        m.Depot.Reglage = m.Depot.Reglage with { Active = false };
        Assert.Equal(ResultatReleveQarib.Inactif, (await m.Releve().ExecuterAsync()).Arret);
        m.Depot.Reglage = m.Depot.Reglage with { Active = true, Accord = false };
        Assert.Equal(ResultatReleveQarib.Inactif, (await m.Releve().ExecuterAsync()).Arret);
        Assert.Empty(m.Central.Telechargements);

        var sans = new Monde(synchro: false);
        sans.Annoncer();
        Assert.Equal(ResultatReleveQarib.NonActivee, (await sans.Releve().ExecuterAsync()).Arret);
        Assert.Empty(sans.Depot.Lignes);
    }

    [Fact]
    public async Task Une_demande_douteuse_n_est_jamais_rangee_ni_accusee()
    {
        var m = new Monde();
        m.Annoncer("D-EMPREINTE", d => d with { EmpreinteHex = new string('0', 64) });   // empreinte qui ne correspond pas
        m.Annoncer("D-CLE", d => d with { CleId = "0000000000000000" });                    // clé que ce serveur n'a pas
        m.Annoncer("D-AUTRECLE", d => d with { CleId = "ffffffffffffffff" });
        m.Magasin.Presentes.Add("ffffffffffffffff");                                         // clé connue mais l'enveloppe en porte une autre
        m.Annoncer("D-DELAI", d => d with { EffacerAvantUtc = Maintenant.AddDays(8) });    // plus de 7 jours
        m.Annoncer("D-NOM", d => d with { Prenom = "<script>" });
        var r = await m.Releve().ExecuterAsync();
        Assert.Equal((0, 5), (r.Recues, r.Refusees));
        Assert.Empty(m.Depot.Lignes);
        Assert.Empty(m.Central.Accuses);
        Assert.Empty(m.Signaux.Envoyes);
    }

    [Fact]
    public async Task Central_injoignable_la_releve_s_arrete_avec_son_motif_sans_rien_perdre()
    {
        var m = new Monde();
        m.Annoncer();
        m.Central.Panne = new HttpRequestException("réseau");
        var r = await m.Releve().ExecuterAsync();
        Assert.Equal(CentralVitrine.Injoignable, r.Arret);
        Assert.Empty(m.Depot.Lignes);
        m.Central.Panne = null;
        Assert.Equal(1, (await m.Releve().ExecuterAsync()).Recues);   // la relève suivante reprend
        m.Central.Panne = new ServeurCentralException("absent", 404);
        Assert.Equal(CentralVitrine.ServiceAbsent, (await m.Releve().ExecuterAsync()).Arret);
    }

    // ---------------------------------------------------------------- Prise et ouverture de la photo

    [Fact]
    public async Task La_photo_n_est_ouverte_que_par_celui_qui_a_pris_la_demande_et_l_ouverture_est_journalisee()
    {
        var m = new Monde();
        m.Annoncer();
        await m.Releve().ExecuterAsync();
        // Sans prise : refusé
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => m.Ouvrir().ExecuterAsync("D-001", "POSTE1", Titulaire));
        Assert.Equal(OuvrirOrdonnanceQarib.RefusPrise, ex.Message);
        Assert.True((await m.Prendre().ExecuterAsync("D-001", Titulaire)).Accordee);
        // Un autre employé ne peut ni prendre ni ouvrir
        Assert.False((await m.Prendre().ExecuterAsync("D-001", Assistant)).Accordee);
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Ouvrir().ExecuterAsync("D-001", "POSTE2", Assistant));

        var o = await m.Ouvrir().ExecuterAsync("D-001", "POSTE1", Titulaire);
        Assert.Equal("Patient 4F2A", o.Pseudonyme);
        Assert.Single(o.Pages);
        Assert.Equal("image/jpeg", o.Pages[0].TypeMime);
        Assert.Equal([("D-001", Titulaire, (string?)"POSTE1", "ouverture")], m.Depot.Ouvertures);

        // La prise échue libère la demande pour l'autre employé
        m.Horloge.MaintenantUtc = Maintenant.AddMinutes(RegleQarib.PriseMinutes + 1);
        Assert.True((await m.Prendre().ExecuterAsync("D-001", Assistant)).Accordee);
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Ouvrir().ExecuterAsync("D-001", null, Titulaire));
    }

    [Fact]
    public async Task Une_photo_effacee_ou_dont_la_cle_manque_ou_dont_l_enveloppe_est_refusee_ne_s_ouvre_pas()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        m.Magasin.Presentes.Clear();
        Assert.Equal(OuvrirOrdonnanceQarib.RefusCle, (await Assert.ThrowsAsync<RegleMetierException>(() => m.Ouvrir().ExecuterAsync("D-001", null, Titulaire))).Message);
        m.Magasin.Presentes.Add(CleId);
        var env = m.Depot.Lignes["D-001"].Enveloppe!;
        env[^1] ^= 1;   // enveloppe altérée après réception
        Assert.Equal(OuvrirOrdonnanceQarib.RefusEnveloppe, (await Assert.ThrowsAsync<RegleMetierException>(() => m.Ouvrir().ExecuterAsync("D-001", null, Titulaire))).Message);
        Assert.Empty(m.Depot.Ouvertures);   // rien n'a été rendu : rien n'est journalisé comme ouvert
        m.Depot.Lignes["D-001"].Enveloppe = null;
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Ouvrir().ExecuterAsync("D-001", null, Titulaire));
    }

    [Fact]
    public async Task Sans_le_droit_juger_rien_ne_se_prend_ni_ne_s_ouvre_ni_ne_se_juge()
    {
        var m = new Monde();
        m.Annoncer();
        await m.Releve().ExecuterAsync();
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Prendre().ExecuterAsync("D-001", Vendeur));
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Ouvrir().ExecuterAsync("D-001", null, Vendeur));
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Juger().ExecuterAsync("D-001", false, RegleQarib.MotifExpiree, null, false, Vendeur));
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Signaler().ExecuterAsync("D-001", "trafic", null, Vendeur));
        await Assert.ThrowsAsync<DroitRefuseException>(() => new ListerFileQarib(m.Depot, m.Droits).ExecuterAsync(null, new DemandePage(), Vendeur));
    }

    // ---------------------------------------------------------------- Contrôle psychotrope ou sensible (D6)

    [Fact]
    public async Task Le_controle_des_lignes_bascule_des_qu_un_produit_est_psychotrope_stupefiant_ou_sensible()
    {
        var m = new Monde();
        var c = new ControlerLignesQarib(m.Classes, m.Droits);
        Assert.False((await c.ExecuterAsync([new(1, 1, true), new(2, 2, true)], Titulaire)).Basculer);
        var x = await c.ExecuterAsync([new(1, 1, true), new(3, 1, true)], Titulaire);
        Assert.True(x.Basculer);
        Assert.Equal([3L], x.Sensibles.Select(p => p.Id));
        Assert.Equal([4L, 5L], (await c.ExecuterAsync([new(4, 1, true), new(5, 1, false)], Titulaire)).Sensibles.Select(p => p.Id));
        await Assert.ThrowsAsync<RegleMetierException>(() => c.ExecuterAsync([new(99, 1, true)], Titulaire));   // produit inconnu
        await Assert.ThrowsAsync<RegleMetierException>(() => c.ExecuterAsync([], Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => c.ExecuterAsync([new(1, 0, true)], Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => c.ExecuterAsync([new(1, 1, true), new(1, 2, true)], Titulaire));
    }

    // ---------------------------------------------------------------- Jugement

    [Fact]
    public async Task Un_jugement_conforme_envoie_les_lignes_au_central_puis_marque_la_demande()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        var r = await m.Juger().ExecuterAsync("D-001", true, null, [new(1, 2, true), new(2, 1, false)], false, Titulaire);
        Assert.Equal((ResultatJugementQarib.Ok, false, true), (r.Statut, r.PhotoEffacee, r.CentralPrevenu));
        var j = Assert.Single(m.Central.Jugements);
        Assert.Equal((RegleQarib.Conforme, 2), (j.Jugement, j.Lignes!.Count));
        // Le client HTTP du central a besoin de l'employé (jugement, prise) et du libellé de chaque produit (désignation des lignes)
        Assert.Equal(Titulaire, j.EmployeId);
        Assert.All(j.Lignes!, l => Assert.False(string.IsNullOrWhiteSpace(l.Libelle)));
        var l = m.Depot.Lignes["D-001"];
        Assert.Equal((RegleQarib.EtatConforme, true), (l.Etat, l.Enveloppe is not null));   // la photo reste jusqu'à l'échéance
        Assert.Contains("patient_jugement", m.Depot.Journal);
    }

    [Fact]
    public async Task Un_jugement_conforme_avec_un_produit_psychotrope_est_refuse_par_le_serveur()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() =>
            m.Juger().ExecuterAsync("D-001", true, null, [new(1, 1, true), new(3, 1, true)], false, Titulaire));
        Assert.Equal(JugerDemandeQarib.RefusBascule, ex.Message);
        Assert.Empty(m.Central.Jugements);
        Assert.NotNull(m.Depot.Lignes["D-001"].Enveloppe);
    }

    [Fact]
    public async Task Le_refus_psychotrope_exige_une_confirmation_puis_efface_la_photo_meme_si_le_central_est_injoignable()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => m.Juger().ExecuterAsync("D-001", false, RegleQarib.MotifPsychotrope, null, false, Titulaire));
        Assert.Equal(JugerDemandeQarib.RefusConfirmation, ex.Message);
        Assert.NotNull(m.Depot.Lignes["D-001"].Enveloppe);

        m.Central.Panne = new HttpRequestException("réseau coupé");
        var r = await m.Juger().ExecuterAsync("D-001", false, RegleQarib.MotifPsychotrope, null, true, Titulaire);
        Assert.Equal((ResultatJugementQarib.Ok, true, false), (r.Statut, r.PhotoEffacee, r.CentralPrevenu));   // photo effacée ici, central à prévenir
        var l = m.Depot.Lignes["D-001"];
        Assert.Null(l.Enveloppe);
        Assert.Equal((RegleQarib.EtatEffacee, RegleQarib.MotifPsychotrope), (l.Etat, l.Motif));
        Assert.Contains(m.Depot.Journal, e => e.Contains("compte=True") && !e.Contains("Fatima"));
    }

    [Fact]
    public async Task Le_refus_psychotrope_previent_le_central_quand_il_repond()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        var r = await m.Juger().ExecuterAsync("D-001", false, RegleQarib.MotifPsychotrope, null, true, Titulaire);
        Assert.True(r.CentralPrevenu);
        var j = Assert.Single(m.Central.Jugements);
        Assert.Equal((RegleQarib.NonConforme, RegleQarib.MotifPsychotrope), (j.Jugement, j.Motif));
        Assert.Equal(Titulaire, j.EmployeId);
    }

    // ---- Accusé d'effacement (lot E3) : l'officine efface, le central le sait ----

    [Fact]
    public async Task Le_refus_psychotrope_envoie_l_accuse_d_effacement_quand_le_central_repond()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        await m.Juger().ExecuterAsync("D-001", false, RegleQarib.MotifPsychotrope, null, true, Titulaire);
        Assert.Equal(["D-001"], m.Central.AccusesEffacement);
    }

    [Fact]
    public async Task Un_refus_ordinaire_et_un_signalement_envoient_aussi_l_accuse_apres_l_effacement()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync("D-001");
        await m.Juger().ExecuterAsync("D-001", false, RegleQarib.MotifExpiree, null, false, Titulaire);
        await m.RecevoirEtPrendreAsync("D-002");
        await m.Signaler().ExecuterAsync("D-002", "trafic", null, Titulaire);
        Assert.Equal(["D-001", "D-002"], m.Central.AccusesEffacement);
    }

    [Fact]
    public async Task Central_injoignable_au_refus_psychotrope_la_photo_est_effacee_et_l_accuse_part_a_la_releve_suivante()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        m.Central.Panne = new HttpRequestException("réseau coupé");
        await m.Juger().ExecuterAsync("D-001", false, RegleQarib.MotifPsychotrope, null, true, Titulaire);
        Assert.Empty(m.Central.AccusesEffacement);
        Assert.Null(m.Depot.Lignes["D-001"].Enveloppe);

        // Le central rend l'ordre d'effacement tant qu'il n'est pas accusé : c'est la file de rattrapage
        m.Central.Panne = null;
        m.Central.Ordres.Add("D-001");
        var r = await m.Releve().ExecuterAsync();
        Assert.Equal((1, (string?)null), (r.Effacees, r.Arret));
        Assert.Equal(["D-001"], m.Central.AccusesEffacement);
    }

    [Fact]
    public async Task Un_ordre_d_effacement_du_central_efface_la_photo_locale_puis_accuse()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        Assert.NotNull(m.Depot.Lignes["D-001"].Enveloppe);
        m.Central.Ordres.AddRange(["D-001", "D-inconnu", "pas un id;"]);
        var r = await m.Releve().ExecuterAsync();
        Assert.Equal(2, r.Effacees);   // l'identifiant mal formé est ignoré
        var l = m.Depot.Lignes["D-001"];
        Assert.Null(l.Enveloppe);
        Assert.Equal(RegleQarib.EtatEffacee, l.Etat);
        Assert.Equal(["D-001", "D-inconnu"], m.Central.AccusesEffacement);   // dossier inconnu ici : accusé quand même (rien à effacer, ordre à solder)
        Assert.Contains(SortesSignal.QaribFile, m.Signaux.Envoyes);
    }

    // ---- Script 221 : refus resté en cours (API arrêtée après l'accord du central), enregistré par la relève à l'ordre d'effacement ----

    private sealed class RefusRetenus : IRefusReceptionQaribDepot
    {
        public Dictionary<string, RefusConfirmeQarib> Retenus { get; } = [];
        public List<(string Dossier, JournalDansTransaction Journal)> Confirmes { get; } = [];
        public bool Panne { get; set; }
        public Task<RefusConfirmeQarib?> ConfirmerRetenuAsync(string dossierId, Func<string, string?, JournalDansTransaction> journal, CancellationToken ct = default)
        {
            if (Panne) throw new InvalidOperationException("base indisponible");
            if (!Retenus.Remove(dossierId, out var r)) return Task.FromResult<RefusConfirmeQarib?>(null);
            Confirmes.Add((dossierId, journal("surcharge", "POSTE1")));
            return Task.FromResult<RefusConfirmeQarib?>(r);
        }
        public Task<(string Employe, int Jour, int Semaine, bool Effacee)> EnregistrerAsync(string dossierId, long u, string? poste, string motif, string? commentaire, JournalDansTransaction journal, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> RetenirPourRefusAsync(string dossierId, long u, string motif, string? commentaire, string? poste, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RendreApresRefusAsync(string dossierId, long u, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<(string Employe, int Jour, int Semaine)> CompterAsync(long u, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SuiviRefusQarib>> SuiviAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Page<RefusReceptionQarib>> ListerAsync(DemandePage page, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class AlertesSeuilRefus : Notifications.IAlertesTitulaire
    {
        public List<(string Employe, int Refus, int Seuil, string Periode)> Refus { get; } = [];
        public Task RefusQaribAsync(string employe, int refus, int seuil, string periode, CancellationToken ct = default)
        {
            Refus.Add((employe, refus, seuil, periode));
            return Task.CompletedTask;
        }
        public Task EcartCaisseAsync(string e, string p, decimal ec, decimal s, CancellationToken ct = default, bool r = false) => throw new NotSupportedException();
        public Task LotBloqueAsync(string p, string n, int s, int v, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SauvegardeEnEchecAsync(bool d, string x, CancellationToken ct = default) => throw new NotSupportedException();
        public Task EcartsInventaireAsync(string r, int l, int b, decimal v, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AnnulationsAsync(string p, int a, int s, CancellationToken ct = default) => throw new NotSupportedException();
        public Task LotDelaisseAsync(string m, bool u, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SurveillanceAsync(string m, bool u, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static ReleverQarib ReleveAvecRefus(Monde m, RefusRetenus refus, AlertesSeuilRefus alertes, JournalEspion journal)
    {
        var sessions = RefusReceptionQaribTests.Proxy.Creer<ISessionsCaisse>((x, _) => x.Name == nameof(ISessionsCaisse.ParametresAsync)
            ? Task.FromResult(new ParametresCaisse(false, 0, 0, 0) { SeuilRefusQaribJour = 2, SeuilRefusQaribSemaine = 5 })
            : throw new NotSupportedException(x.Name));
        return new ReleverQarib(m.Depot, m.Magasin, m.Sync, m.Certificat, m.Central, m.Horloge, m.Signaux, journal, refus, sessions, alertes);
    }

    [Fact]
    public async Task Un_ordre_d_effacement_sur_une_ordonnance_retenue_pour_refus_enregistre_le_refus_et_alerte_au_seuil()
    {
        var m = new Monde();
        var (refus, alertes, journal) = (new RefusRetenus(), new AlertesSeuilRefus(), new JournalEspion());
        // Troisième refus du jour de l'employé (seuil 2) : l'alerte part comme pour un refus enregistré tout de suite
        refus.Retenus["D-001"] = new RefusConfirmeQarib(Titulaire, "Titulaire Essai", 3, 3);
        m.Central.Ordres.AddRange(["D-001", "D-002"]);
        var r = await ReleveAvecRefus(m, refus, alertes, journal).ExecuterAsync();
        Assert.Equal(2, r.Effacees);
        var c = Assert.Single(refus.Confirmes);
        Assert.Equal("D-001", c.Dossier);
        // Même action de journal que le refus direct, marquée « relève », avec la raison et le poste gardés
        Assert.Equal(DeclinerDemandeQarib.Action, c.Journal.Action);
        Assert.Equal(("surcharge", "POSTE1", "releve"), (c.Journal.Details["motif"], c.Journal.Details["poste"], c.Journal.Details["enregistre_par"]));
        Assert.Equal(("Titulaire Essai", 3, 2, "aujourd’hui"), Assert.Single(alertes.Refus));
        // L'ordre est soldé pour les deux dossiers, retenu pour refus ou non
        Assert.Equal(["D-001", "D-002"], m.Central.AccusesEffacement);
    }

    [Fact]
    public async Task Refus_retenu_impossible_a_enregistrer_la_photo_est_quand_meme_effacee_et_l_echec_journalise()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        var (refus, alertes, journal) = (new RefusRetenus { Panne = true }, new AlertesSeuilRefus(), new JournalEspion());
        m.Central.Ordres.Add("D-001");
        var r = await ReleveAvecRefus(m, refus, alertes, journal).ExecuterAsync();
        Assert.Equal(1, r.Effacees);
        Assert.Null(m.Depot.Lignes["D-001"].Enveloppe);
        Assert.Contains(DeclinerDemandeQarib.ActionNonEnregistre, journal.Actions);
        Assert.Equal(["D-001"], m.Central.AccusesEffacement);
        Assert.Empty(alertes.Refus);
    }

    [Fact]
    public async Task Central_injoignable_pendant_les_ordres_d_effacement_la_releve_s_arrete_sans_rien_perdre()
    {
        var m = new Monde();
        m.Annoncer();
        m.Central.Ordres.Add("D-001");
        m.Central.Panne = new HttpRequestException("réseau");
        var r = await m.Releve().ExecuterAsync();
        Assert.Equal((0, 0, CentralVitrine.Injoignable, 0), (r.Recues, r.Refusees, r.Arret, r.Effacees));
        Assert.Empty(m.Central.AccusesEffacement);
        Assert.Empty(m.Depot.Lignes);   // rien de rangé non plus : tout reprendra à la relève suivante
    }

    [Fact]
    public async Task Les_ordres_d_effacement_sont_traites_meme_sans_nouvelle_demande()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        m.Central.Annoncees.Clear();
        m.Central.Ordres.Add("D-001");
        var r = await m.Releve().ExecuterAsync();
        Assert.Equal((0, 1), (r.Recues, r.Effacees));
    }

    [Fact]
    public async Task Un_autre_refus_attend_le_central_et_ne_change_rien_ici_s_il_ne_repond_pas()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        m.Central.Panne = new HttpRequestException("réseau");
        var r = await m.Juger().ExecuterAsync("D-001", false, RegleQarib.MotifExpiree, null, false, Titulaire);
        Assert.Equal((ResultatJugementQarib.CentralIndisponible, false), (r.Statut, r.PhotoEffacee));
        Assert.NotNull(m.Depot.Lignes["D-001"].Enveloppe);
        m.Central.Panne = null;
        r = await m.Juger().ExecuterAsync("D-001", false, RegleQarib.MotifExpiree, null, false, Titulaire);
        Assert.True(r.PhotoEffacee);
        Assert.Null(m.Depot.Lignes["D-001"].Enveloppe);
    }

    [Fact]
    public async Task Le_jugement_exige_la_prise_un_motif_connu_et_une_demande_existante()
    {
        var m = new Monde();
        m.Annoncer();
        await m.Releve().ExecuterAsync();
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Juger().ExecuterAsync("D-001", false, RegleQarib.MotifExpiree, null, false, Titulaire));   // pas prise
        await m.Prendre().ExecuterAsync("D-001", Titulaire);
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Juger().ExecuterAsync("D-001", false, "autre", null, false, Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Juger().ExecuterAsync("D-001", false, null, null, false, Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Juger().ExecuterAsync("inconnu", false, RegleQarib.MotifExpiree, null, false, Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Juger().ExecuterAsync("a b;", false, RegleQarib.MotifExpiree, null, false, Titulaire));
    }

    // ---------------------------------------------------------------- Signalement

    [Fact]
    public async Task Un_signalement_previent_le_central_puis_efface_la_photo_sans_garder_le_commentaire_au_journal()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        var r = await m.Signaler().ExecuterAsync("D-001", "falsification", "  Ordonnance retouchée  ", Titulaire);
        Assert.Equal((ResultatJugementQarib.Ok, true), (r.Statut, r.PhotoEffacee));
        Assert.Equal([("D-001", "falsification", (string?)"Ordonnance retouchée")], m.Central.Signalements);
        Assert.Null(m.Depot.Lignes["D-001"].Enveloppe);
        Assert.Equal(RegleQarib.MotifFalsification, m.Depot.Lignes["D-001"].Motif);
        Assert.DoesNotContain(m.Depot.Journal, e => e.Contains("retouchée"));
        Assert.Contains(m.Depot.Journal, e => e.Contains("commentaire_longueur=20"));
    }

    [Fact]
    public async Task Un_signalement_controle_son_motif_son_commentaire_et_attend_le_central()
    {
        var m = new Monde();
        await m.RecevoirEtPrendreAsync();
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Signaler().ExecuterAsync("D-001", "inconnu", null, Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Signaler().ExecuterAsync("D-001", "trafic", new string('x', 501), Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Signaler().ExecuterAsync("D-001", "trafic", "<b>x</b>", Titulaire));
        m.Central.Panne = new HttpRequestException("réseau");
        var r = await m.Signaler().ExecuterAsync("D-001", "trafic", null, Titulaire);
        Assert.Equal(ResultatJugementQarib.CentralIndisponible, r.Statut);
        Assert.NotNull(m.Depot.Lignes["D-001"].Enveloppe);   // rien n'a changé
    }

    // ---------------------------------------------------------------- Réglage, accord, clé

    [Fact]
    public async Task Le_reglage_est_au_titulaire_seul_dans_ses_bornes_et_sans_activation_sans_accord_ni_cle()
    {
        var m = new Monde();
        var cas = new EnregistrerReglageQarib(m.Depot, m.Droits);
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(true, 1440, null, Assistant));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(true, 60, null, Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(true, 1440, 1000, Titulaire));
        await cas.ExecuterAsync(true, 2880, 5, Titulaire);
        Assert.Equal((true, 2880, 5), (m.Depot.Reglage.Active, m.Depot.Reglage.DelaiRetraitMinutes, m.Depot.Reglage.ReserveBoites));

        var sansAccord = new Monde();
        sansAccord.Depot.Reglage = ReglageQarib.Vide;
        var casSansAccord = new EnregistrerReglageQarib(sansAccord.Depot, sansAccord.Droits);
        Assert.Equal(EnregistrerReglageQarib.RefusSansAccord, (await Assert.ThrowsAsync<RegleMetierException>(() => casSansAccord.ExecuterAsync(true, 1440, null, Titulaire))).Message);
        var sansCle = new Monde();
        sansCle.Depot.Cles.Clear();
        var casSansCle = new EnregistrerReglageQarib(sansCle.Depot, sansCle.Droits);
        Assert.Equal(EnregistrerReglageQarib.RefusSansCle, (await Assert.ThrowsAsync<RegleMetierException>(() => casSansCle.ExecuterAsync(true, 1440, null, Titulaire))).Message);
        await casSansAccord.ExecuterAsync(false, 1440, null, Titulaire);   // l'éteindre reste permis
    }

    [Fact]
    public async Task L_accord_exige_le_titulaire_le_mot_de_passe_la_cle_et_la_charte_courante()
    {
        var m = new Monde();
        m.Depot.Reglage = ReglageQarib.Vide;
        var cas = new DonnerAccordQarib(m.Depot, m.Sync, m.Certificat, m.Central, m.Droits, m.Verif(), m.Horloge);
        var emp = new string('c', 64);
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(3, emp, null, "bon", Assistant));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(3, "pas-une-empreinte", null, "bon", Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(0, emp, null, "bon", Titulaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(3, emp, null, "faux", Titulaire));   // mot de passe
        Assert.False(m.Depot.Reglage.Accord);
        Assert.Equal(ResultatAccordQarib.VersionDepassee, (await cas.ExecuterAsync(2, emp, null, "bon", Titulaire)).Statut);   // la charte a changé
        Assert.False(m.Depot.Reglage.Accord);
        Assert.Equal(ResultatAccordQarib.Ok, (await cas.ExecuterAsync(3, emp, "fr", "bon", Titulaire)).Statut);
        Assert.Equal((true, 3), (m.Depot.Reglage.Accord, m.Depot.Reglage.CharteVersion));
        Assert.Contains("patient_accord", m.Depot.Journal);

        var sansCle = new Monde();
        sansCle.Depot.Cles.Clear();
        var casSansCle = new DonnerAccordQarib(sansCle.Depot, sansCle.Sync, sansCle.Certificat, sansCle.Central, sansCle.Droits, sansCle.Verif(), sansCle.Horloge);
        await Assert.ThrowsAsync<RegleMetierException>(() => casSansCle.ExecuterAsync(3, emp, null, "bon", Titulaire));
        var horsLigne = new Monde(synchro: false);
        var casHorsLigne = new DonnerAccordQarib(horsLigne.Depot, horsLigne.Sync, horsLigne.Certificat, horsLigne.Central, horsLigne.Droits, horsLigne.Verif(), horsLigne.Horloge);
        Assert.Equal(ResultatAccordQarib.Indisponible, (await casHorsLigne.ExecuterAsync(3, emp, null, "bon", Titulaire)).Statut);
    }

    [Fact]
    public async Task Le_retrait_de_l_accord_coupe_l_interrupteur_et_exige_le_mot_de_passe()
    {
        var m = new Monde();
        var cas = new RetirerAccordQarib(m.Depot, m.Droits, m.Verif());
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync("bon", Assistant));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync("faux", Titulaire));
        Assert.True(m.Depot.Reglage.Accord);
        await cas.ExecuterAsync("bon", Titulaire);
        Assert.Equal((false, false), (m.Depot.Reglage.Accord, m.Depot.Reglage.Active));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync("bon", Titulaire));   // déjà retiré
    }

    [Fact]
    public async Task La_generation_de_cle_retire_l_ancienne_en_service_et_ne_rend_que_la_cle_publique()
    {
        var m = new Monde();
        var cas = new GenererCleQarib(m.Depot, m.Magasin, m.Droits, m.Verif());
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync("bon", Assistant));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync("faux", Titulaire));
        var nouvelle = await cas.ExecuterAsync("bon", Titulaire);
        Assert.Equal(87, nouvelle.ClePublique.Length);
        Assert.Equal(16, nouvelle.CleId.Length);
        Assert.True(m.Magasin.Existe(nouvelle.CleId));
        Assert.Equal(nouvelle.CleId, (await m.Depot.LireCleEnServiceAsync())!.CleId);
        Assert.Equal(1, m.Depot.Cles.Count(c => c.RetireeLeUtc is null));
        Assert.Contains("patient_cle", m.Depot.Journal);
    }

    // ---------------------------------------------------------------- Entretien

    [Fact]
    public async Task L_entretien_efface_les_photos_echues_et_retire_la_cle_privee_d_une_cle_retiree_sans_enveloppe()
    {
        var m = new Monde();
        m.Annoncer("D-A");
        await m.Releve().ExecuterAsync();
        m.Depot.Cles[0] = m.Depot.Cles[0] with { RetireeLeUtc = Maintenant };   // la clé des vecteurs est retirée
        var entretien = new EntretenirQarib(m.Depot, m.Magasin, m.Horloge, m.Signaux);
        Assert.Equal(0, await entretien.ExecuterAsync());
        Assert.Empty(m.Magasin.Supprimees);                                      // une enveloppe est encore gardée avec cette clé
        m.Horloge.MaintenantUtc = Maintenant.AddDays(3);                          // échéance dépassée
        Assert.Equal(1, await entretien.ExecuterAsync());
        Assert.Null(m.Depot.Lignes["D-A"].Enveloppe);
        Assert.Equal([CleId], m.Magasin.Supprimees);                              // plus aucune enveloppe : la clé privée disparaît du serveur
        Assert.Equal(2, m.Signaux.Envoyes.Count);
    }

    [Fact]
    public async Task L_entretien_inscrit_au_carnet_la_suppression_des_lignes_effacees_depuis_30_jours()
    {
        // Script 253 (E6) : la suppression des lignes est inscrite (« purge_conservation », nombre seulement), comme l'effacement des photos
        var m = new Monde();
        var journal = new JournalEspion();
        m.Depot.LignesPurgees = 4;
        var entretien = new EntretenirQarib(m.Depot, m.Magasin, m.Horloge, m.Signaux, journal);
        await entretien.ExecuterAsync();
        Assert.Equal(["purge_conservation"], journal.Actions);
        m.Depot.LignesPurgees = 0;
        await entretien.ExecuterAsync();
        Assert.Single(journal.Actions);                                           // rien supprimé : rien d'inscrit
    }

    // ---------------------------------------------------------------- Filet des refus interrompus (retenue de refus de 10 minutes)

    /// <summary>Une ordonnance reçue puis retenue pour un refus (état « à juger » + prise) par <paramref name="employe"/>, jusqu'à <paramref name="jusqua"/>.</summary>
    private static async Task<Monde> RetenuePourRefusAsync(DateTime jusqua, long employe = Assistant)
    {
        var m = new Monde();
        m.Annoncer();
        await m.Releve().ExecuterAsync();
        m.Depot.Lignes["D-001"].PrisPar = employe;
        m.Depot.Lignes["D-001"].PriseJusqua = jusqua;
        m.Signaux.Envoyes.Clear();
        return m;
    }

    private static LibererRefusInterrompusQarib Filet(Monde m, AlertesRefusInterrompu alertes) => new(m.Depot, m.Horloge, alertes, m.Signaux);

    [Fact]
    public async Task Retenue_de_refus_echuee_l_ordonnance_est_remise_a_juger_journalisee_signalee_et_le_titulaire_alerte()
    {
        var m = await RetenuePourRefusAsync(Maintenant.AddMinutes(10));
        m.Horloge.MaintenantUtc = Maintenant.AddMinutes(10).AddSeconds(1);
        var alertes = new AlertesRefusInterrompu();
        Assert.Equal(1, await Filet(m, alertes).ExecuterAsync());
        var l = m.Depot.Lignes["D-001"];
        Assert.Equal((RegleQarib.EtatAJuger, (long?)null, (DateTime?)null), (l.Etat, l.PrisPar, l.PriseJusqua));
        Assert.Equal(LibererRefusInterrompusQarib.Action + ":" + Assistant + ":D-001", Assert.Single(m.Depot.Journal.Where(j => j.StartsWith(LibererRefusInterrompusQarib.Action))));
        Assert.Equal([SortesSignal.QaribFile], m.Signaux.Envoyes);
        Assert.Equal([1], alertes.Appels);
        // Passage suivant : plus rien à libérer, aucune seconde alerte
        Assert.Equal(0, await Filet(m, alertes).ExecuterAsync());
        Assert.Equal(1, alertes.Interrompus);
    }

    [Fact]
    public async Task Plusieurs_refus_interrompus_au_meme_passage_une_seule_alerte_avec_le_nombre()
    {
        var m = await RetenuePourRefusAsync(Maintenant.AddMinutes(10));
        m.Annoncer("D-002");
        await m.Releve().ExecuterAsync();
        m.Depot.Lignes["D-002"].PrisPar = Titulaire;
        m.Depot.Lignes["D-002"].PriseJusqua = Maintenant.AddMinutes(9);
        m.Horloge.MaintenantUtc = Maintenant.AddMinutes(11);
        m.Signaux.Envoyes.Clear();
        var alertes = new AlertesRefusInterrompu();
        Assert.Equal(2, await Filet(m, alertes).ExecuterAsync());
        Assert.Equal([2], alertes.Appels);
        Assert.Equal(2, m.Depot.Journal.Count(j => j.StartsWith(LibererRefusInterrompusQarib.Action)));
        Assert.Equal([SortesSignal.QaribFile], m.Signaux.Envoyes);
    }

    [Theory]
    [InlineData(1, "Refus Tracodex Qarib interrompu : 1 ordonnance remise à juger")]
    [InlineData(3, "Refus Tracodex Qarib interrompu : 3 ordonnances remises à juger")]
    public async Task Le_texte_de_l_alerte_donne_le_nombre_au_singulier_ou_au_pluriel(int n, string attendu)
    {
        var alertes = new AlertesTexte();
        await ((Notifications.IAlertesTitulaire)alertes).RefusQaribInterrompuAsync(n);
        Assert.Equal(attendu, alertes.Message);
    }

    private sealed class AlertesTexte : Notifications.IAlertesTitulaire
    {
        public string? Message { get; private set; }
        public Task SecuriteAsync(string message, bool urgent, CancellationToken ct = default) { Message = message; return Task.CompletedTask; }
        public Task EcartCaisseAsync(string e, string p, decimal ec, decimal s, CancellationToken ct = default, bool r = false) => throw new NotSupportedException();
        public Task LotBloqueAsync(string p, string n, int s, int v, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SauvegardeEnEchecAsync(bool d, string x, CancellationToken ct = default) => throw new NotSupportedException();
        public Task EcartsInventaireAsync(string r, int l, int b, decimal v, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AnnulationsAsync(string p, int a, int s, CancellationToken ct = default) => throw new NotSupportedException();
        public Task LotDelaisseAsync(string m, bool u, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SurveillanceAsync(string m, bool u, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Rien_d_echu_aucune_alerte_aucun_signal_aucun_journal()
    {
        var m = await RetenuePourRefusAsync(Maintenant.AddMinutes(10));
        var alertes = new AlertesRefusInterrompu();
        Assert.Equal(0, await Filet(m, alertes).ExecuterAsync());
        Assert.Equal(Assistant, m.Depot.Lignes["D-001"].PrisPar);
        Assert.Equal(0, alertes.Interrompus);
        Assert.Empty(m.Depot.Journal);
        Assert.Empty(m.Signaux.Envoyes);
    }

    [Fact]
    public async Task Une_prise_ordinaire_echue_n_est_pas_un_refus_interrompu()
    {
        var m = await RetenuePourRefusAsync(Maintenant.AddMinutes(15));
        m.Depot.Lignes["D-001"].Etat = RegleQarib.EtatPrise;
        m.Horloge.MaintenantUtc = Maintenant.AddMinutes(20);
        var alertes = new AlertesRefusInterrompu();
        Assert.Equal(0, await Filet(m, alertes).ExecuterAsync());
        Assert.Equal(Assistant, m.Depot.Lignes["D-001"].PrisPar);
        Assert.Equal(0, alertes.Interrompus);
    }

    [Fact]
    public async Task Alerte_impossible_l_ordonnance_est_quand_meme_remise_a_juger()
    {
        var m = await RetenuePourRefusAsync(Maintenant.AddMinutes(10));
        m.Horloge.MaintenantUtc = Maintenant.AddMinutes(11);
        var alertes = new AlertesRefusInterrompu { Panne = true };
        Assert.Equal(1, await Filet(m, alertes).ExecuterAsync());
        Assert.Null(m.Depot.Lignes["D-001"].PrisPar);
        Assert.Equal([SortesSignal.QaribFile], m.Signaux.Envoyes);
    }

    [Fact]
    public async Task Retenue_d_un_collegue_non_echue_ouvrir_juger_signaler_et_prendre_sont_refuses()
    {
        var m = await RetenuePourRefusAsync(Maintenant.AddMinutes(10), Assistant);
        m.Horloge.MaintenantUtc = Maintenant.AddMinutes(5);
        var message = PrendreDemandeQarib.RefusDeclinaisonEnCours;
        Assert.Equal(message, (await Assert.ThrowsAsync<RegleMetierException>(() => m.Ouvrir().ExecuterAsync("D-001", null, Titulaire))).Message);
        Assert.Equal(message, (await Assert.ThrowsAsync<RegleMetierException>(() => m.Juger().ExecuterAsync("D-001", false, "illisible", null, true, Titulaire))).Message);
        Assert.Equal(message, (await Assert.ThrowsAsync<RegleMetierException>(() => m.Signaler().ExecuterAsync("D-001", "trafic", null, Titulaire))).Message);
        Assert.False((await m.Prendre().ExecuterAsync("D-001", Titulaire)).Accordee);
        Assert.Equal(Assistant, m.Depot.Lignes["D-001"].PrisPar);
        // Une fois la retenue échue et libérée par le filet, le collègue peut de nouveau prendre l'ordonnance
        m.Horloge.MaintenantUtc = Maintenant.AddMinutes(11);
        await Filet(m, new AlertesRefusInterrompu()).ExecuterAsync();
        Assert.True((await m.Prendre().ExecuterAsync("D-001", Titulaire)).Accordee);
    }

    [Fact]
    public void Le_signal_de_la_file_est_une_sorte_reconnue_du_flux_des_postes()
    {
        Assert.Contains(SortesSignal.QaribFile, SortesSignal.Toutes);
        var diffuseur = new DiffuseurCaisse();
        var a = diffuseur.Abonner("POSTE1")!;
        diffuseur.Signaler(SortesSignal.QaribFile);
        Assert.True(a.Lecteur.TryRead(out var s));
        Assert.Equal("qarib_file", s!.Sorte);
    }
}
