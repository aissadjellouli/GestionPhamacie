namespace Pharma.Desktop.Services;

/// <summary>
/// Recherche de l'accueil des Réglages (simplification S1, décision du titulaire du 2026-12-08) : l'employé tape ce qu'il veut régler
/// (« fond de caisse », « imprimante ») sans connaître le nom de l'écran. Comparaison sans majuscules ni accents (RechercheTexte) ;
/// chaque mot tapé doit être trouvé. Un onglet dont le nom contient tous les mots mène à lui (?rubrique=…) ; sinon l'écran.
/// </summary>
public static class RechercheReglages
{
    /// <summary>Écran des Réglages permis à l'employé, avec ses onglets (le premier est l'écran lui-même).</summary>
    public sealed record Ecran(string Theme, string Libelle, string Lien, string? MotsCles, IReadOnlyList<(string Id, string Libelle)> Onglets);

    /// <summary>Écran ou onglet trouvé ; Onglet : null pour l'écran entier.</summary>
    public sealed record Resultat(string Theme, string Ecran, string? Onglet, string Lien);

    /// <summary>Adresse d'un onglet : le premier est l'écran lui-même (admin/caisse), les autres admin/caisse?rubrique=…</summary>
    public static string LienOnglet(string lien, IReadOnlyList<(string Id, string Libelle)> onglets, string id) =>
        onglets.Count > 0 && onglets[0].Id == id ? lien : $"{lien}?rubrique={Uri.EscapeDataString(id)}";

    public static IReadOnlyList<Resultat> Chercher(IEnumerable<Ecran> ecrans, string? saisie)
    {
        var mots = (saisie ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(RechercheTexte.Normaliser).ToArray();
        if (mots.Length == 0) return [];
        bool Tous(params string?[] textes)
        {
            var texte = RechercheTexte.Normaliser(string.Join(' ', textes.Where(t => t is not null)));
            return mots.All(m => texte.Contains(m, StringComparison.Ordinal));
        }

        var res = new List<Resultat>();
        foreach (var e in ecrans)
        {
            var onglets = e.Onglets.Where(o => Tous(o.Libelle)).ToList();
            if (onglets.Count > 0 && !Tous(e.Libelle))
                res.AddRange(onglets.Select(o => new Resultat(e.Theme, e.Libelle, o.Libelle, LienOnglet(e.Lien, e.Onglets, o.Id))));
            else if (Tous([e.Theme, e.Libelle, e.MotsCles, .. e.Onglets.Select(o => o.Libelle)]))
                res.Add(new Resultat(e.Theme, e.Libelle, null, e.Lien));
        }
        return res;
    }
}
