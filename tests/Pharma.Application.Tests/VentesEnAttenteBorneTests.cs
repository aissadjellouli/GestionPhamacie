using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Xunit;

namespace Pharma.Application.Tests;

/// <summary>Script 224 (décisions du titulaire du 2026-12-09) : nombre de ventes en attente par poste réglable, 5 à 200, 50 par défaut.</summary>
public sealed class VentesEnAttenteBorneTests
{
    [Fact]
    public async Task La_borne_reglee_par_le_titulaire_est_appliquee_et_annoncee()
    {
        var stock = new AttenteEnMemoire();
        var sessions = new SessionsEnMemoire { Parametres = new ParametresCaisse(true, 5000, 500, 0, AttenteMaxParPoste: 7) };
        var gerer = new GererVentesEnAttente(stock, sessions: sessions);
        for (var i = 0; i < 7; i++) await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{}");
        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{}"));
        Assert.Equal("Déjà 7 ventes en attente sur ce poste : reprenez-en ou supprimez-en une.", refus.Message);
        Assert.Equal(7, stock.MaxRecu);
        await gerer.MettreEnAttenteAsync("Caisse 2", 5, null, 1, 0, "{}");   // la borne reste par poste
    }

    [Fact]
    public async Task Sans_reglage_lisible_la_borne_est_50()
    {
        Assert.Equal(50, GererVentesEnAttente.MaxParPoste);
        Assert.Equal(50, new ParametresCaisse(true, 0, 0, 0).AttenteMaxParPoste);
        var stock = new AttenteEnMemoire();
        await new GererVentesEnAttente(stock).MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{}");
        Assert.Equal(50, stock.MaxRecu);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public async Task Le_reglage_va_de_5_a_200(int valeur, bool accepte)
    {
        var sessions = new SessionsEnMemoire();
        var modifier = new ModifierParametresCaisse(sessions, new JournalEspion());
        var p = new ParametresCaisse(true, 5000, 500, 15, AttenteMaxParPoste: valeur);
        if (accepte) await modifier.ExecuterAsync(p, 1);
        else Assert.Equal("attente_max_par_poste", (await Assert.ThrowsAsync<RegleMetierException>(() => modifier.ExecuterAsync(p, 1))).Champ);
    }
}
