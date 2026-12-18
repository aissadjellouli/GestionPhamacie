using Microsoft.Extensions.DependencyInjection;
using Pharma.Application.Alertes;
using Pharma.Application.Caisse;
using Pharma.Application.Patients;
using Pharma.Application.Catalogue;
using Pharma.Application.Securite;
using Pharma.Application.Stock;
using Pharma.Application.Tracabilite;

namespace Pharma.Application;

public static class DependencyInjection
{
    /// <summary>Cas d'usage. Les ports qu'ils utilisent sont fournis par l'Infrastructure et l'Api.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton<EssaisConnexion>();
        services.AddSingleton<Securite.EssaisCodeDemandeur>();
        services.AddScoped<SeConnecter>();
        services.AddScoped<ChangerMonMotDePasse>();
        // Ressaisie du mot de passe avant une action sensible du titulaire (nouvelle époque de synchronisation)
        services.AddScoped<VerificationMotDePasseActuel>();
        services.AddScoped<RechercherProduits>();
        services.AddScoped<ObtenirLotFefo>();
        services.AddScoped<ListerAlternatives>();
        services.AddScoped<RechercherAuComptoir>();
        services.AddScoped<ConsulterStock>();
        services.AddScoped<ObtenirEtatEtiquetage>();
        services.AddScoped<ListerAlertesOuvertes>();
        services.AddScoped<ObtenirIndicateursAlertes>();
        services.AddScoped<GenererAlertes>();
        services.AddScoped<ReporterAlerte>();
        services.AddScoped<TraiterAlerte>();
        services.AddScoped<RappelerLot>();
        services.AddScoped<ConsulterRappelLot>();
        services.AddScoped<ProposerLotsRappel>();
        // Sérialisation DataMatrix (script 120, lot 10) : file hors ligne vers la base nationale
        services.AddScoped<Serialisation.TraiterFileSerialisation>();
        services.AddScoped<Serialisation.PiloterFileSerialisation>();
        services.AddScoped<ListerMesPermissions>();
        services.AddScoped<Encaisser>();
        services.AddScoped<Caisse.ListerRemisesAutomatiques>();
        services.AddScoped<Caisse.GererRemisesAutomatiques>();
        services.AddScoped<LireVoletChifa>();
        services.AddScoped<RapprocherVoletChifa>();
        services.AddScoped<ConsulterVoletsChifa>();
        services.AddScoped<Chifa.CentresPayeurs>();
        services.AddScoped<Caisse.TypesPrestation>();
        services.AddScoped<Catalogue.Indications>();
        services.AddScoped<Chifa.EnregistrerInfosChifa>();
        services.AddScoped<Chifa.NomenclatureCnasService>();
        services.AddScoped<Chifa.ExclureVenteChifa>();
        services.AddScoped<Chifa.ConflitsFactureChifa>();
        services.AddScoped<Chifa.ConsulterVentesChifa>();
        services.AddScoped<Chifa.GererBordereaux>();
        // Lot B Chifa (script 206) : factures signées lues dans une copie de STOCK.mdb, contrôle de notre vente avant signature
        services.AddScoped<Chifa.FacturesChifaOfficineService>();
        services.AddScoped<Chifa.ControlerVenteChifa>();
        services.AddScoped<Chifa.ListerChifaVente>();
        services.AddScoped<Chifa.ReglerTraitementsChifa>();
        services.AddScoped<GarderPatientVoletChifa>();
        services.AddScoped<AssocierCodeChifa>();
        services.AddScoped<CreerPatientVoletChifa>();
        services.AddScoped<ObtenirEtatCaisse>();
        services.AddScoped<OuvrirSessionCaisse>();
        services.AddScoped<ReglerFondsCaisse>();
        services.AddScoped<CloturerSessionCaisse>();
        services.AddScoped<ConsulterEcartsCaisseRecents>();
        services.AddScoped<MarquerEcartsCaisseVus>();
        services.AddScoped<ObtenirRapportCloture>();
        services.AddScoped<ObtenirParametresCaisse>();
        services.AddScoped<ModifierParametresCaisse>();
        // Facture et retour laissés au changement d'utilisateur : fichier chiffré du poste ou mémoire seule (titulaire, script 156)
        services.AddScoped<ObtenirReglageTachesLaissees>();
        services.AddScoped<ModifierReglageTachesLaissees>();
        services.AddScoped<ConsulterJournal>();
        // Carnet des opérations (loi 25-11, script 252) : traces de consultation sans doublon au rafraîchissement
        services.AddSingleton<Commun.AntiDoublonTraces>(_ => new Commun.AntiDoublonTraces());
        services.AddScoped<Commun.TraceConsultation>();
        services.AddScoped<Commun.VerifierCarnet>();
        // Carnet des opérations et inventaire des violations (script 253)
        services.AddScoped<Commun.TraceDocumentNominatif>();
        services.AddScoped<ProtectionDonnees.CarnetDesOperations>();
        services.AddScoped<ProtectionDonnees.InventaireViolations>();
        services.AddScoped<RechercherPatients>();
        services.AddScoped<CreerPatient>();
        services.AddScoped<RechercherMedecins>();
        services.AddScoped<CreerMedecin>();
        services.AddScoped<ListerOrganismes>();
        // Suggestions pendant la frappe : valeurs déjà saisies des champs de la liste blanche (Commun/Suggestions.cs)
        services.AddScoped<Commun.ProposerValeurs>();
        services.AddScoped<Ordonnances.AnalyserOrdonnance>();
        services.AddScoped<Ordonnances.EnregistrerScanOrdonnance>();
        services.AddScoped<Administration.ObtenirSeuils>();
        services.AddScoped<Administration.ObtenirEtatPoste>();
        // Barre d'état : compteurs des pastilles (ventes en attente, Chifa, traites…), filtrés par les droits, gardés 30 s
        services.AddSingleton<Administration.MemoireCompteursBarre>();
        services.AddScoped<Administration.ConsulterCompteursBarre>();
        services.AddScoped<Administration.EnregistrerSeuils>();
        services.AddScoped<Administration.ObtenirDroits>();
        services.AddScoped<Administration.ListerUtilisateurs>();
        services.AddScoped<Administration.CreerUtilisateur>();
        services.AddScoped<Administration.ModifierUtilisateur>();
        services.AddScoped<Administration.EnregistrerDroits>();
        services.AddScoped<Administration.ReglerDonRemise>();
        services.AddScoped<Administration.ObtenirPharmacie>();
        services.AddScoped<Administration.ModifierPharmacie>();
        services.AddScoped<ConsulterParcoursBoite>();
        services.AddScoped<Achats.ListerFournisseurs>();
        services.AddScoped<Achats.ListerCommandes>();
        services.AddScoped<Achats.ObtenirCommande>();
        services.AddScoped<Achats.ListerSuggestionsCommande>();
        // Commandes saisonnières (script 191) : l'historique des coefficients est gardé en mémoire (calcul sur plusieurs années de ventes)
        services.AddSingleton<Achats.CacheHistoriqueSaisons>();
        services.AddScoped<Achats.CalculerPlanSaisonnier>();
        services.AddScoped<Achats.SuggestionsSaisonnieres>();
        services.AddScoped<Achats.ConsulterReglagesSaisons>();
        services.AddScoped<Achats.EnregistrerParametresSaisons>();
        services.AddScoped<Achats.EnregistrerSaison>();
        services.AddScoped<Achats.CorrigerEvenementSaison>();
        services.AddScoped<Achats.CoefficientsFamilleSaison>();
        services.AddScoped<Achats.LireAlertesSaisons>();
        services.AddScoped<Achats.ListerProduitsSaison>();
        services.AddScoped<Achats.RappelsSaisons>();
        services.AddScoped<Achats.AjouterACommande>();
        services.AddScoped<Achats.ModifierLigneCommande>();
        services.AddScoped<Achats.EmettreCommande>();
        services.AddScoped<Achats.ImprimerCommande>();
        // Multi-grossistes (lot 6) : connecteurs « fichier » et « email », catalogue, comparaison, répartition, envoi
        services.AddScoped<Achats.IGrossisteConnecteur, Achats.GrossisteConnecteurFichier>();
        services.AddScoped<Achats.IGrossisteConnecteur, Achats.GrossisteConnecteurEmail>();
        services.AddScoped<Achats.ConsulterProfilCatalogue>();
        services.AddScoped<Achats.EnregistrerProfilCatalogue>();
        services.AddScoped<Achats.LireColonnesCatalogue>();
        services.AddScoped<Achats.ImporterCatalogueGrossiste>();
        services.AddScoped<Achats.ListerImportsCatalogue>();
        services.AddScoped<Achats.ComparerGrossistes>();
        services.AddScoped<Achats.RepartirCommande>();
        services.AddScoped<Achats.EnvoyerBonParEmail>();
        // Ruptures et substitution (lot 7) : historique des ruptures, patients en attente, liste blanche, fabriqué en Algérie
        services.AddScoped<Achats.ConsulterRuptures>();
        services.AddScoped<Achats.DemanderPrevenirPatient>();
        services.AddScoped<Achats.ConsulterDemandesPatients>();
        services.AddScoped<Achats.PrevenirPatient>();
        services.AddScoped<Achats.CloturerDemandePatient>();
        services.AddScoped<Achats.ChoixPrevenirPatient>();
        services.AddScoped<Achats.ModifierFichePatientEtChoix>();
        services.AddScoped<Achats.FormulaireAccordSmsPatient>();
        services.AddScoped<Catalogue.ConsulterParametreSubstitution>();
        services.AddScoped<Catalogue.ModifierParametreSubstitution>();
        services.AddScoped<Catalogue.GererListeBlanche>();
        services.AddScoped<Catalogue.GererFabricationLocale>();
        services.AddScoped<Achats.AnnulerCommande>();
        services.AddScoped<Achats.Receptionner>();
        services.AddScoped<Achats.ReglerPeremptionReception>();
        services.AddScoped<Catalogue.AutoriserVenteDetail>();
        services.AddScoped<Achats.ModeReception>();
        services.AddScoped<Achats.CompterLivraison>();
        services.AddScoped<Achats.ListerComptagesReception>();
        services.AddScoped<Achats.ObtenirComptageReception>();
        services.AddScoped<Achats.AnnulerComptage>();
        services.AddScoped<Achats.RecompterLivraison>();
        services.AddScoped<Achats.FacturerComptage>();
        services.AddScoped<Achats.DeciderEcartReception>();
        services.AddScoped<Achats.ListerReceptions>();
        services.AddScoped<Achats.ChercherDocumentReception>();
        services.AddScoped<Achats.LireInfosAchat>();
        services.AddScoped<Achats.ObtenirLotRetournable>();
        services.AddScoped<Achats.ListerRetours>();
        services.AddScoped<Achats.ListerLotsRetournables>();
        services.AddScoped<Achats.PreparerRetour>();
        services.AddScoped<Achats.SuivreRetour>();
        services.AddScoped<Achats.ListerLotsAEtiqueter>();
        services.AddScoped<Achats.ImprimerEtiquettes>();
        services.AddScoped<Achats.ImprimerEtiquettesReception>();
        services.AddScoped<Achats.AnalyserReception>();
        services.AddScoped<Mobile.IdentifierCode>();
        services.AddScoped<Caisse.ControlerBoiteCaisse>();
        services.AddScoped<Caisse.ReleverCaisse>();
        services.AddScoped<Securite.DefinirCodeComptoir>();
        services.AddScoped<Securite.EffacerCodeComptoir>();
        services.AddScoped<Securite.SeConnecterParCode>();
        services.AddScoped<Catalogue.ImporterNomenclature>();
        services.AddScoped<Catalogue.ObtenirEtatNomenclature>();
        services.AddScoped<Catalogue.RechercherNomenclature>();
        services.AddScoped<Catalogue.NomenclatureImportee>();
        services.AddScoped<Catalogue.AppliquerClasseNomenclature>();
        services.AddScoped<Stock.ConsulterRegistre>();
        services.AddScoped<Stock.ListerProduitsRegistre>();
        services.AddScoped<Stock.ExporterRegistre>();
        services.AddScoped<Caisse.ObtenirTicket>();
        services.AddScoped<Caisse.ImprimerRecuCredit>();
        // Sorties et entrées d'argent par le tiroir (script 096)
        services.AddScoped<Caisse.OuvrirTiroirAvecEffet>();
        services.AddScoped<Caisse.CorrigerMouvementTiroir>();
        services.AddScoped<Caisse.AnnulerReglementGrossisteTiroir>();
        services.AddScoped<Caisse.ListerMouvementsTiroir>();
        services.AddScoped<Caisse.ObtenirBonSortie>();
        services.AddScoped<Securite.ChoisirAffichage>();
        services.AddScoped<Securite.LireAffichage>();
        services.AddScoped<Caisse.GererVentesEnAttente>();
        // Flux d'événements des postes (2026-11-29) : signaux sans donnée, activité des postes (garde-fou de « Libérer »)
        services.AddSingleton<Caisse.DiffuseurCaisse>();
        services.AddSingleton<Caisse.ISignauxCaisse>(sp => sp.GetRequiredService<Caisse.DiffuseurCaisse>());
        services.AddSingleton<Caisse.ActivitePostes>();
        services.AddSingleton<Caisse.PostesEnMarche>();
        services.AddSingleton<Caisse.GuetteurSignaux>();
        services.AddScoped<Caisse.GererEtatIntermediaire>();
        services.AddScoped<Achats.GererReceptionsEnAttente>();
        services.AddScoped<Securite.VerificationCodeComptoir>();
        services.AddScoped<Securite.AutorisationCourante>();
        // Super admin : compte hors de la base, codes de validation en mémoire du serveur
        services.AddSingleton<SuperAdmin.ValidationsSuperAdmin>();
        services.AddScoped<SuperAdmin.SuperAdminCourant>();
        services.AddScoped<SuperAdmin.SeConnecterSuperAdmin>();
        services.AddScoped<SuperAdmin.EnvoiCodeSuperAdmin>(sp => new SuperAdmin.EnvoiCodeSuperAdmin(
            sp.GetRequiredService<SuperAdmin.ICompteSuperAdmin>(), sp.GetRequiredService<Notifications.IEnvoiSms>(),
            sp.GetRequiredService<Notifications.IEnvoiEmail>(), sp.GetRequiredService<Notifications.IProtectionSecret>(),
            sp.GetService<Notifications.INotificationsDepot>(), pharmacie: sp.GetService<Administration.IPharmacie>()));
        services.AddScoped<SuperAdmin.DemanderValidationSuperAdmin>();
        services.AddScoped<SuperAdmin.CreerCompteSuperAdmin>();
        services.AddScoped<SuperAdmin.ListerRestaurations>();
        services.AddSingleton<SuperAdmin.RestaurationsSuperAdmin>();
        services.AddScoped<Caisse.RechercherVenteAnnulable>();
        services.AddScoped<Caisse.RechercherVenteParBoite>();
        services.AddScoped<Ged.DeposerDocumentGed>();
        services.AddScoped<Caisse.AnnulerVente>();
        services.AddScoped<Securite.ListerValidateurs>();
        services.AddScoped<Caisse.LireVenteRetournable>();
        services.AddScoped<Caisse.EnregistrerRetourClient>();
        services.AddScoped<Achats.ConsulterReglements>();
        services.AddScoped<Achats.EnregistrerReglement>();
        services.AddScoped<Achats.ConsulterTraites>();
        services.AddScoped<Achats.PayerTraite>();
        services.AddScoped<Financements.ConsulterFinancements>();
        services.AddScoped<Financements.EnregistrerPret>();
        services.AddScoped<Financements.EnregistrerEcheancier>();
        services.AddScoped<Financements.PayerEcheancePret>();
        services.AddScoped<Financements.RembourserPretParAnticipation>();
        services.AddScoped<Financements.UtiliserFinancement>();
        services.AddScoped<Financements.RembourserTitulaire>();
        services.AddScoped<Personnel.ConsulterPersonnel>();
        services.AddScoped<Personnel.EnregistrerMembrePersonnel>();
        services.AddScoped<Personnel.ModifierPlafondPersonnel>();
        services.AddScoped<Personnel.AvancerPersonnel>();
        services.AddScoped<Personnel.VerserSalairePersonnel>();
        services.AddScoped<Personnel.AnnulerPersonnel>();
        services.AddScoped<Personnel.ConsulterServicesPonctuels>();
        services.AddScoped<Personnel.PayerServicePonctuel>();
        services.AddScoped<Personnel.AnnulerServicePonctuel>();
        services.AddScoped<Caisse.ConsulterCredits>();
        services.AddScoped<Caisse.EncaisserReglementCredit>();
        services.AddScoped<Caisse.ConsulterAvoir>();
        services.AddScoped<Caisse.RembourserAvoir>();
        services.AddScoped<Caisse.ImprimerReleveCredit>();
        services.AddScoped<Caisse.CorrigerDetteCredit>();
        services.AddScoped<Suivi.ObtenirSuiviDettes>();
        services.AddScoped<Contacts.ConsulterContact>();
        services.AddScoped<Patients.ModifierPatient>();
        services.AddScoped<Patients.MettreAJourFinDroit>();
        services.AddScoped<Patients.ListerSuiviDroitsChifa>();
        services.AddScoped<Patients.ConsulterHistoriquePatient>();
        services.AddScoped<Patients.DroitsPersonnes>();
        services.AddScoped<Patients.AnonymiserPatientsInactifs>();
        services.AddScoped<Patients.ListerFichierPatients>();
        services.AddScoped<Patients.LireFichePatient>();
        services.AddScoped<Contacts.ModifierCoordonneesContact>();
        services.AddScoped<Essai.RetoursEssai>();
        services.AddScoped<Factures.MentionsFacture>();
        services.AddScoped<Stock.ListerLotsEnStock>();
        services.AddScoped<Stock.DeclarerSortieStock>();
        // Échanges entre officines (script 222, 2026-12-09)
        services.AddScoped<Stock.GererConfreres>();
        services.AddScoped<Stock.EnregistrerEchange>();
        services.AddScoped<Stock.GererDemandesConfrere>();
        // Lot 2c (script 225) : demandes entre officines du groupe par le central (relève et demandes reçues)
        services.AddScoped<Stock.ReleverDemandesConfrere>();
        services.AddScoped<Stock.GererDemandesRecues>();
        services.AddScoped<Stock.ReleverMouvementsLegeres>();
        services.AddScoped<Stock.GererMouvementsLegeres>();
        services.AddScoped<Stock.ReleverRepriseLegere>();
        services.AddScoped<Stock.ReprendreEchangesLegere>();
        services.AddScoped<Stock.InviterConfrere>();
        services.AddScoped<Stock.ConsulterEchanges>();
        services.AddScoped<Stock.ImprimerBonEchange>();
        services.AddScoped<Stock.ReglerEchanges>();
        // Vente en instance d'ordonnance (script 229)
        services.AddScoped<Caisse.PrendreEnInstance>();
        services.AddScoped<Caisse.ConsulterInstances>();
        services.AddScoped<Caisse.SuivreInstance>();
        services.AddScoped<Caisse.ImprimerBonInstance>();
        services.AddScoped<Caisse.ConsulterRestesOrdonnance>();
        services.AddScoped<Caisse.CloreResteOrdonnance>();
        services.AddScoped<Caisse.ConsulterAnciennesOrdonnances>();   // script 233 : délivrance sur une ancienne ordonnance
        services.AddScoped<Caisse.ReglerAnciennesOrdonnances>();
        services.AddScoped<Stock.ConsulterEntreesStock>();
        services.AddScoped<Stock.CorrigerEntreeStock>();
        services.AddScoped<Achats.EnregistrerGrossiste>();
        services.AddScoped<LireFicheProduit>();
        services.AddScoped<ModifierProduit>();
        services.AddScoped<GererContenancesManquantes>();
        services.AddScoped<ImporterContenances>();
        services.AddScoped<Fiscal.GererTauxTva>();
        services.AddScoped<Fiscal.ConsulterDroitTimbre>();
        services.AddScoped<Fiscal.ModifierDroitTimbre>();
        services.AddScoped<Fiscal.TauxTvaAutorises>();
        services.AddScoped<Patients.ModifierMedecin>();
        services.AddScoped<Suivi.ModifierDelaiAlerteDettes>();
        services.AddScoped<Tresorerie.ConsulterTresorerie>();
        services.AddScoped<Tresorerie.EnregistrerCompteTresorerie>();
        services.AddScoped<Tresorerie.SaisirMouvementTresorerie>();
        services.AddScoped<Tresorerie.TransfererTresorerie>();
        services.AddScoped<Tresorerie.RemettreCheques>();
        services.AddScoped<Tresorerie.ChequesImpayes>();
        services.AddScoped<Tresorerie.VerserCaisseAuCoffre>();
        services.AddScoped<Factures.ConsulterFactures>();
        services.AddScoped<Factures.Facturation>();
        services.AddScoped<Stock.ConsulterInventaireComplet>();
        services.AddScoped<Stock.GererInventaireComplet>();
        services.AddScoped<Pilotage.ObtenirPilotage>();
        // Tableau de bord financier du titulaire (lot 11) : lecture seule
        services.AddScoped<Pilotage.ObtenirPilotageFinancier>();
        services.AddScoped<Pilotage.ExporterPilotageFinancier>();
        services.AddScoped<Rapports.ObtenirRapport>();
        services.AddScoped<Rapports.ObtenirAffluence>();
        services.AddScoped<Rapports.ObtenirRemisesDons>();
        services.AddScoped<Rapports.ObtenirDureesService>();
        services.AddScoped<Rapports.ObtenirVentesParVendeur>();
        services.AddScoped<Rapports.ListerBeneficiairesRemises>();
        services.AddScoped<Rapports.ObtenirVentesDuJour>();
        services.AddScoped<Rapports.ExporterRapport>();
        services.AddScoped<Reprise.ListerSourcesReprise>();
        services.AddScoped<Reprise.ListerBasesReprise>();
        services.AddScoped<Reprise.ScannerSourceReprise>();
        services.AddScoped<Reprise.ExtraireReprise>();
        services.AddScoped<Reprise.ObtenirEtatReprise>();
        services.AddScoped<Reprise.DeciderProduitReprise>();
        services.AddScoped<Reprise.ChargerReprise>();
        services.AddScoped<Reprise.AnnulerReprise>();
        services.AddScoped<Reprise.GenererRapportReprise>();
        services.AddScoped<Reprise.ConsulterRapportsReprise>();
        services.AddScoped<Reprise.ListerDoublonsImport>();
        services.AddScoped<Reprise.DeciderDoublonImport>();
        services.AddScoped<Reprise.ListerProfilsReprise>();
        services.AddScoped<Reprise.EnregistrerProfilReprise>();
        services.AddScoped<Reprise.ConsulterHistoriqueChifa>();
        services.AddScoped<Administration.ObtenirSeuilStock>();
        services.AddScoped<Administration.ListerSeuilsStockManuels>();
        services.AddScoped<Administration.DefinirSeuilStock>();
        services.AddScoped<Mobile.ConfirmerPeremption>();
        services.AddScoped<Mobile.ScannerBoiteReception>();
        services.AddScoped<Mobile.ListerScansReception>();
        services.AddScoped<Mobile.SupprimerScanReception>();
        services.AddScoped<Mobile.ImporterScansReception>();
        services.AddScoped<Mobile.RemettreScansEnAttente>();
        services.AddScoped<Achats.LireDataMatrix>();
        services.AddScoped<CreerProduit>();
        services.AddScoped<ListerCategoriesProduits>();
        services.AddScoped<LireClassementProduit>();
        services.AddScoped<ModifierClassementProduit>();
        services.AddScoped<ListerProduitsAClasser>();
        services.AddScoped<ReclasserProduits>();
        services.AddScoped<LireBlocageProduit>();
        services.AddScoped<ModifierBlocageProduit>();
        services.AddScoped<ListerEmplacements>();
        services.AddScoped<EnregistrerEmplacement>();
        services.AddScoped<Referentiels.MotifsActifs>();
        services.AddScoped<Referentiels.ListerMotifsReglables>();
        services.AddScoped<Referentiels.EnregistrerMotifReglable>();
        services.AddScoped<RangerProduit>();
        services.AddScoped<ObtenirTableauInventaire>();
        services.AddScoped<ConsulterHistoriqueInventaires>();
        services.AddScoped<CommencerInventaire>();
        services.AddScoped<CommencerInventaireProduit>();
        services.AddScoped<CommencerInventaireSensibles>();
        // Surveillance de la caisse (titulaire)
        services.AddScoped<Surveillance.Surveiller>();
        services.AddScoped<Surveillance.SignalerEvenementCaisse>();
        services.AddScoped<Surveillance.ListerSurveillance>();
        services.AddScoped<Surveillance.TraiterSurveillance>();
        services.AddScoped<Surveillance.ReglerSurveillance>();
        services.AddScoped<Surveillance.GererProduitsSensibles>();
        services.AddScoped<Surveillance.ObtenirTableauRisques>();
        // Intégrité des journaux (lot 2) : scellement, vérification planifiée et écran du titulaire
        services.AddScoped<Integrite.ScellerJournal>();
        services.AddScoped<Integrite.VerifierIntegrite>();
        services.AddScoped<Integrite.ObtenirIntegrite>();
        services.AddScoped<Integrite.VerifierIntegriteMaintenant>();
        // Synchronisation, lot S1 : constitution des lots montants, sans envoi (aucune tâche de fond ne l'appelle encore)
        services.AddScoped<Synchronisation.ConstitutionLotsSync>();
        // Synchronisation, lot S2 : envoi au serveur central, activation, réglages
        services.AddSingleton<Synchronisation.VerrouSync>();
        services.AddScoped<Synchronisation.EnvoyerLotsSync>();
        services.AddScoped<Synchronisation.ActiverSync>();
        services.AddScoped<Synchronisation.ReglerSync>();
        // Mutualisation des réglages, lot M4 : application des modèles du serveur central, adoption, garde des cas d'usage de saisie locale
        services.AddScoped<Reglages.IGardeReglagesCentraux, Reglages.GardeReglagesCentraux>();
        services.AddScoped<Reglages.AppliquerReglagesMutualises>();
        services.AddScoped<Reglages.AdopterReglageCentral>();
        services.AddScoped<Reglages.LibererReglagesMutualises>();
        services.AddScoped<Reglages.ConsulterReglagesMutualises>();
        services.AddScoped<Reglages.ConsulterParametreFiscal>();
        services.AddScoped<Reglages.ModifierParametreFiscal>();
        services.AddScoped<Reglages.ConsulterParametreTracabilite>();
        services.AddScoped<Reglages.ModifierParametreTracabilite>();
        // Réseau d'officines, socle (lot RS1, script 178)
        services.AddScoped<Reseau.ConsulterReseau>();
        services.AddScoped<Reseau.ModifierReseau>();
        services.AddScoped<Reseau.ListerCommunes>();
        // Stock du groupe du titulaire (lot RS2) : dernière réponse gardée si le central est injoignable
        services.AddSingleton<Reseau.MemoireStockGroupe>();
        services.AddScoped<Reseau.ChercherStockGroupe>();
        services.AddScoped<Reseau.ConsulterConsultationsReseau>();
        services.AddScoped<Reseau.ConsulterConfirmationGroupe>();
        services.AddScoped<Reseau.ConfirmerGroupe>();
        // Exceptions de réglage par réseau (script 192) et départ d'un réseau depuis le poste (script central 066)
        services.AddScoped<Reseau.ConsulterExceptionsReseau>();
        services.AddScoped<Reseau.EnregistrerExceptionReseau>();
        services.AddScoped<Reseau.RetirerExceptionReseau>();
        services.AddScoped<Reseau.QuitterReseau>();
        // Service matériel, lot 5 (script central 108) : écran « Matériel et service » du titulaire, tout est relu au central
        services.AddScoped<Materiel.ConsulterMateriel>();
        services.AddScoped<Materiel.LireLignesMateriel>();
        services.AddScoped<Materiel.DemanderDevisMateriel>();
        services.AddScoped<Materiel.SignalerPanneMateriel>();
        // « Mes réseaux » sur le poste (script central 061) : lecture seule, dernière réponse gardée 5 minutes au plus
        services.AddSingleton<Reseau.MemoireMesReseaux>();
        services.AddScoped<Reseau.ConsulterMesReseaux>();
        // Lot RS4 (script central 062), désactivé par l'interrupteur de l'éditeur : état, recherche dans les réseaux par défaut et d'entraide
        services.AddSingleton<Reseau.MemoireEtatZone>();
        services.AddScoped<Reseau.ConsulterEtatZone>();
        services.AddScoped<Reseau.ChercherZone>();
        services.AddScoped<Reseau.ListerOfficinesStockGroupe>();
        services.AddScoped<Reseau.ConsulterListeStockGroupe>();
        services.AddScoped<Reseau.ConsulterVuesStockGroupe>();
        // Recherche en cascade dans tous les réseaux (« go cascade », script central 067) et lieux du référentiel pour le lieu préféré du patient
        services.AddScoped<Reseau.ChercherCascade>();
        // « Disponible ailleurs » malgré un équivalent en stock (script 202) : vérification au clic, raison et droit (ou code), garde des recherches
        services.AddScoped<Reseau.ChercheurEquivalent>();
        services.AddScoped<Reseau.VerifierEquivalentAilleurs>();
        services.AddScoped<Reseau.GardeEquivalentAilleurs>();
        services.AddScoped<Reseau.JustifierRechercheAilleurs>();
        services.AddScoped<Reseau.RechercherLieux>();
        // Retour du service (2026-11-30) : recherches refusées pour indisponibilité gardées jusqu'à la fin de la journée, essai léger du central
        services.AddSingleton<Reseau.DemandesReseauEnAttente>();
        services.AddScoped<Reseau.SonderRetourReseau>();
        // Pharmacies de garde (lot RSG, script central 063) : lecture au central gardée en mémoire (ticket, afficheur client, écran du poste), rappel de la veille
        services.AddSingleton<Gardes.MemoireGardes>();
        services.AddScoped<Gardes.ActualiserGardes>();
        services.AddScoped<Gardes.ConsulterGardes>();
        services.AddScoped<Gardes.RappelsGarde>();
        // Tracodex Qarib (vitrine publique, lot V1, script 207) : horaires, exceptions, fiche, accord ; état et charte relus au central
        services.AddSingleton<Vitrine.MemoireEtatVitrine>();
        services.AddScoped<Vitrine.ConsulterVitrine>();
        services.AddScoped<Vitrine.EnregistrerHorairesVitrine>();
        services.AddScoped<Vitrine.EnregistrerFicheVitrine>();
        services.AddScoped<Vitrine.ListerExceptionsVitrine>();
        services.AddScoped<Vitrine.AjouterExceptionVitrine>();
        services.AddScoped<Vitrine.RetirerExceptionVitrine>();
        services.AddScoped<Vitrine.LireCharteVitrine>();
        services.AddScoped<Vitrine.ConsulterEtatVitrine>();
        services.AddScoped<Vitrine.ActualiserDiffusionVitrine>();
        services.AddScoped<Vitrine.ConsulterAfficheVitrine>();
        services.AddScoped<Vitrine.DonnerAccordVitrine>();
        services.AddScoped<Vitrine.RetirerAccordVitrine>();
        // Tracodex Qarib, étape « Ordonnance et réservation » (lot L1, script 212) : réglage, clé, relève, file, jugement, signalement
        services.AddScoped<Patients.Qarib.ConsulterEtatQarib>();
        services.AddScoped<Patients.Qarib.CompterQaribAJuger>();
        services.AddScoped<Patients.Qarib.EnregistrerReglageQarib>();
        services.AddScoped<Patients.Qarib.GenererCleQarib>();
        services.AddScoped<Patients.Qarib.LireCharteQarib>();
        services.AddScoped<Patients.Qarib.DonnerAccordQarib>();
        services.AddScoped<Patients.Qarib.RetirerAccordQarib>();
        services.AddScoped<Patients.Qarib.ListerFileQarib>();
        services.AddScoped<Patients.Qarib.PrendreDemandeQarib>();
        services.AddScoped<Patients.Qarib.OuvrirOrdonnanceQarib>();
        services.AddScoped<Patients.Qarib.ControlerLignesQarib>();
        services.AddScoped<Patients.Qarib.JugerDemandeQarib>();
        services.AddScoped<Patients.Qarib.SignalerDemandeQarib>();
        // Proposition d'officine, compléments à confirmer, activation d'un compte au comptoir (billets d'activation : mémoire du serveur, un seul exemplaire)
        services.AddSingleton<Patients.Qarib.BilletsActivationQarib>();
        services.AddScoped<Patients.Qarib.ListerOfficinesProposablesQarib>();
        services.AddScoped<Patients.Qarib.ProposerOfficineQarib>();
        services.AddScoped<Patients.Qarib.ListerComplementsQarib>();
        services.AddScoped<Patients.Qarib.RepondreComplementQarib>();
        services.AddScoped<Patients.Qarib.LireActivationQarib>();
        services.AddScoped<Patients.Qarib.DeciderActivationQarib>();
        services.AddScoped<Patients.Qarib.ReleverQarib>();
        services.AddScoped<Patients.Qarib.OuvrirRetraitQarib>();
        services.AddScoped<Patients.Qarib.RattraperRetraitsQarib>();
        services.AddScoped<Patients.Qarib.ListerReservationsQarib>();
        services.AddScoped<Patients.Qarib.AnnulerReservationQarib>();
        services.AddScoped<Patients.Qarib.EntretenirQarib>();
        services.AddScoped<Patients.Qarib.LibererRefusInterrompusQarib>();
        services.AddScoped<Patients.Qarib.ObtenirStatistiquesQarib>();   // statistiques Qarib du poste (journal du script 217)
        services.AddScoped<Patients.Qarib.ListerDetailStatistiquesQarib>();
        services.AddScoped<Patients.Qarib.PurgerStatistiquesQarib>();
        services.AddScoped<Patients.Qarib.SynchroniserStockReserveQarib>();   // script 215 : stock mis de côté suivi à la relève
        services.AddScoped<Patients.Qarib.DeclinerDemandeQarib>();   // script 216 : refus à la réception
        services.AddScoped<Patients.Qarib.SuivreRefusQarib>();
        // Synchronisation, lot S6 : chargement complet (activation, demande, réactivation, lots manquants)
        services.AddSingleton<Synchronisation.SuiviChargementSync>();
        services.AddScoped<Synchronisation.ChargementCompletSync>();
        services.AddScoped<Synchronisation.RechargerSync>();
        // Synchronisation, lot S6.2 : base revenue en arrière, nouvelle époque (titulaire)
        services.AddScoped<Synchronisation.RepartirNouvelleEpoqueSync>();
        services.AddScoped<Synchronisation.PrendreActeRestaurationSync>();
        // Synchronisation, lot S7.2b : accès à distance (code de rattachement tiré par le titulaire)
        services.AddScoped<Synchronisation.GenererCodeAccesDistant>();
        services.AddScoped<Synchronisation.ComptesAccesDistant>();
        // Synchronisation, lot S3 : bandeau, alertes au titulaire, réglages de supervision, purge de la file
        services.AddSingleton<Synchronisation.MemoireSupervisionSync>();
        services.AddScoped<Synchronisation.ConsulterAttenteSync>();
        // Barre d'état : liaisons avec le serveur central et le 2e serveur (élément seulement en anomalie, tout employé connecté)
        services.AddSingleton<Synchronisation.MemoireLiaisonsPoste>();
        services.AddScoped<Synchronisation.ConsulterLiaisonsPoste>();
        services.AddScoped<Synchronisation.SurveillerSynchronisation>();
        // Lots S5.1 et S5.5 : ordres envoyés par le serveur central
        services.AddScoped<Synchronisation.IOrganismesCentraux, Synchronisation.OrganismesCentraux>();
        services.AddScoped<Synchronisation.IListesCentrales, Synchronisation.ListesCentrales>();
        services.AddScoped<Synchronisation.ReglagesCommunsOrdre>();
        services.AddScoped<Synchronisation.ExecuterOrdreCentral>();
        // Lot RS3d : empreintes des référentiels géographiques envoyées au central (tâche de fond quotidienne)
        services.AddScoped<Synchronisation.EnvoyerEmpreintesReferentiels>();
        services.AddScoped<Synchronisation.AppliquerOrdresCentraux>();
        services.AddScoped<Synchronisation.ConfirmerOrdreCentral>();
        services.AddScoped<Synchronisation.RefuserOrdreCentral>();
        // Reste du lot S7.3 : message du titulaire à distance (barre d'état de tous les postes, fermeture par le titulaire local)
        services.AddScoped<Synchronisation.LireMessageCentral>();
        services.AddScoped<Synchronisation.FermerMessageCentral>();
        services.AddScoped<Synchronisation.ReglerSupervisionSync>();
        services.AddScoped<Synchronisation.PurgerSortieSync>();
        // Registre des psychotropes renforcé (lot 8) : alertes et forçage, annulations, concordance, scellement mensuel, antibiotiques
        services.AddScoped<Psychotropes.ControlerDelivrancePsychotrope>();
        services.AddScoped<Psychotropes.ForcerAlertesPsychotropes>();
        services.AddScoped<Psychotropes.ControleAlertesPsychotropes>();
        services.AddScoped<Psychotropes.ParametrerAlertesPsychotropes>();
        services.AddScoped<Psychotropes.ParametrerZonePsychotropes>();
        services.AddScoped<Psychotropes.ListerForcagesPsychotropes>();
        services.AddScoped<Psychotropes.AnnulerEcritureRegistre>();
        services.AddScoped<Psychotropes.ScellerRegistreMensuel>();
        services.AddScoped<Psychotropes.SuiviClassesTherapeutiques>();
        // Registre conforme au décret 19-379 (script 250) : éditions légales, risque avéré, inventaire trimestriel, décharges, service fait, DSP
        services.AddScoped<Psychotropes.ReglerIdentiteReglementaire>();
        services.AddScoped<Psychotropes.ReglerRegistreLegal>();
        services.AddScoped<Psychotropes.EditerRegistreLegal>();
        services.AddScoped<Psychotropes.ConsulterObligationsPsychotropes>();
        services.AddScoped<Psychotropes.GererRisqueAvere>();
        services.AddScoped<Psychotropes.AttesterExemplairesPsychotrope>();
        services.AddScoped<Psychotropes.InventairePsychotropes>();
        services.AddScoped<Psychotropes.DechargesPsychotropes>();
        services.AddScoped<Psychotropes.ServiceFaitPsychotropes>();
        services.AddScoped<Psychotropes.SignalementsDsp>();
        services.AddScoped<Psychotropes.BonCommandeSepare>();
        services.AddScoped<Integrite.IControleJournal, Psychotropes.ConcordanceRegistre>();
        // Journal fiscal des ventes (lot 3) : clôtures scellées, continuité des tickets, écran et export du titulaire
        services.AddScoped<Fiscal.ScellerClotureCaisse>();
        services.AddScoped<Fiscal.ScellerMois>();
        services.AddScoped<Fiscal.ScellerPeriodesEchues>();
        services.AddScoped<Fiscal.ControlerNumerotation>();
        services.AddScoped<Fiscal.ObtenirJournalFiscal>();
        services.AddScoped<Fiscal.ExporterJournalFiscal>();
        services.AddScoped<ObtenirInventaire>();
        services.AddScoped<CompterLot>();
        services.AddScoped<CompterUnitesLot>();
        services.AddScoped<ScannerBoiteInventaire>();
        services.AddScoped<TerminerInventaire>();
        services.AddScoped<ListerMouvementsComptage>();
        services.AddScoped<RepondreMouvementComptage>();
        services.AddScoped<NoterOuvertureInventaire>();
        services.AddScoped<AnnulerInventaire>();
        services.AddScoped<DeciderEcartInventaire>();
        services.AddScoped<ModifierParametresInventaire>();
        // Inventaire à plusieurs employés et répartition des rayons (script 230)
        services.AddScoped<ConsulterEquipeInventaire>();
        services.AddScoped<ModifierParametresEquipeInventaire>();
        services.AddScoped<OuvrirProduitInventaire>();
        services.AddScoped<LibererProduitInventaire>();
        services.AddScoped<RepartirDeZeroInventaire>();
        services.AddScoped<RepartirRayonsInventaire>();
        services.AddScoped<Rapports.ModifierTvaSorties>();
        services.AddScoped<RechercherDci>();
        services.AddScoped<Notifications.INotificationService, Notifications.NotificationService>();
        // Lot O6 : alertes métier selon les packs de l'offre, alertes de sécurité toujours
        services.AddScoped<Notifications.AlertesTitulaire>();
        services.AddScoped<Notifications.IAlertesTitulaire>(sp => new Notifications.AlertesTitulaireSelonOffre(
            sp.GetRequiredService<Notifications.AlertesTitulaire>(), sp.GetRequiredService<Offre.IPacksOffre>()));
        // Lot « export » (2026-12-13) : connexions à la base hors API, contrôle des rôles (111b), jeton d'export à usage unique
        services.AddSingleton<SecuriteBase.EtatSondeBase>();
        services.AddSingleton<SecuriteBase.JetonsExport>();
        services.AddSingleton(SecuriteBase.JetonsConnexion.Commun);   // jetons des connexions lancées par l'API (revue du 2026-12-16)
        services.AddScoped<SecuriteBase.SurveillerConnexionsBase>();
        services.AddScoped<SecuriteBase.ControlerSeparationRoles>();
        services.AddScoped<SecuriteBase.ConsulterSecuriteBase>();
        services.AddScoped<SecuriteBase.DemanderJetonExport>();
        services.AddScoped<Notifications.TraiterFileAttente>();
        services.AddScoped<Notifications.ConsulterAlertesNonEnvoyees>();
        services.AddScoped<Notifications.MarquerAlertesNonEnvoyeesVues>();
        services.AddScoped<Notifications.EnvoyerRapportQuotidien>();
        services.AddScoped<Notifications.ObtenirReglagesNotification>();
        services.AddScoped<Notifications.ModifierReglagesNotification>();
        services.AddScoped<Notifications.ListerDestinataires>();
        services.AddScoped<Notifications.EnregistrerDestinataire>();
        services.AddScoped<Notifications.EnvoyerMessageTest>();
        services.AddScoped<Notifications.ValiderDestinataire>();
        services.AddScoped<Notifications.EnvoyerCodeVerification>();
        services.AddScoped<Notifications.VerifierCodeDestinataire>();
        services.AddScoped<Notifications.ConsulterFileMessages>();
        services.AddScoped<Sauvegardes.LancerSauvegarde>();
        services.AddScoped<Sauvegardes.SauvegardeAutomatique>();
        services.AddScoped<Sauvegardes.SurveillerSauvegardeDisque>();
        services.AddScoped<Sauvegardes.ObtenirSauvegardes>();
        services.AddScoped<Sauvegardes.ModifierReglagesSauvegarde>();
        // PC de secours : seconde copie vérifiée, alerte de retard, test de restauration (2026-11-16)
        services.AddScoped<Sauvegardes.CopierSauvegardeSecours>();
        services.AddScoped<Sauvegardes.SurveillerCopieSecours>();
        services.AddScoped<Sauvegardes.ModifierReglagesCopieSecours>();
        // 2e serveur (2026-11-16, script 122) : écran, alerte de réplication, réglages par serveur, export / import de la clé
        services.AddScoped<SecondServeur.ObtenirSecondServeur>();
        services.AddScoped<SecondServeur.SurveillerReplication>();
        // Bascule du 2e serveur, lot 1 (2026-11-23) : détection d'un serveur écarté (état en mémoire, lu par le lot 3 via IServeurEcarteDetecte)
        services.AddSingleton<SecondServeur.SuiviServeurEcarte>();
        services.AddSingleton<SecondServeur.IServeurEcarteDetecte>(sp => sp.GetRequiredService<SecondServeur.SuiviServeurEcarte>());
        services.AddScoped<SecondServeur.SurveillerServeurEcarte>();
        // Lot 3 : lecture seule du serveur écarté (verrou de la base et écart gardé en base ; IVerrouBase et IEcartsDepot viennent de l'Infrastructure)
        services.AddSingleton<SecondServeur.GardienServeurEcarte>();
        // Vague 2, lot V2-4 : retrait du serveur 1 (cas 2), alertes reçues du 2e serveur, enregistrement des décisions de bascule au redémarrage en principal
        // (IEcrituresServeur, IJournalSysteme, IDecisionsBasculeDepot, IFichiersDecisionBascule viennent de l'Infrastructure et de l'API)
        services.AddSingleton<SecondServeur.RetraitServeur>();
        services.AddSingleton<SecondServeur.LimiteAlertesHoraire>();
        services.AddScoped<SecondServeur.RecevoirAlerteInterServeurs>();
        services.AddScoped<SecondServeur.EnregistrerDecisionsBascule>();
        services.AddScoped<SecondServeur.ConsulterRapportsBascule>();
        services.AddScoped<SecondServeur.ModifierServeurOfficine>();
        services.AddScoped<SecondServeur.ModifierSeuilsReplication>();
        services.AddScoped<SecondServeur.ModifierCopieGed>();
        services.AddScoped<SecondServeur.ExporterCleScellement>();
        services.AddScoped<SecondServeur.ImporterCleScellement>();
        services.AddScoped<Sauvegardes.TesterRestaurationCopie>();
        // Chiffrement des sauvegardes (script 251) : clé de restauration du titulaire, copies, essais trimestriels
        services.AddScoped<Sauvegardes.ObtenirChiffrementSauvegardes>();
        services.AddScoped<Sauvegardes.CreerCleRestauration>();
        services.AddScoped<Sauvegardes.ConfirmerCopiesCle>();
        services.AddScoped<Sauvegardes.DeposerCleAuCentral>();
        services.AddScoped<Sauvegardes.RecupererCleDuCentral>();
        services.AddScoped<Sauvegardes.EssayerRestauration>();
        services.AddScoped<Sauvegardes.SurveillerChiffrementSauvegardes>();
        // Liste des postes autorisés (2026-11-24, script 167) : caches (mode, clés, noms réservés) et dernières preuves en singleton, gestion par le titulaire
        services.AddSingleton<Postes.RegistrePostesAutorises>();
        services.AddSingleton<Postes.DernieresPreuvesPostes>();
        services.AddSingleton<Postes.AlertesPostes>();
        services.AddScoped<Postes.GererPostesAutorises>();
        // Offre de base et options (script 172) : activation signée par l'éditeur, contrôlée avec la clé publique du programme
        services.AddSingleton<Offre.CacheOffre>();
        services.AddScoped<Offre.OffreCourante>(sp => new Offre.OffreCourante(sp.GetRequiredService<Offre.IActivationsOffreDepot>(),
            sp.GetRequiredService<Commun.IHorloge>(), cache: sp.GetRequiredService<Offre.CacheOffre>(),
            // Point 5 du 2026-11-27 : clé de ce serveur (TPM) et date plancher hors base, fournies par l'infrastructure
            cleServeur: sp.GetService<Offre.ICleServeur>(), plancher: sp.GetService<Offre.IDatePlancherFichier>()));
        services.AddScoped<Offre.ILimitesOffre>(sp => sp.GetRequiredService<Offre.OffreCourante>());
        services.AddScoped<Offre.IPacksOffre>(sp => sp.GetRequiredService<Offre.OffreCourante>());
        services.AddScoped<Offre.GererOffre>();
        services.AddScoped<Offre.RappelsOffre>();
        return services;
    }
}
