using Pharma.Application.Reseau;
using Pharma.Infrastructure.Reseau;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Réseau d'officines, socle (lot RS1, script 178) : lecture des trois cercles et de la localisation, enregistrement tout ou rien,
/// cercle inchangé jamais réécrit (rien ne part au serveur central), contraintes de la base reprises (quantité exacte hors groupe refusée).
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class ReseauSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    [FactSql]
    public async Task Lecture_enregistrement_et_cercle_inchange_non_reecrit()
    {
        var sql = new ReseauSql(copie.Source);
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var lu = await sql.LireAsync();
        Assert.Equal(CerclesReseau.Tous, lu.Adhesions.Select(a => a.Cercle));
        Assert.True(await sql.WilayaConnueAsync("16"));
        Assert.False(await sql.WilayaConnueAsync("99"));
        Assert.False(string.IsNullOrWhiteSpace(await sql.NomWilayaAsync("16")));   // nom lu au référentiel (« 16 · nom » dans les messages)
        Assert.Null(await sql.NomWilayaAsync("99"));

        var avant = await DatesAsync();
        var nouveau = new ReglagesReseau(new LocalisationPharmacie("16", "Alger-Centre", "12, rue Didouche Mourad"),
            lu.Adhesions.Select(a => a.Cercle == CerclesReseau.Groupe ? a with { Actif = true, PlafondBoites = 4 } : a).ToList());
        await sql.EnregistrerAsync(nouveau, utilisateur);

        var relu = await sql.LireAsync();
        Assert.Equal(nouveau.Localisation, relu.Localisation);
        Assert.Equal(nouveau.Adhesions, relu.Adhesions);
        var apres = await DatesAsync();
        Assert.NotEqual(avant[CerclesReseau.Groupe], apres[CerclesReseau.Groupe]);
        Assert.Equal(avant[CerclesReseau.Zone], apres[CerclesReseau.Zone]);   // inchangé : pas réécrit, rien de plus au central
    }

    [FactSql]
    public async Task Quantite_exacte_hors_groupe_refusee_par_la_base_et_rien_n_est_enregistre()
    {
        var sql = new ReseauSql(copie.Source);
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var lu = await sql.LireAsync();
        var faux = new ReglagesReseau(new LocalisationPharmacie("31", null, null, null),
            lu.Adhesions.Select(a => a.Cercle == CerclesReseau.Zone ? a with { Niveau = NiveauxReseau.Quantite } : a).ToList());
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => sql.EnregistrerAsync(faux, utilisateur));
        Assert.NotEqual("31", (await sql.LireAsync()).Localisation.WilayaCode);   // tout ou rien
    }

    private async Task<Dictionary<string, DateTime>> DatesAsync()
    {
        var res = new Dictionary<string, DateTime>();
        await using var cmd = copie.Source.CreateCommand("SELECT cercle, modifie_le FROM reseau_adhesion");
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) res[r.GetString(0)] = r.GetDateTime(1);
        return res;
    }
}
