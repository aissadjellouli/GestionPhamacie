namespace Pharma.Desktop.Services;

// ---- Tracodex Qarib au poste : proposition d'officine, confirmation d'un complément, activation d'un compte patient (lots E1 et E3) ----
// CONTRAT À VÉRIFIER avec le serveur central (lot C5) : l'API locale (/api/patients/qarib) sert ces routes (proposition, compléments, activation), mais
// le client HTTP vers le central n'existe pas encore : tant que le central ne répond pas, la route rend 503 « pas encore disponible ».
// Les DTO ont été déplacés dans Pharma.Shared/DtosQarib.cs (même contrat pour le poste et l'API).

/// <summary>Messages communs aux fonctions dont la route n'existe pas encore sur le serveur de l'officine.</summary>
public static class RoutesQaribAbsentes
{
    public const string Message = "Cette fonction n’est pas encore disponible sur le serveur de l’officine (en attente du serveur central).";

    /// <summary>Refus « Erreur 404. » du client : la route n'existe pas (et non une demande introuvable, qui porte un message).</summary>
    public static bool EstAbsente(string? erreur) => erreur is "Erreur 404." or "Erreur 405.";

    public static string? Traduire(string? erreur) => EstAbsente(erreur) ? Message : erreur;
}
