# Essai réel : inventaire au téléphone à plusieurs employés (I1)

Liste de contrôle de l'essai réel du lot 5 (script 230) : inventaire complet compté par **deux employés sur deux téléphones**, un **Android** et un **iPhone**, avec le poste du titulaire. Mode d'emploi du scanner : [scanner-mobile.md](scanner-mobile.md).

Règles de l'essai :

- **Toujours sur une copie d'essai de la base**, jamais sur `pharmacie_dev`, `pharmacie_test` ni la base de l'officine. Données d'essai nommées « ESSAI-… » (rayons `ESSAI-A` et `ESSAI-B`, produits `ESSAI-I1 Produit A1` à `B2`, 6 boîtes par lot).
- API d'essai en HTTPS sur le port **5443** (téléphones) et HTTP sur `localhost:5446` (poste du PC seulement) ; jamais 5080, 5081, 5094.
- Le certificat d'essai est propre à l'essai (autorité « ESSAI-I1 ») ; il ne remplace jamais l'autorité de la pharmacie. Le retirer des téléphones après l'essai.
- Cocher chaque case ; noter tout écart dans la colonne « Constaté ».

## 0. Préparation (PC)

Outils de l'essai (hors dépôt) : `C:\MesAtlassian\demo-tracodex\outils\i1\` (`preparer-i1.sql`, `lancer-i1.ps1`, `essai-i1.mjs`).

| ✓ | Étape | Résultat attendu | Constaté |
| --- | --- | --- | --- |
| [ ] | Copie d'essai `pharmacie_test_i1_essai` créée (pg_dump d'une copie à jour, script 230 compris, puis pg_restore) | La base existe ; `\dt parametre_inventaire_equipe` : la table existe | |
| [ ] | `psql -d pharmacie_test_i1_essai -f preparer-i1.sql` | 4 lignes : rayons `ESSAI-A` et `ESSAI-B`, 4 produits, 6 boîtes chacun | |
| [ ] | `.\lancer-i1.ps1` | « PID : … » ; adresse des téléphones affichée (`https://<IP Wi-Fi>:5443/mobile/`) ; fichiers `autorite-essai-i1.crt` et `empreinte-autorite-essai-i1.txt` créés au premier lancement | |
| [ ] | Pare-feu Windows : port 5443 entrant autorisé sur le réseau **privé** (administrateur) | Un téléphone du Wi-Fi ouvre la page ; sinon « serveur injoignable » | |
| [ ] | Le PC et les deux téléphones sont sur le **même Wi-Fi** de la pharmacie | | |

## 1. Certificat sur chaque téléphone

| ✓ | Étape | Résultat attendu | Constaté |
| --- | --- | --- | --- |
| [ ] | **Android** : copier `autorite-essai-i1.crt` par câble USB ou clé OTG ; Paramètres, Sécurité, Chiffrement et identifiants, Installer un certificat, Certificat CA | Avant d'installer, l'empreinte SHA-256 affichée est identique à `empreinte-autorite-essai-i1.txt` | |
| [ ] | **iPhone** : AirDrop depuis un Mac, ou app Fichiers depuis une clé USB-C ou Lightning (pas-à-pas de [scanner-mobile.md](scanner-mobile.md#iphone--pas-à-pas)) | « Profil téléchargé » apparaît dans Réglages | |
| [ ] | **iPhone** : profil, « Plus de détails », certificat, ligne SHA-256 | Identique à `empreinte-autorite-essai-i1.txt` ; noter ici où iOS l'affiche exactement : ________ | |
| [ ] | **iPhone** : Installer, puis Général, Informations, Réglages des certificats : activer « ESSAI-I1 » | La confiance totale est activée | |
| [ ] | Jamais d'envoi par e-mail, messagerie ni lien de téléchargement | | |
| [ ] | Ouvrir `https://<IP Wi-Fi>:5443/mobile/` sur chaque téléphone | La page s'ouvre **sans avertissement** de certificat | |

## 2. Réglages et répartition (poste du titulaire)

| ✓ | Étape | Résultat attendu | Constaté |
| --- | --- | --- | --- |
| [ ] | Poste connecté en titulaire ; Inventaire, « Seuils de correction » | Cadre « Comptage à plusieurs employés », « Modifier » : « Plusieurs employés peuvent compter le même produit » et « Rayons conseillés » cochés, chacun avec sa phrase d'explication | |
| [ ] | Inventaire, « Inventaire complet » : « Pharmacie ouverte », « Lancer l'inventaire complet » | Bouton « Répartir les rayons » ; phrase « Rayons conseillés : … » | |
| [ ] | « Répartir les rayons » : attribuer `ESSAI-A` à l'employé du téléphone 1 (Android) et `ESSAI-B` à l'employé du téléphone 2 (iPhone) | Colonne « Employés » : un nom cliquable par rayon ; « retirer » à côté | |
| [ ] | Un employé sans le droit de compter (vendeur) | N'apparaît pas dans la liste des employés | |

## 3. Plusieurs employés sur le même produit (réglage par défaut)

| ✓ | Étape | Résultat attendu | Constaté |
| --- | --- | --- | --- |
| [ ] | Téléphone 1, onglet Inventaire | « Mes rayons (1) » : `ESSAI-A` ; « Rayons libres » : les rayons attribués à personne (« Compter ») ; « Rayons des collègues » : `ESSAI-B` (« Aider ») | |
| [ ] | Téléphone 1 : « Compter » sur un rayon libre, puis « Plus tard » | Le comptage s'ouvre sans avertissement ; aucune entrée « Aide sur un rayon » au journal | |
| [ ] | Téléphone 1 : « Compter » `ESSAI-A`, scanner ou taper **3** sur `ESSAI-I1 Produit A1` | La case garde 3 ; aucun stock du logiciel affiché | |
| [ ] | Téléphone 2 : « Aider » sur `ESSAI-A` | Avertissement « Ce rayon est attribué à <employé 1>. Vous pouvez l’aider : c’est noté au journal. » ; « Aider sur ce rayon » / « Annuler » | |
| [ ] | Téléphone 2 : « Aider sur ce rayon » | Le comptage d'`ESSAI-A` s'ouvre ; sur A1 : case vide, « Total 3 : <employé 1> 3 » | |
| [ ] | Téléphone 2 : taper **2** sur A1 | « Total 5 : … 3, … 2 » sur les deux téléphones (après rechargement de l'onglet) | |
| [ ] | Téléphone 1 : corriger A1 à **4** | Total 6 ; le compte du téléphone 2 reste 2 | |
| [ ] | Les deux téléphones scannent **la même boîte** Data Matrix | La 2e lecture : « déjà comptée … passez à la suivante » | |
| [ ] | Poste, Journal : action « Aide sur un rayon » (`inventaire_aide_rayon`) | Une seule entrée pour l'employé 2 et `ESSAI-A` (rayon de l'employé 1), même après plusieurs entrées dans le rayon | |
| [ ] | Tous les lots d'`ESSAI-A` comptés ; téléphone 1 : « Terminer » moins de 10 min après le dernier comptage du téléphone 2 | « <employé 2> a compté il y a N min : terminer quand même ? » ; « Annuler » laisse le comptage ouvert (ne pas terminer ici, la suite en a besoin) | |

## 4. Un seul employé par produit, rayons imposés

| ✓ | Étape | Résultat attendu | Constaté |
| --- | --- | --- | --- |
| [ ] | Poste, Seuils de correction, « Modifier » : « Un seul employé par produit » et « Rayons imposés », Enregistrer | « Réglages du comptage à plusieurs enregistrés » ; journal « reglages_inventaire_equipe » | |
| [ ] | Téléphone 1 : toucher la case de `ESSAI-I1 Produit A2` | Rien ne change pour lui | |
| [ ] | Téléphone 2 : onglet Inventaire | Seulement « Mes rayons » ; plus de « Autres rayons » | |
| [ ] | Téléphone 2 : tenter de compter `ESSAI-A` (même s'il y a aidé avant) | Refus « Ce rayon ne vous est pas attribué : en « Rayons imposés », chacun ne compte que ses rayons. Demandez au titulaire de vous l’attribuer. » | |
| [ ] | Poste : revenir à « Rayons conseillés » ; téléphone 2 rouvre `ESSAI-A` | A2 affiche « En cours de comptage par <employé 1> », sans case ; un scan de A2 est refusé avec le même message | |
| [ ] | Poste (titulaire) : comptage d'`ESSAI-A`, « Libérer » sur A2 | « … libéré : un collègue peut le compter » ; journal « inventaire_produit_libere » | |
| [ ] | Téléphone 2 : rouvrir `ESSAI-A` | A2 : « Déjà compté : N, par <employé 1> » et « Repartir de zéro » | |
| [ ] | Téléphone 2 : « Repartir de zéro » puis confirmer | « … comptes remis à zéro … » ; A2 sans compte (ou seulement les boîtes identifiées déjà scannées) ; journal « inventaire_compte_remis_a_zero » | |
| [ ] | Téléphone 2 : compter A2 | Accepté ; A2 est maintenant tenu par l'employé 2 | |
| [ ] | Téléphone 1 : « Terminer » dans les 10 min | Question nommant l'employé 2 ; « Terminer quand même » : terminé, journal « inventaire_termine » avec la confirmation | |

## 4 bis. Boîtes vendues ou entrées pendant le comptage (script 234, décision du 2026-12-11)

Règle exacte : regles-metier.md, « Mouvements de stock pendant le comptage ». La question ne porte que sur les mouvements faits
**avant le dernier compte enregistré** de la ligne (après, le stock relu au compte les contient déjà).

| ✓ | Étape | Résultat attendu | Constaté |
| --- | --- | --- | --- |
| [ ] | Téléphone 1 : compter un lot de `ESSAI-B` (ex. 5) | Compte enregistré | |
| [ ] | Poste (Caisse) : vendre 2 boîtes de ce lot | Vente acceptée (pharmacie ouverte) | |
| [ ] | Téléphone 1 : corriger le compte du lot (ex. 6) | Fenêtre par-dessus l'écran : « 2 boîte(s) de ce lot vendue(s) pendant votre comptage (à HH:MM) : les aviez-vous comptées ? » ; Oui / Non / En partie ; l'écran ne défile pas | |
| [ ] | « En partie » sans nombre, puis « Valider » | Refus « En partie : indiquez combien de boîtes vous aviez comptées (de 1 à 1). » ; la fenêtre reste ouverte | |
| [ ] | Répondre « Oui » | Fenêtre fermée ; journal « inventaire_mouvement_pendant_comptage » (réponse, nombre, correction −2) | |
| [ ] | « Terminer » avec une question encore en attente (refaire une vente puis un compte sans répondre) | Refus « N question(s) … attendent votre réponse » ; la fenêtre s'ouvre | |
| [ ] | Poste : même essai depuis Stock › Inventaire (comptage) | Même fenêtre (Oui / Non / En partie) ; 0 px de défilement à 1536 × 890 et 1366 × 768, clair et sombre | |
| [ ] | Boîte identifiée scannée puis vendue, puis un autre scan sur le lot | Aucune question (réponse automatique « comptée ») ; écart sans la boîte vendue | |
| [ ] | Retour client d'une boîte du lot pendant le comptage, puis un compte | « … entrée(s) en stock pendant votre comptage … : les avez-vous comptées ? » | |

## 5. Fin de l'essai

| ✓ | Étape | Résultat attendu | Constaté |
| --- | --- | --- | --- |
| [ ] | Poste : « Annuler l'inventaire complet » (copie d'essai) | Campagne annulée | |
| [ ] | `.\lancer-i1.ps1 -Arreter` | « arrêté » ; ports 5443 et 5446 libres | |
| [ ] | Retirer l'autorité « ESSAI-I1 » des téléphones (Android : Identifiants de confiance, Utilisateur ; iPhone : VPN et gestion de l'appareil, supprimer le profil) | Plus d'autorité d'essai sur les téléphones | |
| [ ] | Règle de pare-feu de l'essai retirée si elle a été ajoutée pour lui | | |

## Essai automatisé (fait le 2026-12-11)

`node C:\MesAtlassian\demo-tracodex\outils\i1\essai-i1.mjs`, l'API et le poste lancés par `lancer-i1.ps1` : deux téléphones simulés (navigateur Edge, 360 × 740 px, HTTPS sur l'adresse Wi-Fi du PC, comptes d'un assistant et du titulaire) et le poste piloté. Il vérifie la chaîne HTTPS avec l'autorité d'essai seule, puis les sections 2 à 4 ci-dessus (sauf le scan d'une même boîte, couvert par les tests SQL), et mesure les écrans (téléphone : 0 px de défilement horizontal, clair et sombre ; poste : 0 px à 1536 × 890, clair et sombre ; à 1366 × 768, réglages et fenêtres 0 px, mais Inventaire complet 102 px et Comptage du rayon 88 px, défaut antérieur au lot 5, identique sans ses ajouts). Captures dans `outils\i1\captures`. Il ne remplace pas l'essai sur de vrais téléphones (caméra, iPhone, certificat, Wi-Fi).
