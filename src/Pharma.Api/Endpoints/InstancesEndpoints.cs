using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Vente en instance d'ordonnance (script 229, décisions du titulaire du 2026-12-09) : prise à la Caisse, liste des instances, bon imprimé,
/// suites (prolongation, médicament rendu, perte, annulation) et réglages. Lecture : droit de vendre (instances visibles depuis tous les
/// postes). Écritures : droits revérifiés par les cas d'usage (droit d'instance, ou code d'un ayant droit ; titulaire pour les suites du délai).
/// </summary>
internal static class InstancesEndpoints
{
    public static void MapInstances(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/caisse/instances");

        g.MapGet("", async (string? etat, long? patient, string? texte, string? produit, DateOnly? du, DateOnly? au, int? page, int? taille,
                ConsulterInstances consulter, IHorloge horloge, CancellationToken ct) =>
            {
                var p = await consulter.ListerAsync(new FiltreInstances(etat, patient, texte, produit, du, au), DemandePage.Lire(page, taille), ct);
                var jour = horloge.Aujourdhui;
                return Results.Ok(new PageInstancesDto(
                    new PageDto<InstanceDto>(p.Instances.Lignes.Select(i => Dto(i, jour)).ToList(), p.Instances.Total, p.Instances.Numero, p.Instances.Taille),
                    p.EncoursFiltre, p.EncoursTotal, p.Ouvertes, p.Echues));
            })
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapGet("/{id:long}", async (long id, ConsulterInstances consulter, IHorloge horloge, CancellationToken ct) =>
                await consulter.InstanceAsync(id, ct) is { } i ? Results.Ok(Dto(i, horloge.Aujourdhui)) : Results.NotFound(new ErreurDto("Instance introuvable.")))
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapGet("/patient/{patientId:long}", async (long patientId, ConsulterInstances consulter, IHorloge horloge, CancellationToken ct) =>
            {
                var s = await consulter.PatientAsync(patientId, ct);
                return Results.Ok(new SituationInstancesPatientDto(s.Ouvertes, s.Encours, s.Instances.Select(i => Dto(i, horloge.Aujourdhui)).ToList()));
            })
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapGet("/{id:long}/bon.pdf", async (long id, ImprimerBonInstance imprimer, CancellationToken ct) =>
                await imprimer.ExecuterAsync(id, ct) is { } f
                    ? Results.File(f.Pdf, "application/pdf", f.NomFichier)
                    : Results.NotFound(new ErreurDto("Instance introuvable.")))
           .ExigerPermission(Permissions.CaisseVendre);

        // Prise : le droit d'instance est vérifié par le cas d'usage (code d'un ayant droit possible)
        g.MapPost("", async (PriseInstanceRequete req, PrendreEnInstance prendre, ClaimsPrincipal user, HttpRequest requete, CancellationToken ct) =>
            {
                var e = await prendre.ExecuterAsync(new SaisiePriseInstance(req.PatientId,
                    (req.Lignes ?? []).Select(l => new LignePriseInstance(l.ProduitId, l.LotId, l.Quantite, l.Boites, l.RaisonLot)).ToList(),
                    req.DelaiJours, req.InstanceId, req.Nouvelle, req.Commentaire, req.RepriseAttenteId, requete.Poste()), user.UtilisateurId(), ct);
                return Results.Ok(new PriseInstanceDto(e.InstanceId, e.Numero, e.Nouvelle, e.Valeur, e.DateLimite));
            })
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapPut("/{id:long}/prolongation", async (long id, ProlongationInstanceRequete req, SuivreInstance suivre, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new { DateLimite = await suivre.ProlongerAsync(id, req.Jours, user.UtilisateurId(), ct) }))
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapPut("/{id:long}/rendu", async (long id, RenduInstanceRequete req, SuivreInstance suivre, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await suivre.RendreAsync(id, req.LignesIntactes ?? [], req.Motif, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapPut("/{id:long}/perte", async (long id, MotifInstanceRequete req, SuivreInstance suivre, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await suivre.ClasserEnPerteAsync(id, req.Motif, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapPut("/{id:long}/annulation", async (long id, MotifInstanceRequete req, SuivreInstance suivre, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await suivre.AnnulerAsync(id, req.Motif, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CaisseVendre);

        g.MapGet("/reglages", async (ConsulterInstances consulter, CancellationToken ct) =>
            {
                var p = await consulter.ParametresAsync(ct);
                return Results.Ok(new ReglagesInstanceDto(p.InstancesMaxParPatient, p.MontantMaxParPatient, p.DureeMaxJours, p.TiersPayantAvantOrdonnance,
                    p.TiersPayantResteOrdonnance));
            })
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapPut("/reglages", async (ReglagesInstanceDto req, SuivreInstance suivre, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await suivre.EnregistrerReglagesAsync(new ParametresInstance(req.InstancesMaxParPatient, req.MontantMaxParPatient, req.DureeMaxJours,
                    req.TiersPayantAvantOrdonnance, req.TiersPayantResteOrdonnance), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CaisseVendre);
    }

    internal static InstanceDto Dto(Instance i, DateOnly aujourdhui) => new(i.Id, i.Numero, i.PatientId, i.Patient, i.Statut, i.DateLimite,
        RegleInstance.JoursRestants(i.DateLimite, aujourdhui), i.Prolongations, i.Valeur, i.Boites, i.CreeLe, i.EmployeId, i.Employe, i.Commentaire,
        i.MotifCloture, i.ClotureLe, i.VenteId, i.VenteNumero,
        i.Lignes.Select(l => new LigneInstanceDto(l.Id, l.ProduitId, l.Produit, l.LotId, l.NumeroLot, l.Peremption, l.Quantite, l.PrixUnitaire,
            l.PriseLe, l.Sort, l.MotifSort)).ToList());
}
