using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Npgsql;
using Pharma.Cloud.Api;
using Pharma.Cloud.Api.Reception;
using Pharma.Cloud.Api.Securite;
using Pharma.Shared;

// Serveur central de synchronisation (lot S2, docs/conception-synchronisation.md § 12) : HTTPS + certificat client (mTLS),
// jeton court ES256 lié au certificat, dépôt des lots sync-v1 par officine. Secrets : variables d'environnement seulement.
// Sans console (service Windows), l'encodage de la console ne peut pas être réglé : sans effet sur le service
try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch (IOException) { }
// Commandes d'administration : AVANT la création de l'hôte, donc jamais en service (UseWindowsService et UseSystemd plus bas)
if (ConsoleAdministration.Concerne(args)) return await ConsoleAdministration.ExecuterAsync(args);

var builder = WebApplication.CreateBuilder(args);
// Service Windows (« Tracodex Central », scripts\mep\installer_central_services.ps1 -Partie Api) ou unité systemd : sans effet en console et
// en développement (UseWindowsService n'agit que lancé par le gestionnaire de services Windows, UseSystemd que lancé par systemd)
builder.Host.UseWindowsService(o => o.ServiceName = NomService);
builder.Host.UseSystemd();
// Journal en fichiers (section « Journaux » du appsettings.json : dossier, taille maximale, durée de conservation, niveau)
// Fourni par le conteneur : l'hôte l'arrête par DisposeAsync, sans attente bloquante (convention du 2026-11-28)
var optionsJournalCentral = Pharma.Shared.Journalisation.OptionsJournalFichier.Lire(cle => builder.Configuration["Journaux:" + cle], "central-api-");
builder.Services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(_ => new Pharma.Shared.Journalisation.JournalFichierProvider(optionsJournalCentral));
var dossier = ConsoleAdministration.Dossier(args);
var motDePasse = ConsoleAdministration.MotDePasse();
var connexion = Pharma.Shared.NomsProduit.Variable("TRACODEX_CENTRAL_CONNEXION") is { Length: > 0 } cx ? cx
    : throw new InvalidOperationException("Variable TRACODEX_CENTRAL_CONNEXION absente (rôle pharma_cloud_api).");
var autorite = AutoriteCertification.Charger(dossier, motDePasse);
var certificatServeur = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(dossier, AutoriteCertification.FichierServeur), motDePasse);

builder.WebHost.ConfigureKestrel(k =>
{
    k.Limits.MaxRequestBodySize = ControleLot.TailleMax;
    var port = builder.Configuration.GetValue("Cloud:Port", 5090);
    var adresse = builder.Configuration["Cloud:Adresse"] is { Length: > 0 } a ? IPAddress.Parse(a) : IPAddress.Loopback;
    k.Listen(adresse, port, l => l.UseHttps(h =>
    {
        h.ServerCertificate = certificatServeur;
        h.ServerCertificateChain = [autorite.Racine];
        h.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
        // Certificat client permis (l'activation n'en a pas encore) ; vérifié ensuite contre l'autorité et la base à chaque appel
        h.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
        h.ClientCertificateValidation = (_, _, _) => true;
    }));
});

builder.Services.AddSingleton(autorite);
builder.Services.AddSingleton(new JetonsCentral(JetonsCentral.ChargerOuCreerCle(dossier, motDePasse)));
// Pool borné et attente d'une connexion libre (ConnexionsCentrales, « go pool central » du 2026-11-30)
builder.Services.AddSingleton(NpgsqlDataSource.Create(ConnexionsCentrales.Borner(connexion,
    builder.Configuration.GetValue("Cloud:ConnexionsMax", ConnexionsCentrales.MaxDefaut),
    builder.Configuration.GetValue("Cloud:AttenteConnexionSecondes", ConnexionsCentrales.AttenteDefautSecondes))));
builder.Services.AddSingleton<DepotCentral>();
// Entretien quotidien du journal des consultations du réseau (script central 069) : au démarrage puis toutes les 24 h, jamais bloquant
builder.Services.AddHostedService<Pharma.Cloud.Api.Reseau.EntretienJournalReseau>();
// Purge de conservation (script central 070) : lots bruts chaque jour, journaux chaînés en janvier, sous leurs verrous ; jamais bloquant
builder.Services.AddHostedService<Pharma.Cloud.Api.Conservation.PurgeConservation>();
// Publication Tracodex Qarib (lot C2) : INACTIVE sans Vitrine:Publication:Adresse ; cycle de 5 min, envoi si changement, battement de 60 min,
// purge quotidienne du journal des envois ; jamais bloquant (clé de signature : fichier chiffré hors dépôt, mot de passe du serveur central)
var optionsVitrine = builder.Configuration.GetSection(Pharma.Cloud.Api.Vitrine.OptionsPublicationVitrine.Section).Get<Pharma.Cloud.Api.Vitrine.OptionsPublicationVitrine>()
                     ?? new Pharma.Cloud.Api.Vitrine.OptionsPublicationVitrine();
// Signal en mémoire : un lot reçu qui touche les tables de la vitrine réveille la publication (recalcul sans attendre le cycle de 5 minutes)
builder.Services.AddSingleton<Pharma.Cloud.Api.Vitrine.SignalPublicationVitrine>();
builder.Services.AddHostedService(sp => new Pharma.Cloud.Api.Vitrine.PublicationVitrine(optionsVitrine,
    new Pharma.Cloud.Api.Vitrine.DepotVitrineSql(sp.GetRequiredService<NpgsqlDataSource>()),
    () => Pharma.Cloud.Api.Vitrine.ClientVitrine.Creer(optionsVitrine, Pharma.Shared.NomsProduit.Variable(optionsVitrine.VariableMotDePasseCertificat)),
    () => Pharma.Cloud.Api.Vitrine.CleSignatureVitrine.Charger(Pharma.Cloud.Api.Vitrine.CleSignatureVitrine.Dossier(optionsVitrine.DossierCles, dossier), motDePasse),
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<Pharma.Cloud.Api.Vitrine.PublicationVitrine>>(),
    sp.GetRequiredService<Pharma.Cloud.Api.Vitrine.SignalPublicationVitrine>(),
    // E-mail d'alerte de publication : compte SMTP du central (variables TRACODEX_CENTRAL_SMTP_*) ; sans lui, seule la tuile de l'éditeur alerte
    () => Pharma.Cloud.Api.Depart.ReglagesSmtpCentral.Lire(Environment.GetEnvironmentVariable).Reglages is { } smtp
        ? new Pharma.Cloud.Api.Depart.EnvoiCourrielSmtp(smtp) : null));
// Relais vers le service patient Tracodex Qarib « ordonnance et réservation » (lot C5) : INACTIF sans Patient:Relais:Adresse (aucun appel, aucune lecture de la base) ;
// relève toutes les 2 s, événements, annuaire des officines, minuteurs chaque minute et conservation chaque jour ; jamais bloquant. Clé de signature : fichier chiffré hors dépôt
// (--patient-cle generer), certificat client : PFX hors dépôt, mot de passe dans une variable d'environnement.
var optionsPatient = builder.Configuration.GetSection(Pharma.Cloud.Api.Patients.OptionsRelaisPatient.Section).Get<Pharma.Cloud.Api.Patients.OptionsRelaisPatient>()
                     ?? new Pharma.Cloud.Api.Patients.OptionsRelaisPatient();
builder.Services.AddSingleton(optionsPatient);
builder.Services.AddSingleton<Pharma.Cloud.Api.Patients.IDepotRelaisPatient>(sp => new Pharma.Cloud.Api.Patients.DepotRelaisPatientSql(sp.GetRequiredService<NpgsqlDataSource>()));
builder.Services.AddSingleton(sp => new Pharma.Cloud.Api.Patients.FournisseurRelaisPatient(optionsPatient, sp.GetRequiredService<Pharma.Cloud.Api.Patients.IDepotRelaisPatient>(),
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILoggerFactory>(), dossier, motDePasse));
builder.Services.AddHostedService(sp => new Pharma.Cloud.Api.Patients.MoteurRelaisPatient(optionsPatient, () => sp.GetRequiredService<Pharma.Cloud.Api.Patients.FournisseurRelaisPatient>().Obtenir(),
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<Pharma.Cloud.Api.Patients.MoteurRelaisPatient>>()));
builder.Services.AddHostedService(sp => new Pharma.Cloud.Api.Patients.MinuteursPatient(optionsPatient, sp.GetRequiredService<Pharma.Cloud.Api.Patients.IDepotRelaisPatient>(),
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<Pharma.Cloud.Api.Patients.MinuteursPatient>>()));
// Lot 6 H2-2 (script central 122) : courriels d'arrivée et de rappel des demandes reçues par une officine légère, chaque minute ; compte SMTP du
// central (variables TRACODEX_CENTRAL_SMTP_*), sinon rien n'est envoyé ; Confreres:AdressePortail (adresse publique du portail) ajoutée au texte
builder.Services.AddHostedService(sp => new Pharma.Cloud.Api.Confreres.ServiceAvisDemandesLegere(new Pharma.Cloud.Api.Confreres.AvisDemandesLegere(
    new Pharma.Cloud.Api.Confreres.DepotAvisLegereSql(sp.GetRequiredService<NpgsqlDataSource>()),
    () => Pharma.Cloud.Api.Depart.ReglagesSmtpCentral.Lire(Environment.GetEnvironmentVariable).Reglages is { } smtp
        ? new Pharma.Cloud.Api.Depart.EnvoiCourrielSmtp(smtp) : null,
    builder.Configuration["Confreres:AdressePortail"],
    sp.GetRequiredService<ILogger<Pharma.Cloud.Api.Confreres.ServiceAvisDemandesLegere>>())));
// Script central 133 (lot « export ») : courriel mensuel de rappel de la nomenclature nationale à l'éditeur, chaque heure ; compte SMTP du central
// (variables TRACODEX_CENTRAL_SMTP_*), sinon rien n'est envoyé (le bandeau de l'accueil de l'éditeur reste) ; Confreres:AdressePortail ajoutée au texte
builder.Services.AddHostedService(sp => new Pharma.Cloud.Api.Nomenclature.ServiceRappelNomenclature(new Pharma.Cloud.Api.Nomenclature.RappelNomenclature(
    new Pharma.Cloud.Api.Nomenclature.DepotRappelNomenclatureSql(sp.GetRequiredService<NpgsqlDataSource>()),
    () => Pharma.Cloud.Api.Depart.ReglagesSmtpCentral.Lire(Environment.GetEnvironmentVariable).Reglages is { } smtp
        ? new Pharma.Cloud.Api.Depart.EnvoiCourrielSmtp(smtp) : null,
    builder.Configuration["Confreres:AdressePortail"],
    sp.GetRequiredService<ILogger<Pharma.Cloud.Api.Nomenclature.RappelNomenclature>>())));
builder.Services.AddSingleton(sp => new SuiviChargementCentral(sp.GetRequiredService<DepotCentral>().ChargementEnCoursAsync, TimeProvider.System));
var lotsParMinute = builder.Configuration.GetValue("Cloud:LotsParMinute", 60);
var lotsParMinuteChargement = builder.Configuration.GetValue("Cloud:LotsParMinuteChargement", 600);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddProblemDetails();
var limiteAdresse = builder.Configuration.GetValue("Cloud:LimiteParAdresseMinute", LimitesCentrales.LimiteAdresseDefaut);
var limiteCertificat = builder.Configuration.GetValue("Cloud:LimiteParCertificatMinute", LimitesCentrales.LimiteCertificatDefaut);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Clé : certificat SEULEMENT s'il a été vérifié contre l'autorité (Cle), sinon adresse. Limite globale (« go limite proxy », 2026-11-30) :
    // par certificat vérifié, sinon par adresse ; derrière le proxy de l'hébergeur (adresse du proxy pour tous), les officines ne se bloquent
    // plus entre elles (LimitesCentrales).
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        LimitesCentrales.Globale(ctx.Items[CertificatVerifie] as X509Certificate2, ctx.Connection.RemoteIpAddress, limiteAdresse, limiteCertificat));
    o.AddPolicy("officine", ctx => RateLimitPartition.GetTokenBucketLimiter(Cle(ctx),
        _ => new TokenBucketRateLimiterOptions { TokenLimit = 30, TokensPerPeriod = 30, ReplenishmentPeriod = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
    // Dépôts : limite relevée pendant un chargement complet annoncé et non terminé (seau distinct, script 006)
    o.AddPolicy("lots", ctx =>
    {
        var (cle, limite) = SuiviChargementCentral.Politique(Cle(ctx), ctx.Items[ChargementEnCours] is true, lotsParMinute, lotsParMinuteChargement);
        return RateLimitPartition.GetTokenBucketLimiter(cle,
            _ => new TokenBucketRateLimiterOptions { TokenLimit = limite, TokensPerPeriod = limite, ReplenishmentPeriod = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true });
    });
    // Renouvellement : une fois par jour par (officine, serveur) = sujet imposé du certificat
    o.AddPolicy("renouvellement", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Items[CertificatVerifie] is X509Certificate2 c ? "sujet:" + c.Subject : "ip:" + ctx.Connection.RemoteIpAddress,
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 1, Window = TimeSpan.FromDays(1), QueueLimit = 0 }));
    o.AddPolicy("activation", ctx => RateLimitPartition.GetFixedWindowLimiter("ip:" + ctx.Connection.RemoteIpAddress,
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
});

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
// Base saturée (pool épuisé, délai dépassé, connexions refusées par PostgreSQL) : 503 avec Retry-After, jamais 500 (ConnexionsCentrales)
app.Use(async (ctx, suite) =>
{
    try { await suite(); }
    catch (Exception e) when (ConnexionsCentrales.Sature(e) && !ctx.Response.HasStarted)
    {
        app.Logger.LogWarning("Serveur central saturé sur {Chemin} : {Type} {Code}", ctx.Request.Path, e.GetType().Name, (e as PostgresException)?.SqlState);
        ctx.Response.Clear();
        ctx.Response.Headers.RetryAfter = ConnexionsCentrales.RetryAfterSecondes.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Results.Problem(ConnexionsCentrales.MessageSature, statusCode: StatusCodes.Status503ServiceUnavailable).ExecuteAsync(ctx);
    }
});
// Corps limité à quelques Kio hors dépôt de lots ; certificat client vérifié contre l'autorité AVANT la limite de débit
app.Use(async (ctx, suite) =>
{
    var chemin = ctx.Request.Path;
    // Même horloge que PointsEntree.CertificatAsync, qui réutilise ce résultat (chaîne X509 construite une seule fois par appel)
    var connu = false;
    if (ctx.Connection.ClientCertificate is { } c && autorite.ValiderClient(c, ctx.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow()))
    {
        connu = true;
        ctx.Items[CertificatVerifie] = c;
        if (chemin.StartsWithSegments("/api/v1/lots"))
            ctx.Items[ChargementEnCours] = await ctx.RequestServices.GetRequiredService<SuiviChargementCentral>().EnCoursAsync(AutoriteCertification.Empreinte(c), ctx.RequestAborted);
    }
    // Taille du corps (2026-11-29, demande du titulaire) : une taille élevée n'est accordée qu'à un APPELANT CONNU (certificat d'officine
    // délivré par l'autorité du central et valable ; révocation revérifiée ensuite par la route). Dépôt des lots : limite de Kestrel
    // (ControleLot.TailleMax) ; empreintes des référentiels (lot RS3d, ≈ 110 Ko pour les 1 541 communes) : ReferentielsPoste.OctetsMax.
    // Tout le reste, et tout appelant inconnu, même sur ces deux routes : 16 Kio (refus 413 avant toute lecture).
    // La règle est testée par son comportement (LimiteCorpsRequetesTests : hôte Kestrel réel, 413 pour un inconnu, 120 Ko acceptés pour un connu)
    LimiteCorpsRequetes.Appliquer(ctx, connu);
    await suite();
});
app.UseRateLimiter();
app.MapServeurCentral();
app.Logger.LogInformation("Serveur central prêt ; autorité {Empreinte}", autorite.EmpreinteRacine[..16]);
// Page d'état de DÉVELOPPEMENT (serveur séparé, http://127.0.0.1:5092) : seulement en Development avec Cloud:PageEtat=true et
// PHARMA_CLOUD_ETAT_CONNEXION (rôle pharma_cloud_etat). Sans effet sur ce serveur : refus ou échec journalisés, jamais bloquants.
var pageEtat = await Pharma.Cloud.Api.Etat.PageEtatCentral.DemarrerSiDemandeeAsync(builder.Environment.IsDevelopment(), builder.Configuration,
    Pharma.Shared.NomsProduit.Variable(Pharma.Cloud.Api.Etat.PageEtatCentral.VariableConnexion), app.Logger);
await app.RunAsync();
if (pageEtat is not null)
{
    await pageEtat.StopAsync();
    await pageEtat.DisposeAsync();
}
return 0;

public partial class Program
{
    /// <summary>Nom du service Windows de l'API centrale (installé par scripts\mep\installer_central_services.ps1 -Partie Api).</summary>
    public const string NomService = "Tracodex Central";
    internal const string CertificatVerifie = "certificat-verifie";
    internal const string ChargementEnCours = "chargement-en-cours";

    private static string Cle(HttpContext ctx) =>
        ctx.Items[CertificatVerifie] is X509Certificate2 c ? "cert:" + AutoriteCertification.Empreinte(c) : "ip:" + ctx.Connection.RemoteIpAddress;
}
