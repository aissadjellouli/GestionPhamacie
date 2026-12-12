using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Lot 6 H2-6 (script 237, central 127) : reprise des échanges de la version légère. Tout est écrit en une transaction (fiches, soldes
/// d'ouverture en règlement « reprise », historique en lecture, état, journal) ; la ligne d'état est verrouillée : une seule reprise.
/// Les fiches reprises ne sont PAS reliées au central (officine_reseau vide : circuit local), point à confirmer par le titulaire.
/// SQL paramétré seulement.
/// </summary>
public sealed class RepriseLegereSql(NpgsqlDataSource db) : IRepriseLegere
{
    public async Task<RepriseLocale> LireAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT etat, confreres, lignes, faite_le, notee_le IS NOT NULL FROM legere_reprise WHERE id = 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return new RepriseLocale(null, null, null, null, false);
        return new RepriseLocale(r.GetString(0), r.IsDBNull(1) ? null : r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2),
            r.IsDBNull(3) ? null : r.GetDateTime(3), r.GetBoolean(4));
    }

    public async Task NoterEtatAsync(string etat, int? confreres, int? lignes, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO legere_reprise (id, etat, confreres, lignes) VALUES (1, $1, $2, $3)
            ON CONFLICT (id) DO UPDATE SET etat = EXCLUDED.etat, confreres = EXCLUDED.confreres, lignes = EXCLUDED.lignes, verifie_le = now()
            WHERE legere_reprise.etat <> 'faite'
            """);
        cmd.Parameters.AddWithValue(etat);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(confreres, RegleRepriseLegere.ConfreresMax) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(lignes, RegleRepriseLegere.LignesMax) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static int? Borne(int? n, int max) => n is { } v && v >= 0 && v <= max ? v : null;

    public async Task<int> AppliquerAsync(RepriseCentrale reprise, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var verrou = new NpgsqlCommand("SELECT etat FROM legere_reprise WHERE id = 1 FOR UPDATE", cx, tx))
        {
            var etat = await verrou.ExecuteScalarAsync(ct) as string;
            if (etat == RegleRepriseLegere.Faite) throw new RegleMetierException("La reprise a déjà été faite.");
            if (etat != RegleRepriseLegere.Disponible) throw new RegleMetierException("Rien à reprendre : cette officine n'a pas utilisé la version légère.");
        }

        var fiches = new Dictionary<Guid, long>();
        var creees = 0;
        var note = Tronquer($"Repris de la version légère le {DateTime.Now:dd/MM/yyyy}.", 500);
        foreach (var c in reprise.Confreres)
        {
            var nom = Tronquer(c.Nom.Trim(), 120);
            if (nom.Length < 2) nom = "Confrère repris";
            string? wilaya = null;
            if (!string.IsNullOrWhiteSpace(c.WilayaCode))
            {
                await using var w = new NpgsqlCommand("SELECT code FROM wilaya WHERE code = $1", cx, tx);
                w.Parameters.AddWithValue(c.WilayaCode.Trim());
                wilaya = await w.ExecuteScalarAsync(ct) as string;
            }
            long? id;
            await using (var cherche = new NpgsqlCommand("""
                SELECT id FROM confrere WHERE lower(btrim(nom)) = lower(btrim($1)) AND COALESCE(wilaya_code, '') = COALESCE($2, '') ORDER BY id LIMIT 1
                """, cx, tx))
            {
                cherche.Parameters.AddWithValue(nom);
                cherche.Parameters.Add(new NpgsqlParameter { Value = (object?)wilaya ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
                id = await cherche.ExecuteScalarAsync(ct) as long?;
            }
            if (id is null)
            {
                var telephone = string.IsNullOrWhiteSpace(c.Telephone) ? null : Tronquer(c.Telephone.Trim(), 30);
                var noteFiche = string.IsNullOrWhiteSpace(c.Commune) ? note : Tronquer($"{note} Commune : {c.Commune.Trim()}.", 500);
                await using var cree = new NpgsqlCommand("""
                    INSERT INTO confrere (nom, wilaya_code, telephone, equipe_tracodex, note, cree_par) VALUES ($1, $2, $3, true, $4, $5) RETURNING id
                    """, cx, tx);
                cree.Parameters.AddWithValue(nom);
                cree.Parameters.Add(new NpgsqlParameter { Value = (object?)wilaya ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
                cree.Parameters.Add(new NpgsqlParameter { Value = (object?)telephone ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
                cree.Parameters.AddWithValue(noteFiche);
                cree.Parameters.AddWithValue(utilisateurId);
                id = (long)(await cree.ExecuteScalarAsync(ct))!;
                creees++;
            }
            fiches[c.Officine] = id.Value;

            if (RegleRepriseLegere.Ouverture(c.Solde) is { } o)
            {
                await using var solde = new NpgsqlCommand("""
                    INSERT INTO echange_reglement (confrere_id, sens, mode, montant, commentaire, utilisateur_id) VALUES ($1, $2, 'reprise', $3, $4, $5)
                    """, cx, tx);
                solde.Parameters.AddWithValue(id.Value);
                solde.Parameters.AddWithValue(o.Sens);
                solde.Parameters.AddWithValue(o.Montant);
                solde.Parameters.AddWithValue(RegleRepriseLegere.Commentaire);
                solde.Parameters.AddWithValue(utilisateurId);
                await solde.ExecuteNonQueryAsync(ct);
            }
        }

        foreach (var l in reprise.Historique)
        {
            await using var h = new NpgsqlCommand("""
                INSERT INTO legere_historique (central_id, confrere_id, nature, sens, le, numero, montant, etat, mode, reference, detail, raison)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12) ON CONFLICT (central_id) DO NOTHING
                """, cx, tx);
            h.Parameters.AddWithValue(l.Id);
            h.Parameters.AddWithValue(fiches[l.Confrere]);
            h.Parameters.AddWithValue(l.Nature);
            h.Parameters.AddWithValue(l.Sens);
            h.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(l.LeUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
            h.Parameters.Add(Texte(l.Numero, 30));
            h.Parameters.AddWithValue(l.Montant);
            h.Parameters.AddWithValue(l.Etat);
            h.Parameters.Add(Texte(l.Mode, 20));
            h.Parameters.Add(Texte(l.Reference, 100));
            h.Parameters.Add(Texte(l.Detail, 1000));
            h.Parameters.Add(Texte(l.Raison, 300));
            await h.ExecuteNonQueryAsync(ct);
        }

        await using (var fin = new NpgsqlCommand("""
            UPDATE legere_reprise SET etat = 'faite', faite_le = now(), faite_par = $1, confreres = $2, lignes = $3 WHERE id = 1
            """, cx, tx))
        {
            fin.Parameters.AddWithValue(utilisateurId);
            fin.Parameters.AddWithValue(reprise.Confreres.Count);
            fin.Parameters.AddWithValue(reprise.Historique.Count);
            await fin.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId,
            new Dictionary<string, object?>(journal.Details) { ["fiches_creees"] = creees }, journal.PermissionCode, ct);
        await tx.CommitAsync(ct);
        return creees;
    }

    public async Task NoterCentralAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE legere_reprise SET notee_le = now() WHERE id = 1 AND etat = 'faite' AND notee_le IS NULL");
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<Page<LigneHistoriqueLegere>> HistoriqueAsync(long? confrereId, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT count(*) OVER (), h.id, h.confrere_id, c.nom, h.nature, h.sens, h.le, h.numero, h.montant, h.etat, h.mode, h.reference, h.detail, h.raison
            FROM legere_historique h JOIN confrere c ON c.id = h.confrere_id
            WHERE $1::bigint IS NULL OR h.confrere_id = $1
            ORDER BY h.le DESC, h.id DESC OFFSET $2 LIMIT $3
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)confrereId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.AddWithValue(page.Decalage);
        cmd.Parameters.AddWithValue(page.Taille);
        var lignes = new List<LigneHistoriqueLegere>();
        var total = 0L;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            total = r.GetInt64(0);
            lignes.Add(new LigneHistoriqueLegere(r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetDateTime(6),
                Lire(r, 7), r.GetDecimal(8), r.GetString(9), Lire(r, 10), Lire(r, 11), Lire(r, 12), Lire(r, 13)));
        }
        return new Page<LigneHistoriqueLegere>(lignes, (int)total, page.Page, page.Taille);
    }

    private static string? Lire(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static string Tronquer(string s, int max) => s.Length <= max ? s : s[..max];

    private static NpgsqlParameter Texte(string? v, int max) =>
        new() { Value = string.IsNullOrWhiteSpace(v) ? DBNull.Value : Tronquer(v.Trim(), max), NpgsqlDbType = NpgsqlDbType.Text };
}
