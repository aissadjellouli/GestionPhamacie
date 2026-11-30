using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Pharma.Cloud.Api.Securite;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Limite globale de l'API centrale derrière un proxy (« go limite proxy », 2026-11-30) : toutes les requêtes arrivent de la MÊME adresse
/// (celle du proxy) ; chaque officine au certificat vérifié a sa propre limite ; les appelants sans certificat partagent la limite par adresse.
/// Test de comportement sur le vrai limiteur (PartitionedRateLimiter) avec la partition réelle.
/// </summary>
public class LimitesCentralesTests
{
    private static readonly IPAddress Proxy = IPAddress.Parse("10.0.0.1");

    private static X509Certificate2 Certificat(string nom)
    {
        using var cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new CertificateRequest("CN=" + nom, cle, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    private sealed record Appel(X509Certificate2? Certificat, IPAddress Adresse);

    private static PartitionedRateLimiter<Appel> Limiteur(int parAdresse, int parCertificat) =>
        PartitionedRateLimiter.Create<Appel, string>(a => LimitesCentrales.Globale(a.Certificat, a.Adresse, parAdresse, parCertificat));

    private static int Acceptes(PartitionedRateLimiter<Appel> l, Appel a, int essais) =>
        Enumerable.Range(0, essais).Count(_ => { using var b = l.AttemptAcquire(a); return b.IsAcquired; });

    [Fact]
    public void Derriere_le_proxy_chaque_officine_a_sa_propre_limite()
    {
        using var l = Limiteur(parAdresse: 3, parCertificat: 5);
        using var a = Certificat("officine A");
        using var b = Certificat("officine B");
        // Même adresse (proxy) : A et B ont chacune 5 appels ; l'adresse seule (3) ne les bloque pas
        Assert.Equal(5, Acceptes(l, new Appel(a, Proxy), 8));
        Assert.Equal(5, Acceptes(l, new Appel(b, Proxy), 8));
    }

    [Fact]
    public void Sans_certificat_la_limite_par_adresse_reste()
    {
        using var l = Limiteur(parAdresse: 3, parCertificat: 5);
        Assert.Equal(3, Acceptes(l, new Appel(null, Proxy), 8));
        Assert.Equal(3, Acceptes(l, new Appel(null, IPAddress.Parse("10.0.0.2")), 8));
        // Les officines ne sont pas touchées par l'épuisement de la limite des inconnus
        using var a = Certificat("officine A");
        Assert.Equal(5, Acceptes(l, new Appel(a, Proxy), 8));
    }

    [Fact]
    public void Valeurs_par_defaut_au_dessus_des_limites_propres_des_routes()
    {
        // 600 lots par minute pendant un chargement complet (Cloud:LotsParMinuteChargement) + 30 appels des autres routes
        Assert.True(LimitesCentrales.LimiteCertificatDefaut >= 630);
        Assert.Equal(600, LimitesCentrales.LimiteAdresseDefaut);
    }
}
