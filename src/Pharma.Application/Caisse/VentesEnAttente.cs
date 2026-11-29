using Pharma.Domain.Commun;
using Pharma.Domain.Referentiels;

namespace Pharma.Application.Caisse;

/// <summary>Produit dû au patient (vente mise en attente pour « produit manquant ») : aucune commande créée.</summary>
public sealed record ProduitDu(long ProduitId, string Nom, int Quantite);

/// <summary>Motif d'une mise en attente (script 094) : code de la liste « attente », texte de « Autre », produits dus.</summary>
public sealed record MotifAttente(string Code, string? Texte, IReadOnlyList<ProduitDu>? ProduitsDus);

/// <summary>
/// Vente mise en attente sur la caisse d'un poste. Contenu : panier du poste (JSON), recalculé à la reprise.
/// Motif : texte affiché (null : mise en attente automatique ou antérieure au script 094). Poste : celui de la mise en attente.
/// </summary>
public sealed record VenteEnAttente(long Id, string Libelle, int Lignes, decimal Total, string Employe, DateTime CreeLe,
    string? Motif = null, IReadOnlyList<ProduitDu>? ProduitsDus = null, string? Poste = null);

public interface IVentesEnAttente
{
    /// <summary>Ventes en attente de ce poste (borne de 20 par poste).</summary>
    Task<IReadOnlyList<VenteEnAttente>> ListerAsync(string poste, CancellationToken ct = default);
    /// <summary>
    /// Ventes en attente de tous les postes (2026-11-29 : reprises depuis n'importe quel poste), poste d'origine renseigné ; une vente
    /// reprise (réservée, script 176) n'y figure pas tant que sa réservation court.
    /// </summary>
    Task<IReadOnlyList<VenteEnAttente>> ListerToutesAsync(CancellationToken ct = default);
    /// <summary>
    /// Mise en attente. maxParPoste : borne garantie par le serveur de données (verrou par poste : deux envois simultanés ne dépassent jamais
    /// la borne) ; refus si le poste en a déjà autant. repriseDe (script 176) : vente reprise par ce poste, remise en attente sur la même
    /// ligne (nom, heure et employé d'origine gardés ; motif gardé sauf nouveau motif) ; si elle n'est plus réservée par ce poste, une
    /// nouvelle vente en attente est créée (rien n'est perdu).
    /// </summary>
    Task<long> EnregistrerAsync(string poste, long utilisateurId, string libelle, int lignes, decimal total, string contenu, MotifAttente? motif,
        CancellationToken ct = default, int maxParPoste = int.MaxValue, long? repriseDe = null);
    /// <summary>
    /// Reprise (script 176) : la vente est réservée à ce poste pour duree, comptée par l'horloge de la base (masquée de la liste de tous les postes) et son contenu rendu ;
    /// null si elle n'existe plus ou si un autre poste la tient déjà (réservation en cours). Une seule requête : deux postes ne la reprennent
    /// jamais ensemble.
    /// </summary>
    Task<string?> ReprendreAsync(long id, string poste, TimeSpan duree, CancellationToken ct = default);
    /// <summary>Réservation prolongée tant que la vente reste ouverte sur ce poste ; false si ce poste ne la tient plus.</summary>
    Task<bool> ProlongerAsync(long id, string poste, TimeSpan duree, CancellationToken ct = default);
    /// <summary>
    /// Vente reprise par ce poste puis encaissée ou annulée (tous les produits retirés) : supprimée pour de bon ; total du panier, ou null
    /// si ce poste ne la tient plus.
    /// </summary>
    Task<decimal?> TerminerAsync(long id, string poste, CancellationToken ct = default);
    /// <summary>Annulation depuis la liste, de n'importe quel poste (2026-11-29) : total du panier supprimé, ou null s'il n'existe plus ou si un poste l'a reprise (réservée).</summary>
    Task<decimal?> SupprimerAsync(long id, string poste, CancellationToken ct = default);
}

/// <summary>
/// Mettre de côté, reprendre ou abandonner une vente en attente (droit caisse.vendre). Décisions du titulaire (2026-11-29) : toutes les
/// ventes en attente sont visibles et reprenables depuis n'importe quel poste, quel que soit le motif. Reprise, elle est réservée au poste
/// et disparaît de tous les postes (script 176). Non finalisée (remise en attente, sortie de la Caisse, changement d'utilisateur), elle
/// revient partout avec son nom et son heure d'origine, panier modifié compris ; poste fermé ou planté : elle revient telle qu'elle était
/// à la fin de la réservation (DureeReservation). Encaissée ou annulée (tous les produits retirés), elle disparaît pour de bon.
/// Annulation (× de la liste, avec confirmation) : depuis n'importe quel poste, jamais pendant une reprise. La borne de 20 reste par poste.
/// </summary>
public sealed class GererVentesEnAttente(IVentesEnAttente attente, Surveillance.ISurveillance? surveillance = null, Surveillance.Surveiller? surveiller = null,
    Referentiels.MotifsActifs? motifs = null, Commun.IJournal? journal = null)
{
    public const int MaxParPoste = 20;
    /// <summary>Journal des actions sensibles (Administration › Caisse, filtrable par employé) : vente en attente annulée (2026-11-29).</summary>
    public const string ActionAnnulee = "vente_attente_annulee";
    /// <summary>Réservation d'une vente reprise (décision du titulaire du 2026-11-29 : 15 minutes), prolongée par le poste tant qu'elle est ouverte.</summary>
    public static readonly TimeSpan DureeReservation = TimeSpan.FromMinutes(15);
    public static readonly string MessageTropDAttente = $"Déjà {MaxParPoste} ventes en attente sur ce poste : reprenez-en ou supprimez-en une.";
    public const int TailleMax = 200_000;
    public const int MaxProduitsDus = 50;

    /// <summary>Ventes en attente de tous les postes (le poste qui demande doit être connu).</summary>
    public Task<IReadOnlyList<VenteEnAttente>> ListerAsync(string? poste, CancellationToken ct = default)
    {
        PosteCaisse.Exiger(poste);
        return attente.ListerToutesAsync(ct);
    }

    /// <summary>
    /// Motif (motifCode) : choisi au bouton « Attente » parmi les motifs actifs, « Autre » avec texte ; « produit manquant » : au moins un
    /// produit dû. Sans motif : mise en attente automatique (départ de la caisse, changement d'utilisateur).
    /// </summary>
    public async Task<long> MettreEnAttenteAsync(string? poste, long utilisateurId, string? libelle, int lignes, decimal total,
        string? contenu, CancellationToken ct = default, string? motifCode = null, string? motifTexte = null, IReadOnlyList<ProduitDu>? produitsDus = null,
        long? repriseDe = null)
    {
        var p = PosteCaisse.Exiger(poste);
        if (lignes <= 0 || string.IsNullOrWhiteSpace(contenu)) throw new RegleMetierException("Panier vide : rien à mettre en attente.");
        if (contenu.Length > TailleMax) throw new RegleMetierException("Panier trop volumineux pour être mis en attente.");
        var motif = await MotifAsync(motifCode, motifTexte, produitsDus, ct);
        // Contrôle rapide (la vente reprise remise en attente ne compte pas deux fois) ; la borne est garantie par le serveur de
        // données, sous verrou du poste (EnregistrerAsync)
        if ((await attente.ListerAsync(p, ct)).Count(v => v.Id != repriseDe) >= MaxParPoste) throw new RegleMetierException(MessageTropDAttente);
        var nom = string.IsNullOrWhiteSpace(libelle) ? "Vente en attente" : libelle.Trim();
        return await attente.EnregistrerAsync(p, utilisateurId, nom.Length > 80 ? nom[..80] : nom, lignes, total, contenu, motif, ct, MaxParPoste, repriseDe);
    }

    private async Task<MotifAttente?> MotifAsync(string? code, string? texte, IReadOnlyList<ProduitDu>? dus, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        if (motifs is null) throw new RegleMetierException("Motifs de mise en attente indisponibles.");
        var choix = await motifs.ChoisirAsync(RegleMotifs.Attente, code, texte, "de la mise en attente", ct);
        if (choix.Code != RegleMotifs.ProduitManquant) return new MotifAttente(choix.Code, choix.Texte, null);
        var liste = (dus ?? []).Where(d => d.Quantite > 0 && !string.IsNullOrWhiteSpace(d.Nom))
            .Select(d => d with { Nom = d.Nom.Trim().Length > 120 ? d.Nom.Trim()[..120] : d.Nom.Trim() }).ToList();
        if (liste.Count == 0) throw new RegleMetierException("Produit manquant : cochez le ou les produits dus au patient.", "produits_dus");
        if (liste.Count > MaxProduitsDus) throw new RegleMetierException($"Produits dus : {MaxProduitsDus} au plus.", "produits_dus");
        return new MotifAttente(choix.Code, null, liste);
    }

    /// <summary>
    /// Reprise depuis n'importe quel poste (2026-11-29) : la vente est réservée à ce poste (script 176) ; réservation atomique : deux
    /// postes ne reprennent jamais la même vente.
    /// </summary>
    public async Task<string> ReprendreAsync(long id, string? poste, CancellationToken ct = default) =>
        await attente.ReprendreAsync(id, PosteCaisse.Exiger(poste), DureeReservation, ct)
        ?? throw new RegleMetierException("Cette vente en attente n’existe plus (déjà reprise par un collègue ?).");

    /// <summary>Réservation prolongée par le poste qui tient la vente ouverte ; false si ce poste ne la tient plus.</summary>
    public Task<bool> ProlongerAsync(long id, string? poste, CancellationToken ct = default) =>
        attente.ProlongerAsync(id, PosteCaisse.Exiger(poste), DureeReservation, ct);

    /// <summary>
    /// Vente reprise puis encaissée, ou annulée (tous les produits retirés du panier, après confirmation) : supprimée pour de bon, sur tous
    /// les postes ; false si ce poste ne la tient plus. Annulation : inscrite pour la surveillance de la caisse (qui, quel poste, quand,
    /// montant, n° de la vente en attente ; demande du titulaire du 2026-11-29), en plus des lignes retirées déjà signalées par le poste.
    /// </summary>
    public async Task<bool> TerminerAsync(long id, string? poste, CancellationToken ct = default, bool annulee = false, long utilisateurId = 0)
    {
        var p = PosteCaisse.Exiger(poste);
        if (annulee && utilisateurId <= 0) throw new RegleMetierException("Annulation d’une vente en attente : employé inconnu.");
        if (await attente.TerminerAsync(id, p, ct) is not { } total) return false;
        if (annulee) await InscrireAnnulationAsync(utilisateurId, p, id, total, "dernier_produit_retire",
            $"vente en attente n° {id} reprise puis annulée (dernier produit retiré)", ct);
        return true;
    }

    /// <summary>
    /// Annulation inscrite au journal des actions sensibles (employé, poste, n° de la vente en attente, montant, façon : « liste » ou
    /// « dernier_produit_retire » ; jamais le nom du patient) et pour la surveillance de la caisse (demande du titulaire du 2026-11-29).
    /// </summary>
    private async Task InscrireAnnulationAsync(long utilisateurId, string poste, long id, decimal total, string facon, string detail, CancellationToken ct)
    {
        if (journal is not null)
            await journal.EcrireAsync(utilisateurId, ActionAnnulee, "panier_attente", id,
                new Dictionary<string, object?> { ["poste"] = poste, ["montant"] = total, ["facon"] = facon }, null, ct);
        if (surveillance is null) return;
        await surveillance.EnregistrerAsync(new Surveillance.EvenementCaisse(Surveillance.TypesEvenementCaisse.AttenteAbandonnee, utilisateurId, poste, null,
            Montant: total, Detail: detail), ct);
        if (surveiller is not null) await surveiller.ExecuterAsync(ct);
    }

    /// <summary>Annulation d'une vente en attente, depuis n'importe quel poste : inscrite pour la surveillance de la caisse (qui, quel poste, quand, montant).</summary>
    public async Task SupprimerAsync(long id, string? poste, long utilisateurId, CancellationToken ct = default)
    {
        // Toujours un employé : un abandon sans auteur échapperait à la surveillance
        if (utilisateurId <= 0) throw new RegleMetierException("Abandon d’une vente en attente : employé inconnu.");
        var p = PosteCaisse.Exiger(poste);
        var total = await attente.SupprimerAsync(id, p, ct) ?? throw new RegleMetierException("Cette vente en attente n’existe plus ou vient d’être reprise sur un poste.");
        await InscrireAnnulationAsync(utilisateurId, p, id, total, "liste", $"vente en attente n° {id} annulée depuis la liste", ct);
    }
}
