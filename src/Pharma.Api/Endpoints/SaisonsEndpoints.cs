using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Achats;
using Pharma.Application.Offre;
using Pharma.Domain.Achats;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Commandes saisonnières (script 191) sous /api/achats/saisons. Lecture : droit « stock.consulter » ou « achats.commander » ; réglage des saisons,
/// des dates et des coefficients : droit « admin.parametres ». Les suggestions elles-mêmes (colonne « Saison ») sont servies par /api/achats/suggestions.
/// </summary>
internal static class SaisonsEndpoints
{
    private static readonly string[] Lecture = [Permissions.StockConsulter, Permissions.AchatsCommander];

    public static void MapSaisons(this RouteGroupBuilder achats)
    {
        // Pack C « Achats » (offre-et-options.md) : réglages refusés sans le pack, lectures ouvertes (revue)
        var saisons = achats.MapGroup("/saisons").ExigerPack(PacksOffre.Achats);

        // Réglages : paramètres généraux, saisons avec leurs prochaines occurrences (dates calculées et corrigées)
        saisons.MapGet("", async (ConsulterReglagesSaisons consulter, CancellationToken ct) => Results.Ok(VersDto(await consulter.ExecuterAsync(ct))))
           .ExigerPermission(Lecture);

        saisons.MapPut("/parametres", async (ParametresSaisonsDto d, EnregistrerParametresSaisons enregistrer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await enregistrer.ExecuterAsync(new ParametresSaisons(d.CoefficientMin, d.CoefficientMax, d.AvanceDefautJours, d.RuptureFenetreJours,
                    d.RupturePlafondJours, d.AnneesHistorique, d.VentesMinReference, d.HorizonJours), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.AdminParametres);

        // Saisons actives qui approchent, avec des produits à renforcer maintenant (alerte de la barre d'état)
        saisons.MapGet("/alertes", async (LireAlertesSaisons lire, CancellationToken ct) =>
                Results.Ok((await lire.ExecuterAsync(ct)).Select(VersDto).ToList()))
           .ExigerPermission(Lecture);

        saisons.MapPut("/{code}", async (string code, SaisonRequete r, EnregistrerSaison enregistrer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await enregistrer.ExecuterAsync(new DefinitionSaison(code, r.Libelle ?? "", null, r.Actif, r.TypeDates ?? "", r.DebutMois, r.DebutJour, r.FinMois, r.FinJour,
                    r.Evenement, r.DecalageJours, r.DureeJours, r.AvanceJours), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.AdminParametres);

        // Jour annoncé d'un événement mobile (annonce officielle) à la place du jour calculé
        saisons.MapPut("/{code}/correction", async (string code, CorrectionSaisonRequete r, CorrigerEvenementSaison corriger, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await corriger.CorrigerAsync(code, r.AnneeHegirienne, r.JourEvenement, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.AdminParametres);

        saisons.MapDelete("/{code}/correction/{annee:int}", async (string code, int annee, CorrigerEvenementSaison corriger, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await corriger.RetirerAsync(code, annee, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.AdminParametres);

        // Coefficients par famille de produits (catégories et classes suivies) pour une saison
        saisons.MapGet("/{code}/familles", async (string code, CoefficientsFamilleSaison familles, CancellationToken ct) =>
                Results.Ok((await familles.LireAsync(code, ct)).Select(f => new FamilleCoefficientDto(f.Type, f.Code, f.Libelle, f.Produits, f.Coefficient)).ToList()))
           .ExigerPermission(Lecture);

        saisons.MapPut("/{code}/familles", async (string code, List<CoefficientFamilleRequete> r, CoefficientsFamilleSaison familles, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await familles.EnregistrerAsync(code, r.Select(c => new CoefficientFamille(code, c.Type ?? "", c.Code ?? "", c.Coefficient)).ToList(), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.AdminParametres);

        // Produits à renforcer d'une saison, avec l'explication du calcul (liste vers laquelle mène l'alerte)
        saisons.MapGet("/{code}/produits", async (string code, ListerProduitsSaison lister, CancellationToken ct) =>
                Results.Ok((await lister.ExecuterAsync(code, ct)).Select(p => new ProduitSaisonnierDto(p.ProduitId, p.Produit, p.Stock, p.EnCours, p.Coefficient,
                    p.SourceCoefficient, p.Quantite, p.AvanceJours, p.DebutPreparation, p.PreparationCommencee, p.Explication)).ToList()))
           .ExigerPermission(Permissions.AchatsCommander);
    }

    internal static SaisonSuivieDto VersDto(SaisonSuivie s) =>
        new(s.Code, s.Libelle, s.Debut, s.Fin, s.Corrigee, s.Delai, s.ARenforcer, s.ARenforcerPlusTard, s.SansCoefficient, s.Alerte, s.TropRecents);

    private static ReglagesSaisonsDto VersDto(ReglagesSaisons r) =>
        new(new ParametresSaisonsDto(r.Parametres.CoefficientMin, r.Parametres.CoefficientMax, r.Parametres.AvanceDefautJours, r.Parametres.RuptureFenetreJours,
                r.Parametres.RupturePlafondJours, r.Parametres.AnneesHistorique, r.Parametres.VentesMinReference, r.Parametres.HorizonJours),
            r.Saisons.Select(x => new SaisonDto(x.Saison.Code, x.Saison.Libelle, x.Saison.Description, x.Saison.Actif, x.Saison.TypeDates, x.Saison.DebutMois,
                x.Saison.DebutJour, x.Saison.FinMois, x.Saison.FinJour, x.Saison.Evenement,
                x.Saison.Evenement is null ? null : CalendrierSaisons.LibelleEvenement(x.Saison.Evenement), x.Saison.DecalageJours, x.Saison.DureeJours,
                x.Saison.AvanceJours, x.Coefficients,
                x.Prochaines.Select(f => new OccurrenceSaisonDto(f.Occurrence, f.Debut, f.Fin, f.Corrigee, f.EvenementCalcule)).ToList())).ToList(),
            CalendrierSaisons.Evenements.Select(e => new CodeLibelleDto(e, CalendrierSaisons.LibelleEvenement(e))).ToList());
}
