using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace Pharma.Patient.Api;

/// <summary>
/// Limites publiques, en mémoire du service, par adresse vue (IPv6 : préfixe /64) : toutes routes 120 par minute ; créations de compte
/// 5 par heure et 20 par jour ; au total 6 000 par minute ; en plus, 3 créations par heure et par numéro (empreinte, jamais le numéro).
/// Dépassement : 429 avec Retry-After (secondes). Aucune adresse ni aucun numéro au journal.
/// </summary>
public sealed class LimitesPatient : IDisposable
{
    private readonly PartitionedRateLimiter<string> parMinute;
    private readonly PartitionedRateLimiter<string> creationsHeure;
    private readonly PartitionedRateLimiter<string> creationsJour;
    private readonly PartitionedRateLimiter<string> parNumero;
    private readonly PartitionedRateLimiter<string> morceaux;
    private readonly RateLimiter global;
    private readonly PartitionedRateLimiter<string> liensHeure;
    private readonly PartitionedRateLimiter<string> depotsHeure;
    private readonly PartitionedRateLimiter<string> depotsJour;

    public LimitesPatient(OptionsLimites o, int morceauxParMinute = 600, OptionsDemandes? demandes = null)
    {
        demandes ??= new OptionsDemandes();
        liensHeure = Fenetre(demandes.ConsultationsParHeure, TimeSpan.FromHours(1));
        depotsHeure = Fenetre(demandes.DepotsParHeure, TimeSpan.FromHours(1));
        depotsJour = Fenetre(demandes.DepotsParJour, TimeSpan.FromDays(1));
        morceaux = Fenetre(morceauxParMinute, TimeSpan.FromMinutes(1));
        parMinute = Fenetre(o.ParMinute, TimeSpan.FromMinutes(1));
        creationsHeure = Fenetre(o.CreationsParHeure, TimeSpan.FromHours(1));
        creationsJour = Fenetre(o.CreationsParJour, TimeSpan.FromDays(1));
        parNumero = Fenetre(o.CreationsParNumeroParHeure, TimeSpan.FromHours(1));
        global = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = o.GlobalParMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true,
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

    /// <summary>Acquiert les permis de la requête ; null si accordé, sinon le délai d'attente (secondes) à annoncer.</summary>
    public int? Acquerir(string methode, string chemin, IPAddress? adresse)
    {
        var cle = Cle(adresse);
        var baux = new List<RateLimitLease>(4);
        try
        {
            // L'envoi d'une photo en morceaux (POST /ordonnances/{id}/morceaux) a sa propre limite : jusqu'à ~200 morceaux pour 3 enveloppes de 4 pages
            var post = HttpMethods.IsPost(methode);
            var limiteurs = new List<PartitionedRateLimiter<string>> { post && (ApiOrdonnances.EstRouteMorceau(chemin) || ApiDemandes.EstRouteMorceau(chemin)) ? morceaux : parMinute };
            if (post && chemin.Equals("/api/patient/v1/comptes", StringComparison.OrdinalIgnoreCase)) limiteurs.AddRange([creationsHeure, creationsJour]);
            // Premières demandes (version légère, 1f) : consultations du lien et dépôts (chacun est un essai de code) bornés par adresse
            if (post && ApiDemandes.EstRouteLien(chemin)) limiteurs.Add(liensHeure);
            if (post && ApiDemandes.EstRouteDepot(chemin)) limiteurs.AddRange([depotsHeure, depotsJour]);
            var g = global.AttemptAcquire();
            baux.Add(g);
            if (!g.IsAcquired) return Attente(g);
            foreach (var l in limiteurs)
            {
                var bail = l.AttemptAcquire(cle);
                baux.Add(bail);
                if (!bail.IsAcquired) return Attente(bail);
            }
            return null;
        }
        finally
        {
            foreach (var b in baux) b.Dispose();
        }
    }

    /// <summary>Limite par numéro (empreinte hexadécimale) ; null si accordé.</summary>
    public int? AcquerirNumero(byte[] empreinte)
    {
        using var bail = parNumero.AttemptAcquire(Convert.ToHexString(empreinte));
        return bail.IsAcquired ? null : Attente(bail);
    }

    private static int Attente(RateLimitLease bail) =>
        Math.Max(1, bail.TryGetMetadata(MetadataName.RetryAfter, out var t) ? (int)Math.Ceiling(t.TotalSeconds) : 60);

    public static string EnTeteRetryAfter(int secondes) => secondes.ToString(CultureInfo.InvariantCulture);

    public void Dispose()
    {
        parMinute.Dispose();
        creationsHeure.Dispose();
        creationsJour.Dispose();
        parNumero.Dispose();
        morceaux.Dispose();
        liensHeure.Dispose();
        depotsHeure.Dispose();
        depotsJour.Dispose();
        global.Dispose();
    }
}
