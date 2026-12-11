using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Caisse;

/// <summary>Restes d'ordonnance préparés avant le calcul : panier corrigé (lignes payées par le patient sans volet), écriture et journal.</summary>
public sealed record RestesPrepares(CommandeVente Commande, RestesAEcrire? Restes, IReadOnlyList<(string Action, Dictionary<string, object?> Details)> Entrees)
{
    public IEnumerable<JournalAEcrire> Journaux(long utilisateurId) =>
        Entrees.Select(e => new JournalAEcrire(utilisateurId, e.Action, "reste_ordonnance", null,
            c => new Dictionary<string, object?>(e.Details) { ["ticket"] = c.Numero, ["vente_id"] = c.VenteId }, Permissions.CaisseVendre));
}

public sealed partial class Encaisser
{
    public const string ActionResteCree = "reste_ordonnance_cree", ActionResteDelivre = "reste_ordonnance_delivre";

    /// <summary>
    /// Reste d'ordonnance (script 231, Q5 du 2026-12-09) : délivrance partielle d'un produit de l'ordonnance de la vente (médecin ou ordonnance
    /// scannée exigés ; jamais un psychotrope ou un stupéfiant, dont chaque délivrance a sa propre ordonnance au registre), puis délivrance du
    /// reste à une visite suivante (même patient, au plus ce qui reste). Point Chifa non documenté, réglage du titulaire « Tiers payant sur
    /// un reste d'ordonnance » (script 232, désactivé par défaut) : désactivé, les boîtes du reste sont payées par le patient (aucune part de
    /// l'organisme, volet ou non) ; activé, les contrôles Chifa habituels s'appliquent et la part de l'organisme est calculée normalement.
    /// </summary>
    private async Task<RestesPrepares> PreparerRestesAsync(CommandeVente c, CancellationToken ct)
    {
        var prescrits = c.Prescrits ?? [];
        var delivres = (c.RestesDelivres ?? []).Distinct().ToList();
        if (prescrits.Count == 0 && delivres.Count == 0) return new(c, null, []);
        if (restes is null) throw new InvalidOperationException("Restes d'ordonnance non configurés.");
        if (c.PatientId is not { } patientId)
            throw new RegleMetierException("Reste d'ordonnance : choisissez le patient (bénéficiaire de l'ordonnance).", "patient");
        var auPanier = c.Lignes.Where(l => l.ProduitId is not null && l.InstanceLigneId is null)
            .GroupBy(l => l.ProduitId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantite));
        var entrees = new List<(string, Dictionary<string, object?>)>();

        var creations = new List<ResteACreer>();
        if (prescrits.Count > 0)
        {
            if (c.Ordonnance is not { } o || (o.MedecinId is null && o.JetonScan is null))
                throw new RegleMetierException("Reste d'ordonnance : saisissez l'ordonnance de la vente (médecin ou ordonnance scannée).", "ordonnance");
            if (prescrits.GroupBy(p => p.ProduitId).Any(g => g.Count() > 1))
                throw new RegleMetierException("Reste d'ordonnance : un produit noté deux fois.", "prescrit");
            var produits = await preparation.ProduitsAsync(prescrits.Select(p => p.ProduitId), ct);
            foreach (var p in prescrits)
            {
                if (!produits.TryGetValue(p.ProduitId, out var produit))
                    throw new RegleMetierException("Reste d'ordonnance : produit introuvable.", "prescrit");
                if (produit.EstSousRegistre)
                    throw new RegleMetierException(
                        $"{produit.NomCommercial} : psychotrope ou stupéfiant, chaque délivrance a sa propre ordonnance au registre (pas de reste gardé).", "prescrit");
                var delivre = auPanier.GetValueOrDefault(p.ProduitId);
                if (delivre == 0)
                    throw new RegleMetierException($"{produit.NomCommercial} : mettez au panier ce qui est délivré maintenant.", "prescrit");
                RegleResteOrdonnance.VerifierCreation(produit.NomCommercial, p.QuantitePrescrite, delivre);
                creations.Add(new ResteACreer(p.ProduitId, p.QuantitePrescrite, delivre));
                entrees.Add((ActionResteCree, new Dictionary<string, object?>
                {
                    ["patient_id"] = patientId, ["produit_id"] = p.ProduitId, ["produit"] = produit.NomCommercial,
                    ["prescrit"] = p.QuantitePrescrite, ["delivre"] = delivre, ["reste"] = p.QuantitePrescrite - delivre
                }));
            }
        }

        var delivrances = new List<ResteADelivrer>();
        var produitsDelivres = new HashSet<long>();
        // Réglage du titulaire relu par le serveur (jamais pris du poste) ; sans le service des instances : désactivé
        var tiersPayantReste = delivres.Count > 0 && instances is not null && (await instances.ParametresAsync(ct)).TiersPayantResteOrdonnance;
        var payeParLePatient = RegleResteOrdonnance.PayeParLePatient(c.TiersPayant, tiersPayantReste);
        foreach (var id in delivres)
        {
            var r = await restes.ResteAsync(id, ct) ?? throw new RegleMetierException("Reste d'ordonnance introuvable.", "restes_patient");
            if (r.PatientId != patientId)
                throw new RegleMetierException($"{r.Produit} : ce reste d'ordonnance est au nom d'un autre patient.", "patient");
            if (!produitsDelivres.Add(r.ProduitId) || prescrits.Any(p => p.ProduitId == r.ProduitId))
                throw new RegleMetierException($"{r.Produit} : un seul reste d'ordonnance par produit dans une vente.", "restes_patient");
            var q = auPanier.GetValueOrDefault(r.ProduitId);
            RegleResteOrdonnance.VerifierDelivrance(r.Produit, r.Statut, r.QuantitePrescrite, r.QuantiteDelivree, q);
            delivrances.Add(new ResteADelivrer(r.Id, r.Produit, q));
            entrees.Add((ActionResteDelivre, new Dictionary<string, object?>
            {
                ["reste_id"] = r.Id, ["patient_id"] = patientId, ["produit_id"] = r.ProduitId, ["produit"] = r.Produit, ["quantite"] = q,
                ["prescrit"] = r.QuantitePrescrite, ["deja_delivre"] = r.QuantiteDelivree,
                ["statut_apres"] = RegleResteOrdonnance.StatutApres(r.QuantitePrescrite, r.QuantiteDelivree, q),
                ["paye_par_le_patient"] = payeParLePatient, ["tiers_payant_reste"] = tiersPayantReste
            }));
        }

        // Réglage désactivé : aucune part de l'organisme sur les boîtes d'un reste ; activé : la vente suit les contrôles Chifa habituels
        var lignes = c.Lignes;
        if (payeParLePatient && produitsDelivres.Count > 0)
            lignes = c.Lignes.Select(l => l.ProduitId is { } pid && produitsDelivres.Contains(pid) && l.InstanceLigneId is null
                ? l with { HorsTiersPayant = true } : l).ToList();
        return new(c with { Lignes = lignes }, new RestesAEcrire(patientId, creations, delivrances), entrees);
    }
}
