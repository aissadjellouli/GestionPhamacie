using System.Text;
using System.Text.Json;
using Pharma.Application.Commun;

namespace Pharma.Application.Offre;

/// <summary>Protection d'un contenu (clés du serveur : Data Protection, ou DPAPI machine sous Windows) ; lève une exception si le contenu est faux ou altéré.</summary>
public interface IProtectionJetons
{
    byte[] Proteger(byte[] clair);
    byte[] Deproteger(byte[] protege);
}

/// <summary>Verdict du contrôle d'un jeton de vente ouverte.</summary>
public enum VerdictJetonVente
{
    Valable,
    /// <summary>Aucun jeton : la vente a été commencée après le passage en lecture seule (ou par un poste qui n'en garde pas).</summary>
    Absent,
    /// <summary>Jeton illisible, altéré ou signé par un autre serveur.</summary>
    Faux,
    /// <summary>Émis il y a plus de <see cref="JetonsVenteOuverte.ValiditeHeures"/> heures (ou dans le futur).</summary>
    Expire,
    /// <summary>Émis à ou après le début de la lecture seule.</summary>
    EmisApresLectureSeule,
    AutrePoste,
    AutreEmploye,
    /// <summary>Le jeton appartient à un autre panier (autre clé d'encaissement) : un jeton n'ouvre qu'une seule vente.</summary>
    AutreVente
}

/// <summary>
/// Jeton de vente ouverte (décision du titulaire du 2026-12-13, Q5 ; docs/offre-et-options.md) : en lecture seule (code d'activation obligatoire),
/// une vente déjà ouverte AVANT le passage peut être terminée, aucune nouvelle ne peut être commencée. Le serveur n'a pas de vente avant
/// l'encaissement : au premier calcul d'un panier (POST /api/caisse/calculer), il remet ce jeton signé (clés du serveur) que le poste garde avec
/// le panier et renvoie à chaque calcul et à l'encaissement. Il lie la clé d'encaissement du panier (un jeton, une seule vente : un second
/// encaissement avec la même clé rend la vente déjà enregistrée), le poste, l'employé et l'heure d'émission. En lecture seule, seuls
/// /api/caisse/calculer et /api/caisse/encaisser sont laissés passer, avec un jeton valable : émis avant le début de la lecture seule, depuis
/// moins de 4 heures, par le même poste pour le même employé. Aucun jeton n'est jamais émis en lecture seule.
/// </summary>
public sealed class JetonsVenteOuverte(IProtectionJetons protection, IHorloge horloge)
{
    /// <summary>Durée de validité (heures) depuis le dernier calcul fait avant la lecture seule [valeur proposée, à confirmer par le titulaire].</summary>
    public const int ValiditeHeures = 4;
    public static readonly TimeSpan Validite = TimeSpan.FromHours(ValiditeHeures);
    private const int Version = 1;

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    private sealed record Contenu(int V, Guid Cle, string? Poste, long Employe, long Emis);

    public string Emettre(Guid cle, string? poste, long utilisateurId) => Emettre(cle, poste, utilisateurId, horloge.MaintenantUtc);

    public string Emettre(Guid cle, string? poste, long utilisateurId, DateTime emisLeUtc)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new Contenu(Version, cle, poste, utilisateurId, new DateTimeOffset(emisLeUtc, TimeSpan.Zero).ToUnixTimeSeconds()));
        return Convert.ToBase64String(protection.Proteger(json)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    /// <param name="debutLectureSeuleUtc">Instant où le serveur a constaté la lecture seule (null : inconnu, seule la durée de 4 heures compte).</param>
    public VerdictJetonVente Verifier(string? jeton, Guid? cle, string? poste, long utilisateurId, DateTime? debutLectureSeuleUtc)
    {
        if (string.IsNullOrWhiteSpace(jeton)) return VerdictJetonVente.Absent;
        Contenu? c;
        try
        {
            var b64 = jeton.Trim().Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            c = JsonSerializer.Deserialize<Contenu>(Encoding.UTF8.GetString(protection.Deproteger(Convert.FromBase64String(b64))));
        }
        catch (Exception e) when (e is FormatException or JsonException or System.Security.Cryptography.CryptographicException or ArgumentException)
        {
            return VerdictJetonVente.Faux;
        }
        if (c is null || c.V != Version) return VerdictJetonVente.Faux;
        var emis = DateTimeOffset.FromUnixTimeSeconds(c.Emis).UtcDateTime;
        var maintenant = horloge.MaintenantUtc;
        if (emis > maintenant.AddMinutes(1) || maintenant - emis > Validite) return VerdictJetonVente.Expire;
        if (debutLectureSeuleUtc is { } debut && emis >= debut) return VerdictJetonVente.EmisApresLectureSeule;
        if (!string.Equals(c.Poste ?? "", poste ?? "", StringComparison.OrdinalIgnoreCase)) return VerdictJetonVente.AutrePoste;
        if (c.Employe != utilisateurId) return VerdictJetonVente.AutreEmploye;
        if (cle is null || cle.Value != c.Cle) return VerdictJetonVente.AutreVente;
        return VerdictJetonVente.Valable;
    }

    /// <summary>Message clair au poste pour un jeton refusé.</summary>
    public static string Message(VerdictJetonVente v) => v switch
    {
        VerdictJetonVente.Expire =>
            $"Logiciel en lecture seule : cette vente a été ouverte il y a plus de {ValiditeHeures} heures, elle n’est plus acceptée. "
            + "Le titulaire saisit le code fourni par l’éditeur dans Administration › Mon offre.",
        VerdictJetonVente.Absent or VerdictJetonVente.EmisApresLectureSeule =>
            "Logiciel en lecture seule : aucune nouvelle vente n’est possible (seule une vente ouverte avant le passage en lecture seule peut être terminée). "
            + "Le titulaire saisit le code fourni par l’éditeur dans Administration › Mon offre.",
        _ => LectureSeuleMessage
    };

    /// <summary>Message général de la lecture seule (même texte que le filtre de l'API).</summary>
    public const string LectureSeuleMessage =
        "Logiciel en lecture seule : la période d’essai est terminée et aucun code d’activation lié à ce serveur n’est saisi. Consultation et "
        + "export seulement. Le titulaire saisit le code fourni par l’éditeur dans Administration › Mon offre.";
}

/// <summary>
/// Instant où ce serveur a constaté la lecture seule (premier constat de la vie du processus, effacé dès que l'offre n'est plus en lecture seule).
/// Un jeton émis à cet instant ou après est refusé ; aucun jeton n'est émis en lecture seule : ce contrôle est une garde de plus.
/// </summary>
public sealed class SuiviLectureSeule
{
    private readonly object verrou = new();
    private DateTime? debut;

    public DateTime? DebutUtc { get { lock (verrou) return debut; } }

    public void Noter(bool lectureSeule, DateTime maintenantUtc)
    {
        lock (verrou) debut = lectureSeule ? debut ?? maintenantUtc : null;
    }
}
