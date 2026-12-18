using System.Security.AccessControl;
using System.Security.Principal;
using Pharma.Outils;

namespace Pharma.Application.Tests;

/// <summary>
/// Outil des scripts livrés en officine (décision du titulaire du 2026-11-29, « scripts illisibles ») : analyse des paramètres, refus, appels
/// externes SIMULÉS (aucun psql, sc.exe ni icacls réel n'est lancé, aucune base ni aucun service touchés), règle de droits du dossier scripts.
/// </summary>
public sealed class OutilsLivraisonTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "outils_" + Guid.NewGuid().ToString("N"));

    public OutilsLivraisonTests() => Directory.CreateDirectory(_tmp);

    public void Dispose()
    {
        try { Directory.Delete(_tmp, recursive: true); } catch (IOException) { }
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

    private sealed class LanceurSimule : ILanceurProcessus
    {
        public List<DemandeProcessus> Appels { get; } = [];
        public Func<DemandeProcessus, ResultatProcessus> Reponse { get; set; } = _ => new ResultatProcessus(0, [], []);
        public Task<ResultatProcessus> LancerAsync(DemandeProcessus demande, CancellationToken ct)
        {
            Appels.Add(demande);
            return Task.FromResult(Reponse(demande));
        }
        public IEnumerable<DemandeProcessus> De(string exe) => Appels.Where(a => Path.GetFileName(a.Executable).Equals(exe, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class SystemeSimule(string racine) : ISysteme
    {
        public bool Admin { get; set; } = true;
        public Dictionary<string, string?> Env { get; } = new();
        public Dictionary<string, string?> Machine { get; } = new();
        public DateTime Maintenant() => new(2026, 11, 29, 20, 30, 15);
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
        public int? CodeHttp { get; set; } = 200;
        public Task<int?> CodeHttpAsync(string url, TimeSpan delai, CancellationToken ct) => Task.FromResult(CodeHttp);
        public IReadOnlyList<string> AdressesIPv4() => ["192.168.1.10"];
    }

    private sealed class SaisieSimulee : ISaisieOutil
    {
        public Queue<string> Secrets { get; } = new();
        public bool Reponse { get; set; } = true;
        public int Demandes { get; private set; }
        public string DemanderSecret(string invite) { Demandes++; return Secrets.Count > 0 ? Secrets.Dequeue() : "secret-d-essai-12345"; }
        public string DemanderTexte(string invite) => "OUI";
        public bool Confirmer(string question) => Reponse;
    }

    private sealed class JournalSimule : IJournalOutil
    {
        public List<string> Lignes { get; } = [];
        public void Ecrire(string commande, string niveau, string message) => Lignes.Add($"{niveau} {commande} {message}");
        public void EcrireControle(string message) => Lignes.Add("CONTROLE " + message);
    }

    private sealed record Banc(ContexteOutil C, SortieSimulee Sortie, LanceurSimule Lanceur, SystemeSimule Systeme, SaisieSimulee Saisie, JournalSimule Journal);

    private Banc Creer()
    {
        var sortie = new SortieSimulee();
        var lanceur = new LanceurSimule();
        var systeme = new SystemeSimule(_tmp);
        var saisie = new SaisieSimulee();
        var journal = new JournalSimule();
        return new Banc(new ContexteOutil(sortie, lanceur, systeme, saisie, journal) { Droits = new PoseDroitsSimulee(), Certificats = new MagasinHttpsSimule() }, sortie, lanceur, systeme, saisie, journal);
    }

    /// <summary>Magasin en mémoire (jamais celui de Windows) : un certificat HTTPS du serveur et le fichier de sa clé, si fournis.</summary>
    private sealed class MagasinHttpsSimule : IMagasinCertificats
    {
        public List<System.Security.Cryptography.X509Certificates.X509Certificate2> My { get; } = [];
        public List<string> Fichiers { get; } = [];
        public IReadOnlyList<System.Security.Cryptography.X509Certificates.X509Certificate2> Lister(string magasin, string emplacement) => magasin == "My" ? [.. My] : [];
        public System.Security.Cryptography.X509Certificates.X509Certificate2 Ajouter(byte[] pfx, string phrase, string emplacement, string? nomConvivial) => throw new NotSupportedException();
        public void Retirer(string empreinte, string magasin, string emplacement) { }
        public IReadOnlyList<string> FichiersClePrivee(string empreinte, string emplacement) => My.Any(c => c.Thumbprint == empreinte) ? [.. Fichiers] : [];
    }

    private sealed class PoseDroitsSimulee : IPoseDroits
    {
        public List<(string Dossier, IReadOnlyList<RegleDroit> Regles)> Poses { get; } = [];
        public void Appliquer(string dossier, IReadOnlyList<RegleDroit> regles) => Poses.Add((dossier, regles));
    }

    private static Task<int> Lancer(Banc b, params string[] args) => ProgrammeOutil.ExecuterAsync(["outil", .. args], b.C, CancellationToken.None);

    private string CreerPostgres()
    {
        var bin = Path.Combine(_tmp, "Program Files", "PostgreSQL", "16", "bin");
        Directory.CreateDirectory(bin);
        foreach (var exe in new[] { "psql.exe", "pg_dump.exe", "pg_restore.exe" }) File.WriteAllText(Path.Combine(bin, exe), "");
        return bin;
    }

    // ---- Analyse des paramètres ---------------------------------------------------------------------------------------

    [Fact]
    public void Les_parametres_sont_analyses_valeurs_interrupteurs_et_listes()
    {
        var a = ArgumentsOutil.Analyser(["--Base", "tracodex", "--Port", "5433", "--Remplacer", "--Roles", "Api", "Poste", "--Racine", "--SansGed", "false"],
            ["Base", "Port", "Remplacer", "Roles", "Racine", "SansGed"]);
        Assert.Equal("tracodex", a.Texte("base"));          // casse sans importance
        Assert.Equal(5433, a.Entier("Port", 5432));
        Assert.True(a.Drapeau("Remplacer"));
        Assert.False(a.Drapeau("SansGed"));                 // « false » explicite
        Assert.False(a.Drapeau("Absent"));
        Assert.Equal(["Api", "Poste"], a.Liste("Roles"));
        Assert.Equal("", a.Texte("Racine", "defaut"));      // présent sans valeur : chaîne vide, pas la valeur par défaut
        Assert.Equal(5432, ArgumentsOutil.Analyser([], []).Entier("Port", 5432));
        Assert.Equal(["Api", "Poste"], ArgumentsOutil.Analyser([], []).Liste("Roles", "Api", "Poste"));
    }

    [Fact]
    public void Un_parametre_inconnu_donne_deux_fois_orphelin_ou_mal_forme_est_refuse()
    {
        Assert.Contains("inconnu", Assert.Throws<ExceptionOutil>(() => ArgumentsOutil.Analyser(["--Pirate", "x"], ["Base"])).Message);
        Assert.Contains("deux fois", Assert.Throws<ExceptionOutil>(() => ArgumentsOutil.Analyser(["--Base", "a", "--Base", "b"], ["Base"])).Message);
        Assert.Contains("sans paramètre", Assert.Throws<ExceptionOutil>(() => ArgumentsOutil.Analyser(["orphelin"], ["Base"])).Message);
        Assert.Contains("entier", Assert.Throws<ExceptionOutil>(() => ArgumentsOutil.Analyser(["--Port", "abc"], ["Port"]).Entier("Port", 1)).Message);
        Assert.Contains("obligatoire", Assert.Throws<ExceptionOutil>(() => ArgumentsOutil.Analyser([], ["Base"]).Obligatoire("Base")).Message);
    }

    [Fact]
    public async Task Une_commande_inconnue_ou_un_parametre_refuse_donne_le_code_1_et_le_journal_ne_garde_aucun_parametre()
    {
        var b = Creer();
        Assert.Equal(1, await Lancer(b, "inexistante"));
        Assert.Contains("Commande inconnue", b.Sortie.Erreurs[0]);

        b = Creer();
        Assert.Equal(1, await Lancer(b, "creer_dossier_journaux", "--MotDePasse", "tres-secret"));
        Assert.Contains("inconnu", b.Sortie.Erreurs[0]);
        Assert.DoesNotContain("tres-secret", b.Sortie.Tout + string.Join("\n", b.Journal.Lignes));
        Assert.Empty(b.Lanceur.Appels);
    }

    [Fact]
    public void Le_parametre_du_dossier_du_script_est_accepte_par_toutes_les_commandes_et_la_racine_en_deduite()
    {
        foreach (var c in ProgrammeOutil.Commandes)
            _ = ArgumentsOutil.Analyser(["--DossierScript", @"C:\x\scripts\mep"], [.. c.Parametres, DossiersScripts.Parametre]);
        var a = ArgumentsOutil.Analyser(["--DossierScript", @"C:\Liv\scripts\mep"], [DossiersScripts.Parametre]);
        Assert.Equal(@"C:\Liv", DossiersScripts.RacineDepot(a));
    }

    // ---- Droits des dossiers livrés -----------------------------------------------------------------------------------

    [Fact]
    public void Le_dossier_scripts_n_est_accessible_qu_au_systeme_aux_administrateurs_et_au_compte_du_service()
    {
        var regles = DroitsLivraison.Scripts(@"NT SERVICE\Tracodex API");
        Assert.False(DroitsLivraison.AccordeAuxGroupesLarges(regles));   // ni Utilisateurs, ni Utilisateurs authentifiés, ni Tout le monde
        Assert.Contains(regles, r => r.Sid == CompteConnu.Systeme && r.Droit == DroitDossier.ControleTotal);
        Assert.Contains(regles, r => r.Sid == CompteConnu.Administrateurs && r.Droit == DroitDossier.ControleTotal);
        Assert.Contains(regles, r => r.Compte == @"NT SERVICE\Tracodex API" && r.Droit == DroitDossier.LectureExecution);
        Assert.Equal(3, regles.Count);

        // Service sous le compte système : rien à ajouter
        Assert.Equal(2, DroitsLivraison.Scripts("LocalSystem").Count);
        Assert.Equal(2, DroitsLivraison.Scripts("").Count);
        Assert.Equal(2, DroitsLivraison.Scripts(null).Count);

        // Poste reste lisible par les utilisateurs ; « scripts » et « Api » (sans tenir compte de la casse) reçoivent les droits restreints
        Assert.True(DroitsLivraison.AccordeAuxGroupesLarges(DroitsLivraison.Programmes()));
        Assert.False(DroitsLivraison.AccordeAuxGroupesLarges(DroitsLivraison.PourDossier("Scripts", "S-1-5-80-1")));
        Assert.False(DroitsLivraison.AccordeAuxGroupesLarges(DroitsLivraison.PourDossier("Api", null)));
        Assert.False(DroitsLivraison.AccordeAuxGroupesLarges(DroitsLivraison.PourDossier("api", @"NT SERVICE\Tracodex API")));
        Assert.True(DroitsLivraison.AccordeAuxGroupesLarges(DroitsLivraison.PourDossier("Poste", null)));
    }

    [Fact]
    public void Le_dossier_api_est_ferme_aux_utilisateurs_et_donne_explicitement_la_lecture_au_service_et_a_la_copie_de_la_ged()
    {
        var regles = DroitsLivraison.Api(@"NT SERVICE\Tracodex API");
        Assert.False(DroitsLivraison.AccordeAuxGroupesLarges(regles));
        Assert.Contains(regles, r => r.Sid == CompteConnu.Systeme && r.Droit == DroitDossier.ControleTotal);
        Assert.Contains(regles, r => r.Sid == CompteConnu.Administrateurs && r.Droit == DroitDossier.ControleTotal);
        Assert.Contains(regles, r => r.Compte == @"NT SERVICE\Tracodex API" && r.Droit == DroitDossier.LectureExecution && !r.SiExiste);
        // Compte de la tâche « copier-ged » : lecture et exécution, ignoré si ce compte n'existe pas sur le PC
        Assert.Contains(regles, r => r.Compte == "PharmaGedCopie" && r.Droit == DroitDossier.LectureExecution && r.SiExiste);
        Assert.Equal(4, regles.Count);
        // Service sous le compte système : SYSTEM, administrateurs et copie de la GED seulement
        Assert.Equal(3, DroitsLivraison.Api("LocalSystem").Count);
        Assert.Equal(3, DroitsLivraison.Api(null).Count);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void Le_descripteur_de_securite_des_scripts_n_a_aucune_regle_pour_les_groupes_larges_et_coupe_l_heritage()
    {
        if (!OperatingSystem.IsWindows()) return;
        var droits = DroitsLivraison.Construire(DroitsLivraison.Scripts("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"));
        Assert.True(droits.AreAccessRulesProtected);
        var sids = droits.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Select(r => r.IdentityReference.Value).ToList();
        Assert.Contains("S-1-5-18", sids);
        Assert.Contains("S-1-5-32-544", sids);
        Assert.DoesNotContain("S-1-5-32-545", sids);   // Utilisateurs
        Assert.DoesNotContain("S-1-5-11", sids);       // Utilisateurs authentifiés
        Assert.DoesNotContain("S-1-1-0", sids);        // Tout le monde
        Assert.Equal(3, sids.Count);
        var service = droits.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Single(r => r.IdentityReference.Value.StartsWith("S-1-5-80-", StringComparison.Ordinal));
        Assert.Equal(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize, service.FileSystemRights);
        Assert.Equal(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, service.InheritanceFlags);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void Le_descripteur_du_dossier_api_ignore_le_compte_de_copie_s_il_n_existe_pas_et_n_ouvre_rien_aux_groupes_larges()
    {
        if (!OperatingSystem.IsWindows()) return;
        var regles = new List<RegleDroit>(DroitsLivraison.Api("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"))
        {
            new(null, "CompteQuiNExistePasSurCePc" + Guid.NewGuid().ToString("N")[..8], DroitDossier.LectureExecution, SiExiste: true),
        };
        var droits = DroitsLivraison.Construire(regles);
        var sids = droits.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Select(r => r.IdentityReference.Value).ToList();
        Assert.True(droits.AreAccessRulesProtected);
        Assert.DoesNotContain("S-1-5-32-545", sids);
        Assert.DoesNotContain("S-1-5-11", sids);
        Assert.DoesNotContain("S-1-1-0", sids);
        Assert.Contains("S-1-5-18", sids);
        Assert.Contains("S-1-5-32-544", sids);
        // Un compte obligatoire inconnu reste une erreur (jamais un dossier à moitié protégé en silence)
        Assert.ThrowsAny<Exception>(() => DroitsLivraison.Construire([new RegleDroit(null, "CompteObligatoireInconnu" + Guid.NewGuid().ToString("N")[..8], DroitDossier.LectureExecution)]));
    }

    [Fact]
    public async Task La_commande_de_protection_pose_les_droits_de_chaque_dossier_selon_son_nom()
    {
        var b = Creer();
        var racine = Path.Combine(_tmp, "livraison");
        foreach (var d in new[] { "Api", "Poste", "scripts" }) Directory.CreateDirectory(Path.Combine(racine, d));
        Assert.Equal(0, await Lancer(b, "droits_livraison", "--Racine", racine, "--Dossiers", "Api", "Poste", "scripts", "--CompteService", @"NT SERVICE\Tracodex API"));
        var poses = ((PoseDroitsSimulee)b.C.Droits).Poses;
        Assert.Equal(3, poses.Count);
        Assert.False(DroitsLivraison.AccordeAuxGroupesLarges(poses.Single(p => p.Dossier.EndsWith("Api")).Regles));
        Assert.Contains(poses.Single(p => p.Dossier.EndsWith("Api")).Regles, r => r.Compte == "PharmaGedCopie");
        Assert.True(DroitsLivraison.AccordeAuxGroupesLarges(poses.Single(p => p.Dossier.EndsWith("Poste")).Regles));
        Assert.False(DroitsLivraison.AccordeAuxGroupesLarges(poses.Single(p => p.Dossier.EndsWith("scripts")).Regles));
        Assert.Contains(poses.Single(p => p.Dossier.EndsWith("scripts")).Regles, r => r.Compte == @"NT SERVICE\Tracodex API");

        // Dossier absent : refus, aucune pose
        b = Creer();
        Assert.Equal(1, await Lancer(b, "droits_livraison", "--Racine", racine, "--Dossiers", "absent"));
        Assert.Empty(((PoseDroitsSimulee)b.C.Droits).Poses);
    }

    [Fact]
    public async Task Le_compte_du_service_est_lu_par_sc_qc_quand_il_n_est_pas_donne()
    {
        var b = Creer();
        b.Lanceur.Reponse = d => d.Arguments[0] == "qc" ? new ResultatProcessus(0, ["        SERVICE_START_NAME : NT SERVICE\\Tracodex API"], []) : new ResultatProcessus(0, [], []);
        var racine = Path.Combine(_tmp, "livraison2");
        Directory.CreateDirectory(Path.Combine(racine, "scripts"));
        Assert.Equal(0, await Lancer(b, "droits_livraison", "--Racine", racine, "--Dossiers", "scripts"));
        Assert.Contains(((PoseDroitsSimulee)b.C.Droits).Poses.Single().Regles, r => r.Compte == @"NT SERVICE\Tracodex API");
        var sc = b.Lanceur.Appels.Single();
        Assert.Equal(["qc", "Tracodex API"], sc.Arguments);   // liste d'arguments, pas une chaîne de commande
    }

    // ---- Dossiers de journaux (icacls simulé) -------------------------------------------------------------------------

    [Fact]
    public async Task Les_dossiers_de_journaux_recoivent_leurs_droits_par_icacls_en_liste_d_arguments()
    {
        var b = Creer();
        var racine = Path.Combine(_tmp, "Logs", "Tracodex");
        Assert.Equal(0, await Lancer(b, "creer_dossier_journaux", "--Roles", "Api", "Poste", "--Racine", racine, "--CompteService", @"NT SERVICE\Tracodex API"));
        var icacls = b.Lanceur.De("icacls.exe").ToList();
        Assert.Equal(3, icacls.Count);                                              // racine, Api, Poste
        Assert.Equal(racine, icacls[0].Arguments[0]);
        Assert.Contains("/inheritance:r", icacls[0].Arguments);
        Assert.Contains("*S-1-5-11:(X)", icacls[0].Arguments);                      // la racine se traverse, sans lister
        Assert.Contains(@"NT SERVICE\Tracodex API:(OI)(CI)M", icacls[1].Arguments);
        Assert.DoesNotContain("*S-1-5-11:(OI)(CI)M", icacls[1].Arguments);          // Api : pas d'écriture pour les utilisateurs
        Assert.Contains("*S-1-5-11:(OI)(CI)M", icacls[2].Arguments);                // Poste : chaque poste écrit son journal
        Assert.True(Directory.Exists(Path.Combine(racine, "Api")));
    }

    [Fact]
    public async Task Les_dossiers_de_journaux_refusent_un_role_inconnu_un_compte_sans_droit_et_respectent_WhatIf()
    {
        var b = Creer();
        Assert.Equal(1, await Lancer(b, "creer_dossier_journaux", "--Roles", "Autre", "--Racine", _tmp));
        b.Systeme.Admin = false;
        Assert.Equal(1, await Lancer(b, "creer_dossier_journaux", "--Racine", _tmp));
        Assert.Contains("administrateur", b.Sortie.Erreurs.Last());
        Assert.Empty(b.Lanceur.Appels);

        var racine = Path.Combine(_tmp, "simul");
        Assert.Equal(0, await Lancer(b, "creer_dossier_journaux", "--Racine", racine, "--WhatIf"));   // simulation : permise sans droit, ne fait rien
        Assert.Empty(b.Lanceur.Appels);
        Assert.False(Directory.Exists(racine));
    }

    [Fact]
    public async Task Un_echec_d_icacls_est_refuse_avec_son_code()
    {
        var b = Creer();
        b.Lanceur.Reponse = _ => new ResultatProcessus(5, ["Accès refusé"], []);
        Assert.Equal(1, await Lancer(b, "creer_dossier_journaux", "--Racine", Path.Combine(_tmp, "L")));
        Assert.Contains("icacls, code 5", b.Sortie.Erreurs.Last());
    }

    // ---- Secrets du serveur -------------------------------------------------------------------------------------------

    private string CreerApi()
    {
        var api = Path.Combine(_tmp, "Api");
        Directory.CreateDirectory(api);
        File.WriteAllText(Path.Combine(api, "Tracodex.Api.exe"), "");
        return api;
    }

    [Fact]
    public async Task La_migration_des_secrets_controle_le_fichier_avant_de_retirer_les_variables_et_n_affiche_aucune_valeur()
    {
        var b = Creer();
        var api = CreerApi();
        b.Systeme.Machine["Jwt__Cle"] = "valeur-secrete-jwt";
        b.Systeme.Machine["ConnectionStrings__Pharmacie"] = "Host=x;Password=valeur-secrete-bdd";
        Assert.Equal(0, await Lancer(b, "migrer-secrets-serveur", "--DossierApi", api, "--CompteService", @"NT SERVICE\Tracodex API"));
        var appels = b.Lanceur.Appels.Select(a => string.Join(' ', a.Arguments)).ToList();
        Assert.Equal(["--migrer-secrets --compte-service NT SERVICE\\Tracodex API", "--verifier-secrets"], appels);
        Assert.Null(b.Systeme.Machine["Jwt__Cle"]);
        Assert.Null(b.Systeme.Machine["ConnectionStrings__Pharmacie"]);
        Assert.DoesNotContain("valeur-secrete", b.Sortie.Tout + string.Join("\n", b.Journal.Lignes));
        Assert.Contains(b.Sortie.Lignes, l => l.Contains("Jwt__Cle") && l.Contains("variable machine présente"));
    }

    [Fact]
    public async Task Un_fichier_de_secrets_qui_ne_passe_pas_le_controle_laisse_les_variables_en_place()
    {
        var b = Creer();
        var api = CreerApi();
        b.Systeme.Machine["Jwt__Cle"] = "valeur-secrete-jwt";
        b.Lanceur.Reponse = d => new ResultatProcessus(d.Arguments[0] == "--verifier-secrets" ? 3 : 0, [], []);
        Assert.Equal(1, await Lancer(b, "migrer-secrets-serveur", "--DossierApi", api));
        Assert.Equal("valeur-secrete-jwt", b.Systeme.Machine["Jwt__Cle"]);
        Assert.Contains("n'ont pas été retirées", b.Sortie.Erreurs.Last());
    }

    [Fact]
    public async Task La_migration_refuse_sans_droit_sans_confirmation_et_ne_fait_rien_en_simulation()
    {
        var api = CreerApi();
        var b = Creer();
        b.Systeme.Machine["Jwt__Cle"] = "v";
        b.Systeme.Admin = false;
        Assert.Equal(1, await Lancer(b, "migrer-secrets-serveur", "--DossierApi", api));
        Assert.Empty(b.Lanceur.Appels);

        Assert.Equal(0, await Lancer(b, "migrer-secrets-serveur", "--DossierApi", api, "--WhatIf"));   // simulation : permise sans droit
        Assert.Empty(b.Lanceur.Appels);
        Assert.Equal("v", b.Systeme.Machine["Jwt__Cle"]);

        b.Systeme.Admin = true;
        b.Saisie.Reponse = false;                      // confirmation refusée
        Assert.Equal(0, await Lancer(b, "migrer-secrets-serveur", "--DossierApi", api));
        Assert.Empty(b.Lanceur.Appels);
        Assert.Equal("v", b.Systeme.Machine["Jwt__Cle"]);

        Assert.Equal(1, await Lancer(b, "migrer-secrets-serveur", "--DossierApi", Path.Combine(_tmp, "absent")));   // API introuvable
    }

    [Fact]
    public async Task Sans_variable_machine_seul_le_fichier_est_controle_et_le_redemarrage_attend_l_api()
    {
        var b = Creer();
        var api = CreerApi();
        Assert.Equal(0, await Lancer(b, "migrer-secrets-serveur", "--DossierApi", api));
        Assert.Equal(["--verifier-secrets"], b.Lanceur.Appels.Single().Arguments);

        b = Creer();
        b.Systeme.Machine["Jwt__Cle"] = "v";
        var etat = "STOPPED";
        b.Lanceur.Reponse = d => Path.GetFileName(d.Executable) == "sc.exe"
            ? d.Arguments[0] switch
            {
                "query" => new ResultatProcessus(0, [$"        STATE              : 1  {etat}"], []),
                "stop" => new ResultatProcessus(0, [], []),
                "start" => Demarre(),
                _ => new ResultatProcessus(0, [], []),
            }
            : new ResultatProcessus(0, [], []);
        ResultatProcessus Demarre() { etat = "RUNNING"; return new ResultatProcessus(0, [], []); }
        Assert.Equal(0, await Lancer(b, "migrer-secrets-serveur", "--DossierApi", api, "--Redemarrer", "--Confirm", "false"));
        Assert.Contains(b.Sortie.Lignes, l => l.Contains("/api/healthcheck répond (200, https://localhost:5443/api/healthcheck)"));   // revue n° 42 : adresse dite
        Assert.Contains(b.Lanceur.De("sc.exe"), a => a.Arguments[0] == "start");
    }

    // ---- Sauvegarde de dépannage --------------------------------------------------------------------------------------

    private ConfigSauvegarde ConfigSauvegarde(string externe) =>
        new(DossierLocal: Path.Combine(_tmp, "Local"), DossierExterne: externe);

    [Fact]
    public async Task La_sauvegarde_refuse_sans_postgresql_code_3_et_sans_pgpass_code_4()
    {
        var b = Creer();
        var cmd = new SauvegardePharmacie(ConfigSauvegarde(@"Z:\Sauvegardes"));
        Assert.Equal(3, await cmd.ExecuterAsync(ArgumentsOutil.Analyser([], []), b.C, CancellationToken.None));
        Assert.Empty(b.Lanceur.Appels);

        CreerPostgres();
        Directory.CreateDirectory(Path.Combine(_tmp, "ProgramData", "Tracodex"));
        Assert.Equal(4, await cmd.ExecuterAsync(ArgumentsOutil.Analyser([], []), b.C, CancellationToken.None));
        Assert.Contains("pgpass.conf absent", b.Sortie.Lignes.Last());
        Assert.Empty(b.Lanceur.Appels);
    }

    [Fact]
    public async Task La_sauvegarde_reussie_sans_disque_externe_s_inscrit_disque_absent_et_le_mot_de_passe_reste_dans_pgpass()
    {
        var b = Creer();
        CreerPostgres();
        var donnees = Path.Combine(_tmp, "ProgramData", "Tracodex");
        Directory.CreateDirectory(donnees);
        File.WriteAllText(Path.Combine(donnees, "pgpass.conf"), "localhost:5432:tracodex:pharma_app:mot-de-passe-du-fichier");
        b.Lanceur.Reponse = d =>
        {
            if (Path.GetFileName(d.Executable) == "pg_dump.exe") File.WriteAllText(d.Arguments.Single(x => x.StartsWith("--file=")).Replace("--file=", ""), new string('x', 2048));
            return new ResultatProcessus(0, [], []);
        };
        var cmd = new SauvegardePharmacie(ConfigSauvegarde(@"Z:\Sauvegardes"));
        Assert.Equal(0, await cmd.ExecuterAsync(ArgumentsOutil.Analyser([], []), b.C, CancellationToken.None));

        var dump = b.Lanceur.De("pg_dump.exe").Single();
        Assert.Equal(Path.Combine(donnees, "pgpass.conf"), dump.Environnement!["PGPASSFILE"]);
        Assert.Contains("--format=custom", dump.Arguments);
        var inscription = b.Lanceur.De("psql.exe").Single();
        Assert.Contains("disque_absent", string.Join(' ', inscription.Arguments));
        Assert.Contains("INSERT INTO journal_sauvegarde", inscription.Entree);
        Assert.DoesNotContain("tracodex_", inscription.Entree!);                                  // valeurs en variables psql, jamais dans le SQL
        Assert.DoesNotContain("mot-de-passe-du-fichier", string.Join(' ', b.Lanceur.Appels.SelectMany(a => a.Arguments)));
        Assert.Contains("Fin de la sauvegarde", File.ReadAllText(Path.Combine(donnees, "sauvegarde.log")));
        Assert.Single(Directory.GetFiles(Path.Combine(_tmp, "Local"), "pharmacie_2026-11-29_2030.dump"));
    }

    [Fact]
    public async Task Revue44_lecteur_local_absent_rend_5_et_inscrit_l_echec_parametres_pris()
    {
        var b = Creer();
        CreerPostgres();
        var donnees = Path.Combine(_tmp, "ProgramData", "Tracodex");
        Directory.CreateDirectory(donnees);
        File.WriteAllText(Path.Combine(donnees, "pgpass.conf"), "x");
        var cmd = new SauvegardePharmacie(ConfigSauvegarde(@"Z:\x"));
        var args = ArgumentsOutil.Analyser(["--DossierLocal", @"B:\Sauvegardes", "--Base", "pharmacie", "--RetentionJours", "15"], cmd.Parametres);
        Assert.Equal(5, await cmd.ExecuterAsync(args, b.C, CancellationToken.None));
        Assert.Empty(b.Lanceur.De("pg_dump.exe"));
        var inscription = b.Lanceur.De("psql.exe").Single();
        Assert.Contains("echouee", string.Join(' ', inscription.Arguments));
        Assert.Contains("pharmacie", inscription.Arguments);                         // -Base pris en compte (journal inscrit dans cette base)
        Assert.Contains("inaccessible", File.ReadAllText(Path.Combine(donnees, "sauvegarde.log")));
        // Nom de base invalide : refus clair
        await Assert.ThrowsAsync<ExceptionOutil>(() => cmd.ExecuterAsync(ArgumentsOutil.Analyser(["--Base", "x;DROP"], cmd.Parametres), b.C, CancellationToken.None));
    }

    [Fact]
    public async Task La_sauvegarde_dont_pg_dump_echoue_rend_1_et_inscrit_l_echec()
    {
        var b = Creer();
        CreerPostgres();
        var donnees = Path.Combine(_tmp, "ProgramData", "Tracodex");
        Directory.CreateDirectory(donnees);
        File.WriteAllText(Path.Combine(donnees, "pgpass.conf"), "x");
        b.Lanceur.Reponse = d => new ResultatProcessus(Path.GetFileName(d.Executable) == "pg_dump.exe" ? 1 : 0, [], []);
        Assert.Equal(1, await new SauvegardePharmacie(ConfigSauvegarde(@"Z:\x")).ExecuterAsync(ArgumentsOutil.Analyser([], []), b.C, CancellationToken.None));
        Assert.Contains("echouee", string.Join(' ', b.Lanceur.De("psql.exe").Single().Arguments));
        Assert.Empty(b.Lanceur.De("pg_restore.exe"));
    }

    [Fact]
    public async Task La_sauvegarde_illisible_rend_2_et_la_copie_externe_purge_les_anciennes()
    {
        var b = Creer();
        CreerPostgres();
        var donnees = Path.Combine(_tmp, "ProgramData", "Tracodex");
        Directory.CreateDirectory(donnees);
        File.WriteAllText(Path.Combine(donnees, "pgpass.conf"), "x");
        b.Lanceur.Reponse = d =>
        {
            var nom = Path.GetFileName(d.Executable);
            if (nom == "pg_dump.exe") File.WriteAllText(d.Arguments.Single(x => x.StartsWith("--file=")).Replace("--file=", ""), "x");
            return new ResultatProcessus(nom == "pg_restore.exe" ? 1 : 0, [], []);
        };
        Assert.Equal(2, await new SauvegardePharmacie(ConfigSauvegarde(@"Z:\x")).ExecuterAsync(ArgumentsOutil.Analyser([], []), b.C, CancellationToken.None));

        // Disque externe présent (un dossier du disque de test joue son rôle) : copie, puis purge des fichiers de plus de 30 jours
        b = Creer();
        var externe = Path.Combine(_tmp, "Externe");
        Directory.CreateDirectory(externe);
        var ancien = Path.Combine(externe, "pharmacie_2020-01-01_0000.dump");
        File.WriteAllText(ancien, "ancien");
        File.SetLastWriteTime(ancien, new DateTime(2026, 1, 1));
        // Revue : une sauvegarde d'avant mise à jour, rangée au même endroit, n'est jamais purgée par la sauvegarde de dépannage
        var avantMaj = Path.Combine(externe, "tracodex_avant_maj_2020-01-01.dump");
        File.WriteAllText(avantMaj, "avant");
        File.SetLastWriteTime(avantMaj, new DateTime(2026, 1, 1));
        b.Lanceur.Reponse = d =>
        {
            if (Path.GetFileName(d.Executable) == "pg_dump.exe") File.WriteAllText(d.Arguments.Single(x => x.StartsWith("--file=")).Replace("--file=", ""), "x");
            return new ResultatProcessus(0, [], []);
        };
        var lecteur = Path.GetPathRoot(externe)!.TrimEnd('\\');
        var config = ConfigSauvegarde(Path.Combine(lecteur + "\\", externe[lecteur.Length..].TrimStart('\\')));
        Assert.Equal(0, await new SauvegardePharmacie(config).ExecuterAsync(ArgumentsOutil.Analyser([], []), b.C, CancellationToken.None));
        Assert.False(File.Exists(ancien));
        Assert.True(File.Exists(avantMaj));
        Assert.True(File.Exists(Path.Combine(externe, "pharmacie_2026-11-29_2030.dump")));
        Assert.Contains("reussie", string.Join(' ', b.Lanceur.De("psql.exe").Single().Arguments));
    }

    // ---- Restauration -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task La_restauration_refuse_une_base_existante_sans_remplacer_et_garde_le_mot_de_passe_hors_des_arguments()
    {
        var b = Creer();
        CreerPostgres();
        var dump = Path.Combine(_tmp, "pharmacie_20261129_200000.dump");
        File.WriteAllText(dump, new string('x', 100));
        b.Saisie.Secrets.Enqueue("mdp-super-tres-secret");
        // Revue n° 110 : la requête passe par l'entrée standard (variables psql), plus par la ligne de commande
        b.Lanceur.Reponse = d => Path.GetFileName(d.Executable) == "psql.exe" && (string.Join(' ', d.Arguments) + d.Entree).Contains("pg_database")
            ? new ResultatProcessus(0, ["1"], []) : new ResultatProcessus(0, [], []);
        Assert.Equal(1, await Lancer(b, "restaurer_pharmacie", "--Fichier", dump, "--SansGed"));
        Assert.Contains(b.Lanceur.De("psql.exe"), a => a.Entree is { } e && e.Contains("datname = :'base'") && !e.Contains("datname = 'tracodex'"));
        Assert.Contains("existe déjà", b.Sortie.Erreurs.Last());
        Assert.DoesNotContain(b.Lanceur.Appels, a => a.Arguments.Any(x => x.Contains("mdp-super")));
        Assert.All(b.Lanceur.De("psql.exe"), a => Assert.Equal("mdp-super-tres-secret", a.Environnement!["PGPASSWORD"]));
        Assert.DoesNotContain(b.Lanceur.Appels, a => string.Join(' ', a.Arguments).Contains("CREATE DATABASE"));   // rien n'est créé ni supprimé
        Assert.DoesNotContain("mdp-super", b.Sortie.Tout);
    }

    [Fact]
    public async Task La_restauration_remplacante_restaure_dans_une_base_provisoire_puis_garde_l_ancienne_sous_un_autre_nom()
    {
        var b = Creer();
        CreerPostgres();
        var dump = Path.Combine(_tmp, "pharmacie_20261129_200000.dump");
        File.WriteAllText(dump, "x");
        b.Lanceur.Reponse = d => Path.GetFileName(d.Executable) == "psql.exe" && string.Join(' ', d.Arguments).Contains("pg_database")
            ? new ResultatProcessus(0, ["1"], []) : new ResultatProcessus(0, ["12|29/11/2026 10:00|3|4"], []);
        Assert.Equal(0, await Lancer(b, "restaurer_pharmacie", "--Fichier", dump, "--SansGed", "--Remplacer"));
        var sql = b.Lanceur.De("psql.exe").Select(a => a.Arguments.Last()).ToList();
        Assert.Contains("CREATE DATABASE tracodex_restauration_20261129_203015 OWNER pharma_app ENCODING 'UTF8' TEMPLATE template0", sql);
        Assert.Contains("ALTER DATABASE tracodex RENAME TO tracodex_avant_restauration_20261129_203015", sql);
        Assert.Contains("ALTER DATABASE tracodex_restauration_20261129_203015 RENAME TO tracodex", sql);
        Assert.DoesNotContain(sql, s => s.Contains("DROP DATABASE"));
        Assert.Contains(b.Sortie.Lignes, l => l.Contains("Ventes : 12"));
    }

    [Fact]
    public async Task Une_restauration_ratee_supprime_seulement_la_base_provisoire()
    {
        var b = Creer();
        CreerPostgres();
        var dump = Path.Combine(_tmp, "pharmacie_x.dump");
        File.WriteAllText(dump, "x");
        b.Lanceur.Reponse = d => Path.GetFileName(d.Executable) == "pg_restore.exe" && !d.Arguments.Contains("--list")
            ? new ResultatProcessus(1, [], []) : new ResultatProcessus(0, [], []);
        Assert.Equal(1, await Lancer(b, "restaurer_pharmacie", "--Fichier", dump, "--SansGed"));
        var sql = b.Lanceur.De("psql.exe").Select(a => a.Arguments.Last()).ToList();
        Assert.Contains("DROP DATABASE IF EXISTS tracodex WITH (FORCE)", sql);   // la base neuve incomplète, jamais une base en service
        Assert.Contains("rien n'a changé", b.Sortie.Erreurs.Last());
    }

    [Fact]
    public async Task La_restauration_refuse_les_options_et_noms_invalides()
    {
        var b = Creer();
        Assert.Equal(1, await Lancer(b, "restaurer_pharmacie", "--SansBase", "--SansGed"));
        Assert.Equal(1, await Lancer(b, "restaurer_pharmacie", "--Base", "Mauvais;Nom"));
        Assert.Empty(b.Lanceur.Appels);
    }

    [Fact]
    public async Task La_restauration_de_la_ged_recopie_sans_jamais_miroiter()
    {
        var b = Creer();
        var source = Path.Combine(_tmp, "Sauv", "GED");
        Directory.CreateDirectory(source);
        var cible = Path.Combine(_tmp, "GedServeur");
        b.Lanceur.Reponse = _ => new ResultatProcessus(1, [], []);   // robocopy : 1 = fichiers copiés (réussite)
        Assert.Equal(0, await Lancer(b, "restaurer_pharmacie", "--Sauvegardes", Path.Combine(_tmp, "Sauv"), "--SansBase", "--DossierGed", cible));
        var robocopy = b.Lanceur.De("robocopy.exe").Single();
        Assert.Contains("/XO", robocopy.Arguments);
        Assert.DoesNotContain("/MIR", robocopy.Arguments);
        Assert.DoesNotContain("/PURGE", robocopy.Arguments);

        b.Lanceur.Reponse = _ => new ResultatProcessus(8, [], []);   // 8 et plus : échec
        Assert.Equal(1, await Lancer(b, "restaurer_pharmacie", "--Sauvegardes", Path.Combine(_tmp, "Sauv"), "--SansBase", "--DossierGed", cible));
    }

    // ---- Création et mise à jour de la base ---------------------------------------------------------------------------

    private string CreerDepotBase(int dernier, bool enteteAJour = true)
    {
        var depot = Path.Combine(_tmp, "depot");
        var migration = Path.Combine(depot, "database", "migration", "officine");
        var init = Path.Combine(depot, "database", "init", "officine");
        Directory.CreateDirectory(migration);
        Directory.CreateDirectory(init);
        for (var i = 1; i <= dernier; i++)
            if (i is not (113 or 119)) File.WriteAllText(Path.Combine(migration, $"{i:000}_script.sql"), "SELECT 1;");
        var entete = enteteAJour ? $"-- 001 à {dernier:000}" : "-- 001 à 001";
        foreach (var f in new[] { "01_schema.sql", "03_seed_referentiel.sql" }) File.WriteAllText(Path.Combine(init, f), entete);
        foreach (var f in new[] { "02_fuseau_horaire.sql", "04_111b_roles_integrite.sql", "05_163b_droit_identifiant_base.sql", "06_166b_droit_promotion_base.sql", "07_245b_connexions_visibles_sonde.sql" }) File.WriteAllText(Path.Combine(init, f), "SELECT 1;");
        return depot;
    }

    [Fact]
    public async Task Creation_de_base_avec_le_code_d_officine_du_central_lot_MN2()
    {
        // Simulation : le code imposé est annoncé avant le référentiel ; un code mal formé ou nul est refusé avant toute action
        var b = Creer();
        var bin = CreerPostgres();
        var depot = CreerDepotBase(121);
        Assert.Equal(0, await Lancer(b, "creer_base_officine", "--Base", "tracodex", "--DossierDepot", depot, "--PgBin", bin, "--OfficineId",
            "3f2b8c1a-0d4e-4f5a-9b6c-7d8e9f0a1b2c", "--WhatIf"));
        Assert.Contains(b.Sortie.Lignes, l => l.Contains("Code de l'officine posé avant le référentiel : 3f2b8c1a-0d4e-4f5a-9b6c-7d8e9f0a1b2c"));
        foreach (var faux in new[] { "pas-un-uuid", "00000000-0000-0000-0000-000000000000", "{3f2b8c1a-0d4e-4f5a-9b6c-7d8e9f0a1b2c}" })
        {
            var b2 = Creer();
            Assert.Equal(1, await Lancer(b2, "creer_base_officine", "--Base", "tracodex", "--DossierDepot", depot, "--PgBin", bin, "--OfficineId", faux, "--WhatIf"));
            Assert.Empty(b2.Lanceur.Appels);
        }
        Assert.Null(CreerBaseOfficine.IdentifiantImpose(""));
        Assert.Equal(Guid.Parse("3f2b8c1a-0d4e-4f5a-9b6c-7d8e9f0a1b2c"), CreerBaseOfficine.IdentifiantImpose(" 3f2b8c1a-0d4e-4f5a-9b6c-7d8e9f0a1b2c "));
        Assert.Contains("[string]$OfficineId", File.ReadAllText(Path.Combine(RacineDepotMn2(), "database", "init", "officine", "00_creer_base_officine.ps1")));
    }

    private static string RacineDepotMn2()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "PharmaOfficine.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("racine du dépôt introuvable");
    }

    [Fact]
    public async Task La_creation_de_base_en_simulation_ne_lance_aucun_psql_et_ne_demande_aucun_mot_de_passe()
    {
        var b = Creer();
        var bin = CreerPostgres();
        var depot = CreerDepotBase(121);
        Assert.Equal(0, await Lancer(b, "creer_base_officine", "--Base", "tracodex", "--DossierDepot", depot, "--PgBin", bin, "--WhatIf"));
        Assert.Empty(b.Lanceur.Appels);
        Assert.Equal(0, b.Saisie.Demandes);
        Assert.Contains(b.Sortie.Lignes, l => l.Contains("[simulation] CREATE DATABASE tracodex OWNER pharma_app"));
        Assert.Contains(b.Sortie.Lignes, l => l.Contains("couvre les scripts 001 à 121"));
    }

    [Fact]
    public async Task La_creation_de_base_refuse_un_init_en_retard_un_nom_invalide_et_une_suite_avec_trou_avant_toute_connexion()
    {
        var b = Creer();
        var bin = CreerPostgres();
        Assert.Equal(1, await Lancer(b, "creer_base_officine", "--Base", "Mauvais-Nom", "--DossierDepot", CreerDepotBase(121), "--PgBin", bin));
        Assert.Contains("Nom de base invalide", string.Join("\n", b.Sortie.Lignes));

        b = Creer();
        Assert.Equal(1, await Lancer(b, "creer_base_officine", "--Base", "tracodex", "--DossierDepot", CreerDepotBase(121, enteteAJour: false), "--PgBin", bin));
        Assert.Contains("l'init est en retard", string.Join("\n", b.Sortie.Lignes));

        b = Creer();
        var depot = CreerDepotBase(121);
        File.Delete(Path.Combine(depot, "database", "migration", "officine", "050_script.sql"));
        Assert.Equal(1, await Lancer(b, "creer_base_officine", "--Base", "tracodex", "--DossierDepot", depot, "--PgBin", bin));
        Assert.Contains("manquant(s) 050", string.Join("\n", b.Sortie.Lignes));
        Assert.Empty(b.Lanceur.Appels);
        Assert.Equal(0, b.Saisie.Demandes);
    }

    [Fact]
    public async Task La_creation_de_base_refuse_une_base_existante_sans_rien_supprimer_et_garde_les_mots_de_passe_dans_l_environnement()
    {
        var b = Creer();
        var bin = CreerPostgres();
        var depot = CreerDepotBase(121);
        b.Saisie.Secrets.Enqueue("admin-secret-9876");
        b.Lanceur.Reponse = d =>
        {
            var sql = d.Arguments.Last();
            if (sql == "SHOW server_version") return new ResultatProcessus(0, ["17.2"], []);
            if (sql.Contains("pg_database")) return new ResultatProcessus(0, ["1"], []);
            return new ResultatProcessus(0, [], []);
        };
        Assert.Equal(1, await Lancer(b, "creer_base_officine", "--Base", "tracodex", "--DossierDepot", depot, "--PgBin", bin));
        Assert.Contains("existe déjà", string.Join("\n", b.Sortie.Lignes));
        Assert.DoesNotContain(b.Lanceur.Appels, a => a.Arguments.Any(x => x.Contains("admin-secret")));
        Assert.All(b.Lanceur.Appels, a => Assert.Equal("admin-secret-9876", a.Environnement!["PGPASSWORD"]));
        Assert.All(b.Lanceur.Appels, a => Assert.Contains("pharma.reglage_central=on", a.Environnement!["PGOPTIONS"]));   // marqueur de rejeu des réglages
        Assert.All(b.Lanceur.Appels, a => { Assert.Contains("-w", a.Arguments); Assert.Contains("ON_ERROR_STOP=1", a.Arguments); });   // jamais d'invite interactive de psql
        Assert.DoesNotContain(b.Lanceur.Appels, a => a.Arguments.Any(x => x.Contains("DROP") || x.Contains("CREATE DATABASE")));
        Assert.DoesNotContain("admin-secret", b.Sortie.Tout);
    }

    [Fact]
    public async Task La_mise_a_jour_refuse_un_service_demarre_et_ne_touche_a_rien()
    {
        var b = Creer();
        var bin = CreerPostgres();
        var depot = CreerDepotBase(121);
        b.Lanceur.Reponse = d => d.Arguments[0] == "query" ? new ResultatProcessus(0, ["        STATE              : 4  RUNNING"], []) : new ResultatProcessus(0, [], []);
        Assert.Equal(1, await Lancer(b, "mettre_a_jour_base_officine", "--Base", "tracodex", "--DossierSauvegarde", Path.Combine(_tmp, "sauv"), "--DossierDepot", depot, "--PgBin", bin));
        Assert.Contains("Running", string.Join("\n", b.Sortie.Lignes));
        Assert.Empty(b.Lanceur.De("psql.exe"));
        Assert.Empty(b.Lanceur.De("pg_dump.exe"));
        Assert.False(Directory.Exists(Path.Combine(_tmp, "sauv")));
    }

    [Fact]
    public async Task Revue41_roles_non_separes_le_mot_de_passe_du_superutilisateur_est_demande_avant_la_sauvegarde()
    {
        var b = Creer();
        var bin = CreerPostgres();
        var depot = CreerDepotBase(121);
        b.Lanceur.Reponse = d =>
        {
            var sql = d.Arguments.LastOrDefault() ?? "";
            if (d.Arguments.Count > 0 && d.Arguments[0] == "query") return new ResultatProcessus(0, ["        STATE              : 1  STOPPED"], []);
            if (sql == "SHOW server_version") return new ResultatProcessus(0, ["17.2"], []);
            if (sql.Contains("pg_get_userbyid")) return new ResultatProcessus(0, ["pharma_app"], []);
            if (sql.Contains("tableowner = 'pharma_app'")) return new ResultatProcessus(0, ["10"], []);
            if (sql.Contains("rolsuper")) return new ResultatProcessus(0, ["true"], []);
            return new ResultatProcessus(0, ["0"], []);
        };
        await Lancer(b, "mettre_a_jour_base_officine", "--Base", "tracodex", "--DossierSauvegarde", Path.Combine(_tmp, "sauv"), "--DossierDepot", depot, "--PgBin", bin,
            "--SansControleService");
        var appels = b.Lanceur.Appels.ToList();
        var super = appels.FindIndex(a => a.Arguments.Any(x => x.Contains("rolsuper")));
        var dump = appels.FindIndex(a => Path.GetFileName(a.Executable).Equals("pg_dump.exe", StringComparison.OrdinalIgnoreCase));
        Assert.True(super >= 0, "le superutilisateur doit être contrôlé (163b, 166b et 245b)");
        Assert.True(dump < 0 || super < dump, "le mot de passe du superutilisateur est demandé avant la sauvegarde préalable");
        Assert.Equal(2, b.Saisie.Demandes);   // pharma_app, puis le superutilisateur
    }

    [Fact]
    public async Task La_mise_a_jour_en_simulation_liste_toute_la_suite_sans_rien_lancer_et_n_execute_jamais_101b()
    {
        var b = Creer();
        var bin = CreerPostgres();
        var depot = CreerDepotBase(121);
        Assert.Equal(0, await Lancer(b, "mettre_a_jour_base_officine", "--Base", "tracodex", "--DossierSauvegarde", Path.Combine(_tmp, "sauv"), "--DossierDepot", depot, "--PgBin", bin,
            "--SansControleService", "--WhatIf", "--SeparerRoles"));
        Assert.Empty(b.Lanceur.Appels);
        Assert.Equal(0, b.Saisie.Demandes);
        var simulations = b.Sortie.Lignes.Where(l => l.Contains("[simulation]")).ToList();
        Assert.Contains(simulations, l => l.Contains("001_script.sql"));
        Assert.Contains(simulations, l => l.Contains("121_script.sql"));
        Assert.DoesNotContain(simulations, l => l.Contains("113_") || l.Contains("119_"));      // numéros jamais attribués
        Assert.Contains(simulations, l => l.Contains("04_111b_roles_integrite.sql"));
        Assert.Contains(simulations, l => l.Contains("Le script 101b n'est jamais lancé"));
        Assert.DoesNotContain(simulations, l => l.Contains("101b_"));
    }

    [Fact]
    public void Les_controles_de_la_suite_numerotee_refusent_trous_doublons_et_numeros_non_attribues_presents()
    {
        var dossier = Path.Combine(_tmp, "suite");
        Directory.CreateDirectory(dossier);
        foreach (var n in new[] { "001_a.sql", "002_b.sql", "004_d.sql" }) File.WriteAllText(Path.Combine(dossier, n), "");
        File.WriteAllText(Path.Combine(dossier, "101b_x.sql"), "");   // script « b » : hors de la suite numérotée
        var scripts = OutilsPostgres.ScriptsNumerotes(dossier);
        Assert.Equal(3, scripts.Count);
        Assert.Contains("003", Assert.Throws<ExceptionOutil>(() => OutilsPostgres.ControlerSuiteSansTrou(scripts)).Message);
        OutilsPostgres.ControlerSuiteSansTrou(scripts, [3]);                                               // trou toléré s'il est déclaré non attribué
        Assert.Contains("non attribués", Assert.Throws<ExceptionOutil>(() => OutilsPostgres.ControlerSuiteSansTrou(scripts, [2, 3])).Message);
        Assert.Throws<ExceptionOutil>(() => OutilsPostgres.ScriptsNumerotes(Path.Combine(_tmp, "vide")));
        Assert.Equal(17_000, InstallationPostgres.NumeroVersion("17"));
        Assert.Equal(17_002, InstallationPostgres.NumeroVersion("17.2"));
        // Revue : un ancien 9.6 installé à côté ne passe jamais devant le 18
        Assert.True(InstallationPostgres.NumeroVersion("18") > InstallationPostgres.NumeroVersion("9.6"));
    }

    // ---- PC de secours, compte du service -----------------------------------------------------------------------------

    [Fact]
    public async Task La_bascule_sur_le_pc_de_secours_en_essai_ne_modifie_rien_et_donne_l_adresse_aux_postes()
    {
        var b = Creer();
        var bin = CreerPostgres();
        var api = CreerApi();
        Directory.CreateDirectory(Path.Combine(api, "database"));
        File.WriteAllText(Path.Combine(api, "database", "001_a.sql"), "");
        var copies = Path.Combine(_tmp, "Copies");
        Directory.CreateDirectory(copies);
        File.WriteAllText(Path.Combine(copies, "pharmacie_2026-11-29_2000.dump"), "x");
        var attendu = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("x"u8.ToArray()));
        File.WriteAllText(Path.Combine(copies, "pharmacie_2026-11-29_2000.dump.sha256"), attendu + "  pharmacie.dump");
        Assert.Equal(0, await Lancer(b, "basculer-pc-secours", "--Copies", copies, "--DossierApi", api, "--PgBin", bin, "--Essai"));
        Assert.Equal(["--list"], b.Lanceur.Appels.Single().Arguments.Take(1));          // seule lecture de la copie
        Assert.Contains(b.Sortie.Lignes, l => l.Contains("Empreinte SHA-256 vérifiée"));
        Assert.Contains(b.Sortie.Lignes, l => l.Contains("https://192.168.1.10:5443/"));
        Assert.Contains(b.Sortie.Lignes, l => l.Contains("aucune base ni aucun service n'a été modifié"));
        Assert.Equal(0, b.Saisie.Demandes);

        // Empreinte différente : copie abîmée refusée avant toute restauration
        File.WriteAllText(Path.Combine(copies, "pharmacie_2026-11-29_2000.dump.sha256"), new string('0', 64));
        b = Creer();
        Assert.Equal(1, await Lancer(b, "basculer-pc-secours", "--Copies", copies, "--DossierApi", api, "--PgBin", bin, "--Essai"));
        Assert.Contains("Copie abîmée", b.Sortie.Erreurs.Last());
        Assert.Empty(b.Lanceur.Appels);
    }

    [Fact]
    public async Task Le_compte_du_service_en_simulation_ne_lance_que_la_lecture_du_service()
    {
        var b = Creer();
        b.Lanceur.Reponse = d => d.Arguments[0] == "query" ? new ResultatProcessus(0, ["        STATE              : 4  RUNNING"], []) : new ResultatProcessus(0, [], []);
        Assert.Equal(0, await Lancer(b, "passer-api-compte-service", "--WhatIf", "--DossierDonnees", Path.Combine(_tmp, "D"), "--DossierApi", CreerApi(), "--DossiersCles", Path.Combine(_tmp, "cles")));
        Assert.All(b.Lanceur.Appels, a => Assert.Equal("query", a.Arguments[0]));
        Assert.DoesNotContain(b.Lanceur.Appels, a => a.Executable.EndsWith("icacls.exe"));
        Assert.False(Directory.Exists(Path.Combine(_tmp, "D")));

        // Service absent : refus avant toute modification
        b = Creer();
        b.Lanceur.Reponse = _ => new ResultatProcessus(1060, [], []);
        Assert.Equal(1, await Lancer(b, "passer-api-compte-service", "--DossierDonnees", Path.Combine(_tmp, "D")));
        Assert.Contains("introuvable", b.Sortie.Erreurs.Last());
    }

    [Fact]
    public async Task Le_compte_du_service_pose_les_droits_avant_de_changer_de_compte_et_annuler_remet_localsystem()
    {
        var b = Creer();
        var donnees = Path.Combine(_tmp, "Donnees");
        b.Lanceur.Reponse = d => d.Arguments[0] == "query" ? new ResultatProcessus(0, ["        STATE              : 4  RUNNING"], []) : new ResultatProcessus(0, [], []);
        Assert.Equal(0, await Lancer(b, "passer-api-compte-service", "--DossierDonnees", donnees, "--DossierApi", CreerApi(), "--DossiersCles", Path.Combine(_tmp, "cles")));
        var executables = b.Lanceur.Appels.Select(a => Path.GetFileName(a.Executable) + ":" + a.Arguments[0]).ToList();
        var posDroits = executables.FindIndex(e => e.StartsWith("icacls.exe"));
        var posConfig = executables.IndexOf("sc.exe:config");
        Assert.True(posDroits >= 0 && posConfig > posDroits, "Les droits précèdent le changement de compte (aucune coupure).");
        var config = b.Lanceur.De("sc.exe").Single(a => a.Arguments[0] == "config");
        Assert.Equal(["config", "Tracodex API", "obj=", @"NT SERVICE\Tracodex API"], config.Arguments);
        Assert.Contains(b.Lanceur.De("icacls.exe"), a => a.Arguments.Contains(@"NT SERVICE\Tracodex API:(OI)(CI)M") && a.Arguments[0] == donnees);

        b = Creer();
        b.Lanceur.Reponse = d => d.Arguments[0] == "query" ? new ResultatProcessus(0, ["        STATE              : 4  RUNNING"], []) : new ResultatProcessus(0, [], []);
        Assert.Equal(0, await Lancer(b, "passer-api-compte-service", "--Annuler", "--DossierApi", CreerApi(), "--DossiersCles", Path.Combine(_tmp, "cles")));
        Assert.Equal(["config", "Tracodex API", "obj=", "LocalSystem"], b.Lanceur.De("sc.exe").Single(a => a.Arguments[0] == "config").Arguments);
    }

    [Fact]
    public async Task Le_compte_du_service_recoit_un_droit_explicite_sur_les_fichiers_proteges_et_le_controle()
    {
        // Essai en machines virtuelles du 2026-12-18 : « (OI)(CI) /T » ne touchait pas ces fichiers (héritage coupé), l'API s'arrêtait
        var donnees = Path.Combine(_tmp, "Donnees");
        Directory.CreateDirectory(Path.Combine(donnees, "Offre"));
        foreach (var f in new[] { "secrets-serveur.dat", "cle-integrite.dat", Path.Combine("Offre", "date-plancher.json") }) File.WriteAllText(Path.Combine(donnees, f), "x");
        const string compte = @"NT SERVICE\Tracodex API";

        var b = Creer();
        b.Lanceur.Reponse = d => d.Arguments[0] == "query" ? new ResultatProcessus(0, ["        STATE              : 4  RUNNING"], [])
            : d.Executable.EndsWith("icacls.exe") && d.Arguments.Count == 1 ? new ResultatProcessus(0, [$"{d.Arguments[0]} {compte}:(R)"], [])
            : new ResultatProcessus(0, [], []);
        Assert.Equal(0, await Lancer(b, "passer-api-compte-service", "--DossierDonnees", donnees, "--DossierApi", CreerApi(), "--DossiersCles", Path.Combine(_tmp, "cles")));
        var icacls = b.Lanceur.De("icacls.exe").ToList();
        Assert.Contains(icacls, a => a.Arguments[0] == Path.Combine(donnees, "secrets-serveur.dat") && a.Arguments.Contains($"{compte}:(R)"));
        Assert.Contains(icacls, a => a.Arguments[0] == Path.Combine(donnees, "cle-integrite.dat") && a.Arguments.Contains($"{compte}:(R)"));
        Assert.Contains(icacls, a => a.Arguments[0] == Path.Combine(donnees, "Offre", "date-plancher.json") && a.Arguments.Contains($"{compte}:(M)"));
        Assert.DoesNotContain(icacls, a => a.Arguments[0].EndsWith(".dat") && a.Arguments.Any(x => x.Contains("(OI)")));
        var positions = b.Lanceur.Appels.Select(a => Path.GetFileName(a.Executable) + ":" + a.Arguments[0]).ToList();
        Assert.True(positions.FindLastIndex(e => e.EndsWith("date-plancher.json")) < positions.IndexOf("sc.exe:config"), "Droits posés avant le changement de compte.");

        // Droit absent après icacls (liste sans le compte) : refus, le compte n'est pas changé
        b = Creer();
        b.Lanceur.Reponse = d => d.Arguments[0] == "query" ? new ResultatProcessus(0, ["        STATE              : 4  RUNNING"], []) : new ResultatProcessus(0, [], []);
        Assert.Equal(1, await Lancer(b, "passer-api-compte-service", "--DossierDonnees", donnees, "--DossierApi", CreerApi(), "--DossiersCles", Path.Combine(_tmp, "cles")));
        Assert.Contains("Droit absent", b.Sortie.Erreurs.Last());
        Assert.DoesNotContain(b.Lanceur.De("sc.exe"), a => a.Arguments[0] == "config");
    }

    [Fact]
    public async Task Le_compte_du_service_recoit_la_lecture_de_la_cle_du_certificat_https()
    {
        // Essai en machines virtuelles du 2026-12-18 : sans ce droit, le port 5443 coupait toute poignée de main TLS
        const string compte = @"NT SERVICE\Tracodex API";
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var demande = new System.Security.Cryptography.X509Certificates.CertificateRequest(FabriqueCertificats.SujetServeur, rsa,
            System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var cert = demande.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(30));
        var cle = Path.Combine(_tmp, "cle-https");

        var b = Creer();
        var magasin = new MagasinHttpsSimule(); magasin.My.Add(cert); magasin.Fichiers.Add(cle);
        b = b with { C = new ContexteOutil(b.Sortie, b.Lanceur, b.Systeme, b.Saisie, b.Journal) { Droits = new PoseDroitsSimulee(), Certificats = magasin } };
        b.Lanceur.Reponse = d => d.Arguments[0] == "query" ? new ResultatProcessus(0, ["        STATE              : 4  RUNNING"], [])
            : d.Executable.EndsWith("icacls.exe") && d.Arguments.Count == 1 ? new ResultatProcessus(0, [$"{d.Arguments[0]} {compte}:(R)"], [])
            : new ResultatProcessus(0, [], []);
        Assert.Equal(0, await Lancer(b, "passer-api-compte-service", "--DossierDonnees", Path.Combine(_tmp, "D"), "--DossierApi", CreerApi(), "--DossiersCles", Path.Combine(_tmp, "cles")));
        Assert.Contains(b.Lanceur.De("icacls.exe"), a => a.Arguments[0] == cle && a.Arguments.Contains($"{compte}:(R)"));
        var positions = b.Lanceur.Appels.Select(a => Path.GetFileName(a.Executable) + ":" + a.Arguments[0]).ToList();
        Assert.True(positions.IndexOf("icacls.exe:" + cle) < positions.IndexOf("sc.exe:config"), "Droit posé avant le changement de compte.");
    }

    // ---- Journal -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Le_journal_des_passages_ne_garde_que_le_nom_de_la_commande_et_le_code()
    {
        var b = Creer();
        await Lancer(b, "creer_dossier_journaux", "--Racine", Path.Combine(_tmp, "J"), "--CompteService", @"DOMAINE\secret-compte");
        Assert.Equal(["INFO creer_dossier_journaux début", "INFO creer_dossier_journaux fin, code 0"], b.Journal.Lignes);

        var dossier = Path.Combine(_tmp, "journaux");
        var systeme = new SystemeSimule(_tmp);
        systeme.Env["PHARMA_LOGS_SCRIPTS"] = dossier;
        new JournalOutil(systeme).Ecrire("sauvegarde_pharmacie", "INFO", "début");
        new JournalOutil(systeme).EcrireControle("Api/x.dll : contenu modifié");
        Assert.Contains("INFO outil-sauvegarde_pharmacie début", File.ReadAllText(Path.Combine(dossier, "outils.log")));
        Assert.Contains("CRITIQUE controle-livraison Api/x.dll", File.ReadAllText(Path.Combine(dossier, "controle-livraison.log")));
    }
}
