using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.SecondServeur;
using Pharma.Application.SecuriteBase;
using Pharma.Application.Securite;
using Pharma.Desktop.Services;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Lot « export » (2026-12-13) : sonde des connexions à la base hors API, contrôle de la séparation des rôles, jeton d'export à usage unique,
/// bornes des exports, pastilles de la barre d'état du titulaire.
/// </summary>
public class SecuriteBaseTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = Maintenant;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private sealed class Registre : ISessionsApi
    {
        public HashSet<(int, DateTime)> Connues { get; } = [];
        public bool Connue(int pid, DateTime debutSession) => Connues.Contains((pid, debutSession));
        public void Oublier(IReadOnlySet<int> pidsOuverts, DateTime ouvertesAvantUtc) =>
            Connues.RemoveWhere(c => !pidsOuverts.Contains(c.Item1) && c.Item2 < ouvertesAvantUtc);
    }

    private sealed class Depot : ISecuriteBaseDepot
    {
        public List<SessionBase> Sessions { get; } = [];
        public long? Intervention { get; set; }
        public List<ConnexionExterne> Lignes { get; } = [];
        public bool Visibilite { get; set; } = true;
        public ControleRoles Roles { get; set; } = new([]);
        public HashSet<long> Vues { get; } = [];

        public Task<IReadOnlyList<SessionBase>> SessionsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SessionBase>>(Sessions.ToList());
        public Task<bool> VisibiliteCompleteAsync(CancellationToken ct = default) => Task.FromResult(Visibilite);
        public Task<long?> InterventionOuverteAsync(CancellationToken ct = default) => Task.FromResult(Intervention);

        public Task<bool> EnregistrerAsync(SessionBase s, bool outil, long? interventionId, CancellationToken ct = default)
        {
            if (Lignes.Any(l => l.Pid == s.Pid && l.DebutSession == s.DebutSession)) return Task.FromResult(false);
            Lignes.Add(new ConnexionExterne(Lignes.Count + 1, Maintenant, s.Pid, s.DebutSession, s.Compte, s.Application, s.Adresse, outil, interventionId, false, null, null));
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<ConnexionExterne>> NonAlerteesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ConnexionExterne>>(Lignes.Where(l => !l.AlerteEnvoyee).ToList());

        public Task MarquerAlerteesAsync(IReadOnlyList<long> ids, CancellationToken ct = default)
        {
            for (var i = 0; i < Lignes.Count; i++)
                if (ids.Contains(Lignes[i].Id)) Lignes[i] = Lignes[i] with { AlerteEnvoyee = true };
            return Task.CompletedTask;
        }

        public Task<Page<ConnexionExterne>> ConnexionsAsync(FiltreConnexions filtre, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<ConnexionExterne>(Lignes, Lignes.Count, 1, page.Taille));

        public Task<bool> MarquerVueAsync(long id, long utilisateurId, CancellationToken ct = default)
        {
            if (Lignes.All(l => l.Id != id)) return Task.FromResult(false);
            Vues.Add(id);
            return Task.FromResult(true);
        }

        public Task<int> NonVuesAsync(CancellationToken ct = default) => Task.FromResult(Lignes.Count(l => !l.OutilTracodex && !Vues.Contains(l.Id)));
        public Task<Page<InterventionTechnique>> InterventionsAsync(DemandePage page, CancellationToken ct = default) => Task.FromResult(new Page<InterventionTechnique>([], 0, 1, page.Taille));
        public Task<InterventionTechnique?> InterventionAsync(long id, CancellationToken ct = default) => Task.FromResult<InterventionTechnique?>(null);
        public Task<ControleRoles> ControlerRolesAsync(CancellationToken ct = default) => Task.FromResult(Roles);
    }

    private sealed class JournalSysteme : IJournalSysteme
    {
        public List<(string Action, IReadOnlyDictionary<string, object?> Details)> Entrees { get; } = [];
        public Task EcrireAsync(string action, string? tableCible, IReadOnlyDictionary<string, object?> details, CancellationToken ct = default)
        {
            Entrees.Add((action, details));
            return Task.CompletedTask;
        }
    }

    private sealed class Alertes : IAlertesTitulaire
    {
        public List<(string Detail, string Sms)> Envoyees { get; } = [];
        public bool Echec { get; set; }
        public Task EcartCaisseAsync(string employe, string poste, decimal ecart, decimal seuilCaisse, CancellationToken ct = default, bool releve = false) => Task.CompletedTask;
        public Task LotBloqueAsync(string produit, string numeroLot, int boitesEnStock, int boitesVendues, CancellationToken ct = default) => Task.CompletedTask;
        public Task EcartsInventaireAsync(string rayon, int lignes, int boites, decimal valeur, CancellationToken ct = default) => Task.CompletedTask;
        public Task AnnulationsAsync(string poste, int annulations, int seuil, CancellationToken ct = default) => Task.CompletedTask;
        public Task RefusQaribAsync(string employe, int refus, int seuil, string periode, CancellationToken ct = default) => Task.CompletedTask;
        public Task RefusQaribInterrompuAsync(int nombre, CancellationToken ct = default) => Task.CompletedTask;
        public Task SauvegardeEnEchecAsync(bool disqueAbsent, string detail, CancellationToken ct = default) => Task.CompletedTask;
        public Task SansSauvegardeDisqueAsync(int jours, string detail, CancellationToken ct = default) => Task.CompletedTask;
        public Task LotDelaisseAsync(string message, bool urgent, CancellationToken ct = default) => Task.CompletedTask;
        public List<(string Message, bool Urgent)> Surveillances { get; } = [];
        public Task SurveillanceAsync(string message, bool urgent, CancellationToken ct = default)
        {
            Surveillances.Add((message, urgent));
            return Task.CompletedTask;
        }
        public Task<int> ConnexionBaseExterneAsync(string detail, string sms, CancellationToken ct = default)
        {
            if (Echec) throw new InvalidOperationException("panne");
            Envoyees.Add((detail, sms));
            return Task.FromResult(1);
        }
    }

    private sealed class Fixture
    {
        public Depot Depot { get; } = new();
        public Registre Registre { get; } = new();
        public JournalSysteme Journal { get; } = new();
        public Alertes Alertes { get; } = new();
        public EtatSondeBase Etat { get; } = new();
        public Horloge Horloge { get; } = new();
        public JetonsConnexion Jetons { get; } = new(new TempsFixe());
        public ControleAppelantInterServeurs Autre { get; } = new("192.168.1.21");
        public SurveillerConnexionsBase Sonde => new(Depot, Registre, Journal, Alertes, Etat, Horloge, Jetons, Autre);
        /// <summary>Session de l'API qui lit : donne le compte de l'API.</summary>
        public void AvecLecteur()
        {
            var lecteur = Session(100, NomsApplicationBase.Api, "pharma_app");
            Registre.Connues.Add((lecteur.Pid, lecteur.DebutSession));
            Depot.Sessions.Add(lecteur);
        }
    }
    private sealed class TempsFixe : TimeProvider
    {
        public DateTimeOffset Instant { get; set; } = new(SecuriteBaseTests.Maintenant.AddMinutes(-2));
        public override DateTimeOffset GetUtcNow() => Instant;
    }

    private static SessionBase Session(int pid, string? application = "psql", string? compte = "postgres", int ageSecondes = 60) =>
        new(pid, compte, application, Maintenant.AddSeconds(-ageSecondes), null);

    // ---- Sonde ----

    [Fact]
    public async Task Session_de_l_API_connue_du_registre_n_est_pas_signalee()
    {
        var f = new Fixture();
        var s = Session(100, NomsApplicationBase.Api, "pharma_app");
        f.Depot.Sessions.Add(s);
        f.Registre.Connues.Add((s.Pid, s.DebutSession));
        Assert.Equal(0, await f.Sonde.ExecuterAsync());
        Assert.Empty(f.Depot.Lignes);
        Assert.Empty(f.Alertes.Envoyees);
        Assert.Equal(1, f.Etat.SessionsApi);
    }

    [Fact]
    public async Task Session_au_nom_de_l_API_mais_hors_du_pool_est_suspecte()
    {
        var f = new Fixture();
        f.Depot.Sessions.Add(Session(200, NomsApplicationBase.Api, "pharma_app"));   // le nom ne prouve rien
        Assert.Equal(1, await f.Sonde.ExecuterAsync());
        Assert.Single(f.Depot.Lignes);
        Assert.False(f.Depot.Lignes[0].OutilTracodex);
        Assert.Single(f.Alertes.Envoyees);
    }

    [Fact]
    public async Task Session_de_l_API_en_cours_d_ouverture_attend_le_passage_suivant()
    {
        var f = new Fixture();
        f.Depot.Sessions.Add(Session(201, NomsApplicationBase.Api, "pharma_app", ageSecondes: 1));
        Assert.Equal(0, await f.Sonde.ExecuterAsync());
        Assert.Empty(f.Depot.Lignes);
        // Une session récente sous un autre nom est jugée tout de suite
        f.Depot.Sessions.Add(Session(202, "psql", ageSecondes: 1));
        Assert.Equal(1, await f.Sonde.ExecuterAsync());
    }

    [Fact]
    public async Task Session_inconnue_une_ligne_une_ecriture_au_journal_et_une_seule_alerte_par_passage()
    {
        var f = new Fixture();
        f.Depot.Sessions.AddRange([Session(300, "psql"), Session(301, "DBeaver 24", "pharma_app")]);
        Assert.Equal(2, await f.Sonde.ExecuterAsync());
        Assert.Equal(2, f.Depot.Lignes.Count);
        Assert.Equal(2, f.Journal.Entrees.Count(e => e.Action == "connexion_base_externe"));
        Assert.Single(f.Alertes.Envoyees);   // UNE alerte pour le passage
        Assert.All(f.Depot.Lignes, l => Assert.True(l.AlerteEnvoyee));
        Assert.StartsWith("URGENT", f.Alertes.Envoyees[0].Sms);
        // Passage suivant, mêmes sessions : rien de plus (une ligne par session)
        Assert.Equal(0, await f.Sonde.ExecuterAsync());
        Assert.Equal(2, f.Depot.Lignes.Count);
        Assert.Single(f.Alertes.Envoyees);
    }

    [Fact]
    public async Task Outil_en_ligne_de_commande_inscrit_avec_une_alerte_normale()
    {
        // Revue du 2026-12-16 (point 5, choix b) : nom déclaré, jamais prouvé (l'API est souvent arrêtée) : alerte normale, plus d'exemption
        var f = new Fixture();
        f.AvecLecteur();
        f.Depot.Sessions.Add(Session(400, "Tracodex.Outil.Restaurer", "pharma_app"));
        Assert.Equal(1, await f.Sonde.ExecuterAsync());
        Assert.True(f.Depot.Lignes.Single().OutilTracodex);
        Assert.Empty(f.Alertes.Envoyees);
        var (message, urgent) = Assert.Single(f.Alertes.Surveillances);
        Assert.False(urgent);
        Assert.Contains("Tracodex.Outil.Restaurer", message);
        Assert.True(f.Depot.Lignes.Single().AlerteEnvoyee);
    }

    [Theory]
    [InlineData("Tracodex.Sauvegarde")]
    [InlineData("Tracodex.Api")]
    [InlineData("Tracodex.Api.0123456789abcdef")]
    public async Task Nom_de_l_API_sans_preuve_alerte_urgente(string application)
    {
        // Le nom se falsifie : sans jeton émis par l'API ni adresse du 2e serveur, connexion hors logiciel
        var f = new Fixture();
        f.AvecLecteur();
        f.Depot.Sessions.Add(Session(400, application, "pharma_app"));
        Assert.Equal(1, await f.Sonde.ExecuterAsync());
        Assert.False(f.Depot.Lignes.Single().OutilTracodex);
        Assert.Single(f.Alertes.Envoyees);
    }

    [Fact]
    public async Task Sauvegarde_lancee_par_l_API_avec_son_jeton_ni_inscrite_ni_signalee()
    {
        var f = new Fixture();
        f.AvecLecteur();
        f.Depot.Sessions.Add(Session(400, f.Jetons.Nom(NomsApplicationBase.Sauvegarde), "pharma_app"));
        Assert.Equal(0, await f.Sonde.ExecuterAsync());
        Assert.Equal(0, await f.Sonde.ExecuterAsync());   // la même session reste reconnue
        Assert.Empty(f.Depot.Lignes);
        Assert.Empty(f.Alertes.Envoyees);
    }

    [Fact]
    public async Task Jeton_reutilise_par_une_autre_session_alerte_urgente()
    {
        var f = new Fixture();
        f.AvecLecteur();
        var nom = f.Jetons.Nom(NomsApplicationBase.Sauvegarde);
        f.Depot.Sessions.Add(Session(400, nom, "pharma_app"));
        await f.Sonde.ExecuterAsync();
        f.Depot.Sessions.Add(Session(401, nom, "pharma_app", ageSecondes: 30));   // copie du nom vu dans pg_stat_activity
        Assert.Equal(1, await f.Sonde.ExecuterAsync());
        Assert.Equal(401, f.Depot.Lignes.Single().Pid);
        Assert.Single(f.Alertes.Envoyees);
    }

    [Fact]
    public async Task Jeton_valable_seulement_sous_le_compte_de_l_API()
    {
        var f = new Fixture();
        f.AvecLecteur();
        f.Depot.Sessions.Add(Session(400, f.Jetons.Nom(NomsApplicationBase.Sauvegarde), "postgres"));
        Assert.Equal(1, await f.Sonde.ExecuterAsync());
        Assert.Single(f.Alertes.Envoyees);
    }

    [Theory]
    [InlineData("192.168.1.21/32", 0)]   // API du 2e serveur déclaré : contrôle « deux principaux », relevé
    [InlineData("192.168.1.50/32", 1)]   // autre machine du réseau : nom imité
    [InlineData(null, 1)]
    public async Task Connexion_de_l_API_de_l_autre_serveur_reconnue_a_son_adresse(string? adresse, int signalees)
    {
        var f = new Fixture();
        f.AvecLecteur();
        f.Depot.Sessions.Add(new SessionBase(400, "pharma_app", "Tracodex.Api.fedcba9876543210", Maintenant.AddSeconds(-60), adresse));
        Assert.Equal(signalees, await f.Sonde.ExecuterAsync());
        Assert.Equal(signalees, f.Depot.Lignes.Count);
    }

    [Fact]
    public void Jeton_jamais_presente_expire_apres_dix_minutes()
    {
        var temps = new TempsFixe();
        var jetons = new JetonsConnexion(temps);
        var nom = jetons.Nom(NomsApplicationBase.ApiPonctuelle);
        temps.Instant = temps.Instant.Add(JetonsConnexion.DelaiPremiereVue).AddSeconds(1);
        Assert.False(jetons.Reconnaitre(nom, 400, temps.Instant.UtcDateTime));
        Assert.True(nom.Length <= 63);
    }

    [Fact]
    public async Task Compte_de_l_API_inconnu_aucune_exemption()
    {
        var f = new Fixture();
        f.Depot.Sessions.Add(Session(400, "Tracodex.Outil.Restaurer", "pharma_app"));
        Assert.Equal(1, await f.Sonde.ExecuterAsync());
        Assert.False(f.Depot.Lignes.Single().OutilTracodex);
    }

    [Theory]
    [InlineData("tracodex.outil")]
    [InlineData("Tracodex")]
    [InlineData("xTracodex.Outil")]
    [InlineData("")]
    [InlineData(null)]
    public void Noms_qui_ne_sont_pas_des_outils_Tracodex(string? application) => Assert.False(NomsApplicationBase.EstOutilTracodex(application));

    [Fact]
    public async Task Session_liee_a_l_intervention_ouverte()
    {
        var f = new Fixture();
        f.Depot.Intervention = 7;
        f.Depot.Sessions.Add(Session(500));
        await f.Sonde.ExecuterAsync();
        Assert.Equal(7, f.Depot.Lignes[0].InterventionId);
        Assert.Contains("intervention n° 7", f.Alertes.Envoyees[0].Detail);
        var g = new Fixture();
        g.Depot.Sessions.Add(Session(501));
        await g.Sonde.ExecuterAsync();
        Assert.Null(g.Depot.Lignes[0].InterventionId);
        Assert.Contains("aucune intervention en cours", g.Alertes.Envoyees[0].Detail);
    }

    [Fact]
    public async Task Alerte_qui_n_a_pas_pu_partir_est_retentee_au_passage_suivant()
    {
        var f = new Fixture();
        f.Depot.Sessions.Add(Session(600));
        f.Alertes.Echec = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Sonde.ExecuterAsync());
        Assert.False(f.Depot.Lignes[0].AlerteEnvoyee);
        f.Alertes.Echec = false;
        Assert.Equal(1, await f.Sonde.ExecuterAsync());
        Assert.True(f.Depot.Lignes[0].AlerteEnvoyee);
        Assert.Single(f.Alertes.Envoyees);
    }

    [Fact]
    public async Task Registre_oublie_les_sessions_fermees_et_le_pid_reutilise_n_est_pas_reconnu()
    {
        var f = new Fixture();
        var ancienne = Session(700, NomsApplicationBase.Api, "pharma_app", 600);
        f.Registre.Connues.Add((ancienne.Pid, ancienne.DebutSession));
        // Le pid 700 est repris par une autre session (début différent) : suspecte
        f.Depot.Sessions.Add(Session(700, "psql", "postgres", 30));
        Assert.Equal(1, await f.Sonde.ExecuterAsync());
    }

    [Fact]
    public async Task Session_du_pool_ouverte_pendant_le_releve_n_est_pas_oubliee_ni_signalee_au_passage_suivant()
    {
        // Le pool ouvre une connexion juste après le relevé de pg_stat_activity : absente du relevé, elle ne doit pas être oubliée
        var f = new Fixture();
        var nouvelle = Session(710, NomsApplicationBase.Api, "pharma_app", ageSecondes: 0);
        f.Registre.Connues.Add((nouvelle.Pid, nouvelle.DebutSession));
        Assert.Equal(0, await f.Sonde.ExecuterAsync());
        Assert.Contains((nouvelle.Pid, nouvelle.DebutSession), f.Registre.Connues);
        // Passage suivant : la session est relevée, vieille de plus de 3 s, et reste reconnue
        f.Horloge.MaintenantUtc = Maintenant.AddSeconds(5);
        f.Depot.Sessions.Add(nouvelle);
        Assert.Equal(0, await f.Sonde.ExecuterAsync());
        Assert.Empty(f.Depot.Lignes);
    }

    [Fact]
    public async Task Sonde_active_apres_une_lecture_et_inactive_sans_lecture_recente()
    {
        var f = new Fixture();
        Assert.False(f.Etat.Active(Maintenant));
        await f.Sonde.ExecuterAsync();
        Assert.True(f.Etat.Active(Maintenant));
        Assert.False(f.Etat.Active(Maintenant.AddSeconds(30)));
    }

    // ---- Consultation du titulaire ----

    private sealed class Droits(bool titulaire) : IPermissionService
    {
        public Task<bool> APermissionAsync(long utilisateurId, string permission, CancellationToken ct = default) => Task.FromResult(titulaire);
        public Task<IReadOnlyList<string>> ListerAsync(long utilisateurId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<decimal> RemiseMaxAsync(long utilisateurId, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<bool> EstTitulaireAsync(long utilisateurId, CancellationToken ct = default) => Task.FromResult(titulaire);
    }

    private sealed class Journal : IJournal
    {
        public List<string> Actions { get; } = [];
        public Task EcrireAsync(long utilisateurId, string action, string? tableCible, long? enregistrementId, IReadOnlyDictionary<string, object?> details,
            string? permissionCode, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Consultation_refusee_sans_le_role_titulaire()
    {
        var consulter = new ConsulterSecuriteBase(new Depot(), new Droits(false), new Journal(), new EtatSondeBase(), new Horloge());
        await Assert.ThrowsAsync<DroitRefuseException>(() => consulter.EtatAsync(1));
        await Assert.ThrowsAsync<DroitRefuseException>(() => consulter.ConnexionsAsync(1, new FiltreConnexions(null, null, null, null), new DemandePage()));
        await Assert.ThrowsAsync<DroitRefuseException>(() => consulter.MarquerVueAsync(1, 1));
        await Assert.ThrowsAsync<DroitRefuseException>(() => consulter.InterventionsAsync(1, new DemandePage()));
    }

    [Fact]
    public async Task Marquer_vue_journalise_et_l_etat_compte_les_connexions_non_vues()
    {
        var depot = new Depot();
        await depot.EnregistrerAsync(Session(800), false, null);
        var journal = new Journal();
        var consulter = new ConsulterSecuriteBase(depot, new Droits(true), journal, new EtatSondeBase(), new Horloge());
        Assert.Equal(1, (await consulter.EtatAsync(1)).ConnexionsNonVues);
        await consulter.MarquerVueAsync(1, 1);
        Assert.Equal(0, (await consulter.EtatAsync(1)).ConnexionsNonVues);
        Assert.Contains("connexion_base_externe_vue", journal.Actions);
        await Assert.ThrowsAsync<RegleMetierException>(() => consulter.MarquerVueAsync(1, 999));
    }

    [Fact]
    public async Task Etat_alerte_si_roles_non_separes_ou_visibilite_incomplete()
    {
        var depot = new Depot { Roles = new([new JournalNonProtege("journal_audit", "pharma_app", true, false)]) };
        var consulter = new ConsulterSecuriteBase(depot, new Droits(true), new Journal(), new EtatSondeBase(), new Horloge());
        var e = await consulter.EtatAsync(1);
        Assert.False(e.SeparationRolesFaite);
        Assert.True(e.Alerte);
        Assert.Equal(["journal_audit"], depot.Roles.TablesProprietaireApi);
        depot.Roles = new([]);
        Assert.False((await consulter.EtatAsync(1)).Alerte);
        depot.Visibilite = false;
        Assert.True((await consulter.EtatAsync(1)).Alerte);
    }

    [Fact]
    public void Declencheur_desactive_rend_le_controle_non_conforme()
    {
        var c = new ControleRoles([new JournalNonProtege("registre_psychotrope", "pharma_proprietaire", false, true)]);
        Assert.False(c.Conforme);
        Assert.Equal(["registre_psychotrope"], c.TablesDeclencheurDesactive);
        Assert.Empty(c.TablesProprietaireApi);
    }

    // ---- Jeton d'export ----

    [Fact]
    public void Jeton_a_usage_unique_lie_a_l_employe_a_la_session_et_a_l_export()
    {
        var h = new Horloge();
        var jetons = new JetonsExport(h);
        var (j, expire) = jetons.Emettre(1, "session-a", ObjetsExport.Registre);
        Assert.Equal(Maintenant + JetonsExport.Validite, expire);
        Assert.Equal(TimeSpan.FromMinutes(2), JetonsExport.Validite);
        Assert.Equal(IssueJetonExport.Valable, jetons.Consommer(j, 1, "session-a", ObjetsExport.Registre));
        Assert.Equal(IssueJetonExport.Invalide, jetons.Consommer(j, 1, "session-a", ObjetsExport.Registre));   // déjà utilisé

        foreach (var (utilisateur, session, objet) in new[] { (2L, "session-a", ObjetsExport.Registre), (1L, "session-b", ObjetsExport.Registre), (1L, "session-a", ObjetsExport.Rapport) })
        {
            var (autre, _) = jetons.Emettre(1, "session-a", ObjetsExport.Registre);
            Assert.Equal(IssueJetonExport.Invalide, jetons.Consommer(autre, utilisateur, session, objet));
            Assert.Equal(IssueJetonExport.Invalide, jetons.Consommer(autre, 1, "session-a", ObjetsExport.Registre));   // un jeton refusé est perdu
        }
    }

    [Fact]
    public void Jeton_expire_apres_deux_minutes_absent_ou_inconnu_refuse()
    {
        var h = new Horloge();
        var jetons = new JetonsExport(h);
        var (j, _) = jetons.Emettre(1, "s", ObjetsExport.Rapport);
        h.MaintenantUtc = Maintenant.AddMinutes(2).AddSeconds(1);
        Assert.Equal(IssueJetonExport.Invalide, jetons.Consommer(j, 1, "s", ObjetsExport.Rapport));
        Assert.Equal(IssueJetonExport.Absent, jetons.Consommer(null, 1, "s", ObjetsExport.Rapport));
        Assert.Equal(IssueJetonExport.Absent, jetons.Consommer("  ", 1, "s", ObjetsExport.Rapport));
        Assert.Equal(IssueJetonExport.Invalide, jetons.Consommer("inconnu", 1, "s", ObjetsExport.Rapport));
    }

    [Fact]
    public void Plafond_de_jetons_par_employe_et_par_heure()
    {
        var h = new Horloge();
        var jetons = new JetonsExport(h);
        for (var i = 0; i < JetonsExport.ParHeureMax; i++) jetons.Emettre(1, "s", ObjetsExport.Rapport);
        Assert.Throws<RegleMetierException>(() => jetons.Emettre(1, "s", ObjetsExport.Rapport));
        jetons.Emettre(2, "s", ObjetsExport.Rapport);   // un autre employé n'est pas touché
        h.MaintenantUtc = Maintenant.AddMinutes(61);
        jetons.Emettre(1, "s", ObjetsExport.Rapport);
    }

    [Fact]
    public void Les_familles_d_export_du_poste_sont_celles_du_serveur()
    {
        var shared = typeof(FamillesExport).GetFields().Select(f => (string)f.GetRawConstantValue()!).Order().ToList();
        Assert.Equal(ObjetsExport.Tous.Order().ToList(), shared);
    }

    private sealed class Comptes : IComptesLecture
    {
        public Task<Utilisateur?> TrouverActifAsync(string identifiant, CancellationToken ct = default) => Task.FromResult<Utilisateur?>(null);
        public Task NoterConnexionAsync(long utilisateurId, string? poste, string methode, CancellationToken ct = default) => Task.CompletedTask;
        public Task<Utilisateur?> ParIdAsync(long utilisateurId, CancellationToken ct = default) =>
            Task.FromResult<Utilisateur?>(new Utilisateur { Id = utilisateurId, Identifiant = "titulaire", MotDePasseHash = "bon" });
        public Task ChangerMotDePasseAsync(long utilisateurId, string hash, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Verificateur : IVerificateurMotDePasse
    {
        public bool Verifier(string motDePasse, string hash) => motDePasse == hash;
    }

    [Fact]
    public async Task Mot_de_passe_faux_refuse_journalise_et_compte_comme_a_la_connexion_bon_mot_de_passe_jeton()
    {
        var journal = new Journal();
        var essais = new EssaisConnexion();
        var jetons = new JetonsExport(new Horloge());
        var demander = new DemanderJetonExport(new VerificationMotDePasseActuel(new Comptes(), new Verificateur(), journal, essais, new Horloge()), jetons, journal);
        for (var i = 0; i < EssaisConnexion.EssaisMax - 1; i++)
            await Assert.ThrowsAsync<RegleMetierException>(() => demander.ExecuterAsync(1, "s", "faux", ObjetsExport.Registre));
        Assert.Equal(0, jetons.Nombre);
        Assert.All(journal.Actions, a => Assert.Equal("mot_de_passe_actuel_refuse", a));
        // Le cinquième essai faux bloque ; même le bon mot de passe est ensuite refusé
        await Assert.ThrowsAsync<RegleMetierException>(() => demander.ExecuterAsync(1, "s", "faux", ObjetsExport.Registre));
        await Assert.ThrowsAsync<RegleMetierException>(() => demander.ExecuterAsync(1, "s", "bon", ObjetsExport.Registre));
        Assert.Equal(0, jetons.Nombre);
    }

    [Fact]
    public async Task Bon_mot_de_passe_rend_un_jeton_et_journalise_inconnu_refuse()
    {
        var journal = new Journal();
        var jetons = new JetonsExport(new Horloge());
        var demander = new DemanderJetonExport(new VerificationMotDePasseActuel(new Comptes(), new Verificateur(), journal, new EssaisConnexion(), new Horloge()), jetons, journal);
        var (jeton, _) = await demander.ExecuterAsync(1, "s", "bon", ObjetsExport.Contenances);
        Assert.Contains("export_jeton_delivre", journal.Actions);
        Assert.Equal(IssueJetonExport.Valable, jetons.Consommer(jeton, 1, "s", ObjetsExport.Contenances));
        await Assert.ThrowsAsync<RegleMetierException>(() => demander.ExecuterAsync(1, "s", "bon", "n_importe_quoi"));
    }

    // ---- Bornes ----

    [Fact]
    public void Bornes_de_periode_des_exports()
    {
        var du = new DateOnly(2026, 1, 1);
        LimitesExport.ExigerPeriode(du, du.AddDays(LimitesExport.JoursMaxRapport - 1), LimitesExport.JoursMaxRapport, "du rapport");
        Assert.Throws<RegleMetierException>(() => LimitesExport.ExigerPeriode(du, du.AddDays(LimitesExport.JoursMaxRapport), LimitesExport.JoursMaxRapport, "du rapport"));
        Assert.Throws<RegleMetierException>(() => LimitesExport.ExigerPeriode(du, du.AddDays(-1), LimitesExport.JoursMaxRapport, "du rapport"));
    }

    // ---- Barre d'état ----

    private static AffichageBarre Barre(EtatSecuriteBaseDto? sb, params string[] droits) =>
        PastillesBarre.Calculer(new EtatBarre(true, DateTime.Now, droits.Contains, new EtatPosteDto(true, DateTime.Now.AddHours(-2), "reussie", null, null),
            SecuriteBase: sb));

    private static EtatSecuriteBaseDto Etat(int nonVues = 0, bool roles = true, bool visibilite = true) =>
        new(nonVues, roles, [], true, null, null, 0, 1, 0, 5, visibilite, nonVues > 0 || !roles || !visibilite);

    [Fact]
    public void Pastilles_de_securite_de_la_base_pour_le_titulaire_seulement()
    {
        Assert.Empty(Barre(Etat()).Visibles);
        var p = Barre(Etat(nonVues: 2), "role.titulaire").Visibles.Single(x => x.Cle == "securite-connexion");
        Assert.Equal("Base : 2 connexions hors logiciel", p.Libelle);
        Assert.Equal(PastillesBarre.Anormal, p.Niveau);
        Assert.Equal("admin/securite-base", p.Lien);
        Assert.DoesNotContain(Barre(Etat(nonVues: 2), "caisse.vendre", "admin.parametres").Visibles, x => x.Cle.StartsWith("securite"));

        var roles = Barre(Etat(roles: false), "role.titulaire").Visibles.Single(x => x.Cle == "securite-roles");
        Assert.Equal(PastillesBarre.Anormal, roles.Niveau);
        Assert.Equal("admin/securite-base?rubrique=controles", roles.Lien);

        var sonde = Barre(Etat(visibilite: false), "role.titulaire").Visibles.Single(x => x.Cle == "securite-sonde");
        Assert.Equal(PastillesBarre.Attention, sonde.Niveau);
    }
}
