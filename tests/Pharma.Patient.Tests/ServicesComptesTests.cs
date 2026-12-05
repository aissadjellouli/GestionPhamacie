using System.Text;
using Pharma.Patient;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Securite;

namespace Pharma.Patient.Tests;

/// <summary>Création, activation au comptoir, consultation, export, suppression.</summary>
[Collection("base")]
public class ComptesTests(FixtureBase fixture)
{
    [FactBase]
    public async Task Creation_donne_session_et_code_d_activation_et_compte_a_activer()
    {
        var ctx = fixture.Nouveau();
        var r = await ctx.Comptes.CreerAsync(ctx.Demande(prenom: "  Fatima   Zohra "), default);
        Assert.True(r.Succes);
        Assert.Equal("Fatima Zohra", r.Valeur!.Prenom);
        Assert.Equal("fr", r.Valeur.Langue);
        Assert.Equal(43, r.Valeur.JetonSession.Length);
        Assert.Equal(22, r.Valeur.CodeActivation.Length);
        Assert.Equal(Chemins.Depart.AddDays(30), r.Valeur.SessionExpireLe);
        Assert.Equal(Chemins.Depart.AddHours(48), r.Valeur.ActivationExpireLe);
        var s = await ctx.Sessions.AuthentifierAsync(r.Valeur.JetonSession, default);
        Assert.Equal(EtatsCompte.AActiver, s!.Etat);
    }

    [FactBase]
    public async Task Le_telephone_est_chiffre_au_repos_et_le_jeton_et_le_code_ne_sont_pas_stockes()
    {
        var ctx = fixture.Nouveau();
        var tel = Contexte.NumeroUnique();
        var e164 = "+213" + tel[1..];
        var r = await ctx.Comptes.CreerAsync(ctx.Demande(tel), default);
        var b = fixture.Base!;
        var chiffre = b.Scalaire<byte[]>("SELECT telephone_chiffre FROM compte WHERE id = @id", ("id", r.Valeur!.CompteId));
        var empreinte = b.Scalaire<byte[]>("SELECT telephone_hmac FROM compte WHERE id = @id", ("id", r.Valeur.CompteId));
        // Ni le numéro national, ni l'E.164 ne se retrouvent en clair dans la ligne entière
        var ligne = b.Scalaire<string>("SELECT row_to_json(compte)::text FROM compte WHERE id = @id", ("id", r.Valeur.CompteId));
        Assert.DoesNotContain(tel[1..], ligne);
        Assert.DoesNotContain(tel[2..], ligne.Replace("\\", ""));
        Assert.DoesNotContain(Encoding.UTF8.GetBytes(e164), new[] { chiffre });
        Assert.Equal(e164, fixture.Coffre.Dechiffrer(chiffre, r.Valeur.CompteId));
        Assert.Equal(fixture.Coffre.EmpreinteTelephone(e164), empreinte);
        // Seules les empreintes des jetons sont gardées
        Assert.Equal(CoffreCles.HacherJeton(r.Valeur.JetonSession), b.Scalaire<byte[]>("SELECT jeton_hash FROM session WHERE compte_id = @id", ("id", r.Valeur.CompteId)));
        Assert.Equal(CoffreCles.HacherJeton(r.Valeur.CodeActivation), b.Scalaire<byte[]>("SELECT code_hash FROM activation WHERE compte_id = @id", ("id", r.Valeur.CompteId)));
        Assert.Equal(0L, b.Scalaire<long>("SELECT count(*) FROM session WHERE jeton_hash = @j", ("j", Encoding.UTF8.GetBytes(r.Valeur.JetonSession))));
        // Le pseudonyme n'est dérivé ni du téléphone ni de l'identifiant en clair
        var pseudo = b.Scalaire<string>("SELECT pseudonyme FROM compte WHERE id = @id", ("id", r.Valeur.CompteId));
        Assert.Equal(fixture.Coffre.Pseudonyme(r.Valeur.CompteId), pseudo);
    }

    [FactBase]
    public async Task Le_consentement_compte_est_trace_avec_sa_version()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync();
        var vue = await ctx.Comptes.VueAsync(s, default);
        var c = Assert.Single(vue.Consentements);
        Assert.Equal(("compte", ctx.Options.Textes.VersionConditions), (c.Type, c.Version));
        Assert.False(vue.AvertissementAJour);
        Assert.False(vue.OrdonnanceAJour);
        Assert.Equal(EtatsCompte.AActiver, vue.Etat);
        Assert.Equal("Fatima", vue.Prenom);
        Assert.NotEqual(Guid.Empty, cree.CompteId);
    }

    [FactBase]
    public async Task Entrees_invalides_sont_refusees_sans_rien_creer()
    {
        var ctx = fixture.Nouveau();
        var v = ctx.Options.Textes.VersionConditions;
        async Task Verifier(DemandeCreation d, int statut, string code)
        {
            var r = await ctx.Comptes.CreerAsync(d, default);
            Assert.False(r.Succes);
            Assert.Equal((statut, code), (r.Erreur!.Statut, r.Erreur.Code));
        }
        await Verifier(new("12345", "Fatima", null, v), 400, "telephone_invalide");
        await Verifier(new(null, "Fatima", null, v), 400, "telephone_invalide");
        await Verifier(new(Contexte.NumeroUnique(), "", null, v), 400, "prenom_invalide");
        await Verifier(new(Contexte.NumeroUnique(), "Fatima", "de", v), 400, "langue_invalide");
        await Verifier(new(Contexte.NumeroUnique(), "Fatima", null, null), 422, "consentement_requis");
        await Verifier(new(Contexte.NumeroUnique(), "Fatima", null, "ancienne"), 422, "version_obsolete");
    }

    [FactBase]
    public async Task Meme_numero_sous_une_autre_ecriture_donne_une_reponse_neutre_sans_second_compte()
    {
        var ctx = fixture.Nouveau();
        var tel = Contexte.NumeroUnique();
        var premier = await ctx.Comptes.CreerAsync(ctx.Demande(tel), default);
        Assert.True(premier.Succes);
        var r = await ctx.Comptes.CreerAsync(ctx.Demande("+213" + tel[1..]), default);
        var r2 = await ctx.Comptes.CreerAsync(ctx.Demande(tel.Insert(2, " ").Insert(5, "-")), default);
        // Même statut (succès), même forme ; jeton et code propres à chaque réponse, qui ne correspondent à aucun compte
        Assert.True(r.Succes);
        Assert.True(r2.Succes);
        Assert.Equal((premier.Valeur!.Prenom, premier.Valeur.Langue), (r.Valeur!.Prenom, r.Valeur.Langue));
        Assert.Equal(premier.Valeur.JetonSession.Length, r.Valeur.JetonSession.Length);
        Assert.Equal(premier.Valeur.CodeActivation.Length, r.Valeur.CodeActivation.Length);
        Assert.NotEqual(premier.Valeur.JetonSession, r.Valeur.JetonSession);
        Assert.NotEqual(premier.Valeur.CodeActivation, r.Valeur.CodeActivation);
        Assert.NotEqual(premier.Valeur.CompteId, r.Valeur.CompteId);

        // Le compte existant n'est ni doublé ni écrasé ; le faux jeton et le faux code ne servent à rien
        Assert.True(Saisies.TryNormaliserTelephone(tel, out var e164));
        Assert.Equal(1L, fixture.Base!.Scalaire<long>("SELECT count(*) FROM compte WHERE telephone_hmac = @h", ("h", fixture.Coffre.EmpreinteTelephone(e164))));
        Assert.Equal(premier.Valeur.CompteId, fixture.Base.Scalaire<Guid>("SELECT id FROM compte WHERE telephone_hmac = @h", ("h", fixture.Coffre.EmpreinteTelephone(e164))));
        Assert.Equal(0L, fixture.Base.Scalaire<long>("SELECT count(*) FROM compte WHERE id = ANY(@i)", ("i", new[] { r.Valeur.CompteId, r2.Valeur!.CompteId })));
        Assert.Null(await ctx.Sessions.AuthentifierAsync(r.Valeur.JetonSession, default));
        Assert.Equal((404, "code_inconnu"), Erreur(await ctx.Comptes.ActiverAsync(r.Valeur.CodeActivation, null, default)));
        Assert.True((await ctx.Comptes.ActiverAsync(premier.Valeur.CodeActivation, null, default)).Succes);   // le vrai code du vrai compte marche toujours
    }

    [FactBase]
    public async Task Creations_simultanees_du_meme_numero_donnent_un_seul_compte()
    {
        var ctx = fixture.Nouveau();
        var tel = Contexte.NumeroUnique();
        var rs = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => ctx.Comptes.CreerAsync(ctx.Demande(tel), default)));
        Assert.All(rs, r => Assert.True(r.Succes));
        Assert.True(Saisies.TryNormaliserTelephone(tel, out var e164));
        Assert.Equal(1L, fixture.Base!.Scalaire<long>("SELECT count(*) FROM compte WHERE telephone_hmac = @h", ("h", fixture.Coffre.EmpreinteTelephone(e164))));
        Assert.Equal(1, rs.Count(r => fixture.Base.Scalaire<long>("SELECT count(*) FROM compte WHERE id = @i", ("i", r.Valeur!.CompteId)) == 1));
    }

    [FactBase]
    public async Task Numero_bloque_donne_423_avec_la_date_de_fin_et_sans_creer_de_compte()
    {
        var ctx = fixture.Nouveau();
        var (_, s, tel) = await ctx.CreerAsync(activer: true);
        var fin = (await ctx.Sanctions.ConfirmerSignalementAsync(fixture.Coffre.Pseudonyme(s.CompteId), default)).Valeur;
        await ctx.Comptes.SupprimerAsync(s with { Etat = EtatsCompte.Actif }, default);   // même une suppression forcée ne lève pas le blocage
        var r = await ctx.Comptes.CreerAsync(ctx.Demande(tel), default);
        Assert.Equal((423, "numero_bloque"), (r.Erreur!.Statut, r.Erreur.Code));
        Assert.Equal(fin, r.Erreur.FinLe);
        Assert.Equal(TimeSpan.FromHours(1), r.Erreur.FinLe!.Value.Offset);
        // Une fois le blocage échu, le numéro est libre
        ctx.Horloge.Avancer(TimeSpan.FromDays(731));
        Assert.True((await ctx.Comptes.CreerAsync(ctx.Demande(tel), default)).Succes);
    }

    [FactBase]
    public async Task Compte_clos_dont_le_blocage_est_termine_peut_etre_recree_au_comptoir()
    {
        var ctx = fixture.Nouveau();
        var (_, s, tel) = await ctx.CreerAsync(activer: true);
        await ClorePar5RefusAsync(ctx, s);
        Assert.Equal(423, (await ctx.Comptes.CreerAsync(ctx.Demande(tel), default)).Erreur!.Statut);   // bloqué : jamais de compte
        ctx.Horloge.Avancer(TimeSpan.FromDays(366));
        var r = await ctx.Comptes.CreerAsync(ctx.Demande(tel), default);
        Assert.True(r.Succes);
        Assert.NotEqual(s.CompteId, r.Valeur!.CompteId);
        // Le nouveau compte est à activer : retour par le comptoir
        Assert.Equal(EtatsCompte.AActiver, (await ctx.Sessions.AuthentifierAsync(r.Valeur.JetonSession, default))!.Etat);
    }

    internal static async Task ClorePar5RefusAsync(Contexte ctx, LigneSession s)
    {
        for (var i = 0; i < 5; i++)
            Assert.True((await ctx.Sanctions.EnregistrerRefusAsync(ctx.Fixture.Coffre.Pseudonyme(s.CompteId), "expiree", null, default)).Succes);
    }

    [FactBase]
    public async Task Activation_au_comptoir_resume_puis_active()
    {
        var ctx = fixture.Nouveau();
        var tel = Contexte.NumeroUnique();
        var cree = (await ctx.Comptes.CreerAsync(ctx.Demande(tel, "Samira"), default)).Valeur!;
        var resume = await ctx.Comptes.ResumeActivationAsync(cree.CodeActivation, default);
        Assert.True(resume.Succes);
        Assert.Equal("Samira", resume.Valeur!.Prenom);
        Assert.Equal(tel[^4..], resume.Valeur.QuatreDerniers);
        Assert.Equal(fixture.Coffre.Pseudonyme(cree.CompteId), resume.Valeur.Pseudonyme);
        // Le résumé ne donne jamais le numéro entier
        Assert.DoesNotContain(tel[2..], System.Text.Json.JsonSerializer.Serialize(resume.Valeur));

        var ok = await ctx.Comptes.ActiverAsync(cree.CodeActivation, "officine-ref-1", default);
        Assert.True(ok.Succes);
        Assert.Equal(resume.Valeur.Pseudonyme, ok.Valeur);
        var s = await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default);
        Assert.Equal(EtatsCompte.Actif, s!.Etat);
        Assert.Equal("officine-ref-1", fixture.Base!.Scalaire<string>("SELECT officine_ref FROM activation WHERE compte_id = @c", ("c", cree.CompteId)));
        Assert.NotNull(fixture.Base.Scalaire<object>("SELECT active_le FROM compte WHERE id = @c", ("c", cree.CompteId)));
    }

    [FactBase]
    public async Task Code_d_activation_a_usage_unique_expire_ou_inconnu()
    {
        var ctx = fixture.Nouveau();
        var cree = (await ctx.Comptes.CreerAsync(ctx.Demande(), default)).Valeur!;
        Assert.Equal((404, "code_inconnu"), Erreur(await ctx.Comptes.ActiverAsync("inconnu", null, default)));
        Assert.Equal((404, "code_inconnu"), Erreur(await ctx.Comptes.ActiverAsync(null, null, default)));
        Assert.Equal((404, "code_inconnu"), Erreur(await ctx.Comptes.ActiverAsync(new string('x', 200), null, default)));
        Assert.Equal((400, "parametres"), Erreur(await ctx.Comptes.ActiverAsync(cree.CodeActivation, new string('o', 65), default)));
        Assert.True((await ctx.Comptes.ActiverAsync(cree.CodeActivation, null, default)).Succes);
        Assert.Equal((409, "code_utilise"), Erreur(await ctx.Comptes.ActiverAsync(cree.CodeActivation, null, default)));
        Assert.Equal((409, "code_utilise"), Erreur(await ctx.Comptes.ResumeActivationAsync(cree.CodeActivation, default)));

        var autre = (await ctx.Comptes.CreerAsync(ctx.Demande(), default)).Valeur!;
        ctx.Horloge.Avancer(TimeSpan.FromHours(49));
        Assert.Equal((410, "code_expire"), Erreur(await ctx.Comptes.ActiverAsync(autre.CodeActivation, null, default)));
    }

    private static (int, string) Erreur<T>(Resultat<T> r) => (r.Erreur!.Statut, r.Erreur.Code);

    [FactBase]
    public async Task Deux_activations_simultanees_n_en_font_qu_une()
    {
        var ctx = fixture.Nouveau();
        var cree = (await ctx.Comptes.CreerAsync(ctx.Demande(), default)).Valeur!;
        var rs = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ctx.Comptes.ActiverAsync(cree.CodeActivation, null, default)));
        Assert.Equal(1, rs.Count(r => r.Succes));
    }

    [FactBase]
    public async Task Renouveler_le_code_invalide_l_ancien()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync();
        ctx.Horloge.Avancer(TimeSpan.FromHours(1));
        var nouveau = await ctx.Comptes.RenouvelerActivationAsync(s, default);
        Assert.True(nouveau.Succes);
        Assert.NotEqual(cree.CodeActivation, nouveau.Valeur!.Code);
        Assert.Equal(ctx.Horloge.Maintenant.AddHours(48), nouveau.Valeur.ExpireLe);
        Assert.Equal((410, "code_expire"), Erreur(await ctx.Comptes.ActiverAsync(cree.CodeActivation, null, default)));
        Assert.True((await ctx.Comptes.ActiverAsync(nouveau.Valeur.Code, null, default)).Succes);
    }

    [FactBase]
    public async Task Renouveler_apres_activation_est_refuse_et_l_etat_d_activation_se_lit()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync();
        var avant = await ctx.Comptes.EtatActivationAsync(s, default);
        Assert.Equal((EtatsCompte.AActiver, (DateTimeOffset?)cree.ActivationExpireLe), (avant.Etat, avant.ExpireLe));
        await ctx.Comptes.ActiverAsync(cree.CodeActivation, null, default);
        s = (await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default))!;
        Assert.Equal((409, "deja_active"), Erreur(await ctx.Comptes.RenouvelerActivationAsync(s, default)));
        var apres = await ctx.Comptes.EtatActivationAsync(s, default);
        Assert.Equal((EtatsCompte.Actif, (DateTimeOffset?)null), (apres.Etat, apres.ExpireLe));
    }

    [FactBase]
    public async Task Export_donne_le_telephone_dechiffre_au_proprietaire_seulement()
    {
        var ctx = fixture.Nouveau();
        var (_, autre, telAutre) = await ctx.CreerAsync(activer: true, prenom: "Autre");
        var (_, s, tel) = await ctx.CreerAsync(activer: true, prenom: "Nadia");
        var export = await ctx.Comptes.ExporterAsync(s, default);
        Assert.Equal("+213" + tel[1..], export!.Telephone);
        Assert.Equal("Nadia", export.Prenom);
        Assert.NotEqual("+213" + telAutre[1..], export.Telephone);
        Assert.Contains(export.Consentements, c => c.Type == "compte");
        Assert.NotEqual(autre.CompteId, s.CompteId);
    }

    [FactBase]
    public async Task Suppression_efface_le_compte_et_tout_ce_qui_en_depend()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, tel) = await ctx.CreerAsync(activer: true);
        await ctx.Consentements.DonnerAsync(s, "ordonnance", ctx.Options.Textes.VersionOrdonnance, default);
        var r = await ctx.Comptes.SupprimerAsync(s, default);
        Assert.True(r.Succes);
        var b = fixture.Base!;
        foreach (var t in new[] { "session", "appareil", "consentement", "activation", "message_patient" })
            Assert.Equal(0L, b.Scalaire<long>($"SELECT count(*) FROM {t} WHERE compte_id = @c", ("c", cree.CompteId)));
        Assert.Null(await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default));
        // Le numéro est libre : un nouveau compte est possible
        Assert.True((await ctx.Comptes.CreerAsync(ctx.Demande(tel), default)).Succes);
    }

    [FactBase]
    public async Task Suppression_refusee_pour_un_compte_suspendu_ou_clos()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync(activer: true);
        await ctx.Sanctions.SuspendreAsync(fixture.Coffre.Pseudonyme(s.CompteId), default);
        var suspendu = (await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default))!;
        Assert.Equal(EtatsCompte.Suspendu, suspendu.Etat);
        Assert.Equal((409, "suppression_impossible"), Erreur(await ctx.Comptes.SupprimerAsync(suspendu, default)));
        Assert.NotNull(await ctx.Depot.CompteParIdAsync(s.CompteId, default));
    }

    [FactBase]
    public async Task Nouveau_telephone_revoque_l_appareil_et_les_sessions()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync(activer: true);
        Assert.True((await ctx.Comptes.RevoquerAppareilAsync(fixture.Coffre.Pseudonyme(s.CompteId), default)).Succes);
        Assert.Null(await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default));
        Assert.Equal((404, "compte_inconnu"), Erreur(await ctx.Comptes.RevoquerAppareilAsync(new string('a', 32), default)));
    }

    [FactBase]
    public async Task Vue_du_compte_clos_ou_suspendu_donne_la_fin_du_blocage()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync(activer: true);
        await ClorePar5RefusAsync(ctx, s);
        var clos = (await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default))!;
        var vue = await ctx.Comptes.VueAsync(clos, default);
        Assert.Equal(EtatsCompte.Clos, vue.Etat);
        Assert.Equal(Chemins.Depart.AddDays(365), vue.BloqueJusquau);
        Assert.Contains(vue.Messages, m => m.Type == "cloture" && m.Texte.Contains("2027-12-05"));
    }

    [FactBase]
    public async Task Messages_dans_la_langue_du_compte()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync(activer: true);
        var arabe = (await ctx.Comptes.CreerAsync(ctx.Demande(langue: "ar"), default)).Valeur!;
        await ctx.Comptes.ActiverAsync(arabe.CodeActivation, null, default);
        var sa = (await ctx.Sessions.AuthentifierAsync(arabe.JetonSession, default))!;
        await ctx.Sanctions.EnregistrerRefusAsync(fixture.Coffre.Pseudonyme(sa.CompteId), "expiree", null, default);
        var vue = await ctx.Comptes.VueAsync(sa, default);
        Assert.Equal("ar", vue.Langue);
        Assert.Contains("وصفتك", vue.Messages.Single().Texte);
        Assert.NotNull(cree);
        Assert.NotNull(s);
    }
}
