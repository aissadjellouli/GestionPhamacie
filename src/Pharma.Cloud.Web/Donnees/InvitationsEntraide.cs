using System.Security.Cryptography;
using System.Text;

namespace Pharma.Cloud.Web.Donnees;

/// <summary>
/// Script central 049 (réseau RS3b) : code d'invitation d'un réseau d'entraide. Tiré ici (12 caractères sans caractère ambigu, affiché
/// en trois groupes), montré une seule fois ; la base n'en garde que l'empreinte (SHA-256 de la forme normalisée : majuscules, lettres et
/// chiffres seulement), comme pour la saisie d'un code reçu.
/// </summary>
public static class InvitationsEntraide
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int Longueur = 12;

    public static string Generer()
    {
        var c = new char[Longueur];
        for (var i = 0; i < Longueur; i++) c[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        var s = new string(c);
        return $"{s[..4]}-{s[4..8]}-{s[8..]}";
    }

    /// <summary>Empreinte du code saisi, ou null si la saisie n'a pas la forme d'un code (refus compté par la base comme « invitation »).</summary>
    public static string? Empreinte(string? saisie)
    {
        var propre = new string((saisie ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        if (propre.Length != Longueur || propre.Any(ch => !Alphabet.Contains(ch))) return null;
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(propre)));
    }
}
