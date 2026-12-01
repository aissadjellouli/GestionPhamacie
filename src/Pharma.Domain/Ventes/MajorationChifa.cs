using Pharma.Domain.Commun;

namespace Pharma.Domain.Ventes;

/// <summary>
/// Ligne d'une vente vue par la majoration Chifa : part de l'organisme de la ligne, produit « majorable 20 % (produit local) », produit
/// « exclu de la majoration 10 % », ligne vendue au-dessus du tarif de référence (prix Chifa pour une ligne de volet).
/// </summary>
public sealed record LigneMajorationChifa(decimal PartOrganisme, bool Majorable20, bool Exclu10, bool AuDessusTarif);

/// <summary>
/// Majoration Chifa retenue pour une facture (2026-12-01, script 203). Code : type de la liste réglable « majoration_chifa »
/// (<see cref="RegleMajorationChifa.CodeLocal20"/>, <see cref="RegleMajorationChifa.CodeDix"/>, <see cref="RegleMajorationChifa.CodeAucune"/>).
/// Taux et ParLigne : règle à rejouer après un retour (null : aucune majoration). DansBase : ligne comptée dans la base (même ordre que les
/// lignes). Montant20 et Montant10 : les deux montants calculés (Montant10 null si la 10 % n'est pas possible). Message : comparaison
/// montrée au vendeur quand les deux étaient possibles.
/// </summary>
public sealed record MajorationChifaCalculee(string Code, decimal? Taux, bool ParLigne, decimal Montant, decimal Montant20, decimal? Montant10,
    bool DixDemandee, string? Message, IReadOnlyList<bool> DansBase)
{
    public bool DixPossible => Montant10 is not null;
}

/// <summary>
/// Majoration Chifa automatique (décision du titulaire du 2026-12-01, règles vérifiées sur les factures CNAS et CASNOS de l'étude
/// Chifa ; exemples des tests fabriqués) :
/// <list type="bullet">
/// <item>20 % « produit local » : somme, sur les seules lignes de produits « majorables 20 % », de 20 % de la part de l'organisme de la
/// ligne arrondie au centime ligne par ligne (base : part de l'organisme, ni le prix, ni le montant de la ligne) ; automatique.</item>
/// <item>10 % : 10 % de la part de l'organisme de toute la facture, hors produits « exclus de la majoration 10 % » (bandelettes de
/// glycémie), arrondie au centime sur le total ; possible seulement si aucune ligne remboursée n'est vendue au-dessus du tarif de
/// référence ; proposée au choix du vendeur.</item>
/// <item>Une seule majoration par facture : si le vendeur demande la 10 % et que la 20 % existe aussi, la plus élevée est retenue
/// (message au vendeur).</item>
/// </list>
/// Arrondi au centime « au pair » : constaté sur les 29 factures à 10 % dont le montant tombait sur un demi-centime (29 sur 29) ; sans
/// effet sur la 20 % (20 % d'un montant au centime ne tombe jamais sur un demi-centime).
/// </summary>
public static class RegleMajorationChifa
{
    public const string CodeLocal20 = "local_20";
    public const string CodeDix = "dix";
    public const string CodeAucune = "aucune";
    public const decimal Taux20 = 20m;
    public const decimal Taux10 = 10m;

    public static decimal Centime(decimal montant) => Math.Round(montant, 2, MidpointRounding.ToEven);

    /// <summary>Majoration 20 % : somme des arrondis ligne par ligne sur les produits majorables.</summary>
    public static decimal Montant20(IEnumerable<LigneMajorationChifa> lignes) =>
        lignes.Where(l => l.Majorable20 && l.PartOrganisme > 0).Sum(l => Centime(l.PartOrganisme * Taux20 / 100m));

    /// <summary>
    /// La 10 % est possible : au moins une ligne remboursée hors produits exclus, et aucune ligne remboursée au-dessus du tarif de
    /// référence (condition nécessaire constatée ; le reste du critère CNAS n'est pas connu : choix du vendeur). « Au-dessus » se lit
    /// sur <see cref="LigneVente.AuDessusTarif"/> : prix hors SHP comparé au tarif de référence (SHP hors tarif de référence, décision
    /// du titulaire du 2026-12-01), prix complet comparé au prix Chifa pour une ligne de volet.
    /// </summary>
    public static bool DixPossible(IReadOnlyCollection<LigneMajorationChifa> lignes) =>
        lignes.Any(l => l.PartOrganisme > 0 && !l.Exclu10) && !lignes.Any(l => l.PartOrganisme > 0 && l.AuDessusTarif);

    /// <summary>Majoration 10 % : arrondi du total des parts de l'organisme hors produits exclus.</summary>
    public static decimal Montant10(IEnumerable<LigneMajorationChifa> lignes) =>
        Centime(lignes.Where(l => !l.Exclu10 && l.PartOrganisme > 0).Sum(l => l.PartOrganisme) * Taux10 / 100m);

    /// <summary>
    /// Majoration d'une facture : 20 % automatique s'il y a un produit majorable ; 10 % si le vendeur la demande et qu'elle est possible,
    /// la plus élevée des deux retenue. La 10 % demandée mais impossible est refusée (une ligne au-dessus du tarif de référence).
    /// </summary>
    public static MajorationChifaCalculee Calculer(IReadOnlyList<LigneMajorationChifa> lignes, bool dixDemandee)
    {
        var m20 = Montant20(lignes);
        decimal? m10 = DixPossible(lignes) ? Montant10(lignes) : null;
        if (dixDemandee && m10 is null)
            throw new RegleMetierException(lignes.Any(l => l.PartOrganisme > 0 && l.AuDessusTarif)
                ? "Majoration 10 % impossible : une ligne remboursée est vendue au-dessus du tarif de référence."
                : "Majoration 10 % impossible : aucune ligne remboursée ne la permet.", "majoration_dix");

        if (dixDemandee && m10 is { } dix && dix > m20)
            return new(CodeDix, Taux10, false, dix, m20, m10, true,
                m20 > 0 ? $"Majoration 10 % retenue ({dix:N2} DA) : plus élevée que la majoration 20 % produit local ({m20:N2} DA). Une seule majoration par facture." : null,
                lignes.Select(l => !l.Exclu10 && l.PartOrganisme > 0).ToList());
        if (m20 > 0)
            return new(CodeLocal20, Taux20, true, m20, m20, m10, dixDemandee,
                dixDemandee ? $"Majoration 20 % produit local retenue ({m20:N2} DA) : au moins égale à la majoration 10 % ({m10:N2} DA). Une seule majoration par facture." : null,
                lignes.Select(l => l.Majorable20 && l.PartOrganisme > 0).ToList());
        return new(CodeAucune, null, false, 0, 0, m10, dixDemandee, null, lignes.Select(_ => false).ToList());
    }

    /// <summary>
    /// Majoration retenue répartie sur les lignes (même ordre que <paramref name="partsOrganisme"/>), pour l'afficher ligne par ligne
    /// (2026-12-01) ; la somme des lignes est exactement le montant de la facture.
    /// <list type="bullet">
    /// <item>20 % produit local : la majoration de chaque ligne de la base est celle déjà calculée ligne par ligne, arrondi(part × 20 %) ;
    /// aucun écart possible.</item>
    /// <item>10 % : 10 % de la part de chaque ligne de la base, tronqué au centime ; les centimes qui manquent pour atteindre la majoration
    /// de la facture (arrondie au centime sur le total) sont donnés un par un aux lignes dont la partie tronquée est la plus grande (à
    /// égalité, la première ligne du panier). Jamais plus d'un centime ajouté par ligne, jamais de montant négatif.</item>
    /// <item>Aucune majoration : 0 partout.</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<decimal> RepartirParLigne(MajorationChifaCalculee calcul, IReadOnlyList<decimal> partsOrganisme)
    {
        if (partsOrganisme.Count != calcul.DansBase.Count) throw new InvalidOperationException("Une part de l'organisme par ligne.");
        var montants = new decimal[partsOrganisme.Count];
        if (calcul.Taux is not { } taux || calcul.Montant <= 0) return montants;
        var dansBase = Enumerable.Range(0, montants.Length).Where(i => calcul.DansBase[i] && partsOrganisme[i] > 0).ToList();
        if (calcul.ParLigne)
        {
            foreach (var i in dansBase) montants[i] = Centime(partsOrganisme[i] * taux / 100m);
            return montants;
        }
        var exacts = new decimal[montants.Length];
        foreach (var i in dansBase)
        {
            exacts[i] = partsOrganisme[i] * taux / 100m;
            montants[i] = Math.Floor(exacts[i] * 100m) / 100m;
        }
        var centimes = (int)Math.Round((calcul.Montant - montants.Sum()) * 100m);
        var ordre = dansBase.OrderByDescending(i => exacts[i] - montants[i]).ThenBy(i => i).ToList();
        // Au plus un centime par ligne de la base : un écart hors de ces bornes trahit un calcul incohérent (jamais réparti en silence)
        if (centimes < 0 || centimes > ordre.Count)
            throw new InvalidOperationException($"Majoration 10 % : {centimes} centime(s) à répartir sur {ordre.Count} ligne(s), calcul incohérent.");
        for (var k = 0; k < centimes; k++) montants[ordre[k]] += 0.01m;
        return montants;
    }

    /// <summary>
    /// Majoration encore due après des retours (décision du titulaire du 2026-12-01) : la règle retenue à la vente est rejouée sur les
    /// lignes restantes. Part restante d'une ligne = arrondi(part × boîtes restantes / boîtes vendues) ; 20 % : arrondi ligne par ligne ;
    /// 10 % : arrondi du total. Même calcul que la vue v_vente_part_organisme (fonction majoration_chifa_restante).
    /// </summary>
    public static decimal Restante(decimal taux, bool parLigne, IEnumerable<(decimal PartOrganisme, int Quantite, int Rendue, bool DansBase)> lignes)
    {
        var restantes = lignes.Where(l => l.DansBase && l.Quantite > 0)
            .Select(l => Centime(l.PartOrganisme * Math.Max(l.Quantite - l.Rendue, 0) / l.Quantite)).ToList();
        return parLigne ? restantes.Sum(p => Centime(p * taux / 100m)) : Centime(restantes.Sum() * taux / 100m);
    }
}

/// <summary>
/// FAE (sens du sigle non connu) : forfait par facture Chifa, 5 DA par défaut, réglable (Administration › Caisse et contrôle › Chifa),
/// payé par la caisse et jamais par le patient (constaté sur toutes les factures CNAS et CASNOS de l'étude). Appliqué aux ventes en tiers
/// payant CNAS ou CASNOS dont l'organisme paie une part ; pas à la MDN (non confirmé).
/// </summary>
public static class RegleFaeChifa
{
    public const decimal ParDefaut = 5m;
    public const decimal Max = 1_000m;

    public static decimal Montant(bool organismeChifa, decimal partOrganisme, decimal parametre) =>
        organismeChifa && partOrganisme > 0 ? Math.Max(parametre, 0) : 0;

    public static void Verifier(decimal montant)
    {
        if (montant is < 0 or > Max || decimal.Round(montant, 2) != montant)
            throw new RegleMetierException($"FAE Chifa : de 0 à {Max:N0} DA par facture, deux décimales au plus.", "fae_chifa");
    }
}
