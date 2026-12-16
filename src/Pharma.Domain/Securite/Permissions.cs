namespace Pharma.Domain.Securite;

/// <summary>Codes des permissions, identiques à la table "permission".</summary>
public static class Permissions
{
    public const string CaisseVendre = "caisse.vendre";
    public const string CaisseSupprimerLigne = "caisse.supprimer_ligne";
    public const string CaisseAnnulerVente = "caisse.annuler_vente";
    public const string CaisseRemise = "caisse.remise";
    /// <summary>Créer, modifier et arrêter les remises automatiques (réglé sur l'employé par le titulaire).</summary>
    public const string CaisseRemisesAuto = "caisse.remises_auto";
    public const string CaisseRetourEspeces = "caisse.retour_especes";
    public const string CaisseOuvrirTiroir = "caisse.ouvrir_tiroir";
    public const string CaisseVoirEcart = "caisse.voir_ecart";
    /// <summary>Faire la relève et clôturer la caisse (085) ; un vendeur le fait avec le code comptoir d'un ayant droit.</summary>
    public const string CaisseCloturer = "caisse.cloturer";
    /// <summary>Vendre sans ordonnance un médicament de liste I ou II (jamais un psychotrope ni un stupéfiant).</summary>
    public const string CaisseVendreSansOrdonnance = "caisse.vendre_sans_ordonnance";
    /// <summary>Vente en instance d'ordonnance (script 229, 2026-12-09, V4) : prendre un médicament de liste I ou II sans ordonnance, rien payé ;
    /// annuler une instance saisie par erreur ; décider à la reprise si une boîte d'une autre marque est couverte (Q4).</summary>
    public const string CaisseVenteInstance = "caisse.vente_instance";
    /// <summary>Délivrance sur une ancienne ordonnance du patient (script 233, 2026-12-09, A3) : produit de liste I ou II d'une ordonnance déjà
    /// enregistrée avec une vente passée, jamais un psychotrope ni un stupéfiant, toujours en vente libre ; titulaire et pharmacien assistant au départ.</summary>
    public const string CaisseAncienneOrdonnance = "caisse.ancienne_ordonnance";
    public const string CreditAccorder = "credit.accorder";
    public const string CreditDepasserPlafond = "credit.depasser_plafond";
    public const string PsychotropesDelivrer = "psychotropes.delivrer";
    public const string PsychotropesRegistre = "psychotropes.registre";
    /// <summary>Forcer une alerte du registre dont la règle exige un valideur (script 117) ; accordable par code comptoir.</summary>
    public const string PsychotropesForcerAlerte = "psychotropes.forcer_alerte";
    public const string StockConsulter = "stock.consulter";
    public const string StockAjuster = "stock.ajuster";
    public const string StockDeclarerPerime = "stock.declarer_perime";
    /// <summary>Donner un échantillon ou une gratuité (don à un nécessiteux) ; jamais un produit sous registre.</summary>
    public const string StockDonner = "stock.donner";
    /// <summary>Donner ou recevoir des produits d'un confrère et régler le solde (échanges entre officines, script 222, 2026-12-09).</summary>
    public const string StockEchanger = "stock.echanger";
    /// <summary>Corriger une entrée de stock (PPA, n° de lot, péremption, SHP, quantité ; 103) ; jamais autorisable par code comptoir.</summary>
    public const string StockCorrigerEntree = "stock.corriger_entree";
    public const string PrixModifier = "prix.modifier";
    public const string ProduitsBloquer = "produits.bloquer";
    public const string CatalogueCreer = "catalogue.creer";
    /// <summary>Autoriser un produit à la vente au détail (comprimé, flacon), script 257 : titulaire seul par défaut.</summary>
    public const string CatalogueVenteDetail = "catalogue.vente_detail";
    public const string AchatsCommander = "achats.commander";
    public const string AchatsReceptionner = "achats.receptionner";
    public const string AchatsRegler = "achats.regler";
    public const string TresorerieGerer = "tresorerie.gerer";
    public const string FacturesGerer = "factures.gerer";
    public const string AchatsRetourFournisseur = "achats.retour_fournisseur";
    /// <summary>Valider un écart entre le comptage (réception à l'aveugle) et la facture d'une livraison.</summary>
    public const string AchatsValiderEcart = "achats.valider_ecart";
    public const string ChifaImporter = "chifa.importer";
    public const string ChifaBordereaux = "chifa.bordereaux";
    /// <summary>Exclure une vente Chifa du traitement, ou la rétablir (script 100) ; jamais autorisable par code comptoir.</summary>
    public const string ChifaExclure = "chifa.exclure";
    public const string RapportsVentes = "rapports.ventes";
    public const string RapportsMarges = "rapports.marges";
    public const string AdminParametres = "admin.parametres";
    public const string AdminUtilisateurs = "admin.utilisateurs";
    public const string AdminSauvegardes = "admin.sauvegardes";
    /// <summary>Valider les doublons d'import de patients (093) ; décision d'administration, jamais autorisable par code comptoir.</summary>
    public const string RepriseDoublons = "reprise.doublons";
    /// <summary>Voir le bandeau « Synchronisation en attente » sur son poste (titulaire et rôles choisis dans la matrice des droits).</summary>
    public const string SynchronisationSuivre = "sync.suivre";
    /// <summary>Régler la localisation de la pharmacie et le partage du stock avec le réseau d'officines (script 178, titulaire par défaut).</summary>
    public const string ReseauRegler = "reseau.regler";
    /// <summary>Chercher un produit dans le stock des autres officines du réseau et voir qui a consulté le stock (script 179, titulaire par défaut).</summary>
    public const string ReseauConsulter = "reseau.consulter";
    /// <summary>
    /// Chercher un produit en rupture dans les réseaux d'officines alors qu'un équivalent (même DCI, dosage et forme) est en stock vendable
    /// dans la pharmacie (script 202, titulaire et pharmacien assistant par défaut) ; sans ce droit, code comptoir d'un ayant droit.
    /// </summary>
    public const string CaisseChercherMalgreEquivalent = "caisse.chercher_malgre_equivalent";
    /// <summary>
    /// Tracodex Qarib (vitrine publique, script 207) : horaires publics, exceptions et fiche publique de l'officine (titulaire par défaut,
    /// délégable). L'accord de publication et son retrait restent au titulaire seul, quel que soit ce droit.
    /// </summary>
    public const string VitrineRegler = "vitrine.regler";

    // ---- Tracodex Qarib, étape « Ordonnance et réservation » (script 212 ; titulaire et pharmacien assistant par défaut, délégables) ----
    /// <summary>Voir la file des ordonnances Qarib reçues.</summary>
    public const string PatientsConsulter = "patients.consulter";
    /// <summary>Ouvrir la photo d'une ordonnance Qarib, la juger (conforme, refus motivé) et désigner les produits.</summary>
    public const string PatientsJuger = "patients.juger";
    /// <summary>Signaler une ordonnance Qarib (suspicion de falsification ou de trafic).</summary>
    public const string PatientsSignaler = "patients.signaler";
    /// <summary>Confirmer ou refuser un complément d'ordonnance Qarib (lot E2).</summary>
    public const string PatientsCompleter = "patients.completer";
    /// <summary>Retirer une réservation Qarib à la caisse par son code (lot E3).</summary>
    public const string PatientsRetirer = "patients.retirer";
    /// <summary>Activer un compte patient Qarib au comptoir (lot E1).</summary>
    public const string PatientsActiver = "patients.activer";

    /// <summary>
    /// Consulter l'historique des achats d'un patient et de ses ayants droit dans l'officine, et rouvrir l'ordonnance scannée d'une vente
    /// (script 219 ; réservé au titulaire et aux ayants droit : titulaire seul par défaut, délégable). Donnée de santé : chaque consultation est journalisée ;
    /// les produits sous registre restent réservés au droit « psychotropes.registre ».
    /// </summary>
    public const string PatientsHistorique = "patients.historique";

    /// <summary>
    /// Traiter les demandes d'accès et de rectification des patients sur leurs données (loi 18-07, art. 35 ; script 243) : enregistrer la demande,
    /// éditer le PDF de toutes leurs données, noter la rectification, refuser avec motif. Donnée personnelle et de santé : titulaire seul par
    /// défaut, délégable ; chaque étape et chaque édition sont journalisées.
    /// </summary>
    public const string PatientsDroitsPersonnes = "patients.droits_personnes";

    /// <summary>
    /// Protection des données (loi 18-07, rédaction de la loi 25-11 ; script 253) : lire le carnet des opérations (journal des actions et
    /// transmissions au central), en remettre un extrait à l'ANPDP, tenir l'inventaire des violations de données. Titulaire seul par défaut,
    /// délégable (délégué à la protection des données) ; chaque lecture et chaque extrait sont inscrits au carnet.
    /// </summary>
    public const string ProtectionDonnees = "protection.donnees";
}
