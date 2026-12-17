namespace Pharma.Architecture.Tests;

/// <summary>
/// Règle des listes (docs/charte-graphique.md) : tout tableau dont le nombre de lignes peut grandir est paginé et filtré.
/// Un composant qui affiche plus de tableaux que de paginations doit figurer ci-dessous, avec le nombre de tableaux non paginés
/// admis et la raison (tableau borné par nature, ou exception choisie par le pharmacien). Un nouveau tableau sans pagination
/// fait échouer le test : soit on le pagine, soit on justifie l'exception ici.
/// </summary>
public class ListesTests
{
    /// <summary>Composant → (tableaux non paginés admis, raison).</summary>
    private static readonly Dictionary<string, (int Admis, string Raison)> Exceptions = new()
    {
        ["Achats/EtiquetagerLots.razor"] = (1, "reçoit une page déjà paginée par l'écran qui l'affiche"),
        ["Achats/OngletCommandes.razor"] = (1, "lignes d'un bon de commande (détail d'un document)"),
        ["Achats/OngletReceptions.razor"] = (1, "lignes de la livraison en cours de saisie (détail d'un document)"),
        ["Achats/OngletReglements.razor"] = (2, "factures restant dues d'un grossiste, et récapitulatif des 20 derniers règlements (historique complet : relevé paginé)"),
        ["Achats/OngletRetours.razor"] = (1, "lignes d'un retour fournisseur (détail d'un document)"),
        ["Achats/PanneauInventaireComplet.razor"] = (1, "rayons de l'officine (bornés)"),
        ["Pages/Personnel.razor"] = (3, "membres du personnel de l'officine (quelques personnes) ; avances et salaires d'un seul membre (une ou deux lignes par mois)"),
        ["Caisse/FenetreRapprochementVolet.razor"] = (1, "lignes d'un volet Chifa face à celles d'une vente (détail d'un document)"),
        ["Caisse/FenetreAnciennesOrdonnances.razor"] = (1, "anciennes ordonnances d'UN patient dans l'âge maximal (24 mois au plus) : 50 au plus, plafond du serveur, dans son cadre défilant (script 233, 2026-12-11)"),
        ["Caisse/FenetreFactureChifaOfficine.razor"] = (1, "lignes d'une facture signée de CHIFA-Officine, lue dans la copie de STOCK.mdb (détail d'un document, lot B, 2026-12-01)"),
        ["Pages/Caisse.razor"] = (5, "contrôle avant signature, liste CHIFA dans CHIFA-Officine et durée et posologie de la vente (2026-12-16) : une ligne par produit du panier en cours, au plus 200 (détail d'un document, lots B et P1, 2026-12-01) ; instances d'ordonnance ouvertes du patient choisi, 10 au plus par le réglage, et ses restes d'ordonnance, 50 au plus (lot 3b, 2026-12-11)"),
        ["Mise/JournalFiscal.razor"] = (2, "récapitulatif TVA par taux (borné) et sceaux de la période (une clôture par caisse et par jour, période limitée à un an, cadre défilant)"),
        ["Mise/FenetreAutorisation.razor"] = (1, "détail d'une demande d'autorisation : lignes du panier concernées (détail d'un document)"),
        ["Factures/EditeurFacture.razor"] = (1, "ventes à cocher pour une facture (période et destinataire choisis)"),
        ["Factures/PanneauMedecins.razor"] = (1, "résultats d'une recherche (dès 2 lettres, plafonnée par le serveur)"),
        ["Mise/IntegriteJournaux.razor"] = (1, "journaux chaînés : bornés (un par journal protégé et clé de chaîne, 2026-11-16)"),
        ["Pages/AdminSecondServeur.razor"] = (1, "serveurs de l'officine : bornés par nature (le principal et le 2e serveur, 2026-11-16)"),
        ["Pages/AdminDroits.razor"] = (1, "droits par rôle (matrice bornée par nature, filtrée par module à l'écran) ; les utilisateurs sont paginés et filtrés par le serveur (2026-12-05)"),
        ["Pages/AdminOffre.razor"] = (1, "codes d'activation de l'offre : quelques-uns par an (un par renouvellement), script 172, 2026-11-26"),
        ["Mise/TauxTvaReglage.razor"] = (2, "taux de TVA (quelques taux) et catégories de produits (une dizaine) : bornés par nature, script 171, 2026-11-26"),
        ["Mise/ContenancesManquantes.razor"] = (1, "aperçu d’un import de contenances (2026-11-26) : fenêtre au-dessus de l’écran, 200 lignes "
            + "de chaque sorte au plus, dans son cadre défilant ; la liste des produits, elle, est paginée"),
        ["Financements/FichePret.razor"] = (1, "remboursements anticipés d’un prêt (script 170, 2026-11-26) : quelques-uns au plus par prêt, "
            + "bornés par nature (chacun diminue le capital restant dû)"),
        ["Pages/AdminNotifications.razor"] = (1, "destinataires des notifications (quelques personnes)"),
        ["Pages/AdminSynchronisation.razor"] = (5, "réglages communs proposés par le titulaire à distance (lot S7.4, 2026-11-21) : avant / après d'une proposition, 9 réglages au plus (panneau de la rubrique et fenêtre des ordres) ; "
            + "11 tables de réglages que le serveur central peut mutualiser : liste fermée, bornée par nature (2026-11-16, lot M7) ; "
            + "intégrité au central (lot S4, 2026-11-17) : 20 dernières anomalies au plus (plafond du serveur central) ; "
            + "restaurations constatées (lot S6.5, 2026-11-19) : une ligne par restauration de la base, rare par nature (plus de 2 en 12 mois : « à justifier »)"),
        ["Pages/Gardes.razor"] = (2, "pharmacies de garde du jour dans la zone de l'officine (200 au plus, plafond du serveur central) et gardes de l'officine des 30 prochains jours (60 au plus) : listes bornées par la base centrale (script 063, lot RSG, 2026-11-29), chacune dans son cadre défilant ; le tableau complet de la zone se lit et se filtre au central"),
        ["Pages/ReseauStock.razor"] = (3, "officines du groupe du titulaire qui répondent à une recherche : bornées par nature (officines d'un même titulaire, RS2, 2026-11-29) ; officines d'un réseau qui peuvent fournir : 20 au plus par réponse (RS4, script central 062, 2026-11-29) ; recherche en cascade : 20 officines au plus par réponse (réglage de l'éditeur, script central 067, 2026-11-30 ; « Élargir » ajoute au plus 20 par clic) ; le journal des consultations, lui, est paginé"),
        ["Pages/AdminSaisons.razor"] = (2, "saisons proposées (huit, bornées par le script 191, 2026-11-29) et occurrences des saisons à dates mobiles (trois saisons au plus, deux occurrences chacune) : listes bornées par nature, dans leur cadre défilant ; les familles de produits, elles, sont paginées et filtrées"),
        ["Pages/AdminPsychotropes.razor"] = (1, "règles d'alerte du registre des psychotropes (quatre, bornées par le script 117, 2026-11-16)"),
        ["Pages/AdminReprise.razor"] = (5, "champs d'une cible de reprise et vérification après chargement (bornés) ; rapport de reprise (2026-11-29, script 190) : fichiers lus (un par catégorie, six au plus), lignes par catégorie (six au plus) et totaux de contrôle (sept indicateurs) ; la liste des rapports et celle des lignes rejetées sont paginées"),
        ["Pages/AdminProfilsReprise.razor"] = (1, "champs d'une cible dans la fenêtre d'édition d'un profil de reprise (bornés, 2026-11-16)"),
        ["Pages/BordereauxChifa.razor"] = (2, "fiche d'un bordereau (détail d'un document) : ses paiements (quelques virements) et son historique (200 dernières entrées) ; ses factures sont paginées"),
        ["Pages/Dettes.razor"] = (1, "échéancier par ancienneté (synthèse de trois tranches)"),
        ["Pages/EtatCaisse.razor"] = (2, "ventes par employé et comptages intermédiaires d'une session de caisse"),
        ["Pages/Factures.razor"] = (2, "lignes d'une facture et ses versions (détail d'un document)"),
        ["Pages/PilotageFinancier.razor"] = (2, "rejets Chifa par motif (motifs réglables, bornés) et TVA par taux (bornée), 2026-11-16, lot 11"),
        ["Pages/AdminMateriel.razor"] = (2, "fenêtres « Demander un devis » (formules et matériel choisis : 20 lignes au plus, script central 108) et lignes d'UNE demande ou d'UN devis (détail d'un document), dans leur cadre défilant, service matériel lot 5 (2026-12-08) ; l'offre, le matériel et le suivi, eux, sont filtrés et paginés"),
        ["Pages/PilotageQarib.razor"] = (1, "comparaison Qarib / autres ordonnances : deux lignes fixes (une par famille), lot 5 (2026-12-06) ; le détail, lui, est paginé"),
        ["Caisse/FenetreRetraitQarib.razor"] = (1, "produits mis de côté d'UNE réservation Tracodex Qarib (30 au plus, plafond du serveur central pour les lignes désignées) : détail d'un document, dans son cadre défilant, lot E3 (2026-12-05)"),
        ["Qarib/QaribLignes.razor"] = (1, "produits désignés par le pharmacien sur une ordonnance (60 au plus, saisis un par un, dans leur cadre défilant) : borné par nature, lot E1 (2026-12-04)"),
        ["Qarib/QaribComplements.razor"] = (1, "produits manquants d'UN complément à confirmer (quelques lignes, détail d'une ligne de la liste paginée), lot E1 (2026-12-04) ; la liste des compléments, elle, est paginée"),
        ["Qarib/QaribRefusSuivi.razor"] = (1, "refus par employé : une ligne par employé ayant décliné sur 30 jours, borné par l'équipe ; les derniers refus sont paginés (script 216, 2026-12-05)"),
        ["Pages/Echanges.razor"] = (3, "échanges entre officines (script 222) : solde découpé par jour, mois ou année (période bornée par le serveur : 400 jours, 20 ans ou 100 ans), produits du nouvel échange (50 au plus) et échanges non compensés d'un confrère (décision du 2026-12-09 : 200 au plus, dans une fenêtre) ; les échanges, demandes, balance par confrère, confrères et règlements sont paginés et filtrés"),
        ["Caisse/FenetreReceptionConfrere.razor"] = (2, "arrivée d'un produit demandé à un confrère (décisions du 2026-12-09) : produits de la demande seulement, puis leur stock avant et après l'entrée"),
        ["Mise/VitrineHoraires.razor"] = (1,"semaine type de Tracodex Qarib : sept jours fixes (dimanche à samedi), bornés par nature, dans leur cadre défilant (lot V2, 2026-12-01) ; les exceptions, elles, sont paginées et filtrées"),
        ["Pages/Rapports.razor"] = (7, "ventes par jour d'une période (un an au plus), récapitulatifs des pertes et dons (synthèses de la période), grille d'affluence : sept jours fixes (lundi à dimanche), bornés par nature (2026-12-06), remises et dons par caissier et par poste : une ligne par caissier et par poste, bornés par l'équipe (2026-12-07), durées de service par caissier, par poste et par motif de mise en attente : bornés par l'équipe, les postes et la liste des motifs (script 220), activité par vendeur : une ligne par employé (2026-12-07) ; les patients bénéficiaires, eux, sont paginés"),
    };

    [Fact]
    public void Chaque_tableau_qui_peut_grandir_est_pagine()
    {
        var composants = Path.Combine(RacineDepot(), "src", "Pharma.Desktop", "Composants");
        var ecarts = new List<string>();
        foreach (var f in Directory.GetFiles(composants, "*.razor", SearchOption.AllDirectories))
        {
            var texte = File.ReadAllText(f);
            var nonPagines = Compter(texte, "<table") - Compter(texte, "<Pagination ");
            if (nonPagines <= 0) continue;
            var nom = Path.GetRelativePath(composants, f).Replace('\\', '/');
            if (!Exceptions.TryGetValue(nom, out var e)) ecarts.Add($"{nom} : {nonPagines} tableau(x) sans pagination, ni exception justifiée");
            else if (nonPagines > e.Admis) ecarts.Add($"{nom} : {nonPagines} tableau(x) sans pagination pour {e.Admis} admis ({e.Raison})");
        }
        Assert.True(ecarts.Count == 0, "Règle des listes : " + string.Join(" ; ", ecarts));
    }

    [Fact]
    public void Les_exceptions_designent_des_composants_existants()
    {
        var composants = Path.Combine(RacineDepot(), "src", "Pharma.Desktop", "Composants");
        var absents = Exceptions.Keys.Where(n => !File.Exists(Path.Combine(composants, n))).ToList();
        Assert.True(absents.Count == 0, "Exceptions sans composant (renommé ou supprimé) : " + string.Join(", ", absents));
    }

    private static int Compter(string texte, string motif)
    {
        var n = 0;
        for (var i = texte.IndexOf(motif, StringComparison.Ordinal); i >= 0; i = texte.IndexOf(motif, i + motif.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    private static string RacineDepot()
    {
        if (Environment.GetEnvironmentVariable("PHARMA_RACINE_DEPOT") is { Length: > 0 } racine) return racine;
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }
}
