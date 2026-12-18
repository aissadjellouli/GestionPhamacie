# Plan : installateur Windows et mise à jour automatique (serveur et postes)

> Demande du titulaire (2026-12-18) : « pas installeur windows alors », puis « préparer le plan dans un .md ».
> **Plan seulement : aucun code avant le go du titulaire.** Ligne « Installateur et mises à jour automatiques des postes » de
> `docs/feuille-de-route.md` (« En attente » dans `docs/fonctionnalites.md`).

## 1. Ce qui est constaté aujourd'hui

Une livraison est un **dossier** (`Api`, `Poste`, `scripts`, `manifeste-livraison.json` et `.sig`), fabriqué par
`scripts\mep\creer_livraison.ps1`, apporté sur clé USB et installé **à la main** par un technicien, en PowerShell administrateur, en
suivant `docs/mise-en-production.md` et `docs/procedure-livraison-et-mep.md`. Il n'existe ni `setup.exe`, ni `.msi`, ni mise à jour
automatique.

### Serveur (parcours A de `mise-en-production.md`)

| Étapes | Ce qui se fait | Déjà en programme ? |
|---|---|---|
| 2.1 à 2.4 | PostgreSQL 18 installé, compte `pharma_app`, fuseau horaire, PostgreSQL fermé au réseau | Non (installateur de PostgreSQL, commandes à la main) |
| 3.1, 3.2 | Base, structure, référentiel, séparation des rôles | **Oui** : `scripts\mep\creer_base_officine.ps1` → `Tracodex.Api.exe` |
| 4.2, 4.3 | Copie de `Api`, `scripts`, manifeste ; `verifier_livraison.ps1 -Proteger` | Contrôle oui ; copie à la main |
| 4.4, 4.5 | Secrets de l'API (`secrets-serveur.dat`, DPAPI), réglages | **Oui** : `Tracodex.Api.exe --definir-secret` |
| 4.6 | HTTPS, autorité de la pharmacie | **Oui** : `scripts\certificat_https.ps1` |
| 4.7 | Service Windows | À la main ; compte du service : `scripts\mep\passer-api-compte-service.ps1` |
| 4.8, 4.9 | Contrôle ; sauvegarde de la clé de scellement sur disque externe | À la main |
| 7.x | Pare-feu, écoutes | À la main |

Les 22 scripts livrés ne sont que des lanceurs : leur logique est déjà dans `Tracodex.Api.exe` (commandes d'outil).

### Postes (étapes 5.1 à 5.7)

- WebView2 vérifié ; pilotes des imprimantes et douchette ;
- autorité de la pharmacie copiée depuis la clé USB, **empreinte comparée** à celle notée par le script, puis installée dans les
  racines de confiance de l'ordinateur (`certutil -addstore Root`) ;
- dossier `Poste` copié (ex. `C:\Program Files\Tracodex\Poste`), raccourci vers `Tracodex.exe` (application WPF avec WebView2,
  publiée autonome : aucun .NET à installer) ;
- variables machine `TRACODEX_API` et `TRACODEX_POSTE` ;
- à **chaque version** : tout est recopié à la main, poste par poste (mise à jour, étape 13).

### Mise à jour du serveur (étapes 1 à 13 de la section « Mise à jour »)

Sauvegarde, arrêt du service, mise à jour de la base (`mettre_a_jour_base_officine.ps1`), remplacement de `Api`, `scripts` et du manifeste
(complété le 2026-12-18), démarrage, contrôle ; retour arrière à la main si l'API ne démarre pas.

### Ce qui manque pour une mise à jour automatique (constaté)

- L'API **ne publie pas sa version** : `/api/healthcheck` rend statut, heure, rôle, mais pas de numéro de version.
- Le dossier `Poste` de la livraison **n'est pas copié sur le serveur** : un poste n'a aujourd'hui aucun endroit où chercher la nouvelle version.
- Aucun certificat de signature de code (Authenticode, lot S3, décision ouverte) : programmes et futur installateur **non signés**.

## 2. Ce qui restera manuel quoi qu'on fasse

- Le matériel, le réseau, les pilotes d'imprimantes, la douchette.
- Le transport de l'autorité de la pharmacie par **clé USB** et la **lecture de son empreinte par une personne** (sécurité : jamais par le
  réseau HTTP). L'installateur peut faire la comparaison, pas la remplacer par un téléchargement.
- Les mots de passe (base, secrets, clé de scellement) : **tapés par le technicien**, jamais écrits dans l'installateur.
- La sauvegarde de la clé de scellement et de `super-admin.dat` sur le disque externe.
- Les réglages du titulaire dans l'application (étapes 8 à 12).

## 3. Lot I1 — postes : installateur et mise à jour automatique (le plus grand gain)

### I1.a Installateur du poste

Un paquet d'installation (`Tracodex-Poste-<version>.msi`, voir le choix de l'outil au § 6) qui fait les étapes 5.5 et 5.6 :

1. copie de `Poste` dans `C:\Program Files\Tracodex\Poste`, raccourci sur le bureau et dans le menu Démarrer ;
2. demande l'adresse du serveur et le nom du poste, écrit `TRACODEX_API` et `TRACODEX_POSTE` (variables machine) ;
3. contrôle de WebView2 (refus clair s'il manque) ;
4. **autorité de la pharmacie** : l'installateur demande le fichier (clé USB), affiche l'empreinte calculée et celle attendue, et
   n'installe dans les racines de confiance qu'après confirmation par le technicien ;
5. désinstallation propre (programme, raccourcis, variables ; l'autorité reste, sauf demande).

### I1.b Mise à jour automatique des postes

1. **Le serveur porte le paquet du poste** : la mise à jour du serveur dépose `Poste` (ou le paquet du poste) avec le manifeste signé dans
   `C:\Program Files\Tracodex\Poste-livraison`, contrôlé comme `Api` et `scripts`.
2. **L'API publie sa version** et celle du poste qu'elle porte (nouvelle route, lecture seule, connexion exigée).
3. **Au démarrage du poste, avant la connexion** (jamais pendant une vente ou une session de caisse ouverte) : si la version du serveur est
   plus récente, le poste télécharge le paquet **en HTTPS** depuis le serveur de l'officine (autorité de la pharmacie, déjà de confiance).
4. **Contrôle avant installation** : signature de l'éditeur vérifiée avec les clés publiques de livraison déjà dans le programme
   (`CleLivraison`, même code que le contrôle de démarrage de l'API). Paquet non conforme : refus, message, ligne au journal.
5. **Installation** : l'employé n'est pas administrateur ; la mise à jour passe par un **petit service Windows du poste**
   (« Tracodex Mise à jour », compte système) qui seul a le droit d'installer, et qui ne prend qu'un paquet signé par l'éditeur.
6. **Retour arrière** : si la nouvelle version ne démarre pas, l'ancienne est remise et le titulaire est alerté.

Rien ne vient d'Internet : le poste ne parle qu'au serveur de l'officine.

### I1.c Piste à essayer plus tard : le poste chargé en mémoire (décision du titulaire, 2026-12-18 : « garde l'essai pour plus tard »)

Principe : seul un petit lanceur est installé sur le poste ; à chaque démarrage, il charge notre code (`Tracodex.dll` 11,7 Mo,
`Pharma.Shared.dll` 5,5 Mo, écrans `wwwroot` 0,9 Mo, livraison 18c) depuis le serveur de l'officine, vérifie la signature de l'éditeur et
l'exécute en mémoire. Le moteur .NET, les bibliothèques de Microsoft et le chargeur de WebView2 restent sur le disque.

- **Gain principal** : le poste a toujours la version du serveur, sans paquet, sans service de mise à jour ni droit d'administrateur
  (I1.b disparaît). **Gain secondaire** : notre code n'est plus sur le disque des caisses (un administrateur du poste peut toutefois relever
  la mémoire d'un programme qui tourne).
- **Coûts** : pas de démarrage si aucun serveur ne répond (principal, 2e serveur, PC de secours) ; environ 18 Mo lus à chaque ouverture
  (réseau local).
- **Inconnu, à lever par un essai sur win11-poste1** : l'application WPF + écrans Blazor dans WebView2 fonctionne-t-elle entièrement
  chargée en mémoire (écrans servis depuis la mémoire, code qui cherche son dossier sur le disque, bibliothèques natives) ? Essai :
  lanceur, écrans principaux, une vente.
- Si l'essai réussit, cette piste remplace I1.a et I1.b (proposition du 2026-12-18) ; sinon, I1.a et I1.b restent.

## 4. Lot I2 — serveur : installation et mise à jour guidées

### I2.a Installation neuve

Un assistant (`Tracodex-Serveur-<version>.exe`) qui enchaîne le parcours A en appelant les commandes **déjà présentes** dans
`Tracodex.Api.exe`, avec les contrôles « Attendu » de `mise-en-production.md` affichés à chaque étape :

1. prérequis : version de Windows (24H2 ou plus, ML-KEM/ML-DSA), espace disque, droits administrateur ;
2. PostgreSQL 18 : détecté s'il est installé, sinon installé (*point à vérifier : installation sans écran de l'installateur de
   PostgreSQL et sa licence de redistribution ; à défaut, installé à part avant l'assistant*) ;
3. copie de `Api`, `scripts`, manifeste, `Poste-livraison` ; `verifier_livraison -Proteger` ;
4. base (3.1), secrets (4.4, mots de passe tapés), HTTPS (4.6), service (4.7), compte du service, contrôle (4.8) ;
5. rappel bloquant : sauvegarde de la clé de scellement sur disque externe (4.9), coché par le technicien.

### I2.b Mise à jour du serveur (le gain de sûreté)

Toutes les étapes de la section « Mise à jour » d'un seul tenant, avec **retour arrière automatique** :

1. contrôle du paquet (manifeste signé) **avant** de toucher à quoi que ce soit ;
2. sauvegarde de la base ; arrêt du service ;
3. mise à jour de la base (commande existante) ;
4. remplacement **ensemble** de `Api`, `scripts`, manifeste, `Poste-livraison` (anciens gardés) ;
5. démarrage, healthcheck, lecture du journal (« Livraison : … conformes ») ;
6. **échec au démarrage** : anciens dossiers remis, service relancé, message clair. (Le cas de la livraison 18c, l'API qui ne démarre
   pas, serait revenu tout seul à l'ancienne version.)

### I2.c Plus tard

2e serveur (parcours C) et PC de secours (parcours D) : mêmes briques, après I2.a et I2.b.

## 5. Signature des fichiers (prérequis)

- Sans certificat de signature de code (Authenticode), Windows affiche un avertissement (SmartScreen, « éditeur inconnu ») à chaque
  installation, et un paquet MSIX ne s'installe pas.
- Le certificat est au nom de la société, acheté à une autorité, clé sur support matériel (`docs/protection-du-code.md` § 3, lot S3).
- La mise à jour automatique (I1.b) ne dépend **pas** de lui : elle s'appuie sur la signature de l'éditeur (manifeste), déjà en place.

## 6. Choix de l'outil d'installation

| Outil | Pour | Contre |
|---|---|---|
| **MSI** (fabriqué par un outil libre comme WiX) | Standard Windows ; installation par ordinateur dans `Program Files` ; variables machine, raccourcis, certificat dans les racines : tout est prévu ; installation silencieuse possible | Pas de mise à jour automatique intégrée (faite par I1.b) ; *conditions de licence de l'outil à vérifier pour un usage commercial* |
| **MSIX** | Mise à jour intégrée à Windows | **Signature obligatoire** par un certificat de confiance ; application isolée (écritures dans ses dossiers virtualisées) : à vérifier avec `poste.json`, les variables machine et WebView2 |
| **Programme d'installation maison** (en C#, dans nos programmes) | Tout maîtrisé, réutilise le code existant | Désinstallation, réparation et inventaire Windows à refaire soi-même |

Proposition : **MSI** pour le poste et le serveur, **mise à jour maison** (I1.b, I2.b) appuyée sur le manifeste signé.

## 7. Essais (machines virtuelles, `docs/essai-machines-virtuelles.md`)

Le banc existe : serveur principal (win11), 2e serveur (win11-2), deux caisses (win11-poste1, win11-poste2).

1. Installation neuve d'un poste par le paquet ; désinstallation ; réinstallation.
2. Mise à jour automatique des deux caisses après mise à jour du serveur ; paquet modifié d'un octet : refusé.
3. Mise à jour du serveur réussie, puis mise à jour **volontairement cassée** (API qui ne démarre pas) : retour arrière automatique constaté.
4. Installation neuve d'un serveur sur une VM vierge.

## 8. Ordre proposé

| Lot | Gain | Effort |
|---|---|---|
| Version publiée par l'API, `Poste-livraison` sur le serveur | Prépare tout le reste | Faible |
| I2.b mise à jour du serveur avec retour arrière | Sûreté (plus de serveur bloqué) | Moyen |
| I1.a installateur du poste | Installation des postes en quelques minutes | Moyen |
| I1.b mise à jour automatique des postes | Plus de passage poste par poste | Moyen à fort (service de mise à jour) |
| I2.a installation neuve du serveur | Installation guidée | Moyen à fort |
| Certificat Authenticode | Plus d'avertissement Windows | Achat, délai de l'autorité |

## 9. Questions au titulaire (à trancher avant tout code)

1. **Ordre : commencer par la mise à jour du serveur avec retour arrière (I2.b), puis les postes (I1) ?**
   *Réponse du titulaire :*
2. **Outil : MSI (proposé), MSIX, ou programme d'installation maison ?**
   *Réponse du titulaire :*
3. **Mise à jour des postes : automatique au démarrage du poste (proposé), ou proposée avec un bouton ?** Jamais pendant une vente.
   *Réponse du titulaire :*
4. **PostgreSQL : installé par l'assistant du serveur, ou installé à part avant (comme aujourd'hui) ?**
   *Réponse du titulaire :*
5. **Certificat de signature de code (Authenticode) : l'acheter maintenant ?** Sans lui, avertissement Windows à chaque installation.
   *Réponse du titulaire :*
6. **Postes : poste chargé en mémoire (I1.c) ou poste installé avec mise à jour automatique (I1.a, I1.b) ?** Essai de I1.c reporté
   (2026-12-18).
   *Réponse du titulaire :*
