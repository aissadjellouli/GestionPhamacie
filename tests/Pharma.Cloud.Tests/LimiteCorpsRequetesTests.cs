using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Pharma.Cloud.Api.Referentiels;
using Pharma.Cloud.Api.Securite;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Limite de taille des corps de requête de l'API centrale (2026-11-29) : 16 Kio partout ; une taille élevée seulement pour un
/// APPELANT CONNU (certificat d'officine valable) sur le dépôt des lots et sur les empreintes des référentiels (lot RS3d).
/// Défaut constaté : l'envoi des empreintes (environ 110 Ko pour les 1 541 communes) était refusé par Kestrel (« Request body too
/// large … 16384 bytes ») avant d'atteindre la route ; demande du titulaire : vérifier que l'appelant est connu avant d'accepter.
/// Test de COMPORTEMENT (revue de sécurité) : un vrai hôte Kestrel (adresse locale, port libre) avec la règle réelle
/// (<see cref="LimiteCorpsRequetes"/>) et la lecture réelle des empreintes (<see cref="ReferentielsPoste.LireCorpsAsync"/>) ; le certificat
/// client est remplacé par un en-tête d'essai « X-Connu » (la vérification du certificat a ses propres tests).
/// </summary>
public sealed class LimiteCorpsRequetesTests : IAsyncLifetime
{
    private WebApplication app = null!;
    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        app = builder.Build();
        app.Use(async (ctx, suite) =>
        {
            LimiteCorpsRequetes.Appliquer(ctx, ctx.Request.Headers["X-Connu"] == "1");
            await suite();
        });
        // Routes réelles de l'API centrale : mêmes chemins, même lecture des empreintes ; le dépôt des lots lit tout le corps
        app.MapPost(LimiteCorpsRequetes.RouteEmpreintes, async (HttpContext ctx, CancellationToken ct) =>
            await ReferentielsPoste.LireCorpsAsync(ctx.Request.Body, ct) is { } corps ? Results.Ok(corps.Length) : Results.Problem(statusCode: 413));
        app.MapPost(LimiteCorpsRequetes.RouteLots + "/essai", async (HttpContext ctx) =>
        {
            using var vide = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(vide);
            return Results.Ok(vide.Length);
        });
        app.MapPost("/api/v1/autre", async (HttpContext ctx) =>
        {
            using var vide = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(vide);
            return Results.Ok(vide.Length);
        });
        await app.StartAsync();
        client = new HttpClient { BaseAddress = new Uri(app.Urls.First()), Timeout = TimeSpan.FromSeconds(30) };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await app.DisposeAsync();
    }

    private async Task<int> PosterAsync(string route, int octets, bool connu, bool enBlocs = false)
    {
        var contenu = new ByteArrayContent(new byte[octets]);
        HttpContent envoi = contenu;
        if (enBlocs) envoi = new StreamContent(new MemoryStream(new byte[octets]));   // sans Content-Length : envoi en blocs (chunked)
        using var requete = new HttpRequestMessage(HttpMethod.Post, route) { Content = envoi };
        if (connu) requete.Headers.Add("X-Connu", "1");
        using var reponse = await client.SendAsync(requete);
        return (int)reponse.StatusCode;
    }

    [Fact]
    public async Task Empreintes_de_120_Ko_acceptees_pour_un_appelant_connu()
    {
        Assert.Equal(200, await PosterAsync(LimiteCorpsRequetes.RouteEmpreintes, 120_000, connu: true));
        Assert.Equal(200, await PosterAsync(LimiteCorpsRequetes.RouteEmpreintes, 120_000, connu: true, enBlocs: true));
    }

    [Fact]
    public async Task Empreintes_de_120_Ko_refusees_en_413_pour_un_appelant_inconnu() =>
        Assert.Equal(413, await PosterAsync(LimiteCorpsRequetes.RouteEmpreintes, 120_000, connu: false));

    [Fact]
    public async Task Ailleurs_que_les_empreintes_et_les_lots_16_Kio_au_plus_meme_pour_un_appelant_connu()
    {
        Assert.Equal(413, await PosterAsync("/api/v1/autre", 120_000, connu: true));
        Assert.Equal(200, await PosterAsync("/api/v1/autre", 10_000, connu: true));
        Assert.Equal(413, await PosterAsync("/api/v1/autre", 20_000, connu: false));
    }

    [Fact]
    public async Task Depot_de_lots_un_appelant_connu_garde_la_limite_du_serveur_un_inconnu_16_Kio()
    {
        Assert.Equal(200, await PosterAsync(LimiteCorpsRequetes.RouteLots + "/essai", 120_000, connu: true));
        Assert.Equal(413, await PosterAsync(LimiteCorpsRequetes.RouteLots + "/essai", 120_000, connu: false));
    }

    [Fact]
    public async Task Empreintes_au_dessus_de_la_borne_refusees_en_413_meme_pour_un_appelant_connu()
    {
        Assert.Equal(413, await PosterAsync(LimiteCorpsRequetes.RouteEmpreintes, ReferentielsPoste.OctetsMax + 1, connu: true));
        Assert.Equal(413, await PosterAsync(LimiteCorpsRequetes.RouteEmpreintes, ReferentielsPoste.OctetsMax + 1, connu: true, enBlocs: true));
    }

    [Fact]
    public void Borne_des_empreintes_suffisante_pour_un_envoi_reel_et_sans_exces()
    {
        // Marge : au moins deux fois la taille mesurée d'un envoi réel (110 395 octets le 2026-11-29), sans ouvrir plus de 300 Ko
        Assert.True(ReferentielsPoste.OctetsMax >= 2 * 110_395);
        Assert.True(ReferentielsPoste.OctetsMax <= 300_000);
    }

    [Fact]
    public async Task Lecture_en_flux_borne_sans_tampon_fixe()
    {
        using var juste = new MemoryStream(new byte[ReferentielsPoste.OctetsMax]);
        using var trop = new MemoryStream(new byte[ReferentielsPoste.OctetsMax + 1]);
        using var vide = new MemoryStream();
        Assert.Equal(ReferentielsPoste.OctetsMax, (await ReferentielsPoste.LireCorpsAsync(juste, CancellationToken.None))!.Length);
        Assert.Null(await ReferentielsPoste.LireCorpsAsync(trop, CancellationToken.None));
        Assert.Equal("", await ReferentielsPoste.LireCorpsAsync(vide, CancellationToken.None));
    }

    [Fact]
    public async Task Texte_utf8_lu_tel_quel()
    {
        using var flux = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"nom\":\"Béjaïa\"}"));
        Assert.Equal("{\"nom\":\"Béjaïa\"}", await ReferentielsPoste.LireCorpsAsync(flux, CancellationToken.None));
    }
}
