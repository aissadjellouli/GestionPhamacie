using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Pharma.Cloud.Api.Reception;
using Pharma.Shared;

namespace Pharma.Cloud.Api.Materiel;

/// <summary>
/// Service matériel, lot 5 (script central 108) : écran « Matériel et service » du poste. Officine = celle du certificat (posée par l'API puis
/// revérifiée par la base), jamais un champ de la demande. Toutes les règles (offre proposée, cloisonnement, limites, contrôles de forme) sont
/// dans les fonctions cloud_poste_materiel_* ; ce code ne fait que les appeler. Prix de vente seulement.
/// </summary>
public static class MaterielPoste
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Offre, parc et suivi, lus dans la même transaction.</summary>
    public static async Task<EtatMaterielDto> EtatAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var offre = new List<ElementOffreMaterielDto>();
        await using (var cmd = new NpgsqlCommand("SELECT genre, id, type, libelle, composition, prix_vente, garantie_mois FROM cloud_poste_materiel_offre($1)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                offre.Add(new ElementOffreMaterielDto(r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                    r.GetDecimal(5), r.IsDBNull(6) ? null : r.GetInt32(6)));
        }
        var parc = new List<MaterielPoseDto>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT id, type_materiel, materiel, numero_serie, emplacement, pose_le, etat, fin_garantie, garant, garant_nom, intervention
            FROM cloud_poste_materiel_parc($1)
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                parc.Add(new MaterielPoseDto(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                    r.GetFieldValue<DateOnly>(5), r.GetString(6), r.IsDBNull(7) ? null : r.GetFieldValue<DateOnly>(7), r.GetString(8),
                    r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10)));
        }
        var suivi = new List<ElementSuiviMaterielDto>();
        await using (var cmd = new NpgsqlCommand("SELECT genre, id, numero, etat, objet, montant, cree_le, date_cle, detail FROM cloud_poste_materiel_suivi($1)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                suivi.Add(new ElementSuiviMaterielDto(r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                    r.IsDBNull(5) ? null : r.GetDecimal(5), r.GetFieldValue<DateTimeOffset>(6), r.IsDBNull(7) ? null : r.GetFieldValue<DateOnly>(7),
                    r.IsDBNull(8) ? null : r.GetString(8)));
        }
        await tx.CommitAsync(ct);
        return new EtatMaterielDto(offre, parc, suivi);
    }

    /// <summary>Lignes d'une demande de devis (genre « demande ») ou d'un devis envoyé (genre « devis ») de l'officine ; vide sinon.</summary>
    public static async Task<LignesMaterielDto> LignesAsync(NpgsqlDataSource db, Guid officine, string certificat, string genre, long id, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var lignes = new List<LigneMaterielDto>();
        var sql = genre == "demande"
            ? "SELECT libelle, quantite, prix_vente, quantite * prix_vente, NULL::integer, genre FROM cloud_poste_materiel_demande_lignes($1, $2)"
            : "SELECT designation, quantite, prix_vente, total_vente, garantie_mois, NULL::text FROM cloud_poste_materiel_devis_lignes($1, $2)";
        await using (var cmd = new NpgsqlCommand(sql, cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.Add(new NpgsqlParameter { Value = id, NpgsqlDbType = NpgsqlDbType.Bigint });
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                lignes.Add(new LigneMaterielDto(r.GetString(0), r.GetInt32(1), r.GetDecimal(2), r.GetDecimal(3), r.IsDBNull(4) ? null : r.GetInt32(4),
                    r.IsDBNull(5) ? null : r.GetString(5)));
        }
        await tx.CommitAsync(ct);
        return new LignesMaterielDto(lignes);
    }

    /// <summary>Demande de devis : lignes passées telles quelles à la base (tableau JSON contrôlé par cloud_poste_materiel_demander_devis).</summary>
    public static async Task<ReponseMaterielCentralDto> DemanderDevisAsync(NpgsqlDataSource db, Guid officine, string certificat, DemandeDevisMaterielCentralDto d, CancellationToken ct)
    {
        var lignes = JsonSerializer.Serialize((d.Lignes ?? []).Take(21).Select(l => new { genre = l.Genre, id = l.Id, quantite = l.Quantite }), Json);
        return await EcrireAsync(db, officine, "cloud_poste_materiel_demander_devis", "$1, $2, $3, $4::jsonb",
            [Texte(certificat), Entier(d.Auteur), Texte(Borne(d.Message, 600)), Texte(lignes)], ct);
    }

    /// <summary>Panne signalée : intervention ouverte d'origine « officine » (cloud_poste_materiel_signaler).</summary>
    public static Task<ReponseMaterielCentralDto> SignalerAsync(NpgsqlDataSource db, Guid officine, string certificat, SignalementMaterielCentralDto d, CancellationToken ct) =>
        EcrireAsync(db, officine, "cloud_poste_materiel_signaler", "$1, $2, $3, $4, $5, $6",
            [Texte(certificat), Entier(d.Auteur), Entier(d.Parc), Texte(Borne(d.Nature, 40)), Texte(Borne(d.Description, 600)), Texte(Borne(d.Contact, 200))], ct);

    private static async Task<ReponseMaterielCentralDto> EcrireAsync(NpgsqlDataSource db, Guid officine, string fonction, string arguments,
        NpgsqlParameter[] parametres, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        ReponseMaterielCentralDto reponse;
        await using (var cmd = new NpgsqlCommand($"SELECT statut, numero FROM {fonction}({arguments})", cnx, tx))
        {
            cmd.Parameters.AddRange(parametres);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new ReponseCentraleVideException(fonction);
            reponse = new ReponseMaterielCentralDto(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1));
        }
        await tx.CommitAsync(ct);
        return reponse;
    }

    private static NpgsqlParameter Texte(string? v) => new() { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text };
    private static NpgsqlParameter Entier(long? v) => new() { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint };

    private static async Task PoserOfficineAsync(NpgsqlConnection cnx, NpgsqlTransaction tx, Guid officine, CancellationToken ct)
    {
        await using var poser = new NpgsqlCommand("SELECT set_config('app.officine_id', $1, true)", cnx, tx);
        poser.Parameters.AddWithValue(officine.ToString("D"));
        await poser.ExecuteScalarAsync(ct);
    }

    /// <summary>Texte trop long coupé avant la base (qui le refuse alors par sa règle de longueur) : borne la taille de la requête.</summary>
    private static string? Borne(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
