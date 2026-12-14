using Npgsql;

namespace Pharma.Cloud.Api.Conservation;

/// <summary>
/// Purge automatique de conservation au serveur central (scripts centraux 070 et 071, décisions du titulaire du 2026-11-30) : au démarrage
/// puis toutes les 24 heures (une heure après un échec).
///   1. Lots bruts : cloud_purger_lots_auto(), sous le verrou purge_lots_active du script 004 (fermé : rien n'est lu ni effacé).
///   2. Journaux chaînés (journal_vente, journal_audit ; journal_registre_psychotrope gardé depuis le script 073, durée légale à vérifier) :
///      cloud_purger_journaux_auto(), rappelée lot par lot
///      tant qu'un lot a été purgé, sous le verrou purge_journaux_active, en janvier seulement (10 ans depuis le script central 135, comptés jusqu'à la fin de l'année
///      civile). Chaque lot est une transaction courte ; l'ancre de chaque chaîne dit où reprendre après un arrêt ou un échec.
///   3. Tables miroir (vente, mouvement_stock… et leurs filles, script 071 ; paiements sans vente, remises automatiques et ruptures,
///      script 073 ; registre des psychotropes gardé) : cloud_purger_miroir_auto(), même principe, sous le verrou
///      purge_miroir_active, en janvier seulement ; le curseur de chaque table dit où reprendre.
///   4. Après une purge des journaux terminée qui a retiré des lignes : REINDEX CONCURRENTLY des index BRIN des trois journaux (hors
///      transaction, la synchro n'est pas bloquée ; droit MAINTAIN accordé par le script 071).
/// Un seul à la fois (verrous consultatifs dans la base). Jamais bloquant : une erreur est journalisée et l'essai reprend une heure après ;
/// le démarrage de l'API n'attend jamais la purge. Chaque purge est inscrite au journal de sécurité par la base.
/// </summary>
public sealed class PurgeConservation(NpgsqlDataSource db, ILogger<PurgeConservation> journal) : BackgroundService
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromHours(24);
    public static readonly TimeSpan NouvelEssai = TimeSpan.FromHours(1);

    /// <summary>Lignes purgées au plus par lot (une transaction) ; mesure du 2026-11-30 : docs/conception-synchronisation.md § 14.2.</summary>
    public const int TailleLot = 50_000;

    /// <summary>Fiches (lignes de la table mère) purgées au plus par lot de tables miroir, avec leurs filles ; mesure : docs/conception-synchronisation.md § 14.2 ter.</summary>
    public const int TailleLotMiroir = 5_000;

    /// <summary>Garde-fou : lots au plus par passage (la suite reprend au passage suivant).</summary>
    public const int LotsMaxParPassage = 10_000;

    /// <summary>Index BRIN des journaux (script 070), reconstruits après la purge annuelle.</summary>
    public static readonly string[] IndexBrinJournaux =
        ["ix_journal_vente_conservation", "ix_journal_registre_psychotrope_conservation", "ix_journal_audit_conservation"];

    /// <summary>Délai avant le prochain passage : 24 h après un passage réussi, 1 h après un échec.</summary>
    public static TimeSpan ProchainDelai(bool reussi) => reussi ? Intervalle : NouvelEssai;

    /// <summary>Lots bruts : statut (ferme, deja_en_cours, partiel, ok), officines concernées, lots effacés.</summary>
    public sealed record ResultatLots(string Statut, int Officines, long LotsEffaces);

    /// <summary>Journaux : dernier statut (ferme, hors_periode, deja_en_cours, partiel, termine ; lot si le garde-fou a arrêté), lots, lignes.</summary>
    public sealed record ResultatJournaux(string Statut, int Lots, long Lignes);

    /// <summary>Tables miroir : dernier statut (mêmes valeurs que les journaux), lots, fiches purgées, lignes purgées avec leurs filles.</summary>
    public sealed record ResultatMiroir(string Statut, int Lots, long Fiches, long Lignes);

    /// <summary>Un passage : lots bruts, journaux, tables miroir ; index BRIN reconstruits ou non.</summary>
    public sealed record Resultat(ResultatLots Lots, ResultatJournaux Journaux, ResultatMiroir Miroir, bool IndexReconstruits);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();   // le démarrage de l'hôte n'attend pas la purge
        while (!stoppingToken.IsCancellationRequested)
        {
            var reussi = await ExecuterAsync(db, journal, stoppingToken) is not null;
            await Task.Delay(ProchainDelai(reussi), stoppingToken);
        }
    }

    /// <summary>Un passage (lots bruts, journaux, tables miroir) ; null si l'une des étapes a échoué (journalisé, jamais levé sauf annulation).</summary>
    public static async Task<Resultat?> ExecuterAsync(NpgsqlDataSource db, ILogger journal, CancellationToken ct, int tailleLot = TailleLot,
        int tailleLotMiroir = TailleLotMiroir)
    {
        ResultatLots? lots = null;
        try
        {
            lots = await PurgerLotsAsync(db, ct);
            journal.LogInformation("Conservation : lots bruts {Statut}, {Lots} lot(s) effacé(s) pour {Officines} officine(s)",
                lots.Statut, lots.LotsEffaces, lots.Officines);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            journal.LogWarning("Conservation : purge des lots bruts impossible ({Type} {Code}), nouvel essai dans {Heures} h",
                e.GetType().Name, (e as PostgresException)?.SqlState, (int)NouvelEssai.TotalHours);
        }
        ResultatJournaux? journaux = null;
        try
        {
            journaux = await PurgerJournauxAsync(db, "cloud_purger_journaux_auto", tailleLot, ct);
            journal.LogInformation("Conservation : journaux {Statut}, {Lignes} ligne(s) purgée(s) en {Lots} lot(s)",
                journaux.Statut, journaux.Lignes, journaux.Lots);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            journal.LogWarning("Conservation : purge des journaux impossible ({Type} {Code}), nouvel essai dans {Heures} h",
                e.GetType().Name, (e as PostgresException)?.SqlState, (int)NouvelEssai.TotalHours);
        }
        ResultatMiroir? miroir = null;
        try
        {
            miroir = await PurgerMiroirAsync(db, "cloud_purger_miroir_auto", tailleLotMiroir, ct);
            journal.LogInformation("Conservation : tables miroir {Statut}, {Fiches} fiche(s) et {Lignes} ligne(s) purgée(s) en {Lots} lot(s)",
                miroir.Statut, miroir.Fiches, miroir.Lignes, miroir.Lots);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            journal.LogWarning("Conservation : purge des tables miroir impossible ({Type} {Code}), nouvel essai dans {Heures} h",
                e.GetType().Name, (e as PostgresException)?.SqlState, (int)NouvelEssai.TotalHours);
        }
        var reindex = false;
        if (journaux is { Statut: "termine", Lignes: > 0 })
        {
            try
            {
                await ReconstruireIndexBrinAsync(db, ct);
                reindex = true;
                journal.LogInformation("Conservation : index BRIN des journaux reconstruits (REINDEX CONCURRENTLY)");
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Sans gravité : les index restent justes, seulement moins sélectifs ; nouvel essai à la prochaine purge
                journal.LogWarning("Conservation : reconstruction des index BRIN impossible ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
            }
        }
        return lots is null || journaux is null || miroir is null ? null : new Resultat(lots, journaux, miroir, reindex);
    }

    /// <summary>Lots bruts : un appel de cloud_purger_lots_auto().</summary>
    public static async Task<ResultatLots> PurgerLotsAsync(NpgsqlDataSource db, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, officines, lots_effaces FROM cloud_purger_lots_auto()");
        cmd.CommandTimeout = 600;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new InvalidOperationException("cloud_purger_lots_auto() sans résultat.");
        return new ResultatLots(r.GetString(0), r.GetInt32(1), r.GetInt64(2));
    }

    /// <summary>Lot purgé (une ligne rendue par la base) : officine, journal, chaîne, lignes, période, chaîne terminée.</summary>
    public sealed record LotPurge(Guid Officine, string Journal, string Chaine, long Lignes, DateTime? Du, DateTime? Au, bool Termine);

    /// <summary>
    /// Journaux : appelle <paramref name="fonction"/> (cloud_purger_journaux_auto pour le service, cloud_purger_journaux_lot pour la console)
    /// lot par lot tant que le statut est « lot » ; chaque lot purgé est passé à <paramref name="surLot"/>.
    /// </summary>
    public static async Task<ResultatJournaux> PurgerJournauxAsync(NpgsqlDataSource db, string fonction, int tailleLot, CancellationToken ct,
        Action<LotPurge>? surLot = null)
    {
        if (fonction is not ("cloud_purger_journaux_auto" or "cloud_purger_journaux_lot"))
            throw new ArgumentException("Fonction de purge inconnue.", nameof(fonction));
        var statut = "termine";
        var nbLots = 0;
        long lignes = 0;
        while (nbLots < LotsMaxParPassage)
        {
            ct.ThrowIfCancellationRequested();
            await using var cmd = db.CreateCommand($"SELECT statut, officine_id, journal, cle_chaine, lignes, du, au, termine FROM {fonction}($1)");
            cmd.Parameters.AddWithValue(tailleLot);
            cmd.CommandTimeout = 600;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new InvalidOperationException($"{fonction} sans résultat.");
            statut = r.GetString(0);
            if (statut != "lot") break;
            var lot = new LotPurge(r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetInt64(4),
                r.IsDBNull(5) ? null : r.GetDateTime(5), r.IsDBNull(6) ? null : r.GetDateTime(6), r.GetBoolean(7));
            nbLots++;
            lignes += lot.Lignes;
            surLot?.Invoke(lot);
        }
        return new ResultatJournaux(statut, nbLots, lignes);
    }

    /// <summary>Lot de tables miroir (une ligne rendue par la base) : officine, table mère, fiches, lignes avec les filles, période, passe terminée.</summary>
    public sealed record LotMiroir(Guid Officine, string Table, long Fiches, long Lignes, DateTime? Du, DateTime? Au, bool Termine);

    /// <summary>
    /// Tables miroir : appelle <paramref name="fonction"/> (cloud_purger_miroir_auto pour le service, cloud_purger_miroir_lot pour la console)
    /// lot par lot tant que le statut est « lot » ; chaque lot qui a purgé quelque chose est passé à <paramref name="surLot"/>.
    /// </summary>
    public static async Task<ResultatMiroir> PurgerMiroirAsync(NpgsqlDataSource db, string fonction, int tailleLot, CancellationToken ct,
        Action<LotMiroir>? surLot = null)
    {
        if (fonction is not ("cloud_purger_miroir_auto" or "cloud_purger_miroir_lot"))
            throw new ArgumentException("Fonction de purge inconnue.", nameof(fonction));
        var statut = "termine";
        var nbLots = 0;
        long fiches = 0, lignes = 0;
        while (nbLots < LotsMaxParPassage)
        {
            ct.ThrowIfCancellationRequested();
            await using var cmd = db.CreateCommand($"SELECT statut, officine_id, nom_table, meres, lignes, du, au, termine FROM {fonction}($1)");
            cmd.Parameters.AddWithValue(tailleLot);
            cmd.CommandTimeout = 600;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new InvalidOperationException($"{fonction} sans résultat.");
            statut = r.GetString(0);
            if (statut != "lot") break;
            nbLots++;
            var lot = new LotMiroir(r.GetGuid(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                r.IsDBNull(5) ? null : r.GetDateTime(5), r.IsDBNull(6) ? null : r.GetDateTime(6), r.GetBoolean(7));
            fiches += lot.Fiches;
            lignes += lot.Lignes;
            if (lot.Fiches > 0) surLot?.Invoke(lot);
        }
        return new ResultatMiroir(statut, nbLots, fiches, lignes);
    }

    /// <summary>
    /// REINDEX CONCURRENTLY des index BRIN des trois journaux (une instruction par index, hors transaction : ni la synchro ni les écrans ne
    /// sont bloqués). Après une purge, les plages de pages libérées puis réutilisées gardent des résumés trop larges : la reconstruction
    /// les resserre. Durée : une lecture complète de chaque journal.
    /// </summary>
    public static async Task ReconstruireIndexBrinAsync(NpgsqlDataSource db, CancellationToken ct)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await ReconstruireIndexBrinAsync(cx, ct);
    }

    /// <summary>Même reconstruction sur une connexion ouverte (hors transaction).</summary>
    public static async Task ReconstruireIndexBrinAsync(NpgsqlConnection cx, CancellationToken ct)
    {
        foreach (var index in IndexBrinJournaux)
        {
            await using var cmd = new NpgsqlCommand($"REINDEX INDEX CONCURRENTLY public.{index}", cx) { CommandTimeout = 0 };
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }
}
