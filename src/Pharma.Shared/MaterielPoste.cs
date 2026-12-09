namespace Pharma.Shared;

// ---- Service matériel, lot 5 : écran « Matériel et service » du poste (script central 108, 2026-12-08) ----
// Échanges serveur central -> API de l'officine -> écran du poste. Prix de VENTE seulement : jamais le prix d'achat, la marge ni le
// fournisseur d'un article. Le poste ne garde rien : tout est relu au central à l'ouverture de l'écran.

/// <summary>Élément de l'offre : Genre « formule » ou « article » ; Type : type de formule ou de matériel ; Composition : articles d'une formule.</summary>
public sealed record ElementOffreMaterielDto(string Genre, long Id, string Type, string Libelle, string? Composition, decimal PrixVente, int? GarantieMois);

/// <summary>Matériel posé (non retiré) : garantie due au pharmacien, garant (« fournisseur » ou « editeur ») et intervention en cours.</summary>
public sealed record MaterielPoseDto(long Id, string TypeMateriel, string Materiel, string NumeroSerie, string? Emplacement, DateOnly PoseLe, string Etat,
    DateOnly? FinGarantie, string Garant, string? GarantNom, string? Intervention);

/// <summary>
/// Élément suivi : Genre « demande » (de devis), « devis » (envoyé au moins) ou « intervention ». Etat : statut ou étape ; Objet : nombre de lignes ou
/// nature ; DateCle : validité d'un devis envoyé, sinon date du dernier changement ; Detail : n° du devis créé ou motif (demande), motif d'annulation
/// (devis), matériel (intervention).
/// </summary>
public sealed record ElementSuiviMaterielDto(string Genre, long Id, string Numero, string Etat, string? Objet, decimal? Montant, DateTimeOffset CreeLe,
    DateOnly? DateCle, string? Detail);

/// <summary>Tout ce que montre l'écran : offre, parc et suivi de l'officine du certificat.</summary>
public sealed record EtatMaterielDto(List<ElementOffreMaterielDto> Offre, List<MaterielPoseDto> Parc, List<ElementSuiviMaterielDto> Suivi);

/// <summary>Réponse de l'API du poste à l'écran : Disponible faux quand le serveur central ne répond pas (message dans Indisponible).</summary>
public sealed record EcranMaterielDto(bool Disponible, string? Indisponible, EtatMaterielDto? Etat);

/// <summary>Ligne d'une demande ou d'un devis, au prix de vente. Genre : « formule » ou « article » (demande seulement).</summary>
public sealed record LigneMaterielDto(string Libelle, int Quantite, decimal PrixVente, decimal Total, int? GarantieMois, string? Genre);

public sealed record LignesMaterielDto(List<LigneMaterielDto> Lignes);

/// <summary>Formule ou article demandé (Genre « formule » ou « article »), quantité de 1 à 20.</summary>
public sealed record LigneDemandeDevisDto(string Genre, long Id, int Quantite);

/// <summary>Demande de devis saisie à l'écran du poste.</summary>
public sealed record DemandeDevisMaterielDto(string? Message, List<LigneDemandeDevisDto>? Lignes);

/// <summary>Demande de devis envoyée au central : Auteur = n° de l'employé du poste (journal du central seulement).</summary>
public sealed record DemandeDevisMaterielCentralDto(long Auteur, string? Message, List<LigneDemandeDevisDto> Lignes);

/// <summary>Panne signalée à l'écran du poste : matériel du parc (facultatif sauf remplacement d'un ordinateur), nature, description, contact sur place.</summary>
public sealed record SignalementMaterielDto(long? Parc, string? Nature, string? Description, string? Contact);

public sealed record SignalementMaterielCentralDto(long Auteur, long? Parc, string? Nature, string? Description, string? Contact);

/// <summary>Réponse du central à une écriture : Statut stable (ok ou refus de forme), Numero de la demande ou de l'intervention créée.</summary>
public sealed record ReponseMaterielCentralDto(string Statut, string? Numero);

/// <summary>Réponse de l'API du poste à l'écran après une écriture réussie.</summary>
public sealed record ReponseMaterielDto(string Numero);
