# Procédure de livraison et de mise en production de Tracodex

> Guide unique, de la fabrication d'une livraison jusqu'à l'installation chez une officine. Il est fait pour l'éditeur et pour
> l'installateur, sans connaître le code. Il **met en ordre** ce qui est dispersé dans les autres documents, sans les remplacer :
> le détail (A01 à A79, B-01 à B-16, C-01 à C-27, F1 à F8) reste dans [manuel-mep.md](manuel-mep.md) ; la protection du code
> dans [protection-du-code.md](protection-du-code.md) (§ 9, § 10).
>
> **Statut (2026-11-29, mis à jour le 2026-12-16)** : rédigé à partir des sources (scripts, code, procédures). Mise à jour du
> 2026-12-16 : contrôle des scripts d'init avant fabrication (§ 2.0), script `245b` à la création et à la mise à jour de la base
> (§ 3.3, § 4.5). **Aucune installation réelle chez un client
> n'a encore été faite** avec le manifeste signé (protection-du-code.md § 10.4). Les points marqués **[À VÉRIFIER]** sont des
> décisions ou des faits non confirmés ; ne pas les inventer.

## Sommaire

0. Vue d'ensemble et règles absolues
1. Chez l'éditeur, une seule fois
2. Chez l'éditeur, à chaque version
3. Chez l'officine, installation neuve
4. Chez l'officine, mise à jour d'une version
5. Dépannage
6. Sur le PC de développement
7. Points ouverts [À VÉRIFIER]

---

## 0. Vue d'ensemble et règles absolues

### 0.1 Qui fait quoi

| Rôle | Où il travaille | Fait |
|---|---|---|
| **Éditeur** | PC des sources (dépôt `C:\MesAtlassian\pharmaofficine`), PowerShell dans sa propre fenêtre | Clés, fabrication, signature, contrôle, paquet d'essai, correctifs |
| **Installateur** (technicien) | PC serveur et postes de l'officine, PowerShell **en administrateur** | Installation, mise à jour, dépannage |
| **Titulaire** | Application (Administration), et PC serveur pour le super admin | Identité, offre (code d'activation), postes, sauvegardes, comptes |

### 0.2 Le chemin d'une livraison

```
PC des sources (éditeur)                                   Officine
------------------------                                   --------
creer_livraison.ps1  ->  dossier de livraison  ->  clé USB  ->  verifier_livraison.ps1
  (publication, nettoyage,   Api\ Poste\ scripts\               (contrôle du manifeste)
   obfuscation, Authenticode   manifeste-livraison.json/.sig           |
   optionnel, MANIFESTE SIGNÉ)                                  C:\Program Files\Tracodex
                                                                 Api\  scripts\  manifeste
```

### 0.3 Règles absolues (à lire avant toute étape)

- **Jamais** de mot de passe, de clé ou de phrase de passe **dans une commande**, dans un courriel, dans un outil d'assistance
  ou dans `appsettings*.json`. Les scripts les demandent à l'écran.
- **Clés de l'éditeur** : hors du dépôt, hors du PC de l'officine, sur clé USB rangée à part, mot de passe noté à part.
- **Ne jamais contourner un refus** de contrôle (fichier modifié, script refusé). La seule sortie est une livraison d'origine
  ou un **nouveau manifeste signé** par l'éditeur (§ 5.1).
- **Ne jamais copier** le dossier `scripts` du dépôt sur une officine : seul le dossier `scripts` de la livraison est installé.
- **Tous les scripts d'administration se lancent en administrateur**, depuis le dossier qui contient `scripts` (sauf indication).
- Exemples de cette page : valeurs **fictives** (`tracodex`, `E:\`, `192.168.1.10`, `Caisse 1`). Remplacer les `<...>`.
- **Avant toute action sur une base** : sauvegarde lisible (`pg_restore --list`), voir § 3.12 et § 4.2.

### 0.4 Chemins de production (noms officiels)

| Élément | Valeur |
|---|---|
| Programme de l'API | `C:\Program Files\Tracodex\Api\Tracodex.Api.exe` |
| Programme du poste | `C:\Program Files\Tracodex\Poste\Tracodex.exe` |
| Scripts installés | `C:\Program Files\Tracodex\scripts\` (emplacement officiel, validé par le titulaire le 2026-11-29) |
| Manifeste installé | `C:\Program Files\Tracodex\manifeste-livraison.json` et `.sig` |
| Données (secrets, clés, GED, sauvegardes locales) | `C:\ProgramData\Tracodex\` |
| Journaux | `C:\Logs\Tracodex\Api`, `C:\Logs\Tracodex\Poste`, `C:\Logs\Tracodex\Scripts` |
| Service Windows | « Tracodex API » (compte virtuel `NT SERVICE\Tracodex API`) |
| Port HTTPS des postes | `5443` (le port `5080` n'écoute que sur le PC serveur) |
| Variables | `TRACODEX_API`, `TRACODEX_POSTE` (postes) ; `TRACODEX_CENTRAL_*` (central) |

---

## 1. Chez l'éditeur, une seule fois

### 1.1 Outils

| Outil | Version | État | Remarque |
|---|---|---|---|
| SDK .NET | 10.x | à installer sur le PC des sources | `dotnet --version` doit répondre `10.x`. Les livraisons de production sont fabriquées par l'éditeur sur ce poste de fabrication (décision du titulaire du 2026-11-29) ; la clé privée de livraison reste chez le titulaire et n'est fournie qu'au moment de la signature. |
| .NET Reactor (obfuscateur) | 7.7.2.0 | installé et **activé** le 2026-11-27 | Installé dans `%LOCALAPPDATA%\Programs\dotNET_Reactor` ; `dotNET_Reactor.Console.exe` est le seul utilisé. Licences `license.license` et `license.v3lic` rangées **hors dépôt** (`C:\MesAtlassian\NetReactor`). **[À VÉRIFIER : type de licence achetée, Single Developer ou Company]** |
| Outils C++ de Visual Studio | — | **non nécessaires** | Décision du titulaire du 2026-11-29 : API et poste livrés autonomes, pas de compilation native (protection-du-code.md § 10.7). |
| Certificat de signature de code | — | **non acheté** | Voir § 1.4. |

Contrôle du SDK :
```powershell
dotnet --version
```
**Attendu** : une version `10.x`. **Si ça ne marche pas** : installer le SDK, puis rouvrir PowerShell.

### 1.2 Les deux paires de clés de livraison (principale et secours)

Une **paire dédiée aux livraisons** est distincte de la paire des **codes d'offre** (décision Q2 du 2026-11-29). Ne pas mélanger.

| | Clés de livraison (manifeste) | Clés de l'offre (codes d'activation) |
|---|---|---|
| Sert à | signer `manifeste-livraison.sig` | signer les codes `PO1.…` |
| Clé publique dans le programme | `CleLivraison.PrincipaleBase64` et `SecoursBase64` (`src/Pharma.Application/Livraison/ManifesteLivraison.cs`) | `CleEditeur` (`src/Pharma.Application/Offre/ActivationOffre.cs`) |
| État | **À générer** : les deux constantes sont vides, aucune livraison réelle ne peut être fabriquée | **Faite** le 2026-11-26 (procedure-cle-editeur.md § 1 et § 2) |

**Génération (une fois, les deux paires)** : ouvrir PowerShell, sans droits administrateur, dans le dépôt :
```powershell
cd C:\MesAtlassian\pharmaofficine
New-Item -ItemType Directory -Force E:\cles\livraison, F:\cles\livraison-secours
dotnet run --project src\Pharma.Editeur -c Release -- generer-cle --dossier E:\cles\livraison
dotnet run --project src\Pharma.Editeur -c Release -- generer-cle --dossier F:\cles\livraison-secours
```
Le mot de passe est demandé deux fois (12 caractères minimum, **un mot de passe différent par paire**). Il n'apparaît pas à l'écran.

- **Attendu** : « Clé créée : … » puis la clé publique (une ligne en base64, qui commence en général par `MFkw`). Le dossier contient `cle-editeur.pem` (chiffrée) et `cle-editeur-publique.txt`.
- **Refus** (rien n'est écrit) : « Mot de passe trop court », « Les deux mots de passe diffèrent », « Une clé existe déjà » (une clé n'est jamais écrasée).
- **Si ça ne marche pas** : `dotnet build src\Pharma.Editeur -v q -nologo` ; l'outil doit compiler.
- **Nom de l'exécutable** : l'assembly s'appelle `Tracodex.Editeur` ; les procédures utilisent `dotnet run --project src\Pharma.Editeur`. **[À VÉRIFIER : emplacement de `Tracodex.Editeur.exe` une fois compilé.]**

**Où ranger** :

| Élément | Lieu | Règle |
|---|---|---|
| `cle-editeur.pem` de la principale | clé USB n° 1, lieu A | Jamais dans le dépôt, un nuage synchronisé, un courriel |
| `cle-editeur.pem` de la secours | clé USB n° 2, lieu B | Lieu différent de la principale |
| Les deux mots de passe | papier ou gestionnaire, **à part** des clés | Jamais le même mot de passe pour les deux |
| `cle-editeur-publique.txt` | à côté du programme pour l'intégration (§ 1.3) | Une clé publique n'est pas secrète |

**Sauvegarde** : copier chaque `.pem` sur sa clé USB. Contrôler qu'un mot de passe ouvre sa clé :
```powershell
dotnet run --project src\Pharma.Editeur -c Release -- cle-publique --cle E:\cles\livraison\cle-editeur.pem
```
**Attendu** : la même ligne que dans `cle-editeur-publique.txt`. Pour la paire de secours, même commande avec son fichier.

**Si la clé est perdue ou volée** : la secours signe (§ 2.6). Si les deux sont perdues : nouvelle paire, nouvelle version du programme et **nouvelle livraison complète** (les clés publiques sont dans le programme).

### 1.3 Inscrire la clé publique dans le programme

1. Ouvrir `src/Pharma.Application/Livraison/ManifesteLivraison.cs`, classe `CleLivraison`.
2. `PrincipaleBase64` = contenu de `cle-editeur-publique.txt` de la paire principale ; `SecoursBase64` = celui de la paire de secours.
3. Compiler et lancer les tests (`dotnet test` sur `tests/Pharma.Application.Tests` et `tests/Pharma.Architecture.Tests`, filtrer par `LivraisonSigneeTests` si besoin).
4. Une version du programme contenant ces clés est nécessaire **avant** toute fabrication de livraison.

> Une clé publique ne se change qu'avec une nouvelle version du programme. Ne jamais la mettre dans un fichier de configuration.

### 1.4 Certificat de signature de code (Authenticode) : en attente d'achat

| Point | État |
|---|---|
| Achat | **Non fait.** Décision ouverte (Q4 de protection-du-code.md § 10.3). |
| Type | OV ou EV, au nom de la société **[À VÉRIFIER]** |
| Support | jeton USB ou signature en ligne **[À VÉRIFIER]** |
| Fournisseur | **[À VÉRIFIER : fournisseur du certificat de signature de code, non choisi]** |
| Accès et paiement depuis l'Algérie | **[À VÉRIFIER auprès du fournisseur]** |
| Serveur d'horodatage | obligatoire pour un certificat réel (`-Horodatage`) **[À VÉRIFIER : URL fournie par le fournisseur]** |

Sans ce certificat, la fabrication affiche « programmes et scripts NON signés en Authenticode » : seul le manifeste signé protège
la livraison. Ce n'est pas bloquant. Le jour de l'achat, le certificat s'installe sur le PC des sources et se passe par son
**empreinte** (`-Certificat`, voir § 2.1 et § 2.2). Le certificat public doit ensuite être installé comme « éditeur approuvé » sur
les PC (`TrustedPublisher`) avant la politique `AllSigned` (protection-du-code.md § 10.5).

---

## 2. Chez l'éditeur, à chaque version

### 2.0 Avant de fabriquer

- [ ] Tests verts sur le dépôt (`dotnet test -v q --nologo`, filtrer si besoin).
- [ ] Scripts de base à jour (`database\init\officine\01_schema.sql` régénéré, un script `NNN` par changement de schéma : règle du dépôt).
- [ ] Inits égales à la suite des scripts, contrôlées par les tests (PostgreSQL local joignable ; sinon ces tests sont **ignorés**,
      pas réussis : vérifier « ignorée(s) : 0 ») :

      | Base | Init | Test |
      |---|---|---|
      | Officine | `database\init\officine\` | `InitEquivalentSuiteMigrationsTests` (Pharma.Architecture.Tests) |
      | Central | `database\init\cloud\` | `InitCentralEquivalentScriptsTests` (Pharma.Cloud.Tests) |
      | Service patient | `database\init\qarib\` | `SchemaTests` (Pharma.Patient.Tests) |

- [ ] Scripts PowerShell de l'init et de la mise en production contrôlés : `ScriptsMepTests`, `ScriptsLivraisonTests`,
      `NettoyageLivraisonTests`, `MarqueurRejeuReglagesTests` (Pharma.Architecture.Tests), `OutilsLivraisonTests` (Pharma.Application.Tests).
- [ ] Ces tests trouvent le dépôt et la base depuis leur dossier de compilation : les lancer depuis le dossier habituel du projet
      (`dotnet test tests\<projet> --filter ...`), pas depuis une copie compilée ailleurs (sinon « Racine du dépôt introuvable »).
- [ ] Bases de l'éditeur à jour avec les mêmes scripts que la livraison (développement, essai, central), chacune sauvegardée avant
      (`pg_dump -Fc` ; base centrale : copie `CREATE DATABASE … TEMPLATE …`, car `pg_dump` y est refusé par la sécurité par ligne forcée).
- [ ] Clé de livraison **principale** disponible (clé USB n° 1, mot de passe connu) ; clé publique intégrée dans la version (§ 1.3).
- [ ] Dossier de sortie **inexistant ou vide** (`creer_livraison.ps1` refuse un dossier non vide sans `-Remplacer`).

### 2.1 Fabriquer la livraison

Depuis le dossier du dépôt, dans PowerShell :
```powershell
cd C:\MesAtlassian\pharmaofficine
.\scripts\mep\creer_livraison.ps1 -Sortie D:\Livraison -ClePrivee E:\cles\livraison\cle-editeur.pem
```
Avec certificat Authenticode réel (quand il existe) :
```powershell
.\scripts\mep\creer_livraison.ps1 -Sortie D:\Livraison -ClePrivee E:\cles\livraison\cle-editeur.pem `
    -Certificat <empreinte du certificat> -Horodatage <adresse du serveur d'horodatage>
```

Ce que fait le script, dans l'ordre :

| Étape | Résultat |
|---|---|
| Publication de l'API (`Api\`) et du poste (`Poste\`), win-x64, **autonomes** (runtime .NET inclus, rien à installer chez le client) | `Api\Tracodex.Api.exe`, `Api\database\`, `Poste\Tracodex.exe` |
| Nettoyage (`nettoyer_livraison.ps1`) : pas de `.pdb`, pas de configuration de développement, SQL et PowerShell sans commentaires | — |
| Obfuscation de nos assemblys par .NET Reactor **en version complète** (`-licensed`) | une version « d'essai » refuse : code 101 |
| `scripts\` : seulement les scripts utiles en officine (liste fermée, 23 scripts depuis le 2026-12-13, protection-du-code.md § 10.6 ; point 17 du § 7) ; leur logique est dans l'outil compilé (protection-du-code.md § 10.8) | `scripts\` |
| Signature Authenticode, si `-Certificat` est donné | `.exe`, `Pharma.*.dll` et `.ps1` signés |
| Manifeste signé (SHA-256 et taille de chaque fichier de `Api`, `Poste`, `scripts`, runtime compris) | `manifeste-livraison.json` et `manifeste-livraison.sig` |
| Garde ajoutée en tête de chaque script livré | — |
| **Dossier technique de la version** (conformité fiscale, F4) : `dossier_technique_livraison.ps1`, une fois la livraison terminée | `<Sortie>-dossier-technique\<version>_script-NNN_<date>\` (**hors de la livraison**, jamais livré) |

**Attendu** : le dossier `D:\Livraison` contient `Api\`, `Poste\`, `scripts\`, `manifeste-livraison.json` et `manifeste-livraison.sig`.
Les fichiers de correspondance (`.nrmap`, qui décodent une trace d'erreur) sont rangés **hors** de la livraison, dans
`D:\Livraison-correspondances\<date-heure>\`. **Les archiver avec la version ; ne jamais les mettre sur la clé USB ni en officine.**

**Dossier technique de la version (obligation fiscale, docs/conformite-fiscale.md § 6.1)** : à la fin de chaque fabrication réussie, `creer_livraison.ps1` appelle `dossier_technique_livraison.ps1`, qui écrit
`D:\Livraison-dossier-technique\<version>_script-<dernier script>_<AAAAMMJJ-HHMMSS>\` (emplacement réglable par `-DossierTechnique`) : description des traitements fiscaux, extraits de `regles-metier.md`
(caisse et ventes, journal et audit, intégrité, journal fiscal, sauvegardes), `base-de-donnees.md`, liste des scripts SQL livrés avec leur SHA-256, manifeste signé, empreinte de chaque fichier du dossier.
Ce dossier est **hors du paquet livré** (jamais sur la clé USB), en lecture seule, **jamais effacé ni écrasé par le script** (même pour une fabrication d'essai : suffixe `-essai`). **À faire par l'éditeur** : le déplacer dans
son archivage, le sauvegarder hors du PC, le garder **6 ans après l'année de la version**, avec l'étiquette git de la version (le dossier note le commit des sources et si des fichiers étaient modifiés).

**Registre des engagements délivrés** : à chaque engagement remis à une officine, ajouter une ligne :
```powershell
Tracodex.Editeur engagement-ajouter --registre E:\Editeur\registre-engagements.jsonl --officine "<nom>" --agrement "<n° d'agrément>" --version "<version livrée>" --signataire "<nom du signataire>"
Tracodex.Editeur engagement-lister --registre E:\Editeur\registre-engagements.jsonl
```
Chaque ligne porte le SHA-256 de la précédente ; `engagement-lister` contrôle la chaîne (code 1 si elle est rompue : ne pas compléter, comparer à la sauvegarde). Noter ailleurs l'empreinte de tête affichée : la suppression de la dernière ligne ne se voit que par elle.

**Si ça ne marche pas** :

| Message | Cause | Action |
|---|---|---|
| Outil d'obfuscation introuvable | Reactor absent | Installer (§ 1.1), ou `-Obfuscateur <chemin de dotNET_Reactor.Console.exe>`. `obfusquer_livraison.ps1 -ChercherOutil` le vérifie seul. |
| Code 101 / version d'essai | Licence non activée sur ce PC | Refaire l'activation (protection-du-code.md § 9.3) |
| Clé publique ne correspond pas à `CleLivraison` | Mauvaise clé, ou clé publique non intégrée | Utiliser la clé principale ; sinon intégrer la clé (§ 1.3) |
| Dossier non vide | Sortie déjà utilisée | Choisir un autre dossier, ou `-Remplacer` (efface) |
| `NON signés en Authenticode` | Pas de `-Certificat` | Normal tant que le certificat n'est pas acheté (§ 1.4) |

**Ne jamais livrer** une fabrication faite avec `-SansObfuscation`, `-SansManifeste`, `-CleEssai` ou `-CertificatEssai` : ce sont
des essais (le manifeste est marqué « essai » ou absent).

### 2.2 Signature Authenticode

La signature est faite **par `creer_livraison.ps1 -Certificat`** (qui appelle `signer_livraison.ps1` au bon moment : après
l'obfuscation, avant le manifeste). **Ne pas lancer `signer_livraison.ps1` à la main sur une livraison déjà manifestée** : le
manifeste ne correspondrait plus aux fichiers et l'API refuserait de démarrer.

- Certificat de test (essai seulement, la livraison ne se livre jamais) : `creer_livraison.ps1 -CertificatEssai`.
- **Attendu** (certificat réel) : chaque fichier signé puis contrôlé avec `Get-AuthenticodeSignature`, statut `Valid`.
  Le contrôle de `signer_livraison.ps1` refuse une livraison dont un fichier n'est pas signé par le bon signataire.

### 2.3 Contrôler la livraison

```powershell
.\scripts\verifier_livraison.ps1 -Racine D:\Livraison
```
- **Attendu** : `[OK] Livraison conforme au manifeste signé : N fichier(s) contrôlés (Api, Poste, scripts).`
- **Si refus** : un fichier est modifié, absent ou ajouté ; le nom est affiché. Ne pas le « corriger » à la main : refaire la
  fabrication (§ 2.1), ou traiter le correctif (§ 2.6).
- Équivalent de l'outil : `dotnet run --project src\Pharma.Editeur -c Release -- verifier-livraison --dossier D:\Livraison`.

### 2.4 Paquet d'essai (pour un pharmacien qui veut essayer)

```powershell
.\scripts\creer_paquet_essai.ps1 -Sortie D:\Paquets\Tracodex-essai -Zip -ClePrivee E:\cles\livraison\cle-editeur.pem
```
- Le paquet contient `api\`, `poste\`, `database\` (données fictives), `scripts\`, `installer.ps1`, `demarrer.cmd`, `LISEZMOI.txt`.
  **Aucune clé ni mot de passe** n'y est mis : `installer.ps1` les tire au sort sur le PC du pharmacien.
- Il **n'est publié nulle part** et ne se remet qu'à un essai. Avec une clé de test : `-CleEssai` (paquet marqué « essai », jamais remis).
- Côté pharmacien : `scripts\paquet\installer.ps1` (paramètres `-PgBin`, `-Port`, `-Recreer`, `-Force`) crée la base de
  démonstration ; `demarrer.cmd` lance l'API puis le poste. Base d'essai, jamais une officine réelle.

### 2.5 Ce qu'on met sur la clé USB

| Contenu | Chemin sur la clé |
|---|---|
| Dossier de livraison complet | `E:\<livraison>\` : `Api\`, `Poste\`, `scripts\`, `manifeste-livraison.json`, `manifeste-livraison.sig` |
| Les correspondances | **jamais** |
| Clés de l'éditeur | **jamais** (clés de l'éditeur sur une autre clé USB) |
| Certificat HTTPS de l'officine | fabriqué sur place (§ 3.6), pas dans la livraison |

Le **manifeste** doit toujours accompagner `Api`, `Poste` et `scripts` : sans lui, l'API refuse de démarrer.

### 2.6 Correctif urgent : sortie de secours (décision Q3 du 2026-11-29)

Un fichier livré doit changer (correctif, fichier abîmé). **Ne jamais demander au client de modifier un fichier.** Choisir :

| Cas | Procédure |
|---|---|
| Correctif sur plusieurs fichiers, ou version nouvelle | Refaire une livraison complète (§ 2.1) : nouveau manifeste signé. |
| Un seul fichier validé | Copier la livraison d'origine dans un dossier de travail, remplacer le fichier, puis : `dotnet run --project src\Pharma.Editeur -c Release -- signer-livraison --cle E:\cles\livraison\cle-editeur.pem --dossier <copie>` (ajouter `--essai` seulement pour un essai). Vérifier avec `verifier-livraison --dossier <copie>`. |
| Livraison refusée par erreur chez le client | Réinstaller la livraison d'origine (clé USB), puis `verifier_livraison.ps1`. |

Dans le cas « un fichier », l'éditeur remet au client **le fichier et les deux fichiers de manifeste** ; le technicien les copie
(en administrateur), puis lance `verifier_livraison.ps1`.

**Attention** : `signer-livraison` écrit un nouveau manifeste **pour toute la copie**. Ne lancer que sur une copie qui contient exactement la livraison d'origine plus le fichier corrigé.

Clé de secours : si la paire principale est perdue ou volée, utiliser la paire de secours (`cle-editeur.pem` de la clé USB n° 2),
puis refaire les clés (§ 1.2) et une version complète.

---

## 3. Chez l'officine, installation neuve

**Ordre à respecter** : PostgreSQL, puis la livraison copiée, puis la base, puis les secrets, puis HTTPS, puis le service, puis les postes,
puis l'offre, puis la synchronisation. **Le service ne se démarre jamais avant le HTTPS** (sinon l'API refuse, § 5).

### 3.0 Préparer (J-15 à J-7)

| Action | Attendu | Détail |
|---|---|---|
| Matériel : PC serveur allumé en permanence, **onduleur**, veille désactivée, une caisse par poste, imprimantes, deux disques externes, une clé USB pour certificats | Tout branché | manuel-mep.md A01 |
| Windows : poste de caisse Windows 10 (2004) ou plus ; PC serveur Windows 10 ou Server 2016 minimum, **Windows 11 Pro 24H2 ou Server 2025 recommandé** | Version notée | manuel-mep.md A02 |
| IP fixe sur le PC serveur (`ipconfig`) | Adresse notée | A03 |
| Infos de la pharmacie (identité, RC, NIF, NIS, AI, n° Chifa, employés, organismes) | Papier prêt | A04 |
| Réglage du fuseau (Algérie, UTC+1) | `Get-TimeZone` affiche `(UTC+01:00) Afrique centrale - Ouest` | voir ci-dessous |

```powershell
Set-TimeZone -Id "W. Central Africa Standard Time"
Get-TimeZone
```
**Si ça ne marche pas** : Paramètres, Heure et langue, Date et heure, Fuseau horaire. Une heure fausse décale les dates des ventes.

### 3.1 PostgreSQL 18 (PC serveur)

1. Installer PostgreSQL 18 (avec `psql` et `pg_dump`). Noter le mot de passe de `postgres` (au coffre). Garder le port `5432`.
2. Vérifier :
```powershell
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" --version
Get-Service postgresql* | Select-Object Name, Status, StartType
Get-NetTCPConnection -LocalPort 5432 -State Listen | Select-Object LocalAddress
```
- **Attendu** : `psql (PostgreSQL) 18…` ; service `postgresql-x64-18` `Running` et `Automatic` ; écoute seulement sur `127.0.0.1` et `::1`.
- **Si ça ne marche pas** : relancer l'installeur ; vérifier qu'aucune autre version n'occupe le port 5432 ; si PostgreSQL écoute sur le réseau, remettre `listen_addresses = 'localhost'` dans `postgresql.conf`.

Définir `$psql` pour la suite : `$psql = "C:\Program Files\PostgreSQL\18\bin\psql.exe"`.

### 3.2 Copier la livraison et la contrôler

1. **Depuis la clé USB, avant toute copie** : contrôle du manifeste.
```powershell
E:\<livraison>\scripts\verifier_livraison.ps1 -Racine E:\<livraison>
```
Attendu : `[OK] Livraison conforme au manifeste signé`. **Si refus** : § 5.1, ne rien copier.

2. Copier sur le PC serveur :
```powershell
New-Item -ItemType Directory -Force "C:\Program Files\Tracodex" | Out-Null
Copy-Item -Recurse -Force "E:\<livraison>\Api" "C:\Program Files\Tracodex\"
Copy-Item -Recurse -Force "E:\<livraison>\scripts" "C:\Program Files\Tracodex\"
Copy-Item -Force "E:\<livraison>\manifeste-livraison.json", "E:\<livraison>\manifeste-livraison.sig" "C:\Program Files\Tracodex\"
Test-Path "C:\Program Files\Tracodex\Api\Tracodex.Api.exe"
```
- **Attendu** : `True`.
- **Emplacement officiel** du dossier `scripts` : `C:\Program Files\Tracodex\scripts` (validé par le titulaire le 2026-11-29), à côté de `Api`, `Poste` et du manifeste.
- **Ne jamais copier** le dossier `scripts` du dépôt : il contient les versions commentées et des scripts de développement.

3. Contrôler après copie, puis poser les droits :
```powershell
cd "C:\Program Files\Tracodex"
.\scripts\verifier_livraison.ps1
.\scripts\verifier_livraison.ps1 -Proteger
```
- **Attendu** : `[OK] …` ; `-Proteger` pose les droits : `Api` et `Poste` en lecture et exécution pour les utilisateurs ; `scripts` fermé aux utilisateurs (système, administrateurs et compte du service seulement).
- **Si ça ne marche pas** : `-Proteger` demande PowerShell **en administrateur**. Le droit de lecture de `scripts` pour le compte du service est donné plus tard (§ 3.7).

4. Dossier des journaux (sur le PC serveur, puis sur chaque poste avec `-Roles Poste`) :
```powershell
.\scripts\mep\creer_dossier_journaux.ps1 -WhatIf
.\scripts\mep\creer_dossier_journaux.ps1
```
- **Attendu** : `[OK]` pour `C:\Logs\Tracodex\Api` (et `…\Poste` sur les postes).
- Facultatif pour le fonctionnement ; utile pour la sécurité des journaux. **Non essayé en réel avec les droits réglés** (à faire à la première installation).

### 3.3 La base : `creer_base_officine`

```powershell
cd "C:\Program Files\Tracodex"
.\scripts\mep\creer_base_officine.ps1 -Base tracodex -DossierDepot "C:\Program Files\Tracodex\Api" -WhatIf
.\scripts\mep\creer_base_officine.ps1 -Base tracodex -DossierDepot "C:\Program Files\Tracodex\Api"
```
- `-WhatIf` d'abord : affiche le plan sans rien créer.
- Le script crée le compte `pharma_app` (avec `CREATEDB`) et la base, passe `01_schema.sql`, `02_fuseau_horaire.sql` et `03_seed_referentiel.sql`, puis avec `postgres` `04_111b_roles_integrite.sql` (séparation des rôles), `05_163b_droit_identifiant_base.sql`, `06_166b_droit_promotion_base.sql` et `07_245b_connexions_visibles_sonde.sql` (le relevé de sécurité de la base voit toutes les connexions), et contrôle le résultat. Les mots de passe sont saisis à l'écran (12 caractères minimum pour `pharma_app`, à noter au coffre).
- `101b` n'est **jamais** lancé par ce script. Ne jamais lancer `database\data\9xx_*.sql`.
- **Attendu** : « Terminé », code de sortie `0` (`$LASTEXITCODE`), « Référentiel chargé. Connexion : titulaire / Provisoire-2026 (à changer à la première connexion). »
- **Si ça ne marche pas** :

| Message | Action |
|---|---|
| « La base existe déjà » | Normal si relancé. Ne pas la supprimer sans décision humaine (manuel-mep.md A7). |
| « L'en-tête de 01_schema.sql ne cite pas 001 à NNN » | Init en retard : rien n'a été fait ; prévenir l'éditeur. |
| « à exécuter par un superutilisateur » | Le compte administrateur n'est pas `postgres` (`-CompteAdmin`). |

Contrôle indépendant (facultatif) :
```powershell
& $psql -h localhost -U pharma_app -d tracodex -tAc "show timezone"
```
**Attendu** : `Africa/Algiers`.

**Droits de promotion (2e serveur seulement, sans effet sinon)** :
```powershell
& 'C:\Program Files\PostgreSQL\18\bin\psql.exe' -h localhost -U postgres -d tracodex -Atc "SELECT has_function_privilege('pharma_app', 'pg_promote(boolean, integer)', 'EXECUTE')"
```
**Attendu** : `t`. **Si `f`** : passer `166b` sur la base (commande exacte dans manuel-mep.md A17). Ne jamais le faire sur la base système `postgres`.

### 3.4 Secrets de l'API (fichier protégé, jamais dans `appsettings`)

Ouvrir une fenêtre PowerShell **en administrateur**. Aucune session Windows d'employé sur ce PC.

1. Générer la clé de signature des jetons (72 caractères). La noter au coffre, puis effacer l'écran :
```powershell
$alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789"
$octets = New-Object byte[] 72
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($octets)
$cle = -join ($octets | ForEach-Object { $alphabet[$_ % $alphabet.Length] })
$cle
Clear-Host
```
2. Écrire les secrets (la valeur passe par l'entrée standard, jamais en argument) :
```powershell
$exe = "C:\Program Files\Tracodex\Api\Tracodex.Api.exe"
$cle | & $exe --definir-secret Jwt:Cle
$mdp = Read-Host "Mot de passe de pharma_app" -AsSecureString
$clair = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($mdp))
"Host=localhost;Port=5432;Database=tracodex;Username=pharma_app;Password=$clair" | & $exe --definir-secret ConnectionStrings:Pharmacie
$cle = $null; $clair = $null
& $exe --verifier-secrets
[Environment]::SetEnvironmentVariable("Chifa__DossierExport", "<dossier d'export de CHIFA-Officine>", "Machine")
```
- **Attendu** : `Jwt:Cle : présente (72 caractères), empreinte …` et `ConnectionStrings:Pharmacie : présente (hôte localhost, base tracodex)`. Jamais une valeur affichée.
- **Si ça ne marche pas** : « Refusé : … » : relancer en administrateur. « d'au moins 64 caractères » : régénérer la clé.
- **Installation déjà faite avec des variables machine** : `.\scripts\mep\migrer-secrets-serveur.ps1 -Redemarrer` (copie, contrôle, puis retrait des variables).
- Ne jamais mettre la clé ni le mot de passe dans `appsettings.json`, dans le dépôt, ni dans un courriel.

### 3.5 HTTPS : une seule autorité pour toute la pharmacie

Deux clés USB : **postes** (`E:\`, certificat public) et **coffre** (`F:\`, clé privée de l'autorité).

1. Essai à blanc (rien n'est écrit, aucune phrase demandée) :
```powershell
cd "C:\Program Files\Tracodex"
.\scripts\certificat_https.ps1 -DossierApi "C:\Program Files\Tracodex\Api" -DossierExport E:\ -FichierSauvegardeAutorite F:\autorite-pharmacie.pfx -PareFeu -WhatIf
```
- **Attendu** : chaque action en `[SIMULATION]`, fin « rien n'a été modifié ».

2. Lancement réel, clé du coffre branchée sur `F:\` :
```powershell
.\scripts\certificat_https.ps1 -DossierApi "C:\Program Files\Tracodex\Api" -DossierExport E:\ -FichierSauvegardeAutorite F:\autorite-pharmacie.pfx -PareFeu
```
- Saisir une **phrase de passe** (12 caractères minimum), deux fois. La noter sur papier, au coffre, **à part** de la clé USB.
- Noter l'**empreinte SHA-256** de l'autorité affichée (aussi dans `E:\empreinte-autorite-pharmacie.txt`).
- Noms et adresses supplémentaires (seulement ce qui sert, par exemple l'adresse VPN) : relancer avec `-AdressesSupplementaires <adresse>` ou `-NomsSupplementaires <nom>` ; l'autorité est conservée.

3. Ranger le PFX : retirer `F:\`, le garder hors ligne ; **une seconde copie** du PFX sur une autre clé (même phrase), conservée ailleurs. Jamais sur un poste, un téléphone, `E:\`, ni par réseau ou courriel.

4. Contrôle :
```powershell
Get-Content "C:\Program Files\Tracodex\Api\appsettings.Https.json"
Get-ChildItem E:\, F:\ | Select-Object FullName
Get-NetFirewallRule -DisplayName "Tracodex API (https 5443)" | Select-Object DisplayName, Enabled
Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -like "*PharmaOfficine*" } | Select-Object Subject, NotAfter, HasPrivateKey
```
- **Attendu** : `"Url": "http://localhost:5080"` et `"Url": "https://0.0.0.0:5443"` ; `E:\` contient `autorite-pharmacie.crt` et `empreinte-autorite-pharmacie.txt` (**pas** de `.pfx`) ; `F:\` contient `autorite-pharmacie.pfx` ; règle `Enabled : True` ; deux certificats (autorité 10 ans, serveur 825 jours).
- Le sujet des certificats garde le nom « PharmaOfficine » (manuel-mep.md A23.5). **[À VÉRIFIER : à conserver tel quel, car la renommée en Tracodex ne s'applique pas à ce nom technique.]**

**Si ça ne marche pas** :

| Message | Action |
|---|---|
| « Dossier de l'API introuvable » | § 3.2 pas faite |
| « Dossier introuvable pour -FichierSauvegardeAutorite » | Clé du coffre non branchée |
| « Le fichier existe déjà » | Le PFX n'est **jamais** écrasé (procédure F2 bis, manuel-mep.md) |
| « Ancienne autorité … trouvée » | Procédure F7 (manuel-mep.md) |
| « Les deux saisies sont différentes » / « 12 caractères au moins » | Recommencer |

**Renouvellement** : le certificat du serveur dure 825 jours ; procédure F6 (manuel-mep.md).

### 3.6 Service Windows « Tracodex API » et compte du service

Le service ne doit démarrer qu'**après** le HTTPS (§ 3.5).

```powershell
New-Service -Name "Tracodex API" -BinaryPathName '"C:\Program Files\Tracodex\Api\Tracodex.Api.exe"' -DisplayName "Tracodex – API de l'officine" -StartupType Automatic
.\scripts\mep\passer-api-compte-service.ps1 -WhatIf
.\scripts\mep\passer-api-compte-service.ps1 -Redemarrer
```
- Les guillemets autour du chemin sont **obligatoires**.
- `passer-api-compte-service.ps1` fait passer le service du compte système au compte virtuel `NT SERVICE\Tracodex API`, et lui donne seulement les droits nécessaires (dossiers `ProgramData\Tracodex`, `C:\Logs\Tracodex\Api`, et les dossiers réglés ailleurs : `-DossiersEnPlus`). Il donne aussi, et à lui seul, la **lecture de la clé de l'offre** (§ 3.8).
- **Attendu** : `Status : Running` après `-Redemarrer`.
- Retour arrière : `passer-api-compte-service.ps1 -Annuler -Redemarrer` (remet le compte système et retire le droit sur la clé).
- **Si ça ne marche pas** : le service se ferme aussitôt → lire le journal (§ 5) : « Démarrage refusé : l'API écoute en HTTP » = HTTPS non fait (§ 3.5) ; message sur `Jwt:Cle` = secrets (§ 3.4).

Démarrer et contrôler :
```powershell
Start-Service "Tracodex API"
Get-Service "Tracodex API"
(Invoke-WebRequest http://localhost:5080/api/healthcheck -UseBasicParsing).StatusCode
```
- **Attendu** : `Running`, puis `200`. Le port 5080 n'écoute que sur le PC lui-même.

Sauvegarder la clé de scellement des journaux (créée au premier démarrage) :
```powershell
Test-Path "C:\ProgramData\Tracodex\cle-integrite.dat"
Copy-Item "C:\ProgramData\Tracodex\cle-integrite.dat" E:\Securite\
```
- Lisible **seulement sur ce PC**. Sans elle, les sceaux déjà posés ne se vérifient plus. Copie au coffre avec son mot de passe, à part.

### 3.7 Droits du dossier `scripts` pour le compte du service

Le service lit `scripts` pour les commandes de l'outil. Après `passer-api-compte-service.ps1`, relancer le contrôle des droits :
```powershell
.\scripts\verifier_livraison.ps1 -Proteger
```
- **[À VÉRIFIER : la commande `-Proteger` donne au compte du service la lecture de `scripts`, et l'API pose ces droits à chaque démarrage (protection-du-code.md § 10.8). À confirmer sur le premier PC réel.]**
- **Dossier `Api` fermé aux utilisateurs (2026-12-13, protection-du-code.md § 10.7 bis)** : la même commande donne à `Api` le contrôle total au système et aux administrateurs, la lecture et l'exécution au compte du service
  et au compte `PharmaGedCopie` (2e serveur), rien aux utilisateurs. `passer-api-compte-service.ps1` donne lui-même la lecture au nouveau compte du service sur `Api`. **Attendu** : le service redémarre (`Running`) après `-Proteger`.
  Si le service ne démarre plus après la fermeture de `Api` : lancer `icacls "C:\Program Files\Tracodex\Api" /grant "NT SERVICE\Tracodex API:(OI)(CI)RX"`, puis `Start-Service`.

### 3.8 Clé de l'offre de ce serveur (pour le code d'activation)

```powershell
& "C:\Program Files\Tracodex\Api\Tracodex.Api.exe" --creer-cle-serveur --autoriser-cle-serveur "NT SERVICE\Tracodex API"
& "C:\Program Files\Tracodex\Api\Tracodex.Api.exe" --empreinte-serveur
```
- **Attendu** : « Clé de ce serveur créée. » (ou « existe déjà » : jamais remplacée), fournisseur « Microsoft Platform Crypto Provider » (TPM), empreinte en 8 groupes de 4 caractères. **Noter l'empreinte** : l'éditeur en a besoin (§ 3.10).
- « ATTENTION : clé LOGICIELLE » : pas de TPM utilisable. Vérifier le TPM dans le BIOS/UEFI **avant** de transmettre l'empreinte.
- **Si ça ne marche pas** : « Droits d'administrateur nécessaires » : relancer en administrateur.
- **[À VÉRIFIER : création de la clé par le compte administrateur et lecture par le compte du service, non essayées sur une vraie clé.]**

### 3.9 Contrôles de l'API

- `http://localhost:5080/api/healthcheck` répond `200` (§ 3.6).
- Le réseau ne répond **pas** sur 5080 :
```powershell
Get-NetFirewallRule -Direction Inbound -Enabled True | Where-Object { ($_ | Get-NetFirewallPortFilter).LocalPort -contains '5080' } | Select-Object DisplayName
netstat -ano | findstr :5080
netstat -ano | findstr :5443
```
- **Attendu** : aucune règle sur 5080 ; 5080 sur `127.0.0.1` et `[::1]` seulement ; 5443 sur `0.0.0.0`. Une règle héritée : `Disable-NetFirewallRule -DisplayName '<nom>'`.
- Le super admin (titulaire présent, § 3.12).

### 3.10 Postes de caisse (sur chaque poste, une caisse après l'autre)

1. **WebView2** : présent (Paramètres, Applications, « Microsoft Edge WebView2 Runtime ») ; sinon l'installer (installeur gratuit de Microsoft).
2. **Pilotes** des imprimantes (tickets, étiquettes) et de la douchette ; une page de test depuis Windows.
3. **Autorité HTTPS** : copier `autorite-pharmacie.crt` de la clé USB vers `C:\Temp\` (jamais par le réseau HTTP), puis vérifier l'empreinte :
```powershell
$calculee = (Get-FileHash "C:\Temp\autorite-pharmacie.crt" -Algorithm SHA256).Hash
$attendue = ((Get-Content "E:\empreinte-autorite-pharmacie.txt")[2]) -replace '[^0-9A-Fa-f]', ''
"Calculée : $calculee"; "Attendue : $attendue"; $calculee -eq $attendue
```
**Attendu** : `True`. **Si `False`** : ne pas installer ; refaire la copie depuis la clé USB.
```powershell
certutil -addstore -f Root "C:\Temp\autorite-pharmacie.crt"
Get-ChildItem Cert:\LocalMachine\Root | Where-Object { $_.Subject -eq "CN=PharmaOfficine Autorite pharmacie" } | Select-Object Subject, NotAfter
```
Supprimer ensuite le fichier de `C:\Temp`. **Attendu** : une ligne.

4. **Programme du poste** : copier le dossier `Poste` de la livraison sur chaque poste, par exemple `C:\Program Files\Tracodex\Poste`, avec un raccourci vers `Tracodex.exe`. Aucun runtime .NET à installer.

5. **Variables du poste** (administrateur) :
```powershell
[Environment]::SetEnvironmentVariable("TRACODEX_API", "https://<serveur>:5443/", "Machine")
[Environment]::SetEnvironmentVariable("TRACODEX_POSTE", "Caisse 1", "Machine")
```
- `<serveur>` : nom ou IP **présent dans le certificat** (§ 3.5). `TRACODEX_POSTE` : **unique par poste**.
- Fermer et rouvrir le poste. Sur le PC serveur lui-même, `http://localhost:5080/` reste permis.

6. **Premier essai** : ouvrir Tracodex. **Attendu** : écran de connexion sans avertissement de certificat.
- **Si avertissement** : autorité non installée (étape 3) ou nom absent du certificat (§ 3.5).
- **Si « Serveur injoignable »** : API arrêtée, pare-feu 5443, ou `TRACODEX_API` erronée.

7. **Essai réel** (avant le jour J) : connexion, vente, impression, scanner mobile en HTTPS (manuel-mep.md A40).

### 3.11 Téléphones (scanner mobile, facultatif)

- Transférer l'autorité sur le téléphone **par câble USB ou clé USB OTG**, jamais par lien HTTP ni courriel.
- Vérifier l'empreinte avant d'installer (même calcul que § 3.10, sur le fichier du téléphone).
- Installer comme certificat CA (Android : Certificat CA ; iPhone : profil puis « Réglages des certificats »).
- Ouvrir `https://<serveur>:5443/mobile/` : **attendu** sans avertissement. Mode d'emploi : [scanner-mobile.md](scanner-mobile.md). Le scanner mobile relève du pack B de l'offre (§ 3.13).

### 3.12 Premier démarrage, super admin et sauvegardes

**Premier démarrage** : se connecter avec `titulaire` / `Provisoire-2026`, puis choisir le mot de passe personnel (8 caractères minimum). Tant que ce n'est pas fait, le serveur refuse toute autre action.

**Compte super admin** (titulaire présent pour les codes) : **après** les secrets, le HTTPS et au moins un canal de notification réglé.
```powershell
Set-Location "C:\Program Files\Tracodex\Api"
& ".\Tracodex.Api.exe" --super-admin
```
- Première ligne affichée : `Compte super admin : C:\ProgramData\Tracodex\super-admin.dat`. Si un autre chemin s'affiche : arrêter (Ctrl+C) et vérifier `SuperAdmin__Fichier`.
- Saisir identifiant, mot de passe (12 caractères minimum), puis un téléphone et/ou une e-mail ; **au moins un canal vérifié** (codes saisis dans la console).
- **Attendu** : « Compte super admin créé : <identifiant>, <canaux> ». Aucun redémarrage nécessaire.
- Sauvegarder `super-admin.dat` sur le disque externe, comme `cle-integrite.dat`.
- **Ne jamais supprimer** le compte sans la procédure A62 (manuel-mep.md).

**Sauvegardes** :
1. Administration, Sauvegardes : dossier sur le disque externe, conservation (14 par défaut), puis **première sauvegarde** : un fichier `pharmacie_AAAAMMJJ_HHMMSS.dump`.
2. Vérifier qu'il est lisible :
```powershell
& "C:\Program Files\PostgreSQL\18\bin\pg_restore.exe" --list "E:\Sauvegardes\Pharmacie\<fichier>.dump" > $null
$LASTEXITCODE
```
**Attendu** : `0`.
3. Test de restauration dans une base d'essai (avant mise en service, puis chaque mois) :
```powershell
.\scripts\restaurer_pharmacie.ps1 -Sauvegardes "E:\Sauvegardes\Pharmacie" -Base pharmacie_essai -SansGed
& $psql -h localhost -U postgres -d postgres -c "DROP DATABASE pharmacie_essai"
```
**Attendu** : nombre de ventes et date de la dernière. La base de service n'est pas touchée. Supprimer ensuite la base d'essai.
- Sans 2e serveur : **deux disques externes en rotation**, un seul branché, l'autre hors de l'officine (échange au moins une fois par semaine).
- Le script planifié `sauvegarde_pharmacie.ps1` est un **dépannage** seulement, jamais en même temps que la sauvegarde de l'application.

### 3.13 Paramétrage de l'offre (code d'activation)

**Côté titulaire** (Administration, Langue et pharmacie, puis Mon offre) :
1. Saisir le **NIF** (le code d'activation est lié au NIF) et les identités (RC, NIS, AI, n° Chifa).
2. Relever : **code de l'officine**, **NIF**, **empreinte de ce serveur** (bouton « Copier »), et les empreintes du 2e serveur ou du PC de secours s'il y en a.
3. Transmettre ces éléments à l'éditeur.

**Côté éditeur** (PC de l'éditeur uniquement, sa propre fenêtre PowerShell) :
```powershell
cd C:\MesAtlassian\pharmaofficine
dotnet run --project src\Pharma.Editeur -c Release -- signer --cle C:\MesAtlassian\cle-editeur\cle-editeur.pem `
    --officine <code de l'officine> --nif <NIF> --postes <n> --serveur <empreinte> [--serveur <empreinte> ...] `
    [--packs A,D | --packs tous] [--scanners <n>] [--fin AAAA-MM-JJ] [--transition]
dotnet run --project src\Pharma.Editeur -c Release -- lire --code <PO1.…> --cle-publique (Get-Content C:\MesAtlassian\cle-editeur\cle-editeur-publique.txt)
```
- `--serveur` : 1 à 3 fois (un par serveur de l'officine). `--postes` : 1 à 200. `--transition` : tous les packs, `--fin` obligatoire. Sans `--fin` (hors transition) : définitif.
- **Attendu** : un résumé (pharmacie, NIF, postes, packs, fin), la liste des serveurs, puis le code `PO1.…`. Le code n'est pas secret, mais il ne vaut que pour cette pharmacie et ces serveurs.
- Chemin de la clé de l'offre : `C:\MesAtlassian\cle-editeur` (procedure-cle-editeur.md § 1). **Ne pas la confondre avec la clé de livraison** (§ 1.2) : même nom de fichier, autre dossier (point 7 du § 7).

**Côté titulaire, saisie** : Administration, Mon offre, coller le code, **Activer**. Le titulaire doit être connecté (saisie réservée au titulaire).
- **Attendu** : « Code accepté : Offre activée » (ou « Période de transition »), N postes.
- **Refus « Ce serveur n'est pas déclaré dans le code… »** : l'empreinte manque : re-signer avec l'empreinte affichée.
- **Sans code** : offre de base, **2 postes**, écrans des packs fermés.

### 3.14 Autoriser les postes

- Le **maximum de postes** vient de l'offre ; un poste non autorisé ne se connecte pas.
- **Premier poste** : sur le PC lui-même, « Connexion du titulaire (Administration seulement) », Postes autorisés, « Autoriser un poste » (code affiché), ou sur le PC serveur :
```powershell
& "C:\Program Files\Tracodex\Api\Tracodex.Api.exe" --autoriser-poste "CAISSE-1"
```
- **Chaque poste** : écran de connexion, « Autoriser ce poste », taper le code. Un compte standard demande **une fois** l'accord d'un administrateur du PC. **[À VÉRIFIER au premier poste réel : connexion avec compte standard après autorisation.]**
- **Contrôle** : chaque poste se connecte ; Administration, Postes autorisés les liste « Autorisé ». L'heure de chaque PC doit être à moins de 2 minutes de celle du serveur.

### 3.15 Paramétrage et ouverture

Dans l'ordre (détail : manuel-mep.md A43 à A77) :
- Identité, organismes payeurs, offre (§ 3.13), comptes des employés (un par employé), droits par rôle, code comptoir, caisse et contrôle, alertes, emplacements, nomenclature nationale (`database\data\NOMENCLATURE NATIONALE - VERSION JUIN 2026.xlsx`, à importer), contenances, **taux de TVA** (à valider par le comptable), trésorerie, notifications (message d'essai reçu), imprimantes sur chaque poste.
- **Synchronisation** : désactivée jusqu'au jour J, sauf décision du titulaire (§ 3.16).
- Vérifications avant ouverture : vente test (annulée), impressions, droits d'un vendeur, « Vérifier maintenant » de l'intégrité des journaux, sauvegarde complète juste avant l'ouverture.

### 3.16 Synchronisation avec le serveur central (facultatif)

Le central est un serveur de l'éditeur (chapitre E du manuel). Côté officine, **une fois le central prêt** et sur décision du titulaire :

1. L'éditeur crée l'officine sur le central, et transmet le **code d'activation** au titulaire par un canal sûr (manuel-mep.md E-29, E-30).
2. Administration, Synchronisation, **Réglages** : adresse du central (`https://…`), « Synchronisation activée », Enregistrer (E-31).
3. Administration, Synchronisation, **Activation** : coller le code, Activer. La clé privée est créée sur le PC serveur (`C:\ProgramData\Tracodex\Synchronisation`, DPAPI) et ne le quitte jamais (E-32).
4. Vérifier dans **État** : « activé (certificat) », dernier envoi et accusé à jour en 1 à 2 minutes (E-33).
5. Groupes progressifs (10, puis 100, puis le reste), en attendant la fin de chaque groupe (E-34).

**Ne rien supprimer dans l'officine** en cas de lots manquants : voir § 5.4.

### 3.17 2e serveur (facultatif, fortement conseillé)

Détail complet : [procedure-deux-serveurs.md](procedure-deux-serveurs.md) et manuel-mep.md chapitre C. **À faire après** l'installation, y compris l'**essai de bascule réel obligatoire** avant ouverture.

Ordre (résumé) :

| Phase | Où | Commandes principales |
|---|---|---|
| 1. Principal | PC serveur | `preparer-principal.ps1 -AdresseSecond <IP du 2e> -AdressePrincipal <IP du principal>` (`-Essai` d'abord) ; `ouvrir-port-base.ps1 -AdresseSecond <IP du 2e>` ; `Tracodex.Api.exe --empreinte-jeton` ; `Tracodex.Api.exe --definir-secret InterServeurs:Cle` (64 caractères au moins, identique sur les deux serveurs) |
| 2. Certificat du 2e | PC serveur puis 2e serveur | `certificat_https.ps1 -CertificatPourAutrePc -NomsAutrePc <nom> -AdressesAutrePc <IP du 2e> -FichierCertificat E:\certificat-second.pfx` ; sur le 2e : `certificat_https.ps1 -Importer -FichierCertificat E:\certificat-second.pfx -DossierApi "C:\Program Files\Tracodex\Api" -PareFeu` |
| 3. Le 2e serveur | 2e serveur | `--definir-secret ConnectionStrings:Pharmacie`, puis `initialiser-second-serveur.ps1 -Principal <IP du principal> -EmpreinteJetonPrincipal <empreinte> -EmpreinteCleInterServeursPrincipal <empreinte> -FichierCle E:\cle-scellement-<…>.pocle` (`-Essai` d'abord) ; `Tracodex API` démarré en veille (`role = veille`) |
| 4. Contrôle | 2e serveur | `verifier-second-serveur.ps1 -Principal <IP du principal> -DossierChifa "<dossier>" -DossierMdn "<dossier>"` |
| 5. GED | principal puis 2e | `partager-ged.ps1 -AdresseSecond <IP du 2e>` ; sur le 2e : `copier-ged.ps1 -Source '\\<IP du principal>\PharmaGED$' -Installer` |
| 6. Réplication | principal | `synchronous_standby_names = 'second_serveur'`, `synchronous_commit = 'local'`, `wal_sender_timeout = '10s'` (procedure-deux-serveurs.md § 5) |
| 7. Postes | chaque poste | Adresse de secours (`https://<2e serveur>:5443/`), postes autorisés pour la bascule |
| 8. Essai de bascule | 2e serveur | `basculer-second-serveur.ps1 -AncienPrincipal <IP> -Schema https -PortApi 5443 -Essai`, puis sans `-Essai` **au moment prévu** ; retour : `remettre-en-second.ps1` (procédures F3 et F4) |

Les mots de passe de réplication, de `PharmaGedCopie` et de la clé de scellement sont **au coffre**. Ne jamais copier `Synchronisation` d'un serveur à l'autre.

### 3.18 Contrôles finaux avant ouverture

Cocher la **checklist finale** (manuel-mep.md, « Checklist finale avant ouverture »). Points essentiels :

- [ ] `verifier_livraison.ps1` : `[OK]` ; droits posés (`-Proteger`).
- [ ] Service « Tracodex API » `Running` et `Automatic` ; healthcheck `200` ; 5080 non joignable du réseau.
- [ ] Secrets : `Tracodex.Api.exe --verifier-secrets` sans anomalie.
- [ ] Certificat HTTPS, PFX au coffre (deux copies), phrase et empreinte notées.
- [ ] Tous les postes : autorité installée (empreinte vérifiée), `TRACODEX_API` en HTTPS, `TRACODEX_POSTE` unique, écran de connexion sans avertissement.
- [ ] `cle-integrite.dat` et `super-admin.dat` sauvegardés sur le disque externe.
- [ ] Offre activée (ou transition) ; nombre de postes affiché ; postes autorisés.
- [ ] Sauvegarde réglée, première sauvegarde lisible, test de restauration fait.
- [ ] Synchronisation désactivée (sauf décision).
- [ ] Essai réel sur un poste, en HTTPS (connexion, vente, impression).
- [ ] 2e serveur (si prévu) : contrôles verts, essai de bascule fait.

---

## 4. Chez l'officine, mise à jour d'une version

Pour une officine **en service**. Détail : manuel-mep.md chapitre B (B-01 à B-16). **Choisir un créneau sans caisse ouverte**, prévenir les employés.

### 4.1 Préparer (éditeur et officine)

1. Éditeur : fabriquer la livraison (§ 2.1), la contrôler (§ 2.3), la copier sur clé USB (§ 2.5).
2. Si l'officine est **synchronisée** : **mettre le serveur central à jour d'abord** (manuel-mep.md E-43 à E-46).
3. Lire la note de version ; prévenir le titulaire.

### 4.2 Sauvegarder

1. Sauvegarde de l'application (Administration, Sauvegardes) : fichier `.dump` lisible (`pg_restore --list`, § 3.12).
2. Copier **hors du PC serveur** (disque externe) : le `.dump`, `super-admin.dat`, `cle-integrite.dat`.
3. **Sans sauvegarde valide, ne pas continuer.**

### 4.3 Arrêter le service

```powershell
Stop-Service "Tracodex API"
Get-Service "Tracodex API"
```
**Attendu** : `Status : Stopped`. Le script de base refuse de tourner si le service est actif.

### 4.4 Contrôler la livraison copiée

```powershell
E:\<livraison>\scripts\verifier_livraison.ps1 -Racine E:\<livraison>
```
**Attendu** : `[OK] Livraison conforme`. **Si refus** : § 5.1.

### 4.5 Mettre à jour la base

```powershell
cd "C:\Program Files\Tracodex"
.\scripts\mep\mettre_a_jour_base_officine.ps1 -Base tracodex -DossierSauvegarde "E:\Sauvegardes\Pharmacie" -DossierMigration "E:\<livraison>\Api\database" -WhatIf
.\scripts\mep\mettre_a_jour_base_officine.ps1 -Base tracodex -DossierSauvegarde "E:\Sauvegardes\Pharmacie" -DossierMigration "E:\<livraison>\Api\database"
```
- Le script fait une **sauvegarde** `pg_dump -Fc` (`<base>_avant_maj_<date>_<heure>.dump`), la relit, puis **rejoue toute la suite depuis `001`**, un script à la fois. Les scripts sont réexécutables sans dégât.
- `111b` est lancé par ce script avec `-SeparerRoles` si les rôles ne sont pas encore séparés ; `163b`, `166b` et `245b` en fin de rejeu, avec le superutilisateur.
- Ne pas utiliser `-SansDroitIdentifiantBase`, `-SansDroitPromotion` ni `-SansVisibiliteConnexions` en production. Sans `245b`, le relevé de sécurité de la base ne voit que les connexions du compte de l'API, et l'écran Sécurité de la base en avertit le titulaire.
- **`101b` ne se lance jamais par ce script.** Opération destructive : seulement après le « go » du titulaire, procédure B-08 (manuel-mep.md).
- **Attendu** : « Terminé », code `0`, la sauvegarde existe, « N scripts rejoués sans erreur ».
- **Si ça ne marche pas** : le message donne le script en cause ; corriger, relancer **sans** `-ScriptDepart`. Retour arrière : § 5.5.
- Si B-05 signale des numéros de facture Chifa à examiner (conflits, numéros non conformes) : **ne pas continuer** ; la décision revient au titulaire (B-05).

### 4.6 Remplacer les fichiers de l'API et des scripts

1. Renommer l'ancien dossier, copier le nouveau (en administrateur) :
```powershell
Rename-Item "C:\Program Files\Tracodex\Api" "Api_ancien"
Copy-Item -Recurse "E:\<livraison>\Api" "C:\Program Files\Tracodex\"
Copy-Item -Recurse -Force "E:\<livraison>\scripts" "C:\Program Files\Tracodex\"
Copy-Item -Force "E:\<livraison>\manifeste-livraison.json", "E:\<livraison>\manifeste-livraison.sig" "C:\Program Files\Tracodex\"
```
2. Recopier `appsettings.Https.json` depuis `Api_ancien` s'il est absent du nouveau dossier (il n'est pas publié).
3. Contrôler puis poser les droits :
```powershell
cd "C:\Program Files\Tracodex"
.\scripts\verifier_livraison.ps1
.\scripts\verifier_livraison.ps1 -Proteger
```
- **[À VÉRIFIER : le manuel (B-11) ne cite ni le dossier `scripts` ni les deux fichiers de manifeste. Sans eux à jour, l'API refuse de démarrer : les copier est donc requis.]**
- Ne pas supprimer `Api_ancien` avant le contrôle de la mise en service (§ 4.7).

### 4.7 Démarrer et contrôler

```powershell
Start-Service "Tracodex API"
Get-Service "Tracodex API"
(Invoke-WebRequest http://localhost:5080/api/healthcheck -UseBasicParsing).StatusCode
```
**Attendu** : `Running`, `200`. Journal relu : aucune erreur au démarrage. **Si échec** : retour arrière (§ 5.5).

### 4.8 Postes et contrôles

- **Postes** : fermer Tracodex ; remplacer le dossier `Poste` par celui de la livraison ; `TRACODEX_API` et `TRACODEX_POSTE` ne changent pas.
- **Nomenclature** : si elle a changé, Administration, Nomenclature, « Importer le fichier Excel… ».
- **Vente test**, clôture, « Vérifier maintenant » de l'intégrité des journaux.
- **Code de transition** : à chaque mise à jour, relever code et NIF, faire signer un code de transition par l'éditeur (§ 3.13), le saisir dans Mon offre (B-15).
- **Postes autorisés** (script 174) : après la mise à jour, aucun PC non autorisé ne se connecte. Générer et saisir le code de **chaque** poste le jour même (§ 3.14, B-16).
- **2e serveur** : `verifier-second-serveur.ps1` sur le 2e serveur, **même version** sur les deux serveurs.
- **101b** : seulement après le « go » du titulaire (§ 4.5).

---

## 5. Dépannage

### 5.1 Le logiciel refuse de démarrer (fichier modifié)

**Symptôme** : le service se ferme aussitôt, ou la console affiche « Démarrage refusé : la livraison ne correspond plus au manifeste signé par l'éditeur (fichier modifié, absent ou ajouté). »

**Cause** : un fichier de `Api`, `Poste` ou `scripts` a changé, a disparu, ou a été ajouté depuis la fabrication. Les fichiers de configuration écrits sur le PC (`appsettings.Https.json`, `appsettings.Production.json`) ne sont pas contrôlés.

**Que faire** :
1. Ne pas contourner. Ne pas supprimer le manifeste.
2. Identifier le fichier :
```powershell
cd "C:\Program Files\Tracodex"
.\scripts\verifier_livraison.ps1
```
Le nom du fichier en cause est affiché.
3. Si le fichier a été modifié par erreur : recopier la livraison d'origine depuis la clé USB (même version), puis redémarrer.
4. Si le changement est voulu : demander à l'éditeur une **nouvelle livraison** ou un **nouveau manifeste signé** (§ 2.6).
5. Journal : la trace « CRITIQUE … Pharma.Livraison » est écrite au journal de l'API (`C:\Logs\Tracodex\Api`) **[À VÉRIFIER : emplacement exact du journal de l'API à ce refus]** ; les refus des scripts vont dans `C:\Logs\Tracodex\Scripts\controle-livraison.log`.

### 5.2 Un script refuse de s'exécuter

**Symptôme** : « Exécution refusée : … Réinstallez la livraison d'origine, ou demandez à l'éditeur un nouveau manifeste signé. »

**Que faire** :
1. Lancer PowerShell **en administrateur**. Un compte ordinaire ne peut pas lire `scripts`.
2. Si la stratégie d'exécution bloque : `powershell -ExecutionPolicy Bypass -File .\scripts\<script>.ps1 <paramètres>`.
3. Si la garde refuse : le script est modifié. Voir § 5.1 (recopier, puis manifeste nouveau si voulu).
4. Trace : `C:\Logs\Tracodex\Scripts\controle-livraison.log`. Passages des commandes : `C:\Logs\Tracodex\Scripts\outils.log` (sans paramètres).

Les scripts sont des appels à `Tracodex.Api.exe outil <commande>` : un script qui échoue après sa garde affiche le code de retour (`$LASTEXITCODE`).

**Forme directe (dépannage seulement)** : `Tracodex.Api.exe outil <commande> --DossierScript "C:\Program Files\Tracodex\scripts" …` doit recevoir `--DossierScript` (le dossier `scripts` qui porte la garde). Sans lui, l'outil déduit les emplacements du dossier courant (`src/Pharma.Outils/CreerBaseOfficine.cs`, `DossiersScripts.RacineDepot`) : les chemins peuvent être faux. Les scripts ajoutent ce paramètre tout seuls (`scripts/garde_script.ps1`, `ConvertTo-ArgumentsOutil`). Dans la procédure normale, passer par les scripts, pas par cette forme.

### 5.3 « Mon offre » ne lit plus la clé sous le compte de service

**Symptôme** : Administration, Mon offre ne trouve plus la clé de ce serveur, après un changement de compte du service.

**Que faire** :
1. Vérifier le compte du service (lecture standard) :
```powershell
Get-CimInstance Win32_Service -Filter "Name='Tracodex API'" | Select-Object Name, StartName, State
```
Attendu : `NT SERVICE\Tracodex API`.
2. Si le droit sur la clé manque : `Tracodex.Api.exe --autoriser-cle-serveur "NT SERVICE\Tracodex API"` (en administrateur).
3. **Retour arrière** si rien ne change : `.\scripts\mep\passer-api-compte-service.ps1 -Annuler -Redemarrer` (le service repasse sous le compte système, le droit sur la clé est retiré) ; puis reprendre au § 3.6.
4. Ne **jamais** recréer la clé de l'offre pour régler ce problème (une nouvelle clé change l'empreinte à déclarer à l'éditeur).
- **[À VÉRIFIER : le script n'a pas été essayé sur une vraie clé de machine (manuel A24).]**

### 5.4 Le serveur central est injoignable

**Symptôme** : « Synchronisation » indique un retard, une erreur, ou des lots en file.

**Ce qui ne s'arrête pas** : la pharmacie continue de vendre. La synchronisation est asynchrone : les lots attendent dans la file et partent au retour du central.

**Que faire** :
1. Vérifier l'adresse du central (Administration, Synchronisation, Réglages) : `https://…`.
2. Vérifier que le central répond (côté éditeur ou hébergeur).
3. Administration, Synchronisation, **Supervision et purge** : bandeau après 60 minutes, alerte de retard après 24 h, alerte d'erreur après 60 minutes.
4. **Ne rien supprimer** dans l'officine. Message « reprise impossible automatiquement » : **appeler l'éditeur**.
- **[À VÉRIFIER : test de connexion officine vers central, et journal central à relire côté hébergeur (`C:\ProgramData\Tracodex\Journaux\Central\`).]**

### 5.5 Retour arrière d'une mise à jour

**Quand** : la base ou l'API ne fonctionnent pas après la mise à jour, et ne se rétablissent pas vite.

**Décider vite** : les ventes saisies depuis la sauvegarde seront **perdues** après restauration.

1. Arrêter le service : `Stop-Service "Tracodex API"`.
2. **Fichiers** : remettre l'ancien dossier, puis l'ancien manifeste et l'ancien dossier `scripts` (ceux de la version précédente, conservés hors de `Program Files`) :
```powershell
Rename-Item "C:\Program Files\Tracodex\Api" "Api_nouveau"
Rename-Item "C:\Program Files\Tracodex\Api_ancien" "Api"
```
   **[À VÉRIFIER : l'ancien manifeste et l'ancien dossier `scripts` ne sont pas gardés par la procédure B-11 ; prévoir leur copie avant la mise à jour.]**
3. **Base** : restaurer la sauvegarde faite au § 4.2 (service arrêté) :
```powershell
.\scripts\restaurer_pharmacie.ps1 -Sauvegardes "E:\Sauvegardes\Pharmacie" -Remplacer
```
   Options : `-Fichier "<fichier>.dump"` pour une sauvegarde précise, `-SansGed` (ne touche pas aux documents). `-Remplacer` renomme la base existante. Procédure complète : F1 (manuel-mep.md).
4. Redémarrer, contrôler le healthcheck et une vente test.
5. Postes : remettre le dossier `Poste` précédent si déjà remplacé.

---

## 6. Sur le PC de développement

Le PC de développement utilise les **mêmes scripts** du dépôt, avec ces différences :

| Sujet | Sur l'officine | Sur le PC de développement |
|---|---|---|
| Base | `tracodex` | **`pharmacie_dev`** (et `pharmacie_test`) |
| Paramètre `-Base` | défaut ou `tracodex` | **À préciser : `-Base pharmacie_dev`.** Les scripts qui ont `-Base tracodex` par défaut sont : `creer_base_officine` et `mettre_a_jour_base_officine` (obligatoire), `restaurer_pharmacie`, `basculer-pc-secours`, `preparer-principal`, `verifier-second-serveur`, `copier-ged`, `autoriser-lecture-copie-ged`. **Toujours passer `-Base pharmacie_dev`.** |
| Programme exécuté | `C:\Program Files\Tracodex\Api\Tracodex.Api.exe` | Exécutable compilé du dépôt (`src\Pharma.Api\bin`), trouvé par la garde du script hors livraison |
| Contrôle du manifeste | **Oui** : `verifier_livraison`, garde des scripts, refus au démarrage | **Ne s'applique pas** : pas de manifeste, pas de garde, pas de contrôle au démarrage de l'API de développement (aucun réglage local ne l'active ni ne le désactive) |
| Scripts | `scripts` de la livraison (commentaires retirés) | `scripts\` du dépôt : **jamais** copiés sur une officine |
| Noms anciens | Installation neuve : nouveaux noms seulement | Les anciens noms sont **relus en secours** : `C:\ProgramData\PharmaOfficine` si `C:\ProgramData\Tracodex` est absent et que l'ancien existe seul ; `%LOCALAPPDATA%\PharmaOfficine` ; variables `PHARMA_*` (`TRACODEX_*` d'abord) ; `PHARMA_CLOUD_*` pour le central. Une officine ancienne garde ses dossiers (rien n'est déplacé) |
| Mise à jour de la base | `mettre_a_jour_base_officine.ps1` avec sauvegarde | Mêmes commandes avec `-Base pharmacie_dev` ; sauvegarde de la base de développement **[À VÉRIFIER]** |
| Base de démonstration | Jamais | `initialiser_base_locale.ps1` (bases `pharmacie_dev` et `pharmacie_test`, `-Recreer`, `-MiseAJour`, `-SansDemo`) : **usage de développement seulement** |

Règles pour le PC de développement :
- Une livraison de test ne se remet jamais à un client : `creer_livraison.ps1 -SansManifeste` ou `-CleEssai`, `-SansObfuscation`, `-CertificatEssai` sont des essais.
- Ne pas supprimer ni restaurer par-dessus les données de démo sans validation explicite (règle du projet).
- Les paramètres ont les mêmes noms et les mêmes valeurs par défaut que sur l'officine ; seul le `-Base` change.

---

## 7. Points ouverts [À VÉRIFIER]

| N° | Point | Où voir | Décision attendue |
|---|---|---|---|
| 1 | Fournisseur, type (OV ou EV) et support du certificat de signature de code ; accès et paiement depuis l'Algérie | § 1.4 ; protection-du-code.md Q4 | Titulaire |
| 2 | Serveur d'horodatage du certificat | § 1.4, § 2.1 | Fournisseur |
| 3 | Livraisons de production fabriquées par l'éditeur sur ce poste de fabrication (décision du 2026-11-29) | § 1.1 | Fait |
| 4 | Licence .NET Reactor : **fournie** par le titulaire (2026-11-29), en version complète | § 1.1 | Fait |
| 5 | Emplacement du dossier `scripts` : `C:\Program Files\Tracodex\scripts`, validé le 2026-11-29 | § 0.4, § 3.2 ; manuel A20 | Fait |
| 6 | Emplacement de `Tracodex.Editeur.exe` une fois compilé | § 1.2 | Éditeur |
| 7 | Nom des clés : `cle-editeur.pem` sert pour l'offre et pour la livraison (dossiers différents) : risque de confusion | § 1.2 ; procedure-cle-editeur.md | Éditeur : renommer ou ranger dans deux dossiers nommés |
| 8 | Création et lecture de la clé de l'offre par le compte du service, non essayées | § 3.8, § 5.3 | Essai sur PC réel |
| 9 | Compte standard : autorisation de poste, une fois, non essayée | § 3.14 | Essai sur poste réel |
| 10 | Lecture de `scripts` par le compte du service : droits posés par `-Proteger` | § 3.7 | Essai sur PC réel |
| 11 | Mise à jour : copie du manifeste et du dossier `scripts` (prévue par B-11 depuis le 2026-11-29, à essayer sur PC réel) | § 4.6 | Essai sur PC réel |
| 12 | Retour arrière : garde de l'ancienne version (manifeste et scripts) | § 5.5 | Décider avant la mise à jour |
| 13 | Emplacement du journal de refus au démarrage de l'API | § 5.1 | Vérifier sur PC réel |
| 14 | Test de connexion officine vers central | § 5.4 | Vérifier avec le central |
| 15 | Nom du magasin de certificats `PharmaOfficine Autorite pharmacie` après renommée | § 3.5, § 3.10 | Décider |
| 16 | Arrêts Chifa (B-05) : faut-il attendre le « 0 » avant la remise en service ? | § 4.5 | Titulaire |
| 17 | Nombre de scripts livrés en officine : 23 (liste `$scriptsLivres` de `creer_livraison.ps1`, 20 constatés le 2026-11-29 plus 3 scripts d'intervention du 2026-12-13 ; manuel-mep A18 et RAF à aligner par le coordinateur) | § 2.1 | Confirmer (Q6) |

---

## Documents liés

- [manuel-mep.md](manuel-mep.md) : détail pas à pas (A01 à A79, B-01 à B-16, C-01 à C-27, F1 à F8, checklists).
- [mise-en-production.md](mise-en-production.md) : version narrative du même contenu.
- [protection-du-code.md](protection-du-code.md) : pourquoi et comment la livraison est protégée (§ 9 à § 10).
- [procedure-cle-editeur.md](procedure-cle-editeur.md) : clés de l'offre et codes d'activation.
- [procedure-deux-serveurs.md](procedure-deux-serveurs.md) : 2e serveur et bascule.
- [scripts-mep.md](scripts-mep.md) : liste des scripts et de leur usage.
