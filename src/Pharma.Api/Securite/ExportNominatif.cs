using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Pharma.Application.Commun;

namespace Pharma.Api.Securite;

/// <summary>
/// Carnet des opérations (loi 18-07 art. 41 bis 3, lot « loi 25-11 », écart E4) : tout fichier qui contient des noms de patients
/// (bordereau Chifa, relevé ou reçu de crédit, rapport de reprise…) est inscrit au journal des actions (« export_nominatif ») quand il
/// est remis : type, identifiant de l'objet, taille, nombre de lignes d'un CSV ; jamais un nom. Le motif est déduit du type par la base.
/// </summary>
public static class ExportNominatif
{
    public static TBuilder JournaliserExportNominatif<TBuilder>(this TBuilder builder, string type) where TBuilder : IEndpointConventionBuilder
    {
        if (!ActionsCarnet.TypesExport.ContainsKey(type)) throw new ArgumentException($"Type d'export nominatif inconnu : {type}", nameof(type));
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var resultat = await next(ctx);
            var http = ctx.HttpContext;
            if (resultat is FileContentHttpResult f && long.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var utilisateurId))
            {
                var details = new Dictionary<string, object?> { ["type"] = type, ["taille_octets"] = f.FileContents.Length };
                foreach (var cle in new[] { "id", "patientId", "numero" })
                    if (http.GetRouteValue(cle) is string v) details[cle == "patientId" ? "patient" : cle] = v.Length > 40 ? v[..40] : v;
                if (f.ContentType?.StartsWith("text/csv", StringComparison.OrdinalIgnoreCase) == true)
                    details["lignes_fichier"] = f.FileContents.Span.Count((byte)'\n');
                var journal = http.RequestServices.GetRequiredService<IJournal>();
                // Super admin (rapports de reprise) : identifiant 0, aucun employé (clé étrangère vers utilisateur) ; écrit sans utilisateur
                // local avec son identifiant de super admin (revue du 2026-12-14 : l'insertion échouait, téléchargement en erreur 500)
                if (utilisateurId <= 0 || http.User.EstSuperAdmin())
                {
                    details["super_admin"] = http.User.IdentifiantSuperAdmin();
                    await journal.EcrireSansUtilisateurAsync(ActionsCarnet.ExportNominatif, null, null, details, http.RequestAborted);
                }
                else
                    await journal.EcrireAsync(utilisateurId, ActionsCarnet.ExportNominatif, null, null, details, null, http.RequestAborted);
            }
            return resultat;
        });
        return builder;
    }
}
