using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;

namespace Pharma.Domain.Ventes;

public enum TypeVente
{
    Libre,
    TiersPayant
}

public enum StatutVente
{
    EnCours,
    Validee,
    Annulee
}

/// <summary>Prix de vente d'une boîte : PPA du lot (prix de la vignette) ou, à défaut, prix public du catalogue, plus le SHP.</summary>
public static class PrixVente
{
    public static decimal Public(Produit produit, Lot lot) => lot.Ppa ?? produit.PrixPublic;
    public static decimal Unitaire(Produit produit, Lot lot) => Public(produit, lot) + produit.ShpParBoite;
}

public class Vente
{
    private readonly List<LigneVente> _lignes = [];
    private bool _sousRegistre;
    private bool _surOrdonnance;

    public long Id { get; init; }
    public string Numero { get; init; } = "";
    public DateTime DateVente { get; init; }
    public long UtilisateurId { get; init; }
    public long? SessionCaisseId { get; init; }
    public long? PatientId { get; init; }
    public long? OrdonnanceId { get; init; }
    public TypeVente Type { get; init; } = TypeVente.Libre;
    public long? OrganismeId { get; init; }
    /// <summary>Taux choisi au comptoir en tiers payant (80 ou 100 %).</summary>
    public decimal? TauxTiersPayant { get; init; }

    /// <summary>Montant de la vente, remise déduite.</summary>
    public decimal MontantTotal { get; private set; }
    public decimal PartOrganisme { get; private set; }
    /// <summary>Vignettes à coller (lot A, 2026-12-01) : boîtes des lignes produit à part organisme (<see cref="VignettesVente"/>).</summary>
    public int NombreVignettes => VignettesVente.Nombre(_lignes.Select(l => (l.Quantite, l.MontantOrganisme, l.EstPrestation)));
    /// <summary>Ce que paie le patient, remise déduite.</summary>
    public decimal PartPatient { get; private set; }
    /// <summary>Remise saisie par le vendeur (%), sur toute la vente.</summary>
    public decimal RemisePct { get; private set; }
    /// <summary>Le vendeur additionne sa remise aux remises automatiques des lignes qui en ont (sinon elle ne vaut que pour les autres lignes).</summary>
    public bool RemiseAdditionnee { get; private set; }
    /// <summary>Remises accordées sur les produits hors médicaments (automatiques et du vendeur), en DA.</summary>
    public decimal MontantRemise { get; private set; }
    /// <summary>Don partiel du reste à charge : réductions sur les médicaments (automatiques et du vendeur), en DA.</summary>
    public decimal MontantDon { get; private set; }
    /// <summary>Part des réductions due aux remises automatiques (remises et dons), en DA.</summary>
    public decimal MontantReductionsAuto => _lignes.Sum(l => l.ReductionAuto);
    /// <summary>Tiers payant : reste à charge du patient saisi par le caissier (le taux n'est pas appliqué).</summary>
    public decimal? ResteSaisi { get; private set; }
    /// <summary>Reste à charge saisi : part de l'organisme telle que calculée avant la saisie (prix Chifa pour les lignes d'un volet).</summary>
    public decimal? PartOrganismeCalculee { get; private set; }
    public StatutVente Statut { get; private set; } = StatutVente.EnCours;
    /// <summary>N° de facture Chifa (8 chiffres, colonne chifa_facture ; seule colonne depuis le script 101).</summary>
    public string? ChifaFacture { get; init; }
    public IReadOnlyList<LigneVente> Lignes => _lignes;

    /// <summary>Vrai si la vente contient un psychotrope ou un stupéfiant (registre, ordonnance).</summary>
    public bool ContientSousRegistre => _sousRegistre;
    /// <summary>Le panier contient un médicament de liste I ou II.</summary>
    public bool ContientSurOrdonnance => _surOrdonnance;

    public void AjouterLigne(LigneVente ligne)
    {
        _lignes.Add(ligne);
        RecalculerTotaux();
    }

    /// <summary>
    /// Ajoute des boîtes d'un lot précis : lot vendable, quantité disponible (lignes déjà saisies comprises),
    /// part de l'organisme en tiers payant pour un produit remboursable.
    /// </summary>
    /// <param name="autoriserBloque">Vrai quand la vente d'un produit bloqué est validée par une personne habilitée (contrôlé par l'encaissement).</param>
    /// <param name="controlerLot">
    /// Faux seulement pour recalculer les montants d'une vente déjà enregistrée (même panier renvoyé) : son stock a déjà été sorti,
    /// le lot n'est pas contrôlé.
    /// </param>
    /// <param name="horsTiersPayant">Boîte payée par le patient même en tiers payant (reprise d'une instance d'ordonnance : Q2, Q4).</param>
    /// <param name="dejaSortie">
    /// Boîte déjà sortie du stock (reprise d'une instance d'ordonnance : sortie à la prise) : ni contrôlée ni comptée avec les boîtes
    /// neuves du même lot.
    /// </param>
    public LigneVente AjouterProduit(Produit produit, Lot lot, int quantite, DateOnly aujourdhui, bool autoriserBloque = false, bool controlerLot = true,
        bool horsTiersPayant = false, bool dejaSortie = false)
    {
        if (quantite <= 0)
            throw new RegleMetierException("La quantité doit être d’au moins une boîte.");
        if (lot.ProduitId != produit.Id)
            throw new RegleMetierException($"{produit.NomCommercial} : ce lot n’appartient pas à ce produit, rescannez la boîte.");

        if (produit.BloqueVente && !autoriserBloque)
            throw new RegleMetierException($"{produit.NomCommercial} : produit bloqué à la vente{(produit.MotifBlocage is { } m ? $" ({m})" : "")}. Retirez-le du panier.");
        if (dejaSortie) controlerLot = false;
        if (controlerLot) lot.VerifierVendable(aujourdhui);
        // Les boîtes déjà sorties du stock (instance reprise) ne pèsent pas sur le disponible du lot : seules les boîtes neuves comptent
        var demandee = _lignes.Where(l => l.LotId == lot.Id && !l.DejaSortie && !l.EstDetail).Sum(l => l.Quantite) + quantite;
        if (controlerLot && demandee > lot.QuantiteDisponible)
            throw new RegleMetierException(
                $"{produit.NomCommercial}, lot {lot.NumeroLot} : {lot.QuantiteDisponible} boîte(s) disponible(s), {demandee} demandée(s).");
        if (controlerLot) VerifierUnitesDuLot(produit, lot, demandee, 0);

        var ligne = new LigneVente
        {
            ProduitId = produit.Id, LotId = lot.Id, Quantite = quantite,
            PrixUnitaire = PrixVente.Unitaire(produit, lot), Shp = produit.ShpParBoite,
            Medicament = produit.EstMedicament, Remboursable = produit.Remboursable, HorsTiersPayant = horsTiersPayant, DejaSortie = dejaSortie
        };
        if (Type == TypeVente.TiersPayant && !horsTiersPayant && produit.Remboursable && produit.TarifReference is { } tarif)
        {
            ligne.PriseEnCharge = true;
            ligne.CalculerTiersPayant(tarif, TauxTiersPayant ?? 0);
        }
        else
            ligne.SansTiersPayant();

        _sousRegistre |= produit.EstSousRegistre;
        _surOrdonnance |= produit.EstSurOrdonnance;
        _lignes.Add(ligne);
        RecalculerTotaux();
        return ligne;
    }

    /// <summary>
    /// Vente au détail (script 256) : unités d'un lot d'un produit autorisé, au prix d'une unité (prix de la boîte ÷ contenance, SHP
    /// compris) ; jamais en tiers payant ni pour un psychotrope (RegleVenteDetail.VerifierAutorise). Le stock du lot doit couvrir les
    /// boîtes vendues entières et les unités (boîtes ouvertes d'abord, puis boîtes entières à ouvrir).
    /// </summary>
    public LigneVente AjouterUnites(Produit produit, Lot lot, int unites, DateOnly aujourdhui, bool autoriserBloque = false, bool controlerLot = true,
        long? boiteOuverte = null)
    {
        if (unites <= 0)
            throw new RegleMetierException("La quantité doit être d’au moins une unité.", RegleVenteDetail.ChampDetail);
        if (lot.ProduitId != produit.Id)
            throw new RegleMetierException($"{produit.NomCommercial} : ce lot n’appartient pas à ce produit, rescannez la boîte.");
        RegleVenteDetail.VerifierAutorise(produit, Type == TypeVente.TiersPayant);
        var contenance = produit.UnitesDetail!.Value;
        if (produit.BloqueVente && !autoriserBloque)
            throw new RegleMetierException($"{produit.NomCommercial} : produit bloqué à la vente{(produit.MotifBlocage is { } m ? $" ({m})" : "")}. Retirez-le du panier.");
        if (controlerLot)
        {
            lot.VerifierVendableAuDetail(aujourdhui);
            var boites = _lignes.Where(l => l.LotId == lot.Id && !l.DejaSortie && !l.EstDetail).Sum(l => l.Quantite);
            VerifierUnitesDuLot(produit, lot, boites, unites);
        }

        var ligne = new LigneVente
        {
            ProduitId = produit.Id, LotId = lot.Id, Quantite = unites, UnitesParBoite = contenance, BoiteOuverte = boiteOuverte,
            PrixUnitaire = RegleVenteDetail.PrixUnite(PrixVente.Unitaire(produit, lot), contenance),
            Shp = RegleVenteDetail.PrixUnite(produit.ShpParBoite, contenance),
            Medicament = produit.EstMedicament, Remboursable = produit.Remboursable
        };
        ligne.SansTiersPayant();
        _surOrdonnance |= produit.EstSurOrdonnance;
        _lignes.Add(ligne);
        RecalculerTotaux();
        return ligne;
    }

    /// <summary>
    /// Stock d'un lot servi à la fois à la boîte et au détail : les boîtes entières demandées, plus les boîtes à ouvrir pour les unités
    /// (après les unités déjà entamées), ne dépassent pas les boîtes du lot.
    /// </summary>
    private void VerifierUnitesDuLot(Produit produit, Lot lot, int boitesDemandees, int unitesAjoutees)
    {
        var unites = _lignes.Where(l => l.LotId == lot.Id && l.EstDetail).Sum(l => l.Quantite) + unitesAjoutees;
        if (unites == 0) return;
        var contenance = _lignes.FirstOrDefault(l => l.LotId == lot.Id && l.EstDetail)?.UnitesParBoite ?? produit.UnitesDetail ?? 0;
        if (contenance < RegleVenteDetail.ContenanceMinimum) return;
        var boitesRestantes = lot.QuantiteDisponible - boitesDemandees;
        if (boitesRestantes < 0 || RegleVenteDetail.UnitesDisponibles(boitesRestantes, lot.UnitesEntamees, contenance) < unites)
            throw new RegleMetierException(
                $"{produit.NomCommercial}, lot {lot.NumeroLot} : {RegleVenteDetail.Stock(lot.QuantiteDisponible, lot.UnitesEntamees)} disponible(s), "
                + $"{boitesDemandees} boîte(s) et {unites} unité(s) demandée(s).", RegleVenteDetail.ChampDetail);
    }

    /// <summary>
    /// Prestation (script 105, 2026-11-15) : ligne sans produit ni lot, au prix et au taux de TVA du type de prestation, figés avec son
    /// libellé ; pas de SHP. Prise en charge par l'organisme seulement si elle est remboursable (script 108). Type désactivé ou
    /// sans prix fixé (0) : refusée.
    /// </summary>
    public LigneVente AjouterPrestation(TypePrestation prestation, int quantite)
    {
        if (quantite <= 0)
            throw new RegleMetierException("La quantité d’une prestation doit être d’au moins 1.");
        if (!prestation.Actif)
            throw new RegleMetierException($"{prestation.Libelle} : prestation désactivée. Retirez-la du panier.");
        if (prestation.Prix <= 0)
            throw new RegleMetierException(TypePrestation.MessagePrixAFixer(prestation.Libelle), "prestation");
        var ligne = new LigneVente
        {
            TypePrestationId = prestation.Id, Libelle = prestation.Libelle, TauxTva = prestation.TauxTva,
            Quantite = quantite, PrixUnitaire = prestation.Prix, Shp = 0, Remboursable = prestation.Remboursable
        };
        // Prestation remboursable (script 108, 2026-11-15) : en tiers payant, part de l'organisme comme un produit
        // (taux × min(prix, tarif de référence)) ; non remboursable : le patient paie tout
        if (Type == TypeVente.TiersPayant && prestation.Remboursable && prestation.TarifReference is { } tarif && tarif > 0)
        {
            ligne.PriseEnCharge = true;
            ligne.CalculerTiersPayant(tarif, TauxTiersPayant ?? 0);
        }
        else
            ligne.SansTiersPayant();
        _lignes.Add(ligne);
        RecalculerTotaux();
        return ligne;
    }

    /// <summary>
    /// Remise du vendeur en pourcentage entier sur la part du patient, hors SHP. Le droit et le maximum de l'employé (ou de celui qui
    /// valide sur place) sont contrôlés par l'encaissement.
    /// </summary>
    /// <param name="additionner">Vrai : s'ajoute aux remises automatiques ; faux : ne vaut que pour les lignes sans remise automatique.</param>
    public void AppliquerRemise(decimal pourcentage, bool additionner = false)
    {
        if (pourcentage < 0)
            throw new RegleMetierException("La remise ne peut pas être négative : saisissez un nombre entier de 0 à 100 %.", "remise");
        if (pourcentage > 100 || pourcentage != Math.Truncate(pourcentage))
            throw new RegleMetierException("La remise est un nombre entier de 0 à 100 %.", "remise");
        RemisePct = pourcentage;
        RemiseAdditionnee = additionner;
        RecalculerTotaux();
    }

    /// <summary>
    /// Remises automatiques décidées par le titulaire (pourcentage par produit, déjà choisi entre produit et catégorie) : en vente libre
    /// seulement, jamais sur un produit remboursable.
    /// </summary>
    public void AppliquerRemisesAutomatiques(IReadOnlyDictionary<long, decimal> pctParProduit)
    {
        foreach (var l in _lignes)
            l.FixerRemiseAuto(Type == TypeVente.Libre && l.ProduitId is { } pid ? pctParProduit.GetValueOrDefault(pid) : 0);
        RecalculerTotaux();
    }

    /// <summary>
    /// Ligne reprise d'un volet Chifa (tiers payant) : prix appliqué selon EcartPrixChifa, part de l'organisme sur le prix Chifa.
    /// Le catalogue n'est pas modifié.
    /// </summary>
    public void AppliquerVoletChifa(LigneVente ligne, decimal prixChifa, decimal prixApplique, string? choix)
    {
        if (Type != TypeVente.TiersPayant)
            throw new RegleMetierException("Un volet Chifa se reprend en tiers payant.", "volet_chifa");
        if (!_lignes.Contains(ligne)) throw new InvalidOperationException("Ligne étrangère à la vente.");
        if (ligne.HorsTiersPayant) throw new RegleMetierException("Boîte payée par le patient : elle ne se reprend pas du volet Chifa.", "volet_chifa");
        if (prixChifa < 0 || prixApplique <= 0)
            throw new RegleMetierException("Prix d’une ligne du volet Chifa invalide.", "prix_chifa");
        ligne.AppliquerVoletChifa(prixChifa, prixApplique, choix, TauxTiersPayant ?? 0);
        RecalculerTotaux();
    }

    /// <summary>Majoration Chifa calculée (script 203) ; null : vente hors CNAS / CASNOS (saisie manuelle seulement, après la vente).</summary>
    public MajorationChifaCalculee? MajorationChifa { get; private set; }
    /// <summary>FAE Chifa de la facture (script 203), payé par l'organisme ; 0 hors CNAS / CASNOS.</summary>
    public decimal FaeChifa { get; private set; }

    /// <summary>
    /// Majoration et FAE Chifa d'une vente en tiers payant CNAS ou CASNOS (RegleMajorationChifa, RegleFaeChifa) : à appeler une fois les
    /// parts de l'organisme fixées. Indicateurs : produit « majorable 20 % » et « exclu de la 10 % », dans l'ordre des lignes (prestation :
    /// faux, faux). Ni la part de l'organisme des lignes ni la part du patient ne changent : la majoration et le FAE s'ajoutent à la créance.
    /// </summary>
    public void AppliquerMajorationChifa(IReadOnlyList<(bool Majorable20, bool Exclu10)> indicateurs, bool dixDemandee, decimal fae)
    {
        if (Type != TypeVente.TiersPayant)
            throw new RegleMetierException("La majoration Chifa ne s’applique qu’en tiers payant.", "majoration_dix");
        if (indicateurs.Count != _lignes.Count) throw new InvalidOperationException("Un indicateur par ligne.");
        var lignes = _lignes.Select((l, i) => new LigneMajorationChifa(l.MontantOrganisme, indicateurs[i].Majorable20, indicateurs[i].Exclu10, l.AuDessusTarif)).ToList();
        var calcul = RegleMajorationChifa.Calculer(lignes, dixDemandee);
        for (var i = 0; i < _lignes.Count; i++)
        {
            _lignes[i].DansMajorationChifa = calcul.DansBase[i];
            (_lignes[i].Majorable20Chifa, _lignes[i].Exclu10Chifa) = (indicateurs[i].Majorable20, indicateurs[i].Exclu10);
        }
        MajorationChifa = calcul;
        FaeChifa = RegleFaeChifa.Montant(true, PartOrganisme, fae);
    }

    private void EffacerMajorationChifa()
    {
        if (MajorationChifa is null && FaeChifa == 0) return;
        MajorationChifa = null;
        FaeChifa = 0;
        foreach (var l in _lignes) (l.DansMajorationChifa, l.Majorable20Chifa, l.Exclu10Chifa) = (false, false, false);
    }

    /// <summary>
    /// Part de chaque ligne (ordre des lignes) : part de l'organisme, part du patient (réductions déduites), majoration Chifa de la ligne
    /// (<see cref="RegleMajorationChifa.RepartirParLigne"/>), indicateurs et écart au tarif de référence. Les sommes sont exactement les
    /// totaux de la vente : part de l'organisme, part du patient, majoration ; le FAE reste un forfait de la facture, jamais réparti.
    /// Note d'écart (tarif de référence hors SHP, ou prix Chifa d'un volet) seulement sur une ligne remboursée (part de l'organisme > 0).
    /// Garde-fou : la somme des majorations des lignes doit être la majoration de la facture, sinon InvalidOperationException (une
    /// majoration périmée est déjà effacée par RecalculerTotaux).
    /// </summary>
    public IReadOnlyList<PartLigneVente> PartsParLigne()
    {
        var majorations = MajorationChifa is { } m
            ? RegleMajorationChifa.RepartirParLigne(m, _lignes.Select(l => l.MontantOrganisme).ToList())
            : new decimal[_lignes.Count];
        if (MajorationChifa is { } calcul && majorations.Sum() != calcul.Montant)
            throw new InvalidOperationException($"Majoration Chifa répartie ({majorations.Sum():N2}) différente de celle de la facture ({calcul.Montant:N2}).");
        return _lignes.Select((l, i) =>
        {
            var rembourse = l.MontantOrganisme > 0;
            var auDessus = rembourse && l.AuDessusTarif;
            return new PartLigneVente(l.MontantOrganisme, l.PrixUnitaire * l.Quantite - l.MontantOrganisme - l.Reduction, majorations[i],
                l.Majorable20Chifa && rembourse, l.Exclu10Chifa && rembourse, auDessus, auDessus ? l.EcartTarif : 0, auDessus && l.EcartAuPrixChifa);
        }).ToList();
    }

    /// <summary>Écart Chifa payé par le patient (notre prix au-dessus du prix Chifa), toutes lignes.</summary>
    public decimal EcartChifaPatient => _lignes.Sum(l => l.EcartChifaPatient);

    /// <summary>La remise du vendeur réduit au moins une ligne hors médicament (remise : droit et maximum de remise).</summary>
    public bool RemiseManuelleSurProduits => _lignes.Any(l => !l.Medicament && l.ReductionManuelle > 0);
    /// <summary>La remise du vendeur réduit au moins un médicament (don partiel : droit de don).</summary>
    public bool DonManuelSurMedicaments => _lignes.Any(l => l.Medicament && l.ReductionManuelle > 0);

    /// <summary>
    /// Tiers payant : le caissier fixe le reste à charge du patient. La part de l'organisme est la différence, répartie au prorata
    /// de leur montant sur les seules lignes prises en charge (produit remboursable avec un tarif de référence), sans plafond par ligne
    /// au tarif de référence ; les autres lignes restent entièrement à la charge du patient : le reste saisi est donc au moins leur
    /// montant. Le taux de prise en charge choisi n'est pas appliqué.
    /// </summary>
    public void SaisirResteACharge(decimal reste)
    {
        if (Type != TypeVente.TiersPayant)
            throw new RegleMetierException("Le reste à charge ne se saisit qu’en tiers payant.", "reste_a_charge");
        var brut = _lignes.Sum(l => l.PrixUnitaire * l.Quantite);
        var nonPrisEnCharge = _lignes.Where(l => !l.PriseEnCharge).Sum(l => l.PrixUnitaire * l.Quantite);
        if (reste < 0 || reste > brut)
            throw new RegleMetierException($"Le reste à charge doit être compris entre 0 et {brut:N2} DA (montant de la vente).", "reste_a_charge");
        if (reste < nonPrisEnCharge)
            throw new RegleMetierException(
                $"Le reste à charge doit être d’au moins {nonPrisEnCharge:N2} DA : montant des produits non remboursables (ou sans tarif de référence), que l’organisme ne prend pas en charge.",
                "reste_a_charge");
        // Part de l'organisme calculée (taux, prix Chifa pour un volet) avant d'être remplacée par la saisie : journal du reste saisi
        if (ResteSaisi is null) PartOrganismeCalculee = _lignes.Sum(l => l.MontantOrganisme);
        ResteSaisi = Arrondi.Centime(reste);
        RecalculerTotaux();
    }

    /// <summary>
    /// Répartit la part de l'organisme au prorata du montant des lignes prises en charge (arrondi au centime). Chaque part reste comprise
    /// entre 0 et le montant de sa ligne : l'écart d'arrondi porté par la dernière ligne, s'il la fait sortir de ces bornes, est reporté
    /// sur les lignes précédentes (de la dernière à la première), jamais perdu.
    /// </summary>
    public static IReadOnlyList<decimal> RepartirPartOrganisme(decimal organisme, IReadOnlyList<decimal> montants)
    {
        var somme = montants.Sum();
        var parts = new decimal[montants.Count];
        if (parts.Length == 0) return parts;
        var reparti = 0m;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            parts[i] = somme == 0 ? 0 : Math.Clamp(Arrondi.Centime(organisme * montants[i] / somme), 0, montants[i]);
            reparti += parts[i];
        }
        var dernier = parts.Length - 1;
        var reste = organisme - reparti;
        parts[dernier] = Math.Clamp(reste, 0, montants[dernier]);
        reste -= parts[dernier];
        // Excédent (reste > 0) ajouté, ou déficit (reste < 0) retiré, sur les lignes précédentes, chacune restant dans ses bornes
        for (var i = dernier - 1; i >= 0 && reste != 0; i--)
        {
            var nouvelle = Math.Clamp(parts[i] + reste, 0, montants[i]);
            reste -= nouvelle - parts[i];
            parts[i] = nouvelle;
        }
        return parts;
    }

    public void RecalculerTotaux()
    {
        // Majoration et FAE Chifa calculés sur les parts de l'organisme d'avant : périmés dès que les totaux changent, effacés
        // (AppliquerMajorationChifa est à rappeler une fois les parts fixées ; l'encaissement l'applique en dernier)
        EffacerMajorationChifa();
        var brut = _lignes.Sum(l => l.PrixUnitaire * l.Quantite);
        if (ResteSaisi is { } reste && brut > 0)
        {
            // Part de l'organisme : seulement sur les lignes prises en charge ; les autres restent à 0 (SansTiersPayant)
            var prises = _lignes.Where(l => l.PriseEnCharge).ToList();
            var basePrise = prises.Sum(l => l.PrixUnitaire * l.Quantite);
            var organisme = Math.Min(brut - Math.Min(reste, brut), basePrise);
            var parts = RepartirPartOrganisme(organisme, prises.Select(l => l.PrixUnitaire * l.Quantite).ToList());
            for (var i = 0; i < prises.Count; i++) prises[i].ImposerPartOrganisme(parts[i]);
        }
        PartOrganisme = _lignes.Sum(l => l.MontantOrganisme);
        var partPatientBrute = brut - PartOrganisme;
        // Réductions ligne par ligne, sur la part du patient hors SHP (honoraire du pharmacien, jamais réduit) :
        // remise sur les produits hors médicaments, don partiel sur les médicaments
        foreach (var l in _lignes) l.CalculerReductions(RemisePct, RemiseAdditionnee);
        MontantRemise = _lignes.Where(l => !l.Medicament).Sum(l => l.Reduction);
        MontantDon = _lignes.Where(l => l.Medicament).Sum(l => l.Reduction);
        PartPatient = partPatientBrute - MontantRemise - MontantDon;
        MontantTotal = brut - MontantRemise - MontantDon;
    }

    /// <summary>Contrôles avant l'encaissement (mêmes règles que les contraintes et déclencheurs en base).</summary>
    public void VerifierAvantEncaissement(bool ordonnanceSaisie)
    {
        if (_lignes.Count == 0)
            throw new RegleMetierException("Le panier est vide.");
        if (Type == TypeVente.TiersPayant)
        {
            if (PatientId is null || OrganismeId is null)
                throw new RegleMetierException("Tiers payant : l’assuré et l’organisme (CNAS, CASNOS) sont obligatoires.");
            if (ResteSaisi is null && TauxTiersPayant is not (> 0 and <= 100))
                throw new RegleMetierException("Tiers payant : choisissez le taux de remboursement.");
        }
        if (_sousRegistre)
        {
            if (!ordonnanceSaisie)
                throw new RegleMetierException("Psychotrope ou stupéfiant : l’ordonnance est obligatoire.");
            if (PatientId is null)
                throw new RegleMetierException("Psychotrope ou stupéfiant : le patient doit être identifié.");
        }
    }

    public void Valider() => Statut = StatutVente.Validee;
}
