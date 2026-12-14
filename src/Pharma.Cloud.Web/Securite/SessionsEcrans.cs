using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Pharma.Cloud.Web.Donnees;

namespace Pharma.Cloud.Web.Securite;

/// <summary>Jeton de session : 32 octets tirés au sort, dans un cookie ; la base ne reçoit que son empreinte SHA-256.</summary>
public static class Jetons
{
    public const string Cookie = "__Host-pharma-ecrans";
    public const string CookieTheme = "__Host-pharma-ecrans-theme";
    public const string CookieAntiFalsification = "__Host-pharma-ecrans-af";

    public static string Nouveau() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Empreinte(string jeton) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(jeton)));

    /// <summary>Cookie __Host- : Secure, HttpOnly, SameSite=Strict, Path=/, sans domaine, sans date (fermé avec le navigateur).</summary>
    public static CookieOptions Options() => new() { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true };

    public static void Poser(HttpResponse reponse, string jeton) => reponse.Cookies.Append(Cookie, jeton, Options());

    public static void Retirer(HttpResponse reponse) => reponse.Cookies.Delete(Cookie, Options());

    private static string Base64Url(byte[] o) => Convert.ToBase64String(o).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Session de la requête (posée par le contrôle d'accès, lue par les pages et les actions).</summary>
public static class ContexteEcran
{
    private const string CleSession = "ecrans-session";
    private const string CleEmpreinte = "ecrans-empreinte";

    public static SessionEcran? Session(this HttpContext ctx) => ctx.Items[CleSession] as SessionEcran;

    public static string? EmpreinteJeton(this HttpContext ctx) => ctx.Items[CleEmpreinte] as string;

    internal static void Poser(HttpContext ctx, SessionEcran? session, string? empreinte)
    {
        ctx.Items[CleSession] = session;
        ctx.Items[CleEmpreinte] = empreinte;
    }
}

/// <summary>
/// Contrôle d'accès de chaque requête : session lue en base par l'empreinte du jeton, puis aiguillage selon l'étape.
/// Sans session : seulement /connexion et les fichiers statiques. Étape « code » : /code. Étape « mot_de_passe » : /mot-de-passe.
/// Session ouverte : écrans de l'éditeur (S7.1) ou écrans du titulaire (S7.2a), jamais ceux de l'autre rôle (page « accès refusé ») ;
/// la base revérifie de toute façon le rôle dans chaque fonction cloud_ecran_*.
/// </summary>
public static class ControleAcces
{
    private static readonly string[] Statiques = ["/css/", "/js/", "/img/", "/fonts/", "/favicon"];
    private static readonly string[] Publiques = ["/connexion", "/actions/connexion", "/actions/theme", "/actions/deconnexion"];
    private static readonly string[] EtapeCode = ["/code", "/actions/code", "/actions/renvoyer-code", "/actions/deconnexion", "/actions/theme"];
    private static readonly string[] EtapeMotDePasse = ["/mot-de-passe", "/actions/mot-de-passe", "/actions/deconnexion", "/actions/theme"];

    /// <summary>Écrans communs aux deux rôles en session ouverte.</summary>
    private static readonly string[] Communs = ["/mot-de-passe", "/actions/mot-de-passe", "/actions/deconnexion", "/actions/theme", "/mon-journal", "/acces-refuse",
        "/actions/activite"];

    /// <summary>Écrans du titulaire (liste fermée) : ses officines, la vue d'ensemble (S7.3), le rattachement, le code de confirmation
    /// d'un ordre (S7.3), le tableau de bord, le journal et les ordres d'une officine ; les réglages communs et leur envoi (S7.4) ;
    /// script central 056 : résumé des réseaux de ses officines (/reseaux, menu « Réseaux »).</summary>
    private static readonly string[] Titulaire = ["/mes-officines", "/mes-officines/ensemble", "/mes-officines/reglages", "/rattacher", "/actions/rattacher",
        "/actions/code-action", "/actions/mes-officines/reglages", "/reseaux", "/actions/mes-officines/passage/plus-tard", "/actions/mes-officines/passage/demander",
        // Scripts centraux 063 et 064 : tableau de garde de sa zone (compte désigné responsable de zone ; la base revérifie la désignation)
        "/gardes", "/actions/gardes/ajouter", "/actions/gardes/retirer", "/actions/gardes/import/deposer"];

    /// <summary>Écrans et actions de l'éditeur (liste fermée, revue I2) : accueil, officines, envoi des codes, comptes, noms refusés, référence des
    /// référentiels, dossiers réseau et leurs actions sans identifiant dans le chemin ; le code de confirmation de ses actions.</summary>
    private static readonly string[] Editeur = ["/", "/officines", "/officines/nouvelle", "/envoi-codes", "/comptes", "/comptes/mot-de-passe-affiche",
        "/recherche-reseaux", "/noms-refuses", "/reference-referentiels", "/dossiers-reseau", "/fautes-reseau", "/actions/code-action", "/actions/creer-officine", "/actions/envoi-codes",
        "/actions/envoi-codes/duree", "/actions/envoi-codes/essai", "/actions/envoi-codes/inactivite", "/actions/comptes/creer", "/actions/comptes/importer",
        "/actions/comptes/importer/apercu", "/actions/recherche-reseaux/regler", "/actions/recherche-reseaux/limites", "/actions/noms-refuses/ajouter", "/actions/noms-refuses/retirer", "/actions/reference/publier",
        // Scripts centraux 063 et 064 : pharmacies de garde (responsables de zone, tableau, listes officielles)
        "/gardes", "/actions/gardes/ajouter", "/actions/gardes/retirer", "/actions/gardes/responsables/designer", "/actions/gardes/responsables/retirer",
        "/actions/gardes/import/deposer", "/actions/gardes/import/publier", "/actions/gardes/import/rejeter",
        // Scripts centraux 080 et 083 : Tracodex Qarib (vitrine publique), écrans de l'éditeur seulement
        "/vitrine", "/vitrine/officines", "/vitrine/exclusions", "/vitrine/chartes", "/vitrine/feries", "/vitrine/envois", "/vitrine/cles", "/vitrine/seuils", "/vitrine/diffusion", "/vitrine/mentions", "/vitrine/affiche",
        "/actions/vitrine/regler", "/actions/vitrine/seuils", "/actions/vitrine/diffusion", "/actions/vitrine/mentions", "/actions/vitrine/exclure", "/actions/vitrine/lever", "/actions/vitrine/ferie/ajouter", "/actions/vitrine/ferie/retirer",
        // Scripts centraux 091 et 092 (lot C7) : Tracodex Qarib « ordonnance et réservation », écrans de l'éditeur seulement
        "/patients", "/patients/delais", "/patients/charte", "/patients/signalements", "/patients/statistiques", "/patients/recours", "/patients/sanctions", "/patients/relais",
        "/actions/patients/regler", "/actions/patients/couper", "/actions/patients/delais", "/actions/patients/charte", "/actions/patients/signalements/decider", "/actions/patients/recours/decider",
        // Script central 102 : service matériel, lot 1 (fournisseurs, catalogue, formules), écrans de l'éditeur seulement
        "/materiel/fournisseurs", "/materiel/catalogue", "/materiel/formules",
        "/actions/materiel/fournisseurs/enregistrer", "/actions/materiel/fournisseurs/noter", "/actions/materiel/catalogue/enregistrer",
        "/actions/materiel/formules/enregistrer", "/actions/materiel/formules/ligne",
        "/materiel/commandes", "/actions/materiel/commandes/creer", "/actions/materiel/commandes/entete", "/actions/materiel/commandes/ligne",
        "/actions/materiel/commandes/formule", "/actions/materiel/commandes/installation", "/actions/materiel/commandes/avancer",
        "/actions/materiel/commandes/annuler", "/actions/materiel/commandes/piece",
        // Script central 105 : service matériel, lot 3 (parc installé et garanties)
        "/materiel/parc", "/actions/materiel/parc/enregistrer", "/actions/materiel/parc/service", "/actions/materiel/parc/etat",
        // Script central 106 : service matériel, lot 4 (interventions)
        "/materiel/interventions", "/actions/materiel/interventions/ouvrir", "/actions/materiel/interventions/affecter",
        "/actions/materiel/interventions/renvoyer", "/actions/materiel/interventions/retour", "/actions/materiel/interventions/rapport",
        "/actions/materiel/interventions/nouveau-poste", "/actions/materiel/interventions/terminer", "/actions/materiel/interventions/annuler",
        // Script central 108 : service matériel, lot 5 (demandes de devis et pannes signalées depuis le poste des officines)
        "/materiel/demandes", "/actions/materiel/demandes/devis", "/actions/materiel/demandes/classer",
        // Scripts centraux 110 et 111 : version légère (création, fiche, état, interrupteurs, n° d'agrément d'une officine)
        "/legeres", "/legeres/nouvelle", "/legeres/services", "/actions/legeres/creer", "/actions/legeres/fiche", "/actions/legeres/etat",
        "/actions/legeres/service", "/actions/officines/agrement",
        // Script central 113 (sous-lot 1f) : liens et premières demandes d'adhésion
        "/legeres/demandes", "/legeres/demandes/piece", "/actions/legeres/demandes/lien", "/actions/legeres/demandes/lien/annuler",
        "/actions/legeres/demandes/piece", "/actions/legeres/demandes/decider", "/actions/legeres/demandes/effacer",
        "/actions/legeres/demandes/modifier",
        // Script central 115 : demandes de démonstration des titulaires légers et texte d'offre de passage
        "/legeres/passage", "/actions/legeres/passage/traiter", "/actions/legeres/passage/offre",
        // Script central 116 (lot MN1) : passage d'une officine légère à la version équipée
        "/actions/legeres/mise-a-niveau/preparer", "/actions/legeres/mise-a-niveau/annuler",
        // Script central 125 (lot 6 H2-0) : référentiel des produits au central (fichiers gardés, chargement, recherche)
        "/legeres/produits", "/actions/legeres/produits/charger", "/legeres/invitations", "/actions/legeres/invitations/traiter"];

    /// <summary>Script central 106 : écrans du technicien (liste fermée) : ses interventions et son rapport ; rien d'autre (ni officines, ni prix,
    /// ni code de confirmation : son rapport n'en demande pas).</summary>
    private static readonly string[] Technicien = ["/interventions", "/actions/interventions/rapport", "/actions/interventions/engagement-apercu", "/actions/interventions/engagement"];

    /// <summary>Écran d'une officine pour l'éditeur : /officines/{uuid}, …/code-affiche, …/nouveau-code, …/revoquer-certificat, …/revoquer-serveur.</summary>
    public static bool EcranOfficineEditeur(string chemin)
    {
        var morceaux = chemin.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return morceaux.Length is 2 or 3 && string.Equals(morceaux[0], "officines", StringComparison.OrdinalIgnoreCase)
               && Guid.TryParseExact(morceaux[1], "D", out _)
               && (morceaux.Length == 2 || morceaux[2].ToLowerInvariant() is "code-affiche" or "nouveau-code" or "revoquer-certificat" or "revoquer-serveur"
                   // Script central 110 : n° d'agrément de l'officine
                   or "agrement");
    }

    /// <summary>Actions de l'éditeur avec un identifiant dans le chemin : /actions/officines/{uuid}/(nouveau-code|revoquer-certificat|revoquer-serveur),
    /// /actions/comptes/{uuid}/(contact|mot-de-passe), /actions/dossiers-reseau/{n}/decision et, script central 060, /actions/fautes-reseau/{n}/decision.</summary>
    public static bool ActionEditeur(string chemin)
    {
        var m = chemin.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (m.Length != 4 || !string.Equals(m[0], "actions", StringComparison.OrdinalIgnoreCase)) return false;
        var fin = m[3].ToLowerInvariant();
        return m[1].ToLowerInvariant() switch
        {
            "officines" => Guid.TryParseExact(m[2], "D", out _) && fin is "nouveau-code" or "revoquer-certificat" or "revoquer-serveur",
            "comptes" => Guid.TryParseExact(m[2], "D", out _) && fin is "contact" or "mot-de-passe" or "prix-achat",
            "dossiers-reseau" or "fautes-reseau" => long.TryParse(m[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _) && fin == "decision",
            _ => false,
        };
    }

    /// <summary>Accueil de chaque rôle (après la connexion, le code, le mot de passe).</summary>
    public static string Accueil(SessionEcran session) => session.Titulaire ? "/mes-officines" : "/officines";

    public static bool Statique(PathString chemin) => Statiques.Any(s => chemin.Value?.StartsWith(s, StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>Tableau de bord, journal, ordres ou retrait (script central 038) d'une officine du titulaire : /mes-officines/{uuid},
    /// …/journal, …/ordres, …/retirer ; script central 047 : réseaux par défaut (…/reseaux) et charte (…/charte) ; script central 049 :
    /// réseaux d'entraide de l'officine (…/entraide) et liste publique (…/entraide-liste) ; script central 051 :
    /// écarts des référentiels (…/referentiels).</summary>
    public static bool EcranOfficineTitulaire(string chemin)
    {
        var morceaux = chemin.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return morceaux.Length is 2 or 3 && string.Equals(morceaux[0], "mes-officines", StringComparison.OrdinalIgnoreCase)
               && Guid.TryParseExact(morceaux[1], "D", out _)
               && (morceaux.Length == 2
                   || morceaux[2].ToLowerInvariant() is "journal" or "ordres" or "retirer" or "reseaux" or "charte" or "entraide" or "entraide-liste" or "referentiels"
                       // Script central 053 (RS3c) : votes, signalements et plaintes
                       or "entraide-votes"
                       // Script central 063 (lot RSG) : gardes de l'officine, tableau de sa zone, confirmation
                       or "gardes"
                       // Script central 121 (H2-1) : mises en relation d'une officine légère avec des officines équipées
                       or "relations"
                       // Script central 122 (H2-2) : demandes de produits reçues par une officine légère
                       or "demandes-recues"
                       // Script central 123 (H2-3) : registre et balance des échanges d'une officine légère, échange à imprimer
                       or "echanges" or "echange-imprimable"
                       // Script central 124 (H2-4) : règlements avec les confrères reliés
                       or "reglements"
                       // Script central 126 (H2-5) : demande de produits à un confrère relié, demandes envoyées
                       or "demander" or "demandes-envoyees");
    }

    /// <summary>Lot S7.3 : envoi d'un ordre du titulaire, /actions/mes-officines/{uuid}/ordre (POST) ; script central 038 : retrait du
    /// rattachement (…/retrait) et message à afficher sur les postes (…/message) ; script central 047 (réseau RS3a) : signature de la
    /// charte (…/charte), adhésion à un réseau par défaut (…/adhesion) et départ (…/depart) ; script central 049 (RS3b) : réseaux
    /// d'entraide (…/entraide-creer, -demander, -rejoindre, -repondre, -inviter, -quitter) ; script central 051
    /// (RS3d) : proposition de mise à jour des référentiels (…/referentiel).</summary>
    public static bool ActionOfficineTitulaire(string chemin)
    {
        var morceaux = chemin.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return morceaux.Length == 4 && string.Equals(morceaux[0], "actions", StringComparison.OrdinalIgnoreCase)
               && string.Equals(morceaux[1], "mes-officines", StringComparison.OrdinalIgnoreCase)
               && Guid.TryParseExact(morceaux[2], "D", out _)
               && morceaux[3].ToLowerInvariant() is "ordre" or "retrait" or "message" or "charte" or "adhesion" or "depart"
                   or "entraide-creer" or "entraide-demander" or "entraide-rejoindre" or "entraide-repondre" or "entraide-inviter" or "entraide-quitter" or "referentiel"
                   // Script central 053 (RS3c) : proposer un vote, voter, répondre (membre visé), porter plainte
                   or "vote-proposer" or "vote-voter" or "vote-repondre" or "plainte-porter"
                   // Script central 060 : demande d'expulsion pour faute grave
                   or "faute-grave"
                   // Script central 063 (lot RSG) : confirmation d'une garde de l'officine
                   or "garde-confirmer"
                   // Script central 121 (H2-1) : réponse à une demande de mise en relation (accepter avec code, refuser) et retrait (code)
                   or "relation-repondre" or "relation-retirer"
                   // Script central 122 (H2-2) : réponse à une demande de produit (accepter, refuser ; sans code)
                   or "demande-repondre"
                   // Script central 123 (H2-3) : remise des boîtes accordées (code « echange »)
                   or "demande-remettre"
                   // Script central 124 (H2-4) : règlement déclaré (code « echange ») ; réponse à un mouvement (confirmer avec code, contester, annuler)
                   or "reglement-declarer" or "mouvement-traiter"
                   // Script central 126 (H2-5) : envoi d'une demande, annulation, « reçu » (sans code)
                   or "demande-envoyer" or "demande-envoyee-annuler" or "demande-envoyee-recue";
    }

    /// <summary>Adresse de redirection, ou null si la requête peut passer (règle pure, testée).</summary>
    public static string? Redirection(PathString chemin, SessionEcran? session)
    {
        var c = chemin.Value ?? "/";
        if (Statique(chemin)) return null;
        bool Parmi(string[] liste) => liste.Any(p => string.Equals(c, p, StringComparison.OrdinalIgnoreCase));
        if (session is null) return Parmi(Publiques) ? null : "/connexion";
        return session.Etape switch
        {
            "code" => Parmi(EtapeCode) || Parmi(Publiques) ? null : "/code",
            "mot_de_passe" => Parmi(EtapeMotDePasse) || Parmi(Publiques) ? null : "/mot-de-passe",
            _ when session.Titulaire => c is "/" or "/officines" or "/connexion" or "/code" ? "/mes-officines"
                : Parmi(Communs) || Parmi(Titulaire) || EcranOfficineTitulaire(c) || ActionOfficineTitulaire(c) ? null : "/acces-refuse",
            // Revue I2 : LISTE FERMÉE pour l'éditeur aussi (comme pour le titulaire) ; tout chemin hors liste, y compris ceux du titulaire,
            // mène à « accès refusé ». L'éditeur garde le code de confirmation de ses propres actions (/actions/code-action).
            _ when session.Editeur => c is "/connexion" or "/code" ? "/officines"
                : Parmi(Communs) || Parmi(Editeur) || EcranOfficineEditeur(c) || ActionEditeur(c) ? null : "/acces-refuse",
            // Script central 106 : le technicien arrive sur ses interventions ; tout autre écran mène à « accès refusé »
            _ when session.Technicien => c is "/" or "/connexion" or "/code" ? "/interventions"
                : Parmi(Communs) || Parmi(Technicien) ? null : "/acces-refuse",
            _ => Parmi(Communs) ? null : "/acces-refuse",
        };
    }

    public static async Task Appliquer(HttpContext ctx, RequestDelegate suite)
    {
        // Script central 122 (H2-2) : compteur des demandes reçues (lu toutes les 30 secondes par la page) : PAS de lecture de la session ici,
        // qui la prolongerait ; la base revérifie la session sans la prolonger (cloud_ecran_titulaire_legere_demandes_compteur)
        if (HttpMethods.IsGet(ctx.Request.Method) && Points.ActionsDemandesRecues.EstCompteur(ctx.Request.Path.Value, out _))
        {
            await suite(ctx);
            return;
        }
        SessionEcran? session = null;
        string? empreinte = null;
        if (!Statique(ctx.Request.Path) && ctx.Request.Cookies[Jetons.Cookie] is { Length: > 20 and < 100 } jeton)
        {
            empreinte = Jetons.Empreinte(jeton);
            session = await ctx.RequestServices.GetRequiredService<DepotEcrans>().SessionAsync(empreinte, ctx.RequestAborted);
            if (session is null)
            {
                Jetons.Retirer(ctx.Response);
                empreinte = null;
            }
        }
        ContexteEcran.Poser(ctx, session, empreinte);
        if (Redirection(ctx.Request.Path, session) is { } vers)
        {
            ctx.Response.Redirect(vers);
            return;
        }
        await suite(ctx);
    }
}

/// <summary>
/// Code d'activation (ou, script central 038, mot de passe provisoire d'un compte remis à zéro) tout juste créé : gardé en MÉMOIRE
/// seulement, 2 minutes, pour la seule session qui l'a créé, et rendu une seule fois (page « code affiché » ou « mot de passe
/// provisoire ») ; jamais en base, dans un journal ni sur disque.
/// </summary>
public sealed class CodesAffiches(TimeProvider horloge)
{
    /// <summary>Script central 038 : « serveur » réservé au mot de passe provisoire d'un compte (l'identifiant est alors celui du compte).</summary>
    public const string MotDePasse = "mot_de_passe";
    /// <summary>Script central 049 : « serveur » réservé au code d'invitation d'un réseau d'entraide (l'identifiant est celui de l'officine).</summary>
    public const string Invitation = "invitation";

    private sealed record Entree(long Session, Guid Officine, string Serveur, string Code, DateTimeOffset Expire);

    private readonly ConcurrentDictionary<string, Entree> entrees = new();

    public string Garder(long session, Guid officine, string serveur, string code)
    {
        foreach (var (cle, e) in entrees) if (e.Expire < horloge.GetUtcNow()) entrees.TryRemove(cle, out _);
        var reference = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        entrees[reference] = new Entree(session, officine, serveur, code, horloge.GetUtcNow().AddMinutes(2));
        return reference;
    }

    public (Guid Officine, string Serveur, string Code)? Prendre(string? reference, long session)
    {
        if (reference is null || !entrees.TryRemove(reference, out var e)) return null;
        return e.Session == session && e.Expire >= horloge.GetUtcNow() ? (e.Officine, e.Serveur, e.Code) : null;
    }
}

/// <summary>
/// Script central 040 : comptes créés, importés ou remis à zéro, avec leur mot de passe provisoire et le résultat des envois, gardés en
/// MÉMOIRE seulement, 2 minutes, pour la seule session de l'éditeur, et rendus une seule fois (page « mot de passe provisoire ») ;
/// jamais en base, dans un journal, une adresse ni sur disque.
/// </summary>
public sealed class ComptesAffiches(TimeProvider horloge)
{
    public sealed record Lot(string Nature, IReadOnlyList<Pharma.Shared.CompteTransmis> Comptes);

    private sealed record Entree(long Session, Lot Lot, DateTimeOffset Expire);

    private readonly ConcurrentDictionary<string, Entree> entrees = new();

    /// <param name="nature">creation, remise ou import.</param>
    public string Garder(long session, string nature, IReadOnlyList<Pharma.Shared.CompteTransmis> comptes)
    {
        foreach (var (cle, e) in entrees) if (e.Expire < horloge.GetUtcNow()) entrees.TryRemove(cle, out _);
        var reference = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        entrees[reference] = new Entree(session, new Lot(nature, comptes), horloge.GetUtcNow().AddMinutes(2));
        return reference;
    }

    public Lot? Prendre(string? reference, long session)
    {
        if (reference is null || !entrees.TryRemove(reference, out var e)) return null;
        return e.Session == session && e.Expire >= horloge.GetUtcNow() ? e.Lot : null;
    }
}

/// <summary>
/// Script central 040 : aperçu d'un fichier d'import (lignes lues et statut de chacune), gardé en MÉMOIRE seulement, 15 minutes, pour
/// la seule session de l'éditeur qui l'a déposé (référence tirée au sort dans l'adresse, jamais les lignes) ; retiré à la création.
/// </summary>
public sealed class ApercusImport(TimeProvider horloge)
{
    public static readonly TimeSpan Duree = TimeSpan.FromMinutes(15);

    private sealed record Entree(long Session, IReadOnlyList<Pharma.Shared.LigneCompteImport> Lignes, DateTimeOffset Expire);

    private readonly ConcurrentDictionary<string, Entree> entrees = new();

    public string Garder(long session, IReadOnlyList<Pharma.Shared.LigneCompteImport> lignes)
    {
        foreach (var (cle, e) in entrees)
            if (e.Expire < horloge.GetUtcNow() || e.Session == session) entrees.TryRemove(cle, out _);   // un aperçu à la fois par session
        var reference = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        entrees[reference] = new Entree(session, lignes, horloge.GetUtcNow().Add(Duree));
        return reference;
    }

    public IReadOnlyList<Pharma.Shared.LigneCompteImport>? Lire(string? reference, long session) =>
        reference is not null && entrees.TryGetValue(reference, out var e) && e.Session == session && e.Expire >= horloge.GetUtcNow() ? e.Lignes : null;

    /// <summary>Statuts mis à jour (nouvel avis de la base au moment de la confirmation) ; l'échéance ne change pas.</summary>
    public void Remplacer(string reference, long session, IReadOnlyList<Pharma.Shared.LigneCompteImport> lignes)
    {
        if (entrees.TryGetValue(reference, out var e) && e.Session == session) entrees[reference] = e with { Lignes = lignes };
    }

    public void Retirer(string? reference)
    {
        if (reference is not null) entrees.TryRemove(reference, out _);
    }
}
