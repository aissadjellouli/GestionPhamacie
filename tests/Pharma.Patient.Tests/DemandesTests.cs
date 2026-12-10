using System.Security.Cryptography;
using System.Text.Json;
using Pharma.Patient.Demandes;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Tests;

/// <summary>
/// Premières demandes par lien sécurisé (version légère, sous-lot 1f, script qarib 007) : lien reçu du central (empreintes seulement), même réponse
/// pour tout lien inutilisable, 5 codes faux puis blocage remonté à l'éditeur, usage unique, photo chiffrée contrôlée (en-tête, taille, empreinte),
/// relève puis effacement à l'accusé, annulation qui l'emporte, purge.
/// </summary>
[Collection("base")]
public class DemandesTests(FixtureBase fixture)
{
    private const string CodeJuste = "482913";

    private sealed record Lien(Guid Id, string Jeton, string ClePublique, string CleId);

    private static Contexte Ctx(FixtureBase f) => f.Nouveau(new OptionsPatient { Ouvert = true, Demandes = { Ouvertes = true } });

    private static async Task<Lien> CreerLienAsync(Contexte ctx, DateTimeOffset? expire = null)
    {
        var jeton = RandomNumberGenerator.GetBytes(32);
        var texte = OfficineEssai.Base64Url(jeton);
        var cle = OfficineEssai.NouvelleClePublique();
        var id = Guid.NewGuid();
        var e = new EvenementLienDemandeV1(Guid.NewGuid(), id, Convert.ToHexStringLower(SHA256.HashData(jeton)), EmpreinteCodeDemandeV1.Calculer(id, CodeJuste),
            expire ?? ctx.Horloge.GetUtcNow().AddDays(7), "p***@exemple.dz", OfficineEssai.CleIdDe(cle), cle);
        Assert.Equal("ok", await ctx.Demandes.RecevoirLienAsync(e, ctx.Horloge.GetUtcNow(), default));
        return new Lien(id, texte, cle, OfficineEssai.CleIdDe(cle));
    }

    private static DepotDemandeDto Depot(string jeton, string code = CodeJuste, int taille = 700_000, string formule = "legere") =>
        new(jeton, code, formule, new OfficineDemandeDto("Pharmacie Essai", "1 rue des Essais", "16", 1601, "0550 00 00 01"),
            new TitulaireDemandeDto("Titulaire Essai", null), new PieceDemandeDto("agrement", "AG-1234", taille, (taille + 512 * 1024 - 1) / (512 * 1024)), "2026-12-10-1");

    private static async Task<DepotOuvertDto> OuvrirAsync(Contexte ctx, Lien l, int taille = 700_000)
    {
        var r = await ctx.Demandes.DeposerAsync(Depot(l.Jeton, taille: taille), default);
        Assert.True(r.Succes, r.Erreur?.Code);
        return r.Valeur!;
    }

    private static async Task<MorceauDemandeDto> EnvoyerToutAsync(Contexte ctx, Lien l, DepotOuvertDto d, int taille = 700_000, byte[]? envoyee = null)
    {
        var enveloppe = envoyee ?? OfficineEssai.Enveloppe(l.CleId, taille);
        MorceauDemandeDto? dernier = null;
        for (var n = 0; n * d.TailleMorceauMax < taille; n++)
        {
            var morceau = enveloppe.AsSpan(n * d.TailleMorceauMax, Math.Min(d.TailleMorceauMax, taille - n * d.TailleMorceauMax)).ToArray();
            var r = await ctx.Demandes.RecevoirMorceauAsync(d.Id, d.Secret, n, morceau, default);
            Assert.True(r.Succes, r.Erreur?.Code);
            dernier = r.Valeur;
        }
        return dernier!;
    }

    private static long FileDemandes(Contexte ctx, Guid lien) =>
        ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM relais_sortant WHERE type = 'demande_tracodex' AND contenu ->> 'lienId' = @l", ("l", lien.ToString("D")));

    [FactBase]
    public async Task Un_lien_valable_montre_seulement_l_indice_la_validite_les_essais_et_la_cle_de_l_editeur()
    {
        var ctx = Ctx(fixture);
        var l = await CreerLienAsync(ctx);
        var r = await ctx.Demandes.ConsulterAsync(l.Jeton, default);
        Assert.True(r.Succes);
        Assert.Equal(("p***@exemple.dz", 5, l.CleId, l.ClePublique), (r.Valeur!.Indice, r.Valeur.EssaisRestants, r.Valeur.Cle.Id, r.Valeur.Cle.Publique));
        // Ni le jeton ni le code ne sont gardés : seulement leurs empreintes
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM lien_demande WHERE id = @i AND (code_empreinte = @c OR position(convert_to(@j, 'UTF8') in jeton_sha256) > 0)",
            ("i", l.Id), ("c", CodeJuste), ("j", l.Jeton)));
    }

    [FactBase]
    public async Task Inconnu_mal_forme_echu_annule_ou_utilise_meme_reponse_lien_invalide()
    {
        var ctx = Ctx(fixture);
        Assert.Equal("lien_invalide", (await ctx.Demandes.ConsulterAsync(OfficineEssai.Base64Url(RandomNumberGenerator.GetBytes(32)), default)).Erreur!.Code);
        Assert.Equal("lien_invalide", (await ctx.Demandes.ConsulterAsync("court", default)).Erreur!.Code);
        Assert.Equal("lien_invalide", (await ctx.Demandes.ConsulterAsync(null, default)).Erreur!.Code);

        var echu = await CreerLienAsync(ctx, ctx.Horloge.GetUtcNow().AddHours(1));
        ctx.Horloge.Avancer(TimeSpan.FromHours(2));
        var r = await ctx.Demandes.ConsulterAsync(echu.Jeton, default);
        Assert.Equal((404, "lien_invalide"), (r.Erreur!.Statut, r.Erreur.Code));

        var annule = await CreerLienAsync(ctx);
        Assert.Equal("ok", await ctx.Demandes.AnnulerLienAsync(new EvenementLienAnnuleV1(Guid.NewGuid(), annule.Id), ctx.Horloge.GetUtcNow(), default));
        Assert.Equal("lien_invalide", (await ctx.Demandes.ConsulterAsync(annule.Jeton, default)).Erreur!.Code);
        Assert.Equal("lien_invalide", (await ctx.Demandes.DeposerAsync(Depot(annule.Jeton), default)).Erreur!.Code);
    }

    [FactBase]
    public async Task Cinq_codes_faux_bloquent_le_lien_et_previennent_l_editeur_meme_avec_le_bon_code_ensuite()
    {
        var ctx = Ctx(fixture);
        var l = await CreerLienAsync(ctx);
        for (var i = 1; i <= 4; i++)
        {
            var r = await ctx.Demandes.DeposerAsync(Depot(l.Jeton, code: "000000"), default);
            Assert.Equal((422, "code_faux"), (r.Erreur!.Statut, r.Erreur.Code));
            Assert.Equal(5 - i, (await ctx.Demandes.ConsulterAsync(l.Jeton, default)).Valeur!.EssaisRestants);
        }
        var cinquieme = await ctx.Demandes.DeposerAsync(Depot(l.Jeton, code: "111111"), default);
        Assert.Equal((423, "lien_bloque"), (cinquieme.Erreur!.Statut, cinquieme.Erreur.Code));
        Assert.Equal("lien_invalide", (await ctx.Demandes.DeposerAsync(Depot(l.Jeton), default)).Erreur!.Code);
        Assert.Equal(1L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM relais_sortant WHERE type = 'lien_bloque' AND contenu ->> 'lienId' = @l", ("l", l.Id.ToString("D"))));
    }

    [FactBase]
    public async Task Un_champ_refuse_ne_consomme_aucun_essai_et_aucun_texte_libre_n_est_admis()
    {
        var ctx = Ctx(fixture);
        var l = await CreerLienAsync(ctx);
        var d = Depot(l.Jeton, code: "000000");
        Assert.Equal("champ_formule", (await ctx.Demandes.DeposerAsync(d with { Formule = "autre" }, default)).Erreur!.Code);
        Assert.Equal("champ_nom", (await ctx.Demandes.DeposerAsync(d with { Officine = d.Officine! with { Nom = "a\u0007b" } }, default)).Erreur!.Code);
        Assert.Equal("champ_telephone", (await ctx.Demandes.DeposerAsync(d with { Officine = d.Officine! with { Telephone = "abc" } }, default)).Erreur!.Code);
        Assert.Equal("champ_piece", (await ctx.Demandes.DeposerAsync(d with { Piece = d.Piece! with { Nature = "registre" } }, default)).Erreur!.Code);
        Assert.Equal("champ_texte", (await ctx.Demandes.DeposerAsync(d with { VersionTexte = "ancienne" }, default)).Erreur!.Code);
        Assert.Equal("champ_morceaux", (await ctx.Demandes.DeposerAsync(d with { Piece = d.Piece! with { Morceaux = 9 } }, default)).Erreur!.Code);
        Assert.Equal(413, (await ctx.Demandes.DeposerAsync(d with { Piece = d.Piece! with { Taille = 6_000_000, Morceaux = 12 } }, default)).Erreur!.Statut);
        Assert.Equal("champ_code", (await ctx.Demandes.DeposerAsync(d with { Code = "12ab56" }, default)).Erreur!.Code);
        Assert.Equal(5, (await ctx.Demandes.ConsulterAsync(l.Jeton, default)).Valeur!.EssaisRestants);
    }

    [FactBase]
    public async Task Demande_complete_relevee_une_seule_fois_puis_effacee_a_l_accuse_et_lien_a_usage_unique()
    {
        var ctx = Ctx(fixture);
        var l = await CreerLienAsync(ctx);
        var d = await OuvrirAsync(ctx, l);
        var envoyee = OfficineEssai.Enveloppe(l.CleId, 700_000);
        var fin = await EnvoyerToutAsync(ctx, l, d, envoyee: envoyee);
        Assert.True(fin.Complet);
        Assert.Equal(1L, FileDemandes(ctx, l.Id));
        // Usage unique : le lien est refusé désormais
        Assert.Equal("lien_invalide", (await ctx.Demandes.ConsulterAsync(l.Jeton, default)).Erreur!.Code);
        Assert.Equal("lien_invalide", (await ctx.Demandes.DeposerAsync(Depot(l.Jeton), default)).Erreur!.Code);

        // Élément relevé : champs, clé, taille, empreinte de l'enveloppe entière
        var (idFile, contenu) = (ctx.Fixture.Base!.Scalaire<long>("SELECT id FROM relais_sortant WHERE demande_id = @d", ("d", d.Id)),
            ctx.Fixture.Base!.Scalaire<string>("SELECT contenu::text FROM relais_sortant WHERE demande_id = @d", ("d", d.Id)));
        var e = Assert.IsType<ElementDemandeTracodexV1>(JsonSerializer.Deserialize<ElementReleveV1>(contenu, JsonRelais.Options));
        Assert.Equal(("legere", "Pharmacie Essai", "0550000001", "AG-1234", l.CleId, 700_000, 2), (e.Formule, e.Champs.OfficineNom, e.Champs.Telephone, e.Champs.PieceNumero, e.CleId, e.Taille, e.Morceaux));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(envoyee)), e.Empreinte);
        Assert.NotNull(await ctx.Demandes.MorceauPourRelaisAsync(d.Id, 1, default));

        await ctx.Depot.TransactionAsync(async tx => await ctx.DepotOrd.AccuserAsync(tx, [idFile], ctx.Horloge.GetUtcNow(), default), default);
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM demande_depot WHERE id = @d", ("d", d.Id)));
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM demande_morceau WHERE depot_id = @d", ("d", d.Id)));
        Assert.Null(await ctx.Demandes.MorceauPourRelaisAsync(d.Id, 1, default));
        Assert.Equal("utilise", ctx.Fixture.Base!.Scalaire<string>("SELECT etat FROM lien_demande WHERE id = @l", ("l", l.Id)));
    }

    [FactBase]
    public async Task Morceaux_sans_secret_ou_avec_un_autre_secret_introuvables_et_en_tete_controle()
    {
        var ctx = Ctx(fixture);
        var l = await CreerLienAsync(ctx);
        var d = await OuvrirAsync(ctx, l);
        var enveloppe = OfficineEssai.Enveloppe(l.CleId, 700_000);
        var premier = enveloppe[..d.TailleMorceauMax];
        Assert.Equal((404, "introuvable"), Code(await ctx.Demandes.RecevoirMorceauAsync(d.Id, null, 0, premier, default)));
        Assert.Equal((404, "introuvable"), Code(await ctx.Demandes.RecevoirMorceauAsync(d.Id, OfficineEssai.Base64Url(RandomNumberGenerator.GetBytes(32)), 0, premier, default)));
        Assert.Equal((404, "introuvable"), Code(await ctx.Demandes.RecevoirMorceauAsync(Guid.NewGuid(), d.Secret, 0, premier, default)));
        // Enveloppe chiffrée pour une autre clé que celle de l'éditeur : refusée
        var autre = OfficineEssai.Enveloppe(OfficineEssai.CleIdDe(OfficineEssai.NouvelleClePublique()), 700_000)[..d.TailleMorceauMax];
        Assert.Equal((409, "cle_obsolete"), Code(await ctx.Demandes.RecevoirMorceauAsync(d.Id, d.Secret, 0, autre, default)));
        var faux = (byte[])premier.Clone(); faux[0] = 0x02;
        Assert.Equal((422, "enveloppe_invalide"), Code(await ctx.Demandes.RecevoirMorceauAsync(d.Id, d.Secret, 0, faux, default)));
        Assert.Equal((400, "parametres"), Code(await ctx.Demandes.RecevoirMorceauAsync(d.Id, d.Secret, 2, premier, default)));
        Assert.Equal((413, "trop_gros"), Code(await ctx.Demandes.RecevoirMorceauAsync(d.Id, d.Secret, 1, new byte[d.TailleMorceauMax + 1], default)));
        // Taille incohérente : tout est effacé, à recommencer
        Assert.True((await ctx.Demandes.RecevoirMorceauAsync(d.Id, d.Secret, 0, premier, default)).Succes);
        Assert.Equal((422, "taille_incoherente"), Code(await ctx.Demandes.RecevoirMorceauAsync(d.Id, d.Secret, 1, new byte[10], default)));
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM demande_morceau WHERE depot_id = @d", ("d", d.Id)));
        Assert.Equal(0L, FileDemandes(ctx, l.Id));
    }

    private static (int, string) Code<T>(Pharma.Patient.Comptes.Resultat<T> r) => (r.Erreur!.Statut, r.Erreur.Code);

    [FactBase]
    public async Task Un_nouveau_depot_apres_coupure_remplace_le_precedent()
    {
        var ctx = Ctx(fixture);
        var l = await CreerLienAsync(ctx);
        var premier = await OuvrirAsync(ctx, l);
        var second = await OuvrirAsync(ctx, l);
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM demande_depot WHERE id = @d", ("d", premier.Id)));
        Assert.True((await EnvoyerToutAsync(ctx, l, second)).Complet);
    }

    [FactBase]
    public async Task L_annulation_l_emporte_la_demande_non_relevee_est_effacee()
    {
        var ctx = Ctx(fixture);
        var l = await CreerLienAsync(ctx);
        var d = await OuvrirAsync(ctx, l);
        await EnvoyerToutAsync(ctx, l, d);
        Assert.Equal(1L, FileDemandes(ctx, l.Id));
        Assert.Equal("ok", await ctx.Demandes.AnnulerLienAsync(new EvenementLienAnnuleV1(Guid.NewGuid(), l.Id), ctx.Horloge.GetUtcNow(), default));
        Assert.Equal(0L, FileDemandes(ctx, l.Id));
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM demande_morceau WHERE depot_id = @d", ("d", d.Id)));
        Assert.Equal("annule", ctx.Fixture.Base!.Scalaire<string>("SELECT etat FROM lien_demande WHERE id = @l", ("l", l.Id)));
        Assert.Equal("lien_inconnu", await ctx.Demandes.AnnulerLienAsync(new EvenementLienAnnuleV1(Guid.NewGuid(), Guid.NewGuid()), ctx.Horloge.GetUtcNow(), default));
    }

    [FactBase]
    public async Task Evenement_lien_refuse_si_empreintes_validite_ou_cle_incoherentes()
    {
        var ctx = Ctx(fixture);
        var maintenant = ctx.Horloge.GetUtcNow();
        var cle = OfficineEssai.NouvelleClePublique();
        var bon = new EvenementLienDemandeV1(Guid.NewGuid(), Guid.NewGuid(), new string('a', 64), new string('b', 64), maintenant.AddDays(7), "x***@y.dz", OfficineEssai.CleIdDe(cle), cle);
        Assert.Equal("parametres", await ctx.Demandes.RecevoirLienAsync(bon with { CodeEmpreinte = "123456" }, maintenant, default));
        Assert.Equal("parametres", await ctx.Demandes.RecevoirLienAsync(bon with { JetonEmpreinte = "court" }, maintenant, default));
        Assert.Equal("validite", await ctx.Demandes.RecevoirLienAsync(bon with { ExpireLe = maintenant.AddDays(8) }, maintenant, default));
        Assert.Equal("validite", await ctx.Demandes.RecevoirLienAsync(bon with { ExpireLe = maintenant.AddMinutes(-1) }, maintenant, default));
        Assert.Equal("cle_invalide", await ctx.Demandes.RecevoirLienAsync(bon with { CleId = "0000000000000000" }, maintenant, default));
        Assert.Equal("cle_invalide", await ctx.Demandes.RecevoirLienAsync(bon with { ClePublique = new string('A', 87) }, maintenant, default));
        Assert.Equal("ok", await ctx.Demandes.RecevoirLienAsync(bon, maintenant, default));
        Assert.Equal("ok", await ctx.Demandes.RecevoirLienAsync(bon, maintenant, default));   // renvoi : rien ne change
    }

    [FactBase]
    public async Task Purge_depot_abandonne_rend_le_lien_et_efface_les_liens_echus()
    {
        var ctx = Ctx(fixture);
        var l = await CreerLienAsync(ctx);
        var d = await OuvrirAsync(ctx, l);
        ctx.Horloge.Avancer(TimeSpan.FromHours(3));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM demande_depot WHERE id = @d", ("d", d.Id)));
        Assert.Equal("actif", ctx.Fixture.Base!.Scalaire<string>("SELECT etat FROM lien_demande WHERE id = @l", ("l", l.Id)));
        ctx.Horloge.Avancer(TimeSpan.FromDays(15));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.Equal(0L, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM lien_demande WHERE id = @l", ("l", l.Id)));
    }

    [Fact]
    public void Caracteres_invisibles_refuses_dans_les_noms_et_l_adresse()
    {
        // Audit 1e, point 5 : Cc et Cf refusés (U+202E inverse le sens du texte, U+200B largeur nulle, U+E0041 étiquette), arabe admis
        Assert.Equal("صيدلية الأمل", ServiceDemandes.Texte(" صيدلية الأمل ", 2, 120));
        Assert.Null(ServiceDemandes.Texte("Pharmacie \u202Elema", 2, 120));
        Assert.Null(ServiceDemandes.Texte("Pharma\u200Bcie", 2, 120));
        Assert.Null(ServiceDemandes.Texte("Pharmacie\U000E0041", 2, 120));
        Assert.Null(ServiceDemandes.Texte("Pharma\tcie", 2, 120));
    }

    private static string RacineDepot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "PharmaOfficine.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("racine du dépôt introuvable");
    }

    [Fact]
    public void Le_morceau_verrouille_le_lien_avant_le_depot()
    {
        // Audit 1e, point 3 : même ordre de verrous que le dépôt (lien, puis dépôt), sinon blocage mutuel possible (erreur 500)
        var source = File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Patient", "Demandes", "ServiceDemandes.cs"));
        var morceau = source[source.IndexOf("RecevoirMorceauAsync(Guid id", StringComparison.Ordinal)..];
        Assert.True(morceau.IndexOf("dep.LienAsync(lienId, ct, tx, verrou: true)", StringComparison.Ordinal)
                    < morceau.IndexOf("dep.DepotAsync(tx, id, ct)", StringComparison.Ordinal));
        Assert.Contains("SELECT lien_id FROM demande_depot WHERE id = @id\"", File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Patient", "Demandes", "DepotDemandes.cs")));
    }
}
