using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Administration;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Securite;
using Pharma.Domain.Vitrine;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Tracodex Qarib, chantier « Diffusion » : le QR du ticket n'est imprimé que si l'option, l'interrupteur de l'éditeur et la publication de
/// l'officine sont réunis ; l'adresse et les textes reçus du central sont contrôlés ; la dernière valeur reçue est gardée (central injoignable :
/// valeur gardée) ; l'affiche exige le droit « vitrine.regler » et l'adresse officielle ; le QR de l'affiche mène à la fiche si publiée, sinon à l'accueil.
/// </summary>
public class DiffusionVitrineTests
{
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000209");
    private const string Adresse = "https://qarib.exemple.dz";
    private const string Id = "abcdefghij23";
    private static readonly DateTime Maintenant = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    // ---------------------------------------------------------------- Faux

    private sealed class Garde : IDiffusionVitrineDepot
    {
        public DiffusionVitrine? Valeur { get; set; }
        public int Ecritures { get; private set; }
        public Task<DiffusionVitrine?> LireAsync(CancellationToken ct = default) => Task.FromResult(Valeur);
        public Task EnregistrerAsync(DiffusionVitrine d, DateTime recuLeUtc, CancellationToken ct = default)
        {
            Valeur = d with { RecuLeUtc = recuLeUtc };
            Ecritures++;
            return Task.CompletedTask;
        }
    }

    private sealed class Central : IClientVitrine
    {
        public EtatVitrineCentral Etat { get; set; } = new(true, true, "ok", 1, null, null, Adresse, true, "Texte fr", "نص عربي", Id);
        public Exception? Panne { get; set; }
        public int Appels { get; private set; }
        public Task<CharteVitrine> CharteAsync(string adresse, string langue, CancellationToken ct = default) => throw new NotSupportedException();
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

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = Maintenant;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private sealed class DepotVitrine : IVitrineDepot
    {
        public Task<PublicationVitrine> LirePublicationAsync(CancellationToken ct = default) =>
            Task.FromResult(PublicationVitrine.Vide with { Fiche = new FichePublique("Pharmacie Aube", "12 rue de la Paix, Alger", "0210000001", "0560000002") });
        public Task<IReadOnlyList<JourHoraire>> LireHorairesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<JourHoraire>>([new JourHoraire(7, [new PlageHoraire(480, 750)])]);
        public Task<SuggestionsVitrine> SuggestionsAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task EnregistrerHorairesAsync(IReadOnlyList<JourHoraire> horaires, string feries, long u, JournalDansTransaction j, CancellationToken ct = default) => throw new NotSupportedException();
        public Task EnregistrerFicheAsync(RegleFichePublique.FicheVerifiee fiche, long u, JournalDansTransaction j, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Page<ExceptionVitrine>> ExceptionsAsync(bool? aVenir, DateOnly aujourdhui, DemandePage page, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ExceptionVitrine?> ExceptionAsync(long id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<long?> AjouterExceptionAsync(RegleExceptionVitrine.ExceptionVerifiee exception, long u, JournalDansTransaction j, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> RetirerExceptionAsync(long id, long u, JournalDansTransaction j, CancellationToken ct = default) => throw new NotSupportedException();
        public Task EnregistrerAccordAsync(int charteVersion, string charteEmpreinte, long u, JournalDansTransaction j, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> RetirerAccordAsync(long u, JournalDansTransaction j, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static DiffusionVitrine Diff(bool qr = true, bool ouvert = true, bool publiee = true, string? adresse = Adresse, string? id = Id) =>
        new(adresse, qr, "Texte fr", "نص عربي", ouvert, publiee, id, Maintenant);

    private static IEnvoiSyncDepot Sync(bool active = true)
    {
        var sync = DispatchProxy.Create<IEnvoiSyncDepot, ReseauxDuPosteTests.DepotParametres>();
        ((ReseauxDuPosteTests.DepotParametres)(object)sync).Parametres = new ParametresEnvoiSync(active, Officine, 1, ContratSync.VersionV1, 0, 0,
            "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
        return sync;
    }

    // ---------------------------------------------------------------- Règles pures

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]   // option coupée
    [InlineData(true, false, true, false)]   // interrupteur de l'éditeur coupé
    [InlineData(true, true, false, false)]   // officine non publiée
    [InlineData(false, false, false, false)]
    public void Le_QR_du_ticket_exige_les_trois_conditions(bool option, bool ouvert, bool publiee, bool attendu)
    {
        var qr = RegleDiffusionVitrine.QrTicket(Diff(option, ouvert, publiee));
        Assert.Equal(attendu, qr is not null);
        if (qr is not null) Assert.Equal($"{Adresse}/#/officine/{Id}?via=qr", qr.Adresse);   // fiche de l'officine sur Qarib (route de l'application patient)
    }

    [Fact]
    public void Le_QR_du_ticket_est_absent_sans_adresse_valide_ni_identifiant_valide_ni_valeur_recue()
    {
        Assert.Null(RegleDiffusionVitrine.QrTicket(null));
        Assert.Null(RegleDiffusionVitrine.QrTicket(Diff(adresse: null)));
        Assert.Null(RegleDiffusionVitrine.QrTicket(Diff(adresse: "http://qarib.exemple.dz")));
        Assert.Null(RegleDiffusionVitrine.QrTicket(Diff(id: null)));
        Assert.Null(RegleDiffusionVitrine.QrTicket(Diff(id: "ABCDEFGHIJ23")));
        Assert.Null(RegleDiffusionVitrine.QrTicket(Diff(id: "abc")));
    }

    [Fact]
    public void Ce_que_dit_le_central_est_controle_avant_d_etre_garde()
    {
        var ok = RegleDiffusionVitrine.Depuis(new EtatVitrineCentral(true, true, "ok", 1, null, null, Adresse + "/", true, "Texte fr", "نص عربي", Id), Maintenant);
        Assert.Equal((Adresse, true, "Texte fr", Id, true), (ok.AdresseOfficielle, ok.QrTicket, ok.TexteFr, ok.IdPublic, ok.Publiee));   // barre finale retirée
        // Adresse douteuse : aucun QR ; textes douteux : valeurs par défaut ; identifiant douteux : ignoré
        var douteux = RegleDiffusionVitrine.Depuis(new EtatVitrineCentral(true, true, "ok", 1, null, null, "javascript:alert(1)", true, "<b>x</b>", "ab", "pas-un-id"), Maintenant);
        Assert.Null(douteux.AdresseOfficielle);
        Assert.False(douteux.QrTicket);
        Assert.Equal((RegleDiffusionVitrine.TexteFrDefaut, RegleDiffusionVitrine.TexteArDefaut, (string?)null), (douteux.TexteFr, douteux.TexteAr, douteux.IdPublic));
        // Jamais d'identifiant pour une officine non publiée, même si le central en envoyait un
        var nonPubliee = RegleDiffusionVitrine.Depuis(new EtatVitrineCentral(true, false, "sans_accord", 1, null, null, Adresse, true, "Texte fr", "نص عربي", Id), Maintenant);
        Assert.Null(nonPubliee.IdPublic);
        Assert.False(nonPubliee.Publiee);
        // Central plus ancien (aucun champ de diffusion) : rien à imprimer
        var ancien = RegleDiffusionVitrine.Depuis(new EtatVitrineCentral(true, true, "ok", 1, null, null), Maintenant);
        Assert.Null(RegleDiffusionVitrine.QrTicket(ancien));
        Assert.Null(RegleDiffusionVitrine.AdresseAffiche(ancien));
    }

    [Fact]
    public void Le_QR_de_l_affiche_mene_toujours_a_la_fiche_de_l_officine()
    {
        Assert.Equal($"{Adresse}/#/officine/{Id}?via=qr", RegleDiffusionVitrine.AdresseAffiche(Diff()));
        Assert.Equal($"{Adresse}/#/officine/{Id}?via=qr", RegleDiffusionVitrine.AdresseAffiche(Diff(qr: false, ouvert: false)));   // l'option des tickets ne change rien à l'affiche
        Assert.Null(RegleDiffusionVitrine.AdresseAffiche(Diff(publiee: false, id: null)));   // non publiée : jamais l'accueil de Qarib
        Assert.Null(RegleDiffusionVitrine.AdresseAffiche(Diff(adresse: null)));
        Assert.Null(RegleDiffusionVitrine.AdresseAffiche(null));
    }

    [Fact]
    public void Le_domaine_suit_les_memes_regles_de_l_adresse_que_shared()
    {
        // Même règle dans le domaine (poste) et dans Shared (central, affiche, ticket)
        foreach (var a in new[] { Adresse, Adresse + "/", "http://x.dz", "https://x", "https://qarib.dz/a?b=1", "https://qarib.dz/#/x", "https://a b.dz", "https://u@qarib.dz", "" })
            Assert.Equal(Pharma.Domain.Vitrine.AdresseQarib.Valide(a), Pharma.Shared.Qr.AdresseQarib.Valide(a));
        foreach (var id in new[] { Id, "ABCDEFGHIJ23", "abc", null, "abcdefghij01" })
            Assert.Equal(Pharma.Domain.Vitrine.AdresseQarib.IdPublicValide(id), Pharma.Shared.Qr.AdresseQarib.IdPublicValide(id));
        Assert.Equal(Pharma.Domain.Vitrine.AdresseQarib.Url(Adresse + "/", Id), Pharma.Shared.Qr.AdresseQarib.Url(Adresse + "/", Id));
        Assert.Equal(Pharma.Domain.Vitrine.AdresseQarib.Url(Adresse, null), Pharma.Shared.Qr.AdresseQarib.Url(Adresse, null));
    }

    // ---------------------------------------------------------------- Ticket

    private static TicketVente Vente() => new("T-000001", DateTime.UtcNow, "Vendeur", "Caisse 1", "validee", null, null,
        [new LigneTicket("Produit fictif", 2, 100, 200, 0)], 200, 0, 0, 200, "especes", null, null, null, null);

    [Fact]
    public async Task Le_ticket_porte_le_QR_seulement_quand_les_trois_conditions_sont_reunies()
    {
        var garde = new Garde { Valeur = Diff() };
        var obtenir = new ObtenirTicket(new TicketsEnMemoire(Vente()), new PharmacieFactice(), null, null, garde);
        var t = await obtenir.ExecuterAsync(1);
        Assert.Equal(new QrTicketVitrine($"{Adresse}/#/officine/{Id}?via=qr", "Texte fr", "نص عربي"), t.Qr);
        garde.Valeur = Diff(qr: false);
        Assert.Null((await obtenir.ExecuterAsync(1)).Qr);
        garde.Valeur = Diff(publiee: false, id: null);
        Assert.Null((await obtenir.ExecuterAsync(1)).Qr);
        garde.Valeur = null;   // jamais rien reçu du central
        Assert.Null((await obtenir.ExecuterAsync(1)).Qr);
        // Sans dépôt de diffusion (anciens appels) : rien
        Assert.Null((await new ObtenirTicket(new TicketsEnMemoire(Vente()), new PharmacieFactice()).ExecuterAsync(1)).Qr);
    }

    // ---------------------------------------------------------------- Garde de la dernière valeur reçue

    [Fact]
    public async Task La_derniere_valeur_est_gardee_quand_le_central_est_injoignable()
    {
        var garde = new Garde();
        var central = new Central();
        var actualiser = new ActualiserDiffusionVitrine(Sync(), new Certificat(), central, garde, new Horloge());
        Assert.True(await actualiser.ExecuterAsync());
        Assert.Equal((Adresse, true, Id, Maintenant), (garde.Valeur!.AdresseOfficielle, garde.Valeur.QrTicket, garde.Valeur.IdPublic, garde.Valeur.RecuLeUtc));
        // Central injoignable : la valeur gardée reste en vigueur, le ticket l'utilise
        central.Panne = new HttpRequestException("injoignable");
        Assert.False(await actualiser.ExecuterAsync());
        Assert.Equal(1, garde.Ecritures);
        Assert.NotNull(RegleDiffusionVitrine.QrTicket(garde.Valeur));
        // Le central coupe l'option : la nouvelle valeur remplace l'ancienne
        central.Panne = null;
        central.Etat = central.Etat with { QrTicket = false };
        Assert.True(await actualiser.ExecuterAsync());
        Assert.Null(RegleDiffusionVitrine.QrTicket(garde.Valeur));
    }

    [Fact]
    public async Task Synchronisation_non_activee_rien_n_est_tente()
    {
        var garde = new Garde();
        var central = new Central();
        Assert.False(await new ActualiserDiffusionVitrine(Sync(active: false), new Certificat(), central, garde, new Horloge()).ExecuterAsync());
        Assert.Equal(0, central.Appels);
        Assert.Null(garde.Valeur);
    }

    [Fact]
    public async Task L_ecran_d_etat_garde_aussi_la_diffusion_lue_au_central()
    {
        var garde = new Garde();
        var central = new Central();
        var etat = new ConsulterEtatVitrine(Sync(), new Certificat(), new DroitsFactices(Permissions.VitrineRegler), central, new MemoireEtatVitrine(), new Horloge(), garde);
        var r = await etat.ExecuterAsync(7);
        Assert.NotNull(r.Etat);
        Assert.Equal(Adresse, garde.Valeur!.AdresseOfficielle);
        Assert.Equal(1, garde.Ecritures);
    }

    // ---------------------------------------------------------------- Affiche

    [Fact]
    public async Task L_affiche_exige_le_droit_vitrine_regler()
    {
        var c = new ConsulterAfficheVitrine(new DepotVitrine(), new Garde { Valeur = Diff() }, new ActualiserDiffusionVitrine(Sync(), new Certificat(), new Central(), new Garde(), new Horloge()),
            new DroitsFactices(), new Horloge());
        await Assert.ThrowsAsync<DroitRefuseException>(() => c.ExecuterAsync(7));
    }

    [Fact]
    public async Task L_affiche_reprend_la_fiche_et_les_horaires_sans_aucune_saisie()
    {
        var garde = new Garde { Valeur = Diff() };
        var c = new ConsulterAfficheVitrine(new DepotVitrine(), garde, new ActualiserDiffusionVitrine(Sync(), new Certificat(), new Central(), garde, new Horloge()),
            new DroitsFactices(Permissions.VitrineRegler), new Horloge());
        var a = await c.ExecuterAsync(7);
        Assert.Null(a.Raison);
        Assert.Equal($"{Adresse}/#/officine/{Id}?via=qr", a.AdresseQr);
        Assert.Equal(("Pharmacie Aube", "12 rue de la Paix, Alger", "0210000001"), (a.Fiche.Nom, a.Fiche.Adresse, a.Fiche.Telephone1));
        Assert.Single(a.Horaires);
        Assert.True(a.Publiee);
    }

    [Fact]
    public async Task L_affiche_est_indisponible_sans_adresse_officielle_avec_sa_raison()
    {
        // Le central répond mais l'adresse n'est pas réglée
        var garde = new Garde();
        var central = new Central { Etat = new EtatVitrineCentral(true, false, "sans_accord", 1, null, null, null, false, null, null, null) };
        var c = new ConsulterAfficheVitrine(new DepotVitrine(), garde, new ActualiserDiffusionVitrine(Sync(), new Certificat(), central, garde, new Horloge()),
            new DroitsFactices(Permissions.VitrineRegler), new Horloge());
        var a = await c.ExecuterAsync(7);
        Assert.Null(a.AdresseQr);
        Assert.Equal(ConsulterAfficheVitrine.AdresseAbsente, a.Raison);
        // Central injoignable et rien jamais reçu
        var garde2 = new Garde();
        var panne = new Central { Panne = new HttpRequestException("injoignable") };
        var c2 = new ConsulterAfficheVitrine(new DepotVitrine(), garde2, new ActualiserDiffusionVitrine(Sync(), new Certificat(), panne, garde2, new Horloge()),
            new DroitsFactices(Permissions.VitrineRegler), new Horloge());
        Assert.Equal(ConsulterAfficheVitrine.NonRecue, (await c2.ExecuterAsync(7)).Raison);
    }

    [Fact]
    public async Task L_affiche_utilise_la_valeur_gardee_quand_le_central_est_injoignable_et_pas_de_relecture_dans_les_5_minutes()
    {
        var garde = new Garde { Valeur = Diff(publiee: false, id: null) with { RecuLeUtc = Maintenant.AddHours(-3) } };
        var central = new Central { Panne = new HttpRequestException("injoignable") };
        var horloge = new Horloge();
        var c = new ConsulterAfficheVitrine(new DepotVitrine(), garde, new ActualiserDiffusionVitrine(Sync(), new Certificat(), central, garde, horloge),
            new DroitsFactices(Permissions.VitrineRegler), horloge);
        var a = await c.ExecuterAsync(7);
        Assert.Null(a.AdresseQr);   // valeur ancienne gardée : officine non publiée, pas de QR (jamais l'accueil de Qarib)
        Assert.Equal(ConsulterAfficheVitrine.NonPubliee, a.Raison);
        Assert.Equal(1, central.Appels);
        // Valeur récente : aucune relecture
        garde.Valeur = garde.Valeur with { RecuLeUtc = Maintenant.AddMinutes(-2) };
        await c.ExecuterAsync(7);
        Assert.Equal(1, central.Appels);
    }
}
