using System.Text.RegularExpressions;
using Pharma.Shared.Vitrine;

namespace Pharma.Vitrine.Ingestion;

/// <summary>
/// Contrôles de contenu d'un instantané « vitrine-v1 » (plan P0 § 6.1, dernier contrôle avant l'écriture) : bornes, valeurs fermées,
/// identifiants uniques, communes et wilayas connues, textes d'une ligne sans balise ni caractère de contrôle. Les messages ne
/// reprennent jamais une valeur reçue (seulement la position : officines[3].nom…). Les 20 premières erreurs sont rendues.
/// </summary>
public static partial class ControleContenu
{
    public const int ErreursMax = 20;
    public const int OfficinesMax = 20_000;
    public const int GardesMax = 50_000;
    public const int CommunesMax = 2_000;
    public const int WilayasMax = 100;
    public const int FeriesMax = 200;
    public const int JournalProxyJoursMax = 3650;

    [GeneratedRegex("^[a-z2-7]{12}$")]
    public static partial Regex IdPublic();

    [GeneratedRegex("^0[0-9]{8,9}$")]
    private static partial Regex Telephone();

    [GeneratedRegex("^[0-9]{1,3}$")]
    private static partial Regex CodeWilaya();

    [GeneratedRegex("^[A-Za-z0-9._-]{1,40}$")]
    private static partial Regex Version();

    public static IReadOnlyList<string> Controler(InstantaneVitrineV1 i)
    {
        var e = new Erreurs();
        if (i.Format != FormatVitrineV1.Format) e.Ajouter("format : « vitrine-v1 » attendu");
        if (i.Numero < 1) e.Ajouter("numero : entier positif attendu");
        if (i.Etat is not (FormatVitrineV1.EtatOuverte or FormatVitrineV1.EtatFermee)) e.Ajouter("etat : « ouverte » ou « fermee » attendu");
        if (i.Fuseau != FormatVitrineV1.FuseauAlgerie) e.Ajouter("fuseau : « Africa/Algiers » attendu");
        if (i.Etat == FormatVitrineV1.EtatFermee && (i.Officines.Count > 0 || i.Gardes.Count > 0))
            e.Ajouter("etat fermee : officines et gardes doivent être vides");

        // Référentiel
        var r = i.Referentiel;
        if (!Version().IsMatch(r.Version)) e.Ajouter("referentiel.version : 1 à 40 caractères [A-Za-z0-9._-]");
        if (r.Wilayas.Count is 0 or > WilayasMax) e.Ajouter($"referentiel.wilayas : 1 à {WilayasMax} attendues");
        if (r.Communes.Count is 0 or > CommunesMax) e.Ajouter($"referentiel.communes : 1 à {CommunesMax} attendues");
        var wilayas = new HashSet<string>(StringComparer.Ordinal);
        for (var n = 0; n < r.Wilayas.Count; n++)
        {
            var w = r.Wilayas[n];
            if (!CodeWilaya().IsMatch(w.Code)) e.Ajouter($"referentiel.wilayas[{n}].code : 1 à 3 chiffres");
            if (!wilayas.Add(w.Code)) e.Ajouter($"referentiel.wilayas[{n}].code : en double");
            Texte(e, $"referentiel.wilayas[{n}].nom", w.Nom, 1, 100);
            if (w.NomAr is not null) Texte(e, $"referentiel.wilayas[{n}].nomAr", w.NomAr, 1, 100);
        }
        var communes = new HashSet<int>();
        for (var n = 0; n < r.Communes.Count; n++)
        {
            var c = r.Communes[n];
            if (c.Id is < 1 or > 999_999) e.Ajouter($"referentiel.communes[{n}].id : 1 à 999999");
            if (!communes.Add(c.Id)) e.Ajouter($"referentiel.communes[{n}].id : en double");
            if (!wilayas.Contains(c.Wilaya)) e.Ajouter($"referentiel.communes[{n}].wilaya : wilaya inconnue");
            Texte(e, $"referentiel.communes[{n}].nom", c.Nom, 1, 100);
            if (c.NomAr is not null) Texte(e, $"referentiel.communes[{n}].nomAr", c.NomAr, 1, 100);
            // Algérie : latitude 18 à 38, longitude −9 à 12 (bornes larges)
            if (!double.IsFinite(c.Lat) || c.Lat is < 18 or > 38) e.Ajouter($"referentiel.communes[{n}].lat : hors de l'Algérie");
            if (!double.IsFinite(c.Lon) || c.Lon is < -9 or > 12) e.Ajouter($"referentiel.communes[{n}].lon : hors de l'Algérie");
        }
        for (var n = 0; n < r.Communes.Count; n++)
            if (r.Communes[n].Daira is { } d && !communes.Contains(d)) e.Ajouter($"referentiel.communes[{n}].daira : commune chef-lieu inconnue");

        // Fériés
        if (i.Feries.Count > FeriesMax) e.Ajouter($"feries : {FeriesMax} au plus");
        var jours = new HashSet<DateOnly>();
        for (var n = 0; n < i.Feries.Count; n++)
        {
            var f = i.Feries[n];
            if (!jours.Add(f.Jour)) e.Ajouter($"feries[{n}].jour : en double");
            Texte(e, $"feries[{n}].fr", f.Fr, 1, 100);
            Texte(e, $"feries[{n}].ar", f.Ar, 1, 100);
            Texte(e, $"feries[{n}].en", f.En, 1, 100);
        }

        // Officines
        if (i.Officines.Count > OfficinesMax) e.Ajouter($"officines : {OfficinesMax} au plus");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var n = 0; n < i.Officines.Count; n++)
        {
            var o = i.Officines[n];
            var p = $"officines[{n}]";
            if (!IdPublic().IsMatch(o.Id)) e.Ajouter(p + ".id : 12 caractères [a-z2-7]");
            if (!ids.Add(o.Id)) e.Ajouter(p + ".id : en double");
            Texte(e, p + ".nom", o.Nom, 2, 120);
            Texte(e, p + ".adresse", o.Adresse, 1, 300);
            if (o.Telephones.Count is < 1 or > 2) e.Ajouter(p + ".telephones : 1 ou 2 numéros");
            for (var t = 0; t < o.Telephones.Count; t++)
                if (!Telephone().IsMatch(o.Telephones[t])) e.Ajouter($"{p}.telephones[{t}] : 9 ou 10 chiffres commençant par 0");
            if (!communes.Contains(o.Commune)) e.Ajouter(p + ".commune : commune inconnue");
            if (o.Feries is not (FormatVitrineV1.FeriesFerme or FormatVitrineV1.FeriesNormal)) e.Ajouter(p + ".feries : « ferme » ou « normal »");
            if (o.Semaine.Count > 7) e.Ajouter(p + ".semaine : 7 jours au plus");
            var joursSemaine = new HashSet<int>();
            for (var j = 0; j < o.Semaine.Count; j++)
            {
                var jour = o.Semaine[j];
                if (jour.Jour is < 1 or > 7) e.Ajouter($"{p}.semaine[{j}].jour : 1 à 7");
                if (!joursSemaine.Add(jour.Jour)) e.Ajouter($"{p}.semaine[{j}].jour : en double");
                Plages(e, $"{p}.semaine[{j}].plages", jour.Plages, 1);
            }
            if (o.Exceptions.Count > 60) e.Ajouter(p + ".exceptions : 60 au plus");
            for (var x = 0; x < o.Exceptions.Count; x++)
            {
                var ex = o.Exceptions[x];
                var px = $"{p}.exceptions[{x}]";
                if (ex.Au < ex.Du) e.Ajouter(px + " : au avant du");
                if (ex.Au.DayNumber - ex.Du.DayNumber > 60) e.Ajouter(px + " : 60 jours au plus");
                if (ex.Nature == FormatVitrineV1.NatureFermee) { if (ex.Plages.Count != 0) e.Ajouter(px + ".plages : vides pour « fermee »"); }
                else if (ex.Nature == FormatVitrineV1.NatureHoraires) Plages(e, px + ".plages", ex.Plages, 1);
                else e.Ajouter(px + ".nature : « fermee » ou « horaires »");
                for (var y = 0; y < x; y++)
                    if (o.Exceptions[y].Du <= ex.Au && ex.Du <= o.Exceptions[y].Au) { e.Ajouter(px + " : recouvre une autre exception"); break; }
            }
        }

        // Gardes
        if (i.Gardes.Count > GardesMax) e.Ajouter($"gardes : {GardesMax} au plus");
        for (var n = 0; n < i.Gardes.Count; n++)
        {
            var g = i.Gardes[n];
            var p = $"gardes[{n}]";
            if (g.Officine is not null && !ids.Contains(g.Officine)) e.Ajouter(p + ".officine : officine non publiée dans l'instantané");
            Texte(e, p + ".nom", g.Nom, 2, 120);
            if (g.Adresse is not null) Texte(e, p + ".adresse", g.Adresse, 1, 300);
            if (g.Telephone is not null && !Telephone().IsMatch(g.Telephone)) e.Ajouter(p + ".telephone : 9 ou 10 chiffres commençant par 0");
            if (!communes.Contains(g.Commune)) e.Ajouter(p + ".commune : commune inconnue");
            if (g.Type is not (FormatVitrineV1.GardeNuit or FormatVitrineV1.GardeWeekEnd or FormatVitrineV1.GardeFerie))
                e.Ajouter(p + ".type : « nuit », « week_end » ou « ferie »");
            if (g.Zone is not (FormatVitrineV1.ZoneCommune or FormatVitrineV1.ZoneWilaya)) e.Ajouter(p + ".zone : « commune » ou « wilaya »");
            if (g.Fin <= g.Debut) e.Ajouter(p + " : fin avant le début");
            if (g.Fin - g.Debut > TimeSpan.FromDays(9)) e.Ajouter(p + " : 9 jours au plus");
        }

        Mentions(e, i.Mentions);
        return e.Liste;
    }

    /// <summary>Mentions légales : toutes facultatives (null = « À COMPLÉTER ») ; sinon une ligne bornée, sans balise ; courriels avec « @ » ; journal de 1 à 3650 jours.</summary>
    private static void Mentions(Erreurs e, MentionsVitrineV1 m)
    {
        Facultatif(e, "mentions.editeur.raisonSociale", m.Editeur.RaisonSociale, 120);
        Facultatif(e, "mentions.editeur.formeJuridique", m.Editeur.FormeJuridique, 60);
        Facultatif(e, "mentions.editeur.adresse", m.Editeur.Adresse, 300);
        Facultatif(e, "mentions.editeur.rc", m.Editeur.Rc, 60);
        Facultatif(e, "mentions.editeur.nif", m.Editeur.Nif, 60);
        Facultatif(e, "mentions.editeur.directeur", m.Editeur.Directeur, 120);
        Facultatif(e, "mentions.editeur.telephone", m.Editeur.Telephone, 60);
        Facultatif(e, "mentions.editeur.courriel", m.Editeur.Courriel, 120, courriel: true);
        Facultatif(e, "mentions.hebergeur.nom", m.Hebergeur.Nom, 120);
        Facultatif(e, "mentions.hebergeur.adresse", m.Hebergeur.Adresse, 300);
        Facultatif(e, "mentions.hebergeur.telephone", m.Hebergeur.Telephone, 60);
        Facultatif(e, "mentions.droits.adresse", m.Droits.Adresse, 300);
        Facultatif(e, "mentions.droits.courriel", m.Droits.Courriel, 120, courriel: true);
        if (m.JournalProxyJours is < 1 or > JournalProxyJoursMax) e.Ajouter($"mentions.journalProxyJours : 1 à {JournalProxyJoursMax}");
    }

    private static void Facultatif(Erreurs e, string chemin, string? valeur, int max, bool courriel = false)
    {
        if (valeur is null) return;
        Texte(e, chemin, valeur, 1, max);
        if (courriel && valeur.IndexOf('@') is var a && (a < 1 || a == valeur.Length - 1)) e.Ajouter(chemin + " : « @ » entouré de texte attendu");
    }

    private static void Plages(Erreurs e, string chemin, IReadOnlyList<IReadOnlyList<int>> plages, int minimum)
    {
        if (plages.Count < minimum || plages.Count > 3) { e.Ajouter(chemin + $" : {minimum} à 3 plages"); return; }
        var precedenteFin = -1;
        for (var n = 0; n < plages.Count; n++)
        {
            var p = plages[n];
            if (p.Count != 2) { e.Ajouter($"{chemin}[{n}] : paire [début, fin] attendue"); return; }
            if (p[0] is < 0 or > 1439 || p[1] is < 1 or > 1440 || p[1] <= p[0]) e.Ajouter($"{chemin}[{n}] : 0 ≤ début < fin ≤ 1440");
            if (p[0] < precedenteFin) e.Ajouter($"{chemin}[{n}] : plages qui se chevauchent");
            precedenteFin = p[1];
        }
    }

    /// <summary>Texte d'une ligne : longueur bornée, ni balise, ni caractère de contrôle, ni espace en bord.</summary>
    private static void Texte(Erreurs e, string chemin, string valeur, int min, int max)
    {
        if (valeur.Length < min || valeur.Length > max) { e.Ajouter($"{chemin} : {min} à {max} caractères"); return; }
        if (valeur.AsSpan().IndexOfAny('<', '>') >= 0) e.Ajouter(chemin + " : balise interdite");
        foreach (var c in valeur)
            if (char.IsControl(c) || (int)c is 0x2028 or 0x2029 or 0x202D or 0x202E) { e.Ajouter(chemin + " : caractère de contrôle interdit"); break; }
        if (valeur != valeur.Trim()) e.Ajouter(chemin + " : espaces en bord interdits");
    }

    private sealed class Erreurs
    {
        public List<string> Liste { get; } = [];
        public void Ajouter(string message) { if (Liste.Count < ErreursMax) Liste.Add(message); }
    }
}
