using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Vitrine;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Tracodex Qarib (vitrine publique), lot V1 : API locale. Droit « vitrine.regler » partout ; accord et retrait au titulaire SEUL, mot de passe
/// ressaisi ; fiche complète et semaine type non vide avant l'accord ; synchronisation activée exigée AVANT de compter un essai de mot de passe ;
/// charte relue au central (version dépassée : rien n'est enregistré ; empreinte qui ne correspond pas au texte : refusée) ; journal des
/// actions sans téléphone en clair ; état de publication mémorisé 5 minutes, dernière réponse gardée quand le central est injoignable.
/// </summary>
public class VitrineLocaleTests
{
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000207");
    private const string Texte = "Charte de publication Tracodex Qarib, version 1 (texte d'essai).";
    private static readonly string Empreinte = CentralVitrine.Empreinte(Texte);

    // ---------------------------------------------------------------- Faux

    private sealed class Depot : IVitrineDepot
    {
        public PublicationVitrine Publication { get; set; } = PublicationVitrine.Vide;
        public List<JourHoraire> Horaires { get; set; } = [];
        public List<ExceptionVitrine> Exceptions { get; } = [];
        public List<JournalDansTransaction> Journal { get; } = [];
        public bool RefuserChevauchement { get; set; }

        public Task<PublicationVitrine> LirePublicationAsync(CancellationToken ct = default) => Task.FromResult(Publication);
        public Task<IReadOnlyList<JourHoraire>> LireHorairesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<JourHoraire>>(Horaires);
        public Task<SuggestionsVitrine> SuggestionsAsync(CancellationToken ct = default) =>
            Task.FromResult(new SuggestionsVitrine(new FichePublique("Pharmacie Essai", "1 rue de l'Essai", "021000000", null), new PlageHoraire(480, 1200), false));

        public Task EnregistrerHorairesAsync(IReadOnlyList<JourHoraire> horaires, string feries, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            Horaires = horaires.ToList();
            Publication = Publication with { Feries = feries };
            Journal.Add(j);
            return Task.CompletedTask;
        }

        public Task EnregistrerFicheAsync(RegleFichePublique.FicheVerifiee f, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            Publication = Publication with { Fiche = new FichePublique(f.Nom, f.Adresse, f.Telephone1, f.Telephone2) };
            Journal.Add(j);
            return Task.CompletedTask;
        }

        public Task<Page<ExceptionVitrine>> ExceptionsAsync(bool? aVenir, DateOnly aujourdhui, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<ExceptionVitrine>(Exceptions.Where(e => aVenir is null || (e.Au >= aujourdhui) == aVenir).ToList(), Exceptions.Count, 1, page.Taille));

        public Task<ExceptionVitrine?> ExceptionAsync(long id, CancellationToken ct = default) => Task.FromResult(Exceptions.FirstOrDefault(e => e.Id == id));

        public Task<long?> AjouterExceptionAsync(RegleExceptionVitrine.ExceptionVerifiee e, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            if (RefuserChevauchement) return Task.FromResult<long?>(null);
            var id = Exceptions.Count + 1L;
            Exceptions.Add(new ExceptionVitrine(id, e.Du, e.Au, e.Nature, e.Plages, e.Note, DateTime.UtcNow));
            Journal.Add(j);
            return Task.FromResult<long?>(id);
        }

        public Task<bool> RetirerExceptionAsync(long id, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            var ok = Exceptions.RemoveAll(e => e.Id == id) > 0;
            if (ok) Journal.Add(j);
            return Task.FromResult(ok);
        }

        public Task EnregistrerAccordAsync(int version, string empreinte, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            Publication = Publication with { Accord = new AccordVitrine(true, version, empreinte, DateTime.UtcNow, u, "Titulaire", null) };
            Journal.Add(j);
            return Task.CompletedTask;
        }

        public Task<bool> RetirerAccordAsync(long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            if (!Publication.Accord.Accord) return Task.FromResult(false);
            Publication = Publication with { Accord = Publication.Accord with { Accord = false, RetraitLeUtc = DateTime.UtcNow } };
            Journal.Add(j);
            return Task.FromResult(true);
        }

        public void Completer()
        {
            Publication = Publication with { Fiche = new FichePublique("Pharmacie Essai", "1 rue de l'Essai", "021000000", null) };
            Horaires = [new JourHoraire(7, [new PlageHoraire(480, 1200)])];
        }
    }

    private sealed class Central : IClientVitrine
    {
        public CharteVitrine Charte { get; set; } = new(1, "fr", Texte, Empreinte);
        public EtatVitrineCentral Etat { get; set; } = new(false, false, "sans_accord", 1, null, null);
        public Exception? Panne { get; set; }
        public int Appels { get; private set; }

        public Task<CharteVitrine> CharteAsync(string adresse, string langue, CancellationToken ct = default)
        {
            Appels++;
            return Panne is not null ? throw Panne : Task.FromResult(Charte with { Langue = langue });
        }

        public Task<EtatVitrineCentral> EtatAsync(string adresse, CancellationToken ct = default)
        {
            Appels++;
            return Panne is not null ? throw Panne : Task.FromResult(Etat);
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

    private sealed class Comptes : IComptesLecture
    {
        private readonly Utilisateur compte = new() { Id = 7, NomComplet = "Titulaire Essai", Identifiant = "titulaire", MotDePasseHash = "bon-mot-de-passe", Actif = true };
        public Task<Utilisateur?> TrouverActifAsync(string identifiant, CancellationToken ct = default) => Task.FromResult<Utilisateur?>(compte);
        public Task NoterConnexionAsync(long utilisateurId, string? poste, string methode, CancellationToken ct = default) => Task.CompletedTask;
        public Task<Utilisateur?> ParIdAsync(long utilisateurId, CancellationToken ct = default) => Task.FromResult<Utilisateur?>(utilisateurId == 7 ? compte : null);
        public Task ChangerMotDePasseAsync(long utilisateurId, string hash, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Verificateur : IVerificateurMotDePasse
    {
        public int Appels { get; private set; }
        public bool Verifier(string motDePasse, string hash) { Appels++; return motDePasse == hash; }
    }

    private sealed class JournalEspion : IJournal
    {
        public List<string> Actions { get; } = [];
        public Task EcrireAsync(long u, string action, string? table, long? id, IReadOnlyDictionary<string, object?> details, string? droit, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private sealed record Monde(Depot Depot, Central Central, Verificateur Verificateur, JournalEspion JournalSecurite, Horloge Horloge, IEnvoiSyncDepot Sync,
        DroitsFactices Droits, MemoireEtatVitrine Memoire)
    {
        public DonnerAccordVitrine Accord => new(Depot, Sync, new Certificat(), Droits, new VerificationMotDePasseActuel(new Comptes(), Verificateur, JournalSecurite),
            Central, Horloge, Memoire);
        public RetirerAccordVitrine Retrait => new(Depot, Droits, new VerificationMotDePasseActuel(new Comptes(), Verificateur, JournalSecurite), Memoire);
        public ConsulterEtatVitrine Etat => new(Sync, new Certificat(), Droits, Central, Memoire, Horloge);
    }

    private static Monde Creer(bool titulaire = true, bool synchronisation = true, params string[] droits)
    {
        var sync = DispatchProxy.Create<IEnvoiSyncDepot, ReseauxDuPosteTests.DepotParametres>();
        ((ReseauxDuPosteTests.DepotParametres)(object)sync).Parametres = new ParametresEnvoiSync(synchronisation, Officine, 1, ContratSync.VersionV1, 0, 0,
            "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
        return new Monde(new Depot(), new Central(), new Verificateur(), new JournalEspion(), new Horloge(), sync,
            new DroitsFactices(droits.Length == 0 ? [Permissions.VitrineRegler] : droits) { Titulaire = titulaire }, new MemoireEtatVitrine());
    }

    // ---------------------------------------------------------------- Accord

    [Fact]
    public async Task Accord_reserve_au_titulaire_meme_avec_le_droit_sans_mot_de_passe_ni_central()
    {
        var m = Creer(titulaire: false);
        m.Depot.Completer();
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Accord.ExecuterAsync(1, Empreinte, "fr", "bon-mot-de-passe", 7));
        Assert.Equal((0, 0), (m.Verificateur.Appels, m.Central.Appels));
        Assert.Empty(m.Depot.Journal);
        Assert.False(m.Depot.Publication.Accord.Accord);
    }

    [Fact]
    public async Task Accord_sans_le_droit_vitrine_regler_refuse()
    {
        var m = Creer(true, true, Permissions.StockConsulter);
        m.Depot.Completer();
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => m.Accord.ExecuterAsync(1, Empreinte, "fr", "bon-mot-de-passe", 7));
        Assert.Equal(Permissions.VitrineRegler, e.Permission);
    }

    [Fact]
    public async Task Fiche_incomplete_ou_horaires_vides_refuses_avant_le_mot_de_passe()
    {
        var m = Creer();
        Assert.Equal("fiche", (await Assert.ThrowsAsync<RegleMetierException>(() => m.Accord.ExecuterAsync(1, Empreinte, "fr", "bon-mot-de-passe", 7))).Champ);
        m.Depot.Completer();
        m.Depot.Horaires = [new JourHoraire(1, [])];
        Assert.Equal("horaires", (await Assert.ThrowsAsync<RegleMetierException>(() => m.Accord.ExecuterAsync(1, Empreinte, "fr", "bon-mot-de-passe", 7))).Champ);
        Assert.Equal("charte", (await Assert.ThrowsAsync<RegleMetierException>(() => m.Accord.ExecuterAsync(0, Empreinte, "fr", "bon-mot-de-passe", 7))).Champ);
        Assert.Equal("charte", (await Assert.ThrowsAsync<RegleMetierException>(() => m.Accord.ExecuterAsync(1, "abc", "fr", "bon-mot-de-passe", 7))).Champ);
        Assert.Equal((0, 0), (m.Verificateur.Appels, m.Central.Appels));
    }

    [Fact]
    public async Task Synchronisation_non_activee_indisponible_avant_de_compter_un_essai_de_mot_de_passe()
    {
        var m = Creer(synchronisation: false);
        m.Depot.Completer();
        var r = await m.Accord.ExecuterAsync(1, Empreinte, "fr", "bon-mot-de-passe", 7);
        Assert.Equal((ResultatAccordVitrine.Indisponible, CentralVitrine.NonActivee), (r.Statut, r.Motif));
        Assert.Equal((0, 0), (m.Verificateur.Appels, m.Central.Appels));
        Assert.False(m.Depot.Publication.Accord.Accord);
    }

    [Fact]
    public async Task Mot_de_passe_faux_refuse_sans_appel_au_central_et_rien_n_est_enregistre()
    {
        var m = Creer();
        m.Depot.Completer();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Accord.ExecuterAsync(1, Empreinte, "fr", "mauvais", 7));
        Assert.Equal(DonnerAccordVitrine.ChampMotDePasse, e.Champ);
        Assert.Equal(0, m.Central.Appels);
        Assert.Equal(["mot_de_passe_actuel_refuse"], m.JournalSecurite.Actions);
        Assert.Empty(m.Depot.Journal);
    }

    [Fact]
    public async Task Version_depassee_ou_texte_change_rien_n_est_enregistre()
    {
        var m = Creer();
        m.Depot.Completer();
        m.Central.Charte = new CharteVitrine(2, "fr", Texte + " Article ajouté.", CentralVitrine.Empreinte(Texte + " Article ajouté."));
        var r = await m.Accord.ExecuterAsync(1, Empreinte, "fr", "bon-mot-de-passe", 7);
        Assert.Equal((ResultatAccordVitrine.VersionDepassee, 2), (r.Statut, r.VersionCourante));
        // Même version, texte différent de celui lu : refusé de même
        m.Central.Charte = new CharteVitrine(1, "fr", Texte + " ", CentralVitrine.Empreinte(Texte + " "));
        Assert.Equal(ResultatAccordVitrine.VersionDepassee, (await m.Accord.ExecuterAsync(1, Empreinte, "fr", "bon-mot-de-passe", 7)).Statut);
        Assert.False(m.Depot.Publication.Accord.Accord);
        Assert.Empty(m.Depot.Journal);
    }

    [Fact]
    public async Task Reponse_du_central_incoherente_ou_route_absente_indisponible()
    {
        var m = Creer();
        m.Depot.Completer();
        m.Central.Charte = new CharteVitrine(1, "fr", Texte, new string('0', 64));   // empreinte qui n'est pas celle du texte
        Assert.Equal((ResultatAccordVitrine.Indisponible, CentralVitrine.Injoignable),
            ((await m.Accord.ExecuterAsync(1, Empreinte, "fr", "bon-mot-de-passe", 7)) is var r ? (r.Statut, r.Motif) : default));
        m.Central.Panne = new ServeurCentralException("serveur central : 404", 404);   // central antérieur au lot C2
        Assert.Equal(CentralVitrine.ServiceAbsent, (await m.Accord.ExecuterAsync(1, Empreinte, "fr", "bon-mot-de-passe", 7)).Motif);
        m.Central.Panne = new HttpRequestException("injoignable");
        Assert.Equal(CentralVitrine.Injoignable, (await m.Accord.ExecuterAsync(1, Empreinte, "fr", "bon-mot-de-passe", 7)).Motif);
        Assert.False(m.Depot.Publication.Accord.Accord);
    }

    [Fact]
    public async Task Accord_du_titulaire_enregistre_avec_version_empreinte_et_journal()
    {
        var m = Creer();
        m.Depot.Completer();
        m.Memoire.Garder(new EtatVitrineCentral(false, false, "sans_accord", 1, null, null), m.Horloge.MaintenantUtc);
        var r = await m.Accord.ExecuterAsync(1, Empreinte.ToUpperInvariant(), "ar", "bon-mot-de-passe", 7);
        Assert.Equal(ResultatAccordVitrine.Ok, r.Statut);
        var a = m.Depot.Publication.Accord;
        Assert.Equal((true, 1, Empreinte, 7L), (a.Accord, a.CharteVersion, a.CharteEmpreinte, a.AccordPar));
        var j = Assert.Single(m.Depot.Journal);
        Assert.Equal((DonnerAccordVitrine.Action, Permissions.VitrineRegler), (j.Action, j.PermissionCode));
        Assert.Equal("ar", j.Details["langue"]);
        Assert.Null(m.Memoire.Lire());   // l'état mémorisé est oublié : relu au central
    }

    // ---------------------------------------------------------------- Retrait

    [Fact]
    public async Task Retrait_reserve_au_titulaire_avec_mot_de_passe_et_journalise()
    {
        var m = Creer(titulaire: false);
        m.Depot.Completer();
        m.Depot.Publication = m.Depot.Publication with { Accord = new AccordVitrine(true, 1, Empreinte, DateTime.UtcNow, 7, "Titulaire", null) };
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Retrait.ExecuterAsync("bon-mot-de-passe", 8));
        Assert.True(m.Depot.Publication.Accord.Accord);

        var t = Creer();
        t.Depot.Publication = m.Depot.Publication;
        await Assert.ThrowsAsync<RegleMetierException>(() => t.Retrait.ExecuterAsync("mauvais", 7));
        Assert.True(t.Depot.Publication.Accord.Accord);
        await t.Retrait.ExecuterAsync("bon-mot-de-passe", 7);
        Assert.False(t.Depot.Publication.Accord.Accord);
        Assert.NotNull(t.Depot.Publication.Accord.RetraitLeUtc);
        Assert.Equal(RetirerAccordVitrine.Action, Assert.Single(t.Depot.Journal).Action);
        // Rien à retirer : refus clair, sans compter d'essai de mot de passe
        var appels = t.Verificateur.Appels;
        Assert.Equal(RetirerAccordVitrine.RefusSansAccord, (await Assert.ThrowsAsync<RegleMetierException>(() => t.Retrait.ExecuterAsync("bon-mot-de-passe", 7))).Message);
        Assert.Equal(appels, t.Verificateur.Appels);
    }

    // ---------------------------------------------------------------- Horaires, fiche, exceptions

    [Fact]
    public async Task Horaires_delegables_controles_et_journalises_avant_apres()
    {
        var m = Creer(titulaire: false);
        var cas = new EnregistrerHorairesVitrine(m.Depot, m.Droits);
        await cas.ExecuterAsync([new JourHoraire(7, [new PlageHoraire(900, 1140), new PlageHoraire(480, 720)])], "normal", 8);
        Assert.Equal([new PlageHoraire(480, 720), new PlageHoraire(900, 1140)], m.Depot.Horaires.Single().Plages);
        Assert.Equal("normal", m.Depot.Publication.Feries);
        var j = Assert.Single(m.Depot.Journal);
        Assert.Equal((EnregistrerHorairesVitrine.Action, Permissions.VitrineRegler), (j.Action, j.PermissionCode));
        Assert.Contains("08:00-12:00", System.Text.Json.JsonSerializer.Serialize(j.Details["apres"]));
        Assert.Equal("feries", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync([], "ouvert", 8))).Champ);
        await Assert.ThrowsAsync<DroitRefuseException>(() => new EnregistrerHorairesVitrine(m.Depot, new DroitsFactices(Permissions.StockConsulter)).ExecuterAsync([], null, 8));
    }

    [Fact]
    public async Task Fiche_journalisee_sans_telephone_en_clair_et_officine_publiee_garde_une_fiche_complete()
    {
        var m = Creer(titulaire: false);
        var cas = new EnregistrerFicheVitrine(m.Depot, m.Droits);
        await cas.ExecuterAsync(new FichePublique("Pharmacie  Essai", "1 rue de l'Essai", "0550 12 34 56", null), 8);
        Assert.Equal("0550123456", m.Depot.Publication.Fiche.Telephone1);
        var j = Assert.Single(m.Depot.Journal);
        var details = System.Text.Json.JsonSerializer.Serialize(j.Details);
        Assert.DoesNotContain("0550123456", details);
        Assert.Equal("modifié", j.Details["telephone_1"]);

        m.Depot.Publication = m.Depot.Publication with { Accord = new AccordVitrine(true, 1, Empreinte, DateTime.UtcNow, 7, "Titulaire", null) };
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(new FichePublique("Pharmacie Essai", "1 rue", null, null), 8));
        Assert.Equal(("telephone_1", EnregistrerFicheVitrine.RefusPubliee), (e.Champ, e.Message));
    }

    [Fact]
    public async Task Exception_qui_recouvre_signalee_et_retrait_d_une_exception_inconnue()
    {
        var m = Creer();
        var ajouter = new AjouterExceptionVitrine(m.Depot, m.Droits, m.Horloge);
        var r = await ajouter.ExecuterAsync(m.Horloge.Aujourdhui, m.Horloge.Aujourdhui.AddDays(2), "fermee", null, "note locale", 7);
        Assert.Equal((1L, false), (r.Id, r.Chevauchement));
        Assert.DoesNotContain("note locale", System.Text.Json.JsonSerializer.Serialize(m.Depot.Journal.Single().Details));
        m.Depot.RefuserChevauchement = true;
        Assert.True((await ajouter.ExecuterAsync(m.Horloge.Aujourdhui, m.Horloge.Aujourdhui, "fermee", null, null, 7)).Chevauchement);
        var retirer = new RetirerExceptionVitrine(m.Depot, m.Droits);
        Assert.False(await retirer.ExecuterAsync(99, 7));
        Assert.True(await retirer.ExecuterAsync(1, 7));
        Assert.Equal(RetirerExceptionVitrine.Action, m.Depot.Journal[^1].Action);
    }

    [Fact]
    public async Task Consultation_dit_ce_qui_manque_pour_publier()
    {
        var m = Creer();
        var v = await new ConsulterVitrine(m.Depot, m.Droits, m.Horloge).ExecuterAsync(7);
        Assert.Equal([ManquantsVitrine.Fiche, ManquantsVitrine.Horaires, ManquantsVitrine.Commune, ManquantsVitrine.Accord], v.Manquants);
        Assert.Equal(new PlageHoraire(480, 1200), v.Suggestions.ControleInterne);
        m.Depot.Completer();
        Assert.Equal([ManquantsVitrine.Commune, ManquantsVitrine.Accord], (await new ConsulterVitrine(m.Depot, m.Droits, m.Horloge).ExecuterAsync(7)).Manquants);
    }

    // ---------------------------------------------------------------- État de publication

    [Fact]
    public async Task Etat_memorise_cinq_minutes_puis_derniere_reponse_gardee_si_le_central_est_injoignable()
    {
        var m = Creer();
        var r = await m.Etat.ExecuterAsync(7);
        Assert.Equal((false, "sans_accord", 1), (r.DeLaMemoire, r.Etat!.Motif, m.Central.Appels));
        m.Horloge.MaintenantUtc = m.Horloge.MaintenantUtc.AddMinutes(4);
        Assert.True((await m.Etat.ExecuterAsync(7)).DeLaMemoire);
        Assert.Equal(1, m.Central.Appels);   // pas de nouvel appel avant 5 minutes
        m.Horloge.MaintenantUtc = m.Horloge.MaintenantUtc.AddMinutes(2);
        m.Central.Panne = new HttpRequestException("injoignable");
        var gardee = await m.Etat.ExecuterAsync(7);
        Assert.Equal((true, new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc)), (gardee.DeLaMemoire, gardee.ReponduLeUtc!.Value));
        Assert.Equal(2, m.Central.Appels);

        var neuf = Creer();
        neuf.Central.Panne = new ServeurCentralException("serveur central : 404", 404);
        Assert.Equal((null, CentralVitrine.ServiceAbsent), ((await neuf.Etat.ExecuterAsync(7)) is var x ? (x.Etat, x.Indisponible) : default));
        Assert.Equal(CentralVitrine.NonActivee, (await Creer(synchronisation: false).Etat.ExecuterAsync(7)).Indisponible);
    }

    [Fact]
    public async Task Apres_un_accord_ou_un_retrait_l_etat_n_est_memorise_que_15_secondes_pendant_10_minutes()
    {
        var m = Creer();
        await m.Etat.ExecuterAsync(7);
        m.Memoire.Oublier();   // accord ou retrait local
        await m.Etat.ExecuterAsync(7);   // réponse d'avant l'arrivée de l'accord au central : gardée 15 s seulement
        Assert.Equal(2, m.Central.Appels);
        m.Horloge.MaintenantUtc = m.Horloge.MaintenantUtc.AddSeconds(10);
        Assert.True((await m.Etat.ExecuterAsync(7)).DeLaMemoire);
        m.Horloge.MaintenantUtc = m.Horloge.MaintenantUtc.AddSeconds(10);
        m.Central.Etat = new EtatVitrineCentral(true, true, null, 1, null, null);   // confirmation du central
        var r = await m.Etat.ExecuterAsync(7);
        Assert.Equal((false, 3), (r.DeLaMemoire, m.Central.Appels));
        // Au-delà de 10 minutes de suivi : retour à 5 minutes
        m.Horloge.MaintenantUtc = m.Horloge.MaintenantUtc.AddMinutes(10);
        await m.Etat.ExecuterAsync(7);
        m.Horloge.MaintenantUtc = m.Horloge.MaintenantUtc.AddMinutes(1);
        Assert.True((await m.Etat.ExecuterAsync(7)).DeLaMemoire);
        Assert.Equal(4, m.Central.Appels);
    }

    [Fact]
    public async Task Charte_relue_dans_la_langue_demandee_fr_par_defaut()
    {
        var m = Creer();
        var lire = new LireCharteVitrine(m.Sync, new Certificat(), m.Droits, m.Central, m.Horloge);
        Assert.Equal("ar", (await lire.ExecuterAsync("AR", 7)).Charte!.Langue);
        Assert.Equal("fr", (await lire.ExecuterAsync("de", 7)).Charte!.Langue);
        Assert.Equal(Empreinte, (await lire.ExecuterAsync(null, 7)).Charte!.Empreinte);
    }
}
