using System.Diagnostics;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Sauvegardes;
using Pharma.Infrastructure.Lecture;

namespace Pharma.Infrastructure.Sauvegardes;

public sealed class SauvegardesSql(NpgsqlDataSource db) : ISauvegardesDepot
{
    public async Task<ReglagesSauvegarde> ReglagesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT actif, dossier, heure, conservation, derniere_execution, retention_ged_jours, nettoyage_ged_annees,
                   alerte_sans_disque_jours, suivi_disque_depuis, derniere_alerte_sans_disque
            FROM parametre_sauvegarde WHERE id = 1
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct))
            throw new InvalidOperationException("Réglages des sauvegardes absents : exécutez database/migration/officine/014_sauvegardes.sql.");
        return new ReglagesSauvegarde(r.GetBoolean(0), r.IsDBNull(1) ? null : r.GetString(1), TimeOnly.FromTimeSpan(r.GetTimeSpan(2)),
            r.GetInt32(3), r.IsDBNull(4) ? null : r.GetFieldValue<DateOnly>(4), r.IsDBNull(5) ? null : r.GetInt32(5), r.IsDBNull(6) ? null : r.GetInt32(6),
            r.GetInt32(7), r.GetDateTime(8), r.IsDBNull(9) ? null : r.GetDateTime(9));
    }

    public async Task EnregistrerReglagesAsync(bool actif, string? dossier, TimeOnly heure, int conservation, int? retentionGedJours, int? nettoyageGedAnnees,
        int alerteSansDisqueJours, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE parametre_sauvegarde SET actif = $1, dossier = $2, heure = $3, conservation = $4, retention_ged_jours = $5, nettoyage_ged_annees = $6,
                alerte_sans_disque_jours = $7
            WHERE id = 1
            """);
        cmd.Parameters.AddWithValue(actif);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)dossier ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(heure.ToTimeSpan());
        cmd.Parameters.AddWithValue(conservation);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)retentionGedJours ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)nettoyageGedAnnees ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.AddWithValue(alerteSansDisqueJours);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<DateTime?> DerniereReussieAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT max(coalesce(fin, debut)) FROM journal_sauvegarde WHERE statut = 'reussie'");
        return await cmd.ExecuteScalarAsync(ct) is DateTime d ? d : null;
    }

    public async Task NoterAlerteSansDisqueAsync(DateTime utc, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE parametre_sauvegarde SET derniere_alerte_sans_disque = $1 WHERE id = 1");
        cmd.Parameters.AddWithValue(utc);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task NoterExecutionAsync(DateOnly jour, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE parametre_sauvegarde SET derniere_execution = $1 WHERE id = 1");
        cmd.Parameters.AddWithValue(jour);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<long> JournaliserAsync(NouvelleEntreeSauvegarde e, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO journal_sauvegarde (debut, fin, statut, declenchement, fichier, taille_octets, message, utilisateur_id)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8) RETURNING id
            """);
        cmd.Parameters.AddWithValue(e.Debut);
        cmd.Parameters.AddWithValue(e.Fin);
        cmd.Parameters.AddWithValue(e.Statut);
        cmd.Parameters.AddWithValue(e.Declenchement);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.Fichier ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.TailleOctets ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.Message ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.UtilisateurId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<Pharma.Application.Commun.Page<EntreeSauvegarde>> JournalPageAsync(FiltreJournalSauvegarde filtre, Pharma.Application.Commun.DemandePage page,
        CancellationToken ct = default)
    {
        // Une seule requête : le total des lignes qui répondent aux filtres vient de count(*) OVER ()
        await using var cmd = db.CreateCommand($"""
            SELECT j.id, j.debut, j.fin, j.statut, j.declenchement, j.fichier, j.taille_octets, j.message, u.nom_complet, {PaginationSql.Total}
            FROM journal_sauvegarde j LEFT JOIN utilisateur u ON u.id = j.utilisateur_id
            WHERE ($1::text IS NULL OR j.statut = $1) AND ($2::date IS NULL OR j.debut >= $2::date) AND ($3::date IS NULL OR j.debut < $3::date + 1)
            ORDER BY j.debut DESC, j.id DESC {PaginationSql.Limite(4)}
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Statut ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Du ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Au ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        PaginationSql.Parametres(cmd, page);
        return await PaginationSql.LireAsync(cmd, page, 9, r => new EntreeSauvegarde(r.GetInt64(0), r.GetDateTime(1), r.IsDBNull(2) ? null : r.GetDateTime(2),
            r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetInt64(6), r.IsDBNull(7) ? null : r.GetString(7),
            r.IsDBNull(8) ? null : r.GetString(8)), ct);
    }

    public async Task<IReadOnlyList<EntreeSauvegarde>> JournalAsync(int limite, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT j.id, j.debut, j.fin, j.statut, j.declenchement, j.fichier, j.taille_octets, j.message, u.nom_complet
            FROM journal_sauvegarde j LEFT JOIN utilisateur u ON u.id = j.utilisateur_id
            ORDER BY j.debut DESC LIMIT $1
            """);
        cmd.Parameters.AddWithValue(limite);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<EntreeSauvegarde>();
        while (await r.ReadAsync(ct))
            liste.Add(new EntreeSauvegarde(r.GetInt64(0), r.GetDateTime(1), r.IsDBNull(2) ? null : r.GetDateTime(2), r.GetString(3), r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetInt64(6), r.IsDBNull(7) ? null : r.GetString(7),
                r.IsDBNull(8) ? null : r.GetString(8)));
        return liste;
    }
}

/// <summary>
/// Export par pg_dump (format personnalisé, compressé, restaurable avec pg_restore).
/// pg_dump est cherché dans le réglage Sauvegardes:PgDump, sinon dans C:\Program Files\PostgreSQL\*\bin (version la plus récente) ;
/// hors Windows, dans /usr/lib/postgresql/*/bin puis le PATH (OutilsPostgres).
/// </summary>
public sealed class StockagePgDump(string chaineConnexion, string? cheminPgDump) : IStockageSauvegarde
{
    public bool DisqueDisponible(string dossier)
    {
        var racine = Path.GetPathRoot(dossier);
        if (string.IsNullOrEmpty(racine)) return false;
        // Jamais le réseau (partage UNC ou lecteur réseau), même si un tel dossier était déjà réglé avant ce contrôle
        if (Pharma.Application.Sauvegardes.DossierSauvegarde.EstReseau(dossier)) return false;
        try
        {
            if (!new DriveInfo(racine).IsReady) return false;
            Directory.CreateDirectory(dossier);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    public async Task<long> ExporterBaseAsync(string fichier, CancellationToken ct = default)
    {
        var c = new NpgsqlConnectionStringBuilder(chaineConnexion);
        var pgDump = TrouverPgDump();
        var temporaire = fichier + ".partiel";
        var info = new ProcessStartInfo(pgDump)
        {
            UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true
        };
        // Les enveloppes d'ordonnances Qarib reçues (script 212) ne sont JAMAIS sauvegardées (décision Q13 du plan) : la structure l'est, pas les données
        foreach (var a in new[] { "--format=custom", "--exclude-table-data=public.patient_ordonnance_locale", "--no-password", $"--host={c.Host}", $"--port={c.Port}",
                                  $"--username={c.Username}", $"--file={temporaire}", c.Database! })
            info.ArgumentList.Add(a);
        info.Environment["PGPASSWORD"] = c.Password ?? "";   // jamais sur la ligne de commande
        info.Environment["PGAPPNAME"] = Pharma.Application.SecuriteBase.JetonsConnexion.Commun.Nom(Pharma.Application.SecuriteBase.NomsApplicationBase.Sauvegarde);   // jeton à usage unique reconnu par la sonde (revue du 2026-12-16)

        using var p = Process.Start(info) ?? throw new InvalidOperationException("pg_dump n'a pas pu démarrer.");
        var erreurs = p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0)
        {
            TryDelete(temporaire);
            throw new InvalidOperationException($"pg_dump a échoué (code {p.ExitCode}) : {(await erreurs).Trim()}");
        }
        File.Move(temporaire, fichier, overwrite: true);   // le fichier n'apparaît qu'une fois complet
        return new FileInfo(fichier).Length;
    }

    /// <summary>
    /// Chiffrement des sauvegardes (script 251) : pg_dump dans le dossier temporaire du SERVEUR (jamais sur le disque externe, où un fichier
    /// en clair effacé resterait récupérable), chiffré vers la destination (« .partiel » renommé à la fin), temporaire supprimé dans tous les cas.
    /// </summary>
    public async Task<long> ExporterBaseChiffreeAsync(string fichier, byte[] clePublique, CancellationToken ct = default)
    {
        var clair = Path.Combine(Path.GetTempPath(), $"tracodex-sauvegarde-{Guid.NewGuid():N}.dump");
        try
        {
            await ExporterBaseAsync(clair, ct);
            return await Task.Run(() => ChiffrementSauvegarde.ChiffrerFichier(clair, fichier, clePublique), ct);
        }
        finally { TryDelete(clair); }
    }

    public IReadOnlyList<string> Sauvegardes(string dossier) =>
        Directory.Exists(dossier)
            // Plus récentes d'abord par date d'écriture, puis par nom (revue : un nom tiré d'une horloge en arrière ne fait plus foi)
            // Sauvegardes en clair (.dump) et chiffrées (.dump.pochif, script 251) : les anciennes en clair expirent normalement
            ? new DirectoryInfo(dossier).GetFiles("pharmacie_*.dump").Concat(new DirectoryInfo(dossier).GetFiles("pharmacie_*.dump" + ChiffrementSauvegarde.Extension))
                .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name)
                .Select(f => f.FullName).ToList()
            : [];

    public void Supprimer(string fichier) => File.Delete(fichier);

    public void Copier(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporaire = destination + ".partiel";
        File.Copy(source, temporaire, overwrite: true);
        File.Move(temporaire, destination, overwrite: true);   // la copie n'apparaît qu'une fois complète
    }

    public int CopierDocuments(string source, string destination, string exclure)
    {
        if (!Directory.Exists(source)) return 0;
        var copies = 0;
        foreach (var f in Documents(source, exclure))
        {
            var cible = Path.Combine(destination, Path.GetRelativePath(source, f));
            var info = new FileInfo(f);
            if (File.Exists(cible) && new FileInfo(cible) is { } c && c.Length == info.Length && c.LastWriteTimeUtc >= info.LastWriteTimeUtc) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
            try { File.Copy(f, cible, overwrite: true); File.SetLastWriteTimeUtc(cible, info.LastWriteTimeUtc); copies++; }
            catch (IOException) { /* fichier en cours d'écriture : copié à la prochaine sauvegarde */ }
        }
        return copies;
    }

    /// <summary>Documents chiffrés un par un (« nom.pochif ») ; un document déjà chiffré et aussi récent sur le disque n'est pas recopié.</summary>
    public int CopierDocumentsChiffres(string source, string destination, string exclure, byte[] clePublique)
    {
        if (!Directory.Exists(source)) return 0;
        var copies = 0;
        foreach (var f in Documents(source, exclure))
        {
            var cible = Path.Combine(destination, Path.GetRelativePath(source, f)) + ChiffrementSauvegarde.Extension;
            var info = new FileInfo(f);
            if (File.Exists(cible) && new FileInfo(cible).LastWriteTimeUtc >= info.LastWriteTimeUtc) continue;
            try
            {
                ChiffrementSauvegarde.ChiffrerFichier(f, cible, clePublique);
                File.SetLastWriteTimeUtc(cible, info.LastWriteTimeUtc);
                copies++;
            }
            catch (IOException) { /* fichier en cours d'écriture : copié à la prochaine sauvegarde */ }
        }
        return copies;
    }

    /// <summary>
    /// Restauration de la GED avec la clé ouverte : document chiffré déchiffré ENTIER et contrôlé avant de remplacer quoi que ce soit ;
    /// rien n'est supprimé, un document plus récent au serveur est gardé. Sans clé et copie chiffrée : refus avant toute copie.
    /// </summary>
    public int RestaurerDocuments(string source, string destination, System.Security.Cryptography.RSA? cle)
    {
        if (cle is null) return RestaurerDocuments(source, destination);
        if (!Directory.Exists(source)) return 0;
        var (copies, refuses) = (0, new List<string>());
        foreach (var f in Documents(source, exclure: TypesGedSauvegardes))
        {
            var chiffre = ChiffrementSauvegarde.EstChiffre(f);
            var cible = Path.Combine(destination, Path.GetRelativePath(source, chiffre ? ChiffrementSauvegarde.NomEnClair(f) : f));
            var info = new FileInfo(f);
            if (File.Exists(cible) && new FileInfo(cible).LastWriteTimeUtc >= info.LastWriteTimeUtc) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
            try
            {
                var temporaire = cible + ".restaure";
                if (chiffre) ChiffrementSauvegarde.DechiffrerFichier(f, temporaire, cle);
                else File.Copy(f, temporaire, overwrite: true);
                File.SetLastWriteTimeUtc(temporaire, info.LastWriteTimeUtc);
                File.Move(temporaire, cible, overwrite: true);
                copies++;
            }
            catch (IOException) { /* document ouvert au serveur : gardé tel quel */ }
            catch (Pharma.Domain.Commun.RegleMetierException) { refuses.Add(Path.GetRelativePath(source, f)); }   // altéré : jamais recopié
        }
        if (refuses.Count > 0)
            throw new Pharma.Domain.Commun.RegleMetierException($"{copies} document(s) recopié(s) ; {refuses.Count} document(s) chiffré(s) altéré(s) ou d’une autre clé, NON recopié(s) : "
                + string.Join(", ", refuses.Take(5)) + (refuses.Count > 5 ? "…" : "") + ".");
        return copies;
    }

    public int RestaurerDocuments(string source, string destination)
    {
        if (!Directory.Exists(source)) return 0;
        if (Documents(source, exclure: TypesGedSauvegardes).Any(ChiffrementSauvegarde.EstChiffre))
            throw new Pharma.Domain.Commun.RegleMetierException("La copie de la GED est chiffrée : indiquez le fichier de clé de restauration et le mot de passe ou le code de secours.");
        var copies = 0;
        foreach (var f in Documents(source, exclure: TypesGedSauvegardes))
        {
            var cible = Path.Combine(destination, Path.GetRelativePath(source, f));
            var info = new FileInfo(f);
            // Document présent au serveur et aussi récent (ou plus) : gardé tel quel
            if (File.Exists(cible) && new FileInfo(cible).LastWriteTimeUtc >= info.LastWriteTimeUtc) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
            try
            {
                var temporaire = cible + ".partiel";
                File.Copy(f, temporaire, overwrite: true);
                File.SetLastWriteTimeUtc(temporaire, info.LastWriteTimeUtc);
                File.Move(temporaire, cible, overwrite: true);
                copies++;
            }
            catch (IOException) { /* document ouvert au serveur : gardé tel quel */ }
        }
        return copies;
    }

    // Copie des sauvegardes de la base dans la GED : jamais recopiée depuis le disque externe (les sauvegardes y sont déjà)
    private const string TypesGedSauvegardes = Application.Ged.TypesGed.Sauvegardes;

    public int SupprimerDocumentsAvant(string dossier, DateTime limite, string exclure)
    {
        if (!Directory.Exists(dossier)) return 0;
        var supprimes = 0;
        foreach (var f in Documents(dossier, exclure))
            if (File.GetLastWriteTime(f) < limite)
                try { File.Delete(f); supprimes++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return supprimes;
    }

    /// <summary>Fichiers du dossier et de ses sous-dossiers, sauf le sous-dossier exclu et les fichiers temporaires (.partiel).</summary>
    private static IEnumerable<string> Documents(string dossier, string exclure)
    {
        var exclu = Path.Combine(dossier, exclure) + Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(dossier, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Where(f => !f.StartsWith(exclu, StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".partiel", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>Copies de sécurité faites avant une restauration : jamais supprimées automatiquement (seul moyen de revenir en arrière).</summary>
    public const string PrefixeAvantRestauration = "pharmacie_avant_restauration_";

    public int SupprimerAvant(string dossier, DateTime limite)
    {
        var supprimes = 0;
        foreach (var f in Sauvegardes(dossier))
            if (File.GetLastWriteTime(f) < limite && !Path.GetFileName(f).StartsWith(PrefixeAvantRestauration, StringComparison.OrdinalIgnoreCase))
                try { File.Delete(f); supprimes++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return supprimes;
    }

    private string TrouverPgDump()
    {
        if (!string.IsNullOrWhiteSpace(cheminPgDump))
            return File.Exists(cheminPgDump) ? cheminPgDump : throw new InvalidOperationException($"pg_dump introuvable : {cheminPgDump}");
        return OutilsPostgres.Trouver("pg_dump", null) ?? throw new InvalidOperationException("pg_dump introuvable : renseignez Sauvegardes:PgDump dans appsettings.json.");
    }

    private static void TryDelete(string f)
    {
        try { File.Delete(f); } catch (IOException) { }
    }
}
