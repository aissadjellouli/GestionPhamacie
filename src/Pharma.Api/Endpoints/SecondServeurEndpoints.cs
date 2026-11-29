using Pharma.Application.Offre;
using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Integrite;
using Pharma.Application.SecondServeur;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>Écran « 2e serveur » (Administration, titulaire) : réplication, réglages par serveur, export de la clé de scellement.</summary>
public static class SecondServeurEndpoints
{
    public static void MapSecondServeur(this RouteGroupBuilder api)
    {
        var s = api.MapGroup("/admin/second-serveur").ExigerTitulaire().ExigerPack(PacksOffre.Continuite);

        s.MapGet("", async (ObtenirSecondServeur obtenir, CeServeur ce, IScelleurIntegrite scelleur, CancellationToken ct) =>
        {
            string? empreinte;
            try { empreinte = scelleur.EmpreinteCle; }
            catch (Exception x) when (x is InvalidOperationException or PlatformNotSupportedException) { empreinte = null; }
            var t = await obtenir.ExecuterAsync(ce.Nom, ce.VersionApi, empreinte, ct);
            var e = t.Replication;
            return Results.Ok(new SecondServeurDto(ce.Nom, ce.VersionApi, empreinte, e.EnRecovery, e.Connecte, e.Etat, e.Client, e.RetardOctets,
                e.RetardSecondes, e.SlotExiste, e.SlotActif, e.DetailsVisibles, t.Reglages.SeuilSecondes, (int)(t.Reglages.SeuilOctets / 1024 / 1024),
                t.Reglages.DerniereAlerteUtc, t.Probleme, t.Reglages.GedCopieMinutes,
                t.Serveurs.Select(v => VersDto(v, ce)).ToList()));
        });

        s.MapPut("/serveurs", async (ModifierServeurOfficineDto d, ModifierServeurOfficine modifier, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await modifier.ExecuterAsync(d.Nom, new ModificationServeur(d.DossierChifa, d.DossierMdn, d.ChifaInstalle, d.LecteurToken, d.MdnInstalle,
                d.DouchetteTestee), user.UtilisateurId(), ct);
            return Results.NoContent();
        });

        s.MapPut("/seuils", async (SeuilsReplicationDto d, ModifierSeuilsReplication modifier, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await modifier.ExecuterAsync(d.SeuilSecondes, d.SeuilMo, user.UtilisateurId(), ct);
            return Results.NoContent();
        });

        // Fréquence de la copie de la GED vers le 2e serveur (1 à 60 minutes) : lue par la tâche de copie dans la base du 2e serveur
        s.MapPut("/copie-ged", async (CopieGedDto d, ModifierCopieGed modifier, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await modifier.ExecuterAsync(d.Minutes, user.UtilisateurId(), ct);
            return Results.NoContent();
        });

        // Rapports de bascule (une ligne par promotion, ajout seul) : liste paginée et filtrée par période (?du=&au=), lecture, PDF imprimable
        s.MapGet("/rapports", async (int? page, int? taille, DateOnly? du, DateOnly? au, ConsulterRapportsBascule consulter, CancellationToken ct) =>
        {
            var p = await consulter.PageAsync(du, au, Pharma.Application.Commun.DemandePage.Lire(page, taille), ct);
            return Results.Ok(new PageDto<RapportBasculeDto>(p.Lignes.Select(VersDto).ToList(), p.Total, p.Numero, p.Taille));
        });

        s.MapGet("/rapports/{id:long}", async (long id, ConsulterRapportsBascule consulter, CancellationToken ct) =>
            await consulter.LireAsync(id, ct) is { } r ? Results.Ok(VersDto(r)) : Results.NotFound(new ErreurDto("Rapport de bascule introuvable.")));

        s.MapGet("/rapports/{id:long}/pdf", async (long id, ConsulterRapportsBascule consulter, IDocumentsRapportBascule documents,
            Pharma.Application.Administration.IPharmacie pharmacie, CancellationToken ct) =>
        {
            if (await consulter.LireAsync(id, ct) is not { } r) return Results.NotFound(new ErreurDto("Rapport de bascule introuvable."));
            return Results.File(documents.RapportBascule(r, (await pharmacie.LireAsync(ct))?.Nom), "application/pdf", $"rapport_bascule_{r.Id}.pdf");
        });

        // Export de la clé de scellement : fichier chiffré par le mot de passe du titulaire (jamais la clé en clair)
        s.MapPost("/cle/exporter", async (ExportCleDto d, ExporterCleScellement exporter, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var f = await exporter.ExecuterAsync(d.MotDePasse, d.Confirmation, user.UtilisateurId(), ct, d.MotDePasseTitulaire);
            return Results.Ok(new FichierCleDto(f.NomFichier, Convert.ToBase64String(f.Contenu), f.Empreinte));
        });
    }

    private static RapportBasculeDto VersDto(RapportDeBascule r) => new(
        r.Id, r.Cas, RapportBasculeTexte.CasLibelle(r.Cas), r.PanneLeUtc, r.PromuLeUtc, r.TimelineAvant, r.TimelineApres, r.PostesConnus, r.PostesSignalants,
        r.SignalementsAuthentifies, r.DerniereDonneeRecueUtc, r.EcartSecondes, RapportBasculeTexte.Ecart(r), r.DerniereVenteNumero, r.DerniereVenteLeUtc,
        r.Sauts.Select(x => new SautRapportBasculeDto(x.Compteur,
            RapportBasculeTexte.CompteurLibelle(x.Compteur) + (x.Compteur is "facture" or "avoir" && x.Detail is { } a ? $" {a}" : ""),
            RapportBasculeTexte.Numero(x.Compteur, x.Detail, x.Du), RapportBasculeTexte.Numero(x.Compteur, x.Detail, x.Au))).ToList(),
        r.AFaire);

    // Ce serveur : dossiers vérifiés en direct (l'autre serveur : relevé du script de vérification)
    private static ServeurOfficineDto VersDto(ServeurOfficine v, CeServeur ce)
    {
        var lui = v.Nom == ce.Nom;
        return new ServeurOfficineDto(v.Nom, v.Role, v.DossierChifa, v.DossierMdn, v.ChifaInstalle, v.LecteurToken, v.MdnInstalle, v.DouchetteTestee,
            v.VersionApi, v.ClePresente, v.EmpreinteCle, v.Imprimantes,
            lui ? Joignable(ce.DossierChifa) : v.DossierChifaJoignable, lui ? Joignable(ce.DossierMdn) : v.DossierMdnJoignable, v.ReleveLe);
    }

    internal static bool? Joignable(string? dossier)
    {
        if (string.IsNullOrWhiteSpace(dossier)) return null;
        try { return Directory.Exists(dossier); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
