using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pharma.Patient.Securite;

/// <summary>Contrôle et normalisation des saisies du patient (téléphone, prénom, langue).</summary>
public static partial class Saisies
{
    public static readonly string[] Langues = ["fr", "ar", "en"];

    /// <summary>
    /// Numéro mobile algérien vers la forme E.164 « +213XXXXXXXXX ». Accepte « 05 51 23 45 67 », « 0551234567 », « +213 551 23 45 67 »,
    /// « 00213551234567 » et les chiffres arabes (٠-٩). Premier chiffre national : 5, 6 ou 7 (mobiles) ; fixes et autres pays refusés.
    /// À VÉRIFIER avec le titulaire : seuls les mobiles sont acceptés, parce que le code d'activation et les messages passent par le téléphone.
    /// </summary>
    public static bool TryNormaliserTelephone(string? saisie, out string e164)
    {
        e164 = "";
        if (string.IsNullOrWhiteSpace(saisie) || saisie.Length > 40) return false;
        var chiffres = new StringBuilder(saisie.Length);
        var plus = false;
        foreach (var c in saisie.Trim())
        {
            if (c == '+' && chiffres.Length == 0 && !plus) { plus = true; continue; }
            if (c is ' ' or '-' or '.' or '(' or ')' or ' ') continue;
            var v = char.IsDigit(c) ? CharUnicodeInfo.GetDecimalDigitValue(c) : -1;
            if (v < 0) return false;
            chiffres.Append((char)('0' + v));
        }
        var s = chiffres.ToString();
        string national;
        if (plus) national = s.StartsWith("213", StringComparison.Ordinal) ? s[3..] : "";
        else if (s.StartsWith("00213", StringComparison.Ordinal)) national = s[5..];
        else if (s.StartsWith('0') && !s.StartsWith("00", StringComparison.Ordinal)) national = s[1..];
        else return false;
        if (national.Length != 9 || national[0] is not ('5' or '6' or '7')) return false;
        e164 = "+213" + national;
        return true;
    }

    /// <summary>Quatre derniers chiffres d'un numéro E.164 (affichés au comptoir pour reconnaître le patient).</summary>
    public static string QuatreDerniers(string e164) => e164[^4..];

    /// <summary>Prénom : 1 à 40 caractères, lettres (toutes écritures), espace, tiret, apostrophe, point ; jamais de chiffre ni de symbole.</summary>
    public static bool TryNormaliserPrenom(string? saisie, out string prenom)
    {
        prenom = "";
        if (saisie is null || saisie.Any(char.IsControl)) return false;
        var s = EspacesMultiples().Replace(saisie.Trim(), " ").Normalize(NormalizationForm.FormC);
        if (!PrenomValide().IsMatch(s)) return false;
        prenom = s;
        return true;
    }

    public static bool LangueConnue(string? langue) => langue is "fr" or "ar" or "en";

    [GeneratedRegex(@"\s+")]
    private static partial Regex EspacesMultiples();

    [GeneratedRegex(@"^[\p{L}\p{M}][\p{L}\p{M} '’.\-]{0,39}$")]
    private static partial Regex PrenomValide();
}
