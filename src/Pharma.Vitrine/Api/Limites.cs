using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace Pharma.Vitrine.Api;

/// <summary>
/// Limites publiques (plan P0 § 5.6, Q13), en mémoire du service, par adresse vue (IPv6 : préfixe /64, sinon un seul abonné change
/// d'adresse à volonté) : /officines* et /gardes : 60 par minute et 1 000 par jour ; /referentiel : 30 par heure ; /etat : 60 par minute ;
/// toutes routes /api : 3 000 par minute au total. Dépassement : 429 avec Retry-After (secondes), texte sans la valeur de la limite.
/// Aucune adresse au journal : seul le nombre de refus par minute est noté.
/// </summary>
public sealed class Limites : IDisposable
{
    private readonly PartitionedRateLimiter<string> parMinute;
    private readonly PartitionedRateLimiter<string> parJour;
    private readonly PartitionedRateLimiter<string> referentiel;
    private readonly PartitionedRateLimiter<string> etat;
    private readonly RateLimiter global;
    private readonly ILogger<Limites> journal;
    private long refus;
    private long minuteJournal;

    public Limites(OptionsLimites o, ILogger<Limites> journal)
    {
        this.journal = journal;
        parMinute = Fenetre(o.ParMinute, TimeSpan.FromMinutes(1));
        parJour = Fenetre(o.ParJour, TimeSpan.FromDays(1));
        referentiel = Fenetre(o.ReferentielParHeure, TimeSpan.FromHours(1));
        etat = Fenetre(o.EtatParMinute, TimeSpan.FromMinutes(1));
        global = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = o.GlobalParMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true,
        });
    }

    private static PartitionedRateLimiter<string> Fenetre(int permis, TimeSpan fenetre) =>
        PartitionedRateLimiter.Create<string, string>(cle => RateLimitPartition.GetFixedWindowLimiter(cle,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permis, Window = fenetre, QueueLimit = 0, AutoReplenishment = true }));

    /// <summary>Clé de limitation d'une adresse : IPv4 entière ; IPv6 réduite au préfixe /64.</summary>
    public static string Cle(IPAddress? adresse)
    {
        if (adresse is null) return "inconnue";
        if (adresse.IsIPv4MappedToIPv6) adresse = adresse.MapToIPv4();
        if (adresse.AddressFamily != AddressFamily.InterNetworkV6) return adresse.ToString();
        var octets = adresse.GetAddressBytes();
        Array.Clear(octets, 8, 8);
        return new IPAddress(octets) + "/64";
    }

    /// <summary>Acquiert les permis de la route ; null si accordé, sinon le délai d'attente (secondes) à annoncer.</summary>
    public int? Acquerir(string chemin, IPAddress? adresse)
    {
        var cle = Cle(adresse);
        var baux = new List<RateLimitLease>(3);
        try
        {
            var g = global.AttemptAcquire();
            baux.Add(g);
            if (!g.IsAcquired) return Refuser(g);
            IEnumerable<PartitionedRateLimiter<string>> limiteurs = chemin switch
            {
                _ when chemin.StartsWith("/api/v1/officines", StringComparison.OrdinalIgnoreCase)
                       || chemin.StartsWith("/api/v1/gardes", StringComparison.OrdinalIgnoreCase) => [parMinute, parJour],
                _ when chemin.StartsWith("/api/v1/referentiel", StringComparison.OrdinalIgnoreCase) => [referentiel],
                _ => [etat],
            };
            foreach (var l in limiteurs)
            {
                var bail = l.AttemptAcquire(cle);
                baux.Add(bail);
                if (!bail.IsAcquired) return Refuser(bail);
            }
            return null;
        }
        finally
        {
            foreach (var b in baux) b.Dispose();
        }
    }

    private int Refuser(RateLimitLease bail)
    {
        Interlocked.Increment(ref refus);
        var minute = Environment.TickCount64 / 60_000;
        if (Interlocked.Exchange(ref minuteJournal, minute) != minute)
            journal.LogInformation("Limites publiques atteintes : {Refus} refus depuis la dernière note", Interlocked.Exchange(ref refus, 0));
        var secondes = bail.TryGetMetadata(MetadataName.RetryAfter, out var attente) ? (int)Math.Ceiling(attente.TotalSeconds) : 60;
        return Math.Max(1, secondes);
    }

    public static string EnTeteRetryAfter(int secondes) => secondes.ToString(CultureInfo.InvariantCulture);

    public void Dispose()
    {
        parMinute.Dispose();
        parJour.Dispose();
        referentiel.Dispose();
        etat.Dispose();
        global.Dispose();
    }
}
