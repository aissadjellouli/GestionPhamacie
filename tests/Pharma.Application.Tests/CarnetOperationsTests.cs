using Pharma.Application.Commun;
using Pharma.Application.Notifications;

namespace Pharma.Application.Tests;

/// <summary>Carnet des opérations (loi 25-11, script 252) : motif de l'écran, trace sans doublon, vérification de la chaîne.</summary>
public class CarnetOperationsTests
{
    private sealed class JournalMotifs : IJournal
    {
        public List<(string Action, long? Id, string? Motif, IReadOnlyDictionary<string, object?> Details)> Ecrits { get; } = [];
        public bool Echouer { get; set; }

        public Task EcrireAsync(long u, string action, string? t, long? id, IReadOnlyDictionary<string, object?> d, string? p, CancellationToken ct = default) =>
            EcrireAvecMotifAsync(u, action, t, id, d, p, null, ct);

        public Task EcrireAvecMotifAsync(long u, string action, string? t, long? id, IReadOnlyDictionary<string, object?> d, string? p, string? motif,
            CancellationToken ct = default)
        {
            if (Echouer) throw new InvalidOperationException("base indisponible");
            Ecrits.Add((action, id, motif, d));
            return Task.CompletedTask;
        }

        public Task EcrireSansUtilisateurAsync(string action, string? t, long? id, IReadOnlyDictionary<string, object?> d, CancellationToken ct = default)
        {
            Ecrits.Add((action, id, null, d));
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData("caisse", "caisse", MotifsCarnet.Delivrance)]
    [InlineData(" Factures ", "factures", MotifsCarnet.FacturationFiscal)]
    [InlineData("registre", "registre", MotifsCarnet.Registre)]
    [InlineData("contact", "contact", MotifsCarnet.GestionPatients)]
    [InlineData("n'importe quoi tapé", "autre", null)]
    [InlineData(null, "autre", null)]
    public void Le_contexte_est_une_liste_fermee_et_donne_le_motif(string? saisi, string attendu, string? motif)
    {
        var c = MotifsCarnet.Contexte(saisi);
        Assert.Equal(attendu, c);
        Assert.Equal(motif, MotifsCarnet.Motif(c));
    }

    [Fact]
    public async Task Une_consultation_rafraichie_n_est_tracee_qu_une_fois_par_minute()
    {
        var maintenant = new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);
        var journal = new JournalMotifs();
        var trace = new TraceConsultation(journal, new AntiDoublonTraces(() => maintenant));
        var details = new Dictionary<string, object?> { ["contexte"] = "caisse" };

        await trace.NoterAsync(1, ActionsCarnet.FicheOuverte, "patient", 42, details, null, MotifsCarnet.Delivrance);
        await trace.NoterAsync(1, ActionsCarnet.FicheOuverte, "patient", 42, details, null, MotifsCarnet.Delivrance);   // rafraîchissement
        await trace.NoterAsync(2, ActionsCarnet.FicheOuverte, "patient", 42, details, null, MotifsCarnet.Delivrance);   // autre employé
        await trace.NoterAsync(1, ActionsCarnet.FicheOuverte, "patient", 43, details, null, MotifsCarnet.Delivrance);   // autre patient
        maintenant = maintenant.AddSeconds(61);
        await trace.NoterAsync(1, ActionsCarnet.FicheOuverte, "patient", 42, details, null, MotifsCarnet.Delivrance);   // plus tard

        Assert.Equal(4, journal.Ecrits.Count);
        Assert.All(journal.Ecrits, e => Assert.Equal(MotifsCarnet.Delivrance, e.Motif));
    }

    [Fact]
    public async Task Le_texte_cherche_distingue_deux_consultations_sans_etre_garde()
    {
        var journal = new JournalMotifs();
        var trace = new TraceConsultation(journal, new AntiDoublonTraces());
        var details = new Dictionary<string, object?> { ["texte_saisi"] = true, ["page"] = 1 };

        await trace.NoterAsync(1, ActionsCarnet.FichierConsulte, "patient", null, details, null, MotifsCarnet.GestionPatients, discriminant: "benali");
        await trace.NoterAsync(1, ActionsCarnet.FichierConsulte, "patient", null, details, null, MotifsCarnet.GestionPatients, discriminant: "benali");
        await trace.NoterAsync(1, ActionsCarnet.FichierConsulte, "patient", null, details, null, MotifsCarnet.GestionPatients, discriminant: "hamdi");

        Assert.Equal(2, journal.Ecrits.Count);
        Assert.DoesNotContain(journal.Ecrits.SelectMany(e => e.Details.Values), v => v is string s && (s.Contains("benali") || s.Contains("hamdi")));
    }

    [Fact]
    public async Task Une_trace_en_echec_sera_retentee()
    {
        var journal = new JournalMotifs { Echouer = true };
        var trace = new TraceConsultation(journal, new AntiDoublonTraces());
        var details = new Dictionary<string, object?>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => trace.NoterAsync(1, ActionsCarnet.RegistreConsulte, null, null, details, null, MotifsCarnet.Registre));
        journal.Echouer = false;
        await trace.NoterAsync(1, ActionsCarnet.RegistreConsulte, null, null, details, null, MotifsCarnet.Registre);
        Assert.Single(journal.Ecrits);
    }

    private sealed class CarnetFaux(EtatChaineCarnet etat) : ICarnetDepot
    {
        public int Restant { get; set; } = 3;
        public List<bool> Passages { get; } = [];
        public Task<int> ChainerAsync(int max, bool complet, CancellationToken ct = default)
        {
            Passages.Add(complet);
            return Task.FromResult(Restant-- > 0 ? max : 0);
        }
        public Task<EtatChaineCarnet> VerifierAsync(CancellationToken ct = default) => Task.FromResult(etat);
    }

    private sealed class AlertesEspion : IAlertesTitulaire
    {
        public List<(string Message, bool Urgent)> Securite { get; } = [];
        public Task EcartCaisseAsync(string employe, string poste, decimal ecart, decimal seuilCaisse, CancellationToken ct = default, bool releve = false) => Task.CompletedTask;
        public Task LotBloqueAsync(string produit, string numeroLot, int boitesEnStock, int boitesVendues, CancellationToken ct = default) => Task.CompletedTask;
        public Task SauvegardeEnEchecAsync(bool disqueAbsent, string detail, CancellationToken ct = default) => Task.CompletedTask;
        public Task EcartsInventaireAsync(string rayon, int lignes, int boites, decimal valeur, CancellationToken ct = default) => Task.CompletedTask;
        public Task AnnulationsAsync(string poste, int annulations, int seuil, CancellationToken ct = default) => Task.CompletedTask;
        public Task LotDelaisseAsync(string message, bool urgent, CancellationToken ct = default) => Task.CompletedTask;
        public Task SurveillanceAsync(string message, bool urgent, CancellationToken ct = default) { Securite.Add((message, urgent)); return Task.CompletedTask; }
        public Task SecuriteAsync(string message, bool urgent, CancellationToken ct = default) { Securite.Add((message, urgent)); return Task.CompletedTask; }
    }

    [Fact]
    public async Task La_nuit_tout_est_chaine_puis_verifie_sans_alerte_si_la_chaine_est_intacte()
    {
        var depot = new CarnetFaux(new EtatChaineCarnet(10, 10, null, null, null, 0));
        var journal = new JournalMotifs();
        var alertes = new AlertesEspion();
        var etat = await new VerifierCarnet(depot, journal, alertes).ExecuterAsync();
        Assert.Null(etat.RangRupture);
        Assert.All(depot.Passages, Assert.True);
        Assert.Equal(4, depot.Passages.Count);
        Assert.Empty(journal.Ecrits);
        Assert.Empty(alertes.Securite);
    }

    [Fact]
    public async Task Une_rupture_est_journalisee_et_signalee_en_urgence_sans_donnee_personnelle()
    {
        var depot = new CarnetFaux(new EtatChaineCarnet(10, 4, 5, 1234, "ligne modifiée (empreinte recalculée différente)", 0)) { Restant = 0 };
        var journal = new JournalMotifs();
        var alertes = new AlertesEspion();
        await new VerifierCarnet(depot, journal, alertes).ExecuterAsync();
        var e = Assert.Single(journal.Ecrits);
        Assert.Equal("carnet_rupture", e.Action);
        Assert.Equal(1234, e.Id);
        var (message, urgent) = Assert.Single(alertes.Securite);
        Assert.True(urgent);
        Assert.Contains("rang 5", message);
    }
}
