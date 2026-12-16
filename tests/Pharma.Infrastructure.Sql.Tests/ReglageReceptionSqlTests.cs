using Pharma.Application.Achats;
using Pharma.Application.Commun;
using Pharma.Infrastructure.Achats;
using Xunit.Abstractions;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>Durée minimale de péremption à la réception (script 255) : 6 mois au départ, réglage et journal dans la même transaction.</summary>
[Trait("Categorie", "Sql")]
public sealed class ReglageReceptionSqlTests(CopieSql copie, ITestOutputHelper sortie) : IClassFixture<CopieSql>
{
    [FactSql]
    public async Task Six_mois_au_depart_puis_reglage_enregistre_avec_son_journal()
    {
        sortie.WriteLine("Copie : " + copie.Nom);
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var reglage = new ReglageReceptionSql(copie.Source);
        Assert.Equal(6, await reglage.PeremptionMinMoisAsync());

        var avant = await copie.Donnees.LireAsync<long>("SELECT count(*) FROM journal_audit WHERE action = 'reglage_peremption_reception'");
        await reglage.EnregistrerPeremptionMinMoisAsync(3, utilisateur, new JournalDansTransaction(ReglerPeremptionReception.ActionReglage,
            "parametre_reception", 1, new Dictionary<string, object?> { ["avant"] = 6, ["apres"] = 3 }, "admin.parametres"));

        Assert.Equal(3, await reglage.PeremptionMinMoisAsync());
        Assert.Equal(utilisateur, await copie.Donnees.LireAsync<long>("SELECT modifie_par FROM parametre_reception WHERE id = 1"));
        Assert.Equal(avant + 1, await copie.Donnees.LireAsync<long>("SELECT count(*) FROM journal_audit WHERE action = 'reglage_peremption_reception'"));

        // Le CHECK de la base borne aussi la valeur (0 à 60)
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => reglage.EnregistrerPeremptionMinMoisAsync(61, utilisateur,
            new JournalDansTransaction(ReglerPeremptionReception.ActionReglage, "parametre_reception", 1, new Dictionary<string, object?>(), null)));
        Assert.Equal(3, await reglage.PeremptionMinMoisAsync());
    }
}
