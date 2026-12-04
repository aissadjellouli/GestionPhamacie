# Tracodex Officine

Logiciel de gestion d’officine pour les pharmacies algériennes : caisse, stock par lot, alertes de péremption, traçabilité de chaque boîte du grossiste au patient, contrôle de caisse et reprise des données de l’ancien logiciel. Il fonctionne **sans cloud**, sur le réseau local de la pharmacie, et cohabite avec Chifa_Officine pour le tiers payant.

## Structure du dépôt

| Dossier | Contenu |
| --- | --- |
| `src/Pharma.Domain` | Entités, statuts typés et règles métier (FEFO, péremption, crédit, EAN-13, Data Matrix GS1) |
| `src/Pharma.Application` | Cas d’usage par fonctionnalité et ports (interfaces) qu’ils utilisent |
| `src/Pharma.Infrastructure` | Adaptateurs : PostgreSQL (Npgsql, SQL direct), sécurité, impression, Chifa |
| `src/Pharma.Api` | API ASP.NET Core locale, authentification JWT, droits vérifiés en base, tâche des alertes |
| `src/Pharma.Desktop` | Poste client WPF + Blazor (BlazorWebView) |
| `src/Pharma.Cloud.Api` | Serveur central de synchronisation (API mTLS, console d'administration) |
| `src/Pharma.Cloud.Web` | Écrans du serveur central (éditeur et titulaire) |
| `src/Pharma.Shared` | Contrat HTTP (DTO) entre l’API et les postes |
| `tests/Pharma.Domain.Tests` | Tests unitaires du domaine (xUnit) |
| `tests/Pharma.Application.Tests` | Tests des cas d’usage, avec doublures |
| `tests/Pharma.Architecture.Tests` | Sens des dépendances entre couches, scripts SQL et init |
| `tests/Pharma.Cloud.Tests`, `tests/Pharma.Cloud.Web.Tests`, `tests/Pharma.Cloud.Charge` | Tests du serveur central, de ses écrans et essai de charge |
| `database/migration/officine/` | **Migration** d'une base d'officine en service : scripts numérotés `NNN_*.sql` (source de vérité du schéma), rejoués dans l'ordre à chaque nouvelle version ; `retour/` (retours arrière) et `tests/` (tests SQL) ; voir docs/base-de-donnees.md |
| `database/init/{officine,cloud,qarib}/` | **Création à la mise en production** d'une base neuve, fichiers préfixés par leur ordre d'exécution (`00_creer_base_*.ps1`, `01_…`, `02_…`) ; officine : `01_schema.sql`, `03_seed_referentiel.sql`, `clean.sql` (remise à vierge) ; voir docs/mise-en-production.md |
| `database/data/` | Fichiers qui remplissent la base : données fictives (`9xx_*.sql`, développement et tests) et nomenclature nationale (Excel, à importer dans Administration › Nomenclature) |
| `database/migration/cloud/` et `database/migration/qarib/` | Scripts de migration de la base du serveur central (voir son README) et de la base du service patient Qarib (voir son README), chacun avec `retour/` (et `tests/` pour le central) |
| `deploy/demo/` | Démonstration en conteneurs (voir docs/demo-cloud.md) |
| `scripts/` | Initialisation de la base locale, sauvegarde quotidienne |
| `docs/` | Documentation et maquettes |

## Prérequis

- SDK .NET 10
- PostgreSQL 18 installé en local (avec `psql`) ; 17 suffit pour les bases d'officine seules, le serveur central exige 18
- Runtime WebView2 (présent sur Windows 10/11 à jour)
- Visual Studio Community 2026 (18.x) ou plus récent (`PharmaOfficine.slnx` ou `PharmaOfficine.sln`), ou VS Code avec C# Dev Kit (`PharmaOfficine.slnx`). Les deux solutions contiennent les mêmes projets : préciser le fichier dans les commandes `dotnet`.

Procédure détaillée (installation de PostgreSQL, création des bases, lancement depuis Visual Studio, problèmes connus) : [docs/poste-de-developpement.md](docs/poste-de-developpement.md).
Nouveau développeur sur un PC neuf (avec seulement Visual Studio et l'accès au dépôt) : liste complète [docs/nouveau-poste-developpeur.md](docs/nouveau-poste-developpeur.md).

## Démarrage rapide

```powershell
cd C:\MesDev\PharmaOfficine

# 1. Créer les bases locales pharmacie_dev et pharmacie_test avec les données fictives
#    (scripts idempotents : relancer la commande met une base existante à jour)
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
.\scripts\initialiser_base_locale.ps1

# 2. Compiler et tester
dotnet build PharmaOfficine.slnx
dotnet test PharmaOfficine.slnx

# 3. Lancer l'API (http://localhost:5080)
dotnet run --project src\Pharma.Api

# 4. Dans un autre terminal, lancer le poste client
dotnet run --project src\Pharma.Desktop

# Ou dans Visual Studio : profil « API + Poste client » (PharmaOfficine.slnLaunch), puis F5
```

Comptes de démonstration (mot de passe `demo`) : `titulaire`, `assistant`, `vendeur`.

Vérification rapide de l’API : `GET http://localhost:5080/api/healthcheck`.

## Documentation

- [Architecture](docs/architecture.md)
- [Charte graphique du poste](docs/charte-graphique.md) : à respecter pour tout écran, sauf demande explicite
- [Navigation et retour à l’écran précédent](docs/navigation.md)
- [Base de données](docs/base-de-donnees.md)
- [Fonctionnalités et état d’avancement](docs/fonctionnalites.md)
- [Traçabilité des boîtes](docs/tracabilite.md)
- [Chifa et cadre réglementaire](docs/chifa.md)
- [Sécurité et droits](docs/securite-et-droits.md)
- [Notifications au titulaire et sauvegardes](docs/notifications.md)
- [Mise en production et reprise de données](docs/mise-en-production.md)
- [Feuille de route](docs/feuille-de-route.md)
- [Décisions d’architecture](docs/adr/)
- [Maquettes des écrans](docs/maquettes/README.md)

## Données

Aucune donnée réelle de patient dans ce dépôt, ni dans les tickets, ni dans les tests. Les données de démonstration sont fictives.
