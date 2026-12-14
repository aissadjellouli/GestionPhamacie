using System.Diagnostics;
using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.HttpOverrides;
using Npgsql;
using Pharma.Patient.Api;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Ordonnances;
using Pharma.Patient.Relais;
using Pharma.Patient.Securite;
using Pharma.Shared.Patient;

namespace Pharma.Patient;

/// <summary>Options de construction (tests : horloge fixe, base et clés fournies, entretien arrêté).</summary>
public sealed class OptionsConstruction
{
    public TimeProvider? Horloge { get; init; }
    public NpgsqlDataSource? Source { get; init; }
    public CoffreCles? Coffre { get; init; }

    /// <summary>Certificat TLS du port de relais (essais : généré). Absent : le port de relais reste fermé.</summary>
    public X509Certificate2? CertificatRelais { get; init; }

    /// <summary>Vrai : la tâche d'entretien horaire n'est pas lancée (les tests appellent ServiceEntretien eux-mêmes).</summary>
    public bool SansEntretien { get; init; }
}

/// <summary>
/// Service patient « Tracodex Qarib » : un port PUBLIC (HTTP, derrière le proxy inverse qui termine TLS) et, depuis le lot Q2, un port
/// PRIVÉ de relais (HTTPS, certificat client du central épinglé, jamais routé par le proxy public). Ordre des protections du port public : en-têtes de sécurité, gestion des erreurs, adresse vue, journal d'accès
/// (sans adresse ni paramètre), verrou « Ouvert », limites, contrôle de l'origine des requêtes qui modifient, puis les routes.
/// </summary>
public static class ServeurPatient
{
    private const long CorpsMax = 4096;
    /// <summary>Nom du service Windows.</summary>
    public const string NomService = "Tracodex Qarib Patient";

    /// <summary>Variable de la chaîne de connexion, nommée comme PHARMA_CLOUD_CONNEXION du central (2026-12-05).</summary>
    public const string VariableConnexion = "PHARMA_QARIB_CONNEXION";

    /// <summary>
    /// Chaîne de connexion : variable PHARMA_QARIB_CONNEXION d'abord, sinon ConnectionStrings:Patient (variable ConnectionStrings__Patient,
    /// hébergeur et conteneurs). Jamais dans le dépôt.
    /// </summary>
    public static string? ChaineConnexion(IConfiguration configuration)
    {
        var variable = configuration[VariableConnexion];
        return string.IsNullOrWhiteSpace(variable) ? configuration.GetConnectionString("Patient") : variable;
    }

    public static async Task<int> LancerAsync(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Host.UseWindowsService(o => o.ServiceName = NomService);
        builder.Host.UseSystemd();
        var options = builder.Configuration.GetSection(OptionsPatient.Section).Get<OptionsPatient>() ?? new OptionsPatient();
        var optionsJournal = Pharma.Shared.Journalisation.OptionsJournalFichier.Lire(cle => builder.Configuration["Journaux:" + cle], "patient-");
        builder.Services.AddSingleton<ILoggerProvider>(_ => new Pharma.Shared.Journalisation.JournalFichierProvider(optionsJournal));

        CoffreCles coffre;
        NpgsqlDataSource source;
        try
        {
            coffre = CoffreCles.Depuis(Environment.GetEnvironmentVariable(options.Cles.VariableChiffrement), Environment.GetEnvironmentVariable(options.Cles.VariableEmpreinte));
            var connexion = ChaineConnexion(builder.Configuration);
            if (string.IsNullOrWhiteSpace(connexion)) throw new OptionsInvalidesException("Chaîne de connexion absente (variable PHARMA_QARIB_CONNEXION, ou ConnectionStrings:Patient / ConnectionStrings__Patient).");
            source = NpgsqlDataSource.Create(connexion);
        }
        catch (OptionsInvalidesException e)
        {
            Console.Error.WriteLine($"Réglages du service patient refusés : {e.Message} (clés : variables {options.Cles.VariableChiffrement} et {options.Cles.VariableEmpreinte}).");
            return 1;
        }

        X509Certificate2? certificatRelais = null;
        if (!string.IsNullOrWhiteSpace(options.Relais.CertificatServeur))
        {
            try
            {
                certificatRelais = X509CertificateLoader.LoadPkcs12FromFile(Environment.ExpandEnvironmentVariables(options.Relais.CertificatServeur),
                    Environment.GetEnvironmentVariable(options.Relais.VariableMotDePasse));
            }
            catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Certificat du relais illisible ({e.GetType().Name}) : vérifier Patient:Relais:CertificatServeur et la variable {options.Relais.VariableMotDePasse}.");
                return 1;
            }
        }

        WebApplication app;
        try { app = Construire(builder, options, new OptionsConstruction { Coffre = coffre, Source = source, CertificatRelais = certificatRelais }); }
        catch (OptionsInvalidesException e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
        await app.RunAsync();
        return 0;
    }

    /// <summary>Construit l'application (non démarrée) ; refuse des réglages hors bornes.</summary>
    public static WebApplication Construire(WebApplicationBuilder builder, OptionsPatient options, OptionsConstruction construction)
    {
        var refus = options.Controler().ToList();
        refus.AddRange(options.ControlerProxy(builder.Environment.IsDevelopment()));
        if (construction.Coffre is null || construction.Source is null) refus.Add("Clés et base de données obligatoires.");
        var clesRelais = new List<ClePubliqueRelais>();
        foreach (var c in options.Relais.ClesPubliques)
        {
            try
            {
                var cle = ClePubliqueRelais.Depuis(c.Cle, c.Role);
                if (!string.IsNullOrWhiteSpace(c.Id) && c.Id != cle.Id) refus.Add($"Patient:Relais:ClesPubliques : identifiant {c.Id} différent de celui calculé ({cle.Id}).");
                else clesRelais.Add(cle);
            }
            catch (CryptographicException e) { refus.Add("Patient:Relais:ClesPubliques : " + e.Message); }
        }
        if (refus.Count > 0) throw new OptionsInvalidesException("Réglages du service patient refusés :\n" + string.Join('\n', refus));

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = CorpsMax;
            k.Limits.MaxRequestHeadersTotalSize = 16 * 1024;
            k.Limits.MaxRequestLineSize = 4 * 1024;
            k.Limits.MaxRequestHeaderCount = 50;
            k.Listen(IPAddress.Parse(options.Public.Adresse), options.Public.Port, l =>
                l.Use(suite => ctx => { ctx.Items[ApiRelais.CleCanal] = ApiRelais.CanalPublic; return suite(ctx); }));
            if (construction.CertificatRelais is { } certificat)
                k.Listen(IPAddress.Parse(options.Relais.Adresse), options.Relais.Port, l =>
                {
                    l.Use(suite => ctx => { ctx.Items[ApiRelais.CleCanal] = ApiRelais.CanalRelais; return suite(ctx); });
                    l.UseHttps(h =>
                    {
                        h.ServerCertificate = certificat;
                        h.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
                        // Certificat demandé à la poignée de main ; l'épinglage est contrôlé par l'application (401 « certificat » lisible)
                        h.ClientCertificateMode = Microsoft.AspNetCore.Server.Kestrel.Https.ClientCertificateMode.AllowCertificate;
                        h.ClientCertificateValidation = (_, _, _) => true;
                        h.CheckCertificateRevocation = false;
                    });
                });
        });

        builder.Services.AddSingleton(construction.Horloge ?? TimeProvider.System);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(construction.Coffre!);
        builder.Services.AddSingleton(construction.Source!);
        builder.Services.AddSingleton<DepotPatient>();
        builder.Services.AddSingleton<ServiceComptes>();
        builder.Services.AddSingleton<ServiceSessions>();
        builder.Services.AddSingleton<ServiceConsentements>();
        builder.Services.AddSingleton<ServiceSanctions>();
        builder.Services.AddSingleton<ServiceEntretien>();
        builder.Services.AddSingleton<DepotOrdonnances>();
        builder.Services.AddSingleton<ServiceOrdonnances>();
        builder.Services.AddSingleton<ServiceRecours>();
        builder.Services.AddSingleton<Pharma.Patient.Demandes.DepotDemandes>();
        builder.Services.AddSingleton<Pharma.Patient.Demandes.ServiceDemandes>();
        builder.Services.AddSingleton<IReadOnlyList<ClePubliqueRelais>>(clesRelais);
        builder.Services.AddSingleton<ServiceRelais>();
        builder.Services.AddSingleton(new LimiteRelais(options.Relais.AppelsParMinute));
        builder.Services.AddSingleton(new LimitesPatient(options.Limites, options.Ordonnances.MorceauxParMinute, options.Demandes));
        builder.Services.AddHostedService<Comptes.EnregistrementTextesConsentement>();   // avant tout le reste : un texte changé sans nouvelle version arrête le démarrage
        if (!construction.SansEntretien) builder.Services.AddHostedService<EntretienPatient>();
        builder.Services.AddRouting();
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            // Proxy de confiance seulement (aucun par défaut, pas même l'adresse locale)
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = 1;
            o.KnownProxies.Clear();
            o.KnownIPNetworks.Clear();
            foreach (var p in options.ProxysDeConfiance) o.KnownProxies.Add(IPAddress.Parse(p));
        });

        var app = builder.Build();
        var journal = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Pharma.Patient");
        if (!options.Ouvert) journal.LogInformation("Service patient FERMÉ au public (Patient:Ouvert = false)");
        if (construction.CertificatRelais is null) journal.LogWarning("Port de relais fermé : aucun certificat TLS (Patient:Relais:CertificatServeur)");

        // En-têtes de sécurité sur toutes les réponses, posés au démarrage de la réponse
        app.Use((ctx, suite) =>
        {
            ctx.Response.OnStarting(() => { EnTetes.Poser(ctx.Response); return Task.CompletedTask; });
            return suite(ctx);
        });
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandler = ctx =>
            {
                var erreur = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
                var statut = erreur is BadHttpRequestException b ? b.StatusCode : 500;
                if (statut == 500) journal.LogError("Erreur interne {Type}", erreur?.GetType().Name);   // jamais le message : il pourrait citer une valeur saisie
                return Problemes.EcrireAsync(ctx, statut, statut switch { 415 => "media", 413 => "trop_gros", 500 => "erreur", _ => "parametres" }, options.Public.UrlPublique);
            },
        });
        if (options.ProxysDeConfiance.Count > 0) app.UseForwardedHeaders();

        // Journal d'accès : méthode, route, statut, durée ; jamais d'adresse, de paramètre, de cookie ni de corps
        app.Use(async (ctx, suite) =>
        {
            var debut = Stopwatch.GetTimestamp();
            await suite(ctx);
            journal.LogInformation("{Methode} {Route} {Statut} {DureeMs} ms", ctx.Request.Method, ctx.Request.Path.Value, ctx.Response.StatusCode, (int)Stopwatch.GetElapsedTime(debut).TotalMilliseconds);
        });

        // Aiguillage par port : le port de relais ne sert que le contrat du relais (corps borné), jamais les routes publiques
        app.Use(async (ctx, suite) =>
        {
            if (!ApiRelais.EstCanalRelais(ctx)) { await suite(ctx); return; }
            if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } taille)
                taille.MaxRequestBodySize = options.Relais.CorpsMaxOctets + 1;
            await ApiRelais.TraiterAsync(ctx, app.Services, options);
        });

        app.Use(async (ctx, suite) =>
        {
            // /sante : état du service et de la base, sans donnée
            if (ctx.Request.Path.Equals("/sante", StringComparison.OrdinalIgnoreCase))
            {
                var ok = false;
                try { ok = await ctx.RequestServices.GetRequiredService<DepotPatient>().RepondAsync(ctx.RequestAborted); }
                catch (NpgsqlException) { /* base injoignable : 503 ci-dessous */ }
                if (!ok) { await Problemes.EcrireAsync(ctx, 503, "service_ferme", options.Public.UrlPublique); return; }
                ctx.Response.ContentType = "application/json; charset=utf-8";
                await ctx.Response.WriteAsync("{\"etat\":\"ok\"}", ctx.RequestAborted);
                return;
            }
            if (!ctx.Request.Path.StartsWithSegments(ApiPatient.Racine))
            {
                await Problemes.EcrireAsync(ctx, 404, "introuvable", options.Public.UrlPublique);
                return;
            }
            if (!options.Ouvert)
            {
                await Problemes.EcrireAsync(ctx, 503, "service_ferme", options.Public.UrlPublique);
                return;
            }
            // Premières demandes de la version légère : verrou PROPRE, fermé par défaut (décision du titulaire, 2026-12-10)
            if (!options.Demandes.Ouvertes && ApiDemandes.EstRouteDemande(ctx.Request.Path.Value))
            {
                await Problemes.EcrireAsync(ctx, 503, "service_ferme", options.Public.UrlPublique);
                return;
            }
            var limites = ctx.RequestServices.GetRequiredService<LimitesPatient>();
            if (limites.Acquerir(ctx.Request.Method, ctx.Request.Path.Value ?? "", ctx.Connection.RemoteIpAddress) is { } attente)
            {
                ctx.Response.Headers.RetryAfter = LimitesPatient.EnTeteRetryAfter(attente);
                await Problemes.EcrireAsync(ctx, 429, "trop_de_requetes", options.Public.UrlPublique);
                return;
            }
            // Cookie SameSite=Strict + contrôle de l'origine : une requête qui modifie ne vient que de notre propre site
            if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !OrigineAcceptee(ctx, options))
            {
                await Problemes.EcrireAsync(ctx, 403, "origine_refusee", options.Public.UrlPublique);
                return;
            }
            // Corps accepté en JSON seulement (sinon le routage répondrait 404 : la route exige application/json)
            var corpsPresent = HttpMethods.IsPost(ctx.Request.Method) && (ctx.Request.ContentLength > 0 || ctx.Request.Headers.ContainsKey("Transfer-Encoding"));
            // Seule la route des morceaux reçoit des octets (enveloppe chiffrée) ; toutes les autres : JSON
            var typeAttendu = ApiOrdonnances.EstRouteMorceau(ctx.Request.Path.Value) || ApiDemandes.EstRouteMorceau(ctx.Request.Path.Value) ? ctx.Request.ContentType?.StartsWith("application/octet-stream", StringComparison.OrdinalIgnoreCase) == true : ctx.Request.HasJsonContentType();
            if (corpsPresent && !typeAttendu)
            {
                await Problemes.EcrireAsync(ctx, 415, "media", options.Public.UrlPublique);
                return;
            }
            await suite(ctx);
        });

        app.UseRouting();
        ApiPatient.Mapper(app);
        app.MapFallback(ctx => Problemes.EcrireAsync(ctx, 404, "introuvable", options.Public.UrlPublique));
        return app;
    }

    /// <summary>Sans en-tête Origin (client hors navigateur) : accepté ; sinon il doit être l'hôte de la requête ou une origine autorisée.</summary>
    internal static bool OrigineAcceptee(HttpContext ctx, OptionsPatient options)
    {
        var origine = ctx.Request.Headers.Origin.ToString();
        if (origine.Length == 0) return true;
        if (origine.Equals($"{ctx.Request.Scheme}://{ctx.Request.Host}", StringComparison.OrdinalIgnoreCase)) return true;
        return options.OriginesAutorisees.Any(o => o.TrimEnd('/').Equals(origine, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Entretien horaire : effacements périodiques (voir ServiceEntretien). Une erreur est journalisée (type seulement) et l'entretien reprend à l'heure suivante.</summary>
public sealed class EntretienPatient(ServiceEntretien entretien, ILogger<EntretienPatient> journal) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken arret)
    {
        using var minuteur = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try { await entretien.ExecuterAsync(arret); }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
            {
                journal.LogError("Entretien en échec : {Type}", e.GetType().Name);
            }
        }
        while (await minuteur.WaitForNextTickAsync(arret).ConfigureAwait(false));
    }
}
