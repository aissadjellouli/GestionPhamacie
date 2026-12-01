using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;

namespace Pharma.Application.Chifa;

// ---- Nomenclature CNAS et indicateurs de majoration (décision du titulaire du 2026-12-01, scripts 203 à 205) ----

/// <summary>
/// Code de la liste des médicaments de la CNAS : libellés CNAS, correspondance avec la nomenclature nationale (n° d'enregistrement, niveau,
/// pays, laboratoire), produit du catalogue reconnu par ce code, statut déduit des factures étudiées, indicateurs de majoration et leur
/// validation. LienIncertain : fabriqué en Algérie, absent des factures, rapproché seulement par DCI et marque ou par la marque : pour
/// information, aucune action de majoration ; Candidats : produits du catalogue de ce n° d'enregistrement (3 au plus).
/// </summary>
public sealed record CodeCnas(string Code, string Nom, string? Dosage, string? Conditionnement, string? Forme, string? Dci, string? NumEnregistrement,
    string Niveau, string? Pays, long? ProduitId, string? Produit, string? StatutDeduit, bool Majorable20, bool Exclu10, bool AValider,
    string? ValidePar, DateTime? ValideLe, string? Laboratoire = null, bool LienIncertain = false, string? Candidats = null);

/// <summary>
/// Filtre : recherche (code, nom, DCI, n° d'enregistrement), laboratoire (nomenclature nationale) et état (a_valider par défaut, majorables,
/// exclus, lien_incertain, tous).
/// </summary>
public sealed record FiltreNomenclatureCnas(string? Recherche, string Etat = FiltreNomenclatureCnas.AValider, string? Laboratoire = null)
{
    public const string AValider = "a_valider";
    public const string Majorables = "majorables";
    public const string Exclus = "exclus";
    public const string LienIncertain = "lien_incertain";
    public const string Tous = "tous";
    public const int TexteMax = 60;

    public static string Lire(string? etat) => etat?.Trim().ToLowerInvariant() switch
    {
        Majorables => Majorables,
        Exclus => Exclus,
        LienIncertain => LienIncertain,
        Tous => Tous,
        _ => AValider
    };

    private static string? Texte(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(s.Trim().Length, TexteMax)];

    /// <summary>Recherche et laboratoire nettoyés (vides : null, 60 caractères au plus), état reconnu.</summary>
    public FiltreNomenclatureCnas Nettoye() => new(Texte(Recherche), Lire(Etat), Texte(Laboratoire));

    /// <summary>Filtre lisible pour le journal.</summary>
    public string Libelle() =>
        $"état {Etat}" + (Recherche is { } r ? $", recherche « {r} »" : "") + (Laboratoire is { } l ? $", laboratoire « {l} »" : "");
}

/// <summary>Compteurs de l'écran : codes, à valider, majorables, liens incertains, produits remboursables actifs du catalogue sans code CNAS.</summary>
public sealed record SyntheseNomenclatureCnas(int Codes, int AValider, int Majorables, int ProduitsSansCode, int LiensIncertains = 0);

/// <summary>Codes touchés par une validation groupée (les liens incertains en sont toujours exclus).</summary>
public sealed record LotCodesCnas(int Nombre, IReadOnlyList<string> Codes);

public interface INomenclatureCnas
{
    Task<Page<CodeCnas>> ListerAsync(FiltreNomenclatureCnas filtre, DemandePage page, CancellationToken ct = default);
    Task<CodeCnas?> LireAsync(string code, CancellationToken ct = default);
    Task<SyntheseNomenclatureCnas> SyntheseAsync(CancellationToken ct = default);
    /// <summary>Indicateurs choisis par le titulaire : « à valider » levé, validation datée ; faux si le code n'existe pas.</summary>
    Task<bool> ModifierAsync(string code, bool majorable20, bool exclu10, long utilisateurId, CancellationToken ct = default);
    /// <summary>
    /// Codes du filtre (restreints à <paramref name="codes"/> s'ils sont donnés : la page affichée), liens incertains exclus. Appliquer : faux,
    /// compte seulement ; vrai, pose « majorable 20 % » à la valeur donnée, lève « à valider » et date la validation, en une transaction.
    /// </summary>
    Task<LotCodesCnas> LotAsync(FiltreNomenclatureCnas filtre, IReadOnlyCollection<string>? codes, bool majorable20, bool appliquer, long utilisateurId,
        CancellationToken ct = default);
}

/// <summary>
/// Administration › Nomenclature CNAS et majoration : le titulaire consulte la liste (paginée, filtrée) et coche pour chaque code
/// « majorable 20 % (produit local) » et « exclu de la majoration 10 % » ; chaque choix est validé (date, auteur) et journalisé. Validation
/// groupée de la page ou de tout le filtre, après confirmation du nombre de codes touchés. Lien incertain : aucune action.
/// </summary>
public sealed class NomenclatureCnasService(INomenclatureCnas nomenclature, IPermissionService droits, IJournal journal)
{
    public const string Action = "indicateurs_majoration_chifa";
    public const string ActionLot = "indicateurs_majoration_chifa_lot";
    /// <summary>Codes détaillés au journal d'une validation groupée (au-delà : nombre seulement).</summary>
    public const int DetailMax = 500;
    /// <summary>Codes d'une page au plus (la plus grande taille de page).</summary>
    public const int PageMax = 200;

    public async Task<(Page<CodeCnas> Page, SyntheseNomenclatureCnas Synthese)> ListerAsync(FiltreNomenclatureCnas filtre, DemandePage page,
        long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter la nomenclature CNAS", ct);
        return (await nomenclature.ListerAsync(filtre.Nettoye(), page, ct), await nomenclature.SyntheseAsync(ct));
    }

    public async Task<CodeCnas> ModifierAsync(string? code, bool majorable20, bool exclu10, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "valider les indicateurs de majoration Chifa", ct);
        var c = code?.Trim() ?? "";
        var avant = await nomenclature.LireAsync(c, ct) ?? throw new RegleMetierException("Code CNAS introuvable.", "code");
        if (avant.LienIncertain)
            throw new RegleMetierException($"{avant.Code} {avant.Nom} : lien incertain avec la nomenclature nationale (DCI et marque seulement) : aucune majoration ne se règle tant que le lien n’est pas sûr.", "code");
        if (!await nomenclature.ModifierAsync(c, majorable20, exclu10, utilisateurId, ct))
            throw new RegleMetierException("Code CNAS introuvable.", "code");
        await journal.EcrireAsync(utilisateurId, Action, "nomenclature_cnas", null,
            new Dictionary<string, object?>
            {
                ["code"] = c, ["nom"] = avant.Nom, ["majorable_20"] = majorable20, ["exclu_10"] = exclu10,
                ["avant"] = new { majorable_20 = avant.Majorable20, exclu_10 = avant.Exclu10, a_valider = avant.AValider }
            }, null, ct);   // réservé au titulaire (pas de droit de la matrice)
        return (await nomenclature.LireAsync(c, ct))!;
    }

    /// <summary>
    /// Validation groupée (titulaire) : codes de la page (<paramref name="codes"/>) ou de tout le filtre (null). Confirmer : faux, renvoie
    /// seulement le nombre de codes qui seraient touchés (fenêtre de confirmation) ; vrai, applique et journalise une ligne (nombre,
    /// filtre, effet, codes si 500 au plus). Filtre « lien incertain » ou aucun code touché : refusé.
    /// </summary>
    public async Task<LotCodesCnas> ValiderLotAsync(FiltreNomenclatureCnas filtre, IReadOnlyCollection<string>? codes, bool majorable20, bool confirmer,
        long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "valider les indicateurs de majoration Chifa", ct);
        var f = filtre.Nettoye();
        if (f.Etat == FiltreNomenclatureCnas.LienIncertain)
            throw new RegleMetierException("Liens incertains : aucune majoration ne se règle tant que le lien n’est pas sûr.", "etat");
        var liste = codes?.Select(c => c?.Trim() ?? "").Where(c => c.Length > 0).Distinct().ToList();
        if (liste is { Count: 0 }) throw new RegleMetierException("Aucun code sur la page.", "lot_page");
        if (liste is { Count: > PageMax }) throw new RegleMetierException($"Une page compte {PageMax} codes au plus.", "lot_page");
        var lot = await nomenclature.LotAsync(f, liste, majorable20, confirmer, utilisateurId, ct);
        if (!confirmer) return lot;
        if (lot.Nombre == 0) throw new RegleMetierException("Aucun code à valider pour ce choix (la liste a peut-être changé) : rechargez.", "lot_page");
        await journal.EcrireAsync(utilisateurId, ActionLot, "nomenclature_cnas", null,
            new Dictionary<string, object?>
            {
                ["nombre"] = lot.Nombre, ["portee"] = liste is null ? "filtre" : "page", ["filtre"] = f.Libelle(), ["majorable_20"] = majorable20,
                ["codes"] = lot.Codes.Count <= DetailMax ? lot.Codes : null
            }, null, ct);
        return lot;
    }
}
