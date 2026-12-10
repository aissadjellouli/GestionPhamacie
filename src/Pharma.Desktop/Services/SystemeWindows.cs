namespace Pharma.Desktop.Services;

/// <summary>
/// Avertissement Windows 10 (« go avertissement windows 10 » du titulaire, 2026-12-10 ; docs/configuration-minimale-poste.md) : Windows 10
/// ne reçoit plus de mises à jour de sécurité depuis octobre 2025. Le poste l'accepte toujours (à partir de la version 2004, build 19041) :
/// l'avertissement ne bloque rien ; il s'affiche une fois par lancement du poste, jusqu'à « J'ai compris ».
/// Windows 11 = version 10.0 et build 22000 ou plus (Windows garde le numéro de version 10.0).
/// </summary>
public static class SystemeWindows
{
    /// <summary>Premier build de Windows 11.</summary>
    public const int PremierBuildWindows11 = 22000;

    /// <summary>Texte de l'avertissement.</summary>
    public const string Avertissement =
        "Ce poste fonctionne sous Windows 10, qui ne reçoit plus de mises à jour de sécurité depuis octobre 2025. Le logiciel continue de "
        + "fonctionner normalement ; prévoyez le passage à Windows 11, en commençant par le PC serveur de la pharmacie.";

    /// <summary>Vrai pour Windows 10 (version 10.0, build inférieur à 22000) ; faux pour Windows 11 et toute autre version.</summary>
    public static bool EstWindows10(Version version) =>
        version.Major == 10 && version.Minor == 0 && version.Build is > 0 and < PremierBuildWindows11;

    /// <summary>Texte à afficher pour cette version de Windows, ou null.</summary>
    public static string? AvertissementPour(Version version) => EstWindows10(version) ? Avertissement : null;

    /// <summary>« J'ai compris » donné pendant ce lancement du poste : l'avertissement revient au prochain lancement.</summary>
    public static bool Compris { get; set; }
}
