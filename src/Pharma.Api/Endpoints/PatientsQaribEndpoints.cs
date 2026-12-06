using System.Globalization;
using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;
using Pharma.Application.Vitrine;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Tracodex Qarib, étape « Ordonnance et réservation » (lot L1, script 212) : API locale du poste, <c>/api/patients/qarib</c>. Réglage, accord et
/// clé : pharmacien titulaire (mot de passe ressaisi pour l'accord, son retrait et la clé). File : « patients.consulter » ; prise, photo, lignes,
/// jugement : « patients.juger » ; signalement : « patients.signaler ». La photo n'est rendue qu'au pharmacien qui a pris la demande, déchiffrée en
/// mémoire, sans cache. Le flux d'événements existant (GET /api/caisse/evenements) porte la sorte « qarib_file », sans donnée.
/// Refus métier : 422 avec le champ en cause ; central indisponible : 503 avec le motif.
/// </summary>
internal static class PatientsQaribEndpoints
{
    private const string IdDossier = "{id:regex(^[A-Za-z0-9_-]{{1,64}}$)}";
    private const string IdComplement = "{id:regex(^[0-9]{{1,18}}$)}";
    private const string IdReservation = "{id:regex(^[0-9a-fA-F-]{{36}}$)}";

    public static void MapPatientsQarib(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/patients/qarib");

        // Compteur pour TOUS les postes (tout utilisateur connecté, 2026-12-05) : nombre à juger et échéance la plus proche, aucune donnée du patient
        g.MapGet("/compteur", async (CompterQaribAJuger c, CancellationToken ct) =>
            {
                var (n, e) = await c.ExecuterAsync(ct);
                return Results.Ok(new CompteurQaribDto(n, e is { } u ? Utc(u) : null));
            })
           .ExigerConnexion();

        // Relance urgente (tout employé connecté, 2026-12-05) : les postes des employés qui peuvent juger affichent une alerte urgente ;
        // aucune donnée du patient n'est transmise (signal seul, sur le flux des postes)
        g.MapPost("/relancer", (ISignauxCaisse signaux) =>
            {
                signaux.Signaler(SortesSignal.QaribRelance);
                return Results.NoContent();
            })
           .ExigerConnexion();

        g.MapGet("/etat", async (ConsulterEtatQarib c, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var e = await c.ExecuterAsync(user.UtilisateurId(), ct);
                return Results.Ok(new EtatQaribDto(VersDto(e.Reglage), e.Cle is { } k ? new CleQaribDto(k.CleId, k.ClePublique, k.Version, Utc(k.CreeLeUtc)) : null, e.AJuger));
            })
           .ExigerPermission(Permissions.PatientsConsulter);

        // ---- Titulaire seulement (contrôlé par chaque cas d'usage ; le droit « patients.consulter » ne sert ici que de porte d'entrée) ----
        g.MapPut("/reglage", async (ReglageQaribRequete d, EnregistrerReglageQarib e, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await e.ExecuterAsync(d.Active, d.DelaiRetraitMinutes, d.ReserveBoites, user.UtilisateurId(), ct);
                return Results.Ok(new ReponseVitrineDto("ok"));
            })
           .ExigerPermission(Permissions.PatientsConsulter);

        g.MapPost("/cle", async (MotDePasseQaribRequete d, GenererCleQarib g2, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var k = await g2.ExecuterAsync(d.MotDePasse, user.UtilisateurId(), ct);
                return Results.Ok(new CleQaribDto(k.CleId, k.ClePublique, k.Version, Utc(k.CreeLeUtc)));
            })
           .ExigerPermission(Permissions.PatientsConsulter);

        g.MapGet("/charte", async (string? langue, LireCharteQarib l, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await l.ExecuterAsync(langue, user.UtilisateurId(), ct);
                return r.Charte is { } c ? Results.Ok(new CharteQaribDto(c.Version, c.Langue, c.Texte, c.Empreinte)) : Indisponible(r.Indisponible);
            })
           .ExigerPermission(Permissions.PatientsConsulter);

        g.MapPost("/accord", async (AccordQaribRequete d, DonnerAccordQarib a, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await a.ExecuterAsync(d.Version, d.Empreinte, d.Langue, d.MotDePasse, user.UtilisateurId(), ct);
                return r.Statut switch
                {
                    ResultatAccordQarib.Ok => Results.Ok(new ReponseVitrineDto("ok")),
                    ResultatAccordQarib.VersionDepassee => Results.Json(new ErreurDto(
                        $"La charte a changé au serveur central (version {r.VersionCourante}) : relisez-la avant de donner votre accord.", "charte"),
                        statusCode: StatusCodes.Status409Conflict),
                    _ => Indisponible(r.Motif)
                };
            })
           .ExigerPermission(Permissions.PatientsConsulter);

        g.MapPost("/retrait-accord", async (MotDePasseQaribRequete d, RetirerAccordQarib r, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await r.ExecuterAsync(d.MotDePasse, user.UtilisateurId(), ct);
                return Results.Ok(new ReponseVitrineDto("ok"));
            })
           .ExigerPermission(Permissions.PatientsConsulter);

        // ---- File et jugement ----
        g.MapGet("/demandes", async (string? etat, int? page, int? taille, ListerFileQarib l, IHorloge horloge, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await l.ExecuterAsync(string.IsNullOrWhiteSpace(etat) ? null : etat.Trim(), DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<DemandeQaribDto>(p.Lignes.Select(x => VersDto(x, ListerFileQarib.DeclineParUnCollegue(x, user.UtilisateurId(), horloge.MaintenantUtc))).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.PatientsConsulter);

        g.MapGet($"/demandes/{IdDossier}", async (string id, ListerFileQarib l, IHorloge horloge, ClaimsPrincipal user, CancellationToken ct) =>
                await l.LireAsync(id, user.UtilisateurId(), ct) is { } d
                    ? Results.Ok(VersDto(d, ListerFileQarib.DeclineParUnCollegue(d, user.UtilisateurId(), horloge.MaintenantUtc)))
                    : Results.Json(new ErreurDto(PrendreDemandeQarib.RefusInconnue), statusCode: StatusCodes.Status404NotFound))
           .ExigerPermission(Permissions.PatientsConsulter);

        g.MapPost($"/demandes/{IdDossier}/prendre", async (string id, PrendreDemandeQarib p, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await p.ExecuterAsync(id, user.UtilisateurId(), ct);
                return r.Accordee
                    ? Results.Ok(new PriseQaribDto(true, null, r.PriseJusquaUtc is { } j ? Utc(j) : null))
                    : Results.Json(new PriseQaribDto(false, r.PrisParNom, r.PriseJusquaUtc is { } j2 ? Utc(j2) : null), statusCode: StatusCodes.Status409Conflict);
            })
           .ExigerPermission(Permissions.PatientsJuger);

        g.MapPost($"/demandes/{IdDossier}/relacher", async (string id, PrendreDemandeQarib p, ClaimsPrincipal user, CancellationToken ct) =>
                await p.RelacherAsync(id, user.UtilisateurId(), ct) ? Results.NoContent() : Results.Json(new ErreurDto("Vous ne tenez pas cette demande."), statusCode: StatusCodes.Status409Conflict))
           .ExigerPermission(Permissions.PatientsJuger);

        g.MapGet($"/demandes/{IdDossier}/image", async (string id, HttpContext http, OuvrirOrdonnanceQarib o, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await o.ExecuterAsync(id, http.Request.Poste(), user.UtilisateurId(), ct);
                // La photo ne se garde nulle part : ni cache du navigateur, ni du serveur
                http.Response.Headers.CacheControl = "no-store";
                http.Response.Headers.Pragma = "no-cache";
                return Results.Ok(new OrdonnanceOuverteQaribDto(r.DossierId, r.Pseudonyme, r.Prenom,
                    r.Pages.Select(p => new PageOrdonnanceQaribDto(p.TypeMime, Convert.ToBase64String(p.Octets))).ToList()));
            })
           .ExigerPermission(Permissions.PatientsJuger);

        g.MapPost($"/demandes/{IdDossier}/lignes/controle", async (string id, ControleLignesQaribRequete d, ControlerLignesQarib c, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await c.ExecuterAsync(Lignes(d.Lignes), user.UtilisateurId(), ct);
                return Results.Ok(new ControleLignesQaribDto(r.Basculer, r.Sensibles.Select(p => new ProduitSensibleQaribDto(p.Id, p.Nom, p.Classe, p.Sensible)).ToList()));
            })
           .ExigerPermission(Permissions.PatientsJuger);

        g.MapPost($"/demandes/{IdDossier}/juger", async (string id, JugementQaribRequete d, JugerDemandeQarib j, ClaimsPrincipal user, CancellationToken ct) =>
                Reponse(await j.ExecuterAsync(id, d.Conforme, d.Motif, Lignes(d.Lignes), d.Confirme, user.UtilisateurId(), ct)))
           .ExigerPermission(Permissions.PatientsJuger);

        // Refus à la réception sans ouvrir la photo (scripts central 099 et officine 216) : réservé à ceux qui jugent, raison obligatoire
        g.MapPost($"/demandes/{IdDossier}/decliner", async (string id, RefusQaribLocalRequete d, DeclinerDemandeQarib s, HttpRequest requete, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await s.ExecuterAsync(id, d.Motif, d.Commentaire, user.UtilisateurId(), requete.Poste(), ct);
                return Results.Ok(new ResultatRefusQaribDto(r.Statut, r.Message));
            })
           .ExigerPermission(Permissions.PatientsJuger);

        // Suivi des refus à la réception : par employé (jour, 7 jours, 30 jours) et par motif, derniers refus paginés
        g.MapGet("/refus", async (int? page, int? taille, SuivreRefusQarib s, ISessionsCaisse sessions, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var (suivi, derniers) = await s.ExecuterAsync(new DemandePage(page ?? 1, taille ?? DemandePage.TailleParDefaut), user.UtilisateurId(), ct);
                var p = await sessions.ParametresAsync(ct);
                return Results.Ok(new RefusQaribPageDto(
                    suivi.Select(x => new SuiviRefusQaribDto(x.UtilisateurId, x.Employe, x.Jour, x.Semaine, x.Mois, x.ParMotif.ToDictionary())).ToList(),
                    derniers.Lignes.Select(x => new RefusQaribDto(x.Id, x.DossierId, x.Employe, x.Poste, x.Motif, x.Commentaire, new DateTimeOffset(DateTime.SpecifyKind(x.RefuseLeUtc, DateTimeKind.Utc)))).ToList(),
                    derniers.Total, derniers.Numero, derniers.Taille, p.SeuilRefusQaribJour, p.SeuilRefusQaribSemaine));
            })
           .ExigerPermission(Permissions.PatientsJuger);

        g.MapPost($"/demandes/{IdDossier}/signaler", async (string id, SignalementQaribRequete d, SignalerDemandeQarib s, ClaimsPrincipal user, CancellationToken ct) =>
                Reponse(await s.ExecuterAsync(id, d.Motif, d.Commentaire, user.UtilisateurId(), ct)))
           .ExigerPermission(Permissions.PatientsSignaler);

        // ---- Proposition d'officine pour compléter l'ordonnance (pharmacien qui l'a jugée conforme ; officines de SES réseaux et 2e et 3e choix du patient) ----
        g.MapGet($"/demandes/{IdDossier}/officines-proposables", async (string id, ListerOfficinesProposablesQarib l, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await l.ExecuterAsync(id, user.UtilisateurId(), ct);
                return r.Donnees is { } p ? Results.Ok(VersDto(p)) : Indisponible(r.Indisponible);
            })
           .ExigerPermission(Permissions.PatientsJuger);

        g.MapPost($"/demandes/{IdDossier}/proposer", async (string id, ProposerQaribRequete d, ProposerOfficineQarib p, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await p.ExecuterAsync(id, d.OfficineId, user.UtilisateurId(), ct);
                return r.Statut == ResultatProposerQarib.Ok ? Results.Ok(new PropositionFaiteQaribDto(r.EtatComplement, r.AccordRequis)) : Indisponible(r.Motif);
            })
           .ExigerPermission(Permissions.PatientsJuger);

        // ---- Compléments à confirmer (l'officine retenue confirme ou refuse ; jamais la photo) ----
        g.MapGet("/complements", async (int? page, int? taille, ListerComplementsQarib l, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await l.ExecuterAsync(DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return r.Page is { } p
                    ? Results.Ok(new PageDto<ComplementQaribDto>(p.Lignes.Select(VersDto).ToList(), p.Total, p.Numero, p.Taille))
                    : Indisponible(r.Indisponible);
            })
           .ExigerPermission(Permissions.PatientsCompleter);

        g.MapPost($"/complements/{IdComplement}/repondre", async (string id, ReponseComplementQaribRequete d, RepondreComplementQarib r, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var res = await r.ExecuterAsync(long.Parse(id, CultureInfo.InvariantCulture), d.Confirme, d.Motif,
                    d.Lignes?.Select(l => new LigneReponseCentrale(l.Ligne, l.ProduitId, l.Prix)).ToList(), user.UtilisateurId(), ct);
                return res.Statut == ResultatReponseComplementQarib.Ok ? Results.Ok(new ReponseComplementQaribDto(res.EtatDossier)) : Indisponible(res.Motif);
            })
           .ExigerPermission(Permissions.PatientsCompleter);

        // ---- Retrait par code à la caisse (lot E3) : ouvre la réservation ; la caisse remplit le panier, l'encaissement suit les règles habituelles ----
        // Réponse 200 avec un statut stable pour tout résultat métier (code inconnu, expiré, autre officine, central injoignable…) : le poste garde la saisie et affiche le
        // message. Le code n'est ni journalisé ni gardé (corps de la demande, jamais l'adresse). Droit refusé : 403 ; service inactif : statut « inactif ».
        g.MapPost("/retrait/ouvrir", async (RetraitOuvrirQaribLocalRequete d, OuvrirRetraitQarib o, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                var r = await o.ExecuterAsync(d.Code, user.UtilisateurId(), ct);
                return Results.Ok(new ResultatRetraitQaribDto(r.Statut, r.Message, r.Retrait is { } t
                    ? new RetraitQaribDto(t.ReservationId, t.Prenom, Utc(t.ExpireLeUtc), t.Lignes.Select(l => new LigneRetraitQaribDto(l.Ligne, l.ProduitId, l.Nom, l.Quantite, l.Prix)).ToList())
                    : null));
            })
           .ExigerPermission(Permissions.PatientsRetirer);

        // ---- Ticket de préparation et annulation sans encaissement (2026-12-05) : même droit que le retrait (« patients.retirer »), car c'est le même cycle du sachet ----
        // Réponse 200 avec un statut stable pour tout résultat métier ; jamais le code complet (le poste n'a que sa fin), jamais le téléphone ni le nom du patient.
        g.MapGet($"/demandes/{IdDossier}/reservations", async (string id, ListerReservationsQarib l, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
                Results.Ok(VersDto(await l.ExecuterAsync(id, null, user.UtilisateurId(), ct), http)))
           .ExigerPermission(Permissions.PatientsRetirer);

        // Toutes les réservations actives de l'officine (écran des réservations à retirer) ; « role » : principale ou complement
        g.MapGet("/reservations", async (string? role, ListerReservationsQarib l, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
                Results.Ok(VersDto(await l.ExecuterAsync(null, string.IsNullOrWhiteSpace(role) ? null : role.Trim(), user.UtilisateurId(), ct), http)))
           .ExigerPermission(Permissions.PatientsRetirer);

        g.MapPost($"/reservations/{IdReservation}/annuler", async (string id, AnnulerReservationQarib a, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await a.ExecuterAsync(id, user.UtilisateurId(), ct);
                return Results.Ok(new ResultatAnnulationReservationQaribDto(r.Statut, r.Message, r.Suite));
            })
           .ExigerPermission(Permissions.PatientsRetirer);

        // ---- Activation d'un compte patient au comptoir : le vendeur ne voit que le prénom et les 4 derniers chiffres du téléphone ----
        g.MapPost("/activation/lire", async (LireActivationQaribRequete d, LireActivationQarib l, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await l.ExecuterAsync(d.Qr, user.UtilisateurId(), ct);
                return r.Lue is { } a ? Results.Ok(new ActivationQaribLueDto(a.ActivationId, a.Prenom, a.QuatreDerniers)) : Indisponible(r.Indisponible);
            })
           .ExigerPermission(Permissions.PatientsActiver);

        g.MapPost("/activation/decider", async (DeciderActivationQaribRequete d, DeciderActivationQarib c, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await c.ExecuterAsync(d.ActivationId, d.Accepte, user.UtilisateurId(), ct);
                return r.Statut == ResultatDecisionActivationQarib.Ok ? Results.Ok(new ReponseVitrineDto("ok")) : Indisponible(r.Motif);
            })
           .ExigerPermission(Permissions.PatientsActiver);
    }

    private static ReservationsQaribDto VersDto(ResultatReservationsQarib r, HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        return new ReservationsQaribDto(r.Statut, r.Message, r.Reservations.Select(x => new ReservationQaribDto(x.ReservationId, x.DossierId, x.Role, x.Prenom, x.CodeFin, Utc(x.ExpireLeUtc),
            x.Lignes.Select(y => new LigneRetraitQaribDto(y.Ligne, y.ProduitId, y.Nom, y.Quantite, y.Prix)).ToList())).ToList());
    }

    private static IResult Reponse(ResultatJugementQarib r) => r.Statut == ResultatJugementQarib.Ok
        ? Results.Ok(new ResultatJugementQaribDto(r.Statut, r.PhotoEffacee, r.CentralPrevenu, null,
            r.PhotoEffacee && !r.CentralPrevenu ? "Photo effacée ici ; le serveur central n'a pas pu être prévenu." : null))
        : Indisponible(r.Motif);

    private static IResult Indisponible(string? motif) =>
        Results.Json(new ErreurDto(CentralVitrine.Message(motif ?? CentralVitrine.Injoignable), motif), statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IReadOnlyList<LigneProposee>? Lignes(List<LigneQaribRequete>? l) => l?.Select(x => new LigneProposee(x.ProduitId, x.Quantite, x.EnStock, x.Prix)).ToList();

    private static DateTimeOffset Utc(DateTime d) => new(DateTime.SpecifyKind(d, DateTimeKind.Utc));

    private static ReglageQaribDto VersDto(ReglageQarib r) => new(r.Active, r.DelaiRetraitMinutes, r.ReserveBoites, r.Accord, r.CharteVersion,
        r.AccordLeUtc is { } a ? Utc(a) : null, r.AccordParNom, r.RetraitLeUtc is { } t ? Utc(t) : null);

    private static DemandeQaribDto VersDto(DemandeQarib d, bool declinaisonEnCours) => new(d.DossierId, d.RangChoix, d.Pseudonyme, d.Prenom, d.Etat, Utc(d.RecueLeUtc),
        d.EcheanceReponseUtc is { } e ? Utc(e) : null, Utc(d.EffacerAvantUtc), d.PrisParNom, d.PriseJusquaUtc is { } p ? Utc(p) : null, d.Jugement, d.MotifRefus, declinaisonEnCours);

    private static PropositionsQaribDto VersDto(PropositionCentrale p) => new(
        p.Officines.Select(o => new OfficineProposableQaribDto(o.OfficineId, o.Nom, o.Commune ?? "", int.Parse(o.WilayaCode!, CultureInfo.InvariantCulture), o.WilayaNom!,
            o.DistanceKm is { } k ? (double)k : null, o.EstChoixPatient ? "choix_patient" : "reseau", o.RangChoix, o.HorsWilaya, o.CouvreTout, o.NbLignes)).ToList(),
        p.Manquants.Select(m => new LigneComplementQaribDto(null, m.Libelle, m.Quantite, null, m.Ligne)).ToList(), p.EcheanceUtc is { } e ? Utc(e) : null);

    private static ComplementQaribDto VersDto(ComplementLocal c) => new(c.ComplementId.ToString(CultureInfo.InvariantCulture), c.Prenom, c.Etat, Utc(c.RecuLeUtc),
        c.EcheanceUtc is { } e ? Utc(e) : null, c.Lignes.Select(l => new LigneComplementQaribDto(l.ProduitId, l.Libelle, l.Quantite, l.Prix, l.Ligne)).ToList(), c.DossierId);
}
