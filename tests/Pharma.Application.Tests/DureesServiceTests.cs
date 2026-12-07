using Pharma.Application.Commun;
using Pharma.Application.Rapports;
using Pharma.Domain.Rapports;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

/// <summary>
/// Durées de service à la caisse (2026-12-07, script 220) : durée totale (avec attente), durée sans attente, attente par motif ; noms des
/// caissiers réservés au titulaire.
/// </summary>
public class DureesServiceTests
{
    private static readonly PeriodeRapport Mois = PeriodeRapport.Calculer(TypePeriode.Mois, new DateOnly(2026, 12, 7));

    private sealed class Depot : IDureesService
    {
        public List<DureesCaissierPoste> Lignes { get; } = [];
        public List<DureesMotif> Motifs { get; } = [];
        public Task<IReadOnlyList<DureesCaissierPoste>> ParCaissierEtPosteAsync(DateOnly du, DateOnly au, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DureesCaissierPoste>>(Lignes);
        public Task<IReadOnlyList<DureesMotif>> ParMotifAsync(DateOnly du, DateOnly au, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DureesMotif>>(Motifs);
    }

    private static Depot Donnees()
    {
        var d = new Depot();
        // Amel, caisse 1 : 4 ventes mesurées, 1 200 s au total dont 400 s d'attente (2 ventes mises en attente, 400 s)
        d.Lignes.Add(new(2, "Amel", "Caisse 1", 4, 1200, 400, 2, 400));
        // Amel, caisse 2 : 1 vente mesurée de 100 s, sans attente
        d.Lignes.Add(new(2, "Amel", "Caisse 2", 1, 100, 0, 0, 0));
        // Samir, caisse 1 : aucune vente mesurée, mais 1 vente mise en attente 600 s (début inconnu : vente en attente d'avant la mise à jour)
        d.Lignes.Add(new(3, "Samir", "Caisse 1", 0, 0, 0, 1, 600));
        d.Motifs.AddRange([new("Patient revient payer", 2, 700), new("Produit manquant à commander", 1, 300), new("Jamais", 0, 0)]);
        return d;
    }

    [Fact]
    public async Task Sans_le_droit_des_rapports_refus()
    {
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => new ObtenirDureesService(Donnees(), new DroitsFactices(Permissions.CaisseVendre)).ExecuterAsync(Mois, 7));
        Assert.Equal(Permissions.RapportsVentes, e.Permission);
    }

    [Fact]
    public async Task Titulaire_moyennes_avec_et_sans_attente_par_caissier_par_poste_et_par_motif()
    {
        var r = await new ObtenirDureesService(Donnees(), new DroitsFactices(Permissions.RapportsVentes) { Titulaire = true }).ExecuterAsync(Mois, 7);

        // Amel : 5 ventes, 1 300 s au total (260 s), 900 s sans attente (180 s), 2 mises en attente de 200 s en moyenne
        Assert.Equal(new LigneDurees("Amel", 2, 5, 260, 180, 2, 200), r.ParCaissier![0]);
        // Samir : rien de mesuré, mais son attente est comptée
        Assert.Equal(new LigneDurees("Samir", 3, 0, null, null, 1, 600), r.ParCaissier[1]);
        Assert.Equal(new LigneDurees("Caisse 1", null, 4, 300, 200, 3, 333), r.ParPoste[0]);
        Assert.Equal(new LigneDurees("Caisse 2", null, 1, 100, 100, 0, null), r.ParPoste[1]);
        Assert.Equal(new LigneDurees("Total", null, 5, 260, 180, 3, 333), r.Total);
        Assert.Equal([new LigneMotifAttente("Patient revient payer", 2, 350), new LigneMotifAttente("Produit manquant à commander", 1, 300)], r.ParMotif);
        Assert.False(r.NomsReserves);
    }

    [Fact]
    public async Task Autre_employe_jamais_de_nom_de_caissier()
    {
        var r = await new ObtenirDureesService(Donnees(), new DroitsFactices(Permissions.RapportsVentes)).ExecuterAsync(Mois, 7);
        Assert.Null(r.ParCaissier);
        Assert.True(r.NomsReserves);
        Assert.Equal(2, r.ParPoste.Count);
        Assert.Equal(2, r.ParMotif.Count);
    }

    [Fact]
    public void Une_attente_plus_longue_que_la_duree_totale_ne_rend_jamais_une_duree_negative()
    {
        var l = ObtenirDureesService.Moyennes("x", null, [new(1, "x", "p", 1, 50, 80, 1, 80)]);
        Assert.Equal(0, l.MoyenneSansAttente);
    }
}
