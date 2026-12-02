namespace Pharma.Desktop.Services;

/// <summary>
/// Arguments du moteur web (WebView2) posés par le poste, dont « Désactiver l'accélération graphique » (réglage de ce poste, 2026-12-02).
/// Le poste ne remplace jamais ce qui existe : les arguments déjà fournis au contrôle sont gardés, « --disable-gpu » est ajouté à la suite.
/// La variable d'environnement WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS reste active : WebView2 l'ajoute lui-même aux arguments du programme
/// (documentation de CreateCoreWebView2EnvironmentWithOptions : « additionalBrowserArguments specified in environment variable … is appended »).
/// </summary>
public static class ArgumentsMoteurWeb
{
    public const string SansAccelerationGraphique = "--disable-gpu";

    /// <summary>Nom de la variable d'environnement lue par WebView2 lui-même (jamais écrite par le poste).</summary>
    public const string VariableEnvironnement = "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS";

    /// <summary>
    /// Arguments à donner au moteur web. <paramref name="dejaPoses"/> : ceux déjà présents sur le contrôle (gardés tels quels) ;
    /// <paramref name="variable"/> : valeur de la variable d'environnement (sert seulement à ne pas répéter l'option).
    /// </summary>
    public static string? Calculer(bool desactiverAcceleration, string? dejaPoses, string? variable)
    {
        if (!desactiverAcceleration || Contient(dejaPoses) || Contient(variable)) return dejaPoses;
        return string.IsNullOrWhiteSpace(dejaPoses) ? SansAccelerationGraphique : dejaPoses.TrimEnd() + " " + SansAccelerationGraphique;
    }

    private static bool Contient(string? arguments) =>
        arguments is { Length: > 0 } && arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(a => string.Equals(a, SansAccelerationGraphique, StringComparison.OrdinalIgnoreCase));
}
