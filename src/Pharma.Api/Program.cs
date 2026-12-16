using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Pharma.Api.Endpoints;
using Pharma.Api.Securite;
using Pharma.Api.Taches;
using Pharma.Application;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Infrastructure;
using Pharma.Shared;

// Outils des scripts livrés en officine : Tracodex.Api.exe outil <commande> [--paramètre valeur…] (la logique des scripts est ici, pas dans le texte des .ps1)
if (Pharma.Outils.ProgrammeOutil.Concerne(args))
    return await OutilsLivraison.ExecuterAsync(args);

// Sauvegarde chiffrée à déchiffrer avant une restauration sans l'application (aucune base touchée ; script 251) :
// Tracodex.Api.exe --dechiffrer-sauvegarde <fichier ou dossier GED> --cle <fichier .porest> --sortie <dossier>
if (Pharma.Api.Securite.ConsoleDechiffrerSauvegarde.Concerne(args))
    return Pharma.Api.Securite.ConsoleDechiffrerSauvegarde.Executer(args);

Console.OutputEncoding = System.Text.Encoding.UTF8;
var builder = WebApplication.CreateBuilder(args);

// Livraison signée (lot S2, 2026-11-29) : fichier livré modifié, absent ou ajouté par rapport au manifeste signé par l'éditeur : refus de
// démarrer (message et journal). Sans effet hors d'une livraison fabriquée par scripts\mep\creer_livraison.ps1 ; avant toute autre commande.
var messagesLivraison = new List<ControleLivraisonDemarrage.MessageDemarrage>();   // revue n° 114 : journalisés après la construction de l'hôte
if (await ControleLivraisonDemarrage.ControlerAsync(typeof(Program).Assembly, AppContext.BaseDirectory, builder.Configuration,
        Pharma.Infrastructure.Systeme.DossiersDonnees.Racine(builder.Configuration["Donnees:Racine"]), messagesLivraison) is { } refusLivraison)
    return refusLivraison;

// Clé de ce serveur pour l'offre (point 5 du 2026-11-27) : Tracodex.Api.exe --creer-cle-serveur | --empreinte-serveur | --autoriser-cle-serveur <compte>
// | --retirer-cle-serveur <compte> (droits propres de la clé, 2026-11-29), avant tout le reste
// (ni base, ni clé des jetons, ni réseau : fonctionne aussi sur un 2e serveur en veille ou un PC de secours ; le serveur ne démarre pas)
if (ConsoleCleServeur.Concerne(args))
    return ConsoleCleServeur.Executer(args, Pharma.Infrastructure.Systeme.DossiersDonnees.Racine(builder.Configuration["Donnees:Racine"]));

// Racine des données du serveur (Donnees:Racine) : C:\ProgramData\Tracodex sous Windows sans réglage (C:\ProgramData\Tracodex s'il existe seul : NomsProduit),
// /var/lib/pharmaofficine ailleurs. Hors Windows, un chemin Windows réglé (ex. appsettings.json) est ignoré : défaut sous la racine.
var dossierPharma = Pharma.Infrastructure.Systeme.DossiersDonnees.Racine(builder.Configuration["Donnees:Racine"]);

// Secrets locaux : DPAPI machine sous Windows sans réglage (inchangé), DataProtection ailleurs (section « Protection »)
var protectionDonnees = ProtectionDataProtection.Choisir(builder.Configuration.GetSection("Protection").Get<Pharma.Infrastructure.Securite.ReglagesProtection>()
                                                         ?? new Pharma.Infrastructure.Securite.ReglagesProtection(), dossierPharma, OperatingSystem.IsWindows());
var secretsServeur = new Pharma.Infrastructure.Securite.SecretsServeurFichier(Pharma.Infrastructure.Securite.SecretsServeurFichier.Chemin(dossierPharma), protectionDonnees);
// Gestion des secrets du serveur : Tracodex.Api.exe --migrer-secrets | --definir-secret | --verifier-secrets, avant tout le reste (le serveur ne démarre pas)
if (ConsoleSecrets.Concerne(args))
    return ConsoleSecrets.Executer(args, secretsServeur, Console.In, Console.Out, Console.Error);
// Clé des jetons et chaîne de connexion : fichier protégé (secrets-serveur.dat) ; la variable d'environnement, si elle existe encore, l'emporte avec un avertissement
var avertissementsSecrets = SecretsServeur.Appliquer(builder.Configuration, secretsServeur);

// HTTPS sur le réseau de la pharmacie (postes et téléphones) : fichier écrit par scripts/certificat_https.ps1
builder.Configuration.AddJsonFile("appsettings.Https.json", optional: true, reloadOnChange: false);

// Clé de signature des jetons : la valeur d'exemple n'est tolérée que sur un poste de développement
JetonService.VerifierCle(builder.Configuration, builder.Environment.IsDevelopment());

// HTTP en clair sur le réseau refusé hors développement, sauf réglage AutoriserHttpReseau=true (docs/mise-en-production.md)
if (ReseauSecurise.RefusDemarrage(builder.Configuration, builder.Environment.IsDevelopment()) is { } refusHttp)
    throw new InvalidOperationException(refusHttp);

// Exécution en service Windows sur le PC serveur de l'officine (sans effet hors service Windows, donc hors Windows)
builder.Host.UseWindowsService(o => o.ServiceName = "Tracodex API");
// Une tâche de fond en échec n'arrête jamais toute l'API (revue : délai dépassé du serveur central) : l'erreur est journalisée par l'hôte
builder.Services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);

static string? Chemin(string? valeur) => Pharma.Infrastructure.Systeme.DossiersDonnees.CheminUtilisable(valeur);

// Journal du serveur en fichiers (un par jour, taille et durée de conservation réglables : section « Journaux »)
var optionsJournal = builder.Configuration.GetSection("Journaux").Get<Pharma.Shared.Journalisation.OptionsJournalFichier>()
                     ?? new Pharma.Shared.Journalisation.OptionsJournalFichier();
// Sans réglage : C:\Logs\Tracodex\Api sous Windows (dossier commun des journaux, 2026-11-28), sinon l'ancien dossier sous la racine
// des données, qui sert aussi de repli si le dossier commun ne peut pas être créé ou écrit.
// Les fichiers de décision de bascule (relus au démarrage) ne suivent pas les journaux : ils restent où ils étaient (dossierDecisions).
var ancienDossierJournal = Path.Combine(dossierPharma, "Journaux");
var dossierDecisions = ancienDossierJournal;
if (builder.Configuration["Journaux:Dossier"] is not { } reglageJournal || (reglageJournal.Length > 0 && Chemin(reglageJournal) is null))
    optionsJournal.Dossier = Pharma.Shared.Journalisation.DossiersJournaux.Choisir(
        Pharma.Shared.Journalisation.DossiersJournaux.Windows(Pharma.Shared.Journalisation.DossiersJournaux.Api), ancienDossierJournal);
else
{
    optionsJournal.Dossier = Pharma.Shared.NomsProduit.Resoudre(optionsJournal.Dossier);   // réglé avec le nom Tracodex : l'ancien dossier PharmaOfficine est gardé s'il existe seul
    dossierDecisions = optionsJournal.Dossier;   // dossier réglé par l'officine : inchangé, décisions de bascule comprises
}
// Revue n° 98 : seul le journal fichier masque les données personnelles ; les fournisseurs par défaut (journal Application de Windows ajouté
// par le service, console, débogage) sont retirés. La console reste en développement seulement (poste du développeur).
builder.Logging.ClearProviders();
if (builder.Environment.IsDevelopment()) builder.Logging.AddConsole();
// Fourni par le conteneur (et non par AddProvider) : l'hôte l'arrête par DisposeAsync, sans attente bloquante (convention du 2026-11-28)
builder.Services.AddSingleton<ILoggerProvider>(_ => new Pharma.Shared.Journalisation.JournalFichierProvider(optionsJournal));

// GED : un dossier du serveur pour tous les documents (réglage Ged:Dossier). Les ordonnances y vont par défaut, et celles de
// l'ancien dossier par défaut y sont déplacées au démarrage (sans rien écraser). Chifa : les fichiers sont lus dans le dossier
// d'export du logiciel de la CNAS (Chifa:DossierExport) et archivés dans GED\Chifa
var ged = new Pharma.Application.Ged.ReglagesGed(
    Chemin(builder.Configuration["Ged:Dossier"]) is { Length: > 0 } g ? g : Path.Combine(dossierPharma, "GED"),
    builder.Configuration.GetValue("Ged:RetentionSauvegardesJours", 7));
var dossierOrdonnances = Chemin(builder.Configuration["Ordonnances:Dossier"]) is { Length: > 0 } o ? o : ged.Dossier(Pharma.Application.Ged.TypesGed.Ordonnances);
var dossierChifa = Chemin(builder.Configuration["Chifa:DossierExport"]) is { Length: > 0 } c ? c : ged.Dossier(Pharma.Application.Ged.TypesGed.Chifa);
// 2e serveur (script 122) : rôle de la base de ce serveur, dossiers propres à ce serveur (Chifa, MDN : sa ligne de serveur_officine
// l'emporte sur appsettings), autre serveur de l'officine (SecondServeur:AutreServeur) pour ne jamais avoir deux API qui écrivent
var demarrage = await Pharma.Infrastructure.SecondServeur.DemarrageServeur.LireAsync(
    builder.Configuration.GetConnectionString("Pharmacie") ?? "", builder.Configuration["SecondServeur:AutreServeur"]);
dossierChifa = Pharma.Application.SecondServeur.DossiersServeur.Choisir(demarrage.DossierChifa, dossierChifa) ?? dossierChifa;
var ceServeur = new Pharma.Application.SecondServeur.CeServeur(Pharma.Infrastructure.SecondServeur.DemarrageServeur.NomCeServeur, dossierChifa,
    Pharma.Application.SecondServeur.DossiersServeur.Choisir(demarrage.DossierMdn, builder.Configuration["Mdn:Dossier"]),
    typeof(Program).Assembly.GetName().Version is { } va ? (va.Build > 0 ? $"{va.Major}.{va.Minor:00}.{va.Build}" : $"{va.Major}.{va.Minor:00}") : null);
builder.Services.AddSingleton(ceServeur);
// Bascule vague 2, lot V2-2 : signature entre serveurs (clé dérivée de InterServeurs:Cle, ou de Jwt:Cle tant qu'elle manque), contrôle de l'appelant, client signé, suivi de la clé des jetons.
// Sans 2e serveur déclaré (SecondServeur:AutreServeur) ou sans clé : mécanisme inactif (routes /api/inter-serveurs en 404, aucune sonde)
builder.Services.AddSingleton(new Pharma.Application.SecondServeur.ControleAppelantInterServeurs(builder.Configuration["SecondServeur:AutreServeur"]));
builder.Services.AddSingleton(new Pharma.Application.SecondServeur.SuiviCleJetons());
if (!string.IsNullOrWhiteSpace(builder.Configuration["Jwt:Cle"])
    && Pharma.Application.SecondServeur.SignatureInterServeurs.NomValide(ceServeur.Nom))
    builder.Services.AddSingleton(new Pharma.Application.SecondServeur.SignatureInterServeurs(
        builder.Configuration["Jwt:Cle"]!, ceServeur.Nom, Pharma.Api.Securite.ReglagesInterServeurs.Fenetre(builder.Configuration),
        cleInterServeurs: Pharma.Api.Securite.ReglagesInterServeurs.CleDediee(builder.Configuration)));
builder.Services.AddHttpClient(Pharma.Api.Securite.ClientInterServeurs.NomClient);
// Revue n° 112 : section « SecondServeur » liée une fois, injectée en IOptions (plus de chaîne magique relue au fonctionnement)
builder.Services.AddOptions<Pharma.Api.Securite.ReglagesSecondServeur>().Bind(builder.Configuration.GetSection(Pharma.Api.Securite.ReglagesSecondServeur.Section)).ValidateOnStart();
builder.Services.AddSingleton<Pharma.Api.Securite.IClientInterServeurs>(sp => new Pharma.Api.Securite.ClientInterServeurs(
    sp.GetRequiredService<IHttpClientFactory>(), sp.GetService<Pharma.Application.SecondServeur.SignatureInterServeurs>(),
    sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<Pharma.Api.Securite.ReglagesSecondServeur>>(), sp.GetRequiredService<ILogger<Pharma.Api.Securite.ClientInterServeurs>>()));
// Détection d'un serveur écarté en cours de marche (bascule du 2e serveur, lot 1) : relevés en lecture seule des deux bases
builder.Services.AddSingleton<Pharma.Application.SecondServeur.IReleveServeurs>(new Pharma.Infrastructure.SecondServeur.ReleveServeursSql(
    builder.Configuration.GetConnectionString("Pharmacie") ?? "", builder.Configuration["SecondServeur:AutreServeur"]));
// Avertissements GED d'avant la construction de l'hôte : journalisés ensuite par ILogger (revue : Console n'est captée nulle part en service)
var avertissementsGed = new List<(string Modele, object?[] Valeurs)>();
// Chaque dossier à part : un dossier réglé ailleurs et introuvable (ex. Chifa sur un disque absent) n'empêche pas les autres
foreach (var d in new[] { dossierOrdonnances, ged.Dossier(Pharma.Application.Ged.TypesGed.Chifa), ged.Dossier(Pharma.Application.Ged.TypesGed.Sauvegardes) })
    try { Directory.CreateDirectory(d); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { avertissementsGed.Add(("GED : dossier {Dossier} inaccessible ({Type})", [d, e.GetType().Name])); }
try
{
    var deplaces = Pharma.Infrastructure.Ged.GedFichiers.Deplacer(Path.Combine(dossierPharma, "Ordonnances"), dossierOrdonnances);
    if (deplaces > 0) avertissementsGed.Add(("GED : {Nombre} ordonnance(s) déplacée(s) dans {Dossier}", [deplaces, dossierOrdonnances]));
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    avertissementsGed.Add(("GED : ordonnances non déplacées dans {Dossier} ({Type})", [dossierOrdonnances, e.GetType().Name]));
}
builder.Services.AddSingleton(ged);

// Mode démonstration (Demo:Actif, faux par défaut ; docs/demo-cloud.md, étape 2) : n'est permis que sur une base portant le marqueur
// de démonstration, posé par le seul script d'init de la démo (contrôle après la composition, avant tout démarrage)
var demo = builder.Configuration.GetSection(Pharma.Api.Demo.ReglagesDemo.Section).Get<Pharma.Api.Demo.ReglagesDemo>() ?? new Pharma.Api.Demo.ReglagesDemo();
builder.Services.Configure<Pharma.Api.Demo.ReglagesDemo>(builder.Configuration.GetSection(Pharma.Api.Demo.ReglagesDemo.Section));
var marqueurDemo = await Pharma.Infrastructure.Demo.MarqueurDemo.LireAsync(builder.Configuration.GetConnectionString("Pharmacie") ?? "");

// Vague 2, lot V2-1 : 2e serveur déclaré + base en lecture seule => l'API démarre en VEILLE (aucune écriture, aucune tâche de fond, tout en 503
// « serveur_en_veille » sauf healthcheck / vigie / inter-serveurs). Sans 2e serveur déclaré : comportement inchangé (refus de démarrer).
var veille = Pharma.Application.SecondServeur.ModeVeille.AuDemarrage(
    Pharma.Application.SecondServeur.DeuxServeursDeclares.Est(builder.Configuration["SecondServeur:AutreServeur"]), demarrage.BaseEnRecovery, demo.Actif);
var etatVeille = new Pharma.Application.SecondServeur.VeilleServeur(veille);
builder.Services.AddSingleton<Pharma.Application.SecondServeur.IVeilleServeur>(etatVeille);

// Composition : cas d'usage, adaptateurs, services propres à l'hôte
builder.Services.AddApplication();
builder.Services.AddInfrastructure(new InfrastructureOptions(
    builder.Configuration.GetConnectionString("Pharmacie") ?? "",
    dossierChifa,
    dossierOrdonnances,
    builder.Configuration["Sauvegardes:PgDump"],
    ged.Dossier(Pharma.Application.Ged.TypesGed.Chifa),
    builder.Configuration["SuperAdmin:Fichier"],
    builder.Configuration["Integrite:FichierCle"],
    builder.Configuration["Synchronisation:Dossier"],
    dossierPharma,
    protectionDonnees,
    builder.Configuration["Fiscal:DossierArchives"],
    builder.Configuration["CopieSecours:Fichier"],
    // Démonstration : e-mails, SMS et export Chifa factices, filigrane « DÉMONSTRATION » sur les PDF
    demo.Actif,
    // Lot B Chifa : copie de STOCK.mdb (CHIFA-Officine) lue en lecture seule sur demande (vide : non réglée)
    Chemin(builder.Configuration["Chifa:CopieStock"]) is { Length: > 0 } cs ? cs : null));
// Vente ouverte avant la lecture seule (Q5, 2026-12-13) : jeton signé remis au premier calcul du panier, accepté 4 heures en lecture seule
builder.Services.AddSingleton<Pharma.Application.Offre.IProtectionJetons>(new Pharma.Api.Securite.ProtectionJetonsServeur(protectionDonnees));
builder.Services.AddScoped<Pharma.Application.Offre.JetonsVenteOuverte>();
builder.Services.AddSingleton<Pharma.Application.Offre.SuiviLectureSeule>();
builder.Services.Configure<Pharma.Api.Securite.ReglagesJwt>(builder.Configuration.GetSection("Jwt"));
builder.Services.AddSingleton<JetonService>();
builder.Services.AddSingleton<RevocationJetons>();
builder.Services.AddSingleton<IGenerateurJeton>(sp => sp.GetRequiredService<JetonService>());
// Liste des postes autorisés (script 167) : vérification des preuves (nonces en mémoire de ce serveur) et enrôlement par code
builder.Services.AddSingleton<Pharma.Api.Securite.VerificateurPreuvePoste>();
builder.Services.AddScoped<Pharma.Api.Securite.EnrolerPoste>();
// Connexion par code comptoir : droits limités au comptoir (enveloppe le service de droits)
builder.Services.AddHttpContextAccessor();
// Revue n° 52 : adresse du client pour compter la ressaisie du mot de passe comme la connexion
builder.Services.AddScoped<Pharma.Application.Securite.IAdresseClient, Pharma.Api.Securite.AdresseClientHttp>();
// Carnet des opérations (loi 25-11, script 252) : poste de l'employé inscrit au journal des actions
builder.Services.AddScoped<Pharma.Application.Commun.IPosteCourant, Pharma.Api.Securite.PosteCourantHttp>();
builder.Services.AddScoped<Pharma.Infrastructure.Securite.PermissionService>();
builder.Services.AddScoped<Pharma.Api.Securite.AutorisationParCode>();
builder.Services.AddScoped<IPermissionService, PermissionsComptoir>();
builder.Services.AddScoped(sp => new Pharma.Application.Securite.ListerValidateurs(
    sp.GetRequiredService<Pharma.Application.Securite.ICodesComptoir>(), sp.GetRequiredService<Pharma.Infrastructure.Securite.PermissionService>()));
// Synchronisation, lot S1 : mise en forme sync-v1 des lots (aucun envoi, aucune adresse de serveur central)
builder.Services.AddSingleton<Pharma.Application.Synchronisation.IFormatLotSync, Pharma.Api.Synchronisation.FormatLotSyncV1>();
// Synchronisation, lot S2 : envoi au serveur central (adresse réglée en base ; rien ne part tant que désactivée ou non activée)
builder.Services.AddSingleton<Pharma.Api.Synchronisation.ClientServeurCentralHttp>();
builder.Services.AddSingleton<Pharma.Application.Synchronisation.IClientServeurCentral>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
// Copie de la clé de restauration des sauvegardes au serveur central (script central 138), par le certificat de l'officine
builder.Services.AddScoped<Pharma.Application.Sauvegardes.ICopieCleCentral, Pharma.Application.Sauvegardes.CopieCleCentralSync>();
builder.Services.AddSingleton<Pharma.Application.Synchronisation.IClientChargementCentral>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
// Réseau d'officines (lot RS2) : même client, même certificat que la synchronisation
builder.Services.AddSingleton<Pharma.Application.Reseau.IClientReseau>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddSingleton<Pharma.Application.Reseau.IClientReseauZone>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddSingleton<Pharma.Application.Reseau.IClientReseauStockGroupe>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddSingleton<Pharma.Application.Reseau.IClientReseauCascade>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddSingleton<Pharma.Application.Reseau.IClientReseauPoste>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddSingleton<Pharma.Application.Synchronisation.IClientReferentiels>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
// Pharmacies de garde (lot RSG) : même client, même certificat
builder.Services.AddSingleton<Pharma.Application.Gardes.IClientGardes>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
// Service matériel, lot 5 (script central 108) : écran « Matériel et service » relu au central, même client, même certificat
builder.Services.AddSingleton<Pharma.Application.Materiel.IClientMaterielPoste>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
// Tracodex Qarib (lot V1, script 207) : état de publication et charte relus au central, même client, même certificat
builder.Services.AddSingleton<Pharma.Application.Vitrine.IClientVitrine>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
// Tracodex Qarib « ordonnance et réservation » (lot C5) : routes du poste du serveur central, même client, même certificat ; remplace le client « absent » de l'infrastructure
builder.Services.AddSingleton<Pharma.Application.Patients.Qarib.IClientQaribCentral>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddSingleton<Pharma.Application.Patients.Qarib.IClientQaribReservations>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddSingleton<Pharma.Application.Patients.Qarib.IClientQaribReservationsTerminees>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddSingleton<Pharma.Application.Patients.Qarib.IClientQaribRefus>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
// Lot 2c (script central 109) : demandes entre officines du groupe par le central, même client, même certificat
builder.Services.AddSingleton<Pharma.Application.Stock.IClientConfreresCentral>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
// Lot 6 H2-4 (script central 124) : règlements et échanges hors demande avec les officines légères reliées, même client, même certificat
builder.Services.AddSingleton<Pharma.Application.Stock.IClientLegeresCentral>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddSingleton<Pharma.Application.Stock.IClientRepriseLegere>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddSingleton<Pharma.Application.Stock.IClientInvitationLegere>(sp => sp.GetRequiredService<Pharma.Api.Synchronisation.ClientServeurCentralHttp>());
builder.Services.AddScoped<Pharma.Application.Synchronisation.ITelechargementReferentiel, Pharma.Api.Synchronisation.TelechargementReferentielHttp>();
if (veille)
{
    // Veille : la base est une copie en lecture seule ; seule tâche de fond = surveillance de la promotion (arrêt pour redémarrer en principal)
    builder.Services.AddHostedService<Pharma.Api.Taches.SurveillancePromotionVeille>();
}
else if (!demo.Actif)
{
    // Tâches qui sortent de l'officine ou touchent ses sauvegardes : jamais lancées en démonstration (docs/regles-metier.md)
    builder.Services.AddHostedService<Pharma.Api.Taches.EnvoiSynchronisation>();
    // Synchronisation, lot S3 : alertes au titulaire (retard, erreur persistante, certificat, quota) et purge de la file après accusé
    builder.Services.AddHostedService<Pharma.Api.Taches.SurveillanceSynchronisation>();
    builder.Services.AddHostedService<Pharma.Api.Taches.PurgeSynchronisation>();
    // Tracodex Qarib, statistiques : purge quotidienne du journal des événements (6 années civiles), indépendante de la tâche Qarib
    builder.Services.AddHostedService<Pharma.Api.Taches.PurgeStatistiquesQaribTache>();
    // Patients inactifs (script 248) : anonymisation quotidienne, sans effet tant que le titulaire ne l'a pas activée (désactivée par défaut)
    builder.Services.AddHostedService<Pharma.Api.Taches.AnonymisationPatientsTache>();
    // Lot RS3d : empreintes des référentiels géographiques envoyées au central une fois par jour (données publiques seulement)
    builder.Services.AddHostedService<Pharma.Api.Taches.EmpreintesReferentiels>();
    // Lot RSG : gardes du jour et gardes de l'officine relues au central (mémoire du poste), rappel de la veille par e-mail
    builder.Services.AddHostedService<Pharma.Api.Taches.ActualisationGardes>();
    // Tracodex Qarib (diffusion) : adresse officielle, QR des tickets et identifiant public relus au central et gardés (ticket et affiche sans attente)
    builder.Services.AddHostedService<Pharma.Api.Taches.ActualisationDiffusionVitrine>();
    // Tracodex Qarib, ordonnance et réservation (lot L1) : relève du central toutes les 15 s et entretien horaire, DÉSACTIVÉE par défaut (Qarib:Releve:Actif)
    if (Pharma.Api.Taches.ReleveQaribTache.Active(builder.Configuration)) builder.Services.AddHostedService<Pharma.Api.Taches.ReleveQaribTache>();
    if (Pharma.Api.Taches.RattrapageRetraitsQaribTache.Active(builder.Configuration)) builder.Services.AddHostedService<Pharma.Api.Taches.RattrapageRetraitsQaribTache>();
    // Lot 2c : relève des demandes entre officines du groupe toutes les 15 s (active par défaut, Confreres:Releve:Actif)
    if (Pharma.Api.Taches.ReleveConfreresTache.Active(builder.Configuration)) builder.Services.AddHostedService<Pharma.Api.Taches.ReleveConfreresTache>();
    // Réseaux d'officines (2026-11-30) : essai léger du central seulement après une recherche refusée pour indisponibilité, poste prévenu au retour
    builder.Services.AddHostedService<Pharma.Api.Taches.RetourReseauTache>();
    builder.Services.AddHostedService<Pharma.Api.Taches.RappelsSaisonsQuotidiens>();
    builder.Services.AddHostedService<EnvoiNotifications>();
    // Lot « export » (2026-12-13) : sonde des connexions à la base qui ne viennent pas de l'API (toutes les 5 secondes), alerte urgente au titulaire
    builder.Services.AddHostedService<Pharma.Api.Taches.SondeConnexionsBase>();
    // Revue n° 8 : alertes du sujet « second_serveur » envoyées même sur un serveur écarté (source sans verrou ; jamais suspendue)
    builder.Services.AddHostedService<Pharma.Api.Taches.EnvoiAlertesServeurEcarte>();
    builder.Services.AddHostedService<SauvegardesAutomatiques>();
    builder.Services.AddHostedService<SurveillanceSecondServeur>();
    builder.Services.AddHostedService<Pharma.Api.Securite.SurveillanceInterServeurs>();
    // Vague 2, V2-1b : règle de majorité Q32 côté serveur 1 (isolement et levée automatique) ; jamais suspendue par l'écart (elle lève l'isolement)
    builder.Services.AddHostedService<Pharma.Api.Taches.SurveillanceIsolementTache>();
    // Vague 2, V2-7 : alerte au titulaire quand l'attente de la réplication synchrone est abandonnée (au plus une par heure)
    builder.Services.AddHostedService<Pharma.Api.Taches.AlerteReplicationSynchrone>();
}
else
{
    // Démonstration : nomenclature nationale importée si la base n'en a pas (premier démarrage, remise à zéro)
    builder.Services.AddHostedService<Pharma.Api.Demo.ImportNomenclatureDemo>();
}
if (!veille)
{
    builder.Services.AddHostedService<AlertesQuotidiennes>();
    builder.Services.AddHostedService<SurveillancePeriodique>();
    builder.Services.AddHostedService<VerificationIntegriteNocturne>();
    // Carnet des opérations (loi 25-11, script 252) : chaînage différé du journal des actions chaque minute, vérification chaque nuit
    builder.Services.AddHostedService<Pharma.Api.Taches.ChainageCarnetTache>();
    builder.Services.AddHostedService<ScellementMensuelRegistre>();
    builder.Services.AddHostedService<ClotureFiscaleMensuelle>();
    builder.Services.AddHostedService<SerialisationHorsLigne>();
    // Flux des postes (2026-11-29) : guetteur des signaux, lecture seule (gardé sur un serveur écarté, absent en veille : flux refusé)
    builder.Services.AddHostedService<Pharma.Api.Taches.GuetteurSignauxTache>();
}
// Serveur écarté (lecture seule) : les tâches de fond qui écrivent sont arrêtées, relancées à la levée ; sauvegardes et surveillance du 2e serveur restent en marche
TacheSuspendueSiEcarte.Envelopper(builder.Services, typeof(Pharma.Api.Taches.EnvoiSynchronisation), typeof(Pharma.Api.Taches.SurveillanceSynchronisation),
    typeof(Pharma.Api.Taches.PurgeSynchronisation), typeof(EnvoiNotifications), typeof(AlertesQuotidiennes), typeof(SurveillancePeriodique),
    typeof(VerificationIntegriteNocturne), typeof(Pharma.Api.Taches.ChainageCarnetTache), typeof(ScellementMensuelRegistre), typeof(ClotureFiscaleMensuelle), typeof(SerialisationHorsLigne),
    // Revue : tâches qui appellent le central ou écrivent, suspendues elles aussi sur un serveur écarté (regles-metier « tâches de fond »)
    typeof(Pharma.Api.Taches.EmpreintesReferentiels), typeof(Pharma.Api.Taches.ActualisationGardes), typeof(Pharma.Api.Taches.RappelsSaisonsQuotidiens),
    typeof(Pharma.Api.Taches.PurgeStatistiquesQaribTache), typeof(Pharma.Api.Taches.SondeConnexionsBase), typeof(Pharma.Api.Taches.AnonymisationPatientsTache),
    // Relève Qarib : elle écrit (demandes reçues, filet des refus interrompus, stock mis de côté) et appelle le central
    typeof(Pharma.Api.Taches.ReleveQaribTache));
builder.Services.AddProblemDetails();
// Vigie du 2e serveur (V2-3) : rapports des postes, décision de promotion (verdict seulement). Mode veille = IVeilleServeur (lot V2-1)
builder.Services.AjouterVigieSecondServeur(builder.Configuration, dossierDecisions);
builder.Services.AddHostedService<Pharma.Api.Taches.VigieSecondServeurTache>();
// Relais du 2e serveur en veille vers le serveur 1 (V2-5) : enregistré seulement si deux serveurs sont déclarés et la clé des jetons présente
builder.Services.AjouterRelaisVeille(builder.Configuration);
// Limite de débit par adresse IP sur les routes de connexion (mots de passe, codes comptoir, super admin)
builder.Services.AjouterLimiteConnexions(builder.Configuration);

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = builder.Configuration["Jwt:Emetteur"],
            ValidAudience = builder.Configuration["Jwt:Emetteur"],
            IssuerSigningKey = JetonService.Cle(builder.Configuration),
            ClockSkew = TimeSpan.FromMinutes(1)
        };
        // Compte désactivé, mot de passe changé, code effacé ou base restaurée : connexion refusée à l'appel suivant
        o.Events = new JwtBearerEvents { OnTokenValidated = ValidationJeton.VerifierAsync };
    });
builder.Services.AddAuthorization();

var app = builder.Build();
// Ancien dossier PharmaOfficine gardé faute du nouveau (Tracodex), sans déplacement automatique : avertissement au journal, une fois par dossier et par lancement
// (deux copies de la résolution : celle du poste/journaux dans Pharma.Shared, celle des données dans Pharma.Infrastructure ; un message identique n'est écrit qu'une fois)
var avertissementsDossiers = new HashSet<string>();
void NoterDossierAncien(string message) { if (avertissementsDossiers.Add(message)) app.Logger.LogWarning("{Avertissement}", message); }
Pharma.Shared.NomsProduit.Vider(NoterDossierAncien);
Pharma.Infrastructure.Systeme.DossiersDonnees.ViderAvertissements(NoterDossierAncien);
// Poste de développement : les variables d'utilisateur (ConnectionStrings__Pharmacie…) sont la règle, sans avertissement
if (!builder.Environment.IsDevelopment())
    foreach (var avertissementSecret in avertissementsSecrets) app.Logger.LogWarning("{Avertissement}", avertissementSecret);
#pragma warning disable CA2254 // modèles constants, choisis ci-dessus
foreach (var (modele, valeurs) in avertissementsGed) app.Logger.LogWarning(modele, valeurs);
foreach (var m in messagesLivraison) app.Logger.Log(m.Niveau, m.Modele, m.Valeurs);
#pragma warning restore CA2254
if (JetonService.AvertissementCleExemple(builder.Configuration, builder.Environment.IsDevelopment()) is { } avertissementCle)
    app.Logger.LogWarning("{Avertissement}", avertissementCle);
// Transition (2026-11-29) : clé dédiée à la signature entre serveurs absente ou refusée ; l'avertissement ne contient aucune valeur
if (Pharma.Api.Securite.ReglagesInterServeurs.AvertissementCleDediee(builder.Configuration) is { } avertissementInterServeurs)
    app.Logger.LogWarning("{Avertissement}", avertissementInterServeurs);

// Démonstration sur une base sans marqueur (base réelle, ou marqueur illisible) : refus de démarrer, message clair.
// Base de démonstration sans Demo:Actif, hors développement : avertissement seulement (le démarrage reste permis).
if (Pharma.Application.Demo.ModeDemo.RefusDemarrage(demo.Actif, marqueurDemo) is { } refusDemo)
{
    app.Logger.LogCritical("{Refus}", refusDemo);
    Console.Error.WriteLine(refusDemo);
    return 3;
}
if (Pharma.Application.Demo.ModeDemo.AvertissementDemarrage(demo.Actif, marqueurDemo, app.Environment.IsDevelopment()) is { } avertissementDemo)
    app.Logger.LogWarning("{Avertissement}", avertissementDemo);
if (demo.Actif)
{
    app.Logger.LogWarning("Mode démonstration actif : données fictives ; SMS, e-mails, synchronisation, sauvegardes, super admin, 2e serveur, "
                          + "reprise ODBC et export Chifa coupés");
    // Le compte super admin ne se crée pas en démonstration (super admin coupé)
    if (args.Contains(ConsoleSuperAdmin.Argument) || ConsoleDebloquerSuperAdmin.Concerne(args) || ConsoleCleScellement.Concerne(args) || ConsoleLeverEcart.Concerne(args) || ConsoleAutoriserPoste.Concerne(args))
    {
        Console.Error.WriteLine(Pharma.Application.Demo.ModeDemo.Indisponible("commandes du super admin et de la clé de scellement"));
        return 3;
    }
}

// Création ou modification du compte super admin sur le PC serveur : Tracodex.Api.exe --super-admin (le serveur ne démarre pas)
if (args.Contains(ConsoleSuperAdmin.Argument))
    return await ConsoleSuperAdmin.ExecuterAsync(app.Services);

// Revue n° 51 : déblocage de la connexion du super admin sur le PC serveur : Tracodex.Api.exe --debloquer-super-admin (le serveur ne démarre pas)
if (ConsoleDebloquerSuperAdmin.Concerne(args))
    return ConsoleDebloquerSuperAdmin.Executer(app.Services);

// Clé de scellement sur le 2e serveur : Tracodex.Api.exe --importer-cle <fichier> | --empreinte-cle (le serveur ne démarre pas)
if (ConsoleCleScellement.Concerne(args))
    return ConsoleCleScellement.Executer(app.Services, args);

// Empreinte de la clé des jetons de ce PC (comparée à celle de l'autre serveur) : Tracodex.Api.exe --empreinte-jeton (le serveur ne démarre pas)
if (ConsoleEmpreinteJeton.Concerne(args))
    return ConsoleEmpreinteJeton.Executer(app.Configuration);

// Autorisation d'un poste au démarrage (aucun titulaire encore connecté sur un poste enrôlé) : Tracodex.Api.exe --autoriser-poste "<nom>" (le serveur ne démarre pas)
if (ConsoleAutoriserPoste.Concerne(args))
    return await ConsoleAutoriserPoste.ExecuterAsync(app.Services, args);

// Levée d'un faux positif « serveur écarté » : Tracodex.Api.exe --lever-ecart [--identifiant X] [--motif "texte"] (compte titulaire ; le serveur ne démarre pas)
if (ConsoleLeverEcart.Concerne(args))
    return await ConsoleLeverEcart.ExecuterAsync(app.Services, args);

// Routes signées entre serveurs (vague 2, lot V2-2) : avant le barrage (permises serveur écarté), sans jeton d'utilisateur
app.UseMiddleware<Pharma.Api.Securite.InterServeursMiddleware>();

// Serveur écarté (bascule du 2e serveur, lot 3) : l'écart gardé en base est relu (état collant, même si l'autre serveur ne répond plus) ;
// face à un autre serveur principal plus récent (Q8), ou à la même timeline (Q10), ce serveur démarre EN LECTURE SEULE au lieu d'être refusé.
// Le gardien s'abonne d'abord : tout passage à « écarté » verrouille les connexions de la base et écrit l'écart.
var gardienEcart = app.Services.GetRequiredService<Pharma.Application.SecondServeur.GardienServeurEcarte>();
gardienEcart.Demarrer();
var suiviEcart = app.Services.GetRequiredService<Pharma.Application.SecondServeur.SuiviServeurEcarte>();
if (!demo.Actif && !veille)   // veille : aucune lecture ni écriture de l'écart (relu au redémarrage en principal)
{
    await gardienEcart.ChargerAsync();
    if (gardienEcart.EcartIgnore is { } ignore)
        app.Logger.LogWarning("Une ligne active de serveur_ecarte (depuis {Depuis:u}) est ignorée : aucun 2e serveur déclaré (SecondServeur:AutreServeur), le serveur reste en écriture. Levez-la avec --lever-ecart", ignore.DepuisUtc);
    if (gardienEcart.EcartPerimeLeve is { } perime)
        app.Logger.LogWarning("Écart du {Depuis:u} (timeline {Timeline}) levé : écrit avant la promotion de cette base, il visait l'ancien serveur principal ; ce serveur reste en écriture", perime.DepuisUtc, perime.TimelineLocale);
    if (suiviEcart.Ecart is null && demarrage.AutreServeurPrincipal == true && demarrage.BaseEnRecovery == false)
    {
        using var porteeEcart = app.Services.CreateScope();
        if (await Pharma.Application.SecondServeur.DemarrageEcarte.AppliquerAsync(
                app.Services.GetRequiredService<Pharma.Application.SecondServeur.IReleveServeurs>(), suiviEcart,
                porteeEcart.ServiceProvider.GetRequiredService<Pharma.Application.Notifications.IAlertesTitulaire>(),
                app.Services.GetRequiredService<Pharma.Application.Commun.IHorloge>(), TimeSpan.FromSeconds(1),
                app.Services.GetRequiredService<Pharma.Application.Commun.ITraceErreurs>()) is { } ecartDemarrage)
            app.Logger.LogCritical("Ce serveur démarre en LECTURE SEULE : {Motif} (timeline {TimelineLocale} contre {TimelineRetenue})",
                ecartDemarrage.Indecis ? "deux bases en écriture avec la même timeline" : "un autre serveur est devenu principal", ecartDemarrage.TimelineLocale, ecartDemarrage.TimelineRetenue);
    }
}

// Jamais deux API qui écrivent : base en lecture seule (2e serveur en veille) ou autre serveur principal => refus, message clair
if (suiviEcart.Ecart is null && Pharma.Application.SecondServeur.ReplicationOfficine.RefusDemarrage(demarrage.BaseEnRecovery, demarrage.AutreServeurPrincipal,
        builder.Configuration["SecondServeur:AutreServeur"], demarrage.Timeline, demarrage.TimelineAutre, veillePermise: veille) is { } refusServeur)
{
    app.Logger.LogCritical("{Refus}", refusServeur);
    Console.Error.WriteLine(refusServeur);
    return 2;
}

// Promotion du 2e serveur : avant toute écriture (les tâches de fond ne démarrent qu'à app.Run), les compteurs sautent une réserve, une seule
// fois par timeline (tickets +100 000 ; factures, avoirs, bons de commande +1 000 ; script 164). Pourquoi au démarrage de l'API et non dans
// le script de bascule : l'API est le seul écrivain, démarre toujours après la promotion (quel que soit l'outil qui l'a faite) et le saut est
// ainsi garanti avant la première vente ; le script ne garantirait que les promotions qu'il a faites lui-même.
if (Pharma.Application.SecondServeur.SautCompteursBascule.Applicable(
        Pharma.Application.SecondServeur.DeuxServeursDeclares.Est(builder.Configuration["SecondServeur:AutreServeur"]), demo.Actif, demarrage.BaseEnRecovery))
{
    try
    {
        using var porteeSaut = app.Services.CreateScope();
        var saut = await porteeSaut.ServiceProvider.GetRequiredService<Pharma.Application.SecondServeur.ISautCompteursBascule>().AppliquerAsync();
        if (saut.SautFait)
            app.Logger.LogWarning("Promotion détectée (timeline {Timeline}) : {Compteurs} compteur(s) sauté(s) avant toute écriture", saut.Timeline, saut.CompteursSautes);
        else
            app.Logger.LogInformation("Saut des compteurs : rien à faire (timeline {Timeline})", saut.Timeline);
    }
    catch (Exception e) when (e is PostgresException or NpgsqlException or TimeoutException or System.Net.Sockets.SocketException)
    {
        var sqlState = (e as PostgresException)?.SqlState;
        if (Pharma.Application.SecondServeur.SautCompteursBascule.Decider(sqlState, e is not PostgresException) == Pharma.Application.SecondServeur.SuiteSautCompteurs.Refuser)
        {
            app.Logger.LogCritical(e, "Saut des compteurs à la promotion impossible : démarrage refusé (aucune écriture avec des compteurs non sautés)");
            Console.Error.WriteLine("Saut des compteurs à la promotion impossible : démarrage refusé. Voir le journal du serveur.");
            return 4;
        }
        app.Logger.LogWarning("Saut des compteurs non fait ({Etat}) : script 164 non passé, base en lecture seule ou injoignable", sqlState ?? "base injoignable");
    }
}

// Vague 2, lot V2-4 : au démarrage en principal, les décisions de promotion automatique (fichiers Journaux/bascule-*.json écrits AVANT la promotion, base alors
// en lecture seule) deviennent une ligne bascule_decision, une ligne du journal des actions et une alerte au titulaire, puis le fichier est renommé. Idempotent.
if (!veille && !demo.Actif && demarrage.BaseEnRecovery == false
    && Pharma.Application.SecondServeur.DeuxServeursDeclares.Est(builder.Configuration["SecondServeur:AutreServeur"]))
{
    try
    {
        using var porteeBascule = app.Services.CreateScope();
        var enregistrees = await porteeBascule.ServiceProvider.GetRequiredService<Pharma.Application.SecondServeur.EnregistrerDecisionsBascule>().ExecuterAsync();
        if (enregistrees > 0) app.Logger.LogWarning("Promotion automatique : {Nombre} décision(s) de bascule enregistrée(s), titulaire prévenu", enregistrees);
    }
    catch (Exception e) when (e is not OperationCanceledException)
    {
        app.Logger.LogError(e, "Décisions de bascule : enregistrement impossible (script 166 passé ? nouvel essai au prochain démarrage)");
    }
}

// Fuseau horaire : l'officine est en UTC+1 toute l'année (Africa/Algiers) ; la base est réglée par la migration 083
if (ReseauSecurise.AvertissementFuseau(TimeZoneInfo.Local, DateTime.UtcNow) is { } fuseau)
    app.Logger.LogWarning("{Avertissement}", fuseau);
// Base ouverte au réseau (listen_addresses, pg_hba.conf) : avertissement au journal et alerte de sécurité au titulaire, sans bloquer
// le démarrage (décision du 2026-12-15 : une base ouverte à 0.0.0.0/0 doit être signalée). Hors développement, démonstration et veille.
if (!app.Environment.IsDevelopment() && !demo.Actif && !veille
    && Pharma.Application.SecuriteBase.ExpositionBase.Avertissement(await Pharma.Infrastructure.SecuriteBase.ExpositionBaseSql.LireAsync(
        builder.Configuration.GetConnectionString("Pharmacie") ?? "")) is { } exposition)
{
    app.Logger.LogWarning("{Avertissement}", exposition);
    try
    {
        // Au plus une alerte par jour pour un même avertissement (relecture du 2026-12-16) : le journal garde le jour de l'envoi
        if (await Pharma.Infrastructure.SecuriteBase.ExpositionBaseSql.PremiereFoisAujourdhuiAsync(
                builder.Configuration.GetConnectionString("Pharmacie") ?? "", exposition))
        {
            using var porteeExposition = app.Services.CreateScope();
            await porteeExposition.ServiceProvider.GetRequiredService<Pharma.Application.Notifications.IAlertesTitulaire>().SecuriteAsync(exposition, false);
        }
    }
    catch (Exception e) when (e is not OperationCanceledException)
    {
        app.Logger.LogError(e, "Alerte « base ouverte au réseau » non envoyée au titulaire");
    }
}
app.Logger.LogInformation("Secrets locaux protégés par {Protection}",
    app.Services.GetRequiredService<Pharma.Infrastructure.Securite.IProtectionDonnees>().Description);

// Proxy inverse déclaré (ProxysConnus) : adresse et schéma du client relus dans X-Forwarded-For / X-Forwarded-Proto ; sinon rien
if (ProxysInverses.Options(app.Configuration) is { } proxys)
{
    app.UseForwardedHeaders(proxys);
    app.Logger.LogInformation("En-têtes de proxy acceptés de {Proxys}", string.Join(", ",
        proxys.KnownProxies.Select(p => p.ToString()).Concat(proxys.KnownIPNetworks.Select(r => r.ToString()))));
}

// En-têtes de sécurité (CSP, nosniff, Referrer-Policy) sur toutes les réponses, y compris la page mobile et les fichiers statiques
app.UtiliserEnTetesSecurite();

// Règles métier et refus de la base (déclencheurs) renvoyés au poste avec un message clair
app.UseExceptionHandler(erreur => erreur.Run(async ctx =>
{
    var ex = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    var (code, message) = ex switch
    {
        RegleMetierException r => (StatusCodes.Status422UnprocessableEntity, r.Message),
        Pharma.Application.Reglages.ReglageImposeException i => (StatusCodes.Status409Conflict, i.Message),
        Pharma.Application.Reglages.ModeleReglageChangeException c => (StatusCodes.Status409Conflict, c.Message),
        Pharma.Application.Commun.DroitRefuseException d => (StatusCodes.Status403Forbidden, d.Message),
        Pharma.Application.Offre.OptionNonIncluseException o => (StatusCodes.Status403Forbidden, o.Message),
        PostgresException { SqlState: "P0001" } p => (StatusCodes.Status422UnprocessableEntity, p.MessageText),
        PostgresException p when ErreursMetier.Traduire(p) is { } refus => refus,
        BadHttpRequestException b => (b.StatusCode, "Requête invalide : données mal formées."),
        _ => (StatusCodes.Status500InternalServerError, "Erreur interne : voir le journal du serveur.")
    };
    ctx.Response.StatusCode = code;
    await ctx.Response.WriteAsJsonAsync(new ErreurDto(message,
        ex is Pharma.Application.Reglages.ReglageImposeException ? Pharma.Application.Reglages.ReglageImposeException.Champ : (ex as RegleMetierException)?.Champ));
}));

// Requête mal formée (paramètre manquant ou illisible) : refus clair, noté comme simple information au journal du serveur,
// et non comme une panne (il ne remonte plus jusqu'au gestionnaire d'erreurs ci-dessus)
app.Use(async (ctx, suite) =>
{
    try { await suite(); }
    catch (BadHttpRequestException b) when (!ctx.Response.HasStarted)
    {
        var nom = System.Text.RegularExpressions.Regex.Match(b.Message, @"parameter ""(?:\S+ )?(\w+)""") is { Success: true } m ? m.Groups[1].Value : null;
        var message = nom is null ? "Requête invalide : données mal formées." : $"Requête invalide : le paramètre « {nom} » est manquant ou mal formé.";
        ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Pharma.Refus")
            .LogInformation("{Chemin} refusé (requête mal formée, paramètre {Parametre})", ctx.Request.Path, nom ?? "-");
        ctx.Response.StatusCode = b.StatusCode;
        await ctx.Response.WriteAsJsonAsync(new ErreurDto(message));
    }
});

// Relais du 2e serveur (V2-5, serveur 1) : adresse d'origine d'une requête relayée, reprise seulement si l'appel et la signature sont authentiques ;
// avant la redirection HTTPS et la limite de débit, qui voient ainsi l'adresse d'origine du poste
app.UseMiddleware<Pharma.Api.Securite.RelaisOrigineMiddleware>();

// HTTPS configuré : HSTS et redirection des requêtes HTTP du réseau (sauf HTTP gardé volontairement : AutoriserHttpReseau)
app.UtiliserHttps();
app.UseRateLimiter();

// Page du scanner mobile (wwwroot/mobile) : fichiers statiques, sans données
app.Use((ctx, suite) =>
{
    if (ctx.Request.Path.Value == "/mobile") { ctx.Response.Redirect("/mobile/"); return Task.CompletedTask; }
    return suite();
});
app.Use((ctx, suite) =>
{
    // Certificat de l'autorité : plus distribué par le réseau (clé USB), seulement au PC serveur
    if (ReseauSecurise.CertificatAutoriteRefuse(ctx.Request.Path, ctx.Connection.RemoteIpAddress, Pharma.Api.Securite.RelaisOrigineMiddleware.ViaRelais(ctx)))
    {
        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    }
    return suite();
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache"
});

// Restauration de la base en cours (super admin) : les postes sont mis en attente, seules les routes du super admin répondent
app.Use(async (ctx, suite) =>
{
    var chemin = ctx.Request.Path;
    if (chemin.StartsWithSegments("/api") && !chemin.StartsWithSegments("/api/super-admin") && !chemin.StartsWithSegments("/api/healthcheck")
        && !chemin.StartsWithSegments("/api/demo")
        && ctx.RequestServices.GetRequiredService<Pharma.Application.SuperAdmin.RestaurationsSuperAdmin>().BaseEnCours)
    {
        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await ctx.Response.WriteAsJsonAsync(new ErreurDto("Restauration de la base en cours par le super admin : patientez quelques minutes, puis reconnectez-vous."));
        return;
    }
    await suite();
});

// Serveur écarté (bascule du 2e serveur, lot 3) : toute requête refusée (503 « serveur_ecarte », adresse du serveur retenu), sauf /api/healthcheck
app.Use(BarrageServeurEcarte.Filtrer);
// API en veille (vague 2, V2-1) : 503 « serveur_en_veille » sauf healthcheck, vigie, inter-serveurs (et relais du lot V2-5 si branché)
app.Use(BarrageServeurVeille.Filtrer);

// Démonstration : fonctions coupées refusées (422 « Indisponible en démonstration : … »), avant toute authentification
if (demo.Actif) app.Use(Pharma.Api.Demo.FonctionsCoupeesDemo.FiltrerAsync);

// Liste des postes autorisés (script 167) : preuve de poste vérifiée avant l'authentification (poste prouvé, sinon refus : preuve toujours exigée, script 174)
app.UseMiddleware<Pharma.Api.Securite.PreuvePosteMiddleware>();
app.UseAuthentication();
// Présence des postes (V2-1b) : seule une requête authentifiée compte (healthcheck compris, le poste y joint son jeton) ; nom pris dans le claim « poste » du jeton
app.UseMiddleware<Pharma.Api.Securite.PresencePostesMiddleware>();
// Le poste est lié au jeton à la connexion : le claim « poste_id » doit être le poste prouvé par la signature de la requête (ControlePosteJeton, contrat des postes autorisés § 3)
app.Use((ctx, suite) => Pharma.Api.Securite.ControlePosteJeton.FiltrerAsync(ctx, suite));
// Code d'activation obligatoire (2026-12-12) : essai de 30 jours terminé sans code lié à ce serveur, écritures refusées hors liste fermée
app.Use(Pharma.Api.Securite.LectureSeuleOffre.FiltrerAsync);
app.UseAuthorization();
app.MapPharmaEndpoints();

app.Run();
// Veille arrêtée après une promotion : code dédié, le service Windows (redémarrage sur échec) relance l'API en principal
return etatVeille.RedemarrageDemande ? Pharma.Application.SecondServeur.ModeVeille.CodeSortieRedemarrage : 0;

public partial class Program;
