using Pharma.Domain.Commun;

namespace Pharma.Domain.Ventes;

/// <summary>Boîte identifiée ouverte pour la vente au détail (statut « entamee ») et ses unités restantes.</summary>
public sealed record BoiteEntamee(long Id, int Restantes);

/// <summary>
/// Unités prises dans une source : une boîte identifiée (BoiteId) ou les boîtes sans identité du lot (BoiteId null). Ouverte : boîte
/// entière ouverte pour cette prise. RestantesApres : unités restantes de la boîte identifiée après la prise (null sans identité).
/// </summary>
public sealed record PriseDetail(long? BoiteId, int Unites, bool Ouverte, int? RestantesApres);

/// <summary>Stock d'unités d'un lot au moment d'une vente au détail, boîtes identifiées comprises.</summary>
/// <param name="BoitesEntieres">lot.quantite_disponible (boîtes entières, identifiées ou non).</param>
/// <param name="BoitesEntieresIdentifiees">Boîtes identifiées du lot encore « en_stock ».</param>
/// <param name="UnitesEntamees">lot.unites_entamees (boîtes ouvertes, identifiées ou non).</param>
/// <param name="Entamees">Boîtes identifiées ouvertes du lot, avec leurs unités restantes.</param>
public sealed record StockUnites(int BoitesEntieres, int BoitesEntieresIdentifiees, int UnitesEntamees, IReadOnlyList<BoiteEntamee> Entamees)
{
    /// <summary>Unités des boîtes ouvertes sans identité (unités entamées moins celles des boîtes identifiées ouvertes).</summary>
    public int UnitesSansIdentite => Math.Max(0, UnitesEntamees - Entamees.Sum(b => b.Restantes));

    /// <summary>Boîtes entières sans identité (boîtes entières moins les identifiées en stock).</summary>
    public int BoitesSansIdentite => Math.Max(0, BoitesEntieres - BoitesEntieresIdentifiees);
}

/// <summary>
/// Vente au détail avec boîtes identifiées (script 257, décision du titulaire du 2026-12-15) : une boîte identifiée ouverte est marquée
/// « ouverte au détail » avec ses unités vendues et restantes, mise à jour à chaque vente jusqu'à épuisement (elle passe alors « vendue »).
/// Le vendeur scanne la boîte qu'il ouvre ; sans scan, seule une boîte sans identité peut être ouverte.
/// </summary>
public static class RegleBoitesDetail
{
    /// <summary>
    /// Sources des unités vendues, dans l'ordre : la boîte scannée (ouverte si elle était entière), les unités sans identité déjà
    /// entamées, les boîtes identifiées déjà ouvertes (la plus ancienne d'abord), puis des boîtes entières sans identité.
    /// Refus si le lot n'a plus assez d'unités, ou s'il faut ouvrir une boîte identifiée qui n'a pas été scannée.
    /// </summary>
    /// <param name="boiteScannee">Boîte identifiée scannée pour cette ligne : (Id, EnStock) ; EnStock : entière, sinon déjà ouverte.</param>
    public static IReadOnlyList<PriseDetail> Repartir(int unites, int contenance, StockUnites stock, (long Id, bool EnStock)? boiteScannee = null)
    {
        if (unites <= 0) throw new RegleMetierException("La quantité doit être d’au moins une unité.", RegleVenteDetail.ChampDetail);
        if (contenance < RegleVenteDetail.ContenanceMinimum) throw new ArgumentOutOfRangeException(nameof(contenance));
        var prises = new List<PriseDetail>();
        var reste = unites;

        if (boiteScannee is { } scan)
        {
            if (scan.EnStock)
            {
                if (stock.BoitesEntieres < 1)
                    throw new RegleMetierException("La boîte scannée n’est plus comptée en stock dans ce lot : rescannez le produit.", RegleVenteDetail.ChampDetail);
                var prises1 = Math.Min(reste, contenance);
                prises.Add(new PriseDetail(scan.Id, prises1, true, contenance - prises1));
                reste -= prises1;
            }
            else
            {
                var ouverte = stock.Entamees.FirstOrDefault(b => b.Id == scan.Id)
                              ?? throw new RegleMetierException("La boîte scannée n’est ni en stock ni ouverte au détail dans ce lot.", RegleVenteDetail.ChampDetail);
                var prises1 = Math.Min(reste, ouverte.Restantes);
                prises.Add(new PriseDetail(ouverte.Id, prises1, false, ouverte.Restantes - prises1));
                reste -= prises1;
            }
        }

        if (reste > 0 && stock.UnitesSansIdentite > 0)
        {
            var p = Math.Min(reste, stock.UnitesSansIdentite);
            prises.Add(new PriseDetail(null, p, false, null));
            reste -= p;
        }

        foreach (var b in stock.Entamees.Where(b => b.Id != boiteScannee?.Id).OrderBy(b => b.Id))
        {
            if (reste == 0) break;
            var p = Math.Min(reste, b.Restantes);
            prises.Add(new PriseDetail(b.Id, p, false, b.Restantes - p));
            reste -= p;
        }

        var entieresSansIdentite = stock.BoitesSansIdentite;
        while (reste > 0 && entieresSansIdentite > 0)
        {
            var p = Math.Min(reste, contenance);
            prises.Add(new PriseDetail(null, p, true, null));
            reste -= p;
            entieresSansIdentite--;
        }

        if (reste > 0)
        {
            var scanneeEnStock = boiteScannee is { EnStock: true } ? 1 : 0;
            if (stock.BoitesEntieresIdentifiees - scanneeEnStock > 0)
                throw new RegleMetierException(
                    "Lot suivi à la boîte : scannez la boîte que vous ouvrez pour la vendre au détail (une boîte ouverte par ligne).",
                    RegleVenteDetail.ChampDetail);
            var dispo = RegleVenteDetail.UnitesDisponibles(stock.BoitesEntieres, stock.UnitesEntamees, contenance);
            throw new RegleMetierException($"Stock insuffisant : {dispo} unité(s) disponible(s) dans ce lot, {unites} demandée(s).",
                RegleVenteDetail.ChampDetail);
        }
        return prises;
    }

    /// <summary>
    /// Unités retirées des boîtes ouvertes (écart d'inventaire négatif, unités périmées ou cassées) : les unités sans identité d'abord,
    /// puis les boîtes identifiées ouvertes, la plus ancienne d'abord. Au plus les unités entamées du lot.
    /// </summary>
    public static IReadOnlyList<PriseDetail> Retirer(int unites, int unitesEntamees, IReadOnlyList<BoiteEntamee> entamees)
    {
        if (unites <= 0) return [];
        if (unites > unitesEntamees)
            throw new RegleMetierException($"{unitesEntamees} unité(s) entamée(s) dans ce lot, {unites} à retirer.", RegleVenteDetail.ChampDetail);
        var stock = new StockUnites(0, 0, unitesEntamees, entamees);
        var prises = new List<PriseDetail>();
        var reste = unites;
        if (stock.UnitesSansIdentite > 0)
        {
            var p = Math.Min(reste, stock.UnitesSansIdentite);
            prises.Add(new PriseDetail(null, p, false, null));
            reste -= p;
        }
        foreach (var b in entamees.OrderBy(b => b.Id))
        {
            if (reste == 0) break;
            var p = Math.Min(reste, b.Restantes);
            prises.Add(new PriseDetail(b.Id, p, false, b.Restantes - p));
            reste -= p;
        }
        return prises;
    }

    /// <summary>Texte de l'historique d'une boîte : « 3 unité(s) vendue(s) au détail, 27 restante(s) sur 30 ».</summary>
    public static string Historique(int unites, int restantes, int contenance) =>
        $"{unites} unité(s) vendue(s) au détail, {restantes} restante(s) sur {contenance}{(restantes == 0 ? " : boîte épuisée" : "")}";
}
