using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Vitrine;
using Pharma.Domain.Vitrine;

namespace Pharma.Infrastructure.Vitrine;

/// <summary>
/// Tracodex Qarib (script 207) : fiche publique, règle des jours fériés et accord (vitrine_publication, une ligne créée au premier
/// enregistrement), semaine type (vitrine_horaire) et exceptions (vitrine_exception). Les trois tables partent au serveur central par la
/// synchronisation : une ligne inchangée n'est jamais réécrite. Chaque écriture porte son entrée du journal dans la même transaction.
/// </summary>
public sealed class VitrineSql(NpgsqlDataSource db) : IVitrineDepot
{
    public async Task<PublicationVitrine> LirePublicationAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT p.nom_public, p.adresse_publique, p.telephone_1, p.telephone_2, p.feries, p.accord, p.charte_version, p.charte_empreinte,
                   p.accord_le, p.accord_par, u.nom_complet, p.retrait_le, p.modifie_le
            FROM vitrine_publication p LEFT JOIN utilisateur u ON u.id = p.accord_par
            WHERE p.id = 1
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return PublicationVitrine.Vide;
        return new PublicationVitrine(
            new FichePublique(Texte(r, 0), Texte(r, 1), Texte(r, 2), Texte(r, 3)), r.GetString(4),
            new AccordVitrine(r.GetBoolean(5), r.IsDBNull(6) ? null : r.GetInt32(6), Texte(r, 7), Date(r, 8), r.IsDBNull(9) ? null : r.GetInt64(9),
                Texte(r, 10), Date(r, 11)),
            Date(r, 12));
    }

    public async Task<IReadOnlyList<JourHoraire>> LireHorairesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT jour, debut_min, fin_min FROM vitrine_horaire ORDER BY jour, debut_min");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var lignes = new List<(int Jour, PlageHoraire Plage)>();
        while (await r.ReadAsync(ct)) lignes.Add((r.GetInt16(0), new PlageHoraire(r.GetInt16(1), r.GetInt16(2))));
        return lignes.GroupBy(l => l.Jour).Select(g => new JourHoraire(g.Key, g.Select(x => x.Plage).ToList())).ToList();
    }

    public async Task<SuggestionsVitrine> SuggestionsAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT p.nom, p.adresse, p.telephone, p.commune_id IS NOT NULL, s.heure_ouverture, s.heure_fermeture
            FROM (SELECT 1) x
            LEFT JOIN pharmacie p ON p.id = 1
            LEFT JOIN parametre_surveillance s ON s.id = 1
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        PlageHoraire? controle = null;
        if (!r.IsDBNull(4) && !r.IsDBNull(5))
        {
            var debut = (int)r.GetFieldValue<TimeSpan>(4).TotalMinutes;
            var fin = (int)r.GetFieldValue<TimeSpan>(5).TotalMinutes;
            if (fin == 0) fin = RegleHorairesVitrine.MinuteMax;   // fermeture à minuit
            if (fin > debut) controle = new PlageHoraire(debut, fin);
        }
        return new SuggestionsVitrine(new FichePublique(Texte(r, 0), Texte(r, 1), Texte(r, 2), null), controle, !r.IsDBNull(3) && r.GetBoolean(3));
    }

    public async Task EnregistrerHorairesAsync(IReadOnlyList<JourHoraire> horaires, string feries, long utilisateurId, JournalDansTransaction journal,
        CancellationToken ct = default)
    {
        var lignes = horaires.SelectMany(j => j.Plages.Select((p, i) => (Jour: (short)j.Jour, Plage: (short)(i + 1), Debut: (short)p.DebutMin, Fin: (short)p.FinMin))).ToList();
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            DELETE FROM vitrine_horaire h
            WHERE NOT EXISTS (SELECT 1 FROM unnest($1::smallint[], $2::smallint[]) AS n(jour, plage) WHERE n.jour = h.jour AND n.plage = h.plage)
            """, cx, tx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Jour).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Plage).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint });
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Ligne réécrite seulement si elle change : rien de plus ne part au serveur central (chevauchement contrôlé en fin de transaction)
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO vitrine_horaire (jour, plage, debut_min, fin_min, modifie_le, modifie_par)
            SELECT n.jour, n.plage, n.debut, n.fin, now(), $5
            FROM unnest($1::smallint[], $2::smallint[], $3::smallint[], $4::smallint[]) AS n(jour, plage, debut, fin)
            ON CONFLICT (jour, plage) DO UPDATE SET debut_min = EXCLUDED.debut_min, fin_min = EXCLUDED.fin_min, modifie_le = now(), modifie_par = EXCLUDED.modifie_par
            WHERE (vitrine_horaire.debut_min, vitrine_horaire.fin_min) IS DISTINCT FROM (EXCLUDED.debut_min, EXCLUDED.fin_min)
            """, cx, tx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Jour).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Plage).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Debut).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Fin).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint });
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO vitrine_publication (id, feries, modifie_le, modifie_par) VALUES (1, $1, now(), $2)
            ON CONFLICT (id) DO UPDATE SET feries = EXCLUDED.feries, modifie_le = now(), modifie_par = EXCLUDED.modifie_par
            WHERE vitrine_publication.feries IS DISTINCT FROM EXCLUDED.feries
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(feries);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, null, ct);
        await tx.CommitAsync(ct);
    }

    public async Task EnregistrerFicheAsync(RegleFichePublique.FicheVerifiee fiche, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO vitrine_publication (id, nom_public, adresse_publique, telephone_1, telephone_2, modifie_le, modifie_par)
            VALUES (1, $1, $2, $3, $4, now(), $5)
            ON CONFLICT (id) DO UPDATE SET nom_public = EXCLUDED.nom_public, adresse_publique = EXCLUDED.adresse_publique,
                telephone_1 = EXCLUDED.telephone_1, telephone_2 = EXCLUDED.telephone_2, modifie_le = now(), modifie_par = EXCLUDED.modifie_par
            WHERE (vitrine_publication.nom_public, vitrine_publication.adresse_publique, vitrine_publication.telephone_1, vitrine_publication.telephone_2)
                  IS DISTINCT FROM (EXCLUDED.nom_public, EXCLUDED.adresse_publique, EXCLUDED.telephone_1, EXCLUDED.telephone_2)
            """, cx, tx))
        {
            cmd.Parameters.Add(TexteOuNull(fiche.Nom));
            cmd.Parameters.Add(TexteOuNull(fiche.Adresse));
            cmd.Parameters.Add(TexteOuNull(fiche.Telephone1));
            cmd.Parameters.Add(TexteOuNull(fiche.Telephone2));
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, null, ct);
        await tx.CommitAsync(ct);
    }

    private const string ColonnesException = "id, du, au, nature, plages, note, cree_le";

    public async Task<Page<ExceptionVitrine>> ExceptionsAsync(bool? aVenir, DateOnly aujourdhui, DemandePage page, CancellationToken ct = default)
    {
        // À venir : par date de début croissante ; terminées ou toutes : les plus récentes d'abord
        var filtre = aVenir switch { true => "WHERE au >= $1", false => "WHERE au < $1", null => "WHERE $1::date IS NOT NULL" };
        var ordre = aVenir == true ? "du, id" : "du DESC, id DESC";
        await using var cmd = db.CreateCommand($"""
            SELECT {ColonnesException}, count(*) OVER () FROM vitrine_exception {filtre} ORDER BY {ordre} LIMIT $2 OFFSET $3
            """);
        cmd.Parameters.AddWithValue(aujourdhui);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var lignes = new List<ExceptionVitrine>();
        var total = 0;
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                lignes.Add(LireException(r));
                total = (int)r.GetInt64(7);
            }
        if (lignes.Count == 0 && page.Page > 1)
        {
            await using var compte = db.CreateCommand($"SELECT count(*) FROM vitrine_exception {filtre}");
            compte.Parameters.AddWithValue(aujourdhui);
            total = (int)(long)(await compte.ExecuteScalarAsync(ct))!;
        }
        return new Page<ExceptionVitrine>(lignes, total, page.Page, page.Taille);
    }

    public async Task<ExceptionVitrine?> ExceptionAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {ColonnesException} FROM vitrine_exception WHERE id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireException(r) : null;
    }

    public async Task<long?> AjouterExceptionAsync(RegleExceptionVitrine.ExceptionVerifiee e, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        long id;
        try
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO vitrine_exception (du, au, nature, plages, note, cree_par) VALUES ($1, $2, $3, $4, $5, $6) RETURNING id
                """, cx, tx);
            cmd.Parameters.AddWithValue(e.Du);
            cmd.Parameters.AddWithValue(e.Au);
            cmd.Parameters.AddWithValue(e.Nature);
            cmd.Parameters.Add(new NpgsqlParameter
            {
                Value = e.Plages.Count == 0 ? DBNull.Value : e.Plages.SelectMany(p => new[] { (short)p.DebutMin, (short)p.FinMin }).ToArray(),
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint
            });
            cmd.Parameters.Add(TexteOuNull(e.Note));
            cmd.Parameters.AddWithValue(utilisateurId);
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        catch (PostgresException p) when (p.SqlState == PostgresErrorCodes.ExclusionViolation)
        {
            // Recouvre une exception déjà saisie (contrainte ex_vitrine_exception_recouvrement) : rien n'est enregistré
            await tx.RollbackAsync(ct);
            return null;
        }
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, id, ct);
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<bool> RetirerExceptionAsync(long id, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("DELETE FROM vitrine_exception WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            {
                await tx.RollbackAsync(ct);
                return false;
            }
        }
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, id, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task EnregistrerAccordAsync(int charteVersion, string charteEmpreinte, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Fiche complète et titulaire contrôlés aussi par la base (ck_vitrine_publication_accord, trg_vitrine_publication_accord)
        await using (var cmd = new NpgsqlCommand("""
            UPDATE vitrine_publication SET accord = true, charte_version = $1, charte_empreinte = $2, accord_le = now(), accord_par = $3,
                   modifie_le = now(), modifie_par = $3
            WHERE id = 1
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(charteVersion);
            cmd.Parameters.AddWithValue(charteEmpreinte);
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) != 1)
                throw new Pharma.Domain.Commun.RegleMetierException("Fiche publique absente : enregistrez d'abord la fiche.", "fiche");
        }
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, null, ct);
        await tx.CommitAsync(ct);
    }

    public async Task<bool> RetirerAccordAsync(long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE vitrine_publication SET accord = false, retrait_le = now(), modifie_le = now(), modifie_par = $1 WHERE id = 1 AND accord
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            {
                await tx.RollbackAsync(ct);
                return false;
            }
        }
        await EcrireJournalAsync(cx, tx, utilisateurId, journal, null, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static Task EcrireJournalAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long utilisateurId, JournalDansTransaction j, long? id, CancellationToken ct) =>
        Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, j.Action, j.TableCible, j.EnregistrementId ?? id, j.Details, j.PermissionCode, ct);

    private static ExceptionVitrine LireException(NpgsqlDataReader r)
    {
        var plages = r.IsDBNull(4) ? [] : r.GetFieldValue<short[]>(4);
        var liste = new List<PlageHoraire>();
        for (var i = 0; i + 1 < plages.Length; i += 2) liste.Add(new PlageHoraire(plages[i], plages[i + 1]));
        return new ExceptionVitrine(r.GetInt64(0), r.GetFieldValue<DateOnly>(1), r.GetFieldValue<DateOnly>(2), r.GetString(3), liste, Texte(r, 5),
            DateTime.SpecifyKind(r.GetDateTime(6), DateTimeKind.Utc));
    }

    private static NpgsqlParameter TexteOuNull(string? valeur) => new() { Value = (object?)valeur ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text };
    private static string? Texte(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateTime? Date(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : DateTime.SpecifyKind(r.GetDateTime(i), DateTimeKind.Utc);
}
