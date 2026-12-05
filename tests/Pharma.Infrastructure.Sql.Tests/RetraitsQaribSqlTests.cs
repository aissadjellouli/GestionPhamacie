using Npgsql;
using Pharma.Application.Patients.Qarib;
using Pharma.Infrastructure.Patients.Qarib;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Tracodex Qarib, lot E3 (table patient_retrait_local, script 212) : file de rattrapage de l'encaissement d'un retrait. La référence envoyée au central est le numéro du ticket,
/// une réservation ne s'encaisse qu'une fois (contrainte), une ligne envoyée sort de la file, un échec compte une tentative, un refus final du central reste lisible.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class RetraitsQaribSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private const string InsertionDeLaVente = "INSERT INTO patient_retrait_local (reservation_id, vente_id, utilisateur_id) VALUES ($1, $2, $3)";   // texte de VentesEcritureSql

    private async Task<long> RetraitAsync(string reservation, long vente, long utilisateur)
    {
        await using var cmd = copie.Verif.CreateCommand(InsertionDeLaVente + " RETURNING id");
        cmd.Parameters.AddWithValue(reservation);
        cmd.Parameters.AddWithValue(vente);
        cmd.Parameters.AddWithValue(utilisateur);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task<(DateTime? Envoye, int Tentatives, string? Erreur)> EtatAsync(long id)
    {
        await using var cmd = copie.Verif.CreateCommand("SELECT envoye_le, tentatives, derniere_erreur FROM patient_retrait_local WHERE id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        return (r.IsDBNull(0) ? null : r.GetDateTime(0), r.GetInt32(1), r.IsDBNull(2) ? null : r.GetString(2));
    }

    [FactSql]
    public async Task La_file_rend_la_reference_de_la_vente_et_se_vide_quand_le_central_est_prevenu()
    {
        var sql = new RetraitsQaribSql(copie.Source);
        var u = await copie.Donnees.UtilisateurAsync();
        var vente = await copie.Donnees.VenteValideeAsync(u);
        var numero = (string)(await copie.Donnees.LireAsync<string>("SELECT numero FROM vente WHERE id = @v", ("v", vente)))!;
        var id = await RetraitAsync("0b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b11", vente, u);

        var liste = await sql.ListerAEnvoyerAsync(10);
        var l = Assert.Single(liste, x => x.Id == id);
        Assert.Equal(("0b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b11", numero, u, 0), (l.ReservationId, l.Reference, l.UtilisateurId, l.Tentatives));
        Assert.True(RegleRetraitQarib.ReferenceValide(l.Reference), "le numéro du ticket est une référence acceptée par le central");

        await sql.MarquerEnvoyeAsync(id, "ok");
        var (envoye, tentatives, erreur) = await EtatAsync(id);
        Assert.NotNull(envoye);
        Assert.Equal((1, (string?)null), (tentatives, erreur));
        Assert.DoesNotContain(await sql.ListerAEnvoyerAsync(10), x => x.Id == id);
    }

    [FactSql]
    public async Task Un_echec_compte_une_tentative_et_la_ligne_reste_en_file()
    {
        var sql = new RetraitsQaribSql(copie.Source);
        var u = await copie.Donnees.UtilisateurAsync();
        var id = await RetraitAsync("1b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b12", await copie.Donnees.VenteValideeAsync(u), u);
        var avant = await sql.CompterAEnvoyerAsync();
        await sql.NoterEchecAsync(id, CentralVitrine_Injoignable);
        await sql.NoterEchecAsync(id, CentralVitrine_Injoignable);
        var (envoye, tentatives, erreur) = await EtatAsync(id);
        Assert.Null(envoye);
        Assert.Equal((2, CentralVitrine_Injoignable), (tentatives, erreur));
        Assert.Equal(avant, await sql.CompterAEnvoyerAsync());
        Assert.Contains(await sql.ListerAEnvoyerAsync(500), x => x.Id == id && x.Tentatives == 2);
    }

    private const string CentralVitrine_Injoignable = "injoignable";

    [FactSql]
    public async Task Un_refus_final_du_central_sort_de_la_file_et_reste_lisible()
    {
        var sql = new RetraitsQaribSql(copie.Source);
        var u = await copie.Donnees.UtilisateurAsync();
        var id = await RetraitAsync("2b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b13", await copie.Donnees.VenteValideeAsync(u), u);
        await sql.MarquerEnvoyeAsync(id, "expiree");
        var (envoye, _, erreur) = await EtatAsync(id);
        Assert.NotNull(envoye);
        Assert.Equal("central : expiree", erreur);
        // Marqué deux fois : la première réponse reste (aucune réécriture)
        await sql.MarquerEnvoyeAsync(id, "ok");
        Assert.Equal("central : expiree", (await EtatAsync(id)).Erreur);
    }

    [FactSql]
    public async Task Une_reservation_ne_s_encaisse_qu_une_fois_et_la_base_refuse_les_formes_douteuses()
    {
        var u = await copie.Donnees.UtilisateurAsync();
        var v1 = await copie.Donnees.VenteValideeAsync(u);
        var v2 = await copie.Donnees.VenteValideeAsync(u);
        await RetraitAsync("3b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b14", v1, u);
        var doublon = await Assert.ThrowsAsync<PostgresException>(() => RetraitAsync("3b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b14", v2, u));
        Assert.Equal(("23505", "uq_patient_retrait_local_reservation"), (doublon.SqlState, doublon.ConstraintName));   // repris par VentesEcritureSql en message clair
        var forme = await Assert.ThrowsAsync<PostgresException>(() => RetraitAsync("pas un identifiant;", v2, u));
        Assert.Equal("23514", forme.SqlState);
    }

    [FactSql]
    public async Task La_lecture_respecte_la_limite_et_l_ordre_d_encaissement()
    {
        var sql = new RetraitsQaribSql(copie.Source);
        var u = await copie.Donnees.UtilisateurAsync();
        var a = await RetraitAsync("4b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b15", await copie.Donnees.VenteValideeAsync(u), u);
        var b = await RetraitAsync("5b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b16", await copie.Donnees.VenteValideeAsync(u), u);
        var deux = await sql.ListerAEnvoyerAsync(2);
        Assert.True(deux.Count <= 2);
        var tous = (await sql.ListerAEnvoyerAsync(500)).Select(x => x.Id).ToList();
        Assert.True(tous.IndexOf(a) < tous.IndexOf(b), "le plus ancien d'abord");
    }
}
