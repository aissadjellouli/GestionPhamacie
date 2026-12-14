using System.Diagnostics;
using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Pharma.Shared.Vitrine;
using Pharma.Vitrine.Api;
using Pharma.Vitrine.Donnees;
using Pharma.Vitrine.Ingestion;

namespace Pharma.Vitrine;

/// <summary>Options de construction (tests : horloge fixe, certificat TLS d'ingestion généré, dossier temporaire).</summary>
public sealed class OptionsConstruction
{
    public TimeProvider? Horloge { get; init; }
    public X509Certificate2? CertificatIngestion { get; init; }
}

/// <summary>
/// Service vitrine « Tracodex Qarib » (plan P0, lot S1). Deux ports dans un seul processus :
/// - port PUBLIC (HTTP, derrière le proxy inverse qui termine TLS) : API en lecture seule /api/v1/…, GET et HEAD seulement ;
/// - port d'INGESTION (HTTPS, certificat client du central épinglé, jamais routé par le proxy public) : POST /ingestion/v1/instantane,
///   GET /sante.
/// Chaque requête est rattachée à son port par la connexion (élément « vitrine.canal ») : une route d'un port n'existe pas sur l'autre.
/// </summary>
public static class ServeurVitrine
{
    internal const string CleCanal = "vitrine.canal";
    internal const string CanalIngestion = "ingestion";
    internal const string CanalPublic = "public";
    private const long CorpsPublicMax = 1024;
    /// <summary>Nom du service Windows (installé par scripts\mep\installer_vitrine_service.ps1).</summary>
    public const string NomService = "Tracodex Qarib";

    public static async Task<int> LancerAsync(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        // Service Windows (« Tracodex Qarib ») ou unité systemd : sans effet en console, en développement et dans les tests
        // (UseWindowsService n'agit que lancé par le gestionnaire de services Windows, UseSystemd que lancé par systemd).
        builder.Host.UseWindowsService(o => o.ServiceName = NomService);
        builder.Host.UseSystemd();
        var options = builder.Configuration.GetSection(OptionsVitrine.Section).Get<OptionsVitrine>() ?? new OptionsVitrine();
        var optionsJournal = Pharma.Shared.Journalisation.OptionsJournalFichier.Lire(cle => builder.Configuration["Journaux:" + cle], "vitrine-");
        builder.Services.AddSingleton<ILoggerProvider>(_ => new Pharma.Shared.Journalisation.JournalFichierProvider(optionsJournal));

        X509Certificate2? certificat = null;
        if (!string.IsNullOrWhiteSpace(options.Ingestion.CertificatServeur))
        {
            try
            {
                certificat = X509CertificateLoader.LoadPkcs12FromFile(Environment.ExpandEnvironmentVariables(options.Ingestion.CertificatServeur),
                    Environment.GetEnvironmentVariable(options.Ingestion.VariableMotDePasse));
            }
            catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Certificat d'ingestion illisible ({e.GetType().Name}) : vérifier Vitrine:Ingestion:CertificatServeur et la variable {options.Ingestion.VariableMotDePasse}.");
                return 1;
            }
        }

        WebApplication app;
        try { app = Construire(builder, options, new OptionsConstruction { CertificatIngestion = certificat }); }
        catch (OptionsInvalidesException e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
        await app.RunAsync();
        return 0;
    }

    /// <summary>Construit l'application (non démarrée) ; refuse des réglages hors bornes ou une clé publique invalide.</summary>
    public static WebApplication Construire(WebApplicationBuilder builder, OptionsVitrine options, OptionsConstruction construction)
    {
        var dev = builder.Environment.IsDevelopment();
        var refus = options.Controler(dev).ToList();
        var cles = new List<ClePubliqueVitrine>();
        foreach (var c in options.ClesPubliques)
        {
            try
            {
                var cle = ClePubliqueVitrine.Depuis(c.Cle, c.Role);
                if (!string.IsNullOrWhiteSpace(c.Id) && c.Id != cle.Id) refus.Add($"Vitrine:ClesPubliques : identifiant {c.Id} différent de celui calculé ({cle.Id}).");
                else cles.Add(cle);
            }
            catch (CryptographicException e) { refus.Add("Vitrine:ClesPubliques : " + e.Message); }
        }
        if (refus.Count > 0) throw new OptionsInvalidesException("Réglages de la vitrine refusés :\n" + string.Join('\n', refus));
        if (string.IsNullOrWhiteSpace(options.Dossier)) options.Dossier = Path.Combine(AppContext.BaseDirectory, "donnees-vitrine");
        options.Dossier = Environment.ExpandEnvironmentVariables(options.Dossier);

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = options.Ingestion.TailleCompresseeMaxOctets + 1;
            k.Limits.MaxRequestHeadersTotalSize = 16 * 1024;
            k.Limits.MaxRequestLineSize = 4 * 1024;
            k.Limits.MaxRequestHeaderCount = 50;
            k.Listen(IPAddress.Parse(options.Public.Adresse), options.Public.Port, l =>
            {
                l.Use(suite => ctx => { ctx.Items[CleCanal] = CanalPublic; return suite(ctx); });
                // Développement seulement (refusé ailleurs par Controler) : certificat de développement ASP.NET
                if (dev && options.Public.HttpsDeveloppement) l.UseHttps();
            });
            if (construction.CertificatIngestion is { } certificat)
                k.Listen(IPAddress.Parse(options.Ingestion.Adresse), options.Ingestion.Port, l =>
                {
                    l.Use(suite => ctx => { ctx.Items[CleCanal] = CanalIngestion; return suite(ctx); });
                    l.UseHttps(h =>
                    {
                        h.ServerCertificate = certificat;
                        h.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
                        // Certificat demandé à la poignée de main ; l'épinglage est contrôlé par l'application (401 « certificat » lisible)
                        h.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                        h.ClientCertificateValidation = (_, _, _) => true;
                        h.CheckCertificateRevocation = false;
                    });
                });
        });

        var horloge = construction.Horloge ?? TimeProvider.System;
        builder.Services.AddSingleton(horloge);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(options));
        builder.Services.AddSingleton<IReadOnlyList<ClePubliqueVitrine>>(cles);
        builder.Services.AddSingleton(new StockInstantanes(options.Dossier, options.Ingestion.InstantanesGardes));
        builder.Services.AddSingleton<EtatCourant>();
        builder.Services.AddSingleton<ServiceIngestion>();
        builder.Services.AddSingleton<ApiPublique>();
        builder.Services.AddSingleton(sp => new Limites(options.Limites, sp.GetRequiredService<ILogger<Limites>>()));
        builder.Services.AddSingleton(sp => new LimiteIngestion(options.Ingestion.EnvoisParMinute));
        builder.Services.AddRouting();
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            // Proxy de confiance seulement (aucun par défaut, pas même l'adresse locale)
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            o.ForwardLimit = 1;
            o.KnownProxies.Clear();
            o.KnownIPNetworks.Clear();
            foreach (var p in options.ProxysDeConfiance) o.KnownProxies.Add(IPAddress.Parse(p));
        });

        var app = builder.Build();
        var journal = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Pharma.Vitrine");
        app.Services.GetRequiredService<ServiceIngestion>().ChargerAuDemarrage();
        if (construction.CertificatIngestion is null)
            journal.LogWarning("Port d'ingestion fermé : aucun certificat TLS (Vitrine:Ingestion:CertificatServeur)");
        if (!options.Ouverte) journal.LogInformation("Vitrine FERMÉE au public (Vitrine:Ouverte = false)");

        // En-têtes de sécurité sur toutes les réponses, posés au démarrage de la réponse
        app.Use((ctx, suite) =>
        {
            // Réponse du service patient renvoyée en développement (PatientEssai = reel) : ses propres en-têtes et son cookie de session
            ctx.Response.OnStarting(() => { if (!ctx.Items.ContainsKey(CleRelaisPatient)) EnTetes.Poser(ctx.Response); return Task.CompletedTask; });
            return suite(ctx);
        });
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandler = ctx =>
            {
                var statut = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error is BadHttpRequestException b ? b.StatusCode : 500;
                return Problemes.EcrireAsync(ctx, statut, statut == 500 ? "erreur" : "parametres", null, null, options.Public.UrlPublique);
            },
        });
        if (options.ProxysDeConfiance.Count > 0) app.UseForwardedHeaders();

        // Journal d'accès applicatif : route, statut, durée, paramètres de lieu seulement ; jamais d'adresse IP
        app.Use(async (ctx, suite) =>
        {
            var debut = Stopwatch.GetTimestamp();
            await suite(ctx);
            var q = ctx.Request.Query;
            journal.LogInformation("{Methode} {Route} {Statut} {DureeMs} ms commune={Commune} wilaya={Wilaya} autour={Autour}",
                ctx.Request.Method, ctx.Request.Path.Value, ctx.Response.StatusCode, (int)Stopwatch.GetElapsedTime(debut).TotalMilliseconds,
                Court(q["commune"]), Court(q["wilaya"]), Court(q["autour"]));
        });

        // Développement seulement (Vitrine:PatientEssai = reel) : /api/patient/ part au service patient, comme derrière le serveur d'accès
        var relaisPatient = options.PatientEssai == "reel"
            ? new HttpClient(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false }) { BaseAddress = new Uri(options.PatientEssaiAdresse), Timeout = TimeSpan.FromSeconds(60) }
            : null;
        if (relaisPatient is not null) app.Lifetime.ApplicationStopped.Register(relaisPatient.Dispose);

        // Aiguillage par port
        app.Use((ctx, suite) =>
        {
            var canal = ctx.Features.Get<IConnectionItemsFeature>()?.Items.TryGetValue(CleCanal, out var c) == true ? c as string : null;
            if (canal != CanalIngestion && relaisPatient is not null && ctx.Request.Path.StartsWithSegments("/api/patient"))
                return RenvoyerAuServicePatient(ctx, relaisPatient);
            return canal == CanalIngestion ? Ingestion(ctx, app.Services, options) : Public(ctx, suite, app.Services, options);
        });
        // Fichiers statiques AVANT le routage : sinon la route de repli (404) capte « / » avant que index.html soit servi
        ServirApplication(app, options);
        app.UseRouting();
        ApiPublique.Mapper(app);
        app.MapFallback(ctx => Problemes.EcrireAsync(ctx, 404, "introuvable", null, null, options.Public.UrlPublique));
        return app;
    }

    /// <summary>
    /// Application patient « Tracodex Qarib » (lot P1) : fichiers statiques de wwwroot, port public seulement (le port d'ingestion ne
    /// passe jamais ici). Verrou : tant que Vitrine:Ouverte vaut false, rien n'est servi hors /api (503 service_ferme). Les pages, scripts
    /// et le manifeste se revalident à chaque ouverture (ETag) ; polices et icônes se gardent une semaine.
    /// </summary>
    private static void ServirApplication(WebApplication app, OptionsVitrine options)
    {
        app.Use((ctx, suite) =>
            options.Ouverte || ctx.Request.Path.StartsWithSegments(ApiPublique.Racine)
                ? suite(ctx)
                : Problemes.EcrireAsync(ctx, 503, "service_ferme", null, null, options.Public.UrlPublique));
        if (options.PatientEssai.Length > 0) ServirConfigEssai(app, simule: options.PatientEssai == "simule");
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = c =>
            {
                var statique = c.Context.Request.Path.StartsWithSegments("/polices") || c.Context.Request.Path.StartsWithSegments("/icones");
                c.Context.Response.Headers.CacheControl = statique ? "public, max-age=604800" : "no-cache";
            },
        });
    }

    /// <summary>
    /// Développement seulement (Vitrine:PatientEssai, refusé ailleurs par OptionsVitrine.Controler) : /js/config.js est servi avec
    /// « actif: true » ; « simule: true » (réponses de js/simule.js, rien n'est envoyé) ou « simule: false » (service patient réel) ;
    /// le fichier livré n'est pas modifié.
    /// </summary>
    private static void ServirConfigEssai(WebApplication app, bool simule)
    {
        var fichier = app.Environment.WebRootFileProvider.GetFileInfo("js/config.js");
        app.Use(async (ctx, suite) =>
        {
            if (!ctx.Request.Path.Equals("/js/config.js", StringComparison.OrdinalIgnoreCase) || !fichier.Exists) { await suite(ctx); return; }
            string texte;
            using (var lecteur = new StreamReader(fichier.CreateReadStream())) texte = await lecteur.ReadToEndAsync(ctx.RequestAborted);
            texte = System.Text.RegularExpressions.Regex.Replace(texte, @"PATIENT = Object\.freeze\(\{[^}]*\}\)",
                "PATIENT = Object.freeze({ actif: true, simule: " + (simule ? "true" : "false") + " })");
            ctx.Response.ContentType = "text/javascript; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            if (HttpMethods.IsHead(ctx.Request.Method)) return;
            await ctx.Response.WriteAsync(texte, ctx.RequestAborted);
        });
    }

    // En-têtes recopiés dans les deux sens (aucun en-tête de connexion ni d'adresse du client) ; X-Depot : secret du dépôt d'une première
    // demande (sous-lot 1f), exigé par la route des morceaux du service patient
    private static readonly string[] EnTetesDemande = ["Accept", "Accept-Language", "Cookie", "Origin", "Referer", "Sec-Fetch-Site", "Sec-Fetch-Mode", "User-Agent", "X-Depot"];
    private static readonly string[] EnTetesReponse = ["Set-Cookie", "Cache-Control", "Retry-After", "Location", "Content-Disposition", "Vary",
        "Content-Security-Policy", "X-Content-Type-Options", "Referrer-Policy", "X-Frame-Options", "Cross-Origin-Resource-Policy", "Permissions-Policy"];
    private const string CleRelaisPatient = "relais-patient-essai";

    /// <summary>Développement seulement (Vitrine:PatientEssai = reel) : renvoie la demande au service patient et recopie sa réponse.</summary>
    private static async Task RenvoyerAuServicePatient(HttpContext ctx, HttpClient service)
    {
        using var demande = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), ctx.Request.Path.Value + ctx.Request.QueryString.Value);
        foreach (var n in EnTetesDemande)
            if (ctx.Request.Headers.TryGetValue(n, out var v)) demande.Headers.TryAddWithoutValidation(n, v.ToArray());
        if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method))
        {
            demande.Content = new StreamContent(ctx.Request.Body);
            if (ctx.Request.ContentType is { } type) demande.Content.Headers.TryAddWithoutValidation("Content-Type", type);
        }
        HttpResponseMessage reponse;
        try { reponse = await service.SendAsync(demande, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted); }
        catch (HttpRequestException)
        {
            ctx.Response.StatusCode = 503;   // service patient arrêté : l'application affiche « Envoi d'ordonnance indisponible »
            return;
        }
        using (reponse)
        {
            ctx.Items[CleRelaisPatient] = true;
            ctx.Response.StatusCode = (int)reponse.StatusCode;
            foreach (var n in EnTetesReponse)
                if (reponse.Headers.TryGetValues(n, out var v) || reponse.Content.Headers.TryGetValues(n, out v)) ctx.Response.Headers[n] = v.ToArray();
            if (reponse.Content.Headers.ContentType is { } ct) ctx.Response.ContentType = ct.ToString();
            await reponse.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
        }
    }

    private static string? Court(Microsoft.Extensions.Primitives.StringValues v) => v.Count == 0 ? null : v[0] is { Length: <= 12 } s ? s : "(long)";

    /// <summary>Port public : corps borné, GET et HEAD seulement (405 sinon), limites sur /api, puis fichiers statiques et API.</summary>
    private static Task Public(HttpContext ctx, RequestDelegate suite, IServiceProvider services, OptionsVitrine options)
    {
        if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } taille)
            taille.MaxRequestBodySize = CorpsPublicMax;
        if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method))
        {
            ctx.Response.Headers.Allow = "GET, HEAD";
            return Problemes.EcrireAsync(ctx, 405, "methode", null, null, options.Public.UrlPublique);
        }
        if (ctx.Request.Path.StartsWithSegments("/ingestion") || ctx.Request.Path.StartsWithSegments("/sante"))
            return Problemes.EcrireAsync(ctx, 404, "introuvable", null, null, options.Public.UrlPublique);
        if (ctx.Request.Path.StartsWithSegments(ApiPublique.Racine))
        {
            if (services.GetRequiredService<Limites>().Acquerir(ctx.Request.Path.Value ?? "", ctx.Connection.RemoteIpAddress) is { } attente)
            {
                ctx.Response.Headers.RetryAfter = Limites.EnTeteRetryAfter(attente);
                return Problemes.EcrireAsync(ctx, 429, "trop_de_requetes", null, Problemes.Detail("attendre", Calculs.Textes.Fr), options.Public.UrlPublique);
            }
        }
        return suite(ctx);
    }

    /// <summary>Port d'ingestion : POST /ingestion/v1/instantane et GET /sante ; rien d'autre.</summary>
    private static async Task Ingestion(HttpContext ctx, IServiceProvider services, OptionsVitrine options)
    {
        var service = services.GetRequiredService<ServiceIngestion>();
        var chemin = ctx.Request.Path;
        if (chemin.Equals("/sante", StringComparison.OrdinalIgnoreCase))
        {
            if (!HttpMethods.IsGet(ctx.Request.Method)) { await Problemes.EcrireAsync(ctx, 405, "methode", null, null, ""); return; }
            if (!options.Ingestion.SanteSansCertificat && !service.CertificatAccepte(await CertificatAsync(ctx)))
            { await Problemes.EcrireAsync(ctx, 401, "certificat", "Certificat client", "Certificat client absent, expiré ou non reconnu.", ""); return; }
            await SanteAsync(ctx, services, options);
            return;
        }
        if (!chemin.Equals(SignatureInstantane.RouteIngestion, StringComparison.OrdinalIgnoreCase))
        { await Problemes.EcrireAsync(ctx, 404, "introuvable", null, null, ""); return; }
        if (!HttpMethods.IsPost(ctx.Request.Method)) { await Problemes.EcrireAsync(ctx, 405, "methode", null, null, ""); return; }
        if (!services.GetRequiredService<LimiteIngestion>().Accorder(out var attente))
        {
            ctx.Response.Headers.RetryAfter = Limites.EnTeteRetryAfter(attente);
            await Problemes.EcrireAsync(ctx, 429, "trop_de_requetes", null, null, "");
            return;
        }
        var h = ctx.Request.Headers;
        var resultat = await service.RecevoirAsync(new DemandeIngestion(await CertificatAsync(ctx), h.ContentEncoding.ToString(),
            h[SignatureInstantane.EnteteCle].ToString(), h[SignatureInstantane.EnteteSignature].ToString(), h[SignatureInstantane.EnteteNumero].ToString(),
            h[SignatureInstantane.EnteteIdempotence].ToString(), ctx.Request.ContentLength, ctx.Request.Body), ctx.RequestAborted);
        if (resultat.Succes)
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { resultat = resultat.Code, numero = resultat.Numero }, Problemes.Json), ctx.RequestAborted);
            return;
        }
        var extensions = resultat.Erreurs is { Count: > 0 } e ? new Dictionary<string, object?> { ["erreurs"] = e } : null;
        await Problemes.EcrireAsync(ctx, resultat.Statut, resultat.Code, TitreIngestion(resultat.Code), resultat.Detail, "", extensions);
    }

    private static async Task<X509Certificate2?> CertificatAsync(HttpContext ctx) =>
        ctx.Connection.ClientCertificate ?? (ctx.Request.IsHttps ? await ctx.Connection.GetClientCertificateAsync(ctx.RequestAborted) : null);

    private static string TitreIngestion(string code) => code switch
    {
        "certificat" => "Certificat client refusé",
        "signature" => "Signature refusée",
        "format" => "Format refusé",
        "numero_ancien" => "Numéro ancien",
        "trop_gros" => "Instantané trop volumineux",
        "contenu" => "Contenu refusé",
        "disque" => "Écriture impossible",
        _ => "Refus",
    };

    /// <summary>Supervision (plan P0 § 8.3) : état, numéro et âge de l'instantané ; jamais public.</summary>
    private static Task SanteAsync(HttpContext ctx, IServiceProvider services, OptionsVitrine options)
    {
        var index = services.GetRequiredService<EtatCourant>().Index;
        var maintenant = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var corps = new
        {
            etat = index is null ? "indisponible" : !options.Ouverte || index.Instantane.Etat == FormatVitrineV1.EtatFermee ? "fermee" : "ouverte",
            ouverteReglage = options.Ouverte,
            numero = index?.Numero,
            genereLe = index?.Instantane.GenereLe,
            ageSecondes = index is null ? (long?)null : (long)(maintenant - index.Instantane.GenereLe).TotalSeconds,
            alerte = index is null || maintenant - index.Instantane.GenereLe > TimeSpan.FromHours(2),
            officines = index?.Instantane.Officines.Count,
            gardes = index?.Instantane.Gardes.Count,
        };
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        return ctx.Response.WriteAsync(JsonSerializer.Serialize(corps, Problemes.Json), ctx.RequestAborted);
    }
}

/// <summary>Réglages refusés au démarrage.</summary>
public sealed class OptionsInvalidesException(string message) : Exception(message);

/// <summary>Limite des envois sur le port d'ingestion (le central envoie au plus toutes les 5 minutes, plus les nouveaux essais).</summary>
public sealed class LimiteIngestion(int parMinute) : IDisposable
{
    private readonly System.Threading.RateLimiting.FixedWindowRateLimiter limite = new(new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
    {
        PermitLimit = parMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true,
    });

    public bool Accorder(out int attente)
    {
        using var bail = limite.AttemptAcquire();
        attente = bail.IsAcquired ? 0 : bail.TryGetMetadata(System.Threading.RateLimiting.MetadataName.RetryAfter, out var t) ? Math.Max(1, (int)Math.Ceiling(t.TotalSeconds)) : 60;
        return bail.IsAcquired;
    }

    public void Dispose() => limite.Dispose();
}
