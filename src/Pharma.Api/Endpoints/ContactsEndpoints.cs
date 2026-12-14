using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.Contacts;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>Fiche contact d'un tiers (patient, grossiste, organisme, client, employé), ouverte depuis toute ligne qui le concerne.</summary>
internal static class ContactsEndpoints
{
    public static void MapContacts(this RouteGroupBuilder api)
    {
        // Connexion exigée ; le droit propre à chaque type de tiers est vérifié par ConsulterContact
        api.MapGet("/contacts/{type}/{id:long}", async (string type, long id, ConsulterContact consulter, TraceConsultation trace, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                var f = await consulter.ExecuterAsync(type, id, user.UtilisateurId(), ct);
                // Carnet (loi 25-11, E2) : la fiche contact d'un patient (ouverte depuis toute ligne qui le nomme) est une ouverture de sa fiche
                if (f.Type == "patient")
                    await trace.NoterAsync(user.UtilisateurId(), ActionsCarnet.FicheOuverte, "patient", f.Id,
                        new Dictionary<string, object?> { ["contexte"] = "contact" }, null, MotifsCarnet.Motif("contact"), ct);
                return Results.Ok(new FicheContactDto(f.Type, f.Id, f.Nom, f.Precision, f.Actif,
                    f.Coordonnees.Select(i => new InfoContactDto(i.Libelle, i.Valeur, i.Genre)).ToList(),
                    f.Situation.Select(i => new InfoContactDto(i.Libelle, i.Valeur, i.Genre)).ToList(), f.CoordonneesMasquees,
                    f.Saisie is { } s ? new CoordonneesContactDto(s.Telephone, s.Email, s.Adresse, s.DelaiPaiementJours) : null, f.Modifiable));
            })
           .ExigerConnexion();

        // Téléphone, e-mail, adresse d'un patient, d'un grossiste ou d'une entreprise ; le droit est vérifié par ModifierCoordonneesContact
        api.MapPut("/contacts/{type}/{id:long}/coordonnees", async (string type, long id, CoordonneesContactDto req, ModifierCoordonneesContact modifier,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                await modifier.ExecuterAsync(type, id, req.Telephone, req.Email, req.Adresse, user.UtilisateurId(), ct, req.DelaiPaiementJours);
                return Results.NoContent();
            })
           .ExigerConnexion();
    }
}
