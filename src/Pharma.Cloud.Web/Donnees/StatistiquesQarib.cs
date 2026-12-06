namespace Pharma.Cloud.Web.Donnees;

// ---- Tracodex Qarib, statistiques de l'éditeur (lot 4, script central 100) : lecture typée de cloud_ecran_patient_statistiques ----
// La base ne rend que des agrégats : jamais d'officine nommée, d'employé ni de pseudonyme. Seuil d'anonymat k = 5 officines appliqué par la base :
// statut « insuffisant » = aucune autre ligne. Ici, aucune règle : seulement la mise en forme des lignes (section, cle, libelle, indicateur, officines, debut, nombre, montant).

/// <summary>Une valeur de l'entonnoir, d'un rejet (Cle = motif, Libelle = indicateur « non_conforme » ou « declinee ») ou d'une annulation : nombre et, pour une annulation ou une échéance, le montant annoncé non vendu (indicatif, jamais une perte).</summary>
public sealed record CompteStatQarib(string Cle, string Libelle, long Nombre, decimal Montant);

/// <summary>Une wilaya (code ET nom) ; code vide = « Autres wilayas » (regroupement des wilayas sous le seuil).</summary>
public sealed record LigneWilayaStatQarib(string Code, string Nom, int Officines, long Recues, long Retirees, long Annulees)
{
    /// <summary>« 16 · Alger », jamais le code seul quand le nom est connu ; « Autres wilayas » sans code.</summary>
    public string Affichage => PatientsLibelles.Wilaya(Code, Nom) is var w && Code.Length == 0 ? (Nom.Length > 0 ? Nom : "Autres wilayas") : w;
}

/// <summary>Un point de l'évolution : début de semaine ou de mois, indicateur, nombre et montant.</summary>
public sealed record PointStatQarib(DateOnly Debut, string Indicateur, long Nombre, decimal Montant);

/// <summary>Résultat de la lecture : statut « ok » ou « insuffisant » (moins de 5 officines : tout est masqué).</summary>
public sealed record StatistiquesQaribLues(string Statut, int Officines, DateOnly? DonneesDepuis, IReadOnlyList<CompteStatQarib> Entonnoir, IReadOnlyList<CompteStatQarib> Rejets,
    IReadOnlyList<CompteStatQarib> Annulations, IReadOnlyList<LigneWilayaStatQarib> Wilayas, IReadOnlyList<PointStatQarib> Evolution)
{
    public const string Ok = "ok", Insuffisant = "insuffisant";

    /// <summary>Indicateurs de l'entonnoir, dans l'ordre du parcours.</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> IndicateursEntonnoir =
    [
        ("recue", "Ordonnances reçues"), ("conforme", "Jugées conformes"), ("non_conforme", "Non conformes"), ("signalee", "Signalées"), ("declinee", "Déclinées à la réception"),
        ("reservee", "Réservées"), ("retiree", "Retirées"), ("annulee", "Annulées"), ("echue", "Échues sans retrait"),
    ];

    public static StatistiquesQaribLues Insuffisante { get; } = new(Insuffisant, 0, null, [], [], [], [], []);

    public bool Masquee => Statut != Ok;

    public CompteStatQarib? Compte(string cle) => Entonnoir.FirstOrDefault(c => c.Cle == cle);

    /// <summary>Lit les lignes de la base ; toute ligne d'une section inconnue est ignorée (jamais d'exception pour une donnée de plus).</summary>
    public static StatistiquesQaribLues Depuis(TableEcran t)
    {
        string statut = Insuffisant;
        var officines = 0;
        DateOnly? depuis = null;
        List<CompteStatQarib> entonnoir = [], rejets = [], annulations = [];
        List<PointStatQarib> evolution = [];
        var wilayas = new Dictionary<string, (string Nom, int Off, long Rec, long Ret, long Ann)>(StringComparer.Ordinal);
        foreach (var l in t.Lignes)
        {
            var section = t.Valeur(l, "section") as string;
            var cle = t.Valeur(l, "cle") as string ?? "";
            var libelle = t.Valeur(l, "libelle") as string ?? "";
            var indicateur = t.Valeur(l, "indicateur") as string ?? "";
            var nombre = Entier64(t.Valeur(l, "nombre"));
            var montant = t.Valeur(l, "montant") is decimal m ? m : 0m;
            switch (section)
            {
                case "statut": statut = cle == Ok ? Ok : Insuffisant; break;
                case "meta" when cle == "officines": officines = (int)Entier64(t.Valeur(l, "officines")); break;
                case "meta" when cle == "donnees_depuis": depuis = Date(t.Valeur(l, "debut")); break;
                case "entonnoir": entonnoir.Add(new(cle, libelle, nombre, montant)); break;
                case "rejet": rejets.Add(new(cle, indicateur, nombre, montant)); break;
                case "annulation": annulations.Add(new(cle, libelle, nombre, montant)); break;
                case "wilaya":
                    var (nom, off, rec, ret, ann) = wilayas.GetValueOrDefault(cle);
                    off = Math.Max(off, (int)Entier64(t.Valeur(l, "officines")));
                    switch (indicateur) { case "recue": rec = nombre; break; case "retiree": ret = nombre; break; case "annulee": ann = nombre; break; }
                    wilayas[cle] = (libelle.Length > 0 ? libelle : nom, off, rec, ret, ann);
                    break;
                case "evolution" when Date(t.Valeur(l, "debut")) is { } debut: evolution.Add(new(debut, indicateur, nombre, montant)); break;
            }
        }
        if (statut != Ok) return Insuffisante;
        return new(Ok, officines, depuis, entonnoir, rejets, annulations,
            wilayas.Select(w => new LigneWilayaStatQarib(w.Key, w.Value.Nom, w.Value.Off, w.Value.Rec, w.Value.Ret, w.Value.Ann)).OrderBy(w => w.Code.Length == 0).ThenBy(w => w.Code, StringComparer.Ordinal).ToList(),
            evolution.OrderBy(p => p.Debut).ToList());
    }

    private static long Entier64(object? v) => v switch { long n => n, int n => n, short n => n, decimal n => (long)n, _ => 0 };

    private static DateOnly? Date(object? v) => v switch { DateOnly d => d, DateTime d => DateOnly.FromDateTime(d), _ => null };
}

/// <summary>Issue d'une lecture : lecture réussie, session absente ou non éditeur (28000), ou paramètres refusés par la base (22023).</summary>
public sealed record ResultatStatistiquesQarib(string Etat, StatistiquesQaribLues? Lues, string? Message)
{
    public const string Lu = "lu", SessionAbsente = "session", ParametresInvalides = "parametres";
}

/// <summary>Contrôle des paramètres avant l'appel (même règles que la base : la base reste le dernier mot).</summary>
public static class FiltreStatistiquesQarib
{
    public const int JoursMax = 366;

    public static string? Valider(DateOnly du, DateOnly au, string? wilaya, string grain)
    {
        if (du > au) return "La date de début doit précéder la date de fin.";
        if (au.DayNumber - du.DayNumber + 1 > JoursMax) return $"La période ne peut pas dépasser {JoursMax} jours.";
        if (grain is not ("semaine" or "mois")) return "Le regroupement doit être « semaine » ou « mois ».";
        if (!string.IsNullOrEmpty(wilaya) && !(wilaya.Length == 2 && wilaya.All(char.IsAsciiDigit))) return "La wilaya se saisit avec son code à deux chiffres.";
        return null;
    }
}
