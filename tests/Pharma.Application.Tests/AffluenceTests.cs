using Pharma.Application.Commun;
using Pharma.Application.Rapports;
using Pharma.Domain.Rapports;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

/// <summary>
/// Horaires d'affluence (2026-12-06) : moyenne de ventes par heure pour un jour type de la semaine, jours sans vente non comptés, heure de
/// pointe et heure creuse de chaque jour ; même droit que les rapports.
/// </summary>
public class AffluenceTests
{
    // Décembre 2026 : le 7 et le 14 sont des lundis, le 8 un mardi
    private static readonly DateOnly Lundi7 = new(2026, 12, 7), Lundi14 = new(2026, 12, 14), Mardi8 = new(2026, 12, 8);
    private static readonly PeriodeRapport Mois = PeriodeRapport.Calculer(TypePeriode.Mois, Lundi7);

    [Fact]
    public async Task Sans_le_droit_des_rapports_l_affluence_est_refusee_sans_lecture()
    {
        var depot = new RapportsEnMemoire();
        var cas = new ObtenirAffluence(depot, new RemisesDonsEnMemoire(), new DroitsFactices(Permissions.CaisseVendre));
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(Mois, null, null, 7));
        Assert.Equal(Permissions.RapportsVentes, e.Permission);
        Assert.Null(depot.Demande);
    }

    [Fact]
    public async Task La_periode_demandee_est_celle_du_rapport()
    {
        var depot = new RapportsEnMemoire();
        depot.ParHeure.Add(new VentesHeure(Lundi7, 9, 4));
        var a = await new ObtenirAffluence(depot, new RemisesDonsEnMemoire(), new DroitsFactices(Permissions.RapportsVentes)).ExecuterAsync(Mois, null, null, 7);
        Assert.Equal((Mois.Du, Mois.Au), depot.Demande);
        Assert.Equal(4, a.Ventes);
    }

    [Fact]
    public async Task Le_titulaire_filtre_par_caissier_et_par_poste_et_recoit_les_listes()
    {
        var (depot, activite) = (new RapportsEnMemoire(), new RemisesDonsEnMemoire());
        activite.Lignes.AddRange([new(3, "Samir", "Caisse 2", 5, 0, 0, 0, 0), new(2, "Amel", "Caisse 1", 4, 0, 0, 0, 0), new(2, "Amel", "", 1, 0, 0, 0, 0)]);
        var a = await new ObtenirAffluence(depot, activite, new DroitsFactices(Permissions.RapportsVentes) { Titulaire = true })
            .ExecuterAsync(Mois, 2, "  Caisse 1 ", 7);
        Assert.Equal((2L, "Caisse 1"), depot.FiltreHeures);
        Assert.Equal(["Amel", "Samir"], a.Caissiers!.Select(c => c.Nom));
        Assert.Equal(["Caisse 1", "Caisse 2"], a.Postes);   // la vente sans session de caisse n'est pas un poste
        Assert.False(a.NomsReserves);
    }

    [Fact]
    public async Task Un_autre_employe_ne_filtre_ni_ne_voit_les_caissiers_mais_garde_les_postes()
    {
        var (depot, activite) = (new RapportsEnMemoire(), new RemisesDonsEnMemoire());
        activite.Lignes.Add(new(2, "Amel", "Caisse 1", 4, 0, 0, 0, 0));
        var a = await new ObtenirAffluence(depot, activite, new DroitsFactices(Permissions.RapportsVentes)).ExecuterAsync(Mois, 2, "Caisse 1", 7);
        Assert.Equal((null, "Caisse 1"), depot.FiltreHeures);
        Assert.Empty(a.Caissiers!);
        Assert.Equal(["Caisse 1"], a.Postes);
        Assert.True(a.NomsReserves);
    }

    [Fact]
    public void Moyenne_par_jour_type_les_jours_sans_vente_ne_comptent_pas()
    {
        // Deux lundis ouverts sur les quatre du mois : 9 h → 4 puis 7 ventes, 10 h → 3 ventes un seul lundi
        var a = ObtenirAffluence.Calculer(Mois, [
            new(Lundi7, 9, 4), new(Lundi14, 9, 7), new(Lundi7, 10, 3), new(Mardi8, 11, 5)]);

        Assert.Equal((9, 11), (a.HeureDebut, a.HeureFin));
        Assert.Equal(19, a.Ventes);
        var lundi = a.Jours[0];
        Assert.Equal((1, 2, 14), (lundi.Jour, lundi.JoursComptes, lundi.Ventes));
        Assert.Equal([5.5m, 1.5m, 0m], lundi.Moyennes);
        var mardi = a.Jours[1];
        Assert.Equal(1, mardi.JoursComptes);
        Assert.Equal([0m, 0m, 5m], mardi.Moyennes);
        Assert.Equal(5.5m, a.Max);
        // Mercredi à dimanche : aucune vente, ligne présente et vide
        Assert.Equal(7, a.Jours.Count);
        Assert.All(a.Jours.Skip(2), j => Assert.Equal((0, 0, null, null), (j.JoursComptes, j.Ventes, j.HeurePointe, j.HeureCreuse)));
        Assert.All(a.Jours, j => Assert.Equal(3, j.Moyennes.Count));
    }

    [Fact]
    public void Pointe_et_creux_du_jour_le_creux_reste_dans_la_plage_d_activite()
    {
        // Lundi : 9 h (2), 10 h (8), 11 h (aucune vente), 12 h (8), 13 h (3) ; mardi ouvre la grille de 7 h à 20 h
        var a = ObtenirAffluence.Calculer(Mois, [
            new(Lundi7, 9, 2), new(Lundi7, 10, 8), new(Lundi7, 12, 8), new(Lundi7, 13, 3), new(Mardi8, 7, 1), new(Mardi8, 20, 1)]);

        var lundi = a.Jours[0];
        Assert.Equal(10, lundi.HeurePointe);   // égalité avec 12 h : la première
        Assert.Equal(11, lundi.HeureCreuse);   // heure sans vente AU MILIEU de la journée, jamais 7 h ni 20 h (officine fermée ce jour-là)
        // Mardi : mêmes moyennes à 7 h et 20 h, mais des heures vides entre les deux
        Assert.Equal((7, 8), (a.Jours[1].HeurePointe, a.Jours[1].HeureCreuse));
    }

    [Fact]
    public void Pointe_et_creux_compares_avant_l_arrondi_sur_une_longue_periode()
    {
        // 50 lundis : 10 h = 51 ventes (1,02), 11 h = 52 ventes (1,04), 12 h = 50 ventes (1,00) : toutes affichées « 1 » après arrondi
        var ventes = new List<VentesHeure>();
        for (var s = 0; s < 50; s++)
        {
            var lundi = Lundi7.AddDays(-7 * s);
            ventes.Add(new(lundi, 10, s == 0 ? 2 : 1));
            ventes.Add(new(lundi, 11, s == 0 ? 3 : 1));
            ventes.Add(new(lundi, 12, 1));
        }
        var jour = ObtenirAffluence.Calculer(Mois, ventes).Jours[0];
        Assert.All(jour.Moyennes, m => Assert.Equal(1.0m, m));
        Assert.Equal((11, 12), (jour.HeurePointe, jour.HeureCreuse));   // sans cela : 10 h (la première) et aucun creux
    }

    [Fact]
    public void Pas_de_creux_si_l_activite_du_jour_couvre_moins_de_trois_heures_ou_est_uniforme()
    {
        var court = ObtenirAffluence.Calculer(Mois, [new(Lundi7, 9, 2), new(Lundi7, 10, 5)]);
        Assert.Equal((10, null), (court.Jours[0].HeurePointe, court.Jours[0].HeureCreuse));

        var uniforme = ObtenirAffluence.Calculer(Mois, [new(Lundi7, 9, 3), new(Lundi7, 10, 3), new(Lundi7, 11, 3)]);
        Assert.Equal((9, null), (uniforme.Jours[0].HeurePointe, uniforme.Jours[0].HeureCreuse));
    }

    [Fact]
    public void Periode_sans_vente_grille_vide_sans_erreur()
    {
        var a = ObtenirAffluence.Calculer(Mois, []);
        Assert.Equal((0, 0m), (a.Ventes, a.Max));
        Assert.Equal(7, a.Jours.Count);
        Assert.All(a.Jours, j => Assert.Empty(j.Moyennes));
    }

    [Theory]
    [InlineData(2026, 12, 7, 1)]   // lundi
    [InlineData(2026, 12, 11, 5)]  // vendredi
    [InlineData(2026, 12, 13, 7)]  // dimanche
    public void Jours_de_la_semaine_numerotes_du_lundi_au_dimanche(int annee, int mois, int jour, int attendu) =>
        Assert.Equal(attendu, ObtenirAffluence.JourSemaine(new DateOnly(annee, mois, jour)));
}
