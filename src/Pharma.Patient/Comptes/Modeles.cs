namespace Pharma.Patient.Comptes;

/// <summary>États d'un compte (valeurs de la colonne compte.etat).</summary>
public static class EtatsCompte
{
    public const string AActiver = "a_activer";
    public const string Actif = "actif";
    public const string Suspendu = "suspendu";
    public const string Clos = "clos";
}

/// <summary>Types de consentement (valeurs de la colonne consentement.type).</summary>
public static class TypesConsentement
{
    public const string Compte = "compte";
    public const string Ordonnance = "ordonnance";
    public const string Avertissement = "avertissement_psychotrope";

    public static bool Connu(string? type) => type is Compte or Ordonnance or Avertissement;
}

/// <summary>Motifs de refus d'ordonnance (plan T4, T14) ; « illisible » n'est jamais compté.</summary>
public static class MotifsRefus
{
    public const string Illisible = "illisible";
    public const string PsychotropeSensible = "psychotrope_sensible";
    public const string Expiree = "expiree";
    public const string Incomplete = "incomplete";
    public const string Falsification = "falsification";

    public static bool Connu(string? motif) => motif is Illisible or PsychotropeSensible or Expiree or Incomplete or Falsification;

    public static bool EstCompte(string motif) => motif is PsychotropeSensible or Expiree or Incomplete or Falsification;
}

/// <summary>Refus d'une opération : statut HTTP, code stable, et fin de blocage pour « numero_bloque » (423).</summary>
public sealed record Refus(int Statut, string Code, DateTimeOffset? FinLe = null);

/// <summary>Résultat d'une opération du service : une valeur ou un refus.</summary>
public readonly record struct Resultat<T>(T? Valeur, Refus? Erreur)
{
    public bool Succes => Erreur is null;
    public static Resultat<T> Ok(T valeur) => new(valeur, null);
    public static Resultat<T> Echec(int statut, string code, DateTimeOffset? finLe = null) => new(default, new Refus(statut, code, finLe));
}

/// <summary>EmpreinteConditions : empreinte SHA-256 du texte lu (facultative ; contrôlée si présente, 2026-12-13).</summary>
public sealed record DemandeCreation(string? Telephone, string? Prenom, string? Langue, string? VersionConditions, string? EmpreinteConditions = null);

public sealed record CompteCree(Guid CompteId, string Prenom, string Langue, string JetonSession, DateTimeOffset SessionExpireLe, string CodeActivation, DateTimeOffset ActivationExpireLe);

public sealed record EtatActivation(string Etat, DateTimeOffset? ExpireLe);

public sealed record CodeActivation(string Code, DateTimeOffset ExpireLe);

/// <summary>Ce que le comptoir voit avant de confirmer (plan § 7.1) : prénom et quatre derniers chiffres, jamais le numéro entier.</summary>
public sealed record ResumeActivation(string Pseudonyme, string Prenom, string QuatreDerniers, string Langue);

public sealed record ConsentementDonne(string Type, string Version, DateTimeOffset DonneLe);

public sealed record MessageRendu(string Type, string? Motif, int? Restant, DateTimeOffset? FinLe, DateTimeOffset CreeLe, string Texte);

public sealed record VueCompte(string Prenom, string Langue, string Etat, DateTimeOffset? BloqueJusquau, IReadOnlyList<ConsentementDonne> Consentements,
    IReadOnlyList<MessageRendu> Messages, bool AvertissementAJour, bool OrdonnanceAJour, DateTimeOffset? ReservationsSuspenduesJusquau = null);

public sealed record ExportDonnees(string Prenom, string Telephone, string Langue, string Etat, DateTimeOffset CreeLe, DateTimeOffset? ActiveLe,
    IReadOnlyList<ConsentementDonne> Consentements, IReadOnlyList<MessageRendu> Messages);

/// <summary>Suite d'un refus compté (plan T14).</summary>
public enum SuiteRefus { Aucune, Rappel, DernierAvertissement, Cloture }

public sealed record ResultatRefus(int NombreCompte, SuiteRefus Suite, DateTimeOffset? BloqueJusquau);

/// <summary>Règles de comptage des refus : seuils réglables, valeurs du plan (rappel au 3e, dernier avertissement au 4e, clôture au 5e en 30 jours).</summary>
public static class PolitiqueRefus
{
    public static SuiteRefus Evaluer(int nombreCompte, OptionsSanctions o) =>
        nombreCompte >= o.SeuilCloture ? SuiteRefus.Cloture
        : nombreCompte >= o.SeuilDernierAvertissement ? SuiteRefus.DernierAvertissement
        : nombreCompte >= o.SeuilRappel ? SuiteRefus.Rappel
        : SuiteRefus.Aucune;
}
