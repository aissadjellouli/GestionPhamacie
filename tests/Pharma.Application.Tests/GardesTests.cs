using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Gardes;
using Pharma.Application.Notifications;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Notifications;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Pharmacies de garde sur le poste (lot RSG, script central 063, décisions du titulaire du 2026-11-29) : lecture au central gardée en mémoire
/// (jamais d'appel du central à l'impression), pharmacie de garde du jour sur le ticket, rappel de la veille par e-mail (sans SMS, une seule fois
/// par garde), rappel montré sur le poste. Les heures sont construites en heure locale de la machine : les tests ne dépendent pas de son fuseau.
/// </summary>
public class GardesTests
{
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000064");

    private static DateTime Local(int jour, int heure, int minute = 0, int mois = 12) =>
        new DateTime(2026, mois, jour, heure, minute, 0, DateTimeKind.Local).ToUniversalTime();

    private sealed class Horloge(DateTime maintenantUtc) : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = maintenantUtc;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc.ToLocalTime());
    }

    private static GardeJour Jour(string nom, DateTime debut, DateTime fin, bool moi = false, string? adresse = "12 rue des Essais", string? tel = "021 00 00 01") =>
        new(nom, adresse, tel, "nuit", "commune", debut, fin, moi);

    private static GardeMienne Mienne(DateTime debut, DateTime fin, bool confirmee = false, string type = "nuit") => new(type, "commune", debut, fin, confirmee);

    // ---- Mise en forme : ticket et afficheur ----

    [Fact]
    public void Ticket_une_pharmacie_de_garde_nom_adresse_telephone_et_horaire_a_cheval_sur_minuit()
    {
        var etat = new EtatGardes([Jour("Pharmacie Aube", Local(4, 20), Local(5, 8))], []);
        var lignes = TexteGardes.PourTicket(etat, Local(4, 15));
        Assert.Equal(["Pharmacie de garde aujourd’hui :", "Pharmacie Aube", "12 rue des Essais", "Tél. 021 00 00 01 · de 20:00 à 08:00 (fin le 05/12)"], lignes);
    }

    [Fact]
    public void Ticket_notre_officine_est_dite_ainsi_et_le_pluriel_suit_le_nombre()
    {
        var etat = new EtatGardes([Jour("Pharmacie Aube", Local(4, 20), Local(5, 8), moi: true), Jour("Pharmacie Brise", Local(4, 8), Local(4, 23))], []);
        var lignes = TexteGardes.PourTicket(etat, Local(4, 9));
        Assert.Equal("Pharmacies de garde aujourd’hui :", lignes[0]);
        Assert.Equal("Pharmacie Brise", lignes[1]);   // la plus proche d'abord
        Assert.Contains("Pharmacie Aube (notre officine)", lignes);
        Assert.Equal("Tél. 021 00 00 01 · de 08:00 à 23:00", lignes[3]);
    }

    [Fact]
    public void Ticket_au_dela_de_trois_pharmacies_le_reste_est_compte_et_une_garde_terminee_disparait()
    {
        var etat = new EtatGardes(
        [
            Jour("A", Local(4, 8), Local(4, 12)),   // terminée à 15 h
            Jour("B", Local(4, 20), Local(5, 8)), Jour("C", Local(4, 20), Local(5, 8)), Jour("D", Local(4, 20), Local(5, 8)), Jour("E", Local(4, 20), Local(5, 8)),
            Jour("F", Local(4, 20), Local(5, 8)),
        ], []);
        var lignes = TexteGardes.PourTicket(etat, Local(4, 15));
        Assert.DoesNotContain("A", lignes);
        Assert.Equal(TexteGardes.MaxTicket, lignes.Count(l => l is "B" or "C" or "D" or "E" or "F"));
        Assert.Equal("et 2 autres pharmacies de garde", lignes[^1]);
        Assert.Equal(2, TexteGardes.Autres(etat, Local(4, 15), TexteGardes.MaxTicket));
    }

    [Fact]
    public void Ticket_sans_lecture_ou_sans_garde_ne_dit_rien_et_une_adresse_vide_est_omise()
    {
        Assert.Empty(TexteGardes.PourTicket(null, Local(4, 15)));
        Assert.Empty(TexteGardes.PourTicket(new EtatGardes([], []), Local(4, 15)));
        Assert.Empty(TexteGardes.PourTicket(new EtatGardes([Jour("A", Local(3, 8), Local(3, 12))], []), Local(4, 15)));   // tout est terminé
        var sans = TexteGardes.PourTicket(new EtatGardes([Jour("A", Local(4, 8), Local(4, 23), adresse: " ", tel: null)], []), Local(4, 15));
        Assert.Equal(["Pharmacie de garde aujourd’hui :", "A", "de 08:00 à 23:00"], sans);
    }

    // ---- Mémoire : valable le jour de la lecture seulement ----

    [Fact]
    public void Memoire_valable_le_jour_de_la_lecture_seulement()
    {
        var memoire = new MemoireGardes();
        var etat = new EtatGardes([], []);
        Assert.Null(memoire.Lire(new DateOnly(2026, 12, 4)));
        memoire.Garder(etat, DateTime.UtcNow, new DateOnly(2026, 12, 4));
        Assert.Same(etat, memoire.Lire(new DateOnly(2026, 12, 4))!.Value.Etat);
        Assert.Null(memoire.Lire(new DateOnly(2026, 12, 5)));   // le lendemain, les gardes du jour ne sont plus celles de la veille
    }

    [Fact]
    public async Task Ticket_de_vente_porte_les_gardes_de_la_memoire_sans_appeler_le_central()
    {
        var vente = new TicketVente("T-000001", DateTime.UtcNow, "Vendeur", "Caisse 1", "validee", null, null,
            [new LigneTicket("Produit fictif", 1, 100, 100, 0)], 100, 0, 0, 100, "especes", null, null, null, null);
        var horloge = new Horloge(Local(4, 15));
        var memoire = new MemoireGardes();
        var sans = await new ObtenirTicket(new TicketsEnMemoire(vente), new PharmacieFactice(), memoire, horloge).ExecuterAsync(1);
        Assert.Null(sans.Garde);   // rien lu aujourd'hui : ticket habituel
        memoire.Garder(new EtatGardes([Jour("Pharmacie Aube", Local(4, 20), Local(5, 8))], []), horloge.MaintenantUtc, horloge.Aujourdhui);
        var avec = await new ObtenirTicket(new TicketsEnMemoire(vente), new PharmacieFactice(), memoire, horloge).ExecuterAsync(1);
        Assert.Equal("Pharmacie de garde aujourd’hui :", avec.Garde![0]);
        // Sans mémoire ni horloge (tests, démonstration) : comportement d'avant
        Assert.Null((await new ObtenirTicket(new TicketsEnMemoire(vente), new PharmacieFactice()).ExecuterAsync(1)).Garde);
    }

    // ---- Lecture au central ----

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

    private sealed class Central : IClientGardes
    {
        public EtatGardes Etat { get; set; } = new([Jour("Pharmacie Aube", Local(4, 20), Local(5, 8))], []);
        public bool Injoignable { get; set; }
        public int Appels { get; private set; }
        public Task<EtatGardes> GardesAsync(string adresse, CancellationToken ct = default)
        {
            Appels++;
            return Injoignable ? throw new HttpRequestException("coupé") : Task.FromResult(Etat);
        }
    }

    private static (ConsulterGardes Consulter, ActualiserGardes Actualiser, Central Central, MemoireGardes Memoire, Horloge Horloge) Creer(bool active = true)
    {
        var depot = DispatchProxy.Create<IEnvoiSyncDepot, DepotParametres>();
        ((DepotParametres)(object)depot).Parametres = new(active, Officine, 1, ContratSync.VersionV1, 0, 0, "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1),
            null, null, null, null, "filtres", false, 0, 0);
        var central = new Central();
        var memoire = new MemoireGardes();
        var horloge = new Horloge(Local(4, 15));
        var actualiser = new ActualiserGardes(depot, new Certificat(new CertificatSyncInfo("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'))),
            central, memoire, horloge);
        return (new ConsulterGardes(memoire, actualiser, horloge), actualiser, central, memoire, horloge);
    }

    [Fact]
    public async Task Lecture_au_central_gardee_en_memoire_et_rendue_sans_nouvel_appel()
    {
        var (consulter, _, central, memoire, horloge) = Creer();
        var premiere = await consulter.ExecuterAsync(false);
        Assert.NotNull(premiere.Etat);
        Assert.False(premiere.DeLaMemoire);
        Assert.Equal(1, central.Appels);
        var deuxieme = await consulter.ExecuterAsync(false);   // lecture du jour gardée : aucun appel
        Assert.Equal(1, central.Appels);
        Assert.Same(premiere.Etat, deuxieme.Etat);
        await consulter.ExecuterAsync(true);   // « Actualiser » force la lecture
        Assert.Equal(2, central.Appels);
        Assert.NotNull(memoire.Lire(horloge.Aujourdhui));
        // Ticket, afficheur : mémoire seulement, jamais d'attente du central
        Assert.Equal(2, central.Appels);
        Assert.NotNull(consulter.DeLaMemoire().Etat);
    }

    [Fact]
    public async Task Central_injoignable_derniere_lecture_du_jour_montree_comme_telle_sinon_indisponible()
    {
        var (consulter, _, central, _, horloge) = Creer();
        central.Injoignable = true;
        var vide = await consulter.ExecuterAsync(true);
        Assert.Null(vide.Etat);
        Assert.Equal(ResultatGardes.Injoignable, vide.Indisponible);
        central.Injoignable = false;
        await consulter.ExecuterAsync(true);
        central.Injoignable = true;
        var gardee = await consulter.ExecuterAsync(true);
        Assert.NotNull(gardee.Etat);
        Assert.True(gardee.DeLaMemoire);
        // Le lendemain, la lecture de la veille n'est plus montrée
        horloge.MaintenantUtc = Local(5, 9);
        Assert.Null((await consulter.ExecuterAsync(true)).Etat);
        Assert.Null(consulter.DeLaMemoire().Etat);
    }

    [Fact]
    public async Task Synchronisation_non_activee_rien_n_est_demande_au_central()
    {
        var (consulter, _, central, _, _) = Creer(active: false);
        var r = await consulter.ExecuterAsync(true);
        Assert.Equal(ResultatGardes.NonActivee, r.Indisponible);
        Assert.Equal(0, central.Appels);
    }

    // ---- Rappel de la veille ----

    private sealed class RappelsEnMemoire : IGardesRappelDepot
    {
        public HashSet<string> Faits { get; } = [];
        public Task<bool> RappelFaitAsync(string cle, CancellationToken ct = default) => Task.FromResult(Faits.Contains(cle));
        public Task<bool> NoterRappelAsync(string cle, CancellationToken ct = default) => Task.FromResult(Faits.Add(cle));
    }

    private static Destinataire Dest(long id, params TypeNotification[] types) =>
        new(id, $"Destinataire {id}", $"d{id}@pharmacie.dz", "0661000000", true, true, types.ToHashSet(), true, true);

    [Fact]
    public async Task Rappel_de_la_veille_par_e_mail_sans_sms_une_seule_fois_par_garde()
    {
        var depot = new NotificationsEnMemoire { Destinataires = { Dest(1, TypeNotification.Synchronisation) } };
        var rappels = new RappelsEnMemoire();
        var horloge = new Horloge(Local(4, 15));
        var cas = new RappelsGarde(new AlertesTitulaire(depot, new NotificationService(depot)), rappels, horloge);
        var etat = new EtatGardes([], [Mienne(Local(5, 20), Local(6, 8)), Mienne(Local(7, 20), Local(8, 8)), Mienne(Local(4, 20), Local(5, 8))]);

        Assert.Equal(1, await cas.ExecuterAsync(etat));   // seule la garde de demain
        var message = Assert.Single(depot.Ajoutes);
        Assert.Equal(CanalNotification.Email, message.Canal);
        Assert.Equal(TypeNotification.Synchronisation, message.Type);   // sujet existant : aucune contrainte de base à changer
        Assert.Equal("Garde demain : nuit", message.Objet);
        Assert.Contains("n’est pas encore confirmée", message.Corps);
        Assert.DoesNotContain(depot.Ajoutes, m => m.Canal == CanalNotification.Sms);   // aucun fournisseur de SMS
        Assert.Equal(0, await cas.ExecuterAsync(etat));   // deuxième lecture du central : pas de doublon
        Assert.Single(depot.Ajoutes);
        // Le jour suivant, la garde du lendemain est rappelée à son tour
        horloge.MaintenantUtc = Local(5, 15);
        Assert.Equal(1, await cas.ExecuterAsync(etat with { Mes = [Mienne(Local(6, 20), Local(7, 8), confirmee: true)] }));
        Assert.Equal(2, depot.Ajoutes.Count);
        Assert.Contains("Cette garde est confirmée.", depot.Ajoutes[1].Corps);
    }

    [Fact]
    public async Task Rappel_sans_destinataire_non_note_nouvel_essai_a_la_lecture_suivante()
    {
        var depot = new NotificationsEnMemoire();   // aucun destinataire vérifié
        var rappels = new RappelsEnMemoire();
        var cas = new RappelsGarde(new AlertesTitulaire(depot, new NotificationService(depot)), rappels, new Horloge(Local(4, 15)));
        var etat = new EtatGardes([], [Mienne(Local(5, 20), Local(6, 8))]);
        Assert.Equal(0, await cas.ExecuterAsync(etat));
        Assert.Empty(rappels.Faits);
        depot.Destinataires.Add(Dest(1, TypeNotification.Synchronisation));
        Assert.Equal(1, await cas.ExecuterAsync(etat));
        Assert.Single(rappels.Faits);
    }

    [Fact]
    public void Rappel_demain_et_cle_stable_par_garde()
    {
        var etat = new EtatGardes([], [Mienne(Local(5, 0, 30), Local(5, 8)), Mienne(Local(5, 20), Local(6, 8), type: "week_end"), Mienne(Local(6, 20), Local(7, 8))]);
        var demain = RappelsGarde.Demain(etat, new DateOnly(2026, 12, 4));
        Assert.Equal(2, demain.Count);
        Assert.NotEqual(RappelsGarde.Cle(demain[0]), RappelsGarde.Cle(demain[1]));
        Assert.Matches(@"^\d{12}:(nuit|week_end|ferie)$", RappelsGarde.Cle(demain[0]));
        Assert.Contains("confirmée", TexteGardes.Rappel(Mienne(Local(5, 20), Local(6, 8), confirmee: true)));
        Assert.DoesNotContain("pas encore", TexteGardes.Rappel(Mienne(Local(5, 20), Local(6, 8), confirmee: true)));
    }

    // ---- Rappel montré sur le poste ----

    [Fact]
    public void Poste_prochaine_garde_aujourd_hui_ou_demain_jamais_plus_loin_ni_terminee()
    {
        var aujourdhui = new DateOnly(2026, 12, 4);
        var maintenant = Local(4, 15);
        Assert.Null(RappelPoste.Prochaine(null, aujourdhui, maintenant));
        Assert.Null(RappelPoste.Prochaine(new EtatGardes([], []), aujourdhui, maintenant));
        Assert.Null(RappelPoste.Prochaine(new EtatGardes([], [Mienne(Local(6, 20), Local(7, 8))]), aujourdhui, maintenant));   // dans deux jours : rien
        var demain = RappelPoste.Prochaine(new EtatGardes([], [Mienne(Local(5, 20), Local(6, 8))]), aujourdhui, maintenant);
        Assert.False(demain!.Value.Aujourdhui);
        var ce_soir = RappelPoste.Prochaine(new EtatGardes([], [Mienne(Local(5, 20), Local(6, 8)), Mienne(Local(4, 20), Local(5, 8))]), aujourdhui, maintenant);
        Assert.True(ce_soir!.Value.Aujourdhui);   // la plus proche d'abord
        // En garde depuis hier soir et pas finie : « aujourd'hui »
        var en_cours = RappelPoste.Prochaine(new EtatGardes([], [Mienne(Local(3, 20), Local(4, 18))]), aujourdhui, maintenant);
        Assert.True(en_cours!.Value.Aujourdhui);
        // Terminée : rien
        Assert.Null(RappelPoste.Prochaine(new EtatGardes([], [Mienne(Local(3, 20), Local(4, 8))]), aujourdhui, maintenant));
    }

    [Fact]
    public void Types_de_garde_libelles_de_la_liste_fermee()
    {
        Assert.Equal(["nuit", "week-end", "jour férié"], [TypesGarde.Libelle(TypesGarde.Nuit), TypesGarde.Libelle(TypesGarde.WeekEnd), TypesGarde.Libelle(TypesGarde.Ferie)]);
        Assert.Equal("wilaya", TypesGarde.LibelleZone("wilaya"));
        Assert.Equal("commune", TypesGarde.LibelleZone("commune"));
    }
}
