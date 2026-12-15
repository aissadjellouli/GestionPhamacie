using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.Patients;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

internal static class PatientsEndpoints
{
    public static void MapPatients(this RouteGroupBuilder api)
    {
        // Recherche rapide (suggestions pendant la frappe, décision du titulaire 2026-11-18) : droit de vendre ou Factures ; sans le
        // droit de vendre, ni organisme, ni fin de droits, ni dette, ni plafond dans la réponse (champs nuls, masqués par l'Application)
        api.MapGet("/patients", async (string? q, RechercherPatients rechercher, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await rechercher.PourEmployeAsync(q, user.UtilisateurId(), ct)).Select(p => new PatientDto(p.Id, p.Nom, p.Prenom,
                    p.Telephone, p.NumAssure, p.OrganismeId, p.Organisme, p.PlafondCredit, p.SoldeCredit, p.DateFinDroit,
                    PlusDe75Ans: p.PlusDe75Ans, Chronique: p.Chronique)).ToList()))
           .ExigerPermission(DroitsRecherche);

        api.MapPost("/patients", async (NouveauPatientDto req, CreerPatient creer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await creer.ExecuterAsync(new NouveauPatient(
                    req.Nom, req.Prenom, req.Telephone, req.NumAssure, req.OrganismeId, req.PlafondCredit, req.Email), user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.CaisseVendre);

        // Carnet des opérations (loi 25-11, E2) : chaque ouverture de fiche est tracée (identifiant, écran d'origine, motif de l'écran),
        // une fois par minute au plus pour le même écran (rafraîchissement)
        api.MapGet("/patients/{id:long}/fiche", async (long id, string? contexte, LireFichePatient lire, Pharma.Application.Commun.IHorloge horloge,
                TraceConsultation trace, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var f = await lire.ExecuterAsync(id, ct);
                var origine = MotifsCarnet.Contexte(contexte ?? "fiche");
                await trace.NoterAsync(user.UtilisateurId(), ActionsCarnet.FicheOuverte, "patient", id,
                    new Dictionary<string, object?> { ["contexte"] = origine }, Permissions.CaisseVendre, MotifsCarnet.Motif(origine), ct);
                var proches = await lire.ProchesAsync(id, ct);
                // Assuré principal possible : l'actuel, et les fiches de même n° de base qui peuvent l'être (pas ses propres ayants droit)
                var candidats = proches.Where(p => p.Id == f.AssurePrincipalId
                        || (FamillePatient.PeutEtrePrincipal(p.Lien, p.AssurePrincipalId) && p.AssurePrincipalId != id
                            && FamillePatient.NumeroBase(p.NumAssure) is { } b && b == FamillePatient.NumeroBase(f.NumAssure)))
                    .Select(Dto).ToList();
                var proposition = FamillePatient.Proposition(f.Id, f.NumAssure, f.Lien, f.AssurePrincipalId, proches);
                return Results.Ok(new FichePatientDto(f.Id, f.Nom, f.Prenom, f.DateNaissance, f.Telephone, f.Email, f.NumAssure, f.OrganismeId,
                    f.Chronique, f.PlafondCredit, f.SoldeCredit, f.Lien, f.AssurePrincipalId, candidats, proposition is null ? null : Dto(proposition), f.DateFinDroit,
                    // Pastille « +75 ans » de la fiche (lot A, 2026-12-01), d'après la date de naissance enregistrée
                    Pharma.Domain.Ventes.PastillesPatient.PlusDe75Ans(f.DateNaissance, horloge.Aujourdhui)));
                static ProchePatientDto Dto(ProchePatient p) => new(p.Id, p.Nom, p.NumAssure, p.Lien);
            })
           .ExigerPermission(Permissions.CaisseVendre);

        // Carnet des opérations (loi 25-11, E2, décision C2) : un patient choisi dans les suggestions est tracé AU CHOIX (jamais à chaque
        // frappe, jamais le texte tapé) : identifiant, écran d'origine (liste fermée), motif de l'écran. Appel du poste sans attente.
        api.MapPost("/patients/{id:long}/choix", async (long id, ChoixPatientRequete req, TraceConsultation trace, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var origine = MotifsCarnet.Contexte(req.Contexte);
                await trace.NoterAsync(user.UtilisateurId(), ActionsCarnet.PatientChoisi, "patient", id,
                    new Dictionary<string, object?> { ["contexte"] = origine }, null, MotifsCarnet.Motif(origine), ct);
                return Results.NoContent();
            })
           .ExigerPermission(DroitsRecherche);

        // Avoir du patient (script 106) : solde (jamais négatif) et mouvements, séparés de sa dette
        api.MapGet("/patients/{id:long}/avoir", async (long id, int? page, int? taille, Pharma.Application.Caisse.ConsulterAvoir consulter, CancellationToken ct) =>
            {
                var s = await consulter.ExecuterAsync(id, Pharma.Application.Commun.DemandePage.Lire(page, taille), ct);
                return Results.Ok(new AvoirPatientDto(s.Solde, new PageDto<AvoirMouvementDto>(s.Mouvements.Lignes.Select(m => new AvoirMouvementDto(
                        m.Id, m.Sens, m.Montant, m.SoldeApres, m.VenteId, m.NumeroVente, m.Motif, new DateTimeOffset(DateTime.SpecifyKind(m.CreeLe, DateTimeKind.Utc)),
                        m.CreePar, m.Origine, m.BonSortie)).ToList(),
                    s.Mouvements.Total, s.Mouvements.Numero, s.Mouvements.Taille)));
            })
           .ExigerPermission(Permissions.CaisseVendre);

        // Remboursement d'un avoir (D-10) : sortie du tiroir « Remboursement d'un client », même droit et même seuil que les sorties
        api.MapPost("/patients/{id:long}/avoir/remboursement", async (long id, RemboursementAvoirRequete req, Pharma.Application.Caisse.RembourserAvoir rembourser,
                ClaimsPrincipal user, HttpRequest requete, CancellationToken ct) =>
            {
                var bon = await rembourser.ExecuterAsync(id, req.Montant, req.Motif, user.UtilisateurId(), requete.Poste(), ct);
                return Results.Created($"/api/caisse/tiroir/mouvements/{bon.Id}", new OuvertureTiroirDto(bon.Id, bon.Numero));
            })
           .ExigerPermission(Permissions.CaisseOuvrirTiroir)
           .GererErreursMetier();

        // Membres de la famille (script 090) proposés en priorité pour « Remis à » / « Pour » à la caisse (2026-11-15)
        api.MapGet("/patients/{id:long}/proches", async (long id, LireFichePatient lire, CancellationToken ct) =>
                Results.Ok((await lire.ProchesAsync(id, ct)).Where(p => p.Id != id).Select(p => new ProchePatientDto(p.Id, p.Nom, p.NumAssure, p.Lien)).ToList()))
           .ExigerPermission(Permissions.CaisseVendre);

        // Fiche et canaux pour prévenir le patient (2026-12-15) : canaux contrôlés avec les nouvelles coordonnées avant tout enregistrement
        api.MapPut("/patients/{id:long}", async (long id, FichePatientDto d, Pharma.Application.Achats.ModifierFichePatientEtChoix modifier, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await modifier.ExecuterAsync(new FichePatient(id, d.Nom, d.Prenom, d.DateNaissance, d.Telephone, d.Email, d.NumAssure, d.OrganismeId,
                    d.Chronique, d.PlafondCredit, 0, d.Lien, d.AssurePrincipalId, d.DateFinDroit),
                    d.Prevenir is { } p ? new Pharma.Application.Achats.CanauxFiche(p.Sms, p.Email, p.Appel) : null, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CaisseVendre);

        // Contrôle de fin de droits Chifa (2026-11-15) : « Mettre à jour la date » (caisse, liste de suivi), journalisé (patient_modifie)
        api.MapPut("/patients/{id:long}/fin-droit", async (long id, FinDroitDto d, MettreAJourFinDroit maj, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await maj.ExecuterAsync(id, d.DateFinDroit, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CaisseVendre);

        // Patients › « Droits expirés ou bientôt expirés » : paginée, filtrée par état, organisme et période (date de fin)
        api.MapGet("/patients/droits-chifa", async (string? etat, string? organisme, DateOnly? du, DateOnly? au, int? page, int? taille,
                ListerSuiviDroitsChifa lister, Pharma.Application.Commun.IHorloge horloge, TraceConsultation trace, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await lister.ExecuterAsync(etat, organisme, du, au, Pharma.Application.Commun.DemandePage.Lire(page, taille), ct);
                await trace.NoterAsync(user.UtilisateurId(), ActionsCarnet.DroitsChifaConsultes, "patient", null, new Dictionary<string, object?>
                    { ["etat"] = etat, ["organisme"] = organisme, ["du"] = du, ["au"] = au, ["page"] = p.Numero, ["lignes"] = p.Lignes.Count },
                    Permissions.CaisseVendre, MotifsCarnet.TiersPayant, ct);
                return Results.Ok(new PageDto<SuiviDroitChifaDto>(p.Lignes.Select(l => new SuiviDroitChifaDto(l.PatientId, l.Nom, l.NumAssure,
                    RangAssure.Extraire(l.NumAssure), l.Organisme, l.DateFinDroit, DroitsChifa.Expires(l.DateFinDroit, horloge.Aujourdhui) ? "expires" : "bientot",
                    l.DerniereVente)).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.CaisseVendre);

        // Historique des achats d'un patient (2026-12-06, script 219) : droit « patients.historique », revérifié par le cas d'usage ; ventes
        // validées du patient (et de ses proches avec famille=true), paginées, filtrées par période ; produits sous registre réservés au
        // droit « psychotropes.registre » ; chaque consultation est journalisée. Donnée de santé : réponses jamais gardées en cache.
        api.MapGet("/patients/{id:long}/historique", async (long id, bool? famille, DateOnly? du, DateOnly? au, int? page, int? taille,
                ConsulterHistoriquePatient consulter, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                var h = await consulter.ExecuterAsync(id, famille == true, du, au, Pharma.Application.Commun.DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(new HistoriquePatientDto(new PageDto<VenteHistoriqueDto>(h.Ventes.Lignes.Select(v => new VenteHistoriqueDto(
                        v.VenteId, v.Numero, v.Date, v.Type, v.BeneficiaireId, v.Beneficiaire, v.AchetePar, v.PourAutre, v.Medecin, v.DatePrescription,
                        v.NumeroOrdonnance, v.OrdonnanceScannee,
                        v.Produits.Select(p => new ProduitHistoriqueDto(p.Nom, p.Quantite, p.QuantiteRendue, p.SousRegistre)).ToList(), v.ProduitsMasques)).ToList(),
                    h.Ventes.Total, h.Ventes.Numero, h.Ventes.Taille), h.Patient, h.Proches, h.RegistreMasque));
            })
           .ExigerPermission(Permissions.PatientsHistorique)
           .GererErreursMetier();

        api.MapGet("/patients/{id:long}/historique/{venteId:long}/ordonnance", async (long id, long venteId, ConsulterHistoriquePatient consulter,
                ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                var (contenu, type) = await consulter.OuvrirOrdonnanceAsync(id, venteId, user.UtilisateurId(), ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(new OrdonnanceVenteDto(type, Convert.ToBase64String(contenu)));
            })
           .ExigerPermission(Permissions.PatientsHistorique)
           .GererErreursMetier();

        // Patients › « Fichier des patients » (2026-11-18) : liste paginée et filtrée par le serveur (la recherche rapide GET /patients?q= reste
        // inchangée). organisme : id ou « aucun » ; droits : expires_ou_bientot, expires, bientot ; dette : selon le droit qui la montre déjà
        api.MapGet("/patients/fichier", async (string? texte, string? organisme, bool? chronique, bool? credit, string? droits, bool? sms,
                int? page, int? taille, ListerFichierPatients lister, TraceConsultation trace, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await lister.ExecuterAsync(new SaisieFiltreFichierPatients(texte, organisme, chronique, credit, droits, sms),
                    user.UtilisateurId(), Pharma.Application.Commun.DemandePage.Lire(page, taille), ct);
                // Carnet (loi 25-11, E2) : une trace par page lue ; filtres fermés seulement, jamais le texte tapé (seulement « texte saisi ») ;
                // la recherche se relance à chaque frappe : ni le texte ni le nombre de lignes n'entrent dans la clé anti-doublon (une trace par minute)
                await trace.NoterAsync(user.UtilisateurId(), ActionsCarnet.FichierConsulte, "patient", null, new Dictionary<string, object?>
                    { ["texte_saisi"] = !string.IsNullOrWhiteSpace(texte), ["organisme"] = organisme, ["chronique"] = chronique, ["credit"] = credit,
                      ["droits"] = droits, ["sms"] = sms, ["page"] = p.Numero }, Permissions.CaisseVendre, MotifsCarnet.GestionPatients, ct);
                return Results.Ok(new PageDto<PatientFichierDto>(p.Lignes.Select(l => new PatientFichierDto(l.Id, l.Nom, l.Prenom, l.Telephone,
                    l.NumAssure, l.Organisme, l.DateFinDroit, l.EtatDroits, l.Chronique, l.ConsentementSms, l.SoldeCredit)).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.CaisseVendre);

        // sansWilaya : filtre « wilaya à renseigner » de l'écran des médecins (2026-11-16)
        // Carnet (script 253, E5) : une trace par recherche, une fois par minute au plus ; jamais le texte tapé (seulement « texte saisi »)
        api.MapGet("/medecins", async (string? q, bool? sansWilaya, RechercherMedecins rechercher, TraceConsultation trace, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                var liste = sansWilaya == true ? await rechercher.SansWilayaAsync(q, ct) : await rechercher.ExecuterAsync(q, ct);
                await trace.NoterAsync(user.UtilisateurId(), ActionsCarnet.MedecinsConsultes, "medecin", null, new Dictionary<string, object?>
                    { ["texte_saisi"] = !string.IsNullOrWhiteSpace(q), ["sans_wilaya"] = sansWilaya == true }, null, MotifsCarnet.GestionPatients, ct);
                return Results.Ok(liste.Select(m => new MedecinDto(m.Id, m.Nom, m.Specialite, m.Telephone, m.Adresse, m.Email, m.NumeroOrdre, m.CodeCnas, m.Wilaya)));
            })
           .ExigerPermission(DroitsRechercheMedecins);

        // Fiche d'un médecin par son identifiant (même droit que la recherche) : relue avant une correction ciblée (wilaya de la caisse)
        api.MapGet("/medecins/{id:long}", async (long id, RechercherMedecins rechercher, TraceConsultation trace, ClaimsPrincipal user, CancellationToken ct) =>
            {
                if (await rechercher.LireAsync(id, ct) is not { } m) return Results.NotFound();
                await trace.NoterAsync(user.UtilisateurId(), ActionsCarnet.MedecinsConsultes, "medecin", id, new Dictionary<string, object?>(), null,
                    MotifsCarnet.GestionPatients, ct);
                return Results.Ok(new MedecinDto(m.Id, m.Nom, m.Specialite, m.Telephone, m.Adresse, m.Email, m.NumeroOrdre, m.CodeCnas, m.Wilaya));
            })
           .ExigerPermission(DroitsRechercheMedecins);

        // Référentiel des wilayas (liste bornée : fiche médecin, zone de l'officine)
        api.MapGet("/wilayas", async (Pharma.Application.Psychotropes.IZonePsychotropesDepot zone, CancellationToken ct) =>
                Results.Ok((await zone.WilayasAsync(ct)).Select(w => new WilayaDto(w.Code, w.Nom)).ToList()))
           // Référentiel public (code et nom) : tout employé connecté, pour afficher partout la wilaya avec son nom (décision du 2026-12-04)
           .ExigerConnexion();

        api.MapPost("/medecins", async (NouveauMedecinDto req, CreerMedecin creer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await creer.ExecuterAsync(VersSaisie(req), user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.CaisseVendre);

        api.MapPut("/medecins/{id:long}", async (long id, NouveauMedecinDto req, ModifierMedecin modifier, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await modifier.ExecuterAsync(id, VersSaisie(req), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CaisseVendre);

        api.MapGet("/organismes", async (ListerOrganismes lister, CancellationToken ct) =>
                Results.Ok((await lister.ExecuterAsync(ct)).Select(o => new OrganismeDto(o.Id, o.Code, o.Nom, o.DelaiPaiementJours))))
           .ExigerPermission(Permissions.CaisseVendre);
    }

    /// <summary>
    /// « Droit de l'écran » (décision du titulaire, 2026-11-18) : un patient se cherche avec le droit de vendre ou depuis Factures ;
    /// un médecin, aussi depuis le registre des psychotropes (prescripteur).
    /// </summary>
    private static readonly string[] DroitsRecherche = [.. RechercherPatients.DroitsRecherche];
    private static readonly string[] DroitsRechercheMedecins = [.. RechercherPatients.DroitsRechercheMedecins];

    private static Pharma.Application.Patients.SaisieMedecin VersSaisie(NouveauMedecinDto d) =>
        new(d.Nom, d.Specialite, d.Telephone, d.Adresse, d.Email, d.NumeroOrdre, d.CodeCnas, d.Wilaya);
}
