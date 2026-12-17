using Pharma.Domain.Commun;

namespace Pharma.Domain.Personnel;

/// <summary>
/// Paie et avances du personnel (décisions du titulaire du 2026-12-17, script 262) : pas de paie légale, le titulaire saisit le salaire
/// net ; une avance sort du tiroir de la caisse ou d'un compte de trésorerie ; au versement du salaire d'un mois, toutes les avances
/// pas encore retenues sont retenues, le surplus passe au mois suivant (jamais de versement négatif).
/// </summary>
public static class RegleAvancePersonnel
{
    public const string SourceTiroir = "tiroir";
    public const string SourceTresorerie = "tresorerie";
    public const decimal SalaireMax = 10_000_000m;

    /// <summary>Tiroir de la caisse ou compte de trésorerie ; autre valeur refusée.</summary>
    public static string Source(string? source) => source?.Trim().ToLowerInvariant() switch
    {
        SourceTiroir => SourceTiroir,
        SourceTresorerie => SourceTresorerie,
        _ => throw new RegleMetierException("Choisissez d’où sort l’argent : le tiroir de la caisse ou un compte de trésorerie.", "source")
    };

    /// <summary>Montant d'une avance : positif, au centime, au plus le plafond des salaires.</summary>
    public static decimal VerifierMontant(decimal montant)
    {
        if (montant <= 0 || !Arrondi.AuCentime(montant) || montant > SalaireMax)
            throw new RegleMetierException("Le montant de l’avance se saisit en dinars, positif, au centime près.", "montant");
        return montant;
    }

    /// <summary>Salaire net (fiche ou mois versé) : positif ou nul, au centime.</summary>
    public static decimal VerifierSalaire(decimal salaire)
    {
        if (salaire < 0 || !Arrondi.AuCentime(salaire) || salaire > SalaireMax)
            throw new RegleMetierException("Le salaire net se saisit en dinars, positif ou nul, au centime près.", "salaire");
        return salaire;
    }

    /// <summary>Pourcentage du salaire réglé par le titulaire : vide (aucun plafond général) ou de 1 à 100.</summary>
    public static decimal? VerifierPourcentage(decimal? pourcentage)
    {
        if (pourcentage is { } p && (p < 1 || p > 100 || !Arrondi.AuCentime(p)))
            throw new RegleMetierException("Le plafond des avances se règle de 1 à 100 % du salaire, ou se laisse vide.", "plafond");
        return pourcentage;
    }

    /// <summary>Plafond propre à un membre : vide (le pourcentage général s'applique) ou un montant positif ou nul.</summary>
    public static decimal? VerifierPlafondMembre(decimal? plafond)
    {
        if (plafond is { } p && (p < 0 || !Arrondi.AuCentime(p) || p > SalaireMax))
            throw new RegleMetierException("Le plafond des avances de ce membre se saisit en dinars, ou se laisse vide.", "plafond");
        return plafond;
    }

    /// <summary>
    /// Plafond des avances d'un mois : celui du membre s'il est réglé, sinon le pourcentage général appliqué à son salaire net (arrondi au
    /// centime) ; null : aucun plafond.
    /// </summary>
    public static decimal? Plafond(decimal salaireNet, decimal? plafondMembre, decimal? pourcentage) =>
        plafondMembre ?? (pourcentage is { } p ? Arrondi.Centime(salaireNet * p / 100m) : null);

    /// <summary>Refus si les avances du mois, celle-ci comprise, dépassent le plafond.</summary>
    /// <summary>
    /// Pas d'avance sans salaire (décision du titulaire du 2026-12-17) : rien ne pourrait être retenu. Un service ponctuel (ménage,
    /// livraison, serrurerie…) se paie par « Paiement d'un service ».
    /// </summary>
    public static void VerifierSalairePourAvance(decimal salaireNet)
    {
        if (salaireNet <= 0)
            throw new RegleMetierException("Pas d’avance sans salaire : rien ne pourrait être retenu. Pour un service ponctuel, utilisez « Paiement d’un service ».", "montant");
    }

    public static void VerifierPlafond(decimal dejaDuMois, decimal montant, decimal? plafond)
    {
        if (plafond is not { } max || dejaDuMois + montant <= max) return;
        var reste = Math.Max(0, max - dejaDuMois);
        throw new RegleMetierException(
            $"Plafond des avances du mois : {max:N2} DA ; déjà avancé : {dejaDuMois:N2} DA. Il reste au plus {reste:N2} DA.", "montant");
    }

    /// <summary>Premier jour du mois.</summary>
    public static DateOnly Mois(DateOnly jour) => new(jour.Year, jour.Month, 1);

    /// <summary>
    /// Versement du salaire d'un mois : toutes les avances pas encore retenues le sont, au plus le salaire du mois ; le reste
    /// passe au mois suivant.
    /// </summary>
    public static VersementCalcule Calculer(decimal salaireDuMois, decimal avancesNonRetenues)
    {
        VerifierSalaire(salaireDuMois);
        var retenue = Math.Min(Math.Max(avancesNonRetenues, 0), salaireDuMois);
        return new VersementCalcule(salaireDuMois, retenue, salaireDuMois - retenue, Math.Max(avancesNonRetenues, 0) - retenue);
    }
}

/// <summary>Salaire du mois, avances retenues, montant versé, avances reportées au mois suivant.</summary>
public sealed record VersementCalcule(decimal Salaire, decimal Retenue, decimal Verse, decimal Report);
