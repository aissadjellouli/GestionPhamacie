using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Caisse;

/// <summary>Délivrance sur une ancienne ordonnance préparée avant le calcul : produits couverts, écriture et journal.</summary>
public sealed record AnciennePreparee(IReadOnlySet<long> Couverts, AncienneOrdonnanceAEcrire? Ecriture, Func<long?, JournalAEcrire>? Journal)
{
    public static readonly AnciennePreparee Aucune = new(new HashSet<long>(), null, null);
}

public sealed partial class Encaisser
{
    public const string ActionAncienneOrdonnance = "delivrance_ancienne_ordonnance";

    /// <summary>
    /// Délivrance sur une ancienne ordonnance du patient (script 233, décisions du titulaire du 2026-12-09, A1 à A4) : ordonnance d'une vente
    /// passée validée du même patient (bénéficiaire inscrit sur l'ordonnance), dans l'âge maximal, sous le maximum de délivrances ; produits
    /// du panier présents sur cette ordonnance, de liste I ou II, jamais un psychotrope, au plus la quantité délivrée à l'origine ; toujours
    /// en vente libre ; droit « caisse.ancienne_ordonnance » ou code d'un ayant droit (à l'encaissement seulement). Mécanisme distinct du
    /// reste d'ordonnance (script 231) et de la vente en instance (script 229) : pas de nouvelle ordonnance saisie, pas de reprise
    /// d'instance, pas de reste créé dans la même vente ; un reste d'un AUTRE produit peut être délivré avec elle.
    /// </summary>
    private async Task<AnciennePreparee> PreparerAncienneOrdonnanceAsync(CommandeVente c, long utilisateurId, bool execution, CancellationToken ct)
    {
        if (c.AncienneOrdonnanceId is not { } id) return AnciennePreparee.Aucune;
        if (anciennes is null) throw new InvalidOperationException("Délivrance sur une ancienne ordonnance non configurée.");
        if (c.PatientId is not { } patientId)
            throw new RegleMetierException("Ancienne ordonnance : choisissez le patient.", "patient");
        // A4 : jamais en tiers payant (un volet Chifa ou une vente « facturée par Chifa » sont en tiers payant)
        RegleAncienneOrdonnance.VerifierVenteLibre(c.TiersPayant || !string.IsNullOrWhiteSpace(c.VoletChifa) || c.FactureeParChifa);
        if (c.Ordonnance is not null)
            throw new RegleMetierException(
                "Une nouvelle ordonnance est saisie pour cette vente : délivrez sur l’ancienne ordonnance dans une autre vente (une seule ordonnance par vente).", "ordonnance");
        if (c.RepriseInstanceId is not null)
            throw new RegleMetierException("Reprise d’une instance d’ordonnance : délivrez sur l’ancienne ordonnance dans une autre vente.", RegleAncienneOrdonnance.Champ);
        if (c.Prescrits is { Count: > 0 })
            throw new RegleMetierException("Reste d’ordonnance à garder : il porte sur l’ordonnance de la vente, pas sur une ancienne ordonnance.", "prescrit");

        var o = await anciennes.OrdonnanceAsync(id, ct)
                ?? throw new RegleMetierException("Ancienne ordonnance introuvable, ou sa vente d’origine a été annulée.", RegleAncienneOrdonnance.Champ);
        var p = await anciennes.ParametresAsync(ct);
        RegleAncienneOrdonnance.VerifierOrdonnance(o.PatientId == patientId, o.MedecinOuImage, o.DatePrescription, horloge.Aujourdhui, p, o.Delivrances);

        var auPanier = c.Lignes.Where(l => l.ProduitId is not null && l.InstanceLigneId is null)
            .GroupBy(l => l.ProduitId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantite));
        var produits = await preparation.ProduitsAsync(o.Lignes.Select(l => l.ProduitId).Distinct(), ct);
        // Un reste d'un AUTRE produit peut être délivré dans la même vente ; jamais le même produit par les deux mécanismes
        var produitsRestes = new HashSet<long>();
        if (c.RestesDelivres is { Count: > 0 } ids && restes is not null)
            foreach (var r in ids.Distinct())
                if (await restes.ResteAsync(r, ct) is { } reste) produitsRestes.Add(reste.ProduitId);

        var lignes = new List<LigneDelivranceAncienne>();
        foreach (var l in o.Lignes)
        {
            if (!auPanier.TryGetValue(l.ProduitId, out var q) || !produits.TryGetValue(l.ProduitId, out var produit)) continue;
            if (produit.EstSousRegistre)
                throw new RegleMetierException(
                    $"{produit.NomCommercial} : psychotrope ou stupéfiant, jamais délivré sur une ancienne ordonnance (une nouvelle ordonnance est exigée).", RegleAncienneOrdonnance.Champ);
            if (!produit.EstSurOrdonnance) continue;   // vendu sans ordonnance : vente habituelle, rien à couvrir
            if (l.ResteOuvert || produitsRestes.Contains(l.ProduitId))
                throw new RegleMetierException(
                    $"{produit.NomCommercial} : un reste d’ordonnance est ouvert pour ce produit, utilisez « Délivrer le reste ».", RegleAncienneOrdonnance.Champ);
            RegleAncienneOrdonnance.VerifierQuantite(produit.NomCommercial, q, l.Quantite);
            lignes.Add(new LigneDelivranceAncienne(l.ProduitId, produit.NomCommercial, q));
        }
        if (lignes.Count == 0)
            throw new RegleMetierException(
                $"Ordonnance du {o.DatePrescription:dd/MM/yyyy} : mettez au panier au moins un produit de liste I ou II de cette ordonnance.", RegleAncienneOrdonnance.Champ);

        // A3 : droit de la délivrance, sinon code d'un ayant droit (« Faire autoriser ») ; vérifié à l'encaissement seulement
        if (execution)
            await droits.ExigerAsync(utilisateurId, Permissions.CaisseAncienneOrdonnance, "délivrer sur une ancienne ordonnance du patient", ct);

        var ecriture = new AncienneOrdonnanceAEcrire(o.Id, patientId, RegleAncienneOrdonnance.DateMin(horloge.Aujourdhui, p.AgeMaxMois), p.DelivrancesMax, lignes);
        JournalAEcrire Journal(long? autorisePar) => new(utilisateurId, ActionAncienneOrdonnance, "ordonnance", o.Id,
            v => new Dictionary<string, object?>
            {
                ["ticket"] = v.Numero, ["vente_id"] = v.VenteId, ["patient_id"] = patientId, ["ordonnance_id"] = o.Id,
                ["date_prescription"] = o.DatePrescription, ["medecin_id"] = o.MedecinId, ["numero_ordonnance"] = o.Numero,
                ["vente_origine"] = o.VenteNumero,
                ["produits"] = lignes.Select(x => new { produit_id = x.ProduitId, produit = x.Produit, quantite = x.Quantite }).ToList(),
                ["delivrance_n"] = o.Delivrances + 1, ["delivrances_max"] = p.DelivrancesMax, ["age_max_mois"] = p.AgeMaxMois,
                ["vente_libre"] = true
            }, Permissions.CaisseAncienneOrdonnance, autorisePar);
        return new AnciennePreparee(lignes.Select(x => x.ProduitId).ToHashSet(), ecriture, Journal);
    }
}
