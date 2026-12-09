using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pharma.Shared.Vitrine;

namespace Pharma.Vitrine.Tests;

/// <summary>Service vitrine réel (Kestrel, ports libres choisis par le système, adresse locale) pour les tests de bout en bout.</summary>
public sealed class ServeurEssai : IAsyncDisposable
{
    public required ContexteIngestion Contexte { get; init; }
    public required WebApplication App { get; init; }
    public required HttpClient Public { get; init; }
    public required Uri? AdresseIngestion { get; init; }
    public required X509Certificate2 CertificatServeur { get; init; }

    /// <summary>Démarre le service ; l'instantané donné est d'abord déposé sur disque (chargé au démarrage).</summary>
    public static async Task<ServeurEssai> DemarrerAsync(InstantaneVitrineV1? instantane = null, Action<OptionsVitrine>? regler = null, bool sansInstantane = false, bool avecWeb = false, string environnement = "Production")
    {
        var c = new ContexteIngestion();
        if (!sansInstantane)
        {
            var r = await c.EnvoyerAsync(instantane ?? Jeu.Instantane());
            if (!r.Succes) throw new InvalidOperationException("instantané d'essai refusé : " + r.Code + " " + string.Join(" ; ", r.Erreurs ?? []));
        }
        var o = c.Options;
        o.Public.Port = 0;
        o.Ingestion.Port = 0;
        o.ClesPubliques = c.Cles.Options();
        regler?.Invoke(o);
        var certificat = Cles.Certificat("localhost", serveur: true);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environnement, ContentRootPath = AppContext.BaseDirectory,
            // Application patient (lot P1) : wwwroot du projet, pour les essais des fichiers statiques seulement
            WebRootPath = avecWeb ? ApplicationWeb.Racine() : null,
        });
        builder.Logging.ClearProviders();
        var app = ServeurVitrine.Construire(builder, o, new OptionsConstruction { Horloge = c.Horloge, CertificatIngestion = certificat });
        await app.StartAsync();
        var adresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.ToList();
        var http = new Uri(adresses.Single(a => a.StartsWith("http://", StringComparison.Ordinal)));
        var https = adresses.SingleOrDefault(a => a.StartsWith("https://", StringComparison.Ordinal));
        return new ServeurEssai
        {
            Contexte = c,
            App = app,
            Public = new HttpClient { BaseAddress = http },
            AdresseIngestion = https is null ? null : new Uri(https),
            CertificatServeur = certificat,
        };
    }

    /// <summary>Client du port d'ingestion : certificat client facultatif, certificat serveur épinglé (auto-signé des tests).</summary>
    public HttpClient ClientIngestion(X509Certificate2? certificatClient)
    {
        var handler = new HttpClientHandler
        {
            ClientCertificateOptions = ClientCertificateOption.Manual,
            ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert is not null && cert.Thumbprint == CertificatServeur.Thumbprint,
        };
        if (certificatClient is not null) handler.ClientCertificates.Add(certificatClient);
        return new HttpClient(handler) { BaseAddress = AdresseIngestion };
    }

    public async ValueTask DisposeAsync()
    {
        Public.Dispose();
        await App.StopAsync();
        await App.DisposeAsync();
        CertificatServeur.Dispose();
        Contexte.Dispose();
    }
}
