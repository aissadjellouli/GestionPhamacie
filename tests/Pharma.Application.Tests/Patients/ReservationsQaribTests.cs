using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Application.Tests.Patients;

/// <summary>
/// Tracodex Qarib, ticket de préparation et annulation sans encaissement (2026-12-05) : lecture des réservations actives de l'officine (noms du catalogue, fin du code seulement),
/// annulation « le patient n'est pas venu » (statuts du central avec message clair, journal sans donnée du patient ni code), contenu du ticket imprimé (code partiellement masqué,
/// aucune autre donnée de santé). Central, base et droits sont simulés en mémoire.
/// </summary>
public class ReservationsQaribTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000096");
    private const long Vendeuse = 9, SansDroit = 10;
    private const string Reservation = "0b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b11";
    private const string Dossier = "7f1d2c3b-4a59-4e6f-8a90-123456069171";

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc => Maintenant;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(Maintenant);
    }

    private sealed class Droits : IPermissionService
    {
        public List<string> Demandes { get; } = [];
        public Task<bool> APermissionAsync(long u, string permission, CancellationToken ct = default) { Demandes.Add(permission); return Task.FromResult(u != SansDroit); }
        public Task<IReadOnlyList<string>> ListerAsync(long u, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<decimal> RemiseMaxAsync(long u, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<bool> EstTitulaireAsync(long u, CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class Certificat : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => new("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'));
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    private sealed class Classes : IClasseProduitsQarib
    {
        public Dictionary<long, ClasseProduitQarib> Produits { get; } = new() { [1] = new(1, "DOLIPRANE 1000 mg", "libre", false), [2] = new(2, "AMOXICILLINE 500 mg", "libre", false) };
        public Task<IReadOnlyList<ClasseProduitQarib>> LireAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ClasseProduitQarib>>(ids.Where(Produits.ContainsKey).Select(i => Produits[i]).ToList());
    }

    private sealed class JournalEspion : IJournal
    {
        public List<(string Action, IReadOnlyDictionary<string, object?> Details)> Entrees { get; } = [];
        public Task EcrireAsync(long u, string action, string? table, long? id, IReadOnlyDictionary<string, object?> details, string? droit, CancellationToken ct = default)
        {
            Entrees.Add((action, details));
            return Task.CompletedTask;
        }
    }

    private sealed class Central : IClientQaribReservations
    {
        public Exception? Panne { get; set; }
        public List<ReservationCentrale> Reservations { get; set; } =
        [
            new(Reservation, Dossier, "principale", "Karim", "AB12", Maintenant.AddHours(20), [new(2, 2, 1, 480.00m), new(1, 1, 2, 250.00m)]),
            new("5c1c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b22", "aaaaaaaa-4a59-4e6f-8a90-123456000002", "complement", "Salima", "ZZ99", Maintenant.AddHours(30), [new(1, 1, 1, 100m)]),
        ];
        public ResultatAnnulationCentral Reponse { get; set; } = new("ok", "annule", "aucune");
        public List<string?> Lectures { get; } = [];
        public List<(string Reservation, long Employe)> Annulations { get; } = [];

        public Task<IReadOnlyList<ReservationCentrale>> ReservationsAsync(string adresse, string? dossierId, CancellationToken ct = default)
        {
            if (Panne is not null) throw Panne;
            Lectures.Add(dossierId);
            return Task.FromResult<IReadOnlyList<ReservationCentrale>>(Reservations.Where(r => dossierId is null || r.DossierId == dossierId).ToList());
        }

        public Task<ResultatAnnulationCentral> AnnulerReservationAsync(string adresse, string reservationId, long employeId, CancellationToken ct = default)
        {
            if (Panne is not null) throw Panne;
            Annulations.Add((reservationId, employeId));
            return Task.FromResult(Reponse);
        }
    }

    private sealed class Monde
    {
        public Central Central { get; } = new();
        public Classes Classes { get; } = new();
        public JournalEspion Journal { get; } = new();
        public Droits Droits { get; } = new();
        private readonly Certificat certificat = new();
        private readonly Horloge horloge = new();
        public IEnvoiSyncDepot Sync { get; }
        public Monde(bool synchro = true)
        {
            var s = System.Reflection.DispatchProxy.Create<IEnvoiSyncDepot, ReseauxDuPosteTests.DepotParametres>();
            ((ReseauxDuPosteTests.DepotParametres)(object)s).Parametres = new ParametresEnvoiSync(synchro, Officine, 1, ContratSync.VersionV1, 0, 0,
                "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
            Sync = s;
        }
        public ListerReservationsQarib Lister() => new(Classes, Sync, certificat, Central, Droits, horloge);
        public AnnulerReservationQarib Annuler() => new(Sync, certificat, Central, Droits, horloge, Journal);
    }

    // ---------------------------------------------------------------- Lecture

    [Fact]
    public async Task Les_reservations_d_un_dossier_portent_les_noms_du_catalogue_et_la_fin_du_code()
    {
        var m = new Monde();
        var r = await m.Lister().ExecuterAsync(Dossier, null, Vendeuse);
        Assert.Equal(ResultatReservationsQarib.Ok, r.Statut);
        var res = Assert.Single(r.Reservations);
        Assert.Equal((Reservation, Dossier, "principale", "Karim", "AB12"), (res.ReservationId, res.DossierId, res.Role, res.Prenom, res.CodeFin));
        Assert.Equal(["DOLIPRANE 1000 mg", "AMOXICILLINE 500 mg"], res.Lignes.OrderBy(l => l.Ligne == 1 ? 0 : 1).Select(l => l.Nom));
        Assert.Equal([1, 2], res.Lignes.Select(l => l.Ligne));   // dans l'ordre des lignes
        Assert.Equal(Dossier, m.Central.Lectures.Single());
        Assert.Contains(Permissions.PatientsRetirer, m.Droits.Demandes);
    }

    [Fact]
    public async Task Sans_dossier_toutes_les_reservations_sont_lues_et_le_role_filtre()
    {
        var m = new Monde();
        var toutes = await m.Lister().ExecuterAsync(null, null, Vendeuse);
        Assert.Equal(2, toutes.Reservations.Count);
        var complements = await m.Lister().ExecuterAsync(null, "complement", Vendeuse);
        Assert.Equal("Salima", Assert.Single(complements.Reservations).Prenom);
        Assert.Null((await m.Lister().ExecuterAsync(null, "autre", Vendeuse)).Reservations.FirstOrDefault());
        Assert.Equal(ResultatReservationsQarib.Format, (await m.Lister().ExecuterAsync(null, "autre", Vendeuse)).Statut);
    }

    [Fact]
    public async Task Un_produit_retire_du_catalogue_n_invente_pas_de_nom_et_une_fin_de_code_invalide_est_ignoree()
    {
        var m = new Monde();
        m.Central.Reservations = [new(Reservation, Dossier, "principale", "Karim", "ab1I", Maintenant.AddHours(2), [new(1, 99, 1, 100m)])];
        var res = Assert.Single((await m.Lister().ExecuterAsync(Dossier, null, Vendeuse)).Reservations);
        Assert.Equal(ResultatReservationsQarib.TexteProduitInconnu, res.Lignes.Single().Nom);
        Assert.Null(res.CodeFin);   // minuscules, I : jamais dans l'alphabet des codes
        Assert.Null(ListerReservationsQarib.CodeFinValide("AB1"));
        Assert.Null(ListerReservationsQarib.CodeFinValide("ABCDE"));
        Assert.Null(ListerReservationsQarib.CodeFinValide("AB1U"));
        Assert.Equal("0Z9K", ListerReservationsQarib.CodeFinValide("0Z9K"));
    }

    [Fact]
    public async Task Sans_le_droit_de_retrait_rien_n_est_lu_ni_annule()
    {
        var m = new Monde();
        await Assert.ThrowsAnyAsync<Exception>(() => m.Lister().ExecuterAsync(Dossier, null, SansDroit));
        await Assert.ThrowsAnyAsync<Exception>(() => m.Annuler().ExecuterAsync(Reservation, SansDroit));
        Assert.Empty(m.Central.Lectures);
        Assert.Empty(m.Central.Annulations);
        Assert.Empty(m.Journal.Entrees);
    }

    [Fact]
    public async Task Un_identifiant_de_dossier_mal_forme_n_est_jamais_envoye_au_central()
    {
        var m = new Monde();
        var r = await m.Lister().ExecuterAsync("../x", null, Vendeuse);
        Assert.Equal(ResultatReservationsQarib.Format, r.Statut);
        Assert.Empty(m.Central.Lectures);
    }

    [Fact]
    public async Task Central_injoignable_ou_synchronisation_inactive_se_disent_en_clair()
    {
        var m = new Monde();
        m.Central.Panne = new HttpRequestException("pas de réseau");
        var r = await m.Lister().ExecuterAsync(Dossier, null, Vendeuse);
        Assert.Equal(ResultatReservationsQarib.CentralIndisponible, r.Statut);
        Assert.False(string.IsNullOrWhiteSpace(r.Message));
        Assert.Empty(r.Reservations);
        var sans = new Monde(synchro: false);
        var s = await sans.Lister().ExecuterAsync(Dossier, null, Vendeuse);
        Assert.Equal(ResultatReservationsQarib.CentralIndisponible, s.Statut);
        Assert.Equal(CentralVitrine.MessageNonActivee, s.Message);
    }

    // ---------------------------------------------------------------- Annulation sans encaissement

    [Fact]
    public async Task L_annulation_envoie_la_reservation_et_l_employe_et_journalise_sans_donnee_du_patient()
    {
        var m = new Monde();
        m.Central.Reponse = new("ok", "annule", "rappel");
        var r = await m.Annuler().ExecuterAsync(Reservation, Vendeuse);
        Assert.Equal((ResultatAnnulationReservationQarib.Ok, "rappel", null), (r.Statut, r.Suite, r.Message));
        Assert.Equal((Reservation, Vendeuse), m.Central.Annulations.Single());
        var (action, details) = Assert.Single(m.Journal.Entrees);
        Assert.Equal(AnnulerReservationQarib.Action, action);
        Assert.Equal(Reservation, details["reservation"]);
        Assert.Equal("rappel", details["suite"]);
        Assert.DoesNotContain(details.Values, v => v is string s && (s.Contains("Karim") || s.Contains("AB12") || s.Contains("DOLIPRANE")));
        Assert.Equal(2, details.Count);   // réservation et suite : rien d'autre
    }

    [Theory]
    [InlineData("suspension", "suspension")]
    [InlineData("aucune", "aucune")]
    [InlineData("n_importe_quoi", "aucune")]
    [InlineData(null, "aucune")]
    public async Task La_suite_du_compteur_est_bornee_aux_trois_valeurs_connues(string? suiteCentrale, string attendue)
    {
        var m = new Monde();
        m.Central.Reponse = new("ok", "annule", suiteCentrale);
        Assert.Equal(attendue, (await m.Annuler().ExecuterAsync(Reservation, Vendeuse)).Suite);
    }

    [Theory]
    [InlineData("inconnu", ResultatAnnulationReservationQarib.Inconnu)]
    [InlineData("deja_retiree", ResultatAnnulationReservationQarib.DejaRetiree)]
    [InlineData("annulee", ResultatAnnulationReservationQarib.Annulee)]
    [InlineData("expiree", ResultatAnnulationReservationQarib.Expiree)]
    [InlineData("format", ResultatAnnulationReservationQarib.Format)]
    [InlineData("quelque_chose", ResultatAnnulationReservationQarib.Format)]
    public async Task Les_refus_du_central_ont_un_statut_stable_un_message_clair_et_aucun_journal(string statutCentral, string attendu)
    {
        var m = new Monde();
        m.Central.Reponse = new(statutCentral, null, null);
        var r = await m.Annuler().ExecuterAsync(Reservation, Vendeuse);
        Assert.Equal(attendu, r.Statut);
        Assert.False(string.IsNullOrWhiteSpace(r.Message));
        Assert.Null(r.Suite);
        Assert.Empty(m.Journal.Entrees);
    }

    [Fact]
    public async Task Une_reservation_mal_formee_n_est_jamais_envoyee_et_un_central_injoignable_ne_change_rien()
    {
        var m = new Monde();
        Assert.Equal(ResultatAnnulationReservationQarib.Format, (await m.Annuler().ExecuterAsync("pas-un-guid", Vendeuse)).Statut);
        Assert.Empty(m.Central.Annulations);
        m.Central.Panne = new HttpRequestException("pas de réseau");
        var r = await m.Annuler().ExecuterAsync(Reservation, Vendeuse);
        Assert.Equal(ResultatAnnulationReservationQarib.CentralIndisponible, r.Statut);
        Assert.Empty(m.Journal.Entrees);   // rien n'a été annulé : rien n'est journalisé
    }

    // ---------------------------------------------------------------- Ticket de préparation

    private static TicketPreparationQarib Ticket(string? fin = "AB12") => new("Pharmacie Essai", "Karim", TicketPreparationQarib.NumeroCourt(Dossier), fin, new DateTime(2026, 12, 6, 18, 30, 0),
        [new LigneTicketPreparationQarib("DOLIPRANE 1000 mg", 2, 250.00m), new LigneTicketPreparationQarib("AMOXICILLINE 500 mg", 1, 480.50m)]);

    [Fact]
    public void Le_ticket_porte_le_titre_le_prenom_le_dossier_la_fin_du_code_les_lignes_et_la_limite()
    {
        var t = Ticket().Textes();
        Assert.Equal("Tracodex Qarib · À retirer", t[0]);
        Assert.Equal("Pharmacie Essai", t[1]);
        Assert.Contains("Patient : Karim", t);
        Assert.Contains("Dossier n° 069171", t);
        Assert.Contains("Code : **** AB12", t);
        Assert.Contains("DOLIPRANE 1000 mg", t);
        Assert.Contains("  2 × 250,00 DA = 500,00 DA", t.Select(l => l.Replace(' ', ' ').Replace(' ', ' ')));
        Assert.Contains("Total annoncé : 980,50 DA", t.Select(l => l.Replace(' ', ' ').Replace(' ', ' ')));
        Assert.Contains("À retirer avant le 06/12/2026 18:30", t);
    }

    [Fact]
    public void Le_ticket_ne_montre_jamais_le_code_entier_ni_une_autre_donnee_de_sante()
    {
        var texte = string.Join("\n", Ticket().Textes());
        Assert.DoesNotContain("médecin", texte, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("photo", texte, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ordonnance", texte, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("téléphone", texte, StringComparison.OrdinalIgnoreCase);
        // Seuls les 4 derniers caractères du code existent au poste : le masque ne peut pas en montrer plus
        Assert.Equal("Code : **** AB12", Ticket().CodeMasque);
        Assert.Equal(8, ("****" + "AB12").Length);   // le code entier fait 8 caractères : 4 masqués et 4 lus
        Assert.Equal(TicketPreparationQarib.TexteCodeAbsent, Ticket(null).CodeMasque);
        Assert.Equal(TicketPreparationQarib.TexteCodeAbsent, Ticket("AB1").CodeMasque);
        Assert.DoesNotContain("AB12", string.Join("\n", Ticket(null).Textes()));
    }

    [Fact]
    public void Le_numero_de_dossier_du_ticket_est_celui_de_l_ecran_de_l_ordonnance()
    {
        Assert.Equal("069171", TicketPreparationQarib.NumeroCourt(Dossier));
        Assert.Equal("ABC", TicketPreparationQarib.NumeroCourt("abc"));
        Assert.Equal(TicketPreparationQarib.NumeroCourt(Dossier), Pharma.Desktop.Services.RegleQaribPoste.NumeroCourt(Dossier));
    }

    [Fact]
    public void Un_prenom_absent_n_imprime_pas_de_prenom_vide()
    {
        var t = new TicketPreparationQarib("Pharmacie", null, "069171", "AB12", new DateTime(2026, 12, 6, 8, 0, 0), []).Textes();
        Assert.Contains("Patient", t);
        Assert.DoesNotContain(t, l => l.StartsWith("Patient :", StringComparison.Ordinal));
        Assert.Equal(0m, new TicketPreparationQarib("P", null, "1", null, DateTime.Now, []).Total);
    }
}
