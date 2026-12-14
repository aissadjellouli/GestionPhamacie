using System.Diagnostics;
using System.Text;

namespace Pharma.Outils;

/// <summary>
/// Appel d'un programme externe (psql, pg_dump, sc.exe, icacls, netsh, robocopy…). Les arguments forment une LISTE (jamais une chaîne de
/// commande assemblée). Les secrets (PGPASSWORD) passent par <see cref="Environnement"/>, propre au processus enfant : jamais sur la ligne de commande.
/// </summary>
public sealed record DemandeProcessus(string Executable, IReadOnlyList<string> Arguments)
{
    /// <summary>Variables d'environnement ajoutées (valeur null : variable retirée) au processus enfant seulement.</summary>
    public IReadOnlyDictionary<string, string?>? Environnement { get; init; }
    /// <summary>Texte envoyé sur l'entrée standard (UTF-8 sans signature), puis entrée fermée.</summary>
    public string? Entree { get; init; }
    /// <summary>Les lignes produites sont aussi écrites sur la sortie de l'outil au fur et à mesure (comme un programme lancé dans la console).</summary>
    public bool Afficher { get; init; }
    /// <summary>Le programme garde la console de l'outil (entrée, sortie, erreur) : il pose lui-même ses questions (mot de passe tapé par le titulaire). Rien n'est capté.</summary>
    public bool Interactif { get; init; }
}

public sealed record ResultatProcessus(int Code, IReadOnlyList<string> Sortie, IReadOnlyList<string> Erreur)
{
    public IReadOnlyList<string> Lignes => [.. Sortie, .. Erreur];
    public string Texte => string.Join("\n", Lignes);
}

public interface ILanceurProcessus
{
    Task<ResultatProcessus> LancerAsync(DemandeProcessus demande, CancellationToken ct);
}

public sealed class LanceurProcessus(ISortieOutil sortie) : ILanceurProcessus
{
    public async Task<ResultatProcessus> LancerAsync(DemandeProcessus demande, CancellationToken ct)
    {
        var info = new ProcessStartInfo(demande.Executable)
        {
            RedirectStandardOutput = !demande.Interactif,
            RedirectStandardError = !demande.Interactif,
            RedirectStandardInput = !demande.Interactif && demande.Entree is not null,
            UseShellExecute = false,
            CreateNoWindow = !demande.Interactif,
        };
        if (!demande.Interactif)
        {
            info.StandardOutputEncoding = new UTF8Encoding(false);
            info.StandardErrorEncoding = new UTF8Encoding(false);
        }
        foreach (var a in demande.Arguments) info.ArgumentList.Add(a);
        if (demande.Entree is not null) info.StandardInputEncoding = new UTF8Encoding(false);
        if (demande.Environnement is not null)
            foreach (var (nom, valeur) in demande.Environnement)
            {
                if (valeur is null) info.Environment.Remove(nom); else info.Environment[nom] = valeur;
            }

        Process process;
        try { process = Process.Start(info) ?? throw new ExceptionOutil($"Programme non démarré : {Path.GetFileName(demande.Executable)}."); }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new ExceptionOutil($"Programme introuvable ou refusé : {Path.GetFileName(demande.Executable)} ({e.Message}).");
        }
        using (process)
        {
            if (demande.Interactif)
            {
                try { await process.WaitForExitAsync(ct); }
                catch (OperationCanceledException)
                {
                    try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    throw;
                }
                return new ResultatProcessus(process.ExitCode, [], []);
            }
            var sorties = new List<string>();
            var erreurs = new List<string>();
            async Task Lire(StreamReader lecteur, List<string> cible, bool erreur)
            {
                string? ligne;
                while ((ligne = await lecteur.ReadLineAsync(ct)) is not null)
                {
                    cible.Add(ligne);
                    if (demande.Afficher && ligne.Length > 0) { if (erreur) sortie.EcrireErreur(ligne); else sortie.EcrireLigne(ligne); }
                }
            }
            var lectures = new[] { Lire(process.StandardOutput, sorties, false), Lire(process.StandardError, erreurs, true) };
            if (demande.Entree is not null)
            {
                await process.StandardInput.WriteAsync(demande.Entree.AsMemory(), ct);
                process.StandardInput.Close();
            }
            try
            {
                await Task.WhenAll(lectures);
                await process.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw;
            }
            return new ResultatProcessus(process.ExitCode, sorties, erreurs);
        }
    }
}

/// <summary>
/// Pose le nom d'application PostgreSQL « Tracodex.Outil.&lt;commande&gt; » (variable PGAPPNAME, lue par psql, pg_dump, pg_restore et pg_basebackup) sur chaque
/// connexion que l'outil ouvre, sans écraser un nom déjà donné par la commande. L'API reconnaît ce préfixe : elle journalise ces sessions sans alerte urgente.
/// </summary>
public sealed class LanceurNommeApplication(ILanceurProcessus suivant, string commande) : ILanceurProcessus
{
    public const string Prefixe = "Tracodex.Outil";
    private static readonly string[] ProgrammesPostgres = ["psql", "pg_dump", "pg_restore", "pg_basebackup", "pg_dumpall"];

    /// <summary>« Tracodex.Outil.sauvegarde_pharmacie » : caractères sûrs pour un nom d'application (lettres, chiffres, _ . -), 63 au plus.</summary>
    public static string Nom(string commande)
    {
        var propre = new string(commande.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-' ? c : '_').ToArray());
        var nom = $"{Prefixe}.{propre}";
        return nom.Length > 63 ? nom[..63] : nom;
    }

    public Task<ResultatProcessus> LancerAsync(DemandeProcessus demande, CancellationToken ct)
    {
        var programme = Path.GetFileNameWithoutExtension(demande.Executable);
        if (ProgrammesPostgres.Contains(programme, StringComparer.OrdinalIgnoreCase)
            && demande.Environnement?.ContainsKey("PGAPPNAME") != true)
        {
            var env = demande.Environnement is null
                ? new Dictionary<string, string?>()
                : new Dictionary<string, string?>(demande.Environnement);
            env["PGAPPNAME"] = Nom(commande);
            demande = demande with { Environnement = env };
        }
        return suivant.LancerAsync(demande, ct);
    }
}

internal sealed class ComptesTemporairesAbsents : IComptesTemporaires
{
    private static ExceptionOutil Refus() => new("Comptes Windows : disponible sous Windows seulement.");
    public bool Existe(string nom) => false;
    public void CreerTemporaire(string nom, string motDePasse, string description, DateTime expirationLocale, bool administrateur) => throw Refus();
    public void Desactiver(string nom) => throw Refus();
    public bool SupprimerAvecProfil(string nom) => throw Refus();
    public IReadOnlyList<string> MembresAdministrateurs() => throw Refus();
}

internal sealed class AuditFichiersAbsents : IAuditFichiers
{
    public void AjouterLecture(string dossier, string compte) => throw new ExceptionOutil("Audit des fichiers : disponible sous Windows seulement.");
    public void Retirer(string dossier, string compte) => throw new ExceptionOutil("Audit des fichiers : disponible sous Windows seulement.");
}
