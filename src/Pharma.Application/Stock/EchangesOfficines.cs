using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Stock;

// =====================================================================================================================================
// Échanges entre officines (décisions du titulaire du 2026-12-09, E1 à E5, H1 ; script 222)
// Une officine donne des produits à un confrère ou en reçoit ; chaque échange a une valeur (E1 : prix d'achat, prix public ou montant
// libre), un solde est tenu par confrère et se règle en produits (échange en sens inverse) ou en argent (E2). Psychotropes et
// stupéfiants : seulement si le titulaire l'a permis (E3), avec la décharge du décret 19-379 (art. 29) à notifier à la commission de
// wilaya. Droit « stock.echanger » (E4).
// =====================================================================================================================================

/// <summary>Fiche d'un confrère. Commune : nom (lu avec la fiche). Solde : positif = le confrère nous doit. OfficineLegere (script 235) : fiche
/// reliée à une officine légère par une mise en relation acceptée ; RelationEtat : état de la mise en relation vu à la dernière relève.
/// RelationConflit (script 238) : autre fiche déjà reliée à la même officine légère, quand l'acceptation n'a pas pu être appliquée.</summary>
public sealed record Confrere(long Id, string Nom, string? Pharmacien, string? Adresse, string? WilayaCode, string? Wilaya, int? CommuneId,
    string? Commune, string? Telephone, string? Email, bool EquipeTracodex, string? Note, bool Actif, decimal Solde = 0, Guid? OfficineReseau = null,
    bool OfficineLegere = false, string? RelationEtat = null, Guid? RelationLegere = null, string? RelationConflit = null,
    string? NumeroAgrement = null, string? NumeroOrdre = null)   // script 250 : imprimés sur la décharge d'un échange de psychotropes
{
    /// <summary>Mise en relation en attente de la réponse de l'officine légère, ou acceptée.</summary>
    public bool RelationOuverte => RelationEtat is "demandee" or "acceptee";
}

public sealed record SaisieConfrere(string? Nom, string? Pharmacien, string? Adresse, string? WilayaCode, int? CommuneId, string? Telephone,
    string? Email, bool EquipeTracodex, string? Note, string? NumeroAgrement = null, string? NumeroOrdre = null);

/// <summary>Ligne saisie. Don : LotId (lot à céder). Réception : ProduitId, n° de lot et péremption (le lot est créé ou complété).
/// PrixUnitaire : seulement pour une valeur « libre ».</summary>
/// <summary>Ligne d'échange. PrixAchatLot (réception, décision du 2026-12-09) : prix d'achat retenu pour le lot reçu ; vide : le prix proposé
/// (dernier prix d'achat connu, sinon prix public) ; un autre prix exige le droit de modifier un prix.</summary>
/// <summary>Boites (don, revue du 2026-12-16) : codes des boîtes identifiées scannées qui partent, comme à la sortie de stock.</summary>
public sealed record SaisieLigneEchange(long? LotId, long? ProduitId, string? NumeroLot, DateOnly? DatePeremption, int Quantite, decimal? PrixUnitaire,
    decimal? PrixAchatLot = null, IReadOnlyList<string>? Boites = null);

/// <summary>DemandeId (script 223) : échange reçu d'un produit demandé au confrère, la demande est close avec l'échange.</summary>
/// <summary>Remise (lot 2c-4) : échange donné en réponse à une demande reçue d'une officine du groupe, acceptée ; jamais saisie par l'API des
/// échanges (seulement par <see cref="GererDemandesRecues"/>).</summary>
public sealed record SaisieEchange(long ConfrereId, string? Sens, string? Valorisation, string? Commentaire, IReadOnlyList<SaisieLigneEchange> Lignes,
    long? DemandeId = null, RemiseDemandeRecue? Remise = null);

/// <summary>Demande reçue servie par l'échange donné : la demande (acceptée, pas encore servie) est reliée à l'échange dans la même transaction,
/// avec les lots annoncés au central.</summary>
public sealed record RemiseDemandeRecue(long DemandeRecueId, string Numero, IReadOnlyList<LotRemis> Lots);

/// <summary>Règlement du solde. Espèces (script 223) : Source « tiroir » (caisse ouverte du poste) ou « coffre » ; PartTiroir : complément pris
/// dans le tiroir pour un versement depuis le coffre.</summary>
public sealed record SaisieReglementEchange(long ConfrereId, string? Sens, string? Mode, decimal Montant, string? Reference, string? Commentaire,
    string? Source = null, decimal PartTiroir = 0);

/// <summary>Règlement validé, prêt à écrire : caisse du poste (tiroir ou complément) et nom du poste.</summary>
public sealed record ReglementEchangeAEcrire(SaisieReglementEchange Saisie, long? SessionId, string? Poste);

/// <summary>Lot proposé au don (lu sous verrou à l'écriture). PrixAchat : prix d'achat HT du lot ; PrixPublic : prix public du produit.</summary>
public sealed record LotEchangeable(long LotId, long ProduitId, string Produit, string NumeroLot, DateOnly DatePeremption, int Quantite, bool Bloque,
    bool SousRegistre, decimal PrixAchat, decimal? PrixPublic);

/// <summary>Produit reçu : prix d'achat HT le plus récent connu à l'officine (null : aucun), prix public.</summary>
/// <summary>StockVendable : boîtes ni périmées ni bloquées (décision du 2026-12-09 : demande à un confrère malgré le stock justifiée).</summary>
public sealed record ProduitEchangeable(long ProduitId, string Produit, bool SousRegistre, decimal? DernierPrixAchat, decimal? PrixPublic,
    int StockVendable = 0);

/// <summary>Ligne prête à écrire : don (LotId) ou réception (produit, n° de lot, péremption, prix d'achat du lot créé).</summary>
/// <summary>Boites (don) : boîtes identifiées scannées, seules marquées « cédées » ; null : tout le lot part, toutes ses boîtes identifiées.</summary>
public sealed record LigneEchangeAEcrire(long? LotId, long ProduitId, string Produit, string? NumeroLot, DateOnly? DatePeremption, int Quantite,
    decimal PrixUnitaire, decimal PrixAchatLot, IReadOnlyList<long>? Boites = null);

public sealed record EchangeAEcrire(long ConfrereId, string Confrere, string Sens, string Valorisation, string? Commentaire, bool SousRegistre,
    IReadOnlyList<LigneEchangeAEcrire> Lignes, long UtilisateurId, long? DemandeId = null, RemiseDemandeRecue? Remise = null);

public sealed record EchangeEcrit(long Id, string Numero, decimal Valeur);

public sealed record LigneEchange(string Produit, string NumeroLot, DateOnly DatePeremption, int Quantite, decimal PrixUnitaire);

/// <summary>Échange lu (liste et bon). NotifieLe : notification à la commission de wilaya (psychotropes).</summary>
public sealed record Echange(long Id, string Numero, DateTime Le, long ConfrereId, string Confrere, string Sens, string Valorisation, decimal Valeur,
    int Boites, bool SousRegistre, DateOnly? NotifieLe, string Employe, string? Commentaire, IReadOnlyList<LigneEchange> Lignes);

/// <summary>Règlement enregistré. Script 223 : source des espèces, complément du tiroir, caisse (ouverte ou non), contre-règlement (AnnuleId,
/// MotifAnnulation) ou règlement annulé (Annule), n° du bon de sortie du tiroir.</summary>
public sealed record ReglementEchange(long Id, DateTime Le, long ConfrereId, string Confrere, string Sens, string Mode, decimal Montant,
    string? Reference, string Employe, string? Source = null, decimal PartTiroir = 0, long? SessionId = null, bool SessionOuverte = false,
    long? AnnuleId = null, string? MotifAnnulation = null, bool Annule = false, string? NumeroBon = null, bool FigeLegere = false);

/// <summary>Filtre des échanges : confrère, sens, période (dates incluses), produit (partie du nom), à notifier seulement.</summary>
public sealed record FiltreEchanges(long? ConfrereId = null, string? Sens = null, DateOnly? Du = null, DateOnly? Au = null, string? Produit = null,
    bool ANotifier = false);

// Historique demandé par le titulaire le 2026-12-09 (« go points 1 à 4 ») : totaux de la liste filtrée, historique d'un confrère avec le solde
// après chaque ligne, balance par produit, balance à une date.

/// <summary>Totaux des échanges du filtre (toutes les pages) : nombre, boîtes et valeur données et reçues ; écart = donné − reçu.</summary>
public sealed record TotauxEchanges(int Nombre, int BoitesDonnees, decimal ValeurDonnee, int BoitesRecues, decimal ValeurRecue)
{
    public decimal Ecart => ValeurDonnee - ValeurRecue;
}

/// <summary>Ligne de l'historique d'un confrère : échange (donne, recu) ou règlement (argent_recu, argent_verse), n° ou référence (vide si
/// aucune), produits (échange) ou mode du règlement (« especes », « cheque »… suivi de « :annulation » pour un contre-règlement), boîtes, montant, solde après la ligne (positif : le confrère vous doit).</summary>
public sealed record MouvementConfrere(DateTime Le, string Nature, string Reference, string? Detail, int? Boites, decimal Montant, decimal SoldeApres);

/// <summary>Historique d'un confrère sur la période : solde au début, lignes (plus récentes d'abord), solde à la fin.</summary>
public sealed record HistoriqueConfrere(long ConfrereId, string Confrere, decimal SoldeDebut, Page<MouvementConfrere> Mouvements, decimal SoldeFin);

/// <summary>Balance par confrère et par produit sur la période : boîtes et valeur données et reçues.</summary>
public sealed record BalanceProduit(long ConfrereId, string Confrere, long ProduitId, string Produit, int BoitesDonnees, decimal ValeurDonnee,
    int BoitesRecues, decimal ValeurRecue);

public sealed record BalanceParProduit(Page<BalanceProduit> Lignes, BalanceProduit Totaux);

/// <summary>Une période de la balance : donné, reçu, argent reçu, argent versé, solde à la fin de la période (cumul depuis le début).</summary>
public sealed record PeriodeBalance(DateOnly Debut, decimal Donne, decimal Recu, decimal ArgentRecu, decimal ArgentVerse, decimal SoldeFin);

/// <summary>Balance d'un confrère (ou de tous) sur une période, découpée par jour, mois ou année.</summary>
public sealed record BalanceEchanges(decimal SoldeDebut, IReadOnlyList<PeriodeBalance> Periodes, decimal SoldeFin);

/// <summary>Balance d'un confrère sur la période (décision du 2026-12-09) : solde au début, mouvements, solde à la fin (positif : il doit).</summary>
public sealed record BalanceConfrere(long ConfrereId, string Confrere, decimal SoldeDebut, decimal Donne, decimal Recu, decimal ArgentRecu,
    decimal ArgentVerse, decimal SoldeFin);

/// <summary>Balance par confrère : page de confrères (soldes non réglés en tête) et totaux de tous les confrères du filtre.</summary>
public sealed record BalanceParConfrere(Page<BalanceConfrere> Confreres, BalanceConfrere Totaux);

/// <summary>Échange d'un confrère et sa valeur (lecture des échanges non compensés).</summary>
public sealed record EchangeValeur(long Id, string Numero, DateTime Le, string Sens, decimal Valeur);

/// <summary>Échange non compensé : la part de sa valeur que le solde n'a pas encore réglée (produits en sens inverse ou argent).</summary>
public sealed record EchangeNonCompense(long Id, string Numero, DateTime Le, string Sens, decimal Valeur, decimal Reste);

/// <summary>Solde d'un confrère au jour et échanges qui le composent encore.</summary>
public sealed record NonCompenses(long ConfrereId, string Confrere, decimal Solde, IReadOnlyList<EchangeNonCompense> Echanges, bool Tronque);

/// <summary>EntreeDemande (script 223) : arrivée d'un produit demandé à un confrère : echange, achat ou choix (du vendeur à chaque arrivée).</summary>
public sealed record ParametresEchange(bool PsychotropesAutorises, string ValorisationDefaut, string EntreeDemande = RegleDemandesConfrere.Choix);

public interface IEchangesOfficines
{
    Task<Page<Confrere>> ConfreresAsync(string? texte, bool inactifs, DemandePage page, CancellationToken ct = default);
    Task<Confrere?> ConfrereAsync(long id, CancellationToken ct = default);
    /// <summary>Crée (id null) ou modifie la fiche ; doublon (même nom, même wilaya) : RegleMetierException.</summary>
    Task<long> EnregistrerConfrereAsync(long? id, SaisieConfrere s, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task ActiverConfrereAsync(long id, bool actif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);

    Task<IReadOnlyList<LotEchangeable>> LotsAsync(long produitId, CancellationToken ct = default);
    Task<LotEchangeable?> LotAsync(long lotId, CancellationToken ct = default);
    /// <summary>Boîtes identifiées du lot encore en stock (code : étiquette interne, sinon n° de série).</summary>
    Task<IReadOnlyList<Achats.BoiteEnStock>> BoitesEnStockAsync(long lotId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Achats.BoiteEnStock>>([]);
    Task<ProduitEchangeable?> ProduitAsync(long produitId, CancellationToken ct = default);

    /// <summary>Échange, lots, mouvements, boîtes, réception (échange reçu) et journal en une transaction ; le stock d'un lot cédé est
    /// relu sous verrou (refus si insuffisant, bloqué ou périmé).</summary>
    Task<EchangeEcrit> EcrireEchangeAsync(EchangeAEcrire e, Func<EchangeEcrit, JournalDansTransaction> journal, CancellationToken ct = default);
    /// <summary>Règlement, argent du tiroir (bon de sortie) ou du coffre (complément du tiroir d'abord porté au coffre ; soldes relus sous verrou)
    /// et journal en une transaction.</summary>
    Task<long> EcrireReglementAsync(ReglementEchangeAEcrire r, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task<ReglementEchange?> ReglementAsync(long id, CancellationToken ct = default);
    /// <summary>Contre-règlement en sens inverse (jamais de suppression) : l'argent repart dans l'autre sens (tiroir de la caisse d'origine encore
    /// ouverte, ou coffre) ; refus s'il vient d'être annulé.</summary>
    Task<long> AnnulerReglementAsync(ReglementEchange original, string motif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task NoterNotificationAsync(long echangeId, DateOnly le, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);

    Task<Page<Echange>> EchangesAsync(FiltreEchanges filtre, DemandePage page, CancellationToken ct = default);
    Task<Echange?> EchangeAsync(long id, CancellationToken ct = default);
    Task<Page<ReglementEchange>> ReglementsAsync(long? confrereId, DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default);
    /// <summary>Balance : solde avant <paramref name="du"/>, mouvements par période (pas : jour, mois, annee), solde après <paramref name="au"/>.</summary>
    Task<BalanceEchanges> BalanceAsync(long? confrereId, DateOnly du, DateOnly au, string pas, CancellationToken ct = default);
    /// <summary>Balance de chaque confrère sur la période ; nonRegles : seulement les soldes de fin non nuls ; soldes non nuls en tête.</summary>
    Task<BalanceParConfrere> BalanceParConfrereAsync(DateOnly du, DateOnly au, bool nonRegles, DemandePage page, CancellationToken ct = default);
    /// <summary>Solde au jour du confrère et ses derniers échanges du sens donné (plus récents d'abord), au plus <paramref name="limite"/>.</summary>
    Task<(string Confrere, decimal Solde, IReadOnlyList<EchangeValeur> Echanges)?> SoldeEtEchangesAsync(long confrereId, string sens, int limite,
        CancellationToken ct = default);

    /// <summary>Totaux du filtre de la liste des échanges (toutes les pages).</summary>
    Task<TotauxEchanges> TotauxEchangesAsync(FiltreEchanges filtre, CancellationToken ct = default);
    /// <summary>Historique du confrère : échanges et règlements de la période, solde après chaque ligne (cumul depuis le premier échange) ; null : inconnu.</summary>
    Task<HistoriqueConfrere?> HistoriqueAsync(long confrereId, DateOnly du, DateOnly au, DemandePage page, CancellationToken ct = default);
    /// <summary>Balance par confrère et par produit (un confrère ou tous, produit filtré par son nom), totaux sur tout le filtre.</summary>
    Task<BalanceParProduit> BalanceParProduitAsync(long? confrereId, DateOnly du, DateOnly au, string? produit, DemandePage page, CancellationToken ct = default);

    Task<ParametresEchange> ParametresAsync(CancellationToken ct = default);
    Task EnregistrerParametresAsync(ParametresEchange p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
}

/// <summary>Règles des échanges, sans accès à la base (testées seules).</summary>
public static class RegleEchanges
{
    /// <summary>
    /// H2-1 (décision du 2026-12-09) : une officine légère n'a pas de registre des psychotropes dans Tracodex ; psychotropes et stupéfiants
    /// sont toujours refusés avec une fiche reliée à une officine légère (demande, relance, échange donné ou reçu, achat), quel que soit le
    /// réglage E3 du titulaire.
    /// </summary>
    public static void ExigerHorsLegere(bool sousRegistre, Confrere confrere, string produit, string champ = "produit")
    {
        if (sousRegistre && confrere.OfficineLegere)
            throw new RegleMetierException(
                $"{produit} : psychotrope ou stupéfiant, jamais échangé avec une officine légère ({confrere.Nom}).", champ);
    }

    public const string Donne = "donne", Recu = "recu";
    public static readonly string[] Sens = [Donne, Recu];
    public const string Achat = "achat", Public = "public", Libre = "libre";
    public static readonly string[] Valorisations = [Achat, Public, Libre];
    public static readonly string[] SensReglement = ["recu", "verse"];
    public static readonly string[] Modes = ["especes", "cheque", "virement", "autre"];
    /// <summary>H2-6 (script 237) : solde d'ouverture repris de la version légère ; jamais saisi ni annulé.</summary>
    public const string ModeReprise = "reprise";
    /// <summary>Règlement « à confirmer » d'une ancienne officine légère passée au logiciel complet : ne s'annule plus (revue du 2026-12-13).</summary>
    public const string MessageFigeLegere =
        "Ce règlement est encore « à confirmer » par une ancienne officine légère passée au logiciel complet : il ne s’annule plus (il est hors du solde d’ouverture repris). Réglez-le directement avec le confrère.";
    /// <summary>Espèces (décision du titulaire du 2026-12-09) : tiroir de la caisse ouverte du poste ou coffre, au choix à chaque règlement.</summary>
    public const string Tiroir = "tiroir", Coffre = "coffre";
    public static readonly string[] Sources = [Tiroir, Coffre];
    public static readonly string[] Pas = ["jour", "mois", "annee"];
    public const int LignesMax = 50, QuantiteMax = 100_000;
    public const decimal PrixMax = 10_000_000m, MontantMax = 100_000_000m;
    /// <summary>Balance par jour : 400 jours au plus ; par mois : 10 ans ; par année : sans limite utile.</summary>
    public const int JoursMaxParJour = 400, MoisMax = 240, AnneesMax = 100;

    public static string? Texte(string? t, int max, string champ, string libelle)
    {
        var v = string.IsNullOrWhiteSpace(t) ? null : t.Trim();
        if (v is { Length: var n } && n > max) throw new RegleMetierException($"{libelle} : {max} caractères au plus.", champ);
        return v;
    }

    public static SaisieConfrere Confrere(SaisieConfrere s)
    {
        var nom = Texte(s.Nom, 120, "nom", "Nom de la pharmacie");
        if (nom is null || nom.Length < 2) throw new RegleMetierException("Indiquez le nom de la pharmacie (2 caractères au moins).", "nom");
        var tel = Texte(s.Telephone, 30, "telephone", "Téléphone");
        if (tel is not null && !tel.All(c => char.IsDigit(c) || c is ' ' or '+' or '.' or '-' or '(' or ')'))
            throw new RegleMetierException("Téléphone : chiffres, espaces et + seulement.", "telephone");
        var email = Texte(s.Email, 200, "email", "E-mail");
        // Contrôle commun des coordonnées (2026-12-15) : une vraie adresse nom@domaine.ext, plus seulement la présence d'un « @ »
        if (email is not null && !Pharma.Domain.Notifications.ControleCoordonnees.PeutRecevoirEmail(email))
            throw new RegleMetierException("E-mail invalide : adresse de la forme nom@domaine.dz attendue.", "email");
        return s with
        {
            Nom = nom, Pharmacien = Texte(s.Pharmacien, 120, "pharmacien", "Pharmacien"), Adresse = Texte(s.Adresse, 300, "adresse", "Adresse"),
            WilayaCode = Texte(s.WilayaCode, 3, "wilaya", "Wilaya"), Telephone = tel, Email = email, Note = Texte(s.Note, 500, "note", "Note"),
            NumeroAgrement = Texte(s.NumeroAgrement, 60, "numero_agrement", "N° d’agrément"),
            NumeroOrdre = Texte(s.NumeroOrdre, 40, "numero_ordre", "N° d’inscription à l’Ordre")
        };
    }

    /// <summary>Valeur unitaire d'une ligne selon le choix (E1). Don : prix d'achat du lot ; réception : dernier prix d'achat connu.</summary>
    /// <summary>Prix d'achat proposé pour un produit reçu d'un confrère (décision du 2026-12-09) : dernier prix d'achat connu, sinon prix public.</summary>
    public static decimal? PrixAchatPropose(decimal? dernierPrixAchat, decimal? prixPublic) => dernierPrixAchat ?? prixPublic;

    public static decimal PrixUnitaire(string valorisation, decimal? prixAchat, decimal? prixPublic, decimal? libre, string produit)
    {
        var prix = valorisation switch
        {
            Achat => prixAchat is > 0 ? prixAchat.Value
                : throw new RegleMetierException($"{produit} : aucun prix d’achat connu à l’officine. Choisissez « prix public » ou « montant libre ».", "valorisation"),
            Public => prixPublic is > 0 ? prixPublic.Value
                : throw new RegleMetierException($"{produit} : pas de prix public. Choisissez « prix d’achat » ou « montant libre ».", "valorisation"),
            _ => libre ?? throw new RegleMetierException($"{produit} : indiquez la valeur d’une boîte.", "prix")
        };
        if (prix < 0 || prix > PrixMax) throw new RegleMetierException($"{produit} : valeur d’une boîte entre 0 et {PrixMax:N0} DA.", "prix");
        return Math.Round(prix, 2, MidpointRounding.AwayFromZero);
    }

    public static void Quantite(int quantite, string produit)
    {
        if (quantite < 1 || quantite > QuantiteMax) throw new RegleMetierException($"{produit} : de 1 à {QuantiteMax:N0} boîtes.", "quantite");
    }

    /// <summary>Lot reçu : n° obligatoire (40 caractères au plus, mis en majuscules), péremption pas encore passée.</summary>
    public static (string Numero, DateOnly Peremption) LotRecu(string? numero, DateOnly? peremption, DateOnly aujourdhui, string produit)
    {
        var n = Texte(numero, 40, "numero_lot", "N° de lot")?.ToUpperInvariant()
            ?? throw new RegleMetierException($"{produit} : indiquez le n° de lot inscrit sur la boîte.", "numero_lot");
        if (peremption is null) throw new RegleMetierException($"{produit} : indiquez la date de péremption.", "peremption");
        if (peremption.Value <= aujourdhui) throw new RegleMetierException($"{produit} : lot périmé, il ne peut pas être reçu.", "peremption");
        return (n, peremption.Value);
    }

    /// <summary>Découpe de la balance : pas connu et période bornée (par jour, 400 jours au plus).</summary>
    /// <summary>Échanges lus au plus pour le détail des non compensés.</summary>
    public const int NonCompensesMax = 200;

    /// <summary>
    /// Échanges non compensés (décision du 2026-12-09) : le solde se règle d'abord sur les échanges les plus anciens ; restent dus les plus
    /// récents du sens du solde (positif : produits donnés, négatif : produits reçus), jusqu'à couvrir le solde, le plus ancien en partie.
    /// </summary>
    public static IReadOnlyList<EchangeNonCompense> NonCompenses(decimal solde, IReadOnlyList<EchangeValeur> echangesRecentsDAbord)
    {
        var reste = Math.Abs(solde);
        var liste = new List<EchangeNonCompense>();
        foreach (var e in echangesRecentsDAbord)
        {
            if (reste <= 0) break;
            var part = Math.Min(e.Valeur, reste);
            if (part <= 0) continue;
            liste.Add(new EchangeNonCompense(e.Id, e.Numero, e.Le, e.Sens, e.Valeur, part));
            reste -= part;
        }
        return liste;
    }

    public static string PasBalance(string? pas, DateOnly du, DateOnly au)
    {
        var p = string.IsNullOrWhiteSpace(pas) ? "mois" : pas.Trim().ToLowerInvariant();
        if (!Pas.Contains(p)) throw new RegleMetierException("Découpe : jour, mois ou année.", "pas");
        if (au < du) throw new RegleMetierException("La date de fin précède la date de début.", "periode");
        if (p == "jour" && au.DayNumber - du.DayNumber >= JoursMaxParJour)
            throw new RegleMetierException($"Par jour : {JoursMaxParJour} jours au plus. Choisissez « par mois ».", "pas");
        if (p == "mois" && (au.Year - du.Year) * 12 + au.Month - du.Month >= MoisMax)
            throw new RegleMetierException($"Par mois : {MoisMax / 12} ans au plus. Choisissez « par année ».", "pas");
        if (au.Year - du.Year >= AnneesMax) throw new RegleMetierException($"Période de {AnneesMax} ans au plus.", "periode");
        return p;
    }
}

/// <summary>Fiches des confrères : lecture (stock.echanger ou stock.consulter), création et modification (stock.echanger), journalisées.</summary>
public sealed class GererConfreres(IEchangesOfficines echanges, IPermissionService droits)
{
    public Task<Page<Confrere>> ListerAsync(string? texte, bool inactifs, DemandePage page, CancellationToken ct = default) =>
        echanges.ConfreresAsync(RegleEchanges.Texte(texte, 80, "recherche", "Recherche"), inactifs, page, ct);

    public async Task<long> EnregistrerAsync(long? id, SaisieConfrere saisie, long utilisateurId, CancellationToken ct = default)
    {
        await ExigerAsync(droits, utilisateurId, ct);
        var s = RegleEchanges.Confrere(saisie);
        if (id is { } existant && await echanges.ConfrereAsync(existant, ct) is null) throw new RegleMetierException("Confrère introuvable.");
        return await echanges.EnregistrerConfrereAsync(id, s, utilisateurId, new JournalDansTransaction(
            id is null ? "confrere_cree" : "confrere_modifie", "confrere", id,
            new Dictionary<string, object?>
            {
                ["nom"] = s.Nom, ["wilaya"] = s.WilayaCode, ["equipe_tracodex"] = s.EquipeTracodex, ["numero_agrement"] = s.NumeroAgrement,
                ["numero_ordre"] = s.NumeroOrdre
            },
            Permissions.StockEchanger), ct);
    }

    public async Task ActiverAsync(long id, bool actif, long utilisateurId, CancellationToken ct = default)
    {
        await ExigerAsync(droits, utilisateurId, ct);
        var c = await echanges.ConfrereAsync(id, ct) ?? throw new RegleMetierException("Confrère introuvable.");
        if (c.Actif == actif) return;
        await echanges.ActiverConfrereAsync(id, actif, utilisateurId, new JournalDansTransaction(actif ? "confrere_reactive" : "confrere_desactive",
            "confrere", id, new Dictionary<string, object?> { ["nom"] = c.Nom }, Permissions.StockEchanger), ct);
    }

    internal static async Task ExigerAsync(IPermissionService droits, long utilisateurId, CancellationToken ct)
    {
        if (!await droits.APermissionAsync(utilisateurId, Permissions.StockEchanger, ct))
            throw new DroitRefuseException(Permissions.StockEchanger, "échanger des produits avec un confrère");
    }
}

/// <summary>Enregistrement d'un échange (don ou réception) ou d'un règlement du solde.</summary>
public sealed class EnregistrerEchange(IEchangesOfficines echanges, IPermissionService droits, IHorloge? horloge = null,
    Caisse.ISignauxCaisse? signaux = null, IDemandesConfrere? demandes = null, Caisse.ISessionsCaisse? sessions = null,
    ICampagnesInventaire? campagnes = null)
{
    /// <param name="depuisCaisse">Réception à la Caisse d'un produit demandé à un confrère (décision du 2026-12-09) : droit de vendre au lieu
    /// du droit d'échanger, seulement pour une demande et en réception.</param>
    public async Task<EchangeEcrit> ExecuterAsync(SaisieEchange s, long utilisateurId, CancellationToken ct = default, bool depuisCaisse = false)
    {
        if (!depuisCaisse) await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        else if (s.DemandeId is null || s.Sens?.Trim().ToLowerInvariant() != RegleEchanges.Recu)
            throw new RegleMetierException("À la Caisse, seul le produit demandé à un confrère se reçoit.");
        else await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "recevoir à la caisse le produit demandé à un confrère", ct);
        var prixModifies = new List<string>();
        var droitPrix = (bool?)null;
        var sens = s.Sens?.Trim().ToLowerInvariant();
        if (sens is null || !RegleEchanges.Sens.Contains(sens)) throw new RegleMetierException("Choisissez : je donne ou je reçois.", "sens");
        // Inventaire complet « pharmacie fermée » : échange donné (sortie) ou reçu (entrée), remise d'une demande de confrère comprise
        await StockFige.VerifierAsync(campagnes, "les échanges entre officines reprennent", ct);
        var valorisation = s.Valorisation?.Trim().ToLowerInvariant();
        if (valorisation is null || !RegleEchanges.Valorisations.Contains(valorisation))
            throw new RegleMetierException("Choisissez la valeur : prix d’achat, prix public ou montant libre.", "valorisation");
        var commentaire = RegleEchanges.Texte(s.Commentaire, 300, "commentaire", "Commentaire");
        var confrere = await echanges.ConfrereAsync(s.ConfrereId, ct) ?? throw new RegleMetierException("Choisissez le confrère.", "confrere");
        if (!confrere.Actif) throw new RegleMetierException($"{confrere.Nom} est désactivé : réactivez sa fiche d’abord.", "confrere");
        if (s.DemandeId is { } demandeId)
        {
            // Script 223 : produit demandé à ce confrère pour une vente en attente ; arrivée par échange permise par le réglage du titulaire
            if (demandes is null) throw new RegleMetierException("Demandes à un confrère indisponibles.");
            var d = await demandes.LireAsync(demandeId, ct) ?? throw new RegleMetierException("Demande au confrère introuvable.");
            RegleDemandesConfrere.ExigerArrivee(d, RegleDemandesConfrere.Echange, (await echanges.ParametresAsync(ct)).EntreeDemande);
            if (sens != RegleEchanges.Recu) throw new RegleMetierException("Un produit demandé à un confrère arrive par un échange reçu.", "sens");
            if (d.ConfrereId != confrere.Id) throw new RegleMetierException($"La demande {d.Numero} est adressée à {d.Confrere}.", "confrere");
        }
        if (s.Remise is not null && (sens != RegleEchanges.Donne || s.DemandeId is not null))
            throw new RegleMetierException("Une demande reçue d’un confrère se sert par un échange donné.", "sens");
        if (s.Lignes is null || s.Lignes.Count == 0) throw new RegleMetierException("Ajoutez au moins un produit.", "lignes");
        if (s.Lignes.Count > RegleEchanges.LignesMax) throw new RegleMetierException($"{RegleEchanges.LignesMax} produits au plus par échange.", "lignes");

        var parametres = await echanges.ParametresAsync(ct);
        var aujourdhui = horloge?.Aujourdhui ?? DateOnly.FromDateTime(DateTime.Today);
        var lignes = new List<LigneEchangeAEcrire>();
        foreach (var l in s.Lignes)
        {
            if (sens == RegleEchanges.Donne)
            {
                var lot = l.LotId is { } id ? await echanges.LotAsync(id, ct) : null;
                if (lot is null) throw new RegleMetierException("Choisissez le lot à donner.", "lot");
                RegleEchanges.Quantite(l.Quantite, lot.Produit);
                if (lignes.Any(x => x.LotId == lot.LotId)) throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : déjà dans l’échange.", "lot");
                if (l.Quantite > lot.Quantite) throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : {lot.Quantite} boîte(s) en stock.", "quantite");
                if (lot.Bloque) throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : lot bloqué, il ne peut pas être donné.", "lot");
                if (lot.DatePeremption <= aujourdhui) throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : lot périmé, il ne peut pas être donné.", "lot");
                RegleEchanges.ExigerHorsLegere(lot.SousRegistre, confrere, lot.Produit, "lot");
                ExigerRegistre(lot.SousRegistre, parametres, lot.Produit);
                var prix = RegleEchanges.PrixUnitaire(valorisation, lot.PrixAchat, lot.PrixPublic, l.PrixUnitaire, lot.Produit);
                // Revue du 2026-12-16 : les boîtes identifiées qui partent sont scannées (jamais les plus anciennes du lot à leur place)
                var boites = DeclarerSortieStock.BoitesScannees(new LotEnStock(lot.LotId, lot.ProduitId, lot.Produit, lot.NumeroLot, lot.DatePeremption,
                    lot.Quantite, lot.Bloque, lot.SousRegistre), l.Quantite, l.Boites, await echanges.BoitesEnStockAsync(lot.LotId, ct));
                lignes.Add(new(lot.LotId, lot.ProduitId, lot.Produit, lot.NumeroLot, lot.DatePeremption, l.Quantite, prix, lot.PrixAchat, boites));
            }
            else
            {
                var produit = l.ProduitId is { } pid ? await echanges.ProduitAsync(pid, ct) : null;
                if (produit is null) throw new RegleMetierException("Choisissez le produit reçu.", "produit");
                RegleEchanges.Quantite(l.Quantite, produit.Produit);
                var (numero, peremption) = RegleEchanges.LotRecu(l.NumeroLot, l.DatePeremption, aujourdhui, produit.Produit);
                if (lignes.Any(x => x.ProduitId == produit.ProduitId && x.NumeroLot == numero && x.DatePeremption == peremption))
                    throw new RegleMetierException($"{produit.Produit}, lot {numero} : déjà dans l’échange.", "lot");
                RegleEchanges.ExigerHorsLegere(produit.SousRegistre, confrere, produit.Produit);
                ExigerRegistre(produit.SousRegistre, parametres, produit.Produit);
                var prix = RegleEchanges.PrixUnitaire(valorisation, produit.DernierPrixAchat, produit.PrixPublic, l.PrixUnitaire, produit.Produit);
                // Prix d'achat du lot reçu (décision du 2026-12-09) : proposé (dernier prix d'achat connu, sinon prix public), modifiable avec
                // le droit de modifier un prix ; sans prix connu, il se saisit
                var propose = RegleEchanges.PrixAchatPropose(produit.DernierPrixAchat, produit.PrixPublic);
                var retenu = l.PrixAchatLot is { } saisi ? Math.Round(saisi, 2, MidpointRounding.AwayFromZero)
                    : propose ?? throw new RegleMetierException($"{produit.Produit} : aucun prix d’achat connu, indiquez-le.", "prix_achat");
                if (retenu < 0 || retenu > RegleEchanges.PrixMax)
                    throw new RegleMetierException($"{produit.Produit} : prix d’achat entre 0 et {RegleEchanges.PrixMax:N0} DA.", "prix_achat");
                if (retenu != propose)
                {
                    droitPrix ??= await droits.APermissionAsync(utilisateurId, Permissions.PrixModifier, ct);
                    if (droitPrix != true) throw new DroitRefuseException(Permissions.PrixModifier, "modifier le prix d’achat proposé");
                    prixModifies.Add($"{produit.Produit} : {(propose is { } pp ? pp.ToString("N2") : "aucun")} → {retenu:N2}");
                }
                lignes.Add(new(null, produit.ProduitId, produit.Produit, numero, peremption, l.Quantite, prix, retenu));
            }
        }
        var sousRegistre = false;
        foreach (var l in lignes)
            if (sens == RegleEchanges.Donne ? (await echanges.LotAsync(l.LotId!.Value, ct))!.SousRegistre : (await echanges.ProduitAsync(l.ProduitId, ct))!.SousRegistre)
                sousRegistre = true;

        var ecrit = await echanges.EcrireEchangeAsync(new EchangeAEcrire(confrere.Id, confrere.Nom, sens, valorisation, commentaire, sousRegistre, lignes, utilisateurId,
                s.DemandeId, s.Remise),
            e => new JournalDansTransaction(sens == RegleEchanges.Donne ? "echange_donne" : "echange_recu", "echange_officine", e.Id,
                new Dictionary<string, object?>
                {
                    ["numero"] = e.Numero, ["confrere"] = confrere.Nom, ["valorisation"] = valorisation, ["valeur"] = e.Valeur,
                    ["boites"] = lignes.Sum(x => x.Quantite), ["produits"] = lignes.Count, ["sous_registre"] = sousRegistre,
                    ["prix_achat_modifies"] = prixModifies.Count == 0 ? null : string.Join(" ; ", prixModifies), ["depuis_caisse"] = depuisCaisse ? true : null,
                    ["demande_recue"] = s.Remise?.Numero
                }, depuisCaisse ? Permissions.CaisseVendre : Permissions.StockEchanger), ct);
        // Produit reçu : l'alerte « produit redevenu disponible » (ventes en attente) est relue tout de suite
        if (sens == RegleEchanges.Recu) signaux?.Signaler(Caisse.SortesSignal.Dispo);
        return ecrit;
    }

    private static void ExigerRegistre(bool sousRegistre, ParametresEchange p, string produit)
    {
        if (sousRegistre && !p.PsychotropesAutorises)
            throw new RegleMetierException(
                $"{produit} : psychotrope ou stupéfiant. Les échanges de ces produits ne sont pas permis (réglage du titulaire, écran Échanges › Réglages).", "lot");
    }

    public async Task<long> ReglerAsync(SaisieReglementEchange s, long utilisateurId, CancellationToken ct = default, string? poste = null)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var sens = s.Sens?.Trim().ToLowerInvariant();
        if (sens is null || !RegleEchanges.SensReglement.Contains(sens)) throw new RegleMetierException("Choisissez : argent reçu du confrère ou versé au confrère.", "sens");
        var mode = s.Mode?.Trim().ToLowerInvariant();
        if (mode is null || !RegleEchanges.Modes.Contains(mode)) throw new RegleMetierException("Choisissez le mode : espèces, chèque, virement ou autre.", "mode");
        if (s.Montant <= 0 || s.Montant > RegleEchanges.MontantMax)
            throw new RegleMetierException($"Montant entre 0,01 et {RegleEchanges.MontantMax:N0} DA.", "montant");
        var confrere = await echanges.ConfrereAsync(s.ConfrereId, ct) ?? throw new RegleMetierException("Choisissez le confrère.", "confrere");
        var montant = Math.Round(s.Montant, 2, MidpointRounding.AwayFromZero);
        var (source, part, sessionId) = await SourceEspecesAsync(s, sens, mode, montant, utilisateurId, poste, ct);
        var r = s with
        {
            Sens = sens, Mode = mode, Montant = montant, Source = source, PartTiroir = part,
            Reference = RegleEchanges.Texte(s.Reference, 100, "reference", "Référence"), Commentaire = RegleEchanges.Texte(s.Commentaire, 300, "commentaire", "Commentaire")
        };
        var nomPoste = sessionId is null ? null : poste?.Trim();
        return await echanges.EcrireReglementAsync(new ReglementEchangeAEcrire(r, sessionId, nomPoste), utilisateurId,
            new JournalDansTransaction("echange_reglement", "confrere", confrere.Id,
                new Dictionary<string, object?>
                {
                    ["confrere"] = confrere.Nom, ["sens"] = sens, ["mode"] = mode, ["montant"] = r.Montant, ["source"] = source, ["part_tiroir"] = part,
                    ["poste"] = nomPoste
                }, source == RegleEchanges.Coffre ? Permissions.TresorerieGerer : Permissions.StockEchanger), ct);
    }

    /// <summary>
    /// Espèces (décision du titulaire du 2026-12-09) : tiroir (caisse ouverte du poste, droit d'échanger ; un versement ne dépasse pas le contenu
    /// présumé du tiroir) ou coffre (droit de gérer la trésorerie ; versement : complément possible du tiroir de la caisse ouverte du poste).
    /// Autres modes : ni tiroir ni coffre.
    /// </summary>
    private async Task<(string? Source, decimal Part, long? SessionId)> SourceEspecesAsync(SaisieReglementEchange s, string sens, string mode, decimal montant,
        long utilisateurId, string? poste, CancellationToken ct)
    {
        if (mode != "especes") return (null, 0, null);
        var source = s.Source?.Trim().ToLowerInvariant();
        if (source is null || !RegleEchanges.Sources.Contains(source))
            throw new RegleMetierException("Espèces : choisissez d’où vient ou où va l’argent, le tiroir de la caisse ou le coffre.", "source");
        var part = Math.Round(s.PartTiroir, 2, MidpointRounding.AwayFromZero);
        if (part < 0 || part > montant) throw new RegleMetierException("Le complément du tiroir est compris entre 0 et le montant.", "tiroir");
        if (part > 0 && (source != RegleEchanges.Coffre || sens != "verse"))
            throw new RegleMetierException("Le complément du tiroir ne sert qu’à verser de l’argent depuis le coffre.", "tiroir");
        if (source == RegleEchanges.Coffre)
            await droits.ExigerAsync(utilisateurId, Permissions.TresorerieGerer, "régler un confrère en espèces avec le coffre", ct);
        if (source == RegleEchanges.Coffre && part == 0) return (source, 0, null);
        if (sessions is null) throw new RegleMetierException("Caisse indisponible.");
        var session = await sessions.SessionDuPosteAsync(Caisse.PosteCaisse.Exiger(poste), ct)
                      ?? throw new RegleMetierException(source == RegleEchanges.Tiroir
                          ? "Ouvrez la caisse de ce poste pour régler en espèces avec le tiroir, ou choisissez le coffre."
                          : "Ouvrez la caisse de ce poste pour prendre un complément dans le tiroir.", source == RegleEchanges.Tiroir ? "source" : "tiroir");
        var sortie = source == RegleEchanges.Tiroir ? (sens == "verse" ? montant : 0) : part;
        if (sortie > 0) await Caisse.EspecesTiroir.VerifierAsync(sessions, droits, session, sortie, utilisateurId, ct);
        return (source, part, session.Id);
    }

    /// <summary>
    /// Annulation tracée d'un règlement (décision du titulaire du 2026-12-09) : contre-règlement en sens inverse, motif de 3 à 200 caractères,
    /// une seule fois, jamais sur une annulation. Tiroir : seulement tant que la caisse d'origine est ouverte (sinon le titulaire corrige en
    /// trésorerie). Coffre : droit de gérer la trésorerie. L'argent repart dans l'autre sens ; un complément du tiroir reste au coffre.
    /// </summary>
    public async Task<long> AnnulerReglementAsync(long id, string? motif, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var m = motif?.Trim();
        if (m is null || m.Length < 3 || m.Length > 200) throw new RegleMetierException("Indiquez le motif de l’annulation (3 à 200 caractères).", "motif");
        var r = await echanges.ReglementAsync(id, ct) ?? throw new RegleMetierException("Règlement introuvable.");
        if (r.AnnuleId is not null) throw new RegleMetierException("Une annulation ne s’annule pas.");
        if (r.Annule) throw new RegleMetierException("Ce règlement est déjà annulé.");
        // H2-6 (script 237) : le solde d'ouverture repris de la version légère ne s'annule pas (la base le refuse aussi)
        if (r.Mode == RegleEchanges.ModeReprise) throw new RegleMetierException("Un solde repris de la version légère ne s’annule pas.");
        // Revue du 2026-12-13 : règlement encore « à confirmer » par une ancienne légère passée au logiciel complet (gelé au central, script
        // central 134 ; hors du solde d'ouverture repris) : il ne s'annule plus (sinon l'historique repris changerait). Relu sous verrou par le dépôt.
        if (r.FigeLegere) throw new RegleMetierException(RegleEchanges.MessageFigeLegere);
        if (r.Source == RegleEchanges.Coffre)
            await droits.ExigerAsync(utilisateurId, Permissions.TresorerieGerer, "annuler un règlement d’un confrère passé par le coffre", ct);
        if (r.Source == RegleEchanges.Tiroir && !r.SessionOuverte)
            throw new RegleMetierException("La caisse de ce règlement est clôturée : le titulaire corrige en trésorerie (entrée ou sortie du coffre).");
        return await echanges.AnnulerReglementAsync(r, m, utilisateurId, new JournalDansTransaction("echange_reglement_annule", "echange_reglement", r.Id,
            new Dictionary<string, object?>
            {
                ["confrere"] = r.Confrere, ["sens"] = r.Sens, ["mode"] = r.Mode, ["montant"] = r.Montant, ["source"] = r.Source, ["motif"] = m
            }, r.Source == RegleEchanges.Coffre ? Permissions.TresorerieGerer : Permissions.StockEchanger), ct);
    }

    /// <summary>Décharge d'un psychotrope notifiée à la commission de wilaya (décret 19-379, art. 29) : date notée une fois.</summary>
    public async Task NoterNotificationAsync(long echangeId, DateOnly le, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var e = await echanges.EchangeAsync(echangeId, ct) ?? throw new RegleMetierException("Échange introuvable.");
        if (!e.SousRegistre) throw new RegleMetierException("Cet échange ne contient aucun psychotrope : rien à notifier.");
        if (e.NotifieLe is not null) throw new RegleMetierException($"Notification déjà notée le {e.NotifieLe:dd/MM/yyyy}.");
        var aujourdhui = horloge?.Aujourdhui ?? DateOnly.FromDateTime(DateTime.Today);
        if (le > aujourdhui) throw new RegleMetierException("La date de notification ne peut pas être dans le futur.", "notifie_le");
        if (le < DateOnly.FromDateTime(e.Le)) throw new RegleMetierException("La notification ne peut pas précéder l’échange.", "notifie_le");
        await echanges.NoterNotificationAsync(echangeId, le, utilisateurId, new JournalDansTransaction("echange_notifie_commission", "echange_officine", echangeId,
            new Dictionary<string, object?> { ["numero"] = e.Numero, ["notifie_le"] = le.ToString("yyyy-MM-dd") }, Permissions.StockEchanger), ct);
    }
}

/// <summary>Lecture : échanges, règlements, balance (stock.echanger ou stock.consulter, contrôlé par la route).</summary>
public sealed class ConsulterEchanges(IEchangesOfficines echanges)
{
    public Task<Page<Echange>> EchangesAsync(FiltreEchanges f, DemandePage page, CancellationToken ct = default)
    {
        if (f.Du is { } du && f.Au is { } au && au < du) throw new RegleMetierException("La date de fin précède la date de début.", "periode");
        if (f.Sens is { } s && !RegleEchanges.Sens.Contains(s)) throw new RegleMetierException("Sens inconnu.", "sens");
        return echanges.EchangesAsync(f with { Produit = RegleEchanges.Texte(f.Produit, 80, "produit", "Produit") }, page, ct);
    }

    public Task<Echange?> EchangeAsync(long id, CancellationToken ct = default) => echanges.EchangeAsync(id, ct);

    /// <summary>Totaux sous la liste (point 1 du 2026-12-09) : même filtre que la liste.</summary>
    public Task<TotauxEchanges> TotauxAsync(FiltreEchanges f, CancellationToken ct = default)
    {
        if (f.Du is { } du && f.Au is { } au && au < du) throw new RegleMetierException("La date de fin précède la date de début.", "periode");
        if (f.Sens is { } s && !RegleEchanges.Sens.Contains(s)) throw new RegleMetierException("Sens inconnu.", "sens");
        return echanges.TotauxEchangesAsync(f with { Produit = RegleEchanges.Texte(f.Produit, 80, "produit", "Produit") }, ct);
    }

    /// <summary>Historique d'un confrère (point 2) : chaque échange et règlement avec le solde après la ligne ; période de 100 ans au plus.</summary>
    public async Task<HistoriqueConfrere> HistoriqueAsync(long confrereId, DateOnly du, DateOnly au, DemandePage page, CancellationToken ct = default)
    {
        RegleEchanges.PasBalance("annee", du, au);
        return await echanges.HistoriqueAsync(confrereId, du, au, page, ct) ?? throw new RegleMetierException("Confrère introuvable.", "confrere");
    }

    /// <summary>Balance par produit (point 3) : un confrère ou tous, produit cherché par son nom.</summary>
    public Task<BalanceParProduit> BalanceParProduitAsync(long? confrereId, DateOnly du, DateOnly au, string? produit, DemandePage page,
        CancellationToken ct = default)
    {
        RegleEchanges.PasBalance("annee", du, au);
        return echanges.BalanceParProduitAsync(confrereId, du, au, RegleEchanges.Texte(produit, 80, "produit", "Produit"), page, ct);
    }

    /// <summary>Balance à une date (point 4) : solde de chaque confrère à la fin du jour choisi (non nuls en tête).</summary>
    public Task<BalanceParConfrere> BalanceALaDateAsync(DateOnly le, bool nonRegles, DemandePage page, CancellationToken ct = default) =>
        echanges.BalanceParConfrereAsync(le, le, nonRegles, page, ct);

    public Task<Page<ReglementEchange>> ReglementsAsync(long? confrereId, DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default)
    {
        if (du is { } d && au is { } a && a < d) throw new RegleMetierException("La date de fin précède la date de début.", "periode");
        return echanges.ReglementsAsync(confrereId, du, au, page, ct);
    }

    public Task<BalanceEchanges> BalanceAsync(long? confrereId, DateOnly du, DateOnly au, string? pas, CancellationToken ct = default) =>
        echanges.BalanceAsync(confrereId, du, au, RegleEchanges.PasBalance(pas, du, au), ct);

    /// <summary>Balance par confrère sur la période (décision du 2026-12-09) : tableau paginé, soldes non réglés en tête, totaux.</summary>
    public Task<BalanceParConfrere> BalanceParConfrereAsync(DateOnly du, DateOnly au, bool nonRegles, DemandePage page, CancellationToken ct = default)
    {
        RegleEchanges.PasBalance("annee", du, au);
        return echanges.BalanceParConfrereAsync(du, au, nonRegles, page, ct);
    }

    /// <summary>Échanges sans paiement qui composent encore le solde au jour du confrère (décision du 2026-12-09).</summary>
    public async Task<NonCompenses> NonCompensesAsync(long confrereId, CancellationToken ct = default)
    {
        var solde = await echanges.SoldeEtEchangesAsync(confrereId, RegleEchanges.Donne, 0, ct) ?? throw new RegleMetierException("Confrère introuvable.");
        if (solde.Solde == 0) return new NonCompenses(confrereId, solde.Confrere, 0, [], false);
        var sens = solde.Solde > 0 ? RegleEchanges.Donne : RegleEchanges.Recu;
        var lu = (await echanges.SoldeEtEchangesAsync(confrereId, sens, RegleEchanges.NonCompensesMax, ct))!.Value;
        var liste = RegleEchanges.NonCompenses(lu.Solde, lu.Echanges);
        return new NonCompenses(confrereId, lu.Confrere, lu.Solde, liste, liste.Sum(e => e.Reste) < Math.Abs(lu.Solde));
    }
}

/// <summary>Contenu du bon d'échange (décharge) : identité de l'officine, fiche du confrère, échange et ses lignes.</summary>
public sealed record ContenuBonEchange(Administration.IdentitePharmacie Pharmacie, Confrere Confrere, Echange Echange);

public interface IDocumentsEchanges
{
    byte[] BonEchange(ContenuBonEchange contenu);
}

/// <summary>
/// Bon d'échange en PDF, réimprimable à tout moment (l'échange ne change jamais) : cédant et bénéficiaire, produits, lots, péremptions,
/// quantités et valeur, signatures et cachets des deux officines. Psychotropes : mention de la décharge du décret exécutif 19-379, art. 29.
/// </summary>
public sealed class ImprimerBonEchange(IEchangesOfficines echanges, Administration.IPharmacie pharmacie, IDocumentsEchanges documents)
{
    /// <summary>Null : échange introuvable.</summary>
    public async Task<(byte[] Pdf, string NomFichier)?> ExecuterAsync(long echangeId, CancellationToken ct = default)
    {
        if (await echanges.EchangeAsync(echangeId, ct) is not { } e) return null;
        var confrere = await echanges.ConfrereAsync(e.ConfrereId, ct)
            ?? new Confrere(e.ConfrereId, e.Confrere, null, null, null, null, null, null, null, null, false, null, true);
        var pdf = documents.BonEchange(new ContenuBonEchange(await pharmacie.LireAsync(ct), confrere, e));
        return (pdf, $"bon_echange_{e.Numero}.pdf");
    }
}

/// <summary>Réglages des échanges : lecture par tout employé qui échange ; changement par le titulaire seul, journalisé (ancienne valeur).</summary>
public sealed class ReglerEchanges(IEchangesOfficines echanges, IPermissionService droits)
{
    public Task<ParametresEchange> LireAsync(CancellationToken ct = default) => echanges.ParametresAsync(ct);

    public async Task EnregistrerAsync(ParametresEchange p, long utilisateurId, CancellationToken ct = default)
    {
        if (!await droits.EstTitulaireAsync(utilisateurId, ct))
            throw new DroitRefuseException(PermissionServiceExtensions.MarqueTitulaire, "régler les échanges entre officines");
        if (!RegleEchanges.Valorisations.Contains(p.ValorisationDefaut)) throw new RegleMetierException("Valeur proposée inconnue.", "valorisation");
        if (!RegleDemandesConfrere.Entrees.Contains(p.EntreeDemande))
            throw new RegleMetierException("Arrivée d’un produit demandé : échange reçu, achat ou au choix du vendeur.", "entree_demande");
        var avant = await echanges.ParametresAsync(ct);
        if (avant == p) return;
        await echanges.EnregistrerParametresAsync(p, utilisateurId, new JournalDansTransaction("echange_reglages", "parametre_echange", 1,
            new Dictionary<string, object?>
            {
                ["psychotropes_avant"] = avant.PsychotropesAutorises, ["psychotropes"] = p.PsychotropesAutorises,
                ["valorisation_avant"] = avant.ValorisationDefaut, ["valorisation"] = p.ValorisationDefaut,
                ["entree_demande_avant"] = avant.EntreeDemande, ["entree_demande"] = p.EntreeDemande
            }, null), ct);
    }
}
