namespace Pharma.Desktop.Services;

/// <summary>
/// Identité du poste, lue dans les variables d'environnement du PC :
/// TRACODEX_PHARMACIE (nom de la pharmacie) et TRACODEX_POSTE (ex. « Poste caisse 1 »).
/// </summary>
public sealed class ConfigurationPoste(string? nomEnrole = null)
{
    /// <summary>Nom donné par le titulaire à l'enrôlement (liste des postes autorisés), prioritaire sur TRACODEX_POSTE ; null si le poste n'est pas enrôlé.</summary>
    public string? NomEnrole { get; private set; } = string.IsNullOrWhiteSpace(nomEnrole) ? null : nomEnrole.Trim();

    /// <summary>Poste renommé par le titulaire (identité du poste mise à jour) : le nouveau nom s'affiche dès le prochain rendu des écrans.</summary>
    public void Renommer(string? nomEnrole) => NomEnrole = string.IsNullOrWhiteSpace(nomEnrole) ? null : nomEnrole.Trim();
    public string NomLogiciel { get; } = "Tracodex Officine";
    public string? Pharmacie { get; } = Lire("TRACODEX_PHARMACIE");
    /// <summary>Nom donné au poste (TRACODEX_POSTE), null s'il n'est pas déclaré (barre d'état : nom de l'ordinateur, voir NomCourt).</summary>
    public string? PosteDeclare { get; } = Lire("TRACODEX_POSTE");
    public string Poste => NomEnrole ?? PosteDeclare ?? $"Poste {Environment.MachineName}";
    /// <summary>Nom court du poste pour la barre d'état : TRACODEX_POSTE s'il est déclaré, sinon le nom de l'ordinateur (comme la caisse).</summary>
    public string NomCourt => NomEnrole ?? PosteDeclare ?? Environment.MachineName;

    /// <summary>Ligne affichée sous le nom du logiciel : « Pharmacie X · Poste Y ».</summary>
    public string SousTitre => Pharmacie is null ? Poste : $"{Pharmacie} · {Poste}";

    private static string? Lire(string nom) =>
        Pharma.Shared.NomsProduit.Variable(nom) is { Length: > 0 } v ? v.Trim() : null;
}
