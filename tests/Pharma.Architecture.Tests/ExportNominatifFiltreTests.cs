using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Shared;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Carnet des opérations : le fichier nominatif remis est inscrit au journal des actions. Revue du 2026-12-14 : le super admin
/// (identifiant 0, aucun employé) faisait échouer l'insertion (clé étrangère vers utilisateur) et ne pouvait plus télécharger les
/// rapports de reprise ; il est désormais inscrit sans utilisateur local, avec son identifiant de super admin.
/// </summary>
public class ExportNominatifFiltreTests
{
    private sealed class JournalEspion : IJournal
    {
        public List<(long? Utilisateur, string Action, IReadOnlyDictionary<string, object?> Details)> Entrees { get; } = [];
        public Task EcrireAsync(long utilisateurId, string action, string? tableCible, long? enregistrementId,
            IReadOnlyDictionary<string, object?> details, string? permissionCode, CancellationToken ct = default)
        { Entrees.Add((utilisateurId, action, details)); return Task.CompletedTask; }
        public Task EcrireSansUtilisateurAsync(string action, string? tableCible, long? enregistrementId, IReadOnlyDictionary<string, object?> details,
            CancellationToken ct = default)
        { Entrees.Add((null, action, details)); return Task.CompletedTask; }
    }

    private static async Task<JournalEspion> TelechargerAsync(params Claim[] revendications)
    {
        var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/rapports/{id}/pdf", (string id) => Results.File(new byte[] { 1, 2, 3 }, "application/pdf", "r.pdf"))
            .JournaliserExportNominatif("reprise_rapport");
        var point = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().Single();
        var journal = new JournalEspion();
        var services = new ServiceCollection().AddSingleton<IJournal>(journal).AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services, User = new ClaimsPrincipal(new ClaimsIdentity(revendications, "essai")) };
        ctx.Response.Body = new MemoryStream();
        ctx.Request.RouteValues["id"] = "7";
        await point.RequestDelegate!(ctx);
        return journal;
    }

    [Fact]
    public async Task Le_super_admin_est_inscrit_sans_utilisateur_local_avec_son_identifiant()
    {
        var journal = await TelechargerAsync(new Claim(ClaimTypes.NameIdentifier, "0"), new Claim(SuperAdminSecurite.Revendication, "admin.editeur"));
        var e = journal.Entrees.Single();
        Assert.Null(e.Utilisateur);
        Assert.Equal(ActionsCarnet.ExportNominatif, e.Action);
        Assert.Equal("admin.editeur", e.Details["super_admin"]);
        Assert.Equal("7", e.Details["id"]);
    }

    [Fact]
    public async Task Un_employe_est_inscrit_sous_son_identifiant()
    {
        var journal = await TelechargerAsync(new Claim(ClaimTypes.NameIdentifier, "12"));
        var e = journal.Entrees.Single();
        Assert.Equal(12, e.Utilisateur);
        Assert.False(e.Details.ContainsKey("super_admin"));
    }

    // ---- Export protégé : un export sans fichier remis n'est jamais noté « export_donnees » (revue du 2026-12-14) ----

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc => DateTime.UtcNow;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(DateTime.Today);
    }

    private static async Task<JournalEspion> ExporterAsync(IResult reponse)
    {
        var app = WebApplication.CreateSlimBuilder().Build();
        var objet = Pharma.Application.SecuriteBase.ObjetsExport.Registre;
        app.MapGet("/export", () => reponse).ExigerJetonExport(objet);
        var point = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().Single();
        var journal = new JournalEspion();
        var jetons = new Pharma.Application.SecuriteBase.JetonsExport(new Horloge());
        var services = new ServiceCollection().AddSingleton<IJournal>(journal).AddSingleton(jetons).AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services, User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "12")], "essai")) };
        ctx.Response.Body = new MemoryStream();
        ctx.Request.Headers[EnteteExport.Jeton] = jetons.Emettre(12, SessionJeton.Identifiant(ctx), objet).Jeton;
        await point.RequestDelegate!(ctx);
        return journal;
    }

    [Fact]
    public async Task Export_protege_sans_fichier_note_refuse_et_avec_fichier_note_fait()
    {
        Assert.Equal("export_refuse", (await ExporterAsync(Results.BadRequest())).Entrees.Single().Action);
        Assert.Equal("export_donnees", (await ExporterAsync(Results.File(new byte[] { 1 }, "application/pdf"))).Entrees.Single().Action);
    }
}
