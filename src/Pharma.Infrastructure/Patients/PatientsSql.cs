using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Patients;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Infrastructure.Patients;

public sealed class PatientsSql(NpgsqlDataSource db) : IPatients, IMedecins, IOrganismes
{
    public async Task<IReadOnlyList<PatientResume>> RechercherAsync(string texte, int limite, CancellationToken ct = default)
    {
        // Nom, prénom ou « nom prénom » sans accents ni majuscules (suggestions pendant la frappe, 2026-11-18) : une seule expression,
        // qui contient le nom et le prénom, servie par l'index ix_patient_nom_prenom_sans_accent (script 150).
        // Téléphone : par début de numéro, à partir de 4 chiffres, séparateurs ignorés, +213 = 0 (même règle que les crédits clients)
        await using var cmd = db.CreateCommand($"""
            SELECT p.id, p.nom, p.prenom, p.telephone, p.num_assure, p.organisme_id, o.code, p.plafond_credit, p.solde_credit, p.date_fin_droit,
                   p.date_naissance, p.est_chronique
            FROM patient p
            LEFT JOIN organisme o ON o.id = p.organisme_id
            WHERE sans_accent(p.nom || ' ' || COALESCE(p.prenom, '')) ILIKE '%' || sans_accent($4) || '%' ESCAPE '\'
               OR ($3::text IS NOT NULL AND {TelephoneSql.Normalise("p.telephone")} LIKE $3 || '%')
               OR p.num_assure = $1
               -- N° d'assuré saisi avec un autre séparateur (« 690755003842 80 » = « 690755003842/80 ») : chiffres seuls (index ux_patient_num_assure)
               OR (length(regexp_replace($1, '\D', '', 'g')) >= 6 AND p.num_assure IS NOT NULL
                   AND regexp_replace(p.num_assure, '\D', '', 'g') = regexp_replace($1, '\D', '', 'g'))
            ORDER BY p.nom, p.prenom
            LIMIT $2
            """);
        cmd.Parameters.AddWithValue(texte);
        cmd.Parameters.AddWithValue(limite);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)RechercheTelephone.Prefixe(texte) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(Referentiels.MotifRecherche.Echapper(texte));   // $4 : \, % et _ tapés pris à la lettre
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<PatientResume>();
        while (await r.ReadAsync(ct))
            liste.Add(new PatientResume(r.GetInt64(0), r.GetString(1), Texte(r, 2), Texte(r, 3), Texte(r, 4),
                r.IsDBNull(5) ? null : r.GetInt64(5), Texte(r, 6), r.GetDecimal(7), r.GetDecimal(8),
                r.IsDBNull(9) ? null : r.GetFieldValue<DateOnly>(9),
                // Pastilles « +75 ans » et « MC » à la vente (lot A, 2026-12-01)
                r.IsDBNull(10) ? null : r.GetFieldValue<DateOnly>(10), r.GetBoolean(11)));
        return liste;
    }

    public async Task<Patient?> TrouverAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, nom, prenom, telephone, num_assure, organisme_id, plafond_credit, solde_credit
            FROM patient WHERE id = $1
            """);
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new Patient
        {
            Id = r.GetInt64(0), Nom = r.GetString(1), Prenom = Texte(r, 2), Telephone = Texte(r, 3),
            NumAssure = Texte(r, 4), OrganismeId = r.IsDBNull(5) ? null : r.GetInt64(5),
            PlafondCredit = r.GetDecimal(6), SoldeCredit = r.GetDecimal(7)
        };
    }

    public async Task<FichePatient?> FicheAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, nom, prenom, date_naissance, telephone, email, num_assure, organisme_id, est_chronique, plafond_credit, solde_credit,
                   lien, assure_principal_id, date_fin_droit
            FROM patient WHERE id = $1
            """);
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new FichePatient(r.GetInt64(0), r.GetString(1), Texte(r, 2), r.IsDBNull(3) ? null : r.GetFieldValue<DateOnly>(3), Texte(r, 4),
            Texte(r, 5), Texte(r, 6), r.IsDBNull(7) ? null : r.GetInt64(7), r.GetBoolean(8), r.GetDecimal(9), r.GetDecimal(10),
            Texte(r, 11), r.IsDBNull(12) ? null : r.GetInt64(12), r.IsDBNull(13) ? null : r.GetFieldValue<DateOnly>(13));
    }

    public Task<IReadOnlyList<ProchePatient>> ProchesAsync(long id, CancellationToken ct = default) => Proches(db, id, ct);

    /// <summary>
    /// Assuré principal, ayants droit et fiches de même n° d'assuré de base (12 premiers chiffres, index ix_patient_num_assure_base,
    /// script 090) du patient <paramref name="id"/>, lui exclu.
    /// </summary>
    internal static async Task<IReadOnlyList<ProchePatient>> Proches(NpgsqlDataSource db, long id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT p.id, trim(p.nom || ' ' || COALESCE(p.prenom, '')), p.num_assure, p.lien, p.assure_principal_id
            FROM patient m
            JOIN patient p ON p.id <> m.id
             AND (p.id = m.assure_principal_id OR p.assure_principal_id = m.id
                  OR (length(regexp_replace(COALESCE(m.num_assure, ''), '\D', '', 'g')) >= 12 AND p.num_assure IS NOT NULL
                      AND left(regexp_replace(p.num_assure, '\D', '', 'g'), 12) = left(regexp_replace(m.num_assure, '\D', '', 'g'), 12)))
            WHERE m.id = $1
            ORDER BY p.id
            LIMIT 100
            """);
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<ProchePatient>();
        while (await r.ReadAsync(ct))
            liste.Add(new ProchePatient(r.GetInt64(0), r.GetString(1), Texte(r, 2), Texte(r, 3), r.IsDBNull(4) ? null : r.GetInt64(4)));
        return liste;
    }

    public Task<bool> ModifierAsync(FichePatient f, CancellationToken ct = default) => EcrireFicheAsync(f, null, default, ct);

    /// <summary>Fiche et canaux pour prévenir le patient dans UNE seule instruction UPDATE (atomique) : jamais l'une sans l'autre.</summary>
    public Task<bool> ModifierAvecCanauxAsync(FichePatient f, CanauxPrevenirFiche canaux, DateTime quandUtc, CancellationToken ct = default) =>
        EcrireFicheAsync(f, canaux, quandUtc, ct);

    private async Task<bool> EcrireFicheAsync(FichePatient f, CanauxPrevenirFiche? canaux, DateTime quandUtc, CancellationToken ct)
    {
        // Canaux (script 254) : accord « par message » = SMS ou e-mail, daté seulement quand il change (comme EnregistrerChoixAsync)
        var sqlCanaux = canaux is null ? "" : """
            ,
                               prevenir_sms = $14, prevenir_email = $15, prevenir_appel = $16,
                               consentement_sms_le = CASE WHEN consentement_sms IS DISTINCT FROM ($14 OR $15) THEN $17 ELSE consentement_sms_le END,
                               consentement_sms = ($14 OR $15)
            """;
        await using var cmd = db.CreateCommand($"""
            UPDATE patient SET nom = $2, prenom = $3, date_naissance = $4, telephone = $5, email = $6, num_assure = $7,
                               organisme_id = $8, est_chronique = $9, plafond_credit = $10, lien = $11, assure_principal_id = $12,
                               date_fin_droit = $13{sqlCanaux}
            WHERE id = $1
            """);
        cmd.Parameters.AddWithValue(f.Id);
        cmd.Parameters.AddWithValue(f.Nom);
        cmd.Parameters.Add(Nullable(f.Prenom, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(f.DateNaissance, NpgsqlDbType.Date));
        cmd.Parameters.Add(Nullable(f.Telephone, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(f.Email, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(f.NumAssure, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(f.OrganismeId, NpgsqlDbType.Bigint));
        cmd.Parameters.AddWithValue(f.Chronique);
        cmd.Parameters.AddWithValue(f.PlafondCredit);
        cmd.Parameters.Add(Nullable(f.Lien, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(f.AssurePrincipalId, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(Nullable(f.DateFinDroit, NpgsqlDbType.Date));
        if (canaux is { } c)
        {
            cmd.Parameters.AddWithValue(c.Sms);
            cmd.Parameters.AddWithValue(c.Email);
            cmd.Parameters.AddWithValue(c.Appel);
            cmd.Parameters.AddWithValue(DateTime.SpecifyKind(quandUtc, DateTimeKind.Utc));
        }
        try { return await cmd.ExecuteNonQueryAsync(ct) > 0; }
        catch (PostgresException e) when (AssureEnDouble(e)) { throw await RefusAssureAsync(f.NumAssure, f.Id, ct); }
    }

    public async Task<(long Id, string Nom)?> AssureUtiliseAsync(string chiffres, long? sauf, CancellationToken ct = default)
    {
        // Même expression que l'index unique ux_patient_num_assure (script 089)
        await using var cmd = db.CreateCommand("""
            SELECT id, trim(nom || ' ' || COALESCE(prenom, '')) FROM patient
            WHERE num_assure IS NOT NULL AND regexp_replace(num_assure, '\D', '', 'g') = $1 AND ($2::bigint IS NULL OR id <> $2)
            ORDER BY id LIMIT 1
            """);
        cmd.Parameters.AddWithValue(chiffres);
        cmd.Parameters.Add(Nullable(sauf, NpgsqlDbType.Bigint));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetInt64(0), r.GetString(1)) : null;
    }

    private static bool AssureEnDouble(PostgresException e) =>
        e.SqlState == PostgresErrorCodes.UniqueViolation && e.ConstraintName == "ux_patient_num_assure";

    /// <summary>Course entre deux postes : l'index unique a refusé ; message avec le nom du patient qui a déjà ce n°.</summary>
    private async Task<RegleMetierException> RefusAssureAsync(string? numAssure, long? sauf, CancellationToken ct)
    {
        var autre = RegleNumAssure.Chiffres(numAssure) is { } c ? await AssureUtiliseAsync(c, sauf, ct) : null;
        return new RegleMetierException(autre is { } a ? RegleNumAssure.Message(a.Nom) : "N° d’assuré déjà utilisé par un autre patient.",
            RegleNumAssure.Champ);
    }

    async Task<bool> IMedecins.ModifierAsync(Medecin m, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE medecin SET nom = $2, specialite = $3, telephone = $4, adresse = $5, email = $6, numero_ordre = $7, code_prestataire = $8, wilaya = $9 WHERE id = $1
            """);
        cmd.Parameters.AddWithValue(m.Id);
        ParametresMedecin(cmd, m);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>Nom, spécialité, téléphone, adresse, e-mail, n° d'ordre et code CNAS (code_prestataire), dans cet ordre, à la suite des paramètres déjà posés.</summary>
    private static void ParametresMedecin(NpgsqlCommand cmd, Medecin m)
    {
        cmd.Parameters.AddWithValue(m.Nom);
        cmd.Parameters.Add(Nullable(m.Specialite, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(m.Telephone, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(m.Adresse, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(m.Email, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(m.NumeroOrdre, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(m.CodeCnas, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(m.Wilaya, NpgsqlDbType.Text));
    }

    public async Task<long> CreerAsync(NouveauPatient p, long? creePar, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO patient (nom, prenom, telephone, num_assure, organisme_id, plafond_credit, email, cree_par)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8) RETURNING id
            """);
        cmd.Parameters.AddWithValue(p.Nom);
        cmd.Parameters.Add(Nullable(p.Prenom, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(p.Telephone, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(p.NumAssure, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(p.OrganismeId, NpgsqlDbType.Bigint));
        cmd.Parameters.AddWithValue(p.PlafondCredit);
        cmd.Parameters.Add(Nullable(p.Email, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(creePar, NpgsqlDbType.Bigint));
        try { return (long)(await cmd.ExecuteScalarAsync(ct))!; }
        catch (PostgresException e) when (AssureEnDouble(e)) { throw await RefusAssureAsync(p.NumAssure, null, ct); }
    }

    async Task<IReadOnlyList<Medecin>> IMedecins.RechercherAsync(string texte, int limite, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, nom, specialite, telephone, adresse, email, numero_ordre, code_prestataire, wilaya FROM medecin
            WHERE sans_accent(nom) ILIKE '%' || sans_accent($1) || '%' ESCAPE '\' ORDER BY nom LIMIT $2   -- index ix_medecin_nom_sans_accent (script 150)
            """);
        cmd.Parameters.AddWithValue(Referentiels.MotifRecherche.Echapper(texte));
        cmd.Parameters.AddWithValue(limite);
        return await LireMedecinsAsync(cmd, ct);
    }

    async Task<Medecin?> IMedecins.LireAsync(long id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT id, nom, specialite, telephone, adresse, email, numero_ordre, code_prestataire, wilaya FROM medecin WHERE id = $1");
        cmd.Parameters.AddWithValue(id);
        return (await LireMedecinsAsync(cmd, ct)).FirstOrDefault();
    }

    async Task<IReadOnlyList<Medecin>> IMedecins.SansWilayaAsync(string? texte, int limite, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, nom, specialite, telephone, adresse, email, numero_ordre, code_prestataire, wilaya FROM medecin
            WHERE wilaya IS NULL AND ($1::text IS NULL OR sans_accent(nom) ILIKE '%' || sans_accent($1) || '%' ESCAPE '\') ORDER BY nom LIMIT $2
            """);
        // Sans accents ni majuscules, comme la recherche des médecins ; \, % et _ tapés pris à la lettre
        cmd.Parameters.Add(Nullable(Referentiels.MotifRecherche.EchapperOuNull(texte), NpgsqlDbType.Text));
        cmd.Parameters.AddWithValue(limite);
        return await LireMedecinsAsync(cmd, ct);
    }

    private static async Task<IReadOnlyList<Medecin>> LireMedecinsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<Medecin>();
        while (await r.ReadAsync(ct))
            liste.Add(new Medecin(r.GetInt64(0), r.GetString(1), Texte(r, 2), Texte(r, 3), Texte(r, 4), Texte(r, 5), Texte(r, 6), Texte(r, 7), Texte(r, 8)));
        return liste;
    }

    async Task<long> IMedecins.CreerAsync(Medecin m, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO medecin (nom, specialite, telephone, adresse, email, numero_ordre, code_prestataire, wilaya) VALUES ($1, $2, $3, $4, $5, $6, $7, $8) RETURNING id
            """);
        ParametresMedecin(cmd, m);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<Organisme>> ListerAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT id, code, nom, delai_paiement_jours FROM organisme WHERE actif ORDER BY code");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<Organisme>();
        while (await r.ReadAsync(ct)) liste.Add(new Organisme(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3)));
        return liste;
    }

    private static string? Texte(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static NpgsqlParameter Nullable(object? valeur, NpgsqlDbType type) =>
        new() { Value = valeur ?? DBNull.Value, NpgsqlDbType = type };
}
