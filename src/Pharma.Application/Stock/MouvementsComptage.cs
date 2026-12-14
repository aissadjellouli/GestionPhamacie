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
/// AttenduDe : employés qui ont compté la ligne (décision du titulaire du 2026-12-12) : eux seuls répondent, le titulaire peut répondre à
/// leur place ; vide (ligne comptée avant le script 230) : tout employé qui compte peut répondre.
/// </summary>
public sealed record MouvementPendantComptage(
    long Id, long LigneId, long ProduitId, string Produit, string NumeroLot, int Quantite, IReadOnlyList<string> Types, string Heure,
    string? Reponse, int? Comptees, bool Automatique, IReadOnlyList<EmployeInventaire>? AttenduDe = null)
{
    public bool EnAttente => Reponse is null;
    public string Question => RegleMouvementsComptage.Question(Quantite, Types, Heure);
    /// <summary>Correction du compte de la ligne (0 tant que la question attend sa réponse).</summary>
    public int Correction => Comptees is { } c ? RegleMouvementsComptage.Correction(Quantite, c) : 0;
    /// <summary>La question est posée à cet employé (il a compté la ligne, ou personne n'est connu).</summary>
    public bool PourEmploye(long utilisateurId) => AttenduDe is not { Count: > 0 } a || a.Any(e => e.Id == utilisateurId);
    /// <summary>Noms des employés dont la réponse est attendue (« réponse attendue de … »).</summary>
    public string? AttenduDeNoms => AttenduDe is { Count: > 0 } a ? string.Join(", ", a.Select(e => e.Nom)) : null;
}

/// <summary>Question vue par un employé : PourMoi (il a compté la ligne : elle lui est posée) ; PeutRepondre (lui, ou le titulaire à sa place).</summary>
public sealed record QuestionComptageVue(MouvementPendantComptage Mouvement, bool PourMoi, bool PeutRepondre);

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
    /// <summary>
    /// Saisie à la main (décision du titulaire du 2026-12-12, script 238) : le lot est ouvert par l'employé (saisie touchée) ; ses
    /// mouvements de stock sont notés dès la première ouverture. Inventaire en cours seulement ; rien sans le script 238.
    /// </summary>
    Task NoterOuvertureAsync(long ligneId, long utilisateurId, CancellationToken ct = default);
}

/// <summary>
/// Questions « les aviez-vous comptées ? » d'un inventaire : celles qui attendent une réponse et les réponses déjà données. Chaque question
/// est posée à l'employé qui a compté la ligne (décision du titulaire du 2026-12-12) ; les autres voient « réponse attendue de … » ; le
/// titulaire peut répondre à sa place.
/// </summary>
public sealed class ListerMouvementsComptage(IInventaires inventaires, IMouvementsComptage mouvements, IPermissionService droits)
{
    public async Task<IReadOnlyList<QuestionComptageVue>> ExecuterAsync(long inventaireId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        await CompterLot.EnCours(inventaires, inventaireId, ct);
        var liste = await mouvements.ListerAsync(inventaireId, ct);
        var titulaire = liste.Any(m => m.EnAttente && !m.PourEmploye(utilisateurId)) && await droits.EstTitulaireAsync(utilisateurId, ct);
        return liste.Select(m => new QuestionComptageVue(m, m.PourEmploye(utilisateurId), m.PourEmploye(utilisateurId) || titulaire)).ToList();
    }
}

/// <summary>Saisie à la main : le lot est ouvert (saisie touchée), ses mouvements sont notés dès maintenant (script 238).</summary>
public sealed class NoterOuvertureInventaire(IInventaires inventaires, IMouvementsComptage mouvements, IPermissionService droits)
{
    public async Task ExecuterAsync(long inventaireId, long ligneId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        var d = await CompterLot.EnCours(inventaires, inventaireId, ct);
        if (d.Lignes.All(l => l.Id != ligneId)) throw new RegleMetierException("Ligne introuvable dans cet inventaire.");
        await mouvements.NoterOuvertureAsync(ligneId, utilisateurId, ct);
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
        // Décision du titulaire du 2026-12-12 : seul l'employé qui a compté la ligne répond ; le titulaire peut répondre à sa place
        var aLaPlace = !m.PourEmploye(utilisateurId);
        if (aLaPlace && !await droits.EstTitulaireAsync(utilisateurId, ct))
            throw new RegleMetierException($"Réponse attendue de {m.AttenduDeNoms} (qui a compté ce lot) ; le titulaire peut répondre à sa place.", "reponse");
        var comptees = RegleMouvementsComptage.NombreCompte(reponse, nombre, m.Quantite);
        var repondu = m with { Reponse = reponse, Comptees = comptees };
        await mouvements.RepondreAsync(inventaireId, mouvementId, reponse!, comptees, utilisateurId, new JournalDansTransaction(
            "inventaire_mouvement_pendant_comptage", "ligne_inventaire", m.LigneId, new Dictionary<string, object?>
            {
                ["inventaire"] = inventaireId, ["produit"] = m.Produit, ["lot"] = m.NumeroLot, ["mouvement"] = mouvementId,
                ["quantite"] = m.Quantite, ["types"] = m.Types, ["heure"] = m.Heure, ["reponse"] = reponse, ["comptees"] = comptees,
                ["correction"] = repondu.Correction,
                ["a_la_place_de"] = aLaPlace ? m.AttenduDeNoms : null, ["a_la_place_de_ids"] = aLaPlace ? m.AttenduDe!.Select(e => e.Id).ToArray() : null
            }, Permissions.StockAjuster), ct);
        return repondu;
    }
}
