namespace Pharma.Architecture.Tests;

/// <summary>
/// Statistiques Qarib du poste (2026-12-06) : le journal est écrit dans la transaction de l'action, une erreur d'écriture ne la bloque jamais, la lecture ne rend
/// jamais d'identifiant de dossier ni de donnée du patient, les routes portent le droit et le pack, la purge quotidienne est lancée sans dépendre de la tâche Qarib.
/// </summary>
public class StatistiquesQaribPosteTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void Le_retrait_ecrit_son_evenement_dans_la_transaction_de_la_vente_juste_apres_la_file_de_rattrapage()
    {
        var t = Lire("src", "Pharma.Infrastructure", "Caisse", "VentesEcritureSql.cs");
        var insertion = t.IndexOf("INSERT INTO patient_retrait_local", StringComparison.Ordinal);
        var evenement = t.IndexOf("JournalQaribSql.NoterAsync(cx, tx, log, dossierRetrait, reservation, \"retiree\"", StringComparison.Ordinal);
        var commit = t.IndexOf("ReplicationSynchrone.ValiderAsync(db, cx, tx", StringComparison.Ordinal);   // validation (commit) de la transaction de la vente
        Assert.True(insertion > 0 && evenement > insertion && commit > evenement, "« retiree » doit être écrit après la file de rattrapage et avant le commit de la vente");
    }

    [Fact]
    public void Une_erreur_du_journal_est_rattrapee_par_un_savepoint_et_tracee_sans_donnee()
    {
        var t = Lire("src", "Pharma.Infrastructure", "Patients", "Qarib", "JournalQaribSql.cs");
        Assert.Contains("SaveAsync(Savepoint", t);
        Assert.Contains("RollbackAsync(Savepoint", t);
        Assert.Contains("log?.LogWarning(\"Qarib : événement statistique « {Evenement} » non écrit (code SQL {CodeSql}), l'action continue\", evenement, e.SqlState)", t);
    }

    [Theory]
    [InlineData("QaribSql.cs", 3)]
    [InlineData("RefusReceptionQaribSql.cs", 1)]
    [InlineData("StockReserveQaribSql.cs", 3)]
    public void Chaque_action_qarib_appelle_le_journal_dans_sa_transaction(string fichier, int appels)
    {
        var t = Lire("src", "Pharma.Infrastructure", "Patients", "Qarib", fichier);
        Assert.True(t.Split("JournalQaribSql.NoterAsync(").Length - 1 >= appels, fichier);
    }

    [Fact]
    public void La_lecture_ne_rend_ni_identifiant_de_dossier_ni_donnee_du_patient()
    {
        var t = Lire("src", "Pharma.Infrastructure", "Patients", "Qarib", "StatistiquesQaribSql.cs");
        foreach (var interdit in new[] { "dossier_cle", "reservation_cle", "pseudonyme", "prenom", "enveloppe", "commentaire", "dossier_id" })
            Assert.DoesNotContain(interdit, t, StringComparison.OrdinalIgnoreCase);
        var dto = Lire("src", "Pharma.Shared", "DtosQaribStatistiques.cs");
        foreach (var interdit in new[] { "Dossier", "Reservation Id", "Pseudonyme", "Prenom" })
            Assert.DoesNotContain(interdit, dto.Replace("ReservationsNonHonorees", "").Replace("Reservations", ""), StringComparison.Ordinal);
    }

    [Fact]
    public void Les_deux_routes_exigent_le_droit_rapports_ventes_et_le_pack_pilotage()
    {
        var t = Lire("src", "Pharma.Api", "Endpoints", "PilotageQaribEndpoints.cs");
        Assert.Equal(2, t.Split(".ExigerPermission(Permissions.RapportsVentes).ExigerPack(PacksOffre.Pilotage)").Length - 1);
        Assert.Contains("MapGet(\"\"", t);
        Assert.Contains("MapGet(\"/detail\"", t);
        Assert.Contains("api.MapPilotageQarib();", Lire("src", "Pharma.Api", "Endpoints", "PharmaEndpoints.cs"));
    }

    [Fact]
    public void La_purge_quotidienne_est_independante_de_la_tache_qarib_et_suspendue_sur_un_serveur_ecarte()
    {
        var p = Lire("src", "Pharma.Api", "Program.cs");
        Assert.Contains("AddHostedService<Pharma.Api.Taches.PurgeStatistiquesQaribTache>()", p);
        Assert.Contains("typeof(Pharma.Api.Taches.PurgeStatistiquesQaribTache)", p);
        var tache = Lire("src", "Pharma.Api", "Taches", "PurgeStatistiquesQaribTache.cs");
        Assert.Contains("TimeSpan.FromDays(1)", tache);
        Assert.DoesNotContain("ReleveQaribTache", tache);
        Assert.Contains("PurgerStatistiquesQarib", tache);
    }
}
