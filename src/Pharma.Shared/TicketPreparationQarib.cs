using System.Globalization;

namespace Pharma.Shared;

/// <summary>Ligne du ticket de préparation : produit et quantité. Jamais de prix : Qarib ne donne aucun prix (décision du titulaire du 2026-12-13).</summary>
public sealed record LigneTicketPreparationQarib(string Produit, int Quantite);

/// <summary>
/// Ticket de préparation Tracodex Qarib, glissé dans le sachet préparé pour un patient (2026-12-05, sans prix depuis le 2026-12-13). Contenu STRICT : titre
/// « Tracodex Qarib · Mis de côté », officine, prénom du patient, n° de dossier court, code de retrait PARTIELLEMENT masqué (4 derniers caractères seulement),
/// lignes (produit, quantité), date limite de la mise de côté et la mention « sans prix ni engagement ». Aucun prix, aucun total. Aucune autre donnée de santé :
/// ni médecin, ni photo, ni nom, ni téléphone. Le code complet n'existe pas au poste (le central ne garde que la fin).
/// Construit ici (règle pure, testée) ; imprimé par <c>ImprimanteTickets</c> sur l'imprimante de tickets du poste.
/// </summary>
public sealed record TicketPreparationQarib(string Officine, string? Prenom, string Dossier, string? CodeFin, DateTime LimiteLocale, IReadOnlyList<LigneTicketPreparationQarib> Lignes)
{
    public const string Titre = "Tracodex Qarib · Mis de côté";
    public const string TexteCodeAbsent = "Code : sur le téléphone du patient";
    /// <summary>Mise de côté sans prix, sans paiement, sans obligation (2026-12-13) : la délivrance et le prix se décident au comptoir.</summary>
    public const string MentionSansEngagement = "Sans prix ni engagement : délivrance et prix décidés au comptoir.";
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>« **** AB12 » : quatre caractères masqués, puis les quatre derniers du code ; sans fin connue, aucune lettre du code n'est inventée.</summary>
    public string CodeMasque => CodeFin is { Length: 4 } ? $"Code : **** {CodeFin}" : TexteCodeAbsent;

    public string Limite => $"Mis de côté jusqu'au {LimiteLocale.ToString("dd/MM/yyyy HH:mm", Fr)}";

    /// <summary>N° de dossier court (les 6 derniers caractères de l'identifiant du dossier, en majuscules), le même que sur l'écran de l'ordonnance.</summary>
    public static string NumeroCourt(string dossierId) => dossierId.Length <= 6 ? dossierId.ToUpperInvariant() : dossierId[^6..].ToUpperInvariant();

    /// <summary>Texte intégral du ticket, ligne par ligne (aperçu, essais et contrôle du contenu) : exactement ce que la mise en page imprime, sans autre ligne.</summary>
    public IReadOnlyList<string> Textes()
    {
        var t = new List<string> { Titre, Officine, "", Prenom is { Length: > 0 } p ? $"Patient : {p}" : "Patient", $"Dossier n° {Dossier}", CodeMasque, "" };
        foreach (var l in Lignes) t.Add($"{l.Quantite} × {l.Produit}");
        t.Add("");
        t.Add(Limite);
        t.Add(MentionSansEngagement);
        return t;
    }
}
