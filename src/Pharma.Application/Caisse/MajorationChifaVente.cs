namespace Pharma.Application.Caisse;

// ---- Majoration et FAE Chifa calculés à l'encaissement (décision du titulaire du 2026-12-01, script 203) ----

/// <summary>Indicateurs d'un produit pour la majoration Chifa (nomenclature CNAS, Administration › Nomenclature CNAS et majoration).</summary>
public sealed record IndicateursMajorationChifa(bool Majorable20, bool Exclu10);

/// <summary>
/// Indicateurs de majoration des produits d'une vente. Code CNAS d'un produit : code du volet de la ligne s'il y en a un (le code produit du
/// QR est le n° CNAS), sinon code associé à la main (chifa_code_produit), sinon seul code CNAS dont la correspondance au n° d'enregistrement
/// du produit est sûre (DCI, marque et dosage, sans autre code CNAS pour ce n°). Produit sans code : ni majorable ni exclu (absent du
/// dictionnaire).
/// </summary>
public interface IIndicateursMajorationChifa
{
    Task<IReadOnlyDictionary<long, IndicateursMajorationChifa>> ProduitsAsync(IReadOnlyCollection<long> produitIds,
        IReadOnlyDictionary<long, string> codesVolet, CancellationToken ct = default);
}

/// <summary>
/// Majoration et FAE Chifa d'un aperçu de vente : type retenu (local_20, dix, aucune) et son libellé, montant retenu, montants 20 % et 10 %
/// (null : 10 % impossible), 10 % demandée par le vendeur, message de comparaison, FAE ; DuParLaCaisse = part de l'organisme + majoration + FAE.
/// </summary>
public sealed record MajorationChifaApercu(string Code, string Libelle, decimal Montant, decimal Montant20, decimal? Montant10, bool DixDemandee,
    string? Message, decimal Fae, decimal DuParLaCaisse);

public static class LibelleMajorationChifa
{
    public static string De(string code) => code switch
    {
        Pharma.Domain.Ventes.RegleMajorationChifa.CodeLocal20 => "Majoration 20 % produit local",
        Pharma.Domain.Ventes.RegleMajorationChifa.CodeDix => "Majoration 10 %",
        _ => "Aucune majoration"
    };
}
