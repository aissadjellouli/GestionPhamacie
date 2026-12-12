namespace Pharma.Cloud.Web.Donnees;

/// <summary>Un niveau du fil d'Ariane : libellé et adresse relative (balise base « / ») ; sans adresse, c'est la page courante.</summary>
public sealed record Miette(string Libelle, string? Adresse);

/// <summary>
/// Fil d'Ariane et onglet actif du menu du titulaire (proposition de design n° 4, décision du titulaire du 2026-11-29). Règle pure,
/// testée : le fil se déduit du chemin de la page, jamais d'un texte saisi (seuls un identifiant d'officine valide et une page de la
/// liste fermée sont repris). Le nom de l'officine vient de la base (rattachement du compte), jamais de l'adresse.
/// </summary>
public static class FilAriane
{
    public const string OngletMesOfficines = "mes-officines";
    public const string OngletReseaux = "reseaux";

    /// <summary>Pages d'une officine qui relèvent du menu « Réseaux » (script central 047 : …/reseaux, …/charte ; 049 : …/entraide,
    /// …/entraide-liste ; 053 : …/entraide-votes).</summary>
    private static readonly string[] PagesReseaux = ["reseaux", "charte", "entraide", "entraide-liste", "entraide-votes"];

    /// <summary>Pages d'une officine qui portent un fil d'Ariane (liste fermée) ; « retirer » garde son propre bouton « Annuler ».</summary>
    private static readonly string[] PagesAvecFil = [.. PagesReseaux, "referentiels", "journal", "ordres", "gardes", "relations", "demandes-recues", "echanges", "echange-imprimable", "reglements", "demander", "demandes-envoyees"];

    /// <summary>Onglet du menu du titulaire à marquer actif : « reseaux », « mes-officines », ou null (autre onglet ou autre page).</summary>
    public static string? Onglet(string? chemin)
    {
        var morceaux = Morceaux(chemin);
        if (morceaux.Length == 0) return OngletMesOfficines;
        if (Egal(morceaux[0], "reseaux")) return morceaux.Length == 1 ? OngletReseaux : null;
        // Script central 063 : tableau de garde du responsable de zone, rangé sous « Mes officines »
        if (Egal(morceaux[0], "gardes")) return morceaux.Length == 1 ? OngletMesOfficines : null;
        if (!Egal(morceaux[0], "mes-officines")) return null;
        return morceaux.Length == 3 && Officine(morceaux) is not null && PagesReseaux.Contains(morceaux[2].ToLowerInvariant(), StringComparer.Ordinal)
            ? OngletReseaux
            : OngletMesOfficines;
    }

    /// <summary>Identifiant d'officine du chemin « mes-officines/{uuid}[/page] » ; null si le chemin n'en porte pas (ou un faux).</summary>
    public static Guid? Officine(string? chemin) => Officine(Morceaux(chemin));

    private static Guid? Officine(string[] morceaux) =>
        morceaux.Length is 2 or 3 && Egal(morceaux[0], "mes-officines") && Guid.TryParseExact(morceaux[1], "D", out var id) ? id : null;

    /// <summary>Niveaux du fil pour la page, du plus haut au courant ; liste vide si la page n'en porte pas (connexion, vue d'ensemble…).
    /// <paramref name="nomOfficine"/> : nom lu en base ; absent, « Cette officine ».</summary>
    public static IReadOnlyList<Miette> Construire(string? chemin, string? nomOfficine)
    {
        var morceaux = Morceaux(chemin);
        var mes = new Miette("Mes officines", "mes-officines");
        // Refonte du central (lot 2) : « Réseaux » est un domaine de l'en-tête, son écran d'arrivée ne porte pas de fil
        if (Officine(morceaux) is not { } id) return [];
        var officine = new Miette(string.IsNullOrWhiteSpace(nomOfficine) ? "Cette officine" : nomOfficine.Trim(), $"mes-officines/{id:D}");
        if (morceaux.Length == 2) return [mes, officine with { Adresse = null }];
        var page = morceaux[2].ToLowerInvariant();
        if (!PagesAvecFil.Contains(page, StringComparer.Ordinal)) return [];
        var reseaux = new Miette("Réseaux", $"mes-officines/{id:D}/reseaux");
        var entraide = new Miette("Réseaux d'entraide", $"mes-officines/{id:D}/entraide");
        return page switch
        {
            "reseaux" => [mes, officine, reseaux with { Adresse = null }],
            "charte" => [mes, officine, reseaux, new("Charte", null)],
            "entraide" => [mes, officine, reseaux, entraide with { Adresse = null }],
            "entraide-liste" => [mes, officine, reseaux, entraide, new("Réseaux publics", null)],
            "entraide-votes" => [mes, officine, reseaux, entraide, new("Votes et plaintes", null)],
            "referentiels" => [mes, officine, new("Référentiels", null)],
            "journal" => [mes, officine, new("Journal des accès", null)],
            "gardes" => [mes, officine, new("Pharmacies de garde", null)],
            "relations" => [mes, officine, new("Mises en relation", null)],
            "demandes-recues" => [mes, officine, new("Demandes reçues de confrères", null)],
            "echanges" => [mes, officine, new("Échanges avec les confrères", null)],
            "reglements" => [mes, officine, new("Règlements avec les confrères", null)],
            "demander" => [mes, officine, new("Demander à un confrère", null)],
            "demandes-envoyees" => [mes, officine, new("Demandes envoyées", null)],
            "echange-imprimable" => [mes, officine, new("Échanges avec les confrères", $"mes-officines/{id:D}/echanges"), new("Échange à imprimer", null)],
            _ => [mes, officine, new("Ordres", null)],
        };
    }

    private static string[] Morceaux(string? chemin) => (chemin ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static bool Egal(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Noms des officines du compte, gardés en MÉMOIRE 5 minutes par session (le fil d'Ariane les affiche sur chaque page d'une officine :
/// sans cette mémoire, chaque page rappellerait la liste des officines et la noterait au journal). Jamais en base, jamais sur disque ;
/// une session ne voit que les officines que la base lui a rendues.
/// </summary>
public sealed class NomsOfficines(TimeProvider horloge)
{
    private static readonly TimeSpan Duree = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DelaiRelecture = TimeSpan.FromSeconds(30);
    private const int Plafond = 500;

    private sealed record Entree(IReadOnlyDictionary<Guid, InfoOfficine> Noms, DateTimeOffset Charge);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, Entree> parSession = new();

    /// <summary>Nom de l'officine pour la session ; la liste est relue (une fois par 30 secondes au plus) si l'officine y manque.</summary>
    public async Task<string?> ObtenirAsync(long session, Guid officine, Func<CancellationToken, Task<IReadOnlyDictionary<Guid, string>>> charger, CancellationToken ct) =>
        (await ObtenirInfoAsync(session, officine,
            async c => (IReadOnlyDictionary<Guid, InfoOfficine>)(await charger(c)).ToDictionary(x => x.Key, x => new InfoOfficine(x.Value, "")), ct))?.Nom;

    /// <summary>Refonte du central (lot 4) : nom ET droits du compte sur l'officine (menu des rubriques de l'officine selon les droits),
    /// même mémoire de 5 minutes : la liste n'est pas relue (ni notée au journal) à chaque page.</summary>
    public async Task<InfoOfficine?> ObtenirInfoAsync(long session, Guid officine, Func<CancellationToken, Task<IReadOnlyDictionary<Guid, InfoOfficine>>> charger, CancellationToken ct)
    {
        var maintenant = horloge.GetUtcNow();
        if (parSession.TryGetValue(session, out var e) && maintenant - e.Charge < Duree)
        {
            if (e.Noms.TryGetValue(officine, out var nom)) return nom;
            if (maintenant - e.Charge < DelaiRelecture) return null;
        }
        var noms = await charger(ct);
        if (parSession.Count >= Plafond)
            foreach (var (cle, v) in parSession) if (maintenant - v.Charge >= Duree) parSession.TryRemove(cle, out _);
        if (parSession.Count >= Plafond) parSession.Clear();
        parSession[session] = new Entree(noms, maintenant);
        return noms.TryGetValue(officine, out var trouve) ? trouve : null;
    }

    /// <summary>Oublie les noms de la session (fin de session).</summary>
    public void Oublier(long session) => parSession.TryRemove(session, out _);
}

/// <summary>Nom de l'officine et droits du compte sur elle (« consulter,journal_acces,ordres,reseaux »), lus en base ; officine de la version
/// légère (sous-lot 1c : menu réduit à sa fiche, sans « Retirer »).</summary>
public sealed record InfoOfficine(string Nom, string Droits, bool Legere = false)
{
    public bool A(string droit) => Droits.Split(',').Contains(droit, StringComparer.Ordinal);
}
