using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.Gardes;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Pharmacies de garde sur le poste (lot RSG, script central 063). Lecture seule : le tableau est établi au serveur central (responsable de
/// zone ou liste officielle contrôlée par l'éditeur) et confirmé par chaque officine ; le poste le relit et le garde en mémoire. Informations
/// publiques seulement (nom, adresse, téléphone, horaires) : tout employé connecté les voit, aucun pack n'est exigé (ouvert à toute officine
/// inscrite au central, décision Q14). Central injoignable ou synchronisation non activée : 200 avec Disponible faux, jamais une erreur.
/// </summary>
internal static class GardesEndpoints
{
    public static void MapGardes(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/gardes");

        // Écran du poste : lecture du jour en mémoire, sinon lecture au central ; « actualiser » force une lecture au central
        g.MapGet("", async (bool? actualiser, ConsulterGardes c, IHorloge horloge, CancellationToken ct) =>
                Results.Ok(VersDto(await c.ExecuterAsync(actualiser == true, ct), horloge)))
           .ExigerConnexion();

        // Ticket de caisse, afficheur client, barre d'état : mémoire seulement, jamais d'attente du central
        g.MapGet("/jour", (ConsulterGardes c, IHorloge horloge) => Results.Ok(VersDto(c.DeLaMemoire(), horloge)))
           .ExigerConnexion();
    }

    private static GardesPosteDto VersDto(ResultatGardes r, IHorloge horloge)
    {
        static DateTimeOffset Date(DateTime utc) => new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        DateTimeOffset? le = r.ReponduLeUtc is { } l ? Date(l) : null;
        if (r.Etat is not { } e) return new GardesPosteDto(false, r.Indisponible, le, false, [], [], null);
        var maintenant = horloge.MaintenantUtc;
        var rappel = RappelPoste.Prochaine(e, horloge.Aujourdhui, maintenant);
        return new GardesPosteDto(true, null, le, r.DeLaMemoire,
            e.Jour.Where(x => x.FinUtc > maintenant).OrderBy(x => x.DebutUtc)
                .Select(x => new GardeJourDto(x.Nom, x.Adresse, x.Telephone, x.Type, x.ZoneNiveau, Date(x.DebutUtc), Date(x.FinUtc), x.Moi)).ToList(),
            e.Mes.Where(x => x.FinUtc > maintenant).OrderBy(x => x.DebutUtc)
                .Select(x => new GardeMienneDto(x.Type, x.ZoneNiveau, Date(x.DebutUtc), Date(x.FinUtc), x.Confirmee)).ToList(),
            rappel is { } p ? new RappelGardeDto(p.Garde.Type, Date(p.Garde.DebutUtc), Date(p.Garde.FinUtc), p.Aujourdhui, p.Garde.Confirmee) : null);
    }
}
