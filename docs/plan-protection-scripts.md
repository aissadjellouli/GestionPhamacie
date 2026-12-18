# Plan : protéger les scripts livrés (SQL dans le programme, PowerShell réduits)

> Demande du titulaire (2026-12-18) : « protège les scripts est possible ? », puis « prépare le plan des scripts SQL dans le programme et
> les scripts PowerShell ». **Plan seulement : aucun code avant le go du titulaire.** Suite de `docs/protection-du-code.md` (§ 6 bis).

## 1. Ce qui est constaté (livraison `C:\Livraison-2026-12-18c`, commit 7ea1e978)

| Livré | Aujourd'hui | Lisible ? |
|---|---|---|
| `Api\database\*.sql` (scripts numérotés 001 à 263) et `Api\database\init\officine\*.sql` (init 01 à 07) | Fichiers en clair, **sans commentaires** (nettoyage à la fabrication) | **Oui**, en clair |
| `scripts\**\*.ps1` (23 fichiers) | 22 sont déjà des **lanceurs** : une ligne qui appelle `Tracodex.Api.exe` (`Get-OutilTracodex`), la logique est en C# dans `Pharma.Outils`, obfusqué. Restent lisibles : le **bloc d'aide** (`.SYNOPSIS`, `.DESCRIPTION`, gardé exprès pour `Get-Help`) et la liste des paramètres avec leurs commentaires | Aide et paramètres : oui ; logique : non |
| `scripts\garde_script.ps1` (171 lignes) | Seul script qui porte de la logique : contrôle de la livraison (manifeste signé) avant tout lancement, recherche de `Tracodex.Api.exe` | **Oui** |
| Nos `.dll` | Obfusqués (.NET Reactor : textes chiffrés, flux embrouillé) ; **noms publics laissés en clair** (`-obfuscate_public_types 0`) | Difficilement |

Qui exécute les scripts SQL aujourd'hui (constaté dans le code) :

- **Création de la base** (`Pharma.Outils/CreerBaseOfficine.cs`) et **mise à jour** (`Pharma.Outils/MettreAJourBaseOfficine.cs`) : `psql -f <fichier>`
  sur les fichiers de `database\` et `database\init\officine\` ; certains avec `-v officine_id=…`. `psql` accepte déjà un script par
  l'**entrée standard** (`-f -`, utilisé pour le mot de passe : `OutilsPostgres.EntreeAvecVariables`).
- **Bascule sur le PC de secours** (`Pharma.Outils/BasculerPcSecours.cs`) : cherche les scripts 04_111b, 05_163b, 06_166b, 07_245b près de l'API.
- **Restauration et test de restauration** dans l'API (`Infrastructure/Sauvegardes/RestaurationPostgres.cs`, dossier `database` à côté de
  l'API, enregistré dans `DependencyInjection.cs`) : écrit un fichier temporaire de `\i '<chemin>'` et le passe à `psql` (3 lots : 001–032
  en transaction, 033 seul, 034 et suivants en transaction).
- **Commandes propres à `psql`** (`\set`, `\if`, `\i`…) : présentes dans `01_schema.sql`, `03_seed_referentiel.sql`,
  `130_synchronisation_familles_nominatives.sql` (et `clean.sql`, jamais livré). Ces scripts ne passent donc **pas** tels quels par Npgsql :
  `psql` reste nécessaire.
- **Copie dans la livraison** : `Pharma.Api.csproj` (lignes 15 et 18) copie les `.sql` dans `database\` à la publication.
- **Dossier technique (fiscalité, 6 ans)** : `scripts-sql-sha256.txt` liste chaque script SQL livré avec son SHA-256 ; le manifeste signé
  couvre chaque fichier livré.

## 2. Limites qui restent quoi qu'on fasse

1. **PostgreSQL exige du SQL en clair** pour l'exécuter : au moment de l'installation ou de la mise à jour, le texte passe à `psql` puis au
   serveur. Un administrateur du PC (journal des requêtes PostgreSQL, examen de la mémoire du processus) peut le capter.
2. **Une fois installées, tables, fonctions et déclencheurs se lisent dans la base** par qui a accès à PostgreSQL (le pharmacien est
   propriétaire de son serveur). Seul le déplacement en C# d'une règle la retire de la base (lot P3 ci-dessous).
3. Le programme qui contient les scripts contient aussi de quoi les relire : la protection repose sur l'obfuscation des `.dll`. C'est un
   frein sérieux, pas une impossibilité.

## 3. Lot P1 — scripts SQL rangés dans le programme

**But** : plus aucun fichier `.sql` dans la livraison ; les scripts voyagent **à l'intérieur** d'un `.dll` obfusqué et ne sont jamais écrits
sur le disque du PC de l'officine.

### Étapes

1. **Ressources embarquées.** Les `.sql` livrés (mêmes règles d'inclusion qu'aujourd'hui : jamais `clean.sql`, jamais `101b`) deviennent des
   ressources d'un assembly (proposition : `Pharma.Infrastructure.dll`, déjà obfusqué, utilisé par l'API et par `Pharma.Outils`).
   Ils y sont mis **après nettoyage des commentaires**, comme aujourd'hui.
   *Point technique à vérifier à l'essai : .NET Reactor chiffre les textes du code (`-stringencryption`) ; le chiffrement des
   **ressources** est une option distincte de l'outil, à activer et à essayer (non constaté à ce jour).*
2. **Un seul lecteur des scripts** (`ScriptsBase`, Infrastructure) : liste ordonnée (numéro, nom, contenu, empreinte), mêmes règles de tri
   et d'exclusion qu'aujourd'hui (`^\d{3}_`, scripts « b » à part).
3. **Exécution par l'entrée standard de `psql`** (`-f -`) au lieu de `-f <fichier>` : le texte ne touche pas le disque. Variables
   (`-v officine_id=…`) et commandes `\set` / `\if` conservées, puisque c'est toujours `psql`.
   - `CreerBaseOfficine`, `MettreAJourBaseOfficine`, `BasculerPcSecours` : lisent `ScriptsBase` au lieu du dossier.
   - `RestaurationPostgres` : envoie `BEGIN;` + contenu des scripts + `COMMIT;` par l'entrée standard au lieu du fichier de `\i`.
     Aucun script de `database\migration\officine` ni de `database\init\officine` n'utilise `\i` (constaté le 2026-12-18) : seul le rejeu
     s'en sert, et il disparaît.
4. **Fabrication** : `Pharma.Api.csproj` ne copie plus les `.sql` ; `nettoyer_livraison.ps1` nettoie les scripts **avant** leur mise en
   ressource (aujourd'hui : après publication) ; contrôle ajouté « aucun `.sql` dans la livraison ».
5. **Traçabilité fiscale conservée** : le dossier technique garde `scripts-sql-sha256.txt`, calculé sur les **mêmes textes** que ceux
   embarqués. Nouvelle commande `Tracodex.Api.exe --lister-scripts` (numéro, nom, SHA-256, sans le contenu) pour prouver, sur un serveur,
   quels scripts il porte. Le contenu complet reste dans le dossier technique (jamais en officine).
6. **Mise à jour d'une installation existante** : la livraison suivante ne contient plus `Api\database\`. La procédure de mise à jour
   supprime l'ancien dossier `database\` de l'API (sinon les anciens scripts resteraient lisibles sur le disque).

### Ce que P1 change pour l'équipe

- Le dépôt garde les `.sql` dans `database\` (édition, revue, tests SQL inchangés) : seule la **livraison** change.
- Les essais en machines virtuelles (`scripts/dev/vm`) qui utilisent `Api\database` sont à adapter.

### Tests

- Tous les scripts du dépôt (hors exclusions) sont dans la ressource, dans l'ordre, octet pour octet après nettoyage.
- Création de base, mise à jour et restauration réelles (tests SQL existants `Pharma.Infrastructure.Sql.Tests`, base jetable) sans dossier `database`.
- Architecture : aucune lecture de `database\` dans le code livré ; aucun `.sql` dans une livraison fabriquée.
- Essai réel en VM : installation neuve et mise à jour depuis la livraison 18c.

## 4. Lot P2 — scripts PowerShell réduits au strict minimum

Constat : la logique est **déjà** en C# obfusqué (22 lanceurs sur 23). Il reste à retirer ce qui renseigne encore.

1. **Bloc d'aide** : remplacé par une aide courte et générique (« Usage : voir le guide d'installation ») ; l'aide détaillée part dans le
   programme (`Tracodex.Api.exe <commande> --aide`) et dans la documentation remise à l'installateur. *Décision du titulaire : perdre
   `Get-Help` détaillé sur le PC serveur.*
2. **Commentaires des paramètres** : retirés au nettoyage (aujourd'hui gardés sur la ligne `param`).
3. **`garde_script.ps1`** : sa logique (contrôle du manifeste) existe déjà en C# (`verifier-livraison`). Le garde ne garderait que
   l'appel à `Tracodex.Api.exe`. *Limite : le contrôle du programme lui-même doit rester fait avant de le lancer ; à étudier pour ne pas
   affaiblir la protection contre la modification (lot S2).*
4. Tests : `ScriptsLivraisonTests` étendus (aucun commentaire, aide générique, une seule instruction utile par lanceur).

## 5. Lot P3 (plus tard, au cas par cas) — règles SQL qui ont de la valeur réécrites en C#

Seul moyen de retirer une règle **aussi de la base installée**. À faire fonction par fonction, après inventaire des fonctions SQL qui portent
un vrai savoir-faire (calculs, contrôles), pas pour les tables, index et déclencheurs d'intégrité (le journal fiscal non modifiable doit
**rester** garanti par la base).

## 6. Option complémentaire — noms publics brouillés

Passer `-obfuscate_public_types 1` à .NET Reactor : les noms publics (`SourceOdbc`, `DetectionReprise`…) ne seraient plus lisibles.
*Risque à vérifier à l'essai : noms utilisés par la configuration, la sérialisation JSON enregistrée et l'injection de dépendances.*

## 7. Ordre proposé et points à décider

| Lot | Gain | Effort |
|---|---|---|
| P1 SQL dans le programme | Plus aucun script SQL lisible dans la livraison | Moyen à fort (4 lecteurs à changer, fabrication, essais VM) |
| P2 PowerShell | Plus d'aide ni de commentaires lisibles | Faible |
| Noms publics | Programme plus dur à lire | Faible à moyen (essais) |
| P3 règles en C# | Règles retirées de la base | Fort, au cas par cas |

Le point technique à lever d'abord est au § 8 ; les décisions du titulaire, au § 9.

## 8. Point à vérifier d'abord : scripts SQL rangés dans le programme et .NET Reactor

Constaté le 2026-12-18 :

- Les scripts SQL livrés pèsent **5,8 Mo** (265 fichiers, déjà nettoyés de leurs commentaires) ; `Pharma.Infrastructure.dll` livré : 9 Mo.
- L'obfuscation actuelle (`scripts/mep/obfusquer_livraison.ps1`) passe `-stringencryption 1` : dans la livraison 18, **aucune requête SQL
  n'est lisible** dans `Pharma.Infrastructure.dll` (les requêtes écrites dans le code C# sont bien chiffrées).
- La version installée de .NET Reactor propose `-resourceencryption [1|0]` (« Resource Encryption & Compression », lu dans l'aide de
  `dotNET_Reactor.Console.exe`). **Cette option n'est pas passée aujourd'hui** ; sa valeur par défaut n'est pas connue (non vérifiée).

Deux façons de ranger les scripts dans le programme :

| Façon | Protection par Reactor | Limite |
|---|---|---|
| **A. Ressources embarquées** (fichiers `.sql` mis tels quels dans le `.dll`) | `-resourceencryption 1`, **jamais essayé** dans ce projet | À prouver à l'essai : ressources illisibles dans le `.dll` protégé, et toujours relues correctement par le programme |
| **B. Textes dans le code C#** (fichier `.cs` produit à la compilation, un texte par script) | `-stringencryption 1`, **déjà en place et constaté efficace** | Les textes d'un `.dll` ont un plafond de 16 Mo (format .NET) ; 5,8 Mo de SQL y prennent environ 11,6 Mo (stockés en UTF-16), à partager avec les autres textes, et le total grandit à chaque nouveau script |

Proposition : **A**, à condition que l'essai le valide ; **B** seulement en repli (plafond proche).

Essai à faire avant tout autre code de P1 (petit, sans toucher la livraison réelle) :

1. un petit `.dll` d'essai qui embarque 2 scripts SQL en ressource et les relit ;
2. protection par .NET Reactor avec les réglages actuels **plus** `-resourceencryption 1` ;
3. contrôles : aucun mot SQL lisible dans le `.dll` protégé (recherche en UTF-8 et UTF-16), relecture identique octet pour octet, et
   même contrôle avec `-resourceencryption 0` pour connaître le comportement par défaut.

## 9. Questions au titulaire (à trancher avant tout code)

1. **P1 — scripts SQL dans le programme : go ?** Assembly qui porte les scripts : `Pharma.Infrastructure.dll` (proposé). Commence par
   l'essai du § 8.
   *Réponse du titulaire :*
2. **P2 — scripts PowerShell : accepter la perte de l'aide détaillée (`Get-Help`) sur le PC serveur ?** L'aide passerait dans
   `Tracodex.Api.exe <commande> --aide` et dans la documentation remise à l'installateur.
   *Réponse du titulaire :*
3. **Noms publics brouillés (§ 6) : faut-il l'essayer ?** Gain : programmes plus durs à lire ; risque à vérifier : configuration, JSON
   enregistré, injection de dépendances.
   *Réponse du titulaire :*
