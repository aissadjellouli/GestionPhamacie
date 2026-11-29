using System.Text.RegularExpressions;

namespace Pharma.Shared;

/// <summary>
/// Nom du produit visible du client : « Tracodex » (décision du titulaire du 2026-11-29, ancien nom « PharmaOfficine »). Aucune officine n'étant
/// en production, aucun site existant n'est migré ; mais le PC de développement du titulaire garde ses dossiers et ses variables d'environnement
/// sous l'ancien nom, et doit continuer de marcher sans rien changer. D'où deux lectures « nouveau nom d'abord, ancien nom en secours » :
/// <list type="bullet">
/// <item>les dossiers (<see cref="Resoudre"/>, <see cref="Combiner"/>) : si le dossier « Tracodex » est absent et que l'ancien « PharmaOfficine »
/// existe, l'ancien est gardé. Jamais de déplacement automatique : une clé protégée par Windows (DPAPI), un certificat ou un fichier chiffré ne doit
/// pas être séparé de son dossier. Un avertissement est écrit au journal, une seule fois par dossier et par lancement ;</item>
/// <item>les variables d'environnement (<see cref="Variable(string)"/>) : TRACODEX_* d'abord, puis l'ancien nom (PHARMA_*).</item>
/// </list>
/// Ne changent PAS : les noms de clés et de certificats déjà créés, les entropies de protection des fichiers (DPAPI), les rôles PostgreSQL, les espaces de noms.
/// </summary>
#if NOMS_PRODUIT_INTERNE
internal static partial class NomsProduit   // copie compilée dans Pharma.Infrastructure (qui ne référence pas Pharma.Shared)
#else
public static partial class NomsProduit
#endif
{
    /// <summary>Nom du produit pour le client.</summary>
    public const string Actuel = "Tracodex";

    /// <summary>Ancien nom, encore lu en secours (dossiers et variables d'environnement).</summary>
    public const string Ancien = "PharmaOfficine";

    private const string PrefixeCentral = "TRACODEX_CENTRAL_";
    private const string PrefixeAncienCentral = "PHARMA_CLOUD_";
    private const string Prefixe = "TRACODEX_";
    private const string PrefixeAncien = "PHARMA_";

    private static readonly object Verrou = new();
    private static readonly HashSet<string> Annonces = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> EnAttente = [];

    [GeneratedRegex(@"(?<=^|[\\/])Tracodex(?=[\\/]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SegmentProduit();

    // ---- Dossiers ----

    /// <summary>
    /// Chemin dont le premier dossier « Tracodex » est remplacé par « PharmaOfficine » quand le premier n'existe pas et que le second existe ;
    /// sinon le chemin tel quel (aussi quand il ne contient pas « Tracodex », ou quand aucun des deux dossiers n'existe : installation neuve).
    /// Aucun dossier n'est créé ni déplacé.
    /// </summary>
    public static string Resoudre(string chemin)
    {
        if (string.IsNullOrEmpty(chemin)) return chemin;
        var m = SegmentProduit().Match(chemin);
        if (!m.Success) return chemin;
        var nouveau = chemin[..(m.Index + m.Length)];
        var ancien = chemin[..m.Index] + Ancien;
        bool nouveauExiste, ancienExiste;
        try { nouveauExiste = Directory.Exists(nouveau); ancienExiste = Directory.Exists(ancien); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return chemin;
        }
        if (nouveauExiste || !ancienExiste) return chemin;
        Avertir(ancien, $"Le dossier « {nouveau} » n'existe pas : l'ancien dossier « {ancien} » est utilisé tel quel (aucun déplacement automatique, pour ne perdre " +
                        "aucune clé protégée par Windows, aucun certificat ni fichier chiffré). Pour passer au nouveau nom, déplacer le dossier à la main, service arrêté.");
        return ancien + chemin[(m.Index + m.Length)..];
    }

    /// <summary>Chemin « parent\Tracodex\sous-dossiers… » résolu par <see cref="Resoudre"/>.</summary>
    public static string Combiner(string parent, params string[] sousDossiers) =>
        Resoudre(Path.Combine([parent, Actuel, .. sousDossiers]));

    // ---- Variables d'environnement ----

    /// <summary>Ancien nom d'une variable : TRACODEX_CENTRAL_X devient PHARMA_CLOUD_X, TRACODEX_X devient PHARMA_X ; un autre nom reste tel quel.</summary>
    public static string NomAncienVariable(string nom) =>
        nom.StartsWith(PrefixeCentral, StringComparison.Ordinal) ? PrefixeAncienCentral + nom[PrefixeCentral.Length..]
        : nom.StartsWith(Prefixe, StringComparison.Ordinal) ? PrefixeAncien + nom[Prefixe.Length..]
        : nom;

    /// <summary>Valeur de la variable (nom TRACODEX_*), sinon celle de l'ancienne (PHARMA_*) ; null si aucune n'est renseignée.</summary>
    public static string? Variable(string nom) => Variable(nom, Environment.GetEnvironmentVariable);

    /// <summary>Même lecture avec une source donnée (tests, configuration).</summary>
    public static string? Variable(string nom, Func<string, string?> lire)
    {
        if (lire(nom) is { Length: > 0 } valeur) return valeur;
        var ancien = NomAncienVariable(nom);
        return ancien != nom && lire(ancien) is { Length: > 0 } secours ? secours : null;
    }

    // ---- Avertissements ----

    /// <summary>
    /// Écrit au journal les avertissements notés depuis le dernier appel (ancien dossier gardé), puis les oublie : un avertissement par dossier et par
    /// lancement. Les avertissements ne sont jamais écrits au moment de la résolution (le journal peut lui-même être en train de choisir son dossier) :
    /// chaque programme appelle cette méthode une fois, quand son journal existe.
    /// </summary>
    public static void Vider(Action<string> ecrire)
    {
        string[] attente;
        lock (Verrou)
        {
            attente = [.. EnAttente];
            EnAttente.Clear();
        }
        foreach (var message in attente) ecrire(message);
    }

    private static void Avertir(string cle, string message)
    {
        lock (Verrou)
        {
            if (Annonces.Add(cle)) EnAttente.Add(message);
        }
    }
}
