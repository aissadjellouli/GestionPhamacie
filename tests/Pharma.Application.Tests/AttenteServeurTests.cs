using System.Net;
using Pharma.Desktop.Services;

namespace Pharma.Application.Tests;

/// <summary>Attente du serveur au lancement du poste (2026-12-02, « le poste attend l'API ») : règle d'attente, délai réglé, ouverture des écrans.</summary>
public class AttenteServeurTests
{
    private static readonly TimeSpan PasCourt = TimeSpan.FromMilliseconds(10);

    [Fact]
    public async Task Attend_que_le_serveur_reponde_puis_s_arrete_de_sonder()
    {
        var appels = 0;
        var repond = await AttenteServeur.AttendreAsync(_ => Task.FromResult(++appels >= 3), TimeSpan.FromSeconds(10), PasCourt,
            TimeProvider.System, null, CancellationToken.None);
        Assert.True(repond);
        Assert.Equal(3, appels);
    }

    [Fact]
    public void Pendant_l_attente_un_serveur_muet_n_est_pas_annonce_injoignable()
    {
        Assert.Null(AttenteServeur.EtatAffiche(joignable: false, demarragePret: false));    // « Connexion au serveur… », pas de rouge
        Assert.False(AttenteServeur.EtatAffiche(joignable: false, demarragePret: true));    // délai passé ou « Ouvrir sans attendre »
        Assert.True(AttenteServeur.EtatAffiche(joignable: true, demarragePret: false));
        Assert.True(AttenteServeur.EtatAffiche(joignable: true, demarragePret: true));
        Assert.Equal(TimeSpan.FromMinutes(3), AttenteServeur.DelaiParDefaut);
    }

    [Fact]
    public async Task Abandonne_apres_le_delai_sans_reponse()
    {
        var ecoules = new List<TimeSpan>();
        var debut = DateTime.UtcNow;
        var repond = await AttenteServeur.AttendreAsync(_ => Task.FromResult(false), TimeSpan.FromMilliseconds(150), PasCourt,
            TimeProvider.System, ecoules.Add, CancellationToken.None);
        Assert.False(repond);
        Assert.True(DateTime.UtcNow - debut < TimeSpan.FromSeconds(5));
        Assert.NotEmpty(ecoules);
        Assert.True(ecoules[^1] >= TimeSpan.FromMilliseconds(150));   // temps écoulé affiché jusqu'au bout
    }

    [Fact]
    public async Task S_arrete_sur_demande_sans_reponse()
    {
        using var abandon = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        Assert.False(await AttenteServeur.AttendreAsync(_ => Task.FromResult(false), TimeSpan.FromMinutes(5), PasCourt, TimeProvider.System, null, abandon.Token));
    }

    [Theory]
    [InlineData(null, 180)]
    [InlineData(5, 10)]
    [InlineData(120, 120)]
    [InlineData(5000, 600)]
    public void Delai_regle_dans_poste_json_borne(int? reglage, int attendu) =>
        Assert.Equal(TimeSpan.FromSeconds(attendu), AttenteServeur.Delai(new ReglagesPoste.Valeurs { DelaiAttenteServeurSecondes = reglage }));

    [Fact]
    public async Task Ecrans_ouverts_une_seule_fois_quand_le_serveur_repond()
    {
        var ouvertures = 0;
        var d = new DemarragePoste(_ => Task.FromResult(true), TimeSpan.FromSeconds(10), () => ouvertures++);
        await d.LancerAsync();
        Assert.True(d.Pret);
        Assert.False(d.SansReponse);
        d.OuvrirSansAttendre();   // déjà ouvert : rien de plus
        Assert.Equal(1, ouvertures);
    }

    [Fact]
    public async Task Ouvrir_sans_attendre_ouvre_tout_de_suite_et_arrete_l_attente()
    {
        var ouvertures = 0;
        var d = new DemarragePoste(_ => Task.FromResult(false), TimeSpan.FromMinutes(5), () => ouvertures++);
        var attente = d.LancerAsync();
        d.OuvrirSansAttendre();
        await attente.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(d.Pret);
        Assert.True(d.SansReponse);
        Assert.Equal(1, ouvertures);
    }

    [Fact]
    public async Task Sonde_vraie_pour_toute_reponse_http_fausse_si_injoignable()
    {
        var adresse = new AdresseApiCourante(new Uri("http://localhost:5081/"));
        using var repond503 = new HttpClient(new Reponse(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        Assert.True(await AttenteServeur.SondeHttp(repond503, adresse)(CancellationToken.None));   // serveur écarté ou restauration : il est démarré
        using var refuse = new HttpClient(new Reponse(_ => throw new HttpRequestException("connexion refusée")));
        Assert.False(await AttenteServeur.SondeHttp(refuse, adresse)(CancellationToken.None));
        Uri? demandee = null;
        using var note = new HttpClient(new Reponse(r => { demandee = r.RequestUri; return new HttpResponseMessage(HttpStatusCode.OK); }));
        await AttenteServeur.SondeHttp(note, adresse)(CancellationToken.None);
        Assert.Equal("http://localhost:5081/api/healthcheck", demandee?.ToString());
    }

    private sealed class Reponse(Func<HttpRequestMessage, HttpResponseMessage> reponse) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage requete, CancellationToken ct) => Task.FromResult(reponse(requete));
    }
}
