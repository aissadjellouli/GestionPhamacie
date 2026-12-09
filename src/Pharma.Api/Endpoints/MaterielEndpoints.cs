using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Materiel;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Écran « Matériel et service » du poste (service matériel, lot 5, script central 108) : réservé au titulaire (route et cas d'usage), aucun pack
/// exigé (service de l'éditeur offert à toute officine inscrite). Tout est relu au serveur central avec le certificat de l'officine ; rien n'est
/// gardé au poste. Lecture : central injoignable ou synchronisation non activée = 200 avec Disponible faux. Écritures : refus clair (400).
/// </summary>
internal static class MaterielEndpoints
{
    public static void MapMateriel(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/materiel").ExigerTitulaire();

        g.MapGet("", async (ConsulterMateriel c, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var r = await c.ExecuterAsync(user.UtilisateurId(), ct);
            return Results.Ok(new EcranMaterielDto(r.Etat is not null, r.Indisponible, r.Etat is not { } e ? null : new EtatMaterielDto(
                e.Offre.Select(o => new ElementOffreMaterielDto(o.Genre, o.Id, o.Type, o.Libelle, o.Composition, o.PrixVente, o.GarantieMois)).ToList(),
                e.Parc.Select(p => new MaterielPoseDto(p.Id, p.TypeMateriel, p.Materiel, p.NumeroSerie, p.Emplacement, p.PoseLe, p.Etat, p.FinGarantie, p.Garant,
                    p.GarantNom, p.Intervention)).ToList(),
                e.Suivi.Select(s => new ElementSuiviMaterielDto(s.Genre, s.Id, s.Numero, s.Etat, s.Objet, s.Montant, s.CreeLe, s.DateCle, s.Detail)).ToList())));
        });

        g.MapGet("/{genre}/{id:long}/lignes", async (string genre, long id, LireLignesMateriel c, ClaimsPrincipal user, CancellationToken ct) =>
            Results.Ok(new LignesMaterielDto((await c.ExecuterAsync(genre, id, user.UtilisateurId(), ct))
                .Select(l => new LigneMaterielDto(l.Libelle, l.Quantite, l.PrixVente, l.Total, l.GarantieMois, l.Genre)).ToList())));

        g.MapPost("/devis", async (DemandeDevisMaterielDto d, DemanderDevisMateriel c, ClaimsPrincipal user, CancellationToken ct) =>
            Results.Ok(new ReponseMaterielDto(await c.ExecuterAsync(d.Message,
                d.Lignes?.Select(l => new LigneDemandeDevis(l.Genre, l.Id, l.Quantite)).ToList(), user.UtilisateurId(), ct))));

        g.MapPost("/pannes", async (SignalementMaterielDto d, SignalerPanneMateriel c, ClaimsPrincipal user, CancellationToken ct) =>
            Results.Ok(new ReponseMaterielDto(await c.ExecuterAsync(d.Parc, d.Nature, d.Description, d.Contact, user.UtilisateurId(), ct))));
    }
}
