# Recette de bout en bout de Tracodex Qarib (vitrine publique)

Lot M du plan P0, essai du **2026-12-01** (poste de développement). Procédure de mise en production : [mise-en-production.md](mise-en-production.md), parcours E, étape 11 ; exploitation : [vitrine-exploitation.md](vitrine-exploitation.md) § 10.

## 1. Montage de l'essai

Tout a tourné sur des **copies jetables** ; aucune base de démonstration ni de développement n'a été modifiée, supprimée ou restaurée (les bases sources n'ont été que lues par `pg_dump`).

| Élément | Essai |
|---|---|
| Base du poste | copie `pharmacie_recette_m` de `pharmacie_test` |
| Base centrale | copie `pharmacie_cloud_recette_m` de `pharmacie_cloud_dev` |
| API du poste (`Tracodex.Api`) | `http://localhost:5187`, poste d'essai autorisé par une clé propre à l'essai |
| API centrale (`Pharma.Cloud.Api`) | `https://127.0.0.1:5190`, dossier de l'autorité copié, clés de signature et certificat client **générés à neuf** par `--vitrine-cle generer` et `--vitrine-cle certificat` |
| Écrans de l'éditeur (`Pharma.Cloud.Web`) | `https://127.0.0.1:5195` (copie) |
| Vitrine A (`Pharma.Vitrine`) | public `5296`, ingestion `5297` (TLS auto-signé épinglé par empreinte, certificat client épinglé) |
| Vitrine B | public `5396` : copie **unique** d'un instantané signé, jamais renourrie (pour le cas « central arrêté depuis longtemps ») |
| Navigateur | Edge piloté par Playwright, 390 × 844 |

Réglages d'essai seulement, jamais à reprendre en production : limites du central relevées (`Cloud:LotsParMinute` 6000, copie de base sans les lots déjà reçus, voir § 4), limite journalière de la vitrine relevée à 100 000, fuseau de la vitrine A passé à `Asia/Singapore` pendant l'essai de minuit (§ 3.6), gardes valables 1 h sur la vitrine B (minimum permis). L'interrupteur de l'éditeur n'a été ouvert que **sur la copie** (cases R1, R4 et R7 posées en base de la copie, puis par l'écran de l'éditeur pour la coupure) ; sur `pharmacie_cloud_dev` il est resté **coupé** (contrôlé en fin d'essai, § 6).

Outils (hors dépôt) : `C:\MesAtlassian\demo-tracodex\outils\vitrine-recette\` ; captures : `C:\MesAtlassian\essai-v28-captures\2026-12-01-vitrine-recette\`.

## 2. Résultats, point par point

Légende : **réussi**, **échoué**, **non testable** (avec la raison). Les heures sont celles du poste de développement.

| N° | Point | Résultat | Constat |
|---|---|---|---|
| 1 | Interrupteur coupé par défaut | **Réussi** | Base centrale neuve : `etat = fermee`, aucune officine publiée ; la vitrine répond `fermee` à `/api/v1/etat`. |
| 2 | Poste, synchronisation, central, envoi signé, vitrine | **Réussi** | Accord donné au poste à 16:00:14 ; l'officine est « publiable » au central ; instantané n° 14 envoyé, signature vérifiée et appliqué à 16:07:42 ; fiche servie à 16:07:43. Seconde mesure, sans lots en retard : accord à 16:40:23, officine servie à 16:45:07 (**4 min 44 s**). |
| 3 | Application web (P1) | **Réussi** | Française, arabe (de droite à gauche, `dir=rtl`) et anglaise ; clair et sombre ; recherche par commune, liste, fiche, gardes ; aucune erreur de console, aucune requête hors de l'origine ; manifeste « Tracodex Qarib » / « Qarib ». |
| 4 | Retrait de l'accord, délai mesuré | **Réussi** | **Refait le 2026-12-01 avec la republication immédiate** (le lot de synchronisation réveille la publication, [vitrine-exploitation.md](vitrine-exploitation.md) § 9.3 et 9.5) : retrait au poste à 21:46:30, lot reçu par le central à 21:47:18,8, officine absente de l'API publique à 21:47:19,8 : **50 s** du poste à la vitrine, **0,9 s** du lot à la vitrine ; deuxième mesure (accord) 49 s, 0,7 s ; troisième (retrait) 58 s, 0,4 s. Presque tout le délai est l'attente de la synchronisation du poste d'essai (un lot par minute) ; **À VÉRIFIER** la période des postes en production. Mesure du lot M, avant ce changement : retrait au poste à 16:35:10, reçu au central à 16:35:36, officine absente de l'API publique à 16:40:06 : **4 min 56 s** (objectif : environ 6 minutes). Pire cas calculé : 30 s de synchronisation + 5 min de cycle + 15 s de pas du service, soit environ **5 min 45 s**. Le poste lit alors `publiee = false`, motif `sans_accord`. L'état d'attente de l'écran du poste après un retrait (défaut connu, en cours de correction par un autre chantier) n'a pas été éprouvé : l'essai a utilisé l'API du poste, sans l'écran. |
| 5 | Exclusion par l'éditeur | **Réussi** | Exclusion par l'écran de l'éditeur (code de confirmation) à 16:27:47 ; officine absente de l'annuaire à 16:30:06 (**2 min 19 s**) ; le poste lit le motif `exclue` ; ses **gardes restent affichées avec les données minimales** (identifiant public vide, adresse vide, nom et téléphone). Levée de l'exclusion à 16:30:31, officine de retour à 16:35:04 (**4 min 33 s**). |
| 6 | Interrupteur coupé après ouverture | **Réussi** | Coupure par l'écran de l'éditeur (code de confirmation) à 17:26:52 ; la vitrine répond `fermee` à 17:28:13 (**1 min 21 s**, selon la place dans le cycle) : `/api/v1/officines` et `/gardes` répondent 503 `service_ferme`, `/referentiel` aussi, la page de l'application s'ouvre et dit « Tracodex Qarib arrive bientôt » (capture `pwa-fr-service-ferme.png`). La mention « conditions levées » est effacée en base. Réouverture avec seulement deux cases cochées sur trois : refusée (le navigateur exige la troisième). L'ouverture complète par l'écran n'a pas pu être refaite (envoi du code de confirmation refusé à deux reprises, cause non établie : limite de débit probable) ; l'ouverture initiale de l'essai a été posée **en base de la copie** (cases R1, R4, R7 et activation), et l'écran d'ouverture est celui du lot C3. |
| 7 | Garde qui commence et qui finit | **Réussi** | Garde de 16:25 à 16:28 : vue en cours à 16:25:11 (premier instantané qui la porte), disparue de « maintenant » à 16:28:01 (**1 seconde** après la fin). Garde de 16:35 : « en cours » vue à 16:35:02 ; garde de 16:40 : vue à 16:40:02 ; garde finie à 16:55 : retirée de « maintenant » à 16:55:03. |
| 8 | Garde qui passe minuit | **Réussi** | Voir § 3.6 : à minuit (heure du fuseau de la vitrine, réglé pour l'essai à une heure dont le minuit tombait pendant l'essai), la garde en cours de 23:40 à 00:20 reste « en cours » et reste dans « aujourd'hui », la garde de 23:35 à 23:55 quitte « aujourd'hui », la garde de 00:05 à 00:25 passe de « demain » à « aujourd'hui ». Les calculs de plages et de minuit pour l'ouverture ont aussi leurs tests (`CalculsTests`, 12 réussis). |
| 9 | Central arrêté : la vitrine continue | **Réussi** | Central arrêté à 16:45:13 : l'API publique répond comme avant (`ouverte`, fiche, gardes), `/sante` sans alerte ; au poste, l'état de la publication répond `injoignable` sans bloquer l'écran. Redémarrage du central à 16:52:16 : un premier envoi part tout de suite (le contenu n'a pas été mémorisé). |
| 10 | Gardes masquées après le seuil de fraîcheur | **Réussi pour `/gardes` ; échoué pour le statut et la fiche, corrigé le 2026-12-01 (« go correctif gardes fiche », test `Gardes_perimees_ni_statut_de_garde_ni_gardes_a_venir_dans_la_liste_et_la_fiche`, non rejoué en réel)** | Vitrine B (gardes valables 1 h, instantané du 16:25:03, jamais renourri) : à 17:26, `/api/v1/gardes` répond `aJour = false` avec une liste vide et `/api/v1/etat` `gardesAJour = false`, alors que l'annuaire et la fiche sont toujours servis. **Défaut constaté dans le code, non essayé en réel** : le statut d'ouverture « de garde » d'une officine et la liste « gardes à venir » de sa fiche ne tiennent pas compte de cette fraîcheur (voir § 5). |
| 11 | Vitrine redémarrée | **Réussi** | Arrêt par son PID à 16:07:55, relance : fiche de nouveau servie à 16:07:59 (**4 s**), sans nouvel envoi du central : le dernier instantané valide (signature revérifiée) est relu du disque. |
| 12 | Numéros après une restauration du central | **Réussi** | Séquence ramenée à 3 (comme après une restauration ancienne) : envoi n° 4 refusé par la vitrine, HTTP 409 `numero_ancien`, journal du central « REFUSÉ … aucun nouvel essai de cet instantané », la vitrine continue de servir l'ancien instantané. Séquence avancée à 119 (dernier numéro 19 + 100) et central relancé : envoi n° 120 appliqué. Voir [vitrine-exploitation.md](vitrine-exploitation.md) § 10.6. |
| 13 | Verrou de la vitrine (`Vitrine:Ouverte = false`) | **Réussi** | Avec l'instantané ouvert sur disque : `/api/v1/etat` répond `fermee` sans aucune donnée ; toutes les autres routes et la page répondent 503 `service_ferme` (« Tracodex Qarib arrive bientôt ») ; toute méthode autre que GET ou HEAD : 405. |
| 14 | Limites publiques | **Réussi** | `/api/v1/etat` : 60 requêtes à la minute, la 61e donne 429 avec `Retry-After: 60`. Limite journalière de 1 000 atteinte pendant l'essai par le suivi des gardes (429), confirmée. Aucun cookie ni en-tête CORS ; `Content-Security-Policy` stricte, HSTS, `nosniff`. |
| 15 | Clés : principale, secours, certificat client | **Réussi** | `--vitrine-cle generer`, `certificat` (empreinte à épingler), `secours` avec une paire produite hors du serveur par `openssl` (clé acceptée) ; `--vitrine-etat` ; écran « Clés publiques » de l'éditeur. |
| 16 | Script de contrôle `verifier_vitrine.ps1` | **Réussi** | Code 0 sur la vitrine d'essai (ports public et d'ingestion avec certificat client et empreinte), code 2 sur un port sans service. |
| 17 | Essai sur téléphones réels (Android, iOS) | **Non testable** | Aucun téléphone disponible pour cet essai ; l'installation n'est proposée que sur `https`. Restent À VÉRIFIER : installation, lien d'itinéraire, localisation, comportement sur iOS. |
| 18 | Relecture de l'arabe | **Non testable** | Aucun arabophone dans l'essai. Constaté : noms de wilaya en lettres latines dans l'interface arabe (le référentiel n'avait aucun nom arabe de wilaya, voir § 5). **Corrigé le 2026-12-01** (scripts 211 et central 087) : les wilayas s'affichent en arabe ; noms à relire par un arabophone (**À VÉRIFIER**). |
| 19 | Hébergeur, proxy, supervision, certificat de l'hébergeur | **Non testable** | Hébergeur non retenu (R4). |
| 20 | Gardes masquées à 6 h réelles ; instantané de 7 jours (503 `instantane_trop_ancien`) | **Non testable en réel** | Le plus court seuil permis est 1 h (point 10) ; 7 jours ne s'attendent pas : couvert par les tests de la vitrine (`Pharma.Vitrine.Tests`). |

## 3. Détails

### 3.1 Chaîne complète

Poste (API 5187, fiche publique et horaires déjà saisis) : `POST /api/vitrine/accord` avec la version et l'empreinte de la charte relues au central (`GET /api/vitrine/charte`), mot de passe du titulaire. Synchronisation montante vers le central (`vitrine_publication`, `vitrine_horaire`, `vitrine_exception`) ; `cloud_vitrine_evaluer` rend `ok` et l'identifiant public ; l'API centrale calcule, signe (ECDSA P-256) et envoie au port d'ingestion de la vitrine (certificat client épinglé, TLS épinglé par empreinte) ; la vitrine applique et sert.

### 3.2 Délais mesurés

| Événement | Délai constaté | Borne attendue |
|---|---|---|
| Accord ou retrait : poste vers central | 26 s | environ 30 s |
| Accord ou retrait : poste vers vitrine | 4 min 44 s (accord), 4 min 56 s (retrait) | 5 min 45 s au plus |
| Accord ou retrait : poste vers vitrine, **avec la republication immédiate** (2026-12-01) | 49 s (accord), 50 s et 58 s (retraits), dont 0,4 à 0,9 s au central | une période de synchronisation du poste (60 s sur le poste d'essai) |
| Exclusion ou levée : éditeur vers vitrine | 2 min 19 s, 4 min 33 s | 5 min 15 s au plus (le central n'a pas à synchroniser) |
| Redémarrage de la vitrine | 4 s | |
| Redémarrage du central | premier envoi immédiat | |

Ces délais dépendent de la position de l'événement dans le cycle de 5 minutes du central ; l'ancienne mesure de 7 min 8 s (§ 9.5 de l'exploitation) n'a pas été reproduite après la réduction du pas du service à 15 secondes. **Depuis la republication immédiate (2026-12-01)**, un accord ou un retrait fait au poste est publié dès la réception du lot par le central : 0,4 à 0,9 s du lot à la vitrine (points 4 et 5 de la section 5).

### 3.3 Retrait, exclusion et gardes

Un retrait ou une exclusion retire l'officine de l'annuaire à l'envoi suivant. Les gardes d'une officine retirée ou exclue restent publiées avec les données minimales (décision A4 et Q8 du plan, « à confirmer par le juriste »).

### 3.4 Interrupteur et verrou

Voir points 1, 6 et 13. Les deux verrous sont indépendants ; il suffit que l'un des deux soit fermé pour que le public ne voie rien.

### 3.5 Central arrêté

La vitrine n'a aucune dépendance au central pour servir : elle garde le dernier instantané valide. Ce qui vieillit : les gardes (masquées après 6 h) et, au bout de 7 jours, tout le service (503). Le journal et `/sante` (alerte après 2 h) servent à s'en apercevoir.

### 3.6 Minuit

Pour voir un vrai minuit pendant l'essai, le fuseau de la vitrine A a été réglé (`Vitrine:Fuseau`) sur un fuseau dont le minuit tombait à 17:00 (heure du poste). Quatre gardes d'essai (tous types « nuit », commune 30) avaient été ajoutées à la **copie** centrale : 16:25-16:28, 16:35-16:55, 16:40-17:20, 17:05-17:25 (heure du poste). Relevé toutes les 10 secondes de `maintenant`, `aujourdhui` et `demain` : voir le journal de l'essai (`donnees\gardes.log` et `gardes2.log` du dossier des outils).

| Instant | Garde 16:35-16:55 | Garde 16:40-17:20 | Garde 17:05-17:25 |
|---|---|---|---|
| Avant minuit (16:40) | aujourd'hui, en cours | aujourd'hui et demain, en cours | demain |
| Après minuit (17:00:05) | disparue de « aujourd'hui » (terminée avant minuit, 16:55:03 : fin) | **toujours en cours**, « aujourd'hui » seulement | **passée de « demain » à « aujourd'hui »** |

### 3.7 Seuil de fraîcheur des gardes

Le seuil réglable le plus court est 1 heure (`Vitrine:Fraicheur:GardesHeures`, de 1 à 48 ; 6 par défaut). La vitrine B a été démarrée à 16:25 avec une copie unique d'un instantané signé (jamais renouvelé, comme si le central était arrêté depuis) : à 17:26 les gardes sont masquées. Pour 6 heures réelles, le comportement est le même par construction (même réglage) et non attendu en réel. Le seuil de 7 jours (503 `instantane_trop_ancien`) est couvert par les tests de la vitrine.

### 3.8 Interrupteur coupé

À l'ouverture, `/api/v1/etat` répond `ouverte` et l'annuaire est servi (point 2). À la coupure, l'instantané suivant est « fermee », sans officine ni garde (point 6) ; l'écran de l'éditeur montre « Interrupteur : coupé », « ne partent pas : interrupteur coupé » pour l'officine publiée, et le dernier envoi (n° 121). Avec le verrou de la vitrine fermé aussi, la vitrine ne répond que `fermee` sans donnée (point 13).

## 4. Particularités de l'essai (pas des défauts du produit)

- La copie de la base centrale a été faite par `pg_dump --enable-row-security` avec le propriétaire de la base : les tables protégées par RLS (lots reçus) sont arrivées vides. Le poste a donc **renvoyé tous ses lots depuis le premier** (environ 520), refusés au rythme de 60 par minute (429) puis acceptés après avoir relevé la limite du central d'essai. Cela retarde le premier point de 3 minutes environ et ne reflète pas un fonctionnement normal. Une copie de base centrale pour un essai se fait sans `--enable-row-security`, avec un compte qui contourne la RLS.
- Un trou de 17 minutes (16:07 à 16:25) sans envoi du central a été constaté pendant l'essai, alors que des gardes avaient été ajoutées à 16:14 ; cause **non établie** (mise en veille du poste de développement soupçonnée, non confirmée). Le cycle suivant a repris normalement. À surveiller au pilote : l'alerte de l'éditeur (aucun envoi abouti depuis 30 minutes) aurait dû se déclencher dans ce cas.
- `dotnet build -o` ne copie pas `wwwroot` : la vitrine d'essai a dû pointer sur le dossier du projet (`ASPNETCORE_CONTENTROOT`). En production, `dotnet publish` l'inclut.

## 5. Défauts et réserves trouvés

Voir aussi le [reste à faire](reste-a-faire-synthese.md).

1. **[Corrigé le 2026-12-01] Gardes périmées encore visibles par le statut et la fiche** (`src/Pharma.Vitrine/Api/ApiPublique.cs`) : seule la route `/gardes` vérifie `GardesAJour` ; `CalculHoraires.Statut(…, i.GardesDe(…))` (liste, filtre « ouvertes ») et la liste « gardes à venir » de la fiche lisent les gardes de l'instantané sans cette vérification. Si le central est arrêté plus de 6 h, une officine peut donc encore s'afficher « de garde » (promesse Q12 du plan : « jamais une garde périmée affichée »). **Recommandation** : un petit correctif (une fonction qui rend la liste vide quand `GardesAJour` est faux, utilisée aux trois endroits) et un test ; non fait ici (code de la vitrine, hors correction d'une ligne).
2. **(Corrigé le 2026-12-01, scripts 211 et central 087 ; noms à relire par un arabophone, À VÉRIFIER)** **Aucun nom arabe de wilaya** dans le référentiel central (`ref_wilaya` : code, nom, région) : l'application en arabe affiche les wilayas en lettres latines ; les communes et les daïras ont leur nom arabe. **Recommandation** : ajouter la colonne et les noms (script de référentiel local et central), relus par un arabophone, avant l'ouverture.
3. **(Corrigé le 2026-12-01)** **`Pharma.Vitrine` n'était pas un service Windows** (ni `UseWindowsService`, ni `UseSystemd`) : le service appelle maintenant les deux (paquets Microsoft officiels, versions épinglées), sans effet en console ni en développement ; script `scripts\mep\installer_vitrine_service.ps1` (installation, mise à jour, retrait, compte virtuel, droits restreints, `-WhatIf`) et unité systemd d'exemple dans [vitrine-exploitation.md](vitrine-exploitation.md) § 10.3 et 10.3 bis. **Non essayé** : l'installation réelle du service (la session n'est pas administrateur) et l'unité sous Linux : **À VÉRIFIER** sur une machine d'essai et chez l'hébergeur.
4. **(Corrigé le 2026-12-01)** **Procédure de remplacement d'une clé de signature perdue** : écrite au § 10.7 de l'exploitation, avec la commande de console `--vitrine-cle basculer <fichier de la clé de secours> --confirmer <id>` (script central 088 : la secours devient principale, l'ancienne est retirée, jamais sans confirmation, journalisée). **Essayée de bout en bout** sur copies jetables : clé principale perdue, bascule, API centrale redémarrée, envois reçus par la vitrine, ancienne clé refusée (403 `signature`) après sa sortie de la configuration de la vitrine, nouvelle clé de secours enregistrée. **Non essayé** : bascule sur un vrai serveur de production.
5. **(Corrigé le 2026-12-01)** **Délai d'un retrait** : le lot de synchronisation qui touche les tables de la vitrine réveille la publication ; l'instantané est refait et envoyé tout de suite (anti-rebond de 20 secondes, cycle de 5 minutes conservé). Mesuré : **0,4 à 0,9 s** entre la réception du lot et la disparition de l'officine de l'API publique, **49 à 58 s** du poste à la vitrine (attente de la synchronisation du poste d'essai, un lot par minute). Reste au cycle de 5 minutes : exclusion ou levée par l'éditeur, interrupteur.
6. **(Corrigé le 2026-12-01, e-mail À VÉRIFIER)** **Une coupure de la publication passait presque inaperçue** : alerte de publication (script central 088) quand l'interrupteur est ouvert et qu'aucun envoi n'a abouti depuis 30 minutes avec un dernier essai en échec, ou quand l'API centrale est muette ; **tuile rouge** « Publication » sur l'accueil Tracodex Qarib de l'éditeur avec l'heure du dernier envoi réussi, bandeau sur l'écran des envois, **e-mail** aux comptes éditeur une fois puis un rappel au plus toutes les 6 heures. Essayé sur copies jetables (tuile, état de la base, journal) ; l'e-mail passe par le compte SMTP du central (variables `TRACODEX_CENTRAL_SMTP_*`) : **À VÉRIFIER** (envoi réel non essayé ; sans ces variables l'API centrale ne peut pas lire le compte réglé dans l'écran « Envoi des codes »). Voir [vitrine-exploitation.md](vitrine-exploitation.md) § 9.7. Le trou de 17 minutes du § 4 aurait levé l'alerte seulement si le dernier essai avait échoué ou si l'API centrale s'était tue (cause non établie).

## 6. État laissé après l'essai

- **Interrupteur de l'éditeur sur `pharmacie_cloud_dev` : COUPÉ** (lu à la fin de l'essai : `active = f`, `conditions_levees = f`, aucune clé de vitrine enregistrée dans cette base).
- Copies jetables **conservées** (à supprimer par le titulaire quand il le souhaite) : `pharmacie_recette_m`, `pharmacie_cloud_recette_m`. Aucune autre base touchée ; rien supprimé ni restauré.
- Tous les processus de l'essai (API du poste, API centrale, écrans, vitrines A et B, 4 ports) ont été arrêtés par leur numéro de processus ; aucun port occupé en fin d'essai.
- Fichiers de l'essai : `C:\MesAtlassian\demo-tracodex\outils\vitrine-recette\` (outils et données jetables : clés d'essai, certificats d'essai, journaux ; rien dans le dépôt) ; captures : `C:\MesAtlassian\essai-v28-captures\2026-12-01-vitrine-recette\`.
