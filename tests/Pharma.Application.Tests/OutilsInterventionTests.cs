using System.Text;
using Pharma.Outils;

namespace Pharma.Application.Tests;

/// <summary>
/// Intervention d'un tiers sur le PC serveur (lot « export », 2026-12-13) : règles (durée, niveau, mot de passe), état local, audit, journaux Windows, texte du
/// rapport, ouverture et fermeture avec TOUS les appels à Windows et à PostgreSQL SIMULÉS (aucun compte Windows créé, aucun audit changé, aucune base touchée),
/// vérification des comptes administrateurs, nom d'application PostgreSQL des outils.
/// </summary>
public sealed class OutilsInterventionTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "intervention_" + Guid.NewGuid().ToString("N"));

    public OutilsInterventionTests() => Directory.CreateDirectory(_tmp);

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
        public DateTime Maintenant_ { get; set; } = new(2026, 12, 13, 10, 0, 0);
        public Dictionary<string, string?> Env { get; } = new() { ["USERDOMAIN"] = "PCSERVEUR", ["USERNAME"] = "admin-pc" };
        public DateTime Maintenant() => Maintenant_;
        public bool EstAdministrateur() => Admin;
        public string? Variable(string nom) => Env.GetValueOrDefault(nom);
        public string? VariableMachine(string nom) => null;
        public void PoserVariableMachine(string nom, string? valeur) { }
        public string DossierSysteme => Path.Combine(racine, "Windows", "System32");
        public string DossierLogs => Path.Combine(racine, "Logs");
        public string DossierProgramData => Path.Combine(racine, "ProgramData");
        public string DossierAppData => Path.Combine(racine, "AppData");
        public string DossierProgramFiles => Path.Combine(racine, "Program Files");
        public Task AttendreAsync(TimeSpan duree, CancellationToken ct) => Task.CompletedTask;
        public Task<int?> CodeHttpAsync(string url, TimeSpan delai, CancellationToken ct) => Task.FromResult<int?>(200);
        public IReadOnlyList<string> AdressesIPv4() => ["192.168.1.10"];
    }

    private sealed class SaisieSimulee : ISaisieOutil
    {
        public int Demandes { get; private set; }
        public string DemanderSecret(string invite) { Demandes++; return "mot-de-passe-base-d-essai"; }
        public string DemanderTexte(string invite) => "OUI";
        public bool Confirmer(string question) => true;
    }

    private sealed class JournalSimule : IJournalOutil
    {
        public List<string> Lignes { get; } = [];
        public void Ecrire(string commande, string niveau, string message) => Lignes.Add($"{niveau} {commande} {message}");
        public void EcrireControle(string message) => Lignes.Add("CONTROLE " + message);
    }

    private sealed class ComptesSimules : IComptesTemporaires
    {
        public HashSet<string> Presents { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Appels { get; } = [];
        public string? MotDePasseRecu { get; private set; }
        public bool? Administrateur { get; private set; }
        public DateTime? Expiration { get; private set; }
        public List<string> Membres { get; set; } = [];
        public bool ProfilSupprime { get; set; } = true;
        public bool Existe(string nom) => Presents.Contains(nom);
        public void CreerTemporaire(string nom, string motDePasse, string description, DateTime expirationLocale, bool administrateur)
        {
            Appels.Add("creer " + nom);
            Presents.Add(nom);
            MotDePasseRecu = motDePasse;
            Administrateur = administrateur;
            Expiration = expirationLocale;
        }
        public void Desactiver(string nom) => Appels.Add("desactiver " + nom);
        public bool SupprimerAvecProfil(string nom) { Appels.Add("supprimer " + nom); Presents.Remove(nom); return ProfilSupprime; }
        public IReadOnlyList<string> MembresAdministrateurs() => Membres;
    }

    private sealed class AuditSimule : IAuditFichiers
    {
        public List<string> Appels { get; } = [];
        public void AjouterLecture(string dossier, string compte) => Appels.Add($"ajouter {dossier} {compte}");
        public void Retirer(string dossier, string compte) => Appels.Add($"retirer {dossier} {compte}");
    }

    private sealed class PlanificateurSimule : IPlanificateur
    {
        public HashSet<string> Taches { get; } = [];
        public List<(string Nom, string Exe, string Arguments, DateTime Quand)> Creees { get; } = [];
        public bool Existe(string nom) => Taches.Contains(nom);
        public void Creer(TachePlanifiee tache, string motDePasse) => throw new NotSupportedException();
        public void Supprimer(string nom) => Taches.Remove(nom);
        public void CreerUneFoisSysteme(string nom, string executable, string arguments, string dossierTravail, DateTime quand, string description)
        {
            Taches.Add(nom);
            Creees.Add((nom, executable, arguments, quand));
        }
    }

    private sealed record Banc(ContexteOutil C, SortieSimulee Sortie, LanceurSimule Lanceur, SystemeSimule Systeme, JournalSimule Journal, ComptesSimules Comptes,
        AuditSimule Audit, PlanificateurSimule Planificateur, string DossierEtat, string DonneesPg);

    private const string SauvegardeAudit =
        "Machine Name,Policy Target,Subcategory,Subcategory GUID,Inclusion Setting,Exclusion Setting,Setting Value\n"
        + "PC,System,Logon,{0CCE9215-69AE-11D9-BED3-505054503030},Success,,1\n"
        + "PC,System,Logoff,{0CCE9216-69AE-11D9-BED3-505054503030},No Auditing,,0\n"
        + "PC,System,File System,{0CCE921D-69AE-11D9-BED3-505054503030},No Auditing,,0\n"
        + "PC,System,Autre,{0CCE9999-69AE-11D9-BED3-505054503030},Failure,,2\n";

    private Banc Creer(string suffixe = "")
    {
        var sortie = new SortieSimulee();
        var lanceur = new LanceurSimule();
        var systeme = new SystemeSimule(Path.Combine(_tmp, "pc" + suffixe));
        var comptes = new ComptesSimules();
        var audit = new AuditSimule();
        var plan = new PlanificateurSimule();
        var journal = new JournalSimule();
        var dossierEtat = Path.Combine(_tmp, "etat" + suffixe);
        var bin = Path.Combine(systeme.DossierProgramFiles, "PostgreSQL", "16", "bin");
        var donnees = Path.Combine(systeme.DossierProgramFiles, "PostgreSQL", "16", "data");
        Directory.CreateDirectory(bin);
        Directory.CreateDirectory(donnees);
        File.WriteAllText(Path.Combine(bin, "psql.exe"), "");
        Directory.CreateDirectory(Path.Combine(systeme.DossierProgramData, "Tracodex"));
        File.WriteAllText(Path.Combine(systeme.DossierProgramData, "Tracodex", "pgpass.conf"), "localhost:5432:*:pharma_app:x");
        var contexte = new ContexteOutil(sortie, lanceur, systeme, new SaisieSimulee(), journal)
        {
            ComptesTemporaires = comptes,
            AuditFichiers = audit,
            Planificateur = plan,
            ExecutableOutil = Path.Combine(_tmp, "Api", "Tracodex.Api.exe"),
        };
        lanceur.Reponse = d => Reponse(d, lanceur);
        return new Banc(contexte, sortie, lanceur, systeme, journal, comptes, audit, plan, dossierEtat, donnees);
    }

    private const string XmlSecurite =
        """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event"><System><EventID>4624</EventID><TimeCreated SystemTime="2026-12-13T09:05:00.000Z"/></System>
        <EventData><Data Name="TargetUserName">TracodexIntervention</Data><Data Name="LogonType">10</Data><Data Name="IpAddress">192.168.1.77</Data></EventData></Event>
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event"><System><EventID>4663</EventID><TimeCreated SystemTime="2026-12-13T09:10:00.000Z"/></System>
        <EventData><Data Name="SubjectUserName">TracodexIntervention</Data><Data Name="ObjectName">C:\Program Files\PostgreSQL\16\data\base</Data><Data Name="ProcessName">C:\Windows\explorer.exe</Data></EventData></Event>
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event"><System><EventID>4634</EventID><TimeCreated SystemTime="2026-12-13T09:30:00.000Z"/></System>
        <EventData><Data Name="TargetUserName">TracodexIntervention</Data></EventData></Event>
        """;

    private const string XmlServices =
        """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event"><System><EventID>7036</EventID><TimeCreated SystemTime="2026-12-13T09:15:00.000Z"/></System>
        <EventData><Data Name="param1">postgresql-x64-16</Data><Data Name="param2">arrêté</Data></EventData></Event>
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event"><System><EventID>7036</EventID><TimeCreated SystemTime="2026-12-13T09:16:00.000Z"/></System>
        <EventData><Data Name="param1">Spooler</Data><Data Name="param2">en cours d'exécution</Data></EventData></Event>
        """;

    private ResultatProcessus Reponse(DemandeProcessus d, LanceurSimule lanceur)
    {
        var exe = Path.GetFileName(d.Executable).ToLowerInvariant();
        switch (exe)
        {
            case "auditpol.exe" when d.Arguments[0] == "/backup":
                File.WriteAllText(d.Arguments[1]["/file:".Length..], SauvegardeAudit);
                return new ResultatProcessus(0, [], []);
            case "wevtutil.exe":
                var requete = d.Arguments[2];
                if (requete.Contains("EventID=1102", StringComparison.Ordinal)) return new ResultatProcessus(0, [], []);
                if (requete.Contains("Service Control Manager", StringComparison.Ordinal)) return new ResultatProcessus(0, XmlServices.Split('\n'), []);
                return new ResultatProcessus(0, XmlSecurite.Split('\n'), []);
            case "psql.exe":
                var sql = d.Entree ?? "";
                if (sql.Contains("SELECT count(*) FROM intervention_technique", StringComparison.Ordinal)) return new ResultatProcessus(0, [OuverteEnBase ? "1" : "0"], []);
                if (sql.Contains("INSERT INTO intervention_technique", StringComparison.Ordinal)) return new ResultatProcessus(0, ["42"], []);
                if (sql.Contains("FROM connexion_base_externe", StringComparison.Ordinal))
                    return new ResultatProcessus(0, ["[{\"detectee_le\":\"2026-12-13T10:20:00+01:00\",\"compte\":\"postgres\",\"application\":\"pgAdmin 4\",\"adresse\":\"127.0.0.1\",\"outil\":false}]"], []);
                if (sql.Contains("UPDATE intervention_technique SET fermee_le", StringComparison.Ordinal)) return BaseHs ? new ResultatProcessus(2, [], ["connexion refusée"]) : new ResultatProcessus(0, ["42"], []);
                if (sql.Contains("INSERT INTO message_sortant", StringComparison.Ordinal)) return new ResultatProcessus(0, [DestinatairesMail.ToString()], []);
                if (sql.Contains("json_agg(json_build_object('id'", StringComparison.Ordinal)) return new ResultatProcessus(0, ["[]"], []);
                return new ResultatProcessus(0, ["42"], []);
            default:
                return new ResultatProcessus(0, [], []);
        }
    }

    public bool OuverteEnBase { get; set; }
    public bool BaseHs { get; set; }
    public int DestinatairesMail { get; set; } = 1;

    private static Task<int> Lancer(Banc b, params string[] args) => ProgrammeOutil.ExecuterAsync(["outil", .. args], b.C, CancellationToken.None);

    private static string[] ArgsOuverture(Banc b, params string[] en_plus) =>
        ["ouvrir-intervention", "--Intervenant", "Karim Test", "--Societe", "Dépannage SARL", "--Motif", "Disque en panne", "--Niveau", "standard", "--DossierEtat", b.DossierEtat, .. en_plus];

    private static string TexteDuJournalEtDesAppels(Banc b) =>
        string.Join("\n", b.Journal.Lignes)
        + string.Join("\n", b.Lanceur.Appels.SelectMany(a => a.Arguments.Concat([a.Entree ?? ""]).Concat(a.Environnement?.Values.Select(v => v ?? "") ?? [])));

    // ---- Règles ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void La_duree_est_de_4_heures_par_defaut_et_bornee_de_1_a_72_heures()
    {
        var analyse = (params string[] a) => ArgumentsOutil.Analyser(a, ["DureeHeures"]);
        Assert.Equal(4, RegleIntervention.Duree(analyse()));
        Assert.Equal(1, RegleIntervention.Duree(analyse("--DureeHeures", "1")));
        Assert.Equal(72, RegleIntervention.Duree(analyse("--DureeHeures", "72")));
        Assert.Throws<ExceptionOutil>(() => RegleIntervention.Duree(analyse("--DureeHeures", "0")));
        Assert.Throws<ExceptionOutil>(() => RegleIntervention.Duree(analyse("--DureeHeures", "73")));
        Assert.Throws<ExceptionOutil>(() => RegleIntervention.Duree(analyse("--DureeHeures", "-4")));
    }

    [Fact]
    public void Le_niveau_de_droits_est_obligatoire_et_jamais_suppose()
    {
        var analyse = (params string[] a) => ArgumentsOutil.Analyser(a, ["Niveau"]);
        Assert.Throws<ExceptionOutil>(() => RegleIntervention.Administrateur(analyse()));
        Assert.Throws<ExceptionOutil>(() => RegleIntervention.Administrateur(analyse("--Niveau", "root")));
        Assert.False(RegleIntervention.Administrateur(analyse("--Niveau", "standard")));
        Assert.True(RegleIntervention.Administrateur(analyse("--Niveau", "Administrateur")));
    }

    [Fact]
    public void Les_textes_libres_tiennent_sur_une_ligne_sans_guillemet()
    {
        var analyse = (params string[] a) => ArgumentsOutil.Analyser(a, ["Motif"]);
        Assert.Equal("Disque en panne", RegleIntervention.Ligne(analyse("--Motif", "  Disque en panne "), "Motif", true));
        Assert.Throws<ExceptionOutil>(() => RegleIntervention.Ligne(analyse("--Motif", "a \"b\""), "Motif", true));
        Assert.Throws<ExceptionOutil>(() => RegleIntervention.Ligne(analyse("--Motif", "a\nb"), "Motif", true));
        Assert.Throws<ExceptionOutil>(() => RegleIntervention.Ligne(analyse(), "Motif", true));
        Assert.Equal("", RegleIntervention.Ligne(analyse(), "Motif", false));
    }

    [Fact]
    public void Le_mot_de_passe_est_fort_et_different_a_chaque_fois()
    {
        var vus = new HashSet<string>();
        for (var i = 0; i < 50; i++)
        {
            var m = RegleIntervention.GenererMotDePasse();
            Assert.Equal(20, m.Length);
            Assert.Contains(m, char.IsUpper);
            Assert.Contains(m, char.IsLower);
            Assert.Contains(m, char.IsDigit);
            Assert.Contains(m, ch => !char.IsLetterOrDigit(ch));
            vus.Add(m);
        }
        Assert.Equal(50, vus.Count);
    }

    [Fact]
    public void Un_compte_est_membre_si_son_nom_correspond_avec_ou_sans_domaine()
    {
        Assert.True(RegleIntervention.MembreCorrespond(@"PCSERVEUR\titulaire", "titulaire"));
        Assert.True(RegleIntervention.MembreCorrespond(@"PCSERVEUR\Titulaire", @"PCSERVEUR\titulaire"));
        Assert.False(RegleIntervention.MembreCorrespond(@"AUTREPC\titulaire", @"PCSERVEUR\titulaire"));
        Assert.False(RegleIntervention.MembreCorrespond(@"PCSERVEUR\admin-pc", "titulaire"));
        Assert.False(RegleIntervention.MembreCorrespond(@"PCSERVEUR\admin-pc", ""));
    }

    [Fact]
    public void L_etat_local_se_relit_a_l_identique_et_ne_contient_aucun_mot_de_passe()
    {
        var etat = new EtatIntervention(42, "TracodexIntervention", new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.FromHours(1)),
            new DateTimeOffset(2026, 12, 13, 14, 0, 0, TimeSpan.FromHours(1)), true, "Karim Test", "SARL", "Disque en panne", @"PC\admin", 12, @"C:\PG\data", "localhost", 5432,
            "tracodex", "pharma_app", @"C:\PG\bin", new Dictionary<string, int> { [AuditIntervention.Ouverture] = 1, [AuditIntervention.Fermeture] = 0 }, null);
        var relu = EtatIntervention.Lire(etat.Serialiser());
        Assert.Equal(etat.Id, relu.Id);
        Assert.Equal(etat.Ouverte, relu.Ouverte);
        Assert.Equal(etat.FinPrevue, relu.FinPrevue);
        Assert.True(relu.Administrateur);
        Assert.Equal(12, relu.Reference);
        Assert.Equal(1, relu.AuditAvant[AuditIntervention.Ouverture]);
        Assert.Equal(0, relu.AuditAvant[AuditIntervention.Fermeture]);
        Assert.Null(relu.WindowsFermeLe);
        Assert.DoesNotContain("passe", etat.Serialiser(), StringComparison.OrdinalIgnoreCase);
        var ferme = EtatIntervention.Lire((etat with { WindowsFermeLe = etat.FinPrevue, Administrateur = null }).Serialiser());
        Assert.Equal(etat.FinPrevue, ferme.WindowsFermeLe);
        Assert.Null(ferme.Administrateur);
    }

    [Fact]
    public void L_audit_note_l_etat_d_avant_et_ne_baisse_jamais_un_reglage_existant()
    {
        var avant = AuditIntervention.LireSauvegarde(SauvegardeAudit);
        Assert.Equal(1, avant[AuditIntervention.Ouverture]);
        Assert.Equal(0, avant[AuditIntervention.FichiersSysteme]);
        Assert.Equal(3, AuditIntervention.Voulu(AuditIntervention.Ouverture, 1));       // succès déjà actif, échec ajouté
        Assert.Equal(3, AuditIntervention.Voulu(AuditIntervention.FichiersSysteme, 0));
        Assert.Equal(1, AuditIntervention.Voulu(AuditIntervention.Fermeture, 0));
        Assert.Equal(3, AuditIntervention.Voulu(AuditIntervention.Fermeture, 2));       // jamais moins qu'avant
        Assert.Equal(["/set", $"/subcategory:{AuditIntervention.Ouverture}", "/success:enable", "/failure:disable"], AuditIntervention.Arguments(AuditIntervention.Ouverture, 1));
        Assert.Throws<ExceptionOutil>(() => AuditIntervention.LireSauvegarde("a,b\n1,2"));
        Assert.Throws<ExceptionOutil>(() => AuditIntervention.LireSauvegarde("Subcategory GUID,Setting Value\n{0CCE9215-69AE-11D9-BED3-505054503030},1"));   // sous-catégories manquantes
    }

    [Fact]
    public void Les_journaux_windows_se_lisent_et_les_requetes_bornent_le_compte_et_la_periode()
    {
        var evenements = JournauxIntervention.Analyser(XmlSecurite);
        Assert.Equal([4624, 4663, 4634], evenements.Select(e => e.Id));
        Assert.Equal("10", evenements[0].Champ("LogonType"));
        Assert.Equal(new DateTimeOffset(2026, 12, 13, 9, 5, 0, TimeSpan.Zero), evenements[0].Heure);
        Assert.Empty(JournauxIntervention.Analyser(""));
        Assert.Throws<ExceptionOutil>(() => JournauxIntervention.Analyser("<pas du xml"));

        var requete = JournauxIntervention.RequeteSecurite("TracodexIntervention", new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.FromHours(1)), new DateTimeOffset(2026, 12, 13, 14, 0, 0, TimeSpan.FromHours(1)));
        Assert.Contains("EventID=4624", requete);
        Assert.Contains("EventID=4663", requete);
        Assert.Contains("'TracodexIntervention'", requete);
        Assert.Contains("2026-12-13T09:00:00.000Z", requete);   // UTC
        Assert.Contains("2026-12-13T13:00:00.000Z", requete);
        Assert.Throws<ExceptionOutil>(() => JournauxIntervention.RequeteSecurite("x' or '1'='1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        Assert.Contains("EventID=1102", JournauxIntervention.RequeteEffacement(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        Assert.Contains("Service Control Manager", JournauxIntervention.RequeteServices(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        Assert.Equal(["qe", "Security", "/q:*", "/f:xml", "/e:Evenements"], JournauxIntervention.ArgumentsRequete("Security", "*"));
    }

    [Fact]
    public void Le_rapport_dit_qui_quand_les_sessions_les_acces_les_arrets_de_postgresql_et_les_connexions_hors_api()
    {
        var etat = new EtatIntervention(42, "TracodexIntervention", new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 13, 14, 0, 0, TimeSpan.Zero),
            true, "Karim Test", "Dépannage SARL", "Disque en panne", @"PCSERVEUR\admin-pc", 12, @"C:\PG\data", "localhost", 5432, "tracodex", "pharma_app", @"C:\PG\bin",
            new Dictionary<string, int>(), null);
        var rapport = RapportIntervention.Construire(etat, new DateTimeOffset(2026, 12, 13, 11, 0, 0, TimeSpan.Zero), false, ["compte supprimé : fait."],
            JournauxIntervention.Analyser(XmlSecurite), true, JournauxIntervention.Analyser(XmlServices),
            [new ConnexionExterneRapport(new DateTimeOffset(2026, 12, 13, 9, 20, 0, TimeSpan.Zero), "postgres", "pgAdmin 4", "127.0.0.1", false)]);
        Assert.Contains("n° 42", rapport);
        Assert.Contains("Karim Test (Dépannage SARL)", rapport);
        Assert.Contains("Disque en panne", rapport);
        Assert.Contains(@"PCSERVEUR\admin-pc", rapport);
        Assert.Contains("ADMINISTRATEUR du PC", rapport);
        Assert.Contains("n° d'intervention du serveur central : 12", rapport, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Bureau à distance, depuis 192.168.1.77", rapport);
        Assert.Contains("fermeture de session", rapport);
        Assert.Contains(@"C:\Program Files\PostgreSQL\16\data\base", rapport);
        Assert.Contains("postgresql-x64-16 : état « arrêté »", rapport);
        Assert.DoesNotContain("Spooler", rapport);   // seuls les événements du service PostgreSQL
        Assert.Contains("pgAdmin 4", rapport);
        Assert.Contains("EFFACÉ", rapport);
        Assert.Contains("compte supprimé : fait.", rapport);
        Assert.Contains("Limites de ce rapport", rapport);

        var vide = RapportIntervention.Construire(etat with { Administrateur = false, Reference = null }, new DateTimeOffset(2026, 12, 13, 11, 0, 0, TimeSpan.Zero), true, [], [], false, [], []);
        Assert.Contains("automatique à l'échéance", vide);
        Assert.Contains("Aucune ouverture ni fermeture de session relevée.", vide);
        Assert.Contains("Aucun arrêt, démarrage ni changement du service PostgreSQL relevé.", vide);
        Assert.Contains("Aucune connexion relevée.", vide);
        Assert.DoesNotContain("EFFACÉ", vide);
    }

    // ---- Nom d'application PostgreSQL ------------------------------------------------------------------------------------

    [Fact]
    public async Task Toute_connexion_postgresql_de_l_outil_porte_un_nom_d_application_qui_commence_par_Tracodex_Outil()
    {
        Assert.Equal("Tracodex.Outil.sauvegarde_pharmacie", LanceurNommeApplication.Nom("sauvegarde_pharmacie"));
        Assert.Equal("Tracodex.Outil.ouvrir-intervention", LanceurNommeApplication.Nom("ouvrir-intervention"));
        Assert.Equal("Tracodex.Outil.a_b", LanceurNommeApplication.Nom("a b"));

        var b = Creer();
        Assert.Equal(0, await Lancer(b, ArgsOuverture(b)));
        var psql = b.Lanceur.De("psql.exe").ToList();
        Assert.NotEmpty(psql);
        Assert.All(psql, p => Assert.StartsWith("Tracodex.Outil", p.Environnement!["PGAPPNAME"]));
        Assert.Equal("Tracodex.Outil.ouvrir-intervention", psql[0].Environnement!["PGAPPNAME"]);
        // Les programmes qui ne sont pas PostgreSQL ne reçoivent rien
        Assert.All(b.Lanceur.De("icacls.exe").Concat(b.Lanceur.De("auditpol.exe")), p => Assert.True(p.Environnement is null || !p.Environnement.ContainsKey("PGAPPNAME")));

        // Un nom déjà donné par la commande n'est jamais écrasé
        var lanceur = new LanceurSimule();
        var decore = new LanceurNommeApplication(lanceur, "x");
        await decore.LancerAsync(new DemandeProcessus(@"C:\pg\pg_dump.exe", []) { Environnement = new Dictionary<string, string?> { ["PGAPPNAME"] = "Tracodex.Outil.perso", ["PGPASSFILE"] = "f" } }, CancellationToken.None);
        await decore.LancerAsync(new DemandeProcessus(@"C:\pg\pg_restore.exe", []), CancellationToken.None);
        Assert.Equal("Tracodex.Outil.perso", lanceur.Appels[0].Environnement!["PGAPPNAME"]);
        Assert.Equal("f", lanceur.Appels[0].Environnement!["PGPASSFILE"]);
        Assert.Equal("Tracodex.Outil.x", lanceur.Appels[1].Environnement!["PGAPPNAME"]);
    }

    // ---- ouvrir-intervention ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task L_ouverture_refuse_sans_elevation_sans_niveau_ou_avec_une_duree_hors_bornes_sans_rien_modifier()
    {
        var b = Creer();
        b.Systeme.Admin = false;
        Assert.Equal(1, await Lancer(b, ArgsOuverture(b)));
        Assert.Contains("administrateur", b.Sortie.Tout);

        b = Creer("2");
        Assert.Equal(1, await Lancer(b, "ouvrir-intervention", "--Intervenant", "K", "--Motif", "m", "--DossierEtat", b.DossierEtat));   // niveau manquant
        Assert.Equal(1, await Lancer(b, ArgsOuverture(b, "--DureeHeures", "100")));
        Assert.Equal(1, await Lancer(b, "ouvrir-intervention", "--Motif", "m", "--Niveau", "standard"));                                   // intervenant manquant
        foreach (var x in new[] { b })
        {
            Assert.Empty(x.Comptes.Appels);
            Assert.Empty(x.Audit.Appels);
            Assert.Empty(x.Lanceur.Appels);
            Assert.Empty(x.Planificateur.Creees);
            Assert.False(Directory.Exists(x.DossierEtat));
        }
    }

    [Fact]
    public async Task L_ouverture_cree_le_compte_trace_planifie_inscrit_et_affiche_le_mot_de_passe_une_seule_fois_sans_jamais_l_ecrire()
    {
        var b = Creer();
        Assert.Equal(0, await Lancer(b, ArgsOuverture(b, "--DureeHeures", "6", "--ReferenceCentrale", "12")));

        Assert.Equal(["creer TracodexIntervention"], b.Comptes.Appels);
        Assert.False(b.Comptes.Administrateur);
        Assert.Equal(new DateTime(2026, 12, 13, 16, 0, 0), b.Comptes.Expiration);   // 10:00 + 6 h
        var motDePasse = b.Comptes.MotDePasseRecu!;
        Assert.Equal(20, motDePasse.Length);

        // Audit : état d'avant lu, puis traces activées (ouvertures de session, accès aux fichiers) ; dossier des données tracé
        Assert.Contains(b.Lanceur.Appels, a => a.Executable == "auditpol.exe" && a.Arguments[0] == "/backup");
        var sets = b.Lanceur.De("auditpol.exe").Where(a => a.Arguments[0] == "/set").Select(a => string.Join(' ', a.Arguments)).ToList();
        Assert.Contains($"/set /subcategory:{AuditIntervention.Ouverture} /success:enable /failure:enable", sets);
        Assert.Contains($"/set /subcategory:{AuditIntervention.FichiersSysteme} /success:enable /failure:enable", sets);
        Assert.Contains($"/set /subcategory:{AuditIntervention.Fermeture} /success:enable /failure:disable", sets);
        Assert.False(File.Exists(Path.Combine(b.DossierEtat, "audit-avant.csv")));
        Assert.Equal([$"ajouter {b.DonneesPg} TracodexIntervention"], b.Audit.Appels);

        // Tâche de secours SYSTEM à l'échéance
        var tache = Assert.Single(b.Planificateur.Creees);
        Assert.Equal(RegleIntervention.TacheSecours, tache.Nom);
        Assert.Equal("outil fermer-intervention --Automatique", tache.Arguments);
        Assert.Equal(new DateTime(2026, 12, 13, 16, 0, 0), tache.Quand);
        Assert.EndsWith("Tracodex.Api.exe", tache.Exe);

        // Ligne de la base : valeurs en variables psql, nom d'application des outils
        var insertion = Assert.Single(b.Lanceur.De("psql.exe"), a => (a.Entree ?? "").Contains("INSERT INTO intervention_technique", StringComparison.Ordinal));
        Assert.Contains("\\set intervenant 'Karim Test'", insertion.Entree);
        Assert.Contains("\\set reference '12'", insertion.Entree);
        Assert.Equal("Tracodex.Outil.ouvrir-intervention", insertion.Environnement!["PGAPPNAME"]);

        // État local : numéro de l'intervention, état d'audit d'avant, aucun mot de passe
        var etat = EtatIntervention.Lire(File.ReadAllText(Path.Combine(b.DossierEtat, Intervention_NomFichier)));
        Assert.Equal(42, etat.Id);
        Assert.Equal(1, etat.AuditAvant[AuditIntervention.Ouverture]);
        Assert.Equal(b.DonneesPg, etat.DossierDonneesPostgres);

        // Mot de passe : affiché UNE fois à l'écran ; ni journal, ni disque, ni appel externe, ni base
        Assert.Single(b.Sortie.Lignes, l => l.Contains(motDePasse, StringComparison.Ordinal));
        Assert.DoesNotContain(motDePasse, TexteDuJournalEtDesAppels(b), StringComparison.Ordinal);
        foreach (var f in Directory.GetFiles(_tmp, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain(motDePasse, File.ReadAllText(f), StringComparison.Ordinal);
    }

    private const string Intervention_NomFichier = "intervention-en-cours.txt";

    [Fact]
    public async Task L_ouverture_en_administrateur_met_le_compte_en_administrateur_seulement_si_c_est_demande()
    {
        var b = Creer();
        var args = ArgsOuverture(b).Select(x => x == "standard" ? "administrateur" : x).ToArray();
        Assert.Equal(0, await Lancer(b, args));
        Assert.True(b.Comptes.Administrateur);
    }

    [Fact]
    public async Task L_ouverture_refuse_si_une_intervention_est_deja_ouverte_compte_etat_local_ou_base()
    {
        var b = Creer();
        b.Comptes.Presents.Add("TracodexIntervention");
        Assert.Equal(1, await Lancer(b, ArgsOuverture(b)));
        Assert.Empty(b.Comptes.Appels);
        Assert.Empty(b.Audit.Appels);

        b = Creer("2");
        Directory.CreateDirectory(b.DossierEtat);
        File.WriteAllText(Path.Combine(b.DossierEtat, Intervention_NomFichier), "id=1\n");
        Assert.Equal(1, await Lancer(b, ArgsOuverture(b)));
        Assert.Empty(b.Comptes.Appels);

        OuverteEnBase = true;
        b = Creer("3");
        Assert.Equal(1, await Lancer(b, ArgsOuverture(b)));
        Assert.Empty(b.Comptes.Appels);
        Assert.Empty(b.Audit.Appels);
        Assert.Empty(b.Lanceur.De("auditpol.exe"));
    }

    [Fact]
    public async Task Si_l_inscription_en_base_echoue_tout_ce_qui_a_ete_fait_est_defait()
    {
        var b = Creer();
        var reponseInitiale = b.Lanceur.Reponse;
        b.Lanceur.Reponse = d => (d.Entree ?? "").Contains("INSERT INTO intervention_technique", StringComparison.Ordinal)
            ? new ResultatProcessus(3, [], ["échec"]) : reponseInitiale(d);
        Assert.Equal(1, await Lancer(b, ArgsOuverture(b)));
        Assert.Equal(["creer TracodexIntervention", "supprimer TracodexIntervention"], b.Comptes.Appels);
        Assert.Equal([$"ajouter {b.DonneesPg} TracodexIntervention", $"retirer {b.DonneesPg} TracodexIntervention"], b.Audit.Appels);
        Assert.Empty(b.Planificateur.Taches);
        Assert.False(File.Exists(Path.Combine(b.DossierEtat, Intervention_NomFichier)));
        // L'audit est remis comme avant : dernière commande par sous-catégorie = valeur d'origine
        var restitutions = b.Lanceur.De("auditpol.exe").Where(a => a.Arguments[0] == "/set").Select(a => string.Join(' ', a.Arguments)).ToList();
        Assert.Contains($"/set /subcategory:{AuditIntervention.Ouverture} /success:enable /failure:disable", restitutions.Skip(3));
        Assert.Contains($"/set /subcategory:{AuditIntervention.Fermeture} /success:disable /failure:disable", restitutions.Skip(3));
        Assert.DoesNotContain(b.Comptes.MotDePasseRecu!, b.Sortie.Tout, StringComparison.Ordinal);   // mot de passe jamais affiché si l'ouverture échoue
    }

    // ---- fermer-intervention ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task La_fermeture_supprime_le_compte_remet_l_audit_ecrit_le_rapport_et_le_met_en_file_pour_le_titulaire()
    {
        var b = Creer();
        Assert.Equal(0, await Lancer(b, ArgsOuverture(b)));
        b.Comptes.Appels.Clear();
        b.Audit.Appels.Clear();
        b.Lanceur.Appels.Clear();
        b.Systeme.Maintenant_ = new DateTime(2026, 12, 13, 11, 0, 0);

        Assert.Equal(0, await Lancer(b, "fermer-intervention", "--DossierEtat", b.DossierEtat));

        Assert.Equal(["desactiver TracodexIntervention", "supprimer TracodexIntervention"], b.Comptes.Appels);
        Assert.Equal([$"retirer {b.DonneesPg} TracodexIntervention"], b.Audit.Appels);
        Assert.Empty(b.Planificateur.Taches);
        // Audit remis aux valeurs d'avant
        var remises = b.Lanceur.De("auditpol.exe").Select(a => string.Join(' ', a.Arguments)).ToList();
        Assert.Contains($"/set /subcategory:{AuditIntervention.Ouverture} /success:enable /failure:disable", remises);
        Assert.Contains($"/set /subcategory:{AuditIntervention.FichiersSysteme} /success:disable /failure:disable", remises);
        Assert.Contains($"/set /subcategory:{AuditIntervention.Fermeture} /success:disable /failure:disable", remises);
        // Journaux interrogés : Sécurité (sessions, accès, effacement) et Système (service)
        var requetes = b.Lanceur.De("wevtutil.exe").Select(a => a.Arguments[2]).ToList();
        Assert.Equal(3, requetes.Count);
        Assert.Contains(requetes, r => r.Contains("TargetUserName", StringComparison.Ordinal) && r.Contains("TracodexIntervention", StringComparison.Ordinal));
        Assert.Contains(requetes, r => r.Contains("EventID=1102", StringComparison.Ordinal));
        Assert.Contains(requetes, r => r.Contains("Service Control Manager", StringComparison.Ordinal));

        // Rapport écrit (fermee_le + rapport en base64 relu) et mis en file, puis marqué envoyé
        var maj = b.Lanceur.De("psql.exe").Single(a => (a.Entree ?? "").Contains("UPDATE intervention_technique SET fermee_le", StringComparison.Ordinal));
        var base64 = System.Text.RegularExpressions.Regex.Match(maj.Entree!, @"\\set rapport '(?<v>[^']+)'").Groups["v"].Value;
        var rapport = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
        Assert.Contains("n° 42", rapport);
        Assert.Contains("Karim Test (Dépannage SARL)", rapport);
        Assert.Contains("Bureau à distance, depuis 192.168.1.77", rapport);
        Assert.Contains("postgresql-x64-16", rapport);
        Assert.Contains("pgAdmin 4", rapport);
        Assert.Contains("manuelle", rapport);
        Assert.Contains("\\set fermee '2026-12-13T11:00:00", maj.Entree);
        var file = Assert.Single(b.Lanceur.De("psql.exe"), a => (a.Entree ?? "").Contains("INSERT INTO message_sortant", StringComparison.Ordinal));
        Assert.Contains("'surveillance'", file.Entree);
        Assert.Contains("d.actif AND d.valide AND d.canal_email", file.Entree);
        Assert.Contains(b.Lanceur.De("psql.exe"), a => (a.Entree ?? "").Contains("SET rapport_envoye_le = now()", StringComparison.Ordinal));
        Assert.All(b.Lanceur.De("psql.exe"), a => Assert.Equal("Tracodex.Outil.fermer-intervention", a.Environnement!["PGAPPNAME"]));
        Assert.False(File.Exists(Path.Combine(b.DossierEtat, Intervention_NomFichier)));
        Assert.Contains("RAPPORT D'INTERVENTION", b.Sortie.Tout);
    }

    [Fact]
    public async Task Sans_destinataire_le_rapport_reste_dans_la_base_et_n_est_pas_marque_envoye()
    {
        var b = Creer();
        Assert.Equal(0, await Lancer(b, ArgsOuverture(b)));
        DestinatairesMail = 0;
        Assert.Equal(0, await Lancer(b, "fermer-intervention", "--DossierEtat", b.DossierEtat));
        Assert.DoesNotContain(b.Lanceur.De("psql.exe"), a => (a.Entree ?? "").Contains("SET rapport_envoye_le = now()", StringComparison.Ordinal));
        Assert.Contains("rapport non envoyé", b.Sortie.Tout);
    }

    [Fact]
    public async Task Si_la_base_est_inaccessible_le_compte_est_quand_meme_ferme_et_l_etat_est_garde_pour_relancer()
    {
        var b = Creer();
        Assert.Equal(0, await Lancer(b, ArgsOuverture(b)));
        BaseHs = true;
        Assert.Equal(2, await Lancer(b, "fermer-intervention", "--Automatique", "--DossierEtat", b.DossierEtat));
        Assert.DoesNotContain("TracodexIntervention", b.Comptes.Presents);
        Assert.Empty(b.Planificateur.Taches);
        var etat = EtatIntervention.Lire(File.ReadAllText(Path.Combine(b.DossierEtat, Intervention_NomFichier)));
        Assert.NotNull(etat.WindowsFermeLe);

        // Relance à la main : le compte n'est pas refermé, seul le rapport est écrit
        BaseHs = false;
        b.Comptes.Appels.Clear();
        Assert.Equal(0, await Lancer(b, "fermer-intervention", "--DossierEtat", b.DossierEtat));
        Assert.Empty(b.Comptes.Appels);
        Assert.False(File.Exists(Path.Combine(b.DossierEtat, Intervention_NomFichier)));
    }

    [Fact]
    public async Task La_fermeture_automatique_sans_fichier_de_mot_de_passe_ne_pose_aucune_question()
    {
        var b = Creer();
        Assert.Equal(0, await Lancer(b, ArgsOuverture(b)));
        File.Delete(Path.Combine(b.C.Systeme.DossierProgramData, "Tracodex", "pgpass.conf"));
        var saisie = (SaisieSimulee)b.C.Saisie;
        Assert.Equal(2, await Lancer(b, "fermer-intervention", "--Automatique", "--DossierEtat", b.DossierEtat));
        Assert.Equal(0, saisie.Demandes);
        Assert.DoesNotContain("TracodexIntervention", b.Comptes.Presents);
    }

    [Fact]
    public async Task La_fermeture_refuse_sans_elevation_et_ne_fait_rien_s_il_n_y_a_aucune_intervention()
    {
        var b = Creer();
        b.Systeme.Admin = false;
        Assert.Equal(1, await Lancer(b, "fermer-intervention", "--DossierEtat", b.DossierEtat));
        Assert.Empty(b.Comptes.Appels);

        b = Creer("2");
        Assert.Equal(0, await Lancer(b, "fermer-intervention", "--DossierEtat", b.DossierEtat));
        Assert.Contains("Aucune intervention ouverte", b.Sortie.Tout);
        Assert.Empty(b.Comptes.Appels);
        Assert.Empty(b.Lanceur.De("auditpol.exe"));
    }

    // ---- verifier-administrateurs ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task La_verification_des_administrateurs_avertit_si_le_compte_du_titulaire_en_fait_partie()
    {
        var b = Creer();
        b.Comptes.Membres = [@"PCSERVEUR\Administrateur", @"PCSERVEUR\admin-pc", @"PCSERVEUR\titulaire"];
        Assert.Equal(2, await Lancer(b, "verifier-administrateurs", "--CompteTitulaire", @"PCSERVEUR\titulaire"));
        Assert.Contains("NON CONFORME", b.Sortie.Tout);
        Assert.Contains(@"PCSERVEUR\admin-pc", b.Sortie.Tout);

        b = Creer("2");
        b.Comptes.Membres = [@"PCSERVEUR\Administrateur", @"PCSERVEUR\admin-pc"];
        Assert.Equal(0, await Lancer(b, "verifier-administrateurs", "--CompteTitulaire", "titulaire"));
        Assert.Contains("Conforme", b.Sortie.Tout);

        b = Creer("3");
        Assert.Equal(1, await Lancer(b, "verifier-administrateurs"));   // compte du titulaire obligatoire

        b = Creer("4");
        b.Comptes.Membres = [@"PCSERVEUR\TracodexIntervention"];
        Assert.Equal(0, await Lancer(b, "verifier-administrateurs", "--CompteTitulaire", "titulaire"));
        Assert.Contains("une intervention est ouverte", b.Sortie.Tout);
    }
}
