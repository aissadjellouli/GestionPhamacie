using Npgsql;
using Pharma.Infrastructure.Reprise;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Reprise : valeurs d'une ancienne base retrouvées dans la nomenclature nationale (script 023) sur une copie jetable : désignation
/// par le premier mot d'une marque ou d'une DCI, n° d'enregistrement ; un nom de patient n'est pas une désignation.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class ReferentielRepriseSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    [FactSql]
    public async Task Designations_et_numeros_de_la_nomenclature_reconnus()
    {
        await using (var cx = await copie.Source.OpenConnectionAsync())
        {
            await using var cmd = new NpgsqlCommand("""
                WITH v AS (INSERT INTO nomenclature_version (libelle, fichier, en_vigueur, non_renouveles, retraits, utilisateur_id)
                           SELECT 'Essai reprise', 'essai.xlsx', 1, 0, 0, min(id) FROM utilisateur RETURNING id)
                INSERT INTO nomenclature_produit (version_id, situation, num_enregistrement, dci, marque)
                SELECT v.id, 'en_vigueur', 'ESSAI/REPRISE/001', 'ZZESSAIDCI', 'ZZESSAIMARQUE FORT' FROM v
                """, cx);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        var r = await new ReferentielRepriseSql(copie.Source).ReconnaitreAsync(
            ["ZZESSAIMARQUE 500 MG CP", "zzessaidci 1 g", "ESSAI/REPRISE/001", "ZZPATIENTINCONNU", "ESSAI/REPRISE/999", "12"]);

        Assert.Equal(["zzessaidci 1 g", "ZZESSAIMARQUE 500 MG CP"], r.Designations.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(["ESSAI/REPRISE/001"], r.NumerosEnregistrement);
        Assert.Empty(r.CodesBarres);
    }
}
