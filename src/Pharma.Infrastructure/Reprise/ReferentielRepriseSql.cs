using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Reprise;
using Pharma.Domain.Reprise;

namespace Pharma.Infrastructure.Reprise;

/// <summary>
/// Reconnaît des valeurs d'une ancienne base dans Pharma Officine : nomenclature nationale (nomenclature_produit, script 023)
/// et catalogue (produit, dci). Lecture seule ; les valeurs passent en paramètre, jamais dans le texte de la requête.
/// </summary>
public sealed class ReferentielRepriseSql(NpgsqlDataSource db) : IReferentielReprise
{
    // Désignation : son premier mot (4 lettres au moins) est le premier mot d'une marque ou d'une DCI de la nomenclature,
    // d'un nom commercial ou d'une DCI du catalogue (« PARACETAMOL 500 MG CP » → PARACETAMOL)
    private const string Requete = """
        WITH v AS (SELECT DISTINCT btrim(x) AS val FROM unnest(@valeurs::text[]) AS x WHERE btrim(x) <> ''),
        mots AS (
            SELECT split_part(upper(btrim(marque)), ' ', 1) AS mot FROM nomenclature_produit WHERE marque IS NOT NULL
            UNION SELECT split_part(upper(btrim(dci)), ' ', 1) FROM nomenclature_produit WHERE dci IS NOT NULL
            UNION SELECT split_part(upper(btrim(nom_commercial)), ' ', 1) FROM produit WHERE nom_commercial IS NOT NULL
            UNION SELECT split_part(upper(btrim(nom)), ' ', 1) FROM dci)
        SELECT 'designation', v.val FROM v JOIN mots m ON m.mot = split_part(upper(v.val), ' ', 1)
        WHERE length(m.mot) >= 4 AND v.val ~ '[[:alpha:]]'
        UNION ALL
        SELECT 'num_enregistrement', v.val FROM v
        WHERE EXISTS (SELECT 1 FROM nomenclature_produit n WHERE n.num_enregistrement = v.val)
           OR EXISTS (SELECT 1 FROM produit p WHERE p.num_enregistrement = v.val)
        UNION ALL
        SELECT 'code_barre', v.val FROM v
        WHERE v.val ~ '^[0-9]{8,14}$' AND EXISTS (SELECT 1 FROM produit p WHERE p.code_barre = v.val)
        """;

    public async Task<ReferentielReprise> ReconnaitreAsync(IReadOnlyCollection<string> valeurs, CancellationToken ct = default)
    {
        var designations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var numeros = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var codes = new HashSet<string>(StringComparer.Ordinal);
        await using var cmd = db.CreateCommand(Requete);
        cmd.Parameters.Add(new NpgsqlParameter("valeurs", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = valeurs.ToArray() });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var valeur = r.GetString(1);
            (r.GetString(0) switch { "designation" => designations, "num_enregistrement" => numeros, _ => codes }).Add(valeur);
        }
        return new ReferentielReprise(designations, numeros, codes);
    }
}
