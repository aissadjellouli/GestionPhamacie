using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Caisse;

/// <summary>Produit de l'ordonnance noté à l'encaissement : boîtes prescrites (les boîtes délivrées sont celles du panier).</summary>
public sealed record PrescritSaisi(long ProduitId, int QuantitePrescrite);

/// <summary>Reste d'ordonnance lu (script 231) : ordonnance et médecin d'origine, pour les reprendre à la délivrance suivante.</summary>
public sealed record ResteOrdonnance(long Id, long PatientId, string Patient, long ProduitId, string Produit, int QuantitePrescrite,
    int QuantiteDelivree, string Statut, DateTime CreeLe, long OrdonnanceId, DateOnly DatePrescription, string? NumeroOrdonnance,
    long? MedecinId, string? Medecin, string? MedecinWilaya, long VenteId, string VenteNumero, string? MotifCloture, DateTime? ClotureLe,
    DateTime? DerniereDelivrance)
{
    public int Restant => QuantitePrescrite - QuantiteDelivree;
}

public sealed record FiltreRestesOrdonnance(string? Etat = "ouverts", long? PatientId = null, string? Patient = null, string? Produit = null);

/// <summary>Restes à créer et à délivrer avec la vente, écrits dans sa transaction (quantités relues sous verrou).</summary>
public sealed record RestesAEcrire(long PatientId, IReadOnlyList<ResteACreer> Creations, IReadOnlyList<ResteADelivrer> Delivrances);
public sealed record ResteACreer(long ProduitId, int Prescrit, int Delivre);
public sealed record ResteADelivrer(long ResteId, string Produit, int Quantite);

public interface IRestesOrdonnance
{
    Task<ResteOrdonnance?> ResteAsync(long id, CancellationToken ct = default);
    Task<Page<ResteOrdonnance>> RestesAsync(FiltreRestesOrdonnance f, DemandePage page, CancellationToken ct = default);
    /// <summary>Restes ouverts d'un patient (rappel à la Caisse), les plus anciens d'abord.</summary>
    Task<IReadOnlyList<ResteOrdonnance>> OuvertsPatientAsync(long patientId, CancellationToken ct = default);
    /// <summary>Clôture d'un reste ouvert (relu sous verrou), journal dans la même transaction.</summary>
    Task CloreAsync(long id, string motif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
}

/// <summary>Liste des restes d'ordonnance (filtres serveur, pagination) et restes ouverts d'un patient.</summary>
public sealed class ConsulterRestesOrdonnance(IRestesOrdonnance restes)
{
    public static readonly string[] Etats = ["ouverts", "delivres", "clos", "tous"];

    public Task<Page<ResteOrdonnance>> ListerAsync(FiltreRestesOrdonnance f, DemandePage page, CancellationToken ct = default)
    {
        var etat = string.IsNullOrWhiteSpace(f.Etat) ? "ouverts" : f.Etat.Trim().ToLowerInvariant();
        if (!Etats.Contains(etat)) throw new RegleMetierException("État : ouverts, délivrés, clos ou tous.", "etat");
        static string? Texte(string? t) => string.IsNullOrWhiteSpace(t) ? null : t.Trim().Length > 80 ? t.Trim()[..80] : t.Trim();
        return restes.RestesAsync(f with { Etat = etat, Patient = Texte(f.Patient), Produit = Texte(f.Produit) }, page, ct);
    }

    public Task<IReadOnlyList<ResteOrdonnance>> PatientAsync(long patientId, CancellationToken ct = default) => restes.OuvertsPatientAsync(patientId, ct);
}

/// <summary>Clore un reste d'ordonnance (patient servi ailleurs, traitement arrêté…) : motif obligatoire, journalisé.</summary>
public sealed class CloreResteOrdonnance(IRestesOrdonnance restes)
{
    public const string ActionJournal = "reste_ordonnance_clos";

    public async Task ExecuterAsync(long id, string? motif, long utilisateurId, CancellationToken ct = default)
    {
        var m = RegleResteOrdonnance.Motif(motif);
        var r = await restes.ResteAsync(id, ct) ?? throw new RegleMetierException("Reste d'ordonnance introuvable.", "restes_patient");
        if (r.Statut != RegleResteOrdonnance.Ouvert) throw new RegleMetierException($"{r.Produit} : ce reste est déjà délivré ou clos.", "restes_patient");
        await restes.CloreAsync(id, m, utilisateurId, new JournalDansTransaction(ActionJournal, "reste_ordonnance", id,
            new Dictionary<string, object?>
            {
                ["patient_id"] = r.PatientId, ["produit_id"] = r.ProduitId, ["produit"] = r.Produit, ["prescrit"] = r.QuantitePrescrite,
                ["delivre"] = r.QuantiteDelivree, ["motif"] = m
            }, Permissions.CaisseVendre), ct);
    }
}
