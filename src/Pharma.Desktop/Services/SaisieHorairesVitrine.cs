using Pharma.Shared;

namespace Pharma.Desktop.Services;

// ---- Tracodex Qarib (vitrine publique), lot V2 : saisie des horaires au poste ----
// Contrôles faits AVANT l'envoi pour montrer l'erreur sur la bonne ligne ; le serveur refait les mêmes contrôles (RegleHorairesVitrine) et reste
// la seule vérité. Aucune règle nouvelle : 3 plages au plus par jour, heures de 00:00 à 24:00, fin après le début, sans chevauchement
// (bout à bout permis) ; une ouverture après minuit se saisit sur le jour suivant.

/// <summary>Heure saisie au clavier : « 8 », « 08:30 », « 8h30 », « 0830 », « 24:00 » (minuit).</summary>
public static class HeureVitrine
{
    public const int Minuit = 1440;

    /// <summary>« 08:30 » ; 1440 = « 24:00 ».</summary>
    public static string Format(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    public static bool TryLire(string? texte, out int minutes)
    {
        minutes = 0;
        var t = (texte ?? "").Trim().ToLowerInvariant().Replace('h', ':').Replace('.', ':');
        if (t.Length == 0) return false;
        string h, m;
        if (t.Contains(':'))
        {
            var p = t.Split(':');
            if (p.Length != 2) return false;
            (h, m) = (p[0], p[1].Length == 0 ? "00" : p[1]);
        }
        else if (t.All(char.IsAsciiDigit) && t.Length is 3 or 4) (h, m) = (t[..^2], t[^2..]);
        else if (t.All(char.IsAsciiDigit) && t.Length is 1 or 2) (h, m) = (t, "00");
        else return false;
        if (h.Length is 0 or > 2 || m.Length != 2 || !h.All(char.IsAsciiDigit) || !m.All(char.IsAsciiDigit)) return false;
        int heures = int.Parse(h), mins = int.Parse(m);
        if (heures > 24 || mins > 59 || heures * 60 + mins > Minuit) return false;
        minutes = heures * 60 + mins;
        return true;
    }

    /// <summary>Texte remis en forme « HH:mm » si l'heure se lit, sinon tel quel (l'erreur est dite à l'enregistrement).</summary>
    public static string Normaliser(string? texte) => TryLire(texte, out var m) ? Format(m) : (texte ?? "").Trim();
}

/// <summary>Résultat de la lecture d'un jour : plages valides, ou erreur ; NuitPlage : numéro (0 à 2) de la plage qui passe minuit, sinon -1.</summary>
public sealed record LectureJour(List<PlageHoraireDto> Plages, string? Erreur, int NuitPlage = -1);

/// <summary>Un jour de la semaine type tel que saisi : case « Fermé » et 3 plages en texte (début, fin).</summary>
public sealed class JourSaisie(int jour)
{
    public const int Plages = 3;

    /// <summary>Jour ISO : 1 = lundi … 7 = dimanche.</summary>
    public int Jour { get; } = jour;
    public bool Ferme { get; set; }
    public string[] Debut { get; } = ["", "", ""];
    public string[] Fin { get; } = ["", "", ""];

    public static JourSaisie Depuis(int jour, IEnumerable<PlageHoraireDto>? plages)
    {
        var j = new JourSaisie(jour);
        var liste = (plages ?? []).OrderBy(p => p.DebutMin).Take(Plages).ToList();
        j.Ferme = liste.Count == 0;
        for (var i = 0; i < liste.Count; i++) (j.Debut[i], j.Fin[i]) = (HeureVitrine.Format(liste[i].DebutMin), HeureVitrine.Format(liste[i].FinMin));
        return j;
    }

    public bool AUnePlage => Enumerable.Range(0, Plages).Any(i => Debut[i].Trim() != "" || Fin[i].Trim() != "");

    public void CopierDe(JourSaisie autre)
    {
        Ferme = autre.Ferme;
        for (var i = 0; i < Plages; i++) (Debut[i], Fin[i]) = (autre.Debut[i], autre.Fin[i]);
    }

    /// <summary>Plages du jour (fermé : aucune) ou, si la saisie est fausse, le message à montrer sur la ligne.</summary>
    public LectureJour Lire()
    {
        if (Ferme) return new([], null);
        var res = new List<PlageHoraireDto>();
        var nuit = -1;
        for (var i = 0; i < Plages; i++)
        {
            string d = Debut[i].Trim(), f = Fin[i].Trim();
            if (d == "" && f == "") continue;
            var n = i + 1;
            if (d == "" || f == "") return new(res, $"Plage {n} : saisissez le début et la fin ensemble (ou videz les deux champs).");
            if (!HeureVitrine.TryLire(d, out var debut) || !HeureVitrine.TryLire(f, out var fin) || debut >= HeureVitrine.Minuit || fin == 0)
                return new(res, $"Plage {n} : heures de 00:00 à 24:00, par exemple 08:30 (24:00 = minuit).");
            if (fin <= debut)
            {
                nuit = i;
                return new(res, $"Plage {n} : la fin ({HeureVitrine.Format(fin)}) doit suivre le début ({HeureVitrine.Format(debut)}). Ouverture après minuit : fin à 24:00 ici, puis début à 00:00 le jour suivant.", nuit);
            }
            res.Add(new PlageHoraireDto(debut, fin));
        }
        var triees = res.OrderBy(p => p.DebutMin).ToList();
        for (var i = 1; i < triees.Count; i++)
            if (triees[i].DebutMin < triees[i - 1].FinMin)
                return new(triees, $"Les plages {HeureVitrine.Format(triees[i - 1].DebutMin)}-{HeureVitrine.Format(triees[i - 1].FinMin)} et {HeureVitrine.Format(triees[i].DebutMin)}-{HeureVitrine.Format(triees[i].FinMin)} se chevauchent.");
        return new(triees, null);
    }
}

/// <summary>Semaine type : sept jours, dans l'ordre algérien (décision Q20 : dimanche → samedi).</summary>
public static class SemaineVitrine
{
    /// <summary>Jours ISO dans l'ordre d'affichage : dimanche, lundi … samedi.</summary>
    public static readonly IReadOnlyList<int> Ordre = [7, 1, 2, 3, 4, 5, 6];

    /// <summary>Jours « ouvrés » de la semaine algérienne : dimanche à jeudi (À VÉRIFIER avec le titulaire : vendredi et samedi hors copie).</summary>
    public static readonly IReadOnlyList<int> Ouvres = [7, 1, 2, 3, 4];

    public static string Nom(int jour) => jour switch
    {
        1 => "Lundi", 2 => "Mardi", 3 => "Mercredi", 4 => "Jeudi", 5 => "Vendredi", 6 => "Samedi", 7 => "Dimanche", _ => jour.ToString()
    };

    public static List<JourSaisie> Depuis(IEnumerable<JourHoraireDto>? jours)
    {
        var parJour = (jours ?? []).GroupBy(j => j.Jour).ToDictionary(g => g.Key, g => g.SelectMany(j => j.Plages ?? []).ToList());
        return Ordre.Select(j => JourSaisie.Depuis(j, parJour.GetValueOrDefault(j))).ToList();
    }

    /// <summary>Semaine à envoyer (jours sans plage = fermés, non envoyés) ou, jour par jour, les erreurs de saisie.</summary>
    public static (List<JourHoraireDto>? Jours, Dictionary<int, LectureJour> Erreurs) Lire(IEnumerable<JourSaisie> semaine)
    {
        var jours = new List<JourHoraireDto>();
        var erreurs = new Dictionary<int, LectureJour>();
        foreach (var j in semaine)
        {
            var l = j.Lire();
            if (l.Erreur is not null) erreurs[j.Jour] = l;
            else if (l.Plages.Count > 0) jours.Add(new JourHoraireDto(j.Jour, l.Plages));
        }
        return erreurs.Count > 0 ? (null, erreurs) : (jours, erreurs);
    }

    /// <summary>Même horaire sur chaque jour ouvré (dimanche à jeudi) que celui de la source.</summary>
    public static void CopierSurOuvres(IReadOnlyList<JourSaisie> semaine, int jourSource)
    {
        var source = semaine.First(j => j.Jour == jourSource);
        foreach (var j in semaine.Where(j => j.Jour != jourSource && Ouvres.Contains(j.Jour))) j.CopierDe(source);
    }

    /// <summary>Une plage unique (horaire du contrôle interne) sur les sept jours.</summary>
    public static void RemplirTout(IReadOnlyList<JourSaisie> semaine, PlageHoraireDto plage)
    {
        foreach (var j in semaine)
        {
            j.Ferme = false;
            for (var i = 0; i < JourSaisie.Plages; i++) (j.Debut[i], j.Fin[i]) = i == 0 ? (HeureVitrine.Format(plage.DebutMin), HeureVitrine.Format(plage.FinMin)) : ("", "");
        }
    }

    /// <summary>
    /// Plage qui passe minuit (ex. 20:00 à 02:00) coupée en deux : fin à 24:00 ce jour-là, début à 00:00 le jour suivant (la semaine est
    /// cyclique : le samedi se prolonge sur le dimanche). Renvoie le message d'un refus (jour suivant sans place), sinon null.
    /// </summary>
    public static string? CouperAMinuit(IReadOnlyList<JourSaisie> semaine, int jour, int plage)
    {
        var j = semaine.First(x => x.Jour == jour);
        if (!HeureVitrine.TryLire(j.Debut[plage], out var debut) || !HeureVitrine.TryLire(j.Fin[plage], out var fin) || fin > debut || fin == 0)
            return "Cette plage ne passe pas minuit.";
        var suivant = semaine.First(x => x.Jour == jour % 7 + 1);
        // Le lendemain commence par la suite de la nuit ; ses plages déjà saisies passent après
        var anciennes = suivant.Ferme ? [] : Enumerable.Range(0, JourSaisie.Plages).Where(i => suivant.Debut[i].Trim() != "" || suivant.Fin[i].Trim() != "")
            .Select(i => (suivant.Debut[i], suivant.Fin[i])).ToList();
        if (anciennes.Count >= JourSaisie.Plages) return $"{Nom(suivant.Jour)} a déjà {JourSaisie.Plages} plages : libérez-en une avant de couper à minuit.";
        suivant.Ferme = false;
        var nouvelles = new List<(string, string)> { ("00:00", HeureVitrine.Format(fin)) };
        nouvelles.AddRange(anciennes);
        for (var i = 0; i < JourSaisie.Plages; i++) (suivant.Debut[i], suivant.Fin[i]) = i < nouvelles.Count ? nouvelles[i] : ("", "");
        j.Fin[plage] = HeureVitrine.Format(HeureVitrine.Minuit);
        return null;
    }
}

/// <summary>
/// Saisie en cours de l'écran Tracodex Qarib (semaine type, jours fériés, fiche), gardée par l'écran quand on change de rubrique : rien n'est
/// perdu en passant de « Horaires » à « Fiche publique ». Chaque partie n'est relue qu'après SON enregistrement réussi : un refus (ou
/// l'enregistrement de l'autre partie) ne vide jamais ce qui est saisi.
/// </summary>
public sealed class SaisieVitrine
{
    public List<JourSaisie> Semaine { get; private set; } = SemaineVitrine.Depuis(null);
    public string Feries { get; set; } = "ferme";
    public string Nom { get; set; } = "";
    public string Adresse { get; set; } = "";
    public string Telephone1 { get; set; } = "";
    public string Telephone2 { get; set; } = "";

    public void ChargerHoraires(VitrineLocaleDto d)
    {
        Semaine = SemaineVitrine.Depuis(d.Jours);
        Feries = d.Feries == "normal" ? "normal" : "ferme";
    }

    public void ChargerFiche(VitrineLocaleDto d) =>
        (Nom, Adresse, Telephone1, Telephone2) = (d.Fiche.NomPublic ?? "", d.Fiche.AdressePublique ?? "", d.Fiche.Telephone1 ?? "", d.Fiche.Telephone2 ?? "");

    public FichePubliqueDto Fiche => new(Nom, Adresse, Telephone1, Telephone2);
}

/// <summary>Dernière action d'accord faite sur ce poste (Tracodex Qarib).</summary>
public enum ActionAccordVitrine { Aucune, Accord, Retrait }

/// <summary>
/// Suivi d'un accord ou d'un retrait réussi sur le poste, jusqu'à ce que le serveur central le confirme. La synchronisation montante livre
/// l'accord au central avec un délai : l'état relu juste après (et gardé jusqu'à 5 minutes par l'API) dit encore « accord manquant » (ou
/// « visible » après un retrait). Tant que l'état relu ne montre pas l'effet de l'action, l'écran affiche un message d'attente au lieu de cet
/// état dépassé. Jamais bloquant : au bout de <see cref="DureeMax"/> le suivi s'arrête et l'état relu est montré tel quel.
/// La confirmation se lit dans le contenu de la réponse (pas d'horloge comparée au serveur : pas de dérive d'horloge possible).
/// </summary>
public sealed class SuiviAccordVitrine
{
    public static readonly TimeSpan DureeMax = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan Intervalle = TimeSpan.FromSeconds(15);

    public ActionAccordVitrine Action { get; private set; }
    private DateTimeOffset depuis;

    /// <summary>Après un accord ou un retrait réussi (<paramref name="accordDonne"/> : l'accord est présent dans la vitrine relue).</summary>
    public void Demarrer(bool accordDonne, DateTimeOffset maintenant) =>
        (Action, depuis) = (accordDonne ? ActionAccordVitrine.Accord : ActionAccordVitrine.Retrait, maintenant);

    public void Arreter() => Action = ActionAccordVitrine.Aucune;

    /// <summary>Vrai tant que le central n'a pas confirmé l'action (et que le délai maximal n'est pas dépassé).</summary>
    public bool EnAttente(EtatVitrinePosteDto? etat, DateTimeOffset maintenant)
    {
        if (Action == ActionAccordVitrine.Aucune) return false;
        if (maintenant - depuis > DureeMax) { Action = ActionAccordVitrine.Aucune; return false; }
        if (etat is null || !etat.Disponible) return true;                // central injoignable : on ne sait pas encore
        if (!etat.ServiceOuvert) { Action = ActionAccordVitrine.Aucune; return false; }   // service fermé : l'état dit déjà la vérité utile
        var confirme = Action == ActionAccordVitrine.Accord
            ? etat.Publiee || etat.Motif is not ("sans_accord" or "charte_ancienne")
            : !etat.Publiee;
        if (confirme) Action = ActionAccordVitrine.Aucune;
        return !confirme;
    }

    public string Message => Action == ActionAccordVitrine.Retrait
        ? "retrait enregistré — en cours de prise en compte par le serveur central."
        : "accord enregistré — envoi au serveur central en cours.";
}
