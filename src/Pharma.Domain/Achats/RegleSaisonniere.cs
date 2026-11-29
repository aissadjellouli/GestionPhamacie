using Pharma.Domain.Commun;

namespace Pharma.Domain.Achats;

/// <summary>Réglages des commandes saisonnières (table parametre_saison, script 191).</summary>
/// <param name="CoefficientMin">Borne basse d'un coefficient de saison.</param>
/// <param name="CoefficientMax">Borne haute d'un coefficient de saison.</param>
/// <param name="AvanceDefautJours">Avance de préparation avant le début d'une saison (30 jours : environ un mois).</param>
/// <param name="RuptureFenetreJours">Seules les ruptures chez les grossistes de ces derniers jours allongent l'avance.</param>
/// <param name="RupturePlafondJours">Allongement maximal de l'avance dû aux ruptures.</param>
/// <param name="AnneesHistorique">Nombre de saisons passées prises en compte pour le coefficient d'un produit.</param>
/// <param name="VentesMinReference">Boîtes vendues au moins sur les 12 mois de référence pour que l'année compte.</param>
public sealed record ParametresSaisons(
    decimal CoefficientMin = 0.50m, decimal CoefficientMax = 3.00m, int AvanceDefautJours = 30, int RuptureFenetreJours = 365,
    int RupturePlafondJours = 30, int AnneesHistorique = 3, int VentesMinReference = 6);

/// <summary>Coefficient de saison retenu pour un produit.</summary>
/// <param name="Valeur">Coefficient après bornes.</param>
/// <param name="Brut">Coefficient avant bornes (pour dire qu'il a été ramené à une borne).</param>
/// <param name="Source"><see cref="RegleSaisonniere.SourceHistorique"/> ou <see cref="RegleSaisonniere.SourceFamille"/>.</param>
/// <param name="Annees">Nombre d'années d'historique utilisées (source historique).</param>
/// <param name="Famille">Libellé de la famille réglée (source famille).</param>
public sealed record CoefficientRetenu(decimal Valeur, decimal Brut, string Source, int Annees, string? Famille)
{
    public bool Borne => Valeur != Brut;
}

/// <summary>
/// Règles de calcul des commandes saisonnières (docs/regles-metier.md, « Commandes saisonnières »). Aucune valeur inventée : sans historique
/// suffisant et sans coefficient réglé pour la famille du produit, <see cref="Retenir"/> ne renvoie rien et aucune suggestion saisonnière n'est faite.
/// Le coefficient est un facteur multiplicatif simple, pour qu'un classement des produits (ABC) puisse plus tard s'y ajouter par un
/// coefficient de plus, sans changer le reste du calcul.
/// </summary>
public static class RegleSaisonniere
{
    public const string SourceHistorique = "historique";
    public const string SourceFamille = "famille";

    /// <summary>Jours de la période de référence d'un coefficient annuel : les 365 jours qui se terminent à la fin de la saison.</summary>
    public const int JoursReference = 365;

    /// <summary>Avance maximale d'un produit, quelles que soient les majorations (la saison la plus lointaine considérée).</summary>
    public const int AvanceMaxJours = 120;

    /// <summary>
    /// Coefficient d'une année : ventes journalières pendant la saison ÷ ventes journalières moyennes des 12 mois de référence.
    /// Null si le produit ne s'est pas vendu sur les 12 mois (division impossible).
    /// </summary>
    public static decimal? CoefficientAnnee(decimal ventesSaison, int joursSaison, decimal ventesReference, int joursReference = JoursReference)
    {
        if (ventesReference <= 0 || joursSaison <= 0 || joursReference <= 0) return null;
        return ventesSaison / joursSaison / (ventesReference / joursReference);
    }

    /// <summary>
    /// L'historique d'une année suffit si : la pharmacie vendait déjà avant le début des 12 mois de référence (sinon les ventes ne couvrent pas
    /// la période, après une reprise par exemple), le produit aussi, et il s'est vendu au moins <paramref name="ventesMin"/> boîtes sur cette période.
    /// </summary>
    public static bool HistoriqueSuffisant(DateOnly? premiereVenteOfficine, DateOnly? premiereVenteProduit, DateOnly debutReference,
        decimal ventesReference, int ventesMin) =>
        premiereVenteOfficine is { } o && o <= debutReference && premiereVenteProduit is { } p && p <= debutReference && ventesReference >= ventesMin;

    public static decimal Borner(decimal valeur, decimal min, decimal max) => Math.Min(max, Math.Max(min, valeur));

    /// <summary>
    /// Coefficient retenu : moyenne des coefficients des années d'historique (les plus récentes, au plus <see cref="ParametresSaisons.AnneesHistorique"/>),
    /// sinon le coefficient réglé pour la famille du produit ; dans les deux cas ramené entre les bornes. Rien si ni l'un ni l'autre.
    /// </summary>
    public static CoefficientRetenu? Retenir(IReadOnlyList<decimal> coefficientsAnnuels, decimal? coefficientFamille, string? famille, ParametresSaisons p)
    {
        var annees = coefficientsAnnuels.Take(Math.Max(1, p.AnneesHistorique)).ToList();
        if (annees.Count > 0)
        {
            var moyenne = annees.Average();
            return new CoefficientRetenu(Borner(moyenne, p.CoefficientMin, p.CoefficientMax), moyenne, SourceHistorique, annees.Count, null);
        }
        if (coefficientFamille is { } f && f > 0)
            return new CoefficientRetenu(Borner(f, p.CoefficientMin, p.CoefficientMax), f, SourceFamille, 0, famille);
        return null;
    }

    /// <summary>
    /// Avance de préparation d'un produit pour une saison : avance de la saison (sinon l'avance par défaut), allongée de la plus longue rupture
    /// du produit chez ses grossistes sur la fenêtre réglée (au plus le plafond réglé) et de l'excédent du délai du grossiste sur le délai standard.
    /// </summary>
    public static int Avance(int avanceBaseJours, int ruptureLaPlusLongueJours, int delaiProduitJours, int delaiStandardJours, ParametresSaisons p)
    {
        var rupture = Math.Clamp(ruptureLaPlusLongueJours, 0, Math.Max(0, p.RupturePlafondJours));
        var delai = Math.Max(0, delaiProduitJours - delaiStandardJours);
        return Math.Clamp(avanceBaseJours + rupture + delai, 0, AvanceMaxJours);
    }

    /// <summary>Besoin prévu sur l'horizon (délai + sécurité), en boîtes, arrondi à l'entier supérieur : consommation récente × coefficient × jours.</summary>
    public static int Besoin(decimal consoJour, decimal coefficient, int horizonJours) =>
        (int)Math.Min(100_000m, Math.Ceiling(Math.Max(0m, consoJour) * Math.Max(0m, coefficient) * Math.Max(0, horizonJours)));

    /// <summary>Quantité suggérée = besoin prévu − stock − commandes en cours (jamais négative).</summary>
    public static int Quantite(int besoin, int stock, int enCours) => Math.Max(0, besoin - Math.Max(0, stock) - Math.Max(0, enCours));

    /// <summary>Jour où la préparation commence pour ce produit.</summary>
    public static DateOnly DebutPreparation(DateOnly debutSaison, int avanceJours) => debutSaison.AddDays(-avanceJours);

    /// <summary>« dans 4 semaines », « dans 9 jours », « demain », « en cours » (la saison a commencé et n'est pas finie).</summary>
    public static string Delai(DateOnly aujourdhui, DateOnly debut, DateOnly fin)
    {
        if (aujourdhui >= debut && aujourdhui <= fin) return "en cours";
        var jours = debut.DayNumber - aujourdhui.DayNumber;
        if (jours <= 0) return "terminée";
        if (jours == 1) return "demain";
        if (jours < 14) return $"dans {jours} jours";
        var semaines = (int)Math.Round(jours / 7.0, MidpointRounding.AwayFromZero);
        return semaines < 9 ? $"dans {semaines} semaines" : $"dans {Math.Max(2, (int)Math.Round(jours / 30.0, MidpointRounding.AwayFromZero))} mois";
    }

    /// <summary>« Ramadan dans 4 semaines : 12 produits à renforcer » (« 1 produit à renforcer » au singulier).</summary>
    public static string Alerte(string libelle, string delai, int produits) =>
        $"{libelle} {delai} : {(produits <= 1 ? $"{produits} produit" : $"{produits} produits")} à renforcer";

    /// <summary>Contrôle des réglages (refus clair, jamais une valeur corrigée en silence).</summary>
    public static void Verifier(ParametresSaisons p)
    {
        if (p.CoefficientMin <= 0 || p.CoefficientMin > 1)
            throw new RegleMetierException("Le coefficient minimal doit être supérieur à 0 et au plus égal à 1.", "coefficientMin");
        if (p.CoefficientMax < 1 || p.CoefficientMax > 20)
            throw new RegleMetierException("Le coefficient maximal doit être compris entre 1 et 20.", "coefficientMax");
        if (p.AvanceDefautJours is < 0 or > 120)
            throw new RegleMetierException("L’avance par défaut doit être comprise entre 0 et 120 jours.", "avanceDefautJours");
        if (p.RuptureFenetreJours is < 1 or > 1095)
            throw new RegleMetierException("La période des ruptures prises en compte doit être comprise entre 1 et 1 095 jours.", "ruptureFenetreJours");
        if (p.RupturePlafondJours is < 0 or > 120)
            throw new RegleMetierException("L’allongement maximal dû aux ruptures doit être compris entre 0 et 120 jours.", "rupturePlafondJours");
        if (p.AnneesHistorique is < 1 or > 5)
            throw new RegleMetierException("Le nombre d’années d’historique doit être compris entre 1 et 5.", "anneesHistorique");
        if (p.VentesMinReference < 1)
            throw new RegleMetierException("Les ventes minimales de référence doivent être d’au moins 1 boîte.", "ventesMinReference");
    }

    /// <summary>Contrôle d'une saison avant enregistrement.</summary>
    public static void Verifier(DefinitionSaison s)
    {
        if (string.IsNullOrWhiteSpace(s.Libelle)) throw new RegleMetierException("Le nom de la saison est obligatoire.", "libelle");
        if (s.AvanceJours is < 0 or > 120) throw new RegleMetierException($"{s.Libelle} : l’avance doit être comprise entre 0 et 120 jours (ou vide : avance par défaut).", "avance");
        if (s.EstMobile)
        {
            if (s.Evenement is null || !CalendrierSaisons.Evenements.Contains(s.Evenement))
                throw new RegleMetierException($"{s.Libelle} : événement inconnu.");
            if (s.DecalageJours is null or < -120 or > 120)
                throw new RegleMetierException($"{s.Libelle} : le décalage doit être compris entre -120 et 120 jours.", "decalage");
            if (s.DureeJours is null or < 1 or > 120)
                throw new RegleMetierException($"{s.Libelle} : la durée doit être comprise entre 1 et 120 jours.", "duree");
        }
        else
        {
            if (s.DebutMois is not (>= 1 and <= 12) || s.FinMois is not (>= 1 and <= 12))
                throw new RegleMetierException($"{s.Libelle} : mois de début et de fin entre 1 et 12.", "mois");
            if (s.DebutJour is not (>= 1 and <= 31) || s.FinJour is not (>= 1 and <= 31))
                throw new RegleMetierException($"{s.Libelle} : jour de début et de fin entre 1 et 31.", "jour");
        }
    }
}
