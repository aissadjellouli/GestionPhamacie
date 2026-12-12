using System.Globalization;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Stock;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Lot 6 H2-4 (script 236, central 124) : règlements et échanges hors demande avec les officines légères reliées. Ce qui est à annoncer est
/// lu dans le registre local (ajout seul, script 222) : règlements et échanges d'une fiche reliée (relation acceptée), enregistrés depuis
/// l'acceptation, sans lien avec une demande Tracodex envoyée par le poste (H2-5 : la remise d'une demande REÇUE de la légère est annoncée)
/// et pas encore suivis. La file du central est appliquée en une transaction avec le curseur. SQL paramétré seulement.
/// </summary>
public sealed class MouvementsLegeresSql(NpgsqlDataSource db) : IMouvementsLegeres
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Lecture commune (liste, une ligne) : à confirmer = règlement de la légère sans réponse ; contestable = à confirmer, ou remise de la
    // légère confirmée de moins de 30 jours ; jamais deux fois (décision en attente)
    private const string Selection = """
        SELECT count(*) OVER (), m.id, m.nature, m.confrere_id, c.nom, m.declare_par, m.sens, m.mode, m.montant, m.reference, m.demande_numero, m.etat,
               m.raison, m.decision IS NOT NULL, m.declare_le,
               m.nature = 'reglement' AND m.declare_par = 'legere' AND m.etat = 'annonce' AND m.decision IS NULL,
               m.decision IS NULL AND m.central_id IS NOT NULL AND m.declare_par = 'legere'
                 AND ((m.nature = 'reglement' AND m.etat = 'annonce')
                      OR (m.nature = 'echange' AND m.etat = 'confirme' AND m.declare_le >= now() - interval '30 days'))
        FROM legere_mouvement m JOIN confrere c ON c.id = m.confrere_id
        """;

    public async Task<bool> ASuivreAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT EXISTS (SELECT 1 FROM confrere WHERE officine_legere AND relation_etat = 'acceptee') OR EXISTS (SELECT 1 FROM legere_mouvement)
            """);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<IReadOnlyList<ReglementLegereAAnnoncer>> ReglementsAAnnoncerAsync(int limite, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT r.id, r.confrere_id, c.officine_reseau, r.sens, r.mode, r.montant, r.reference, r.annule_id
            FROM echange_reglement r JOIN confrere c ON c.id = r.confrere_id
            WHERE c.officine_legere AND c.relation_etat = 'acceptee' AND c.officine_reseau IS NOT NULL AND r.cree_le >= c.relation_maj
              AND NOT EXISTS (SELECT 1 FROM legere_mouvement m WHERE m.reglement_id = r.id)
            ORDER BY r.id LIMIT $1
            """);
        cmd.Parameters.AddWithValue(limite);
        var liste = new List<ReglementLegereAAnnoncer>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new ReglementLegereAAnnoncer(r.GetInt64(0), r.GetInt64(1), r.GetGuid(2), r.GetString(3), r.GetString(4), r.GetDecimal(5),
                r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetInt64(7)));
        return liste;
    }

    public async Task<IReadOnlyList<EchangeLegereAAnnoncer>> EchangesAAnnoncerAsync(int limite, CancellationToken ct = default)
    {
        // Deux minutes de délai : un échange né d'une demande Tracodex est relié à sa demande juste après son écriture.
        // H2-5 (central 126) : un échange qui sert une demande REÇUE de la légère (remise du poste) est annoncé, avec ses prix, pour entrer
        // au registre de la légère (à confirmer par elle) ; une demande ENVOYÉE à la légère reste exclue (sa remise est déjà au registre).
        await using var cmd = db.CreateCommand("""
            SELECT e.id, e.confrere_id, c.officine_reseau, e.numero, e.sens,
                   (SELECT coalesce(sum(l.quantite * l.prix_unitaire), 0) FROM echange_ligne l WHERE l.echange_id = e.id),
                   (SELECT jsonb_agg(jsonb_build_object('produit', p.nom_commercial, 'numEnregistrement', p.num_enregistrement, 'lot', lo.numero_lot,
                                                        'peremption', to_char(lo.date_peremption, 'YYYY-MM-DD'), 'quantite', l.quantite,
                                                        'prix', l.prix_unitaire) ORDER BY l.id)
                    FROM echange_ligne l JOIN lot lo ON lo.id = l.lot_id JOIN produit p ON p.id = lo.produit_id WHERE l.echange_id = e.id)::text
            FROM echange_officine e JOIN confrere c ON c.id = e.confrere_id
            WHERE c.officine_legere AND c.relation_etat = 'acceptee' AND c.officine_reseau IS NOT NULL
              AND e.cree_le >= c.relation_maj AND e.cree_le < now() - interval '2 minutes'
              AND EXISTS (SELECT 1 FROM echange_ligne l WHERE l.echange_id = e.id)
              AND NOT EXISTS (SELECT 1 FROM demande_confrere d WHERE d.echange_id = e.id)
              AND NOT EXISTS (SELECT 1 FROM legere_mouvement m WHERE m.echange_id = e.id)
            ORDER BY e.id LIMIT $1
            """);
        cmd.Parameters.AddWithValue(limite);
        var liste = new List<EchangeLegereAAnnoncer>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var lignes = JsonSerializer.Deserialize<List<LigneEchangeLegere>>(r.IsDBNull(6) ? "[]" : r.GetString(6), Json) ?? [];
            liste.Add(new EchangeLegereAAnnoncer(r.GetInt64(0), r.GetInt64(1), r.GetGuid(2), r.GetString(3), r.GetString(4), r.GetDecimal(5), lignes));
        }
        return liste;
    }

    public async Task NoterAnnonceAsync(string nature, long localId, long confrereId, string statut, Guid? centralId, string sens, string? mode, decimal montant,
        string? reference, CancellationToken ct = default)
    {
        // ok : annonce suivie ; confirme : rapprochée d'un règlement de la légère (ligne déjà relevée ou non) ; annule : annulation d'un
        // règlement sans réponse (retiré au central) ; autre statut : refusé, gardé au poste seulement (jamais renvoyé)
        var (etat, raison, central) = statut switch
        {
            "ok" when centralId is not null => (RegleMouvementsLegeres.Annonce, (string?)null, centralId),
            "confirme" when centralId is not null => (RegleMouvementsLegeres.Confirme, null, centralId),
            "annule" => (RegleMouvementsLegeres.Annule, "Annulation d'un règlement encore sans réponse : retiré au serveur central.", (Guid?)null),
            _ => (RegleMouvementsLegeres.Refuse, RegleMouvementsLegeres.RaisonRefus(statut), (Guid?)null),
        };
        var reglement = nature == RegleMouvementsLegeres.Reglement;
        await using var cmd = db.CreateCommand($"""
            INSERT INTO legere_mouvement (central_id, nature, confrere_id, reglement_id, echange_id, declare_par, sens, mode, montant, reference, etat, raison,
                                          declare_le, central_maj)
            VALUES ($1, $2, $3, $4, $5, 'poste', $6, $7, $8, $9, $10, $11,
                    coalesce((SELECT cree_le FROM {(reglement ? "echange_reglement" : "echange_officine")} WHERE id = $12), now()), NULL)
            ON CONFLICT (central_id) DO UPDATE SET
                reglement_id = coalesce(legere_mouvement.reglement_id, EXCLUDED.reglement_id), etat = EXCLUDED.etat
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)central ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
        cmd.Parameters.AddWithValue(nature);
        cmd.Parameters.AddWithValue(confrereId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = reglement ? localId : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(new NpgsqlParameter { Value = reglement ? DBNull.Value : localId, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.AddWithValue(sens);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)mode ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(montant);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)reference ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(etat);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)raison ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(localId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<DecisionLegereATransmettre>> DecisionsAsync(int limite, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, nature, central_id, decision_raison FROM legere_mouvement
            WHERE decision IS NOT NULL AND central_id IS NOT NULL ORDER BY id LIMIT $1
            """);
        cmd.Parameters.AddWithValue(limite);
        var liste = new List<DecisionLegereATransmettre>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new DecisionLegereATransmettre(r.GetInt64(0), r.GetString(1), r.GetGuid(2), r.GetString(3)));
        return liste;
    }

    public async Task NoterDecisionAsync(long id, string statut, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE legere_mouvement SET
                etat = CASE WHEN $2 THEN 'conteste' ELSE etat END, raison = CASE WHEN $2 THEN decision_raison ELSE raison END,
                decision = NULL, decision_raison = NULL, decision_par = NULL
            WHERE id = $1 AND decision IS NOT NULL
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(statut == "ok");
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<DateTime?> CurseurAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT legere_depuis FROM confrere_releve WHERE id = 1");
        return await cmd.ExecuteScalarAsync(ct) is DateTime d ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;
    }

    public async Task<int> AppliquerAsync(IReadOnlyList<MouvementLegereCentral> mouvements, DateTime? curseur, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var changees = 0;
        foreach (var m in mouvements)
        {
            var reglement = m.Nature == RegleMouvementsLegeres.Reglement;
            // Fiche reliée à cette légère ; sans fiche (relation retirée et fiche déliée), le mouvement n'est pas suivi au poste
            await using var lire = new NpgsqlCommand("""
                SELECT (SELECT id FROM confrere WHERE officine_reseau = $1 ORDER BY officine_legere DESC, id LIMIT 1),
                       (SELECT etat FROM legere_mouvement WHERE central_id = $2)
                """, cx, tx);
            lire.Parameters.AddWithValue(m.Legere);
            lire.Parameters.AddWithValue(m.Id);
            long? confrere = null; string? avant = null;
            await using (var r = await lire.ExecuteReaderAsync(ct))
                if (await r.ReadAsync(ct)) { confrere = r.IsDBNull(0) ? null : r.GetInt64(0); avant = r.IsDBNull(1) ? null : r.GetString(1); }
            if (confrere is not { } confrereId || avant == m.Etat) continue;
            // Lien avec le règlement ou l'échange local (id du poste rendu par le central), s'il existe, est de cette fiche et n'est pas
            // déjà relié à un autre mouvement
            await using var cmd = new NpgsqlCommand($"""
                INSERT INTO legere_mouvement (central_id, nature, confrere_id, reglement_id, echange_id, declare_par, sens, mode, montant, reference,
                                              demande_numero, etat, raison, declare_le, central_maj)
                VALUES ($1, $2, $3,
                        {(reglement ? "(SELECT x.id FROM echange_reglement x WHERE x.id = $4 AND x.confrere_id = $3 AND NOT EXISTS (SELECT 1 FROM legere_mouvement y WHERE y.reglement_id = x.id AND y.central_id IS DISTINCT FROM $1))" : "NULL")},
                        {(reglement ? "NULL" : "(SELECT x.id FROM echange_officine x WHERE x.id = $4 AND x.confrere_id = $3 AND NOT EXISTS (SELECT 1 FROM legere_mouvement y WHERE y.echange_id = x.id AND y.central_id IS DISTINCT FROM $1))")},
                        $5, $6, $7, $8, $9, $10, $11, $12, $13, $14)
                ON CONFLICT (central_id) DO UPDATE SET
                    etat = EXCLUDED.etat, raison = EXCLUDED.raison, central_maj = EXCLUDED.central_maj,
                    reglement_id = coalesce(legere_mouvement.reglement_id, EXCLUDED.reglement_id),
                    echange_id = coalesce(legere_mouvement.echange_id, EXCLUDED.echange_id),
                    decision = CASE WHEN EXCLUDED.etat IN ('conteste', 'annule') THEN NULL ELSE legere_mouvement.decision END,
                    decision_raison = CASE WHEN EXCLUDED.etat IN ('conteste', 'annule') THEN NULL ELSE legere_mouvement.decision_raison END,
                    decision_par = CASE WHEN EXCLUDED.etat IN ('conteste', 'annule') THEN NULL ELSE legere_mouvement.decision_par END
                RETURNING id
                """, cx, tx);
            cmd.Parameters.AddWithValue(m.Id);
            cmd.Parameters.AddWithValue(m.Nature);
            cmd.Parameters.AddWithValue(confrereId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)m.PosteRef ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.AddWithValue(m.DeclarePar);
            cmd.Parameters.AddWithValue(m.Sens);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)m.Mode ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(m.Montant);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(m.Reference, 100) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(m.DemandeNumero, 30) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(m.Etat);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(m.Raison, 300) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(DateTime.SpecifyKind(m.DeclareLeUtc, DateTimeKind.Utc));
            cmd.Parameters.AddWithValue(DateTime.SpecifyKind(m.ModifieLeUtc, DateTimeKind.Utc));
            var id = (long)(await cmd.ExecuteScalarAsync(ct))!;
            changees++;
            // Journal sans utilisateur local : l'état vient du central (réponse de la légère, ou déclaration de la légère)
            await using var j = new NpgsqlCommand("""
                INSERT INTO journal_audit (utilisateur_id, action, table_cible, enregistrement_id, details) VALUES (NULL, $1, 'legere_mouvement', $2, $3)
                """, cx, tx);
            j.Parameters.AddWithValue("legere_mouvement_" + m.Etat);
            j.Parameters.AddWithValue(id);
            j.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Jsonb,
                Value = JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["officine_legere"] = m.LegereNom, ["nature"] = reglement ? "règlement" : "échange", ["declare_par"] = m.DeclarePar == "poste" ? "poste" : "officine légère",
                    ["montant"] = m.Montant.ToString("0.00", CultureInfo.InvariantCulture), ["etat"] = RegleMouvementsLegeres.Libelle(m.Etat), ["raison"] = m.Raison
                })
            });
            await j.ExecuteNonQueryAsync(ct);
        }
        await using (var c = new NpgsqlCommand("UPDATE confrere_releve SET legere_depuis = $1 WHERE id = 1", cx, tx))
        {
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)curseur ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            await c.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return changees;
    }

    public async Task<Page<MouvementLegereLocal>> ListerAsync(bool aTraiter, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(Selection + """

            WHERE NOT $1 OR (m.nature = 'reglement' AND m.declare_par = 'legere' AND m.etat = 'annonce' AND m.decision IS NULL)
            ORDER BY m.declare_le DESC, m.id DESC OFFSET $2 LIMIT $3
            """);
        cmd.Parameters.AddWithValue(aTraiter);
        cmd.Parameters.AddWithValue(page.Decalage);
        cmd.Parameters.AddWithValue(page.Taille);
        var (lignes, total) = await LireAsync(cmd, ct);
        return new Page<MouvementLegereLocal>(lignes, total, page.Page, page.Taille);
    }

    public async Task<int> ATraiterAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT count(*)::int FROM legere_mouvement WHERE nature = 'reglement' AND declare_par = 'legere' AND etat = 'annonce' AND decision IS NULL
            """);
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<MouvementLegereLocal?> LireAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(Selection + "\nWHERE m.id = $1");
        cmd.Parameters.AddWithValue(id);
        var (lignes, _) = await LireAsync(cmd, ct);
        return lignes.Count == 0 ? null : lignes[0];
    }

    public async Task ContesterAsync(long id, string raison, long utilisateurId, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE legere_mouvement SET decision = 'contester', decision_raison = $2, decision_par = $3 WHERE id = $1 AND decision IS NULL
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(raison);
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) return;
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, "legere_mouvement_contestation", "legere_mouvement", id,
            new Dictionary<string, object?> { ["raison"] = raison }, Pharma.Domain.Securite.Permissions.StockEchanger, ct);
        await tx.CommitAsync(ct);
    }

    private static async Task<(List<MouvementLegereLocal>, int)> LireAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var liste = new List<MouvementLegereLocal>();
        var total = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            total = (int)r.GetInt64(0);
            liste.Add(new MouvementLegereLocal(r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetString(6),
                r.IsDBNull(7) ? null : r.GetString(7), r.GetDecimal(8), r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10),
                r.GetString(11), r.IsDBNull(12) ? null : r.GetString(12), r.GetBoolean(13), r.GetDateTime(14), r.GetBoolean(15), r.GetBoolean(16)));
        }
        return (liste, total);
    }

    private static string? Borne(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
