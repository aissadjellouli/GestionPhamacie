namespace Pharma.Desktop.Services;

/// <summary>
/// Attente différée qu'un nouvel appel ou la fermeture de l'écran annule (ex. : mise en avant des ordonnances Qarib 5 secondes après une
/// connexion). Un seul délai est actif : en redémarrer un autre annule le précédent, et l'appelant sait alors qu'il ne doit rien faire.
/// </summary>
public sealed class DelaiAnnulable : IDisposable
{
    private readonly object verrou = new();
    private CancellationTokenSource? courant;

    /// <summary>Attend le délai ; renvoie true s'il est écoulé, false s'il a été annulé (nouvel appel, <see cref="Annuler"/> ou <see cref="Dispose"/>).</summary>
    public async Task<bool> AttendreAsync(TimeSpan delai)
    {
        var source = new CancellationTokenSource();
        lock (verrou)
        {
            courant?.Cancel();
            courant?.Dispose();
            courant = source;
        }
        try
        {
            await Task.Delay(delai, source.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Annule l'attente en cours, s'il y en a une.</summary>
    public void Annuler()
    {
        lock (verrou)
        {
            courant?.Cancel();
            courant?.Dispose();
            courant = null;
        }
    }

    public void Dispose() => Annuler();
}
