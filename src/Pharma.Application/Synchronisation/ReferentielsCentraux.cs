using Pharma.Application.Commun;
using Pharma.Domain.Commun;

namespace Pharma.Application.Synchronisation;

// ---- Référentiels proposés par le serveur central, lot RS3d (besoin du titulaire du 2026-11-29, décisions R1 à R5) ----
// Première version : référentiels géographiques (région, wilaya, daïra, commune). L'officine envoie une fois par jour l'empreinte de
// chaque ligne (script local 183, données publiques) ; le central calcule les écarts avec sa référence (script central 051) et le
// titulaire peut proposer, depuis ses écrans du central, un ordre « referentiel » ; il est TOUJOURS confirmé par le titulaire sur le poste
// (R3), avec l'aperçu des changements : ajouts et corrections seulement, retrait d'une ligne seulement si elle n'est utilisée nulle part (R2).

/// <summary>Changements d'un référentiel : libellés ajoutés, corrigés, retirés, et lignes en trop gardées car utilisées.</summary>
public sealed record ChangementReferentiel(string Referentiel, IReadOnlyList<string> Ajouts, IReadOnlyList<string> Corrections,
    IReadOnlyList<string> Retraits, IReadOnlyList<string> Gardees);

public sealed record ChangementsReferentiels(IReadOnlyList<ChangementReferentiel> Referentiels)
{
    private static string Liste(IReadOnlyList<string> n) => n.Count == 0 ? "" : $" ({string.Join(", ", n.Take(5))}{(n.Count > 5 ? ", …" : "")})";

    public static string Nom(string referentiel) => referentiel switch
    {
        "region" => "Régions", "wilaya" => "Wilayas", "daira" => "Daïras", "commune" => "Communes", _ => referentiel
    };

    public bool Vide => Referentiels.All(r => r.Ajouts.Count + r.Corrections.Count + r.Retraits.Count == 0);

    public string Texte()
    {
        var parties = Referentiels.Where(r => r.Ajouts.Count + r.Corrections.Count + r.Retraits.Count + r.Gardees.Count > 0)
            .Select(r => $"{Nom(r.Referentiel)} : " + string.Join(", ", new[]
            {
                r.Ajouts.Count > 0 ? $"{r.Ajouts.Count} ajout(s){Liste(r.Ajouts)}" : null,
                r.Corrections.Count > 0 ? $"{r.Corrections.Count} correction(s){Liste(r.Corrections)}" : null,
                r.Retraits.Count > 0 ? $"{r.Retraits.Count} retrait(s){Liste(r.Retraits)}" : null,
                r.Gardees.Count > 0 ? $"{r.Gardees.Count} en trop gardée(s) car utilisée(s){Liste(r.Gardees)}" : null
            }.Where(x => x is not null)))
            .ToList();
        return parties.Count == 0 ? "Rien ne change : déjà à jour." : string.Join(" ; ", parties) + ".";
    }
}

/// <summary>Référentiels de l'officine (script local 183).</summary>
public interface IReferentielsLocaux
{
    /// <summary>Empreintes des référentiels géographiques (JSON, format empreintes-v1) ; données publiques seulement.</summary>
    Task<string> EmpreintesAsync(CancellationToken ct = default);
    /// <summary>
    /// Ordre « referentiel » (JSON referentiel-v1) : changements prévus ; avec <paramref name="appliquer"/>, écrits en une transaction
    /// avec le journal « referentiels_mis_a_jour » au nom de <paramref name="par"/>. Format faux : OrdreInapplicableException.
    /// </summary>
    Task<ChangementsReferentiels> AppliquerAsync(string donneesJson, bool appliquer, long? par, string auteurCentral, Guid ordre,
        CancellationToken ct = default);
}

/// <summary>Envoi des empreintes au serveur central (implémentation : client du central, même certificat que la synchronisation).</summary>
public interface IClientReferentiels
{
    /// <returns>Statut du central (ok, format, trop_tot) et nombre d'écarts recalculés.</returns>
    Task<(string Statut, int Ecarts)> EnvoyerEmpreintesAsync(string adresse, string empreintesJson, CancellationToken ct = default);
}

/// <summary>
/// Envoi quotidien des empreintes (tâche de fond) : seulement si la synchronisation est utilisable (activée, adresse, serveur activé,
/// certificat valable) et si le pack G est inclus (comme les ordres du central). Rend le statut du central, ou null si rien n'est envoyé.
/// </summary>
public sealed class EnvoyerEmpreintesReferentiels(IEnvoiSyncDepot depot, ICertificatSync certificat, IHorloge horloge, IReferentielsLocaux locaux,
    IClientReferentiels client, Offre.IPacksOffre packs)
{
    public async Task<(string Statut, int Ecarts)?> ExecuterAsync(CancellationToken ct = default)
    {
        string adresse;
        try { adresse = await Reseau.ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct); }
        catch (RegleMetierException) { return null; }
        if (!await packs.InclusAsync(Offre.PacksOffre.MultiOfficines, ct)) return null;
        return await client.EnvoyerEmpreintesAsync(adresse, await locaux.EmpreintesAsync(ct), ct);
    }
}
