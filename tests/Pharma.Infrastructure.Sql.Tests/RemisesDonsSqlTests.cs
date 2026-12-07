using Pharma.Application.Commun;
using Pharma.Application.Rapports;
using Pharma.Infrastructure.Lecture;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Patients bénéficiaires de remises ou de dons (RemisesDonsSql.BeneficiairesAsync) sur une vraie base : les filtres « type » et « caissier »
/// portent sur les mêmes ventes. Un don accordé par un collègue n'est jamais attribué au caissier choisi.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class RemisesDonsSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private Donnees D => copie.Donnees;

    private async Task<long> VenteAsync(long caissier, long patient, long lot, decimal remise, decimal don)
    {
        var v = await D.VenteValideeAsync(caissier, [new LigneEssai(lot, 1)], patient);
        await D.ExecuterAsync("UPDATE vente SET montant_remise = @r, montant_don = @d WHERE id = @id", ("r", remise), ("d", don), ("id", v.Id));
        return v.Id;
    }

    [FactSql]
    public async Task Le_type_et_le_caissier_portent_sur_les_memes_ventes_et_les_montants_sont_ceux_du_caissier_choisi()
    {
        var amel = await D.UtilisateurAsync();
        var samir = await D.UtilisateurAsync();
        var alpha = await D.PatientAsync();
        var lot = await D.LotAsync(await D.ProduitAsync(), 10);
        await VenteAsync(amel, alpha, lot, remise: 10m, don: 0m);   // Amel : une remise
        await VenteAsync(samir, alpha, lot, remise: 0m, don: 5m);   // Samir : un don
        await VenteAsync(samir, alpha, lot, remise: 0m, don: 0m);   // Samir : une vente sans réduction

        var sql = new RemisesDonsSql(copie.Source);
        var jour = await D.LireAsync<DateTime>("SELECT current_date::timestamp");
        var (du, au) = (DateOnly.FromDateTime(jour).AddDays(-1), DateOnly.FromDateTime(jour).AddDays(1));
        async Task<PatientBeneficiaire?> Alpha(string? type, long? caissier) =>
            (await sql.BeneficiairesAsync(new FiltreBeneficiaires(du, au, type, caissier), new DemandePage(1, 200))).Lignes.SingleOrDefault(b => b.PatientId == alpha);

        // Sans caissier : toutes les ventes du patient
        var tous = await Alpha(null, null);
        Assert.NotNull(tous);
        Assert.Equal((3, 10m, 5m), (tous.Ventes, tous.Remises, tous.Dons));

        // Amel n'a accordé aucun don, Samir aucune remise : le patient n'est pas listé
        Assert.Null(await Alpha("don", amel));
        Assert.Null(await Alpha("remise", samir));

        // Caissier choisi : montants, nombre de ventes et achats de ses ventes seulement
        var parAmel = await Alpha("remise", amel);
        Assert.NotNull(parAmel);
        Assert.Equal((1, 100m, 1, 10m, 0, 0m), (parAmel.Ventes, parAmel.Achats, parAmel.VentesRemise, parAmel.Remises, parAmel.VentesDon, parAmel.Dons));
        var parSamir = await Alpha(null, samir);
        Assert.NotNull(parSamir);
        Assert.Equal((2, 200m, 0, 0m, 1, 5m), (parSamir.Ventes, parSamir.Achats, parSamir.VentesRemise, parSamir.Remises, parSamir.VentesDon, parSamir.Dons));
    }

    [FactSql]
    public async Task L_activite_par_caissier_compte_ses_remises_et_ses_dons_et_un_caissier_sans_reduction_n_en_a_aucun()
    {
        // Ces nombres décident de la liste du filtre « caissier » des patients bénéficiaires (remises + dons > 0)
        var amel = await D.UtilisateurAsync();
        var samir = await D.UtilisateurAsync();
        var zohra = await D.UtilisateurAsync();
        var patient = await D.PatientAsync();
        var lot = await D.LotAsync(await D.ProduitAsync(), 10);
        await VenteAsync(amel, patient, lot, remise: 10m, don: 0m);
        await VenteAsync(amel, patient, lot, remise: 4m, don: 2m);    // remise et don sur la même vente
        await VenteAsync(samir, patient, lot, remise: 0m, don: 5m);
        await VenteAsync(zohra, patient, lot, remise: 0m, don: 0m);   // a vendu, sans remise ni don
        var annulee = await VenteAsync(zohra, patient, lot, remise: 50m, don: 0m);
        await D.ExecuterAsync("UPDATE vente SET statut = 'annulee' WHERE id = @id", ("id", annulee));   // une vente annulée ne compte pas

        var jour = await D.LireAsync<DateTime>("SELECT current_date::timestamp");
        var lignes = await new RemisesDonsSql(copie.Source).ParCaissierEtPosteAsync(DateOnly.FromDateTime(jour).AddDays(-1), DateOnly.FromDateTime(jour).AddDays(1));
        (int Ventes, int VentesRemise, decimal Remises, int VentesDon, decimal Dons) Total(long employe)
        {
            var l = lignes.Where(x => x.EmployeId == employe).ToList();
            return (l.Sum(x => x.Ventes), l.Sum(x => x.VentesRemise), l.Sum(x => x.Remises), l.Sum(x => x.VentesDon), l.Sum(x => x.Dons));
        }
        Assert.Equal((2, 2, 14m, 1, 2m), Total(amel));
        Assert.Equal((1, 0, 0m, 1, 5m), Total(samir));
        Assert.Equal((1, 0, 0m, 0, 0m), Total(zohra));
    }
}
