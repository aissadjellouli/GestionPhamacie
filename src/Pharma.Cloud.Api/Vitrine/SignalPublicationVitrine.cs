namespace Pharma.Cloud.Api.Vitrine;

/// <summary>
/// Signal en mémoire entre la réception d'un lot et le service de publication (même processus : l'API centrale reçoit les lots ET publie) :
/// quand un lot reçu touche les tables de la vitrine d'une officine (accord, retrait, fiche, horaires, exceptions), le service refait l'image
/// tout de suite au lieu d'attendre son cycle de 5 minutes. Aucun état partagé avec la base : un signal perdu (redémarrage) ne coûte rien, le
/// cycle normal reprend. L'anti-rebond (au plus un calcul toutes les 20 secondes) est dans <see cref="MoteurPublicationVitrine"/>.
/// </summary>
public sealed class SignalPublicationVitrine
{
    /// <summary>Tables montantes qui changent ce que la vitrine publie pour une officine (miroirs du script 002, issus du script local 207).</summary>
    public static readonly IReadOnlySet<string> TablesVitrine = new HashSet<string>(StringComparer.Ordinal)
    {
        "vitrine_publication", "vitrine_horaire", "vitrine_exception",
    };

    private readonly SemaphoreSlim reveil = new(0, 1);
    private int demande;

    /// <summary>Vrai si une des tables est de celles que publie la vitrine.</summary>
    public static bool Concerne(IEnumerable<string> tablesDuLot) => tablesDuLot.Any(TablesVitrine.Contains);

    /// <summary>Demande un recalcul immédiat (appelé par la réception d'un lot ; jamais bloquant).</summary>
    public void Demander()
    {
        Interlocked.Exchange(ref demande, 1);
        try { reveil.Release(); }
        catch (SemaphoreFullException) { /* déjà réveillé */ }
    }

    /// <summary>Vrai (une seule fois par demande) si un recalcul a été demandé depuis la dernière lecture.</summary>
    public bool Consommer()
    {
        reveil.Wait(0);   // le jeton de réveil est consommé avec la demande : pas de réveil en trop au prochain passage
        return Interlocked.Exchange(ref demande, 0) == 1;
    }

    /// <summary>Attend au plus <paramref name="duree"/> ; rend la main plus tôt si un signal arrive.</summary>
    public async Task AttendreAsync(TimeSpan duree, TimeProvider temps, CancellationToken ct)
    {
        using var annulation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delai = Task.Delay(duree, temps, annulation.Token);
        var signal = reveil.WaitAsync(annulation.Token);
        await Task.WhenAny(delai, signal);
        await annulation.CancelAsync();
        // Les deux tâches sont terminées ou annulées : leur annulation n'est pas une erreur
        try { await Task.WhenAll(delai, signal); }
        catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
    }
}
