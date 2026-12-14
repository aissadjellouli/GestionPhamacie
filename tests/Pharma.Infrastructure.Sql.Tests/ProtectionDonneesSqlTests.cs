using Npgsql;
using Pharma.Application.Commun;
using Pharma.Application.ProtectionDonnees;
using Pharma.Infrastructure.Patients.Qarib;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Loi 25-11, second volet au poste (script 253) sur une copie jetable : destinataire déduit, carnet qui réunit journal et transmissions au
/// central, inventaire des violations en ajout seul, réimpression d'un document nominatif, purge Qarib détaillée.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class ProtectionDonneesSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private async Task<long> EmployeAsync()
    {
        await using var cmd = copie.Verif.CreateCommand("SELECT id FROM utilisateur ORDER BY id LIMIT 1");
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task<string> DestinataireAsync(string action, string? details = null)
    {
        await using var cmd = copie.Verif.CreateCommand("SELECT journal_destinataire_deduit($1, $2::jsonb)");
        cmd.Parameters.AddWithValue(action);
        cmd.Parameters.AddWithValue((object?)details ?? DBNull.Value);
        return (string)(await cmd.ExecuteScalarAsync())!;
    }

    [FactSql]
    public async Task Le_destinataire_est_deduit_de_l_action_et_de_son_type()
    {
        Assert.Equal("interne", await DestinataireAsync("patient_fiche_ouverte"));
        Assert.Equal("organisme", await DestinataireAsync("export_nominatif", "{\"type\": \"bordereau_chifa\"}"));
        Assert.Equal("patient", await DestinataireAsync("export_nominatif", "{\"type\": \"ticket\"}"));
        Assert.Equal("confrere", await DestinataireAsync("echange_donne"));
        Assert.Equal("anpdp", await DestinataireAsync("carnet_extrait", "{\"destinataire\": \"anpdp\"}"));
        Assert.Equal("interne", await DestinataireAsync("carnet_consulte", "{\"filtre_destinataire\": \"central\"}"));
        Assert.Equal("interne", await DestinataireAsync("action_essai", "{\"destinataire\": \"inconnu\"}"));   // un code inconnu est ignoré
    }

    [FactSql]
    public async Task Le_carnet_reunit_le_journal_et_les_transmissions_au_central()
    {
        var employe = await EmployeAsync();
        var journal = new JournalSql(copie.Source);
        await journal.EcrireAvecMotifAsync(employe, ActionsCarnet.CarnetExtrait, null, null, new Dictionary<string, object?> { ["destinataire"] = "anpdp" },
            null, MotifsCarnet.ProtectionDonnees);
        var lecture = new CarnetLectureSql(copie.Source);
        var jour = DateOnly.FromDateTime(DateTime.Now);

        var anpdp = await lecture.PageAsync(new FiltreCarnet(jour.AddDays(-1), jour.AddDays(1), null, "anpdp", null, null), new DemandePage(1, 25));
        var ligne = Assert.Single(anpdp.Lignes, l => l.Action == ActionsCarnet.CarnetExtrait);
        Assert.Equal(("journal", "anpdp", MotifsCarnet.ProtectionDonnees), (ligne.Source, ligne.DestinataireCode, ligne.MotifCode));
        Assert.NotNull(ligne.Employe);

        // Transmissions : présentes dès qu'un lot existe sur la copie ; destinataire central, motif transmission_central
        var transmissions = await lecture.PageAsync(new FiltreCarnet(null, null, null, null, null, "transmission"), new DemandePage(1, 5));
        Assert.All(transmissions.Lignes, l => Assert.Equal(("transmission", "central", "transmission_central", "sync_lot"), (l.Source, l.DestinataireCode, l.MotifCode, l.TableCible)));
        Assert.Equal(transmissions.Total, await lecture.CompterAsync(new FiltreCarnet(null, null, null, null, null, "transmission")));
        // Un filtre par employé écarte les transmissions (automatiques)
        var parEmploye = await lecture.PageAsync(new FiltreCarnet(null, null, null, null, employe, null), new DemandePage(1, 5));
        Assert.All(parEmploye.Lignes, l => Assert.Equal("journal", l.Source));

        var toutes = await lecture.ToutesAsync(new FiltreCarnet(jour.AddDays(-1), jour.AddDays(1), null, "anpdp", null, null), 10);
        Assert.Contains(toutes, l => l.Action == ActionsCarnet.CarnetExtrait);
        var referentiel = await lecture.ReferentielAsync();
        Assert.Contains(referentiel.Destinataires, d => d.Code == "central");
        Assert.Contains(referentiel.Motifs, m => m.Code == "transmission_central");
    }

    [FactSql]
    public async Task Une_violation_s_inscrit_se_suit_et_ne_se_modifie_jamais()
    {
        var employe = await EmployeAsync();
        var depot = new ViolationsDonneesSql(copie.Source);
        var aujourdhui = DateOnly.FromDateTime(DateTime.Now);
        var id = await depot.InscrireAsync(new SaisieViolation(DateTime.UtcNow.AddDays(-6), null, "officine", "disponibilite", "Disque du serveur en panne",
            "Fichier des patients", "Patients", 300, null, "Restauration de la sauvegarde"), employe);

        var v = await depot.LireAsync(id, aujourdhui);
        Assert.NotNull(v);
        Assert.Equal("en_retard", v!.Etat);
        var compteurs = await depot.CompterAsync(aujourdhui);
        Assert.True(compteurs.EnRetard >= 1 && compteurs.ANotifier >= compteurs.EnRetard);
        Assert.Contains((await depot.PageAsync(new FiltreViolations("en_retard", null, null, aujourdhui), new DemandePage(1, 25))).Lignes, x => x.Id == id);

        await depot.AjouterSuiviAsync(id, "notification_anpdp", aujourdhui, null, "REF-1", employe);
        v = await depot.LireAsync(id, aujourdhui);
        Assert.Equal(("notifiee", "REF-1", 1), (v!.Etat, v.ReferenceAnpdp, v.Suivis));
        Assert.Single(await depot.SuivisAsync(id));
        Assert.DoesNotContain((await depot.PageAsync(new FiltreViolations("a_notifier", null, null, aujourdhui), new DemandePage(1, 25))).Lignes, x => x.Id == id);

        // Ajout seul : ni modification ni suppression
        await using var maj = copie.Verif.CreateCommand("UPDATE violation_donnees SET mesures = 'x' WHERE id = $1");
        maj.Parameters.AddWithValue(id);
        await Assert.ThrowsAnyAsync<PostgresException>(() => maj.ExecuteNonQueryAsync());
        await using var sup = copie.Verif.CreateCommand("DELETE FROM violation_donnees_suivi WHERE violation_id = $1");
        sup.Parameters.AddWithValue(id);
        await Assert.ThrowsAnyAsync<PostgresException>(() => sup.ExecuteNonQueryAsync());
    }

    [FactSql]
    public async Task La_reimpression_d_un_document_nominatif_se_reconnait_au_journal()
    {
        var employe = await EmployeAsync();
        var journal = new JournalSql(copie.Source);
        Assert.False(await journal.ExisteAsync(ActionsCarnet.ExportNominatif, "facture_client", 987_654_321));
        var trace = new TraceDocumentNominatif(journal, journal);
        await trace.NoterAsync(employe, "facture_client", "facture_client", 987_654_321, 10);
        await trace.NoterAsync(employe, "facture_client", "facture_client", 987_654_321, 10);
        await using var cmd = copie.Verif.CreateCommand("""
            SELECT string_agg(details->>'reimpression', ',' ORDER BY id), max(motif_code)
            FROM journal_audit WHERE table_cible = 'facture_client' AND enregistrement_id = 987654321 AND action = 'export_nominatif'
            """);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        Assert.Equal("false,true", r.GetString(0));
        Assert.Equal("facturation_fiscal", r.GetString(1));
    }

    [FactSql]
    public async Task La_purge_qarib_detaillee_rend_les_deux_nombres()
    {
        var (enveloppes, lignes) = await new QaribSql(copie.Source).PurgerDetailAsync(DateTime.UtcNow);
        Assert.True(enveloppes >= 0 && lignes >= 0);
    }
}
