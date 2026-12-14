using System.Security.Cryptography;
using Pharma.Application.Administration;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Psychotropes;

// ---- Registre des psychotropes conforme au décret exécutif 19-379 du 31/12/2019 (JO n° 1 du 5/01/2020), modifié par le décret
// exécutif 21-196 du 11/05/2021 (JO n° 36), liste de l'arrêté interministériel du 11/08/2021 (JO n° 61), loi 23-05 (art. 5 bis 7).
// Script 250. Éditions légales (annexes 12 et 13, impression quotidienne, inspection), « à risque avéré » (art. 16 et 26), validité de
// l'ordonnance (art. 27), service fait (art. 11), inventaire trimestriel et écarts (art. 35 et 36), décharge et notification des
// échanges (art. 29), signalement d'une ordonnance non conforme à la DSP (loi 23-05). Aucun nom de patient dans les journaux.

/// <summary>Natures des éditions légales tracées (edition_registre_legal, script 250).</summary>
public static class NaturesEditionLegale
{
    public const string Quotidienne = "quotidienne";
    public const string Inspection = "inspection";
    public const string Entrees = "entrees";
    public const string Ordonnancier = "ordonnancier";
    public const string InventaireTrimestriel = "inventaire_trimestriel";
    public const string Decharge = "decharge";
    public const string Notification = "notification";
    public const string RecapitulatifEchanges = "recapitulatif_echanges";
    public const string SignalementDsp = "signalement_dsp";
    public const string BonCommandePsychotropes = "bon_commande_psychotropes";

    /// <summary>Éditions du registre lui-même (période) demandées depuis l'écran Registre › Éditions.</summary>
    public static readonly IReadOnlySet<string> DuRegistre = new HashSet<string> { Quotidienne, Inspection, Entrees, Ordonnancier };

    public static string Libelle(string nature) => nature switch
    {
        Quotidienne => "Impression quotidienne du mouvement (art. 32)",
        Inspection => "Édition immédiate pour l’inspection (art. 32)",
        Entrees => "Registre des entrées (annexe 12)",
        Ordonnancier => "Ordonnancier mensuel (annexe 13)",
        InventaireTrimestriel => "Inventaire trimestriel (art. 35 et 36)",
        Decharge => "Décharge d’échange (art. 29)",
        Notification => "Notification à la commission de wilaya (art. 29)",
        RecapitulatifEchanges => "Récapitulatif mensuel des échanges",
        SignalementDsp => "Signalement à la DSP (loi 23-05)",
        BonCommandePsychotropes => "Bon de commande des psychotropes (art. 9)",
        _ => nature
    };
}

/// <summary>N° d'agrément de l'officine et n° d'inscription à l'Ordre du pharmacien (décret 21-196, art. 9). Vide : « à compléter ».</summary>
public sealed record IdentiteReglementaire(string? NumeroAgrement, string? NumeroOrdre, DateTime? ModifieLe = null)
{
    public const string ACompleter = "à compléter";
    public string Agrement => string.IsNullOrWhiteSpace(NumeroAgrement) ? ACompleter : NumeroAgrement;
    public string Ordre => string.IsNullOrWhiteSpace(NumeroOrdre) ? ACompleter : NumeroOrdre;
}

/// <summary>Rappels comptés à partir de RappelsDepuis ; récapitulatif mensuel des échanges en plus des notifications par échange (D1).</summary>
public sealed record ParametresRegistreLegal(DateOnly RappelsDepuis, bool RecapitulatifMensuel);

/// <summary>En-tête des éditions : officine, agrément, n° d'Ordre, wilaya (code et nom, jamais le code seul).</summary>
public sealed record EnteteLegal(IdentitePharmacie Pharmacie, IdentiteReglementaire Identite, string? WilayaCode, string? WilayaNom)
{
    public string Wilaya => WilayaCode is null ? IdentiteReglementaire.ACompleter : $"{WilayaCode} · {WilayaNom ?? IdentiteReglementaire.ACompleter}";
}

/// <summary>Ligne du registre des entrées (annexe 12) : date, n° de facture, fournisseur, désignation, quantité, lot, péremption, PPA, observation.</summary>
public sealed record EntreeAnnexe12(long NumeroOrdre, DateTime Date, string? NumeroFacture, string? Fournisseur, string Designation, int Quantite,
    string NumeroLot, DateOnly DatePeremption, decimal? Ppa, string? Observation);

/// <summary>
/// Ligne de l'ordonnancier (annexe 13) : date, n° d'ordre, spécialité, forme, conditionnement en unité de prise, quantité délivrée,
/// date de soin, malade (nom, prénom, adresse, n° d'identité, ou ceux du porteur de l'ordonnance), prescripteur (nom et adresse),
/// ordonnance. Une donnée absente s'imprime « à compléter » : jamais inventée.
/// </summary>
public sealed record SortieAnnexe13(long NumeroOrdre, DateTime Date, string Specialite, string? Forme, string? Conditionnement, int Quantite,
    DateOnly? DateSoin, string? Malade, string? AdresseMalade, string? IdentiteMalade, string? PorteurNom, string? Prescripteur, string? AdressePrescripteur,
    string? NumeroOrdonnance);

/// <summary>Autres mouvements du jour (retours, destructions, écarts, échanges) : ils figurent aussi à l'impression quotidienne.</summary>
public sealed record AutreMouvement(long NumeroOrdre, DateTime Date, string Produit, string NumeroLot, string Type, int? Entree, int? Sortie, string? Reference);

/// <summary>Contenu d'une édition du registre (quotidienne, inspection, annexe 12 ou annexe 13).</summary>
public sealed record EditionRegistre(string Nature, DateOnly Du, DateOnly Au, EnteteLegal Entete, IReadOnlyList<EntreeAnnexe12> Entrees,
    IReadOnlyList<SortieAnnexe13> Sorties, IReadOnlyList<AutreMouvement> Autres, bool NomsMasques, string EditePar, DateTime EditeLe);

/// <summary>Édition légale enregistrée (qui, quand, poste, empreinte SHA-256 du PDF).</summary>
public sealed record EditionLegale(long Id, string Nature, DateOnly? Jour, DateOnly? Du, DateOnly? Au, long? ObjetId, int Lignes, string Empreinte,
    bool NomsAbreges, string Employe, string? Poste, DateTime Le);

public sealed record EditionAEcrire(string Nature, DateOnly? Jour, DateOnly? Du, DateOnly? Au, long? ObjetId, int Lignes, string Empreinte,
    bool NomsAbreges, long UtilisateurId, string? Poste);

/// <summary>Produit psychotrope et sa marque « à risque avéré » : Code (code DCI reconnu dans le n° d'enregistrement), Choix du titulaire.</summary>
public sealed record ProduitRisqueAvere(long ProduitId, string Produit, string? NumeroEnregistrement, string? Code, string? Dci, bool? Choix,
    string? Motif, bool RisqueAvere);

/// <summary>Écart d'inventaire d'un psychotrope (art. 36) et sa justification.</summary>
public sealed record EcartPsychotrope(long LigneInventaireId, long InventaireId, DateTime ComptageLe, string Produit, string NumeroLot,
    int Theorique, int Compte, int Ecart, string? Justification, string? JustifiePar, DateTime? JustifieLe);

public sealed record LignePsychotropeInventorie(string Produit, string NumeroLot, DateOnly DatePeremption, int Theorique, int Compte, int Ecart,
    string? Justification);

/// <summary>Inventaire trimestriel des psychotropes (art. 35) pour la commission de wilaya, avec ses écarts justifiés (art. 36).</summary>
public sealed record InventaireTrimestriel(int Annee, int Trimestre, DateOnly Debut, DateOnly Fin, IReadOnlyList<LignePsychotropeInventorie> Lignes,
    DateOnly? DeposeLe, int Comptages);

public sealed record ContenuInventaireTrimestriel(EnteteLegal Entete, InventaireTrimestriel Inventaire, string EditePar, DateTime EditeLe);

/// <summary>Produit d'une décharge : désignation (DCI, dosage), forme, n° d'enregistrement, lot, péremption, quantité.</summary>
public sealed record LigneDecharge(string Produit, string? Dci, string? Dosage, string? Forme, string? NumeroEnregistrement, string NumeroLot,
    DateOnly DatePeremption, int Quantite);

/// <summary>Décharge d'un échange de psychotropes (art. 29). Sens : « donne » (nous cédons) ou « recu ».</summary>
public sealed record Decharge(long EchangeId, string NumeroEchange, string Numero, DateTime Le, string Sens, string? Motif, string Employe,
    long ConfrereId, string Confrere, string? Pharmacien, string? Adresse, string? WilayaCode, string? Wilaya, string? NumeroAgrement,
    string? NumeroOrdre, DateOnly? NotifieLe, DateOnly? SigneeLe, string? SigneePar, IReadOnlyList<LigneDecharge> Lignes)
{
    public int Total => Lignes.Sum(l => l.Quantite);
}

public sealed record ContenuDecharge(EnteteLegal Entete, Decharge Decharge, DateTime EditeLe);

/// <summary>Notification à la commission de wilaya de l'officine (D2) : un échange (D1) ou le récapitulatif d'un mois.</summary>
public sealed record ContenuNotification(EnteteLegal Entete, IReadOnlyList<Decharge> Decharges, int? Annee, int? Mois, DateTime EditeLe);

/// <summary>Échange de psychotropes à suivre : décharge à signer, notification à déposer.</summary>
public sealed record SuiviDecharge(long EchangeId, string NumeroEchange, string Numero, DateTime Le, string Sens, string Confrere,
    DateOnly? SigneeLe, DateOnly? NotifieLe);

/// <summary>Réception contenant des psychotropes et son contrôle (art. 11).</summary>
public sealed record ReceptionPsychotropes(long ReceptionId, DateTime Le, string Fournisseur, string? NumeroFacture, string? NumeroBl,
    int Produits, int Boites, DateTime? ServiceFaitLe, string? ServiceFaitPar, bool? Conforme, string? Observation);

public sealed record SaisieServiceFait(bool FactureConforme, bool LotsConformes, bool QuantitesConformes, bool PeremptionsConformes, string? Observation)
{
    public bool ToutConforme => FactureConforme && LotsConformes && QuantitesConformes && PeremptionsConformes;
}

/// <summary>Signalement d'une ordonnance non conforme à la DSP (loi 23-05, art. 5 bis 7).</summary>
public sealed record SignalementDsp(long Id, string Motif, string Description, string? NumeroOrdonnance, DateOnly? DatePrescription,
    long? MedecinId, string? Prescripteur, long? PatientId, string? Patient, DateTime ConstateLe, string Employe, DateOnly? TransmisLe,
    string? TransmisPar, string? ModeTransmission);

public sealed record SaisieSignalementDsp(string? Motif, string? Description, string? NumeroOrdonnance, DateOnly? DatePrescription,
    long? MedecinId, string? PrescripteurTexte, long? PatientId);

public sealed record ContenuSignalementDsp(EnteteLegal Entete, SignalementDsp Signalement, string EditePar, DateTime EditeLe);

/// <summary>Obligations en attente : rappels de l'écran Registre › Obligations et du tableau de bord.</summary>
public sealed record ObligationsPsychotropes(IReadOnlyList<DateOnly> JoursNonImprimes, int DechargesASigner, int NotificationsADeposer,
    int ReceptionsSansServiceFait, int EcartsAJustifier, IReadOnlyList<string> TrimestresADeposer, int SignalementsNonTransmis,
    bool IdentiteIncomplete, DateOnly RappelsDepuis)
{
    public int Total => JoursNonImprimes.Count + DechargesASigner + NotificationsADeposer + ReceptionsSansServiceFait + EcartsAJustifier
                        + TrimestresADeposer.Count + SignalementsNonTransmis + (IdentiteIncomplete ? 1 : 0);
}

/// <summary>Accès aux tables du script 250.</summary>
public interface IRegistreLegal
{
    Task<IdentiteReglementaire> IdentiteAsync(CancellationToken ct = default);
    Task EnregistrerIdentiteAsync(IdentiteReglementaire identite, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task<ParametresRegistreLegal> ParametresAsync(CancellationToken ct = default);
    Task EnregistrerParametresAsync(ParametresRegistreLegal p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Wilaya de l'officine (code et nom), lue sur la fiche de la pharmacie.</summary>
    Task<(string? Code, string? Nom)> WilayaOfficineAsync(CancellationToken ct = default);
    /// <summary>Nom de l'employé, imprimé « édité par » sur les PDF.</summary>
    Task<string?> NomEmployeAsync(long utilisateurId, CancellationToken ct = default);

    Task<IReadOnlyList<EntreeAnnexe12>> EntreesAsync(DateOnly du, DateOnly au, CancellationToken ct = default);
    Task<IReadOnlyList<SortieAnnexe13>> SortiesAsync(DateOnly du, DateOnly au, CancellationToken ct = default);
    Task<IReadOnlyList<AutreMouvement>> AutresAsync(DateOnly du, DateOnly au, CancellationToken ct = default);
    /// <summary>Jours (heure locale) qui ont un mouvement au registre et aucune impression quotidienne, entre du et au.</summary>
    Task<IReadOnlyList<DateOnly>> JoursNonImprimesAsync(DateOnly du, DateOnly au, CancellationToken ct = default);
    Task<long> EnregistrerEditionAsync(EditionAEcrire e, JournalDansTransaction journal, CancellationToken ct = default);
    Task<Page<EditionLegale>> EditionsAsync(string? nature, DateOnly du, DateOnly au, DemandePage page, CancellationToken ct = default);

    Task<Page<ProduitRisqueAvere>> ProduitsRisqueAvereAsync(string? texte, bool seulementRisque, DemandePage page, CancellationToken ct = default);
    Task MarquerRisqueAvereAsync(long produitId, bool? choix, string? motif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);

    Task<long?> CreerInventairePsychotropesAsync(long utilisateurId, CancellationToken ct = default);
    Task<Page<EcartPsychotrope>> EcartsAsync(bool seulementAJustifier, DemandePage page, CancellationToken ct = default);
    Task<EcartPsychotrope?> EcartAsync(long ligneInventaireId, CancellationToken ct = default);
    Task JustifierEcartAsync(long ligneInventaireId, string justification, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task<InventaireTrimestriel> InventaireTrimestrielAsync(int annee, int trimestre, CancellationToken ct = default);
    Task NoterDepotTrimestreAsync(int annee, int trimestre, DateOnly le, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);

    Task<Decharge?> DechargeAsync(long echangeId, CancellationToken ct = default);
    Task<IReadOnlyList<Decharge>> DechargesDuMoisAsync(int annee, int mois, CancellationToken ct = default);
    Task<Page<SuiviDecharge>> SuiviDechargesAsync(bool seulementEnAttente, DemandePage page, CancellationToken ct = default);
    Task SignerDechargeAsync(long echangeId, DateOnly le, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);

    Task<Page<ReceptionPsychotropes>> ReceptionsAsync(bool seulementSansServiceFait, DemandePage page, CancellationToken ct = default);
    Task<ReceptionPsychotropes?> ReceptionAsync(long receptionId, CancellationToken ct = default);
    Task NoterServiceFaitAsync(long receptionId, SaisieServiceFait s, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);

    Task<Page<SignalementDsp>> SignalementsAsync(bool seulementNonTransmis, DemandePage page, CancellationToken ct = default);
    Task<SignalementDsp?> SignalementAsync(long id, CancellationToken ct = default);
    Task<long> CreerSignalementAsync(SaisieSignalementDsp s, long utilisateurId, Func<long, JournalDansTransaction> journal, CancellationToken ct = default);
    Task NoterTransmissionAsync(long id, DateOnly le, string mode, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);

    /// <summary>Produits sous registre (psychotropes et stupéfiants) parmi ceux donnés.</summary>
    Task<IReadOnlySet<long>> ProduitsSousRegistreAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default);

    /// <summary>Compteurs des obligations en attente depuis la date des rappels.</summary>
    Task<(int DechargesASigner, int NotificationsADeposer, int ReceptionsSansServiceFait, int EcartsAJustifier, int SignalementsNonTransmis,
        IReadOnlyList<(int Annee, int Trimestre)> TrimestresDeposes)> CompteursAsync(DateOnly depuis, CancellationToken ct = default);
}

/// <summary>Reconnaissance « à risque avéré » de produits (code DCI de l'arrêté du 11/08/2021 ou choix du titulaire).</summary>
public interface IRisqueAvere
{
    Task<IReadOnlyList<ProduitRisqueAvere>> ParmiAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default);
}

/// <summary>
/// Bon de commande séparé des psychotropes (décret 21-196, art. 9) : quantités seulement, signature, griffe, n° d'inscription à l'Ordre et
/// n° d'agrément de l'officine. AutresProduits : bon des autres produits de la même commande (PDF), placé avant le bon des psychotropes.
/// </summary>
public sealed record BonCommandePsychotropes(EnteteLegal Entete, string Numero, DateTime Date, bool Brouillon, string Fournisseur,
    string? TelephoneFournisseur, IReadOnlyList<(string Produit, int Quantite)> Lignes, byte[]? AutresProduits, DateTime EditeLe);

/// <summary>Documents PDF des éditions légales des psychotropes.</summary>
public interface IDocumentsPsychotropesLegaux
{
    byte[] BonCommandePsychotropes(BonCommandePsychotropes b);
    byte[] Registre(EditionRegistre e);
    byte[] InventaireTrimestriel(ContenuInventaireTrimestriel c);
    byte[] Decharge(ContenuDecharge c);
    byte[] Notification(ContenuNotification c);
    byte[] SignalementDsp(ContenuSignalementDsp c);
}

/// <summary>
/// Adaptateur de la commission de wilaya (art. 38) : aucune plateforme officielle aujourd'hui (veille réglementaire § 1 bis), dépôt à la
/// main à la DSP. L'adaptateur factice répond « dépôt papier » ; une future plateforme le remplacera sans toucher aux écrans.
/// </summary>
public interface ICommissionPsychotropesConnecteur
{
    Task<(bool Transmis, string Message)> NotifierAsync(Decharge d, CancellationToken ct = default);
}

public sealed class CommissionPsychotropesFactice : ICommissionPsychotropesConnecteur
{
    public Task<(bool Transmis, string Message)> NotifierAsync(Decharge d, CancellationToken ct = default) =>
        Task.FromResult((false, "Aucune plateforme de la commission de wilaya : imprimez la notification et déposez-la à la DSP, puis notez la date du dépôt."));
}

/// <summary>Règles pures du décret (art. 27 et 26) et des éditions.</summary>
public static class RegleOrdonnancePsychotrope
{
    public const int ValiditeMois = 3;
    public const string CodeQuantiteMois = "art27_quantite_mois";
    public const string CodeExemplaires = "exemplaires_blanc_jaune";
    public const string ChampExemplaires = "exemplaires_psychotrope";

    /// <summary>Art. 27 : l'ordonnance d'un psychotrope ne vaut pas plus de 3 mois (date de prescription non saisie : traitée comme expirée).</summary>
    public static bool Expiree(DateOnly? prescription, DateOnly aujourdhui) =>
        prescription is not { } p || p == default || aujourdhui >= p.AddMonths(ValiditeMois);

    public static string MessageExpiree(DateOnly? prescription) => prescription is { } p && p != default
        ? $"Ordonnance du {p:dd/MM/yyyy} : un psychotrope ne se délivre plus après 3 mois (décret 19-379, art. 27, ordonnance valable jusqu’au {p.AddMonths(ValiditeMois).AddDays(-1):dd/MM/yyyy})."
        : "Psychotrope : indiquez la date de prescription (décret 19-379, art. 27 : ordonnance valable 3 mois).";

    /// <summary>Mois de présentation : 1 (premier mois de la prescription), 2 ou 3.</summary>
    public static int MoisPresentation(DateOnly prescription, DateOnly aujourdhui) =>
        aujourdhui < prescription.AddMonths(1) ? 1 : aujourdhui < prescription.AddMonths(2) ? 2 : 3;

    /// <summary>Art. 27 : quantité de 3, 2 ou 1 mois selon le mois de présentation.</summary>
    public static int MoisDelivrables(DateOnly prescription, DateOnly aujourdhui) => 4 - MoisPresentation(prescription, aujourdhui);

    /// <summary>Jours de traitement couverts au plus par la délivrance du jour (mois civils comptés à partir d'aujourd'hui).</summary>
    public static int JoursMax(DateOnly prescription, DateOnly aujourdhui) =>
        aujourdhui.AddMonths(MoisDelivrables(prescription, aujourdhui)).DayNumber - aujourdhui.DayNumber;

    /// <summary>
    /// Alerte de l'art. 27 : la durée de traitement saisie dépasse la quantité permise au mois de présentation. Le poste ne connaît pas la
    /// posologie : la durée prescrite sert de mesure (choix prudent, noté dans les règles métier). Forçage : motif et valideur.
    /// </summary>
    public static AlertePsychotrope? AlerteQuantite(DelivrancePsychotrope d, DateOnly aujourdhui)
    {
        if (d.DatePrescription is not { } p || p == default || Expiree(p, aujourdhui) || d.DureeTraitementJours is not { } duree) return null;
        var max = JoursMax(p, aujourdhui);
        if (duree <= max) return null;
        var mois = MoisDelivrables(p, aujourdhui);
        return new AlertePsychotrope(CodeQuantiteMois, "Quantité selon le mois de présentation (art. 27)",
            $"Ordonnance présentée au mois {MoisPresentation(p, aujourdhui)} de la prescription : quantité de {mois} mois au plus ({max} jours) ; "
            + $"la durée saisie est de {duree} jours. Délivrez au plus {mois} mois, ou faites valider.", true);
    }

    /// <summary>Avis non bloquant du contrôle : mois de présentation et date de dispensation à porter sur l'ordonnance.</summary>
    public static string? AvisPresentation(DelivrancePsychotrope d, DateOnly aujourdhui) =>
        d.DatePrescription is { } p && p != default && !Expiree(p, aujourdhui)
            ? $"Art. 27 : ordonnance présentée au mois {MoisPresentation(p, aujourdhui)}, quantité de {MoisDelivrables(p, aujourdhui)} mois au plus ; portez la date de dispensation ({aujourdhui:dd/MM/yyyy}) sur l’ordonnance."
            : null;

    /// <summary>Art. 26 (rédaction du 21-196) : sort des exemplaires blanc et jaune, en officine.</summary>
    public const string RappelExemplaires =
        "Décret 19-379, art. 26 : délivrance sur présentation des exemplaires blanc et jaune. Traitement servi en totalité : exemplaire blanc " +
        "remis au patient avec la quantité servie, exemplaire jaune conservé par le pharmacien ; en tiers payant, blanc aux caisses de sécurité " +
        "sociale, photocopie au patient, jaune conservé. Traitement servi en partie : blanc remis au patient avec la quantité servie, une copie " +
        "conservée, jaune conservé par le premier pharmacien dispensateur ; en tiers payant, blanc au patient, photocopie aux caisses, autre copie " +
        "conservée. Portez la date de dispensation sur l’ordonnance (art. 27).";

    /// <summary>Trimestre civil (1 à 4) d'une date, bornes du trimestre.</summary>
    public static int Trimestre(DateOnly d) => (d.Month - 1) / 3 + 1;
    public static DateOnly DebutTrimestre(int annee, int trimestre) => new(annee, (trimestre - 1) * 3 + 1, 1);
    public static DateOnly FinTrimestre(int annee, int trimestre) => DebutTrimestre(annee, trimestre).AddMonths(3).AddDays(-1);

    /// <summary>Trimestres terminés depuis la date des rappels (le trimestre en cours n'est pas encore dû).</summary>
    public static IReadOnlyList<(int Annee, int Trimestre)> TrimestresDus(DateOnly depuis, DateOnly aujourdhui)
    {
        var liste = new List<(int, int)>();
        var debut = DebutTrimestre(depuis.Year, Trimestre(depuis));
        while (FinTrimestre(debut.Year, Trimestre(debut)) < aujourdhui)
        {
            liste.Add((debut.Year, Trimestre(debut)));
            debut = debut.AddMonths(3);
        }
        return liste;
    }

    /// <summary>Empreinte SHA-256 (hexadécimal minuscule) d'un PDF édité.</summary>
    public static string Empreinte(byte[] pdf) => Convert.ToHexStringLower(SHA256.HashData(pdf));
}

/// <summary>Identité réglementaire (agrément, n° d'Ordre) : lecture par tout employé du registre, changement par le titulaire, journalisé.</summary>
public sealed class ReglerIdentiteReglementaire(IRegistreLegal depot, IPermissionService droits)
{
    public Task<IdentiteReglementaire> LireAsync(CancellationToken ct = default) => depot.IdentiteAsync(ct);

    public async Task EnregistrerAsync(long utilisateurId, string? agrement, string? ordre, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "renseigner le n° d’agrément et le n° d’inscription à l’Ordre", ct);
        var a = Normaliser(agrement, 60, "numero_agrement", "N° d’agrément");
        var o = Normaliser(ordre, 40, "numero_ordre", "N° d’inscription à l’Ordre");
        var avant = await depot.IdentiteAsync(ct);
        await depot.EnregistrerIdentiteAsync(new IdentiteReglementaire(a, o), utilisateurId, new JournalDansTransaction("identite_reglementaire_modifiee",
            "identite_reglementaire", 1, new Dictionary<string, object?>
            {
                ["agrement_avant"] = avant.NumeroAgrement, ["agrement"] = a, ["ordre_avant"] = avant.NumeroOrdre, ["ordre"] = o
            }, null), ct);   // titulaire seul : aucun droit de la matrice (permission_code renvoie à la table permission)
    }

    internal static string? Normaliser(string? valeur, int max, string champ, string libelle)
    {
        var v = string.IsNullOrWhiteSpace(valeur) ? null : valeur.Trim();
        if (v is not null && v.Length > max) throw new RegleMetierException($"{libelle} : {max} caractères au plus.", champ);
        return v;
    }
}

/// <summary>Réglage des rappels (titulaire, journalisé).</summary>
public sealed class ReglerRegistreLegal(IRegistreLegal depot, IPermissionService droits, IHorloge horloge)
{
    public async Task<ParametresRegistreLegal> LireAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "consulter le registre des psychotropes", ct);
        return await depot.ParametresAsync(ct);
    }

    public async Task EnregistrerAsync(long utilisateurId, ParametresRegistreLegal p, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "régler les rappels du registre des psychotropes", ct);
        if (p.RappelsDepuis > horloge.Aujourdhui) throw new RegleMetierException("Les rappels ne peuvent pas partir d’une date future.", "rappels_depuis");
        if (p.RappelsDepuis < horloge.Aujourdhui.AddYears(-5)) throw new RegleMetierException("Rappels : 5 ans en arrière au plus.", "rappels_depuis");
        var avant = await depot.ParametresAsync(ct);
        await depot.EnregistrerParametresAsync(p, utilisateurId, new JournalDansTransaction("registre_legal_reglages", "parametre_registre_legal", 1,
            new Dictionary<string, object?>
            {
                ["rappels_depuis_avant"] = avant.RappelsDepuis.ToString("yyyy-MM-dd"), ["rappels_depuis"] = p.RappelsDepuis.ToString("yyyy-MM-dd"),
                ["recapitulatif_avant"] = avant.RecapitulatifMensuel, ["recapitulatif"] = p.RecapitulatifMensuel
            }, null), ct);   // titulaire seul : aucun droit de la matrice (permission_code renvoie à la table permission)
    }
}

/// <summary>
/// Éditions du registre (art. 30 et 32, annexes 12 et 13) : impression quotidienne guidée, édition immédiate pour l'inspection, registre des
/// entrées, ordonnancier mensuel. Droit psychotropes.registre (et jeton d'export, contrôlé par la route) ; hors titulaire, noms abrégés
/// (mention sur le PDF). Chaque édition est tracée (qui, quand, poste, empreinte SHA-256) et journalisée.
/// </summary>
public sealed class EditerRegistreLegal(IRegistreLegal depot, IPharmacie pharmacie, IDocumentsPsychotropesLegaux documents,
    IPermissionService droits, IHorloge horloge)
{
    public const int JoursMax = 366;

    public async Task<(byte[] Pdf, string NomFichier)> ExecuterAsync(long utilisateurId, string? nature, DateOnly? du, DateOnly? au, string? poste,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "éditer le registre des psychotropes", ct);
        var n = nature?.Trim() ?? "";
        if (!NaturesEditionLegale.DuRegistre.Contains(n)) throw new RegleMetierException("Édition inconnue.", "nature");
        var aujourdhui = horloge.Aujourdhui;
        DateOnly debut, fin;
        if (n == NaturesEditionLegale.Quotidienne)
        {
            debut = fin = du ?? aujourdhui;
            if (debut > aujourdhui) throw new RegleMetierException("L’impression quotidienne ne peut pas porter sur un jour futur.", "jour");
        }
        else if (n == NaturesEditionLegale.Ordonnancier)
        {
            // Ordonnancier mensuel (annexe 13) : du premier au dernier jour des mois demandés
            var d = du ?? aujourdhui;
            debut = new DateOnly(d.Year, d.Month, 1);
            var f = au ?? d;
            fin = new DateOnly(f.Year, f.Month, 1).AddMonths(1).AddDays(-1);
        }
        else
        {
            debut = du ?? aujourdhui;
            fin = au ?? aujourdhui;
        }
        if (fin > aujourdhui) fin = aujourdhui;
        if (fin < debut) throw new RegleMetierException("La fin de la période précède son début.", "au");
        if (fin.DayNumber - debut.DayNumber >= JoursMax) throw new RegleMetierException("Une édition porte sur un an au plus.", "du");

        var titulaire = await droits.EstTitulaireAsync(utilisateurId, ct);
        var avecEntrees = n is NaturesEditionLegale.Quotidienne or NaturesEditionLegale.Inspection or NaturesEditionLegale.Entrees;
        var avecSorties = n is NaturesEditionLegale.Quotidienne or NaturesEditionLegale.Inspection or NaturesEditionLegale.Ordonnancier;
        var avecAutres = n is NaturesEditionLegale.Quotidienne or NaturesEditionLegale.Inspection;
        var entrees = avecEntrees ? await depot.EntreesAsync(debut, fin, ct) : [];
        var sorties = avecSorties ? await depot.SortiesAsync(debut, fin, ct) : [];
        var autres = avecAutres ? await depot.AutresAsync(debut, fin, ct) : [];
        if (!titulaire) sorties = sorties.Select(Masquer).ToList();
        var entete = await EnteteAsync(depot, pharmacie, ct);
        var editePar = await depot.NomEmployeAsync(utilisateurId, ct) ?? "";
        var edition = new EditionRegistre(n, debut, fin, entete, entrees, sorties, autres, !titulaire, editePar, horloge.MaintenantUtc);
        var pdf = documents.Registre(edition);
        var lignes = entrees.Count + sorties.Count + autres.Count;
        var empreinte = RegleOrdonnancePsychotrope.Empreinte(pdf);
        await depot.EnregistrerEditionAsync(new EditionAEcrire(n, n == NaturesEditionLegale.Quotidienne ? debut : null,
                n == NaturesEditionLegale.Quotidienne ? null : debut, n == NaturesEditionLegale.Quotidienne ? null : fin, null, lignes, empreinte,
                !titulaire, utilisateurId, poste),
            new JournalDansTransaction("registre_edition_legale", "edition_registre_legal", null, new Dictionary<string, object?>
            {
                ["nature"] = n, ["du"] = debut.ToString("yyyy-MM-dd"), ["au"] = fin.ToString("yyyy-MM-dd"), ["lignes"] = lignes,
                ["noms_abreges"] = !titulaire, ["empreinte"] = empreinte
            }, Permissions.PsychotropesRegistre), ct);
        var nom = n switch
        {
            NaturesEditionLegale.Quotidienne => $"registre_quotidien_{debut:yyyy-MM-dd}.pdf",
            NaturesEditionLegale.Entrees => $"registre_entrees_annexe12_{debut:yyyy-MM-dd}_{fin:yyyy-MM-dd}.pdf",
            NaturesEditionLegale.Ordonnancier => $"ordonnancier_annexe13_{debut:yyyy-MM}_{fin:yyyy-MM}.pdf",
            _ => $"registre_inspection_{debut:yyyy-MM-dd}_{fin:yyyy-MM-dd}.pdf"
        };
        return (pdf, nom);
    }

    internal static async Task<EnteteLegal> EnteteAsync(IRegistreLegal depot, IPharmacie pharmacie, CancellationToken ct)
    {
        var (code, nom) = await depot.WilayaOfficineAsync(ct);
        return new EnteteLegal(await pharmacie.LireAsync(ct), await depot.IdentiteAsync(ct), code, nom);
    }

    /// <summary>Hors titulaire : initiales du malade, adresse et pièce masquées (comme l'export du registre).</summary>
    private static SortieAnnexe13 Masquer(SortieAnnexe13 s) => s with
    {
        Malade = Stock.ConsulterRegistre.Initiales(s.Malade),
        PorteurNom = Stock.ConsulterRegistre.Initiales(s.PorteurNom),
        AdresseMalade = s.AdresseMalade is null ? null : "•••",
        IdentiteMalade = s.IdentiteMalade is null ? null : "•••"
    };
}

/// <summary>Obligations en attente (rappels) et historique des éditions.</summary>
public sealed class ConsulterObligationsPsychotropes(IRegistreLegal depot, IPermissionService droits, IHorloge horloge)
{
    public const int JoursMaxRappel = 400;

    public async Task<ObligationsPsychotropes> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "consulter le registre des psychotropes", ct);
        var p = await depot.ParametresAsync(ct);
        var aujourdhui = horloge.Aujourdhui;
        var depuis = p.RappelsDepuis < aujourdhui.AddDays(-JoursMaxRappel) ? aujourdhui.AddDays(-JoursMaxRappel) : p.RappelsDepuis;
        // Le jour même n'est pas encore « en retard » : il s'imprime le soir
        var jours = depuis < aujourdhui ? await depot.JoursNonImprimesAsync(depuis, aujourdhui.AddDays(-1), ct) : [];
        var c = await depot.CompteursAsync(depuis, ct);
        var deposes = c.TrimestresDeposes.ToHashSet();
        var trimestres = RegleOrdonnancePsychotrope.TrimestresDus(depuis, aujourdhui).Where(t => !deposes.Contains(t))
            .Select(t => $"{t.Trimestre}{(t.Trimestre == 1 ? "er" : "e")} trimestre {t.Annee}").ToList();
        var identite = await depot.IdentiteAsync(ct);
        return new ObligationsPsychotropes(jours, c.DechargesASigner, c.NotificationsADeposer, c.ReceptionsSansServiceFait, c.EcartsAJustifier,
            trimestres, c.SignalementsNonTransmis, string.IsNullOrWhiteSpace(identite.NumeroAgrement) || string.IsNullOrWhiteSpace(identite.NumeroOrdre),
            depuis);
    }

    public async Task<Page<EditionLegale>> EditionsAsync(long utilisateurId, string? nature, DateOnly du, DateOnly au, DemandePage page,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "consulter le registre des psychotropes", ct);
        return await depot.EditionsAsync(string.IsNullOrWhiteSpace(nature) ? null : nature.Trim(), du, au, page, ct);
    }
}

/// <summary>Psychotropes « à risque avéré » (arrêté du 11/08/2021) : liste et choix du titulaire (motif obligatoire, journalisé).</summary>
public sealed class GererRisqueAvere(IRegistreLegal depot, IPermissionService droits)
{
    public async Task<Page<ProduitRisqueAvere>> ListerAsync(long utilisateurId, string? texte, bool seulementRisque, DemandePage page, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "consulter le registre des psychotropes", ct);
        return await depot.ProduitsRisqueAvereAsync(string.IsNullOrWhiteSpace(texte) ? null : texte.Trim(), seulementRisque, page, ct);
    }

    /// <summary>choix : true (à risque avéré), false (pas à risque avéré), null (retour à la reconnaissance par le code DCI).</summary>
    public async Task MarquerAsync(long utilisateurId, long produitId, bool? choix, string? motif, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "choisir les psychotropes « à risque avéré »", ct);
        var m = motif?.Trim();
        if (choix is not null && (m is null || m.Length < 5)) throw new RegleMetierException("Indiquez le motif (5 caractères au moins).", "motif");
        if (m is { Length: > 300 }) throw new RegleMetierException("Motif : 300 caractères au plus.", "motif");
        await depot.MarquerRisqueAvereAsync(produitId, choix, choix is null ? null : m, utilisateurId, new JournalDansTransaction(
            "psychotrope_risque_avere_marque", "produit_risque_avere_marque", produitId,
            new Dictionary<string, object?> { ["choix"] = choix, ["motif"] = choix is null ? null : m }, null), ct);   // titulaire seul : aucun droit de la matrice (permission_code renvoie à la table permission)
    }
}

/// <summary>
/// Art. 26 : attestation, à la caisse, que les exemplaires blanc et jaune de l'ordonnance d'un psychotrope « à risque avéré » ont été présentés.
/// Gardée comme un forçage (code exemplaires_blanc_jaune, employé, poste) ; l'encaissement l'exige (même délai que les forçages).
/// </summary>
public sealed class AttesterExemplairesPsychotrope(IRegistreRenforceDepot depot, IRisqueAvere risque, IPermissionService droits, IJournal? journal = null)
{
    public const string Message = "Art. 26 : exemplaires blanc et jaune de l’ordonnance présentés ; sort des exemplaires rappelé à l’employé.";

    public async Task<long?> ExecuterAsync(long utilisateurId, DelivrancePsychotrope demande, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesDelivrer, "délivrer un psychotrope", ct);
        var (d, _) = await ControlerDelivrancePsychotrope.SousRegistreAsync(depot, demande, ct);
        if (d.Lignes.Count == 0) return null;
        var aRisque = (await risque.ParmiAsync(d.Lignes.Select(l => l.ProduitId).ToList(), ct)).Where(p => p.RisqueAvere).ToList();
        if (aRisque.Count == 0) return null;
        var id = await depot.EnregistrerForcageAsync(new NouveauForcage(utilisateurId, null, [RegleOrdonnancePsychotrope.CodeExemplaires],
            Message, "Exemplaires blanc et jaune présentés", d.PatientId, d.MedecinId, d.NumeroOrdonnance,
            d.Lignes.Select(l => l.ProduitId).ToList(), poste), ct);
        if (journal is not null)
            await journal.EcrireAsync(utilisateurId, "psychotrope_exemplaires_presentes", "forcage_alerte_psychotrope", id,
                new Dictionary<string, object?> { ["produits"] = aRisque.Select(p => p.ProduitId).ToList() }, Permissions.PsychotropesDelivrer, ct);
        return id;
    }
}

/// <summary>Inventaire trimestriel des psychotropes (art. 35), écarts justifiés (art. 36), édition et dépôt à la commission de wilaya.</summary>
public sealed class InventairePsychotropes(IRegistreLegal depot, IPharmacie pharmacie, IDocumentsPsychotropesLegaux documents,
    IPermissionService droits, IHorloge horloge, Stock.ICampagnesInventaire? campagnes = null)
{
    public const string Rayon = "Psychotropes (trimestriel)";

    public async Task<long> CommencerAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "faire l’inventaire des psychotropes", ct);
        await Stock.StockFige.VerifierAsync(campagnes, "les comptages des psychotropes reprennent", ct);
        return await depot.CreerInventairePsychotropesAsync(utilisateurId, ct)
               ?? throw new RegleMetierException("Aucun psychotrope en stock : rien à compter.");
    }

    public async Task<Page<EcartPsychotrope>> EcartsAsync(long utilisateurId, bool seulementAJustifier, DemandePage page, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "consulter le registre des psychotropes", ct);
        return await depot.EcartsAsync(seulementAJustifier, page, ct);
    }

    /// <summary>Art. 36 : justification par le pharmacien titulaire, une fois (ajout seul).</summary>
    public async Task JustifierAsync(long utilisateurId, long ligneInventaireId, string? justification, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "justifier un écart d’inventaire d’un psychotrope", ct);
        var j = justification?.Trim() ?? "";
        if (j.Length < 10) throw new RegleMetierException("Justifiez l’écart (10 caractères au moins).", "justification");
        if (j.Length > 1000) throw new RegleMetierException("Justification : 1 000 caractères au plus.", "justification");
        var e = await depot.EcartAsync(ligneInventaireId, ct) ?? throw new RegleMetierException("Écart introuvable.");
        if (e.Justification is not null) throw new RegleMetierException("Cet écart est déjà justifié.");
        await depot.JustifierEcartAsync(ligneInventaireId, j, utilisateurId, new JournalDansTransaction("psychotrope_ecart_justifie",
            "justification_ecart_psychotrope", ligneInventaireId, new Dictionary<string, object?> { ["ecart"] = e.Ecart, ["inventaire_id"] = e.InventaireId },
            null), ct);   // titulaire seul : aucun droit de la matrice (permission_code renvoie à la table permission)
    }

    /// <summary>Édition pour la commission de wilaya : refusée tant qu'un écart du trimestre n'est pas justifié (art. 36).</summary>
    public async Task<(byte[] Pdf, string NomFichier)> EditerAsync(long utilisateurId, int annee, int trimestre, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "éditer l’inventaire des psychotropes", ct);
        Verifier(annee, trimestre);
        var inv = await depot.InventaireTrimestrielAsync(annee, trimestre, ct);
        if (inv.Comptages == 0) throw new RegleMetierException($"Aucun inventaire des psychotropes terminé au {trimestre}{(trimestre == 1 ? "er" : "e")} trimestre {annee}.");
        var nonJustifies = inv.Lignes.Count(l => l.Ecart != 0 && l.Justification is null);
        if (nonJustifies > 0)
            throw new RegleMetierException($"{nonJustifies} écart(s) à justifier par le titulaire avant l’édition (décret 19-379, art. 36).");
        var entete = await EditerRegistreLegal.EnteteAsync(depot, pharmacie, ct);
        var pdf = documents.InventaireTrimestriel(new ContenuInventaireTrimestriel(entete, inv,
            await depot.NomEmployeAsync(utilisateurId, ct) ?? "", horloge.MaintenantUtc));
        var empreinte = RegleOrdonnancePsychotrope.Empreinte(pdf);
        await depot.EnregistrerEditionAsync(new EditionAEcrire(NaturesEditionLegale.InventaireTrimestriel, null, inv.Debut, inv.Fin, null,
                inv.Lignes.Count, empreinte, false, utilisateurId, poste),
            new JournalDansTransaction("registre_edition_legale", "edition_registre_legal", null, new Dictionary<string, object?>
            {
                ["nature"] = NaturesEditionLegale.InventaireTrimestriel, ["annee"] = annee, ["trimestre"] = trimestre, ["empreinte"] = empreinte
            }, Permissions.PsychotropesRegistre), ct);
        return (pdf, $"inventaire_psychotropes_{annee}_T{trimestre}.pdf");
    }

    public async Task NoterDepotAsync(long utilisateurId, int annee, int trimestre, DateOnly le, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "noter le dépôt de l’inventaire des psychotropes", ct);
        Verifier(annee, trimestre);
        if (le > horloge.Aujourdhui) throw new RegleMetierException("La date du dépôt ne peut pas être dans le futur.", "depose_le");
        if (le <= RegleOrdonnancePsychotrope.FinTrimestre(annee, trimestre).AddDays(-92))
            throw new RegleMetierException("La date du dépôt précède le trimestre.", "depose_le");
        var inv = await depot.InventaireTrimestrielAsync(annee, trimestre, ct);
        if (inv.DeposeLe is { } deja) throw new RegleMetierException($"Dépôt déjà noté le {deja:dd/MM/yyyy}.");
        if (inv.Comptages == 0) throw new RegleMetierException("Aucun inventaire des psychotropes terminé sur ce trimestre.");
        await depot.NoterDepotTrimestreAsync(annee, trimestre, le, utilisateurId, new JournalDansTransaction("psychotrope_inventaire_depose",
            "depot_inventaire_psychotrope", null, new Dictionary<string, object?>
            {
                ["annee"] = annee, ["trimestre"] = trimestre, ["depose_le"] = le.ToString("yyyy-MM-dd")
            }, Permissions.PsychotropesRegistre), ct);
    }

    private void Verifier(int annee, int trimestre)
    {
        if (trimestre is < 1 or > 4) throw new RegleMetierException("Trimestre : 1 à 4.", "trimestre");
        if (annee < 2020 || RegleOrdonnancePsychotrope.DebutTrimestre(annee, trimestre) > horloge.Aujourdhui)
            throw new RegleMetierException("Trimestre hors période.", "annee");
    }
}

/// <summary>
/// Décharge (art. 29, format validé le 2026-12-13) et notification à la commission de wilaya de l'officine (D1, D2) ; l'échange n'est
/// jamais bloqué (D3) : décharge « à signer » et notification « à déposer » rappelées. Droit stock.echanger (comme les échanges).
/// </summary>
public sealed class DechargesPsychotropes(IRegistreLegal depot, IPharmacie pharmacie, IDocumentsPsychotropesLegaux documents,
    IPermissionService droits, IHorloge horloge, ICommissionPsychotropesConnecteur? commission = null)
{
    public async Task<(byte[] Pdf, string NomFichier)> DechargeAsync(long utilisateurId, long echangeId, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockEchanger, "éditer la décharge d’un échange", ct);
        var d = await depot.DechargeAsync(echangeId, ct) ?? throw new RegleMetierException("Aucune décharge : cet échange ne contient pas de psychotrope.");
        var pdf = documents.Decharge(new ContenuDecharge(await EditerRegistreLegal.EnteteAsync(depot, pharmacie, ct), d, horloge.MaintenantUtc));
        await TracerAsync(NaturesEditionLegale.Decharge, echangeId, d.Lignes.Count, pdf, utilisateurId, poste, d.Numero, ct);
        return (pdf, $"decharge_{d.Numero}.pdf");
    }

    public async Task<(byte[] Pdf, string NomFichier, string Message)> NotificationAsync(long utilisateurId, long echangeId, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockEchanger, "éditer la notification d’un échange", ct);
        var d = await depot.DechargeAsync(echangeId, ct) ?? throw new RegleMetierException("Aucune décharge : cet échange ne contient pas de psychotrope.");
        var pdf = documents.Notification(new ContenuNotification(await EditerRegistreLegal.EnteteAsync(depot, pharmacie, ct), [d], null, null, horloge.MaintenantUtc));
        await TracerAsync(NaturesEditionLegale.Notification, echangeId, d.Lignes.Count, pdf, utilisateurId, poste, d.Numero, ct);
        var message = commission is null ? "" : (await commission.NotifierAsync(d, ct)).Message;
        return (pdf, $"notification_commission_{d.Numero}.pdf", message);
    }

    /// <summary>Récapitulatif mensuel (option D1) : seulement si le titulaire l'a activé.</summary>
    public async Task<(byte[] Pdf, string NomFichier)> RecapitulatifAsync(long utilisateurId, int annee, int mois, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockEchanger, "éditer le récapitulatif des échanges", ct);
        if (!(await depot.ParametresAsync(ct)).RecapitulatifMensuel)
            throw new RegleMetierException("Récapitulatif mensuel désactivé : le titulaire l’active dans Registre › Obligations.");
        if (mois is < 1 or > 12 || annee < 2020 || new DateOnly(annee, mois, 1) > horloge.Aujourdhui) throw new RegleMetierException("Mois hors période.", "mois");
        var liste = await depot.DechargesDuMoisAsync(annee, mois, ct);
        if (liste.Count == 0) throw new RegleMetierException("Aucun échange de psychotropes ce mois-ci.");
        var pdf = documents.Notification(new ContenuNotification(await EditerRegistreLegal.EnteteAsync(depot, pharmacie, ct), liste, annee, mois, horloge.MaintenantUtc));
        await TracerAsync(NaturesEditionLegale.RecapitulatifEchanges, null, liste.Count, pdf, utilisateurId, poste, $"{annee}-{mois:00}", ct);
        return (pdf, $"recapitulatif_echanges_{annee}-{mois:00}.pdf");
    }

    public async Task<Page<SuiviDecharge>> SuiviAsync(long utilisateurId, bool seulementEnAttente, DemandePage page, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockEchanger, "consulter les échanges", ct);
        return await depot.SuiviDechargesAsync(seulementEnAttente, page, ct);
    }

    /// <summary>D3 : décharge marquée signée par les deux officines (une fois).</summary>
    public async Task SignerAsync(long utilisateurId, long echangeId, DateOnly le, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockEchanger, "noter la signature d’une décharge", ct);
        var d = await depot.DechargeAsync(echangeId, ct) ?? throw new RegleMetierException("Aucune décharge pour cet échange.");
        if (d.SigneeLe is { } deja) throw new RegleMetierException($"Décharge déjà signée le {deja:dd/MM/yyyy}.");
        if (le > horloge.Aujourdhui) throw new RegleMetierException("La date de signature ne peut pas être dans le futur.", "signee_le");
        if (le < DateOnly.FromDateTime(d.Le.ToLocalTime())) throw new RegleMetierException("La signature ne peut pas précéder l’échange.", "signee_le");
        await depot.SignerDechargeAsync(echangeId, le, utilisateurId, new JournalDansTransaction("psychotrope_decharge_signee", "decharge_psychotrope",
            echangeId, new Dictionary<string, object?> { ["numero"] = d.Numero, ["signee_le"] = le.ToString("yyyy-MM-dd") }, Permissions.StockEchanger), ct);
    }

    private Task TracerAsync(string nature, long? objet, int lignes, byte[] pdf, long utilisateurId, string? poste, string reference, CancellationToken ct)
    {
        var empreinte = RegleOrdonnancePsychotrope.Empreinte(pdf);
        return depot.EnregistrerEditionAsync(new EditionAEcrire(nature, null, null, null, objet, lignes, empreinte, false, utilisateurId, poste),
            new JournalDansTransaction("registre_edition_legale", "edition_registre_legal", null, new Dictionary<string, object?>
            {
                ["nature"] = nature, ["reference"] = reference, ["empreinte"] = empreinte
            }, Permissions.StockEchanger), ct);
    }
}

/// <summary>Art. 11 : contrôle d'une réception de psychotropes et mention « service fait » (droit psychotropes.registre).</summary>
public sealed class ServiceFaitPsychotropes(IRegistreLegal depot, IPermissionService droits)
{
    public async Task<Page<ReceptionPsychotropes>> ListerAsync(long utilisateurId, bool seulementSansServiceFait, DemandePage page, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "consulter le registre des psychotropes", ct);
        return await depot.ReceptionsAsync(seulementSansServiceFait, page, ct);
    }

    public async Task NoterAsync(long utilisateurId, long receptionId, SaisieServiceFait s, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "noter le service fait d’une réception de psychotropes", ct);
        var obs = string.IsNullOrWhiteSpace(s.Observation) ? null : s.Observation.Trim();
        if (!s.ToutConforme && (obs is null || obs.Length < 5))
            throw new RegleMetierException("Livraison non conforme : décrivez les réserves (5 caractères au moins).", "observation");
        if (obs is { Length: > 1000 }) throw new RegleMetierException("Observation : 1 000 caractères au plus.", "observation");
        var r = await depot.ReceptionAsync(receptionId, ct) ?? throw new RegleMetierException("Réception sans psychotrope ou introuvable.");
        if (r.ServiceFaitLe is not null) throw new RegleMetierException("Contrôle déjà noté pour cette réception.");
        await depot.NoterServiceFaitAsync(receptionId, s with { Observation = obs }, utilisateurId, new JournalDansTransaction(
            s.ToutConforme ? "psychotrope_service_fait" : "psychotrope_reception_reserves", "service_fait_reception", receptionId,
            new Dictionary<string, object?>
            {
                ["facture"] = s.FactureConforme, ["lots"] = s.LotsConformes, ["quantites"] = s.QuantitesConformes, ["peremptions"] = s.PeremptionsConformes
            }, Permissions.PsychotropesRegistre), ct);
    }
}

/// <summary>
/// Loi 23-05, art. 5 bis 7 : ordonnance non conforme signalée aux services de santé (DSP) territorialement compétents. Distinct du signalement
/// Qarib (« Signalée », envoyé au central). Droit psychotropes.registre ; édition PDF tracée ; date et mode de transmission notés une fois.
/// </summary>
public sealed class SignalementsDsp(IRegistreLegal depot, IPharmacie pharmacie, IDocumentsPsychotropesLegaux documents,
    IPermissionService droits, IHorloge horloge)
{
    public static readonly IReadOnlyDictionary<string, string> Motifs = new Dictionary<string, string>
    {
        ["falsification"] = "Ordonnance falsifiée ou suspecte",
        ["mentions_manquantes"] = "Mentions obligatoires manquantes",
        ["prescripteur_non_habilite"] = "Prescripteur non habilité",
        ["duree_depassee"] = "Durée de prescription dépassée",
        ["quantite_excessive"] = "Quantité excessive",
        ["ordonnance_expiree"] = "Ordonnance expirée",
        ["exemplaires_manquants"] = "Exemplaires blanc et jaune non présentés",
        ["autre"] = "Autre"
    };

    public static readonly IReadOnlyDictionary<string, string> Modes = new Dictionary<string, string>
    {
        ["depot"] = "Dépôt à la DSP", ["courrier"] = "Courrier", ["courriel"] = "Courriel", ["telephone"] = "Téléphone"
    };

    public async Task<Page<SignalementDsp>> ListerAsync(long utilisateurId, bool seulementNonTransmis, DemandePage page, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "consulter les signalements à la DSP", ct);
        var p = await depot.SignalementsAsync(seulementNonTransmis, page, ct);
        return await droits.EstTitulaireAsync(utilisateurId, ct) ? p : p.Vers(s => s with { Patient = Stock.ConsulterRegistre.Initiales(s.Patient) });
    }

    public async Task<long> CreerAsync(long utilisateurId, SaisieSignalementDsp s, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "signaler une ordonnance à la DSP", ct);
        var motif = s.Motif?.Trim() ?? "";
        if (!Motifs.ContainsKey(motif)) throw new RegleMetierException("Choisissez le motif du signalement.", "motif");
        var description = s.Description?.Trim() ?? "";
        if (description.Length < 10) throw new RegleMetierException("Décrivez la non-conformité (10 caractères au moins).", "description");
        if (description.Length > 2000) throw new RegleMetierException("Description : 2 000 caractères au plus.", "description");
        var numero = string.IsNullOrWhiteSpace(s.NumeroOrdonnance) ? null : s.NumeroOrdonnance.Trim();
        if (numero is { Length: > 60 }) throw new RegleMetierException("N° d’ordonnance : 60 caractères au plus.", "numero_ordonnance");
        var prescripteur = string.IsNullOrWhiteSpace(s.PrescripteurTexte) ? null : s.PrescripteurTexte.Trim();
        if (prescripteur is { Length: > 200 }) throw new RegleMetierException("Prescripteur : 200 caractères au plus.", "prescripteur");
        if (s.DatePrescription > horloge.Aujourdhui) throw new RegleMetierException("La date de prescription ne peut pas être dans le futur.", "date_prescription");
        var saisie = s with { Motif = motif, Description = description, NumeroOrdonnance = numero, PrescripteurTexte = prescripteur };
        return await depot.CreerSignalementAsync(saisie, utilisateurId, id => new JournalDansTransaction("signalement_dsp_cree", "signalement_dsp", id,
            new Dictionary<string, object?> { ["motif"] = motif }, Permissions.PsychotropesRegistre), ct);
    }

    public async Task<(byte[] Pdf, string NomFichier)> EditerAsync(long utilisateurId, long id, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "éditer un signalement à la DSP", ct);
        var s = await depot.SignalementAsync(id, ct) ?? throw new RegleMetierException("Signalement introuvable.");
        var pdf = documents.SignalementDsp(new ContenuSignalementDsp(await EditerRegistreLegal.EnteteAsync(depot, pharmacie, ct), s,
            await depot.NomEmployeAsync(utilisateurId, ct) ?? "", horloge.MaintenantUtc));
        var empreinte = RegleOrdonnancePsychotrope.Empreinte(pdf);
        await depot.EnregistrerEditionAsync(new EditionAEcrire(NaturesEditionLegale.SignalementDsp, null, null, null, id, 1, empreinte, false, utilisateurId, poste),
            new JournalDansTransaction("registre_edition_legale", "edition_registre_legal", null, new Dictionary<string, object?>
            {
                ["nature"] = NaturesEditionLegale.SignalementDsp, ["signalement_id"] = id, ["empreinte"] = empreinte
            }, Permissions.PsychotropesRegistre), ct);
        return (pdf, $"signalement_dsp_{id}.pdf");
    }

    public async Task NoterTransmissionAsync(long utilisateurId, long id, DateOnly le, string? mode, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "noter la transmission d’un signalement à la DSP", ct);
        var m = mode?.Trim() ?? "";
        if (!Modes.ContainsKey(m)) throw new RegleMetierException("Choisissez le mode de transmission.", "mode");
        if (le > horloge.Aujourdhui) throw new RegleMetierException("La date de transmission ne peut pas être dans le futur.", "transmis_le");
        var s = await depot.SignalementAsync(id, ct) ?? throw new RegleMetierException("Signalement introuvable.");
        if (s.TransmisLe is not null) throw new RegleMetierException("Transmission déjà notée.");
        if (le < DateOnly.FromDateTime(s.ConstateLe.ToLocalTime())) throw new RegleMetierException("La transmission ne peut pas précéder le constat.", "transmis_le");
        await depot.NoterTransmissionAsync(id, le, m, utilisateurId, new JournalDansTransaction("signalement_dsp_transmis", "signalement_dsp", id,
            new Dictionary<string, object?> { ["mode"] = m, ["transmis_le"] = le.ToString("yyyy-MM-dd") }, Permissions.PsychotropesRegistre), ct);
    }
}

/// <summary>
/// Art. 9 (décret 21-196) : la commande des psychotropes est formulée séparément des autres médicaments. Le bon d'une commande qui en contient
/// sort en deux parties dans le même fichier : le bon des autres produits, puis le bon des psychotropes (page séparée, quantités seulement,
/// agrément, n° d'Ordre, signature et griffe ; original papier remis au fournisseur à la livraison). Chaque bon des psychotropes est tracé.
/// </summary>
public sealed class BonCommandeSepare(IRegistreLegal depot, IPharmacie pharmacie, IDocumentsPsychotropesLegaux documents, IHorloge horloge)
{
    /// <summary>Null : la commande ne contient aucun psychotrope (bon habituel).</summary>
    public async Task<byte[]?> ProduireAsync(Achats.CommandeDetail c, Achats.Fournisseur f, Func<Achats.CommandeDetail, byte[]> bonAutres, long utilisateurId,
        CancellationToken ct = default)
    {
        var psy = await depot.ProduitsSousRegistreAsync(c.Lignes.Select(l => l.ProduitId).Distinct().ToList(), ct);
        if (psy.Count == 0) return null;
        var autres = c.Lignes.Where(l => !psy.Contains(l.ProduitId)).ToList();
        var psyLignes = c.Lignes.Where(l => psy.Contains(l.ProduitId)).Select(l => (l.Produit, l.QteCommandee)).ToList();
        var pdfAutres = autres.Count == 0 ? null : bonAutres(c with { Lignes = autres });
        var pdf = documents.BonCommandePsychotropes(new BonCommandePsychotropes(await EditerRegistreLegal.EnteteAsync(depot, pharmacie, ct), c.Entete.Numero,
            c.Entete.Date, c.Entete.Statut == "brouillon", f.RaisonSociale, f.Telephone, psyLignes, pdfAutres, horloge.MaintenantUtc));
        var empreinte = RegleOrdonnancePsychotrope.Empreinte(pdf);
        await depot.EnregistrerEditionAsync(new EditionAEcrire(NaturesEditionLegale.BonCommandePsychotropes, null, null, null, c.Entete.Id, psyLignes.Count,
                empreinte, false, utilisateurId, null),
            new JournalDansTransaction("registre_edition_legale", "edition_registre_legal", null, new Dictionary<string, object?>
            {
                ["nature"] = NaturesEditionLegale.BonCommandePsychotropes, ["commande"] = c.Entete.Numero, ["empreinte"] = empreinte
            }, Permissions.AchatsCommander), ct);
        return pdf;
    }
}
