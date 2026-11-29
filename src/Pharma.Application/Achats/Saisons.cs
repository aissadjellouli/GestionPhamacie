using System.Globalization;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Securite;
using Pharma.Domain.Achats;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Achats;

// ---- Commandes intelligentes selon les saisons (script 191) ------------------------------------------------------------------
// Règles : docs/regles-metier.md, « Commandes saisonnières ». Le calcul se fonde sur les ventes de l'officine ; sans historique suffisant,
// sur un coefficient réglé par famille de produits ; sans l'un ni l'autre, aucune suggestion saisonnière (jamais de valeur inventée).

public sealed record CorrectionSaison(string SaisonCode, int AnneeHegirienne, DateOnly JourEvenement);

/// <summary>Famille de produits : catégorie (« categorie ») ou classe suivie (« classe »).</summary>
public sealed record FamilleProduit(string Type, string Code, string Libelle, int Produits)
{
    public const string Categorie = "categorie";
    public const string Classe = "classe";
}

public sealed record CoefficientFamille(string SaisonCode, string Type, string Code, decimal Coefficient);

/// <summary>Famille avec son coefficient réglé pour une saison (null : aucun).</summary>
public sealed record FamilleCoefficient(string Type, string Code, string Libelle, int Produits, decimal? Coefficient);

/// <summary>Délai standard du grossiste et stock de sécurité (parametre_alerte) : le délai sert à mesurer l'excédent du délai d'un produit (avance) ; l'horizon du besoin est réglé à part.</summary>
public sealed record ReglagesStockSaison(int DelaiJours, int SecuriteJours);

/// <summary>
/// Produit vendu sur les 365 derniers jours, avec ce que le calcul saisonnier doit savoir de lui. <paramref name="Ventes"/> : boîtes vendues sur la
/// période observée ; <paramref name="JoursObservation"/> : jours depuis sa première vente, au plus 365 ; <paramref name="RuptureLaPlusLongueJours"/> :
/// rupture retenue pour l'avance (chez tous ses grossistes en même temps s'il en a plusieurs) ; <paramref name="Grossistes"/> : grossistes qui le connaissent.
/// </summary>
public sealed record ProduitPlanifie(
    long ProduitId, string Nom, string Categorie, IReadOnlyList<string> Classes, decimal Ventes, int JoursObservation, int Stock, int EnCours,
    int? DelaiGrossisteJours, int RuptureLaPlusLongueJours, int Grossistes = 1)
{
    /// <summary>Consommation moyenne par jour (boîtes) ; null si le produit est trop récent (moins de 60 jours de ventes).</summary>
    public decimal? ConsoJour => RegleSaisonniere.ConsommationJour(Ventes, JoursObservation);
}

/// <summary>Période d'une saison passée et ses 12 mois de référence (365 jours qui se terminent à la fin de la saison).</summary>
public sealed record FenetreHistorique(int Index, DateOnly Debut, DateOnly Fin, DateOnly DebutReference);

/// <summary>Boîtes vendues d'un produit pendant une saison passée et pendant ses 12 mois de référence.</summary>
public sealed record VentesFenetre(long ProduitId, int Index, decimal VentesSaison, decimal VentesReference, DateOnly? PremiereVente);

public sealed record DernierAchatProduit(long ProduitId, decimal? PrixHt, long? FournisseurId, string? Fournisseur);

/// <summary>Port des réglages et des données du calcul saisonnier (PostgreSQL : <c>SaisonsSql</c>).</summary>
public interface ISaisons
{
    Task<ParametresSaisons> ParametresAsync(CancellationToken ct = default);
    Task<ReglagesStockSaison> ReglagesStockAsync(CancellationToken ct = default);
    Task<IReadOnlyList<DefinitionSaison>> SaisonsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<CorrectionSaison>> CorrectionsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<CoefficientFamille>> CoefficientsFamilleAsync(CancellationToken ct = default);
    Task<IReadOnlyList<FamilleProduit>> FamillesAsync(CancellationToken ct = default);

    /// <summary>Produits actifs, non bloqués à l'achat, vendus sur les 365 derniers jours (boîtes vendues et jours d'observation ; la consommation moyenne en découle).</summary>
    Task<IReadOnlyList<ProduitPlanifie>> ProduitsAsync(ParametresSaisons parametres, CancellationToken ct = default);
    /// <summary>Jour de la première vente validée de l'officine ; null sans aucune vente.</summary>
    Task<DateOnly?> PremiereVenteOfficineAsync(CancellationToken ct = default);
    /// <summary>Ventes par produit pour chaque fenêtre ; seuls les produits vendus sur la période de référence y figurent.</summary>
    Task<IReadOnlyList<VentesFenetre>> HistoriqueAsync(IReadOnlyList<FenetreHistorique> fenetres, CancellationToken ct = default);
    Task<IReadOnlyList<DernierAchatProduit>> DerniersAchatsAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default);

    Task EnregistrerParametresAsync(ParametresSaisons parametres, CancellationToken ct = default);
    Task EnregistrerSaisonAsync(DefinitionSaison saison, CancellationToken ct = default);
    Task EnregistrerCorrectionAsync(CorrectionSaison correction, long utilisateurId, CancellationToken ct = default);
    Task SupprimerCorrectionAsync(string saisonCode, int anneeHegirienne, CancellationToken ct = default);
    Task RemplacerCoefficientsAsync(string saisonCode, IReadOnlyList<CoefficientFamille> coefficients, CancellationToken ct = default);
}

/// <summary>Coefficient d'un produit pour une année passée (année du début de la saison).</summary>
public sealed record CoefficientAnnuel(int Annee, decimal Valeur);

/// <summary>
/// Coefficients annuels par saison et par produit, gardés en mémoire : leur calcul parcourt les ventes de plusieurs années. La clé change
/// avec le jour, les réglages ou les dates des saisons ; un seul calcul à la fois.
/// </summary>
public sealed class CacheHistoriqueSaisons
{
    private readonly SemaphoreSlim verrou = new(1, 1);
    private string? cle;
    private IReadOnlyDictionary<string, IReadOnlyDictionary<long, IReadOnlyList<CoefficientAnnuel>>>? valeurs;

    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<long, IReadOnlyList<CoefficientAnnuel>>>> ObtenirAsync(
        string signature,
        Func<Task<IReadOnlyDictionary<string, IReadOnlyDictionary<long, IReadOnlyList<CoefficientAnnuel>>>>> calculer, CancellationToken ct)
    {
        await verrou.WaitAsync(ct);
        try
        {
            if (cle != signature || valeurs is null)
            {
                valeurs = await calculer();
                cle = signature;
            }
            return valeurs;
        }
        finally { verrou.Release(); }
    }
}

/// <summary>Produit à renforcer pour une saison : quantité, coefficient et explication du calcul.</summary>
public sealed record ProduitSaisonnier(
    long ProduitId, string Produit, string SaisonCode, string Saison, int Stock, int EnCours, decimal ConsoJour, decimal Coefficient,
    string SourceCoefficient, int HorizonJours, int Quantite, int AvanceJours, DateOnly DebutPreparation, bool PreparationCommencee, string Explication);

/// <summary>Saison suivie : prochaine occurrence non terminée et ce qu'elle demande.</summary>
public sealed record SaisonSuivie(
    string Code, string Libelle, DateOnly Debut, DateOnly Fin, bool Corrigee, string Delai, int ARenforcer, int ARenforcerPlusTard, int SansCoefficient,
    int TropRecents = 0)
{
    /// <summary>Phrase d'alerte (« Ramadan dans 4 semaines : 12 produits à renforcer ») ; vide s'il n'y a rien à renforcer maintenant.</summary>
    public string? Alerte => ARenforcer > 0 ? RegleSaisonniere.Alerte(Libelle, Delai, ARenforcer) : null;
}

public sealed record PlanSaisonnier(IReadOnlyList<SaisonSuivie> Saisons, IReadOnlyList<ProduitSaisonnier> Produits)
{
    public static readonly PlanSaisonnier Vide = new([], []);
}

/// <summary>
/// Calcule le plan saisonnier du jour. Pour chaque saison active dont la prochaine occurrence commence dans les 120 jours, et chaque produit vendu :
/// coefficient (ventes de l'officine, sinon famille réglée, sinon rien), avance du produit, besoin prévu, quantité à commander.
/// Un produit sans coefficient n'a aucune suggestion saisonnière (compté dans <see cref="SaisonSuivie.SansCoefficient"/>) ; un produit vendu depuis moins
/// de 60 jours non plus (<see cref="SaisonSuivie.TropRecents"/>) ; un coefficient d'au plus 1 ne demande aucun renfort. Besoin prévu = consommation
/// moyenne par jour sur les 365 derniers jours (ou la période disponible, 60 jours au moins) × coefficient × horizon réglé (30 jours).
/// </summary>
public sealed class CalculerPlanSaisonnier(ISaisons saisons, IHorloge horloge, CacheHistoriqueSaisons cache)
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Première occurrence de la saison qui n'est pas terminée (en cours ou à venir) ; null si le calendrier n'en donne aucune.</summary>
    public static FenetreSaison? ProchaineFenetre(DefinitionSaison s, DateOnly aujourdhui, IReadOnlyDictionary<int, DateOnly>? corrections) =>
        CalendrierSaisons.Fenetres(s, aujourdhui, aujourdhui.AddDays(800), corrections).FirstOrDefault(f => f.Fin >= aujourdhui);

    public async Task<PlanSaisonnier> ExecuterAsync(CancellationToken ct = default)
    {
        var aujourdhui = horloge.Aujourdhui;
        var actives = (await saisons.SaisonsAsync(ct)).Where(s => s.Actif).OrderBy(s => s.Ordre).ThenBy(s => s.Libelle).ToList();
        if (actives.Count == 0) return PlanSaisonnier.Vide;
        var p = await saisons.ParametresAsync(ct);
        var corrections = (await saisons.CorrectionsAsync(ct)).GroupBy(c => c.SaisonCode)
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<int, DateOnly>)g.ToDictionary(c => c.AnneeHegirienne, c => c.JourEvenement));

        var aTraiter = new List<(DefinitionSaison Saison, FenetreSaison Fenetre)>();
        foreach (var s in actives)
            if (ProchaineFenetre(s, aujourdhui, corrections.GetValueOrDefault(s.Code)) is { } f
                && f.Debut.DayNumber - aujourdhui.DayNumber <= RegleSaisonniere.AvanceMaxJours)
                aTraiter.Add((s, f));
        if (aTraiter.Count == 0) return PlanSaisonnier.Vide;

        var stock = await saisons.ReglagesStockAsync(ct);
        var produits = await saisons.ProduitsAsync(p, ct);
        var familles = (await saisons.FamillesAsync(ct)).ToDictionary(f => (f.Type, f.Code), f => f.Libelle);
        var coefficientsFamille = (await saisons.CoefficientsFamilleAsync(ct)).ToDictionary(c => (c.SaisonCode, c.Type, c.Code), c => c.Coefficient);
        var historique = await HistoriqueAsync(aTraiter.Select(x => x.Saison).ToList(), p, aujourdhui, corrections, ct);

        var lignes = new List<ProduitSaisonnier>();
        var suivies = new List<SaisonSuivie>();
        foreach (var (s, f) in aTraiter)
        {
            var avanceBase = s.AvanceJours ?? p.AvanceDefautJours;
            var sansCoefficient = 0;
            var tropRecents = 0;
            var surSaison = new List<ProduitSaisonnier>();
            var annuels = historique.GetValueOrDefault(s.Code);
            foreach (var x in produits)
            {
                if (x.ConsoJour is not { } conso) { tropRecents++; continue; }   // moins de 60 jours de ventes : aucune suggestion saisonnière
                var annees = annuels?.GetValueOrDefault(x.ProduitId) ?? [];
                var (coefFamille, nomFamille) = CoefficientDeFamille(s.Code, x, coefficientsFamille, familles);
                var retenu = RegleSaisonniere.Retenir(annees.Select(a => a.Valeur).ToList(), coefFamille, nomFamille, p);
                if (retenu is null) { sansCoefficient++; continue; }
                if (retenu.Valeur <= 1m) continue;   // la saison ne demande aucun renfort

                var delai = x.DelaiGrossisteJours ?? stock.DelaiJours;
                var horizon = p.HorizonJours;
                var besoin = RegleSaisonniere.Besoin(conso, retenu.Valeur, horizon);
                var quantite = RegleSaisonniere.Quantite(besoin, x.Stock, x.EnCours);
                if (quantite == 0) continue;

                var avance = RegleSaisonniere.Avance(avanceBase, x.RuptureLaPlusLongueJours, delai, stock.DelaiJours, p);
                var debutPreparation = RegleSaisonniere.DebutPreparation(f.Debut, avance);
                surSaison.Add(new ProduitSaisonnier(x.ProduitId, x.Nom, s.Code, s.Libelle, x.Stock, x.EnCours, conso, retenu.Valeur,
                    retenu.Source, horizon, quantite, avance, debutPreparation, aujourdhui >= debutPreparation,
                    Expliquer(s.Libelle, f, retenu, annees, x, conso, stock, delai, horizon, besoin, quantite, avanceBase, avance, debutPreparation, p)));
            }
            lignes.AddRange(surSaison);
            suivies.Add(new SaisonSuivie(s.Code, s.Libelle, f.Debut, f.Fin, f.Corrigee, RegleSaisonniere.Delai(aujourdhui, f.Debut, f.Fin),
                surSaison.Count(l => l.PreparationCommencee), surSaison.Count(l => !l.PreparationCommencee), sansCoefficient, tropRecents));
        }
        return new PlanSaisonnier(suivies, lignes);
    }

    /// <summary>Coefficient réglé pour la famille du produit : la classe suivie (plus précise), la plus forte si plusieurs, sinon la catégorie.</summary>
    private static (decimal? Coefficient, string? Famille) CoefficientDeFamille(string saison, ProduitPlanifie x,
        IReadOnlyDictionary<(string, string, string), decimal> coefficients, IReadOnlyDictionary<(string, string), string> libelles)
    {
        decimal? meilleur = null;
        string? nom = null;
        foreach (var classe in x.Classes)
            if (coefficients.TryGetValue((saison, FamilleProduit.Classe, classe), out var c) && (meilleur is null || c > meilleur))
                (meilleur, nom) = (c, libelles.GetValueOrDefault((FamilleProduit.Classe, classe), classe));
        if (meilleur is not null) return (meilleur, nom);
        return coefficients.TryGetValue((saison, FamilleProduit.Categorie, x.Categorie), out var cat)
            ? (cat, libelles.GetValueOrDefault((FamilleProduit.Categorie, x.Categorie), x.Categorie))
            : (null, null);
    }

    /// <summary>Coefficients annuels par saison et par produit (les plus récentes années d'abord), depuis le cache du jour.</summary>
    private async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<long, IReadOnlyList<CoefficientAnnuel>>>> HistoriqueAsync(
        IReadOnlyList<DefinitionSaison> definitions, ParametresSaisons p, DateOnly aujourdhui,
        IReadOnlyDictionary<string, IReadOnlyDictionary<int, DateOnly>> corrections, CancellationToken ct)
    {
        var fenetres = new List<(int Index, string Saison, FenetreSaison Fenetre)>();
        foreach (var s in definitions)
        {
            var passees = CalendrierSaisons.Fenetres(s, aujourdhui.AddDays(-366 * (p.AnneesHistorique + 1)), aujourdhui.AddDays(-1), corrections.GetValueOrDefault(s.Code))
                .Where(f => f.Fin < aujourdhui).OrderByDescending(f => f.Debut).Take(p.AnneesHistorique);
            foreach (var f in passees) fenetres.Add((fenetres.Count, s.Code, f));
        }
        var signature = string.Join('|', fenetres.Select(f => $"{f.Saison}:{f.Fenetre.Debut:yyyyMMdd}:{f.Fenetre.Fin:yyyyMMdd}"))
            + $"#{aujourdhui:yyyyMMdd}#{p.VentesMinReference}#{p.AnneesHistorique}";
        return await cache.ObtenirAsync(signature, async () =>
        {
            var resultat = new Dictionary<string, Dictionary<long, List<CoefficientAnnuel>>>();
            if (fenetres.Count == 0) return Convertir(resultat);
            var premiereOfficine = await saisons.PremiereVenteOfficineAsync(ct);
            var ventes = await saisons.HistoriqueAsync(
                fenetres.Select(f => new FenetreHistorique(f.Index, f.Fenetre.Debut, f.Fenetre.Fin, f.Fenetre.Fin.AddDays(1 - RegleSaisonniere.JoursReference))).ToList(), ct);
            foreach (var v in ventes)
            {
                var (_, saison, fenetre) = fenetres[v.Index];
                var debutReference = fenetre.Fin.AddDays(1 - RegleSaisonniere.JoursReference);
                if (!RegleSaisonniere.HistoriqueSuffisant(premiereOfficine, v.PremiereVente, debutReference, v.VentesReference, p.VentesMinReference)) continue;
                if (RegleSaisonniere.CoefficientAnnee(v.VentesSaison, fenetre.Jours, v.VentesReference) is not { } coefficient) continue;
                if (!resultat.TryGetValue(saison, out var parProduit)) resultat[saison] = parProduit = [];
                if (!parProduit.TryGetValue(v.ProduitId, out var liste)) parProduit[v.ProduitId] = liste = [];
                liste.Add(new CoefficientAnnuel(fenetre.Debut.Year, coefficient));
            }
            return Convertir(resultat);
        }, ct);

        static IReadOnlyDictionary<string, IReadOnlyDictionary<long, IReadOnlyList<CoefficientAnnuel>>> Convertir(Dictionary<string, Dictionary<long, List<CoefficientAnnuel>>> d) =>
            d.ToDictionary(s => s.Key, s => (IReadOnlyDictionary<long, IReadOnlyList<CoefficientAnnuel>>)s.Value.ToDictionary(
                p => p.Key, p => (IReadOnlyList<CoefficientAnnuel>)p.Value.OrderByDescending(a => a.Annee).ToList()));
    }

    private static string Nombre(decimal v, string format = "0.##") => v.ToString(format, Fr);

    /// <summary>Explication du calcul, en français, pour l'infobulle de la liste « À commander » : aucune donnée de patient.</summary>
    private static string Expliquer(string saison, FenetreSaison f, CoefficientRetenu c, IReadOnlyList<CoefficientAnnuel> annees, ProduitPlanifie x,
        decimal conso, ReglagesStockSaison stock, int delai, int horizon, int besoin, int quantite, int avanceBase, int avance, DateOnly debutPreparation,
        ParametresSaisons p)
    {
        var origine = c.Source == RegleSaisonniere.SourceHistorique
            ? $"d’après les ventes de l’officine (ventes de la saison par jour ÷ ventes moyennes par jour de l’année), moyenne de {c.Annees} " +
              $"{(c.Annees > 1 ? "années" : "année")} : {string.Join(", ", annees.Take(c.Annees).Select(a => $"{a.Annee} ×{Nombre(a.Valeur)}"))}"
            : $"coefficient réglé pour la famille « {c.Famille} » (historique de ventes insuffisant)";
        var borne = c.Borne ? $", ramené de {Nombre(c.Brut)} à la borne {Nombre(c.Valeur)}" : "";
        var rupture = Math.Clamp(x.RuptureLaPlusLongueJours, 0, Math.Max(0, p.RupturePlafondJours));
        var exces = Math.Max(0, delai - stock.DelaiJours);
        var raisons = new List<string>();
        if (rupture > 0)
            raisons.Add(x.Grossistes > 1 ? $"+{rupture} j : rupture chez tous ses grossistes en même temps" : $"+{rupture} j : rupture chez son grossiste");
        if (exces > 0) raisons.Add($"+{exces} j : délai du grossiste long");
        return $"{saison} du {f.Debut:dd/MM/yyyy} au {f.Fin:dd/MM/yyyy}. Coefficient {Nombre(c.Valeur)} {origine}{borne}. "
            + $"Consommation moyenne {Nombre(conso)} boîte par jour ({Nombre(x.Ventes)} boîtes vendues sur {x.JoursObservation} jours"
            + (x.JoursObservation < RegleSaisonniere.JoursReference ? ", période disponible du produit" : "") + $") × {Nombre(c.Valeur)} sur {horizon} jours = {besoin} boîtes ; "
            + $"moins le stock ({x.Stock}) et les commandes en cours ({x.EnCours}) = {quantite} à commander. "
            + $"Préparation dès le {debutPreparation:dd/MM/yyyy} (avance {avance} jours : {avanceBase} d’avance de la saison"
            + (raisons.Count > 0 ? $", {string.Join(", ", raisons)}" : "") + ").";
    }
}

/// <summary>
/// Liste « À commander » complétée par la saison : les produits à renforcer s'ajoutent aux ruptures et stocks critiques (état « saison »),
/// et un produit déjà à commander voit sa quantité relevée à celle de la saison si elle est plus grande (jamais abaissée). Un produit
/// bloqué à l'achat n'est jamais suggéré. La saison ne compte que pour les produits dont la préparation a commencé.
/// </summary>
public sealed class SuggestionsSaisonnieres(IAchats achats, ISaisons saisons, CalculerPlanSaisonnier plan)
{
    public const string EtatSaison = "saison";

    public async Task<IReadOnlyList<SuggestionCommande>> ListerAsync(CancellationToken ct = default) => (await ListerAvecPlanAsync(ct)).Suggestions;

    public async Task<(IReadOnlyList<SuggestionCommande> Suggestions, PlanSaisonnier Plan)> ListerAvecPlanAsync(CancellationToken ct = default)
    {
        var habituelles = await achats.SuggestionsAsync(ct);
        var calcul = await plan.ExecuterAsync(ct);
        // Une seule ligne par produit : la saison qui demande le plus
        var retenus = calcul.Produits.Where(x => x.PreparationCommencee)
            .GroupBy(x => x.ProduitId).Select(g => g.OrderByDescending(x => x.Quantite).ThenBy(x => x.SaisonCode, StringComparer.Ordinal).First())
            .ToDictionary(x => x.ProduitId);
        if (retenus.Count == 0) return (habituelles, calcul);

        var liste = new List<SuggestionCommande>();
        foreach (var h in habituelles)
        {
            if (retenus.Remove(h.ProduitId, out var s))
                liste.Add(s.Quantite > h.QteSuggeree
                    ? h with { QteSuggeree = s.Quantite, Saison = s.Saison, Explication = s.Explication, QteHabituelle = h.QteSuggeree }
                    : h with { Saison = s.Saison, Explication = s.Explication + $" La quantité habituelle ({h.QteSuggeree}) est plus grande : elle est gardée." });
            else liste.Add(h);
        }
        if (retenus.Count > 0)
        {
            var achatsProduits = (await saisons.DerniersAchatsAsync(retenus.Keys.ToList(), ct)).ToDictionary(a => a.ProduitId);
            foreach (var s in retenus.Values.OrderBy(x => x.Produit, StringComparer.CurrentCulture))
            {
                var dernier = achatsProduits.GetValueOrDefault(s.ProduitId);
                liste.Add(new SuggestionCommande(s.ProduitId, s.Produit, EtatSaison, s.Stock, s.Quantite, dernier?.PrixHt, dernier?.FournisseurId, dernier?.Fournisseur,
                    s.Saison, s.Explication, null));
            }
        }
        return (liste, calcul);
    }
}

/// <summary>Une saison dans l'écran de réglage : définition, prochaine occurrence et occurrences corrigeables (saisons mobiles).</summary>
public sealed record SaisonReglee(DefinitionSaison Saison, IReadOnlyList<FenetreSaison> Prochaines, int Coefficients);

public sealed record ReglagesSaisons(ParametresSaisons Parametres, IReadOnlyList<SaisonReglee> Saisons);

/// <summary>Écran de réglage des saisons : lecture (droit de lecture du stock ou des achats ; contrôlé par la route).</summary>
public sealed class ConsulterReglagesSaisons(ISaisons saisons, IHorloge horloge)
{
    public async Task<ReglagesSaisons> ExecuterAsync(CancellationToken ct = default)
    {
        var aujourdhui = horloge.Aujourdhui;
        var corrections = (await saisons.CorrectionsAsync(ct)).GroupBy(c => c.SaisonCode)
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<int, DateOnly>)g.ToDictionary(c => c.AnneeHegirienne, c => c.JourEvenement));
        var coefficients = (await saisons.CoefficientsFamilleAsync(ct)).GroupBy(c => c.SaisonCode).ToDictionary(g => g.Key, g => g.Count());
        var lignes = new List<SaisonReglee>();
        foreach (var s in (await saisons.SaisonsAsync(ct)).OrderBy(s => s.Ordre).ThenBy(s => s.Libelle))
        {
            // Occurrences à venir ou en cours (la saison mobile s'y corrige) : les deux prochaines
            var prochaines = CalendrierSaisons.Fenetres(s, aujourdhui, aujourdhui.AddDays(800), corrections.GetValueOrDefault(s.Code))
                .Where(f => f.Fin >= aujourdhui).Take(2).ToList();
            lignes.Add(new SaisonReglee(s, prochaines, coefficients.GetValueOrDefault(s.Code)));
        }
        return new ReglagesSaisons(await saisons.ParametresAsync(ct), lignes);
    }
}

/// <summary>Enregistre les réglages généraux (bornes, avance, ruptures, historique) : droit « admin.parametres », inscrit au journal.</summary>
public sealed class EnregistrerParametresSaisons(ISaisons saisons, IPermissionService droits, IJournal journal)
{
    public async Task ExecuterAsync(ParametresSaisons p, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "régler les saisons", ct);
        RegleSaisonniere.Verifier(p);
        var avant = await saisons.ParametresAsync(ct);
        await saisons.EnregistrerParametresAsync(p, ct);
        await journal.EcrireAsync(utilisateurId, "saison_parametres", "parametre_saison", 1,
            new Dictionary<string, object?> { ["avant"] = avant, ["apres"] = p }, Permissions.AdminParametres, ct);
    }
}

/// <summary>Active ou règle une saison (dates, avance) : droit « admin.parametres », inscrit au journal. Le code d'une saison ne change pas.</summary>
public sealed class EnregistrerSaison(ISaisons saisons, IPermissionService droits, IJournal journal)
{
    public async Task ExecuterAsync(DefinitionSaison saison, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "régler les saisons", ct);
        var avant = (await saisons.SaisonsAsync(ct)).FirstOrDefault(s => s.Code == saison.Code)
            ?? throw new RegleMetierException("Saison introuvable.");
        var nouvelle = saison with { Libelle = saison.Libelle.Trim(), Description = avant.Description, Ordre = avant.Ordre };
        RegleSaisonniere.Verifier(nouvelle);
        await saisons.EnregistrerSaisonAsync(nouvelle, ct);
        await journal.EcrireAsync(utilisateurId, "saison_reglage", "saison", null,
            new Dictionary<string, object?> { ["saison"] = saison.Code, ["avant"] = avant, ["apres"] = nouvelle }, Permissions.AdminParametres, ct);
    }
}

/// <summary>
/// Corrige le jour d'un événement mobile selon l'annonce officielle de l'année (ou retire la correction : la date calculée revient).
/// Refus si la saison n'est pas mobile, si le calendrier ne couvre pas l'année, ou si le jour s'écarte de plus de 7 jours du jour calculé (faute de frappe probable).
/// </summary>
public sealed class CorrigerEvenementSaison(ISaisons saisons, IPermissionService droits, IJournal journal)
{
    public const int EcartMaxJours = 7;

    public async Task CorrigerAsync(string saisonCode, int anneeHegirienne, DateOnly jour, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "corriger la date d’une saison", ct);
        var saison = await MobileAsync(saisonCode, ct);
        var calcule = CalendrierSaisons.JourEvenement(saison.Evenement!, anneeHegirienne)
            ?? throw new RegleMetierException($"L’année hégirienne {anneeHegirienne} n’est pas couverte par le calendrier.");
        if (Math.Abs(jour.DayNumber - calcule.DayNumber) > EcartMaxJours)
            throw new RegleMetierException($"{saison.Libelle} : le jour annoncé ({jour:dd/MM/yyyy}) s’écarte de plus de {EcartMaxJours} jours du jour calculé ({calcule:dd/MM/yyyy}). Vérifiez la date.", "jour");
        await saisons.EnregistrerCorrectionAsync(new CorrectionSaison(saisonCode, anneeHegirienne, jour), utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, "saison_correction", "saison_correction", null,
            new Dictionary<string, object?>
            {
                ["saison"] = saisonCode,
                ["anneeHegirienne"] = anneeHegirienne,
                ["calcule"] = calcule.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["annonce"] = jour.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            }, Permissions.AdminParametres, ct);
    }

    public async Task RetirerAsync(string saisonCode, int anneeHegirienne, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "corriger la date d’une saison", ct);
        await MobileAsync(saisonCode, ct);
        await saisons.SupprimerCorrectionAsync(saisonCode, anneeHegirienne, ct);
        await journal.EcrireAsync(utilisateurId, "saison_correction_retiree", "saison_correction", null,
            new Dictionary<string, object?> { ["saison"] = saisonCode, ["anneeHegirienne"] = anneeHegirienne }, Permissions.AdminParametres, ct);
    }

    private async Task<DefinitionSaison> MobileAsync(string saisonCode, CancellationToken ct)
    {
        var saison = (await saisons.SaisonsAsync(ct)).FirstOrDefault(s => s.Code == saisonCode) ?? throw new RegleMetierException("Saison introuvable.");
        return saison.EstMobile ? saison : throw new RegleMetierException($"{saison.Libelle} a des dates fixes : modifiez-les directement.");
    }
}

/// <summary>Coefficients par famille de produits pour une saison.</summary>
public sealed class CoefficientsFamilleSaison(ISaisons saisons, IPermissionService droits, IJournal journal)
{
    public async Task<IReadOnlyList<FamilleCoefficient>> LireAsync(string saisonCode, CancellationToken ct = default)
    {
        if ((await saisons.SaisonsAsync(ct)).All(s => s.Code != saisonCode)) throw new RegleMetierException("Saison introuvable.");
        var regles = (await saisons.CoefficientsFamilleAsync(ct)).Where(c => c.SaisonCode == saisonCode).ToDictionary(c => (c.Type, c.Code), c => c.Coefficient);
        return (await saisons.FamillesAsync(ct))
            .Select(f => new FamilleCoefficient(f.Type, f.Code, f.Libelle, f.Produits, regles.TryGetValue((f.Type, f.Code), out var c) ? c : null))
            .OrderBy(f => f.Type == FamilleProduit.Categorie ? 0 : 1).ThenBy(f => f.Libelle, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Remplace les coefficients de la saison par ceux donnés (une famille sans coefficient n'en a plus).</summary>
    public async Task EnregistrerAsync(string saisonCode, IReadOnlyList<CoefficientFamille> coefficients, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "régler les coefficients des saisons", ct);
        if ((await saisons.SaisonsAsync(ct)).All(s => s.Code != saisonCode)) throw new RegleMetierException("Saison introuvable.");
        var connues = (await saisons.FamillesAsync(ct)).Select(f => (f.Type, f.Code)).ToHashSet();
        foreach (var c in coefficients)
        {
            if (!connues.Contains((c.Type, c.Code))) throw new RegleMetierException($"Famille inconnue : {c.Code}.");
            if (c.Coefficient <= 0 || c.Coefficient > 20) throw new RegleMetierException("Un coefficient doit être supérieur à 0 et au plus égal à 20.", "coefficient");
        }
        if (coefficients.GroupBy(c => (c.Type, c.Code)).Any(g => g.Count() > 1)) throw new RegleMetierException("Une famille ne peut avoir qu’un seul coefficient par saison.");
        var avant = (await saisons.CoefficientsFamilleAsync(ct)).Count(c => c.SaisonCode == saisonCode);
        await saisons.RemplacerCoefficientsAsync(saisonCode, coefficients.Select(c => c with { SaisonCode = saisonCode }).ToList(), ct);
        await journal.EcrireAsync(utilisateurId, "saison_coefficients", "saison_famille_coefficient", null,
            new Dictionary<string, object?> { ["saison"] = saisonCode, ["avant"] = avant, ["apres"] = coefficients.Count }, Permissions.AdminParametres, ct);
    }
}

/// <summary>Alertes avant saison pour le poste (barre d'état) : saisons dont des produits sont à renforcer maintenant, la plus proche d'abord.</summary>
public sealed class LireAlertesSaisons(CalculerPlanSaisonnier plan)
{
    public async Task<IReadOnlyList<SaisonSuivie>> ExecuterAsync(CancellationToken ct = default) =>
        (await plan.ExecuterAsync(ct)).Saisons.Where(s => s.ARenforcer > 0).OrderBy(s => s.Debut).ToList();
}

/// <summary>Produits à renforcer d'une saison (liste vers laquelle mène l'alerte), nom, quantité et explication.</summary>
public sealed class ListerProduitsSaison(CalculerPlanSaisonnier plan)
{
    public async Task<IReadOnlyList<ProduitSaisonnier>> ExecuterAsync(string saisonCode, CancellationToken ct = default) =>
        (await plan.ExecuterAsync(ct)).Produits.Where(p => p.SaisonCode == saisonCode).OrderBy(p => p.Produit, StringComparer.CurrentCulture).ToList();
}

/// <summary>Rappels déjà faits : une seule alerte par saison et occurrence (journal des actions du poste).</summary>
public interface ISaisonsRappelDepot
{
    Task<bool> RappelFaitAsync(string cle, CancellationToken ct = default);
    Task<bool> NoterRappelAsync(string cle, CancellationToken ct = default);
}

/// <summary>
/// Alerte avant chaque saison : quand des produits sont à renforcer, un e-mail part aux abonnés du sujet « Commandes et gardes » (une seule fois par
/// saison et occurrence, aucun SMS). Mise en file d'abord, note ensuite : au pire un rappel en double, jamais un rappel perdu ; aucun
/// destinataire (rien mis en file) : non noté, nouvel essai au passage suivant. Aucune donnée de patient : des noms de produits seulement.
/// </summary>
public sealed class RappelsSaisons(IAlertesTitulaire alertes, ISaisonsRappelDepot depot, CalculerPlanSaisonnier plan)
{
    public const int ProduitsDansLeMessage = 25;

    /// <returns>Nombre de rappels mis en file.</returns>
    public async Task<int> ExecuterAsync(CancellationToken ct = default)
    {
        var calcul = await plan.ExecuterAsync(ct);
        var envoyes = 0;
        foreach (var saison in calcul.Saisons.Where(s => s.ARenforcer > 0))
        {
            var cle = $"{saison.Code}:{saison.Debut:yyyyMMdd}";
            if (await depot.RappelFaitAsync(cle, ct)) continue;
            var produits = calcul.Produits.Where(p => p.SaisonCode == saison.Code && p.PreparationCommencee).OrderByDescending(p => p.Quantite).ToList();
            var lignes = produits.Take(ProduitsDansLeMessage).Select(p => $"- {p.Produit} : {p.Quantite} boîtes (coefficient {p.Coefficient.ToString("0.##", CultureInfo.GetCultureInfo("fr-FR"))})");
            var texte = $"{saison.Alerte}.{Environment.NewLine}{Environment.NewLine}{string.Join(Environment.NewLine, lignes)}"
                + (produits.Count > ProduitsDansLeMessage ? $"{Environment.NewLine}… et {produits.Count - ProduitsDansLeMessage} autres." : "")
                + $"{Environment.NewLine}{Environment.NewLine}La liste complète, avec l’explication du calcul de chaque quantité, est dans Achats › Commandes › À commander (état « Saison »).";
            if (await alertes.SaisonAsync(saison.Alerte!, texte, ct) <= 0) continue;
            await depot.NoterRappelAsync(cle, ct);
            envoyes++;
        }
        return envoyes;
    }
}
