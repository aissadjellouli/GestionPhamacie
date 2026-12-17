using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Offre;
using Pharma.Application.Commun;
using Pharma.Application.Personnel;
using Pharma.Domain.Personnel;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>Paie et avances du personnel (script 262) : membres, avances, salaires versés, plafond, reçu et état mensuel (titulaire seul).</summary>
internal static class PersonnelEndpoints
{
    public static void MapPersonnel(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/personnel").ExigerTitulaire().ExigerPack(PacksOffre.Finances);

        g.MapGet("", async (DateOnly? mois, bool? inactifs, ConsulterPersonnel c, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var u = user.UtilisateurId();
                var membres = await c.MembresAsync(u, mois, inactifs ?? false, ct);
                var leMois = c.Mois(mois);
                return Results.Ok(new PersonnelDto(leMois, membres.Select(VersDto).ToList(), await c.PlafondPourcentageAsync(u, ct),
                    (await c.ComptesAsync(u, ct)).Select(x => new CompteSourceDto(x.Id, x.Nom, x.Solde)).ToList(),
                    (await c.ComptesSansFicheAsync(u, ct)).Select(x => new CompteSansFicheDto(x.UtilisateurId, x.Nom, x.Identifiant, x.Role)).ToList(),
                    c.Mois(null)));
            });

        g.MapGet("/{id:long}", async (long id, DateOnly? mois, ConsulterPersonnel c, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var f = await c.FicheAsync(user.UtilisateurId(), id, mois, ct);
                return Results.Ok(new FichePersonnelDto(VersDto(f.Membre),
                    f.Avances.Select(a => new AvancePersonnelDto(a.Id, a.Date, a.Montant, a.Source, a.Origine, a.Note, a.Employe, a.AnnuleeLe, a.MotifAnnulation)).ToList(),
                    f.Versements.Select(v => new VersementPersonnelDto(v.Id, v.Mois, v.Date, v.Salaire, v.Retenue, v.Verse, v.Report, v.Source, v.Origine, v.Note,
                        v.Employe, v.AnnuleeLe, v.MotifAnnulation)).ToList()));
            });

        g.MapPost("", async (MembrePersonnelRequete r, EnregistrerMembrePersonnel e, ClaimsPrincipal user, CancellationToken ct) =>
            Results.Ok(new IdentifiantDto(await e.ExecuterAsync(null, r.Nom, r.Fonction, r.UtilisateurId, r.SalaireNet, r.PlafondAvance, r.DateEntree, r.Actif,
                user.UtilisateurId(), ct))));

        g.MapPut("/{id:long}", async (long id, MembrePersonnelRequete r, EnregistrerMembrePersonnel e, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await e.ExecuterAsync(id, r.Nom, r.Fonction, r.UtilisateurId, r.SalaireNet, r.PlafondAvance, r.DateEntree, r.Actif, user.UtilisateurId(), ct);
                return Results.NoContent();
            });

        g.MapPut("/plafond", async (PlafondPersonnelRequete r, ModifierPlafondPersonnel m, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await m.ExecuterAsync(r.Pourcentage, user.UtilisateurId(), ct);
                return Results.NoContent();
            });

        g.MapPost("/{id:long}/avances", async (long id, AvancePersonnelRequete r, AvancerPersonnel a, ClaimsPrincipal user, HttpRequest requete,
                CancellationToken ct) =>
            Results.Ok(new IdentifiantDto(await a.ExecuterAsync(id, r.Montant, r.Source, r.CompteId, r.Note, user.UtilisateurId(), requete.Poste(), ct))));

        g.MapGet("/{id:long}/versement/apercu", async (long id, decimal? salaire, VerserSalairePersonnel v, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var c = await v.ApercuAsync(id, salaire, user.UtilisateurId(), ct);
                return Results.Ok(new ApercuVersementDto(c.Salaire, c.Retenue, c.Verse, c.Report));
            });

        g.MapPost("/{id:long}/versements", async (long id, VersementPersonnelRequete r, VerserSalairePersonnel v, ClaimsPrincipal user, HttpRequest requete,
                CancellationToken ct) =>
            Results.Ok(new IdentifiantDto((await v.ExecuterAsync(id, r.Mois, r.Salaire, r.Source, r.CompteId, r.Note, user.UtilisateurId(), requete.Poste(), ct)).Id)));

        g.MapPost("/avances/{id:long}/annulation", async (long id, AnnulationPersonnelRequete r, AnnulerPersonnel a, ClaimsPrincipal user, HttpRequest requete,
                CancellationToken ct) =>
            {
                await a.AvanceAsync(id, r.Motif, user.UtilisateurId(), requete.Poste(), ct);
                return Results.NoContent();
            });

        g.MapPost("/versements/{id:long}/annulation", async (long id, AnnulationPersonnelRequete r, AnnulerPersonnel a, ClaimsPrincipal user,
                HttpRequest requete, CancellationToken ct) =>
            {
                await a.VersementAsync(id, r.Motif, user.UtilisateurId(), requete.Poste(), ct);
                return Results.NoContent();
            });

        g.MapGet("/avances/{id:long}/recu.pdf", async (long id, ConsulterPersonnel c, ClaimsPrincipal user, CancellationToken ct) =>
            Results.File(await c.RecuAvancePdfAsync(user.UtilisateurId(), id, ct), "application/pdf", $"recu_avance_AV-{id:D6}.pdf"));

        g.MapGet("/etat.pdf", async (DateOnly? mois, ConsulterPersonnel c, ClaimsPrincipal user, CancellationToken ct) =>
            Results.File(await c.EtatMensuelPdfAsync(user.UtilisateurId(), mois, ct), "application/pdf",
                $"etat_salaires_{c.Mois(mois):yyyy_MM}.pdf"));

        // Services ponctuels (script 263) : ménage, livraison… payés à une personne non salariée
        g.MapGet("/services", async (DateOnly? du, DateOnly? au, int? page, int? taille, ConsulterServicesPonctuels c, ConsulterPersonnel personnel, ClaimsPrincipal user,
            CancellationToken ct) =>
            {
                var u = user.UtilisateurId();
                var p = await c.ListerAsync(u, du, au, DemandePage.Lire(page, taille), ct);
                return Results.Ok(new ServicesPonctuelsDto(
                    new PageDto<PaiementServiceDto>(p.Lignes.Select(VersDto).ToList(), p.Total, p.Numero, p.Taille),
                    RegleServicePonctuel.Services.Select(x => new ServiceProposeDto(x.Code, x.Libelle)).ToList(),
                    await c.BeneficiairesAsync(u, ct),
                    (await personnel.ComptesAsync(u, ct)).Select(x => new CompteSourceDto(x.Id, x.Nom, x.Solde)).ToList()));
            });

        g.MapPost("/services", async (PaiementServiceRequete r, PayerServicePonctuel payer, ClaimsPrincipal user, HttpRequest requete, CancellationToken ct) =>
            Results.Ok(new IdentifiantDto(await payer.ExecuterAsync(r.Beneficiaire, r.Service, r.Precision, r.Montant, r.Source, r.CompteId, r.Note,
                user.UtilisateurId(), requete.Poste(), ct))));

        g.MapPost("/services/{id:long}/annulation", async (long id, AnnulationPersonnelRequete r, AnnulerServicePonctuel a, ClaimsPrincipal user,
            HttpRequest requete, CancellationToken ct) =>
            {
                await a.ExecuterAsync(id, r.Motif, user.UtilisateurId(), requete.Poste(), ct);
                return Results.NoContent();
            });

        g.MapGet("/services/{id:long}/recu.pdf", async (long id, ConsulterServicesPonctuels c, ClaimsPrincipal user, CancellationToken ct) =>
            Results.File(await c.RecuPdfAsync(user.UtilisateurId(), id, ct), "application/pdf", $"recu_service_SP-{id:D6}.pdf"));
    }

    private static PaiementServiceDto VersDto(PaiementService p) => new(p.Id, p.Date, p.Beneficiaire, p.Service, RegleServicePonctuel.Libelle(p.Service),
        p.Precision, p.Montant, p.Source, p.Origine, p.Note, p.Employe, p.AnnuleeLe, p.MotifAnnulation);

    private static MembrePersonnelDto VersDto(MembrePersonnel m) => new(m.Id, m.Nom, m.Fonction, m.UtilisateurId, m.Compte, m.SalaireNet, m.PlafondAvance,
        m.DateEntree, m.Actif, m.AvancesDuMois, m.AvancesNonRetenues, m.PlafondDuMois, m.MoisVerse);
}
