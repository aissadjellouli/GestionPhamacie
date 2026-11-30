using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;

namespace Pharma.Cloud.Api.Securite;

/// <summary>
/// Limite globale de débit de l'API centrale (« go limite proxy », 2026-11-30). Avant : 600 requêtes par minute PAR ADRESSE pour tous ;
/// derrière le proxy de l'hébergeur, toutes les officines arrivent avec l'adresse du proxy : 13 000 officines qui synchronisent chaque
/// minute auraient été refusées (429). Le certificat client (mTLS) impose un proxy qui transmet le flux chiffré sans le déchiffrer
/// (niveau TCP) : l'adresse réelle n'est alors lisible dans aucun en-tête.
/// Désormais : un appelant au certificat d'officine VÉRIFIÉ contre l'autorité (avant la limite, voir Program) a sa propre limite, par
/// certificat (Cloud:LimiteParCertificatMinute, 1 000 par défaut : au-dessus des 600 lots par minute d'un chargement complet et des
/// 30 appels par minute des autres routes, qui gardent leurs limites propres) ; seul un appelant SANS certificat vérifié (activation,
/// inconnu) reste limité par adresse (Cloud:LimiteParAdresseMinute, 600). Un certificat non délivré par l'autorité ne donne rien de plus.
/// </summary>
public static class LimitesCentrales
{
    public const int LimiteCertificatDefaut = 1000, LimiteAdresseDefaut = 600;

    /// <summary>Partition de la limite globale : par certificat vérifié, sinon par adresse.</summary>
    public static RateLimitPartition<string> Globale(X509Certificate2? certificatVerifie, IPAddress? adresse, int limiteAdresse, int limiteCertificat) =>
        certificatVerifie is not null
            ? RateLimitPartition.GetFixedWindowLimiter("cert:" + AutoriteCertification.Empreinte(certificatVerifie),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = limiteCertificat, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
            : RateLimitPartition.GetFixedWindowLimiter("ip:" + adresse,
                _ => new FixedWindowRateLimiterOptions { PermitLimit = limiteAdresse, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
}
