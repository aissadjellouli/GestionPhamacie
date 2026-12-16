using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Stock;

namespace Pharma.Application.Stock;

public sealed record ParametresInventaire(int SeuilBoites, decimal SeuilMontant);

/// <summary>Statut : a_compter, compte, conforme, ajuste, a_valider, valide ou refuse.</summary>
public sealed record LigneInventaire(
    long Id, long LotId, string Produit, string NumeroLot, DateOnly DatePeremption, bool DateAVerifier, string? Emplacement,
    decimal PrixAchatHt, int? Compte, DateOnly? DateVerifiee, string Statut, int? Theorique, int? Ecart, decimal? ValeurEcart,
    long ProduitId = 0, IReadOnlyList<CompteEmploye>? Comptes = null, long? TenuPar = null, string? TenuParNom = null,
    int? CompteUnites = null, int? TheoriqueUnites = null, int UnitesEntamees = 0, int? Contenance = null)
{
    /// <summary>
    /// Vente au détail (script 257) : le lot a des boîtes ouvertes (maintenant ou au comptage des unités), leurs unités sont à compter.
    /// </summary>
    public bool UnitesACompter => UnitesEntamees > 0 || TheoriqueUnites > 0 || CompteUnites is not null;
}

/// <summary>Compte d'un employé sur une ligne (script 230) ; le compte de la ligne est la somme des comptes des employés.</summary>
public sealed record CompteEmploye(long UtilisateurId, string Nom, int Compte, DateTime CompteLe);

/// <summary>CampagneEnCoursId : inventaire complet en cours auquel ce rayon appartient (répartition des rayons), sinon null.</summary>
public sealed record InventaireDetail(
    long Id, string Rayon, string Statut, DateTime CommenceLe, string CommencePar, DateTime? TermineLe, IReadOnlyList<LigneInventaire> Lignes,
    long? CampagneEnCoursId = null);

public sealed record InventaireResume(long Id, string Rayon, string Statut, DateTime CommenceLe, string CommencePar, DateTime? TermineLe,
    int Lignes, int Ecarts, int AValider, decimal ValeurEcarts);

/// <param name="CampagneId">Inventaire complet auquel le rayon compté est rattaché (null : inventaire tournant, d'un produit ou des sensibles).</param>
public sealed record EcartAValider(
    long LigneId, long InventaireId, string Rayon, string Produit, string NumeroLot, int Theorique, int Compte, int Ecart,
    decimal ValeurEcart, string ComptePar, DateTime CompteLe, long? CampagneId = null, int? EcartUnites = null, decimal? ValeurEcartUnites = null);

/// <summary>Résultat d'une ligne au moment de terminer : écart, valeur et décision.</summary>
/// <summary>Compte et Theorique : valeurs sur lesquelles l'écart a été calculé ; la base les relit sous verrou avant d'ajuster.</summary>
/// <summary>Vente au détail (script 257) : écart en unités des boîtes ouvertes, et comptage d'unités sur lequel il a été calculé.</summary>
public sealed record DecisionLigne(long LigneId, int Ecart, decimal ValeurEcart, DecisionEcart Decision, int? Compte = null, int? Theorique = null,
    int EcartUnites = 0, decimal ValeurEcartUnites = 0, int? CompteUnites = null, int? TheoriqueUnites = null);

public interface IInventaires
{
    Task<ParametresInventaire> ParametresAsync(CancellationToken ct = default);
    Task ModifierParametresAsync(ParametresInventaire p, CancellationToken ct = default);
    Task<IReadOnlyList<RayonInventaire>> RayonsAsync(CancellationToken ct = default);
    /// <summary>Crée l'inventaire et une ligne par lot en stock rangé dans le rayon (vente ou réserve).</summary>
    Task<long> CreerAsync(string rayon, long utilisateurId, CancellationToken ct = default);
    /// <summary>
    /// Inventaire d'un seul produit (tous ses lots en stock, rayon et réserve), demandé par une alerte. Inventaire de ce produit déjà en
    /// cours : renvoyé tel quel. Null si le produit n'a aucun lot en stock.
    /// </summary>
    Task<long?> CreerProduitAsync(long produitId, long utilisateurId, CancellationToken ct = default);
    Task<InventaireDetail?> DetailAsync(long id, CancellationToken ct = default);
    /// <summary>Enregistre le comptage et relève le stock théorique du lot à cet instant.</summary>
    Task EnregistrerComptageAsync(long ligneId, int compte, DateOnly? dateVerifiee, long utilisateurId, CancellationToken ct = default);
    /// <summary>
    /// Vente au détail (script 257) : unités comptées dans les boîtes ouvertes du lot, unités entamées relues à cet instant ; null efface
    /// le comptage. Un comptage déjà saisi n'est jamais écrasé (relecture du 2026-12-16) : RegleMetierException, il faut l'effacer d'abord.
    /// </summary>
    Task EnregistrerUnitesAsync(long ligneId, int? unites, long utilisateurId, CancellationToken ct = default) =>
        throw new NotSupportedException("Comptage des unités non pris en charge.");
    /// <summary>
    /// Une boîte scannée de plus sur la ligne, ajoutée en base de façon atomique (deux téléphones qui scannent le même lot
    /// au même instant comptent chacun leur boîte). Renvoie le nouveau compte, ou null si le maximum est atteint.
    /// </summary>
    /// <param name="boiteId">Boîte identifiée scannée : notée vue à cet inventaire ; déjà comptée dans cet inventaire : refus.</param>
    Task<int?> AjouterBoiteAsync(long ligneId, int compteMax, long utilisateurId, long? boiteId = null, CancellationToken ct = default);
    /// <summary>Boîte identifiée désignée par le code (étiquette interne ou n° de série du Data Matrix), sinon null.</summary>
    Task<long?> BoiteParCodeAsync(string code, CancellationToken ct = default);
    /// <summary>Lot désigné par une étiquette interne, un code de lot ou un Data Matrix (GTIN et lot) ; null sinon.</summary>
    Task<long?> LotParCodeAsync(string code, CancellationToken ct = default);
    /// <summary>Écarts, ajustements sous les seuils, dates vérifiées et fin de l'inventaire, en une transaction.</summary>
    /// <summary>
    /// Clôture en une transaction : inventaire verrouillé, comptes relus (un comptage changé depuis le calcul des écarts refuse la clôture),
    /// ajustements, puis journal (écrit dans la même transaction).
    /// </summary>
    Task TerminerAsync(long id, IReadOnlyList<DecisionLigne> decisions, long utilisateurId, JournalDansTransaction? journal = null, CancellationToken ct = default);
    Task AnnulerAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<EcartAValider>> EcartsAValiderAsync(CancellationToken ct = default);
    /// <summary>Valider applique l'ajustement au stock actuel ; refuser laisse le stock (recompter).</summary>
    Task DeciderAsync(long ligneId, bool valider, long utilisateurId, CancellationToken ct = default);
    /// <summary>Historique complet par page, les plus récents d'abord ; filtre rayon, état et période (date de début).</summary>
    Task<Pharma.Application.Commun.Page<InventaireResume>> HistoriquePageAsync(FiltreHistoriqueInventaire filtre, Pharma.Application.Commun.DemandePage page,
        CancellationToken ct = default);
    /// <summary>Produits sensibles : nombre, dernier comptage terminé, comptage en cours.</summary>
    Task<EtatSensibles> EtatSensiblesAsync(CancellationToken ct = default);
    /// <summary>Inventaire « Produits sensibles » (lots en stock des produits sensibles) ; celui en cours s'il existe ; null si rien à compter.</summary>
    Task<long?> CreerSensiblesAsync(long utilisateurId, CancellationToken ct = default);
}

/// <summary>Tableau de l'inventaire ; l'historique se lit à part, par page (ConsulterHistoriqueInventaires).</summary>
public sealed record TableauInventaire(
    IReadOnlyList<RayonInventaire> Rayons, RayonInventaire? Propose, ParametresInventaire Parametres,
    IReadOnlyList<EcartAValider> EcartsAValider, EtatSensibles? Sensibles = null);

/// <summary>Produits sensibles : comptage à part, régulier (réglage du Contrôle interne). Dernier : fin du dernier comptage.</summary>
public sealed record EtatSensibles(int Produits, DateTime? Dernier, long? EnCoursId);

/// <summary>Filtre de l'historique des inventaires : rayon, état (en_cours, termine, annule), période sur la date de début.</summary>
public sealed record FiltreHistoriqueInventaire(string? Rayon = null, string? Statut = null, DateOnly? Du = null, DateOnly? Au = null)
{
    public static readonly string[] Statuts = ["en_cours", "termine", "annule"];
    public static FiltreHistoriqueInventaire Lire(string? rayon, string? statut, DateOnly? du, DateOnly? au) =>
        new(string.IsNullOrWhiteSpace(rayon) ? null : rayon.Trim(), Statuts.Contains(statut) ? statut : null, du, au);
}

/// <summary>Historique des inventaires par page (règle des listes).</summary>
public sealed class ConsulterHistoriqueInventaires(IInventaires inventaires)
{
    public Task<Pharma.Application.Commun.Page<InventaireResume>> ExecuterAsync(FiltreHistoriqueInventaire filtre, Pharma.Application.Commun.DemandePage page,
        CancellationToken ct = default) => inventaires.HistoriquePageAsync(filtre, page, ct);
}

public sealed class ObtenirTableauInventaire(IInventaires inventaires)
{
    public async Task<TableauInventaire> ExecuterAsync(CancellationToken ct = default)
    {
        var rayons = await inventaires.RayonsAsync(ct);
        return new TableauInventaire(rayons, RegleInventaire.Proposer(rayons), await inventaires.ParametresAsync(ct),
            await inventaires.EcartsAValiderAsync(ct), await inventaires.EtatSensiblesAsync(ct));
    }
}

/// <summary>
/// Commence (ou reprend) l'inventaire d'un rayon. Pendant un inventaire complet (script 230) : en « rayons imposés », seulement ses
/// rayons ; en « rayons conseillés », un autre rayon après l'avertissement (aide confirmée, notée au journal une fois).
/// </summary>
public sealed class CommencerInventaire(IInventaires inventaires, IPermissionService droits, IInventairesEquipe? equipe = null, IJournal? journal = null)
{
    public async Task<long> ExecuterAsync(string? rayon, long utilisateurId, bool aide = false, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        var r = (await inventaires.RayonsAsync(ct)).FirstOrDefault(x => string.Equals(x.Rayon, rayon?.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new RegleMetierException("Rayon inconnu.");
        if (equipe is not null) await ControleEquipe.EntrerRayonAsync(equipe, journal, r.Rayon, aide, utilisateurId, ct);
        if (r.EnCoursId is { } enCours) return enCours;
        if (r.NombreLots == 0) throw new RegleMetierException($"Aucun lot en stock n’est rangé dans le rayon {r.Rayon}.");
        return await inventaires.CreerAsync(r.Rayon, utilisateurId, ct);
    }
}

/// <summary>
/// Inventaire d'un produit, demandé par l'alerte « ancien lot délaissé » (titulaire seul) : comptage à l'aveugle de tous ses lots,
/// écarts validés comme pour un rayon.
/// </summary>
/// <summary>Comptage des produits sensibles (choisis par le titulaire) : tous leurs lots en stock, à l'aveugle comme un rayon.</summary>
public sealed class CommencerInventaireSensibles(IInventaires inventaires, IPermissionService droits, ICampagnesInventaire? campagnes = null)
{
    public const string Rayon = "Produits sensibles";

    public async Task<long> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        // Inventaire complet « pharmacie fermée » : seul le comptage des rayons de l'inventaire complet ajuste le stock
        await StockFige.VerifierAsync(campagnes, "les comptages des produits sensibles reprennent", ct);
        return await inventaires.CreerSensiblesAsync(utilisateurId, ct)
               ?? throw new RegleMetierException("Aucun produit sensible en stock : rien à compter (le titulaire les choisit dans Contrôle interne).");
    }
}

public sealed class CommencerInventaireProduit(IInventaires inventaires, IPermissionService droits, ICampagnesInventaire? campagnes = null)
{
    public async Task<long> ExecuterAsync(long produitId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "lancer l’inventaire d’un produit", ct);
        await StockFige.VerifierAsync(campagnes, "les inventaires d’un produit reprennent", ct);
        return await inventaires.CreerProduitAsync(produitId, utilisateurId, ct)
               ?? throw new RegleMetierException("Ce produit n’a aucun lot en stock : rien à compter.");
    }
}

/// <summary>
/// Inventaire vu par l'employé. Pendant le comptage, le stock théorique et les écarts ne sont jamais renvoyés (comptage à l'aveugle).
/// </summary>
public sealed class ObtenirInventaire(IInventaires inventaires)
{
    public async Task<InventaireDetail?> ExecuterAsync(long id, CancellationToken ct = default)
    {
        if (await inventaires.DetailAsync(id, ct) is not { } d) return null;
        return d.Statut != "en_cours" ? d
            // Comptage à l'aveugle ; unités des boîtes ouvertes (script 257) : seul « à compter » reste visible (UnitesACompter)
            : d with { Lignes = d.Lignes.Select(l => l with { Theorique = null, Ecart = null, ValeurEcart = null, TheoriqueUnites = null,
                UnitesEntamees = l.UnitesACompter ? 1 : 0 }).ToList() };
    }
}

/// <summary>
/// Saisie à la main du nombre de boîtes d'une ligne : remplace le compte de l'employé qui saisit (script 230 : le compte de la ligne
/// est la somme des comptes des employés). Rayon et produit tenu contrôlés (ControleEquipe).
/// </summary>
public sealed class CompterLot(IInventaires inventaires, IPermissionService droits, IHorloge horloge, IInventairesEquipe? equipe = null)
{
    public async Task ExecuterAsync(long inventaireId, long ligneId, int compte, DateOnly? dateVerifiee, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        RegleInventaire.VerifierComptage(compte);
        RegleInventaire.VerifierDate(dateVerifiee, horloge.Aujourdhui);
        var d = await EnCours(inventaires, inventaireId, ct);
        var ligne = d.Lignes.FirstOrDefault(l => l.Id == ligneId) ?? throw new RegleMetierException("Ligne introuvable dans cet inventaire.");
        if (equipe is not null) await ControleEquipe.VerifierAsync(equipe, d, ligne, utilisateurId, ct);
        await inventaires.EnregistrerComptageAsync(ligne.Id, compte, ligne.DateAVerifier ? dateVerifiee : null, utilisateurId, ct);
    }

    internal static async Task<InventaireDetail> EnCours(IInventaires inventaires, long id, CancellationToken ct)
    {
        var d = await inventaires.DetailAsync(id, ct) ?? throw new RegleMetierException("Inventaire introuvable.");
        if (d.Statut != "en_cours") throw new RegleMetierException("Cet inventaire est terminé.");
        return d;
    }
}

/// <summary>
/// Scan d'une boîte pendant le comptage : une boîte de plus sur la ligne de son lot, au compte de l'employé qui scanne (script 230).
/// </summary>
/// <summary>
/// Vente au détail (script 257) : unités comptées dans les boîtes ouvertes d'un lot (0 si la boîte ouverte est introuvable). Même droit
/// et mêmes contrôles d'équipe que le comptage des boîtes.
/// </summary>
public sealed class CompterUnitesLot(IInventaires inventaires, IPermissionService droits, IInventairesEquipe? equipe = null)
{
    /// <param name="unites">null : efface le comptage (pour le refaire).</param>
    public async Task ExecuterAsync(long inventaireId, long ligneId, int? unites, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        if (unites is { } n) RegleInventaire.VerifierComptageUnites(n);
        var d = await CompterLot.EnCours(inventaires, inventaireId, ct);
        var ligne = d.Lignes.FirstOrDefault(l => l.Id == ligneId) ?? throw new RegleMetierException("Ligne introuvable dans cet inventaire.");
        // Relecture du 2026-12-16 : seulement un lot qui a des unités dans une boîte ouverte (jamais un produit qui n'est pas vendu au détail)
        if (!ligne.UnitesACompter)
            throw new RegleMetierException($"{ligne.Produit}, lot {ligne.NumeroLot} : aucune boîte ouverte au détail à compter.", RegleInventaire.ChampUnites);
        if (equipe is not null) await ControleEquipe.VerifierAsync(equipe, d, ligne, utilisateurId, ct);
        // Plusieurs employés (relecture du 2026-12-16) : un comptage d'unités déjà saisi n'est pas écrasé, il est effacé d'abord
        if (unites is not null && ligne.CompteUnites is { } deja)
            throw new RegleMetierException(RegleInventaire.MessageUnitesDejaComptees(deja), RegleInventaire.ChampUnites);
        await inventaires.EnregistrerUnitesAsync(ligne.Id, unites, utilisateurId, ct);
    }
}

public sealed class ScannerBoiteInventaire(IInventaires inventaires, IPermissionService droits, IInventairesEquipe? equipe = null)
{
    /// <remarks>
    /// DonneesNonLues (2026-12-14) : Data Matrix lu en partie seulement ; la boîte est comptée quand même (alerte non bloquante) et un
    /// refus porte aussi l'alerte. Le lot est cherché avec les seules données sûres du code (voir IInventaires.LotParCodeAsync).
    /// Vaut pour tout comptage, y compris celui des psychotropes (inventaire trimestriel, script 250).
    /// </remarks>
    public async Task<(long LigneId, string Produit, string NumeroLot, int Compte, bool DonneesNonLues)> ExecuterAsync(long inventaireId, string? code,
        long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        if (string.IsNullOrWhiteSpace(code)) throw new RegleMetierException("Code vide.");
        var nonLues = Gs1DataMatrix.DonneesNonLuesDans(code);
        try
        {
            var (ligneId, produit, numeroLot, compte) = await CompterAsync(inventaireId, code, utilisateurId, ct);
            return (ligneId, produit, numeroLot, compte, nonLues);
        }
        catch (RegleMetierException ex) when (nonLues)
        {
            throw new RegleMetierException(Gs1DataMatrix.AvecAlerte(ex.Message, true), ex.Champ);
        }
    }

    private async Task<(long LigneId, string Produit, string NumeroLot, int Compte)> CompterAsync(long inventaireId, string code, long utilisateurId,
        CancellationToken ct)
    {
        var d = await CompterLot.EnCours(inventaires, inventaireId, ct);
        var lotId = await inventaires.LotParCodeAsync(code.Trim(), ct)
                    ?? throw new RegleMetierException("Ce code ne désigne pas un lot précis : saisissez la quantité à la main.");
        var ligne = d.Lignes.FirstOrDefault(l => l.LotId == lotId)
                    ?? throw new RegleMetierException($"Cette boîte n’appartient pas au rayon {d.Rayon} : rangez-la à sa place.");
        if (equipe is not null) await ControleEquipe.VerifierAsync(equipe, d, ligne, utilisateurId, ct);
        // Le compte lu ci-dessus peut déjà être dépassé par un autre scan : l'ajout se fait en base, pas à partir de cette lecture
        // Boîte identifiée : notée vue à cet inventaire (boîtes fantômes), et jamais comptée deux fois
        var boite = await inventaires.BoiteParCodeAsync(code.Trim(), ct);
        var compte = await inventaires.AjouterBoiteAsync(ligne.Id, RegleInventaire.QuantiteMax, utilisateurId, boite, ct)
                     ?? throw new RegleMetierException($"Quantité comptée entre 0 et {RegleInventaire.QuantiteMax}.");
        return (ligne.Id, ligne.Produit, ligne.NumeroLot, compte);
    }
}

/// <param name="ValeurEcart">Valeur des écarts en boîtes et en unités (vente au détail).</param>
/// <param name="UnitesEcart">Vente au détail (script 257) : écart total en unités des boîtes ouvertes.</param>
public sealed record BilanInventaire(int Lignes, int Conformes, int Ajustes, int AValider, int BoitesEcart, decimal ValeurEcart, int UnitesEcart = 0);

/// <summary>
/// Fin du comptage : chaque écart est ajusté tout de suite s'il reste sous les seuils, sinon il attend le titulaire,
/// prévenu par SMS ou e-mail.
/// </summary>
public sealed class TerminerInventaire(IInventaires inventaires, IPermissionService droits, IAlertesTitulaire? alertes = null,
    Surveillance.Surveiller? surveillance = null, ITraceErreurs? trace = null, IHorloge? horloge = null, IMouvementsComptage? mouvements = null)
{
    /// <param name="confirme">
    /// Décision du titulaire du 2026-12-11 : si un autre employé a compté dans ce rayon depuis moins de 10 minutes, « Terminer » est refusé
    /// avec « <nom> a compté il y a N min : terminer quand même ? » tant que l'employé ne l'a pas confirmé (confirmation journalisée).
    /// </param>
    public async Task<BilanInventaire> ExecuterAsync(long id, long utilisateurId, CancellationToken ct = default, bool confirme = false)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "terminer un inventaire", ct);
        var d = await CompterLot.EnCours(inventaires, id, ct);
        var restants = d.Lignes.Count(l => l.Compte is null);
        if (restants > 0)
            throw new RegleMetierException($"{restants} lot(s) pas encore compté(s) : saisissez 0 si le lot est introuvable.");
        // Vente au détail (script 257) : les unités des boîtes ouvertes se comptent aussi
        var unitesRestantes = d.Lignes.Count(l => l.UnitesACompter && l.CompteUnites is null);
        if (unitesRestantes > 0)
            throw new RegleMetierException(
                $"{unitesRestantes} lot(s) avec une boîte ouverte au détail : comptez aussi ses unités (0 si la boîte ouverte est introuvable).",
                RegleInventaire.ChampUnites);
        var question = RegleInventaireEquipe.ConfirmationTerminer(
            d.Lignes.SelectMany(l => l.Comptes ?? []).Select(c => (c.UtilisateurId, c.Nom, c.CompteLe)), utilisateurId,
            horloge?.MaintenantUtc ?? DateTime.UtcNow);
        if (question is not null && !confirme) throw new RegleMetierException(question, RegleInventaireEquipe.ChampConfirmerTerminer);

        // Mouvements de stock pendant le comptage (script 234, décision du 2026-12-11) : chaque question a sa réponse avant la clôture ;
        // la réponse corrige l'écart (boîtes vendues déjà comptées retirées, boîtes entrées pas encore comptées ajoutées)
        var notes = mouvements is null ? [] : await mouvements.ListerAsync(id, ct);
        var enAttente = notes.Count(m => m.EnAttente);
        if (enAttente > 0)
            throw new RegleMetierException($"{enAttente} question(s) sur des boîtes vendues ou entrées pendant le comptage attendent votre réponse.",
                RegleMouvementsComptage.ChampQuestions);
        var corrections = notes.GroupBy(m => m.LigneId).ToDictionary(g => g.Key, g => g.Sum(m => m.Correction));

        var p = await inventaires.ParametresAsync(ct);
        var decisions = d.Lignes.Select(l =>
        {
            var ecart = l.Compte!.Value + corrections.GetValueOrDefault(l.Id) - (l.Theorique ?? 0);
            var valeur = Arrondi.Centime(ecart * l.PrixAchatHt);
            // Unités des boîtes ouvertes (script 257) : écart au prix d'achat d'une unité, seuils sur les boîtes équivalentes
            var ecartUnites = l.CompteUnites is { } cu ? cu - (l.TheoriqueUnites ?? 0) : 0;
            var contenance = l.Contenance ?? 1;
            var valeurUnites = RegleInventaire.ValeurUnites(ecartUnites, l.PrixAchatHt, contenance);
            return new DecisionLigne(l.Id, ecart, valeur,
                RegleInventaire.DeciderAvecUnites(ecart, ecartUnites, contenance, valeur + valeurUnites, p.SeuilBoites, p.SeuilMontant),
                l.Compte, l.Theorique, ecartUnites, valeurUnites, l.CompteUnites, l.TheoriqueUnites);
        }).ToList();

        var aValider = decisions.Where(x => x.Decision == DecisionEcart.AValider).ToList();
        var bilan = new BilanInventaire(decisions.Count, decisions.Count(x => x.Decision == DecisionEcart.Conforme),
            decisions.Count(x => x.Decision == DecisionEcart.Ajuste), aValider.Count,
            decisions.Sum(x => x.Ecart), decisions.Sum(x => x.ValeurEcart + x.ValeurEcartUnites), decisions.Sum(x => x.EcartUnites));

        // Journal des actions sensibles écrit dans la transaction de la clôture
        await inventaires.TerminerAsync(id, decisions, utilisateurId, new JournalDansTransaction("inventaire_termine", "inventaire", id,
            new Dictionary<string, object?>
            {
                ["rayon"] = d.Rayon, ["lots"] = bilan.Lignes, ["ajustes"] = bilan.Ajustes, ["a_valider"] = bilan.AValider,
                ["boites_ecart"] = bilan.BoitesEcart, ["valeur_ecart"] = bilan.ValeurEcart, ["unites_ecart"] = bilan.UnitesEcart == 0 ? null : bilan.UnitesEcart,
                // Terminé malgré le comptage récent d'un collègue, après confirmation (question posée, nom et minutes)
                ["termine_malgre_comptage_recent"] = question,
                // Mouvements pendant le comptage pris en compte (réponse de l'employé ou automatique), correction de l'écart
                ["mouvements_pendant_comptage"] = notes.Count == 0 ? null : notes.Select(m => new
                    { mouvement = m.Id, lot = m.NumeroLot, quantite = m.Quantite, reponse = m.Reponse, comptees = m.Comptees,
                      automatique = m.Automatique, correction = m.Correction }).ToList()
            }, Permissions.StockAjuster), ct);

        // L'inventaire est terminé : l'alerte ne le fait jamais échouer (échec : journal du serveur, bandeau du titulaire)
        if (alertes is not null && aValider.Count > 0)
            await Notifications.AlerteNonEnvoyeeSignalee.SansBlocageAsync(
                () => alertes.EcartsInventaireAsync(d.Rayon, aValider.Count, aValider.Sum(x => x.Ecart), aValider.Sum(x => x.ValeurEcart), ct),
                $"écarts d’inventaire du rayon {d.Rayon}", trace);
        // Surveillance : boîtes fantômes, boîtes manquantes ajustées (anomalies notifiées au titulaire)
        if (surveillance is not null) await surveillance.ExecuterAsync(ct);
        return bilan;
    }
}

public sealed class AnnulerInventaire(IInventaires inventaires, IPermissionService droits)
{
    public async Task ExecuterAsync(long id, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "annuler un inventaire", ct);
        await CompterLot.EnCours(inventaires, id, ct);
        await inventaires.AnnulerAsync(id, ct);
    }
}

/// <summary>Écart au-delà des seuils : validé (stock ajusté) ou refusé (à recompter) par le titulaire seulement.</summary>
public sealed class DeciderEcartInventaire(IInventaires inventaires, IPermissionService droits, IJournal journal, Surveillance.Surveiller? surveillance = null,
    ICampagnesInventaire? campagnes = null)
{
    public async Task ExecuterAsync(long ligneId, bool valider, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "valider un écart d’inventaire", ct);
        var ecart = (await inventaires.EcartsAValiderAsync(ct)).FirstOrDefault(e => e.LigneId == ligneId)
                    ?? throw new RegleMetierException("Cet écart a déjà été traité.");
        // Inventaire complet « pharmacie fermée » : les écarts de ses rayons se décident (c'est le comptage) ; un écart d'un inventaire
        // antérieur ajusterait le stock hors du comptage
        if (valider && await StockFige.FermeeAsync(campagnes, ct) is { } c && ecart.CampagneId != c.Id)
            throw new RegleMetierException(StockFige.Message("les écarts des inventaires antérieurs se décident"));
        await inventaires.DeciderAsync(ligneId, valider, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, valider ? "ecart_inventaire_valide" : "ecart_inventaire_refuse", "ligne_inventaire", ligneId,
            new Dictionary<string, object?>
            {
                ["rayon"] = ecart.Rayon, ["produit"] = ecart.Produit, ["lot"] = ecart.NumeroLot,
                ["theorique"] = ecart.Theorique, ["compte"] = ecart.Compte, ["ecart"] = ecart.Ecart, ["valeur"] = ecart.ValeurEcart,
                ["ecart_unites"] = ecart.EcartUnites, ["valeur_unites"] = ecart.ValeurEcartUnites
            }, Permissions.StockAjuster, ct);
        if (valider && surveillance is not null) await surveillance.ExecuterAsync(ct);
    }
}

public sealed class ModifierParametresInventaire(IInventaires inventaires, IPermissionService droits, IJournal journal, Reglages.IGardeReglagesCentraux? garde = null)
{
    public async Task ExecuterAsync(ParametresInventaire p, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "régler les seuils d’inventaire", ct);
        Pharma.Domain.Reglages.RegleInventaire.VerifierSeuils(p.SeuilBoites, p.SeuilMontant);
        if (garde is not null) await garde.ExigerModifiableAsync(Pharma.Domain.Reglages.TablesMutualisables.Inventaire, ct);
        var avant = await inventaires.ParametresAsync(ct);
        await inventaires.ModifierParametresAsync(p, ct);
        await journal.EcrireAsync(utilisateurId, "seuils_inventaire", "parametre_inventaire", 1,
            new Dictionary<string, object?>
            {
                ["seuil_boites"] = p.SeuilBoites, ["seuil_montant"] = p.SeuilMontant,
                ["avant"] = new { seuil_boites = avant.SeuilBoites, seuil_montant = avant.SeuilMontant },
                ["apres"] = new { seuil_boites = p.SeuilBoites, seuil_montant = p.SeuilMontant }
            }, Permissions.AdminParametres, ct);
    }
}
