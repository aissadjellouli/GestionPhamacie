using Pharma.Domain.Commun;
using Pharma.Domain.Referentiels;

namespace Pharma.Application.Caisse;

/// <summary>Produit dû au patient (vente mise en attente pour « produit manquant ») : aucune commande créée.</summary>
public sealed record ProduitDu(long ProduitId, string Nom, int Quantite);

/// <summary>Motif d'une mise en attente (script 094) : code de la liste « attente », texte de « Autre », produits dus ; Demande (script 223) :
/// motif « Demandé à un confrère », les produits dus sont demandés à ce confrère.</summary>
public sealed record MotifAttente(string Code, string? Texte, IReadOnlyList<ProduitDu>? ProduitsDus, Stock.DemandeAConfrere? Demande = null);

/// <summary>Dernière demande à un confrère d'une vente en attente (script 223) : statut ouverte, recue ou annulee ; expirée calculée.
/// Id (décision du 2026-12-09) : la Caisse reçoit le produit sur la vente en attente.
/// Servie (2c-4, 2026-12-09) : demande encore ouverte que le confrère a remise par le central, produit à recevoir à son arrivée.</summary>
public sealed record DemandeDeLaVente(string Numero, string Confrere, bool PatientAttend, DateTime ExpireLe, string Statut, long Id = 0, bool Servie = false)
{
    public bool Expiree(DateTime maintenantUtc) => Statut == Stock.RegleDemandesConfrere.Ouverte && ExpireLe <= maintenantUtc;
}

/// <summary>
/// Vente mise en attente sur la caisse d'un poste. Contenu : panier du poste (JSON), recalculé à la reprise.
/// Motif : texte affiché (null : mise en attente automatique ou antérieure au script 094). Poste : celui de la mise en attente.
/// RepriseSur / RepriseDepuis (scripts 176 et 177) : poste qui la tient ouverte et heure de la reprise, tant que la réservation court
/// (null : libre).
/// </summary>
public sealed record VenteEnAttente(long Id, string Libelle, int Lignes, decimal Total, string Employe, DateTime CreeLe,
    string? Motif = null, IReadOnlyList<ProduitDu>? ProduitsDus = null, string? Poste = null, string? RepriseSur = null, DateTime? RepriseDepuis = null,
    DemandeDeLaVente? Demande = null)
{
    /// <summary>Reprise sur un poste (réservation en cours) : grisée sur les autres postes, ni reprise ni annulation.</summary>
    public bool EnCours => RepriseSur is not null;
}

public interface IVentesEnAttente
{
    /// <summary>Ventes en attente de ce poste (borne de 20 par poste).</summary>
    Task<IReadOnlyList<VenteEnAttente>> ListerAsync(string poste, CancellationToken ct = default);
    /// <summary>
    /// Ventes en attente de tous les postes (2026-11-29 : reprises depuis n'importe quel poste), poste d'origine renseigné ; une vente
    /// reprise (réservée, script 176) y figure avec RepriseSur et RepriseDepuis tant que sa réservation court (script 177).
    /// </summary>
    Task<IReadOnlyList<VenteEnAttente>> ListerToutesAsync(CancellationToken ct = default);
    /// <summary>
    /// « Libérer » (titulaire, 2026-11-29) : réservation levée, la vente redevient libre partout ; seulement si la réservation court et
    /// est toujours celle de posteTenant. Total du panier, ou null sinon.
    /// </summary>
    Task<decimal?> LibererAsync(long id, string posteTenant, CancellationToken ct = default);
    /// <summary>
    /// Mise en attente. maxParPoste : borne garantie par le serveur de données (verrou par poste : deux envois simultanés ne dépassent jamais
    /// la borne) ; refus si le poste en a déjà autant. repriseDe (script 176) : vente reprise par ce poste, remise en attente sur la même
    /// ligne (nom, heure et employé d'origine gardés ; motif gardé sauf nouveau motif) ; si elle n'est plus réservée par ce poste, une
    /// nouvelle vente en attente est créée (rien n'est perdu). cle (script 201, revue n° 17) : déjà enregistrée, la vente en attente
    /// existante est rendue, rien n'est écrit.
    /// </summary>
    Task<long> EnregistrerAsync(string poste, long utilisateurId, string libelle, int lignes, decimal total, string contenu, MotifAttente? motif,
        CancellationToken ct = default, int maxParPoste = int.MaxValue, long? repriseDe = null, Guid? cle = null);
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
/// Annulation (× de la liste, avec confirmation) : depuis n'importe quel poste, jamais pendant une reprise. La borne (50 par défaut, réglable) reste par poste.
/// </summary>
public sealed class GererVentesEnAttente(IVentesEnAttente attente, Surveillance.ISurveillance? surveillance = null, Surveillance.Surveiller? surveiller = null,
    Referentiels.MotifsActifs? motifs = null, Commun.IJournal? journal = null, ISignauxCaisse? signaux = null, PostesEnMarche? enMarche = null,
    Stock.IEchangesOfficines? echanges = null, ISessionsCaisse? sessions = null)
{
    /// <summary>Ventes en attente par poste : 50 par défaut, réglable de 5 à 200 dans Administration › Caisse (décisions du titulaire du
    /// 2026-12-09, script 224 ; 20 avant).</summary>
    public const int MaxParPoste = 50, MaxParPosteMin = 5, MaxParPosteMax = 200;
    /// <summary>Journal des actions sensibles (Administration › Caisse, filtrable par employé) : vente en attente annulée (2026-11-29).</summary>
    public const string ActionAnnulee = "vente_attente_annulee";
    /// <summary>Journal des actions sensibles : vente en cours sur un poste éteint ou planté, libérée par le titulaire (2026-11-29).</summary>
    public const string ActionLiberee = "vente_attente_liberee";
    /// <summary>Réservation d'une vente reprise (décision du titulaire du 2026-11-29 : 15 minutes), prolongée par le poste tant qu'elle est ouverte.</summary>
    public static readonly TimeSpan DureeReservation = TimeSpan.FromMinutes(15);
    public static string MessageTropDAttente(int max) => $"Déjà {max} ventes en attente sur ce poste : reprenez-en ou supprimez-en une.";

    /// <summary>Borne réglée par le titulaire (script 224) ; sans réglage lisible : <see cref="MaxParPoste"/>.</summary>
    private async Task<int> MaxAsync(CancellationToken ct) =>
        sessions is null ? MaxParPoste : Math.Clamp((await sessions.ParametresAsync(ct)).AttenteMaxParPoste, MaxParPosteMin, MaxParPosteMax);
    public const int TailleMax = 200_000;
    public const int MaxProduitsDus = 50;

    /// <summary>
    /// Ventes en attente de tous les postes (le poste qui demande doit être connu). Une vente en cours sur un AUTRE poste y figure
    /// (grisée à l'écran, « En cours sur … depuis … », décision du titulaire du 2026-11-29) ; celle que ce poste tient ouverte n'y figure pas
    /// (elle est dans son panier).
    /// </summary>
    public async Task<IReadOnlyList<VenteEnAttente>> ListerAsync(string? poste, CancellationToken ct = default)
    {
        var p = PosteCaisse.Exiger(poste);
        return (await attente.ListerToutesAsync(ct))
            .Where(v => !string.Equals(v.RepriseSur?.Trim(), p, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Motif (motifCode) : choisi au bouton « Attente » parmi les motifs actifs, « Autre » avec texte ; « produit manquant » : au moins un
    /// produit dû. Sans motif : mise en attente automatique (départ de la caisse, changement d'utilisateur).
    /// cle (script 201, revue n° 17) : clé du panier envoyée par le poste, la même à chaque nouvel essai ; déjà enregistrée, la vente en
    /// attente existante est rendue (jamais deux ventes en attente pour un même envoi). Clé vide (Guid.Empty) : refusée.
    /// </summary>
    public async Task<long> MettreEnAttenteAsync(string? poste, long utilisateurId, string? libelle, int lignes, decimal total,
        string? contenu, CancellationToken ct = default, string? motifCode = null, string? motifTexte = null, IReadOnlyList<ProduitDu>? produitsDus = null,
        long? repriseDe = null, Guid? cle = null, Stock.DemandeAConfrere? demande = null)
    {
        var p = PosteCaisse.Exiger(poste);
        if (cle == Guid.Empty) throw new RegleMetierException("Clé de la mise en attente invalide : réessayez.");
        if (lignes <= 0 || string.IsNullOrWhiteSpace(contenu)) throw new RegleMetierException("Panier vide : rien à mettre en attente.");
        if (contenu.Length > TailleMax) throw new RegleMetierException("Panier trop volumineux pour être mis en attente.");
        var motif = await MotifAsync(motifCode, motifTexte, produitsDus, demande, ct);
        // Contrôle rapide (la vente reprise remise en attente ne compte pas deux fois) ; la borne est garantie par le serveur de
        // données, sous verrou du poste (EnregistrerAsync). Avec une clé, le serveur de données cherche d'abord la vente déjà enregistrée :
        // un nouvel essai de la 20e mise en attente rend celle-ci au lieu d'un refus
        var max = await MaxAsync(ct);
        if (cle is null && (await attente.ListerAsync(p, ct)).Count(v => v.Id != repriseDe) >= max) throw new RegleMetierException(MessageTropDAttente(max));
        var nom = string.IsNullOrWhiteSpace(libelle) ? "Vente en attente" : libelle.Trim();
        var id = await attente.EnregistrerAsync(p, utilisateurId, nom.Length > 80 ? nom[..80] : nom, lignes, total, contenu, motif, ct, max, repriseDe, cle);
        Signaler();
        return id;
    }

    // Flux des postes : la liste a changé (aucune donnée envoyée) ; une erreur d'envoi ne fait jamais échouer l'action
    private void Signaler(string sorte = SortesSignal.Attentes) => signaux?.Signaler(sorte);

    private async Task<MotifAttente?> MotifAsync(string? code, string? texte, IReadOnlyList<ProduitDu>? dus, Stock.DemandeAConfrere? demande, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        if (motifs is null) throw new RegleMetierException("Motifs de mise en attente indisponibles.");
        var choix = await motifs.ChoisirAsync(RegleMotifs.Attente, code, texte, "de la mise en attente", ct);
        var aConfrere = choix.Code == Stock.RegleDemandesConfrere.MotifCode;
        if (choix.Code != RegleMotifs.ProduitManquant && !aConfrere) return new MotifAttente(choix.Code, choix.Texte, null);
        var liste = (dus ?? []).Where(d => d.Quantite > 0 && !string.IsNullOrWhiteSpace(d.Nom))
            .Select(d => d with { Nom = d.Nom.Trim().Length > 120 ? d.Nom.Trim()[..120] : d.Nom.Trim() }).ToList();
        if (liste.Count == 0) throw new RegleMetierException(aConfrere ? "Cochez le ou les produits demandés au confrère." : "Produit manquant : cochez le ou les produits dus au patient.", "produits_dus");
        if (liste.Count > MaxProduitsDus) throw new RegleMetierException($"Produits dus : {MaxProduitsDus} au plus.", "produits_dus");
        if (!aConfrere) return new MotifAttente(choix.Code, null, liste);
        return new MotifAttente(choix.Code, null, liste, await DemandeAsync(demande, liste, ct));
    }

    /// <summary>
    /// Motif « Demandé à un confrère » (script 223, O1) : confrère actif choisi, patient qui attend ou qui revient ; les produits dus sont
    /// demandés à ce confrère ; psychotropes et stupéfiants seulement si le titulaire permet leurs échanges (E3).
    /// </summary>
    private async Task<Stock.DemandeAConfrere> DemandeAsync(Stock.DemandeAConfrere? demande, IReadOnlyList<ProduitDu> dus, CancellationToken ct)
    {
        if (echanges is null) throw new RegleMetierException("Demandes à un confrère indisponibles.");
        if (demande is null || demande.ConfrereId <= 0) throw new RegleMetierException("Choisissez le confrère à qui le produit est demandé.", "confrere");
        var c = await echanges.ConfrereAsync(demande.ConfrereId, ct) ?? throw new RegleMetierException("Choisissez le confrère.", "confrere");
        if (!c.Actif) throw new RegleMetierException($"{c.Nom} est désactivé : choisissez un autre confrère.", "confrere");
        var parametres = await echanges.ParametresAsync(ct);
        var enStock = new List<string>();
        foreach (var d in dus)
        {
            var produit = await echanges.ProduitAsync(d.ProduitId, ct) ?? throw new RegleMetierException($"{d.Nom} : produit introuvable.", "produits_dus");
            Stock.RegleEchanges.ExigerHorsLegere(produit.SousRegistre, c, d.Nom, "produits_dus");
            if (produit.SousRegistre && !parametres.PsychotropesAutorises)
                throw new RegleMetierException($"{d.Nom} : psychotrope ou stupéfiant, il ne se demande pas à un confrère (réglage du titulaire).", "produits_dus");
            if (produit.StockVendable > 0) enStock.Add($"{produit.Produit} : {produit.StockVendable} boîte(s)");
        }
        if (enStock.Count == 0) return demande with { RaisonMalgreStock = null, StockVu = null };
        // Décision du 2026-12-09 : produit disponible, pourquoi le demander à un confrère ? Raison obligatoire, journalisée avec le stock vu
        var vu = string.Join(" ; ", enStock);
        if (string.IsNullOrWhiteSpace(demande.RaisonStockCode))
            throw new RegleMetierException($"En stock vendable ({vu}) : pourquoi le demander à un confrère ? Choisissez la raison.", "raison_stock");
        if (motifs is null) throw new RegleMetierException("Raisons indisponibles.");
        (string Code, string Libelle, string? Texte) raison;
        try
        {
            raison = await motifs.ChoisirAsync(Pharma.Domain.Referentiels.RegleMotifs.DemandeMalgreStock, demande.RaisonStockCode, demande.RaisonStockTexte,
                "de la demande malgré le stock", ct);
        }
        catch (RegleMetierException e) when (e.Champ is "motif" or "motif_texte")
        {
            throw new RegleMetierException(e.Message.Replace("Motif", "Raison").Replace("motif", "raison"), e.Champ == "motif" ? "raison_stock" : "raison_stock_texte");
        }
        var texte = raison.Libelle;
        return demande with { RaisonMalgreStock = texte.Length > 300 ? texte[..300] : texte, StockVu = vu.Length > 300 ? vu[..300] : vu };
    }

    /// <summary>
    /// Reprise depuis n'importe quel poste (2026-11-29) : la vente est réservée à ce poste (script 176) ; réservation atomique : deux
    /// postes ne reprennent jamais la même vente.
    /// </summary>
    public async Task<string> ReprendreAsync(long id, string? poste, CancellationToken ct = default)
    {
        var contenu = await attente.ReprendreAsync(id, PosteCaisse.Exiger(poste), DureeReservation, ct)
            ?? throw new RegleMetierException("Cette vente en attente n’existe plus (déjà reprise par un collègue ?).");
        Signaler();
        return contenu;
    }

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
        Signaler();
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
        Signaler();
        await InscrireAnnulationAsync(utilisateurId, p, id, total, "liste", $"vente en attente n° {id} annulée depuis la liste", ct);
    }

    /// <summary>Sans aucun signe du poste depuis ce délai (ni requête, ni flux ouvert), il est tenu pour éteint ou planté.</summary>
    public static readonly TimeSpan AbsenceAvantLiberation = TimeSpan.FromMinutes(2);

    /// <summary>
    /// « Libérer » (titulaire seulement, contrôlé par la route ; décision du 2026-11-29) : une vente en cours sur un poste éteint ou planté
    /// redevient libre partout tout de suite, sans attendre la fin de la réservation. Refusé si ce poste est en marche (requête ou flux
    /// d'événements depuis moins de <see cref="AbsenceAvantLiberation"/>) : il pourrait être en train de l'encaisser, et une vente libérée
    /// puis reprise ailleurs serait encaissée deux fois. Inscrit au journal des actions sensibles.
    /// </summary>
    public async Task LibererAsync(long id, string? poste, long utilisateurId, CancellationToken ct = default)
    {
        if (utilisateurId <= 0) throw new RegleMetierException("Libération d’une vente en attente : employé inconnu.");
        var p = PosteCaisse.Exiger(poste);
        var vente = (await attente.ListerToutesAsync(ct)).FirstOrDefault(v => v.Id == id)
            ?? throw new RegleMetierException("Cette vente en attente n’existe plus.");
        if (vente.RepriseSur is not { } tenant)
            throw new RegleMetierException("Cette vente n’est plus en cours sur un poste : elle se reprend normalement.");
        if (enMarche is null || enMarche.EnMarche(tenant, AbsenceAvantLiberation))
            throw new RegleMetierException($"Le poste {tenant} est en marche : la vente y est peut-être en cours d’encaissement. "
                + "Libérez-la seulement si ce poste est éteint ou planté (aucun signe depuis 2 minutes), ou remettez-la en attente depuis ce poste.");
        var total = await attente.LibererAsync(id, tenant, ct)
            ?? throw new RegleMetierException("Cette vente vient de changer sur un autre poste : la liste est relue.");
        Signaler();
        if (journal is not null)
            await journal.EcrireAsync(utilisateurId, ActionLiberee, "panier_attente", id,
                new Dictionary<string, object?> { ["poste"] = p, ["poste_tenant"] = tenant, ["montant"] = total }, null, ct);
    }
}

/// <summary>
/// Poste en marche, vu par CE serveur : une requête depuis moins de la fenêtre (<see cref="ActivitePostes"/>, la barre d'état appelle toutes
/// les 15 s), ou un flux d'événements ouvert (<see cref="DiffuseurCaisse"/>). Garde-fou de « Libérer ».
/// </summary>
public sealed class PostesEnMarche(ActivitePostes activite, DiffuseurCaisse diffuseur)
{
    public bool EnMarche(string poste, TimeSpan fenetre) => diffuseur.EstAbonne(poste) || activite.VuDepuis(poste, fenetre);
}
