using Pharma.Domain.Achats;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;

namespace Pharma.Domain.Stock;

public class Lot
{
    public long Id { get; init; }
    public long ProduitId { get; init; }
    public Produit? Produit { get; init; }
    public long ReceptionId { get; init; }
    public long FournisseurId { get; init; }
    public Fournisseur? Fournisseur { get; init; }
    public string NumeroLot { get; init; } = "";
    public DateOnly DatePeremption { get; init; }
    public int QuantiteDisponible { get; init; }
    /// <summary>Unités restantes des boîtes ouvertes pour la vente au détail (script 256), hors <see cref="QuantiteDisponible"/>.</summary>
    public int UnitesEntamees { get; init; }
    public decimal PrixAchatHt { get; init; }
    /// <summary>Prix public facturé du lot (vignette) ; null : prix public du catalogue.</summary>
    public decimal? Ppa { get; init; }
    public bool Bloque { get; init; }
    public string? MotifBlocage { get; init; }
    public bool DateAVerifier { get; init; }

    public bool EstPerime(DateOnly aujourdhui) => DatePeremption <= aujourdhui;

    public bool EstVendable(DateOnly aujourdhui) => RaisonNonVendable(aujourdhui) is null;

    /// <summary>Pourquoi ce lot ne peut pas être vendu (null s'il est vendable).</summary>
    public Stock.RaisonNonVendable? RaisonNonVendable(DateOnly aujourdhui) =>
        Bloque ? Stock.RaisonNonVendable.Bloque
        : EstPerime(aujourdhui) ? Stock.RaisonNonVendable.Perime
        : QuantiteDisponible <= 0 ? Stock.RaisonNonVendable.Epuise
        : null;

    /// <summary>Même règle que le déclencheur en base : refus clair avant d'envoyer la vente.</summary>
    public void VerifierVendable(DateOnly aujourdhui)
    {
        if (Bloque)
            throw new RegleMetierException($"Lot {NumeroLot} bloqué : {MotifBlocage ?? "sans motif"}.");
        if (EstPerime(aujourdhui))
            throw new RegleMetierException($"Lot {NumeroLot} périmé depuis le {DatePeremption:dd/MM/yyyy}.");
        if (QuantiteDisponible <= 0)
            throw new RegleMetierException($"Lot {NumeroLot} épuisé.");
    }

    /// <summary>
    /// Vente au détail (script 256) : lot ni bloqué ni périmé, avec des boîtes entières ou des unités entamées (une boîte ouverte suffit).
    /// </summary>
    public void VerifierVendableAuDetail(DateOnly aujourdhui)
    {
        if (Bloque)
            throw new RegleMetierException($"Lot {NumeroLot} bloqué : {MotifBlocage ?? "sans motif"}.");
        if (EstPerime(aujourdhui))
            throw new RegleMetierException($"Lot {NumeroLot} périmé depuis le {DatePeremption:dd/MM/yyyy}.");
        if (QuantiteDisponible <= 0 && UnitesEntamees <= 0)
            throw new RegleMetierException($"Lot {NumeroLot} épuisé.");
    }

    /// <summary>
    /// Lot servi au détail (script 256) : d'abord un lot dont une boîte est déjà ouverte (le moins de boîtes entamées possible), le plus
    /// proche de sa péremption ; sinon le lot FEFO. Jamais un lot bloqué, périmé ou épuisé.
    /// </summary>
    public static Lot? PourDetail(IEnumerable<Lot> lots, DateOnly aujourdhui) =>
        lots.Where(l => !l.Bloque && !l.EstPerime(aujourdhui) && (l.QuantiteDisponible > 0 || l.UnitesEntamees > 0))
            .OrderByDescending(l => l.UnitesEntamees > 0).ThenBy(l => l.DatePeremption).ThenBy(l => l.Id)
            .FirstOrDefault();

    /// <summary>Lot à servir en premier : celui qui expire le plus tôt (FEFO).</summary>
    public static Lot? Fefo(IEnumerable<Lot> lots, DateOnly aujourdhui) =>
        lots.Where(l => l.EstVendable(aujourdhui))
            .OrderBy(l => l.DatePeremption).ThenBy(l => l.Id)
            .FirstOrDefault();
}
