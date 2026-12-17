# Scripts de la base de données : quel script lancer, quand, avec quel compte

Ce document est la **référence unique** pour créer ou mettre à jour une base. Le détail de chaque étape de la mise en production reste dans [mise-en-production.md](mise-en-production.md) ; la description de chaque script SQL est dans [base-de-donnees.md](base-de-donnees.md).

Les trois scripts PowerShell sont dans `scripts\mep\`. Ils enchaînent tout dans le bon ordre, avec des contrôles, et s'arrêtent à la première erreur (code de sortie 1). Ils acceptent `-WhatIf` (affiche ce qui serait fait, ne change rien). Aucun mot de passe n'est passé en paramètre : il est saisi à l'écran, reste en mémoire le temps du script et n'est jamais écrit sur disque (ou bien un fichier `pgpass.conf` existant est utilisé).

## 1. Quelle situation, quel script

| Situation | Script | PC | Compte PostgreSQL |
| --- | --- | --- | --- |
| Installation neuve d'une officine (base qui n'existe pas) | `creer_base_officine.ps1` | PC serveur de l'officine | `postgres` (superutilisateur) pour créer le rôle et la base ; `pharma_app` pour la structure |
| Mise à jour d'une officine en service | `mettre_a_jour_base_officine.ps1` | PC serveur de l'officine | `pharma_app` ; après la séparation des rôles : `postgres` avec `SET ROLE pharma_proprietaire` |
| Serveur central de synchronisation neuf | `00_creer_base_centrale.ps1` | serveur central | `postgres` pour créer la base ; le compte propriétaire pour les scripts |

**Emplacement (2026-12-04)** : dans le dépôt, `00_creer_base_officine.ps1` (numéro = ordre d'exécution ; livré sous le nom `creer_base_officine.ps1`) et `mettre_a_jour_base_officine.ps1` sont rangés avec leur init, dans `database/init/officine/` (fichiers d'init numérotés dans l'ordre où ils sont passés : `01_schema.sql`, `02_fuseau_horaire.sql`, `03_seed_referentiel.sql`, `04_111b_…`, `05_163b_…`, `06_166b_…` ; centrale : `00_` à `03_` ; Qarib : `00_`, `01_`) (depuis le dépôt, remplacer `scripts\mep\` par `database\init\officine\` dans les commandes ci-dessous). Dans la **livraison** (`creer_livraison.ps1`), ils restent dans `scripts\mep\` : les commandes ne changent pas. Le dossier publié avec l'API contient `Api\database\init\officine\`. Même rangement pour les deux autres bases (2026-12-04) : `database/init/cloud/` (init du central et `00_creer_base_centrale.ps1`, non livré en officine, à lancer depuis le dépôt : `.\database\init\cloud\00_creer_base_centrale.ps1`) et `database/init/qarib/` (`01_schema_patient.sql` et `00_creer_base_qarib.ps1`, base `qarib_patient` du service patient : propriétaire donné, rôle applicatif `qarib_patient_app` sans connexion ni droit de définition, `-WhatIf` possible, aucun mot de passe posé ; non livré en officine).

Toutes les commandes se lancent **depuis le dossier du dépôt** (ou de la livraison), dans une fenêtre PowerShell en administrateur. Si PowerShell refuse le script : `powershell -ExecutionPolicy Bypass -File .\scripts\mep\<script>.ps1 <paramètres>`.

Options communes : `-Hote` (défaut `localhost`), `-Port` (défaut 5432), `-PgBin` (dossier `bin` de PostgreSQL ; défaut : la version la plus récente de `C:\Program Files\PostgreSQL`).

### 1.1 Base neuve d'officine : `creer_base_officine.ps1`

```powershell
.\scripts\mep\creer_base_officine.ps1 -Base pharmacie
```

| Option | Rôle |
| --- | --- |
| `-Base <nom>` (obligatoire) | Nom de la base à créer (minuscules, chiffres, `_`) |
| `-CompteAdmin <compte>` | Compte qui crée le rôle et la base (défaut `postgres`) |
| `-SansSeparationRoles` | Ne lance pas `111b`. **Les journaux ne sont alors pas protégés** : à réserver aux essais |
| `-OfficineId <code>` | Officine qui passe de la version légère au logiciel complet (2026-12-10) : identifiant de l'officine au central, posé avant le référentiel et vérifié après ; refusé s'il est mal formé ou nul |
| `-WhatIf` | Simulation |

**Ce que fait le script, dans l'ordre**

1. Vérifie, sans toucher à la base : `psql`, `pg_dump`, `pg_restore` trouvés ; les en-têtes de `database\init\officine\01_schema.sql` et `03_seed_referentiel.sql` disent « 001 à NNN », NNN étant le dernier script numéroté de `database\migration\officine`. Sinon : **refus avant de commencer** (l'init est en retard, voir le développeur).
2. Vérifie que PostgreSQL répond, que la base **n'existe pas** (si elle existe : refus, rien n'est supprimé), que le compte d'administration a les droits nécessaires.
3. Crée le rôle `pharma_app` s'il manque (avec connexion et le droit `CREATEDB`, nécessaire à la restauration depuis l'application) ; demande alors le mot de passe à lui donner (12 caractères au moins, propre à cette pharmacie, noté au coffre). Ajoute `CREATEDB` s'il manque.
4. Crée la base (propriétaire `pharma_app`, UTF8).
5. Passe `init\officine\01_schema.sql`, puis `init\officine\02_fuseau_horaire.sql` (copie du script 083 : le fuseau horaire n'est pas repris dans `01_schema.sql`), puis `init\officine\03_seed_referentiel.sql`.
6. Sauf `-SansSeparationRoles` : passe `04_111b_roles_integrite.sql` avec le superutilisateur (voir 3.1).
6 bis. Passe `05_163b_droit_identifiant_base.sql` avec le superutilisateur, avec ou sans séparation des rôles (voir 3.9).
7. Vérifie : fuseau `Africa/Algiers` ; comptages de référence (69 wilayas toutes rattachées à une région, 548 daïras, 1 541 communes, 5 régions, rôles, utilisateurs, aucune vente) ; `pharma_app` lit et écrit (écriture d'essai annulée) ; avec `111b` : `objets_encore_a_pharma_app = 0`, propriétaire de la base `pharma_proprietaire`, `pharma_app` ne peut plus modifier `journal_audit`.

**Résultat attendu** : la ligne « Terminé », le compte de départ `titulaire` (mot de passe provisoire à changer à la première connexion), code de sortie 0.

**En cas d'échec** : lire le message. Si la base a été créée à moitié (échec après l'étape 4), elle contient des données partielles : le script ne la supprime jamais. Une base **sans aucune donnée réelle** se remet à vide à la main (parcours A, « Recommencer depuis zéro », avec sauvegarde) ; sinon voir « Retour arrière » plus bas.

### 1.2 Mise à jour d'une officine en service : `mettre_a_jour_base_officine.ps1`

```powershell
.\scripts\mep\mettre_a_jour_base_officine.ps1 -Base pharmacie -DossierSauvegarde "E:\Sauvegardes\Pharmacie"
```

| Option | Rôle |
| --- | --- |
| `-Base <nom>` (obligatoire) | Base de l'officine |
| `-DossierSauvegarde <dossier>` (obligatoire) | Où écrire la sauvegarde `pg_dump -Fc` (créé si besoin, de préférence disque externe). Le fichier `<base>_avant_maj_<date>_<heure>.dump` n'est jamais écrasé |
| `-SeparerRoles` | Si `111b` n'est pas fait, le passe juste après le script `111` |
| `-ContinuerMalgreConflitsChifa` | Reprend après un arrêt sur n° de facture Chifa, une fois la décision du titulaire prise |
| `-ScriptDepart <NNN>` | Premier script à rejouer. Défaut : **001, toujours**. Réservé à la reprise après incident (voir ci-dessous) |
| `-CompteSuperUtilisateur <compte>` | Défaut `postgres` ; demandé seulement si les rôles sont ou vont être séparés |
| `-DossierMigration <dossier>` | Dossier des scripts (défaut : `database\migration\officine` du dépôt). Pour une livraison : `<livraison>\Api\database` (scripts numérotés à plat, `Pharma.Api.csproj`) ; `111b`, `163b`, `166b`, `245b` sont alors pris dans son sous-dossier `init` |
| `-Script111b <fichier>` | Chemin de `04_111b_roles_integrite.sql` (défaut : `database\init\officine` de la livraison, sinon du dépôt) |
| `-Script163b <fichier>` | Chemin de `05_163b_droit_identifiant_base.sql` (défaut : `database\init\officine` de la livraison, sinon du dépôt) |
| `-SansDroitIdentifiantBase` | Ne lance pas `163b` (la détection de lignée de l'API rend alors « inconnu », voir 3.9) |
| `-NomService <nom>` | Service de l'API (défaut `Tracodex API`) |
| `-SansControleService` | Ne contrôle pas le service. **Essais sur une copie seulement** |
| `-WhatIf` | Simulation |

**Ce que fait le script, dans l'ordre**

1. Contrôles sans connexion : outils, scripts trouvés, **suite numérotée sans trou ni doublon** (hors numéros non attribués 113 et 119, et 213 réservé aux promotions Tracodex Qarib, voir [base-de-donnees.md](base-de-donnees.md), « Numérotation » ; même contrôle dans `creer_base_officine.ps1`), **service « Tracodex API » arrêté** (sinon refus).
2. Détection de l'état des rôles : séparés (`111b` déjà fait : rôle `pharma_proprietaire` présent, propriétaire de la base et des tables) ou non. État partiel : refus.
3. **Sauvegarde `pg_dump -Fc` obligatoire**, relue par `pg_restore --list`. Sans sauvegarde valide, rien n'est modifié.
4. Rejeu des scripts numérotés (`NNN_*.sql`, 001 à 999, **jamais les scripts « b »**), un par un, dans l'ordre, chacun avec `ON_ERROR_STOP`. Les scripts sont idempotents : il n'y a pas de table de suivi. Chaque script est lancé seul, **hors transaction** (le `033` contient `CREATE INDEX CONCURRENTLY`, interdit dans une transaction ; c'est le seul script dans ce cas).
5. **Avant le script `101`** (si `101` n'est pas encore appliqué) : les 3 requêtes de contrôle des n° de facture Chifa, en lecture seule. S'il y a des lignes : **arrêt** avec la liste. **Ne pas continuer : voir le titulaire.** Après sa décision, relancer avec `-ContinuerMalgreConflitsChifa`.
6. Avec `-SeparerRoles` et rôles non séparés : `111b` est passé (superutilisateur) juste après le script `111`.
6 bis. Après le rejeu, sauf `-SansDroitIdentifiantBase` : `163b` est passé (superutilisateur, rejouable, avec ou sans séparation des rôles).
7. Contrôles finaux et résumé : scripts joués, durée, état des rôles, chemin de la sauvegarde.

**Point de départ du rejeu (`-ScriptDepart`)**. Toujours le script **001** : toute la suite se rejoue sur une base déjà à jour, sans départ automatique (l'ancien départ à 101, qui contournait les échecs des scripts `007`, `018`, `097` et `098`, est supprimé : ces scripts, ainsi que `024`, `126` et `129`, sont corrigés, voir la règle des vues en 4). Le paramètre `-ScriptDepart <NNN>` reste, pour un **incident seulement** (reprise au script en échec) ; une fois la cause corrigée, relancer sans ce paramètre pour que toute la suite soit rejouée. La restauration d'une sauvegarde depuis l'application rejoue aussi toute la suite (001 à 032 en transaction, 033 seul, 034 et suivants en transaction).

**Comptes**
- Avant `111b` : `pharma_app`.
- Après `111b` : le superutilisateur, avec `SET ROLE pharma_proprietaire` dans la même session `psql` (`-c "SET ROLE pharma_proprietaire" -f script`). **[À VÉRIFIER]** Cette méthode n'a pas encore été essayée avec le compte `postgres` (aucun mot de passe superutilisateur disponible pour l'essai du 2026-11-16) : l'essayer sur une **copie** de la base avant la production. Le script contrôle en début de course que `SET ROLE pharma_proprietaire` donne bien le rôle attendu et s'arrête sinon.
- `111b` et `163b` : toujours le superutilisateur.

**Le script `101b` n'est jamais lancé par ce script** (voir 3.2).

**En cas d'échec** : le message donne le script en cause. Corriger la cause, relancer le même script, sans `-ScriptDepart` (toute la suite est rejouable ; `-ScriptDepart <numéro du script en échec>` n'est qu'un secours en cas d'incident). Si on ne s'en sort pas : retour arrière ci-dessous. Le service de l'API reste arrêté tant que la mise à jour n'est pas réussie.

### 1.3 Serveur central neuf : `00_creer_base_centrale.ps1`

```powershell
.\database\init\cloud\00_creer_base_centrale.ps1 -Base pharmacie_central -Proprietaire <compte propriétaire> -AvecTests
```

| Option | Rôle |
| --- | --- |
| `-Base <nom>` (obligatoire) | Nom de la base centrale |
| `-Proprietaire <compte>` (obligatoire) | Compte propriétaire de la base, distinct de `pharma_cloud_api`. Il doit exister (parcours E, étape 1.3) |
| `-CompteAdmin <compte>` | Compte qui crée la base (défaut `postgres`) |
| `-AvecTests` | Passe aussi les tests de `database\migration\cloud\tests` (transaction annulée) : psql doit se terminer sans erreur et la dernière ligne de la sortie annoncer « tous réussis » (format commun des tests : `\echo 'Tests NNN : tous réussis (transaction annulée)'`, vérifié par le test d'architecture `ScriptsMepTests`) |
| `-WhatIf` | Simulation |

**Ce que fait le script** : contrôle la suite `database\migration\cloud\001` au dernier (`104` à ce jour, sans trou) ; refuse si la base contient déjà des tables centrales ; crée la base si elle n'existe pas ; passe l'init du central (défaut) ou, avec `-ParScripts`, `001` au dernier dans l'ordre, avec le compte propriétaire ; vérifie les tables, la sécurité au niveau des lignes sur les tables miroir, le rôle `pharma_cloud_api` (créé **sans connexion** par `001`, propriétaire d'aucune table), les rôles `pharma_cloud_etat` (`029`) et `pharma_cloud_ecrans` (`030`, sans connexion ni droit sur les tables) ; avec `-AvecTests`, chaque fichier de test doit finir par « tous réussis ».

Depuis le 2026-12-04, une base neuve est créée par l'**init du central** (`database\init\cloud` : `01_roles_central.sql`, `02_schema_central.sql`, `03_complements_central.sql`), équivalent aux scripts `001` au dernier (test `InitCentralEquivalentScriptsTests`) ; `-ParScripts` rejoue à la place les scripts numérotés un par un. Le script refuse un init qui n'annonce pas le dernier script présent (init en retard). La clé secrète des identifiants publics de Qarib et les partitions du mois sont créées à chaque installation (`03_complements_central.sql`), jamais figées dans le dépôt.

**Régénérer l'init du central** (développeur, après chaque nouveau script central, dans la même modification) : `scripts\dev\generer_init_central.ps1` (rejeu sur une base jetable puis `pg_dump`). Une base centrale **existante** se met à jour par les scripts numérotés, jamais par l'init.

**Après le script** : le mot de passe de `pharma_cloud_api` se règle à part, par le superutilisateur (parcours E, étape 2.4) : `ALTER ROLE pharma_cloud_api LOGIN;` puis `\password pharma_cloud_api`. Ne jamais lancer les tests sur la base de production du central (parcours E, étape 2.2, **[À CONFIRMER]**).

### 1.4 Retour arrière (restauration de la sauvegarde)

Pour une mise à jour qui a échoué ou qu'on abandonne : la sauvegarde `.dump` faite par le script est la seule voie de retour pour les scripts 001 à 161 (ils n'ont pas de « Down ») ; à partir du 162, chaque script a aussi son script de retour arrière (section 4, règle 11). L'API reste arrêtée, puis restauration comme au parcours F1 de [mise-en-production.md](mise-en-production.md) (base d'abord restaurée sous un autre nom, contrôlée, puis renommée). Les ventes saisies depuis la sauvegarde sont perdues : décider vite, avant la reprise de l'activité. Les scripts déjà appliqués avant un échec sont sans perte de données (idempotents), le retour arrière n'est donc nécessaire que si la base reste inutilisable.

## 2. Les dossiers et leur rôle

| Dossier | Rôle |
| --- | --- |
| `database\init\officine\` | **Tous les scripts de mise en production** (décision du titulaire du 2026-11-24), livrés avec l'API dans `Api\database\init\officine\` (sauf `clean.sql`) : `02_fuseau_horaire.sql` (copie du 083, identique : test `InitCompletMepTests`) et les scripts d'administrateur `111b`, `163b`, `166b` (3.1, 3.9, 3.10). **Base neuve** d'officine : `01_schema.sql` (toute la structure) et `03_seed_referentiel.sql` (référentiel de départ) équivalent aux scripts 001 à NNN. À tenir à jour **à chaque nouveau script** : leur en-tête cite « 001 à NNN » et `creer_base_officine.ps1` refuse de créer une base si NNN n'est pas le dernier script. `clean.sql` remet une base à vierge (jamais en service) |
| `database\migration\officine\` | **Mise à jour** d'une base existante : scripts `NNN_nom.sql` rejoués dans l'ordre, idempotents. Seul script « b » restant : `101b` (irréversible, jamais automatique, 3.2) |
| `database\migration\cloud\` | Base **centrale** : scripts `001` au dernier, `105` à ce jour (`105` : service matériel, parc installé et garanties ; `104` : service matériel, référentiel des marques et modèles ; `103` : service matériel, commandes des officines ; `102` : service matériel, fournisseurs, catalogue et formules ; `066` : exceptions de réglage par réseau, liste de tous les réseaux et départ d'un réseau depuis le poste, avec le script local `192` ; `065` : action notée sur les codes de second facteur, statut `autre_action` ; `030` à `042` : écrans du central, lots S7.1 à S7.6 ; `041` : délai de grâce des mots de passe provisoires ; `042` : motif de la déconnexion après inactivité ; `043` : règles de rattachement des ordres du central ; `044` : ordre `activation_offre`), jamais sur une base d'officine |
| `database\migration\officine\tests\` | Tests SQL des scripts de `migration` (transaction annulée) ; `rejeu_complet.ps1` : rejeu de toute la suite sur une copie jetable (pas un test SQL) |
| `database\migration\cloud\tests\` | Tests SQL des scripts du central (lancés par `-AvecTests`) |
| `database\init\cloud\` | Init du central (base neuve) : `01_roles_central.sql`, `02_schema_central.sql` (généré par `generer_init_central.ps1`, ne pas modifier à la main), `03_complements_central.sql` (clé de Qarib tirée au sort, partitions du mois) |
| `database\data\` | Données **fictives** de démonstration (`9xx_*.sql`) : développement et recette seulement, **jamais en production** |

## 3. Scripts à part et cas particuliers

### 3.1 `111b` : séparation des rôles (journaux inaltérables)

`database\init\officine\04_111b_roles_integrite.sql`, une fois par base, avec le **superutilisateur**. Il crée le rôle sans connexion `pharma_proprietaire`, lui donne la base et les objets, et retire à `pharma_app` la modification et la suppression des journaux. Sans lui, `pharma_app` peut désactiver les déclencheurs de protection : la vérification nocturne détecte la falsification mais ne l'empêche pas.
- Base neuve : lancé par `creer_base_officine.ps1` (sauf `-SansSeparationRoles`).
- Mise à jour : option `-SeparerRoles`, ou à la main avec `psql` et le compte `postgres` : `psql -h localhost -U postgres -d <base> -v ON_ERROR_STOP=1 -f database\init\officine\04_111b_roles_integrite.sql` (résultat attendu : `objets_encore_a_pharma_app` = 0).
- Ensuite, **tous** les scripts de mise à jour passent par le superutilisateur avec `SET ROLE pharma_proprietaire`, plus jamais par `pharma_app`.

### 3.2 `101b` : jamais automatique

`database\migration\officine\101b_suppression_num_facture_chifa.sql` supprime la colonne obsolète `vente.num_facture_chifa` : **irréversible** (sauf restauration). Aucun script `mep` ne le lance. Il se passe seulement après la **décision explicite du titulaire**, les conflits de n° de facture Chifa tranchés dans l'application, une sauvegarde vérifiée et l'API arrêtée. Procédure : parcours B, étape 8 de [mise-en-production.md](mise-en-production.md).

### 3.3 `033` hors transaction

`033_index_performance.sql` contient `CREATE INDEX CONCURRENTLY`. Il ne peut pas être joué dans une transaction : les scripts `mep` lancent chaque fichier seul (pas de `BEGIN` autour, pas de `--single-transaction`). Un test d'architecture vérifie que `033` reste le seul script concerné.

### 3.4 Ne jamais rejouer un script isolé

Un ancien script rejoué seul peut ramener une **fonction ou une vue à une ancienne version** (exemple : rejouer `136` ou `137` après `139` remet l'ancienne définition). Toujours rejouer **toute la suite** depuis le script 001, c'est ce que fait `mettre_a_jour_base_officine.ps1`. Chaque script est écrit pour que ce rejeu ne change rien sur une base à jour (règle 2 ci-dessous).

### 3.5 `154` : rattrapage de la catégorie (données modifiées)

`154_parapharmacie_catalogue.sql` ne change pas de structure de table, mais **modifie des données** au premier passage : les produits encore en catégorie `medicament` qui remplissent la règle stricte (`parapharmacie_certaine` : hors nomenclature, sans DCI, classe libre, non remboursable, sans tarif de référence, aucune substance surveillée dans le nom) passent en `parapharmacie`. Le nombre s'affiche (`NOTICE : 154 : N produit(s) passé(s) …`) : le noter. Les rapports lisant la catégorie actuelle du produit, les ventes passées de ces produits passent de « médicaments » à « parapharmacie ». Rejoué, il ne trouve plus rien (0 produit). Les autres produits hors nomenclature se classent à la main (Administration › Nomenclature nationale, « Produits à classer »).

### 3.6 `155` : retour partiel en tiers payant (vue, déclencheurs, miroir central)

`155_retour_partiel_tiers_payant.sql` ajoute `retour_client_ligne.montant_organisme` (défaut 0 : les retours existants n'ont aucune part organisme, aucun retour n'étant permis en tiers payant avant lui) et `retour_client.chifa_corrige_le` / `chifa_corrige_par` ; il **remplace** la vue `v_vente_part_organisme` (mêmes colonnes : retours déduits, majoration retirée quand plus aucune boîte remboursée ne reste) et les fonctions du journal fiscal `journal_vente_depuis_retour` et `journal_vente_depuis_vente` (retour et annulation au TTC complet ; les lignes déjà écrites du journal ne changent pas). Aucune donnée modifiée. Rejouer la suite remet un instant l'ancienne vue (scripts 097, 098, 100) et les anciennes fonctions (112) jusqu'au passage de 155 : toujours rejouer **toute** la suite (3.4). Les deux tables sont **montantes** : après le passage, le miroir central (`database/migration/cloud/002_tables_miroir.sql`, colonnes ajoutées, test `SchemaMiroirTests` vert) doit être repassé sur les bases centrales ; avant cela, le central ignore les colonnes nouvelles reçues (`jsonb_populate_record`), sans erreur, et les lots bruts les gardent. Test : `database/migration/officine/tests/155_retour_partiel_tiers_payant_tests.sql` (transaction annulée, lot vendable à TVA 0 % nécessaire).

### 3.7 `156` : réglage « facture et retour laissés » (miroir central)

`156_reglage_taches_laissees_poste.sql` ajoute `parametre_caisse.taches_laissees_poste` (défaut `chiffre`, contrainte `ck_parametre_caisse_taches_laissees_poste` : `chiffre` ou `desactive`, posée une seule fois) ; aucune donnée modifiée, rejouable. `parametre_caisse` étant envoyée au serveur central, la colonne est ajoutée à `database\migration\cloud\002_tables_miroir.sql` (test d'alignement `SchemaMiroirTests` vert) : **repasser `002` sur les bases centrales** avant qu'une officine à jour n'envoie la ligne. Test : `database\migration\officine\tests\156_reglage_taches_laissees_poste_tests.sql` (transaction annulée). Sans script passé, l'API ne peut ni lire ni enregistrer le réglage : le poste garde alors son réglage précédent (aucun après un redémarrage : le fichier des tâches laissées n'est ni lu, ni écrit, ni supprimé).

### 3.8 `157` : rapprochement d'un volet après un retour (vue, déclencheurs, miroir central)

`157_rapprochement_volet_apres_retour.sql` (après 155) ajoute `regularisation_part_organisme.part_organisme_rendue_avant` (défaut 0 : aucune régularisation existante n'a suivi un retour en tiers payant) ; il **remplace** la vue `v_vente_part_organisme` (mêmes colonnes), `journal_vente_depuis_regularisation` (112) et `proteger_regularisation_part_organisme` (098), et pose le déclencheur `trg_regularisation_rendue_avant`. Aucune donnée modifiée ; rejouable. Rejouer la suite remet un instant la vue de 155 jusqu'au passage de 157 : toujours rejouer **toute** la suite (3.4). La table est **montante** : la colonne est ajoutée à `database/migration/cloud/002_tables_miroir.sql` ; **repasser `002` sur les bases centrales**. Retour arrière manuel décrit en fin de script. Test : `database/migration/officine/tests/157_rapprochement_volet_apres_retour_tests.sql` (transaction annulée, lot vendable à TVA 0 % nécessaire).

### 3.9 `163b` : droit de lire l'identifiant de la base (bascule du 2e serveur)

`database\init\officine\05_163b_droit_identifiant_base.sql`, par base, avec le **superutilisateur**, sur le modèle de `111b` (hors suite numérotée, rangé dans `database\init\officine` (scripts de mise en production, livrés avec l'API)). Il fait `GRANT EXECUTE ON FUNCTION pg_control_system() TO pharma_app` : **seul** droit accordé (« droit ciblé », décision du titulaire). L'API compare l'identifiant de la base (`pg_control_system()`) pour savoir si deux serveurs descendent de la même base ; sans ce droit (fonction réservée au superutilisateur) la détection rend « inconnu » et n'écarte jamais un serveur. Le compte de l'API est `pharma_app` **avec ou sans** la séparation des rôles (`111b`) : le script ne dépend donc pas de `111b`. Le droit est propre à chaque base : à refaire après une restauration sur une base neuve (fait par `basculer-pc-secours.ps1`).

- Outils : lancé par `creer_base_officine.ps1` (après `111b`), `mettre_a_jour_base_officine.ps1` (en fin de rejeu ; `-SansDroitIdentifiantBase` pour l'omettre, `-Script163b` pour le chemin) et `basculer-pc-secours.ps1` (sur la base restaurée). À la main : `psql -h localhost -U postgres -d <base> -v ON_ERROR_STOP=1 -f database\init\officine\05_163b_droit_identifiant_base.sql` (résultat attendu : `t`).
- Rejouable sans erreur. Refus s'il n'est pas lancé par un superutilisateur.
- Retour arrière (règle 11) : `database\migration\officine\retour\163b_droit_identifiant_base_retour.sql` (`REVOKE`), superutilisateur, rejouable.
- Test : `database\migration\officine\tests\163b_droit_identifiant_base_tests.sql` (aller, retour, aller, `has_function_privilege`) ; exige un superutilisateur sur une base jetable, **ignoré avec un message** sinon.

### 3.10 `166b` : droit de promouvoir la base (promotion automatique du 2e serveur)

`database\init\officine\06_166b_droit_promotion_base.sql`, par base, avec le **superutilisateur**, sur le modèle de `163b` (hors suite numérotée, rangé dans `database\init\officine` (scripts de mise en production, livrés avec l'API)). Il fait `GRANT EXECUTE ON FUNCTION pg_promote(boolean, integer) TO pharma_app` et rien d'autre. Sans ce droit, le 2e serveur ne peut pas se promouvoir automatiquement : alerte « promotion manuelle nécessaire », le script manuel reste. À passer sur le serveur **principal** : le droit est écrit dans le catalogue de la base et recopié sur le 2e serveur par la réplication.

- Outils : lancé par `creer_base_officine.ps1` (après `163b`), `mettre_a_jour_base_officine.ps1` (en fin de rejeu ; `-SansDroitPromotion` pour l'omettre, `-Script166b` pour le chemin) et `basculer-pc-secours.ps1` (sur la base restaurée, `-Script166b`).
- Rejouable sans erreur. Refus s'il n'est pas lancé par un superutilisateur.
- Retour arrière (règle 11) : `database\migration\officine\retour\166b_droit_promotion_base_retour.sql` (`REVOKE`), superutilisateur, rejouable.
- Test : `database\migration\officine\tests\166b_droit_promotion_base_tests.sql` (aller, retour, aller, aucun autre droit) ; exige un superutilisateur sur une base jetable, **ignoré avec un message** sinon.

### 3.10 bis `245b` : visibilité des connexions pour la sonde de sécurité de la base

`database\init\officine\07_245b_connexions_visibles_sonde.sql`, par base, avec le **superutilisateur** (jamais `pharma_app`), sur le modèle de `163b` et `166b` (hors suite numérotée, livré avec l'API). Il crée `public.connexions_base_visibles()` (SECURITY DEFINER, `search_path` figé : pid, compte, application, début, adresse des sessions de la base courante ; jamais le texte des requêtes) et n'en donne l'exécution qu'à `pharma_app`. Sans lui, la sonde ne voit que les sessions du compte de l'API et l'écran Administration › Sécurité de la base en avertit le titulaire.

- Outils : lancé par `creer_base_officine.ps1` (après `166b`), `mettre_a_jour_base_officine.ps1` (en fin de rejeu ; `-SansVisibiliteConnexions` pour l'omettre, `-Script245b` pour le chemin) et `basculer-pc-secours.ps1` (sur la base restaurée, `-Script245b`).
- Rejouable sans erreur. Refus s'il n'est pas lancé par un superutilisateur.
- Retour arrière (règle 11) : `database\migration\officine\retour\245b_connexions_visibles_sonde_retour.sql`, superutilisateur, rejouable.
- Test : `database\migration\officine\tests\245b_connexions_visibles_sonde_tests.sql` ; exige un superutilisateur sur une base jetable, **ignoré avec un message** sinon.

### 3.11 `191` : commandes saisonnières (réglages classés « jamais », retour qui perd des réglages)

`database\migration\officine\191_commandes_saisonnieres.sql` crée quatre tables de **réglage** (`parametre_saison`, `saison`, `saison_correction`, `saison_famille_coefficient`) et pose les valeurs de départ (une ligne de réglage, huit saisons dont trois actives). Aucune vente, aucun produit, aucune commande n'est copié : le calcul est fait par l'application.

- **Classement `sync_table` : « jamais » pour les quatre tables.** Ce sont des réglages propres à l'officine (dates annoncées, coefficients de sa clientèle) que le serveur central n'a pas à lire ; ni montante (rien à agréger), ni descendante (le central ne les impose pas), ni bidirectionnelle (pas de mutualisation voulue). Un classement ultérieur (montante, pour que le central les voie) se fait par un nouveau script et la régénération du miroir (`database\migration\cloud\002_tables_miroir.sql`) ; il n'est pas nécessaire aujourd'hui, et ne casse rien de rester « jamais ».
- **Rejeu** : `INSERT … ON CONFLICT DO NOTHING` pour les saisons et la ligne de réglage : une saison activée, déplacée ou une avance modifiée par le titulaire n'est jamais réécrite.
- **Retour arrière** (`retour\191_commandes_saisonnieres_retour.sql`) : supprime les quatre tables et leur classement. **Seuls des réglages sont perdus** (saisons activées, dates annoncées, coefficients par famille, bornes) ; à lancer avec la version de l'API d'avant 191 (celle d'après a besoin des tables).
- Test : `database\migration\officine\tests\191_commandes_saisonnieres_tests.sql` (huit saisons, trois actives, contraintes de dates, de bornes et de coefficients, unicité d'un coefficient par saison et famille, correction d'un événement, rejeu qui n'écrase pas, retour, aller après retour).

### 3.12 `193` : horizon des commandes saisonnières et sujet de notification « Commandes et gardes » (le `192` est attribué à un autre lot)

`database\migration\officine\193_saisons_horizon_sujet_commandes_gardes.sql` fait deux choses, décidées par le titulaire le 2026-11-29 :

- **Horizon** : colonne `parametre_saison.horizon_jours` (entier, 30 par défaut, contrainte `ck_parametre_saison_horizon` : 7 à 90). C'est le nombre de jours de besoin prévu que la quantité suggérée couvre pour un produit en saison ; la consommation de départ (moyenne des 365 derniers jours) est calculée par l'application, aucune donnée de vente n'est copiée.
- **Sujet de notification `commandes_gardes`** : ajouté aux deux contraintes à liste (`destinataire_notification_types_check`, `message_sortant_type_check`, qui gardent `second_serveur` du script 188). **Tout destinataire abonné à « synchronisation » est aussi abonné au nouveau sujet** (une seule fois, au passage de la contrainte : un abonnement retiré ensuite n'est pas reposé au rejeu) : aucune alerte de saison ni rappel de garde n'est perdu à la mise à jour.
- **Retour arrière** (`retour\193_saisons_horizon_sujet_commandes_gardes_retour.sql`) : les messages du sujet repassent sous « synchronisation » (rien n'est supprimé), les abonnements au sujet sont retirés, les contraintes reviennent à la liste d'avant, la colonne `horizon_jours` est supprimée (seul ce réglage est perdu). Rejouable.
- Test : `database\migration\officine\tests\193_saisons_horizon_sujet_commandes_gardes_tests.sql` (horizon de départ et bornes, sujet admis, abonnement automatique et non reposé au rejeu, `second_serveur` conservé, message conservé au retour, aller après retour) ; il se termine par le message « Tests 193 : OK (transaction annulée) ».

### 3.13 `207` : Tracodex Qarib, vitrine publique (trois tables montantes, miroir central, retour qui perd la saisie)

`database\migration\officine\207_vitrine_publique.sql` (2026-12-01, lot V1, « go » du titulaire) crée `vitrine_publication`, `vitrine_horaire` et `vitrine_exception`, les classe **montantes** (note locale des exceptions jamais envoyée) et crée le droit `vitrine.regler` (titulaire). Aucune ligne n'est créée : rien n'est publié. Les deux contraintes de non-chevauchement sont des contraintes d'exclusion sur des intervalles (`int4range`, `daterange`) qui ne demandent **aucune extension**.
- **Miroir central** : `database\migration\cloud\002_tables_miroir.sql` régénéré ; le central se met à jour avec le script central 080 (lots C1 et C2, pas encore écrit).
- **Retour arrière** (`retour\207_vitrine_publique_retour.sql`) : tables, fonctions et classement retirés ; le droit est retiré des rôles et supprimé (gardé, attribué à personne, s'il est cité au journal). PERDUS : fiche, horaires, exceptions et accord. Rejouable.
- Test : `database\migration\officine\tests\207_vitrine_publique_tests.sql` ; il se termine par « Tests 207 : OK (transaction annulée) ».

### 3.14 `080` (central) : Tracodex Qarib, base centrale de la vitrine publique

`database\migration\cloud\080_vitrine_publique.sql` (2026-12-01, lot C1, « go C1 » du titulaire) : passé sur **`pharmacie_cloud_dev`** (seule base centrale locale ; aucune base centrale « test » n'existe : les tests utilisent des bases jetables), après sauvegarde `pg_dump -Fc --enable-row-security` et `002_tables_miroir.sql` repassé (régénéré par `--generer-miroir`, inchangé : déjà à jour après le 207).
- **Contenu** : 8 tables sans droit direct, fonctions de publication, `cloud_vitrine_instantane()` (jsonb `vitrine-v1`), fonctions du poste (`cloud_poste_vitrine_etat`, `_charte`) et des écrans de l'éditeur (`cloud_ecran_vitrine_*`) ; classement « garde » des 3 miroirs ; index `ix_abs_` repassés. Détail dans `database\migration\cloud\README.md`.
- **Retour arrière** (`database\migration\cloud\retour\080_vitrine_publique_retour.sql`) : fonctions et tables du 080 retirées ; les 3 miroirs, leur classement et leurs index restent ; refus sans `-v accord_perte=1` si des données propres au 080 ont été saisies.
- **Test** : `database\migration\cloud\tests\080_vitrine_publique_tests.sql` (transaction annulée, se termine par « Tests 080 : tous réussis »).

### 3.15 `208` (poste) et `081` (central) : nom arabe de la commune 1384

`database\migration\officine\208_referentiel_commune_1384_espace.sql` et `database\migration\cloud\081_referentiel_commune_1384_espace.sql` (2026-12-01, « go commune 1384 » du titulaire) : espace en tête du nom arabe de la commune 1384 (Ain Beida Harriche, wilaya 43) retiré ; écrits pour toute commune à espaces en tête ou en fin (une seule le 2026-12-01). Passés sur **`pharmacie_dev`**, **`pharmacie_test`** et **`pharmacie_cloud_dev`** (sauvegardes `C:\MesAtlassian\sauvegardes-bd\<base>-avant-commune-1384-20261201.dump`). `database\init\officine\03_seed_referentiel.sql` corrigé (installations neuves) ; `01_schema.sql` inchangé (données seulement, en-tête « 001 à 208 »).
- **Retour arrière** : `retour\208_referentiel_commune_1384_espace_retour.sql` et `database\migration\cloud\retour\081_referentiel_commune_1384_espace_retour.sql` remettent l'espace sur la seule commune 1384.
- **Tests** : `database\migration\officine\tests\208_referentiel_commune_1384_espace_tests.sql` et `database\migration\cloud\tests\081_referentiel_commune_1384_espace_tests.sql` (transaction annulée).

## 4. Règles pour écrire un nouveau script

1. **Nom parlant** : `NNN_ce_que_fait_le_script.sql` (le numéro suivant le dernier ; pas de nom du genre `corrections` ou `complement`).
2. **Idempotent et rejouable sur une base plus récente que lui** : rejouable sans erreur et sans effet sur une base à jour (tableau dans [base-de-donnees.md](base-de-donnees.md)), car la restauration d'une sauvegarde et la mise à jour d'une officine rejouent toute la suite 001 à NNN. **Règle des vues** : `CREATE OR REPLACE VIEW` ne peut ni renommer ni supprimer de colonne, et ne doit jamais ajouter de colonne à une vue définie par un script antérieur (créer une autre vue). Si un script plus récent change quand même les colonnes d'une vue (renommage, ajout), l'ancienne définition est protégée par une garde sur le catalogue : un bloc `DO $garde$ BEGIN IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = '<vue>' AND column_name = '<colonne de la version finale>') THEN EXECUTE $vue$ CREATE OR REPLACE VIEW … $vue$; END IF; END $garde$;` (exemples : `007`, `018`, `097`, `098`). Nommer les colonnes une à une (jamais `alias.*`, figé à la création : exemple corrigé `024`). Jamais `DROP VIEW … CASCADE` (il détruirait les objets dépendants). Une fonction redéfinie par un script plus récent (autre signature qui l'appelle, autre langage) n'est pas recréée par l'ancien script quand la version récente existe (exemples : `126` et `129`, gardées sur l'existence de la version à 5 arguments de `sync_enregistrer_lot`). Une contrainte CHECK à liste de valeurs se garde de même (base-de-donnees.md). Contrôles : `ScriptsRejouablesTests` (échoue si un script rejoué sur une base à jour échoue ou change la structure, si une vue utilise `alias.*` ou `DROP VIEW … CASCADE`) et `database/migration/officine/tests/rejeu_complet.ps1` sur une copie.
3. **Exécuté sur `pharmacie_dev` ET `pharmacie_test`**, après une sauvegarde `pg_dump -Fc`, deux fois de suite (le second passage ne change rien). **Rejeu complet de la suite vérifié sur une copie jetable** : `database/migration/officine/tests/rejeu_complet.ps1 -Base pharmacie_jetable_rejeu_<nom>` (copie de la base de développement obtenue par `pg_dump -Fc` puis `pg_restore` ; rejoue 001 à NNN comme la restauration, deux fois, et compare structure, données et comptages avant/après).
4. **`init` mis à jour dans la même modification** : `01_schema.sql` régénéré (`pg_dump --schema-only --no-owner --no-privileges --no-comments` d'une base où tout est rejoué), `03_seed_referentiel.sql` complété si le script ajoute des données de référence, en-têtes « 001 à NNN » à jour. Le test `ScriptsInitTests` échoue sinon, et `InitEquivalentSuiteMigrationsTests` construit deux bases jetables (suite 001 à NNN d'un côté, `01_schema.sql` + `083` de l'autre) et compare colonnes, contraintes, index, fonctions, vues, déclencheurs et séquences ; il est ignoré, avec la raison affichée, quand PostgreSQL n'est pas joignable (comme `ScriptsRejouablesTests` : un test ignoré n'est pas un test réussi). Écart connu en attente de décision : `01_schema.sql` crée l'extension `pgcrypto`, aucun script de migration ne la crée (le test l'ignore côté init).
   `03_seed_referentiel.sql` reprend aussi les **données techniques** que les scripts écrivent sur une base vide, pas seulement le référentiel : lignes de `chaine_integrite` (appel de `integrite_activer` aux colonnes exactes de la version finale, avant toute écriture dans le journal), lignes d'ouverture des journaux chaînés (`journal_vente`, `journal_registre_psychotrope`), compteur des tickets, paramètres à ligne unique. Sans elles, une base neuve refuse toute inscription au registre des psychotropes et toute vente. Le test `Les_donnees_de_l_init_equivalent_a_la_suite_des_migrations` compare les données de toutes les tables des deux bases (hors écarts voulus : compte `titulaire`, prestations de départ, dates, empreintes, `officine_id`).
5. **Ajouté dans `PharmaOfficine.sln` et `PharmaOfficine.slnx`** (dossier `database`).
6. **Test SQL** dans `database\migration\officine\tests\NNN_nom_tests.sql` (transaction annulée), ajouté aussi aux solutions.
7. Si le script touche une table envoyée au serveur central : régénérer `database\migration\cloud\002_tables_miroir.sql` (voir `database\migration\cloud\README.md`).
8. Si le script contient une instruction interdite dans une transaction (`CREATE INDEX CONCURRENTLY`, `VACUUM`…) : le signaler ici et dans `ScriptsMepTests`.
9. Mettre à jour [base-de-donnees.md](base-de-donnees.md) (une ligne dans le tableau) et, pour une règle métier, `regles-metier.md`.
10. **Écriture dans un réglage mutualisable** (script 141 : `parametre_fiscal`, `regle_alerte_psychotrope`, `parametre_tracabilite`, `parametre_serialisation`, `parametre_substitution`, `motif_reglable`, `parametre_formulaire_sms`, `parametre_surveillance`, `parametre_alerte`, `parametre_inventaire`, `remise_automatique`) : la garde `zz_reglage_garde` refuse toute écriture sur une table **imposée par le serveur central** (synchronisation active et officine inscrite, mode `impose`). Un script qui écrit dans l'une de ces tables, ou une mise à jour qui rejoue toute la suite, doit poser le marqueur de session `SET LOCAL pharma.reglage_central = 'on'` (ou lancer `psql` avec `PGOPTIONS="-c pharma.reglage_central=on"`). Tant qu'aucune table n'est imposée (cas actuel : toutes locales, aucun modèle publié), la garde ne bloque rien. **Outils qui posent déjà ce marqueur (lot M4)** : la restauration depuis l'application (`RestaurationPostgres.OptionsScripts`), `scripts/mep/mettre_a_jour_base_officine.ps1` (par `Invoke-OutilPg` de `outils_mep.ps1`), `database/migration/officine/tests/rejeu_complet.ps1`, `scripts/initialiser_base_locale.ps1`, `scripts/paquet/installer.ps1` et `scripts/basculer-pc-secours.ps1` (bascule sur le PC de secours : après `pg_restore`, toute la suite est rejouée avec le superutilisateur sous `SET ROLE pharma_app`, ou `pharma_proprietaire` quand la séparation des rôles est en place sur ce PC, c'est-à-dire que le rôle `pharma_proprietaire` y existe ou que `-SeparerRoles` est donné ; `111b` est alors rétabli juste après le script `111`, comme `mettre_a_jour_base_officine.ps1`) ; le test `MarqueurRejeuReglagesTests` vérifie les fichiers et rejoue toute la suite sur une copie jetable dont les 11 tables sont imposées (échec sans le marqueur, réussite avec). Un nouvel outil qui lance `psql` sur la suite doit faire de même. Preuve manuelle : `rejeu_complet.ps1 -Base pharmacie_jetable_rejeu_… -SansMarqueurReglages` (option de preuve, doit échouer sur une copie dont une table est imposée) puis sans l'option (réussit). Voir [conception-synchronisation.md](conception-synchronisation.md) § 16 bis.
11. **Script de retour arrière (décision du titulaire du 2026-11-23, à partir du script 162)** : chaque nouveau script `NNN_nom.sql` a son inverse `database/migration/officine/retour/NNN_nom_retour.sql`. Ce retour défait exactement ce que le script a fait : objets créés supprimés, colonnes et contraintes remises, données reprises seulement si le script les avait copiées avant de les modifier. Le retour est lui aussi rejouable sans erreur, il a son test SQL (aller, retour, aller : même structure) et il est ajouté aux deux solutions. Un script dont l'effet ne peut pas être défait sans perte (suppression de données) le dit dans son en-tête et copie les données touchées avant de les modifier. Les scripts 001 à 161 restent sans retour : pour eux, la restauration de la sauvegarde (section 1.4) reste la seule voie.
12. **Rangement par application (décision du titulaire du 2026-12-04, « go init mep », « go rangement scripts »)** :
    - **Mise à jour d'une base en service** : `database/migration/<application>/` avec `<application>` = `officine`, `cloud` (serveur central) ou `qarib` (service patient). Chaque dossier garde ses scripts numérotés `NNN_nom.sql`, son sous-dossier `retour/` et son sous-dossier `tests/`. La numérotation est propre à chaque application (officine 001 à 252 ; 113, 119, 244 et 245 non attribués, 245b script d'administrateur ; 213 réservé aux promotions Tracodex Qarib, jamais pris par un autre lot ; central 001 à 138, qarib 001, 003 à 009) ; un numéro réservé pour un lot futur (ex. qarib 002, promotions) n'est jamais pris par un autre lot.
    - **Création d'une base neuve (MEP)** : `database/init/<application>/`. Quand un dossier contient plusieurs fichiers, ils sont **numérotés dans leur ordre d'exécution** : `00_creer_base_<application>.ps1` (le script qui lance tout), puis `01_…`, `02_…`, etc. Les scripts d'administrateur gardent leur numéro d'origine après le préfixe (`04_111b_roles_integrite.sql`). Un fichier qui ne sert pas à la création n'a pas de préfixe (`mettre_a_jour_base_officine.ps1`, `clean.sql`).
    - **Chaque nouveau script** va dans le dossier de son application, avec son retour et son test, et met à jour **dans la même modification** l'init de cette application (officine : `01_schema.sql` et `03_seed_referentiel.sql` ; central : `02_schema_central.sql` par `scripts/dev/generer_init_central.ps1` ; qarib : `01_schema_patient.sql`) et l'en-tête « 001 à NNN ». Un nouveau fichier d'init prend le numéro qui correspond à sa place dans l'ordre d'exécution, et le script `00_…` qui le lance est mis à jour.
    - **Solutions Visual Studio** : les deux solutions (`.slnx` et `.sln`) reprennent la même arborescence (`database/init/{officine,cloud,qarib}`, `database/migration/{officine,cloud,qarib}/{retour,tests}`) ; tout fichier ajouté hors `src/` et `tests/` y est ajouté (test `SolutionFichiersTests` pour les `.md` et `.ps1`).
    - Les outils qui rejouent les migrations ne prennent que les fichiers `NNN_*.sql` (trois chiffres) du dossier de l'application, sans descendre dans `retour/` ni `tests/`. Dans la livraison, les scripts de l'officine restent à plat dans `Api\database\` et l'init dans `Api\database\init\officine\`.

## 5. Renommages du 2026-11-16 (ancien nom, nouveau nom)

Pour qui cherche un ancien nom dans une note, un ticket ou une sauvegarde. Le contenu des scripts n'a pas changé (sauf mention).

| Ancien nom | Nouveau nom |
| --- | --- |
| `migration\010_administration.sql` | `migration\010_identite_pharmacie_seuils_titulaire.sql` |
| `migration\019_mobile.sql` | `migration\019_scan_reception_mobile.sql` |
| `migration\025_affichage.sql` | `migration\025_affichage_clair_sombre.sql` |
| `migration\047_recette_corrections.sql` | `migration\047_numeros_recus_autorisation_code.sql` |
| `migration\048_reprise_corrections.sql` | `migration\048_reprise_classe_prix_achat_lots.sql` |
| `migration\059_corrections_surveillance.sql` | `migration\059_surveillance_fantomes_remises_horaires.sql` |
| `migration\062_vues_parametres_nommes.sql` | `migration\062_vues_alertes_colonnes_nommees.sql` |
| `migration\100_volet_chifa_complements.sql` | `migration\100_volet_chifa_centres_payeurs_exclusion.sql` |
| `migration\136_synchronisation_corrections_revue.sql` | `migration\136_synchronisation_colonnes_figees_descendant.sql` |
| `migration\137_contenance_extension.sql` | `migration\137_contenance_unite_taille_unitaire.sql` |
| `cloud\003_chargement.sql` | `cloud\003_chargement_complet_officine.sql` |
| `cloud\004_reglages.sql` | `cloud\004_reglage_familles_envoyees.sql` |
| `cloud\005_descendant.sql` | `cloud\005_voie_descendante_elements.sql` |
| `cloud\009_corrections_revue.sql` | `cloud\009_central_restaure_quota_chargement.sql` |
| `tests\136_synchronisation_corrections_revue_tests.sql` | `tests\136_synchronisation_colonnes_figees_descendant_tests.sql` |
| `tests\137_contenance_extension_tests.sql` | `tests\137_contenance_unite_taille_unitaire_tests.sql` |
| `cloud\tests\003_chargement_tests.sql` | `cloud\tests\003_chargement_complet_officine_tests.sql` |
| `cloud\tests\004_reglages_tests.sql` | `cloud\tests\004_reglage_familles_envoyees_tests.sql` |
| `cloud\tests\005_descendant_tests.sql` | `cloud\tests\005_voie_descendante_elements_tests.sql` |
| `cloud\tests\009_corrections_revue_tests.sql` | `cloud\tests\009_central_restaure_quota_chargement_tests.sql` |

## 6. Outil de développement : `scripts\initialiser_base_locale.ps1`

Crée ou met à jour les bases **de développement** (`pharmacie_dev`, `pharmacie_test`) : rôle `pharma_app` de démonstration, scripts numérotés **001 à 999** (jamais les « b »), puis données fictives de `database\data`. **Jamais en production** : son mot de passe de démonstration est écrit dans le script, et `-Recreer` supprime des bases. Toute la suite se rejoue depuis 001, y compris sur une base de développement déjà à jour (scripts rejouables, règle 2 du chapitre 4).

## 7. Outil de développement : `scripts\dev\essai_cloud_officine.ps1`

Lance sur le PC de développement une officine d'essai et un serveur central d'essai reliés entre eux (base centrale `pharmacie_cloud_essai` créée par `00_creer_base_centrale.ps1`, copie jetable `pharmacie_essai_officine` de `pharmacie_dev`). **Jamais en production.** `-Demarrer`, `-Etat`, `-Arreter`, `-WhatIf` ; `pharmacie_dev` n'est lue que par `pg_dump`. Guide : [essai-cloud-officine.md](essai-cloud-officine.md).

## En cas d'échec : première aide

| Message | Cause probable |
| --- | --- |
| « L'en-tête de 01_schema.sql ne cite pas 001 à NNN » | L'init n'a pas été régénéré après le dernier script : voir le développeur, rien n'a été fait |
| « La base existe déjà » | Normal : ces scripts ne créent que des bases neuves. Mise à jour : `mettre_a_jour_base_officine.ps1` |
| « Le service … est Running » | Arrêter l'API : `Stop-Service "Tracodex API"` |
| « ARRÊT avant le script 101 » | N° de facture Chifa à examiner avec le titulaire (1.2, point 5) |
| « ne peut pas modifier le nom de la colonne d'une vue » / « ne peut pas supprimer les colonnes d'une vue » | Un script redéfinit une vue dont un script plus récent a changé les colonnes, sans garde : corriger le script (règle des vues, 4). Ne plus utiliser de départ à 101 |
| « à exécuter par un superutilisateur » | `111b` lancé avec un autre compte que `postgres` |
| « SET ROLE pharma_proprietaire n'a pas donné le rôle attendu » | Méthode `SET ROLE` à vérifier (1.2) : ne pas continuer, voir le technicien |

### 3.16 `083` (central) : écrans de l'éditeur de Tracodex Qarib, exclusions et clés publiques

`database\migration\cloud\083_vitrine_ecrans_exclusions_cles.sql` (2026-12-01, lot C3, « go C3 » du titulaire) : deux fonctions de lecture pour les écrans de l'éditeur, `cloud_ecran_vitrine_exclusions` (exclusions avec leur motif) et `cloud_ecran_vitrine_cles` (clés publiques). Passé sur **`pharmacie_cloud_dev`** (seule base centrale locale), rejouable. Aucune table, aucune donnée modifiée. Le numéro 082 est celui du lot C2.
- **Retour arrière** : `database\migration\cloud\retour\083_vitrine_ecrans_exclusions_cles_retour.sql` (retire les deux fonctions).
- **Tests** : `database\migration\cloud\tests\083_vitrine_ecrans_exclusions_cles_tests.sql` (transaction annulée) ; liste blanche de `cloud_ecran_vitrine_exclusions` ajoutée au test `031` (colonnes `motif` et `nom`, éditeur seulement).

`database\migration\officine\209_vitrine_diffusion_locale.sql` (2026-12-01, chantier « Diffusion ») crée `vitrine_diffusion_locale` (dernière diffusion de Tracodex Qarib reçue du central, une ligne, jamais synchronisée) ; `database\migration\cloud\084_vitrine_diffusion.sql` crée au central `vitrine_diffusion` et trois fonctions (adresse officielle, option du QR des tickets coupée par défaut, textes fr et ar).
- **Retours** : `retour\209_vitrine_diffusion_locale_retour.sql` et `database\migration\cloud\retour\084_vitrine_diffusion_retour.sql` (la valeur gardée est perdue, reprise au central à la prochaine lecture).
- **Tests** : `database\migration\officine\tests\209_vitrine_diffusion_locale_tests.sql` (« Tests 209 : OK ») et `database\migration\cloud\tests\084_vitrine_diffusion_tests.sql` (« Tests 084 : tous réussis »), transaction annulée.
- Passés le 2026-12-01 sur `pharmacie_dev`, `pharmacie_test` (209) et `pharmacie_cloud_dev` (084) après sauvegarde dans `C:\MesAtlassian\sauvegardes-bd` ; `init\officine\01_schema.sql` et `init\officine\03_seed_referentiel.sql` mis à jour (001 à 209). Le miroir central `002_tables_miroir.sql` n'est pas concerné (table `jamais`).

`database\migration\officine\210_registre_valideur_sans_image.sql` (2026-12-01, « psychotrope sans image : validation par un autre employé ») ajoute `registre_psychotrope.valideur_id` (facultative, clé étrangère vers `utilisateur`, contrôle `ck_registre_psy_valideur_autre` : jamais égal au vendeur) et l'ajoute aux colonnes exclues de la synchronisation du registre (`sync_table`). Aucune ligne existante modifiée ; la représentation canonique des empreintes du registre n'est pas changée.
- **Retour** : `retour\210_registre_valideur_sans_image_retour.sql` (les valideurs déjà inscrits au registre sont perdus ; ils restent au journal). À lancer avec une API d'avant 210.
- **Tests** : `database\migration\officine\tests\210_registre_valideur_sans_image_tests.sql` (« Tests 210 : OK »), transaction annulée.
- Passés le 2026-12-01 sur `pharmacie_dev` et `pharmacie_test` après sauvegardes `pharmacie_dev-avant210-20261201.dump` et `pharmacie_test-avant210-20261201.dump` dans `C:\MesAtlassian\sauvegardes-bd` ; `init\officine\01_schema.sql` et `init\officine\03_seed_referentiel.sql` mis à jour (001 à 210). **À VÉRIFIER** : le miroir central n'a pas la colonne (exclue de la synchronisation) ; l'ajouter au miroir central si le titulaire veut le valideur au central.

`database\migration\cloud\085_vitrine_mentions.sql` (2026-12-01, chantier « Mentions légales ») crée `vitrine_mentions` (une ligne, **aucune valeur posée**, tout facultatif, aucun droit direct), les fonctions `cloud_ecran_vitrine_mentions` et `cloud_ecran_vitrine_mentions_regler` (éditeur seulement, code de confirmation, contrôles de forme avant le code), deux fonctions internes (`cloud_vitrine_mention_normaliser`, `cloud_vitrine_mention_valide`) et remplace `cloud_vitrine_instantane()` par la version qui ajoute l'objet `mentions`. Prérequis : 080 et 084.
- **Retour** : `database\migration\cloud\retour\085_vitrine_mentions_retour.sql` (remet la fonction du 080 ; les mentions saisies sont perdues).
- **Tests** : `database\migration\cloud\tests\085_vitrine_mentions_tests.sql` (« Tests 085 : tous réussis »), transaction annulée ; les tests 080 sont adaptés (liste fermée des clés avec `mentions`, fonctions internes exclues de la règle SECURITY DEFINER, clés « rc » et « nif » permises dans `mentions`).
- Passé le 2026-12-01 sur `pharmacie_cloud_dev` après sauvegarde `C:\MesAtlassian\sauvegardes-bd\pharmacie_cloud_dev-avant-085-20261201.dump`, deux fois de suite (le second passage ne change rien). Les valeurs **fictives** de développement ont été saisies sur cette seule base par une requête hors dépôt ; jamais en production.

### 3.17 `086` (central) : dernier n° émis, jamais purgé

`database\migration\cloud\086_derniers_numeros_jamais_purges.sql` (2026-12-01, « ok recommandations » du titulaire) : après la purge des copies centrales (10 ans civils (script central 135, 2026-12-13 ; 6 ans avant)), le central pouvait ne plus connaître le plus grand n° émis d'une série, et la règle « plus grand n° du central + 1 » (scripts 072 et 196) aurait pu réémettre un n°. Table **`cloud_numero_emis`** (officine, série, année, dernier n° ; aucune donnée de patient ; jamais purgée, jamais en baisse), mise à jour à chaque réception par déclencheurs d'instruction sur sept tables miroir ; `cloud_derniers_numeros()` et `cloud_dernier_ticket()` rendent le maximum entre la table et les copies présentes. **Aucun script local** (la route `/maximums` et le poste ne changent pas). Prérequis : 071 et 072.
- **Retour** : `database\migration\cloud\retour\086_derniers_numeros_jamais_purges_retour.sql` (remet les définitions du 072 et du 071, retire déclencheurs et table ; refus sans `-v accord_perte=1` si des n° gardés ne sont plus dans les copies).
- **Tests** : `database\migration\cloud\tests\086_derniers_numeros_jamais_purges_tests.sql` (« 086 : tous réussis »), transaction annulée, avec une vraie purge des copies ; tests 027 (table ajoutée aux éléments effacés) et 071 (dernier ticket : le n° 12 reste connu) adaptés ; rejeu complet et rejeu seul de 024, 027, 070, 071, 072 vérifiés par `RejeuScriptsCentrauxTests`.
- Passé le 2026-12-01 sur `pharmacie_cloud_dev` après sauvegarde `C:\MesAtlassian\sauvegardes-bd\pharmacie_cloud_dev-avant-086-20261201.dump`, deux fois de suite (le second passage ne change rien). **Aucune base locale (`pharmacie_dev`, `pharmacie_test`) ni `init` concernés** : pas de script local. Mise en production : passer le 086 par le propriétaire de la base centrale, **avant** de compter sur la règle pour les officines ; les n° déjà purgés avant le 086 ne sont pas retrouvables (À VÉRIFIER sur la base de production).

### 3.18 `211` (poste) et `087` (central) : nom arabe des 69 wilayas

`database\migration\officine\211_wilaya_nom_arabe.sql` et `database\migration\cloud\087_ref_wilaya_nom_arabe.sql` (2026-12-01, « go noms arabes wilayas » du titulaire ; recette du lot M, point 2) : colonne `nom_ar` sur `wilaya` (poste) et `ref_wilaya` (central), posée seulement si vide (jamais écrasée) ; `nom_ar` ajouté en dernier aux colonnes de référence des wilayas (`referentiel_colonnes` du poste, `cloud_referentiel_colonnes_permises` du central) : les empreintes des référentiels restent égales des deux côtés (vérifié sur les trois bases) ; au central, `cloud_vitrine_instantane()` renseigne `nomAr` de chaque wilaya (format vitrine-v1 inchangé : la clé existait, elle valait null).
- **Sources** : algeria-cities (dépôt othmanus/algeria-cities, 2021-04-05) croisé avec Wikidata (ISO 3166-2 DZ-01 à DZ-58) pour 01 à 58 ; nom de la commune chef-lieu du référentiel pour 59 à 69 (**À VÉRIFIER**, la loi 26-06 ne donne aucun nom) ; **tous les noms sont à relire par un arabophone**. Aucune source officielle (Journal officiel en arabe, ministère de l'Intérieur) n'a été lue. Deux noms diffèrent entre les deux sources publiques (44 Aïn Defla, 46 Aïn Témouchent) : la forme de Wikidata, égale à la commune chef-lieu du référentiel, est retenue ; 33 Illizi (إليزي) s'écrit autrement dans la commune du référentiel (إيليزي) : **À VÉRIFIER**.
- **Ordre de mise en production** : le script central 087 AVANT le script local 211 (un central sans 087 refuse la colonne `nom_ar` dans les empreintes des postes : statut « format »).
- **Retours** : `retour\211_wilaya_nom_arabe_retour.sql` et `database\migration\cloud\retour\087_ref_wilaya_nom_arabe_retour.sql` (colonne retirée, fonctions du 183, du 051 et du 085 rétablies ; les noms sont perdus, relisibles dans les scripts).
- **Tests** : `database\migration\officine\tests\211_wilaya_nom_arabe_tests.sql` (« Tests 211 : OK ») et `database\migration\cloud\tests\087_ref_wilaya_nom_arabe_tests.sql` (« Tests 087 : tous réussis »), transaction annulée. Le script central 051 reçoit une garde de rejeu (sa liste de colonnes n'est pas ramenée à 4 colonnes si 087 est passé).
- Passés le 2026-12-01 sur `pharmacie_dev`, `pharmacie_test` (211) et `pharmacie_cloud_dev` (087) après sauvegardes `pharmacie_dev-avant211-20261201.dump`, `pharmacie_test-avant211-20261201.dump` et `pharmacie_cloud_dev-avant087-20261201.dump` dans `C:\MesAtlassian\sauvegardes-bd` ; `init\officine\01_schema.sql` et `init\officine\03_seed_referentiel.sql` mis à jour (001 à 211). Suites vertes : Vitrine 121, Cloud 258 (1 ignoré).

### 3.19 `212` (poste) : réception locale des ordonnances Tracodex Qarib

`database\migration\officine_ordonnances_patients_reception_locale.sql` (2026-12-04, lot L1, « go vague 1 » du titulaire) : réglage local et accord du titulaire (`patient_reglage`), clé publique Qarib de l'officine (`patient_cle` ; la clé privée reste dans un fichier protégé du PC serveur, jamais en base), enveloppes chiffrées reçues (`patient_ordonnance_locale`, effacement 7 jours au plus, hors sauvegardes : l'export `pg_dump` de l'application en exclut les données), journal des ouvertures en ajout seul, file de rattrapage de l'encaissement, six droits `patients.*`. Aucune ligne créée.
- **Retour** : `retour_ordonnances_patients_reception_locale_retour.sql` (les enveloppes non effacées, le journal local, l'accord et la clé publique sont perdus ; le fichier de la clé privée n'est pas touché).
- **Tests** : `database	ests_ordonnances_patients_reception_locale_tests.sql` (« Tests 212 : OK »), transaction annulée (aller, retour, aller).
- Passé le 2026-12-04 sur `pharmacie_dev` et `pharmacie_test` après sauvegardes `pharmacie_dev-avant212-20261204.dump` et `pharmacie_test-avant212-20261204.dump` dans `C:\MesAtlassian\sauvegardes-bd`, deux fois de suite ; `init\officine\01_schema.sql` et `init\officine\03_seed_referentiel.sql` mis à jour (001 à 212). **Miroir central** : `patient_reglage` et `patient_cle` sont montantes ; `database\migration\cloud_tables_miroir.sql` est à régénérer par le lot C4 avant d'écrire une ligne sur un poste relié au central.

### 3.20 `091` et `092` (central) : dossiers « ordonnance et réservation » de Tracodex Qarib

`database\migration\cloud\091_patient_ordonnance_reservation.sql` et `database\migration\cloud\092_patient_complement_retrait.sql` (2026-12-04, lot C4, « go vague 2 » du titulaire ; plan `docs\taches\2026-12-01-application-patient\plan-p1-p2.md`) : le central est **maître** du dossier d'ordonnance (états, choix ordonnés, délais, jugements sans image, réservations virtuelles, codes en HMAC, refus comptés, sanctions, signalements, recours) ; il ne connaît qu'un **pseudonyme** (jamais le téléphone). Détail des tables et des fonctions : `database\migration\cloud\README.md`.
- **Interrupteur** : coupé par défaut ; l'activation exige les 5 cases (R1, R4, R7, avis du juriste loi 18-07, ANPDP), une **charte Qarib exigée** et un code de confirmation. **Aucun texte de charte n'est posé par le script** : l'éditeur publie la version 1 (écran ou `cloud_ecran_patient_charte_publier`) ; sans elle, l'interrupteur refuse (statut `charte`).
- **Clé des codes** : `patient_cle_code` est tirée au sort au premier passage (`gen_random_bytes`), jamais dans le dépôt ; l'init la tire dans `init\03_complements_central.sql` (exclue du dump par `generer_init_central.ps1`).
- **Prérequis** : 090, le miroir `002` régénéré (lot L1 : `patient_cle`, `patient_reglage`), PostgreSQL 18. 092 après 091 et après la cascade des réseaux (067 à 076, non modifiée).
- **Retours** : `database\migration\cloud\retour\092_patient_complement_retrait_retour.sql` puis `091_patient_ordonnance_reservation_retour.sql` (le retour du 091 **efface toutes les données Qarib du central** : à ne faire qu'avec l'accord du titulaire, interrupteur coupé).
- **Tests** : `database\migration\cloud\tests\091_patient_ordonnance_reservation_tests.sql` (« Tests 091 : tous réussis ») et `092_patient_complement_retrait_tests.sql` (« Tests 092 : tous réussis »), transaction annulée (aller, retour, aller). Le test `031` exclut les fonctions `cloud_ecran_patient_*` de son décompte (comptées par le test 091).
- Passés le 2026-12-04 sur `pharmacie_cloud_dev` après la sauvegarde `pharmacie_cloud_dev-avant091-20261204.dump` dans `C:\MesAtlassian\sauvegardes-bd` ; `init\02_schema_central.sql` régénéré (001 à 092).

### 3.21 `093` (central) : relais vers le service patient et fonctions des postes de Tracodex Qarib

`database\migration\cloud\093_patient_relais_postes_complements.sql` (2026-12-05, lot C5, « go vague 3 » du titulaire ; plan `docs\taches\2026-12-01-application-patient\plan-p1-p2.md`) : fonctions manquantes pour le relais de l'API centrale vers le service patient et pour les postes. Aucune donnée existante modifiée ; une colonne et une table ajoutées.

- **Relais** : `cloud_patient_dossier_par_ref`, `cloud_patient_relais_vue` (vue du dossier à la forme du relais, jamais le code), `cloud_patient_annuaire_officines` (commune, wilaya code ET nom, clé publique Qarib), `cloud_patient_compte_supprimer` (compte supprimé dans le service patient, par le patient ou par l'entretien des comptes inactifs de 2 ans), colonne `patient_recours.ref_externe` (dépôt de recours idempotent) avec `cloud_patient_recours_deposer_externe` et `cloud_patient_recours_reference`.
- **Postes** : table `patient_activation_lecture` et `cloud_poste_patient_activation_lire` (lecture du QR d'activation : 30 par 10 minutes et par officine, jamais le jeton), `cloud_poste_patient_complements`, `cloud_poste_patient_proposition`.
- **Prérequis** : 091 et 092, PostgreSQL 18. Idempotent.
- **Retour** : `database\migration\cloud\retour\093_patient_relais_postes_complements_retour.sql`.
- **Tests** : `database\migration\cloud\tests\093_patient_relais_postes_complements_tests.sql` (« Tests 093 : tous réussis »), transaction annulée (aller, retour, aller).
- Présent sur `pharmacie_cloud_dev` (constaté le 2026-12-05) ; `init\02_schema_central.sql` régénéré (001 à 094) ; les partitions journalières de `reseau_consultation_detail` ne sont plus figées dans ce fichier : elles sont créées par `03_complements_central.sql` (aujourd'hui et 7 jours suivants), comme les partitions mensuelles de `lot_recu`.

### 3.22 `094` (central) : coupure de l'interrupteur de Tracodex Qarib avec son motif

`database\migration\cloud\094_patient_coupure_motif.sql` (2026-12-05, décision du titulaire, option C) : fonction `cloud_ecran_patient_couper(jeton, motif, empreinte du code)` pour les écrans de l'éditeur.

- **Motif obligatoire et fermé**, journalisé (journal des accès à distance et journal de sécurité) : `maintenance` (les 5 cases préalables restent cochées : réouverture avec le code seulement, charte toujours exigée) ou `conformite` (les 5 cases sont effacées : tout est à revérifier). Statuts : `ok`, `format` (motif absent ou inconnu, refusé avant le code), `inchange` (déjà coupée, rien à effacer : aucun code consommé), puis ceux du code. Droit : écrans seulement. La fonction `cloud_ecran_patient_regler` du 091 n'est pas modifiée (elle sert à l'ouverture).
- **Prérequis** : 091. Aucune table ni donnée modifiée. Idempotent.
- **Retour** : `database\migration\cloud\retour\094_patient_coupure_motif_retour.sql` (retire la fonction ; l'état de l'interrupteur reste tel quel).
- **Tests** : `database\migration\cloud\tests\094_patient_coupure_motif_tests.sql` (« Tests 094 : tous réussis »), transaction annulée (aller, retour, aller).
- Passé le 2026-12-05 sur `pharmacie_cloud_dev` après la sauvegarde `pharmacie_cloud_dev-avant094-20261205.dump` dans `C:\MesAtlassian\sauvegardes-bd` ; `init\02_schema_central.sql` régénéré (001 à 094).

### 3.23 `095` (central) : retrait par code, réponse neutre et compteur des codes faux verrouillé

`database\migration\cloud\095_patient_retrait_code_neutre_verrou.sql` (2026-12-05, « go corrections audit » du titulaire ; constats Mineurs 3 et 4 de l'audit sécurité A1) : nouvelle version de `cloud_poste_patient_retrait_ouvrir` (même signature et mêmes droits que le 092 : `CREATE OR REPLACE`).

- **Code valide dans une autre officine : `inconnu`**, comme un code faux (le statut `autre_officine` n'est plus rendu) ; l'essai compte comme un code faux ; la distinction est gardée au journal de sécurité seulement (`patient_code_autre_officine`, sans code, sans l'autre officine, sans donnée du patient).
- **Verrou `pg_advisory_xact_lock` par officine** pris avant le comptage des codes faux : des saisies simultanées de plusieurs postes d'une même officine ne dépassent plus `code_faux_max`.
- **Prérequis** : 092. Aucune table ni donnée modifiée. Idempotent (rejouable sans effet).
- **Retour** : `database\migration\cloud\retour\095_patient_retrait_code_neutre_verrou_retour.sql` (remet la fonction du 092, `autre_officine` revient). Ne touche aucune donnée.
- **Tests** : `database\migration\cloud\tests\095_patient_retrait_code_neutre_verrou_tests.sql` (« Tests 095 : tous réussis »), transaction annulée (aller, retour, aller). Le test 092 accepte `autre_officine` ou `inconnu` pour un code d'une autre officine (avant ou depuis le 095).
- Passé le 2026-12-05 sur `pharmacie_cloud_dev` après la sauvegarde `pharmacie_cloud_dev-avant095-20261205.dump` dans `C:\MesAtlassian\sauvegardes-bd`, deux fois de suite ; `init\02_schema_central.sql` régénéré (001 à 095).
- **Client** : le central rend le statut tel quel (`PatientsPoste.cs`) ; le client de l'officine sait déjà traiter `inconnu`. `autre_officine` ne sera plus reçu : le cas reste géré (sans effet) dans `RetraitQarib.cs`, à retirer plus tard.

### 3.25 `096` (central) : ticket de préparation, annulation sans encaissement, réservations non retirées

`database\migration\cloud\096_patient_ticket_non_retiree.sql` (2026-12-05, « go ticket préparation » du titulaire ; compteur validé par « ok compteur non retirées »).
- **Fin du code pour le ticket** : `patient_reservation.code_fin` = les 4 derniers caractères du code de retrait, posés à la création (déclencheur alimenté par `cloud_patient_code_tirer`) et **vidés dès que la réservation n'est plus active** (retirée, annulée, échue). Le code complet n'est toujours gardé qu'en HMAC. Décision à confirmer : 20 bits restent à deviner pour qui lirait la base, sous la limite des codes faux par officine (10 en 15 minutes). `cloud_poste_patient_reservations(certificat, dossier = NULL)` rend les réservations actives de l'officine (un dossier ou toutes, 200 au plus) avec prénom, fin du code, limite, lignes et prix annoncés.
- **Annulation sans encaissement** : `cloud_poste_patient_reservation_annuler(certificat, réservation, employé)` : réservation `annulee` avec le motif `non_retiree`, code invalidé (un retrait ensuite répond « annulée »), dossier annulé (motif `non_retiree`) s'il ne reste aucune réservation active, patient prévenu (message `non_retiree` du relais), journal de sécurité sans donnée du patient. Statuts : `ok`, `format`, `inconnu`, `deja_retiree`, `annulee`, `expiree`.
- **Échéance** : le minuteur f de `cloud_patient_minuteurs` pose le même motif `non_retiree` sur la réservation échue et sur le dossier expiré, et la compte.
- **Compteur séparé des refus** : `patient_non_retiree_compte` (pseudonyme et date seulement, effacée hors période par `cloud_patient_purger`). Annulation par le pharmacien **ou** échéance = « non retirée ». Au 3e sur la période : rappel à l'ordre dans Qarib ; au 5e : sanction `suspension_reservations` (**30 jours par défaut**, le compte reste ouvert) : `cloud_patient_ordonnance_recevoir` répond `reservations_suspendues`. Réglable par l'éditeur (`patient_reglage_editeur` : `non_retiree_seuil_rappel` 3, `non_retiree_seuil_suspension` 5, `non_retiree_periode_jours` 30, `non_retiree_suspension_jours` 30 ; écran `/patients/delais`, 23 valeurs). Relais : message `non_retiree` (suite aucune, rappel ou suspension) vers le service patient, qui garde la suspension sous l'empreinte du numéro (script qarib 004).
- **Remplacées** (même signature, mêmes droits) : `cloud_patient_code_tirer`, `cloud_patient_ordonnance_recevoir`, `cloud_patient_minuteurs`, `cloud_patient_purger`, `cloud_patient_relais_vue` (motif `non_retiree` rendu), `cloud_ecran_patient_delais`, `cloud_ecran_patient_sanctions` (suspension listée) ; `cloud_ecran_patient_etat` est recréée (4 colonnes de plus).
- **Prérequis** : 095. Aucune donnée existante modifiée. Idempotent.
- **Retour** : `database\migration\cloud\retour\096_patient_ticket_non_retiree_retour.sql` (remet les fonctions des 091, 092 et 093, retire colonnes, table et fonctions ; perd les motifs `non_retiree` et le compteur).
- **Tests** : `database\migration\cloud\tests\096_patient_ticket_non_retiree_tests.sql` (« Tests 096 : tous réussis »), transaction annulée (aller, retour, aller).
- Passé le 2026-12-05 sur `pharmacie_cloud_dev` après la sauvegarde `pharmacie_cloud_dev-avant-096-ticket-20261205.dump` dans `C:\MesAtlassian\sauvegardes-bd`, deux fois de suite ; `init\02_schema_central.sql` régénéré (001 à 096).

### 3.26 `004` (qarib) : réservations non retirées au service patient

`database\migration\qarib\004_reservations_non_retirees.sql` (2026-12-05) : table `suspension_reservation` (empreinte du numéro, début, fin ; effacée à sa fin par l'entretien) trois types de messages de plus (`non_retiree`, `rappel_non_retiree`, `reservations_suspendues`) et le motif de vue `non_retiree` (contrainte de `dossier_vue`, sans quoi le service refuserait l'état « annulée : non retirée »). Le central décide et compte (script central 096) ; le service affiche, garde la suspension sous l'empreinte du numéro (effacer son compte ne la lève pas) et refuse les ordonnances pour réservation jusqu'à sa fin (`reservations_suspendues`, 403). Le numéro 002 reste réservé aux promotions.
- **Prérequis** : 001 et 003. **Retour** : `database\migration\qarib\retour\004_reservations_non_retirees_retour.sql`. **Tests** : `database\migration\qarib\tests\004_reservations_non_retirees_tests.sql` (« Tests qarib 004 : tous réussis »), plus les tests du service (`Pharma.Patient.Tests`). Aucun script de poste : le droit `patients.retirer` du 212 et du 214 suffit.
- Passé le 2026-12-05 sur `qarib_patient` après la sauvegarde `qarib_patient-avant-096-ticket-20261205.dump` ; `init\qarib\01_schema_patient.sql` régénéré (001, 003, 004).
- **Officine** : aucun script (numéros 213 et 215 intacts) ; les bases `pharmacie_dev` et `pharmacie_test` ont été sauvegardées par précaution et ne changent pas.

### 3.24 `214` (poste) : droit de retrait Tracodex Qarib donné au vendeur et au stagiaire

`database\migration\officine\214_droit_retrait_vendeur_stagiaire.sql` (2026-12-05, décision du titulaire sur le retrait par code à la caisse) : le droit `patients.retirer` (script 212 : titulaire et pharmacien assistant) est donné **par défaut au vendeur et au stagiaire**, les rôles de départ qui vendent (`caisse.vendre`, script 006). Aucune table, aucune donnée supprimée, aucun autre droit touché ; un rôle créé par le titulaire n'est jamais modifié.
- **Une seule fois** : le libellé du droit sert de marqueur (le libellé du 212 est remplacé par « … (vendeur et stagiaire par défaut) ») ; une réexécution ne rend jamais le droit à un rôle auquel le titulaire l'a retiré.
- **Numéro** : le **213 est réservé** aux promotions Tracodex Qarib et n'est pas pris ; ce script prend le suivant libre.
- **Prérequis** : 212. Idempotent.
- **Retour** : `database\migration\officine\retour\214_droit_retrait_vendeur_stagiaire_retour.sql` (retire le droit au vendeur et au stagiaire, remet le libellé du 212 ; perd un droit donné à la main à ces deux rôles).
- **Tests** : `database\migration\officine\tests\214_droit_retrait_vendeur_stagiaire_tests.sql` (« Tests 214 : OK »), transaction annulée (aller deux fois, droit retiré non rendu, retour deux fois, aller).
- Passé le 2026-12-05 sur `pharmacie_dev` et `pharmacie_test` après sauvegardes `pharmacie_dev-avant214-20261205.dump` et `pharmacie_test-avant214-20261205.dump` dans `C:\MesAtlassian\sauvegardes-bd`, deux fois de suite ; `init\officine\01_schema.sql` (en-tête, aucune structure changée) et `init\officine\03_seed_referentiel.sql` (libellé du droit, droits du vendeur et du stagiaire) mis à jour (001 à 214, sans 213).

### 3.25 `215` (poste) : stock réservé Tracodex Qarib retiré de la vente (2026-12-05)

`database\migration\officine\215_qarib_stock_reserve.sql` (décision du titulaire : « un produit réservé est retiré de la vente jusqu'au retrait ou à l'annulation de la réservation » ; choix A, B, C) : table `patient_stock_reserve` (copie locale, **par produit**, des quantités mises de côté pour une ordonnance : dossier, réservation du central, produit, quantité, date limite, état `active` / `retiree` / `annulee`), fonctions `qarib_quantite_reservee(produit)` et `qarib_stock_libre(produit)` (stock vendable moins la quantité réservée active et non échue), ligne `jamais` dans `sync_table`. Aucune donnée existante modifiée.
- **Utilisation** : recherche de produit (stock affiché = stock libre, « dont N réservé(s) Qarib »), jugement (« J'ai » décidé par le serveur d'après le stock libre), encaissement (refus d'une vente qui rendrait le stock libre négatif ; la vente du retrait consomme sa réservation dans la même transaction), annulation et lecture des réservations (copie tenue à jour).
- **Prérequis** : 212. Idempotent et rejouable.
- **Retour** : `database\migration\officine\retour\215_qarib_stock_reserve_retour.sql` (fonctions, table et ligne de `sync_table` supprimées : tout le stock redevient vendable ; les réservations du central ne sont pas touchées).
- **Tests** : `database\migration\officine\tests\215_qarib_stock_reserve_tests.sql` (« Tests 215 : OK »), transaction annulée (réservation active, échue, retirée ; quantité nulle refusée ; classement « jamais »).
- Passé le 2026-12-05 sur `pharmacie_dev` et `pharmacie_test` après sauvegardes `pharmacie_dev-avant215-20261205_1204.dump` et `pharmacie_test-avant215-20261205_1204.dump` dans `C:\MesAtlassian\sauvegardes-bd`, deux fois de suite ; `init\officine\01_schema.sql` régénéré (pg_dump --schema-only d'une base construite par l'init précédent puis le 215 : 001 à 215, sans 213) et `init\officine\03_seed_referentiel.sql` (ligne de `sync_table`) mis à jour.

### 3.26 `097` (central) : ordre d'effacement de l'officine dont le choix expire (2026-12-05)

`database\migration\cloud\097_patient_effacement_choix_expire.sql` : défaut constaté pendant l'essai réel de bout en bout. `cloud_patient_choix_suivant` (091) marquait le choix courant « sans réponse » avant de noter l'ordre d'effacement : l'officine qui n'avait pas répondu gardait la photo chiffrée (jusqu'à 7 jours) et l'ordonnance « à juger ». Le 097 note l'ordre d'effacement d'abord, et rattrape les choix déjà concernés. Passé deux fois sur `pharmacie_cloud_dev` après `pharmacie_cloud_dev-avant097-20261205.dump` ; retour (remet la définition du 091, garde les ordres notés) et test `tests\097_…` (« tous réussis ») ; init du central régénéré (001 à 097). Vérifié de bout en bout : l'ordonnance close a été effacée au poste en moins de 20 s.
### 3.27 `098` (central) : limites d'envoi réglables par l'éditeur (2026-12-05)

`database\migration\cloud\098_patient_limites_envoi.sql` (« go A B » du titulaire, lot B1) : deux colonnes dans `patient_reglage_editeur` (`ordonnances_actives_max` 3, bornes 1 à 20 ; `ordonnances_jour_max` 10, bornes 1 à 50), nouvelles versions de `cloud_ecran_patient_delais` (clés et bornes ajoutées) et de `cloud_ecran_patient_etat` (recréée : le type de retour change), fonction `cloud_patient_limites()` (rôle `pharma_cloud_api`) lue par le relais.
- **Prérequis** : 096. Idempotent et rejouable (le 096 supprime puis recrée `cloud_ecran_patient_etat` ; le 098, rejoué après lui, la remet).
- **Retour** : `database\migration\cloud\retour\098_patient_limites_envoi_retour.sql` (versions 096 des deux fonctions, colonnes supprimées : le service patient revient aux limites de son fichier de configuration).
- **Tests** : `database\migration\cloud\tests\098_patient_limites_envoi_tests.sql` (« Tests 098 : tous réussis »), transaction annulée.
- Passé le 2026-12-05 sur `pharmacie_cloud_dev` après sauvegarde `pharmacie_cloud_dev-avant098-*.dump` dans `C:\MesAtlassian\sauvegardes-bd`, deux fois de suite, puis retour deux fois et aller de nouveau ; `init\cloud\02_schema_central.sql` régénéré (001 à 098).

### 3.28 `099` (central) : refus d'une ordonnance Tracodex Qarib à la réception (2026-12-05)

`database\migration\cloud\099_patient_refus_reception.sql` (« go C » du titulaire) : table `patient_refus_reception` (dossier, officine, rang, employé, motif de la liste `pas_de_pharmacien`, `fermeture`, `surcharge`, `autre`) et fonction `cloud_poste_patient_decliner` : le choix courant doit être chez cette officine et la photo jamais ouverte (`pris_par` nul), sinon « ouverte » ou « inconnu » ; la demande passe au choix suivant du patient, qui ne voit pas la raison.
- **Prérequis** : 098. Idempotent et rejouable.
- **Retour** : `database\migration\cloud\retour\099_patient_refus_reception_retour.sql` (fonction et table supprimées).
- **Tests** : `database\migration\cloud\tests\099_patient_refus_reception_tests.sql`, transaction annulée.
- Passé le 2026-12-05 sur `pharmacie_cloud_dev` après sauvegarde `pharmacie_cloud_dev-avant099-20261205_1508.dump` dans `C:\MesAtlassian\sauvegardes-bd`, deux fois, puis retour et nouveau passage. Init central régénéré (001 à 099).

### 3.29 `216` (poste) : refus à la réception et seuils d'alerte (2026-12-05)

`database\migration\officine\216_qarib_refus_reception.sql` (« go C » du titulaire) : table `patient_refus_reception_locale` (employé, poste, motif, commentaire obligatoire pour « autre », 3 à 300 caractères), colonnes `parametre_caisse.seuil_refus_qarib_jour` (2, de 0 à 50) et `seuil_refus_qarib_semaine` (5, de 0 à 200), ligne `sync_table` « jamais ».
- **Utilisation** : bouton « Décliner » de la file Qarib, rubrique « Refus à la réception » (suivi par employé et par motif), alerte au titulaire au franchissement des seuils (Administration › Caisse).
- **Prérequis** : 215. Idempotent et rejouable.
- **Retour** : `database\migration\officine\retour\216_qarib_refus_reception_retour.sql` (table, colonnes et ligne de `sync_table` supprimées).
- **Tests** : `database\migration\officine\tests\216_qarib_refus_reception_tests.sql` (« Tests 216 : OK »), transaction annulée.
- Passé le 2026-12-05 sur `pharmacie_dev` et `pharmacie_test` après sauvegardes `pharmacie_dev-avant216-20261205_1510.dump` et `pharmacie_test-avant216-20261205_1510.dump` dans `C:\MesAtlassian\sauvegardes-bd`. Init officine (`01_schema.sql`, `03_seed_referentiel.sql`) à jour, vérifié sur une base neuve.

## Scripts du lot 4 des statistiques Qarib (2026-12-06)
- **Officine 218** `218_qarib_auteurs_annulation.sql` : élargit le CHECK d'auteur du journal statistique (`signalement`, `compte_supprime`) ; aucune donnée modifiée. **Retour** : `retour8_qarib_auteurs_annulation_retour.sql` (signalement devient central, compte supprimé devient patient). **Tests** : `tests8_qarib_auteurs_annulation_tests.sql`. Passé le 2026-12-06 sur `pharmacie_dev` et `pharmacie_test` après sauvegardes `pharmacie_dev-avant-218-20261206.dump` et `pharmacie_test-avant-218-20261206.dump` ; rejeu et retour essayés ; `01_schema.sql` à jour.

## Script de l'historique des achats d'un patient (2026-12-06)
- **Officine 219** `219_droit_historique_patient.sql` : crée le droit `patients.historique` (module Patients, sensible), donné au **titulaire seul** (les autres rôles le reçoivent dans Administration › Utilisateurs et droits) ; créé une seule fois, une réexécution ne donne ni ne retire rien, sauf au titulaire, à qui le droit est rendu s'il ne l'a pas (correction du 2026-12-07 : après un retour arrière qui garde le droit parce que le journal le cite, l'aller suivant ne servait plus personne). Aucune table créée, aucune donnée modifiée.
- **Prérequis** : 218. Idempotent et rejouable. À passer AVANT de déployer l'API et le poste de cette version (sans lui, l'écran est refusé à tous, titulaire compris).
- **Retour** : `database\migration\officine\retour\219_droit_historique_patient_retour.sql` (retire le droit à tous les rôles ; le droit n'est supprimé que si le journal ne le cite pas ; perd les attributions faites à la main).
- **Tests** : `database\migration\officine\tests\219_droit_historique_patient_tests.sql` (« Tests 219 : OK »), transaction annulée.
- Passé le 2026-12-06 sur `pharmacie_dev` et `pharmacie_test`, deux fois de suite (95 droits attribués après chaque passage, contre 94 avant ; titulaire seul servi), après sauvegardes `pharmacie_dev-avant219-20261206_2351.dump` et `pharmacie_test-avant219-20261206_2351.dump` dans `C:/MesAtlassian/sauvegardes-bd` ; tests SQL « Tests 219 : OK » sur les deux bases. Le retour arrière n'a été joué que dans la transaction annulée des tests. Rejeu complet de la suite sur une copie jetable : non fait. Version du 2026-12-07 (titulaire servi même si le droit existe déjà) : rejouée deux fois sur `pharmacie_dev` et `pharmacie_test`, sans changement (95 droits, titulaire seul) ; « Tests 219 : OK » sur une base jetable bâtie par l'init.

## Script des durées de service à la caisse (2026-12-07)
- **Officine 220** `220_durees_vente_attente.sql` : table `vente_duree` (début de la vente, attente cumulée, nombre de mises en attente, dernier motif), jamais synchronisée ; trois colonnes sur `panier_attente` (`attente_secondes`, `attente_depuis`, `mises_en_attente`). Les ventes en attente présentes au passage sont comptées depuis leur mise en attente ; aucune vente déjà encaissée ne reçoit de durée.
- **Prérequis** : 219. Idempotent et rejouable (les valeurs de départ des ventes en attente ne sont posées qu'à la création des colonnes). **À passer AVANT de déployer l'API de cette version** : sans lui, la mise en attente, la reprise et l'encaissement d'une vente reprise sont en erreur ; l'encaissement d'une vente simple passe, mais sa durée est perdue (écriture de `vente_duree` isolée par un point de sauvegarde depuis le 2026-12-07, avertissement « Durée de service non enregistrée » au journal de l'API).
- **Retour** : `database\migration\officine\retour\220_durees_vente_attente_retour.sql` (supprime la table et les trois colonnes : toutes les durées gardées sont perdues ; les ventes en attente restent). À faire avec une API d'avant le 220.
- **Tests** : `database\migration\officine\tests\220_durees_vente_attente_tests.sql` (« Tests 220 : OK »), transaction annulée.
- Passé le 2026-12-07 sur `pharmacie_dev` et `pharmacie_test`, deux fois de suite (second passage sans effet : aucune vente modifiée, 3 et 19 ventes en attente gardées), après sauvegardes `pharmacie_dev-avant220-20261207_0045.dump` et `pharmacie_test-avant220-20261207_0045.dump` dans `C:/MesAtlassian/sauvegardes-bd` ; tests SQL « Tests 220 : OK » sur les deux bases et sur une base neuve. `init\officine\01_schema.sql` régénéré par `pg_dump --schema-only --no-owner --no-privileges` d'une base jetable construite par l'init précédent puis le 220 (112 lignes ajoutées, rien d'autre ne change) ; en-têtes « 001 à 220 » ; `03_seed_referentiel.sql` : ligne `vente_duree` de `sync_table`. Le retour arrière n'a été joué que dans la transaction annulée des tests. Rejeu complet par `rejeu_complet.ps1` : non fait (le rejeu de la suite sur base jetable est couvert par `ScriptsRejouablesTests` et `InitEquivalentSuiteMigrationsTests`, réussis).
- **Central 101** `101_patient_reservations_terminees.sql` : fonction `cloud_poste_patient_reservations_terminees` (réservations annulées ou échues de l'officine, avec l'auteur de la fin ; additif, aucune table). **Retour** : `retourA_patient_reservations_terminees_retour.sql`. **Tests** : `testsA_patient_reservations_terminees_tests.sql`. Essayé sur une base jetable (001 à 101, tests 100 et 101, base supprimée) ; `02_schema_central.sql` régénéré. **NON passé sur `pharmacie_cloud_dev`** : sauvegarde complète par postgres à faire par le titulaire avant.

## Script de la raison du refus Qarib gardée avec la retenue (2026-12-07)
- **Officine 221** `221_qarib_refus_retenu_motif.sql` : trois colonnes sur `patient_ordonnance_locale` (`refus_motif`, `refus_commentaire`, `refus_poste`), écrites avec la retenue d'un refus à la réception, avant l'appel au central ; quatre contraintes (`ck_patient_ordonnance_locale_refus_retenu`, `_refus_motif`, `_refus_commentaire`, `_refus_poste`) ; fonction `patient_ordonnance_locale_refus_retenu()` et déclencheur `trg_patient_ordonnance_locale_refus_retenu` qui vident ces colonnes dès que la retenue est levée ou que l'état change. Aucune donnée existante modifiée ; `patient_refus_reception_locale` n'est pas modifiée (le suivi ne compte que des refus acceptés par le central).
- **Prérequis** : 220. Idempotent et rejouable. **À passer AVANT de déployer l'API de cette version** : sans lui, tout refus à la réception (« Décliner ») est en erreur (colonne absente) ; le reste de Tracodex Qarib fonctionne.
- **Retour** : `database\migration\officine\retour\221_qarib_refus_retenu_motif_retour.sql` (supprime le déclencheur, sa fonction, les contraintes et les trois colonnes ; seule la raison des refus en cours, 10 minutes au plus, est perdue). À faire avec une API d'avant le 221.
- **Tests** : `database\migration\officine\tests\221_qarib_refus_retenu_motif_tests.sql` (« Tests 221 : OK », aller deux fois, retour deux fois, aller), transaction annulée.
- Passé le 2026-12-07 sur `pharmacie_dev` et `pharmacie_test`, deux fois de suite (second passage sans effet ; 3 colonnes, 4 contraintes, 1 déclencheur ; 0 et 14 ordonnances reçues gardées), après sauvegardes `pharmacie_dev-avant221-20261207_1256.dump` et `pharmacie_test-avant221-20261207_1256.dump` dans `C:/MesAtlassian/sauvegardes-bd` ; « Tests 221 : OK » sur `pharmacie_test`. `init\officine\01_schema.sql` : les blocs du 221 (fonction, colonnes, contraintes, commentaires, déclencheur) repris tels quels d'un `pg_dump --schema-only` de `pharmacie_test` et insérés à leur place (61 lignes ajoutées, rien d'autre ne change) ; en-têtes « 001 à 221 » ; `03_seed_referentiel.sql` : en-tête seul (aucune donnée de référence). Non fait : régénération complète de l'init depuis une base jetable, rejeu complet par `rejeu_complet.ps1`, « Tests 221 » sur `pharmacie_dev` et sur une base neuve (l'équivalence init / suite est couverte par `InitEquivalentSuiteMigrationsTests`).

## Script du service matériel, lot 1 (2026-12-07)

- **Central 102** `102_materiel_fournisseurs_catalogue.sql` : tables `materiel_fournisseur`, `materiel_fournisseur_wilaya`, `materiel_fournisseur_note` (ajout seul), `materiel_article`, `materiel_formule`, `materiel_formule_ligne` ; treize fonctions `cloud_ecran_materiel_*` réservées à l'éditeur. Additif : aucune table existante modifiée. Retour `retour/102_materiel_fournisseurs_catalogue_retour.sql` (**supprime les tables : les fournisseurs, le catalogue et les formules saisis sont perdus**) ; tests `tests/102_materiel_fournisseurs_catalogue_tests.sql`.
- Passé le 2026-12-07 sur `pharmacie_cloud_dev`, deux fois de suite (second passage sans effet : 13 fonctions, 0 fournisseur), après sauvegarde `pharmacie_cloud_dev-avant102-20261207.dump` dans `C:\MesAtlassian\sauvegardes-bd` ; tests 102 « tous réussis » sur cette base (transaction annulée). Il n'existe pas de base centrale de test locale.
- Init central régénéré (`scripts/dev/generer_init_central.ps1`) : `database/init/cloud/02_schema_central.sql` couvre 001 à 102. Test 031 : les fonctions `cloud_ecran_materiel_*` sont exclues de son compteur, comme les autres familles ajoutées après lui.

## Script du service matériel, lot 2 (2026-12-07)

- **Central 103** `103_materiel_commandes.sql` (prérequis : 102) : tables `materiel_commande` (devis et commande d'une officine, étapes datées, règlement, installation, annulation), `materiel_commande_ligne` (prix et marge copiés du catalogue), `materiel_commande_piece` (pièces suivies : type, numéro, date, montant, état du reversement) ; fonction interne `cloud_materiel_commande_date_etape` ; treize fonctions `cloud_ecran_matcommande_*` réservées à l'éditeur, code de confirmation à chaque écriture. Additif : aucune table existante modifiée. Retour `retour/103_materiel_commandes_retour.sql` (**supprime les tables : devis, commandes et pièces saisis sont perdus**) ; tests `tests/103_materiel_commandes_tests.sql`. Le retour du 102 suppose le retour du 103 passé avant (le test 102 l'enchaîne).
- Passé le 2026-12-07 sur `pharmacie_cloud_dev`, deux fois de suite (second passage sans effet : 13 fonctions, 0 commande), après sauvegarde `pharmacie_cloud_dev-avant103-20261207.dump` dans `C:\MesAtlassian\sauvegardes-bd` ; tests 103 « tous réussis » sur cette base (transaction annulée).
- Init central régénéré : `database/init/cloud/02_schema_central.sql` couvre 001 à 103. Test 031 : les fonctions `cloud_ecran_matcommande_*` sont exclues de son compteur.

## Script patient `006` : interrupteur de l'éditeur reçu du central (2026-12-08)

`database\migration\qarib\006_interrupteur_envois.sql` (« go fermeture qarib ») : table `reglage_interrupteur` (une ligne : envois ouverts ou non, date de réception), remplie par le relais du central (événement `interrupteur`, lu par `cloud_patient_ouvert()` du script central 091 : aucun script central). Fermé : le service patient refuse les nouveaux comptes et les nouveaux envois (503 `envois_suspendus`) ; suivi, annulation, recours et suppression du compte restent permis. Sans ligne : ouverts, comme avant.
- **Prérequis** : 001. **Retour** : `database\migration\qarib\retour\006_interrupteur_envois_retour.sql`. **Tests** : `database\migration\qarib\tests\006_interrupteur_envois_tests.sql` (« Tests 006 : tous réussis », transaction annulée : aller deux fois, retour deux fois, aller).
- Passé le 2026-12-08 sur `qarib_patient`, deux fois (création de table seulement, aucune donnée touchée) ; `init\qarib\01_schema_patient.sql` régénéré (001, 003, 004, 005, 006).

## Script du service matériel, lot 4 (suite) : droit sur les prix d'achat (2026-12-08)

- **Central 107** `107_materiel_droit_prix_achat.sql` (prérequis : 102 à 106) : colonne `compte_distant.voit_prix_achat` (vraie par défaut) ; fonctions d'origine des scripts 102 à 104 renommées `cloud_materiel_brut_*` (jamais accordées) et remplacées, même nom et même signature, par des fonctions qui masquent prix d'achat, marges et total d'achat sans le droit ; `cloud_ecran_prixachat_voit`, `cloud_ecran_prixachat_lire`, `cloud_ecran_prixachat_regler` ; `cloud_materiel_voit_prix` interne.
- **À savoir** : rejouer un script 102, 103 ou 104 après le 107 remettrait la fonction d'origine sous son nom, sans masquage ; passer d'abord le retour 107.
- Retour : `retour/107_materiel_droit_prix_achat_retour.sql` (noms et droits d'origine rendus ; **réglages perdus**). Les tests 102 à 105 passent maintenant le retour 107 d'abord.
- Tests : `tests/107_materiel_droit_prix_achat_tests.sql` ; tests 030, 031 (fonctions `cloud_ecran_prixachat_*` exclues de son compteur), 039, 102 à 106 rejoués, réussis.
- Passé le 2026-12-08 sur `pharmacie_cloud_dev`, deux fois (7 fonctions renommées, 5 comptes éditeurs sur 5 gardent le droit), après sauvegarde `C:\MesAtlassian\sauvegardes-bd\pharmacie_cloud_dev-avant107-20261208.dump` ; tests 107 « tous réussis » sur cette base.
- Init central régénéré : `database/init/cloud/02_schema_central.sql` couvre 001 à 107.

## Script du service matériel, lot 4 : interventions et compte technicien (2026-12-08)

- **Central 106** `106_materiel_interventions.sql` (prérequis : 105) : rôle `technicien` (contrainte `ck_compte_distant_role` à la place de `compte_distant_role_check` ; `cloud_ecran_compte_creer` et `cloud_ecran_comptes_liste_filtre` redéfinies), tables `materiel_intervention` et `materiel_intervention_suivi` (sécurité par ligne, aucun droit direct), fonctions `cloud_ecran_matinter_*` (13, éditeur) et `cloud_ecran_techinter_*` (3, technicien), `cloud_ecran_technicien` et fonctions internes (`cloud_materiel_intervention_suivre`, `cloud_materiel_parc_libelle`, `cloud_materiel_rapport_refus`, `cloud_materiel_rapport_ecrire`) jamais accordées.
- Retour : `retour/106_materiel_interventions_retour.sql` (tables et fonctions supprimées, **interventions perdues** ; **refusé s'il reste un compte technicien** ; versions 039 et 089 des deux fonctions de comptes remises ; parc 105 intact). Les tests 102 à 105 passent maintenant le retour 106 d'abord.
- Tests : `tests/106_materiel_interventions_tests.sql` (en transaction annulée) ; tests 030, 031 (`cloud_ecran_matinter_techniciens` ajoutée aux exceptions : nom des techniciens, éditeur seulement), 032, 039, 040, 089, 102 à 105 rejoués, réussis.
- Passé le 2026-12-08 sur `pharmacie_cloud_dev`, deux fois de suite (16 fonctions, 0 intervention), après sauvegarde `C:\MesAtlassian\sauvegardes-bd\pharmacie_cloud_dev-avant106-20261208.dump` (avec `--enable-row-security`) ; tests 106 « tous réussis » sur cette base.
- Init central régénéré : couvrait 001 à 106 (puis 107, voir plus haut).

## Script du service matériel, lot 3 : parc installé et garanties (2026-12-08)

- **Central 105** `105_materiel_parc_garanties.sql` (prérequis : 103 et 104) : table `materiel_parc` (officine, emplacement en texte libre, modèle du référentiel, numéro de série unique par modèle sans casse, date de pose, état en service / en panne / retiré avec sa date, article et commande d'origine, deux garanties : due au pharmacien avec son garant, reçue du fournisseur ; fiche de mise en service) ; fonction interne `cloud_materiel_fin_garantie` (jamais accordée) ; sept fonctions `cloud_ecran_matparc_*` pour `pharma_cloud_ecrans` seulement.
- Retour : `retour/105_materiel_parc_garanties_retour.sql` (table et fonctions supprimées, **données du parc perdues** ; scripts 102 à 104 intacts). Les retours 102, 103 et 104 passent maintenant le retour 105 d'abord dans leurs tests.
- Tests : `tests/105_materiel_parc_garanties_tests.sql` (en transaction annulée) ; tests 102, 103, 104 et 031 rejoués, réussis.
- Passé le 2026-12-08 sur `pharmacie_cloud_dev`, deux fois de suite (table présente, 7 fonctions), après sauvegarde `C:\MesAtlassian\sauvegardes-bd\pharmacie_cloud_dev-apres105-20261208.dump` (la sauvegarde prise avant a échoué sur la sécurité par ligne de la table `alerte` : fichier gardé sous le nom `…-avant105-20261208-INCOMPLETE.dump`, inutilisable ; refaite avec `--enable-row-security`, juste après le passage du 105, sans autre écriture entre les deux).
- Init central régénéré : `database/init/cloud/02_schema_central.sql` couvre 001 à 105. Test 031 : les fonctions `cloud_ecran_matparc_*` sont comptées par leur propre test.

## Script du service matériel : référentiel des marques et modèles (2026-12-08)

- **Central 104** `104_materiel_marques_modeles.sql` (prérequis : 102) : tables `materiel_marque` et `materiel_modele` (origine `referentiel` ou `editeur`) ; **liste de départ** de 36 marques et 144 modèles courants pour les neuf types (relevée sur les sites des fabricants et de revendeurs le 2026-12-08 ; ordinateurs par gamme ou série) ; colonne obligatoire `materiel_article.modele_id`, articles déjà présents versés au référentiel ; déclencheur `tg_materiel_article_modele` (toute écriture d'un article est reliée à un modèle du même type, orthographe du référentiel) ; `cloud_ecran_materiel_article_enregistrer` redéfinie avec la même signature (marque et modèle absents ajoutés) ; deux fonctions de lecture `cloud_ecran_matref_marques`, `cloud_ecran_matref_modeles`. Retour `retour/104_materiel_marques_modeles_retour.sql` (**supprime le référentiel et le lien ; les articles gardent marque et modèle en texte ; la fonction du 102 est rendue**) ; tests `tests/104_materiel_marques_modeles_tests.sql`. Les tests 102 et 103 passent le retour du 104 avant le leur.
- Passé le 2026-12-08 sur `pharmacie_cloud_dev`, deux fois de suite (36 marques, 144 modèles, aucun article sans modèle), après sauvegarde `pharmacie_cloud_dev-avant104-20261208.dump` dans `C:\MesAtlassian\sauvegardes-bd` ; tests 104 « tous réussis » (transaction annulée).
- Init central régénéré : `database/init/cloud/02_schema_central.sql` couvre 001 à 104. Test 031 : les fonctions `cloud_ecran_matref_*` sont exclues de son compteur.
- **Contrôle du 2026-12-08** (bases neuves construites depuis `database/init`, puis comparaison du schéma complet et des tables `ref_*`) : `pharmacie_dev` et `pharmacie_test` = init officine (001 à 221) ; `pharmacie_cloud_dev` = init central (001 à 104, droits compris) ; `qarib_patient` = init Qarib (001 à 005, droits compris). Écarts attendus seulement : partitions créées à l'exécution (central), déclencheurs `zz_sync_sortie` posés à l'activation de la synchronisation (officine), écriture des parenthèses dans les contraintes. Droits de l'officine non comparés à l'init (les scripts 111b, 163b, 166b demandent un superutilisateur) ; entre `pharmacie_dev` et `pharmacie_test`, un écart de droits : `pg_promote` accordé à `pharma_app` sur dev seulement (166b), `REVOKE USAGE ON SCHEMA public FROM PUBLIC` sur test seulement.

## Scripts du personnel : paie et avances (262), services ponctuels (263) (2026-12-17)

- **262** `262_personnel.sql` (prérequis : 261) : `parametre_personnel`, `personnel_membre`, `personnel_avance`, `personnel_versement` ; les quatre tables restent dans l'officine (synchronisation « jamais »). Règles : [regles-metier.md](regles-metier.md), « Paie et avances du personnel ».
- **263** `263_service_ponctuel.sql` (prérequis : 262) : catégorie de charge système `services` (`motif_reglable`, liste `charge`) et table `paiement_service` (service dans une liste fermée, « autre » précisé, source tiroir ou trésorerie, annulation avec motif), synchronisation « jamais ». Idempotent.
- **Retours** : `retour\263_service_ponctuel_retour.sql` puis `retour\262_personnel_retour.sql` (les fiches, avances, salaires et paiements de services sont perdus ; les mouvements de caisse et de trésorerie déjà passés restent ; la catégorie `services` redevient réglable si des dépenses l'utilisent, sinon elle est retirée).
- **Tests** : `tests\262_personnel_tests.sql` et `tests\263_service_ponctuel_tests.sql`, transaction annulée.
- Passés le 2026-12-17 sur `pharmacie_test` et `pharmacie_dev` après sauvegardes `<base>_avant_262_20261217_1000.dump` et `<base>_avant_263_20261217_1122.dump` dans `C:\MesAtlassian\sauvegardes-bd`. Init officine mis à jour : `01_schema.sql` et `03_seed_referentiel.sql` couvrent 001 à 263 (tests d'équivalence init / suite des scripts réussis le 2026-12-17).
