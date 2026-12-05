using System.Security.Cryptography;
using System.Text.Json;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Ordonnances;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Tests;

/// <summary>Annuaire des officines, création d'un envoi et règles de l'envoi (comptes, consentements, paramètres, limites).</summary>
[Collection("base")]
public class EnvoiOrdonnanceTests(FixtureBase fixture)
{
    private Contexte Ctx(Action<OptionsPatient>? regler = null) => fixture.Nouveau(AideOrdonnances.Options(regler));

    [FactBase]
    public async Task Officines_de_la_commune_avec_cle_publique_wilaya_code_et_nom_et_sans_les_inactives()
    {
        var ctx = Ctx();
        var commune = 80_000 + Random.Shared.Next(0, 9_000);
        var a = ctx.Officine(commune: commune, wilaya: "31", wilayaNom: "Oran");
        var b = ctx.Officine(commune: commune);
        ctx.Officine(actif: false, commune: commune);
        ctx.Officine();   // autre commune
        var r = await ctx.Ordonnances.OfficinesAsync(commune.ToString(), default);
        Assert.True(r.Succes);
        Assert.Equal(2, r.Valeur!.Count);
        var oran = r.Valeur.Single(o => o.Id == a.Id);
        Assert.Equal(("31", "Oran", "الجزائر"), (oran.Wilaya.Code, oran.Wilaya.Nom, oran.Wilaya.NomAr));
        Assert.Equal(a.ClePublique, oran.ClePublique);
        Assert.Equal(87, oran.ClePublique.Length);
        Assert.Contains(r.Valeur, o => o.Id == b.Id);
        foreach (var mauvais in new[] { null, "", "abc", "-1", "0", "12.5" })
            Assert.Equal(400, (await ctx.Ordonnances.OfficinesAsync(mauvais, default)).Erreur!.Statut);
    }

    [FactBase]
    public async Task Creation_donne_un_identifiant_et_le_plan_des_morceaux()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var b = ctx.Officine();
        var r = await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: [a, b]), default);
        Assert.True(r.Succes, r.Erreur?.Code);
        Assert.NotEqual(Guid.Empty, r.Valeur!.Id);
        Assert.Equal([1, 2], r.Valeur.Choix.Select(c => c.Ordre));
        Assert.Equal([a.Id, b.Id], r.Valeur.Choix.Select(c => c.OfficineId));
        Assert.Equal(AideOrdonnances.Morceau, r.Valeur.TailleMorceauMax);
        Assert.Equal("en_envoi", ctx.Statut(r.Valeur.Id));
        // Les deux versions acceptées sont tracées comme consentements
        var consentements = await ctx.Depot.ConsentementsAsync(s.CompteId, default);
        Assert.Contains(consentements, c => c.Type == "ordonnance");
        Assert.Contains(consentements, c => c.Type == "avertissement_psychotrope");
    }

    [FactBase]
    public async Task Creation_refusee_pour_un_compte_non_actif_suspendu_ou_clos()
    {
        var ctx = Ctx();
        var o = ctx.Officine();
        var (cree, aActiver, _) = await ctx.CreerAsync(activer: false);
        Assert.Equal("compte_non_actif", (await ctx.Ordonnances.CreerAsync(aActiver, ctx.Demande(choix: o), default)).Erreur!.Code);

        var (c2, s2, _) = await ctx.CreerAsync(activer: true);
        await ctx.Sanctions.SuspendreAsync(s2.Pseudonyme, default);
        var r2 = await ctx.Ordonnances.CreerAsync(await ctx.RechargerAsync(s2), ctx.Demande(choix: o), default);
        Assert.Equal((403, "compte_suspendu"), (r2.Erreur!.Statut, r2.Erreur.Code));

        var (c3, s3, _) = await ctx.CreerAsync(activer: true);
        await ctx.Sanctions.ConfirmerSignalementAsync(s3.Pseudonyme, default);
        var r3 = await ctx.Ordonnances.CreerAsync(await ctx.RechargerAsync(s3), ctx.Demande(choix: o), default);
        Assert.Equal((403, "compte_clos"), (r3.Erreur!.Statut, r3.Erreur.Code));
        Assert.NotNull(cree);
        Assert.NotNull(c2);
        Assert.NotNull(c3);
    }

    [FactBase]
    public async Task Consentement_et_avertissement_obligatoires_et_en_vigueur()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var o = ctx.Officine();
        // Aucune version dans la demande et aucun consentement déjà donné
        var sans = ctx.Demande(choix: o) with { Consentements = null };
        var r1 = await ctx.Ordonnances.CreerAsync(s, sans, default);
        Assert.Equal((422, "consentement_requis"), (r1.Erreur!.Statut, r1.Erreur.Code));
        // Seule l'ordonnance est acceptée : l'avertissement « psychotrope » manque encore
        var seule = ctx.Demande(choix: o) with { Consentements = [new VersionAcceptee("ordonnance", ctx.Options.Textes.VersionOrdonnance)] };
        Assert.Equal("consentement_requis", (await ctx.Ordonnances.CreerAsync(s, seule, default)).Erreur!.Code);
        // Version périmée de l'avertissement
        var perimee = ctx.Demande(choix: o) with { Consentements = [new("ordonnance", ctx.Options.Textes.VersionOrdonnance), new("avertissement_psychotrope", "ancienne")] };
        Assert.Equal("version_obsolete", (await ctx.Ordonnances.CreerAsync(s, perimee, default)).Erreur!.Code);
        // Les deux versions en vigueur : accepté
        Assert.True((await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: o), default)).Succes);
        // Déjà consentis : une demande sans versions passe
        Assert.True((await ctx.Ordonnances.CreerAsync(s, sans, default)).Succes);
        // Retrait du consentement : de nouveau refusé
        await ctx.Consentements.RetirerAsync(s, "avertissement_psychotrope", default);
        Assert.Equal("consentement_requis", (await ctx.Ordonnances.CreerAsync(s, sans, default)).Erreur!.Code);
    }

    [FactBase]
    public async Task Parametres_invalides_refuses_avec_leur_code()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var b = ctx.Officine();
        var max = OptionsOrdonnances.EnveloppeMaxOctets;
        ChoixDemande C(string? id, int ordre = 1, int taille = 40_000, int morceaux = 3) => new(id, ordre, taille, morceaux);
        var cas = new (string Nom, DemandeEnvoi Demande, int Statut, string Code)[]
        {
            ("choix absent", new(null, 2, ctx.Versions()), 400, "parametres"),
            ("aucun choix", new([], 2, ctx.Versions()), 400, "parametres"),
            ("quatre choix", new([C("a1"), C("a2", 2), C("a3", 3), C("a4", 4)], 2, ctx.Versions()), 400, "parametres"),
            ("ordre faux", new([C(a.Id, 2)], 2, ctx.Versions()), 400, "parametres"),
            ("même officine deux fois", new([C(a.Id), C(a.Id, 2)], 2, ctx.Versions()), 400, "parametres"),
            ("identifiant d'officine absent", new([C(null)], 2, ctx.Versions()), 400, "parametres"),
            ("identifiant d'officine invalide", new([C("mauvais id!")], 2, ctx.Versions()), 400, "parametres"),
            ("enveloppe trop petite", new([C(a.Id, 1, 118, 1)], 2, ctx.Versions()), 400, "parametres"),
            ("enveloppe trop grosse", new([C(a.Id, 1, max + 1, 400)], 2, ctx.Versions()), 413, "enveloppe_trop_grosse"),
            ("aucun morceau", new([C(a.Id, 1, 40_000, 0)], 2, ctx.Versions()), 400, "parametres"),
            ("trop de morceaux", new([C(a.Id, 1, 40_000, 401)], 2, ctx.Versions()), 400, "parametres"),
            ("morceaux trop gros pour la limite", new([C(a.Id, 1, 40_000, 1)], 2, ctx.Versions()), 400, "parametres"),
            ("cinq pages", new([C(a.Id)], 5, ctx.Versions()), 400, "parametres"),
            ("zéro page", new([C(a.Id)], 0, ctx.Versions()), 400, "parametres"),
            ("officine inconnue", new([C(a.Id), C("inconnue" + Guid.NewGuid().ToString("N")[..6], 2)], 2, ctx.Versions()), 422, "officine_inconnue"),
        };
        foreach (var (nom, demande, statut, code) in cas)
        {
            var r = await ctx.Ordonnances.CreerAsync(s, demande, default);
            Assert.True(!r.Succes, nom);
            Assert.Equal((statut, code), (r.Erreur!.Statut, r.Erreur.Code));
        }
        Assert.NotNull(b);
    }

    [FactBase]
    public async Task Officine_desactivee_refusee()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var inactive = ctx.Officine(actif: false);
        var r = await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: inactive), default);
        Assert.Equal((422, "officine_inconnue"), (r.Erreur!.Statut, r.Erreur.Code));
    }

    [FactBase]
    public async Task Limite_d_ordonnances_en_cours_par_compte()
    {
        var ctx = Ctx(o => o.Ordonnances.ActivesMax = 2);
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        Assert.True((await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default)).Succes);
        Assert.True((await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default)).Succes);
        var r = await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default);
        Assert.Equal((429, "limite_actives"), (r.Erreur!.Statut, r.Erreur.Code));   // motif explicite (2026-12-05)
        // Un autre compte n'est pas touché
        Assert.True((await ctx.Ordonnances.CreerAsync(await ctx.ActifAsync(), ctx.Demande(choix: a), default)).Succes);
    }

    [FactBase]
    public async Task Limite_d_ordonnances_par_jour_glissant()
    {
        var ctx = Ctx(o => { o.Ordonnances.ActivesMax = 20; o.Ordonnances.ParJourMax = 2; });
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default);
        await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default);
        var refus = (await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default)).Erreur!;
        Assert.Equal("limite_jour", refus.Code);   // motif explicite, avec l'heure du prochain envoi possible (2026-12-05)
        Assert.NotNull(refus.FinLe);
        Assert.True(refus.FinLe > ctx.Horloge.GetUtcNow());
        ctx.Horloge.Avancer(TimeSpan.FromHours(25));
        Assert.True((await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default)).Succes);
    }

    [FactBase]
    public async Task Une_ordonnance_terminee_ne_compte_plus_dans_les_ordonnances_en_cours()
    {
        var ctx = Ctx(o => o.Ordonnances.ActivesMax = 1);
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var e = await ctx.EnvoyerAsync(s, a);
        Assert.Equal("limite_actives", (await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default)).Erreur!.Code);
        await ctx.VueAsync(e.Id, "refuse_motif", 1, 1, "expiree");
        Assert.True((await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default)).Succes);
    }
}

/// <summary>Réception des morceaux : en-tête contrôlé, tailles, reprise, achèvement et file du relais.</summary>
[Collection("base")]
public class MorceauxOrdonnanceTests(FixtureBase fixture)
{
    private Contexte Ctx(Action<OptionsPatient>? regler = null) => fixture.Nouveau(AideOrdonnances.Options(regler));

    [FactBase]
    public async Task Envoi_complet_pose_l_ordonnance_dans_la_file_du_relais_avec_les_empreintes_et_sans_telephone()
    {
        var ctx = Ctx();
        var (cree, s, telephone) = await ctx.CreerAsync(activer: true, prenom: "Samira");
        var a = ctx.Officine();
        var b = ctx.Officine();
        var envoi = await ctx.EnvoyerAsync(s, a, b);
        Assert.Equal("complete", ctx.Statut(envoi.Id));
        Assert.Equal("recu", ctx.Etat(envoi.Id));

        var element = Assert.IsType<ElementOrdonnanceV1>(Assert.Single(ctx.Sortants("ordonnance", envoi.Id)));
        Assert.Equal((s.Pseudonyme, "Samira", "fr"), (element.Pseudonyme, element.Prenom, element.Langue));
        Assert.Equal(2, element.NbPages);
        Assert.Null(element.RenvoiDe);
        Assert.Equal([1, 2], element.Choix.Select(c => c.Ordre));
        Assert.Equal([a.Id, b.Id], element.Choix.Select(c => c.OfficineId));
        foreach (var c in element.Choix)
        {
            Assert.Equal((AideOrdonnances.Taille, AideOrdonnances.NbMorceaux), (c.Taille, c.Morceaux));
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(envoi.Enveloppes[c.OfficineId])), c.Empreinte);
        }
        // Aucun numéro de téléphone (ni en clair ni sans le 0) dans l'élément relevé par le central
        var json = Pharma.Patient.Ordonnances.DepotOrdonnances.Json(new { element });
        Assert.DoesNotContain(telephone, json);
        Assert.DoesNotContain(telephone[1..], json);
        Assert.Equal(6L, ctx.Morceaux(envoi.Id));   // 2 enveloppes x 3 morceaux, gardées jusqu'à l'accusé du central
        Assert.NotNull(cree);
    }

    [FactBase]
    public async Task L_envoi_n_est_complet_qu_apres_toutes_les_enveloppes()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var b = ctx.Officine();
        var creee = await ctx.CreerEnvoiAsync(s, a, b);
        var ea = OfficineEssai.Enveloppe(a.CleId, AideOrdonnances.Taille);
        await ctx.EnvoyerMorceauxAsync(s, creee.Id, a.Id, ea);
        Assert.Equal("en_envoi", ctx.Statut(creee.Id));
        Assert.Empty(ctx.Sortants("ordonnance", creee.Id));
        var eb = OfficineEssai.Enveloppe(b.CleId, AideOrdonnances.Taille);
        var r0 = await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, b.Id, 0, eb[..AideOrdonnances.Morceau], default);
        var r1 = await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, b.Id, 1, eb[AideOrdonnances.Morceau..(2 * AideOrdonnances.Morceau)], default);
        var r2 = await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, b.Id, 2, eb[(2 * AideOrdonnances.Morceau)..], default);
        Assert.Equal([false, false, true], [r0.Valeur!.Complet, r1.Valeur!.Complet, r2.Valeur!.Complet]);
        Assert.Equal((2, 3), (r1.Valeur.Recus, r1.Valeur.Attendus));
        Assert.Equal("complete", ctx.Statut(creee.Id));
        Assert.Single(ctx.Sortants("ordonnance", creee.Id));
    }

    [FactBase]
    public async Task Le_meme_morceau_renvoye_remplace_le_precedent()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var creee = await ctx.CreerEnvoiAsync(s, a);
        var e = OfficineEssai.Enveloppe(a.CleId, AideOrdonnances.Taille);
        var autre = (byte[])e.Clone();
        autre[AideOrdonnances.Morceau + 5] ^= 0xFF;
        await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, a.Id, 1, autre[AideOrdonnances.Morceau..(2 * AideOrdonnances.Morceau)], default);   // reprise : le bon remplacera
        await ctx.EnvoyerMorceauxAsync(s, creee.Id, a.Id, e);
        var element = Assert.IsType<ElementOrdonnanceV1>(Assert.Single(ctx.Sortants("ordonnance", creee.Id)));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(e)), element.Choix[0].Empreinte);
        Assert.Equal(3L, ctx.Morceaux(creee.Id));
    }

    [FactBase]
    public async Task En_tete_du_premier_morceau_controle_version_cle_et_point()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var autre = ctx.Officine();
        var creee = await ctx.CreerEnvoiAsync(s, a);
        var bon = OfficineEssai.Enveloppe(a.CleId, AideOrdonnances.Taille);
        byte[] Premier(byte[] e) => e[..AideOrdonnances.Morceau];
        async Task<(int, string)> Essayer(byte[] morceau0)
        {
            var r = await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, a.Id, 0, morceau0, default);
            return r.Succes ? (200, "ok") : (r.Erreur!.Statut, r.Erreur.Code);
        }
        var v2 = (byte[])bon.Clone();
        v2[0] = 2;
        Assert.Equal((422, "enveloppe_invalide"), await Essayer(Premier(v2)));
        Assert.Equal((409, "cle_obsolete"), await Essayer(Premier(OfficineEssai.Enveloppe(autre.CleId, AideOrdonnances.Taille))));
        var horsCourbe = (byte[])bon.Clone();
        horsCourbe[50] ^= 0x01;
        Assert.Equal((422, "enveloppe_invalide"), await Essayer(Premier(horsCourbe)));
        Assert.Equal((422, "enveloppe_invalide"), await Essayer(bon[..80]));
        Assert.Equal(0L, ctx.Morceaux(creee.Id));   // rien n'est gardé d'un en-tête refusé
        Assert.Equal((200, "ok"), await Essayer(Premier(bon)));
    }

    [FactBase]
    public async Task Morceaux_refuses_selon_l_etat_de_l_envoi()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var autreCompte = await ctx.ActifAsync();
        var a = ctx.Officine();
        var b = ctx.Officine();
        var creee = await ctx.CreerEnvoiAsync(s, a);
        var e = OfficineEssai.Enveloppe(a.CleId, AideOrdonnances.Taille);
        var m0 = e[..AideOrdonnances.Morceau];
        async Task<(int, string)> Essayer(LigneSession session, Guid id, string? officine, int n, byte[] octets)
        {
            var r = await ctx.Ordonnances.RecevoirMorceauAsync(session, id, officine, n, octets, default);
            return r.Succes ? (200, "ok") : (r.Erreur!.Statut, r.Erreur.Code);
        }
        Assert.Equal((404, "introuvable"), await Essayer(s, Guid.NewGuid(), a.Id, 0, m0));
        Assert.Equal((404, "introuvable"), await Essayer(autreCompte, creee.Id, a.Id, 0, m0));   // l'ordonnance d'un autre compte
        Assert.Equal((404, "introuvable"), await Essayer(s, creee.Id, b.Id, 0, m0));              // officine qui n'est pas un choix
        Assert.Equal((404, "introuvable"), await Essayer(s, creee.Id, null, 0, m0));
        Assert.Equal((400, "parametres"), await Essayer(s, creee.Id, a.Id, 3, m0));
        Assert.Equal((400, "parametres"), await Essayer(s, creee.Id, a.Id, -1, m0));
        Assert.Equal((400, "parametres"), await Essayer(s, creee.Id, a.Id, 1, []));
        Assert.Equal((413, "trop_gros"), await Essayer(s, creee.Id, a.Id, 1, new byte[AideOrdonnances.Morceau + 1]));
        await ctx.EnvoyerMorceauxAsync(s, creee.Id, a.Id, e);
        Assert.Equal((409, "envoi_termine"), await Essayer(s, creee.Id, a.Id, 0, m0));
        // Un compte suspendu ne continue pas un envoi
        await ctx.Sanctions.SuspendreAsync(s.Pseudonyme, default);
        var suspendu = await ctx.RechargerAsync(s);
        Assert.Equal((403, "compte_suspendu"), await Essayer(suspendu, creee.Id, a.Id, 0, m0));
    }

    [FactBase]
    public async Task Taille_incoherente_efface_le_choix_et_le_patient_recommence()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var creee = await ctx.CreerEnvoiAsync(s, a);
        var e = OfficineEssai.Enveloppe(a.CleId, AideOrdonnances.Taille);
        var M = AideOrdonnances.Morceau;
        // Trop court : 3 morceaux reçus mais 1 000 octets seulement pour le dernier
        await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, a.Id, 0, e[..M], default);
        await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, a.Id, 1, e[M..(2 * M)], default);
        var court = await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, a.Id, 2, e[(2 * M)..(2 * M + 1000)], default);
        Assert.Equal((422, "taille_incoherente"), (court.Erreur!.Statut, court.Erreur.Code));
        Assert.Equal(0L, ctx.Morceaux(creee.Id));
        // Trop long : un morceau de 16 Kio de trop
        await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, a.Id, 0, e[..M], default);
        await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, a.Id, 1, e[M..(2 * M)], default);
        var long_ = await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, a.Id, 2, new byte[M], default);
        Assert.Equal("taille_incoherente", long_.Erreur!.Code);
        Assert.Equal(0L, ctx.Morceaux(creee.Id));
        Assert.Equal("en_envoi", ctx.Statut(creee.Id));
        // On recommence correctement
        await ctx.EnvoyerMorceauxAsync(s, creee.Id, a.Id, e);
        Assert.Equal("complete", ctx.Statut(creee.Id));
    }

    [FactBase]
    public async Task Le_service_ne_sait_pas_ouvrir_l_enveloppe_il_la_garde_telle_quelle()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var e = await ctx.EnvoyerAsync(s, a);
        using var cx = new Npgsql.NpgsqlConnection(ctx.Fixture.Base!.ConnexionProprietaire);
        cx.Open();
        using var c = new Npgsql.NpgsqlCommand("SELECT contenu FROM ordonnance_morceau WHERE ordonnance_id = @o ORDER BY n", cx);
        c.Parameters.AddWithValue("o", e.Id);
        using var r = c.ExecuteReader();
        var octets = new List<byte>();
        while (r.Read()) octets.AddRange((byte[])r[0]);
        Assert.Equal(e.Enveloppes[a.Id], octets.ToArray());
    }
}

/// <summary>Suivi : liste et détail d'une ordonnance, avec la vue tenue par le central.</summary>
[Collection("base")]
public class SuiviOrdonnanceTests(FixtureBase fixture)
{
    private Contexte Ctx(Action<OptionsPatient>? regler = null) => fixture.Nouveau(AideOrdonnances.Options(regler));

    [FactBase]
    public async Task Detail_apres_envoi_montre_les_choix_dans_l_ordre_avec_wilaya_code_et_nom()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine(wilaya: "16", wilayaNom: "Alger");
        var b = ctx.Officine(wilaya: "31", wilayaNom: "Oran");
        var e = await ctx.EnvoyerAsync(s, a, b);
        var d = (await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!;
        Assert.Equal("recu", d.Etat);
        Assert.Null(d.ChoixCourant);
        Assert.Equal((2, 2), (d.NbPages, d.RenvoisRestants));
        Assert.Equal([a.Id, b.Id], d.Choix.Select(c => c.Officine.Id));
        Assert.Equal([("16", "Alger"), ("31", "Oran")], d.Choix.Select(c => (c.Officine.Wilaya.Code, c.Officine.Wilaya.Nom)));
        Assert.Equal("Alger-Centre", d.Choix[0].Officine.Commune.Nom);
        Assert.Empty(d.Reservations);
        Assert.True(d.Annulable);
        Assert.False(d.Renvoyable);
        Assert.EndsWith("+01:00", Textes.HeureAlgerie(d.CreeLe).ToString("O"));
    }

    [FactBase]
    public async Task Detail_avec_reservation_manquants_et_proposition_recopies_du_central()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var b = ctx.Officine();
        var e = await ctx.EnvoyerAsync(s, a, b);
        var manquants = new List<ManquantVueV1> { new("Produit X", 1, "manquant_partout"), new("Produit Y", 2, "a_voir_comptoir") };
        Assert.True(await ctx.VueAsync(e.Id, "reserve_partiel", 1, 1, reservations: [AideOrdonnances.Reservation(a.Id)], manquants: manquants));
        var d = (await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!;
        Assert.Equal("reserve_partiel", d.Etat);
        var r = Assert.Single(d.Reservations);
        Assert.Equal((a.Id, 1, "ABCD2345"), (r.Officine.Id, r.Rang, r.Code));
        Assert.Equal([("Doliprane 1000 mg", 2, 420m), ("Amoxicilline 500 mg", 1, 1250m)], r.Lignes.Select(l => (l.Nom, l.Quantite, l.Prix!.Value)));
        Assert.Equal(2, d.Manquants.Count);
        Assert.True(d.Annulable);   // déjà réservée : annulable depuis le 2026-12-05 (produits remis en vente)
        // Version ancienne ou égale : ignorée
        Assert.False(await ctx.VueAsync(e.Id, "annule", 1));
        Assert.Equal("reserve_partiel", ctx.Etat(e.Id));
        Assert.True(await ctx.VueAsync(e.Id, "retire", 2, 1, reservations: [AideOrdonnances.Reservation(a.Id)]));
        Assert.Equal("retire", (await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!.Etat);
    }

    [FactBase]
    public async Task Liste_la_plus_recente_d_abord_avec_l_officine_courante_et_sans_les_envois_inacheves()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var b = ctx.Officine();
        var premiere = await ctx.EnvoyerAsync(s, a, b);
        ctx.Horloge.Avancer(TimeSpan.FromMinutes(5));
        var seconde = await ctx.EnvoyerAsync(s, a);
        var inacheve = await ctx.CreerEnvoiAsync(s, a);
        await ctx.VueAsync(premiere.Id, "chez_choix_2", 1, 2);
        var liste = await ctx.Ordonnances.ListerAsync(s, default);
        Assert.Equal([seconde.Id, premiere.Id], liste.Select(x => x.Id));
        Assert.DoesNotContain(liste, x => x.Id == inacheve.Id);
        Assert.Equal((2, b.Id), (liste[1].ChoixCourant, liste[1].OfficineCourante!.Id));
        Assert.Null(liste[0].OfficineCourante);
        Assert.Equal(404, (await ctx.Ordonnances.DetailAsync(s, inacheve.Id, default)).Erreur!.Statut);
    }

    [FactBase]
    public async Task Une_ordonnance_n_est_visible_que_de_son_compte()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var autre = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine());
        Assert.Equal(404, (await ctx.Ordonnances.DetailAsync(autre, e.Id, default)).Erreur!.Statut);
        Assert.Empty(await ctx.Ordonnances.ListerAsync(autre, default));
        Assert.Equal(404, (await ctx.Ordonnances.AnnulerAsync(autre, e.Id, default)).Erreur!.Statut);
        Assert.Equal(404, (await ctx.Ordonnances.DetailAsync(s, Guid.NewGuid(), default)).Erreur!.Statut);
    }
}

/// <summary>Actions du patient : annulation, renvoi, réponse à une proposition, ajout d'officine.</summary>
[Collection("base")]
public class ActionsPatientTests(FixtureBase fixture)
{
    private Contexte Ctx(Action<OptionsPatient>? regler = null) => fixture.Nouveau(AideOrdonnances.Options(regler));

    [FactBase]
    public async Task Annuler_un_envoi_inacheve_ne_laisse_aucune_trace()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var creee = await ctx.CreerEnvoiAsync(s, a);
        await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, a.Id, 0, OfficineEssai.Enveloppe(a.CleId, AideOrdonnances.Taille)[..AideOrdonnances.Morceau], default);
        Assert.True((await ctx.Ordonnances.AnnulerAsync(s, creee.Id, default)).Succes);
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM ordonnance WHERE id = @o", ("o", creee.Id)));
        Assert.Equal(0L, ctx.Morceaux(creee.Id));
        Assert.Empty(ctx.Sortants(ordonnance: creee.Id));
    }

    [FactBase]
    public async Task Annuler_avant_la_releve_efface_tout_sans_rien_annoncer_au_central()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine(), ctx.Officine());
        Assert.True((await ctx.Ordonnances.AnnulerAsync(s, e.Id, default)).Succes);
        Assert.Equal(0L, ctx.Morceaux(e.Id));
        Assert.Equal(("effacee", "annule"), (ctx.Statut(e.Id), ctx.Etat(e.Id)));
        Assert.Empty(ctx.Sortants(ordonnance: e.Id));   // le central ne l'avait pas relevée : ni ordonnance ni annulation
        Assert.Equal("annule", (await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!.Etat);
        Assert.Equal("etat_incompatible", (await ctx.Ordonnances.AnnulerAsync(s, e.Id, default)).Erreur!.Code);
    }

    [FactBase]
    public async Task Annuler_apres_la_releve_annonce_l_annulation_au_central()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine());
        var element = Assert.Single(ctx.Sortants("ordonnance", e.Id));
        await ctx.Depot.TransactionAsync(async tx => { await ctx.DepotOrd.MarquerRemisAsync(tx, [element.Id], ctx.Horloge.GetUtcNow(), default); return 0; }, default);
        Assert.True((await ctx.Ordonnances.AnnulerAsync(s, e.Id, default)).Succes);
        var annulation = Assert.IsType<ElementAnnulationV1>(Assert.Single(ctx.Sortants("annulation", e.Id)));
        Assert.Equal((e.Id, s.Pseudonyme), (annulation.OrdonnanceId, annulation.Pseudonyme));
        Assert.Empty(ctx.Sortants("ordonnance", e.Id));
        Assert.Equal(0L, ctx.Morceaux(e.Id));
    }

    [FactBase]
    public async Task Annuler_une_ordonnance_terminee_est_refuse_mais_reservee_est_permis()
    {
        var ctx = Ctx(o => { o.Ordonnances.ActivesMax = 20; o.Ordonnances.ParJourMax = 50; });
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        // Décision du titulaire du 2026-12-05 : une ordonnance réservée (ou réservée en partie) se laisse annuler ; les produits sont remis en vente
        foreach (var etat in new[] { "retire", "refuse_motif", "refuse_illisible", "expire", "signale", "sans_reponse" })
        {
            var e = await ctx.EnvoyerAsync(s, a);
            await ctx.VueAsync(e.Id, etat, 1, 1);
            var r = await ctx.Ordonnances.AnnulerAsync(s, e.Id, default);
            Assert.Equal((409, "etat_incompatible"), (r.Erreur!.Statut, r.Erreur.Code));
        }
        // Les états en cours se laissent annuler
        foreach (var etat in new[] { "chez_choix_1", "juge_conforme", "complement_en_proposition", "complement_en_attente_patient", "complement_en_confirmation", "reserve", "reserve_partiel" })
        {
            var e = await ctx.EnvoyerAsync(s, a);
            await ctx.VueAsync(e.Id, etat, 1, 1);
            Assert.True((await ctx.Ordonnances.AnnulerAsync(s, e.Id, default)).Succes, etat);
        }
    }

    [FactBase]
    public async Task Renvoi_apres_illisible_meme_officine_nouveau_dossier_lie_et_deux_renvois_au_plus()
    {
        var ctx = Ctx(o => o.Ordonnances.ActivesMax = 5);
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var b = ctx.Officine();
        var origine = await ctx.EnvoyerAsync(s, a, b);

        // Pas illisible : refusé
        Assert.Equal("etat_incompatible", (await ctx.Ordonnances.RenvoyerAsync(s, origine.Id, new(AideOrdonnances.Taille, 3, 1), default)).Erreur!.Code);
        await ctx.VueAsync(origine.Id, "refuse_illisible", 1, 2, "illisible");   // le 2e choix l'a trouvée illisible
        Assert.True((await ctx.Ordonnances.DetailAsync(s, origine.Id, default)).Valeur!.Renvoyable);

        var r1 = await ctx.Ordonnances.RenvoyerAsync(s, origine.Id, new(AideOrdonnances.Taille, 3, 1), default);
        Assert.True(r1.Succes, r1.Erreur?.Code);
        var choix = Assert.Single(r1.Valeur!.Choix);
        Assert.Equal((b.Id, 1), (choix.OfficineId, choix.Ordre));   // la même officine que le refus, seule
        Assert.Equal(origine.Id, ctx.Fixture.Base!.Scalaire<Guid>("SELECT renvoi_de FROM ordonnance WHERE id = @o", ("o", r1.Valeur.Id)));
        Assert.Equal("deja_renvoyee", (await ctx.Ordonnances.RenvoyerAsync(s, origine.Id, new(AideOrdonnances.Taille, 3, 1), default)).Erreur!.Code);
        Assert.False((await ctx.Ordonnances.DetailAsync(s, origine.Id, default)).Valeur!.Renvoyable);

        await ctx.EnvoyerMorceauxAsync(s, r1.Valeur.Id, b.Id, OfficineEssai.Enveloppe(b.CleId, AideOrdonnances.Taille));
        var element = Assert.IsType<ElementOrdonnanceV1>(Assert.Single(ctx.Sortants("ordonnance", r1.Valeur.Id)));
        Assert.Equal(origine.Id, element.RenvoiDe);

        // Deuxième renvoi
        await ctx.VueAsync(r1.Valeur.Id, "refuse_illisible", 1, 1, "illisible");
        Assert.Equal(1, (await ctx.Ordonnances.DetailAsync(s, r1.Valeur.Id, default)).Valeur!.RenvoisRestants);
        var r2 = await ctx.Ordonnances.RenvoyerAsync(s, r1.Valeur.Id, new(AideOrdonnances.Taille, 3, null), default);
        Assert.True(r2.Succes, r2.Erreur?.Code);
        await ctx.EnvoyerMorceauxAsync(s, r2.Valeur!.Id, b.Id, OfficineEssai.Enveloppe(b.CleId, AideOrdonnances.Taille));

        // Troisième : plus de renvoi
        await ctx.VueAsync(r2.Valeur.Id, "refuse_illisible", 1, 1, "illisible");
        var detail = (await ctx.Ordonnances.DetailAsync(s, r2.Valeur.Id, default)).Valeur!;
        Assert.Equal((0, false), (detail.RenvoisRestants, detail.Renvoyable));
        var epuise = await ctx.Ordonnances.RenvoyerAsync(s, r2.Valeur.Id, new(AideOrdonnances.Taille, 3, null), default);
        Assert.Equal((409, "renvois_epuises"), (epuise.Erreur!.Statut, epuise.Erreur.Code));
    }

    [FactBase]
    public async Task Renvoi_refuse_pour_un_envoi_inconnu_ou_inacheve_ou_une_taille_invalide()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        Assert.Equal(404, (await ctx.Ordonnances.RenvoyerAsync(s, Guid.NewGuid(), new(AideOrdonnances.Taille, 3, null), default)).Erreur!.Statut);
        var inacheve = await ctx.CreerEnvoiAsync(s, a);
        Assert.Equal(404, (await ctx.Ordonnances.RenvoyerAsync(s, inacheve.Id, new(AideOrdonnances.Taille, 3, null), default)).Erreur!.Statut);
        var e = await ctx.EnvoyerAsync(s, a);
        await ctx.VueAsync(e.Id, "refuse_illisible", 1, 1, "illisible");
        Assert.Equal(400, (await ctx.Ordonnances.RenvoyerAsync(s, e.Id, new(50, 1, null), default)).Erreur!.Statut);
    }

    private static PropositionVueV1 Proposition(string officineId, DateTimeOffset expire, bool horsWilaya = false) => new(officineId, horsWilaya, expire, "pharmacien");

    [FactBase]
    public async Task Reponse_a_la_proposition_accepter_ou_garder_son_choix_une_seule_fois()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var b = ctx.Officine();
        var e = await ctx.EnvoyerAsync(s, a);
        await ctx.VueAsync(e.Id, "complement_en_attente_patient", 1, 1, proposition: Proposition(b.Id, ctx.Horloge.GetUtcNow().AddMinutes(30)));
        var detail = (await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!;
        Assert.Equal((b.Id, false, false), (detail.Proposition!.Officine.Id, detail.Proposition.HorsWilaya, detail.Proposition.Repondue));

        Assert.True((await ctx.Ordonnances.RepondreAsync(s, e.Id, true, false, default)).Succes);
        var element = Assert.IsType<ElementReponsePropositionV1>(Assert.Single(ctx.Sortants("reponse_proposition", e.Id)));
        Assert.Equal((true, false, s.Pseudonyme), (element.Accepte, element.AccordHorsWilaya, element.Pseudonyme));
        Assert.True((await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!.Proposition!.Repondue);
        var deux = await ctx.Ordonnances.RepondreAsync(s, e.Id, false, false, default);
        Assert.Equal((409, "deja_repondu"), (deux.Erreur!.Statut, deux.Erreur.Code));

        // Une nouvelle proposition du central se répond de nouveau
        await ctx.VueAsync(e.Id, "complement_en_attente_patient", 2, 1, proposition: Proposition(ctx.Officine().Id, ctx.Horloge.GetUtcNow().AddMinutes(30)));
        Assert.False((await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!.Proposition!.Repondue);
        Assert.True((await ctx.Ordonnances.RepondreAsync(s, e.Id, false, false, default)).Succes);   // garder son choix
        Assert.False(ctx.Sortants("reponse_proposition", e.Id).Cast<ElementReponsePropositionV1>().Last().Accepte);
    }

    [FactBase]
    public async Task Proposition_hors_wilaya_exige_l_accord_explicite_pour_accepter()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var loin = ctx.Officine(wilaya: "31", wilayaNom: "Oran");
        var e = await ctx.EnvoyerAsync(s, a);
        await ctx.VueAsync(e.Id, "complement_en_attente_patient", 1, 1, proposition: Proposition(loin.Id, ctx.Horloge.GetUtcNow().AddMinutes(30), horsWilaya: true));
        var sans = await ctx.Ordonnances.RepondreAsync(s, e.Id, true, false, default);
        Assert.Equal((400, "accord_requis"), (sans.Erreur!.Statut, sans.Erreur.Code));
        Assert.Empty(ctx.Sortants("reponse_proposition", e.Id));
        Assert.True((await ctx.Ordonnances.RepondreAsync(s, e.Id, true, true, default)).Succes);
        var element = Assert.IsType<ElementReponsePropositionV1>(Assert.Single(ctx.Sortants("reponse_proposition", e.Id)));
        Assert.True(element.AccordHorsWilaya);
    }

    [FactBase]
    public async Task Refuser_une_proposition_hors_wilaya_n_exige_aucun_accord_et_n_en_donne_aucun()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine());
        await ctx.VueAsync(e.Id, "complement_en_attente_patient", 1, 1, proposition: Proposition(ctx.Officine(wilaya: "31", wilayaNom: "Oran").Id, ctx.Horloge.GetUtcNow().AddMinutes(30), true));
        Assert.True((await ctx.Ordonnances.RepondreAsync(s, e.Id, false, true, default)).Succes);   // « garder mon choix » : l'accord n'est pas retenu
        Assert.False(Assert.IsType<ElementReponsePropositionV1>(Assert.Single(ctx.Sortants("reponse_proposition", e.Id))).AccordHorsWilaya);
    }

    [FactBase]
    public async Task Proposition_expiree_ou_hors_etat_refusee()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine());
        Assert.Equal("etat_incompatible", (await ctx.Ordonnances.RepondreAsync(s, e.Id, true, false, default)).Erreur!.Code);   // état « recu »
        await ctx.VueAsync(e.Id, "complement_en_attente_patient", 1, 1, proposition: Proposition(ctx.Officine().Id, ctx.Horloge.GetUtcNow().AddMinutes(30)));
        ctx.Horloge.Avancer(TimeSpan.FromMinutes(31));
        Assert.Equal("proposition_expiree", (await ctx.Ordonnances.RepondreAsync(s, e.Id, true, false, default)).Erreur!.Code);
        Assert.Equal(404, (await ctx.Ordonnances.RepondreAsync(s, Guid.NewGuid(), true, false, default)).Erreur!.Statut);
        // État d'attente sans proposition dans la vue
        var f = await ctx.EnvoyerAsync(s, ctx.Officine());
        await ctx.VueAsync(f.Id, "complement_en_attente_patient", 1, 1);
        Assert.Equal("etat_incompatible", (await ctx.Ordonnances.RepondreAsync(s, f.Id, true, false, default)).Erreur!.Code);
    }

    [FactBase]
    public async Task Ajout_d_une_officine_apres_manquant_partout()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var e = await ctx.EnvoyerAsync(s, a);
        var nouvelle = ctx.Officine();
        // Aucun « manquant partout » encore
        await ctx.VueAsync(e.Id, "reserve_partiel", 1, 1, manquants: [new("Produit Y", 1, "a_voir_comptoir")]);
        Assert.Equal("etat_incompatible", (await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, nouvelle.Id, default)).Erreur!.Code);
        await ctx.VueAsync(e.Id, "reserve_partiel", 2, 1, manquants: [new("Produit X", 1, "manquant_partout")]);

        Assert.True((await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, nouvelle.Id, default)).Succes);
        var element = Assert.IsType<ElementAjoutOfficineV1>(Assert.Single(ctx.Sortants("ajout_officine", e.Id)));
        Assert.Equal((nouvelle.Id, s.Pseudonyme), (element.OfficineId, element.Pseudonyme));
        Assert.Equal([nouvelle.Id], (await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!.Ajouts.Select(x => x.Id));
        Assert.Equal("deja_ajoutee", (await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, nouvelle.Id, default)).Erreur!.Code);
        Assert.Equal("deja_ajoutee", (await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, a.Id, default)).Erreur!.Code);   // un de ses choix
        Assert.Equal(422, (await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, "inconnue" + Guid.NewGuid().ToString("N")[..6], default)).Erreur!.Statut);
        Assert.Equal(422, (await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, ctx.Officine(actif: false).Id, default)).Erreur!.Statut);
        Assert.Equal(400, (await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, "mauvais id", default)).Erreur!.Statut);
        Assert.Equal(400, (await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, null, default)).Erreur!.Statut);

        Assert.True((await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, ctx.Officine().Id, default)).Succes);
        Assert.True((await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, ctx.Officine().Id, default)).Succes);
        Assert.Equal("limite_ajouts", (await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, ctx.Officine().Id, default)).Erreur!.Code);

        // Dossier terminé : plus d'ajout
        await ctx.VueAsync(e.Id, "retire", 3, 1, manquants: [new("Produit X", 1, "manquant_partout")]);
        Assert.Equal("etat_incompatible", (await ctx.Ordonnances.AjouterOfficineAsync(s, e.Id, ctx.Officine().Id, default)).Erreur!.Code);
    }
}

/// <summary>Recours, suppression de compte et entretien.</summary>
[Collection("base")]
public class RecoursEtSuppressionTests(FixtureBase fixture)
{
    private Contexte Ctx(Action<OptionsPatient>? regler = null) => fixture.Nouveau(AideOrdonnances.Options(regler));

    [FactBase]
    public async Task Recours_apres_suspension_un_seul_par_decision_et_texte_borne()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var actif = await ctx.Recours.DeposerAsync(s, "suspension", "x", default);
        Assert.Equal((409, "etat_incompatible"), (actif.Erreur!.Statut, actif.Erreur.Code));
        await ctx.Sanctions.SuspendreAsync(s.Pseudonyme, default);
        s = await ctx.RechargerAsync(s);

        Assert.Equal(400, (await ctx.Recours.DeposerAsync(s, "autre", "x", default)).Erreur!.Statut);
        Assert.Equal(400, (await ctx.Recours.DeposerAsync(s, null, "x", default)).Erreur!.Statut);
        Assert.Equal(400, (await ctx.Recours.DeposerAsync(s, "suspension", new string('a', 501), default)).Erreur!.Statut);
        Assert.Equal(400, (await ctx.Recours.DeposerAsync(s, "suspension", "ligne\u0007", default)).Erreur!.Statut);
        Assert.Equal("etat_incompatible", (await ctx.Recours.DeposerAsync(s, "cloture", "x", default)).Erreur!.Code);   // le compte n'est pas clos

        var r = await ctx.Recours.DeposerAsync(s, "suspension", "  Je conteste.  ", default);
        Assert.True(r.Succes, r.Erreur?.Code);
        Assert.Equal(("suspension", "ouvert"), (r.Valeur!.Decision, r.Valeur.Etat));
        Assert.Null(r.Valeur.Reponse);
        Assert.Equal("recours_deja_depose", (await ctx.Recours.DeposerAsync(s, "suspension", "encore", default)).Erreur!.Code);

        var element = Assert.IsType<ElementRecoursV1>(Assert.Single(ctx.Sortants("recours"), x => x is ElementRecoursV1 e && e.Pseudonyme == s.Pseudonyme));
        Assert.Equal((r.Valeur.Id, "suspension", "Je conteste."), (element.RecoursId, element.Decision, element.Texte));
        var liste = await ctx.Recours.ListerAsync(s, default);
        Assert.Equal([r.Valeur.Id], liste.Select(x => x.Id));
    }

    [FactBase]
    public async Task Recours_apres_cloture_et_sans_texte()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        await ctx.Sanctions.ConfirmerSignalementAsync(s.Pseudonyme, default);
        s = await ctx.RechargerAsync(s);
        var r = await ctx.Recours.DeposerAsync(s, "cloture", null, default);
        Assert.True(r.Succes, r.Erreur?.Code);
        var element = Assert.IsType<ElementRecoursV1>(Assert.Single(ctx.Sortants("recours"), x => x is ElementRecoursV1 e && e.Pseudonyme == s.Pseudonyme));
        Assert.Null(element.Texte);
        Assert.Equal("cloture", element.Decision);
    }

    [FactBase]
    public async Task Une_nouvelle_decision_permet_un_nouveau_recours()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        await ctx.Sanctions.SuspendreAsync(s.Pseudonyme, default);
        Assert.True((await ctx.Recours.DeposerAsync(await ctx.RechargerAsync(s), "suspension", null, default)).Succes);
        ctx.Horloge.Avancer(TimeSpan.FromDays(2));
        await ctx.Sanctions.RetablirAsync(s.Pseudonyme, default);
        ctx.Horloge.Avancer(TimeSpan.FromDays(2));
        await ctx.Sanctions.SuspendreAsync(s.Pseudonyme, default);   // nouvelle suspension : nouvelle date de décision
        Assert.True((await ctx.Recours.DeposerAsync(await ctx.RechargerAsync(s), "suspension", null, default)).Succes);
        Assert.Equal(2, (await ctx.Recours.ListerAsync(s, default)).Count);
    }

    [FactBase]
    public async Task Suppression_du_compte_avec_des_dossiers_annonce_le_pseudonyme_et_les_ordonnances_au_central()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var e1 = await ctx.EnvoyerAsync(s, a);
        var e2 = await ctx.EnvoyerAsync(s, a);
        var inacheve = await ctx.CreerEnvoiAsync(s, a);
        Assert.True((await ctx.Comptes.SupprimerAsync(s, default)).Succes);
        var element = Assert.IsType<ElementCompteSupprimeV1>(Assert.Single(ctx.Sortants("compte_supprime"), x => x is ElementCompteSupprimeV1 c && c.Pseudonyme == s.Pseudonyme));
        Assert.Equal(new[] { e1.Id, e2.Id }.Order(), element.OrdonnanceIds.Order());   // l'envoi inachevé n'a jamais été connu du central
        Assert.DoesNotContain(inacheve.Id, element.OrdonnanceIds);
        // Tout est effacé ici
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM ordonnance WHERE compte_id = @c", ("c", s.CompteId)));
        Assert.Equal(0L, ctx.Morceaux(e1.Id) + ctx.Morceaux(e2.Id) + ctx.Morceaux(inacheve.Id));
        Assert.Empty(ctx.Sortants("ordonnance", e1.Id));
    }

    [FactBase]
    public async Task Suppression_d_un_compte_sans_dossier_n_annonce_rien()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        await ctx.CreerEnvoiAsync(s, ctx.Officine());   // envoi inachevé seulement
        Assert.True((await ctx.Comptes.SupprimerAsync(s, default)).Succes);
        Assert.DoesNotContain(ctx.Sortants("compte_supprime"), x => ((ElementCompteSupprimeV1)x).Pseudonyme == s.Pseudonyme);
        var autre = await ctx.ActifAsync();
        Assert.True((await ctx.Comptes.SupprimerAsync(autre, default)).Succes);
        Assert.DoesNotContain(ctx.Sortants("compte_supprime"), x => ((ElementCompteSupprimeV1)x).Pseudonyme == autre.Pseudonyme);
    }
}

/// <summary>Effacements périodiques propres aux ordonnances (base dédiée : l'entretien est global).</summary>
public class EntretienOrdonnancesTests(FixtureBase fixture) : IClassFixture<FixtureBase>
{
    private Contexte Ctx(Action<OptionsPatient>? regler = null) => fixture.Nouveau(AideOrdonnances.Options(regler));

    [FactBase]
    public async Task Un_envoi_jamais_termine_est_efface_apres_24_heures()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var creee = await ctx.CreerEnvoiAsync(s, a);
        await ctx.Ordonnances.RecevoirMorceauAsync(s, creee.Id, a.Id, 0, OfficineEssai.Enveloppe(a.CleId, AideOrdonnances.Taille)[..AideOrdonnances.Morceau], default);
        ctx.Horloge.Avancer(TimeSpan.FromHours(23));
        Assert.Equal(0, (await ctx.Entretien.ExecuterAsync(default)).EnvoisIncomplets);
        Assert.Equal(1L, ctx.Morceaux(creee.Id));
        ctx.Horloge.Avancer(TimeSpan.FromHours(2));
        Assert.Equal(1, (await ctx.Entretien.ExecuterAsync(default)).EnvoisIncomplets);
        Assert.Equal(0L, ctx.Morceaux(creee.Id));
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM ordonnance WHERE id = @o", ("o", creee.Id)));
    }

    [FactBase]
    public async Task Les_enveloppes_jamais_relevees_sont_effacees_a_7_jours_et_le_dossier_expire()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine());
        ctx.Horloge.Avancer(TimeSpan.FromDays(6) + TimeSpan.FromHours(23));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.Equal(3L, ctx.Morceaux(e.Id));   // pas encore 7 jours
        ctx.Horloge.Avancer(TimeSpan.FromHours(2));
        var r = await ctx.Entretien.ExecuterAsync(default);
        Assert.True(r.EnveloppesPerimees >= 1);
        Assert.Equal(0L, ctx.Morceaux(e.Id));
        Assert.Equal(("effacee", "expire"), (ctx.Statut(e.Id), ctx.Etat(e.Id)));
        Assert.Empty(ctx.Sortants("ordonnance", e.Id));
        Assert.Equal("expire", (await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!.Etat);
    }

    [FactBase]
    public async Task Un_dossier_reserve_dont_les_enveloppes_n_ont_jamais_ete_relevees_expire_aussi()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine());
        await ctx.VueAsync(e.Id, "reserve", 1, 1, reservations: [AideOrdonnances.Reservation("x")]);
        ctx.Horloge.Avancer(TimeSpan.FromDays(8));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.Equal("expire", ctx.Etat(e.Id));   // « reserve » n'est pas terminal et personne n'a relevé l'ordonnance en 7 jours
    }

    [FactBase]
    public async Task Les_dossiers_termines_sont_effaces_apres_leur_conservation()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var termine = await ctx.EnvoyerAsync(s, a);
        await ctx.VueAsync(termine.Id, "retire", 1, 1);
        ctx.Horloge.Avancer(TimeSpan.FromDays(29));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.Equal(1L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM ordonnance WHERE id = @o", ("o", termine.Id)));
        ctx.Horloge.Avancer(TimeSpan.FromDays(2));
        Assert.True((await ctx.Entretien.ExecuterAsync(default)).DossiersTermines >= 1);
        Assert.Equal(0L, ctx.Fixture.Base.Scalaire<long>("SELECT count(*) FROM ordonnance WHERE id = @o", ("o", termine.Id)));
    }

    [FactBase]
    public async Task Un_compte_inactif_depuis_2_ans_avec_des_dossiers_est_efface_et_annonce_au_central()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var e1 = await ctx.EnvoyerAsync(s, a);
        var e2 = await ctx.EnvoyerAsync(s, a);
        var inacheve = await ctx.CreerEnvoiAsync(s, a);
        var recent = await ctx.ActifAsync();
        var e3 = await ctx.EnvoyerAsync(recent, a);
        ctx.Horloge.Avancer(TimeSpan.FromDays(600));
        await ctx.Depot.ProlongerSessionAsync(recent.SessionId, recent.CompteId, ctx.Horloge.Maintenant, ctx.Horloge.Maintenant.AddDays(30), default);   // connexion : compteur remis à zéro
        ctx.Horloge.Avancer(TimeSpan.FromDays(131));   // 731 jours sans connexion pour le premier compte seulement
        var r = await ctx.Entretien.ExecuterAsync(default);
        Assert.True(r.ComptesInactifs >= 1);
        // Le compte et ses dossiers sont effacés ici
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM compte WHERE id = @c", ("c", s.CompteId)));
        Assert.Equal(0L, ctx.Fixture.Base.Scalaire<long>("SELECT count(*) FROM ordonnance WHERE compte_id = @c", ("c", s.CompteId)));
        // Le central est prévenu comme pour une suppression demandée par le patient : pseudonyme et ordonnances connues du central, jamais l'envoi inachevé
        var element = Assert.IsType<ElementCompteSupprimeV1>(Assert.Single(ctx.Sortants("compte_supprime"), x => x is ElementCompteSupprimeV1 c && c.Pseudonyme == s.Pseudonyme));
        Assert.Equal(new[] { e1.Id, e2.Id }.Order(), element.OrdonnanceIds.Order());
        Assert.DoesNotContain(inacheve.Id, element.OrdonnanceIds);
        // Un compte récemment connecté n'est ni effacé ni annoncé
        Assert.NotNull(await ctx.Depot.CompteParIdAsync(recent.CompteId, default));
        Assert.DoesNotContain(ctx.Sortants("compte_supprime"), x => ((ElementCompteSupprimeV1)x).Pseudonyme == recent.Pseudonyme);
        Assert.Equal(1L, ctx.Fixture.Base.Scalaire<long>("SELECT count(*) FROM ordonnance WHERE id = @o", ("o", e3.Id)));
    }

    [FactBase]
    public async Task Un_compte_inactif_sans_dossier_n_annonce_rien_au_central()
    {
        var ctx = Ctx();
        var vide = await ctx.ActifAsync();
        var inacheve = await ctx.ActifAsync();
        await ctx.CreerEnvoiAsync(inacheve, ctx.Officine());   // envoi inachevé seulement : jamais connu du central
        ctx.Horloge.Avancer(TimeSpan.FromDays(731));
        Assert.True((await ctx.Entretien.ExecuterAsync(default)).ComptesInactifs >= 2);
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM compte WHERE id IN (@a, @b)", ("a", vide.CompteId), ("b", inacheve.CompteId)));
        Assert.DoesNotContain(ctx.Sortants("compte_supprime"), x => ((ElementCompteSupprimeV1)x).Pseudonyme == vide.Pseudonyme || ((ElementCompteSupprimeV1)x).Pseudonyme == inacheve.Pseudonyme);
    }

    [FactBase]
    public async Task Les_evenements_du_relais_de_plus_de_30_jours_sont_oublies()
    {
        var ctx = Ctx();
        var id = Guid.NewGuid();
        await ctx.DepotOrd.MarquerEvenementTraiteAsync(id, "ok", null, ctx.Horloge.GetUtcNow(), default);
        ctx.Horloge.Avancer(TimeSpan.FromDays(29));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.NotNull(await ctx.DepotOrd.EvenementTraiteAsync(id, default));
        ctx.Horloge.Avancer(TimeSpan.FromDays(2));
        Assert.True((await ctx.Entretien.ExecuterAsync(default)).EvenementsRelais >= 1);
        Assert.Null(await ctx.DepotOrd.EvenementTraiteAsync(id, default));
    }
}
