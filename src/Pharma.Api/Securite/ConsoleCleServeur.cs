using Pharma.Application.Offre;
using Pharma.Infrastructure.Offre;

namespace Pharma.Api.Securite;

/// <summary>
/// Clé de CE serveur pour l'offre (décision du titulaire du 2026-11-27, point 5 « matériel ») ; le serveur ne démarre pas, la base n'est pas lue
/// (fonctionne aussi sur un 2e serveur en veille ou un PC de secours) :
/// <list type="bullet">
/// <item>Tracodex.Api.exe --creer-cle-serveur : crée la clé (TPM, sinon logicielle non exportable avec un avertissement), en administrateur, à
/// l'installation de chaque serveur ; idempotente : une clé existante n'est jamais remplacée (son empreinte est affichée).</item>
/// <item>Tracodex.Api.exe --empreinte-serveur : affiche l'empreinte à transmettre à l'éditeur (elle est aussi dans Administration › Mon offre).</item>
/// <item>Tracodex.Api.exe --autoriser-cle-serveur "NT SERVICE\Tracodex API" (décision du 2026-11-29) : donne à ce compte, et à lui seul, la
/// lecture et l'usage de la clé EXISTANTE (descripteur de sécurité CNG) ; seul le compte virtuel du service de l'API en a besoin, après
/// scripts\mep\passer-api-compte-service.ps1 (qui l'appelle). Avec --creer-cle-serveur : le droit est posé dès la création. Idempotente.
/// Administrateur exigé. Jamais un groupe ni un compte large (refus).</item>
/// <item>Tracodex.Api.exe --retirer-cle-serveur "&lt;compte&gt;" : retire ces droits (retour arrière ; -Annuler du script).</item>
/// </list>
/// </summary>
public static class ConsoleCleServeur
{
    public const string ArgumentCreer = "--creer-cle-serveur", ArgumentEmpreinte = "--empreinte-serveur",
        ArgumentAutoriser = "--autoriser-cle-serveur", ArgumentRetirer = "--retirer-cle-serveur";

    public static bool Concerne(string[] args) =>
        args.Contains(ArgumentCreer) || args.Contains(ArgumentEmpreinte) || args.Contains(ArgumentAutoriser) || args.Contains(ArgumentRetirer);

    public static int Executer(string[] args, string racineDonnees) => Executer(args, CleServeurLocale.Creer(racineDonnees), Console.Out, Console.Error);

    /// <summary>Valeur qui suit l'option (jamais une autre option) ; null si l'option est absente ou sans valeur.</summary>
    private static string? Valeur(string[] args, string option)
    {
        var i = Array.IndexOf(args, option);
        return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(args[i + 1]) ? args[i + 1] : null;
    }

    public static int Executer(string[] args, ICleServeurLocale cle, TextWriter sortie, TextWriter erreurs)
    {
        try
        {
            var autoriser = Valeur(args, ArgumentAutoriser);
            var retirer = Valeur(args, ArgumentRetirer);
            if ((args.Contains(ArgumentAutoriser) && autoriser is null) || (args.Contains(ArgumentRetirer) && retirer is null) || (autoriser is not null && retirer is not null))
            {
                erreurs.WriteLine($"Usage : Pharma.Api.exe {ArgumentAutoriser} \"NT SERVICE\\PharmaOfficine API\" (ou {ArgumentRetirer} avec le même compte) ; "
                                  + $"{ArgumentAutoriser} se combine avec {ArgumentCreer}. Un seul compte à la fois.");
                return 1;
            }
            if (retirer is not null)
            {
                cle.RetirerCompte(retirer);
                sortie.WriteLine($"Droits de la clé de ce serveur retirés au compte « {retirer} » (SYSTEM et Administrateurs gardent l'accès).");
                return 0;
            }
            if (args.Contains(ArgumentCreer))
            {
                var info = cle.CreerSiAbsente(autoriser);
                sortie.WriteLine(info.Creee ? "Clé de ce serveur créée." : "La clé de ce serveur existe déjà : elle est gardée (jamais remplacée).");
                if (autoriser is not null && !info.Creee) cle.AutoriserCompte(autoriser);
                if (autoriser is not null) sortie.WriteLine($"Lecture et usage de la clé accordés au compte « {autoriser} » (et à lui seul, en plus de SYSTEM et des Administrateurs).");
                Ecrire(info, sortie);
                return 0;
            }
            if (autoriser is not null)
            {
                cle.AutoriserCompte(autoriser);
                sortie.WriteLine($"Lecture et usage de la clé de ce serveur accordés au compte « {autoriser} » (et à lui seul, en plus de SYSTEM et des Administrateurs).");
                return 0;
            }
            if (cle.Lire() is not { } lue)
            {
                if (cle.AccesRefuse())
                {
                    erreurs.WriteLine("La clé de ce serveur existe, mais ce compte n’a pas le droit de la lire : relancez la commande en administrateur. "
                                      + "Ne la recréez pas (un nouveau code d’activation serait nécessaire).");
                    return 1;
                }
                erreurs.WriteLine($"Aucune clé sur ce serveur : créez-la avec Tracodex.Api.exe {ArgumentCreer} (invite de commandes en administrateur).");
                return 1;
            }
            Ecrire(lue, sortie);
            return 0;
        }
        catch (InvalidOperationException e)
        {
            erreurs.WriteLine($"Refusé : {e.Message}");
            return 1;
        }
    }

    private static void Ecrire(InfoCleServeur info, TextWriter sortie)
    {
        sortie.WriteLine($"Fournisseur : {info.Fournisseur}");
        if (!info.Materielle)
            sortie.WriteLine("ATTENTION : clé LOGICIELLE (pas de TPM utilisable sur ce PC). Elle reste non exportable, mais elle est moins bien protégée "
                             + "qu'une clé TPM. Rien n'est bloqué. Si ce PC a un TPM désactivé (BIOS/UEFI), signalez-le : changer de clé demande "
                             + "ensuite un nouveau code de l'éditeur.");
        sortie.WriteLine($"Empreinte de ce serveur (à transmettre à l'éditeur) : {EmpreinteServeur.Afficher(info.Empreinte)}");
    }
}
