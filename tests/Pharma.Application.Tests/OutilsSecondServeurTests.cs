using System.Security.Cryptography.X509Certificates;
using System.Text;
using Pharma.Outils;

namespace Pharma.Application.Tests;

/// <summary>
/// Commandes de l'outil pour les certificats HTTPS et le 2e serveur (certificat_https, preparer-principal, ouvrir-port-base, initialiser-second-serveur,
/// basculer-second-serveur, remettre-en-second, verifier-second-serveur, partager-ged, copier-ged, autoriser-lecture-copie-ged) : décisions, ordre des
/// opérations, refus, simulations. Tous les appels externes (psql, pg_basebackup, sc.exe, icacls, robocopy), le pare-feu, le planificateur, les comptes,
/// les partages et le magasin de certificats sont SIMULÉS : aucune base, aucun service, aucun certificat, aucune règle de pare-feu ni aucun partage réels.
/// Seule exception : copier-ged lance le vrai robocopy entre deux dossiers jetables (Windows).
/// </summary>
public sealed class OutilsSecondServeurTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "outils2_" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Debut = new(2026, 11, 29, 20, 30, 15);

    public OutilsSecondServeurTests() => Directory.CreateDirectory(_tmp);

    public void Dispose()
    {
        try { Directory.Delete(_tmp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- Doublures ----------------------------------------------------------------------------------------------------

    private sealed class SortieSimulee : ISortieOutil
    {
        public List<string> Lignes { get; } = [];
        public List<string> Erreurs { get; } = [];
        public void EcrireLigne(string texte = "", CouleurSortie couleur = CouleurSortie.Aucune) => Lignes.Add(texte);
        public void EcrireErreur(string texte) => Erreurs.Add(texte);
        public string Tout => string.Join("\n", Lignes.Concat(Erreurs));
    }

    private sealed class ServiceSimule(string etat, string mode, string chemin, string compte)
    {
        public string Etat { get; set; } = etat;
        public string Mode { get; set; } = mode;
        public string Chemin { get; } = chemin;
        public string Compte { get; } = compte;
    }

    /// <summary>Programmes externes simulés : psql (réponses par morceau de SQL), sc.exe (services), pg_basebackup, robocopy réel facultatif.</summary>
    private sealed class LanceurSimule : ILanceurProcessus
    {
        public List<DemandeProcessus> Appels { get; } = [];
        public List<string> Requetes { get; } = [];
        public Dictionary<string, ServiceSimule> Services { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Morceau de SQL → sortie de psql (premier qui correspond).</summary>
        public List<(string Morceau, string Sortie)> Reponses { get; } = [];
        public Func<DemandeProcessus, ResultatProcessus?>? Autre { get; set; }
        public bool RobocopieReel { get; set; }
        public int CodePsql { get; set; }
        public string ErreurPsql { get; set; } = "";

        public async Task<ResultatProcessus> LancerAsync(DemandeProcessus demande, CancellationToken ct)
        {
            Appels.Add(demande);
            var exe = Path.GetFileName(demande.Executable).ToLowerInvariant();
            if (Autre?.Invoke(demande) is { } surcharge) return surcharge;
            if (exe == "psql.exe")
            {
                var sql = demande.Entree ?? (demande.Arguments.Contains("-c") ? demande.Arguments[demande.Arguments.ToList().IndexOf("-c") + 1] : "");
                Requetes.Add(sql);
                if (CodePsql != 0) return new ResultatProcessus(CodePsql, [], [ErreurPsql]);
                foreach (var (morceau, sortie) in Reponses)
                    if (sql.Contains(morceau, StringComparison.Ordinal)) return new ResultatProcessus(0, sortie.Split('\n'), []);
                return new ResultatProcessus(0, [], []);
            }
            if (exe == "sc.exe") return Sc(demande.Arguments);
            if (exe == "robocopy.exe" && RobocopieReel)
            {
                var info = new System.Diagnostics.ProcessStartInfo(demande.Executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var a in demande.Arguments) info.ArgumentList.Add(a);
                using var p = System.Diagnostics.Process.Start(info)!;
                await p.StandardOutput.ReadToEndAsync(ct);
                await p.WaitForExitAsync(ct);
                return new ResultatProcessus(p.ExitCode, [], []);
            }
            return new ResultatProcessus(0, [], []);
        }

        private ResultatProcessus Sc(IReadOnlyList<string> a)
        {
            var verbe = a[0];
            if (verbe == "query" && a.Count > 2)
                return new ResultatProcessus(0, Services.Keys.Select(n => $"SERVICE_NAME: {n}\nDISPLAY_NAME: {n}\n").ToList(), []);
            var nom = a.Count > 1 ? a[1] : "";
            if (!Services.TryGetValue(nom, out var s)) return new ResultatProcessus(1060, ["[SC] OpenService : échec 1060"], []);
            switch (verbe)
            {
                case "query": return new ResultatProcessus(0, [$"        STATE              : {(s.Etat == "Running" ? "4  RUNNING" : "1  STOPPED")}"], []);
                case "qc":
                    return new ResultatProcessus(0, [$"        START_TYPE         : {(s.Mode == "Auto" ? "2   AUTO_START" : "3   DEMAND_START")}",
                        $"        BINARY_PATH_NAME   : {s.Chemin}", $"        SERVICE_START_NAME : {s.Compte}"], []);
                case "stop": s.Etat = "Stopped"; return new ResultatProcessus(0, [], []);
                case "start": s.Etat = "Running"; return new ResultatProcessus(0, [], []);
                case "config": if (a.Count > 3 && a[2] == "start=" && a[3] == "auto") s.Mode = "Auto"; return new ResultatProcessus(0, [], []);
                default: return new ResultatProcessus(0, [], []);
            }
        }

        public IEnumerable<DemandeProcessus> De(string exe) => Appels.Where(a => Path.GetFileName(a.Executable).Equals(exe, StringComparison.OrdinalIgnoreCase));
        public IEnumerable<DemandeProcessus> Sc(string verbe) => De("sc.exe").Where(a => a.Arguments[0] == verbe);
        public string Resume(DemandeProcessus a) => Path.GetFileName(a.Executable) + " " + string.Join(' ', a.Arguments);
        public int Index(string morceau) => Appels.FindIndex(a => Resume(a).Contains(morceau, StringComparison.Ordinal));
    }

    private sealed class SystemeSimule(string racine) : ISysteme
    {
        public bool Admin { get; set; } = true;
        public DateTime Heure { get; set; } = Debut;
        public Dictionary<string, string?> Env { get; } = new() { ["COMPUTERNAME"] = "SERVEUR1" };
        public Dictionary<string, string?> Machine { get; } = new();
        public List<string> Adresses { get; } = ["192.168.1.21"];
        public DateTime Maintenant() => Heure;
        public bool EstAdministrateur() => Admin;
        public string? Variable(string nom) => Env.GetValueOrDefault(nom);
        public string? VariableMachine(string nom) => Machine.GetValueOrDefault(nom);
        public void PoserVariableMachine(string nom, string? valeur) => Machine[nom] = valeur;
        public string DossierSysteme => Path.Combine(racine, "Windows", "System32");
        public string DossierLogs => Path.Combine(racine, "Logs");
        public string DossierProgramData => Path.Combine(racine, "ProgramData");
        public string DossierAppData => Path.Combine(racine, "AppData");
        public string DossierProgramFiles => Path.Combine(racine, "Program Files");
        public Task AttendreAsync(TimeSpan duree, CancellationToken ct) => Task.CompletedTask;
        public Task<int?> CodeHttpAsync(string url, TimeSpan delai, CancellationToken ct) => Task.FromResult<int?>(200);
        public IReadOnlyList<string> AdressesIPv4() => Adresses;
    }

    private sealed class SaisieSimulee : ISaisieOutil
    {
        public Queue<string> Secrets { get; } = new();
        public string Texte { get; set; } = "OUI";
        public bool Reponse { get; set; } = true;
        public List<string> Invites { get; } = [];
        public string DemanderSecret(string invite) { Invites.Add(invite); return Secrets.Count > 0 ? Secrets.Dequeue() : "secret-d-essai-0123456789"; }
        public string DemanderTexte(string invite) { Invites.Add(invite); return Texte; }
        public bool Confirmer(string question) => Reponse;
    }

    private sealed class JournalSimule : IJournalOutil
    {
        public void Ecrire(string commande, string niveau, string message) { }
        public void EcrireControle(string message) { }
    }

    private sealed class PlateformeSimulee : IPlateforme
    {
        public HashSet<string> Ouverts { get; } = [];
        public Dictionary<string, string?> Roles { get; } = new();
        public List<string> ImprimantesDeclarees { get; } = [];
        public Task<bool> PortOuvertAsync(string hote, int port, TimeSpan delai, CancellationToken ct) => Task.FromResult(Ouverts.Contains($"{hote}:{port}"));
        public Task<string?> RoleApiAsync(string url, TimeSpan delai, CancellationToken ct) => Task.FromResult(Roles.GetValueOrDefault(url));
        public IReadOnlyList<string> Imprimantes() => ImprimantesDeclarees;
    }

    private sealed class PareFeuSimule : IPareFeu
    {
        public List<ReglePareFeu> Existantes { get; } = [];
        public List<string> Journal { get; } = [];
        public List<(string Nom, int Port, string? Adresse)> Ajoutees { get; } = [];
        public IReadOnlyList<ReglePareFeu> Regles() => [.. Existantes];
        public void Supprimer(string nom) { Journal.Add("supprimer " + nom); Existantes.RemoveAll(r => r.Nom.Equals(nom, StringComparison.OrdinalIgnoreCase)); }
        public void AjouterEntrante(string nom, int port, string? adresseDistante, string description)
        {
            Journal.Add("ajouter " + nom);
            Ajoutees.Add((nom, port, adresseDistante));
            Existantes.Add(new ReglePareFeu(nom, true, true, true, "TCP", [port.ToString()], [adresseDistante ?? "Any"]));
        }
    }

    private sealed class PlanificateurSimule : IPlanificateur
    {
        public Dictionary<string, (TachePlanifiee Tache, string MotDePasse)> Taches { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool Existe(string nom) => Taches.ContainsKey(nom);
        public void Creer(TachePlanifiee tache, string motDePasse) => Taches[tache.Nom] = (tache, motDePasse);
        public void Supprimer(string nom) => Taches.Remove(nom);
    }

    private sealed class ComptesSimules : IComptesLocaux
    {
        public Dictionary<string, string> Crees { get; } = new();
        public HashSet<string> Existants { get; } = [];
        public bool Existe(string nom) => Existants.Contains(nom) || Crees.ContainsKey(nom);
        public void Creer(string nom, string motDePasse, string description) => Crees[nom] = motDePasse;
    }

    private sealed class PartagesSimules : IPartagesSmb
    {
        public Dictionary<string, string> Existants { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Journal { get; } = [];
        public List<AccesPartage> AccesDonnes { get; } = [];
        public string? Chemin(string nom) => Existants.GetValueOrDefault(nom);
        public void Supprimer(string nom) { Journal.Add("supprimer " + nom); Existants.Remove(nom); }
        public void CreerLectureSeule(string nom, string chemin, string compte, string description)
        {
            Journal.Add($"creer {nom} {chemin} {compte}");
            Existants[nom] = chemin;
            if (AccesDonnes.Count == 0) AccesDonnes.Add(new AccesPartage("SERVEUR1\\" + compte, "Read"));
        }
        public IReadOnlyList<AccesPartage> Acces(string nom) => AccesDonnes;
    }

    /// <summary>Magasin de certificats en mémoire : jamais le magasin Windows.</summary>
    private sealed class MagasinSimule : IMagasinCertificats
    {
        public List<X509Certificate2> My { get; } = [];
        public List<X509Certificate2> Root { get; } = [];
        public List<string> Retires { get; } = [];
        public IReadOnlyList<X509Certificate2> Lister(string magasin, string emplacement) => magasin == "Root" ? [.. Root] : [.. My];
        public X509Certificate2 Ajouter(byte[] pfx, string phrase, string emplacement, string? nomConvivial)
        {
            var certificat = X509CertificateLoader.LoadPkcs12(pfx, phrase, X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
            if (nomConvivial is not null && OperatingSystem.IsWindows()) certificat.FriendlyName = nomConvivial;
            My.Add(certificat);
            return certificat;
        }
        public void Retirer(string empreinte, string magasin, string emplacement) { Retires.Add(empreinte); My.RemoveAll(c => c.Thumbprint == empreinte); }
    }

    private sealed class Banc
    {
        public SortieSimulee Sortie { get; } = new();
        public LanceurSimule Lanceur { get; } = new();
        public SystemeSimule Systeme { get; }
        public SaisieSimulee Saisie { get; } = new();
        public PlateformeSimulee Plateforme { get; } = new();
        public PareFeuSimule PareFeu { get; } = new();
        public PlanificateurSimule Planificateur { get; } = new();
        public ComptesSimules Comptes { get; } = new();
        public PartagesSimules Partages { get; } = new();
        public MagasinSimule Certificats { get; } = new();
        public string Exe { get; }
        public ContexteOutil C { get; }

        public Banc(string racine)
        {
            Systeme = new SystemeSimule(racine);
            Exe = Path.Combine(racine, "Program Files", "Tracodex", "Api", "Tracodex.Api.exe");
            C = new ContexteOutil(Sortie, Lanceur, Systeme, Saisie, new JournalSimule())
            {
                Plateforme = Plateforme,
                PareFeu = PareFeu,
                Planificateur = Planificateur,
                Comptes = Comptes,
                Partages = Partages,
                Certificats = Certificats,
                ExecutableOutil = Exe,
                Droits = new DroitsIgnores(),
            };
        }
    }

    private sealed class DroitsIgnores : IPoseDroits
    {
        public void Appliquer(string dossier, IReadOnlyList<RegleDroit> regles) { }
    }

    private Banc Creer() => new(_tmp);

    private static Task<int> Lancer(Banc b, string commande, params string[] args) => ProgrammeOutil.ExecuterAsync(["outil", commande, .. args], b.C, CancellationToken.None);

    private string Dossier(string nom) => Directory.CreateDirectory(Path.Combine(_tmp, nom)).FullName;

    // ---- Registre et analyse ----------------------------------------------------------------------------------------------

    [Fact]
    public void Les_dix_commandes_sont_enregistrees_avec_les_parametres_des_scripts_livres()
    {
        string[] noms = ["certificat_https", "preparer-principal", "ouvrir-port-base", "initialiser-second-serveur", "basculer-second-serveur", "remettre-en-second",
            "verifier-second-serveur", "partager-ged", "copier-ged", "autoriser-lecture-copie-ged"];
        foreach (var nom in noms) Assert.Contains(ProgrammeOutil.Commandes, c => c.Nom == nom);
        // -WhatIf est transmis aux commandes dont le script gère ShouldProcess ; -Essai aux autres
        Assert.Contains("WhatIf", ProgrammeOutil.Commandes.First(c => c.Nom == "ouvrir-port-base").Parametres);
        Assert.Contains("WhatIf", ProgrammeOutil.Commandes.First(c => c.Nom == "partager-ged").Parametres);
        Assert.Contains("WhatIf", ProgrammeOutil.Commandes.First(c => c.Nom == "certificat_https").Parametres);
        Assert.Contains("Essai", ProgrammeOutil.Commandes.First(c => c.Nom == "copier-ged").Parametres);
    }

    // ---- Clés et empreintes ----------------------------------------------------------------------------------------------

    private static string Cle(char c) => new(c, 70);

    [Fact]
    public void La_cle_des_jetons_est_controlee_par_son_empreinte_et_jamais_affichee()
    {
        var b = Creer();
        var cle = Cle('a');
        b.Saisie.Secrets.Enqueue(cle);
        var lue = OutilsSecondServeur.LireCleJetonsControlee(b.C, OutilsSecondServeur.EmpreinteJeton(cle));
        Assert.Equal(cle, lue);
        Assert.DoesNotContain(cle, b.Sortie.Tout);

        b.Saisie.Secrets.Enqueue(Cle('b'));
        var refus = Assert.Throws<ExceptionOutil>(() => OutilsSecondServeur.LireCleJetonsControlee(b.C, OutilsSecondServeur.EmpreinteJeton(cle)));
        Assert.Contains("DIFFÉRENTE", refus.Message);
        Assert.DoesNotContain(Cle('b'), refus.Message);

        b.Saisie.Secrets.Enqueue("trop-courte");
        Assert.Contains("trop courte", Assert.Throws<ExceptionOutil>(() => OutilsSecondServeur.LireCleJetonsControlee(b.C, OutilsSecondServeur.EmpreinteJeton(cle))).Message);
        Assert.Contains("invalide", Assert.Throws<ExceptionOutil>(() => OutilsSecondServeur.LireCleJetonsControlee(b.C, "pas-une-empreinte")).Message);
    }

    [Fact]
    public void La_cle_entre_serveurs_doit_etre_differente_de_la_cle_des_jetons()
    {
        var b = Creer();
        var jetons = Cle('a');
        b.Saisie.Secrets.Enqueue(jetons);
        Assert.Contains("DIFFÉRENTE de la clé des jetons", Assert.Throws<ExceptionOutil>(() =>
            OutilsSecondServeur.LireCleInterServeursControlee(b.C, OutilsSecondServeur.EmpreinteJeton(jetons), jetons)).Message);
        var inter = Cle('c');
        b.Saisie.Secrets.Enqueue(inter);
        Assert.Equal(inter, OutilsSecondServeur.LireCleInterServeursControlee(b.C, OutilsSecondServeur.EmpreinteJeton(inter), jetons));
    }

    // ---- Pare-feu : ouvrir-port-base ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("127.0.0.1")]
    [InlineData("224.0.0.5")]
    [InlineData("192.168.1.0/24")]
    [InlineData("192.168.1.20,192.168.1.21")]
    [InlineData("Any")]
    [InlineData("*")]
    [InlineData("1")]
    public async Task Ouvrir_port_base_refuse_toute_adresse_qui_n_est_pas_une_seule_ipv4_unicast(string adresse)
    {
        var b = Creer();
        Assert.Equal(1, await Lancer(b, "ouvrir-port-base", "--AdresseSecond", adresse));
        Assert.Empty(b.PareFeu.Journal);
        Assert.NotEmpty(b.Sortie.Erreurs);
    }

    [Fact]
    public async Task Ouvrir_port_base_remplace_la_regle_sans_doublon_pour_la_seule_adresse_donnee()
    {
        var b = Creer();
        b.PareFeu.Existantes.Add(new ReglePareFeu(OuvrirPortBase.NomRegle, true, true, true, "TCP", ["5432"], ["192.168.1.99"]));
        Assert.Equal(0, await Lancer(b, "ouvrir-port-base", "--AdresseSecond", "192.168.1.21"));
        Assert.Equal(["supprimer " + OuvrirPortBase.NomRegle, "ajouter " + OuvrirPortBase.NomRegle], b.PareFeu.Journal);
        Assert.Equal((OuvrirPortBase.NomRegle, 5432, "192.168.1.21"), Assert.Single(b.PareFeu.Ajoutees));
        Assert.Single(b.PareFeu.Existantes);
        Assert.Contains("au seul 2e serveur (192.168.1.21)", b.Sortie.Tout);
        Assert.Contains("aucune autre règle active n'ouvre le port 5432", b.Sortie.Tout);
    }

    [Fact]
    public async Task Ouvrir_port_base_whatif_n_ecrit_rien_et_n_exige_pas_l_administrateur()
    {
        var b = Creer();
        b.Systeme.Admin = false;
        Assert.Equal(0, await Lancer(b, "ouvrir-port-base", "--AdresseSecond", "192.168.1.21", "--WhatIf"));
        Assert.Empty(b.PareFeu.Journal);
        Assert.Contains("[SIMULATION]", b.Sortie.Tout);
        // Sans -WhatIf et sans droits : refus
        Assert.Equal(1, await Lancer(b, "ouvrir-port-base", "--AdresseSecond", "192.168.1.21"));
        Assert.Contains("administrateur", b.Sortie.Erreurs.Single());
        Assert.Empty(b.PareFeu.Journal);
    }

    [Fact]
    public async Task Ouvrir_port_base_nomme_toute_autre_regle_qui_ouvre_le_port_et_signale_l_ouverture_a_tout_le_reseau()
    {
        var b = Creer();
        b.PareFeu.Existantes.Add(new ReglePareFeu("Postgres large", true, true, true, "TCP", ["5432"], ["Any"]));
        b.PareFeu.Existantes.Add(new ReglePareFeu("Postgres limité", true, true, true, "TCP", ["5432"], ["10.0.0.5"]));
        b.PareFeu.Existantes.Add(new ReglePareFeu("Autre port", true, true, true, "TCP", ["5433"], ["Any"]));
        b.PareFeu.Existantes.Add(new ReglePareFeu("Désactivée", true, false, true, "TCP", ["5432"], ["Any"]));
        b.PareFeu.Existantes.Add(new ReglePareFeu("Sortante", false, true, true, "TCP", ["5432"], ["Any"]));
        Assert.Equal(0, await Lancer(b, "ouvrir-port-base", "--AdresseSecond", "192.168.1.21"));
        var texte = b.Sortie.Tout;
        Assert.Contains("« Postgres large » (adresse distante : Any) OUVERTE À TOUT LE RÉSEAU", texte);
        Assert.Contains("« Postgres limité » (adresse distante : 10.0.0.5).", texte);
        Assert.DoesNotContain("Autre port", texte);
        Assert.DoesNotContain("Désactivée", texte);
        Assert.DoesNotContain("Sortante", texte);
        // Les autres règles ne sont ni modifiées ni supprimées
        Assert.DoesNotContain(b.PareFeu.Journal, j => j.Contains("Postgres") || j.Contains("Autre port") || j.Contains("Désactivée") || j.Contains("Sortante"));
        Assert.Equal(5, b.PareFeu.Existantes.Count(r => !r.Nom.StartsWith("Tracodex")));
    }

    [Fact]
    public async Task Ouvrir_port_base_retirer_supprime_la_regle_et_confirm_peut_refuser()
    {
        var b = Creer();
        b.PareFeu.Existantes.Add(new ReglePareFeu(OuvrirPortBase.NomRegle, true, true, true, "TCP", ["5432"], ["192.168.1.21"]));
        b.Saisie.Reponse = false;
        Assert.Equal(0, await Lancer(b, "ouvrir-port-base", "--AdresseSecond", "192.168.1.21", "--Retirer", "--Confirm"));
        Assert.Single(b.PareFeu.Existantes);                       // la personne a refusé : rien n'est supprimé
        b.Saisie.Reponse = true;
        Assert.Equal(0, await Lancer(b, "ouvrir-port-base", "--AdresseSecond", "192.168.1.21", "--Retirer"));
        Assert.Empty(b.PareFeu.Existantes);
        Assert.Contains("n'est plus ouvert au 2e serveur", b.Sortie.Tout);
    }

    // ---- preparer-principal -------------------------------------------------------------------------------------------------

    private string FichierHba(params string[] lignes)
    {
        var f = Path.Combine(Dossier("pgdata"), "pg_hba.conf");
        File.WriteAllLines(f, lignes, new UTF8Encoding(false));
        return f;
    }

    private static void Postgres(Banc b, string hba, string ident = "", string listen = "localhost", string walLevel = "replica", string maxSlotWal = "-1", bool recovery = false, bool roleExiste = false, bool slotExiste = false)
    {
        b.Lanceur.Reponses.Add(("rolsuper", "t"));
        b.Lanceur.Reponses.Add(("SELECT pg_is_in_recovery() ||", "t|streaming"));
        b.Lanceur.Reponses.Add(("SELECT pg_is_in_recovery()", recovery ? "t" : "f"));
        b.Lanceur.Reponses.Add(("SHOW server_version", "16.2"));
        b.Lanceur.Reponses.Add(("SHOW hba_file", hba));
        b.Lanceur.Reponses.Add(("SHOW ident_file", ident));
        b.Lanceur.Reponses.Add(("FROM pg_settings", $"wal_level={walLevel}\nmax_wal_senders=10\nmax_replication_slots=10\nhot_standby=on\nlisten_addresses={listen}\nmax_slot_wal_keep_size={maxSlotWal}"));
        b.Lanceur.Reponses.Add(("FROM pg_roles WHERE rolname = :'r'", roleExiste ? "1" : "0"));
        b.Lanceur.Reponses.Add(("FROM pg_replication_slots", slotExiste ? "1" : "0"));
        b.Lanceur.Reponses.Add(("pg_has_role", "f"));
        b.Lanceur.Reponses.Add(("count(*) FROM pg_hba_file_rules", "0"));
        b.Lanceur.Reponses.Add(("count(*) FROM pg_ident_file_mappings", "0"));
    }

    [Fact]
    public async Task Preparer_principal_essai_ne_modifie_rien_et_aucun_mot_de_passe_ne_passe_en_argument()
    {
        var b = Creer();
        var hba = FichierHba("# commentaire", "host all all 127.0.0.1/32 scram-sha-256");
        var avant = File.ReadAllText(hba);
        Postgres(b, hba);
        b.Saisie.Secrets.Enqueue("mot-de-passe-super-0001");
        Assert.Equal(0, await Lancer(b, "preparer-principal", "--AdresseSecond", "192.168.1.21", "--AdressePrincipal", "192.168.1.20", "--PgBin", _tmp, "--Essai"));
        Assert.Equal(avant, File.ReadAllText(hba));
        Assert.DoesNotContain(b.Lanceur.Requetes, r => r.Contains("\\gexec") || r.Contains("pg_reload_conf") || r.Contains("pg_create_physical"));
        Assert.Contains("Création du rôle pharma_replication", b.Sortie.Tout);
        Assert.Contains("pg_hba.conf, ligne ajoutée", b.Sortie.Tout);
        Assert.Contains("Simulation terminée", b.Sortie.Tout);
        Assert.DoesNotContain("mot-de-passe-super-0001", b.Sortie.Tout);
        foreach (var a in b.Lanceur.Appels) Assert.DoesNotContain(a.Arguments, x => x.Contains("mot-de-passe"));
        Assert.All(b.Lanceur.De("psql.exe"), a => Assert.Equal("mot-de-passe-super-0001", a.Environnement!["PGPASSWORD"]));
    }

    [Fact]
    public async Task Preparer_principal_ajoute_les_quatre_lignes_limitees_au_32_garde_une_copie_et_ne_refait_rien_au_second_passage()
    {
        var b = Creer();
        var hba = FichierHba("host all all 127.0.0.1/32 scram-sha-256");
        Postgres(b, hba);
        b.Saisie.Secrets.Enqueue("mot-de-passe-super-0001");
        b.Saisie.Secrets.Enqueue("mot-de-passe-replication-0002");
        Assert.Equal(0, await Lancer(b, "preparer-principal", "--AdresseSecond", "192.168.1.21", "--AdressePrincipal", "192.168.1.20", "--PgBin", _tmp));
        var contenu = File.ReadAllText(hba);
        Assert.Contains("host    replication     pharma_replication    192.168.1.21/32    scram-sha-256", contenu);
        Assert.Contains("host    replication     pharma_replication    192.168.1.20/32    scram-sha-256", contenu);
        Assert.Contains("host    tracodex    pharma_app    192.168.1.21/32    scram-sha-256", contenu);
        Assert.Contains("host    tracodex    pharma_app    192.168.1.20/32    scram-sha-256", contenu);
        Assert.DoesNotContain("0.0.0.0/0", contenu);
        Assert.False(File.ReadAllBytes(hba).AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(hba)!, "pg_hba.conf.avant-second-serveur-*"));
        // Le mot de passe de réplication n'est dans aucune ligne de commande ni dans la sortie
        Assert.DoesNotContain("mot-de-passe-replication-0002", b.Sortie.Tout);
        foreach (var a in b.Lanceur.Appels) Assert.DoesNotContain(a.Arguments, x => x.Contains("mot-de-passe-replication"));
        var creation = Assert.Single(b.Lanceur.Requetes, r => r.Contains("CREATE ROLE"));
        Assert.Contains("\\set p 'mot-de-passe-replication-0002'", creation);   // posé par « \set » sur l'entrée standard, jamais collé dans le SQL
        Assert.DoesNotContain("mot-de-passe-replication", creation.Split('\n').Last());

        // Deuxième passage : lignes déjà présentes, aucune nouvelle copie
        var apres = Creer();
        Postgres(apres, hba, roleExiste: true, slotExiste: true);
        apres.Saisie.Secrets.Enqueue("mot-de-passe-super-0001");
        Assert.Equal(0, await Lancer(apres, "preparer-principal", "--AdresseSecond", "192.168.1.21", "--AdressePrincipal", "192.168.1.20", "--PgBin", _tmp));
        Assert.Equal(contenu, File.ReadAllText(hba));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(hba)!, "pg_hba.conf.avant-second-serveur-*"));
        Assert.Contains("lignes du 2e serveur déjà présentes", apres.Sortie.Tout);
    }

    [Fact]
    public async Task Preparer_principal_refuse_un_second_serveur_adresse_invalide_nom_invalide_et_un_serveur_deja_en_lecture_seule()
    {
        var b = Creer();
        Assert.Equal(1, await Lancer(b, "preparer-principal", "--AdresseSecond", "pas-une-ip", "--AdressePrincipal", "192.168.1.20", "--PgBin", _tmp));
        Assert.Equal(1, await Lancer(b, "preparer-principal", "--AdresseSecond", "192.168.1.21", "--AdressePrincipal", "192.168.1.20", "--Slot", "Mauvais;Nom", "--PgBin", _tmp));
        Assert.Equal(1, await Lancer(b, "preparer-principal", "--AdresseSecond", "192.168.1.21", "--AdressePrincipal", "192.168.1.20", "--PlafondWal", "beaucoup", "--PgBin", _tmp));
        Assert.Empty(b.Lanceur.Appels);
        var hba = FichierHba("host all all 127.0.0.1/32 trust");
        Postgres(b, hba, recovery: true);
        Assert.Equal(1, await Lancer(b, "preparer-principal", "--AdresseSecond", "192.168.1.21", "--AdressePrincipal", "192.168.1.20", "--PgBin", _tmp));
        Assert.Contains("lecture seule", b.Sortie.Erreurs.Last());
    }

    [Fact]
    public async Task Preparer_principal_un_echec_de_psql_ne_montre_jamais_une_ligne_qui_contient_le_mot_de_passe()
    {
        var b = Creer();
        var hba = FichierHba("host all all 127.0.0.1/32 trust");
        Postgres(b, hba);
        b.Lanceur.Autre = d =>
            d.Entree is not null && d.Entree.Contains("CREATE ROLE")
                ? new ResultatProcessus(3, [], ["ERROR: syntax error", "LINE 1: CREATE ROLE pharma_replication LOGIN REPLICATION PASSWORD 'mot-de-passe-replication-0002'", "autre ligne"])
                : null;
        b.Saisie.Secrets.Enqueue("mot-de-passe-super-0001");
        b.Saisie.Secrets.Enqueue("mot-de-passe-replication-0002");
        Assert.Equal(1, await Lancer(b, "preparer-principal", "--AdresseSecond", "192.168.1.21", "--AdressePrincipal", "192.168.1.20", "--PgBin", _tmp));
        Assert.DoesNotContain("mot-de-passe-replication-0002", b.Sortie.Tout);
        Assert.Contains("ligne masquée", b.Sortie.Tout);
        Assert.Contains("autre ligne", b.Sortie.Tout);
    }

    // ---- initialiser-second-serveur ---------------------------------------------------------------------------------------

    private sealed record Installation(string Donnees, string DossierApi, string Exe);

    private Installation PreparerSecond(Banc b)
    {
        var donnees = Dossier("pg-data");
        File.WriteAllText(Path.Combine(donnees, "PG_VERSION"), "16");
        var api = Dossier("Api");
        var exe = Path.Combine(api, "Tracodex.Api.exe");
        File.WriteAllText(exe, "");
        b.Lanceur.Services["postgresql-x64-16"] = new ServiceSimule("Running", "Auto", $"\"C:\\Program Files\\PostgreSQL\\16\\bin\\pg_ctl.exe\" runservice -N \"postgresql-x64-16\" -D \"{donnees}\" -w", "LocalSystem");
        b.Lanceur.Services["Tracodex API"] = new ServiceSimule("Running", "Manual", "\"" + exe + "\"", "NT SERVICE\\Tracodex API");
        b.Plateforme.Ouverts.Add("192.168.1.20:5432");
        b.Lanceur.Autre = d =>
        {
            var nom = Path.GetFileName(d.Executable).ToLowerInvariant();
            if (nom == "pg_basebackup.exe" && d.Arguments.Contains("--version")) return new ResultatProcessus(0, ["pg_basebackup (PostgreSQL) 16.2"], []);
            if (nom == "pg_basebackup.exe")
            {
                var cible = d.Arguments[d.Arguments.ToList().IndexOf("-D") + 1];
                Directory.CreateDirectory(cible);
                File.WriteAllText(Path.Combine(cible, "postgresql.auto.conf"), "primary_conninfo = 'user=pharma_replication host=192.168.1.20 port=5432'\n");
                return new ResultatProcessus(0, [], []);
            }
            return null;
        };
        Postgres(b, "", recovery: true);
        return new Installation(donnees, api, exe);
    }

    [Fact]
    public async Task Initialiser_une_cle_differente_arrete_tout_avant_la_moindre_modification()
    {
        var b = Creer();
        var i = PreparerSecond(b);
        b.Saisie.Secrets.Enqueue(Cle('z'));   // clé des jetons différente de celle du principal
        var code = await Lancer(b, "initialiser-second-serveur", "--Principal", "192.168.1.20", "--EmpreinteJetonPrincipal", OutilsSecondServeur.EmpreinteJeton(Cle('a')),
            "--DossierApi", i.DossierApi, "--PgBin", _tmp);
        Assert.Equal(1, code);
        Assert.Contains("DIFFÉRENTE", b.Sortie.Erreurs.Single());
        Assert.DoesNotContain(Cle('z'), b.Sortie.Tout);
        Assert.Empty(b.Lanceur.Sc("stop"));
        Assert.DoesNotContain(b.Lanceur.De("pg_basebackup.exe"), a => !a.Arguments.Contains("--version"));
        Assert.True(File.Exists(Path.Combine(i.Donnees, "PG_VERSION")));
    }

    [Fact]
    public async Task Initialiser_essai_controle_les_cles_et_n_arrete_ni_ne_renomme_rien()
    {
        var b = Creer();
        var i = PreparerSecond(b);
        b.Saisie.Secrets.Enqueue(Cle('a'));
        b.Saisie.Secrets.Enqueue(Cle('b'));
        Assert.Equal(0, await Lancer(b, "initialiser-second-serveur", "--Principal", "192.168.1.20", "--EmpreinteJetonPrincipal", OutilsSecondServeur.EmpreinteJeton(Cle('a')),
            "--EmpreinteCleInterServeursPrincipal", OutilsSecondServeur.EmpreinteJeton(Cle('b')), "--DossierApi", i.DossierApi, "--PgBin", _tmp, "--Essai"));
        Assert.Empty(b.Lanceur.Sc("stop"));
        Assert.Empty(b.Lanceur.Sc("start"));
        Assert.Empty(b.Lanceur.Sc("config"));
        Assert.Empty(b.Lanceur.De("icacls.exe"));
        Assert.True(File.Exists(Path.Combine(i.Donnees, "PG_VERSION")));
        Assert.Single(Directory.GetDirectories(_tmp, "pg-data*"));
        Assert.Contains("Simulation terminée", b.Sortie.Tout);
        Assert.Contains("Clé des jetons identique", b.Sortie.Tout);
        Assert.Contains("Clé entre serveurs identique", b.Sortie.Tout);
    }

    [Fact]
    public async Task Initialiser_sans_le_mot_OUI_abandonne_sans_rien_modifier()
    {
        var b = Creer();
        var i = PreparerSecond(b);
        b.Saisie.Secrets.Enqueue(Cle('a'));
        b.Saisie.Texte = "non";
        Assert.Equal(0, await Lancer(b, "initialiser-second-serveur", "--Principal", "192.168.1.20", "--EmpreinteJetonPrincipal", OutilsSecondServeur.EmpreinteJeton(Cle('a')),
            "--DossierApi", i.DossierApi, "--PgBin", _tmp));
        Assert.Contains("Abandon : rien n'a été modifié", b.Sortie.Tout);
        Assert.Empty(b.Lanceur.Sc("stop"));
        Assert.Empty(b.Lanceur.De(Path.GetFileName(i.Exe)));
    }

    [Fact]
    public async Task Initialiser_enregistre_les_cles_par_l_entree_standard_garde_l_ancienne_base_et_ajoute_le_nom_de_la_copie()
    {
        var b = Creer();
        var i = PreparerSecond(b);
        b.Saisie.Secrets.Enqueue(Cle('a'));
        b.Saisie.Secrets.Enqueue(Cle('b'));
        b.Saisie.Secrets.Enqueue("mot-de-passe-replication-0002");
        b.Saisie.Secrets.Enqueue("mot-de-passe-super-0001");
        var code = await Lancer(b, "initialiser-second-serveur", "--Principal", "192.168.1.20", "--EmpreinteJetonPrincipal", OutilsSecondServeur.EmpreinteJeton(Cle('a')),
            "--EmpreinteCleInterServeursPrincipal", OutilsSecondServeur.EmpreinteJeton(Cle('b')), "--DossierApi", i.DossierApi, "--PgBin", _tmp,
            "--CompteService", "NT SERVICE\\Tracodex API");
        Assert.True(code == 0, b.Sortie.Tout);

        // Clés : sur l'entrée standard de l'API, jamais dans un argument, une variable d'environnement ou la sortie
        var secrets = b.Lanceur.De("Tracodex.Api.exe").Where(a => a.Arguments.Contains("--definir-secret")).ToList();
        Assert.Equal(2, secrets.Count);
        Assert.Equal(Cle('a') + Environment.NewLine, secrets[0].Entree);
        Assert.Equal(["--definir-secret", "Jwt:Cle", "--compte-service", "NT SERVICE\\Tracodex API"], secrets[0].Arguments);
        Assert.Equal(Cle('b') + Environment.NewLine, secrets[1].Entree);
        Assert.Equal("InterServeurs:Cle", secrets[1].Arguments[1]);
        Assert.All(b.Lanceur.Appels, a => { Assert.Null(a.Environnement?.GetValueOrDefault("Jwt__Cle")); Assert.DoesNotContain(a.Arguments, x => x.Contains(Cle('a')) || x.Contains(Cle('b'))); });
        Assert.DoesNotContain(Cle('a'), b.Sortie.Tout);
        Assert.DoesNotContain("mot-de-passe", b.Sortie.Tout);
        Assert.Empty(b.Systeme.Machine);

        // Ordre : clés, API arrêtée et réglée, PostgreSQL arrêté, copie, droits, démarrage
        var ordre = new[] { "--definir-secret InterServeurs:Cle", "config Tracodex API start= auto", "stop postgresql-x64-16", "pg_basebackup.exe -h", "start postgresql-x64-16" }
            .Select(b.Lanceur.Index).ToList();
        Assert.DoesNotContain(-1, ordre);
        Assert.Equal(ordre.Order(), ordre);
        Assert.Contains(b.Lanceur.Sc("failure"), a => a.Arguments.Contains("restart/5000/restart/5000/restart/30000"));
        Assert.Contains(b.Lanceur.Sc("failureflag"), a => a.Arguments[2] == "1");

        // Base en place : copie neuve (avec application_name), ancienne gardée sous un nom daté, jamais supprimée
        Assert.Contains("application_name=second_serveur", File.ReadAllText(Path.Combine(i.Donnees, "postgresql.auto.conf")));
        var ancien = Assert.Single(Directory.GetDirectories(_tmp, "pg-data_avant_second_*"));
        Assert.EndsWith("_avant_second_20261129_203015", ancien);
        Assert.True(File.Exists(Path.Combine(ancien, "PG_VERSION")));
        var copie = b.Lanceur.De("pg_basebackup.exe").Last();
        Assert.Equal("mot-de-passe-replication-0002", copie.Environnement!["PGPASSWORD"]);
        Assert.Contains("-R", copie.Arguments);
        Assert.Equal("second_serveur", copie.Arguments[copie.Arguments.ToList().IndexOf("-S") + 1]);
        Assert.Contains("Base en lecture seule | réception : t|streaming", b.Sortie.Tout);
        Assert.DoesNotContain("pas en lecture seule", b.Sortie.Tout);
    }

    [Fact]
    public async Task Initialiser_un_echec_de_la_copie_laisse_l_ancien_dossier_disponible()
    {
        var b = Creer();
        var i = PreparerSecond(b);
        var normal = b.Lanceur.Autre!;
        b.Lanceur.Autre = d => Path.GetFileName(d.Executable) == "pg_basebackup.exe" && !d.Arguments.Contains("--version") ? new ResultatProcessus(1, [], []) : normal(d);
        b.Saisie.Secrets.Enqueue(Cle('a'));
        Assert.Equal(1, await Lancer(b, "initialiser-second-serveur", "--Principal", "192.168.1.20", "--EmpreinteJetonPrincipal", OutilsSecondServeur.EmpreinteJeton(Cle('a')),
            "--DossierApi", i.DossierApi, "--PgBin", _tmp));
        Assert.Contains("l'ancien dossier reste disponible", b.Sortie.Erreurs.Single());
        Assert.True(File.Exists(Path.Combine(Assert.Single(Directory.GetDirectories(_tmp, "pg-data_avant_second_*")), "PG_VERSION")));
    }

    // ---- basculer-second-serveur ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Basculer_refuse_tant_que_l_ancien_principal_repond()
    {
        var b = Creer();
        PreparerSecond(b);
        b.Saisie.Secrets.Enqueue("mot-de-passe-super-0001");
        b.Plateforme.Ouverts.Add("192.168.1.20:5443");
        Assert.Equal(1, await Lancer(b, "basculer-second-serveur", "--AncienPrincipal", "192.168.1.20", "--PgBin", _tmp));
        var message = b.Sortie.Erreurs.Single();
        Assert.Contains("répond encore (PostgreSQL, port 5432 ; API, port 5443)", message);
        Assert.DoesNotContain(b.Lanceur.Requetes, r => r.Contains("pg_promote"));
    }

    [Fact]
    public async Task Basculer_refuse_si_la_base_n_est_pas_en_lecture_seule()
    {
        var b = Creer();
        PreparerSecond(b);
        b.Lanceur.Reponses.Clear();
        b.Lanceur.Reponses.Add(("pg_is_in_recovery", "f"));
        b.Plateforme.Ouverts.Clear();
        b.Saisie.Secrets.Enqueue("mot-de-passe-super-0001");
        Assert.Equal(1, await Lancer(b, "basculer-second-serveur", "--AncienPrincipal", "192.168.1.20", "--PgBin", _tmp));
        Assert.Contains("déjà le serveur principal", b.Sortie.Erreurs.Single());
    }

    [Fact]
    public async Task Basculer_essai_et_confirmation_refusee_ne_promeuvent_rien()
    {
        var b = Creer();
        PreparerSecond(b);
        b.Plateforme.Ouverts.Clear();
        b.Lanceur.Reponses.Clear();
        b.Lanceur.Reponses.Add(("pg_is_in_recovery", "t"));
        b.Lanceur.Reponses.Add(("pg_last_xact_replay_timestamp", "29/11/2026 20:00:00"));
        Assert.Equal(0, await Lancer(b, "basculer-second-serveur", "--AncienPrincipal", "192.168.1.20", "--PgBin", _tmp, "--Essai"));
        Assert.DoesNotContain(b.Lanceur.Requetes, r => r.Contains("pg_promote"));
        Assert.Contains("https://192.168.1.21:5443/", b.Sortie.Tout);

        b.Saisie.Texte = "peut-etre";
        Assert.Equal(0, await Lancer(b, "basculer-second-serveur", "--AncienPrincipal", "192.168.1.20", "--PgBin", _tmp));
        Assert.DoesNotContain(b.Lanceur.Requetes, r => r.Contains("pg_promote"));
        Assert.Contains("Abandon : rien n'a été modifié", b.Sortie.Tout);
    }

    [Fact]
    public async Task Basculer_promeut_la_base_redemarre_l_api_et_exige_le_role_principal()
    {
        var b = Creer();
        PreparerSecond(b);
        b.Plateforme.Ouverts.Clear();
        b.Lanceur.Reponses.Clear();
        var promue = false;
        b.Lanceur.Autre = d =>
        {
            if (Path.GetFileName(d.Executable) != "psql.exe") return null;
            if (d.Entree!.Contains("pg_promote")) { promue = true; return new ResultatProcessus(0, ["t"], []); }
            if (d.Entree.Contains("pg_is_in_recovery")) return new ResultatProcessus(0, [promue ? "f" : "t"], []);
            return new ResultatProcessus(0, ["29/11/2026 20:00:00"], []);
        };
        b.Plateforme.Roles["https://localhost:5443/api/healthcheck"] = "principal";
        b.Saisie.Texte = "BASCULER";
        Assert.Equal(0, await Lancer(b, "basculer-second-serveur", "--AncienPrincipal", "192.168.1.20", "--PgBin", _tmp));
        Assert.True(promue);
        Assert.True(b.Lanceur.Index("sc.exe failureflag") >= 0);
        Assert.True(b.Lanceur.Index("sc.exe stop Tracodex API") > b.Lanceur.Index("sc.exe failureflag"));   // redémarrage explicite de l'API qui tourne
        Assert.True(b.Lanceur.Index("sc.exe start Tracodex API") > b.Lanceur.Index("sc.exe stop Tracodex API"));
        Assert.Contains("API démarrée, joignable, rôle principal.", b.Sortie.Tout);
        Assert.Contains("NE PAS redémarrer son API", b.Sortie.Tout);
    }

    [Fact]
    public async Task Basculer_averti_si_l_api_reste_en_veille()
    {
        var b = Creer();
        PreparerSecond(b);
        b.Plateforme.Ouverts.Clear();
        b.Lanceur.Reponses.Clear();
        var promue = false;
        b.Lanceur.Autre = d =>
        {
            if (Path.GetFileName(d.Executable) != "psql.exe") return null;
            if (d.Entree!.Contains("pg_promote")) { promue = true; return new ResultatProcessus(0, ["t"], []); }
            return new ResultatProcessus(0, [d.Entree.Contains("pg_is_in_recovery") ? (promue ? "f" : "t") : "inconnue"], []);
        };
        b.Plateforme.Roles["https://localhost:5443/api/healthcheck"] = "veille";
        b.Saisie.Texte = "BASCULER";
        Assert.Equal(0, await Lancer(b, "basculer-second-serveur", "--AncienPrincipal", "192.168.1.20", "--PgBin", _tmp));
        Assert.Contains("L'API n'est pas encore principale (rôle lu : veille)", b.Sortie.Tout);
    }

    // ---- remettre-en-second -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Remettre_en_second_garde_l_ancienne_base_et_refait_la_copie()
    {
        var b = Creer();
        var i = PreparerSecond(b);
        b.Plateforme.Ouverts.Clear();
        b.Plateforme.Ouverts.Add("192.168.1.21:5432");
        b.Saisie.Secrets.Enqueue("mot-de-passe-replication-0002");
        Assert.Equal(0, await Lancer(b, "remettre-en-second", "--NouveauPrincipal", "192.168.1.21", "--PgBin", _tmp));
        var ancien = Assert.Single(Directory.GetDirectories(_tmp, "pg-data_ancien_principal_*"));
        Assert.True(File.Exists(Path.Combine(ancien, "PG_VERSION")));
        Assert.Contains("application_name=second_serveur", File.ReadAllText(Path.Combine(i.Donnees, "postgresql.auto.conf")));
        Assert.True(b.Lanceur.Index("sc.exe stop Tracodex API") < b.Lanceur.Index("sc.exe stop postgresql-x64-16"));
        Assert.True(b.Lanceur.Index("sc.exe stop postgresql-x64-16") < b.Lanceur.Index("pg_basebackup.exe -h 192.168.1.21"));
        Assert.DoesNotContain("mot-de-passe", b.Sortie.Tout);

        // Nouveau principal injoignable : refus avant toute modification
        var c = Creer();
        PreparerSecond(c);
        c.Plateforme.Ouverts.Clear();
        Assert.Equal(1, await Lancer(c, "remettre-en-second", "--NouveauPrincipal", "192.168.1.21", "--PgBin", _tmp, "--DossierDonnees", Path.Combine(_tmp, "pg-data")));
        Assert.Empty(c.Lanceur.Sc("stop"));
    }

    [Fact]
    public async Task Revue100_connexion_de_replication_impossible_rien_n_est_arrete_ni_deplace()
    {
        var b = Creer();
        var i = PreparerSecond(b);
        b.Plateforme.Ouverts.Add("192.168.1.21:5432");
        b.Saisie.Secrets.Enqueue("mot-de-passe-replication-0002");
        b.Lanceur.CodePsql = 2;
        Assert.Equal(1, await Lancer(b, "remettre-en-second", "--NouveauPrincipal", "192.168.1.21", "--PgBin", _tmp));
        Assert.Contains("Rien n'a été arrêté ni déplacé", b.Sortie.Tout);
        Assert.Empty(b.Lanceur.Sc("stop"));
        Assert.True(File.Exists(Path.Combine(i.Donnees, "PG_VERSION")));
        Assert.Contains(b.Lanceur.Requetes, r => r.Contains("IDENTIFY_SYSTEM"));
    }

    [Fact]
    public async Task Remettre_en_second_essai_et_refus_de_confirmation_ne_touchent_a_rien()
    {
        var b = Creer();
        var i = PreparerSecond(b);
        b.Plateforme.Ouverts.Add("192.168.1.21:5432");
        Assert.Equal(0, await Lancer(b, "remettre-en-second", "--NouveauPrincipal", "192.168.1.21", "--PgBin", _tmp, "--Essai"));
        b.Saisie.Texte = "non";
        Assert.Equal(0, await Lancer(b, "remettre-en-second", "--NouveauPrincipal", "192.168.1.21", "--PgBin", _tmp));
        Assert.Empty(b.Lanceur.Sc("stop"));
        Assert.True(File.Exists(Path.Combine(i.Donnees, "PG_VERSION")));
    }

    // ---- verifier-second-serveur ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Verifier_essai_affiche_le_releve_sans_l_ecrire_et_sans_afficher_de_cle()
    {
        var b = Creer();
        var i = PreparerSecond(b);
        b.Lanceur.Reponses.Clear();
        b.Lanceur.Reponses.Add(("SELECT pg_is_in_recovery()", "t"));
        b.Lanceur.Reponses.Add(("pg_stat_wal_receiver", "streaming depuis 192.168.1.20|0|2"));
        b.Plateforme.ImprimantesDeclarees.AddRange(["Microsoft Print to PDF", "Ticket", "Étiquettes"]);
        b.Plateforme.Roles["https://localhost:5443/api/healthcheck"] = "veille";
        var chifa = Dossier("chifa");
        b.Lanceur.Autre = d => Path.GetFileName(d.Executable) == "Tracodex.Api.exe"
            ? d.Arguments[0] == "--empreinte-cle" ? new ResultatProcessus(0, ["Empreinte : 0123456789abcdef"], [])
            : new ResultatProcessus(0, ["Clé des jetons : fedcba9876543210", "Clé entre serveurs : 00112233445566ff"], [])
            : null;
        b.Systeme.Machine["Jwt__Cle"] = "valeur-secrete-machine";
        Assert.Equal(0, await Lancer(b, "verifier-second-serveur", "--Principal", "192.168.1.20", "--DossierApi", i.DossierApi, "--PgBin", _tmp, "--DossierChifa", chifa,
            "--DossierMdn", Path.Combine(_tmp, "mdn-absent"), "--EmpreinteJetonPrincipal", "aaaaaaaaaaaaaaaa", "--Essai"));
        var texte = b.Sortie.Tout;
        Assert.Contains("Serveur SERVEUR1 : 2e serveur (base en lecture seule)", texte);
        Assert.Contains("Réception : streaming depuis 192.168.1.20", texte);
        Assert.Contains("API en veille : rôle publié veille", texte);
        Assert.Contains("Clé de scellement : présente, empreinte 0123456789abcdef", texte);
        Assert.Contains("Clé des jetons : empreinte fedcba9876543210", texte);
        Assert.Contains("Clé des jetons DIFFÉRENTE de celle du principal (aaaaaaaaaaaaaaaa)", texte);
        Assert.Contains("Clé entre serveurs : empreinte 00112233445566ff", texte);
        Assert.Contains("Imprimantes : Ticket, Étiquettes", texte);
        Assert.Contains("joignable", texte);
        Assert.Contains("INJOIGNABLE", texte);
        Assert.Contains("secrets sont encore en variables d'environnement machine", texte);
        Assert.DoesNotContain("valeur-secrete-machine", texte);
        Assert.Contains("    chifa = true", texte);
        Assert.Contains("    mdn = false", texte);
        Assert.DoesNotContain(b.Lanceur.Requetes, r => r.Contains("INSERT INTO serveur_officine"));
        Assert.Single(b.Saisie.Invites);   // seul le superutilisateur local est demandé : pas le compte de l'API
    }

    [Fact]
    public async Task Verifier_inscrit_le_releve_sur_le_principal_par_des_variables_psql_jamais_colles_dans_le_sql()
    {
        var b = Creer();
        var i = PreparerSecond(b);
        b.Lanceur.Reponses.Clear();
        b.Lanceur.Reponses.Add(("SELECT pg_is_in_recovery()", "f"));
        b.Saisie.Secrets.Enqueue("mot-de-passe-super-0001");
        b.Saisie.Secrets.Enqueue("mot-de-passe-app-0003");
        Assert.Equal(0, await Lancer(b, "verifier-second-serveur", "--Principal", "192.168.1.20", "--DossierApi", i.DossierApi, "--PgBin", _tmp));
        var insertion = Assert.Single(b.Lanceur.De("psql.exe"), a => a.Entree!.Contains("INSERT INTO serveur_officine"));
        Assert.Contains("\\set nom 'SERVEUR1'", insertion.Entree);
        Assert.Contains("\\set second 'false'", insertion.Entree);
        Assert.Equal("mot-de-passe-app-0003", insertion.Environnement!["PGPASSWORD"]);
        Assert.Equal("192.168.1.20", insertion.Arguments[insertion.Arguments.ToList().IndexOf("-h") + 1]);
        Assert.Equal("pharma_app", insertion.Arguments[insertion.Arguments.ToList().IndexOf("-U") + 1]);
        Assert.DoesNotContain("mot-de-passe", b.Sortie.Tout);
    }

    // ---- partager-ged ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Partager_essai_n_ecrit_rien_ni_compte_ni_droit_ni_partage_ni_regle()
    {
        var b = Creer();
        var ged = Dossier("ged");
        b.Systeme.Admin = false;
        Assert.Equal(0, await Lancer(b, "partager-ged", "--AdresseSecond", "192.168.1.21", "--DossierGed", ged, "--Essai"));
        Assert.Empty(b.Comptes.Crees);
        Assert.Empty(b.Partages.Journal);
        Assert.Empty(b.PareFeu.Journal);
        Assert.Empty(b.Lanceur.De("icacls.exe"));
        Assert.Contains("[SIMULATION]", b.Sortie.Tout);
        Assert.Contains("seraient remplacée(s)", b.Sortie.Tout.Replace("remplacée(s)", "seraient remplacée(s)"));
        Assert.Empty(b.Saisie.Invites);   // aucun mot de passe demandé en simulation
    }

    [Fact]
    public async Task Partager_cree_le_compte_le_droit_ntfs_en_lecture_le_partage_en_lecture_seule_et_la_regle_445()
    {
        var b = Creer();
        var ged = Dossier("ged");
        const string mdp = "mot-de-passe-copie-0004";
        b.Saisie.Secrets.Enqueue(mdp);
        b.Saisie.Secrets.Enqueue(mdp);
        Assert.Equal(0, await Lancer(b, "partager-ged", "--AdresseSecond", "192.168.1.21", "--DossierGed", ged + "\\"));
        Assert.Equal(mdp, b.Comptes.Crees["PharmaGedCopie"]);
        var icacls = Assert.Single(b.Lanceur.De("icacls.exe"));
        Assert.Equal([ged, "/grant", "PharmaGedCopie:(OI)(CI)RX"], icacls.Arguments);
        Assert.Equal([$"creer PharmaGED$ {ged} PharmaGedCopie"], b.Partages.Journal);
        Assert.Equal(("Tracodex SMB 445 GED (2e serveur)", 445, "192.168.1.21"), Assert.Single(b.PareFeu.Ajoutees));
        Assert.DoesNotContain(mdp, b.Sortie.Tout);
        Assert.All(b.Lanceur.Appels, a => Assert.DoesNotContain(a.Arguments, x => x.Contains(mdp)));
        Assert.DoesNotContain("AVERTISSEMENT", b.Sortie.Tout);
        Assert.Contains("copier-ged.ps1 -Source \\\\<IP de ce serveur>\\PharmaGED$ -Essai", b.Sortie.Tout);
    }

    [Fact]
    public async Task Partager_refuse_un_mot_de_passe_court_ou_deux_saisies_differentes_sans_rien_creer()
    {
        var b = Creer();
        var ged = Dossier("ged");
        b.Saisie.Secrets.Enqueue("court");
        Assert.Equal(1, await Lancer(b, "partager-ged", "--AdresseSecond", "192.168.1.21", "--DossierGed", ged));
        Assert.Contains("trop court", b.Sortie.Erreurs.Single());
        b.Saisie.Secrets.Enqueue("mot-de-passe-copie-0004");
        b.Saisie.Secrets.Enqueue("mot-de-passe-copie-0005");
        Assert.Equal(1, await Lancer(b, "partager-ged", "--AdresseSecond", "192.168.1.21", "--DossierGed", ged));
        Assert.Contains("différentes", b.Sortie.Erreurs.Last());
        Assert.Empty(b.Comptes.Crees);
        Assert.Empty(b.Partages.Journal);
        Assert.Empty(b.PareFeu.Journal);
    }

    [Fact]
    public async Task Partager_signale_tout_autre_compte_qui_aurait_acces_au_partage()
    {
        var b = Creer();
        var ged = Dossier("ged");
        b.Comptes.Existants.Add("PharmaGedCopie");
        b.Partages.AccesDonnes.Add(new AccesPartage("Tout le monde", "Read"));
        b.Partages.AccesDonnes.Add(new AccesPartage("SERVEUR1\\PharmaGedCopie", "Change"));
        Assert.Equal(0, await Lancer(b, "partager-ged", "--AdresseSecond", "192.168.1.21", "--DossierGed", ged));
        Assert.Contains("donne un droit à « Tout le monde » (Read)", b.Sortie.Tout);
        Assert.Contains("donne « Change » à PharmaGedCopie : seul « Read » est admis", b.Sortie.Tout);
        Assert.Empty(b.Comptes.Crees);   // le compte existait : gardé tel quel
    }

    [Fact]
    public async Task Partager_retirer_supprime_partages_et_regle_sans_toucher_aux_documents()
    {
        var b = Creer();
        var ged = Dossier("ged");
        File.WriteAllText(Path.Combine(ged, "document.pdf"), "x");
        b.Partages.Existants["PharmaGED$"] = ged;
        b.PareFeu.Existantes.Add(new ReglePareFeu(PartagerGed.NomRegle, true, true, true, "TCP", ["445"], ["192.168.1.21"]));
        Assert.Equal(0, await Lancer(b, "partager-ged", "--AdresseSecond", "192.168.1.21", "--DossierGed", ged, "--Retirer"));
        Assert.Empty(b.Partages.Existants);
        Assert.Empty(b.PareFeu.Existantes);
        Assert.True(File.Exists(Path.Combine(ged, "document.pdf")));
        Assert.Empty(b.Comptes.Crees);
    }

    [Theory]
    [InlineData("C:\\")]
    public async Task Partager_refuse_une_racine_de_disque(string dossier)
    {
        var b = Creer();
        Assert.Equal(1, await Lancer(b, "partager-ged", "--AdresseSecond", "192.168.1.21", "--DossierGed", dossier));
        Assert.Contains("racine de disque", b.Sortie.Erreurs.Single());
        Assert.Empty(b.Partages.Journal);
    }

    // ---- copier-ged ----------------------------------------------------------------------------------------------------------------

    private sealed class EssaiLocal
    {
        public string Racine { get; }
        public string Source => Path.Combine(Racine, "source");
        public string Destination => Path.Combine(Racine, "destination");
        public string Journaux => Path.Combine(Racine, "journaux");
        public string Repere => Path.Combine(Journaux, "derniere-copie-ged.txt");

        public EssaiLocal(string racine)
        {
            Racine = racine;
            Directory.CreateDirectory(Path.Combine(Source, "sous-dossier"));
            Directory.CreateDirectory(Destination);
            Directory.CreateDirectory(Journaux);
            Depose("a.txt");
            Depose(Path.Combine("sous-dossier", "b.txt"));
        }

        public void Depose(string nom) => File.WriteAllText(Path.Combine(Source, nom), "contenu " + nom);
        public bool Copie(string nom) => File.Exists(Path.Combine(Destination, nom));
        public string Journal => Directory.GetFiles(Journaux, "copie-ged-*.log").Select(File.ReadAllText).FirstOrDefault() ?? "";
        public int Lignes(string motif) => Journal.Split('\n').Count(l => l.Contains(motif));
    }

    private static bool RobocopyPossible => OperatingSystem.IsWindows() && File.Exists(Path.Combine(Environment.SystemDirectory, "robocopy.exe"));

    private Task<int> Copier(Banc b, EssaiLocal e, string? source = null, params string[] options) =>
        Lancer(b, "copier-ged", ["--Source", source ?? e.Source, "--Destination", e.Destination, "--DossierJournaux", e.Journaux, "--Tentatives", "0", "--AttenteSecondes", "1",
            "--PgBin", Path.Combine(e.Racine, "sans-postgresql"), .. options]);

    private static void DerniereCopieIlYa(Banc b, EssaiLocal e, double minutes, string lecture = "ok") =>
        File.WriteAllLines(e.Repere, [$"lecture={lecture}", "copie=" + b.Systeme.Heure.ToUniversalTime().AddMinutes(-minutes).ToString("o")]);

    private Banc BancRobocopy()
    {
        var b = Creer();
        b.Lanceur.RobocopieReel = true;
        b.Lanceur.CodePsql = 2;   // sans base : réglage illisible, défaut 5 minutes
        b.Lanceur.ErreurPsql = "psql: connexion refusée";
        b.Systeme.Heure = DateTime.Now;
        return b;
    }

    [Fact]
    public async Task Copier_premiere_copie_puis_rien_avant_N_minutes_puis_copie_quand_N_est_passe()
    {
        if (!RobocopyPossible) return;   // Windows et robocopy requis
        var b = BancRobocopy();
        var e = new EssaiLocal(_tmp);

        // Aucun repère : copie immédiate (réglage illisible : 5 minutes par défaut), repère écrit
        Assert.Equal(0, await Copier(b, e));
        Assert.True(e.Copie("a.txt")); Assert.True(e.Copie(Path.Combine("sous-dossier", "b.txt")));
        Assert.True(File.Exists(e.Repere));
        Assert.Contains("fréquence : 5 min (défaut : réglage illisible)", e.Journal);
        Assert.Contains("Réglage de l'application illisible", b.Sortie.Tout);

        // Juste après : rien (le nouveau fichier n'est pas copié) ; aucune ligne de copie en plus dans le journal
        e.Depose("c.txt");
        var copies = e.Lignes("| GED |");
        Assert.Equal(0, await Copier(b, e));
        Assert.False(e.Copie("c.txt"));
        Assert.Equal(copies, e.Lignes("| GED |"));
        Assert.Contains("Pas encore l'heure", b.Sortie.Tout);

        // 4 minutes écoulées, fréquence de 5 minutes (défaut) : toujours rien
        DerniereCopieIlYa(b, e, 4, "echec");
        Assert.Equal(0, await Copier(b, e));
        Assert.False(e.Copie("c.txt"));

        // 6 minutes écoulées : copie
        DerniereCopieIlYa(b, e, 6, "echec");
        Assert.Equal(0, await Copier(b, e));
        Assert.True(e.Copie("c.txt"));
    }

    [Fact]
    public async Task Copier_reglage_N_impose_copie_immediate_et_bornes()
    {
        if (!RobocopyPossible) return;
        var b = BancRobocopy();
        var e = new EssaiLocal(_tmp);
        Assert.Equal(0, await Copier(b, e, null, "--Maintenant"));
        Assert.True(e.Copie("a.txt"));
        Assert.Contains("copie immédiate (-Maintenant)", e.Journal);

        // Réglage simulé à 1 minute : 30 secondes écoulées -> rien ; 2 minutes -> copie
        e.Depose("d.txt"); DerniereCopieIlYa(b, e, 0.5);
        Assert.Equal(0, await Copier(b, e, null, "--ToutesLesMinutes", "1"));
        Assert.False(e.Copie("d.txt"));
        DerniereCopieIlYa(b, e, 2);
        Assert.Equal(0, await Copier(b, e, null, "--ToutesLesMinutes", "1"));
        Assert.True(e.Copie("d.txt"));

        // Réglage simulé à 60 minutes : 59 minutes écoulées -> rien ; -Maintenant l'emporte et copie quand même
        e.Depose("f.txt"); DerniereCopieIlYa(b, e, 59);
        Assert.Equal(0, await Copier(b, e, null, "--ToutesLesMinutes", "60"));
        Assert.False(e.Copie("f.txt"));
        Assert.Equal(0, await Copier(b, e, null, "--ToutesLesMinutes", "60", "--Maintenant"));
        Assert.True(e.Copie("f.txt"));

        // Valeur hors bornes : refus avant toute copie
        Assert.Equal(1, await Copier(b, e, null, "--ToutesLesMinutes", "61"));
    }

    [Fact]
    public async Task Copier_ne_supprime_jamais_et_une_source_injoignable_est_retentee_apres_N_minutes_seulement()
    {
        if (!RobocopyPossible) return;
        var b = BancRobocopy();
        var e = new EssaiLocal(_tmp);
        Assert.Equal(0, await Copier(b, e, null, "--Maintenant"));
        File.Delete(Path.Combine(e.Source, "a.txt"));           // supprimé à la source : reste à la destination
        e.Depose("g.txt");
        Assert.Equal(0, await Copier(b, e, null, "--Maintenant"));
        Assert.True(e.Copie("a.txt")); Assert.True(e.Copie("g.txt"));

        // Source injoignable : refus (code 1), repère de copie conservé, nouvelle tentative seulement après N minutes
        var absente = e.Source + "-absente";
        DerniereCopieIlYa(b, e, 10);
        Assert.Equal(1, await Copier(b, e, absente, "--ToutesLesMinutes", "5"));
        Assert.Contains("source injoignable", e.Journal);
        var refus = e.Lignes("REFUS");
        Assert.Equal(0, await Copier(b, e, absente, "--ToutesLesMinutes", "5"));   // une minute après : pas de nouveau refus
        Assert.Equal(refus, e.Lignes("REFUS"));
        var repere = File.ReadAllText(e.Repere);
        Assert.Contains("copie=", repere);
        Assert.Contains("echec=", repere);
    }

    [Fact]
    public async Task Copier_essai_n_ecrit_ni_fichier_ni_journal_ni_repere()
    {
        if (!RobocopyPossible) return;
        var b = BancRobocopy();
        var e = new EssaiLocal(_tmp);
        Assert.Equal(0, await Copier(b, e, null, "--Essai"));
        Assert.False(e.Copie("a.txt"));
        Assert.Empty(Directory.GetFiles(e.Journaux));
        Assert.Contains("Simulation terminée : rien n'a été écrit.", b.Sortie.Tout);
        Assert.Contains("/L", b.Lanceur.De("robocopy.exe").Single().Arguments);
        Assert.DoesNotContain(b.Lanceur.De("robocopy.exe").Single().Arguments, a => a is "/MIR" or "/PURGE" or "/MOV" or "/MOVE");
    }

    [Fact]
    public async Task Copier_refuse_les_racines_les_dossiers_imbriques_et_les_parametres_invalides_avec_le_code_1()
    {
        var b = Creer();
        var e = new EssaiLocal(_tmp);
        Assert.Equal(1, await Copier(b, e, "C:\\"));
        Assert.Equal(1, await Copier(b, e, "\\\\serveur"));
        Assert.Equal(1, await Copier(b, e, Path.Combine(e.Destination, "dedans")));
        Assert.Equal(1, await Copier(b, e, e.Source, "--Tentatives", "11"));
        Assert.Equal(1, await Copier(b, e, e.Source, "--AttenteSecondes", "0"));
        Assert.Equal(1, await Copier(b, e, e.Source, "--Installer", "--Desinstaller"));
        Assert.Equal(1, await Copier(b, e, e.Source, "--Installer", "--Maintenant"));
        Assert.Equal(1, await Copier(b, e, e.Source, "--Compte", "Mauvais Compte;"));
        Assert.Equal(1, await Copier(b, e, e.Source, "--SourceOrdonnances", e.Source));
        Assert.Empty(b.Lanceur.De("robocopy.exe"));
        Assert.Empty(b.Planificateur.Taches);
    }

    [Fact]
    public async Task Copier_code_2_si_robocopy_signale_des_fichiers_non_copies_et_le_repere_garde_l_echec()
    {
        var b = Creer();
        b.Lanceur.CodePsql = 2;
        var e = new EssaiLocal(_tmp);
        b.Lanceur.Autre = d => Path.GetFileName(d.Executable) == "robocopy.exe" ? new ResultatProcessus(8, [], []) : null;
        Assert.Equal(2, await Copier(b, e, null, "--Maintenant"));
        Assert.Contains("ECHEC (code robocopy 8)", e.Journal);
        Assert.Contains("echec=", File.ReadAllText(e.Repere));
        Assert.DoesNotContain("copie=", File.ReadAllText(e.Repere));
    }

    [Fact]
    public async Task Copier_installer_essai_ne_cree_ni_tache_ni_compte_ni_droit()
    {
        var b = Creer();
        b.Lanceur.CodePsql = 2;
        var e = new EssaiLocal(_tmp);
        b.Systeme.Admin = false;
        Assert.Equal(0, await Copier(b, e, null, "--Installer", "--Essai"));
        Assert.Empty(b.Planificateur.Taches);
        Assert.Empty(b.Comptes.Crees);
        Assert.Empty(b.Lanceur.De("icacls.exe"));
        Assert.Empty(b.Saisie.Invites);
        Assert.Contains("aucune tâche, aucun compte, aucun droit", b.Sortie.Tout);
        Assert.Contains("outil copier-ged --Source", b.Sortie.Tout);
    }

    [Fact]
    public async Task Copier_installer_cree_le_compte_dedie_les_droits_de_modification_et_la_tache_qui_relance_l_outil_sans_mot_de_passe()
    {
        var b = Creer();
        b.Lanceur.CodePsql = 2;
        var e = new EssaiLocal(_tmp);
        const string mdp = "mot-de-passe-copie-0004";
        b.Saisie.Secrets.Enqueue(mdp);
        b.Saisie.Secrets.Enqueue(mdp);
        Directory.CreateDirectory(Path.GetDirectoryName(b.Exe)!);
        Assert.Equal(0, await Copier(b, e, null, "--Installer"));
        Assert.Equal(mdp, b.Comptes.Crees["PharmaGedCopie"]);
        var droits = b.Lanceur.De("icacls.exe").Select(a => a.Arguments).ToList();
        Assert.Equal(3, droits.Count);
        Assert.Equal([e.Destination, "/grant", "PharmaGedCopie:(OI)(CI)M"], droits[0]);
        Assert.Equal([e.Journaux, "/grant", "PharmaGedCopie:(OI)(CI)M"], droits[1]);
        // Le dossier de l'API est fermé aux utilisateurs (2026-12-13) : la tâche lit et exécute Tracodex.Api.exe par ce droit explicite
        Assert.Equal([Path.GetDirectoryName(b.Exe)!, "/grant", "PharmaGedCopie:(OI)(CI)RX"], droits[2]);
        var (tache, motDePasse) = Assert.Single(b.Planificateur.Taches).Value;
        Assert.Equal(mdp, motDePasse);
        Assert.Equal(b.Exe, tache.Executable);
        Assert.Equal("SERVEUR1\\PharmaGedCopie", tache.Compte);
        Assert.Equal(1, tache.Minutes);
        Assert.StartsWith("outil copier-ged --Source ", tache.Arguments);
        Assert.Contains($"--Destination \"{e.Destination}\"", tache.Arguments);
        Assert.DoesNotContain(mdp, tache.Arguments);
        Assert.DoesNotContain("--Maintenant", tache.Arguments);
        Assert.DoesNotContain("--ToutesLesMinutes", tache.Arguments);
        Assert.DoesNotContain(mdp, b.Sortie.Tout);
        Assert.All(b.Lanceur.Appels, a => Assert.DoesNotContain(a.Arguments, x => x.Contains(mdp)));
        // La ligne de la tâche se relit par l'outil lui-même (mêmes paramètres)
        var relus = ArgumentsOutil.Analyser(SplitLigne(tache.Arguments).Skip(2), ProgrammeOutil.Commandes.First(c => c.Nom == "copier-ged").Parametres);
        Assert.Equal(e.Source, relus.Texte("Source"));
        Assert.Equal(e.Journaux, relus.Texte("DossierJournaux"));

        // Désinstallation : la tâche part, le compte et les fichiers restent
        Assert.Equal(0, await Copier(b, e, null, "--Desinstaller"));
        Assert.Empty(b.Planificateur.Taches);
        Assert.True(b.Comptes.Existe("PharmaGedCopie"));
    }

    private static List<string> SplitLigne(string ligne)
    {
        var morceaux = new List<string>();
        var courant = new StringBuilder();
        var guillemets = false;
        foreach (var c in ligne)
        {
            if (c == '"') guillemets = !guillemets;
            else if (c == ' ' && !guillemets) { if (courant.Length > 0) morceaux.Add(courant.ToString()); courant.Clear(); }
            else courant.Append(c);
        }
        if (courant.Length > 0) morceaux.Add(courant.ToString());
        return morceaux;
    }

    [Fact]
    public async Task Copier_installer_refuse_un_mot_de_passe_court_un_executable_inattendu_ou_un_guillemet()
    {
        var b = Creer();
        b.Lanceur.CodePsql = 2;
        var e = new EssaiLocal(_tmp);
        b.Saisie.Secrets.Enqueue("court");
        Assert.Equal(1, await Copier(b, e, null, "--Installer"));
        Assert.Contains("trop court", b.Sortie.Erreurs.Last());
        Assert.Empty(b.Planificateur.Taches);
        Assert.Empty(b.Comptes.Crees);

        var autre = new Banc(_tmp);
        var sansExe = new ContexteOutil(autre.Sortie, b.Lanceur, autre.Systeme, autre.Saisie, new JournalSimule())
        {
            Plateforme = autre.Plateforme,
            PareFeu = autre.PareFeu,
            Planificateur = autre.Planificateur,
            Comptes = autre.Comptes,
            Partages = autre.Partages,
            Certificats = autre.Certificats,
            ExecutableOutil = Path.Combine(_tmp, "dotnet.exe"),
            Droits = new DroitsIgnores(),
        };
        Assert.Equal(1, await ProgrammeOutil.ExecuterAsync(["outil", "copier-ged", "--Source", e.Source, "--Destination", e.Destination, "--DossierJournaux", e.Journaux, "--Installer"], sansExe, CancellationToken.None));
        Assert.Contains("relancer Tracodex.Api.exe", autre.Sortie.Erreurs.Single());

        Assert.Equal(1, await Copier(b, e, e.Source, "--Installer", "--Base", "tracodex", "--HoteBase", "h\"ote"));
        Assert.Empty(b.Planificateur.Taches);
    }

    // ---- autoriser-lecture-copie-ged ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Autoriser_lecture_pose_sspi_avant_les_autres_regles_retire_trust_garde_des_copies_et_recharge()
    {
        var b = Creer();
        var hba = FichierHba("# En-tête", "", "host all all 127.0.0.1/32 scram-sha-256", "host tracodex pharma_ged_lecture 127.0.0.1/32 trust");
        var ident = Path.Combine(Path.GetDirectoryName(hba)!, "pg_ident.conf");
        File.WriteAllLines(ident, ["# MAP"], new UTF8Encoding(false));
        Postgres(b, hba, ident, roleExiste: true);
        b.Lanceur.Reponses.Insert(0, ("information_schema.columns", "1"));
        b.Saisie.Secrets.Enqueue("mot-de-passe-super-0001");
        Assert.Equal(0, await Lancer(b, "autoriser-lecture-copie-ged", "--PgBin", _tmp));

        var lignes = File.ReadAllLines(hba);
        Assert.Equal("# En-tête", lignes[0]);
        Assert.DoesNotContain(lignes, l => l.Contains("trust"));
        var sspi = lignes.Select((l, n) => (l, n)).Where(x => x.l.Contains("sspi")).Select(x => x.n).ToList();
        Assert.Equal(2, sspi.Count);
        var toutes = Array.FindIndex(lignes, l => l.StartsWith("host all all"));
        Assert.True(sspi.All(n => n < toutes), "Les lignes sspi doivent précéder les autres règles.");
        Assert.Contains(lignes, l => l.StartsWith("host    tracodex    pharma_ged_lecture    127.0.0.1/32    sspi    map=pharma_ged_copie"));
        Assert.Contains(lignes, l => l.StartsWith("host    tracodex    pharma_ged_lecture    ::1/128"));
        Assert.DoesNotContain(lignes, l => l.Contains("0.0.0.0"));
        Assert.Contains("pharma_ged_copie    PharmaGedCopie@SERVEUR1    pharma_ged_lecture", File.ReadAllText(ident));
        Assert.False(File.ReadAllBytes(hba).AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.False(File.ReadAllBytes(ident).AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(hba)!, "pg_hba.conf.avant-lecture-copie-ged-*"));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(hba)!, "pg_ident.conf.avant-lecture-copie-ged-*"));
        Assert.Contains(b.Lanceur.Requetes, r => r.Contains("pg_reload_conf()"));
        Assert.Empty(b.Lanceur.Sc("start"));   // aucun redémarrage

        // Deuxième passage : rien à refaire
        var apres = Creer();
        Postgres(apres, hba, ident, roleExiste: true);
        apres.Lanceur.Reponses.Insert(0, ("information_schema.columns", "1"));
        var avant = File.ReadAllText(hba);
        Assert.Equal(0, await Lancer(apres, "autoriser-lecture-copie-ged", "--PgBin", _tmp));
        Assert.Equal(avant, File.ReadAllText(hba));
        Assert.Contains("déjà présentes", apres.Sortie.Tout);
        Assert.DoesNotContain(apres.Lanceur.Requetes, r => r.Contains("pg_reload_conf()"));
    }

    [Fact]
    public async Task Autoriser_lecture_remet_les_fichiers_d_origine_si_postgresql_refuse_la_configuration()
    {
        var b = Creer();
        var hba = FichierHba("host all all 127.0.0.1/32 scram-sha-256");
        var ident = Path.Combine(Path.GetDirectoryName(hba)!, "pg_ident.conf");
        File.WriteAllLines(ident, ["# MAP"], new UTF8Encoding(false));
        var avantHba = File.ReadAllText(hba);
        var avantIdent = File.ReadAllText(ident);
        Postgres(b, hba, ident, roleExiste: true);
        b.Lanceur.Reponses.Insert(0, ("count(*) FROM pg_hba_file_rules", "2"));
        Assert.Equal(1, await Lancer(b, "autoriser-lecture-copie-ged", "--PgBin", _tmp));
        Assert.Equal(avantHba, File.ReadAllText(hba));
        Assert.Equal(avantIdent, File.ReadAllText(ident));
        Assert.Contains("fichiers d'origine remis", b.Sortie.Erreurs.Single());
        Assert.Equal(2, b.Lanceur.Requetes.Count(r => r.Contains("pg_reload_conf()")));   // rechargement, puis rechargement après la remise
    }

    [Fact]
    public async Task Autoriser_lecture_essai_n_ecrit_rien_et_le_role_est_cree_sans_mot_de_passe_sur_le_principal()
    {
        var b = Creer();
        var hba = FichierHba("host all all 127.0.0.1/32 scram-sha-256");
        var ident = Path.Combine(Path.GetDirectoryName(hba)!, "pg_ident.conf");
        Postgres(b, hba, ident);
        b.Systeme.Admin = false;
        var avant = File.ReadAllText(hba);
        Assert.Equal(0, await Lancer(b, "autoriser-lecture-copie-ged", "--PgBin", _tmp, "--Essai"));
        Assert.Equal(avant, File.ReadAllText(hba));
        Assert.False(File.Exists(ident));
        Assert.DoesNotContain(b.Lanceur.Requetes, r => r.Contains("\\gexec"));

        var reel = Creer();
        Postgres(reel, hba, ident);
        reel.Lanceur.Reponses.Insert(0, ("information_schema.columns", "1"));
        Assert.Equal(0, await Lancer(reel, "autoriser-lecture-copie-ged", "--PgBin", _tmp));
        var creation = reel.Lanceur.Requetes.Single(r => r.Contains("CREATE ROLE"));
        Assert.Contains("NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION CONNECTION LIMIT 5", creation);
        Assert.DoesNotContain("PASSWORD", creation);
        Assert.Contains(reel.Lanceur.Requetes, r => r.Contains("GRANT SELECT (ged_copie_minutes) ON public.surveillance_replication"));
        Assert.DoesNotContain(reel.Lanceur.Requetes, r => r.Contains("GRANT ALL") || r.Contains("GRANT INSERT"));
    }

    [Fact]
    public async Task Autoriser_lecture_sur_un_second_serveur_ne_cree_pas_le_role_et_avertit_s_il_manque()
    {
        var b = Creer();
        var hba = FichierHba("host all all 127.0.0.1/32 scram-sha-256");
        Postgres(b, hba, Path.Combine(Path.GetDirectoryName(hba)!, "pg_ident.conf"), recovery: true, roleExiste: false);
        Assert.Equal(0, await Lancer(b, "autoriser-lecture-copie-ged", "--PgBin", _tmp, "--Essai"));
        Assert.DoesNotContain(b.Lanceur.Requetes, r => r.Contains("CREATE ROLE"));
        Assert.Contains("Rôle pharma_ged_lecture absent", b.Sortie.Tout);
    }

    // ---- Services ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Les_services_sont_lus_par_sc_exe_sans_chaine_de_commande()
    {
        var b = Creer();
        PreparerSecond(b);
        Assert.Equal(["postgresql-x64-16"], await ServicesWindows.ListerAsync(b.C, "postgresql", CancellationToken.None));
        Assert.Equal("Auto", await ServicesWindows.ModeDemarrageAsync(b.C, "postgresql-x64-16", CancellationToken.None));
        Assert.Equal("Manual", await ServicesWindows.ModeDemarrageAsync(b.C, "Tracodex API", CancellationToken.None));
        Assert.Null(await ServicesWindows.ModeDemarrageAsync(b.C, "inconnu", CancellationToken.None));
        Assert.Equal(Path.Combine(_tmp, "pg-data"), await OutilsSecondServeur.DossierDonneesDuServiceAsync(b.C, "postgresql-x64-16", CancellationToken.None));
        await ServicesWindows.ConfigurerRelanceAsync(b.C, "Tracodex API", CancellationToken.None);
        Assert.Equal(["config", "Tracodex API", "start=", "auto"], b.Lanceur.Sc("config").Single().Arguments);
        Assert.All(b.Lanceur.De("sc.exe"), a => Assert.DoesNotContain(a.Arguments, x => x.Contains("start= auto")));   // jamais deux mots dans un seul argument
    }

    // ---- certificat_https -------------------------------------------------------------------------------------------------------------

    private sealed record Certs(string Api, string Export, string Coffre);

    private Certs DossiersCerts() => new(Dossier("api"), Path.Combine(_tmp, "export"), Dossier("coffre"));

    private const string PhraseCoffre = "phrase-du-coffre-uniquement-en-memoire";

    [Fact]
    public async Task Certificat_principal_whatif_ne_cree_rien()
    {
        var b = Creer();
        var d = DossiersCerts();
        Assert.Equal(0, await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Export, "--FichierSauvegardeAutorite", Path.Combine(d.Coffre, "autorite.pfx"),
            "--Adresses", "SERVEUR1", "192.168.1.21", "--PareFeu", "--WhatIf"));
        Assert.Empty(b.Certificats.My);
        Assert.Empty(Directory.GetFiles(d.Coffre));
        Assert.False(Directory.Exists(d.Export));
        Assert.False(File.Exists(Path.Combine(d.Api, "appsettings.Https.json")));
        Assert.Empty(b.PareFeu.Journal);
        Assert.Empty(b.Saisie.Invites);   // aucune phrase demandée en simulation
        var texte = b.Sortie.Tout;
        Assert.Contains("[SIMULATION] Noms et adresses du certificat : 127.0.0.1, 192.168.1.21, localhost, SERVEUR1", texte);
        Assert.Contains("L'autorité serait créée", texte);
        Assert.Contains("Configuration qui serait écrite", texte);
        Assert.Contains("\"Url\": \"https://0.0.0.0:5443\"", texte);
        Assert.Contains("Simulation terminée : rien n'a été modifié.", texte);
    }

    [Fact]
    public async Task Certificat_principal_cree_l_autorite_unique_son_pfx_protege_le_certificat_du_pc_la_configuration_et_l_export_public()
    {
        var b = Creer();
        var d = DossiersCerts();
        var pfx = Path.Combine(d.Coffre, "autorite.pfx");
        b.Saisie.Secrets.Enqueue(PhraseCoffre);
        b.Saisie.Secrets.Enqueue(PhraseCoffre);
        var code = await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Export, "--FichierSauvegardeAutorite", pfx, "--Adresses", "SERVEUR1", "192.168.1.21",
            "--NomsSupplementaires", "serveur.vpn", "--AdressesSupplementaires", "10.8.0.1", "--PareFeu");
        Assert.True(code == 0, b.Sortie.Tout);

        // Autorité : unique, RSA 3072, 10 ans, importée dans le magasin ; PFX de sauvegarde lisible seulement avec la phrase
        var autorite = Assert.Single(b.Certificats.My, c => c.Subject == FabriqueCertificats.SujetAutorite);
        Assert.True(FabriqueCertificats.EstAutorite(autorite));
        Assert.InRange((autorite.NotAfter - DateTime.Now).TotalDays, 3649, 3654);
        using (var relu = FabriqueCertificats.LirePfx(pfx, PhraseCoffre)) Assert.Equal(autorite.Thumbprint, relu.Thumbprint);
        Assert.Throws<ExceptionOutil>(() => FabriqueCertificats.LirePfx(pfx, "mauvaise-phrase"));
        // Certificat du PC : signé par l'autorité, avec les noms et adresses demandés, rien de deviné
        var serveur = Assert.Single(b.Certificats.My, c => c.Subject == FabriqueCertificats.SujetServeur);
        Assert.Equal(FabriqueCertificats.SujetAutorite, serveur.Issuer);
        var san = serveur.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Equal(["10.8.0.1", "127.0.0.1", "192.168.1.21"], san.EnumerateIPAddresses().Select(i => i.ToString()).Order());
        Assert.Equal(["localhost", "serveur.vpn", "SERVEUR1"], san.EnumerateDnsNames().Order(StringComparer.OrdinalIgnoreCase));
        // Configuration : http sur localhost seulement, https sur le réseau, certificat lu dans le magasin
        var config = File.ReadAllText(Path.Combine(d.Api, "appsettings.Https.json"));
        Assert.Contains("\"Url\": \"http://localhost:5080\"", config);
        Assert.Contains("\"Url\": \"https://0.0.0.0:5443\"", config);
        Assert.Contains("\"Location\": \"LocalMachine\"", config);
        Assert.DoesNotContain("0.0.0.0:5080", config);
        Assert.False(File.ReadAllBytes(Path.Combine(d.Api, "appsettings.Https.json")).AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        // Export public : certificat sans clé privée et empreinte
        using (var crt = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(d.Export, "autorite-pharmacie.crt"))) { Assert.False(crt.HasPrivateKey); Assert.Equal(autorite.Thumbprint, crt.Thumbprint); }
        Assert.Contains(FabriqueCertificats.Empreinte(autorite), File.ReadAllText(Path.Combine(d.Export, "empreinte-autorite-pharmacie.txt")));
        // Pare-feu : https seulement, profil Privé (par la commande), http jamais
        Assert.Equal(("Tracodex API (https 5443)", 5443, null), Assert.Single(b.PareFeu.Ajoutees));
        // Aucune phrase dans la sortie
        Assert.DoesNotContain(PhraseCoffre, b.Sortie.Tout);
        Assert.Equal(2, b.Saisie.Invites.Count);
    }

    [Fact]
    public async Task Certificat_principal_relance_reutilise_l_autorite_et_le_certificat_sans_rien_recreer()
    {
        var b = Creer();
        var d = DossiersCerts();
        b.Saisie.Secrets.Enqueue(PhraseCoffre);
        b.Saisie.Secrets.Enqueue(PhraseCoffre);
        string[] args = ["--DossierApi", d.Api, "--DossierExport", d.Export, "--FichierSauvegardeAutorite", Path.Combine(d.Coffre, "autorite.pfx"), "--Adresses", "SERVEUR1"];
        Assert.Equal(0, await Lancer(b, "certificat_https", args));
        var empreintes = b.Certificats.My.Select(c => c.Thumbprint).Order().ToList();
        // Sous Windows le nom convivial (marque) retrouve le certificat ; ailleurs le magasin simulé ne le porte pas
        if (!OperatingSystem.IsWindows()) return;
        b.Sortie.Lignes.Clear();
        // Le PFX existe déjà : la relance n'en demande pas un nouveau et ne le réécrit pas
        Assert.Equal(0, await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Export, "--Adresses", "SERVEUR1"));
        Assert.Equal(empreintes, b.Certificats.My.Select(c => c.Thumbprint).Order().ToList());
        Assert.Contains("Autorité de la pharmacie existante réutilisée", b.Sortie.Tout);
        Assert.Contains("Certificat du serveur existant réutilisé", b.Sortie.Tout);
    }

    [Fact]
    public async Task Certificat_principal_sans_pfx_a_la_premiere_execution_ou_pfx_dans_le_dossier_d_export_ou_existant_est_refuse()
    {
        var b = Creer();
        var d = DossiersCerts();
        Assert.Equal(1, await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Export));
        Assert.Contains("Première exécution", b.Sortie.Erreurs.Last());
        Assert.Equal(1, await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Coffre, "--FichierSauvegardeAutorite", Path.Combine(d.Coffre, "a.pfx")));
        Assert.Contains("ne doit pas être rangé avec le certificat public", b.Sortie.Erreurs.Last());
        Assert.Equal(1, await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Export, "--FichierSauvegardeAutorite", Path.Combine(d.Coffre, "a.txt")));
        Assert.Contains("doit se terminer par .pfx", b.Sortie.Erreurs.Last());
        File.WriteAllText(Path.Combine(d.Coffre, "existe.pfx"), "x");
        Assert.Equal(1, await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Export, "--FichierSauvegardeAutorite", Path.Combine(d.Coffre, "existe.pfx")));
        Assert.Contains("rien n'est écrasé", b.Sortie.Erreurs.Last());
        Assert.Equal(1, await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Export, "--FichierSauvegardeAutorite", Path.Combine(_tmp, "absent", "a.pfx")));
        Assert.Contains("Dossier introuvable", b.Sortie.Erreurs.Last());
        Assert.Empty(b.Certificats.My);
        // Phrase courte ou saisies différentes : rien n'est écrit
        b.Saisie.Secrets.Enqueue("courte");
        Assert.Equal(1, await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Export, "--FichierSauvegardeAutorite", Path.Combine(d.Coffre, "a.pfx")));
        b.Saisie.Secrets.Enqueue(PhraseCoffre);
        b.Saisie.Secrets.Enqueue(PhraseCoffre + "x");
        Assert.Equal(1, await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Export, "--FichierSauvegardeAutorite", Path.Combine(d.Coffre, "a.pfx")));
        Assert.Contains("différentes", b.Sortie.Erreurs.Last());
        Assert.False(File.Exists(Path.Combine(d.Coffre, "a.pfx")));
        Assert.Empty(b.Certificats.My);
    }

    /// <summary>Autorité fabriquée à l'avance et rangée dans le magasin simulé, avec son PFX de coffre.</summary>
    private (X509Certificate2 Autorite, string Pfx) AutoriteDuCoffre(Banc b, string coffre)
    {
        var autorite = FabriqueCertificats.NouvelleAutorite(FabriqueCertificats.SujetAutorite);
        var pfx = Path.Combine(coffre, "autorite.pfx");
        File.WriteAllBytes(pfx, autorite.Export(X509ContentType.Pfx, PhraseCoffre));
        return (autorite, pfx);
    }

    [Fact]
    public async Task Certificat_pour_autre_pc_ecrit_un_pfx_protege_signe_par_l_autorite_sans_toucher_au_magasin_ni_a_la_configuration()
    {
        var b = Creer();
        var d = DossiersCerts();
        var (autorite, _) = AutoriteDuCoffre(b, d.Coffre);
        b.Certificats.My.Add(autorite);
        var sortie = Path.Combine(d.Coffre, "certificat-secours.pfx");
        b.Saisie.Secrets.Enqueue("phrase-du-secours-0123456789");
        b.Saisie.Secrets.Enqueue("phrase-du-secours-0123456789");
        Assert.Equal(0, await Lancer(b, "certificat_https", "--CertificatPourAutrePc", "--NomsAutrePc", "SECOURS", "--AdressesAutrePc", "192.168.1.30", "--FichierCertificat", sortie));
        Assert.Single(b.Certificats.My);   // l'autorité seule : le certificat de l'autre PC n'est pas importé ici
        using var lu = FabriqueCertificats.LirePfx(sortie, "phrase-du-secours-0123456789");
        Assert.True(lu.HasPrivateKey);
        Assert.Equal(FabriqueCertificats.SujetServeur, lu.Subject);
        Assert.Equal(autorite.Subject, lu.Issuer);
        var san = lu.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Contains("SECOURS", san.EnumerateDnsNames());
        Assert.Contains(System.Net.IPAddress.Parse("192.168.1.30"), san.EnumerateIPAddresses());
        Assert.DoesNotContain("SERVEUR1", san.EnumerateDnsNames());
        Assert.Empty(b.PareFeu.Journal);
        Assert.Empty(Directory.GetFiles(d.Api));
        Assert.DoesNotContain("phrase-du-secours", b.Sortie.Tout);

        // Le fichier existe déjà : rien n'est écrasé
        Assert.Equal(1, await Lancer(b, "certificat_https", "--CertificatPourAutrePc", "--NomsAutrePc", "SECOURS", "--FichierCertificat", sortie));
        Assert.Contains("Le fichier existe déjà", b.Sortie.Erreurs.Last());
        // Rien n'est deviné : au moins un nom ou une adresse ; une adresse n'est pas un nom
        Assert.Equal(1, await Lancer(b, "certificat_https", "--CertificatPourAutrePc", "--FichierCertificat", Path.Combine(d.Coffre, "autre.pfx")));
        Assert.Contains("Rien n'est deviné", b.Sortie.Erreurs.Last());
        Assert.Equal(1, await Lancer(b, "certificat_https", "--CertificatPourAutrePc", "--NomsAutrePc", "192.168.1.30", "--FichierCertificat", Path.Combine(d.Coffre, "autre.pfx")));
        Assert.Equal(1, await Lancer(b, "certificat_https", "--CertificatPourAutrePc", "--AdressesAutrePc", "SECOURS", "--FichierCertificat", Path.Combine(d.Coffre, "autre.pfx")));
    }

    [Fact]
    public async Task Certificat_pour_autre_pc_sans_autorite_est_refuse_sauf_en_simulation_ou_elle_avertit()
    {
        var b = Creer();
        var d = DossiersCerts();
        var sortie = Path.Combine(d.Coffre, "certificat-secours.pfx");
        Assert.Equal(1, await Lancer(b, "certificat_https", "--CertificatPourAutrePc", "--NomsAutrePc", "SECOURS", "--FichierCertificat", sortie));
        Assert.Contains("Aucune autorité", b.Sortie.Erreurs.Last());
        Assert.Equal(0, await Lancer(b, "certificat_https", "--CertificatPourAutrePc", "--NomsAutrePc", "SECOURS", "--FichierCertificat", sortie, "--WhatIf"));
        Assert.Contains("Aucune autorité", b.Sortie.Tout);
        Assert.False(File.Exists(sortie));
    }

    [Fact]
    public async Task Certificat_restaurer_importe_l_autorite_du_coffre_refuse_un_autre_fichier_ou_une_autre_autorite_deja_presente()
    {
        var b = Creer();
        var d = DossiersCerts();
        var (autorite, pfx) = AutoriteDuCoffre(b, d.Coffre);
        b.Saisie.Secrets.Enqueue(PhraseCoffre);
        Assert.Equal(0, await Lancer(b, "certificat_https", "--RestaurerAutorite", "--FichierSauvegardeAutorite", pfx));
        var importee = Assert.Single(b.Certificats.My);
        Assert.Equal(autorite.Thumbprint, importee.Thumbprint);
        Assert.Contains("Aucune réinstallation n'est nécessaire sur les postes", b.Sortie.Tout);
        Assert.Contains(FabriqueCertificats.Empreinte(autorite), b.Sortie.Tout);

        // Déjà présente : rien à faire
        b.Saisie.Secrets.Enqueue(PhraseCoffre);
        Assert.Equal(0, await Lancer(b, "certificat_https", "--RestaurerAutorite", "--FichierSauvegardeAutorite", pfx));
        Assert.Single(b.Certificats.My);
        Assert.Contains("déjà présente", b.Sortie.Tout);

        // Une AUTRE autorité de même nom est déjà là : rien n'est écrasé
        var autre = Creer();
        autre.Certificats.My.Add(FabriqueCertificats.NouvelleAutorite(FabriqueCertificats.SujetAutorite));
        autre.Saisie.Secrets.Enqueue(PhraseCoffre);
        Assert.Equal(1, await Lancer(autre, "certificat_https", "--RestaurerAutorite", "--FichierSauvegardeAutorite", pfx));
        Assert.Contains("Rien n'est écrasé", autre.Sortie.Erreurs.Single());
        Assert.Single(autre.Certificats.My);

        // Mauvaise phrase, mauvais fichier
        var c = Creer();
        c.Saisie.Secrets.Enqueue("mauvaise-phrase");
        Assert.Equal(1, await Lancer(c, "certificat_https", "--RestaurerAutorite", "--FichierSauvegardeAutorite", pfx));
        Assert.Contains("phrase de passe incorrecte", c.Sortie.Erreurs.Single());
        Assert.Empty(c.Certificats.My);
        var serveurPfx = Path.Combine(d.Coffre, "serveur.pfx");
        File.WriteAllBytes(serveurPfx, FabriqueCertificats.NouveauServeur(autorite, ["localhost"], FabriqueCertificats.SujetServeur, 30).Export(X509ContentType.Pfx, PhraseCoffre));
        c.Saisie.Secrets.Enqueue(PhraseCoffre);
        Assert.Equal(1, await Lancer(c, "certificat_https", "--RestaurerAutorite", "--FichierSauvegardeAutorite", serveurPfx));
        Assert.Contains("n'est pas l'autorité de la pharmacie", c.Sortie.Erreurs.Last());
        Assert.Empty(c.Certificats.My);
    }

    [Fact]
    public async Task Certificat_importer_installe_le_certificat_du_pc_ecrit_la_configuration_sans_creer_d_autorite_et_avertit_si_le_nom_manque()
    {
        var b = Creer();
        var d = DossiersCerts();
        var (autorite, _) = AutoriteDuCoffre(b, d.Coffre);
        var pfx = Path.Combine(d.Coffre, "secours.pfx");
        File.WriteAllBytes(pfx, FabriqueCertificats.NouveauServeur(autorite, ["localhost", "127.0.0.1", "SECOURS", "192.168.1.30"], FabriqueCertificats.SujetServeur, 825).Export(X509ContentType.Pfx, PhraseCoffre));
        b.Saisie.Secrets.Enqueue(PhraseCoffre);
        b.Systeme.Env["COMPUTERNAME"] = "AUTRE-PC";
        b.Systeme.Adresses.Clear();
        b.Systeme.Adresses.Add("192.168.1.99");
        Assert.Equal(0, await Lancer(b, "certificat_https", "--Importer", "--FichierCertificat", pfx, "--DossierApi", d.Api, "--PareFeu"));
        Assert.DoesNotContain(b.Certificats.My, c => c.Subject == FabriqueCertificats.SujetAutorite);
        Assert.Equal(FabriqueCertificats.SujetServeur, Assert.Single(b.Certificats.My).Subject);
        Assert.True(File.Exists(Path.Combine(d.Api, "appsettings.Https.json")));
        Assert.Equal(("Tracodex API (https 5443)", 5443, null), Assert.Single(b.PareFeu.Ajoutees));
        // Ni le nom ni aucune adresse de ce PC ne figurent dans le certificat : avertissement (la boucle locale ne compte pas)
        Assert.Contains("Ni le nom ni aucune adresse de ce PC ne figure dans le certificat", b.Sortie.Tout);
        Assert.Contains("Aucune autorité n'a été créée sur ce PC", b.Sortie.Tout);
        Assert.DoesNotContain(PhraseCoffre, b.Sortie.Tout);

        // Le nom de ce PC figure dans le certificat : pas d'avertissement ; un fichier d'autorité est refusé
        var c = Creer();
        c.Systeme.Env["COMPUTERNAME"] = "SECOURS";
        c.Saisie.Secrets.Enqueue(PhraseCoffre);
        Assert.Equal(0, await Lancer(c, "certificat_https", "--Importer", "--FichierCertificat", pfx, "--DossierApi", d.Api));
        Assert.DoesNotContain("Ni le nom ni aucune adresse", c.Sortie.Tout);
        var d2 = Creer();
        d2.Saisie.Secrets.Enqueue(PhraseCoffre);
        Assert.Equal(1, await Lancer(d2, "certificat_https", "--Importer", "--FichierCertificat", Path.Combine(d.Coffre, "autorite.pfx"), "--DossierApi", d.Api));
        Assert.Contains("n'est pas un certificat de serveur", d2.Sortie.Erreurs.Single());
        Assert.Empty(d2.Certificats.My);
    }

    [Fact]
    public async Task Certificat_importer_whatif_n_importe_rien_et_ne_demande_aucune_phrase()
    {
        var b = Creer();
        var d = DossiersCerts();
        var pfx = Path.Combine(d.Coffre, "secours.pfx");
        File.WriteAllText(pfx, "contenu-quelconque");
        Assert.Equal(0, await Lancer(b, "certificat_https", "--Importer", "--FichierCertificat", pfx, "--DossierApi", d.Api, "--PareFeu", "--WhatIf"));
        Assert.Empty(b.Certificats.My);
        Assert.Empty(b.Saisie.Invites);
        Assert.False(File.Exists(Path.Combine(d.Api, "appsettings.Https.json")));
        Assert.Empty(b.PareFeu.Journal);
        Assert.Contains("Aucune autorité ne serait créée sur ce PC", b.Sortie.Tout);
    }

    [Fact]
    public async Task Certificat_ancienne_autorite_par_pc_est_signalee_et_jamais_supprimee()
    {
        var b = Creer();
        var d = DossiersCerts();
        var ancienne = FabriqueCertificats.NouvelleAutorite(FabriqueCertificats.SujetAutoriteAncienne);
        b.Certificats.My.Add(ancienne);
        b.Certificats.Root.Add(ancienne);
        Assert.Equal(0, await Lancer(b, "certificat_https", "--DossierApi", d.Api, "--DossierExport", d.Export, "--FichierSauvegardeAutorite", Path.Combine(d.Coffre, "a.pfx"), "--WhatIf"));
        var texte = b.Sortie.Tout;
        Assert.Contains("Ancienne autorité « par PC » trouvée sur ce PC (2 certificat(s)", texte);
        Assert.Contains("n'est PAS supprimée", texte);
        Assert.Contains(ancienne.Thumbprint, texte);
        Assert.Empty(b.Certificats.Retires);
    }

    [Fact]
    public async Task Certificat_le_pare_feu_signale_le_port_http_encore_ouvert_sans_le_modifier()
    {
        var b = Creer();
        var d = DossiersCerts();
        var (autorite, _) = AutoriteDuCoffre(b, d.Coffre);
        var pfx = Path.Combine(d.Coffre, "secours.pfx");
        File.WriteAllBytes(pfx, FabriqueCertificats.NouveauServeur(autorite, ["localhost", "SERVEUR1"], FabriqueCertificats.SujetServeur, 825).Export(X509ContentType.Pfx, PhraseCoffre));
        b.Saisie.Secrets.Enqueue(PhraseCoffre);
        b.PareFeu.Existantes.Add(new ReglePareFeu("Ancienne règle http", true, true, true, "TCP", ["5080"], ["Any"]));
        b.PareFeu.Existantes.Add(new ReglePareFeu("Tracodex API (https 5443)", true, true, true, "TCP", ["5443"], ["Any"]));
        b.PareFeu.Existantes.Add(new ReglePareFeu("PharmaOfficine API (https 5443)", true, true, true, "TCP", ["5443"], ["Any"]));
        Assert.Equal(0, await Lancer(b, "certificat_https", "--Importer", "--FichierCertificat", pfx, "--DossierApi", d.Api, "--PareFeu"));
        Assert.Contains("Le pare-feu ouvre encore le port 5080 (règle « Ancienne règle http »)", b.Sortie.Tout);
        Assert.Contains(b.PareFeu.Existantes, r => r.Nom == "Ancienne règle http");   // jamais modifiée
        Assert.Single(b.PareFeu.Existantes, r => r.PortsLocaux.Contains("5443"));      // les anciennes règles https sont remplacées par une seule
    }

    // ---- Doublures de la plateforme : règles de sécurité du partage ---------------------------------------------------------------

    [Fact]
    public void Le_descripteur_du_partage_ne_donne_la_lecture_qu_a_un_seul_compte()
    {
        if (!OperatingSystem.IsWindows()) return;
        var octets = PartagesSmbWindows.DescripteurLecture(new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null));   // groupe connu de tout Windows, sans dépendre de la langue : seule la structure est vérifiée, rien n'est créé
        var acces = Assert.Single(PartagesSmbWindows.Lire(octets));
        Assert.Equal("Read", acces.Droit);
        Assert.False(string.IsNullOrEmpty(acces.Compte));
    }
}
