using System.Text.RegularExpressions;

namespace Pharma.Infrastructure.Systeme;

/// <summary>
/// Racine des données du serveur (réglage Donnees:Racine) : base des chemins par défaut (GED, journaux, clés, archives fiscales,
/// copie de secours). Sans réglage : C:\ProgramData\Tracodex sous Windows (C:\ProgramData\Tracodex s'il existe seul : NomsProduit), /var/lib/pharmaofficine ailleurs.
/// </summary>
public static partial class DossiersDonnees
{
    public const string RacineHorsWindows = "/var/lib/pharmaofficine";

    /// <summary>Verse au journal les avertissements « ancien dossier PharmaOfficine gardé » notés par la résolution des dossiers de données (une fois par dossier).</summary>
    public static void ViderAvertissements(Action<string> ecrire) => Pharma.Shared.NomsProduit.Vider(ecrire);

    public static string Racine(string? reglage) => Racine(reglage, OperatingSystem.IsWindows());

    public static string Racine(string? reglage, bool windows) =>
        !string.IsNullOrWhiteSpace(reglage) ? reglage
        : windows ? Pharma.Shared.NomsProduit.Combiner(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData))
        : RacineHorsWindows;

    /// <summary>Valeur réglée gardée, sauf hors Windows un chemin Windows (« C:\… », « \\serveur\… ») : null, le défaut s'applique.</summary>
    public static string? CheminUtilisable(string? valeur) => CheminUtilisable(valeur, OperatingSystem.IsWindows());

    public static string? CheminUtilisable(string? valeur, bool windows) =>
        string.IsNullOrEmpty(valeur) ? null : windows || !EstCheminWindows(valeur) ? Pharma.Shared.NomsProduit.Resoudre(valeur) : null;

    public static bool EstCheminWindows(string chemin) => CheminWindows().IsMatch(chemin);

    [GeneratedRegex(@"^([A-Za-z]:[\\/]|\\\\)")]
    private static partial Regex CheminWindows();
}
