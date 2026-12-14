# Livrables, prérequis et machines cibles

> Inventaire du 2026-12-13, tiré des projets (`*.csproj`), de [mise-en-production.md](mise-en-production.md),
> [configuration-minimale-poste.md](configuration-minimale-poste.md), [protection-du-code.md](protection-du-code.md),
> [ecrans-central.md](ecrans-central.md), [vitrine-exploitation.md](vitrine-exploitation.md) et [deploy/qarib/README.md](../deploy/qarib/README.md).
> Rien n'est encore en production (phase de développement et de recette). « [À VÉRIFIER] » : non constaté, à confirmer.
> Procédure pas à pas : [mise-en-production.md](mise-en-production.md) (parcours A à E).

## 1. Vue d'ensemble

| Cas d'usage | Machine cible | Livrables installés | Projet |
| --- | --- | --- | --- |
| Officine équipée (logiciel complet) | **PC serveur** de l'officine | PostgreSQL 18 + base de l'officine ; `Tracodex.Api.exe` (service Windows « Tracodex API ») | `Pharma.Api` (contient `Pharma.Outils`) |
| | **Poste de caisse** (un par caisse) | `Tracodex.exe` (Tracodex Officine) | `Pharma.Desktop` |
| | **2e serveur** (facultatif, conseillé) | PostgreSQL 18 (réplique) + `Tracodex.Api.exe` en veille | `Pharma.Api` |
| | **PC de secours** (facultatif) | PostgreSQL 18 + `Tracodex.Api.exe` (service manuel, arrêté) | `Pharma.Api` |
| | **Téléphone** (facultatif) | Rien : certificat de la pharmacie + navigateur (`https://<serveur>:5443/mobile/`) | servi par `Pharma.Api` |
| Officine légère (hors Tracodex) | Aucune machine de l'officine | Rien : compte du titulaire + navigateur, sur le portail du central | `Pharma.Cloud.Web` (hébergé) |
| Patient | Aucune | Rien : navigateur (application patient) | `Pharma.Vitrine` + `Pharma.Patient` (hébergés) |
| Éditeur : serveur central | **Serveur central** (hébergement) | PostgreSQL + base centrale ; `Pharma.Cloud.Api.exe` ; portail `Pharma.Cloud.Web` | `Pharma.Cloud.Api`, `Pharma.Cloud.Web` |
| Éditeur : public (facultatif) | **Machine exposée**, séparée du central | Caddy ; `Pharma.Vitrine` (service « Tracodex Qarib ») ; `Pharma.Patient` ; PostgreSQL (base `qarib_patient`) | `Pharma.Vitrine`, `Pharma.Patient` |
| Éditeur : signature des codes | **Poste de l'éditeur** uniquement | `Tracodex.Editeur.exe` — **jamais livré** | `Pharma.Editeur` |
| Fabrication des livraisons | **PC des sources** | SDK .NET 10, .NET Reactor (licence), scripts `scripts\mep\` | — |

Bibliothèques sans déploiement propre (comprises dans les livrables) : `Pharma.Domain`, `Pharma.Application`,
`Pharma.Infrastructure`, `Pharma.Shared`, `Pharma.Outils`. Les projets `tests/` ne sont jamais déployés.

## 2. Pharmacie équipée (Windows seulement)

### 2.1 PC serveur

| Élément | Exigence |
| --- | --- |
| Windows | Minimum : Windows 10 ou Windows Server 2016 (logiciel actuel). Recommandé : **Windows 11 Pro 24H2** ou plus, ou Windows Server 2025 (exigé le jour du chiffrement du lot 9). Logiciel essayé seulement sous Windows 11 [À VÉRIFIER sur le système réel] |
| Matériel conseillé | 4 cœurs (Core i3 12e gén. / Ryzen 3 5000 ou plus), **16 Go** (8 Go au minimum), SSD NVMe 512 Go, Ethernet gigabit, **TPM 2.0** (clé du serveur liée à l'offre) [estimation non mesurée] |
| Onduleur | **Obligatoire** ; mise en veille désactivée |
| Sauvegarde | Deux disques externes en rotation, dont un toujours hors de l'officine |
| PostgreSQL | **18**, composants « PostgreSQL Server » et « Command Line Tools » (`psql`, `pg_dump`) ; **ne pas installer pgAdmin ni Stack Builder** (décision du 2026-12-13) ; écoute sur `localhost` seulement (port 5432) |
| Runtime .NET | Aucun : API publiée autonome (`--self-contained`) |
| Lecture Chifa | Pilote **Microsoft.ACE.OLEDB.16.0** (Access Database Engine) utilisé pour lire la base Chifa ; installation non décrite dans la procédure [À VÉRIFIER : version 64 bits, où et quand l'installer] |
| Fuseau horaire | Algérie, UTC+1 (`W. Central Africa Standard Time`) |
| Comptes | Compte de service de l'API ; mot de passe `postgres` au coffre ; employés **jamais administrateurs Windows** du PC serveur (décision du 2026-12-13) |
| Ports | 5432 (local seulement), 5080 (HTTP, local seulement), **5443** (HTTPS, postes et téléphones du réseau privé) |
| Livrable | Dossier `<livraison>\Api` (`Tracodex.Api.exe`, obfusqué, manifeste signé) et `<livraison>\scripts` (dossier fermé aux utilisateurs) |
| Installation | [mise-en-production.md](mise-en-production.md), parcours A, étapes 2 à 4 |

### 2.2 Poste de caisse

| Élément | Exigence |
| --- | --- |
| Windows | Minimum **Windows 10 version 2004** (build 19041) ; recommandé Windows 11 (22H2 ou plus) ou Windows 10 IoT Enterprise LTSC |
| WebView2 Runtime | **135.0.3179.45** au minimum (vérifié à chaque démarrage) |
| Écran | 1366 × 768 au minimum, 1920 × 1080 conseillé |
| Mémoire | 4 Go au minimum [À VÉRIFIER sur un vrai PC de 4 Go], **8 Go** conseillés |
| Matériel | Imprimante de tickets (pilote Windows), douchette si utilisée ; imprimante d'étiquettes réseau facultative ; TPM conseillé (clé du poste autorisé, sinon clé logicielle) |
| Runtime .NET | Aucun : poste publié autonome |
| Livrable | Dossier `<livraison>\Poste` (`Tracodex.exe`, obfusqué) copié à la main (ex. `C:\Program Files\Tracodex\Poste`) + raccourci ; **pas encore d'installateur ni de mise à jour automatique** |
| Réseau | Accès HTTPS au PC serveur (port 5443) ; poste à autoriser sur le serveur (« Postes autorisés ») |
| Installation | Parcours A, étape 5 |

### 2.3 2e serveur et PC de secours (facultatifs)

Même configuration que le PC serveur (en bascule, il porte toute la charge). 2e serveur : réplication PostgreSQL en continu,
`Tracodex API` en démarrage automatique, en veille (parcours C). PC de secours : `Tracodex API` en démarrage manuel (parcours D).
Les deux sont à déclarer **à l'avance** dans le code d'offre (empreinte de leur clé).

### 2.4 Téléphone (scanner mobile, facultatif)

Android ou iPhone avec un navigateur récent ; certificat de l'autorité de la pharmacie installé hors réseau HTTP (câble, clé USB,
AirDrop). Parcours A, étape 6.

## 3. Hébergement de l'éditeur

Système : **Linux ou Windows Server**, au choix (décision du 2026-12-05). Aucun serveur de l'éditeur n'a encore tourné sur un vrai
Linux [À VÉRIFIER]. Hébergeur agréé **non choisi** [À VÉRIFIER].

### 3.1 Serveur central

| Élément | Exigence |
| --- | --- |
| PostgreSQL | Même version majeure que les officines, ou plus récente ; base centrale créée par `database\init\cloud` ; compte propriétaire distinct du rôle applicatif [À CONFIRMER : noms] |
| Place disque | Selon le volume des officines : ≈ 9 / 17 / 33 To pour 2 ans à 150 / 300 / 600 tickets par jour et par officine (13 000 officines) ; même place sur une réplique ; sauvegardes ≈ 7 / 13 / 25 To [estimation, parcours E § 1.1 bis] |
| `Pharma.Cloud.Api.exe` | Serveur central (synchronisation, réseaux, demandes entre officines, publication vers la vitrine). Port **5090** (HTTPS). Publication prévue `dotnet publish src\Pharma.Cloud.Api -c Release -r win-x64 --self-contained true` [à valider]. Service : **non défini** [À CONFIRMER] |
| `Pharma.Cloud.Web` | Portail : écrans de l'éditeur, du titulaire, des techniciens et des **officines légères**. Processus et port **distincts** du 5090 (5094 en développement) ; procédure de production **non décrite** [À COMPLÉTER] |
| Secrets | Variables d'environnement du compte de service, jamais dans `appsettings*.json` ; clés protégées par DPAPI (Windows) ou fichiers en droits 600 (Linux) [protection Linux À VÉRIFIER] |
| À fournir | Adresse publique du portail (`Confreres:AdressePortail`), compte d'envoi de courriels (SMTP) |
| Installation | Parcours E |

### 3.2 Machine exposée au public (facultative, séparée du central)

| Élément | Exigence |
| --- | --- |
| Caddy | Proxy HTTPS ; seuls les ports **80 et 443** ouverts sur internet ([deploy/qarib/README.md](../deploy/qarib/README.md)) |
| `Pharma.Vitrine` | Vitrine publique Qarib et pages de l'application patient ; port 5096 (local), ingestion 5097 (réseau privé avec le central) ; `dotnet publish src\Pharma.Vitrine -c Release` (le dossier `wwwroot` n'est copié que par `publish`) ; service Windows `installer_vitrine_service.ps1` ou unité systemd [installation réelle À VÉRIFIER] |
| `Pharma.Patient` | Service patient (comptes, ordonnances chiffrées) ; port public 5098, relais du central 5099 ; procédure de production **non décrite** [À COMPLÉTER] |
| PostgreSQL | Base `qarib_patient` (`database\migration\qarib`) |
| Ouverture au public | Fermée par défaut (interrupteur de l'éditeur, `Vitrine:Ouverte = false`) tant que les conditions R1, R4 et R7 ne sont pas levées |
| Installation | Parcours E, étape 11 ; [vitrine-exploitation.md](vitrine-exploitation.md) § 10 |

## 4. Poste de l'éditeur et PC des sources

| Machine | Livrable ou outil | Usage |
| --- | --- | --- |
| Poste de l'éditeur | `Tracodex.Editeur.exe` | Générer la clé de l'éditeur, signer et lire les codes d'activation (`generer-cle`, `cle-publique`, `signer`, `lire`) ; **jamais livré** |
| PC des sources | SDK .NET 10, .NET Reactor, `scripts\mep\creer_livraison.ps1` | Fabriquer la livraison : publication autonome, nettoyage, obfuscation, manifeste signé ; signature Authenticode **en attente du certificat** (lot P3) |

## 5. Trous constatés (à combler par la procédure d'installation)

Mise à jour du 2026-12-13 : points 1, 3, 4 et 5 décrits dans [mise-en-production.md](mise-en-production.md) (parcours E, étape 12, et parcours G), avec leurs [À VÉRIFIER].

1. Installation en production de `Pharma.Cloud.Web` et de `Pharma.Patient` : **décrite** (parcours E, étape 12) ; restent [À VÉRIFIER] : compte de connexion des écrans en production, certificat HTTPS du portail, installation réelle du service patient ; contrôle « Qarib fermé » : `scripts\mep\verifier_service_patient.ps1`.
2. Serveur central : **services Windows `Tracodex Central` et `Tracodex Central Ecrans`** (`UseWindowsService` et `UseSystemd` depuis le 2026-12-14), installés par `scripts\mep\installer_central_services.ps1` (parcours E, étape 12 ; unités systemd d'exemple en 12.5) ; restent [À VÉRIFIER] : système de l'hébergement, installation réelle (seule la simulation `-WhatIf` a été lancée), commande de publication.
3. Pilote Access Database Engine (lecture Chifa) : **décrit** (parcours G, étape G6, contrôle du fournisseur `Microsoft.ACE.OLEDB.16.0`) ; restent [À VÉRIFIER] : paquet exact, conflit avec un Office 32 bits, qui fait la copie de STOCK.mdb.
4. PostgreSQL sans pgAdmin ni Stack Builder ; employés non administrateurs du PC serveur : **décrit** (parcours A, étape 2.1, et parcours G, étapes G1 à G2, G7.3).
5. Passage d'une officine légère au logiciel complet : **décrit** (parcours G, étape G10).
6. Hébergeur, nom de domaine, réseau privé central ↔ machine exposée : non choisis.
7. Certificat de signature de code (Authenticode) : non acheté.
