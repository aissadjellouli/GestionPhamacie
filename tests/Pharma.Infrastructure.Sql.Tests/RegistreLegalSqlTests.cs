using Pharma.Application.Commun;
using Pharma.Application.Psychotropes;
using Pharma.Infrastructure.Lecture;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Script 250 (registre des psychotropes, décret 19-379) sur une vraie base créée depuis database/init/officine : chaque lecture de
/// RegistreLegalSql passe (colonnes, totaux de pagination), les écritures se font avec leur journal dans la même transaction,
/// les tables en ajout seul refusent la modification, le n° de décharge se suit.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class RegistreLegalSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private static readonly DemandePage Premiere = new(1, 10);

    private static DateTimeOffset Local(int annee, int mois, int jour, int heure = 10)
        => new(TimeZoneInfo.ConvertTimeToUtc(new DateTime(annee, mois, jour, heure, 0, 0, DateTimeKind.Unspecified), TimeZoneInfo.Local), TimeSpan.Zero);

    private static JournalDansTransaction Journal(string action) => new(action, null, null, new Dictionary<string, object?>(), null);

    [FactSql]
    public async Task Chaque_lecture_passe_sur_une_base_neuve()
    {
        var sql = new RegistreLegalSql(copie.Source);
        await sql.IdentiteAsync();
        await sql.ParametresAsync();
        await sql.WilayaOfficineAsync();
        Assert.Empty((await sql.EditionsAsync(null, new(2030, 1, 1), new(2030, 12, 31), Premiere)).Lignes);
        await sql.ProduitsRisqueAvereAsync(null, false, Premiere);
        await sql.ProduitsRisqueAvereAsync("tramadol", true, Premiere);
        await sql.EcartsAsync(false, Premiere);
        await sql.SuiviDechargesAsync(false, Premiere);
        await sql.ReceptionsAsync(false, Premiere);
        await sql.SignalementsAsync(false, Premiere);
        await sql.CompteursAsync(new DateOnly(2030, 1, 1));
        var inventaire = await sql.InventaireTrimestrielAsync(2030, 1);
        Assert.Empty(inventaire.Lignes);
        Assert.Equal(24, await copie.Donnees.LireAsync<long>("SELECT count(*) FROM psychotrope_risque_avere"));
    }

    [FactSql]
    public async Task Annexes_12_et_13_et_jour_imprime_retire_du_rappel()
    {
        var d = copie.Donnees;
        var sql = new RegistreLegalSql(copie.Source);
        var utilisateur = await d.UtilisateurAsync();
        var produit = await d.ProduitAsync(psychotrope: true);
        var lot = await d.LotAsync(produit, quantite: 0);
        await d.InscrireRegistreAsync(lot, utilisateur, "entree", 5, 5, Local(2033, 3, 10));
        await d.InscrireRegistreAsync(lot, utilisateur, "sortie", 2, 3, Local(2033, 3, 10, 15));
        var jour = new DateOnly(2033, 3, 10);

        Assert.Single(await sql.EntreesAsync(jour, jour));
        var sortie = Assert.Single(await sql.SortiesAsync(jour, jour));
        Assert.Equal(2, sortie.Quantite);
        Assert.Contains(jour, await sql.JoursNonImprimesAsync(jour, jour));

        var id = await sql.EnregistrerEditionAsync(new EditionAEcrire(NaturesEditionLegale.Quotidienne, jour, jour, jour, null, 2, new string('a', 64), true,
            utilisateur, "POSTE-ESSAI"), Journal("registre_edition_legale"));
        Assert.DoesNotContain(jour, await sql.JoursNonImprimesAsync(jour, jour));
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);   // l'historique se filtre sur la date de l'édition, pas sur le jour imprimé
        Assert.Contains((await sql.EditionsAsync(null, aujourdhui.AddDays(-1), aujourdhui.AddDays(1), Premiere)).Lignes, e => e.Id == id && e.Poste == "POSTE-ESSAI");
        Assert.Equal(1, await d.LireAsync<long>("SELECT count(*) FROM journal_audit WHERE action = 'registre_edition_legale' AND utilisateur_id = @u", ("u", utilisateur)));

        // Ajout seul : une édition ne se modifie ni ne s'efface
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => d.LireAsync<long>("WITH x AS (DELETE FROM edition_registre_legal WHERE id = @i RETURNING id) SELECT count(*) FROM x", ("i", id)));
    }

    [FactSql]
    public async Task Identite_reglages_signalement_et_transmission_unique()
    {
        var d = copie.Donnees;
        var sql = new RegistreLegalSql(copie.Source);
        var utilisateur = await d.UtilisateurAsync();
        await sql.EnregistrerIdentiteAsync(new IdentiteReglementaire("AGR-ESSAI", "ORD-ESSAI"), utilisateur, Journal("identite_reglementaire_modifiee"));
        Assert.Equal("AGR-ESSAI", (await sql.IdentiteAsync()).NumeroAgrement);
        await sql.EnregistrerParametresAsync(new ParametresRegistreLegal(new DateOnly(2033, 1, 1), true), utilisateur, Journal("registre_legal_reglages"));
        Assert.True((await sql.ParametresAsync()).RecapitulatifMensuel);

        var id = await sql.CreerSignalementAsync(new SaisieSignalementDsp("falsification", "Ordonnance surchargée au stylo.", "A12", null, null, "Dr Essai", null),
            utilisateur, i => Journal("signalement_dsp_cree"));
        Assert.Contains((await sql.SignalementsAsync(true, Premiere)).Lignes, s => s.Id == id);
        await sql.NoterTransmissionAsync(id, new DateOnly(2033, 1, 2), "depot", utilisateur, Journal("signalement_dsp_transmis"));
        Assert.Equal(new DateOnly(2033, 1, 2), (await sql.SignalementAsync(id))!.TransmisLe);
        await Assert.ThrowsAnyAsync<Exception>(() => sql.NoterTransmissionAsync(id, new DateOnly(2033, 1, 3), "courrier", utilisateur, Journal("signalement_dsp_transmis")));
    }

    [FactSql]
    public async Task Inventaire_des_psychotropes_cree_une_fois_puis_ecart_justifie()
    {
        var d = copie.Donnees;
        var sql = new RegistreLegalSql(copie.Source);
        var utilisateur = await d.UtilisateurAsync();
        var produit = await d.ProduitAsync(psychotrope: true);
        await d.LotAsync(produit, quantite: 4);
        var premier = await sql.CreerInventairePsychotropesAsync(utilisateur);
        Assert.NotNull(premier);
        Assert.Equal(premier, await sql.CreerInventairePsychotropesAsync(utilisateur));   // comptage en cours repris

        var lot = await d.LotAsync(produit, quantite: 10);
        var inv = await d.InventaireAsync(utilisateur, (lot, 9));
        await d.LireAsync<long>("WITH x AS (UPDATE inventaire SET statut = 'termine', termine_le = now() WHERE id = @i RETURNING id) SELECT count(*) FROM x", ("i", inv.Id));
        var ecart = Assert.Single((await sql.EcartsAsync(true, new DemandePage(1, 200))).Lignes, e => e.LigneInventaireId == inv.Lignes[0]);
        Assert.Equal(-1, ecart.Ecart);
        await sql.JustifierEcartAsync(ecart.LigneInventaireId, "Casse constatée au rangement.", utilisateur, Journal("psychotrope_ecart_justifie"));
        Assert.Equal("Casse constatée au rangement.", (await sql.EcartAsync(ecart.LigneInventaireId))!.Justification);
    }
}
