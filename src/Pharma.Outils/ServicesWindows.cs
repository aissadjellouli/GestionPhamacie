using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>Services Windows et contrôle de santé de l'API, par sc.exe (arguments en liste) et HTTP.</summary>
public static class ServicesWindows
{
    private const string ScExe = "sc.exe";
    public static readonly string[] AdressesHealthcheck = ["https://localhost:5443/api/healthcheck", "http://localhost:5080/api/healthcheck"];

    /// <summary>« Stopped », « Running », « StartPending »… ; null si le service n'existe pas.</summary>
    public static async Task<string?> EtatAsync(ContexteOutil c, string nom, CancellationToken ct)
    {
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["query", nom]), ct);
        if (r.Code != 0) return null;
        var m = Regex.Match(r.Texte, @"STATE\s*:\s*\d+\s+(?<etat>[A-Z_]+)");
        if (!m.Success) return null;
        return string.Concat(m.Groups["etat"].Value.Split('_').Select(p => p[..1] + p[1..].ToLowerInvariant()));
    }

    /// <summary>Compte sous lequel tourne le service (« LocalSystem », « NT SERVICE\Tracodex API »…), null s'il est inconnu.</summary>
    public static async Task<string?> CompteAsync(ContexteOutil c, string nom, CancellationToken ct)
    {
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["qc", nom]), ct);
        if (r.Code != 0) return null;
        var m = Regex.Match(r.Texte, @"SERVICE_START_NAME\s*:\s*(?<compte>.+)");
        return m.Success ? m.Groups["compte"].Value.Trim() : null;
    }

    public static async Task ConfigurerCompteAsync(ContexteOutil c, string nom, string compte, CancellationToken ct)
    {
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["config", nom, "obj=", compte]), ct);
        if (r.Code != 0) throw new ExceptionOutil($"sc.exe config a échoué (code {r.Code}).");
    }

    public static async Task<int> DemarrerAsync(ContexteOutil c, string nom, CancellationToken ct) =>
        (await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["start", nom]), ct)).Code;

    /// <summary>Arrête le service s'il tourne (sans erreur s'il est déjà arrêté) et attend son arrêt (30 s au plus).</summary>
    public static async Task ArreterAsync(ContexteOutil c, string nom, CancellationToken ct)
    {
        await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["stop", nom]), ct);
        await AttendreEtatAsync(c, nom, "Stopped", ct);
    }

    public static async Task RedemarrerAsync(ContexteOutil c, string nom, CancellationToken ct)
    {
        await ArreterAsync(c, nom, ct);
        var code = await DemarrerAsync(c, nom, ct);
        if (code != 0) throw new ExceptionOutil($"Le service « {nom} » n'a pas démarré (sc.exe start, code {code}).");
        await AttendreEtatAsync(c, nom, "Running", ct);
    }

    /// <summary>Noms des services dont le nom commence par <paramref name="prefixe"/> (sans tenir compte de la casse), dans l'ordre alphabétique.</summary>
    public static async Task<IReadOnlyList<string>> ListerAsync(ContexteOutil c, string prefixe, CancellationToken ct)
    {
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["query", "type=", "service", "state=", "all"]), ct);
        if (r.Code != 0) return [];
        return Regex.Matches(r.Texte, @"SERVICE_NAME:\s*(?<nom>\S[^\r\n]*?)\s*(?:\r?\n|$)").Select(m => m.Groups["nom"].Value)
            .Where(n => n.StartsWith(prefixe, StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Ligne de commande du service (BINARY_PATH_NAME), null s'il est inconnu.</summary>
    public static async Task<string?> CheminBinaireAsync(ContexteOutil c, string nom, CancellationToken ct)
    {
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["qc", nom]), ct);
        if (r.Code != 0) return null;
        var m = Regex.Match(r.Texte, @"BINARY_PATH_NAME\s*:\s*(?<chemin>.+)");
        return m.Success ? m.Groups["chemin"].Value.Trim() : null;
    }

    /// <summary>« Auto », « Manual » ou « Disabled » (comme Win32_Service.StartMode), null si le service est inconnu.</summary>
    public static async Task<string?> ModeDemarrageAsync(ContexteOutil c, string nom, CancellationToken ct)
    {
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["qc", nom]), ct);
        if (r.Code != 0) return null;
        var m = Regex.Match(r.Texte, @"START_TYPE\s*:\s*\d+\s+(?<type>[A-Z_]+)");
        if (!m.Success) return null;
        return m.Groups["type"].Value switch
        {
            "AUTO_START" => "Auto",
            "DEMAND_START" => "Manual",
            "DISABLED" => "Disabled",
            "BOOT_START" => "Boot",
            "SYSTEM_START" => "System",
            var autre => autre,
        };
    }

    /// <summary>Démarrage automatique et relance en cas d'arrêt avec erreur (l'API en veille s'arrête avec le code 10 une fois la base promue : « failureflag 1 » le compte comme un échec). Réglages seulement.</summary>
    public static async Task ConfigurerRelanceAsync(ContexteOutil c, string nom, CancellationToken ct)
    {
        await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["config", nom, "start=", "auto"]), ct);
        await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["failure", nom, "reset=", "86400", "actions=", "restart/5000/restart/5000/restart/30000"]), ct);
        await c.Lanceur.LancerAsync(new DemandeProcessus(ScExe, ["failureflag", nom, "1"]), ct);
    }

    /// <summary>Démarre le service et attend qu'il tourne (comme Start-Service) ; refus si sc.exe échoue.</summary>
    public static async Task DemarrerEtAttendreAsync(ContexteOutil c, string nom, CancellationToken ct)
    {
        var code = await DemarrerAsync(c, nom, ct);
        if (code != 0) throw new ExceptionOutil($"Le service « {nom} » n'a pas démarré (sc.exe start, code {code}).");
        await AttendreEtatAsync(c, nom, "Running", ct);
    }

    /// <summary>Arrête le service (sans erreur s'il est absent ou déjà arrêté) et attend son arrêt.</summary>
    public static async Task ArreterSiPresentAsync(ContexteOutil c, string nom, CancellationToken ct)
    {
        if (await EtatAsync(c, nom, ct) is null) return;
        await ArreterAsync(c, nom, ct);
    }

    private static async Task AttendreEtatAsync(ContexteOutil c, string nom, string attendu, CancellationToken ct)
    {
        for (var i = 0; i < 30; i++)
        {
            if (await EtatAsync(c, nom, ct) == attendu) return;
            await c.Systeme.AttendreAsync(TimeSpan.FromSeconds(1), ct);
        }
    }

    /// <summary>
    /// Attend que /api/healthcheck réponde (30 essais, 2 s entre deux) : code HTTP et adresse qui a répondu, ou null. Revue n° 42 : l'adresse
    /// est rendue, pour qu'un repli sur HTTP (HTTPS des postes en panne) ne passe jamais pour un succès complet.
    /// </summary>
    public static async Task<(int Code, string Url)?> AttendreHealthcheckAsync(ContexteOutil c, CancellationToken ct)
    {
        for (var i = 0; i < 30; i++)
        {
            await c.Systeme.AttendreAsync(TimeSpan.FromSeconds(2), ct);
            foreach (var url in AdressesHealthcheck)
                if (await c.Systeme.CodeHttpAsync(url, TimeSpan.FromSeconds(3), ct) is { } code and >= 200 and < 300) return (code, url);
        }
        return null;
    }

    /// <summary>Revue n° 42 : message si seul HTTP (5080) a répondu : le HTTPS des postes (5443) ne fonctionne pas.</summary>
    public static string? AvertissementHttps((int Code, string Url)? reponse) =>
        reponse is { Url: var u } && !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? "Seul HTTP (localhost:5080) répond : le HTTPS des postes (port 5443) ne répond pas. Les postes ne pourront pas se connecter. "
              + "Cause possible après le passage au compte du service : ce compte ne peut pas lire la clé privée du certificat HTTPS (À VÉRIFIER avec "
              + "certlm.msc › certificat › Gérer les clés privées). Voir le journal de l'API (C:\\Logs\\Tracodex\\Api), puis -Annuler si besoin."
            : null;
}
