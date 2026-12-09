using Pharma.Application.Caisse;
using Pharma.Domain.Commun;
using Pharma.Infrastructure.Caisse;
using Xunit.Abstractions;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>C7 et C8 : borne de 50 ventes en attente par poste (20 avant le 2026-12-09), tenue sous le verrou consultatif du poste.</summary>
[Trait("Categorie", "Sql")]
public sealed class VentesEnAttenteSqlTests(CopieSql copie, ITestOutputHelper sortie) : IClassFixture<CopieSql>
{
    private static string Cle(string poste) => "panier_attente:" + poste;

    private Task<long> EnvoyerAsync(string poste, long utilisateur) =>
        new VentesEnAttenteSql(copie.Source).EnregistrerAsync(poste, utilisateur, "Panier d'essai", 1, 10m, "{}", null, default, GererVentesEnAttente.MaxParPoste);

    [FactSql]
    public async Task C7_deux_envois_simultanes_a_une_place_de_la_borne_un_seul_passe()
    {
        sortie.WriteLine("Copie : " + copie.Nom);
        var poste = $"POSTE-ESSAI-{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        await copie.Donnees.PanierAttenteAsync(poste, utilisateur, GererVentesEnAttente.MaxParPoste - 1);
        await using var bloqueur = await Bloqueur.DemarrerAsync(copie);
        await bloqueur.VerrouConsultatifAsync(Cle(poste));

        var envoi1 = Task.Run(() => EnvoyerAsync(poste, utilisateur));
        var envoi2 = Task.Run(() => EnvoyerAsync(poste, utilisateur));
        await bloqueur.AttendreBloquesAsync(2);
        Assert.False(envoi1.IsCompleted || envoi2.IsCompleted, "un envoi aurait dû attendre le verrou du poste");
        await bloqueur.ValiderAsync();

        var issues = new List<Exception?>();
        foreach (var envoi in new[] { envoi1, envoi2 })
        {
            try { await envoi.WaitAsync(TimeSpan.FromSeconds(10)); issues.Add(null); }
            catch (RegleMetierException e) { issues.Add(e); }
        }
        Assert.Equal(1, issues.Count(e => e is null));
        var refus = Assert.Single(issues, e => e is not null);
        Assert.Equal(GererVentesEnAttente.MessageTropDAttente(GererVentesEnAttente.MaxParPoste), refus!.Message);
        Assert.Equal(GererVentesEnAttente.MaxParPoste, await copie.Donnees.NombrePaniersAsync(poste));
    }

    [FactSql]
    public async Task Cle_d_idempotence_une_seule_vente_en_attente_par_envoi_meme_simultane()
    {
        // Revue n° 17 (script 201) : réponse perdue puis nouvel essai, ou deux envois simultanés du même panier : une seule vente en attente
        var poste = $"POSTE-ESSAI-K{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var sql = new VentesEnAttenteSql(copie.Source);
        var cle = Guid.NewGuid();
        var envois = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
            sql.EnregistrerAsync(poste, utilisateur, "Panier d'essai", 1, 10m, "{}", null, default, GererVentesEnAttente.MaxParPoste, null, cle))));
        Assert.Single(envois.Distinct());
        Assert.Equal(envois[0], await sql.EnregistrerAsync(poste, utilisateur, "Panier d'essai", 1, 10m, "{}", null, default, GererVentesEnAttente.MaxParPoste, null, cle));
        Assert.Equal(1, await copie.Donnees.NombrePaniersAsync(poste));
        // Une autre clé : une seconde vente en attente
        await sql.EnregistrerAsync(poste, utilisateur, "Panier d'essai", 1, 10m, "{}", null, default, GererVentesEnAttente.MaxParPoste, null, Guid.NewGuid());
        Assert.Equal(2, await copie.Donnees.NombrePaniersAsync(poste));
    }

    [FactSql]
    public async Task C8_le_verrou_d_un_poste_ne_bloque_pas_un_autre_poste()
    {
        var posteA = $"POSTE-ESSAI-A{Donnees.Suivant()}";
        var posteB = $"POSTE-ESSAI-B{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        await using var bloqueur = await Bloqueur.DemarrerAsync(copie);
        await bloqueur.VerrouConsultatifAsync(Cle(posteA));

        var id = await EnvoyerAsync(posteB, utilisateur).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(id > 0);
        Assert.Equal(1, await copie.Donnees.NombrePaniersAsync(posteB));
        Assert.Equal(0, await copie.Donnees.NombrePaniersAsync(posteA));
        await bloqueur.ValiderAsync();
    }

    [FactSql]
    public async Task Annulation_depuis_un_autre_poste_sauf_pendant_une_reprise()
    {
        var posteA = $"POSTE-ESSAI-A{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var sql = new VentesEnAttenteSql(copie.Source);
        var id = await sql.EnregistrerAsync(posteA, utilisateur, "Panier d'essai", 1, 10m, "{}", null);
        await sql.ReprendreAsync(id, "POSTE-ESSAI-AUTRE", TimeSpan.FromMinutes(15));
        Assert.Null(await sql.SupprimerAsync(id, "POSTE-ESSAI-AUTRE"));   // reprise en cours : pas d'annulation
        Assert.True(await sql.EnregistrerAsync("POSTE-ESSAI-AUTRE", utilisateur, "x", 1, 10m, "{}", null, default, 20, repriseDe: id) == id);
        Assert.Equal(10m, await sql.SupprimerAsync(id, "POSTE-ESSAI-TROISIEME"));
        Assert.Null(await sql.SupprimerAsync(id, posteA));
    }

    [FactSql]
    public async Task Vente_mise_en_attente_sur_un_poste_listee_partout_et_reprise_une_seule_fois_depuis_un_autre()
    {
        // Décision du titulaire (2026-11-29) : reprise depuis n'importe quel poste
        var posteA = $"POSTE-ESSAI-A{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var sql = new VentesEnAttenteSql(copie.Source);
        var id = await sql.EnregistrerAsync(posteA, utilisateur, "Panier d'essai", 1, 10m, "{\"x\":1}", null);

        Assert.Equal(posteA, (await sql.ListerToutesAsync()).Single(v => v.Id == id).Poste);
        Assert.Null((await sql.ListerToutesAsync()).Single(v => v.Id == id).RepriseSur);
        // Scripts 176 et 177 : reprise = réservation (en cours sur B, avec l'heure de la reprise ; ni reprise ni abandon pendant ce temps)
        var posteB = $"POSTE-ESSAI-B{Donnees.Suivant()}";
        Assert.Equal("{\"x\": 1}", await sql.ReprendreAsync(id, posteB, TimeSpan.FromMinutes(15)));
        Assert.Null(await sql.ReprendreAsync(id, posteA, TimeSpan.FromMinutes(15)));
        var enCours = (await sql.ListerToutesAsync()).Single(v => v.Id == id);
        Assert.Equal(posteB, enCours.RepriseSur);
        Assert.NotNull(enCours.RepriseDepuis);
        Assert.Null(await sql.SupprimerAsync(id, posteA));
        Assert.True(await sql.ProlongerAsync(id, posteB, TimeSpan.FromMinutes(15)));
        Assert.False(await sql.ProlongerAsync(id, posteA, TimeSpan.FromMinutes(15)));
        // Encaissée (ou annulée) par le poste qui la tient : supprimée pour de bon
        Assert.Null(await sql.TerminerAsync(id, posteA));
        Assert.NotNull(await sql.TerminerAsync(id, posteB));
        Assert.Equal(0, await copie.Donnees.NombrePaniersAsync(posteA));
    }

    [FactSql]
    public async Task Vente_reprise_remise_en_attente_revient_partout_sur_la_meme_ligne_nom_et_heure_d_origine_gardes()
    {
        var posteA = $"POSTE-ESSAI-A{Donnees.Suivant()}";
        var posteB = $"POSTE-ESSAI-B{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var sql = new VentesEnAttenteSql(copie.Source);
        var id = await sql.EnregistrerAsync(posteA, utilisateur, "Patient d'essai", 1, 10m, "{\"x\":1}", null);
        var avant = (await sql.ListerToutesAsync()).Single(v => v.Id == id);
        await sql.ReprendreAsync(id, posteB, TimeSpan.FromMinutes(15));

        Assert.Equal(id, await sql.EnregistrerAsync(posteB, utilisateur, "Vente de 10:42", 2, 20m, "{\"x\":2}", null, default, 20, repriseDe: id));
        var apres = (await sql.ListerToutesAsync()).Single(v => v.Id == id);
        Assert.Equal((avant.Libelle, avant.CreeLe, posteB, 2, 20m), (apres.Libelle, apres.CreeLe, apres.Poste, apres.Lignes, apres.Total));
        Assert.Equal("{\"x\": 2}", await sql.ReprendreAsync(id, posteA, TimeSpan.FromMinutes(15)));
        Assert.NotNull(await sql.TerminerAsync(id, posteA));
    }

    [FactSql]
    public async Task Reservation_passee_poste_ferme_ou_plante_la_vente_revient_partout_telle_qu_elle_etait()
    {
        var posteA = $"POSTE-ESSAI-A{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var sql = new VentesEnAttenteSql(copie.Source);
        var id = await sql.EnregistrerAsync(posteA, utilisateur, "Patient d'essai", 1, 10m, "{\"x\":1}", null);
        // Réservation déjà passée (durée négative) : la vente est de nouveau visible et se reprend ailleurs, contenu d'origine
        await sql.ReprendreAsync(id, "POSTE-ESSAI-PLANTE", TimeSpan.FromMinutes(-1));
        Assert.Null((await sql.ListerToutesAsync()).Single(v => v.Id == id).RepriseSur);
        Assert.Equal("{\"x\": 1}", await sql.ReprendreAsync(id, posteA, TimeSpan.FromMinutes(15)));
        Assert.NotNull(await sql.TerminerAsync(id, posteA));
    }

    [FactSql]
    public async Task Vente_reprise_encaissee_supprimee_dans_la_transaction_et_refusee_si_un_autre_poste_la_tient()
    {
        // Revue : la vente reprise ne doit jamais revenir dans la liste après son encaissement (suppression dans la transaction de la vente)
        var posteA = $"POSTE-ESSAI-A{Donnees.Suivant()}";
        var posteB = $"POSTE-ESSAI-B{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var sql = new VentesEnAttenteSql(copie.Source);
        var id = await sql.EnregistrerAsync(posteA, utilisateur, "Patient d'essai", 1, 10m, "{\"x\":1}", null);
        // Réservation de A passée, puis reprise par B : A ne peut plus l'encaisser
        await sql.ReprendreAsync(id, posteA, TimeSpan.FromMinutes(-1));
        await sql.ReprendreAsync(id, posteB, TimeSpan.FromMinutes(15));

        await using (var cx = await copie.Source.OpenConnectionAsync())
        await using (var tx = await cx.BeginTransactionAsync())
        {
            var refus = await Assert.ThrowsAsync<RegleMetierException>(() => VentesEcritureSql.TerminerRepriseAsync(cx, tx, id, posteA, default));
            Assert.Equal(VentesEcritureSql.MessageRepriseAilleurs, refus.Message);
        }
        await using (var cx = await copie.Source.OpenConnectionAsync())
        await using (var tx = await cx.BeginTransactionAsync())
        {
            await VentesEcritureSql.TerminerRepriseAsync(cx, tx, id, posteB, default);
            await tx.CommitAsync();
        }
        Assert.DoesNotContain(await sql.ListerToutesAsync(), v => v.Id == id);
        // Déjà supprimée (nouvel essai) : rien à faire, pas d'erreur
        await using (var cx = await copie.Source.OpenConnectionAsync())
        await using (var tx = await cx.BeginTransactionAsync())
            await VentesEcritureSql.TerminerRepriseAsync(cx, tx, id, posteB, default);
    }

    [FactSql]
    public async Task Liberer_seulement_une_reservation_en_cours_du_poste_tenant_puis_libre_partout()
    {
        // « Libérer » (titulaire, 2026-11-29) : la réservation levée, la vente se reprend ailleurs ; heure de reprise effacée
        var posteA = $"POSTE-ESSAI-A{Donnees.Suivant()}";
        var posteB = $"POSTE-ESSAI-B{Donnees.Suivant()}";
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        var sql = new VentesEnAttenteSql(copie.Source);
        var id = await sql.EnregistrerAsync(posteA, utilisateur, "Patient d'essai", 1, 10m, "{\"x\":1}", null);
        Assert.Null(await sql.LibererAsync(id, posteB));                 // pas reprise : rien à libérer
        await sql.ReprendreAsync(id, posteB, TimeSpan.FromMinutes(15));
        Assert.Null(await sql.LibererAsync(id, posteA));                 // un autre poste que celui qui la tient : refus
        Assert.Equal(10m, await sql.LibererAsync(id, posteB));
        var libre = (await sql.ListerToutesAsync()).Single(v => v.Id == id);
        Assert.Equal((null, (DateTime?)null), (libre.RepriseSur, libre.RepriseDepuis));
        // Le poste B (planté) ne la tient plus : sa remise en attente crée une nouvelle vente, rien n'est perdu
        Assert.False(await sql.ProlongerAsync(id, posteB, TimeSpan.FromMinutes(15)));
        Assert.Equal("{\"x\": 1}", await sql.ReprendreAsync(id, posteA, TimeSpan.FromMinutes(15)));
        Assert.NotNull(await sql.TerminerAsync(id, posteA));
    }
}
