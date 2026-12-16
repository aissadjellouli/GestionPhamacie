using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Tresorerie;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;
using Pharma.Infrastructure.Caisse;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Tresorerie;

/// <summary>Chèques clients remis en banque et chèques revenus impayés (script 258).</summary>
public sealed class ChequesImpayesSql(NpgsqlDataSource db) : IChequesImpayes
{
    private const string Selection = """
        SELECT p.id, p.cree_le, p.montant, p.cheque_numero, p.cheque_banque, p.cheque_date, p.cheque_tireur,
               COALESCE(v.patient_id, p.patient_id),
               NULLIF(TRIM(concat_ws(' ', pa.nom, pa.prenom)), ''),
               COALESCE(v.numero, 'Encaissement de dette'), r.id, r.date_remise, c.nom, ci.date_rejet, COALESCE(v.statut = 'annulee', false)
        FROM remise_cheque_paiement rp
        JOIN remise_cheques r ON r.id = rp.remise_id
        JOIN compte_tresorerie c ON c.id = r.compte_id
        JOIN paiement p ON p.id = rp.paiement_id
        LEFT JOIN vente v ON v.id = p.vente_id
        LEFT JOIN patient pa ON pa.id = COALESCE(v.patient_id, p.patient_id)
        LEFT JOIN cheque_impaye ci ON ci.paiement_id = p.id
        """;

    private const string Filtre = """
        ($1::text IS NULL OR p.cheque_numero ILIKE '%' || $1 || '%' OR p.cheque_tireur ILIKE '%' || $1 || '%'
         OR p.cheque_banque ILIKE '%' || $1 || '%' OR concat_ws(' ', pa.nom, pa.prenom) ILIKE '%' || $1 || '%' OR v.numero ILIKE '%' || $1 || '%')
        """;

    public async Task<Page<ChequeRemis>> ChequesRemisAsync(string? recherche, DemandePage page, CancellationToken ct = default)
    {
        int total;
        await using (var cmd = db.CreateCommand($"""
            SELECT count(*)::int FROM remise_cheque_paiement rp JOIN paiement p ON p.id = rp.paiement_id
            LEFT JOIN vente v ON v.id = p.vente_id LEFT JOIN patient pa ON pa.id = COALESCE(v.patient_id, p.patient_id)
            WHERE {Filtre}
            """))
        {
            cmd.Parameters.Add(Texte(recherche));
            total = (int)(await cmd.ExecuteScalarAsync(ct))!;
        }
        var numero = Math.Min(page.Page, Math.Max(1, (total + page.Taille - 1) / page.Taille));
        var lignes = new List<ChequeRemis>();
        await using (var cmd = db.CreateCommand($"{Selection} WHERE {Filtre} ORDER BY r.date_remise DESC, p.id DESC LIMIT $2 OFFSET $3"))
        {
            cmd.Parameters.Add(Texte(recherche));
            cmd.Parameters.AddWithValue(page.Taille);
            cmd.Parameters.AddWithValue((numero - 1) * page.Taille);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) lignes.Add(Lire(r));
        }
        return new Page<ChequeRemis>(lignes, total, numero, page.Taille);
    }

    public async Task<ChequeRemis?> ChequeRemisAsync(long paiementId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{Selection} WHERE p.id = $1");
        cmd.Parameters.AddWithValue(paiementId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lire(r) : null;
    }

    public async Task<ImpayeEcrit> DeclarerAsync(ImpayeAEcrire i, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Paiement verrouillé : deux postes ne déclarent pas le même impayé
        long patient, remise; long? vente; decimal montant; string? recu, numeroCheque, nom;
        await using (var cmd = new NpgsqlCommand("""
            SELECT COALESCE(v.patient_id, p.patient_id), rp.remise_id, p.vente_id, p.montant, p.numero_recu, p.cheque_numero,
                   NULLIF(TRIM(concat_ws(' ', pa.nom, pa.prenom)), '')
            FROM paiement p
            JOIN remise_cheque_paiement rp ON rp.paiement_id = p.id
            LEFT JOIN vente v ON v.id = p.vente_id
            LEFT JOIN patient pa ON pa.id = COALESCE(v.patient_id, p.patient_id)
            WHERE p.id = $1 AND p.mode = 'cheque' AND COALESCE(v.statut, 'validee') = 'validee'
              AND NOT EXISTS (SELECT 1 FROM cheque_impaye ci WHERE ci.paiement_id = p.id)
            FOR UPDATE OF p
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(i.PaiementId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct) || r.IsDBNull(0))
                throw new RegleMetierException("Ce chèque vient d’être déclaré impayé, ou n’est plus un chèque remis d’une vente validée : rechargez la liste.");
            (patient, remise, vente, montant) = (r.GetInt64(0), r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt64(2), r.GetDecimal(3));
            (recu, numeroCheque, nom) = (r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6));
        }

        // Encaissement de dette : ventes soldées par ce règlement (mouvement retrouvé par le n° du reçu, comme RecusCreditSql)
        var imputations = new List<(long, decimal)>();
        if (vente is null && recu is not null)
        {
            await using var cmd = new NpgsqlCommand("""
                SELECT ci.vente_id, ci.montant FROM credit_imputation ci
                WHERE ci.credit_mouvement_id = (SELECT m.id FROM credit_mouvement m
                                                WHERE m.patient_id = $1 AND m.type = 'remboursement' AND m.reference LIKE ('% · reçu ' || $2)
                                                ORDER BY m.id DESC LIMIT 1)
                ORDER BY ci.id
                """, cx, tx);
            cmd.Parameters.AddWithValue(patient);
            cmd.Parameters.AddWithValue(recu);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) imputations.Add((r.GetInt64(0), r.GetDecimal(1)));
        }
        var parts = RegleChequeImpaye.Rattacher(montant, vente, imputations);

        // Dette du patient augmentée : le déclencheur écrit le mouvement « cheque_impaye » (rattaché à la vente payée, s'il y en a une)
        // Sans le n° du chèque : credit_mouvement monte au central, les coordonnées du chèque restent à l'officine (script 258)
        var libelle = $"Chèque impayé (rejet du {i.DateRejet:dd/MM/yyyy})";
        await ReleveCredit.ContexteAsync(cx, tx, RegleChequeImpaye.TypeCredit, vente, i.UtilisateurId, null, libelle, ct);
        await using (var cmd = new NpgsqlCommand("UPDATE patient SET solde_credit = solde_credit + $2 WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(patient);
            cmd.Parameters.AddWithValue(montant);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        long id;
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO cheque_impaye (paiement_id, remise_id, patient_id, date_rejet, montant, frais, motif, credit_mouvement_id, utilisateur_id)
            VALUES ($1, $2, $3, $4, $5, $6, $7, currval(pg_get_serial_sequence('credit_mouvement', 'id')), $8) RETURNING id
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(i.PaiementId);
            cmd.Parameters.AddWithValue(remise);
            cmd.Parameters.AddWithValue(patient);
            cmd.Parameters.AddWithValue(i.DateRejet);
            cmd.Parameters.AddWithValue(montant);
            cmd.Parameters.AddWithValue(i.Frais);
            cmd.Parameters.AddWithValue(i.Motif);
            cmd.Parameters.AddWithValue(i.UtilisateurId);
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        foreach (var (v, part) in parts)
        {
            await using var cmd = new NpgsqlCommand("INSERT INTO cheque_impaye_vente (cheque_impaye_id, vente_id, montant) VALUES ($1, $2, $3)", cx, tx);
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(v);
            cmd.Parameters.AddWithValue(part);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        int impayes;
        await using (var cmd = new NpgsqlCommand("SELECT count(*)::int FROM cheque_impaye WHERE patient_id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(patient);
            impayes = (int)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await JournalSql.EcrireAsync(cx, tx, i.UtilisateurId, RegleChequeImpaye.Action, "cheque_impaye", id,
            new Dictionary<string, object?>
            {
                ["cheque"] = numeroCheque, ["montant"] = montant, ["frais"] = i.Frais, ["date_rejet"] = i.DateRejet.ToString("yyyy-MM-dd"),
                ["motif"] = i.Motif, ["patient_id"] = patient, ["ventes"] = parts.Select(p => p.VenteId).ToList(), ["impayes_du_patient"] = impayes
            }, Permissions.TresorerieGerer, ct);
        await tx.CommitAsync(ct);
        return new ImpayeEcrit(id, patient, nom ?? $"Patient n° {patient}", impayes);
    }

    private static ChequeRemis Lire(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetDateTime(1), r.GetDecimal(2),
        r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetFieldValue<DateOnly>(5),
        r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetInt64(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9),
        r.GetInt64(10), r.GetFieldValue<DateOnly>(11), r.GetString(12), r.IsDBNull(13) ? null : r.GetFieldValue<DateOnly>(13), r.GetBoolean(14));

    private static NpgsqlParameter Texte(string? valeur) => new() { Value = (object?)valeur ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text };
}
