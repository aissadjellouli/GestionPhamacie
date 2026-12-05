using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Patients.Qarib;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » : proposition d'officine, compléments à confirmer, activation d'un compte au comptoir ----
// Le central tient le dossier (D1) et applique les règles de la cascade : l'officine proposée doit être un choix du patient ou une officine des réseaux du
// pharmacien 1 (fonction centrale cloud_poste_patient_proposer, statut « candidat » sinon) ; hors wilaya, l'accord du patient est demandé au central.
// Aucune donnée de santé, aucun téléphone, aucun jeton d'activation dans les journaux.

/// <summary>Règles pures de ce volet.</summary>
public static class RegleComplementQarib
{
    public const string PrefixeQr = "QARIB-ACT:";
    public const int LongueurJetonQr = 22;
    public const int LignesReponseMax = 30;
    public const decimal PrixMax = 9_999_999.99m;
    public const int BilletMinutes = 10, BilletsMax = 200;

    public static readonly IReadOnlyList<string> MotifsRefusComplement = ["rupture", "ferme", "autre"];

    /// <summary>
    /// Jeton lu dans le QR « QARIB-ACT:&lt;22 caractères base64url&gt; » (contrat Q2), ou TAPÉ au comptoir sans lecteur de QR : le code seul,
    /// tel qu'affiché par Qarib en groupes de 4 (espaces ignorés, 2026-12-05). Null si la forme n'est pas exacte.
    /// </summary>
    public static string? JetonDuQr(string? qr)
    {
        if (qr is null) return null;
        var t = string.Concat(qr.Where(c => !char.IsWhiteSpace(c)));
        var jeton = t.StartsWith(PrefixeQr, StringComparison.Ordinal) ? t[PrefixeQr.Length..] : t;
        return jeton.Length == LongueurJetonQr && jeton.All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-') ? jeton : null;
    }

    public static bool QuatreDerniersValides(string? q) => q is { Length: 4 } && q.All(char.IsAsciiDigit);
    public static bool WilayaCodeValide(string? c) => c is { Length: 2 } && c.All(char.IsAsciiDigit);
    public static bool PrixValide(decimal p) => p is >= 0 and <= PrixMax && p == Math.Round(p, 2);
}

// ---- Formes du central (à la forme des fonctions cloud_poste_patient_*, scripts 091 et 092) ----

/// <summary>Une ligne de <c>cloud_poste_patient_officines_proposables</c> : wilaya rendue avec son code ET son nom ; Lignes = numéros des lignes qu'elle peut couvrir.</summary>
public sealed record OfficineProposableCentrale(string OfficineId, string Nom, string? Adresse, string? Commune, string? WilayaCode, string? WilayaNom, decimal? DistanceKm,
    bool EstChoixPatient, int? RangChoix, string? Reseau, int NbLignes, bool CouvreTout, bool HorsWilaya, IReadOnlyList<int> Lignes);

/// <summary>Ligne manquante d'un dossier ou d'un complément : numéro, libellé de l'ordonnance, quantité, clé produit commune (cloud_reseau_cle).</summary>
public sealed record LigneComplementCentrale(int Ligne, string Libelle, int Quantite, string? Cle);

/// <summary>Candidates, produits manquants et échéance de la proposition. À VÉRIFIER (lot C5) : aucune fonction centrale actuelle ne rend les manquants ni l'échéance avec la liste.</summary>
public sealed record PropositionCentrale(IReadOnlyList<OfficineProposableCentrale> Officines, IReadOnlyList<LigneComplementCentrale> Manquants, DateTime? EcheanceUtc);

/// <summary>Résultat de <c>cloud_poste_patient_proposer</c> : statut ok, format, inconnu, etat, candidat ; état du complément (attente_patient ou en_confirmation) et accord requis (proposition, hors_wilaya, ou vide).</summary>
public sealed record ResultatProposerCentral(string Statut, string? EtatComplement, string? AccordRequis);

/// <summary>Un complément à confirmer (type « complement » de <c>cloud_poste_patient_file</c> + <c>cloud_poste_patient_complement_detail</c>) : prénom, jamais la photo.</summary>
public sealed record ComplementCentral(long ComplementId, string Prenom, string Etat, DateTime RecuLeUtc, DateTime? EcheanceUtc, IReadOnlyList<LigneComplementCentrale> Lignes, string? DossierId = null);

/// <summary>Ligne mise de côté (tableau [{ligne, produit_id, prix}] de <c>cloud_poste_patient_complement_repondre</c>).</summary>
public sealed record LigneReponseCentrale(int Ligne, long ProduitId, decimal Prix);

/// <summary>Statuts : ok, format, inconnu, etat, ligne, prix, psychotrope.</summary>
public sealed record ResultatReponseCentral(string Statut, string? EtatDossier);

/// <summary>Ce que le comptoir voit (événement relais « activation_resume », Q2). Statut : ok, ou le code d'erreur stable (code_inconnu, code_expire, code_utilise, compte_non_activable).</summary>
public sealed record ActivationLueCentrale(string Statut, string? Prenom, string? QuatreDerniers);

/// <summary>Résultat de « activation_confirmer » (Q2) : ok, ou le code d'erreur stable.</summary>
public sealed record ResultatActivationCentral(string Statut);

/// <summary>Produit du catalogue retrouvé par sa clé commune (N:&lt;n° d'enregistrement&gt; ou C:&lt;code-barres&gt;) et son prix public.</summary>
public sealed record ProduitParCleQarib(string Cle, long ProduitId, decimal? Prix);

/// <summary>Retrouve les produits du catalogue de l'officine à partir de la clé produit commune (même formule que le central, script 045).</summary>
public interface IProduitsParCleQarib
{
    Task<IReadOnlyList<ProduitParCleQarib>> LireAsync(IReadOnlyCollection<string> cles, CancellationToken ct = default);
}

// ---- Résultats des cas d'usage ----

public sealed record ResultatPropositionsQarib(PropositionCentrale? Donnees, string? Indisponible);

public sealed record ResultatProposerQarib(string Statut, string? EtatComplement, string? AccordRequis, string? Motif = null)
{
    public const string Ok = "ok", CentralIndisponible = "central_indisponible";
}

/// <summary>Ligne d'un complément rendue au poste : produit local retrouvé (null si la clé ne correspond à aucun produit) et prix public local (préremplissage).</summary>
public sealed record LigneComplementLocale(int Ligne, string Libelle, int Quantite, long? ProduitId, decimal? Prix);

public sealed record ComplementLocal(long ComplementId, string Prenom, string Etat, DateTime RecuLeUtc, DateTime? EcheanceUtc, IReadOnlyList<LigneComplementLocale> Lignes, string? DossierId = null);

public sealed record ResultatComplementsQarib(Page<ComplementLocal>? Page, string? Indisponible);

public sealed record ResultatReponseComplementQarib(string Statut, string? EtatDossier, string? Motif = null)
{
    public const string Ok = "ok", CentralIndisponible = "central_indisponible";
}

public sealed record ActivationLueQarib(string ActivationId, string Prenom, string QuatreDerniers);

public sealed record ResultatLectureActivationQarib(ActivationLueQarib? Lue, string? Indisponible);

public sealed record ResultatDecisionActivationQarib(string Statut, string? Motif = null)
{
    public const string Ok = "ok", CentralIndisponible = "central_indisponible";
}

/// <summary>
/// Billets d'activation en mémoire : entre la lecture du QR et la décision du vendeur, le jeton reste ICI (jamais en base, jamais dans un journal, jamais
/// renvoyé au poste) ; le poste ne reçoit qu'un billet opaque, lié à l'employé qui a scanné, valable 10 minutes.
/// </summary>
public sealed class BilletsActivationQarib(IHorloge horloge)
{
    private sealed record Billet(string Jeton, long UtilisateurId, DateTime ExpireLeUtc);

    private readonly ConcurrentDictionary<string, Billet> billets = new(StringComparer.Ordinal);

    public int Nombre => billets.Count;

    public string Emettre(string jeton, long utilisateurId)
    {
        var maintenant = horloge.MaintenantUtc;
        foreach (var (cle, b) in billets) if (b.ExpireLeUtc <= maintenant) billets.TryRemove(cle, out _);
        // Plafond : les plus anciens partent d'abord (un poste ne peut pas remplir la mémoire)
        while (billets.Count >= RegleComplementQarib.BilletsMax)
        {
            var plus = billets.OrderBy(x => x.Value.ExpireLeUtc).Select(x => x.Key).FirstOrDefault();
            if (plus is null) break;
            billets.TryRemove(plus, out _);
        }
        var id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        billets[id] = new Billet(jeton, utilisateurId, maintenant.AddMinutes(RegleComplementQarib.BilletMinutes));
        return id;
    }

    /// <summary>Jeton du billet s'il est valable et appartient à cet employé ; null sinon.</summary>
    public string? Lire(string? id, long utilisateurId) =>
        id is not null && billets.TryGetValue(id, out var b) && b.UtilisateurId == utilisateurId && b.ExpireLeUtc > horloge.MaintenantUtc ? b.Jeton : null;

    public void Retirer(string id) => billets.TryRemove(id, out _);
}

internal static class OutilsComplementQarib
{
    public static async Task<string?> AdresseAsync(IEnvoiSyncDepot sync, ICertificatSync certificat, IHorloge horloge, CancellationToken ct) =>
        await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct);

    public static Guid? Uuid(string? t) => Guid.TryParse(t, out var g) && g != Guid.Empty ? g : null;
}

/// <summary>
/// Officines que le pharmacien 1 peut proposer pour compléter l'ordonnance (droit « patients.juger », ordonnance jugée conforme ici) : 2e et 3e choix du
/// patient, puis officines de SES réseaux (filtre fait par le central). Les lignes sans identifiant ou sans wilaya « code · nom » exploitable sont écartées.
/// </summary>
public sealed class ListerOfficinesProposablesQarib(IQaribDepot depot, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IPermissionService droits,
    IHorloge horloge)
{
    public const string RefusEtat = "Seule une ordonnance jugée conforme par cette officine peut être complétée par une autre officine.";

    public async Task<ResultatPropositionsQarib> ExecuterAsync(string dossierId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsJuger, "proposer une officine pour compléter une ordonnance Tracodex Qarib", ct);
        await ControlerDossierAsync(depot, dossierId, ct);
        if (await OutilsComplementQarib.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(null, CentralVitrine.NonActivee);
        try { return new(Nettoyer(await client.OfficinesProposablesAsync(adresse, dossierId, ct)), null); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } m) { return new(null, m); }
    }

    internal static async Task ControlerDossierAsync(IQaribDepot depot, string dossierId, CancellationToken ct)
    {
        var d = RegleQarib.DossierIdValide(dossierId) ? await depot.LireAsync(dossierId, ct) : null;
        if (d is null) throw new RegleMetierException(PrendreDemandeQarib.RefusInconnue);
        if (d.Etat != RegleQarib.EtatConforme) throw new RegleMetierException(RefusEtat);
    }

    internal static PropositionCentrale Nettoyer(PropositionCentrale p) => new(
        p.Officines.Where(o => OutilsComplementQarib.Uuid(o.OfficineId) is not null && RegleComplementQarib.WilayaCodeValide(o.WilayaCode)
                && RegleQarib.TexteAffichable(o.WilayaNom, 60) is not null && RegleQarib.TexteAffichable(o.Nom, 120) is not null)
            .OrderBy(o => o.EstChoixPatient ? 0 : 1).ThenBy(o => o.RangChoix ?? 9).ThenBy(o => o.DistanceKm ?? decimal.MaxValue).ToList(),
        p.Manquants.Where(m => m.Quantite > 0 && RegleQarib.TexteAffichable(m.Libelle, 200) is not null).ToList(), p.EcheanceUtc);
}

/// <summary>
/// Le pharmacien 1 propose une officine (droit « patients.juger »). Refusé ici si l'officine n'est pas dans la liste des proposables (choix du patient
/// ou réseaux du pharmacien) ; le central contrôle de nouveau (statut « candidat »). Hors wilaya ou hors choix du patient : l'accord du patient est
/// demandé par le central (AccordRequis). Journal « patient_complement_propose » : dossier et officine, aucune donnée de santé.
/// </summary>
public sealed class ProposerOfficineQarib(IQaribDepot depot, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IJournal journal,
    IPermissionService droits, IHorloge horloge, ISignauxCaisse? signaux = null)
{
    public const string Action = "patient_complement_propose";
    public const string RefusOfficine = "Cette officine ne peut pas être proposée : seules les officines de vos réseaux et les 2e et 3e choix du patient le peuvent.";
    public const string RefusEtat = "La proposition n'est plus possible : le délai est échu ou une officine est déjà sollicitée pour cette ordonnance.";

    public async Task<ResultatProposerQarib> ExecuterAsync(string dossierId, string? officineId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsJuger, "proposer une officine pour compléter une ordonnance Tracodex Qarib", ct);
        await ListerOfficinesProposablesQarib.ControlerDossierAsync(depot, dossierId, ct);
        if (OutilsComplementQarib.Uuid(officineId) is not { } officine) throw new RegleMetierException("Choisissez une officine.", "officineId");
        var id = officine.ToString();
        if (await OutilsComplementQarib.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse)
            return new(ResultatProposerQarib.CentralIndisponible, null, null, CentralVitrine.NonActivee);
        try
        {
            var liste = ListerOfficinesProposablesQarib.Nettoyer(await client.OfficinesProposablesAsync(adresse, dossierId, ct));
            if (!liste.Officines.Any(o => OutilsComplementQarib.Uuid(o.OfficineId) == officine)) throw new RegleMetierException(RefusOfficine, "officineId");
            var r = await client.ProposerAsync(adresse, dossierId, id, utilisateurId, ct);
            switch (r.Statut)
            {
                case "ok":
                    await journal.EcrireAsync(utilisateurId, Action, "patient_ordonnance_locale", null, new Dictionary<string, object?>
                    {
                        ["dossier"] = dossierId, ["officine"] = id, ["accord_requis"] = r.AccordRequis
                    }, Permissions.PatientsJuger, ct);
                    signaux?.Signaler(SortesSignal.QaribFile);
                    return new(ResultatProposerQarib.Ok, r.EtatComplement, r.AccordRequis);
                case "candidat": throw new RegleMetierException(RefusOfficine, "officineId");
                case "etat": throw new RegleMetierException(RefusEtat);
                case "inconnu": throw new RegleMetierException(PrendreDemandeQarib.RefusInconnue);
                default: throw new RegleMetierException("Le serveur central a refusé la proposition.", "officineId");
            }
        }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } m) { return new(ResultatProposerQarib.CentralIndisponible, null, null, m); }
    }
}

/// <summary>
/// Compléments à confirmer, de l'échéance la plus proche à la plus lointaine (droit « patients.completer »). Chaque ligne est rapprochée du catalogue
/// de l'officine par la clé produit commune ; le prix prérempli est le prix public local (modifiable avant de confirmer).
/// </summary>
public sealed class ListerComplementsQarib(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IProduitsParCleQarib produits, IPermissionService droits,
    IHorloge horloge)
{
    public async Task<ResultatComplementsQarib> ExecuterAsync(DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsCompleter, "voir les compléments Tracodex Qarib à confirmer", ct);
        if (await OutilsComplementQarib.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(null, CentralVitrine.NonActivee);
        IReadOnlyList<ComplementCentral> centraux;
        try { centraux = await client.ComplementsAsync(adresse, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } m) { return new(null, m); }

        var valides = centraux.Where(c => c.ComplementId > 0 && RegleQarib.TexteAffichable(c.Prenom, 60) is not null)
            .OrderBy(c => c.EcheanceUtc ?? DateTime.MaxValue).ThenBy(c => c.ComplementId).ToList();
        var total = valides.Count;
        var visibles = valides.Skip(page.Decalage).Take(page.Taille).ToList();
        var cles = visibles.SelectMany(c => c.Lignes).Select(l => l.Cle).Where(k => !string.IsNullOrEmpty(k)).Select(k => k!).Distinct().ToList();
        var trouves = new Dictionary<string, ProduitParCleQarib>();
        if (cles.Count > 0) foreach (var p in await produits.LireAsync(cles, ct)) trouves.TryAdd(p.Cle, p);
        var lignes = visibles.Select(c => new ComplementLocal(c.ComplementId, c.Prenom, c.Etat, c.RecuLeUtc, c.EcheanceUtc, c.Lignes.Select(l =>
            new LigneComplementLocale(l.Ligne, l.Libelle, l.Quantite, l.Cle is not null && trouves.TryGetValue(l.Cle, out var p) ? p.ProduitId : null,
                l.Cle is not null && trouves.TryGetValue(l.Cle, out var q) ? q.Prix : null)).ToList(), c.DossierId)).ToList();
        return new(new Page<ComplementLocal>(lignes, total, page.Page, page.Taille), null);
    }
}

/// <summary>
/// Réponse de l'officine retenue (droit « patients.completer ») : confirmation avec les lignes qu'elle met de côté (produit du catalogue, prix de CETTE
/// officine ; jamais un produit psychotrope ou sensible) ou refus avec son motif (rupture, ferme, autre). Le code de retrait du patient est tiré au central
/// après la confirmation. Journal « patient_complement_confirme » ou « patient_complement_refuse » : numéro du complément, nombre de lignes, motif.
/// </summary>
public sealed class RepondreComplementQarib(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IClasseProduitsQarib classes, IJournal journal,
    IPermissionService droits, IHorloge horloge, ISignauxCaisse? signaux = null)
{
    public const string ActionConfirme = "patient_complement_confirme", ActionRefuse = "patient_complement_refuse";
    public const string RefusInconnu = "Complément introuvable (déjà traité ou échu).";
    public const string RefusEtat = "Ce complément n'attend plus de réponse (délai échu ou déjà traité).";

    public async Task<ResultatReponseComplementQarib> ExecuterAsync(long complementId, bool confirme, string? motif, IReadOnlyList<LigneReponseCentrale>? lignes, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsCompleter, "répondre à un complément Tracodex Qarib", ct);
        if (complementId <= 0) throw new RegleMetierException(RefusInconnu);
        IReadOnlyList<LigneReponseCentrale>? aEnvoyer = null;
        string? motifEnvoye = null;
        if (confirme)
        {
            aEnvoyer = await ControlerLignesAsync(lignes, ct);
        }
        else
        {
            if (motif is null || !RegleComplementQarib.MotifsRefusComplement.Contains(motif)) throw new RegleMetierException("Choisissez le motif du refus.", "motif");
            motifEnvoye = motif;
        }

        if (await OutilsComplementQarib.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse)
            return new(ResultatReponseComplementQarib.CentralIndisponible, null, CentralVitrine.NonActivee);
        try
        {
            var centraux = await client.ComplementsAsync(adresse, ct);
            if (centraux.FirstOrDefault(c => c.ComplementId == complementId) is not { } complement) throw new RegleMetierException(RefusInconnu);
            if (aEnvoyer is not null)
            {
                var permises = complement.Lignes.Select(l => l.Ligne).ToHashSet();
                if (aEnvoyer.Any(l => !permises.Contains(l.Ligne))) throw new RegleMetierException("Une ligne ne fait pas partie de ce complément.", "lignes");
            }
            var r = await client.RepondreComplementAsync(adresse, complementId, confirme, motifEnvoye, aEnvoyer, utilisateurId, ct);
            switch (r.Statut)
            {
                case "ok":
                    await journal.EcrireAsync(utilisateurId, confirme ? ActionConfirme : ActionRefuse, "patient_complement", complementId, new Dictionary<string, object?>
                    {
                        ["complement"] = complementId, ["lignes"] = aEnvoyer?.Count ?? 0, ["motif"] = motifEnvoye
                    }, Permissions.PatientsCompleter, ct);
                    signaux?.Signaler(SortesSignal.QaribFile);
                    return new(ResultatReponseComplementQarib.Ok, r.EtatDossier);
                case "inconnu": throw new RegleMetierException(RefusInconnu);
                case "etat": throw new RegleMetierException(RefusEtat);
                case "ligne": throw new RegleMetierException("Une ligne ne fait pas partie de ce complément.", "lignes");
                case "prix": throw new RegleMetierException("Prix invalide.", "lignes");
                case "psychotrope": throw new RegleMetierException("Un produit psychotrope ou sensible ne peut pas être confirmé : Qarib ne le traite pas.", "lignes");
                default: throw new RegleMetierException("Le serveur central a refusé la réponse.");
            }
        }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } m) { return new(ResultatReponseComplementQarib.CentralIndisponible, null, m); }
    }

    private async Task<IReadOnlyList<LigneReponseCentrale>> ControlerLignesAsync(IReadOnlyList<LigneReponseCentrale>? lignes, CancellationToken ct)
    {
        if (lignes is null or { Count: 0 }) throw new RegleMetierException("Désignez au moins un produit à mettre de côté.", "lignes");
        if (lignes.Count > RegleComplementQarib.LignesReponseMax) throw new RegleMetierException($"Au plus {RegleComplementQarib.LignesReponseMax} lignes.", "lignes");
        if (lignes.Select(l => l.Ligne).Distinct().Count() != lignes.Count) throw new RegleMetierException("Une ligne ne figure qu'une fois.", "lignes");
        foreach (var l in lignes)
        {
            if (l.Ligne is < 0 or > 99) throw new RegleMetierException("Ligne invalide.", "lignes");
            if (l.ProduitId <= 0) throw new RegleMetierException("Produit invalide.", "lignes");
            if (!RegleComplementQarib.PrixValide(l.Prix)) throw new RegleMetierException($"Prix de 0 à {RegleComplementQarib.PrixMax.ToString("0.##", CultureInfo.InvariantCulture)} DA, deux décimales au plus.", "lignes");
        }
        var lues = await classes.LireAsync(lignes.Select(l => l.ProduitId).Distinct().ToList(), ct);
        if (lues.Count != lignes.Select(l => l.ProduitId).Distinct().Count()) throw new RegleMetierException("Un produit désigné est introuvable dans le catalogue.", "lignes");
        if (lues.Any(p => RegleQarib.PsychotropeOuSensible(p.Classe, p.Sensible)))
            throw new RegleMetierException("Un produit psychotrope ou sensible ne peut pas être confirmé : Qarib ne le traite pas.", "lignes");
        // Prix annoncé au patient SHP INCLUS (décision du titulaire du 2026-12-05) : le prix saisi est hors SHP, le SHP du produit est ajouté ici
        var classeDe = lues.ToDictionary(p => p.Id, p => p.Classe);
        return lignes.Select(l => l with { Prix = l.Prix + Pharma.Domain.Achats.RegleShp.ParBoite(classeDe[l.ProduitId]) }).ToList();
    }
}

/// <summary>
/// Lecture du QR d'activation présenté par le patient (droit « patients.activer ») : le jeton est envoyé au central, qui rend le prénom et les 4 derniers
/// chiffres du téléphone (jamais le numéro entier). Le vendeur ne voit que cela. Le jeton reste en mémoire (billet opaque rendu au poste).
/// </summary>
public sealed class LireActivationQarib(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, BilletsActivationQarib billets, IPermissionService droits,
    IHorloge horloge)
{
    public const string RefusForme = "Ce code n'est pas un code d'activation Tracodex Qarib : scannez de nouveau le QR du patient.";

    public async Task<ResultatLectureActivationQarib> ExecuterAsync(string? qr, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsActiver, "activer un compte Tracodex Qarib", ct);
        if (RegleComplementQarib.JetonDuQr(qr) is not { } jeton) throw new RegleMetierException(RefusForme, "qr");
        if (await OutilsComplementQarib.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(null, CentralVitrine.NonActivee);
        ActivationLueCentrale r;
        try { r = await client.LireActivationAsync(adresse, jeton, utilisateurId, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } m) { return new(null, m); }
        if (r.Statut != "ok") throw new RegleMetierException(Message(r.Statut), "qr");
        if (RegleQarib.TexteAffichable(r.Prenom, 60) is not { } prenom || !RegleComplementQarib.QuatreDerniersValides(r.QuatreDerniers)) return new(null, CentralVitrine.Injoignable);
        return new(new ActivationLueQarib(billets.Emettre(jeton, utilisateurId), prenom, r.QuatreDerniers!), null);
    }

    internal static string Message(string? statut) => statut switch
    {
        "code_expire" => "Ce code a expiré : le patient doit en demander un nouveau dans l'application.",
        "code_utilise" => "Ce code a déjà été utilisé.",
        "compte_non_activable" => "Ce compte ne peut pas être activé (déjà actif, suspendu ou clos).",
        "ferme" => "Tracodex Qarib n'est pas ouvert pour le moment.",
        _ => "Code d'activation inconnu : scannez de nouveau le QR du patient."
    };
}

/// <summary>
/// Décision du vendeur (droit « patients.activer ») : confirmer ou refuser l'activation. Refus : le billet est simplement oublié, rien ne part au
/// central. Confirmation : envoyée au central ; billet gardé si le central ne répond pas (le vendeur peut réessayer). Journal « patient_activation_compte »
/// : décision seulement, ni prénom, ni jeton, ni téléphone.
/// </summary>
public sealed class DeciderActivationQarib(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, BilletsActivationQarib billets, IJournal journal,
    IPermissionService droits, IHorloge horloge)
{
    public const string Action = "patient_activation_compte";
    public const string RefusBillet = "Ce code a expiré ou ne vous appartient pas : scannez de nouveau le QR du patient.";

    public async Task<ResultatDecisionActivationQarib> ExecuterAsync(string? activationId, bool accepte, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsActiver, "activer un compte Tracodex Qarib", ct);
        if (billets.Lire(activationId, utilisateurId) is not { } jeton) throw new RegleMetierException(RefusBillet, "activationId");
        if (!accepte)
        {
            billets.Retirer(activationId!);
            await journal.EcrireAsync(utilisateurId, Action, "patient_activation", null, new Dictionary<string, object?> { ["decision"] = "refuse" }, Permissions.PatientsActiver, ct);
            return new(ResultatDecisionActivationQarib.Ok);
        }
        if (await OutilsComplementQarib.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse)
            return new(ResultatDecisionActivationQarib.CentralIndisponible, CentralVitrine.NonActivee);
        ResultatActivationCentral r;
        try { r = await client.ConfirmerActivationAsync(adresse, jeton, utilisateurId, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } m) { return new(ResultatDecisionActivationQarib.CentralIndisponible, m); }
        if (r.Statut != "ok")
        {
            billets.Retirer(activationId!);
            throw new RegleMetierException(LireActivationQarib.Message(r.Statut));
        }
        billets.Retirer(activationId!);
        await journal.EcrireAsync(utilisateurId, Action, "patient_activation", null, new Dictionary<string, object?> { ["decision"] = "accepte" }, Permissions.PatientsActiver, ct);
        return new(ResultatDecisionActivationQarib.Ok);
    }
}
