# Écrans du serveur central (lot S7)

> **Statut (2026-11-21)** : lot **S7.1 réalisé en local** (écrans de l'éditeur), go du titulaire, toutes les recommandations de la
> conception retenues. Lot **S7.2a réalisé en local** (écrans du titulaire, **côté serveur central seulement**, go du titulaire,
> recommandations S7 acceptées) : § 3 bis. **Rien n'est en ligne** : la mise en ligne (hébergeur, certificat, SMTP, connexion de production)
> viendra plus tard. Lot **S7.2b réalisé en local** (rubrique « Accès à distance » du poste : le titulaire tire lui-même le code de
> rattachement, go du titulaire, recommandations acceptées) : § 3 ter. Lot **S7.3 réalisé en local** (multi-officines : vue d'ensemble ; droit
> `ordres` accordé depuis le poste, comptes rattachés et retrait ; ordres à distance du titulaire en liste fermée) : § 3 quater. Lot **S7.4
> réalisé en local** (réglages communs proposés par le titulaire à plusieurs officines, chaque officine décide sur son poste) : § 3 quinquies.
> Lot **S7.5 réalisé en local** (lignes absentes : rubrique de la fiche d'une officine pour l'éditeur, compteur du titulaire, nombres
> seulement) : § 3 sexies. **Reste de S7.2 et S7.3 réalisé en local** (remise à zéro d'un mot de passe par l'éditeur, retrait d'un
> rattachement par le titulaire, message à afficher sur les postes ; hors SMS, aucun fournisseur) : § 3 nonies.
> **Import de comptes, durée du mot de passe provisoire, identifiant par e-mail et déconnexion après inactivité réalisés en local**
> (script central 040 ; un utilisateur actif n'est jamais déconnecté) : § 3 decies.

Documents liés : [conception-synchronisation.md](conception-synchronisation.md) § 1, § 6, § 6.1, § 6.2 et § 32 ;
[securite-et-droits.md](securite-et-droits.md) ; [charte-graphique.md](charte-graphique.md) ; [database/migration/cloud/README.md](../database/migration/cloud/README.md) ;
[poste-de-developpement.md](poste-de-developpement.md).

## 1. Ce qui existe

| Élément | Où | Rôle |
|---|---|---|
| Projet `src/Pharma.Cloud.Web` | Blazor en **rendu serveur statique** (formulaires classiques, aucun script Blazor, aucune interactivité) | Écrans ; **processus et port distincts** du serveur central (5090) |
| Script central `030_comptes_distants.sql` | base centrale | Rôle `pharma_cloud_ecrans`, comptes, sessions, codes de second facteur, journal des accès |
| Script central `031_ecrans_editeur.sql` | base centrale | Lecture de l'éditeur et actions |
| Script central `032_ecrans_titulaire.sql` (S7.2a) | base centrale | Droits par officine, codes de rattachement, lecture du titulaire (agrégats), journal des accès de ses officines |
| Script central `033_code_rattachement_poste.sql` (S7.2b) | base centrale | Code de rattachement demandé par le poste (`cloud_poste_code_rattachement`, rôle `pharma_cloud_api`), enregistrement commun avec la console, acteur « poste » au journal de l'officine |
| Script central `034_titulaire_multi_officines_ordres.sql` (S7.3) | base centrale | Droit `ordres`, vue d'ensemble, ordres du titulaire (liste fermée, 24 h), comptes rattachés vus, changés et retirés par le poste |
| Script central `035_reglages_communs_titulaire.sql` (S7.4) | base centrale | Liste fermée et bornes des réglages communs, type d'ordre `reglages`, envoi à plusieurs officines, suivi des envois |
| Script central `036_lignes_absentes_ecrans.sql` (S7.5) | base centrale | Lignes absentes par table, chargement et cause probable (nombres seulement), index partiels ; lecture de l'éditeur et compteur du titulaire |
| Script central `037_envoi_codes_reglage.sql` (S7.6) | base centrale | Réglage unique de l'envoi des codes (canal, SMTP, mot de passe **chiffré**), e-mail ET téléphone d'un compte, canal `les_deux` ; fonctions `cloud_ecran_facteur_*` |
| Écrans « Envoi des codes » et « Comptes » (S7.6) | écrans du central, éditeur | Canal et serveur d'e-mail des codes, e-mail d'essai ; contact (e-mail, téléphone) de chaque compte |
| Script central `038_remise_mot_de_passe_retrait_message.sql` (reste S7.2 / S7.3) | base centrale | Remise à zéro du mot de passe d'un compte par l'éditeur, retrait d'un rattachement par le titulaire, ordre « message » (contrôle `cloud_message_poste_controle`) |
| Script local `160_message_central_postes.sql` (reste S7.3) | base de l'officine | Fermeture du message par le titulaire de l'officine (`sync_ordre_recu.message_ferme_le`, `sync_message_central_fermer`) |
| Pastille « Message » de la barre d'état (reste S7.3) | poste, tous les employés connectés | Message du titulaire à distance, petite fenêtre ; « Ne plus afficher » pour le titulaire de l'officine |
| Routes `GET /api/v1/acces-distants`, `POST …/droits`, `POST …/retrait` (S7.3) | API centrale (mTLS) | Comptes rattachés de l'officine du certificat, droits, retrait |
| Route `POST /api/v1/rattachement` (S7.2b) | API centrale (`Pharma.Cloud.Api`, mTLS) | Code de rattachement de l'officine du certificat, montré une fois |
| Rubrique « Accès à distance » (S7.2b) | poste, Administration › Synchronisation | Le titulaire génère le code (mot de passe ressaisi) |
| Commandes de la console du central | `Pharma.Cloud.Api.exe` | `--creer-compte-editeur`, `--creer-compte-titulaire` (S7.2a), `--code-rattachement` (S7.2a), `--comptes-distants`, `--desactiver-compte`, `--deverrouiller-compte`, `--envoi-codes` (compte e-mail des codes réglé sur le serveur, 2026-11-21), `--contact-compte` (e-mail / téléphone d'un compte changé sur le serveur, 2026-11-21) |
| Tests | `tests/Pharma.Cloud.Web.Tests`, `tests/Pharma.Cloud.Tests/ComptesDistantsConsoleTests.cs`, `…/EnvoiCodesReglageTests.cs`, `database/migration/cloud/tests/030_…` à `037_…` | Voir § 7 |

## 2. Rôles

| Rôle | Écrans | Données vues |
|---|---|---|
| **Éditeur** (support, S7.1) | Officines, fiche d'une officine, mon journal des accès, actions techniques | **Jamais de donnée nominative** (décision n° 4) : état technique seulement |
| **Titulaire** (S7.2a) | Mes officines, rattacher une officine, tableau de bord d'une officine, journal des accès d'une officine, mon journal des accès | Ses officines seulement (`compte_officine`, droits `consulter` et `journal_acces`) ; **agrégats** seulement, aucune donnée nominative ni ligne de détail |

Les rôles sont **étanches** : un titulaire n'ouvre aucun écran ni aucune action de l'éditeur (« Accès refusé » ; `/` et `/officines` le
renvoient à « Mes officines ») et l'éditeur n'ouvre aucun écran du titulaire (tableau de bord, journal d'une officine, rattachement).
La base le revérifie dans chaque fonction (`42501` : rôle `editeur` exigé par `031`, rôle `titulaire` par `032`). Écrans communs : mot de
passe, mon journal des accès, déconnexion, thème.

## 3. Écrans S7.1 (éditeur)

| Route | Écran | Contenu |
|---|---|---|
| `/connexion` | Connexion | Identifiant + mot de passe ; **même message** pour un identifiant inconnu, un mot de passe faux ou un compte bloqué |
| `/code` | Code de confirmation | 6 chiffres, 5 minutes, 5 essais ; « Recevoir un nouveau code » ; « Abandonner » |
| `/mot-de-passe` | Mot de passe | Obligatoire tant que le mot de passe est **provisoire** ; ensuite accessible depuis l'en-tête (les autres sessions sont fermées) |
| `/officines` (et `/`) | Officines | Filtres au-dessus (nom, état : liste bornée), tableau paginé (20) : officine, état, créée le, dernier contact, en retard (plus de 24 h sans contact, officine active), dernier lot, époque, chargement en cours, échéance de certificat la plus proche, anomalies |
| `/officines/{code}?rubrique=…` | Fiche d'une officine | Menu en deux niveaux (titulaire, 2026-12-17 : « le menu vertical est trop chargé ») : 6 groupes à gauche (Résumé ; Activation : codes, certificats ; Réception des données : chargements, lots, lignes absentes, volumes ; Époques et restaurations : époques, changements, restaurations ; Intégrité : chaînes, anomalies ; Ordres et sécurité : ordres, journal), rubriques du groupe en pastilles sous le titre, adresses inchangées. Rubriques : `resume`, `certificats`, `codes` (sans le code), `chargements` (20), `absentes` (lignes absentes, S7.5 : § 3 sexies), `lots` (50 derniers, sans contenu), `epoques`, `changements`, `volumes` (31 jours), `integrite` (chaînes), `anomalies` (nature et rang, sans détail, paginé), `restaurations` (sans montant), `ordres` (type et statut, sans données, paginé), `journal` (journal de sécurité, paginé) |
| `/officines/nouvelle` | Créer une officine | Action (§ 4) ; serveur principal ou second |
| `/officines/{code}/nouveau-code?serveur=principal\|second` | Nouveau code d'activation | Action (§ 4) |
| `/officines/{code}/revoquer-certificat?empreinte=<12 caractères>` | Révoquer un certificat | Action (§ 4), confirmation par le début d'empreinte |
| `/officines/{code}/revoquer-serveur?serveur=principal\|second` | Révoquer un serveur | Action (§ 4), confirmation par le nom de l'officine |
| `/officines/{code}/code-affiche?ref=…` | Code d'activation | Affiché **une seule fois** (mémoire du processus, 2 minutes, même session), bouton « Copier » |
| `/mon-journal` | Mon journal des accès | Accès du compte, paginé (20) |

**Restent en console** (non exposés aux écrans) : départ et effacement d'une officine, purges, familles nominatives, autorité de certification, réglages mutualisés, ordres.

## 3 bis. Écrans S7.2a (titulaire)

| Route | Écran | Contenu |
|---|---|---|
| `/mes-officines` (et `/`, `/officines`) | Mes officines | Officines rattachées au compte (200 au plus, une ligne par officine) : officine, état, rattachée le, droits, dernier contact, en retard ; liens « Tableau de bord » et « Journal des accès » (si le droit `journal_acces` est accordé) |
| `/rattacher` | Rattacher une officine | Saisie du code de rattachement (12 caractères, tirets et espaces ignorés, casse ignorée) ; succès → tableau de bord de l'officine |
| `/mes-officines/{officine}` | Tableau de bord | 14 tuiles (lignes absentes depuis S7.5) (`.tuiles.tuiles-compactes`, une seule grille, deux rangées à 1 366 px) : voir le tableau ci-dessous ; officine d'un autre compte, inconnue ou rattachement retiré : « Officine introuvable ou non rattachée » (refus noté au journal des accès) |
| `/mes-officines/{officine}/journal` | Journal des accès de l'officine | Tous les accès notés pour l'officine (vous, l'éditeur, un autre titulaire, la console), paginé (20) : le, par, événement, résultat, objet ; **jamais** l'identifiant ni le nom d'un compte |
| `/mon-journal` | Mon journal des accès | Comme pour l'éditeur (S7.1) |

**Tableau de bord** (`cloud_ecran_titulaire_tableau`, une ligne d'agrégats ; mêmes définitions que le tableau de bord local, `PilotageSql`) :

| Tuile | Calcul (tables miroir de l'officine, lignes `sync_absente_le` exclues) |
|---|---|
| Chiffre d'affaires du jour / du mois / mois précédent (entier) | `vente.montant_total` des ventes **validées** de la période, moins `retour_client.montant_rembourse` des retours de la période sur une vente validée |
| Ventes du jour (et du mois, en note) | nombre de ventes validées |
| Part Chifa du mois | `vente.part_organisme` des ventes validées du mois avec `canal_organisme = 'chifa'` |
| Crédits en cours | somme des `patient.solde_credit` positifs (comme le pilotage financier) ; aucun patient désigné |
| Alertes de stock / de péremption | nombre d'`alerte` au statut `nouvelle` ou `vue`, types `rupture` et `stock_critique` / `peremption` et `perime` |
| Dernier contact, en retard | dernier lot reçu ou dernier certificat émis ; en retard : officine active sans contact depuis 24 h |
| Dernier lot reçu, chargement complet | `officine_epoque` (époque la plus récente) ; dernier chargement complet terminé, chargement en cours |
| Anomalies d'intégrité | `cloud_anomalie_integrite` non classées « remplacée après restauration » |
| Ordres en attente | `ordre_central` aux statuts `en_attente` et `a_confirmer` |
| Lignes absentes (S7.5) | lignes marquées `sync_absente_le` dans les tables miroir (nombre et tables ; `cloud_ecran_titulaire_lignes_absentes`) ; « non disponible » sans chargement complet terminé |

- **Jour et mois** au fuseau de l'officine : `parametre_fiscal.fuseau` s'il est monté et connu du serveur PostgreSQL, sinon
  `Africa/Algiers` (réglage de la base locale, migration 083).
- **« Non disponible »** (NULL de la base, jamais 0) : table ou colonne absente du catalogue du miroir ou de la base, colonne d'une famille
  nominative non envoyée par l'officine, ou **aucun chargement complet terminé comprenant la table** (sans lui, une somme ne porterait que
  sur les lignes modifiées depuis l'activation). Sans la table `retour_client`, le chiffre d'affaires reste non disponible (il serait faux) ;
  le nombre de ventes est donné.
- Les totaux sont ceux des données **reçues** : une vente faite depuis le dernier contact n'y figure pas encore (rappelé au pied de l'écran).

**Rattachement** (`cloud_ecran_rattacher`) : le code (12 caractères tirés parmi 32 sans ambiguïté, 60 bits ; affiché une fois) ne vaut
que pour **un** compte titulaire et **une** officine, **30 minutes**, **usage unique** ; un nouveau code pour le même compte et la même
officine annule le précédent. La base ne garde que l'empreinte SHA-256 (`rattachement-v1:` + code canonique). Refusés : code inconnu ou
destiné à un autre compte (**même réponse**, le motif réel `autre_compte` reste au journal), expiré, déjà utilisé ou annulé, officine
partie ; au-delà de **5 refus par quart d'heure**, plus aucun essai (« Trop d'essais »). Réussite : `compte_officine` (droits `consulter`,
`journal_acces`, « code de rattachement n° … »), note au journal des accès **et** au journal de sécurité de l'officine. En attendant
S7.2b, le code n'était tiré que par la console du central ; depuis S7.2b, le titulaire le tire du poste (§ 3 ter), la console reste pour
le développement.

## 3 ter. Lot S7.2b : accès à distance depuis le poste (réalisé en local le 2026-11-21)

Le titulaire tire lui-même le code de rattachement de **son** officine dans le poste, puis le saisit dans `/rattacher` (§ 3 bis).

| Maillon | Où | Règle |
|---|---|---|
| Écran | poste, Administration › Synchronisation › **Accès à distance** (`admin/synchronisation?rubrique=acces-distant`) | Identifiant du compte distant, mot de passe du titulaire ressaisi, « Générer le code » → code en grand (`XXXX-XXXX-XXXX`, classe `.code-acces-distant`), échéance, consigne « à saisir dans https://‹adresse des écrans du serveur central›/rattacher dans les 30 minutes ». Code et mot de passe effacés au changement de rubrique ou par « J'ai noté le code » ; jamais gardés (ni base, ni navigateur, ni journal). Synchronisation non activée (ou 2e serveur en veille) : texte d'explication, **aucun bouton** ; employé non titulaire : texte seulement |
| API locale | `POST /api/admin/synchronisation/acces-distant/code` (droit `admin.parametres`) → `GenererCodeAccesDistant` | **Titulaire seulement** (403 sinon), puis synchronisation activée (activée, adresse réglée, serveur activé, certificat non échu ; sinon refus clair), identifiant bien formé, puis **mot de passe du titulaire** (même vérification que la nouvelle époque : essais comptés, blocage, refus journalisés), puis appel au central. Journal des actions `code_acces_distant` (échéance seulement : ni le code ni l'identifiant). Réponse `Cache-Control: no-store`. Coupée en démonstration |
| API centrale | `POST /api/v1/rattachement` (certificat client + jeton, comme `/echange` ; limite de débit « officine ») | Corps : `{ "compte": "…" }` seulement ; **l'officine est celle du certificat**, jamais un champ. Même tirage que la console (`ComptesDistants.TirerCodeRattachement`) ; seule l'empreinte va en base. Réponses : 200 `{ code, expire }` (une seule fois, `no-store`) ; **422 neutre** pour un compte inconnu, non titulaire, désactivé ou un identifiant mal formé (même texte) ; 429 au-delà de **5 demandes par heure et par officine** (délivrées ou refusées : pas d'oracle) |
| Base centrale | `cloud_poste_code_rattachement` (033, SECURITY DEFINER, seul droit donné à `pharma_cloud_api`) | Revérifie que le certificat présenté est valable, non révoqué, **de l'officine posée** (`app.officine_id`), officine non partie (sinon 42501). Enregistrement commun avec la console (`cloud_code_rattachement_enregistrer`) : un compte, une officine, 30 min, usage unique, code précédent du même compte et de la même officine annulé. Journal des accès : objet `poste` (refus sans compte), `poste:limite` ; journal de sécurité : délivrance, ou refus avec le motif réel (sans l'identifiant saisi). Écran du titulaire : acteur « Poste de l'officine » |

Restent (non demandés dans ce lot) : adresse réelle des écrans du central (mise en ligne). Comptes rattachés vus et retirés depuis le poste : lot S7.3 (§ 3 quater).

## 3 quater. Lot S7.3 : multi-officines et ordres du titulaire (réalisé en local le 2026-11-21)

Go du titulaire, recommandations S7 acceptées. Script central **034** ; aucun script local (aucune table synchronisée ne change :
`002_tables_miroir.sql` inchangé).

| Route / maillon | Où | Règle |
|---|---|---|
| `/mes-officines/ensemble` (« Vue d'ensemble ») | écrans du central | Une ligne par officine du compte (droit `consulter`, 50 au plus, paginé par 20) : dernier contact, chiffre d'affaires du jour, du mois et du mois précédent, ventes, part Chifa, crédits en cours, alertes, anomalies, ordres en attente (mêmes calculs que le tableau de bord, `cloud_ecran_titulaire_tableau`), puis **Total du groupe** (pied du tableau). Une valeur « non disponible » n'est **jamais** comptée comme 0 : le total devient « … (partiel : n sur m officines) », ou « non disponible » si aucune officine n'a la valeur. Chaque officine lue est notée à son journal des accès |
| `/mes-officines/{officine}/ordres` | écrans du central | Droit `ordres` exigé (sinon « Ordre refusé : … droit « ordres » non accordé depuis le poste »). Nouvel ordre : liste fermée (**Essai de liaison**, **Demander une sauvegarde**, **Demander une vérification d'intégrité**), « Recevoir un code de confirmation » puis code (second facteur à usage unique), « Envoyer l'ordre ». Tableau paginé (10) : type, créé le, expire le, statut (en attente, à confirmer sur le poste, appliqué, refusé, expiré, annulé), statut le, par (vous / autre titulaire) ; **jamais** les données, le motif ni l'auteur |
| `POST /actions/mes-officines/{officine}/ordre` | écrans du central | `cloud_ecran_titulaire_creer_ordre` : contrôles **avant** le code (10 ordres par heure et par compte, liste fermée, rattachement et droit `ordres`, officine partie, un seul ordre ouvert du même type), puis code. Ordre `origine = titulaire`, sans donnée, **24 heures**, auteur « titulaire à distance (identifiant) » ; journal des ordres, journal des accès (chaîné), journal de sécurité ; publié par la voie descendante existante (`ordre-v1`) |
| Rubrique « Accès à distance » › **Comptes rattachés** | poste, Administration › Synchronisation | Titulaire seulement, synchronisation activée. Tableau paginé (5) : compte, nom, droits, rattaché le ; « Droits » (cases tableau de bord, journal des accès, **ordres à distance**) ou « Retirer », mot de passe du titulaire ressaisi. Le droit `ordres` ne s'accorde **que d'ici** |
| `GET /api/admin/synchronisation/acces-distant/comptes`, `POST …/droits`, `POST …/retrait` | API locale (`ComptesAccesDistant`) | Titulaire (403 sinon), synchronisation activée, puis mot de passe (changements), puis central. Journal des actions `droits_acces_distant`, `retrait_acces_distant` (compte, droits, ordres annulés). Coupées en démonstration (POST) |
| `GET /api/v1/acces-distants`, `POST /api/v1/acces-distants/droits`, `POST /api/v1/acces-distants/retrait` | API centrale (`AccesDistantsPoste`, certificat client + jeton) | Officine = celle du certificat (revérifiée par la base, `cloud_poste_officine`). Retrait : **effet immédiat** (chaque fonction des écrans revérifie le rattachement), ordres encore ouverts du compte **annulés** et republiés ; retrait du droit `ordres` : idem. 422 « compte non rattaché » ou « droits invalides » |
| Application à l'officine | API locale (`ExecuterOrdreCentral`) | `essai` : rien ne change ; `verification_integrite` : appliquée tout de suite (lecture seule, comme la vérification de la nuit), résultat remonté en nombres (« n chaîne(s) vérifiée(s) : … intacte(s), … rupture(s), … en erreur ») ; `sauvegarde` : **à confirmer** par le titulaire local (Ordres du central), lancée à sa confirmation comme « Sauvegarder maintenant » ; disque absent ou échec : l'ordre reste à confirmer. Ordre échu (horloge de l'officine aussi) : expiré, jamais appliqué |

**Liste fermée** : la conception ne définissait pas d'ordres du titulaire (la décision 3 du § 0 vise les ordres du propriétaire du
central, S5) : la liste la plus prudente est retenue ; le « message à afficher sur les postes » s'y ajoute depuis le script 038 (§ 3 nonies). Aucun ordre ne modifie
une vente, un stock, un prix ni un compte ; la base le revérifie (`cloud_ordre_titulaire_permis`, contrainte `ck_ordre_central_titulaire`).

**Signature** : l'ordre suit le mécanisme existant (voie descendante sur HTTPS avec certificat client de l'officine, `ordre-v1`) ; il n'est
pas signé à part (comme les ordres S5).

## 3 quinquies. Lot S7.4 : réglages communs du titulaire (réalisé en local le 2026-11-21)

Go du titulaire, recommandations S7 acceptées. Script central **035** ; **aucun script local** (aucune table synchronisée ne change :
`002_tables_miroir.sql` inchangé) : la proposition voyage comme un ordre du titulaire (`ordre-v1`, S7.3) et son résultat remonte par
`sync_ordre_resultat`.

| Route / maillon | Où | Règle |
|---|---|---|
| `/mes-officines/reglages` (« Réglages communs », bouton de « Mes officines » ; maquette validée du 2026-11-21) | écrans du central | Boutons « Vue d'ensemble » et « Mes officines ». À gauche, panneau « Nouvelle proposition » : **un réglage** choisi dans la liste fermée (bornes dans chaque choix) et sa valeur, officines en cases (seulement celles avec le droit `ordres`, cochées d'office ; les autres grisées avec la raison), code de confirmation et « Recevoir un code », « Proposer aux officines cochées (n possibles) », « Valable 24 h ». À droite, « Propositions envoyées » paginées (5) : Réglage, Valeur, Officine, Statut (**Proposé / Accepté / Refusé / Expiré / Annulé**), Le ; jamais le motif ni l'auteur de la décision locale. Pied : « Aucune donnée de patient ni de vente ». Écran fixe : chaque colonne défile seule. Après un refus, la saisie revient (nombres et identifiants seulement dans l'adresse). La base accepte aussi un jeu de plusieurs réglages (même liste fermée) |
| `POST /actions/mes-officines/reglages` | écrans du central | Contrôle de l'écran (liste fermée, entiers, bornes, rouge < orange), puis `cloud_ecran_titulaire_envoyer_reglages` : **tout ou rien** (droit `ordres` sur **chaque** officine cochée, officine présente, aucune proposition encore ouverte), 5 envois par heure, 50 officines au plus, contrôles **avant** le code ; un ordre `reglages` par officine (même `envoi_id`), **24 heures**, auteur « titulaire à distance (identifiant) » ; journaux des accès (chaîné), de sécurité, des ordres |
| Réception à l'officine | API locale (`AppliquerOrdresCentraux`, `ReglagesCommunsOrdre`) | Liste fermée, format, entiers et bornes **revérifiés** : sinon **refusé** tout de suite (jamais à confirmer) ; sinon « à confirmer », motif = avant → après. **Rien ne s'applique** sans l'acceptation |
| Décision au poste | Administration › Synchronisation › **Réglages mutualisés** (maquette validée) ; aussi dans Ordres du central | Bandeau « n proposition(s) en attente de votre décision (valable jusqu'au …) » ; un panneau par proposition : Réglage / Actuel (barré) / Proposé (couleur d'accent) ; titulaire seulement, **mot de passe du titulaire ressaisi** pour accepter comme pour refuser (motif obligatoire au refus, règle existante des ordres) ; un autre employé voit sans décider. Panneau « Décisions précédentes » paginé : Le, Réglage, Valeur, Décision, Par. Le tout dans un cadre défilant. Accepter : `EnregistrerSeuils` (mêmes règles que l'écran Seuils : rouge plus court que l'orange une fois combiné ; table « fixée par le serveur central » refusée ; alertes recalculées ; journal `seuils_alerte` avant / après au nom du titulaire) ; règle non respectée : **refus définitif** avec son motif. Seuils par grossiste et exceptions par produit jamais touchés |

**Liste fermée** (la conception ne définissait pas S7.4 ; liste la plus prudente) : seuils du réglage général `parametre_alerte` :
alerte orange et rouge de péremption (1 à 1 095 j), risque d'écoulement (1 à 1 095 j), délai de livraison (0 à 90 j), stock de sécurité
(0 à 180 j), stock visé (1 à 365 j), produit dormant (1 à 1 095 j), ancien lot délaissé (1 à 1 000 boîtes, deux seuils). **Jamais** prix,
TVA, droits, comptes, rien de fiscal ni de nominatif ; revérifiée par la contrainte `ck_ordre_central_titulaire` (central) et par le poste.

## 3 sexies. Lot S7.5 : lignes absentes (réalisé en local le 2026-11-21)

Go du titulaire, maquette validée (section 3 des maquettes du central). Script central **036** (lecture seulement : fonctions et
index) ; **aucun script local**, `002_tables_miroir.sql` inchangé. Une **ligne absente** est une ligne reçue par le central que
l'officine n'a plus à la fin d'un chargement complet (`sync_absente_le`, posée par `cloud_fin_chargement`, conception § 13.3) : elle
reste au central, **jamais effacée** (décision n° 8) ; reçue de nouveau, elle perd sa marque et n'est plus comptée.

| Route / maillon | Où | Règle |
|---|---|---|
| `/officines/{officine}?rubrique=absentes` (« Lignes absentes », éditeur) | fiche d'une officine | Quatre tuiles (`.tuiles-absentes`) : lignes absentes au total, tables concernées, dernier chargement complet (n° et date), cause probable la plus fréquente (avec son nombre de lignes et, s'il est connu, « base revenue en arrière le … »). Puis tableau paginé (20) : Table, Lignes absentes, Constatées au chargement (n°), Première constatation, Cause probable ; une ligne par table, chargement et cause (plus nombreuses d'abord). Pied : « Les lignes absentes restent au central (jamais effacées) ; aucune ligne n'est montrée. » Sans chargement complet terminé : « aucune ligne ne peut encore être constatée absente » |
| Tuile « Lignes absentes » (titulaire) | `/mes-officines/{officine}` (14e tuile, même grille) | Nombre de lignes absentes, note « n table(s), gardées au central » ; « non disponible » sans chargement complet terminé |
| Colonne « Absentes » (titulaire) | `/mes-officines/ensemble` | Une valeur par officine, total du groupe (partiel si une officine n'a pas la valeur, jamais 0) |
| Base centrale | `cloud_ecran_lignes_absentes` (paginé), `cloud_ecran_lignes_absentes_resume` (éditeur, après `cloud_ecran_ouvrir`) ; `cloud_ecran_titulaire_lignes_absentes` (titulaire, droit `consulter`, une officine ou toutes celles du compte) | **Nombres seulement** : seules `officine_id`, `sync_epoque`, `sync_absente_le` et `count(*)` sont lues ; jamais une colonne métier ni une clé de ligne. Regroupement interne `cloud_lignes_absentes_groupes` jamais accordé |

**Chargement qui a constaté** : celui dont la fin (`chargement.fin_le`) est la date posée sur la ligne (même transaction) ; une ligne
dont la date ne correspond à aucun chargement terminé est montrée sans n° (« — »), cause « Non expliquée ».

**Cause probable** (jamais inventée : seulement ce que le central sait déjà) :

| Cause | Condition |
|---|---|
| Restauration d'une sauvegarde | ligne d'une époque **antérieure** à celle du chargement qui l'a constatée **et** restauration constatée par la vérification d'intégrité pour cette époque (`cloud_integrite_bifurcation`) ; date du retour en arrière : changement d'époque déclaré (détecté, sinon décidé) |
| Nouvelle époque (retour en arrière ou bascule) | ligne d'une époque antérieure, sans restauration constatée (S6-D1 : nouvelle époque après restauration ou bascule) |
| Non expliquée | tout le reste (même époque, chargement non retrouvé) |

**Écarts avec la maquette** : (1) « Purge locale » **n'est pas** une cause rendue : le central ne connaît aucune purge des données de
l'officine (la purge S3 ne vide que la file locale `sync_sortie`) ; (2) la phrase « Une cause « non expliquée » ouvre une anomalie »
**n'est pas** reprise : la conception (décision n° 8) dit « signaler et garder », sans anomalie ; aucune anomalie n'est créée ;
(3) une table peut occuper plusieurs lignes du tableau (une par chargement et par cause), comme l'annonce le texte de la maquette
(« par table et par chargement »).

**Écart avec S7.1** : l'en-tête du script 031 disait « aucune table miroir » pour l'éditeur ; le 036 lit les tables miroir pour **compter**
(colonnes techniques `sync_*` seulement, aucune valeur rendue) : décision n° 4 respectée (aucune donnée nominative), testée.

**Index** : `ix_abs_…` partiel par table miroir (lignes absentes seulement) ; une table miroir ajoutée plus tard (002 régénéré) n'a
l'index qu'après un nouveau passage du 036 (le compte reste juste, plus lent).

## 3 septies. Tuiles navigables (réalisé en local le 2026-11-21)

Go du titulaire : **toutes les tuiles du central sont des liens** (`<a class="tuile tuile-lien">`, composant `TuileTableau`,
paramètre `Lien`) vers l'écran qui détaille leur chiffre ; à défaut (le titulaire n'a droit qu'aux totaux), vers l'écran permis le
plus proche. L'infobulle (`title`) dit où la tuile mène. Même apparence ; bordure verte au survol, contour de focus au clavier
(clair et sombre). Règle pure `LiensTuiles` (Donnees), testée contre `ControleAcces` : **jamais un écran de l'autre rôle** ; un écran
soumis à un droit (ordres) n'est visé que si le droit est accordé.

| Écran | Tuile | Destination | Rôle |
|---|---|---|---|
| `/mes-officines/{officine}` | Chiffre d'affaires du jour, Ventes du jour, Chiffre d'affaires du mois, Mois précédent, Part Chifa du mois, Crédits en cours | `/mes-officines/ensemble` (même total officine par officine, total du groupe) | titulaire |
| `/mes-officines/{officine}` | Alertes de stock, Alertes de péremption | `/mes-officines/ensemble` (colonnes Stock, Péremption) | titulaire |
| `/mes-officines/{officine}` | Dernier contact, Dernier lot reçu, Chargement complet | `/mes-officines` (état, dernier contact et retard de chaque officine ; aucun écran du titulaire ne montre les lots ni les chargements) | titulaire |
| `/mes-officines/{officine}` | Anomalies d'intégrité | `/mes-officines/ensemble` (colonne Anomalies) | titulaire |
| `/mes-officines/{officine}` | Ordres en attente | `/mes-officines/{officine}/ordres` avec le droit « ordres » ; sinon `/mes-officines/ensemble` (colonne Ordres) | titulaire |
| `/mes-officines/{officine}` | Lignes absentes | `/mes-officines/ensemble` (colonne Absentes ; la rubrique détaillée est réservée à l'éditeur) | titulaire |
| `/officines/{officine}?rubrique=absentes` | Lignes absentes au total, Tables concernées | même rubrique, même page, ancre `#tableau-absentes` (tableau par table) | éditeur |
| `/officines/{officine}?rubrique=absentes` | Dernier chargement complet | `?rubrique=chargements` | éditeur |
| `/officines/{officine}?rubrique=absentes` | Cause probable la plus fréquente | Restauration → `?rubrique=restaurations` ; Nouvelle époque → `?rubrique=changements` (changements d'époque déclarés) ; Non expliquée ou aucune → ancre `#tableau-absentes` | éditeur |

Le journal des accès de l'officine n'est visé par aucune tuile : il dit qui a ouvert l'officine à distance, pas d'où viennent les
chiffres. Pour connaître le droit « ordres », le tableau de bord lit aussi `cloud_ecran_titulaire_officines` (une ligne
« liste_officines_titulaire » de plus au journal des accès du compte à chaque ouverture du tableau de bord, comme l'écran des ordres).

## 3 octies. Lot S7.6 : envoi des codes réglé dans l'administration du site (réalisé en local le 2026-11-21)

Go du titulaire (« go codes gmail ») : le canal et le serveur d'e-mail des codes de second facteur se règlent **dans les écrans du
central** (éditeur), plus dans des variables Windows. Script central **037** (`parametre_envoi_codes`, une seule ligne).

| Écran | Accès | Contenu |
|---|---|---|
| `/envoi-codes` « Envoi des codes » | éditeur seulement (titulaire : « accès refusé », la base revérifie) | **Canal** (liste bornée : E-mail, SMS, E-mail et SMS ; « SMS » seul est grisé et refusé tant qu'aucun fournisseur SMS n'existe, et « E-mail et SMS » envoie alors l'e-mail seul : un canal indisponible ne bloque jamais les connexions), **serveur SMTP**, **port**, **sécurité** (STARTTLS ou TLS direct ; jamais sans chiffrement), **identifiant**, **expéditeur**, **mot de passe** (champ toujours vide : vide = **inchangé**, jamais réaffiché ; « Renseigné » ou « Non renseigné » seulement), **code de confirmation** exigé pour enregistrer ; « Envoyer un e-mail d'essai » à une adresse saisie, avec les valeurs du formulaire (mot de passe saisi, sinon celui déjà enregistré, et seulement si le serveur, le port, la sécurité et l'identifiant n'ont pas changé : sinon le mot de passe est à ressaisir ; rien n'est enregistré, aucun code exigé ; résultat « envoyé » ou « pas parti », sans détail technique). À droite : réglage en service, « Recevoir un code de confirmation », aide Gmail. |
| `/comptes` « Contacts des comptes » | éditeur seulement | Tableau paginé des comptes distants (identifiant, rôle, actif, e-mail et téléphone **masqués** `a***@domaine`, `***12`, dernière connexion) ; « Modifier » : nouvel e-mail, nouveau téléphone (vide = inchangé, « - » = retirer ; **au moins un** reste), code de confirmation. |

**Envoi d'un code** (connexion, action sensible) : le réglage est **relu en base à chaque envoi** (gardé 10 secondes en mémoire, oublié
à chaque enregistrement) : `courriel` → e-mail à l'adresse du compte ; `sms` → SMS, **aucun fournisseur** : refus clair (« Envoi des codes
par SMS non disponible… ») noté au journal des accès (`code_envoi`, `sms:indisponible`) ; `les_deux` → e-mail **et** SMS, le SMS
indisponible n'empêche pas l'e-mail (refus seulement si aucun canal n'est parti). Résultat de chaque canal au journal des accès
(`fichier|email|sms:ok|echec|indisponible|sans_contact`), jamais le code, l'adresse ni le numéro.

**Amorçage (2026-11-21) : `--envoi-codes` sur le serveur.** Avant la première connexion, aucun code ne peut partir (le réglage exige
lui-même un code). L'installateur règle donc le compte e-mail **sur le serveur**, comme on règle le poste devant le PC de l'officine :
`Pharma.Cloud.Api.exe --envoi-codes --serveur smtp.gmail.com --port 587 --tls starttls --identifiant <adresse> [--expediteur <adresse>]
--operateur <nom> [--essai <adresse>] [--dossier-cles <chemin>]` (connexion du propriétaire `PHARMA_CLOUD_ADMIN_CONNEXION`, clés du
dossier du central ; `--dossier-cles` si les écrans utilisent `Ecrans:DossierCles`, voir « Mot de passe SMTP » ci-dessous). Le mot de
passe d'application est **demandé au clavier, sans écho** ; `--essai` envoie d'abord un e-mail d'essai (sans code) et **n'enregistre rien**
s'il échoue (« identifiant ou mot de passe refusé » reconnu, y compris la réponse 535 de Gmail). Canal « E-mail » ; mot de passe chiffré
avec les mêmes clés que les écrans ; journal de sécurité « console (opérateur …) », serveur, port et sécurité seulement. Les écrans
l'utilisent au plus tard 10 secondes après. Le premier code de l'éditeur part alors par e-mail : plus besoin des variables
`PHARMA_CLOUD_SMTP_*` (gardées comme secours) ni du fichier. Compte créé avec son adresse (`--creer-compte-editeur … --email …`) ; adresse à
changer sans pouvoir recevoir de code (perdue, erronée) : `--contact-compte <identifiant> --email <adresse> --auteur <nom>` sur le
serveur (« - » retire, au moins un contact reste ; journaux sans l'adresse).

**Mode fichier** (développement) : `Ecrans:ModeCodes=fichier` (appsettings.Development.json) : chaque code est écrit dans le fichier **et** envoyé par l'e-mail du réglage en base s'il est complet (un e-mail en échec ne bloque pas, le fichier suffit) ; réglage incomplet : fichier seul. Hors développement, le mode fichier reste prioritaire (la base n'est pas lue).
`Ecrans:ModeCodes=reglage` (défaut ; `courriel`, l'ancien nom, vaut `reglage`) : réglage en base. **Réglage incomplet** (canal e-mail sans
SMTP complet, mot de passe illisible, dossier des clés absent) : fichier en développement ; en production, variables `PHARMA_CLOUD_SMTP_*`
si elles sont complètes (amorçage, comportement d'avant S7.6), sinon **refus clair** (« Envoi des codes non réglé… ») noté au journal
(`reglage:incomplet`). Les écrans ne refusent plus de démarrer faute de SMTP.

**Mot de passe SMTP** : chiffré par l'application (protection des données d'ASP.NET Core, usage `PharmaOfficine.Central.EnvoiCodes.MotDePasseSmtp.v1`)
avant d'aller en base ; la base ne garde que le texte chiffré (contrainte : base64url de 40 caractères au moins, un mot de passe en clair
est refusé). Clés dans `<PHARMA_CLOUD_DOSSIER>\cles-protection` (ou `Ecrans:DossierCles`), hors dépôt (refusé dans un dossier qui contient
`.git` ou la solution) ; sous Windows, clés protégées par DPAPI machine. Jamais réaffiché, jamais dans une adresse, un journal ou la
console. Perte du dossier de clés : le mot de passe ne se relit plus → ressaisir le mot de passe dans l'écran.

**Dossier des clés de la console (2026-11-22)** : `--envoi-codes`, `--depart-officine … --email` et `--creer-comptes … --envoyer-identifiants`
prennent les clés dans `--dossier-cles <chemin>` s'il est donné (le **même** dossier que `Ecrans:DossierCles` des écrans), sinon dans
`<--dossier ou PHARMA_CLOUD_DOSSIER>\cles-protection`. En **lecture** (`--depart-officine`, `--creer-comptes`), rien n'est jamais créé :
dossier absent ou sans clé → message clair (« aucune clé dans … (rien n'a été créé ; donnez … --dossier-cles … ») et l'e-mail ne part
pas (mot de passe de l'archive affiché, identifiants à transmettre à la main). En écriture (`--envoi-codes`), un dossier sans clé est
créé avec de nouvelles clés, après un avertissement à la console. **Protection indisponible** (dossier illisible, droits, DPAPI) : le
mot de passe est traité comme illisible (repli ou « Envoi des codes non réglé »), jamais une erreur serveur à chaque connexion ;
l'erreur n'est pas gardée (l'envoi suivant réessaie) ; enregistrement à l'écran refusé (« dossier des clés … introuvable ou illisible »).
Avertissement « réglage incomplet ou illisible » (et « mot de passe non déchiffrable ») au journal des écrans **une fois** par
changement du réglage relu, plus à chaque code envoyé par le repli.

**Comptes** : e-mail ET téléphone possibles depuis le 030 (contrainte `ck_compte_distant_contact` : au moins un) ; le 037 le constate,
ne modifie aucune ligne ; la console accepte `--telephone` et `--email` ensemble.

**Départ d'une officine** (console) : les variables `PHARMA_CLOUD_SMTP_*` restent prioritaires ; absentes, le mot de passe de l'archive
part par le compte SMTP du réglage « Envoi des codes » (mêmes clés du dossier du central).

**Gmail** : voir [poste-de-developpement.md](poste-de-developpement.md) § « Codes du central par Gmail » (mot de passe d'application).

## 3 nonies. Reste de S7.2 et S7.3 : remise à zéro d'un mot de passe, retrait d'un rattachement, message aux postes (réalisé en local le 2026-11-21)

Go du titulaire (« reste de S7.2 et S7.3 », hors SMS : aucun fournisseur). Script central **038** ; script local **160** (fermeture du
message) ; `002_tables_miroir.sql` **inchangé** (`sync_ordre_recu` n'est jamais envoyée). Aucun écran n'est en ligne.

| Route / maillon | Où | Règle |
|---|---|---|
| `/comptes?compte=…&action=mot-de-passe` (bouton « Mot de passe » du compte choisi) | écrans du central, **éditeur** | Motif (5 à 300 caractères), identifiant du compte **ressaisi**, code de confirmation ; « Remettre à zéro le mot de passe ». Son **propre** compte : aucun formulaire (« votre mot de passe se change par « Mot de passe » ») et refus par l'écran et par la base (`soi_meme`). Compte désactivé : refusé |
| `POST /actions/comptes/{compte}/mot-de-passe` | écrans du central | Mot de passe **provisoire** tiré par les écrans (16 caractères, même tirage que la console) ; seule l'empreinte BCrypt (coût 12) part vers `cloud_ecran_remise_mot_de_passe` : contrôles **avant** le code, puis empreinte remplacée, mot de passe **provisoire** (étape « mot de passe » obligatoire à la connexion suivante), échecs et verrouillage remis à zéro, **sessions ouvertes du compte fermées** (`revoquee`), codes en cours annulés ; journal des accès (éditeur, et compte remis à zéro : visible dans « Mon journal des accès ») et journal de sécurité (n° du compte, motif, sessions fermées) ; **jamais** le mot de passe ni son empreinte |
| `/comptes/mot-de-passe-affiche?compte=…&ref=…` | écrans du central, éditeur | Mot de passe provisoire montré **une seule fois** (mémoire du processus, 2 minutes, même session ; « Copier ») ; ensuite « déjà été affiché ». Jamais sur la page du code d'activation |
| `/comptes?action=creer` (« Ajouter un compte ») et `POST /actions/comptes/creer` (script central 039, 2026-11-21) | écrans du central, **éditeur** | Rôle (titulaire ou éditeur), identifiant (3 à 60 caractères, minuscules, chiffres, « . _ - »), nom, e-mail et/ou téléphone (au moins un : les codes du compte y partent), code de confirmation ; contrôles avant le code (identifiant pris, formes). Mot de passe **provisoire** tiré par les écrans, empreinte BCrypt seule en base, montré **une fois** sur `/comptes/mot-de-passe-affiche?…&cree=1` (« Compte créé ») ; changement obligatoire à la première connexion. Journaux : n° du compte et rôle seulement. Un titulaire est ensuite rattaché à son officine par le code tiré du poste. |
| `/mes-officines/{officine}/retirer` (lien « Retirer » de « Mes officines ») et `POST /actions/mes-officines/{officine}/retrait` | écrans du central, **titulaire** | Nom de l'officine **ressaisi** (casse ignorée), code de confirmation ; `cloud_ecran_titulaire_retirer_officine` : officine d'un autre compte, inconnue ou déjà retirée refusée (ouverture par la base), contrôles **avant** le code ; **effet immédiat** (chaque fonction revérifie le rattachement) ; ordres encore ouverts de ce compte pour l'officine **annulés et republiés** (même règle que le retrait depuis le poste, 034 ; auteur « titulaire à distance (rattachement retiré) ») ; journaux des accès et de sécurité. Pour revenir : nouveau code tiré sur le poste. **L'éditeur ne retire aucun rattachement** (la conception ne le prévoit pas : constaté, § 32.3 ne parle que du poste) |
| `/mes-officines/{officine}/ordres` › panneau « Message sur les postes » et `POST /actions/mes-officines/{officine}/message` | écrans du central, titulaire (droit `ordres`) | Message (200 caractères au plus, texte simple sur une ligne, sans lien), « Durée d'affichage » (liste bornée : 1 à 7 jours, sans heure calculée par les écrans, qui n'ont pas le fuseau de l'officine — 2026-11-22 ; la fin exacte, même heure N jours après l'envoi, est fixée par la base à l'envoi et affichée sur les postes à l'heure de l'officine), code de confirmation. Contrôlé par l'écran (`MessagePostes`), par la base (`cloud_message_poste_controle` dans `cloud_ecran_titulaire_envoyer_message` **et** dans la contrainte `ck_ordre_central_titulaire`) puis par le poste. Un seul message en attente par officine, 10 ordres par heure (messages compris), 24 heures pour être relevé ; publié par `ordre-v1`. Journal de sécurité : longueur et fin d'affichage, **jamais le texte** ; après un refus, le texte ne revient pas dans l'adresse |
| Réception au poste | API locale (`ExecuterOrdreCentral`) | Règles revérifiées (`MessagePostes.Lire`) ; fin déjà passée à l'horloge de l'officine : **refusé** ; sinon **appliqué tout de suite** (aucune confirmation) : « Appliqué » au central = **affiché** (résultat « affiché sur les postes jusqu'au … UTC ») |
| Pastille « Message » | poste, barre d'état, **tous les employés connectés** | `GET /api/etat-poste/message-central` (connexion seule) : le plus récent message appliqué, non fermé et pas échu (horloge de l'officine). Pastille grise (information) cliquable → petite fenêtre au-dessus de la barre (texte, « affiché jusqu'au … », reçu le ; « Ordres du central » avec le droit `admin.parametres` ; « Ne plus afficher » pour le **titulaire** de l'officine ; Échap, clic dehors ou « Fermer »). Regroupement « À traiter » respecté (voir regles-metier.md) |
| Fermeture | API locale `POST /api/etat-poste/message-central/{id}/fermer` | Titulaire seulement (403 sinon) ; `sync_message_central_fermer` (script 160) : le message disparaît de **tous** les postes ; journal des actions `message_central_ferme` (sans le texte) ; la fermeture ne remonte pas au central (le statut reste « Appliqué ») |

**Décisions (les plus sûres, prises sans question, go du titulaire)** :

1. **Mot de passe provisoire montré une fois à l'éditeur, jamais envoyé par le canal des codes du compte** : le code de connexion part
   déjà sur ce canal (e-mail) ; y envoyer aussi le mot de passe mettrait les deux facteurs dans la même boîte (une boîte compromise
   suffirait). Montré à l'éditeur seul, il se transmet de vive voix après vérification de l'identité ; l'éditeur ne peut pas s'en servir
   seul (le code part sur le contact du compte). SMS : aucun fournisseur.
2. **Verrou levé** par la remise à zéro (sinon le mot de passe provisoire resterait inutilisable jusqu'à 24 heures) ; compte désactivé :
   refusé (la remise ne réactive pas un compte).
3. Un éditeur peut remettre à zéro le mot de passe d'un **autre** éditeur (comme le contact d'un compte, S7.6), jamais le sien.
4. Message : **durée en liste bornée** (1 à 7 jours) plutôt qu'une date libre ; « lien » = protocole (`http:`, `mailto:`, `javascript:`…),
   `://`, `www.` ou nom de domaine courant (`.com`, `.net`, `.org`, `.fr`, `.dz`, `.info`, `.io`, `.app`, `.biz`, `.me`, `.co`, `.ly`,
   `.gl`, `.link`, `.xyz`) ; un autre domaine n'est pas reconnu, mais le texte est toujours affiché **en texte simple** (jamais cliquable).
5. Un nouveau message **remplace** le précédent sur les postes (le plus récent encore valable est affiché).
6. Libellé court « **Message** » (texte complet dans l'infobulle et la fenêtre) ; **au-delà de 6 pastilles grises** (6 + le message), toutes
   passent dans « À traiter » : la barre garde le cas le plus chargé mesuré le 2026-11-21.

## 3 decies. Import de comptes, durée du mot de passe provisoire, identifiant par e-mail, déconnexion après inactivité (réalisé en local le 2026-11-21)

Go du titulaire. Script central **040** (`040_import_comptes_duree_provisoire.sql`, après 039). Aucun écran n'est en ligne. Script central **041** (`041_delai_provisoire_comptes_anterieurs.sql`, après 040, revue de code du 2026-11-22) : la durée de vie d'un mot de passe provisoire part au plus tôt de son passage (délai de grâce des comptes créés avant le contrôle).
Script central **042** (`042_deconnexion_motif_inactivite.sql`, après 041, recette du 2026-11-22) : la page fermée à l'échéance
d'inactivité est notée au journal des accès comme une expiration par inactivité (motif vérifié par la base, à 30 s près).

| Route / maillon | Où | Règle |
|---|---|---|
| `/comptes?action=importer` (« Importer des comptes ») et `POST /actions/comptes/importer/apercu` | écrans du central, **éditeur** | Fichier CSV (UTF-8 avec ou sans BOM, 128 Ko et **200 comptes** au plus), ligne d'en-tête `role ; identifiant ; nom ; email ; telephone` (ordre libre, « rôle », « téléphone », « e-mail » acceptés ; séparateur « ; » ou « , », celui de l'en-tête ; champs entre guillemets permis). **Aperçu** ligne par ligne dans la colonne de gauche (seul son cadre défile) : forme (colonnes, guillemet), identifiant, **doublon dans le fichier**, **identifiant déjà pris** (base), nom, rôle, aucun contact, e-mail, téléphone. **Aucun code** demandé ni consommé. L'aperçu reste **en mémoire du processus** (15 minutes, même session ; un seul à la fois) : l'adresse ne porte qu'une référence tirée au sort, jamais les lignes. Seul ce dépôt peut dépasser 16 Ko (limite relevée avant la lecture du formulaire) |
| `POST /actions/comptes/importer` | écrans du central, éditeur | Case « Envoyer l'identifiant par e-mail » (**cochée** par défaut), **un seul code** de confirmation pour tout le fichier. Nouvel avis de la base, puis mots de passe provisoires tirés (16 caractères), empreintes BCrypt seules vers `cloud_ecran_comptes_importer` : **tout ou rien** (une ligne devenue invalide : rien n'est créé, l'aperçu montre la ligne). Résultat sur `/comptes/mot-de-passe-affiche?ref=…&import=1` |
| `/comptes/mot-de-passe-affiche` | écrans du central, éditeur | Liste montrée **une fois** (mémoire, 2 minutes, même session) : identifiant, rôle, mot de passe provisoire, « identifiant envoyé par e-mail : oui / non (case décochée) / non (aucune adresse) / échec », « mot de passe : envoyé par SMS / à transmettre par SMS (manuel) / à transmettre (manuel, aucun téléphone) » ; bouton « Copier » (tout le tableau en texte, tabulations). Même page pour la création unitaire (`&cree=1`) et la remise à zéro (un compte : mot de passe en grand). Jamais en base (empreintes seulement), jamais au journal |
| E-mail de l'identifiant | écrans (et console) | Par le compte SMTP du réglage « Envoi des codes ». Contient l'identifiant, le rôle, l'adresse des écrans (`Ecrans:AdressePublique`, https seulement ; sinon « l'adresse vous sera communiquée par l'éditeur ») et la phrase « Le mot de passe provisoire vous sera transmis séparément ». **Le mot de passe ne part jamais par e-mail.** Un échec d'envoi n'annule rien (« échec » dans la liste). Résultat noté au journal des accès du compte (`identifiant_envoi`, `email:ok` / `email:echec`) |
| Mot de passe par SMS | écrans (et console) | Si le compte a un téléphone **et** qu'un fournisseur SMS est en service (`IEnvoiSmsMotDePasse`) : envoi automatique (`provisoire_envoi`, `sms:…`). Aujourd'hui aucun fournisseur (`EnvoiSmsMotDePasseIndisponible`) : « à transmettre par SMS (manuel) » |
| Tableau « Comptes » | écrans du central, éditeur | Colonne « Mot de passe » : « provisoire (expire le …) », « provisoire expiré », rien s'il est choisi (`cloud_ecran_comptes_liste`). Compte provisoire (expiré ou non) : lien « **Régénérer le mot de passe** » vers la remise à zéro (038) avec le motif prérempli « Mot de passe provisoire expiré » (ou « Nouveau mot de passe provisoire »), modifiable, et la case « Renvoyer l'identifiant par e-mail » (cochée) |
| « Ajouter un compte » (039) | écrans du central, éditeur | Case « Envoyer l'identifiant par e-mail » (cochée) ; même transmission que l'import |
| Connexion | écrans du central | Mot de passe **juste** mais provisoire non utilisé depuis plus que la durée réglée (`coalesce(mot_de_passe_change_le, cree_le) + durée`) : refusé avec « Mot de passe provisoire expiré : demandez à l'éditeur une remise à zéro. » (journal des accès : `connexion` / `provisoire_expire`) ; mot de passe faux : message habituel (rien n'est dit sur l'état du compte) |
| « Envoi des codes » › « Mots de passe provisoires » et `POST /actions/envoi-codes/duree` | écrans du central, éditeur | Durée de vie d'un mot de passe provisoire non utilisé : **1 à 30 jours, 7 par défaut** ; code de confirmation ; journal de sécurité (ancienne et nouvelle durée). S'applique aux comptes créés à l'écran, importés, créés par la console et remis à zéro (la remise repart pour une durée complète) |
| « Envoi des codes » › « Sécurité des sessions » et `POST /actions/envoi-codes/inactivite` | écrans du central, éditeur | Déconnexion après inactivité **par rôle** : **5 à 60 minutes**, éditeur **15**, titulaire **30** par défaut ; code de confirmation ; journal de sécurité. Effet dès la requête suivante de chaque session |
| Sessions ouvertes | base (`cloud_ecran_session_valable`, remplacée par 040) | **Un utilisateur actif n'est jamais déconnecté** (décision du titulaire du 2026-11-21) : plus de durée maximale (2 h / 8 h abandonnées) ; chaque requête de l'utilisateur repousse l'échéance (`expire_le` glissante = maintenant + inactivité du rôle) ; seule l'inactivité ferme la session (motif `inactivite`, journal `session_expiree` / `inactivite`). Étapes « code » et « mot de passe à changer » : 10 minutes, inchangées |
| Bandeau « Rester connecté » | page (`ecrans.js`, en-tête `data-session-restant`) | Une minute avant l'échéance : bandeau « Vous allez être déconnecté dans 60 s » (au-dessus de la page, sans changer sa hauteur) et bouton « **Rester connecté** » (`POST /actions/activite`, jeton anti-falsification, rend les secondes restantes). Clic, touche, molette, défilement dans la page : signal d'activité **une fois par minute au plus** ; aucune requête sans action de l'utilisateur. À l'échéance : la page masque ses données et se déconnecte d'elle-même (`POST /actions/deconnexion`, motif `inactivite`, permis sans session) → « Session fermée après inactivité : reconnectez-vous. » |
| Console | `Pharma.Cloud.Api.exe --creer-comptes <fichier.csv> --auteur <nom> [--envoyer-identifiants] [--adresse-ecrans https://…] [--dossier <dossier du central>] [--dossier-cles <dossier des clés des écrans>]` | Connexion du propriétaire, **aucun code** ; mêmes contrôles, tout ou rien (`cloud_compte_distant_creer_lot`) ; liste identifiant + mot de passe provisoire affichée **une fois** ; identifiant par e-mail si demandé (variables `PHARMA_CLOUD_SMTP_*`, sinon réglage « Envoi des codes ») |

**Décisions prises sans question (les plus sûres)** :

1. **Refus d'expiration seulement après un mot de passe juste** : un mot de passe faux garde le message habituel, rien n'est appris sur
   l'état d'un compte ; aucun échec n'est compté pour un provisoire expiré.
2. **Contact pour l'e-mail d'une remise à zéro** : la base ne le rend que pour un compte remis à zéro il y a **2 minutes au plus**
   (`cloud_ecran_comptes_destinataire_remise`) ; jamais le contact complet d'un compte quelconque.
3. **Signal d'activité** = simple passage par le contrôle d'accès (lecture de la session) ; il n'existe aucune requête automatique.
4. **Adresse des écrans** dans l'e-mail : réglage facultatif `Ecrans:AdressePublique` (https seulement), sinon texte générique.
5. **Gardes de rejeu** dans `030` : rejouer `030` après `040` ne ramène pas les anciennes définitions.
6. Limites de codes inchangées (5 codes par compte et par quart d'heure ; 20 actions « code » par adresse et par 5 minutes).

## 3 undecies. Réseau d'officines RS3a : charte et réseaux par défaut (réalisé en local le 2026-11-29, script central 047)

Décision du titulaire (« ok central », 2026-11-29) : la gestion des réseaux se fait sur les écrans du central ; le poste garde la
recherche au comptoir, les réglages locaux du partage et les notifications.

| Écran | Route | Rôle |
|---|---|---|
| Réseaux d'officines (lien depuis le tableau de bord) | `/mes-officines/{officine}/reseaux` | titulaire, droit « ordres » |
| Charte des réseaux | `/mes-officines/{officine}/charte` | titulaire, droit « ordres » |

- **Charte** : version courante (la plus haute de `reseau_charte`), texte affiché dans le seul cadre qui défile ; signée officine par
  officine, case « J'ai lu la charte et je m'engage à la respecter » cochée et code de confirmation (`/actions/mes-officines/{officine}/charte`) ;
  version lue renvoyée avec le formulaire : une version publiée entre-temps est refusée (« relisez »).
- **Réseaux par défaut** : une ligne par niveau (national, région, wilaya, daïra, commune), réseau déduit de la localisation saisie
  sur le poste ; « Indisponible » si la wilaya (ou la commune du référentiel, pour la daïra et la commune) manque. Entrée
  (`…/adhesion`) et départ (`…/depart`) réseau par réseau, code de confirmation ; entrée refusée tant que la charte n'est pas signée.
  Une adhésion qui ne correspond plus à la localisation est retirée par le central (journal de l'officine).
- Refus et décisions au journal des accès (`reseau_charte`, `reseau_adhesion`, `reseau_depart`) et au journal de l'officine.

## 3 duodecies. Réseau d'officines RS3b : réseaux d'entraide (réalisé en local le 2026-11-29, script central 049)

| Écran | Route | Rôle |
|---|---|---|
| Réseaux d'entraide (lien depuis « Réseaux d'officines ») | `/mes-officines/{officine}/entraide` (onglets `?onglet=demandes`, `?onglet=nouveau`) | titulaire, droit « ordres » |
| Réseaux d'entraide publics | `/mes-officines/{officine}/entraide-liste` (recherche, 10 par page) | titulaire, droit « ordres » |

- **Mes réseaux** : intitulé, visibilité, nombre de membres, wilayas, date de création, demandes ouvertes ; inviter une pharmacie
  (code d'invitation tiré par l'écran, affiché une seule fois, 7 jours, usage unique ; la base ne garde que son empreinte) ; quitter un
  réseau (un réseau resté à un seul membre est dissous).
- **Demandes** : reçues (réseaux dont l'officine est membre : pharmacie demandeuse, sa wilaya, acceptations / membres) et envoyées ;
  réponse « accepter » ou « refuser » pour l'officine ; entrée quand tous les membres ont accepté, un refus clôt la demande ; 7 jours.
- **Nouveau** : créer un réseau (intitulé 3 à 60 caractères, unique sans casse ni accents, public ou privé ; charte signée exigée) ;
  rejoindre avec un code d'invitation reçu.
- **Liste publique** : réseaux publics seulement (intitulé, nombre de membres, wilayas des membres, date de création ; jamais les
  officines) ; demande d'entrée (charte signée).
- Actions (POST, code de confirmation) : `/actions/mes-officines/{officine}/entraide-creer`, `-demander`, `-rejoindre`, `-repondre`,
  `-inviter`, `-quitter` ; refus et décisions au journal des accès (`entraide_*`) et au journal de l'officine.

## 3 terdecies. Référentiels proposés par le central, lot RS3d (réalisé en local le 2026-11-29, script central 051)

| Écran | Route | Rôle |
|---|---|---|
| Référentiels (lien depuis le tableau de bord) | `/mes-officines/{officine}/referentiels` | titulaire, droit « ordres » |

- Une ligne par référentiel (régions, wilayas, daïras, communes) : date des dernières empreintes reçues (ou « jamais », ou « non
  comparable »), lignes à ajouter, à corriger, en trop et, parmi elles, retirables (inutilisées) ; version de la référence.
- « Proposer la mise à jour » (`/actions/mes-officines/{officine}/referentiel`, code de confirmation) : ordre(s) « referentiel » relevés
  par l'officine et confirmés par son titulaire sur le poste (écran « Ordres du central », aperçu des changements). Refus : aucun
  écart, déjà en cours, refus mémorisé pour cette version, 3 propositions par heure ; au journal des accès (`referentiel_titulaire`).

## 3 quaterdecies. Écrans de l'éditeur pour le réseau (réalisé en local le 2026-11-29, script central 052)

| Écran | Route | Rôle |
|---|---|---|
| Noms refusés (menu « Noms refusés ») | `/noms-refuses` (filtre « contient », catégorie, 20 par page) | éditeur |
| Référence des référentiels (menu « Référentiels ») | `/reference-referentiels` | éditeur |
| Recherche dans les réseaux (menu « Recherche réseaux », script 062) | `/recherche-reseaux` (interrupteur « RS4 activé », code de confirmation) | éditeur |

- **Noms refusés** (décision N1) : nom, catégorie (marque, laboratoire, grossiste, mot injurieux, autre), date, auteur, nombre de
  réseaux d'entraide existants dont l'intitulé le contient (ils ne changent pas) ; ajout (`/actions/noms-refuses/ajouter`) et retrait
  (« Retirer » sur la ligne, puis `/actions/noms-refuses/retirer`), code de confirmation ; journal des accès `nom_refuse`.
- **Référence des référentiels** (décision R5) : version courante, historique (version, source, date, auteur) ; « Publier une nouvelle
  version » (`/actions/reference/publier`, source de 5 à 300 caractères, code de confirmation) ; journal `reference_publiee`. Les
  données de la référence restent mises à jour par script du central, à passer avant de publier.

## 3 quindecies. Votes, signalements, plaintes et sanctions des réseaux, lot RS3c (réalisé en local le 2026-11-29, script central 053)

| Écran | Route | Rôle |
|---|---|---|
| Votes, signalements et plaintes (lien depuis « Réseaux d'entraide ») | `/mes-officines/{officine}/entraide-votes` (onglets `?onglet=proposer`, `?onglet=signalements`, `?onglet=plaintes`) | titulaire, droit « ordres » |
| Dossiers réseau (menu de l'éditeur) | `/dossiers-reseau` | éditeur |

- **Votes** : votes ouverts et clos depuis 30 jours des réseaux d'entraide de l'officine (objet, motif, réponse du membre visé, échéance,
  résultat publié à la clôture seulement : pour, contre, abstentions sur les votants possibles) ; voter (bulletin secret) ; répondre
  quand l'officine est visée. **Proposer** : expulsion d'un membre (motif choisi, précision), nouvel intitulé, nouvelle visibilité.
- **Signalements et membres** : signalements de l'officine et des membres de ses réseaux d'entraide (règle, faits sans détail de
  stock, suite donnée, suspension) ; membres de chaque réseau avec l'ancienneté et les signalements des 90 derniers jours (E9).
- **Plaintes** : plaintes déposées et plaintes confirmées qui visent l'officine ; porter plainte (faits vérifiables à cocher), résultat
  immédiat (confirmée, infirmée, non vérifiable).
- **Dossiers réseau** (éditeur) : récidives dans les réseaux par défaut ; décision (exclusion de 6 mois ou classement) avec un motif
  notifié à l'officine, code de confirmation.
- Actions (POST, code de confirmation) : `/actions/mes-officines/{officine}/vote-proposer`, `vote-voter`, `vote-repondre`,
  `plainte-porter` ; `/actions/dossiers-reseau/{dossier}/decision` ; refus et décisions au journal des accès (`reseau_vote`,
  `reseau_plainte`, `reseau_dossier`) et au journal de l'officine.

### Faute grave et résultats de vote (écrans, réalisé en local le 2026-11-29, scripts centraux 058 à 060)

| Écran | Route | Rôle |
|---|---|---|
| Faute grave (5e onglet de « Votes, signalements et plaintes ») | `/mes-officines/{officine}/entraide-votes?onglet=fautes` | titulaire, droit « Réseaux d'officines » |
| Fautes graves (bouton depuis « Dossiers réseau » ; l'onglet « Dossiers réseau » reste surligné) | `/fautes-reseau` | éditeur |

- **Faute grave, membre** : suivi des demandes de l'officine (fonction `cloud_ecran_titulaire_reseau_fautes`) puis formulaire (fonction `cloud_ecran_titulaire_reseau_faute_grave`) : réseau, membre visé, motif en liste fermée
  (divulgation des données, usurpation d'identité, fraude ou falsification), faits (10 à 500 caractères, sans balise), code de confirmation (`ChampCode`), saisie gardée après un refus (`SaisiesGardees`, formulaire « faute-grave »).
  Action `/actions/mes-officines/{officine}/faute-grave`. Succès : « Demande transmise à l'éditeur ; le vote ne s'ouvrira que si la faute est prouvée. »
- **Faute grave, éditeur** : liste paginée (20 par page, ouvertes d'abord, fonction `cloud_ecran_editeur_reseau_fautes`) et décision « prouvée » ou « non prouvée » avec un motif de 5 à 300 caractères et le code de confirmation
  (fonction `cloud_ecran_editeur_reseau_faute_decider`, action `/actions/fautes-reseau/{faute}/decision`, rôle éditeur revérifié). La page est dans la liste fermée de l'éditeur (`SessionsEcrans`).
- **Messages** : `vote_rappel` (expulsion sans rappel à l'ordre : utiliser la demande pour faute grave), `vote_intitule_indisponible` et `entraide_intitule_indisponible` (« Cet intitulé n'est pas disponible. », remplacent `nom_officine` et
  `nom_pris`), `faute_*` (membre : reseau, petit, vise, motif, texte, deja_ouverte), `fautediteur_*` (éditeur : faute, decision, texte, reseau).
- **Votes** : sous 4 votants possibles, « Adopté » ou « Rejeté » seulement (colonnes `pour`, `contre`, `abstentions` NULL, jamais lues comme entiers) ; plainte reçue : « Non communiquée » pour la pharmacie plaignante ;
  motif d'un vote d'expulsion « Faute grave » ; suivi des fautes : colonne `motif_faute`. Les lectures d'entiers non nuls de `DepotEcrans` (ordres, retraits, références, import) sont tolérantes au NULL.
- **Non vérifié sans base** : les rendus (captures clair et sombre, 0 px de défilement à 1366×768 et 1536×890) et les appels réels aux fonctions 058 à 060 sont à faire par la session principale.
- **Recherche dans les réseaux (éditeur, script 062, lot RS4, 2026-11-29)** : menu « Recherche réseaux » (`/recherche-reseaux`, éditeur seulement) : état de l'interrupteur « RS4 activé » (**désactivée par défaut**), date et auteur du dernier changement, bouton « Activer » (avec la **case obligatoire « Les conditions R1 à R5 sont levées »**, vérifiée en base) ou « Désactiver » (sans case) avec un **code de confirmation** (« Envoyer un code » dans le formulaire), rappel des conditions R1 à R5 à lever avant d'activer (repliable) et des limites par défaut (50 par jour, 10 par minute, 3 quantités par produit, plafond de 5 boîtes, 20 officines au plus), réglables à l'écran dans le cadre « Limites par défaut » (bornes contrôlées par la base, code de confirmation, saisie gardée). Désactivée : le serveur central refuse les recherches hors groupe (`indisponible_rs4`) et les postes n'affichent rien. Écran fixe, sans défilement.
- **Vocabulaire commun avec le poste (2026-11-29, script 061)** : l'adhésion se fait ici, aux écrans « Réseaux » du titulaire ; le poste (Administration › Réseau d'officines) montre en lecture seule, dans « Mes réseaux »,
  les réseaux par défaut (national, région, wilaya, daïra, commune) et d'entraide dont l'officine est membre, la charte et l'état du groupe, relus ici par la fonction `cloud_poste_reseau_mes_reseaux`. Mêmes mots des deux côtés.
- **Réseaux par poste (« go réseaux sur poste », 2026-11-29, script 066)** : rejoindre un réseau reste ici (charte, vote, invitation). **Quitter** un réseau (par défaut ou d'entraide) peut se faire **aussi depuis le poste**, par un employé qui a le droit « Régler le réseau d'officines » et qui ressaisit son mot de passe : le central applique alors **les mêmes règles que les écrans du titulaire** (départ, dissolution s'il ne reste qu'un membre, votes visant le partant annulés, demandes conclues sans lui ; retrait de l'adhésion d'un réseau par défaut) et note au journal « depuis le poste, employé n° X » (événements `reseau_defaut_depart_poste` et `entraide_depart_poste`, numéro seulement). Le poste règle aussi, réseau par réseau, une **exception** au réglage de la catégorie (activé, exclusions, plafond, réserve, recherches par jour) que le central applique avant de répondre aux autres officines ; aucun écran du central ne la modifie.

## 3 sexdecies. Droit « Réseaux d'officines » (réalisé en local le 2026-11-29, script central 055)

- Les écrans des réseaux (Réseaux d'officines, Charte, Réseaux d'entraide, Réseaux publics, Votes, signalements et plaintes) exigent le
  droit **« reseaux »** du compte sur l'officine, et non plus « ordres ». Il s'accorde **seulement depuis le poste de l'officine** :
  Administration › Synchronisation › Accès à distance, case « Réseaux d'officines ». Refus : « droit « Réseaux d'officines » non
  accordé depuis le poste de l'officine ».
- Les **référentiels** (écarts, proposition de mise à jour) gardent le droit « ordres » : ils envoient des ordres à l'officine.
- Transition : un compte qui avait « ordres » sur une officine a reçu « reseaux » au passage du script 055 (journal de sécurité).
## 3 septdecies. Menu « Réseaux » du titulaire (réalisé en local le 2026-11-29, script central 056)

Demande du titulaire : « je ne comprends pas le central, où sont les réseaux ». Les écrans des réseaux ne s'atteignaient que par Mes
officines → officine → Tableau de bord → « Réseaux d'officines ».

| Écran | Route | Rôle |
|---|---|---|
| Réseaux (menu du haut du titulaire) | `/reseaux` | titulaire |

- Une ligne par officine rattachée au compte (50 au plus, par nom) : charte (signée et version, ou « À signer »), nombre de réseaux par
  défaut rejoints, de réseaux d'entraide, demandes d'entrée à traiter, votes ouverts, signalements des 30 derniers jours ; liens directs :
  Réseaux par défaut, Charte, Réseaux d'entraide, Votes et plaintes.
- **Officine sans le droit** : la ligne dit « Droit non accordé depuis le poste de l'officine : Administration › Synchronisation › Accès
  à distance » (jamais une page « Refusé »). Accès = droit « reseaux » (script 055) ; « ordres » seul n'ouvre pas les réseaux.
- Encadré « Comment ça marche » : localisation et partage réglés sur le poste ; charte d'abord ; réseaux par défaut ; réseaux d'entraide ;
  recherche d'un produit sur le poste.
- Lecture seule (`cloud_ecran_titulaire_reseaux_resume`), notée au journal des accès (`reseaux_resume`) ; aucune donnée de stock.

## 3 octodecies. Design du central et lecture de la charte (réalisé en local le 2026-11-29, script central 057)

Propositions de design 1, 2, 3, 4, 5, 6, 7 et 8 (partie central) validées par le titulaire (« go all », 2026-11-29) ; 9 pour le poste.
Rendu statique, aucun JavaScript nouveau.

- **Un seul bouton d'action en haut à droite (proposition 5)** : composant `MenuPlus` (`<details>`/`<summary>`, HTML seul, sans script ;
  Tab puis Entrée ou Espace, contour ambre). Le bouton visible est l'action principale, les liens secondaires sont dans « Plus » : Réseaux
  d'entraide (visible) et « Réseaux par défaut » ; Réseaux par défaut (visible) et « Charte » ; tableau de bord (Réseaux d'officines visible ;
  Référentiels et Journal des accès dans « Plus ») ; Mes officines (Rattacher visible ; Vue d'ensemble et Réglages communs dans « Plus »).
  Le menu s'ouvre au clic sur « Plus » et se referme au même clic (pas de fermeture au clic ailleurs : cela demanderait du script).
- **Code de confirmation dans le formulaire (proposition 6)** : le champ « Code de confirmation reçu » porte son bouton « Envoyer un code »
  (composant `ChampCode`, attribut `formaction` vers `actions/code-action`, sans validation des autres champs) ; le bouton « Recevoir un code
  de confirmation » du haut disparaît sur Charte, Réseaux par défaut, Réseaux d'entraide (liste, publics, votes), Référentiels, Noms refusés,
  Référence des référentiels et Dossiers réseau. Après l'envoi la page revient sur elle-même et dit, sous le champ, le canal masqué :
  « Code envoyé par e-mail à a•••@•••.dz, valable 5 minutes, usage unique. » (première lettre et fin du domaine seulement ; SMS : deux
  derniers chiffres). La touche Entrée valide le formulaire (bouton invisible `SoumissionParDefaut` placé en premier), elle n'envoie jamais un code.
  Les écrans qui ne sont pas du réseau (Comptes, Envoi des codes, Ordres, Retrait, Réglages communs, actions sensibles de l'éditeur) gardent
  leur bouton du haut.
- **Saisie gardée côté serveur (revue I7)** : après un refus (`?erreur=`) ou « Envoyer un code », le texte tapé revient dans le formulaire.
  Il est gardé en mémoire du serveur (`SaisiesGardees`, sur le modèle de `CodesAffiches`) : référence aléatoire de 32 caractères dans
  l'adresse (`s`), 10 minutes, même session, même page, un exemplaire par session et par formulaire (8 au plus par session), valeurs de
  1 100 caractères au plus. Jamais de texte dans l'adresse. Jamais gardés : mots de passe, code de confirmation, code d'invitation,
  ressaisies de confirmation, jeton anti-falsification. Un formulaire se désigne par un champ caché `formulaire` ; une réussite oublie sa saisie.
  Le script du navigateur (`ecrans.js`) exclut aussi `invitation` de sa propre copie.
- **Zones de saisie des textes libres (2026-11-30, « go zones de saisie »)** : les textes libres ne sont plus des champs d'une ligne mais
  des zones `ZoneTexte` (`textarea`, 4 lignes) : précision d'une proposition de vote (300), précisions d'une plainte (500), faits d'une faute
  grave (10 à 500), réponse du membre visé (1 000), décision d'un dossier et d'une faute grave par l'éditeur (5 à 300), source de la référence
  des référentiels (5 à 300), motif d'une remise de mot de passe (5 à 300), motif du rejet d'une liste de garde (3 à 300, comme la base, script 064) et motif des actions
  sensibles de l'éditeur (`FormulaireAction` : créer une officine, nouveau code, révoquer un certificat ou un serveur, 5 à 300). Limites
  inchangées (`minlength`, `maxlength`). Avec `ecrans.js` (partie 6) : la zone grandit avec le texte jusqu'à 8 lignes puis défile, et cesse
  de grandir plus tôt si la page devait défiler ; compteur « 123 / 500 » sous la zone, à droite (`.detail`, `.texte-attention` dès 90 %) ;
  la touche Entrée n'insère rien et **envoie le formulaire** comme l'ancien champ d'une ligne (premier bouton d'envoi du formulaire, par
  `requestSubmit` : la validation du navigateur reste, un champ obligatoire vide ou un code de confirmation manquant bloque l'envoi), un
  texte collé sur plusieurs lignes est remis sur une ligne ; la longueur minimale (`minlength`) est contrôlée par le script
  (`setCustomValidity`), le navigateur ne la contrôlant plus sur un texte réécrit ; les tableaux et panneaux qui défilent gardent leur
  position quand la zone change de hauteur, et une zone déjà bridée ne grandit plus à chaque frappe (revue du 2026-12-01). Sans script : zone de 4 lignes
  redimensionnable jusqu'à 8, compteur masqué. Le serveur web remplace chaque retour à la ligne par une espace avant la base
  (`TexteSaisi.UnParagraphe`). Dans un formulaire en grille (`.formulaire-action`), les champs voisins s'alignent en haut. Le message
  sur les postes (Ordres à distance, 200 caractères, bandeau d'une ligne sur les postes) reste un champ d'une ligne : exception écrite
  dans `ZonesTexteEcransTests` (une zone ferait défiler l'écran de 27 px à 1 366 × 768).
  **Mesures du 2026-12-01** (correctif de la revue : la mesure du 2026-11-30, « 0 px partout à 1 536 × 890 », avait été faite sans les
  données qui font apparaître les formulaires) : instance des écrans sur une base jetable avec un dossier, une faute grave, une liste de
  garde à contrôler et un vote visant l'officine ; défilement de la page au chargement, identique en clair et en sombre ; entre
  parenthèses, estimation avec un champ d'une ligne à la place de la zone :

  | Écran (zone) | 1 536 × 890 | 1 366 × 768 |
  | --- | --- | --- |
  | Dossiers réseau (décision) | 0 px | 125 px (34) |
  | Fautes graves, éditeur (décision) | 9 px (0) | 184 px (93) ; tableau coupé à droite (défile dans son cadre) |
  | Référence des référentiels (source) | 0 px | 33 px (0) |
  | Comptes, remise du mot de passe (motif) | 0 px | 0 px |
  | Pharmacies de garde, liste à contrôler (motif du rejet) | 32 px (0) | 207 px (116) |
  | Créer une officine (motif) | 0 px | 136 px (45) |
  | Nouveau code, révoquer certificat, révoquer serveur (motif) | 0 px | 58 px (0) |
  | Votes, réponse du membre visé | 3 px (0) | 167 px (76) |
  | Proposer un vote (précision) | 0 px | 58 px (0) |
  | Plaintes (précisions) | 0 px | 160 px (160) |
  | Faute grave, titulaire (faits) | 75 px (0) | 239 px (148) |
  | Ordres à distance (message, champ d'une ligne) | 0 px | 0 px |

  Aucun défilement horizontal de la page. À 1 536 × 890, la zone remplie grandit jusqu'à 8 lignes sans faire défiler la page ; quand la
  page défile déjà, elle reste à 4 lignes et son texte défile dedans. **À DÉCIDER par le titulaire** : défilement de la page dû aux
  zones à 1 536 × 890 (fautes graves, gardes, votes, faute grave) et, à 1 366 × 768, défilement déjà présent avec un champ d'une ligne
  sur 7 écrans (en-tête du central sur deux lignes à cette largeur), aggravé par les zones (règle « écran sans défilement, formulaire
  ouvert toléré »).
  **Suite donnée (2026-12-01, après la validation de la maquette A de la caisse)** : la règle « écran sans défilement » est appliquée au
  central sans tolérance, voir « Écrans sans défilement (2026-12-01) » ci-dessous.

- **Écrans sans défilement (2026-12-01)** : mesure refaite sur une base jetable (copie de la sauvegarde de `pharmacie_cloud_dev`, mêmes
  données : un dossier, une faute grave, une liste de garde à contrôler, un vote visant l'officine), 1 536 × 890 et 1 366 × 768, clair et
  sombre identiques : **0 px de défilement de la page et 0 px horizontal sur tous les écrans du tableau ci-dessus, fenêtres fermées et
  ouvertes** (0 px aussi dans chaque fenêtre). Ce qui change :
  - **En-tête sur une ligne** (74 px) à toutes les largeurs : le compte devient un menu « Nom ▾ » (`details`, sans script) qui regroupe
    « Mot de passe », le choix de l'affichage et « Se déconnecter » (le formulaire `form-deconnexion` de la déconnexion après inactivité est
    gardé) ; sous 1 500 px de large, domaines resserrés et nom du logiciel coupé par « … » s'il manque de la place. — `Composants/Mise/MiseEnPage.razor`
    **Corrigé le 2026-12-01 (soir)** : à 1 536 × 890, l'en-tête de l'éditeur (8 domaines) débordait de 65 px (bouton du compte sorti de
    53 px à droite), le resserrement ne s'appliquant que sous 1 500 px. Désormais : domaines resserrés jusqu'à 1 700 px, marque
    réductible à toutes les largeurs, nom du compte coupé par « … » en dernier recours (nom complet et identifiant au survol), liens et
    bouton du compte de 44 px, en-tête de 73 px (voir docs/charte-graphique.md). Captures et mesures avant et après :
    `C:\MesAtlassian\essai-v28-captures\2026-12-01-entete-central\`.
  - **Formulaires longs en fenêtre** (`Composants/Partages/FenetreFormulaire.razor`, adresse `?fenetre=…`, sans script ; « Fermer » ou Échap
    reviennent à l'écran sans la fenêtre ; la fenêtre se rouvre d'elle-même quand la saisie revient du serveur après un refus ou
    « Envoyer un code ») : décision d'un dossier réseau et d'une faute grave (bouton « Décider » sur la ligne à décider, la plus ancienne),
    rejet d'une liste officielle de gardes (« Rejeter la liste… »), « Voter » et « Répondre » sur la ligne du vote, « Porter plainte contre
    un membre… » et « Nouvelle demande pour faute grave… » sur leur onglet. Règles inchangées (code de confirmation, motifs, ordre de décision).
  - **Fautes graves (éditeur)** : motif et faits dans une colonne, faits et décision coupés (texte entier au survol) : plus de tableau coupé à droite.
  - **Actions sensibles** (`FormulaireAction` : créer une officine, nouveau code, révoquer) : étape « 1. Code de confirmation » sur une ligne.
  - **Proposer un vote** : bouton « Ouvrir le vote » sur la ligne du code de confirmation.
  Captures avant et après : `C:\MesAtlassian\essai-v28-captures\2026-12-01-caisse-A\central\` (`avant-…`, `apres-…`).

- **Accueil du titulaire (`/mes-officines`)** : carte « À faire » au-dessus du tableau (chartes à signer, demandes d'entrée, votes
  ouverts de toutes ses officines, trois tuiles qui mènent chacune à son écran : l'officine concernée si elle est seule, sinon la page
  Réseaux). Même fonction que la page Réseaux (`cloud_ecran_titulaire_reseaux_resume`, script 056), appelée seulement si le compte a au
  moins une officine ; une officine sans le droit « Réseaux d'officines » est comptée à part, jamais « rien à faire ».
- **États vides utiles** (composant `EtatVide`) : raison et 1 à 3 étapes cliquables dans l'ordre, sur Mes officines, Réseaux, réseaux par
  défaut, entraide (réseaux, demandes, liste publique), votes, signalements, plaintes, noms refusés et référence des référentiels.
- **Ligne d'étapes « Localisation › Charte › Réseaux »** en haut des pages Réseaux par défaut et Charte, à la place de la phrase d'alerte.
- **Fil d'Ariane** sous la barre (Mes officines › officine › Réseaux › page) et onglet du menu juste (« Réseaux » actif sur les pages
  réseaux d'une officine) ; il remplace les boutons « Mes officines » et « Tableau de bord ». Le nom de l'officine est lu en base
  (jamais dans l'adresse) et gardé 5 minutes en mémoire par session. Référentiels, journal, ordres : onglet « Mes officines ».
- **Tableau sans ligne** : jamais d'en-tête, seulement le message ou l'état vide.
- **Accessibilité (central)** : contour de focus ambre de 3 px, zone de clic des cases d'au moins 32 px, textes d'aide en `--texte-2`.
- **Charte par parties (script 057)** : la charte s'affiche partie par partie (une par article), « Partie précédente » et « Partie
  suivante » (`/mes-officines/{officine}/charte?partie=N`) ; chaque partie affichée est enregistrée comme lue
  (`cloud_ecran_titulaire_charte_lire`, notée au journal des accès, événement `reseau_charte_lecture`) ; la case, le code et le bouton
  « Signer » n'apparaissent qu'à la dernière partie ; la base refuse la signature si toutes les parties n'ont pas été affichées par CE
  compte pour CETTE officine (`charte_non_lue`) ou si 2 minutes (réglage) ne se sont pas écoulées depuis le premier affichage ou 15 secondes sur la dernière partie ; la partie suivante n'est affichée qu'après 15 secondes sur la précédente (message « Prenez le temps de lire cette partie »)
  (`charte_lecture_trop_rapide`, « signature possible à partir de HH:MM »).
- **Charte version 2 (2026-11-30, script central 078)** : une officine qui a signé la version 1 n'a rien à relire ni à signer ; la page
  Charte le dit en sous-titre (« la signature de la version 1 pour cette officine (le …) reste valable ; aucune nouvelle signature n'est
  demandée »), sans case ni code, et la charte se relit librement ; le menu « Réseaux » montre « Signée (v1) le … » (colonne
  `charte_version_signee` du résumé). Les nouveaux signataires lisent et signent la version 2.

## 3 novodecies. Code réservé à l'action, objet du mail, expéditeur et expiration (réalisé en local le 2026-11-29, aucun changement de SQL)

Liste fermée d'actions (`Codes/ActionsCode.cs`) : chaque demande de code porte une action. Le bouton « Envoyer un code »
(`ChampCode` — seul composant du code depuis la refonte du 2026-12-02, `DemandeCode` retiré —, `FormulaireAction`, et le bouton de `ReglagesCommuns`) envoie l'action dans un champ caché `action` vers
`actions/code-action`, qui la valide contre la liste : une valeur absente ou inconnue est refusée (« Action inconnue : le code n'a pas été
envoyé. », rien ne part). Un test lit toutes les pages et vérifie que chaque champ de code porte une action de la liste.

| Action (`action`) | Où | Objet du mail |
|---|---|---|
| `connexion` | connexion (route dédiée, objet inchangé) | Code de connexion |
| `charte` | signature de la charte | Code pour signer la charte des réseaux |
| `reseau` | adhésion à un réseau par défaut, départ | Code pour rejoindre ou quitter un réseau |
| `entraide` | créer, demander, quitter, inviter, rejoindre, répondre (réseaux d'entraide) | Code pour une action d'entraide |
| `vote` | proposer un vote, voter, répondre | Code pour voter |
| `plainte` | porter plainte | Code pour déposer une plainte |
| `faute_grave` | demande pour faute grave | Code pour une demande pour faute grave |
| `retrait` | retrait d'une officine du compte | Code pour retirer une officine de votre compte |
| `ordre` | ordre et message envoyés à l'officine | Code pour confirmer un ordre envoyé à l'officine |
| `referentiel` | envoi des référentiels à l'officine | Code pour confirmer l'envoi des référentiels à l'officine |
| `reglages` | réglages communs | Code pour confirmer des réglages communs |
| `editeur` | comptes, codes d'activation, certificats, serveurs, dossiers et fautes graves (décisions), noms refusés, référentiels, envoi des codes, responsables de zone et décisions sur les listes de gardes | Code pour une action de l'éditeur |
| `garde` | pharmacies de garde : inscrire ou retirer une garde (responsable de zone ou éditeur), confirmer une garde (titulaire de l'officine) | Code pour une action sur les pharmacies de garde |

- **Texte du mail** : « Envoyé par : le serveur central », puis l'action rappelée, l'officine concernée (nom lu en base dans la liste des
  officines du compte, à partir de l'identifiant d'officine de l'adresse de retour ; jamais pris dans l'adresse e-mail ; ligne absente si
  inconnu, par exemple pour l'éditeur), la validité de 5 minutes, l'usage unique pour cette seule action, et la consigne « si vous n'êtes
  pas à l'origine de cette demande, ne communiquez ce code à personne et prévenez l'éditeur ». Mode fichier (développement) : le fichier
  indique aussi l'action et l'officine. Les SMS restent indisponibles (aucun texte SMS).
- **Code réservé à l'action** : l'empreinte HMAC est calculée sur `action:<clé>|code` à la création (action du formulaire) comme à la
  vérification (action de la route soumise, jamais une valeur libre) ; la base garde l'objet `action`. Un code demandé pour une action est
  refusé sur une autre. Depuis le script central 065 (décision du 2026-11-29), la base note en clair l'action de la demande de code et distingue
  les deux cas : statut `autre_action` (essai compté, code refusé) : « Ce code a été demandé pour une autre action : demandez-en un nouveau ici. »,
  et « faux » : « Code de confirmation incorrect : vérifiez-le, ou demandez-en un nouveau ici. ». À la vérification, l'application joint l'action en
  cours à l'empreinte (« empreinte:action », `CodesSecondFacteur.EmpreinteAction`). La connexion garde l'objet `connexion`.
- **Expéditeur** : nom affiché « Tracodex Officine — Serveur central » (l'adresse reste celle du compte SMTP réglé).
- **Expiration** : en-tête `Expires` (RFC 4021, respecté par Outlook) 24 h après l'envoi pour un code ; 60 jours pour une alerte (aucune
  alerte n'est envoyée par le central aujourd'hui) ; aucune pour les autres e-mails (mot de passe provisoire, essai d'envoi, départ
  d'officine). Les e-mails ne sont pas détruits chez le destinataire.

## 3 vicies. Pharmacies de garde, lot RSG (réalisé en local le 2026-11-29, scripts centraux 063 et 064)

Décisions du titulaire du 2026-11-29 : deux sources du tableau (responsable de zone, liste officielle contrôlée par l'éditeur), chaque officine
confirme ses gardes, types nuit, vendredi (code `week_end`), jour férié, zone commune ou wilaya, ouvert à toute officine inscrite. Règles : `docs/regles-metier.md`
(« Pharmacies de garde »). Contrôle d'accès en **listes fermées** (`ControleAcces`), la base revérifie le rôle et la désignation ; codes de confirmation
par action (« garde », « editeur »).

| Écran | Route | Qui |
|---|---|---|
| Tableau de garde de la zone (inscrire, filtrer par période et type, retirer) | `/gardes?vue=tableau` | éditeur (toutes les zones) ; titulaire désigné responsable de zone (ses zones) |
| Listes officielles : déposer un CSV, lots, jugement de chaque ligne ; **publier ou rejeter** | `/gardes?vue=import[&lot=n]` | dépôt et lecture : éditeur et responsable (ses lots) ; décision : éditeur seulement |
| Responsables de zone : désigner, retirer | `/gardes?vue=responsables` | éditeur seulement |
| Gardes d'une officine, tableau de sa zone (30 jours), **confirmation** | `/mes-officines/{officine}/gardes` | titulaire, droit « Réseaux d'officines » sur l'officine |

- **Accès** : pas d'onglet de plus au menu de l'éditeur (sept onglets au maximum) : le lien est dans « Plus » de la page Officines (Pharmacies de garde, Listes de gardes à contrôler, Responsables de zone) ;
  pour le titulaire, colonne d'actions de « Mes officines » (« Gardes ») et, s'il est responsable de zone, une ligne sous le tableau. Un titulaire non désigné qui ouvre `/gardes` lit
  « réservé aux responsables de zone et à l'éditeur ». Fil d'Ariane : Mes officines › officine › Pharmacies de garde.
- **Tableau** : formulaire « Inscrire une garde » (pharmacie à choisir dans la liste « Nom · Commune » des pharmacies de ses zones, zone de la garde, type, début et fin à l'heure d'Algérie, code) ; filtres
  Du, Au (30 jours par défaut), Type ; tableau paginé (20 par page) : pharmacie, garde, zone, début, fin, source (saisie ou liste officielle), confirmation de l'officine ; « Retirer » (code). Heures affichées
  à l'heure d'Algérie quelle que soit l'heure du serveur.
- **Listes officielles** : organisme (DSP, conseil de l'Ordre…), fichier CSV (colonnes pharmacie, commune, zone, type, debut, fin ; UTF-8 ; `;` ou `,` ; 2 000 lignes, 512 Ko) ; **rien n'est publié au dépôt** ;
  le lot montre chaque ligne avec le jugement de la base (valide, pharmacie inconnue, plusieurs pharmacies, zone, type, période, déjà terminée, sans commune, hors zone, déjà inscrite, ligne illisible), les
  refusées d'abord ; l'éditeur publie les lignes valides (code « editeur ») ou rejette la liste avec un motif.
- **Responsables de zone** : compte titulaire (identifiant exact) et zone choisie dans la liste (« Wilaya 16 · Alger », « Daïra 16 · Bab El Oued », « Commune 16 · Bab El Oued »), code « editeur ». Une désignation
  à la wilaya couvre ses communes ; à la daïra, ses communes ; à la commune, elle seule.
- **Confirmation** : la page de l'officine liste ses gardes (par date de début) et le tableau de sa commune et de sa wilaya ; « Confirmer » ouvre le formulaire avec le code « garde ».
- **Saisie gardée** après un refus (formulaires `gardes-ajouter`, `gardes-retirer`, `gardes-responsables-designer`, `gardes-responsables-retirer`, `gardes-import-publier`, `gardes-import-rejeter`,
  `gardes-confirmer` ; le fichier à déposer et les codes ne sont jamais gardés). Messages : `garde_*`, `gardesresp_*`, `gardeconf_*`, `gardeimport_*`.
- **Journal des accès** : événements `garde`, `garde_responsable`, `garde_import` (refus et décisions) ; journal de sécurité : `garde_ajoutee`, `garde_retiree`, `garde_confirmee`, `garde_responsable_designe`,
  `garde_responsable_retire`, `garde_import_depose`, `garde_import_publie`, `garde_import_rejete`.
- **Non mesuré** : 0 px à 1 366 × 768 et 1 536 × 890, clair et sombre, des écrans ci-dessus ; essai de bout en bout poste ↔ central ; vrai fichier officiel.
- — `src/Pharma.Cloud.Web/Composants/Pages/Gardes.razor`, `src/Pharma.Cloud.Web/Composants/Pages/GardesOfficine.razor`, `src/Pharma.Cloud.Web/Points/ActionsGardes.cs`, `src/Pharma.Cloud.Web/Donnees/ImportGardesCsv.cs`,
  `src/Pharma.Cloud.Web/Donnees/HeureAlger.cs`, `database/migration/cloud/063_pharmacies_de_garde.sql`, `database/migration/cloud/064_gardes_import_liste_officielle.sql`

## 3 unvicies. Tracodex Qarib, écrans de l'éditeur, lot C3 (réalisé en local le 2026-12-01, scripts centraux 080 et 083)

« go C3 » du titulaire du 2026-12-01 (plan P0 validé). Entrée du menu de l'éditeur : **Tracodex Qarib** (`/vitrine`, neuvième domaine ; l'en-tête reste sur une ligne, 0 px de débord mesuré à 1 536 × 890 et 1 366 × 768). Tous les écrans sont **réservés à l'éditeur** (liste fermée `ControleAcces`, la base revérifie le rôle) ; le titulaire est renvoyé vers « accès refusé ».

| Écran | Route | Contenu |
|---|---|---|
| Accueil et interrupteur | `/vitrine` | interrupteur **coupé par défaut** ; pour ouvrir : les trois cases **R1 avis du CNOP, R4 hébergeur, R7 avis juridique** et un code de confirmation (couper : le code seulement, les trois conditions sont à lever de nouveau) ; 10 tuiles, chacune mène à son écran |
| Officines | `/vitrine/officines` | liste paginée (20) et filtrée (wilaya par son code, nom, motif) : publiée, ou le premier motif qui l'écarte ; **Exclure** (motif de 3 à 300 caractères, code) et **Lever l'exclusion** en fenêtre |
| Exclusions | `/vitrine/exclusions` | exclusions avec leur motif, qui, quand et levée ; filtre En cours / Levées / Toutes ; **Lever** (code) |
| Charte | `/vitrine/chartes` | versions de la charte (version exigée, obligation ajoutée, empreinte) ; lecture seule |
| Jours fériés | `/vitrine/feries` | liste d'une année (précédente, suivante), ajout (jour, libellés fr, ar, en, code) et retrait (code) en fenêtre |
| Envois | `/vitrine/envois` | état de la publication, alerte (dernier essai échoué, aucun envoi abouti depuis 30 minutes) et journal paginé : numéro, heure, empreinte abrégée, état, officines, gardes, taille, résultat, code HTTP, durée, essais |
| Clés publiques | `/vitrine/cles` | clés de signature (identifiant, rôle, algorithme, clé abrégée, entière au survol, état) ; lecture seule |
| Seuils | `/vitrine/seuils` | validité des gardes (1 à 48 h) et silence d'une officine (3 à 90 jours), code |

- **Actions** (`Points/ActionsVitrine.cs`, `POST /actions/vitrine/regler|seuils|exclure|lever|ferie/ajouter|ferie/retirer`) : session de l'éditeur, jeton anti-falsification, débit limité « code », contrôles de la base **avant** le code ; seule l'empreinte du code part. Messages `vitrine_*`, `vitrineexcl_*`, `vitrinelever_*`, `vitrineferie_*` (un par statut de la base, testé).
- **Saisie gardée** après un refus (formulaires `vitrine-regler`, `vitrine-seuils`, `vitrine-exclure`, `vitrine-lever`, `vitrine-ferie-ajouter`, `vitrine-ferie-retirer`) : motif, libellés, jour, cases R1, R4, R7 reviennent du serveur ; jamais le code ; la fenêtre se rouvre d'elle-même.
- **Listes déroulantes** : une seule, le motif (valeurs bornées) ; la wilaya et le nom sont des champs de saisie.
- **Script central 083** (nouveau, lecture seule, rôle des écrans) : `cloud_ecran_vitrine_exclusions` (le script 080 ne rendait pas le motif saisi des exclusions) et `cloud_ecran_vitrine_cles` (aucune lecture des clés publiques). Retour : `retour/083_vitrine_ecrans_exclusions_cles_retour.sql`. Le script 082 est celui du lot C2.
- **Non proposé** à l'écran dans ce lot : publication d'une nouvelle version de la charte (la fonction `cloud_ecran_vitrine_charte_publier` existe).
- **Mesures du 2026-12-01** (copie jetable de la base de développement avec exclusions, jours fériés, envois et clés d'essai) : 0 px de défilement de la page et 0 px horizontal, **clair et sombre, 1 536 × 890 et 1 366 × 768**, sur les huit écrans, fenêtres ouvertes et refus compris ; seul le cadre du tableau peut défiler. Captures regardées : `C:\MesAtlassian\essai-v28-captures\2026-12-01-vitrine-c3\`. Outils : `C:\MesAtlassian\demo-tracodex\outils\capture-vitrine-c3.mjs`, `essai-vitrine-c3.mjs`, `central-c3.ps1`.
- **Essai avec une officine réellement publiée (lot M, 2026-12-01, copie jetable de la base centrale)** : la liste des officines montre « Publiée » avec l'identifiant public après l'accord du titulaire donné au poste ; **Exclure** (motif, code de confirmation) : l'officine quitte l'annuaire de la vitrine environ 2 min 19 s plus tard et le poste lit le motif « exclue » ; **Lever l'exclusion** : de retour 4 min 33 s plus tard ; l'écran **Envois** montre le dernier instantané appliqué, le dernier essai refusé par la vitrine (409 `numero_ancien` après une restauration simulée de la base centrale) et le journal ; l'écran **Clés publiques** montre la clé principale et la clé de secours enregistrées. Détail : [recette-vitrine.md](recette-vitrine.md). Le refus se lit dans la phrase « Dernier essai » en tête de l'écran ; l'envoi refusé (n° 4) est aussi une ligne du journal.
- **À VÉRIFIER** : relecture du texte de la charte (version 1 provisoire, avis du juriste) ; publication d'une nouvelle version de la charte à l'écran.
- — `src/Pharma.Cloud.Web/Composants/Pages/Vitrine*.razor`, `src/Pharma.Cloud.Web/Points/ActionsVitrine.cs`, `src/Pharma.Cloud.Web/Donnees/VitrineLibelles.cs`, `database/migration/cloud/083_vitrine_ecrans_exclusions_cles.sql`, `tests/Pharma.Cloud.Web.Tests/VitrineEcransTests.cs`

## 4. Actions de l'éditeur

Chaque action : **nouveau code de second facteur** (« Recevoir un code de confirmation », objet `action`, usage unique), **motif obligatoire**
(5 à 300 caractères), **confirmation par ressaisie** (nom de l'officine, ou début d'empreinte du certificat), puis note au **journal des accès**
(sans texte libre) **et** au **journal de sécurité** du central (avec le motif, comme les révocations de la console). Les contrôles de saisie
passent **avant** le code : une faute de frappe ne consomme pas le code ; un code faux est compté (5 essais).

| Action | Fonction SQL | Réutilise |
|---|---|---|
| Créer une officine + code d'activation (24 h) | `cloud_ecran_creer_officine` | même enregistrement que `--creer-officine` |
| Nouveau code d'activation (principal / second) | `cloud_ecran_nouveau_code_activation` | même enregistrement que `--code-activation` ; refusé pour une officine partie |
| Révoquer un certificat (et ses renouvellements) | `cloud_ecran_revoquer_certificat` | déclencheur de cascade du script 001 |
| Révoquer un serveur | `cloud_ecran_revoquer_serveur` | `cloud_revoquer_serveur` (001) |

Le **code d'activation** est tiré par les écrans (`CodeActivationSync`, comme la console) à partir du **certificat public** de l'autorité
(`autorite.crt`) : seule son empreinte va en base. Les écrans ne lisent **jamais** la clé de l'autorité (test d'architecture).

## 5. Sécurité

- **Contrôle d'accès en listes fermées pour les deux rôles (revue I2, 2026-11-29)** : le titulaire n'ouvre que ses écrans et actions listés ;
  l'éditeur aussi (écrans : accueil, officines et leurs pages, envoi des codes, comptes, noms refusés, référence des référentiels, dossiers
  réseau ; actions correspondantes) ; tout autre chemin, y compris ceux du titulaire, mène à « accès refusé ». Un test échoue si une page
  ou une action de l'éditeur n'est pas dans la liste. La décision sur un dossier réseau revérifie aussi le rôle éditeur.

- **Base** : rôle `pharma_cloud_ecrans` **sans connexion**, sans aucun droit sur les tables ; EXECUTE sur les seules fonctions `cloud_ecran_*`
  (`SECURITY DEFINER`, `search_path` fixé, retirées à PUBLIC). Chaque fonction **revérifie le jeton** (session ouverte, rôle). L'officine courante
  est posée **par la base** dans `cloud_ecran_ouvrir(empreinte du jeton, officine)` après vérification de la session et du droit ; poser
  `app.officine_id` soi-même ne donne rien. Au démarrage, les écrans refusent une connexion superutilisateur, BYPASSRLS, propriétaire d'une table
  ou non membre de `pharma_cloud_ecrans`.
- **Titulaire (S7.2a)** : chaque fonction du titulaire passe par `cloud_ecran_ouvrir` (session, rattachement non retiré), puis vérifie le
  droit (`consulter` pour le tableau de bord, `journal_acces` pour le journal de l'officine) ; un refus rend **zéro ligne** et reste au
  journal des accès (aucune erreur qui l'annulerait). Les tables miroir sont lues avec l'officine posée par la base (RLS forcée) : poser
  `app.officine_id` sur une autre officine ne change rien. Aucune fonction du titulaire ne rend une colonne nominative (liste fermée
  vérifiée par `032_ecrans_titulaire_tests.sql` et `TitulaireEcransTests`).
- **Mots de passe** : BCrypt coût 12, calculé par l'application ; mot de passe **provisoire** (16 caractères tirés au sort, affiché une fois par
  la console, ou par les écrans à l'éditeur qui le remet à zéro, script 038) à changer à la connexion suivante ; nouveau mot de passe : 12 à 128 caractères, lettres et chiffres, sans l'identifiant,
  différent de l'actuel. Une vérification BCrypt est toujours faite (empreinte factice si le compte est inconnu ou bloqué) : même durée de réponse.
- **Verrouillage** : 5 échecs → 15 minutes, puis durée **doublée** à chaque nouveau blocage, 24 heures au plus ; remis à zéro par une connexion
  complète ou `--deverrouiller-compte`.
- **Second facteur** : 6 chiffres, empreinte **HMAC-SHA256** (clé tirée au démarrage du processus des écrans, jamais en base : un redémarrage annule
  les codes en cours), 5 minutes, 5 essais, usage unique ; 5 codes au plus par compte et par quart d'heure. Après le bon code, **nouveau jeton**
  (pas de fixation de session).
- **Sessions** : jeton de 32 octets dans un cookie `__Host-pharma-ecrans` (Secure, HttpOnly, SameSite=Strict, Path=/, sans domaine ni date) ; la
  base n'en garde que l'**empreinte SHA-256**. Depuis le script 040 : fermée après l'**inactivité** réglée par rôle (éditeur 15 min, titulaire 30 min par défaut, 5 à 60), **aucune durée maximale** pour une session active (§ 3 decies). Déconnexion,
  changement de mot de passe (autres sessions), remise à zéro par l'éditeur (toutes les sessions du compte, script 038) et désactivation
  du compte ferment les sessions.
- **HTTP** : HTTPS seulement (TLS 1.2 ou 1.3), jeton anti-falsification sur chaque formulaire (cookie `__Host-pharma-ecrans-af`),
  `Cache-Control: no-cache, no-store` (valeur de l'anti-falsification : rien remplacé, aucun avertissement au journal à chaque page,
  2026-11-22), CSP stricte (`default-src 'none'; script-src 'self'; style-src 'self'; …; frame-ancestors 'none'`), `X-Frame-Options: DENY`,
  `Referrer-Policy: no-referrer`, HSTS hors développement, hôtes permis `127.0.0.1` et `localhost` (`AllowedHosts`), limites de débit par adresse
  (connexion 10 / 5 min, codes 20 / 5 min, global 300 / min). Page d'erreur fixe, sans détail technique. Aucune route de l'API des officines.
- **Journal des accès** (`journal_acces_distant`) : ajout seul (déclencheurs `cloud_ajout_seul`), **chaîné SHA-256** (format `acces-v1`,
  vérifiable par `SELECT * FROM cloud_ecran_verifier_journal_acces()`), sans texte libre ni donnée nominative : n° du compte, n° de session,
  officine, événement, résultat, objet technique borné. Le code n'est **jamais** écrit dans un journal ni sur la console.
- **Démarrage refusé** : adresse hors boucle locale en développement ; mode « fichier » des codes hors développement ou hors boucle locale ;
  `Ecrans:ModeCodes=sms` ; connexion absente ; certificat de l'autorité autre qu'un `.crt` ; port 5090. Depuis S7.6, un SMTP incomplet
  n'empêche plus le démarrage : chaque envoi de code est refusé clairement tant que le réglage « Envoi des codes » n'est pas complet.
- **Envoi des codes (S7.6)** : réglage modifiable par l'**éditeur seulement**, avec un code de confirmation ; noté au journal des accès
  (`envoi_codes_lu`, `envoi_codes_modifie`, `envoi_codes_essai`, `liste_comptes`, `compte_contact_modifie`, `code_envoi`) et, pour une
  modification, au journal de sécurité (canal, serveur, port, sécurité, « mot de passe remplacé / inchangé » ; jamais le mot de passe,
  l'identifiant, l'expéditeur, une adresse ni un numéro). Un éditeur peut changer le contact d'un autre compte, éditeur compris : chaque
  changement est noté (n° du compte seulement).

## 6. Développement local

1. Passer les scripts centraux **030** puis **031** sur `pharmacie_cloud_dev` (propriétaire `pharma_app`, après relecture) :
   ```powershell
   $env:PGCLIENTENCODING = "UTF8"
   & "C:\Program Files\PostgreSQL\18\bin\psql.exe" -U pharma_app -h localhost -d pharmacie_cloud_dev -v ON_ERROR_STOP=1 -f database\migration\cloud\030_comptes_distants.sql
   & "C:\Program Files\PostgreSQL\18\bin\psql.exe" -U pharma_app -h localhost -d pharmacie_cloud_dev -v ON_ERROR_STOP=1 -f database\migration\cloud\031_ecrans_editeur.sql
   ```
2. `.\scripts\dev\preparer_central_vs.ps1 -Preparer -WhatIf`, puis `-Preparer` : rôle `pharma_cloud_ecrans_dev_vs`, variable d'utilisateur
   `PHARMA_CLOUD_ECRANS_CONNEXION`, dossier `%LOCALAPPDATA%\PharmaOfficine\central-dev\codes`, compte **`editeur.dev`** (mot de passe provisoire
   affiché **une fois** : le noter le temps de la première connexion). Sans 030/031, rien n'est fait pour les écrans (avertissement).
3. Redémarrer Visual Studio ; profil **« Central + Écrans »** (ou « API + Poste + Central ») ; F5 : le navigateur s'ouvre sur
   **https://127.0.0.1:5094/** (certificat de développement ASP.NET : `dotnet dev-certs https --trust` ; il couvre `127.0.0.1`, vérifié le 2026-11-21).
4. Connexion `editeur.dev` ; le code est dans `%LOCALAPPDATA%\PharmaOfficine\central-dev\codes\editeur.dev.txt` (remplacé à chaque envoi) ;
   changer le mot de passe provisoire.
5. `-Etat` montre le rôle, la variable, le dossier des codes, le port 5094 et le compte ; `-Retirer` (après `-WhatIf`) retire le rôle
   `pharma_cloud_ecrans_dev_vs` et la variable, le dossier des codes avec `central-dev` ; le compte `editeur.dev` **reste** au central.

**Titulaire (S7.2a)** :

1. Passer le script central **032** sur `pharmacie_cloud_dev` (après 030 et 031, propriétaire `pharma_app`, après relecture) :
   ```powershell
   & "C:\Program Files\PostgreSQL\18\bin\psql.exe" -U pharma_app -h localhost -d pharmacie_cloud_dev -v ON_ERROR_STOP=1 -f database\migration\cloud\032_ecrans_titulaire.sql
   ```
2. `.\scripts\dev\preparer_central_vs.ps1 -Preparer` crée le compte **`titulaire.dev`** s'il manque (mot de passe provisoire affiché
   **une fois**) ; sans 032 : avertissement, rien n'est fait pour lui. L'outil est recompilé d'office (source des comptes plus récente).
3. Code de rattachement par la console (développement), avec l'outil et la connexion du propriétaire (`PHARMA_CLOUD_ADMIN_CONNEXION`) :
   `Pharma.Cloud.Api.exe --code-rattachement titulaire.dev <officine (uuid)> --auteur "<votre nom>"` → code affiché **une fois**, 30 minutes.
   **Ou, depuis S7.2b** (script central **033** passé, après 032) : dans le poste, connecté en **titulaire**, Administration › Synchronisation ›
   Accès à distance, identifiant `titulaire.dev`, mot de passe du titulaire du poste, « Générer le code » (synchronisation activée exigée).
   Un autre compte titulaire : `--creer-compte-titulaire <identifiant> --nom "…" (--telephone … | --email …) --auteur "<votre nom>"`.
4. Connexion `titulaire.dev` sur https://127.0.0.1:5094/ (code dans `%LOCALAPPDATA%\PharmaOfficine\central-dev\codes\titulaire.dev.txt`),
   changer le mot de passe provisoire, puis « Rattacher une officine ».

**Réglages communs (S7.4)** : passer le script central **035** sur `pharmacie_cloud_dev` (après 034, propriétaire `pharma_app`, après
relecture). Voir [poste-de-developpement.md](poste-de-developpement.md).

**Lignes absentes (S7.5)** : passer le script central **036** sur `pharmacie_cloud_dev` (après 035, propriétaire `pharma_app`,
après relecture). Voir [poste-de-developpement.md](poste-de-developpement.md).

**Multi-officines et ordres (S7.3)** : passer le script central **034** sur `pharmacie_cloud_dev` (après 033, propriétaire `pharma_app`,
après relecture). Dans le poste (titulaire), Accès à distance › Comptes rattachés : « Droits », cocher « Ordres à distance », mot de
passe → le lien « Ordres » apparaît dans « Mes officines ». Voir [poste-de-developpement.md](poste-de-developpement.md).

**Reste S7.2 / S7.3** : passer le script central **038** sur la base centrale de développement (après 037, propriétaire `pharma_app`,
après relecture et sauvegarde), et le script local **160** sur les bases de l'officine (après 159). Voir [poste-de-developpement.md](poste-de-developpement.md).

Mot de passe de `editeur.dev` perdu : depuis le script 038, un **autre** éditeur le remet à zéro dans « Comptes » (« Mot de passe ») ; sans
autre éditeur : `--desactiver-compte editeur.dev` puis créer un autre compte (`--creer-compte-editeur editeur.dev2 --nom "…" --email …`)
avec l'outil (`%LOCALAPPDATA%\PharmaOfficine\central-dev\outil`).

Réglages (`appsettings*.json`, jamais de secret) : `Ecrans:Adresse` (127.0.0.1), `Ecrans:Port` (5094), `Ecrans:ModeCodes` (`fichier` en
développement, `reglage` sinon : canal et SMTP de l'écran « Envoi des codes »), `Ecrans:CertificatAutorite` (sinon `%PHARMA_CLOUD_DOSSIER%\autorite.crt`),
`Ecrans:DossierCodes`, `Ecrans:DossierCles` (S7.6, sinon `%PHARMA_CLOUD_DOSSIER%\cles-protection`).
Variables : `PHARMA_CLOUD_ECRANS_CONNEXION` (obligatoire), `PHARMA_CLOUD_DOSSIER` (certificat public, clés du mot de passe SMTP),
`PHARMA_CLOUD_SMTP_*` (facultatives : repli de production si le réglage en base est incomplet ; départ d'une officine).
Passer du mode fichier au Gmail en local : [poste-de-developpement.md](poste-de-developpement.md) § « Codes du central par Gmail ».

## 7. Tests

- SQL (transaction annulée) : `database/migration/cloud/tests/030_comptes_distants_tests.sql`, `031_ecrans_editeur_tests.sql` ; `032_…` à `036_…` : voir S7.2a à S7.5 ci-dessous.
- `tests/Pharma.Cloud.Web.Tests` : réglages (adresse non locale refusée, mode fichier refusé hors développement, SMS, clé de l'autorité),
  second facteur, contrôle d'accès, mots de passe ; architecture (aucun style en ligne, aucune route de l'API des officines, jamais la clé de
  l'autorité, aucun script Blazor ni interactivité, anti-falsification sur chaque formulaire, lecture par `cloud_ecran_*` seulement) ;
  base jetable : verrouillage, code faux / réutilisé / expiré, sessions (déconnexion, expiration), aucune colonne ni valeur interdite ;
  **bout en bout HTTPS** (serveur démarré sur un port libre de 127.0.0.1) : connexion, code, mot de passe provisoire, liste, toutes les
  rubriques, création d'une officine et code affiché une seule fois, déconnexion, chaîne du journal intacte.
- `tests/Pharma.Cloud.Tests/ComptesDistantsConsoleTests.cs` : commandes de la console (dont `--creer-compte-titulaire` et `--code-rattachement` :
  `--auteur` obligatoire, empreinte seule en base, refus pour un éditeur ou une officine inconnue), puis les tests SQL 030 à 032 sur la même base jetable.
- **S7.2a** : `database/migration/cloud/tests/032_ecrans_titulaire_tests.sql` ; `tests/Pharma.Cloud.Web.Tests/TitulaireEcransTests.cs` (dépôt : deux
  titulaires, deux officines, non-fuite, rattachement, agrégats exacts, « non disponible », rôles croisés refusés par la base ; **bout en bout
  HTTPS** : connexion du titulaire, rattachement, tableau de bord, journal, officine d'un autre compte refusée, écrans de l'éditeur refusés au
  titulaire et écrans du titulaire refusés à l'éditeur) ; `ReglesEcransTests` (aiguillage par rôle, code de rattachement, « non disponible »).
- **S7.2b** : `database/migration/cloud/tests/033_code_rattachement_poste_tests.sql` (officine du certificat seulement, réponse neutre, limite,
  mêmes règles que la console, code utilisable par `/rattacher`, acteur « poste ») ; `tests/Pharma.Cloud.Tests/RattachementPosteTests.cs`
  (rôle `pharma_cloud_api` sur base jetable, réponses neutres, route authentifiée comme l'échange) ; `tests/Pharma.Application.Tests/AccesDistantTests.cs`
  (titulaire seulement, mot de passe requis, synchronisation non activée, refus neutre et limite, code jamais journalisé) ;
  `tests/Pharma.Architecture.Tests/AccesDistantEcranTests.cs` (écran, route locale, démonstration).
- **S7.3** : `database/migration/cloud/tests/034_titulaire_multi_officines_ordres_tests.sql` (A rattaché à O1 et O2, B à O2 : non-fuite, droit `ordres`
  par le poste seulement, ordre refusé sans droit / hors liste / déjà en cours / code faux, ordre expiré, retrait immédiat et ordres annulés) ;
  `tests/Pharma.Cloud.Tests/AccesDistantsPosteTests.cs` (rôle `pharma_cloud_api`, autre certificat refusé) ; `TitulaireEcransTests` (bout en
  bout : vue d'ensemble, ordres refusés sans droit, code, ordre envoyé, hors liste, autre officine) ; `ReglesEcransTests` (aiguillage, total
  partiel) ; `tests/Pharma.Application.Tests/OrdresCentrauxTests.cs` et `AccesDistantTests.cs` ; `AccesDistantEcranTests`.

- **S7.4** : `database/migration/cloud/tests/035_reglages_communs_titulaire_tests.sql` (liste fermée et bornes dans la fonction et la table,
  console refusée ; non-fuite : B n'envoie pas vers O1 et ne voit pas les envois de A ; refus sans droit `ordres` sur une officine, rien
  de créé ; hors liste, hors bornes, incohérent, code faux ; rejeu refusé ; accepté / refusé remontés ; expiration) ; `ReglesEcransTests`
  (accès, liste de l'écran = liste de la base, saisie) ; `TitulaireEcransTests` (bout en bout HTTPS : page, hors liste, hors bornes,
  officine d'un autre titulaire, envoi, suivi « Proposé ») ; `tests/Pharma.Application.Tests/OrdresCentrauxTests.cs` (rien sans
  acceptation, mot de passe faux, hors liste et hors bornes refusés à la réception, table fixée par le central, rouge combiné, refus,
  expiration, rejeu) ; `tests/Pharma.Domain.Tests/ReglagesCommunsTests.cs`.

- **S7.5** : `database/migration/cloud/tests/036_lignes_absentes_ecrans_tests.sql` (droits, index, causes, résumé, ligne reçue de nouveau,
  aucune valeur de ligne, non-fuite : B ne voit jamais O1, « non disponible », rôles croisés, journal) ; `ReglesEcransTests` (rubrique,
  libellés, causes de l'écran = causes de la base, aucune « purge », vue d'ensemble rapprochée) ; `TitulaireEcransTests` (dépôt : 1 ligne
  absente, non disponible, non-fuite, rôles croisés ; bout en bout : tuile et colonne) ; `BoutEnBoutEcransTests` (rubrique « Lignes
  absentes » en HTTPS : tuiles, n° du chargement, cause, pied de page, aucune valeur de ligne) ; `031_…` : comptage des fonctions de
  l'éditeur sans celles du 036.
- **Envoi des codes (S7.6)** : `037_envoi_codes_reglage_tests.sql` (droits, une seule ligne, mot de passe en clair refusé, lecture sans
  mot de passe, titulaire refusé, contrôles avant le code, SMTP complet exigé, vide = inchangé, journaux sans secret, `les_deux`,
  contact d'un compte) ; `EnvoiCodesEcransTests` (canal respecté : e-mail, SMS indisponible, les deux ; réglage incomplet : fichier en
  développement, refus en production ; mode fichier prioritaire ; écrans refusés au titulaire ; **bout en bout HTTPS** : e-mail d'essai,
  enregistrement avec code, mot de passe chiffré jamais rendu par la page ni écrit au journal, champ vide = inchangé, contact d'un compte,
  canal relu en base à chaque connexion) ; `EnvoiCodesReglageTests` (migration sans perte des comptes et des codes depuis l'état d'avant
  037, rejeu, réglage relu par la console, protection des données hors dépôt) ; rejeu 001 → 037 (`RejeuScriptsCentrauxTests`).
- **Reste S7.2 / S7.3 (script 038)** : `038_remise_mot_de_passe_retrait_message_tests.sql` (droits ; contrôle du message dans la fonction
  et dans la table ; non-fuite : B n'envoie pas de message à O1 et ne retire pas O1 ; hors bornes refusé avant le code ; retrait : accès
  coupé, ordres annulés et republiés ; remise à zéro : titulaire refusé, jamais son propre compte, motif, confirmation, code, sessions
  fermées, provisoire, verrou levé, compte désactivé, empreinte jamais au journal) ; `ResteS7EcransTests` (accès par rôle, règles du
  message identiques à la base, messages de chaque refus ; **bout en bout HTTPS** : son propre compte refusé, mot de passe provisoire
  montré une fois et jamais au journal, session du titulaire fermée, ancien mot de passe refusé, changement obligatoire ; message hors
  bornes refusé, envoyé avec le code ; B refusé sur O1 ; retrait avec confirmation, accès coupé, message annulé) ;
  `tests/Pharma.Domain.Tests/MessagePostesTests.cs` ; poste : `OrdresCentrauxTests` (message appliqué tout de suite, hors bornes et
  échu refusés), `MessageCentralTests` (plus récent valable, jamais un échu, fermeture par le titulaire seul, pastille pour tous,
  regroupement « À traiter ») ; `database/migration/officine/tests/160_message_central_postes_tests.sql` ; rejeu 001 → 038 (`RejeuScriptsCentrauxTests`).
- **Tuiles navigables** : `TuilesEcransTests` (chaque tuile, pour chaque jeu de droits et chaque cause, mène à une route `@page`
  réelle permise à son rôle et refusée à l'autre par `ControleAcces` ; ordres seulement avec le droit « ordres » ; cause → rubrique ;
  ancre du tableau avec la page gardée ; toutes les `<TuileTableau>` des écrans ont un `Lien` ; rendu HTML lien + infobulle ou bloc).
- **Pharmacies de garde (scripts 063 et 064)** : `database/migration/cloud/tests/063_pharmacies_de_garde_tests.sql` et `064_gardes_import_liste_officielle_tests.sql` (droits, désignation, zones couvertes,
  contrôles avant le code, ajout, retrait, confirmation, lecture du poste, import ligne par ligne, publication et rejet) ; `tests/Pharma.Cloud.Web.Tests/GardesEcransTests.cs` (listes fermées d'accès, lecture
  du CSV, messages de chaque statut, codes par action, formulaires protégés, heure d'Algérie, fil d'Ariane) ; `tests/Pharma.Application.Tests/GardesTests.cs` ; `tests/Pharma.Architecture.Tests/GardesPosteTests.cs`.

## 8. Reste à faire

- **Reste S7.2 / S7.3 (script 038, local 160)** : scripts **à passer** (central 038 sur la base centrale de développement, local 160 sur
  les bases de l'officine, après relecture et sauvegarde ; `01_schema.sql` déjà à jour) ; écrans **à mesurer** (1 366 × 768 et 1 536 × 890,
  clair et sombre) : `/comptes?compte=…&action=mot-de-passe` (avec et sans message, son propre compte), `/comptes/mot-de-passe-affiche`,
  `/mes-officines/{officine}/retirer`, `/mes-officines/{officine}/ordres` (deux panneaux côte à côte et le tableau : défilement à
  surveiller) ; au poste, la barre d'état avec la pastille « Message » (seule, regroupée dans « À traiter », 7 grises) et sa fenêtre
  ouverte (titulaire et vendeur). Essai de bout en bout poste ↔ central **non fait**. Restent : SMS (fournisseur à choisir), alertes
  de refus en série (non demandées dans ce lot).

- **S7.6** : script central 037 **à passer** sur la base centrale de développement (après relecture) ; écrans **à mesurer**
  (1 366 × 768 et 1 536 × 890, clair et sombre) : `/envoi-codes` (sans message et avec un message), `/comptes` et `/comptes?compte=…`
  (formulaire ouvert) ; essai réel avec un compte Gmail (mot de passe d'application) **non fait** ; SMS : aucun fournisseur.
  Hors Windows, les clés de la protection des données ne sont protégées que par les droits du dossier (à décider à la mise en ligne).

- **S7.5** : script central 036 **à passer** sur `pharmacie_cloud_dev` (après relecture) ; écrans **à mesurer** (1 366 × 768 et
  1 536 × 890, clair et sombre) : `/officines/{officine}?rubrique=absentes` (14 rubriques dans le menu de gauche, avec et sans lignes
  absentes), `/mes-officines/{officine}` (14 tuiles), `/mes-officines/ensemble` (11 colonnes : défilement horizontal à surveiller).
  Non fait : cause « purge » (aucune purge connue du central), anomalie pour une cause non expliquée (non prévue par la conception).

- **S7.4** : script central 035 passé deux fois sur `pharmacie_cloud_dev`, essai de bout en bout réussi le 2026-11-21 (proposition
  « Péremption : alerte orange 150 jours » reçue, acceptée sur le poste, « Accepté » au central). Mesurés à 0 px (1 366 × 768 et
  1 536 × 890, clair et sombre) : `/mes-officines/reglages` (avec un message aussi ; défauts corrigés, charte « Mesures du 2026-11-21
  (après-midi) ») et, au poste, la rubrique « Réglages mutualisés » avec une proposition en attente (titulaire). Non mesurés : la
  fenêtre « Accepter / Refuser » des Ordres du central et la rubrique vue par un vendeur. Motifs, catégories et textes de ticket non
  proposés (voir § 3 quinquies).

- **Mise en ligne** (plus tard) : hébergeur, nom de domaine et certificat, proxy inverse (adresse réelle pour les limites de débit), connexion de
  production rattachée à `pharma_cloud_ecrans`, compte SMTP, clé HMAC commune si plusieurs instances, comptes éditeur réels, test d'intrusion.
- **S7.2b** : génération du code par le poste **réalisée en local** (§ 3 ter) ; comptes rattachés vus et retirés depuis le poste : **S7.3**
  (§ 3 quater) ; la commande `--code-rattachement` de la console reste pour le développement.
- **S7.3** : ordre « message à afficher sur les postes » **réalisé en local** (§ 3 nonies : pastille de la barre d'état). Écrans S7.3 mesurés à 0 px le 2026-11-21 : `/mes-officines/ensemble`, `/mes-officines/{officine}/ordres` sans le droit
  et avec le droit accordé (1 366 × 768, statut « Appliqué »), rubrique « Accès à distance » avec la zone de droits ou de retrait ouverte.
- Reste de S7.2 : SMS (fournisseur à choisir), alertes (refus en série). Remise à zéro d'un mot de passe par l'éditeur et retrait d'un
  rattachement depuis les écrans : **réalisés en local** (§ 3 nonies).
- Mesure des écrans à 1 366 × 768 et 1 536 × 890, clair et sombre (règle de l'écran fixe) : **faite le 2026-11-21** pour S7.1
  (19 pages), S7.2a (`/mes-officines`, `/rattacher`, `/mes-officines/{officine}`, `/mes-officines/{officine}/journal`), S7.3, S7.4 et la
  rubrique « Accès à distance » du poste ([charte-graphique.md](charte-graphique.md)).

## Tracodex Qarib › Diffusion et Affiche (2026-12-01, script central 084)

- **`/vitrine/diffusion`** (éditeur seulement) : adresse publique officielle (https), texte sous le QR en français et en arabe, case « Imprimer le QR sur les tickets de caisse » (**décochée par défaut**), code de confirmation, saisie gardée après un refus ; message propre pour chaque statut de la base (`format`, `adresse`, `adresse_requise`, `texte_fr`, `texte_ar`, `inchange`). Bouton « Imprimer l'affiche » désactivé avec la raison tant que l'adresse manque. Action : `POST /actions/vitrine/diffusion`.
- **`/vitrine/affiche`** : affiche générique A4 (logo Tracodex, « Tracodex Qarib », message fr et ar, QR de l'accueil de Qarib, adresse en clair), noir sur blanc quel que soit le thème, aperçu identique à la page imprimée (unités `cqw`), bouton « Imprimer » (`ecrans.js`, aucun script en ligne) ; sans adresse : état vide avec le lien vers la diffusion.
- Tuile « Diffusion » sur l'accueil de Tracodex Qarib (réglée ou à régler, option du QR).
- Mesuré le 2026-12-01 : 0 px de défilement de la page, clair et sombre, 1 536 × 890 et 1 366 × 768 ; impression A4 en une page. Captures : `essai-v28-captures\2026-12-01-vitrine-diffusion\central`.

## Tracodex Qarib › Mentions légales (2026-12-01, script central 085)

- **`/vitrine/mentions`** (éditeur seulement) : trois groupes sur quatre colonnes (éditeur : raison sociale, forme juridique, n° RC, NIF, adresse, directeur de la publication, téléphone, courriel ; hébergeur : nom, adresse, téléphone, durée du journal d'accès du proxy en jours ; exercer ses droits, loi 18-07 : adresse postale, courriel), code de confirmation reçu par e-mail, bouton Enregistrer. Tous les champs sont facultatifs ; une explication repliée dit que « vide » s'affiche « À COMPLÉTER » dans l'application.
- Refus (forme invalide ou code faux) : retour sur l'écran avec le message précis, **saisie gardée** (un champ vidé reste vide) ; « rien n'est changé » ne consomme pas de code.
- Tuile « Mentions légales » sur l'accueil de Tracodex Qarib : « n / 14 » champs renseignés (en alerte si aucun et si Qarib est ouvert).
- Pas de nouvelle règle d'affichage : mêmes gabarits que Diffusion (formulaire en grille, `ChampCode`, `Message`).
- Mesuré le 2026-12-01 (copie jetable, interrupteur coupé) : **0 px de défilement** de la page, clair et sombre, 1 536 × 890 et 1 366 × 768, 0 px horizontal ; l'accueil Qarib aussi. Le code et le bouton Enregistrer sont sur la même rangée que les champs des droits. Avec un message de refus affiché à 1 366 × 768 : 42 px (formulaire ouvert avec message, toléré). Captures : `essai-v28-captures\2026-12-01-vitrine-mentions\central`.

## Tracodex Qarib › tuile « Publication » et alerte (2026-12-01, script central 088)

- **Accueil Tracodex Qarib (`/vitrine`)** : nouvelle tuile **Publication** (à côté de « Dernier envoi », menant à `vitrine/envois`) : « Normale » ou **« En alerte » en rouge**, avec la cause (« dernier essai en échec » ou « service de publication muet ») et **l'heure du dernier envoi réussi** ; interrupteur coupé : « interrupteur coupé · dernier envoi réussi : … ». L'alerte : interrupteur ouvert et aucun envoi abouti depuis 30 minutes (voir `docs/vitrine-exploitation.md` § 9.7). Lecture : `cloud_ecran_vitrine_alerte` (éditeur seulement). Le texte de l'interrupteur dit maintenant que le recalcul a lieu dès qu'une officine change son accord, sa fiche ou ses horaires, sinon toutes les 5 minutes.
- **Écran Envois à la vitrine** : le bandeau rouge d'alerte donne l'heure du dernier envoi réussi et distingue le dernier essai en échec de l'API centrale muette.
- Pas de nouvelle règle d'affichage : mêmes tuiles (`TuileTableau`, `Urgent`) et mêmes bandeaux (`erreur`) que les autres écrans.
- Mesuré le 2026-12-01 (copie jetable, états normal et alerte) : **0 px de défilement** de la page, clair et sombre, 1 536 × 890 et 1 366 × 768, 0 px horizontal ; l'écran Envois : 0 px de défilement de la page, seul le tableau défile (comme avant). Captures regardées : `C:\MesAtlassian\essai-v28-captures\2026-12-01-vitrine-exploitation\` (sous-dossiers `normal` et `alerte`).

## Refonte de la navigation (2026-12-02)

| Rôle | Domaine (en-tête) | Écrans (menu latéral) |
| --- | --- | --- |
| Éditeur | Officines | Officines, Pharmacies de garde ; fiche d'une officine avec son propre menu de rubriques |
| Éditeur | Comptes et codes | Comptes, Envoi des codes (rubriques Canal d'envoi, Mots de passe provisoires, Sessions) |
| Éditeur | Réseaux | Recherche dans les réseaux, Dossiers réseau, Fautes graves, Noms refusés, Référence des référentiels |
| Éditeur | Tracodex Qarib | accueil (interrupteur à gauche, tuiles groupées à droite) et ses écrans, retour par le fil d'Ariane |
| Éditeur | Journal | Mon journal des accès |
| Titulaire | Mes officines | liste (rattacher une officine) ; pages d'une officine avec le menu des rubriques selon les droits |
| Titulaire | Vue d'ensemble, Réseaux, Réglages communs, Journal | un écran chacun (pages réseaux d'une officine sous « Réseaux ») |

Règle pure et testée : Donnees/Navigation.cs (tests NavigationEcransTests, RefonteCentralTests). Boutons de retour retirés au
profit du fil d'Ariane (Qarib, dossiers et fautes, vue d'ensemble, réglages communs).

Filtres des listes (script central 089, 2026-12-02) : `comptes` (texte, rôle, état), `mon-journal` (du, au, résultat), `mes-officines/{id}/journal` (du, au), `vitrine/envois` (résultat, du, au) ; formulaire GET `filtres-liste` comme celui des officines, « Effacer les filtres » quand un filtre est posé, pagination qui garde les filtres (`Donnees/FiltreListe.cs`).

## Tracodex Qarib › Ordonnance et réservation, écrans de l'éditeur (2026-12-04, lot C7, scripts centraux 091 et 092)

« go vague 3 » du titulaire. Les fonctions `cloud_ecran_patient_*` du script 091 (onze) suffisent : le script 094 (coupure avec motif, `cloud_ecran_patient_couper`) a été ajouté ensuite, le 2026-12-05. Le domaine **Tracodex Qarib** de l'en-tête garde ses cinq domaines et reçoit un **menu latéral à huit rubriques** (`Donnees/Navigation.cs`) : Annuaire public (`/vitrine`), Ordonnance et réservation (`/patients`), Délais et seuils, Charte Qarib, Signalements, Recours, Sanctions, Journal du relais. Tous les écrans sont réservés à l'éditeur (liste fermée `ControleAcces`, la base revérifie le rôle) ; chaque modification exige un code de confirmation (action « editeur »), les contrôles de forme passent avant le code.

| Écran | Route | Contenu |
|---|---|---|
| Accueil et interrupteur | `/patients` | interrupteur **coupé par défaut** ; ouverture : cinq cases (R1 CNOP, R4 hébergeur, R7 avis juridique, avis du juriste loi 18-07, déclaration ANPDP), charte publiée, code ; couper demande un **motif obligatoire** dans une fenêtre (script 094) : **maintenance** = les cinq cases restent cochées, réouverture avec le code seulement ; **problème de conformité** = les cinq cases sont effacées ; 11 tuiles (signalements à décider, recours à trancher, alertes d'officines, photos échues, dossiers, charte, sanctions, relais, délais, refus comptés, blocages), chacune mène à son écran |
| Délais et seuils | `/patients/delais` | les 19 réglages (délais 30/15/30/30 min, refus 3, clôture 5 en 30 j, blocages 2 ans et 1 an, infirmés 3 en 90 j, recours 7 j, renvois, photos 7 j, horaires par défaut en HH:MM, conservation, codes faux) avec leurs bornes dans le champ ; un seul code |
| Charte Qarib | `/patients/charte` | versions publiées ; **Publier une version** (fenêtre : trois textes fr, ar, en de 20 à 20 000 caractères, paragraphes gardés, case « ajoute une obligation ») ; la version 1 devient la charte exigée |
| Signalements | `/patients/signalements` | liste paginée (20) filtrée par état ; officine, **wilaya code · nom**, motif, commentaire du pharmacien, décision, infirmés de l'officine (alerte au seuil) ; **Décider** : confirmer (blocage du compte, recours possible) ou infirmer (compté contre l'officine) |
| Recours | `/patients/recours` | liste paginée filtrée par état, échéance dépassée en rouge ; **Trancher** : accepter (sanction levée) ou rejeter, réponse motivée au patient |
| Sanctions | `/patients/sanctions` | types et dates seulement (jamais de pseudonyme) ; filtre par type (clôture, suspension, blocage, rappel, dernier avertissement) ; lien vers le recours de la sanction |
| Journal du relais | `/patients/relais` | nombre de messages par type, en attente et accusés, plus ancien en attente, essais ; jamais le contenu (une dizaine de types : sans pagination) |

- **Actions** (`Points/ActionsPatients.cs`, `POST /actions/patients/regler|delais|charte|signalements/decider|recours/decider`) : session de l'éditeur, jeton anti-falsification, débit limité « code ». Messages `patient_*`, `patientdelais_*`, `patientcharte_*`, `patientsignal_*`, `patientrecours_*` (un par statut de la base, testé).
- **Saisie gardée** après un refus : cases, délais (champs préfixés `d_` : sans préfixe, `code_faux_max` serait pris pour un code et jamais gardé), textes de décision, **trois textes de la charte gardés en entier** (`SaisiesGardees` : limite de 20 000 caractères pour les champs `charte_…`, 1 100 pour les autres).
- **Mesures du 2026-12-04** (copie jetable de la base de développement, 26 signalements, sanctions, recours et messages du relais d'essai ; central lancé sur le port 5197) : **0 px de défilement de page et 0 px horizontal, clair et sombre, 1 536 × 890 et 1 366 × 768, sur les sept écrans** (28 mesures) ; l'accueil de l'annuaire (`/vitrine`) aussi, avec son nouveau menu latéral ; seul le cadre d'un tableau défile. États mesurés en plus : message de réussite ou de refus affiché sur l'accueil et sur Délais, interrupteur ouvert avec son message. Essai de bout en bout (32 vérifications) : charte refusée sans version 1, publication (code faux refusé, textes gardés), ouverture avec les cinq cases, coupure, délais hors bornes refusés et saisie gardée, enregistrement, décision sur un signalement et sur un recours, sanction levée. Outils : `C:\MesAtlassian\demo-tracodex\outils\capture-patients-c7.mjs` et `essai-patients-c7.mjs`.
- **Tests** : `tests/Pharma.Cloud.Web.Tests/PatientsEcransTests.cs` (accès, listes fermées, bornes comparées au script 091, messages par statut, navigation, tuiles, saisie gardée, et un test sur base jetable qui appelle les onze fonctions par le dépôt avec de vrais codes).
- — `src/Pharma.Cloud.Web/Composants/Pages/Patients*.razor`, `Points/ActionsPatients.cs`, `Donnees/PatientsLibelles.cs`, `DepotEcrans.cs` (méthodes `Patients*`)

## Service matériel › Fournisseurs, catalogue et formules (2026-12-07, lot 1, script central 102)

« GO ALL » du titulaire sur le lot 1 de [service-materiel-etude.md](service-materiel-etude.md). Trois écrans de l'éditeur, rangés dans le domaine **Officines** de l'en-tête (menu latéral : Officines, Pharmacies de garde, Fournisseurs de matériel, Catalogue du matériel, Formules de matériel ; `Donnees/Navigation.cs`). Aucun autre rôle n'y accède.

| Écran | Route | Contenu |
|---|---|---|
| Fournisseurs de matériel | `/materiel/fournisseurs` | liste paginée (20) filtrée par raison sociale, statut (en discussion, actif, arrêté) et wilaya couverte ; fiche à droite : raison sociale, contact professionnel (nom, fonction, téléphone, e-mail), délai de livraison en jours, montage assuré ou non, mode de vente par défaut (revente, mise en relation), statut, **wilayas couvertes « code · nom »** ; **Notes de suivi** datées, ajout seul |
| Catalogue du matériel | `/materiel/catalogue` | liste paginée (20) filtrée par marque ou modèle, type (neuf types), fournisseur, état ; type, garantie et essai sous le nom de l'article ; **prix d'achat, marge par défaut (montant ou pourcentage), prix de vente calculé** ; fiche à droite : garantie du fournisseur en mois, date de l'essai avec le logiciel, article proposé ou retiré |
| Formules de matériel | `/materiel/formules` | trois types fixes (poste de caisse, poste de gestion, serveur) ; prix d'achat et prix de vente = somme des articles ; **Composition** : article du catalogue et quantité (0 retire la ligne) |

- **Actions** (`Points/ActionsMateriel.cs`, `POST /materiel/fournisseurs/enregistrer|noter`, `/materiel/catalogue/enregistrer`, `/materiel/formules/enregistrer|ligne`) : session de l'éditeur, jeton anti-falsification. **Code de confirmation** pour créer ou modifier un fournisseur, un article, une formule ou une ligne ; **pas de code pour une note de suivi**. Messages `matfourn_*`, `matnote_*`, `matarticle_*`, `matformule_*`, `matligne_*` (un par statut de la base, testé).
- **Saisie gardée** après un refus : tous les champs, les wilayas cochées comprises ; seul le code est à ressaisir.
- **Code de confirmation sur toute la largeur de la fiche** (2026-12-08, signalé par le titulaire) : dans la demi-colonne, le bouton « Envoyer un code » passait sous le bouton d'enregistrement (catalogue, fournisseur, formule) ou sortait de la fiche de 120 px (composition d'une formule) ; classe `formulaire-materiel` sur les formulaires des trois écrans, même règle que les commandes (`app.css`). Mesuré : plus aucun chevauchement sur les huit formulaires du matériel, 0 px de défilement de page, clair et sombre, aux deux tailles.
- **Marque et modèle d'un article (script central 104, 2026-12-08)** : dans la fiche, le **type** se choisit d'abord : la liste des marques et modèles se met à jour **dès que le type change**, sans bouton (paramètre `type_article`, `js/ecrans.js` : `select[data-envoyer-au-changement]` ; le bouton « Afficher ses modèles » n'apparaît que sans script, dans `<noscript>`), puis le modèle dans une liste **regroupée par marque** (`modele_ref`, référentiel de ce type) ; **« Autre »** fait apparaître « Marque (connue ou nouvelle) », avec la liste des marques connues, et « Nouveau modèle » (CSS `:has`, sans script ; champs toujours visibles si le navigateur ne connaît pas `:has`). Un modèle qui n'est pas de la liste du type est refusé par l'action (message `matarticle_reference`) ; après un refus, la fiche revient sur le même type. Mesures du 2026-12-08 (copie d'essai, port 5198, captures dans `C:\MesAtlassian\demo-tracodex\captures-materiel-104`) : 0 px de défilement de page et 0 px horizontal, clair et sombre, 1 536 × 890 et 1 366 × 768 (création pour deux types, fiche) ; la fiche ouverte défile en elle-même (298 px au plus à 1 366 × 768).
- **Prix d'achat et marges** : visibles par tout compte `editeur` (pas de nouveau droit à ce lot ; le droit séparé viendra avec le compte du technicien, lot 4). Montants en DA **sans mention de taxe** (point ouvert chez le comptable).
- **Tableaux** : classe `tableau-materiel` (`wwwroot/css/app.css`) : les textes passent à la ligne et le détail se range sous le nom, pour que les prix restent visibles ; les nombres restent sur une ligne.
- **Mesures du 2026-12-07** (copie jetable de la base de développement, supprimée ensuite : 26 fournisseurs, 27 articles, 4 formules d'essai ; central lancé sur le port 5198 ; captures dans `C:\MesAtlassian\demo-tracodex\captures-materiel-102`) : **0 px de défilement de page et 0 px horizontal, clair et sombre, 1 536 × 890 et 1 366 × 768, sur les trois écrans** et sur leur page 2 ; **0 px de débordement en largeur dans le cadre des trois tableaux** ; seul le cadre du tableau défile en hauteur. **Formulaire ouvert : 0 px de défilement de page aussi** (création et fiche d'un fournisseur, notes, création d'un article, composition d'une formule) : la fiche défile en elle-même et le tableau garde sa hauteur. Correction du même jour (« go fiche ouverte ») : un élément caché en position absolue sortait de la fiche et allongeait la page de 7 à 268 px, ce qui réduisait le tableau à trois lignes ; la fiche est devenue son repère (`.comptes-contact > .colonne-compte { position: relative; }`, règle commune à l'écran Comptes, dont les mesures sont inchangées). Le port des écrans se règle par `Ecrans__Port` (`ASPNETCORE_URLS` et `--urls` sont sans effet).
- **Tests** : `tests/Pharma.Cloud.Web.Tests/MaterielEcransTests.cs` (accès, routes, formulaires, listes fermées comparées aux contraintes du script 102, messages par statut, montants saisis, navigation, et un test sur base jetable qui parcourt les treize fonctions par le dépôt avec de vrais codes).
- — `src/Pharma.Cloud.Web/Composants/Pages/Materiel*.razor`, `Points/ActionsMateriel.cs`, `Donnees/MaterielLibelles.cs`, `DepotEcrans.cs` (méthodes `Materiel*`)

## Service matériel › Commandes de matériel (2026-12-07, lot 2, script central 103)

« go plan lot 2 » du titulaire. Écran de l'éditeur `/materiel/commandes`, rangé sous **Officines** (menu latéral : … Formules de matériel, **Commandes de matériel**). Aucun autre rôle n'y accède.

| Partie | Contenu |
|---|---|
| Liste (à gauche) | paginée (20), filtrée par numéro ou officine, étape et mode ; colonnes Devis (numéro, officine dessous), Étape, Mode, Lignes, Vente (DA) |
| Nouveau devis | recherche de l'officine par son nom (officines non résiliées, 20 au plus), puis officine, mode de vente, validité (30 jours proposés) et code |
| Fiche › Devis | officine, étape, mode, validité, nombre de lignes, totaux d'achat et de vente ; mode et validité modifiables tant que le devis n'est pas accepté |
| Fiche › Lignes | lignes du devis (quantité, désignation, fournisseur, achat, marge, total) ; ajouter ou changer un article (0 retire), marge « sans changement », en montant ou en pourcentage ; ajouter une formule (dépliée en ses articles) |
| Fiche › Étapes | dates des étapes faites ; seule l'étape suivante se saisit (date, règlement à l'étape « payé ») ; rappel si le devis est vide ou si le monteur manque |
| Fiche › Installation | qui monte (fournisseur ou technicien), date prévue, date faite |
| Fiche › Pièces | à partir du devis accepté : pièces du mode de la commande (références : type, numéro, date, montant, état du reversement), correction d'une pièce |
| Fiche › Annuler | motif (3 à 300 caractères), jusqu'à l'étape « commandé » |

- **Actions** (`Points/ActionsMaterielCommandes.cs`, `POST /materiel/commandes/creer|entete|ligne|formule|installation|avancer|annuler|piece`) : session de l'éditeur, jeton anti-falsification, **code de confirmation pour chacune**. Messages `matcmd_*`, `matcmdligne_*`, `matcmdformule_*`, `matcmdinstall_*`, `matcmdetape_*`, `matcmdannul_*`, `matcmdpiece_*` (un par statut de la base, testé). Après une réussite, la fiche s'ouvre sur la rubrique de l'action.
- **Saisie gardée** après un refus (huit formulaires distincts) ; seul le code est à ressaisir.
- **Mise en page** (`wwwroot/css/app.css`, classes `formulaire-commande` et `fiche-lignes`) : dans la fiche, le code de confirmation et son bouton prennent toute la largeur ; dans les lignes, le montant reste à droite sur une ligne. Corrigé le 2026-12-08 après la première série de captures (bouton « Envoyer un code » coupé à droite, montant affiché lettre par lettre).
- **Mesures du 2026-12-08** (copie d'essai restaurée depuis la sauvegarde, supprimée ensuite : 6 officines, 26 devis sur toutes les étapes, 77 lignes, 28 pièces ; central lancé sur le port 5198 ; 44 captures dans `C:\MesAtlassian\demo-tracodex\captures-materiel-103`) : **0 px de défilement de page et 0 px horizontal, clair et sombre, 1 536 × 890 et 1 366 × 768**, sur la liste, la page 2, la création, et les six rubriques de la fiche ; **0 px de débordement en largeur dans le cadre du tableau** ; le tableau défile dans son cadre, la fiche ouverte défile en elle-même (jusqu'à 1 082 px pour la correction d'une pièce à 1 366 × 768).
- **Tests** : `tests/Pharma.Cloud.Web.Tests/MaterielCommandesEcransTests.cs` (accès, routes, huit formulaires avec code, listes fermées comparées aux contraintes du script 103, étapes dans l'ordre de la base, messages par statut, navigation, et un test sur base jetable qui parcourt devis, lignes, étapes, installation, pièces et annulation avec de vrais codes).
- — `src/Pharma.Cloud.Web/Composants/Pages/MaterielCommandes.razor`, `Points/ActionsMaterielCommandes.cs`, `Donnees/MaterielLibelles.cs`, `DepotEcrans.cs` (méthodes `MatCommande*`)

## Comptes › Prix d'achat ; catalogue, formules et commandes sans le droit (2026-12-08, script central 107)

- **Comptes** : rubrique « Prix d'achat » (compte éditeur seulement) : état (« Visibles » ou « Masqués »), case « Voit les prix d'achat
  et marges », code ; action `POST /comptes/{compte}/prix-achat` (session de l'éditeur, débit limité). Saisie gardée (`compte-prix`).
- **Sans le droit** : catalogue sans colonnes « Achat » et « Marge », sans bouton « Ajouter un article », formulaire sans prix d'achat ni
  marge (note « masqués pour votre compte ; inchangés ») ; formules sans colonne « Prix d'achat » ; commandes sans « achat · marge » sur les
  lignes, sans champs de marge, sans « Total d'achat ».
- **Tests** : `tests/Pharma.Cloud.Web.Tests/MaterielPrixAchatEcransTests.cs`.

## Service matériel › Demandes des officines (2026-12-08, lot 5, script central 108)

« go lot 5 » du titulaire. Écran de l'éditeur `/materiel/demandes`, rangé sous **Officines** (menu latéral : … Interventions, Demandes des
officines). Ce que les officines envoient depuis leur poste (Administration › Matériel et service). Fiche et formulaires en fenêtre flottante
(`FenetreFiche`, large).

| Partie | Contenu |
|---|---|
| En-tête | compteurs « N demande(s) de devis à traiter, N panne(s) signalée(s) à affecter » ; deux vues : « Demandes de devis » / « Pannes signalées » (`?vue=pannes`) |
| Demandes de devis | paginée (20), filtrée par texte (n°, officine) et statut (à traiter, devis créé, sans suite) ; colonnes Demande (n°, officine), Statut (n° du devis ou motif), Lignes, Total indicatif, Reçue le |
| Fiche d'une demande | officine, date et n° de l'employé, statut, message, motif, lien vers le devis ; formules et matériel demandés (quantité, prix indicatif, « n'est plus proposé ») et total indicatif |
| Créer le devis | demande à traiter avec des lignes : mode de vente, date de validité (30 jours par défaut, un an au plus), code ; mène au devis brouillon dans « Commandes de matériel » |
| Classer sans suite | motif vu par l'officine (3 à 300 caractères), code |
| Pannes signalées | paginée (20), filtrée par statut (« en cours » ou un statut) ; colonnes Intervention (n°, officine, n° de l'employé ; lien vers sa fiche dans « Interventions »), Matériel (nature, matériel), Description, Statut (technicien ou « À affecter »), Signalée le |

- **Actions** (`Points/ActionsMaterielDemandes.cs`) : `POST /materiel/demandes/devis|classer` (session de l'éditeur, débit limité, code de confirmation ; contrôles de la base avant le code).
- **Saisie gardée** après un refus (deux formulaires) ; seul le code est à ressaisir.
- **Tests** : `tests/Pharma.Cloud.Web.Tests/MaterielDemandesEcransTests.cs` (accès des trois rôles, routes, code exigé, un message par statut de la base, statuts comparés à la contrainte, navigation).
- — `src/Pharma.Cloud.Web/Composants/Pages/MaterielDemandes.razor`, `Points/ActionsMaterielDemandes.cs`, `Donnees/DepotEcrans.cs`, `Donnees/MaterielLibelles.cs`, `Securite/SessionsEcrans.cs`, `Donnees/Navigation.cs`.

## Service matériel › Interventions et écran du technicien (2026-12-08, lot 4, script central 106)

« go lot 4 » du titulaire. Écran de l'éditeur `/materiel/interventions`, rangé sous **Officines** (menu latéral : … Parc installé, Interventions) ;
écran du technicien `/interventions` (« Mes interventions »). Fiches et formulaires en fenêtre flottante (`FenetreFiche`, large).

| Partie | Contenu |
|---|---|
| En-tête | « Ouvrir une intervention » |
| Liste (pleine largeur) | paginée (20), filtrée par texte (n°, officine, technicien), statut (« en cours » ou un statut), nature ; `?parc=N` : interventions d'un matériel (lien de la fiche du parc) ; colonnes Intervention (n°, officine), Matériel (nature, matériel), Statut (technicien, « travail fini »), Ouverte le |
| Ouvrir | officine cherchée par son nom puis choisie ; nature, matériel du parc de l'officine (non retiré ; « aucun en particulier » sauf remplacement), description, contact sur place, code |
| Fiche › Fiche | nature et statut, matériel (lien vers le parc), description, contact, date, technicien ; « Affecter à » (comptes techniciens actifs ou « Moi (l'éditeur) ») |
| Fiche › Rapport | formulaire commun (`RapportInterventionFormulaire`) : constat, travail fait, pièce, durée, essais, nos logiciels installés et retirés (remplacement), travail fini ; code |
| Fiche › Fournisseur | fournisseur et fin de sa garantie ; « Renvoyer au fournisseur » (avertissement si la garantie est finie, sans blocage) ou « Noter le retour du fournisseur » |
| Fiche › Fin | liste des contrôles (✓ / ○) ; remplacement : choix du nouvel ordinateur (ordinateurs de l'officine sauf l'ancien) et lien pour l'ajouter au parc ; « Terminer l'intervention » ; « Annuler l'intervention » avec motif |
| Fiche › Historique | événements datés avec leur auteur |
| Écran du technicien | onglets « En cours » / « Terminées » ; fiche (officine, matériel, emplacement, description, contact) et rapport sans code tant que l'intervention est prise en charge |

- **Actions** (`Points/ActionsMaterielInterventions.cs`) : `POST /materiel/interventions/ouvrir|affecter|renvoyer|retour|rapport|nouveau-poste|terminer|annuler` (session de l'éditeur, débit limité, code de confirmation) ; `POST /interventions/rapport` (session du technicien, débit limité, sans code).
- **Accès** : le technicien a une liste fermée (`/interventions`, `/actions/interventions/rapport` et les écrans communs : mot de passe, journal) ; « / » le mène à ses interventions ; tout le reste : « accès refusé ». Menu : « Mes interventions », « Journal ».
- **Comptes** : rôle « Technicien (interventions) » à la création et dans le filtre de la liste ; le message d'identifiant envoyé nomme le rôle.
- **Saisie gardée** après un refus (neuf formulaires distincts) ; seul le code est à ressaisir.
- **Tests** : `tests/Pharma.Cloud.Web.Tests/MaterielInterventionsEcransTests.cs` (accès des trois rôles, routes, code exigé, un message par statut de la base, listes fermées comparées aux contraintes, navigation, comptes, parcours complet sur base jetable : remplacement d'un ordinateur jusqu'à la fin, cloisonnement du technicien).
- — `src/Pharma.Cloud.Web/Composants/Pages/MaterielInterventions.razor`, `Composants/Pages/InterventionsTechnicien.razor`, `Composants/Partages/RapportInterventionFormulaire.razor`, `Points/ActionsMaterielInterventions.cs`, `Securite/SessionsEcrans.cs`, `Donnees/Navigation.cs`.

## Lot « export » : engagement du technicien, bandeau de la nomenclature (2026-12-13, scripts centraux 132 et 133)

| Écran | Contenu |
| --- | --- |
| `/interventions` « Mes interventions » (technicien), version non acceptée | Seul l'engagement s'affiche : nom du compte, champ « Société pour laquelle vous intervenez » puis « Afficher l'engagement » ; le texte exact rempli (dans un cadre qui défile seul), son empreinte SHA-256, la case « J'ai lu et j'accepte cet engagement » et « Accepter l'engagement » ; « Changer la société » revient à la saisie. Aucune liste d'interventions tant que la version en vigueur n'est pas acceptée (la base refuse aussi). |
| `/interventions`, version acceptée | Sous le titre : version, date et empreinte acceptées, lien « Relire » (fenêtre : version, date, société déclarée, empreinte, texte exact accepté). La liste et les fiches sont celles du lot 4 (script 106). |
| `/materiel/interventions` (éditeur), fiche, « Affecter à » | Chaque technicien porte son état : « engagement v1 accepté le … », « engagement : v1 acceptée, v2 à accepter » ou « engagement non accepté » ; un technicien non à jour est grisé (sauf s'il est déjà l'affecté) et la base refuse l'affectation (« engagement ») avant le code. |
| `/officines` (accueil de l'éditeur) | Bandeau « La nomenclature nationale de <mois> n'est pas encore déposée au central » tant qu'aucun fichier de nomenclature n'est déposé dans le mois (dernier dépôt, courriel de rappel du mois envoyé ou non) ; absent une fois déposée, ou si le script 133 n'est pas passé. |

- **Actions** (`Points/ActionsEngagementTechnicien.cs`) : `POST /interventions/engagement-apercu` (société vérifiée, texte affiché à la page suivante ; la saisie revient du serveur, jamais dans l'adresse) et `POST /interventions/engagement` (case, version et empreinte du texte affiché ; adresse du client gardée) ; session du technicien, débit limité, sans code de confirmation. Messages : `engagement_societe`, `engagement_case`, `engagement_version`, `engagement_texte_change`, `engagement_aucune`, `engagement_refuse`, `engagement_accepte`, `matinter_engagement`.
- **Accès** : les deux actions sont ajoutées à la liste fermée du technicien (`Securite/SessionsEcrans.cs`).
- **Service d'arrière-plan du central** : `ServiceRappelNomenclature` (une fois par heure, courriel au plus un par mois) et purge des pages vues du stock dans `EntretienJournalReseau` (toutes les 24 heures).
- **Tests** : `tests/Pharma.Cloud.Web.Tests/EngagementTechnicienEcransTests.cs`, `MaterielInterventionsEcransTests.cs` (parcours sur base jetable avec l'acceptation), `tests/Pharma.Cloud.Tests/RappelNomenclatureEtEngagementTests.cs` (texte du gabarit identique au document validé), `database/migration/cloud/tests/132_…_tests.sql` et `133_…_tests.sql`.
- — `src/Pharma.Cloud.Web/Composants/Pages/InterventionsTechnicien.razor`, `Composants/Partages/TexteEngagementAffiche.razor`, `Composants/Pages/MaterielInterventions.razor`, `Composants/Pages/Officines.razor`, `wwwroot/css/app.css`.

## Service matériel › Parc installé (2026-12-08, lot 3, script central 105)

« go lot 3 » du titulaire. Écran de l'éditeur `/materiel/parc`, rangé sous **Officines** (menu latéral : … Commandes de matériel, Parc installé). Choix retenus : emplacement saisi en texte libre, garant dû au pharmacien = le fournisseur par défaut, garanties comptées depuis la date de pose.

| Partie | Contenu |
|---|---|
| En-tête | « Ajouter un matériel » ; bouton d'alerte « N garanties finissent dans 30 jours » (mène à la liste filtrée), seulement s'il y en a |
| Liste (pleine largeur) | paginée (20), filtrée par texte (officine, série, marque, modèle, emplacement), type, état et garantie (finit dans les 30 jours, échues) ; colonnes Matériel (marque et modèle, type et n° de série dessous), Officine (emplacement dessous), État (« À mettre en service » dessous si besoin), Fin de garantie (« Pharmacien jj/mm/aaaa », « Fournisseur jj/mm/aaaa » dessous) |
| Ajouter un matériel | lignes des commandes livrées ou installées pas encore toutes posées (une ligne choisie remplit officine, modèle, article, commande, fournisseur et durées) ; sans commande : recherche de l'officine par son nom et choix du type, puis officine et modèle du référentiel ; numéro de série, emplacement, date de pose, garant, deux durées en mois, fournisseur |
| Fiche › Fiche | type et n° de série, pose et emplacement, deux garanties (durée, garant ou fournisseur) et leur **date de fin** sur une ligne à part (« · finit bientôt » ou « · finie » si besoin) ; sous chaque durée du formulaire, « Fin de garantie : jj/mm/aaaa » recalculée pendant la saisie (ecrans.js, `data-fin-garantie`), commande d'origine ; modification (sauf modèle, officine et commande) tant que le matériel n'est pas retiré |
| Fiche › Mise en service | date, technicien, essais faits (six cases), accord du pharmacien, note |
| Fiche › État | en service, en panne, retiré (date obligatoire, définitif) |

- **Depuis une commande** : la rubrique « Installation » d'une commande livrée ou installée a le lien « le poser au parc installé ».
- **Actions** (`Points/ActionsMaterielParc.cs`, `POST /materiel/parc/enregistrer|service|etat`) : session de l'éditeur, débit limité, code de confirmation ; essais cochés lus dans le formulaire (un tableau en paramètre faisait tomber toutes les routes : test `RoutesEcransTests` ajouté, il construit toutes les routes sans base).
- **Saisie gardée** après un refus (trois formulaires distincts) ; seul le code est à ressaisir.
- **Mise en page** (`wwwroot/css/app.css`) : fins de garantie sur une ligne (`td.dates`), essais en deux colonnes (`cases-essais`, jamais la classe `champ`).
- **Mesures du 2026-12-08** (copie d'essai `pharmacie_cloud_m105_essai` restaurée depuis la sauvegarde : 6 officines, 44 matériels, 4 commandes livrées ou installées) : clair et sombre, 1 536 × 890 et 1 366 × 768, liste, filtres, ajout (sans commande, depuis une commande, recherche), fiche, mise en service, état, matériel retiré, rubrique Installation d'une commande : **défilement de la page 0, défilement horizontal 0** partout ; seuls le tableau et la fiche ouverte défilent. Écritures essayées dans le navigateur : ajout depuis une commande, mise en service avec deux essais cochés et l'accord, passage en panne.
- **Tests** : `tests/Pharma.Cloud.Web.Tests/MaterielParcEcransTests.cs` (accès, routes, trois formulaires avec code, un message par statut de la base, listes fermées comparées aux contraintes, lien depuis les commandes, navigation, parcours complet sur base jetable) et `RoutesEcransTests.cs`.
- — `src/Pharma.Cloud.Web/Composants/Pages/MaterielParc.razor`, `Points/ActionsMaterielParc.cs`, `Donnees/MaterielLibelles.cs`, `Donnees/DepotEcrans.cs`.

## Officines › Version légère (2026-12-10, sous-lot 1b, scripts centraux 110 et 111)

« go 1b » du titulaire. Écrans de l'éditeur rangés sous **Officines** (menu latéral : Officines, Version légère, Services de la version légère…).
Plan : `docs/taches/2026-12-10-version-legere-etape1/plan.md` (hors git).

| Écran | Contenu |
|---|---|
| `/legeres` | liste paginée (20), filtrée par nom ou n° d'agrément, état, wilaya (« 16 · Alger ») ; colonnes Officine, N° d'agrément, Wilaya, Commune, État, Titulaire, Services ouverts (sur 7), Créée le. Fiche en fenêtre (`FenetreFiche`) : **Fiche** (contact du titulaire masqué), **Modifier la fiche** (wilaya changeable, puis commune), **État** (active, suspendue, résiliée), **Services** (général, officine, état résultant ; un interrupteur à la fois), **N° d'agrément** |
| `/legeres/nouvelle` | 1. wilaya ; 2. vérification (n° d'agrément, case du rappel), officine (nom, téléphone, adresse, commune), compte du titulaire (identifiant, nom, e-mail, téléphone), case « envoyer l'identifiant », motif, code « legere » ; mène à la page du mot de passe provisoire (lien « Officine légère créée ») |
| `/legeres/services` | interrupteurs généraux des 7 services (fermés par défaut), un à la fois, motif et code |
| `/officines/{id}/agrement` | n° d'agrément d'une officine équipée (motif, code « editeur ») ; une officine légère renvoie vers sa fiche |
| `/officines` et `/officines/{id}` | colonne « État » : « Version légère » (et jamais « en retard ») pour une officine légère, sans colonne de plus (le tableau défilait en largeur à 1 366 × 768) ; fiche : type et n° d'agrément ; officine légère : ni nouveau code ni révocation, lien « Ouvrir dans Version légère » |

- **Actions** (`Points/ActionsLegere.cs`) : `POST /legeres/creer|fiche|etat|service` et `/officines/agrement` (session de l'éditeur, débit limité « code », code de confirmation ; contrôles de la base avant le code ; aucun texte saisi dans l'adresse).
- **Saisie gardée** après un refus (sept formulaires) ; seul le code est à ressaisir.
- **Tests** : `tests/Pharma.Cloud.Web.Tests/LegereEcransTests.cs` (accès des trois rôles, routes, code par action, formulaires, mot de passe provisoire, un message par statut de la base, listes fermées, retour, navigation, état « Version légère ») ; tests SQL `111_version_legere_ecrans_tests.sql`.
- — `src/Pharma.Cloud.Web/Composants/Pages/Legeres.razor`, `LegereNouvelle.razor`, `LegereServices.razor`, `OfficineAgrement.razor`, `Officines.razor`, `Officine.razor`, `MotDePasseAffiche.razor`, `Points/ActionsLegere.cs`, `Donnees/LegereLibelles.cs`, `Donnees/DepotEcrans.cs`, `Donnees/Navigation.cs`, `Donnees/Rubriques.cs`, `Codes/ActionsCode.cs`, `Securite/SessionsEcrans.cs`.
- **Mise en page** (mesures du 2026-12-10, sous-lot 1d, clair et sombre, 1 536 × 890 et 1 366 × 768, aucun défilement de page ni en largeur) : création en quatre colonnes (vérification et nom, adresse et téléphone, compte du titulaire, confirmation), wilaya choisie dans l'en-tête ; « Services de la version légère » et rubrique « Services » de la fenêtre : tableau et formulaire côte à côte (les 7 services visibles ; dans la fenêtre, une colonne « État pour l'officine », date du changement en info-bulle).
- **Courriel au titulaire** après chaque changement réussi (fiche, état, service de l'officine, service général) : voir ci-dessous ; s'il n'est pas parti, un avertissement s'affiche dans la fenêtre ou la page (« prévenez-le autrement » ou « réglage Envoi des codes absent »).

## Officines › Demandes d'adhésion (2026-12-10, sous-lot 1f, script central 113, script patient 007)

« go 1f » du titulaire. Écran de l'**éditeur** (menu latéral sous Officines ; bouton depuis « Version légère »).

| Écran | Contenu |
|---|---|
| `/legeres/demandes` | deux vues : **Demandes** (reçues, paginées, filtrées par état et formule ; officine, wilaya « 16 · Alger », formule, état, reçue le) et **Liens** (envoyés : indice de l'adresse « p***@domaine », état, expire le, sort des deux courriels) |
| `/legeres/demandes?demande=…&rubrique=decider` | **éditeur** : liste « Décision » ouverte sur « Choisir… » (obligatoire ; « Suite commerciale » pour la version complète seulement, « Refusée ») ; sous la liste, pour une demande légère reçue : « Pour accepter : Créer l'officine légère depuis la demande » (« go décision vide », 2026-12-10) |
| Fenêtre « Nouveau lien » | adresse du pharmacien, motif, code « demande » ; deux courriels (lien, puis code et empreinte de clé) ; message si l'un n'est pas parti |
| Fenêtre « Annuler le lien » | motif, code « demande » |
| Fenêtre d'une demande | fiche par rubriques (officine, titulaire, agrément, consentement) ; **photo de l'agrément** sur code (2 minutes, cette session seulement) ; décision (légère → « Créer l'officine légère » vers `/legeres/nouvelle?demande=…` ; complète → suite commerciale ; refus) ; effacement de la photo ou de la demande |
| Fenêtre d'une demande › **Corriger** (script 114, 2026-12-10) | demande « reçue » seulement : formule, nom, adresse, wilaya (« Changer de wilaya ») et commune, téléphones, titulaire, n° d'agrément ; e-mail affiché, **non modifiable** ; motif, code « demande ». La fiche marque chaque champ corrigé « corrigé par l'éditeur · envoyé : … » et la ligne « Correction » (auteur, date) ; la saisie d'origine reste gardée |
| `/legeres/nouvelle` (script 114) | sans demande reprise : panneau « Demandes d'adhésion reçues (version légère) » en tête (10 au plus, « Partir de la demande de … », wilaya code et nom, commune, reçue le ; lien vers toutes les demandes reçues) |
| `/legeres/passage` (script 115) | **éditeur** : demandes de démonstration des titulaires légers (filtre « à rappeler / traitées », paginées ; officine, wilaya « 16 · Alger », rappel souhaité, demandée le, état) ; fenêtre d'une demande (commune, téléphone, message, « Marquer traitée » : motif, code « legere ») ; à droite, texte d'offre de passage (code « legere », motif) |
| `/legeres/produits` (script 125, lot 6 H2-0) | **éditeur** : référentiel des produits au central : chiffres du référentiel chargé (fichier, date, auteur, en vigueur, non renouvelés, retirés, psychotropes, listes I et II, libres), recherche paginée (texte sans accents, classe, situation) ; « Charger un fichier » ouvre en fenêtre les fichiers de nomenclature gardés (5 par page), puis la confirmation (code « legere », journal de sécurité). Lecture et classement comme au poste. |
| `/legeres/invitations` (script 128, lot 6 H2-7) | **éditeur** : invitations de pharmacies hors Tracodex envoyées par les postes des officines équipées : filtre d'état (nouvelle, prise en charge, écartée), 20 par page, nouvelles d'abord (les plus anciennes en tête) ; pharmacie (pastille « n invitations » si plusieurs postes l'ont invitée), wilaya « code · nom », commune, téléphone de l'officine, officine qui invite, état. La ligne s'ouvre en fenêtre : « Prise en charge » ou « Écartée » (raison de 3 à 200 caractères), une seule fois, sans code, journal des accès. Liens « Créer une officine légère » et « Officines légères ». |
| `/legeres?officine=…&rubrique=passage` (script 116) | **éditeur** : rubrique « Passage au logiciel complet » de la fenêtre d'une officine légère : état (aucune préparation, préparée jusqu'au…, faite le…), « Préparer le passage » puis « Nouveau code d'activation » (motif + code « legere » ; code d'activation de mise à niveau 24 h affiché une fois sur `/officines/{id}/code-affiche`), « Annuler la préparation » (motif + code) ; l'étape 2 du mode d'emploi donne la commande d'installation `00_creer_base_officine.ps1 -OfficineId <code>` (script 118, lot MN2) |
| `/mes-officines/{id}` d'une officine légère (script 115) | **titulaire** : panneau « Aller plus loin avec Tracodex » (« Demander une démonstration », « Plus tard » 30 jours), questions fréquentes repliées, mention « Automatique avec le logiciel complet » sous 3 services ; fenêtre de demande (créneau, message, code « passage ») |
| `/legeres/demandes/piece` | image seule, servie après ouverture sur code (CSP `default-src 'none'; sandbox`, `no-store`, `nosniff`) |
| Page publique `demande.html` (site Tracodex Qarib) | jeton lu puis effacé du fragment ; code et empreinte de clé ; formule, officine, wilaya et commune, titulaire, n° d'agrément, photo ; consentement ; envoi chiffré par morceaux |

- **Actions** (`Points/ActionsDemandes.cs`) : `POST /legeres/demandes/lien|lien/annuler|piece|decider|effacer|modifier` (session de l'éditeur, débit « code », code « demande ») ; `/legeres/creer` clôt la demande si elle est donnée.
- **Tests** : `tests/Pharma.Cloud.Web.Tests/DemandesEcransTests.cs`, `tests/Pharma.Cloud.Tests/RelaisDemandesTests.cs`, `tests/Pharma.Vitrine.Tests/EnveloppeVecteursPwaTests.cs` (domaine « tracodex-agrement-v1 » : ouverture par .NET, refus comme ordonnance), tests SQL `113_version_legere_demandes_tests.sql` et `qarib/tests/007_demandes_tracodex_tests.sql`.
- — `src/Pharma.Cloud.Web/Composants/Pages/LegereDemandes.razor`, `Points/ActionsDemandes.cs`, `Donnees/DemandeLibelles.cs`, `Codes/PieceSure.cs`, `Securite/PiecesAffichees.cs`, `src/Pharma.Vitrine/wwwroot/demande.html`, `js/demande.js`, `js/api-demande.js`
- **Vérifié à l'écran** le 2026-12-10 (démo vivante sur la copie d'essai, écrans 5084) : fiche, rubrique « Corriger » et « Créer une officine légère » mesurées en clair et en sombre à 1536×890 et 1366×768 (aucun défilement de page ni débordement) ; parcours de bout en bout (lien, page publique, relève, photo, création).
## Mes officines › officine de la version légère (2026-12-10, sous-lot 1c, scripts centraux 110 et 112)

« go 1c » du titulaire. Écrans du **titulaire** d'une officine légère (aucune écriture).

| Écran | Contenu |
|---|---|
| `/mes-officines` | l'officine légère a pour état « Version légère · active / suspendue / résiliée » (jamais « en attente d'activation » ni « en retard » : aucun poste), dernier contact « — » ; aucune colonne de plus |
| `/mes-officines/{id}` | à la place du tableau de bord (non lu, non noté) : **Fiche de l'officine** (nom, adresse, commune « wilaya 16 · Alger », téléphone, n° d'agrément, état et date, inscrite le) et **Services** (Ouvert, Suspendu par l'éditeur, Bientôt), côte à côte ; avertissement si l'officine est suspendue ou résiliée, avec le motif |
| Menu de l'officine | « Fiche et services » seulement ; pas de « Retirer l'officine » (un seul compte, tenu par l'éditeur) |
| `/mes-officines/{id}/retirer` | pour une officine légère : explication (pas de poste pour un nouveau rattachement ; demander la résiliation à l'éditeur), aucun formulaire |
| `/mes-officines/{id}/demander` (script 126, lot 6 H2-5) | **titulaire** d'une officine légère : « Demander à un confrère » : recherche dans le référentiel du central (3 caractères, 10 par page, jamais de psychotrope, stupéfiant ni retiré), « Ajouter » avec les boîtes ; demande en cours (adresse « l ») avec confrère relié (« nom · code · wilaya »), patient qui attend ou reviendra, boîtes, « Retirer » ; « Envoyer la demande » sans code ; refus : saisie gardée |
| `/mes-officines/{id}/demandes-envoyees` (script 126, lot 6 H2-5) | **titulaire** d'une officine légère : demandes envoyées, filtre d'état, 20 par page, remises en premier ; fenêtre de la demande (produits demandés, accordés, lots remis, raison) ; « Annuler la demande » (raison 3 à 200 caractères, ZoneTexte) si envoyée ou acceptée ; « Boîtes reçues » si remise. Lien « Envoyées » sur la fiche |

- **Courriels de changement** (`Points/AvisLegere.cs`, décision B6) : après chaque changement réussi de l'éditeur, au titulaire concerné (interrupteur général : à chaque titulaire d'une officine légère non résiliée) ; objet et texte : nature du changement, nom de SON officine, motif, lien vers « Mes officines » si l'adresse des écrans est réglée (aucun lien après une résiliation) ; aucune donnée d'un tiers. Compte SMTP du réglage « Envoi des codes » ; 15 s par envoi, 40 s au total ; sort noté au journal des accès (`legere_avis`, sujet et résultat seulement).
- **Tests** : `tests/Pharma.Cloud.Web.Tests/LegereTitulaireTests.cs` (état propre dans « Mes officines », fiche à la place du tableau de bord, menu sans retrait, services comparés à la base, textes des courriels sans adresse, courriel seulement après une réussite, avertissement) ; tests SQL `112_version_legere_titulaire_tests.sql`.
- — `src/Pharma.Cloud.Web/Composants/Partages/FicheLegereTitulaire.razor`, `Composants/Pages/TableauBord.razor`, `MesOfficines.razor`, `RetirerOfficine.razor`, `Composants/Mise/MiseEnPage.razor`, `Points/AvisLegere.cs`, `Points/ActionsLegere.cs`, `Donnees/LegereLibelles.cs`, `Donnees/FilAriane.cs`, `Donnees/Rubriques.cs`, `Donnees/DepotEcrans.cs`.
