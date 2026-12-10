using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Pharma.Shared.Patient;

namespace Pharma.Cloud.Api.Patients;

/// <summary>Message de la file du relais (<c>patient_relais_file</c>) à remettre au service patient. Charge : JSON propre au type (code en clair UNE fois pour « code » et « activation », vidé à l'accusé).</summary>
public sealed record LigneRelais(long Id, Guid? DossierId, string? Pseudonyme, string Type, JsonElement Charge, DateTimeOffset CreeLe, int Essais);

/// <summary>Résultat de <c>cloud_patient_ordonnance_recevoir</c> : ok, deja_recu, ferme, format, officine_inactive, compte_suspendu, compte_clos, renvoi_refuse.</summary>
public sealed record ResultatReception(string Statut, Guid? DossierId);

/// <summary>Accès du relais à la base centrale : uniquement les fonctions <c>cloud_patient_*</c> des scripts 091 à 093 (rôle de l'API, aucun droit sur les tables).</summary>
public interface IDepotRelaisPatient
{
    Task<bool> ServiceOuvertAsync(CancellationToken ct);
    Task<IReadOnlyList<LigneRelais>> ProchainsAsync(int max, CancellationToken ct);
    Task<int> AccuserAsync(IReadOnlyCollection<long> ids, CancellationToken ct);
    Task<ResultatReception> RecevoirAsync(string reference, string pseudonyme, string prenom, string langue, Guid[] officines, string[] cleIds, byte[][] enveloppes,
        int avertissement, Guid? origine, CancellationToken ct);
    Task<Guid?> DossierParRefAsync(string pseudonyme, string reference, CancellationToken ct);
    Task<string> AnnulerAsync(string pseudonyme, Guid dossier, CancellationToken ct);
    Task<string> AccordPropositionAsync(string pseudonyme, Guid dossier, bool accepte, CancellationToken ct);
    Task<string> AjouterOfficineAsync(string pseudonyme, Guid dossier, Guid officine, CancellationToken ct);
    Task<string> DeposerRecoursAsync(Guid reference, string pseudonyme, string decision, string? texte, CancellationToken ct);
    Task<int> CompteSupprimeAsync(string pseudonyme, CancellationToken ct);
    Task ResultatActivationAsync(long activation, string resultat, CancellationToken ct);
    /// <summary>Vue du dossier à la forme du relais (JSON de <c>cloud_patient_relais_vue</c>, sans le code) ; null si le dossier n'existe plus.</summary>
    Task<string?> VueAsync(Guid dossier, CancellationToken ct);
    Task<Guid?> RecoursReferenceAsync(long recours, CancellationToken ct);
    Task<IReadOnlyList<OfficineAdherenteV1>> AnnuaireAsync(CancellationToken ct);
    /// <summary>Limites d'envoi réglées par l'éditeur (cloud_patient_limites, script 098).</summary>
    Task<(int ActivesMax, int JourMax)> LimitesAsync(CancellationToken ct);
    Task<IReadOnlyList<(string Action, int Nombre)>> MinuteursAsync(CancellationToken ct);
    Task<IReadOnlyList<(string Element, long Nombre)>> PurgerAsync(CancellationToken ct);

    // Version légère, sous-lot 1f (script central 113) : premières demandes
    /// <summary>Script central 117 : « recueLe » (date de réception au service patient) sert au refus d'un lien échu (audit 1e, point 7).</summary>
    Task<string> DemandeRecevoirAsync(Guid id, Guid lien, string formule, string champsJson, string version, string cleId, byte[] enveloppe, string empreinte,
        DateTimeOffset recueLe, CancellationToken ct);
    Task<string> DemandeLienBloqueAsync(Guid lien, CancellationToken ct);
}

/// <summary>Implémentation PostgreSQL du relais : une commande par appel, aucun SQL libre (fonctions des scripts 091 à 093 seulement).</summary>
public sealed class DepotRelaisPatientSql(NpgsqlDataSource db) : IDepotRelaisPatient
{
    private async Task<T?> UnAsync<T>(string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = db.CreateCommand(sql);
        foreach (var v in valeurs) cmd.Parameters.Add(new NpgsqlParameter { Value = v ?? DBNull.Value });
        var r = await cmd.ExecuteScalarAsync(ct);
        return r is null or DBNull ? default : (T)r;
    }

    public async Task<bool> ServiceOuvertAsync(CancellationToken ct) => await UnAsync<bool>("SELECT cloud_patient_ouvert()", ct);

    public async Task<IReadOnlyList<LigneRelais>> ProchainsAsync(int max, CancellationToken ct)
    {
        var liste = new List<LigneRelais>();
        await using var cmd = db.CreateCommand("SELECT id, dossier_id, pseudonyme, type, charge::text, cree_le, essais FROM cloud_patient_relais_prochains($1)");
        cmd.Parameters.AddWithValue(max);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            using var doc = JsonDocument.Parse(r.GetString(4));
            liste.Add(new LigneRelais(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3), doc.RootElement.Clone(),
                r.GetFieldValue<DateTimeOffset>(5), r.GetInt16(6)));
        }
        return liste;
    }

    public async Task<int> AccuserAsync(IReadOnlyCollection<long> ids, CancellationToken ct) =>
        ids.Count == 0 ? 0 : await UnAsync<int>("SELECT cloud_patient_relais_accuser($1)", ct, ids.ToArray());

    public async Task<ResultatReception> RecevoirAsync(string reference, string pseudonyme, string prenom, string langue, Guid[] officines, string[] cleIds, byte[][] enveloppes,
        int avertissement, Guid? origine, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, dossier_id FROM cloud_patient_ordonnance_recevoir($1, $2, $3, $4, $5, $6, $7, $8, $9)");
        cmd.Parameters.AddWithValue(reference);
        cmd.Parameters.AddWithValue(pseudonyme);
        cmd.Parameters.AddWithValue(prenom);
        cmd.Parameters.AddWithValue(langue);
        cmd.Parameters.AddWithValue(officines);
        cmd.Parameters.AddWithValue(cleIds);
        cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bytea, Value = enveloppes });
        cmd.Parameters.AddWithValue(avertissement);
        cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = origine is null ? DBNull.Value : origine });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new InvalidOperationException("réponse vide du serveur central (réception d'une ordonnance)");
        return new ResultatReception(r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1));
    }

    public async Task<Guid?> DossierParRefAsync(string pseudonyme, string reference, CancellationToken ct) =>
        await UnAsync<Guid?>("SELECT cloud_patient_dossier_par_ref($1, $2)", ct, pseudonyme, reference);

    public async Task<string> AnnulerAsync(string pseudonyme, Guid dossier, CancellationToken ct) =>
        await UnAsync<string>("SELECT statut FROM cloud_patient_ordonnance_annuler($1, $2)", ct, pseudonyme, dossier) ?? "inconnu";

    public async Task<string> AccordPropositionAsync(string pseudonyme, Guid dossier, bool accepte, CancellationToken ct) =>
        await UnAsync<string>("SELECT statut FROM cloud_patient_accord_proposition($1, $2, $3)", ct, pseudonyme, dossier, accepte) ?? "inconnu";

    public async Task<string> AjouterOfficineAsync(string pseudonyme, Guid dossier, Guid officine, CancellationToken ct) =>
        await UnAsync<string>("SELECT statut FROM cloud_patient_ajouter_officine($1, $2, $3)", ct, pseudonyme, dossier, officine) ?? "inconnu";

    public async Task<string> DeposerRecoursAsync(Guid reference, string pseudonyme, string decision, string? texte, CancellationToken ct) =>
        await UnAsync<string>("SELECT statut FROM cloud_patient_recours_deposer_externe($1, $2, $3, $4)", ct, reference, pseudonyme, decision, texte) ?? "inconnu";

    public async Task<int> CompteSupprimeAsync(string pseudonyme, CancellationToken ct) =>
        await UnAsync<int>("SELECT cloud_patient_compte_supprimer($1)", ct, pseudonyme);

    public async Task ResultatActivationAsync(long activation, string resultat, CancellationToken ct) =>
        await UnAsync<string>("SELECT statut FROM cloud_patient_activation_resultat($1, $2)", ct, activation, resultat);

    public async Task<string?> VueAsync(Guid dossier, CancellationToken ct) =>
        await UnAsync<string>("SELECT cloud_patient_relais_vue($1)::text", ct, dossier);

    public async Task<Guid?> RecoursReferenceAsync(long recours, CancellationToken ct) =>
        await UnAsync<Guid?>("SELECT cloud_patient_recours_reference($1)", ct, recours);

    public async Task<(int ActivesMax, int JourMax)> LimitesAsync(CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT ordonnances_actives_max, ordonnances_jour_max FROM cloud_patient_limites()");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new InvalidOperationException("Limites d'envoi introuvables (patient_reglage_editeur).");
        return (r.GetInt32(0), r.GetInt32(1));
    }

    public async Task<IReadOnlyList<OfficineAdherenteV1>> AnnuaireAsync(CancellationToken ct)
    {
        var liste = new List<OfficineAdherenteV1>();
        await using var cmd = db.CreateCommand("""
            SELECT officine_id, nom, adresse, commune_id, commune_nom, commune_nom_ar, wilaya_code, wilaya_nom, wilaya_nom_ar, cle_publique FROM cloud_patient_annuaire_officines()
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new OfficineAdherenteV1(r.GetGuid(0).ToString("D"), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
                r.GetString(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9)));
        return liste;
    }

    public async Task<IReadOnlyList<(string Action, int Nombre)>> MinuteursAsync(CancellationToken ct)
    {
        var liste = new List<(string, int)>();
        await using var cmd = db.CreateCommand("SELECT action, nombre FROM cloud_patient_minuteurs()");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add((r.GetString(0), r.GetInt32(1)));
        return liste;
    }

    public async Task<IReadOnlyList<(string Element, long Nombre)>> PurgerAsync(CancellationToken ct)
    {
        var liste = new List<(string, long)>();
        await using (var cmd = db.CreateCommand("SELECT element, nombre FROM cloud_patient_purger()"))
        {
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) liste.Add((r.GetString(0), r.GetInt64(1)));
        }
        // Liens de première demande échus (script 113) : état « expire » ; demandes et pièces jamais effacées ici (au choix de l'éditeur)
        liste.Add(("demande_lien_expire", await UnAsync<int>("SELECT cloud_demande_purger()", ct)));
        return liste;
    }

    public async Task<string> DemandeRecevoirAsync(Guid id, Guid lien, string formule, string champsJson, string version, string cleId, byte[] enveloppe, string empreinte,
        DateTimeOffset recueLe, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_patient_demande_recevoir($1, $2, $3, $4::jsonb, $5, $6, $7, $8, $9)");
        foreach (var v in new object[] { id, lien, formule, champsJson, version, cleId, enveloppe, empreinte, recueLe.ToUniversalTime() })
            cmd.Parameters.Add(new NpgsqlParameter { Value = v });
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<string> DemandeLienBloqueAsync(Guid lien, CancellationToken ct) =>
        await UnAsync<string>("SELECT cloud_patient_demande_lien_bloque($1)", ct, lien) ?? "lien_inconnu";
}
