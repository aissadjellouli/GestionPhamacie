using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Ventes;
using Pharma.Infrastructure.Caisse;
using Xunit.Abstractions;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Prise en instance d'ordonnance (script 229) : mêmes verrous que l'encaissement, dans le même ordre (produits par id croissant, puis
/// lots), pour que qarib_stock_libre soit lu sous verrou du produit et qu'une prise ne s'interbloque pas (40P01) avec une vente des mêmes
/// produits (correction du 2026-12-11, relecture des lots 3 et 5).
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class VentesEnInstanceSqlTests(CopieSql copie, ITestOutputHelper sortie) : IClassFixture<CopieSql>
{
    [FactSql]
    public async Task La_prise_attend_le_verrou_du_produit_avant_de_toucher_au_lot()
    {
        sortie.WriteLine("Copie : " + copie.Nom);
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var patient = await copie.Donnees.PatientAsync();
        var produit = await copie.Donnees.ProduitAsync();
        var lot = await copie.Donnees.LotAsync(produit, 10);
        var prise = new PriseAEcrire(patient, null, DateOnly.FromDateTime(DateTime.Today).AddDays(10), "ESSAI-233 verrous",
            [new LignePriseAEcrire(produit, "Produit Essai", lot, "LOT-ESSAI", 2, 100m)], utilisateur, new ParametresInstance(), false);

        // Une vente tient le produit (étape 1 de VentesEcritureSql) : la prise doit attendre, sans avoir pris le lot avant
        await using var bloqueur = await Bloqueur.DemarrerAsync(copie);
        await bloqueur.ExecuterAsync("SELECT id FROM produit WHERE id = @p FOR UPDATE", ("p", produit));
        var envoi = Task.Run(() => new VentesEnInstanceSql(copie.Source).EcrirePriseAsync(prise,
            e => new JournalDansTransaction("instance_prise", "vente_instance", e.InstanceId, new Dictionary<string, object?>(), null)));
        await bloqueur.AttendreBloquesAsync(1);   // avant la correction : aucun verrou du produit, la prise passait sans attendre
        Assert.False(envoi.IsCompleted, "la prise aurait dû attendre le verrou du produit");
        // Le lot n'est pas encore verrouillé par la prise : la vente peut le prendre à son tour (pas d'interblocage)
        await bloqueur.ExecuterAsync("SELECT id FROM lot WHERE id = @l FOR UPDATE NOWAIT", ("l", lot));   // NOWAIT : échoue si la prise tient le lot
        await bloqueur.ValiderAsync();

        var ecrite = await envoi.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(ecrite.Nouvelle);
        Assert.Equal(8, await copie.Donnees.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)));
    }

    private async Task<(PriseAEcrire Prise, long Lot)> PriseAsync(long? repriseAttente = null, string? poste = null)
    {
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var patient = await copie.Donnees.PatientAsync();
        var produit = await copie.Donnees.ProduitAsync();
        var lot = await copie.Donnees.LotAsync(produit, 10);
        return (new PriseAEcrire(patient, null, DateOnly.FromDateTime(DateTime.Today).AddDays(10), "ESSAI-233 reprise",
            [new LignePriseAEcrire(produit, "Produit Essai", lot, "LOT-ESSAI", 2, 100m)], utilisateur, new ParametresInstance(), false,
            repriseAttente, poste), lot);
    }

    private static JournalDansTransaction Journal(PriseEcrite e) =>
        new("instance_prise", "vente_instance", e.InstanceId, new Dictionary<string, object?>(), null);

    /// <summary>
    /// Correction du 2026-12-11 : prendre en instance le panier d'une vente reprise de l'attente supprime cette vente en attente dans la
    /// même transaction (avant : elle restait, réapparaissait et un collègue pouvait encaisser les mêmes boîtes une 2e fois).
    /// </summary>
    [FactSql]
    public async Task Prise_d_une_vente_reprise_de_l_attente_la_supprime_dans_la_meme_transaction()
    {
        var poste = $"POSTE-ESSAI-I{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var attente = new VentesEnAttenteSql(copie.Source);
        var id = await attente.EnregistrerAsync(poste, utilisateur, "Panier d'essai", 1, 200m, "{}", null);
        await attente.ReprendreAsync(id, poste, TimeSpan.FromMinutes(15));

        var (prise, _) = await PriseAsync(id, poste);
        await new VentesEnInstanceSql(copie.Source).EcrirePriseAsync(prise, Journal);
        Assert.Equal(0, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM panier_attente WHERE id = @id", ("id", id)));
    }

    [FactSql]
    public async Task Prise_refusee_si_la_vente_en_attente_est_tenue_par_un_autre_poste_rien_n_est_pris()
    {
        var poste = $"POSTE-ESSAI-J{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var attente = new VentesEnAttenteSql(copie.Source);
        var id = await attente.EnregistrerAsync(poste, utilisateur, "Panier d'essai", 1, 200m, "{}", null);
        await attente.ReprendreAsync(id, "POSTE-ESSAI-AUTRE", TimeSpan.FromMinutes(15));

        var (prise, lot) = await PriseAsync(id, poste);
        var e = await Assert.ThrowsAsync<Pharma.Domain.Commun.RegleMetierException>(() => new VentesEnInstanceSql(copie.Source).EcrirePriseAsync(prise, Journal));
        Assert.Equal(VentesEcritureSql.MessageRepriseAilleurs, e.Message);
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM panier_attente WHERE id = @id", ("id", id)));
        Assert.Equal(10, await copie.Donnees.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)));
    }
}
