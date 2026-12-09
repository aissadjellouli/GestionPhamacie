using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Pharma.Cloud.Api.Reception;
using Pharma.Shared;

namespace Pharma.Cloud.Api.Confreres;

/// <summary>
/// Lot 2c (script central 109) : demandes d'un produit entre officines du groupe. Officine = celle du certificat (posée par l'API puis
/// revérifiée par la base), jamais un champ de la demande. Toutes les règles (groupe, interrupteur, contrôles de forme, états, limites)
/// sont dans les fonctions cloud_poste_confrere_* ; ce code ne fait que les appeler.
/// </summary>
public static class ConfreresPoste
{
    /// <summary>Noms des champs JSON de la base (produit, num_enregistrement, code_barre, quantite, rang, lot, peremption).</summary>
    internal static readonly JsonSerializerOptions JsonBase = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public static async Task<List<OfficineGroupeDto>> OfficinesAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var liste = new List<OfficineGroupeDto>();
        await using (var cmd = new NpgsqlCommand("SELECT officine_id, nom, telephone, wilaya_code, commune FROM cloud_poste_confrere_officines($1)", cnx, tx))
        {
            cmd.Parameters.Add(Texte(certificat));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                liste.Add(new OfficineGroupeDto(r.GetGuid(0), r.GetString(1), Lire(r, 2), Lire(r, 3), Lire(r, 4)));
        }
        await tx.CommitAsync(ct);
        return liste;
    }

    public static async Task<FileDemandesOfficineDto> FileAsync(NpgsqlDataSource db, Guid officine, string certificat, DateTimeOffset? depuis, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var liste = new List<DemandeOfficineDto>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT sens, demande_id, numero, officine_id, officine_nom, officine_telephone, officine_wilaya, employe, patient_attend,
                   lignes::text, etat, raison, reponse::text, remise::text, echeance, cree_le, modifie_le
            FROM cloud_poste_confrere_file($1, $2)
            """, cnx, tx))
        {
            cmd.Parameters.Add(Texte(certificat));
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)depuis?.UtcDateTime ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                liste.Add(new DemandeOfficineDto(r.GetString(0), r.GetGuid(1), r.GetString(2), r.GetGuid(3), r.GetString(4), Lire(r, 5), Lire(r, 6),
                    r.GetString(7), r.GetBoolean(8), JsonSerializer.Deserialize<List<LigneDemandeOfficineDto>>(r.GetString(9), JsonBase) ?? [],
                    r.GetString(10), Lire(r, 11),
                    Lire(r, 12) is { } q ? JsonSerializer.Deserialize<List<QuantiteAccordeeDto>>(q, JsonBase) : null,
                    Lire(r, 13) is { } m ? JsonSerializer.Deserialize<List<LotRemisDto>>(m, JsonBase) : null,
                    r.GetFieldValue<DateTimeOffset>(14), r.GetFieldValue<DateTimeOffset>(15), r.GetFieldValue<DateTimeOffset>(16)));
        }
        await tx.CommitAsync(ct);
        return new FileDemandesOfficineDto(liste);
    }

    public static Task<ReponseDemandeOfficineDto> DemanderAsync(NpgsqlDataSource db, Guid officine, string certificat, EnvoiDemandeOfficineDto d, CancellationToken ct)
    {
        var lignes = JsonSerializer.Serialize((d.Lignes ?? []).Take(21).Select(l => new { produit = Borne(l.Produit, 200), num_enregistrement = Borne(l.NumEnregistrement, 60),
            code_barre = Borne(l.CodeBarre, 60), quantite = l.Quantite }));
        return EcrireAsync(db, officine, "SELECT statut, demande_id FROM cloud_poste_confrere_demander($1, $2, $3, $4, $5, $6::jsonb)",
            [Texte(certificat), new NpgsqlParameter { Value = d.Destinataire, NpgsqlDbType = NpgsqlDbType.Uuid }, Texte(Borne(d.Numero, 40)),
             Texte(Borne(d.Employe, 100)), new NpgsqlParameter { Value = d.PatientAttend, NpgsqlDbType = NpgsqlDbType.Boolean }, Texte(lignes)], true, ct);
    }

    public static Task<ReponseDemandeOfficineDto> RepondreAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid demande, ReponseConfrereRequete r, CancellationToken ct) =>
        EcrireAsync(db, officine, "SELECT statut, NULL::uuid FROM cloud_poste_confrere_repondre($1, $2, $3, $4, $5::jsonb)",
            [Texte(certificat), Uuid(demande), new NpgsqlParameter { Value = r.Accepte, NpgsqlDbType = NpgsqlDbType.Boolean }, Texte(Borne(r.Raison, 300)),
             Texte(r.Quantites is null ? null : JsonSerializer.Serialize(r.Quantites.Take(21), JsonBase))], false, ct);

    public static Task<ReponseDemandeOfficineDto> RemettreAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid demande, RemiseConfrereRequete r, CancellationToken ct) =>
        EcrireAsync(db, officine, "SELECT statut, NULL::uuid FROM cloud_poste_confrere_remettre($1, $2, $3::jsonb)",
            [Texte(certificat), Uuid(demande), Texte(JsonSerializer.Serialize((r.Lots ?? []).Take(61).Select(l => new { rang = l.Rang, lot = Borne(l.Lot, 60),
                peremption = l.Peremption.ToString("yyyy-MM-dd"), quantite = l.Quantite })))], false, ct);

    public static Task<ReponseDemandeOfficineDto> AnnulerAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid demande, AnnulationConfrereRequete r, CancellationToken ct) =>
        EcrireAsync(db, officine, "SELECT statut, NULL::uuid FROM cloud_poste_confrere_annuler($1, $2, $3)",
            [Texte(certificat), Uuid(demande), Texte(Borne(r.Raison, 300))], false, ct);

    public static Task<ReponseDemandeOfficineDto> CloturerAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid demande, CancellationToken ct) =>
        EcrireAsync(db, officine, "SELECT statut, NULL::uuid FROM cloud_poste_confrere_cloturer($1, $2)", [Texte(certificat), Uuid(demande)], false, ct);

    private static async Task<ReponseDemandeOfficineDto> EcrireAsync(NpgsqlDataSource db, Guid officine, string sql, NpgsqlParameter[] parametres, bool avecId, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        ReponseDemandeOfficineDto reponse;
        await using (var cmd = new NpgsqlCommand(sql, cnx, tx))
        {
            cmd.Parameters.AddRange(parametres);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new ReponseCentraleVideException(sql[(sql.IndexOf("FROM ", StringComparison.Ordinal) + 5)..sql.IndexOf('(')]);
            reponse = new ReponseDemandeOfficineDto(r.GetString(0), avecId && !r.IsDBNull(1) ? r.GetGuid(1) : null);
        }
        await tx.CommitAsync(ct);
        return reponse;
    }

    private static string? Lire(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static NpgsqlParameter Texte(string? v) => new() { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text };
    private static NpgsqlParameter Uuid(Guid v) => new() { Value = v, NpgsqlDbType = NpgsqlDbType.Uuid };

    private static async Task PoserOfficineAsync(NpgsqlConnection cnx, NpgsqlTransaction tx, Guid officine, CancellationToken ct)
    {
        await using var poser = new NpgsqlCommand("SELECT set_config('app.officine_id', $1, true)", cnx, tx);
        poser.Parameters.AddWithValue(officine.ToString("D"));
        await poser.ExecuteScalarAsync(ct);
    }

    /// <summary>Texte trop long coupé avant la base (qui le refuse alors par sa règle de longueur) : borne la taille de la requête.</summary>
    private static string? Borne(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
