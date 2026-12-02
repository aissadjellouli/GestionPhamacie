namespace Pharma.Desktop.Services;

public enum EtatWebView
{
    /// <summary>Moteur web (WebView2 Runtime) présent et assez récent.</summary>
    Conforme,
    /// <summary>Aucun WebView2 Runtime installé : le poste ne peut pas afficher ses écrans.</summary>
    Absent,
    /// <summary>Version installée plus ancienne que la version minimale exigée.</summary>
    TropAncien,
    /// <summary>Version lue mais illisible (format inattendu) : constat journalisé, le poste démarre.</summary>
    Illisible,
}

/// <summary>Résultat du contrôle : l'état, la version trouvée (null si absent) et le message à montrer (null si conforme).</summary>
public sealed record ControleWebView(EtatWebView Etat, string? Installee, string? Message);

/// <summary>
/// Version minimale du moteur web (WebView2 Runtime) exigée au démarrage du poste (2026-12-02), et décision prise d'après la version installée.
/// <para>
/// <b>Source de la valeur minimale</b> : le poste embarque le SDK Microsoft.Web.WebView2 1.0.3179.45 (tiré par Microsoft.AspNetCore.Components.WebView.Wpf 10.0.20 ;
/// constaté dans le dossier des paquets NuGet restaurés). Les notes de version de ce SDK (« Release SDK 1.0.3179.45, for Runtime 135 (Apr. 7, 2025) ») disent :
/// « pour une compatibilité complète des API, ce SDK exige le WebView2 Runtime 135.0.3179.45 ou plus récent »
/// (learn.microsoft.com/microsoft-edge/webview2/release-notes/sdk/1-0-3179-45). Le seuil absolu de création d'un WebView2 est plus bas (86.0.616.0,
/// learn.microsoft.com/microsoft-edge/webview2/concepts/versioning), mais le poste retient le seuil de compatibilité complète du SDK livré.
/// Un changement de SDK dans Directory.Packages.props impose de relire cette valeur (test d'architecture associé).
/// </para>
/// La comparaison réelle est faite par <c>CoreWebView2Environment.CompareBrowserVersions</c> (injectée) ; <see cref="Comparer"/> en est l'équivalent testable.
/// </summary>
public static class VersionWebView
{
    /// <summary>WebView2 Runtime minimal (voir la source dans le résumé de la classe).</summary>
    public const string Minimale = "135.0.3179.45";

    /// <summary>Page officielle de Microsoft où se télécharge le WebView2 Runtime (installeur « Evergreen »).</summary>
    public const string PageTelechargement = "https://developer.microsoft.com/microsoft-edge/webview2";

    /// <summary>
    /// Décide d'après la version installée (null ou vide : absente). <paramref name="comparer"/> : comparaison de deux versions
    /// (négatif, 0 ou positif) ; elle peut lever <see cref="ArgumentException"/> sur une version illisible.
    /// </summary>
    public static ControleWebView Controler(string? installee, Func<string, string, int> comparer)
    {
        if (string.IsNullOrWhiteSpace(installee))
            return new(EtatWebView.Absent, null,
                "Le moteur d’affichage du poste (Microsoft Edge WebView2 Runtime) n’est pas installé sur ce PC.\n\n"
                + $"Installez-le (gratuit, fourni par Microsoft) : {PageTelechargement}\n\nPuis relancez Tracodex.");
        try
        {
            if (comparer(installee, Minimale) >= 0) return new(EtatWebView.Conforme, installee, null);
        }
        catch (ArgumentException)
        {
            return new(EtatWebView.Illisible, installee, null);
        }
        return new(EtatWebView.TropAncien, installee,
            $"Le moteur d’affichage du poste (Microsoft Edge WebView2 Runtime) est trop ancien : version {installee}, {Minimale} ou plus récente demandée.\n\n"
            + $"Mettez à jour Microsoft Edge WebView2 Runtime : {PageTelechargement}\n(ou laissez Windows Update le faire), puis relancez Tracodex.");
    }

    /// <summary>
    /// Comparaison de deux versions « a.b.c.d » (un suffixe de canal après un espace est ignoré) : même ordre que <c>CompareBrowserVersions</c>
    /// pour des versions bien formées ; sert aux tests. Lève <see cref="ArgumentException"/> si une version est mal formée.
    /// </summary>
    public static int Comparer(string a, string b)
    {
        var x = Decouper(a);
        var y = Decouper(b);
        for (var i = 0; i < 4; i++)
            if (x[i] != y[i]) return x[i].CompareTo(y[i]);
        return 0;
    }

    private static int[] Decouper(string version)
    {
        var parties = version.Trim().Split(' ')[0].Split('.');
        if (parties.Length != 4) throw new ArgumentException("Version attendue au format a.b.c.d.", nameof(version));
        var nombres = new int[4];
        for (var i = 0; i < 4; i++)
            if (!int.TryParse(parties[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out nombres[i]))
                throw new ArgumentException("Version attendue au format a.b.c.d.", nameof(version));
        return nombres;
    }
}
