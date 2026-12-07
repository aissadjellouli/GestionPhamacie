using System.Globalization;
using Pharma.Shared;

namespace Pharma.Desktop.Services;

/// <summary>
/// Tracodex Qarib au poste (étape « Ordonnance et réservation », lots E1 et E3) : règles d'affichage sans réseau ni interface, testées à part.
/// États de la file, motifs de refus et de signalement (listes fermées de l'API locale), compte à rebours, pastille de la barre d'état,
/// contrôle de la saisie des lignes. Aucune donnée de santé : un pseudonyme (« Patient 4F2A ») et un prénom seulement.
/// </summary>
public static class RegleQaribPoste
{
    public const string EtatAJuger = "a_juger", EtatPrise = "prise", EtatConforme = "jugee_conforme", EtatEffacee = "effacee";

    /// <summary>Écran de la file ; la pastille de la barre d'état l'ouvre.</summary>
    public const string Lien = "patients/qarib";

    /// <summary>Numéro court d'une demande dans la file : les 6 derniers caractères du dossier, en majuscules (le pseudonyme du patient reste « Patient 4F2A »).</summary>
    public static string NumeroCourt(string dossierId) => TicketPreparationQarib.NumeroCourt(dossierId);

    /// <summary>Un seul pharmacien à la fois ouvre la photo (verrou de 15 minutes côté serveur).</summary>
    public const int PriseMinutes = 15;

    public const int CommentaireMax = 500, LignesMax = 60, QuantiteMax = 999;

    /// <summary>États de la file (filtre « état ») : valeur de l'API locale et libellé.</summary>
    public static readonly IReadOnlyList<(string Id, string Libelle)> Etats =
    [
        (EtatAJuger, "À juger"), (EtatPrise, "En cours chez un pharmacien"), (EtatConforme, "Jugée conforme"), (EtatEffacee, "Effacée")
    ];

    public static string LibelleEtat(string etat) => Etats.FirstOrDefault(e => e.Id == etat).Libelle ?? etat;

    /// <summary>Classe de pastille de la charte pour un état.</summary>
    public static string ClasseEtat(string etat) => etat switch
    {
        EtatAJuger => "attention",
        EtatPrise => "info",
        EtatConforme => "ok",
        _ => "neutre"
    };

    /// <summary>Motif d'un refus (T4) ; Compte : compté contre le patient (T14), faux seulement pour « illisible ».</summary>
    public sealed record Motif(string Id, string Libelle, string Aide, bool Compte);

    /// <summary>Motifs de non-conformité : mêmes valeurs que l'API locale (liste fermée).</summary>
    public static readonly IReadOnlyList<Motif> MotifsRefus =
    [
        new("illisible", "Illisible", "Non compté contre le patient : il peut renvoyer une photo à la même officine.", false),
        new("expiree", "Expirée", "Compté contre le patient. La photo est effacée.", true),
        new("incomplete", "Incomplète", "Compté contre le patient. La photo est effacée.", true),
        new("psychotrope_sensible", "Psychotrope ou produit sensible", "Qarib ne traite pas ces ordonnances : refus compté, photo effacée tout de suite, rien n’est transmis.", true),
        new("falsification", "Suspicion de falsification", "Compté contre le patient. Pensez à signaler l’ordonnance : le compte est alors suspendu partout.", true)
    ];

    public const string MotifPsychotrope = "psychotrope_sensible";

    public static readonly IReadOnlyList<(string Id, string Libelle)> MotifsSignalement =
    [
        ("falsification", "Falsification"), ("trafic", "Trafic"), ("usurpation", "Usurpation d’identité"), ("autre", "Autre motif")
    ];

    public static string LibelleMotif(string? id) =>
        id is null ? "" : MotifsRefus.FirstOrDefault(m => m.Id == id)?.Libelle ?? MotifsSignalement.FirstOrDefault(m => m.Id == id).Libelle ?? id;

    public static bool MotifCompte(string? id) => MotifsRefus.FirstOrDefault(m => m.Id == id)?.Compte ?? false;

    /// <summary>Demande qu'un pharmacien peut prendre : à juger, ou prise dont le verrou est échu.</summary>
    public static bool Prenable(DemandeQaribDto d, DateTimeOffset maintenant) =>
        d.Etat == EtatAJuger || (d.Etat == EtatPrise && (d.PriseJusqua is null || d.PriseJusqua <= maintenant));

    /// <summary>Demande encore à traiter (pastille et compteur) : à juger ou prise.</summary>
    public static bool ATraiter(string etat) => etat is EtatAJuger or EtatPrise;

    /// <summary>
    /// Compte à rebours de l'échéance de réponse (T12 : 30 min en horaire d'ouverture). Niveau : null (large), « attention » (moins de 10 min),
    /// « urgent » (échue). Sans échéance : « — ».
    /// </summary>
    public static (string Texte, string? Niveau) CompteARebours(DateTimeOffset? echeance, DateTimeOffset maintenant)
    {
        if (echeance is not { } e) return ("—", null);
        var reste = e - maintenant;
        if (reste <= TimeSpan.Zero) return ("échue", "urgent");
        var minutes = (int)Math.Ceiling(reste.TotalMinutes);
        var texte = minutes >= 120 ? $"{minutes / 60} h {minutes % 60:00}" : minutes >= 60 ? $"1 h {minutes - 60:00}" : $"{minutes} min";
        return (texte, minutes <= 10 ? "attention" : null);
    }

    /// <summary>Pastille de la barre d'état : « 3 ordonnances Qarib à juger » ; null s'il n'y en a aucune.</summary>
    public static string? TextePastille(int aJuger) => aJuger switch
    {
        <= 0 => null,
        1 => "1 ordonnance Qarib à juger",
        _ => $"{aJuger} ordonnances Qarib à juger"
    };


    /// <summary>Une ligne en cours de saisie dans la désignation des produits.</summary>
    public sealed class LigneSaisie
    {
        public long ProduitId { get; init; }
        public string Nom { get; init; } = "";
        public string Detail { get; init; } = "";
        public string QuantiteTexte { get; set; } = "1";
        public bool EnStock { get; set; }
        public string PrixTexte { get; set; } = "";
        /// <summary>Stock LIBRE à la désignation (vendable moins ce qui est réservé pour des ordonnances, script 215).</summary>
        public int StockCatalogue { get; init; }
        /// <summary>Quantité déjà mise de côté pour d'autres ordonnances Qarib (affichée à côté du stock libre).</summary>
        public int StockReserve { get; init; }
    }

    /// <summary>Quantité saisie (entier de 1 à 999) ; null si invalide.</summary>
    public static int? Quantite(string? texte) =>
        int.TryParse(texte?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var q) && q is >= 1 and <= QuantiteMax ? q : null;

    /// <summary>
    /// Prix saisi (virgule ou point) ; vide : pas de prix (le serveur central prendra celui de l'officine). Faux : saisie invalide (négative,
    /// non numérique ou trop grande). Résultat (valide, prix).
    /// </summary>
    public static (bool Valide, decimal? Prix) Prix(string? texte)
    {
        if (string.IsNullOrWhiteSpace(texte)) return (true, null);
        var t = texte.Trim().Replace(',', '.').Replace(" ", "").Replace(" ", "").Replace(" ", "");
        return decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var p) && p is >= 0 and <= 100_000_000m ? (true, p) : (false, null);
    }

    /// <summary>
    /// Lignes prêtes à envoyer : au moins une ; chaque produit une seule fois (les quantités se cumulent à la saisie) ; quantité et prix valides.
    /// Rend le message de la première erreur, ou null.
    /// </summary>
    public static (List<LigneQaribRequete> Lignes, string? Erreur) Preparer(IReadOnlyList<LigneSaisie> saisies)
    {
        if (saisies.Count == 0) return ([], "Désignez au moins un produit.");
        if (saisies.Count > LignesMax) return ([], $"Au plus {LignesMax} lignes.");
        var lignes = new List<LigneQaribRequete>();
        foreach (var s in saisies)
        {
            if (Quantite(s.QuantiteTexte) is not { } q) return ([], $"{s.Nom} : quantité de 1 à {QuantiteMax}.");
            var (ok, prix) = Prix(s.PrixTexte);
            if (!ok) return ([], $"{s.Nom} : prix invalide.");
            lignes.Add(new LigneQaribRequete(s.ProduitId, q, s.EnStock, s.EnStock ? prix : null));
        }
        return (lignes, null);
    }

    /// <summary>Lignes que l'officine n'a pas : à compléter dans une autre officine (T6).</summary>
    public static int Manquantes(IEnumerable<LigneSaisie> lignes) => lignes.Count(l => !l.EnStock);

    /// <summary>Page de photo à afficher : 1 à n, bornée.</summary>
    public static int PageBornee(int page, int total) => total <= 0 ? 0 : Math.Clamp(page, 0, total - 1);

    /// <summary>Zoom de la photo : pas de 25 %, de 50 % à 300 %.</summary>
    public static int ZoomSuivant(int zoom, int sens) => Math.Clamp(zoom + (sens >= 0 ? 25 : -25), 50, 300);

    /// <summary>Rotation de la photo : quarts de tour dans le sens des aiguilles d'une montre (0, 90, 180, 270).</summary>
    public static int RotationSuivante(int degres, int sens) => ((degres + (sens >= 0 ? 90 : -90)) % 360 + 360) % 360;

    /// <summary>Texte du filigrane posé sur la photo (dissuade la capture d'écran) : pseudonyme du patient et nom du pharmacien.
    /// <paramref name="marque"/> : « Qarib » pour une ordonnance reçue par Tracodex Qarib, « Vente » pour l'ordonnance scannée d'une vente au comptoir.</summary>
    public static string Filigrane(string pseudonyme, string? pharmacien, string marque = "Qarib") =>
        string.IsNullOrWhiteSpace(pharmacien) ? $"{marque} · {pseudonyme}" : $"{marque} · {pseudonyme} · {pharmacien}";

    /// <summary>
    /// Message du bandeau d'état Qarib : l'officine n'accepte pas encore d'ordonnances (réglage coupé ou accord absent), ou prête. Le serveur
    /// central, lui, n'est pas lu ici : ses indisponibilités sont dites par le refus de chaque action.
    /// </summary>
    public static (string Texte, string? Niveau) EtatOfficine(EtatQaribDto e)
    {
        if (!e.Reglage.Accord) return ("L’accord du pharmacien titulaire manque : Tracodex Qarib ne reçoit pas d’ordonnances (Administration › Ordonnances Qarib).", "attention");
        if (e.Cle is null) return ("La clé Qarib de l’officine n’est pas créée : aucune photo ne peut être reçue (Administration › Ordonnances Qarib).", "attention");
        if (!e.Reglage.Active) return ("La réception des ordonnances est coupée pour cette officine (Administration › Ordonnances Qarib).", "attention");
        return ("La réception des ordonnances est ouverte.", null);
    }

    /// <summary>Le central ne répond pas ou n'est pas activé : message du refus de l'API locale reconnu, pour l'afficher comme un état et non comme une panne.</summary>
    public static bool CentralIndisponible(string? message) =>
        message is not null && (message.Contains("serveur central", StringComparison.OrdinalIgnoreCase) || message.Contains("synchronisation", StringComparison.OrdinalIgnoreCase));

    /// <summary>Texte de confirmation après un jugement (« Photo effacée, patient averti »).</summary>
    public static string MessageJugement(ResultatJugementQaribDto r, bool conforme) =>
        r.Message is { Length: > 0 } m ? m
        : conforme ? "Jugement enregistré : le serveur central a été prévenu."
        : r.PhotoEffacee ? "Photo effacée, patient averti." : "Refus enregistré, patient averti.";
}

/// <summary>
/// Saisie du réglage de l'officine (Administration › Ordonnances Qarib), gardée par l'écran d'une rubrique à l'autre et après un refus du serveur :
/// relue seulement après SON enregistrement réussi. Validité d'une réservation saisie en heures (2 à 48, virgule ou point), réserve en boîtes (vide :
/// stock minimum du produit, sinon 2).
/// </summary>
public sealed class SaisieQarib
{
    public bool Chargee { get; private set; }
    public bool Active { get; set; }
    public string DelaiHeures { get; set; } = "24";
    public string ReserveTexte { get; set; } = "";

    public void Charger(ReglageQaribDto r)
    {
        Active = r.Active;
        DelaiHeures = (r.DelaiRetraitMinutes / 60m).ToString("0.##", CultureInfo.GetCultureInfo("fr-FR"));
        ReserveTexte = r.ReserveBoites?.ToString(CultureInfo.InvariantCulture) ?? "";
        Chargee = true;
    }

    /// <summary>Requête prête, ou le message et le champ (data-champ) en cause.</summary>
    public (ReglageQaribRequete? Requete, string? Erreur, string? Champ) Valider()
    {
        var h = (DelaiHeures ?? "").Trim().Replace(',', '.');
        if (!decimal.TryParse(h, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var heures) || heures * 60 is < 120 or > 2880)
            return (null, "La validité d’une réservation est de 2 à 48 heures.", "delai");
        int? reserve = null;
        if (!string.IsNullOrWhiteSpace(ReserveTexte))
        {
            if (!int.TryParse(ReserveTexte.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var r) || r > 999)
                return (null, "La réserve est de 0 à 999 boîtes (vide : stock minimum du produit, sinon 2).", "reserve");
            reserve = r;
        }
        return (new ReglageQaribRequete(Active, (int)Math.Round(heures * 60m), reserve), null, null);
    }
}
