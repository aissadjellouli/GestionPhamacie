using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Caisse;

// =====================================================================================================================================
// Vente en instance d'ordonnance (décisions du titulaire du 2026-12-09, V1 à V4, Q1 à Q6 ; script 229)
// Un patient connu (fiche obligatoire, créée à la Caisse si besoin) prend un médicament de liste I ou II sans ordonnance ; rien n'est payé
// (V1). Les boîtes sortent du stock à la prise (lot tracé). Il revient avec l'ordonnance : l'instance est reprise à la Caisse (tiers payant
// ou libre, prix du jour). Délai dépassé (V2) : signalé au titulaire chaque jour, qui fait vendre sans ordonnance (prix plein, reste en
// dette) ou constate le médicament rendu ; une instance échue n'accepte plus de boîtes (2026-12-11). Prolonger : droit
// « caisse.vente_instance » ou code d'un ayant droit (2026-12-11). Boîtes identifiées scannées gardées avec la ligne (script 234).
// Psychotropes et stupéfiants exclus (V3). Droit « caisse.vente_instance » (V4).
// =====================================================================================================================================

/// <summary>
/// Ligne demandée à la prise : un lot du produit et un nombre de boîtes. Boites : boîtes identifiées scannées (au plus Quantite), sorties du
/// stock comme boîtes et gardées avec la ligne (script 234) ; exigées une par boîte quand le titulaire a rendu le scan obligatoire.
/// RaisonLot : lot plus récent pris alors qu'un lot plus ancien est en stock, raison choisie ou validée comme à la vente (script 238,
/// décision du titulaire du 2026-12-12) ; codes de Domain.Ventes.RaisonLot.
/// </summary>
public sealed record LignePriseInstance(long ProduitId, long LotId, int Quantite, IReadOnlyList<long>? Boites = null, string? RaisonLot = null);

/// <summary>
/// Prise en instance. InstanceId : ajout à cette instance ouverte du patient ; null : ajout à son instance ouverte s'il n'en a qu'une,
/// sinon nouvelle instance (Nouvelle force une nouvelle instance). DelaiJours : délai pour apporter l'ordonnance (nouvelle instance ;
/// vide : la durée maximale réglée).
/// </summary>
/// RepriseAttenteId : vente en attente reprise par ce poste (Poste) dont le panier est pris en instance : supprimée dans la transaction
/// de la prise, refus si un autre poste la tient (correction du 2026-12-11, relecture des lots 3 et 5).
public sealed record SaisiePriseInstance(long PatientId, IReadOnlyList<LignePriseInstance> Lignes, int? DelaiJours, long? InstanceId = null,
    bool Nouvelle = false, string? Commentaire = null, long? RepriseAttenteId = null, string? Poste = null);

/// <summary>Ligne prête à écrire (contrôlée) : valeur d'une boîte à la prise (PPA + SHP) ; boîtes identifiées (relues sous verrou à l'écriture) ;
/// raison du lot servi (script 238), null si aucun lot plus ancien n'est en stock.</summary>
public sealed record LignePriseAEcrire(long ProduitId, string Produit, long LotId, string NumeroLot, int Quantite, decimal PrixUnitaire,
    IReadOnlyList<long>? Boites = null, string? RaisonLot = null);

/// <summary>
/// Prise prête à écrire. InstanceId null : nouvelle instance avec cette date limite. Aujourdhui : date du jour de l'horloge de
/// l'application, pour revérifier sous verrou qu'une instance est échue (relecture du 2026-12-11) ; null : date du jour du serveur.
/// </summary>
public sealed record PriseAEcrire(long PatientId, long? InstanceId, DateOnly DateLimite, string? Commentaire, IReadOnlyList<LignePriseAEcrire> Lignes,
    long UtilisateurId, ParametresInstance Limites, bool Nouvelle, long? RepriseAttenteId = null, string? Poste = null, DateOnly? Aujourdhui = null);

public sealed record PriseEcrite(long InstanceId, string Numero, bool Nouvelle, decimal Valeur, DateOnly DateLimite);

/// <summary>Boîtes d'une instance. Sort : null tant que l'instance est ouverte.</summary>
public sealed record LigneInstance(long Id, long ProduitId, string Produit, long LotId, string NumeroLot, DateOnly Peremption, int Quantite,
    decimal PrixUnitaire, DateTime PriseLe, string? Sort, string? MotifSort);

/// <summary>Instance lue (liste, détail, bon). Valeur : valeur des boîtes à la prise (le prix appliqué à la reprise est celui du jour).</summary>
public sealed record Instance(long Id, string Numero, long PatientId, string Patient, string Statut, DateOnly DateLimite, int Prolongations,
    decimal Valeur, int Boites, DateTime CreeLe, long EmployeId, string Employe, string? Commentaire, string? MotifCloture, DateTime? ClotureLe,
    long? VenteId, string? VenteNumero, IReadOnlyList<LigneInstance> Lignes);

/// <summary>Filtre des instances : état (ouvertes, echues, closes, toutes), patient (identifiant ou partie du nom), produit, période de prise.</summary>
public sealed record FiltreInstances(string? Etat = "ouvertes", long? PatientId = null, string? Patient = null, string? Produit = null,
    DateOnly? Du = null, DateOnly? Au = null);

/// <summary>Page d'instances et totaux du filtre. Encours : valeur de toutes les instances ouvertes (distinct du crédit des patients).</summary>
public sealed record PageInstances(Page<Instance> Instances, decimal EncoursFiltre, decimal EncoursTotal, int Ouvertes, int Echues);

/// <summary>Instances ouvertes d'un patient (à la Caisse) : nombre, valeur, la plus proche de sa date limite.</summary>
public sealed record SituationPatientInstance(int Ouvertes, decimal Encours, IReadOnlyList<Instance> Instances);

/// <summary>Clôture d'une instance : rendue (lignes intactes remises en stock, sinon perdues), perdue (classée en perte), annulée (saisie par
/// erreur, tout remis en stock). Intactes : lignes remises en stock (rendu seulement).</summary>
public sealed record ClotureAEcrire(long InstanceId, string Statut, string Motif, IReadOnlySet<long> LignesRemisesEnStock, long UtilisateurId);

public interface IVentesEnInstance
{
    Task<ParametresInstance> ParametresAsync(CancellationToken ct = default);
    Task EnregistrerParametresAsync(ParametresInstance p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task<bool> PatientExisteAsync(long patientId, CancellationToken ct = default);
    Task<SituationPatientInstance> SituationPatientAsync(long patientId, CancellationToken ct = default);
    /// <summary>Instance, lignes, sortie du stock (lots relus sous verrou : quantité, blocage, péremption, réservations Qarib), limites du
    /// patient revérifiées sous verrou de sa fiche, et journal, en une transaction.</summary>
    Task<PriseEcrite> EcrirePriseAsync(PriseAEcrire p, Func<PriseEcrite, JournalDansTransaction> journal, CancellationToken ct = default);
    Task<PageInstances> InstancesAsync(FiltreInstances filtre, DateOnly aujourdhui, DemandePage page, CancellationToken ct = default);
    Task<Instance?> InstanceAsync(long id, CancellationToken ct = default);
    Task ProlongerAsync(long id, DateOnly nouvelleLimite, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task CloreAsync(ClotureAEcrire c, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Instances échues (délai dépassé) encore ouvertes : nombre (pastille du titulaire, chaque jour).</summary>
    Task<int> EchuesAsync(DateOnly aujourdhui, CancellationToken ct = default);
}

/// <summary>Prise en instance d'un ou plusieurs produits (V1 : rien n'est payé), ou ajout à l'instance ouverte du patient.</summary>
public sealed class PrendreEnInstance(IVentesEnInstance instances, IPreparationVente preparation, IPermissionService droits, IHorloge horloge,
    Stock.ICampagnesInventaire? campagnes = null)
{
    public const string ActionPrise = "instance_prise", ActionAjout = "instance_ajout";

    public async Task<PriseEcrite> ExecuterAsync(SaisiePriseInstance s, long utilisateurId, CancellationToken ct = default)
    {
        // V4 : droit « caisse.vente_instance », sinon le code d'un ayant droit (fenêtre « Faire autoriser »)
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVenteInstance, "prendre un médicament en instance d’ordonnance", ct);
        if (s.Lignes is not { Count: > 0 }) throw new RegleMetierException("Le panier est vide.", "lignes");
        if (s.Lignes.Count > RegleInstance.LignesMax) throw new RegleMetierException($"{RegleInstance.LignesMax} lignes au plus par prise.", "lignes");
        // Q1 : fiche patient obligatoire (créée sur place à la Caisse si le patient est nouveau)
        if (s.PatientId <= 0 || !await instances.PatientExisteAsync(s.PatientId, ct))
            throw new RegleMetierException("Choisissez le patient (ou créez sa fiche) : une instance est toujours au nom du patient qui prend le traitement.", "patient");
        // Vente en attente reprise : le poste est exigé (même contrôle que l'encaissement d'une vente reprise)
        var poste = s.RepriseAttenteId is null ? null : PosteCaisse.Exiger(s.Poste);
        var commentaire = string.IsNullOrWhiteSpace(s.Commentaire) ? null : s.Commentaire.Trim();
        if (commentaire is { Length: > 300 }) throw new RegleMetierException("Commentaire : 300 caractères au plus.", "commentaire");

        var produits = await preparation.ProduitsAsync(s.Lignes.Select(l => l.ProduitId).Distinct(), ct);
        var lots = await preparation.LotsAsync(s.Lignes.Select(l => l.LotId).Distinct(), ct);
        var aujourdhui = horloge.Aujourdhui;
        var lignes = new List<LignePriseAEcrire>();
        foreach (var l in s.Lignes)
        {
            if (!produits.TryGetValue(l.ProduitId, out var produit)) throw new RegleMetierException("Un produit du panier n’existe plus.", "produit");
            RegleInstance.VerifierProduit(produit);
            RegleInstance.VerifierQuantite(l.Quantite, produit.NomCommercial);
            if (!lots.TryGetValue(l.LotId, out var lot) || lot.ProduitId != produit.Id)
                throw new RegleMetierException($"{produit.NomCommercial} : lot introuvable, rescannez la boîte.", "lot");
            lot.VerifierVendable(aujourdhui);
            var demandee = s.Lignes.Where(x => x.LotId == l.LotId).Sum(x => x.Quantite);
            if (demandee > lot.QuantiteDisponible)
                throw new RegleMetierException($"{produit.NomCommercial}, lot {lot.NumeroLot} : {lot.QuantiteDisponible} boîte(s) disponible(s), {demandee} demandée(s).", "quantite");
            var boites = l.Boites?.Distinct().ToList();
            if (boites is { Count: > 0 } && boites.Count > l.Quantite)
                throw new RegleMetierException($"{produit.NomCommercial} : {boites.Count} boîtes scannées pour {l.Quantite} prise(s).", "boites");
            lignes.Add(new LignePriseAEcrire(produit.Id, produit.NomCommercial, lot.Id, lot.NumeroLot, l.Quantite, PrixVente.Unitaire(produit, lot),
                boites is { Count: > 0 } ? boites : null));
        }
        if (lignes.SelectMany(x => x.Boites ?? []).GroupBy(b => b).Any(g => g.Count() > 1))
            throw new RegleMetierException("Une même boîte est scannée sur deux lignes.", "boites");
        // Lot plus ancien en stock : raison choisie ou validée, comme à la vente (décision du titulaire du 2026-12-12, script 238)
        var situations = await preparation.SituationsAsync(lignes.Select(x => x.LotId).Distinct().ToList(), ct);
        for (var i = 0; i < lignes.Count; i++)
        {
            if (situations.GetValueOrDefault(lignes[i].LotId) is not { } sit) continue;
            var choix = s.Lignes.Where(x => x.LotId == lignes[i].LotId).Select(x => x.RaisonLot).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));
            lignes[i] = lignes[i] with
            {
                RaisonLot = SituationLot.Raison(sit.Situation, choix, lignes[i].Produit, sit.NumeroLot ?? lignes[i].NumeroLot, sit.LotDelaisse, exiger: true)
            };
        }

        await Stock.StockFige.VerifierAsync(campagnes, "les prises en instance reprennent", ct);
        var p = await instances.ParametresAsync(ct);
        var situation = await instances.SituationPatientAsync(s.PatientId, ct);
        // Décision du titulaire du 2026-12-11 : une instance échue (date limite passée) n'accepte plus de boîtes ; elle reste ouverte et compte
        // dans la limite du nombre d'instances du patient
        var acceptantes = situation.Instances.Where(x => !RegleInstance.Echue(x.DateLimite, aujourdhui)).ToList();
        var echue = situation.Instances.Where(x => RegleInstance.Echue(x.DateLimite, aujourdhui)).OrderBy(x => x.DateLimite).FirstOrDefault();
        long? cible = null;
        if (s.InstanceId is { } choisie)
        {
            var i = situation.Instances.FirstOrDefault(x => x.Id == choisie)
                    ?? throw new RegleMetierException("Cette instance n’est plus ouverte pour ce patient.", "instance");
            RegleInstance.VerifierAjoutPossible(i.Numero, i.DateLimite, aujourdhui);
            cible = i.Id;
        }
        else if (!s.Nouvelle && acceptantes.Count == 1)
            cible = acceptantes[0].Id;   // plusieurs prises avant le rendez-vous : elles s'ajoutent à la même instance
        else if (!s.Nouvelle && acceptantes.Count > 1)
            throw new RegleMetierException("Ce patient a plusieurs instances ouvertes : choisissez celle où ajouter les boîtes.", "instance");

        var nouvelle = cible is null;
        var limite = nouvelle
            ? RegleInstance.DateLimite(aujourdhui, s.DelaiJours ?? p.DureeMaxJours, p.DureeMaxJours)
            : situation.Instances.First(x => x.Id == cible).DateLimite;
        // Limites contrôlées à chaque prise (relues sous verrou à l'écriture)
        RegleInstance.VerifierLimites(p, situation.Ouvertes, nouvelle, situation.Encours, lignes.Sum(x => x.PrixUnitaire * x.Quantite),
            echue is null ? null : (echue.Numero, echue.DateLimite));

        return await instances.EcrirePriseAsync(new PriseAEcrire(s.PatientId, cible, limite, commentaire, lignes, utilisateurId, p, nouvelle,
                s.RepriseAttenteId, poste, aujourdhui),
            e => new JournalDansTransaction(e.Nouvelle ? ActionPrise : ActionAjout, "vente_instance", e.InstanceId,
                new Dictionary<string, object?>
                {
                    ["numero"] = e.Numero, ["patient_id"] = s.PatientId, ["date_limite"] = e.DateLimite, ["valeur"] = e.Valeur,
                    ["lignes"] = lignes.Select(x => new { produit_id = x.ProduitId, lot_id = x.LotId, boites = x.Quantite, boites_identifiees = x.Boites, raison_lot = x.RaisonLot }).ToList(),
                    ["vente_attente_reprise"] = s.RepriseAttenteId
                }, Permissions.CaisseVenteInstance), ct);
    }
}

/// <summary>Lecture des instances (écran « Instances d'ordonnance », Caisse) : droit de vendre ou d'instance.</summary>
public sealed class ConsulterInstances(IVentesEnInstance instances, IHorloge horloge)
{
    public static readonly string[] Etats = ["ouvertes", "echues", "closes", "toutes"];

    public Task<PageInstances> ListerAsync(FiltreInstances f, DemandePage page, CancellationToken ct = default)
    {
        var etat = string.IsNullOrWhiteSpace(f.Etat) ? "ouvertes" : f.Etat.Trim().ToLowerInvariant();
        if (!Etats.Contains(etat)) throw new RegleMetierException("État : ouvertes, échues, closes ou toutes.", "etat");
        if (f.Du is { } du && f.Au is { } au && au < du) throw new RegleMetierException("La date de fin précède la date de début.", "periode");
        static string? Texte(string? t) => string.IsNullOrWhiteSpace(t) ? null : t.Trim().Length > 80 ? t.Trim()[..80] : t.Trim();
        return instances.InstancesAsync(f with { Etat = etat, Patient = Texte(f.Patient), Produit = Texte(f.Produit) }, horloge.Aujourdhui, page, ct);
    }

    public Task<Instance?> InstanceAsync(long id, CancellationToken ct = default) => instances.InstanceAsync(id, ct);

    public Task<SituationPatientInstance> PatientAsync(long patientId, CancellationToken ct = default) => instances.SituationPatientAsync(patientId, ct);

    public Task<ParametresInstance> ParametresAsync(CancellationToken ct = default) => instances.ParametresAsync(ct);
}

/// <summary>
/// Suites d'une instance : prolonger, médicament rendu, classée en perte (V2, patient hospitalisé ou décédé : titulaire seul, motif
/// obligatoire), annulée (saisie par erreur : droit d'instance, motif obligatoire, tout remis en stock). Jamais de suppression ; tout au journal.
/// </summary>
public sealed class SuivreInstance(IVentesEnInstance instances, IPermissionService droits, IHorloge horloge, Stock.ICampagnesInventaire? campagnes = null)
{
    public const string ActionProlongee = "instance_prolongee", ActionRendue = "instance_rendue", ActionPerdue = "instance_perdue",
        ActionAnnulee = "instance_annulee", ActionReglages = "instance_reglages";

    private async Task<Instance> OuverteAsync(long id, CancellationToken ct)
    {
        var i = await instances.InstanceAsync(id, ct) ?? throw new RegleMetierException("Instance introuvable.");
        RegleInstance.VerifierOuverte(i.Statut, i.Numero);
        return i;
    }

    /// <summary>
    /// V2 : prolonger, de 1 jour à la durée maximale ; nouvelle date au plus la durée maximale après aujourd'hui. Décision du titulaire du
    /// 2026-12-11 : plus réservé au titulaire, droit d'instance « caisse.vente_instance », sinon le code d'un ayant droit (fenêtre « Faire
    /// autoriser », comme l'annulation) ; journal : qui (et l'ayant droit qui a donné son code), ancienne et nouvelle date.
    /// </summary>
    public async Task<DateOnly> ProlongerAsync(long id, int jours, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVenteInstance, "prolonger une instance d’ordonnance", ct);
        var i = await OuverteAsync(id, ct);
        var p = await instances.ParametresAsync(ct);
        var nouvelle = RegleInstance.Prolonger(i.DateLimite, horloge.Aujourdhui, jours, p.DureeMaxJours);
        await instances.ProlongerAsync(id, nouvelle, utilisateurId, new JournalDansTransaction(ActionProlongee, "vente_instance", id,
            new Dictionary<string, object?> { ["numero"] = i.Numero, ["avant"] = i.DateLimite, ["apres"] = nouvelle, ["jours"] = jours },
            Permissions.CaisseVenteInstance), ct);
        return nouvelle;
    }

    /// <summary>
    /// V2 : médicament rendu (titulaire). Chaque ligne déclarée intacte est remise en stock si son lot n'est pas périmé ; les autres sont
    /// perdues, avec le motif.
    /// </summary>
    public async Task RendreAsync(long id, IReadOnlyCollection<long> lignesIntactes, string? motif, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "constater un médicament rendu", ct);
        var i = await OuverteAsync(id, ct);
        var aujourdhui = horloge.Aujourdhui;
        var remises = i.Lignes.Where(l => lignesIntactes.Contains(l.Id) && RegleInstance.RemiseEnStockPossible(true, l.Peremption, aujourdhui))
            .Select(l => l.Id).ToHashSet();
        // Inventaire complet « pharmacie fermée » : une remise en stock est un mouvement de stock (rendu sans remise en stock : permis)
        if (remises.Count > 0) await Stock.StockFige.VerifierAsync(campagnes, "les remises en stock d’instances rendues reprennent", ct);
        if (lignesIntactes.Any(x => i.Lignes.All(l => l.Id != x))) throw new RegleMetierException("Une ligne n’appartient pas à cette instance.", "lignes");
        // Motif exigé dès qu'une boîte n'est pas remise en stock (perte)
        var m = remises.Count == i.Lignes.Count && string.IsNullOrWhiteSpace(motif) ? "Rendu intact"
            : RegleInstance.Motif(motif, "Boîte non remise en stock (abîmée, ouverte ou périmée)");
        await instances.CloreAsync(new ClotureAEcrire(id, RegleInstance.Rendue, m, remises, utilisateurId), new JournalDansTransaction(ActionRendue,
            "vente_instance", id, new Dictionary<string, object?>
            {
                ["numero"] = i.Numero, ["motif"] = m,
                ["remises_en_stock"] = i.Lignes.Where(l => remises.Contains(l.Id)).Select(l => new { produit_id = l.ProduitId, lot_id = l.LotId, boites = l.Quantite }).ToList(),
                ["perdues"] = i.Lignes.Where(l => !remises.Contains(l.Id)).Select(l => new { produit_id = l.ProduitId, lot_id = l.LotId, boites = l.Quantite }).ToList()
            }, PermissionServiceExtensions.MarqueTitulaire), ct);
    }

    /// <summary>Patient hospitalisé ou décédé, ou boîtes jamais rendues : le titulaire classe l'instance en perte, motif obligatoire.</summary>
    public async Task ClasserEnPerteAsync(long id, string? motif, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "classer une instance d’ordonnance en perte", ct);
        var i = await OuverteAsync(id, ct);
        var m = RegleInstance.Motif(motif, "Classement en perte");
        await instances.CloreAsync(new ClotureAEcrire(id, RegleInstance.Perdue, m, new HashSet<long>(), utilisateurId), new JournalDansTransaction(ActionPerdue,
            "vente_instance", id, new Dictionary<string, object?> { ["numero"] = i.Numero, ["motif"] = m, ["valeur"] = i.Valeur },
            PermissionServiceExtensions.MarqueTitulaire), ct);
    }

    /// <summary>Instance saisie par erreur : annulée avec un motif (droit d'instance, ou code d'un ayant droit), toutes les boîtes remises en stock.</summary>
    public async Task AnnulerAsync(long id, string? motif, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVenteInstance, "annuler une instance d’ordonnance saisie par erreur", ct);
        var i = await OuverteAsync(id, ct);
        await Stock.StockFige.VerifierAsync(campagnes, "les annulations d’instance (boîtes remises en stock) reprennent", ct);
        var m = RegleInstance.Motif(motif, "Annulation");
        await instances.CloreAsync(new ClotureAEcrire(id, RegleInstance.Annulee, m, i.Lignes.Select(l => l.Id).ToHashSet(), utilisateurId),
            new JournalDansTransaction(ActionAnnulee, "vente_instance", id, new Dictionary<string, object?> { ["numero"] = i.Numero, ["motif"] = m },
                Permissions.CaisseVenteInstance), ct);
    }

    /// <summary>
    /// Réglages (droit des réglages « admin.parametres », décision du titulaire du 2026-12-11 : Administration › Caisse et écran des instances) :
    /// limites par patient, durée maximale, tiers payant avant l'ordonnance (Q2) ; mêmes bornes ; journal avant → après.
    /// </summary>
    public async Task EnregistrerReglagesAsync(ParametresInstance saisie, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "régler la vente en instance d’ordonnance", ct);
        var p = RegleInstance.Reglages(saisie.InstancesMaxParPatient, saisie.MontantMaxParPatient, saisie.DureeMaxJours, saisie.TiersPayantAvantOrdonnance,
            saisie.TiersPayantResteOrdonnance);
        var avant = await instances.ParametresAsync(ct);
        await instances.EnregistrerParametresAsync(p, utilisateurId, new JournalDansTransaction(ActionReglages, "parametre_instance", 1,
            new Dictionary<string, object?> { ["avant"] = avant, ["apres"] = p }, Permissions.AdminParametres), ct);
    }
}

/// <summary>Bon d'instance (PDF) remis au patient : produits pris, date limite, « à régulariser avec l'ordonnance ».</summary>
public sealed record ContenuBonInstance(Administration.IdentitePharmacie Pharmacie, Instance Instance);

public interface IDocumentsInstances
{
    byte[] BonInstance(ContenuBonInstance contenu);
}

/// <summary>Bon d'instance réimprimable à tout moment (droit de vendre ou d'instance).</summary>
public sealed class ImprimerBonInstance(IVentesEnInstance instances, Administration.IPharmacie pharmacie, IDocumentsInstances documents)
{
    /// <summary>Null : instance introuvable.</summary>
    public async Task<(byte[] Pdf, string NomFichier)?> ExecuterAsync(long id, CancellationToken ct = default)
    {
        if (await instances.InstanceAsync(id, ct) is not { } i) return null;
        return (documents.BonInstance(new ContenuBonInstance(await pharmacie.LireAsync(ct), i)), $"bon_instance_{i.Numero}.pdf");
    }
}
