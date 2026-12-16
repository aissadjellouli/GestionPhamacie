namespace Pharma.Shared;

// ---- Volet Chifa : compléments (2026-11-15, script 100) ----

/// <summary>Centre payeur d'un organisme Chifa (CNAS, CASNOS).</summary>
public sealed record CentrePayeurDto(long Id, long OrganismeId, string OrganismeCode, string Code, string Nom, bool Actif);
public sealed record CentrePayeurSaisie(long OrganismeId, string Code, string Nom, bool Actif = true);

/// <summary>Informations Chifa d'une vente ; RetenirCentre : le centre devient le centre habituel du patient.</summary>
public sealed record ChifaInfosSaisie(DateOnly? DateSoins, long? CentrePayeurId, long? SaisiParId, string? MajorationType, decimal MajorationMontant,
    bool RetenirCentre = false);

/// <summary>Exclusion du traitement Chifa : motif de la liste « chifa_exclusion », texte pour « Autre ».</summary>
public sealed record ExclusionChifaRequete(string MotifCode, string? Texte);

/// <summary>Vente Chifa (Finances › Chifa) : informations Chifa et exclusion éventuelle.</summary>
public sealed record VenteChifaDto(long Id, string Numero, DateTime Date, string Statut, bool DansBordereau, bool Rattachee,
    long? PatientId, string? Patient, string? NumAssure, long? OrganismeId, string? Organisme, string Vendeur, long VendeurId,
    decimal Total, decimal PartOrganisme, string? FactureChifa,
    DateOnly? DateSoins, long? CentrePayeurId, string? CentrePayeur, long? SaisiParId, string? SaisiPar,
    string? MajorationType, string? Majoration, decimal MajorationMontant,
    DateTime? ExclueLe, string? ExcluePar, string? Exclusion, long? CentreHabituelId, decimal Fae = 0, bool MajorationCalculee = false)
{
    /// <summary>Part organisme facturée : part de la caisse plus la majoration (D-3) et le FAE (script 203).</summary>
    public decimal PartOrganismeTotale => PartOrganisme + MajorationMontant + Fae;
}

/// <summary>Code de la nomenclature CNAS et ses indicateurs de majoration (script 203, Administration › Nomenclature CNAS et majoration).</summary>
public sealed record CodeCnasDto(string Code, string Nom, string? Dosage, string? Conditionnement, string? Forme, string? Dci, string? NumEnregistrement,
    string Niveau, string? Pays, long? ProduitId, string? Produit, string? StatutDeduit, bool Majorable20, bool Exclu10, bool AValider,
    string? ValidePar, DateTime? ValideLe, string? Laboratoire = null, bool LienIncertain = false, string? Candidats = null);

/// <summary>Liste paginée des codes CNAS et compteurs (codes, à valider, majorables, produits remboursables sans code CNAS, liens incertains).</summary>
public sealed record NomenclatureCnasDto(PageDto<CodeCnasDto> Page, int Codes, int AValider, int Majorables, int ProduitsSansCode, int LiensIncertains = 0);

/// <summary>
/// Validation groupée (titulaire) : filtre courant (recherche, état, laboratoire), codes de la page (null : tout le filtre), majorable 20 %
/// oui ou non ; Confirmer faux : nombre de codes touchés seulement.
/// </summary>
public sealed record LotCodesCnasRequete(string? Recherche, string? Etat, string? Laboratoire, IReadOnlyList<string>? Codes, bool Majorable20, bool Confirmer);
/// <summary>Codes touchés par une validation groupée (liens incertains exclus).</summary>
public sealed record LotCodesCnasDto(int Nombre);

/// <summary>Indicateurs choisis par le titulaire pour un code CNAS.</summary>
public sealed record IndicateursCnasSaisie(bool Majorable20, bool Exclu10);

/// <summary>Employé proposé pour « saisi dans Chifa par ».</summary>
public sealed record EmployeChoixDto(long Id, string Nom);

/// <summary>
/// Conflit de n° de facture Chifa (script 101, 2026-11-15) : ancien n° (colonne obsolète) et chifa_facture différentes
/// (NumeroActuel null : recopie impossible, n° déjà porté par une autre vente). ValeurRetenue null : à trancher par le titulaire.
/// </summary>
public sealed record ConflitFactureDto(long VenteId, string NumeroVente, DateTime DateVente, string AncienNumero, string? NumeroActuel,
    string? ValeurRetenue, DateTime? TrancheLe, string? TranchePar);

/// <summary>N° de facture Chifa retenu par le titulaire (8 chiffres).</summary>
public sealed record TrancherConflitFactureRequete(string ValeurRetenue);

// ---- Bordereaux Chifa / MDN (script 110) ----

/// <summary>
/// Bordereau : Statut preparation, depose, paye_partiel, paye (rejets à traiter), solde. Reste = attendu − versé − rejeté ;
/// Ecart = déclaré − attendu (rouge s'il n'est pas nul) ; Impaye : déposé non soldé au-delà du délai réglé.
/// </summary>
public sealed record BordereauDto(long Id, long OrganismeId, string Organisme, string Canal, long? CentrePayeurId, string? CentrePayeur,
    string Numero, DateOnly PeriodeDebut, DateOnly PeriodeFin, DateOnly? DateDepot, string Statut, string StatutLibelle, decimal? MontantDeclare,
    int Ventes, decimal Attendu, decimal Rejete, int RejetsATraiter, decimal Verse, decimal Reste, decimal? Ecart, DateTime CreeLe, string? CreePar,
    bool Impaye);

/// <summary>Facture (vente) d'un bordereau : Suite redeposer, perte, patient, ou null (rejet à traiter).</summary>
public sealed record LigneBordereauDto(long VenteId, string NumeroVente, DateTime DateVente, long? PatientId, string? Patient, string? FactureChifa,
    decimal PartOrganisme, DateTime AjouteLe, DateTime? RejeteLe, string? Motif, decimal MontantRejete, string? Suite, string? SuiteLibelle,
    DateTime? SuiteLe, string? SuitePar);

public sealed record VersementBordereauDto(long MouvementId, DateOnly Date, string Compte, string? Reference, decimal Montant);

/// <summary>Historique d'un bordereau : entrées du journal (action, date, employé, détails lisibles).</summary>
public sealed record HistoriqueBordereauDto(DateTime Date, string Employe, string Action, string? Details);

public sealed record FicheBordereauDto(BordereauDto Bordereau, IReadOnlyList<LigneBordereauDto> Lignes, IReadOnlyList<VersementBordereauDto> Versements);

public sealed record VenteADeposerDto(long VenteId, string Numero, DateTime Date, long OrganismeId, string Organisme, string Canal,
    long? CentrePayeurId, string? CentrePayeur, long? PatientId, string? Patient, string? FactureChifa, decimal PartOrganisme, bool Redeposee, bool EnRetard);

public sealed record CompteursBordereauxDto(int VentesADeposer, int VentesEnRetard, decimal MontantADeposer, int BordereauxImpayes, decimal MontantImpaye,
    int RejetsATraiter);

/// <summary>Nouveau bordereau (n° de CHIFA-Officine) ou modification de son en-tête en préparation.</summary>
public sealed record BordereauSaisie(long OrganismeId, long? CentrePayeurId, string Numero, DateOnly PeriodeDebut, DateOnly PeriodeFin, decimal? MontantDeclare);

/// <summary>Ventes cochées, ou « toutes » celles du filtre (Toutes non null : centre, recherche, retard).</summary>
public sealed record AjoutVentesBordereauRequete(IReadOnlyList<long>? Ventes, FiltreVentesADeposerDto? Toutes = null);
public sealed record FiltreVentesADeposerDto(long? CentrePayeurId, string? Recherche, bool RetardSeulement);
public sealed record AjoutFactureBordereauRequete(string FactureChifa);
public sealed record DepotBordereauRequete(DateOnly? Date);

/// <summary>Rejet : motif (liste rejet_chifa, texte pour « Autre »), montant ≤ part organisme ; Suite facultative (redeposer, perte, patient).</summary>
public sealed record RejetChifaRequete(string MotifCode, string? Texte, decimal Montant, string? Suite);
public sealed record SuiteRejetRequete(string Suite);

// ---- Lot B Chifa (script 206) : factures signées de CHIFA-Officine lues dans une copie de STOCK.mdb ----

/// <summary>Lecture d'une copie de STOCK.mdb : qui, quand, fichier, date de la copie, nombres (lues, lignes, nouvelles, modifiées, ignorées).</summary>
public sealed record LectureChifaOfficineDto(long Id, DateTime LuLe, string LuPar, string Fichier, long Octets, DateTime CopieDu, int Factures, int Lignes,
    int Nouvelles, int Modifiees, int Ignorees);

/// <summary>Copie réglée sur le serveur (Reglee, nom du fichier) et dernière lecture.</summary>
public sealed record EtatChifaOfficineDto(bool Reglee, string? Fichier, LectureChifaOfficineDto? Derniere);

/// <summary>
/// Facture signée de CHIFA-Officine : VenteId / VenteNumero (rapprochée d'une vente validée de même n°), exclusion, absente de la dernière
/// copie lue ; TotalOrganisme = dû par la caisse (part organisme + majoration + FAE).
/// </summary>
public sealed record FactureChifaOfficineDto(string Numero, DateOnly DateFacture, DateOnly? DateSoins, string? NumBordereau, string? EtatBordereau,
    string? Caisse, int Lignes, int Boites, decimal MontantOrdonnance, decimal PartAssure, decimal PartOrganisme, string? MajorationType,
    decimal MajorationMontant, decimal Fae, decimal TotalOrganisme, long? VenteId, string? VenteNumero, DateTime? ExclueLe, string? ExcluePar,
    string? Exclusion, bool AbsenteDerniereCopie, DateTime PremiereLecture);

/// <summary>« CHIFA non traitées » : page du filtre et synthèse du mois (factures non traitées, dû par la caisse).</summary>
public sealed record ListeChifaOfficineDto(PageDto<FactureChifaOfficineDto> Page, int NonTraitees, decimal TotalNonTraitees);

/// <summary>Ligne d'une facture signée : nom CNAS, notre produit (null : code non rapproché) et son stock vendable.</summary>
public sealed record LigneFactureChifaOfficineDto(int Rang, string CodeCnas, string? NomCnas, long? ProduitId, string? Produit, decimal Prix, int Quantite,
    int? DureeJours, decimal Montant, decimal PartAssure, decimal PartOrganisme, int? StockVendable);

public sealed record FicheFactureChifaOfficineDto(FactureChifaOfficineDto Facture, IReadOnlyList<LigneFactureChifaOfficineDto> Lignes);

/// <summary>Contrôle avant signature (caisse, tiers payant CNAS ou CASNOS) : lignes du panier (une par lot servi).</summary>
/// <summary>PrixChifa : prix du volet Chifa pour ce produit (null : ligne hors volet) ; l'écart se mesure alors au prix Chifa.</summary>
public sealed record LigneControleChifaDto(long ProduitId, int Quantite, decimal Prix, decimal? PrixChifa = null);
public sealed record ControleChifaRequete(IReadOnlyList<LigneControleChifaDto> Lignes);

/// <summary>Différence relevée : Rouge = à corriger avant de signer dans CHIFA-Officine ; sinon information.</summary>
public sealed record DifferenceChifaDto(string Code, string Texte, bool Rouge);

/// <summary>Résultat par produit (lignes d'un même produit regroupées) : code CNAS à saisir dans CHIFA-Officine, stock vendable, différences.</summary>
public sealed record ResultatControleChifaDto(long ProduitId, string Produit, string? CodeCnas, string? NomCnas, int Quantite, int Stock, decimal Prix,
    decimal? TarifReference, IReadOnlyList<DifferenceChifaDto> Differences, bool Rouge);

/// <summary>Liste CHIFA de la vente (passerelle, lot P1) : lignes du panier (une par lot servi) et durée du traitement de l'ordonnance saisie (facultative).</summary>
public sealed record EntreeListeChifaDto(long ProduitId, int Quantite);
/// <summary>Traitements : choix du vendeur (durée, posologie) par produit, lot 2 du connecteur Chifa (script 261).</summary>
public sealed record ListeChifaRequete(IReadOnlyList<EntreeListeChifaDto> Lignes, int? DureeTraitementJours = null,
    IReadOnlyList<TraitementChifaDto>? Traitements = null);

/// <summary>Posologie (lot 2 du connecteur Chifa, script 261) : quantité par prise, unité, prises par jour.</summary>
public sealed record PosologieChifaDto(decimal ParPrise, string Unite, int PrisesParJour)
{
    /// <summary>Même texte que le serveur (PosologieChifa.Texte) : « 1 comprimé × 3 par jour ».</summary>
    public string Texte => $"{ParPrise.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} {Unite} × {PrisesParJour} par jour";
}

/// <summary>Choix proposés à l'écran (mêmes valeurs que RegleTraitementChifa côté serveur, vérifié par un test).</summary>
public static class ChoixTraitementChifa
{
    public static readonly IReadOnlyList<int> DureesProposees = [3, 7, 10, 14, 21];
    public const int DureeMax = 3650;
    public static readonly IReadOnlyList<string> UnitesProposees =
        ["comprimé", "gélule", "sachet", "cuillère", "ml", "goutte", "suppositoire", "ampoule", "application", "inhalation", "injection"];
    public const string SourceVendeur = "vendeur", SourceOrdonnance = "ordonnance", SourceProduit = "produit", SourceGeneral = "general";

    /// <summary>D'où vient la durée, en clair à l'écran.</summary>
    public static string? LibelleSource(string? source) => source switch
    {
        SourceVendeur => "choisie", SourceOrdonnance => "ordonnance", SourceProduit => "réglage du produit", SourceGeneral => "réglage général", _ => null
    };
}

/// <summary>Durée et posologie d'un produit de la vente Chifa ; SourceDuree : vendeur, ordonnance, produit ou general.</summary>
public sealed record TraitementChifaDto(long ProduitId, int? DureeJours, PosologieChifaDto? Posologie, string? SourceDuree = null);

/// <summary>Réglages des durées et posologies Chifa (script 261) : durée générale, produits réglés, choix proposés à l'écran.</summary>
public sealed record TraitementsChifaDto(int? DureeGenerale, IReadOnlyList<DefautTraitementProduitDto> Produits, IReadOnlyList<int> DureesProposees,
    IReadOnlyList<string> UnitesProposees);
public sealed record DefautTraitementProduitDto(long ProduitId, string Produit, int? DureeJours, PosologieChifaDto? Posologie);
public sealed record DureeGeneraleChifaRequete(int? Duree);
public sealed record TraitementProduitChifaRequete(int? DureeJours, PosologieChifaDto? Posologie);

/// <summary>
/// Ligne de la liste CHIFA, dans l'ordre à recopier dans CHIFA-Officine : code CNAS, nom CNAS, quantité, durée. CodeCnas null : « code CNAS à associer ».
/// DureeJours null : durée non connue de la caisse. Textes identiques sur l'écran, le ticket imprimé et le ticket PDF.
/// Lot 2 du connecteur Chifa (script 261) : Posologie, SourceDuree (vendeur, ordonnance, produit, general) et Avertissement de quantité.
/// </summary>
public sealed record LigneListeChifaDto(long ProduitId, string Produit, string? CodeCnas, string? NomCnas, int Quantite, int? DureeJours,
    PosologieChifaDto? Posologie = null, string? SourceDuree = null, string? Avertissement = null, int? BoitesTraitement = null)
{
    public const string Titre = "Liste CHIFA";
    public const string TexteSansCode = "code CNAS à associer";

    /// <summary>Code et nom CNAS (ou « code CNAS à associer » et notre produit).</summary>
    public string Designation => CodeCnas is null ? $"{TexteSansCode} · {Produit}" : NomCnas is { Length: > 0 } nom ? $"{CodeCnas} · {nom}" : CodeCnas;

    /// <summary>Quantité puis durée.</summary>
    public string QuantiteDuree => $"Qté {Quantite} · {(DureeJours is { } d ? $"durée {d} j" : "durée —")}";

    /// <summary>Posologie imprimée sous la quantité ; null si elle n'est pas renseignée.</summary>
    public string? TextePosologie => Posologie?.Texte;
}
