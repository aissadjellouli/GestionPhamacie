using Pharma.Application.Caisse;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests;

internal sealed class AttenteEnMemoire : IVentesEnAttente
{
    /// <summary>Vente en attente factice ; ReprisePoste / Reservee : réservation de la reprise (script 176), Reservee = false : réservation passée.</summary>
    internal sealed class Panier
    {
        public long Id; public string Poste = ""; public string Contenu = ""; public string Libelle = ""; public string? ReprisePoste; public bool Reservee;
    }
    public List<Panier> Paniers { get; } = [];
    public Dictionary<long, MotifAttente?> Motifs { get; } = [];
    public int MaxRecu { get; private set; }
    public TimeSpan? DureeRecue { get; private set; }
    private static VenteEnAttente Vue(Panier p) => new(p.Id, p.Libelle, 1, 0, "E", DateTime.UtcNow, Poste: p.Poste);
    public Task<IReadOnlyList<VenteEnAttente>> ListerAsync(string poste, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<VenteEnAttente>>(Paniers.Where(p => p.Poste == poste).Select(Vue).ToList());
    public Task<IReadOnlyList<VenteEnAttente>> ListerToutesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<VenteEnAttente>>(Paniers.Where(p => !p.Reservee).Select(Vue).ToList());
    public Task<long> EnregistrerAsync(string poste, long u, string l, int n, decimal t, string c, MotifAttente? motif, CancellationToken ct = default,
        int maxParPoste = int.MaxValue, long? repriseDe = null)
    {
        MaxRecu = maxParPoste;
        if (Paniers.FirstOrDefault(p => p.Id == repriseDe && p.ReprisePoste == poste) is { } remise)
        {
            (remise.Poste, remise.Contenu, remise.ReprisePoste, remise.Reservee) = (poste, c, null, false);
            if (motif is not null) Motifs[remise.Id] = motif;
            return Task.FromResult(remise.Id);
        }
        var id = Paniers.Count == 0 ? 1L : Paniers.Max(p => p.Id) + 1;
        Paniers.Add(new Panier { Id = id, Poste = poste, Contenu = c, Libelle = l });
        Motifs[id] = motif;
        return Task.FromResult(id);
    }
    public Task<string?> ReprendreAsync(long id, string poste, TimeSpan duree, CancellationToken ct = default)
    {
        DureeRecue = duree;
        var p = Paniers.FirstOrDefault(x => x.Id == id && !x.Reservee);
        if (p is null) return Task.FromResult<string?>(null);
        (p.ReprisePoste, p.Reservee) = (poste, true);
        return Task.FromResult<string?>(p.Contenu);
    }
    public Task<bool> ProlongerAsync(long id, string poste, TimeSpan duree, CancellationToken ct = default)
    {
        var p = Paniers.FirstOrDefault(x => x.Id == id && x.ReprisePoste == poste);
        if (p is not null) p.Reservee = true;
        return Task.FromResult(p is not null);
    }
    public Task<decimal?> TerminerAsync(long id, string poste, CancellationToken ct = default) =>
        Task.FromResult(Paniers.RemoveAll(x => x.Id == id && x.ReprisePoste == poste) > 0 ? (decimal?)1250m : null);
    public Task<decimal?> SupprimerAsync(long id, string poste, CancellationToken ct = default) =>
        Task.FromResult(Paniers.RemoveAll(x => x.Id == id && !x.Reservee) > 0 ? (decimal?)1250m : null);
}

public class VentesEnAttenteTests
{
    [Fact]
    public async Task Mise_en_attente_puis_reprise_une_seule_fois()
    {
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire());
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 2, 470, "{\"a\":1}");
        Assert.Equal("{\"a\":1}", await gerer.ReprendreAsync(id, "Caisse 1"));
        // Un collègue qui clique en même temps ne la récupère pas une seconde fois
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.ReprendreAsync(id, "Caisse 1"));
    }

    [Fact]
    public async Task Un_autre_poste_voit_et_reprend_la_vente_qui_disparait_alors_de_tous_les_postes()
    {
        // Décision du titulaire (2026-11-29) : toutes les ventes en attente se reprennent depuis n'importe quel poste
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire());
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 120, "{\"b\":2}");
        var vue = Assert.Single(await gerer.ListerAsync("Caisse 2"));
        Assert.Equal("Caisse 1", vue.Poste);
        Assert.Equal("{\"b\":2}", await gerer.ReprendreAsync(id, "Caisse 2"));
        Assert.Empty(await gerer.ListerAsync("Caisse 1"));
        Assert.Empty(await gerer.ListerAsync("Caisse 2"));
        // Déjà reprise : le poste d'origine ne la récupère pas une seconde fois
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.ReprendreAsync(id, "Caisse 1"));
        // Remise en attente depuis Caisse 2 : elle réapparaît partout, rattachée à Caisse 2
        await gerer.MettreEnAttenteAsync("Caisse 2", 5, null, 1, 120, "{\"b\":2}");
        Assert.Equal("Caisse 2", Assert.Single(await gerer.ListerAsync("Caisse 1")).Poste);
    }

    [Fact]
    public async Task Une_vente_en_attente_s_annule_depuis_n_importe_quel_poste_une_seule_fois()
    {
        // Décision du titulaire (2026-11-29) : × à côté de « Reprendre » sur toutes les ventes, avec confirmation
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire());
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 120, "{}");
        await gerer.SupprimerAsync(id, "Caisse 2", 5);
        Assert.Empty(await gerer.ListerAsync("Caisse 1"));
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.SupprimerAsync(id, "Caisse 1", 5));
    }

    [Fact]
    public async Task Panier_vide_poste_inconnu_ou_trop_de_ventes_refuses()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 0, 0, "{}"));
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.MettreEnAttenteAsync(" ", 5, null, 1, 0, "{}"));
        for (var i = 0; i < GererVentesEnAttente.MaxParPoste; i++) await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{}");
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{}"));
    }

    // ---- Script 176 : la reprise réserve la vente (décisions du titulaire du 2026-11-29) ----

    [Fact]
    public async Task Reprise_reservee_15_minutes_masquee_partout_et_abandon_refuse_pendant_la_reprise()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{\"c\":3}");
        Assert.Equal("{\"c\":3}", await gerer.ReprendreAsync(id, "Caisse 2"));
        Assert.Equal(TimeSpan.FromMinutes(15), stock.DureeRecue);
        Assert.Equal(GererVentesEnAttente.DureeReservation, stock.DureeRecue);
        Assert.Empty(await gerer.ListerAsync("Caisse 1"));
        // La vente n'est pas supprimée : elle est tenue par Caisse 2 ; personne ne l'abandonne ni ne la reprend pendant ce temps
        Assert.Single(stock.Paniers);
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.SupprimerAsync(id, "Caisse 1", 5));
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.ReprendreAsync(id, "Caisse 3"));
        Assert.True(await gerer.ProlongerAsync(id, "Caisse 2"));
        Assert.False(await gerer.ProlongerAsync(id, "Caisse 3"));
    }

    [Fact]
    public async Task Vente_reprise_non_finalisee_revient_partout_avec_son_nom_d_origine_et_le_panier_modifie()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{\"c\":3}");
        await gerer.ReprendreAsync(id, "Caisse 2");
        // Remise en attente depuis Caisse 2 (bouton, sortie de la Caisse, changement d'utilisateur) : la même vente revient partout
        var remise = await gerer.MettreEnAttenteAsync("Caisse 2", 6, "Vente de 10:42", 2, 240, "{\"c\":4}", repriseDe: id);
        Assert.Equal(id, remise);
        var vue = Assert.Single(await gerer.ListerAsync("Caisse 3"));
        Assert.Equal(("Patient fictif", "Caisse 2"), (vue.Libelle, vue.Poste));
        Assert.Equal("{\"c\":4}", stock.Paniers.Single().Contenu);
    }

    [Fact]
    public async Task Poste_qui_ne_tient_plus_la_vente_la_remet_en_attente_comme_une_nouvelle_rien_n_est_perdu()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.ReprendreAsync(id, "Caisse 2");
        // Réservation passée (Caisse 2 muette) puis reprise par Caisse 3 : Caisse 2 ne la tient plus
        stock.Paniers.Single().Reservee = false;
        await gerer.ReprendreAsync(id, "Caisse 3");
        var nouvelle = await gerer.MettreEnAttenteAsync("Caisse 2", 6, "Vente de 10:42", 1, 120, "{\"x\":1}", repriseDe: id);
        Assert.NotEqual(id, nouvelle);
        Assert.Equal(2, stock.Paniers.Count);
    }

    [Fact]
    public async Task Vente_reprise_encaissee_ou_annulee_disparait_pour_de_bon()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.ReprendreAsync(id, "Caisse 2");
        Assert.False(await gerer.TerminerAsync(id, "Caisse 1"));   // seul le poste qui la tient la termine
        Assert.True(await gerer.TerminerAsync(id, "Caisse 2"));
        Assert.Empty(stock.Paniers);
        Assert.Empty(await gerer.ListerAsync("Caisse 1"));
    }

    [Fact]
    public async Task Les_annulations_sont_inscrites_au_journal_des_actions_avec_le_poste_et_le_montant_sans_le_nom_du_patient()
    {
        // Demande du titulaire (2026-11-29) : annulation par le × de la liste et par le retrait du dernier produit après reprise
        var journal = new JournalEspion();
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire(), journal: journal);
        var parListe = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.SupprimerAsync(parListe, "Caisse 2", 7);
        var parRetrait = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.ReprendreAsync(parRetrait, "Caisse 3");
        Assert.True(await gerer.TerminerAsync(parRetrait, "Caisse 3", annulee: true, utilisateurId: 8));
        // Encaissement : pas une annulation, rien au journal
        var encaissee = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.ReprendreAsync(encaissee, "Caisse 3");
        Assert.True(await gerer.TerminerAsync(encaissee, "Caisse 3"));

        Assert.Equal([GererVentesEnAttente.ActionAnnulee, GererVentesEnAttente.ActionAnnulee], journal.Actions);
        Assert.Equal(("Caisse 2", "liste"), ((string?)journal.Details[0]["poste"], (string?)journal.Details[0]["facon"]));
        Assert.Equal(("Caisse 3", "dernier_produit_retire"), ((string?)journal.Details[1]["poste"], (string?)journal.Details[1]["facon"]));
        Assert.DoesNotContain(journal.Details.SelectMany(d => d.Values), v => v is string s && s.Contains("Patient"));
        // Annulation sans employé connu : refusée (rien ne s'efface sans auteur)
        var sansAuteur = await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 120, "{}");
        await gerer.ReprendreAsync(sansAuteur, "Caisse 3");
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.TerminerAsync(sansAuteur, "Caisse 3", annulee: true));
    }

    [Fact]
    public async Task La_vente_reprise_remise_en_attente_ne_compte_pas_deux_fois_dans_la_borne_du_poste()
    {
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire());
        var ids = new List<long>();
        for (var i = 0; i < GererVentesEnAttente.MaxParPoste; i++) ids.Add(await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{}"));
        await gerer.ReprendreAsync(ids[0], "Caisse 1");
        Assert.Equal(ids[0], await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{\"y\":1}", repriseDe: ids[0]));
    }
}
