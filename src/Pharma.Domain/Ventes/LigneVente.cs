namespace Pharma.Domain.Ventes;

public class LigneVente
{
    public long Id { get; init; }
    public long VenteId { get; init; }
    /// <summary>Produit vendu ; null pour une prestation (script 105 : une ligne est soit un produit et son lot, soit une prestation).</summary>
    public long? ProduitId { get; init; }
    /// <summary>Lot vendu ; null pour une prestation (aucun stock).</summary>
    public long? LotId { get; init; }
    /// <summary>Prestation vendue (script 105) ; null pour une ligne produit.</summary>
    public long? TypePrestationId { get; init; }
    /// <summary>Prestation : libellé figé à la vente ; null pour une ligne produit.</summary>
    public string? Libelle { get; init; }
    /// <summary>Prestation : taux de TVA figé à la vente ; null pour une ligne produit (TVA du produit).</summary>
    public decimal? TauxTva { get; init; }
    /// <summary>Ligne de prestation : ni produit, ni lot, ni stock, ni part de l'organisme, ni retour.</summary>
    public bool EstPrestation => TypePrestationId is not null;
    public int Quantite { get; init; }
    /// <summary>Prix de vente d'une boîte : PPA du lot (ou prix du catalogue) plus le SHP.</summary>
    public decimal PrixUnitaire { get => _prix; init => _prix = value; }
    private decimal _prix;
    /// <summary>Ligne reprise d'un volet Chifa : prix unitaire lu sur le volet (base de la part de l'organisme) ; null hors volet.</summary>
    public decimal? PrixChifa { get; private set; }
    /// <summary>Prix retenu quand il diffère du prix Chifa (EcartPrixChifa : aligne_auto, aligne, garde, plus_eleve) ; null sinon.</summary>
    public string? ChoixPrixChifa { get; private set; }
    /// <summary>Écart payé par le patient : prix appliqué au-dessus du prix Chifa, par la quantité.</summary>
    public decimal EcartChifaPatient => EcartPrixChifa.EcartPatient(PrixUnitaire, PrixChifa, Quantite);
    /// <summary>SHP par boîte, compris dans PrixUnitaire.</summary>
    public decimal Shp { get; init; }
    /// <summary>Lot plus récent servi alors qu'un lot plus ancien du produit est en stock : pourquoi (RaisonLot), sinon null.</summary>
    public string? RaisonLot { get; set; }
    /// <summary>Produit de la catégorie « médicament » : sa réduction est un don partiel du reste à charge, pas une remise.</summary>
    public bool Medicament { get; init; }
    /// <summary>Produit remboursable : jamais de remise automatique.</summary>
    public bool Remboursable { get; init; }
    /// <summary>Tiers payant : produit remboursable avec un tarif de référence, seule ligne qui reçoit une part de l'organisme.</summary>
    public bool PriseEnCharge { get; internal set; }
    /// <summary>
    /// Boîte payée par le patient dans une vente en tiers payant (reprise d'une instance d'ordonnance, script 229 : prise avant la date de
    /// l'ordonnance, réglage Q2, ou autre marque non couverte, Q4) : aucune part de l'organisme, hors bordereau.
    /// </summary>
    public bool HorsTiersPayant { get; init; }
    /// <summary>
    /// Boîte déjà sortie du stock avant cette vente (reprise d'une instance d'ordonnance, script 229 : sortie à la prise) : jamais comptée
    /// dans le contrôle du stock disponible d'un lot (correction du 2026-12-11, relecture des lots 3 et 5).
    /// </summary>
    public bool DejaSortie { get; init; }
    /// <summary>Remise automatique (%) du produit ou de sa catégorie, en vente libre seulement ; 0 sinon.</summary>
    public decimal RemiseAutoPct { get; private set; }
    /// <summary>Réduction due à la remise automatique, en DA (remise, ou don partiel pour un médicament).</summary>
    public decimal ReductionAuto { get; private set; }
    /// <summary>Réduction due à la remise saisie par le vendeur, en DA (remise, ou don partiel pour un médicament).</summary>
    public decimal ReductionManuelle { get; private set; }
    public decimal Reduction => ReductionAuto + ReductionManuelle;
    /// <summary>Pourcentage appliqué à la ligne (automatique, plus la remise du vendeur si elle s'ajoute), au plus 100.</summary>
    public decimal PctApplique { get; private set; }
    public decimal BaseRemboursement { get; private set; }
    public decimal TauxRemboursement { get; private set; }
    public decimal MontantOrganisme { get; private set; }
    public decimal MontantPatient { get; private set; }
    /// <summary>Ligne comptée dans la base de la majoration Chifa retenue (script 203) : rejouée sur les boîtes restantes après un retour.</summary>
    public bool DansMajorationChifa { get; internal set; }
    /// <summary>Produit « majorable 20 % (produit local) » de la nomenclature CNAS, posé par la majoration Chifa ; faux hors CNAS / CASNOS.</summary>
    public bool Majorable20Chifa { get; internal set; }
    /// <summary>Produit « exclu de la majoration 10 % » de la nomenclature CNAS, posé par la majoration Chifa ; faux hors CNAS / CASNOS.</summary>
    public bool Exclu10Chifa { get; internal set; }
    /// <summary>Ligne reprise d'un volet Chifa : son écart se mesure au prix Chifa, et non au tarif de référence.</summary>
    public bool EcartAuPrixChifa => PrixChifa is not null;
    /// <summary>
    /// Prix comparé à la base de remboursement (décision du titulaire du 2026-12-01, « SHP hors tarif de référence ») : ligne de catalogue,
    /// prix hors SHP (le SHP est un honoraire qui s'ajoute au tarif de référence) ; ligne d'un volet, prix complet, SHP compris, comparé au
    /// prix Chifa du volet.
    /// </summary>
    private decimal PrixCompareABase => EcartAuPrixChifa ? PrixUnitaire : PrixUnitaire - Shp;
    /// <summary>Ligne remboursée vendue au-dessus de sa base de remboursement (tarif de référence hors SHP, ou prix Chifa d'un volet).</summary>
    public bool AuDessusTarif => PriseEnCharge && PrixCompareABase > BaseRemboursement;
    /// <summary>Écart payé par le patient : (prix comparé − base de remboursement) × quantité ; 0 si la ligne n'est pas au-dessus.</summary>
    public decimal EcartTarif => AuDessusTarif ? (PrixCompareABase - BaseRemboursement) * Quantite : 0;

    /// <summary>Part de l'organisme = base de remboursement x taux, arrondie au centime (comme les factures Chifa : 1 160,82 x 80 % = 928,66).</summary>
    public void CalculerTiersPayant(decimal baseRemboursement, decimal tauxPourcent)
    {
        BaseRemboursement = baseRemboursement;
        TauxRemboursement = tauxPourcent;
        var part = Math.Round(Math.Min(baseRemboursement, PrixUnitaire) * Quantite * tauxPourcent / 100m, 2, MidpointRounding.AwayFromZero);
        MontantOrganisme = part;
        MontantPatient = PrixUnitaire * Quantite - part;
    }

    /// <summary>
    /// Ligne d'un volet Chifa : prix appliqué (Chifa ou le nôtre, selon EcartPrixChifa) ; la part de l'organisme se calcule sur le prix Chifa
    /// (barème Chifa) × quantité × taux, jamais sur notre prix, au plus le montant de la ligne ; le patient paie le reste (dont l'écart).
    /// </summary>
    internal void AppliquerVoletChifa(decimal prixChifa, decimal prixApplique, string? choix, decimal tauxPourcent)
    {
        _prix = prixApplique;
        PrixChifa = prixChifa;
        ChoixPrixChifa = choix;
        PriseEnCharge = true;
        BaseRemboursement = prixChifa;
        TauxRemboursement = tauxPourcent;
        var montant = PrixUnitaire * Quantite;
        MontantOrganisme = Math.Min(Math.Round(prixChifa * Quantite * tauxPourcent / 100m, 2, MidpointRounding.AwayFromZero), montant);
        MontantPatient = montant - MontantOrganisme;
    }

    /// <summary>Reste à charge saisi par le caissier : part de l'organisme imposée, taux effectif recalculé (taux choisi ignoré).</summary>
    public void ImposerPartOrganisme(decimal part)
    {
        var montant = PrixUnitaire * Quantite;
        BaseRemboursement = PrixUnitaire;
        MontantOrganisme = part;
        MontantPatient = montant - part;
        TauxRemboursement = montant > 0 ? Math.Clamp(Math.Round(part / montant * 100m, 2, MidpointRounding.AwayFromZero), 0, 100) : 0;
    }

    internal void FixerRemiseAuto(decimal pct)
    {
        _pctCatalogue = Remboursable ? 0 : Math.Clamp(pct, 0, 100);
        RemiseAutoPct = _pctCatalogue;
    }

    /// <summary>Remise automatique du produit ou de sa catégorie (%), avant comparaison avec le prix annoncé d'un retrait Tracodex Qarib.</summary>
    private decimal _pctCatalogue;

    /// <summary>
    /// Retrait d'une réservation Tracodex Qarib : réduction totale de la ligne (DA) pour ramener les boîtes réservées au prix annoncé au patient. C'est une réduction
    /// AUTOMATIQUE (décidée par le titulaire, comme une remise automatique) : jamais sur une ligne remboursable ni en tiers payant (contrôlé par Vente), jamais sur le SHP,
    /// et non cumulée avec la remise automatique du jour (la plus favorable au patient l'emporte).
    /// </summary>
    public decimal ReductionPrixAnnonce { get; private set; }

    internal void FixerReductionPrixAnnonce(decimal montant) => ReductionPrixAnnonce = Math.Max(montant, 0);

    /// <summary>
    /// Réductions de la ligne, sur la part du patient hors SHP (le SHP n'est jamais réduit) : remise automatique, puis remise du vendeur
    /// si la ligne n'a pas de remise automatique ou si le vendeur choisit de l'additionner (somme des pourcentages, au plus 100 %).
    /// </summary>
    internal void CalculerReductions(decimal manuellePct, bool additionner)
    {
        var baseReduction = Math.Max(MontantPatient - Math.Min(Shp * Quantite, MontantPatient), 0);
        var autoCatalogue = Math.Round(baseReduction * _pctCatalogue / 100m, 2, MidpointRounding.AwayFromZero);
        var annonce = Math.Min(ReductionPrixAnnonce, baseReduction);
        if (annonce > autoCatalogue)
        {
            // Prix annoncé (retrait Qarib) plus favorable que la remise automatique du jour : montant exact, pourcentage équivalent pour l'affichage et le registre
            RemiseAutoPct = Math.Min(Math.Round(annonce / baseReduction * 100m, 2, MidpointRounding.AwayFromZero), 100);
            var manuelleQ = additionner ? manuellePct : 0;
            PctApplique = Math.Min(RemiseAutoPct + manuelleQ, 100);
            ReductionAuto = annonce;
            ReductionManuelle = manuelleQ == 0 ? 0
                : Math.Min(Math.Round(baseReduction * manuelleQ / 100m, 2, MidpointRounding.AwayFromZero), baseReduction - annonce);
            return;
        }
        RemiseAutoPct = _pctCatalogue;
        var manuelle = RemiseAutoPct == 0 || additionner ? manuellePct : 0;
        PctApplique = Math.Min(RemiseAutoPct + manuelle, 100);
        ReductionAuto = autoCatalogue;
        ReductionManuelle = Math.Round(baseReduction * PctApplique / 100m, 2, MidpointRounding.AwayFromZero) - ReductionAuto;
    }

    /// <summary>Produit non remboursé (ou vente libre) : le patient paie tout.</summary>
    public void SansTiersPayant()
    {
        BaseRemboursement = 0;
        TauxRemboursement = 0;
        MontantOrganisme = 0;
        MontantPatient = PrixUnitaire * Quantite;
    }
}
