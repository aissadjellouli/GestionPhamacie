using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pharma.Infrastructure.Securite;

/// <summary>
/// Secrets de l'API du PC serveur (clé des jetons « Jwt:Cle », clé de signature entre serveurs « InterServeurs:Cle », chaîne de connexion
/// « ConnectionStrings:Pharmacie » avec son mot de passe) rangés
/// dans UN fichier de la racine des données (secrets-serveur.dat), protégé par <see cref="IProtectionDonnees"/> (DPAPI machine sous Windows) et
/// dont les droits sont limités (<see cref="FichiersProteges.Restreindre"/> : système, administrateurs, compte qui l'écrit ; le compte du service
/// de l'API s'y ajoute en lecture quand il est donné). Remplace les variables d'environnement « machine » Jwt__Cle et
/// ConnectionStrings__Pharmacie, lisibles par tout compte du PC. L'API les lit au démarrage (la variable d'environnement, si elle existe encore,
/// reste lue avec un avertissement : compatibilité des postes déjà installés).
/// </summary>
public sealed class SecretsServeurFichier(string chemin, IProtectionDonnees protection)
{
    public const string NomFichier = "secrets-serveur.dat";
    public const string Usage = "PharmaOfficine.SecretsServeur";
    public const string CleJwt = "Jwt:Cle";
    public const string ChaineConnexion = "ConnectionStrings:Pharmacie";
    /// <summary>Clé de signature entre les deux serveurs (décision du 2026-11-29), distincte de la clé des jetons ; identique sur les deux serveurs.</summary>
    public const string CleEntreServeurs = "InterServeurs:Cle";

    /// <summary>Clés permises (clé de configuration → nom de la variable d'environnement qu'elles remplacent).</summary>
    public static readonly IReadOnlyDictionary<string, string> Variables = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [CleJwt] = "Jwt__Cle",
        [CleEntreServeurs] = "InterServeurs__Cle",
        [ChaineConnexion] = "ConnectionStrings__Pharmacie"
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object verrou = new();

    public string Emplacement => chemin;

    public static string Chemin(string racineDonnees) => Path.Combine(racineDonnees, NomFichier);

    /// <summary>Nom d'une clé de configuration d'après ce que tape l'exploitant (« Jwt:Cle » ou « Jwt__Cle ») ; null si ce n'est pas un secret connu.</summary>
    public static string? Reconnaitre(string? nom) =>
        Variables.Keys.FirstOrDefault(k => string.Equals(k, nom, StringComparison.OrdinalIgnoreCase))
        ?? Variables.FirstOrDefault(v => string.Equals(v.Value, nom, StringComparison.OrdinalIgnoreCase)).Key;

    /// <summary>Secrets du fichier ; vide s'il n'existe pas. <see cref="CryptographicException"/> si le fichier est illisible (autre PC, copie).</summary>
    public IReadOnlyDictionary<string, string> Lire()
    {
        lock (verrou)
        {
            if (!File.Exists(chemin)) return new Dictionary<string, string>();
            var clair = protection.Deproteger(File.ReadAllBytes(chemin), Usage);
            try
            {
                var lus = JsonSerializer.Deserialize<Dictionary<string, string>>(Encoding.UTF8.GetString(clair), Json) ?? [];
                return lus.Where(p => Variables.ContainsKey(p.Key) && !string.IsNullOrWhiteSpace(p.Value))
                    .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            }
            catch (JsonException e)
            {
                throw new CryptographicException("Fichier des secrets du serveur illisible.", e);
            }
        }
    }

    /// <summary>Ajoute ou remplace les secrets donnés, garde les autres. Écrit à côté puis remplace : jamais de fichier à moitié écrit.</summary>
    /// <param name="lecteursSupplementaires">Comptes Windows qui lisent le fichier en plus (compte du service, ex. « NT SERVICE\Tracodex API »).</param>
    public void Enregistrer(IReadOnlyDictionary<string, string> nouveaux, IEnumerable<string>? lecteursSupplementaires = null)
    {
        foreach (var cle in nouveaux.Keys)
            if (!Variables.ContainsKey(cle)) throw new ArgumentException($"Secret inconnu : {cle}.", nameof(nouveaux));
        lock (verrou)
        {
            var fusion = File.Exists(chemin) ? new Dictionary<string, string>(Lire(), StringComparer.Ordinal) : new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (cle, valeur) in nouveaux) fusion[cle] = valeur;
            var chiffre = protection.Proteger(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fusion, Json)), Usage);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(chemin))!);
            var temporaire = chemin + ".partiel";
            // Revue n° 48 : créé directement avec ses droits restreints ; compte lecteur inconnu : aucun « .partiel » ne reste
            FichiersProteges.CreerProtege(temporaire, chiffre, lecteursSupplementaires);
            File.Move(temporaire, chemin, overwrite: true);
        }
    }
}
