using System.Text;

namespace Pharma.Outils;

/// <summary>Couleurs de la sortie, celles que les scripts d'origine donnaient à Write-Host.</summary>
public enum CouleurSortie { Aucune, Cyan, Vert, Jaune, Rouge }

public interface ISortieOutil
{
    void EcrireLigne(string texte = "", CouleurSortie couleur = CouleurSortie.Aucune);
    void EcrireErreur(string texte);
}

/// <summary>Refus ou échec expliqué à l'utilisateur : message sur la sortie d'erreur, code de retour (1 par défaut), jamais de trace d'appels.</summary>
public sealed class ExceptionOutil(string message, int code = 1) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>Saisie au clavier d'un secret (mot de passe) : jamais affichée, jamais conservée sur disque.</summary>
public interface ISaisieOutil
{
    string DemanderSecret(string invite);
    /// <summary>Saisie visible d'un texte non secret (mot de confirmation « OUI », « BASCULER »).</summary>
    string DemanderTexte(string invite);
    /// <summary>Question à réponse Oui / Non (opération à fort impact, comme la confirmation de PowerShell).</summary>
    bool Confirmer(string question);
}

/// <summary>Trace des passages dans C:\Logs\Tracodex\Scripts : nom de la commande, début, fin, code. Jamais un paramètre ni un secret.</summary>
public interface IJournalOutil
{
    void Ecrire(string commande, string niveau, string message);
    /// <summary>Refus d'une livraison modifiée : même fichier (controle-livraison.log) et même forme que le contrôle des scripts.</summary>
    void EcrireControle(string message);
}

/// <summary>Tout ce que les commandes demandent à Windows : isolé pour pouvoir être simulé par les tests.</summary>
public interface ISysteme
{
    DateTime Maintenant();
    bool EstAdministrateur();
    string? Variable(string nom);
    string? VariableMachine(string nom);
    void PoserVariableMachine(string nom, string? valeur);
    /// <summary>Dossier système (C:\Windows\System32) : sa racine donne le lecteur du système.</summary>
    string DossierSysteme { get; }
    /// <summary>Dossier « Logs » du lecteur du système (C:\Logs) : celui des journaux du logiciel.</summary>
    string DossierLogs { get; }
    /// <summary>C:\ProgramData.</summary>
    string DossierProgramData { get; }
    string DossierAppData { get; }
    string DossierProgramFiles { get; }
    Task AttendreAsync(TimeSpan duree, CancellationToken ct);
    /// <summary>Code HTTP de la réponse, null si le service ne répond pas dans le délai.</summary>
    Task<int?> CodeHttpAsync(string url, TimeSpan delai, CancellationToken ct);
    IReadOnlyList<string> AdressesIPv4();
}

/// <summary>Entrées, sorties et services communs à toutes les commandes.</summary>
public sealed record ContexteOutil(ISortieOutil Sortie, ILanceurProcessus Lanceur, ISysteme Systeme, ISaisieOutil Saisie, IJournalOutil Journal)
{
    public IPoseDroits Droits { get; init; } = new PoseDroitsWindows();
    /// <summary>Réseau, imprimantes (sondes du poste) : simulable par les tests.</summary>
    public IPlateforme Plateforme { get; init; } = new PlateformeWindows();
    public IPareFeu PareFeu { get; init; } = new PareFeuWindows();
    public IPlanificateur Planificateur { get; init; } = new PlanificateurWindows();
    public IComptesLocaux Comptes { get; init; } = new ComptesLocauxWindows();
    /// <summary>Compte d'intervention temporaire et groupe Administrateurs (commandes d'intervention) : simulable par les tests.</summary>
    public IComptesTemporaires ComptesTemporaires { get; init; } = OperatingSystem.IsWindows() ? new ComptesTemporairesWindows() : new ComptesTemporairesAbsents();
    /// <summary>Audit des accès à un dossier (SACL) : simulable par les tests.</summary>
    public IAuditFichiers AuditFichiers { get; init; } = OperatingSystem.IsWindows() ? new AuditFichiersWindows() : new AuditFichiersAbsents();
    public IPartagesSmb Partages { get; init; } = new PartagesSmbWindows();
    public IMagasinCertificats Certificats { get; init; } = new MagasinCertificatsWindows();
    /// <summary>Chemin de Tracodex.Api.exe en cours d'exécution : la tâche planifiée de la copie de la GED le relance (il est lisible par tous, le dossier scripts ne l'est pas).</summary>
    public string ExecutableOutil { get; init; } = Environment.ProcessPath ?? "";

    public void Etape(string texte) { Sortie.EcrireLigne(); Sortie.EcrireLigne("== " + texte, CouleurSortie.Cyan); }
    public void Ok(string texte) => Sortie.EcrireLigne("   [OK] " + texte, CouleurSortie.Vert);
    public void Info(string texte) => Sortie.EcrireLigne("   " + texte);
    public void Simul(string texte) => Sortie.EcrireLigne("   [simulation] " + texte, CouleurSortie.Jaune);
    public void Attention(string texte) => Sortie.EcrireLigne("   [ATTENTION] " + texte, CouleurSortie.Jaune);
    /// <summary>Équivalent de Write-Warning.</summary>
    public void Avertissement(string texte) => Sortie.EcrireLigne("AVERTISSEMENT : " + texte, CouleurSortie.Jaune);

    public void ExigerAdministrateur(bool simulation, string message)
    {
        if (!Systeme.EstAdministrateur() && !simulation) throw new ExceptionOutil(message);
    }
}

/// <summary>
/// Une commande de l'outil. Son nom est celui du script livré qui l'appelle (sans « .ps1 ») : un script, une commande, contrôlé par un test.
/// </summary>
public abstract class CommandeOutil
{
    public abstract string Nom { get; }
    /// <summary>Script livré qui appelle la commande (par défaut « &lt;Nom&gt;.ps1 »).</summary>
    public virtual string ScriptLivre => Nom + ".ps1";
    /// <summary>Noms des paramètres acceptés (les mêmes que ceux du script livré, plus -WhatIf si le script le gère).</summary>
    public abstract IReadOnlyList<string> Parametres { get; }
    public abstract Task<int> ExecuterAsync(ArgumentsOutil arguments, ContexteOutil contexte, CancellationToken ct);
}

/// <summary>
/// Analyse des paramètres transmis par le script livré : « --Nom valeur [valeur…] » ou « --Nom » seul (interrupteur). Les noms sont ceux des
/// paramètres PowerShell d'origine, sans tenir compte de la casse. Un paramètre inconnu ou une valeur orpheline est refusé.
/// </summary>
public sealed class ArgumentsOutil
{
    private readonly Dictionary<string, List<string>> _valeurs = new(StringComparer.OrdinalIgnoreCase);

    public static ArgumentsOutil Analyser(IEnumerable<string> arguments, IEnumerable<string> connus)
    {
        var permis = new HashSet<string>(connus, StringComparer.OrdinalIgnoreCase);
        var resultat = new ArgumentsOutil();
        List<string>? courant = null;
        foreach (var a in arguments)
        {
            if (a.StartsWith("--", StringComparison.Ordinal) && a.Length > 2)
            {
                var nom = a[2..];
                if (!permis.Contains(nom)) throw new ExceptionOutil($"Paramètre inconnu : -{nom}.");
                if (resultat._valeurs.ContainsKey(nom)) throw new ExceptionOutil($"Paramètre donné deux fois : -{nom}.");
                courant = [];
                resultat._valeurs[nom] = courant;
            }
            else
            {
                if (courant is null) throw new ExceptionOutil($"Valeur sans paramètre : « {a} ».");
                courant.Add(a);
            }
        }
        return resultat;
    }

    public bool Present(string nom) => _valeurs.ContainsKey(nom);

    /// <summary>Interrupteur : présent, sauf s'il porte explicitement la valeur « false ».</summary>
    public bool Drapeau(string nom) => _valeurs.TryGetValue(nom, out var v) && !(v.Count == 1 && v[0].Equals("false", StringComparison.OrdinalIgnoreCase));

    public string Texte(string nom, string defaut = "") =>
        _valeurs.TryGetValue(nom, out var v) ? (v.Count == 0 ? "" : string.Join(' ', v)) : defaut;

    public string Obligatoire(string nom)
    {
        var t = Texte(nom);
        if (!Present(nom) || t.Length == 0) throw new ExceptionOutil($"Paramètre obligatoire manquant : -{nom}.");
        return t;
    }

    public int Entier(string nom, int defaut)
    {
        if (!_valeurs.TryGetValue(nom, out var v) || v.Count == 0) return defaut;
        return int.TryParse(v[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? n : throw new ExceptionOutil($"Paramètre -{nom} : « {v[0]} » n'est pas un nombre entier.");
    }

    public IReadOnlyList<string> Liste(string nom, params string[] defaut)
    {
        if (!_valeurs.TryGetValue(nom, out var v)) return defaut;
        return v.SelectMany(s => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
    }
}

/// <summary>Registre des commandes et point d'entrée « Tracodex.Api.exe outil &lt;commande&gt; [paramètres] ».</summary>
public static class ProgrammeOutil
{
    public const string MotCle = "outil";

    public static bool Concerne(string[] args) => args.Length > 0 && args[0].Equals(MotCle, StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<CommandeOutil> Commandes { get; } = Registre.Toutes();

    public static async Task<int> ExecuterAsync(string[] args, ContexteOutil contexte, CancellationToken ct)
    {
        var commandeNom = args.Length > 1 ? args[1] : "";
        var commande = Commandes.FirstOrDefault(c => c.Nom.Equals(commandeNom, StringComparison.OrdinalIgnoreCase));
        if (commande is null)
        {
            contexte.Sortie.EcrireErreur($"Commande inconnue « {commandeNom} ». Commandes : {string.Join(", ", Commandes.Select(c => c.Nom))}.");
            return 1;
        }
        contexte.Journal.Ecrire(commande.Nom, "INFO", "début");
        // Toute connexion à PostgreSQL de l'outil (psql, pg_dump, pg_restore) porte un nom d'application « Tracodex.Outil.<commande> » : l'API ne lève
        // pas d'alerte urgente pour ces sessions (elle les journalise quand même)
        contexte = contexte with { Lanceur = new LanceurNommeApplication(contexte.Lanceur, commande.Nom) };
        try
        {
            var arguments = ArgumentsOutil.Analyser(args.Skip(2), [.. commande.Parametres, DossiersScripts.Parametre]);
            var code = await commande.ExecuterAsync(arguments, contexte, ct);
            contexte.Journal.Ecrire(commande.Nom, code == 0 ? "INFO" : "ERREUR", $"fin, code {code}");
            return code;
        }
        catch (ExceptionOutil e)
        {
            contexte.Sortie.EcrireErreur(e.Message);
            contexte.Journal.Ecrire(commande.Nom, "ERREUR", $"refus ou échec, code {e.Code}");
            return e.Code;
        }
        catch (OperationCanceledException)
        {
            contexte.Sortie.EcrireErreur("Opération interrompue.");
            contexte.Journal.Ecrire(commande.Nom, "ERREUR", "interrompue");
            return 1;
        }
    }
}

internal static class Texte
{
    /// <summary>Premier lecteur du chemin (« E: ») ou chaîne vide.</summary>
    public static string Qualificatif(string chemin) => chemin.Length >= 2 && chemin[1] == ':' ? chemin[..2] : "";

    public static string Utf8SansSignature(byte[] octets) => new UTF8Encoding(false).GetString(octets);
}
