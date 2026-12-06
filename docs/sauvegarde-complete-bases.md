# Sauvegarde complète des bases (avant tout script)

Règle : **avant de passer un script sur une base (développement, essai ou production), faire une sauvegarde complète de cette base**, la vérifier, puis seulement passer le script. Une sauvegarde se garde hors du dépôt, dans `C:\MesAtlassian\sauvegardes-bd` (poste de développement) ou dans le dossier de sauvegarde du serveur (production).

## 1. Pourquoi le compte `postgres` pour le central

Les tables du serveur central sont sous **sécurité par ligne** (RLS). Une sauvegarde faite avec le compte de l'application (`pharma_app`, outil `psql-proprio.ps1 -Dump`) peut donc être **incomplète** : elle ne contient que les lignes que ce compte a le droit de voir. Le compte `postgres` (superutilisateur) n'est pas soumis à la sécurité par ligne : sa sauvegarde est complète.

| Base | Rôle | Compte de sauvegarde |
|---|---|---|
| `pharmacie_dev`, `pharmacie_test` (et la base d'une officine en production) | officine | `pharma_app` suffit (pas de sécurité par ligne) ; `postgres` aussi possible |
| `pharmacie_cloud_dev` (et la base centrale en production) | serveur central | **`postgres` obligatoire** |
| `qarib_patient` | service patient Tracodex Qarib | `postgres` recommandé |

Les rôles et les droits (comptes, mots de passe chiffrés) ne sont **pas** dans la sauvegarde d'une base : ils se sauvegardent à part (§ 4).

## 2. Avec pgAdmin (recommandé pour le titulaire)

1. Serveur « PostgreSQL 18 », connecté avec **postgres**.
2. Clic droit sur la base (ex. `pharmacie_cloud_dev`) → **Sauvegarder…** (Backup…).
3. Onglet *Général* :
   - **Nom du fichier** : `C:\MesAtlassian\sauvegardes-bd\<base>-avant-<script>-<AAAAMMJJ>.dump`
     (ex. `pharmacie_cloud_dev-avant-100-20261206.dump`) ;
   - **Format** : *Personnalisé* (Custom) ;
   - **Rôle** : `postgres` ;
   - Encodage : UTF8.
4. Onglet *Options de données* : cocher **Pre-data**, **Data**, **Post-data** (tout) ; ne PAS cocher « Only data » ni « Only schema ».
5. Onglet *Objets* : laisser **tout** coché.
6. **Sauvegarder**, attendre « Process completed » (fenêtre des processus), puis vérifier (§ 5).

## 3. En ligne de commande (PowerShell)

Le mot de passe de `postgres` n'est jamais écrit dans un fichier ni dans le dépôt : `pg_dump` le demande à l'écran.

```powershell
$bin  = 'C:\Program Files\PostgreSQL\18\bin'
$base = 'pharmacie_cloud_dev'                       # base à sauvegarder
$date = Get-Date -Format 'yyyyMMdd-HHmm'
$fic  = "C:\MesAtlassian\sauvegardes-bd\$base-avant-100-$date.dump"
& "$bin\pg_dump.exe" -h localhost -p 5432 -U postgres -d $base -Fc -Z 6 -W -f $fic
& "$bin\pg_restore.exe" --list $fic | Select-Object -First 5   # le fichier se lit : sauvegarde exploitable
```

- `-Fc` : format personnalisé (restauration sélective possible, compressé).
- Toutes les bases d'un coup : répéter pour `pharmacie_dev`, `pharmacie_test`, `pharmacie_cloud_dev`, `qarib_patient`.
- Pour une base d'officine, le compte de l'application suffit :
  `C:\MesAtlassian\demo-tracodex\outils\psql-proprio.ps1 -Base pharmacie_dev -Dump C:\MesAtlassian\sauvegardes-bd\pharmacie_dev-avant-217-<date>.dump`

## 4. Rôles et droits du serveur (une fois, et après tout changement de compte)

```powershell
& "$bin\pg_dumpall.exe" -h localhost -U postgres --globals-only -f "C:\MesAtlassian\sauvegardes-bd\roles-$date.sql"
```

Ce fichier contient les comptes et leurs mots de passe **chiffrés** : il se garde comme un secret (jamais dans le dépôt, jamais envoyé).

## 5. Vérifier la sauvegarde (SQL)

À lancer sur la base, **avant** la sauvegarde, puis sur une **base jetable** restaurée depuis la sauvegarde : les chiffres doivent être identiques.

```sql
-- 1. Nombre de lignes de chaque table (compte postgres : sans filtre de sécurité par ligne)
SELECT n.nspname AS schema, c.relname AS table_, c.relrowsecurity AS securite_par_ligne,
       (xpath('/row/n/text()', query_to_xml(format('SELECT count(*) AS n FROM %I.%I', n.nspname, c.relname), false, true, '')))[1]::text::bigint AS lignes
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE c.relkind IN ('r', 'p') AND n.nspname NOT IN ('pg_catalog', 'information_schema')
ORDER BY 1, 2;

-- 2. Taille de la base
SELECT pg_size_pretty(pg_database_size(current_database())) AS taille;

-- 3. Dernier script passé (officine : table de suivi des scripts ; à adapter si le nom diffère)
SELECT * FROM information_schema.tables WHERE table_name ILIKE '%script%' OR table_name ILIKE '%migration%';
```

Restauration d'essai sur une base jetable (jamais par-dessus une base existante, jamais sur les données de démo sans accord du titulaire) :

```powershell
& "$bin\createdb.exe"   -h localhost -U postgres verif_sauvegarde_jetable
& "$bin\pg_restore.exe" -h localhost -U postgres -d verif_sauvegarde_jetable --no-owner $fic
# … comparer les requêtes du § 5, puis :
& "$bin\dropdb.exe"     -h localhost -U postgres verif_sauvegarde_jetable
```

## 6. Restaurer en cas de problème

1. Arrêter les services qui utilisent la base (API, central, service patient).
2. Restaurer dans une **nouvelle** base (`<base>_restauree`), vérifier (§ 5), puis seulement renommer :
   `ALTER DATABASE <base> RENAME TO <base>_abimee; ALTER DATABASE <base>_restauree RENAME TO <base>;`
3. Ne jamais supprimer l'ancienne base sans accord explicite du titulaire.
4. Le script de retour arrière (`database/migration/<application>/retour/`) reste la première voie pour défaire un script ; la restauration est le dernier recours.
