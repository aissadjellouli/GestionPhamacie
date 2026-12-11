using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Stock;

namespace Pharma.Application.Stock;

/// <summary>
/// Mouvement de stock d'un lot noté pendant son comptage (script 234) et qui change l'écart : il a eu lieu avant le dernier
/// enregistrement du compte de la ligne. Quantite : nette, signée (sortie négative, entrée positive). Reponse et Comptees : réponse de
/// l'employé, ou automatique quand toutes les boîtes sont identifiées (Automatique). Heure : heure locale de l'officine (HH:mm).
/// </summary>
public sealed record MouvementPendantComptage(
    long Id, long LigneId, long ProduitId, string Produit, string NumeroLot, int Quantite, IReadOnlyList<string> Types, string Heure,
    string? Reponse, int? Comptees, bool Automatique)
{
    public bool EnAttente => Reponse is null;
    public string Question => RegleMouvementsComptage.Question(Quantite, Types, Heure);
    /// <summary>Correction du compte de la ligne (0 tant que la question attend sa réponse).</summary>
    public int Correction => Comptees is { } c ? RegleMouvementsComptage.Correction(Quantite, c) : 0;
}

public interface IMouvementsComptage
{
    /// <summary>
    /// Mouvements notés sur les lignes de l'inventaire avant leur dernier compte. Boîtes toutes identifiées et pas de réponse : réponse
    /// automatique calculée (sortie : comptées celles scannées à cet inventaire avant le mouvement ; entrée : celles scannées après).
    /// </summary>
    Task<IReadOnlyList<MouvementPendantComptage>> ListerAsync(long inventaireId, CancellationToken ct = default);
    /// <summary>Enregistre la réponse de l'employé (question encore en attente, inventaire en cours) et le journal, en une transaction.</summary>
    Task RepondreAsync(long inventaireId, long mouvementId, string reponse, int comptees, long utilisateurId, JournalDansTransaction journal,
        CancellationToken ct = default);
}

/// <summary>Questions « les aviez-vous comptées ? » d'un inventaire : celles qui attendent une réponse et les réponses déjà données.</summary>
public sealed class ListerMouvementsComptage(IInventaires inventaires, IMouvementsComptage mouvements, IPermissionService droits)
{
    public async Task<IReadOnlyList<MouvementPendantComptage>> ExecuterAsync(long inventaireId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        await CompterLot.EnCours(inventaires, inventaireId, ct);
        return await mouvements.ListerAsync(inventaireId, ct);
    }
}

/// <summary>
/// Réponse de l'employé : oui (toutes comptées), non (aucune), en partie (nombre). La correction de l'écart en découle ; journalisé
/// (inventaire, lot, mouvement, réponse, nombre, correction).
/// </summary>
public sealed class RepondreMouvementComptage(IInventaires inventaires, IMouvementsComptage mouvements, IPermissionService droits)
{
    public async Task<MouvementPendantComptage> ExecuterAsync(long inventaireId, long mouvementId, string? reponse, int? nombre, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        await CompterLot.EnCours(inventaires, inventaireId, ct);
        var m = (await mouvements.ListerAsync(inventaireId, ct)).FirstOrDefault(x => x.Id == mouvementId)
                ?? throw new RegleMetierException("Cette question n’existe plus (le lot a été recompté depuis) : actualisez.");
        if (!m.EnAttente)
            throw new RegleMetierException(m.Automatique
                ? "Les boîtes de ce mouvement sont identifiées : la réponse est automatique."
                : "Cette question a déjà sa réponse.");
        var comptees = RegleMouvementsComptage.NombreCompte(reponse, nombre, m.Quantite);
        var repondu = m with { Reponse = reponse, Comptees = comptees };
        await mouvements.RepondreAsync(inventaireId, mouvementId, reponse!, comptees, utilisateurId, new JournalDansTransaction(
            "inventaire_mouvement_pendant_comptage", "ligne_inventaire", m.LigneId, new Dictionary<string, object?>
            {
                ["inventaire"] = inventaireId, ["produit"] = m.Produit, ["lot"] = m.NumeroLot, ["mouvement"] = mouvementId,
                ["quantite"] = m.Quantite, ["types"] = m.Types, ["heure"] = m.Heure, ["reponse"] = reponse, ["comptees"] = comptees,
                ["correction"] = repondu.Correction
            }, Permissions.StockAjuster), ct);
        return repondu;
    }
}
