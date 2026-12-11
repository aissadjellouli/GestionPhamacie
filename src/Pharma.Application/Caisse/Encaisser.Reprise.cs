using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Caisse;

/// <summary>
/// Reprise d'une instance d'ordonnance préparée avant le calcul de la vente : panier corrigé (Q2 imposé), instance à clore dans la
/// transaction de la vente et entrées du journal (décisions de couverture Q4, régularisation).
/// </summary>
public sealed record RepriseInstancePreparee(CommandeVente Commande, RepriseInstanceAEcrire? Reprise,
    IReadOnlyList<(string Action, string Table, long? Id, Dictionary<string, object?> Details, string Permission)> Entrees)
{
    /// <summary>Entrées du journal de la reprise, écrites avec la vente (n° du ticket ajouté au détail).</summary>
    public IEnumerable<JournalAEcrire> Journaux(long utilisateurId, long? autorisePar = null) =>
        Entrees.Select(e => new JournalAEcrire(utilisateurId, e.Action, e.Table, e.Id,
            c => new Dictionary<string, object?>(e.Details) { ["ticket"] = c.Numero, ["vente_id"] = c.VenteId }, e.Permission, autorisePar));
}

public sealed partial class Encaisser
{
    /// <summary>Action du journal : boîte d'une autre marque ou d'un générique, couverte ou non en tiers payant (Q4).</summary>
    public const string ActionDecisionCouverture = "instance_decision_couverture";
    /// <summary>Action du journal : instance reprise avec l'ordonnance (ou vendue sans ordonnance après le délai, V2).</summary>
    public const string ActionInstanceRegularisee = "instance_regularisee", ActionInstanceVendueSansOrdonnance = "instance_vendue_sans_ordonnance";

    /// <summary>
    /// Reprise d'une instance d'ordonnance (lot 3b, décisions du titulaire du 2026-12-09) : instance ouverte du patient de la vente, chaque
    /// boîte reprise en entier sur son lot ; prix du jour (Q3, calculé par la vente) ; en tiers payant, boîte prise avant la date de
    /// l'ordonnance payée par le patient sauf réglage contraire (Q2, imposé ici) ; autre marque ou générique couvert seulement par décision
    /// d'un ayant droit (Q4, droit d'instance ou code). Sans ordonnance : seulement une instance échue, par le titulaire, au prix plein (V2 :
    /// le reste en dette au mode crédit). Execution : faux pour l'aperçu (droits vérifiés à l'encaissement seulement).
    /// </summary>
    private async Task<RepriseInstancePreparee> PreparerRepriseAsync(CommandeVente c, long utilisateurId, bool execution, CancellationToken ct)
    {
        if (c.RepriseInstanceId is not { } instanceId)
        {
            if (c.Lignes.Any(l => l.InstanceLigneId is not null || l.HorsTiersPayant || l.AutreProduitQuePrescrit))
                throw new RegleMetierException("Boîte d’une instance d’ordonnance sans instance reprise : reprenez l’instance depuis la fiche du patient.", "instance");
            return new(c, null, []);
        }
        if (instances is null) throw new InvalidOperationException("Instances d'ordonnance non configurées.");
        var i = await instances.InstanceAsync(instanceId, ct) ?? throw new RegleMetierException("Instance d’ordonnance introuvable.", "instance");
        RegleInstance.VerifierOuverte(i.Statut, i.Numero);
        if (c.PatientId != i.PatientId)
            throw new RegleMetierException($"L’instance {i.Numero} est au nom d’un autre patient : choisissez son patient pour la reprendre.", "patient");
        if (c.Lignes.Any(l => l.InstanceLigneId is null && (l.HorsTiersPayant || l.AutreProduitQuePrescrit)))
            throw new RegleMetierException("Seule une boîte de l’instance peut être payée par le patient dans une vente en tiers payant.", "lignes");
        var panier = c.Lignes.Where(l => l.InstanceLigneId is not null).Select(l => (l.InstanceLigneId!.Value, l.LotId ?? 0, l.Quantite)).ToList();
        if (RegleInstance.EcartReprise(i.Lignes.Select(l => (l.Id, l.LotId, l.Quantite, l.Produit)).ToList(), panier) is { } ecart)
            throw new RegleMetierException(ecart, "instance");
        foreach (var l in c.Lignes.Where(x => x.InstanceLigneId is not null))
            if (i.Lignes.First(x => x.Id == l.InstanceLigneId).ProduitId != l.ProduitId)
                throw new RegleMetierException("Une boîte de l’instance ne correspond plus à son produit : reprenez l’instance.", "instance");

        var avecOrdonnance = c.Ordonnance is { } o && (o.MedecinId is not null || o.JetonScan is not null) || !string.IsNullOrWhiteSpace(c.VoletChifa);
        var statut = RegleInstance.Regularisee;
        if (!avecOrdonnance)
        {
            // Aperçu : pas de refus tant que l'ordonnance n'est pas saisie (le panier doit rester calculé pour proposer le médecin)
            if (!execution && !RegleInstance.Echue(i.DateLimite, horloge.Aujourdhui)) return new(c, null, []);
            if (!RegleInstance.Echue(i.DateLimite, horloge.Aujourdhui))
                throw new RegleMetierException(
                    $"Instance {i.Numero} : saisissez l’ordonnance (médecin ou ordonnance scannée). Sans ordonnance, seulement après la date limite du {i.DateLimite:dd/MM/yyyy}, par le titulaire.",
                    "ordonnance");
            if (c.TiersPayant)
                throw new RegleMetierException("Instance vendue sans ordonnance : au prix plein, payée par le patient (crédit possible), jamais en tiers payant.", "type_vente");
            if (execution) await droits.ExigerTitulaireAsync(utilisateurId, "vendre sans ordonnance une instance d’ordonnance échue", ct);
            statut = RegleInstance.VendueSansOrdonnance;
        }

        var lignes = c.Lignes.ToList();
        var entrees = new List<(string, string, long?, Dictionary<string, object?>, string)>();
        var imposeesQ2 = new List<long>();
        if (c.TiersPayant)
        {
            var p = await instances.ParametresAsync(ct);
            var prescription = c.Ordonnance?.DatePrescription;   // volet sans ordonnance saisie : date inconnue, réglage seul (le plus restrictif)
            for (var k = 0; k < lignes.Count; k++)
            {
                if (lignes[k].InstanceLigneId is not { } li || lignes[k].HorsTiersPayant) continue;
                var prise = DateOnly.FromDateTime(i.Lignes.First(x => x.Id == li).PriseLe.ToLocalTime());
                var couvrable = prescription is { } d ? RegleInstance.CouvrableEnTiersPayant(prise, d, p.TiersPayantAvantOrdonnance) : p.TiersPayantAvantOrdonnance;
                if (!couvrable) { lignes[k] = lignes[k] with { HorsTiersPayant = true }; imposeesQ2.Add(li); }
            }
            var autres = lignes.Where(l => l.InstanceLigneId is not null && l.AutreProduitQuePrescrit).ToList();
            if (execution && autres.Any(l => !l.HorsTiersPayant))
                await droits.ExigerAsync(utilisateurId, Permissions.CaisseVenteInstance,
                    "décider qu’une autre marque ou un générique que le produit prescrit est couvert en tiers payant", ct);
            foreach (var a in autres)
            {
                var li = i.Lignes.First(x => x.Id == a.InstanceLigneId);
                entrees.Add((ActionDecisionCouverture, "vente_instance", i.Id, new Dictionary<string, object?>
                {
                    ["numero"] = i.Numero, ["produit_id"] = li.ProduitId, ["produit"] = li.Produit, ["lot_id"] = li.LotId, ["boites"] = li.Quantite,
                    ["couverte"] = !a.HorsTiersPayant
                }, Permissions.CaisseVenteInstance));
            }
        }
        else
            for (var k = 0; k < lignes.Count; k++)
                if (lignes[k].HorsTiersPayant || lignes[k].AutreProduitQuePrescrit) lignes[k] = lignes[k] with { HorsTiersPayant = false };

        entrees.Add((statut == RegleInstance.Regularisee ? ActionInstanceRegularisee : ActionInstanceVendueSansOrdonnance, "vente_instance", i.Id,
            new Dictionary<string, object?>
            {
                ["numero"] = i.Numero, ["patient_id"] = i.PatientId, ["tiers_payant"] = c.TiersPayant, ["date_limite"] = i.DateLimite,
                ["boites_payees_par_le_patient_q2"] = imposeesQ2,
                ["lignes"] = i.Lignes.Select(l => new { produit_id = l.ProduitId, lot_id = l.LotId, boites = l.Quantite }).ToList()
            }, statut == RegleInstance.Regularisee ? Permissions.CaisseVendre : PermissionServiceExtensions.MarqueTitulaire));
        return new(c with { Lignes = lignes }, new RepriseInstanceAEcrire(i.Id, i.Numero, i.PatientId, statut, i.Lignes.Select(l => l.Id).ToHashSet()), entrees);
    }
}
