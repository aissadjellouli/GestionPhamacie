using Pharma.Outils;

namespace Pharma.Api.Securite;

/// <summary>
/// Point d'entrée « Tracodex.Api.exe outil &lt;commande&gt; » : les scripts livrés en officine ne portent plus leur logique (décision du titulaire du
/// 2026-11-29, « scripts illisibles »), ils appellent cet exécutable, compilé puis obfusqué avec l'API et couvert par le manifeste signé.
/// </summary>
public static class OutilsLivraison
{
    public static Task<int> ExecuterAsync(string[] args, CancellationToken ct = default)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        return ProgrammeOutil.ExecuterAsync(args, ContexteReel.Creer(), ct);
    }
}
