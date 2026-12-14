using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Demandes entre officines par le central (script 225, lot 2c) : demandes à transmettre, état au central des demandes envoyées,
/// demandes reçues d'une officine du groupe, curseur de la relève, lien d'une fiche confrère à une officine du groupe.
/// SQL paramétré seulement ; la file du central est appliquée en une transaction avec le curseur.
/// </summary>
public sealed class DemandesConfrereReseauSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null) : IDemandesConfrereReseau
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public async Task<IReadOnlyList<DemandeReseauAEnvoyer>> AEnvoyerAsync(int max, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT d.id, d.numero, c.officine_reseau, u.nom_complet, d.patient_attend,
                   (SELECT coalesce(jsonb_agg(jsonb_build_object('rang', x.rang, 'produit', x.nom, 'num_enregistrement', x.num_enregistrement,
                                                                 'code_barre', x.code_barre, 'quantite', x.quantite) ORDER BY x.rang), '[]'::jsonb)::text
                    FROM (SELECT row_number() OVER (ORDER BY l.id)::int AS rang, left(p.nom_commercial, 200) AS nom, p.num_enregistrement, p.code_barre,
                                 least(l.quantite, 999) AS quantite
                          FROM demande_confrere_ligne l JOIN produit p ON p.id = l.produit_id WHERE l.demande_id = d.id) x)
            FROM demande_confrere d JOIN confrere c ON c.id = d.confrere_id JOIN utilisateur u ON u.id = d.utilisateur_id
            WHERE d.canal = 'reseau' AND d.central_etat = 'a_envoyer' AND d.statut = 'ouverte' AND c.officine_reseau IS NOT NULL
            ORDER BY d.id LIMIT $1
            """);
        cmd.Parameters.AddWithValue(max);
        var liste = new List<DemandeReseauAEnvoyer>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new DemandeReseauAEnvoyer(r.GetInt64(0), r.GetString(1), r.GetGuid(2), RegleDemandesReseau.Employe(r.GetString(3)), r.GetBoolean(4),
                JsonSerializer.Deserialize<List<LigneDemandeReseau>>(r.GetString(5), Json) ?? []));
        return liste;
    }

    public Task MarquerEnvoyeeAsync(long id, Guid centralId, CancellationToken ct = default) =>
        ExecuterAsync("UPDATE demande_confrere SET central_id = $2, central_etat = 'envoyee', central_raison = NULL WHERE id = $1 AND central_etat = 'a_envoyer'",
            ct, id, centralId);

    public Task MarquerNonTransmiseAsync(long id, string raison, CancellationToken ct = default) =>
        ExecuterAsync("UPDATE demande_confrere SET central_etat = 'refusee', central_raison = left($2, 200), central_maj = now() WHERE id = $1 AND central_etat = 'a_envoyer'",
            ct, id, raison);

    public async Task<int> AbandonnerNonTransmisesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE demande_confrere SET central_etat = 'annulee', central_maj = now()
            WHERE canal = 'reseau' AND central_etat = 'a_envoyer' AND statut <> 'ouverte'
            """);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<(long Id, Guid CentralId, string Raison)>> AAnnulerAsync(int max, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, central_id, coalesce(nullif(left(raison_annulation, 200), ''), 'Annulée par l''officine')
            FROM demande_confrere
            WHERE canal = 'reseau' AND statut = 'annulee' AND central_id IS NOT NULL AND central_etat IN ('envoyee', 'acceptee')
            ORDER BY id LIMIT $1
            """);
        cmd.Parameters.AddWithValue(max);
        var liste = new List<(long, Guid, string)>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var raison = r.GetString(2);
            liste.Add((r.GetInt64(0), r.GetGuid(1), raison.Length < 3 ? "Annulée par l'officine" : raison));
        }
        return liste;
    }

    public async Task<IReadOnlyList<(long Id, Guid CentralId)>> ACloturerAsync(int max, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, central_id FROM demande_confrere
            WHERE canal = 'reseau' AND statut = 'recue' AND central_id IS NOT NULL AND central_etat = 'remise'
            ORDER BY id LIMIT $1
            """);
        cmd.Parameters.AddWithValue(max);
        var liste = new List<(long, Guid)>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add((r.GetInt64(0), r.GetGuid(1)));
        return liste;
    }

    // Lot 2c-4 : remises écrites en local (échange donné relié, lots gardés) que le central n'a pas encore prises
    public async Task<IReadOnlyList<(long Id, Guid CentralId, IReadOnlyList<LotRemis> Lots)>> ARemettreAsync(int max, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, central_id, remise::text FROM demande_confrere_recue
            WHERE etat = 'acceptee' AND echange_id IS NOT NULL AND remise IS NOT NULL AND echeance > now()
            ORDER BY id LIMIT $1
            """);
        cmd.Parameters.AddWithValue(max);
        var liste = new List<(long, Guid, IReadOnlyList<LotRemis>)>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add((r.GetInt64(0), r.GetGuid(1), JsonSerializer.Deserialize<List<LotRemis>>(r.GetString(2), Json) ?? []));
        return liste;
    }

    public async Task MarquerRemiseAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE demande_confrere_recue SET etat = 'remise' WHERE id = $1 AND etat = 'acceptee' AND echange_id IS NOT NULL");
        cmd.Parameters.AddWithValue(id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Produit reconnu : même code-barres, sinon même n° d'enregistrement, sinon même nom commercial (casse ignorée) ; le plus ancien en cas d'égalité
    public async Task<IReadOnlyDictionary<int, long>> ProduitsLocauxAsync(IReadOnlyList<LigneDemandeReseau> lignes, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT x.rang, p.id
            FROM jsonb_to_recordset($1) AS x(rang int, produit text, num_enregistrement text, code_barre text)
            CROSS JOIN LATERAL (
                SELECT p.id FROM produit p
                WHERE (nullif(x.code_barre, '') IS NOT NULL AND p.code_barre = x.code_barre)
                   OR (nullif(x.num_enregistrement, '') IS NOT NULL AND p.num_enregistrement = x.num_enregistrement)
                   OR lower(p.nom_commercial) = lower(x.produit)
                ORDER BY (nullif(x.code_barre, '') IS NOT NULL AND p.code_barre = x.code_barre) DESC,
                         (nullif(x.num_enregistrement, '') IS NOT NULL AND p.num_enregistrement = x.num_enregistrement) DESC, p.id
                LIMIT 1) p
            """);
        JsonB(cmd, JsonSerializer.Serialize(lignes, Json));
        var d = new Dictionary<int, long>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) d[r.GetInt32(0)] = r.GetInt64(1);
        return d;
    }

    public Task MarquerEtatAsync(long id, string etat, CancellationToken ct = default) =>
        ExecuterAsync("UPDATE demande_confrere SET central_etat = $2 WHERE id = $1 AND canal = 'reseau'", ct, id, etat);

    public async Task<DateTime?> CurseurAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT depuis FROM confrere_releve WHERE id = 1");
        return await cmd.ExecuteScalarAsync(ct) is DateTime d ? d : null;
    }

    public async Task<BilanFileConfreres> AppliquerAsync(IReadOnlyList<DemandeCentraleConfrere> file, DateTime? curseurUtc, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        int recues = 0, changees = 0;
        foreach (var d in file)
        {
            var reponse = d.Reponse is null ? null : JsonSerializer.Serialize(d.Reponse, Json);
            var remise = d.Remise is null ? null : JsonSerializer.Serialize(d.Remise, Json);
            if (d.Sens == "envoyee")
            {
                // État d'une demande envoyée : seulement s'il est plus récent que celui gardé (une relève en retard ne revient pas en arrière)
                await using var maj = new NpgsqlCommand("""
                    UPDATE demande_confrere SET central_etat = $2, central_raison = $3, central_reponse = $4, central_remise = $5, central_maj = $6
                    WHERE central_id = $1 AND (central_maj IS NULL OR central_maj < $6)
                      AND (central_etat IS DISTINCT FROM $2 OR central_reponse IS DISTINCT FROM $4 OR central_remise IS DISTINCT FROM $5)
                    """, cx, tx);
                maj.Parameters.AddWithValue(d.Id);
                maj.Parameters.AddWithValue(d.Etat);
                Texte(maj, d.Raison);
                JsonB(maj, reponse);
                JsonB(maj, remise);
                maj.Parameters.AddWithValue(d.ModifieLeUtc);
                changees += await maj.ExecuteNonQueryAsync(ct);
                continue;
            }
            if (d.Sens != "recue") continue;
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO demande_confrere_recue (central_id, numero, officine_reseau, confrere_id, officine_nom, officine_telephone, officine_wilaya, employe,
                                                    patient_attend, lignes, etat, raison, reponse, remise, echeance, envoyee_le, central_maj)
                VALUES ($1, $2, $3, (SELECT id FROM confrere WHERE officine_reseau = $3), left($4, 200), left($5, 40), left($6, 4), left($7, 80),
                        $8, $9, $10, $11, $12, $13, $14, $15, $16)
                ON CONFLICT (central_id) DO UPDATE SET etat = EXCLUDED.etat, raison = EXCLUDED.raison, reponse = EXCLUDED.reponse,
                    remise = coalesce(EXCLUDED.remise, demande_confrere_recue.remise),
                    echeance = EXCLUDED.echeance, central_maj = EXCLUDED.central_maj, officine_nom = EXCLUDED.officine_nom,
                    officine_telephone = EXCLUDED.officine_telephone, officine_wilaya = EXCLUDED.officine_wilaya
                WHERE demande_confrere_recue.central_maj < EXCLUDED.central_maj
                RETURNING (xmax = 0)
                """, cx, tx);
            cmd.Parameters.AddWithValue(d.Id);
            cmd.Parameters.AddWithValue(d.Numero);
            cmd.Parameters.AddWithValue(d.OfficineId);
            cmd.Parameters.AddWithValue(d.OfficineNom);
            Texte(cmd, d.OfficineTelephone);
            Texte(cmd, d.OfficineWilaya);
            cmd.Parameters.AddWithValue(RegleDemandesReseau.Employe(d.Employe));
            cmd.Parameters.AddWithValue(d.PatientAttend);
            JsonB(cmd, JsonSerializer.Serialize(d.Lignes, Json));
            cmd.Parameters.AddWithValue(d.Etat);
            Texte(cmd, d.Raison);
            JsonB(cmd, reponse);
            JsonB(cmd, remise);
            cmd.Parameters.AddWithValue(d.EcheanceUtc);
            cmd.Parameters.AddWithValue(d.CreeLeUtc);
            cmd.Parameters.AddWithValue(d.ModifieLeUtc);
            if (await cmd.ExecuteScalarAsync(ct) is bool nouvelle)
            {
                if (nouvelle) recues++;
                else changees++;
            }
        }
        if (curseurUtc is { } c)
        {
            await using var cur = new NpgsqlCommand("UPDATE confrere_releve SET depuis = $1, maj_le = now() WHERE id = 1 AND (depuis IS NULL OR depuis < $1)", cx, tx);
            cur.Parameters.AddWithValue(c);
            await cur.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return new BilanFileConfreres(recues, changees);
    }

    private const string ColonnesRecue = """
        r.id, r.central_id, r.numero, r.officine_nom, r.officine_telephone,
        CASE WHEN r.officine_wilaya IS NULL THEN NULL WHEN w.nom IS NULL THEN r.officine_wilaya ELSE r.officine_wilaya || ' · ' || w.nom END,
        r.confrere_id, r.employe, r.patient_attend, r.lignes::text, r.etat, r.raison, r.reponse::text, r.remise::text, r.echeance, r.envoyee_le,
        r.recue_le, u.nom_complet, r.repondue_le, r.echange_id, e.numero
        FROM demande_confrere_recue r LEFT JOIN wilaya w ON w.code = r.officine_wilaya LEFT JOIN utilisateur u ON u.id = r.repondue_par
        LEFT JOIN echange_officine e ON e.id = r.echange_id
        """;

    public async Task<Page<DemandeRecue>> RecuesAsync(string? etat, DemandePage page, CancellationToken ct = default)
    {
        const string Filtre = """
            WHERE ($1::text IS NULL OR ($1 = 'a_traiter' AND r.etat = 'envoyee' AND r.echeance > now()) OR r.etat = $1)
            """;
        void Parametres(NpgsqlCommand c) => c.Parameters.Add(new NpgsqlParameter { Value = (object?)etat ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        int total;
        await using (var compte = db.CreateCommand("SELECT count(*)::int FROM demande_confrere_recue r " + Filtre))
        {
            Parametres(compte);
            total = (int)(await compte.ExecuteScalarAsync(ct))!;
        }
        // À traiter d'abord (échéance la plus proche en tête), puis les plus récentes
        await using var cmd = db.CreateCommand("SELECT " + ColonnesRecue + " " + Filtre + """
             ORDER BY (r.etat = 'envoyee' AND r.echeance > now()) DESC, CASE WHEN r.etat = 'envoyee' THEN r.echeance END, r.recue_le DESC, r.id DESC
             LIMIT $2 OFFSET $3
            """);
        Parametres(cmd);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        return new Page<DemandeRecue>(await LireRecuesAsync(cmd, ct), total, page.Page, page.Taille);
    }

    public async Task<DemandeRecue?> RecueAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT " + ColonnesRecue + " WHERE r.id = $1");
        cmd.Parameters.AddWithValue(id);
        return (await LireRecuesAsync(cmd, ct)).FirstOrDefault();
    }

    public async Task<int> RecuesATraiterAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT count(*)::int FROM demande_confrere_recue WHERE etat = 'envoyee' AND echeance > now()");
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task EnregistrerReponseAsync(long id, string etat, string? raison, IReadOnlyList<QuantiteAccordee>? quantites, long utilisateurId,
        JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE demande_confrere_recue SET etat = $2, raison = $3, reponse = coalesce($4, reponse), repondue_par = $5, repondue_le = now()
            WHERE id = $1 AND etat = 'envoyee'
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(etat);
            Texte(cmd, raison);
            JsonB(cmd, quantites is null ? null : JsonSerializer.Serialize(quantites, Json));
            cmd.Parameters.AddWithValue(utilisateurId);
            // Déjà changée par la relève (même réponse vue au central) : rien à écrire, le journal garde l'action de l'employé
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    public async Task RelierAsync(long confrereId, Guid? officine, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE confrere SET officine_reseau = $2, modifie_le = now(), modifie_par = $3
            WHERE id = $1 AND officine_reseau IS DISTINCT FROM $2
              AND ($2::uuid IS NULL OR NOT EXISTS (SELECT 1 FROM confrere WHERE officine_reseau = $2 AND id <> $1))
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(confrereId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)officine ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            {
                await using var deja = new NpgsqlCommand("SELECT nom FROM confrere WHERE officine_reseau = $1 AND id <> $2", cx, tx);
                deja.Parameters.Add(new NpgsqlParameter { Value = (object?)officine ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
                deja.Parameters.AddWithValue(confrereId);
                if (officine is not null && await deja.ExecuteScalarAsync(ct) is string autre)
                    throw new RegleMetierException($"Cette officine est déjà reliée à la fiche « {autre} ».", "officine");
                return; // déjà dans cet état : rien à faire ni à journaliser
            }
        }
        // Les demandes reçues de cette officine pointent vers la fiche (solde des échanges)
        if (officine is { } o)
        {
            await using var recues = new NpgsqlCommand("UPDATE demande_confrere_recue SET confrere_id = $2 WHERE officine_reseau = $1 AND confrere_id IS DISTINCT FROM $2", cx, tx);
            recues.Parameters.AddWithValue(o);
            recues.Parameters.AddWithValue(confrereId);
            await recues.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    // ---- H2-1 (script 235, central 121) : mise en relation d'une fiche confrère avec une officine légère ----

    public async Task EnregistrerRelationAsync(long confrereId, Guid relation, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE confrere SET relation_legere = $2, relation_etat = 'demandee', relation_maj = now(), officine_legere = false,
                                modifie_le = now(), modifie_par = $3
            WHERE id = $1 AND officine_reseau IS NULL AND coalesce(relation_etat, '') NOT IN ('demandee', 'acceptee')
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(confrereId);
            cmd.Parameters.AddWithValue(relation);
            cmd.Parameters.AddWithValue(utilisateurId);
            // Fiche changée entre la lecture et l'écriture : la demande reste au central, elle se retire depuis la fiche qui l'a
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) throw new RegleMetierException("La fiche a changé entre-temps : rouvrez-la.", "confrere");
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    public async Task RetirerRelationAsync(long confrereId, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE confrere SET relation_etat = 'retiree', relation_maj = now(),
                                officine_reseau = CASE WHEN officine_legere THEN NULL ELSE officine_reseau END, officine_legere = false,
                                modifie_le = now(), modifie_par = $2
            WHERE id = $1 AND relation_etat IN ('demandee', 'acceptee')
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(confrereId);
            cmd.Parameters.AddWithValue(utilisateurId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) return; // déjà close (relève passée entre-temps) : rien à journaliser
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    public async Task RetirerRelationPasseeAsync(long confrereId, Guid officine, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Script central 131 : la relation est close au central ; la fiche reliée par la reprise est déliée (déjà déliée : journal quand même,
        // le retrait a eu lieu au central)
        await using (var cmd = new NpgsqlCommand("""
            UPDATE confrere SET officine_reseau = NULL, modifie_le = now(), modifie_par = $3
            WHERE id = $1 AND officine_reseau = $2
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(confrereId);
            cmd.Parameters.AddWithValue(officine);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    public async Task<bool> RelationsASuivreAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT EXISTS (SELECT 1 FROM confrere WHERE relation_etat IN ('demandee', 'acceptee'))");
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<int> AppliquerRelationsAsync(IReadOnlyList<RelationLegereCentrale> relations, CancellationToken ct = default)
    {
        if (relations.Count == 0) return 0;
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Script 238 : fiche en conflit (autre fiche déjà reliée à la même légère) notée sur la fiche
        bool conflitPresent;
        await using (var present = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'confrere' AND column_name = 'relation_conflit_id')", cx, tx))
            conflitPresent = (bool)(await present.ExecuteScalarAsync(ct))!;
        var changees = 0;
        foreach (var r in relations)
        {
            // Acceptée : fiche reliée à la légère (sauf si une autre fiche l'est déjà) ; refusée ou retirée : fiche déliée. Les états ne font
            // qu'avancer (demandee → acceptee → retiree ; demandee → refusee ou retiree) : « demandee » ne s'applique jamais, une relation
            // close ne se rouvre jamais (une relève en retard ne revient pas en arrière, sans comparer l'heure du poste à celle du central).
            // Légère passée au logiciel complet (script central 129, décision du titulaire du 2026-12-12) : la fiche reste reliée mais n'est
            // plus « officine légère » (continuité des relations). Relation close : une fiche reliée par la relation est déliée.
            if (r.Etat == RegleRelationsLegeres.Demandee) continue;
            var acceptee = r.Etat == RegleRelationsLegeres.Acceptee && r.Legere is not null;
            await using var cmd = new NpgsqlCommand($"""
                UPDATE confrere c SET relation_etat = $2, relation_maj = $3,
                    officine_reseau = CASE WHEN $4 THEN $5 WHEN c.officine_legere OR c.relation_etat = 'acceptee' THEN NULL ELSE c.officine_reseau END,
                    officine_legere = $4 AND NOT $6{(conflitPresent ? ", relation_conflit_id = NULL" : "")}
                WHERE c.relation_legere = $1 AND c.relation_etat IN ('demandee', 'acceptee') AND c.relation_etat IS DISTINCT FROM $2
                  AND (NOT $4 OR NOT EXISTS (SELECT 1 FROM confrere x WHERE x.officine_reseau = $5 AND x.id <> c.id))
                RETURNING c.id, c.nom
                """, cx, tx);
            cmd.Parameters.AddWithValue(r.Id);
            cmd.Parameters.AddWithValue(r.Etat);
            cmd.Parameters.AddWithValue(r.ModifieLeUtc);
            cmd.Parameters.AddWithValue(acceptee);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)r.Legere ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            cmd.Parameters.AddWithValue(acceptee && r.Passee);
            long? id = null; string? nom = null;
            await using (var lu = await cmd.ExecuteReaderAsync(ct))
                if (await lu.ReadAsync(ct)) { id = lu.GetInt64(0); nom = lu.GetString(1); }
            if (id is null && acceptee)
            {
                changees += await PasseeOuConflitAsync(cx, tx, r, conflitPresent, ct);
                continue;
            }
            if (id is not { } confrereId) continue;
            changees++;
            if (acceptee)
            {
                // Les demandes reçues de la légère pointent vers la fiche (solde des échanges)
                await using var recues = new NpgsqlCommand(
                    "UPDATE demande_confrere_recue SET confrere_id = $2 WHERE officine_reseau = $1 AND confrere_id IS DISTINCT FROM $2", cx, tx);
                recues.Parameters.AddWithValue(r.Legere!.Value);
                recues.Parameters.AddWithValue(confrereId);
                await recues.ExecuteNonQueryAsync(ct);
            }
            // Journal sans utilisateur local : la réponse vient de l'officine légère (ou d'un retrait), lue au central
            await using var j = new NpgsqlCommand("""
                INSERT INTO journal_audit (utilisateur_id, action, table_cible, enregistrement_id, details) VALUES (NULL, $1, 'confrere', $2, $3)
                """, cx, tx);
            j.Parameters.AddWithValue("confrere_relation_legere_" + r.Etat);
            j.Parameters.AddWithValue(confrereId);
            JsonB(j, JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["confrere"] = nom, ["etat"] = RegleRelationsLegeres.Libelle(r.Etat), ["officine_legere"] = acceptee ? r.Nom : null,
                ["retiree_par"] = r.RetireePar
            }, Json));
            await j.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return changees;
    }

    /// <summary>
    /// Relation acceptée déjà appliquée ou non applicable : légère passée au logiciel complet (fiche plus « officine légère ») ; ou acceptation
    /// non appliquée parce qu'une autre fiche est déjà reliée à cette officine (recommandation 7 de H2-1, décision du titulaire du
    /// 2026-12-12 : la fiche dit laquelle). Journal une fois par changement ; rend le nombre de fiches changées.
    /// </summary>
    private static async Task<int> PasseeOuConflitAsync(NpgsqlConnection cx, NpgsqlTransaction tx, RelationLegereCentrale r, bool conflitPresent,
        CancellationToken ct)
    {
        long? id = null; string? nom = null; string action; object? autre = null;
        if (r.Passee)
        {
            await using var cmd = new NpgsqlCommand("""
                UPDATE confrere c SET officine_legere = false WHERE c.relation_legere = $1 AND c.relation_etat = 'acceptee' AND c.officine_legere
                RETURNING c.id, c.nom
                """, cx, tx);
            cmd.Parameters.AddWithValue(r.Id);
            await using (var lu = await cmd.ExecuteReaderAsync(ct))
                if (await lu.ReadAsync(ct)) { id = lu.GetInt64(0); nom = lu.GetString(1); }
            action = "confrere_relation_legere_passee";
        }
        else
        {
            if (!conflitPresent) return 0;
            await using var cmd = new NpgsqlCommand("""
                WITH autre AS (SELECT x.id, x.nom FROM confrere x WHERE x.officine_reseau = $2 ORDER BY x.id LIMIT 1)
                UPDATE confrere c SET relation_conflit_id = autre.id FROM autre
                WHERE c.relation_legere = $1 AND c.relation_etat = 'demandee' AND c.id <> autre.id AND c.relation_conflit_id IS DISTINCT FROM autre.id
                RETURNING c.id, c.nom, autre.nom
                """, cx, tx);
            cmd.Parameters.AddWithValue(r.Id);
            cmd.Parameters.Add(new NpgsqlParameter { Value = r.Legere!.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            await using (var lu = await cmd.ExecuteReaderAsync(ct))
                if (await lu.ReadAsync(ct)) { id = lu.GetInt64(0); nom = lu.GetString(1); autre = lu.GetString(2); }
            action = "confrere_relation_legere_non_appliquee";
        }
        if (id is not { } confrereId) return 0;
        await using var j = new NpgsqlCommand("""
            INSERT INTO journal_audit (utilisateur_id, action, table_cible, enregistrement_id, details) VALUES (NULL, $1, 'confrere', $2, $3)
            """, cx, tx);
        j.Parameters.AddWithValue(action);
        j.Parameters.AddWithValue(confrereId);
        JsonB(j, JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["confrere"] = nom, ["officine_legere"] = r.Nom, ["fiche_deja_reliee"] = autre,
            ["passee_logiciel_complet"] = r.Passee ? true : null
        }, Json));
        await j.ExecuteNonQueryAsync(ct);
        return 1;
    }

    private static async Task<List<DemandeRecue>> LireRecuesAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var liste = new List<DemandeRecue>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            liste.Add(new DemandeRecue(r.GetInt64(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetInt64(6), r.GetString(7), r.GetBoolean(8),
                JsonSerializer.Deserialize<List<LigneDemandeReseau>>(r.GetString(9), Json) ?? [], r.GetString(10), r.IsDBNull(11) ? null : r.GetString(11),
                r.IsDBNull(12) ? null : JsonSerializer.Deserialize<List<QuantiteAccordee>>(r.GetString(12), Json),
                r.IsDBNull(13) ? null : JsonSerializer.Deserialize<List<LotRemis>>(r.GetString(13), Json),
                r.GetDateTime(14), r.GetDateTime(15), r.GetDateTime(16), r.IsDBNull(17) ? null : r.GetString(17),
                r.IsDBNull(18) ? null : r.GetDateTime(18), r.IsDBNull(19) ? null : r.GetInt64(19), r.IsDBNull(20) ? null : r.GetString(20)));
        }
        return liste;
    }

    private async Task ExecuterAsync(string sql, CancellationToken ct, params object[] valeurs)
    {
        await using var cmd = db.CreateCommand(sql);
        foreach (var v in valeurs) cmd.Parameters.AddWithValue(v);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static void Texte(NpgsqlCommand c, string? v) => c.Parameters.Add(new NpgsqlParameter { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });

    private static void JsonB(NpgsqlCommand c, string? v) => c.Parameters.Add(new NpgsqlParameter { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Jsonb });
}
