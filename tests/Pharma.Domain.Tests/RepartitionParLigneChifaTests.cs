using Pharma.Domain.Catalogue;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>
/// Part par ligne en tiers payant Chifa (2026-12-01, docs/regles-metier.md) : part de l'organisme, part du patient et majoration de chaque
/// ligne, dont les sommes sont exactement les totaux de la vente, arrondi compris ; le FAE reste un forfait de la facture. Exemples fabriqués.
/// </summary>
public class RepartitionParLigneChifaTests
{
    private static LigneMajorationChifa L(decimal part, bool local = false, bool exclu = false, bool auDessus = false) => new(part, local, exclu, auDessus);

    private static IReadOnlyList<decimal> Repartir(LigneMajorationChifa[] lignes, bool dix)
    {
        var calcul = RegleMajorationChifa.Calculer(lignes, dix);
        var parts = RegleMajorationChifa.RepartirParLigne(calcul, lignes.Select(l => l.PartOrganisme).ToList());
        Assert.Equal(calcul.Montant, parts.Sum());   // toujours la majoration de la facture, au centime
        return parts;
    }

    [Fact]
    public void Vingt_pour_cent_chaque_ligne_locale_garde_son_arrondi_ligne_par_ligne()
    {
        // 0,2 × 333,33 = 66,666 -> 66,67 ; ligne importée : 0
        Assert.Equal([200m, 0m, 66.67m], Repartir([L(1000, local: true), L(2000), L(333.33m, local: true)], dix: false));
        // Trois fois 0,03 : 0,01 par ligne, total 0,03 (et non 0,02 arrondi sur le total)
        Assert.Equal([0.01m, 0.01m, 0.01m], Repartir([L(0.03m, true), L(0.03m, true), L(0.03m, true)], dix: false));
    }

    [Fact]
    public void Dix_pour_cent_tronque_par_ligne_puis_centimes_manquants_aux_plus_forts_restes()
    {
        // 1,007 + 1,003 + 1,009 = 3,019 -> 3,02 ; tronqués 1,00 ×3 ; 2 centimes : lignes 3 (reste 0,009) puis 1 (0,007)
        Assert.Equal([1.01m, 1.00m, 1.01m], Repartir([L(10.07m), L(10.03m), L(10.09m)], dix: true));
    }

    [Fact]
    public void Dix_pour_cent_a_egalite_de_reste_la_premiere_ligne_du_panier()
    {
        // 0,005 ×3 = 0,015 -> 0,02 (au pair) ; tronqués 0 ; 2 centimes aux deux premières lignes
        Assert.Equal([0.01m, 0.01m, 0m], Repartir([L(0.05m), L(0.05m), L(0.05m)], dix: true));
    }

    [Fact]
    public void Dix_pour_cent_arrondi_au_pair_du_total_et_lignes_exclues_a_zero()
    {
        // 600 + 400,05 = 1 000,05 -> 100,005 -> 100,00 (au pair) : aucun centime à ajouter ; bandelette exclue : 0
        Assert.Equal([60m, 40m, 0m], Repartir([L(600), L(400.05m), L(50, exclu: true)], dix: true));
        // 1 000,15 -> 100,015 -> 100,02 : un centime ajouté à la seule ligne
        Assert.Equal([100.02m], Repartir([L(1000.15m)], dix: true));
    }

    [Fact]
    public void Sans_majoration_zero_partout()
    {
        Assert.Equal([0m, 0m], Repartir([L(100), L(0)], dix: false));
    }

    [Fact]
    public void Somme_toujours_egale_au_total_jamais_negative_ni_plus_d_un_centime_d_ecart()
    {
        var hasard = new Random(20261201);
        for (var essai = 0; essai < 500; essai++)
        {
            var lignes = Enumerable.Range(0, hasard.Next(1, 16))
                .Select(_ => L(hasard.Next(0, 4) == 0 ? hasard.Next(1, 20) / 100m : hasard.Next(1, 500_000) / 100m, local: hasard.Next(2) == 0,
                    exclu: hasard.Next(5) == 0)).ToArray();
            foreach (var dix in new[] { false, true })
            {
                if (dix && !RegleMajorationChifa.DixPossible(lignes)) continue;
                var calcul = RegleMajorationChifa.Calculer(lignes, dix);
                var parts = Repartir(lignes, dix);
                for (var i = 0; i < lignes.Length; i++)
                {
                    Assert.True(parts[i] >= 0);
                    var exact = calcul.DansBase[i] && calcul.Taux is { } t ? lignes[i].PartOrganisme * t / 100m : 0;
                    Assert.True(Math.Abs(parts[i] - exact) < 0.01m, $"ligne {i} : {parts[i]} pour {exact}");
                }
            }
        }
    }

    [Fact]
    public void Vente_parts_par_ligne_egales_aux_totaux_FAE_sur_la_facture_et_notes()
    {
        var aujourdhui = new DateOnly(2026, 12, 1);
        var local = new Produit { Id = 1, NomCommercial = "Produit local fictif", PrixPublic = 333.33m, Remboursable = true, TarifReference = 333.33m };
        var importe = new Produit { Id = 2, NomCommercial = "Produit importé fictif", PrixPublic = 2200, Remboursable = true, TarifReference = 2000 };
        var bandelette = new Produit { Id = 3, NomCommercial = "Bandelettes fictives", PrixPublic = 999.99m, Remboursable = true, TarifReference = 999.99m };
        var hygiene = new Produit { Id = 4, NomCommercial = "Savon fictif", PrixPublic = 450 };
        Lot Lot(long id, long produit) => new() { Id = id, ProduitId = produit, NumeroLot = $"L{id}", DatePeremption = aujourdhui.AddYears(1), QuantiteDisponible = 10 };
        var v = new Vente { Type = TypeVente.TiersPayant, OrganismeId = 1, TauxTiersPayant = 80, PatientId = 1 };
        v.AjouterProduit(local, Lot(11, 1), 3, aujourdhui);
        v.AjouterProduit(importe, Lot(12, 2), 1, aujourdhui);
        v.AjouterProduit(bandelette, Lot(13, 3), 1, aujourdhui);
        v.AjouterProduit(hygiene, Lot(14, 4), 1, aujourdhui);
        v.AppliquerRemise(10);   // remise de 10 % sur la part du patient de chaque ligne : déduite ligne par ligne
        v.AppliquerMajorationChifa([(true, false), (false, false), (false, true), (false, false)], dixDemandee: false, fae: 5);

        var parts = v.PartsParLigne();
        Assert.Equal(v.PartOrganisme, parts.Sum(p => p.PartOrganisme));
        Assert.Equal(v.PartPatient, parts.Sum(p => p.PartPatient));
        Assert.Equal(v.MajorationChifa!.Montant, parts.Sum(p => p.Majoration));
        // Dû par la caisse = lignes (organisme + majoration) + FAE de la facture, jamais réparti
        Assert.Equal(v.PartOrganisme + v.MajorationChifa.Montant + v.FaeChifa, parts.Sum(p => p.PartOrganisme + p.Majoration) + v.FaeChifa);
        Assert.Equal(5m, v.FaeChifa);
        // Ligne locale : 3 × 333,33 × 80 % = 799,992 -> 799,99 ; 20 % : 160,00 ; patient 200,00 - 10 % = 180,00
        Assert.Equal(new PartLigneVente(799.99m, 180m, 160m, true, false, false, 0), parts[0]);
        // Importé vendu 2 200 au-dessus du tarif 2 000 : écart 200 payé par le patient, aucune majoration (20 % retenue, ligne hors base)
        Assert.Equal(new PartLigneVente(1600m, 540m, 0m, false, false, true, 200m), parts[1]);   // 600 - 10 %
        Assert.True(parts[2].Exclu10);
        Assert.False(parts[3].Majorable20 || parts[3].Exclu10 || parts[3].AuDessusTarif);
        Assert.Equal(0m, parts[3].PartOrganisme);
        Assert.Equal(405m, parts[3].PartPatient);   // 450 - 10 %
    }

    private static readonly DateOnly Jour = new(2026, 12, 1);
    private static Lot LotDe(long id, long produit) => new() { Id = id, ProduitId = produit, NumeroLot = $"L{id}", DatePeremption = Jour.AddYears(1), QuantiteDisponible = 10 };

    [Fact]
    public void SHP_hors_tarif_de_reference_liste_I_vendue_au_tarif_sans_ecart_et_dix_possible()
    {
        // Liste I : SHP 2,50 DA par boîte ; PPA 350 = tarif 350, vendu 352,50 SHP compris : pas au-dessus du tarif
        var listeI = new Produit { Id = 1, NomCommercial = "Liste I fictif", PrixPublic = 350, Remboursable = true, TarifReference = 350, Classe = ClasseReglementaire.ListeI };
        var v = new Vente { Type = TypeVente.TiersPayant, OrganismeId = 1, TauxTiersPayant = 80, PatientId = 1 };
        var ligne = v.AjouterProduit(listeI, LotDe(11, 1), 2, Jour);
        Assert.Equal(352.50m, ligne.PrixUnitaire);
        Assert.False(ligne.AuDessusTarif);
        Assert.Equal(0m, ligne.EcartTarif);
        Assert.Equal(560m, ligne.MontantOrganisme);   // 350 × 2 × 80 %
        var lignes = new[] { new LigneMajorationChifa(ligne.MontantOrganisme, false, false, ligne.AuDessusTarif) };
        Assert.True(RegleMajorationChifa.DixPossible(lignes));
        v.AppliquerMajorationChifa([(false, false)], dixDemandee: true, fae: 5);
        Assert.Equal((RegleMajorationChifa.CodeDix, 56m), (v.MajorationChifa!.Code, v.MajorationChifa.Montant));
        var part = Assert.Single(v.PartsParLigne());
        Assert.False(part.AuDessusTarif);
        Assert.Equal(0m, part.EcartTarif);
    }

    [Fact]
    public void SHP_hors_tarif_ecart_mesure_hors_SHP_et_dix_impossible()
    {
        // PPA 360 au-dessus du tarif 350 : écart 10 par boîte (et non 12,50 avec le SHP)
        var listeI = new Produit { Id = 1, NomCommercial = "Liste I fictif", PrixPublic = 360, Remboursable = true, TarifReference = 350, Classe = ClasseReglementaire.ListeI };
        var v = new Vente { Type = TypeVente.TiersPayant, OrganismeId = 1, TauxTiersPayant = 80, PatientId = 1 };
        var ligne = v.AjouterProduit(listeI, LotDe(11, 1), 2, Jour);
        Assert.True(ligne.AuDessusTarif);
        Assert.Equal(20m, ligne.EcartTarif);
        Assert.Throws<Pharma.Domain.Commun.RegleMetierException>(() => v.AppliquerMajorationChifa([(false, false)], dixDemandee: true, fae: 5));
        var part = Assert.Single(v.PartsParLigne());
        Assert.Equal((true, 20m, false), (part.AuDessusTarif, part.EcartTarif, part.EcartAuPrixChifa));
    }

    [Fact]
    public void Ligne_de_volet_ecart_au_prix_Chifa_SHP_compris()
    {
        // Volet : prix Chifa 350 ; notre prix 352,50 gardé (SHP compris) : écart au prix Chifa de 2,50 par boîte
        var listeI = new Produit { Id = 1, NomCommercial = "Liste I fictif", PrixPublic = 350, Remboursable = true, TarifReference = 350, Classe = ClasseReglementaire.ListeI };
        var v = new Vente { Type = TypeVente.TiersPayant, OrganismeId = 1, TauxTiersPayant = 80, PatientId = 1 };
        var ligne = v.AjouterProduit(listeI, LotDe(11, 1), 2, Jour);
        v.AppliquerVoletChifa(ligne, 350m, 352.50m, EcartPrixChifa.Garde);
        Assert.True(ligne.AuDessusTarif);
        Assert.Equal(5m, ligne.EcartTarif);
        var part = Assert.Single(v.PartsParLigne());
        Assert.Equal((true, 5m, true), (part.AuDessusTarif, part.EcartTarif, part.EcartAuPrixChifa));
    }

    [Fact]
    public void Note_d_ecart_seulement_sur_une_ligne_remboursee()
    {
        // Taux 0 : part de l'organisme nulle, aucune note d'écart même au-dessus du tarif
        var produit = new Produit { Id = 1, NomCommercial = "Produit fictif", PrixPublic = 400, Remboursable = true, TarifReference = 350 };
        var v = new Vente { Type = TypeVente.TiersPayant, OrganismeId = 1, TauxTiersPayant = 0, PatientId = 1 };
        Assert.True(v.AjouterProduit(produit, LotDe(11, 1), 1, Jour).AuDessusTarif);
        var part = Assert.Single(v.PartsParLigne());
        Assert.Equal((0m, false, 0m), (part.PartOrganisme, part.AuDessusTarif, part.EcartTarif));
    }

    [Fact]
    public void Majoration_effacee_des_que_les_totaux_changent()
    {
        var produit = new Produit { Id = 1, NomCommercial = "Produit fictif", PrixPublic = 350, Remboursable = true, TarifReference = 350 };
        var v = new Vente { Type = TypeVente.TiersPayant, OrganismeId = 1, TauxTiersPayant = 80, PatientId = 1 };
        v.AjouterProduit(produit, LotDe(11, 1), 2, Jour);
        v.AppliquerMajorationChifa([(true, false)], dixDemandee: false, fae: 5);
        Assert.Equal(112m, v.MajorationChifa!.Montant);
        v.SaisirResteACharge(100);   // parts de l'organisme changées : la majoration calculée avant est périmée
        Assert.Null(v.MajorationChifa);
        Assert.Equal(0m, v.FaeChifa);
        Assert.False(v.Lignes[0].DansMajorationChifa || v.Lignes[0].Majorable20Chifa);
        Assert.Equal(0m, Assert.Single(v.PartsParLigne()).Majoration);
    }

    [Theory]
    [InlineData(5)]      // 400 centimes à répartir sur une ligne
    [InlineData(0.5)]    // centimes négatifs
    public void Repartition_incoherente_refusee(decimal montant)
    {
        var calcul = new MajorationChifaCalculee(RegleMajorationChifa.CodeDix, 10m, false, montant, 0, montant, true, null, [true]);
        Assert.Throws<InvalidOperationException>(() => RegleMajorationChifa.RepartirParLigne(calcul, [10m]));
    }
}
