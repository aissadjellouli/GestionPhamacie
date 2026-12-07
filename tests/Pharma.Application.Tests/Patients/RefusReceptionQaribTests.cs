using System.Reflection;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Patients.Qarib;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Shared;

namespace Pharma.Application.Tests.Patients;

/// <summary>
/// Refus d'une ordonnance Tracodex Qarib à la réception sans ouvrir la photo (scripts central 099 et officine 216, « go C » du 2026-12-05) :
/// raison obligatoire, droit de juger, photo déjà ouverte refusée, central injoignable sans écriture, journal, et alerte au titulaire au
/// franchissement des seuils par employé (une fois par période).
/// </summary>
public class RefusReceptionQaribTests
{
    private const long Pharmacien = 7, Vendeur = 9;
    private const string Dossier = "D-001";

    // ---------------------------------------------------------------- Faux (proxys : seules les méthodes utiles répondent)

    public class Proxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Reponse { get; set; } = (m, _) => throw new NotSupportedException(m.Name);
        protected override object? Invoke(MethodInfo? m, object?[]? args) => Reponse(m!, args);
        public static T Creer<T>(Func<MethodInfo, object?[]?, object?> reponse) where T : class
        {
            var p = DispatchProxy.Create<T, Proxy>();
            ((Proxy)(object)p).Reponse = reponse;
            return p;
        }
    }

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc => new(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => new(2026, 12, 5);
    }

    private sealed class Droits : IPermissionService
    {
        public Task<bool> APermissionAsync(long u, string permission, CancellationToken ct = default) => Task.FromResult(u != Vendeur);
        public Task<IReadOnlyList<string>> ListerAsync(long u, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<decimal> RemiseMaxAsync(long u, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<bool> EstTitulaireAsync(long u, CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class Certificat : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => new("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'));
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public System.Security.Cryptography.X509Certificates.X509Certificate2? CertificatClient() => null;
        public System.Security.Cryptography.X509Certificates.X509Certificate2? Autorite() => null;
    }

    private sealed class Central : IClientQaribRefus
    {
        public string Statut { get; set; } = "ok";
        public bool Panne { get; set; }
        public Exception? Erreur { get; set; }
        public List<(string Dossier, string Motif, long Employe)> Appels { get; } = [];
        public Task<string> DeclinerAsync(string adresse, string dossierId, string motif, long employeId, CancellationToken ct = default)
        {
            // Panne : connexion impossible, le central n'a certainement rien reçu ; Erreur : toute autre panne (délai dépassé…)
            if (Erreur is not null) throw Erreur;
            if (Panne) throw new HttpRequestException(HttpRequestError.ConnectionError, "central injoignable");
            Appels.Add((dossierId, motif, employeId));
            return Task.FromResult(Statut);
        }
    }

    private sealed class Refus : IRefusReceptionQaribDepot
    {
        public List<(string Dossier, long Employe, string Motif, string? Commentaire)> Lignes { get; } = [];
        public List<string> JournalTransaction { get; } = [];
        public bool Panne { get; set; }
        public int AvantJour { get; set; }
        public int AvantSemaine { get; set; }
        public bool PhotoNonEffacee { get; set; }
        public Task<(string Employe, int Jour, int Semaine, bool Effacee)> EnregistrerAsync(string dossierId, long u, string? poste, string motif, string? commentaire, JournalDansTransaction journal, CancellationToken ct = default)
        {
            if (Panne) throw new InvalidOperationException("base indisponible");
            Lignes.Add((dossierId, u, motif, commentaire));
            JournalTransaction.Add(journal.Action);
            return Task.FromResult(("Pharmacien Essai", AvantJour + Lignes.Count, AvantSemaine + Lignes.Count, !PhotoNonEffacee));
        }
        public bool PriseParUnAutre { get; set; }
        public List<string> Rendues { get; } = [];
        public List<(string Dossier, long Employe, string Motif, string? Commentaire, string? Poste)> Retenues { get; } = [];
        public Task<bool> RetenirPourRefusAsync(string dossierId, long u, string motif, string? commentaire, string? poste, CancellationToken ct = default)
        {
            if (PriseParUnAutre) return Task.FromResult(false);
            Retenues.Add((dossierId, u, motif, commentaire, poste));
            return Task.FromResult(true);
        }
        public Task<RefusConfirmeQarib?> ConfirmerRetenuAsync(string dossierId, Func<string, string?, JournalDansTransaction> journal, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task RendreApresRefusAsync(string dossierId, long u, CancellationToken ct = default) { Rendues.Add(dossierId); return Task.CompletedTask; }
        public Task<(string Employe, int Jour, int Semaine)> CompterAsync(long u, CancellationToken ct = default) =>
            Task.FromResult(("Pharmacien Essai", AvantJour + Lignes.Count, AvantSemaine + Lignes.Count));
        public Task<IReadOnlyList<SuiviRefusQarib>> SuiviAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SuiviRefusQarib>>([]);
        public Task<Page<RefusReceptionQarib>> ListerAsync(DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<RefusReceptionQarib>([], 0, page.Page, page.Taille));
    }

    private sealed class Journal : IJournal
    {
        public List<string> Actions { get; } = [];
        public Task EcrireAsync(long u, string action, string? table, long? id, IReadOnlyDictionary<string, object?> details, string? droit, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }

    private sealed class Alertes : IAlertesTitulaire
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

    private sealed class Monde
    {
        public string Etat { get; set; } = RegleQarib.EtatAJuger;
        public bool Synchro { get; set; } = true;
        public DateTime? PriseJusqua { get; set; }
        public Central Central { get; } = new();
        public Refus Refus { get; } = new();
        public Journal Journal { get; } = new();
        public Alertes Alertes { get; } = new();
        public List<string> Signaux { get; } = [];
        public List<string> Accuses { get; } = [];
        public ParametresCaisse Parametres { get; set; } = new(false, 0, 0, 0) { SeuilRefusQaribJour = 2, SeuilRefusQaribSemaine = 5 };

        public DeclinerDemandeQarib Cas()
        {
            var depot = Proxy.Creer<IQaribDepot>((m, a) => m.Name == nameof(IQaribDepot.LireAsync)
                ? Task.FromResult<DemandeQarib?>(new DemandeQarib(Dossier, 1, "Patient 4F2A", "Fatima", Etat, DateTime.UtcNow, null, DateTime.UtcNow.AddDays(2),
                    PriseJusqua is null ? null : "Collègue", PriseJusqua, null, null))
                : throw new NotSupportedException(m.Name));
            var sync = Proxy.Creer<IEnvoiSyncDepot>((m, a) => m.Name == nameof(IEnvoiSyncDepot.ParametresAsync)
                ? Task.FromResult(new ParametresEnvoiSync(Synchro, Guid.NewGuid(), 1, ContratSync.VersionV1, 0, 0, "https://central.exemple:5090",
                    DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0))
                : throw new NotSupportedException(m.Name));
            var sessions = Proxy.Creer<ISessionsCaisse>((m, a) => m.Name == nameof(ISessionsCaisse.ParametresAsync) ? Task.FromResult(Parametres) : throw new NotSupportedException(m.Name));
            var signaux = Proxy.Creer<ISignauxCaisse>((m, a) => { Signaux.Add((string)a![0]!); return null; });
            var central = Proxy.Creer<IClientQaribCentral>((m, a) => { Accuses.Add((string)a![1]!); return Task.FromResult("ok"); });
            return new DeclinerDemandeQarib(depot, Refus, Central, central, sync, new Certificat(), sessions, new Droits(), new Horloge(), Journal, Alertes, signaux);
        }
    }

    // ---------------------------------------------------------------- Règle

    [Theory]
    [InlineData(null, null)]
    [InlineData("inconnu", null)]
    [InlineData("autre", null)]
    [InlineData("autre", "  ")]
    [InlineData("surcharge", "<b>x</b>")]
    [InlineData("surcharge", "ab")]
    public void La_raison_est_obligatoire_et_controlee(string? motif, string? commentaire) =>
        Assert.Throws<RegleMetierException>(() => RegleRefusQarib.Verifier(motif, commentaire));

    [Fact]
    public void Un_motif_de_la_liste_suffit_sauf_autre()
    {
        Assert.Equal(("surcharge", null), RegleRefusQarib.Verifier("surcharge", " "));
        Assert.Equal(("autre", "Rupture du logiciel"), RegleRefusQarib.Verifier("autre", "  Rupture du logiciel "));
    }

    [Theory]
    [InlineData(2, 2, false)]
    [InlineData(3, 2, true)]
    [InlineData(4, 2, false)]
    [InlineData(1, 0, false)]
    public void L_alerte_part_une_seule_fois_au_franchissement(int nombre, int seuil, bool attendu) =>
        Assert.Equal(attendu, RegleRefusQarib.Franchit(nombre, seuil));

    // ---------------------------------------------------------------- Cas

    [Fact]
    public async Task Le_refus_passe_au_central_puis_est_enregistre_journalise_et_signale()
    {
        var m = new Monde();
        var r = await m.Cas().ExecuterAsync(Dossier, "pas_de_pharmacien", null, Pharmacien, "POSTE1");
        Assert.Equal(ResultatRefusQarib.Ok, r.Statut);
        Assert.Equal((Dossier, "pas_de_pharmacien", Pharmacien), Assert.Single(m.Central.Appels));
        Assert.Equal((Dossier, Pharmacien, "pas_de_pharmacien", (string?)null), Assert.Single(m.Refus.Lignes));
        // Script 221 : raison et poste gardés avec la retenue, avant l'appel au central
        Assert.Equal((Dossier, Pharmacien, "pas_de_pharmacien", (string?)null, (string?)"POSTE1"), Assert.Single(m.Refus.Retenues));
        Assert.Equal(DeclinerDemandeQarib.Action, Assert.Single(m.Refus.JournalTransaction));
        Assert.Empty(m.Journal.Actions);
        Assert.Equal(Dossier, Assert.Single(m.Accuses));
        Assert.Contains("qarib_file", m.Signaux);
        Assert.Empty(m.Alertes.Refus);
    }

    [Fact]
    public async Task Ordonnance_prise_par_un_collegue_le_central_n_est_pas_appele()
    {
        var m = new Monde();
        m.Refus.PriseParUnAutre = true;
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, null));
        Assert.Equal(DeclinerDemandeQarib.MessageOuverte, e.Message);
        Assert.Empty(m.Central.Appels);
        Assert.Empty(m.Refus.Lignes);
    }

    [Fact]
    public async Task Ordonnance_retenue_par_un_collegue_qui_decline_message_propre()
    {
        var m = new Monde { PriseJusqua = new DateTime(2026, 12, 5, 10, 1, 0, DateTimeKind.Utc) };
        m.Refus.PriseParUnAutre = true;
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, null));
        Assert.Equal("Un collègue est en train de décliner cette ordonnance.", e.Message);
        Assert.Empty(m.Central.Appels);
    }

    [Fact]
    public async Task Photo_non_effacee_par_le_refus_aucun_accuse_d_effacement_au_central()
    {
        var m = new Monde();
        m.Refus.PhotoNonEffacee = true;
        var r = await m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, null);
        Assert.Equal(ResultatRefusQarib.Ok, r.Statut);
        Assert.Empty(m.Accuses);
    }

    [Fact]
    public async Task Refus_accepte_l_ordonnance_retenue_n_est_pas_rendue()
    {
        var m = new Monde();
        await m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, null);
        Assert.Empty(m.Refus.Rendues);
    }

    [Fact]
    public async Task Echec_local_apres_le_central_message_clair_et_anomalie_journalisee()
    {
        var m = new Monde();
        m.Refus.Panne = true;
        var r = await m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, null);
        Assert.Equal(ResultatRefusQarib.NonEnregistre, r.Statut);
        Assert.Equal(DeclinerDemandeQarib.MessageNonEnregistre, r.Message);
        Assert.Equal(DeclinerDemandeQarib.ActionNonEnregistre, Assert.Single(m.Journal.Actions));
        Assert.Empty(m.Accuses);
        Assert.Empty(m.Alertes.Refus);
        // Script 221 : la retenue garde la raison et n'est pas rendue, la relève enregistrera le refus à l'ordre d'effacement du central
        Assert.Equal((Dossier, Pharmacien, "surcharge", (string?)null, (string?)null), Assert.Single(m.Refus.Retenues));
        Assert.Empty(m.Refus.Rendues);
    }

    [Fact]
    public async Task Le_commentaire_d_un_refus_autre_est_garde_avec_la_retenue()
    {
        var m = new Monde();
        await m.Cas().ExecuterAsync(Dossier, "autre", "  Panne de courant ", Pharmacien, "POSTE2");
        Assert.Equal((Dossier, Pharmacien, "autre", (string?)"Panne de courant", (string?)"POSTE2"), Assert.Single(m.Refus.Retenues));
    }

    [Fact]
    public async Task Sans_droit_de_juger_rien_ne_part()
    {
        var m = new Monde();
        await Assert.ThrowsAnyAsync<Exception>(() => m.Cas().ExecuterAsync(Dossier, "surcharge", null, Vendeur, null));
        Assert.Empty(m.Central.Appels);
        Assert.Empty(m.Refus.Lignes);
    }

    [Fact]
    public async Task Une_photo_deja_ouverte_ne_se_decline_plus()
    {
        var m = new Monde { Etat = RegleQarib.EtatPrise };
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, null));
        Assert.Equal(DeclinerDemandeQarib.MessageOuverte, e.Message);
        Assert.Empty(m.Central.Appels);
    }

    [Fact]
    public async Task Le_central_qui_voit_la_photo_ouverte_l_emporte()
    {
        var m = new Monde();
        m.Central.Statut = "ouverte";
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, null));
        Assert.Equal(DeclinerDemandeQarib.MessageOuverte, e.Message);
        Assert.Empty(m.Refus.Lignes);
    }

    [Fact]
    public async Task Central_injoignable_message_clair_et_aucune_ecriture()
    {
        var m = new Monde();
        m.Central.Panne = true;
        var r = await m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, null);
        Assert.Equal(ResultatRefusQarib.CentralIndisponible, r.Statut);
        Assert.False(string.IsNullOrWhiteSpace(r.Message));
        Assert.Empty(m.Refus.Lignes);
        Assert.Empty(m.Journal.Actions);
        Assert.Empty(m.Accuses);
    }

    [Fact]
    public async Task Central_en_panne_l_ordonnance_retenue_est_rendue_aux_collegues()
    {
        var m = new Monde();
        m.Central.Panne = true;
        await m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, null);
        Assert.Equal(Dossier, Assert.Single(m.Refus.Rendues));
    }

    [Fact]
    public async Task Central_sans_reponse_la_retenue_et_sa_raison_sont_gardees_et_le_message_le_dit()
    {
        // Délai dépassé, erreur 503, connexion coupée en cours de réponse : le central a peut-être enregistré le refus
        foreach (var erreur in new Exception[] { new TaskCanceledException(), new ServeurCentralException("panne", 503),
                     new HttpRequestException(HttpRequestError.ResponseEnded) })
        {
            var m = new Monde();
            m.Central.Erreur = erreur;
            var r = await m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, "POSTE1");
            Assert.Equal(ResultatRefusQarib.CentralIndisponible, r.Statut);
            Assert.Equal(DeclinerDemandeQarib.MessageReponseIncertaine, r.Message);
            Assert.Empty(m.Refus.Rendues);
            Assert.Equal((Dossier, Pharmacien, "surcharge", (string?)null, (string?)"POSTE1"), Assert.Single(m.Refus.Retenues));
            Assert.Empty(m.Refus.Lignes);   // rien n'est compté tant que l'ordre d'effacement n'est pas arrivé
            Assert.Empty(m.Journal.Actions);
        }
    }

    [Theory]
    [InlineData("ouverte")]
    [InlineData("inconnu")]
    public async Task Refus_non_accepte_par_le_central_l_ordonnance_retenue_est_rendue(string statut)
    {
        var m = new Monde();
        m.Central.Statut = statut;
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Cas().ExecuterAsync(Dossier, "surcharge", null, Pharmacien, null));
        Assert.Equal(Dossier, Assert.Single(m.Refus.Rendues));
        Assert.Empty(m.Refus.Lignes);
    }

    [Fact]
    public async Task Le_troisieme_refus_du_jour_alerte_le_titulaire()
    {
        var m = new Monde();
        m.Refus.AvantJour = 2;
        m.Refus.AvantSemaine = 2;
        await m.Cas().ExecuterAsync(Dossier, "fermeture", null, Pharmacien, null);
        var a = Assert.Single(m.Alertes.Refus);
        Assert.Equal(("Pharmacien Essai", 3, 2), (a.Employe, a.Refus, a.Seuil));
    }

    [Fact]
    public async Task Le_sixieme_refus_de_la_semaine_alerte_le_titulaire()
    {
        var m = new Monde();
        m.Refus.AvantJour = 0;
        m.Refus.AvantSemaine = 5;
        await m.Cas().ExecuterAsync(Dossier, "fermeture", null, Pharmacien, null);
        var a = Assert.Single(m.Alertes.Refus);
        Assert.Equal((6, 5, "7 derniers jours"), (a.Refus, a.Seuil, a.Periode));
    }

    [Fact]
    public async Task Seuils_a_zero_aucune_alerte()
    {
        var m = new Monde { Parametres = new ParametresCaisse(false, 0, 0, 0) { SeuilRefusQaribJour = 0, SeuilRefusQaribSemaine = 0 } };
        m.Refus.AvantJour = 10;
        m.Refus.AvantSemaine = 10;
        await m.Cas().ExecuterAsync(Dossier, "fermeture", null, Pharmacien, null);
        Assert.Empty(m.Alertes.Refus);
    }
}

/// <summary>Point A de la revue : la mise de côté n'est rendue que si le central n'a certainement pas reçu le jugement.</summary>
public sealed class JugementNonRecuTests
{
    [Fact]
    public void Refus_du_central_ou_connexion_impossible_le_jugement_n_est_pas_recu()
    {
        Assert.True(JugerDemandeQarib.JugementCertainementNonRecu(new ServeurCentralException("refus", 409)));
        Assert.True(JugerDemandeQarib.JugementCertainementNonRecu(new System.Net.Http.HttpRequestException(System.Net.Http.HttpRequestError.ConnectionError)));
    }

    [Fact]
    public void Delai_depasse_ou_erreur_du_central_la_reception_est_incertaine()
    {
        Assert.False(JugerDemandeQarib.JugementCertainementNonRecu(new TaskCanceledException()));
        Assert.False(JugerDemandeQarib.JugementCertainementNonRecu(new ServeurCentralException("panne", 503)));
        Assert.False(JugerDemandeQarib.JugementCertainementNonRecu(new System.Net.Http.HttpRequestException(System.Net.Http.HttpRequestError.ResponseEnded)));
    }
}
