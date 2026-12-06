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

    // Revue du 2026-12-06 : une mise de côté reliée à une réservation PENDANT la lecture de la liste du central n'est pas annulée à tort
    [FactSql]
    public async Task Liste_complete_n_annule_pas_une_mise_de_cote_reliee_apres_le_debut_de_la_lecture()
    {
        var stock = new StockReserveQaribSql(copie.Source);
        var produit = await copie.Donnees.ProduitAsync();
        await copie.Donnees.LotAsync(produit, 6);
        var (dossier1, dossier2) = (Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"));
        string etat(string d) => $"SELECT etat FROM patient_stock_reserve WHERE dossier_id = '{d}'";
        foreach (var d in new[] { dossier1, dossier2 })
        {
            await stock.MettreDeCoteAsync(d, [new LigneAMettreDeCote(produit, 2)], DateTime.UtcNow.AddHours(24));
            await stock.MiroiterAsync([new ReservationAMiroiter(Guid.NewGuid().ToString("D"), d, DateTime.UtcNow.AddHours(23), [new LigneAMettreDeCote(produit, 2)])], listeComplete: false);
        }

        // Lecture commencée avant la liaison (début dans le passé, liaison faite après) : la liste ne pouvait pas la connaître, elle reste active
        await stock.MiroiterAsync([], listeComplete: true, lectureDebutUtc: DateTime.UtcNow.AddMinutes(-1));
        Assert.Equal("active", await copie.Donnees.LireAsync<string>(etat(dossier1)));
        Assert.Equal("active", await copie.Donnees.LireAsync<string>(etat(dossier2)));

        // Lecture commencée après la liaison (début dans le futur proche) : absente de la liste, elle est annulée comme avant
        await stock.MiroiterAsync([], listeComplete: true, lectureDebutUtc: DateTime.UtcNow.AddMinutes(1));
        Assert.Equal("annulee", await copie.Donnees.LireAsync<string>(etat(dossier1)));
        Assert.Equal("annulee", await copie.Donnees.LireAsync<string>(etat(dossier2)));
    }

    // Revue du 2026-12-06 : nouvel essai d'un jugement dont la mise de côté provisoire n'a jamais été reliée au central
    [FactSql]
    public async Task Mise_de_cote_provisoire_non_reliee_supprimee_meme_annulee_par_la_releve_et_date_limite_raccourcie()
    {
        var stock = new StockReserveQaribSql(copie.Source);
        var produit = await copie.Donnees.ProduitAsync();
        await copie.Donnees.LotAsync(produit, 4);
        var dossier = Guid.NewGuid().ToString("D");

        // Provisoire gardée : compte contre le stock libre ; date limite raccourcie (jamais prolongée)
        await stock.MettreDeCoteAsync(dossier, [new LigneAMettreDeCote(produit, 3)], DateTime.UtcNow.AddHours(24));
        Assert.Equal(1, (await stock.StockLibreAsync([produit]))[produit]);
        await stock.RaccourcirProvisoireAsync(dossier, DateTime.UtcNow.AddMinutes(15));
        Assert.True(await copie.Donnees.LireAsync<bool>("SELECT expire_le < now() + interval '16 minutes' FROM patient_stock_reserve WHERE dossier_id = @d", ("d", dossier)));
        await stock.RaccourcirProvisoireAsync(dossier, DateTime.UtcNow.AddHours(2));
        Assert.True(await copie.Donnees.LireAsync<bool>("SELECT expire_le < now() + interval '16 minutes' FROM patient_stock_reserve WHERE dossier_id = @d", ("d", dossier)));

        // La relève l'annule (le central n'a aucune réservation pour ce dossier) : elle n'est jamais rouverte, le nouvel essai ne pourrait rien mettre de côté
        await copie.Donnees.ExecuterAsync("UPDATE patient_stock_reserve SET cree_le = now() - interval '10 minutes' WHERE dossier_id = @d", ("d", dossier));
        await stock.MiroiterAsync([], listeComplete: true);
        Assert.Equal("annulee", await copie.Donnees.LireAsync<string>("SELECT etat FROM patient_stock_reserve WHERE dossier_id = @d", ("d", dossier)));
        Assert.Empty(await stock.MettreDeCoteAsync(dossier, [new LigneAMettreDeCote(produit, 3)], DateTime.UtcNow.AddHours(24)));

        // Suppression de la provisoire non reliée (active ou annulée) : le nouvel essai met de côté normalement
        await stock.LibererNonTransmiseAsync(dossier);
        Assert.Equal(0, await copie.Donnees.LireAsync<long>("SELECT count(*) FROM patient_stock_reserve WHERE dossier_id = @d", ("d", dossier)));
        Assert.Equal(3, (await stock.MettreDeCoteAsync(dossier, [new LigneAMettreDeCote(produit, 3)], DateTime.UtcNow.AddHours(24)))[produit]);

        // Reliée à une réservation du central : ni supprimée ni raccourcie
        await stock.MiroiterAsync([new ReservationAMiroiter(Guid.NewGuid().ToString("D"), dossier, DateTime.UtcNow.AddHours(20), [new LigneAMettreDeCote(produit, 3)])], listeComplete: false);
        await stock.RaccourcirProvisoireAsync(dossier, DateTime.UtcNow.AddMinutes(15));
        await stock.LibererNonTransmiseAsync(dossier);
        Assert.Equal(1, await copie.Donnees.LireAsync<long>("SELECT count(*) FROM patient_stock_reserve WHERE dossier_id = @d AND etat = 'active' AND expire_le > now() + interval '19 hours'", ("d", dossier)));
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

    // Revue du 2026-12-05 : jamais plus que le stock libre, même jugée deux fois ou par deux postes en même temps
    [FactSql]
    public async Task La_mise_de_cote_ne_depasse_jamais_le_stock_libre()
    {
        var stock = new StockReserveQaribSql(copie.Source);
        var produit = await copie.Donnees.ProduitAsync();
        await copie.Donnees.LotAsync(produit, 3);
        var dossier = Guid.NewGuid().ToString("D");

        // Tout ou rien par produit : 5 demandées pour 3 libres, rien n'est mis de côté (la ligne partira « à compléter ailleurs »)
        Assert.Empty(await stock.MettreDeCoteAsync(dossier, [new LigneAMettreDeCote(produit, 5)], DateTime.UtcNow.AddHours(24)));
        Assert.Equal(3, (await stock.StockLibreAsync([produit]))[produit]);
        // 3 demandées : mises de côté ; rejugée à 3, sa propre réservation compte comme libre pour elle
        Assert.Equal(3, (await stock.MettreDeCoteAsync(dossier, [new LigneAMettreDeCote(produit, 3)], DateTime.UtcNow.AddHours(24)))[produit]);
        Assert.Equal(3, (await stock.MettreDeCoteAsync(dossier, [new LigneAMettreDeCote(produit, 3)], DateTime.UtcNow.AddHours(24)))[produit]);
        Assert.Equal(3, await copie.Donnees.LireAsync<int>("SELECT quantite FROM patient_stock_reserve WHERE dossier_id = @d AND etat = 'active'", ("d", dossier)));

        // Rejugée à 4 (plus que le libre) : l'ancienne mise de côté du dossier est annulée, rien ne reste réservé pour lui
        Assert.Empty(await stock.MettreDeCoteAsync(dossier, [new LigneAMettreDeCote(produit, 4)], DateTime.UtcNow.AddHours(24)));
        Assert.Equal(3, (await stock.StockLibreAsync([produit]))[produit]);
        await stock.MettreDeCoteAsync(dossier, [new LigneAMettreDeCote(produit, 3)], DateTime.UtcNow.AddHours(24));
        Assert.Equal(0, (await stock.StockLibreAsync([produit]))[produit]);

        // Jugement non transmis au central : mise de côté non reliée rendue à la vente
        var nonTransmis = Guid.NewGuid().ToString("D");
        await copie.Donnees.LotAsync(produit, 1);
        await stock.MettreDeCoteAsync(nonTransmis, [new LigneAMettreDeCote(produit, 1)], DateTime.UtcNow.AddHours(24));
        await stock.LibererNonTransmiseAsync(nonTransmis);
        Assert.Equal(1, (await stock.StockLibreAsync([produit]))[produit]);
        await stock.MettreDeCoteAsync(nonTransmis, [new LigneAMettreDeCote(produit, 1)], DateTime.UtcNow.AddHours(24));

        // Plus rien de libre : un autre dossier n'obtient aucune ligne
        var autre = Guid.NewGuid().ToString("D");
        await stock.MettreDeCoteAsync(autre, [new LigneAMettreDeCote(produit, 1)], DateTime.UtcNow.AddHours(24));
        Assert.Equal(0, await copie.Donnees.LireAsync<long>("SELECT count(*) FROM patient_stock_reserve WHERE dossier_id = @d", ("d", autre)));
    }

    [FactSql]
    public async Task Deux_jugements_simultanes_ne_reservent_pas_la_meme_derniere_boite()
    {
        var stock = new StockReserveQaribSql(copie.Source);
        var produit = await copie.Donnees.ProduitAsync();
        await copie.Donnees.LotAsync(produit, 1);
        var dossiers = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid().ToString("D")).ToArray();

        await Task.WhenAll(dossiers.Select(d => stock.MettreDeCoteAsync(d, [new LigneAMettreDeCote(produit, 1)], DateTime.UtcNow.AddHours(24))));

        Assert.Equal(1L, await copie.Donnees.LireAsync<long>("SELECT coalesce(sum(quantite), 0) FROM patient_stock_reserve WHERE produit_id = @p AND etat = 'active'", ("p", produit)));
        Assert.Equal(0, (await stock.StockLibreAsync([produit]))[produit]);
    }
}
