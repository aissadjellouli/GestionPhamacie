using Pharma.Domain.Commun;

namespace Pharma.Domain.Ventes;

/// <summary>
/// Chèque reçu d'un client (script 258, décisions du titulaire du 2026-12-16) : n°, banque, date portée sur le chèque et tireur
/// (titulaire du compte qui signe), obligatoires avec la fiche patient pour tout paiement par chèque, à la vente comme pour
/// l'encaissement d'une dette.
/// </summary>
public sealed record ChequeClient(string Numero, string Banque, DateOnly Date, string Tireur)
{
    public const string ChampNumero = "cheque_numero";
    public const string ChampBanque = "cheque_banque";
    public const string ChampDate = "cheque_date";
    public const string ChampTireur = "cheque_tireur";

    /// <summary>Contrôle de la saisie : champs obligatoires, longueurs de la base (30, 80, 120 caractères).</summary>
    public static ChequeClient Verifier(string? numero, string? banque, DateOnly? date, string? tireur)
    {
        var n = Texte(numero, 30, ChampNumero, "le n° du chèque");
        var b = Texte(banque, 80, ChampBanque, "la banque du chèque");
        if (date is not { } d) throw new RegleMetierException("Chèque : saisissez la date portée sur le chèque.", ChampDate);
        var t = Texte(tireur, 120, ChampTireur, "le tireur (titulaire du compte qui signe le chèque)");
        return new ChequeClient(n, b, d, t);
    }

    /// <summary>
    /// Vente : chèque contrôlé seulement si l'employé en a saisi un. Rien de saisi = aucun chèque ; Encaisser l'exige alors seulement
    /// s'il reste à payer par chèque (tiers payant à 100 % ou avoir qui couvre tout : aucun chèque remis).
    /// </summary>
    public static ChequeClient? VerifierSiSaisi(string? numero, string? banque, DateOnly? date, string? tireur) =>
        string.IsNullOrWhiteSpace(numero) && string.IsNullOrWhiteSpace(banque) && string.IsNullOrWhiteSpace(tireur)
            ? null : Verifier(numero, banque, date, tireur);

    /// <summary>Paiement par chèque : la fiche patient est exigée (en cas d'impayé, la dette lui revient).</summary>
    public static void ExigerPatient(long? patientId)
    {
        if (patientId is null)
            throw new RegleMetierException("Paiement par chèque : choisissez la fiche du patient (en cas d’impayé, la dette lui revient).", "patient");
    }

    private static string Texte(string? valeur, int max, string champ, string quoi)
    {
        var v = valeur?.Trim();
        if (string.IsNullOrEmpty(v)) throw new RegleMetierException($"Chèque : saisissez {quoi}.", champ);
        if (v.Length > max) throw new RegleMetierException($"Chèque : {quoi} dépasse {max} caractères.", champ);
        return v;
    }
}

/// <summary>
/// Chèque revenu impayé (script 258) : déclaré seulement sur un chèque remis en banque, une fois. Le montant redevient une dette du
/// patient, rattachée aux ventes que le chèque payait ; montant et frais sortent du compte bancaire de la remise à la date du rejet.
/// </summary>
public static class RegleChequeImpaye
{
    public const string Action = "cheque_impaye";
    public const string TypeCredit = "cheque_impaye";
    /// <summary>Alerte au titulaire à partir de ce nombre d'impayés pour un même patient.</summary>
    public const int AlerteImpayesPatient = 2;

    public static (string Motif, decimal Frais) Verifier(DateOnly dateRejet, DateOnly dateRemise, DateOnly aujourdhui, decimal frais, string? motif)
    {
        if (dateRejet < dateRemise)
            throw new RegleMetierException($"Le rejet ne peut pas précéder la remise en banque du {dateRemise:dd/MM/yyyy}.", "date_rejet");
        if (dateRejet > aujourdhui) throw new RegleMetierException("La date du rejet ne peut pas être dans le futur.", "date_rejet");
        if (frais < 0) throw new RegleMetierException("Les frais bancaires ne peuvent pas être négatifs.", "frais");
        var m = motif?.Trim();
        if (string.IsNullOrEmpty(m)) throw new RegleMetierException("Saisissez le motif du rejet (ex. : sans provision).", "motif");
        if (m.Length > 300) throw new RegleMetierException("Le motif du rejet dépasse 300 caractères.", "motif");
        return (m, frais);
    }

    /// <summary>
    /// Ventes auxquelles la dette se rattache : la vente payée par le chèque ; pour un encaissement de dette, les ventes que ce
    /// règlement a soldées (le surplus non imputé reste une dette du patient, répartie sur ses ventes les plus anciennes).
    /// </summary>
    public static IReadOnlyList<(long VenteId, decimal Montant)> Rattacher(decimal montant, long? venteId, IReadOnlyList<(long VenteId, decimal Montant)> imputations)
    {
        if (venteId is { } v) return [(v, montant)];
        var reste = montant;
        var parts = new List<(long, decimal)>();
        foreach (var (vente, part) in imputations)
        {
            if (reste <= 0) break;
            var p = Math.Min(part, reste);
            if (p > 0) parts.Add((vente, p));
            reste -= p;
        }
        return parts;
    }
}
