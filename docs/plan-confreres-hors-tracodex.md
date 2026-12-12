# Plan H2 : échanges avec les pharmacies hors Tracodex (lot 6)

> **État : plan seulement.** Aucun code, aucun script, aucune base touchée. Écrit le 2026-12-11 sur le « go lot 6 » du titulaire.
> Besoin (décision du 2026-12-09, point 3 « Pharmacies hors Tracodex ») : **H2** = module complet pour les pharmacies hors Tracodex dans
> les échanges entre officines : inscription par l'éditeur, accès au site du central, réponses manuelles.
> Les constats viennent d'une lecture du code et des documents le 2026-12-11 (chemins cités). Ce qui n'est pas constaté est noté
> **INCONNU** ou posé en question (section 6). Aucun code avant les réponses aux questions et le « go » de chaque sous-lot.
>
> **Décision du titulaire du 2026-12-11 (« go all H2 »)** : les 17 recommandations de la section 6 (Q1 à Q17) sont **validées telles
> quelles**, les baisses de sécurité **BH1 à BH4 sont acceptées avec leurs compensations**, et **tous les sous-lots H2 ont le go**
> (ordre conseillé : H2-1, H2-2, H2-3, H2-4, H2-0, H2-5, H2-6, H2-7). Codage après le commit des lots 3, 4 et 5. Restent hors du code,
> avant tout usage réel : hébergement du central (R4), avis du juriste (Q11, Q13), déclaration ANPDP (BH4).

## 1. Constat et inconnu

### 1.1 Ce qui existe (constaté)

**Côté officine équipée (poste)**

| Point | Constat | Où |
|---|---|---|
| Registre des échanges (H1) | Fiche `confrere` équipée de Tracodex ou non ; échanges donnés et reçus, ajout seul, n° `ECH-AAAA-NNNNN` ; règlements en argent ; solde par confrère ; jamais envoyé au central | `database/migration/officine/222_echanges_entre_officines.sql` ; `regles-metier.md` « Échanges entre officines » |
| Demande à un confrère | Depuis la Caisse, 24 heures, n° `DEM-AAAA-NNNNN`, patient qui attend ou revient, arrivée par échange reçu ou achat | `223_demandes_confrere.sql` ; `src/Pharma.Application/Stock/DemandesConfrere.cs` |
| Psychotropes | Refusés dans une demande tant que le titulaire ne les a pas permis (`SousRegistre` et réglage E3) ; permis : registre des psychotropes et décharge (décret 19-379, art. 29) | `DemandesConfrere.cs` (ligne 188) ; `222_…sql` |
| Fiche reliée | `confrere.officine_reseau` : fiche reliée à une officine **du groupe du titulaire** ; fiche non reliée = circuit local (appel, saisie à la main, bon) | `225_demandes_confrere_reseau.sql` |
| Relève | Toutes les 15 s, envois puis file du central ; pastille « Confrères », son, Demandes reçues, remise par échange donné, réception pré-remplie | `src/Pharma.Api/Taches/ReleveConfreresTache.cs` ; `regles-metier.md` « Demande à une officine du groupe… » |
| Bon d'échange et décharge | PDF A4 en deux exemplaires, signatures et cachets des deux officines | `src/Pharma.Infrastructure/Impression/DocumentsPdf.BonEchange.cs` |

**Côté central**

| Point | Constat | Où |
|---|---|---|
| Boîte aux lettres des demandes | Table `demande_officine` : états `envoyee → acceptee / refusee / annulee / expiree`, puis `remise → recue` ; 24 h ; 30 demandes par jour, 20 ouvertes vers une même officine ; aucune donnée du patient ; demandes closes effacées après **90 jours** | `database/migration/cloud/109_demandes_entre_officines.sql` |
| Contrôles des lignes | Produit (texte, 120 car.), n° d'enregistrement, code-barres, 1 à 999 boîtes ; réponse 0 à la quantité demandée ; remise : chaque ligne accordée remise en entier, lot et péremption future | `109_…sql`, fonctions `cloud_confrere_lignes`, `cloud_confrere_accordees`, `cloud_confrere_remise` |
| Psychotropes au central | **Aucun contrôle** dans le 109 : le contrôle est fait par le poste | `109_…sql` |
| Périmètre | Seulement le **groupe du titulaire** (même compte titulaire sur les deux officines, groupe confirmé depuis le poste des deux côtés) ; autres officines refusées `indisponible_rs4` (interrupteur RS4 coupé) ou `hors_groupe` | `109_…sql` ; `060_reseau_groupe_confirme_faute_grave.sql` (`cloud_reseau_groupe_officines`) |
| Accès | Fonctions `cloud_poste_confrere_*` : **certificat du poste seul** ; routes `/api/v1/confreres/*` | `src/Pharma.Cloud.Api/Confreres/ConfreresRoutes.cs`, `ConfreresPoste.cs` |
| Nom et téléphone de l'autre officine | Lus dans `reseau_officine` (rempli par la synchronisation), sinon le libellé de `officine` | `109_…sql`, `cloud_poste_confrere_file` |

**Version légère au central (étape 1 et mise à niveau, faites)**

| Point | Constat | Où |
|---|---|---|
| Officine « légère » | `officine.type = 'legere'` : ni code d'activation, ni certificat, ni code de rattachement (déclencheurs) ; un seul compte, celui du titulaire, droit `consulter` seul | `110_version_legere_socle.sql` |
| Inscription | Par l'**éditeur seul** : n° d'agrément (unique), case « rappel au numéro officiel », fiche (nom, adresse, téléphone, wilaya, commune), compte du titulaire, motif, code « legere » ; mot de passe provisoire montré une fois | `110_…sql` (`cloud_ecran_legere_creer`), `111_…sql` ; écran `/legeres/nouvelle` |
| Première demande d'adhésion | Lien sécurisé envoyé par l'éditeur, photo de l'agrément chiffrée, décision de l'éditeur ; **ne sert qu'après l'ouverture du site public** (R1, R4, R7, décision du 2026-12-10) ; la création à la main reste possible | `113_…sql`, `117_…sql`, `119_…sql` ; `ecrans-central.md` « Demandes d'adhésion » |
| Service « Échanges entre confrères » | Interrupteur `echanges` (général et par officine, fermés par défaut) ; fonction `cloud_legere_service_ouvert` prête | `110_…sql` |
| Service codé ? | **Non** : aucune fonction n'appelle encore `cloud_legere_service_ouvert` (recherche du 2026-12-11) | `database/migration/cloud/*.sql` |
| Droit « reseaux » de la légère | Décidé (voie A, 2026-12-09) mais **non codé** : la création ne donne que `consulter` | `version-legere-etude.md` § 4 bis ; `110_…sql` ligne 229 |
| Écrans du titulaire léger | « Fiche et services » en lecture ; une seule écriture : demande de démonstration (code « passage ») | `112_…sql`, `115_…sql` |
| Courriels | Envoi existant (réglage « Envoi des codes ») ; courriel au titulaire léger à chaque changement de l'éditeur | `src/Pharma.Cloud.Web/Points/AvisLegere.cs` |
| Passage au logiciel complet | Sur place, **même identifiant d'officine** : tout ce qui est rattaché à l'officine reste (MN1, MN2) ; MN3 (reprise des échanges légers) en attente « tant que les échanges légers ne sont pas codés » | `116_…sql`, `118_…sql` ; `version-legere-etude.md` § 9 bis |
| Écrans du central | Rendu côté serveur sans mode interactif (`MapRazorComponents`, aucun `AddInteractive…`) ; CSP `script-src 'self'` ; **aucun envoi en direct** (ni SignalR, ni flux d'événements) | `src/Pharma.Cloud.Web/ServeurEcrans.cs` |
| PDF au central | **Aucune** bibliothèque PDF dans `Pharma.Cloud.Web` ni `Pharma.Cloud.Api` (seul `Pharma.Infrastructure` a PDFsharp-MigraDoc) | fichiers `.csproj` |
| Référentiel des produits au central | Le fichier officiel de la nomenclature est gardé **brut** (`referentiel_fichier`) pour l'envoyer aux officines ; **aucune table de produits ni classement psychotrope** au central (constat du 2026-12-11 avant H2-0 ; depuis H2-0, script central 125 : `referentiel_produit`). Le classement psychotrope se fait au poste, par la DCI (arrêté du 11 août 2021) | `015_nomenclature_vers_officines.sql` ; officine `023_nomenclature.sql` |
| Second facteur | Code à chaque connexion et à chaque action sensible ; verrouillage ; déconnexion après inactivité (titulaire 30 min par défaut) | `securite-et-droits.md` « Comptes distants… » |

### 1.2 Ce que la version légère couvre déjà pour H2

La version légère est le **support naturel de H2** (`version-legere-etude.md` § 4 ter). Réutilisable tel quel :
- l'inscription par l'éditeur (vérification, agrément, rappel au numéro officiel, compte du titulaire, courriel) ;
- le compte et l'accès au site du central (second facteur, verrouillage, inactivité, rôles étanches) ;
- l'interrupteur « Échanges entre confrères » à deux niveaux ;
- la boîte aux lettres `demande_officine` et ses contrôles (lignes, réponse, remise, 24 h, limites) ;
- le passage sur place au logiciel complet (même identifiant : les demandes et relations restent attachées) ;
- les courriels au titulaire léger ;
- les décisions déjà prises le 2026-12-09 : la légère **reçoit, répond et envoie** ; canal hors portail = **courriel seulement** ; **psychotropes exclus** dans les deux sens ; alerte **à l'écran avec un son** en plus du courriel.

### 1.3 Ce qui manque (constaté)

1. **Périmètre** : une officine légère ne peut pas être dans le groupe d'une officine équipée (compte titulaire différent, confirmation par le poste). Les réseaux par défaut et d'entraide sont coupés (RS4). Aujourd'hui, **aucune voie** ne permet à une équipée d'envoyer une demande à une légère.
2. **Fonctions du portail** pour la légère : lire, répondre, remettre, envoyer, confirmer une réception (seules existent les fonctions du poste, par certificat).
3. **Nom, téléphone et wilaya** d'une officine légère dans la file : lus dans `reseau_officine`, vide pour une légère (sa fiche est dans `officine_legere`).
4. **Registre et solde côté légère** : rien au central ; les demandes closes sont effacées après 90 jours, trop court pour un solde.
5. **Contrôle des psychotropes au central** : absent ; pas de référentiel de produits au central pour choisir un produit « jamais en texte libre » (menace S3 de l'étude).
6. **Alerte en direct sur le portail** : aucun mécanisme.
7. **Décharge imprimable au central** : aucune.
8. **Reprise au passage** (MN3) : à faire.
9. **Règlements en argent** entre équipée et légère : le règlement de l'équipée reste dans sa base ; le central ne le voit pas.

### 1.4 Inconnu

- Hébergement du central en production (R4) : **inconnu**. Sans lui, H2 ne sert à personne en vrai.
- Cadre légal de la cession de médicaments non psychotropes entre officines (R2) : aucun texte trouvé ; avis du CNOP conseillé (`regles-metier.md`, E5).
- Version légère gratuite ou payante : **décision du titulaire non prise** (`version-legere-etude.md` § 7).
- Prix de référence d'un produit dans le fichier de la nomenclature, utilisable pour valoriser un échange au central : **non vérifié**.
- Conservation légale des échanges hors psychotropes : **inconnue** (5 ans seulement pour le registre informatisé des psychotropes, art. 32).
- Nombre de pharmacies hors Tracodex qui accepteraient un compte : **inconnu**.

## 2. Parcours proposé

Principe : une pharmacie hors Tracodex qui veut répondre en ligne devient une **officine légère** avec le service « Échanges entre
confrères » ouvert. Une pharmacie qui ne veut pas de compte garde le **circuit local H1** (appel, saisie à la main, bon), sans changement.

### 2.1 Inscription par l'éditeur

- **Qui** : l'éditeur seul (constaté). Déclencheurs possibles : demande de la pharmacie (lien sécurisé, après l'ouverture du site public),
  appel de la pharmacie, ou **invitation** depuis le poste d'une officine équipée (Q9).
- **Pièces** : n° d'agrément et photo de l'agrément (décision du 2026-12-10), rappel au **numéro officiel** de l'officine (case
  obligatoire), adresse de courriel prouvée (lien) ou saisie par l'éditeur (création à la main).
- **Vérification** : un n° d'agrément ne sert qu'à une officine (doublon refusé, constaté) ; la wilaya s'affiche **toujours avec son
  nom** (« 16 · Alger »), à l'écran, dans les courriels et sur la décharge.
- **Après la création** : l'éditeur ouvre le service « Échanges entre confrères » pour cette officine (interrupteur par officine,
  motif, code) ; le titulaire reçoit le courriel de changement (existant).
- **Conditions d'usage** : à la première ouverture du service, le titulaire léger accepte un court texte « Conditions des échanges entre
  confrères » (version notée, comme la charte des réseaux). Texte à faire valider par le juriste (Q11).

### 2.2 Mise en relation avec une officine équipée (nouveau)

Le périmètre « groupe » ne convient pas. Proposition (Q1) : une **relation entre deux officines**, acceptée des deux côtés.
1. Sur le poste de l'officine équipée, dans Échanges › Confrères, fiche du confrère : « Relier à une officine légère ». Saisie du
   **n° d'agrément** du confrère (que l'on a au téléphone ou sur son bon) ; le central répond seulement « demande de mise en relation
   envoyée » ou « non trouvée » (même message si l'officine n'existe pas, n'est pas légère ou n'a pas le service : aucune énumération).
2. Le titulaire léger voit sur le portail « Mises en relation à accepter » : nom, wilaya avec son nom, commune, téléphone officiel de
   l'officine équipée. Il **accepte** (code de second facteur) ou refuse.
3. Acceptée : la fiche du poste est reliée ; les demandes passent par le central. Chacun peut **retirer** la relation (journal ;
   demandes ouvertes annulées avec la raison « relation retirée »).
4. Aucun annuaire : une équipée ne voit jamais la liste des officines légères.

### 2.3 Réception d'une demande par la légère

- La demande de l'équipée part comme aujourd'hui (Caisse, motif « Demandé à un confrère ») ; le poste **refuse tout psychotrope**
  vers une fiche reliée à une légère, quel que soit le réglage E3 (décision du 2026-12-09).
- Le central vérifie : relation acceptée, service « échanges » ouvert pour la légère (`cloud_legere_service_ouvert`), limites.
- **Alerte** chez la légère :
  - **courriel** : « Nouvelle demande d'un confrère », nom de l'officine qui demande, échéance, lien vers le portail ; **aucun produit,
    aucune donnée du patient** (S8) ;
  - **portail ouvert** : bandeau, compteur dans l'onglet et **son** à chaque nouvelle demande. Technique proposée : petit script servi
    par le central (`script-src 'self'`) qui lit un compteur toutes les 20 à 30 secondes. Limites connues : le son ne part qu'après un
    premier clic ; rien si la page est fermée (le courriel sert de secours) ;
  - **rappel** par courriel avant l'échéance (Q6).
- Ce que la légère voit : officine qui demande (nom, wilaya avec son nom, commune, téléphone), n° DEM, produits (nom, n°
  d'enregistrement, code-barres), quantités, patient qui attend ou revient, **nom de l'employé** qui demande (décision du lot 2c, à
  confirmer pour la légère : Q5), échéance.
- Ce qu'elle ne voit **jamais** : aucune donnée du patient, **jamais le stock** de l'équipée, ni ses prix, ni ses autres confrères.

### 2.4 Réponse manuelle

- **Accepter tout ou partie** : boîtes accordées par ligne, de 0 à la quantité demandée, au moins une boîte (règle existante).
- **Refuser** : raison obligatoire, choisie dans une liste fixe du central (« produit indisponible », « quantité insuffisante »,
  « péremption trop courte », « hors horaires », « Autre » avec texte de 3 à 200 caractères). La liste est proposée ; Q7.
- **Sans réponse** : la demande expire à 24 h (existant).
- La réponse revient au poste de l'équipée par la relève, comme la réponse d'un confrère du groupe (aucun changement au poste).

### 2.5 Remise

- **La légère remet** : elle saisit pour chaque ligne accordée le n° de lot, la péremption et les boîtes, lus sur les boîtes ou dans son
  propre logiciel. Contrôles existants (`cloud_confrere_remise`). L'équipée reçoit la réception **pré-remplie** ; ses employés
  vérifient les boîtes (« la boîte fait foi », existant).
- **L'équipée remet** à la légère (demande envoyée par la légère, section 2.7) : comme aujourd'hui, échange donné au poste ; la légère
  voit « remis, lots annoncés » et confirme « reçu » sur le portail.
- Aucun stock ne bouge chez la légère : son stock est dans son autre logiciel.

### 2.6 Échange donné et reçu des deux côtés, balance, décharge

- **Côté équipée** : rien ne change (registre local, solde, règlements, décharge PDF).
- **Côté légère** : nouveau **registre des échanges au central**, une ligne par échange remis et reçu : date, confrère, sens (donné ou
  reçu), produits, lots, boîtes, **valeur** (Q3), n° DEM, n° ECH de l'équipée si connu.
- **Balance** sur le portail : par confrère, au jour, au mois, sur une période ; « X vous doit » / « Vous devez à X » ; historique avec
  le solde après chaque ligne (mêmes règles d'affichage que le poste : valeur signée, wilaya avec son nom).
- **Règlements en argent** (Q4) : déclarés par l'un, confirmés par l'autre. L'équipée annonce son règlement au central quand la fiche
  est reliée ; la légère le confirme ou le conteste. L'inverse aussi. Seuls les règlements confirmés entrent dans le solde ; les autres
  sont montrés à part.
- **Échanges hors demande** (don spontané entre une équipée et une légère reliée) : annoncés au central par le poste, confirmés par la
  légère (Q4).
- **Décharge** : l'équipée imprime le bon en deux exemplaires, comme aujourd'hui (signatures et cachets des deux officines). Le portail
  offre une **page imprimable** de chaque échange pour la légère (pas de bibliothèque PDF au central ; Q8).

### 2.7 Envoi de demandes par la légère

- Décision du 2026-12-09 : la légère **envoie aussi**. Elle choisit le confrère parmi ses relations acceptées, les produits **dans un
  référentiel** (jamais en texte libre, S3), les quantités, « patient qui attend ou revient ».
- Le central refuse tout psychotrope (classement du référentiel) ; le poste de l'équipée refuse aussi à la réception (double contrôle,
  son catalogue connaît `liste_psychotrope`).
- Prérequis : un **référentiel des produits au central** avec le classement psychotrope (sous-lot H2-0). Tant qu'il manque, la légère
  reçoit et répond seulement.
- Plafond mensuel d'envoi pour la légère : proposition § 8 bis point 14 de l'étude, non décidée (Q10). Limites actuelles conservées
  (30 par jour, 20 ouvertes vers une même officine).

### 2.8 Psychotropes

- Décret exécutif 19-379 du 31 décembre 2019, art. 29 : échange par **décharge** qui précise la nature et la quantité, notifiée à la
  commission de wilaya (aux deux si les wilayas diffèrent) ; art. 30 et 32 : registres.
- Une légère n'a pas de registre des psychotropes dans Tracodex : d'où la décision **psychotropes exclus** dans les deux sens.
- Contrôles : poste de l'équipée (refus à la création de la demande vers une légère, refus à la remise, refus à la réception d'une
  demande de la légère) ; central (référentiel, H2-0). Entre une équipée et une pharmacie **sans compte**, le circuit local H1 avec
  décharge reste seul possible (existant).

### 2.9 Passage au logiciel complet ou léger

- **Hors Tracodex → légère** : la fiche H1 du poste de l'équipée reste ; elle est reliée par la mise en relation (2.2). L'historique
  local de l'équipée ne change pas.
- **Légère → logiciel complet** (MN1, MN2 faits) : même identifiant au central, donc relations et demandes restent attachées. **MN3**
  à coder : à l'activation, le poste reçoit du central le registre de la légère et crée, pour chaque relation, une fiche confrère
  reliée, un **solde d'ouverture** et un **historique en lecture** (Q12). Les échanges passés ne créent **aucun mouvement de stock**
  (le stock vient de la reprise de l'ancien logiciel).
- Chez les équipées reliées : rien à faire, la fiche reste reliée ; la demande arrive désormais au poste de l'ancienne légère.
- La réponse des questions fréquentes (script central 115) peut alors dire « échanges et soldes repris ».

## 3. Sécurité et données

### 3.1 Menaces et contrôles

| N° | Menace | Contrôle prévu |
|---|---|---|
| H-S1 | Fausse pharmacie inscrite pour obtenir des produits | Inscription de l'éditeur seul (agrément, rappel au numéro officiel : existant, S1) ; mise en relation acceptée par l'équipée qui connaît son confrère |
| H-S2 | Compte du titulaire léger volé | Second facteur à chaque connexion (existant) ; code aussi pour accepter une relation, remettre, déclarer ou confirmer un règlement (Q2) ; courriel au titulaire après chaque remise et règlement |
| H-S3 | Psychotrope échangé avec une légère | Refus par le poste (création, remise, réception) et par le central (référentiel H2-0) ; jamais de texte libre pour les produits de la légère |
| H-S4 | Énumération des officines légères | Aucun annuaire ; recherche par n° d'agrément exact ; même réponse dans tous les cas d'échec ; débit limité |
| H-S5 | Inondation de demandes ou de mises en relation | Limites existantes (30 par jour, 20 ouvertes) ; limite de mises en relation par jour (à fixer au code) ; débit des routes |
| H-S6 | Service coupé mais encore utilisable | `cloud_legere_service_ouvert` appelé dans **chaque** fonction du service, pas seulement à l'écran ; test de refus pour chacune |
| H-S7 | Valeur gonflée pour fausser un solde | Valeur montrée à l'autre officine, contestation possible ; lignes contestées à part dans le solde (Q3) |
| H-S8 | Données saisies à la main par la légère (lots, péremptions) reprises au poste | Pré-remplissage seulement ; l'employé de l'équipée vérifie les boîtes (existant) ; contrôles de forme du central |
| H-S9 | Script injecté par un nom de produit ou une raison | Caractères `<>` et de contrôle refusés (existant, 109 et 119) ; affichage encodé ; CSP inchangée |
| H-S10 | Données de santé dans les courriels | Aucun produit, aucune donnée du patient : nom de l'officine, échéance, lien |
| H-S11 | L'éditeur lit le contenu des échanges | Règle n° 4 conservée : l'éditeur voit des nombres (demandes, relations), **jamais** les produits, valeurs ni soldes |

### 3.2 Baisses de sécurité à signaler (règle du titulaire du 2026-12-10)

| N° | Ce qui baisse | Compensation proposée | Décision |
|---|---|---|---|
| BH1 | Le compte du titulaire léger **écrit** des données d'échange (réponses, remises, règlements) sans poste derrière ; aujourd'hui sa seule écriture est la demande de démonstration | Second facteur, codes par action sensible (Q2), courriel après chaque remise et règlement, journal | À décider (Q2) |
| BH2 | Un nouveau périmètre de demandes **hors du groupe** (relation acceptée), avant la levée de R1 à R6 | Relation acceptée par les deux officines, retrait libre, limites, interrupteur de l'éditeur ; même contenu qu'un appel téléphonique | À décider (Q1) |
| BH3 | Une officine équipée reçoit au poste des lots saisis à la main par une officine sans logiciel | Pré-remplissage seulement, la boîte fait foi | À décider (Q1) |
| BH4 | Données personnelles nouvelles au central : nom de l'employé de l'équipée visible d'une légère, registre des échanges de la légère | Rien sur le patient ; déclaration ANPDP à compléter ; durée de conservation fixée (Q13) | À décider (Q5, Q13) |

### 3.3 Journaux

- Journal des deux officines à chaque étape (`cloud_journaliser`, existant) : relation demandée, acceptée, refusée, retirée ; demande,
  réponse, remise, réception, règlement déclaré, confirmé, contesté. **Sans nom de produit, de patient ni d'employé** (règle du 109).
- Journal des accès des écrans (chaîné) pour chaque lecture et écriture du titulaire léger ; journal de sécurité pour l'acceptation et
  le retrait d'une relation et pour chaque interrupteur.
- Journal du poste de l'équipée : existant (`confrere_relie_reseau`, `demande_recue_*`, `echange_*`), plus la mise en relation.

### 3.4 Conservation

- Demandes closes : 90 jours (existant, inchangé).
- Registre et règlements de la légère : à fixer (Q13). Proposition : tant que l'officine est inscrite, puis 6 ans après la fin de
  l'année civile de la résiliation, comme les copies centrales des journaux ; à confirmer avec le juriste.
- Relations retirées : gardées au journal seulement.

## 4. Offre, options et coût éditeur

- **Officine équipée** : la demande par le réseau et l'écran Échanges sont dans l'**offre de base** (décision du 2026-12-11, pack G
  recentré). Relier une fiche à une légère y entre aussi, sauf avis contraire (Q14).
- **Officine légère** : service « Échanges entre confrères » réglé par l'éditeur (interrupteur). Gratuite ou payante : **décision non
  prise** (Q14). Aucun prix n'est proposé ici.
- **Argument de passage** : la mention « Automatique avec le logiciel complet » existe déjà sous le service échanges (script 115) ;
  au passage, le solde et l'historique sont repris (MN3).
- **Coût pour l'éditeur** (sans montant) : temps de vérification à l'inscription (agrément, rappel), support des titulaires légers,
  envoi des courriels (serveur de courriel existant), hébergement du central (inconnu), mise à jour du référentiel des produits (H2-0,
  à chaque nouvelle nomenclature), avis du juriste (conditions, conservation, ANPDP).

## 5. Découpage en sous-lots

Numéros de scripts **indicatifs** : central à partir de 121, officine à partir de 234 (le lot 4 tient le 233) ; à confirmer au code.
Chaque sous-lot : audit de sécurité avant et après le code, tests SQL et C#, mesures de la charte (1536 × 890 et 1366 × 768, clair et
sombre), démo vivante, `regles-metier.md`, `fonctionnalites.md`, RAF, init du central régénéré, scripts passés sur dev et test.

| Sous-lot | Contenu | Scripts probables | Écrans | Tests | Dépend de |
|---|---|---|---|---|---|
| **H2-1** Mise en relation | Table des relations (officine équipée ↔ officine légère, état, dates, auteur) ; demande depuis le poste par n° d'agrément ; acceptation ou refus par la légère (code) ; retrait des deux côtés ; `cloud_poste_confrere_officines` et `cloud_poste_confrere_demander` élargis aux relations acceptées ; fiche de la légère lue dans `officine_legere` ; refus systématique des psychotropes vers une légère au poste | central 121 ; officine **235** (234 pris par le lot 5) : colonnes de la fiche reliée. **Codé le 2026-12-11** (non commité) | Poste : Échanges › Confrères ; portail : « Mises en relation » | Refus : pas légère, service fermé, déjà reliée, énumération, retrait | Q1, Q2 ; interrupteur `echanges` |
| **H2-2** Réception et réponse sur le portail | Fonctions `cloud_ecran_titulaire_confrere_*` (lire, répondre) ; liste des raisons ; courriel à l'arrivée et rappel ; compteur et son sur le portail | central 122 | Portail : « Demandes reçues » ; bandeau et son. **Codé le 2026-12-11** (non commité ; aucun script officine, 236 non utilisé) | Service fermé, officine suspendue, expirée, quantités, raison ; courriel sans produit | H2-1 ; Q5, Q6, Q7 |
| **H2-3** Remise et registre de la légère | Remise par la légère ; confirmation « reçu » par la légère ; registre au central, valeur, balance, historique, page imprimable | central 123 | Portail : « Échanges » (registre, solde, historique, décharge imprimable). **Codé le 2026-12-11** (non commité ; remise, registre, balance, page imprimable, courriel ; la confirmation « reçu » par la légère et la contestation par l'équipée restent pour H2-4 et H2-5) | Remise incomplète, valeur, contestation, solde | H2-2 ; Q3, Q8 |
| **H2-4** Règlements et échanges hors demande | Annonce par le poste (fiche reliée) ; déclaration par la légère ; confirmation ou contestation de l'autre côté | central 124 ; officine **236** (235 pris par H2-1 : lien entre un règlement ou un échange local et le central). **Codé le 2026-12-11** (non commité) | Poste : Échanges › Règlements › « Officines légères » ; portail : « Règlements » (et balance, historique) | Double déclaration, contestation, annulation | H2-3 ; Q4 |
| **H2-0** Référentiel des produits au central | Lecture du fichier de la nomenclature déjà gardé (015), table des produits avec classement psychotrope (même règle que l'officine 023) ; import par l'éditeur | central 125. **Codé le 2026-12-11** (non commité) ; classement vérifié identique au poste sur le fichier officiel de juin 2026 (9 555 lignes, 131 psychotropes) | Éditeur : import de la nomenclature | Classement identique au poste sur le même fichier | Q15 |
| **H2-5** Envoi de demandes par la légère | Choix du confrère (relations), produits du référentiel, quantités ; refus des psychotropes au central et au poste ; plafond éventuel | central 126. **Codé le 2026-12-11** (non commité) : sans code (Q2), produits du référentiel seulement (n°, jamais de texte libre), psychotropes, stupéfiants et retirés jamais proposés et refusés au central ; le poste refuse un psychotrope dès l'acceptation d'une demande d'une légère ; la remise du poste entre au registre de la légère par l'annonce (H2-4, à confirmer) ; aucun plafond mensuel (Q10), limites du 109 | Portail : « Demander à un confrère », « Demandes envoyées » | Psychotrope refusé, plafond, texte libre refusé | H2-0, H2-3 ; Q10 |
| **H2-6** Reprise au passage (MN3) | À l'activation d'une ancienne légère : fiches reliées, solde d'ouverture, historique en lecture ; texte des questions fréquentes | central 127 ; officine 237 (**codé le 2026-12-12**) | Poste : Échanges (historique repris) | Reprise une seule fois, aucun mouvement de stock | H2-3, H2-4 ; Q12 |
| **H2-7** Invitation depuis le poste (facultatif) | « Inviter ce confrère sur Tracodex » : nom, wilaya, commune et téléphone **de l'officine** envoyés à l'éditeur | central 128 (**codé le 2026-12-12**) | Poste : fiche confrère ; éditeur : liste des invitations | Débit, aucune donnée personnelle | Q9 |

**Ordre conseillé** : H2-1 → H2-2 → H2-3 (la légère reçoit, répond, remet : utile tout de suite) → H2-4 → H2-0 → H2-5 → H2-6 → H2-7.
H2-6 doit être fait avant le premier passage réel d'une légère qui a des échanges.

**Dépendances externes** :
- Hébergement du central (R4) : nécessaire avant tout usage réel.
- R1 à R6 : **non nécessaires** si la mise en relation est retenue (Q1) ; nécessaires si l'on passe par les réseaux par défaut et
  d'entraide (RS4).
- Lien de première demande : seulement après l'ouverture du site public (R1, R4, R7) ; la création à la main par l'éditeur suffit avant.
- Droit « reseaux » de la légère (voie A) : non nécessaire pour H2 avec la mise en relation.
- Avis du juriste : conditions des échanges, conservation, ANPDP ; avis du CNOP conseillé (R2).

## 6. Questions au titulaire

**Q1. Périmètre des demandes avec une légère.** (a) Mise en relation par n° d'agrément, acceptée des deux côtés ; (b) attendre les
réseaux par défaut et d'entraide (RS4, après R1 à R6) ; (c) les deux.
*Recommandation : (a).* C'est l'équivalent d'un appel au confrère que l'on connaît déjà, sans annuaire ni recherche de stock ; H2 n'attend
pas R1 à R6. Baisses BH2 et BH3 à accepter en connaissance de cause.

**Q2. Code de second facteur sur le portail de la légère.** Pour quelles actions ?
*Recommandation : code pour accepter ou retirer une relation, pour la remise et pour les règlements ; pas de code pour accepter ou
refuser une demande.* La réponse doit être rapide (24 h, patient qui attend) ; la session a déjà son code à la connexion. Ce qui engage le
solde demande un code.

**Q3. Valeur d'un échange au registre de la légère.** (a) Valeur fixée par l'officine qui donne, montrée à l'autre, contestable ;
(b) boîtes seulement, sans valeur ; (c) prix de la nomenclature.
*Recommandation : (a).* Le bon d'échange porte déjà le prix par boîte ; un solde en DA est ce que le titulaire a demandé ; (c) dépend
d'un prix non vérifié dans le fichier.

**Q4. Règlements en argent et échanges hors demande entre équipée et légère.** Déclarés par l'un et confirmés par l'autre ?
*Recommandation : oui, et seuls les mouvements confirmés entrent dans le solde.* Sinon les deux soldes divergent sans que personne le voie.

**Q5. Nom de l'employé qui demande, visible de la légère.**
*Recommandation : oui, comme pour un confrère du groupe (décision du lot 2c).* Même règle partout, plus simple à expliquer ; à ajouter à la
déclaration ANPDP.

**Q6. Rappel avant l'échéance.** Quand ?
*Recommandation : un courriel 2 heures avant l'échéance, seulement si la demande n'a pas de réponse.* Un seul rappel évite l'excès de
courriels.

**Q7. Raisons de refus de la légère.** Liste fixe proposée (2.4) ou liste réglable par l'éditeur ?
*Recommandation : liste fixe avec « Autre ».* La légère n'a pas d'écran de réglage ; une liste fixe suffit et se change par script.

**Q8. Décharge de la légère.** Page imprimable du portail, ou PDF au central ?
*Recommandation : page imprimable.* Le bon officiel reste celui de l'équipée en deux exemplaires ; une page imprimable évite une
nouvelle bibliothèque au central.

**Q9. Invitation depuis le poste (H2-7).** La faire ?
*Recommandation : oui, plus tard, avec seulement les données de l'officine (nom, wilaya avec son nom, commune, téléphone officiel).* C'est
la voie la plus naturelle pour faire connaître la version légère ; aucune donnée personnelle du pharmacien ne part.

**Q10. Plafond d'envoi mensuel pour la légère.**
*Recommandation : pas de plafond au départ, limites actuelles seulement (30 par jour, 20 ouvertes vers une même officine) ; plafond
réglable par l'éditeur ajouté si un abus est constaté.* Le titulaire a décidé « sans plafond » pour les équipées ; un plafond bas
découragerait l'usage.

**Q11. Conditions des échanges acceptées par la légère.** Un texte court à accepter avant le premier usage ?
*Recommandation : oui, version notée, texte validé par le juriste.* Il fixe les engagements (vérifier les boîtes, pas de psychotrope,
exactitude des valeurs).

**Q12. Reprise au passage (MN3).** Solde d'ouverture et historique en lecture, ou échanges recréés un par un ?
*Recommandation : solde d'ouverture par confrère et historique en lecture.* Recréer les échanges exigerait des lots et des mouvements de
stock qui n'existent pas ; le solde reste juste.

**Q13. Conservation du registre de la légère au central.**
*Recommandation : tant que l'officine est inscrite, puis 6 ans après la fin de l'année civile de la résiliation, à confirmer par le
juriste.* Même durée que les copies centrales des journaux ; la base légale exacte est inconnue.

**Q14. Offre.** Relier une fiche à une légère reste dans l'offre de base de l'équipée ? La version légère, gratuite ou payante ?
*Recommandation : offre de base pour l'équipée ; pour la légère, décision commerciale du titulaire (aucun prix proposé ici).* La règle
« une équipée n'a jamais moins qu'une légère » va dans ce sens.

**Q15. Référentiel des produits au central (H2-0).** Le construire à partir du fichier de la nomenclature déjà gardé au central ?
*Recommandation : oui, avec le même classement psychotrope que le poste.* Sans lui, la légère ne peut pas envoyer de demande sans texte
libre, et le central ne peut pas refuser un psychotrope.

**Q16. Deux officines légères entre elles.** Demandes et échanges permis ?
*Recommandation : non dans H2.* Aucune des deux n'a de stock ni de contrôle au poste ; le central serait seul à contrôler. À revoir après
H2-0 si le besoin apparaît.

**Q17. Comptes des employés de la légère.** Un seul compte (titulaire) aujourd'hui.
*Recommandation : garder un seul compte dans H2.* C'est la règle décidée (4 bis) ; un pharmacien assistant pourrait demander plus tard un
compte limité aux échanges, avec une nouvelle étude.
