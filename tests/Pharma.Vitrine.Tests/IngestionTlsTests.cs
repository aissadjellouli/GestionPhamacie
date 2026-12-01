using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Pharma.Shared.Vitrine;

namespace Pharma.Vitrine.Tests;

/// <summary>Port d'ingestion réel (TLS + certificat client épinglé) : envoi accepté, refus sans certificat, santé, routes publiques absentes.</summary>
public class IngestionTlsTests
{
    private static HttpRequestMessage Envoi(ContexteIngestion c, InstantaneVitrineV1 i)
    {
        var json = FormatVitrineV1.Serialiser(i);
        var contenu = new ByteArrayContent(Cles.Gzip(json));
        contenu.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        contenu.Headers.ContentEncoding.Add("gzip");
        var d = new HttpRequestMessage(HttpMethod.Post, SignatureInstantane.RouteIngestion) { Content = contenu };
        d.Headers.Add(SignatureInstantane.EnteteCle, Cles.Id(c.Cles.Principale));
        d.Headers.Add(SignatureInstantane.EnteteSignature, SignatureInstantane.Signer(json, c.Cles.Principale));
        d.Headers.Add(SignatureInstantane.EnteteNumero, i.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture));
        d.Headers.Add(SignatureInstantane.EnteteIdempotence, SignatureInstantane.Empreinte(json));
        return d;
    }

    [Fact]
    public async Task Envoi_avec_certificat_epingle_applique_et_visible_au_public()
    {
        await using var s = await ServeurEssai.DemarrerAsync(sansInstantane: true);
        using var client = s.ClientIngestion(s.Contexte.CertificatClient);
        var r = await client.SendAsync(Envoi(s.Contexte, Jeu.Instantane(3)));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var corps = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(("applique", 3), (corps.GetProperty("resultat").GetString(), corps.GetProperty("numero").GetInt32()));
        Assert.Equal("ouverte", JsonDocument.Parse(await s.Public.GetStringAsync("/api/v1/etat")).RootElement.GetProperty("etat").GetString());

        var encore = await client.SendAsync(Envoi(s.Contexte, Jeu.Instantane(3)));
        Assert.Equal("deja_recu", JsonDocument.Parse(await encore.Content.ReadAsStringAsync()).RootElement.GetProperty("resultat").GetString());
        var ancien = await client.SendAsync(Envoi(s.Contexte, Jeu.Instantane(2)));
        Assert.Equal(HttpStatusCode.Conflict, ancien.StatusCode);
        Assert.Equal("application/problem+json", ancien.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Sans_certificat_ou_certificat_non_epingle_401()
    {
        await using var s = await ServeurEssai.DemarrerAsync(sansInstantane: true);
        using (var sans = s.ClientIngestion(null))
        {
            var r = await sans.SendAsync(Envoi(s.Contexte, Jeu.Instantane(1)));
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
            Assert.Equal("certificat", JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
        }
        using var autre = Cles.Certificat("Autre central");
        using var client = s.ClientIngestion(autre);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Envoi(s.Contexte, Jeu.Instantane(1)))).StatusCode);
        Assert.Null(s.Contexte.Etat.Index);
    }

    [Fact]
    public async Task Sante_exige_le_certificat_et_routes_publiques_absentes()
    {
        await using var s = await ServeurEssai.DemarrerAsync();
        using var avec = s.ClientIngestion(s.Contexte.CertificatClient);
        var sante = JsonDocument.Parse(await avec.GetStringAsync("/sante")).RootElement;
        Assert.Equal(1, sante.GetProperty("numero").GetInt32());
        Assert.Equal("ouverte", sante.GetProperty("etat").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await avec.GetAsync("/api/v1/etat")).StatusCode);
        using var sans = s.ClientIngestion(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await sans.GetAsync("/sante")).StatusCode);
    }
}
