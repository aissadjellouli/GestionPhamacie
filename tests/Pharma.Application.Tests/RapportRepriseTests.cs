using Pharma.Application.Commun;
using Pharma.Application.Reprise;
using Pharma.Application.SuperAdmin;
using Pharma.Domain.Commun;
using Pharma.Domain.Reprise;

namespace Pharma.Application.Tests;

internal sealed class RapportsRepriseEnMemoire : IRapportsReprise
{
    public List<FichierRapport> Fichiers { get; } = [];
    public List<NouveauRapportReprise> Inscrits { get; } = [];
    public DonneesRapportReprise? Donnees { get; set; }
    public bool Echoue { get; set; }

    public Task EnregistrerFichiersAsync(long session, IReadOnlyList<FichierRapport> fichiers, CancellationToken ct = default)
    {
        Fichiers.AddRange(fichiers);
        return Task.CompletedTask;
    }

    public Task<DonneesRapportReprise?> DonneesAsync(long session, CancellationToken ct = default) =>
        Echoue ? throw new InvalidOperationException("panne") : Task.FromResult(Donnees);

    public Task<long> InscrireAsync(NouveauRapportReprise rapport, CancellationToken ct = default)
    {
        Inscrits.Add(rapport);
        return Task.FromResult((long)Inscrits.Count);
    }

    public Task<Page<ResumeRapportReprise>> ListerAsync(string? recherche, DemandePage page, CancellationToken ct = default) =>
        Task.FromResult(new Page<ResumeRapportReprise>([], 0, 1, 10));

    public Task<RapportReprise?> LireAsync(long id, CancellationToken ct = default) => Task.FromResult<RapportReprise?>(null);
    public Task<long?> IdDeLaSessionAsync(long session, CancellationToken ct = default)
    {
        var i = Inscrits.FindIndex(r => r.SessionId == session);
        return Task.FromResult<long?>(i >= 0 ? i + 1 : null);
    }
    public Task<string?> RejetsCsvAsync(long id, CancellationToken ct = default) => Task.FromResult<string?>(null);
}

internal sealed class EmpreintesFactices : IFichiersSourceReprise
{
    public Task<IReadOnlyList<FichierRapport>> EmpreintesAsync(string chaineConnexion, IReadOnlyList<(CibleReprise Cible, string Table)> tables, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<FichierRapport>>(tables.Select(t => new FichierRapport(RapportsReprise.Code(t.Cible), t.Table, t.Table + ".csv", 10, new string('a', 64))).ToList());
}

public class RapportRepriseTests
{
    private static SuperAdminCourant SuperAdmin(string? validee = null) => new()
    {
        Identifiant = "admin.pharma",
        Validation = validee is null ? null : new ValidationAcceptee(validee, "SMS", "06•••••512")
    };

    private static readonly DateTime Debut = new(2026, 11, 29, 8, 0, 0, DateTimeKind.Utc);

    private static DonneesRapportReprise Donnees(string statut = "charge", bool avecReleve = true, string? sha = "abc") => new(
        new SessionReprise(7, "Ancien 3.2", Debut, statut, "super admin admin.pharma", statut == "charge" ? Debut.AddHours(1) : null, statut == "charge" ? "super admin admin.pharma" : null),
        sha is null && avecReleve ? [new FichierRapport("produits", "ARTICLES", null, null, null)] : avecReleve ? [new FichierRapport("produits", "produits.csv", "produits.csv", 99, sha)] : [],
        avecReleve ? [new LectureReprise("produits", 10, 7, 3), new LectureReprise("stock", 5, 5, 0), new LectureReprise("clients", 4, 4, 0)] : [],
        new Dictionary<string, int> { ["produits"] = 7, ["stock"] = 5, ["clients"] = 4 },
        new Dictionary<string, ChargementCategorie>
        {
            ["produits"] = new(5, 2),   // 5 créés, 2 rapprochés du catalogue
            ["stock"] = new(3, 1),      // 3 lots, 1 ligne regroupée dans un lot, 1 ligne à quantité nulle
            ["clients"] = new(3, 1)     // 3 patients créés, 1 doublon de n° d'assuré
        },
        [new RejetRapport("produits", 3, "Donnée obligatoire vide : Désignation"), new RejetRapport("produits", 8, "Identifiant déjà lu"), new RejetRapport("produits", 9, "Identifiant déjà lu")],
        3,
        [new LigneVerification("Valeur du stock au prix d'achat (DA)", 1000m, 1000m, 0m), new LigneVerification("Crédits clients (DA)", 500m, 400m, -100m)],
        new Dictionary<string, int> { ["client"] = 2 },
        LotsDateAVerifier: 1, DoublonsAValider: 1, ProduitsAVerifier: 0);

    [Fact]
    public void Chaque_categorie_equilibre_lues_importees_rejetees_fusionnees_et_non_chargees()
    {
        var r = RapportsReprise.Construire(Donnees(), "charge", Debut.AddHours(1), "super admin admin.pharma");

        var produits = r.Contenu.Categories.Single(c => c.Code == "produits");
        Assert.Equal((10, 5, 3, 2, 0), (produits.Lues, produits.Importees, produits.Rejetees, produits.Fusionnees, produits.NonChargees));
        var stock = r.Contenu.Categories.Single(c => c.Code == "stock");
        Assert.Equal((5, 3, 0, 1, 1), (stock.Lues, stock.Importees, stock.Rejetees, stock.Fusionnees, stock.NonChargees));
        foreach (var c in r.Contenu.Categories) Assert.Equal(c.Lues, c.Importees + c.Rejetees + c.Fusionnees + c.NonChargees);
        Assert.Equal((19, 11, 3, 4), (r.Lues, r.Importees, r.Rejetees, r.Fusionnees));
        Assert.Equal("Ancien 3.2", r.Logiciel);
        Assert.Equal("super admin admin.pharma", r.LancePar);
    }

    [Fact]
    public void Totaux_compares_au_fichier_source_et_ecart_signale()
    {
        var r = RapportsReprise.Construire(Donnees(), "charge", Debut, null);

        var stock = r.Contenu.Totaux.Single(t => t.Indicateur.StartsWith("Valeur du stock"));
        Assert.Equal((1000m, 1000m, 0m), (stock.Source, stock.Charge, stock.Ecart));
        var dettes = r.Contenu.Totaux.Single(t => t.Indicateur.StartsWith("Crédits clients"));
        Assert.Equal((500m, 400m, -100m), (dettes.Source, dettes.Charge, dettes.Ecart));
        Assert.Contains(r.Contenu.Avertissements, a => a.Contains("Écart sur « Crédits clients"));
    }

    [Fact]
    public void Reprise_abandonnee_ne_montre_rien_de_charge()
    {
        var r = RapportsReprise.Construire(Donnees("annule"), "annule", Debut, "super admin admin.pharma");

        Assert.Equal(0, r.Importees);
        Assert.Equal(0, r.Fusionnees);
        Assert.All(r.Contenu.Totaux, t => { Assert.Null(t.Charge); Assert.Null(t.Ecart); });
        Assert.Contains(r.Contenu.Avertissements, a => a.Contains("abandonnée"));
        foreach (var c in r.Contenu.Categories) Assert.Equal(c.Lues, c.Rejetees + c.NonChargees);
    }

    [Fact]
    public void Reprise_d_avant_le_releve_le_dit_et_ne_devine_rien()
    {
        var r = RapportsReprise.Construire(Donnees(avecReleve: false), "charge", Debut, null);

        Assert.Contains(r.Contenu.Avertissements, a => a.Contains("Relevé de lecture non conservé"));
        Assert.Equal(7, r.Contenu.Categories.Single(c => c.Code == "produits").Lues);   // lignes de la zone de transit
        Assert.Equal(0, r.Contenu.Categories.Single(c => c.Code == "produits").Rejetees);
    }

    [Fact]
    public void Source_sans_fichier_n_a_pas_d_empreinte_et_le_rapport_le_signale()
    {
        var r = RapportsReprise.Construire(Donnees(sha: null), "charge", Debut, null);

        Assert.Contains(r.Contenu.Avertissements, a => a.Contains("Source sans fichier"));
        Assert.Null(r.Contenu.Fichiers.Single().Sha256);
    }

    [Fact]
    public void Aucun_message_de_controle_ni_nom_n_est_recopie_dans_le_rapport()
    {
        // Les messages de contrôle des clients citent des noms de patients : seul leur nombre figure au rapport
        var d = Donnees() with { AvertissementsControle = new Dictionary<string, int> { ["client"] = 2 } };
        var r = RapportsReprise.Construire(d, "charge", Debut, null);
        var tout = RapportsReprise.VersJson(r.Contenu) + r.RejetsCsv;

        Assert.Contains(r.Contenu.Avertissements, a => a.Contains("2 avertissement(s) de contrôle sur « client »"));
        Assert.DoesNotContain("Patient Secret", tout);
    }

    [Fact]
    public void Le_contenu_se_relit_et_les_rejets_affiches_sont_bornes_alors_que_le_csv_les_garde_tous()
    {
        var rejets = Enumerable.Range(1, RapportsReprise.RejetsAffiches + 50).Select(i => new RejetRapport("clients", i, "Donnée obligatoire vide : Nom")).ToList();
        var d = Donnees() with { Rejets = rejets, RejetsTotal = rejets.Count };
        var r = RapportsReprise.Construire(d, "charge", Debut, null);

        Assert.Equal(RapportsReprise.RejetsAffiches, r.Contenu.Rejets.Count);
        Assert.Equal(rejets.Count, r.RejetsTotal);
        Assert.Equal(rejets.Count + 1, r.RejetsCsv!.TrimEnd().Split("\r\n").Length);   // en-tête + toutes les lignes
        var relu = RapportsReprise.LireJson(RapportsReprise.VersJson(r.Contenu));
        Assert.Equal(r.Contenu.Categories, relu.Categories);
        Assert.Equal(r.Contenu.Rejets, relu.Rejets);
    }

    [Fact]
    public void Csv_des_rejets_ne_contient_que_le_numero_de_ligne_et_la_raison()
    {
        var csv = RapportsReprise.Csv([new RejetRapport("clients", 12, "Valeur ; avec \"guillemets\""), new RejetRapport("stock", null, "Indéterminé")]);

        Assert.Equal("categorie;ligne;raison\r\nclients;12;\"Valeur ; avec \"\"guillemets\"\"\"\r\nstock;;Indéterminé\r\n", csv);
    }

    // ---- Cas d'usage ----------------------------------------------------------------------------------

    [Fact]
    public async Task Rapport_inscrit_une_seule_fois_et_trace_sans_donnee_personnelle()
    {
        var (rapports, journal) = (new RapportsRepriseEnMemoire { Donnees = Donnees() }, new JournalEspion());
        var cas = new GenererRapportReprise(rapports, SuperAdmin(), journal);

        var id = await cas.ExecuterAsync(7, 1);
        var encore = await cas.ExecuterAsync(7, 1);

        Assert.Equal(id, encore);
        Assert.Single(rapports.Inscrits);
        Assert.Equal("charge", rapports.Inscrits[0].Issue);
        Assert.Equal(["reprise_rapport"], journal.Actions);
        Assert.Equal("admin.pharma", journal.Details[0]["super_admin"]);
    }

    [Fact]
    public async Task Rapport_refuse_tant_que_la_reprise_est_en_cours_et_sans_super_admin()
    {
        var rapports = new RapportsRepriseEnMemoire { Donnees = Donnees("en_cours") };

        await Assert.ThrowsAsync<RegleMetierException>(() => new GenererRapportReprise(rapports, SuperAdmin(), new JournalEspion()).ExecuterAsync(7, 1));
        await Assert.ThrowsAsync<DroitRefuseException>(() => new GenererRapportReprise(rapports, new SuperAdminCourant(), new JournalEspion()).ExecuterAsync(7, 1));
        Assert.Empty(rapports.Inscrits);
    }

    [Fact]
    public async Task Extraction_conserve_les_empreintes_des_fichiers_et_les_met_au_journal()
    {
        var (import, rapports, journal) = (new RepriseEnMemoire(), new RapportsRepriseEnMemoire(), new JournalEspion());
        var cas = new ExtraireReprise(new SourceRepriseFactice(), import, SuperAdmin(ActionsSuperAdmin.RepriseExtraire), journal, null, new EmpreintesFactices(), rapports);

        await cas.ExecuterAsync("DSN=Ancien;", "Ancien 3.2",
            [new(CibleReprise.Produits, "ARTICLES", new Dictionary<string, string> { ["ref_source"] = "CODE_ART", ["nom"] = "DESIGNATION" })], 1);

        var f = Assert.Single(rapports.Fichiers);
        Assert.Equal(("produits", "ARTICLES", new string('a', 64)), (f.Categorie, f.TableSource, f.Sha256));
        Assert.Contains("ARTICLES.csv : " + new string('a', 64), (IEnumerable<string>)journal.Details[0]["fichiers"]!);
    }

    [Fact]
    public async Task Chargement_produit_le_rapport_et_une_panne_du_rapport_ne_fait_pas_echouer_le_chargement()
    {
        var import = new RepriseEnMemoire();
        var (rapports, journal) = (new RapportsRepriseEnMemoire { Donnees = Donnees() }, new JournalEspion());
        var admin = SuperAdmin(ActionsSuperAdmin.RepriseCharger);
        var rapport = new GenererRapportReprise(rapports, admin, journal);

        await new ChargerReprise(import, admin, journal, rapport).ExecuterAsync(7, utilisateurId: 1);
        Assert.Single(rapports.Inscrits);
        Assert.Contains("reprise_rapport", journal.Actions);

        // Panne du rapport : le chargement, déjà fait, reste réussi ; l'échec est au journal (type de l'erreur seulement)
        var (import2, rapports2, journal2) = (new RepriseEnMemoire(), new RapportsRepriseEnMemoire { Donnees = Donnees(), Echoue = true }, new JournalEspion());
        var admin2 = SuperAdmin(ActionsSuperAdmin.RepriseCharger);
        await new ChargerReprise(import2, admin2, journal2, new GenererRapportReprise(rapports2, admin2, journal2)).ExecuterAsync(7, utilisateurId: 1);
        Assert.NotNull(import2.Charge);
        Assert.Empty(rapports2.Inscrits);
        Assert.Contains("reprise_rapport_echec", journal2.Actions);
        Assert.Equal("InvalidOperationException", journal2.Details[^1]["erreur"]);
    }
}
