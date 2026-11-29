using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Reseau;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Réseau d'officines, « go réseaux sur poste » (2026-11-29) : exceptions de réglage par réseau (script 192) et départ d'un réseau depuis le
/// poste (script central 066). Exceptions : clé du réseau et bornes contrôlées, au moins une valeur, droit « reseau.regler », journal avant et
/// après, wilaya exigée pour activer. Départ : droit « reseau.regler » puis mot de passe de l'employé ressaisi, synchronisation activée exigée AVANT
/// de compter un essai de mot de passe, central seule vérité (aucune liste locale), journal du poste, exception purgée, titulaire prévenu quand
/// quelqu'un d'autre que lui quitte.
/// </summary>
public class ReseauxDuPosteTests
{
    private const string National = "defaut:national";
    private const string Entraide = "entraide:11111111-2222-3333-4444-555555555555";
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000066");

    // ---------------------------------------------------------------- Exceptions

    private sealed class DepotExceptions : IReseauExceptionsDepot
    {
        public List<ExceptionReseau> Lignes { get; } = [];
        public List<JournalDansTransaction> Journal { get; } = [];
        public List<string> Purges { get; } = [];
        public Task<IReadOnlyList<ExceptionReseau>> ListerAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ExceptionReseau>>(Lignes.ToList());
        public Task EnregistrerAsync(ExceptionReseau e, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            Lignes.RemoveAll(x => x.Reseau == e.Reseau);
            Lignes.Add(e);
            Journal.Add(j);
            return Task.CompletedTask;
        }
        public Task<bool> RetirerAsync(string reseau, long u, JournalDansTransaction j, CancellationToken ct = default)
        {
            var n = Lignes.RemoveAll(x => x.Reseau == reseau);
            if (n > 0) Journal.Add(j);
            return Task.FromResult(n > 0);
        }
        public Task PurgerAsync(string reseau, CancellationToken ct = default)
        {
            Purges.Add(reseau);
            Lignes.RemoveAll(x => x.Reseau == reseau);
            return Task.CompletedTask;
        }
    }

    private sealed class DepotReseau(string? wilaya) : IReseauDepot
    {
        public Task<ReglagesReseau> LireAsync(CancellationToken ct = default) => Task.FromResult(new ReglagesReseau(new LocalisationPharmacie(wilaya, null, null, null), []));
        public Task EnregistrerAsync(ReglagesReseau r, long u, JournalDansTransaction? journal = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> WilayaConnueAsync(string code, CancellationToken ct = default) => Task.FromResult(true);
    }

    [Theory]
    [InlineData("defaut:national", true)]
    [InlineData("defaut:region", true)]
    [InlineData("defaut:wilaya", true)]
    [InlineData("defaut:daira", true)]
    [InlineData("defaut:commune", true)]
    [InlineData("entraide:11111111-2222-3333-4444-555555555555", true)]
    [InlineData("groupe", false)]
    [InlineData("defaut:pays", false)]
    [InlineData("defaut:national ", false)]
    [InlineData("entraide:11111111-2222-3333-4444-55555555555", false)]
    [InlineData("entraide:11111111-2222-3333-4444-55555555555G", false)]
    [InlineData("ENTRAIDE:11111111-2222-3333-4444-555555555555", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Cle_du_reseau_controlee(string? reseau, bool valide) => Assert.Equal(valide, RegleExceptionReseau.CleValide(reseau));

    [Theory]
    [InlineData(0, null, null, "exception_plafond")]
    [InlineData(21, null, null, "exception_plafond")]
    [InlineData(null, -1, null, "exception_reserve")]
    [InlineData(null, 1000, null, "exception_reserve")]
    [InlineData(null, null, 0, "exception_recherches")]
    [InlineData(null, null, 501, "exception_recherches")]
    public void Bornes_d_une_exception_comme_celles_de_la_categorie(int? plafond, int? reserve, int? recherches, string champ)
    {
        var e = Assert.Throws<RegleMetierException>(() => RegleExceptionReseau.Verifier(new ExceptionReseau(National, null, null, null, plafond, reserve, recherches)));
        Assert.Equal(champ, e.Champ);
    }

    [Fact]
    public void Une_exception_sans_aucune_valeur_est_refusee_et_une_seule_valeur_suffit()
    {
        Assert.Equal("exception_vide", Assert.Throws<RegleMetierException>(() => RegleExceptionReseau.Verifier(new ExceptionReseau(National, null, null, null, null, null, null))).Champ);
        Assert.Equal("reseau", Assert.Throws<RegleMetierException>(() => RegleExceptionReseau.Verifier(new ExceptionReseau("groupe", true, null, null, null, null, null))).Champ);
        foreach (var e in new[]
                 {
                     new ExceptionReseau(National, false, null, null, null, null, null), new ExceptionReseau(National, null, true, null, null, null, null),
                     new ExceptionReseau(National, null, null, false, null, null, null), new ExceptionReseau(Entraide, null, null, null, 1, null, null),
                     new ExceptionReseau(Entraide, null, null, null, null, 0, null), new ExceptionReseau(Entraide, null, null, null, null, null, 500)
                 })
            Assert.Equal(e, RegleExceptionReseau.Verifier(e));
    }

    [Fact]
    public async Task Enregistrer_une_exception_exige_le_droit_puis_journalise_avant_et_apres()
    {
        var depot = new DepotExceptions();
        var saisie = new ExceptionReseau(Entraide, null, false, null, 3, 0, 10);
        await Assert.ThrowsAsync<DroitRefuseException>(() => new EnregistrerExceptionReseau(depot, new DepotReseau("16"), new DroitsFactices()).ExecuterAsync(saisie, 7));
        await Assert.ThrowsAsync<DroitRefuseException>(() => new ConsulterExceptionsReseau(depot, new DroitsFactices()).ExecuterAsync(7));
        Assert.Empty(depot.Journal);

        var cas = new EnregistrerExceptionReseau(depot, new DepotReseau("16"), new DroitsFactices(Permissions.ReseauRegler));
        await cas.ExecuterAsync(saisie, 7);
        var entree = Assert.Single(depot.Journal);
        Assert.Equal((EnregistrerExceptionReseau.Action, Permissions.ReseauRegler), (entree.Action, entree.PermissionCode));
        Assert.Equal(Entraide, entree.Details["reseau"]);
        Assert.Contains("\"exception\":false", System.Text.Json.JsonSerializer.Serialize(entree.Details["avant"]));
        Assert.Contains("\"plafond\":3", System.Text.Json.JsonSerializer.Serialize(entree.Details["apres"]));
        Assert.Equal(saisie, Assert.Single(await new ConsulterExceptionsReseau(depot, new DroitsFactices(Permissions.ReseauRegler)).ExecuterAsync(7)));

        // Remplacement : le journal garde l'ancienne valeur
        await cas.ExecuterAsync(saisie with { PlafondBoites = 4 }, 7);
        Assert.Contains("\"plafond\":3", System.Text.Json.JsonSerializer.Serialize(depot.Journal[1].Details["avant"]));
        Assert.Single(depot.Lignes);
    }

    [Fact]
    public async Task Activer_un_reseau_par_exception_exige_la_wilaya_de_la_pharmacie()
    {
        var depot = new DepotExceptions();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            new EnregistrerExceptionReseau(depot, new DepotReseau(null), new DroitsFactices(Permissions.ReseauRegler)).ExecuterAsync(new ExceptionReseau(National, true, null, null, null, null, null), 7));
        Assert.Equal("wilaya", e.Champ);
        Assert.Empty(depot.Lignes);
        // Désactiver ou régler autre chose n'exige pas la wilaya
        await new EnregistrerExceptionReseau(depot, new DepotReseau(null), new DroitsFactices(Permissions.ReseauRegler))
            .ExecuterAsync(new ExceptionReseau(National, false, null, null, null, null, null), 7);
        Assert.Single(depot.Lignes);
    }

    [Fact]
    public async Task Revenir_a_la_categorie_supprime_l_exception_et_la_journalise_une_fois()
    {
        var depot = new DepotExceptions();
        depot.Lignes.Add(new ExceptionReseau(National, true, null, null, null, null, null));
        await Assert.ThrowsAsync<DroitRefuseException>(() => new RetirerExceptionReseau(depot, new DroitsFactices()).ExecuterAsync(National, 7));
        Assert.Equal("reseau", (await Assert.ThrowsAsync<RegleMetierException>(() => new RetirerExceptionReseau(depot, new DroitsFactices(Permissions.ReseauRegler)).ExecuterAsync("groupe", 7))).Champ);
        var cas = new RetirerExceptionReseau(depot, new DroitsFactices(Permissions.ReseauRegler));
        await cas.ExecuterAsync(National, 7);
        Assert.Empty(depot.Lignes);
        Assert.Equal(RetirerExceptionReseau.Action, Assert.Single(depot.Journal).Action);
        await cas.ExecuterAsync(National, 7);   // déjà revenu à la catégorie : rien de plus au journal
        Assert.Single(depot.Journal);
    }

    // ---------------------------------------------------------------- Départ depuis le poste

    public class DepotParametres : DispatchProxy
    {
        public ParametresEnvoiSync Parametres { get; set; } = null!;
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            m?.Name == nameof(IEnvoiSyncDepot.ParametresAsync) ? Task.FromResult(Parametres) : throw new NotSupportedException(m?.Name);
    }

    private sealed class Certificat(CertificatSyncInfo? info) : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => info;
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    private sealed class Central : IClientReseauPoste
    {
        public ReponseQuitter Reponse { get; set; } = new("ok", false, "Wilaya 16 · Alger");
        public Exception? Panne { get; set; }
        public List<(string Reseau, long Auteur)> Appels { get; } = [];
        public Task<ReponseQuitter> QuitterAsync(string adresse, string reseau, long auteur, CancellationToken ct = default)
        {
            Appels.Add((reseau, auteur));
            return Panne is not null ? throw Panne : Task.FromResult(Reponse);
        }
    }

    private sealed class Comptes : IComptesLecture
    {
        public Utilisateur Compte { get; } = new() { Id = 7, NomComplet = "Karim Vendeur", Identifiant = "karim", MotDePasseHash = "bon-mot-de-passe", Actif = true };
        public Task<Utilisateur?> TrouverActifAsync(string identifiant, CancellationToken ct = default) => Task.FromResult<Utilisateur?>(Compte);
        public Task NoterConnexionAsync(long utilisateurId, string? poste, string methode, CancellationToken ct = default) => Task.CompletedTask;
        public Task<Utilisateur?> ParIdAsync(long utilisateurId, CancellationToken ct = default) => Task.FromResult<Utilisateur?>(utilisateurId == 7 ? Compte : null);
        public Task ChangerMotDePasseAsync(long utilisateurId, string hash, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Verificateur : IVerificateurMotDePasse
    {
        public int Appels { get; private set; }
        public bool Verifier(string motDePasse, string hash) { Appels++; return motDePasse == hash; }
    }

    private sealed class JournalEspion : IJournal
    {
        public List<(string Action, IReadOnlyDictionary<string, object?> Details, string? Droit, long Auteur)> Entrees { get; } = [];
        public Task EcrireAsync(long u, string action, string? table, long? id, IReadOnlyDictionary<string, object?> details, string? droit, CancellationToken ct = default)
        {
            Entrees.Add((action, details, droit, u));
            return Task.CompletedTask;
        }
    }

    private sealed class Alertes : IAlertesTitulaire
    {
        public List<(string Objet, string Detail)> Messages { get; } = [];
        public Task EcartCaisseAsync(string employe, string poste, decimal ecart, decimal seuilCaisse, CancellationToken ct = default, bool releve = false) => throw new NotSupportedException();
        public Task LotBloqueAsync(string produit, string numeroLot, int boitesEnStock, int boitesVendues, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SauvegardeEnEchecAsync(bool disqueAbsent, string detail, CancellationToken ct = default) => throw new NotSupportedException();
        public Task EcartsInventaireAsync(string rayon, int lignes, int boites, decimal valeur, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AnnulationsAsync(string poste, int annulations, int seuil, CancellationToken ct = default) => throw new NotSupportedException();
        public Task LotDelaisseAsync(string message, bool urgent, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SurveillanceAsync(string message, bool urgent, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> ReseauQuitteAsync(string objet, string detail, CancellationToken ct = default)
        {
            Messages.Add((objet, detail));
            return Task.FromResult(1);
        }
    }

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = new(2026, 11, 29, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private sealed record Monde(QuitterReseau Cas, Central Central, DepotExceptions Exceptions, JournalEspion Journal, Alertes Alertes, Verificateur Verificateur);

    private static Monde Creer(bool synchronisation = true, bool titulaire = false, params string[] droits)
    {
        var depot = DispatchProxy.Create<IEnvoiSyncDepot, DepotParametres>();
        ((DepotParametres)(object)depot).Parametres = new ParametresEnvoiSync(synchronisation, Officine, 1, ContratSync.VersionV1, 0, 0, "https://central.exemple:5090",
            DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
        var central = new Central();
        var exceptions = new DepotExceptions();
        var journal = new JournalEspion();
        var alertes = new Alertes();
        var verificateur = new Verificateur();
        var droitsFactices = new DroitsFactices(droits.Length == 0 ? [Permissions.ReseauRegler] : droits) { Titulaire = titulaire };
        var cas = new QuitterReseau(depot, new Certificat(new CertificatSyncInfo("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'))),
            droitsFactices, new VerificationMotDePasseActuel(new Comptes(), verificateur, journal), central, journal, exceptions, new Horloge(), alertes);
        return new Monde(cas, central, exceptions, journal, alertes, verificateur);
    }

    [Fact]
    public async Task Quitter_exige_le_droit_avant_tout_et_ne_touche_ni_au_mot_de_passe_ni_au_central()
    {
        var m = Creer(true, false, "stock.consulter");
        await Assert.ThrowsAsync<DroitRefuseException>(() => m.Cas.ExecuterAsync(National, "bon-mot-de-passe", 7));
        Assert.Empty(m.Central.Appels);
        Assert.Equal(0, m.Verificateur.Appels);
        Assert.Empty(m.Journal.Entrees);
    }

    [Fact]
    public async Task Cle_invalide_ou_synchronisation_non_activee_refusees_avant_de_compter_un_essai_de_mot_de_passe()
    {
        var m = Creer();
        Assert.Equal("reseau", (await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas.ExecuterAsync("groupe", "bon-mot-de-passe", 7))).Champ);
        var sans = Creer(synchronisation: false);
        Assert.Equal(ChercherStockGroupe.RefusNonActivee, (await Assert.ThrowsAsync<RegleMetierException>(() => sans.Cas.ExecuterAsync(National, "bon-mot-de-passe", 7))).Message);
        Assert.Equal(0, m.Verificateur.Appels + sans.Verificateur.Appels);
        Assert.Empty(m.Central.Appels.Concat(sans.Central.Appels));
    }

    [Fact]
    public async Task Mot_de_passe_faux_ou_absent_refuse_sans_appel_au_central()
    {
        var m = Creer();
        var faux = await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas.ExecuterAsync(National, "mauvais", 7));
        Assert.Equal(("Mot de passe actuel incorrect.", QuitterReseau.ChampMotDePasse), (faux.Message, faux.Champ));
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas.ExecuterAsync(National, null, 7));
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas.ExecuterAsync(National, "", 7));
        Assert.Empty(m.Central.Appels);
        Assert.Empty(m.Alertes.Messages);
        // Chaque refus est inscrit au journal (mécanisme des actions sensibles), jamais le mot de passe
        Assert.All(m.Journal.Entrees, e => Assert.Equal("mot_de_passe_actuel_refuse", e.Action));
        Assert.DoesNotContain("mauvais", System.Text.Json.JsonSerializer.Serialize(m.Journal.Entrees.Select(e => e.Details)));
    }

    [Fact]
    public async Task Depart_reussi_demande_au_central_avec_l_employe_journalise_purge_l_exception_et_previent_le_titulaire()
    {
        var m = Creer();
        m.Exceptions.Lignes.Add(new ExceptionReseau(Entraide, true, null, null, null, null, null));
        m.Central.Reponse = new ReponseQuitter("ok", true, "Entraide du quartier");

        var r = await m.Cas.ExecuterAsync(Entraide, "bon-mot-de-passe", 7);

        Assert.True(r.Dissous);
        Assert.Equal((Entraide, 7L), Assert.Single(m.Central.Appels));
        Assert.Equal(Entraide, Assert.Single(m.Exceptions.Purges));
        Assert.Empty(m.Exceptions.Lignes);
        var entree = Assert.Single(m.Journal.Entrees);
        Assert.Equal((QuitterReseau.Action, Permissions.ReseauRegler, 7L), (entree.Action, entree.Droit, entree.Auteur));
        Assert.Equal(("poste", true), (entree.Details["depuis"], entree.Details["dissous"]));
        Assert.DoesNotContain("bon-mot-de-passe", System.Text.Json.JsonSerializer.Serialize(entree.Details));
        // Le titulaire est prévenu : qui, quel réseau, depuis le poste ; réseau dissous précisé
        var message = Assert.Single(m.Alertes.Messages);
        Assert.Contains("Karim Vendeur", message.Detail);
        Assert.Contains("« Entraide du quartier »", message.Detail);
        Assert.Contains("depuis le poste", message.Detail);
        Assert.Contains("dissous", message.Detail);
        Assert.DoesNotContain("bon-mot-de-passe", message.Detail);
    }

    [Fact]
    public async Task Le_titulaire_qui_quitte_n_est_pas_prevenu_de_son_propre_depart()
    {
        var m = Creer(titulaire: true);
        await m.Cas.ExecuterAsync(National, "bon-mot-de-passe", 7);
        Assert.Single(m.Journal.Entrees);
        Assert.Empty(m.Alertes.Messages);
    }

    [Fact]
    public async Task Le_central_reste_la_seule_verite_non_membre_message_clair_central_injoignable_rien_n_est_note()
    {
        var m = Creer();
        m.Exceptions.Lignes.Add(new ExceptionReseau(National, true, null, null, null, null, null));
        m.Central.Reponse = new ReponseQuitter("non_membre", false);
        Assert.Equal(QuitterReseau.RefusNonMembre, (await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas.ExecuterAsync(National, "bon-mot-de-passe", 7))).Message);
        Assert.Empty(m.Exceptions.Lignes);   // plus membre : l'exception n'a plus d'objet
        Assert.Empty(m.Journal.Entrees);
        Assert.Empty(m.Alertes.Messages);

        m.Central.Reponse = new ReponseQuitter("auteur", false);
        Assert.Equal(QuitterReseau.RefusInattendu, (await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas.ExecuterAsync(National, "bon-mot-de-passe", 7))).Message);

        var panne = Creer();
        panne.Exceptions.Lignes.Add(new ExceptionReseau(National, true, null, null, null, null, null));
        panne.Central.Panne = new HttpRequestException("coupé");
        Assert.Equal(QuitterReseau.RefusInjoignable, (await Assert.ThrowsAsync<RegleMetierException>(() => panne.Cas.ExecuterAsync(National, "bon-mot-de-passe", 7))).Message);
        Assert.Single(panne.Exceptions.Lignes);   // rien n'a changé
        Assert.Empty(panne.Exceptions.Purges);
        Assert.Empty(panne.Journal.Entrees);
        Assert.Empty(panne.Alertes.Messages);
    }

    [Fact]
    public async Task Sans_libelle_du_central_le_message_au_titulaire_reste_correct()
    {
        var m = Creer();
        m.Central.Reponse = new ReponseQuitter("ok", false);
        await m.Cas.ExecuterAsync(National, "bon-mot-de-passe", 7);
        Assert.Contains("a quitté un réseau depuis le poste", Assert.Single(m.Alertes.Messages).Detail);
    }
}
