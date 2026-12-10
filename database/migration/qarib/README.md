# Base du service patient « qarib_patient » (Tracodex Qarib)

Scripts de la base **propre au service patient** (`src/Pharma.Patient`, 3e machine exposée). Ils ne se passent **jamais** sur la base d'une officine (`database/migration/officine`) ni sur la base centrale (`database/migration/cloud`).

| Fichier | Contenu |
|---|---|
| `001_schema_patient.sql` | Lot Q1 : comptes (téléphone chiffré + empreinte HMAC), blocages de numéros, appareils, sessions (empreinte du jeton), consentements, codes d'activation (empreinte du code), refus comptés, messages ; rôle applicatif `qarib_patient_app` (sans connexion, sans droit de définition : SELECT, INSERT, UPDATE, DELETE seulement). Idempotent. |
| `003_ordonnances_relais.sql` | Lot Q2 : annuaire des officines adhérentes (clé publique Qarib), ordonnances reçues en morceaux d'enveloppes **chiffrées** (jamais ouvertes ici), vue du dossier (copie du central), file du relais (éléments relevés par le central), numéros et événements du relais (rejeu refusé, idempotence), recours. Le numéro `002` reste **réservé au lot Z** (promotions). Idempotent ; nécessite le `001`. |
| `004_reservations_non_retirees.sql` | Réservations non retirées (ticket de préparation, 2026-12-05) : table `suspension_reservation` (suspension des réservations d'un numéro, sous son empreinte HMAC, avec sa fin) ; trois types de messages de plus (`non_retiree`, `rappel_non_retiree`, `reservations_suspendues`) ; motif de vue `non_retiree` accepté par `dossier_vue`. Le compteur est tenu au central (script 096). Idempotent ; nécessite 001 et 003. |
| `005_limites_envoi.sql` | Limites d'envoi réglées par l'éditeur (« go A B », 2026-12-05) : table `reglage_limites` (une ligne : ordonnances en cours 1 à 20, envois par 24 heures 1 à 50), remplie par le relais (script central 098) ; sans ligne, limites du fichier de configuration. Retour : `retour/005_limites_envoi_retour.sql`. Tests : `tests/005_limites_envoi_tests.sql`. |
| `006_interrupteur_envois.sql` | Interrupteur de l'éditeur reçu du central (« go fermeture qarib », 2026-12-08) : table `reglage_interrupteur` (une ligne : envois ouverts ou non), remplie par le relais ; fermé, le service refuse les nouveaux comptes et les nouveaux envois (503 `envois_suspendus`) ; sans ligne : ouverts. Retour : `retour/006_interrupteur_envois_retour.sql` ; tests : `tests/006_interrupteur_envois_tests.sql`. |
| `007_demandes_tracodex.sql` | Lien sécurisé de première demande (version légère, sous-lot 1f, « go 1f » du 2026-12-10) : `lien_demande` (empreintes du jeton et du code seulement, usage unique, 7 jours, 5 essais puis blocage, clé publique de l'éditeur), `demande_depot` et `demande_morceau` (demande et photo de la pièce **chiffrée dans le navigateur**, effacées à l'accusé du central ou à l'annulation du lien), types `demande_tracodex` et `lien_bloque` dans la file du relais. Retour : `retour/007_demandes_tracodex_retour.sql` (destructif pour les demandes non relevées) ; tests : `tests/007_demandes_tracodex_tests.sql`. Passé sur `qarib_patient` le 2026-12-10 (sauvegarde `C:\MesAtlassian\sauvegardes-bd\qarib_patient_avant_1f_*.dump`), rejoué deux fois sans erreur ; init `01_schema_patient.sql` régénéré. |
| `../init/qarib/01_schema_patient.sql` | Base **neuve** : suite des scripts dans l'ordre (`001`, `003`, `004`, `005`, `006` puis `007`), à régénérer à chaque nouveau script (le test `SchemaTests` compare l'init à cette suite). |
| `retour/001_schema_patient_retour.sql` | Retour arrière du `001`. **Destructif** (efface tous les comptes) : essais seulement, ou après décision du titulaire et sauvegarde. À passer **après** le retour du `003`. |
| `retour/003_ordonnances_relais_retour.sql` | Retour arrière du `003`. **Destructif** (efface ordonnances, enveloppes, file du relais, annuaire, recours) ; les comptes restent. À passer **avant** le retour du `001`. |

## Création de la base (une fois, par le superutilisateur)

1. Créer la base : `CREATE DATABASE qarib_patient ENCODING 'UTF8' TEMPLATE template0;` (propriétaire : un compte d'administration, pas le compte applicatif).
2. Passer `database/init/qarib/01_schema_patient.sql` (ou `001_schema_patient.sql`) avec le propriétaire, ou lancer `database/init/qarib/00_creer_base_qarib.ps1 -Proprietaire <compte>` (crée la base, passe l'init, contrôle le rôle applicatif ; `-WhatIf` pour simuler).
3. Donner une connexion au rôle applicatif, **hors dépôt** : `ALTER ROLE qarib_patient_app LOGIN PASSWORD '<mot de passe de 20 caractères au moins, noté au coffre>';`

## Réglages du service (jamais dans le dépôt)

| Réglage | Où |
|---|---|
| Chaîne de connexion (compte `qarib_patient_app`) | variable `PHARMA_QARIB_CONNEXION` (comme `PHARMA_CLOUD_CONNEXION` du central) ; à défaut `ConnectionStrings__Patient` (hébergeur, Docker) |
| Clé de chiffrement du téléphone (32 octets en base64) | variable `PHARMA_QARIB_CLE_CHIFFREMENT` (le nom se règle dans `Patient:Cles`) |
| Clé d'empreinte HMAC (32 octets en base64, **différente**) | variable `PHARMA_QARIB_CLE_EMPREINTE` |
| Ouverture au public | `Patient:Ouvert` (faux par défaut : toutes les routes répondent 503 `service_ferme`) |
| Proxy inverse | `Patient:ProxysDeConfiance` (adresses IP du proxy, obligatoire en production : le service refuse de démarrer si la liste est vide) ; `Patient:ExposeSansProxy` = `true` seulement si le service est exposé SANS proxy (faux par défaut) |
| Port de relais (privé, appelé par le central seulement) | `Patient:Relais:Port` (5099), `Patient:Relais:CertificatServeur` (fichier PFX ; vide : port fermé), mot de passe du PFX dans la variable `QARIB_PATIENT_RELAIS_CERTIFICAT_MDP` (le nom se règle dans `Patient:Relais:VariableMotDePasse`) |
| Certificat client du central épinglé | `Patient:Relais:EmpreintesClients` (SHA-256 du certificat : courante et suivante ; vide : tout refusé) |
| Clés publiques de signature du central (ECDSA P-256, SubjectPublicKeyInfo en base64) | `Patient:Relais:ClesPubliques` (principale et secours) |
| Limites des ordonnances (valeurs par défaut **à confirmer** par le titulaire) | `Patient:Ordonnances` : `ActivesMax` (3), `ParJourMax` (10), `MorceauxParMinute` (600), `VueConservationJours` (30) ; `EnveloppesJoursMax` ne dépasse jamais 7 |

Les deux clés ne se retrouvent pas dans la base : les perdre rend les téléphones illisibles et les empreintes inutilisables. Elles se sauvegardent à part, hors de la machine.
| `retour/004_reservations_non_retirees_retour.sql` | Retour arrière du `004` : efface les messages des trois types ajoutés et la table des suspensions (les suspensions en cours sont perdues) ; remet la liste des types du `001`. |
| `tests/004_reservations_non_retirees_tests.sql` | Tests SQL du `004` (transaction annulée) : types de messages, suspension, droits, rejeu, retour puis aller de nouveau. |
