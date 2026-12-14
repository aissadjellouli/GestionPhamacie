using System.Collections.Concurrent;

namespace Pharma.Application.Commun;

/// <summary>
/// Carnet automatisé des opérations (loi 18-07 art. 41 bis 3, rédaction de la loi 25-11 ; script officine 252). Le motif d'une
/// opération est un code du référentiel journal_motif : déduit de l'action par la base (journal_motif_regle), ou donné par l'écran
/// pour une consultation (comptoir, fichier, factures…). Il n'est jamais saisi à chaque opération.
/// </summary>
public static class MotifsCarnet
{
    public const string Delivrance = "delivrance", TiersPayant = "tiers_payant", Registre = "registre_psychotropes",
        FacturationFiscal = "facturation_fiscal", Credits = "credits", CommunicationPatient = "communication_patient",
        GestionPatients = "gestion_patients", ProtectionDonnees = "protection_donnees";

    /// <summary>Écrans d'où un patient est choisi ou sa fiche ouverte, et motif correspondant (liste fermée : rien d'autre n'est gardé).</summary>
    public static readonly IReadOnlyDictionary<string, string> Contextes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["caisse"] = Delivrance,
        ["attente"] = Delivrance,
        ["factures"] = FacturationFiscal,
        ["fichier"] = GestionPatients,
        ["fiche"] = GestionPatients,
        ["contact"] = GestionPatients,
        ["recherche"] = GestionPatients,
        ["registre"] = Registre,
        ["credits"] = Credits,
        ["tiers_payant"] = TiersPayant,
        ["droits_personnes"] = ProtectionDonnees,
    };

    /// <summary>Contexte reconnu (forme canonique) ou « autre ».</summary>
    public static string Contexte(string? contexte) =>
        contexte?.Trim().ToLowerInvariant() is { } c && Contextes.ContainsKey(c) ? c : "autre";

    /// <summary>Motif d'un contexte ; null (motif déduit de l'action par la base) pour un contexte inconnu.</summary>
    public static string? Motif(string contexte) => Contextes.GetValueOrDefault(contexte);
}

/// <summary>Actions du carnet ajoutées par le lot « loi 25-11 » (consultations et exports nominatifs).</summary>
public static class ActionsCarnet
{
    public const string FicheOuverte = "patient_fiche_ouverte";
    public const string PatientChoisi = "patient_choisi";
    public const string FichierConsulte = "patients_fichier_consulte";
    public const string AvoirConsulte = "patient_avoir_consulte";
    public const string DroitsChifaConsultes = "droits_chifa_suivi_consulte";
    public const string CreditsConsultes = "credits_consultes";
    public const string RegistreConsulte = "registre_consulte";
    public const string ForcagesConsultes = "forcages_psychotropes_consultes";
    public const string JournalConsulte = "journal_actions_consulte";
    public const string ExportNominatif = "export_nominatif";
    // Second volet (script 253) : recherche de médecins, liste des patients en crédit, suivi des dettes, créations et scans, carnet
    public const string MedecinsConsultes = "medecins_consultes";
    public const string PatientsCreditConsultes = "patients_credit_consultes";
    public const string SuiviDettesConsulte = "suivi_dettes_consulte";
    public const string MedecinCree = "medecin_cree";
    public const string OrdonnanceScannee = "ordonnance_scannee";
    public const string CarnetConsulte = "carnet_consulte";
    public const string CarnetExtrait = "carnet_extrait";
    public const string PurgeConservation = "purge_conservation";

    /// <summary>Exports nominatifs reconnus (type → libellé) ; un type inconnu est refusé.</summary>
    public static readonly IReadOnlyDictionary<string, string> TypesExport = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["bordereau_chifa"] = "Bordereau Chifa (PDF)",
        ["releve_credit"] = "Relevé de crédit d’un patient (PDF)",
        ["recu_credit"] = "Reçu de règlement de crédit (PDF)",
        ["reprise_rapport"] = "Rapport de reprise ou rejets (PDF, CSV)",
        // Script 253 (E12) : ticket portant un nom (« remis à », « pour ») et facture au nom d'un client, à chaque édition (réimpression signalée)
        ["ticket"] = "Ticket de caisse nominatif",
        ["facture_client"] = "Facture au nom d’un client (PDF)",
    };
}

/// <summary>
/// Carnet (script 253, E12) : chaque édition d'un ticket ou d'une facture qui porte un nom est inscrite (« export_nominatif », type ticket ou
/// facture_client, document visé par table_cible et identifiant) ; « reimpression » : le même document a déjà été édité (trace antérieure).
/// Jamais le nom. Aucune trace pour un ticket sans nom.
/// </summary>
public sealed class TraceDocumentNominatif(IJournal journal, IJournalLecture lecture)
{
    public async Task NoterAsync(long utilisateurId, string type, string table, long id, int tailleOctets, CancellationToken ct = default)
    {
        if (!ActionsCarnet.TypesExport.ContainsKey(type)) throw new ArgumentException($"Type d'export nominatif inconnu : {type}", nameof(type));
        var deja = await lecture.ExisteAsync(ActionsCarnet.ExportNominatif, table, id, ct);
        await journal.EcrireAsync(utilisateurId, ActionsCarnet.ExportNominatif, table, id, new Dictionary<string, object?>
            { ["type"] = type, ["reimpression"] = deja, ["taille_octets"] = tailleOctets }, null, ct);
    }
}

/// <summary>Nom du poste de l'employé pour la requête en cours (jeton de connexion) ; null hors d'une requête.</summary>
public interface IPosteCourant
{
    string? Nom { get; }
}

/// <summary>
/// Évite une trace en double quand un écran est rafraîchi : la même consultation (employé, action, objet, page, filtres) n'est
/// écrite qu'une fois par fenêtre de 60 secondes. Mémoire bornée (purge des clés expirées au-delà de 2 000 clés).
/// </summary>
public sealed class AntiDoublonTraces(Func<DateTime>? horloge = null)
{
    public static readonly TimeSpan Fenetre = TimeSpan.FromSeconds(60);
    private const int Purge = 2_000;
    private readonly ConcurrentDictionary<string, DateTime> vues = new(StringComparer.Ordinal);

    private DateTime Maintenant => horloge?.Invoke() ?? DateTime.UtcNow;

    /// <summary>Vrai si la trace doit être écrite (première fois dans la fenêtre) ; la clé est alors retenue.</summary>
    public bool Ecrire(string cle)
    {
        var maintenant = Maintenant;
        if (vues.Count > Purge)
            foreach (var (k, v) in vues)
                if (maintenant - v >= Fenetre) vues.TryRemove(k, out _);
        var ecrire = true;
        vues.AddOrUpdate(cle, maintenant, (_, avant) =>
        {
            if (maintenant - avant < Fenetre) { ecrire = false; return avant; }
            return maintenant;
        });
        return ecrire;
    }

    /// <summary>Oublie une clé (trace non écrite à cause d'une erreur : elle sera retentée).</summary>
    public void Oublier(string cle) => vues.TryRemove(cle, out _);
}

/// <summary>
/// Trace d'une consultation au carnet (journal_audit) : écriture légère d'une ligne, jamais deux fois pour le même rafraîchissement ;
/// aucun nom ni texte cherché, seulement des identifiants, des filtres fermés et le n° de page.
/// </summary>
public sealed class TraceConsultation(IJournal journal, AntiDoublonTraces doublons)
{
    public async Task NoterAsync(long utilisateurId, string action, string? tableCible, long? enregistrementId,
        IReadOnlyDictionary<string, object?> details, string? permission, string? motif, CancellationToken ct = default, string? discriminant = null)
    {
        // discriminant : ce qui distingue deux consultations sans être gardé au journal (texte cherché : seulement son empreinte, en mémoire)
        var cle = $"{utilisateurId}|{action}|{tableCible}|{enregistrementId}|{motif}|" +
                  string.Join(";", details.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => $"{d.Key}={d.Value}")) +
                  (discriminant is null ? "" : "|" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(discriminant)))[..16]);
        if (!doublons.Ecrire(cle)) return;
        try
        {
            await journal.EcrireAvecMotifAsync(utilisateurId, action, tableCible, enregistrementId, details, permission, motif, ct);
        }
        catch
        {
            doublons.Oublier(cle);
            throw;
        }
    }
}

/// <summary>Résultat de journal_audit_verifier() : rupture vide si la chaîne du journal des actions est intacte.</summary>
public sealed record EtatChaineCarnet(long Lignes, long DernierRang, long? RangRupture, long? IdRupture, string? Motif, long NonChainees);

/// <summary>Chaînage différé et vérification du journal des actions (script 252).</summary>
public interface ICarnetDepot
{
    /// <summary>Chaîne au plus <paramref name="max"/> lignes validées non chaînées ; <paramref name="complet"/> : depuis le début (nuit).</summary>
    Task<int> ChainerAsync(int max, bool complet, CancellationToken ct = default);
    Task<EtatChaineCarnet> VerifierAsync(CancellationToken ct = default);
}

/// <summary>
/// Passage de nuit du carnet : chaîne toutes les lignes restantes, vérifie la chaîne ; une rupture (ou des lignes de plus d'un jour
/// restées hors chaîne) est inscrite au journal (action « carnet_rupture », sans donnée personnelle) et signalée au titulaire en urgence.
/// </summary>
public sealed class VerifierCarnet(ICarnetDepot depot, IJournal journal, Notifications.IAlertesTitulaire? alertes = null)
{
    public async Task<EtatChaineCarnet> ExecuterAsync(CancellationToken ct = default)
    {
        for (var i = 0; i < 100 && await depot.ChainerAsync(50_000, true, ct) > 0; i++) { }
        var etat = await depot.VerifierAsync(ct);
        if (etat.RangRupture is null && etat.NonChainees == 0) return etat;
        await journal.EcrireSansUtilisateurAsync("carnet_rupture", "journal_audit", etat.IdRupture, new Dictionary<string, object?>
            { ["rang"] = etat.RangRupture, ["motif"] = etat.Motif, ["non_chainees"] = etat.NonChainees }, ct);
        if (alertes is not null)
            await alertes.SecuriteAsync(etat.RangRupture is { } r
                ? $"Intégrité : le journal des actions (carnet des opérations) est rompu (rang {r}, {etat.Motif}). Ne rien corriger, prévenir l'éditeur."
                : $"Intégrité : {etat.NonChainees} ligne(s) du journal des actions de plus d'un jour ne sont pas chaînées. Prévenir l'éditeur.", urgent: true, ct);
        return etat;
    }
}
