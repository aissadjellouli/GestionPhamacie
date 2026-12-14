using Npgsql;

namespace Pharma.Cloud.Api.Conservation;

/// <summary>
/// Commandes d'administration de la conservation au central (scripts centraux 070 et 071), connexion du propriétaire :
///   --purge-journaux activer|desactiver   ouvre ou ferme le verrou des journaux chaînés (fermé par défaut ; noté au journal de sécurité) ;
///   --purger-journaux [--simulation]      purge maintenant, lot par lot (verrou ouvert exigé, à tout moment de l'année), puis reconstruit
///                                         les index BRIN des journaux si des lignes ont été purgées ; avec --simulation, compte seulement ;
///   --purge-miroir activer|desactiver     ouvre ou ferme le verrou des tables miroir (fermé par défaut ; noté au journal de sécurité) ;
///   --purger-miroir [--simulation]        purge les tables miroir maintenant, lot par lot (verrou ouvert exigé) ; avec --simulation,
///                                         compte seulement (rien n'est supprimé ni écrit).
/// La purge automatique (service PurgeConservation de l'API centrale) ne tourne qu'en janvier ; ces commandes servent à l'ouverture des
/// verrous, à la simulation et à une purge décidée à la main. --purger-lots (lots bruts, ConsoleAdministration) passe par
/// <see cref="PurgerLotsAsync"/> : même verrou consultatif que le service.
/// </summary>
public static class ConservationAdministration
{
    public static readonly string[] Commandes = ["--purge-journaux", "--purger-journaux", "--purge-miroir", "--purger-miroir"];

    /// <summary>Verrou consultatif des lots bruts, pris par cloud_purger_lots_auto() (script 070) et par la console.</summary>
    public const string VerrouLots = "cloud_lots_conservation";

    public static bool Concerne(string commande) => Commandes.Contains(commande);

    public static async Task<int> ExecuterAsync(NpgsqlDataSource db, string[] args, TextWriter sortie, CancellationToken ct = default)
    {
        switch (args[0])
        {
            case "--purge-journaux":
                {
                    var active = Interrupteur(args, "--purge-journaux");
                    await using var cmd = db.CreateCommand("SELECT cloud_regler_purge_journaux($1)");
                    cmd.Parameters.AddWithValue(active);
                    await cmd.ExecuteNonQueryAsync(ct);
                    sortie.WriteLine(active
                        ? "Purge de conservation des journaux OUVERTE (10 ans civils) : le service de l'API centrale purge chaque année en janvier ; --purger-journaux purge maintenant."
                        : "Purge de conservation des journaux fermée : rien n'est purgé.");
                    return 0;
                }
            case "--purger-journaux":
                {
                    if (args.Contains("--simulation"))
                    {
                        await using var cmd = db.CreateCommand(
                            "SELECT officine_id, journal, cle_chaine, lignes, du, au, gardees FROM cloud_purger_journaux_simulation()");
                        cmd.CommandTimeout = 0;
                        await using var r = await cmd.ExecuteReaderAsync(ct);
                        long total = 0, gardees = 0;
                        while (await r.ReadAsync(ct))
                        {
                            total += r.GetInt64(3);
                            gardees += r.GetInt64(6);
                            var chaine = r.GetString(2).Length == 0 ? "" : $" (chaîne {r.GetString(2)})";
                            var periode = r.IsDBNull(4) ? "" : $" du {r.GetDateTime(4):yyyy-MM-dd} au {r.GetDateTime(5):yyyy-MM-dd}";
                            var garde = r.GetInt64(6) > 0 ? $" ; {r.GetInt64(6)} ligne(s) datée(s) avant la limite GARDÉE(S) (chaîne non vérifiée, restauration ou rang manquant)" : "";
                            sortie.WriteLine($"{r.GetGuid(0)}  {r.GetString(1)}{chaine} : {r.GetInt64(3)} ligne(s){periode}{garde}");
                        }
                        sortie.WriteLine($"SIMULATION : {total} ligne(s) seraient purgées, {gardees} gardée(s) ; rien n'a été supprimé.");
                        return 0;
                    }
                    var resultat = await PurgeConservation.PurgerJournauxAsync(db, "cloud_purger_journaux_lot", PurgeConservation.TailleLot, ct,
                        lot => sortie.WriteLine($"{lot.Officine}  {lot.Journal}{(lot.Chaine.Length == 0 ? "" : $" (chaîne {lot.Chaine})")} : {lot.Lignes} ligne(s) purgée(s)"
                                                + (lot.Du is null ? "" : $" du {lot.Du:yyyy-MM-dd} au {lot.Au:yyyy-MM-dd}")));
                    sortie.WriteLine(resultat.Statut switch
                    {
                        "ferme" => "Purge de conservation des journaux fermée (défaut) : rien n'est purgé. Ouverture : --purge-journaux activer.",
                        "deja_en_cours" => "Une purge est déjà en cours (service de l'API centrale ou autre console) : rien de plus ici.",
                        "partiel" => $"{resultat.Lignes} ligne(s) purgée(s) en {resultat.Lots} lot(s) ; arrêt sur un verrou de ligne : relancer plus tard (reprise à l'ancre).",
                        "lot" => $"{resultat.Lignes} ligne(s) purgée(s) en {resultat.Lots} lot(s) ; garde-fou atteint : relancer pour continuer.",
                        _ => $"{resultat.Lignes} ligne(s) purgée(s) en {resultat.Lots} lot(s) ; journal de sécurité : journal_purge."
                    });
                    if (resultat is { Statut: "termine", Lignes: > 0 })
                    {
                        await PurgeConservation.ReconstruireIndexBrinAsync(db, ct);
                        sortie.WriteLine("Index BRIN des journaux reconstruits (REINDEX CONCURRENTLY).");
                    }
                    return resultat.Statut is "ferme" or "termine" or "deja_en_cours" or "lot" ? 0 : 1;
                }
            case "--purge-miroir":
                {
                    var active = Interrupteur(args, "--purge-miroir");
                    await using var cmd = db.CreateCommand("SELECT cloud_regler_purge_miroir($1)");
                    cmd.Parameters.AddWithValue(active);
                    await cmd.ExecuteNonQueryAsync(ct);
                    sortie.WriteLine(active
                        ? "Purge de conservation des tables miroir OUVERTE (10 ans civils) : le service de l'API centrale purge chaque année en janvier ; --purger-miroir purge maintenant."
                        : "Purge de conservation des tables miroir fermée : rien n'est purgé.");
                    return 0;
                }
            case "--purger-miroir":
                {
                    if (args.Contains("--simulation"))
                    {
                        await using var cmd = db.CreateCommand(
                            "SELECT officine_id, nom_table, meres, lignes, du, au, gardees FROM cloud_purger_miroir_simulation()");
                        cmd.CommandTimeout = 0;
                        await using var r = await cmd.ExecuteReaderAsync(ct);
                        long fiches = 0, lignes = 0, gardees = 0;
                        while (await r.ReadAsync(ct))
                        {
                            fiches += r.GetInt64(2);
                            lignes += r.GetInt64(3);
                            gardees += r.GetInt64(6);
                            var periode = r.IsDBNull(4) ? "" : $" du {r.GetDateTime(4):yyyy-MM-dd} au {r.GetDateTime(5):yyyy-MM-dd}";
                            var garde = r.GetInt64(6) > 0 ? $" ; {r.GetInt64(6)} fiche(s) datée(s) avant la limite GARDÉE(S) (exception ou table qui passe avant)" : "";
                            sortie.WriteLine($"{r.GetGuid(0)}  {r.GetString(1)} : {r.GetInt64(2)} fiche(s), {r.GetInt64(3)} ligne(s) avec les lignes liées{periode}{garde}");
                        }
                        sortie.WriteLine($"SIMULATION : {fiches} fiche(s) ({lignes} ligne(s)) seraient purgées, {gardees} gardée(s) ; rien n'a été supprimé. "
                                         + "Chaque table est comptée à l'état présent : une fiche tenue par une autre (crédit, vente) se libère pendant la purge.");
                        return 0;
                    }
                    var resultat = await PurgeConservation.PurgerMiroirAsync(db, "cloud_purger_miroir_lot", PurgeConservation.TailleLotMiroir, ct,
                        lot => sortie.WriteLine($"{lot.Officine}  {lot.Table} : {lot.Fiches} fiche(s), {lot.Lignes} ligne(s) purgée(s)"
                                                + (lot.Du is null ? "" : $" du {lot.Du:yyyy-MM-dd} au {lot.Au:yyyy-MM-dd}")));
                    sortie.WriteLine(resultat.Statut switch
                    {
                        "ferme" => "Purge de conservation des tables miroir fermée (défaut) : rien n'est purgé. Ouverture : --purge-miroir activer.",
                        "deja_en_cours" => "Une purge des tables miroir est déjà en cours (service de l'API centrale ou autre console) : rien de plus ici.",
                        "partiel" => $"{resultat.Fiches} fiche(s) ({resultat.Lignes} ligne(s)) purgée(s) ; arrêt sur un verrou de ligne : relancer plus tard (reprise au curseur).",
                        "lot" => $"{resultat.Fiches} fiche(s) ({resultat.Lignes} ligne(s)) purgée(s) en {resultat.Lots} lot(s) ; garde-fou atteint : relancer pour continuer.",
                        _ => $"{resultat.Fiches} fiche(s) ({resultat.Lignes} ligne(s)) purgée(s) en {resultat.Lots} lot(s) ; journal de sécurité : miroir_purge."
                    });
                    return resultat.Statut is "ferme" or "termine" or "deja_en_cours" or "lot" ? 0 : 1;
                }
            default:
                throw new ArgumentException($"Commande inconnue : {args[0]}.");
        }
    }

    private static bool Interrupteur(string[] args, string commande) =>
        args.Length > 1 && args[1] == "activer" ? true
        : args.Length > 1 && args[1] == "desactiver" ? false
        : throw new ArgumentException($"Attendu : {commande} activer|desactiver.");

    /// <summary>Lots bruts effacés (ou comptés) pour une officine.</summary>
    public sealed record LotsOfficine(Guid Officine, int ConservationAns, long Lots, DateTime RecusDu, DateTime RecusAu);

    /// <summary>
    /// --purger-lots : effacement des lots bruts trop anciens (cloud_purger_lots du script 004) dans une transaction qui prend le même verrou
    /// consultatif que le service (cloud_purger_lots_auto) ; statut « ferme » (effacement désactivé), « deja_en_cours » (service ou autre
    /// console), « ok ». Avec <paramref name="simulation"/> : compte seulement, sans verrou ni écriture.
    /// </summary>
    public static async Task<(string Statut, IReadOnlyList<LotsOfficine> Officines)> PurgerLotsAsync(NpgsqlDataSource db, bool simulation, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        if (!simulation)
        {
            await using (var etat = new NpgsqlCommand("SELECT purge_lots_active FROM cloud_parametre WHERE id = 1", cx, tx))
                if (await etat.ExecuteScalarAsync(ct) is not true) return ("ferme", []);
            await using var verrou = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock(hashtextextended($1, 0))", cx, tx);
            verrou.Parameters.AddWithValue(VerrouLots);
            if (await verrou.ExecuteScalarAsync(ct) is not true) return ("deja_en_cours", []);
        }
        var liste = new List<LotsOfficine>();
        await using (var cmd = new NpgsqlCommand("SELECT officine_id, conservation_ans, lots, recus_du, recus_au FROM cloud_purger_lots($1)", cx, tx))
        {
            cmd.Parameters.AddWithValue(simulation);
            cmd.CommandTimeout = 0;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                liste.Add(new LotsOfficine(r.GetGuid(0), r.GetInt32(1), r.GetInt64(2), r.GetDateTime(3), r.GetDateTime(4)));
        }
        await tx.CommitAsync(ct);
        return ("ok", liste);
    }
}
