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
        await using (var cmd = new NpgsqlCommand("SELECT officine_id, nom, telephone, wilaya_code, commune, relation FROM cloud_poste_confrere_officines($1)", cnx, tx))
        {
            cmd.Parameters.Add(Texte(certificat));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                liste.Add(new OfficineGroupeDto(r.GetGuid(0), r.GetString(1), Lire(r, 2), Lire(r, 3), Lire(r, 4), Lire(r, 5)));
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

    // ---- H2-1 (script central 121) : mise en relation avec une officine légère ----

    public static async Task<ReponseRelationLegereDto> DemanderRelationAsync(NpgsqlDataSource db, Guid officine, string certificat, DemandeRelationLegereRequete d,
        CancellationToken ct)
    {
        var r = await EcrireAsync(db, officine, "SELECT statut, relation_id FROM cloud_poste_relation_demander($1, $2)",
            [Texte(certificat), Texte(Borne(d.Agrement, 60))], true, ct);
        return new ReponseRelationLegereDto(r.Statut, r.DemandeId);
    }

    public static async Task<ReponseRelationLegereDto> RetirerRelationAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid relation, CancellationToken ct) =>
        new((await EcrireAsync(db, officine, "SELECT statut, NULL::uuid FROM cloud_poste_relation_retirer($1, $2)", [Texte(certificat), Uuid(relation)], false, ct)).Statut);

    /// <summary>Script 131 : relations acceptées avant le passage de l'officine du certificat (ancienne légère) au logiciel complet.</summary>
    public static async Task<List<RelationPasseeDto>> RelationsPasseesAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var liste = new List<RelationPasseeDto>();
        await using (var cmd = new NpgsqlCommand("SELECT relation_id, officine, nom, wilaya_code, commune FROM cloud_poste_relations_passees_legere($1)", cnx, tx))
        {
            cmd.Parameters.Add(Texte(certificat));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) liste.Add(new RelationPasseeDto(r.GetGuid(0), r.GetGuid(1), Lire(r, 2), Lire(r, 3), Lire(r, 4)));
        }
        await tx.CommitAsync(ct);
        return liste;
    }

    /// <summary>Script 131 : retrait par l'ancienne légère (ok, inconnu) ; même effet qu'un retrait ordinaire par la légère.</summary>
    public static async Task<ReponseRelationLegereDto> RetirerRelationPasseeAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid relation, CancellationToken ct) =>
        new((await EcrireAsync(db, officine, "SELECT statut, NULL::uuid FROM cloud_poste_relation_passee_retirer($1, $2)", [Texte(certificat), Uuid(relation)], false, ct)).Statut);

    public static async Task<List<RelationLegereDto>> RelationsAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var liste = new List<RelationLegereDto>();
        await using (var cmd = new NpgsqlCommand(
            "SELECT relation_id, etat, legere, nom, telephone, wilaya_code, commune, retiree_par, modifie_le FROM cloud_poste_relations($1)", cnx, tx))
        {
            cmd.Parameters.Add(Texte(certificat));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                liste.Add(new RelationLegereDto(r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetGuid(2), Lire(r, 3), Lire(r, 4), Lire(r, 5),
                    Lire(r, 6), Lire(r, 7), new DateTimeOffset(DateTime.SpecifyKind(r.GetDateTime(8), DateTimeKind.Utc))));
        }
        // Script 129 : relations acceptées dont la légère est passée au logiciel complet (continuité des relations)
        var passees = new HashSet<Guid>();
        await using (var cmd = new NpgsqlCommand("SELECT relation_id FROM cloud_poste_relations_passees($1)", cnx, tx))
        {
            cmd.Parameters.Add(Texte(certificat));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) passees.Add(r.GetGuid(0));
        }
        await tx.CommitAsync(ct);
        return liste.Select(x => passees.Contains(x.RelationId) ? x with { Passee = true } : x).ToList();
    }

    // ---- H2-4 (script central 124) : règlements et échanges hors demande avec une officine légère reliée ----

    public static async Task<ReponseMouvementLegereDto> AnnoncerReglementAsync(NpgsqlDataSource db, Guid officine, string certificat,
        AnnonceReglementLegereRequete r, CancellationToken ct)
    {
        var rep = await EcrireAsync(db, officine, "SELECT statut, id FROM cloud_poste_legere_reglement_annoncer($1, $2, $3, $4, $5, $6, $7, $8)",
            [Texte(certificat), Uuid(r.Legere), Entier(r.Ref), Texte(Borne(r.Sens, 10)), Texte(Borne(r.Mode, 10)), Montant(r.Montant),
             Texte(Borne(r.Reference, 120)), Entier(r.AnnuleRef)], true, ct);
        return new ReponseMouvementLegereDto(rep.Statut, rep.DemandeId);
    }

    public static async Task<ReponseMouvementLegereDto> AnnoncerEchangeAsync(NpgsqlDataSource db, Guid officine, string certificat,
        AnnonceEchangeLegereRequete e, CancellationToken ct)
    {
        // Lignes bornées avant la base (61 au plus : la base refuse au-delà de 60) ; noms de la base
        var lignes = (e.Lignes ?? []).Take(61).Select(l => new
        {
            produit = Borne(l.Produit, 210), num_enregistrement = Borne(l.NumEnregistrement, 70), lot = Borne(l.Lot, 50),
            peremption = Borne(l.Peremption, 10), quantite = l.Quantite, prix = l.Prix
        });
        var rep = await EcrireAsync(db, officine, "SELECT statut, id FROM cloud_poste_legere_echange_annoncer($1, $2, $3, $4, $5, $6)",
            [Texte(certificat), Uuid(e.Legere), Entier(e.Ref), Texte(Borne(e.Numero, 30)), Texte(Borne(e.Sens, 10)),
             new NpgsqlParameter { Value = JsonSerializer.Serialize(lignes), NpgsqlDbType = NpgsqlDbType.Jsonb }], true, ct);
        return new ReponseMouvementLegereDto(rep.Statut, rep.DemandeId);
    }

    public static async Task<ReponseMouvementLegereDto> TraiterAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid id,
        TraitementMouvementLegereRequete t, CancellationToken ct) =>
        new((await EcrireAsync(db, officine, "SELECT cloud_poste_legere_traiter($1, $2, $3, $4, $5, $6), NULL::uuid",
            [Texte(certificat), Texte(Borne(t.Nature, 20)), Uuid(id), Texte(Borne(t.Decision, 20)), Texte(Borne(t.Raison, 310)), Entier(t.Ref)], false, ct)).Statut);

    public static async Task<List<MouvementLegereDto>> MouvementsAsync(NpgsqlDataSource db, Guid officine, string certificat, DateTimeOffset? depuis,
        CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var liste = new List<MouvementLegereDto>();
        await using (var cmd = new NpgsqlCommand(
            "SELECT nature, id, legere, legere_nom, sens, mode, montant, reference, declare_par, etat, raison, poste_ref, demande_numero, declare_le, modifie_le "
            + "FROM cloud_poste_legere_mouvements($1, $2)", cnx, tx))
        {
            cmd.Parameters.Add(Texte(certificat));
            cmd.Parameters.Add(new NpgsqlParameter { Value = depuis is { } d ? d.UtcDateTime : DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                liste.Add(new MouvementLegereDto(r.GetString(0), r.GetGuid(1), r.GetGuid(2), Lire(r, 3), r.GetString(4), Lire(r, 5), r.GetDecimal(6), Lire(r, 7),
                    r.GetString(8), r.GetString(9), Lire(r, 10), r.IsDBNull(11) ? null : r.GetInt64(11), Lire(r, 12),
                    new DateTimeOffset(DateTime.SpecifyKind(r.GetDateTime(13), DateTimeKind.Utc)),
                    new DateTimeOffset(DateTime.SpecifyKind(r.GetDateTime(14), DateTimeKind.Utc))));
        }
        await tx.CommitAsync(ct);
        return liste;
    }

    // ---- H2-6 (script central 127) : reprise des échanges d'une ancienne officine légère ----

    public static async Task<RepriseLegereEtatDto> RepriseEtatAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        RepriseLegereEtatDto etat;
        await using (var cmd = new NpgsqlCommand("SELECT statut, confreres, lignes, reprise_le FROM cloud_poste_legere_reprise_etat($1)", cnx, tx))
        {
            cmd.Parameters.Add(Texte(certificat));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new ReponseCentraleVideException("cloud_poste_legere_reprise_etat");
            etat = new RepriseLegereEtatDto(r.GetString(0), r.IsDBNull(1) ? null : r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2),
                r.IsDBNull(3) ? null : new DateTimeOffset(DateTime.SpecifyKind(r.GetDateTime(3), DateTimeKind.Utc)));
        }
        // Script 129 : mouvements « à confirmer » ou « contestés » gelés hors du solde d'ouverture, affichés avant la reprise
        await using (var cmd = new NpgsqlCommand("SELECT cloud_poste_legere_reprise_geles($1)", cnx, tx))
        {
            cmd.Parameters.Add(Texte(certificat));
            if (await cmd.ExecuteScalarAsync(ct) is int geles) etat = etat with { Geles = geles };
        }
        await tx.CommitAsync(ct);
        return etat;
    }

    public static async Task<RepriseLegereDto> RepriseAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        RepriseLegereDto reprise;
        await using (var cmd = new NpgsqlCommand("SELECT statut, confreres::text, historique::text FROM cloud_poste_legere_reprise($1)", cnx, tx))
        {
            cmd.Parameters.Add(Texte(certificat));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new ReponseCentraleVideException("cloud_poste_legere_reprise");
            reprise = new RepriseLegereDto(r.GetString(0),
                r.IsDBNull(1) ? null : JsonSerializer.Deserialize<List<ConfrereRepriseDto>>(r.GetString(1), JsonBase),
                r.IsDBNull(2) ? null : JsonSerializer.Deserialize<List<LigneRepriseDto>>(r.GetString(2), JsonBase));
        }
        await tx.CommitAsync(ct);
        return reprise;
    }

    public static async Task<ReponseMouvementLegereDto> RepriseNoterAsync(NpgsqlDataSource db, Guid officine, string certificat, RepriseLegereNoteeRequete r,
        CancellationToken ct) =>
        new((await EcrireAsync(db, officine, "SELECT cloud_poste_legere_reprise_noter($1, $2, $3), NULL::uuid",
            [Texte(certificat), new NpgsqlParameter { Value = r.Confreres, NpgsqlDbType = NpgsqlDbType.Integer },
             new NpgsqlParameter { Value = r.Lignes, NpgsqlDbType = NpgsqlDbType.Integer }], false, ct)).Statut);

    // ---- H2-7 (script central 128) : invitation d'une pharmacie hors Tracodex ----
    public static async Task<ReponseMouvementLegereDto> InviterAsync(NpgsqlDataSource db, Guid officine, string certificat, InvitationLegereRequete r,
        CancellationToken ct) =>
        new((await EcrireAsync(db, officine, "SELECT cloud_poste_legere_inviter($1, $2, $3, $4, $5, $6), NULL::uuid",
            [Texte(certificat), Entier(r.Ref), Texte(r.Nom), Texte(r.WilayaCode), Texte(r.Commune), Texte(r.Telephone)], false, ct)).Statut);

    private static NpgsqlParameter Entier(long? v) => new() { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint };
    private static NpgsqlParameter Montant(decimal v) => new() { Value = v, NpgsqlDbType = NpgsqlDbType.Numeric };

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
