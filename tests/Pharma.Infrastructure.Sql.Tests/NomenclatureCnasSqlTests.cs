using Npgsql;
using Pharma.Application.Chifa;
using Pharma.Application.Commun;
using Pharma.Infrastructure.Chifa;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Nomenclature CNAS (scripts 203 à 205, décisions du titulaire du 2026-12-01) sur une copie jetable : lien incertain calculé (fabriqué en
/// Algérie, absent des factures, rapproché par DCI et marque), filtre laboratoire, validation groupée (comptage puis application, liens
/// incertains jamais touchés).
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class NomenclatureCnasSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    [FactSql]
    public async Task Lien_incertain_filtre_laboratoire_et_validation_groupee()
    {
        string incertain, aValider;
        await using (var cx = await copie.Source.OpenConnectionAsync())
        {
            async Task<string> Code(string sql) { await using var c = new NpgsqlCommand(sql, cx); return (string)(await c.ExecuteScalarAsync())!; }
            incertain = await Code("SELECT code FROM nomenclature_cnas WHERE statut_deduit IS NULL AND niveau_correspondance = 'dci_marque' ORDER BY code LIMIT 1");
            aValider = await Code("SELECT code FROM nomenclature_cnas WHERE a_valider AND niveau_correspondance = 'dci_marque_dosage' ORDER BY code LIMIT 1");
            // Nomenclature nationale fictive de ces deux n° d'enregistrement : fabriqués en Algérie, laboratoire d'essai
            await using var cmd = new NpgsqlCommand("""
                WITH v AS (INSERT INTO nomenclature_version (libelle, fichier, en_vigueur, non_renouveles, retraits, utilisateur_id)
                           SELECT 'Essai CNAS', 'essai.xlsx', 2, 0, 0, min(id) FROM utilisateur RETURNING id)
                INSERT INTO nomenclature_produit (version_id, situation, num_enregistrement, pays, laboratoire)
                SELECT v.id, 'en_vigueur', n.num_enregistrement, 'ALGERIE', 'LABO ESSAI CNAS' FROM v, nomenclature_cnas n WHERE n.code IN ($1, $2)
                """, cx);
            cmd.Parameters.AddWithValue(incertain);
            cmd.Parameters.AddWithValue(aValider);
            Assert.Equal(2, await cmd.ExecuteNonQueryAsync());
        }
        var sql = new NomenclatureCnasSql(copie.Source);
        var page = new DemandePage(1, 50);

        var incertains = await sql.ListerAsync(new FiltreNomenclatureCnas(null, FiltreNomenclatureCnas.LienIncertain, "labo essai"), page);
        Assert.Equal([incertain], incertains.Lignes.Select(c => c.Code));
        Assert.True(incertains.Lignes[0].LienIncertain);
        Assert.Equal("LABO ESSAI CNAS", incertains.Lignes[0].Laboratoire);
        Assert.True((await sql.SyntheseAsync()).LiensIncertains >= 1);

        // Tout le filtre « tous » du laboratoire : 2 codes affichés, 1 seul touché (le lien incertain est exclu)
        var tous = new FiltreNomenclatureCnas(null, FiltreNomenclatureCnas.Tous, "LABO ESSAI");
        Assert.Equal(2, (await sql.ListerAsync(tous, page)).Total);
        var simule = await sql.LotAsync(tous, null, true, appliquer: false, 1);
        Assert.Equal([aValider], simule.Codes);
        Assert.True((await sql.LireAsync(aValider))!.AValider);   // simulé : rien n'a changé

        var fait = await sql.LotAsync(tous, null, true, appliquer: true, 1);
        Assert.Equal(1, fait.Nombre);
        var lu = (await sql.LireAsync(aValider))!;
        Assert.True(lu.Majorable20 && !lu.AValider && lu.ValideLe is not null);
        Assert.False((await sql.LireAsync(incertain))!.Majorable20);

        // Page restreinte à des codes : seuls ceux-là
        Assert.Equal(0, (await sql.LotAsync(tous, [incertain], false, appliquer: false, 1)).Nombre);
    }
}
