using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Caisse;

/// <summary>Produit délivré avec l'ordonnance d'origine (lignes de la vente d'origine, cumulées) ; ResteOuvert : reste d'ordonnance ouvert (script 231).</summary>
public sealed record LigneAncienneOrdonnance(long ProduitId, string Produit, int Quantite, bool ResteOuvert);

/// <summary>
/// Ordonnance déjà enregistrée avec une vente passée validée du patient (script 233) : médecin, date, n°, image, vente d'origine, produits,
/// délivrances déjà faites sur elle (une délivrance = une vente, annulée ou non : option restrictive, à confirmer).
/// </summary>
public sealed record AncienneOrdonnance(long Id, long PatientId, DateOnly DatePrescription, string? Numero, long? MedecinId, string? Medecin,
    bool Image, long VenteId, string VenteNumero, DateTime VenteLe, IReadOnlyList<LigneAncienneOrdonnance> Lignes, int Delivrances,
    DateTime? DerniereDelivrance)
{
    public bool MedecinOuImage => MedecinId is not null || Image;
}

/// <summary>Produit de l'ancienne ordonnance tel que la Caisse le propose : délivrable ou non, avec la raison.</summary>
public sealed record ProduitAncienneOrdonnance(long ProduitId, string Produit, int Quantite, bool Delivrable, string? Raison);

/// <summary>Ancienne ordonnance proposée à la Caisse : produits, compteur et maximum (A2).</summary>
public sealed record AncienneOrdonnanceProposee(AncienneOrdonnance Ordonnance, IReadOnlyList<ProduitAncienneOrdonnance> Produits, int? DelivrancesMax,
    bool MaximumAtteint);

/// <summary>Produit délivré sur l'ancienne ordonnance par la vente.</summary>
public sealed record LigneDelivranceAncienne(long ProduitId, string Produit, int Quantite);

/// <summary>
/// Délivrance écrite dans la transaction de la vente : ordonnance relue sous verrou (même patient, toujours dans l'âge, compteur recompté
/// sous le maximum), puis délivrance et ses produits.
/// </summary>
public sealed record AncienneOrdonnanceAEcrire(long OrdonnanceId, long PatientId, DateOnly DateMin, int? DelivrancesMax,
    IReadOnlyList<LigneDelivranceAncienne> Lignes);

public interface IAnciennesOrdonnances
{
    Task<ParametresAncienneOrdonnance> ParametresAsync(CancellationToken ct = default);
    Task EnregistrerParametresAsync(ParametresAncienneOrdonnance p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Ordonnance et sa vente d'origine validée (la plus ancienne si plusieurs) ; null si introuvable ou sans vente validée.</summary>
    Task<AncienneOrdonnance?> OrdonnanceAsync(long id, CancellationToken ct = default);
    /// <summary>Ordonnances du patient prescrites depuis dateMin, avec une vente validée, médecin ou image ; les plus récentes d'abord (50 au plus).</summary>
    Task<IReadOnlyList<AncienneOrdonnance>> PatientAsync(long patientId, DateOnly dateMin, CancellationToken ct = default);
}

/// <summary>Anciennes ordonnances proposées à la Caisse au choix du patient (A1 : âge ; produits de liste I ou II, jamais un psychotrope).</summary>
public sealed class ConsulterAnciennesOrdonnances(IAnciennesOrdonnances anciennes, IPreparationVente preparation, IHorloge horloge)
{
    public Task<ParametresAncienneOrdonnance> ParametresAsync(CancellationToken ct = default) => anciennes.ParametresAsync(ct);

    public async Task<IReadOnlyList<AncienneOrdonnanceProposee>> PatientAsync(long patientId, CancellationToken ct = default)
    {
        var p = await anciennes.ParametresAsync(ct);
        var aujourdhui = horloge.Aujourdhui;
        var liste = await anciennes.PatientAsync(patientId, RegleAncienneOrdonnance.DateMin(aujourdhui, p.AgeMaxMois), ct);
        if (liste.Count == 0) return [];
        var produits = await preparation.ProduitsAsync(liste.SelectMany(o => o.Lignes.Select(l => l.ProduitId)).Distinct(), ct);
        var resultat = new List<AncienneOrdonnanceProposee>();
        foreach (var o in liste.Where(o => o.PatientId == patientId && o.MedecinOuImage
                                           && RegleAncienneOrdonnance.DansLAge(o.DatePrescription, aujourdhui, p.AgeMaxMois)))
        {
            var lignes = o.Lignes.Select(l => produits.TryGetValue(l.ProduitId, out var pr)
                    ? (Raison: RegleAncienneOrdonnance.RaisonNonDelivrable(pr, l.ResteOuvert), Ligne: l)
                    : (Raison: "produit introuvable", Ligne: l))
                .Select(x => new ProduitAncienneOrdonnance(x.Ligne.ProduitId, x.Ligne.Produit, x.Ligne.Quantite, x.Raison is null, x.Raison)).ToList();
            // Ordonnance proposée seulement si un produit au moins peut être délivré de nouveau (jamais pour des psychotropes seuls)
            if (lignes.Any(l => l.Delivrable))
                resultat.Add(new(o, lignes, p.DelivrancesMax, RegleAncienneOrdonnance.MaximumAtteint(o.Delivrances, p.DelivrancesMax)));
        }
        return resultat;
    }
}

/// <summary>Réglages (Administration › Caisse, droit « admin.parametres ») : âge maximal et maximum de délivrances, journal avant → après.</summary>
public sealed class ReglerAnciennesOrdonnances(IAnciennesOrdonnances anciennes, IPermissionService droits)
{
    public const string ActionJournal = "ancienne_ordonnance_reglages";

    public async Task EnregistrerAsync(int ageMaxMois, int? delivrancesMax, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "régler la délivrance sur une ancienne ordonnance", ct);
        var p = RegleAncienneOrdonnance.Reglages(ageMaxMois, delivrancesMax);
        var avant = await anciennes.ParametresAsync(ct);
        await anciennes.EnregistrerParametresAsync(p, utilisateurId, new JournalDansTransaction(ActionJournal, "parametre_ancienne_ordonnance", 1,
            new Dictionary<string, object?>
            {
                ["avant"] = new { age_max_mois = avant.AgeMaxMois, delivrances_max = avant.DelivrancesMax },
                ["apres"] = new { age_max_mois = p.AgeMaxMois, delivrances_max = p.DelivrancesMax }
            }, Permissions.AdminParametres), ct);
    }
}
