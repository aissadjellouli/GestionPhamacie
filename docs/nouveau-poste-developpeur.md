# Préparer le PC d'un nouveau développeur

Liste complète, dans l'ordre, pour un développeur qui arrive avec **seulement Visual Studio et un accès au dépôt git**. Chaque
étape renvoie au guide détaillé quand il existe. Temps total : environ 1 h 30 (dont téléchargements), plus 30 min si Docker.

> Ce document ne contient **aucun mot de passe réel** : seuls figurent les mots de passe de développement déjà publics dans
> la documentation (bases locales fictives). Les accès réels (dépôt, serveurs, comptes de production) se demandent au titulaire
> du projet et ne s'écrivent jamais dans le dépôt.

---

## 0. À demander au titulaire avant de commencer

| Quoi | Pourquoi |
| --- | --- |
| Accès au dépôt git (Bitbucket, équipe du projet) avec droit de lecture et d'écriture | Cloner, créer des branches |
| Branche de travail à utiliser (aujourd'hui : `develop`) | Ne jamais travailler directement sur la branche principale |
| Règles de commit et de revue (qui pousse, qui relit) | Le titulaire pousse et publie lui-même |
| Droits administrateur sur le PC | Installer PostgreSQL, WSL 2, Docker |

Ne pas demander, et ne jamais recevoir sur un poste de développement : mots de passe de production, clés de l'autorité du
serveur central de production, certificats d'officines réelles, données réelles de pharmacie.

---

## 1. Logiciels à installer

| Logiciel | Version | Remarque |
| --- | --- | --- |
| Windows | 10 (2004 ou plus) ou 11, 64 bits | Le poste client (WPF + WebView2) ne tourne que sous Windows |
| **Visual Studio** | Community 2026 (18.x) ou plus récent | Charges de travail : **Développement ASP.NET et web** et **Développement .NET Desktop** |
| **SDK .NET** | 10.0.100 ou plus récent (voir `global.json`) | Installé avec Visual Studio ; vérifier `dotnet --version` |
| **Git** | celui de Visual Studio ou Git pour Windows | Voir § 2 pour les réglages |
| **PostgreSQL** | 18.x (17 suffit pour l'officine seule ; le serveur central exige 18) | Serveur + outils en ligne de commande, port 5432 : [poste-de-developpement.md](poste-de-developpement.md) § 2 |
| Runtime WebView2 | celui de Windows à jour | Déjà présent sur Windows 10/11 à jour |
| 7-Zip | dernière version | Facultatif : ouvrir l'archive de départ chiffrée (AES-256) du serveur central |
| Docker Desktop + WSL 2 | dernière version | Facultatif : démonstration en conteneurs, [installation-docker.md](installation-docker.md) |

Aucun autre outil n'est nécessaire (pas de Node.js : le poste client est en Blazor .NET).

---

## 2. Git : réglages et récupération du code

```powershell
git config --global user.name  "Prénom Nom"
git config --global user.email "adresse@exemple.invalid"
git config --global core.autocrlf true
```

`core.autocrlf true` est le réglage du poste de référence. Les fichiers qui doivent rester en fins de ligne Unix (scripts
shell de la démo `deploy/demo/init/*.sh`) sont protégés par un `.gitattributes` dans leur dossier : ne pas le retirer.

Cloner le dépôt (adresse fournie par le titulaire) dans un dossier **sans espace ni accent**, par exemple `C:\MesDev` :

```powershell
cd C:\MesDev
git clone <adresse du dépôt> PharmaOfficine
cd PharmaOfficine
git checkout develop
```

Dans Visual Studio : **Fichier › Ouvrir › Projet/Solution** › `PharmaOfficine.slnx` (ou `PharmaOfficine.sln` : les deux
existent ; en ligne de commande, toujours préciser lequel).

### Paquets NuGet

Le dépôt a son propre `NuGet.Config` : **seulement nuget.org**, sans identifiant. Rien à configurer.
Si la configuration NuGet **globale** du PC contient d'autres sources qui demandent un mot de passe (erreur `NU1301 … 401`),
compiler en ligne de commande avec `--source https://api.nuget.org/v3/index.json`. Ne jamais ajouter de source au
`NuGet.Config` du dépôt.

Premier contrôle :

```powershell
dotnet build PharmaOfficine.slnx -v q -nologo
```

Attendu : `0 Erreur(s)`.

---

## 3. Bases de données locales

Guide détaillé : [poste-de-developpement.md](poste-de-developpement.md) § 3.

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass   # pour cette fenêtre seulement
.\scripts\initialiser_base_locale.ps1
```

Le script demande le mot de passe du super-utilisateur `postgres` (choisi à l'installation de PostgreSQL), crée le compte
applicatif **`pharma_app`** (mot de passe de développement **`pharma_dev`**), crée **`pharmacie_dev`** et **`pharmacie_test`**,
passe toutes les migrations `database/migration/officine/NNN_*.sql` dans l'ordre, puis les données fictives `database/data/9xx_*.sql`.

### Connexion de l'API en développement

Créer **une fois** le fichier `src/Pharma.Api/appsettings.Development.json` (ignoré par git, jamais commité) :

```json
{
  "ConnectionStrings": { "Pharmacie": "Host=localhost;Port=5432;Database=pharmacie_test;Username=pharma_app;Password=pharma_dev" }
}
```

Les tests d'intégration lisent ce même fichier (ou la variable `PHARMA_TEST_CNX`) : ils écrivent dans **`pharmacie_test`**.
Pour faire tourner l'API de Visual Studio sur **`pharmacie_dev`** (cas du lancement avec le serveur central, § 6), le script
du § 6 pose la variable d'utilisateur `ConnectionStrings__Pharmacie`, qui l'emporte sur ce fichier.

### Nomenclature nationale et grand jeu de test

Le jeu fictif de grande taille (`905_jeu_de_test.sql` : 200 patients, environ 3 000 ventes sur 90 jours, 155 médicaments
réels, 35 produits de parapharmacie) ne se charge **que si la nomenclature nationale est importée**. Une fois l'API lancée
(§ 4) :

1. se connecter en `titulaire` / `demo` ;
2. **Administration › Nomenclature nationale › Importer le fichier Excel** : `database\data\NOMENCLATURE NATIONALE - VERSION JUIN 2026.xlsx` ;
3. arrêter l'API, puis relancer `.\scripts\initialiser_base_locale.ps1 -MiseAJour` (le jeu 905 se charge alors).

Faire de même pour chaque base (`pharmacie_dev`, `pharmacie_test`).

### Règles sur les bases de démonstration

- **Jamais** supprimer ni restaurer par-dessus les données de démonstration sans l'accord du titulaire.
- Avant de passer un script sur `pharmacie_dev` ou `pharmacie_test` : sauvegarde `pg_dump -Fc`, relue par `pg_restore -l`.
- Les tests créent et suppriment eux-mêmes des bases jetables `pharmacie_jetable_*` : normal. S'il en reste après une
  interruption, elles peuvent être supprimées (ce sont des copies d'essai).

---

## 4. Lancer l'API et le poste dans Visual Studio

1. **Une fois par PC, avant le premier lancement** : l'API de développement écoute sur le port **5081** (`Urls` de
   `appsettings.json`, décision du 2026-11-28), alors que le poste vise `http://localhost:5080/` sans réglage. Poser la
   variable d'utilisateur, puis **redémarrer Visual Studio** :
   ```powershell
   [Environment]::SetEnvironmentVariable("PHARMA_API", "http://localhost:5081/", "User")
   ```
2. Liste à côté du bouton ▶ : **« API + Poste client »** (défini dans `PharmaOfficine.slnLaunch`).
3. **F5** : l'API écoute sur http://localhost:5081 (contrôle : http://localhost:5081/api/healthcheck), puis la fenêtre du
   poste s'ouvre ; barre d'état « Connecté ».
4. Comptes de démonstration : `titulaire`, `assistant`, `vendeur`, mot de passe `demo`.

Réglages facultatifs du poste (`PHARMA_PHARMACIE`, `PHARMA_POSTE`, imprimante d'étiquettes) :
[poste-de-developpement.md](poste-de-developpement.md) § 4.

**Une seule API par port** : un deuxième lancement sur 5081 (ligne de commande, démo Docker) échoue
(« address already in use »). Pour une instance d'essai à côté : `dotnet run --project src\Pharma.Api -- --urls http://localhost:5083`
(ports 5083 à 5086 ; l'argument de ligne de commande est prioritaire, la variable `ASPNETCORE_URLS` ne suffit pas car
`appsettings.json` règle déjà `Urls`) ; arrêter ses instances d'essai après usage.

---

## 5. Tests

```powershell
dotnet test PharmaOfficine.slnx -v q --nologo
```

Projets : `Pharma.Domain.Tests`, `Pharma.Application.Tests`, `Pharma.Architecture.Tests` (lit les sources, les scripts et
la documentation ; une partie utilise PostgreSQL), `Pharma.Cloud.Tests`, `Pharma.Cloud.Web.Tests`,
`Pharma.Infrastructure.Sql.Tests`. Si PostgreSQL ne répond pas, les tests qui ont besoin d'une base sont **ignorés** (et non
comptés réussis) ; avec `PHARMA_EXIGER_BASE=1`, ils **échouent** au lieu d'être ignorés. Sur un PC prêt, il ne doit y avoir
aucun test ignoré hors exception signalée par le test lui-même.

Tests lancés depuis un dossier de sortie hors du dépôt (`-o`) : poser `PHARMA_RACINE_DEPOT` (chemin du dépôt), sinon les tests
qui lisent les sources ne trouvent pas la racine.

Arrêter le débogage (**Maj+F5**) avant de compiler : sinon `MSB3027 … fichier verrouillé`.

Tests SQL d'un script : `database/migration/officine/tests/NNN_*_tests.sql` (transaction annulée), par exemple :

```powershell
$env:PGPASSWORD = "pharma_dev"; $env:PGCLIENTENCODING = "UTF8"
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h localhost -U pharma_app -d pharmacie_test -v ON_ERROR_STOP=1 -f database\migration\officine\tests\154_parapharmacie_catalogue_tests.sql
Remove-Item Env:\PGPASSWORD
```

---

## 6. Serveur central (facultatif)

Deux façons, au choix :

**a. Essai sans préparation** : `scripts\dev\essai_cloud_officine.ps1 -Demarrer` lance un central (port 5190) et une API
d'officine (port 5191) reliés entre eux, sur des **bases jetables** (les bases de démonstration ne sont pas touchées). Guide :
[essai-cloud-officine.md](essai-cloud-officine.md).

**b. Les trois projets dans Visual Studio, en débogage** (API locale + poste + central), profil
**« API + Poste + Central »** de `PharmaOfficine.slnLaunch`. Préparation **une fois par PC**, par
`scripts\dev\preparer_central_vs.ps1` :

0. **Base centrale de développement** `pharmacie_cloud_dev` (le script ne la crée jamais) : la créer puis y passer tous les
   scripts `database/migration/cloud/001` à la dernière, dans l'ordre, comme indiqué dans
   [database/migration/cloud/README.md](../database/migration/cloud/README.md), « Essai local (poste de développement) ». Le script vérifie la
   présence du dernier script avant de continuer.
   Mot de passe de `pharma_app` : `$env:PGPASSWORD = "pharma_dev"` dans la fenêtre (sinon il est demandé, saisie masquée).
1. `-Preparer -WhatIf` (voir ce qui serait fait), puis `-Preparer` : dossier d'autorité de développement hors du dépôt
   (`%LOCALAPPDATA%\PharmaOfficine\central-dev`), mots de passe tirés au sort, variables **d'utilisateur Windows**
   (`PHARMA_CLOUD_DOSSIER`, `PHARMA_CLOUD_MOT_DE_PASSE`, `PHARMA_CLOUD_CONNEXION`, `ConnectionStrings__Pharmacie` vers
   `pharmacie_dev`, `Synchronisation__Dossier`), rôle de connexion `pharma_cloud_dev_vs`, autorité et certificat du
   serveur, officine « Développement (pharmacie_dev) » créée au central, **code d'activation affiché** (usage unique, 24 h).
   Prérequis : la base centrale `pharmacie_cloud_dev` (scripts `database/migration/cloud/001` à la dernière ; voir
   [mise-en-production.md](mise-en-production.md), parcours du serveur central).
2. **Redémarrer Visual Studio** (il ne voit les nouvelles variables qu'au redémarrage).
3. Profil **« API + Poste + Central »** › **F5**. Le central écoute en HTTPS sur 127.0.0.1:5090. Pendant le débogage, la **page d'état
   du central** (lecture seule, développement seulement) s'ouvre sur **http://127.0.0.1:5092** : officines, certificats, codes
   d'activation, chargement complet, derniers lots, époques, journal de sécurité. Elle demande le script central `029` passé sur
   `pharmacie_cloud_dev` puis `-Preparer` relancé (variable `PHARMA_CLOUD_ETAT_CONNEXION`) ; sans elle, le central démarre quand même.
4. Dans le poste, en `titulaire` : **Administration › Synchronisation** : adresse `https://127.0.0.1:5090/`, synchronisation
   activée, enregistrer, puis coller le **code d'activation** (`-Activer` réaffiche la marche à suivre et un code neuf si
   besoin ; `-Etat` montre où l'on en est).
5. Le premier envoi charge toute la base au central : quelques minutes. Arrêter le débogage interrompt l'envoi, qui reprend
   au lancement suivant.
6. **Écrans du central** (lot S7.1, facultatif) : passer les scripts centraux `030` puis `031` sur `pharmacie_cloud_dev`, relancer
   `-Preparer` (compte `editeur.dev`, mot de passe provisoire affiché une fois), redémarrer Visual Studio, profil **« Central + Écrans »** :
   https://127.0.0.1:5094/ ; code de second facteur dans `%LOCALAPPDATA%\PharmaOfficine\central-dev\codes\editeur.dev.txt`.
   Voir [ecrans-central.md](ecrans-central.md) § 6.

**Effet à connaître** : tant que les variables sont posées, **toute** API lancée par ce compte Windows (profil
« API + Poste client », `dotnet run` compris) vise `pharmacie_dev` et non plus `pharmacie_test` : les variables
d'environnement passent avant `appsettings.Development.json`. Les tests, eux, ne sont pas concernés (ils lisent
`PHARMA_TEST_CNX` ou le fichier).

Retour en arrière : décocher d'abord « Synchronisation activée » à l'écran, puis `-Retirer -WhatIf` et `-Retirer`
(variables, rôle et dossier ; rien n'est supprimé en base). Détail et risques :
[poste-de-developpement.md](poste-de-developpement.md), « Lancer API + Poste + Central dans Visual Studio ».

Les secrets du central de développement restent **dans les variables d'utilisateur Windows de ce PC** : ne jamais les
recopier dans un fichier du dépôt, un ticket ou un message.

### 6 bis. Vitrine Tracodex Qarib (facultatif)

- **Image fictive, sans préparation** : profil **« Vitrine (essai) »** (ou « API + Poste + Central + Vitrine (essai) ») de
  `PharmaOfficine.slnLaunch` : application patient sur http://localhost:5196, 35 officines fictives.
- **Officines réelles du central de développement** (`pharmacie_cloud_dev`) : après le § 6 b, suivre les étapes A à F ci-dessous,
  dans une fenêtre Windows PowerShell 5.1, **une commande à la fois** (un collage de plusieurs lignes peut en inverser l'ordre).
  Les secrets sont posés par le développeur lui-même et ne sont jamais affichés ni écrits dans un fichier du dépôt ; clés et
  certificats restent hors du dépôt. Détail et raisons : [vitrine-dev-reelle.md](vitrine-dev-reelle.md). Fait de bout en bout le
  2026-12-01 sur le poste du titulaire (envoi n° 15 signé, vérifié et appliqué par la vitrine, état `fermee`).

**A. Variables d'utilisateur (une fois par PC), puis redémarrer Visual Studio**
```powershell
[Environment]::SetEnvironmentVariable('TRACODEX_VITRINE_CLIENT_MDP', [Environment]::GetEnvironmentVariable('PHARMA_CLOUD_MOT_DE_PASSE','User'), 'User')
```
```powershell
$b = New-Object byte[] 24; (New-Object System.Security.Cryptography.RNGCryptoServiceProvider).GetBytes($b); [Environment]::SetEnvironmentVariable('TRACODEX_VITRINE_CERTIFICAT_MDP', [Convert]::ToBase64String($b), 'User'); $b = $null
```
Contrôle (affiche `True` deux fois) :
```powershell
'TRACODEX_VITRINE_CERTIFICAT_MDP','TRACODEX_VITRINE_CLIENT_MDP' | % { "$_ : " + [bool][Environment]::GetEnvironmentVariable($_,'User') }
```

**B. Fenêtre de travail** (nouvelle fenêtre PowerShell : elle lit les variables d'utilisateur ; la connexion du propriétaire de la
base centrale n'est posée que pour cette fenêtre ; `pharma_app` / `pharma_dev` sont les identifiants de développement du § 3)
```powershell
cd C:\MesAtlassian\pharmaofficine
```
```powershell
$env:TRACODEX_CENTRAL_ADMIN_CONNEXION = "Host=localhost;Port=5432;Database=pharmacie_cloud_dev;Username=pharma_app;Password=pharma_dev"
```
```powershell
dotnet build src\Pharma.Cloud.Api -v q
```

**C. Clé de signature du central** : affiche la **clé publique** à noter (si une clé existe déjà, remplacer `generer` par `afficher` ;
une clé existante n'est jamais remplacée)
```powershell
dotnet src\Pharma.Cloud.Api\bin\Debug\net10.0\Pharma.Cloud.Api.dll --vitrine-cle generer
```

**D. Certificat client du central** : affiche l'**empreinte du client** à noter
```powershell
dotnet src\Pharma.Cloud.Api\bin\Debug\net10.0\Pharma.Cloud.Api.dll --vitrine-cle certificat --sortie "$env:PHARMA_CLOUD_DOSSIER\cles-vitrine\client-dev.pfx"
```

**E. Certificat TLS du port d'entrée de la vitrine (5097)** : la dernière ligne est l'**empreinte du serveur** à noter
```powershell
New-Item -ItemType Directory -Force C:\MesAtlassian\demo-tracodex\outils\qarib-dev
```
```powershell
$c = New-SelfSignedCertificate -DnsName localhost -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(2); Export-PfxCertificate -Cert $c -FilePath C:\MesAtlassian\demo-tracodex\outils\qarib-dev\ingestion-localhost.pfx -Password (ConvertTo-SecureString ([Environment]::GetEnvironmentVariable('TRACODEX_VITRINE_CERTIFICAT_MDP','User')) -AsPlainText -Force) | Out-Null; Remove-Item ("Cert:\CurrentUser\My\" + $c.Thumbprint); [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($c.RawData)).Replace('-','')
```

**F. Profils Visual Studio et lancement**
- Les profils sont dans le dépôt, **sans aucun mot de passe** :
  - « Vitrine (dev réelle) » (`src/Pharma.Vitrine/Properties/launchSettings.json`) : ports 5096 (public) et 5097 (entrée), données
    et données d'essai dans `C:\MesAtlassian\demo-tracodex\outils\qarib-dev\` (journaux : `C:\Logs\Tracodex\Qarib\`), `Vitrine__ClesPubliques__0__Cle` = clé publique (C),
    `Vitrine__Ingestion__EmpreintesClients__0` = empreinte du client (D), `Vitrine__Ingestion__CertificatServeur` = PFX de E ;
  - « Central (publication dev) » (`src/Pharma.Cloud.Api/Properties/launchSettings.json`) : `Vitrine__Publication__Adresse` =
    `https://localhost:5097`, `Vitrine__Publication__CertificatClient` = `%PHARMA_CLOUD_DOSSIER%\cles-vitrine\client-dev.pfx`,
    `Vitrine__Publication__EmpreinteServeur` = empreinte du serveur (E).
- **Sur un NOUVEAU poste, les valeurs du dépôt sont celles du poste du titulaire** : chaque PC a ses propres clé et certificats.
  Remplacer dans ces deux fichiers la clé publique et les deux empreintes par celles notées en C, D et E (ne pas commiter ce
  changement sans accord du titulaire).
- Le chemin du certificat client accepte les variables d'environnement (`%PHARMA_CLOUD_DOSSIER%`, `ClientVitrine.Creer`, 2026-12-01) :
  aucun chemin personnel (`C:\Users\<nom>\…`) n'est écrit dans le dépôt. Le test `CentralVisualStudioTests` vérifie qu'aucun profil
  ne porte de mot de passe ni de chaîne de connexion.

**G. Lancer dans Visual Studio**
1. **Fermer puis rouvrir Visual Studio** si une variable d'utilisateur vient d'être posée (étape A) : il ne lit les variables qu'à
   son démarrage.
2. Ouvrir `PharmaOfficine.slnx` (ou `.sln`).
3. Dans la liste déroulante à côté du bouton ▶ (démarrage de plusieurs projets), choisir
   **« API + Poste + Central + Vitrine (dev réelle) »**. Elle démarre, dans cet ordre : l'API de l'officine (5081), l'API du central
   avec le profil « Central (publication dev) » (https://127.0.0.1:5090, page d'état http://127.0.0.1:5092), les écrans du central
   (https://127.0.0.1:5094), le poste, et la vitrine avec le profil « Vitrine (dev réelle) ».
4. **F5**. Le navigateur s'ouvre sur l'application Tracodex Qarib : http://localhost:5096.
5. **Contrôles** :
   - http://localhost:5096/api/v1/etat répond `{"etat":"fermee",…}` : normal, l'interrupteur de l'éditeur est coupé ; l'application
     affiche « Tracodex Qarib arrive bientôt » ;
   - fenêtre de sortie de l'API du central : « Vitrine : instantané N applique (0 officine(s), 0 garde(s), … octets) » ;
   - journaux de la vitrine et du service patient : `C:\Logs\Tracodex\Qarib\` (`vitrine-AAAAMMJJ.log`, `patient-AAAAMMJJ.log`, comme les autres applications) (« Instantané appliqué : numéro N ») ;
   - écrans du central › Tracodex Qarib › Envois : l'envoi apparaît, sans alerte.
6. **Arrêter** : Maj+F5 (arrête tous les projets de la configuration).
7. Autres configurations : « API + Poste + Central + Vitrine (essai) » ou « Vitrine (essai) » pour l'image fictive (port 5196) ;
   « API + Poste + Central » sans vitrine.

**H. Voir des officines (sur décision du titulaire)**
1. Sur le poste, en titulaire : Administration › Tracodex Qarib : fiche publique (nom, adresse, téléphone), horaires, puis Accord :
   lire la charte jusqu'au bout, cocher, mot de passe. Le bandeau dit « accord enregistré — envoi au serveur central en cours ».
2. La synchronisation envoie l'accord au central ; le central refait l'image **tout de suite** (envoi immédiat).
3. **Sur décision du titulaire seulement** : écrans du central (compte éditeur) › Tracodex Qarib › interrupteur : cocher R1, R4,
   R7, saisir le code reçu. Les officines publiables apparaissent dans l'application en moins d'une minute.
4. **Refermer après l'essai** : même écran, code seul ; la vitrine se vide à l'envoi suivant.

**I. Vérifier sans Visual Studio** (ce qui a été fait le 2026-12-01 pour valider les étapes A à F)
- Compiler la vitrine et le central (dans `bin\horsvs\…` si Visual Studio verrouille les DLL), poser dans une fenêtre PowerShell
  les variables d'utilisateur du central et de la vitrine (lues par `[Environment]::GetEnvironmentVariable(nom,'User')`, jamais
  affichées) et les mêmes `Vitrine__…` que les profils, lancer la vitrine puis le central, attendre 40 s, lire
  http://localhost:5096/api/v1/etat (`fermee`), puis arrêter les deux processus par leur numéro (PID). Résultat du 2026-12-01 :
  instantané n° 15 signé par le central, vérifié et appliqué par la vitrine en 2,2 s (environ 200 Ko, 0 officine).
- Ou par la console du central (fenêtre de l'étape B) : `--vitrine-etat` (interrupteur, clés, dernier envoi reçu) et
  `--vitrine-envoyer` (calcule, signe et envoie un instantané tout de suite).

**J. Pièges rencontrés le 2026-12-01**
- `[Security.Cryptography.RandomNumberGenerator]::Fill` n'existe pas dans Windows PowerShell 5.1 : utiliser la commande de
  l'étape A (`RNGCryptoServiceProvider`).
- Un collage de plusieurs lignes peut être exécuté dans le désordre (la valeur était enregistrée avant d'être tirée : « La valeur
  ne peut pas être null ») : coller **une commande à la fois**.
- « Variable TRACODEX_CENTRAL_ADMIN_CONNEXION absente » : poser la connexion du propriétaire de l'étape B dans la même fenêtre.
- `-ExecutionPolicy Bypass -File …` seul n'est pas une commande : écrire `powershell -ExecutionPolicy Bypass -File …`.
- La console du central ne remplace jamais une clé de signature existante : `afficher` au lieu de `generer`.
- La sauvegarde par `psql-proprio.ps1 -Dump` (compte `pharma_app`, `--enable-row-security`) peut être incomplète pour les tables
  du central protégées par la sécurité par ligne : pour une sauvegarde complète, passer par le compte `postgres` (pgAdmin).

Contrôle des variables d'utilisateur du projet (noms seulement, jamais les valeurs) :
```powershell
[Environment]::GetEnvironmentVariables('User').Keys | ? { $_ -match '^(PHARMA|TRACODEX|ConnectionStrings|Synchronisation|SuperAdmin)' } | sort
```
Poste complet (§ 4, § 6 b et vitrine) : `ConnectionStrings__Pharmacie`, `PHARMA_API`, `PHARMA_CLOUD_CONNEXION`, `PHARMA_CLOUD_DOSSIER`,
`PHARMA_CLOUD_ECRANS_CONNEXION`, `PHARMA_CLOUD_ETAT_CONNEXION`, `PHARMA_CLOUD_MOT_DE_PASSE`, `Synchronisation__Dossier`,
`TRACODEX_VITRINE_CERTIFICAT_MDP`, `TRACODEX_VITRINE_CLIENT_MDP` ; `SuperAdmin__Fichier` si le compte de super administrateur
d'essai est utilisé.

---

## 7. Démonstration en conteneurs (facultatif)

1. Installer WSL 2 et Docker Desktop : [installation-docker.md](installation-docker.md).
2. `Copy-Item deploy\demo\.env.example deploy\demo\.env`, remplacer chaque valeur `A-REMPLACER` (le fichier `.env` n'est
   **jamais** commité).
3. `docker compose -f deploy/demo/docker-compose.yml --env-file deploy/demo/.env up -d --build`.

Détail, état et points restant à vérifier : [demo-cloud.md](demo-cloud.md).

---

## 8. Règles du projet à connaître avant d'écrire du code

À lire en premier :

| Document | Contenu |
| --- | --- |
| [architecture.md](architecture.md) | Couches `Api` → `Application` → `Domain` ← `Infrastructure`, poste Blazor |
| [regles-metier.md](regles-metier.md) | Toutes les règles implémentées ; **toute nouvelle règle y est ajoutée dans la même modification** |
| [fonctionnalites.md](fonctionnalites.md) | Toutes les fonctionnalités (faites / en attente) ; **mis à jour à chaque modification** |
| [charte-graphique.md](charte-graphique.md) | Classes, tailles, couleurs, règle des listes ; écrans sans défilement à 1366 × 768 et 1536 × 890 |
| [base-de-donnees.md](base-de-donnees.md), [scripts-base-de-donnees.md](scripts-base-de-donnees.md) | Schéma, scripts, ordre de passage |
| [reste-a-faire-synthese.md](reste-a-faire-synthese.md) | Ce qui reste à faire, décisions du titulaire |
| [securite-et-droits.md](securite-et-droits.md) | Droits, actions sensibles |

Règles qui reviennent tout le temps :

- **Scripts SQL** : idempotents (rejouables sans effet), nom parlant, numéro suivant ; le **script d'init**
  (`database/init/officine/01_schema.sql`, `03_seed_referentiel.sql`) mis à jour **dans la même modification** (un test le vérifie) ;
  passés sur `pharmacie_dev` et `pharmacie_test` après sauvegarde ; SQL toujours paramétré.
- **Écrans** : charte graphique, aucun défilement de page (seul un tableau défile dans son cadre), tableaux paginés avec
  filtres au-dessus, listes déroulantes seulement pour des valeurs bornées ; vérifier le rendu réel, thèmes clair et sombre,
  aux deux tailles.
- **Secrets** : jamais dans un fichier du dépôt (`appsettings.json` versionné a `Password=` vide) ; `appsettings.Development.json`
  et `deploy/demo/.env` restent locaux.
- **Jamais dans git** : vidéos (exclues par `.gitignore`), dossier `docs/taches/` (échanges de travail), sauvegardes de bases,
  fichiers `.env`.
- **Aucun nom de logiciel d'un autre éditeur** dans le code, les docs, les scripts ou les messages de commit (vérifié par le test `AucunNomTiersTests`).
- **Nouveau fichier `.md` ou `.ps1`** : l'ajouter aux **deux** solutions Visual Studio (`PharmaOfficine.slnx` et
  `PharmaOfficine.sln`, dossier correspondant) dans la même modification ; le test `SolutionFichiersTests` le vérifie.
- **Paquets NuGet** : jamais publiés depuis un poste de développement ; une nouvelle dépendance seulement sous licence
  permissive, version gérée dans `Directory.Packages.props`.
- **Port 5081** : c'est celui de l'API lancée dans Visual Studio (le poste le vise par `PHARMA_API`) ; pour un essai à côté,
  utiliser les ports 5083 à 5086 et arrêter ses propres instances après usage.
- **Scripts de sauvegarde, de restauration et du 2e serveur** : leur base par défaut est celle d'une officine en production
  (`tracodex` après le renommage du produit) ; sur un PC de développement, toujours préciser la base, par exemple
  `.\scripts\sauvegarde_pharmacie.ps1 -Base pharmacie_dev`.
- **Nom du produit (Tracodex, 2026-11-29)** : en production, le logiciel s'installe sous `C:\Program Files\Tracodex`, ses
  données sous `C:\ProgramData\Tracodex`, ses journaux sous `C:\Logs\Tracodex`, le service s'appelle « Tracodex API », les
  exécutables `Tracodex.Api.exe` et `Tracodex.exe` (poste), et les variables d'environnement sont `TRACODEX_*` /
  `TRACODEX_CENTRAL_*`. Sur un PC de développement **rien n'est à changer** : les anciens dossiers `…\PharmaOfficine` sont
  relus s'ils existent (jamais déplacés), les variables `PHARMA_*` restent lues en secours, les bases restent `pharmacie_dev` et
  `pharmacie_test`. Les espaces de noms et projets `Pharma.*` ne changent pas.
- **Livraison signée** : le contrôle du manifeste (refus de démarrer si un fichier livré est modifié) n'existe que dans une
  livraison fabriquée par `scripts\mep\creer_livraison.ps1` ; il ne s'applique jamais à l'API lancée depuis Visual Studio.
- Fin de chaque tâche : build et tests au vert, docs à jour (règles métier, fonctionnalités, reste à faire), liste des
  fichiers modifiés.

---

## 9. Liste de contrôle finale

- [ ] `dotnet --version` ≥ 10.0.100
- [ ] `psql --version` 18.x, service PostgreSQL démarré
- [ ] `dotnet build PharmaOfficine.slnx` : 0 erreur
- [ ] Bases `pharmacie_dev` et `pharmacie_test` créées, `appsettings.Development.json` présent (non commité)
- [ ] Nomenclature importée et jeu 905 chargé (facultatif mais conseillé)
- [ ] Variable d'utilisateur `PHARMA_API` = `http://localhost:5081/`, Visual Studio redémarré
- [ ] Profil « API + Poste client » : connexion en `titulaire` / `demo` réussie
- [ ] `dotnet test PharmaOfficine.slnx` : tout au vert
- [ ] (Facultatif) profil « API + Poste + Central » préparé et officine de développement activée
- [ ] (Facultatif) vitrine Tracodex Qarib : profil « Vitrine (essai) » ouvert sur http://localhost:5196 ; pour les officines réelles,
      variables `TRACODEX_VITRINE_*` posées et [vitrine-dev-reelle.md](vitrine-dev-reelle.md) suivi
- [ ] (Facultatif) Docker Desktop installé, démo en conteneurs démarrée
- [ ] Documents du § 8 lus

---

## 10. Problèmes fréquents

Voir [poste-de-developpement.md](poste-de-developpement.md) § 6 (scripts PowerShell bloqués, PostgreSQL introuvable, accents,
WebView2, fichiers verrouillés, NuGet 401, serveur injoignable) et [installation-docker.md](installation-docker.md) § 8 pour
Docker.
