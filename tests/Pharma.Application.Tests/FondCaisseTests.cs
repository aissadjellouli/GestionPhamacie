using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Desktop.Services;
using Pharma.Application.Notifications;
using Pharma.Domain.Caisse;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests;

/// <summary>
/// Fond de caisse à l'ouverture (script 260, décisions du titulaire du 2026-12-16) : fond général, remplacé par celui du poste ; le vendeur
/// le confirme ou le corrige (en un montant ou compté par coupure) ; chaque ouverture au journal, un fond corrigé signalé au titulaire.
/// </summary>
public class FondCaisseTests
{
    private sealed class Fonds : IFondsCaisse
    {
        public Dictionary<string, decimal> ParPoste { get; } = [];
        public List<(string Poste, decimal Fond, Comptage? Comptage)> Ouvertures { get; } = [];
        public List<JournalDansTransaction> Journaux { get; } = [];
        public bool Echec { get; set; }
        public Task<decimal?> FondPosteAsync(string poste, CancellationToken ct = default) =>
            Task.FromResult(ParPoste.TryGetValue(poste, out var f) ? f : (decimal?)null);
        public Task<IReadOnlyList<FondPoste>> ListerAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<FondPoste>>(ParPoste.Select(p => new FondPoste(p.Key, p.Value)).ToList());
        public Task ReglerAsync(string poste, decimal? fond, long utilisateurId, CancellationToken ct = default)
        {
            if (fond is { } f) ParPoste[poste] = f; else ParPoste.Remove(poste);
            return Task.CompletedTask;
        }
        public Task<long> OuvrirAsync(long utilisateurId, string poste, decimal fond, Comptage? comptage, Func<long, JournalDansTransaction> journal,
            CancellationToken ct = default)
        {
            var j = journal(3);   // écrit avec l'ouverture : tout ou rien
            if (Echec) throw new InvalidOperationException("transaction annulée");
            Ouvertures.Add((poste, fond, comptage));
            Journaux.Add(j);
            return Task.FromResult(3L);
        }
        public Task<IReadOnlyList<LigneComptage>> ComptageOuvertureAsync(long sessionId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LigneComptage>>([]);
    }

    private sealed class Alertes : IAlertesTitulaire
    {
        public List<(string Message, bool Urgent)> Envoyees { get; } = [];
        public Task EcartCaisseAsync(string employe, string poste, decimal ecart, decimal seuilCaisse, CancellationToken ct = default, bool releve = false) => Task.CompletedTask;
        public Task LotBloqueAsync(string produit, string numeroLot, int boitesEnStock, int boitesVendues, CancellationToken ct = default) => Task.CompletedTask;
        public Task SauvegardeEnEchecAsync(bool disqueAbsent, string detail, CancellationToken ct = default) => Task.CompletedTask;
        public Task EcartsInventaireAsync(string rayon, int lignes, int boites, decimal valeur, CancellationToken ct = default) => Task.CompletedTask;
        public Task AnnulationsAsync(string poste, int annulations, int seuil, CancellationToken ct = default) => Task.CompletedTask;
        public Task LotDelaisseAsync(string message, bool urgent, CancellationToken ct = default) => Task.CompletedTask;
        public Task SurveillanceAsync(string message, bool urgent, CancellationToken ct = default) { Envoyees.Add((message, urgent)); return Task.CompletedTask; }
        public List<string> Emails { get; } = [];
        public Task FondCaisseCorrigeAsync(string message, CancellationToken ct = default) { Emails.Add(message); return Task.CompletedTask; }
    }

    private static (OuvrirSessionCaisse Cas, SessionsEnMemoire Sessions, Fonds Fonds, JournalEspion Journal, Alertes Alertes) Monter()
    {
        var sessions = new SessionsEnMemoire { Ouverte = null };   // fond général : 5000
        var (fonds, journal, alertes) = (new Fonds(), new JournalEspion(), new Alertes());
        return (new OuvrirSessionCaisse(sessions, fonds, journal, alertes), sessions, fonds, journal, alertes);
    }

    [Fact]
    public async Task Fond_du_poste_propose_et_confirme_journal_sans_alerte()
    {
        var (cas, sessions, fonds, journal, alertes) = Monter();
        fonds.ParPoste["Caisse 2"] = 3000;
        var o = await cas.OuvrirAsync(9, "Caisse 2", null, null);
        Assert.Equal((3000m, 3000m, false), (o.Fond, o.FondPropose, o.Corrige));
        Assert.Equal(3000m, fonds.Ouvertures.Single().Fond);
        var details = fonds.Journaux.Single(j => j.Action == "ouverture_caisse").Details;
        Assert.Equal((3000m, (object?)false), ((decimal)details["fond_propose"]!, details["corrige"]));
        Assert.Empty(alertes.Emails);
    }

    [Fact]
    public async Task Sans_fond_de_poste_le_fond_general_est_propose()
    {
        var (cas, _, _, _, alertes) = Monter();
        var o = await cas.OuvrirAsync(9, "Caisse 2", 5000, null);
        Assert.Equal((5000m, false), (o.FondPropose, o.Corrige));
        Assert.Empty(alertes.Emails);
    }

    [Fact]
    public async Task Fond_corrige_dans_le_seuil_de_cloture_dans_le_logiciel_seulement()
    {
        // Décisions du titulaire du 2026-12-16 : correction visible dans le logiciel (journal) ; e-mail seulement au-delà du seuil d'écart de la clôture
        var (cas, _, fonds, journal, alertes) = Monter();
        fonds.ParPoste["Caisse 2"] = 3000;
        var o = await cas.OuvrirAsync(9, "Caisse 2", 2500, null);   // seuil de clôture : 500 DA (SessionsEnMemoire)
        Assert.Equal((-500m, true), (o.Ecart, o.Corrige));
        var details = fonds.Journaux.Single(j => j.Action == "fond_caisse_corrige").Details;
        Assert.Equal(((object?)true, -500m), (details["corrige"], (decimal)details["ecart"]!));
        Assert.DoesNotContain(fonds.Journaux, j => j.Action == "ouverture_caisse");
        Assert.Empty(alertes.Emails);
        Assert.Empty(alertes.Envoyees);
    }

    [Theory]
    [InlineData(2499)]
    [InlineData(3501)]
    public async Task Fond_corrige_au_dela_du_seuil_de_cloture_e_mail_au_titulaire(decimal saisi)
    {
        var (cas, _, fonds, journal, alertes) = Monter();
        fonds.ParPoste["Caisse 2"] = 3000;
        await cas.OuvrirAsync(9, "Caisse 2", saisi, null);
        Assert.Contains(fonds.Journaux, j => j.Action == "fond_caisse_corrige");
        var message = Assert.Single(alertes.Emails);
        Assert.Contains("Caisse 2", message);
        Assert.Contains("Employé 9", message);
        Assert.Empty(alertes.Envoyees);   // jamais de SMS
    }

    [Fact]
    public async Task Comptage_par_coupure_son_total_devient_le_fond()
    {
        var (cas, sessions, fonds, journal, alertes) = Monter();
        var o = await cas.OuvrirAsync(9, "Caisse 2", null, new Dictionary<string, decimal> { ["b1000"] = 4, ["b500"] = 2 });
        Assert.Equal((5000m, true, false), (o.Fond, o.CompteParCoupure, o.Corrige));
        Assert.Equal(5000m, fonds.Ouvertures.Single().Comptage!.Total);
        Assert.Empty(sessions.Ouvertures);
        Assert.Equal((object?)true, fonds.Journaux.Single(j => j.Action == "ouverture_caisse").Details["compte_par_coupure"]);
        Assert.Empty(alertes.Emails);
    }

    [Fact]
    public async Task Fond_saisi_different_du_total_compte_refuse()
    {
        var (cas, sessions, fonds, _, _) = Monter();
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.OuvrirAsync(9, "Caisse 2", 4000, new Dictionary<string, decimal> { ["b1000"] = 5 }));
        Assert.Contains("recomptez", ex.Message);
        Assert.Empty(fonds.Ouvertures);
        Assert.Empty(sessions.Ouvertures);
    }

    [Fact]
    public async Task Reglage_du_fond_d_un_poste_journalise_negatif_refuse_retrait_possible()
    {
        var sessions = new SessionsEnMemoire();
        var (fonds, journal) = (new Fonds(), new JournalEspion());
        var regler = new ReglerFondsCaisse(fonds, sessions, journal);
        await Assert.ThrowsAsync<RegleMetierException>(() => regler.ExecuterAsync("Caisse 2", -1, 1));
        await regler.ExecuterAsync(" Caisse 2 ", 3000, 1);
        Assert.Equal(3000m, fonds.ParPoste["Caisse 2"]);
        await regler.ExecuterAsync("Caisse 2", 3000, 1);   // inchangé : rien au journal
        Assert.Single(journal.Actions, a => a == "fond_caisse_poste");
        await regler.ExecuterAsync("Caisse 2", null, 1);
        Assert.Empty(fonds.ParPoste);
        Assert.Equal(2, journal.Actions.Count(a => a == "fond_caisse_poste"));
        Assert.Equal(5000m, (await regler.ListerAsync()).FondGeneral);
    }

    // ---- Revue du 2026-12-16 ----

    [Fact]
    public async Task Ouverture_et_journal_dans_la_meme_transaction_echec_sans_alerte()
    {
        var (cas, _, fonds, _, alertes) = Monter();
        fonds.ParPoste["Caisse 2"] = 3000;
        fonds.Echec = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => cas.OuvrirAsync(9, "Caisse 2", 9000, null));
        Assert.Empty(fonds.Journaux);
        Assert.Empty(alertes.Emails);
    }

    [Fact]
    public async Task Autres_pieces_avec_plus_de_deux_decimales_acceptees_au_centime()
    {
        var (cas, _, fonds, _, _) = Monter();
        var coupures = new Dictionary<string, decimal> { ["b1000"] = 5, ["autres"] = 12.345m };
        var o = await cas.OuvrirAsync(9, "Caisse 2", 5012.345m, coupures);   // ancien poste : fond brut envoyé avec le comptage
        Assert.Equal(5012.35m, o.Fond);
        Assert.Equal(5012.35m, (await cas.OuvrirAsync(9, "Caisse 3", null, coupures)).Fond);
        Assert.Equal(2, fonds.Ouvertures.Count);
    }

    [Theory]
    [InlineData("12,5", "12.5", 12.5)]
    [InlineData("1 000,25", "1000.25", 1000.25)]
    [InlineData("12,345", "12.345", 12.35)]
    [InlineData("12,", "12.", 12.0)]
    [InlineData("", "", null)]
    [InlineData("abc", "abc", null)]
    public void Virgule_tapee_remplacee_par_un_point(string tape, string affiche, double? valeur)
    {
        Assert.Equal(affiche, SaisieMontant.Normaliser(tape));
        Assert.Equal(valeur is { } v ? (decimal?)(decimal)v : null, SaisieMontant.Lire(tape));
    }

    [Fact]
    public void Montant_connu_affiche_avec_un_point()
    {
        Assert.Equal("5000", SaisieMontant.Texte(5000.00m));
        Assert.Equal("12.5", SaisieMontant.Texte(12.50m));
        Assert.Equal("", SaisieMontant.Texte(null));
    }
}
