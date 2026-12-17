using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Caisse;
using Pharma.Application.Personnel;
using Pharma.Domain.Caisse;
using Pharma.Domain.Commun;
using Pharma.Domain.Personnel;
using Pharma.Infrastructure.Caisse;
using Pharma.Infrastructure.Tresorerie;

namespace Pharma.Infrastructure.Personnel;

/// <summary>
/// Paie et avances du personnel (database/migration/officine/262_personnel.sql). Chaque avance, versement ou annulation s'écrit avec sa
/// sortie (ou son retour) d'argent dans une seule transaction, le membre verrouillé : deux postes ne dépassent pas le plafond ni ne
/// retiennent deux fois les mêmes avances. Le tiroir passe par les écritures de TiroirSql (attendu de la clôture), la trésorerie par
/// mouvement_tresorerie (dépense « salaires »). Ni le nom ni la note du membre ne vont dans ces écritures (envoyées au central).
/// </summary>
public sealed class PersonnelSql(NpgsqlDataSource db) : IPersonnel
{
    private const string LibelleAvance = "Avance au personnel";
    private const string LibelleSalaire = "Salaire du personnel";

    private static NpgsqlParameter V(object? v, NpgsqlDbType type) => new() { Value = v ?? DBNull.Value, NpgsqlDbType = type };

    /// <summary>Avances actives moins retenues des versements actifs : ce qui reste à retenir sur les prochains salaires.</summary>
    private const string NonRetenues = """
        ((SELECT COALESCE(sum(a.montant), 0) FROM personnel_avance a WHERE a.membre_id = m.id AND a.annulee_le IS NULL)
         - (SELECT COALESCE(sum(v.retenue), 0) FROM personnel_versement v WHERE v.membre_id = m.id AND v.annulee_le IS NULL))
        """;

    private const string DuMois = """
        (SELECT COALESCE(sum(a.montant), 0) FROM personnel_avance a WHERE a.membre_id = m.id AND a.annulee_le IS NULL
            AND a.date_avance >= $1 AND a.date_avance < ($1::date + interval '1 month'))
        """;

    public async Task<decimal?> PlafondPourcentageAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT plafond_pct FROM parametre_personnel WHERE id = 1");
        return await cmd.ExecuteScalarAsync(ct) is decimal d ? d : null;
    }

    public async Task ModifierPlafondPourcentageAsync(decimal? pourcentage, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO parametre_personnel (id, plafond_pct, modifie_le, modifie_par) VALUES (1, $1, now(), $2)
            ON CONFLICT (id) DO UPDATE SET plafond_pct = EXCLUDED.plafond_pct, modifie_le = now(), modifie_par = EXCLUDED.modifie_par
            """);
        cmd.Parameters.Add(V(pourcentage, NpgsqlDbType.Numeric));
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<MembrePersonnel>> MembresAsync(DateOnly mois, bool inclureInactifs, CancellationToken ct = default) =>
        await LireMembresAsync(mois, inclureInactifs, null, ct);

    private async Task<IReadOnlyList<MembrePersonnel>> LireMembresAsync(DateOnly mois, bool inclureInactifs, long? id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT m.id, m.nom, m.fonction, m.utilisateur_id, u.identifiant, m.salaire_net, m.plafond_avance, m.date_entree, m.actif,
                   {DuMois}, {NonRetenues},
                   EXISTS (SELECT 1 FROM personnel_versement v WHERE v.membre_id = m.id AND v.mois = $1 AND v.annulee_le IS NULL),
                   (SELECT plafond_pct FROM parametre_personnel WHERE id = 1)
            FROM personnel_membre m
            LEFT JOIN utilisateur u ON u.id = m.utilisateur_id
            WHERE ($2 OR m.actif) AND ($3::bigint IS NULL OR m.id = $3)
            ORDER BY m.actif DESC, lower(m.nom)
            """);
        cmd.Parameters.AddWithValue(mois);
        cmd.Parameters.AddWithValue(inclureInactifs || id is not null);
        cmd.Parameters.Add(V(id, NpgsqlDbType.Bigint));
        var liste = new List<MembrePersonnel>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var salaire = r.GetDecimal(5);
            decimal? plafondMembre = r.IsDBNull(6) ? null : r.GetDecimal(6);
            decimal? pct = r.IsDBNull(12) ? null : r.GetDecimal(12);
            liste.Add(new MembrePersonnel(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetInt64(3),
                r.IsDBNull(4) ? null : r.GetString(4), salaire, plafondMembre, r.IsDBNull(7) ? null : r.GetFieldValue<DateOnly>(7), r.GetBoolean(8),
                r.GetDecimal(9), r.GetDecimal(10), RegleAvancePersonnel.Plafond(salaire, plafondMembre, pct), r.GetBoolean(11)));
        }
        return liste;
    }

    public async Task<FichePersonnel?> FicheAsync(long membreId, DateOnly mois, CancellationToken ct = default)
    {
        var membre = (await LireMembresAsync(mois, true, membreId, ct)).FirstOrDefault();
        if (membre is null) return null;
        return new FichePersonnel(membre, await LireAvancesAsync(membreId, null, ct), await LireVersementsAsync(membreId, null, ct));
    }

    private const string SqlAvances = """
        SELECT a.id, a.membre_id, a.date_avance, a.montant, a.source, COALESCE(t.numero, c.nom, ''), a.note, COALESCE(u.nom_complet, ''),
               a.annulee_le, a.motif_annulation
        FROM personnel_avance a
        LEFT JOIN mouvement_tiroir t ON t.id = a.mouvement_tiroir_id
        LEFT JOIN mouvement_tresorerie mt ON mt.id = a.mouvement_tresorerie_id
        LEFT JOIN compte_tresorerie c ON c.id = mt.compte_id
        LEFT JOIN utilisateur u ON u.id = a.utilisateur_id
        WHERE ($1::bigint IS NULL OR a.membre_id = $1) AND ($2::bigint IS NULL OR a.id = $2)
        ORDER BY a.date_avance DESC, a.id DESC
        """;

    private async Task<IReadOnlyList<AvancePersonnel>> LireAvancesAsync(long? membreId, long? id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(SqlAvances);
        cmd.Parameters.Add(V(membreId, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(V(id, NpgsqlDbType.Bigint));
        var liste = new List<AvancePersonnel>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new AvancePersonnel(r.GetInt64(0), r.GetInt64(1), r.GetFieldValue<DateOnly>(2), r.GetDecimal(3), r.GetString(4), r.GetString(5),
                r.IsDBNull(6) ? null : r.GetString(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetDateTime(8), r.IsDBNull(9) ? null : r.GetString(9)));
        return liste;
    }

    private const string SqlVersements = """
        SELECT v.id, v.membre_id, v.mois, v.date_versement, v.salaire, v.retenue, v.verse, v.report, v.source, COALESCE(t.numero, c.nom), v.note,
               COALESCE(u.nom_complet, ''), v.annulee_le, v.motif_annulation
        FROM personnel_versement v
        LEFT JOIN mouvement_tiroir t ON t.id = v.mouvement_tiroir_id
        LEFT JOIN mouvement_tresorerie mt ON mt.id = v.mouvement_tresorerie_id
        LEFT JOIN compte_tresorerie c ON c.id = mt.compte_id
        LEFT JOIN utilisateur u ON u.id = v.utilisateur_id
        WHERE ($1::bigint IS NULL OR v.membre_id = $1) AND ($2::bigint IS NULL OR v.id = $2)
        ORDER BY v.mois DESC, v.id DESC
        """;

    private async Task<IReadOnlyList<VersementPersonnel>> LireVersementsAsync(long? membreId, long? id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(SqlVersements);
        cmd.Parameters.Add(V(membreId, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(V(id, NpgsqlDbType.Bigint));
        var liste = new List<VersementPersonnel>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new VersementPersonnel(r.GetInt64(0), r.GetInt64(1), r.GetFieldValue<DateOnly>(2), r.GetFieldValue<DateOnly>(3), r.GetDecimal(4),
                r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7), r.IsDBNull(8) ? null : r.GetString(8), r.IsDBNull(9) ? null : r.GetString(9),
                r.IsDBNull(10) ? null : r.GetString(10), r.GetString(11), r.IsDBNull(12) ? null : r.GetDateTime(12), r.IsDBNull(13) ? null : r.GetString(13)));
        return liste;
    }

    public async Task<AvancePersonnel?> AvanceAsync(long id, CancellationToken ct = default) => (await LireAvancesAsync(null, id, ct)).FirstOrDefault();

    public async Task<VersementPersonnel?> VersementAsync(long id, CancellationToken ct = default) => (await LireVersementsAsync(null, id, ct)).FirstOrDefault();

    public async Task<IReadOnlyList<CompteSansFiche>> ComptesSansFicheAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT u.id, u.nom_complet, u.identifiant, ro.nom FROM utilisateur u
            LEFT JOIN role ro ON ro.id = u.role_id
            WHERE u.actif AND NOT EXISTS (SELECT 1 FROM personnel_membre m WHERE m.utilisateur_id = u.id)
            ORDER BY lower(u.nom_complet)
            """);
        var liste = new List<CompteSansFiche>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new CompteSansFiche(r.GetInt64(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
        return liste;
    }

    public async Task<long> EnregistrerMembreAsync(MembreAEcrire m, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(m.Id is null
            ? """
              INSERT INTO personnel_membre (nom, fonction, utilisateur_id, salaire_net, plafond_avance, date_entree, actif, cree_par)
              VALUES ($2, $3, $4, $5, $6, $7, $8, $9) RETURNING id
              """
            : """
              UPDATE personnel_membre SET nom = $2, fonction = $3, utilisateur_id = $4, salaire_net = $5, plafond_avance = $6, date_entree = $7,
                     actif = $8, modifie_le = now()
              WHERE id = $1 RETURNING id
              """);
        cmd.Parameters.Add(V(m.Id, NpgsqlDbType.Bigint));
        cmd.Parameters.AddWithValue(m.Nom);
        cmd.Parameters.Add(V(m.Fonction, NpgsqlDbType.Text));
        cmd.Parameters.Add(V(m.UtilisateurId, NpgsqlDbType.Bigint));
        cmd.Parameters.AddWithValue(m.SalaireNet);
        cmd.Parameters.Add(V(m.PlafondAvance, NpgsqlDbType.Numeric));
        cmd.Parameters.Add(V(m.DateEntree, NpgsqlDbType.Date));
        cmd.Parameters.AddWithValue(m.Actif);
        cmd.Parameters.AddWithValue(utilisateurId);
        try
        {
            return await cmd.ExecuteScalarAsync(ct) as long? ?? throw new RegleMetierException("Membre du personnel introuvable.", "membre");
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw e.ConstraintName == "ux_personnel_membre_nom"
                ? new RegleMetierException($"Un membre s’appelle déjà « {m.Nom} ».", "nom")
                : new RegleMetierException("Ce compte de connexion est déjà lié à un autre membre.", "compte");
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new RegleMetierException("Compte de connexion inconnu.", "compte");
        }
    }

    /// <summary>Membre verrouillé ; refus s'il n'existe pas. Rend (actif, reste à retenir).</summary>
    private static async Task<(bool Actif, decimal NonRetenues)> VerrouillerMembreAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long membreId,
        CancellationToken ct)
    {
        await using (var verrou = new NpgsqlCommand("SELECT 1 FROM personnel_membre WHERE id = $1 FOR UPDATE", cx, tx))
        {
            verrou.Parameters.AddWithValue(membreId);
            if (await verrou.ExecuteScalarAsync(ct) is null) throw new RegleMetierException("Membre du personnel introuvable.", "membre");
        }
        await using var cmd = new NpgsqlCommand($"SELECT m.actif, {NonRetenues} FROM personnel_membre m WHERE m.id = $1", cx, tx);
        cmd.Parameters.AddWithValue(membreId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetBoolean(0), r.GetDecimal(1));
    }

    /// <summary>Sortie d'argent : bon du tiroir (avec l'ouverture du tiroir) ou dépense « salaires » du compte ; rend (tiroir, trésorerie).</summary>
    internal static async Task<(long? Tiroir, long? Tresorerie)> SortirAsync(NpgsqlConnection cx, NpgsqlTransaction tx, string source, long? sessionId,
        string? poste, long? compteId, DateOnly jour, decimal montant, string motifCode, string libelle, long utilisateurId, long? validePar,
        CancellationToken ct, string categorie = "salaires")
    {
        if (source == RegleAvancePersonnel.SourceTiroir)
        {
            var session = sessionId ?? throw new RegleMetierException("Ouvrez la caisse de ce poste pour sortir l’argent du tiroir.", "source");
            await TiroirSql.ExigerDansTiroirAsync(cx, tx, session, montant, ct);
            long evenement;
            await using (var cmd = new NpgsqlCommand("""
                INSERT INTO evenement_caisse (type, utilisateur_id, poste, session_caisse_id, montant, detail)
                VALUES ('tiroir_ouvert', $1, $2, $3, $4, $5) RETURNING id
                """, cx, tx))
            {
                cmd.Parameters.AddWithValue(utilisateurId);
                cmd.Parameters.AddWithValue(poste ?? "");
                cmd.Parameters.AddWithValue(session);
                cmd.Parameters.AddWithValue(montant);
                cmd.Parameters.AddWithValue(libelle);
                evenement = (long)(await cmd.ExecuteScalarAsync(ct))!;
            }
            var bon = await TiroirSql.InsererAsync(cx, tx, evenement, session, utilisateurId, poste ?? "", motifCode, libelle, RegleTiroir.Sortie,
                RegleTiroir.Depense, montant, categorie, libelle, null, null, null, null, null, null, null, validePar, null, null, ct);
            return (bon.Id, null);
        }
        var compte = compteId ?? throw new RegleMetierException("Choisissez le compte de trésorerie d’où sort l’argent.", "compte");
        await SoldeTresorerie.ExigerAsync(cx, tx, compte, montant, ct);
        return (null, await TresorerieAsync(cx, tx, compte, jour, "sortie", "depense", categorie, montant, libelle, utilisateurId, ct));
    }

    private static async Task<long> TresorerieAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long compteId, DateOnly jour, string sens, string nature,
        string? categorie, decimal montant, string libelle, long utilisateurId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO mouvement_tresorerie (compte_id, date_mouvement, sens, montant, nature, categorie, libelle, utilisateur_id)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8) RETURNING id
            """, cx, tx);
        cmd.Parameters.AddWithValue(compteId);
        cmd.Parameters.AddWithValue(jour);
        cmd.Parameters.AddWithValue(sens);
        cmd.Parameters.AddWithValue(montant);
        cmd.Parameters.AddWithValue(nature);
        cmd.Parameters.Add(V(categorie, NpgsqlDbType.Text));
        cmd.Parameters.AddWithValue(libelle);
        cmd.Parameters.AddWithValue(utilisateurId);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>
    /// Retour de l'argent : écriture inverse du bon du tiroir dans la caisse ouverte du poste (correction, l'attendu remonte) ou entrée sur
    /// le compte de trésorerie d'où il était sorti.
    /// </summary>
    internal static async Task<(long? Tiroir, long? Tresorerie)> RendreAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long? tiroirOrigine,
        long? tresorerieOrigine, decimal montant, string motifCode, string libelle, AnnulationPersonnel a, CancellationToken ct, string categorie = "salaires")
    {
        if (tiroirOrigine is { } bon)
        {
            var session = a.SessionId ?? throw new RegleMetierException("L’argent revient dans le tiroir : ouvrez la caisse de ce poste pour annuler.", "motif");
            await TiroirSql.VerrouillerSessionAsync(cx, tx, session, ct);
            try
            {
                var inverse = await TiroirSql.InsererAsync(cx, tx, null, session, a.UtilisateurId, a.Poste ?? "", motifCode, libelle, RegleTiroir.Entree,
                    RegleTiroir.Depense, montant, null, null, null, null, null, null, null, null, null, null, bon, a.Motif, ct);
                return (inverse.Id, null);
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw new RegleMetierException("Ce bon du tiroir est déjà corrigé.");
            }
        }
        if (tresorerieOrigine is { } origine)
        {
            long compte;
            await using (var cmd = new NpgsqlCommand("SELECT compte_id FROM mouvement_tresorerie WHERE id = $1", cx, tx))
            {
                cmd.Parameters.AddWithValue(origine);
                compte = (long)(await cmd.ExecuteScalarAsync(ct))!;
            }
            // Revue du 2026-12-17 : le retour garde la catégorie de la sortie (« salaires », « services ») pour que les totaux par catégorie (entrées moins sorties) s'annulent
            return (null, await TresorerieAsync(cx, tx, compte, a.Jour, "entree", "encaissement", categorie, montant, "Annulation : " + libelle.ToLowerInvariant(),
                a.UtilisateurId, ct));
        }
        return (null, null);
    }

    public async Task<long> AvancerAsync(AvanceAEcrire a, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var (actif, _) = await VerrouillerMembreAsync(cx, tx, a.MembreId, ct);
        if (!actif) throw new RegleMetierException("Ce membre n’est plus actif : réactivez sa fiche avant de lui verser une avance.", "membre");
        if (a.Plafond is not null)
        {
            await using var cmd = new NpgsqlCommand("""
                SELECT COALESCE(sum(montant), 0) FROM personnel_avance
                WHERE membre_id = $2 AND annulee_le IS NULL AND date_avance >= $1 AND date_avance < ($1::date + interval '1 month')
                """, cx, tx);
            cmd.Parameters.AddWithValue(RegleAvancePersonnel.Mois(a.Date));
            cmd.Parameters.AddWithValue(a.MembreId);
            RegleAvancePersonnel.VerifierPlafond((decimal)(await cmd.ExecuteScalarAsync(ct))!, a.Montant, a.Plafond);
        }
        var (tiroir, tresorerie) = await SortirAsync(cx, tx, a.Source, a.SessionId, a.Poste, a.CompteId, a.Date, a.Montant,
            CorrigerMouvementTiroir.MotifAvancePersonnel, LibelleAvance, a.UtilisateurId, a.ValidePar, ct);
        long id;
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO personnel_avance (membre_id, date_avance, montant, source, mouvement_tiroir_id, mouvement_tresorerie_id, note, utilisateur_id)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8) RETURNING id
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.MembreId);
            cmd.Parameters.AddWithValue(a.Date);
            cmd.Parameters.AddWithValue(a.Montant);
            cmd.Parameters.AddWithValue(a.Source);
            cmd.Parameters.Add(V(tiroir, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(V(tresorerie, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(V(a.Note, NpgsqlDbType.Text));
            cmd.Parameters.AddWithValue(a.UtilisateurId);
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<(long Id, VersementCalcule Calcul)> VerserAsync(VersementAEcrire v, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var (_, nonRetenues) = await VerrouillerMembreAsync(cx, tx, v.MembreId, ct);
        // Mois déjà versé (autre poste) : refus avant toute sortie d'argent (l'index unique reste le dernier rempart)
        await using (var deja = new NpgsqlCommand(
            "SELECT 1 FROM personnel_versement WHERE membre_id = $1 AND mois = $2 AND annulee_le IS NULL", cx, tx))
        {
            deja.Parameters.AddWithValue(v.MembreId);
            deja.Parameters.AddWithValue(v.Mois);
            if (await deja.ExecuteScalarAsync(ct) is not null)
                throw new RegleMetierException($"Le salaire de {v.Mois:MM/yyyy} est déjà versé : annulez ce versement pour le refaire.", "mois");
        }
        var calcul = RegleAvancePersonnel.Calculer(v.Salaire, nonRetenues);
        // Avances changées depuis l'aperçu (autre poste) : le montant à sortir n'est plus celui qui était prévu
        if (calcul.Verse > 0 && v.Source is null)
            throw new RegleMetierException("Les avances ont changé depuis l’aperçu : rechargez la fiche et choisissez d’où sort l’argent.", "source");
        long? tiroir = null, tresorerie = null;
        if (calcul.Verse > 0)
            (tiroir, tresorerie) = await SortirAsync(cx, tx, v.Source!, v.SessionId, v.Poste, v.CompteId, v.Date, calcul.Verse,
                CorrigerMouvementTiroir.MotifSalairePersonnel, LibelleSalaire, v.UtilisateurId, null, ct);
        long id;
        try
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO personnel_versement (membre_id, mois, date_versement, salaire, retenue, verse, report, source, mouvement_tiroir_id,
                    mouvement_tresorerie_id, note, utilisateur_id)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12) RETURNING id
                """, cx, tx);
            cmd.Parameters.AddWithValue(v.MembreId);
            cmd.Parameters.AddWithValue(v.Mois);
            cmd.Parameters.AddWithValue(v.Date);
            cmd.Parameters.AddWithValue(calcul.Salaire);
            cmd.Parameters.AddWithValue(calcul.Retenue);
            cmd.Parameters.AddWithValue(calcul.Verse);
            cmd.Parameters.AddWithValue(calcul.Report);
            cmd.Parameters.Add(V(calcul.Verse > 0 ? v.Source : null, NpgsqlDbType.Text));
            cmd.Parameters.Add(V(tiroir, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(V(tresorerie, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(V(v.Note, NpgsqlDbType.Text));
            cmd.Parameters.AddWithValue(v.UtilisateurId);
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new RegleMetierException($"Le salaire de {v.Mois:MM/yyyy} est déjà versé : annulez ce versement pour le refaire.", "mois");
        }
        await tx.CommitAsync(ct);
        return (id, calcul);
    }

    /// <summary>Membre de l'avance ou du versement, lu sans verrou (le membre est verrouillé ensuite, avant la ligne : même ordre partout).</summary>
    private static async Task<long> MembreDeAsync(NpgsqlConnection cx, NpgsqlTransaction tx, string table, long id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(table == "avance"
            ? "SELECT membre_id FROM personnel_avance WHERE id = $1"
            : "SELECT membre_id FROM personnel_versement WHERE id = $1", cx, tx);
        cmd.Parameters.AddWithValue(id);
        return await cmd.ExecuteScalarAsync(ct) as long? ?? throw new RegleMetierException("Opération introuvable.", "membre");
    }

    public async Task AnnulerAvanceAsync(AnnulationPersonnel a, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var membre = await MembreDeAsync(cx, tx, "avance", a.Id, ct);
        await VerrouillerMembreAsync(cx, tx, membre, ct);
        decimal montant; long? tiroir, tresorerie;
        await using (var cmd = new NpgsqlCommand(
            "SELECT montant, mouvement_tiroir_id, mouvement_tresorerie_id, annulee_le IS NOT NULL FROM personnel_avance WHERE id = $1 FOR UPDATE", cx, tx))
        {
            cmd.Parameters.AddWithValue(a.Id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            if (r.GetBoolean(3)) throw new RegleMetierException("Cette avance est déjà annulée.");
            (montant, tiroir, tresorerie) = (r.GetDecimal(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt64(2));
        }
        // Revue du 2026-12-17 : les retenues des salaires versés remboursent les avances de la plus ancienne à la plus récente (date, puis
        // saisie). Cette avance est (au moins en partie) retenue si les avances actives plus anciennes n'épuisent pas le total retenu.
        await using (var cmd = new NpgsqlCommand("""
            SELECT COALESCE((SELECT sum(v.retenue) FROM personnel_versement v WHERE v.membre_id = $1 AND v.annulee_le IS NULL), 0)
                 > COALESCE((SELECT sum(x.montant) FROM personnel_avance x, personnel_avance c
                             WHERE c.id = $2 AND x.membre_id = $1 AND x.annulee_le IS NULL
                               AND (x.date_avance, x.id) < (c.date_avance, c.id)), 0)
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(membre);
            cmd.Parameters.AddWithValue(a.Id);
            if (await cmd.ExecuteScalarAsync(ct) is true)
                throw new RegleMetierException("Cette avance est déjà retenue sur un salaire : annulez d’abord le versement de ce salaire.", "motif");
        }
        var (retourTiroir, retourTresorerie) = await RendreAsync(cx, tx, tiroir, tresorerie, montant, CorrigerMouvementTiroir.MotifAvancePersonnel,
            LibelleAvance, a, ct);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE personnel_avance SET annulee_le = now(), annulee_par = $2, motif_annulation = $3, annulation_tiroir_id = $4, annulation_tresorerie_id = $5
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

    public async Task AnnulerVersementAsync(AnnulationPersonnel a, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var membre = await MembreDeAsync(cx, tx, "versement", a.Id, ct);
        await VerrouillerMembreAsync(cx, tx, membre, ct);
        decimal verse; long? tiroir, tresorerie;
        await using (var cmd = new NpgsqlCommand("""
            SELECT v.verse, v.mouvement_tiroir_id, v.mouvement_tresorerie_id, v.annulee_le IS NOT NULL,
                   EXISTS (SELECT 1 FROM personnel_versement w WHERE w.membre_id = v.membre_id AND w.annulee_le IS NULL AND w.mois > v.mois)
            FROM personnel_versement v WHERE v.id = $1 FOR UPDATE OF v
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.Id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            if (r.GetBoolean(3)) throw new RegleMetierException("Ce versement est déjà annulé.");
            if (r.GetBoolean(4)) throw new RegleMetierException("Un salaire plus récent est versé : annulez d’abord le plus récent.", "motif");
            (verse, tiroir, tresorerie) = (r.GetDecimal(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt64(2));
        }
        var (retourTiroir, retourTresorerie) = verse > 0
            ? await RendreAsync(cx, tx, tiroir, tresorerie, verse, CorrigerMouvementTiroir.MotifSalairePersonnel, LibelleSalaire, a, ct)
            : (null, null);
        await using (var cmd = new NpgsqlCommand("""
            UPDATE personnel_versement SET annulee_le = now(), annulee_par = $2, motif_annulation = $3, annulation_tiroir_id = $4, annulation_tresorerie_id = $5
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

    /// <summary>
    /// Reste à retenir à la fin du mois $1 (mois non versé) : avances actives datées avant le mois suivant, moins les retenues des
    /// versements actifs des mois jusqu'à $1 ; les avances des mois suivants n'y entrent pas (revue du 2026-12-17).
    /// </summary>
    private const string ResteFinDeMois = """
        GREATEST(0, COALESCE((SELECT sum(a.montant) FROM personnel_avance a
                   WHERE a.membre_id = m.id AND a.annulee_le IS NULL AND a.date_avance < ($1::date + interval '1 month')), 0)
         - COALESCE((SELECT sum(x.retenue) FROM personnel_versement x
                     WHERE x.membre_id = m.id AND x.annulee_le IS NULL AND x.mois <= $1), 0))
        """;

    public async Task<EtatMensuelPersonnel> EtatMensuelAsync(DateOnly mois, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT m.nom, m.fonction, COALESCE(v.salaire, m.salaire_net), {DuMois}, COALESCE(v.retenue, 0), COALESCE(v.verse, 0),
                   COALESCE(v.report, {ResteFinDeMois}), v.id IS NOT NULL, (SELECT nom FROM pharmacie WHERE id = 1)
            FROM personnel_membre m
            LEFT JOIN personnel_versement v ON v.membre_id = m.id AND v.mois = $1 AND v.annulee_le IS NULL
            WHERE m.actif OR v.id IS NOT NULL OR {DuMois} > 0
            ORDER BY lower(m.nom)
            """);
        cmd.Parameters.AddWithValue(mois);
        var lignes = new List<LigneEtatPersonnel>();
        string? pharmacie = null;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            pharmacie ??= r.IsDBNull(8) ? null : r.GetString(8);
            lignes.Add(new LigneEtatPersonnel(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4),
                r.GetDecimal(5), r.GetDecimal(6), r.GetBoolean(7)));
        }
        if (pharmacie is null)
        {
            await r.CloseAsync();
            await using var p = db.CreateCommand("SELECT nom FROM pharmacie WHERE id = 1");
            pharmacie = await p.ExecuteScalarAsync(ct) as string;
        }
        return new EtatMensuelPersonnel(mois, pharmacie, lignes);
    }

    public async Task<RecuAvancePersonnel?> RecuAvanceAsync(long avanceId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT a.id, (SELECT nom FROM pharmacie WHERE id = 1), m.nom, m.fonction, a.date_avance, a.montant, a.source,
                   COALESCE(t.numero, c.nom, ''), a.note, {NonRetenues}, COALESCE(u.nom_complet, ''), a.annulee_le IS NOT NULL
            FROM personnel_avance a
            JOIN personnel_membre m ON m.id = a.membre_id
            LEFT JOIN mouvement_tiroir t ON t.id = a.mouvement_tiroir_id
            LEFT JOIN mouvement_tresorerie mt ON mt.id = a.mouvement_tresorerie_id
            LEFT JOIN compte_tresorerie c ON c.id = mt.compte_id
            LEFT JOIN utilisateur u ON u.id = a.utilisateur_id
            WHERE a.id = $1
            """);
        cmd.Parameters.AddWithValue(avanceId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new RecuAvancePersonnel(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
            r.GetFieldValue<DateOnly>(4), r.GetDecimal(5), r.GetString(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetDecimal(9),
            r.GetString(10), r.GetBoolean(11));
    }
}
