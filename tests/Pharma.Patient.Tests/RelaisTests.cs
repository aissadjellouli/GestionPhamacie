using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Pharma.Patient.Comptes;
using Pharma.Patient.Ordonnances;
using Pharma.Patient.Relais;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Tests;

/// <summary>Aides communes aux essais du relais (appels signés par le central d'essai, directement sur le service).</summary>
internal static class AideRelais
{
    public static DateTimeOffset Maintenant(this Contexte ctx) => ctx.Horloge.GetUtcNow();

    public static async Task<ReponseRelais> AppelerAsync(this Contexte ctx, DemandeRelais d, string canal) => await ctx.Relais.TraiterAsync(d, canal, default);

    public static T Corps<T>(this ReponseRelais r) => JsonSerializer.Deserialize<T>(r.Corps!, JsonRelais.Options)!;

    public static async Task<ReponseReleveV1> ReleverAsync(this Contexte ctx, IEnumerable<long>? accuses = null, int limite = 100)
    {
        var r = await ctx.AppelerAsync(ctx.Central.Releve(ctx.Maintenant(), accuses, limite), SignatureRelais.CanalReleve);
        Assert.True(r.Succes, r.Code);
        return r.Corps<ReponseReleveV1>();
    }

    public static async Task<ReponseEvenementsV1> EvenementsAsync(this Contexte ctx, params EvenementRelaisV1[] evenements)
    {
        var r = await ctx.AppelerAsync(ctx.Central.Evenements(ctx.Maintenant(), evenements), SignatureRelais.CanalEvenements);
        Assert.True(r.Succes, r.Code);
        return r.Corps<ReponseEvenementsV1>();
    }

    public static async Task<ResultatEvenementV1> EvenementAsync(this Contexte ctx, EvenementRelaisV1 e) => Assert.Single((await ctx.EvenementsAsync(e)).Resultats);

    public static Guid Id() => Guid.NewGuid();

    public static DossierVueV1 Vue(Guid ordonnance, string etat, long version = 1, int? choix = null, string? motif = null, List<ReservationVueV1>? reservations = null,
        List<ManquantVueV1>? manquants = null, PropositionVueV1? proposition = null) =>
        new(ordonnance, version, etat, choix, motif, reservations ?? [], manquants ?? [], proposition);
}

/// <summary>Authentification et numérotation des appels du central (certificat épinglé, signature, fenêtre de temps, rejeu, idempotence).</summary>
public class RelaisAuthentificationTests(FixtureBase fixture) : IClassFixture<FixtureBase>
{
    private Contexte Ctx() => fixture.Nouveau(AideOrdonnances.Options());

    [FactBase]
    public async Task Releve_vide_signee_rend_200_et_une_liste_vide()
    {
        var ctx = Ctx();
        var r = await ctx.ReleverAsync();
        Assert.Empty(r.Elements);
        Assert.False(r.Reste);
        Assert.Equal(SignatureRelais.Format, r.Format);
    }

    [FactBase]
    public async Task Sans_certificat_ou_avec_un_autre_certificat_401()
    {
        var ctx = Ctx();
        var d = ctx.Central.Releve(ctx.Maintenant());
        Assert.Equal((401, "certificat"), Resume(await ctx.AppelerAsync(d with { Certificat = null }, SignatureRelais.CanalReleve)));
        Assert.Equal((401, "certificat"), Resume(await ctx.AppelerAsync(d with { Certificat = ctx.Central.CertificatEtranger }, SignatureRelais.CanalReleve)));
        Assert.Equal((200, "ok"), Resume(await ctx.AppelerAsync(d, SignatureRelais.CanalReleve)));
    }

    [FactBase]
    public async Task Certificat_hors_validite_refuse_meme_s_il_est_epingle()
    {
        var ctx = Ctx();
        ctx.Horloge.Avancer(TimeSpan.FromDays(400));   // bien après la fin du certificat d'essai
        var d = ctx.Central.Releve(ctx.Maintenant());
        Assert.Equal((401, "certificat"), Resume(await ctx.AppelerAsync(d, SignatureRelais.CanalReleve)));
    }

    [FactBase]
    public async Task Cle_inconnue_signature_etrangere_ou_corps_modifie_403()
    {
        var ctx = Ctx();
        var d = ctx.Central.Releve(ctx.Maintenant());
        Assert.Equal((403, "signature"), Resume(await ctx.AppelerAsync(d with { Cle = "0000000000000000" }, SignatureRelais.CanalReleve)));
        var etrangere = SignatureRelais.Signer("POST", SignatureRelais.RouteReleve, long.Parse(d.Numero!), long.Parse(d.Date!), d.Corps, ctx.Central.CleEtrangere);
        Assert.Equal((403, "signature"), Resume(await ctx.AppelerAsync(d with { Signature = etrangere }, SignatureRelais.CanalReleve)));
        var modifie = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(d.Corps).Replace("100", "999"));
        Assert.Equal((403, "signature"), Resume(await ctx.AppelerAsync(d with { Corps = modifie, Idempotence = SignatureRelais.Empreinte(modifie) }, SignatureRelais.CanalReleve)));
        Assert.Equal((403, "signature"), Resume(await ctx.AppelerAsync(d with { Signature = "pas-du-base64" }, SignatureRelais.CanalReleve)));
        Assert.Equal((403, "signature"), Resume(await ctx.AppelerAsync(d with { Signature = null }, SignatureRelais.CanalReleve)));
        // La signature d'un autre chemin ne vaut pas pour celui-ci
        var autreChemin = ctx.Central.Signer("POST", SignatureRelais.RouteEvenements, d.Corps, ctx.Maintenant(), long.Parse(d.Numero!));
        Assert.Equal((403, "signature"), Resume(await ctx.AppelerAsync(d with { Signature = autreChemin.Signature }, SignatureRelais.CanalReleve)));
    }

    [FactBase]
    public async Task La_date_signee_doit_rester_dans_la_fenetre()
    {
        var ctx = Ctx();
        var maintenant = ctx.Maintenant();
        Assert.Equal((422, "date"), Resume(await ctx.AppelerAsync(ctx.Central.Releve(maintenant.AddMinutes(-6)), SignatureRelais.CanalReleve)));
        Assert.Equal((422, "date"), Resume(await ctx.AppelerAsync(ctx.Central.Releve(maintenant.AddMinutes(6)), SignatureRelais.CanalReleve)));
        Assert.Equal((200, "ok"), Resume(await ctx.AppelerAsync(ctx.Central.Releve(maintenant.AddMinutes(-4)), SignatureRelais.CanalReleve)));
        Assert.Equal((200, "ok"), Resume(await ctx.AppelerAsync(ctx.Central.Releve(maintenant.AddMinutes(4)), SignatureRelais.CanalReleve)));
        var d = ctx.Central.Releve(maintenant);
        Assert.Equal((400, "format"), Resume(await ctx.AppelerAsync(d with { Date = "hier" }, SignatureRelais.CanalReleve)));
    }

    [FactBase]
    public async Task Numero_absent_nul_ou_illisible_400()
    {
        var ctx = Ctx();
        var d = ctx.Central.Releve(ctx.Maintenant());
        foreach (var numero in new[] { null, "", "0", "-5", "abc", "1.5" })
            Assert.Equal((400, "format"), Resume(await ctx.AppelerAsync(d with { Numero = numero }, SignatureRelais.CanalReleve)));
    }

    [FactBase]
    public async Task Idempotency_key_differente_de_l_empreinte_du_corps_400()
    {
        var ctx = Ctx();
        var d = ctx.Central.Releve(ctx.Maintenant());
        Assert.Equal((400, "format"), Resume(await ctx.AppelerAsync(d with { Idempotence = new string('a', 64) }, SignatureRelais.CanalReleve)));
        Assert.Equal((400, "format"), Resume(await ctx.AppelerAsync(d with { Idempotence = null }, SignatureRelais.CanalReleve)));
        Assert.Equal((200, "ok"), Resume(await ctx.AppelerAsync(d with { Idempotence = d.Idempotence!.ToUpperInvariant() }, SignatureRelais.CanalReleve)));
    }

    [FactBase]
    public async Task Corps_illisible_format_inconnu_membre_inconnu_ou_type_inconnu_400()
    {
        var ctx = Ctx();
        async Task<(int, string)> Essayer(string json, string route, string canal)
        {
            var d = ctx.Central.Signer("POST", route, System.Text.Encoding.UTF8.GetBytes(json), ctx.Maintenant(), CentralEssai.Numero());
            return Resume(await ctx.AppelerAsync(d, canal));
        }
        const string R = SignatureRelais.RouteReleve;
        const string E = SignatureRelais.RouteEvenements;
        Assert.Equal((400, "format"), await Essayer("pas du json", R, "releve"));
        Assert.Equal((400, "format"), await Essayer("null", R, "releve"));
        Assert.Equal((400, "format"), await Essayer("{\"format\":\"autre\",\"accuses\":[],\"limite\":1}", R, "releve"));
        Assert.Equal((400, "format"), await Essayer("{\"format\":\"qarib-relais-v1\",\"limite\":1}", R, "releve"));
        Assert.Equal((400, "format"), await Essayer("{\"format\":\"qarib-relais-v1\",\"accuses\":[],\"limite\":1,\"intrus\":true}", R, "releve"));
        Assert.Equal((400, "format"), await Essayer("{\"format\":\"qarib-relais-v1\",\"accuses\":[\"a\"],\"limite\":1}", R, "releve"));
        Assert.Equal((400, "format"), await Essayer("{\"format\":\"qarib-relais-v1\",\"evenements\":[{\"type\":\"inconnu\",\"id\":\"" + Guid.NewGuid() + "\"}]}", E, "evenements"));
        Assert.Equal((400, "format"), await Essayer("{\"format\":\"qarib-relais-v1\",\"evenements\":[null]}", E, "evenements"));
        Assert.Equal((400, "format"), await Essayer("{\"format\":\"qarib-relais-v1\"}", E, "evenements"));
        Assert.Equal((400, "format"), await Essayer("{\"format\":\"qarib-relais-v1\",\"evenements\":[{\"type\":\"suspension\",\"id\":\"pas-un-guid\",\"pseudonyme\":\"x\"}]}", E, "evenements"));
        Assert.Equal((200, "ok"), await Essayer("{\"format\":\"qarib-relais-v1\",\"accuses\":[],\"limite\":5}", R, "releve"));
        // Qarib ne donne jamais de prix (2026-12-13) : une ligne de réservation qui porte un « prix » est refusée en entier (membre inconnu)
        var vue = AideRelais.Vue(Guid.NewGuid(), "reserve", 1, 1, reservations: [AideOrdonnances.Reservation(Guid.NewGuid().ToString("D"))]);
        var lot = JsonSerializer.Serialize(new LotEvenementsV1("qarib-relais-v1", [new EvenementDossierV1(AideRelais.Id(), vue)]), JsonRelais.Options);
        Assert.Contains("\"quantite\":2}", lot, StringComparison.Ordinal);
        Assert.Equal((400, "format"), await Essayer(lot.Replace("\"quantite\":2}", "\"quantite\":2,\"prix\":100}", StringComparison.Ordinal), E, "evenements"));
    }

    [FactBase]
    public async Task Trop_d_accuses_ou_d_evenements_413()
    {
        var ctx = Ctx();
        Assert.Equal((413, "trop_gros"), Resume(await ctx.AppelerAsync(ctx.Central.Releve(ctx.Maintenant(), Enumerable.Range(1, 1001).Select(i => (long)i)), SignatureRelais.CanalReleve)));
        var trop = Enumerable.Range(0, ctx.Options.Relais.EvenementsParLotMax + 1).Select(_ => (EvenementRelaisV1)new EvenementSuspensionV1(Guid.NewGuid(), new string('a', 32))).ToArray();
        Assert.Equal((413, "trop_gros"), Resume(await ctx.AppelerAsync(ctx.Central.Evenements(ctx.Maintenant(), trop), SignatureRelais.CanalEvenements)));
    }

    [FactBase]
    public async Task Numero_ancien_refuse_meme_numero_meme_contenu_rend_la_meme_reponse_meme_numero_autre_contenu_refuse()
    {
        var ctx = Ctx();
        var n = CentralEssai.Numero();
        var premier = ctx.Central.Releve(ctx.Maintenant(), numero: n);
        var r1 = await ctx.AppelerAsync(premier, SignatureRelais.CanalReleve);
        Assert.False(r1.DejaRecu);
        // Rejeu exact : même réponse, signalé « deja_recu »
        var r2 = await ctx.AppelerAsync(premier, SignatureRelais.CanalReleve);
        Assert.True(r2.Succes && r2.DejaRecu);
        Assert.Equal(r1.Corps, r2.Corps);
        // Numéro inférieur : rejeu refusé
        Assert.Equal((409, "numero_ancien"), Resume(await ctx.AppelerAsync(ctx.Central.Releve(ctx.Maintenant(), numero: n - 1), SignatureRelais.CanalReleve)));
        // Même numéro, autre contenu : refusé
        Assert.Equal((409, "numero_ancien"), Resume(await ctx.AppelerAsync(ctx.Central.Releve(ctx.Maintenant(), limite: 5, numero: n), SignatureRelais.CanalReleve)));
        // Numéro supérieur : accepté
        Assert.Equal((200, "ok"), Resume(await ctx.AppelerAsync(ctx.Central.Releve(ctx.Maintenant(), numero: CentralEssai.Numero()), SignatureRelais.CanalReleve)));
        Assert.Equal((409, "numero_ancien"), Resume(await ctx.AppelerAsync(premier, SignatureRelais.CanalReleve)));   // l'ancien appel capturé ne passe plus
    }

    [FactBase]
    public async Task Les_deux_canaux_ont_chacun_leur_numerotation()
    {
        var ctx = Ctx();
        var petit = CentralEssai.Numero();
        var grand = CentralEssai.Numero();
        Assert.Equal((200, "ok"), Resume(await ctx.AppelerAsync(ctx.Central.Releve(ctx.Maintenant(), numero: grand), SignatureRelais.CanalReleve)));
        var e = ctx.Central.Post(SignatureRelais.RouteEvenements, new LotEvenementsV1(SignatureRelais.Format, []), ctx.Maintenant(), petit);
        Assert.Equal((200, "ok"), Resume(await ctx.AppelerAsync(e, SignatureRelais.CanalEvenements)));   // plus petit que le numéro de l'autre canal : accepté
    }

    [FactBase]
    public async Task Lecture_d_enveloppe_signee_avec_le_numero_zero_et_dans_la_fenetre()
    {
        var ctx = Ctx();
        var id = Guid.NewGuid();
        var bonne = ctx.Central.Lecture(id, 1, 0, ctx.Maintenant());
        Assert.Equal((404, "introuvable"), Resume(await ctx.Relais.MorceauAsync(bonne, id, 1, 0, default)));   // authentique, mais rien à lire
        var numeroSigne = ctx.Central.Signer("GET", SignatureRelais.RouteEnveloppe(id, 1, 0), [], ctx.Maintenant(), 0, numeroSigne: 7);
        Assert.Equal((403, "signature"), Resume(await ctx.Relais.MorceauAsync(numeroSigne, id, 1, 0, default)));
        Assert.Equal((422, "date"), Resume(await ctx.Relais.MorceauAsync(ctx.Central.Lecture(id, 1, 0, ctx.Maintenant().AddMinutes(-10)), id, 1, 0, default)));
        Assert.Equal((401, "certificat"), Resume(await ctx.Relais.MorceauAsync(bonne with { Certificat = null }, id, 1, 0, default)));
        // La signature d'un morceau ne vaut pas pour un autre
        Assert.Equal((403, "signature"), Resume(await ctx.Relais.MorceauAsync(bonne with { Chemin = SignatureRelais.RouteEnveloppe(id, 1, 1) }, id, 1, 1, default)));
    }

    [FactBase]
    public async Task La_cle_de_secours_est_acceptee_aussi()
    {
        var ctx = Ctx();
        using var secours = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clePublique = ClePubliqueRelais.Depuis(Convert.ToBase64String(secours.ExportSubjectPublicKeyInfo()), "secours");
        var service = new ServiceRelais(ctx.Depot, ctx.DepotOrd, ctx.Comptes, ctx.Sanctions, ctx.Demandes, ctx.Options, [ctx.Central.ClePublique, clePublique], ctx.Horloge, NullLogger<ServiceRelais>.Instance);
        var corps = JsonSerializer.SerializeToUtf8Bytes(new DemandeReleveV1(SignatureRelais.Format, [], 10), JsonRelais.Options);
        var n = CentralEssai.Numero();
        var date = ctx.Maintenant().ToUnixTimeSeconds();
        var d = new DemandeRelais(ctx.Central.Certificat, "POST", SignatureRelais.RouteReleve, clePublique.Id, SignatureRelais.Signer("POST", SignatureRelais.RouteReleve, n, date, corps, secours),
            n.ToString(), date.ToString(), SignatureRelais.Empreinte(corps), corps);
        Assert.Equal((200, "ok"), Resume(await service.TraiterAsync(d, SignatureRelais.CanalReleve, default)));
    }

    [Fact]
    public void Signature_et_canonique_sont_stables_et_la_cle_doit_etre_p256()
    {
        using var cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var corps = "{}"u8.ToArray();
        var canon = System.Text.Encoding.UTF8.GetString(SignatureRelais.Canonique("post", "/relais/v1/releve", 12, 1_700_000_000, corps));
        Assert.Equal("qarib-relais-v1\nPOST\n/relais/v1/releve\n12\n1700000000\n" + Convert.ToHexStringLower(SHA256.HashData(corps)), canon);
        var signature = SignatureRelais.Signer("POST", "/relais/v1/releve", 12, 1_700_000_000, corps, cle);
        var publique = ClePubliqueRelais.Depuis(Convert.ToBase64String(cle.ExportSubjectPublicKeyInfo()), "principale");
        Assert.True(SignatureRelais.Verifier("POST", "/relais/v1/releve", 12, 1_700_000_000, corps, publique.Id, signature, [publique]));
        Assert.False(SignatureRelais.Verifier("POST", "/relais/v1/releve", 13, 1_700_000_000, corps, publique.Id, signature, [publique]));
        Assert.False(SignatureRelais.Verifier("POST", "/relais/v1/releve", 12, 1_700_000_001, corps, publique.Id, signature, [publique]));
        Assert.False(SignatureRelais.Verifier("GET", "/relais/v1/releve", 12, 1_700_000_000, corps, publique.Id, signature, [publique]));
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.ThrowsAny<CryptographicException>(() => SignatureRelais.Signer("POST", "/x", 1, 1, corps, p384));
        Assert.ThrowsAny<CryptographicException>(() => ClePubliqueRelais.Depuis(Convert.ToBase64String(p384.ExportSubjectPublicKeyInfo()), "principale"));
    }

    private static (int, string) Resume(ReponseRelais r) => (r.Statut, r.Code);
}

/// <summary>Relève des dépôts, téléchargement des enveloppes chiffrées et accusés.</summary>
public class RelaisReleveTests(FixtureBase fixture) : IClassFixture<FixtureBase>
{
    private Contexte Ctx() => fixture.Nouveau(AideOrdonnances.Options());

    private static void Vider(Contexte ctx) => ctx.Fixture.Base!.Executer("DELETE FROM relais_sortant");

    [FactBase]
    public async Task Parcours_releve_telechargement_accuse_et_effacement_des_enveloppes()
    {
        var ctx = Ctx();
        Vider(ctx);
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var b = ctx.Officine();
        var envoi = await ctx.EnvoyerAsync(s, a, b);

        var releve = await ctx.ReleverAsync();
        var element = Assert.IsType<ElementOrdonnanceV1>(Assert.Single(releve.Elements));
        Assert.Equal(envoi.Id, element.OrdonnanceId);
        Assert.True(element.Id > 0);
        Assert.False(releve.Reste);

        // Les enveloppes se téléchargent morceau par morceau, signées, et se vérifient avec l'empreinte
        foreach (var c in element.Choix)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var tout = new List<byte>();
            for (var n = 0; n < c.Morceaux; n++)
            {
                var r = await ctx.Relais.MorceauAsync(ctx.Central.Lecture(element.OrdonnanceId, c.Ordre, n, ctx.Maintenant()), element.OrdonnanceId, c.Ordre, n, default);
                Assert.True(r.Succes, r.Code);
                Assert.Equal("application/octet-stream", r.TypeContenu);
                hash.AppendData(r.Corps!);
                tout.AddRange(r.Corps!);
            }
            Assert.Equal(c.Empreinte, Convert.ToHexStringLower(hash.GetHashAndReset()));
            Assert.Equal(envoi.Enveloppes[c.OfficineId], tout.ToArray());
        }

        // Tant que l'élément n'est pas accusé, il est rendu de nouveau (la relève peut être perdue)
        Assert.Equal(element.Id, Assert.Single((await ctx.ReleverAsync()).Elements).Id);
        Assert.Equal(6L, ctx.Morceaux(envoi.Id));

        // L'accusé efface l'élément ET les morceaux d'enveloppes : le central les détient désormais
        Assert.Empty((await ctx.ReleverAsync([element.Id])).Elements);
        Assert.Equal(0L, ctx.Morceaux(envoi.Id));
        Assert.Equal("relevee", ctx.Statut(envoi.Id));
        Assert.Equal("recu", ctx.Etat(envoi.Id));
        var apres = await ctx.Relais.MorceauAsync(ctx.Central.Lecture(envoi.Id, 1, 0, ctx.Maintenant()), envoi.Id, 1, 0, default);
        Assert.Equal((404, "introuvable"), (apres.Statut, apres.Code));
        // Accuser deux fois ou accuser un numéro inconnu est sans effet
        Assert.Empty((await ctx.ReleverAsync([element.Id, 999_999_999])).Elements);
    }

    [FactBase]
    public async Task Limite_de_la_releve_et_reste()
    {
        var ctx = Ctx();
        Vider(ctx);
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        for (var i = 0; i < 3; i++) await ctx.EnvoyerAsync(s, a);
        var premiere = await ctx.ReleverAsync(limite: 2);
        Assert.Equal(2, premiere.Elements.Count);
        Assert.True(premiere.Reste);
        Assert.True(premiere.Elements[0].Id < premiere.Elements[1].Id);   // dans l'ordre d'arrivée
        var suite = await ctx.ReleverAsync(premiere.Elements.Select(e => e.Id), limite: 2);
        Assert.Single(suite.Elements);
        Assert.False(suite.Reste);
        Assert.Empty((await ctx.ReleverAsync(suite.Elements.Select(e => e.Id))).Elements);
        // Une limite hors bornes est ramenée dans les bornes
        Assert.Empty((await ctx.ReleverAsync(limite: 0)).Elements);
        Assert.Empty((await ctx.ReleverAsync(limite: 1_000_000)).Elements);
    }

    [FactBase]
    public async Task Tous_les_types_d_elements_se_relevent_dans_l_ordre()
    {
        var ctx = Ctx();
        Vider(ctx);
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var e = await ctx.EnvoyerAsync(s, a);
        var releve0 = await ctx.ReleverAsync();   // l'ordonnance est remise : l'annulation suivante sera annoncée
        await ctx.VueAsync(e.Id, "complement_en_attente_patient", 1, 1, proposition: new(ctx.Officine().Id, false, ctx.Maintenant().AddMinutes(30), "pharmacien"));
        await ctx.Ordonnances.RepondreAsync(s, e.Id, true, false, default);
        var f = await ctx.EnvoyerAsync(s, a);
        await ctx.VueAsync(f.Id, "reserve_partiel", 1, 1, manquants: [new("X", 1, "manquant_partout")]);
        await ctx.Ordonnances.AjouterOfficineAsync(s, f.Id, ctx.Officine().Id, default);
        await ctx.Ordonnances.AnnulerAsync(s, e.Id, default);
        var t = await ctx.ActifAsync();
        await ctx.Sanctions.SuspendreAsync(t.Pseudonyme, default);
        await ctx.Recours.DeposerAsync(await ctx.RechargerAsync(t), "suspension", "texte", default);
        var u = await ctx.ActifAsync();
        await ctx.EnvoyerAsync(u, a);
        await ctx.Comptes.SupprimerAsync(u, default);

        // L'ordonnance annulée a perdu son élément « ordonnance » (remplacé par l'annulation) ; celle du compte supprimé aussi (remplacée par « compte_supprime »)
        var types = (await ctx.ReleverAsync()).Elements.Select(x => x.GetType().Name).ToList();
        Assert.Equal(["ElementReponsePropositionV1", "ElementOrdonnanceV1", "ElementAjoutOfficineV1", "ElementAnnulationV1", "ElementRecoursV1", "ElementCompteSupprimeV1"], types);
        Assert.Single(releve0.Elements);
    }

    [FactBase]
    public async Task Une_ordonnance_annulee_avant_la_releve_n_apparait_jamais()
    {
        var ctx = Ctx();
        Vider(ctx);
        var s = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine());
        await ctx.Ordonnances.AnnulerAsync(s, e.Id, default);
        Assert.Empty((await ctx.ReleverAsync()).Elements);
        var lecture = await ctx.Relais.MorceauAsync(ctx.Central.Lecture(e.Id, 1, 0, ctx.Maintenant()), e.Id, 1, 0, default);
        Assert.Equal(404, lecture.Statut);
    }
}
