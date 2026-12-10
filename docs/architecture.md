# Architecture

Tout tourne dans la pharmacie : un PC serveur héberge PostgreSQL et l’API ; les postes (caisse, back-office) passent toujours par l’API, jamais directement par la base.

Vue de bout en bout avec le serveur central (synchronisation, écrans) et diagrammes de séquence : [diagrammes-sequence.md](diagrammes-sequence.md).

## Vue d'ensemble et flux (2026-12-10)

Toutes les parties de la solution et les flux qui les relient. Les numéros renvoient au tableau qui suit. Le sens de la flèche est celui de l'**ouverture de la connexion** : le central va chercher (relève) ce que le service patient a reçu ; rien n'est poussé vers le central depuis l'extérieur.

```mermaid
flowchart LR
    subgraph OFF["Officine équipée (réseau privé)"]
        PO["Postes caisse / back-office<br/>Pharma.Desktop"]
        TEL["Téléphones<br/>scanner mobile"]
        API["PC serveur<br/>Pharma.Api 5443<br/>+ PostgreSQL officine"]
        SEC["2e serveur / PC de secours"]
    end

    subgraph CEN["Serveur central (hébergement À CONFIRMER)"]
        CAPI["Pharma.Cloud.Api 5090<br/>synchronisation, relève, publication"]
        CWEB["Pharma.Cloud.Web 5094<br/>écrans éditeur / titulaire"]
        CPG[("PostgreSQL central")]
        CLES["Dossier des clés<br/>(hors dépôt)"]
    end

    subgraph PUB["Machine publique (séparée du central)"]
        PROXY["Serveur d'accès<br/>Caddy 443 (TLS)"]
        VIT["Pharma.Vitrine<br/>public 5096 · ingestion 5097"]
        PAT["Pharma.Patient<br/>public 5098 · relais 5099"]
        QPG[("PostgreSQL qarib_patient")]
    end

    PATIENT["Patient<br/>application Tracodex Qarib (PWA)"]
    PHARMA["Pharmacien demandeur<br/>page demande.html"]
    EDIT["Éditeur / titulaire<br/>navigateur"]
    SMTP["Serveur de courriel<br/>(réglage d'envoi)"]
    CHIFA["Chifa_Officine (CNAS)"]

    PO -->|1| API
    TEL -->|1| API
    API -.->|2| SEC
    API -->|3| CAPI
    API -->|4| CHIFA
    CAPI --> CPG
    CWEB -->|5| CPG
    CWEB --- CLES
    EDIT -->|6| CWEB
    CWEB -->|7| SMTP
    CAPI -->|8| VIT
    CAPI -->|9| PAT
    PATIENT -->|10| PROXY
    PHARMA -->|10| PROXY
    PROXY -->|11| VIT
    PROXY -->|11| PAT
    PAT --> QPG
    SMTP -.->|lien et code| PHARMA
```

| N° | De → vers | Voie | Ce qui passe |
|---|---|---|---|
| 1 | Postes, téléphones → API de l'officine | HTTPS 5443, réseau privé, jeton de session | toutes les opérations (vente, stock, Chifa…) ; les postes ne touchent jamais la base |
| 2 | PC serveur → 2e serveur / PC de secours | réplication PostgreSQL, réseau privé | copie de la base (bascule : [mise-en-production.md](mise-en-production.md), parcours C et D) |
| 3 | API de l'officine → API centrale | HTTPS sortant, certificat de l'officine | synchronisation montante (lots) et descendante (réglages mutualisés), relève des ordonnances Qarib de l'officine |
| 4 | API de l'officine → Chifa_Officine | fichiers locaux | lecture des factures exportées |
| 5 | Écrans du central → base centrale | SQL, fonctions `cloud_ecran_*` seulement (aucun droit direct) | lectures et changements de l'éditeur ou du titulaire, code de confirmation exigé pour écrire |
| 6 | Éditeur, titulaire → écrans du central | HTTPS 5094, session, code de confirmation | administration (officines, version légère, demandes d'adhésion…), « Mes officines » |
| 7 | Écrans du central → serveur de courriel | SMTP (réglage d'envoi chiffré) | identifiants, courriels de changement de la version légère, lien de demande puis code et empreinte de clé |
| 8 | API centrale → vitrine (ingestion) | HTTPS 5097 privé, certificat client épinglé, envois signés | publication des officines, des stocks et des réglages de Tracodex Qarib |
| 9 | API centrale → service patient (relais) | HTTPS 5099 privé, certificat client épinglé, contrat signé `qarib-relais-v1` | **relève** (le central tire) : ordonnances chiffrées, annulations, réponses aux propositions, recours, comptes supprimés, demandes d'adhésion (photo d'agrément chiffrée), liens bloqués ; **descente** : officines, état des dossiers, refus, suspensions, effacements, liens de demande créés ou annulés |
| 10 | Patient, pharmacien demandeur → serveur d'accès | HTTPS 443 public | application patient, page `demande.html` ; jeton du lien dans le fragment (jamais envoyé au serveur en adresse) |
| 11 | Serveur d'accès → vitrine, service patient | HTTP local (5096, 5098) | `/api/patient/*` vers le service patient (en-tête `X-Depot` transmis, retiré du journal) ; le reste vers la vitrine (GET seulement) ; ports 5097 et 5099 jamais routés |

Chiffrement de bout en bout (le service patient et la base centrale ne voient jamais les images en clair) : les **ordonnances** sont chiffrées dans le téléphone du patient pour la clé de l'officine (domaine `qarib-ordonnance-v1`) et ouvertes par l'API de l'officine ; la **photo de l'agrément** est chiffrée dans le navigateur du pharmacien pour la clé de l'éditeur (domaine `tracodex-agrement-v1`) et ouverte par les écrans du central, sur code, en mémoire. Détail des séquences : [diagrammes-sequence.md](diagrammes-sequence.md).

## Déploiement

Où tourne chaque composant (détail, ports et dossiers : [diagrammes-sequence.md § 1 bis](diagrammes-sequence.md#1-bis-déploiement--où-tourne-chaque-composant)
et [mise-en-production.md](mise-en-production.md)) :

```mermaid
flowchart LR
    subgraph OFF["Officine (réseau privé)"]
        P["Postes<br/>Pharma.Desktop"] -->|HTTPS 5443| S["PC serveur<br/>service Tracodex API<br/>+ PostgreSQL 18 (localhost)"]
        T["Téléphones<br/>scanner mobile"] -->|HTTPS 5443| S
        S -. réplication .-> R["2e serveur / PC de secours<br/>(facultatifs, API arrêtée)"]
    end
    S -->|HTTPS sortant| C["Serveur central<br/>Pharma.Cloud.Api 5090<br/>Pharma.Cloud.Web 5094<br/>PostgreSQL central<br/>[hébergement À CONFIRMER]"]
```

```mermaid
flowchart TB
    subgraph Postes["Postes de la pharmacie"]
        C["Poste caisse<br/>WPF + Blazor"]
        B["Poste back-office<br/>WPF + Blazor"]
    end
    subgraph Serveur["PC serveur de l'officine"]
        API["Pharma.Api<br/>ASP.NET Core, service Windows"]
        APP["Application<br/>cas d'usage"]
        DOM["Domain<br/>règles métier"]
        INF["Infrastructure<br/>Npgsql (SQL direct)"]
        PG[("PostgreSQL")]
    end
    CHIFA["Chifa_Officine<br/>(CNAS)"]
    MAT["Scanner, imprimantes<br/>ticket et étiquettes"]

    C -->|HTTP local + JWT| API
    B -->|HTTP local + JWT| API
    API --> APP --> DOM
    APP --> INF --> PG
    INF -->|lit les factures exportées| CHIFA
    C --- MAT
```

## Couches

Clean Architecture : les dépendances pointent vers le domaine, jamais l’inverse (voir l’[ADR 0004](adr/0004-clean-architecture.md)).

| Projet | Rôle | Dépend de |
| --- | --- | --- |
| Pharma.Domain | Entités, statuts typés, règles métier pures (FEFO, péremption, crédit, EAN-13, Data Matrix) | — |
| Pharma.Application | Cas d’usage par fonctionnalité, ports (interfaces) qu’ils utilisent, modèles de résultat | Domain |
| Pharma.Infrastructure | Adaptateurs des ports : PostgreSQL (lecture et écriture en SQL direct, Npgsql), sécurité, horloge, impression, Chifa | Application |
| Pharma.Api | Hôte : points d’accès HTTP, conversion vers les DTO, JWT, contrôle des droits, tâche des alertes | Application, Infrastructure, Shared |
| Pharma.Shared | Contrat HTTP (DTO) entre l’API et les postes | — |
| Pharma.Desktop | Interface des postes (Blazor dans une fenêtre WPF) | Shared |

### Organisation par fonctionnalité

```
Pharma.Application/
  Catalogue/     RechercherProduits, ObtenirLotFefo, ICatalogueLecture, ILotsLecture
  Alertes/       ListerAlertesOuvertes, GenererAlertes, IAlertesLecture, IMoteurAlertes
  Tracabilite/   ConsulterParcoursBoite, ITracabiliteLecture
  Securite/      SeConnecter, IPermissionService, IComptesLecture, IVerificateurMotDePasse, IGenerateurJeton
  Chifa/ Reprise/ Commun/   connecteurs et horloge
Pharma.Infrastructure/
  Lecture/       requêtes SQL qui alimentent les ports de lecture
  Alertes/ Securite/ Systeme/ Impression/ Chifa/
Pharma.Api/
  Endpoints/     un fichier par fonctionnalité + ConversionsDto
  Securite/ Taches/
```

Un cas d’usage est une classe injectée avec une méthode `ExecuterAsync`, sans bibliothèque de médiation. Il travaille avec les entités du domaine et renvoie ses propres modèles ; l’API les convertit en DTO de `Pharma.Shared`.

### Tests

| Projet | Vérifie |
| --- | --- |
| `Pharma.Domain.Tests` | Règles métier du domaine |
| `Pharma.Application.Tests` | Cas d’usage, avec des doublures des ports |
| `Pharma.Architecture.Tests` | Sens des dépendances entre couches, scripts SQL et init |

## Principes

- **Hors ligne** : aucune dépendance au cloud. Internet n’est utile qu’à Chifa_Officine et à l’envoi des e-mails au titulaire par le serveur SMTP de la pharmacie ; les SMS passent par un modem GSM (voir [notifications.md](notifications.md)).
- **Règles dans le domaine, base en filet** : les règles métier sont écrites et testées dans `Pharma.Domain` et appliquées par les cas d’usage (ex. le lot FEFO est choisi par `Lot.Fefo`). Les règles critiques (lot périmé ou bloqué, registre des psychotropes, journal non modifiable) restent aussi garanties par la base (déclencheurs), en dernier recours.
- **Droits côté serveur** : chaque point d’accès vérifie la permission avec `a_permission()`. Masquer un bouton ne suffit pas.
- **Schéma piloté par SQL** : voir [base-de-donnees.md](base-de-donnees.md) et l’[ADR 0002](adr/0002-schema-pilote-par-sql.md).
- **Montants** : `decimal` en .NET, `numeric(12,2)` en base, en dinars. Dates d’horodatage en UTC (`timestamptz`), dates de péremption en `DateOnly`.

## Erreurs

Une règle métier violée (`RegleMetierException`) ou un refus de la base (`RAISE EXCEPTION`, code `P0001`) est renvoyé au poste en HTTP 422 avec le message lisible au comptoir.
