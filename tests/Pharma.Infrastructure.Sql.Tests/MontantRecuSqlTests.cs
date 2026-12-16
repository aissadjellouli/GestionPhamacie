using Pharma.Infrastructure.Caisse;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Montant reçu en espèces gardé avec la vente (script 259) sur une copie jetable de la base : relu avec la vente (annulation et retour),
/// pour afficher le reçu et le rendu ; rien pour une vente sans montant reçu.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class MontantRecuSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private Donnees D => copie.Donnees;

    [FactSql]
    public async Task Le_montant_recu_et_la_part_payee_en_especes_sont_relus_avec_la_vente()
    {
        var employe = await D.UtilisateurAsync();
        var avec = await D.VenteValideeAsync(employe, null, 750m);
        await D.ExecuterAsync("INSERT INTO paiement (vente_id, mode, montant, utilisateur_id, montant_recu) VALUES (@v, 'especes', 750, @u, 1000)",
            ("v", avec), ("u", employe));
        var sans = await D.VenteValideeAsync(employe, null, 300m);
        await D.ExecuterAsync("INSERT INTO paiement (vente_id, mode, montant, utilisateur_id) VALUES (@v, 'especes', 300, @u)", ("v", sans), ("u", employe));

        var sql = new AnnulationsVenteSql(copie.Source);
        var lue = await sql.TrouverAsync(avec, null);
        Assert.Equal((1000m, 750m), (lue!.MontantRecu, lue.PayeEspeces));
        var ancienne = await sql.TrouverAsync(sans, null);
        Assert.Equal(((decimal?)null, (decimal?)null), (ancienne!.MontantRecu, ancienne.PayeEspeces));
    }
}
