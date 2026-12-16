using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Tresorerie;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;
using Pharma.Infrastructure.Caisse;
using Pharma.Infrastructure.Tresorerie;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Chèque client revenu impayé (script 258, ChequesImpayesSql) sur une copie jetable de la base : la dette revient au patient,
/// rattachée à la vente payée (reste dû de la vente), le montant et les frais sortent du compte de la remise, une seule fois par chèque.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class ChequesImpayesSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private Donnees D => copie.Donnees;

    [FactSql]
    public async Task Un_cheque_remis_puis_impaye_redevient_une_dette_de_la_vente_et_sort_du_compte()
    {
        var employe = await D.UtilisateurAsync();
        var patient = await D.PatientAsync();
        var vente = await D.VenteValideeAsync(employe, patient, 1500m);
        var paiement = await D.LireAsync<long>("""
            INSERT INTO paiement (vente_id, patient_id, mode, montant, utilisateur_id, cheque_numero, cheque_banque, cheque_date, cheque_tireur)
            VALUES (@v, @p, 'cheque', 1500, @u, '7654321', 'CPA', current_date, 'Tireur essai') RETURNING id
            """, ("v", vente), ("p", patient), ("u", employe));
        var compte = await D.LireAsync<long>("INSERT INTO compte_tresorerie (nom, type) VALUES ('Banque impayés ' || @n, 'banque') RETURNING id",
            ("n", Donnees.Suivant().ToString()));
        var remise = await D.LireAsync<long>("INSERT INTO remise_cheques (compte_id, date_remise, utilisateur_id) VALUES (@c, current_date, @u) RETURNING id",
            ("c", compte), ("u", employe));
        await D.ExecuterAsync("INSERT INTO remise_cheque_paiement (remise_id, paiement_id) VALUES (@r, @p)", ("r", remise), ("p", paiement));

        var sql = new ChequesImpayesSql(copie.Source);
        var remis = await sql.ChequeRemisAsync(paiement);
        Assert.Equal(("7654321", "CPA", "Tireur essai", (long?)patient, (DateOnly?)null), (remis!.Numero, remis.Banque, remis.Tireur, remis.PatientId, remis.DateRejet));
        var liste = await sql.ChequesRemisAsync("7654321", new DemandePage(1, 20));
        Assert.Equal(paiement, Assert.Single(liste.Lignes).PaiementId);

        var aujourdhui = DateOnly.FromDateTime(DateTime.Now);
        var ecrit = await sql.DeclarerAsync(new ImpayeAEcrire(paiement, aujourdhui, 250m, "Sans provision", employe));
        Assert.Equal((patient, 1), (ecrit.PatientId, ecrit.ImpayesDuPatient));
        Assert.Equal(1500m, await D.LireAsync<decimal>("SELECT solde_credit FROM patient WHERE id = @p", ("p", patient)));
        Assert.Equal(1500m, await D.LireAsync<decimal>("SELECT reste FROM v_vente_credit WHERE vente_id = @v", ("v", vente)));
        Assert.Equal("cheque_impaye", await D.LireAsync<string>(
            "SELECT m.type FROM credit_mouvement m JOIN cheque_impaye c ON c.credit_mouvement_id = m.id WHERE c.id = @i", ("i", ecrit.Id)));
        Assert.Equal(1750m, await D.LireAsync<decimal>(
            "SELECT montant FROM v_mouvement_tresorerie WHERE nature = 'cheque_impaye' AND source_id = @i AND compte_id = @c", ("i", ecrit.Id), ("c", compte)));
        Assert.Equal(1L, await D.LireAsync<long>("SELECT count(*) FROM journal_audit WHERE action = 'cheque_impaye' AND enregistrement_id = @i", ("i", ecrit.Id)));
        Assert.Equal(aujourdhui, (await sql.ChequeRemisAsync(paiement))!.DateRejet);
        // Le mouvement de crédit monte au central : il ne porte pas le n° du chèque
        Assert.DoesNotContain("7654321", await D.LireAsync<string>(
            "SELECT m.reference FROM credit_mouvement m JOIN cheque_impaye c ON c.credit_mouvement_id = m.id WHERE c.id = @i", ("i", ecrit.Id)));
        // Vente payée par un chèque revenu impayé : annulée comme une vente à crédit (décision du titulaire du 2026-12-16)
        var annulations = new AnnulationsVenteSql(copie.Source);
        var annulable = (await annulations.TrouverAsync(vente, null))!;
        Assert.Equal((true, "credit", (string?)null, 0m), (annulable.ChequeImpaye, annulable.ModeAnnulation, annulable.NonAnnulable, annulable.PayeSurVente));

        // Une seule fois par chèque
        await Assert.ThrowsAsync<RegleMetierException>(() => sql.DeclarerAsync(new ImpayeAEcrire(paiement, aujourdhui, 0m, "Deux fois", employe)));
    }

    [FactSql]
    public async Task Retour_partiel_d_une_vente_payee_par_un_cheque_impaye_diminue_la_dette_sans_rien_rendre()
    {
        // Décision du titulaire du 2026-12-16 : comme une vente à crédit ; 1 boîte sur 3 rendue, dette de 1500 ramenée à 1000
        var employe = await D.UtilisateurAsync();
        var patient = await D.PatientAsync();
        var produit = await D.ProduitAsync();
        var lot = await D.LotAsync(produit, quantite: 5);
        var vente = await D.VenteValideeAsync(employe, patient, 1500m);
        var ligne = await D.LigneProduitAsync(vente, produit, lot, 3, 1500m);
        var paiement = await D.LireAsync<long>("""
            INSERT INTO paiement (vente_id, patient_id, mode, montant, utilisateur_id, cheque_numero, cheque_banque, cheque_date, cheque_tireur)
            VALUES (@v, @p, 'cheque', 1500, @u, '1234567', 'BNA', current_date, 'Tireur essai') RETURNING id
            """, ("v", vente), ("p", patient), ("u", employe));
        var compte = await D.LireAsync<long>("INSERT INTO compte_tresorerie (nom, type) VALUES ('Banque retour ' || @n, 'banque') RETURNING id",
            ("n", Donnees.Suivant().ToString()));
        var remise = await D.LireAsync<long>("INSERT INTO remise_cheques (compte_id, date_remise, utilisateur_id) VALUES (@c, current_date, @u) RETURNING id",
            ("c", compte), ("u", employe));
        await D.ExecuterAsync("INSERT INTO remise_cheque_paiement (remise_id, paiement_id) VALUES (@r, @p)", ("r", remise), ("p", paiement));
        await new ChequesImpayesSql(copie.Source).DeclarerAsync(new ImpayeAEcrire(paiement, DateOnly.FromDateTime(DateTime.Now), 0m, "Sans provision", employe));

        var retournable = (await new RetoursClientSql(copie.Source).LireAsync(vente))!;
        Assert.Equal((true, "credit"), (retournable.Vente.ChequeImpaye, retournable.Vente.ModeAnnulation));
        await new RetoursClientSql(copie.Source).EnregistrerAsync(new RetourAEcrire(vente, $"V-ESSAI-{Donnees.Suivant()}", "Erreur", employe, employe,
            retournable.Vente.ModeAnnulation, 500m, null, "POSTE-ESSAI", [new LigneRetourAEcrire(ligne, lot, 1, DestinationRetour.Stock, 500m, [])],
            ReductionDette: 500m, ARendre: 0m));

        Assert.Equal(1000m, await D.LireAsync<decimal>("SELECT solde_credit FROM patient WHERE id = @p", ("p", patient)));
        Assert.Equal(1000m, await D.LireAsync<decimal>("SELECT reste FROM v_vente_credit WHERE vente_id = @v", ("v", vente)));
    }
}
