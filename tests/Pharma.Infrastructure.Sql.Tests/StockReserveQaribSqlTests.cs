using Pharma.Application.Patients.Qarib;
using Pharma.Infrastructure.Lecture;
using Pharma.Infrastructure.Patients.Qarib;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Script 215 sur une vraie base : le stock mis de côté pour une ordonnance Tracodex Qarib est retiré de la vente (stock libre, recherche),
/// relié à la réservation du central, libéré à l'annulation ou quand le central ne l'a plus ; une réservation retirée n'est jamais rouverte.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class StockReserveQaribSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    [FactSql]
    public async Task Mise_de_cote_liaison_annulation_et_recherche()
    {
        var stock = new StockReserveQaribSql(copie.Source);
        var produit = await copie.Donnees.ProduitAsync();
        await copie.Donnees.LotAsync(produit, 3);
        var dossier = Guid.NewGuid().ToString("D");
        var reservation = Guid.NewGuid().ToString("D");

        Assert.Equal(3, (await stock.StockLibreAsync([produit]))[produit]);

        // Jugement conforme : 2 boîtes mises de côté, le stock libre tombe à 1
        await stock.MettreDeCoteAsync(dossier, [new LigneAMettreDeCote(produit, 2)], DateTime.UtcNow.AddHours(24));
        Assert.Equal(1, (await stock.StockLibreAsync([produit]))[produit]);

        // La recherche du comptoir montre le stock libre et la quantité réservée
        var nom = await copie.Donnees.LireAsync<string>("SELECT nom_commercial FROM produit WHERE id = @id", ("id", produit));
        var trouve = (await new CatalogueLecture(copie.Source).RechercherAsync(nom, 20)).Single(p => p.Id == produit);
        Assert.Equal((1, 2), (trouve.Stock, trouve.ReserveQarib));

        // Réservation du central lue : liée au code ; liste complète sans elle (patient qui annule) : stock libéré
        await stock.MiroiterAsync([new ReservationAMiroiter(reservation, dossier, DateTime.UtcNow.AddHours(23), [new LigneAMettreDeCote(produit, 2)])], listeComplete: false);
        Assert.Equal(reservation, await copie.Donnees.LireAsync<string>("SELECT reservation_id FROM patient_stock_reserve WHERE dossier_id = @d", ("d", dossier)));
        await stock.MiroiterAsync([], listeComplete: true);
        Assert.Equal(3, (await stock.StockLibreAsync([produit]))[produit]);

        // Annulée ici : jamais rouverte par une lecture tardive du central
        await stock.MiroiterAsync([new ReservationAMiroiter(reservation, dossier, DateTime.UtcNow.AddHours(23), [new LigneAMettreDeCote(produit, 2)])], listeComplete: false);
        Assert.Equal(3, (await stock.StockLibreAsync([produit]))[produit]);
    }

    [FactSql]
    public async Task Annulation_par_le_pharmacien_et_date_limite_liberent_le_stock()
    {
        var stock = new StockReserveQaribSql(copie.Source);
        var produit = await copie.Donnees.ProduitAsync();
        await copie.Donnees.LotAsync(produit, 5);
        var reservation = Guid.NewGuid().ToString("D");

        await stock.MiroiterAsync([new ReservationAMiroiter(reservation, Guid.NewGuid().ToString("D"), DateTime.UtcNow.AddHours(1), [new LigneAMettreDeCote(produit, 4)])], listeComplete: false);
        Assert.Equal(1, (await stock.StockLibreAsync([produit]))[produit]);
        await stock.AnnulerAsync(reservation);
        Assert.Equal(5, (await stock.StockLibreAsync([produit]))[produit]);

        // Date limite passée : ne compte plus, sans aucune action (choix B)
        await stock.MettreDeCoteAsync(Guid.NewGuid().ToString("D"), [new LigneAMettreDeCote(produit, 5)], DateTime.UtcNow.AddMinutes(-1));
        Assert.Equal(5, (await stock.StockLibreAsync([produit]))[produit]);
    }
}
