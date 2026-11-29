using Pharma.Application.SecondServeur;

namespace Pharma.Api.Securite;

/// <summary>
/// Tracodex.Api.exe --empreinte-jeton : affiche l'empreinte (16 caractères) de la clé des jetons (Jwt__Cle) de CE PC, puis, sur une seconde ligne,
/// celle de la clé de signature entre serveurs (InterServeurs__Cle, décision du 2026-11-29) si elle est posée ; à comparer à celles de l'autre
/// serveur (installation du 2e serveur, docs/second-serveur-local.md). Jamais une clé ni sa dérivée ; le serveur ne démarre pas.
/// </summary>
public static class ConsoleEmpreinteJeton
{
    public const string Argument = "--empreinte-jeton";

    public static bool Concerne(string[] args) => args.Contains(Argument);

    public static int Executer(IConfiguration config)
    {
        var cle = config["Jwt:Cle"];
        if (string.IsNullOrWhiteSpace(cle))
        {
            Console.Error.WriteLine("Clé des jetons (Jwt:Cle) absente sur ce PC : aucune empreinte à afficher (Tracodex.Api.exe --verifier-secrets).");
            return 1;
        }
        Console.WriteLine($"Empreinte de la clé des jetons : {CleInterServeurs.Empreinte(cle)}");
        // Seconde ligne : clé entre serveurs (jamais une valeur). Absente : transition, la signature reste dérivée de Jwt:Cle.
        if (ReglagesInterServeurs.CleDediee(config) is { } inter) Console.WriteLine($"Empreinte de la clé entre serveurs : {CleInterServeurs.Empreinte(inter)}");
        else if (ReglagesInterServeurs.MessageCleDediee(config) is { } refus) Console.WriteLine($"Clé entre serveurs (InterServeurs:Cle) refusée : {refus}");
        else Console.WriteLine("Clé entre serveurs (InterServeurs:Cle) absente : la signature entre serveurs reste dérivée de Jwt:Cle (transition).");
        return 0;
    }
}
