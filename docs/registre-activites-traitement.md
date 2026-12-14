# Registre des activités de traitement (loi 18-07 art. 41 bis 2, rédaction de la loi 25-11)

> Version 1, 2026-12-14 (lot « loi 25-11 »). **Modèle prérempli** par l'éditeur à partir de ce que fait réellement Tracodex (constaté
> dans le code et les scripts, voir [etude-carnet-registre-loi-25-11.md](etude-carnet-registre-loi-25-11.md) § 8 et
> [regles-metier.md](regles-metier.md) « Carnet des opérations ») ; à compléter, dater et signer par le titulaire (registre de
> l'officine) et par l'éditeur (registre du sous-traitant). Le texte permet la forme papier ou électronique ; il est remis à l'ANPDP sur
> sa demande. **Fondement juridique de chaque traitement : [À COMPLÉTER PAR LE JURISTE].** Ce qui n'a pas été vérifié est marqué
> **[À VÉRIFIER]**. Édition par le logiciel (PDF prérempli depuis les réglages) : **non faite** (voir
> [reste-a-faire-synthese.md](reste-a-faire-synthese.md)).

## 1. Registre de l'officine (responsable du traitement)

**Responsable du traitement** : officine [nom], titulaire [nom], adresse [adresse], commune [commune], wilaya [code et nom], téléphone
[téléphone], courriel [courriel].
**Délégué à la protection des données** : délégué commun proposé par le syndicat ou l'Ordre (décision du titulaire du 2026-12-13) :
[nom, coordonnées] ; coordonnées communiquées à l'ANPDP le [date].

| Traitement (finalité) | Personnes | Données | Destinataires | Durée de conservation | Mesures de sécurité (constatées) |
|---|---|---|---|---|---|
| Délivrance et suivi des patients | Patients, ayants droit | Identité, date de naissance, téléphone, courriel, n° d'assuré, organisme, maladie chronique, produits délivrés (**données de santé**) | Employés selon leurs droits ; serveur central de l'éditeur sous pseudonyme (sans nom, téléphone, n° d'assuré, courriel) | Anonymisation après 6 ans sans passage (réglable, **désactivée par défaut**, à valider par le juriste) ; sinon sans limite | Comptes nominatifs et droits, code comptoir ; carnet des opérations : ouverture de fiche, choix d'un patient, fichier des patients, historique tracés avec motif |
| Ordonnances et images | Patients, médecins | Ordonnance, image, prescripteur | Aucun (jamais envoyées au central) ; Qarib : photo chiffrée de bout en bout | Ordonnance de psychotrope : 2 ans au moins (décret 19-379 art. 34) ; autres : [À VÉRIFIER] ; photos Qarib : 7 jours au plus, effacement inscrit au carnet | Ouvertures tracées ; photos Qarib chiffrées, hors sauvegardes |
| Registre des psychotropes (décret 19-379) | Patients, médecins, porteurs | Identité, adresse et pièce du porteur, produit, quantité | DSP, commission de wilaya, inspection sur demande ; central (porteur retiré, patient sous pseudonyme) | 5 ans au moins après clôture | Journal chaîné et scellé ; noms masqués pour les employés ; consultation, éditions et exports tracés |
| Tiers payant (Chifa, conventions) | Assurés | N° d'assuré, droits, ventes | Organismes de sécurité sociale | Pièces fiscales : 10 ans (CPF art. 64, LF 2025) | Bordereaux tracés, bordereau PDF tracé comme export nominatif |
| Caisse, facturation, obligations fiscales | Patients, clients facturés | Ventes, factures | Administration fiscale sur demande | 10 ans (CPF art. 64, LF 2025) | Journal des ventes chaîné et scellé, export tracé |
| Crédits des patients | Patients | Dettes, règlements, avoirs | Aucun ; central sous pseudonyme | [À VÉRIFIER] (après solde) | Mouvements immuables ; fiche de crédit lue, relevé et reçu tracés |
| Avis aux patients (SMS) | Patients ayant consenti | Téléphone, accord | Opérateur téléphonique (modem GSM de l'officine) | Jusqu'au retrait de l'accord | Accord tracé |
| Commandes aux grossistes par courriel | Employés (expéditeur) | Bon de commande (aucune donnée de patient) | Grossiste ; **serveur de messagerie choisi par l'officine** | [À VÉRIFIER] | Hébergement du serveur de messagerie : **[À VÉRIFIER : en Algérie ?]** (sinon transfert hors d'Algérie) ; Réglages › Notifications avertit, sans bloquer, quand le serveur réglé n'est pas connu pour être en Algérie (script 253, 2026-12-14) |
| Gestion du personnel et contrôle interne | Employés | Nom, identifiant, droits, connexions, actions, poste | Central (nom, identifiant ; sans mot de passe, téléphone, courriel ; sans motif ni poste) | Journaux : 6 ans au moins [À VÉRIFIER] | Journaux en ajout seul ; journal des actions chaîné (script 252) |
| Échanges entre officines | Confrères | Nom, officine, échanges | Confrères concernés | [À VÉRIFIER] | Tracé |
| Intervenants techniques | Intervenants | Identité, interventions, connexions à la base | Éditeur | [À VÉRIFIER] | Compte Windows temporaire, alerte de connexion hors de l'API |
| Carnet des opérations (art. 41 bis 3) | Employés, patients (par identifiant) | Qui, quand, quoi, motif, poste | ANPDP sur demande (extrait PDF ou CSV, empreinte SHA-256, extrait lui-même inscrit) | 6 ans au moins en attendant le texte d'application [À VÉRIFIER] | Droit « protection des données » (titulaire par défaut) ; chaîné ; jamais envoyé au central avec son motif, son poste ni ses détails ; transmissions au central présentées comme transmissions au sous-traitant ; destinataire de chaque action (script 253) |

**Transferts hors d'Algérie** : aucun prévu par le logiciel. **À vérifier par le titulaire** : (1) l'hébergeur du compte de messagerie
utilisé pour les commandes et les notifications ; (2) le dossier de la copie de secours (un dossier synchronisé avec un stockage en ligne
étranger serait un transfert).

**Mesures générales** : sauvegardes chiffrées (clé publique sur le serveur, clé privée chez le titulaire) ; export protégé par la
ressaisie du mot de passe ; journaux en ajout seul ; pseudonymisation avant envoi au central ; séparation des rôles PostgreSQL
(script 111b, à passer par l'administrateur) [À VÉRIFIER : faite ?].

Date : [date] — Signature du titulaire : [signature]

## 2. Registre de l'éditeur

### 2.1 Sous-traitant (pour le compte des officines)

**Sous-traitant** : [raison sociale], [adresse], RC [n°], NIF [n°] ; contact protection des données : [À COMPLÉTER].

| Catégorie de traitement pour le compte des officines | Données | Durée | Mesures (constatées) |
|---|---|---|---|
| Réception et conservation des données synchronisées | Ventes, registre, crédits sous pseudonyme ; noms et identifiants des employés | 10 années civiles au moins (aucune purge avant) | Certificat client, jeton court lié au certificat, séparation des officines en base (RLS), ajout seul, purge notée au journal de sécurité ; **chiffrement au repos au central : non fait (lot 9)** |
| Contrôle d'intégrité | Empreintes et sceaux | Même durée | Ancres des journaux chaînés |
| Consultation par le titulaire à distance | Données de son officine | — | Second facteur, journal des accès chaîné |
| Export et archive au départ d'une officine | Toutes ses données | Archive remise au titulaire | Archive chiffrée, mot de passe par courriel, journal du départ |

**Sous-traitants ultérieurs** : hébergeur du central et de la base Qarib : [À COMPLÉTER, en Algérie] ; fournisseur de courriel du
central : [À COMPLÉTER : en Algérie ?] ; intervenants agréés.

### 2.2 Responsable (traitements propres de l'éditeur)

| Traitement | Personnes | Données | Destinataires | Durée | Mesures |
|---|---|---|---|---|---|
| Réseau d'officines | Officines, titulaires | Stock consulté, demandes | Officines du groupe | Détail 92 jours, résumés 6 ans | Journal des consultations |
| Comptes des titulaires, de l'éditeur, des intervenants | Utilisateurs du central | Identité, courriel, téléphone, connexions | — | [À VÉRIFIER] | Journal des accès chaîné, second facteur ; carnet des opérations du central (script central 139) : motif de chaque ligne déduit de l'événement et chaîné, motif saisi par l'éditeur recopié, lectures des données de confrères, d'officines légères, de comptes Qarib et des journaux tracées (une par page et par minute, sans texte tapé) |
| Qarib (application patient) | Patients | Téléphone chiffré et empreinte, appareils, consentements, ordonnances chiffrées, recours | Officine choisie ; central (relais, sous pseudonyme) ; éditeur (premières demandes) | Photo 7 jours au plus ; compte fermé après 2 ans sans connexion ; carnet des opérations : 6 ans proposés, purge désactivée tant que la durée n'est pas validée [À VÉRIFIER par le juriste] | Chiffrement du téléphone et des ordonnances ; carnet des opérations propre (`journal_operation`, script Qarib 009 : ajout seul, écrit par la base, empreinte HMAC du numéro seulement, lecture par l'administrateur seulement) |
| Pharmacies de garde, vitrine | Officines, titulaires | Coordonnées professionnelles | Public | Journal d'accès de la vitrine 30 jours | — |
| Envoi de codes et de mots de passe d'archive | Titulaires | Courriel | Serveur de messagerie du central | — | **Hébergement à vérifier** (transfert hors d'Algérie s'il est à l'étranger) ; l'écran « Envoi des codes » avertit, sans bloquer, quand le serveur réglé n'est pas connu pour être en Algérie (2026-12-14) |

Date : [date] — Signature de l'éditeur : [signature]

## 3. Violations de données : délais retenus (décision du 2026-12-13)

- L'officine (responsable du traitement) prévient l'**ANPDP sous 5 jours au plus** après la découverte d'une violation [À VÉRIFIER par
  le juriste : délai exact du texte].
- L'éditeur (sous-traitant) prévient l'**officine sous 24 heures** (à écrire au contrat).
- Chaque violation est inscrite à l'inventaire des violations (date de découverte, nature, données et personnes concernées,
  conséquences, mesures, dates de signalement). **Saisie dans le logiciel au poste (script 253, 2026-12-14)** : Réglages › Protection
  des données › Violations de données, en ajout seul ; échéance de notification calculée (jour de la découverte + 5 jours calendaires),
  pastille dans la barre d'état et bandeau en cas de retard ; suites inscrites (notification ANPDP avec référence, information des
  personnes, mesures, clôture). Le signalement de l'éditeur à l'officine (24 h) n'est pas encore outillé au central.
