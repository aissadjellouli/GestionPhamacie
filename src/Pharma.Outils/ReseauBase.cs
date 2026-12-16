using System.Globalization;
using System.Net;

namespace Pharma.Outils;

/// <summary>
/// Ouverture réseau de la base (2026-12-16) : la base n'est joignable que depuis ce PC et, avec un 2e serveur, depuis l'autre serveur
/// (adresse seule, /32). Même règle que le contrôle de l'API au démarrage (Pharma.Application.SecuriteBase.ExpositionBase.EstLarge) :
/// les deux doivent rester d'accord.
/// </summary>
public static class ReseauBase
{
    private static readonly string[] Locales = ["localhost", "127.0.0.1", "::1"];

    /// <summary>
    /// Règle de pg_hba.conf lue dans pg_hba_file_rules : n° de ligne, type, adresse, masque, méthode, et fichier qui la contient
    /// (file_name : le fichier principal ou un fichier inclus par include / include_dir ; null si non lu).
    /// </summary>
    public sealed record RegleHba(int Ligne, string Type, string? Adresse, string? Masque, string? Methode, string? Fichier = null);

    /// <summary>listen_addresses voulu sur un serveur : ce PC et son adresse (le 2e serveur s'y connecte).</summary>
    public static string EcouteVoulue(string adresseServeur) => $"localhost,{adresseServeur}";

    /// <summary>Vrai si PostgreSQL n'écoute que sur ce PC, et au plus sur l'adresse de ce serveur.</summary>
    public static bool EcouteLimitee(string ecoute, string adresseServeur)
    {
        var adresses = ecoute.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return adresses.Length > 0 && adresses.All(a => Locales.Contains(a, StringComparer.OrdinalIgnoreCase) || a == adresseServeur);
    }

    /// <summary>
    /// Ligne « n°|type|adresse|masque|méthode[|fichier] » de la requête de PreparerPrincipal ; null si illisible. Le fichier vient en
    /// dernier : tout ce qui suit le 5e séparateur lui appartient.
    /// </summary>
    public static RegleHba? LireRegle(string ligne)
    {
        var m = ligne.Split('|', 6);
        if (m.Length < 5 || !int.TryParse(m[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return null;
        static string? Vide(string s) => s.Trim() is { Length: > 0 } v ? v : null;
        return new RegleHba(n, m[1].Trim(), Vide(m[2]), Vide(m[3]), Vide(m[4]), m.Length > 5 ? Vide(m[5]) : null);
    }

    /// <summary>
    /// Vrai si la règle vient du fichier principal (chemin comparé sans casse ni sens des barres, Windows). Une règle d'un fichier inclus
    /// a son n° de ligne dans ce fichier-là : jamais modifiée dans le fichier principal (revue du 2026-12-16).
    /// </summary>
    public static bool DansFichier(RegleHba r, string fichierPrincipal)
    {
        static string Normal(string chemin) => chemin.Trim().Replace('\\', '/').TrimEnd('/');
        return r.Fichier is { Length: > 0 } f && string.Equals(Normal(f), Normal(fichierPrincipal), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Règle réseau (host…) qui accepte plus d'une machine distante : all, samenet, suffixe de domaine, ou plage d'adresses qui sort de
    /// la boucle locale. Une règle « reject » ferme l'accès : jamais large.
    /// </summary>
    public static bool EstLarge(RegleHba r)
    {
        if (!r.Type.StartsWith("host", StringComparison.OrdinalIgnoreCase) || r.Adresse is not { Length: > 0 } adresse) return false;
        if (string.Equals(r.Methode, "reject", StringComparison.OrdinalIgnoreCase)) return false;
        if (adresse.Equals("all", StringComparison.OrdinalIgnoreCase) || adresse.Equals("samenet", StringComparison.OrdinalIgnoreCase)) return true;
        if (adresse.StartsWith('.')) return true;
        if (!IPAddress.TryParse(adresse, out var ip)) return false;
        if (r.Masque is null || !IPAddress.TryParse(r.Masque, out var masque)) return false;
        var octets = masque.GetAddressBytes();
        var prefixe = octets.Sum(o => System.Numerics.BitOperations.PopCount(o));
        if (prefixe == octets.Length * 8) return false;
        return !(IPAddress.IsLoopback(ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && prefixe >= 8);
    }
}
