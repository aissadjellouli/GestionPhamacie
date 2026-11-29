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

    private static async Task AttendreEtatAsync(ContexteOutil c, string nom, string attendu, CancellationToken ct)
    {
        for (var i = 0; i < 30; i++)
        {
            if (await EtatAsync(c, nom, ct) == attendu) return;
            await c.Systeme.AttendreAsync(TimeSpan.FromSeconds(1), ct);
        }
    }

    /// <summary>Attend que /api/healthcheck réponde (30 essais, 2 s entre deux) : code HTTP ou null.</summary>
    public static async Task<int?> AttendreHealthcheckAsync(ContexteOutil c, CancellationToken ct)
    {
        for (var i = 0; i < 30; i++)
        {
            await c.Systeme.AttendreAsync(TimeSpan.FromSeconds(2), ct);
            foreach (var url in AdressesHealthcheck)
                if (await c.Systeme.CodeHttpAsync(url, TimeSpan.FromSeconds(3), ct) is { } code and >= 200 and < 300) return code;
        }
        return null;
    }
}
