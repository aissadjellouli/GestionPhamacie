using Pharma.Application.Catalogue;
using Pharma.Application.Commun;
using Pharma.Application.Referentiels;
using Pharma.Application.Reseau;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Referentiels;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

/// <summary>
/// « Disponible ailleurs » malgré un équivalent en stock (script 202, « go alerte équivalent avec recommandations » du 2026-12-01) : équivalent =
/// même DCI, dosage et forme, autre produit, stock vendable ; raison obligatoire (« Autre » avec texte) ; droit « caisse.chercher_malgre_equivalent »
/// ou code d'un responsable (autorisation sur place, journalisée) ; alerte du titulaire à chaque fois, regroupée au-delà de 5 par vendeur et
/// par jour, jamais bloquante ; garde des recherches réseau côté serveur.
/// </summary>
public class EquivalentAilleursTests
{
    private const long Vendeur = 7, Responsable = 3;
    // Produit en rupture (1) et candidats de la même DCI (10)
    private static readonly ProduitPrixServi Rupture = new(1, "Amoxypen 1 g", 10, "1 g", "comprimé", 0, 300);

    private sealed class Equivalents(params ProduitPrixServi[] enStock) : IEquivalentsComptoir
    {
        /// <summary>Remplaçants de la liste blanche du produit 1 (déjà filtrés en stock vendable par la base).</summary>
        public List<ProduitPrixServi> ListeBlanche { get; } = [];
        public Task<IReadOnlyList<RemplacantAutorise>> ListeBlancheEnStockAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<RemplacantAutorise>>(produitIds.Contains(1) ? ListeBlanche.Where(r => r.Stock > 0).Select(r => new RemplacantAutorise(1, r)).ToList() : []);
        public int Appels { get; private set; }
        public Task<IReadOnlyList<ProduitPrixServi>> ProduitsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
        {
            Appels++;
            return Task.FromResult<IReadOnlyList<ProduitPrixServi>>(new[] { Rupture }.Concat(enStock).Where(p => ids.Contains(p.Id)).ToList());
        }
        public Task<IReadOnlyList<ProduitPrixServi>> EnStockAsync(IReadOnlyCollection<long> dciIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProduitPrixServi>>(enStock.Where(p => p.DciId is { } d && dciIds.Contains(d) && p.Stock > 0).ToList());
    }

    private sealed class Justifications : IJustificationsEquivalent
    {
        public HashSet<(long Utilisateur, long Produit)> Recentes { get; } = [];
        public int RangDuJour { get; set; } = 1;
        public bool EnPanne { get; set; }
        public List<(long Utilisateur, string Cle, string Niveau, string Message, int Nombre)> Anomalies { get; } = [];
        public Task<bool> RecenteAsync(long u, long p, TimeSpan validite, CancellationToken ct = default)
        {
            Assert.Equal(RegleEquivalentAilleurs.ValiditeJustification, validite);
            return Task.FromResult(Recentes.Contains((u, p)));
        }
        public Task<(int Rang, string Employe)> DuJourAsync(long u, CancellationToken ct = default) =>
            EnPanne ? throw new InvalidOperationException("base indisponible") : Task.FromResult((RangDuJour, "Karim Vendeur"));
        public Task EnregistrerAnomalieAsync(long u, string cle, string niveau, string message, int nombre, CancellationToken ct = default)
        {
            Anomalies.Add((u, cle, niveau, message, nombre));
            return Task.CompletedTask;
        }
    }

    private sealed class Trace : ITraceErreurs
    {
        public List<string> Erreurs { get; } = [];
        public void Erreur(string message, Exception e) => Erreurs.Add(message);
    }

    private static MotifsEnMemoire Motifs()
    {
        var m = new MotifsEnMemoire();
        m.Motifs.AddRange([
            new(50, RegleMotifs.ReseauMalgreEquivalent, "patient_refuse", "Le patient refuse l’équivalent", true, false, 10),
            new(51, RegleMotifs.ReseauMalgreEquivalent, "ordonnance_non_substituable", "Ordonnance non substituable", true, false, 20),
            new(52, RegleMotifs.ReseauMalgreEquivalent, "autre", "Autre (préciser)", true, true, 999)]);
        return m;
    }

    private static ProduitPrixServi Eq(long id, int stock, decimal prix = 250, string? dosage = "1 g", string? forme = "comprimé", long? dci = 10,
        bool local = false) => new(id, $"Équivalent {id}", dci, dosage, forme, stock, prix, null, local);

    private sealed record Montage(JustifierRechercheAilleurs Justifier, VerifierEquivalentAilleurs Verifier, GardeEquivalentAilleurs Garde,
        Justifications Justifs, JournalEspion Journal, AlertesTitulaireEspion Alertes, AutorisationCourante Autorisation, Trace Trace);

    private static Montage Creer(IEquivalentsComptoir equivalents, bool titulaire = false, params string[] droits)
    {
        var chercheur = new ChercheurEquivalent(equivalents);
        var j = new Justifications();
        var journal = new JournalEspion();
        var alertes = new AlertesTitulaireEspion();
        var autorisation = new AutorisationCourante();
        var trace = new Trace();
        var d = new DroitsFactices(droits.Length == 0 ? [Permissions.ReseauConsulter, Permissions.CaisseChercherMalgreEquivalent] : droits) { Titulaire = titulaire };
        return new Montage(new JustifierRechercheAilleurs(chercheur, j, d, new MotifsActifs(Motifs()), journal, alertes, autorisation, trace),
            new VerifierEquivalentAilleurs(chercheur, j, d), new GardeEquivalentAilleurs(chercheur, j), j, journal, alertes, autorisation, trace);
    }

    // ---- Règle d'équivalent ----------------------------------------------------------------------------------------------------

    [Fact]
    public void Equivalent_meme_DCI_dosage_et_forme_en_stock_vendable_jamais_le_produit_lui_meme()
    {
        Assert.Null(RegleEquivalentAilleurs.Choisir(Rupture, [Eq(2, 5, dosage: "500 mg"), Eq(3, 5, forme: "gélule"), Eq(4, 5, dci: 11), Eq(5, 0),
            Rupture with { Stock = 8 }]));
        Assert.Equal(6, RegleEquivalentAilleurs.Choisir(Rupture, [Eq(2, 5, dosage: "500 mg"), Eq(6, 3)])!.Id);
        // DCI inconnue : jamais d'équivalent (règle de substitution du comptoir)
        Assert.Null(RegleEquivalentAilleurs.Choisir(Rupture with { DciId = null }, [Eq(6, 3, dci: null)]));
    }

    [Fact]
    public void Equivalent_montre_fabrique_en_Algerie_puis_moins_cher_puis_plus_de_stock()
    {
        Assert.Equal(8, RegleEquivalentAilleurs.Choisir(Rupture, [Eq(6, 9, 200), Eq(7, 3, 150), Eq(8, 1, 400, local: true)])!.Id);
        Assert.Equal(7, RegleEquivalentAilleurs.Choisir(Rupture, [Eq(6, 9, 200), Eq(7, 3, 150)])!.Id);
        Assert.Equal(6, RegleEquivalentAilleurs.Choisir(Rupture, [Eq(6, 9, 150), Eq(7, 3, 150)])!.Id);
    }

    [Fact]
    public void Liste_blanche_du_pharmacien_comptee_et_prioritaire_sur_meme_DCI_dosage_forme()
    {
        // Décision du titulaire du 2026-12-01 : liste blanche d'abord, même si plus chère et sans fabrication locale
        var blanche = Eq(20, 2, 900, dosage: "500 mg", forme: "gélule");
        Assert.Equal(20, RegleEquivalentAilleurs.Choisir(Rupture, [Eq(6, 9, 100, local: true)], [blanche])!.Id);
        // Dans la liste blanche : fabriqué en Algérie, puis moins cher, puis plus de stock
        Assert.Equal(22, RegleEquivalentAilleurs.Choisir(Rupture, [], [blanche, Eq(21, 5, 300), Eq(22, 1, 950, local: true)])!.Id);
        // Remplaçant sans stock vendable ou produit lui-même : ignoré ; DCI inconnue : la liste blanche vaut quand même
        Assert.Equal(6, RegleEquivalentAilleurs.Choisir(Rupture, [Eq(6, 9)], [blanche with { Stock = 0 }, Rupture with { Stock = 4 }])!.Id);
        Assert.Equal(20, RegleEquivalentAilleurs.Choisir(Rupture with { DciId = null }, [], [blanche])!.Id);
    }

    [Fact]
    public async Task Chercheur_lit_la_liste_blanche_du_produit()
    {
        var eq = new Equivalents(Eq(6, 9));
        eq.ListeBlanche.Add(Eq(20, 2, 900, dosage: "500 mg"));
        var e = await new ChercheurEquivalent(eq).ExecuterAsync(1);
        Assert.Equal((20L, "500 mg", 2), (e!.ProduitId, e.Dosage, e.Stock));
        eq.ListeBlanche.Clear();
        eq.ListeBlanche.Add(Eq(20, 0, dosage: "500 mg"));   // remplaçant sans stock vendable : l'équivalent exact reste
        Assert.Equal(6, (await new ChercheurEquivalent(eq).ExecuterAsync(1))!.ProduitId);
    }

    [Theory]
    [InlineData(1, "n1", "attention", true, false)]
    [InlineData(5, "n5", "attention", true, false)]
    [InlineData(6, "regroupees", "urgent", true, true)]
    [InlineData(7, "regroupees", "urgent", false, true)]
    [InlineData(40, "regroupees", "urgent", false, true)]
    public void Une_alerte_par_recherche_regroupees_au_dela_de_cinq_par_vendeur_et_par_jour(int rang, string cle, string niveau, bool notifier, bool regroupee) =>
        Assert.Equal((cle, niveau, notifier, regroupee), RegleEquivalentAilleurs.Alerte(rang));

    // ---- Vérification au clic --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Verification_sans_equivalent_la_recherche_ailleurs_est_libre()
    {
        var m = Creer(new Equivalents(Eq(2, 5, dosage: "500 mg")));
        var r = await m.Verifier.ExecuterAsync(1, Vendeur);
        Assert.Null(r.Equivalent);
    }

    [Fact]
    public async Task Verification_rend_l_equivalent_son_stock_la_raison_deja_donnee_et_le_droit()
    {
        var m = Creer(new Equivalents(Eq(6, 4)), false, Permissions.ReseauConsulter);
        var r = await m.Verifier.ExecuterAsync(1, Vendeur);
        Assert.Equal(new EquivalentEnStock(6, "Équivalent 6", "1 g", "comprimé", 4), r.Equivalent);
        Assert.False(r.Justifiee);
        Assert.False(r.DroitPoursuivre);   // le code d'un responsable sera demandé
        m.Justifs.Recentes.Add((Vendeur, 1));
        Assert.True((await m.Verifier.ExecuterAsync(1, Vendeur)).Justifiee);
        await Assert.ThrowsAsync<DroitRefuseException>(() => Creer(new Equivalents(Eq(6, 4)), false, Permissions.StockConsulter).Verifier.ExecuterAsync(1, Vendeur));
    }

    // ---- Raison, droit et code d'un responsable --------------------------------------------------------------------------------------

    [Fact]
    public async Task Raison_obligatoire_et_Autre_avec_texte_controlees_avant_le_droit()
    {
        // Sans le droit : la raison est contrôlée d'abord (le code d'un responsable n'est demandé que pour une raison valable)
        var m = Creer(new Equivalents(Eq(6, 4)), false, Permissions.ReseauConsulter);
        Assert.Equal("motif", (await Assert.ThrowsAsync<RegleMetierException>(() => m.Justifier.ExecuterAsync(1, null, null, Vendeur, "CAISSE-1"))).Champ);
        Assert.Equal("motif", (await Assert.ThrowsAsync<RegleMetierException>(() => m.Justifier.ExecuterAsync(1, "inconnu", null, Vendeur, "CAISSE-1"))).Champ);
        Assert.Equal("motif_texte", (await Assert.ThrowsAsync<RegleMetierException>(() => m.Justifier.ExecuterAsync(1, "autre", "  ", Vendeur, "CAISSE-1"))).Champ);
        Assert.Empty(m.Journal.Actions);
    }

    [Fact]
    public async Task Sans_le_droit_refus_autorisable_par_le_code_d_un_responsable()
    {
        var m = Creer(new Equivalents(Eq(6, 4)), false, Permissions.ReseauConsulter);
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => m.Justifier.ExecuterAsync(1, "patient_refuse", null, Vendeur, "CAISSE-1"));
        Assert.Equal(Permissions.CaisseChercherMalgreEquivalent, e.Permission);
        // « Faire autoriser » : droit de la liste blanche du code comptoir, utilisable sur une connexion par code
        Assert.True(CodeComptoir.AutorisableParCollegue(Permissions.CaisseChercherMalgreEquivalent));
        Assert.True(CodeComptoir.Autorise(Permissions.CaisseChercherMalgreEquivalent));
        Assert.Empty(m.Journal.Actions);
        Assert.Empty(m.Justifs.Anomalies);
    }

    [Fact]
    public async Task Raison_journalisee_avec_vendeur_poste_produit_equivalent_raison_et_texte_puis_alerte()
    {
        var m = Creer(new Equivalents(Eq(6, 4)));
        var r = await m.Justifier.ExecuterAsync(1, "autre", "  Le médecin a demandé ce laboratoire  ", Vendeur, " CAISSE-1 ");
        Assert.True(r.Requise);
        Assert.Equal(RegleEquivalentAilleurs.ActionJournal, Assert.Single(m.Journal.Actions));
        var d = m.Journal.Details.Single();
        Assert.Equal("CAISSE-1", d["poste"]);
        Assert.Equal("Amoxypen 1 g", d["produit"]);
        Assert.Equal(6L, d["equivalent_id"]);
        Assert.Equal("Équivalent 6 1 g comprimé", d["equivalent"]);
        Assert.Equal(4, d["stock_equivalent"]);
        Assert.Equal("autre", d["motif_code"]);
        Assert.Equal("Autre : Le médecin a demandé ce laboratoire", d["motif"]);
        Assert.Equal("Le médecin a demandé ce laboratoire", d["motif_texte"]);
        Assert.Null(d["autorise_par"]);
        // Contrôle interne : nom du vendeur, produit, équivalent, stock, raison complète ; notification sans le texte libre (patient possible)
        var a = Assert.Single(m.Justifs.Anomalies);
        Assert.Equal((Vendeur, "n1", "attention", 1), (a.Utilisateur, a.Cle, a.Niveau, a.Nombre));
        Assert.Contains("Karim Vendeur a cherché « Amoxypen 1 g » ailleurs malgré l’équivalent « Équivalent 6 1 g comprimé » en stock (4 boîte(s))", a.Message);
        Assert.Contains("Le médecin a demandé ce laboratoire", a.Message);
        var (message, urgent) = Assert.Single(m.Alertes.Surveillances);
        Assert.False(urgent);
        Assert.Contains("Raison : Autre (texte dans le logiciel)", message);
        Assert.DoesNotContain("médecin", message);
    }

    [Fact]
    public async Task Code_d_un_responsable_journalise_avec_son_nom_jamais_le_code()
    {
        var m = Creer(new Equivalents(Eq(6, 4)));
        (m.Autorisation.AutoriseParId, m.Autorisation.AutoriseParNom) = (Responsable, "Dr Amina Titulaire");
        var r = await m.Justifier.ExecuterAsync(1, "ordonnance_non_substituable", null, Vendeur, "CAISSE-1");
        Assert.Equal("Dr Amina Titulaire", r.AutoriseePar);
        var d = m.Journal.Details.Single();
        Assert.Equal("Dr Amina Titulaire", d["autorise_par"]);
        Assert.DoesNotContain(d.Keys, k => k.Contains("code", StringComparison.Ordinal) && k != "motif_code");
        Assert.Contains("autorisé par Dr Amina Titulaire", Assert.Single(m.Justifs.Anomalies).Message);
        Assert.Contains("autorisé par Dr Amina Titulaire", Assert.Single(m.Alertes.Surveillances).Message);
    }

    [Fact]
    public async Task Sixieme_recherche_du_jour_une_alerte_regroupee_urgente_puis_mise_a_jour_sans_nouveau_message()
    {
        var m = Creer(new Equivalents(Eq(6, 4)));
        m.Justifs.RangDuJour = 6;
        await m.Justifier.ExecuterAsync(1, "patient_refuse", null, Vendeur, "CAISSE-1");
        m.Justifs.RangDuJour = 7;
        await m.Justifier.ExecuterAsync(1, "patient_refuse", null, Vendeur, "CAISSE-1");
        Assert.Equal([("regroupees", "urgent", 6), ("regroupees", "urgent", 7)], m.Justifs.Anomalies.Select(a => (a.Cle, a.Niveau, a.Nombre)));
        Assert.Contains("a cherché ailleurs 7 produits malgré un équivalent en stock aujourd’hui", m.Justifs.Anomalies[1].Message);
        var (message, urgent) = Assert.Single(m.Alertes.Surveillances);   // notifiée à la 6e seulement
        Assert.True(urgent);
        Assert.Contains("plus de 5 recherches ailleurs", message);
        Assert.Equal(2, m.Journal.Actions.Count);   // chaque raison reste journalisée
    }

    [Fact]
    public async Task L_alerte_ne_bloque_jamais_le_vendeur()
    {
        var m = Creer(new Equivalents(Eq(6, 4)));
        m.Justifs.EnPanne = true;
        var r = await m.Justifier.ExecuterAsync(1, "patient_refuse", null, Vendeur, "CAISSE-1");
        Assert.True(r.Requise);
        Assert.Single(m.Journal.Actions);
        Assert.Single(m.Trace.Erreurs);
    }

    [Fact]
    public async Task Recherche_du_titulaire_lui_meme_journalisee_sans_alerte()
    {
        var m = Creer(new Equivalents(Eq(6, 4)), true);
        await m.Justifier.ExecuterAsync(1, "patient_refuse", null, Vendeur, "CAISSE-1");
        Assert.Single(m.Journal.Actions);
        Assert.Empty(m.Justifs.Anomalies);
        Assert.Empty(m.Alertes.Surveillances);
    }

    [Fact]
    public async Task Plus_d_equivalent_en_stock_rien_a_justifier_ni_a_journaliser()
    {
        var m = Creer(new Equivalents(Eq(6, 0)));
        Assert.False((await m.Justifier.ExecuterAsync(1, null, null, Vendeur, "CAISSE-1")).Requise);
        Assert.Empty(m.Journal.Actions);
    }

    // ---- Garde des recherches réseau (côté serveur) ---------------------------------------------------------------------------------

    [Fact]
    public async Task Garde_refuse_la_recherche_sans_raison_donnee_par_ce_vendeur_pour_ce_produit()
    {
        var m = Creer(new Equivalents(Eq(6, 4)));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => m.Garde.ExigerAsync(1, Vendeur));
        Assert.Equal(RegleEquivalentAilleurs.ChampEquivalent, e.Champ);
        Assert.Contains("Équivalent 6 1 g comprimé, 4 boîte(s)", e.Message);
        m.Justifs.Recentes.Add((99, 1));   // raison d'un autre vendeur : ne vaut pas pour lui
        await Assert.ThrowsAsync<RegleMetierException>(() => m.Garde.ExigerAsync(1, Vendeur));
        m.Justifs.Recentes.Add((Vendeur, 1));
        await m.Garde.ExigerAsync(1, Vendeur);
        // Sans équivalent en stock vendable : aucune raison demandée
        await Creer(new Equivalents(Eq(6, 0))).Garde.ExigerAsync(1, Vendeur);
    }
}
