using System.Net;

namespace Pharma.Application.SecuriteBase;

/// <summary>
/// Règle d'accès de pg_hba.conf (vue pg_hba_file_rules) : type (local, host, hostssl…), adresse, masque et méthode
/// d'authentification (scram-sha-256, md5, reject…).
/// </summary>
public sealed record RegleAccesBase(string Type, string? Adresse, string? Masque, string? Methode = null);

/// <summary>
/// Ce que l'API a pu lire au démarrage : listen_addresses (null si illisible) et les règles d'accès (null si illisibles : la vue
/// pg_hba_file_rules est réservée au superutilisateur, sauf droit accordé au compte de l'API).
/// </summary>
public sealed record LectureExpositionBase(string? AdressesEcoute, IReadOnlyList<RegleAccesBase>? Regles);

/// <summary>
/// Contrôle au démarrage de l'API : la base PostgreSQL ne doit être joignable que depuis le PC serveur, et depuis le 2e serveur par
/// une règle limitée à son adresse (/32). Décision du 2026-12-15 : une base ouverte à toute adresse (0.0.0.0/0) est signalée.
/// La procédure d'installation le règle (docs/mise-en-production.md) ; ce contrôle le vérifie sans jamais bloquer le démarrage.
/// </summary>
public static class ExpositionBase
{
    private static readonly string[] EcoutesLocales = ["localhost", "127.0.0.1", "::1"];
    private static readonly string[] EcoutesToutes = ["*", "0.0.0.0", "::"];

    /// <summary>Null : rien à signaler (ou rien de lisible) ; sinon le texte de l'avertissement.</summary>
    public static string? Avertissement(LectureExpositionBase lecture)
    {
        if (lecture.AdressesEcoute is not { } ecoute) return null;
        var adresses = ecoute.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (adresses.All(a => EcoutesLocales.Contains(a, StringComparer.OrdinalIgnoreCase))) return null;

        if (lecture.Regles is { } regles)
        {
            var larges = regles.Where(EstLarge).Select(Decrire).Distinct().ToList();
            return larges.Count == 0 ? null
                : $"Base de données ouverte au réseau : PostgreSQL écoute sur « {ecoute} » et pg_hba.conf accepte "
                  + $"{string.Join(", ", larges)}. Limitez pg_hba.conf au PC serveur et au 2e serveur (/32), ou remettez "
                  + "listen_addresses = 'localhost' (docs/mise-en-production.md).";
        }

        // Règles illisibles (cas habituel : vue réservée au superutilisateur). Revue du 2026-12-16 : une adresse précise n'est pas forcément
        // limitée au 2e serveur (listen_addresses = 'localhost,192.168.1.10' avec une règle 0.0.0.0/0 ouvre la base à toute la pharmacie) :
        // signalé aussi, au plus une fois par jour, sans rien affirmer de plus que ce qui est lu.
        var toutes = adresses.Any(a => EcoutesToutes.Contains(a));
        return (toutes ? $"PostgreSQL écoute sur toutes les adresses (« {ecoute} »)" : $"PostgreSQL écoute sur le réseau (« {ecoute} »)")
            + " et les règles de pg_hba.conf ne sont pas lisibles par l'API : vérifiez pg_hba.conf et le pare-feu (le port de la base ouvert "
            + "au seul 2e serveur), ou remettez listen_addresses = 'localhost' (docs/mise-en-production.md).";
    }

    /// <summary>
    /// Règle réseau (host…) qui accepte plus d'une machine distante : all, samenet, suffixe de domaine (.pharmacie.local),
    /// ou plage d'adresses qui sort de la boucle locale. Une règle « reject » ferme l'accès : jamais large.
    /// </summary>
    public static bool EstLarge(RegleAccesBase r)
    {
        if (!r.Type.StartsWith("host", StringComparison.OrdinalIgnoreCase) || r.Adresse is not { Length: > 0 } adresse) return false;
        if (string.Equals(r.Methode, "reject", StringComparison.OrdinalIgnoreCase)) return false;
        if (adresse.Equals("all", StringComparison.OrdinalIgnoreCase) || adresse.Equals("samenet", StringComparison.OrdinalIgnoreCase)) return true;
        if (adresse.StartsWith('.')) return true;   // suffixe de domaine : toutes les machines du domaine
        if (!IPAddress.TryParse(adresse, out var ip)) return false;   // samehost, nom de machine : une seule machine
        if (r.Masque is null || !IPAddress.TryParse(r.Masque, out var masque)) return false;
        var octets = masque.GetAddressBytes();
        var prefixe = octets.Sum(o => System.Numerics.BitOperations.PopCount(o));
        if (prefixe == octets.Length * 8) return false;   // /32 ou /128 : une seule adresse
        // Boucle locale : seulement si la plage reste dans 127.0.0.0/8 (IPv4) ; ::1 n'est local qu'en /128.
        return !(IPAddress.IsLoopback(ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && prefixe >= 8);
    }

    private static string Decrire(RegleAccesBase r) =>
        r.Adresse is { } a && IPAddress.TryParse(a, out _) && r.Masque is { } m && IPAddress.TryParse(m, out var masque)
            ? $"{r.Type} {a}/{masque.GetAddressBytes().Sum(o => System.Numerics.BitOperations.PopCount((uint)o))}"
            : $"{r.Type} {r.Adresse}";
}
