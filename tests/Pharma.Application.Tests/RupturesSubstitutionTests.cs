using Pharma.Application.Achats;
using Pharma.Application.Administration;
using Pharma.Application.Catalogue;
using Pharma.Application.Commun;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests;

/// <summary>Patients en attente en mémoire (lot 7 ; canaux et relais, 2026-12-15) : aucun SMS ni e-mail réel, envois en doublure.</summary>
internal sealed class DemandesPatientsEnMemoire : IDemandesPatients
{
    public List<DemandePatient> Demandes { get; } = [];
    public List<ProduitDuEnAttente> ProduitsDus { get; } = [];
    /// <summary>Fiche du patient : accord « par message », canaux choisis et coordonnées.</summary>
    public Dictionary<long, ChoixPrevenir> Choix { get; } = [];
    public string? ErreurSms { get; private set; }

    /// <summary>Patient avec ses canaux et coordonnées (accord « par message » si SMS ou e-mail).</summary>
    public void Patient(long id, bool sms = false, bool email = false, bool appel = false, string? telephone = "0550000000", string? adresse = null) =>
        Choix[id] = new ChoixPrevenir(sms || email, sms || email ? new DateTime(2026, 11, 1) : null, sms, email, appel, telephone, adresse);

    public Task<bool> PatientExisteAsync(long patientId, CancellationToken ct = default) => Task.FromResult(Choix.ContainsKey(patientId));
    public Task<bool> ProduitExisteAsync(long produitId, CancellationToken ct = default) => Task.FromResult(produitId > 0);
    public Task<long?> DemandeOuverteAsync(long patientId, long produitId, CancellationToken ct = default) =>
        Task.FromResult(Demandes.FirstOrDefault(d => d.PatientId == patientId && d.ProduitId == produitId && d.Statut is "en_attente" or "prevenu")?.Id);
    public Task<long> CreerAsync(long patientId, long produitId, int quantite, long utilisateurId, CancellationToken ct = default)
    {
        var id = Demandes.Count + 1L;
        Demandes.Add(Demande(id, patientId, produitId, stock: 0, grossiste: false, consentement: Choix[patientId].Accord) with { Quantite = quantite });
        return Task.FromResult(id);
    }
    // Comme la requête SQL : accord, canaux et coordonnées lus sur la fiche du patient au moment de la lecture (pas copiés dans la demande)
    public Task<DemandePatient?> LireAsync(long id, CancellationToken ct = default) =>
        Task.FromResult(Demandes.FirstOrDefault(d => d.Id == id) is { } d && Choix.TryGetValue(d.PatientId, out var c)
            ? d with
            {
                ConsentementSms = c.Accord, ConsentementSmsLe = c.Le, PrevenirSms = c.Sms, PrevenirEmail = c.Email, PrevenirAppel = c.Appel,
                Telephone = c.Telephone, Email = c.AdresseEmail
            }
            : Demandes.FirstOrDefault(d => d.Id == id));
    public Task<Page<DemandePatient>> PageAsync(string? recherche, string? statut, DemandePage page, CancellationToken ct = default) =>
        throw new NotSupportedException();
    // Même définition que la requête SQL : demande non encore prévenue dont le produit est disponible
    public Task<IReadOnlyList<DemandePatient>> DisponiblesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DemandePatient>>(Demandes.Where(d => d.Statut == StatutDemandePatient.EnAttente && d.Disponible).ToList());
    public Task<IReadOnlyList<ProduitDuEnAttente>> ProduitsDusDisponiblesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ProduitDuEnAttente>>(ProduitsDus.Where(p => p.Disponible).ToList());
    public Task MarquerPrevenuAsync(long id, string canal, long utilisateurId, DateTime quandUtc, bool appelAFaire = false, string? relais = null,
        CancellationToken ct = default)
    {
        var i = Demandes.FindIndex(d => d.Id == id);
        Demandes[i] = Demandes[i] with { Statut = StatutDemandePatient.Prevenu, PrevenuCanal = canal, PrevenuLe = quandUtc, AppelAFaire = appelAFaire, Relais = relais };
        return Task.CompletedTask;
    }
    public Task NoterEchecSmsAsync(long id, string erreur, CancellationToken ct = default) { ErreurSms = erreur; return Task.CompletedTask; }
    public Task NoterRelaisAsync(long id, bool appelAFaire, string relais, CancellationToken ct = default)
    {
        var i = Demandes.FindIndex(d => d.Id == id);
        Demandes[i] = Demandes[i] with { AppelAFaire = appelAFaire, Relais = relais };
        return Task.CompletedTask;
    }
    public Task<bool> MarquerAppelFaitAsync(long id, long utilisateurId, DateTime quandUtc, CancellationToken ct = default)
    {
        var i = Demandes.FindIndex(d => d.Id == id && d.AppelAFaire);
        if (i < 0) return Task.FromResult(false);
        Demandes[i] = Demandes[i] with
        {
            Statut = StatutDemandePatient.Prevenu, PrevenuCanal = Demandes[i].PrevenuCanal ?? "appel", PrevenuLe = Demandes[i].PrevenuLe ?? quandUtc, AppelAFaire = false
        };
        return Task.FromResult(true);
    }
    public Task<bool> CloturerAsync(long id, string statut, long utilisateurId, DateTime quandUtc, CancellationToken ct = default) => Task.FromResult(true);
    public Task<ChoixPrevenir?> ChoixAsync(long patientId, CancellationToken ct = default) =>
        Task.FromResult(Choix.TryGetValue(patientId, out var c) ? c : null);
    public Task EnregistrerChoixAsync(long patientId, bool sms, bool email, bool appel, string? telephone, string? adresseEmail, DateTime quandUtc,
        CancellationToken ct = default)
    {
        var c = Choix[patientId];
        var accord = sms || email;
        Choix[patientId] = c with
        {
            Sms = sms, Email = email, Appel = appel, Accord = accord, Le = accord != c.Accord ? quandUtc : c.Le,
            Telephone = telephone ?? c.Telephone, AdresseEmail = adresseEmail ?? c.AdresseEmail
        };
        return Task.CompletedTask;
    }

    public static DemandePatient Demande(long id, long patient, long produit, int stock, bool grossiste, bool consentement, string? telephone = "0550000000") =>
        new(id, patient, "Patient " + patient, telephone, consentement, consentement ? new DateTime(2026, 11, 1) : null, produit, "Produit " + produit, 1,
            new DateTime(2026, 11, 10), StatutDemandePatient.EnAttente, null, null, null, stock, grossiste, PrevenirSms: consentement);
}

internal sealed class SmsEnPanneLot7 : Pharma.Application.Notifications.IEnvoiSms
{
    public Task EnvoyerAsync(string port, string numero, string texte, CancellationToken ct = default) => throw new InvalidOperationException("modem absent");
}

/// <summary>Modem configuré mais port série absent de ce PC (IPresenceModem).</summary>
internal sealed class SmsSansPort : Pharma.Application.Notifications.IEnvoiSms, Pharma.Application.Notifications.IPresenceModem
{
    public int Essais { get; private set; }
    public bool PortPresent(string portSerie) => false;
    public Task EnvoyerAsync(string port, string numero, string texte, CancellationToken ct = default) { Essais++; return Task.CompletedTask; }
}

internal sealed class SubstitutionEnMemoire(bool exactSeulement) : ISubstitution
{
    public Task<ParametreSubstitution> ParametreAsync(CancellationToken ct = default) => Task.FromResult(new ParametreSubstitution(exactSeulement));
    public Task EnregistrerParametreAsync(bool e, long u, CancellationToken ct = default) => Task.CompletedTask;
    public Task<Page<LienListeBlanche>> ListeBlancheAsync(string? r, DemandePage p, CancellationToken ct = default) => throw new NotSupportedException();
    public List<(long, long)> Liens { get; } = [];
    public Task<bool> AjouterListeBlancheAsync(long produitId, long remplacantId, long u, CancellationToken ct = default)
    {
        if (Liens.Contains((produitId, remplacantId))) return Task.FromResult(false);
        Liens.Add((produitId, remplacantId));
        return Task.FromResult(true);
    }
    public Task<bool> RetirerListeBlancheAsync(long produitId, long remplacantId, CancellationToken ct = default) => Task.FromResult(Liens.Remove((produitId, remplacantId)));
    public Task<bool> ProduitExisteAsync(long produitId, CancellationToken ct = default) => Task.FromResult(produitId > 0);
    public Task<Page<ProduitFabrication>> FabricationAsync(string? r, bool? l, DemandePage p, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<bool> ModifierFabricationAsync(long produitId, bool? f, CancellationToken ct = default) => Task.FromResult(true);
}

public class RupturesSubstitutionTests
{
    private static readonly DateOnly Jour = new(2026, 11, 16);

    // ---- Historique des ruptures -------------------------------------------------

    [Theory]
    [InlineData(false, false, TransitionRupture.Ouvrir)]    // devient indisponible : la rupture commence
    [InlineData(true, false, TransitionRupture.Aucune)]     // déjà en rupture : rien
    [InlineData(true, true, TransitionRupture.Fermer)]      // de nouveau disponible : retour en stock
    [InlineData(false, true, TransitionRupture.Aucune)]
    [InlineData(true, null, TransitionRupture.Aucune)]      // disponibilité inconnue : rien ne change
    [InlineData(false, null, TransitionRupture.Aucune)]
    public void Historique_des_ruptures_passages_disponible_indisponible(bool ouverte, bool? disponible, TransitionRupture attendu) =>
        Assert.Equal(attendu, RegleHistoriqueRuptures.Transition(ouverte, disponible));

    // ---- Retour en stock → alerte ---------------------------------------------------

    [Fact]
    public async Task Retour_en_stock_ou_grossiste_disponible_declenche_l_alerte()
    {
        var depot = new DemandesPatientsEnMemoire();
        depot.Demandes.Add(DemandesPatientsEnMemoire.Demande(1, 10, 100, stock: 0, grossiste: false, consentement: true));   // toujours en rupture
        depot.Demandes.Add(DemandesPatientsEnMemoire.Demande(2, 11, 101, stock: 3, grossiste: false, consentement: false));  // stock reçu
        depot.Demandes.Add(DemandesPatientsEnMemoire.Demande(3, 12, 102, stock: 0, grossiste: true, consentement: false));   // grossiste disponible
        depot.ProduitsDus.Add(new ProduitDuEnAttente(7, "Vente de 10 h", 103, "Produit 103", 1, DateTime.UtcNow, 2, false));
        depot.ProduitsDus.Add(new ProduitDuEnAttente(8, "Vente de 11 h", 104, "Produit 104", 1, DateTime.UtcNow, 0, false));

        var alertes = await new ConsulterDemandesPatients(depot).AlertesAsync();

        Assert.Equal([2L, 3L], alertes.Patients.Select(d => d.Id));
        Assert.Equal(103L, Assert.Single(alertes.VentesEnAttente).ProduitId);
        Assert.Equal(3, alertes.Nombre);
    }

    [Fact]
    public async Task Demande_notee_une_seule_fois_par_patient_et_produit_sans_donnee_personnelle_au_journal()
    {
        var depot = new DemandesPatientsEnMemoire();
        depot.Patient(10);
        var journal = new JournalEspion();
        var cas = new DemanderPrevenirPatient(depot, new DroitsFactices("caisse.vendre"), journal);

        var id = await cas.ExecuterAsync(10, 100, 2, 1);
        Assert.Equal(id, await cas.ExecuterAsync(10, 100, 1, 1));
        Assert.Single(depot.Demandes);
        Assert.DoesNotContain(journal.Details.SelectMany(d => d.Values), v => v is string s && s.Contains("Patient"));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(99, 100, 1, 1));   // patient inconnu
    }

    // ---- Prévenir : SMS, puis relais e-mail / appel (décisions du 2026-12-15) -----------

    private static PrevenirPatient Prevenir(DemandesPatientsEnMemoire depot, Pharma.Application.Notifications.IEnvoiSms sms,
        NotificationsEnMemoire? reglages = null, EmailEspion? email = null, JournalEspion? journal = null)
    {
        var pharmacie = new PharmacieEnMemoire();
        pharmacie.EnregistrerAsync(new IdentitePharmacie("Pharmacie El Amel", null, null, null, null, null, "fr")).GetAwaiter().GetResult();
        return new PrevenirPatient(depot, reglages ?? new NotificationsEnMemoire(), sms, pharmacie, new DroitsFactices("caisse.vendre"),
            journal ?? new JournalEspion(), new HorlogeFixe(Jour), email ?? new EmailEspion(), new SecretsFactices());
    }

    private static NotificationsEnMemoire SansModem() => new() { Reglages = new NotificationsEnMemoire().Reglages with { ModemPort = null } };

    private static DemandesPatientsEnMemoire UneDemande(bool sms = false, bool email = false, bool appel = false, string? telephone = "0550000000",
        string? adresse = "patient@exemple.dz")
    {
        var depot = new DemandesPatientsEnMemoire();
        depot.Patient(10, sms, email, appel, telephone, adresse);
        depot.Demandes.Add(DemandesPatientsEnMemoire.Demande(1, 10, 100, stock: 2, grossiste: false, consentement: sms || email, telephone));
        return depot;
    }

    [Fact]
    public async Task Sms_choisi_et_possible_part_sans_donnee_de_sante()
    {
        var depot = UneDemande(sms: true, email: true);
        var sms = new SmsEspion();
        var email = new EmailEspion();

        var r = await Prevenir(depot, sms, email: email).ExecuterAsync(1, "prevenir", 1);

        Assert.Equal(("sms", false), (r.Canal, r.AppelAFaire));
        var (numero, texte) = Assert.Single(sms.Envoyes);
        Assert.Equal("0550000000", numero);
        Assert.Equal("Votre commande est disponible a la pharmacie Pharmacie El Amel.", texte);
        Assert.DoesNotContain("Produit", texte);
        Assert.Empty(email.Envoyes);   // le SMS a suffi : pas de relais
        Assert.Equal((StatutDemandePatient.Prevenu, "sms"), (depot.Demandes[0].Statut, depot.Demandes[0].PrevenuCanal));
    }

    [Fact]
    public async Task Sans_modem_relais_email_et_appel_et_le_vendeur_est_informe()
    {
        var depot = UneDemande(sms: true, email: true, appel: true);
        var email = new EmailEspion();
        var journal = new JournalEspion();

        var r = await Prevenir(depot, new SmsEspion(), SansModem(), email, journal).ExecuterAsync(1, "prevenir", 1);

        Assert.Equal(("email", true), (r.Canal, r.AppelAFaire));
        Assert.Contains("SMS impossible : modem non configuré", r.Message);
        Assert.Contains("e-mail envoyé à patient@exemple.dz", r.Message);
        Assert.Contains("appel à faire au 0550000000", r.Message);
        Assert.Equal(("patient@exemple.dz", "Votre commande est disponible"), Assert.Single(email.Envoyes));
        var d = depot.Demandes[0];
        Assert.Equal((StatutDemandePatient.Prevenu, "email", true), (d.Statut, d.PrevenuCanal, d.AppelAFaire));
        // Ligne : le relais est gardé, sans coordonnée ; journal : canal et motif, jamais de coordonnée
        Assert.Contains("Relais : e-mail envoyé ; appel à faire", d.Relais);
        Assert.DoesNotContain("0550", d.Relais);
        Assert.DoesNotContain(journal.Details.SelectMany(x => x.Values), v => v is string s && (s.Contains("0550") || s.Contains('@')));
    }

    [Fact]
    public async Task Modem_absent_du_pc_relais_appel_seul_demande_a_appeler_puis_appel_fait()
    {
        var depot = UneDemande(sms: true, appel: true);
        var sms = new SmsSansPort();

        var r = await Prevenir(depot, sms).ExecuterAsync(1, "prevenir", 1);

        Assert.Equal(0, sms.Essais);   // port absent : aucun essai
        Assert.Equal((null, true), (r.Canal, r.AppelAFaire));
        Assert.Contains("SMS impossible : modem absent", r.Message);
        Assert.Contains("appel à faire au 0550000000", r.Message);
        Assert.Equal((StatutDemandePatient.EnAttente, true), (depot.Demandes[0].Statut, depot.Demandes[0].AppelAFaire));

        var fait = await Prevenir(depot, sms).ExecuterAsync(1, "appel_fait", 1);
        Assert.Equal("appel", fait.Canal);
        Assert.Equal((StatutDemandePatient.Prevenu, "appel", false), (depot.Demandes[0].Statut, depot.Demandes[0].PrevenuCanal, depot.Demandes[0].AppelAFaire));
        await Assert.ThrowsAsync<RegleMetierException>(() => Prevenir(depot, sms).ExecuterAsync(1, "appel_fait", 1));   // plus d'appel à faire
    }

    [Fact]
    public async Task Relais_montre_tant_que_la_demande_attend_puis_plus_rien_apres_l_appel_fait()
    {
        var depot = UneDemande(sms: true, appel: true);
        var sms = new SmsSansPort();
        await Prevenir(depot, sms).ExecuterAsync(1, "prevenir", 1);
        var d = depot.Demandes[0];
        Assert.Equal("SMS impossible : modem absent. Relais : appel à faire.", RegleDemandesPatients.RelaisAffiche(d.Statut, d.Relais));

        await Prevenir(depot, sms).ExecuterAsync(1, "appel_fait", 1);
        d = depot.Demandes[0];
        Assert.NotNull(d.Relais);   // gardé sur la demande (trace)
        Assert.Null(RegleDemandesPatients.RelaisAffiche(d.Statut, d.Relais));   // la ligne ne montre plus que « Prévenu par appel le … »
        Assert.Null(RegleDemandesPatients.RelaisAffiche(StatutDemandePatient.Servie, "x"));
        Assert.Null(RegleDemandesPatients.RelaisAffiche(StatutDemandePatient.EnAttente, " "));
    }

    [Fact]
    public async Task Sms_en_echec_relais_email_et_erreur_notee()
    {
        var depot = UneDemande(sms: true, email: true);

        var r = await Prevenir(depot, new SmsEnPanneLot7()).ExecuterAsync(1, "prevenir", 1);

        Assert.Equal("email", r.Canal);
        Assert.Contains("SMS en échec (modem absent)", r.Message);
        Assert.Equal("modem absent", depot.ErreurSms);
        Assert.Equal("SMS en échec. Relais : e-mail envoyé.", depot.Demandes[0].Relais);
    }

    [Fact]
    public async Task Sms_non_choisi_relais_par_email_directement()
    {
        var depot = UneDemande(email: true);
        var sms = new SmsEspion();

        var r = await Prevenir(depot, sms).ExecuterAsync(1, "prevenir", 1);

        Assert.Empty(sms.Envoyes);
        Assert.Equal("email", r.Canal);
        Assert.StartsWith("SMS non choisi par le patient. Relais : e-mail envoyé", r.Message);
    }

    [Fact]
    public async Task Ancien_accord_sms_sans_numero_bloque_le_sms_et_personne_n_est_prevenu_sans_relais()
    {
        var depot = UneDemande(sms: true, telephone: null);
        var sms = new SmsEspion();

        var r = await Prevenir(depot, sms).ExecuterAsync(1, "prevenir", 1);

        Assert.Empty(sms.Envoyes);
        Assert.False(r.Traite);
        Assert.Contains("SMS impossible : numéro de mobile manquant", r.Message);
        Assert.Contains("aucun relais choisi", r.Message);
        Assert.Equal(StatutDemandePatient.EnAttente, depot.Demandes[0].Statut);
        Assert.Equal("SMS : numéro de mobile manquant", (await depot.LireAsync(1))!.CoordonneeManquante);
        // Prévenu au comptoir : toujours possible
        Assert.Equal("comptoir", (await Prevenir(depot, sms).ExecuterAsync(1, "comptoir", 1)).Canal);
    }

    [Fact]
    public async Task Email_en_echec_relais_appel()
    {
        var depot = UneDemande(email: true, appel: true);

        var r = await Prevenir(depot, new SmsEspion(), email: new EmailEspion(enPanne: true)).ExecuterAsync(1, "prevenir", 1);

        Assert.Equal((null, true), (r.Canal, r.AppelAFaire));
        Assert.Contains("e-mail en échec", r.Message);
        Assert.Equal("SMS non choisi par le patient. Relais : e-mail en échec ; appel à faire.", depot.Demandes[0].Relais);
    }

    [Fact]
    public async Task Email_sans_serveur_d_envoi_configure_relais_impossible()
    {
        var depot = UneDemande(email: true);
        var sansSmtp = new NotificationsEnMemoire { Reglages = new NotificationsEnMemoire().Reglages with { SmtpServeur = null } };

        var r = await Prevenir(depot, new SmsEspion(), sansSmtp).ExecuterAsync(1, "prevenir", 1);

        Assert.False(r.Traite);
        Assert.Contains("e-mail impossible : serveur d’envoi des e-mails non configuré", r.Message);
    }

    [Fact]
    public void Email_au_patient_meme_texte_que_le_sms_sans_donnee_de_sante()
    {
        Assert.Equal("Votre commande est disponible à la pharmacie El Amel.", RegleDemandesPatients.TexteEmail(" El Amel "));
        Assert.Equal("Votre commande est disponible", RegleDemandesPatients.ObjetEmail);
    }

    // ---- Choix du patient : coordonnée vérifiée au moment du choix --------------------

    private static ChoixPrevenirPatient Choix(DemandesPatientsEnMemoire depot, JournalEspion? journal = null) =>
        new(depot, new DroitsFactices("caisse.vendre"), journal ?? new JournalEspion(), new HorlogeFixe(Jour));

    [Fact]
    public async Task Sms_refuse_sans_mobile_et_rien_n_est_enregistre()
    {
        var depot = new DemandesPatientsEnMemoire();
        depot.Patient(10, telephone: null);

        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => Choix(depot).EnregistrerAsync(10, true, false, true, null, null, 1));
        Assert.Contains("numéro de mobile manquant", ex.Message);
        Assert.Equal("telephone", ex.Champ);
        Assert.False(depot.Choix[10].Sms);
        Assert.False(depot.Choix[10].Appel);   // tout ou rien

        // Fixe : appel accepté, SMS refusé
        var fixe = await Assert.ThrowsAsync<RegleMetierException>(() => Choix(depot).EnregistrerAsync(10, true, false, false, "021 23 45 67", null, 1));
        Assert.Contains("ne peut pas recevoir de SMS", fixe.Message);
        await Choix(depot).EnregistrerAsync(10, false, false, true, "021 23 45 67", null, 1);
        Assert.Equal((true, "021 23 45 67", false), (depot.Choix[10].Appel, depot.Choix[10].Telephone, depot.Choix[10].Accord));
    }

    [Fact]
    public async Task Coordonnee_saisie_sur_place_enregistree_sur_la_fiche_et_accord_date()
    {
        var depot = new DemandesPatientsEnMemoire();
        depot.Patient(10, telephone: null, adresse: null);
        var journal = new JournalEspion();

        await Choix(depot, journal).EnregistrerAsync(10, true, true, false, "0661 23 45 12", "patient@exemple.dz", 1);

        var c = depot.Choix[10];
        Assert.Equal((true, true, true, "0661 23 45 12", "patient@exemple.dz"), (c.Accord, c.Sms, c.Email, c.Telephone, c.AdresseEmail));
        Assert.NotNull(c.Le);
        // Journal : canaux et « coordonnée modifiée » seulement
        Assert.DoesNotContain(journal.Details.SelectMany(x => x.Values), v => v is string s && (s.Contains("0661") || s.Contains('@')));
        Assert.Contains(journal.Details, x => x.TryGetValue("telephone_modifie", out var t) && t is true);

        // Adresse invalide : refusée, rien ne change
        await Assert.ThrowsAsync<RegleMetierException>(() => Choix(depot).EnregistrerAsync(10, true, true, false, null, "pas-une-adresse", 1));
        Assert.Equal("patient@exemple.dz", depot.Choix[10].AdresseEmail);
    }

    [Fact]
    public async Task Ancien_accord_sms_sans_numero_garde_quand_on_ajoute_un_autre_canal()
    {
        var depot = new DemandesPatientsEnMemoire();
        depot.Patient(10, sms: true, telephone: null, adresse: "patient@exemple.dz");

        await Choix(depot).EnregistrerAsync(10, true, true, false, null, null, 1);   // SMS gardé tel quel, e-mail ajouté

        Assert.Equal((true, true), (depot.Choix[10].Sms, depot.Choix[10].Email));
    }

    [Fact]
    public async Task Caissier_sans_droit_achats_note_previent_et_enregistre_le_choix()
    {
        var depot = new DemandesPatientsEnMemoire();
        depot.Patient(10);
        var caissier = new DroitsFactices("caisse.vendre");   // aucun droit achats.*
        var journal = new JournalEspion();

        var id = await new DemanderPrevenirPatient(depot, caissier, journal).ExecuterAsync(10, 100, 1, 1);
        await new ChoixPrevenirPatient(depot, caissier, journal, new HorlogeFixe(Jour)).EnregistrerAsync(10, true, false, false, null, null, 1);
        Assert.Equal("sms", (await Prevenir(depot, new SmsEspion()).ExecuterAsync(id, "prevenir", 1)).Canal);
        await new CloturerDemandePatient(depot, caissier, journal, new HorlogeFixe(Jour)).ExecuterAsync(id, true, 1);

        // Droit achats seul, sans caisse.vendre : refusé
        var acheteur = new DroitsFactices("achats.commander");
        await Assert.ThrowsAnyAsync<Exception>(() => new DemanderPrevenirPatient(depot, acheteur, journal).ExecuterAsync(10, 101, 1, 1));
        await Assert.ThrowsAnyAsync<Exception>(() => new ChoixPrevenirPatient(depot, acheteur, journal, new HorlogeFixe(Jour)).EnregistrerAsync(10, false, false, false, null, null, 1));
    }

    [Fact]
    public async Task Retrait_de_l_accord_bloque_sms_et_email()
    {
        var depot = UneDemande(sms: true, email: true);
        await Choix(depot).EnregistrerAsync(10, false, false, false, null, null, 1);
        var sms = new SmsEspion();
        var email = new EmailEspion();

        var r = await Prevenir(depot, sms, email: email).ExecuterAsync(1, "prevenir", 1);

        Assert.False(r.Traite);
        Assert.Empty(sms.Envoyes);
        Assert.Empty(email.Envoyes);
        Assert.False(depot.Choix[10].Accord);
    }


    private sealed class FormulaireEnMemoire : IFormulaireAccordSmsDepot
    {
        public (bool Recu, DateTime? Le) Recu { get; set; }
        public string? TexteRegle { get; set; }
        public Task<(string Nom, string? Telephone)?> PatientAsync(long patientId, CancellationToken ct = default) =>
            Task.FromResult<(string, string?)?>(patientId == 10 ? ("Patient Fictif", "0550000000") : null);
        public Task<(bool Recu, DateTime? Le)?> RecuAsync(long patientId, CancellationToken ct = default) =>
            Task.FromResult<(bool, DateTime?)?>(patientId == 10 ? Recu : null);
        public Task EnregistrerRecuAsync(long patientId, bool recu, DateTime quandUtc, CancellationToken ct = default) { Recu = (recu, quandUtc); return Task.CompletedTask; }
        public Task<string?> TexteAsync(CancellationToken ct = default) => Task.FromResult(TexteRegle);
        public Task EnregistrerTexteAsync(string? texte, long utilisateurId, CancellationToken ct = default) { TexteRegle = texte; return Task.CompletedTask; }
    }

    private sealed class DocumentsAccordEspion : IDocumentsAccordSms
    {
        public ContenuFormulaireAccordSms? Dernier { get; private set; }
        public byte[] FormulaireAccordSms(ContenuFormulaireAccordSms contenu) { Dernier = contenu; return [1]; }
    }

    [Fact]
    public async Task Formulaire_accord_sms_imprime_recu_note_et_journal_sans_donnee_personnelle()
    {
        var depot = new FormulaireEnMemoire();
        var docs = new DocumentsAccordEspion();
        var journal = new JournalEspion();
        var cas = new FormulaireAccordSmsPatient(depot, docs, new PharmacieEnMemoire(), new DroitsFactices("caisse.vendre"), journal, new HorlogeFixe(Jour));

        var (_, nom) = await cas.ImprimerAsync(10, 1);
        Assert.Equal("accord_sms_10.pdf", nom);
        Assert.Equal(("Patient Fictif", RegleFormulaireAccordSms.TexteParDefaut), (docs.Dernier!.Patient, docs.Dernier.Texte));
        await cas.EnregistrerRecuAsync(10, true, 1);
        var (recu, le) = await cas.LireRecuAsync(10);
        Assert.True(recu);
        Assert.NotNull(le);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ImprimerAsync(99, 1));
        Assert.DoesNotContain(journal.Details.SelectMany(d => d.Values), v => v is string s && (s.Contains("Fictif") || s.Contains("0550")));

        // Texte réglé : réservé au titulaire (admin.parametres) ; vide = texte par défaut
        await Assert.ThrowsAnyAsync<Exception>(() => cas.ModifierTexteAsync("Autre texte", 1));
        var titulaire = new FormulaireAccordSmsPatient(depot, docs, new PharmacieEnMemoire(), new DroitsFactices("admin.parametres"), journal, new HorlogeFixe(Jour));
        await titulaire.ModifierTexteAsync("Autre texte", 1);
        Assert.Equal(("Autre texte", false), await titulaire.TexteAsync());
        await titulaire.ModifierTexteAsync("  ", 1);
        Assert.True((await titulaire.TexteAsync()).ParDefaut);
    }

    [Fact]
    public void Texte_sms_tient_en_un_message() =>
        Assert.True(RegleDemandesPatients.TexteSms(new string('x', 300)).Length <= Pharma.Domain.Notifications.TexteSms.LongueurMax);

    // ---- Substitution ---------------------------------------------------------------------

    private static ProduitResume Resume(long id, int stock) => new(id, "P" + id, "Amoxicilline", "1 g", "cp", 300, stock, ClasseReglementaire.Libre);
    private static ProduitPrixServi Info(long id, int stock, decimal prix, string dosage = "1 g", long dci = 1, bool local = false) =>
        new(id, "P" + id, dci, dosage, "cp", stock, prix, null, local);

    [Fact]
    public void Substitution_exacte_par_defaut_autre_dosage_seulement_si_desactivee()
    {
        var p = Resume(1, 0);
        var autreDosage = new[] { Info(4, 50, 150, dosage: "500 mg") };

        Assert.Null(RechercherAuComptoir.Proposer(p, Info(1, 0, 300), autreDosage).Remplacant);
        var aValider = RechercherAuComptoir.Proposer(p, Info(1, 0, 300), autreDosage, equivalentExactSeulement: false).Remplacant;
        Assert.Equal((4L, false), (aValider!.ProduitId, aValider.Exact));
    }

    [Fact]
    public async Task Lister_alternatives_exactes_seulement_par_defaut()
    {
        var lecture = new AlternativesEnMemoire(new ProduitAlternatif(5, "Autre dosage", 100, 50, Exact: false));
        Assert.Empty(await new ListerAlternatives(lecture).ExecuterAsync(1));
        Assert.Empty(await new ListerAlternatives(lecture, new SubstitutionEnMemoire(true)).ExecuterAsync(1));
        Assert.Single(await new ListerAlternatives(lecture, new SubstitutionEnMemoire(false)).ExecuterAsync(1));
    }

    [Fact]
    public void Liste_blanche_remplacant_autorise_meme_hors_equivalent_exact()
    {
        var p = Resume(1, 0);
        var autreDci = Info(9, 4, 500, dosage: "250 mg", dci: 7);

        var c = RechercherAuComptoir.Proposer(p, Info(1, 0, 300), [], listeBlanche: [autreDci]);

        Assert.Equal(9L, c.Remplacant!.ProduitId);
        Assert.True(c.Remplacant.ListeBlanche);
        Assert.False(c.Remplacant.Exact);
    }

    [Fact]
    public async Task Liste_blanche_refuse_un_produit_pour_lui_meme_et_les_doublons()
    {
        var subst = new SubstitutionEnMemoire(true);
        var cas = new GererListeBlanche(subst, new DroitsFactices("admin.parametres"), new JournalEspion());
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AjouterAsync(3, 3, 1));
        await cas.AjouterAsync(3, 4, 1);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AjouterAsync(3, 4, 1));
        await Assert.ThrowsAnyAsync<Exception>(() => new GererListeBlanche(subst, new DroitsFactices(), new JournalEspion()).AjouterAsync(3, 5, 1));
    }

    [Fact]
    public void Generiques_fabriques_en_Algerie_en_tete()
    {
        var p = Resume(1, 0);
        // 2 : importé moins cher ; 3 : fabriqué en Algérie plus cher → 3 proposé
        var c = RechercherAuComptoir.Proposer(p, Info(1, 0, 300), [Info(2, 10, 200), Info(3, 5, 260, local: true)]);
        Assert.Equal(3L, c.Remplacant!.ProduitId);
        Assert.True(c.Remplacant.FabricationLocale);

        var ordre = RegleSubstitution.Choisir([
            new ProduitAlternatif(2, "Importé", 200, 10), new ProduitAlternatif(3, "Local cher", 260, 5, FabricationLocale: true),
            new ProduitAlternatif(4, "Local", 240, 5, FabricationLocale: true)], equivalentExactSeulement: true);
        Assert.Equal([4L, 3L, 2L], ordre.Select(a => a.ProduitId));
    }
}
