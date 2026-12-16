namespace Pharma.Architecture.Tests;

/// <summary>
/// Demandes du titulaire du 2026-12-16 :
/// - ligne en rupture du panier (« rupture sans proposition d'équivalent ni recherche ailleurs ») : autres dosages de même DCI à valider,
///   « Disponible ailleurs » comme dans la recherche, équivalents non lus dits sur la ligne ;
/// - ordonnance photographiée (« il déduit 16 produits alors qu'elle en a 10 ») : rangées remises en ordre, durée et posologie lues reprises.
/// </summary>
public class RupturePanierOrdonnanceTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", .. chemin])).Replace("\r\n", "\n");

    [Fact]
    public void Rupture_du_panier_autres_dosages_disponible_ailleurs_et_erreur_dite()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("await Api.AlternativesAsync(produitId, autresDosages: true)", caisse);
        // Stock insuffisant (go du titulaire du 2026-12-16) : premier équivalent exact puis deux autres dosages à valider
        Assert.Contains("await Api.AlternativesAsync(l.ProduitId, autresDosages: true)", caisse);
        Assert.Contains(".Concat(l.Alternatives.Where(a => !a.Exact && !a.ListeBlanche).Take(2))", caisse);
        Assert.Contains("data-champ=\"@(alt.Exact || alt.ListeBlanche ? \"equivalent_manque\" : \"autre_dosage_manque\")\"", caisse);
        Assert.Equal(2, caisse.Split("data-champ=\"disponible_ailleurs_manque\"").Length - 1);   // actif et grisé avec la raison
        Assert.Equal(2, caisse.Split("@onclick=\"() => OrienterAsync(l.ProduitId, l.Nom)\"").Length - 1);   // rupture et stock insuffisant
        Assert.Contains("data-champ=\"disponible_ailleurs_panier\"", caisse);
        Assert.Contains("@onclick=\"() => OrienterAsync(l.ProduitId, l.Nom)\"", caisse);
        Assert.Contains("data-champ=\"erreur_equivalents\"", caisse);
        Assert.Contains("Aucun équivalent exact en stock.", caisse);
        Assert.DoesNotContain("Aucun équivalent de même DCI en stock.", caisse);   // faux quand d'autres dosages sont en stock
        Assert.DoesNotContain("rupture : équivalent proposé", caisse);            // promesse non vérifiée

        var api = Lire("Pharma.Api", "Endpoints", "CatalogueEndpoints.cs");
        Assert.Contains("lister.ExecuterAsync(id, ct, autresDosages == true)", api);
    }

    /// <summary>
    /// « Durée et posologie » (demande du 2026-12-16 : reprises de l'ordonnance, puis la main au vendeur) : durée lue corrigeable (seul le
    /// psychotrope est imposé), pas d'exemple grisé pris pour une valeur, lignes à compléter signalées.
    /// </summary>
    [Fact]
    public void Duree_et_posologie_reprises_de_l_ordonnance_puis_corrigeables()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("@if (DureeImposeeParOrdonnance(l))", caisse);
        Assert.Contains("lignes.Any(p => p.ProduitId == l.ProduitId && p.SousRegistre)", caisse);
        Assert.DoesNotContain("placeholder=\"comprimé\"", caisse);
        Assert.DoesNotContain("placeholder=\"1\"", caisse);
        Assert.Contains("Reprises de l’ordonnance lue, sinon du réglage (produit, puis général) ; corrigez si besoin.", caisse);
        Assert.Contains("data-champ=\"traitements_a_completer\"", caisse);
        Assert.Contains("data-champ=\"duree_a_choisir\"", caisse);
        Assert.Contains("data-champ=\"posologie_a_renseigner\"", caisse);
    }

    [Fact]
    public void Ordonnance_lue_par_rangees_et_traitement_repris()
    {
        var lecture = Lire("Pharma.Desktop", "Services", "LectureOrdonnance.cs");
        Assert.Contains("return RangeesOcr.Rangees(lignes);", lecture);
        Assert.Contains("lignes = RangeesOcr.Completer(lignes, await LireAsync(moteur, decodeur, agrandie, echelle));", lecture);

        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("DureeJours = l.DureeJours, Posologie = l.Posologie", caisse);
        Assert.Contains("AppliquerEnteteLu(analyse?.Entete);", caisse);
        Assert.Contains("!choixTraitements.ContainsKey(choix.ProduitId)", caisse);   // jamais par-dessus un choix du vendeur
        Assert.Contains("ChoixTraitementChifa.SourceOrdonnance", caisse);
    }

    /// <summary>Décisions du titulaire du 2026-12-16 : ligne d'ordonnance rendue, ticket en PDF si l'imprimante manque, scanner absent grisé.</summary>
    [Fact]
    public void Ligne_rendue_ticket_pdf_et_scanner_absent()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        // Produit retiré du panier : la ligne de l'ordonnance revient (Retirer, « − » jusqu'à zéro) ; remplacé par un équivalent : non
        Assert.Contains("(lo.Traitee, lo.ProduitAjoute) = (true, choix.ProduitId);", caisse);
        Assert.Equal(3, caisse.Split("RemettreLigneOrdonnanceSiRetire(l.ProduitId)").Length);
        Assert.Contains("foreach (var lo in lignesOrdonnance.Where(o => o.ProduitAjoute == rupture.ProduitId)) lo.ProduitAjoute = alt.ProduitId;", caisse);
        // Imprimante introuvable : ticket ouvert en PDF à l'écran, avec la raison
        Assert.Contains("var introuvable = Tickets.ImprimanteFichier ? null : Tickets.ImprimanteIntrouvable();", caisse);
        Assert.Contains("ticket {vente.Numero} ouvert en PDF à l’écran.", caisse);
        Assert.Contains("public string? ImprimanteIntrouvable()", Lire("Pharma.Desktop", "Services", "ImprimanteTickets.cs"));
        // Scanner absent : grisé mais visible, raison au survol, revérifié au survol
        Assert.Contains("disabled=\"@(lectureEnCours || scannerAbsent is not null)\"", caisse);
        Assert.Contains("<span title=\"@scannerAbsent\" @onmouseenter=\"VerifierScannerAsync\"", caisse);
        Assert.Contains("public static Task<string?> ScannerAbsentAsync()", Lire("Pharma.Desktop", "Services", "LectureOrdonnance.cs"));
    }

    /// <summary>Revue du 2026-12-16 : double encaissement, date de prescription écrasée, survol du scanner en erreur.</summary>
    [Fact]
    public void Corrections_de_la_revue_du_poste()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        var verrou = caisse.IndexOf("        enCours = true;\n        bool rappel;", StringComparison.Ordinal);
        Assert.True(verrou > 0 && verrou < caisse.IndexOf("rappel = await RappelTraitementsAsync(modePaiement);", StringComparison.Ordinal));
        Assert.Contains("if (rappel) { enCours = false; return; }", caisse);
        Assert.Contains("if (!datePrescriptionTouchee && e.DatePrescription is { } d", caisse);
        Assert.Contains("@bind:after=\"() => datePrescriptionTouchee = true\"", caisse);
        Assert.Contains("(datePrescription, datePrescriptionTouchee) = (dateOrd, true)", caisse);
        var lecture = Lire("Pharma.Desktop", "Services", "LectureOrdonnance.cs");
        var debut = lecture.IndexOf("public static Task<string?> ScannerAbsentAsync()", StringComparison.Ordinal);
        Assert.Contains("catch (Exception)\n", lecture[debut..lecture.IndexOf("private const int TypeScannerWia", StringComparison.Ordinal)]);
    }

    /// <summary>Demande du 2026-12-16 : « + » bloqué à 2 boîtes avec 18 en stock (lot de la ligne épuisé).</summary>
    [Fact]
    public void Plus_prend_le_lot_suivant()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("disabled=\"@(!PlusPossible(l))\"", caisse);
        Assert.Contains("@onclick=\"() => PlusAsync(l)\"", caisse);
        Assert.DoesNotContain("disabled=\"@(l.Quantite >= lot.Quantite)\"", caisse);
        Assert.Contains("await AjouterAsync(l.ProduitId, l.Nom, l.Prix, 1, viderSaisie: false);", caisse);
        Assert.Contains("BoitesStockAuPanier(l.ProduitId) < l.StockProduit", caisse);
    }

    /// <summary>
    /// Demande du 2026-12-16 (2 boîtes servies, 18 dans le lot suivant, « Quantité insuffisante » sans objet) : boîtes du traitement servies
    /// sur plusieurs lots, « Servir N boîtes », alerte seulement si le stock ne suffit pas, rappel d'encaissement sur un manque seulement.
    /// </summary>
    [Fact]
    public void Quantite_du_traitement_servie_tous_lots()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("if (!lo.BoitesEcrites && lo.DureeJours is not null && lo.Posologie is not null) servirAuTraitement.Add(choix.ProduitId);", caisse);
        Assert.Contains("if (traitementsVente is { } calcules && servirAuTraitement.Count > 0) await ServirAuTraitementAsync(calcules);", caisse);
        Assert.Contains("await AjouterAsync(produitId, l.Nom, l.Prix, manque, viderSaisie: false);", caisse);
        Assert.Contains("data-champ=\"servir_traitement\"", caisse);
        Assert.Contains("stock : @e.Stock : proposez un équivalent ou une délivrance partielle.", caisse);
        Assert.Contains("traitementsVente!.Count(l => AVerifier(l.ProduitId))", caisse);
        Assert.DoesNotContain("⚠ @avertissementLigne", caisse);
        Assert.Contains("l.SourceDuree, l.Avertissement, l.BoitesTraitement);", Lire("Pharma.Api", "Endpoints", "ConversionsDto.cs"));
    }

    /// <summary>
    /// Décision du titulaire du 2026-12-16 : la vente en tiers payant reste collée à l'ordonnance ; des boîtes en plus du traitement ne
    /// sont jamais coupées d'office en « payées par le patient » : rappel avant l'encaissement, « Ramener à N boîtes » ou « Vendre à part »
    /// (seconde vente au même patient, sans tiers payant, ouverte après l'encaissement) ; durée et posologie suivent l'équivalent.
    /// </summary>
    [Fact]
    public void Boites_en_plus_du_traitement_ramenees_ou_vendues_a_part()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("(e.Manque > 0 || (tiersPayant && e.EnPlus > 0))", caisse);
        Assert.Contains("data-champ=\"ramener_traitement\"", caisse);
        Assert.Contains("data-champ=\"vendre_a_part\"", caisse);
        Assert.Contains("Durée ou posologie non vérifiée : contrôlez-les d’abord.", caisse);
        Assert.Contains("await ChangerAsync(l, -retire, confirme: aPart, signaler: !aPart);", caisse);
        Assert.Contains("if (aPart.Count > 0) await OuvrirVenteAPartAsync(aPart, patientAPart, vente.Numero);", caisse);
        Assert.Contains("TransfererTraitement(rupture.ProduitId, alt);", caisse);
        Assert.Contains("TransfererTraitement(l.ProduitId, alt, remplacement: false);", caisse);
        Assert.DoesNotContain("EnPlusDuTraitement", caisse);
        Assert.DoesNotContain("EnPlusDuTraitement", Lire("Pharma.Application", "Caisse", "Encaisser.cs"));
    }
}
