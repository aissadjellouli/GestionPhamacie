using Pharma.Desktop.Services;

namespace Pharma.Application.Tests;

/// <summary>Panne d'un processus du moteur web du poste (2026-12-02) : décision par genre, limite de relances (pas de boucle), panier mis de côté avec son motif.</summary>
public class PannesWebViewTests
{
    private sealed class Horloge { public DateTime Maintenant { get; set; } = new(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc); }

    [Theory]
    [InlineData(GenrePanneWebView.Rendu, ActionPanneWebView.Recharger)]
    [InlineData(GenrePanneWebView.SansReponse, ActionPanneWebView.Recharger)]
    [InlineData(GenrePanneWebView.Cadre, ActionPanneWebView.Recharger)]
    [InlineData(GenrePanneWebView.Gpu, ActionPanneWebView.Recharger)]
    [InlineData(GenrePanneWebView.Inconnu, ActionPanneWebView.Recharger)]
    [InlineData(GenrePanneWebView.Navigateur, ActionPanneWebView.Recreer)]
    [InlineData(GenrePanneWebView.Utilitaire, ActionPanneWebView.Rien)]
    public void Chaque_genre_de_panne_a_son_action(GenrePanneWebView genre, ActionPanneWebView attendue)
    {
        var d = new PannesWebView().Decider(genre);
        Assert.Equal(attendue, d.Action);
        Assert.Equal(attendue == ActionPanneWebView.Rien, d.Message is null);
    }

    [Fact]
    public void Quatrieme_panne_en_deux_minutes_invite_a_relancer_le_poste()
    {
        var h = new Horloge();
        var pannes = new PannesWebView(() => h.Maintenant);
        for (var i = 0; i < PannesWebView.MaximumRelances; i++)
        {
            Assert.Equal(ActionPanneWebView.Recharger, pannes.Decider(GenrePanneWebView.Rendu).Action);
            h.Maintenant += TimeSpan.FromSeconds(10);
        }
        var d = pannes.Decider(GenrePanneWebView.Rendu);
        Assert.Equal(ActionPanneWebView.InviterARelancer, d.Action);
        Assert.Equal(PannesWebView.MessageTropDePannes, d.Message);
        // Le navigateur tombé est soumis à la même limite : pas de recréation sans fin
        Assert.Equal(ActionPanneWebView.InviterARelancer, pannes.Decider(GenrePanneWebView.Navigateur).Action);
    }

    [Fact]
    public void La_fenetre_est_glissante_les_anciennes_relances_ne_comptent_plus()
    {
        var h = new Horloge();
        var pannes = new PannesWebView(() => h.Maintenant);
        for (var i = 0; i < 3; i++) pannes.Decider(GenrePanneWebView.Rendu);
        h.Maintenant += PannesWebView.Fenetre;   // exactement 2 minutes plus tard : les trois sont sorties de la fenêtre
        Assert.Equal(ActionPanneWebView.Recharger, pannes.Decider(GenrePanneWebView.Rendu).Action);
    }

    [Fact]
    public void Juste_avant_la_fin_de_la_fenetre_la_limite_tient_encore()
    {
        var h = new Horloge();
        var pannes = new PannesWebView(() => h.Maintenant);
        for (var i = 0; i < 3; i++) pannes.Decider(GenrePanneWebView.Rendu);
        h.Maintenant += PannesWebView.Fenetre - TimeSpan.FromSeconds(1);
        Assert.Equal(ActionPanneWebView.InviterARelancer, pannes.Decider(GenrePanneWebView.Gpu).Action);
    }

    [Fact]
    public void Les_pannes_sans_suite_ne_comptent_pas_dans_la_limite()
    {
        var pannes = new PannesWebView(() => new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc));
        for (var i = 0; i < 10; i++) Assert.Equal(ActionPanneWebView.Rien, pannes.Decider(GenrePanneWebView.Utilitaire).Action);
        Assert.Equal(ActionPanneWebView.Recharger, pannes.Decider(GenrePanneWebView.Rendu).Action);
    }

    [Fact]
    public void Reessayer_remet_le_compteur_a_zero()
    {
        var pannes = new PannesWebView(() => new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc));
        for (var i = 0; i < 4; i++) pannes.Decider(GenrePanneWebView.Rendu);
        Assert.Equal(ActionPanneWebView.InviterARelancer, pannes.Decider(GenrePanneWebView.Rendu).Action);
        pannes.Reinitialiser();
        Assert.Equal(ActionPanneWebView.Recharger, pannes.Decider(GenrePanneWebView.Rendu).Action);
    }

    [Fact]
    public void Message_de_relance_selon_la_vente_gardee()
    {
        Assert.Equal(PannesWebView.MessageRelance, PannesWebView.MessagePourRelance(true));
        Assert.Equal(PannesWebView.MessageRelanceSansVente, PannesWebView.MessagePourRelance(false));
    }

    [Fact]
    public async Task Panier_mis_de_cote_au_rechargement_garde_son_motif_jusqu_a_la_reprise()
    {
        var panier = new PanierBascule();
        panier.Abonner(() => { panier.Garder(new object()); return Task.CompletedTask; });
        Assert.True(await panier.DemanderAsync(PannesWebView.MessageReprise));
        Assert.Equal(PannesWebView.MessageReprise, panier.Motif);
        Assert.NotNull(panier.Reprendre<object>());
        Assert.Null(panier.Motif);
        Assert.False(panier.EnAttente);
    }

    [Fact]
    public async Task Sans_panier_a_mettre_de_cote_aucun_motif_ne_reste()
    {
        var panier = new PanierBascule();
        panier.Abonner(() => Task.CompletedTask);   // Caisse ouverte mais vide
        Assert.False(await panier.DemanderAsync(PannesWebView.MessageReprise));
        Assert.Null(panier.Motif);
    }

    [Fact]
    public void Erreur_du_moteur_tombe_reconnue_meme_enveloppee_et_les_autres_non()
    {
        var interne = new InvalidOperationException("The WebView control is no longer valid because the browser process crashed. To work around this…");
        Assert.True(PannesWebView.EstErreurDeMoteurTombe(new System.Reflection.TargetInvocationException(interne)));
        Assert.False(PannesWebView.EstErreurDeMoteurTombe(new InvalidOperationException("Autre erreur")));
        Assert.False(PannesWebView.EstErreurDeMoteurTombe(new System.Runtime.InteropServices.COMException("sans pile", unchecked((int)0x8876086C))));
        Assert.False(PannesWebView.EstErreurDeMoteurTombe(null));
    }

    [Fact]
    public void Message_de_recreation_impossible_dit_ce_qui_reste_enregistre()
    {
        Assert.Contains("relancez le poste", PannesWebView.MessageRecreationImpossible);
        Assert.Contains("serveur", PannesWebView.MessageRecreationImpossible);
    }
}
