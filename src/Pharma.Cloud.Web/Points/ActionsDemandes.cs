using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Pharma.Application.Patients.Qarib;
using Pharma.Cloud.Api.Depart;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;
using Pharma.Shared.Patient;

namespace Pharma.Cloud.Web.Points;

/// <summary>Clés de l'éditeur pour la photo de l'agrément (dossier des clés des écrans) ; null : aucune photo ne s'ouvre ici.</summary>
public sealed record ClesDemandes(CleDemandeEditeur? Cles);

/// <summary>
/// Version légère, sous-lot 1f (script central 113), ÉDITEUR seulement : liens de première demande d'adhésion et demandes reçues. Le lien
/// (jeton de 256 bits) et le code (6 chiffres) sont tirés ici et partent au pharmacien dans DEUX courriels ; la base et le service patient
/// n'en gardent que les empreintes. La photo de l'agrément n'est déchiffrée qu'ici, en mémoire, avec la clé privée de l'éditeur (dossier des
/// clés des écrans), puis nettoyée (PieceSure) et montrée 2 minutes à la seule session qui l'a ouverte. Chaque écriture et chaque ouverture de
/// la photo : motif ou code « demande », journal de sécurité ; jamais l'adresse e-mail, le jeton ni le code dans un journal ou une adresse.
/// </summary>
public static class ActionsDemandes
{
    /// <summary>Chaîne « info » de HKDF de l'enveloppe de la photo (même valeur que la page publique, domaine séparé des ordonnances).</summary>
    public const string InfoAgrement = "tracodex-agrement-v1";

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/legeres/demandes/lien", async ([FromForm] string? email, [FromForm] string? motif, [FromForm] string? code, HttpContext ctx, DepotEcrans depot,
            CodesSecondFacteur codes, ChoixEnvoiCodes choix, ReglagesEcrans reglages) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            const string refus = DemandeLibelles.Page + "?vue=liens&nouveau=1&erreur=";
            if (reglages.AdresseDemande is not { } adresse) return Results.Redirect(refus + "demande_sans_adresse");
            if (DemandeLibelles.Indice(email) is not { } indice) return Results.Redirect(refus + "demande_email");
            var lien = Guid.NewGuid();
            var octets = RandomNumberGenerator.GetBytes(32);
            var jeton = CleDemandeEditeur.Base64Url(octets);
            var codeDemande = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
            var (statut, expire, cleId) = await depot.DemandeLienCreerAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Demande, code),
                TexteSaisi.UnParagraphe(motif), email, lien, Convert.ToHexStringLower(SHA256.HashData(octets)), EmpreinteCodeDemandeV1.Calculer(lien, codeDemande),
                indice, ctx.RequestAborted);
            CryptographicOperations.ZeroMemory(octets);
            if (statut != "ok" || expire is not { } fin || cleId is null) return Results.Redirect(refus + Cle(statut));
            var sort = await AvisDemande.EnvoyerLienAsync(ctx, depot, choix, lien, email!.Trim(), adresse, jeton, codeDemande, cleId, fin);
            return Results.Redirect($"{DemandeLibelles.Page}?vue=liens&ok=demande_lien_envoye{(sort == "ok" ? "" : $"&avis={sort}")}");
        }).RequireRateLimiting("code");

        g.MapPost("/legeres/demandes/lien/annuler", async ([FromForm] Guid? lien, [FromForm] string? motif, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var id = lien ?? Guid.Empty;
            var statut = await depot.DemandeLienAnnulerAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Demande, code), id, TexteSaisi.UnParagraphe(motif),
                ctx.RequestAborted);
            var liste = ListeSans(RetourEcran.Origine(retour, DemandeLibelles.Page, DemandeLibelles.Page + "?vue=liens"));
            return Results.Redirect(statut == "ok" ? $"{liste}&ok=demande_lien_annule" : $"{liste}&lien={id}&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");

        // Ouverture de la photo de l'agrément : code exigé, déchiffrement en mémoire, nettoyage, référence de 2 minutes pour cette session
        g.MapPost("/legeres/demandes/piece", async ([FromForm] Guid? demande, [FromForm] string? code, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot,
            CodesSecondFacteur codes, ClesDemandes cles, PiecesAffichees pieces) =>
        {
            if (ctx.Session() is not { Editeur: true } session) return Results.Redirect("/acces-refuse");
            var id = demande ?? Guid.Empty;
            var jeton = ctx.EmpreinteJeton()!;
            var (statut, cleId, enveloppe) = await depot.DemandePieceLireAsync(jeton, codes.EmpreinteAction(ActionsCode.Demande, code), id, ctx.RequestAborted);
            if (statut != "ok" || enveloppe is null) return Resultat(retour, id, statut, "piece", "");
            var (image, sort) = Ouvrir(enveloppe, cleId, cles.Cles);
            await depot.DemandePieceNoterAsync(jeton, id, sort, CancellationToken.None);
            if (image is not { } im) return Resultat(retour, id, sort, "piece", "");
            var reference = pieces.Garder(session.Id, id, im.Octets, im.Type);
            return Resultat(retour, id, "ok", "piece", "demande_piece_ouverte", $"&ref={reference}");
        }).RequireRateLimiting("code");

        g.MapPost("/legeres/demandes/decider", async ([FromForm] Guid? demande, [FromForm] string? decision, [FromForm] string? motif, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes, ChoixEnvoiCodes choix) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var id = demande ?? Guid.Empty;
            var jeton = ctx.EmpreinteJeton()!;
            var choisie = decision is "suite_commerciale" or "refusee" ? decision : null;
            // « go décision vide » (2026-12-10) : « Choisir… » ou valeur inconnue refusés ici, sans appel à la base (qui ne traite pas le cas null)
            if (choisie is null) return Resultat(retour, id, "decision", "decider", "demande_decidee", "");
            var statut = await depot.DemandeDeciderAsync(jeton, codes.EmpreinteAction(ActionsCode.Demande, code), id, choisie, TexteSaisi.UnParagraphe(motif), ctx.RequestAborted);
            var avis = statut == "ok" && choisie == "refusee" ? await AvisDemande.EnvoyerRefusAsync(ctx, depot, choix, id) : null;
            return Resultat(retour, id, statut, "decider", "demande_decidee", avis is "echec" or "sans_reglage" ? $"&avis={avis}" : "");
        }).RequireRateLimiting("code");

        // Script 114 : correction de la demande reçue par l'éditeur (jamais l'e-mail) ; la saisie d'origine du pharmacien reste gardée en base.
        // Refus : la rubrique revient sur la wilaya saisie, pour que la liste des communes corresponde à la saisie gardée.
        g.MapPost("/legeres/demandes/modifier", async ([FromForm] Guid? demande, [FromForm] string? motif, [FromForm] string? formule, [FromForm] string? nom,
            [FromForm] string? adresse, [FromForm] string? wilaya, [FromForm] string? commune, [FromForm] string? telephone, [FromForm] string? titulaire,
            [FromForm] string? telephone_titulaire, [FromForm] string? agrement, [FromForm] string? code, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot,
            CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var id = demande ?? Guid.Empty;
            var w = LegereLibelles.Wilaya(wilaya);
            var corrigee = new DemandeCorrigee(LegereLibelles.Parmi(DemandeLibelles.Formules, formule), nom, TexteSaisi.UnParagraphe(adresse), w,
                LegereLibelles.Commune(commune), telephone, titulaire, telephone_titulaire, agrement);
            // Script central 117 (audit 1e, point 5) : caractères invisibles refusés ici, champ par champ, avant le CHECK de la base (sinon erreur 500)
            var invisible = !TexteSaisi.SansInvisibles(corrigee.Nom) ? "nom" : !TexteSaisi.SansInvisibles(corrigee.Adresse) ? "adresse"
                : !TexteSaisi.SansInvisibles(corrigee.NomTitulaire) ? "titulaire" : !TexteSaisi.SansInvisibles(corrigee.Agrement) ? "agrement" : null;
            if (invisible is not null) return Resultat(retour, id, invisible, w is null ? "modifier" : $"modifier&wilaya_modif={w}", "demande_modifiee");
            var statut = await depot.DemandeModifierAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Demande, code), id, TexteSaisi.UnParagraphe(motif),
                corrigee, ctx.RequestAborted);
            return Resultat(retour, id, statut, statut == "ok" || w is null ? "modifier" : $"modifier&wilaya_modif={w}", "demande_modifiee");
        }).RequireRateLimiting("code");

        g.MapPost("/legeres/demandes/effacer", async ([FromForm] Guid? demande, [FromForm] string? quoi, [FromForm] string? motif, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var id = demande ?? Guid.Empty;
            var choisi = quoi is "piece" or "demande" ? quoi : null;
            var statut = await depot.DemandeEffacerAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Demande, code), id, choisi, TexteSaisi.UnParagraphe(motif),
                ctx.RequestAborted);
            if (statut == "ok" && choisi == "demande")
                return Results.Redirect($"{ListeSans(RetourEcran.Origine(retour, DemandeLibelles.Page, DemandeLibelles.Page + "?page=1"))}&ok=demande_effacee");
            return Resultat(retour, id, statut, "effacer", "demande_piece_effacee");
        }).RequireRateLimiting("code");
    }

    /// <summary>Image de la photo ouverte (GET, hors du groupe des actions) : même session, même demande, 2 minutes ; réponse isolée (CSP sandbox).</summary>
    public static void MapperImage(WebApplication app) =>
        app.MapGet(DemandeLibelles.RoutePiece, ([FromQuery] Guid? demande, [FromQuery(Name = "ref")] string? reference, HttpContext ctx, PiecesAffichees pieces) =>
        {
            if (ctx.Session() is not { Editeur: true } session) return Results.NotFound();
            if (demande is not { } id || pieces.Lire(reference, session.Id, id) is not { } image) return Results.NotFound();
            var h = ctx.Response.Headers;
            h.ContentSecurityPolicy = "default-src 'none'; sandbox";
            h.CacheControl = "no-store";
            h.XContentTypeOptions = "nosniff";
            h.ContentDisposition = "inline";
            return Results.Bytes(image.Octets, image.Type);
        });

    /// <summary>
    /// Déchiffre l'enveloppe avec la clé privée de l'éditeur, attend UNE page JPEG ou PNG et la nettoie. Sort pour le journal : affichee,
    /// cle_absente, illisible, type_refuse. Le contenu en clair est effacé dès qu'il n'est plus utile.
    /// </summary>
    public static ((byte[] Octets, string Type)? Image, string Sort) Ouvrir(byte[] enveloppe, string? cleId, CleDemandeEditeur? cles)
    {
        if (cleId is null || cles?.Charger(cleId) is not { } cle) return (null, "cle_absente");
        using (cle)
        {
            ContenuOrdonnance contenu;
            try { contenu = EnveloppeQarib.Dechiffrer(enveloppe, cle, InfoAgrement); }
            catch (EnveloppeInvalideException) { return (null, "illisible"); }
            try
            {
                if (contenu.Pages is not [{ Type: 1 or 2 } page]) return (null, "type_refuse");
                var propre = PieceSure.Nettoyer(page.Octets);
                if (propre is not { } p || p.Type != page.TypeMime) return (null, "type_refuse");
                return (p, "affichee");
            }
            finally
            {
                foreach (var p in contenu.Pages) CryptographicOperations.ZeroMemory(p.Octets);
            }
        }
    }

    /// <summary>Retour dans la fenêtre de la demande (liste, page et filtres gardés) : réussite ou refus sur la rubrique.</summary>
    private static IResult Resultat(string? retour, Guid demande, string? statut, string rubrique, string reussite, string suite = "")
    {
        var liste = ListeSans(RetourEcran.Origine(retour, DemandeLibelles.Page, DemandeLibelles.Page + "?page=1"));
        return Results.Redirect(statut == "ok"
            ? $"{liste}&demande={demande}&rubrique={rubrique}&ok={reussite}{suite}"
            : $"{liste}&demande={demande}&rubrique={rubrique}&erreur={Cle(statut)}");
    }

    /// <summary>Adresse de la liste sans la fenêtre (demande, lien, rubrique, référence de la photo, sort du courriel) ; filtres et page gardés.</summary>
    public static string ListeSans(string adresse)
    {
        string[] retires = ["demande=", "lien=", "rubrique=", "ref=", "avis=", "nouveau=", "wilaya_modif="];
        var morceaux = adresse.Split('?', 2);
        var gardes = morceaux.Length < 2 ? [] : morceaux[1].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !retires.Any(r => x.StartsWith(r, StringComparison.Ordinal))).ToArray();
        return morceaux[0] + "?" + (gardes.Length == 0 ? "page=1" : string.Join("&", gardes));
    }

    /// <summary>Statut de la base → clé du message : propre aux demandes, sinon code de confirmation, sinon refus générique.</summary>
    public static string Cle(string? statut) =>
        Messages.Erreurs.ContainsKey("demande_" + statut) ? "demande_" + statut : Messages.EstStatutCode(statut) ? statut! : "demande_refuse";
}

/// <summary>
/// Courriels des premières demandes : le lien, puis le code (deux courriels séparés), et le refus. Envoi par le compte SMTP du réglage
/// « Envoi des codes » ; sort noté en base (jamais l'adresse ni le texte). Un échec n'annule pas l'action faite : l'écran le signale.
/// </summary>
public static class AvisDemande
{
    private static readonly TimeSpan DelaiEnvoi = TimeSpan.FromSeconds(15);

    private const string Fin = "\n\nAucune réponse n'est lue à cette adresse. Vous n'avez rien demandé ? Ignorez ce courriel.";

    public static (string Objet, string Corps) TexteLien(string adresse, string jeton, DateTimeOffset expire) => (
        "Votre demande d'adhésion : lien personnel",
        "Bonjour,\n\nVoici votre lien personnel pour déposer la demande d'adhésion de votre officine :\n"
        + $"{adresse.TrimEnd('/')}/demande.html#{jeton}\n\n"
        + $"Il vaut jusqu'au {HeureAlger.Ecran(expire.UtcDateTime).ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("fr-FR"))} (heure d'Alger), pour une seule demande. "
        + "Le code de confirmation vous parvient dans un second courriel. Ne transmettez ni le lien ni le code à personne." + Fin);

    public static (string Objet, string Corps) TexteCode(string code, string cleId) => (
        "Votre demande d'adhésion : code de confirmation",
        $"Bonjour,\n\nCode de confirmation de votre demande d'adhésion : {code}\n\n"
        + $"Empreinte de la clé de l'éditeur : {EmpreinteLisible(cleId)}\n"
        + "La page de demande vous la fait saisir avant d'envoyer la photo de votre agrément : si elle ne correspond pas, n'envoyez rien et prévenez l'éditeur.\n\n"
        + "Après 5 codes faux, le lien est bloqué." + Fin);

    /// <summary>
    /// Audit 1e (décision du titulaire du 2026-12-10) : l'identifiant ENTIER de la clé (16 caractères, 64 bits), en 4 groupes de 4.
    /// 8 caractères (32 bits) se fabriquaient en quelques minutes sur carte graphique par qui tiendrait le service patient.
    /// </summary>
    public static string EmpreinteLisible(string cleId) =>
        cleId.Length == 16 ? string.Join(' ', cleId.Chunk(4).Select(g => new string(g))) : throw new ArgumentException("Identifiant de clé : 16 caractères attendus.", nameof(cleId));

    public static (string Objet, string Corps) TexteRefus() => (
        "Votre demande d'adhésion",
        "Bonjour,\n\nVotre demande d'adhésion n'a pas été retenue. Les informations et la photo de l'agrément que vous avez envoyées restent chez "
        + "l'éditeur jusqu'à leur effacement ; pour toute question, contactez l'éditeur." + Fin);

    /// <summary>Envoie les deux courriels du lien ; rend « ok », « echec » ou « sans_reglage ».</summary>
    public static async Task<string> EnvoyerLienAsync(HttpContext ctx, DepotEcrans depot, ChoixEnvoiCodes choix, Guid lien, string email, string adresse,
        string jeton, string code, string cleId, DateTimeOffset expire)
    {
        var empreinte = ctx.EmpreinteJeton()!;
        var ct = CancellationToken.None;   // le lien est créé : l'envoi et sa trace ne dépendent plus du navigateur
        if (await Envoi(depot, choix, empreinte, ct) is not { } envoi)
        {
            await depot.DemandeLienNoterEnvoiAsync(empreinte, lien, "lien", "sans_reglage", ct);
            await depot.DemandeLienNoterEnvoiAsync(empreinte, lien, "code", "sans_reglage", ct);
            return "sans_reglage";
        }
        var journal = Journal(ctx);
        var sortLien = await EnvoyerAsync(envoi, email, TexteLien(adresse, jeton, expire), journal);
        await depot.DemandeLienNoterEnvoiAsync(empreinte, lien, "lien", sortLien, ct);
        // Le code ne part que si le lien est parti : un code seul ne sert à rien et ne doit pas circuler
        var sortCode = sortLien == "ok" ? await EnvoyerAsync(envoi, email, TexteCode(code, cleId), journal) : "echec";
        await depot.DemandeLienNoterEnvoiAsync(empreinte, lien, "code", sortCode, ct);
        return sortLien == "ok" && sortCode == "ok" ? "ok" : "echec";
    }

    /// <summary>Courriel de refus au demandeur (adresse lue dans la demande) ; rend « ok », « echec », « sans_reglage » ou « aucun ».</summary>
    public static async Task<string> EnvoyerRefusAsync(HttpContext ctx, DepotEcrans depot, ChoixEnvoiCodes choix, Guid demande)
    {
        var empreinte = ctx.EmpreinteJeton()!;
        var ct = CancellationToken.None;
        var fiche = await depot.DemandeFicheAsync(empreinte, demande, ct);
        if (fiche.Lignes.Count == 0 || fiche.Valeur(fiche.Lignes[0], "email") is not string email) return "aucun";
        string sort;
        if (await Envoi(depot, choix, empreinte, ct) is not { } envoi) sort = "sans_reglage";
        else sort = await EnvoyerAsync(envoi, email, TexteRefus(), Journal(ctx));
        await depot.DemandeNoterAvisAsync(empreinte, demande, sort, ct);
        return sort;
    }

    private static async Task<Pharma.Cloud.Api.Depart.IEnvoiCourriel?> Envoi(DepotEcrans depot, ChoixEnvoiCodes choix, string empreinte, CancellationToken ct) =>
        await depot.ReglageEnvoiAsync(empreinte, ct) is { } reglage && choix.Smtp(reglage) is { } smtp ? choix.Courriel(smtp) : null;

    private static ILogger Journal(HttpContext ctx) => ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Pharma.Cloud.Web.Demandes");

    private static async Task<string> EnvoyerAsync(Pharma.Cloud.Api.Depart.IEnvoiCourriel envoi, string email, (string Objet, string Corps) texte, ILogger journal)
    {
        try
        {
            using var delai = new CancellationTokenSource(DelaiEnvoi);
            await envoi.EnvoyerAsync(email, texte.Objet, texte.Corps, Pharma.Cloud.Api.Depart.NatureCourriel.Autre, delai.Token);
            return "ok";
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            journal.LogWarning("Première demande : courriel non parti ({Type})", e.GetType().Name);
            return "echec";
        }
    }
}
