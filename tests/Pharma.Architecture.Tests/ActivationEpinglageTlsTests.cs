using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pharma.Api.Synchronisation;
using Pharma.Application.Synchronisation;
using Pharma.Shared;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Activation d'une officine sur un vrai serveur HTTPS (Kestrel, certificats fabriqués comme ceux du central). Essai en machines
/// virtuelles du 2026-12-18 : le central n'envoie que son certificat, jamais sa racine auto-signée (constaté avec openssl s_client et
/// une sonde .NET : un seul certificat reçu), l'officine ne trouvait pas l'autorité du code dans la chaîne reçue et refusait toute
/// activation (422 « Activation refusée »). L'officine lit désormais l'autorité sur la route publique du central et la reconnaît par
/// l'épinglage du code avant d'envoyer le code.
/// </summary>
public sealed class ActivationEpinglageTlsTests
{
    private static readonly DateTimeOffset Maintenant = DateTimeOffset.UtcNow;

    /// <summary>Autorité et certificat HTTPS fabriqués comme ceux du central (AutoriteCertification : ECDSA P-256, SKI et AKI).</summary>
    private static (X509Certificate2 Racine, X509Certificate2 Serveur) Autorite(string nom)
    {
        using var cleRacine = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var demandeRacine = new CertificateRequest($"CN={nom}, O=Tracodex", cleRacine, HashAlgorithmName.SHA256);
        demandeRacine.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        demandeRacine.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        demandeRacine.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(demandeRacine.PublicKey, false));
        // Racine gardée avec sa clé, comme AutoriteCertification.Racine passée à Kestrel
        var racine = demandeRacine.CreateSelfSigned(Maintenant.AddMinutes(-5), Maintenant.AddYears(1));

        using var cleServeur = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var demande = new CertificateRequest("CN=127.0.0.1, O=Tracodex", cleServeur, HashAlgorithmName.SHA256);
        var noms = new SubjectAlternativeNameBuilder();
        noms.AddIpAddress(IPAddress.Loopback);
        noms.AddDnsName("localhost");
        demande.CertificateExtensions.Add(noms.Build());
        demande.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        demande.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        demande.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], true));
        demande.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(racine, true, false));
        using var signe = demande.Create(racine, Maintenant.AddMinutes(-5), Maintenant.AddDays(30), RandomNumberGenerator.GetBytes(16));
        using var complet = signe.CopyWithPrivateKey(cleServeur);
        // Clé rechargée d'un PFX, comme serveur.pfx (une clé éphémère n'est pas utilisable par le serveur TLS de Windows)
        var serveur = X509CertificateLoader.LoadPkcs12(complet.Export(X509ContentType.Pfx, "essai"), "essai");
        return (racine, serveur);
    }

    /// <summary>Serveur central réduit : même réglage TLS que Pharma.Cloud.Api, route publique de l'autorité et activation.</summary>
    private static async Task<(WebApplication App, string Adresse)> CentralAsync(X509Certificate2 racine, X509Certificate2 serveur, string autoritePubliee)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(h =>
        {
            h.ServerCertificate = serveur;
            // Pas de ServerCertificateChain ici : sous Windows, .NET range alors la racine dans le magasin « Autorités intermédiaires »
            // de l'utilisateur, que le client du test partage (il la trouverait sans qu'elle soit envoyée). Sur le réseau, le résultat
            // est le même que pour le central : la racine auto-signée n'est pas envoyée, seul le certificat du serveur part.
            h.SslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13;
            h.ClientCertificateMode = Microsoft.AspNetCore.Server.Kestrel.Https.ClientCertificateMode.AllowCertificate;
            h.ClientCertificateValidation = (_, _, _) => true;
        })));
        var app = builder.Build();
        app.MapGet("/api/v1/autorite", () => Results.Text(autoritePubliee, "application/x-pem-file"));
        app.MapPost("/api/v1/activation", (DemandeActivationDto d) =>
            Results.Ok(new ReponseActivationDto(d.OfficineId, "principal", "certificat", racine.ExportCertificatePem(), Maintenant.AddYears(3), null)));
        await app.StartAsync();
        var adresse = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return (app, adresse);
    }

    private static string Empreinte(X509Certificate2 c) => Convert.ToHexStringLower(SHA256.HashData(c.RawData));

    [Fact]
    public async Task L_officine_s_active_aupres_de_l_autorite_du_code()
    {
        var (racine, serveur) = Autorite("Autorite essai");
        var (app, adresse) = await CentralAsync(racine, serveur, racine.ExportCertificatePem());
        try
        {
            var officine = Guid.NewGuid();
            var client = new ClientServeurCentralHttp(null!, NullLogger<ClientServeurCentralHttp>.Instance);
            var r = await client.ActiverAsync(adresse, CodeActivationSync.Generer(Empreinte(racine)), "demande", officine);
            Assert.Equal(officine, r.OfficineId);
            Assert.Equal(racine.ExportCertificatePem(), r.AutoritePem);
        }
        finally { await app.DisposeAsync(); }
    }

    [Fact]
    public async Task Une_autre_autorite_publiee_ou_un_code_d_une_autre_autorite_arretent_l_activation_avant_l_envoi_du_code()
    {
        var (racine, serveur) = Autorite("Autorite essai");
        var (autre, _) = Autorite("Autre autorite");
        var client = new ClientServeurCentralHttp(null!, NullLogger<ClientServeurCentralHttp>.Instance);

        // Le serveur publie une autorité qui n'est pas celle du code (et ne signe pas son certificat)
        var (app, adresse) = await CentralAsync(racine, serveur, autre.ExportCertificatePem());
        try
        {
            await Assert.ThrowsAsync<ServeurCentralException>(() =>
                client.ActiverAsync(adresse, CodeActivationSync.Generer(Empreinte(racine)), "demande", Guid.NewGuid()));
            // Code d'une autre autorité : la bonne autorité publiée ne correspond pas à l'épinglage
            await Assert.ThrowsAsync<ServeurCentralException>(() =>
                client.ActiverAsync(adresse, CodeActivationSync.Generer(Empreinte(autre)), "demande", Guid.NewGuid()));
        }
        finally { await app.DisposeAsync(); }

        // Autorité publiée = celle du code, mais le certificat du serveur est signé par une autre : refus
        var (_, serveurAutre) = Autorite("Autorite essai");
        (app, adresse) = await CentralAsync(racine, serveurAutre, racine.ExportCertificatePem());
        try
        {
            await Assert.ThrowsAsync<ServeurCentralException>(() =>
                client.ActiverAsync(adresse, CodeActivationSync.Generer(Empreinte(racine)), "demande", Guid.NewGuid()));
        }
        finally { await app.DisposeAsync(); }
    }

    [Fact]
    public void AutoriteDuCode_refuse_un_texte_illisible_un_epinglage_vide_ou_un_nom_different()
    {
        var (racine, serveur) = Autorite("Autorite essai");
        var pin = Empreinte(racine)[..CodeActivationSync.LongueurEpinglage];
        using var ok = EpinglageServeur.AutoriteDuCode(racine.ExportCertificatePem(), pin, serveur, SslPolicyErrors.RemoteCertificateChainErrors);
        Assert.NotNull(ok);
        Assert.Null(EpinglageServeur.AutoriteDuCode("pas un certificat", pin, serveur, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.Null(EpinglageServeur.AutoriteDuCode(racine.ExportCertificatePem(), "", serveur, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.Null(EpinglageServeur.AutoriteDuCode(racine.ExportCertificatePem(), pin, null, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.Null(EpinglageServeur.AutoriteDuCode(racine.ExportCertificatePem(), pin, serveur,
            SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch));
    }
}
