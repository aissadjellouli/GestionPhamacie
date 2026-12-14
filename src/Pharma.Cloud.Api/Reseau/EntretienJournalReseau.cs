using Npgsql;

namespace Pharma.Cloud.Api.Reseau;

/// <summary>
/// Entretien quotidien du journal des consultations du réseau d'officines (script central 069, décisions du titulaire du 2026-11-30) :
/// appelle cloud_reseau_journal_entretenir() au démarrage puis toutes les 24 heures (une heure après un échec). La base crée les
/// partitions des 7 prochains jours, range la partition par défaut, résume les jours terminés, supprime le détail de plus de 92 jours et
/// les résumés des années civiles terminées depuis plus de 6 ans (chaque purge notée au journal de sécurité). Script central 133 (lot « export »,
/// 2026-12-13) : le même passage supprime les pages vues du stock du groupe (reseau_groupe_stock_vue) de plus de 92 jours. Jamais bloquant : une erreur
/// (base injoignable, script 069 absent) est journalisée et l'essai reprend plus tard ; le démarrage de l'API n'attend jamais l'entretien.
/// </summary>
public sealed class EntretienJournalReseau(NpgsqlDataSource db, ILogger<EntretienJournalReseau> journal) : BackgroundService
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromHours(24);
    public static readonly TimeSpan NouvelEssai = TimeSpan.FromHours(1);

    /// <summary>Délai avant le prochain entretien : 24 h après un entretien réussi, 1 h après un échec.</summary>
    public static TimeSpan ProchainDelai(bool reussi) => reussi ? Intervalle : NouvelEssai;

    /// <summary>Résultat d'un entretien (colonnes de cloud_reseau_journal_entretenir).</summary>
    public sealed record Resultat(string Statut, int PartitionsCreees, int JoursResumes, int PartitionsSupprimees, long ResumesSupprimes, long LignesRangees);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();   // le démarrage de l'hôte n'attend pas l'entretien
        while (!stoppingToken.IsCancellationRequested)
        {
            var reussi = await ExecuterAsync(db, journal, stoppingToken) is not null;
            await PurgerPagesVuesStockAsync(db, journal, stoppingToken);
            await Task.Delay(ProchainDelai(reussi), stoppingToken);
        }
    }

    /// <summary>
    /// Script central 133 : pages vues du stock du groupe de plus de 92 jours supprimées (cloud_reseau_groupe_stock_vue_purger) ; nombre supprimé,
    /// null en cas d'échec (journalisé, jamais levé sauf annulation ; script 133 absent compris : le prochain passage réessaie).
    /// </summary>
    public static async Task<long?> PurgerPagesVuesStockAsync(NpgsqlDataSource db, ILogger journal, CancellationToken ct)
    {
        try
        {
            await using var cmd = db.CreateCommand("SELECT cloud_reseau_groupe_stock_vue_purger()");
            cmd.CommandTimeout = 600;
            var n = await cmd.ExecuteScalarAsync(ct) is long l ? l : 0L;
            if (n > 0) journal.LogInformation("Pages vues du stock du groupe : {Nombre} ligne(s) de plus de 92 jours supprimée(s)", n);
            return n;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            journal.LogWarning("Pages vues du stock du groupe : purge impossible ({Type} {Code}), nouvel essai au prochain passage", e.GetType().Name, (e as PostgresException)?.SqlState);
            return null;
        }
    }

    /// <summary>Un entretien ; null en cas d'échec (journalisé, jamais levé sauf annulation).</summary>
    public static async Task<Resultat?> ExecuterAsync(NpgsqlDataSource db, ILogger journal, CancellationToken ct)
    {
        try
        {
            await using var cmd = db.CreateCommand(
                "SELECT statut, partitions_creees, jours_resumes, partitions_supprimees, resumes_supprimes, lignes_rangees FROM cloud_reseau_journal_entretenir()");
            cmd.CommandTimeout = 600;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            var resultat = new Resultat(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt64(4), r.GetInt64(5));
            journal.LogInformation(
                "Journal des consultations du réseau : entretien {Statut}, {Creees} partition(s) créée(s), {Resumes} jour(s) résumé(s), {Supprimees} jour(s) de détail supprimé(s), {ResumesSupprimes} ligne(s) de résumé supprimée(s), {Rangees} ligne(s) rangée(s)",
                resultat.Statut, resultat.PartitionsCreees, resultat.JoursResumes, resultat.PartitionsSupprimees, resultat.ResumesSupprimes, resultat.LignesRangees);
            return resultat;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            journal.LogWarning("Journal des consultations du réseau : entretien impossible ({Type} {Code}), nouvel essai dans {Heures} h",
                e.GetType().Name, (e as PostgresException)?.SqlState, (int)NouvelEssai.TotalHours);
            return null;
        }
    }
}
