using Pharma.Application.Commun;
using Pharma.Application.Tresorerie;
using Pharma.Infrastructure.Tresorerie;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Chèques reçus à remettre (TresorerieSql.ChequesARemettreAsync) sur une vraie base : pagination, filtres (jours de réception, texte sur le
/// patient ou l'origine) et montant de tout le filtre ; sélection du poste relue en base (ChequesChoisisAsync).
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class ChequesARemettreSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private Donnees D => copie.Donnees;

    // Encaissement de dette par chèque, reçu un jour ancien : aucun autre chèque de la copie ne tombe dans ces jours
    private Task<long> ChequeAsync(long patient, decimal montant, string recuLe) => D.LireAsync<long>(
        // Script 258 : n°, banque, date et tireur obligatoires pour un chèque
        """
        INSERT INTO paiement (patient_id, mode, montant, cree_le, cheque_numero, cheque_banque, cheque_date, cheque_tireur)
        VALUES (@p, 'cheque', @m, @d::timestamptz, '0001', 'BNA', @d::date, 'Tireur essai') RETURNING id
        """,
        ("p", patient), ("m", montant), ("d", recuLe));

    [FactSql]
    public async Task Les_cheques_sont_pagines_et_filtres_par_la_base_et_le_montant_porte_sur_tout_le_filtre()
    {
        var (alpha, beta) = (await D.PatientAsync(), await D.PatientAsync());
        var nomBeta = await D.LireAsync<string>("SELECT nom FROM patient WHERE id = @id", ("id", beta));
        var c1 = await ChequeAsync(alpha, 100m, "2001-03-10 09:00");
        var c2 = await ChequeAsync(alpha, 200m, "2001-03-10 15:00");
        var c3 = await ChequeAsync(beta, 400m, "2001-03-11 10:00");
        await ChequeAsync(beta, 800m, "2001-03-20 10:00");   // hors des jours demandés

        var sql = new TresorerieSql(copie.Source);
        var (du, au) = (new DateOnly(2001, 3, 10), new DateOnly(2001, 3, 11));

        // Du plus ancien au plus récent ; total et montant de tout le filtre, pas de la seule page
        var p1 = await sql.ChequesARemettreAsync(new FiltreCheques(null, du, au), new DemandePage(1, 2));
        Assert.Equal((3, 1, 2, 700m), (p1.Page.Total, p1.Page.Numero, p1.Page.Taille, p1.Montant));
        Assert.Equal([c1, c2], p1.Page.Lignes.Select(c => c.PaiementId));
        Assert.Equal(("Encaissement de dette", alpha, 100m), (p1.Page.Lignes[0].Origine, p1.Page.Lignes[0].PatientId, p1.Page.Lignes[0].Montant));
        var p2 = await sql.ChequesARemettreAsync(new FiltreCheques(null, du, au), new DemandePage(2, 2));
        Assert.Equal([c3], p2.Page.Lignes.Select(c => c.PaiementId));
        // Page au-delà de la fin : ramenée à la dernière
        var loin = await sql.ChequesARemettreAsync(new FiltreCheques(null, du, au), new DemandePage(9, 2));
        Assert.Equal((2, c3), (loin.Page.Numero, loin.Page.Lignes.Single().PaiementId));

        // Un seul jour : bornes comprises
        var jour = await sql.ChequesARemettreAsync(new FiltreCheques(null, du, du), new DemandePage(1, 20));
        Assert.Equal((2, 300m), (jour.Page.Total, jour.Montant));

        // Texte : nom du patient, sans tenir compte de la casse ; « % » et « _ » sont cherchés tels quels
        var parNom = await sql.ChequesARemettreAsync(new FiltreCheques(nomBeta.ToUpperInvariant(), du, au), new DemandePage(1, 20));
        Assert.Equal([c3], parNom.Page.Lignes.Select(c => c.PaiementId));
        var parOrigine = await sql.ChequesARemettreAsync(new FiltreCheques("encaissement de dette", du, au), new DemandePage(1, 20));
        Assert.Equal(3, parOrigine.Page.Total);
        var rien = await sql.ChequesARemettreAsync(new FiltreCheques("%", du, au), new DemandePage(1, 20));
        Assert.Equal((0, 0m), (rien.Page.Total, rien.Montant));
        Assert.Empty(rien.Page.Lignes);
    }

    [FactSql]
    public async Task La_selection_relue_ne_garde_que_les_cheques_encore_a_remettre()
    {
        var patient = await D.PatientAsync();
        var c1 = await ChequeAsync(patient, 150m, "2001-04-02 09:00");
        var c2 = await ChequeAsync(patient, 250m, "2001-04-02 10:00");
        var especes = await D.LireAsync<long>("INSERT INTO paiement (patient_id, mode, montant) VALUES (@p, 'especes', 50) RETURNING id", ("p", patient));

        var sql = new TresorerieSql(copie.Source);
        var avant = await sql.AVerserAsync();
        var choisis = await sql.ChequesChoisisAsync([c2, c1, especes, long.MaxValue]);
        Assert.Equal([new ChequeChoisi(c1, 150m), new ChequeChoisi(c2, 250m)], choisis);
        Assert.True(avant.ChequesEnAttente >= 2);
    }
}
