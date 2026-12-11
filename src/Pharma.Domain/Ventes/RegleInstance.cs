using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;

namespace Pharma.Domain.Ventes;

/// <summary>Réglages de la vente en instance d'ordonnance (script 229), choisis par le titulaire.</summary>
/// <param name="InstancesMaxParPatient">Instances ouvertes au plus pour un même patient (1 par défaut).</param>
/// <param name="MontantMaxParPatient">Valeur au plus des boîtes en instance pour un même patient, en DA (5 000 par défaut).</param>
/// <param name="DureeMaxJours">Délai le plus long accordé pour apporter l'ordonnance (30 jours par défaut, 1 à 90).</param>
/// <param name="TiersPayantAvantOrdonnance">Q2 : boîtes prises avant la date de l'ordonnance facturées en tiers payant (NON par défaut).</param>
/// <param name="TiersPayantResteOrdonnance">
/// Script 232 (décision du titulaire du 2026-12-11) : tiers payant sur la délivrance d'un reste d'ordonnance (NON par défaut : les boîtes
/// du reste sont payées par le patient ; oui : contrôles Chifa habituels et part de l'organisme calculée normalement).
/// </param>
public sealed record ParametresInstance(int InstancesMaxParPatient = 1, decimal MontantMaxParPatient = 5000m, int DureeMaxJours = 30,
    bool TiersPayantAvantOrdonnance = false, bool TiersPayantResteOrdonnance = false);

/// <summary>
/// Vente en instance d'ordonnance (décisions du titulaire du 2026-12-09, V1 à V4, Q1 à Q6) : un patient connu prend un médicament de
/// liste I ou II sans ordonnance, rien n'est payé ; il revient avec l'ordonnance, la vente est reprise à la Caisse. Règles pures.
/// </summary>
public static class RegleInstance
{
    public const string Ouverte = "ouverte", Regularisee = "regularisee", VendueSansOrdonnance = "vendue_sans_ordonnance",
        Rendue = "rendue", Perdue = "perdue", Annulee = "annulee";
    public static readonly string[] Statuts = [Ouverte, Regularisee, VendueSansOrdonnance, Rendue, Perdue, Annulee];

    /// <summary>Sort d'une ligne : régularisée (reprise avec l'ordonnance), vendue (sans ordonnance, V2), rendue (intacte, remise en stock),
    /// perdue (motif), annulée (saisie par erreur, remise en stock).</summary>
    public const string SortRegularisee = "regularisee", SortVendue = "vendue", SortRendue = "rendue", SortPerdue = "perdue", SortAnnulee = "annulee";

    public const int DureeMaxBorne = 90, InstancesMaxBorne = 10, QuantiteMax = 1000, LignesMax = 30, MotifMax = 300;
    public const decimal MontantMaxBorne = 10_000_000m;

    /// <summary>Réglages saisis par le titulaire : bornes vérifiées.</summary>
    public static ParametresInstance Reglages(int instancesMax, decimal montantMax, int dureeMax, bool tiersPayantAvant, bool tiersPayantReste = false)
    {
        if (instancesMax < 1 || instancesMax > InstancesMaxBorne)
            throw new RegleMetierException($"Instances ouvertes par patient : de 1 à {InstancesMaxBorne}.", "instances_max");
        if (montantMax <= 0 || montantMax > MontantMaxBorne)
            throw new RegleMetierException($"Montant par patient : plus de 0 et au plus {MontantMaxBorne:N0} DA.", "montant_max");
        if (dureeMax < 1 || dureeMax > DureeMaxBorne)
            throw new RegleMetierException($"Durée maximale : de 1 à {DureeMaxBorne} jours.", "duree_max");
        return new ParametresInstance(instancesMax, Math.Round(montantMax, 2, MidpointRounding.AwayFromZero), dureeMax, tiersPayantAvant, tiersPayantReste);
    }

    /// <summary>
    /// Q6 et V3 : seul un médicament de liste I ou II se prend en instance ; jamais un psychotrope ou un stupéfiant, ni un produit libre
    /// (il se vend sans ordonnance), ni un produit à vérifier, bloqué ou sans prix.
    /// </summary>
    public static void VerifierProduit(Produit p)
    {
        if (p.EstSousRegistre)
            throw new RegleMetierException($"{p.NomCommercial} : psychotrope ou stupéfiant, jamais en instance d’ordonnance.", "produit");
        if (!p.EstSurOrdonnance)
            throw new RegleMetierException($"{p.NomCommercial} : seul un médicament de liste I ou II se prend en instance (ce produit se vend sans ordonnance).", "produit");
        if (!p.Actif || p.AVerifier || p.PrixPublic <= 0)
            throw new RegleMetierException($"{p.NomCommercial} : produit inactif, à vérifier par le titulaire ou sans prix : il ne se prend pas en instance.", "produit");
        if (p.BloqueVente)
            throw new RegleMetierException($"{p.NomCommercial} : produit bloqué à la vente.", "produit");
    }

    public static void VerifierQuantite(int quantite, string produit)
    {
        if (quantite < 1 || quantite > QuantiteMax)
            throw new RegleMetierException($"{produit} : de 1 à {QuantiteMax} boîtes.", "quantite");
    }

    /// <summary>Délai choisi à la prise : de 1 jour à la durée maximale réglée ; date limite = aujourd'hui + délai.</summary>
    public static DateOnly DateLimite(DateOnly aujourdhui, int jours, int dureeMax)
    {
        if (jours < 1 || jours > dureeMax)
            throw new RegleMetierException($"Délai pour apporter l’ordonnance : de 1 à {dureeMax} jours (réglage du titulaire).", "delai");
        return aujourdhui.AddDays(jours);
    }

    /// <summary>Jours restants avant la date limite (0 le dernier jour, négatif une fois dépassée).</summary>
    public static int JoursRestants(DateOnly limite, DateOnly aujourdhui) => limite.DayNumber - aujourdhui.DayNumber;

    /// <summary>Délai dépassé (V2) : le lendemain de la date limite.</summary>
    public static bool Echue(DateOnly limite, DateOnly aujourdhui) => aujourdhui > limite;

    /// <summary>
    /// Limites du titulaire (V4), contrôlées à chaque prise : nouvelle instance dans la limite du nombre d'instances ouvertes du patient ;
    /// valeur de toutes ses instances ouvertes (ajout compris) dans la limite du montant.
    /// </summary>
    /// <param name="echue">Instance échue du patient (la plus ancienne), s'il en a une : elle compte comme ouverte et le refus renvoie vers elle
    /// (décision du titulaire du 2026-12-11).</param>
    public static void VerifierLimites(ParametresInstance p, int instancesOuvertes, bool nouvelleInstance, decimal encoursPatient, decimal ajout,
        (string Numero, DateOnly Limite)? echue = null)
    {
        if (nouvelleInstance && instancesOuvertes + 1 > p.InstancesMaxParPatient && echue is { } e)
            throw new RegleMetierException(
                $"Ce patient a une instance échue ({e.Numero}, date limite du {DateCourte(e.Limite)}) : elle n’accepte plus de boîtes et compte dans la "
                + $"limite du titulaire ({p.InstancesMaxParPatient} instance(s) ouverte(s) par patient). Régularisez-la, faites-la prolonger ou "
                + "clôturer (Instances d’ordonnance) avant une nouvelle prise.", "instances_max");
        if (nouvelleInstance && instancesOuvertes + 1 > p.InstancesMaxParPatient)
            throw new RegleMetierException(p.InstancesMaxParPatient == 1
                ? "Ce patient a déjà une instance ouverte : ajoutez les boîtes à cette instance (limite du titulaire : une instance par patient)."
                : $"Ce patient a déjà {instancesOuvertes} instance(s) ouverte(s) : limite du titulaire, {p.InstancesMaxParPatient}.", "instances_max");
        if (encoursPatient + ajout > p.MontantMaxParPatient)
            throw new RegleMetierException(
                $"Montant en instance pour ce patient : {encoursPatient + ajout:N2} DA, au-delà de la limite du titulaire ({p.MontantMaxParPatient:N2} DA).", "montant_max");
    }

    /// <summary>
    /// Décision du titulaire du 2026-12-11 : une instance dont la date limite est passée (échue) n'accepte plus de boîtes ; la prise va dans
    /// une nouvelle instance (dans la limite du titulaire) ou l'instance est d'abord prolongée.
    /// </summary>
    public static void VerifierAjoutPossible(string numero, DateOnly limite, DateOnly aujourdhui)
    {
        if (Echue(limite, aujourdhui))
            throw new RegleMetierException($"L’instance {numero} a dépassé sa date limite ({DateCourte(limite)}) : elle n’accepte plus de boîtes. "
                + $"Prenez-les dans une nouvelle instance, ou faites d’abord prolonger l’instance {numero}.", "instance");
    }

    private static string DateCourte(DateOnly d) => d.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Instance ouverte seulement : sinon refus (prise, ajout, prolongation, clôture).</summary>
    public static void VerifierOuverte(string statut, string numero)
    {
        if (statut != Ouverte) throw new RegleMetierException($"L’instance {numero} est close : rien ne peut plus y être fait.", "statut");
    }

    /// <summary>Prolongation (V2) : nouvelle date limite après l'actuelle et au plus la durée maximale à partir d'aujourd'hui.</summary>
    public static DateOnly Prolonger(DateOnly limiteActuelle, DateOnly aujourdhui, int jours, int dureeMax)
    {
        if (jours < 1 || jours > dureeMax)
            throw new RegleMetierException($"Prolongation : de 1 à {dureeMax} jours (réglage du titulaire).", "delai");
        var depart = limiteActuelle > aujourdhui ? limiteActuelle : aujourdhui;
        var nouvelle = depart.AddDays(jours);
        if (nouvelle.DayNumber - aujourdhui.DayNumber > dureeMax)
            throw new RegleMetierException($"Prolongation : la nouvelle date limite ne peut pas dépasser {dureeMax} jours à partir d’aujourd’hui.", "delai");
        return nouvelle;
    }

    /// <summary>Motif obligatoire (annulation, perte, classement), 300 caractères au plus.</summary>
    public static string Motif(string? motif, string quoi)
    {
        var m = string.IsNullOrWhiteSpace(motif) ? null : motif.Trim();
        if (m is null) throw new RegleMetierException($"{quoi} : le motif est obligatoire.", "motif");
        if (m.Length > MotifMax) throw new RegleMetierException($"Motif : {MotifMax} caractères au plus.", "motif");
        return m;
    }

    /// <summary>
    /// Médicament rendu : remis en stock seulement si la boîte est intacte et que son lot n'est pas périmé (c'est le même lot, tracé à la
    /// prise) ; sinon perte avec motif.
    /// </summary>
    public static bool RemiseEnStockPossible(bool intacte, DateOnly peremption, DateOnly aujourdhui) => intacte && peremption >= aujourdhui;

    /// <summary>
    /// Q2 : une boîte prise avant la date de l'ordonnance n'est couverte en tiers payant que si le titulaire l'a permis ; sinon le patient
    /// la paie en libre à la reprise. Prise le jour de la prescription ou après : couvrable.
    /// </summary>
    public static bool CouvrableEnTiersPayant(DateOnly datePrise, DateOnly datePrescription, bool tiersPayantAvantOrdonnance) =>
        tiersPayantAvantOrdonnance || datePrise >= datePrescription;

    /// <summary>
    /// Reprise : chaque ligne de l'instance est reprise en entier, sur son lot, une seule fois (le panier peut la séparer en une part
    /// couverte et une part non couverte). Renvoie la ligne manquante ou en trop, sinon null.
    /// </summary>
    public static string? EcartReprise(IReadOnlyList<(long LigneId, long LotId, int Quantite, string Produit)> instance,
        IReadOnlyList<(long LigneId, long LotId, int Quantite)> panier)
    {
        foreach (var l in instance)
        {
            var parts = panier.Where(p => p.LigneId == l.LigneId).ToList();
            if (parts.Count == 0) return $"{l.Produit} : boîte(s) de l’instance absente(s) du panier.";
            if (parts.Any(p => p.LotId != l.LotId)) return $"{l.Produit} : le lot de l’instance ne peut pas être changé.";
            if (parts.Sum(p => p.Quantite) != l.Quantite) return $"{l.Produit} : {l.Quantite} boîte(s) prise(s) en instance, toutes sont reprises.";
        }
        var connues = instance.Select(l => l.LigneId).ToHashSet();
        return panier.Any(p => !connues.Contains(p.LigneId)) ? "Une ligne du panier n’appartient pas à cette instance." : null;
    }
}
