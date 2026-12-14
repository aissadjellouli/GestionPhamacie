using Pharma.Application.Factures;
using Pharma.Domain.Commun;
using Pharma.Domain.Factures;
using Pharma.Infrastructure.Factures;
using Xunit.Abstractions;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>Lot 4 : remplacement (2026-12-13 : plus de correction sous le même numéro) et sélection des factures clients (FacturesSql) sur une copie PostgreSQL (F1 à F5).</summary>
[Trait("Categorie", "Sql")]
public sealed class FacturesSqlTests(CopieSql copie, ITestOutputHelper sortie) : IClassFixture<CopieSql>
{
    private Donnees D => copie.Donnees;

    /// <summary>Contenu de correction : une ligne libre du TTC voulu, date de facture et échéance au jour donné.</summary>
    /// Le patient est celui de la facture rejetée (une facture « patient » exige son patient).
    private FactureAEcrire Correction(decimal ttc, long utilisateur, DateOnly date)
        => new("facture", Destinataire.Patient, patientRejetee, null, null, "Patient Essai", null, date, null, null, new Totaux(ttc, 0m, ttc), 0m,
            [new LigneFacture(null, null, "libre", "Ligne corrigée d'essai", 1m, ttc, 0m, ttc)], null, null, "Correction d'essai", utilisateur, date);

    private long? patientRejetee;

    private async Task<(long Id, string Numero, long Utilisateur)> RejeteeAsync(decimal ttc = 100m, decimal? avoir = null, decimal? reglement = null, DateOnly? date = null)
    {
        sortie.WriteLine($"Copie : {copie.Nom}");
        var u = await D.UtilisateurAsync();
        var (id, numero) = await D.FactureAsync(ttc, u, statut: "rejetee", date: date);
        patientRejetee = await D.LireAsync<long>("SELECT patient_id FROM facture_client WHERE id = @id", ("id", id));
        if (avoir is { } a) await D.AvoirAsync(id, a, u);
        if (reglement is { } r) await D.ReglementAsync(id, r, u);
        return (id, numero, u);
    }

    private async Task AssertInchangeeAsync(long id, decimal ttc)
    {
        Assert.Equal(1, await D.LireAsync<int>("SELECT version FROM facture_client WHERE id = @id", ("id", id)));
        Assert.Equal("rejetee", await D.LireAsync<string>("SELECT statut FROM facture_client WHERE id = @id", ("id", id)));
        Assert.Equal(ttc, await D.LireAsync<decimal>("SELECT montant_ttc FROM facture_client WHERE id = @id", ("id", id)));
        Assert.Equal(1, await D.LireAsync<long>("SELECT count(*) FROM facture_client_ligne WHERE facture_id = @id AND designation = 'Ligne libre d''essai'", ("id", id)));
        Assert.Equal(1, await D.LireAsync<long>("SELECT count(*) FROM facture_client_ligne WHERE facture_id = @id", ("id", id)));
        Assert.Equal(0, await D.LireAsync<long>("SELECT count(*) FROM facture_client_version WHERE facture_id = @id", ("id", id)));
    }

    // 2026-12-13 (décret 05-468 art. 10) : une facture rejetée ne se corrige plus sous le même numéro ; elle se remplace par une nouvelle
    // facture. Règlements et avoirs restent attachés à l'ancienne (rien n'est réécrit) ; leur montant hors part dette est reporté sur la
    // nouvelle en « déjà payé ».
    [FactSql]
    public async Task F1_remplacement_sous_avoirs_plus_reglements_refuse_et_egal_accepte_avec_report()
    {
        var (id, _, u) = await RejeteeAsync(100m, avoir: 30m, reglement: 50m);
        var sql = new FacturesSql(copie.Source);
        var jour = new DateOnly(2026, 6, 20);
        var avant = await D.LireAsync<long>("SELECT count(*) FROM facture_client");

        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => sql.EmettreAsync(Correction(79.99m, u, jour), id, CancellationToken.None));
        Assert.Equal(FacturesSql.MessageRemplacementInferieur, refus.Message);
        Assert.Equal(avant, await D.LireAsync<long>("SELECT count(*) FROM facture_client"));
        await AssertInchangeeAsync(id, 100m);

        var (nouvelle, numero) = await sql.EmettreAsync(Correction(80.00m, u, jour), id, CancellationToken.None);

        Assert.NotEqual(id, nouvelle);
        Assert.Equal("remplacee", await D.LireAsync<string>("SELECT statut FROM facture_client WHERE id = @id", ("id", id)));
        Assert.Equal(nouvelle, await D.LireAsync<long>("SELECT remplacee_par FROM facture_client WHERE id = @id", ("id", id)));
        Assert.Equal(80.00m, await D.LireAsync<decimal>("SELECT deja_paye FROM facture_client WHERE id = @id", ("id", nouvelle)));
        Assert.Equal(0m, await D.LireAsync<decimal>("SELECT reste FROM v_facture_client WHERE id = @id", ("id", nouvelle)));
        Assert.Contains("règlements et avoirs de la facture remplacée", await D.LireAsync<string>("SELECT commentaire FROM facture_client WHERE id = @id", ("id", nouvelle)));
        // Règlements et avoir toujours attachés à l'ancienne, lisible
        Assert.Equal(50m, await D.LireAsync<decimal>("SELECT sum(montant) FROM reglement_facture_client WHERE facture_id = @id", ("id", id)));
        Assert.Equal(1, await D.LireAsync<long>("SELECT count(*) FROM facture_client WHERE facture_origine_id = @id AND type = 'avoir'", ("id", id)));
        Assert.Equal(0, await D.LireAsync<long>("SELECT count(*) FROM facture_client_version WHERE facture_id = @id", ("id", id)));
        Assert.NotNull(numero);
    }

    [FactSql]
    public async Task F5_remplacement_d_une_facture_rejetee_deja_reglee_en_partie_garde_le_reglement_et_reporte_le_montant()
    {
        var (id, _, u) = await RejeteeAsync(100m, reglement: 40m);
        var sql = new FacturesSql(copie.Source);
        var jour = new DateOnly(2026, 6, 20);

        var (nouvelle, _) = await sql.EmettreAsync(Correction(100m, u, jour), id, CancellationToken.None);

        Assert.Equal("remplacee", await D.LireAsync<string>("SELECT statut FROM facture_client WHERE id = @id", ("id", id)));
        Assert.Equal(40m, await D.LireAsync<decimal>("SELECT deja_paye FROM facture_client WHERE id = @id", ("id", nouvelle)));
        Assert.Equal(60m, await D.LireAsync<decimal>("SELECT reste FROM v_facture_client WHERE id = @id", ("id", nouvelle)));
        Assert.Equal(40m, await D.LireAsync<decimal>("SELECT sum(montant) FROM reglement_facture_client WHERE facture_id = @id", ("id", id)));
    }

    [FactSql]
    public async Task F2_correction_sous_le_meme_numero_toujours_refusee_et_rien_n_est_ecrit()
    {
        var (id, _, u) = await RejeteeAsync(100m, date: new DateOnly(2026, 6, 15));
        var sql = new FacturesSql(copie.Source);

        var refus = await Assert.ThrowsAsync<RegleMetierException>(
            () => sql.CorrigerAsync(id, Correction(100m, u, new DateOnly(2026, 12, 31)), null, CancellationToken.None));
        Assert.Equal(Pharma.Application.Factures.Facturation.MessageCorrectionInterdite, refus.Message);
        await AssertInchangeeAsync(id, 100m);
        // La base refuse aussi toute nouvelle version (script 246)
        var ex = await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => D.LireAsync<int>(
            "INSERT INTO facture_client_version (facture_id, version, contenu, utilisateur_id) VALUES (@id, 1, '{}'::jsonb, @u) RETURNING version", ("id", id), ("u", u)));
        Assert.Equal("P0001", ex.SqlState);
    }

    // Verrou de l'ancienne facture dans une requête, sommes relues dans la suivante : un règlement validé pendant l'attente du verrou
    // (l'encaissement de TresorerieSql verrouille la facture sans la modifier) est vu, et le remplacement à 60 (< 90 couverts) est refusé.
    [FactSql]
    public async Task F3_reglement_ajoute_pendant_l_attente_du_verrou_fait_refuser_le_remplacement()
    {
        var (id, _, u) = await RejeteeAsync(100m, reglement: 50m);
        var sql = new FacturesSql(copie.Source);
        await using var bloqueur = await Bloqueur.DemarrerAsync(copie);
        await bloqueur.ExecuterAsync("SELECT id FROM facture_client WHERE id = @id FOR UPDATE", ("id", id));

        var remplacement = Task.Run(() => sql.EmettreAsync(Correction(60m, u, new DateOnly(2026, 6, 20)), id, CancellationToken.None));
        await bloqueur.AttendreBloquesAsync(1, TimeSpan.FromSeconds(5));
        Assert.False(remplacement.IsCompleted, "le remplacement aurait dû attendre le verrou de la facture");
        await bloqueur.ExecuterAsync(Donnees.SqlReglementFacture, ("montant", 40m), ("utilisateur", u), ("facture", id));
        await bloqueur.ValiderAsync();

        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => remplacement.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(FacturesSql.MessageRemplacementInferieur, refus.Message);
        await AssertInchangeeAsync(id, 100m);
        Assert.Equal(90m, await D.LireAsync<decimal>("SELECT sum(montant) FROM reglement_facture_client WHERE facture_id = @id", ("id", id)));
    }

    [FactSql]
    public async Task F4_AEncaisserParIds_ne_renvoie_que_la_facture_due()
    {
        sortie.WriteLine($"Copie : {copie.Nom}");
        var u = await D.UtilisateurAsync();
        var (due, _) = await D.FactureAsync(100m, u);
        var (soldee, _) = await D.FactureAsync(100m, u);
        await D.ReglementAsync(soldee, 100m, u);
        var (remplacee, _) = await D.FactureAsync(100m, u, statut: "remplacee");
        var (horsSuivi, _) = await D.FactureAsync(100m, u, horsSuivi: true);
        var (origine, _) = await D.FactureAsync(100m, u);
        var avoir = await D.AvoirAsync(origine, 20m, u);
        var inexistant = await D.LireAsync<long>("SELECT max(id) + 99999 FROM facture_client");
        var sql = new FacturesSql(copie.Source);

        var liste = await sql.AEncaisserParIdsAsync([due, soldee, remplacee, horsSuivi, avoir, inexistant], CancellationToken.None);

        Assert.Equal([due], liste.Select(f => f.Id).ToArray());
        Assert.Equal(100m, liste[0].Reste);
        Assert.Empty(await sql.AEncaisserParIdsAsync([], CancellationToken.None));
        Assert.Equal([origine], (await sql.AEncaisserParIdsAsync([origine, avoir], CancellationToken.None)).Select(f => f.Id).ToArray());
    }
}
