namespace Pharma.Desktop.Services;

/// <summary>
/// Revue n° 85 : recherche à la frappe. L'action n'est lancée que 250 ms après la dernière touche (charte, comme Dettes et
/// ChampSuggestions) ; une frappe plus récente annule l'action en attente. Une instance par écran.
/// </summary>
public sealed class Frappe
{
    public static readonly TimeSpan Attente = TimeSpan.FromMilliseconds(250);

    private readonly TimeSpan attente;
    private int numero;

    public Frappe() : this(Attente) { }

    public Frappe(TimeSpan attente) => this.attente = attente;

    /// <summary>Attend la fin de la frappe puis lance <paramref name="action"/>, seulement si aucune touche n'a suivi.</summary>
    public async Task Puis(Func<Task> action)
    {
        var n = Interlocked.Increment(ref numero);
        await Task.Delay(attente);
        if (n == Volatile.Read(ref numero)) await action();
    }
}
