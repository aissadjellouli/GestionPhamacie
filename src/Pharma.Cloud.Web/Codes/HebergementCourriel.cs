namespace Pharma.Cloud.Web.Codes;

/// <summary>
/// Lot « loi 25-11 », point C5 (décision du titulaire du 2026-12-13) : avertissement, SANS BLOQUER l'enregistrement, quand le serveur
/// d'e-mail du central n'est pas connu pour être hébergé en Algérie. Les codes de second facteur et les mots de passe d'archive de départ
/// partent par ce serveur : hébergé hors d'Algérie, c'est un transfert de données personnelles à l'étranger (loi 18-07 modifiée par la
/// loi 25-11), à inscrire au registre des activités de traitement de l'éditeur.
/// Le logiciel ne peut pas savoir où un serveur est hébergé : il ne reconnaît que les grands fournisseurs étrangers (liste fermée) et le
/// domaine algérien « .dz » (qui ne garantit pas l'hébergement en Algérie : à vérifier). Tout le reste est « non connu ».
/// </summary>
public static class HebergementCourriel
{
    public enum Etat { NonRenseigne, HorsAlgerieConnu, DomaineAlgerien, NonConnu }

    /// <summary>Domaines de fournisseurs d'e-mail hébergés hors d'Algérie (liste fermée, revue à la main).</summary>
    public static readonly IReadOnlyList<string> FournisseursEtrangers =
    [
        "gmail.com", "googlemail.com", "google.com", "outlook.com", "office365.com", "hotmail.com", "live.com", "yahoo.com", "zoho.com",
        "zoho.eu", "icloud.com", "me.com", "gmx.com", "gmx.net", "mail.ru", "yandex.ru", "yandex.com", "ovh.net", "ovh.com", "ionos.com",
        "ionos.fr", "1and1.com", "sendgrid.net", "mailgun.org", "amazonaws.com", "brevo.com", "sendinblue.com", "mailjet.com",
        "protonmail.ch", "proton.me",
    ];

    public static Etat Evaluer(string? serveur)
    {
        var hote = (serveur ?? "").Trim().TrimEnd('.').ToLowerInvariant();
        if (hote.Length == 0) return Etat.NonRenseigne;
        if (FournisseursEtrangers.Any(d => hote == d || hote.EndsWith("." + d, StringComparison.Ordinal))) return Etat.HorsAlgerieConnu;
        if (hote.EndsWith(".dz", StringComparison.Ordinal)) return Etat.DomaineAlgerien;
        return Etat.NonConnu;
    }

    /// <summary>Texte affiché sous le réglage en service ; null quand aucun serveur n'est renseigné.</summary>
    public static string? Avertissement(string? serveur) => Evaluer(serveur) switch
    {
        Etat.HorsAlgerieConnu => "Serveur hébergé hors d'Algérie : les codes et les mots de passe d'archive partent à l'étranger (transfert de "
                                 + "données, loi 25-11). Préférez un hébergeur en Algérie, sinon inscrivez ce transfert au registre des traitements.",
        Etat.NonConnu => "Hébergeur non connu pour être en Algérie : vérifiez-le. Hors d'Algérie, c'est un transfert de données (loi 25-11) "
                         + "à inscrire au registre des traitements.",
        Etat.DomaineAlgerien => "Domaine .dz : vérifiez que le serveur est bien hébergé en Algérie (le nom de domaine ne le garantit pas).",
        _ => null,
    };
}
