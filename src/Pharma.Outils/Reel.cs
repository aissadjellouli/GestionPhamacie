using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Pharma.Outils;

public sealed class SortieConsole : ISortieOutil
{
    public void EcrireLigne(string texte = "", CouleurSortie couleur = CouleurSortie.Aucune)
    {
        var avant = Console.ForegroundColor;
        try
        {
            Console.ForegroundColor = couleur switch
            {
                CouleurSortie.Cyan => ConsoleColor.Cyan,
                CouleurSortie.Vert => ConsoleColor.Green,
                CouleurSortie.Jaune => ConsoleColor.Yellow,
                CouleurSortie.Rouge => ConsoleColor.Red,
                _ => avant,
            };
            Console.Out.WriteLine(texte);
        }
        finally { Console.ForegroundColor = avant; }
    }

    public void EcrireErreur(string texte) => Console.Error.WriteLine(texte);
}

public sealed class SaisieConsole : ISaisieOutil
{
    public bool Confirmer(string question)
    {
        Console.Out.Write(question + " [O] Oui  [N] Non (défaut : N) : ");
        var reponse = (Console.In.ReadLine() ?? "").Trim();
        return reponse.Equals("O", StringComparison.OrdinalIgnoreCase) || reponse.Equals("Oui", StringComparison.OrdinalIgnoreCase);
    }

    public string DemanderTexte(string invite)
    {
        Console.Out.Write(invite + " : ");
        return (Console.In.ReadLine() ?? "").Trim();
    }

    public string DemanderSecret(string invite)
    {
        Console.Out.Write(invite + " : ");
        if (Console.IsInputRedirected)
        {
            var ligne = Console.In.ReadLine() ?? "";
            Console.Out.WriteLine();
            return ligne;
        }
        var secret = new StringBuilder();
        while (true)
        {
            var touche = Console.ReadKey(intercept: true);
            if (touche.Key == ConsoleKey.Enter) break;
            if (touche.Key == ConsoleKey.Backspace) { if (secret.Length > 0) secret.Length--; }
            else if (!char.IsControl(touche.KeyChar)) secret.Append(touche.KeyChar);
        }
        Console.Out.WriteLine();
        return secret.ToString();
    }
}

/// <summary>Journal des passages : un fichier par jour d'écriture, le même dossier que le contrôle des scripts (garde_script.ps1).</summary>
public sealed class JournalOutil(ISysteme systeme) : IJournalOutil
{
    public void Ecrire(string commande, string niveau, string message) =>
        Ajouter("outils.log", $"{systeme.Maintenant():yyyy-MM-dd HH:mm:ss} {niveau} outil-{commande} {message}");

    public void EcrireControle(string message) =>
        Ajouter("controle-livraison.log", $"{systeme.Maintenant():yyyy-MM-dd HH:mm:ss} CRITIQUE controle-livraison {message}");

    private void Ajouter(string fichier, string ligne)
    {
        try
        {
            var dossier = systeme.Variable("PHARMA_LOGS_SCRIPTS") is { Length: > 0 } v
                ? v
                : Path.Combine(systeme.DossierLogs, "Tracodex", "Scripts");
            Directory.CreateDirectory(dossier);
            File.AppendAllText(Path.Combine(dossier, fichier), ligne + Environment.NewLine, new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // La trace est un confort : un disque ou un droit manquant n'empêche jamais la commande.
        }
    }
}

public sealed class SystemeWindows : ISysteme
{
    public DateTime Maintenant() => DateTime.Now;

    public bool EstAdministrateur()
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var identite = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identite).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    public string? Variable(string nom) => Environment.GetEnvironmentVariable(nom);

    public string? VariableMachine(string nom) => Environment.GetEnvironmentVariable(nom, EnvironmentVariableTarget.Machine);

    public void PoserVariableMachine(string nom, string? valeur) => Environment.SetEnvironmentVariable(nom, valeur, EnvironmentVariableTarget.Machine);

    public string DossierSysteme => Environment.SystemDirectory;
    public string DossierLogs => Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Logs");
    public string DossierProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    public string DossierAppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    public string DossierProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    public Task AttendreAsync(TimeSpan duree, CancellationToken ct) => Task.Delay(duree, ct);

    public async Task<int?> CodeHttpAsync(string url, TimeSpan delai, CancellationToken ct)
    {
        try
        {
            using var client = new HttpClient { Timeout = delai };
            using var reponse = await client.GetAsync(url, ct);
            return (int)reponse.StatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            if (ct.IsCancellationRequested) throw;
            return null;
        }
    }

    public IReadOnlyList<string> AdressesIPv4() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(i => i.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString())
            .Where(ip => !ip.StartsWith("127.", StringComparison.Ordinal) && !ip.StartsWith("169.254.", StringComparison.Ordinal))
            .ToList();
}

public static class ContexteReel
{
    public static ContexteOutil Creer()
    {
        var sortie = new SortieConsole();
        var systeme = new SystemeWindows();
        return new ContexteOutil(sortie, new LanceurProcessus(sortie), systeme, new SaisieConsole(), new JournalOutil(systeme));
    }
}
