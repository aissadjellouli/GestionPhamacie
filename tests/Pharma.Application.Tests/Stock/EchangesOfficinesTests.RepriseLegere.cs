using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests.Stock;

/// <summary>
/// H2-6 (« go all H2 » du 2026-12-11, scripts 237 et central 127) : reprise des échanges de la version légère par le poste d'une officine
/// passée au logiciel complet : état relevé au central, reprise une seule fois (droit stock.echanger), solde d'ouverture, contrôles de forme,
/// reprise notée au central (ou par la relève), solde repris jamais annulé.
/// </summary>
public partial class EchangesOfficinesTests
{
    private static readonly Guid ConfrereA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000127"), ConfrereB = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000127");

    private sealed class RepriseFausse : IRepriseLegere
    {
        public RepriseLocale Locale = new(null, null, null, null, false);
        public RepriseCentrale? Appliquee;
        public JournalDansTransaction? Journal;
        public long? Par;
        public int NoteeCentral;

        public Task<RepriseLocale> LireAsync(CancellationToken ct = default) => Task.FromResult(Locale);
        public Task NoterEtatAsync(string etat, int? confreres, int? lignes, CancellationToken ct = default, int? geles = null)
        {
            Locale = Locale with { Etat = etat, Confreres = confreres, Lignes = lignes, Geles = geles };
            return Task.CompletedTask;
        }
        public Task<int> AppliquerAsync(RepriseCentrale reprise, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            (Appliquee, Journal, Par) = (reprise, journal, utilisateurId);
            Locale = new RepriseLocale(RegleRepriseLegere.Faite, reprise.Confreres.Count, reprise.Historique.Count, DateTime.UtcNow, false);
            return Task.FromResult(reprise.Confreres.Count);
        }
        public Task NoterCentralAsync(CancellationToken ct = default)
        {
            NoteeCentral++;
            Locale = Locale with { NoteeCentral = true };
            return Task.CompletedTask;
        }
        public Task<Page<LigneHistoriqueLegere>> HistoriqueAsync(long? confrereId, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<LigneHistoriqueLegere>([], 0, page.Page, page.Taille));
    }

    private sealed class CentralRepriseFaux : IClientRepriseLegere
    {
        public EtatRepriseCentral Etat = new(RegleRepriseLegere.Disponible, 2, 3);
        public RepriseCentrale Reprise = ReprisePlausible();
        public string Notee = "ok";
        public bool Panne;
        public int EtatsLus, Notees;

        public Task<EtatRepriseCentral> EtatRepriseAsync(string adresse, CancellationToken ct = default)
        {
            EtatsLus++;
            return Task.FromResult(Etat);
        }
        public Task<RepriseCentrale> RepriseAsync(string adresse, CancellationToken ct = default) =>
            Panne ? throw new HttpRequestException("panne") : Task.FromResult(Reprise);
        public Task<string> NoterRepriseAsync(string adresse, int confreres, int lignes, CancellationToken ct = default)
        {
            Notees++;
            return Panne ? throw new HttpRequestException("panne") : Task.FromResult(Notee);
        }
    }

    private static RepriseCentrale ReprisePlausible() => new("ok",
        [new(ConfrereA, "Pharmacie A", "021000127", "16", "Alger-Centre", "acceptee", 200m), new(ConfrereB, "Pharmacie B", null, "31", null, "retiree", -50m)],
        [new(Guid.NewGuid(), ConfrereA, "echange", "donne", DateTime.UtcNow, "DEM-2026-00001", 500m, "confirme", null, null, "SPASFON (2)", null),
         new(Guid.NewGuid(), ConfrereA, "reglement", "recu", DateTime.UtcNow, null, 100m, "annonce", "especes", null, null, null),
         new(Guid.NewGuid(), ConfrereB, "echange", "donne", DateTime.UtcNow, null, 300m, "conteste", null, null, null, "prix")]);

    private static (ReprendreEchangesLegere Cas, RepriseFausse Depot, CentralRepriseFaux Central) Reprise(string? etat = RegleRepriseLegere.Disponible)
    {
        var depot = new RepriseFausse { Locale = new(etat, 2, 3, null, false) };
        var central = new CentralRepriseFaux();
        return (new ReprendreEchangesLegere(depot, central, SyncReseau(), new CertificatReseau(true), new Horloge(), new Droits()), depot, central);
    }

    [Theory]
    [InlineData(200, "verse", 200)]
    [InlineData(-50.004, "recu", 50)]
    public void Solde_d_ouverture_verse_si_le_confrere_doit_recu_sinon(decimal solde, string sens, decimal montant) =>
        Assert.Equal((sens, montant), RegleRepriseLegere.Ouverture(solde));

    [Fact]
    public void Solde_nul_aucune_ligne() => Assert.Null(RegleRepriseLegere.Ouverture(0m));

    [Fact]
    public async Task Reprise_faite_une_fois_journalisee_et_notee_au_central()
    {
        var (cas, depot, central) = Reprise();
        var r = await cas.ExecuterAsync(Assistant);
        Assert.Equal((2, 3, 2, true), (r.Confreres, r.Lignes, r.FichesCreees, r.NoteeCentral));
        Assert.Equal(Assistant, depot.Par);
        Assert.Equal(("legere_reprise", Permissions.StockEchanger), (depot.Journal!.Action, depot.Journal.PermissionCode));
        Assert.Equal((1, 1), (central.Notees, depot.NoteeCentral));
        Assert.Equal("La reprise a déjà été faite.", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Assistant))).Message);
    }

    [Fact]
    public async Task Reprise_refusee_sans_le_droit_ou_sans_rien_a_reprendre()
    {
        var (cas, depot, _) = Reprise();
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(Vendeur));
        foreach (var etat in new string?[] { null, RegleRepriseLegere.Aucune })
        {
            var (autre, d, c) = Reprise(etat);
            await Assert.ThrowsAsync<RegleMetierException>(() => autre.ExecuterAsync(Assistant));
            Assert.Null(d.Appliquee);
        }
        Assert.Null(depot.Appliquee);
    }

    [Fact]
    public async Task Central_injoignable_rien_n_est_repris()
    {
        var (cas, depot, central) = Reprise();
        central.Panne = true;
        Assert.Contains("Rien n'a été repris", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Assistant))).Message);
        Assert.Null(depot.Appliquee);
    }

    [Theory]
    [InlineData("volume", "plus de 5 000")]
    [InlineData("faite", "déjà été faite")]
    [InlineData("aucune", "Rien à reprendre")]
    public async Task Statut_du_central_autre_que_ok_rien_n_est_repris(string statut, string message)
    {
        var (cas, depot, central) = Reprise();
        central.Reprise = new RepriseCentrale(statut, [], []);
        Assert.Contains(message, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Assistant))).Message);
        Assert.Null(depot.Appliquee);
        if (statut == "aucune") Assert.Equal(RegleRepriseLegere.Aucune, depot.Locale.Etat);
    }

    [Fact]
    public async Task Reprise_illisible_refusee_avant_toute_ecriture()
    {
        var bonnes = ReprisePlausible();
        var illisibles = new[]
        {
            bonnes with { Confreres = [.. bonnes.Confreres, bonnes.Confreres[0]] },
            bonnes with { Historique = [bonnes.Historique[0] with { Confrere = Guid.NewGuid() }] },
            bonnes with { Historique = [bonnes.Historique[0] with { Sens = "verse" }] },
            bonnes with { Historique = [bonnes.Historique[1] with { Mode = "reprise" }] },
            bonnes with { Historique = [bonnes.Historique[0] with { Etat = "valide" }] },
            bonnes with { Confreres = [bonnes.Confreres[0] with { Nom = " " }] },
        };
        foreach (var r in illisibles)
        {
            var (cas, depot, central) = Reprise();
            central.Reprise = r;
            await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Assistant));
            Assert.Null(depot.Appliquee);
        }
    }

    [Fact]
    public async Task Note_au_central_en_echec_reprise_gardee_la_releve_la_note()
    {
        var (cas, depot, central) = Reprise();
        central.Notee = "service";
        Assert.False((await cas.ExecuterAsync(Assistant)).NoteeCentral);
        Assert.Equal(0, depot.NoteeCentral);
        central.Notee = "faite";
        var releve = new ReleverRepriseLegere(depot, central);
        Assert.Equal(1, await releve.ExecuterAsync("https://central"));
        Assert.Equal(1, depot.NoteeCentral);
        Assert.Equal(0, await releve.ExecuterAsync("https://central"));
        Assert.Equal(2, central.Notees);
        Assert.Equal(0, central.EtatsLus);
    }

    [Fact]
    public async Task Releve_lit_l_etat_tant_qu_il_n_est_pas_connu_puis_s_arrete_si_aucune()
    {
        var depot = new RepriseFausse();
        var central = new CentralRepriseFaux { Etat = new(RegleRepriseLegere.Aucune, null, null) };
        var releve = new ReleverRepriseLegere(depot, central);
        Assert.Equal(1, await releve.ExecuterAsync("https://central"));
        Assert.Equal(RegleRepriseLegere.Aucune, depot.Locale.Etat);
        Assert.Equal(0, await releve.ExecuterAsync("https://central"));
        Assert.Equal(1, central.EtatsLus);

        var autre = new RepriseFausse();
        var disponible = new CentralRepriseFaux();
        var r2 = new ReleverRepriseLegere(autre, disponible);
        Assert.Equal(1, await r2.ExecuterAsync("https://central"));
        Assert.Equal((RegleRepriseLegere.Disponible, 2, 3), (autre.Locale.Etat, autre.Locale.Confreres, autre.Locale.Lignes));
        Assert.Equal(0, await r2.ExecuterAsync("https://central"));   // inchangé : rien noté
        disponible.Etat = new("inconnu", null, null);
        Assert.Equal(0, await r2.ExecuterAsync("https://central"));
        Assert.Equal(RegleRepriseLegere.Disponible, autre.Locale.Etat);
    }

    /// <summary>Recommandation 5 de H2-6 (décision du titulaire du 2026-12-12) : le nombre de mouvements gelés est lu à la relève pour être
    /// affiché avant la reprise ; un changement de ce seul nombre est noté.</summary>
    [Fact]
    public async Task Releve_note_le_nombre_de_mouvements_geles_avant_la_reprise()
    {
        var depot = new RepriseFausse();
        var central = new CentralRepriseFaux { Etat = new(RegleRepriseLegere.Disponible, 2, 3, 1) };
        var releve = new ReleverRepriseLegere(depot, central);
        Assert.Equal(1, await releve.ExecuterAsync("https://central"));
        Assert.Equal(1, depot.Locale.Geles);
        central.Etat = new(RegleRepriseLegere.Disponible, 2, 3, 2);
        Assert.Equal(1, await releve.ExecuterAsync("https://central"));
        Assert.Equal(2, depot.Locale.Geles);
        Assert.Equal(0, await releve.ExecuterAsync("https://central"));
    }

    [Fact]
    public async Task Solde_repris_jamais_annule()
    {
        var (cas, b, _) = Especes();
        b.Reglements[5] = Regle(5, null) with { Mode = RegleEchanges.ModeReprise };
        Assert.Contains("ne s’annule pas", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.AnnulerReglementAsync(5, "Erreur de solde", Titulaire))).Message);
        Assert.Null(b.Annulation);
    }

    /// <summary>Revue du 2026-12-13 : une réponse « aucune » du central (sans nombre) ne remet pas à vide le nombre de mouvements gelés connu.</summary>
    [Fact]
    public async Task Reponse_aucune_garde_le_nombre_de_mouvements_geles()
    {
        var depot = new RepriseFausse();
        var central = new CentralRepriseFaux { Etat = new(RegleRepriseLegere.Disponible, 2, 3, 4) };
        var releve = new ReleverRepriseLegere(depot, central);
        Assert.Equal(1, await releve.ExecuterAsync("https://central"));
        Assert.Equal(4, depot.Locale.Geles);
        central.Etat = new(RegleRepriseLegere.Aucune, null, null, null);
        Assert.Equal(1, await releve.ExecuterAsync("https://central"));
        Assert.Equal(RegleRepriseLegere.Aucune, depot.Locale.Etat);
        Assert.Equal(4, depot.Locale.Geles);
    }

    /// <summary>Revue du 2026-12-13 : règlement « à confirmer » d'une ancienne légère passée au logiciel complet : ne s'annule plus.</summary>
    [Fact]
    public async Task Reglement_a_confirmer_d_une_legere_passee_jamais_annule()
    {
        var (cas, b, _) = Especes();
        b.Reglements[6] = Regle(6, null) with { FigeLegere = true };
        Assert.Contains("ne s’annule plus", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.AnnulerReglementAsync(6, "Erreur de montant", Titulaire))).Message);
        Assert.Null(b.Annulation);
    }
}
