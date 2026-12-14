# Étude : carnet automatisé des opérations et registre des activités de traitement (loi n° 25-11)

> Version 2, 2026-12-13 (§ 8 : résultat de l'étape 0, revue du code). **Étude sans code** : aucune modification du logiciel n'est proposée ici sans « go » du titulaire.
> Les citations viennent du PDF du **JO n° 48 du 24 juillet 2025** (loi n° 25-11 du 24/07/2025 modifiant et complétant la loi n° 18-07
> du 10/06/2018) et du **JO n° 34 du 10 juin 2018** (loi 18-07), lus le 2026-12-13. Ce que fait Tracodex est repris de
> [regles-metier.md](regles-metier.md), [synchronisation-inventaire.md](synchronisation-inventaire.md) et
> [fonctionnalites.md](fonctionnalites.md) ; ce qui n'a pas été vérifié dans le code est marqué **[À VÉRIFIER]**.
> Voir aussi [dossier-juriste.md](dossier-juriste.md) (QE7, QE8) et l'inventaire de l'éditeur (points 51, 51 bis, 51 ter).

## 1. Textes

### 1.1 Carnet automatisé des opérations — art. 41 bis 3 [lu]

« Le responsable du traitement ainsi que le sous-traitant tiennent chacun un carnet automatisé des opérations de traitement des données à
caractère personnel comprenant, au moins, les opérations de collecte, d'inscription, d'organisation, de conservation, d'adaptation, de
modification, d'extraction, de consultation, d'utilisation ou de communication par transmission, de diffusion ou de toute autre forme de
mise à disposition, de rapprochement ou d'interconnexion, ainsi que de verrouillage, de chiffrement, d'effacement ou de destruction.

Le carnet des opérations permet d'identifier les motifs, la date et l'heure des opérations susvisées et, dans la mesure du possible, la
détermination de l'identité de la personne ayant utilisé, consulté ou divulgué les données, ainsi que l'identité des destinataires. Il
est mis, sur sa demande, à la disposition de l'autorité nationale.

Les conditions et les modalités d'application du présent article sont fixées par voie réglementaire.

Le carnet des opérations est utilisé, exclusivement, aux fins de vérification de la légalité du traitement, du contrôle interne, de la
garantie de l'intégrité et de la sécurité des données ainsi que pour les besoins des procédures pénales. »

**Texte réglementaire d'application : non trouvé** (JO 2026 parcourus jusqu'au n° 85 du 6/12/2026 par le rapport de veille) **[À
VÉRIFIER par le juriste]**.

### 1.2 Registre des activités de traitement — art. 41 bis 2 [lu]

« Le responsable du traitement tient un registre des activités de traitement effectuées sous sa responsabilité, comprenant, notamment :
— les noms et les coordonnées de contact du responsable du traitement et de son délégué ;
— les finalités et le fondement juridique de l'opération de traitement ;
— les catégories des destinataires auxquels les données à caractère personnel ont été ou seront communiquées, y compris les
destinataires dans les autres Etats ou Organisations internationales ;
— une description des catégories de personnes et de données à caractère personnel concernées ;
— la mention, dans la mesure du possible, des délais prévus pour l'effacement partiel ou total des données à caractère personnel ;
— une description générale des mesures techniques et organisationnelles de sécurité mises en place.

Le sous-traitant tient également un registre des activités de traitement effectuées pour le compte du responsable du traitement,
comprenant notamment, le nom et les coordonnées de contact du sous-traitant ainsi que les catégories de traitement réalisées pour le
compte du responsable du traitement et, dans la mesure du possible, une description générale des mesures techniques et organisationnelles
de sécurité mises en œuvre.

Les registres prévus par le présent article doivent être tenus sous format papier ou électronique et mis, sur sa demande, à la
disposition de l'autorité nationale. »

### 1.3 Délégué à la protection des données — art. 41 bis et 41 bis 1 [lu]

- Art. 41 bis : « Le responsable du traitement et l'autorité compétente désignent, chacun en ce qui le concerne, un délégué à la
  protection des données à caractère personnel, choisi en fonction de ses qualités professionnelles, notamment de ses connaissances
  spécialisées du droit et des pratiques relatives à la protection des données. […] Il peut être désigné un seul délégué à la protection
  des données à caractère personnel, auprès de plusieurs autorités compétentes et responsables de traitement, eu égard à leur structure
  organisationnelle et à leur taille. Le responsable du traitement et les autorités compétentes communiquent à l'autorité nationale les
  informations qui permettent de contacter le délégué à la protection des données. »
- Art. 41 bis 1 : le délégué est chargé « d'informer et de conseiller le responsable du traitement et les personnels », « de contrôler le
  respect de la présente loi ainsi que des procédures internes », de « fournir des conseils, sur demande, en ce qui concerne l'analyse de
  l'impact » ; il « est le point focal avec l'autorité nationale ».

### 1.4 Portée

Ces articles sont placés au **titre V** de la loi 18-07 (obligations du responsable du traitement) : lecture de l'éditeur, ils
s'appliquent à **toute officine** (responsable de ses traitements) et à **l'éditeur** (sous-traitant pour le serveur central,
responsable pour ses propres services). À confirmer par le juriste (QE20 du dossier juriste). Les sanctions éventuelles ne sont pas
analysées ici.

---

## 2. Ce que Tracodex trace déjà

| Journal | Où | Contenu (constaté dans la documentation) | Protection |
|---|---|---|---|
| **Journal des actions** (`journal_audit`) | Officine ; copie au central | Employé, action, date, détails, droit utilisé, « autorisé par » ; modifications « champ : ancienne → nouvelle valeur » (fiche patient, prix, produits, comptes et droits, réglages) ; création de patient ; consultation de l'**historique des achats** d'un patient à chaque page lue ; ouverture d'une **image d'ordonnance** ; liste des **patients bénéficiaires** de remises ou dons ; accord SMS et formulaire ; retours ; annulations au registre ; **export d'audit fiscal** | Ni modifiable ni supprimable ni vidable (déclencheurs) ; au central, en ajout seul |
| **Journaux chaînés** | Officine | `journal_vente` (chaque événement fiscal) et `journal_registre_psychotrope` (chaque inscription au registre) ; empreinte SHA-256, sceaux HMAC journaliers et mensuels, vérification chaque nuit | Chaînage, sceaux, alerte urgente au titulaire en cas de rupture |
| **Journal des consultations du réseau** | Central | Qui a cherché, quelle officine a été lue, produit, quantité, niveau, réponse ; détail 92 jours, résumés 6 ans civils ; « Qui a consulté mon stock » | Ajout seul ; purge par jour entier, notée au journal de sécurité |
| **Journal de sécurité du central** | Central | Refus, anomalies d'intégrité, purges de conservation, effacement d'une famille de données, départ d'une officine | Ajout seul, **sans donnée personnelle** |
| **Journal du serveur** (fichiers) | PC serveur de l'officine | Connexions, refus et validations du super administrateur, erreurs | Fichiers ; pertes de lignes comptées |
| **Journal des sauvegardes** | Officine | Sauvegardes et restaurations | Ni modifiable ni supprimable |
| **Journaux de Qarib** | Officine et base Qarib | Journal des ouvertures d'ordonnance (ajout seul) ; journal des étapes pour les statistiques | Ajout seul ; journal d'accès de la vitrine 30 jours |

**Points forts** : la plupart des **modifications**, des **inscriptions** et des **consultations les plus sensibles** (historique des
achats, image d'ordonnance) sont déjà tracées, avec l'employé, la date et l'heure ; les journaux sont en ajout seul et, pour les plus
importants, chaînés.

## 3. Écarts avec l'art. 41 bis 3

| Exigence | Écart constaté | Source du constat |
|---|---|---|
| **Motif** de chaque opération | Les journaux portent l'**action**, pas un motif. Seules quelques opérations ont un motif saisi (annulation au registre, retour, correction de lot, rejet de facture) | `regles-metier.md` |
| **Consultation** | Pas de trace trouvée pour : ouverture d'une **fiche patient**, **recherche** d'un patient au comptoir, liste « **Fichier des patients** », **consultation du registre** des psychotropes à l'écran | Grep sans résultat **[À VÉRIFIER dans le code]** |
| **Extraction** | Export d'audit fiscal tracé ; exports PDF / CSV / Excel du **registre des psychotropes** et des rapports nominatifs : trace non trouvée | **[À VÉRIFIER dans le code]** |
| **Communication / transmission** | Envoi des lots au central : trace technique (n° de lot, accusé), non présentée comme une opération du carnet ; transmission à Chifa (bordereaux), SMS envoyés : à recenser | **[À VÉRIFIER]** |
| **Destinataires** | Non portés de façon uniforme (central, organisme, officine du réseau, patient) | — |
| **Effacement, destruction** | Au central : purges notées au journal de sécurité. Dans l'officine : **aucune purge des patients** (gardés sans limite) ; effacement de la photo d'ordonnance Qarib (7 jours) : trace **[À VÉRIFIER]** | `regles-metier.md`, `synchronisation-inventaire.md` |
| **Chiffrement, verrouillage** | Chiffrement des données au central non fait (lot 9) ; verrouillage d'une fiche : fonction absente | — |
| **Rapprochement, interconnexion** | Pseudonymisation avant envoi : table de correspondance gardée dans l'officine, sans journal propre | — |
| **Usage exclusif du carnet** | Le journal des actions sert aussi à l'écran « Journal des actions » du titulaire (contrôle interne : usage permis) ; à vérifier qu'aucun autre usage (statistiques commerciales) n'en est fait | — |
| **Mise à disposition de l'ANPDP** | Pas d'extrait prévu sous une forme remise à une autorité | — |

## 4. Proposition de conception par étapes (aucun code sans go)

| Étape | Contenu | Recommandation |
|---|---|---|
| **0. Sans code** | Tableau de correspondance « opération de l'art. 41 bis 3 ↔ événement Tracodex » (ce document, § 2 et 3, à compléter par une revue du code) ; registres papier ou tableur (§ 5) | **À faire tout de suite** : aucune incidence sur le logiciel |
| **1. Motif par contexte** | Le motif est **déduit de l'écran** (vente, facture, registre, tiers payant, retour, contrôle interne), enregistré comme un **code** court, jamais saisi à chaque fois ; saisie libre seulement pour un accès exceptionnel (consultation hors caisse, export nominatif, recherche dans le registre) | Recommandé : ne gêne pas le comptoir ; à faire valider par le juriste comme « motif » au sens du texte |
| **2. Consultations manquantes** | Tracer l'ouverture d'une fiche patient, la recherche (sans le texte cherché), le fichier des patients, la consultation du registre : date, heure, employé, catégorie de données, **identifiant** du patient (jamais le nom), motif codé | Recommandé ; mesurer d'abord le volume (une ligne par ouverture, pas par frappe) |
| **3. Extractions, communications, effacements** | Tracer chaque export nominatif (PDF, CSV, Excel), chaque envoi au central (lot, nombre de lignes, destinataire), chaque transmission à un organisme, chaque effacement ou purge dans l'officine | Recommandé |
| **4. Vue « carnet » et extrait** | Écran en lecture seule réservé au titulaire (et au délégué) : filtres par période, opération, employé, patient (par identifiant) ; **extrait PDF ou CSV** pour l'ANPDP, lui-même tracé ; carnet en ajout seul, chaîné comme les autres journaux | Recommandé, après les étapes 1 à 3 |
| **5. Adaptation au texte réglementaire** | Durée de conservation du carnet, forme de l'extrait, liste exacte des opérations | **Attendre le texte** ; d'ici là, garder le carnet au moins 6 ans **[À VÉRIFIER]** |

Côté **central** (éditeur sous-traitant) : même logique ; le journal de sécurité ne contient pas de donnée personnelle et doit le rester ;
ajouter les consultations des écrans de l'éditeur et du titulaire au central, et les exports de départ, s'ils ne sont pas déjà tracés
**[À VÉRIFIER]**.

**Sécurité** : aucune de ces étapes ne baisse la sécurité actuelle ; elles ajoutent des traces. Point d'attention : le carnet devient
lui-même une donnée personnelle (qui a consulté quel patient) ; il doit rester réservé au titulaire et au délégué, sans nom en clair,
et **ne jamais être envoyé au central en clair** (les détails du journal des actions sont déjà exclus de la synchronisation).

## 5. Contenu proposé du registre des activités de traitement

### 5.1 Officine (responsable du traitement)

| Rubrique (art. 41 bis 2) | Proposition (prérempli par l'éditeur, à compléter par le titulaire) |
|---|---|
| Responsable et délégué | Officine [nom], titulaire [nom], adresse, commune, wilaya [code et nom], téléphone ; délégué : [nom, coordonnées] |
| Finalités et fondement juridique | (1) délivrance et suivi des produits pharmaceutiques ; (2) tiers payant Chifa et conventions ; (3) registre des psychotropes (décret 19-379) ; (4) facturation, caisse, obligations fiscales (code des procédures fiscales) ; (5) crédits des patients ; (6) avis par SMS (consentement) ; (7) sauvegarde et consultation à distance par le central (sous-traitance). **Fondement juridique de chaque finalité : [À COMPLÉTER PAR LE JURISTE]** |
| Destinataires | Organismes de sécurité sociale ; DSP, commission de wilaya, administration fiscale sur demande ; éditeur (sous-traitant, données sous code) ; **aucun destinataire hors d'Algérie** |
| Personnes et données | Patients et ayants droit (identité, téléphone, n° d'assuré, organisme, date de naissance, produits délivrés, ordonnances, dettes) ; porteurs du registre (nom, adresse, pièce) ; médecins ; employés ; fournisseurs ; clients facturés. **Données de santé : oui** |
| Délais d'effacement | Fiscal : 6 ans [À VÉRIFIER : 6 ou 10] ; registre des psychotropes : 5 ans après clôture (décret 19-379, art. 33) ; ordonnance de psychotrope : 2 ans (art. 34) ; autres ordonnances : [À VÉRIFIER] ; patients inactifs : **à fixer** (aujourd'hui sans limite) ; accord SMS : jusqu'au retrait |
| Sécurité | Comptes nominatifs et droits, codes comptoir, journaux en ajout seul et chaînés, sauvegardes avec rotation hors de l'officine, masquage des noms au registre pour les employés, ordonnances jamais envoyées au central, pseudonymisation avant envoi |

### 5.2 Éditeur (sous-traitant pour le central ; responsable pour ses propres services)

| Rubrique | Proposition |
|---|---|
| Sous-traitant et contact | [raison sociale], adresse, RC, NIF ; contact protection des données : [À COMPLÉTER] |
| Catégories de traitements pour le compte des officines | Réception et conservation des données synchronisées (sous code) ; contrôle d'intégrité ; consultation par le titulaire ; export et archive au départ ; purge à l'échéance |
| Traitements propres (registre de responsable) | Réseau d'officines (journal des consultations) ; pharmacies de garde ; Qarib ; comptes des titulaires et des intervenants ; envoi de codes par SMS et courriel |
| Destinataires | Officines (chacune ses données) ; aucun tiers commercial ; aucun destinataire hors d'Algérie |
| Délais | Données des officines : 6 ans civils (et 6 ans au minimum après un départ) [À VÉRIFIER] ; consultations du réseau : 92 jours et 6 ans pour les résumés ; Qarib : photo 7 jours au plus, compte fermé après 2 ans sans connexion ; accès vitrine 30 jours |
| Sécurité | HTTPS avec certificat client, jeton court lié au certificat, séparation des officines en base, minimisation, journaux en ajout seul, codes de confirmation, archive de départ chiffrée ; **chiffrement au repos au central : non fait (lot 9)** |
| Sous-traitants ultérieurs | Hébergeur en Algérie [À COMPLÉTER] ; fournisseur de courriel [À COMPLÉTER, en Algérie] ; intervenants agréés |

**Forme** : le texte permet le papier ou l'électronique. Recommandation : **document tableur ou PDF généré par Tracodex**, prérempli à
partir des réglages (nom de l'officine, durées, options de synchronisation), daté, versionné, signé par le titulaire ; le faire valider
par l'ANPDP (point 51 bis).

## 6. Délégué à la protection des données

- **Obligation** : chaque officine, en tant que responsable du traitement, et l'éditeur doivent désigner un délégué et communiquer ses
  coordonnées à l'ANPDP (art. 41 bis).
- **Délégué commun** : le texte le permet « eu égard à leur structure organisationnelle et à leur taille ». Une officine est une petite
  structure : un délégué commun à plusieurs officines paraît possible.
- **Options** : (a) le titulaire lui-même (risque : connaissances spécialisées exigées par le texte) ; (b) un délégué commun désigné par
  le syndicat ou l'Ordre ; (c) un délégué commun proposé par l'éditeur (risque de conflit d'intérêts : l'éditeur est aussi sous-traitant).
- **Recommandation de l'éditeur** : option (b), à défaut un délégué indépendant commun ; demander à l'ANPDP si elle l'accepte et sous
  quelle forme la désignation est communiquée (formulaires non lus, site en panne le 2026-12-13).

## 7. Questions pour le titulaire (avec recommandation)

| N° | Question | Recommandation |
|---|---|---|
| T1 | Lancer l'étape 0 (tableau de correspondance complété par une revue du code, registres préremplis) ? | Oui, sans code |
| T2 | Motif « par contexte » (code déduit de l'écran) plutôt que saisi à chaque opération ? | Oui ; motif saisi seulement pour les accès exceptionnels |
| T3 | Tracer l'ouverture de la fiche patient et la recherche (étape 2), après mesure du volume ? | Oui, sur go, après mesure |
| T4 | Durée de conservation du carnet en attendant le texte ? | 6 ans au moins, comme les autres journaux |
| T5 | Délégué : proposer au syndicat un délégué commun ? | Oui |

---

## 8. Étape 0 — résultat (2026-12-13)

> Revue du code en lecture seule (Grep ciblé, lectures partielles), sans aucune modification du logiciel. **Constaté** = vu dans le code
> ou les scripts, avec le fichier ; **[À VÉRIFIER]** = non vérifié, à confirmer avant le lot. Ce paragraphe remplace les mentions
> « [À VÉRIFIER dans le code] » du § 3 pour les points qu'il traite.

**Décisions du titulaire du 2026-12-13** (rappel) : étape 0 maintenant ; le motif de chaque opération sera **déduit de l'écran** (lot à
part, sur go), jamais saisi à chaque fois ; délégué à la protection des données **commun, proposé par le syndicat ou l'Ordre** (pas par
l'éditeur) ; patients inactifs **purgés 6 ans après le dernier passage** (durée réglable), à faire valider par le juriste.

### 8.1 Les journaux réellement en place (constaté)

| Journal | Où (code) | Qui | Quand | Quoi | Motif | Protection |
|---|---|---|---|---|---|---|
| `journal_audit` (poste) | Table : `database/migration/officine/001_schema.sql` (+ `permission_code`, `autorise_par` : `006`) ; écriture : `IJournal` (`src/Pharma.Application/Commun/IJournal.cs`), `JournalSql` (`src/Pharma.Infrastructure/Securite/JournalSql.cs`), `JournalAEcrire` (dans la transaction), et `INSERT INTO journal_audit` direct dans quelques dépôts SQL (`rappel_lot`, `confrere`, `prix_modifie`…) | `utilisateur_id` (NULL pour un ordre du central), `autorise_par` | `cree_le` | `action`, `table_cible`, `enregistrement_id`, `details` (jsonb libre) | **Aucune colonne motif** ; un motif n'existe que dans `details` de quelques actions | Pas de modification ni suppression (`006`), pas de vidage (`076`) ; **non chaîné** ; **pas de poste** ni d'adresse du poste dans la ligne |
| `connexion_employe` (poste) | `058_surveillance_comptes.sql` | employé | `cree_le` | poste, méthode (mot de passe, code) — connexions **réussies** seulement | — | [À VÉRIFIER] ajout seul |
| `connexion_base_externe` (poste) | `241_connexions_hors_api_et_interventions.sql` ; `SecuriteBase.cs` | compte de base, application | début de session | connexion à la base hors de l'API, rattachée à une intervention ; action `connexion_base_externe` au journal + alerte | — | [À VÉRIFIER] |
| `journal_vente`, `journal_registre_psychotrope` (poste) | journaux chaînés (§ 2) | employé | horodatage | événement fiscal ; inscription au registre | — | chaînés, scellés |
| `patient_ordonnance_ouverture` (poste) | `212_ordonnances_patients_reception_locale.sql` | employé | horodatage | ouverture d'une photo d'ordonnance Qarib | — | ajout seul, non vidable (déclencheurs) |
| `sync_lot` (poste) | `126_synchronisation_sortie.sql` | — (automatique) | `constitue_le`, `accuse_le` | lot envoyé au central : n°, nombre de lignes, octets, empreinte | — | table technique, pas un journal |
| `journal_securite` (central) | `database/migration/cloud/001_base_centrale.sql` | officine, empreinte du certificat | `le` | `evenement`, `detail` ≤ 500 caractères ; **sans donnée personnelle** | — | ajout seul |
| `journal_acces_distant` (central) | `cloud/030_comptes_distants.sql` ; écrit par la fonction SQL `cloud_ecran_journaliser` | compte, session | `le` | `evenement`, `resultat` (ok/refus), `objet`, officine | — | ajout seul, non vidable, **chaîné** (empreinte) |
| `journal_depart_officine` (central) | `cloud/021_depart_officine.sql` | opérateur | `le` | `depart`, `export`, `effacement` | — | [À VÉRIFIER] ajout seul |
| `reseau_consultation*` (central) | `cloud/046`, `cloud/069` | officine qui cherche | jour | officine lue, produit, quantité, résultat | — | ajout seul ; 92 jours / résumés 6 ans |
| `ordre_central_journal`, `cloud_journal_reglage` (central) | `cloud/013`, `cloud/010` | éditeur ou titulaire | horodatage | ordres envoyés aux officines, réglages mutualisés | — | [À VÉRIFIER] |
| Base Qarib (`qarib_patient`) | `database/migration/qarib/*` | — | — | **aucune table de journal des opérations** (seulement `relais_evenement`, technique) | — | — |

### 8.2 Tableau de correspondance — poste (officine, responsable du traitement)

Légende : **Oui** = tracé (action du journal) ; **Partiel** = une partie seulement ; **Non** = aucune trace trouvée. Colonnes : qui (Q),
quand (D), quoi (O), motif (M). Le motif est **absent partout** sauf mention.

#### Patients (fiche, recherche, fichier, famille, avoir, Chifa)

| Opération (art. 41 bis 3) | Événement Tracodex | Tracé ? | Où (fichier ; action) | Q / D / O / M |
|---|---|---|---|---|
| Collecte, inscription | Création d'un patient au comptoir | **Oui** | `Patients.cs`, `CreerPatient` ; `patient_cree` | Q D O / — |
| Collecte en masse | Reprise depuis un autre logiciel | **Oui** (par lot) | `reprise_chargement`, `reprise_extraction`, `reprise_doublon_patient` | Q D O (nombres) / — |
| Modification | Fiche, coordonnées, fin de droits, famille | **Oui** | `ModifierPatient` ; `patient_modifie` (ancienne → nouvelle valeur), `MettreAJourFinDroit` ; `patient_modifie`, `coordonnees_modifiees` | Q D O / — |
| **Consultation** | **Ouverture de la fiche patient** (`GET /patients/{id}/fiche`, droit « vendre ») | **Non** | `LireFichePatient` (`Patients.cs` l. 242) : aucun journal | — |
| **Consultation** | **Recherche d'un patient** (suggestions pendant la frappe, `GET /patients?q=`) | **Non** | `RechercherPatients` (`Patients.cs` l. 287) : aucun journal | — |
| **Consultation** | **Fichier des patients** (liste filtrée, paginée) | **Non** | `ListerFichierPatients` (`FichierPatients.cs`) : aucun journal | — |
| Consultation | Proches (ayants droit) d'un patient | **Non** | `GET /patients/{id}/proches` | — |
| Consultation | Historique des achats (chaque page) | **Oui** | `HistoriquePatient.cs` ; `patient_historique_consulte` (n° de page) | Q D O / — |
| Consultation | Image d'ordonnance depuis l'historique | **Oui** | `HistoriquePatient.cs` ; `patient_ordonnance_ouverte` | Q D O / — |
| Consultation | Avoir du patient (solde et mouvements) | **Non** | `ConsulterAvoir` (`Avoir.cs`) | — |
| Consultation | Suivi des droits Chifa (liste nominative) | **Non** | `ListerSuiviDroitsChifa` (`DroitsChifa.cs`) | — |
| Consultation | Patients bénéficiaires de remises ou dons | **Oui** | `RemisesDons.cs` ; `remises_dons_patients_consultes` | Q D O / — |
| Utilisation | Vente au patient, tiers payant, crédit | **Oui** | `journal_vente` (chaîné) ; `vente_chifa_*`, `droits_chifa_expires*`, `reglement_credit` | Q D O / — |
| Communication | Accord SMS, formulaire, SMS de mise à disposition | **Oui** | `consentement_sms_patient`, `formulaire_sms_*`, `demande_patient_prevenue` | Q D O / — |
| Communication | Envoi au central (sync, sous pseudonyme `P-…`) | **Partiel** | `sync_lot` (n°, lignes, empreinte, accusé) ; **pas d'action au journal**, destinataire implicite | D O / — ; Q sans objet |
| Rapprochement | Pseudonymisation (`sync_pseudonyme`), fusion de doublons | **Partiel** | doublons : `reprise_doublon_patient` ; table de correspondance **sans journal** | — |
| Effacement, destruction | Purge d'un patient | **Sans objet aujourd'hui** | **aucune purge des patients** dans le code (Grep : aucun `DELETE FROM patient`, aucune anonymisation) | — |
| Verrouillage | Verrouillage d'une fiche | **Fonction absente** | — | — |
| Chiffrement | Colonnes patient chiffrées | **Absent** au poste | [À VÉRIFIER] chiffrement du disque, des sauvegardes (`regles-metier.md` : « rien n'est codé ») | — |

#### Ordonnances (dont images)

| Opération | Événement | Tracé ? | Où | Q / D / O / M |
|---|---|---|---|---|
| Collecte | Scan d'une ordonnance à la caisse (`POST /ordonnances/scans`) | **Non** (la vente l'est) | `EnregistrerScanOrdonnance` (`Ordonnances.cs`) : aucun journal | — |
| Collecte | Réception d'une ordonnance Qarib (enveloppe chiffrée) | **Oui** | `patient_ordonnance_locale` ; actions `patient_*` | Q D O |
| Consultation | Ouverture d'une photo Qarib | **Oui** | `patient_ordonnance_ouverture` (ajout seul) | Q D O |
| Consultation | Ouverture depuis l'historique | **Oui** | `patient_ordonnance_ouverte` | Q D O |
| Utilisation | Restes, instances, anciennes ordonnances | **Oui** | `reste_ordonnance_*`, `instance_*`, `delivrance_ancienne_ordonnance` | Q D O / motif dans quelques cas |
| Effacement | Effacement immédiat sur ordre du central | **Oui** | `ReleveQarib.cs` ; `patient_effacement_ordre` (sans employé) | D O |
| Effacement | **Purge automatique des photos Qarib (7 jours) et des lignes (30 jours)** | **Non** | `EntretenirQarib` (`ReleveQarib.cs` l. 161) : nombre rendu, **rien au journal** | — |
| Communication | Ordonnances vers le central | **Sans objet** | `sync_table` : `ordonnance` = « jamais » | — |

#### Psychotropes (registre, délivrance, forçages)

| Opération | Événement | Tracé ? | Où | Q / D / O / M |
|---|---|---|---|---|
| Inscription | Délivrance, entrée, destruction… | **Oui** | `journal_registre_psychotrope` (chaîné) ; `delivrance_psychotrope` | Q D O |
| Modification | Annulation d'une écriture | **Oui** | `AnnulerEcritureRegistre` ; `registre_ecriture_annulee` | Q D O **M (saisi)** |
| Utilisation | Forçage d'alerte | **Oui** | `psychotrope_alerte_forcee` | Q D O **M (saisi)** |
| **Consultation** | **Écran du registre** (synthèse et inscriptions, avec patient, médecin, porteur, pièce) | **Non** | `ConsulterRegistre` (`Stock/RegistrePsychotropes.cs` l. 67) ; `GET /registre`, `/registre/inscriptions` : aucun journal | — |
| **Extraction** | **Export du registre PDF, Excel, CSV** (filtres patient, prescripteur) | **Non** | `ExporterRegistre` (`RegistrePsychotropes.cs` l. 199) ; `GET /registre/export` : aucun journal | — |
| Consultation | Liste des forçages (patient, médecin, n° d'ordonnance) | **Non** | `ListerForcagesPsychotropes` (`RegistreRenforce.cs` l. 340) | — |
| Consultation, extraction | Suivi des classes (agrégé, sans personne) | Non (sans donnée personnelle) | `SuiviClassesTherapeutiques` | — |
| Communication | Registre vers le central | **Partiel** | `sync_table` : `registre_psychotrope` montante, porteur retiré, patient sous pseudonyme ; via `sync_lot` | D O |
| Effacement | Registre après 5 ans | **Sans objet** | aucune purge (conservation sans limite) | — |

#### Crédits (dettes, avoirs)

| Opération | Événement | Tracé ? | Où | Q / D / O / M |
|---|---|---|---|---|
| Inscription, modification | Crédit, règlement, correction de dette | **Oui** | `credit_mouvement` (immuable) ; `reglement_credit`, `correction_credit` (**M saisi**), `avoir_rembourse` | Q D O |
| Consultation | Crédits d'un patient, suivi des dettes (liste nominative) | **Non** | `ConsulterCredits` (`ReglementCredit.cs`), `ObtenirSuiviDettes` (`SuiviDettes.cs`) | — |
| Extraction | Relevé de dette (PDF), reçu de crédit (PDF) | **Non** | `ImprimerReleveCredit`, `ImprimerRecuCredit` | — |
| Communication | Vers le central | **Partiel** | `credit_mouvement` montante, patient sous pseudonyme | D O |

#### Employés

| Opération | Événement | Tracé ? | Où | Q / D / O / M |
|---|---|---|---|---|
| Collecte, modification | Compte, droits, mot de passe, code comptoir | **Oui** | `Utilisateurs.cs` ; `utilisateur_cree`, `utilisateur_modifie`, `droits_modifies`, `mot_de_passe_change`, `code_comptoir*` | Q D O |
| Utilisation | Connexions réussies | **Oui** (table) | `connexion_employe` (poste, méthode) | Q D O |
| Utilisation | Connexions refusées | **Partiel** | `connexion_bloquee`, `code_comptoir_bloque` ; fichiers du journal du serveur | Q D |
| Consultation | Liste des employés, **lecture du journal des actions** (le carnet lui-même) | **Non** | `ConsulterJournal` (`Caisse/Sessions.cs` l. 267) | — |
| Communication | Vers le central | **Partiel** | `utilisateur` bidirectionnelle (nom, identifiant ; mots de passe, téléphone, e-mail retirés) ; `journal_audit` montante **sans `details`** ; `connexion_employe` montante | D O |

#### Médecins, confrères, intervenants

| Catégorie | Opération | Tracé ? | Où |
|---|---|---|---|
| Médecins | Création | **Non** | `CreerMedecin` (`Patients.cs` l. 401) : aucun journal |
| Médecins | Modification | **Oui** | `ModifierMedecin` ; `medecin_modifie` |
| Médecins | Consultation, recherche | **Non** | `RechercherMedecins` |
| Médecins | Communication au central | Sans objet | `sync_table` : `medecin` = « jamais » |
| Confrères | Création, modification, échanges | **Oui** | `GererConfreres` → SQL `confrere` ; `echange_*`, `demande_confrere_*`, `confrere_*` |
| Confrères | Consultation des fiches | **Non** | `GererConfreres` (lecture) |
| Intervenants | Connexion à la base hors API, intervention | **Oui** | `connexion_base_externe`, `241` ; `AuditIntervention` (`Pharma.Outils`) |

#### Extractions et fichiers produits au poste (synthèse)

| Export | Données personnelles | Tracé ? |
|---|---|---|
| Registre des psychotropes (PDF, xlsx, CSV) | patients, médecins, porteurs | **Non** |
| **Liste des patients d'un rappel de lot (CSV écrit par le poste dans « Documents\Pharma Officine\Rappels »)** | nom, téléphone, date | **Non** pour le fichier (`Pharma.Desktop/Services/ExportRappel.cs`) ; le rappel lui-même : **Oui** (`rappel_lot`) |
| Bordereau Chifa (PDF) | assurés | **Non** (`ChifaEndpoints.cs`, `/{id}/pdf`) ; création, dépôt : Oui |
| Relevé et reçu de crédit (PDF) | patient, dette | **Non** |
| Facture client (PDF), ticket (PDF) | client facturé, patient | **Non** [À VÉRIFIER : contenu nominatif du ticket] |
| Rapport de reprise et rejets (PDF, CSV) | lignes rejetées d'un import (peut contenir des patients) [À VÉRIFIER] | **Non** |
| Export d'audit fiscal | ventes | **Oui** (`export_journal_fiscal`) |
| Clé de scellement | — | **Oui** (`export_cle_scellement`) |
| Rapports, pilotage financier, ruptures, inventaire | agrégés [À VÉRIFIER pour les ruptures : demandes de patients] | Non |
| Sauvegardes et copie de secours | **toute la base** | Oui (`journal_sauvegarde`, `reglages_copie_secours`) ; **destination de la copie** : dossier choisi (disque, partage) [À VÉRIFIER : un dossier synchronisé avec un stockage en ligne hors d'Algérie est possible] |

### 8.3 Tableau de correspondance — central (éditeur, sous-traitant ; base Qarib)

| Catégorie | Opération | Tracé ? | Où (fichier ; événement) |
|---|---|---|---|
| Données des officines (sous pseudonyme) | Réception | **Oui** (technique) | `lot_recu` ; refus : `journal_securite` (`lot_refuse`, `lot_anomalie`, `quota_depasse`…) |
| Données des officines | Conservation, purge à l'échéance | **Oui** | `PurgeConservation.cs` ; `journal_securite` (sans donnée personnelle) |
| Données des officines | Export et effacement au départ | **Oui** | `journal_depart_officine` (`depart`, `export`, `effacement`) |
| Données des officines | Ordres vers une officine | **Oui** | `ordre_central_journal`, `ordre_titulaire` |
| Comptes (titulaires, éditeur, intervenants) | Connexion, refus, verrouillage, création, droits, mot de passe | **Oui** | `journal_acces_distant` (chaîné) : `connexion`, `deconnexion`, `compte_cree`, `compte_desactive`, `mot_de_passe_*`, `droits_compte_poste`… |
| Comptes | Liste des comptes | **Oui** | `liste_comptes` |
| Intervenants | Engagement, interventions, rapports | **Oui** | `technicien_*` |
| Officines | Liste, fiche, agrément | **Partiel** | `liste_officines`, `officine_agrement` ; `cloud_ecran_fiche`, `cloud_ecran_officine_editeur` : **non tracés** (analyse automatique de 307 fonctions SQL d'écran : 158 sans appel à `cloud_ecran_journaliser`, dont des fonctions d'aide [À VÉRIFIER une à une]) |
| Confrères (réseau, version légère) | Décisions, demandes, pièces lues | **Oui** | `legere_demande_lue`, `legere_demande_piece_lue`, `reseau_*` |
| Confrères | Listes et fiches (légères, échanges, balances, membres du réseau) | **Non** | `cloud_ecran_legere_liste`, `cloud_ecran_legere_fiche`, `cloud_ecran_titulaire_legere_*`, `cloud_ecran_titulaire_reseau_membres` |
| Réseau de stock | Consultation du stock d'une autre officine | **Oui** | `reseau_consultation*` |
| Comptes Qarib (patients) | Décisions de l'éditeur (signalement, recours, sanctions, réglages) | **Oui** | `patient_signalement`, `patient_recours`, `patient_delais`, `patient_charte`, `patient_interrupteur` |
| Comptes Qarib | **Consultation des listes** (signalements, recours, sanctions, relais, statistiques) | **Non** | `cloud_ecran_patient_signalements`, `_recours`, `_sanctions`, `_relais`, `_statistiques` (`DepotEcrans.cs` l. 1161, 1200, 1216) |
| Journal des accès | **Lecture du journal** par le titulaire ou l'éditeur | **Non** | `cloud_ecran_mon_journal`, `cloud_ecran_titulaire_journal` |
| Base Qarib (service patient) | Collecte (compte, téléphone chiffré), consentement, ordonnances chiffrées, effacement (`ServiceSanctions.cs`, `DepotOrdonnances.cs`) | **Oui depuis le 2026-12-14** (script Qarib 009) | `journal_operation` (ajout seul, écrit par la base) |
| Messagerie du central | Envoi de codes et de mots de passe d'archive | **Partiel** | `envoi_codes_lu`, `NoterEnvoiAsync` ; SMS au central : **indisponible** (`EnvoiCodeSmsIndisponible`) |

### 8.4 Écarts classés et corrections proposées (futur lot loi 25-11)

| N° | Gravité | Écart (constaté) | Correction proposée |
|---|---|---|---|
| E1 | **Critique** | **Aucune colonne « motif »** dans `journal_audit`, `journal_acces_distant`, `journal_securite` | Colonne `motif_code` (code court **déduit de l'écran** : vente, tiers_payant, registre, controle_interne, retour, export, inspection…) + `motif_texte` seulement pour un accès exceptionnel ; référentiel des codes |
| E2 | **Critique** | **Ouverture de la fiche patient, recherche de patient, fichier des patients** : non tracées | Actions `patient_fiche_ouverte`, `patient_recherche` (au **choix** d'un patient dans les suggestions, jamais à chaque frappe, sans le texte cherché), `patients_fichier_consulte` (par page, filtres sans texte libre) ; identifiant du patient, jamais le nom |
| E3 | **Critique** | **Consultation et export du registre des psychotropes** : non tracés (données de santé, porteurs, pièces d'identité) | `registre_consulte` (filtres, page), `registre_exporte` (format, période, filtres patient/prescripteur par identifiant, nombre de lignes, empreinte du fichier) |
| E4 | **Critique** | **Exports nominatifs non tracés** : liste des patients d'un rappel de lot (CSV écrit sur le poste), bordereau Chifa PDF, relevés de crédit | Action `export_nominatif` (type, nombre de lignes, destinataire déclaré si connu) ; pour le CSV du rappel : appel à l'API avant l'écriture du fichier |
| E5 | **Important** | Liste des forçages, crédits et suivi des dettes, avoir, suivi des droits Chifa, proches, médecins : consultations non tracées | Actions de consultation par écran (une ligne par page lue, comme `patient_historique_consulte`) |
| E6 | **Important** | **Purges sans trace** au poste : photos Qarib (7 jours) et lignes (30 jours) ; **aucune purge des patients inactifs** | Action `purge_conservation` (catégorie, nombre, échéance) ; purge des patients inactifs 6 ans après le dernier passage (réglable), avec garde fiscale et registre (décision titulaire, à valider par le juriste) |
| E7 | **Important** | **Communication au central** non présentée comme une opération du carnet (seulement `sync_lot`) ; destinataires non uniformes | Vue « carnet » qui lit `sync_lot` comme « transmission au sous-traitant » ; colonne `destinataire` (central, organisme, confrère, patient, ANPDP) dans le carnet |
| E8 | **Important** | `journal_audit` **non chaîné**, **sans poste** ; le carnet lui-même (écran « Journal des actions ») est lu sans trace | Chaînage (empreinte comme `journal_acces_distant`) ; colonne `poste` ; action `carnet_consulte` et `carnet_extrait` |
| E9 | **Important** | Central : listes et fiches d'officines, de confrères, des comptes Qarib (signalements, recours, sanctions) et lecture des journaux : non tracées | Appel à `cloud_ecran_journaliser` dans les fonctions de lecture concernées (liste à établir fonction par fonction) |
| E10 | **Important** | Base Qarib : **aucun carnet** (collecte de comptes, consentements, ordonnances, effacements) | Table `journal_operation` en ajout seul, sans téléphone en clair (empreinte HMAC seulement) |
| E11 | Mineur | Création d'un médecin, scan d'ordonnance, création de compte de confrère en lecture : non tracés | Actions `medecin_cree`, `ordonnance_scannee` |
| E12 | Mineur | Tickets et factures PDF réimprimés : non tracés | Action à la réimpression si le document est nominatif [À VÉRIFIER] |
| E13 | Mineur | Chiffrement : pas de chiffrement des colonnes au poste ; au central, lot 9 en fin de plan | Inscrire l'état réel au registre ; carnet : action `chiffrement_*` quand le lot 9 sera fait |
| E14 | Mineur | Pas d'extrait remis à l'ANPDP | Extrait PDF/CSV signé (empreinte), lui-même tracé |

### 8.5 Registre des activités de traitement — prérempli

**Base légale : [À VÉRIFIER par le juriste] pour chaque ligne.** Délégué : **commun, proposé par le syndicat ou l'Ordre** (décision du
2026-12-13) : [nom, coordonnées à compléter].

#### 8.5.1 Officine (responsable du traitement)

Responsable : officine [nom], titulaire [nom], adresse, commune, wilaya [code et nom], téléphone.

| Traitement (finalité) | Personnes | Données | Destinataires | Durée | Mesures de sécurité (constatées) |
|---|---|---|---|---|---|
| Délivrance et suivi des patients | Patients, ayants droit | Identité, date de naissance, téléphone, e-mail, n° d'assuré, organisme, chronique, produits délivrés (**santé**) | Employés selon droits ; central sous pseudonyme (sans nom, téléphone, n° d'assuré, e-mail) | **6 ans après le dernier passage** (réglable), puis purge — **aujourd'hui sans limite (non codé)** | Comptes nominatifs et droits, code comptoir, journal des actions en ajout seul, historique tracé page par page |
| Ordonnances et images | Patients, médecins | Ordonnance, image, prescripteur | Aucun (jamais envoyées au central) ; Qarib : photo chiffrée de bout en bout | Ordonnances de psychotropes : **2 ans au moins** ; autres : [À VÉRIFIER] ; photos Qarib : **7 jours au plus** | Ouvertures tracées ; photos Qarib chiffrées, hors sauvegardes |
| Registre des psychotropes (décret 19-379) | Patients, médecins, porteurs | Identité, adresse et pièce du porteur, produit, quantité | DSP, commission de wilaya, inspection sur demande ; central (porteur retiré, patient sous pseudonyme) | **5 ans au moins** après clôture | Journal chaîné, sceaux, noms masqués pour les employés ; **consultation et export non tracés (E3)** |
| Tiers payant (Chifa, conventions) | Assurés | N° d'assuré, droits, ventes | Organismes de sécurité sociale | **6 ans civils** [À VÉRIFIER : 6 ou 10] | Bordereaux tracés (sauf PDF) |
| Caisse, facturation, fiscal | Patients, clients facturés | Ventes, factures | Administration fiscale sur demande | **6 ans civils** | `journal_vente` chaîné et scellé, export tracé |
| Crédits des patients | Patients | Dettes, règlements, avoirs | Aucun ; central sous pseudonyme | 6 ans civils après solde [À VÉRIFIER] | `credit_mouvement` immuable |
| Avis SMS | Patients ayant consenti | Téléphone, accord | Opérateur téléphonique (modem GSM de l'officine) | Jusqu'au retrait de l'accord | Accord tracé |
| Gestion du personnel et contrôle interne | Employés | Nom, identifiant, droits, connexions, actions | Central (nom, identifiant ; sans mot de passe, téléphone, e-mail) | Journaux : **6 ans civils** | Journaux en ajout seul |
| Échanges entre officines | Confrères | Nom, officine, échanges | Confrères concernés | 6 ans civils [À VÉRIFIER] | Tracé |
| Intervenants techniques | Intervenants | Identité, interventions, connexions à la base | Éditeur | 6 ans civils | Engagement de confidentialité, alerte de connexion hors API |
| Carnet des opérations (art. 41 bis 3) | Employés, patients (par identifiant) | Qui, quand, quoi, motif | ANPDP sur demande | **6 ans au moins** en attendant le texte | Réservé au titulaire et au délégué ; **jamais envoyé en clair au central** |

**Transferts hors d'Algérie** : aucun prévu. **Points à vérifier** : (1) **courriel des commandes aux grossistes** envoyé par le compte de
messagerie réglé par l'officine (`EnvoiEmailMailKit`, `Envois.cs`) : si ce compte est hébergé hors d'Algérie, c'est un transfert
[À VÉRIFIER] ; (2) **copie de secours** dans un dossier choisi par l'officine : s'il est synchronisé avec un stockage en ligne étranger,
c'est un transfert [À VÉRIFIER].

#### 8.5.2 Éditeur (sous-traitant pour le central ; responsable pour Qarib, le réseau, les comptes)

| Traitement | Personnes | Données | Destinataires | Durée | Mesures (constatées) |
|---|---|---|---|---|---|
| Hébergement des données synchronisées (pour le compte des officines) | Patients (pseudonymes), employés, porteurs (pseudonymes) | Ventes, registre, crédits sous pseudonyme ; noms d'employés | L'officine seule | **6 ans civils** ; 6 ans au moins après un départ [À VÉRIFIER] | Certificat client, ajout seul, purge tracée au `journal_securite` ; **chiffrement au repos non fait (lot 9)** |
| Départ d'une officine | Mêmes | Archive | Titulaire | — | Archive chiffrée, mot de passe par courriel, `journal_depart_officine` |
| Comptes des titulaires, de l'éditeur, des intervenants | Utilisateurs du central | Identité, courriel, téléphone, connexions | — | [À VÉRIFIER] | `journal_acces_distant` chaîné, second facteur |
| Réseau de stock et version légère | Officines, titulaires | Stock, demandes, échanges | Officines du groupe | Détail 92 jours, résumés 6 ans | Journal des consultations |
| Qarib (application patient) | Patients | Téléphone chiffré + empreinte, appareils, consentements, ordonnances chiffrées, recours | Officine choisie | Photo 7 jours au plus ; compte fermé après 2 ans sans connexion | Chiffrement du téléphone et des ordonnances ; carnet `journal_operation` (E10, fait le 2026-12-14) |
| Pharmacies de garde, vitrine | Officines, titulaires | Coordonnées professionnelles | Public | Journal d'accès de la vitrine 30 jours | — |

**Transferts hors d'Algérie** : aucun prévu. **Point à vérifier** : la **messagerie du central** (codes, mot de passe de l'archive de
départ) passe par un serveur SMTP réglé par l'éditeur (`TRACODEX_CENTRAL_SMTP_*` ou réglage « Envoi des codes »,
`Pharma.Cloud.Api/Depart/ReglageSmtpBase.cs`) : **l'hébergeur de ce serveur n'est pas fixé par le code** ; s'il est hors d'Algérie,
c'est un transfert [À VÉRIFIER]. Hébergeur du central et de la base Qarib : [À COMPLÉTER, en Algérie]. Aucun service tiers d'envoi
(SMS, notifications) trouvé dans le code du central ni du service patient.

### 8.6 Estimation du futur lot

| Élément | Nombre | Détail |
|---|---|---|
| Actions à ajouter au poste | **≈ 18** | `patient_fiche_ouverte`, `patient_recherche`, `patients_fichier_consulte`, `patient_proches_consultes`, `patient_avoir_consulte`, `droits_chifa_suivi_consulte`, `registre_consulte`, `registre_exporte`, `forcages_psychotropes_consultes`, `credits_consultes`, `suivi_dettes_consulte`, `releve_credit_imprime`, `bordereau_imprime`, `rappel_lot_patients_exportes`, `medecin_cree`, `ordonnance_scannee`, `purge_conservation`, `carnet_consulte` / `carnet_extrait` |
| Actions à ajouter au central | **≈ 10** | lectures des écrans Qarib (5), confrères et version légère (≈ 3), fiches d'officine, lecture des journaux |
| Base Qarib | 1 table, ≈ 6 événements | collecte, consentement, ordonnance reçue, effacement, purge, recours |
| Scripts et tables | **≈ 4 scripts** | poste : colonnes `motif_code`, `poste`, `destinataire`, chaînage de `journal_audit` ; référentiel des motifs ; réglage de conservation des patients + fonction de purge ; central : `motif_code` dans `journal_acces_distant` ; Qarib : `journal_operation` (+ retours arrière et init) |
| Écrans | **≈ 4** | poste : « Carnet des opérations » (lecture, filtres, extrait ANPDP), réglage de conservation des patients, registre des activités généré (PDF) ; central : carnet et registre du sous-traitant |
| Volume | [À VÉRIFIER] | à mesurer avant l'étape 2 : nombre d'ouvertures de fiche et de recherches par jour (une ligne par choix, jamais par frappe) |

### 8.7 Questions pour le titulaire (avec recommandation)

| N° | Question | Recommandation |
|---|---|---|
| T6 | Traiter d'abord les 4 écarts critiques (E1 à E4) dans un premier sous-lot ? | **Oui** : motif par écran + fiche, recherche, fichier, registre et exports nominatifs |
| T7 | Recherche de patient : tracer au **choix** d'un patient (pas à chaque frappe, sans le texte tapé) ? | **Oui** : volume maîtrisé, pas de donnée de recherche gardée |
| T8 | Chaîner `journal_audit` et y ajouter le poste ? | **Oui**, dans le même lot |
| T9 | Purge des patients inactifs : après 6 ans, **anonymiser** la fiche (garder ventes, registre, fiscal sous identifiant) plutôt que supprimer ? | **Anonymiser** : les ventes et le registre doivent rester ; à valider par le juriste |
| T10 | Courriel du central et des commandes : exiger un hébergeur en Algérie ? | **Oui** : l'inscrire au registre et à la notice d'installation après vérification |
| T11 | Base Qarib : ajouter un carnet propre ? | **Oui**, après le lot du poste |

---

## 9. Lot « loi 25-11 » : état au 2026-12-14 (sous-lot 1 et second volet du poste codés, non commités)

Décisions C1 à C6 du 2026-12-13 appliquées. Règles : [regles-metier.md](regles-metier.md) « Carnet des opérations » ; registre prérempli :
[registre-activites-traitement.md](registre-activites-traitement.md) ; scripts officine 252 et 253 (second volet du poste, 2026-12-14) ; script central 139 (second volet central, 2026-12-14) ; second volet (base Qarib,
E10) : script Qarib 009, règles « Carnet de la base Qarib ».

| Écart | État | Ce qui est fait |
|---|---|---|
| E1 motif | **Fait** (poste) | `journal_audit.motif_code` toujours rempli (écran ou déduit de l'action, référentiel de 18 motifs, règle la plus longue) ; `motif_texte` recopié du motif déjà saisi ; affiché dans l'écran Journal des actions. Central : **fait le 2026-12-14** (script central 139 : `journal_acces_distant.motif_code` toujours rempli et chaîné (`acces-v2`), `motif_texte` recopié du motif saisi par l'éditeur ; `journal_securite.motif_code` par déclencheur, sans texte libre ; référentiel de 15 motifs de l'éditeur) |
| E2 fiche, recherche, fichier | **Fait** | `patient_fiche_ouverte`, `patient_choisi` (au choix, sans le texte tapé : C2), `patients_fichier_consulte` (par page, filtres fermés) ; une trace par minute au plus pour un rafraîchissement |
| E3 registre | **Fait** | `registre_consulte` (page d'inscriptions lue) et `forcages_psychotropes_consultes` ; éditions et exports déjà tracés par les lots registre et export (`registre_edition_legale`, `export_donnees` objet `registre`), motif « registre des psychotropes » déduit |
| E4 exports nominatifs | **Fait** | `export_nominatif` : bordereau Chifa PDF, relevé et reçu de crédit, rapport de reprise et rejets ; rappel de lot CSV déjà déclaré par le lot export |
| E5 autres consultations | **Fait** (poste) | Suivi des droits Chifa, fiche de crédit ; script 253 : recherche et fiche de médecin (`medecins_consultes`), liste des patients en crédit (`patients_credit_consultes`), suivi des dettes (`suivi_dettes_consulte`), une trace par page et par minute, jamais le texte tapé. Avoir et proches : lus au choix d'un patient, couverts par `patient_choisi` |
| E6 purges | **Fait** (poste) | Effacement des photos Qarib et, script 253, suppression des lignes effacées depuis 30 jours (`purge_conservation`, catégorie `lignes_ordonnances_qarib`) ; anonymisation des patients inscrite (`patients_anonymises`) |
| E7 transmission au central | **Fait** (poste, script 253) | Lots `sync_lot` lus dans l'écran du carnet comme « transmission au sous-traitant » (aucune ligne au journal par lot) ; destinataire de chaque action (interne, central, organisme, confrère, patient, ANPDP) déduit à la lecture (`journal_destinataire_deduit`), jamais stocké |
| E8 chaînage, poste, carnet consulté | **Fait** | Chaînage SHA-256 différé (`journal_audit_chaine`, chaque minute et chaque nuit), vérification nocturne avec alerte urgente ; poste inscrit quand l'API le connaît ; `journal_actions_consulte`. Sceau HMAC du carnet : non fait |
| E9 central | **Fait** (2026-12-14, script central 139) | 19 lectures tracées (officines légères : liste, fiche, demandes d'inscription, passages ; confrères : relations, échanges, fiche d'échange, balance, demandes reçues et envoyées ; réseau : membres, plaintes, signalements, dossiers et fautes graves ; Qarib : signalements, recours, sanctions) et les 3 écrans du journal (« Mon journal », journal d'une officine, journal de sécurité) ; une trace par page et par minute, jamais le texte tapé ; liste fonction par fonction : regles-metier.md « Carnet du serveur central ». Reste : nom de la rubrique lue dans la fiche d'une officine (notée « ouverture de l'officine ») |
| E10 base Qarib (C6, T11) | **Fait** (2026-12-14, script Qarib 009) | `journal_operation` en ajout seul (rôle applicatif : insertion seule ; déclencheur refusant modification, suppression hors purge et TRUNCATE), écrit par des déclencheurs de la base : comptes (création, activation, suspension, clôture, rétablissement, effacement), consentements (acceptation avec empreinte du texte, retrait), ordonnances (dépôt et officines destinataires, transmission au central, photos effacées, effacement), premières demandes Tracodex (lien, champs, dépôt, effacement), effacements automatiques (origine « entretien » et motif) ; patient par pseudonyme et empreinte HMAC du numéro seulement ; origine et motif précisés par le service ; purge désactivée par défaut, durée proposée 6 ans (6 à 30). Non fait : chaînage ou sceau, extrait pour l'autorité, consultations du patient, appareils, sessions, messages, recours |
| E11, E12 | **Fait** (poste, script 253) | `medecin_cree`, `ordonnance_scannee` ; chaque édition d'un ticket nominatif ou d'une facture client inscrite (`export_nominatif` type `ticket` ou `facture_client`, réimpression signalée). Création de compte de confrère en lecture : au central, hors de ce lot |
| E13 | Inscrit au registre | Chiffrement des colonnes non fait (état réel porté au registre) |
| E14 extrait ANPDP | **Fait** (poste, script 253) | Réglages › Protection des données › Carnet des opérations (droit `protection.donnees`, titulaire par défaut) : journal et transmissions, filtres, pagination ; extrait PDF ou CSV (période d'un an au plus, sans les détails), empreinte SHA-256 affichée, extrait inscrit (`carnet_extrait`). Non fait : sceau HMAC de l'extrait |
| C5 messagerie hors d'Algérie | **Partiel** | Mention au registre des traitements (« à vérifier ») ; central : avertissement sans blocage dans l'écran « Envoi des codes » (fait le 2026-12-14 : grand fournisseur étranger ou hébergeur non connu ; « .dz » : vérifier) ; poste : **fait** (script 253) : avertissement sans blocage sous le serveur SMTP de Réglages › Notifications (nom hors « .dz » : non connu pour être hébergé en Algérie ; « .dz » : à confirmer) |
| Registre des traitements | **Document** | `registre-activites-traitement.md` (officine et éditeur) ; édition PDF par le logiciel non faite |
| Violations de données | **Fait** (poste, script 253) | Inventaire en ajout seul (Réglages › Protection des données › Violations de données) : découverte, nature, données et personnes touchées, mesures, suites (notification ANPDP, information des personnes, mesure, clôture) ; échéance de 5 jours calculée, pastille rouge ou orange dans la barre d'état. Délais du registre (éditeur → officine 24 h : au central, non fait) |
