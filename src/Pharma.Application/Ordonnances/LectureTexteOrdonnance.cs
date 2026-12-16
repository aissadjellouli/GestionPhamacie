using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Ordonnances;

/// <summary>En-tête lu sur l'ordonnance : proposé au vendeur, jamais choisi ni créé à sa place. Null : non lu.</summary>
public sealed record EnteteLue(DateOnly? DatePrescription, string? Medecin, string? PatientNom, string? PatientPrenom)
{
    public static readonly EnteteLue Vide = new(null, null, null, null);
}

/// <summary>
/// Médicament lu sur une rangée : Nom (texte envoyé au catalogue, sans numéro, durée, boîtes ni posologie), durée (« QSP 3 mois » :
/// 90 jours), posologie (« 1CP 2*/J » : 1 comprimé 2 fois par jour) et nombre de boîtes écrits sur l'ordonnance ; null : non écrit.
/// </summary>
public sealed record MedicamentLu(string Nom, int? DureeJours, PosologieChifa? Posologie, int? Boites);

/// <summary>
/// Lecture du texte d'une ordonnance rendu par l'OCR du poste (2026-12-16) : rangées d'en-tête et de pied écartées, erreurs d'OCR
/// courantes corrigées (« ICP » pour 1CP, « IOOOMG » pour 1000MG, « N06 » pour N°6, « rnois » pour mois), durée, posologie et nombre de
/// boîtes lus, en-tête (date, médecin, patient) relevé. Tout est proposé au vendeur, qui valide ou corrige.
/// </summary>
public static partial class LectureTexteOrdonnance
{
    public const int BoitesMax = 20;

    /// <summary>
    /// Mots qui ne figurent pas sur une ligne de médicament : cabinet, médecin, spécialité, coordonnées, patient, tampon. Comparés au
    /// début du mot, sans accents ni majuscules (« Medec.n » et « CONSUL TATIONS » mal lus sont reconnus). Revue du 2026-12-16 : plus de
    /// début qui commence aussi un nom ou une forme de médicament (« specia » : SPECIAFOLDINE, « pediatr » : « … pédiatrique », « cachet »),
    /// et ces mots ne comptent que sur une rangée sans dosage ni posologie.
    /// </summary>
    private static readonly string[] DebutsHorsMedicament =
    [
        "cabinet", "medec", "docteur", "specialis", "consul", "echo", "holt", "cardiolog", "generalist", "gynecolog",
        "rhumatolog", "neurolog", "urolog", "chirurg", "clinique", "hopital", "polyclin", "adresse", "wilaya", "commune", "daira",
        "ordonnance", "assure", "matricule", "signature"
    ];

    /// <summary>
    /// Mots courts comparés en entier (un début de mot écarterait des médicaments : « nom » et NOMEGESTROL) ; « enfants » et « adultes »
    /// retirés (revue du 2026-12-16 : DOLIPRANE ENFANTS).
    /// </summary>
    private static readonly HashSet<string> MotsHorsMedicament =
        ["dr", "ecg", "mapa", "nom", "prenom", "renom", "enom", "age", "tel", "mob", "fax", "mail", "email", "www", "face", "poste", "ordre"];

    /// <summary>
    /// Forme écrite avant le nom (« Sirop TOPLEXIL », « Collyre … », « Cp ASPEGIC ») : retirée du nom envoyé au catalogue, qui compare
    /// son premier mot (revue du 2026-12-16).
    /// </summary>
    private static readonly HashSet<string> FormesEnTete =
    [
        "sirop", "sir", "collyre", "pommade", "creme", "gel", "spray", "cp", "cps", "comp", "comprime", "comprimes", "gelule", "gelules",
        "sachet", "sachets", "sach", "suppositoire", "suppositoires", "supp", "sup", "ampoule", "ampoules", "amp", "solution", "sol",
        "suspension", "susp", "injectable", "inj", "flacon", "fl", "tube", "gouttes", "gtt", "pulverisation", "lotion", "emulsion", "ovule",
        "ovules", "patch", "poudre", "capsule", "capsules", "cap", "caps"
    ];

    /// <summary>Mots d'une rangée de posologie ou de durée seule (aucun nom de médicament).</summary>
    private static readonly HashSet<string> MotsComplement =
    [
        "qsp", "pendant", "pdt", "durant", "mois", "jour", "jours", "semaine", "semaines", "sem", "fois", "par", "matin", "midi", "soir",
        "coucher", "avant", "apres", "repas", "les", "le", "la", "et", "au", "aux", "puis", "boite", "boites", "bte", "btes"
    ];

    /// <summary>Début du mot d'unité lu après la quantité (« 1CP », « 2 gélules », « 1 supo »).</summary>
    private static readonly (string Debut, string Unite)[] Unites =
    [
        ("cp", "comprimé"), ("comp", "comprimé"), ("gel", "gélule"), ("sach", "sachet"), ("cuil", "cuillère"), ("cac", "cuillère"),
        ("cas", "cuillère"), ("ml", "ml"), ("gtt", "goutte"), ("gout", "goutte"), ("sup", "suppositoire"), ("amp", "ampoule"),
        ("app", "application"), ("inh", "inhalation"), ("bouff", "inhalation"), ("inj", "injection"), ("test", "test")
    ];

    /// <summary>
    /// Mots qui sont une unité de prise, en entier (« comprimés », « sachet ») : une rangée de posologie seule peut les porter ; un nom qui
    /// commence seulement comme une unité (GELOX, AMPICILLINE, CASODEX) n'en est pas un (revue du 2026-12-16).
    /// </summary>
    private static readonly HashSet<string> MotsUnites =
    [
        "cp", "cps", "comp", "comprime", "comprimes", "gel", "gelule", "gelules", "sach", "sachet", "sachets", "cuil", "cuillere", "cuilleres",
        "cac", "cas", "ml", "gtt", "goutte", "gouttes", "sup", "supp", "supo", "suppo", "suppositoire", "suppositoires", "amp", "ampoule",
        "ampoules", "app", "application", "applications", "inh", "inhalation", "inhalations", "bouffee", "bouffees", "inj", "injection",
        "injections", "test", "tests"
    ];

    // ---- Corrections d'OCR ------------------------------------------------------------------------------------------------------

    /// <summary>Corrections sûres : I ou l pour 1 devant une unité de prise, I ou O pour 1 ou 0 dans un dosage (« IOOOMG »).</summary>
    public static string Corriger(string texte)
    {
        var t = UnAvantUnite().Replace(texte, "1${u}");
        return DosageMalLu().Replace(t, m => m.Groups["n"].Value.Replace('I', '1').Replace('l', '1').Replace('O', '0').Replace('o', '0') + m.Groups["u"].Value);
    }

    // ---- Classement des rangées -------------------------------------------------------------------------------------------------

    /// <summary>Rangée d'en-tête, de pied de page ou de tampon (cabinet, médecin, coordonnées, patient) : jamais un médicament.</summary>
    public static bool HorsMedicament(string texte)
    {
        if (Etiquette().IsMatch(texte)) return true;   // « Nom : », « Age : », « Tél : »
        if (texte.Contains('@')) return true;
        // Dosage ou posologie écrits : une ligne de médicament (« SPECIALITE X 5MG 1CP/J »), les mots d'en-tête n'y comptent pas, ni une
        // suite de nombres qui ressemble à une date (« TRIPLIXAM 5/1.25/5 1cp/j », revue du 2026-12-16)
        if (Dosage().IsMatch(texte) || Posologie(Corriger(texte)) is not null) return false;
        if (Date(texte) is not null) return true;       // « Ville le : 12/12/2026 »
        foreach (var mot in Mots(texte))
        {
            if (MotsHorsMedicament.Contains(mot)) return true;
            if (mot.Length >= 3 && DebutsHorsMedicament.Any(d => mot.StartsWith(d, StringComparison.Ordinal))) return true;
        }
        return false;
    }

    /// <summary>Rangée de posologie, de durée ou de nombre de boîtes seulement (rattachée au médicament de la rangée précédente).</summary>
    public static bool EstComplement(string texte)
    {
        var reste = Retirer(Corriger(texte));
        var restants = Mots(reste).Where(m => m.Length >= 3 && !MotsComplement.Contains(m) && !MotsUnites.Contains(m));
        if (restants.Any()) return false;
        var c = Corriger(texte);
        return Posologie(c) is not null || Duree(c) is not null || Boites(c) is not null || Moments(c) > 0;
    }

    /// <summary>Médicament lu sur la rangée (déjà corrigée) : nom pour le catalogue, durée, posologie, boîtes.</summary>
    public static MedicamentLu Medicament(string texte)
    {
        var t = Numero().Replace(texte, "");
        // Boîtes ou posologie écrites avant le nom (« 2 BTE DOLIPRANE 1000MG », revue du 2026-12-16) : retirées de la tête du nom
        var tete = t;
        for (var i = 0; i < 3 && Reperes(tete).FirstOrDefault(m => m.Index == LongueurBlancs(tete)) is { } enTete; i++)
            tete = tete[(enTete.Index + enTete.Length)..];
        var fin = Reperes(tete).Select(m => m.Index).DefaultIfEmpty(tete.Length).Min();
        var nom = SansFormeEnTete(tete[..fin].Trim(' ', '-', ':', ',', '.', '•', '*'));
        return new MedicamentLu(nom.Length > 0 ? nom : t.Trim(), Duree(t), Posologie(t), Boites(t));
    }

    /// <summary>Durée, boîtes et posologie trouvées sur la rangée : le nom s'arrête au premier.</summary>
    private static IEnumerable<Match> Reperes(string t) =>
        new[] { Duree_().Match(t), DureeSeule().Match(t), BoitesRegex().Match(t), PrisePosologie().Match(t), PrisesParJour().Match(t) }
            .Where(m => m.Success);

    private static int LongueurBlancs(string t) => t.Length - t.TrimStart().Length;

    /// <summary>« Sirop TOPLEXIL » : « TOPLEXIL » ; la forme seule (« Sirop ») est gardée.</summary>
    private static string SansFormeEnTete(string nom)
    {
        var mots = nom.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (mots.Count > 1 && FormesEnTete.Contains(Sans(mots[0]).Trim('.', ':', ',')))
            mots.RemoveAt(0);
        return string.Join(' ', mots);
    }

    /// <summary>Premier mot du nom (au moins 3 lettres) ; null : la rangée ne commence pas par un nom de médicament.</summary>
    public static string? PremierMot(string nom) =>
        nom.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() is { } m && m.Count(char.IsLetter) >= 3 ? m : null;

    // ---- Durée, posologie, boîtes -----------------------------------------------------------------------------------------------

    /// <summary>« QSP 3 mois » : 90 ; « pendant 10 jours » : 10 ; « 2 semaines » : 14 ; null si non écrite ou hors bornes.</summary>
    public static int? Duree(string texte)
    {
        var m = Duree_().Match(texte);
        if (!m.Success) m = DureeSeule().Match(texte);
        if (!m.Success || !int.TryParse(m.Groups["n"].Value, out var n)) return null;
        var u = m.Groups["u"].Value.ToLowerInvariant();
        int? jours = u.StartsWith('j') ? n
            : u.StartsWith('s') ? n * 7
            : u.StartsWith('m') || u.StartsWith("rn", StringComparison.Ordinal) ? n * 30   // « mois » souvent lu « rnois », « mots »
            : null;
        return jours is >= 1 and <= RegleTraitementChifa.DureeMax ? jours : null;
    }

    /// <summary>« 1CP 2*/J » : 1 comprimé, 2 prises par jour ; « 1CP/J » : 1 prise ; « 1 cp matin et soir » : 2 prises. Null sans unité.</summary>
    public static PosologieChifa? Posologie(string texte)
    {
        var m = PrisePosologie().Match(texte);
        if (!m.Success) return null;
        var parPrise = m.Groups["n"].Value is "½" or "1/2" ? 0.5m
            : decimal.TryParse(m.Groups["n"].Value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var q) ? q : 0;
        var mot = Sans(m.Groups["u"].Value);
        // Unité inconnue de la table : pas de posologie proposée, jamais d'erreur (revue du 2026-12-16 : « 1 sup » faisait échouer l'analyse)
        if (Unites.FirstOrDefault(u => mot.StartsWith(u.Debut, StringComparison.Ordinal)).Unite is not { } unite) return null;
        var apres = texte[(m.Index + m.Length)..];
        int? prises = PrisesParJour().Match(apres) is { Success: true } p && int.TryParse(p.Groups["p"].Value, out var n) ? n
            : ParJour().IsMatch(apres) ? 1
            : Moments(apres) is > 0 and var k ? k
            : null;
        if (prises is not { } pj || parPrise <= 0 || parPrise > RegleTraitementChifa.ParPriseMax || pj < 1 || pj > RegleTraitementChifa.PrisesParJourMax)
            return null;
        return new PosologieChifa(parPrise, unite, pj);
    }

    /// <summary>« 2 boîtes », « 2 Boite(s) », « 1 bte » : de 1 à BoitesMax, sinon null (invraisemblable : au vendeur de saisir).</summary>
    public static int? Boites(string texte) =>
        BoitesRegex().Match(texte) is { Success: true } m && int.TryParse(m.Groups["n"].Value, out var n) && n is >= 1 and <= BoitesMax ? n : null;

    private static int Moments(string texte)
    {
        var mots = Mots(texte).ToHashSet();
        return new[] { "matin", "midi", "soir", "coucher" }.Count(mots.Contains);
    }

    // ---- En-tête ----------------------------------------------------------------------------------------------------------------

    /// <summary>Date (première date valide), médecin (« Dr … ») et patient (« Nom : », « Prénom : ») lus sur les rangées.</summary>
    public static EnteteLue Entete(IReadOnlyList<string> rangees)
    {
        ArgumentNullException.ThrowIfNull(rangees);
        DateOnly? date = null;
        string? medecin = null, nom = null, prenom = null;
        foreach (var r in rangees)
        {
            // Date de naissance ou âge : jamais la date de prescription (revue du 2026-12-16 : nourrisson « Né le 03/05/2026 »)
            if (!Naissance().IsMatch(r)) date ??= Date(r);
            medecin ??= Docteur().Match(r) is { Success: true } d ? NomPropre(d.Groups["v"].Value, 2) : null;
            nom ??= NomPatient().Match(r) is { Success: true } n ? NomPropre(n.Groups["v"].Value, 3) : null;
            prenom ??= PrenomPatient().Match(r) is { Success: true } p ? NomPropre(p.Groups["v"].Value, 2) : null;
        }
        return new EnteteLue(date, medecin, nom, prenom);
    }

    private static DateOnly? Date(string texte)
    {
        foreach (Match m in DateRegex().Matches(texte))
        {
            var annee = int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture);
            if (annee < 100) annee += 2000;
            if (int.TryParse(m.Groups["j"].Value, out var j) && int.TryParse(m.Groups["m"].Value, out var mo)
                && mo is >= 1 and <= 12 && annee is >= 2000 and <= 2100 && j >= 1 && j <= DateTime.DaysInMonth(annee, mo))
                return new DateOnly(annee, mo, j);
        }
        return null;
    }

    /// <summary>Mots d'au moins 3 lettres (initiales « A. » écartées), jusqu'à la prochaine étiquette ; null si aucun.</summary>
    private static string? NomPropre(string valeur, int motsMax)
    {
        var mots = valeur.Split([' ', '.', ','], StringSplitOptions.RemoveEmptyEntries)
            .TakeWhile(m => !m.EndsWith(':') && !MotsHorsMedicament.Contains(Sans(m)))   // s'arrête à l'étiquette suivante (« Prénom »)
            .Select(m => m.Trim('\'', '-', ':'))
            .Where(m => m.Length >= 3 && m.All(c => char.IsLetter(c) || c is '-' or '\''))
            .Where(m => !DebutsHorsMedicament.Any(d => Sans(m).StartsWith(d, StringComparison.Ordinal)))
            .Take(motsMax).ToList();
        return mots.Count == 0 ? null : string.Join(' ', mots);
    }

    // ---- Outils -----------------------------------------------------------------------------------------------------------------

    /// <summary>Texte sans les parties reconnues (durée, boîtes, posologie, rythme) : ce qui reste doit être un nom.</summary>
    private static string Retirer(string texte)
    {
        var t = Duree_().Replace(texte, " ");
        t = DureeSeule().Replace(t, " ");
        t = BoitesRegex().Replace(t, " ");
        t = PrisePosologie().Replace(t, " ");
        t = PrisesParJour().Replace(t, " ");
        return ParJour().Replace(t, " ");
    }

    /// <summary>Mots en minuscules sans accents, lettres seulement.</summary>
    private static IEnumerable<string> Mots(string texte) =>
        NonLettres().Split(Sans(texte)).Where(m => m.Length > 0);

    private static string Sans(string texte)
    {
        var d = texte.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    // Revue du 2026-12-16 : « I » majuscule ou « l » minuscule seulement (jamais « L » ni « i »), et l'unité finit le mot (« LAMPRENE »,
    // « IAMPRENE » restent des noms)
    [GeneratedRegex(@"(?<![\p{L}\d])[Il](?<u>(?i:cps?|comp(?:rim[ée]s?)?|app|test|g[ée]l(?:ules?)?|sach(?:ets?)?|amp(?:oules?)?|supp?(?:ositoires?)?|cuil(?:l[eè]res?)?|gtt|inj))(?![\p{L}])")]
    private static partial Regex UnAvantUnite();

    /// <summary>« IOOOMG », « 1OOMG » : nombre commençant par 1 (ou I, l) suivi de zéros (ou O) devant une unité de dosage.</summary>
    /// <summary>Dosage écrit (« 5MG », « 1,5 mg », « 1% », « 100 000 UI ») : la rangée porte un médicament.</summary>
    [GeneratedRegex(@"\d(?:[.,]\d+)?\s?(?:mg|g|ml|µg|mcg|ui|%)(?![\p{L}])", RegexOptions.IgnoreCase)]
    private static partial Regex Dosage();

    [GeneratedRegex(@"(?<![\p{L}\d])(?<n>[1-9Il][Oo0-9][Oo0-9]{0,3})(?<u>\s?(?i:mg|g|ml|µg|mcg|ui))\b")]
    private static partial Regex DosageMalLu();

    /// <summary>Numéro de ligne en tête : « N°1 », « N° 10 », « N06 » (N°6 mal lu), « NC2 », « N°1: », « 1) », « 2- », « 3: ».</summary>
    [GeneratedRegex(@"^\s*(?:N\s*[°ºoO0C]?\s*\d{1,2}(?:\s*[:.)\-]\s*|\s+)|\d{1,2}\s*[).\-/:]\s+)", RegexOptions.IgnoreCase)]
    private static partial Regex Numero();

    /// <summary>Rangée de naissance ou d'âge du patient (« Né(e) le », « Date de naissance », « Âge »).</summary>
    [GeneratedRegex(@"\bn[ée]e?\s*\(?e?\)?\s+le\b|naissance|(?<!\p{L})[âa]ge\b", RegexOptions.IgnoreCase)]
    private static partial Regex Naissance();

    [GeneratedRegex(@"\b(?:qsp|pendant|pdt|durant)\s*:?\s*(?<n>\d{1,3})\s*(?<u>[a-z]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Duree_();

    [GeneratedRegex(@"(?<![\d*/])\b(?<n>\d{1,3})\s*(?<u>jours?|j|semaines?|sem|mois)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DureeSeule();

    [GeneratedRegex(@"(?<n>\d{1,2})\s*(?:bo[iî]te(?:s|\(s\))?|btes?)(?![\p{L}])", RegexOptions.IgnoreCase)]
    private static partial Regex BoitesRegex();

    // Revue du 2026-12-16 : jamais après « / » (« 125MG/5ML » est un dosage de sirop, pas 5 ml par prise)
    [GeneratedRegex(@"(?<![\p{L}\d,./])(?<n>\d{1,2}(?:[.,]\d)?|½|1/2)\s*(?<u>cps?|comp\p{L}*|g[ée]l\p{L}*|sach\p{L}*|cuil\p{L}*|cac|cas|ml|gtt|gout\p{L}*|supp?\p{L}*|amp\p{L}*|app\p{L}*|inh\p{L}*|bouff\p{L}*|inj\p{L}*|test\p{L}*)(?![\p{L}])", RegexOptions.IgnoreCase)]
    private static partial Regex PrisePosologie();

    /// <summary>« 2*/J », « 3'/J », « 3 x /j », « 3/j », « 2 fois par jour ».</summary>
    [GeneratedRegex(@"(?<p>\d{1,2})\s*(?:[*x×'’]?\s*/\s*j(?:our)?\b|fois\s*(?:par|/)\s*j(?:our)?\b)", RegexOptions.IgnoreCase)]
    private static partial Regex PrisesParJour();

    [GeneratedRegex(@"/\s*j(?:our)?\b|\bpar\s+jour\b", RegexOptions.IgnoreCase)]
    private static partial Regex ParJour();

    // Revue du 2026-12-16 : jamais au milieu d'une suite de nombres (« TRIPLIXAM 5/1.25/5 » est un triple dosage, pas le 05/01/2025)
    [GeneratedRegex(@"(?<![\d/.,])\b(?<j>\d{1,2})\s*[/.\-]\s*(?<m>\d{1,2})\s*[/.\-]\s*(?<a>\d{4}|\d{2})\b(?![/.,]\d)")]
    private static partial Regex DateRegex();

    [GeneratedRegex(@"\b(?:Dr|Docteur)\b\.?\s*(?<v>\p{L}[\p{L}.'\- ]{2,60})", RegexOptions.IgnoreCase)]
    private static partial Regex Docteur();

    /// <summary>« Nom : » (ou « Mom : » mal lu), jamais le « nom » de « Prénom ».</summary>
    [GeneratedRegex(@"(?<!\p{L})[NM]om\s*[:.]\s*(?<v>\p{L}[\p{L}'\- ]{1,60})", RegexOptions.IgnoreCase)]
    private static partial Regex NomPatient();

    [GeneratedRegex(@"(?:p?r)?[ée]nom\s*[:.]\s*(?<v>\p{L}[\p{L}'\- ]{1,40})", RegexOptions.IgnoreCase)]
    private static partial Regex PrenomPatient();

    /// <summary>Étiquette d'en-tête : « Nom : », « Age : », « Tél : », « N° Ordre : ».</summary>
    [GeneratedRegex(@"(?<!\p{L})(?:nom|pr[ée]nom|[ée]nom|age|âge|t[ée]l|mob|ordre|assur[ée]|n[ée]\s+le)\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex Etiquette();

    [GeneratedRegex(@"[^\p{L}]+")]
    private static partial Regex NonLettres();
}
