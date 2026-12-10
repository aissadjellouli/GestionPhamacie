using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http.Features;
using Npgsql;
using Pharma.Patient.Api;
using Pharma.Patient.Donnees;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Relais;

/// <summary>
/// Port PRIVÉ du relais : seulement les routes du contrat « qarib-relais-v1 » (voir Pharma.Shared/Patient/RelaisPatientV1.cs), rien du port
/// public. Appelé par le central seulement : certificat client épinglé et signature (voir ServiceRelais). Erreurs en ProblemDetails.
/// </summary>
public static partial class ApiRelais
{
    /// <summary>Clé de la connexion qui marque le canal du port (posée par Kestrel à l'écoute).</summary>
    public const string CleCanal = "qarib.canal";
    public const string CanalRelais = "relais";
    public const string CanalPublic = "public";

    [GeneratedRegex("^/relais/v1/enveloppes/(?<id>[0-9a-fA-F-]{36})/(?<ordre>[1-3])/(?<n>[0-9]{1,3})$")]
    private static partial Regex RouteEnveloppe();

    [GeneratedRegex("^/relais/v1/demandes/(?<id>[0-9a-fA-F-]{36})/(?<n>[0-9]{1,2})$")]
    private static partial Regex RouteDemande();

    /// <summary>Traite un appel arrivé sur le port de relais (toute autre route : 404).</summary>
    public static async Task TraiterAsync(HttpContext ctx, IServiceProvider services, OptionsPatient options)
    {
        var service = services.GetRequiredService<ServiceRelais>();
        var chemin = ctx.Request.Path.Value ?? "";
        var urlPublique = options.Public.UrlPublique;
        var methode = ctx.Request.Method;

        if (chemin.Equals(SignatureRelais.RouteSante, StringComparison.OrdinalIgnoreCase))
        {
            if (!HttpMethods.IsGet(methode)) { await Problemes.EcrireAsync(ctx, 405, "methode", urlPublique); return; }
            if (!options.Relais.SanteSansCertificat && !service.CertificatAccepte(await CertificatAsync(ctx)))
            { await Problemes.EcrireAsync(ctx, 401, "certificat", urlPublique); return; }
            var ok = false;
            try { ok = await services.GetRequiredService<DepotPatient>().RepondAsync(ctx.RequestAborted); }
            catch (NpgsqlException) { /* base injoignable : 503 ci-dessous */ }
            if (!ok) { await Problemes.EcrireAsync(ctx, 503, "service_ferme", urlPublique); return; }
            await EcrireAsync(ctx, 200, "application/json; charset=utf-8", System.Text.Encoding.UTF8.GetBytes("{\"etat\":\"ok\",\"format\":\"" + SignatureRelais.Format + "\"}"));
            return;
        }

        var enveloppe = RouteEnveloppe().Match(chemin);
        var canal = chemin.Equals(SignatureRelais.RouteReleve, StringComparison.OrdinalIgnoreCase) ? SignatureRelais.CanalReleve
            : chemin.Equals(SignatureRelais.RouteEvenements, StringComparison.OrdinalIgnoreCase) ? SignatureRelais.CanalEvenements : null;
        var demande = RouteDemande().Match(chemin);
        if (canal is null && !enveloppe.Success && !demande.Success) { await Problemes.EcrireAsync(ctx, 404, "introuvable", urlPublique); return; }
        // Certificat épinglé AVANT tout : ni lecture du corps ni consommation de la limite pour un appelant inconnu
        var certificat = await CertificatAsync(ctx);
        if (!service.CertificatAccepte(certificat)) { await Problemes.EcrireAsync(ctx, 401, "certificat", urlPublique); return; }
        if (!services.GetRequiredService<LimiteRelais>().Accorder(out var attente))
        {
            ctx.Response.Headers.RetryAfter = LimitesPatient.EnTeteRetryAfter(attente);
            await Problemes.EcrireAsync(ctx, 429, "trop_de_requetes", urlPublique);
            return;
        }

        ReponseRelais reponse;
        if (enveloppe.Success)
        {
            if (!HttpMethods.IsGet(methode)) { ctx.Response.Headers.Allow = "GET"; await Problemes.EcrireAsync(ctx, 405, "methode", urlPublique); return; }
            if (!Guid.TryParse(enveloppe.Groups["id"].Value, out var id)) { await Problemes.EcrireAsync(ctx, 404, "introuvable", urlPublique); return; }
            reponse = await service.MorceauAsync(Demande(ctx, certificat, []), id, int.Parse(enveloppe.Groups["ordre"].Value, CultureInfo.InvariantCulture),
                int.Parse(enveloppe.Groups["n"].Value, CultureInfo.InvariantCulture), ctx.RequestAborted);
        }
        else if (demande.Success)
        {
            if (!HttpMethods.IsGet(methode)) { ctx.Response.Headers.Allow = "GET"; await Problemes.EcrireAsync(ctx, 405, "methode", urlPublique); return; }
            if (!Guid.TryParse(demande.Groups["id"].Value, out var id)) { await Problemes.EcrireAsync(ctx, 404, "introuvable", urlPublique); return; }
            reponse = await service.MorceauDemandeAsync(Demande(ctx, certificat, []), id, int.Parse(demande.Groups["n"].Value, CultureInfo.InvariantCulture), ctx.RequestAborted);
        }
        else
        {
            if (!HttpMethods.IsPost(methode)) { ctx.Response.Headers.Allow = "POST"; await Problemes.EcrireAsync(ctx, 405, "methode", urlPublique); return; }
            if (ctx.Request.ContentLength > options.Relais.CorpsMaxOctets) { await Problemes.EcrireAsync(ctx, 413, "trop_gros", urlPublique); return; }
            var corps = await LireBorneAsync(ctx.Request.Body, options.Relais.CorpsMaxOctets, ctx.RequestAborted);
            if (corps is null) { await Problemes.EcrireAsync(ctx, 413, "trop_gros", urlPublique); return; }
            reponse = await service.TraiterAsync(Demande(ctx, certificat, corps), canal!, ctx.RequestAborted);
        }

        if (reponse.Succes)
        {
            if (reponse.DejaRecu) ctx.Response.Headers["X-Qarib-Resultat"] = "deja_recu";
            await EcrireAsync(ctx, 200, reponse.TypeContenu, reponse.Corps ?? []);
            return;
        }
        await Problemes.EcrireAsync(ctx, reponse.Statut, reponse.Code, urlPublique);
    }

    private static DemandeRelais Demande(HttpContext ctx, X509Certificate2? certificat, byte[] corps)
    {
        var h = ctx.Request.Headers;
        return new DemandeRelais(certificat, ctx.Request.Method, ctx.Request.Path.Value ?? "", h[SignatureRelais.EnteteCle].ToString(), h[SignatureRelais.EnteteSignature].ToString(),
            h[SignatureRelais.EnteteNumero].ToString(), h[SignatureRelais.EnteteDate].ToString(), h[SignatureRelais.EnteteIdempotence].ToString(), corps);
    }

    private static async Task EcrireAsync(HttpContext ctx, int statut, string type, byte[] corps)
    {
        ctx.Response.StatusCode = statut;
        ctx.Response.ContentType = type;
        ctx.Response.ContentLength = corps.Length;
        if (!HttpMethods.IsHead(ctx.Request.Method)) await ctx.Response.Body.WriteAsync(corps, ctx.RequestAborted);
    }

    private static async Task<X509Certificate2?> CertificatAsync(HttpContext ctx) =>
        ctx.Connection.ClientCertificate ?? (ctx.Request.IsHttps ? await ctx.Connection.GetClientCertificateAsync(ctx.RequestAborted) : null);

    /// <summary>Lit au plus « max » octets ; null si le flux en contient davantage.</summary>
    private static async Task<byte[]?> LireBorneAsync(Stream flux, long max, CancellationToken ct)
    {
        using var memoire = new MemoryStream();
        var tampon = new byte[81920];
        long total = 0;
        int n;
        while ((n = await flux.ReadAsync(tampon, ct)) > 0)
        {
            total += n;
            if (total > max) return null;
            memoire.Write(tampon, 0, n);
        }
        return memoire.ToArray();
    }

    /// <summary>Faux si le canal de la connexion est celui du relais.</summary>
    public static bool EstCanalRelais(HttpContext ctx) =>
        ctx.Features.Get<IConnectionItemsFeature>()?.Items.TryGetValue(CleCanal, out var c) == true && c as string == CanalRelais;
}

/// <summary>Limite des appels sur le port de relais (le central relève toutes les 2 secondes, plus les téléchargements de morceaux).</summary>
public sealed class LimiteRelais(int parMinute) : IDisposable
{
    private readonly System.Threading.RateLimiting.FixedWindowRateLimiter limite = new(new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
    {
        PermitLimit = parMinute,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    });

    public bool Accorder(out int attente)
    {
        using var bail = limite.AttemptAcquire();
        attente = bail.IsAcquired ? 0 : bail.TryGetMetadata(System.Threading.RateLimiting.MetadataName.RetryAfter, out var t) ? Math.Max(1, (int)Math.Ceiling(t.TotalSeconds)) : 60;
        return bail.IsAcquired;
    }

    public void Dispose() => limite.Dispose();
}
