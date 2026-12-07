namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Script 219 (droit patients.historique) et son retour arrière, sur une vraie base : quand le journal cite déjà le droit, le retour le garde
/// sans aucun rôle ; un nouveau passage du 219 doit alors le rendre au titulaire (ses droits ne se modifient pas depuis l'écran).
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class Script219DroitHistoriqueSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private static string Script(params string[] chemin) =>
        File.ReadAllText(Path.Combine([OutilsPostgres.RacineDepot(), "database", "migration", "officine", .. chemin]));

    private Task<string> Roles() => copie.Donnees.LireAsync<string>(
        "SELECT COALESCE(string_agg(r.code, ',' ORDER BY r.code), '') FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE rp.permission_code = 'patients.historique'");

    [FactSql]
    public async Task Apres_un_retour_qui_garde_le_droit_cite_au_journal_le_219_le_rend_au_titulaire_seul()
    {
        var (aller, retour) = (Script("219_droit_historique_patient.sql"), Script("retour", "219_droit_historique_patient_retour.sql"));
        Assert.Equal("titulaire", await Roles());   // base construite par l'init

        // Une consultation a eu lieu : le journal cite le droit
        await copie.Donnees.ExecuterAsync("INSERT INTO journal_audit (action, permission_code) VALUES ('patient_historique_consulte', 'patients.historique')");
        await copie.Donnees.ExecuterAsync(retour);
        Assert.Equal("", await Roles());
        Assert.Equal(1L, await copie.Donnees.LireAsync<long>("SELECT count(*) FROM permission WHERE code = 'patients.historique'"));

        // Nouveau passage, deux fois : le titulaire retrouve le droit, lui seul
        await copie.Donnees.ExecuterAsync(aller);
        await copie.Donnees.ExecuterAsync(aller);
        Assert.Equal("titulaire", await Roles());
        // Le déclencheur de protection des droits du titulaire est bien réactivé
        Assert.Equal("O", await copie.Donnees.LireAsync<string>("SELECT tgenabled::text FROM pg_trigger WHERE tgname = 'trg_proteger_role_systeme' AND tgrelid = 'role_permission'::regclass"));
    }
}
