# Comparaison des fonctionnalités : Tracodex Officine et deux autres logiciels (2026-12-01)

> Étude interne. Les autres logiciels sont désignés par une lettre :
> - **Logiciel A** : vu sur un enregistrement d'écran d'une vente Chifa (30/11/2026, 45 étapes) et sur les pages publiques de son éditeur.
> - **Logiciel B** : vu sur les images et vidéos analysées le 15/11/2026 (étude interne hors dépôt).
>
> Notre colonne vient de `docs/fonctionnalites.md`, `docs/regles-metier.md`, `docs/chifa.md` et du code. Les colonnes A et B ne
> reflètent que ce qui a été **vu ou annoncé** : « ? » veut dire « non vu », pas « absent ».

Légende : ✔ présent · ◐ partiel ou en cours · ✘ absent · ? non vu · ★ nouveauté (nous seuls, d'après ce qu'on a vu)

## Chifa et conventions

| Fonctionnalité | Nous | Logiciel A | Logiciel B | |
|---|---|---|---|---|
| Saisie de la vente directement dans CHIFA-Officine | ✘ (P1 proposé) | ✔ | ✘ (saisie dans CHIFA, puis récupération) | avance de A |
| Contrôle avant signature : produits de CHIFA comparés au stock, différence en rouge | ◐ (après signature, par le QR) | ? | ✔ | avance de B |
| « CHIFA non traitées » : factures signées pas encore sorties du stock, filtre par mois | ✘ (P2 proposé) | ✔ (import annoncé) | ✔ | leur avance |
| « Exclure du traitement » une ordonnance Chifa | ✘ | ? | ✔ | |
| « Saisie dans Chifa par » (qui a saisi) | ✘ | ? | ✔ | |
| Nombre de vignettes affiché en grand | ✘ | ✔ (sur le reçu) | ✔ | |
| Majoration (20 % produit local, 10 %) et FAE calculés | ◐ (lot en cours) | ✔ | ? | |
| Nomenclature CNAS, produit reconnu au scan du volet | ◐ (lot en cours) | ? | ✔ (mise à jour de la nomenclature, annoncée) | |
| Scan du QR du volet, écarts de prix Chifa et seuil | ✔ | ? | ? | ★ |
| Bordereaux, rejets, créances des organismes par ancienneté | ✔ | ? | ◐ (journaux Chifa) | ★ |
| Retours Chifa corrigés au prorata, liste « à corriger dans CHIFA » | ✔ | ? | ? | ★ |
| Ventes militaires (CVM / MDN) | ◐ | ✔ | ✔ (écran dédié) | |
| Pastilles « +75 ans », « MC » | ✘ | ✔ | ? | |

## Caisse

| Fonctionnalité | Nous | Logiciel A | Logiciel B | |
|---|---|---|---|---|
| Ligne de vente avec lot, péremption, stock | ✔ | ✔ | ✔ | |
| Gros afficheur du total | ◐ | ✔ | ✔ | |
| Prestations (tension, glycémie…) | ✔ | ? | ✔ | |
| Crédit avec plafond, paiement des dettes (espèces, chèque, TPE) | ✔ | ✔ | ✔ | |
| Ventes en instance ou en attente | ✔ (partagées en temps réel entre postes) | ✔ | ◐ (motifs d'instance) | ★ |
| Motif d'ouverture du tiroir | ✔ (liste réglable) | ? | ✔ | |
| Retour client | ✔ (motif, lot, droit) | ? | ◐ (quantités négatives) | plus sûr chez nous |
| Date de vente modifiable | ✘ (volontaire : risque de fraude) | ? | ✔ | |
| Ordonnance scannée et lue (OCR), aide aux manuscrites | ✔ | ? | ? | ★ |
| Alerte « équivalent en stock » avant de chercher ailleurs | ✔ | ? | ? | ★ |
| Produit redevenu disponible : patient prévenu | ✔ | ? | ? | ★ |
| Connexion par carte ou code-barres | ◐ (code comptoir) | ? | ✔ | |

## Stock, réseau, gestion

| Fonctionnalité | Nous | Logiciel A | Logiciel B | |
|---|---|---|---|---|
| Péremption (périmés, bientôt périmés), alertes de rupture | ✔ | ✔ | ✔ | |
| Corriger le prix, le lot ou la péremption d'une entrée | ◐ | ? | ✔ | |
| Traçabilité par boîte (Data Matrix ou étiquette), rappel de lot | ✔ | ? | ? | ★ |
| Registre des psychotropes chaîné et scellé | ✔ | ? | ? | ★ |
| Inventaire tournant, page mobile en rayon | ✔ | ? | ◐ (application mobile, contenu non vu) | ★ |
| Commandes multi-grossistes et saisonnières (Ramadan, été, hiver) | ✔ | ? | ◐ (achats) | ★ |
| Échange de stock entre pharmacies (groupe, réseaux, cascade, orientation, gardes) | ✔ | ? | ◐ (« transferts » entre stocks) | ★ |
| Indications thérapeutiques (recherche « toux », « fièvre ») | ✔ (liaison en masse par DCI, pastille à la caisse) | ? | ✔ (table) | |
| Listes réglables (charges, motifs, laboratoires…) | ✔ | ? | ✔ | |
| Trésorerie, recette, journaux, statistiques | ✔ | ✔ | ✔ | |
| Prêts, financements, pilotage financier | ✔ | ? | ? | ★ |
| GED (ordonnances, factures, rapports archivés) | ✔ | ? | ? | ★ |
| Journal fiscal chaîné, tickets sans trou, clôture scellée | ✔ | ? | ? | ★ |
| Débloquer les produits après un arrêt anormal | inutile (rien ne reste bloqué) | ? | ✔ (bouton) | mieux chez nous |
| 2e serveur en réplication, bascule des postes | ✔ | ? | ? | ★ |
| Serveur central multi-officines, conservation 6 ans | ✔ | ? | ? | ★ |
| Base de données | PostgreSQL | SQL Server (annoncé) | ? | |

## Ce qu'il reste à prendre, par priorité

1. **Contrôle avant signature** (B) : comparer la facture CHIFA avec le stock avant la signature, différence affichée.
2. **« CHIFA non traitées »** (A et B) : dépend de la lecture des fichiers de CHIFA-Officine (P2, étude de la passerelle).
3. **Petits ajouts Chifa** : nombre de vignettes, « Saisie dans Chifa par », « Exclure du traitement », pastilles « +75 ans » / « MC ».
4. ~~**Indications thérapeutiques** pour le conseil au comptoir~~ : fait (lot C, 2026-12-01) ; reste au titulaire à relier ses produits.
5. **Écran CVM / MDN** complet.
6. **Saisie dans CHIFA-Officine** (A) : seulement par voies sûres (P1 : liste avec codes CNAS et codes-barres) ; la simulation du
   clavier reste écartée (décision du 2026-11-15).

## En résumé

- **Leur avance** : le lien direct avec CHIFA-Officine (saisie pour A, récupération et contrôle avant signature pour B).
- **Notre avance** : tout ce qui suit la vente Chifa (QR du volet, écarts, bordereaux, créances, retours), la traçabilité,
  les psychotropes, le fiscal chaîné, le réseau d'officines, les serveurs et la GED.
- **En cours chez nous** : majoration et FAE, nomenclature CNAS (lot Chifa).

Sources : enregistrement d'écran du 30/11/2026 ; études internes hors dépôt du 15/11/2026 et du 01/12/2026 (majoration, reprise,
nomenclature, passerelle CHIFA-Officine) ; pages publiques des éditeurs (consultées le 2026-12-01).
