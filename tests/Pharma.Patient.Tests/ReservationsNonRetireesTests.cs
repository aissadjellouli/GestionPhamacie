using System.Text.Json;
using Pharma.Patient.Api;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Ordonnances;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Tests;

/// <summary>
/// Réservations non retirées (script qarib 004, ticket de préparation, 2026-12-05) : le central compte et décide, le service patient applique : message « annulée : non retirée »,
/// rappel à l'ordre, suspension des réservations gardée sous l'empreinte du numéro (le compte reste ouvert), ordonnance refusée jusqu'à la fin, motif de vue « non_retiree »,
/// textes en trois langues, entretien. Rien n'est compté ici : le compteur des refus d'ordonnance reste intact.
/// </summary>
public class ReservationsNonRetireesTests(FixtureBase fixture) : IClassFixture<FixtureBase>
{
    private Contexte Ctx() => fixture.Nouveau(AideOrdonnances.Options());

    private static EvenementNonRetireeV1 Evt(string pseudonyme, string suite, int nombre = 1, int restants = 4, DateTimeOffset? fin = null, DateTimeOffset? le = null) =>
        new(AideRelais.Id(), pseudonyme, suite, nombre, restants, fin, le ?? DateTimeOffset.UtcNow);

    private static MessageRendu Message(VueCompte v, string type) => v.Messages.Single(m => m.Type == type);

    [FactBase]
    public async Task Une_reservation_non_retiree_sans_suite_dit_simplement_au_patient_qu_elle_est_annulee()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        Assert.Equal("ok", (await ctx.EvenementAsync(Evt(s.Pseudonyme, "aucune"))).Statut);
        var vue = await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default);
        Assert.Equal("Réservation annulée : vous n'êtes pas venu la retirer.", Message(vue, "non_retiree").Texte);
        Assert.DoesNotContain(vue.Messages, m => m.Type is "rappel_non_retiree" or "reservations_suspendues");
        Assert.Null(vue.ReservationsSuspenduesJusquau);
        Assert.Equal("actif", vue.Etat);
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM suspension_reservation s JOIN compte c ON c.telephone_hmac = s.telephone_hmac WHERE c.id = @c", ("c", s.CompteId)));
        Assert.Equal(0L, ctx.Fixture.Base.Scalaire<long>("SELECT count(*) FROM refus_compte r JOIN compte c ON c.telephone_hmac = r.telephone_hmac WHERE c.id = @c", ("c", s.CompteId)));   // jamais un refus
    }

    [FactBase]
    public async Task Le_rappel_a_l_ordre_donne_le_nombre_de_reservations_restantes_en_trois_langues()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        await ctx.EvenementAsync(Evt(s.Pseudonyme, "rappel", nombre: 3, restants: 2));
        var vue = await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default);
        var rappel = Message(vue, "rappel_non_retiree");
        Assert.Equal(2, rappel.Restant);
        Assert.Contains("encore 2 réservation non retirée", rappel.Texte);
        Assert.NotNull(Message(vue, "non_retiree"));
        Assert.Contains("2", Textes.Message(new LigneMessage("rappel_non_retiree", null, 2, null, DateTimeOffset.UtcNow), "ar"));
        Assert.Contains("2 more uncollected reservation", Textes.Message(new LigneMessage("rappel_non_retiree", null, 2, null, DateTimeOffset.UtcNow), "en"));
        Assert.Null(vue.ReservationsSuspenduesJusquau);   // le rappel ne suspend rien
    }

    [FactBase]
    public async Task La_suspension_garde_le_compte_ouvert_refuse_les_ordonnances_jusqu_a_sa_fin_puis_les_accepte()
    {
        var ctx = Ctx();
        var o = ctx.Officine();
        var s = await ctx.ActifAsync();
        var fin = ctx.Maintenant().AddDays(30);
        Assert.Equal("ok", (await ctx.EvenementAsync(Evt(s.Pseudonyme, "suspension", nombre: 5, restants: 0, fin: fin))).Statut);
        var vue = await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default);
        Assert.Equal("actif", vue.Etat);   // le compte reste ouvert
        Assert.Equal(Textes.HeureAlgerie(fin).ToUnixTimeSeconds(), vue.ReservationsSuspenduesJusquau!.Value.ToUnixTimeSeconds());
        var m = Message(vue, "reservations_suspendues");
        Assert.Contains("Vos réservations sont suspendues jusqu'au " + Textes.HeureAlgerie(fin).ToString("yyyy-MM-dd"), m.Texte);
        Assert.Equal(1L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM suspension_reservation s JOIN compte c ON c.telephone_hmac = s.telephone_hmac WHERE c.id = @c", ("c", s.CompteId)));

        // Plus d'ordonnance pour réservation : 403 « reservations_suspendues » avec la date de fin ; le compte, lui, n'est ni suspendu ni clos
        var refus = await ctx.Ordonnances.CreerAsync(await ctx.RechargerAsync(s), ctx.Demande(choix: o), default);
        Assert.Equal((403, "reservations_suspendues"), (refus.Erreur!.Statut, refus.Erreur.Code));
        Assert.Equal(fin.ToUnixTimeSeconds(), refus.Erreur.FinLe!.Value.ToUnixTimeSeconds());

        // La suspension tient au numéro : supprimer son compte et en rouvrir un n'y change rien (le numéro est libre, la suspension reste)
        var (cree, ancien, tel) = (await ctx.CreerAsync(activer: true, telephone: null));
        await ctx.Sanctions.EnregistrerNonRetireeAsync(ancien.Pseudonyme, "suspension", 0, ctx.Maintenant().AddDays(10), default);
        Assert.True((await ctx.Comptes.SupprimerAsync(await ctx.RechargerAsync(ancien), default)).Succes);
        var (_, neuf, _) = await ctx.CreerAsync(activer: true, telephone: tel);
        var encore = await ctx.Ordonnances.CreerAsync(await ctx.RechargerAsync(neuf), ctx.Demande(choix: o), default);
        Assert.Equal("reservations_suspendues", encore.Erreur!.Code);

        // Fin de la suspension : de nouveau acceptée
        ctx.Horloge.Avancer(TimeSpan.FromDays(31));
        var apres = await ctx.Ordonnances.CreerAsync(await ctx.RechargerAsync(s), ctx.Demande(choix: o), default);
        Assert.True(apres.Succes, apres.Erreur?.Code);
        Assert.Null((await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default)).ReservationsSuspenduesJusquau);
    }

    [FactBase]
    public async Task Une_suspension_rejouee_ou_envoyee_deux_fois_avec_la_meme_fin_ne_cree_qu_une_ligne_et_l_evenement_n_est_pas_rejoue()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var fin = ctx.Maintenant().AddDays(30);
        var e = Evt(s.Pseudonyme, "suspension", 5, 0, fin);
        Assert.Equal("ok", (await ctx.EvenementAsync(e)).Statut);
        Assert.Equal("ok", (await ctx.EvenementAsync(e)).Statut);                                  // même identifiant : pas rejoué
        Assert.Equal("ok", (await ctx.EvenementAsync(Evt(s.Pseudonyme, "suspension", 6, 0, fin))).Statut);   // autre identifiant, même fin
        Assert.Equal(1L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM suspension_reservation s JOIN compte c ON c.telephone_hmac = s.telephone_hmac WHERE c.id = @c", ("c", s.CompteId)));
        Assert.True((await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default)).Messages.Count(m => m.Type == "reservations_suspendues") >= 1);   // l'événement rejoué n'ajoute pas de message
    }

    [FactBase]
    public async Task Evenements_invalides_refuses_sans_rien_changer()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        Assert.Equal("pseudonyme_invalide", (await ctx.EvenementAsync(Evt("pas-un-pseudonyme", "aucune"))).Code);
        Assert.Equal("compte_inconnu", (await ctx.EvenementAsync(Evt(new string('a', 32), "aucune"))).Code);
        Assert.Equal("suite_inconnue", (await ctx.EvenementAsync(Evt(s.Pseudonyme, "bannissement"))).Code);
        Assert.Equal("suite_inconnue", (await ctx.EvenementAsync(Evt(s.Pseudonyme, "suspension", fin: null))).Code);   // suspension sans fin : refusée
        var vue = await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default);
        Assert.Empty(vue.Messages);
        Assert.Equal("actif", vue.Etat);
    }

    [FactBase]
    public async Task L_etat_non_retiree_d_un_dossier_est_accepte_et_rendu_au_patient_mais_aucun_autre_motif_inconnu()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var o = ctx.Officine();
        var e = await ctx.EnvoyerAsync(s, o);
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementDossierV1(AideRelais.Id(), AideRelais.Vue(e.Id, "annule", 1, 1, "non_retiree")))).Statut);
        var d = (await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!;
        Assert.Equal(("annule", "non_retiree"), (d.Etat, d.Motif));
        var resume = (await ctx.Ordonnances.ListerAsync(s, default)).Single(x => x.Id == e.Id);
        Assert.Equal("non_retiree", resume.Motif);   // la liste porte le motif (la PWA dit « annulée : non retirée » sans ouvrir le dossier)
        var autre = await ctx.EnvoyerAsync(s, ctx.Officine());
        Assert.Equal("vue_invalide", (await ctx.EvenementAsync(new EvenementDossierV1(AideRelais.Id(), AideRelais.Vue(autre.Id, "annule", 1, 1, "au_hasard")))).Code);
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementDossierV1(AideRelais.Id(), AideRelais.Vue(autre.Id, "expire", 2, 1, "non_retiree")))).Statut);   // échéance : même motif
    }

    [FactBase]
    public async Task Le_motif_non_retiree_n_est_pas_un_motif_de_refus_et_le_compteur_des_refus_est_intact()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        Assert.Equal("motif_inconnu", (await ctx.EvenementAsync(new EvenementRefusV1(AideRelais.Id(), s.Pseudonyme, "non_retiree", ctx.Maintenant()))).Code);
        Assert.DoesNotContain(MotifsRelais.NonRetiree, MotifsRelais.Tous);
        Assert.False(MotifsRefus.Connu("non_retiree"));
        for (var i = 0; i < 6; i++) await ctx.EvenementAsync(Evt(s.Pseudonyme, "rappel", i + 1, 1));
        Assert.Equal("actif", (await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default)).Etat);   // jamais de clôture par ce chemin
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM blocage_numero b JOIN compte c ON c.telephone_hmac = b.telephone_hmac WHERE c.id = @c", ("c", s.CompteId)));
    }

    [FactBase]
    public async Task L_entretien_efface_les_suspensions_terminees_et_garde_les_autres()
    {
        var ctx = Ctx();
        var courte = await ctx.ActifAsync();
        var longue = await ctx.ActifAsync();
        await ctx.Sanctions.EnregistrerNonRetireeAsync(courte.Pseudonyme, "suspension", 0, ctx.Maintenant().AddDays(5), default);
        await ctx.Sanctions.EnregistrerNonRetireeAsync(longue.Pseudonyme, "suspension", 0, ctx.Maintenant().AddDays(30), default);
        ctx.Horloge.Avancer(TimeSpan.FromDays(10));
        await ctx.Entretien.ExecuterAsync(default);
        long Nb(Guid compte) => ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM suspension_reservation s JOIN compte c ON c.telephone_hmac = s.telephone_hmac WHERE c.id = @c", ("c", compte));
        Assert.Equal((0L, 1L), (Nb(courte.CompteId), Nb(longue.CompteId)));
    }

    [Fact]
    public void Les_textes_existent_en_trois_langues_sans_donnee_de_sante()
    {
        var fin = new DateTimeOffset(2027, 1, 4, 12, 0, 0, TimeSpan.Zero);
        foreach (var langue in new[] { "fr", "ar", "en" })
        {
            foreach (var type in new[] { "non_retiree", "rappel_non_retiree", "reservations_suspendues" })
            {
                var t = Textes.Message(new LigneMessage(type, null, 2, type == "reservations_suspendues" ? fin : null, DateTimeOffset.UtcNow), langue);
                Assert.False(string.IsNullOrWhiteSpace(t), $"{langue} {type}");
                Assert.DoesNotContain("ordonnance", t, StringComparison.OrdinalIgnoreCase);
            }
            Assert.Contains("2027-01-04", Textes.Message(new LigneMessage("reservations_suspendues", null, null, fin, DateTimeOffset.UtcNow), langue));
            Assert.False(string.IsNullOrWhiteSpace(Problemes.Titre("reservations_suspendues", langue)));
            Assert.NotEqual(Problemes.Titre("erreur", langue), Problemes.Titre("reservations_suspendues", langue));
            Assert.False(string.IsNullOrWhiteSpace(Problemes.Detail("reservations_suspendues", langue)));
        }
    }

    [Fact]
    public void L_evenement_non_retiree_voyage_en_json_avec_son_type()
    {
        var e = new EvenementNonRetireeV1(Guid.NewGuid(), new string('a', 32), "suspension", 5, 0, new DateTimeOffset(2027, 1, 4, 12, 0, 0, TimeSpan.Zero), DateTimeOffset.UtcNow);
        var json = JsonSerializer.Serialize<EvenementRelaisV1>(e, JsonRelais.Options);
        Assert.Contains("\"type\":\"non_retiree\"", json);
        Assert.Equal(e, Assert.IsType<EvenementNonRetireeV1>(JsonSerializer.Deserialize<EvenementRelaisV1>(json, JsonRelais.Options)));
        Assert.Equal(["aucune", "rappel", "suspension"], SuitesNonRetireeV1.Toutes);
    }
}
