using Pharma.Application.Commun;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Carnet des opérations (loi 25-11, script 252) sur une copie jetable : motif donné par l'écran ou déduit par la base, poste de
/// l'employé, chaînage différé du journal des actions et vérification de la chaîne.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class CarnetOperationsSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private sealed class Poste(string? nom) : IPosteCourant { public string? Nom => nom; }

    private async Task<long> EmployeAsync()
    {
        await using var cmd = copie.Verif.CreateCommand("SELECT id FROM utilisateur ORDER BY id LIMIT 1");
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task<(string? Motif, string? Poste, string? Texte)> DerniereAsync(string action)
    {
        await using var cmd = copie.Verif.CreateCommand("SELECT motif_code, poste, motif_texte FROM journal_audit WHERE action = $1 ORDER BY id DESC LIMIT 1");
        cmd.Parameters.AddWithValue(action);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        return (r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2));
    }

    [FactSql]
    public async Task Le_motif_de_l_ecran_et_le_poste_sont_inscrits_sinon_le_motif_est_deduit_de_l_action()
    {
        var employe = await EmployeAsync();
        var journal = new JournalSql(copie.Source, null, new Poste("CAISSE-ESSAI"));
        await journal.EcrireAvecMotifAsync(employe, ActionsCarnet.FicheOuverte, "patient", 1, new Dictionary<string, object?> { ["contexte"] = "factures" },
            null, MotifsCarnet.FacturationFiscal);
        Assert.Equal((MotifsCarnet.FacturationFiscal, "CAISSE-ESSAI", null), await DerniereAsync(ActionsCarnet.FicheOuverte));

        await new JournalSql(copie.Source).EcrireAsync(employe, "correction_credit", "patient", 1, new Dictionary<string, object?> { ["motif"] = "erreur de saisie" }, null);
        Assert.Equal(("credits", null, "erreur de saisie"), await DerniereAsync("correction_credit"));

        await new JournalSql(copie.Source).EcrireAsync(employe, "action_inconnue_essai", null, null, new Dictionary<string, object?>(), null);
        Assert.Equal(("non_classe", null, null), await DerniereAsync("action_inconnue_essai"));
    }

    [FactSql]
    public async Task Les_nouvelles_lignes_sont_chainees_puis_verifiees_intactes()
    {
        var employe = await EmployeAsync();
        var journal = new JournalSql(copie.Source);
        for (var i = 0; i < 3; i++)
            await journal.EcrireAsync(employe, ActionsCarnet.RegistreConsulte, null, null, new Dictionary<string, object?> { ["page"] = i + 1 }, null);
        var carnet = new CarnetSql(copie.Source);
        Assert.True(await carnet.ChainerAsync(5_000, false) >= 3);
        Assert.Equal(0, await carnet.ChainerAsync(5_000, true));
        var etat = await carnet.VerifierAsync();
        Assert.Null(etat.RangRupture);
        Assert.True(etat.Lignes >= 3);
        Assert.Equal(0, etat.NonChainees);
    }
}
