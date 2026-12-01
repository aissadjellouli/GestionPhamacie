using Pharma.Application.Chifa;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>Factures signées de CHIFA-Officine en mémoire (lot B) : exclusion refusée si rapprochée ou déjà exclue, comme la requête SQL.</summary>
internal sealed class FacturesChifaOfficineEnMemoire : IFacturesChifaOfficine
{
    public Dictionary<string, FactureChifaOfficine> Factures { get; } = [];
    public CopieStockLue? DerniereCopie { get; private set; }
    public FiltreFacturesChifaOfficine? DernierFiltre { get; private set; }

    public static FactureChifaOfficine Facture(string numero, long? venteId = null, DateTime? exclueLe = null) =>
        new(numero, new DateOnly(2026, 11, 20), null, "001226", null, "CNAS", 1, 2, 300, 60, 240, "Aucune Majoration", 0, 5, 245, venteId,
            venteId is null ? null : "T-1", exclueLe, exclueLe is null ? null : "Titulaire", null, exclueLe is null ? null : "Autre : essai", false,
            new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc));

    public Task<LectureChifaOfficine> EnregistrerAsync(CopieStockLue copie, long utilisateurId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        DerniereCopie = copie;
        var nouvelles = copie.Factures.Count(f => !Factures.ContainsKey(f.Numero));
        foreach (var f in copie.Factures) Factures.TryAdd(f.Numero, Facture(f.Numero));
        return Task.FromResult(new LectureChifaOfficine(1, DateTime.UtcNow, "Titulaire", copie.Fichier, copie.Octets, copie.CopieDuUtc,
            copie.Factures.Count, copie.Factures.Sum(f => f.Lignes.Count), nouvelles, 0, copie.Ignorees));
    }
    public Task<LectureChifaOfficine?> DerniereLectureAsync(CancellationToken ct = default) => Task.FromResult<LectureChifaOfficine?>(null);
    public Task<Page<FactureChifaOfficine>> ListerAsync(FiltreFacturesChifaOfficine filtre, DemandePage page, CancellationToken ct = default)
    {
        DernierFiltre = filtre;
        var l = Factures.Values.ToList();
        return Task.FromResult(new Page<FactureChifaOfficine>(l, l.Count, page.Page, page.Taille));
    }
    public Task<SyntheseChifaOfficine> SyntheseAsync(string? mois, CancellationToken ct = default) =>
        Task.FromResult(new SyntheseChifaOfficine(Factures.Values.Count(f => f.VenteId is null && f.ExclueLe is null), 0));
    public Task<FactureChifaOfficine?> LireAsync(string numero, CancellationToken ct = default) => Task.FromResult(Factures.GetValueOrDefault(numero));
    public Task<IReadOnlyList<LigneFactureChifaOfficine>> LignesAsync(string numero, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LigneFactureChifaOfficine>>([]);
    public Task<bool> ExclureAsync(string numero, string motifCode, string? texte, long utilisateurId, CancellationToken ct = default)
    {
        if (!Factures.TryGetValue(numero, out var f) || f.ExclueLe is not null || f.VenteId is not null) return Task.FromResult(false);
        Factures[numero] = f with { ExclueLe = DateTime.UtcNow, ExclusionCode = motifCode, Exclusion = texte is null ? motifCode : $"Autre : {texte}" };
        return Task.FromResult(true);
    }
    public Task<bool> RetablirAsync(string numero, CancellationToken ct = default)
    {
        if (!Factures.TryGetValue(numero, out var f) || f.ExclueLe is null) return Task.FromResult(false);
        Factures[numero] = f with { ExclueLe = null, ExclusionCode = null, Exclusion = null };
        return Task.FromResult(true);
    }
}

internal sealed class LecteurCopieFactice(string? chemin) : ILecteurCopieStockChifa
{
    public int Lectures { get; private set; }
    public string? Chemin => chemin;
    /// <summary>Appelé à la fin de la lecture (ex. : le poste abandonne la requête juste après la lecture OleDb).</summary>
    public Action? ApresLecture { get; set; }
    /// <summary>Doublons de n° écartés par le lecteur (comptés dans les ignorées).</summary>
    public int Doublons { get; set; }
    public Task<CopieStockLue> LireAsync(CancellationToken ct = default)
    {
        Lectures++;
        ApresLecture?.Invoke();
        return Task.FromResult(new CopieStockLue("STOCK.mdb", 2048, new DateTime(2026, 12, 1, 7, 0, 0, DateTimeKind.Utc), new string('a', 64),
            [new FactureSignee("00042126", new DateOnly(2026, 11, 20), null, null, null, "CNAS", 300, 60, 240, null, 0, 5, 245,
                [new LigneFactureSignee("07607", 150, 2, 30, 300, 60, 240)])], 1 + Doublons, Doublons));
    }
}

/// <summary>« CHIFA non traitées » (lot B, 2026-12-01) : droits, lecture journalisée, exclusion et rétablissement, filtres.</summary>
public class FacturesChifaOfficineTests
{
    private static (FacturesChifaOfficineService Service, FacturesChifaOfficineEnMemoire Factures, LecteurCopieFactice Lecteur, JournalEspion Journal) Cas(
        string? chemin = @"\\serveur-chifa\copie\STOCK.mdb", params string[] droits)
    {
        var factures = new FacturesChifaOfficineEnMemoire();
        var lecteur = new LecteurCopieFactice(chemin);
        var journal = new JournalEspion();
        var d = droits.Length == 0 ? ["caisse.vendre", "chifa.importer", "chifa.exclure"] : droits;
        return (new FacturesChifaOfficineService(factures, lecteur, new DroitsFactices(d), journal), factures, lecteur, journal);
    }

    [Fact]
    public async Task Lire_la_copie_exige_le_droit_d_importer_et_journalise()
    {
        var (sansDroit, _, lecteurSans, _) = Cas(droits: "caisse.vendre");
        await Assert.ThrowsAsync<DroitRefuseException>(() => sansDroit.LireCopieAsync(1));
        Assert.Equal(0, lecteurSans.Lectures);

        var (service, factures, lecteur, journal) = Cas();
        var l = await service.LireCopieAsync(1);
        Assert.Equal(1, lecteur.Lectures);
        Assert.Equal((1, 1, 1), (l.Factures, l.Nouvelles, l.Ignorees));
        Assert.True(factures.Factures.ContainsKey("00042126"));
        Assert.Equal([FacturesChifaOfficineService.ActionLecture], journal.Actions);
        Assert.Equal("STOCK.mdb", journal.Details[0]["fichier"]);
        Assert.Equal(new string('a', 64), journal.Details[0]["sha256"]);
    }

    [Fact]
    public async Task Lecture_abandonnee_par_le_poste_apres_la_lecture_aboutit_et_est_journalisee()
    {
        var (service, factures, lecteur, journal) = Cas();
        using var requete = new CancellationTokenSource();
        lecteur.ApresLecture = requete.Cancel;   // poste fermé ou délai dépassé pendant la lecture
        var l = await service.LireCopieAsync(1, requete.Token);
        Assert.True(requete.IsCancellationRequested);
        Assert.Equal(1, l.Nouvelles);
        Assert.NotNull(factures.DerniereCopie);
        Assert.Equal([FacturesChifaOfficineService.ActionLecture], journal.Actions);
        Assert.True(FacturesChifaOfficineService.DelaiEnregistrement > TimeSpan.Zero);
    }

    [Fact]
    public async Task Doublons_comptes_et_journalises()
    {
        var (service, _, lecteur, journal) = Cas();
        lecteur.Doublons = 2;
        var l = await service.LireCopieAsync(1);
        Assert.Equal(3, l.Ignorees);   // 1 ignorée + 2 doublons (déjà comptés par le lecteur)
        Assert.Equal(2, journal.Details[0]["doublons"]);
    }

    [Fact]
    public async Task Copie_non_reglee_refus_clair_sans_lecture()
    {
        var (service, _, lecteur, journal) = Cas(chemin: null);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => service.LireCopieAsync(1));
        Assert.Contains("Chifa:CopieStock", e.Message);
        Assert.Equal(0, lecteur.Lectures);
        Assert.Empty(journal.Actions);
        var (reglee, fichier, _) = await service.EtatAsync(1);
        Assert.False(reglee);
        Assert.Null(fichier);
    }

    [Fact]
    public async Task Etat_donne_le_nom_du_fichier_seulement()
    {
        var (service, _, _, _) = Cas();
        var (reglee, fichier, derniere) = await service.EtatAsync(1);
        Assert.True(reglee);
        Assert.Equal("STOCK.mdb", fichier);   // jamais le chemin réseau complet
        Assert.Null(derniere);
    }

    [Fact]
    public async Task Exclure_puis_retablir_avec_motif_journalises()
    {
        var (service, factures, _, journal) = Cas();
        factures.Factures["00042126"] = FacturesChifaOfficineEnMemoire.Facture("00042126");
        await service.ExclureAsync(" 00042126 ", "autre", "Facture de test dans CHIFA", 1);
        Assert.NotNull(factures.Factures["00042126"].ExclueLe);
        Assert.Equal(FacturesChifaOfficineService.ActionExclure, journal.Actions[^1]);
        Assert.Equal("00042126", journal.Details[^1]["facture_chifa"]);
        Assert.Equal("Autre : Facture de test dans CHIFA", journal.Details[^1]["motif"]);

        await service.RetablirAsync("00042126", 1);
        Assert.Null(factures.Factures["00042126"].ExclueLe);
        Assert.Equal(FacturesChifaOfficineService.ActionRetablir, journal.Actions[^1]);
    }

    [Fact]
    public async Task Exclusion_refusee_sans_droit_sans_motif_ou_facture_deja_traitee()
    {
        var (sansDroit, f1, _, _) = Cas(droits: "caisse.vendre");
        f1.Factures["00042126"] = FacturesChifaOfficineEnMemoire.Facture("00042126");
        await Assert.ThrowsAsync<DroitRefuseException>(() => sansDroit.ExclureAsync("00042126", "autre", "x", 1));

        var (service, factures, _, journal) = Cas();
        factures.Factures["00042126"] = FacturesChifaOfficineEnMemoire.Facture("00042126");
        factures.Factures["00043126"] = FacturesChifaOfficineEnMemoire.Facture("00043126", venteId: 7);
        factures.Factures["00044126"] = FacturesChifaOfficineEnMemoire.Facture("00044126", exclueLe: DateTime.UtcNow);
        Assert.Equal("motif", (await Assert.ThrowsAsync<RegleMetierException>(() => service.ExclureAsync("00042126", null, null, 1))).Champ);
        Assert.Equal("motif_texte", (await Assert.ThrowsAsync<RegleMetierException>(() => service.ExclureAsync("00042126", "autre", "  ", 1))).Champ);
        Assert.Contains("T-1", (await Assert.ThrowsAsync<RegleMetierException>(() => service.ExclureAsync("00043126", "autre", "x", 1))).Message);
        Assert.Contains("déjà exclue", (await Assert.ThrowsAsync<RegleMetierException>(() => service.ExclureAsync("00044126", "autre", "x", 1))).Message);
        Assert.Contains("8 chiffres", (await Assert.ThrowsAsync<RegleMetierException>(() => service.ExclureAsync("ABC", "autre", "x", 1))).Message);
        Assert.Contains("n’est pas exclue", (await Assert.ThrowsAsync<RegleMetierException>(() => service.RetablirAsync("00042126", 1))).Message);
        Assert.Empty(journal.Actions);
    }

    [Fact]
    public async Task Liste_filtre_mois_et_etat_normalises()
    {
        var (service, factures, _, _) = Cas();
        await service.ListerAsync(new FiltreFacturesChifaOfficine("  0004  ", " 2026-11 ", "EXCLUES"), new DemandePage(), 1);
        Assert.Equal(new FiltreFacturesChifaOfficine("0004", "2026-11", FiltreFacturesChifaOfficine.Exclues), factures.DernierFiltre);
        await service.ListerAsync(new FiltreFacturesChifaOfficine(null, "", "inconnu"), new DemandePage(), 1);
        Assert.Equal(new FiltreFacturesChifaOfficine(null, null, FiltreFacturesChifaOfficine.NonTraitees), factures.DernierFiltre);
        await Assert.ThrowsAsync<RegleMetierException>(() => service.ListerAsync(new FiltreFacturesChifaOfficine(null, "11/2026", null!), new DemandePage(), 1));
        var (sansDroit, _, _, _) = Cas(droits: "chifa.importer");
        await Assert.ThrowsAsync<DroitRefuseException>(() => sansDroit.ListerAsync(new FiltreFacturesChifaOfficine(null, null), new DemandePage(), 1));
    }

    [Fact]
    public void Empreinte_stable_et_sensible_au_contenu()
    {
        FactureSignee F(string etat) => new("00042126", new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 19), "001226", etat, "CNAS", 300, 60, 240,
            "Aucune Majoration", 0, 5, 245, [new LigneFactureSignee("07607", 150, 2, 30, 300, 60, 240)]);
        Assert.Equal(F("E").Empreinte(), F("E").Empreinte());
        Assert.NotEqual(F("E").Empreinte(), F("O").Empreinte());   // bordereau clos ou changé : facture mise à jour
        Assert.Matches("^[0-9a-f]{64}$", F("E").Empreinte());
    }
}

/// <summary>Produits du contrôle avant signature, en mémoire.</summary>
internal sealed class ProduitsControleEnMemoire(params ProduitControleChifa[] produits) : IProduitsControleChifa
{
    public DateOnly? Jour { get; private set; }
    public Task<IReadOnlyList<ProduitControleChifa>> LireAsync(IReadOnlyCollection<long> produitIds, DateOnly aujourdhui, CancellationToken ct = default)
    {
        Jour = aujourdhui;
        return Task.FromResult<IReadOnlyList<ProduitControleChifa>>(produits.Where(p => produitIds.Contains(p.ProduitId)).ToList());
    }
}

/// <summary>Contrôle de notre vente avant la signature dans CHIFA-Officine (lot B) : droit de vendre, bornes, jour de l'horloge.</summary>
public class ControlerVenteChifaTests
{
    [Fact]
    public async Task Controle_exige_le_droit_de_vendre_et_lit_le_stock_du_jour()
    {
        var produits = new ProduitsControleEnMemoire(new ProduitControleChifa(1, "DOLIPRANE", true, 100, "07607", true, "DOLIPRANE 1G", 3));
        var horloge = new HorlogeFixe(new DateOnly(2026, 12, 1));
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new ControlerVenteChifa(produits, new DroitsFactices(), horloge).ExecuterAsync([new LigneControleChifa(1, 1, 100)], 1));

        var controle = new ControlerVenteChifa(produits, new DroitsFactices("caisse.vendre"), horloge);
        var r = await controle.ExecuterAsync([new LigneControleChifa(1, 2, 100), new LigneControleChifa(1, 2, 100)], 1);
        Assert.Equal(new DateOnly(2026, 12, 1), produits.Jour);
        var ligne = Assert.Single(r);
        Assert.Equal(4, ligne.Quantite);   // deux lots du même produit regroupés
        Assert.True(ligne.Rouge);          // 4 vendues, 3 en stock
        Assert.Empty(await controle.ExecuterAsync([], 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => controle.ExecuterAsync([new LigneControleChifa(1, -1, 100)], 1));
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            controle.ExecuterAsync(Enumerable.Range(1, ControlerVenteChifa.LignesMax + 1).Select(i => new LigneControleChifa(i, 1, 1)).ToList(), 1));
    }
}
