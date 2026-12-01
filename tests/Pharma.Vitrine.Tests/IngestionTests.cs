using System.Text;
using Pharma.Shared.Vitrine;

namespace Pharma.Vitrine.Tests;

/// <summary>Ingestion (plan P0 § 6.1) : contrôles dans l'ordre, codes de réponse, rejeu, fenêtre de temps, bombe de compression, contenu strict.</summary>
public sealed class IngestionTests : IDisposable
{
    private readonly ContexteIngestion c = new();

    public void Dispose() => c.Dispose();

    [Fact]
    public async Task Instantane_valide_applique_puis_deja_recu()
    {
        var r = await c.EnvoyerAsync(Jeu.Instantane(5));
        Assert.Equal((200, "applique", 5L), (r.Statut, r.Code, r.Numero!.Value));
        Assert.Equal(5, c.Etat.Index!.Numero);
        var encore = await c.EnvoyerAsync(Jeu.Instantane(5));
        Assert.Equal((200, "deja_recu"), (encore.Statut, encore.Code));
    }

    [Fact]
    public async Task Cle_de_secours_acceptee()
    {
        var r = await c.EnvoyerAsync(Jeu.Instantane(1), c.Cles.Secours);
        Assert.Equal(200, r.Statut);
    }

    [Fact]
    public async Task Cle_inconnue_et_mauvaise_signature_403()
    {
        var etrangere = await c.EnvoyerAsync(Jeu.Instantane(1), c.Cles.Etrangere);
        Assert.Equal((403, "signature"), (etrangere.Statut, etrangere.Code));
        var json = FormatVitrineV1.Serialiser(Jeu.Instantane(1));
        var autre = SignatureInstantane.Signer(FormatVitrineV1.Serialiser(Jeu.Instantane(2)), c.Cles.Principale);
        var mauvaise = await c.Service.RecevoirAsync(c.Demande(json, signature: autre), CancellationToken.None);
        Assert.Equal((403, "signature"), (mauvaise.Statut, mauvaise.Code));
        Assert.Null(c.Etat.Index);
    }

    [Fact]
    public async Task Certificat_client_absent_ou_non_epingle_401()
    {
        var json = FormatVitrineV1.Serialiser(Jeu.Instantane(1));
        var sans = await c.Service.RecevoirAsync(c.Demande(json, sansCertificat: true), CancellationToken.None);
        Assert.Equal((401, "certificat"), (sans.Statut, sans.Code));
        using var autre = Cles.Certificat("Autre central");
        var nonEpingle = await c.Service.RecevoirAsync(c.Demande(json, certificat: autre), CancellationToken.None);
        Assert.Equal((401, "certificat"), (nonEpingle.Statut, nonEpingle.Code));
    }

    [Fact]
    public void Empreinte_epinglee_tolere_majuscules_et_deux_points()
    {
        var empreinte = Cles.Empreinte(c.CertificatClient).ToUpperInvariant();
        var avecDeuxPoints = string.Join(':', Enumerable.Range(0, 32).Select(k => empreinte.Substring(k * 2, 2)));
        Assert.Equal(Cles.Empreinte(c.CertificatClient), Ingestion.ServiceIngestion.NormaliserEmpreinte(avecDeuxPoints));
    }

    [Fact]
    public async Task Rejeu_meme_numero_autre_contenu_409()
    {
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(7))).Statut);
        var autre = Jeu.Instantane(7, officines: [Jeu.Officine(Jeu.Id(9))]);
        var r = await c.EnvoyerAsync(autre);
        Assert.Equal((409, "numero_ancien"), (r.Statut, r.Code));
    }

    [Fact]
    public async Task Numero_ancien_409()
    {
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(10))).Statut);
        var r = await c.EnvoyerAsync(Jeu.Instantane(9));
        Assert.Equal((409, "numero_ancien"), (r.Statut, r.Code));
        Assert.Equal(10, c.Etat.Index!.Numero);
    }

    [Theory]
    [InlineData(6)]      // plus de 5 minutes dans le futur
    [InlineData(-121)]   // plus de 2 heures dans le passé
    public async Task Fenetre_de_temps_422(int minutes)
    {
        var r = await c.EnvoyerAsync(Jeu.Instantane(1, Jeu.Mardi10h.AddMinutes(minutes)));
        Assert.Equal((422, "contenu"), (r.Statut, r.Code));
        Assert.Contains(r.Erreurs!, e => e.StartsWith("genereLe", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(-119)]
    public async Task Dans_la_fenetre_accepte(int minutes)
    {
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(1, Jeu.Mardi10h.AddMinutes(minutes)))).Statut);
    }

    [Fact]
    public async Task Bombe_de_compression_413()
    {
        c.Options.Ingestion.TailleDecompresseeMaxOctets = 64 * 1024;
        var enorme = new byte[10 * 1024 * 1024]; // 10 Mo de zéros : quelques Ko compressés
        var corps = Cles.Gzip(enorme);
        Assert.True(corps.Length < 64 * 1024);
        var d = new Ingestion.DemandeIngestion(c.CertificatClient, "gzip", Cles.Id(c.Cles.Principale), SignatureInstantane.Signer(enorme, c.Cles.Principale),
            "1", SignatureInstantane.Empreinte(enorme), corps.Length, new MemoryStream(corps));
        var r = await c.Service.RecevoirAsync(d, CancellationToken.None);
        Assert.Equal((413, "trop_gros"), (r.Statut, r.Code));
    }

    [Fact]
    public async Task Corps_compresse_trop_gros_413_annonce_ou_lu()
    {
        c.Options.Ingestion.TailleCompresseeMaxOctets = 2048;
        var json = FormatVitrineV1.Serialiser(Jeu.Instantane(1));
        var annonce = c.Demande(json) with { LongueurAnnoncee = 1_000_000 };
        Assert.Equal(413, (await c.Service.RecevoirAsync(annonce, CancellationToken.None)).Statut);
        var bruit = RandomNumberGenerator(5000);
        var lu = c.Demande(json) with { LongueurAnnoncee = null, Corps = new MemoryStream(bruit) };
        Assert.Equal(413, (await c.Service.RecevoirAsync(lu, CancellationToken.None)).Statut);
    }

    private static byte[] RandomNumberGenerator(int n) => System.Security.Cryptography.RandomNumberGenerator.GetBytes(n);

    [Fact]
    public async Task Gzip_illisible_400()
    {
        var json = FormatVitrineV1.Serialiser(Jeu.Instantane(1));
        var d = c.Demande(json) with { Corps = new MemoryStream([1, 2, 3, 4, 5]) };
        var r = await c.Service.RecevoirAsync(d, CancellationToken.None);
        Assert.Equal((400, "format"), (r.Statut, r.Code));
    }

    [Fact]
    public async Task Propriete_inconnue_422_meme_signee()
    {
        var texte = Encoding.UTF8.GetString(FormatVitrineV1.Serialiser(Jeu.Instantane(1)));
        var json = Encoding.UTF8.GetBytes(texte.Replace("\"etat\":\"ouverte\",", "\"etat\":\"ouverte\",\"patients\":[],", StringComparison.Ordinal));
        var r = await c.Service.RecevoirAsync(c.Demande(json, numero: "1"), CancellationToken.None);
        Assert.Equal((422, "contenu"), (r.Statut, r.Code));
        Assert.Null(c.Etat.Index);
    }

    [Fact]
    public async Task Forme_non_canonique_422()
    {
        var texte = Encoding.UTF8.GetString(FormatVitrineV1.Serialiser(Jeu.Instantane(1)));
        var json = Encoding.UTF8.GetBytes(texte.Replace(",\"numero\"", ",  \"numero\"", StringComparison.Ordinal));
        var r = await c.Service.RecevoirAsync(c.Demande(json, numero: "1"), CancellationToken.None);
        Assert.Equal((422, "contenu"), (r.Statut, r.Code));
    }

    [Fact]
    public async Task Json_invalide_ou_autre_format_400()
    {
        var invalide = Encoding.UTF8.GetBytes("{\"format\":\"vitrine-v1\",");
        var r1 = await c.Service.RecevoirAsync(c.Demande(invalide, numero: "1"), CancellationToken.None);
        Assert.Equal((400, "format"), (r1.Statut, r1.Code));
        var v2 = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(FormatVitrineV1.Serialiser(Jeu.Instantane(1))).Replace("vitrine-v1", "vitrine-v2", StringComparison.Ordinal));
        var r2 = await c.Service.RecevoirAsync(c.Demande(v2, numero: "1"), CancellationToken.None);
        Assert.Equal((400, "format"), (r2.Statut, r2.Code));
    }

    [Fact]
    public async Task Numero_ou_empreinte_d_en_tete_differents_400()
    {
        var json = FormatVitrineV1.Serialiser(Jeu.Instantane(3));
        var r1 = await c.Service.RecevoirAsync(c.Demande(json, numero: "4"), CancellationToken.None);
        Assert.Equal((400, "format"), (r1.Statut, r1.Code));
        var r2 = await c.Service.RecevoirAsync(c.Demande(json, idempotence: new string('0', 64)), CancellationToken.None);
        Assert.Equal((400, "format"), (r2.Statut, r2.Code));
    }

    [Fact]
    public async Task Contenu_invalide_422_avec_au_plus_20_erreurs_sans_valeur_recue()
    {
        var mauvaises = Enumerable.Range(1, 30).Select(n => Jeu.Officine(Jeu.Id(n), 9999, "<script>x</script>")).ToList();
        var r = await c.EnvoyerAsync(Jeu.Instantane(1, officines: mauvaises));
        Assert.Equal((422, "contenu"), (r.Statut, r.Code));
        Assert.Equal(20, r.Erreurs!.Count);
        Assert.DoesNotContain(r.Erreurs, e => e.Contains("script", StringComparison.Ordinal));
        Assert.Contains(r.Erreurs, e => e.Contains("balise", StringComparison.Ordinal));
        Assert.Contains(r.Erreurs, e => e.Contains("commune inconnue", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Contenu_identifiants_doubles_et_garde_d_officine_non_publiee_refuses()
    {
        var garde = new GardeVitrineV1(Jeu.Id(99), "Pharmacie G", null, null, 1601, "nuit", "commune", Jeu.Mardi10h, Jeu.Mardi10h.AddHours(10));
        var r = await c.EnvoyerAsync(Jeu.Instantane(1, officines: [Jeu.Officine(Jeu.Id(1)), Jeu.Officine(Jeu.Id(1))], gardes: [garde]));
        Assert.Equal(422, r.Statut);
        Assert.Contains(r.Erreurs!, e => e.Contains("en double", StringComparison.Ordinal));
        Assert.Contains(r.Erreurs!, e => e.Contains("non publiée", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Etat_fermee_avec_officines_refuse_sans_officine_accepte()
    {
        Assert.Equal(422, (await c.EnvoyerAsync(Jeu.Instantane(1, etat: "fermee"))).Statut);
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(2, etat: "fermee", officines: []))).Statut);
    }

    [Fact]
    public async Task Plages_qui_se_chevauchent_ou_hors_bornes_refusees()
    {
        var o = Jeu.Officine(Jeu.Id(1), semaine: [new JourVitrineV1(1, [[480, 800], [700, 900]]), new JourVitrineV1(2, [[600, 1500]])]);
        var r = await c.EnvoyerAsync(Jeu.Instantane(1, officines: [o]));
        Assert.Equal(422, r.Statut);
        Assert.Contains(r.Erreurs!, e => e.Contains("chevauchent", StringComparison.Ordinal));
        Assert.Contains(r.Erreurs!, e => e.Contains("1440", StringComparison.Ordinal));
    }
}
