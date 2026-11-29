using System.Security.Cryptography;
using System.Text;
using Pharma.Application.SecondServeur;
using Pharma.Infrastructure.Securite;

namespace Pharma.Api.Securite;

/// <summary>
/// Lecture des secrets du PC serveur (clé des jetons, chaîne de connexion) au démarrage de l'API. Ordre : la variable d'environnement, si elle
/// existe encore (postes installés avant le 2026-11-29), l'emporte avec un avertissement au journal ; sinon la valeur du fichier protégé
/// <see cref="SecretsServeurFichier"/> ; sinon appsettings (poste de développement). Aucun avertissement ne contient une valeur.
/// </summary>
public static class SecretsServeur
{
    /// <summary>Ajoute les secrets du fichier à la configuration (après les variables d'environnement) et rend les avertissements à journaliser.</summary>
    public static IReadOnlyList<string> Appliquer(IConfigurationBuilder configuration, SecretsServeurFichier fichier, Func<string, string?>? variable = null)
    {
        variable ??= nom => Environment.GetEnvironmentVariable(nom);
        var avertissements = new List<string>();
        IReadOnlyDictionary<string, string> lus;
        try { lus = fichier.Lire(); }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            lus = new Dictionary<string, string>();
            avertissements.Add($"Secrets du serveur ({fichier.Emplacement}) illisibles par ce compte ({e.GetType().Name}) : fichier copié d'un autre PC, ou droits du compte du service à régler "
                               + "(docs/mise-en-production.md, « Secrets du serveur »). Les variables d'environnement, si elles existent, sont utilisées.");
        }
        var aAjouter = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (cle, nomVariable) in SecretsServeurFichier.Variables)
        {
            var enVariable = !string.IsNullOrWhiteSpace(variable(nomVariable));
            if (enVariable)
                avertissements.Add($"{nomVariable} est lue dans une variable d'environnement : lisible par tout compte de ce PC. "
                                   + "Déplacez-la dans le fichier protégé (Pharma.Api.exe --migrer-secrets, scripts\\mep\\migrer-secrets-serveur.ps1).");
            else if (lus.TryGetValue(cle, out var valeur)) aAjouter[cle] = valeur;
        }
        if (aAjouter.Count > 0) configuration.AddInMemoryCollection(aAjouter);
        return avertissements;
    }
}

/// <summary>
/// Gestion des secrets du serveur en ligne de commande (le serveur ne démarre pas ; ni base ni clé des jetons exigées ; invite de commandes en
/// administrateur) :
/// <list type="bullet">
/// <item>--migrer-secrets [--compte-service "NT SERVICE\PharmaOfficine API"] : copie Jwt__Cle, InterServeurs__Cle et ConnectionStrings__Pharmacie (variables du processus, puis
/// variables « machine ») dans le fichier protégé. Ne retire rien : scripts\mep\migrer-secrets-serveur.ps1 contrôle puis retire les variables.</item>
/// <item>--definir-secret Jwt:Cle | InterServeurs:Cle | ConnectionStrings:Pharmacie [--compte-service X] : la valeur est lue sur l'entrée standard (jamais en argument).</item>
/// <item>--verifier-secrets : présence, longueur de la clé, base visée par la chaîne ; jamais une valeur ni le mot de passe.</item>
/// </list>
/// </summary>
public static class ConsoleSecrets
{
    public const string ArgumentMigrer = "--migrer-secrets", ArgumentDefinir = "--definir-secret", ArgumentVerifier = "--verifier-secrets", OptionCompte = "--compte-service";

    public static bool Concerne(string[] args) => args.Contains(ArgumentMigrer) || args.Contains(ArgumentDefinir) || args.Contains(ArgumentVerifier);

    public static int Executer(string[] args, SecretsServeurFichier fichier, TextReader entree, TextWriter sortie, TextWriter erreurs,
        Func<string, string?>? variableProcessus = null, Func<string, string?>? variableMachine = null)
    {
        variableProcessus ??= nom => Environment.GetEnvironmentVariable(nom);
        variableMachine ??= nom => OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable(nom, EnvironmentVariableTarget.Machine) : null;
        var compte = Option(args, OptionCompte);
        IEnumerable<string>? lecteurs = string.IsNullOrWhiteSpace(compte) ? null : [compte];
        try
        {
            if (args.Contains(ArgumentVerifier)) return Verifier(fichier, sortie, erreurs);
            if (args.Contains(ArgumentDefinir)) return Definir(args, fichier, entree, sortie, erreurs, lecteurs);
            return Migrer(fichier, sortie, erreurs, lecteurs, variableProcessus, variableMachine);
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            erreurs.WriteLine($"Refusé : {e.Message} (invite de commandes en administrateur ?)");
            return 1;
        }
    }

    private static int Migrer(SecretsServeurFichier fichier, TextWriter sortie, TextWriter erreurs, IEnumerable<string>? lecteurs,
        Func<string, string?> processus, Func<string, string?> machine)
    {
        var trouves = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (cle, nomVariable) in SecretsServeurFichier.Variables)
        {
            var valeur = processus(nomVariable);
            if (string.IsNullOrWhiteSpace(valeur)) valeur = machine(nomVariable);
            if (!string.IsNullOrWhiteSpace(valeur)) trouves[cle] = valeur;
        }
        if (trouves.Count == 0)
        {
            erreurs.WriteLine("Aucune variable Jwt__Cle, InterServeurs__Cle ni ConnectionStrings__Pharmacie sur ce PC : rien à migrer (--definir-secret pour saisir un secret).");
            return 1;
        }
        if (trouves.TryGetValue(SecretsServeurFichier.CleJwt, out var jwt) && MessageCleJwt(jwt) is { } refus)
        {
            erreurs.WriteLine($"Refusé : {refus}");
            return 1;
        }
        fichier.Enregistrer(trouves, lecteurs);
        foreach (var cle in trouves.Keys) sortie.WriteLine($"Migré dans {fichier.Emplacement} : {cle}");
        sortie.WriteLine("Les variables d'environnement ne sont pas retirées par cette commande (scripts\\mep\\migrer-secrets-serveur.ps1 les retire après contrôle).");
        return 0;
    }

    private static int Definir(string[] args, SecretsServeurFichier fichier, TextReader entree, TextWriter sortie, TextWriter erreurs, IEnumerable<string>? lecteurs)
    {
        var nom = Option(args, ArgumentDefinir);
        if (SecretsServeurFichier.Reconnaitre(nom) is not { } cle)
        {
            erreurs.WriteLine($"Secret inconnu : « {nom} ». Valeurs permises : {string.Join(", ", SecretsServeurFichier.Variables.Keys)}.");
            return 1;
        }
        var valeur = entree.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(valeur))
        {
            erreurs.WriteLine("Valeur absente : elle se lit sur l'entrée standard (une ligne), jamais en argument.");
            return 1;
        }
        if (cle == SecretsServeurFichier.CleJwt && MessageCleJwt(valeur) is { } refus)
        {
            erreurs.WriteLine($"Refusé : {refus}");
            return 1;
        }
        if (cle == SecretsServeurFichier.CleEntreServeurs && MessageCleEntreServeurs(valeur, JwtDuFichier(fichier)) is { } refusInter)
        {
            erreurs.WriteLine($"Refusé : {refusInter}");
            return 1;
        }
        if (cle == SecretsServeurFichier.ChaineConnexion && !ChaineValide(valeur, out _, out _))
        {
            erreurs.WriteLine("Refusé : chaîne de connexion illisible (Host=…;Port=…;Database=…;Username=…;Password=…).");
            return 1;
        }
        fichier.Enregistrer(new Dictionary<string, string> { [cle] = valeur }, lecteurs);
        sortie.WriteLine($"Enregistré dans {fichier.Emplacement} : {cle}");
        return 0;
    }

    private static int Verifier(SecretsServeurFichier fichier, TextWriter sortie, TextWriter erreurs)
    {
        var lus = fichier.Lire();
        var ok = true;
        if (lus.TryGetValue(SecretsServeurFichier.CleJwt, out var jwt))
        {
            if (MessageCleJwt(jwt) is { } probleme) { erreurs.WriteLine($"Jwt:Cle : {probleme}"); ok = false; }
            else sortie.WriteLine($"Jwt:Cle : présente ({jwt.Length} caractères), empreinte {CleInterServeurs.Empreinte(jwt)}");
        }
        else { erreurs.WriteLine("Jwt:Cle : absente du fichier."); ok = false; }
        // Clé entre serveurs : facultative pendant la transition (la signature reste alors dérivée de Jwt:Cle, avec un avertissement au journal)
        if (lus.TryGetValue(SecretsServeurFichier.CleEntreServeurs, out var inter))
        {
            lus.TryGetValue(SecretsServeurFichier.CleJwt, out var jwtLu);
            if (MessageCleEntreServeurs(inter, jwtLu) is { } problemeInter) { erreurs.WriteLine($"InterServeurs:Cle : {problemeInter}"); ok = false; }
            else sortie.WriteLine($"InterServeurs:Cle : présente ({inter.Length} caractères), empreinte {CleInterServeurs.Empreinte(inter)} (à comparer avec l'autre serveur)");
        }
        else sortie.WriteLine("InterServeurs:Cle : absente (transition : la signature entre serveurs reste dérivée de Jwt:Cle ; --definir-secret InterServeurs:Cle).");
        if (lus.TryGetValue(SecretsServeurFichier.ChaineConnexion, out var chaine))
        {
            if (ChaineValide(chaine, out var hote, out var base_)) sortie.WriteLine($"ConnectionStrings:Pharmacie : présente (hôte {hote}, base {base_})");
            else { erreurs.WriteLine("ConnectionStrings:Pharmacie : illisible."); ok = false; }
        }
        else { erreurs.WriteLine("ConnectionStrings:Pharmacie : absente du fichier."); ok = false; }
        return ok ? 0 : 1;
    }

    /// <summary>Raison du refus d'une clé des jetons (courte, valeur d'exemple) ; null si elle convient.</summary>
    public static string? MessageCleJwt(string cle) =>
        cle.Length < JetonService.LongueurMinCle || cle.StartsWith(JetonService.PrefixeCleExemple, StringComparison.OrdinalIgnoreCase)
            ? $"la clé des jetons doit être aléatoire, d'au moins {JetonService.LongueurMinCle} caractères."
            : null;

    /// <summary>Raison du refus de la clé entre serveurs (courte, valeur d'exemple, identique à la clé des jetons) ; null si elle convient.</summary>
    public static string? MessageCleEntreServeurs(string cle, string? jwt) =>
        cle.Length < ReglagesInterServeurs.LongueurMinCleDediee || cle.StartsWith(JetonService.PrefixeCleExemple, StringComparison.OrdinalIgnoreCase)
            ? $"la clé entre serveurs doit être aléatoire, d'au moins {ReglagesInterServeurs.LongueurMinCleDediee} caractères."
            : string.Equals(cle, jwt, StringComparison.Ordinal) ? "la clé entre serveurs doit être différente de la clé des jetons (Jwt:Cle)." : null;

    private static string? JwtDuFichier(SecretsServeurFichier fichier) => fichier.Lire().TryGetValue(SecretsServeurFichier.CleJwt, out var jwt) ? jwt : null;

    private static bool ChaineValide(string chaine, out string hote, out string base_)
    {
        hote = base_ = "";
        try
        {
            var b = new Npgsql.NpgsqlConnectionStringBuilder(chaine);
            hote = b.Host ?? "";
            base_ = b.Database ?? "";
            return hote.Length > 0 && base_.Length > 0;
        }
        catch (ArgumentException) { return false; }
    }

    private static string? Option(string[] args, string nom)
    {
        var i = Array.IndexOf(args, nom);
        return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
    }
}
