using Pharma.Domain.Commun;

namespace Pharma.Domain.Personnel;

/// <summary>
/// Paiement d'un service ponctuel (décision du titulaire du 2026-12-17, script 263) : ménage, livraison, serrurerie… payés à une personne
/// qui n'est pas salariée de l'officine ; ni salaire, ni avance, ni retenue. Dépense de catégorie « services », sortie du tiroir ou d'un compte.
/// </summary>
public static class RegleServicePonctuel
{
    /// <summary>Catégorie de charge des paiements de services (liste « charge » de motif_reglable, script 263).</summary>
    public const string Categorie = "services";

    /// <summary>Services proposés : code enregistré → libellé affiché.</summary>
    public static readonly IReadOnlyList<(string Code, string Libelle)> Services =
    [
        ("menage", "Ménage"), ("livraison", "Livraison"), ("serrurerie", "Serrurerie"), ("plomberie", "Plomberie"),
        ("electricite", "Électricité"), ("autre", "Autre service")
    ];

    public const int NomMax = 120;
    public const int PrecisionMax = 120;

    public static string Libelle(string code) => Services.FirstOrDefault(s => s.Code == code).Libelle ?? code;

    public static string Service(string? code)
    {
        var c = code?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(c) || Services.All(s => s.Code != c))
            throw new RegleMetierException("Choisissez le service rendu (ménage, livraison, serrurerie…).", "service");
        return c;
    }

    /// <summary>Personne payée : nom obligatoire, espaces autour retirés.</summary>
    public static string Beneficiaire(string? nom)
    {
        var n = nom?.Trim();
        if (string.IsNullOrEmpty(n)) throw new RegleMetierException("Indiquez qui est payé.", "beneficiaire");
        if (n.Length > NomMax) throw new RegleMetierException($"Le nom tient en {NomMax} caractères au plus.", "beneficiaire");
        return n;
    }

    /// <summary>Précision du service : obligatoire pour « autre service », facultative sinon.</summary>
    public static string? Precision(string service, string? precision)
    {
        var p = string.IsNullOrWhiteSpace(precision) ? null : precision.Trim();
        if (p is { Length: > PrecisionMax }) throw new RegleMetierException($"La précision tient en {PrecisionMax} caractères au plus.", "precision");
        if (service == "autre" && p is null) throw new RegleMetierException("Précisez le service rendu.", "precision");
        return p;
    }
}
