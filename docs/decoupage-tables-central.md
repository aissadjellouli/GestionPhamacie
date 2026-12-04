# Découpage par officine des grandes tables du central (cadrage du 2026-11-29)

> Document de cadrage, **aucun code ni aucune base modifiés**. À valider par le titulaire avant tout développement.
> Origine : [reste-a-faire-synthese.md](reste-a-faire-synthese.md) ligne 699 (« Découpage par officine des grandes tables du central ») ;
> décision de principe déjà prise : [conception-synchronisation.md](conception-synchronisation.md) § 12.1, ligne 266 (« **Décision du
> titulaire (2026-11-16) : découpage par officine** (hachage de `officine_id`, par ex. 32 partitions, nombre à fixer par mesure) pour
> les grosses tables miroir ; `lot_recu` reste découpée par mois. À réaliser avant l'arrivée d'un grand nombre d'officines »).

## Résumé pour décision

- **Recommandation** : partitionnement PostgreSQL **par hachage** de `officine_id` (`PARTITION BY HASH`, **32 partitions** au départ),
  appliqué à une **liste fermée de grandes tables** (ventes, lignes, mouvements, journaux, lots, produits, et trois tables techniques
  du central), **pas** aux 109 tables miroir. `lot_recu` garde son découpage par mois.
- **Pourquoi pas par liste** (une partition par officine) : 12 000 officines × une trentaine de tables = plus de 300 000 tables
  PostgreSQL, et une création de tables à chaque activation. Le seul avantage de la liste (effacer une officine en supprimant sa
  partition) ne vaut pas ce coût ; l'effacement reste un `DELETE` limité à une partition.
- **Quand** : **avant la première officine de production**. Sur une base vide ou de développement, la migration prend quelques
  secondes ; plus tard, elle demande un arrêt du central proportionnel au volume.
- **Migration** : une fonction générique, table par table, dans une transaction : copie, contrôle par officine (nombre de lignes et
  empreinte du contenu), échange des noms. L'ancienne table est **gardée** jusqu'à validation ; script de retour symétrique qui recopie
  aussi ce qui a été reçu après le découpage.
- **Un défaut à corriger avant** : le déclencheur d'intégrité « ajout seul » utilise le nom de la table qui le déclenche
  (`TG_TABLE_NAME`) ; sur une table partitionnée, ce nom devient celui de la **partition** (constat 1.4). Corrigé dans le lot D1.
- **Lots** : D0 (mesures et décisions), D1 (préalable : déclencheurs), D2 (fonction de découpage + script central), D3 (générateur du
  miroir), D4 (essais de volume et plans d'exécution), D5 (documentation), D6 (passage sur les bases). **6 questions** en fin de document.

## 1. Constat dans le code et les scripts (2026-11-29)

### 1.1 Tables miroir

| Fichier:ligne | Constat |
|---|---|
| `database/migration/cloud/002_tables_miroir.sql` | **Généré** ; 109 tables miroir (comptées le 2026-11-29). Chaque table : `officine_id uuid NOT NULL`, clé primaire `(officine_id, clé locale)` (ex. `ligne_vente`, lignes 1380-1387), RLS `ENABLE` + `FORCE`, politique `cloisonnement` `officine_id = cloud_officine_courante()` (ligne 1413), `GRANT SELECT, INSERT, UPDATE, DELETE` à `pharma_cloud_api` (ligne 1414), inscription dans `cloud_table_miroir` (ligne 1415). |
| `src/Pharma.Cloud.Api/Schema/GenerateurMiroir.cs:123-169` | Le générateur écrit `CREATE TABLE IF NOT EXISTS` (ligne 149), les colonnes en `ADD COLUMN IF NOT EXISTS` (lignes 154-158), RLS, politique, droits (lignes 159-163). Aucun partitionnement. Test d'alignement `SchemaMiroirTests`. |
| `GenerateurMiroir.cs:80-81` | Toute table envoyée a `officine_id`, jamais dans sa clé **locale** : la clé centrale `(officine_id, …)` contient donc toujours la colonne de partition (condition PostgreSQL pour une clé unique sur une table partitionnée). |
| `database/migration/cloud/001_base_centrale.sql:36-39` | `cloud_officine_courante()` est `STABLE` (lit `app.officine_id`). |
| `001_base_centrale.sql:328`, `020_restauration_officine_archive.sql:108-275`, `026_archive_sans_tables_recalculees.sql:42-207` | `cloud_appliquer_lot` écrit dans les tables miroir par `INSERT … ON CONFLICT (officine_id, clé) DO UPDATE` et, en cas de restauration, `RETURNING old/new` (PostgreSQL 18 exigé, `020:41-47`). Les deux formes sont acceptées sur une table partitionnée tant que la clé contient `officine_id` et que `officine_id` ne change pas. |
| `conception-synchronisation.md:266-268` | Toutes les clés commencent par `officine_id` ; « aucune requête ne croise deux officines » ; répartition future sur plusieurs serveurs prévue par table d'aiguillage. |

### 1.2 Autres tables du central portant `officine_id`

| Table | Fichier:ligne | Nature |
|---|---|---|
| `lot_recu` | `001_base_centrale.sql:126-160` | **Déjà partitionnée par mois** (`PARTITION BY RANGE (recu_le)`, partition par défaut, `cloud_creer_partitions`), RLS forcée, ajout seul. |
| `ligne_remplacee` | `020_restauration_officine_archive.sql:50-94` | Archive des lignes remplacées après restauration ; identité `GENERATED ALWAYS`, clé `(officine_id, id)`, ajout seul. Grossit avec les restaurations. |
| `descendant` | `005_voie_descendante_elements.sql:28-47` | Éléments descendants par officine (clé `(officine_id, nom_table, cle)`). |
| `cloud_ligne_divergente` | `022_integrite_restauration_tables.sql:75-93` | Lignes divergentes après restauration. |
| `cloud_anomalie_integrite`, `journal_securite`, `ordre_central`, `journal_acces_distant`, tables `reseau_*` | scripts 001, 012, 013, 030, 045 à 061 | Volume faible ou accès non limité à une officine (réseau : recherche entre officines) : **hors découpage**. |

### 1.3 Index, déclencheurs et purge existants

| Fichier:ligne | Constat |
|---|---|
| `022_integrite_restauration_tables.sql:164-173` | Index `(officine_id, cle_chaine, rang)` créés par boucle sur `journal_vente` et `journal_registre_psychotrope`. |
| `036_lignes_absentes_ecrans.sql:60-72` | Index partiels `(officine_id, sync_absente_le)` créés par boucle sur **toutes** les tables miroir. |
| `045_reseau_disponibilite.sql:61-62`, `:125-128` | Index et déclencheurs `AFTER` sur `lot` et `produit` (résumé `reseau_disponibilite`). |
| `046_reseau_groupe.sql:133-135` | Déclencheurs sur `reseau_adhesion` et `pharmacie`. |
| `013_ordres_vers_officines.sql:242` | Déclencheur sur `sync_ordre_resultat`. |
| `012_verification_integrite_central.sql:220-230` | Déclencheur `BEFORE UPDATE OR DELETE` « ajout seul » sur `journal_vente`, `journal_registre_psychotrope`, `sceau_integrite`, `cloture_fiscale`, `verification_integrite`. |
| `004_reglage_familles_envoyees.sql:377-421` | `cloud_purger_lots` : `DELETE` par officine des lots trop anciens, puis suppression des partitions **mensuelles** vides de plus de 6 ans (`DETACH` + `DROP`). |
| `src/Pharma.Cloud.Api/ConsoleAdministration.cs:145-151` | `--partitions` : création des partitions mensuelles de `lot_recu`. |
| `ConsoleAdministration.cs:333-354` | `--effacer-officine` : effacement des données d'une officine partie (`DepartOfficine.EffacerAsync`), par `DELETE … WHERE officine_id`. |
| `database/init/cloud/00_creer_base_centrale.ps1:96-101` | Les scripts `database\migration\cloud\NNN_*.sql` sont pris **tous**, dans l'ordre, et la suite doit être **sans trou** : un numéro réservé et non livré bloque la création d'un central neuf. |

### 1.4 Point bloquant constaté : `TG_TABLE_NAME` dans le déclencheur d'intégrité

Sur une table partitionnée, un déclencheur de ligne défini sur la table mère est recopié sur chaque partition et s'exécute **avec le nom
de la partition** dans `TG_TABLE_NAME`. Or la dernière définition de `cloud_integrite_ajout_seul`
(`022_integrite_restauration_tables.sql:245-287` ; précédentes : `012:187-216`, `021:276-305`) s'en sert pour :

- lire `cloud_chaine_reference WHERE journal = TG_TABLE_NAME` (ligne 264) : aucune ligne pour `journal_vente_p07` → les colonnes
  filtrées ne seraient plus reconnues ;
- noter l'anomalie (`cloud_integrite_noter(TG_TABLE_NAME, …)`, lignes 280 et 287) et la ligne divergente (`nom_table`, ligne 273) sous
  le nom de la partition.

Les autres usages (`001:99`, `004:199`, `020:87`, `021:245`, `021:262`, `028:61`, `053:164`) ne servent qu'au **texte** d'un message
d'erreur : sans effet sur la règle. Correction prévue au lot D1 (nom logique de la table passé en argument du déclencheur, ou fonction
`cloud_table_logique(TG_RELID)` qui remonte à la table mère).

## 2. Options comparées

### 2.1 Méthode de découpage

| Critère | **Hachage** sur `officine_id` (recommandé) | **Liste** sur `officine_id` (une partition par officine) | Liste par groupe d'officines (colonne « groupe » ajoutée) |
|---|---|---|---|
| Nombre de tables PostgreSQL | 32 × nombre de tables découpées (≈ 1 100 pour 35 tables) | 12 000 × 30 ≈ **360 000** | Selon le nombre de groupes |
| Création à l'activation d'une officine | Aucune | Une partition par table, à chaque activation | Aucune si le groupe existe |
| Équilibre entre partitions | Bon et automatique (≈ 375 officines par partition à 12 000) | Parfait, mais tables minuscules | À gérer à la main |
| Effacement d'une officine partie | `DELETE` dans **une** partition | `DROP` de ses partitions (instantané) | `DELETE` |
| Augmenter le nombre de partitions plus tard | Partition par partition : une partition « modulo 32 » se remplace par deux « modulo 64 » (seules ses lignes sont réécrites) | Sans objet | Re-répartition à la main |
| Déplacer une officine vers un autre serveur (répartition future) | Copie filtrée par `officine_id` (inchangé) | `DETACH` puis copie | Copie |
| Avis | **Retenu** (décision du 2026-11-16 confirmée) | **Écarté** : coût du catalogue, du planificateur et de l'entretien | Écarté : colonne métier artificielle |

### 2.2 Tables à découper

| Option | Avis |
|---|---|
| Toutes les tables miroir (109) dans le générateur | Règle simple, mais ≈ 3 500 partitions et autant d'index, pour des tables de réglages d'une ligne par officine : coût sans gain. **Écartée.** |
| **Liste fermée des grandes tables (recommandée)** | Tables dont le nombre de lignes croît avec l'activité ou le catalogue. Liste tenue dans une table du central (`cloud_table_decoupee`) et dans le générateur, testée. |

**Liste proposée** (à confirmer par les mesures du lot D0 ; volumes **non mesurés** à ce jour) :

| Famille | Tables |
|---|---|
| Ventes et caisse | `vente`, `ligne_vente`, `journal_vente`, `paiement`, `mouvement_tiroir`, `evenement_caisse`, `annulation_vente`, `retour_client`, `retour_client_ligne`, `facture_client`, `facture_client_ligne`, `credit_mouvement` |
| Stock et produits | `produit`, `lot`, `boite`, `boite_evenement`, `mouvement_stock`, `reception`, `reception_ligne`, `commande_fournisseur`, `ligne_commande`, `catalogue_grossiste`, `ligne_inventaire`, `verification_serialisation` |
| Journaux | `journal_audit`, `journal_registre_psychotrope`, `registre_psychotrope`, `connexion_employe`, `alerte` |
| Trésorerie | `mouvement_tresorerie`, `fournisseur_mouvement` |
| Tables techniques du central | `ligne_remplacee`, `descendant`, `cloud_ligne_divergente` |

### 2.3 Nombre de partitions

| Option | Avis |
|---|---|
| 16 | Partitions plus grosses ; moins de tables. |
| **32 (recommandé, décision du 2026-11-16)** | ≈ 375 officines par partition à 12 000 officines ; ≈ 1 100 tables pour 35 tables découpées. |
| 64 | Utile si une table dépasse quelques centaines de millions de lignes par partition **[À VÉRIFIER par la mesure D0]** ; passage de 32 à 64 possible plus tard, partition par partition. |

### 2.4 `lot_recu`

| Option | Avis |
|---|---|
| **Garder le découpage par mois (recommandé)** | La purge par durée de conservation supprime des mois entiers (`004:409-420`) ; c'est la table la plus volumineuse en octets (lots bruts). |
| Sous-découpage mois × hachage | Possible (`PARTITION BY HASH` dans chaque mois) ; utile seulement si un mois devient trop gros à parcourir. À réévaluer après mesure. |

## 3. Conception retenue

### 3.1 Structure

- Table mère : `CREATE TABLE … PARTITION BY HASH (officine_id)` ; **mêmes colonnes, même clé primaire** `(officine_id, clé locale)`.
- Partitions : `<table>_p00` à `<table>_p31` (`FOR VALUES WITH (MODULUS 32, REMAINDER n)`).
- Fonction `cloud_creer_partitions_officine(p_table text, p_modulo int)` : crée les partitions manquantes, **active la RLS sur chaque
  partition** (sans politique : tout accès direct par un rôle soumis à la RLS ne voit rien), n'accorde **aucun droit** sur les
  partitions (comme les partitions mensuelles de `lot_recu`, `001:151`). Le rôle `pharma_cloud_api` ne passe que par la table mère.
- Catalogue `cloud_table_decoupee (nom_table text PRIMARY KEY, modulo int NOT NULL, decoupee_le timestamptz NOT NULL)` ; le nom est
  contrôlé par la fonction (table miroir inscrite dans `cloud_table_miroir`, ou l'une des trois tables techniques nommées).

### 3.2 Cloisonnement (RLS)

- La politique `cloisonnement` reste **sur la table mère**, avec `ENABLE` + `FORCE` : elle s'applique à toute lecture ou écriture
  passant par la mère, propriétaire compris (comportement actuel, test SQL existant).
- Les partitions ont la RLS activée **sans politique** et aucun droit pour `pharma_cloud_api` : un accès direct à `ligne_vente_p07`
  est refusé (droits) et ne verrait rien (RLS). Test SQL à ajouter.
- **Élagage des partitions** : la condition `officine_id = cloud_officine_courante()` (fonction `STABLE`) doit permettre à PostgreSQL de
  ne lire **qu'une** partition (élagage à l'initialisation de l'exécution). **[À VÉRIFIER au lot D4 par `EXPLAIN (ANALYZE)`]** sur les
  requêtes de `cloud_appliquer_lot`, des écrans du central et de la vérification d'intégrité : attendu « Subplans Removed: 31 ». Si
  l'élagage ne se fait pas avec la politique seule, ajouter `officine_id = $1` explicite dans les requêtes concernées.

### 3.3 Index

- Clé primaire et index existants recréés sur la mère (PostgreSQL les recopie sur chaque partition). Tous commencent déjà par
  `officine_id` (`022:170`, `036:69`, `045:61-62`).
- Les boucles de création d'index des scripts 022 et 036 restent valables sur une table mère partitionnée (`CREATE INDEX IF NOT EXISTS`
  sur la mère, sans `CONCURRENTLY`).
- Noms : les index de l'ancienne table sont **renommés d'abord** (suffixe `_avant_decoupage`) pour libérer les noms (un nom d'index est
  unique dans le schéma).

### 3.4 Déclencheurs

- Recréés sur la mère (recopiés sur les partitions) : « ajout seul » d'intégrité, déclencheurs du réseau (`lot`, `produit`), garde
  « ajout seul » de `ligne_remplacee`.
- **Préalable D1** : `cloud_integrite_ajout_seul` ne doit plus dépendre de `TG_TABLE_NAME` (constat 1.4).

### 3.5 Identité (`ligne_remplacee.id`)

Colonne `GENERATED ALWAYS AS IDENTITY` : permise sur une table partitionnée depuis PostgreSQL 17 (le central exige 18). Copie avec
`OVERRIDING SYSTEM VALUE`, puis séquence recalée au maximum copié + 1. **[À VÉRIFIER à l'essai D4.]**

### 3.6 Purge et effacement

- `lot_recu` : inchangé (`cloud_purger_lots`).
- Officine partie (`--effacer-officine`) : `DELETE … WHERE officine_id = …` touche **une** partition par table ; place récupérée par
  l'entretien automatique (autovacuum). Pas de `DROP` possible (partition partagée par ≈ 375 officines).
- Gardes « ajout seul » : inchangées (`cloud.lot_recu_operation`, `cloud_ligne_remplacee_garde`) ; le contexte d'effacement autorisé
  reste posé par les fonctions existantes.

### 3.7 Générateur du miroir (`002`)

- `GenerateurMiroir` connaît la liste des tables découpées (constante testée, alignée avec `cloud_table_decoupee`) et écrit pour elles
  `CREATE TABLE IF NOT EXISTS … ( … ) PARTITION BY HASH (officine_id);` (base neuve : table créée découpée d'emblée).
- En fin de `002`, un bloc `DO` appelle `cloud_decouper_tables_listees()` **si la fonction existe** (`to_regprocedure`) : une table
  ajoutée à la liste plus tard, ou une base où `002` est rejoué avant le script de découpage, est convertie au passage suivant. Le
  rejeu de `002` reste sans effet sur une table déjà découpée.
- `ALTER TABLE … ADD COLUMN IF NOT EXISTS` sur la mère se propage aux partitions : l'ajout de colonnes par `002` continue de fonctionner.

## 4. Migration sans perte et réversible

### 4.1 Fonction `cloud_decouper_table(p_table text, p_modulo int DEFAULT 32)`

Pour une table, **dans une seule transaction** (tout ou rien) :

1. Refus si la table est déjà découpée, si elle n'a pas `officine_id` en tête de clé primaire, ou si une session de l'API ou des écrans
   est ouverte (contrôle `pg_stat_activity` sur les rôles `pharma_cloud_api` et `pharma_cloud_ecrans`) : **arrêt du central exigé** (Q6).
2. `LOCK TABLE … IN ACCESS EXCLUSIVE MODE`.
3. Ancienne table renommée `<table>_avant_decoupage`, ainsi que ses index et contraintes nommés.
4. Nouvelle table mère sous le nom d'origine : colonnes, valeurs par défaut, contraintes `CHECK`, clé primaire, `PARTITION BY HASH` ;
   partitions ; index (repris de `pg_indexes` de l'ancienne table) ; RLS `ENABLE` + `FORCE` et politique ; droits (repris de
   l'ancienne table) ; déclencheurs (repris de `pg_trigger`, hors déclencheurs internes) ; commentaires.
5. Copie : `ALTER TABLE … NO FORCE ROW LEVEL SECURITY` **dans la transaction** sur l'ancienne et la nouvelle (le propriétaire voit et
   écrit tout), `INSERT INTO nouvelle SELECT * FROM ancienne` (avec `OVERRIDING SYSTEM VALUE` si identité), puis `FORCE` remis.
   Les déclencheurs « ajout seul » ne gênent pas (insertion seulement).
6. **Contrôle par officine** : pour chaque `officine_id`, nombre de lignes et empreinte `md5(string_agg(ligne::text, … ORDER BY clé))`
   identiques entre ancienne et nouvelle ; sinon exception (la transaction annule tout).
7. Journal : `journal_securite` (`table_decoupee`, nom, nombre de lignes, durée) ; ligne dans `cloud_table_decoupee`.

L'ancienne table reste en place, **sans aucun droit** (`REVOKE ALL`), RLS forcée : rien ne s'y écrit plus. Sa suppression est une
**suppression de données** : commande séparée `cloud_supprimer_tables_avant_decoupage(p_confirmer boolean)` (simulation par défaut),
lancée seulement après validation écrite du titulaire.

### 4.2 Retour

- Script `database/migration/cloud/retour/0NN_decoupage_tables_central_retour.sql` : fonction `cloud_recoller_table(p_table)`, symétrique :
  nouvelle table **non** découpée, copie de la table découpée (donc **y compris les lignes reçues après le découpage**), même contrôle
  par officine, échange des noms. On ne revient **jamais** par simple renommage de `<table>_avant_decoupage` (on perdrait les lots
  reçus entre-temps).
- `cloud_table_decoupee` vidée de la table recollée ; générateur : retirer la table de la liste.

### 4.3 Déroulé sur un central

1. Sauvegarde `pg_dump -Fc` de la base centrale (`sauvegardes-bd`, nom `*-avant-0NN-*`).
2. Arrêt de l'API centrale et des écrans (les officines gardent leurs lots en file et renvoient ensuite, `EnvoiLots`).
3. Script de découpage, `002` régénéré rejoué, tests SQL du central (`00_creer_base_centrale.ps1 -AvecTests` sur base neuve, tests du
   script sur la base migrée).
4. Redémarrage ; contrôle : dépôt d'un lot réel, page d'état, vérification d'intégrité d'une officine.
5. Après validation du titulaire : suppression des tables `*_avant_decoupage`.

Durée d'arrêt : quelques secondes attendues sur `pharmacie_cloud_dev` **[À VÉRIFIER]** ; sur une base chargée, proportionnelle au
volume (copie + contrôle) : à mesurer au lot D4 pour décider si une copie par paquets avec bascule courte est nécessaire.

## 5. Découpage en lots

Numéros de scripts centraux : **061 est déjà pris** (constaté le 2026-11-29 : `061_reseau_poste_mes_reseaux.sql`) ; les numéros sont à
réserver au tableau du RAF avant de commencer (la suite doit rester sans trou, § 1.3). Le cadrage
[autorite-racine-hors-ligne.md](autorite-racine-hors-ligne.md) (lot R3) demande aussi un numéro.

| Lot | Contenu | Fichiers | Dépend de | Terminé quand |
|---|---|---|---|---|
| **D0** Mesures et décisions | Volume par table : base d'officine de démonstration (`pharmacie_test`, nombre de lignes par table) et projection à 12 000 officines × N années ; réponses Q1 à Q6. | Aucun (requêtes en lecture) ; résultat noté dans ce document. | — | Liste des tables et modulo validés par le titulaire. |
| **D1** Préalable | `cloud_integrite_ajout_seul` indépendante de `TG_TABLE_NAME` (argument du déclencheur ou `cloud_table_logique(TG_RELID)`), y compris l'insertion dans `cloud_ligne_divergente`. Aucun découpage encore. | Script central `0NN_declencheurs_nom_logique.sql` + `retour/` + `tests/` ; `database/migration/cloud/README.md`. | — | Tests d'intégrité 012, 022, 023, 025 au vert ; rejeu double sans erreur. |
| **D2** Découpage | `cloud_creer_partitions_officine`, `cloud_decouper_table`, `cloud_decouper_tables_listees`, `cloud_supprimer_tables_avant_decoupage`, `cloud_table_decoupee` ; script de retour `cloud_recoller_table`. | `database/migration/cloud/0NN_decoupage_tables_central.sql`, `database/migration/cloud/retour/0NN_…_retour.sql`, `database/migration/cloud/tests/0NN_…_tests.sql`, `database/migration/cloud/README.md` ; en-tête de `database/init/cloud/00_creer_base_centrale.ps1` (« 001 au dernier (0NN à ce jour) »). | D1 | Tests SQL : contenu identique par officine avant/après et après retour ; RLS par la mère (B ne voit pas A) ; accès direct à une partition refusé à `pharma_cloud_api` ; `ON CONFLICT` et `RETURNING old/new` de `cloud_appliquer_lot` sur table découpée ; effacement d'une officine partie. |
| **D3** Générateur | Liste des tables découpées dans `GenerateurMiroir` ; `PARTITION BY HASH` pour elles ; bloc final d'appel à `cloud_decouper_tables_listees` ; `002` régénéré. | `src/Pharma.Cloud.Api/Schema/GenerateurMiroir.cs`, `database/migration/cloud/002_tables_miroir.sql` (régénéré), `tests/Pharma.Cloud.Tests/SchemaMiroirTests.cs` (+ test : liste du générateur = liste du script). | D2 (noms des fonctions) | Base neuve : tables listées créées découpées ; base existante : converties au rejeu ; `SchemaMiroirTests` au vert. |
| **D4** Essais de volume | Base jetable chargée (outil `tests/Pharma.Cloud.Charge` : 1 000 puis 5 000 officines) ; plans d'exécution (élagage) ; durée de la migration ; débit de dépôt avant/après (référence : conception § 12.4, 304 à 342 lots/s). | Aucun fichier du dépôt (base jetable, supprimée après). | D2, D3 | Élagage constaté sur les requêtes principales ; débit non dégradé au-delà d'un seuil à fixer (Q5) ; durée de migration notée. |
| **D5** Documentation | Conception § 12.1, base centrale, mise en production (procédure § 4.3), règles métier, fonctionnalités, RAF. | `docs/conception-synchronisation.md`, `database/migration/cloud/README.md`, `docs/mise-en-production.md`, `docs/manuel-mep.md`, `docs/regles-metier.md`, `docs/fonctionnalites.md`, `docs/reste-a-faire-synthese.md`. | D2, D3 | Procédure suivable sans lire le code. |
| **D6** Passage sur les bases | `pharmacie_cloud_dev` (sauvegarde avant), puis central réel avant la première officine. | Aucun. | D4, D5 ; validation du titulaire | Tables listées découpées ; tests au vert ; suppression des `*_avant_decoupage` sur validation. |

**Parallélisme** : D0 et D1 en parallèle ; D2 après D1 ; D3 peut commencer en même temps que D2 dès que les noms de fonctions sont fixés ;
D4 après D2 et D3 ; D5 en parallèle de D4.

## 6. Risques

| Risque | Parade |
|---|---|
| Élagage absent avec la seule politique RLS : chaque requête lit 32 partitions | Mesure D4 ; filtre `officine_id` explicite dans les requêtes chaudes si besoin. |
| Déclencheur oublié ou mal recopié (ajout seul, réseau) | Recopie automatique depuis `pg_trigger` + test qui compare la liste des déclencheurs avant/après. |
| `TG_TABLE_NAME` utilisé pour une règle dans un futur script | Règle ajoutée au README du central ; test SQL qui provoque une anomalie d'intégrité sur une table découpée. |
| Durée d'arrêt du central si la migration est faite tard | La faire **avant** la première officine de production (Q2). |
| Taille doublée pendant la conservation des `*_avant_decoupage` | Suppression rapide après validation ; contrôle de la place disque avant (`pg_total_relation_size`). |
| Requêtes d'administration sans filtre d'officine : planification sur toutes les partitions | Ces fonctions bouclent déjà par officine (`cloud_purger_lots`, `cloud_effacer_famille`) ; à surveiller au lot D4. |
| Modulo trop petit à long terme | Passage partition par partition de 32 à 64 sans arrêt global (§ 2.1). |
| Numéro de script réservé puis abandonné | Bloque `00_creer_base_centrale.ps1` (suite sans trou) : réserver juste avant de commencer. |

## 7. Questions au titulaire

| N° | Question | Proposition |
|---|---|---|
| Q1 | Valider le **hachage** sur `officine_id` (et non la liste par officine) ? | Oui (décision du 2026-11-16 confirmée). |
| Q2 | Faire le découpage **avant la première officine de production** (base vide ou de développement) ? | Oui. |
| Q3 | Valider la **liste des tables** du § 2.2 (à ajuster après la mesure D0) ? | Oui, sous réserve de D0. |
| Q4 | Nombre de partitions : **32** au départ ? | 32. |
| Q5 | Activité de référence pour la projection : nombre moyen de ventes par jour et par officine, durée de conservation au central (6 ans minimum aujourd'hui pour les lots bruts) ; baisse de débit acceptable après découpage ? | À fournir. |
| Q6 | Arrêt du central accepté pendant la migration (les officines gardent leurs lots en file) ? Délai maximum acceptable ? | Arrêt court, hors heures d'ouverture. |

## Décision du titulaire (2026-11-29)

« Découpage ok » : recommandations validées (hachage sur `officine_id`, 32 parties au départ, liste fermée des grandes tables, migration par table avec contrôle et ancienne table gardée sans droit, à faire avant la première officine en production). Les valeurs de Q5 (activité de référence, conservation, débit) et la durée d'arrêt acceptable (Q6) seront mesurées au lot D0 et soumises avant D2.
