using Npgsql;
using Pharma.Application.Ordonnances;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Ordonnances;

/// <summary>
/// Rapprochement tolérant aux fautes d'OCR (pg_trgm), avec un bonus quand le dosage du produit figure dans la ligne. À score égal, le
/// nom complet le plus ressemblant passe devant (ex. « Metformine 850 mg (Labo A) » prescrit, même en rupture : l'équivalent sera
/// proposé ensuite). Depuis le 2026-12-16, le **premier mot** de la ligne (le nom écrit par le médecin) doit ressembler au premier mot du
/// nom commercial ou de la DCI : un mot quelconque de la ligne ne suffit plus (« CABINET MEDICAL » donnait MEDICAINE). Le nom complet
/// ne compte que si son premier mot ressemble déjà un peu à celui de la ligne. Une DCI de plusieurs mots est comparée en entier (revue
/// du 2026-12-16 : « ACIDE FOLIQUE » ne donne plus l'acide valproïque).
/// </summary>
public sealed class RapprochementSql(NpgsqlDataSource db) : IRapprochementCatalogue
{
    private const string Sql = """
        WITH m AS (SELECT lower(split_part(btrim($1), ' ', 1)) AS premier,
                          lower(replace($1, ' ', '')) AS colle,
                          ' ' || regexp_replace(lower($1), '[^0-9,./]+', ' ', 'g') || ' ' AS nombres),
        c AS (
            SELECT p.id, p.nom_commercial, d.nom AS dci, p.dosage, p.forme, p.prix_public,
                   p.classe,
                   -- Dosage écrit sur la ligne : « 5MG/80MG » tel quel, ou son nombre seul (« CRESTOR 20 », « GLUCOPHAGE 850 »)
                   COALESCE(p.dosage IS NOT NULL AND (
                       position(lower(replace(p.dosage, ' ', '')) IN m.colle) > 0
                       OR (regexp_replace(lower(p.dosage), '[^0-9,./]+', '', 'g') <> ''
                           AND m.nombres LIKE '% ' || regexp_replace(lower(p.dosage), '[^0-9,./]+', '', 'g') || ' %')), false) AS dosage_lu,
                   GREATEST(
                       similarity(lower(split_part(p.nom_commercial, ' ', 1)), m.premier),
                       CASE WHEN similarity(lower(split_part(p.nom_commercial, ' ', 1)), m.premier) >= 0.3
                            THEN word_similarity(lower(p.nom_commercial), lower($1)) ELSE 0 END,
                       -- DCI : premier mot ressemblant, puis la DCI entière (« ACIDE FOLIQUE » : pas tous les « acide … », revue du 2026-12-16)
                       COALESCE(CASE WHEN similarity(lower(split_part(d.nom, ' ', 1)), m.premier) >= 0.3
                                     THEN LEAST(similarity(lower(split_part(d.nom, ' ', 1)), m.premier),
                                                word_similarity(lower(d.nom), lower($1))) ELSE 0 END, 0)) AS ressemblance,
                   word_similarity(lower(p.nom_commercial), lower($1)) AS ressemblance_nom
            FROM produit p
            CROSS JOIN m
            LEFT JOIN dci d          ON d.id = p.dci_id
            WHERE p.actif
        )
        SELECT id, nom_commercial, dci, dosage, forme, prix_public, stock, classe, score::float8
        FROM c
        CROSS JOIN LATERAL (SELECT LEAST(1.0, c.ressemblance + CASE WHEN c.dosage_lu THEN 0.15 ELSE 0 END) AS score) s
        -- Stock vendable (même calcul que v_etat_stock), lu pour les seuls produits retenus
        CROSS JOIN LATERAL (SELECT COALESCE(sum(l.quantite_disponible), 0)::int AS stock FROM lot l
                            WHERE l.produit_id = c.id AND l.date_peremption > current_date AND NOT l.bloque) e
        WHERE score >= $3
        -- À score égal (nom déjà ressemblant à 1), le dosage écrit départage : il n'est plus perdu dans le plafond du score
        ORDER BY score DESC, dosage_lu DESC, ressemblance_nom DESC, stock DESC, nom_commercial
        LIMIT $2
        """;

    public async Task<IReadOnlyList<ProduitCandidat>> RapprocherAsync(string texte, int limite, double scoreMinimal, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(Sql);
        cmd.Parameters.AddWithValue(texte);
        cmd.Parameters.AddWithValue(limite);
        cmd.Parameters.AddWithValue(scoreMinimal);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<ProduitCandidat>();
        while (await r.ReadAsync(ct))
            liste.Add(new ProduitCandidat(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetDecimal(5), r.GetInt32(6),
                CodesMetier.ClasseDepuisCode(r.GetString(7)), Math.Round(r.GetDouble(8), 2)));
        return liste;
    }
}
