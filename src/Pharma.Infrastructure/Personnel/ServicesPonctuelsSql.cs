using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Personnel;
using Pharma.Domain.Commun;
using Pharma.Domain.Personnel;

namespace Pharma.Infrastructure.Personnel;

/// <summary>
/// Paiements de services ponctuels (database/migration/officine/263_service_ponctuel.sql). Le paiement s'écrit avec sa sortie d'argent
/// (bon du tiroir ou dépense du compte, catégorie « services ») dans une seule transaction ; l'annulation avec son retour d'argent. Ni le
/// nom de la personne payée ni la note ne vont dans ces écritures (envoyées au central).
/// </summary>
public sealed class ServicesPonctuelsSql(NpgsqlDataSource db) : IServicesPonctuels
{
    private const string Libelle = "Paiement d’un service";

    private static NpgsqlParameter V(object? v, NpgsqlDbType type) => new() { Value = v ?? DBNull.Value, NpgsqlDbType = type };

    private const string Colonnes = """
        SELECT p.id, p.date_paiement, p.beneficiaire, p.service, p.precision_service, p.montant, p.source, COALESCE(t.numero, c.nom, ''), p.note,
               COALESCE(u.nom_complet, ''), p.annulee_le, p.motif_annulation
        FROM paiement_service p
        LEFT JOIN mouvement_tiroir t ON t.id = p.mouvement_tiroir_id
        LEFT JOIN mouvement_tresorerie mt ON mt.id = p.mouvement_tresorerie_id
        LEFT JOIN compte_tresorerie c ON c.id = mt.compte_id
        LEFT JOIN utilisateur u ON u.id = p.utilisateur_id
        """;

    private static PaiementService Lire(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetFieldValue<DateOnly>(1), r.GetString(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4), r.GetDecimal(5), r.GetString(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9),
        r.IsDBNull(10) ? null : r.GetDateTime(10), r.IsDBNull(11) ? null : r.GetString(11));

    public async Task<Page<PaiementService>> ListerAsync(DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default)
    {
        const string filtre = "WHERE ($1::date IS NULL OR p.date_paiement >= $1) AND ($2::date IS NULL OR p.date_paiement <= $2)";
        int total;
        await using (var cmd = db.CreateCommand($"SELECT count(*) FROM paiement_service p {filtre}"))
        {
            cmd.Parameters.Add(V(du, NpgsqlDbType.Date));
            cmd.Parameters.Add(V(au, NpgsqlDbType.Date));
            total = (int)(long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        var derniere = Math.Max(1, (total + page.Taille - 1) / page.Taille);
        var numero = Math.Min(page.Page, derniere);
        var lignes = new List<PaiementService>();
        await using (var cmd = db.CreateCommand($"{Colonnes} {filtre} ORDER BY p.date_paiement DESC, p.id DESC LIMIT $3 OFFSET $4"))
        {
            cmd.Parameters.Add(V(du, NpgsqlDbType.Date));
            cmd.Parameters.Add(V(au, NpgsqlDbType.Date));
            cmd.Parameters.AddWithValue(page.Taille);
            cmd.Parameters.AddWithValue((numero - 1) * page.Taille);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) lignes.Add(Lire(r));
        }
        return new Page<PaiementService>(lignes, total, numero, page.Taille);
    }

    public async Task<IReadOnlyList<string>> BeneficiairesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT min(beneficiaire) FROM paiement_service GROUP BY lower(btrim(beneficiaire)) ORDER BY max(date_paiement) DESC, min(beneficiaire) LIMIT 50
            """);
        var liste = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(r.GetString(0));
        return liste;
    }

    public async Task<PaiementService?> LireAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{Colonnes} WHERE p.id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lire(r) : null;
    }

    public async Task<long> PayerAsync(PaiementServiceAEcrire p, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var (tiroir, tresorerie) = await PersonnelSql.SortirAsync(cx, tx, p.Source, p.SessionId, p.Poste, p.CompteId, p.Date, p.Montant,
            CorrigerMouvementTiroir.MotifServicePonctuel, Libelle, p.UtilisateurId, p.ValidePar, ct, RegleServicePonctuel.Categorie);
        long id;
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO paiement_service (date_paiement, beneficiaire, service, precision_service, montant, source, mouvement_tiroir_id,
                                          mouvement_tresorerie_id, note, utilisateur_id)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10) RETURNING id
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(p.Date);
            cmd.Parameters.AddWithValue(p.Beneficiaire);
            cmd.Parameters.AddWithValue(p.Service);
            cmd.Parameters.Add(V(p.Precision, NpgsqlDbType.Text));
            cmd.Parameters.AddWithValue(p.Montant);
            cmd.Parameters.AddWithValue(p.Source);
            cmd.Parameters.Add(V(tiroir, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(V(tresorerie, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(V(p.Note, NpgsqlDbType.Text));
            cmd.Parameters.AddWithValue(p.UtilisateurId);
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task AnnulerAsync(AnnulationPersonnel a, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        decimal montant; long? tiroir, tresorerie;
        await using (var cmd = new NpgsqlCommand(
            "SELECT montant, mouvement_tiroir_id, mouvement_tresorerie_id, annulee_le IS NOT NULL FROM paiement_service WHERE id = $1 FOR UPDATE", cx, tx))
        {
            cmd.Parameters.AddWithValue(a.Id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new RegleMetierException("Paiement introuvable.");
            if (r.GetBoolean(3)) throw new RegleMetierException("Ce paiement est déjà annulé.");
            (montant, tiroir, tresorerie) = (r.GetDecimal(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt64(2));
        }
        var (retourTiroir, retourTresorerie) = await PersonnelSql.RendreAsync(cx, tx, tiroir, tresorerie, montant, CorrigerMouvementTiroir.MotifServicePonctuel,
            Libelle, a, ct, RegleServicePonctuel.Categorie);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE paiement_service SET annulee_le = now(), annulee_par = $2, motif_annulation = $3, annulation_tiroir_id = $4, annulation_tresorerie_id = $5
            WHERE id = $1
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.Id);
            cmd.Parameters.AddWithValue(a.UtilisateurId);
            cmd.Parameters.AddWithValue(a.Motif);
            cmd.Parameters.Add(V(retourTiroir, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(V(retourTresorerie, NpgsqlDbType.Bigint));
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task<RecuServicePonctuel?> RecuAsync(long id, CancellationToken ct = default)
    {
        var p = await LireAsync(id, ct);
        if (p is null) return null;
        await using var cmd = db.CreateCommand("SELECT nom FROM pharmacie WHERE id = 1");
        var pharmacie = await cmd.ExecuteScalarAsync(ct) as string;
        return new RecuServicePonctuel(p.Id, pharmacie, p.Beneficiaire, RegleServicePonctuel.Libelle(p.Service), p.Precision, p.Date, p.Montant, p.Source,
            p.Origine, p.Note, p.Employe, p.AnnuleeLe is not null);
    }
}
