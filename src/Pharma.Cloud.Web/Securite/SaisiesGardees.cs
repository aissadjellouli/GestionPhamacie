using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Primitives;

namespace Pharma.Cloud.Web.Securite;

/// <summary>
/// Saisie d'un formulaire des écrans du central gardée en MÉMOIRE du serveur après un refus (« ?erreur= ») ou après « Envoyer un code »
/// (la page se recharge), pour que le texte tapé ne soit jamais perdu : référence tirée au sort dans l'adresse (« s »), jamais le texte,
/// 10 minutes, pour la seule session qui l'a saisie et pour la seule page qui la réaffiche. Jamais gardés : mots de passe, codes de
/// confirmation, codes d'invitation, ressaisies de confirmation, jeton anti-falsification ; jamais en base, dans un journal ni sur disque.
/// </summary>
public sealed class SaisiesGardees(TimeProvider horloge)
{
    public static readonly TimeSpan Duree = TimeSpan.FromMinutes(10);

    /// <summary>Champ caché qui désigne le formulaire gardé (identifiant de la liste des formulaires convertis, ex. « entraide-creer »).</summary>
    public const string ChampFormulaire = "formulaire";

    /// <summary>Paramètre de l'adresse qui porte la référence.</summary>
    public const string Parametre = "s";

    private const int MaxParSession = 8;
    private const int MaxChamps = 30;
    private const int MaxValeurs = 10;
    private const int MaxLongueur = 1100;

    /// <summary>Lot C7 : les trois textes de la charte Qarib (20 000 caractères chacun, champs « charte_… ») sont gardés en entier, sinon un refus ferait perdre la fin d'un texte long.</summary>
    private const int MaxLongueurCharte = 20_000;
    private const string PrefixeCharte = "charte_";

    /// <summary>Noms jamais gardés : secrets, codes, ressaisies, jeton et champs techniques (le nom est comparé sans casse).</summary>
    private static readonly Regex NomsExclus = new(
        @"^(code|code_.*|.*mot_de_passe.*|.*password.*|actuel|nouveau|confirmation|invitation|retour|formulaire|__.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(50));

    private static readonly Regex Identifiant = new(@"^[a-z0-9-]{1,60}$", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(50));

    private sealed record Entree(long Session, string Page, string Formulaire, IReadOnlyDictionary<string, string[]> Champs, string? Indication, DateTimeOffset Expire, long Ordre);

    private readonly ConcurrentDictionary<string, Entree> entrees = new();
    private long ordre;

    /// <summary>Vrai si le champ peut être gardé (règle pure, testée).</summary>
    public static bool Gardable(string nom) => nom.Length is > 0 and <= 60 && !NomsExclus.IsMatch(nom);

    /// <summary>Vrai si l'identifiant de formulaire est valide (minuscules, chiffres, tirets, 60 caractères au plus).</summary>
    public static bool FormulaireValide(string? formulaire) => formulaire is not null && Identifiant.IsMatch(formulaire);

    /// <summary>Chemin seul d'une adresse locale (sans requête ni ancre), en minuscules, pour comparer l'adresse de retour et la page.</summary>
    public static string CheminDe(string adresse) => adresse.Split('?', '#')[0].ToLowerInvariant();

    /// <summary>
    /// Garde la saisie d'un formulaire et rend sa référence ; null si le formulaire n'est pas désigné (hors liste) ou si rien n'est à garder.
    /// Un seul exemplaire par session et par formulaire (le dernier) ; 8 au plus par session.
    /// </summary>
    public string? Garder(long session, string page, string? formulaire, IEnumerable<KeyValuePair<string, StringValues>> champs, string? indication = null)
    {
        if (!FormulaireValide(formulaire)) return null;
        var gardes = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (nom, valeurs) in champs)
        {
            if (gardes.Count >= MaxChamps) break;
            if (!Gardable(nom)) continue;
            var texte = valeurs.Take(MaxValeurs).Select(v => Borner(nom, v ?? "")).ToArray();
            if (texte.Any(t => t.Length > 0)) gardes[nom] = texte;
        }
        if (gardes.Count == 0 && indication is null) return null;

        var maintenant = horloge.GetUtcNow();
        foreach (var (cle, e) in entrees)
            if (e.Expire < maintenant || (e.Session == session && e.Formulaire == formulaire)) entrees.TryRemove(cle, out _);
        var anciennes = entrees.Where(p => p.Value.Session == session).OrderBy(p => p.Value.Ordre).ToList();
        foreach (var (cle, _) in anciennes.Take(Math.Max(0, anciennes.Count - MaxParSession + 1))) entrees.TryRemove(cle, out _);

        var reference = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        entrees[reference] = new Entree(session, CheminDe(page), formulaire!, gardes, indication, maintenant.Add(Duree), Interlocked.Increment(ref ordre));
        return reference;
    }

    /// <summary>Saisie gardée pour cette session et cette page ; <see cref="SaisieLue.Aucune"/> sinon (référence inconnue, expirée, d'une autre session ou d'une autre page).</summary>
    public SaisieLue Lire(string? reference, long session, string page)
    {
        if (reference is not { Length: 32 } || !entrees.TryGetValue(reference, out var e)) return SaisieLue.Aucune;
        if (e.Session != session || e.Expire < horloge.GetUtcNow() || e.Page != CheminDe(page)) return SaisieLue.Aucune;
        return new SaisieLue(e.Formulaire, e.Champs, e.Indication);
    }

    /// <summary>Saisie de la requête en cours (page et session lues dans le contexte) ; <see cref="SaisieLue.Aucune"/> sans session.</summary>
    public SaisieLue Lire(string? reference, HttpContext? contexte) =>
        contexte?.Session() is { } s ? Lire(reference, s.Id, contexte.Request.Path.Value ?? "/") : SaisieLue.Aucune;

    /// <summary>Formulaire réussi : sa saisie gardée n'a plus lieu d'être.</summary>
    public void Oublier(long session, string? formulaire)
    {
        foreach (var (cle, e) in entrees)
            if (e.Session == session && e.Formulaire == formulaire) entrees.TryRemove(cle, out _);
    }

    private static string Borner(string nom, string valeur)
    {
        var max = nom.StartsWith(PrefixeCharte, StringComparison.Ordinal) ? MaxLongueurCharte : MaxLongueur;
        return valeur.Length > max ? valeur[..max] : valeur;
    }
}

/// <summary>Saisie gardée relue pour afficher une page : valeurs du seul formulaire qui l'a envoyée (jamais celles d'un autre formulaire de la page).</summary>
public sealed class SaisieLue
{
    public static readonly SaisieLue Aucune = new("", new Dictionary<string, string[]>(), null);

    private readonly IReadOnlyDictionary<string, string[]> champs;

    public SaisieLue(string formulaire, IReadOnlyDictionary<string, string[]> champs, string? indication)
    {
        Formulaire = formulaire;
        this.champs = champs;
        Indication = indication;
    }

    /// <summary>Formulaire qui a envoyé la saisie (vide : aucune).</summary>
    public string Formulaire { get; }

    /// <summary>Indication masquée du canal du dernier code envoyé (« Code envoyé par e-mail à a•••@•••.dz… »), sans adresse complète.</summary>
    public string? Indication { get; }

    /// <summary>Texte tapé dans le champ de ce formulaire ; null (attribut absent) si rien n'est gardé.</summary>
    public string? Texte(string formulaire, string nom) =>
        Formulaire == formulaire && champs.TryGetValue(nom, out var v) && v.Length > 0 && v[0].Length > 0 ? v[0] : null;

    /// <summary>Choix gardé : valeur d'une liste, case ou bouton radio de ce formulaire ; vrai quand la valeur est celle qui avait été envoyée.</summary>
    public bool Choisi(string formulaire, string nom, string valeur) =>
        Formulaire == formulaire && champs.TryGetValue(nom, out var v) && v.Contains(valeur, StringComparer.Ordinal);

    /// <summary>Indication du code envoyé pour ce formulaire (null si le code n'a pas été demandé par lui).</summary>
    public string? IndicationDe(string formulaire) => Formulaire == formulaire ? Indication : null;

    /// <summary>
    /// Message de réussite à afficher en haut de page : « code envoyé » est remplacé par l'indication sous le champ du code (même
    /// information, sans ligne de plus au-dessus du formulaire) quand elle existe.
    /// </summary>
    public string? OkAffiche(string? ok) => ok == "code_envoye" && Indication is not null ? null : ok;
}

/// <summary>Masque d'une adresse ou d'un numéro pour l'indication du canal (jamais l'adresse complète).</summary>
public static class MasqueContact
{
    private const string Points = "•••";

    /// <summary>« amine.b@pharmacie.dz » → « a•••@•••.dz » ; sans arobase : « •••@••• ».</summary>
    public static string Email(string? adresse)
    {
        var arobase = adresse?.IndexOf('@') ?? -1;
        if (adresse is null || arobase < 1) return $"{Points}@{Points}";
        var domaine = adresse[(arobase + 1)..];
        var point = domaine.LastIndexOf('.');
        var suffixe = point >= 0 && point < domaine.Length - 1 ? domaine[point..] : "";
        return $"{char.ToLowerInvariant(adresse[0])}{Points}@{Points}{suffixe}";
    }

    /// <summary>« 0555 12 34 56 » → « •••56 » : les deux derniers chiffres seulement.</summary>
    public static string Telephone(string? numero)
    {
        var chiffres = new string((numero ?? "").Where(char.IsDigit).ToArray());
        return chiffres.Length >= 2 ? Points + chiffres[^2..] : Points;
    }

    /// <summary>Indication du code envoyé, d'après les canaux réellement partis ; null si aucun.</summary>
    public static string? Indication(bool email, string? adresse, bool sms, string? numero)
    {
        var morceaux = new List<string>();
        if (email) morceaux.Add($"par e-mail à {Email(adresse)}");
        if (sms) morceaux.Add($"par SMS au {Telephone(numero)}");
        return morceaux.Count == 0 ? null : $"Code envoyé {string.Join(" et ", morceaux)}, valable 5 minutes, usage unique.";
    }
}
