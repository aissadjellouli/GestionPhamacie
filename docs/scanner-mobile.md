# Scanner mobile

Le préparateur scanne en rayon avec un téléphone ou un terminal Android à laser. Il n'y a rien à installer depuis un store : c'est une page web servie par l'API du PC serveur, sur le Wi-Fi de la pharmacie, à l'adresse `https://<adresse du PC>:5443/mobile/`.

## Usages

| Onglet | Ce qu'on fait | Droit |
| --- | --- | --- |
| **Contrôle** | Scanner une boîte : stock, prix, rayon et réserve, lots avec péremption et niveau d'alerte (seuils de l'Administration). Alertes : lot bloqué (rappel), périmé, boîte déjà vendue, date à vérifier. Confirmer la date d'un lot « date à vérifier » (reprise). Ranger le produit (rayon de vente et réserve). | `stock.consulter` ; `stock.ajuster` pour confirmer une date et ranger |
| **Inventaire** | Inventaire tournant d'un rayon, à l'aveugle : scan de chaque boîte (étiquette interne ou Data Matrix) ou saisie du nombre, date lue pour les lots à vérifier, puis « Terminer ». Les écarts suivent les mêmes règles que sur le poste. Pendant un inventaire complet : « Mes rayons » puis « Autres rayons » (voir plus bas). | `stock.ajuster` |
| **Réception** | Scanner chaque boîte au déballage. Data Matrix : produit, lot, péremption et série sont lus ; une même boîte n'est acceptée qu'une fois. Boîte sans Data Matrix : le code-barres du fabricant donne le produit. Sur le poste, Réceptions, « Importer les scans du mobile » remplit les lignes ; on complète le prix (et le lot pour les boîtes sans Data Matrix), puis on valide sur le poste. Retirer une ligne importée ou abandonner la réception remet ses boîtes en attente sur le mobile. | `achats.receptionner` |

## Inventaire à plusieurs employés (script 230)

Plusieurs employés peuvent compter en même temps, chacun sur son téléphone ou sur un poste. Le titulaire choisit, sur le poste, dans Inventaire, « Seuils de correction », cadre « Comptage à plusieurs employés », bouton « Modifier » :

| Réglage | Choix | Ce que voit l'employé |
| --- | --- | --- |
| Un même produit | **Plusieurs employés peuvent compter le même produit** (par défaut) | La case du lot montre **son** compte. Le total et le détail par employé (« Total 7 : Karim Mansouri 4, Amina Haddad 3 ») s'affichent sous le lot dès qu'un collègue a compté. Taper un nombre remplace seulement son propre compte ; chaque scan ajoute une boîte à son compte (une boîte identifiée n'est comptée qu'une fois, quel que soit l'employé). |
| | **Un seul employé par produit** | Toucher la case d'un lot réserve le produit (tous ses lots) jusqu'à la fin de l'inventaire. Les collègues voient « En cours de comptage par <nom> » à la place de la case et passent au suivant ; le serveur refuse leurs scans et saisies sur ce produit. Le titulaire peut « Libérer » le produit sur le poste (noté au journal) : le compte déjà saisi est gardé ; l'employé suivant voit « Déjà compté : N, par <nom> » et peut **« Repartir de zéro »** (confirmation) : les comptes de tous les lots du produit sont remis à zéro et il recompte tout ; les boîtes identifiées déjà scannées restent comptées à son nom (jamais rescannables dans cet inventaire), noté au journal. |
| Rayons de l'inventaire complet | **Rayons conseillés** (par défaut) | « Mes rayons » d'abord ; puis « Rayons libres » (attribués à personne : « Compter », sans avertissement) et « Rayons des collègues ». « Aider » sur le rayon d'un collègue affiche « Ce rayon est attribué à <nom> » ; « Aider sur ce rayon » confirme, c'est noté au journal (une fois par employé et par rayon). |
| Terminer un rayon | Tous les réglages | Toujours permis avec le droit de compter ; si un **autre** employé a compté dans ce rayon il y a moins de 10 minutes, la question « <nom> a compté il y a N min : terminer quand même ? » s'affiche (« Terminer quand même » / « Annuler »), sur le téléphone comme sur le poste ; la confirmation est notée au journal. |
| | **Rayons imposés** | « Mes rayons » seulement ; le serveur refuse tout comptage sur un rayon qui ne lui est pas attribué. |

Les rayons sont attribués par le titulaire sur le poste : Inventaire, « Inventaire complet », bouton « Répartir les rayons » (un rayon peut avoir plusieurs employés ; « retirer » dans la colonne Employés). Seuls les employés actifs qui ont le droit `stock.ajuster` sont proposés. La répartition ne joue que pendant un inventaire complet en cours ; l'inventaire tournant d'un rayon hors campagne reste ouvert à tout employé qui a `stock.ajuster`.

Liste de contrôle de l'essai réel (Android, iPhone, deux téléphones) : [essai-inventaire-telephone.md](essai-inventaire-telephone.md).

Le code-barres du fabricant ne désigne pas un lot : en Contrôle, la page signale alors tous les lots du produit à retirer (bloqués ou périmés) ou à dater.

## Appareils

| Appareil | Lecture |
| --- | --- |
| Téléphone Android ou iPhone, tout navigateur récent | Caméra (bouton « Caméra ») ou douchette Bluetooth appairée |
| Terminal Android à laser intégré (Zebra, Honeywell, Urovo…) | Laser : il tape le code dans le champ de scan, suivi de Entrée (réglage « clavier » ou « keystroke » du terminal) |

La caméra utilise le détecteur de codes du navigateur quand il lit les Data Matrix (Chrome sur Android) ; sinon (iPhone, Firefox…) la page charge la bibliothèque open source **ZXing** (`@zxing/library` 0.23.0, licence Apache 2.0), servie par le serveur de la pharmacie, sans internet : `src/Pharma.Api/wwwroot/mobile/lib/zxing-0.23.0/` (fichier, licence et provenance). Seule la zone du viseur est analysée.

Les Data Matrix contiennent un séparateur invisible (GS) entre le lot et la série. La caméra le transmet ; pour une douchette ou un laser, il faut activer la transmission des caractères de contrôle GS1 dans son réglage.

## Installation (une fois, sur le PC serveur)

1. En administrateur, lancer (clé USB en `E:\`) :
   ```powershell
   .\scripts\certificat_https.ps1 -DossierApi "<dossier de l'API>" -DossierExport E:\ -FichierSauvegardeAutorite F:utorite-pharmacie.pfx -PareFeu
   ```
   Le script crée l'autorité de certification de la pharmacie (une seule pour tous les PC ; sa clé est sauvegardée une fois dans un PFX protégé par phrase de passe, à ranger au coffre via `-FichierSauvegardeAutorite`, puis non exportable dans le magasin Windows), un certificat pour le PC (noms et adresses ajoutables : `-NomsSupplementaires`, `-AdressesSupplementaires`), le fichier `appsettings.Https.json` (HTTP sur `localhost:5080` seulement, HTTPS sur 5443, aucun secret), exporte le certificat **public** de l'autorité et son empreinte SHA-256 dans le dossier choisi, et ouvre le port 5443 sur le réseau **privé** uniquement. `-WhatIf` simule sans rien écrire. Le détail et les noms/adresses à renseigner (2e serveur, VPN) sont dans `mise-en-production.md`, parcours A, étape 4.6.
2. Redémarrer le service « Tracodex API ».
3. Donner une **adresse IP fixe** au PC serveur dans la box ; sinon relancer le script quand elle change.

## Installation (une fois, sur chaque téléphone)

1. Transmettre `autorite-pharmacie.crt` au téléphone **hors réseau HTTP** ; l'API ne le publie plus. **Jamais par e-mail, messagerie, lien de téléchargement ni réseau en clair.** Avant d'installer, comparer l'empreinte SHA-256 affichée dans les détails du certificat du téléphone avec `empreinte-autorite-pharmacie.txt` : elle doit être identique, caractère pour caractère ; sinon, ne pas installer.
   - Android : copier le fichier par câble USB ou clé USB OTG, puis Paramètres, Sécurité, Chiffrement et identifiants, Installer un certificat, Certificat CA ;
   - iPhone : voir le pas-à-pas ci-dessous.
2. Ouvrir `https://<adresse du PC>:5443/mobile/` et l'ajouter à l'écran d'accueil.

### iPhone : pas-à-pas

L'iPhone n'installe pas un certificat copié par câble comme Android : il le reçoit par **AirDrop** depuis un Mac, ou l'ouvre depuis l'app **Fichiers** (clé USB). Les libellés ci-dessous sont ceux d'iOS en français ; ils peuvent varier légèrement selon la version d'iOS.

1. **Faire arriver le fichier** (une seule des deux façons) :
   - **AirDrop depuis un Mac** : copier `autorite-pharmacie.crt` et `empreinte-autorite-pharmacie.txt` sur le Mac avec la clé USB des postes ; sur le Mac, clic droit sur `autorite-pharmacie.crt`, Partager, AirDrop, choisir l'iPhone ; sur l'iPhone, accepter. iOS affiche « Profil téléchargé ».
   - **App Fichiers et clé USB** : brancher une clé USB-C (iPhone 15 et suivants) ou, sur un iPhone à prise Lightning, une clé Lightning ou un adaptateur Lightning vers USB ; ouvrir l'app Fichiers, Parcourir, la clé, toucher `autorite-pharmacie.crt`. iOS affiche « Profil téléchargé ».
2. **Installer le profil** : Réglages, « Profil téléchargé » (en haut, ou Général, VPN et gestion de l'appareil), toucher le profil « Autorité … pharmacie ».
3. **Vérifier l'empreinte avant d'aller plus loin** : dans le profil, « Plus de détails », toucher le certificat, lire « Empreintes », ligne **SHA-256**. La comparer avec `empreinte-autorite-pharmacie.txt` (sur le PC ou le Mac, pas sur un message reçu). Différente : « Supprimer le profil », ne rien installer, prévenir le titulaire.
4. Identique : « Installer » (code de l'iPhone demandé), puis « Installer » encore.
5. **Confiance totale** : Réglages, Général, Informations, tout en bas « Réglages des certificats », activer l'autorité de la pharmacie, confirmer « Continuer ».
6. Dans Safari, ouvrir `https://<adresse du PC>:5443/mobile/` : la page s'ouvre sans avertissement. Bouton Partager, « Sur l'écran d'accueil ».

Ce pas-à-pas n'a pas encore été déroulé sur un vrai iPhone (voir les limites ci-dessous et la liste d'essai).

## Sécurité

- Connexion avec le compte de l'employé ; chaque action est revérifiée par le serveur avec ses droits. Le jeton est gardé pour l'onglet seulement (`sessionStorage`) et disparaît à sa fermeture.
- La page n'affiche aucune donnée de patient. Le motif d'un blocage de lot, saisi librement, peut citer un patient : il n'est jamais envoyé au téléphone (seulement « bloqué (rappel) »). Un test le vérifie.
- Le port https n'est ouvert que sur le réseau privé ; rien n'est exposé sur internet. Aucun port HTTP en clair n'est ouvert sur le réseau.
- Les données affichées sont insérées comme du texte, jamais comme du HTML.

## Limites connues

- À vérifier avec le vrai matériel : réglage GS1 des douchettes et terminaux, qualité de lecture des petits Data Matrix par la caméra selon les téléphones. La lecture par ZXing a été testée avec une caméra simulée (Data Matrix GS1 lu et rapproché du lot), pas encore sur un vrai iPhone.
- Installation du certificat sur iPhone (AirDrop ou Fichiers) et emplacement exact de l'empreinte SHA-256 selon la version d'iOS : à confirmer lors de l'essai réel ([essai-inventaire-telephone.md](essai-inventaire-telephone.md)).
