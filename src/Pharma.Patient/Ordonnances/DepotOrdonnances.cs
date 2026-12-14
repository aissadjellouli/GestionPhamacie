using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Pharma.Patient.Donnees;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Ordonnances;

/// <summary>
/// Accès à la base pour les ordonnances, le relais, l'annuaire des officines et les recours (lot Q2). SQL toujours paramétré ; jamais de
/// téléphone, jamais d'image en clair : les morceaux sont des enveloppes chiffrées que ce service ne sait pas ouvrir.
/// </summary>
public sealed class DepotOrdonnances(NpgsqlDataSource source)
{
    /// <summary>États terminaux sous forme de liste SQL (constantes du code, jamais une saisie).</summary>
    public static readonly string ListeTerminaux = string.Join(", ", EtatsDossierV1.Tous.Where(EtatsDossierV1.Termine).Select(e => "'" + e + "'"));

    private NpgsqlCommand Cmd(string sql, Tx? tx) => tx is null ? source.CreateCommand(sql) : new NpgsqlCommand(sql, tx.Cx, tx.T);

    private static NpgsqlParameter P(string nom, object? valeur) => new(nom, valeur ?? DBNull.Value);
    private static NpgsqlParameter H(string nom, byte[] valeur) => new(nom, NpgsqlDbType.Bytea) { Value = valeur };
    private static NpgsqlParameter T(string nom, DateTimeOffset valeur) => new(nom, NpgsqlDbType.TimestampTz) { Value = valeur.ToUniversalTime() };
    private static NpgsqlParameter J(string nom, string json) => new(nom, NpgsqlDbType.Jsonb) { Value = json };
    private static NpgsqlParameter A(string nom, NpgsqlDbType type, Array valeur) => new(nom, NpgsqlDbType.Array | type) { Value = valeur };
    private static NpgsqlParameter S(string nom, int valeur) => new(nom, NpgsqlDbType.Smallint) { Value = (short)valeur };
    private static NpgsqlParameter SN(string nom, int? valeur) => new(nom, NpgsqlDbType.Smallint) { Value = valeur is { } v ? (short)v : DBNull.Value };

    private static DateTimeOffset? Dt(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);

    // ===== Annuaire des officines =================================================================================================

    /// <summary>Remplace l'annuaire : les officines données sont créées ou mises à jour (actives), les autres sont désactivées (jamais effacées : leurs dossiers restent lisibles).</summary>
    /// <summary>Limites d'envoi reçues du central (script qarib 005) ; null tant qu'aucune n'a été reçue (le fichier de configuration s'applique).</summary>
    public async Task<(int ActivesMax, int JourMax)?> LimitesAsync(Tx tx, CancellationToken ct)
    {
        await using var c = Cmd("SELECT ordonnances_actives_max, ordonnances_jour_max FROM reglage_limites WHERE id = 1", tx);
        await using var r = await c.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetInt16(0), r.GetInt16(1)) : null;
    }

    /// <summary>Enregistre les limites d'envoi reçues du central (une seule ligne).</summary>
    public async Task SauverLimitesAsync(Tx tx, int activesMax, int jourMax, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO reglage_limites (id, ordonnances_actives_max, ordonnances_jour_max, recu_le) VALUES (1, @a, @j, @m) "
            + "ON CONFLICT (id) DO UPDATE SET ordonnances_actives_max = EXCLUDED.ordonnances_actives_max, ordonnances_jour_max = EXCLUDED.ordonnances_jour_max, recu_le = EXCLUDED.recu_le", tx);
        c.Parameters.AddRange(new[] { new NpgsqlParameter("a", (short)activesMax), new NpgsqlParameter("j", (short)jourMax), T("m", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task RemplacerOfficinesAsync(Tx tx, IReadOnlyList<LigneOfficine> o, DateTimeOffset maintenant, CancellationToken ct)
    {
        if (o.Count > 0)
        {
            await using var c = Cmd("""
                INSERT INTO officine_adherente (id, nom, adresse, commune_id, commune_nom, commune_nom_ar, wilaya_code, wilaya_nom, wilaya_nom_ar, cle_publique, cle_id, actif, maj_le)
                SELECT id, nom, adresse, commune_id, commune_nom, commune_nom_ar, wilaya_code, wilaya_nom, wilaya_nom_ar, cle_publique, cle_id, true, @now
                FROM unnest(@id, @nom, @adr, @cid, @cnom, @cnar, @wc, @wn, @wnar, @cp, @ck)
                     AS t(id, nom, adresse, commune_id, commune_nom, commune_nom_ar, wilaya_code, wilaya_nom, wilaya_nom_ar, cle_publique, cle_id)
                ON CONFLICT (id) DO UPDATE SET nom = EXCLUDED.nom, adresse = EXCLUDED.adresse, commune_id = EXCLUDED.commune_id, commune_nom = EXCLUDED.commune_nom,
                    commune_nom_ar = EXCLUDED.commune_nom_ar, wilaya_code = EXCLUDED.wilaya_code, wilaya_nom = EXCLUDED.wilaya_nom, wilaya_nom_ar = EXCLUDED.wilaya_nom_ar,
                    cle_publique = EXCLUDED.cle_publique, cle_id = EXCLUDED.cle_id, actif = true, maj_le = @now
                """, tx);
            c.Parameters.AddRange(new[]
            {
                T("now", maintenant),
                A("id", NpgsqlDbType.Text, o.Select(x => x.Id).ToArray()), A("nom", NpgsqlDbType.Text, o.Select(x => x.Nom).ToArray()),
                A("adr", NpgsqlDbType.Text, o.Select(x => x.Adresse).ToArray()), A("cid", NpgsqlDbType.Integer, o.Select(x => x.CommuneId).ToArray()),
                A("cnom", NpgsqlDbType.Text, o.Select(x => x.CommuneNom).ToArray()), A("cnar", NpgsqlDbType.Text, o.Select(x => x.CommuneNomAr).ToArray()),
                A("wc", NpgsqlDbType.Text, o.Select(x => x.WilayaCode).ToArray()), A("wn", NpgsqlDbType.Text, o.Select(x => x.WilayaNom).ToArray()),
                A("wnar", NpgsqlDbType.Text, o.Select(x => x.WilayaNomAr).ToArray()), A("cp", NpgsqlDbType.Text, o.Select(x => x.ClePublique).ToArray()),
                A("ck", NpgsqlDbType.Text, o.Select(x => x.CleId).ToArray()),
            });
            await c.ExecuteNonQueryAsync(ct);
        }
        await using var d = Cmd("UPDATE officine_adherente SET actif = false, maj_le = @now WHERE actif AND NOT (id = ANY(@ids))", tx);
        d.Parameters.AddRange(new[] { T("now", maintenant), A("ids", NpgsqlDbType.Text, o.Select(x => x.Id).ToArray()) });
        await d.ExecuteNonQueryAsync(ct);
    }

    private const string ColonnesOfficine = "id, nom, adresse, commune_id, commune_nom, commune_nom_ar, wilaya_code, wilaya_nom, wilaya_nom_ar, cle_publique, cle_id, actif";

    private static LigneOfficine LireOfficine(NpgsqlDataReader r) =>
        new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.GetString(6),
            r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9), r.GetString(10), r.GetBoolean(11));

    /// <summary>
    /// Lieux où au moins une officine adhérente reçoit les ordonnances (essai de bout en bout du 2026-12-05 : la liste venait du référentiel
    /// de la vitrine, qui ne contient que les officines publiées dans l'annuaire). Données publiques seulement.
    /// </summary>
    public async Task<IReadOnlyList<LigneLieu>> LieuxAsync(CancellationToken ct)
    {
        await using var c = source.CreateCommand("""
            SELECT DISTINCT wilaya_code, wilaya_nom, wilaya_nom_ar, commune_id, commune_nom, commune_nom_ar
            FROM officine_adherente WHERE actif ORDER BY wilaya_code, commune_nom, commune_id
            """);
        await using var r = await c.ExecuteReaderAsync(ct);
        var liste = new List<LigneLieu>();
        while (await r.ReadAsync(ct))
            liste.Add(new LigneLieu(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetInt32(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)));
        return liste;
    }

    /// <summary>
    /// Officines actives d'une commune, dans un ordre NEUTRE qui tourne chaque jour (empreinte de l'identifiant et du jour d'Algérie) : ni ordre alphabétique,
    /// ni mise en avant, ni classement payé (décision du titulaire du 2026-12-13 : seul critère de classement de Qarib, la distance ; dans une même commune,
    /// aucune n'est plus proche qu'une autre pour le service, qui ne connaît pas la position du patient).
    /// </summary>
    public async Task<IReadOnlyList<LigneOfficine>> OfficinesDeLaCommuneAsync(int communeId, int max, DateOnly jour, CancellationToken ct)
    {
        await using var c = source.CreateCommand($"SELECT {ColonnesOfficine} FROM officine_adherente WHERE actif AND commune_id = @c ORDER BY md5(id || ':' || @j), id LIMIT @n");
        c.Parameters.AddRange(new[] { P("c", communeId), P("n", max), P("j", RotationNeutre.Jour(jour)) });
        await using var r = await c.ExecuteReaderAsync(ct);
        var liste = new List<LigneOfficine>();
        while (await r.ReadAsync(ct)) liste.Add(LireOfficine(r));
        return liste;
    }

    /// <summary>Officines par identifiant, actives ou non (affichage des dossiers).</summary>
    public async Task<Dictionary<string, LigneOfficine>> OfficinesAsync(IEnumerable<string> ids, CancellationToken ct, Tx? tx = null)
    {
        await using var c = Cmd($"SELECT {ColonnesOfficine} FROM officine_adherente WHERE id = ANY(@ids)", tx);
        c.Parameters.Add(A("ids", NpgsqlDbType.Text, ids.Distinct().ToArray()));
        await using var r = await c.ExecuteReaderAsync(ct);
        var d = new Dictionary<string, LigneOfficine>(StringComparer.Ordinal);
        while (await r.ReadAsync(ct)) { var o = LireOfficine(r); d[o.Id] = o; }
        return d;
    }

    // ===== Ordonnances ===========================================================================================================

    public async Task VerrouillerCompteAsync(Tx tx, Guid compteId, CancellationToken ct)
    {
        await using var c = Cmd("SELECT 1 FROM compte WHERE id = @id FOR UPDATE", tx);
        c.Parameters.Add(P("id", compteId));
        await c.ExecuteScalarAsync(ct);
    }

    /// <summary>Fin de la suspension des réservations en cours pour le numéro de ce compte (script 004) ; null si aucune. Lecture sous l'empreinte du numéro.</summary>
    public async Task<DateTimeOffset?> ReservationsSuspenduesJusquAAsync(Guid compteId, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("SELECT max(s.fin_le) FROM suspension_reservation s JOIN compte c ON c.telephone_hmac = s.telephone_hmac WHERE c.id = @id AND s.fin_le > @now", null);
        c.Parameters.AddRange(new[] { P("id", compteId), T("now", maintenant) });
        return await c.ExecuteScalarAsync(ct) is DateTime d ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null;
    }

    /// <summary>Ordonnances non terminées du compte, et ordonnances envoyées depuis « depuis ».</summary>
    /// <summary>Ordonnances en cours, envois depuis <paramref name="depuis"/> et date du plus ancien de ces envois (le prochain envoi est possible 24 h après lui).</summary>
    public async Task<(int Actives, int Recentes, DateTimeOffset? PlusAncienne)> CompterAsync(Tx tx, Guid compteId, DateTimeOffset depuis, CancellationToken ct)
    {
        await using var c = Cmd($"""
            SELECT count(*) FILTER (WHERE o.statut <> 'effacee' AND (v.etat IS NULL OR v.etat NOT IN ({ListeTerminaux}))), count(*) FILTER (WHERE o.cree_le > @d), min(o.cree_le) FILTER (WHERE o.cree_le > @d)
            FROM ordonnance o LEFT JOIN dossier_vue v ON v.ordonnance_id = o.id WHERE o.compte_id = @c
            """, tx);
        c.Parameters.AddRange(new[] { P("c", compteId), T("d", depuis) });
        await using var r = await c.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return ((int)r.GetInt64(0), (int)r.GetInt64(1), r.IsDBNull(2) ? null : r.GetFieldValue<DateTimeOffset>(2));
    }

    public async Task CreerOrdonnanceAsync(Tx tx, Guid id, Guid compteId, int? nbPages, string versionOrdonnance, string versionAvertissement, Guid? renvoiDe, int renvoiRang,
        DateTimeOffset maintenant, DateTimeOffset effaceAvant, IReadOnlyList<ChoixAttendu> choix, CancellationToken ct)
    {
        await using (var c = Cmd("INSERT INTO ordonnance (id, compte_id, statut, nb_pages, version_ordonnance, version_avertissement, renvoi_de, renvoi_rang, cree_le, efface_avant) "
                                 + "VALUES (@id, @c, 'en_envoi', @p, @vo, @va, @rd, @rr, @now, @ea)", tx))
        {
            c.Parameters.AddRange(new[] { P("id", id), P("c", compteId), SN("p", nbPages), P("vo", versionOrdonnance), P("va", versionAvertissement), P("rd", renvoiDe), S("rr", renvoiRang),
                T("now", maintenant), T("ea", effaceAvant) });
            await c.ExecuteNonQueryAsync(ct);
        }
        foreach (var x in choix)
        {
            await using var c = Cmd("INSERT INTO ordonnance_choix (ordonnance_id, ordre, officine_id, taille, morceaux) VALUES (@id, @o, @of, @t, @m)", tx);
            c.Parameters.AddRange(new[] { P("id", id), S("o", x.Ordre), P("of", x.OfficineId), P("t", x.Taille), S("m", x.Morceaux) });
            await c.ExecuteNonQueryAsync(ct);
        }
    }

    private const string ColonnesOrdonnance = "id, compte_id, statut, nb_pages, version_ordonnance, version_avertissement, renvoi_de, renvoi_rang, cree_le, efface_avant";

    public async Task<LigneOrdonnance?> OrdonnanceDuCompteAsync(Guid id, Guid compteId, CancellationToken ct, Tx? tx = null, bool verrou = false)
    {
        await using var c = Cmd($"SELECT {ColonnesOrdonnance} FROM ordonnance WHERE id = @id AND compte_id = @c" + (verrou ? " FOR UPDATE" : ""), tx);
        c.Parameters.AddRange(new[] { P("id", id), P("c", compteId) });
        return await LireOrdonnanceAsync(c, ct);
    }

    public async Task<LigneOrdonnance?> OrdonnanceAsync(Guid id, CancellationToken ct, Tx? tx = null, bool verrou = false)
    {
        await using var c = Cmd($"SELECT {ColonnesOrdonnance} FROM ordonnance WHERE id = @id" + (verrou ? " FOR UPDATE" : ""), tx);
        c.Parameters.Add(P("id", id));
        return await LireOrdonnanceAsync(c, ct);
    }

    private static async Task<LigneOrdonnance?> LireOrdonnanceAsync(NpgsqlCommand c, CancellationToken ct)
    {
        await using var r = await c.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return LireOrdonnance(r, 0);
    }

    private static LigneOrdonnance LireOrdonnance(NpgsqlDataReader r, int d) =>
        new(r.GetGuid(d), r.GetGuid(d + 1), r.GetString(d + 2), r.IsDBNull(d + 3) ? null : r.GetInt16(d + 3), r.GetString(d + 4), r.GetString(d + 5),
            r.IsDBNull(d + 6) ? null : r.GetGuid(d + 6), r.GetInt16(d + 7), r.GetFieldValue<DateTimeOffset>(d + 8), r.GetFieldValue<DateTimeOffset>(d + 9));

    public async Task<IReadOnlyList<LigneChoix>> ChoixAsync(Guid ordonnanceId, CancellationToken ct, Tx? tx = null)
    {
        await using var c = Cmd("SELECT ordre, officine_id, taille, morceaux FROM ordonnance_choix WHERE ordonnance_id = @id ORDER BY ordre", tx);
        c.Parameters.Add(P("id", ordonnanceId));
        await using var r = await c.ExecuteReaderAsync(ct);
        var liste = new List<LigneChoix>();
        while (await r.ReadAsync(ct)) liste.Add(new LigneChoix(r.GetInt16(0), r.GetString(1), r.GetInt32(2), r.GetInt16(3)));
        return liste;
    }

    /// <summary>Enregistre un morceau (le même morceau renvoyé le remplace : envoi repris).</summary>
    public async Task EnregistrerMorceauAsync(Tx tx, Guid ordonnanceId, int ordre, int n, byte[] contenu, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO ordonnance_morceau (ordonnance_id, ordre, n, contenu, recu_le) VALUES (@id, @o, @n, @c, @now) "
                                + "ON CONFLICT (ordonnance_id, ordre, n) DO UPDATE SET contenu = EXCLUDED.contenu, recu_le = EXCLUDED.recu_le", tx);
        c.Parameters.AddRange(new[] { P("id", ordonnanceId), S("o", ordre), S("n", n), H("c", contenu), T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Morceaux reçus et octets reçus, par choix.</summary>
    public async Task<Dictionary<int, (int Morceaux, long Octets)>> ReceptionAsync(Tx tx, Guid ordonnanceId, CancellationToken ct)
    {
        await using var c = Cmd("SELECT ordre, count(*), COALESCE(sum(octet_length(contenu)), 0) FROM ordonnance_morceau WHERE ordonnance_id = @id GROUP BY ordre", tx);
        c.Parameters.Add(P("id", ordonnanceId));
        await using var r = await c.ExecuteReaderAsync(ct);
        var d = new Dictionary<int, (int, long)>();
        while (await r.ReadAsync(ct)) d[r.GetInt16(0)] = ((int)r.GetInt64(1), r.GetInt64(2));
        return d;
    }

    /// <summary>SHA-256 de l'enveloppe entière d'un choix, calculé morceau par morceau (jamais l'enveloppe entière en mémoire).</summary>
    public async Task<byte[]> EmpreinteEnveloppeAsync(Tx tx, Guid ordonnanceId, int ordre, int morceaux, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var n = 0; n < morceaux; n++)
        {
            await using var c = Cmd("SELECT contenu FROM ordonnance_morceau WHERE ordonnance_id = @id AND ordre = @o AND n = @n", tx);
            c.Parameters.AddRange(new[] { P("id", ordonnanceId), S("o", ordre), S("n", n) });
            if (await c.ExecuteScalarAsync(ct) is not byte[] octets) throw new InvalidOperationException("Morceau manquant.");
            hash.AppendData(octets);
        }
        return hash.GetHashAndReset();
    }

    /// <summary>Octets du premier morceau d'un choix (en-tête de l'enveloppe) ; null s'il manque.</summary>
    public async Task<byte[]?> PremierMorceauAsync(Tx tx, Guid ordonnanceId, int ordre, CancellationToken ct)
    {
        await using var c = Cmd("SELECT contenu FROM ordonnance_morceau WHERE ordonnance_id = @id AND ordre = @o AND n = 0", tx);
        c.Parameters.AddRange(new[] { P("id", ordonnanceId), S("o", ordre) });
        return await c.ExecuteScalarAsync(ct) as byte[];
    }

    public async Task DefinirEmpreinteAsync(Tx tx, Guid ordonnanceId, int ordre, byte[] empreinte, CancellationToken ct)
    {
        await using var c = Cmd("UPDATE ordonnance_choix SET empreinte = @e WHERE ordonnance_id = @id AND ordre = @o", tx);
        c.Parameters.AddRange(new[] { H("e", empreinte), P("id", ordonnanceId), S("o", ordre) });
        await c.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Supprime les morceaux d'un choix (envoi incohérent : le patient recommence ce choix).</summary>
    public async Task EffacerMorceauxDuChoixAsync(Tx tx, Guid ordonnanceId, int ordre, CancellationToken ct)
    {
        await using var c = Cmd("DELETE FROM ordonnance_morceau WHERE ordonnance_id = @id AND ordre = @o", tx);
        c.Parameters.AddRange(new[] { P("id", ordonnanceId), S("o", ordre) });
        await c.ExecuteNonQueryAsync(ct);
    }

    /// <summary>L'envoi est terminé : l'ordonnance devient « complete », sa vue est créée (état « recu ») et l'élément de relève est posé.</summary>
    public async Task TerminerEnvoiAsync(Tx tx, Guid ordonnanceId, DateTimeOffset maintenant, string elementJson, CancellationToken ct)
    {
        // Carnet (script 009) : dépôt par le patient, officines choisies en destinataires (écrit par la base)
        await Carnet.NoterAsync(tx, Carnet.Origines.Patient, Carnet.Motifs.DepotOrdonnance, ct);
        await using (var c = Cmd("UPDATE ordonnance SET statut = 'complete', complete_le = @now WHERE id = @id", tx))
        {
            c.Parameters.AddRange(new[] { P("id", ordonnanceId), T("now", maintenant) });
            await c.ExecuteNonQueryAsync(ct);
        }
        await using (var c = Cmd("INSERT INTO dossier_vue (ordonnance_id, etat, mis_a_jour_le) VALUES (@id, 'recu', @now) ON CONFLICT (ordonnance_id) DO NOTHING", tx))
        {
            c.Parameters.AddRange(new[] { P("id", ordonnanceId), T("now", maintenant) });
            await c.ExecuteNonQueryAsync(ct);
        }
        await AjouterSortantAsync(tx, "ordonnance", ordonnanceId, elementJson, maintenant, ct);
    }

    public async Task AjouterSortantAsync(Tx tx, string type, Guid? ordonnanceId, string json, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO relais_sortant (type, ordonnance_id, contenu, cree_le) VALUES (@t, @o, @j, @now)", tx);
        c.Parameters.AddRange(new[] { P("t", type), P("o", ordonnanceId), J("j", json), T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    // ===== Liste et détail =======================================================================================================

    /// <summary>Ordonnances dont l'envoi est terminé, de la plus récente à la plus ancienne, avec leur vue.</summary>
    public async Task<IReadOnlyList<(LigneOrdonnance Ordonnance, LigneVue? Vue)>> OrdonnancesDuCompteAsync(Guid compteId, int max, CancellationToken ct)
    {
        await using var c = source.CreateCommand("""
            SELECT o.id, o.compte_id, o.statut, o.nb_pages, o.version_ordonnance, o.version_avertissement, o.renvoi_de, o.renvoi_rang, o.cree_le, o.efface_avant,
                   v.etat, v.choix_courant, v.motif, v.version, v.contenu::text, v.proposition_repondue_le, v.ajouts, v.mis_a_jour_le
            FROM ordonnance o LEFT JOIN dossier_vue v ON v.ordonnance_id = o.id
            WHERE o.compte_id = @c AND o.statut <> 'en_envoi' ORDER BY o.cree_le DESC LIMIT @n
            """);
        c.Parameters.AddRange(new[] { P("c", compteId), P("n", max) });
        await using var r = await c.ExecuteReaderAsync(ct);
        var liste = new List<(LigneOrdonnance, LigneVue?)>();
        while (await r.ReadAsync(ct))
        {
            var o = LireOrdonnance(r, 0);
            liste.Add((o, r.IsDBNull(10) ? null : LireVue(r, o.Id, 10)));
        }
        return liste;
    }

    private static LigneVue LireVue(NpgsqlDataReader r, Guid id, int d) =>
        new(id, r.GetString(d), r.IsDBNull(d + 1) ? null : r.GetInt16(d + 1), r.IsDBNull(d + 2) ? null : r.GetString(d + 2), r.GetInt64(d + 3), r.GetString(d + 4),
            Dt(r, d + 5), r.GetFieldValue<string[]>(d + 6), r.GetFieldValue<DateTimeOffset>(d + 7));

    public async Task<LigneVue?> VueAsync(Guid ordonnanceId, CancellationToken ct, Tx? tx = null, bool verrou = false)
    {
        await using var c = Cmd("SELECT etat, choix_courant, motif, version, contenu::text, proposition_repondue_le, ajouts, mis_a_jour_le FROM dossier_vue WHERE ordonnance_id = @id"
                                + (verrou ? " FOR UPDATE" : ""), tx);
        c.Parameters.Add(P("id", ordonnanceId));
        await using var r = await c.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireVue(r, ordonnanceId, 0) : null;
    }

    /// <summary>Applique une vue du central si sa version est plus récente ; faux si ignorée (version ancienne). Une proposition modifiée se répond de nouveau.</summary>
    public async Task<bool> AppliquerVueAsync(Tx tx, DossierVueV1 v, string contenuJson, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("UPDATE dossier_vue SET etat = @e, choix_courant = @cc, motif = @m, version = @v, "
                                + "proposition_repondue_le = CASE WHEN contenu = @j THEN proposition_repondue_le ELSE NULL END, contenu = @j, mis_a_jour_le = @now "
                                + "WHERE ordonnance_id = @id AND version < @v", tx);
        c.Parameters.AddRange(new[] { P("e", v.Etat), SN("cc", v.ChoixCourant), P("m", v.Motif), P("v", v.Version), J("j", contenuJson), T("now", maintenant), P("id", v.OrdonnanceId) });
        return await c.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task MarquerPropositionRepondueAsync(Tx tx, Guid ordonnanceId, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("UPDATE dossier_vue SET proposition_repondue_le = @now WHERE ordonnance_id = @id", tx);
        c.Parameters.AddRange(new[] { P("id", ordonnanceId), T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task AjouterAjoutAsync(Tx tx, Guid ordonnanceId, string officineId, CancellationToken ct)
    {
        await using var c = Cmd("UPDATE dossier_vue SET ajouts = array_append(ajouts, @o) WHERE ordonnance_id = @id", tx);
        c.Parameters.AddRange(new[] { P("id", ordonnanceId), P("o", officineId) });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task MarquerVueAsync(Tx tx, Guid ordonnanceId, string etat, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("UPDATE dossier_vue SET etat = @e, mis_a_jour_le = @now WHERE ordonnance_id = @id", tx);
        c.Parameters.AddRange(new[] { P("id", ordonnanceId), P("e", etat), T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Vrai si l'ordonnance a déjà été renvoyée (nouvelle photo après « illisible »).</summary>
    public async Task<bool> RenvoiExisteAsync(Guid ordonnanceId, CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT EXISTS (SELECT 1 FROM ordonnance WHERE renvoi_de = @id)");
        c.Parameters.Add(P("id", ordonnanceId));
        return await c.ExecuteScalarAsync(ct) is true;
    }

    /// <summary>Supprime entièrement une ordonnance (morceaux, choix, vue et éléments de relève par cascade).</summary>
    public async Task SupprimerOrdonnanceAsync(Tx tx, Guid ordonnanceId, CancellationToken ct)
    {
        await using var c = Cmd("DELETE FROM ordonnance WHERE id = @id", tx);
        c.Parameters.Add(P("id", ordonnanceId));
        await c.ExecuteNonQueryAsync(ct);
    }

    // ===== Effacements ===========================================================================================================

    /// <summary>
    /// Efface les enveloppes d'une ordonnance et l'élément de relève « ordonnance » (retiré s'il n'a pas encore été remis) ; l'ordonnance
    /// devient « effacee ».
    /// </summary>
    public async Task EffacerEnveloppesAsync(Tx tx, Guid ordonnanceId, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using (var c = Cmd("DELETE FROM ordonnance_morceau WHERE ordonnance_id = @id", tx))
        {
            c.Parameters.Add(P("id", ordonnanceId));
            await c.ExecuteNonQueryAsync(ct);
        }
        await using (var c = Cmd("DELETE FROM relais_sortant WHERE ordonnance_id = @id AND type = 'ordonnance'", tx))
        {
            c.Parameters.Add(P("id", ordonnanceId));
            await c.ExecuteNonQueryAsync(ct);
        }
        await using (var c = Cmd("UPDATE ordonnance SET statut = 'effacee', efface_le = COALESCE(efface_le, @now) WHERE id = @id", tx))
        {
            c.Parameters.AddRange(new[] { P("id", ordonnanceId), T("now", maintenant) });
            await c.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>Vrai si le central a déjà relevé (ou commencé à relever) cette ordonnance : il faut alors lui annoncer une annulation.</summary>
    public async Task<bool> DejaRemiseAsync(Tx tx, Guid ordonnanceId, CancellationToken ct)
    {
        await using var c = Cmd("SELECT (o.statut = 'relevee') OR EXISTS (SELECT 1 FROM relais_sortant s WHERE s.ordonnance_id = o.id AND s.type = 'ordonnance' AND s.remis_le IS NOT NULL) "
                                + "FROM ordonnance o WHERE o.id = @id", tx);
        c.Parameters.Add(P("id", ordonnanceId));
        return await c.ExecuteScalarAsync(ct) is true;
    }

    // ===== Relève ================================================================================================================

    public async Task<IReadOnlyList<LigneSortant>> SortantsAsync(int limite, CancellationToken ct, Tx? tx = null)
    {
        await using var c = Cmd("SELECT id, type, contenu::text FROM relais_sortant ORDER BY id LIMIT @n", tx);
        c.Parameters.Add(P("n", limite));
        await using var r = await c.ExecuteReaderAsync(ct);
        var liste = new List<LigneSortant>();
        while (await r.ReadAsync(ct)) liste.Add(new LigneSortant(r.GetInt64(0), r.GetString(1), r.GetString(2)));
        return liste;
    }

    public async Task<bool> ResteSortantsAsync(long apresId, CancellationToken ct, Tx? tx = null)
    {
        await using var c = Cmd("SELECT EXISTS (SELECT 1 FROM relais_sortant WHERE id > @i)", tx);
        c.Parameters.Add(P("i", apresId));
        return await c.ExecuteScalarAsync(ct) is true;
    }

    public async Task MarquerRemisAsync(Tx tx, IReadOnlyCollection<long> ids, DateTimeOffset maintenant, CancellationToken ct)
    {
        if (ids.Count == 0) return;
        await using var c = Cmd("UPDATE relais_sortant SET remis_le = COALESCE(remis_le, @now) WHERE id = ANY(@ids)", tx);
        c.Parameters.AddRange(new[] { T("now", maintenant), A("ids", NpgsqlDbType.Bigint, ids.ToArray()) });
        await c.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Accuse des éléments : ils sont effacés ; pour une ordonnance accusée, les morceaux d'enveloppes sont effacés aussi (le central les détient).</summary>
    public async Task<int> AccuserAsync(Tx tx, IReadOnlyCollection<long> ids, DateTimeOffset maintenant, CancellationToken ct)
    {
        if (ids.Count == 0) return 0;
        // Carnet (script 009) : transmission accusée par le central, photos et premières demandes effacées ici (écrit par la base)
        await Carnet.NoterAsync(tx, Carnet.Origines.Relais, Carnet.Motifs.AccuseCentral, ct);
        var ordonnances = new List<Guid>();
        var demandes = new List<Guid>();
        var n = 0;
        await using (var c = Cmd("DELETE FROM relais_sortant WHERE id = ANY(@ids) RETURNING type, ordonnance_id, demande_id", tx))
        {
            c.Parameters.Add(A("ids", NpgsqlDbType.Bigint, ids.ToArray()));
            await using var r = await c.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                n++;
                if (r.GetString(0) == "ordonnance" && !r.IsDBNull(1)) ordonnances.Add(r.GetGuid(1));
                if (r.GetString(0) == "demande_tracodex" && !r.IsDBNull(2)) demandes.Add(r.GetGuid(2));
            }
        }
        if (demandes.Count > 0)
        {
            // Première demande relevée par le central (version légère, 1f) : effacée ici, morceaux compris ; le lien reste « utilise » (usage unique)
            await using var c = Cmd("DELETE FROM demande_depot WHERE id = ANY(@d)", tx);
            c.Parameters.Add(A("d", NpgsqlDbType.Uuid, demandes.ToArray()));
            await c.ExecuteNonQueryAsync(ct);
        }
        if (ordonnances.Count > 0)
        {
            await using (var c = Cmd("DELETE FROM ordonnance_morceau WHERE ordonnance_id = ANY(@o)", tx))
            {
                c.Parameters.Add(A("o", NpgsqlDbType.Uuid, ordonnances.ToArray()));
                await c.ExecuteNonQueryAsync(ct);
            }
            await using (var c = Cmd("UPDATE ordonnance SET statut = 'relevee', releve_le = @now WHERE id = ANY(@o) AND statut = 'complete'", tx))
            {
                c.Parameters.AddRange(new[] { A("o", NpgsqlDbType.Uuid, ordonnances.ToArray()), T("now", maintenant) });
                await c.ExecuteNonQueryAsync(ct);
            }
        }
        return n;
    }

    /// <summary>Un morceau d'enveloppe à remettre au central ; null s'il n'existe plus (accusé, annulé ou effacé).</summary>
    public async Task<byte[]?> MorceauAsync(Guid ordonnanceId, int ordre, int n, CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT m.contenu FROM ordonnance_morceau m JOIN ordonnance o ON o.id = m.ordonnance_id "
                                                 + "WHERE m.ordonnance_id = @id AND m.ordre = @o AND m.n = @n AND o.statut = 'complete'");
        c.Parameters.AddRange(new[] { P("id", ordonnanceId), S("o", ordre), S("n", n) });
        return await c.ExecuteScalarAsync(ct) as byte[];
    }

    // ===== Numéros et idempotence du relais ======================================================================================

    public async Task<(long Dernier, string Empreinte, string? Reponse)?> NumeroAsync(Tx tx, string canal, CancellationToken ct)
    {
        await using var c = Cmd("SELECT dernier, empreinte, reponse FROM relais_numero WHERE canal = @c FOR UPDATE", tx);
        c.Parameters.Add(P("c", canal));
        await using var r = await c.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)) : null;
    }

    public async Task EnregistrerNumeroAsync(Tx tx, string canal, long numero, string empreinte, string reponseJson, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO relais_numero (canal, dernier, empreinte, reponse, maj_le) VALUES (@c, @n, @e, @r, @now) "
                                + "ON CONFLICT (canal) DO UPDATE SET dernier = EXCLUDED.dernier, empreinte = EXCLUDED.empreinte, reponse = EXCLUDED.reponse, maj_le = EXCLUDED.maj_le", tx);
        c.Parameters.AddRange(new[] { P("c", canal), P("n", numero), P("e", empreinte), P("r", reponseJson), T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task<(string Statut, string? Code)?> EvenementTraiteAsync(Guid id, CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT statut, code FROM relais_evenement WHERE id = @id");
        c.Parameters.Add(P("id", id));
        await using var r = await c.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)) : null;
    }

    public async Task MarquerEvenementTraiteAsync(Guid id, string statut, string? code, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = source.CreateCommand("INSERT INTO relais_evenement (id, statut, code, traite_le) VALUES (@id, @s, @c, @now) ON CONFLICT (id) DO NOTHING");
        c.Parameters.AddRange(new[] { P("id", id), P("s", statut), P("c", code), T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    // ===== Recours ===============================================================================================================

    /// <summary>Dates des décisions en vigueur sur le compte (suspension, clôture).</summary>
    public async Task<(DateTimeOffset? SuspenduLe, DateTimeOffset? ClosLe)> DatesDecisionAsync(Guid compteId, CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT suspendu_le, clos_le FROM compte WHERE id = @id");
        c.Parameters.Add(P("id", compteId));
        await using var r = await c.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (Dt(r, 0), Dt(r, 1)) : (null, null);
    }

    public async Task CreerRecoursAsync(Tx tx, Guid id, Guid compteId, string decision, DateTimeOffset decisionLe, string? texte, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO recours (id, compte_id, decision, decision_le, texte, cree_le) VALUES (@id, @c, @d, @dl, @t, @now)", tx);
        c.Parameters.AddRange(new[] { P("id", id), P("c", compteId), P("d", decision), T("dl", decisionLe), P("t", texte), T("now", maintenant) });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<LigneRecours>> RecoursDuCompteAsync(Guid compteId, CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT id, decision, decision_le, etat, reponse, cree_le, repondu_le FROM recours WHERE compte_id = @c ORDER BY cree_le DESC LIMIT 20");
        c.Parameters.Add(P("c", compteId));
        await using var r = await c.ExecuteReaderAsync(ct);
        var liste = new List<LigneRecours>();
        while (await r.ReadAsync(ct))
            liste.Add(new LigneRecours(r.GetGuid(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetFieldValue<DateTimeOffset>(5), Dt(r, 6)));
        return liste;
    }

    /// <summary>Répond à un recours ouvert ; renvoie « ok », « inconnu » ou « deja_repondu ».</summary>
    public async Task<string> RepondreRecoursAsync(Guid id, bool accepte, string reponse, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = source.CreateCommand("UPDATE recours SET etat = @e, reponse = @r, repondu_le = @now WHERE id = @id AND etat = 'ouvert'");
        c.Parameters.AddRange(new[] { P("id", id), P("e", accepte ? "accepte" : "refuse"), P("r", reponse), T("now", maintenant) });
        if (await c.ExecuteNonQueryAsync(ct) > 0) return "ok";
        await using var existe = source.CreateCommand("SELECT EXISTS (SELECT 1 FROM recours WHERE id = @id)");
        existe.Parameters.Add(P("id", id));
        return await existe.ExecuteScalarAsync(ct) is true ? "deja_repondu" : "inconnu";
    }

    internal static string Json(object o) => JsonSerializer.Serialize(o, JsonRelais.Options);
}
