using Npgsql;
using NpgsqlTypes;
using Pharma.Patient.Comptes;

namespace Pharma.Patient.Donnees;

/// <summary>Transaction en cours (connexion + transaction) transmise aux méthodes du dépôt qui doivent s'y joindre.</summary>
public sealed record Tx(NpgsqlConnection Cx, NpgsqlTransaction T);

/// <summary>
/// Accès à la base « qarib_patient » par le rôle applicatif (lignes seulement, aucun droit de définition). SQL toujours paramétré ;
/// jamais de téléphone en clair, de jeton ni de code : seulement les chiffrés et les empreintes calculés par le service.
/// </summary>
public sealed class DepotPatient(NpgsqlDataSource source)
{
    private NpgsqlCommand Cmd(string sql, Tx? tx) => tx is null ? source.CreateCommand(sql) : new NpgsqlCommand(sql, tx.Cx, tx.T);

    private static NpgsqlParameter P(string nom, object? valeur) => new(nom, valeur ?? DBNull.Value);
    private static NpgsqlParameter H(string nom, byte[] valeur) => new(nom, NpgsqlDbType.Bytea) { Value = valeur };
    private static NpgsqlParameter T(string nom, DateTimeOffset valeur) => new(nom, NpgsqlDbType.TimestampTz) { Value = valeur.ToUniversalTime() };

    /// <summary>Exécute le travail dans une transaction (annulée si une exception sort).</summary>
    public async Task<TResultat> TransactionAsync<TResultat>(Func<Tx, Task<TResultat>> travail, CancellationToken ct)
    {
        await using var cx = await source.OpenConnectionAsync(ct);
        await using var t = await cx.BeginTransactionAsync(ct);
        var r = await travail(new Tx(cx, t));
        await t.CommitAsync(ct);
        return r;
    }

    public async Task<bool> RepondAsync(CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT 1");
        return await c.ExecuteScalarAsync(ct) is 1;
    }

    // ----- Interrupteur de l'éditeur (script 006, « go fermeture qarib » du 2026-12-08) ---------------------------------------

    /// <summary>
    /// Envois des patients ouverts (interrupteur reçu du central). FERMÉS tant qu'aucun état n'a été reçu (Qarib fermé par défaut jusqu'à l'avis de l'Ordre
    /// et du juriste, décision du titulaire du 2026-12-13) : seul un « ouvert » explicite du central ouvre les nouveaux comptes et les nouveaux envois.
    /// </summary>
    public async Task<bool> EnvoisOuvertsAsync(CancellationToken ct, Tx? tx = null)
    {
        await using var c = Cmd("SELECT envois_ouverts FROM reglage_interrupteur WHERE id = 1", tx);
        return await c.ExecuteScalarAsync(ct) is true;
    }

    /// <summary>Enregistre l'état de l'interrupteur reçu du central (une seule ligne).</summary>
    public async Task SauverInterrupteurAsync(Tx tx, bool ouverts, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO reglage_interrupteur (id, envois_ouverts, recu_le) VALUES (1, @o, @m) "
            + "ON CONFLICT (id) DO UPDATE SET envois_ouverts = EXCLUDED.envois_ouverts, recu_le = EXCLUDED.recu_le", tx);
        c.Parameters.AddRange(new[] { new NpgsqlParameter("o", ouverts), T("m", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    // ----- Blocages -----------------------------------------------------------------------------------------------------------

    /// <summary>Fin du blocage actif le plus long d'un numéro ; null si aucun.</summary>
    public async Task<DateTimeOffset?> BlocageActifAsync(byte[] hmac, DateTimeOffset maintenant, CancellationToken ct, Tx? tx = null)
    {
        await using var c = Cmd("SELECT max(fin_le) FROM blocage_numero WHERE telephone_hmac = @h AND levee_le IS NULL AND fin_le > @now", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { H("h", hmac), T("now", maintenant) });
        return await c.ExecuteScalarAsync(ct) is DateTime d ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null;
    }

    public async Task AjouterBlocageAsync(Tx tx, byte[] hmac, string motif, DateTimeOffset debut, DateTimeOffset fin, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO blocage_numero (telephone_hmac, motif, debut_le, fin_le) VALUES (@h, @m, @d, @f)", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { H("h", hmac), P("m", motif), T("d", debut), T("f", fin) });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> LeverBlocagesAsync(Tx tx, byte[] hmac, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("UPDATE blocage_numero SET levee_le = @now WHERE telephone_hmac = @h AND levee_le IS NULL AND fin_le > @now", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { H("h", hmac), T("now", maintenant) });
        return await c.ExecuteNonQueryAsync(ct);
    }

    // ----- Suspension des réservations (script 004) : sous l'empreinte du numéro, jamais le numéro ----------------------------------

    /// <summary>Fin de la suspension des réservations en cours d'un numéro ; null si aucune.</summary>
    public async Task<DateTimeOffset?> SuspensionReservationsActiveAsync(byte[] hmac, DateTimeOffset maintenant, CancellationToken ct, Tx? tx = null)
    {
        await using var c = Cmd("SELECT max(fin_le) FROM suspension_reservation WHERE telephone_hmac = @h AND fin_le > @now", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { H("h", hmac), T("now", maintenant) });
        return await c.ExecuteScalarAsync(ct) is DateTime d ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null;
    }

    /// <summary>Pose la suspension ; sans effet si une suspension qui se termine au même instant existe déjà (événement rejoué).</summary>
    public async Task AjouterSuspensionReservationsAsync(Tx tx, byte[] hmac, DateTimeOffset debut, DateTimeOffset fin, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO suspension_reservation (telephone_hmac, debut_le, fin_le) SELECT @h, @d, @f WHERE NOT EXISTS "
            + "(SELECT 1 FROM suspension_reservation WHERE telephone_hmac = @h AND fin_le = @f)", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { H("h", hmac), T("d", debut), T("f", fin) });
        await c.ExecuteNonQueryAsync(ct);
    }

    // ----- Comptes ------------------------------------------------------------------------------------------------------------

    public async Task<LigneCompte?> CompteParEmpreinteAsync(byte[] hmac, CancellationToken ct, Tx? tx = null) =>
        await LireCompteAsync("WHERE telephone_hmac = @k", H("k", hmac), tx, false, ct);

    public async Task<LigneCompte?> CompteParIdAsync(Guid id, CancellationToken ct, Tx? tx = null, bool verrou = false) =>
        await LireCompteAsync("WHERE id = @k", P("k", id), tx, verrou, ct);

    public async Task<LigneCompte?> CompteParPseudonymeAsync(string pseudonyme, CancellationToken ct, Tx? tx = null, bool verrou = false) =>
        await LireCompteAsync("WHERE pseudonyme = @k", P("k", pseudonyme), tx, verrou, ct);

    private async Task<LigneCompte?> LireCompteAsync(string filtre, NpgsqlParameter cle, Tx? tx, bool verrou, CancellationToken ct)
    {
        await using var c = Cmd("SELECT id, pseudonyme, telephone_chiffre, telephone_hmac, prenom, langue, etat, cree_le, active_le, derniere_activite_le FROM compte "
                                + filtre + (verrou ? " FOR UPDATE" : ""), tx);
        c.Parameters.Add(cle);
        await using var r = await c.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new LigneCompte(r.GetGuid(0), r.GetString(1), (byte[])r[2], (byte[])r[3], r.GetString(4), r.GetString(5), r.GetString(6),
            r.GetFieldValue<DateTimeOffset>(7), r.IsDBNull(8) ? null : r.GetFieldValue<DateTimeOffset>(8), r.GetFieldValue<DateTimeOffset>(9));
    }

    /// <summary>Efface le compte ; le carnet (script 009) inscrit l'effacement avec l'origine et le motif donnés.</summary>
    public async Task<bool> SupprimerCompteAsync(Guid id, string origine, string motif, CancellationToken ct) =>
        await TransactionAsync(async tx =>
        {
            await Carnet.NoterAsync(tx, origine, motif, ct);
            return await SupprimerCompteAsync(tx, id, ct);
        }, ct);

    private async Task<bool> SupprimerCompteAsync(Tx tx, Guid id, CancellationToken ct)
    {
        // Un compte qui a déposé des ordonnances : le central est prévenu (élément « compte_supprime ») dans la même instruction, pour qu'il efface
        // dossiers, enveloppes et réservations. Aucun téléphone : le pseudonyme et les identifiants d'ordonnances seulement.
        await using var c = Cmd("""
            WITH o AS (SELECT array_agg(id) AS ids FROM ordonnance WHERE compte_id = @id AND statut <> 'en_envoi'),
                 p AS (SELECT pseudonyme FROM compte WHERE id = @id),
                 i AS (INSERT INTO relais_sortant (type, contenu)
                       SELECT 'compte_supprime', jsonb_build_object('type', 'compte_supprime', 'id', 0, 'pseudonyme', p.pseudonyme, 'ordonnanceIds', to_jsonb(o.ids))
                       FROM p, o WHERE o.ids IS NOT NULL RETURNING 1)
            DELETE FROM compte WHERE id = @id
            """, tx);
        c.Parameters.Add(P("id", id));
        return await c.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>Compte, appareil, première session, consentement « compte » et premier code d'activation : tout ou rien.</summary>
    public async Task CreerCompteAsync(NouveauCompte n, CancellationToken ct) =>
        await TransactionAsync(async tx => { await InsererCompteCompletAsync(tx, n, ct); return 0; }, ct);

    /// <summary>
    /// Mêmes écritures que CreerCompteAsync, puis ANNULATION : rien n'est conservé. Sert à la réponse neutre d'une création pour un numéro qui
    /// a déjà un compte (même travail et même durée qu'une vraie création, aucune trace). L'appelant fournit des identifiants et une empreinte
    /// aléatoires.
    /// </summary>
    public async Task EssaiCreationAnnuleeAsync(NouveauCompte n, CancellationToken ct)
    {
        await using var cx = await source.OpenConnectionAsync(ct);
        await using var t = await cx.BeginTransactionAsync(ct);
        await InsererCompteCompletAsync(new Tx(cx, t), n, ct);
        await t.RollbackAsync(ct);
    }

    private async Task InsererCompteCompletAsync(Tx tx, NouveauCompte n, CancellationToken ct)
    {
        {
            // Carnet (script 009) : création et consentement « compte » inscrits par la base, à la demande du patient (annulés avec l'essai neutre)
            await Carnet.NoterAsync(tx, Carnet.Origines.Patient, Carnet.Motifs.Inscription, ct);
            await using (var c = Cmd("INSERT INTO compte (id, pseudonyme, telephone_chiffre, telephone_hmac, prenom, langue, etat, cree_le, derniere_activite_le) "
                                     + "VALUES (@id, @ps, @tc, @th, @pr, @la, 'a_activer', @now, @now)", tx))
            {
                c.Parameters.AddRange(new NpgsqlParameter[] { P("id", n.Id), P("ps", n.Pseudonyme), H("tc", n.TelephoneChiffre), H("th", n.TelephoneEmpreinte), P("pr", n.Prenom), P("la", n.Langue), T("now", n.Maintenant) });
                await c.ExecuteNonQueryAsync(ct);
            }
            await using (var c = Cmd("INSERT INTO appareil (id, compte_id, cree_le) VALUES (@a, @c, @now)", tx))
            {
                c.Parameters.AddRange(new NpgsqlParameter[] { P("a", n.AppareilId), P("c", n.Id), T("now", n.Maintenant) });
                await c.ExecuteNonQueryAsync(ct);
            }
            await InsererSessionAsync(tx, n.SessionId, n.JetonHash, n.Id, n.AppareilId, n.Maintenant, n.SessionExpireLe, ct);
            // Script 008 : la base lie le consentement à l'empreinte du texte (type, version, langue) qu'elle a enregistré
            await using (var c = Cmd("INSERT INTO consentement (compte_id, type, version, langue, donne_le) VALUES (@c, 'compte', @v, @l, @now)", tx))
            {
                c.Parameters.AddRange(new NpgsqlParameter[] { P("c", n.Id), P("v", n.VersionConditions), P("l", n.LangueConditions), T("now", n.Maintenant) });
                await c.ExecuteNonQueryAsync(ct);
            }
            await InsererActivationAsync(tx, n.Id, n.CodeHash, n.Maintenant, n.ActivationExpireLe, ct);
        }
    }

    private async Task InsererSessionAsync(Tx tx, Guid id, byte[] jetonHash, Guid compteId, Guid appareilId, DateTimeOffset maintenant, DateTimeOffset expire, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO session (id, jeton_hash, compte_id, appareil_id, cree_le, vu_le, expire_le) VALUES (@id, @j, @c, @a, @now, @now, @e)", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { P("id", id), H("j", jetonHash), P("c", compteId), P("a", appareilId), T("now", maintenant), T("e", expire) });
        await c.ExecuteNonQueryAsync(ct);
    }

    private async Task InsererActivationAsync(Tx tx, Guid compteId, byte[] codeHash, DateTimeOffset maintenant, DateTimeOffset expire, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO activation (compte_id, code_hash, cree_le, expire_le) VALUES (@c, @h, @now, @e)", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { P("c", compteId), H("h", codeHash), T("now", maintenant), T("e", expire) });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task ChangerEtatAsync(Tx tx, Guid compteId, string etat, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("UPDATE compte SET etat = @e, "
                                + "active_le = CASE WHEN @e = 'actif' THEN COALESCE(active_le, @now) ELSE active_le END, "
                                + "suspendu_le = CASE WHEN @e = 'suspendu' THEN @now WHEN @e = 'actif' THEN NULL ELSE suspendu_le END, "
                                + "clos_le = CASE WHEN @e = 'clos' THEN @now WHEN @e = 'actif' THEN NULL ELSE clos_le END WHERE id = @id", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { P("e", etat), P("id", compteId), T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    // ----- Sessions -----------------------------------------------------------------------------------------------------------

    public async Task<LigneSession?> SessionParJetonAsync(byte[] jetonHash, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = source.CreateCommand(
            "SELECT s.id, s.compte_id, c.pseudonyme, c.prenom, c.langue, c.etat, s.expire_le, s.vu_le, c.derniere_activite_le, s.cree_le "
            + "FROM session s JOIN compte c ON c.id = s.compte_id JOIN appareil a ON a.id = s.appareil_id "
            + "WHERE s.jeton_hash = @h AND s.revoque_le IS NULL AND s.expire_le > @now AND a.revoque_le IS NULL");
        c.Parameters.AddRange(new NpgsqlParameter[] { H("h", jetonHash), T("now", maintenant) });
        await using var r = await c.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new LigneSession(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
            r.GetFieldValue<DateTimeOffset>(6), r.GetFieldValue<DateTimeOffset>(7), r.GetFieldValue<DateTimeOffset>(8), r.GetFieldValue<DateTimeOffset>(9));
    }

    public async Task ProlongerSessionAsync(Guid sessionId, Guid compteId, DateTimeOffset maintenant, DateTimeOffset expire, CancellationToken ct)
    {
        await TransactionAsync(async tx =>
        {
            await using (var c = Cmd("UPDATE session SET vu_le = @now, expire_le = @e WHERE id = @id", tx))
            {
                c.Parameters.AddRange(new NpgsqlParameter[] { P("id", sessionId), T("now", maintenant), T("e", expire) });
                await c.ExecuteNonQueryAsync(ct);
            }
            await using (var c = Cmd("UPDATE compte SET derniere_activite_le = @now, inactivite_avertie_le = NULL WHERE id = @id", tx))
            {
                c.Parameters.AddRange(new NpgsqlParameter[] { P("id", compteId), T("now", maintenant) });
                await c.ExecuteNonQueryAsync(ct);
            }
            return 0;
        }, ct);
    }

    /// <summary>Révoque l'appareil actif et toutes ses sessions (nouveau téléphone : repasser au comptoir).</summary>
    public async Task RevoquerAppareilAsync(Tx tx, Guid compteId, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("UPDATE session SET revoque_le = @now WHERE compte_id = @c AND revoque_le IS NULL; "
                                + "UPDATE appareil SET revoque_le = @now WHERE compte_id = @c AND revoque_le IS NULL", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { P("c", compteId), T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    // ----- Activation ---------------------------------------------------------------------------------------------------------

    /// <summary>Fin de validité du code d'activation en cours (non utilisé, non expiré) ; null s'il n'y en a plus.</summary>
    public async Task<DateTimeOffset?> ActivationEnCoursAsync(Guid compteId, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT max(expire_le) FROM activation WHERE compte_id = @c AND utilisee_le IS NULL AND expire_le > @now");
        c.Parameters.AddRange(new NpgsqlParameter[] { P("c", compteId), T("now", maintenant) });
        return await c.ExecuteScalarAsync(ct) is DateTime d ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null;
    }

    public async Task RemplacerActivationAsync(Guid compteId, byte[] codeHash, DateTimeOffset maintenant, DateTimeOffset expire, CancellationToken ct)
    {
        await TransactionAsync(async tx =>
        {
            await using (var c = Cmd("UPDATE activation SET expire_le = @now WHERE compte_id = @c AND utilisee_le IS NULL AND expire_le > @now", tx))
            {
                c.Parameters.AddRange(new NpgsqlParameter[] { P("c", compteId), T("now", maintenant) });
                await c.ExecuteNonQueryAsync(ct);
            }
            await InsererActivationAsync(tx, compteId, codeHash, maintenant, expire, ct);
            return 0;
        }, ct);
    }

    public async Task<LigneActivation?> ActivationParCodeAsync(byte[] codeHash, CancellationToken ct, Tx? tx = null, bool verrou = false)
    {
        await using var c = Cmd("SELECT a.id, a.compte_id, a.expire_le, a.utilisee_le FROM activation a WHERE a.code_hash = @h" + (verrou ? " FOR UPDATE OF a" : ""), tx);
        c.Parameters.Add(H("h", codeHash));
        await using var r = await c.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new LigneActivation(r.GetGuid(0), r.GetGuid(1), r.GetFieldValue<DateTimeOffset>(2), r.IsDBNull(3) ? null : r.GetFieldValue<DateTimeOffset>(3));
    }

    public async Task MarquerActivationUtiliseeAsync(Tx tx, Guid activationId, string? officineRef, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("UPDATE activation SET utilisee_le = @now, officine_ref = @o WHERE id = @id", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { P("id", activationId), P("o", officineRef), T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    // ----- Consentements ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Enregistre les textes exacts des consentements pour les versions réglées (script 008 : ajout seul, empreinte SHA-256 calculée par la base).
    /// Un texte déjà enregistré pour la même version et la même langue mais DIFFÉRENT lève <see cref="TexteConsentementModifieException"/> : le service
    /// ne démarre pas tant qu'une nouvelle version n'est pas réglée.
    /// </summary>
    public async Task EnregistrerTextesConsentementAsync(OptionsTextes o, CancellationToken ct)
    {
        foreach (var (type, version, langue, texte) in TextesConsentement.AEnregistrer(o))
        {
            await using var c = source.CreateCommand("""
                INSERT INTO texte_consentement (type, version, langue, texte, empreinte) VALUES (@t, @v, @l, @x, repeat('0', 64))
                ON CONFLICT (type, version, langue) DO NOTHING
                """);
            c.Parameters.AddRange(new NpgsqlParameter[] { P("t", type), P("v", version), P("l", langue), P("x", texte) });
            await c.ExecuteNonQueryAsync(ct);
            await using var lire = source.CreateCommand("SELECT empreinte FROM texte_consentement WHERE type = @t AND version = @v AND langue = @l");
            lire.Parameters.AddRange(new NpgsqlParameter[] { P("t", type), P("v", version), P("l", langue) });
            if (await lire.ExecuteScalarAsync(ct) is not string stockee || stockee != TextesConsentement.Empreinte(texte))
                throw new TexteConsentementModifieException($"Le texte du consentement « {type} » ({langue}) a changé alors que la version {version} est déjà enregistrée : régler une nouvelle version (Patient:Textes).");
        }
    }

    public async Task<IReadOnlyList<LigneConsentement>> ConsentementsAsync(Guid compteId, CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT type, version, donne_le FROM consentement WHERE compte_id = @c AND retire_le IS NULL ORDER BY type");
        c.Parameters.Add(P("c", compteId));
        await using var r = await c.ExecuteReaderAsync(ct);
        var liste = new List<LigneConsentement>();
        while (await r.ReadAsync(ct)) liste.Add(new LigneConsentement(r.GetString(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2)));
        return liste;
    }

    /// <summary>Donne (ou renouvelle avec une nouvelle version) un consentement : l'ancien est retiré, le nouveau est tracé.</summary>
    public async Task DonnerConsentementAsync(Guid compteId, string type, string version, string langue, DateTimeOffset maintenant, CancellationToken ct)
    {
        await TransactionAsync(async tx =>
        {
            await Carnet.NoterAsync(tx, Carnet.Origines.Patient, Carnet.Motifs.NouvelleVersion, ct);
            await using (var c = Cmd("UPDATE consentement SET retire_le = @now WHERE compte_id = @c AND type = @t AND retire_le IS NULL", tx))
            {
                c.Parameters.AddRange(new NpgsqlParameter[] { P("c", compteId), P("t", type), T("now", maintenant) });
                await c.ExecuteNonQueryAsync(ct);
            }
            await Carnet.NoterAsync(tx, Carnet.Origines.Patient, Carnet.Motifs.Acceptation, ct);
            await using (var c = Cmd("INSERT INTO consentement (compte_id, type, version, langue, donne_le) VALUES (@c, @t, @v, @l, @now)", tx))
            {
                c.Parameters.AddRange(new NpgsqlParameter[] { P("c", compteId), P("t", type), P("v", version), P("l", langue), T("now", maintenant) });
                await c.ExecuteNonQueryAsync(ct);
            }
            return 0;
        }, ct);
    }

    public async Task<bool> RetirerConsentementAsync(Guid compteId, string type, DateTimeOffset maintenant, CancellationToken ct) =>
        await TransactionAsync(async tx =>
        {
            await Carnet.NoterAsync(tx, Carnet.Origines.Patient, Carnet.Motifs.RetraitPatient, ct);
            await using var c = Cmd("UPDATE consentement SET retire_le = @now WHERE compte_id = @c AND type = @t AND retire_le IS NULL", tx);
            c.Parameters.AddRange(new NpgsqlParameter[] { P("c", compteId), P("t", type), T("now", maintenant) });
            return await c.ExecuteNonQueryAsync(ct) > 0;
        }, ct);

    // ----- Messages et refus --------------------------------------------------------------------------------------------------

    public async Task AjouterMessageAsync(Tx tx, Guid compteId, string type, string? motif, int? restant, DateTimeOffset? fin, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO message_patient (compte_id, type, motif, restant, fin_le, cree_le) VALUES (@c, @t, @m, @r, @f, @now)", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { P("c", compteId), P("t", type), P("m", motif), P("r", restant), new NpgsqlParameter("f", NpgsqlDbType.TimestampTz) { Value = (object?)fin?.ToUniversalTime() ?? DBNull.Value }, T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<LigneMessage>> MessagesAsync(Guid compteId, int max, CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT type, motif, restant, fin_le, cree_le FROM message_patient WHERE compte_id = @c ORDER BY cree_le DESC LIMIT @n");
        c.Parameters.AddRange(new NpgsqlParameter[] { P("c", compteId), P("n", max) });
        await using var r = await c.ExecuteReaderAsync(ct);
        var liste = new List<LigneMessage>();
        while (await r.ReadAsync(ct))
            liste.Add(new LigneMessage(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetInt32(2),
                r.IsDBNull(3) ? null : r.GetFieldValue<DateTimeOffset>(3), r.GetFieldValue<DateTimeOffset>(4)));
        return liste;
    }

    public async Task AjouterRefusAsync(Tx tx, byte[] hmac, string motif, DateTimeOffset survenu, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO refus_compte (telephone_hmac, motif, survenu_le) VALUES (@h, @m, @s)", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { H("h", hmac), P("m", motif), T("s", survenu) });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> CompterRefusAsync(Tx tx, byte[] hmac, DateTimeOffset depuis, CancellationToken ct)
    {
        await using var c = Cmd("SELECT count(*) FROM refus_compte WHERE telephone_hmac = @h AND survenu_le > @d", tx);
        c.Parameters.AddRange(new NpgsqlParameter[] { H("h", hmac), T("d", depuis) });
        return Convert.ToInt32(await c.ExecuteScalarAsync(ct));
    }

    // ----- Entretien ----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Effacements périodiques (voir ServiceEntretien) ; chaque requête renvoie le nombre de lignes touchées. Le carnet (script 009) inscrit chaque
    /// effacement de donnée personnelle avec l'origine « entretien » et le motif donné.
    /// </summary>
    public async Task<int> ExecuterEntretienAsync(string sql, DateTimeOffset maintenant, int jours, CancellationToken ct, string motif = Carnet.Motifs.Entretien) =>
        await TransactionAsync(async tx =>
        {
            await Carnet.NoterAsync(tx, Carnet.Origines.Entretien, motif, ct);
            await using var c = Cmd(sql, tx);
            c.Parameters.AddRange(new NpgsqlParameter[] { T("now", maintenant), P("j", jours) });
            return await c.ExecuteNonQueryAsync(ct);
        }, ct);

    /// <summary>
    /// Purge du carnet des opérations (script 009) : sans effet tant que l'administrateur ne l'a pas activée dans reglage_carnet (désactivée par
    /// défaut, durée proposée 6 ans) ; seules les lignes plus anciennes que la durée partent, et la purge s'inscrit au carnet.
    /// </summary>
    public async Task<int> PurgerCarnetAsync(CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT qarib_carnet_purger()");
        return Convert.ToInt32(await c.ExecuteScalarAsync(ct));
    }
}

public sealed record LigneCompte(Guid Id, string Pseudonyme, byte[] TelephoneChiffre, byte[] TelephoneEmpreinte, string Prenom, string Langue, string Etat,
    DateTimeOffset CreeLe, DateTimeOffset? ActiveLe, DateTimeOffset DerniereActiviteLe);

public sealed record LigneSession(Guid SessionId, Guid CompteId, string Pseudonyme, string Prenom, string Langue, string Etat,
    DateTimeOffset ExpireLe, DateTimeOffset VuLe, DateTimeOffset DerniereActiviteLe, DateTimeOffset CreeLe);

public sealed record LigneActivation(Guid Id, Guid CompteId, DateTimeOffset ExpireLe, DateTimeOffset? UtiliseeLe);

public sealed record LigneConsentement(string Type, string Version, DateTimeOffset DonneLe);

public sealed record LigneMessage(string Type, string? Motif, int? Restant, DateTimeOffset? FinLe, DateTimeOffset CreeLe);

public sealed record NouveauCompte(Guid Id, string Pseudonyme, byte[] TelephoneChiffre, byte[] TelephoneEmpreinte, string Prenom, string Langue,
    Guid AppareilId, Guid SessionId, byte[] JetonHash, DateTimeOffset SessionExpireLe, byte[] CodeHash, DateTimeOffset ActivationExpireLe,
    string VersionConditions, DateTimeOffset Maintenant, string LangueConditions = "fr");
