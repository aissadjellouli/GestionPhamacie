namespace Pharma.Application.Patients.Qarib;

/// <summary>
/// Règles pures de la réception locale des ordonnances Qarib (plan docs/taches/2026-12-01-application-patient/plan-p1-p2.md, T1 à T17, D1 à D14).
/// </summary>
public static class RegleQarib
{
    /// <summary>Validité d'une réservation par défaut : 24 h (décision Q2 du plan) ; réglable de 2 h à 48 h.</summary>
    public const int DelaiRetraitDefautMinutes = 1440, DelaiRetraitMinMinutes = 120, DelaiRetraitMaxMinutes = 2880;
    public const int ReserveMax = 999;
    /// <summary>Une photo n'est jamais gardée plus de 7 jours (plan, § 8) : contrôlé aussi par la base (ck_patient_ordonnance_locale_7_jours).</summary>
    public const int EffacementMaxJours = 7;
    /// <summary>Durée d'une prise (verrou) par un pharmacien : 15 minutes, renouvelable. À VÉRIFIER avec le titulaire (non fixée par le plan).</summary>
    public const int PriseMinutes = 15;
    public const int CommentaireSignalementMax = 500;
    /// <summary>Lignes désignées dans un jugement : au plus 60 (ordonnance de 4 pages).</summary>
    public const int LignesMax = 60;
    public const int QuantiteMax = 999;

    public const string Conforme = "conforme", NonConforme = "non_conforme";
    public const string EtatAJuger = "a_juger", EtatPrise = "prise", EtatConforme = "jugee_conforme", EtatEffacee = "effacee";

    public const string MotifIllisible = "illisible", MotifExpiree = "expiree", MotifIncomplete = "incomplete", MotifPsychotrope = "psychotrope_sensible",
        MotifFalsification = "falsification";

    /// <summary>Motifs de non-conformité (T4). « Illisible » n'est pas compté contre le patient (T14), les quatre autres le sont.</summary>
    public static readonly IReadOnlyList<string> MotifsRefus = [MotifIllisible, MotifExpiree, MotifIncomplete, MotifPsychotrope, MotifFalsification];
    public static bool MotifCompte(string motif) => motif != MotifIllisible;

    /// <summary>Motifs d'un signalement (liste fermée, D11).</summary>
    public static readonly IReadOnlyList<string> MotifsSignalement = ["falsification", "trafic", "usurpation", "autre"];
    public static readonly IReadOnlyList<string> Etats = [EtatAJuger, EtatPrise, EtatConforme, EtatEffacee];

    public static bool DossierIdValide(string? id) => id is { Length: >= 1 and <= 64 } && id.All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-');
    public static bool CleIdValide(string? id) => id is { Length: 16 } && id.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
    public static bool EmpreinteValide(string? e) => e is { Length: 64 } && e.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>Texte affiché (pseudonyme, prénom) : 1 à <paramref name="max"/> caractères, sans balise ni caractère de contrôle, espaces normalisés.</summary>
    public static string? TexteAffichable(string? t, int max)
    {
        if (t is null) return null;
        var n = string.Join(' ', t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return n.Length >= 1 && n.Length <= max && !n.Any(c => char.IsControl(c) || c is '<' or '>') ? n : null;
    }

    /// <summary>
    /// Produit psychotrope ou sensible (décision D6) : colonne <c>produit.classe</c> du catalogue égale à « psychotrope » ou « stupefiant »
    /// (registre des psychotropes), ou colonne <c>produit.sensible</c> vraie (produit sensible, même repère que les exclusions du réseau d'officines).
    /// </summary>
    public static bool PsychotropeOuSensible(string classe, bool sensible) => sensible || classe is "psychotrope" or "stupefiant";

    /// <summary>
    /// Produit que Qarib peut chercher SANS ordonnance (décision du titulaire du 2026-12-13, rôle de Qarib : un produit que la loi autorise sans
    /// ordonnance). La liste officielle n'existe pas encore [À VÉRIFIER liste officielle] : en attendant, le filtre le plus prudent — classe « libre »
    /// (ni liste I, ni liste II, ni psychotrope, ni stupéfiant), NON remboursable et NON sensible. Tout autre produit exige une ordonnance.
    /// </summary>
    public static bool ProduitSansOrdonnanceAutorise(string classe, bool remboursable, bool sensible) => classe == "libre" && !remboursable && !sensible;

    /// <summary>Délai de retrait valable : 2 h à 48 h.</summary>
    public static bool DelaiRetraitValide(int minutes) => minutes is >= DelaiRetraitMinMinutes and <= DelaiRetraitMaxMinutes;

    /// <summary>
    /// Demande reçue du central contrôlée avant rangement : forme de tous les champs, échéance d'effacement au plus 7 jours après la réception.
    /// Rend la demande prête à ranger, ou le motif du refus (une demande douteuse n'est jamais rangée).
    /// </summary>
    public static (DemandeRecue? Demande, string? Refus) ControlerDemande(DemandeCentrale c, byte[] enveloppe, DateTime maintenantUtc)
    {
        if (!DossierIdValide(c.DossierId)) return (null, "dossier");
        if (c.RangChoix is < 1 or > 3) return (null, "rang");
        if (!CleIdValide(c.CleId)) return (null, "cle");
        if (TexteAffichable(c.Pseudonyme, 64) is not { } pseudo) return (null, "pseudonyme");
        if (TexteAffichable(c.Prenom, 60) is not { } prenom) return (null, "prenom");
        if (!EmpreinteValide(c.EmpreinteHex)) return (null, "empreinte");
        if (enveloppe.Length < EnveloppeQarib.TailleMin || enveloppe.Length != c.TailleOctets || enveloppe.Length > 40_000_000) return (null, "taille");
        if (c.EffacerAvantUtc <= maintenantUtc || c.EffacerAvantUtc - maintenantUtc > TimeSpan.FromDays(EffacementMaxJours)) return (null, "effacement");
        return (new DemandeRecue(c.DossierId, c.RangChoix, c.CleId, pseudo, prenom, enveloppe, c.EmpreinteHex, maintenantUtc, c.EffacerAvantUtc, c.EcheanceReponseUtc), null);
    }
}
