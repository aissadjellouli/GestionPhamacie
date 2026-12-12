using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Achats;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Stock;

// =====================================================================================================================================
// Honorer l'ordonnance avec un confrère (script 223, décisions du titulaire du 2026-12-09, O1 à O3, « ok 1 2 3 »).
// Le produit manque : à la Caisse, la vente est mise en attente avec le motif « Demandé à un confrère » (confrère, produits dus, patient
// qui attend ou qui revient) ; la demande est valable 24 heures, puis « expirée » (la vente reste en attente). Le produit arrive par un
// échange reçu ou par un achat au confrère, selon le réglage du titulaire ; la demande peut être annulée ou relancée chez un confrère.
// =====================================================================================================================================

/// <remarks>PrixPropose (décision du 2026-12-09) : prix d'achat proposé à la réception (dernier prix d'achat connu, sinon prix public) ;
/// Stock : boîtes disponibles.</remarks>
public sealed record LigneDemandeConfrere(long ProduitId, string Produit, int Quantite, decimal? PrixPropose = null, int Stock = 0);

/// <summary>Demande lue. Statut : ouverte, recue, annulee ; expirée = ouverte et ExpireLe passé (calculé à la lecture).</summary>
public sealed record DemandeConfrere(long Id, string Numero, DateTime CreeLe, long? PanierAttenteId, string VenteLibelle, long ConfrereId,
    string Confrere, string? ConfrereTelephone, bool PatientAttend, string Statut, DateTime ExpireLe, string? Arrivee, string? EchangeNumero,
    long? ReceptionId, string? RaisonAnnulation, string Employe, IReadOnlyList<LigneDemandeConfrere> Lignes,
    string? RaisonMalgreStock = null, string? StockVu = null, string Canal = RegleDemandesReseau.Local, string? CentralEtat = null,
    string? CentralRaison = null, IReadOnlyList<QuantiteAccordee>? CentralReponse = null, IReadOnlyList<LotRemis>? CentralRemise = null)
{
    public bool Expiree(DateTime maintenantUtc) => Statut == RegleDemandesConfrere.Ouverte && ExpireLe <= maintenantUtc;
}

/// <summary>Confrère proposé à la Caisse (droit de vendre) : nom, wilaya et téléphone, jamais le solde.</summary>
/// <remarks>Reseau (script 225) : fiche reliée à une officine du groupe, la demande part par le central.</remarks>
public sealed record ConfrereProposable(long Id, string Nom, string? WilayaCode, string? Wilaya, string? Telephone, bool Reseau = false, bool OfficineLegere = false);

/// <summary>Filtre : état (ouvertes, expirees, recues, annulees ; null : toutes), confrère, période de création (dates incluses).</summary>
public sealed record FiltreDemandesConfrere(string? Etat = null, long? ConfrereId = null, DateOnly? Du = null, DateOnly? Au = null);

/// <summary>Demande saisie au comptoir avec la mise en attente : confrère et patient qui attend (true) ou qui revient (false) (O1).</summary>
/// <remarks>Décision du 2026-12-09 : produit en stock vendable demandé quand même : raison obligatoire (liste « demande_malgre_stock »,
/// « Autre » avec texte) ; RaisonMalgreStock (libellé retenu) et StockVu (« produit : n boîte(s) ») sont remplis par le serveur, journalisés.</remarks>
public sealed record DemandeAConfrere(long ConfrereId, bool PatientAttend, string? RaisonStockCode = null, string? RaisonStockTexte = null,
    string? RaisonMalgreStock = null, string? StockVu = null);

/// <summary>Produit acheté au confrère : lot, péremption, boîtes, prix d'achat HT par boîte.</summary>
public sealed record LigneAchatDemande(long ProduitId, string? NumeroLot, DateOnly? DatePeremption, int Quantite, decimal PrixAchatHt);

/// <summary>Achat au confrère : n° de la pièce du confrère (bon ou facture), lignes.</summary>
public sealed record SaisieAchatDemande(string? NumeroPiece, IReadOnlyList<LigneAchatDemande> Lignes);

/// <summary>Stock d'un produit reçu, avant et après l'entrée (décision du 2026-12-09 : le poste confirme l'entrée en stock).</summary>
public sealed record StockProduit(long ProduitId, string Produit, int Avant, int Apres);

/// <summary>Arrivée d'un produit demandé : échange reçu ou réception d'achat (Id, Numero) et stock des produits avant et après.</summary>
public sealed record ArriveeDemande(long Id, string Numero, IReadOnlyList<StockProduit> Stocks);

public interface IDemandesConfrere
{
    /// <summary>Confrères actifs proposés à la Caisse (200 au plus, par nom).</summary>
    Task<IReadOnlyList<ConfrereProposable>> ConfreresAsync(CancellationToken ct = default);
    Task<Page<DemandeConfrere>> PageAsync(FiltreDemandesConfrere filtre, DemandePage page, CancellationToken ct = default);
    Task<DemandeConfrere?> LireAsync(long id, CancellationToken ct = default);
    /// <summary>Demandes ouvertes dont les 24 heures sont passées.</summary>
    Task<int> ExpireesAsync(CancellationToken ct = default);
    /// <summary>Demandes ouvertes par le central que le confrère a servies (lots remis, 2c-4) : produit à recevoir (« Reçu »), patient à prévenir.</summary>
    Task<int> ServiesAsync(CancellationToken ct = default);
    /// <summary>Demande close « annulee » si elle est encore ouverte (sinon RegleMetierException), journal dans la même transaction.</summary>
    Task AnnulerAsync(long id, string raison, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Demande ouverte annulée (« relancée ») et nouvelle demande de 24 heures au confrère choisi, mêmes produits et même vente
    /// en attente, en une transaction ; numéro de la nouvelle demande.</summary>
    Task<(long Id, string Numero)> RelancerAsync(long id, long confrereId, long utilisateurId, Func<(long Id, string Numero), JournalDansTransaction> journal,
        CancellationToken ct = default);
    /// <summary>Fiche fournisseur du confrère, créée à son premier achat (active, jamais proposée aux commandes).</summary>
    Task<long> FournisseurDuConfrereAsync(long confrereId, CancellationToken ct = default);
    /// <summary>Boîtes disponibles (lots) de chaque produit.</summary>
    Task<IReadOnlyDictionary<long, int>> StockAsync(IReadOnlyCollection<long> produits, CancellationToken ct = default);
    /// <summary>Demande close « recue » par un achat (réception directe), si elle est encore ouverte (sinon false).</summary>
    Task<bool> RattacherReceptionAsync(long id, long receptionId, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
}

/// <summary>Règles des demandes à un confrère, sans accès à la base (testées seules).</summary>
public static class RegleDemandesConfrere
{
    public const string MotifCode = "demande_confrere";
    public const string Echange = "echange", Achat = "achat", Choix = "choix";
    public static readonly string[] Entrees = [Echange, Achat, Choix];
    public const string Ouverte = "ouverte", Recue = "recue", Annulee = "annulee";
    public static readonly string[] Etats = ["ouvertes", "expirees", "recues", "annulees"];
    /// <summary>O2 : une demande est valable 24 heures.</summary>
    public static readonly TimeSpan Validite = TimeSpan.FromHours(24);
    public const int RaisonMax = 200, ConfreresMax = 200;

    public static bool Permise(string arrivee, string reglage) => reglage == Choix || reglage == arrivee;

    /// <summary>Arrivée du produit : demande encore ouverte (expirée permise : la vente est toujours en attente) et voie permise par le réglage.</summary>
    public static void ExigerArrivee(DemandeConfrere d, string arrivee, string reglage)
    {
        if (d.Statut == Recue) throw new RegleMetierException($"La demande {d.Numero} est déjà reçue.");
        if (d.Statut == Annulee) throw new RegleMetierException($"La demande {d.Numero} est annulée.");
        if (!Permise(arrivee, reglage))
            throw new RegleMetierException(reglage == Achat
                ? "Réglage du titulaire : un produit demandé à un confrère entre par un achat (« Acheté »)."
                : "Réglage du titulaire : un produit demandé à un confrère entre par un échange reçu (« Reçu »).", "arrivee");
    }

    public static string Raison(string? texte)
    {
        var r = string.IsNullOrWhiteSpace(texte) ? null : texte.Trim();
        if (r is null || r.Length < 3) throw new RegleMetierException("Indiquez la raison de l’annulation (3 caractères au moins).", "raison");
        if (r.Length > RaisonMax) throw new RegleMetierException($"Raison : {RaisonMax} caractères au plus.", "raison");
        return r;
    }

    public static string? Etat(string? etat)
    {
        var e = string.IsNullOrWhiteSpace(etat) ? null : etat.Trim().ToLowerInvariant();
        if (e is not null && !Etats.Contains(e)) throw new RegleMetierException("État : ouvertes, expirées, reçues ou annulées.", "etat");
        return e;
    }
}

/// <summary>
/// Suivi des demandes à un confrère (droit stock.echanger) : liste, annulation, relance chez un confrère, achat au confrère. L'arrivée par
/// échange reçu passe par EnregistrerEchange (SaisieEchange.DemandeId). La création se fait à la Caisse, avec la mise en attente.
/// </summary>
public sealed class GererDemandesConfrere(IDemandesConfrere demandes, IEchangesOfficines echanges, IPermissionService droits, IHorloge horloge,
    Achats.Receptionner? receptionner = null, Caisse.ISignauxCaisse? signaux = null)
{
    public Task<Page<DemandeConfrere>> ListerAsync(FiltreDemandesConfrere f, DemandePage page, CancellationToken ct = default)
    {
        if (f.Du is { } du && f.Au is { } au && au < du) throw new RegleMetierException("La date de fin précède la date de début.", "periode");
        return demandes.PageAsync(f with { Etat = RegleDemandesConfrere.Etat(f.Etat) }, page, ct);
    }

    public Task<DemandeConfrere?> LireAsync(long id, CancellationToken ct = default) => demandes.LireAsync(id, ct);

    public async Task AnnulerAsync(long id, string? raison, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var r = RegleDemandesConfrere.Raison(raison);
        var d = await demandes.LireAsync(id, ct) ?? throw new RegleMetierException("Demande introuvable.");
        if (d.Statut != RegleDemandesConfrere.Ouverte) throw new RegleMetierException($"La demande {d.Numero} est déjà close.");
        await demandes.AnnulerAsync(id, r, utilisateurId, new JournalDansTransaction("demande_confrere_annulee", "demande_confrere", id,
            new Dictionary<string, object?> { ["numero"] = d.Numero, ["confrere"] = d.Confrere, ["raison"] = r }, Permissions.StockEchanger), ct);
        signaux?.Signaler(Caisse.SortesSignal.Attentes);
    }

    /// <summary>Relance (demande expirée ou refusée par le confrère) : chez le confrère choisi, pour 24 heures, mêmes produits.</summary>
    public async Task<string> RelancerAsync(long id, long confrereId, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var d = await demandes.LireAsync(id, ct) ?? throw new RegleMetierException("Demande introuvable.");
        if (d.Statut != RegleDemandesConfrere.Ouverte) throw new RegleMetierException($"La demande {d.Numero} est close : elle ne se relance pas.");
        if (d.PanierAttenteId is null) throw new RegleMetierException("La vente en attente n’existe plus : rien à relancer.");
        var c = await echanges.ConfrereAsync(confrereId, ct) ?? throw new RegleMetierException("Choisissez le confrère.", "confrere");
        if (!c.Actif) throw new RegleMetierException($"{c.Nom} est désactivé : réactivez sa fiche d’abord.", "confrere");
        // H2-1 : psychotropes toujours refusés vers une officine légère, même à la relance
        if (c.OfficineLegere)
            foreach (var l in d.Lignes)
                RegleEchanges.ExigerHorsLegere((await echanges.ProduitAsync(l.ProduitId, ct))?.SousRegistre == true, c, l.Produit, "confrere");
        var (_, numero) = await demandes.RelancerAsync(id, c.Id, utilisateurId, n => new JournalDansTransaction("demande_confrere_relancee",
            "demande_confrere", n.Id, new Dictionary<string, object?>
            {
                ["numero"] = n.Numero, ["relance_de"] = d.Numero, ["confrere_avant"] = d.Confrere, ["confrere"] = c.Nom
            }, Permissions.StockEchanger), ct);
        signaux?.Signaler(Caisse.SortesSignal.Attentes);
        return numero;
    }

    /// <summary>
    /// Arrivée par un achat au confrère (réglage « achat » ou « au choix ») : réception directe chez la fiche fournisseur du confrère
    /// (créée au premier achat) ; prix d'achat saisis par un ayant droit prix.modifier (règle des réceptions) ; dette du confrère comme
    /// fournisseur. Seuls les produits demandés ; psychotropes selon le réglage du titulaire (E3).
    /// </summary>
    /// <remarks>Décision du 2026-12-09 : prix d'achat proposé (dernier prix connu, sinon prix public), à remplacer par le prix payé ; un prix
    /// différent du proposé exige le droit de modifier un prix (journalisé). Réception directe, même en réception à l'aveugle. À la Caisse
    /// (<paramref name="depuisCaisse"/>) : droit de vendre au lieu du droit d'échanger.</remarks>
    public async Task<ArriveeDemande> AcheterAsync(long id, SaisieAchatDemande s, long utilisateurId, CancellationToken ct = default, bool depuisCaisse = false)
    {
        await ExigerReceptionAsync(utilisateurId, depuisCaisse, ct);
        var d = await demandes.LireAsync(id, ct) ?? throw new RegleMetierException("Demande introuvable.");
        var parametres = await echanges.ParametresAsync(ct);
        RegleDemandesConfrere.ExigerArrivee(d, RegleDemandesConfrere.Achat, parametres.EntreeDemande);
        var piece = RegleEchanges.Texte(s.NumeroPiece, 40, "numero_piece", "N° du bon ou de la facture")
            ?? throw new RegleMetierException("Indiquez le n° du bon ou de la facture du confrère.", "numero_piece");
        if (s.Lignes is null || s.Lignes.Count == 0) throw new RegleMetierException("Ajoutez au moins un produit.", "lignes");
        var lignes = new List<LigneReceptionSaisie>();
        var prixModifies = new List<string>();
        foreach (var l in s.Lignes)
        {
            var demande = d.Lignes.FirstOrDefault(x => x.ProduitId == l.ProduitId)
                ?? throw new RegleMetierException("Seuls les produits demandés au confrère s’achètent ici.", "produit");
            var produit = await echanges.ProduitAsync(l.ProduitId, ct) ?? throw new RegleMetierException("Produit introuvable.", "produit");
            if (produit.SousRegistre && await echanges.ConfrereAsync(d.ConfrereId, ct) is { } confrere)
                RegleEchanges.ExigerHorsLegere(true, confrere, produit.Produit);
            if (produit.SousRegistre && !parametres.PsychotropesAutorises)
                throw new RegleMetierException($"{produit.Produit} : psychotrope ou stupéfiant, non permis entre officines (réglage du titulaire).", "produit");
            RegleEchanges.Quantite(l.Quantite, demande.Produit);
            var (numero, peremption) = RegleEchanges.LotRecu(l.NumeroLot, l.DatePeremption, horloge.Aujourdhui, demande.Produit);
            if (l.PrixAchatHt < 0 || l.PrixAchatHt > RegleEchanges.PrixMax)
                throw new RegleMetierException($"{demande.Produit} : prix d’achat entre 0 et {RegleEchanges.PrixMax:N0} DA.", "prix");
            var prix = Math.Round(l.PrixAchatHt, 2, MidpointRounding.AwayFromZero);
            var propose = RegleEchanges.PrixAchatPropose(produit.DernierPrixAchat, produit.PrixPublic);
            if (prix != propose)
            {
                await droits.ExigerAsync(utilisateurId, Permissions.PrixModifier, "modifier le prix d’achat proposé", ct);
                prixModifies.Add($"{demande.Produit} : {(propose is { } pp ? pp.ToString("N2") : "aucun")} → {prix:N2}");
            }
            lignes.Add(new LigneReceptionSaisie(l.ProduitId, demande.Produit, numero, peremption, l.Quantite, prix));
        }
        var avant = await demandes.StockAsync(lignes.Select(x => x.ProduitId).Distinct().ToList(), ct);
        if (receptionner is null) throw new RegleMetierException("Réception indisponible.");
        var fournisseurId = await demandes.FournisseurDuConfrereAsync(d.ConfrereId, ct);
        var recue = await receptionner.ExecuterAchatConfrereAsync(new Achats.SaisieReception(fournisseurId, null, piece, piece, lignes), utilisateurId, ct);
        var rattachee = await demandes.RattacherReceptionAsync(id, recue.ReceptionId, utilisateurId, new JournalDansTransaction("demande_confrere_recue",
            "demande_confrere", id, new Dictionary<string, object?>
            {
                ["numero"] = d.Numero, ["confrere"] = d.Confrere, ["arrivee"] = RegleDemandesConfrere.Achat, ["reception_id"] = recue.ReceptionId,
                ["montant_ttc"] = recue.MontantTtc, ["reception_directe"] = true,
                ["prix_achat_modifies"] = prixModifies.Count == 0 ? null : string.Join(" ; ", prixModifies), ["depuis_caisse"] = depuisCaisse ? true : null
            }, depuisCaisse ? Permissions.CaisseVendre : Permissions.StockEchanger), ct);
        // Réception faite (stock entré) mais demande close entre-temps : dit tel quel, rien n'est défait
        if (!rattachee) throw new RegleMetierException($"Achat enregistré (stock entré), mais la demande {d.Numero} avait été close entre-temps.");
        signaux?.Signaler(Caisse.SortesSignal.Dispo);
        return new ArriveeDemande(recue.ReceptionId, piece, await StocksAsync(avant, lignes.Select(x => (x.ProduitId, x.Nom)), ct));
    }

    /// <summary>
    /// Arrivée par un échange reçu chez le confrère de la demande (décision du 2026-12-09) : l'échange est enregistré par
    /// <see cref="EnregistrerEchange"/> (prix d'achat proposé, modifiable avec le droit) ; le poste reçoit le stock avant et après l'entrée.
    /// </summary>
    public async Task<ArriveeDemande> RecevoirParEchangeAsync(long id, SaisieEchange s, EnregistrerEchange enregistrer, long utilisateurId,
        CancellationToken ct = default, bool depuisCaisse = false)
    {
        await ExigerReceptionAsync(utilisateurId, depuisCaisse, ct);
        var d = await demandes.LireAsync(id, ct) ?? throw new RegleMetierException("Demande introuvable.");
        var produits = d.Lignes.ToDictionary(l => l.ProduitId, l => l.Produit);
        if (s.Lignes.Any(l => l.ProduitId is not { } p || !produits.ContainsKey(p)))
            throw new RegleMetierException("Seuls les produits demandés au confrère se reçoivent ici.", "produit");
        var avant = await demandes.StockAsync(produits.Keys.ToList(), ct);
        var e = await enregistrer.ExecuterAsync(s with { DemandeId = id, ConfrereId = d.ConfrereId, Sens = RegleEchanges.Recu }, utilisateurId, ct, depuisCaisse);
        return new ArriveeDemande(e.Id, e.Numero, await StocksAsync(avant,
            s.Lignes.Select(l => l.ProduitId!.Value).Distinct().Select(p => (p, produits[p])), ct));
    }

    private Task ExigerReceptionAsync(long utilisateurId, bool depuisCaisse, CancellationToken ct) => depuisCaisse
        ? droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "recevoir à la caisse le produit demandé à un confrère", ct)
        : GererConfreres.ExigerAsync(droits, utilisateurId, ct);

    private async Task<IReadOnlyList<StockProduit>> StocksAsync(IReadOnlyDictionary<long, int> avant, IEnumerable<(long Id, string Nom)> produits,
        CancellationToken ct)
    {
        var liste = produits.ToList();
        var apres = await demandes.StockAsync(liste.Select(p => p.Id).ToList(), ct);
        return liste.Select(p => new StockProduit(p.Id, p.Nom, avant.GetValueOrDefault(p.Id), apres.GetValueOrDefault(p.Id))).ToList();
    }
}
