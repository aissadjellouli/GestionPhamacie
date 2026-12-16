# Reste à faire : synthèse

## Style du poste repris au central et dans Qarib (go du titulaire du 2026-12-15) : fait, commité (3f2ea5e5 poste, 7892336f central et Qarib)

Fait : jetons communs (mêmes noms et valeurs dans les trois feuilles, clair et sombre, test `JetonsCommunsTroisFeuillesTests`),
coins de 8 px, relief vert et sélection en bronze, 44 px, focus en jeton `--focus` (2 px sur les champs) ; central : menu du haut, menu latéral,
onglets, puces, rubriques en boutons, Délais et seuils à 44 px ; Qarib : onglets, puces, boutons secondaires, langues, boutons des
cartes, cache `qarib-v14`. Détail et mesures : `docs/charte-graphique.md` « Mêmes règles pour le central et Qarib (2026-12-15) ».
**Reste** :
- Validé (titulaire, 2026-12-15) : domaines du menu du haut du central en majuscules (règle du poste) au lieu de la casse normale du 2026-12-02.
- Validé (titulaire, 2026-12-15) : menu latéral « Officines » de l'éditeur (15 entrées) gardé tel quel ; il défile dans sa colonne à 1 366 × 768 (déjà le cas avant).
- Poignée ronde « réduire / ouvrir le menu » (choix B du titulaire sur maquette, 2026-12-15) : faite au poste (domaines, Réglages, caisse), mesurée sur m108, commitée (3f2ea5e5) ; le central n'a pas de menu réductible.
- Qarib en arabe et en anglais mesuré le 2026-12-15 (390 × 844 et 1 366 × 768, clair et sombre, 7 pages) : 0 px en largeur, commandes à 44 px, coins de 8 px, sens de droite à gauche en arabe ; reste : Qarib sur un vrai téléphone non essayé.
- Homogénéisation (« homogénéise le style partout dans les 3 logiciels », 2026-12-15) : faite (relevé des écarts et corrections dans la charte) ; règle permanente : toute règle validée sur le poste est reportée au central et dans Qarib.
- Effet d'appui sur tous les boutons (2026-12-15, « ça le fait reculer puis avancer en bronze ») : fait dans les trois logiciels, vérifié en vrai (alignement 0 px, contraste au moins 5,27 pendant l'appui ; texte vert pendant l'appui validé), commité.
- Central (2026-12-15) : pages d'accès (connexion, code, mot de passe) en carte de 420 px (les champs prenaient toute la page) ; nom du compte de l'en-tête au contraste 4,87 au repos et 6,86 au survol (4,33 et 3,57 avant) ; commité (7892336f).
- Compteur d'alertes du menu « Stock » gardé sur l'écran des alertes, comme celui des Finances (2026-12-15) : fait, vérifié sur m108 (68 partout), commité (3f2ea5e5).
- Contour des champs actifs à 1,5 px dans les trois logiciels (2026-12-15) : fait, commité.
## Prévenir le patient par SMS, e-mail ou appel ; coordonnées vérifiées (lots A à D du 2026-12-15) : faits, commités (37362866, ea533c09, 3f2ea5e5)

Décisions du titulaire du 2026-12-15 ; règles : `docs/regles-metier.md` « Coordonnée exigée pour choisir un canal », « Prévenir le
patient : SMS, e-mail, appel et relais », notifications (lot C) et grossistes (lot D).
Fait : contrôle commun des coordonnées (`ControleCoordonnees`, lot A) ; canaux choisis par le patient avec la coordonnée sur place,
accord unique « par message », bouton « Prévenir » avec relais e-mail et « À appeler », message au vendeur, canal noté (lot B,
script officine 254) ; relais e-mail des alertes du titulaire, sinon bandeau (lot C) ; e-mail du confrère vérifié, bon par e-mail
seulement vers une adresse valable, fiche patient qui signale un numéro sans SMS (lot D).
Script 254 passé (tests en transaction annulée puis aller) sur `pharmacie_dev`, `pharmacie_test`, `pharmacie_test_m108_essai`
(sauvegardes `*_avant_254_20261215_0140.dump` dans `C:\MesAtlassian\sauvegardes-bd`) ; init officine à jour ; aucun script central.
Essai réel sur le poste m108 (2026-12-15) : patient sans mobile refusé pour le SMS, saisie gardée, mobile saisi sur place accepté ;
sans modem, « Prévenir » passe la demande « À appeler » avec le numéro et le dit au vendeur, « Appel fait » note le canal « appel »
et la ligne ne montre plus que « Prévenu par appel le … » ; sans modem avec SMS et e-mail choisis, l'e-mail de relais est parti par le
SMTP de la copie d'essai vers l'adresse de test donnée par le titulaire (un seul envoi, accepté par le serveur), ligne « Prévenu par
e-mail le … », fiche du patient d'essai remise sans adresse ensuite. Panneau de gauche de « Patients en attente » : il défilait déjà
avant le lot (commit 8bf52edf : 308 px sans patient, 528 px avec patient à 1 536 × 890) ; le choix des canaux ajoute environ 110 px
quand un patient est choisi (formulaire ouvert, toléré) ; l'écran lui-même ne défile pas.
**Reste** :
- SMS avec le vrai modem non essayé ; réception de l'e-mail de relais dans la boîte de test à confirmer par le titulaire.
- Quatre points validés par le titulaire (2026-12-15, « go ») : faits, 8 suites vertes, commités (3f2ea5e5) : (1) contour de focus `--focus` ambre foncé #B86408 en clair (contraste 3,93) ; (2) fiche et canaux en une seule écriture ; (3) numéro ou adresse vidé alors qu'un canal en a besoin : refusé ; (4) espace avant « F8 » dans « Ouvrir le tiroir ».
- Fiche patient (2026-12-15, « GO » du titulaire) : fait et essayé en réel, commité (ea533c09) ; les deux points restés ouverts (deux écritures, numéro vidé sans contrôle) sont réglés par les quatre points ci-dessus.
- Bronze plus clair de la sélection en thème clair (2026-12-15) : fait (jetons --bronze-selection*, charte à jour), mesuré sur la caisse,
  /admin, Patients en attente et la fiche patient (0 défilement, 0 rangée de hauteurs mélangées).
- Contour de focus des champs plus fin (2026-12-15) : fait (2 px décalé de 1 px, boutons 3 px), mesuré sur caisse, patients et attente,
  clair et sombre, hauteurs inchangées ; passé ensuite à 1,5 px, ambre foncé --focus en clair (contraste 3,93) : réglé.
- Formulaires « Nouveau patient » (2026-12-15, caisse et Patients › Fichier) : étiquette visible au-dessus de chaque champ, sans texte
  grisé à la place ; fait, mesuré clair et sombre à 1 536 × 890 et 1 366 × 768 (0 px de défilement, champs de 44 px, Créer et Annuler visibles).
- Relief + ombre de la sélection (2026-12-15, poste) : fait sans aucun déplacement (ombre --ombre-choisi sur le sélectionné, voisins
  aplatis et texte à 85 %, 4,58 / 6,12) ; mesuré sur 9 écrans, clair et sombre, deux tailles : 0 px d'écart d'alignement, 0 ombre
  coupée, 0 défilement. Reporté au central et dans Qarib ; commité.
- Texte du formulaire d'accord « par message » à valider par le titulaire / ANPDP [À VÉRIFIER].
- Format des numéros fixes à vérifier (ARPCE) [À VÉRIFIER].
- Points [À CONFIRMER] de `regles-metier.md` (revérification du choix, fixe sur la fiche, réglage « bons par e-mail » par grossiste,
  bandeau du SMS non relayé toujours actif).
- Commit sur demande.

## Carnet des opérations, loi 25-11 (lot du 2026-12-14) : sous-lot 1 et second volet du poste codés, commités le 2026-12-14

Décisions C1 à C6 du 2026-12-13 ; étude et état écart par écart : `docs/etude-carnet-registre-loi-25-11.md` § 9 ; règles :
`docs/regles-metier.md` « Carnet des opérations » ; registre des traitements prérempli : `docs/registre-activites-traitement.md`.
Fait : E1 motif de chaque ligne du journal des actions (déduit, jamais saisi en plus), E2 consultations des patients tracées (au choix,
jamais le texte tapé), E3 registre consulté, E4 exports nominatifs, chaînage SHA-256 différé du journal et poste (C3), vérification de nuit.
Script officine 252 passé (aller deux fois) sur `pharmacie_dev`, `pharmacie_test`, `pharmacie_test_m108_essai` (sauvegardes
`*_avant_252_20261214_0339.dump` dans `C:\MesAtlassian\sauvegardes-bd`) ; aucun script central.
Second volet du poste (script officine 253, 2026-12-14) : E5 (médecins, patients en crédit, suivi des dettes), E6 (lignes Qarib
supprimées à 30 jours), E7 (transmissions au central dans le carnet, destinataire de chaque action), E11 (`medecin_cree`,
`ordonnance_scannee`), E12 (ticket nominatif et facture client à chaque édition, réimpression signalée), E14 (écran Réglages ›
Protection des données › Carnet des opérations, extrait PDF/CSV pour l'ANPDP avec empreinte SHA-256, extrait inscrit), inventaire des
violations de données (ajout seul, échéance ANPDP 5 jours, pastille), C5 poste (avertissement sous le serveur SMTP). Passé (aller deux
fois) sur `pharmacie_dev`, `pharmacie_test`, `pharmacie_test_m108_essai` (sauvegardes `*_avant_253_20261214_1215.dump`).
**Reste** :
- Central (E1 central, E9, C5 central) : **fait le 2026-12-14** (script central 139 : motif des deux journaux, chaîne `acces-v2`,
  19 lectures et 3 écrans du journal tracés, avertissement de l'écran « Envoi des codes » ; gardes de rejeu posées dans 17 anciens
  scripts ; passé aller deux fois sur `pharmacie_cloud_dev` et `pharmacie_cloud_m105_essai`, copies `*_avant_139_20261214_1216`).
  Reste : nom de la rubrique lue dans la fiche d'une officine (aujourd'hui « ouverture de l'officine » seulement) ; écran « carnet » de
  l'éditeur et extrait pour l'autorité ; validation des motifs par le juriste.
- Carnet de la base Qarib (E10, T11) : **fait le 2026-12-14** (script Qarib 009, `journal_operation` en ajout seul, écrit par la base ;
  passé aller, retour, aller, aller sur `qarib_patient`, sauvegarde `qarib_patient_avant_009_20261214_122137.dump`). Reste : activer la
  purge et fixer la durée (6 ans proposés, purge désactivée) après avis du juriste ; extrait du carnet Qarib pour l'autorité (lecture en
  base seulement) ; chaînage ou sceau du carnet Qarib ; consultations du patient (`GET /moi`, export), appareils, sessions, messages et
  recours non inscrits.
- Consultations encore non tracées : avoir et proches lus hors comptoir, liste des demandes de droits des patients (E5, mineur).
  Réimpressions : le relevé, le reçu de crédit et le bordereau sont tracés à chaque édition sans drapeau « réimpression ».
- Sceau HMAC du carnet et de son extrait (la chaîne seule ne voit pas la suppression des dernières lignes non chaînées) ; l'extrait
  porte une empreinte SHA-256, pas une signature.
- Carnet : la recherche de médecins au comptoir écrit une trace par minute et par employé (volume à surveiller sur un gros poste).
- Poste absent pour les écritures faites dans la transaction d'une opération ou par la base ; lignes antérieures au script 252 hors chaîne.
- C5 : poste fait (script 253 : avertissement sans blocage sous le serveur SMTP de Réglages › Notifications, d'après le nom du
  serveur seulement : l'hébergement réel reste à vérifier auprès du fournisseur) ; central : fait le 2026-12-14.
- Registre des activités de traitement : document prérempli à compléter, dater et signer ; édition PDF par le logiciel non faite.
- Inventaire des violations de données : fait au poste (script 253). Reste : signalement de l'éditeur à l'officine sous 24 h (central) ;
  délai de notification à l'ANPDP tranché par le titulaire le 2026-12-14 (5 jours calendaires depuis la découverte) ; édition PDF de l'inventaire.
- Validation par le juriste : motif « par contexte », durées de conservation, fondements juridiques [À VÉRIFIER].
- Commit sur demande.

## Chiffrement des sauvegardes (lot du 2026-12-13, repris le 2026-12-14) : codé, commité le 2026-12-14

« Go chiffrement sauvegardes » du 2026-12-12 (seulement les sauvegardes ; règles : `docs/regles-metier.md` « Chiffrement des
sauvegardes » ; sécurité : `docs/securite-et-droits.md` ; exploitation : `docs/mise-en-production.md` « Sauvegardes chiffrées »).
Scripts officine 251 et central 138 passés sur `pharmacie_dev`, `pharmacie_test`, `pharmacie_test_m108_essai`, `pharmacie_cloud_dev` et
`pharmacie_cloud_m105_essai` (sauvegardes `*_avant_251_20261213_*.dump` dans `C:\MesAtlassian\sauvegardes-bd` et bases
`*_avant_138_20261213` ; aller-retour-aller refait le 2026-12-14 sur les copies d'essai). Miroir central `002_tables_miroir.sql`
régénéré (colonnes `derniere_alerte_non_chiffree` et `derniere_alerte_essai_restauration` de `parametre_sauvegarde`, table montante) et
repassé sur `pharmacie_cloud_dev` et `pharmacie_cloud_m105_essai` (copies `*_avant_002_251_20261214_*`) ; init central régénéré (001 à 138).
**Ordre de mise en service** : 002 et 138 au central, puis 251 et binaires des officines. Essai réel du 2026-12-14 sur
`pharmacie_test_m108_essai` : clé créée (fichier écrit et relu, copie au central), sauvegarde chiffrée (base `.dump.pochif` et 158
documents de la GED chiffrés), essais refusé (secret faux), réussi au mot de passe, réussi au code de secours (base temporaire supprimée) ;
0 px de défilement de page à 1536 × 890 et 1366 × 768, clair et sombre. Correctif issu de l'essai : création de la clé et journal dans
la même transaction (une clé orpheline de l'essai, id 1, a été retirée sur la copie d'essai). **Procédure (2026-12-14, décision du titulaire)** : la clé se crée à l'installation **avant** la première sauvegarde (mise en production, étape 11.2 et section « Sauvegardes chiffrées ») : aucune copie en clair de la GED n'existe alors sur le disque externe. Chiffrement de rattrapage des anciens documents de la GED en clair sur un disque externe : **non codé**, utile seulement si une officine a sauvegardé avant de créer sa clé (aucune à ce jour : pas encore en production ; disques de dev et de recette à effacer à la main). Aller-retour de la GED chiffrée validé le 2026-12-14 (158 documents de l'essai m108 déchiffrés identiques ; tests `RestaurationGedTests`). **Reste** : aucune copie « hors site » n'existe
dans le code (rien à chiffrer de plus ; à chiffrer le jour où elle sera codée) ; la copie de sécurité faite avant une restauration et le
script de dépannage `sauvegarde_pharmacie.ps1` restent en clair sur le serveur (limite connue) ; `restaurer_pharmacie.ps1` et
`basculer-pc-secours.ps1` ne déchiffrent pas (ils s'arrêtent et renvoient vers `Tracodex.Api.exe --dechiffrer-sauvegarde`) ; essai
d'impression de la feuille du code de secours sur une imprimante réelle [À VÉRIFIER] ; commit sur demande.

## Tracodex Qarib conforme (lot du 2026-12-13) : codé, commité le 2026-12-14

Décisions du titulaire du 2026-12-13 (`docs/veille-reglementaire.md` § 9 ; règles : `docs/regles-metier.md` « Tracodex Qarib conforme ») :
aucun prix nulle part (script central 137, tests d'architecture `QaribSansPrixTests`), mise de côté sans prix ni paiement ni obligation,
psychotropes exclus aussi par la classe au central, classement par distance (ordre neutre du jour dans une commune ; lot « promotions »
**abandonné**, numéros qarib 002 et officine 213 restent inutilisés), filtre prudent des produits sans ordonnance, Qarib fermé par défaut
(service patient fermé sans état reçu du central), consentements liés à l'empreinte SHA-256 du texte (script qarib 008), gardes « vendredi ».
Scripts passés (aller, retour, aller) : central 137 sur `pharmacie_cloud_dev` et `pharmacie_cloud_m105_essai` (copies
`*_avant_137_20261213_080137`), qarib 008 sur `qarib_patient` (`C:\MesAtlassian\sauvegardes-bd\qarib_patient_avant_008_20261213_080155.dump`).
**Ordre de mise en service** : script central 137 et binaire central, puis script qarib 008 et service patient, puis postes.
**Reste** : avis de l'Ordre et du juriste avant toute ouverture ; relecture des textes de consentement (arabe par un arabophone)
[À VÉRIFIER] ; liste officielle des produits sans ordonnance [À VÉRIFIER liste officielle] ; recherche hors ordonnance **non ouverte**
(règle prête, aucun écran) ; le renvoi d'une photo après « illisible » ne trace pas de nouveau consentement (le consentement d'envoi en
vigueur s'applique) ; commit sur demande.

## Registre des psychotropes, décret 19-379 (lot du 2026-12-13) : codé, commité le 2026-12-14

Script officine 250 passé sur `pharmacie_dev`, `pharmacie_test` et `pharmacie_test_m108_essai` (sauvegardes `*_avant_250_20261213_0620.dump`
dans `C:\MesAtlassian\sauvegardes-bd`). **À vérifier ou décider** : « date de soin » et colonne « Prescription » de l'annexe 13
[À VÉRIFIER DSP] ; adresse et n° d'identité du malade à rendre obligatoires pour les psychotropes ? (aujourd'hui « à compléter ») [À DÉCIDER] ;
forme de la notification et de l'inventaire trimestriel exigée par la DSP [À VÉRIFIER] ; correspondance code DCI ↔ catalogue réel des
produits à risque avéré [À VÉRIFIER] ; quantité de l'art. 27 contrôlée sur la durée saisie, pas sur la posologie ; plateforme de la commission :
aucune (adaptateur factice).

## Petits correctifs de conformité (lot du 2026-12-13) : codés, commités le 2026-12-14

Scripts officine 246 à 249 et central 135 passés sur `pharmacie_dev`, `pharmacie_test`, `pharmacie_test_m108_essai`, `pharmacie_cloud_dev`
et `pharmacie_cloud_m105_essai` (sauvegardes dans `C:\MesAtlassian\sauvegardes-bd` et bases `*_avant_135_*`). **À décider ou vérifier** :
droit de timbre ajouté au montant payé par le client ou seulement « à reverser » (codé : à reverser, montant encaissé inchangé)
[À VÉRIFIER comptable] ; remonter le journal des droits de timbre au central [À VÉRIFIER] ; TVA des laits infantiles, fauteuils roulants,
produits vétérinaires et chimiques [À VÉRIFIER comptable] ; anonymisation des patients inactifs à valider par le juriste avant activation ;
minimum de la console du central pour les lots bruts et les données d'une officine partie (6 ans) à remonter à 10 ? [À DÉCIDER] ;
consentement de l'application patient lié à l'empreinte du texte [À VÉRIFIER, lot Qarib] ; arrêté n° 52 du 10/07/1995 à lire au texte.

## Ticket en arabe (lot « petits correctifs », 2026-12-13) : codé, commité le 2026-12-14

Langue du ticket réglée par l'éditeur (français par défaut), ticket PDF arabe vérifié sur capture (58 et 80 mm). **À faire** : essai du
ticket imprimé en arabe sur une **imprimante thermique réelle** [À VÉRIFIER sur imprimante réelle] (le poste imprime par le pilote
Windows : formes des lettres et sens à contrôler sur le papier) ; relecture des libellés arabes par un arabophone ; police arabe hors
Windows (Liberation Sans n'a pas l'arabe) si une API tourne un jour sous Linux.

## Caisse : produit tapé ou scanné dans la zone patient (lot du 2026-12-14, « go » du titulaire) : codé, non commité

Renvoi en un geste « Aucun patient « … » : chercher le produit « … » (Entrée) » (jamais automatique) ; EAN-13, EAN-8, Data Matrix GS1 et
QR du volet scannés dans la zone patient renvoyés seuls à la zone produit, par le chemin d'un scan (`SaisieZonePatient`, n° d'assuré
12 chiffres et « /NN » jamais renvoyé) ; libellé « Patient » et pictos personne / boîte, ligne patient en bandeau ; curseur ramené dans la
zone produit (arrivée sur la caisse, vente encaissée, mise en attente, dernière ligne retirée, retour d'annulation, fermeture de chaque
fenêtre). Aucun script SQL. Essayé en réel (copie m108). **À faire / à décider** :
- Zone produit écrasée par les boutons « Attente / Instance / En attente (n) » : **fait** par le lot « zone produit pleine largeur »
  ci-dessous.
- Un patient choisi ne ramène pas le curseur dans la zone produit (comportement antérieur gardé : « ne pas changer la recherche du
  patient quand un patient est trouvé ») [À DÉCIDER].
- EAN-8 : un n° de téléphone fixe tapé sans son 0 (8 chiffres) serait renvoyé à la zone produit (règle demandée) ; aucun cas constaté
  [À VÉRIFIER au comptoir]. Data Matrix scanné en clavier AZERTY (caractères « àé&… » au lieu des chiffres) : non reconnu dans la zone
  patient (reste une recherche de patient).

## Caisse : zone produit pleine largeur, menus en relief et hauteur commune (lot du 2026-12-14, « go » du titulaire) : codé, non commité

Fait (règles en vigueur dans charte-graphique.md, sections « Contrôles », « En-tête et menu », « Caisse : zones patient et produit ») :
zone produit seule sur sa ligne (740 px à 1 536, 585 px à 1 366), boutons montés sur la ligne du libellé ; champs patient et produit
identiques ; coins 8 px à la caisse ; filet gauche bronze sur la zone active (patient ou produit), vert sinon (décision du 2026-12-14,
remplace le filet ambre fixe) ; bronze gardé sur Espèces et les filtres (décision du 2026-12-14) ; relief vert au repos (bords gauche et
bas gras), sélection = texte et bords en bronze, fond inchangé ; sous-menus en relief, sans bande de fond ; menu du haut espacé de 8 px ;
hauteur commune de 44 px sur une rangée, menus compris (outil `hauteurs-rangees.mjs` : 174 menus hors règle par taille avant, 0 après) ;
accueil des Réglages `/admin` sans défilement (4 colonnes de cartes, 0 px aux deux tailles au lieu de 24 et 62). Aucun script SQL.
Décisions du titulaire du 2026-12-14 (« recommandations ok ») : textes courts « Prest. » / « Inst. », 6 px entre les entrées des longs
sous-menus, 4 px dans le menu de gauche sous 800 px, bords blancs à 50 % du menu du haut, picto ⚙ à gauche de « Réglages », résumés
hors de la règle des 44 px, panneau ouvert = zone active : validés. Contour du domaine ouvert du menu du haut en `--bronze`, même bronze que le menu
vertical (choix confirmé malgré le contraste de 1,08 en clair et 2,62 en sombre). Groupes de boutons et d'onglets (Ordonnances Qarib, Échanges, Réseau de stock, onglets
d'affichage, puces, bascules, connexion, rôles) au relief commun, sélection bronze à fond inchangé. Clic à côté d'un panneau de la caisse :
curseur ramené dans la zone produit. À payer › Grossistes sans défilement (tableau à 140 px au moins). **Reste** :
- Pendant le message « Code produit déplacé dans la zone produit. », à 1 366 le libellé passe sur 3 lignes (+ 21 px pris au panier,
  rien ne défile hors du panier) [À DÉCIDER].
- Ventes en attente à 3 chiffres avec les deux pastilles : non mesuré (la copie m108 en a 34) [À VÉRIFIER].

## Data Matrix « données en plus » (lots du 2026-12-13 et du 2026-12-14) : codé, commité le 2026-12-14

Un AI non géré (240, 241, 710-717, 90-99, 11, 31xx…) est sauté proprement (table GS1 des longueurs prédéfinies, sinon jusqu'au GS),
jamais repris en données ; lecture prudente « données en plus non lues » affichée au scan de réception, et depuis le 2026-12-14 au scan
de la caisse (comptoir, remboursement sans ticket) et de l'inventaire (tout comptage, psychotropes trimestriels compris) : même texte,
non bloquant, refus complétés de l'alerte. Aucun script SQL. **À faire** : essai sur de vraies boîtes portant des AI en plus
[À VÉRIFIER sur boîtes réelles] ; le mobile lit le code sans afficher l'alerte (hors périmètre du lot) ; norme algérienne éventuelle
(aucun AI propre à l'Algérie dans la table GS1) [À VÉRIFIER IANOR] ; constaté au lot du 2026-12-14 : à la caisse, un Data Matrix dont
le lot n'est pas en stock (ou non lu) ne retrouve pas le produit par son GTIN (la recherche au comptoir compare le code entier au
code-barres) : saisie du nom nécessaire [À VÉRIFIER sur boîte réelle, comportement antérieur au lot, non modifié].

## Central en service Windows (lot du 2026-12-14) : codé, commité le 2026-12-14

`Pharma.Cloud.Api` (service « Tracodex Central ») et `Pharma.Cloud.Web` (service « Tracodex Central Ecrans ») appellent `UseWindowsService`
et `UseSystemd` au lancement réel seulement (commandes d'administration hors service ; `Construire` des écrans inchangé) ; script
`scripts/mep/installer_central_services.ps1` (`-Partie Api|Ecrans`, `-WhatIf`, `-Retirer`, compte virtuel, droits minimaux, clé du service
réservée aux administrateurs, noms des variables contrôlés sans leurs valeurs, aucune variable machine), deux solutions, non livré en
officine ; test `CentralServiceTests` ; docs : `mise-en-production.md` (parcours E, étapes 3.1, 3.2, 11.10, 12 à 12.5), `scripts-mep.md`.
**Reste [À VÉRIFIER]** :
- système de l'hébergement du central (Windows Server ou Linux) ;
- installation réelle sur un Windows Server de test (jamais lancée : seule la simulation `-WhatIf`, sans droit d'administrateur) : création
  de `jetons.cle` avec le seul droit d'ajout, accès aux fichiers du dossier du central sans droit sur le dossier (privilège de parcours),
  démarrage après restriction de la clé du registre, saisie des variables par `Read-Host -AsSecureString` ;
- certificat HTTPS du portail (fichier ou magasin) et emplacement des certificats clients vitrine et relais patient ;
- unités systemd d'exemple (jamais essayées) ; clé de l'éditeur des demandes d'adhésion refusée hors Windows ;
- `Pharma.Api` (officine) règle aussi `Console.OutputEncoding` en service sans garde (hors de ce lot) : effet sans console à vérifier.

## Procédure d'installation (lot du 2026-12-13) : documentée, commitée le 2026-12-14

`docs/mise-en-production.md` : **parcours G** (déroulé complet et liste de contrôle signée, reliée au dossier technique par l'empreinte de
`manifeste-livraison.json`) et **étape 12 du parcours E** (API centrale, portail, service patient installé fermé) ; script de contrôle en
lecture seule `scripts/mep/verifier_service_patient.ps1` (non livré en officine, test `VerifierServicePatientTests`). Aucun code de
l'application ni script SQL touché. **Reste** :
- **Code** (lot à part, sur go) : ~~`UseWindowsService` / `UseSystemd` dans `Pharma.Cloud.Api` et `Pharma.Cloud.Web`~~ **fait le 2026-12-14**
  (lot « central en service Windows », voir plus bas) ; script de contrôle **livré** de l'installation de l'officine (pgAdmin absent, administrateurs, pilote ACE,
  `245b`, compte du service) : les scripts livrés n'étant qu'un appel de `Pharma.Outils`, il demande une commande C# ; le central n'a ni
  manifeste signé ni obfuscation.
- **[À VÉRIFIER]** : options de l'installeur PostgreSQL sans pgAdmin (`--disable-components`) et absence réelle de `pgAdmin4.exe` /
  `stackbuilder.exe` après une installation sans ces composants ; paquet exact du moteur Access 64 bits et conflit avec un Office 32 bits ;
  qui fait la copie de `STOCK.mdb` et où ; certificat HTTPS du portail en production ; commandes de publication du central ; installation
  réelle du service patient (Windows ou systemd) ; clé WebView2 par utilisateur.
- **[À DÉCIDER / À CONFIRMER]** : qui garde le compte administrateur du PC serveur ; comptes Windows des employés nominatifs ou par poste
  (recommandé : nominatifs) ; nom du compte de connexion des écrans du central ; lieu d'archivage des listes signées chez l'éditeur ;
  mode de lancement du central tant que le code n'est pas ajouté.
- **Essai** : dérouler le parcours G sur les machines virtuelles d'essai (sans toucher aux VM « win11 » et « win11-2 »).

## Mise à niveau d'une officine légère vers la version équipée (décision du titulaire du 2026-12-10, étude sur « go étude mise à niveau »)

Exigence : garder réseaux et adhésions, historique et soldes des échanges, fiche publique, avis. Aujourd'hui impossible (type figé par le
script 110 ; seule voie : nouvelle officine + résiliation, qui perd tout). À étudier puis coder : mise à niveau de la même officine au
central, par le code d'activation de l'éditeur seulement (menace S13), droits repris par le poste, interrupteurs légers sans effet ensuite.
La réponse « même compte… repris tels quels » des questions fréquentes (script 115) n'est vraie qu'après ce lot.
**Décidé le 2026-12-10** : M1 éditeur seul, M2 services légers ouverts pendant la préparation, M3 30 jours. **MN1 codé, commité `e40ffc93`** (« go MN1 ») :
script central 116 (+ retour, « Tests 116 : tous réussis », tests 110 à 115 verts sur base jetable, init 001 à 116 régénéré, passé sur
`pharmacie_cloud_dev` et `pharmacie_cloud_legere_essai` après sauvegarde) ; rubrique « Passage au logiciel complet » dans la fenêtre d'une
officine légère (préparer, nouveau code, annuler) ; suite web 586/586. **Audit de sécurité après code fait** (« go audit MN1 », 2026-12-10) :
2 défauts corrigés dans le 116 (code d'activation d'une officine légère possible par l'écran générique « nouveau code », y compris pour le
2e serveur, pendant la préparation : désormais seulement par « Préparer » ; ordre des verrous commun préparer/annuler/activer) ; test 031
complété (liste des demandes de démonstration du 115) ; suite SQL centrale complète verte (115 fichiers). **Mesures clair et sombre et démo vivante
faites** (« go démo », 2026-12-10, 1 536 × 890 et 1 366 × 768, aucune page ne défile ; page « Passage au logiciel complet » : texte et
motif de l'offre mis côte à côte). **Essai du titulaire, le soir du 2026-12-10** : erreur 500 après « Envoyer un code » dans la rubrique
« Passage au logiciel complet » et dans « Marquer traitée » (deux champs « retour » dans le même formulaire, joints par le serveur) :
corrigé, test de non-régression ajouté (`PassageEcransTests`). **Parcours complet rejoué dans les écrans** (copie d'essai, Pharmacie El
Amel) : préparer → code d'activation affiché → état « préparé » → annuler → état « échue ou annulée » → demande de démonstration du
titulaire → traitée par l'éditeur : 6 sur 6, aucune erreur au journal des écrans ; l'officine reste légère. Rubrique préparée : formulaires
« nouveau code » et « annuler » mis côte à côte ; **mesurée en clair et en sombre le 2026-12-10 au soir** (1 536 × 890 et 1 366 × 768 :
page 0, seul le tableau défile) ; démo rouverte dans Edge pour le titulaire ; commité `e40ffc93` le 2026-12-10.
**MN2 codé et testé le 2026-12-10, non commité** (script central 118 passé sur dev et la copie d'essai, init du central 001 à 118) :
`00_creer_base_officine.ps1 -OfficineId <code du central>` pose l'identifiant avant le référentiel ; l'API centrale refuse avant toute
signature une base sans cet identifiant ; un seul message de refus, plus clair, qui ne dit pas lequel des cas s'applique ; fiche publique
du poste pré-remplie à l'activation (seulement si elle est vide, sans accord). **Reste** : un essai de bout en bout sur un vrai poste
(installation puis activation avec un code de passage, possible dans les machines virtuelles : [essai-machines-virtuelles.md](essai-machines-virtuelles.md)) ; mesure clair et sombre de la rubrique
« Passage » avec le texte modifié faite (page 0). MN3 : rien à
reprendre tant que les échanges légers ne sont pas codés. La réponse des questions fréquentes (« reprise de vos données ») reste prudente jusque-là.

## Vidéo de présentation pour le passage au logiciel complet (demande du titulaire du 2026-12-10, à faire sur « go vidéo »)

Vidéo d'environ 3 minutes, mise en ligne pour les officines de la version légère : principaux atouts du logiciel, assurance sur les
fonctions de base, valeur ajoutée du passage à Tracodex Officine. Règles des vidéos de démo (bienvenue, voix, narrateur en bulle, souris
lumineuse, données personnelles masquées, jamais le nom d'un autre logiciel). Plan validé :
1. Ce que fait déjà la version légère : réseaux, gardes, fiche publique.
2. Atouts du logiciel complet : caisse, stock, Chifa, ordonnances Qarib, échanges entre officines.
3. Continuité du fonctionnement : 2e serveur, sauvegardes, poste qui reste utilisable.
4. Reprise des données de l'ancien logiciel : assistant, contrôles, totaux vérifiés, rapport de reprise.
5. Comment demander une démonstration (panneau « Aller plus loin avec Tracodex », script central 115).

**À ne pas promettre tant que ce n'est pas fait** : reprise « automatique » (l'assistant existe mais n'a jamais été essayé sur une vraie
base d'un ancien logiciel, et la correspondance des champs est confirmée par un administrateur : dire « reprise guidée et contrôlée ») ;
bascule automatique vers le 2e serveur **sans la réserve « essayée sur un seul PC, pas encore sur deux vrais PC »** (point du 2026-12-10 sur « go lot 4 » : la bascule automatique des postes et la promotion automatique sont codées et essayées depuis la vague 2, § 15 à 18 de second-serveur-local.md ; rien à coder ; restent les essais sur deux vrais PC et les réglages postgres du titulaire) ; passage de la version légère au logiciel complet avec le même compte,
les mêmes réseaux et les mêmes échanges tant que l'essai de bout en bout de MN2 sur un vrai poste n'est pas fait (MN1 et MN2 codés le
2026-12-10).
Lieu de mise en ligne (site public, application, autre) : **à décider par le titulaire**.

## Pack G recentré : services de la version légère dans l'offre de base (décision du titulaire du 2026-12-11, « ok recommandations pack G »)

Règle : une officine équipée n'a jamais moins qu'une officine légère. Détail : [offre-et-options.md](offre-et-options.md), Décisions, 2026-12-11.
Relevé du 2026-12-11 (lecture seule) : aujourd'hui, sans le pack G, aucune activation ni connexion au central (synchronisation, réseaux,
recherche ailleurs fermés ; échanges par le réseau, fiche et ordonnances Qarib, gardes fermés indirectement faute de certificat) ; la
synchronisation complète envoie 92 tables montantes ; les échanges passent par les routes `/confreres/*` (tables du registre jamais envoyées).
**Étude (b) faite le 2026-12-11** (offre-et-options.md, « Étude (b) ») : filtre des lots par table déjà présent ; aucune table de patients
nécessaire ; disponibilité calculée sur les miroirs `lot` et `produit` (une officine sans G n'apparaît dans aucune recherche) ; deux trous :
file qui grossit sans fin, officine « silencieuse » après 15 jours. D2 et D3 validés.
**Codé le 2026-12-11 (« fais tout le pack G »), non commité** : B1 (script officine 228, périmètre réseau ; appliqué sur dev et test),
B2 (script central 120, signe de vie ; appliqué sur dev et essai), B3 (envoi sans G en périmètre réseau, chargement complet au retour du
pack G), B4 (routes ouvertes, adhésion au groupe gardée au pack G), B5 (bandeaux Synchronisation et Réseau, Mon offre, aide, docs).
**D1 modifié au codage, validé le 2026-12-11** (de même que l'adhésion au groupe gardée au pack G) : aucune ligne retirée de la file (protection « ajout seul » gardée), le déclencheur n'inscrit plus
que le périmètre réseau. Commit `32ca10b7`. **Essai réel fait le 2026-12-11** (sur copies, offre-et-options.md, « Mise en œuvre ») : concluant ; un défaut
corrigé (verrou de 3 s au changement de périmètre, non commité). **Reste** :
- **Sauvegardes du central incomplètes** : `pg_dump` sous `pharma_app` avec `--enable-row-security` ne voit aucune ligne des 136 tables
  cloisonnées (FORCE ROW LEVEL SECURITY) sans officine posée. Les sauvegardes `pharmacie_cloud_*_avant_*.dump` de `sauvegardes-bd` sont
  donc partielles. Il faut une sauvegarde par un compte qui contourne le cloisonnement (décision du titulaire) ; l'outil de sauvegarde du
  central : aucune commande de sauvegarde du central trouvée dans `src` ni `scripts` (recherche du 2026-12-11 ; seules celles de
  l'officine existent), procédure à définir.
- **Lenteur constatée** : deux lectures de trésorerie (`SELECT sens, categorie, tiers_id, …`) durent plus de 5 minutes au démarrage de
  l'API sur `pharmacie_test` : à analyser.
- **Bandeaux sans le pack G** (« go bandeaux », 2026-12-11, non commités) : mesurés sans G sur la copie d'essai, 1536×890 et 1366×768,
  clair et sombre, aucun défilement (Synchronisation, Réseau, Mon offre, recherche dans le réseau). Corrigés à la mesure : bandeaux
  raccourcis (« Sans le pack G : … »), sous-titre de Réseau raccourci, case de confirmation du groupe masquée sans G (le bandeau le dit),
  sous-titre de Synchronisation « toutes les 5 minutes sans le pack G ». Fichiers : `OptionNonIncluse.razor`, `AdminSynchronisation.razor`,
  `AdminReseau.razor`, `docs/offre-et-options.md` (ligne du pack G mise à jour). **Commit sur demande.**
- **Multi-officines : déjà réalisé** (lots S7.3, S7.4 et reste S7.2/S7.3, 2026-11-21 ; scripts centraux 034, 035, 038, local 160) : vue
  d'ensemble, ordres et messages à distance, réglages communs. **Dans le pack G, seul le lot 9 (sauvegarde chiffrée hors de l'officine)
  reste à coder**, sur « go chiffrement ». Toute évolution du multi-officines : étude et plan avant le code.
- **Copies d'essai à supprimer** (sur accord du titulaire) : `pharmacie_test_packg_essai` et `pharmacie_cloud_packg_essai`. Avant de
  les supprimer, arrêter l'essai : `lancer-packg.ps1 -Arreter` dans le dossier de travail. Arrêté le 2026-12-11 avant un redémarrage du PC ; la copie de l'officine est restée sans G (codes rendus invalides).
- **Tests SQL de l'officine sur base vide** : 27 échouent, avec ou sans le 228 ; 5 examinés (données de démo absentes, colonne retirée,
  variable psql attendue), 22 restent à examiner.

## Échanges entre officines, vente en instance d'ordonnance, inventaire au téléphone (décisions du 2026-12-09, « GO »)

**Avancement du 2026-12-09** : **lot 1 (registre des échanges, E1 à E5, H1) codé, non commité** : script 222 (+ retour, tests SQL
« Tests 222 : OK »), passé sur `pharmacie_dev` et `pharmacie_test` après sauvegarde, init régénéré ; écran Stock › Échanges entre
officines (Échanges, Solde, Règlements, Confrères, Réglages), 64 tests unitaires, tests d'architecture verts, essai réel et mesures de la
charte (0 défaut) sur la copie m108. Bon d'échange / décharge PDF fait (bouton « Bon » de chaque échange, 3 + 6 tests). **Reste du lot 1** : option de l'offre
(pack) non choisie : l'écran est dans l'offre de base pour l'instant, **à décider par le titulaire**. Lots suivants (« GO » donné, codés l'un après l'autre) : lot 2
honorer l'ordonnance, lot 3 vente en instance, lot 4 ancienne ordonnance, lot 5 inventaire au téléphone, lot 6 plan H2.

**Lot 6, plan H2 écrit le 2026-12-11** (« go lot 6 ») : [plan-confreres-hors-tracodex.md](plan-confreres-hors-tracodex.md). Pharmacie hors Tracodex = officine légère avec le service « Échanges entre confrères » ; mise en relation par n° d'agrément acceptée des deux côtés ; sous-lots H2-1 à H2-7 et H2-0 (référentiel des produits au central) ; baisses de sécurité BH1 à BH4. **« go all H2 » du titulaire le 2026-12-11** : Q1 à Q17 validées telles quelles, BH1 à BH4 acceptées avec leurs compensations, tous les sous-lots à coder après le commit des lots 3, 4 et 5 (ordre H2-1, H2-2, H2-3, H2-4, H2-0, H2-5, H2-6, H2-7). Hors code, avant usage réel : hébergement du central (R4), avis du juriste (Q11, Q13), déclaration ANPDP (BH4). **H2-1 (mise en relation) codé le 2026-12-11, non commité** : scripts 235 (officine) et central 121 (+ retours, tests, init « 001 à 235 » et central régénéré), passés sur `pharmacie_dev`, `pharmacie_test`, `pharmacie_cloud_dev` et les copies d'essai `pharmacie_test_m108_essai` et `pharmacie_cloud_m105_essai` (cette dernière montée de 109 à 121) ; poste Échanges › Confrères (n° d'agrément, retrait, pastille « Légère »), portail « Mises en relation » (accepter avec code « relation », refuser, retirer), relève des relations, psychotropes toujours refusés avec une légère. **H2-2 (réponse de la légère) codé le 2026-12-11, non commité** ; **H2-3 (remise par la légère, registre, balance, page imprimable) codé le 2026-12-11, non commité** : script central 123 (+ retour, tests, init central « 001 à 123 »), passé deux fois sur `pharmacie_cloud_dev` et `pharmacie_cloud_m105_essai` après sauvegarde ; points à confirmer dans le rapport H2-3 : script central 122 (+ retour, tests, init central « 001 à 122 » régénéré ; aucun script officine), passé sur `pharmacie_cloud_dev` et `pharmacie_cloud_m105_essai` ; portail « Demandes reçues de confrères » (accepter avec quantités, refuser avec raison de la liste fixe, sans code), compteur, bandeau et son, courriels d'arrivée et de rappel (service hébergé du central) ; Caisse du poste : « officine légère ». À régler avant usage : `Confreres:AdressePortail` (adresse publique du portail dans les courriels) et le compte SMTP du central. **H2-4 (règlements et échanges hors demande) codé le 2026-12-11, non commité** : scripts central 124 et officine 236 (+ retours, tests, init central « 001 à 124 » et officine « 001 à 236 »), passés deux fois sur `pharmacie_cloud_dev`, `pharmacie_cloud_m105_essai`, `pharmacie_dev`, `pharmacie_test` et `pharmacie_test_m108_essai` après sauvegarde ; gardes de rejeu ajoutées au 123 ; portail « Règlements », balance et historique avec les règlements ; poste Échanges › Règlements › « Officines légères » ; courriels. **H2-0 (référentiel des produits au central) codé le 2026-12-11, non commité** : script central 125 (+ retour, tests, init central « 001 à 125 »), passé deux fois sur `pharmacie_cloud_dev` et `pharmacie_cloud_m105_essai` après sauvegarde ; écran de l'éditeur « Référentiel des produits » (chargement d'un fichier gardé avec code « legere », recherche) ; classement vérifié identique au poste sur le fichier officiel de juin 2026. **H2-5 (demandes envoyées par la légère) codé le 2026-12-11, non commité** : script central 126 (+ retour, tests, init central « 001 à 126 »), passé deux fois sur `pharmacie_cloud_dev` et `pharmacie_cloud_m105_essai` après sauvegarde ; pages « Demander à un confrère » et « Demandes envoyées » (sans code ; produits du référentiel seulement ; annuler, « reçu ») ; poste : psychotrope refusé dès l'acceptation d'une demande d'une légère, remise annoncée au registre de la légère. **H2-6 (reprise au passage) codé le 2026-12-12, non commité** : scripts officine 237 et central 127 (+ retours, tests, init officine « 001 à 237 » et central), passés deux fois sur `pharmacie_dev`, `pharmacie_test`, `pharmacie_cloud_dev` et `pharmacie_cloud_m105_essai` après sauvegarde vérifiée ; poste Échanges › Règlements › « Version légère » (reprise une fois : fiches, solde d'ouverture « reprise », historique en lecture) ; question fréquente sur le portail. **H2-7 (invitation depuis le poste) codé le 2026-12-12, non commité** : script central 128 (+ retour, tests, init central « 001 à 128 ») ; poste : fiche confrère « Inviter sur Tracodex » ; éditeur : écran « Invitations des postes ». Tous les sous-lots H2 sont codés ; reste : relecture du diff, commit par le titulaire, et les points ci-dessous.

**Revue de code du 2026-12-13 (H2, petit lot, stock réseau, code d'offre, lot export) : corrections faites, non commitées.** Sonde des connexions : une connexion du pool ouverte pendant le relevé n'est plus oubliée (fausse alerte possible) ; index partiels des lignes à alerter et non vues (script 241 complété, repassé sur les 3 bases d'officine). Script 245b : la fonction revient toujours au superutilisateur (une restauration la recréait au compte de l'API, sonde aveugle) ; l'API ne la dit « visible » que si son propriétaire voit les autres sessions. Reprise de la légère : deux confrères homonymes, ou une fiche du même nom reliée à une autre officine, ne partagent plus une fiche ni un solde (fiche « (2) »). Script central 134 : mouvements d'une légère gelés dès son passage au logiciel complet (passé sur `pharmacie_cloud_dev` et `pharmacie_cloud_m105_essai`, init central régénéré). Caisse : le jeton de vente ouverte suit le panier gardé (panne, bascule). Garde de rejeu du 130 après le 133. **Restes faits le 2026-12-13 (lot « petits correctifs », point 10, script central 136, non commité)** : annulation par le poste d'un règlement « à confirmer » d'une ancienne légère après son passage refusée (poste et central) ; garde de rejeu du 106 après le 132 ; liste du stock du groupe, page au-delà de la fin : vrai total et retour à la dernière page ; reprise répondant « aucune » : nombre de mouvements gelés gardé. **Reste à faire, décision du titulaire** : jeton de mot de passe pour le PDF des données d'un patient (droit d'accès) [À VÉRIFIER] ; script 245b à passer avec un superutilisateur sur les bases de développement (absent, constaté) ; décret 19-379 : art. 9 (bon de commande psychotropes séparé avec n° d'agrément), art. 11 (« service fait »), art. 27 (quantité selon le mois de présentation) absents, art. 36 partiel (écarts tracés et validés, sans justification obligatoire ni déclaration) : pour le lot registre.

**Lot « export » du 2026-12-13 (go du titulaire, 11 points) : codé, non commité.** Scripts officine `241_connexions_hors_api_et_interventions.sql`, `242_produit_numero_attestation_classification.sql`, `243_droits_des_personnes_acces_rectification.sql` et script d'administrateur `database/init/officine/07_245b_connexions_visibles_sonde.sql` ; scripts centraux `132_engagement_confidentialite_intervenant.sql` et `133_purge_pages_vues_stock_groupe_et_rappel_nomenclature.sql` ; miroir 002 régénéré (colonne `produit.numero_attestation_classification`) ; tous avec retours et tests (aller, retour, aller). Inits « 001 à 243 » (officine) et « 001 à 133 » (central). Passés deux fois sur `pharmacie_dev`, `pharmacie_test`, `pharmacie_test_m108_essai` (sauvegardes `*-avant-241-20261213-022057.dump`) et sur `pharmacie_cloud_dev`, `pharmacie_cloud_m105_essai` (copies `*_avant_132_20261213`). **245b non passé** (compte `postgres` requis : à lancer par le titulaire sur chaque base ; sans lui, la sonde ne voit que les sessions du compte du logiciel). Fait : (1) sonde des connexions hors API toutes les 5 s, alerte urgente, Administration › Sécurité de la base ; (2) inventaire des exports, droits, journal et bornes ; (3) A-B commandes `ouvrir-intervention`, `fermer-intervention`, `verifier-administrateurs` (lancées en administrateur, jamais depuis l'API), C export protégé par mot de passe redemandé (jeton de 2 min) ; (4) engagement de confidentialité v1 au central, lié à l'empreinte du texte accepté, affectation refusée sans lui ; (5) F3 contrôle 111b visible, F4 dossier technique par version et registre des engagements délivrés (`Pharma.Editeur engagement-ajouter`) ; (6) Q2 dossier `Api` fermé (lecture et exécution pour le service et `PharmaGedCopie`), Q5 jeton de vente ouverte (4 h), Q1 marche à suivre dans signer-code-activation.md ; (7) n° d'attestation de classification (compléments alimentaires) ; (8) droits des patients (accès, rectification, 10 jours, PDF, journal) ; (10) purge des pages vues du stock du groupe à 92 jours ; (11) rappel mensuel de la nomenclature à l'éditeur et alerte au poste au-delà de 2 mois. **Non codé** : (9) purge des patients inactifs (durée non décidée, proposition dans le rapport du lot). **Questions ouvertes** : voir le rapport du lot (bornes d'export, durée de validité du jeton de vente ouverte, jours calendaires ou ouvrables, garde du compte administrateur du PC serveur, bornes de durée d'intervention 1 à 72 h, accès au Bureau à distance, `pgpass.conf` pour la fermeture automatique, adresse IP derrière un proxy au central, déconnexion « jamais » des postes).

**Petit lot du 2026-12-12 (« go petit lot », 11 points) : codé, non commité.** Scripts `238_raison_lot_instance_ouverture_comptage_pharmacie_fermee.sql` (officine) et `129_relations_legeres_courriel_passage_purge_invitations.sql` (central), avec retours et tests (aller, retour, aller) ; init officine « 001 à 238 » et init central régénéré « 001 à 129 ». Passés deux fois sur `pharmacie_dev`, `pharmacie_test`, `pharmacie_test_m108_essai` (sauvegardes `*-avant-238-20261212-223429.dump`) et sur `pharmacie_cloud_dev`, `pharmacie_cloud_m105_essai` (copies complètes `*_avant_129_20261212223429` faites par CREATE DATABASE … TEMPLATE : le pg_dump du central par le compte `pharma_app` est refusé par la sécurité des lignes). Points : (1) raison du lot à la prise en instance ; (2) vente rendue en entier plus comptée sur l'ancienne ordonnance ; (3) inventaire, ventes vues dès l'ouverture du produit ; (4) question posée à l'employé qui a compté, le titulaire peut répondre à sa place ; (5) pharmacie fermée contrôlée dans la transaction ; (6) courriel de mise en relation à la légère ; (7) message de l'acceptation non appliquée ; (8) continuité des relations après le passage ; (9) fiches reprises reliées ; (10) mouvements gelés affichés ; (11) purge des invitations. Détail : regles-metier.md. **Reste** : relecture du diff, commit par le titulaire, envoi réel des courriels (SMTP et adresse du portail à fournir), questions du rapport du petit lot.

**Stock réseau du 2026-12-12 (« go stock réseau ») : codé, non commité.** Scripts `239_reseau_voir_tout_stock_groupe.sql` (officine) et `130_stock_reseau_groupe_et_majorite.sql` (central ; gardes de rejeu ajoutées aux scripts 069 et 076), avec retours et tests (aller, retour, aller) ; miroir 002 et inits régénérés. Point 1 : réglage « Les officines du groupe peuvent voir tout mon stock » (groupe seulement, désactivé par défaut) et rubrique « Stock du groupe » (liste paginée et filtrée par le central, pages vues montrées à l'officine consultée). Point 2 : hors groupe, « Oui / Majorité / Non », jamais la quantité (baisse de sécurité acceptée, écrite avec sa compensation). **Questions ouvertes** (avec recommandations, voir le rapport du lot) : durée de conservation des pages vues (recommandé : 92 jours comme le détail du journal), groupe en « oui/non » (« En stock » sans quantité), postes antérieurs qui afficheraient « Majorité » comme « Oui » (installer poste et central ensemble), officines « Non » toujours non listées.

**Code d'offre obligatoire et retrait par une ancienne légère (décisions du 2026-12-12) : codé, non commité.** Scripts `240_offre_debut_essai.sql`
(officine) et `131_relation_passee_retrait_par_ancienne_legere.sql` (central), avec retours et tests ; inits à jour. Code version 2 lié au
serveur exigé même en offre de base : 30 jours d'essai puis lecture seule ; livraison refusée sans clé de l'éditeur ; passage léger → complet
sous la même règle ; retrait d'une relation reprise depuis le poste de l'ancienne légère. **Attention : les clés de l'éditeur sont déjà
compilées, le contrôle est actif en développement** (lecture seule vers le 2027-01-12 sans code version 2 lié à chaque serveur).
**Questions ouvertes** : fermeture du dossier `Api` (bloquée par la copie de la GED ; recommandé : RX explicite au compte `PharmaGedCopie`) ;
code échu après la grâce → lecture seule (lecture littérale ; recommandé : garder) ; tâches de fond non bloquées ; vente à cheval sur la fin
de l'essai refusée.

**Points « à confirmer » du lot 6 (H2-0 à H2-7) encore ouverts** (liste complète, dédoublonnée, au 2026-12-12 ; format : ce qui est fait aujourd'hui → recommandation ; rien n'est codé au-delà) :

*Reprise au passage (H2-6)*
1. **Continuité des relations après le passage** (constat dans le code, touche BH2/RS4) : aujourd'hui, après le passage sur place, `cloud_poste_confrere_demander` (121) traite l'ancienne légère comme une équipée : hors du même groupe, les demandes entre elle et ses confrères reliés sont refusées (`hors_groupe` / `indisponible_rs4`) dans les deux sens ; chez les équipées reliées, la fiche garde `officine_legere = true` (psychotropes refusés, annonces de mouvements refusées « service ») ; le plan disait « rien à faire chez les équipées », c'est faux → **recommandation** : autoriser les demandes entre une ancienne légère et les seuls confrères dont la relation était acceptée, et remettre `officine_legere` à faux sur leur fiche à la relève (sinon ces confrères perdent le circuit en ligne au moment du passage ; ouverture limitée aux relations déjà acceptées des deux côtés, à présenter comme baisse de sécurité compensée) ; **code nécessaire** (central et poste), après décision. **Codé le 2026-12-12 (petit lot, scripts 238 et central 129)** : décision du titulaire, continuité des relations limitée aux relations acceptées des deux côtés avant le passage, `officine_legere` remis à faux à la relève (ce n'est pas une baisse de sécurité : règle écrite dans regles-metier.md et securite-et-droits.md).
2. **Fiches reprises non reliées au central** : aujourd'hui `officine_reseau` reste vide (circuit local : téléphone et bon) → recommandation : les relier une fois le point 1 décidé et codé (même fiche, demandes en ligne) ; **code nécessaire** (petit, avec le point 1). **Codé le 2026-12-12** : fiche reliée si la relation était acceptée.
3. **Déclenchement de la reprise** : aujourd'hui à la main, bouton « Reprendre les échanges de la version légère » (droit `stock.echanger`), une seule fois → recommandation : garder le bouton (l'employé voit ce qui est repris avant d'écrire des soldes) ; aucun code.
4. **Solde d'ouverture** : aujourd'hui un règlement de mode « reprise » (ni caisse, ni coffre, jamais annulé), compté dans « argent versé / reçu » des balances → recommandation : garder (le solde de chaque confrère est juste et la ligne est lisible « Solde repris de la version légère ») ; aucun code.
5. **Mouvements « à confirmer » ou « contestés » au passage** : aujourd'hui gelés hors du solde, gardés seulement dans l'historique en lecture → recommandation : les garder gelés et afficher leur nombre dans la fenêtre avant la reprise, pour qu'ils soient réglés avec le confrère hors logiciel ; **code nécessaire** (petit : un nombre de plus rendu par le 127 et affiché). **Codé le 2026-12-12** : nombre affiché dans la fenêtre avant la reprise.
6. **Fiche existante** : aujourd'hui reprise si même nom et même wilaya, sinon créée (commune et date dans la note) → recommandation : garder (pas de doublon de fiche, comme la règle d'unicité du poste) ; aucun code.
7. **Plus de 5 000 lignes** : aujourd'hui rien n'est repris (« volume ») → recommandation : garder, cas très improbable pour une légère ; reprise avec l'éditeur au cas par cas ; aucun code.

*Invitation depuis le poste (H2-7)*
8. **Limites** : aujourd'hui une invitation par fiche, 10 par jour et par officine → recommandation : garder (évite l'envoi en masse, suffit à l'usage) ; aucun code.
9. **Traitement par l'éditeur** : aujourd'hui « prise en charge » ou « écartée » sans code de confirmation → recommandation : garder sans code (rien n'est créé ni ouvert ; la création d'une légère exige déjà le code « legere ») ; aucun code.
10. **Téléphone envoyé** : aujourd'hui celui de la fiche, confirmé « de l'officine » par une case cochée par l'employé (rien ne peut le vérifier) ; commune en texte → recommandation : garder ; l'éditeur rappelle de toute façon le numéro officiel avant de créer la légère ; aucun code.
11. **Courriel à l'éditeur** : aujourd'hui aucun, l'écran « Invitations des postes » seulement → recommandation : pas de courriel au départ (volume faible, l'écran suffit) ; aucun code.
12. **Conservation des invitations au central** : aujourd'hui aucune purge → recommandation : effacer une invitation un an après son traitement (données d'officine, mais un téléphone saisi au poste peut être personnel malgré la case) ; **code nécessaire** (petite purge, avec celle du point 14). **Codé le 2026-12-12** : purge un an après le traitement (script central 129).

*Méthode*
13. **Écarts déjà signalés** : aujourd'hui des scripts déjà écrits ont été modifiés après leur premier passage (test 121, garde de rejeu au 109 ; 123 : colonne `confrere_telephone` et gardes `DO $rejeu$` ; poste : `MouvementsLegeresSql.EchangesAAnnoncerAsync` en H2-5 ; test 031 en H2-7 : exception pour la liste des invitations, qui rend le nom et le téléphone de l'officine invitée, et exclusion des fonctions `cloud_ecran_editeur_legere_invitation*` du comptage, couvertes par le test 128), le 122 a été passé sur `pharmacie_cloud_dev` avant une sauvegarde valide (faite ensuite), le test 235 échoue d'entrée sur `pharmacie_test_m108_essai` (fiche reliée par l'essai H2-1, base non exigée) → recommandation : en prendre acte, rien à reprendre ; aucun code.

*Hors code, avant tout usage réel*
14. **Conservation du registre et des règlements de la légère au central (Q13)** : aujourd'hui aucune purge → recommandation : coder la purge proposée au plan (tant que l'officine est inscrite, puis 6 ans après la fin) une fois l'avis du juriste reçu ; **code nécessaire** après l'avis.
15. **Conditions des échanges acceptées par la légère (Q11)** : texte à faire valider par le juriste → recommandation : faire valider avant le premier usage réel ; aucun code tant que le texte n'est pas fixé.
16. **Hébergement du central en production (R4)** : inconnu → recommandation : le décider avant tout usage réel (il conditionne aussi `Confreres:AdressePortail` et le SMTP) ; aucun code.
17. **Déclaration ANPDP (BH4)** : à compléter → recommandation : la compléter avant l'usage réel, en y ajoutant les invitations (téléphone de l'officine) et l'historique repris ; aucun code.

**Points 1 à 25 de H2-1 à H2-5 : recommandations validées par le titulaire le 2026-12-12.** Les deux points à coder après H2-7 sont **codés le 2026-12-12** (petit lot) : courriel à la légère pour une nouvelle demande de mise en relation (point 2, script central 129 ; sans compte SMTP rien n'est envoyé, sans `Confreres:AdressePortail` le courriel donne le chemin seulement) ; message clair sur la fiche quand une acceptation n'est pas appliquée parce qu'une autre fiche est déjà reliée à la même légère (point 7, script 238). Rappel des 25 points validés :

*Mise en relation (H2-1)*
1. Base de test du central : il n'existe pas de `pharmacie_cloud_test` ; les scripts centraux 121 à 128 sont passés sur `pharmacie_cloud_dev` et sur la copie `pharmacie_cloud_m105_essai`. Faut-il une autre base ?
2. Aucun courriel ne prévient la légère d'une nouvelle demande de mise en relation (pastille « N à accepter » sur le portail seulement).
3. Au central, l'auteur d'une demande ou d'un retrait venant du poste est le certificat de l'officine ; l'employé n'est noté qu'au journal du poste.
4. Limite de 10 demandes de mise en relation par jour et par officine équipée.
5. Service « echanges » fermé : le retrait reste permis, la liste des relations est vide.
6. Psychotropes et stupéfiants refusés avec une légère aussi à la relance, à l'échange et à l'achat (pas seulement à la demande).
7. Une acceptation n'est pas appliquée au poste si une autre fiche est déjà reliée à cette officine ; la relève la relit : à surveiller.

*Réponse et remise par la légère (H2-2, H2-3)*
8. Adresse publique du portail `Confreres:AdressePortail` à régler (liée à l'hébergement R4) ; sans elle, le courriel ne donne que le chemin.
9. Compte SMTP du central à créer : aucun courriel réel n'a été essayé.
10. Un courriel par demande reçue, sans regroupement.
11. Le compteur des demandes reçues n'est pas journalisé et ne prolonge pas la session (compensation décrite dans `securite-et-droits.md`).
12. Libellé raccourci « Demandes reçues » sur la fiche (bulle « Demandes reçues de confrères ») pour tenir à 1366 × 768.
13. Un seul lot par ligne dans la remise du portail ; prix par boîte supérieur à 0 obligatoire.
14. La valeur fixée par la légère peut différer du prix d'achat au poste (le poste garde son prix d'achat).

*Règlements et échanges hors demande (H2-4)*
15. Rapprochement automatique d'une double déclaration (même sens, même montant).
16. Délai de 30 jours pour contester la valeur d'une remise.
17. Les échanges et règlements enregistrés au poste avant l'acceptation de la relation ne sont pas annoncés.
18. Code exigé pour déclarer et confirmer seulement ; contester et annuler se font sans code.
19. La colonne « À confirmer » de la balance de la légère ne compte que ce que le confrère a annoncé.
20. Le lien de la fiche peut encore passer à la ligne si les trois pastilles s'affichent en même temps.

*Demandes envoyées par la légère (H2-5)*
21. Envoi, annulation et « reçu » sans code (lecture de Q2).
22. Recherche à partir de 3 caractères, 10 produits par page.
23. Produits retirés refusés ; produits non renouvelés proposés avec une mention.
24. N° DEM donné par le central ; nom de l'employé = nom du compte du titulaire léger.
25. La remise du poste à une légère entre à son registre comme échange « à confirmer », avec la valeur fixée par le poste (pas de confirmation automatique) ; le texte du journal du 124 dit encore « hors demande ».


**Reste à faire des lots 3 et 5 (point du 2026-12-11 au soir)** : (a) relecture du diff (`/code-review`, en cours) puis corrections
sur go ; (b) essai sur de vrais téléphones (`docs/essai-inventaire-telephone.md`) : mettre d'abord la copie `pharmacie_test_i1_essai`
au script 232 (après sauvegarde), ouvrir le pare-feu 5443 en administrateur ; (c) pack de l'offre des instances et des restes
d'ordonnance à décider (offre de base pour l'instant) ; (d) points « encore à confirmer » ci-dessous ; (e) commit par le titulaire ;
(f) lots 4 (ancienne ordonnance) et 6 (plan H2) sur go.

**Corrections du 2026-12-11 après la relecture des lots 3 et 5 (go du titulaire) : faites, non commitées** : prise en instance d'une
vente reprise de l'attente (vente en attente supprimée par le serveur dans la transaction), restes délivrés / boîtes prescrites /
ancienne ordonnance gardés par la mise en attente, ordre des verrous de la prise en instance, boîtes d'instance reprises hors du
contrôle de stock du lot. Tests unitaires et SQL, essai réel sur m108 (sauf le cas du lot épuisé et l'interblocage : couverts par les
tests). Détail dans regles-metier.md.

**Corrections et décisions du 2026-12-11 après la relecture (instance échue, prolongation, inventaire « pharmacie fermée »,
compteur des anciennes ordonnances, annulation sans 229/231, boîtes d'une instance, mouvements pendant le comptage) : codées, non
commitées.** Script 234 `234_boites_instance_mouvements_inventaire.sql` (retour, tests aller / retour / aller ; init « 001 à 234 »
vérifié par `InitEquivalentSuiteMigrationsTests`) ; sauvegardes `*-avant-234-20261211-180820.dump` de `pharmacie_dev`,
`pharmacie_test`, `pharmacie_test_m108_essai` et `pharmacie_test_i1_essai` dans `C:\MesAtlassian\sauvegardes-bd` ; 234 passé deux
fois sur les trois premières, la copie i1 mise au 234 (231, 232, 233 puis 234 deux fois). **Relecture du 2026-12-11 corrigée** (234
modifié en place, passé deux fois sur les quatre bases après les sauvegardes `*-avant-234-relecture-20261211-192833.dump`) : vente
jamais comptée deux fois pendant un comptage (lot verrouillé, heures réelles, clôture revérifiée sous verrou), instance échue relue sous
verrou, base sans le 234 (boîtes ignorées ou refus clair). Contrôle « pharmacie fermée » dans la transaction de
chaque écriture de stock : **codé le 2026-12-12** (script 238, déclencheur et verrou au lancement). Détail dans regles-metier.md (Inventaire
complet, Vente en instance d'ordonnance, Délivrance sur une ancienne ordonnance). Les trois points « à confirmer » (vente rendue par un avoir sur l'ancienne ordonnance ; comptage à la main ; question montrée à
tout employé) sont **décidés et codés le 2026-12-12** (petit lot, script 238). **Reste** : relecture du diff.

**Avancement du 2026-12-11, lot 4 (délivrance sur une ancienne ordonnance, « go lot4 ») : codé, non commité.** Script 233 (avec
retour et tests), init (`01_schema.sql`, `03_seed_referentiel.sql`) écrits à la main, serveur (aperçu, encaissement, réglages,
journal), Caisse et Administration › Caisse › Anciennes ordonnances, tests unitaires. Sauvegardes `*-avant233-20261211.dump` de
`pharmacie_dev`, `pharmacie_test` et `pharmacie_test_m108_essai` dans `C:\MesAtlassian\sauvegardes-bd`, 233 passé deux fois sur
chacune, tests SQL du 233 « OK » sur les trois ; init « 001 à 233 » vérifié par `InitEquivalentSuiteMigrationsTests` ; essai réel
sur m108 (accepté, âge dépassé, maximum atteint, psychotrope, sans droit → « Faire autoriser », vente libre, attente et reprise, y
compris la mise en attente automatique) et mesures de la charte (0 px, 1536 × 890 et 1366 × 768, clair et sombre).
  **Validé le 2026-12-11** : (1) seule une ordonnance enregistrée (médecin ou image) liée à une vente validée du **même patient** est
  proposée ; (2) âge compté depuis la date de prescription, bornes 1 à 24 mois et maximum 1 à 50 ; (4) produits et quantités de la
  vente d'origine (retours non déduits) ; (5) une seule ancienne ordonnance par vente, avec ses refus ; (6) produit dont un reste est
  ouvert refusé ; médecin en texte simple.
  (3) **Compteur, corrigé le 2026-12-11** : une délivrance dont la vente est annulée n'est plus comptée (liste, compteur affiché et
  contrôle du maximum). Vente rendue par un avoir : **décidé et codé le 2026-12-12** (toutes les boîtes revenues : plus comptée ; retour partiel : comptée).

**Avancement du 2026-12-11, lot 3 (vente en instance d'ordonnance) : sous-lots 3a, 3b et 3c codés, non commités.** 3b (« go 3b »,
choix prudents validés) : reprise à la Caisse, Q2 serveur, Q4 journalisé, refus d'annuler une vente de reprise, lien NavCaisse,
réglages dans Administration › Caisse (`admin.parametres`) ; aucun script (le 229 suffit). Essai réel m108 : `INS-2026-00001`
régularisée par la vente `T-005970` (mouvements prise −1, retour +1, vente −1), annulation refusée ; `INS-2026-00002` laissée ouverte
pour les essais ; mesures 0 px (Caisse, fenêtre de reprise, Administration › Caisse, clair et sombre, deux tailles). Les boîtes d'une
instance sont reprises toutes ensemble (la délivrance partielle porte sur le reste de l'ordonnance, Q5, voir plus bas) ; bouton
« Annuler toute la vente » désactivé pour une vente de reprise depuis (voir « lot 3 suite »).
Script 229 (+ retour, tests SQL « Tests 229 : OK »), passé deux fois sur `pharmacie_dev`, `pharmacie_test` et la copie
`pharmacie_test_m108_essai` (sauvegardes `C:\MesAtlassian\sauvegardes-bd\*-avant229-20261211.dump`), init régénéré (`01_schema.sql`,
`03_seed_referentiel.sql`, « 001 à 229 »). Fait : prise à la Caisse (bouton « ⧗ Instance »), bon d'instance PDF, écran Patients ›
Instances d'ordonnance (filtres serveur, pagination, encours distinct du crédit), pastille « instances échues » du titulaire,
prolongation, médicament rendu, perte, annulation, réglages du titulaire. Essai réel sur m108 (instance `INS-2026-00001` du patient
`ESSAI-229`) et mesures de la charte : 0 px. 3b (reprise à la Caisse) fait le 2026-12-11 (voir ci-dessus).
**Pack de l'offre : écran mis dans l'offre de base, pack à décider par le titulaire.**
**Validé par le titulaire le 2026-12-11 (« go 3b »)** : défauts 1 instance ouverte et 5 000 DA par patient, durée maximale 30 jours
(bornes 1 à 90), réglables dans Administration › Caisse (demande du titulaire) ; un ajout ne repousse pas la date limite ; constater
un rendu et classer en perte réservés au titulaire (prolonger : droit d'instance ou code d'un ayant droit depuis le 2026-12-11) ; annulation par le droit d'instance (ou code) avec motif, tout remis en
stock ; décision de couverture Q4 avec le même droit `caisse.vente_instance` ; « classer en dette » = reprise à la Caisse sans
ordonnance, titulaire seul, instance échue ; vente de reprise non annulable (correction par avoir) ; valeur et limites au prix de la
prise ; boîtes identifiées scannées gardées avec l'instance (décision du 2026-12-11, script 234) ; perte sans mouvement de stock de plus ; lignes
hors tiers payant d'une vente Chifa exclues du bordereau.
**Encore à confirmer** : délai proposé à la prise = la durée maximale ; raison du lot plus ancien (FEFO) non demandée à la prise en
instance ; écran dans le domaine Patients (`/patients/instances`).

**Avancement du 2026-12-11, lot 3 suite (Q5 reste d'ordonnance, bouton « Annuler toute la vente ») : codé, non commité.**
Script 231 (+ retour, tests SQL « Tests 231 : OK »), passé deux fois sur `pharmacie_dev`, `pharmacie_test` et
`pharmacie_test_m108_essai` (sauvegardes `C:\MesAtlassian\sauvegardes-bd\*-avant231-20261211.dump`), init « 001 à 231 ». Fait :
délivrance partielle à la Caisse (boîtes prescrites, reste gardé sur l'ordonnance de la vente), rappel « ↻ reste(s) d'ordonnance » au
choix du patient, « Délivrer le reste » (quantité modifiable à la baisse), écran Patients › Restes d'ordonnance (filtres, pagination,
clôture avec motif), journal ; « Annuler toute la vente » désactivé avec la raison pour une vente de reprise ou liée à un reste. Essai
réel sur m108 (ventes T-005971 à T-005974, restes 1 délivré et 2 clos) et mesures : 0 px.
**Validé par le titulaire le 2026-12-11 (« go recommandations »), codé, non commité** : script 232 (+ retour, tests SQL « Tests 232 :
OK »), passé deux fois sur `pharmacie_dev`, `pharmacie_test` et `pharmacie_test_m108_essai` (sauvegardes
`C:\MesAtlassian\sauvegardes-bd\*-avant232-20261211.dump`, `pharmacie_test_i1_essai` compris ; le 232 n'y passe pas, copie au 230),
init « 001 à 232 ». (1) Réglage « Tiers payant sur un reste d'ordonnance » (Administration › Caisse › Instances d'ordonnance,
désactivé par défaut, journal `instance_reglages`) imposé par le serveur. (2) Retour d'une vente liée à un reste : « Remettre ces
boîtes dans le reste à délivrer », cochée par défaut (reste rouvert, jamais au-delà du prescrit, rien pour un reste clos avec motif,
journal `reste_ordonnance_remis` / `reste_ordonnance_non_remis`). (3) Prescrit en boîtes sans durée de traitement : validé, rien à
coder. Essai réel m108 : réglage activé puis désactivé (journal avant/après), vente T-005977 (reste 3 délivré), retour d'une boîte
cochée (reste 3 rouvert, 1 à délivrer, remise enregistrée), retour de l'autre décochée (rien remis, journal) ; 0 px à 1536 × 890 et
1366 × 768, clair et sombre. **À confirmer** : réglage désactivé = boîtes du reste payées par le patient **même avec un volet** (avant
le 232 : seulement sans volet ; option la plus restrictive retenue, réversible en activant le réglage).

**Avancement du 2026-12-11, lot 5 (inventaire au téléphone, décisions du titulaire du 2026-12-11) : codé, non commité.**
Script 230 (+ retour, tests SQL « Tests 230 : OK »), passé deux fois sur `pharmacie_dev`, `pharmacie_test` et
`pharmacie_test_m108_essai` (sauvegardes `C:\MesAtlassian\sauvegardes-bd\*-avant230-20261211.dump`), init « 001 à 230 ». Fait :
réglages « Plusieurs employés peuvent compter le même produit » / « Un seul employé par produit » et « Rayons conseillés » / « Rayons
imposés » (Inventaire › Seuils de correction, fenêtre « Modifier », titulaire) ; compte par employé (total = somme, chacun ne corrige
que le sien, détail par employé sur le poste et le téléphone) ; réservation d'un produit au premier, « Libérer » par le titulaire
(journal) ; répartition des rayons de l'inventaire complet (fenêtre « Répartir les rayons », titulaire, journal) ; téléphone « Mes
rayons » puis « Autres rayons » (aide après avertissement, journal ; rien en imposés) ; refus serveur partout. Pas-à-pas iPhone
(AirDrop, app Fichiers, empreinte SHA-256) dans `scanner-mobile.md` et `mise-en-production.md`. Essai I1 automatisé de bout en bout sur
la copie `pharmacie_test_i1_essai` (HTTPS 5443, deux comptes, téléphones simulés à 360 px, poste piloté) : tout OK ; liste de contrôle
pour de **vrais téléphones** (Android + iPhone, deux employés) : `docs/essai-inventaire-telephone.md`, **à dérouler par le titulaire**
(`C:\MesAtlassian\demo-tracodex\outils\i1\lancer-i1.ps1` ; pare-feu 5443 à ouvrir en administrateur).
**Défaut antérieur corrigé le 2026-12-11 (« go 1366 »)** : Inventaire complet et Comptage du rayon à 0 px à 1366 × 768 et 1536 × 890,
clair et sombre (actions dans la ligne du titre, clôture et inventaires clôturés en fenêtres ; voir charte-graphique.md).
**Points validés par le titulaire le 2026-12-11** : réservation par produit (tous ses lots de l'inventaire) et non par lot ; nom
complet affiché (« En cours de comptage par Karim Mansouri ») ; attribution des rayons et libération d'un produit réservées au
titulaire ; en imposés, le titulaire aussi ne compte que ses rayons (il peut se les attribuer) et un rayon sans attribution n'est
comptable par personne ; réglages locaux non mutualisés par le central ; la répartition ne joue que pour l'inventaire complet (pas
l'inventaire tournant, produit ni sensibles) ; lancer l'inventaire complet et répartir se font sur le poste (le téléphone n'y a pas accès).
**Validé par le titulaire le 2026-12-11 (« go recommandations »), codé, non commité, sans script** : (4) en « Rayons conseillés »,
seul un rayon attribué à un autre employé demande l'avertissement (« Ce rayon est attribué à <nom> », journal `rayon_de`) ; un rayon
attribué à personne se compte librement (téléphone : « Rayons libres ») ; imposés inchangé. (5) Produit libéré : compte gardé,
« Déjà compté : N, par <nom> » et « Repartir de zéro » (poste et téléphone ; comptes de tous les employés sur tous les lots du produit
retirés, boîtes identifiées déjà scannées gardées au nom de celui qui recompte, journal `inventaire_compte_remis_a_zero`). (6)
« Terminer » : question « <nom> a compté il y a N min : terminer quand même ? » si un autre employé a compté depuis moins de 10 min,
refus serveur sans confirmation, confirmation au journal `inventaire_termine`. (7) Pack « Inventaire » remis sur les réglages du
comptage à plusieurs, ouvrir et libérer, et mis sur « Repartir de zéro » (8 routes du pack dans `InventaireEndpoints.cs`) ; `GET
/equipe` et la répartition des rayons (inventaire complet, offre de base) restent sans pack comme leurs voisines. Essai réel sur la
copie i1 (`outils\i1\essai-recommandations-i1.mjs`, deux téléphones à 360 px et poste) : 33 étapes OK, 0 px partout (poste 1536 ×
890 et 1366 × 768, clair et sombre ; téléphones sans défilement horizontal, clair et sombre). **À confirmer** : sans le pack B, la
réservation d'un produit au toucher de la case n'a plus lieu (le poste n'appelle plus « ouvrir », le téléphone ignore le refus) : elle
se fait au premier comptage ; « Libérer », « Repartir de zéro » et les réglages du comptage à plusieurs exigent le pack B ;
« Repartir de zéro » non essayé avec des boîtes identifiées (pas de boîte sérialisée dans la copie i1 ; règle couverte par la requête
et les tests unitaires seulement).

**Avancement du lot 2 (2026-12-09 soir), non commité** : 2a/2b faits (demande à un confrère depuis la Caisse, 24 h, arrivée par échange
reçu ou achat, relance, annulation) ; règlement en espèces par tiroir ou coffre (complément du tiroir, annulation tracée) ; réception à la
Caisse avec prix d'achat proposé et stock avant/après ; balance par confrère et échanges non compensés ; demande malgré le stock justifiée
(liste « demande_malgre_stock ») ; « Disponible ailleurs » pré-rempli. Script 223 complété (section 6) et repassé deux fois sur
`pharmacie_dev`, `pharmacie_test` et la copie m108 après sauvegarde ; init régénéré ; tests : application 3483, domaine 874, architecture
1161, SQL « Tests 223 : OK ». Charte mesurée (Solde par confrère, non compensés, Demandes, réception : clair, sombre, 1536×890 et 1366×768, 0 px de
défilement de page). Lot 2c fait depuis (voir plus bas, « Lot 2c terminé ») ; pack de l'écran Échanges **décidé le 2026-12-11** : écran
entier dans l'offre de base (pack G recentré, voir la section suivante) ; lots 3 et 5 codés le 2026-12-11 (voir plus haut) ; **reste** :
lot 4 codé le 2026-12-11 (script 233) ; lot 6 : plan H2 écrit, « go all H2 » donné.
Ventes en attente par poste : 50 par défaut, réglable de 5 à 200 (script 224, passé sur `pharmacie_dev`, `pharmacie_test` et m108 après
sauvegarde, « Tests 224 : OK », init et miroir du central régénérés). Administration › Caisse : défilement de 34 px en 1366×768 quand un message s'affichait,
corrigé (« go défilement », message dans la ligne du titre, 0 px mesuré clair et sombre). Tests du central : exception du test 031
pour `cloud_ecran_matdemande_liste` (motif saisi par l'éditeur, « go 031 exception ») ; retour du 108 ajouté aux chaînes de retour
des tests 102 et 103, test 108 ajouté à la suite du central. **Lot 2c** (demande par le central) : « go » du 2026-12-09, décisions
prises (groupe actif, autres réseaux coupés par l'interrupteur ; alerte au poste comme les ordonnances Qarib ; échange donné et reçu
gérés des deux côtés ; le confrère voit aussi le nom de l'employé), en cours. **Fait** (2c-1 à 2c-3) : central 109 (passé sur
`pharmacie_cloud_dev` et la copie d'essai m105, « Tests 109 : tous réussis », suite du central 340/341 dont 1 ignoré, test du retour
062 seul complété par le 109) ; script officine 225 (passé deux fois sur `pharmacie_dev`, `pharmacie_test` et m108 après sauvegarde,
« Tests 225 : OK », init officine régénéré, protection des demandes redéfinie, liste « refus_demande_confrere ») ; relève, routes,
pastille « Confrères », Demandes reçues, rubrique « Demandes envoyées » ; essai réel m108 aller et retour (demande reçue acceptée 2/3,
demande envoyée transmise puis refus vu) ; charte mesurée (0 px). **2c-4 fait** (« go 2C-4 ») : remise par échange donné (stock sorti,
demande reliée dans la transaction, lots annoncés au central, relève si injoignable) et réception pré-remplie chez le demandeur ; essai réel
m108 dans les deux sens (DEM-2026-00901 remise, lot D7C 121 → 119 ; DEM-2026-00006 reçue pré-remplie, close « reçue » au central).
**Historique** (« go points 1 à 4 ») fait : totaux sous la liste, historique d'un confrère avec solde après chaque ligne, par produit, à une
date ; lien « Imprimer la décharge ». Aucun script : lectures seules. Lot 2c terminé, vendeur prévenu de la remise compris (pastille « demande servie par le confrère », 2026-12-09).

Besoin du titulaire du 2026-12-09 et réponses aux questions, tout est à coder (lot par lot) :
- **Registre des échanges (point 1)** : donner ou recevoir des produits d'une autre pharmacie, solde par confrère au jour, au mois, à
  l'année ou sur une période, tout tracé (journal, bon d'échange imprimé, mouvements de stock et de boîtes). **E1** valeur d'un échange
  au choix (prix d'achat, prix public ou montant libre) ; **E2** règlement du solde au choix (produits ou argent, chaque règlement
  tracé) ; **E3** psychotropes et stupéfiants à la décision du titulaire (réglage, désactivé par défaut) ; **E4** nouveau droit,
  titulaire et pharmacien assistant par défaut ; **E5** coder sans attendre l'avis juridique, en cherchant le cadre légal.
  **Cadre légal trouvé** : décret exécutif 19-379 du 31 décembre 2019 (JO n° 01 du 5 janvier 2020), art. 29 : les échanges ou
  transferts de psychotropes entre officines se font **par décharge qui précise la nature et la quantité**, notifiée à la commission de
  wilaya (aux deux commissions si les wilayas diffèrent, qui informent la commission nationale) ; art. 30 : registre des entrées de
  l'officine (annexe 12) ; art. 32 : registre informatisé imprimé chaque jour, signé, gardé 5 ans. **Aucun texte trouvé** sur
  l'échange des médicaments non psychotropes entre officines (loi 18-11 et décret 21-82 lus en extrait seulement) : avis du CNOP
  toujours utile (R2).
- **Produit chez un confrère (point 2)** : les deux voies au choix du pharmacien : orienter le patient (déjà codé, désactivé jusqu'à
  R1-R5) ou **honorer l'ordonnance** (le produit est demandé au confrère, la vente reste en attente). **O1** le patient attend ou
  revient, selon son choix, et le vendeur peut faire d'autres ventes ; **O2** demande valable 24 heures ; **O3** codé après le registre.
- **Pharmacies hors Tracodex (point 3)** : **H1** fiche de confrère hors Tracodex dans le registre des échanges (avec le point 1) ;
  **H2** module complet (inscription par l'éditeur, accès au site du central, réponses manuelles) : à prévoir, plan écrit, pas de code.
- **Inventaire au téléphone (point 4)** : existe (page mobile, inventaire tournant et rayons d'un inventaire complet) ; **I1** essai
  réel ; « prévoir tout » : plusieurs employés sur le même rayon (saisie à la main qui écrase celle d'un collègue), iPhone (certificat
  HTTPS du serveur à installer, caméra par ZXing non essayée sur un vrai iPhone), répartition des rayons.
- **Vente en instance d'ordonnance (nouveau besoin)** : un patient connu ou nouveau prend un médicament, l'ordonnance arrive plus tard
  (durée maximale réglée par le pharmacien, de 1 à 30 jours ou plus) ; quand le patient revient avec l'ordonnance, la vente est reprise
  et suit le parcours normal. **V1** le patient ne paie **rien** à la prise : tout se paie à la reprise ; **V2** délai dépassé :
  alerte au titulaire chaque jour, il choisit (prolonger, vente sans ordonnance au prix plein avec le reste en dette du patient, ou
  médicament rendu) ; **V3** psychotropes et stupéfiants **exclus** ; **V4** nouveau droit (titulaire et assistant par défaut, code
  d'un ayant droit sinon) et limites réglables par le titulaire (nombre d'instances ouvertes et montant par patient).
- **Délivrance sur une ancienne ordonnance du patient (nouveau besoin)** : pour un produit qui exige une ordonnance (liste I ou II),
  **jamais un psychotrope ou un stupéfiant**, le pharmacien reprend une ordonnance précédente du patient. **A1** âge maximum réglable
  par le titulaire, 12 mois par défaut (au-delà, l'ordonnance n'est pas proposée) ; **A2** compteur des délivrances sur cette
  ordonnance affiché, maximum réglable (vide = sans maximum) ; **A3** nouveau droit (titulaire et assistant au départ, code d'un
  ayant droit sinon), chaque délivrance inscrite au journal ; **A4** une telle délivrance est **toujours une vente libre**, jamais en
  tiers payant (aucune part de l'organisme).

## Bloqué ou en attente (point du 2026-12-01)

Actions qui ne peuvent pas être faites maintenant, avec ce qui les débloque.

| Action | Bloquée par | Pour débloquer |
|---|---|---|
| Retournage des vidéos de démo r1, r3, r5, r6, r7, r8 en voix A | Lancement du poste et des API refusé par les permissions ; passage de minuit (refus « Trop de quantités » de r6) ; traces créées dans les bases de démo | « lance le retournage, données de démo ok », API du titulaire arrêtées, de jour |
| Déplacer les sauvegardes du 202 (`bin\horsvs\a202\sauvegardes\`) et du lot Chifa (`pharmacie_*-avant205.dump`, dossier temporaire de session) vers `C:\MesAtlassian\sauvegardes-bd` | Déplacement refusé par les permissions | Le titulaire les déplace, ou autorise la commande |
| ~~Captures de la fenêtre « équivalent en stock »~~ (faites le 2026-12-09, PAROL → SUPPFADOL 300 : 0 px, clair et sombre, 1 536 et 1 366 ; cas « Autre » avec texte mesuré aussi, 0 px) ; mesure de la ligne « majoration et FAE » et de la case « 10 % » à la caisse | Session titulaire sur une autre instance ; pas de vente Chifa d'essai | Essai par le titulaire, ou instance d'essai avec une vente CNAS facturée |
| ~~Mesure du bandeau « ← Revenir à la caisse » de l'écran Réseau d'officines du poste~~ (faite le 2026-12-09 sur l'instance d'essai m108 : 0 px, clair et sombre, 1 536 × 890 et 1 366 × 768, avec et sans vente mise de côté ; captures `C:\MesAtlassian\essai-v28-captures\2026-12-09-reseau\`), 1 536 × 890 et 1 366 × 768, clair et sombre (correctifs de la revue du 2026-12-01, constat 15 ; les écrans du central sont mesurés, voir ecrans-central.md) | Demande une API et un poste lancés avec une session titulaire (une seule session par employé : risque de déconnecter le titulaire) sur une base d'officine jetable | Go pour lancer une instance de mesure, ou mesure par le titulaire |
| Caisse, maquette A : consigne « en doute » non reproduite à l'essai (elle suit une panne pendant un encaissement) ; menu replié non mesuré sur l'État de la caisse et la clôture | Rien n'est encaissé à l'essai | Essai de panne par le titulaire, ou instance jetable dédiée |
| Deux échecs de `SaisonsSqlTests` (21 jours au lieu de 20) | Suites lancées juste après minuit (effet de date probable, À VÉRIFIER) | Relancer Infrastructure.Sql de jour |
| Contrôle « avant signature » à la manière d'un autre logiciel (lire la facture EN COURS dans CHIFA-Officine) | La facture en cours n'est pas dans `STOCK.mdb` (seulement après signature) ; source inconnue | Fichiers de l'installation CHIFA-Officine (liste de l'étude passerelle) ; en attendant : contrôle de NOTRE vente avant signature (fait, lot B du 2026-12-01) |
| Passerelle P1 (liste CHIFA, faite le 2026-12-01) : durée de chaque ligne pour les produits qui ne sont pas des psychotropes ; essai du bloc et du ticket avec une vraie vente CNAS/CASNOS sur un poste ; le champ « Médicament » de CHIFA-Officine accepte-t-il le code CNAS ? | La caisse ne garde aucune durée par ligne (seule la durée de l'ordonnance d'un psychotrope existe) ; essai fait sur un aperçu et un rendu d'essai seulement | Décision du titulaire : saisir une durée par ligne (script) ou la laisser à CHIFA-Officine ; essai sur un poste CHIFA. P2 (codes-barres) attend cet essai |
| Ordonnances du bordereau Chifa (prescripteur, date, posologie) | Absentes de `STOCK.mdb` ; format des fichiers exportés inconnu | Dossier d'export (`CNAS_SIGNED`) et autres bases de l'installation CHIFA-Officine ; fichiers signés : examen chez le titulaire ou identifiants remplacés par lui |
| Écran CVM / MDN complet | Format de la feuille de soins militaire et règles de la convention inconnus | Une feuille anonymisée ou ses rubriques |
| Majoration Chifa : sens du sigle FAE, FAE pour la MDN, critère complet de la 10 %, choix 10 %/20 % (805 factures), non-cumul avec la substitution, retrait du FAE au retour total | Règles non publiées (convention CNAS en vigueur introuvable) | Convention CNAS en vigueur, ou réponse de la CNAS |
| Code d'activation version 2 de `pharmacie_test` (« Code non lié au serveur ») | Empreinte illisible sans droits d'administrateur ; signature avec la clé privée de l'éditeur | API en administrateur, puis signature par le titulaire (`docs/signer-code-activation.md`) |
| Scripts 111b et 194 avec un vrai superutilisateur PostgreSQL | Mot de passe de `postgres` non disponible | Essai par le titulaire sur une base d'essai séparée |
| Droit du compte du service sur la clé privée du certificat HTTPS (revue n° 42) | Vérification sur un vrai serveur | Essai sur le PC serveur (icacls ou certlm.msc) |
| Avis juridiques : charte v2 sans nouvelle signature ; patients inactifs gardés sans limite ; durée légale du registre des psychotropes ; application patient (photo d'ordonnance = donnée de santé, loi 18-07) | Hors du code | Avis d'un juriste / CNOP / ministère |

**Robustesse WebView2 faite le 2026-12-02 (« go robustesse WebView2 », sans script SQL)** : le poste gère `ProcessFailed` (rechargement de la page, recréation du contrôle si le navigateur tombe, 3 relances en 2 minutes au plus, bandeau « Réessayer » / « Relancer le poste », panier de la Caisse mis de côté en mémoire et rendu ; option de secours `--disable-gpu` documentée). Essai réel sur pharmacie_test (rendu, GPU, navigateur, limite) : captures `C:\MesAtlassian\essai-v28-captures\2026-12-02-webview2\`. **Reste** : un plantage à l'intérieur du composant (`EmbeddedBrowserWebView.dll`, comme celui de 00:31) ferme encore le poste, aucun événement n'est possible ; échec ponctuel de création du périphérique Direct3D 9 à la recréation du contrôle (constaté une fois, cause À VÉRIFIER, parade : délai avant recréation et bandeau « Relancer le poste ») ; saisie non validée hors Caisse perdue à la relance ; essai du bouton « Relancer le poste » non fait.

**Lot B Chifa fait le 2026-12-01 (commité `7d2d7aa`, script 206 passé sur `pharmacie_dev` et `pharmacie_test`, init à jour)** : lecture d'une copie de `STOCK.mdb` sur demande (lecture seule), « CHIFA non traitées » (filtre par mois), « Exclure du traitement » une facture CHIFA, contrôle de notre vente avant signature à la caisse. **Décisions validées par le titulaire le 2026-12-01 (« ok recommandations lot B »)** : copie désignée par `Chifa:CopieStock` et faite par une tâche planifiée hors des heures de facturation ; lecture seulement sur demande, par le bouton ; droits `chifa.importer` (vendeurs compris) et `chifa.exclure` (titulaire et assistant) ; contrôle avant signature non bloquant ; pas d'anonymisation d'une copie réelle tant que le titulaire ne la demande pas. À essayer dans l'officine avec une vraie copie (pilote ACE 16 64 bits sur le serveur, droits du compte du service sur la copie).
**Revue du lot B corrigée le 2026-12-01 (commitée `0ecad3d`, sans script SQL)** : lecture de STOCK.mdb en opération lourde au poste (10 minutes) ; enregistrement et journal indépendants de la requête une fois la copie lue (lecture abandonnée par le poste : aboutit et journalisée, 5 minutes au plus) ; connexion Access sans réserve, dossier privé supprimé en 5 essais, restes `tracodex-chifa-*` de plus d'une heure purgés à la première lecture, aucun chemin du serveur dans les messages ; fichier abîmé : refus clair ; valeur illisible ou hors bornes : seule la facture est ignorée ; dates natives seulement (une date en texte n'est jamais analysée : facture ignorée et comptée) ; lignes triées sur toutes les colonnes ; doublons de n° comptés dans les ignorées et journalisés ; détail d'une facture : vue `v_produit_code_cnas` calculée une fois par facture au lieu d'une fois par ligne (EXPLAIN sur `pharmacie_dev`) ; central : erreur du refus en tête des fenêtres de formulaire, textes longs réellement coupés (« … », texte entier au survol) ; poste : « Exclure du traitement » grisé pendant une action, erreur de lecture gardée jusqu'à la lecture suivante. **Vérifié le 2026-12-01 sur une vraie copie de STOCK.mdb** : colonnes en texte (`num_fact` Texte(8), `num_bord` Texte(6), `num_enreg` Texte(5) : zéros de tête gardés), dates natives, 66 Mo pour 22 252 factures. **Question ouverte** : produits SHP et tarif de référence.
**Revue de la part par ligne corrigée le 2026-12-01 (sans script SQL)** : règle « SHP hors tarif de référence » tranchée par le titulaire (prix hors SHP comparé au tarif pour la note d'écart, la 10 % et le contrôle avant signature ; ligne de volet : prix complet comparé au prix Chifa, note « écart au prix Chifa ») ; note d'écart seulement sur une ligne remboursée ; majoration et FAE effacés dès que les totaux changent, répartition incohérente refusée ; parts et réductions effacées à la caisse quand le recalcul échoue ; taux retenu dans l'info-bulle. Commité le 2026-12-01 (`fb2627e`). **Contrôle avant signature aligné sur la caisse pour les lignes de volet (2026-12-01, commité `9d451d1`)** : prix SHP compris comparé au prix Chifa du volet envoyé par la caisse (« Prix au-dessus du prix Chifa du volet »). Captures (liste I au tarif, sans écart, 0 px de défilement, clair et sombre, 1 536 × 890 et 1 366 × 768) : `C:\MesAtlassian\essai-v28-captures\2026-12-01-parts-revue\`. 

**Obligations de la caisse (2026-12-01, « ok recommandations caisse obligations » puis « go caisse obligations », sans script SQL, commité `a328fce`)** : défaut corrigé, un psychotrope s'encaissait avec un médecin seul (l'objet ordonnance était créé dès le choix du médecin) ; psychotrope ou stupéfiant : n° d'ordonnance et image obligatoires (sans image : validation par code comptoir, journal `vente_ordonnance_sans_image`) ; tiers payant sans volet : médecin et date de prescription exigés ; wilaya du médecin obligatoire à la création et à la modification, fiche sans wilaya refusée en tiers payant ou pour un psychotrope ; fin de droits CNAS/CASNOS obligatoire en tiers payant, droits expirés refusés sauf validation par code (journal `vente_droits_chifa_expires_valides`), vente libre possible. Reste À VÉRIFIER : droit du valideur (`caisse.vendre_sans_ordonnance` retenu pour les deux validations), fenêtre « Faire autoriser » non essayée en réel, capture de la fenêtre « Nouveau médecin » manquante. Captures : `C:\MesAtlassian\essai-v28-captures\2026-12-01-caisse-obligations\`.
**Lot C fait le 2026-12-01 (indications thérapeutiques pour le conseil au comptoir, sans script)** : écran Administration › Indications › « Produits » (ajout d'un produit, de tous les produits actifs d'une DCI après aperçu, retrait en masse ; mêmes règles et même journal que la fiche produit) ; à la caisse, mention « Indication : … » et pastille-filtre quand le texte tapé est une indication. Aucune liaison créée sur `pharmacie_dev` : le titulaire relie ses produits (la recherche « toux » ne renvoie rien tant qu'aucun produit n'est associé). **Recommandations du lot C validées par le titulaire le 2026-12-01 (« ok recommandations lot C »)** : (1) les 10 indications de départ sont validées telles quelles ; (2) l'ajout par DCI est refusé en entier si un produit a déjà 20 indications ; (3) le titulaire relie lui-même ses produits sur la base de dev avec le nouvel écran, en commençant par les DCI courantes.
**En-tête du central corrigé le 2026-12-01 (commité `fb2627e`, sans script)** : à 1 536 × 890, l'en-tête de l'éditeur débordait de 65 px (bouton du compte sorti de 53 px) ; domaines resserrés jusqu'à 1 700 px, marque puis nom du compte coupés par « … » si la place manque (nom complet au survol), liens et bouton du compte de 44 px, en-tête de 73 px. Mesuré éditeur et titulaire, 1 536 × 890 et 1 366 × 768, clair et sombre : 0 px de débordement de l'en-tête et de la page, sauf `/officines` à 1 366 × 768 (2 px vertical, contenu de la page, 3 px avant la correction : À VÉRIFIER). Captures : `C:\MesAtlassian\essai-v28-captures\2026-12-01-entete-central\`.
**En cours (point du 2026-12-02)** : aucun chantier ; dépôt propre (dernier commit `8aa8b75`). **Fait le 2026-12-06** : protection de rejeu des scripts centraux 080 et 085 (l'instantané de la vitrine n'est plus écrasé quand une version plus récente, reconnue à son commentaire, est en place) ; 224 bases jetables supprimées (gardées : bases de recette 1 à 4 et UI, `pharmacie_cmp170`, bases d'essai de restauration, sur décision du titulaire). **Décidé le 2026-12-09** : le QR de l'affiche sert à faire installer Tracodex Qarib par le patient (il ouvre déjà l'application sur la fiche de l'officine ; **fait le même jour** (« go QR installer », non commité) : adresse marquée `?via=qr` (affiche et ticket), bandeau « Installez Tracodex Qarib » sur la fiche (Android : bouton ; iPhone : consigne « Partager »), « Plus tard », « Ma pharmacie » à l'accueil, première ouverture de l'application installée sur la fiche, consigne fr/ar à côté du code de l'affiche ; vérifié à 390 × 844, fr et ar, clair et sombre (12 cas, 0 défaut) et affiche A4 la plus chargée sans débordement ; **reste** : essai sur un vrai téléphone Android et iPhone, relecture de l'arabe, texte sous le QR du ticket à régler par l'éditeur au central (par exemple « Scannez pour installer Qarib ») ; **Sur « go »** : nettoyage des bases jetables (≈ 145, dont `pharmacie_q`, `pharmacie_cloud_q`, `pharmacie_recette_m`, `pharmacie_cloud_recette_m` : liste montrée avant toute suppression) ; durée par ligne à la caisse pour la liste CHIFA (déconseillée). **Base de développement** : interrupteur Qarib OUVERT par le titulaire le 2026-12-01 à 23:19 sur `pharmacie_cloud_dev` (à couper après les essais) ; adresse officielle de la Diffusion à saisir (`https://qarib.exemple.dz` en essai) ; 6 officines non publiées (aucun accord). **Sauvegardes** : celles faites par `psql-proprio.ps1 -Dump` (compte `pharma_app`) peuvent être incomplètes pour les tables du central sous sécurité par ligne : sauvegarde complète par `postgres` (pgAdmin) avant tout script destructif au central. Au plus deux chantiers à la fois.
**Point du 2026-12-06 (soir), tout commité** : revues de code corrigées (`32f89dc6`, `ba24e9c7`, `57c4bdaf`, `67406faa` : stock réservé au nouvel essai du jugement, « déjà jugé » reconnu, relève à l'heure de la base, filtre employé réservé au titulaire, écran Pilotage › Qarib, « Refus en cours par un collègue ») ; verrou de refus Qarib (10 min, levé à la réponse du central ; filet de la relève : ordonnance remise à juger + une alerte groupée au titulaire, journal dans la même transaction) ; affiche : QR toujours celui de la fiche de l'officine (`e4cdbc50`) ; rejeu protégé des scripts centraux 080 et 085 (`6b43859c`) ; 224 bases jetables supprimées. **Essais réels restants** : refus interrompu (poste arrêté pendant l'appel, 10 min), « Refus en cours par un collègue » à deux postes, filtre par employé, message « Détail indisponible », statistiques du central avec 5 officines actives. **Note** : les points « NON commité » du 2026-12-05 ci-dessous sont commités depuis (`b4f58270`).
**Point du 2026-12-06 (statistiques Tracodex Qarib, à jour)**, commits `b4f58270`, `de3a7b81` (corrections de revue) et `67ebeb15` (écran du poste) : **lots 1 à 7 faits** (écran central `/patients/statistiques` : wilaya filtrée « code · nom », montant indicatif, lien « Voir toutes les wilayas » ; 0 px à 1536×890 et 1366×768, clair et sombre, cas « Données insuffisantes » seulement : `pharmacie_cloud_dev` a moins de 5 officines actives, le cas avec chiffres reste à mesurer sur une base qui en a 5). Plan : `docs/taches/2026-12-05-stats-qarib/plan.md`. Fait : script officine 217 (journal des étapes sans donnée patient) et 218 (auteurs d'annulation) ; script central 100 (auteurs de fin, compteurs par officine et par jour) ; API du poste `GET /api/pilotage/qarib` et `/detail` ; écran **Pilotage › Tracodex Qarib** ; écran central `/patients/statistiques` ; route 101 (réservations terminées, passage sur dev **à vérifier**) ; documentation (`regles-metier.md`, `fonctionnalites.md`). Corrections de revue : refus compté sous le verrou de l'employé, ordonnance retenue 2 min avant l'appel au central, photo effacée seulement si personne d'autre ne l'a prise, mise de côté gardée si la réception du jugement est incertaine, lecture du central hors transaction, 200 fins les plus récentes au 101, reprise du 217 faite une seule fois. Dans le même commit `b4f58270` : stock réservé Qarib (mise de côté avant envoi au central), refus de réception, pagination et filtres d'Administration › Droits et des conflits Chifa, `docs/sauvegarde-complete-bases.md` (procédure non encore essayée). **Restes** : (1) tableau de détail du poste trop court en 1 366 × 768 (2 lignes) ; (2) filtre par employé non essayé à l'écran ; (3) plafond du stock libre au miroir non ajouté (protection supplémentaire facultative). **À faire par le titulaire** : remettre « envois par 24 heures » à 10 au central ; relire l'arabe du message patient ; décider des retours arrière des scripts centraux 040 à 044 ; essayer `docs/sauvegarde-complete-bases.md` ; commit sur demande (sans `docs/taches/`).
**Point du 2026-12-05 (fin de journée), NON commité** : **lot C (refus à la réception)** revu (`docs/taches/2026-12-05-limites-et-refus/review.md`), 3 constats importants corrigés (ligne effacée aussitôt de la file, refus + effacement + journal en une transaction, message si le poste n'enregistre pas, styles) ; droit gardé : `patients.juger` ; **essai réel réussi** (3 refus, ligne effacée, photo effacée en base, patient « Sans réponse » sans raison, suivi par employé, alerte au titulaire au 3e refus) ; mesures 0 px clair et sombre (captures `C:\MesAtlassian\demo-tracodex\outils\captures\refus-c-2026-12-05\`) ; manque la capture de la fenêtre « Décliner » en clair. **Revue globale** (serveurs, base, écrans, par sondage) : correctifs faits (double clic, styles en ligne taille et couleur, `AvisQarib`, jour courant par `IHorloge`, test `CodeQr`) ; 12 écrans mesurés 0 px clair et sombre (`captures\mesures-revue-2026-12-05\`). **Application patient** : message explicite quand le service des ordonnances est fermé (cache `qarib-v9`). Miroir central 002 régénéré et repassé sur `pharmacie_cloud_dev` (sauvegarde avant), init central régénéré. Tests : Application 3 256, Domain 874, Architecture 1 110, Sql 147, Patient 326, Vitrine 123, Cloud.Web 409. **Reste** : (a) remettre « envois par 24 heures » à 10 au central (mis à 50 pour l'essai) ; (b) relecture de l'arabe du message patient ; (c) hauteurs encore écrites dans une trentaine d'écrans ; (d) retours arrière des scripts centraux 040 à 044 : la règle s'applique-t-elle ? (décision) ; (e) deuxième passe de revue (saisie vidée après refus, tuiles, défilement, concurrence du stock) ; (f) commit sur demande. **Deuxième passe de revue faite** : saisie gardée et tuiles conformes ; stock réservé Qarib corrigé (verrou par produit à la vente et à la mise de côté, tests SQL 149) ; `vendre_boite`, clé d'encaissement et UG en réception : aucun défaut ; Administration › Offre corrigé (11 px à 1 366) ; ordre des verrous produit puis lot fait aussi pour le retour client, le retour fournisseur et l’inventaire (tests SQL 149, Application 3 256, Architecture 1 110) ; restent : réception (ordre de saisie, risque faible) ; mise de côté avant de prévenir le central faite (validée par le titulaire, tests SQL Qarib 12) ; mesure des votes d'entraide au central ; tableaux sans pagination de Droits et Conflits Chifa (vides à l'essai).
**Tracodex Qarib (point du 2026-12-05 soir)** : commités `db0fdb34` (vague 4, essai réel, stock réservé 215) et `075349a2` (prix SHP inclus, messages des limites) ; B fait (limites d'envoi réglables : scripts central 098 et qarib 005, relais, essai réel). B commité `e05ba8f6`. **C fait le 2026-12-05, non commité** (refus à la réception : scripts central 099 et officine 216, inits à jour, tests ; essai réel avec captures à faire). **Reste** : (1) essai réel de C et commit sur demande ; (2) « reste 1140 min » à écrire en heures ; (3) délai de réponse de 19 h à vérifier (heures d'ouverture ?) ; (4) aide « produits remis en vente » affichée avant toute réservation ; (5) ticket de préparation sans imprimante : message trop long ; (6) menu de la caisse fermée : motif collé au libellé ; (7) avis urgent depuis un poste vendeur à essayer ; (8) mesures clair et sombre des écrans touchés ;
**Tracodex Qarib (point du 2026-12-02)** : V1, S1, V2, C1, P1, C2, C3, correctifs de l'accord, itinéraire, Diffusion (QR du ticket, affiches, logo), mentions légales (085), recette du lot M (15 points réussis), gardes périmées, noms arabes des wilayas (211/087), service Windows/Linux, bascule sur la clé de secours, envoi immédiat (≈ 50 s du poste à la vitrine), alerte de publication (088), profils Visual Studio « dev réelle » : tout est commité (`fb2627e` à `8aa8b75`). Avant toute ouverture au public : juriste et CNOP (charte, textes légaux, loi 18-07, logo au serpent, durée du journal du proxy), hébergeur en Algérie et HTTPS, domaine et marque (INAPI), vraies mentions légales, relecture de l'arabe (application, affiches, ticket, 69 wilayas dont 33 Illizi et 59 à 69), essais sur téléphones réels (installation, itinéraire, lecture des QR), service Windows installé en réel, e-mail d'alerte réel.
**Décidé le 2026-12-01 (« ok recommandations ») et fait** (`207e6b8`, `b1a4c82`) : (1) **fait le 2026-12-01 (script 210)** : psychotrope sans image d'ordonnance validé par le code d'un **autre** employé ayant `caisse.vendre_sans_ordonnance`, jamais le vendeur (serveur, fenêtre « Faire autoriser », journal et registre nomment vendeur et valideur) ; **À VÉRIFIER** : valideur non envoyé au central (colonne exclue de la synchronisation), fenêtre non essayée avec un vrai psychotrope ; (2) central : dernier numéro émis gardé par officine et par série (tickets, factures, avoirs, C-, R-, RC-, RG-, BS-) dans une table jamais purgée ; (3) **fait le 2026-12-01 (sans script)** passerelle CHIFA P1 : liste CHIFA de la vente (code CNAS, nom CNAS, quantité, durée) à la caisse et sur le ticket, sans codes-barres (P2 après essai sur un poste CHIFA) ; durée connue seulement pour un psychotrope, voir le tableau ci-dessus ; (4) données d'essai Qarib de `pharmacie_test` gardées ; (5) wilayas 65 « Aïn Ouessara » et 68 « Bou Saada » : déjà alignées sur le JO n° 25 du 05/04/2026 (script 184 ; vérifié le 2026-12-01 sur `pharmacie_dev`, `pharmacie_test` et `pharmacie_cloud_dev`), rien à faire.
**Application patient** : recommandations du cadrage validées le 2026-12-01 (page web installable ; P0 vitrine → P1 réservation avec code → P2 photo d'ordonnance → P3 ; gratuit pour le patient ; classement par distance ; service coupé par défaut). P0 sur « go P0 » ; vérification du compte patient : au comptoir d'abord (P1 n'attend plus de fournisseur), puis WhatsApp Business après avis juridique et compte Meta Business de l'éditeur (décision du 2026-12-01) ; aucun pilote réel avant avis CNOP, hébergeur et avis juridique (loi 18-07).
**Tracodex Qarib (P0, vitrine publique)** : plan P0 validé le 2026-12-01 (« ok recommandations P0 »). **Lot V1 fait le 2026-12-01** (script 207 passé sur pharmacie_dev et pharmacie_test, init et miroir 002 à jour ; API locale `/api/vitrine` : horaires, exceptions, fiche publique, accord du titulaire, retrait, état et charte relus au central). **Lot V2 fait le 2026-12-01** (écran Administration › Tracodex Qarib : horaires, exceptions, fiche avec aperçu fr/ar/en, accord du titulaire ; 0 px aux deux tailles, clair et sombre ; reste à essayer la lecture de la charte et l'accord de bout en bout une fois les routes du lot C2 en place ; libellés arabes à faire relire ; « jours ouvrés » = dimanche à jeudi à confirmer). **Lot C1 fait le 2026-12-01** (script central 080 passé sur pharmacie_cloud_dev, retour testé ; seule base centrale locale ; texte de la charte version 1 provisoire à faire relire par le juriste et un arabophone ; seuil « validité des gardes » non transmis dans vitrine-v1 ; nom_ar de la commune 1384 avec un espace en tête dans la référence, nettoyé à la volée, puis corrigé le 2026-12-01 par les scripts 208 (poste) et 081 (central), passés sur dev, test et cloud_dev). Restent, chacun sur « go » : C3 central (écrans de l'éditeur ; le script 080 a déjà fait la conservation des 3 miroirs, l'interrupteur, la charte et l'instantané), M mise en production (P1 fait, voir ci-dessous). **Lot S1 fait le 2026-12-01** (service `src/Pharma.Vitrine` : ingestion signée et API publique en lecture seule, fermé par défaut ; contrat partagé `Pharma.Shared/Vitrine` à reprendre tel quel par C2 ; exploitation : docs/vitrine-exploitation.md). À confirmer pour S1 : identifiant de clé (16 caractères hexadécimaux du SHA-256 de la clé publique, à reprendre par C1 dans `vitrine_cle_publique`), instantané refusé s'il n'est pas sous la forme canonique, `/sante` protégé par le certificat du central. **Lot C2 fait le 2026-12-01** (publication par l'API centrale : service inactif sans adresse configurée, cycle de 5 min, envoi si l'empreinte change, battement de 60 min, reprise à 1, 2, 5, 10 min puis à chaque cycle, aucun nouvel essai après un refus 4xx, journal et purge quotidienne ; routes du poste `GET /api/v1/vitrine/etat` et `/charte` ; console `--vitrine-cle generer|secours|certificat`, `--vitrine-etat`, `--vitrine-envoyer` ; script central 082 : droit de purge à l'API et date de visibilité ; passé sur pharmacie_cloud_dev ; essai de bout en bout sur une copie jetable de la base de dev : instantané reçu par une vitrine locale et lu par son API publique, reprise après arrêt de la vitrine, accord et retrait donnés depuis un poste piloté puis vus dans l'API publique). **Reste, À VÉRIFIER** : hébergeur, TLS du port d'ingestion, émission et renouvellement du certificat client du central, sauvegarde hors ligne de la clé privée et clé de secours générée hors serveur ; **corrigé le 2026-12-01 (« go correctif accord poste »)** : après un accord ou un retrait, le bandeau affiche « envoi au serveur central en cours » / « en cours de prise en compte » au lieu de l'ancien état gardé 5 minutes, relu toutes les 15 s sans bloquer, 10 min au plus (reste À VÉRIFIER : essai avec un vrai central ; captures `C:\MesAtlassian\essai-v28-captures\2026-12-01-vitrine-accord\`) ; délai d'un retrait mesuré à 7 min 8 s sur le poste de développement (visé : environ 6 min ; pas du service ramené de 1 minute à 15 secondes après l'essai, à remesurer) : voir docs/vitrine-exploitation.md § 9.5. À décider : purge des exceptions terminées (90 jours, suppression de données) ; formats exacts des téléphones algériens.
**Tracodex Qarib, lot P1 fait le 2026-12-01** (application patient installable dans `src/Pharma.Vitrine/wwwroot` : recherche près de moi ou par commune, liste, fiche, gardes, fr / ar de droite à gauche / en, clair et sombre, manifeste, service worker et lecture hors ligne ; essais dans le navigateur à 390 × 844 et 1 366 × 768, 0 px de défilement horizontal). **Reste, À VÉRIFIER** : essais sur téléphones réels Android et iOS (installation, lien d'itinéraire, localisation) ; relecture de l'arabe par un arabophone ; textes mentions et confidentialité (éditeur, hébergeur, droits) par le juriste ; seuil de 150 km de la position ; durée de 6 h des gardes hors ligne (fixe dans l'application) ; cache du proxy et limites des adresses partagées au pilote ; nom, domaine et marque (INAPI, magasins).

**Tracodex Qarib, lot C3 fait le 2026-12-01** (écrans de l'éditeur au central : interrupteur coupé par défaut avec cases R1, R4, R7 et code, officines et motifs, exclusions, charte, jours fériés, envois, clés publiques, seuils ; script central **083** (lecture des exclusions avec motif et des clés publiques), passé sur `pharmacie_cloud_dev` ; 0 px de défilement clair et sombre aux deux tailles). **Reste, À VÉRIFIER** : publication d'une nouvelle version de la charte à l'écran (fonction centrale prête). *(Essai avec une officine publiée et lot M faits le 2026-12-01 : voir ci-dessous.)*

**Tracodex Qarib, lot M fait le 2026-12-01** (mise en production, documentation et recette de bout en bout, « go M » du titulaire) : étape 11 du parcours E de `mise-en-production.md` et § 10 de `vitrine-exploitation.md` (ordre des scripts 207, 208 puis central 080 à 083 ; clés principale, de secours et certificat client ; installation de `Pharma.Vitrine` ; réglages ; interrupteur et verrou fermés par défaut, conditions R1, R4, R7 ; numéros après une restauration ; sauvegarde de la clé privée) ; `scripts/mep/verifier_vitrine.ps1` (contrôle en lecture seule) ; `docs/recette-vitrine.md` (recette point par point, sur copies jetables : bases de démonstration et de développement non touchées, interrupteur resté coupé sur `pharmacie_cloud_dev`). **Mesures** : accord 4 min 44 s, retrait 4 min 56 s, exclusion 2 min 19 s, levée 4 min 33 s, vitrine redémarrée 4 s ; pire cas environ 5 min 45 s.
**Tracodex Qarib : ce qui reste avant l'ouverture au public** (aucun de ces points ne se règle par du code seul) : **(1) juriste** : avis sur la charte de publication (version 1 provisoire), les mentions légales et la confidentialité (textes « à valider »), la valeur légale des horaires publiés, les gardes sans accord affichées (données minimales), la conservation des journaux d'accès (30 jours, adresse tronquée) : condition **R7** ; **(2) CNOP** : avis de l'ordre sur la vitrine : condition **R1** ; **(3) hébergeur** : choix, système de la machine de la vitrine, proxy inverse, nom de domaine, réseau privé, supervision, certificat du port d'ingestion : condition **R4** ; le script d'installation du service Windows existe (à essayer) ; **(4) INAPI** : marque « Tracodex Qarib » / « Qarib », nom de domaine `qarib.dz` ou variante, absence d'homonyme dans les magasins, avant toute affiche imprimée ; **(5) relecture de l'arabe** par un arabophone (application, charte, textes de l'aperçu du poste), **noms arabes des wilayas à ajouter au référentiel** (absents : l'application arabe affiche les wilayas en lettres latines) ; **(6) téléphones réels** : essais Android et iOS (installation, lien d'itinéraire, localisation, mode hors ligne) ; **(7) techniques** : ~~gardes périmées encore lues par le statut « de garde » et par la fiche d'une officine~~ (corrigé le 2026-12-01, commit `c3454f9b` : liste, fiche et statut ignorent les gardes au-delà du seuil comme la route `/gardes` ; test `Gardes_perimees_ni_statut_de_garde_ni_gardes_a_venir_dans_la_liste_et_la_fiche`, revérifié le 2026-12-09), génération de la paire de secours hors ligne (aucun outil du dépôt ; méthode `openssl` documentée), essai réel du service Windows et de l'unité Linux chez l'hébergeur (voir « service, clé de secours, retrait et alerte » ci-dessous), publication d'une nouvelle version de la charte à l'écran, audit de sécurité externe, mesure des limites publiques au pilote (adresses partagées des opérateurs mobiles).

**Point du 2026-11-29 (soir)** — fusionné dans develop, NON commité (après `b391df2`) : RS4 recherche dans les réseaux
codée **désactivée** (central 062, interrupteur de l'éditeur + case « conditions R1 à R5 levées », limites réglables), pharmacies de
garde (central 063 et 064 : responsable de zone, import de liste officielle, rappel la veille, ticket et afficheur client), code
demandé pour une autre action (central 065), jetons révoqués en base (local 186), compteurs R-/RC-/RG-/BS- sautés à la promotion
(187), sujet de notification « 2e serveur » (188), rapport de bascule (189), rapport de reprise des données (190), renommage
**Tracodex** pour la mise en production (dossiers, service, exécutables, bases par défaut `tracodex` / `tracodex_central`,
variables `TRACODEX_*` ; anciens noms relus en secours ; clés CNG et protections de fichiers inchangées). Scripts passés : central
062 à 065 sur `pharmacie_cloud_dev`, local 186 à 190 sur `pharmacie_dev` et `pharmacie_test` (sauvegardes dans
`C:\MesAtlassian\sauvegardes-bd`). Suites : Application 2 380, Domain 736, Cloud.Web 257, Cloud 177, Architecture 901, SQL 94.

| Reste | État |
|---|---|
| Scripts livrés illisibles (logique dans un outil obfusqué + droits Windows sur `scripts`) | conversion complète faite (2026-11-29 : 19 commandes, ne restent lisibles que la garde et le contrôle du manifeste) ; reste l'essai réel (pare-feu, tâche planifiée, compte local, partage SMB, magasin de certificats, `pg_basebackup`) et la revue du titulaire |
| Guide de livraison et de mise en production pas à pas | après les scripts illisibles |
| Commandes intelligentes selon les saisons (script 191 : tables de réglage, calcul, écran Administration › Saisons et commandes, colonne Saison dans À commander, alerte) | fait : 191 commité (`c0af010`) ; 6 décisions du titulaire appliquées (script 193 : horizon 30 jours, consommation annuelle, sujet « Commandes et gardes », rupture chez tous les grossistes), 193 passé sur `pharmacie_dev` et `pharmacie_test` ; choix des équipes validés le 2026-11-29 ; non commité ; **reste** : mesures 0 px |
| Captures et mesures 0 px des écrans ajoutés le 2026-11-29 (charte, faute grave, votes, accueil titulaire, gardes, recherche réseaux, poste Réseau d'officines et Gardes, Saisons et commandes) | à faire |
| « Go réseaux sur poste » (2026-11-29, local 192, central 066) : tous les réseaux, exceptions par réseau, départ depuis le poste, titulaire prévenu | fusionné, tests verts ; 192 passé sur `pharmacie_dev` et `pharmacie_test`, 066 sur `pharmacie_cloud_dev` (66 scripts rejoués), init synchro ; choix validés le 2026-11-29 ; non commité ; écran refait en tableau unique (2026-11-29 et 2026-11-30, décisions du titulaire : seulement les réseaux du central, réglages par défaut et localisation sur une ligne chacun au-dessus, « Régler » ouvre les réglages de partage, « Quitter » en rouge, recherche réduite) et mesuré à 0 px (tableau et trois fiches) ; ~~reste : mesure 0 px de la fenêtre du mot de passe~~ (faite le 2026-12-09 : fenêtre « Quitter le réseau » ouverte puis fermée par « Annuler » sans mot de passe, rien envoyé ; 0 px, clair et sombre, 1 536 × 890 et 1 366 × 768) |
| Captures et mesures 0 px des écrans ajoutés le 2026-11-29 (charte, faute grave, votes, accueil titulaire, gardes, recherche réseaux, poste Réseau d'officines et Gardes) | à faire |
| « Go cascade » (2026-11-30) : recherche en cascade dans tous les réseaux (groupe → privés → commune → daïra → wilaya → région → national, sans doublon, lieu préféré du patient, une cascade = une recherche) | fait en local, NON commité : central 067 passé sur `pharmacie_cloud_dev` (sauvegarde dans `C:\MesAtlassian\sauvegardes-bd`), tests SQL, retour testé ; routes central et officine ; écran « Dans mes réseaux » (cascade présélectionnée, lieu du patient, « Élargir », niveaux non interrogés) ; centre d'une daïra ou wilaya = moyenne des centres de ses communes ; identifiants du référentiel local vérifiés identiques au central ; aucun script local ; essayé à l'écran le 2026-11-30 (captures clair et sombre, 0 px à 1 536 × 890, lien de la caisse) ; **reste** : tenue en charge à 13 000 officines (voir ci-dessous) |
| Tenue en charge du central pour la recherche dans les réseaux (question du titulaire du 2026-11-30 : 13 000 officines) | fait en local, NON commité : script central 068 (détenteurs du produit seulement, 200 plus proches par niveau, arrêt à 20 résultats, plan par appel pour la recherche par réseau), passé sur `pharmacie_cloud_dev`, tests et retour ; mesuré sur base jetable de 13 000 officines : cascade 10 à 21 ms, réseau national 64 à 247 ms, 110 à 120 cascades/s ; essai HTTP fait le 2026-11-30 (API centrale en Release, 1 000 certificats d'essai, base jetable de 13 000 officines, PC de développement) : route légère `/etat` 665 req/s (médiane 92 ms à 64 clients) ; cascade 102 à 106 req/s (médiane 137 ms à 16 clients, 526 ms à 64) ; à 256 clients 63 req/s et 6 erreurs 500 : connexions PostgreSQL épuisées (`max_connections` 100, pool Npgsql non borné à 100) ; pool borné (`Cloud:ConnexionsMax` 40, attente 30 s, 503 « saturé » au lieu de 500) et limite globale par certificat derrière un proxy (`Cloud:LimiteParCertificatMinute` 1 000 ; par adresse seulement sans certificat) faits le 2026-11-30, non commités (`ConnexionsCentrales.cs`, `Securite/LimitesCentrales.cs`, tests, MEP § 7.7 et 7.7 bis) ; essai refait avec les limites de production : 256 clients de la même adresse → 105 req/s, 0 erreur, 0 refus, p99 2,9 s (avant : 63 req/s, 6 erreurs 500, p99 15,7 s) ; à 1 024 clients, un premier essai s'est effondré (9 req/s, ≈ 2 min par réponse) ; **non reproduit** ensuite (« go cause 1024 », 3 essais : 103, 99 puis 85 req/s, médiane ≈ 10 s = file d'attente attendue, 0 erreur, outil d'essai non saturé, pool tenu à 40) : cause du premier essai inconnue ; la baisse d'un essai à l'autre vient de la croissance du journal des consultations (cascade 21 ms sur journal vide, 34 ms avec 1,24 million de lignes) ; **journal des consultations traité le 2026-11-30 (script central 069, fait en local, NON commité)** : détail découpé par jour et gardé 92 jours (purge par partition, jamais ligne à ligne), résumés quotidiens gardés 6 ans civils (année A jusqu'au 31/12 de A + 6), textes en tables de référence, deux index ; 176 octets par ligne au lieu de 302 (mesuré sur 1 million de lignes) ; ≈ 117 Go de détail et ≈ 40 Go de résumés à 13 000 officines et 10 recherches par jour ; entretien quotidien par l'API centrale (`EntretienJournalReseau`) ; passé sur `pharmacie_cloud_dev` (sauvegarde `pharmacie_cloud_dev-avant-069-*`), tests et retour ; **reste** : obligation légale de conservation (Q4) À VÉRIFIER, essai HTTP de charge refait avec le journal découpé ; **reste** : choix de l'hébergement (proxy TCP sans déchiffrement, `max_connections`, nombre d'instances), coût de la synchronisation (≈ 220 lots/s pour 13 000 officines, non mesuré) |
| Conservation au central des journaux chaînés et purge automatique des lots bruts (« go » du 2026-11-30, script central 070) | fait en local, NON commité : copies centrales de `journal_vente`, `journal_registre_psychotrope`, `journal_audit` gardées 10 ans civils (script central 135, 2026-12-13 ; 6 ans avant), purge par lots de 50 000 (début de chaîne vérifié seulement), ancre par chaîne (vérification d'intégrité adaptée : chaîne, branches, sceaux, croisée, tickets), BRIN, verrou fermé par défaut (`--purge-journaux`, `--purger-journaux [--simulation]`), service `PurgeConservation` (lots bruts chaque jour, journaux en janvier), renvoi d'une ligne purgée ignoré et compté ; gardes de rejeu ajoutées à 012, 022, 023, 027 ; passé sur `pharmacie_cloud_dev` (sauvegarde `pharmacie_cloud_dev-avant-070-*`), tests SQL, rejeu, retour puis aller ; mesuré sur base jetable (3 M ventes, 2 M registre, 3 M audit) : 2,93 M lignes purgées en ≈ 49 s, lot de 50 000 en 1,1 à 1,5 s (chaînes) et 0,1 à 0,25 s (audit), BRIN 32 à 40 ko ; **reste** : durée légale propre au registre des psychotropes À VÉRIFIER ; décision restante du rapport du 2026-11-30 : purge à la main hors janvier (ajout seul de `journal_audit` au central et `REINDEX` des BRIN après la purge de janvier : faits dans le 071) |
| Conservation au central des tables miroir (« go 071 » du 2026-11-30, script central 071) | fait en local, NON commité : tables miroir gardées 10 ans civils (script central 135, 2026-12-13 ; 6 ans avant) au central seulement (même limite que le 070), catalogue `cloud_conservation_miroir` (chaque table classée : mère, fille, gardée sans limite, à vérifier), la fille part avec sa mère, exceptions « 10 ans à partir du solde » (crédit, avoir, chèque non remis, part organisme, facture, bordereau, réception), prêt, lots et boîtes épuisés ; purge par lots de 5 000 fiches, ancres, journal de sécurité `miroir_purge`, verrou fermé par défaut (`--purge-miroir`, `--purger-miroir [--simulation]`), service `PurgeConservation` (janvier) avec `REINDEX CONCURRENTLY` des BRIN des journaux, `--purger-lots` sous verrou consultatif, ajout seul de `journal_audit` au central, renvoi d'une ligne purgée ignoré et compté, 23 index `ix_conservation_*` ; passé sur `pharmacie_cloud_dev` (sauvegarde `pharmacie_cloud_dev-avant-071-*`, rien purgé, verrou fermé), tests SQL et C# ; mesuré sur base jetable (900 000 ventes, 2,88 M mouvements de stock, supprimée) : 2,77 M lignes purgées en ≈ 42 s, lot de ventes 0,24 à 0,66 s, simulation 22 à 27 s ; sans les index, un lot de lots épuisés passerait de < 0,6 s à ≈ 28 min (conception-synchronisation § 14.2 ter) ; **reste** : tables « À VÉRIFIER » du rapport 071, décision juridique sur les patients inactifs, volumes du serveur de production |
| Compléments de conservation au central (« ok recommandations 071 » du 2026-11-30, script central 073) | fait en local, NON commité : paiements sans vente purgés 10 ans civils (script central 135, 2026-12-13 ; 6 ans avant) par une passe propre (gardés : crédit non soldé, avoir non consommé, chèque non remis), remise de chèques après tous ses paiements, `remise_automatique` (fin réelle) et `rupture_grossiste` (fin ; en cours gardée) purgées 10 ans civils ; registre des psychotropes et `journal_registre_psychotrope` gardés par configuration (catalogue, filtres de renvoi retirés, borne 0) ; gardes de rejeu ajoutées à 070 et 071 ; tests SQL 070/071 remettent l'ancienne configuration dans leur transaction ; passé sur `pharmacie_cloud_dev` (sauvegarde `pharmacie_cloud_dev_avant_073_*`, rien purgé, verrou fermé), aucun index ; **reste** : durée légale du registre À VÉRIFIER (réactivation = règles du catalogue + `cloud_conservation_miroir_appliquer()`), avis juridique sur les patients inactifs, plus grand reçu « RC- » purgé non compté par `cloud_derniers_numeros` (072) si aucun reçu récent n'est présent |
| Trois corrections du 2026-11-30 (« go » du titulaire) : votes lisibles au central (script central 074 : objet en une phrase, « Demandé par » masqué pour toute expulsion, motif et faits), adresse au central jamais tronquée (script central 075), lot bloqué « bloqué » sur la page mobile | fait en local, NON commité : 074 et 075 passés sur `pharmacie_cloud_dev` (sauvegarde `C:\MesAtlassian\sauvegardes-bd\pharmacie_cloud_dev_avant_074_075_20261130.dump`), retours et rejeu essayés (aller, retour, aller : 0 écart) ; écran des votes 0 px à 1 536 × 890 en clair et en sombre ; reste à décider : formulaires « Voter » et « Répondre » en fenêtre pour donner toute la hauteur au tableau |
| N° de documents jamais réémis après la purge du central (2026-12-01, script central 086) | fait et commité : table `cloud_numero_emis` (dernier n° par officine et par série, jamais purgée), mise à jour à la réception, maximum avec les copies ; passé sur `pharmacie_cloud_dev` (sauvegarde avant) ; **à passer sur le central de production par le propriétaire** ; limite : n° déjà purgés avant le 086 non retrouvables (À VÉRIFIER) |
| Revue de code du 2026-11-30, constats restants (« go constats restants ») | fait en local, NON commité, aucun script : 13 questions codées sauf n° 38 ; non traités et partiels repris (voir regles-metier.md, section des correctifs du 2026-11-30). **Lot SQL revue fait en local, non commité (« go lot SQL revue », 2026-11-30)** : scripts 194 à 201 (n° 10, 17, 36, 37, 38, 71, 73, 74, 75, 106) passés sur `pharmacie_dev` et `pharmacie_test`, central 072 (n° 38) sur `pharmacie_cloud_dev`, scripts 154 et 180 protégés au rejeu (n° 76, 77), `01_schema.sql` et seed régénérés ; **à passer en production** : central 072 avant le 196 des officines ; **À VÉRIFIER** : 111b et 194 avec un vrai superutilisateur (simulé seulement), règle d'adresse du central (`reseau_officine.adresse` tenue par deux déclencheurs, 062 tronque à 300, 063 non : à trancher). **À VÉRIFIER** : droit du compte du service sur la clé privée du certificat HTTPS (n° 42) |
| Exécutables du serveur central renommés en Tracodex | plus tard, avec le premier central chez l'hébergeur |
| Clés de livraison (principale et secours) à générer par l'éditeur, clé publique à inscrire dans `CleLivraison` | titulaire |
| Cadrages à décider : autorité racine hors ligne (A ou D, Q1 à Q8), protection du code (Q4 fournisseur du certificat) | titulaire |
| Découpage des tables du central : **validé le 2026-11-29** (hachage sur officine_id, 32 parties, ~35 tables, avant la première officine en production) ; lots D0 à D6 à programmer | sur go du lot |
| Décisions du 2026-11-29 : droits du dossier `scripts` validés (SYSTEM et Administrateurs en contrôle total, aucun accès utilisateurs) ; choix des équipes RS4 (R-a à R-f) et pharmacies de garde (G-a à G-g) validés tels quels ; sujet de notification dédié aux gardes proposé (rappel aujourd'hui sur « synchronisation ») | fait / sur go |
| Lot 9 chiffrement (colonnes sensibles, lots au central) | sur « go chiffrement » ; volet sauvegardes fait le 2026-12-13 (script 251, central 138), voir en tête |
| 48 bases jetables à supprimer | sur accord |

**Travaux en parallèle (point du 2026-11-29, après-midi)** — numéros de scripts réservés pour éviter les collisions :

| Lot | État | Qui | Scripts |
|---|---|---|---|
| RS3b réseaux d'entraide (central) | fait, fusionné, non commité (49 passé sur `pharmacie_cloud_dev`, écrans 0 px) ; 8 décisions validées le 2026-11-29 | agent puis session principale | central 049 |
| GeoNames : centre de chaque commune (sans service externe) | fait, non commité (182 sur dev et test, 050 sur le central ; 53 positions approchées) | session principale | local 182, central 050 |
| RS3d référentiels proposés par le central (géographiques d'abord) | fait, fusionné, non commité (183 sur dev et test, 051 sur le central, écran 0 px) ; 6 décisions validées le 2026-11-29 | agent puis session principale | local 183, central 051 |
| Écrans de l'éditeur : noms refusés des réseaux d'entraide, publication de la référence | fait, fusionné, non commité (052 sur le central, écrans 0 px) ; 5 décisions validées le 2026-11-29 | agent puis session principale | central 052 |
| Mode `-AvecTests` de `00_creer_base_centrale.ps1` (tests SQL au texte attendu) | fait, fusionné, non commité (50 tests sur base neuve ; 040 valable sur base neuve seulement) | agent puis session principale | aucun |
| « Deux serveurs » (outillage de développement) | écarté par le titulaire le 2026-11-29 (« pas les 2 serveurs ») | — | aucun |
| Trois écarts décidés le 2026-11-29 : statut `autre_action` des codes du central ; jetons révoqués à la déconnexion en base (durables, partagés avec le 2e serveur) ; droits propres de la clé de l'offre pour le compte virtuel du service | fait en local, non commité (tests Application, Architecture, Cloud, Cloud.Web) ; **restent à faire : passer 065 sur `pharmacie_cloud_dev`, 186 sur `pharmacie_dev` et `pharmacie_test` (non faits : bases réelles hors périmètre de l'agent), régénérer `01_schema.sql` par `pg_dump` (édité à la main), essayer `--autoriser-cle-serveur` sur une vraie clé de machine et sur TPM** | agent | central 065, local 186 |
| RS3c votes, plaintes, sanctions | fait, fusionné, non commité (053 sur le central ; écrans 0 px, vus à vide faute de réseau d'entraide de démo ; en-tête du tableau des plaintes affiché sans ligne) ; 9 décisions validées le 2026-11-29 ; signalements effectifs seulement avec RS4 | agent puis session principale | central 053 |
| RS4 recherche dans les réseaux, orientation des patients | conditions R1 à R6 (avis CNOP…) avant de commencer | — | — |
| RSG pharmacies de garde | bloqué : questions Q11 à Q15 | — | — |
| Essais réels (paquet, bascule PC de secours, lecteur, heure Windows), signal « dispo » d'une vraie réception, nettoyage des bases jetables | attendent le titulaire (présence ou accord) | — | — |

**Tests instables (enquête du 2026-11-29, aucune modification)** : `JournalFichierTests`, `DepartOfficineTests`, `TicketRouleauTests` jamais reproduits en 10 suites sous charge ; piste `PolicesPdfForceesTests` écartée (collection non parallèle, exécutée seule). **Cause prouvée d'une autre instabilité** : `RegistreChaineTests` et `IntegriteJournauxTests` échouent par interblocage PostgreSQL (40P01) quand deux suites Architecture écrivent en même temps dans `pharmacie_test` (agents et session principale en parallèle) ; correction possible sur « go » (base jetable ou verrou `pg_advisory_lock`). 48 bases jetables `pharmacie_cloud_jetable_…` restées dans PostgreSQL : suppression sur accord. **Délais `Pharma.Infrastructure.Sql.Tests` (enquête et correction du 2026-11-30, cause prouvée)** : ces tests n'utilisent pas `pharmacie_test` mais une copie jetable par classe (`CREATE DATABASE … TEMPLATE` du modèle) ; les classes parallèles lançaient environ 25 copies simultanées (constaté dans `pg_stat_activity` : attentes `WALInsert`/`WALWrite`, plus de 20 s chacune), le serveur saturé faisait expirer l'ouverture de connexion d'administration (5 s, `HarnaisSqlTests`), la commande de copie (30 s par défaut, `RapportRepriseSqlTests`) et l'ouverture du relevé du 2e serveur (3 s voulus par le code, `ReleveServeursSqlTests.Releve_local…` renvoie alors « inconnu », d'où l'échec). Défaut des tests, pas du code de production. Correction : une seule création ou suppression de base jetable à la fois (`BaseModeleSql.CreationsSuppressions`). Preuve : 3 suites d'affilée à 114/114 (avant : 109/114 sur le même poste) ; durée de la suite ≈ 3 min 45 au lieu de ≈ 1 min 30. Le délai d'environ 7 min vu auparavant n'a pas été reproduit (À VÉRIFIER : probablement sous la charge d'une autre suite en même temps).

Au plus deux agents en parallèle en plus de la session principale (fichiers communs à fusionner : actions et messages du central,
documentation, solutions). Chaque lot d'agent est relu, fusionné, passé sur les bases et commité par la session principale.

**Point du 2026-11-29 — ventes en attente en temps réel entre postes (« go temps réel » du titulaire)**. Commit précédent : `c301cd5`
(écran de vente lisible, ventes en attente communes à tous les postes, script 176), à pousser par l'utilisateur. Étude et décisions
(Q1 à Q8) : `docs/taches/2026-11-29-temps-reel-attentes/etude.md`. RAF mis à jour à la fin de chaque lot.
- [x] **L3 Vente en cours** (fait, commité le 2026-11-29) : script 177 `reprise_depuis` (passé deux fois sur `pharmacie_dev` et `pharmacie_test`,
  sauvegardes `*-avant-177-20261129-084752.dump`, tests 177 au vert, init à jour) ; vente reprise grisée en bas de la liste
  « ⏵ En cours sur <poste> depuis hh:mm », sans Reprendre ni × ; hors du compteur ; « Libérer » (titulaire ; refusé si le poste a donné
  signe de vie depuis moins de 2 min ou a son flux ouvert ; journalisé « Vente en attente libérée »). Liste « En attente » bornée à la
  fenêtre et défilante (défaut constaté : au-delà d'environ 8 ventes, les dernières sortaient de l'écran).
- [x] **L1 Serveur** (fait, commité le 2026-11-29) : flux `GET api/caisse/evenements` (signaux sans donnée : attentes, dispo, compteurs), guetteur
  toutes les 30 s (seulement s'il y a un abonné), signal à la réception de livraison, fermeture à l'expiration du jeton et toutes les
  10 min, jamais relayé en veille. Écart avec l'étude : pas de signal à chaque encaissement (le guetteur couvre ses compteurs).
- [x] **L2 Poste** (fait, commité le 2026-11-29) : `EcouteCaisse` (ouverte dès qu'un employé du comptoir est connecté, rouverte au changement
  d'employé et après une bascule), hors délai de 30 s et hors barre de chargement, reprises 1-2-5-10-30 s ; relectures de secours
  60 s (liste) et 2 min (barre) quand le flux marche.
- [ ] **L4 Essai à 2 postes et docs** : docs faites (règles métier, fonctionnalités, base de données, mise en production, navigation).
  Essai du 2026-11-29 (API d'essai 5083 sur `pharmacie_test`, « post aissa test » et « CAISSE 2 ») : reprise vue grisée sur l'autre
  poste en ≈ 1 s, compteur 10 → 9 ; sortie de la Caisse : vente revenue libre en ≈ 0,5 s (heure d'origine gardée) ; « Libérer » refusé
  1 min après l'arrêt brutal de CAISSE 2 (message clair), accepté après 2 min, inscrit au journal ; API arrêtée puis relancée : flux
  rouvert seul, signal de nouveau en ≈ 1 s ; réservation de 15 min expirée (CAISSE 2 fermée sans rendre la vente) : vente revenue
  libre sur l'autre poste en ≈ 2 s après l'expiration (30 s au plus par le guetteur) ; captures clair et sombre (contraste ≈ 9:1). Tests au dernier passage : application 2 259, architecture 767, SQL 88. Reste :
  signal « dispo » d'une vraie réception (non essayé : il créerait du stock
  dans `pharmacie_test`).
- En attente du titulaire : essai du plantage du poste après chargement d'une ordonnance (build d'isolement de `c301cd5`).

**Point du 2026-11-28 (fin de nuit)** — **revue de code du 2026-11-28 entièrement traitée** : 15 constats importants (`fac1411`), 26 constats secondaires (`b3d158c`, `5c433b1`, `6a5614b`, `2f64054` ; constat 26 : erreurs métier en `ErreurDto` gardées, écart accepté par le titulaire). Aussi : port de développement 5081 et création du compte super admin à la MEP (`db9e0ac`), récupération du super admin d'essai (`43ececd`), pack H renommé « Comptoir assisté » et packs toujours affichés avec leur nom (`2f64054`). **Commits à pousser par l'utilisateur** : `43ececd`, `db9e0ac`, `2f64054`. Tests au dernier passage : domaine 736, application 2 241, architecture 750, central 163, écrans du central 54, SQL 83. Script 175 passé sur `pharmacie_dev` et `pharmacie_test`. Détail de chaque correctif et décision : regles-metier.md (2026-11-28).
- **Décisions du titulaire du 2026-11-28** : « 3 * » devant une boîte identifiée : message ; alertes « codes faux répétés » toujours envoyées ; ancien code d'offre version 1 ignoré derrière un code version 2 ; certificat de synchronisation renouvelé sans le pack G ; Administration seulement déconnectée après 15 minutes ; menus repliés par employé ; jetons sans poste limités à la page mobile ; port de l'API en développement 5081.
- **Essais réels faits** : horloge reculée (par une date plancher en avance : 94 s d'arrêt comptées) ; paquet d'essai fabriqué, poste autorisé, connexion, caisse ouverte ; livraison fabriquée dans un dossier provisoire (échec provoqué : précédente intacte) ; jetons sans poste refusés hors page mobile ; compte super admin d'essai (connexion acceptée quand l'API lit son fichier).
- **Non essayé en réel** : `autoriser-lecture-copie-ged.ps1` ; bascule sur un PC de secours (SQL paramétré compris) ; `installer.ps1`, `demarrer.cmd` et `autoriser_poste.cmd` du paquet, et une vente sur le paquet ; caisse au clavier avec un vrai lecteur ; écran de connexion pendant un redémarrage de la base ; changement réel de l'heure de Windows, API en marche ; déconnexion après 15 minutes et menus au changement d'employé, à l'écran ; dernières lignes du journal écrites à l'arrêt d'un serveur ; journaux `C:\Logs` en compte Windows standard.
- **À nettoyer sur accord** : bases `pharmacie_jetable_p2_20261127` et `pharmacie_jetable_paquet_20261128`, clé de poste d'essai `PharmaOfficine-Poste-2c650f782037` (TPM), livraison et paquet d'essai du dossier temporaire, dossiers `C:\Logs\essai-p2` et `C:\Logs\PharmaOfficine\Api`.

Point d'avancement du 2026-11-26 (soir) : lot 2 (scripts 168 à 171 : réception abandonnée, contenances, prêts, TVA réglable), miroir du central et essai bascule à deux postes **commités** (`dc82c32`) ; **32 commits à pousser** par l'utilisateur (`origin/develop..develop`). Aucune instance de l'assistant ne tourne (montage d'essai arrêté, aucun port d'essai ouvert). Scripts 168 à 171 passés sur `pharmacie_dev` et `pharmacie_test`, sauvegardes avant dans `C:\MesAtlassian\sauvegardes-bd`. **Bases à supprimer par l'utilisateur** : `pharmacie_cmp170`, `pharmacie_jetable_renommage_202611260005`, `pharmacie_essai_v28`. Détail : [a-faire.md](a-faire.md), [fonctionnalites.md](fonctionnalites.md) (inventaire complet), [second-serveur-local.md](second-serveur-local.md) (essais réels de la bascule, § 15 à 18), [diagrammes-sequence.md](diagrammes-sequence.md). À mettre à jour à chaque point d'avancement.

**Réseau de stock entre officines (discussion du titulaire du 2026-11-28, aucun code : en attente du go)** — besoin et plan dans
`docs/taches/2026-11-28-reseau-stock/` (`besoin.md`, `plan.md`), rattachés au lot 12 de [analyse-ecarts.md](analyse-ecarts.md).
- **Décidé** : service **uniquement par le serveur central**, même dans un groupe (pas de VPN entre officines ; VPN réservé à l'accès à
  distance) ; le poste passe toujours par son API locale ; format d'échange neutre ; formule réduite du central (visibilité du stock seule) ;
  trois cercles volontaires : groupe du titulaire, groupe d'entraide entre indépendants, réseaux par défaut (national, région, wilaya, daïra, commune ; disponible oui/non seulement).
- **Fonctions prévues** : stock du groupe, orientation des patients, bourse aux produits proches de la péremption, dépannage urgent,
  journal des consultations, limite de recherches, réciprocité.
- **Lots** : RS1 socle → RS2 groupe du titulaire → RS3 formule réduite, puis RS4 zone → RS5 groupes d'entraide → RS6 bourse et dépannage
  → RS7 application patient ; RSG pharmacies de garde après RS1 (en parallèle de RS2, avant RS7).
- **Questions au titulaire (sans réponse)** :
  - Q1 : niveau de détail par défaut dans le groupe du titulaire : quantité exacte, fourchette ou disponible oui/non ?
  - Q2 : exclusion des psychotropes du partage : définitive ou réglable ?
  - Q3 : zone géographique : wilaya seule (référentiel existant), commune (référentiel à créer) ou rayon en km (coordonnées à saisir) ?
  - Q4 : nombre maximum de recherches par officine et par jour ?
  - Q5 : durée de vie d'une demande de dépannage ?
  - Q6 : bourse aux produits proches de la péremption : prix libre, plafonné au prix public, ou échange seulement ?
  - Q7 : formule réduite : nouvelle option d'abonnement ou option existante ?
  - **Réponses du 2026-11-29** (détail et propositions « P » dans `besoin.md` § 7) : Q1 oui/non pour la quantité souhaitée, jamais la
    quantité, contrôle anti-espionnage réglable (P1.1 à P1.5 à valider) ; Q2 réglable ; Q3 rayon, commune, wilaya avec repli ;
    Q4 coupure + message + notification aux deux titulaires (seuils P4 à valider) ; Q5 proposition P5 à valider ; Q6 au choix du
    titulaire qui propose ; Q7 reformulée (a, b ou c), sans réponse.
  - **Décisions du 2026-11-29 (soir)** : Q7 = b (pack G) ; P1, P4, P5 validées ; groupe du titulaire sans restriction par défaut
    (restrictions ajoutées par son titulaire) ; réseaux d'entraide multiples, entrée à l'unanimité ; expulsion par vote à la majorité,
    exclu notifié par le central (E1 à E9 validés « E ok ») ; réseaux d'entraide **pour l'entraide seulement** (charte acceptée à la
    création et à l'entrée, usages contraires cités et signalables ; texte proposé `charte-entraide.md`, à valider) ; réseau d'entraide ouvert à
    toutes les wilayas ; types de réseaux proposés (groupe d'officines, national, région, wilaya, daïra, commune, personnalisé : questions
    sur les régions et les référentiels daïras/communes dans `besoin.md`) ; nom retenu « réseau d'entraide », nommé par ses membres,
    public ou privé (propositions N1 à N4 à valider) ; réseaux par défaut (national, région, wilaya, daïra, commune) visibles et proposés
    à tous, entrée après signature de la charte ; sanction dans ces réseaux : suspension automatique, puis décision de l'éditeur en cas de récidive (« a + c ») ; N1 à N4 validés ; adhésion aux réseaux par défaut facultative ; rappel à l'ordre avant toute exclusion,
    plaintes vérifiées dans les journaux du central (confirmées ou infirmées, abus du plaignant comme du mis en cause : V1 à V5 à valider) ; localisation obligatoire pour entrer dans un réseau (wilaya au moins, fait).
  - [x] **RS1 socle fait le 2026-11-29, commité en `264bbc0`** (à pousser par l'utilisateur, avec `c301cd5` et `615588b`) : script 178 (localisation de la pharmacie, `reseau_adhesion` montante clé
    `cercle`, droit `reseau.regler`) passé sur dev et test (sauvegardes `*-avant-178-*`), init et seed à jour ; central : `002` régénéré,
    `036` et `045` (résumé `reseau_disponibilite`, aucun droit direct, recalcul par déclencheurs) passés sur `pharmacie_cloud_dev`
    (sauvegarde `pharmacie_cloud_dev-avant-045-*`, 332 lignes calculées) ; écran Administration › Réseau d'officines (pack G), mesuré
    0 px en 1 366 × 768 et 1 536 × 890, clair et sombre ; enregistrement et refus essayés sur le poste (état de `pharmacie_test` remis).
    Tests : application 2 274, SQL 90, architecture 767, central 163. Constat : la 1re version du 178 inscrivait les 3 lignes de départ
    avec la clé `id` (corrigé : clé `cercle`) ; sur dev et test, ces 3 lignes déjà en file gardent une clé vide, sans effet au central
    (clé à une colonne lue dans les données). **RS2 fait et commité le 2026-11-29** : script 179 (droit `reseau.consulter`) passé sur dev et test ; central `046` (résumés `reseau_cercle` et `reseau_officine`, journal `reseau_consultation`, recherche dans le groupe et consultations) passé sur `pharmacie_cloud_dev` (sauvegarde `pharmacie_cloud_dev-avant-046-*`), tests SQL au vert ; routes de l'API centrale `/api/v1/reseau/groupe` et `/consultations` ; écran Stock › Réseau d'officines (0 px, clair et sombre). **Non essayé avec un vrai central** (aucun central relié à `pharmacie_test`) : à faire avec l'essai à deux serveurs ou le central de développement. **Référentiel fait et commité le 2026-11-29 (6388c22)** : script 180 (régions et rattachement des 69 wilayas, 548 daïras, 1 541 communes avec leur source) passé sur dev et test, miroir central 002 sur `pharmacie_cloud_dev`, init à jour et comparée à la suite, daïra et commune en autocomplétion (0 px à 1 366 × 768 et 1 536 × 890, clair et sombre). Reste : daïra d'El Aricha et El Gor à confirmer. **RS3a fait le 2026-11-29 (gestion des réseaux au central, « ok central »)** : script central 047 (référentiel géographique de référence, charte version 1 signée officine par officine, réseaux par défaut national, région, wilaya, daïra, commune, adhésion niveau par niveau) passé sur `pharmacie_cloud_dev` ; écrans du titulaire Réseaux et Charte (0 px, clair et sombre). **Coordonnées GPS retirées et adresse complète faites le 2026-11-29 (non commité)** : script local 181 (colonnes supprimées, aucune coordonnée saisie constatée) passé sur dev et test, init à jour et comparée ; central 048 (et 046, 047, 002 sans coordonnées) passé sur `pharmacie_cloud_dev` ; écran Réseau d'officines : adresse complète (rue, numéro, quartier = adresse des factures), 0 px clair et sombre. Suite : position déduite du centre de la commune (GeoNames, accordé), puis RS3b (en cours en parallèle) (réseaux d'entraide), RS3c (votes, plaintes, sanctions), RS3d (référentiels proposés par le central). Ensuite : « go deux serveurs ».
  - [x] **RS4 codé le 2026-11-29, DÉSACTIVÉ (décision du titulaire : « coder maintenant, mais désactivé » jusqu'à la levée de R1 à R5)** : script central 062 (interrupteur « RS4 activé » faux par défaut, changé par l'éditeur depuis « Recherche réseaux » avec un code ; recherche oui/non dans les réseaux par défaut et d'entraide, limites par défaut 50 par jour / 10 par minute / 3 quantités par produit, journal en une instruction, détection des abus groupe compris, adresse de l'officine), API centrale `POST /api/v1/reseau/zone` et `GET /api/v1/reseau/zone/etat`, API locale `GET /api/reseau/zone` et `/zone/etat`, poste : rubrique « Dans mes réseaux », bon d'orientation imprimable et lien « Disponible ailleurs » au comptoir (cachés tant que l'interrupteur est faux). Aucun script local (186 non utilisé). **À faire pour l'activer** : lever R1 à R5, puis l'éditeur active l'interrupteur. **Non vérifié** : rendu à l'écran (captures clair et sombre, 0 px), impression réelle du bon, essai avec un vrai central et deux officines. Décisions du 2026-11-29 (« RS4 : ok recommandations ») appliquées : message d'information gardé dans le groupe, notification des titulaires en cas de dépassement, limites réglables par l'éditeur à l'écran, adresse complète visible des membres d'un réseau, case « conditions R1 à R5 levées » vérifiée en base pour activer.
  - Q8 : application patient : application mobile (Android, iOS), page web, ou les deux ?
  - Q9 : application patient : réservation incluse ? envoi de la photo d'ordonnance inclus ?
  - Q10 : application patient : gratuite pour le patient ? payante pour l'officine (option) ?
  - Q11 : **répondu le 2026-11-29** : deux sources à la fois : un responsable de zone saisit le tableau (titulaire désigné par l'éditeur, ou l'éditeur) et import d'une liste officielle contrôlée par l'éditeur ; chaque officine confirme ses gardes.
  - Q12 : **répondu le 2026-11-29** : types nuit, week-end (affiché « vendredi » depuis le 2026-12-13), jours fériés ; zone à la commune et à la wilaya.
  - Q13 : **répondu le 2026-11-29** : rappel la veille, sur le poste et par e-mail (alerte, `Expires` à 60 jours) ; pas de SMS (aucun fournisseur).
  - Q14 : **répondu le 2026-11-29** : ouvert à toutes les officines inscrites au central, même sans partage de stock.
  - Q15 : pharmacies de garde : quel organisme fixe aujourd'hui les gardes, sous quelle forme il les publie (affiche, PDF, tableau,
    site), et peut-on obtenir le fichier ? **Sans réponse** : le format CSV de l'import (pharmacie, commune, zone, type, debut, fin) est une proposition.
  - Q16 : application patient : délai d'expiration d'une réservation non retirée ?
  - Q17 : application patient : durée de conservation de la photo d'ordonnance envoyée ?
- **Pharmacies de garde (lot RSG, ajouté le 2026-11-28)** : horaires d'ouverture de chaque officine ; tableau de garde par zone (nuit,
  vendredi, fériés, heures de début et de fin) ; nom, adresse, téléphone, localisation, heures de garde et, si adhésion, disponibilité
  oui/non d'un produit ; écran du poste et lien depuis le comptoir ; affiche de vitrine imprimable ; rappel avant la garde ; journal des
  modifications ; informations publiques (sans compte), reprises par l'application patient. Faisable juste après RS1, avant RS7.
  **Fait en local le 2026-11-29 (non commité, à fusionner)** : scripts centraux 063 (tableau, responsables de zone, confirmation, lecture du poste) et 064 (import d'une liste officielle
  contrôlée par l'éditeur), avec retours arrière et tests SQL ; écrans du central (responsable de zone et éditeur : tableau, listes, responsables ; titulaire : gardes et confirmation) ; sur le
  poste : lecture au central gardée en mémoire, pharmacie de garde du jour sur le ticket de caisse (imprimé et PDF) et sur l'afficheur client, Patients › Pharmacies de garde, rappel de la veille
  (e-mail, pastille de la barre d'état). Aucun script local (187 non utilisé). **Restent / non vérifié** : essai avec un vrai central et un vrai fichier officiel ; ticket imprimé, afficheur et 0 px à
  mesurer sur le poste ; affiche de vitrine imprimable, horaires d'ouverture, disponibilité d'un produit, journal des modifications, informations publiques sans compte : non faits.
  **Questions non tranchées** : (1) une garde non confirmée est-elle affichée aux patients (aujourd'hui oui) ? (2) droit du titulaire pour confirmer (aujourd'hui « Réseaux d'officines ») ? (3) format
  réel des listes officielles (Q15) ; (4) une officine peut-elle contester une garde (aujourd'hui : confirmer ou ne rien faire) ? (5) durée maximale d'une garde (aujourd'hui 7 jours, borne de bon sens) ?
  (6) jours fériés : liste officielle des dates ou saisie libre (aujourd'hui saisie libre) ?
- **Application patient (lot RS7, ajoutée le 2026-11-28)** : le patient cherche un médicament et voit les officines proches qui l'ont
  (oui/non, jamais de quantité), adresse, téléphone, distance, horaires, garde ; option réservation traitée sur le poste ; option envoi
  de l'ordonnance ; reliée au central seulement ; psychotropes exclus par défaut ; officines volontaires (cercle « patients »).
  Condition R6 : publication sur les magasins d'applications et hébergement des données de santé (loi 18-07).
- **Conditions à lever (avant RS4 à RS6)** : R1 avis du CNOP (orientation des patients, partage de disponibilités) ; R2 cadre légal de
  la cession de médicaments entre officines (permise, prix, facture, psychotropes) ; R3 partage entre indépendants et droit de la
  concurrence ; R4 hébergeur réel du central (agrément ARPCE, aussi requis pour RS1 à RS3) ; R5 modèle commercial.
- **Démarrage** : réponses à Q1, Q2, Q3, puis « go RS1 ».

**Protection du code contre la lecture et la copie (demande du titulaire du 2026-11-27, aucun code : en attente du go)** — objectif
réaliste : rendre la copie ou la compréhension du logiciel plus coûteuse que sa réécriture, et pouvoir agir en justice ; aucune protection
n'est absolue contre un administrateur du serveur de l'officine.
- **Constat (paquet `scripts/creer_paquet_essai.ps1`)** : nos `.dll` .NET se décompilent presque en code source (risque élevé) ; les `.pdb`
  sont livrés (inutiles en officine, ils aident la décompilation) ; les scripts SQL 001 à 174 sont livrés **avec leurs commentaires** (schéma,
  fonctions et règles en clair) ; la base installée reste lisible par qui a accès à PostgreSQL sur le serveur (on ne peut pas cacher une
  fonction SQL au propriétaire de la base) ; écrans (CSS, images) lisibles (faible) ; le serveur central n'est pas livré (aucun risque).
  Déjà protégé : aucun secret dans le programme (seulement les clés publiques de l'éditeur), clés des serveurs et des postes dans le TPM.
- **Signature des `.exe`** : ne protège pas de la lecture ; prouve l'éditeur et détecte un fichier modifié. Il faut un certificat de
  signature de code (OV en général ; EV plus cher, avantage SmartScreen à vérifier), clé privée sur support matériel (clé USB sécurisée ou
  coffre en ligne de l'autorité, obligatoire depuis 2023), `signtool.exe` (gratuit, SDK Windows) avec horodatage. À signer : nos `.exe`,
  nos `.dll`, les `.ps1` de MEP. **Prix et accès depuis l'Algérie à vérifier** auprès des fournisseurs (titulaire). Aucune version payante
  de Visual Studio n'est nécessaire pour produire le paquet (`dotnet publish`, SDK .NET gratuit ; licence Community à vérifier selon la taille
  de la société).
- **Lot P1 FAIT (2026-11-27)** : `scripts/mep/creer_livraison.ps1` + `nettoyer_livraison.ps1` (copie livrée sans `.pdb`, sans configuration de développement, scripts SQL sans commentaires ; base identique prouvée par test) ; manuel de MEP et mise en production passés à ce script. Proposition initiale : ne livrer que le nécessaire : plus de `.pdb` ; scripts SQL du paquet sans commentaires
  (copie nettoyée, le dépôt garde les versions commentées) ; vérifier qu'aucune documentation ni fichier de développement n'est livré.
- **Lot P2 (le gros du gain contre la lecture)** : obfuscation de nos `.dll` ; exclusions nécessaires (échanges JSON avec le poste et le
  central, lecture des colonnes SQL, paramètres des composants des écrans) ; outil à choisir (gratuit ou payant ; compatibilité .NET 10,
  maintenance et prix **non vérifiés**) ; validation : tous les tests sur le paquet obfusqué puis essai réel complet.
- **Lot P3 (avec le certificat)** : signature des `.exe`, `.dll` et `.ps1` dans la fabrication du paquet, et contrôle au démarrage de l'API
  (refus de démarrer si un de ses fichiers n'est pas signé par l'éditeur) ; option : règle Windows « seulement les programmes signés par
  l'éditeur » (WDAC) sur les serveurs.
- **Lot P4, étude FAITE (2026-11-27, protection-du-code.md § 6.1)** : compilation de l'API en code machine (NativeAOT) ; les règles
  (Domain, Application, Infrastructure) ne sont livrées qu'avec l'API, donc toutes protégées ; essai de publication native : 69 appels
  JSON à corriger dans 35 fichiers, aucune réflexion libre, arrêt faute d'outils C++ sur ce PC ; bibliothèques non garanties par leur
  éditeur : **MigraDoc (tous les PDF)** et **ODBC (reprise)** ; impossible pour le poste (WPF + WebView2). **Suite sur go** : P4-0,
  essai de faisabilité (installer les outils C++, publier en natif, essayer PDF, connexion, e-mail, reprise).
- **Volet juridique (titulaire, hors code)** : dépôt du logiciel pour dater la création (droit d'auteur ; organisme et démarche **à
  confirmer avec un juriste**) ; contrat de licence signé par chaque officine (interdiction de copier, décompiler, céder) ; historique git et
  codes d'activation signés comme preuves d'antériorité et d'usage.
- **Étude P2 faite (2026-11-27)** : [protection-du-code.md](protection-du-code.md) : éléments à ne pas renommer dans notre code (composants
  d'écran, JSON échangé ou enregistré, configuration), comparaison sourcée des outils (ConfuserEx à écarter : pas de .NET 10 ; Obfuscar
  gratuit mais faible ; **.NET Reactor recommandé** : .NET 10 et Blazor annoncés, 199 USD perpétuel ; Dotfuscator Pro et Babel sur devis),
  essai prévu sur une copie du paquet (Blazor Hybrid obfusqué non confirmé par les éditeurs), NativeAOT possible pour l'API seulement.
- **Scripts PowerShell et SQL dans le livrable (remarque du titulaire du 2026-11-27)** : les `.sql` sont livrés sans commentaires (P1) mais
  leur logique reste lisible ; le manuel fait copier tout le dossier `scripts\` du dépôt, dont des scripts inutiles en officine (`dev\`,
  `initialiser_base_locale.ps1`, `creer_paquet_essai.ps1`). **Lot P1 bis FAIT (2026-11-27, « go P1 bis », non commité)** :
  `creer_livraison.ps1` fabrique un `scripts\` de livraison de 17 scripts au lot P1 bis (20 depuis le lot S2, liste `$scriptsLivres`) (certificat HTTPS, sauvegarde, restauration, PC de secours,
  `mep\` de l'officine, `second-serveur\` ; pas `00_creer_base_centrale.ps1`), commentaires retirés par l'analyseur PowerShell (`#Requires`
  et aide de tête gardés, refus si les instructions changent) ; manuels passés au `scripts` de la livraison ; essai réel sous Windows
  PowerShell 5.1 et tests `ScriptsLivraisonTests` ; détail et limites : protection-du-code.md § 8. Reste : signature des scripts (P3). **Zip/hash/chiffrement des scripts** : voir protection-du-code.md § 6 bis (hash = intégrité, pas secret ; chiffrement utile
  seulement après P2 ; PostgreSQL exige du SQL en clair ; signature du paquet = meilleur gain).
- **Protection du code, point du 2026-11-29** : **S2 FAIT** (manifeste de livraison signé par une clé dédiée, refus de démarrer de l'API et des scripts livrés si un fichier
  est modifié, sortie de secours = nouveau manifeste signé ; protection-du-code.md § 10.4) ; **S3 préparé** (chaîne Authenticode essayée avec un certificat de test ;
  reste l'achat du certificat, `AllSigned` documenté) ; **P4 abandonné** (« API autonome seulement : pas de compilation native, l'obfuscation suffit » : API et poste
  livrés autonomes et obfusqués, outils C++ inutiles). **Reste pour le titulaire** : générer la paire de clés de livraison (`Pharma.Editeur generer-cle`) et écrire la
  clé publique dans `CleLivraison` ; décider des retraits proposés (§ 10.6) ; choisir le certificat (Q4). Scripts livrés : **20** (constaté le 2026-11-29).
- **Licence .NET Reactor** (contrat lu le 2026-11-27) : nombre de logiciels illimité, sans redevance ; 199 USD = 1 développeur nommé, 2 machines ; 349 USD = toute la société (une entité juridique).
- **Essai P2 EN COURS (2026-11-27, « go P2 », .NET Reactor 7.7.2.0, licence achetée et activée par le titulaire le 2026-11-27 ;
  outil dans `%LOCALAPPDATA%\Programs\dotNET_Reactor`, fichiers de licence dans `C:\MesAtlassian\NetReactor`, hors dépôt)** :
  7 assemblys obfusqués en version complète. **Correctif JSON fait (non commité)** : 17 enregistrements non publics marqués
  `[Obfuscation(Exclude = true, ApplyToMembers = true)]`, test `ObjetsJsonObfuscationTests` (protection-du-code.md § 9.7). Après
  correctif : autorisation de poste réussie, 115 routes GET identiques au témoin, aucun écart de temps à chaud, poste obfusqué
  connecté et 57 écrans balayés sans erreur (§ 9.8). **Reste** : vente, retour, PDF, code d'activation, JSON déjà enregistrés,
  synchronisation, super admin. **Vente, ticket PDF et retour faits sur le poste obfusqué (2026-11-28).** **Intégration FAITE
  (2026-11-28, « go intégration P2 », non commité)** : `creer_livraison.ps1` obfusque les sept assemblys (`-licensed`, refus si
  l'outil manque ou n'est pas activé, correspondances dans `<Sortie>-correspondances`, `-SansObfuscation` pour un essai interne).
  **Paquet d'essai obfusqué (2026-11-28, « go paquet d'essai », non commité)** : script commun `obfusquer_livraison.ps1`, appelé
  par `creer_livraison.ps1` et `creer_paquet_essai.ps1` ; fabrication réelle faite, paquet non installé.
  **Preuve de poste, étude faite (2026-11-28, aucun code)** : la preuve n'est exigée que d'un client qui s'annonce comme poste
  (en-tête `X-Pharma-Poste`) ; un client « sans poste » (ni en-tête ni preuve : page mobile, pilotage mobile, outils) se connecte
  avec n'importe quel compte et lit les routes de ses droits : c'est le comportement écrit dans le code et dans regles-metier.md,
  mais « un PC non autorisé ne se connecte pas » ne vaut donc que pour le logiciel du poste. **Décision attendue** : laisser, ou
  limiter les jetons sans poste à une liste fermée de routes (page mobile). **Journaux du logiciel entier dans `C:\Logs` : FAIT (2026-11-28, « go journaux », non commité)** : `C:\Logs\PharmaOfficine\Api`,
  `Central`, `Poste\<nom du PC>`, repli sur l'ancien emplacement, décisions de bascule et copie de la GED non déplacées, script
  `creer_dossier_journaux.ps1` (droits : `Poste` en modification pour les utilisateurs du PC, et non en écriture seule comme proposé,
  pour que l'essai d'écriture du poste réussisse) ; essai réel de l'API fait ; **à essayer** : poste en compte Windows standard, droits
  réglés par le script. **Revue de code du 2026-11-27 (effort maximal) : 15 constats importants, aucun corrigé** : liste rendue au
  titulaire en séance, correctifs sur go (port 5080 dans `appsettings.json`, caisse au clavier, scripts livrés `pg_hba.conf` et
  bascule, contrôle des remises depuis le script 173, alertes de sécurité sans pack A, grâce et dates de l'offre, gardes de dossier
  des scripts de fabrication, paquet d'essai et poste non autorisé). **À nettoyer en fin d'essai** : base `pharmacie_jetable_p2_20261127`, API d'essai sur 5083 et 5084,
  poste d'essai, dossier temporaire de l'essai. Fichiers obfusqués par la version d'essai : inutilisables après 14 jours.
- **Décisions attendues** : accord pour l'essai de .NET Reactor (version d'essai puis achat éventuel) ou autre outil ;
  « go signature » quand le certificat sera disponible ; démarche juridique.

**Point du 2026-11-27 (commité `6665f80` et `f5187e8` ; 40 commits à pousser par l'utilisateur)** — **Fait** :
- **Ergonomie du poste** (revue du 2026-11-27, P1 + P2 + P3, 31 propositions) : caisse au clavier, raisons des boutons grisés, menus sans
  défilement, **rubriques repliables avec chevron à tout niveau**, bouton retour nommé, aide « ? », puces de période, tableaux compacts,
  « Nouveau patient », « Pas en stock » et filtre « En stock », écran **« Gestion du stock »** ; détail : [ergonomie-2026-11-27.md](ergonomie-2026-11-27.md).
  Mesures : 111 écrans sur 112 sans débordement (Postes autorisés 21 px à 1 366, à remesurer).
- **Script 173** (une remise de 0 DA ne compte plus au contrôle interne) et **script 174** (postes : **preuve toujours exigée**, un PC non
  autorisé ne se connecte pas, n'entre pas dans le maximum ; un poste en attente de son code y entre) : passés sur dev et test après
  sauvegarde, init régénérée ; suite complète 001 à 174 rejouée sur dev et test (données intactes).
- **Revue de code de la branche** : quota de postes, **aucun blocage sans central ni sans pack G** (démarrage, encaissement, réglages
  imposés, alertes, bandeau), code d'offre transmis par le central sans G, rappels notés seulement s'ils sont en file, prêt soldé, journal de
  l'offre reçue du central, Mon offre robuste, plus d'`async void` ni de `.Result` ; super admin accessible depuis un PC non autorisé.
- **Rappels de fin d'offre** à 90, 60, 30, 15, 7 et 1 jour(s), puis début de la grâce ; documents : manuel de MEP, scripts de MEP,
  signature des codes, bascule de base dev/test (poste-de-developpement.md), promotion des serveurs, clé de l'éditeur (clés réelles
  intégrées le 2026-11-26).
Tests au dernier passage : architecture 668, application 2210, SQL 80.
**Fait aussi** : accès du **titulaire depuis un PC non autorisé** (Administration seulement, 9 écrans, contrôle par le serveur, jeton marqué) ;
**point 5 « renforcer »** : horloge (date plancher = journal fiscal + fichier du serveur) et **liaison matérielle** (clé TPM de chaque serveur,
`--creer-cle-serveur` / `--empreinte-serveur`, codes d'activation v2 avec `--serveur`) ; voir offre-et-options.md, « Liaison renforcée de
l'offre ». Tests : application 2224, architecture 680, SQL 80, central 162 + 54, domaine 736.
**Décisions du titulaire (2026-11-27)** : (1) écrans permis au titulaire depuis un PC non autorisé : **ok** ; (2) refus à la saisie d'un
code v2 qui ne déclare pas le serveur : **gardé** ; (3) limites : **corrigé** (nouvelle grâce : marque de refus levée quand le code
redevient valable ; horloge en avance de plus de 2 jours non écrite dans la date plancher, alerte « horloge en avance » ; limite restante
documentée : une vente faite sous une horloge fausse reste dans le journal fiscal) ; (4) manques : **fait** (date du serveur central comme
date plancher, champ facultatif des réponses descendantes ; avertissement « clé logicielle » dans Mon offre ; tests SQL de la date fiscale,
des alertes d'horloge et de la levée du refus). Voir offre-et-options.md « Limites et corrections du 2026-11-27 ». Aucun script. Tests :
application 2232, architecture 683, SQL 83, central 163 (+ 1 ignoré). Service de l'API en LocalSystem : gardé (décision 2 du titulaire, 2026-11-27 ;
clé du serveur et fichier de date lisibles par SYSTEM et les administrateurs). **Essais réels à faire** :
clé TPM et clé logicielle (texte de Mon offre à 1 366 × 768, clair et sombre), date du central reçue par une officine réelle.
**Essai réel fait (2026-11-27, soir)** : PC non autorisé, code v2 lié au TPM (empreinte du PC de développement `B704-7238-E4F5-D2F7-9207-987C-1E90-820B`), autorisation du poste, menus, 64 mesures à 0 px après correction de deux débordements (connexion du titulaire, Mon offre) ; voir ergonomie-2026-11-27.md. API lancée sans droits d'administrateur (Visual Studio) : la clé du serveur n'est pas lisible et le message disait à tort « Aucune clé » : **corrigé** (« go message clé » : « clé présente mais illisible… ne la recréez pas », console, Mon offre et saisie). Mesures refaites après chargement complet des écrans et avec le menu de gauche : 64 à 0 px.
**Rejeu complet du 2026-11-27 (soir)** : scripts 001 à 174 (sauf 101b) rejoués sur `pharmacie_dev` et `pharmacie_test` après sauvegarde (`sauvegardes-bd\*_avant_rejeu_*.dump`) : 0 erreur, données intactes ; init « 001 à 174 » à jour (test d'équivalence au vert, SQL 83/83) ; documentation des scripts mise au 174 (scripts-mep, manuel, mise en production, base de données).
**Écarts de charte tranchés** (« le mieux pour toi ») : tableaux compacts à 14 px (règle de la charte) ; compteurs de Dettes affichés même à 0.
**Reste** : saisir dans `pharmacie_test` le code v2 signé le 2026-11-27 (même officine, même NIF, même PC ; API en administrateur) ; points du titulaire
(AWaRe, comptable, coordonnées de l'éditeur, identifiants du central) ; commit sur demande.

**Point du 2026-11-26 (nuit), lot O6 « fermer les packs » (non commité)** — tour des packs : recommandations acceptées, puis « 1 reco, 2 reco, 3 reco, go O6 ». **Fait** : filtre `ExigerPack` sur les routes des 8 packs (figé par `PacksOffreRoutesTests`), comportements sans A, D, E, G, H, alertes selon les packs (sécurité toujours), bandeau « Option non incluse » sur 12 écrans. Essai réel (clé d'essai jetable, programme d'essai seulement) : offre de base, consultation D et F permise, A et E refusés, intégrité ouverte ; packs A et D activés : routes et écrans rouverts ; 0 px. Tests : application 2200, architecture 661, SQL 78. **Attention** : clé publique encore vide, **toutes les bases (dev et test comprises) sont à l'offre de base, packs fermés**, jusqu'à la vraie clé et un code de transition. **Limites** : quota de scanners mobiles non compté, pas de bandeau dans l'onglet multi-grossistes ni sur l'ordonnance scannée, boutons non grisés.

**Point du 2026-11-26 (soir), « go all lot » de l'offre et des options (commité `918fe58`)** — 8 questions répondues puis précisées (code + NIF, clé de l'éditeur en fichier chiffré, code de transition ; commit `a70beb6`). **Fait** : O1 activation signée (script 172, passé sur dev et test après sauvegarde), O2 maximum de postes lu dans l'offre, O3 outil de l'éditeur `src/Pharma.Editeur`, O4 écran Administration › Mon offre (0 px, clair et sombre), O5 ordre `activation_offre` du central (script central 044, console `--ordre-activation`). Essai réel (API et poste d'essai, base jetable, **clé d'essai jetable** compilée seulement dans le programme d'essai) : offre de base, code d'une autre pharmacie refusé, code valable (6 postes), 7e poste refusé, code modifié en base ramené à l'offre de base avec une ligne au journal. Tests : application 2197, architecture 659, SQL 78, domaine 736, central 162 + 54. **À faire par l'utilisateur** : (1) générer la vraie clé de l'éditeur (`generer-cle`, mot de passe choisi par vous) et me donner la clé publique à intégrer : **d'ici là, toutes les pharmacies sont à l'offre de base, 2 postes** ; (2) passer le script central 044 sur `pharmacie_cloud_dev` (refusé à l'assistant), supprimer le fichier vide `sauvegardes-bd\pharmacie_cloud_dev_avant_044_20261126_213651.dump`. **Reste** : O6 (fermer les packs) après le tour des packs A à H ; coordonnées de l'éditeur à afficher dans Mon offre (non fournies).

**Point du 2026-11-26, « go all » du lot 2 (commité `dc82c32`)** — **fait** : (9) anomalie « Réception d'un collègue abandonnée » (script 168, passé sur dev et test, tests SQL et C#) ; (7) sauvegarde de l'application seule, script planifié en dépannage (mise-en-production.md étape 11) ; (8) colonne `vente.num_facture_chifa` retirée de l'init, 101b passé sur dev et test (aucune valeur perdue), scripts 007 et 101 protégés : rejouer la suite ne recrée plus la colonne (défaut trouvé par le test de rejeu). Puis (« 10 a-i b-i, 5 OK, 2 OK ») **fait** : (5) script 169 (contenant seul = 1, pilulier = N ; 1 408 produits remplis sur dev et test) et écran Stock › Contenance manquante (mesuré 0 px ; défaut d'étiquettes masquées sortant du cadre corrigé, règle ajoutée à la charte). (10) **fait** (« go 10 ») : script 170 (paiement en plusieurs fois, charges d'abord ; remboursement anticipé, frais en charges financières, échéances bloquées jusqu'au nouveau tableau), passé sur dev et test, vues identiques avant / après sur les prêts existants, essai réel 0 px (avertissement dans la tuile « Mensualité » : un bandeau débordait de 41 px). **Contenances (« fichier et admin pour compléter ou corriger »)** : fait : import / export Excel ou CSV avec aperçu et case « Corriger aussi », correction à l'écran, Administration › Contenances des produits ; essai par l'API et écran mesuré à 0 px. **TVA (« go TVA »)** : fait : script 171 (liste 0 % et 19 %, défauts Médicament 0 % et Parapharmacie 19 %), écran Administration › Taux de TVA, choix dans la liste partout où un taux se saisit, refus serveur d'un taux hors liste ; essayé en réel, 0 px. **Miroir du central** régénéré (table des remboursements anticipés comprise). **Essai bascule à deux postes** (2026-11-26) : cas égalité (pas de promotion) et isolement (serveur 1 écarté à 72 s, 2e serveur principal à 103 s) réussis, voir second-serveur-local.md § 18. **Reste** : (2) AWaRe : fichier de l'OMS bloqué au téléchargement (403), chemin du fichier à fournir par l'utilisateur, et décision sur les formes locales (collyres, pommades). Taux de TVA des catégories autres que Médicament et Parapharmacie : à valider par le comptable.

**Point du 2026-11-26, « go lot 1 » (non commité)** — (1) mention « part organisme retirée » sur le ticket d'un retour : **déjà faite** le 2026-11-21 (code et tests), ligne de fonctionnalites.md corrigée ; (2) scripts centraux 036 à 043 : **déjà passés** sur `pharmacie_cloud_dev`, script local 160 présent sur dev et test ; écrans du central restant à remesurer : **identifiants de `editeur.dev` et `titulaire.dev` à fournir** ; (3) cas de bascule non essayés (isolement du principal, égalité des votes, identité copiée sur un autre PC) : **impossibles ici**, copies 5434/5435 supprimées, recréation par le compte `postgres`, 2e PC nécessaire ; logique couverte par les tests (`DecisionPromotionTests`, `IsolementPostesTests`) ; (4) tuiles du poste mesurées : **0 px, toutes navigables** (charte, mesures du 2026-11-26).

**Point du 2026-11-26, commité : maximum de postes (« go all »), écran des postes compact, menu sans soulignement, offre et options** — vérifié dans le code puis corrigé : (1) **avertissement** quand le titulaire baisse le maximum sous le nombre de postes déjà comptés (aucun poste retiré, nouvelles autorisations refusées ; `PUT /api/admin/postes/reglages` rend désormais `{ avertissement }`) ; (2) **comptage et création sous verrou** (une transaction, `pg_advisory_xact_lock`) : dix autorisations simultanées pour un maximum de 3 en créent 3 (test SQL ; sans le verrou il échoue). Essayé en réel (poste d'essai, base jetable du renommage) : avertissement à 2 puis à 1, pas d'avertissement à égalité, autorisation refusée au-delà. Tests : application 2160, architecture 659, SQL 75, cloud 162 + 54. **Défaut d'écran corrigé (« go réglages compacts »)** : Administration › Postes autorisés débordait de 117 px à 1 366 × 768 dès 3 postes ; bouton à droite du titre, réglage et recherche sur une ligne, explication du mode dans la note du bas : 0 px aux deux tailles, clair et sombre, avec et sans message ou filtre (charte-graphique.md, mesures du 2026-11-26). Menu vertical (Administration, rubriques) **sans soulignement** (charte). **Décision nouvelle, à l'étude (rien de codé)** : offre de base et **options vendues à la demande**, maximum de postes fixé par le super admin sans possibilité de le modifier dans la base ; proposition de découpage faite (offre « Essentiel » avec 2 postes, 8 packs A à H, quotas et services), à valider pack par pack, et 8 questions ouvertes : [offre-et-options.md](offre-et-options.md).

**Point du 2026-11-26 (nuit), commité : procédure des deux serveurs et nom des postes** — [procedure-deux-serveurs.md](procedure-deux-serveurs.md) (nouveau, ajouté aux deux solutions) : ordre complet de la mise en place, **essai de bascule réel obligatoire avant la mise en service** (décision du titulaire ; mise-en-production.md parcours C étape 16) ; correction : réglages synchrones **non répliqués** (à poser sur le nouveau principal après une bascule, F4 étape 2). **Défaut corrigé (« go correction nom du poste »)** : un poste renommé par le titulaire affichait toujours l'ancien nom ; il reprend désormais le nom du serveur (`NomPosteServeur`, `IdentitePoste.Renommer`), en-tête et barre sans redémarrage ; vérifié en réel. Tests : application 2160, architecture 658. **Défaut d'écran corrigé (« go message postes »)** : Administration › Postes autorisés débordait de 37 px à 1 366 × 768 avec le message « Poste … renommé » ; le résultat s'affiche à la place du sous-titre : 0 px aux deux tailles, clair et sombre (charte, mesures du 2026-11-26). **Restent de l'essai** : base `pharmacie_jetable_renommage_202611260005` (à supprimer par l'utilisateur), clé TPM `PharmaOfficine-Poste-bf29582eba27` (administrateur).

**Point du 2026-11-25 (nuit), commité : essai réel de la réplication synchrone et du panier, deux correctifs, doc V2-9** — voir [second-serveur-local.md](second-serveur-local.md) § 17. Montage « paire de copies » (5434/5435, rien touché sur le 5432). Synchrone : ≈ +7 ms par vente, **92 ventes confirmées sur 92 retrouvées** après panne brutale du principal. **Défaut corrigé (« go correctif sync A+C »)** : réseau figé = chaque vente à 2 s pendant 60 s → après un abandon, plus d'attente tant que la copie n'a pas rattrapé (`ReplicationSynchrone.Suspendre`) et `wal_sender_timeout = 10s` (doc) ; rejoué : une seule vente à 2 s. **Défaut corrigé (« go renvoi auto comme recommandé »)** : la vente interrompue par la panne n'était jamais renvoyée (une seule tentative, avant la promotion) → mise en suspens, renvoi unique dès la bascule ou le retour du serveur, 5 min au plus (`RenvoiEncaissement`) ; rejoué : renvoyée seule 4 s après la bascule, aucun double ; bandeau 0 px clair et sombre. **V2-9** : mise-en-production.md (parcours C : API en veille, bascule automatique, étape 15 réplication synchrone ; F3 automatique puis manuelle), regles-metier.md, fonctionnalites.md, charte. Tests : application 2156/2156, architecture 653/653. **Corrigé ensuite (« go script application_name »)** : les scripts du 2e serveur ajoutent `application_name=second_serveur` (sans lui, la réplication synchrone était sans effet en production). **Décision du titulaire codée** : pas de mise en attente d'un panier dont l'encaissement a été interrompu par la panne (gardé en mémoire avec sa clé, rendu au retour ; vérifié en réel). Tests : application 2156, architecture 657. Copies de bases d'essai (`p`, `s`, `p2`, `s2` de `C:\MesAtlassian\essai-sync`) **supprimées** (« go nettoyage essai-sync ») ; restent dans ce dossier les programmes compilés, les lanceurs et les captures (sans base). **Restent aussi** : clé TPM du poste `CAISSE-SYNC`, base `pharmacie_essai_v28` et deux clés TPM de l'essai précédent. Non essayés : isolement du serveur principal, égalité des postes.

**Point du 2026-11-25 (soir, suite), commité (c477e68) : « go limite par poste » et « go retrait essai »** — limite des rapports de vigie par poste prouvé (par adresse pour un rapport anonyme) ; rejeu réel avec deux postes sur la même adresse : aucun refus, 2 votes sur 2, deux postes basculés seuls à 114 s. Tests 2150/649. Essai retiré (rôle de réplication, dossier, slot) ; **restent** la base `pharmacie_essai_v28` (connexions pgAdmin à fermer) et les deux clés TPM d'essai (suppression en administrateur). Bascule du 2e serveur : cas 1, 2 et 3 essayés en réel ; non essayés : réplication synchrone, panier rejoué.

**Point du 2026-11-25 (soir), commité (a236d48) : « go défaut retrait » et « go vérif rapports »** — voir [second-serveur-local.md](second-serveur-local.md) § 16. Défaut corrigé : une ligne d'écart écrite avant la promotion de la base (timeline plus petite) est levée au démarrage, jamais restaurée ; cas 2 rejoué : serveur promu en écriture, serveur 1 écarté, deux postes basculés seuls (110 s avec une adresse par poste). Vote manquant expliqué et prouvé : deux postes derrière la même adresse, rapports au même rythme, le second toujours refusé (429, limite d'un rapport par seconde et par adresse). Décidé ensuite : limite par poste prouvé (point suivant). Tests 2146/649.

**Point du 2026-11-25 (matin), commité (0627727) : essai réel des cas 3 et 2** — voir [second-serveur-local.md](second-serveur-local.md) § 16. Deux postes autorisés (2e clé TPM). **Cas 3 réussi** : relais à 24 s, requêtes relayées acceptées par le serveur 1, titulaire prévenu, retour à la voie directe à 128 s. **Cas 2 : défaut grave à corriger** : retrait et promotion faits, mais la ligne de retrait répliquée dans la copie fait croire au serveur promu qu'il est lui-même écarté → les deux serveurs écartés, plus aucun serveur en écriture. Constat à vérifier : le 2e poste (même PC) n'a pas voté pendant le cas 2 (limite d'un rapport par seconde et par adresse, hypothèse).

**Point du 2026-11-25 (nuit), commité (036fb75) : essai réel V2-8 (cas 1)** — voir [second-serveur-local.md](second-serveur-local.md) § 15. Promotion automatique réussie en 1 min 35 après la panne complète du serveur 1 (vote d'un poste prouvé, lignée lue, timeline 2, compteurs sautés), ancien principal relancé en lecture seule et écarté, poste autorisé sur un compte standard par la demande d'élévation (clé TPM). **Défaut corrigé et rejoué** (« go défaut basculer ») : le serveur promu répond « basculer » à la vigie des postes qui ont perdu leur serveur ; cas 1 rejoué : promotion en 1 min 32, poste basculé seul à 101 s, session gardée. Corrections faites : identité du poste dans `%ProgramData%\PharmaOfficine\Poste` (le processus élevé n'ouvre plus la racine, qui porte les données de l'API sur le PC serveur), variable d'essai `PHARMA_POSTE_REGLAGES`. **Écritures accidentelles de l'essai dans `pharmacie_dev`** (liste au § 15) : à décider. Non essayé : réplication synchrone, panier, relais, retrait. Tests : application 2141/2141, architecture 649/649.

**Point du 2026-11-24 (nuit), NON COMMITÉ : liste des postes autorisés, lots L0 à L7 faits** (plan et contrat : `docs/taches/2026-11-24-postes-autorises/`). Script **167** (`poste_autorise`, `parametre_postes`, `presence_poste.poste_id`) passé sur `pharmacie_dev` et `pharmacie_test` (sauvegardes `…_avant_167_…`), init et seed à jour (commentaire de colonne du script 157 qui manquait à l'init : repris). Serveur : preuve ECDSA à chaque requête, jeton lié au poste (`poste_id`), enrôlement par code, gestion par le titulaire, commande `--autoriser-poste`, modes inactif / transition / exigé ; bascule (présence, connus, votes, relais) sur postes prouvés. Poste : clé CNG machine non exportable, signature de toutes les requêtes et de la vigie, correction d'horloge, « Autoriser ce poste » à l'écran de connexion, écran Administration › Postes autorisés (mesuré, clair et sombre). Tests : 26 tests unitaires et 6 tests SQL nouveaux ; essai réel par l'API (29 vérifications sur 30, la 30e est un refus 403 attendu au lieu de 401). **Décision D4 option 1 appliquée (2026-11-24)** : à l'essai réel, Windows refuse à un compte standard la création de la clé machine (« Accès refusé ») ; le poste se relance alors par la demande d'élévation de Windows (`--creer-cle-poste`, sans fenêtre) pour créer la clé, puis l'utilise en compte standard. Constaté : sans élévation, ce mode sort en code 1 (clé refusée) ou 2 (nom refusé) sans fenêtre ni fichier ; tests 2137/2137. **Non essayé** (demande d'élévation à accepter par une personne) : parcours complet sur un compte standard et utilisation de la clé ainsi créée, signature TPM, copie de l'identité sur un autre PC, scénario 2e serveur réel (avec V2-8). Écart au plan décidé au lot 0 : un seul script (167), mode « transition » tolérant une preuve fausse ou inconnue (poste enrôlé sur une autre base).

**Point du 2026-11-24 (soir), NON COMMITÉ : lot V2-5 (relais) fait, après deux revues de sécurité.** V2-4 et l'init complet sont commités (`0dc1ef8`). Relais : 2e serveur qui transmet les requêtes des postes perdus, adresse d'origine signée, aucun privilège local, retour à la voie directe sans coupure, nom de poste unique partout. Revue 1 : majorité falsifiable par un tiers sans jeton → présence et votes authentifiés seulement, nom pris dans le jeton. Revue 2 : connus du serveur 1 figés à la perte de la copie, délais contrôlés (promotion au plus tôt à 76 s par défaut), plafonds. **Risque restant : un employé connecté peut se présenter sous plusieurs noms de poste** → décision du titulaire : liste des postes autorisés (enrôlement), plan en cours `docs/taches/2026-11-24-postes-autorises/plan.md`. Test instable à corriger : `TicketRouleauTests.Page_de_la_largeur_du_rouleau(112)` (échec isolé en suite complète, passe seul).

**Point du 2026-11-24 (suite), NON COMMITÉ : lot V2-4 fait et init complet pour la MEP.** V2-4 : scripts **166** (`serveur_ecarte.nature`, `bascule_decision`) et **166b** (droit `pg_promote`), mise hors jeu du serveur 1 (3 preuves, retrait rejouable : correction faite à la relecture), promotion automatique, fichier de décision enregistré au redémarrage, alertes du 2e serveur par le serveur 1. 166 passé sur `pharmacie_dev` et `pharmacie_test` (sauvegardes avant). **Init complet pour la MEP** (décision du titulaire) : `111b`, `163b`, `166b` déplacés dans `database/init/officine`, `02_fuseau_horaire.sql` (copie du 083), `database/init/officine` publié avec l'API (sans `clean.sql`), outils de MEP adaptés, test `InitCompletMepTests`. Reste de la bascule : V2-5 (relais), consigne « basculer » aux postes après promotion, case « promotion automatique » dans Administration › 2e serveur, V2-8 (essai réel), V2-9 (docs). **Tests qui laissent des bases jetables** (anciens jeux : central `m11`, `m4`, `sugg`, `rejeu`, `v27`) : à corriger.

**Point du 2026-11-24, commité en `998fe68` : bascule du 2e serveur, vague 2 (V2-0, V2-1, V2-1b, V2-2, V2-3, V2-6, V2-7) faite et intégrée.** Plan : `docs/taches/2026-11-23-bascule-2e-serveur/plan-vague-2.md`, contrat : `contrat-api.md` (même dossier).
- Script **165** (`presence_poste`) passé sur `pharmacie_dev` et `pharmacie_test` (sauvegardes avant). Suite complète verte.
- **Reste** : V2-4 (mise hors jeu du serveur 1 et promotion automatique, scripts 166 et 166b, alerte `egalite_majorite`), V2-5 (relais), V2-8 (essai réel sur 2 PostgreSQL : captures clair/sombre des bandeaux, service relancé en principal après promotion, réplication synchrone), V2-9 (docs). Réglages à poser par le titulaire avec `postgres` : script `163b` et `synchronous_standby_names`.
- **Méthode** : le titulaire a relevé que le travail se faisait par sous-agents hors `/equipe` ; choix du mode pour la suite en attente.

**Point du 2026-11-23 (fin de nuit), après `d9eb621`, NON COMMITÉ : bascule du 2e serveur, vague 1 faite.**
- Lots 3 (lecture seule API + base, démarrage en lecture seule, Q10, `--lever-ecart`), 5 (alertes), 6 (script administrateur **163b**, droit `pg_control_system`) et 7 (script **164**, saut des compteurs à la promotion) ; règle « un seul serveur → bascule inactive ». Scripts 163 et 164 passés sur `pharmacie_dev` et `pharmacie_test` (sauvegardes avant). **163b non exécuté** : il exige le compte administrateur PostgreSQL (à lancer par le titulaire).
- **Décisions du titulaire** (plan `docs/taches/2026-11-23-bascule-2e-serveur/plan.md`) : périmètre « B allégée » ; Q9 rien sur le serveur écarté, vente en cours reprise sur le nouveau ; panier en mémoire seulement ; pas de déconnexion à la bascule (même `Jwt:Cle` sur les deux serveurs, à vérifier à l'installation) ; promotion AUTOMATIQUE : le poste qui perd le serveur 1 s'adresse au serveur 2, qui vérifie le serveur 1 et interroge les autres postes ; serveur 1 vivant mais injoignable par tous → mis hors jeu puis promotion ; quelques postes seulement → relais par le serveur 2, jamais de synchronisation bidirectionnelle.
- **Mise à jour du 2026-11-29 : le lot 4 et le lot « décision de promotion, mise hors jeu, relais » sont faits depuis la vague 2 (V2-4, V2-5, essais réels des § 15 à 18 de [second-serveur-local.md](second-serveur-local.md)) ; la ligne « Reste » ci-dessous est périmée.** Questions ouvertes tranchées par le titulaire le 2026-11-29 et faites : Q12 (`--lever-ecart` refusé si l’autre serveur est encore principal avec une timeline plus grande, sauf `--forcer`), numéros `R-`/`RC-`/`RG-`/`BS-` sautés de 1 000 (script 187), sujet de notification « 2e serveur » (script 188) et rapport de bascule (script 189). À essayer en réel : bascule complète avec rapport, écran Rapports de bascule (rendu non vérifié).
- **Reste (périmé, voir ci-dessus)** : lot 4 (postes : bascule simultanée, panier repris, contrat 503 `serveur_ecarte`) et nouveau lot « décision de promotion, mise hors jeu, relais » côté serveur 2 ; réplication synchrone à essayer ; rapport de reprise ; Q12 (levée d'une fausse alerte) ; sauter aussi `R-`, `RC-`, `RG-`, `BS-` ? ; sujet de notification dédié « 2e serveur » ?

**Point du 2026-11-23 (nuit), après le commit `0648ae1` (revue complète), NON COMMITÉ :**
- **Tests d'intégration SQL** : projet `tests/Pharma.Infrastructure.Sql.Tests` (lot 0 commité en `0648ae1`) + lots 1 à 5 : 49 tests sur PostgreSQL (caisse, attente et retours, stock, factures, registre). Plan : `docs/taches/2026-11-23-tests-integration-sql/plan.md`.
- **Bugs trouvés par ces tests et corrigés** : (1) l'init ne recréait pas les données techniques (chaînage des journaux, compteur des tickets, paramètres…) : une installation neuve ne pouvait ni encaisser ni inscrire au registre ; seed corrigé, test de comparaison des données ajouté ; (2) correction de facture et emploi d'un prêt : montants relus avant d'avoir le verrou (règlement simultané ignoré) ; corrigé. Mot interdit dans `Bloqueur.cs` corrigé.
- **Bascule du 2e serveur, version ALLÉGÉE** (décision du titulaire) : lot 1 (détection, 30 s, 2 relevés) et lot 2 (script **163** `serveur_ecarte`, avec retour) faits ; 163 passé sur `pharmacie_dev` et `pharmacie_test` (sauvegardes avant dans `sauvegardes-bd`). Reste : lots 3 à 5 (lecture seule dans l'API, écrans, alertes), saut du compteur des tickets et des factures à la promotion, script administrateur du droit `pg_control_system` (décision « droit ciblé »), procédure manuelle ou rapport automatique (en attente du titulaire). Plan : `docs/taches/2026-11-23-bascule-2e-serveur/plan.md`.
- **Mineurs notés** : messages bruts sur double paiement de traite ou d'échéance (index unique, pas de perte) ; garde du retour client qui ne peut jamais refuser ; les tests du central laissent des bases `pharmacie_cloud_jetable_m11_*` (15 aujourd'hui) ; `pgcrypto` créé par `01_schema.sql` et par aucun script ; lot corrigé vers un n° rappelé (bloqué) ; commentaire d'un don visible ; type GED « JournalFiscal » refusé.

**Point du 2026-11-23 (soir) : revue complète de `develop` et correctifs, NON COMMITÉS.** Rien commité ni poussé depuis
`7c218ba`. Revue en 6 domaines (caisse, stock, factures, sécurité, central et synchronisation, base), puis correctifs
fusionnés dans la copie de travail : build 0 erreur 0 avertissement ; tests Domain 736, Application 1 876, Architecture 398,
Cloud 162 + 1 ignoré, Cloud.Web 54, tous verts. Règles : section « Corrections de la revue complète (2026-11-23) » de
[regles-metier.md](regles-metier.md).
- **Bloquant corrigé** : le dernier retour remboursait aussi la prestation de la vente.
- **Majeurs corrigés** : dette relue sous verrou à l'annulation et au retour ; journaux obligatoires écrits dans la transaction
  (caisse et stock) ; correction de facture sous les avoirs et règlements ; plus de limite de 300 factures à solder ;
  inventaire verrouillé ; éléments descendants écartés acquittés ; élément trop gros écarté par le central ; corps de lot
  contrôlé avant allocation ; garde de rejeu du script central 040 ; script de bascule rejoué avec le bon rôle et le marqueur.
- **Sécurité** : poste lié au jeton, ressaisie du mot de passe pour les actions sensibles, sauvegardes refusées sur un chemin
  réseau, `#numéro` refusé sans connexion, GED contrôlée et journalisée, exports CSV protégés contre les formules.
- **Décisions du titulaire codées** : don d'un lot bloqué ou périmé refusé ; solde reporté = fin du mois précédent ; année
  du numéro de facture verrouillée ; déconnexion après 15 minutes par défaut (installations neuves) ; route
  `GET /api/auth/comptoir` supprimée ; EF Core retiré (SQL direct Npgsql partout, ADR 0002 et 0004 complétés) ; script de
  retour arrière obligatoire à partir du 162.
- **Scripts** : locaux **161** (index des clés étrangères) et **162** (défaut de déconnexion, avec son retour) passés sur
  `pharmacie_dev` et `pharmacie_test` (suite complète rejouée ; copie jetable vérifiée par `rejeu_complet.ps1` ; init
  vérifié équivalent par `InitEquivalentSuiteMigrationsTests` sur PostgreSQL). Central **040** (garde) et **043**
  (rattachement, ordres) passés sur `pharmacie_cloud_dev`. Sauvegardes avant : `…_avant_revue_161_162_…` et
  `…_avant_040_043_…` dans `C:\MesAtlassian\sauvegardes-bd` (la sauvegarde centrale `--enable-row-security` ne contient pas
  les lignes cloisonnées par officine).
- **À décider** : plan des tests d'intégration SQL (`docs/taches/2026-11-23-tests-integration-sql/plan.md`, 7 questions) ;
  plan de la bascule du 2e serveur (lecture seule puis resynchronisation, pas encore écrit) ; extension `pgcrypto` créée par
  `01_schema.sql` mais par aucun script ; numéro de lot corrigé vers un numéro rappelé (bloqué aujourd'hui, ou refus ?) ;
  commentaire d'un don d'échantillon visible par tous ; type GED « JournalFiscal » déposé par le poste mais refusé par le serveur.


**Point du 2026-12-01** — équivalent en stock (« go alerte équivalent avec recommandations ») fait, NON commité : script local 202
(liste de motifs `reseau_malgre_equivalent`, droit `caisse.chercher_malgre_equivalent`, anomalie `ailleurs_malgre_equivalent`) passé sur
`pharmacie_dev` et `pharmacie_test` (sauvegardes `bin\horsvs\a202\sauvegardes`), init à jour ; fenêtre rouge à la caisse et sur l'écran
Réseau, garde serveur des recherches. **Reste** : captures clair et sombre de la fenêtre (non faites), décisions prises le 2026-12-01 (section 5).

**Point du 2026-12-01 — lot Chifa (« go recommandations »)**, NON commité : majoration Chifa calculée (20 % produit local automatique,
10 % au choix du vendeur, la plus élevée retenue, rejouée après un retour partiel), FAE par facture (5 DA réglable, CNAS et CASNOS),
nomenclature CNAS (7 612 codes, volet reconnu par son code CNAS), écran Administration › Nomenclature CNAS et majoration (2 576 codes
à valider par le titulaire, dont 2 434 fabriqués en Algérie absents des factures, script 205). Scripts locaux 203 à 205 passés sur `pharmacie_dev` et `pharmacie_test`, init à jour. Reste à faire :
validation des 2 576 codes par le titulaire ; questions à la CNAS (sens du FAE, MDN, critère complet de la 10 %, plafond entre 10 %
et 20 %, non-cumul avec la substitution) ; reprise de l'historique détaillé du logiciel de la CNAS (lot suivant, sur go).

## 1. En cours

### Ergonomie du 2026-12-08 (non commité)

- **Fait** : champs côte à côte alignés partout (règle commune dans `app.css`, 129 adresses contrôlées, 0 défaut) ; pictos dans tous les
  menus de gauche (catalogue `Services/IconesMenu.cs`) et bouton « « » / « » » en bas de chaque menu (vert plein) pour le réduire aux pictos.
- **Fait, simplification S1 à S5** (maquettes validées, « go S1…S5 ») : accueil des réglages en cartes et recherche, menu à deux niveaux et
  onglets ; mots de tous les jours (barre d'état, synchronisation, états du stock) ; Stock et Factures à 6 colonnes, « Voir les N colonnes » ;
  Règles de la caisse en phrases (0 px partout désormais) ; droits par rôle en quatre niveaux (Rien / Regarder / Travailler / Tout).
- **Fait** : menus de gauche, une ligne par entrée (272 px, 5 libellés raccourcis dans le menu) et aucun texte non cliquable (résumés en liens).
- **Fait** : relief des entrées de menu, menu principal en gras, onglets en majuscules grasses ; mesure complète des 129 adresses
  (clair et sombre, 1 536 × 890 et 1 366 × 768) : 0 px partout après correction de Traçabilité, Nomenclature et Pharmacie ; Journal
  fiscal et Tableau de bord financier ne défilent plus.
- **Fait (« ok pour tous les écrans »)** : rubriques des 11 écrans de domaine en onglets sous le titre (`OngletsDomaine`), deux
  niveaux = onglets pleins + bandeau de liens dessous (le menu prime) ; menu de gauche sur un niveau ; Achats rangés dans le Stock (plus dans le menu principal) ; plus de titre au-dessus
  des onglets (texte, « ? » et boutons dans l'onglet), filet bronze et infobulles sur les onglets, onglets toujours sur une ligne ;
  Chifa et Bordereaux Chifa en onglets ;
  Caisse : CAISSE en tête et ouverte à l'arrivée, « Patients en attente » retiré de sa colonne. Mesure complète refaite après coup.
- **Fait (« go S4 suite », 2026-12-09)** : Saisons › Bornes et avance, Seuils › Péremption et Qarib › Horaires en phrases ; Seuils ›
  grossistes : titre en phrase et colonnes en mots simples (liste gardée en tableau). Synchronisation : 9 onglets regroupés en 3
  (deux niveaux). Bandeau du 2e niveau resserré (Rapports) ; plus aucun onglet abrégé à 1 536 et 1 366 px (à 1 280 : Chifa,
  Inventaire, Rapports légèrement tassés).
- **Fait (« go 1280 », 2026-12-09)** : palier à 1 300 px (onglets 12,5 px, marges resserrées) ; plus aucun onglet abrégé sur les
  129 écrans à 1 280 × 720 ; Chifa, Inventaire, Rapports à 0 px en clair et sombre à 1 536 × 890 et 1 366 × 768 (inchangés au-dessus de 1 300 px).
- **Fait (« go équivalent autre », 2026-12-09)** : fenêtre « Équivalent en stock » avec la raison « Autre », champ « Précisez »
  rempli et message « précisez-la » affichés ensemble (cas le plus haut) : tient entière, 0 px, clair et sombre, 1 536 et 1 366
  (refus fait par le poste, rien d’envoyé ; fermée par « Garder l’équivalent »). Corrigé (« go message autre », même jour) : le message du
  poste s’efface dès que le champ visé est rempli (raison choisie, texte « Précisez » saisi) ; un refus du serveur reste affiché.
  Vérifié en vrai et par test d’architecture.
- **Fait (« go équivalent », 2026-12-09)** : fenêtre « Équivalent en stock » ouverte en vrai (PAROL en rupture, SUPPFADOL 300 en
  stock), mesurée : tient entière, 0 px de défilement, clair et sombre, 1 536 × 890 et 1 366 × 768 ; fermée par « Garder l’équivalent »
  (rien d’enregistré). Outil `mesure-equivalent.mjs`.

### Service matériel, lot 5 : écran « Matériel et service » du poste (2026-12-08, non commité)

- **Fait** (« go lot 5 » du titulaire) : script central 108 (deux tables, 7 fonctions du poste, 6 de l'éditeur, 3 contrôles internes), routes
  du central `/api/v1/materiel…` (certificat de l'officine), routes du poste `/api/materiel…` (titulaire), écran du poste
  `/admin/materiel` (Offre et devis, Mon matériel, Mes demandes), écran de l'éditeur `/materiel/demandes` sous « Officines ». Passé sur
  `pharmacie_cloud_dev` (sauvegardes avant) et sur la copie d'essai ; init 001 à 108.
- **Réponses du titulaire appliquées** : écran sur le poste, rien gardé au poste ; devis demandé par choix et message ; panne = intervention
  ouverte « demandée par l'officine » ; devis en lecture seule au poste.
- **Choix par défaut annoncés, à confirmer** : offre = articles actifs et essayés d'un fournisseur actif, formules dont tous les articles le
  sont ; 3 demandes non traitées et 5 pannes ouvertes au plus par officine ; offre non filtrée par wilaya ; pas de ressaisie du mot de passe
  pour envoyer une demande ou une panne.
- **Corrigé pendant le lot** : une panne sans matériel précis échouait au premier appel d'une session (enregistrement PL/pgSQL non affecté) ;
  corrigé dans le 108 (repassé sur dev et l'essai), test SQL ajouté.
- **À savoir** : une copie d'officine qui rattrape sa synchronisation épuise le débit « officine » du central (429) ; l'écran répond alors
  « réessayez dans un instant » (saisie gardée). Démo sur copies : `pharmacie_test_m108_essai` (officine, adresse du central d'essai 5196)
  et `pharmacie_cloud_m105_essai` (10 articles notés « essayés » et une formule d'essai ajoutés pour la démo).

### Service matériel, lot 1 (2026-12-07, non commité)

- **Fait** (« GO ALL » du titulaire) : script central 102 (six tables, treize fonctions), écrans `/materiel/fournisseurs`, `/materiel/catalogue`, `/materiel/formules` sous « Officines », tests SQL et C#. Script passé deux fois sur `pharmacie_cloud_dev` après sauvegarde ; init central régénéré (001 à 102).
- **Choix pris sans question posée, à confirmer** : écrans rangés sous « Officines » ; tout compte éditeur voit les prix d'achat et les marges (droit séparé au lot 4) ; prix de vente calculé, jamais saisi ; trois types de formule fixes ; pas de type « autre » ; mode de vente C non ouvert ; montants sans mention de taxe.
- **Reste** : lots 3 à 5 de l'étude, chacun sur « go » ; points ouverts du comptable et du juriste inchangés.

### Service matériel, lot 4 : interventions et compte technicien (2026-12-08, non commité)

- **Fait** (« go lot 4 » du titulaire) : script central 106 (rôle technicien, deux tables, 13 fonctions de l'éditeur, 3 du technicien),
  écran `/materiel/interventions` sous « Officines », écran du technicien `/interventions`, rôle « Technicien » à l'écran Comptes, lien
  depuis la fiche du parc. Passé sur `pharmacie_cloud_dev` (sauvegarde avant) et sur la copie d'essai ; init 001 à 106.
- **Réponses du titulaire appliquées** : interventions affectées par l'éditeur ; renvoi hors garantie : avertir sans bloquer ; changement
  d'ordinateur : étape obligatoire, ancien retiré et nouveau ajouté au parc, nos logiciels installés sur le nouveau et retirés de l'ancien.
- **Choix par défaut annoncés, à confirmer** : rapport du technicien sans code de confirmation ; seul l'éditeur termine ; contact sur place
  en texte libre ; import CSV de comptes toujours limité à éditeur et titulaire ; inactivité du technicien = durée du titulaire.
- **Droit sur les prix d'achat** (« go 107 ») : script central 107, case par compte éditeur (comptes existants et nouveaux cochés),
  rubrique « Prix d'achat » de l'écran Comptes, colonnes et champs cachés sans le droit ; jamais le dernier éditeur avec le droit.
  Passé sur dev (sauvegarde avant) et sur la copie d'essai ; init 001 à 107.

### Design du central mis à jour (2026-12-08, non commité)

- **Fait** (« go design central ») : menu latéral collé au bord gauche (208 px), contenu en pleine largeur (plus de page centrée de
  1 280 px) ; wilayas couvertes d'un fournisseur en **cases à cocher** « 16 · Alger » avec compteur, « Toutes » et « Aucune » (plus de
  Ctrl + clic) ; textes secondaires plus grands ; tableaux Officines, Comptes et Référence des référentiels sans défilement en largeur
  (texte à la ligne entre les mots, e-mail coupé avant « @ »). Charte (`docs/charte-graphique.md`) et tests `DesignEcransTests` à jour.
- **Fenêtres flottantes** (« go fenêtres A ») : plus de colonne à droite du tableau ; fiche, « Ajouter… » et rubriques en fenêtre centrée
  (composant `FenetreFiche`) sur Comptes (aperçu d'import compris), Fournisseurs, Catalogue, Formules, Commandes et Parc du matériel.
  Menu latéral sur toute la hauteur de la colonne gauche (fixé sous l'en-tête).
- **Contrôle** : 44 adresses de l'éditeur (fenêtres ouvertes comprises), 1 366 × 768 et 1 536 × 890, clair et sombre (176 mesures) :
  aucun défilement de page ni en largeur.
- **Date de fin de garantie** (Parc installé, demande du titulaire) : colonne « Fin de garantie » de la liste, lignes « Fin de la
  garantie… » de la fiche, et « Fin de garantie : jj/mm/aaaa » sous chaque durée pendant la saisie (même calcul que la base).
- **Tests** : suite du central 500/500.
- **Non mesuré** : les écrans du **titulaire** (aucun compte titulaire dans la copie d'essai) ; leur page passe de 1 280 à 1 600 px au plus, centrée.

### Service matériel, lot 3 : parc installé et garanties (2026-12-08, non commité)

- **Fait** (« go lot 3 » du titulaire) : script central 105 (une table, sept fonctions des écrans, une fonction interne), écran `/materiel/parc` sous « Officines » (liste filtrée, alerte des 30 jours, ajout depuis une commande livrée ou sans commande, deux garanties, mise en service, états), lien depuis la rubrique Installation d'une commande. Passé sur `pharmacie_cloud_dev`, init central régénéré (001 à 105).
- **Choix par défaut annoncés, à confirmer** : emplacement saisi en texte libre ; garant dû au pharmacien = le fournisseur par défaut (« éditeur » réservé au mode C) ; garanties comptées depuis la date de pose ; modèle, officine et commande non modifiables après l'ajout (retirer puis ajouter de nouveau) ; durées proposées = celle de la ligne de commande, 12 mois sans commande.
- **Corrigé pendant le lot** : un paramètre de formulaire en tableau faisait tomber toutes les routes du central au démarrage ; test `RoutesEcransTests` ajouté.
- **À savoir** : la sauvegarde de `pharmacie_cloud_dev` prise avant le 105 est incomplète (sécurité par ligne de la table `alerte`) ; une sauvegarde complète a été prise juste après le passage. Les prochaines sauvegardes se font avec `--enable-row-security`.
- **Suite** : lots 4 (interventions, compte technicien, droit séparé sur les prix) et 5 (écran du poste), sur « go » par lot.

### Service matériel, référentiel des marques et modèles (2026-12-08, non commité)

- **Fait** (demande du titulaire : liste depuis la base pour chaque type, liste de départ depuis internet, création si absent) : script central 104 (deux tables, 144 modèles de départ, lien obligatoire de l'article, déclencheur, deux fonctions de lecture), formulaire « Ajouter un article » (type, liste regroupée par marque, « Autre »), tests SQL et C#. Passé deux fois sur `pharmacie_cloud_dev` après sauvegarde ; init central régénéré (001 à 104).
- **Réponses du titulaire appliquées** : modèles courants (il ne vérifie pas la liste), ordinateurs par gamme, lien obligatoire, création depuis le formulaire.
- **À savoir** : liste mondiale, non vérifiée pour l'Algérie ; terminaux de paiement surtout fournis par les banques (modèles agréés non vérifiés) ; quelques modèles vus seulement chez des revendeurs ou déjà remplacés par le fabricant.

### Service matériel, lot 2 (2026-12-07, commité 63c838fc)

- **Fait** (« go plan lot 2 » du titulaire) : script central 103 (trois tables, treize fonctions), écran `/materiel/commandes` sous « Officines » (liste filtrée et paginée, fiche en six rubriques : Devis, Lignes, Étapes, Installation, Pièces, Annuler), tests SQL et C#. Script passé deux fois sur `pharmacie_cloud_dev` après sauvegarde ; init central régénéré (001 à 103).
- **Réponses du titulaire appliquées** : pièces en références seulement (pas de pièce jointe) ; étapes en ordre strict ; envoi du devis suivi seulement (le central n'envoie ni ne produit rien).
- **Choix par défaut annoncés, à confirmer** : formule dépliée en ses articles ; numéro D-AAAA-NNNN ; code de confirmation pour toute écriture ; montants sans mention de taxe ; devis accepté non modifiable (annuler et refaire) ; annulation possible jusqu'à « commandé » (pas après la livraison) ; pièces ouvertes à partir du devis accepté.
- **Constaté, non corrigé** : le tableau de l'écran Comptes (`/comptes`) déborde en largeur dans son cadre (435 px à 1 536 × 890 et à 1 366 × 768, mesuré le 2026-12-07) : règle voulue de la refonte (cellules sur une ligne), à revoir sur décision.

### Études du 2026-12-07

- **Service matériel et installation** : [service-materiel-etude.md](service-materiel-etude.md). Décisions du titulaire notées (trois modes de vente, marge souple, garantie portée par le fournisseur) ; découpage en lots proposé. **Ouvert** : mentions des factures du central, nature de la marge en mise en relation et déclaration de l'activité de revente (comptable) ; données des contacts professionnels (juriste) ; nombre de techniciens et wilayas couvertes. Code seulement sur « go » par lot.
- **Version légère pour une officine équipée d'un autre logiciel** : [version-legere-etude.md](version-legere-etude.md). Faisable, quatre blocages à lever ; rien n'a été essayé. **Décidé le 2026-12-09** : droit « reseaux » de l'officine légère accordé par l'éditeur à la validation, compte du titulaire seul, retrait par l'éditeur et par les sanctions des réseaux (§ 4 bis) ; échanges entre confrères (§ 4 ter, support de H2 : envoi et réception, courriel, psychotropes exclus, tous les réseaux) ; exclusion par vote limitée au réseau concerné ; alerte écran + son pour échanges et ordonnances ; présence dans l'application patient (§ 4 quater) ; tous les services réglables par l'éditeur depuis le central (§ 4 quinquies) ; ordonnances voie C proposée (clé dans le navigateur, § 5) ; 15 fonctionnalités d'accroche proposées (§ 8 bis), à valider. **Décidé le 2026-12-10** : audit de sécurité avant et après le code de chaque étape (§ 11) ; audit de conception fait (S1 à S15, 5 bloquants), 4 questions ouvertes ; règle : toute baisse du niveau de sécurité signalée avant le code (§ 11.4, B1 à B7 à confirmer) ; ordonnances : voies C et B écartées (baisse de sécurité), reste la voie A (programme installé), à auditer à l'étape 5. **Plan de l'étape 1** (`docs/taches/2026-12-10-version-legere-etape1/plan.md`, hors git) : B2, B3, B6 ok ; pièce gardée chiffrée ; interrupteurs à deux niveaux ; conservation au choix de l'éditeur ; lien sécurisé de première demande (légère ou complète). Pièce = agrément (2026-12-10). **Étape 1 en cours** (« go étape 1 », 2026-12-10) : **1a fait** (script central 110) ; **1b fait** (« go 1b » : script central 111, écrans de l'éditeur, tests 031 et 032 corrigés, suite SQL complète verte sur base jetable, passé sur `pharmacie_cloud_dev` après sauvegarde, init régénéré, commité `750b2cae`) ; **1c fait** (« go 1c » : script central 112, écrans du titulaire, courriels de changement) ; **1d fait** (docs, mise en page mesurée clair et sombre, démo sur une copie d'essai) ; **reste** 1e audit de sécurité après code ; **B8 et B9 acceptés** (2026-12-10, choix (b) : route ajoutée au service patient, relevée par le central ; photos seulement, redessinées, chiffrées à clé publique) : **1f codé** (« go 1f », 2026-12-10 : script central 113, script patient 007, passés sur `pharmacie_cloud_dev`, `pharmacie_cloud_legere_essai` et `qarib_patient` après sauvegarde, init régénérés ; écran « Demandes d'adhésion », page `demande.html`, code envoyé par un 2e courriel avec l'empreinte de la clé, photo redessinée et chiffrée dans le navigateur, verrou `Patient:Demandes:Ouvertes` fermé par défaut ; commité `750b2cae`). **Reste pour 1f** : mise en page mesurée clair et sombre et démo vivante ; clé de l'éditeur de dev à tirer hors dépôt (`--demande-cle generer`) ; à confirmer : le serveur d'accès de production doit transmettre l'en-tête `X-Depot` (noté pour la MEP : mise-en-production.md, parcours E, 11.10) ; **la page de demande et la liste des wilayas ne sont servies que par le site public ouvert : liens de demande seulement après l'ouverture du site (R1, R4, R7), décision du 2026-12-10** ; correction de la demande par l'éditeur faite (script central 114, passé sur dev et sur la copie d'essai, init régénéré) ; **passage en douceur vers le logiciel complet (décisions du 2026-12-10 : points 1, 2, 4 et 5 ; « Plus tard » 30 jours par cookie ; demande de démonstration à l'éditeur ; texte d'offre réglable par l'éditeur) : FAIT, commité `e40ffc93`** : script central 115 (+ retour, tests, init), écrans du titulaire et de l'éditeur, tests C#, passé sur dev et la copie d'essai, mesures clair et sombre, démo vivante, docs ; erreur 500 de « Marquer traitée » corrigée le soir du 2026-12-10 . **Baisse de sécurité acceptée** : première écriture du compte du titulaire léger (compensée : code « passage », une demande ouverte, 3 sur 30 jours, message jamais journalisé) ; texte du consentement provisoire (juriste). **Ouvert** : règles de publicité (juriste), hébergement du central en production. Code seulement sur « go ».
- **Revue complète de develop (2026-12-11, commits `36c5bd0f` et `a5a0a261`)** : scripts officine 226 (synchronisation sous rôles séparés) et 227 (classement des tables protégé), script central 119 (usage unique du lien, caractères de contrôle). **Complétée le 2026-12-11** : 226 et 227 passés deux fois sur `pharmacie_dev` et `pharmacie_test`, 119 passé deux fois sur `pharmacie_cloud_dev` et `pharmacie_cloud_legere_essai` (après sauvegarde), tests réussis ; 9 fichiers SQL ajoutés aux deux solutions ; règles métier et fonctionnalités à jour. **Reste** : tests 226 et 227 de la branche « rôles séparés » sur une base où 111b est passé (dev et test ne l'ont pas).
- **Lien de première demande, suites du 2026-12-10** : « décision vide » (liste « Choisir… », refus serveur d'une décision vide) et « mineurs 1e » (script central 117 : caractères invisibles refusés, lien bloqué ou échu refusé à la réception ; service patient : ordre des verrous, minuterie des photos affichées, dimensions des images) **codés et testés, appliqués sur dev et essai, démo vivante faite ; non commités**.
- Les deux documents sont rattachés aux deux solutions et commités le 2026-12-07 (`65eeaa5d`, non poussé).

### Revue des 3 derniers commits (2026-12-07) : reste

**Commité le 2026-12-07 (`6b856261`, non poussé)** : tout ce qui est marqué « non commité » dans cette section, avec les chèques à remettre paginés, l'attente du serveur au lancement et la campagne des rubriques sans défilement.

Corrigés et testés le 2026-12-07 (non commités) : constats 1 à 7 et 9 à 15 de la revue (le 15 : doublon `database/init/166b_droit_promotion_base.sql` supprimé sur accord du titulaire), plus la pointe d'affluence comparée avant l'arrondi, la puce « Année » marquée seulement si elle a été choisie, et la note de la grille d'affluence remontée au-dessus du tableau (la page défilait de 38 px sur l'année) (rapports, script 219, durées de service, Qarib, historique du patient). Scripts 219 et 220 décrits dans `docs/scripts-base-de-donnees.md`.

- **Constat 8, corrigé le 2026-12-07 (script officine 221, non commité)** : la raison, le commentaire et le poste d'un refus Qarib sont gardés avec la retenue de l'ordonnance ; si l'API s'arrête après l'accord du central, la relève enregistre le refus à l'ordre d'effacement (suivi, seuils, alerte, journal). La relève passe avant le filet. Script passé sur `pharmacie_dev` et `pharmacie_test`, init à jour. **Limites acceptées** : l'ordre d'effacement du central ne dit pas sa cause (une annulation du patient pendant une retenue non reçue par le central serait comptée comme refus) ; un appel au central sans réponse (délai dépassé) rend la retenue tout de suite, le refus n'est alors pas compté ici. **Non fait** : essai en réel avec un central (aucun central d'essai lancé), régénération complète de l'init depuis une base jetable.
- **Script 219 modifié** : rejoué deux fois sur `pharmacie_dev` et `pharmacie_test` le 2026-12-07, sans changement (95 droits, titulaire seul, déclencheur actif) ; tests psql 219 et 220 « OK » sur une base jetable bâtie par l'init, supprimée ensuite.
- **Mesuré le 2026-12-07** (API d'essai 5083 sur `pharmacie_test`, compte `video.titulaire`, 1 536 × 890, clair et sombre ; captures dans `C:\MesAtlassian\demo-tracodex\captures-revue-2026-12-07`) : synthèse, affluence, par vendeur, remises et dons, durées, clôtures, patients bénéficiaires, historique du patient et fenêtre de l'ordonnance : aucun défilement de page ni horizontal ; aucune ligne de journal avant l'ouverture de « Patients bénéficiaires » ; Échap ferme l'ordonnance, filigrane « Vente · n° · employé ». **Pas mesuré** : 1 366 × 768 ; durées à la caisse avec un poste à l'horloge décalée (aucune durée dans `pharmacie_test`) ; la fenêtre de l'ordonnance dépasse le bas de l'écran à 100 % (non corrigé).
- **Points mineurs de la revue, traités le 2026-12-07** : échéance du filet comparée à l'horloge de la base ; alerte de refus interrompu avec son propre texte (file des ordonnances, journal) ; « Avec la famille » depuis un ayant droit (famille de son assuré principal) ; tests `RemisesDonsTests` (commentaire rectifié) et `HistoriquePatientTests` (« rien n'est lu » vérifié) ; la retenue gardée dans la branche « non enregistré » fait partie du 221. **Fenêtre de l'ordonnance d'une vente** bornée à l'écran : mesurée à 1 536 × 890 et 1 366 × 768, clair et sombre, photo à 100 %, agrandie et pivotée : aucun dépassement, « Fermer » et les outils toujours visibles, seule la photo défile.
- **Suites du 2026-12-07 (non commitées)** : central sans réponse pendant un refus Qarib : retenue et raison gardées, message dédié (plus de refus perdu dans ce cas ; contrepartie : ordonnance bloquée 10 minutes au plus si le central est muet) ; médecin, date et n° d'ordonnance masqués sans le droit du registre pour une vente qui contient un produit sous registre ; test sur base de l'activité par caissier (liste du filtre « caissier » des patients bénéficiaires).
- **Rapports et bandeau du bas, 2026-12-07 (non commité)** : les 12 rubriques des Rapports ne défilent plus, sur six périodes, à 1 366 × 768 et à 1 536 × 890, clair et sombre ; Affluence réorganisée (titre et filtres sur une ligne, note repliée, trois jours visibles au lieu d'un à 1 366 × 768) ; la place du bandeau du bas (« Synchronisation en attente », bascule) est réservée sous la page, il ne couvre plus rien ; les six écrans qui défilaient alors avec le bandeau sont corrigés (Risques, Pilotage Qarib, Imprimantes, Mon offre, Sauvegardes, Synchronisation). Mesuré à 0 px sur 55 écrans et sur les Rapports, aux deux tailles, clair et sombre, avec et sans bandeau. **Non mesuré** : les autres rubriques de chaque écran hors Rapports, le bandeau de bascule, un bandeau sur deux lignes. Puces « 7 jours » et « 30 jours » retirées des rapports (décision du titulaire, 2026-12-07) : non regardé à l'écran, le poste du titulaire tenait l'exécutable. **En attente** : mesure des autres rubriques de chaque écran (« go rubriques », à faire quand le poste du titulaire est fermé) ; chèques à remettre en tableau paginé et filtré : codé et testé le 2026-12-07 (non commité), écran mesuré (0 px aux deux tailles, clair et sombre). Campagne des rubriques faite le 2026-12-07 (détail dans la charte graphique) : quatre rubriques corrigées, 0 px avec et sans bandeau ; campagne complète rejouée ensuite (70 à 75 rubriques, deux tailles, clair et sombre, avec et sans bandeau) : un seul défaut, Bordereaux Chifa › Ventes à déposer à 1 366 × 768 (4 px sans bandeau, 32 px avec), corrigé et remesuré à 0 px ; « Saisir un mouvement » : référence et bouton « Enregistrer » sur une ligne. Reste non vérifié : bandeau de bascule, bandeau sur deux lignes, fin réelle du délai d'attente du serveur (3 minutes), remise de chèques rejouée après la refonte du tableau.
- **Reste de la revue** : durées à la caisse avec un poste à l'horloge décalée non essayées ; refus Qarib non essayé en réel avec un serveur central ; question ouverte du titulaire sur les puces « Semaine / 7 jours » et « Mois / 30 jours » des rapports (message reçu incomplet).

**Tracodex Qarib, ordonnance et réservation, vagues 1 à 3 (2026-12-04 et 2026-12-05, non commité)** : Q1, L1, W1 (vague 1) ; Q2 (relais, script patient 003), C4 (scripts centraux 091 et 092 passés sur `pharmacie_cloud_dev`), E1+E3 (écrans du poste), routes locales du poste (proposition, compléments, activation) ; miroir central 002 régénéré ; init regroupé dans `database/init/officine|cloud|qarib` (+ `00_creer_base_qarib.ps1`). Tout coupé par défaut. **Vague 3 faite le 2026-12-05** (script central 093 ; C5 : relais du central vers le service patient, inactif sans adresse configurée, et 18 routes du poste `/api/v1/patients/*` ; C7 : écrans de l'éditeur ; W2 : application web, écarts d'états et de codes d'erreur alignés). **Reste** : vague 4 (C6 si non couvert), E2 (retrait par code à la caisse et accusé d'effacement au poste), audit A1 ; liste des officines avec leurs clés à pousser vers le service patient ; charte Qarib v1 à publier. **À vérifier** : couper l'interrupteur efface les 5 cases (à relever à chaque réouverture) ; le menu latéral est désormais sur `/vitrine` ; pas de liste des dossiers côté éditeur ; les versions passées de la charte ne sont pas relisibles ; activation lente : « code déjà utilisé » au second essai ; textes arabes et anglais et avis du juriste ; les 72 échecs anciens de `Pharma.Vitrine.Tests`. **Décidé le 2026-12-04** : écarts C4 et valeurs Q2 validés (3 en cours, 10 par jour, 30 j) ; **à coder** : annoncer au central la suppression d'un compte inactif. **Décidé** : code d'activation 48 h, à usage unique (déjà codé). **À décider** : livraison des scripts central et Qarib à l'éditeur. **À vérifier** : test 080 (interrupteur vitrine ouvert sur `pharmacie_cloud_dev`), 72 échecs anciens de `Pharma.Vitrine.Tests`, catalogue pour un pharmacien sans droit stock, rapprochement produit par clé (prix public), données d'essai Qarib laissées dans `pharmacie_test` (clé, journal d'ouverture).

**Lot du 2026-12-04 (captures, commité `0330e2b`, `a111db7`, `5d2a90a`, `95e0cd3`, non poussé)** : init du central, wilayas « code · nom » au poste et au central, registre (total de la pagination lu après la wilaya), écran Réseau d'officines sans défilement de page en 1 366 × 768 (panneau de résultats en cadre défilant, « Chercher » et produit choisi sur une rangée, libellé « Lieu souhaité (facultatif) », phrase complète en infobulle), `docs/fhir.md` sans nom tiers (architecture : tous réussis). Captures clair et sombre aux deux tailles : `C:\MesAtlassian\demo-tracodex\outils\captures\` (`wilayas-central-2026-12-04`, `wilayas-poste-2026-12-04`, `reseau-poste-2026-12-04`). **Données de démo ajoutées (accord « go données réseau », « go wilaya médecin démo »)** : au central `pharmacie_cloud_dev`, Pharmacie des Oliviers partage AMOXIMEX (12 boîtes) dans le réseau national (`donnees-reseau-oliviers.sql`, retour : supprimer les 2 lignes) ; sur `pharmacie_test`, Dr Soraya Idir en wilaya 09 · Blida ; sauvegardes avant écriture dans `demo-tracodex\outils\sauvegardes\`. **Reste** : wilaya « 09 · Blida » non encore vue à l'écran (lignes hors de la page capturée) ; pousser les 4 commits (titulaire).

**UX caisse, retour du relecteur, 2026-12-03/04 (« go UX caisse », « go fenêtre bascule », commité `0330e2b`)** : fond rouge léger + mention « Registre » sur les lignes de psychotrope ou stupéfiant (indicateur `SousRegistreLignes` de l'aperçu de vente) ; fenêtre de bascule qui bloque TOUT le poste sans serveur joignable, compte à rebours de 5 min, « appelez le responsable » à zéro, fermée seule au retour d'un serveur (remplace le bandeau « Serveur injoignable »). Tests : application 2 918, architecture 1 030, domaine 868, tous réussis. Mesuré et capturé en clair et sombre aux deux tailles le 2026-12-04 (`C:\MesAtlassian\demo-tracodex\outils\captures\ux-caisse-2026-12-03\`). **Reste** : essai d'une bascule réelle entre deux serveurs (seul « API arrêtée » essayé) ; recapture à 0:00 après la correction du point rouge du cercle (vérifiée par le style seulement) ; Registre : patient, médecin et n° d'ordonnance déjà affichés (colonne « Patient · médecin ou grossiste »).

**Configuration minimale du poste, 2026-12-02 (non commité)** : version WebView2 minimale 135.0.3179.45 contrôlée au démarrage, réglage « Désactiver l'accélération graphique » par poste, page docs/configuration-minimale-poste.md. Mesuré : écran 0 px de défilement à 1 536 × 890 et 1 366 × 768, clair et sombre (captures `essai-v28-captures6-12-02-config-poste`) ; mémoire en caisse 0,6 à 0,75 Go. **À VÉRIFIER** : bloquer ou seulement avertir si la version est entre 86.0.616.0 et 135.0.3179.44 ; 4 Go de mémoire sur un vrai PC ; pic mémoire d'une journée complète ; `--disable-gpu` hors consignes Microsoft de production (accord du titulaire).

**Caisse, 2026-12-01 (non commité, à relire puis commiter par le titulaire)** : pastille « MC » violette (clair et sombre), part par ligne
en tiers payant CNAS ou CASNOS (organisme, patient, majoration, notes ; sommes = totaux, 10 % répartie aux plus forts restes ; FAE sur la
facture), correctifs de la revue du lot B à la caisse (bandeaux session et contrôle de démarrage au-dessus du panier, F5 qui ouvre sans
refermer, panneaux jamais vides, contrôle CHIFA hors du chemin critique et « indisponible », Échap sur les fenêtres « Contrôle CHIFA » et
« Nouveau patient », erreur propre à « Nouveau patient », ligne d'informations figée). Mesuré (0 px de défilement, 1 536 × 890 et
1 366 × 768, clair et sombre) : `C:\MesAtlassian\essai-v28-captures\2026-12-01-caisse-parts\`. Restent : note « exclu de la 10 % » non vue
à l'écran (aucun produit exclu en stock dans pharmacie_test). Décidé par le titulaire le 2026-12-01 (« ok recommandations caisse ») :
FAE non réparti par ligne ; parts affichées seulement en CNAS ou CASNOS (pas à la MDN tant qu'elle n'est pas confirmée) ; même violet
dans la fiche du patient ; bandeau « encaissement retardé (contrôle de démarrage) » au-dessus du panier ; facture de la copie STOCK.mdb
avec une quantité ou une durée négative ignorée et comptée.

Rien en cours de développement. Démonstration cloud : étapes 1 et 2 écrites, premier démarrage réel en attente de Docker (section 3).

**Commité en `dc13fb4`** (48 fichiers ; tests au vert : Domain 719, Application 1 822, Architecture 391, Cloud 159 + 1 ignoré,
Cloud.Web 54). Comptes rendus (hors git) : `docs/taches/2026-11-22-recette/recette.md`. Copie de travail de la revue
`C:\MesAtlassian\pharmaofficine-revue` et branche locale `correctifs-revue` **supprimées** (contenu vérifié identique à `dc13fb4`).

**Fait après `dc13fb4` (2026-11-22, commité en `2866bce`)** :
- Journal des écrans du central : `Cache-Control: no-cache, no-store` posé directement (valeur de l'anti-falsification) : plus
  d'avertissement « Cache-Control / Pragma remplacés » à chaque page (vérifié : 0 après le correctif, un par page avant) ; Cloud.Web 54/54.
- **Ordres à distance vérifiés de bout en bout** (central 5090 + API de `pharmacie_test` sur 5081 + écrans) : code de rattachement
  généré par le poste via le central, rattachement, droit « ordres » accordé depuis le poste, « Essai de liaison » envoyé par le
  titulaire, relevé et appliqué par l'officine 8 s après, résultat remonté (« Appliqué ») ; page sans défilement à 1 366 × 768 ;
  « Durée d'affichage » mesurée (1 à 7 jours, relative à l'heure de l'envoi, aucune heure fixe). `pharmacie_test` : lots 186 à 194
  envoyés et accusés.
- **Poste** : 54 écrans en connexion vendeur (refus clairs, aucun défilement ni erreur) ; 54 écrans en thème sombre (fond sombre
  partout, aucune erreur, lisible sur accueil, caisse, stock) ; ligne « Durée du traitement (jours, obligatoire) » vue avec un
  psychotrope au panier : libellé et champ sur une ligne, alignés, champ obligatoire en rouge.
- Test instable `TicketRouleauTests` : **non reproduit** (6 passages de la suite d'architecture sans échec) ; aucune correction
  faite sans cause établie. Piste non prouvée : `PolicesPdfForceesTests` réinitialise les polices globales de PDFsharp (collection
  déjà non parallèle).

**Correctifs de la revue de code du 2026-11-22 (commités en `dc13fb4`)**, faits dans une copie de travail séparée (supprimée
depuis) puis reportés dans `develop` ; script central 041 passé sur
`pharmacie_cloud_dev` (sauvegarde avant 041 dans `C:\MesAtlassian\sauvegardes-bd`) :
- caisse : monnaie au renvoi d'une vente déjà encaissée calculée sans la part payée par l'avoir (corrigé, test) ;
- import de comptes : transmission bornée à 45 s au total, la liste des mots de passe s'affiche toujours (test) ; adresses `.invalid`
  ni envoyées ni comptées en échec ni notées (test) ; empreintes BCrypt 2 à la fois ;
- écrans du central : une coupure réseau sur le signal d'activité ne déconnecte plus (seule une session refusée termine) ;
- caisse : wilaya du médecin, fiche relue avant l'enregistrement (plus d'écrasement), liste remise à la fiche après un refus,
  un seul chargement des wilayas ; panneau d'annulation sans `async void` ;
- script central **041** `041_delai_provisoire_comptes_anterieurs.sql` (délai de grâce des mots de passe provisoires antérieurs au 040) ;
- tests d'architecture rendus indépendants du poste (`appsettings.Development.json` absent, fins de ligne CRLF).
**Suite de la revue (2026-11-22, commitée en `dc13fb4`)** :
- sécurité : `/api/psychotropes/*` et `/api/substitution/*` exigent la connexion (étaient ouvertes sans jeton, 500 au lieu de 401) ;
  test d'architecture `RoutesProtegeesTests` (toute route gardée, liste fermée des routes publiques) ;
- synchronisation : accusé JSON du central pour « autre contenu » (retour en arrière enfin détecté au dépôt), ordres du central
  traités un à la fois (plus de double exécution ni d'ordre « refusé » mais appliqué), renouvellement du certificat non bloquant,
  voie descendante bornée par le central (1 000 éléments, 768 Kio écrits) et éléments écartés signalés, ancien client HTTP libéré
  après 30 min.
- Derniers points de la revue, corrigés aussi : certificat client vérifié une seule fois par appel et corps des lots lu une seule
  fois au central ; lecture SQL contrôlée dans `DepotCentral` (réponse vide : journal de sécurité et 503 au lieu d'un 500 sans trace).
**Recette du 2026-11-22** (API 5081 sur `pharmacie_test`, poste piloté, écrans du central en mode « codes dans un fichier ») :
172 routes GET sans erreur 500 ; 17 scénarios de caisse conformes (dont le correctif de la monnaie avec avoir) ; 54 écrans du poste
et 21 écrans du central sans défilement ni erreur ; import CSV, contact gardé, inactivité et coupure réseau vérifiés en réel.
**Documentation** : [diagrammes-sequence.md](diagrammes-sequence.md) (composants, déploiement, vente, activation, passage de
synchronisation, retour en arrière, ordres, connexion au central, workflow entre officines, cycle de vie d'un changement) ;
[architecture.md](architecture.md) (section Déploiement) ; page explicative privée de la synchronisation (lien donné en séance).
Le test SQL du 040 n'est valable que sur une base neuve (il compte toutes les lignes d'inactivité du journal) : il échoue sur
`pharmacie_cloud_dev`, il passe sur les bases jetables.

## 2. Fait et commité les 2026-11-21 (soir) et 2026-11-22

- `c3b8532`, `98fbae7` : tuiles navigables du poste et du central, aide fermée au clic extérieur, thème du central sans bouton,
  Reprise étape 5 sans défilement.
- `076df06` : **codes de second facteur par Gmail** (S7.6, script central 037) : écran « Envoi des codes », « SMS » seul refusé sans
  fournisseur, e-mail d'essai (mot de passe enregistré envoyé seulement au serveur enregistré, serveur contrôlé, refus 535 reconnu),
  console `--envoi-codes` (amorçage en production) et `--contact-compte` ; en développement, code dans le fichier ET par e-mail.
  **Reste S7.2/S7.3** (038, local 160) : remise à zéro d'un mot de passe par l'éditeur, retrait d'un rattachement par le titulaire,
  message aux postes (un nouveau remplace le précédent). **Création d'un compte à l'écran** (039). Saisie gardée après un refus
  ([charte-graphique.md](charte-graphique.md) « Erreurs de saisie »). Journal en fichiers partagé (API locale, API et écrans du
  central ; section `Journaux` de chaque `appsettings.json`). Envoi réel par Gmail essayé avec succès (e-mail d'essai et codes).
- `2902442` : tableau des comptes élargi et pleine hauteur (`ecrans.js` ne retranche plus les colonnes voisines).
- `3a79e77` : **script central 040** : import CSV de comptes (écran et console `--creer-comptes`, un seul code, tout ou rien,
  200 lignes), identifiant envoyé par e-mail et mot de passe jamais par e-mail (SMS si fournisseur, sinon à transmettre à la main),
  durée de vie des mots de passe provisoires réglable (1 à 30 jours) et « Régénérer le mot de passe », déconnexion après inactivité
  réglable par rôle (un utilisateur actif n'est jamais déconnecté, bandeau « Rester connecté »), jeton anti-falsification exigé sur
  toutes les actions, envoi indépendant du navigateur (délai propre de 30 s), navigateur ouvert sur la page de connexion depuis
  Visual Studio.
- Tests au dernier passage : Domain 718, Application 1 816, Architecture 386, Cloud 145 (+ 1 ignoré), Cloud.Web 52 ; SQL 030 à 040
  et 160 réussis.

## 2 ter. À faire en premier (point du 2026-11-22, 03:30)

Commités depuis `3a79e77` : `141f058` (7 points de la revue du central, adresses `.invalid` jamais envoyées, tableau des comptes et
aperçu d'import, wilaya du médecin à la caisse) et `d429b90` (montant reçu obligatoire en espèces). **À pousser** par l'utilisateur :
les 11 commits listés en tête de ce fichier (constaté le 2026-11-22 au soir, `origin/develop..develop`).

**Vérifiés le 2026-11-22 (recette, détail dans docs/taches/2026-11-22-recette/recette.md)** : bandeau « Rester connecté » et
déconnexion après inactivité ; liste des mots de passe provisoires après un vrai import CSV ; formulaire contact gardé après un
refus (e-mail et téléphone gardés, code vidé) ; wilaya enregistrée depuis la caisse (fiche relue, rien d'autre écrasé). Les points
correspondants ci-dessous sont faits.

**Mesures et essais non faits**
- Caisse : liste de la wilaya remise à la fiche après un refus (correctif 3 de la revue) : refus non provoqué à l'écran.
- « Comptes » garde la page de la liste après un refus : essayé en page 1 seulement (moins de 20 comptes).
- Parcours du 15/11 : tous rejoués par l'API le 2026-11-22 (voir plus bas) ; à l'écran, seuls le balayage et les points listés.

**Corrigés le 2026-11-22 (commités en `c8578af`)**
- Déconnexion par inactivité notée « deconnexion » au journal des accès du central : **script central 042** ; la base retient
  « inactivite » seulement si elle constate l'inactivité (30 s de tolérance), même notation que la fermeture par la base
  (`session_expiree / inactivite`) ; écrans : repli sur l'ancienne fonction si le 042 manque.
- Refus de droit avec le code (« chifa.bordereaux », « prix.modifier ») au lieu du libellé : libellé lu dans la table `permission`
  (`LibelleAsync`) ; cause trouvée en recette : l'enveloppe `PermissionsComptoir` ne transmettait pas la méthode et retombait sur la
  valeur par défaut de l'interface ; test d'architecture : l'enveloppe implémente chaque méthode du service de droits.

**Parcours du 15/11 rejoués par l'API le 2026-11-22** (`pharmacie_test`, sauvegarde `…_avant_parcours_…`) :
- P1 réception à l'aveugle avec écart : OK (comptage assistant, facture refusée à l'assistant sans le droit « Modifier un prix de
  vente » — règle du 15/11, `f27061d` — saisie par le titulaire, écart signalé sans entrée en stock, décision refusée à
  l'assistant, validée par le titulaire, dette +5 390, stock = 20 comptés).
- P2 retour fournisseur : OK (3 boîtes identifiées, stock 20 → 17, envoi, avoir 735 déduit de la dette).
- P3 règlements grossistes : OK (imputation > montant refusée, 500 imputés, chèque sans banque refusé, montant négatif refusé).
- P6 relève et clôture : OK (relève refusée au vendeur, relève du titulaire avec écart, nouvelle session, clôture).
- P10 masquage (vendeur) : OK par l'API (prix d'achat et dette grossiste : 403) ; l'assistant voit la dette (droit de régler).
- P11 recherche au comptoir : OK (« amoxiciline » trouve AMOXICILLINE ; recherche par indication « toux »).
- **Rejoués ensuite avec l'accord de l'utilisateur** (« go parcours démo », « go parcours 9 » ; sauvegarde `…_avant_parcours_demo_…`) :
  - P4 factures clients : OK (facture patient + PDF, rejet et levée avec motif obligatoire, avoir avec motif obligatoire : reste
    150 → 130 sur une vente à crédit, PDF de l'avoir ; facture organisme = parts organisme, soldée par le versement sur la banque).
  - P8 trésorerie et financements : OK (transfert vers le même compte refusé, dépôt et retrait au centime, dépense ; prêt : banque
    suivie OU autre prêteur, pas les deux ; échéancier contrôlé et enregistré ; n°2 avant n°1 refusée ; sans banque refusée ;
    n°1 payée : banque −4 050, reste dû 8 000).
  - P7 inventaire d'un rayon : OK (à l'aveugle, compte négatif refusé, fin refusée tant qu'un lot n'est pas compté, −1 corrigé
    seul, +5 à valider, validation refusée au vendeur, acceptée par le titulaire).
  - P9 code comptoir : OK, 17/17, avec un employé d'essai (aucun code existant touché) : mot de passe provisoire sans droit,
    code trop simple refusé, relève autorisée par le code d'un collègue, code faux refusé, connexion par code limitée au comptoir.
- Données créées (P4 à P9) : factures F-2026-0027 (avoir AV-2026-0009), F-2026-0028 (organisme 1, soldée), F-2026-0029 (avoir
  AV-2026-0010, reste 130) ; transferts coffre ↔ BNA recette (1 000 et 300), dépense de 150 DA (catégorie « loyer »), versement
  d'organisme 1 436 DA ; prêt n° 6 PRET-REC3-134638 (12 000 DA, échéance 1 payée) ; inventaire n° 24 (ESSAI-045 11 → 10,
  REC3-L133956 17 → 22) ; employé `essai.code134919` (id 13, **désactivé**) ; sessions de caisse 40551 et 40552 (écart 0).
- Données créées : réception 166 (BL-REC3-133956, facture F-REC3-133956, lot REC3-L133956), retour R-000008, règlement 500 DA,
  comptage 6 annulé, sessions 40549 et 40550 (écarts d'essai −60 / +60), vente T-005944 annulée.

**À corriger ou à décider**
- Test instable `TicketRouleauTests.Hauteur_selon_le_contenu_sans_saut_de_page` : 1 échec en suite complète le 2026-11-22 matin,
  non reproduit ensuite (6 passages) ; à surveiller, relever le message exact au prochain échec.
- [x] Montant reçu obligatoire en espèces : **exigé aussi par le serveur** (« go montant API », 2026-11-22, commité) :
  `Reglement.RecuVerifie`, refus « Saisissez le montant reçu en espèces. » (champ `montant_recu`) ; tests Domain 720 et
  Application 1 823 au vert.
- [x] Caractère NUL dans un message aux postes : refusé par l'écran et le poste ; **refus par PostgreSQL vérifié le 2026-11-22**
  (« go NUL », `pharmacie_cloud_dev`, lecture seule, transaction annulée, paramètres Npgsql comme les écrans) : `\u0000` dans
  le JSON → 22P05 « séquence d'échappement Unicode non supportée » ; NUL brut en paramètre texte ou jsonb → 22021 « séquence
  d'octets invalide pour l'encodage UTF8 : 0x00 » ; témoin accepté, U+0001 → statut `texte`. Le NUL n'atteint donc jamais
  `cloud_message_poste_controle` : c'est une **erreur** PostgreSQL (pas un statut de refus) ; sans effet tant que l'écran le
  refuse avant (aucune ligne écrite).
- [x] **2e serveur en local (2026-11-22) : installé, basculé puis RETIRÉ le même jour** (« go retrait 2e serveur » : API 5082 et
  instance 5433 arrêtées, rôle `pharma_replication` supprimé, aucun slot, dossiers supprimés ; poste sur l'API 5082 jamais essayé).
  Toutes les actions dans [second-serveur-local.md](second-serveur-local.md). Historique : copie répliquée en lecture seule sur le port **5433** (dossier
  `C:\MesAtlassian\pg-second-serveur`, démarrée par `pg_ctl`, sans service Windows, écoute sur `localhost` seulement), slot
  `second_serveur` sur le 5432, rôle `pharma_replication` (mot de passe tiré au sort, seulement dans
  `C:\MesAtlassian\pg-second-serveur-secret\pgpass.conf`, réservé au compte Windows). Aucun redémarrage du 5432 (`wal_level`
  déjà `replica`, `pg_hba.conf` déjà ouvert à la réplication locale). Vérifié : copie en lecture seule, mêmes ventes des deux côtés.
  **Non fait, faute du mot de passe `postgres`** : limite `max_slot_wal_keep_size = 20GB` (reste `-1`) et `GRANT pg_monitor TO
  pharma_app` (retard illisible à l'écran « 2e serveur ») ; commandes prêtes dans `second-serveur-local-principal.sql` (dossier
  temporaire de la session). **Si le 5433 est arrêté durablement : supprimer le slot** (`SELECT pg_drop_replication_slot('second_serveur')`),
  sinon les journaux s'accumulent sans limite sur le 5432. Limites du local : l'API refuse de démarrer sur une copie (seulement
  après bascule) ; le contrôle « jamais deux principaux » n'est pas essayable sur un seul PC (`SecondServeur:AutreServeur` ne
  change que l'adresse).
  **Bascule faite le 2026-11-22 (« go bascule »)** : copie promue (`pg_ctl promote`, timeline 2, dernière transaction reçue
  14:24:33), slot `second_serveur` supprimé sur le 5432 (plus aucun journal retenu). L'ancien principal (5432) n'a **pas** été
  arrêté (il porte toutes les bases de développement) : les deux bases divergent, sans risque (dossiers séparés, aucun poste
  relié au 5082). Dans la **copie seulement** : envoi au central coupé (`sync_parametre.active = false`), SMTP et modem vidés
  (`parametre_notification`) pour ne rien envoyer en double. **API 5082** lancée hors Visual Studio depuis une copie de la sortie de compilation
  (`C:\MesAtlassian\pg-second-serveur-api\bin`, pour ne plus bloquer la compilation ; à recopier pour une nouvelle version) (`dotnet Tracodex.Api.dll`,
  variables d'environnement : base 5433, racine des données, GED, journaux et Chifa dans `C:\MesAtlassian\pg-second-serveur-api`) :
  `/api/healthcheck` 200, « Serveur ADH déclaré principal », aucun avertissement au journal, journal de l'API principale non touché.
  Non essayé : bascule d'un poste par le bandeau « Serveur injoignable » (`AdresseApiSecours`), `remettre-en-second.ps1`.
  **Retrait fait** le 2026-11-22 (voir [second-serveur-local.md](second-serveur-local.md) § 11).
- Droits inattendus de `pharma_app` sur le PostgreSQL de développement : CREATEROLE, CREATEDB, REPLICATION (aucun script du dépôt
  ne les donne, origine inconnue) ; à décider (retrait par `postgres`).
- Bases jetables à supprimer par l'utilisateur (suppression refusée à l'assistant) : `pharmacie_jetable_m4_*` (3),
  `pharmacie_jetable_rejeu_*` (3), `pharmacie_jetable_sugg_*` (2), `pharmacie_cloud_jetable_m11_*` (10) et
  `pharmacie_cloud_jetable_s71_*` (5) laissées par des tests ; à décider : `pharmacie_essai_restauration*`, `pharmacie_recette_*`.
- Hébergement du serveur central **[À CONFIRMER]** : hébergeur, Windows ou Linux, service (aucun service Windows dans le code),
  exposition des ports 5090 (API centrale) et 5094 (écrans) ; marqué ainsi dans mise-en-production.md et diagrammes-sequence.md.
- Données de recette du 2026-11-22 dans `pharmacie_test` : ventes T-005942 et T-005943 (annulées), sessions de caisse 40547 et
  40548 du poste `RECETTE-ESSAI` (clôturées, écart 0), médecin n° 111 « ESSAI RECETTE Médecin ». À garder ou à retirer (décision
  de l'utilisateur).
- SMS : aucun fournisseur (codes, mots de passe provisoires) ; alertes de refus de connexion en série.
- Rappel : le script central 038 a été passé sans sauvegarde juste avant (sauvegarde « après 038 » faite ensuite).

**Comptes de développement du central** (`pharmacie_cloud_dev`, jamais livrés) : `editeur.dev`, `titulaire.dev` (e-mail du
titulaire), `editeur.mesure` (`mesure@exemple.invalid`, codes dans le fichier seulement, pour les mesures), `01540`, `12345`.
Comptes de la recette du 2026-11-22, **désactivés** : `editeur.recette`, `recette.import1` à `recette.import3`, `titulaire.recette`,
`titulaire.ordres` ; leurs rattachements à l'officine « Essai (pharmacie_test) » **retirés** depuis le poste (reste rattaché :
`titulaire.dev`). Réglage d'inactivité remis à 15 / 30 minutes.

## 2 bis. Fait et commité le 2026-11-21 (`f71a011` à `20c1ecf`)

- **Retour d'une vente régularisée « rendu au patient »** (script 159, décision du titulaire « Régularisation ok ») : retenue au prorata
  de ce qui a déjà été rendu au patient pour les boîtes rapportées, prise sur le remboursement ; si elle dépasse, le reste devient
  une dette (relevé, journal, alerte « Patient prévenu ») ; puis la règle 158 sur ce qui reste à rendre. Script 159 passé deux fois
  sur `pharmacie_dev` et `pharmacie_test` après sauvegarde, test SQL réussi sur les deux ; `002_tables_miroir.sql` repassé sur
  `pharmacie_cloud_dev`. Écran mesuré (vente T-005928 de `pharmacie_test`) : 0 px à 1 366 × 768 et 1 536 × 890, clair et sombre.
  À confirmer par le titulaire : annulation après un retour avec dette ajoutée (dette laissée due) ; « à rendre » pas encore remis
  par le tiroir (retenue sur tout le montant) ; journal fiscal à montrer au comptable.
- **Écrans du central (S7.1)** : défaut corrigé — la CSP `base-uri 'none'` faisait ignorer `<base href="/">` (feuille de style,
  script et logo en 404 sur les pages `/officines/…`, rubrique « Lots reçus » défilant de 532 px) → `base-uri 'self'`, test ajouté ;
  19 pages mesurées à 0 px aux deux tailles, clair et sombre (compte `editeur.dev`, mot de passe changé le 2026-11-21, transmis au
  titulaire dans la conversation).
- **Écrans du titulaire au central (S7.2a, côté central seulement ; le poste ne change pas)** : script central **032**
  (`compte_officine.droits`, `code_rattachement`, rattachement, tableau de bord en totaux, journal des accès de l'officine), console
  `--creer-compte-titulaire` / `--code-rattachement`, écrans `/mes-officines`, `/rattacher`, `/mes-officines/{officine}`,
  `/mes-officines/{officine}/journal`, compte `titulaire.dev` dans `preparer_central_vs.ps1`. Script central 032 passé sur
  `pharmacie_cloud_dev` ; quatre écrans mesurés à 0 px (1 366 × 768 et 1 536 × 890, clair et sombre).
  Tests sur bases jetables (supprimées) : SQL 030 à 032, Pharma.Cloud.Web.Tests, ComptesDistantsConsoleTests, rejeu des scripts centraux.
- **Barre d'état : liaisons avec le serveur central et le 2e serveur** (demande du titulaire « 7 quand le cloud est déployé sinon
  rien », « pareil pour 2e serveur ») : un élément seulement en anomalie (« Central : en attente (2 h 05) », « Central : erreur
  d'envoi », « 2e serveur : décroché »…), rien si la liaison n'est pas en place ou à jour ; route `GET /api/synchronisation/etat-poste`
  (tout employé connecté, sans donnée sensible, gardée 30 s) ; lien vers l'écran pour qui y a droit. Aucun script. Barre mesurée dans
  le cas le plus chargé (5 éléments) : une ligne à 1 366 × 768 et 1 536 × 890, clair et sombre (page de mesure, pas l'application lancée).
  À voir sur un poste relié à un vrai central et avec un vrai 2e serveur ; à confirmer par le titulaire : seuils repris de la supervision
  (attention au seuil du bandeau, anormal au seuil d'alerte de retard).
- **Barre d'état : éléments fixes et pastilles** (maquette validée « ok maquette », 2026-11-21) : fixes (Connecté, poste · vendeur,
  date et heure, version en infobulle) ; pastilles seulement s'il y a une information, cliquables selon les droits ; regroupement
  « À traiter (N) ▾ » dès qu'une anomalie s'affiche (au plus 4 anomalies visibles) ; route `GET /api/etat-poste/compteurs` (tout
  employé connecté, compteurs filtrés par les droits, gardée 30 s). Aucun script. Mesurée sur page de mesure (vrai app.css, Poppins) :
  une ligne à 1 366 × 768 et 1 536 × 890, clair et sombre. **Non faites** (pas de source fiable) : « Mise à jour disponible » ;
  « Imprimante injoignable » en direct (seul l'échec d'envoi d'un ticket est signalé). Mesurée aussi dans l'application lancée
  (`pharmacie_test`, titulaire et vendeur) : 0 px ; à confirmer
  par le titulaire : regroupement dès une seule anomalie même pour 1 pastille grise, seuil de 4 anomalies visibles, déconnexion
  gardée quand le serveur est injoignable, libellés « 5 volets Chifa » et « 12 Chifa à déposer » en deux pastilles.
- **Mesures** (charte, « Mesures du 2026-11-21 ») : fenêtre « Changement d'utilisateur impossible » de la Caisse (serveur arrêté),
  0 px, panier gardé par « Rester sur la vente ».
- Compilation : 0 erreur, 0 avertissement ; tests : 2 936 réussis, 1 ignoré (déjà ignoré), 0 échec (avant S7.4).

## 3. Ensuite

- [ ] **Push** des commits locaux par le titulaire : 3 commits en attente au 2026-11-28 (`43ececd`, `db9e0ac`, `2f64054`).
- [ ] **Port 5432 du poste de développement** (par le titulaire, PowerShell administrateur) : `listen_addresses = 'localhost'` dans
      `C:\Program Files\PostgreSQL\18\data\postgresql.conf` (copie `postgresql.conf.avant-localhost` gardée), puis `Restart-Service postgresql-x64-18`,
      Visual Studio arrêté avant. Constat du 2026-11-18 : écoute sur toutes les adresses, `pg_hba.conf` limité à 127.0.0.1 et ::1, aucune règle de pare-feu.
- [ ] **Décisions du titulaire du 2026-11-19, à réaliser** (sur « go ») :
  - [x] **vérifié le 2026-11-20 : conforme (mot de passe seul), doc alignée** — nouvelle époque de synchronisation : **ressaisie du
    mot de passe du titulaire seule**, pas de code SMS ni e-mail ;
  - [x] **fait le 2026-11-20 (script central 026 : `cloud_table_miroir.archive_remplacee` faux pour les deux tables)** — archive du central (`ligne_remplacee`) : **exclure** `alerte` et `alerte_surveillance` (tables recalculées au démarrage) ;
  - [x] **fait le 2026-11-20 (gardes dans 010 et 013 à 017 ; test `RejeuScriptsCentrauxTests`)** — rejeu des scripts du central : **protéger** `cloud_descendants` (010 → 011) et `cloud_creer_ordre` (013 → 018) comme les autres fonctions ;
  - [x] **fait le 2026-11-20 (produit choisi par la recherche du comptoir sans `stock.consulter`, lien dans la colonne de la Caisse ;
    captures de la Caisse faites le 2026-11-20 : 0 px à 1 366 × 768 et 1 536 × 890, clair et sombre ; essai dans le poste le 2026-11-20 avec un compte qui n'a que `caisse.vendre`,
    sur une copie jetable supprimée ensuite : menu Patients et lien de la Caisse visibles, produit trouvé, `GET /api/produits` refusé)** — **Patients en attente dans le menu** pour un employé qui n'a que `caisse.vendre` (en plus de la fenêtre de la Caisse) ;
  - [x] **fait le 2026-11-20 (script central 027, F8 étape 4)** — départ d'une officine : **effacer aussi les éléments techniques** (époques, chargements, éléments descendants, ordres,
    anomalies d'intégrité), dans le même effacement que les données, donc **jamais avant la fin de la conservation de 10 ans (script central 135, 2026-12-13 ; 6 ans avant)**
    après le départ (étape 7.8 : 6 ans minimum, refus en dessous ; précision du titulaire du 2026-11-19) ; **garder** la fiche,
    les certificats révoqués et les journaux (preuves) ;
  - [x] **fait le 2026-11-20 (script central 028)** — `cloud_effacer_famille` **étendu à `ligne_remplacee`** (famille décochée retirée aussi des lignes archivées) ;
  - [x] **fait le 2026-11-20 (zip chiffré AES-256 au format WinZip AE-2 par la bibliothèque SharpZipLib 1.4.2, licence MIT ;
    mot de passe de 24 caractères tiré au sort, affiché une seule fois, écrit nulle part ; aucune copie en clair sur le disque ;
    empreinte SHA-256 de l'archive chiffrée au journal des départs et sur l'accusé de réception ; F8 à jour ; tests
    `DepartArchiveChiffreeTests` ; ouverture avec 7-Zip sur un poste réel à constater)** — zip chiffré de l'archive de départ ;
  - [x] **fait le 2026-11-20 (option `--email` de `--depart-officine`, compte SMTP de l'éditeur en variables `PHARMA_CLOUD_SMTP_*`,
    TLS obligatoire, MailKit ; adresse non enregistrée, masquée au journal des départs ; échec non bloquant ; affichage unique gardé ;
    tests `DepartEnvoiMotDePasseTests` ; compte SMTP de l'éditeur à créer et premier envoi réel à essayer)** — mot de passe de
    l'archive de départ envoyé par e-mail au titulaire ; règle des deux canaux : si un jour l'archive part par un lien envoyé par
    e-mail, le mot de passe ne part plus par e-mail ;
  - [ ] **restant : mot de passe de l'archive de départ par SMS** (aucun fournisseur SMS choisi pour le serveur central) ;
  - [ ] **restant : lien de téléchargement à durée limitée** (dans aucun lot ; d'ici là, remise en main propre sur clé USB) —
    remise de l'archive de départ **au choix du titulaire** : clé USB en main propre (possible) ou lien à durée limitée
    avec mot de passe envoyé par un autre canal ; **accusé de réception portant l'empreinte SHA-256** dans les deux cas (fait, F8) ;
  - [x] **fait le 2026-11-20 (voir la ligne « suggestions de saisie (2026-11-20) »)** — suggestions de saisie : **ne plus proposer les libellés de trésorerie saisis à la main** (risque de nom de client) ;
  - [x] **fait le 2026-11-20 (script 154 et init ; règle stricte et rattrapage, reprise, « Produits à classer » avec reclassement groupé,
    catégorie dans « Modifier un produit », DCI/dosage/forme facultatifs, TVA 19 % proposée (confirmée le 2026-11-20 ; reprise gardée telle quelle, confirmé le 2026-11-20), pastille Stock, rapports
    parapharmacie / prestations ; script 154 passé deux fois sur `pharmacie_dev` et `pharmacie_test` après sauvegarde
    vérifiée (0 produit rattrapé : la parapharmacie de démo était déjà classée), tests SQL 154 réussis sur les deux ; règle stricte
    corrigée pour une classe NULL ; mesures 0 px à 1 366 × 768 et 1 536 × 890, clair et sombre, captures regardées : Produits à
    classer, Version et catégories, Stock › Produits (pastille), Nouveau produit (catégorie parapharmacie), Rapports Jour, Semaine
    et Mois (répartition et retours clients passés dans leurs propres tuiles : la vue Mois défilait de 102 px à 1 366 × 768) ;
    Modifier un produit, fiche ouverte : 127 px à 1 366 × 768 (formulaire ouvert, toléré ; la catégorie partage la ligne de la
    contenance), 0 px à 1 536 × 890)** — parapharmacie distinguée dans le catalogue (V1) ;
  - démo : **démonstration cloud** (Dockerfile, docker-compose local, mode démo) — détail : [demo-cloud.md](demo-cloud.md) ;
    - [x] **étape 0 faite le 2026-11-20 : API utilisable sous Linux** (secrets locaux : DPAPI inchangé sous Windows, DataProtection
      ailleurs ; outils PostgreSQL sans `.exe` et cherchés dans le PATH ; racine des données `Donnees:Racine` ; polices PDF
      Liberation Sans embarquées hors Windows, licence OFL ; en-têtes de proxy seulement pour `ProxysConnus` ; build et tests
      réussis sous Windows, tests `ApiSousLinuxTests` ; **aucun démarrage réel sous Linux encore**) ;
    - [ ] étape 1 : Dockerfile de l'API et docker-compose local (API + PostgreSQL + volume des données, client PostgreSQL,
      ICU, `TZ=Africa/Algiers`) — **fichiers écrits le 2026-11-20** (`src/Pharma.Api/Dockerfile`, `.dockerignore`,
      `deploy/demo/` : compose, `.env.example`, script d'init ; tests `DemoCloudConteneurTests`, build et tests d'architecture
      réussis sous Windows) ; **reste : premier démarrage réel** après installation de Docker Desktop + WSL 2 (liste « À vérifier
      au premier démarrage » de [demo-cloud.md](demo-cloud.md)) ; comptes de démo : **choix A du titulaire le 2026-11-20**
      (base de démo construite comme les bases de développement : migrations puis données fictives ; séquence validée sur une
      base jetable, défaut du script 149 sur base neuve corrigé et repassé sur dev et test) ;
    - [ ] étape 2 : mode démo — **code et fichiers écrits le 2026-11-21** (réglage `Demo:Actif` faux par défaut, refus de démarrer
      sans le marqueur `base_demonstration` posé par le seul script d'init, mention « Démonstration — données fictives » au poste
      et sur la page mobile, filigrane des PDF, fonctions coupées en 422, adaptateurs SMS/e-mail/Chifa factices, comptes de démo
      au mot de passe figé, jeton 2 h, gabarit et service `reinit` de remise à zéro quotidienne, nomenclature importée par l'API
      puis 905 ; tests `ModeDemoTests` ; build et tests réussis sous Windows) ; **reste : premier démarrage réel** (Docker absent
      du poste ; liste « À vérifier au premier démarrage » de [demo-cloud.md](demo-cloud.md), étape 2) et validation par le
      titulaire des décisions listées dans [demo-cloud.md](demo-cloud.md) (droit de redistribuer la nomenclature si démo publique) ;
    - [ ] étape 3 : tests (démarrage du conteneur, PDF, sauvegarde et restauration dans le conteneur) ;
    - [x] étape 4 : documentation d'exploitation de la démo — **documentation écrite le 2026-11-29, non essayée en réel**
      ([demo-cloud-exploitation.md](demo-cloud-exploitation.md) ; écart relevé : commentaires « 5080 = port de l'API de
      développement » dépassés depuis le passage à 5081, signalés sans correction) ;
  - majorations Chifa : **« Garde » seule** pour l'instant ;
  - [x] **fait le 2026-11-20 (script 153 et seed de l'init : les six règles semées pour une base neuve ; commité le 2026-11-20 ; captures
    faites le 2026-11-20 : Administration › Psychotropes 0 px à 1536 × 890 et 1366 × 768, clair et sombre ; Caisse avec
    psychotrope 0 px à 1536 × 890 et à 1366 × 768, clair et sombre, bloc « Client et ordonnance » replié de lui-même ; corrigé :
    la bulle de la durée ne vient plus qu'à F12 (elle plaçait le curseur dans le bloc et empêchait le repli), durée listée dans
    « à compléter »)** — alertes psychotropes : règle 1 remplacée (patient servi alors qu'un psychotrope est encore en cours de traitement ; durée
    prescrite obligatoire), ordonnance réutilisée 1 fois sans limite de durée, plus de 2 boîtes ou plus de 28 jours,
    prescripteur inhabituel désactivé au départ (détail : [a-faire.md](a-faire.md), « Écrans de vente ») ; précisions du
    2026-11-20 : règle 1 sous un **nouveau code** `traitement_en_cours` (ancienne règle `patient_repete` gardée, désactivée),
    **valideur exigé** ; règle 2 : période réglable **ou « sans limite »** (valeur de départ : sans limite) ; bases existantes :
    nouvelles valeurs posées **seulement sur les règles jamais modifiées** par le titulaire ;
  - [x] **fait le 2026-11-20 (scripts centraux 026 à 028, gardes de rejeu de 004 à 022, F8 ; passés deux fois sur
    `pharmacie_cloud_dev` après sauvegarde vérifiée ; commité le 2026-11-20 ; zip chiffré fait le 2026-11-20, voir plus haut)** — central, précisions du 2026-11-20 : tables sans archive par une colonne réglable
    `cloud_table_miroir.archive_remplacee` ; alertes déjà archivées **gardées** ; au départ, `ordre_central_journal` **gardé**
    (lien technique vers les ordres retiré) ; effacés aussi : volume journalier, état et sceaux d'intégrité ; gardés : familles
    envoyées et codes d'activation ; archive de départ remise par lien : **zip chiffré** par mot de passe ;
  - [x] **fait le 2026-11-20 (Trésorerie : versement d'organisme seul proposé, libellés mis par le logiciel ; dépense et encaissement
    sans propositions ; transferts et versements de caisse sans libellé à taper ; rayons : 30 au plus ; Seuils par produit : 8 lignes
    à 1 366 × 768, 10 à 1 536 × 890, filtres à gauche, écart noté dans la charte ; 0 px, clair et sombre, captures regardées)** —
    suggestions de saisie (2026-11-20) : **proposer aussi** les libellés de versement d'organisme, transferts et versements de
    caisse ; **tous les rayons** proposés dès l'entrée dans le champ ; écran **Seuils par produit à revoir** (8 à 10 lignes
    visibles à 1366 × 768) ;
  - [x] **fait le 2026-11-20 (26 bases supprimées, aucune connexion ouverte ; `pharmacie_jetable_sugg_7086638f`, reste d'un essai des
    tests de suggestions, supprimée ensuite sur go du titulaire)** — bases : **supprimer les bases jetables seules** (`pharmacie_cloud_jetable_m11_1d7bbebb`, `pharmacie_jetable_m4_*`,
    `pharmacie_jetable_rejeu_*`), liste exacte montrée et validée avant suppression ; bases de recette gardées.
- [x] **S6.5, intégrité après restauration** : **terminé** le 2026-11-19 (S6.5.0 à S6.5.6 ; essai de bout en bout réussi). Restent
      hors lot : avis du comptable (§ 6) ; n° repris avant la détection : traité le 2026-11-19 (§ 31.10). Synthèse :
      [conception-synchronisation.md](conception-synchronisation.md) § 31.9.

## 4. Défauts d'écran

### Poste : attente du serveur au lancement (2026-12-02)

- Fait : chargeur « Connexion au serveur… » dans la page de connexion jusqu'à 3 minutes par défaut (2026-12-07, 90 s avant ; réglable), barre du bas sans « Serveur injoignable » pendant l'attente, « Ouvrir sans attendre », écoute de la caisse démarrée à l'ouverture ; tests et captures clair et sombre.
- Mesure du démarrage de l'API : 4 à 8 s sans débogueur ; les ~50 s sous Visual Studio venaient de 15 SMS tentés sur un modem absent (COM9) de `pharmacie_test` (51 exceptions par passe). Corrigé : première passe des notifications à 45 s, modem absent constaté une fois par passe.
- À décider (titulaire) : les 15 SMS bloqués et `modem_port = COM9` dans `pharmacie_test` ; `ConnectionStrings__Pharmacie` et `appsettings.Development.json` pointent sur `pharmacie_test`. À confirmer : lancement F5 sous Visual Studio après correction.

### Refonte des écrans du central (2026-12-02) : reste

- Fait (non commité) : lots 0 à 7 (navigation à 5 domaines, menus latéraux, socle CSS, tuiles groupées, onglets en pastilles, envoi des codes en rubriques, saisie gardée, contrôle 1 280 / 1 366 clair et sombre sans défilement).
- Fait ensuite (« go reste refonte ») : un seul composant pour le code (`ChampCode` partout, `DemandeCode` retiré) ; logique de `EntraideVotes` séparée du balisage (`EntraideVotes.razor.cs`, 596 → 467 lignes de balisage) ; libellés courts des tuiles de liaison ; essai réel de la saisie gardée (test de bout en bout sur base jetable : connexion, envoi des codes, création d'officine) ; comptes lisibles à côté du menu du domaine.
- Fait (« go filtres 089 ») : filtres des listes comptes, mon journal, journal d'une officine et envois Qarib (script central 089 passé sur pharmacie_cloud_dev ; tests SQL et C# verts).
- Non fait : découpage du balisage de `EntraideVotes` en composants par onglet (maintenance seule) ; filtres de la liste des comptes non repris quand on ouvre un compte (le lien du compte ne les garde pas).


- [x] **Écrans qui défilent à 1 366 × 768** (mesure du 2026-11-20 : 17 écrans de 1 à 195 px) : **corrigé le 2026-11-20, commité
      `d4dbe40`**, remesuré à 0 px à 1 366 × 768 (tous les écrans, toutes rubriques) et à 1 536 × 890, captures clair et sombre.
      Détail des corrections : charte graphique, « Campagne 1 366 × 768 du 2026-11-20 ». Nouvelles rubriques : Caisse et contrôle
      › « Chifa : délais et seuils », Notifications › « E-mail » et « SMS ».
- [x] **Fiche d'un prêt ouvert** (Financements › Prêts bancaires) : défilait de 77 à 226 px à 1 366 × 768. **Corrigé le 2026-11-21
      (« go 3 », commité `e93dc22`)** : cinq tuiles compactes sur une rangée, tableaux à 140 px au moins, onglets « Prêt et document »,
      « Employer l'argent » et saisie de l'échéancier dans un cadre défilant ; rien n'est retiré. Mesurée le 2026-11-21 : 0 px sur les
      quatre onglets, clair et sombre (charte graphique).
- [x] **Vente au changement d'utilisateur, serveur injoignable** : **corrigé le 2026-11-21 (commité `e93dc22`)** : plus aucun panier perdu
      en silence ; fenêtre bloquante « Réessayer » / « Rester sur la vente » (regles-metier.md « Aucun panier perdu en silence »).
      Essai serveur arrêté, mesure (0 px aux deux tailles) et captures clair et sombre faits le 2026-11-21.
- [x] **Facture et retour fournisseur laissés au changement d'utilisateur** : **fait le 2026-11-21 (commité `e93dc22`)**, décision du
      titulaire « fichier du poste » : `%LOCALAPPDATA%\PharmaOfficine\taches-laissees.dat`, chiffré DPAPI utilisateur, relu au
      démarrage, 7 jours au plus (regles-metier.md « Facture et retour fournisseur laissés »). **Reste : essai sur le poste**
      (facture en préparation, « ⇄ Changer », fermer et relancer le logiciel, le suivant reprend la facture).
- [x] Reprise de données et profils de reprise (super admin) : mesurés le 2026-11-21 (API lancée avec `SuperAdmin__Fichier`,
      compte `super.essai`) ; Reprise corrigée (55 px → 0 px à 1 366 × 768), commité `f399e6d`.
- [x] **Bulle « À renseigner » trop tôt** (2026-11-20, corrigé, commité `d4dbe40`, vérifié à l'écran) : porteur de l'ordonnance (curseur dans le nom à la coche),
      n° de facture et « motif sans n° » Chifa, motif du rattachement d'un volet, confirmation du mot de passe (Synchronisation) ;
      règle ajoutée à la charte graphique (« Bulle seulement après une tentative »).
- [x] **Aide de la caisse recouverte par l'écran** (2026-11-20, corrigé, commité `d4dbe40`, vérifié à l'écran) : `app.css`, colonne du menu au-dessus du
      contenu quand l'aide est ouverte. Seul cas : les autres aides sont dans le titre de l'écran.

### Défauts d'écran constatés le 2026-11-18

- [x] Caisse en tiers payant, avec produit et bandeau de lot, à 1366 × 768 : défilait de 164 px → 0 (bloc client replié de lui-même).
- [x] Liste de recherche de la caisse à 1366 × 768 : barre horizontale → liste sur toute la largeur de la ligne.
- [x] Surveillance à 1366 × 768 : menu de gauche 37 px → 0 (tiroir et produits sensibles dans « Pertes et vigilance »).
- [x] Emplacements à 1366 × 768 : « Zone » sous la liste des rayons → les cinq champs sur une ligne.
- [x] Contrôle interne › Pertes et vigilance › Par employé à 1366 × 768 : 33 px et barre horizontale → 0 (corrigé le 2026-11-18).
- [ ] **Données d'essai dans `pharmacie_test`** (2026-11-18, soir) : ventes en attente de 23:00 (1 produit, 2 412,50 DA) et 23:05
      (1 produit, 1 930,00 DA), créées par mes essais ; vente en attente de 22:12 (3 produits, 1 417,50 DA, titulaire),
      créée par mon essai en quittant la Caisse panier rempli ; une autre de 22:13 (2 produits, 782,50 DA, motif « Autre : test »),
      pas de mon fait (poste de Visual Studio encore ouvert sur mon API ?). Abandon sur accord seulement (l'abandon crée une anomalie).
- Rappel de la règle (précision du titulaire, 2026-11-18) : seuls les **écrans principaux** ne défilent jamais ; un formulaire ouvert peut faire défiler la page.

## 5. Décisions attendues du titulaire

- [x] **Rapprochement d'un volet après un retour en tiers payant** (décidé le 2026-11-21 : ajuster ; fait, script 157, commité `e93dc22`) : déduire les boîtes rendues dans la comparaison, ou refuser la régularisation d'une vente déjà rendue en partie (risque de double déduction : [a-faire.md](a-faire.md)).

- [x] **Recherche ailleurs sans partage (scripts centraux 076, 077 et 078, 2026-11-30)** : appartenance seule ; détection « sans réciprocité » retirée (077) ; décidé le 2026-11-30 (« ok recommandations ») et fait : charte version 2 sans l'article 2 point 7, sans nouvelle signature (078, passé sur `pharmacie_cloud_dev`) ; groupe du titulaire injoignable : dernière réponse gardée affichée avec son heure, seule une nouvelle recherche grisée ; message « Rejoignez un réseau depuis votre espace titulaire du serveur central. » ; recherches en échec gardées jusqu'à la fin de la journée (validé tel quel).
- [x] **Charte des réseaux, articles 5 et 9 (script central 079, 2026-11-30, « ok recommandations charte »)** : version 2 corrigée en place (aucune signature ni lecture de la version 2) : article 5 sans « consultation sans réciprocité » ; article 9 : nouvelle signature seulement pour une version qui ajoute une obligation ; 078 mis à jour pour une installation neuve ; passé sur `pharmacie_cloud_dev`. Message du groupe du titulaire : « Groupe du titulaire non actif : confirmez-le dans Administration › Réseau d’officines. »
- [x] **Équivalent en stock (script 202), décidé le 2026-12-01 (« ok recommandations équivalent »)** : raison valable 30 min ; liste blanche
  du pharmacien comptée comme équivalent, prioritaire (codé) ; alerte regroupée « urgent » envoyée une fois à la 6e ; titulaire lui-même
  journalisé sans alerte ; envoi soumis au pack A.
- [x] **Délai « serveur injoignable » du poste** (décidé le 2026-12-04, « ok 1 ») : 15 s par défaut, borné de 10 à 30 s ; fait, commité `0330e2b`.
- [x] **Registre des psychotropes, « plus d'infos »** (décidé le 2026-12-04, « ok 2 ») : wilaya du médecin (« 16 · Alger ») et durée du traitement dans la colonne ; fait, commité `0330e2b` ; défaut de pagination trouvé aux captures (« Erreur interne ») corrigé `a111db7` ; affiché « Dr Abdelkader Azzouz (16 · Alger) » le 2026-12-04.
- [x] **Wilaya avec son nom au central (2026-12-04, « go wilaya central »)** : script central 090 (passé sur `pharmacie_cloud_dev`, seule base centrale locale ; pas de base centrale de test) et écrans ; commité `0330e2b`, capturé le 2026-12-04 (« 02 · Chlef » : officines Qarib, entraide, recherche réseau, bon d'orientation).
- [x] **Init du central pour la MEP (2026-12-04, « go init central »)** : `database/init/cloud/` (rôles, schéma généré par `scripts/dev/generer_init_central.ps1`, compléments : clé Qarib tirée au sort à chaque installation, partitions du mois) ; `00_creer_base_centrale.ps1` l'utilise par défaut (`-ParScripts` : rejeu), refuse un init en retard ; test `InitCentralEquivalentScriptsTests` ; essai complet réussi (contrôles + 89 tests SQL, 49 s). Contrôle 053 du script corrigé (il comptait les fonctions RS4 : le script échouait depuis le 062). Reste : pas de dossier de livraison du central (installé depuis une copie du dépôt).
- [ ] **Retour du relecteur : Qarib commercial (2026-12-03)** : promos de parapharmacie par notification et marketplace contredisent la décision du 2026-12-01 (« sans publicité ni commission »). Recommandation : promos parapharmacie seulement, avec accord du patient, plafonnées, après avis CNOP et juriste ; pas de marketplace (retrait en officine à la place) ; « Qarib Pro » (réservation + rappel de renouvellement + promos) en pilote gratuit qui mesure les taux ; décision du titulaire attendue.
- [ ] **Essai des deux serveurs dans deux machines virtuelles (2026-12-10)** : répartition proposée (`win11` principal, `win11-2` 2e
  serveur, PC hôte poste) à valider ; une 3e machine virtuelle comme 2e poste, ou un seul poste pour un premier essai ; sauvegarde des
  variables de développement du poste du PC hôte avant l'installation du poste. Étapes : [essai-machines-virtuelles.md](essai-machines-virtuelles.md).
  Sur go : livraison d'essai et script VirtualBox (« go livraison vm »).
- [ ] **Demande d'essai « Pharmacie Essai 117 »** (copie d'essai `pharmacie_cloud_legere_essai`, photo factice) : à effacer sur « go effacer essai 117 ».
- [ ] **Charte des réseaux, suite du 078** : avis juridique sur l'absence de nouvelle signature (À VÉRIFIER).
- [ ] **Compte `postgres`** : fichier `pgpass.conf` (hors dépôt) pour essayer le script 111b et la méthode `SET ROLE` sur une copie.
- [ ] **Écrans de vente** : liste des DCI d'antibiotiques, format de l'export pour les impôts et taux de TVA.
- [ ] Autres points ouverts : voir [a-faire.md](a-faire.md), « Décisions en attente du titulaire » et « Mise en production : à décider ».

## 6. Démarches du titulaire

- [ ] Hébergeur en Algérie agréé ARPCE et nom de domaine `.dz` (préalable au serveur central réel).
- [ ] Déclaration à l'ANPDP ; texte du consentement SMS ; test d'intrusion avant la mise en service du central.
- [ ] Lettre à la CNAS (format du QR Chifa, export, volets ; procédure pour une vente déjà déposée et retour d'un médicament remboursé : questions dans [chifa.md](chifa.md)).
- [ ] Marque Tracodex : recherche d'antériorité à l'INAPI (classes 9, 42 et 5) ; avis sur le croissant du logo (emblème
      national, ordonnance 03-06) avant le dépôt ([branding/logo.md](branding/logo.md)).
- [x] Wilayas 59 à 69 à vérifier au Journal officiel. **Vérifié le 2026-11-29 sur le JO n° 25 du 5 avril 2026 (loi 26-06, art. 52 bis 10 à 52 bis 20)** : la loi ne donne ni nom, ni numéro, ni chef-lieu ; la 1re commune de chaque article correspond, dans l'ordre, aux wilayas 59 à 69 ; deux orthographes diffèrent du JO : 65 « Aïn Oussera » (JO : « Aïn Ouessara », comme la commune du script 180) et 68 « Bou Saâda » (JO : « Bou Saada ») ; numéros 59 à 69 non vérifiables sur ce texte. Alignement sur le JO : fait (script 184, vérifié le 2026-12-01 sur les trois bases).
- [ ] Exports de l'ancien logiciel, catalogues des grossistes, tableaux d'amortissement des banques, modèle de feuille CVM/MDN.
- [ ] Questions au comptable : TVA des pertes et dons, don partiel, intérêts et marge des prêts (mourabaha) ; n° de tickets sautés après une restauration (S6.5-D6) ; journal fiscal d'un retour en tiers payant au TTC complet (part organisme négative, script 155).
- [ ] Questions à un juriste (loi 18-07 et loi 25-11, avant la mise en service du central) : autorisation ou déclaration ANPDP, consentement ou information des patients, secret professionnel et hébergement chez l'éditeur, hébergement en Algérie obligatoire ou non, réponse à une autorité sans le titulaire et tiers de confiance (décision DC8) : [chiffrement-data.md](chiffrement-data.md) § 12.3 ; durée de conservation au central après le départ d'une officine (10 ans (script central 135, 2026-12-13 ; 6 ans avant) par défaut) ; obligations de conservation des ordonnances.

## 7. Essais sur le terrain

- [ ] HTTPS : script `certificat_https.ps1` en réel, autorité commune aux serveurs, postes et téléphones.
- [ ] Copie de la GED entre deux vrais serveurs (partage SMB hors domaine, droit du compte de tâche, durée de la première copie), lecture de la fréquence par authentification Windows (SSPI, nom du compte présenté par Windows).
- [ ] Matériel (modem GSM, SMTP, imprimantes, disque de sauvegarde, iPhone) ; douchette dans Achats › Commandes (Entrée sur un code scanné).
- [ ] Chifa (double saisie, suffixe du n° d'assuré), reprise de données réelle, étiquetage du stock.
- [ ] Synchronisation avec un vrai serveur central (restauration, bascule, départ en réel).
- [ ] Bascule vers le 2e serveur sur deux machines distinctes : d'abord dans deux machines virtuelles ([essai-machines-virtuelles.md](essai-machines-virtuelles.md)), puis sur deux vrais PC.
- [ ] Lot MN2 de bout en bout : base créée avec `-OfficineId`, activation du poste avec un code de passage, fiche publique pré-remplie.

## 8. Plus tard (sur accord explicite du titulaire)


- [x] **Synchronisation S7.1** (2026-11-21, en local) : écrans de l'éditeur du serveur central, comptes distants, second facteur, journal des accès chaîné ([ecrans-central.md](ecrans-central.md)). Scripts centraux **030** et **031** passés sur `pharmacie_cloud_dev`, `preparer_central_vs.ps1 -Preparer` fait, 19 pages mesurées à 0 px (1 366 × 768 et 1 536 × 890, clair et sombre).
- [x] **Synchronisation S7.2a** (2026-11-21, en local, côté serveur central) : écrans du titulaire (mes officines, rattachement par code, tableau de bord en totaux seulement, journal des accès de l'officine), console `--creer-compte-titulaire` et `--code-rattachement` ([ecrans-central.md](ecrans-central.md) § 3 bis). Script central **032** passé sur `pharmacie_cloud_dev`, compte `titulaire.dev` créé, quatre écrans mesurés à 0 px (1 366 × 768 et 1 536 × 890, clair et sombre).
- [x] **Synchronisation S7.2b** (2026-11-21, en local) : rubrique « Accès à distance » du poste, le titulaire génère le code de rattachement
  (route centrale `POST /api/v1/rattachement`, script central **033**) ([ecrans-central.md](ecrans-central.md) § 3 ter). Script central **033**
  passé sur `pharmacie_cloud_dev` ; rubrique « Accès à distance » mesurée à 0 px (commit `20c1ecf`).
- [x] **Synchronisation S7.2b (reste)** : voir et retirer depuis le poste les comptes distants rattachés (fait avec S7.3).
- [x] **Synchronisation S7.3** (2026-11-21, en local) : vue d’ensemble du titulaire, droit « ordres » accordé depuis le poste, comptes
  rattachés et retrait, ordres du titulaire (essai, sauvegarde, vérification d’intégrité) ([ecrans-central.md](ecrans-central.md) § 3 quater).
  Script central **034** passé sur `pharmacie_cloud_dev` ; mesurés à 0 px : `/mes-officines/ensemble`, `/mes-officines/{officine}/ordres`
  (sans le droit, puis avec le droit accordé à 1 366 × 768, statut « Appliqué ») et la rubrique « Accès à distance ».
- [x] **Synchronisation S7.4** (2026-11-21, en local) : réglages communs proposés par le titulaire à plusieurs officines, chaque
  officine décide sur son poste ([ecrans-central.md](ecrans-central.md) § 3 quinquies). Script central **035** passé deux fois sur
  `pharmacie_cloud_dev` après sauvegarde, tests SQL 034 et 035 réussis ; `/mes-officines/reglages` et Réglages mutualisés du poste
  mesurés à 0 px ; essai de bout en bout réussi avec `pharmacie_test` ; commité `4a0570f`.
- [x] **Synchronisation S7.5** (2026-11-21, en local) : lignes absentes vues au central, nombres seulement
  ([ecrans-central.md](ecrans-central.md) § 3 sexies). Script central 036 passé, écrans mesurés, commité `f399e6d`.
- [x] **Synchronisation S7.3 (reste)** (2026-11-21, en local) : ordre « message à afficher sur les postes » : pastille « Message » de la
  barre d'état, fenêtre, fermeture par le titulaire local ([ecrans-central.md](ecrans-central.md) § 3 nonies). Scripts central **038** et
  local **160** à passer (après relecture et sauvegarde) ; écrans à mesurer ; essai de bout en bout poste ↔ central à faire.
- [x] **Synchronisation S7.6** (2026-11-21, en local) : envoi des codes de second facteur réglé dans l'administration du site
  (canal, serveur d'e-mail, mot de passe chiffré, contacts des comptes) ; script 037 à passer, écrans à mesurer, essai Gmail réel à faire.
- [x] **Synchronisation S7.2 (reste)** (2026-11-21, en local) : remise à zéro d'un mot de passe par l'éditeur (montré une fois, jamais par
  e-mail), retrait d'un rattachement par le titulaire depuis les écrans (script central 038 à passer, écrans à mesurer).
- [x] **Comptes du central** (2026-11-21/22, `076df06`, `3a79e77`) : création à l'écran (039), import CSV (040), durée de vie et
  régénération des mots de passe provisoires, identifiant par e-mail, déconnexion après inactivité réglable par rôle.
- [ ] **Synchronisation S7.2 (reste)** : SMS (fournisseur), alertes de refus en série.
- [ ] **Mise en ligne des écrans du central** (après le choix de l'hébergeur) : domaine et certificat, proxy inverse (adresse réelle pour les limites de débit), connexion de production au rôle `pharma_cloud_ecrans`, SMTP, clé HMAC commune si plusieurs instances, comptes éditeur réels, test d'intrusion.
- [ ] Découpage par officine des grandes tables du central.
- [ ] Script 101b (suppression de `vente.num_facture_chifa`) : à exécuter à la mise à jour de l'officine, conflits tranchés.
- [ ] Sauvegarde chiffrée de la GED hors de l'officine (après le lot 9 et l'hébergeur).
- [ ] **Lot 9, chiffrement** : uniquement sur « go chiffrement ». Option C (ouverture à deux) conçue, décisions DC1 à DC7 acceptées le 2026-11-17 : [chiffrement-data.md](chiffrement-data.md), lots C1 à C5.

## Tracodex Qarib : diffusion (2026-12-01)

- [x] Rubrique Diffusion au central (script 084), QR du ticket de caisse, affiche du poste, logo Tracodex, bibliothèque QR (scripts 084 et 209 passés sur dev et test).
- [ ] **À VÉRIFIER** : lecture du QR avec plusieurs téléphones (ticket de 57, 58 et 80 mm sur une vraie imprimante thermique, affiche imprimée), relecture du texte arabe par un arabophone, usage du logo (serpent) pour une application grand public.
- [ ] Définir l'adresse publique officielle de Qarib au central (écran Diffusion) avant d'imprimer des affiches ; l'option du QR sur les tickets reste coupée jusqu'à l'ouverture de Qarib.
- [ ] Mise en production : passer le script central 084 avant la route d'état, le script local 209 avec la suite de l'officine (voir `database/migration/cloud/README.md`).

## Tracodex Qarib : mentions légales (2026-12-01)

- [x] Rubrique « Mentions légales » au central (script 085, passé sur `pharmacie_cloud_dev` après sauvegarde), objet `mentions` dans l'instantané signé, route `GET /api/v1/mentions`, pages Mentions et Confidentialité de l'application alimentées (`qarib-v4`).
- [ ] **Titulaire** : saisir les vraies valeurs (éditeur, hébergeur, contact des droits, durée du journal du proxy) au central avant l'ouverture de Qarib ; les valeurs « (fictif) » de `pharmacie_cloud_dev` ne vont jamais en production.
- [ ] **À VÉRIFIER** : relecture juridique des textes (provisoires) et de l'arabe ; durée réelle du journal d'accès réglée sur le proxy de l'hébergeur.
- [x] Mesure et captures de l'écran central Mentions faites le 2026-12-01 : 0 px de défilement, 1 536 × 890 et 1 366 × 768, clair et sombre.
- [ ] Mise en production : passer le script central 085 **avant** de déployer l'API centrale et la vitrine de cette version (voir `docs/vitrine-exploitation.md`, § 12).
- [x] Noms arabes des 69 wilayas (« go noms arabes wilayas », 2026-12-01) : scripts local 211 et central 087 passés sur `pharmacie_dev`, `pharmacie_test` et `pharmacie_cloud_dev` après sauvegardes ; empreintes égales ; instantané et application patient en arabe (cache `qarib-v5`) ; captures dans `C:\MesAtlassian\essai-v28-captures\2026-12-01-wilayas-arabe`.
- [ ] **À VÉRIFIER** : noms arabes des wilayas relus par un arabophone (01 à 58 : fichier public et Wikidata, pas de source officielle lue ; 59 à 69 : nom de la commune chef-lieu ; 33 Illizi إليزي ou إيليزي).
- [ ] Mise en production : passer le script central 087 AVANT le script local 211 (voir `database/migration/cloud/README.md`).

## Tracodex Qarib : service, clé de secours, retrait plus rapide, alerte de publication (2026-12-01)

- [x] `Pharma.Vitrine` service Windows et systemd (`UseWindowsService`, `UseSystemd`, paquets 10.0.0 épinglés) ; script `scripts/mep/installer_vitrine_service.ps1` (ajouté aux deux solutions, à `docs/scripts-mep.md`, classé non livré dans `ScriptsLivraisonTests`) ; unité systemd d'exemple (`docs/vitrine-exploitation.md` § 10.3 bis).
- [ ] **À VÉRIFIER** : essayer l'installation réelle du service sur une machine d'essai **en administrateur** (compte virtuel, droits des dossiers, démarrage par le gestionnaire de services, mise à jour, retour arrière `.precedent`) ; seul `-WhatIf` a été joué ; l'unité systemd n'a jamais tourné sous Linux.
- [x] Procédure « clé de signature perdue ou compromise » (§ 10.7) et commande `--vitrine-cle basculer … --confirmer …` (script central 088), essayée de bout en bout sur copies jetables.
- [ ] Générer la paire de **secours** hors ligne avant l'ouverture et la ranger au coffre ; après toute bascule, en générer une nouvelle tout de suite.
- [x] Retrait plus rapide : signal en mémoire à la réception d'un lot touchant `vitrine_publication`, `vitrine_horaire`, `vitrine_exception` ; anti-rebond de 20 s ; mesuré 0,4 à 0,9 s du lot à la vitrine, 49 à 58 s du poste à la vitrine.
- [ ] **À VÉRIFIER** : période de synchronisation des postes en production (le poste d'essai envoie un lot par minute). Non couvert par le signal : exclusion ou levée par l'éditeur (autre processus), commune de l'officine, interrupteur (cycle de 5 minutes) ; un signal entre processus (LISTEN/NOTIFY, aucun usage aujourd'hui dans le code) les couvrirait si le délai de 5 minutes gêne.
- [x] Alerte de publication (script central 088, passé sur `pharmacie_cloud_dev` après une sauvegarde dans `C:\MesAtlassian\sauvegardes-bd`) : tuile rouge sur l'accueil Tracodex Qarib, bandeau sur les envois, e-mail une fois puis rappel au plus toutes les 6 heures ; mesure de l'écran faite (0 px).
- [ ] **À VÉRIFIER** : e-mail d'alerte avec un vrai compte SMTP : il part par les variables `TRACODEX_CENTRAL_SMTP_*` de l'API centrale ; sans elles, seule la tuile alerte (l'API ne lit pas le compte réglé dans l'écran « Envoi des codes »). Décision à prendre : poser ces variables sur le serveur central, ou ouvrir à l'API la lecture du réglage chiffré.
- [ ] Mise en production : passer le script central 088 (après 080) avant de déployer l'API centrale de cette version si l'on veut l'alerte ; l'API tourne sans lui (sans alerte).
