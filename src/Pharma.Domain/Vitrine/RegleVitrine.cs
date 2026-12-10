using System.Globalization;
using Pharma.Domain.Commun;

namespace Pharma.Domain.Vitrine;

// ---- Tracodex Qarib (vitrine publique), lot V1 : règles des horaires publics, des exceptions et de la fiche publique ----
// Nom technique « vitrine » ; nom affiché « Tracodex Qarib ». Règles testées sans base ; les contraintes du script 207 les reprennent
// (docs/regles-metier.md, section « Tracodex Qarib : vitrine publique »).

/// <summary>Plage d'ouverture en minutes depuis minuit, heure d'Algérie : début 0 à 1439, fin 1 à 1440 (1440 = minuit), fin &gt; début.</summary>
public sealed record PlageHoraire(int DebutMin, int FinMin);

/// <summary>Horaires d'un jour de la semaine type (jour ISO : 1 = lundi … 7 = dimanche) ; aucune plage = fermé ce jour-là.</summary>
public sealed record JourHoraire(int Jour, IReadOnlyList<PlageHoraire> Plages);

/// <summary>Natures d'une exception : fermeture, ou horaires particuliers.</summary>
public static class NaturesExceptionVitrine
{
    public const string Fermee = "fermee", Horaires = "horaires";
}

/// <summary>Règle des jours fériés (liste tenue par l'éditeur au central) : fermée, ou horaires de la semaine type.</summary>
public static class FeriesVitrine
{
    public const string Ferme = "ferme", Normal = "normal";
    public static bool Connue(string? valeur) => valeur is Ferme or Normal;
}

/// <summary>Semaine type et plages : bornes, 3 plages au plus par jour, sans chevauchement.</summary>
public static class RegleHorairesVitrine
{
    public const int PlagesMax = 3, MinuteMax = 1440;

    /// <summary>Ordre d'affichage (semaine algérienne, décision Q20) : dimanche, lundi … samedi ; vendredi et samedi en fin de liste.</summary>
    public static readonly IReadOnlyList<int> OrdreAffichage = [7, 1, 2, 3, 4, 5, 6];

    public static string NomJour(int jour) => jour switch
    {
        1 => "lundi", 2 => "mardi", 3 => "mercredi", 4 => "jeudi", 5 => "vendredi", 6 => "samedi", 7 => "dimanche",
        _ => jour.ToString(CultureInfo.InvariantCulture)
    };

    /// <summary>
    /// Contrôle et met en forme la semaine type : chaque jour (1 à 7) une fois au plus, plages triées par heure de début, jours sans plage
    /// retirés (fermés). Refus clair sur le champ « horaires_&lt;jour&gt; ».
    /// </summary>
    public static IReadOnlyList<JourHoraire> Verifier(IReadOnlyList<JourHoraire>? jours)
    {
        var res = new List<JourHoraire>();
        var saisis = jours ?? [];
        foreach (var j in saisis)
        {
            if (j.Jour is < 1 or > 7) throw new RegleMetierException("Horaires : jour inconnu (1 = lundi … 7 = dimanche).", "horaires");
            if (saisis.Count(x => x.Jour == j.Jour) > 1)
                throw new RegleMetierException($"Horaires : le {NomJour(j.Jour)} est donné deux fois.", Champ(j.Jour));
            var plages = VerifierPlages(j.Plages, $"Horaires du {NomJour(j.Jour)}", Champ(j.Jour));
            if (plages.Count > 0) res.Add(new JourHoraire(j.Jour, plages));
        }
        return res.OrderBy(j => j.Jour).ToList();
    }

    /// <summary>1 à 3 plages au plus (0 accepté : fermé), bornes, triées, sans chevauchement (bout à bout permis).</summary>
    public static IReadOnlyList<PlageHoraire> VerifierPlages(IReadOnlyList<PlageHoraire>? plages, string sujet, string champ)
    {
        var liste = (plages ?? []).ToList();
        if (liste.Count > PlagesMax) throw new RegleMetierException($"{sujet} : {PlagesMax} plages au plus.", champ);
        foreach (var p in liste)
        {
            if (p.DebutMin < 0 || p.DebutMin > MinuteMax - 1 || p.FinMin < 1 || p.FinMin > MinuteMax)
                throw new RegleMetierException($"{sujet} : heures entre 00:00 et 24:00.", champ);
            if (p.FinMin <= p.DebutMin)
                throw new RegleMetierException($"{sujet} : la fin ({Heure(p.FinMin)}) doit suivre le début ({Heure(p.DebutMin)}) ; une ouverture après minuit se saisit sur le jour suivant.", champ);
        }
        var triees = liste.OrderBy(p => p.DebutMin).ToList();
        for (var i = 1; i < triees.Count; i++)
            if (triees[i].DebutMin < triees[i - 1].FinMin)
                throw new RegleMetierException($"{sujet} : les plages {Heure(triees[i - 1].DebutMin)}-{Heure(triees[i - 1].FinMin)} et {Heure(triees[i].DebutMin)}-{Heure(triees[i].FinMin)} se chevauchent.", champ);
        return triees;
    }

    /// <summary>« 08:30 » ; 1440 = « 24:00 ».</summary>
    public static string Heure(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    public static string Champ(int jour) => $"horaires_{jour}";
}

/// <summary>Exception (fermeture ou horaires particuliers) du … au … : 60 jours au plus, pas dans le passé, plages comme la semaine type.</summary>
public static class RegleExceptionVitrine
{
    public const int DureeMaxJours = 60, NoteMax = 200;

    public sealed record ExceptionVerifiee(DateOnly Du, DateOnly Au, string Nature, IReadOnlyList<PlageHoraire> Plages, string? Note);

    public static ExceptionVerifiee Verifier(DateOnly du, DateOnly au, string? nature, IReadOnlyList<PlageHoraire>? plages, string? note, DateOnly aujourdhui)
    {
        if (au < du) throw new RegleMetierException("Exception : la date de fin doit suivre la date de début.", "au");
        if (au.DayNumber - du.DayNumber > DureeMaxJours)
            throw new RegleMetierException($"Exception : {DureeMaxJours} jours au plus ; au-delà, saisissez plusieurs exceptions.", "au");
        if (au < aujourdhui.AddDays(-1)) throw new RegleMetierException("Exception : elle est déjà terminée.", "au");
        var n = nature?.Trim();
        IReadOnlyList<PlageHoraire> p;
        if (n == NaturesExceptionVitrine.Fermee)
        {
            if ((plages ?? []).Count > 0) throw new RegleMetierException("Exception : une fermeture n'a pas d'horaires.", "plages");
            p = [];
        }
        else if (n == NaturesExceptionVitrine.Horaires)
        {
            p = RegleHorairesVitrine.VerifierPlages(plages, "Horaires particuliers", "plages");
            if (p.Count == 0) throw new RegleMetierException("Horaires particuliers : au moins une plage (sinon, choisissez « fermée »).", "plages");
        }
        else throw new RegleMetierException("Exception : choisissez « fermée » ou « horaires particuliers ».", "nature");
        string? texte = null;
        if (!string.IsNullOrWhiteSpace(note))
        {
            texte = string.Join(" ", note.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (texte.Length > NoteMax) throw new RegleMetierException($"Note : {NoteMax} caractères au plus.", "note");
            if (TexteVitrine.ContientInterdit(texte)) throw new RegleMetierException("Note : caractères de contrôle refusés.", "note");
        }
        return new ExceptionVerifiee(du, au, n, p, texte);
    }

    /// <summary>Deux périodes (dates incluses) se recouvrent.</summary>
    public static bool SeRecouvrent(DateOnly du1, DateOnly au1, DateOnly du2, DateOnly au2) => du1 <= au2 && du2 <= au1;
}

/// <summary>Fiche publique : nom, adresse, 1 ou 2 téléphones, montrés tels quels au public.</summary>
public static class RegleFichePublique
{
    public const int NomMin = 2, NomMax = 120, AdresseMax = 300;

    public sealed record FicheVerifiee(string? Nom, string? Adresse, string? Telephone1, string? Telephone2)
    {
        /// <summary>Nom, adresse et premier téléphone présents : la fiche peut être publiée.</summary>
        public bool Complete => Nom is not null && Adresse is not null && Telephone1 is not null;
    }

    /// <summary>Champs vides acceptés (fiche en cours) ; l'accord exige la fiche complète.</summary>
    public static FicheVerifiee Verifier(string? nom, string? adresse, string? telephone1, string? telephone2)
    {
        var n = TexteVitrine.UneLigne(nom);
        if (n is not null)
        {
            if (n.Length is < NomMin or > NomMax) throw new RegleMetierException($"Nom public : {NomMin} à {NomMax} caractères.", "nom_public");
            if (TexteVitrine.ContientInterdit(n)) throw new RegleMetierException("Nom public : les signes < et > et les caractères de contrôle sont refusés.", "nom_public");
        }
        // Même règle d'espaces que l'adresse de la pharmacie (script 200) : une ligne, espaces répétés réduits
        var a = TexteVitrine.UneLigne(adresse);
        if (a is not null)
        {
            if (a.Length > AdresseMax) throw new RegleMetierException($"Adresse publique : {AdresseMax} caractères au plus.", "adresse_publique");
            if (TexteVitrine.ContientInterdit(a)) throw new RegleMetierException("Adresse publique : les signes < et > et les caractères de contrôle sont refusés.", "adresse_publique");
        }
        var t1 = RegleTelephonePublic.Normaliser(telephone1, "telephone_1");
        var t2 = RegleTelephonePublic.Normaliser(telephone2, "telephone_2");
        if (t1 is null && t2 is not null) (t1, t2) = (t2, null);
        if (t2 is not null && t2 == t1) t2 = null;
        return new FicheVerifiee(n, a, t1, t2);
    }

    /// <summary>
    /// Lot MN2 (2026-12-10) : fiche pré-remplie depuis la fiche de l'officine légère saisie par l'éditeur au central. Jamais d'erreur : un
    /// champ que la règle du poste refuse est laissé vide (le titulaire le complète). Téléphone du central « +213… » ou « 213… » ramené au
    /// format national « 0… ».
    /// </summary>
    public static FicheVerifiee DepuisFicheLegere(string? nom, string? adresse, string? telephoneCentral)
    {
        string? Champ(Func<string?> lire) { try { return lire(); } catch (RegleMetierException) { return null; } }
        var t = telephoneCentral?.Trim();
        if (t is not null)
        {
            if (t.StartsWith('+')) t = t[1..];
            if (t.StartsWith("213", StringComparison.Ordinal) && t.Length is 11 or 12) t = "0" + t[3..];
        }
        return new FicheVerifiee(Champ(() => Verifier(nom, null, null, null).Nom), Champ(() => Verifier(null, adresse, null, null).Adresse),
            Champ(() => RegleTelephonePublic.Normaliser(t, "telephone_1")), null);
    }
}

/// <summary>
/// Téléphone public : espaces, points, tirets, barres obliques et parenthèses retirés ; restent 9 ou 10 chiffres commençant par 0 (format
/// national ; les formats exacts des fixes et des mobiles algériens restent À VÉRIFIER avant de resserrer le contrôle).
/// </summary>
public static class RegleTelephonePublic
{
    public static string? Normaliser(string? telephone, string champ)
    {
        if (string.IsNullOrWhiteSpace(telephone)) return null;
        var t = new string(telephone.Where(c => !char.IsWhiteSpace(c) && c is not ('.' or '-' or '/' or '(' or ')')).ToArray());
        if (t.Length is < 9 or > 10 || t[0] != '0' || !t.All(char.IsAsciiDigit))
            throw new RegleMetierException("Téléphone : 9 ou 10 chiffres commençant par 0 (format national, sans +213).", champ);
        return t;
    }
}

/// <summary>Mise en forme commune des textes publiés.</summary>
public static class TexteVitrine
{
    /// <summary>Sur une ligne, espaces en début et fin retirés, espaces répétés réduits à un seul ; vide = null.</summary>
    public static string? UneLigne(string? texte) =>
        string.IsNullOrWhiteSpace(texte) ? null : string.Join(" ", texte.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Signes de balise (&lt; &gt;), caractères de contrôle et caractères invisibles de mise en forme (sens d'écriture, largeur nulle).</summary>
    public static bool ContientInterdit(string texte) =>
        texte.Any(c => c is '<' or '>' || char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format);
}
