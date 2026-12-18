using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Pharma.Application.Alertes;
using Pharma.Application.Caisse;
using Pharma.Application.Patients;
using Pharma.Infrastructure.Caisse;
using Pharma.Infrastructure.Patients;
using Pharma.Application.Catalogue;
using Pharma.Application.Chifa;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Stock;
using Pharma.Application.Tracabilite;
using Pharma.Infrastructure.Alertes;
using Pharma.Infrastructure.Chifa;
using Pharma.Infrastructure.Impression;
using Pharma.Infrastructure.Lecture;
using Pharma.Infrastructure.Securite;
using Pharma.Infrastructure.Systeme;
using Pharma.Infrastructure.Tracabilite;

namespace Pharma.Infrastructure;

/// <summary>DossierArchiveChifa : copie des fichiers Chifa lus (GED\Chifa).</summary>
/// <param name="FichierSuperAdmin">Fichier chiffré du compte super admin (vide : C:\ProgramData\Tracodex\super-admin.dat).</param>
/// <param name="DossierSynchronisation">Dossier de la clé et du certificat de synchronisation de ce serveur (vide : C:\ProgramData\TracodexSynchronisation).</param>
/// <param name="FichierCleIntegrite">Fichier chiffré de la clé de scellement des journaux (vide : C:\ProgramData\Tracodex\cle-integrite.dat).</param>
/// <param name="RacineDonnees">Racine des données (réglage Donnees:Racine ; vide : C:\ProgramData\Tracodex sous Windows, /var/lib/pharmaofficine ailleurs).</param>
/// <param name="Protection">Protection des secrets locaux, choisie par l'hôte (vide : DPAPI machine, comportement d'origine).</param>
/// <param name="DossierArchivesFiscales">Archives des rapports fiscaux scellés (réglage Fiscal:DossierArchives ; vide : racine\archives-fiscales).</param>
/// <param name="FichierCopieSecours">Réglages et état de la copie de secours (réglage CopieSecours:Fichier ; vide : racine\copie-secours.json).</param>
/// <param name="ModeDemo">Mode démonstration (réglage Demo:Actif) : e-mails, SMS et export Chifa factices, filigrane des PDF.</param>
/// <param name="CopieStockChifa">Copie de STOCK.mdb de CHIFA-Officine lue en lecture seule (réglage Chifa:CopieStock ; vide : non réglée, lot B).</param>
public sealed record InfrastructureOptions(string ChaineConnexion, string DossierExportChifa, string DossierOrdonnances, string? CheminPgDump = null,
    string? DossierArchiveChifa = null, string? FichierSuperAdmin = null, string? FichierCleIntegrite = null, string? DossierSynchronisation = null,
    string? RacineDonnees = null, IProtectionDonnees? Protection = null, string? DossierArchivesFiscales = null, string? FichierCopieSecours = null,
    bool ModeDemo = false, string? CopieStockChifa = null);

public static class DependencyInjection
{
    /// <summary>Fuseau de l'officine (Algérie, UTC+1 toute l'année) : celui de la base (migration 083) et des connexions de l'API.</summary>
    public const string Fuseau = "Africa/Algiers";

    /// <summary>
    /// Chaîne de connexion de l'API : Timezone=Africa/Algiers ajouté si elle n'en précise pas (dates SQL calculées dans le fuseau de
    /// l'officine, même si la base n'a pas encore reçu la migration 083) ; un fuseau déjà précisé est gardé.
    /// </summary>
    public static string AvecFuseau(string chaineConnexion)
    {
        var b = new NpgsqlConnectionStringBuilder(chaineConnexion);
        if (string.IsNullOrWhiteSpace(b.Timezone)) b.Timezone = Fuseau;
        return b.ConnectionString;
    }

    /// <summary>Adaptateurs des ports de l'Application : PostgreSQL, sécurité, horloge, Chifa, impression.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, InfrastructureOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ChaineConnexion))
            throw new InvalidOperationException("Chaîne de connexion « Pharmacie » manquante.");

        // Bascule du 2e serveur, lot 3 : source de l'API verrouillable en lecture seule (serveur écarté) ; l'écart gardé en base a sa propre
        // source, sans verrou, pour pouvoir s'écrire et se lever même quand les connexions de l'API sont en lecture seule
        var verrou = new SecondServeur.ConnexionsLectureSeule();
        services.AddSingleton(verrou);
        services.AddSingleton<Application.SecondServeur.IVerrouBase>(verrou);
        services.AddSingleton(verrou.CreerSource(AvecFuseau(options.ChaineConnexion)));
        // Même nom d'application et mêmes sessions relevées que la source principale : la sonde des connexions hors API (lot « export ») les reconnaît
        var sourceEcart = SecuriteBase.RegistreSessionsApi.CreerSource(AvecFuseau(options.ChaineConnexion));
        services.AddSingleton<Application.SecuriteBase.ISessionsApi>(SecuriteBase.RegistreSessionsApi.Commun);
        services.AddScoped<Application.SecuriteBase.ISecuriteBaseDepot, SecuriteBase.SecuriteBaseSql>();
        services.AddSingleton<Application.SecondServeur.IEcartsDepot>(new SecondServeur.EcartsSql(sourceEcart));
        // Vague 2, lot V2-4 : retrait (serveur 1), journal des actions du serveur et décisions de bascule (sans verrou de lecture seule : ce sont les écritures d'un serveur écarté) ;
        // lectures et promotion du 2e serveur sur la source de l'API (la copie est en recovery, aucune écriture)
        services.AddSingleton<Application.SecondServeur.IEcrituresServeur>(new SecondServeur.EcrituresServeurSql(sourceEcart));
        services.AddSingleton<Application.SecondServeur.IJournalSysteme>(new SecondServeur.JournalSystemeSql(sourceEcart));
        services.AddSingleton<Application.SecondServeur.IDecisionsBasculeDepot>(new SecondServeur.DecisionsBasculeSql(sourceEcart));
        services.AddSingleton<Application.SecondServeur.IRapportsBasculeDepot>(new SecondServeur.RapportsBasculeSql(sourceEcart));
        services.AddSingleton<Application.SecondServeur.IBasePromotion>(sp => new SecondServeur.BasePromotionSql(sp.GetRequiredService<NpgsqlDataSource>()));
        // Dossiers du serveur et protection des secrets hors base : inchangés sous Windows sans réglage (C:\ProgramData\Tracodex, DPAPI)
        var racine = DossiersDonnees.Racine(options.RacineDonnees);
        var protection = options.Protection ?? new ProtectionDpapiMachine();
        services.AddSingleton(protection);
        static string Choisir(string? reglage, string defaut) => string.IsNullOrWhiteSpace(reglage) ? defaut : reglage;
        // Mode démonstration (docs/demo-cloud.md, étape 2) : lu par les cas d'usage (mots de passe des comptes de démonstration)
        // et par les générateurs de PDF (filigrane) ; les adaptateurs factices remplacent les envois réels plus bas
        services.AddSingleton(new Application.Demo.ModeDemo(options.ModeDemo));
        services.AddSingleton(new FiligranePdf(options.ModeDemo));

        services.AddSingleton<IHorloge, HorlogeSysteme>();
        services.AddSingleton<VerificateurBcrypt>();
        services.AddSingleton<IVerificateurMotDePasse>(sp => sp.GetRequiredService<VerificateurBcrypt>());
        services.AddSingleton<Application.Administration.IHacheurMotDePasse>(sp => sp.GetRequiredService<VerificateurBcrypt>());
        services.AddScoped<Administration.AdministrationSql>();
        services.AddScoped<Application.Administration.ISeuilsAdmin>(sp => sp.GetRequiredService<Administration.AdministrationSql>());
        services.AddScoped<Application.Administration.IUtilisateursAdmin>(sp => sp.GetRequiredService<Administration.AdministrationSql>());
        services.AddScoped<Application.Administration.IPharmacie>(sp => sp.GetRequiredService<Administration.AdministrationSql>());
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IComptesLecture, ComptesLecture>();
        services.AddScoped<ICatalogueLecture, CatalogueLecture>();
        services.AddScoped<ICatalogueEcriture, CatalogueEcritureSql>();
        services.AddScoped<IClassementProduits, ClassementProduitsSql>();
        services.AddScoped<IBlocageProduits, BlocageProduitsSql>();
        services.AddScoped<Pharma.Application.Stock.ISortiesStock, SortiesStockSql>();
        services.AddScoped<Pharma.Application.Stock.IEchangesOfficines, EchangesOfficinesSql>();
        // Script 250 : registre des psychotropes conforme au décret 19-379
        services.AddScoped<RegistreLegalSql>();
        services.AddScoped<Pharma.Application.Psychotropes.IRegistreLegal>(sp => sp.GetRequiredService<RegistreLegalSql>());
        services.AddScoped<Pharma.Application.Psychotropes.IRisqueAvere>(sp => sp.GetRequiredService<RegistreLegalSql>());
        services.AddScoped<Pharma.Application.Caisse.IVentesEnInstance, Pharma.Infrastructure.Caisse.VentesEnInstanceSql>();
        services.AddScoped<Pharma.Application.Caisse.IRestesOrdonnance, Pharma.Infrastructure.Caisse.RestesOrdonnanceSql>();
        services.AddScoped<Pharma.Application.Caisse.IAnciennesOrdonnances, Pharma.Infrastructure.Caisse.AnciennesOrdonnancesSql>();   // script 233
        services.AddScoped<Pharma.Application.Stock.IDemandesConfrere, DemandesConfrereSql>();
        services.AddScoped<Pharma.Application.Stock.IDemandesConfrereReseau, DemandesConfrereReseauSql>();
        services.AddScoped<Pharma.Application.Stock.IMouvementsLegeres, MouvementsLegeresSql>();
        services.AddScoped<Pharma.Application.Stock.IRepriseLegere, RepriseLegereSql>();
        services.AddScoped<Pharma.Application.Stock.IEntreesStock, EntreesStockSql>();
        services.AddScoped<Pharma.Application.Achats.IGrossistes, Achats.GrossistesSql>();
        services.AddScoped<Pharma.Application.Achats.ISaisons, Achats.SaisonsSql>();
        services.AddScoped<Pharma.Application.Achats.ISaisonsRappelDepot, Achats.SaisonsRappelSql>();
        services.AddScoped<Pharma.Application.Achats.ICatalogueGrossistes, Achats.CatalogueGrossistesSql>();
        // Ruptures et substitution (lot 7, 116)
        services.AddScoped<Pharma.Application.Achats.IRupturesGrossistes, Achats.RupturesGrossistesSql>();
        services.AddScoped<Pharma.Application.Achats.IDemandesPatients, Achats.DemandesPatientsSql>();
        // Formulaire d'accord SMS (2026-11-16, script 123)
        services.AddScoped<Pharma.Application.Achats.IFormulaireAccordSmsDepot, Achats.FormulaireAccordSmsSql>();
        services.AddSingleton<Pharma.Application.Achats.IDocumentsAccordSms, DocumentsPdf>();
        services.AddScoped<Pharma.Application.Catalogue.ISubstitution, Achats.SubstitutionSql>();
        services.AddScoped<IProduitsModification, ProduitsModificationSql>();
        services.AddScoped<IContenancesManquantes, Catalogue.ContenancesManquantesSql>();
        services.AddScoped<IContenancesImport, Catalogue.ContenancesManquantesSql>();
        services.AddScoped<Pharma.Application.Fiscal.ITauxTva, Fiscal.TauxTvaSql>();
        services.AddScoped<Pharma.Application.Fiscal.IDroitTimbreDepot, Fiscal.DroitTimbreSql>();
        services.AddScoped<Pharma.Application.Essai.IRetoursEssai, Securite.RetoursEssaiSql>();
        services.AddScoped<IEmplacements, EmplacementsSql>();
        services.AddScoped<Pharma.Application.Referentiels.IMotifsReglables, Referentiels.MotifsReglablesSql>();
        services.AddScoped<Pharma.Application.Commun.ISuggestionsDepot, Referentiels.SuggestionsSql>();
        services.AddScoped<IInventaires, InventairesSql>();
        services.AddScoped<IMouvementsComptage, MouvementsComptageSql>();
        services.AddScoped<Pharma.Application.Stock.IInventairesEquipe, Lecture.InventairesEquipeSql>();
        services.AddScoped<Pharma.Application.Mobile.IMobile, MobileSql>();
        services.AddScoped<Pharma.Application.Securite.ICodesComptoir, Securite.CodesComptoirSql>();
        services.AddScoped<Pharma.Application.Securite.IEtatConnexions, Securite.EtatConnexionsSql>();
        // Jetons révoqués à la déconnexion, en base (script local 186) : lus par le singleton RevocationJetons de l'API
        services.AddSingleton<Pharma.Application.Securite.IJetonsRevoques, Securite.JetonsRevoquesSql>();
        services.AddScoped<Pharma.Application.Catalogue.INomenclature, Catalogue.NomenclatureSql>();
        services.AddSingleton<Pharma.Application.Catalogue.ILecteurNomenclature, Catalogue.LecteurNomenclatureXlsx>();
        services.AddScoped<Pharma.Application.Administration.ISeuilsStock, Administration.SeuilsStockSql>();
        services.AddScoped<ILotsLecture, LotsLecture>();
        services.AddScoped<IAlternativesLecture, AlternativesLecture>();
        services.AddScoped<IEquivalentsComptoir, EquivalentsComptoirSql>();
        services.AddScoped<IStockLecture, StockLecture>();
        services.AddScoped<IEtiquetageLecture, EtiquetageLecture>();
        services.AddScoped<IAlertesLecture, AlertesLecture>();
        services.AddScoped<Pharma.Application.Alertes.IIndicateursAlertes, Alertes.IndicateursAlertesSql>();
        services.AddScoped<IMoteurAlertes, MoteurAlertesSql>();
        services.AddScoped<Application.Alertes.IAlertesLotsDelaisses, Lecture.AlertesLotsDelaissesSql>();
        services.AddScoped<Application.Surveillance.ISurveillance, Surveillance.SurveillanceSql>();
        services.AddScoped<Application.Surveillance.IRisques, Surveillance.RisquesSql>();
        services.AddScoped<Application.Caisse.IVoletsChifa, Caisse.VoletsChifaSql>();
        services.AddScoped<Application.Caisse.IRapprochementsVolet, Caisse.RapprochementsVoletSql>();
        services.AddScoped<Application.Chifa.IVentesChifa, Chifa.VentesChifaSql>();
        // Nomenclature CNAS et indicateurs de majoration (script 203)
        services.AddScoped<Chifa.NomenclatureCnasSql>();
        services.AddScoped<Application.Chifa.INomenclatureCnas>(s => s.GetRequiredService<Chifa.NomenclatureCnasSql>());
        services.AddScoped<Application.Caisse.IIndicateursMajorationChifa>(s => s.GetRequiredService<Chifa.NomenclatureCnasSql>());
        services.AddScoped<Application.Chifa.IConflitsFactureChifa, Chifa.ConflitsFactureChifaSql>();
        services.AddScoped<Application.Chifa.ICentresPayeurs, Chifa.CentresPayeursSql>();
        services.AddScoped<Application.Chifa.IBordereaux, Chifa.BordereauxSql>();
        // Lot B Chifa (script 206) : factures signées lues dans une copie de STOCK.mdb ; contrôle de notre vente avant signature
        services.AddScoped<Application.Chifa.IFacturesChifaOfficine, Chifa.FacturesChifaOfficineSql>();
        services.AddScoped<Application.Chifa.IProduitsControleChifa, Chifa.ProduitsControleChifaSql>();
        services.AddScoped<Application.Chifa.ITraitementsChifa, Chifa.TraitementsChifaSql>();
        // Démonstration : aucune copie lue (lecture coupée, comme la reprise ODBC)
        services.AddSingleton<Application.Chifa.ILecteurCopieStockChifa>(sp => new Chifa.LecteurCopieStockChifa(
            options.ModeDemo ? null : options.CopieStockChifa, sp.GetRequiredService<ILogger<Chifa.LecteurCopieStockChifa>>()));
        services.AddScoped<Application.Caisse.ITypesPrestation, Caisse.TypesPrestationSql>();
        services.AddScoped<Application.Catalogue.IIndications, Lecture.IndicationsSql>();
        services.AddSingleton<Application.Commun.ITraceErreurs, Systeme.TraceErreurs>();
        services.AddScoped<IAlertesEcriture, AlertesEcriture>();
        services.AddScoped<IRappelLot, RappelLotSql>();
        services.AddScoped<ILotsRappelables, LotsRappelablesSql>();
        // Sérialisation (script 120) : adaptateur FACTICE tant que l'API du MIPH n'est pas connue [À VÉRIFIER]
        services.AddScoped<Application.Serialisation.IFileSerialisation, Serialisation.FileSerialisationSql>();
        services.AddScoped<Application.Serialisation.ISerialisationConnecteur, Serialisation.SerialisationFactice>();
        services.AddScoped<JournalSql>();
        services.AddScoped<IJournal>(sp => sp.GetRequiredService<JournalSql>());
        services.AddScoped<IJournalLecture>(sp => sp.GetRequiredService<JournalSql>());
        services.AddScoped<Pharma.Application.Commun.ICarnetDepot, CarnetSql>();
        services.AddScoped<Pharma.Application.ProtectionDonnees.ICarnetLecture, CarnetLectureSql>();
        services.AddScoped<Pharma.Application.ProtectionDonnees.IViolationsDonnees, ViolationsDonneesSql>();
        services.AddScoped<PatientsSql>();
        services.AddScoped<IPatients>(sp => sp.GetRequiredService<PatientsSql>());
        services.AddScoped<IMedecins>(sp => sp.GetRequiredService<PatientsSql>());
        services.AddScoped<Pharma.Application.Patients.IDemandesDroitsPersonnes, DemandesDroitsPersonnesSql>();
        services.AddScoped<Pharma.Application.Patients.IAnonymisationPatients, AnonymisationPatientsSql>();
        services.AddScoped<IOrganismes>(sp => sp.GetRequiredService<PatientsSql>());
        services.AddScoped<ISuiviDroitsChifa, SuiviDroitsChifaSql>();
        services.AddScoped<IHistoriquePatient, HistoriquePatientSql>();
        services.AddScoped<IFichierPatients, FichierPatientsSql>();
        services.AddScoped<IPreparationVente, PreparationVenteSql>();
        services.AddScoped<IVentesEcriture, VentesEcritureSql>();
        services.AddScoped<RemisesAutomatiquesSql>();
        services.AddScoped<IRemisesAutomatiques>(sp => sp.GetRequiredService<RemisesAutomatiquesSql>());
        services.AddScoped<IRemisesAutomatiquesAdmin>(sp => sp.GetRequiredService<RemisesAutomatiquesSql>());
        services.AddScoped<ISessionsCaisse, SessionsCaisseSql>();
        services.AddScoped<IFondsCaisse, FondsCaisseSql>();   // script 260 : fond par poste, comptage à l'ouverture
        services.AddScoped<IReglageTachesLaissees, ReglageTachesLaisseesSql>();
        // Liste des postes autorisés (script 167) : sans état, en singleton (lu par les caches et la vérification des preuves)
        services.AddSingleton<Application.Postes.IPostesAutorisesDepot, Postes.PostesAutorisesSql>();
        services.AddScoped<Application.Offre.IActivationsOffreDepot, Offre.ActivationsOffreSql>();
        // Pharmacies de garde (lot RSG) : rappels de la veille déjà faits, au journal des actions
        services.AddScoped<Application.Gardes.IGardesRappelDepot, Gardes.GardesRappelSql>();
        // Point 5 du 2026-11-27 : clé de ce serveur (TPM, sinon logicielle ; créée par --creer-cle-serveur) et date plancher hors base
        services.AddSingleton<Application.Offre.ICleServeur>(_ => Offre.CleServeurLocale.Creer(racine));
        services.AddSingleton<Application.Offre.IDatePlancherFichier>(sp =>
            new Offre.DatePlancherFichier(Offre.DatePlancherFichier.CheminParDefaut(racine), sp.GetService<Microsoft.Extensions.Logging.ILogger<Offre.DatePlancherFichier>>()));
        services.AddScoped<IEcartsCaisseRecents, EcartsCaisseRecentsSql>();
        services.AddSingleton<IDocumentsPdf, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.ProtectionDonnees.IDocumentsCarnet, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Rapports.IDocumentsRapports, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Stock.IDocumentsRegistre, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Factures.IDocumentsFactures, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Stock.IDocumentsInventaire, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Caisse.IDocumentsCredit, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Caisse.IDocumentsTicket, DocumentsPdf>();
        // Sorties et entrées d'argent par le tiroir (script 096) : écritures et bon de sortie
        services.AddScoped<Pharma.Application.Caisse.ITiroir, TiroirSql>();
        services.AddSingleton<Pharma.Application.Caisse.IDocumentsBonSortie, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Personnel.IDocumentsPersonnel, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Personnel.IDocumentsServices, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Chifa.IDocumentsBordereau, DocumentsPdf>();
        services.AddScoped<Pharma.Application.Stock.ICampagnesInventaire, Lecture.CampagnesInventaireSql>();
        services.AddScoped<Pharma.Application.Pilotage.IPilotage, Lecture.PilotageSql>();
        // Tableau de bord financier (lot 11)
        services.AddScoped<Pharma.Application.Pilotage.IPilotageFinancier, Lecture.PilotageFinancierSql>();
        services.AddSingleton<Pharma.Application.Pilotage.IDocumentsPilotageFinancier, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.SecondServeur.IDocumentsRapportBascule, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Stock.IDocumentsEchanges, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Psychotropes.IDocumentsPsychotropesLegaux, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Caisse.IDocumentsInstances, DocumentsPdf>();
        services.AddSingleton<Pharma.Application.Patients.IDocumentsDroitsPersonnes, DocumentsPdf>();
        services.AddScoped<Pharma.Application.Stock.IRegistrePsychotropes, RegistreSql>();
        services.AddScoped<Pharma.Application.Caisse.ITicketLecture, Caisse.TicketSql>();
        services.AddScoped<Pharma.Application.Caisse.ILangueTicket, Caisse.LangueTicketSql>();
        services.AddScoped<Pharma.Application.Caisse.IRecusCredit, Caisse.RecusCreditSql>();
        services.AddScoped<Pharma.Application.Securite.IPreferencesAffichage, Securite.PreferencesAffichageSql>();
        services.AddScoped<Pharma.Application.Caisse.IVentesEnAttente, Caisse.VentesEnAttenteSql>();
        services.AddScoped<Pharma.Application.Caisse.IEtatIntermediaireCaisse, Caisse.EtatIntermediaireSql>();
        services.AddScoped<Pharma.Application.Achats.IReceptionsEnAttente, Achats.ReceptionsEnAttenteSql>();
        services.AddScoped<Pharma.Application.Caisse.IAnnulationsVente, Caisse.AnnulationsVenteSql>();
        services.AddScoped<Pharma.Application.Caisse.IVentesParBoite, Caisse.AnnulationsVenteSql>();
        services.AddScoped<Pharma.Application.Caisse.IRetoursClient, Caisse.RetoursClientSql>();
        services.AddScoped<Pharma.Application.Caisse.ICreditsClients, Caisse.CreditsClientsSql>();
        services.AddScoped<Pharma.Application.Caisse.IAvoirs, Caisse.AvoirsSql>();
        services.AddScoped<Pharma.Application.Suivi.ISuiviDettes, Suivi.SuiviDettesSql>();
        services.AddScoped<Pharma.Application.Contacts.IContacts, Contacts.ContactsSql>();
        services.AddScoped<Pharma.Application.Securite.IDetenteursDroit, Securite.DetenteursDroitSql>();
        services.AddScoped<Pharma.Application.Tresorerie.ITresorerie, Tresorerie.TresorerieSql>();
        services.AddScoped<Pharma.Application.Tresorerie.IChequesImpayes, Tresorerie.ChequesImpayesSql>();
        services.AddScoped<Pharma.Application.Factures.IFactures, Factures.FacturesSql>();
        services.AddScoped<Pharma.Application.Achats.IReglementsFournisseurs, Achats.ReglementsFournisseursSql>();
        services.AddScoped<Pharma.Application.Caisse.IAnnulationsReglementTiroir, Achats.ReglementsFournisseursSql>();
        services.AddScoped<Pharma.Application.Achats.ITraites, Achats.TraitesSql>();
        services.AddScoped<Pharma.Application.Financements.IFinancements, Financements.FinancementsSql>();
        services.AddScoped<Pharma.Application.Personnel.IPersonnel, Personnel.PersonnelSql>();
        services.AddScoped<Pharma.Application.Personnel.IServicesPonctuels, Personnel.ServicesPonctuelsSql>();
        services.AddSingleton<Pharma.Application.Financements.ILecteurTableau, Financements.LecteurTableau>();
        services.AddScoped<Pharma.Application.Rapports.IRapports, RapportsSql>();
        services.AddScoped<Pharma.Application.Rapports.IRemisesDons, RemisesDonsSql>();
        services.AddScoped<Pharma.Application.Rapports.IDureesService, DureesServiceSql>();
        services.AddScoped<Pharma.Application.Rapports.IVentesParVendeur, VentesParVendeurSql>();
        // Reprise : la base de Pharma Officine elle-même n'est jamais proposée ni lue comme « ancienne base »
        services.AddSingleton<Pharma.Application.Reprise.ISourceReprise>(new Reprise.SourceOdbc(new NpgsqlConnectionStringBuilder(options.ChaineConnexion).Database));
        services.AddScoped<Pharma.Application.Reprise.IRepriseImport, Reprise.RepriseSql>();
        services.AddScoped<Pharma.Application.Reprise.IReferentielReprise, Reprise.ReferentielRepriseSql>();
        services.AddScoped<Pharma.Application.Reprise.IRapportsReprise, Reprise.RapportsRepriseSql>();
        services.AddSingleton<Pharma.Application.Reprise.IFichiersSourceReprise, Reprise.EmpreintesSourceReprise>();
        services.AddSingleton<Pharma.Application.Reprise.IDocumentsRapportReprise, DocumentsPdf>();
        services.AddScoped<Pharma.Application.Reprise.IDoublonsImport, Reprise.DoublonsImportSql>();
        services.AddScoped<Pharma.Application.Reprise.IProfilsReprise, Reprise.ProfilsRepriseSql>();
        services.AddScoped<Pharma.Application.Reprise.IHistoriqueChifa, Reprise.HistoriqueChifaSql>();
        services.AddScoped<Application.Ordonnances.IRapprochementCatalogue, Ordonnances.RapprochementSql>();
        services.AddSingleton<Application.Ordonnances.IStockageOrdonnances>(new Ordonnances.StockageOrdonnancesFichiers(options.DossierOrdonnances));
        services.AddScoped<ITracabiliteLecture, TracabiliteLecture>();
        services.AddSingleton<CodesInternesLot>();
        services.AddScoped<Application.Achats.IAchats, Achats.AchatsSql>();
        services.AddScoped<Application.Achats.IComptagesReception, Achats.ComptagesReceptionSql>();
        services.AddScoped<Application.Achats.IReglageReception, Achats.ReglageReceptionSql>();
        services.AddScoped<Application.Catalogue.IVenteDetailProduits, Catalogue.VenteDetailProduitsSql>();
        services.AddSingleton<Application.Achats.IDocumentsAchats, DocumentsAchats>();
        services.AddScoped<Application.Notifications.INotificationsDepot, Notifications.NotificationsSql>();
        services.AddScoped<Application.Notifications.ICodesVerificationDestinataire, Notifications.CodesVerificationDestinataireSql>();
        services.AddScoped<Application.Notifications.IFileMessagesLecture, Notifications.NotificationsSql>();
        services.AddScoped<Application.Notifications.IDonneesRapport, Notifications.DonneesRapportSql>();
        services.AddScoped<Application.Notifications.IAlertesNonEnvoyees, Notifications.AlertesNonEnvoyeesSql>();
        // Revue n° 8 : alertes du sujet « second_serveur » mises en file, envoyées et signalées sans le verrou de lecture seule (serveur écarté)
        services.AddSingleton(new Application.Notifications.NotificationsSansVerrou(
            new Notifications.NotificationsSql(sourceEcart, Domain.Notifications.TypeNotification.SecondServeur),
            new Notifications.AlertesNonEnvoyeesSql(sourceEcart)));
        services.AddSingleton<Application.Notifications.IProtectionSecret, Notifications.ProtectionSecretSmtp>();
        if (options.ModeDemo)
        {
            // Démonstration : rien ne sort (journal du serveur seulement, refus « indisponible en démonstration »)
            services.AddSingleton<Application.Notifications.IEnvoiEmail, Demo.EnvoiEmailDemo>();
            services.AddSingleton<Application.Achats.IEnvoiEmailPieceJointe, Demo.EnvoiEmailDemo>();
            services.AddSingleton<Application.Notifications.IEnvoiSms, Demo.EnvoiSmsDemo>();
        }
        else
        {
            services.AddSingleton<Application.Notifications.IEnvoiEmail, Notifications.EnvoiEmailMailKit>();
            services.AddSingleton<Application.Achats.IEnvoiEmailPieceJointe, Notifications.EnvoiEmailMailKit>();
            services.AddSingleton<Application.Notifications.IEnvoiSms, Notifications.EnvoiSmsModemGsm>();
        }
        services.AddSingleton<Application.SuperAdmin.ICompteSuperAdmin>(new Securite.CompteSuperAdminFichier(
            Choisir(options.FichierSuperAdmin, Path.Combine(racine, "super-admin.dat")), protection));
        services.AddScoped<Application.SuperAdmin.ITitulaireLecture, Securite.TitulaireLecture>();
        // Intégrité des journaux : clé de scellement hors de la base (DPAPI machine), registre et vérifications en base (script 111)
        var scelleur = new Securite.ScelleurIntegriteLocal(Choisir(options.FichierCleIntegrite, Path.Combine(racine, "cle-integrite.dat")), protection);
        services.AddSingleton<Application.Integrite.IScelleurIntegrite>(scelleur);
        // 2e serveur (script 122) : export / import de la clé (même fichier), réglages par serveur, réplication
        services.AddSingleton<Application.SecondServeur.ICleIntegriteStockee>(scelleur);
        services.AddScoped<Application.SecondServeur.ISecondServeurDepot, SecondServeur.SecondServeurSql>();
        services.AddScoped<Application.SecondServeur.ISautCompteursBascule, SecondServeur.SautCompteursBasculeSql>();
        services.AddScoped<Application.Integrite.IIntegriteDepot, Securite.IntegriteSql>();
        services.AddScoped<Application.Synchronisation.ISortieSyncDepot, Synchronisation.SortieSyncSql>();
        // Synchronisation, lot S2 : envoi et accusés (script 128) ; clé et certificat de CE serveur hors base (DPAPI machine)
        services.AddScoped<Application.Synchronisation.IEnvoiSyncDepot, Synchronisation.EnvoiSyncSql>();
        // Mutualisation des réglages, lot M4 : état des 11 tables et application des modèles du serveur central (script 141)
        services.AddScoped<Application.Reglages.IReglagesMutualisesDepot, Reglages.ReglagesMutualisesSql>();
        services.AddScoped<Application.Reglages.ILectureValeurReglage>(sp => (Reglages.ReglagesMutualisesSql)sp.GetRequiredService<Application.Reglages.IReglagesMutualisesDepot>());
        services.AddScoped<Application.Reglages.IParametresFiscalTracabilite, Reglages.ParametresFiscalTracabiliteSql>();
        services.AddScoped<Application.Reseau.IReseauDepot, Reseau.ReseauSql>();
        services.AddScoped<Application.Reseau.IReseauExceptionsDepot, Reseau.ReseauExceptionsSql>();
        services.AddScoped<Application.Reseau.IJustificationsEquivalent, Reseau.JustificationsEquivalentSql>();
        services.AddScoped<Application.Vitrine.IVitrineDepot, Vitrine.VitrineSql>();
        services.AddScoped<Application.Vitrine.IDiffusionVitrineDepot, Vitrine.DiffusionVitrineSql>();
        // Tracodex Qarib, étape « Ordonnance et réservation » (lot L1, script 212) : réglage, clé publique, enveloppes reçues, classement des produits
        services.AddScoped<Application.Patients.Qarib.IQaribDepot, Patients.Qarib.QaribSql>();
        services.AddScoped<Application.Patients.Qarib.IStockReserveQarib, Patients.Qarib.StockReserveQaribSql>();   // script 215 : stock mis de côté
        services.AddScoped<Application.Patients.Qarib.IStatistiquesQaribDepot, Patients.Qarib.StatistiquesQaribSql>();   // script 217 : statistiques Qarib
        services.AddScoped<Application.Patients.Qarib.IRefusReceptionQaribDepot, Patients.Qarib.RefusReceptionQaribSql>();   // script 216 : refus à la réception
        services.AddScoped<Application.Patients.Qarib.IClasseProduitsQarib, Patients.Qarib.ClasseProduitsQaribSql>();
        services.AddScoped<Application.Patients.Qarib.IRetraitsQaribDepot, Patients.Qarib.RetraitsQaribSql>();
        services.AddScoped<Application.Patients.Qarib.IProduitsParCleQarib, Patients.Qarib.ProduitsParCleQaribSql>();
        // Synchronisation, lot S6 : chargement complet (script 129)
        services.AddScoped<Application.Synchronisation.IChargementSyncDepot, Synchronisation.ChargementSyncSql>();
        // Synchronisation, lot S3 : supervision (bandeau, alertes) et purge de la file (script 140)
        services.AddScoped<Synchronisation.SupervisionSyncSql>();
        services.AddScoped<Application.Synchronisation.ISupervisionSyncDepot>(sp => sp.GetRequiredService<Synchronisation.SupervisionSyncSql>());
        services.AddScoped<Application.Synchronisation.IPurgeSyncDepot>(sp => sp.GetRequiredService<Synchronisation.SupervisionSyncSql>());
        // Lots S5.1 et S5.5 : ordres reçus du serveur central (script 145)
        services.AddScoped<Application.Synchronisation.IOrdresCentrauxDepot, Synchronisation.OrdresCentrauxSql>();
        services.AddScoped<Application.Synchronisation.IReferentielsLocaux, Synchronisation.ReferentielsLocauxSql>();
        // Reste du lot S7.3 : message du titulaire à distance affiché sur les postes (script 160)
        services.AddScoped<Application.Synchronisation.IMessageCentralDepot, Synchronisation.MessageCentralSql>();
        services.AddSingleton<Application.Synchronisation.ICertificatSync>(new Synchronisation.CertificatSyncFichier(
            Choisir(options.DossierSynchronisation, Path.Combine(racine, "Synchronisation")), protection));
        // Clé privée Qarib de l'officine : fichier protégé du PC serveur (dossier « Qarib » des données), jamais en base
        services.AddSingleton<Application.Patients.Qarib.IMagasinCleQarib>(new Patients.Qarib.CleQaribFichier(Path.Combine(racine, "Qarib"), protection));
        // Accès au central pour « Ordonnance et réservation » : absent tant que le central (lots C4 à C6) n'est pas livré
        services.AddSingleton<Application.Patients.Qarib.IClientQaribCentral, Patients.Qarib.ClientQaribCentralAbsent>();
        services.AddSingleton<Application.Patients.Qarib.IClientQaribReservations, Patients.Qarib.ClientQaribCentralAbsent>();
        services.AddSingleton<Application.Patients.Qarib.IClientQaribReservationsTerminees, Patients.Qarib.ClientQaribCentralAbsent>();
        services.AddSingleton<Application.Patients.Qarib.IClientQaribRefus, Patients.Qarib.ClientQaribCentralAbsent>();
        // Registre des psychotropes renforcé (lot 8, script 117) ; répertoire national des ordonnances : adaptateur FACTICE
        services.AddScoped<Application.Psychotropes.IRegistreRenforceDepot, Psychotropes.RegistreRenforceSql>();
        services.AddScoped<Application.Psychotropes.IZonePsychotropesDepot, Psychotropes.RegistreRenforceSql>();
        services.AddSingleton<Application.Psychotropes.IRepertoireOrdonnancesConnecteur, Psychotropes.RepertoireOrdonnancesFactice>();
        services.AddSingleton<Application.Psychotropes.ICommissionPsychotropesConnecteur, Application.Psychotropes.CommissionPsychotropesFactice>();
        // Journal fiscal des ventes (lot 3, script 112) : lignes et clôtures en base, rapports scellés archivés sur le PC serveur
        services.AddScoped<Application.Fiscal.IJournalFiscalDepot, Fiscal.JournalFiscalSql>();
        services.AddSingleton<Application.Fiscal.IDocumentsFiscaux, DocumentsPdf>();
        services.AddSingleton<Application.Fiscal.IArchivesFiscales>(new Fiscal.ArchivesFiscalesLocales(
            Choisir(options.DossierArchivesFiscales, Path.Combine(racine, "archives-fiscales"))));
        // Restauration : scripts database/migration/officine/0xx livrés avec l'API (sous-dossier « database »)
        services.AddScoped<Application.SuperAdmin.IRestaurationBase>(sp => new Sauvegardes.RestaurationPostgres(
            options.ChaineConnexion, options.CheminPgDump, Path.Combine(AppContext.BaseDirectory, "database"), sp.GetRequiredService<NpgsqlDataSource>()));
        // Source sans verrou de lecture seule (revue) : un serveur écarté ou isolé continue ses sauvegardes et les note au journal ;
        // les écritures de l'utilisateur restent barrées en amont (barrage du serveur écarté)
        services.AddScoped<Application.Sauvegardes.ISauvegardesDepot>(_ => new Sauvegardes.SauvegardesSql(sourceEcart));
        services.AddScoped<Application.Sauvegardes.ICleSauvegardeDepot>(_ => new Sauvegardes.CleSauvegardeSql(sourceEcart));
        // PC de secours : réglages et état de la seconde copie hors de la base (C:\ProgramData\Tracodex\copie-secours.json)
        services.AddSingleton<Application.Sauvegardes.ICopieSecoursDepot>(new Sauvegardes.CopieSecoursFichier(
            Choisir(options.FichierCopieSecours, Path.Combine(racine, "copie-secours.json"))));
        services.AddSingleton<Application.Sauvegardes.IFichiersCopieSecours, Sauvegardes.FichiersCopieSecours>();
        services.AddScoped<Application.Sauvegardes.ITestRestauration>(sp => new Sauvegardes.RestaurationPostgres(
            options.ChaineConnexion, options.CheminPgDump, Path.Combine(AppContext.BaseDirectory, "database"), sp.GetRequiredService<NpgsqlDataSource>()));
        services.AddSingleton<Application.Ged.IGed, Ged.GedFichiers>();
        services.AddSingleton<Application.Sauvegardes.IStockageSauvegarde>(new Sauvegardes.StockagePgDump(options.ChaineConnexion, options.CheminPgDump));
        if (options.ModeDemo)
            services.AddSingleton<IChifaConnecteur, Demo.ChifaConnecteurDemo>();
        else
            services.AddSingleton<IChifaConnecteur>(sp => new ChifaFichiersConnecteur(
                options.DossierExportChifa,
                sp.GetRequiredService<ILogger<ChifaFichiersConnecteur>>(), options.DossierArchiveChifa));

        return services;
    }
}
