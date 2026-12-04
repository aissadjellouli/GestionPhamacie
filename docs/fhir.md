# FHIR, sérialisation et code ATC : notes à reprendre

État au 2026-12-03 : **analyse seulement, aucun code**. À reprendre plus tard, sur décision du titulaire.

Source étudiée : `docs/EXEMPLE/NORME/FHIR officine Algerie.pdf` (guide rapide FHIR pour une officine, contexte Algérie).

## 1. Le logiciel face au guide

Le guide recommande de ne pas bâtir le logiciel autour de FHIR : base métier propre (source de vérité), puis FHIR en couche d'échange par-dessus. C'est déjà l'architecture du logiciel ; ce qui manque est une surcouche.

### Déjà conforme (constaté dans le code)

| Recommandation du guide | Dans le logiciel |
|---|---|
| Base interne : stock par lot et numéro de série, ventes, registre des psychotropes | PostgreSQL : `boite_evenement`, `registre_psychotrope`, `journal_registre_psychotrope` |
| Lecteur GS1 DataMatrix (01, 10, 17, 21) indépendant de FHIR | `src/Pharma.Domain/Commun/Gs1DataMatrix.cs` : séparateur GS (caractère 29), préfixe `]d2`, identifiants paramétrables (`parametre_gs1_ai`) |
| Codes propres en attendant un référentiel officiel | Partiel : table `dci`, nomenclature nationale importée |
| Un adaptateur par échange externe | `IChifaConnecteur` (Chifa), `ISerialisationConnecteur` (base nationale, adaptateur factice) |
| Journal d'audit non modifiable | `journal_audit` et journaux chaînés (`hash_precedent`, `chaine_integrite`) |
| Chifa hors FHIR, via Chifa Officine | Même choix : lecture des fichiers exportés (`docs/chifa.md`) |
| Loi 18-07 | Patient anonyme par défaut, mentions ; contrat avec chaque pharmacie à écrire |

### Manquant ou différent

1. **Aucune couche FHIR** (aucune occurrence dans le code).
2. **Aucun code ATC** dans le schéma (voir § 4).
3. **Pas d'EPCIS** (annoncé après 2027) ; l'adaptateur de sérialisation pourra l'accueillir.
4. **JWT local, pas OAuth2** : suffisant dans l'officine ; OAuth2 seulement si un échange FHIR s'ouvre vers l'extérieur.
5. **Lecteur GS1 maison** (le guide conseille une bibliothèque GS1) : séparateur et préfixe gérés ; cas limites non vérifiés (séparateur en fin de code, autres identifiants, longueur maximale du numéro de série).

### Erreurs relevées dans le PDF

- Le GTIN d'exemple `0611…` porte le préfixe GS1 611 (Maroc) ; l'Algérie est 613. Ne pas recopier l'exemple.
- `InventoryReport` n'existe pas en FHIR R4 (ressource apparue en R5) : le PDF mélange R4 et R5. En R4, seul `SupplyDelivery` couvre les réceptions.
- Le guide cite HAPI FHIR (Java) ; l'équivalent .NET est le SDK Firely (paquet `Hl7.Fhir.R4`). Version, licence et périmètre du validateur **à vérifier** au moment de l'ajout.

## 2. Plan FHIR (lecture seule)

Constat : aucun consommateur FHIR identifié en Algérie aujourd'hui, aucun profil national publié (l'ANNS pilote le dossier électronique du malade, profil à définir). La couche FHIR prépare l'avenir ou sert de différenciation.

Principe : rien ne change dans la base ni dans les règles métier ; une couche de conversion lit nos données et produit des ressources FHIR R4 en JSON. Aucune écriture reçue de l'extérieur.

### Correspondances

| Ressource R4 | Source | À trancher |
|---|---|---|
| `Organization` | données de l'officine (table à confirmer) | identifiant (NIF, n° d'agrément ?) |
| `Practitioner` | `medecin` | identifiant du médecin |
| `Patient` | `patient` | n° d'assuré Chifa dans un système de codes propre |
| `Medication` | `produit` + `lot` (`batch.lotNumber`, `expirationDate`) | GTIN (`urn:oid:1.3.160`), n° d'enregistrement et code DCI ANPP en systèmes propres, ATC si fait |
| `MedicationRequest` | `ordonnance` | |
| `MedicationDispense` | `ligne_vente` + `vente` | `completed`, annulation en `entered-in-error`, date de remise ; numéro de série de la boîte par **extension** propre (pas de champ natif) |
| `SupplyDelivery` | `reception_ligne` | |
| `AuditEvent` | `journal_audit` | plus tard, facultatif |
| `Coverage` | données Chifa | plus tard ; dépend du format CNAS inconnu |

Éléments clés de `MedicationDispense` R4 (lus sur hl7.org) : `status` 1..1, `medication[x]` 1..1, `subject` 0..1, `performer` 0..*, `authorizingPrescription` 0..*, `quantity` 0..1, `whenHandedOver` 0..1 (pas antérieur à `whenPrepared`).

### Lots

- **F1 – Conversion** : projet `Pharma.Fhir` (dépend d'Application ; Domain ne le référence jamais, test d'architecture), fonctions de conversion pures, tests unitaires sur données factices, validation des ressources produites.
- **F2 – Points d'accès en lecture** : `GET /fhir/r4/metadata` (CapabilityStatement), `Patient/{id}`, `Medication/{id}`, `MedicationDispense?patient=…&date=…` ; `application/fhir+json` ; JWT actuel + **nouveau droit** « export FHIR » (titulaire par défaut) ; chaque lecture inscrite dans `journal_audit`.
- **F3 – Dossier d'un patient** : `Bundle` (patient, délivrances, ordonnances, médicaments) à remettre à un autre professionnel avec l'accord du patient (loi 18-07).
- **F4 – Plus tard, avec un partenaire réel** : OAuth2 / SMART on FHIR, `Coverage`, `AuditEvent`, profil national ANNS s'il paraît.

Hors plan : écriture FHIR (POST/PUT), remplacement de Chifa, ouverture vers Internet, envoi de données réelles vers un serveur public de test (hapi.fhir.org : données factices uniquement, et avec accord).

### Décisions en attente

1. F1 + F2 maintenant ou au premier partenaire ? Recommandation : **attendre** ; faire d'abord le code ATC et les tests GS1.
2. Espace de noms des systèmes de codes propres (`https://<domaine>/fhir/CodeSystem/anpp-dci`) : nom de domaine à fixer.
3. Identifiants officiels de l'officine et des médecins à exposer.

## 3. Guides officiels de sérialisation (à récupérer)

Le site miph.gov.dz n'a pas répondu depuis le poste de développement (outils et Chrome, 2026-12-03) ; aucune copie archivée exploitable (la copie de 2022 sur archive.org est tronquée à 1 Mo sur 1,9 Mo). À télécharger depuis un autre réseau (téléphone en 4G) ou à demander à une pharmacie pilote, au SNAPO ou à un importateur, puis à déposer dans `docs/EXEMPLE/NORME/` :

| Document | Lien |
|---|---|
| Guide DataMatrix, version provisoire de novembre 2025 | https://www.miph.gov.dz/fr/wp-content/uploads/2026/01/guide-datamatrix-draft-novembre-2025.pdf |
| Guide d'apposition du DataMatrix sur les produits importés (avril 2026) | https://www.miph.gov.dz/fr/wp-content/uploads/2026/04/guide-importation-finale.pdf |
| Stratégie de la sérialisation (avril 2026) | https://www.miph.gov.dz/fr/wp-content/uploads/2026/04/la-strategie-de-la-serialisation.pdf |
| La voix de GS1 Algeria n° 3 (2022) | https://www.miph.gov.dz/fr/wp-content/uploads/2022/11/gs-1-algerie-et-la-serialisation-des-medicaments.pdf |
| Cahier des charges des importateurs (mars 2026) | https://www.miph.gov.dz/fr/wp-content/uploads/2026/03/cahier-des-charges-imp-Fr.pdf |
| Page sérialisation de la DGPP | https://dgpp.industrie.gov.dz/fr/la-serialisation/ |

**Non vérifié** (extraits de recherche et pages d'éditeurs privés, pas les textes complets) :
- guide provisoire de novembre 2025 : applique l'arrêté n° 25 du 12 octobre 2025 (importation) ; numéro de série de 20 caractères au plus, chiffres ou lettres, aléatoire ; définit l'agrégation (boîte ↔ carton) ;
- guide de 2026 : vise les médicaments remboursables et ceux sur ordonnance ; 2027 serait une **phase préparatoire** ; normes nationales tenues par l'IANOR ;
- pages d'éditeurs privés (dont Antares Vision) : identifiants 01, 17, 10, 21 ; mise en place complète citée au 1er janvier 2027 (contredit la phase préparatoire) ; EPCIS et agrégation évoqués sans texte officiel ; rien de précis pour les officines.

À comparer, une fois les PDF obtenus, avec `Gs1DataMatrix`, `parametre_gs1_ai` et la file `verification_serialisation` (notamment la limite de 20 caractères du numéro de série, non contrôlée aujourd'hui).

## 4. Code ATC (en attente de deux décisions)

Constat : la nomenclature nationale de juin 2026 (`database/data/NOMENCLATURE NATIONALE - VERSION JUIN 2026.xlsx`) **n'a pas de colonne ATC** ; sa colonne « CODE » (ex. `01 A 003`) est le code ANPP de classe et de DCI. Le logiciel n'a aucune source de codes ATC.

1. **Source des codes** : (a) saisie à la main ; (b) index ATC de l'OMS (WHOCC), réutilisation commerciale probablement soumise à autorisation, **à vérifier** ; (c) diffusion par le serveur central comme les autres référentiels.
2. **Emplacement** : (a) `dci.code_atc` (une DCI peut avoir plusieurs ATC selon la voie) ; (b) `produit.code_atc` ; (c) les deux, la DCI donnant le défaut que le produit peut remplacer (**recommandé**).

Dans tous les cas : format contrôlé (niveaux de 1, 3, 4, 5 ou 7 caractères, ex. `N02BE01`), script rejouable avec retour arrière, init et solutions à jour, exécution sur `pharmacie_dev` et `pharmacie_test`.

## 5. Liens

Cités dans le PDF (§ 6 « Pour aller plus loin ») :

| Lien | Contenu | État au 2026-12-03 |
|---|---|---|
| https://hl7.org/fhir | Spécification officielle FHIR | accessible |
| https://hapi.fhir.org | Serveur public de test (faux patients) | accessible ; page d'accueil peu lisible par outil |
| https://www.miph.gov.dz | Ministère de l'Industrie pharmaceutique : guides de sérialisation, nomenclature ANPP | **inaccessible** depuis le poste de développement |

Consultés ou utiles pour l'étude (seule la page `medicationdispense` a été lue en détail) :

| Lien | Contenu |
|---|---|
| https://hl7.org/fhir/R4/ | Version R4 (celle du plan) |
| https://hl7.org/fhir/R4/medicationdispense.html | Ressource `MedicationDispense` R4 (éléments clés au § 2) |
| https://hl7.org/fhir/R4/medication.html | Ressource `Medication` R4 (bloc `batch` : lot et péremption) |
| https://antaresvisiongroup.com/lifescience/algerie-2027-serialisation-agregation-pharmaceutiques/ | Page d'un fournisseur de solutions de sérialisation (non officielle) : calendrier 2026-2027, agrégation, EPCIS |
| https://web.archive.org/web/20231130003704/https://www.miph.gov.dz/fr/wp-content/uploads/2022/11/gs-1-algerie-et-la-serialisation-des-medicaments.pdf | Copie archivée du document GS1 Algeria 2022 (tronquée, illisible) |

Guides officiels de sérialisation : voir le tableau du § 3.

## 6. Suites possibles

- « ATC : <source>, <emplacement> » : écriture du script.
- « go GS1 tests » : tests du lecteur DataMatrix sur les cas limites.
- « go étude sérialisation » : quand les PDF officiels seront dans `docs/EXEMPLE/NORME/`.
- « go F1 » / « go F1+F2 » : couche FHIR (avec le nom de domaine).
