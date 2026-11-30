using System.Security.Principal;
using System.Text;
using Pharma.Application.SuperAdmin;

namespace Pharma.Api.Securite;

/// <summary>
/// Revue n° 51 (validé par le titulaire le 2026-11-30) : déblocage de la connexion du super admin, sur le PC serveur seulement et en
/// administrateur : « Tracodex.Api.exe --debloquer-super-admin » (le serveur ne démarre pas). La demande est écrite à côté du compte super
/// admin (chiffrée et restreinte comme lui) ; l'API en marche l'applique à la tentative de connexion suivante (compteurs et blocages oubliés).
/// </summary>
public static class ConsoleDebloquerSuperAdmin
{
    public const string Argument = "--debloquer-super-admin";

    public static bool Concerne(string[] args) => args.Contains(Argument);

    public static int Executer(IServiceProvider services)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (OperatingSystem.IsWindows())
        {
            using var id = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator))
            {
                Console.Error.WriteLine("Droits d’administrateur nécessaires : ouvrez l’invite de commandes « en tant qu’administrateur » et relancez la commande.");
                return 1;
            }
        }
        using var portee = services.CreateScope();
        var comptes = portee.ServiceProvider.GetRequiredService<ICompteSuperAdmin>();
        try
        {
            comptes.DemanderDeblocage(DateTime.UtcNow);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException
                                      or System.Security.Cryptography.CryptographicException)
        {
            Console.Error.WriteLine($"Déblocage non enregistré : {e.Message}");
            return 1;
        }
        Console.WriteLine("Déblocage du super admin demandé : il s’applique à la prochaine tentative de connexion (aucun redémarrage de l’API).");
        return 0;
    }
}
