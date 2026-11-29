using System.Reflection;
using Pharma.Application.Livraison;
using Pharma.Infrastructure.Securite;
using Pharma.Shared.Journalisation;

namespace Pharma.Api.Securite;

/// <summary>
/// Contrôle de la livraison au démarrage de l'API (lot S2, décision du titulaire du 2026-11-29) : si un fichier livré (.dll, .exe, script,
/// SQL…) est modifié, absent ou ajouté par rapport au manifeste signé par l'éditeur, l'API REFUSE de démarrer, avec un message clair
/// et une ligne au journal. Le contrôle n'existe que dans une livraison fabriquée par scripts\mep\creer_livraison.ps1 (métadonnée
/// d'assembly « ControleLivraison » posée à la publication) : un poste de développement ne change pas. Aucun réglage local ne le désactive ;
/// la sortie de secours est un nouveau manifeste signé par l'éditeur (docs/protection-du-code.md § 10.4).
/// </summary>
public static class ControleLivraisonDemarrage
{
    public const string MetadonneeControle = "ControleLivraison";
    public const string MetadonneeCleEssai = "ClePubliqueEssai";

    public static bool Actif(Assembly assembly) => Metadonnee(assembly, MetadonneeControle) == "oui";

    private static string? Metadonnee(Assembly assembly, string cle) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == cle)?.Value;

    /// <summary>Clés de vérification : celles du programme ; la clé de test d'une livraison d'essai (option de fabrication) s'y ajoute.</summary>
    public static IReadOnlyList<byte[]> Cles(Assembly assembly)
    {
        var cles = CleLivraison.Publiques.ToList();
        if (Metadonnee(assembly, MetadonneeCleEssai) is { Length: > 0 } essai) cles.Add(Convert.FromBase64String(essai));
        return cles;
    }

    /// <summary>Dossiers contrôlés au démarrage : celui de l'API et, s'il existe à côté, « scripts ». Poste : contrôlé à l'installation seulement.</summary>
    public static (string Racine, List<string> Dossiers) Perimetre(string dossierApi)
    {
        var api = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dossierApi));
        var racine = Path.GetDirectoryName(api) ?? api;
        var dossiers = new List<string> { Path.GetFileName(api) };
        if (Directory.Exists(Path.Combine(racine, "scripts"))) dossiers.Add("scripts");
        return (racine, dossiers);
    }

    /// <summary>Null : démarrage autorisé. Sinon : code de sortie (1), message écrit et journal alimenté.</summary>
    public static async Task<int?> ControlerAsync(Assembly assembly, string dossierApi, IConfiguration configuration, string dossierPharma, CancellationToken ct = default)
    {
        if (!Actif(assembly)) return null;
        var (racine, dossiers) = Perimetre(dossierApi);
        var resultat = await ControleLivraison.ControlerAsync(racine, dossiers, Cles(assembly), ct);
        if (resultat.Conforme)
        {
            Console.WriteLine($"Livraison : {resultat.Resume()}{(resultat.Essai ? " LIVRAISON D'ESSAI (clé de test) : ne se livre pas en officine." : "")}");
            foreach (var d in dossiers)
            {
                try { PoserDroits(Path.Combine(racine, d), d); }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException)
                {
                    Console.WriteLine($"Livraison : droits en lecture seule non posés sur {d} (compte sans droit d'administrateur).");
                }
            }
            return null;
        }
        var message = "Démarrage refusé : la livraison ne correspond plus au manifeste signé par l'éditeur (fichier modifié, absent ou ajouté). "
                      + "Réinstallez la livraison d'origine, ou demandez à l'éditeur un nouveau manifeste signé. Détail : " + resultat.Resume();
        Console.Error.WriteLine(message);
        EcrireJournal(configuration, dossierPharma, message);
        return 1;
    }

    /// <summary>
    /// Dossier « scripts » : SYSTEM, Administrateurs et compte de l'API seulement (aucun accès pour les utilisateurs, décision du 2026-11-29) ;
    /// les autres dossiers livrés : lecture et exécution pour les utilisateurs, contrôle total pour SYSTEM et les administrateurs.
    /// </summary>
    internal static void PoserDroits(string dossier, string nom) =>
        Pharma.Outils.DroitsLivraison.Appliquer(dossier, Pharma.Outils.DroitsLivraison.PourDossier(nom, Pharma.Outils.DroitsLivraison.CompteDuProcessus()));

    private static void EcrireJournal(IConfiguration configuration, string dossierPharma, string message)
    {
        try
        {
            var options = configuration.GetSection("Journaux").Get<OptionsJournalFichier>() ?? new OptionsJournalFichier();
            var ancien = Path.Combine(dossierPharma, "Journaux");
            if (configuration["Journaux:Dossier"] is not { } regle || (regle.Length > 0 && Pharma.Infrastructure.Systeme.DossiersDonnees.CheminUtilisable(regle) is null))
                options.Dossier = DossiersJournaux.Choisir(DossiersJournaux.Windows(DossiersJournaux.Api), ancien);
            using var fournisseur = new JournalFichierProvider(options);
            fournisseur.CreateLogger("Pharma.Livraison").LogCritical("{Message}", message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Journal non écrit ({e.GetType().Name}).");
        }
    }
}
