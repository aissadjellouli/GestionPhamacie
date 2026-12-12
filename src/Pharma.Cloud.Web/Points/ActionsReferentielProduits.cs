using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Infrastructure.Catalogue;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Lot 6 H2-0 (script central 125, Q15) : référentiel des produits au central, ÉDITEUR seulement. L'éditeur choisit un fichier de nomenclature
/// déjà gardé au central (script 015) ; le serveur des écrans lit le classeur avec le MÊME lecteur que le poste (<see cref="LecteurXlsx"/> et
/// <see cref="Nomenclature.Lire"/>), puis envoie les lignes à la base, qui les classe avec la règle du poste (code « legere », journal de
/// sécurité). Le référentiel sert à l'envoi de demandes par une officine légère (H2-5) : produits choisis dans la liste, psychotropes refusés.
/// </summary>
public static class ActionsReferentielProduits
{
    public const string Page = "/legeres/produits";

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/legeres/produits/charger", async ([FromForm] long? fichier, [FromForm] string? code, HttpContext ctx, DepotEcrans depot,
            CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var jeton = ctx.EmpreinteJeton()!;
            var id = fichier ?? 0;
            var contenu = await depot.ReferentielFichierContenuAsync(jeton, id, ctx.RequestAborted);
            string statut;
            if (contenu is null) statut = "inconnu";
            else if (LignesJson(contenu) is not { } json) statut = "illisible";
            else statut = await depot.ReferentielProduitsChargerAsync(jeton, codes.EmpreinteAction(ActionsCode.Legere, code), id, json, ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{Page}?ok=produits_charge" : $"{Page}?fichier={id}&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");
    }

    /// <summary>Lignes de la nomenclature lues dans le classeur (toutes les feuilles reconnues, comme au poste), en JSON pour la base ;
    /// null si le fichier n'est pas un classeur lisible ou n'est pas une nomenclature (moins de 100 médicaments en vigueur, comme au poste).</summary>
    public static string? LignesJson(byte[] contenu)
    {
        IReadOnlyList<(string Nom, IReadOnlyList<IReadOnlyList<string?>> Lignes)> feuilles;
        try { feuilles = LecteurXlsx.Lire(new MemoryStream(contenu, writable: false)); }
        catch (Exception e) when (e is FormatException or InvalidDataException or System.Xml.XmlException) { return null; }
        var lues = feuilles.SelectMany(f => Nomenclature.Lire(f.Nom, f.Lignes)).ToList();
        // Même contrôle global que l'import du poste : au moins 100 médicaments en vigueur
        try { Nomenclature.Verifier(lues); }
        catch (RegleMetierException) { return null; }
        var lignes = lues.Select(l => new
        {
            situation = l.Situation switch
            {
                SituationNomenclature.Retire => "retire",
                SituationNomenclature.NonRenouvele => "non_renouvele",
                _ => "en_vigueur",
            },
            num_enregistrement = l.NumEnregistrement, code = l.Code, dci = l.Dci, marque = l.Marque, forme = l.Forme, dosage = l.Dosage,
            conditionnement = l.Conditionnement, liste = l.Liste,
        }).ToList();
        return lignes.Count == 0 ? null : JsonSerializer.Serialize(lignes);
    }

    public static string Cle(string? statut) =>
        Messages.Erreurs.ContainsKey("produits_" + statut) ? "produits_" + statut : Messages.EstStatutCode(statut) ? statut! : "produits_refuse";

    /// <summary>Libellé d'une classe du référentiel (mêmes classes que le poste).</summary>
    public static string Classe(string? classe) => classe switch
    {
        "psychotrope" => "Psychotrope",
        "stupefiant" => "Stupéfiant",
        "liste_i" => "Liste I",
        "liste_ii" => "Liste II",
        _ => "Libre",
    };

    /// <summary>Libellé d'une situation de la nomenclature.</summary>
    public static string Situation(string? situation) => situation switch
    {
        "retire" => "Retiré",
        "non_renouvele" => "Non renouvelé",
        _ => "En vigueur",
    };
}
