using Npgsql;
using NpgsqlTypes;
using Pharma.Patient.Donnees;

namespace Pharma.Patient.Demandes;

/// <summary>Lien de première demande (script qarib 007) : empreintes seulement, jamais le jeton ni le code.</summary>
public sealed record LigneLien(Guid Id, byte[] JetonSha256, string CodeEmpreinte, string Indice, string CleId, string ClePublique, DateTimeOffset ExpireLe,
    string Etat, int Essais);

/// <summary>Dépôt d'une demande (une par lien) : champs déjà contrôlés, taille et nombre de morceaux de l'enveloppe chiffrée annoncés.</summary>
public sealed record LigneDepot(Guid Id, Guid LienId, byte[] SecretSha256, string Formule, string ChampsJson, string VersionConsentement, int Taille, int Morceaux,
    string Statut, DateTimeOffset CreeLe);

/// <summary>Accès SQL des premières demandes (version légère, sous-lot 1f). Requêtes paramétrées seulement.</summary>
public sealed class DepotDemandes(NpgsqlDataSource source)
{
    private NpgsqlCommand Cmd(string sql, Tx? tx) => tx is null ? source.CreateCommand(sql) : new NpgsqlCommand(sql, tx.Cx, tx.T);

    private static NpgsqlParameter P(string nom, object? valeur) => new(nom, valeur ?? DBNull.Value);
    private static NpgsqlParameter H(string nom, byte[] valeur) => new(nom, NpgsqlDbType.Bytea) { Value = valeur };
    private static NpgsqlParameter T(string nom, DateTimeOffset valeur) => new(nom, NpgsqlDbType.TimestampTz) { Value = valeur.ToUniversalTime() };
    private static NpgsqlParameter J(string nom, string json) => new(nom, NpgsqlDbType.Jsonb) { Value = json };
    private static NpgsqlParameter S(string nom, int valeur) => new(nom, NpgsqlDbType.Smallint) { Value = (short)valeur };

    private const string ColonnesLien = "id, jeton_sha256, code_empreinte, indice, cle_id, cle_publique, expire_le, etat, essais";

    private static LigneLien Lien(NpgsqlDataReader r) => new(r.GetGuid(0), (byte[])r[1], r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
        r.GetFieldValue<DateTimeOffset>(6), r.GetString(7), r.GetInt16(8));

    /// <summary>Lien reçu du central (événement « lien_demande ») ; un renvoi du même lien ne change rien. Vrai si créé.</summary>
    public async Task<bool> CreerLienAsync(Tx tx, Guid id, byte[] jetonSha256, string codeEmpreinte, string indice, string cleId, string clePublique,
        DateTimeOffset expireLe, DateTimeOffset maintenant, CancellationToken ct)
    {
        await Carnet.NoterAsync(tx, Carnet.Origines.Relais, null, ct);   // carnet (script 009) : lien reçu du central
        await using var c = Cmd("INSERT INTO lien_demande (id, jeton_sha256, code_empreinte, indice, cle_id, cle_publique, expire_le, recu_le, change_le) "
                                + "VALUES (@id, @j, @c, @i, @k, @p, @e, @now, @now) ON CONFLICT DO NOTHING", tx);
        c.Parameters.AddRange(new[] { P("id", id), H("j", jetonSha256), P("c", codeEmpreinte), P("i", indice), P("k", cleId), P("p", clePublique), T("e", expireLe), T("now", maintenant) });
        return await c.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Annulation par l'éditeur : la demande pas encore relevée est effacée (morceaux et élément de la file avec elle) ; le lien est refusé désormais.</summary>
    public async Task<bool> AnnulerLienAsync(Tx tx, Guid id, DateTimeOffset maintenant, CancellationToken ct)
    {
        await Carnet.NoterAsync(tx, Carnet.Origines.Relais, Carnet.Motifs.LienAnnule, ct);   // carnet (script 009) : demande effacée sur ordre de l'éditeur
        await using (var c = Cmd("DELETE FROM demande_depot WHERE lien_id = @id", tx))
        {
            c.Parameters.Add(P("id", id));
            await c.ExecuteNonQueryAsync(ct);
        }
        await using (var c = Cmd("DELETE FROM relais_sortant WHERE type = 'lien_bloque' AND contenu ->> 'lienId' = @t", tx))
        {
            c.Parameters.Add(P("t", id.ToString("D")));
            await c.ExecuteNonQueryAsync(ct);
        }
        await using var u = Cmd("UPDATE lien_demande SET etat = 'annule', change_le = @now WHERE id = @id", tx);
        u.Parameters.AddRange(new[] { P("id", id), T("now", maintenant) });
        return await u.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<LigneLien?> LienParJetonAsync(byte[] jetonSha256, CancellationToken ct, Tx? tx = null, bool verrou = false)
    {
        await using var c = Cmd($"SELECT {ColonnesLien} FROM lien_demande WHERE jeton_sha256 = @j" + (verrou ? " FOR UPDATE" : ""), tx);
        c.Parameters.Add(H("j", jetonSha256));
        await using var r = await c.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lien(r) : null;
    }

    public async Task<LigneLien?> LienAsync(Guid id, CancellationToken ct, Tx? tx = null, bool verrou = false)
    {
        await using var c = Cmd($"SELECT {ColonnesLien} FROM lien_demande WHERE id = @id" + (verrou ? " FOR UPDATE" : ""), tx);
        c.Parameters.Add(P("id", id));
        await using var r = await c.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lien(r) : null;
    }

    /// <summary>Code faux : un essai de plus ; au dernier, le lien est bloqué et l'éditeur prévenu (élément « lien_bloque »). Rend les essais comptés.</summary>
    public async Task<int> CompterEssaiAsync(Tx tx, Guid id, int essaisMax, string elementBloqueJson, DateTimeOffset maintenant, CancellationToken ct)
    {
        await using var c = Cmd("UPDATE lien_demande SET essais = LEAST(essais + 1, @max), dernier_essai_le = @now, change_le = @now, "
                                + "etat = CASE WHEN essais + 1 >= @max THEN 'bloque' ELSE etat END WHERE id = @id RETURNING essais", tx);
        c.Parameters.AddRange(new[] { P("id", id), S("max", essaisMax), T("now", maintenant) });
        var essais = Convert.ToInt32(await c.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        if (essais >= essaisMax)
        {
            // Un éventuel dépôt resté en cours d'envoi est effacé avec le blocage (carnet, script 009)
            await Carnet.NoterAsync(tx, Carnet.Origines.Demandeur, Carnet.Motifs.LienBloque, ct);
            await using (var d = Cmd("DELETE FROM demande_depot WHERE lien_id = @id AND statut = 'en_envoi'", tx))
            {
                d.Parameters.Add(P("id", id));
                await d.ExecuteNonQueryAsync(ct);
            }
            await using var s = Cmd("INSERT INTO relais_sortant (type, contenu, cree_le) VALUES ('lien_bloque', @c, @now)", tx);
            s.Parameters.AddRange(new[] { J("c", elementBloqueJson), T("now", maintenant) });
            await s.ExecuteNonQueryAsync(ct);
        }
        return essais;
    }

    /// <summary>Nouveau dépôt pour le lien (un éventuel dépôt resté en cours d'envoi est remplacé : reprise après une coupure) ; le lien passe « en_depot ».</summary>
    public async Task CreerDepotAsync(Tx tx, Guid id, Guid lienId, byte[] secretSha256, string formule, string champsJson, string version, int taille, int morceaux,
        DateTimeOffset maintenant, CancellationToken ct)
    {
        // Carnet (script 009) : dépôt repris (l'ancien est effacé), puis nouveaux champs reçus du demandeur
        await Carnet.NoterAsync(tx, Carnet.Origines.Demandeur, Carnet.Motifs.DepotRepris, ct);
        await using (var d = Cmd("DELETE FROM demande_depot WHERE lien_id = @l AND statut = 'en_envoi'", tx))
        {
            d.Parameters.Add(P("l", lienId));
            await d.ExecuteNonQueryAsync(ct);
        }
        await Carnet.NoterAsync(tx, Carnet.Origines.Demandeur, Carnet.Motifs.DepotDemande, ct);
        await using (var c = Cmd("INSERT INTO demande_depot (id, lien_id, secret_sha256, formule, champs, version_consentement, taille, morceaux, cree_le) "
                                 + "VALUES (@id, @l, @s, @f, @c, @v, @t, @m, @now)", tx))
        {
            c.Parameters.AddRange(new[] { P("id", id), P("l", lienId), H("s", secretSha256), P("f", formule), J("c", champsJson), P("v", version), P("t", taille), S("m", morceaux), T("now", maintenant) });
            await c.ExecuteNonQueryAsync(ct);
        }
        await using var u = Cmd("UPDATE lien_demande SET etat = 'en_depot', change_le = @now WHERE id = @l", tx);
        u.Parameters.AddRange(new[] { P("l", lienId), T("now", maintenant) });
        await u.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Lien du dépôt, lu SANS verrou : sert à verrouiller le lien AVANT le dépôt, dans le même ordre que le dépôt d'une demande (audit 1e, point 3).</summary>
    public async Task<Guid?> LienDuDepotAsync(Tx tx, Guid id, CancellationToken ct)
    {
        await using var c = Cmd("SELECT lien_id FROM demande_depot WHERE id = @id", tx);
        c.Parameters.Add(P("id", id));
        return await c.ExecuteScalarAsync(ct) is Guid l ? l : null;
    }

    public async Task<LigneDepot?> DepotAsync(Tx tx, Guid id, CancellationToken ct)
    {
        await using var c = Cmd("SELECT id, lien_id, secret_sha256, formule, champs::text, version_consentement, taille, morceaux, statut, cree_le "
                                + "FROM demande_depot WHERE id = @id FOR UPDATE", tx);
        c.Parameters.Add(P("id", id));
        await using var r = await c.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new LigneDepot(r.GetGuid(0), r.GetGuid(1), (byte[])r[2], r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt32(6), r.GetInt16(7), r.GetString(8),
                r.GetFieldValue<DateTimeOffset>(9))
            : null;
    }

    public async Task EnregistrerMorceauAsync(Tx tx, Guid depotId, int n, byte[] contenu, CancellationToken ct)
    {
        await using var c = Cmd("INSERT INTO demande_morceau (depot_id, n, contenu) VALUES (@d, @n, @c) ON CONFLICT (depot_id, n) DO UPDATE SET contenu = EXCLUDED.contenu", tx);
        c.Parameters.AddRange(new[] { P("d", depotId), S("n", n), H("c", contenu) });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task<(int Morceaux, long Octets)> ReceptionAsync(Tx tx, Guid depotId, CancellationToken ct)
    {
        await using var c = Cmd("SELECT count(*), COALESCE(sum(octet_length(contenu)), 0) FROM demande_morceau WHERE depot_id = @d", tx);
        c.Parameters.Add(P("d", depotId));
        await using var r = await c.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return ((int)r.GetInt64(0), Convert.ToInt64(r.GetValue(1), System.Globalization.CultureInfo.InvariantCulture));
    }

    public async Task EffacerMorceauxAsync(Tx tx, Guid depotId, CancellationToken ct)
    {
        await using var c = Cmd("DELETE FROM demande_morceau WHERE depot_id = @d", tx);
        c.Parameters.Add(P("d", depotId));
        await c.ExecuteNonQueryAsync(ct);
    }

    /// <summary>SHA-256 de l'enveloppe entière (morceaux dans l'ordre), calculé par la base.</summary>
    public async Task<byte[]> EmpreinteAsync(Tx tx, Guid depotId, CancellationToken ct)
    {
        await using var c = Cmd("SELECT sha256(string_agg(contenu, ''::bytea ORDER BY n)) FROM demande_morceau WHERE depot_id = @d", tx);
        c.Parameters.Add(P("d", depotId));
        return (byte[])(await c.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Dépôt complet : empreinte gardée, lien « utilise » (usage unique), élément posé dans la file du relais ; une seule transaction.</summary>
    public async Task TerminerAsync(Tx tx, LigneDepot d, string empreinte, string elementJson, DateTimeOffset maintenant, CancellationToken ct)
    {
        await Carnet.NoterAsync(tx, Carnet.Origines.Demandeur, Carnet.Motifs.DepotDemande, ct);   // carnet (script 009) : dépôt complet, destiné à l'éditeur
        await using (var c = Cmd("UPDATE demande_depot SET statut = 'complete', empreinte = @e, complete_le = @now WHERE id = @id", tx))
        {
            c.Parameters.AddRange(new[] { P("id", d.Id), P("e", empreinte), T("now", maintenant) });
            await c.ExecuteNonQueryAsync(ct);
        }
        await using (var c = Cmd("UPDATE lien_demande SET etat = 'utilise', change_le = @now WHERE id = @l", tx))
        {
            c.Parameters.AddRange(new[] { P("l", d.LienId), T("now", maintenant) });
            await c.ExecuteNonQueryAsync(ct);
        }
        await using var s = Cmd("INSERT INTO relais_sortant (type, demande_id, contenu, cree_le) VALUES ('demande_tracodex', @d, @c, @now)", tx);
        s.Parameters.AddRange(new[] { P("d", d.Id), J("c", elementJson), T("now", maintenant) });
        await s.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Un morceau de la pièce chiffrée à remettre au central ; null s'il n'existe plus (accusé, annulé ou effacé) ou si la demande n'est pas complète.</summary>
    public async Task<byte[]?> MorceauAsync(Guid depotId, int n, CancellationToken ct)
    {
        await using var c = source.CreateCommand("SELECT m.contenu FROM demande_morceau m JOIN demande_depot d ON d.id = m.depot_id "
                                                 + "WHERE m.depot_id = @d AND m.n = @n AND d.statut = 'complete'");
        c.Parameters.AddRange(new[] { P("d", depotId), S("n", n) });
        return await c.ExecuteScalarAsync(ct) as byte[];
    }
}
