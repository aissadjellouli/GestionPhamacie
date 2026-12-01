namespace Pharma.Domain.Ventes;

/// <summary>
/// Pastilles d'un patient à la vente (lot A « petits Chifa », 2026-12-01) : « +75 ans », calculée depuis la date de naissance de la fiche
/// (jamais saisie) ; « MC » (malade chronique) vient de la case de la fiche (<c>patient.est_chronique</c>). Seuil retenu : 75 ans révolus
/// (« 75 ans et plus ») — À VÉRIFIER : la CNAS parle-t-elle de « 75 ans et plus » ou de « plus de 75 ans » (76 ans révolus) ?
/// </summary>
public static class PastillesPatient
{
    public const int SeuilAge = 75;

    /// <summary>Âge en années révolues au jour donné ; null sans date de naissance ou pour une date de naissance dans le futur.</summary>
    public static int? Age(DateOnly? naissance, DateOnly aujourdhui)
    {
        if (naissance is not { } n || n > aujourdhui) return null;
        var age = aujourdhui.Year - n.Year;
        // Anniversaire pas encore passé cette année (né un 29 février : anniversaire le 1er mars les années non bissextiles)
        if (aujourdhui.Month < n.Month || (aujourdhui.Month == n.Month && aujourdhui.Day < n.Day)) age--;
        return age;
    }

    /// <summary>Vrai à partir de 75 ans révolus ; faux sans date de naissance.</summary>
    public static bool PlusDe75Ans(DateOnly? naissance, DateOnly aujourdhui) => Age(naissance, aujourdhui) >= SeuilAge;
}
