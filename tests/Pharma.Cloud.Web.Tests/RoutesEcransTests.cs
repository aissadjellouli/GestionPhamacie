using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Toutes les routes des écrans du central se construisent, sans base ni démarrage du serveur (2026-12-08, lot 3 du service matériel : un
/// paramètre de formulaire en tableau, « [FromForm] string[] », faisait tomber TOUTES les routes au premier appel ; aucun test ne les construisait).
/// </summary>
public class RoutesEcransTests
{
    [Fact]
    public async Task Toutes_les_routes_se_construisent()
    {
        var dossier = Path.Combine(Path.GetTempPath(), "pharma_routes_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dossier);
        try
        {
            // Certificat PUBLIC d'une autorité de test (lu à la construction) ; la connexion n'est jamais ouverte
            using var cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var autorite = new CertificateRequest("CN=Autorite essai", cle, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            var crt = Path.Combine(dossier, "autorite.crt");
            await File.WriteAllTextAsync(crt, autorite.ExportCertificatePem());
            var reglages = new ReglagesEcrans(IPAddress.Loopback, 0, ModeCodes.Fichier, "Host=127.0.0.1;Database=aucune;Username=aucun", crt, Path.Combine(dossier, "codes"));
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development", ApplicationName = "Pharma.Cloud.Web" });
            await using var app = ServeurEcrans.Construire(builder, reglages, new OptionsServeurEcrans());
            var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
                .Select(e => e.RoutePattern.RawText).ToList();
            Assert.Contains("/actions/materiel/parc/service", routes);
            Assert.Contains("/actions/materiel/commandes/creer", routes);
            Assert.True(routes.Count > 100, routes.Count.ToString());
        }
        finally { Directory.Delete(dossier, true); }
    }
}
