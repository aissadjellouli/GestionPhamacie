namespace Pharma.Desktop.Services;

/// <summary>
/// Pictos des menus de gauche (demande du titulaire du 2026-12-08, maquette validée : un picto par écran de domaine, par thème et par
/// écran des Réglages, par groupe des Achats et par rubrique de l'accueil ; les rubriques d'un écran n'en ont pas). Un seul catalogue,
/// lu par NavDomaine, NavAdmin, GroupeMenu et le menu de la Caisse. Tracés SVG 24 × 24, trait de 2 px (stroke), couleur du texte.
/// Clés : adresse de l'écran (« stock », « admin/droits »), « theme:&lt;thème&gt; », « achats:&lt;groupe&gt; », « accueil:&lt;rubrique&gt; »,
/// et les entrées de la Caisse (adresse ou libellé).
/// </summary>
public static class IconesMenu
{
    private const string Cloche = "M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9 M10.3 21a1.9 1.9 0 0 0 3.4 0";
    private const string Cartons = "M21 8 12 3 3 8v8l9 5 9-5z M3 8l9 5 9-5 M12 13v8";
    private const string Inventaire = "M9 4h6v3H9z M9 5H6a1 1 0 0 0-1 1v14a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V6a1 1 0 0 0-1-1h-3 M9 14l2 2 4-4";
    private const string Registre = "M4 19.5A2.5 2.5 0 0 1 6.5 17H20V3H6.5A2.5 2.5 0 0 0 4 5.5z M4 19.5A2.5 2.5 0 0 0 6.5 22H20v-5";
    private const string Etiquette = "M20.6 13.4 13.4 20.6a2 2 0 0 1-2.8 0L3 13V3h10l7.6 7.6a2 2 0 0 1 0 2.8z M7.5 7.5h.01";
    private const string Loupe = "M11 19a8 8 0 1 0 0-16 8 8 0 0 0 0 16z M21 21l-4.3-4.3 M8 11h6";
    private const string Reseau = "M12 5m-2 0a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M5 19m-2 0a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M19 19m-2 0a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M12 7v4 M12 11l-6 6 M12 11l6 6";
    private const string Equipe = "M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2 M9 7m-4 0a4 4 0 1 0 8 0a4 4 0 1 0-8 0 M22 21v-2a4 4 0 0 0-3-3.9 M16 3.1a4 4 0 0 1 0 7.8";
    private const string Patient = "M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2 M12 7m-4 0a4 4 0 1 0 8 0a4 4 0 1 0-8 0";
    private const string Bouclier = "M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z M9 12l2 2 4-4";
    private const string Panier = "M3 4h2l2.4 10.2a2 2 0 0 0 2 1.6h7.7a2 2 0 0 0 2-1.5L21 8H6 M9 20h.01 M18 20h.01";
    private const string Liste = "M8 6h13 M8 12h13 M8 18h13 M3 6h.01 M3 12h.01 M3 18h.01";
    private const string Pourcent = "M19 5 5 19 M6.5 6.5m-2.5 0a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0 M17.5 17.5m-2.5 0a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0";
    private const string Document = "M6 2h9l5 5v15H6z M14 2v6h6 M9 13h6 M9 17h6";
    private const string Courbe = "M3 3v18h18 M7 14l4-4 3 3 5-6";
    private const string Barres = "M4 20V10 M10 20V4 M16 20v-7 M22 20H2";
    private const string Calendrier = "M3 4h18v18H3z M16 2v4 M8 2v4 M3 10h18";
    private const string Repere = "M20 10c0 6-8 12-8 12S4 16 4 10a8 8 0 0 1 16 0z M12 10m-3 0a3 3 0 1 0 6 0a3 3 0 1 0-6 0";
    private const string Gelule = "M10.5 20.5a5 5 0 0 1-7-7l10-10a5 5 0 0 1 7 7z M8.5 8.5l7 7";
    private const string Pouls = "M3 12h4l3-9 4 18 3-9h4";
    private const string DataMatrix = "M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h3v3h-3z M20 14v.01 M14 20v.01 M20 20h.01 M17 17h4v4";
    private const string Carte = "M3 6h18v12H3z M3 10h18 M7 15h4";
    private const string Imprimante = "M6 9V3h12v6 M6 18H4v-7h16v7h-2 M6 14h12v7H6z";
    private const string Base = "M12 3c4.4 0 8 1.3 8 3s-3.6 3-8 3-8-1.3-8-3 3.6-3 8-3z M4 6v12c0 1.7 3.6 3 8 3s8-1.3 8-3V6 M4 12c0 1.7 3.6 3 8 3s8-1.3 8-3";
    private const string Serveur = "M3 3h18v7H3z M3 14h18v7H3z M7 6.5h.01 M7 17.5h.01";
    private const string Synchro = "M21 12a9 9 0 0 1-15.5 6.2L3 16 M3 12a9 9 0 0 1 15.5-6.2L21 8 M21 3v5h-5 M3 21v-5h5";
    private const string Outil = "M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.6 2.6-2.4-.6-.6-2.4z";
    private const string Officine = "M3 21h18 M5 21V8l7-5 7 5v13 M10 13h4 M12 11v4";
    private const string Ecran = "M3 4h18v12H3z M8 20h8 M12 16v4";
    private const string Vitrine = "M3 9l1.5-5h15L21 9 M3 9h18v12H3z M9 21v-6h6v6";
    private const string Ordonnance = "M6 2h9l5 5v15H6z M14 2v6h6 M9 12h2a2 2 0 0 1 0 4H9v-4 M9 16v3 M11 16l3 3";
    private const string Cadeau = "M20 12v10H4V12 M2 7h20v5H2z M12 22V7 M12 7H7.5a2.5 2.5 0 0 1 0-5C11 2 12 7 12 7z M12 7h4.5a2.5 2.5 0 0 0 0-5C13 2 12 7 12 7z";
    private const string Import = "M12 3v12 M7 10l5 5 5-5 M5 21h14";
    private const string Doublon = "M8 8h12v12H8z M4 16V4h12";
    private const string Reglages = "M4 21v-7 M4 10V3 M12 21v-9 M12 8V3 M20 21v-5 M20 12V3 M1 14h6 M9 8h6 M17 16h6";
    private const string Billets = "M3 7h18v10H3z M12 12m-2 0a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M7 7v10 M17 7v10";
    private const string Balance = "M12 3v18 M5 21h14 M3 7h18 M6 7l-3 7a3 3 0 0 0 6 0z M18 7l-3 7a3 3 0 0 0 6 0z";
    private const string Banque = "M3 21h18 M3 10h18 M5 6l7-3 7 3 M6 10v11 M10 10v11 M14 10v11 M18 10v11";
    private const string Liasse = "M8 2h10a2 2 0 0 1 2 2v14 M4 6h12v16H4z M8 12h4 M8 16h4";
    private const string Horloge = "M12 12m-9 0a9 9 0 1 0 18 0a9 9 0 1 0-18 0 M12 7v5l3 3";
    private const string Sablier = "M7 3h10 M7 21h10 M8 3v4l4 5-4 5v4 M16 3v4l-4 5 4 5v4";
    private const string Lune = "M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z";
    private const string Telephone = "M7 2h10v20H7z M11 18h2";
    private const string Camion = "M1 4h13v12H1z M14 9h4l3 3v4h-7 M5.5 18.5m-2 0a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M17.5 18.5m-2 0a2 2 0 1 0 4 0a2 2 0 1 0-4 0";
    private const string Retour = "M9 14 4 9l5-5 M4 9h11a5 5 0 0 1 0 10h-3";
    private const string Alerte = "M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z M12 9v4 M12 17h.01";
    private const string Points = "M5 12h.01 M12 12h.01 M19 12h.01";
    private const string Soleil = "M12 12m-4 0a4 4 0 1 0 8 0a4 4 0 1 0-8 0 M12 2v2 M12 20v2 M4.9 4.9l1.4 1.4 M17.7 17.7l1.4 1.4 M2 12h2 M20 12h2 M4.9 19.1l1.4-1.4 M17.7 6.3l1.4-1.4";
    private const string Enveloppe = "M3 5h18v14H3z M3 7l9 6 9-6";
    private const string Tiroir = "M3 13h18v7H3z M5 13l2-8h10l2 8 M10 16h4";
    private const string Cadenas = "M5 11h14v10H5z M8 11V7a4 4 0 0 1 8 0v4";

    private static readonly Dictionary<string, string> Traces = new(StringComparer.Ordinal)
    {
        // Écrans des domaines (Services/Domaines)
        [""] = Cloche, ["stock"] = Cartons, ["inventaire"] = Inventaire, ["stock/registre"] = Registre, ["stock/etiquettes"] = Etiquette,
        ["tracabilite"] = Loupe, ["reseau"] = Reseau, ["achats"] = Camion, ["echanges"] = Synchro,
        ["factures"] = Document, ["tresorerie"] = Billets, ["dettes"] = Balance, ["financements"] = Banque, ["personnel"] = Equipe, ["chifa"] = Carte, ["bordereaux-chifa"] = Liasse,
        ["patients"] = Patient, ["patients/droits-chifa"] = Horloge, ["patients/attente"] = Sablier, ["patients/instances"] = Horloge, ["patients/restes-ordonnance"] = Liste, ["patients/gardes"] = Lune, ["patients/qarib"] = Ordonnance, ["patients/droits-personnes"] = Cadenas,
        ["rapports"] = Barres, ["pilotage-financier"] = Courbe, ["pilotage-qarib"] = Telephone, ["surveillance"] = Bouclier,
        // Thèmes et écrans des Réglages (NavAdmin)
        ["theme:Équipe"] = Equipe, ["theme:Caisse et contrôle"] = Bouclier, ["theme:Fiscal"] = Document, ["theme:Stock et alertes"] = Cartons,
        ["theme:Produits"] = Gelule, ["theme:Chifa"] = Carte, ["theme:Matériel et sauvegardes"] = Serveur, ["theme:Pharmacie et offre"] = Officine, ["theme:Protection des données"] = Cadenas,
        ["theme:Reprise de données"] = Import,
        // Accueil des Réglages (simplification S1, 2026-12-08) : « Tous les réglages » (grille) et retour vers lui depuis un écran
        ["admin"] = Reglages, ["admin:retour"] = Retour,
        ["admin/droits"] = Equipe, ["admin/notifications"] = Cloche, ["admin/caisse"] = Panier, ["admin/controle-interne"] = Bouclier, ["admin/motifs"] = Liste,
        ["admin/reglage-fiscal"] = Document, ["admin/taux-tva"] = Pourcent, ["admin/seuils"] = Courbe, ["admin/saisons"] = Calendrier,
        ["admin/emplacements"] = Repere, ["admin/reglage-tracabilite"] = Loupe, ["admin/psychotropes"] = Registre, ["admin/prestations"] = Pouls,
        ["admin/indications"] = Gelule, ["admin/contenances"] = Cartons, ["admin/nomenclature"] = Liste, ["admin/serialisation"] = DataMatrix,
        ["admin/centres-payeurs"] = Carte, ["admin/conflits-facture-chifa"] = Doublon, ["admin/traitements-chifa"] = Liste, ["admin/nomenclature-cnas"] = Liste, ["admin/historique-chifa"] = Import,
        ["admin/imprimantes"] = Imprimante, ["admin/sauvegardes"] = Base, ["admin/second-serveur"] = Serveur, ["admin/securite-base"] = Cadenas, ["admin/protection-donnees"] = Cadenas, ["admin/materiel"] = Outil,
        ["admin/synchronisation"] = Synchro, ["admin/pharmacie"] = Officine, ["admin/postes"] = Ecran, ["admin/reseau"] = Reseau, ["admin/vitrine"] = Vitrine,
        ["admin/qarib"] = Ordonnance, ["admin/offre"] = Cadeau, ["admin/reprise"] = Import, ["admin/doublons-import"] = Doublon, ["admin/profils-reprise"] = Reglages,
        // Achats (un seul écran : ses groupes) et accueil (ses rubriques)
        ["achats:Commandes"] = Panier, ["achats:Ruptures"] = Alerte, ["achats:Réceptions"] = Camion, ["achats:Retours"] = Retour, ["achats:Autres"] = Points,
        ["accueil:jour"] = Soleil, ["accueil:ecarts"] = Balance, ["accueil:non-envoyees"] = Enveloppe,
        // Caisse (NavCaisse : adresse ou libellé de l'entrée)
        ["caisse"] = Panier, ["Ouvrir la caisse"] = Panier, ["caisse?rubrique=annulation"] = Retour, ["Annulation ou retour"] = Retour,
        ["caisse?rubrique=credit"] = Billets, ["Encaisser une dette"] = Billets, ["tiroir"] = Tiroir, ["Ouvrir le tiroir"] = Tiroir, ["bon"] = Imprimante,
        ["caisse/etat"] = Barres, ["cloture?releve=true"] = Synchro, ["Relève d’équipe"] = Synchro, ["cloture"] = Cadenas, ["Clôturer la caisse"] = Cadenas,
        // Zones de saisie de la caisse (2026-12-14) : personne devant la zone patient, boîte sur la zone produit
        ["caisse:patient"] = Patient, ["caisse:produit"] = Cartons
    };

    /// <summary>Tracé du picto d'une entrée ; null si l'entrée n'en a pas.</summary>
    public static string? Trace(string? cle) => cle is not null && Traces.TryGetValue(cle, out var t) ? t : null;

    /// <summary>Clés du catalogue (contrôle : chaque écran de domaine et des Réglages a son picto).</summary>
    public static IEnumerable<string> Cles => Traces.Keys;
}
