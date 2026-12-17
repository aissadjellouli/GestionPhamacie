using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Pharma.Desktop.Services;

/// <summary>
/// Documents produits au poste (PDF, exports Excel) : rangés dans la GED du serveur (C:\ProgramData\Tracodex\GED\&lt;Type&gt;),
/// et ouverts depuis une copie temporaire du poste. Serveur injoignable : le document est gardé au poste (dossier « A envoyer »)
/// et envoyé à la GED à la connexion suivante.
/// </summary>
public static class Documents
{
    /// <summary>Types de documents (sous-dossiers de la GED), les mêmes que ceux acceptés par le serveur.</summary>
    public static readonly string[] Types = ["Factures", "Rapports", "Clotures", "Registre", "Commandes", "Retours", "Etiquettes", "Inventaires", "Credits", "Financements", "Personnel"];

    /// <summary>CheminLocal : copie à ouvrir au poste ; CheminGed : « Type\nom » dans la GED (null : pas encore envoyé, voir Erreur).</summary>
    public sealed record DocumentRange(string CheminLocal, string? CheminGed, string? Erreur)
    {
        public string Emplacement => CheminGed is { } g ? $"GED du serveur, {g}" : CheminLocal;
    }

    private static string DossierTemporaire => Path.Combine(Path.GetTempPath(), Pharma.Shared.NomsProduit.Actuel);
    private static string DossierAEnvoyer =>
        Pharma.Shared.NomsProduit.Combiner(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "A envoyer");
    /// <summary>Revue n° 89 : documents refusés définitivement par la GED, gardés sur le poste (jamais renvoyés automatiquement).</summary>
    public static string DossierRefuses =>
        Pharma.Shared.NomsProduit.Combiner(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Refusés par la GED");
    // Ancien emplacement des documents (avant la GED) : vidé dans la GED à la première connexion
    private static string AncienDossier =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Pharma Officine");

    public static async Task<DocumentRange> RangerAsync(ApiClient api, string type, string nomFichier, byte[] contenu)
    {
        var nom = string.Concat(nomFichier.Split(Path.GetInvalidFileNameChars()));
        var (ged, erreur, refusDefinitif) = await api.DeposerGedSuiviAsync(type, nom, contenu);
        if (erreur is null)
            return new DocumentRange(Ecrire(Path.Combine(DossierTemporaire, type), nom, contenu), ged, null);
        // Revue n° 89 : refus définitif de la GED (trop gros, type ou contenu non accepté) : jamais dans « A envoyer », qu'il bloquerait à
        // chaque connexion ; gardé sur ce poste dans « Refusés », et dit tel quel
        if (refusDefinitif)
            return new DocumentRange(Ecrire(Path.Combine(DossierRefuses, type), nom, contenu), null,
                $"Document refusé par la GED du serveur ({erreur}) : il ne sera pas envoyé. Il est gardé sur ce poste, dans « {DossierRefuses} ».");
        // Pas rangé : gardé au poste jusqu'à la prochaine connexion (pas dans le dossier temporaire, que Windows peut vider)
        var local = Ecrire(Path.Combine(DossierAEnvoyer, type), nom, contenu);
        return new DocumentRange(local, null, $"Document non rangé dans la GED du serveur ({erreur}) : gardé sur ce poste et envoyé à la prochaine connexion.");
    }

    /// <summary>Document de passage (ticket vu à l'écran) : enregistré sur ce poste seulement, jamais dans la GED, puis ouvert.</summary>
    public static void OuvrirSurCePoste(string type, string nomFichier, byte[] contenu) =>
        Ouvrir(Ecrire(Path.Combine(DossierTemporaire, type), string.Concat(nomFichier.Split(Path.GetInvalidFileNameChars())), contenu));

    private static string Ecrire(string dossier, string nom, byte[] contenu)
    {
        Directory.CreateDirectory(dossier);
        var chemin = Path.Combine(dossier, nom);
        try
        {
            File.WriteAllBytes(chemin, contenu);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fichier du même nom resté ouvert (Excel, visionneuse PDF) : le document est enregistré sous un autre nom
            chemin = Path.Combine(dossier, $"{Path.GetFileNameWithoutExtension(nom)} ({DateTime.Now:HHmmss}){Path.GetExtension(nom)}");
            File.WriteAllBytes(chemin, contenu);
        }
        return chemin;
    }

    /// <summary>Types dont la copie ouverte au poste est effacée (salaires et avances, réservés au titulaire ; revue du 2026-12-17).</summary>
    public static readonly string[] TypesConfidentiels = ["Personnel"];

    /// <summary>
    /// Revue du 2026-12-17 : les reçus d'avance et états des salaires ouverts au poste ne restent pas dans le dossier temporaire, lisible
    /// par la session Windows partagée de la caisse. Appelé au lancement et à chaque fermeture de session (déconnexion, changement
    /// d'utilisateur, jeton refusé). Le document reste dans la GED du serveur ; un fichier encore ouvert par la visionneuse est effacé à la
    /// fois suivante. Les documents en attente d'envoi (« A envoyer ») ne sont pas touchés : ils partent puis sont supprimés à la connexion.
    /// </summary>
    public static int EffacerCopiesConfidentielles(string? racine = null)
    {
        var effaces = 0;
        foreach (var type in TypesConfidentiels)
        {
            var dossier = Path.Combine(racine ?? DossierTemporaire, type);
            if (!Directory.Exists(dossier)) continue;
            foreach (var f in Directory.EnumerateFiles(dossier))
            {
                try { File.Delete(f); effaces++; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        return effaces;
    }

    private static int migration;

    /// <summary>
    /// Une fois par lancement, après la connexion : documents de l'ancien dossier Documents\Pharma Officine et documents restés
    /// au poste (serveur injoignable) envoyés à la GED du serveur, puis supprimés du poste. Le serveur n'écrase jamais un document.
    /// </summary>
    /// <summary>Bilan d'une migration : documents envoyés à la GED, et documents refusés définitivement (mis de côté dans « Refusés »).</summary>
    public sealed record BilanMigration(int Envoyes, IReadOnlyList<string> Refuses);

    /// <summary>Bilan de la dernière migration de ce lancement (null : pas encore faite) ; affiché par la mise en page s'il y a des refus.</summary>
    public static BilanMigration? DernierBilan { get; private set; }

    public static async Task<int> MigrerAsync(ApiClient api)
    {
        if (Interlocked.Exchange(ref migration, 1) == 1) return 0;
        var envoyes = 0;
        var refuses = new List<string>();
        foreach (var racine in new[] { AncienDossier, DossierAEnvoyer })
        {
            if (!Directory.Exists(racine)) continue;
            foreach (var type in Types)
            {
                var dossier = Path.Combine(racine, type);
                if (!Directory.Exists(dossier)) continue;
                var (n, ecartes, panne) = await EnvoiDocumentsDiffere.EnvoyerDossierAsync(dossier, Path.Combine(DossierRefuses, type), async (nom, contenu) =>
                {
                    var (_, erreur, definitif) = await api.DeposerGedSuiviAsync(type, nom, contenu);
                    return (erreur, definitif);
                });
                envoyes += n;
                refuses.AddRange(ecartes);
                if (panne) { migration = 0; DernierBilan = new BilanMigration(envoyes, refuses); return envoyes; }
                try { if (!Directory.EnumerateFileSystemEntries(dossier).Any()) Directory.Delete(dossier); } catch (IOException) { }
            }
            try { if (!Directory.EnumerateFileSystemEntries(racine).Any()) Directory.Delete(racine); } catch (IOException) { }
        }
        DernierBilan = new BilanMigration(envoyes, refuses);
        return envoyes;
    }

    /// <summary>
    /// Ouvre le fichier avec l'application par défaut (visionneuse PDF), d'où l'on peut l'imprimer. Sans application
    /// associée, c'est son dossier qui s'ouvre : le fichier est déjà enregistré, le poste ne doit pas s'arrêter pour cela.
    /// </summary>
    public static void Ouvrir(string chemin)
    {
        try
        {
            Process.Start(new ProcessStartInfo(chemin) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{chemin}\"") { UseShellExecute = true }); }
            catch (Exception ex2) when (ex2 is Win32Exception or InvalidOperationException or IOException) { }
        }
    }
}
