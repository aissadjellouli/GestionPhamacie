# Version légère pour les officines équipées d'un autre logiciel — étude de faisabilité (2026-12-07)

> **État : étude seulement, rien n'est codé, rien n'a été essayé.** Les constats viennent d'une lecture du code et de la documentation le 2026-12-07 (fichiers cités en section 3). Les points marqués « INCONNU » ou « À CONFIRMER » restent ouverts.

## 1. Besoin (titulaire, 2026-12-07)

Offrir à une pharmacie équipée d'un autre logiciel une version légère qui lui donne accès à quelques services (réseaux d'officines, gardes, et en complément l'envoi d'ordonnances par les patients), afin de :
- lui faire connaître le logiciel et l'amener à s'équiper chez l'éditeur ;
- utiliser ce portail pour des campagnes de publicité.

## 2. Verdict

La version légère est **faisable**, mais pas en ouvrant simplement un compte sur le portail : aujourd'hui presque tout passe par le poste local.

| Service | Faisable sans le logiciel local | Effort | Ce qui bloque aujourd'hui |
| --- | --- | --- | --- |
| Pharmacies de garde | Oui | Faible | La zone de l'officine ne vient que de la synchronisation |
| Réseaux d'entraide (adhérer, inviter, voter) | Oui | Faible à moyen | Le droit « reseaux » ne s'accorde que depuis le poste |
| Recherche d'un produit dans le réseau | Oui, en consultation | Moyen | La recherche n'existe que sur le poste, avec le pack G |
| Apparaître dans les recherches des autres | Non | — | Il faut un stock synchronisé |
| Fiche publique (vitrine) | Oui | Moyen | Fiche, horaires et accord ne se saisissent que sur le poste |
| Ordonnances des patients (Qarib) | Pas par le portail seul : petit programme installé (section 5, voie A) | Fort | La photo ne se déchiffre aujourd'hui que sur le serveur de l'officine |
| Échanges entre confrères (envoyer, recevoir, répondre) | Oui, saisie manuelle | Moyen | L'alerte n'arrive qu'au poste (section 4 ter) |
| Présence dans l'application patient | Oui, sans disponibilité | Moyen | Règle des 15 jours, fiche saisie au poste (section 4 quater) |
| Campagnes, annonces, actualités | Oui | Moyen | Rien n'existe, tout est à créer |

## 3. Constats

### 3.1 Inscription et comptes

- Seul l'éditeur crée une officine au central (`cloud_ecran_creer_officine`, `database/migration/cloud/031_ecrans_editeur.sql`) ; la création produit un code d'activation de 24 h qui sert au certificat du serveur local (`001_base_centrale.sql`).
- Le titulaire se rattache à l'officine par un code de rattachement (`032_ecrans_titulaire.sql`), tiré par la console ou par le poste avec son certificat (`033_code_rattachement_poste.sql`). Aucun écran du central ne le tire. Le poste ne le propose que si la synchronisation est activée (`ecrans-central.md` § 3 ter).
- Le rattachement donne les droits « consulter » et « journal_acces » seulement (`043_regles_rattachement_ordres_central.sql`).
- Deux rôles au central, étanches : éditeur et titulaire (`030_comptes_distants.sql`, `ecrans-central.md` § 2). **Aucune notion d'officine « non équipée », « invitée » ou « prospect ».**

### 3.2 Réseaux et recherche de stock

- Le central garde un résumé du stock (`reseau_disponibilite`), recalculé depuis les tables miroirs alimentées par la synchronisation (`045_reseau_disponibilite.sql`). Il n'interroge pas les officines.
- La recherche passe uniquement par le certificat du poste (`src/Pharma.Cloud.Api/Reseau/ReseauPoste.cs`) et, côté local, par le pack G (`src/Pharma.Api/Endpoints/ReseauEndpoints.cs`). Aucune recherche sur le site central (`RechercheReseaux.razor` est l'interrupteur de l'éditeur).
- On peut chercher sans partager son stock (scripts centraux 076 et 077). Une officine sans stock synchronisé n'apparaît jamais dans les résultats (068).
- Depuis le central, le titulaire signe la charte, adhère aux réseaux, en crée, invite, vote, porte plainte, signale une faute (`ecrans-central.md` § 3 undecies à quindecies). Ces écrans exigent le droit « reseaux », accordé seulement depuis le poste (`055_droit_reseaux.sql`).
- Sur le poste restent : la localisation, le réglage du partage, les exceptions par réseau, la recherche.
- Charte : elle exige la signature et la localisation (wilaya au moins) ; la réciprocité a été retirée en version 2 (`078_charte_v2_sans_reciprocite.sql`). Elle n'impose pas le logiciel, mais son texte dit « signée dans le logiciel » (`047_reseau_charte_reseaux_defaut.sql`).

### 3.3 Pharmacies de garde

- Saisie (responsable de zone ou éditeur), import et confirmation au central ; ouvert à toute officine inscrite, même sans partage de stock (`063_pharmacies_de_garde.sql`).
- La zone d'une officine vient du miroir `pharmacie` : sans synchronisation, elle est vide (« commune non renseignée »).
- La confirmation exige le droit « reseaux ». L'affichage sur le poste passe par son certificat (`GardesPoste.cs`).

### 3.4 Offre

- Le pack G couvre la synchronisation, l'accès à distance et le réseau d'officines (`offre-et-options.md`). Il est contrôlé côté local ; aucun contrôle de pack trouvé au central.

### 3.5 Fiche publique (vitrine)

- Fiche, horaires et accord du titulaire se règlent sur le poste (droit `vitrine.regler`, script officine 207) et montent au central par la synchronisation ; aucune route d'écriture au central (`regles-metier.md`).
- Une officine qui n'a envoyé aucun lot depuis 15 jours est écartée (« silencieuse ») de la vitrine et de la cascade Qarib.
- Les interrupteurs de l'éditeur sont au central, coupés par défaut.

### 3.6 Ordonnances des patients (Qarib)

- Trajet : téléphone du patient → service patient → relais du central → relève par l'API locale toutes les 15 s (`src/Pharma.Api/Taches/ReleveQarib.cs`). Chaque copie est effacée quand l'étape suivante accuse réception.
- La photo est chiffrée sur le téléphone. La clé privée est créée sur le serveur de l'officine, gardée dans un fichier protégé, jamais en base ni envoyée (`src/Pharma.Infrastructure/Patients/Qarib/CleQaribFichier.cs`). Le central ne peut pas lire la photo, et c'est une règle écrite (script central 091, script qarib 003).
- Dépendances locales : le jugement lit le catalogue local (contrôle des psychotropes), la mise de côté réserve le stock local, le retrait passe par la caisse (`JugementQarib.cs`, `regles-metier.md`).
- Alerte à l'arrivée : signal du poste et son (`SonAlerteQarib.cs`). Aucun équivalent au central ; les écrans Qarib du central sont réservés à l'éditeur.
- Préalables juridiques notés dans la documentation : avis du juriste (loi 18-07), déclaration ANPDP, avis CNOP, hébergeur. **Aucun n'est noté comme obtenu.**

## 4. Les quatre blocages à lever

1. **Inscription** : pas de création ni de rattachement sans poste ou console.
2. **Droit « reseaux »** : accordé seulement depuis le poste. Levé pour l'officine légère par la règle de la section 4 bis.
3. **Localisation et fiche** : saisies sur le poste, montées par la synchronisation.
4. **Officine silencieuse** : écartée après 15 jours sans synchronisation.

## 4 bis. Droit « reseaux » de l'officine légère (décisions du titulaire, 2026-12-09)

**Constat** (`055_droit_reseaux.sql`) : « reseaux » est une valeur de `compte_officine.droits`, accordée seulement par `cloud_poste_compte_droits` (certificat du poste). Les 22 écrans des réseaux contrôlent la présence du droit, pas son origine : ils n'ont rien à changer.

**Règle retenue (voie A)**, pour l'officine de type « légère » seulement :
- **Accord** : l'éditeur, en validant l'inscription (pièce justificative vérifiée), donne au compte du titulaire les droits « consulter » et « reseaux » ; l'accord est noté au journal de sécurité de l'officine.
- **Un seul compte** : celui du titulaire. Pas d'autre compte, donc pas de délégation du droit.
- **Retrait, deux mécanismes** :
  1. l'éditeur retire le droit au central (tous les réseaux), avec trace au journal de sécurité ;
  2. les sanctions des réseaux déjà en place s'appliquent comme à tout membre (rappel à l'ordre, vote d'expulsion, faute grave : `regles-metier.md`). Constat : une expulsion retire l'officine **d'un** réseau, elle ne retire pas le droit « reseaux ». **Décidé (2026-12-09)** : un vote d'exclusion retire l'officine du seul réseau concerné ; il ne coupe ni le droit « reseaux » ni les autres services. Seul l'éditeur coupe un service (section 4 quinquies).
- **Passage au logiciel complet** : l'officine quitte le type « légère », la gestion des droits revient au poste ; le compte garde ses droits.
- **Officine équipée** : rien ne change, le poste reste seul à accorder les droits.

Voies écartées : droit implicite par type d'officine (B), accord par le titulaire lui-même avec un code (C), interrupteur par officine (D).

## 4 ter. Notifications des échanges entre confrères (demande du titulaire, 2026-12-09)

**Demande** : la version légère reçoit les notifications des échanges entre officines.

**Constats** (`reste-a-faire-synthese.md`, section « Échanges entre officines… ») :
- Le registre des échanges (lot 1) et la demande à un confrère (lot 2) existent sur le poste. Une fiche de confrère **reliée** à une officine du réseau passe par le central (lot 2c) ; une fiche **non reliée** (hors Tracodex) garde le circuit local : appel téléphonique, échange donné ou reçu saisi à la main, bon d'échange.
- Chez le confrère Tracodex, la demande arrive en **alerte au poste**, par le même mécanisme que les ordonnances Qarib. Il voit : officine, n° DEM, produits, quantités, patient qui attend ou qui revient, nom de l'employé demandeur ; jamais de donnée du patient.
- Demande valable 24 heures (O2).
- Le réseau du lot 2c est codé : le groupe du titulaire est actif, les réseaux par défaut et d'entraide sont coupés par l'interrupteur de l'éditeur (RS4) jusqu'à R1-R6.
- **H2** (« module complet » pour les confrères hors Tracodex : inscription par l'éditeur, accès au site du central, réponses manuelles) est au plan, sans code. **La version légère est le support naturel de H2.**
- Une officine légère n'a pas de poste : l'alerte au poste ne la touche pas. Le central envoie déjà des courriels (codes de confirmation, `regles-metier.md` « Codes de confirmation du central et e-mails ») ; aucun envoi de SMS n'a été trouvé dans cette lecture.

**Proposition (à valider)** :
- **Recevoir** : la demande d'un confrère Tracodex arrive à l'officine légère sur le portail (liste « Demandes reçues ») et par **courriel** (sans donnée du patient, comme au poste) ; rappel avant la fin des 24 heures.
- **Répondre** à la main sur le portail : accepter (quantité donnée), refuser (raison), ou sans réponse → demande expirée. La réponse revient au poste du demandeur comme une réponse de confrère Tracodex.
- **Suivre** : sur le portail, historique des échanges avec chaque confrère et solde (« X vous doit » / « Vous devez X à … »), calculé à partir des échanges confirmés par l'officine Tracodex. L'officine légère n'a pas de stock dans le logiciel : rien ne bouge chez elle, elle tient son stock dans son propre logiciel.
- **Côté Tracodex** : la fiche confrère peut être **reliée** à l'officine légère ; la demande part alors par le central au lieu du téléphone ; le reste (registre, bon d'échange, balance) ne change pas.
- **Argument de vente** : « avec le logiciel complet, l'échange entre dans votre stock et votre caisse tout seul ».

**Décisions du titulaire (2026-12-09)** :
1. L'officine légère **envoie aussi** des demandes à ses confrères (saisie des produits et quantités sur le portail), en plus de recevoir et répondre.
2. Canal hors portail : **courriel** seulement (pas de SMS).
3. **Psychotropes exclus** des échanges de l'officine légère, dans les deux sens.
4. **Tous les réseaux** : groupe du titulaire, réseaux par défaut et d'entraide (ces deux derniers restent soumis à l'interrupteur RS4 de l'éditeur, comme pour tous).

**Alerte à l'arrivée (décision du 2026-12-09)** : une demande d'échange ou une ordonnance qui arrive s'affiche **à l'écran du portail avec un son**, comme sur le poste de l'officine équipée, en plus du courriel.
- Proposition technique (à valider, non essayée) : page du portail ouverte qui reçoit les arrivées du central en direct, bandeau et son à l'arrivée, compteur dans l'onglet du navigateur, notification du navigateur si l'onglet est en arrière-plan.
- Limites connues des navigateurs (à vérifier à l'essai) : le son ne part qu'après un premier clic sur la page (règle des navigateurs) ; rien n'arrive si la page est fermée ou l'ordinateur éteint, d'où le courriel en secours ; la notification du navigateur demande l'accord du pharmacien.

## 4 quater. Présence dans l'application patient (demande du titulaire, 2026-12-09)

L'officine légère peut **figurer dans l'application patient**.
- Ce qui s'affiche : fiche (nom, adresse, téléphone, horaires), localisation, garde du jour. Sources : saisie au central (section 6) et accord de publication du titulaire, comme pour l'officine équipée.
- Ce qui ne s'affiche pas : la disponibilité d'un produit (pas de stock dans le logiciel).
- Règle à lever : l'écart des officines « silencieuses » (15 jours sans synchronisation) ne doit pas s'appliquer à l'officine légère ; à remplacer par un critère d'activité du portail (proposition : dernière connexion du titulaire, seuil à décider).
- Si l'officine reçoit les ordonnances des patients, voir la section 5.

## 4 quinquies. Services réglables depuis le central (décision du titulaire, 2026-12-09)

**Toutes** les fonctionnalités de la version légère sont réglables depuis le central : l'éditeur active ou désactive un service à distance.
- Proposition (à valider) : un interrupteur par service à **deux niveaux**, général (toutes les officines légères) et par officine ; un service n'est ouvert que si les deux le sont.
- Services concernés : réseaux, échanges entre confrères, pharmacies de garde, recherche de produit, fiche et présence dans l'application patient, ordonnances des patients, annonces et campagnes, et tout service ajouté ensuite.
- Chaque changement : motif obligatoire, journal de sécurité, courriel au titulaire de l'officine.
- Service coupé : l'écran l'indique au titulaire (« service suspendu par l'éditeur ») au lieu de disparaître ; les demandes en cours sont closes proprement (à préciser par service).
- L'accord de publication du titulaire reste exigé en plus pour la présence dans l'application patient.

## 5. Ordonnances : trois voies

**Décision du 2026-12-09** : l'officine légère reçoit les ordonnances des patients, avec alerte à l'écran et son (section 4 ter). Reste à choisir comment elle lit la photo, chiffrée sur le téléphone avec une clé qui aujourd'hui ne quitte pas le serveur de l'officine.

| Voie | Principe | Avantage | Inconvénient |
| --- | --- | --- | --- |
| A. Petit programme installé chez le pharmacien | Il garde la clé, reçoit et affiche l'ordonnance, sonne à l'arrivée | Le principe de sécurité est conservé | Un programme à installer et à maintenir à côté d'un autre logiciel |
| B. Déchiffrement au central | Le portail affiche l'ordonnance | Rien à installer | Contraire à l'engagement actuel (« le central ne peut pas la lire »), plus lourd devant le juriste |
| C. Clé gardée dans le navigateur du pharmacien (**écartée le 2026-12-10** : baisse de sécurité, § 11.4 B5) | La clé est créée dans le navigateur, sans pouvoir en sortir ; le central ne relaie que la photo chiffrée ; le portail la déchiffre à l'écran | Engagement conservé (le central ne peut pas lire), rien à installer | Non essayée ; clé perdue si les données du navigateur sont effacées ou si l'on change d'ordinateur (il faut alors une nouvelle clé, les ordonnances en cours sont perdues) ; un seul ordinateur par clé, sauf ajout prévu |

Dans les trois voies, chez l'officine légère : jugement à la main, pas de contrôle des psychotropes par le catalogue, pas de mise de côté du stock ni de retrait en caisse (son stock est dans son autre logiciel).

**Décision du titulaire (2026-12-10)** : la voie C est écartée parce qu'elle baisse le niveau de sécurité. La voie B l'est aussi pour la même raison (§ 11.4 B5 bis). Reste la **voie A** (petit programme installé) : c'est lui, et non le portail, qui affiche l'ordonnance et sonne à son arrivée ; le portail garde l'alerte des échanges. Le niveau de sécurité du programme installé (où et comment la clé est protégée sur un ordinateur de comptoir, comparé au serveur de l'officine) sera établi par l'audit avant code de l'étape 5 ; toute baisse trouvée sera signalée avant le code. Préalables inchangés : Qarib reste coupé tant que les avis juridiques (loi 18-07, ANPDP, CNOP) manquent.

## 6. Prérequis techniques

- Type d'officine « légère » au central : inscription, pièce justificative, validation par l'éditeur.
- Saisie au central de la localisation, des horaires, de la fiche et de l'accord de publication, pour ce type d'officine seulement.
- Droit « reseaux » accordé par l'éditeur à la validation de l'inscription, retirable au central (section 4 bis) ; exemption de la règle des 15 jours.
- Écran de recherche de produit sur le portail, en consultation.
- Nouvelle version de la charte des réseaux (le texte dit « signée dans le logiciel »).
- Passage au logiciel complet en gardant le même compte, les mêmes réseaux et la même fiche : **faisabilité non étudiée**.
- Module de campagnes : annonces, ciblage, mesure.

## 7. Prérequis hors du code

| Point | État |
| --- | --- |
| Avis du juriste (loi 18-07), déclaration ANPDP, avis CNOP pour les ordonnances | Non obtenus selon la documentation |
| Règles de publicité auprès des pharmaciens et pour des produits de santé | INCONNU — à confirmer avec le juriste |
| Pièce prouvant l'identité d'une officine non cliente (agrément, registre) | À définir |
| Hébergement du central en production | INCONNU |
| Version légère gratuite ou payante | Décision du titulaire |
| Devenir du pack G, qui vend aujourd'hui les réseaux aux clients | **Décidé le 2026-12-11** (offre-et-options.md, Décisions) : une équipée n'a jamais moins qu'une légère ; réseaux, gardes, fiche Qarib, ordonnances Qarib et échanges par le réseau dans l'offre de base ; G = recherche de disponibilité dans les réseaux (oui/non, jamais le stock d'un confrère), accès à distance, plusieurs officines, sauvegarde hors site ; rien de codé ; **codé le 2026-12-11** (scripts 228 et central 120, offre-et-options.md, « Mise en œuvre ») |

## 8. Services envisagés

Existants, à ouvrir : réseaux d'entraide, recherche d'un produit en rupture (consultation), pharmacies de garde, fiche publique, ordonnances des patients (section 5), catalogue du matériel et demande de devis (`service-materiel-etude.md`, lot 5).

À créer pour enrichir l'offre :
- alertes de rappel de lot et de retrait de produit, diffusées par l'éditeur ;
- nomenclature nationale consultable (prix, remboursement, équivalents de même DCI) ;
- signalement des ruptures par wilaya ;
- annonces entre confrères (produits proches de la péremption, matériel d'occasion) ;
- messagerie entre officines d'un même réseau ;
- actualités professionnelles ;
- essai du logiciel complet : démonstration en ligne, demande de rendez-vous ;
- estimation gratuite de la reprise de leurs données.

Campagnes : encarts de l'éditeur (logiciel, migration, matériel), ciblage par wilaya, par service utilisé et par ancienneté, mesure (inscrits, comptes actifs, clics, demandes de démonstration, officines passées au logiciel complet) ; annonceurs tiers plus tard, chaque annonce validée par l'éditeur.

## 8 bis. Fonctionnalités proposées pour amener au logiciel complet (proposition, 2026-12-09, à valider)

Chacune est réglable depuis le central (section 4 quinquies). Aucun nom de logiciel tiers n'y figure.

**Montrer ce que le logiciel complet ferait de plus**
1. **« Ce que vous avez manqué » (tableau de bord)** : nombre de recherches de produits par des confrères de sa wilaya auxquelles l'officine n'a pas pu apparaître, faute de stock dans le logiciel ; chiffres groupés seulement, jamais le nom du confrère ni le produit d'un confrère.
2. **Statistiques de la fiche** : nombre de vues dans l'application patient, d'itinéraires demandés, d'appels lancés depuis la fiche.
3. **Mention « automatique avec le logiciel complet »** à chaque saisie manuelle (échange, ordonnance, garde), avec le temps gagné estimé.
4. **Bilan des échanges** : historique et solde par confrère gardés au central et **repris tels quels** au passage au logiciel complet.

**Rendre le portail utile au quotidien**
5. **Rappel de garde** par courriel la veille et le matin de sa garde.
6. **Alertes de rappel de lot et de retrait de produit** diffusées par l'éditeur (déjà en section 8).
7. **Nomenclature nationale consultable** et **ruptures signalées par wilaya** (déjà en section 8).
8. **Lettre mensuelle** par courriel : activité du mois (échanges, ordonnances, vues), nouveautés du logiciel.

**Lever les freins au passage**
9. **Estimation gratuite de la reprise des données** de son logiciel actuel (déjà en section 8), puis rapport de reprise.
10. **Essai du logiciel complet** : démonstration en ligne, puis essai sur place d'une durée à décider.
11. **Même compte au passage** : réseaux, fiche, échanges, avis et statistiques gardés ; aucune ressaisie.
12. **Offre de passage** : prix de lancement ou mois offerts (décision du titulaire), reprise des données comprise.
13. **Parrainage** : avantage pour l'officine légère ou cliente qui amène un confrère au logiciel complet.

**Limites douces de la version légère (réglables par l'éditeur)**
14. Nombre de demandes d'échange **envoyées** par mois plafonné (réception jamais limitée) ; plafond réglable, message qui rappelle que le logiciel complet n'en a pas.
15. Dans l'application patient, la mention « disponible » ne s'affiche que chez les officines équipées (constat technique : il faut un stock synchronisé), ce qui rend la différence visible.

Points ouverts : règles de publicité (juriste) pour 8, 12 et 13 ; nature de l'avantage de parrainage (titulaire) ; seuils de 14 (titulaire).

## 9. Parcours vers le logiciel complet

**Décision du titulaire (2026-12-10)** : au passage à la version équipée, l'officine **garde** ses réseaux et ses adhésions aux réseaux, l'historique et les soldes de ses échanges, sa fiche publique et ses avis. Conséquence : le passage n'est pas « nouvelle officine + résiliation » (ce qui perd tout), mais une **mise à niveau de la même officine au central** (aujourd'hui interdite : type figé par le script 110). Étude et code sur « go ».

1. Inscription gratuite, validée par l'éditeur.
2. Usage des services, avec la mention « automatique avec le logiciel complet » là où la saisie est manuelle.
3. Relance après quelques semaines : démonstration, puis offre de migration.
4. Passage au logiciel complet avec le même compte.

Argument de vente tiré de la limite technique : sans le logiciel, l'officine n'apparaît pas dans les recherches des confrères et répond à la main.

## 9 bis. Mise à niveau d'une officine légère vers la version équipée (étude du 2026-12-10, « go étude mise à niveau »)

**Exigence (décision du titulaire, 2026-12-10)** : garder réseaux et adhésions, historique et soldes des échanges, fiche publique, avis.

### 9 bis.1 Constats (lus dans le code le 2026-12-10)

| Point | Constat | Conséquence |
|---|---|---|
| Type d'officine | `officine.type` figé par le déclencheur `trg_officine_type_fige` (script 110) | Lever ce verrou pour la seule mise à niveau (fonction dédiée, jamais un UPDATE libre) |
| Garde-fous du poste | Code d'activation, certificat et code de rattachement refusés pour une officine légère (`cloud_legere_garde_poste`) | Autoriser un code d'activation de **mise à niveau** seulement, émis par l'éditeur |
| Données rattachées | 65 clés étrangères vers `officine(id)` (réseaux, adhésions, plaintes, votes, gardes, demandes entre officines, vitrine, patient, matériel, demandes d'adhésion…) | Mise à niveau **sur place** (même identifiant) : tout reste attaché, sans copie |
| Identifiant à l'activation | `cloud_activer` **renomme** l'officine du central avec l'identifiant tiré par la base de l'officine (script officine 128) quand ils diffèrent ; 58 des 65 clés étrangères n'ont pas `ON UPDATE CASCADE` | Renommer une officine légère qui a des données échouerait : le poste installé doit **reprendre l'identifiant du central**. Constaté (script officine 128) : l'identifiant local (`sync_parametre.officine_id`) est un uuid tiré une fois s'il manque, puis **jamais modifié** (déclencheur) ; chaque ligne reçoit cet identifiant par défaut. Il faut donc le **poser avant toute donnée**, à l'installation (avant la reprise de l'ancien logiciel) |
| Échanges | Équipée : registre des échanges **dans la base de l'officine** (script officine 222) ; demandes entre officines au central (`demande_officine`, script 109). Légère : service « échanges » à venir, rien de codé | Au passage, reprendre l'historique et les soldes tenus au central dans le registre local (import une fois) ; à prévoir quand les échanges légers seront codés |
| Fiche publique | Équipée : publiée par le poste (miroirs `vitrine_publication`, `vitrine_horaire`, `vitrine_exception`) ; légère : présence dans l'application patient à venir, rien de codé | Pré-remplir la première publication du poste avec la fiche légère, pour éviter un trou dans l'application patient |
| Réseaux et adhésions | Tables `reseau_*` rattachées à l'officine ; aucune fonction réseau ne distingue encore la version légère (service à venir) | Gardés d'office par la mise à niveau sur place ; charte déjà signée gardée |
| Avis | **Aucune table d'avis** au central ni au service patient (constat du 2026-12-10) | Rien à reprendre aujourd'hui ; règle à poser : tout avis futur rattaché à `officine(id)` |
| Compte du titulaire | Droit « consulter » seul ; un seul compte par officine légère (`cloud_legere_garde_compte`) | Compte gardé ; les autres droits viennent ensuite du poste (code de rattachement), comme pour toute officine équipée |
| Règles propres à la version légère | `cloud_legere_service_ouvert` n'est vrai que pour `type = 'legere'` ; interrupteurs, panneau de passage, demandes de démonstration | Après la mise à niveau : interrupteurs sans effet (gardés pour l'historique), panneau masqué, demande de démonstration ouverte close « traitée » |

### 9 bis.2 Parcours proposé

1. **Éditeur, écran de l'officine légère, « Préparer le passage au logiciel complet »** : motif, code « legere ». L'officine passe en état
   « mise à niveau en cours » (reste légère, services légers inchangés) ; un **code d'activation de mise à niveau** (24 h, serveur
   principal) est émis pour CETTE officine, comme « Nouveau code d'activation ».
2. **Installation chez le pharmacien** : PC serveur, base, reprise des données de l'ancien logiciel (assistant existant) ; la base de
   l'officine prend l'identifiant de l'officine du central.
3. **Activation par le poste avec ce code** : dans la MÊME transaction, `cloud_activer` émet le certificat ET fait passer le type de
   `legere` à `equipee` (seul chemin permis), ferme les interrupteurs légers, clôt la demande de démonstration, note au journal de sécurité.
   Sans activation, rien ne change (code expiré : l'éditeur en émet un autre ou annule la préparation).
4. **Après** : le titulaire rattache son compte au poste (code de rattachement) pour ses autres droits ; le poste publie la fiche
   (pré-remplie) ; l'historique des échanges tenus au central est versé au registre local (quand ces échanges existeront).
5. **Retour arrière** : aucun retour automatique vers la version légère (le poste détient le certificat) ; résiliation classique si besoin.

### 9 bis.3 Sécurité

- **S13** (officine légère qui se fait passer pour équipée) : le type ne change QUE dans `cloud_activer`, avec un code d'activation de
  mise à niveau émis par l'éditeur (code de confirmation, motif) pour cette officine précise ; aucune autre fonction ne peut changer le type.
- Le code ne sert qu'une fois, 24 h, empreinte seule en base (comme aujourd'hui).
- Pas de baisse du niveau actuel : l'officine équipée obtenue est identique à une officine créée par l'éditeur.

### 9 bis.4 Questions au titulaire avant le code

- **M1** : déclenchement par l'éditeur seul (recommandé), ou aussi à la demande du titulaire depuis le panneau de passage ?
- **M2** : pendant « mise à niveau en cours », les services légers restent ouverts (recommandé) ou sont suspendus ?
- **M3** : délai maximal de la préparation (proposé : 30 jours, puis retour automatique à l'état légère active) ?
- **M4** (technique, constaté) : l'identifiant de la base de l'officine se pose une seule fois ; l'installation d'une officine qui passe au logiciel complet doit le poser à l'identifiant du central **avant la reprise des données** (étape à ajouter à l'installation et à `docs/mise-en-production.md`).

### 9 bis.5 Découpage proposé

- **MN1** (central) : script central (état « mise à niveau en cours », code d'activation de mise à niveau, changement de type dans
  `cloud_activer`, garde-fous ajustés) + écran de l'éditeur + tests.
- **MN2** (officine) : installation avec l'identifiant du central (selon M4) ; pré-remplissage de la fiche publique. **Codé le 2026-12-10** (script central 118, paramètre `-OfficineId` de la création de base, refus avant signature, message de refus unique, fiche pré-remplie sans accord).
- **MN3** : reprise de l'historique des échanges du central vers le registre local (quand les échanges légers seront codés).
- **Décisions du 2026-12-10** : M1 éditeur seul ; M2 services légers ouverts ; M3 30 jours (passé ce délai, la préparation est simplement
  ignorée : aucune tâche différée). **MN1 codé** (script central 116) : la parade à S13 est tenue dans `cloud_activer` (même identifiant
  exigé, jamais de renommage d'une officine légère ; préparation de l'éditeur en cours exigée ; changement de type seulement dans cette
  transaction ; certificat et code de rattachement toujours refusés à une officine encore légère). **Audit après code (2026-12-10)** :
  code d'activation d'une officine légère seulement posé par « Préparer » (serveur principal) — l'écran générique « nouveau code » est refusé ;
  ordre des verrous commun (codes, officine, fiche légère) ; refus d'activation journalisé et gardé (appel du service sans transaction
  englobante, constaté) ; aucun rôle n'a de droit direct sur les tables en jeu (constaté sur la base de dev).
- Puis la réponse des questions fréquentes peut redevenir « réseaux, fiche, échanges et soldes sont repris tels quels ».

## 10. Ordre conseillé

| Étape | Contenu |
| --- | --- |
| 1 | Officine légère : inscription, validation, fiche et localisation au central |
| 2 | Gardes et réseaux d'entraide ouverts à ces officines ; notifications des échanges entre confrères (§ 4 ter, = H2) |
| 3 | Recherche de produit en consultation, fiche publique |
| 4 | Campagnes et annonces |
| 5 | Ordonnances (voie de la section 5 à choisir), après les avis juridiques |

Chaque étape passe par l'audit de sécurité **avant** et **après** le code (section 11).

Les interrupteurs du central (section 4 quinquies) se construisent à l'étape 1, pour que chaque service ajouté ensuite soit réglable dès sa mise en service. La présence dans l'application patient (section 4 quater) suit l'étape 3 (fiche publique).

Les étapes 1 à 3 suffisent pour faire connaître le logiciel.

## 11. Sécurité : audit avant et après le code (décision du titulaire, 2026-12-10)

### 11.1 Démarche

- **Avant le code**, pour chaque étape : audit de la conception (menaces, mesures, tests de sécurité attendus), écrit dans le plan de l'étape et validé avec lui. Aucun code tant que les points « bloquant » ne sont pas réglés dans le plan.
- **Après le code**, pour chaque étape : audit du code livré (contrôle d'accès, injections, XSS, CSRF, secrets, journaux, données personnelles, dépendances), écrit dans `docs/taches/<id>/securite.md` ; tests de sécurité exécutés (refus attendus) ; tout point « bloquant » corrigé et réaudité avant la recette.
- Les tests de refus sont des tests SQL et C# gardés dans les suites : ils rejouent à chaque modification.

### 11.2 Audit de la conception (avant code, 2026-12-10)

> Audit de l'étude seule : aucun code n'existe. « Constaté » renvoie au code actuel ; le reste est une analyse à confirmer dans le plan de chaque étape.

**Ce qui change par rapport à l'officine équipée** : aujourd'hui, le poste (certificat) est l'ancre de confiance : il accorde les droits et porte la clé des ordonnances. L'officine légère n'a pas de poste : **la vérification de l'éditeur et le compte du titulaire deviennent les seules ancres**. Toute la sécurité de la version légère repose sur eux.

| N° | Menace | Gravité | Mesure à prévoir |
| --- | --- | --- | --- |
| S1 | Fausse officine inscrite (accès aux réseaux, aux échanges, aux ordonnances des patients) | Bloquant | Validation humaine par l'éditeur : pièce (agrément ou registre, à définir), rappel au numéro officiel de l'officine, adresse de courriel vérifiée ; une officine déjà inscrite (légère ou équipée) ne peut pas être inscrite une 2e fois ; refus et validation journalisés |
| S2 | Vol du compte du titulaire (seul compte, sans poste derrière) | Bloquant | Code par courriel à chaque connexion et aux actions sensibles (mécanisme existant des codes de confirmation, constaté) ; verrouillage après échecs ; session courte et fermeture à l'inactivité ; courriel au titulaire à chaque connexion depuis un nouvel appareil (à créer) |
| S3 | Psychotrope échangé malgré l'exclusion | Bloquant | Exclusion contrôlée **au central** (fonction SQL), jamais seulement à l'écran ; produits choisis dans un référentiel, **jamais en texte libre**. INCONNU : le central a les psychotropes des catalogues synchronisés (tables miroirs, constaté) mais un référentiel national avec ce classement n'a pas été vérifié |
| S4 | Service coupé par l'éditeur mais encore utilisable | Bloquant | Interrupteur contrôlé dans chaque fonction du central (comme le droit « reseaux » aujourd'hui), pas seulement dans les écrans ; test de refus pour chaque service |
| S5 | Interrupteurs manœuvrés par un compte éditeur volé | Important | Code de confirmation (action « éditeur », existante), motif obligatoire, journal de sécurité, courriel au titulaire concerné |
| S6 | Script injecté dans le portail (la voie C, qui y aurait mis la clé des ordonnances, est écartée le 2026-12-10) | Important | Politique stricte des scripts du central conservée (CSP `script-src 'self'`, constatée dans `ServeurEcrans.cs`) ; **aucun script ni contenu tiers**, publicités comprises (images hébergées par le central et validées)  |
| S7 | Clé publique de l'officine remplacée au central, ordonnances lisibles par un tiers | Important | INCONNU : la diffusion de la clé publique Qarib n'a pas été lue dans cette étude ; à étudier dans le plan de l'étape 5 (empreinte de la clé montrée au titulaire et vérifiable) |
| S8 | Données de santé dans les courriels | Important | Courriel sans aucune donnée du patient ni contenu d'ordonnance : « nouvelle demande » ou « nouvelle ordonnance » et lien vers le portail ; pas de nom de produit pour les ordonnances |
| S9 | Fausse fiche dans l'application patient (adresse ou téléphone changés pour détourner les patients) | Important | Changement d'adresse, de localisation ou de téléphone soumis à la validation de l'éditeur ; ancienne valeur gardée au journal |
| S10 | Inonder les confrères de demandes, ou d'inscriptions le central | Important | Plafond de demandes envoyées (section 8 bis, point 14) contrôlé au central ; limites de débit (existantes au central, constatées) étendues aux nouvelles routes |
| S11 | Votes faussés par des officines légères créées en nombre | Important | Validation S1 par officine ; question au titulaire : poids du vote d'une officine légère égal à celui d'une officine équipée ? |
| S12 | Statistiques « ce que vous avez manqué » qui révèlent qui cherche quoi | Moyen | Chiffres groupés seulement, aucun nom de confrère ni de produit, rien sous un seuil minimal (seuil à décider) |
| S13 | Officine légère qui se fait passer pour une officine équipée au passage au logiciel complet | Important | Passage seulement par le code d'activation de l'éditeur (mécanisme existant, constaté) ; jamais de rattachement d'une officine légère à une officine équipée existante sans validation de l'éditeur |
| S14 | Lien de publicité vers un site piégé | Moyen | Chaque annonce validée par l'éditeur ; liens vers une liste de domaines autorisés |
| S15 | Données personnelles nouvelles (titulaires non clients, courriels) | Important | À ajouter à la déclaration ANPDP ; durée de conservation des comptes refusés et inactifs à décider ; rien de personnel dans les journaux techniques |

### 11.3 Questions au titulaire, nées de l'audit

1. Pièce exigée à l'inscription (agrément, registre du commerce, autre) ?
2. Poids du vote d'une officine légère dans les réseaux (S11) ?
3. Seuil minimal des statistiques groupées (S12) ?
4. Durée de conservation des comptes refusés ou inactifs (S15) ?

### 11.4 Fonctionnalités qui baissent le niveau de sécurité actuel (règle du titulaire, 2026-12-10)

**Règle** : toute fonctionnalité qui baisse le niveau de sécurité actuel est signalée au titulaire **avant le code**, avec ce qui baisse et la mesure qui compense. Le code n'est écrit qu'après sa décision.

Pour la version légère, les baisses repérées à ce jour :

| N° | Fonctionnalité | Ce qui baisse par rapport à aujourd'hui | Mesure qui compense | Décision |
| --- | --- | --- | --- | --- |
| B1 | Droit « reseaux » accordé par l'éditeur (§ 4 bis) | Aujourd'hui seul le poste, avec son certificat, accorde un droit ; l'officine légère reçoit le droit sans poste | S1, S5 ; journal de sécurité | Voie A choisie le 2026-12-09 ; **baisse à confirmer en connaissance de cause** |
| B2 | Compte du titulaire sans poste derrière (toute la version légère) | Un compte volé suffit pour agir au nom de l'officine ; aujourd'hui le poste reste la référence | S2 (code à chaque connexion, verrouillage, alerte nouvel appareil) | **ok** (titulaire, 2026-12-10) |
| B3 | Fiche, localisation et horaires saisis au central (§ 4 quater, § 6) | Aujourd'hui aucune route d'écriture de la fiche au central (constaté) ; elle n'arrive que par la synchronisation | S9 (validation par l'éditeur des changements sensibles) | **ok** (titulaire, 2026-12-10) |
| B4 | Fin de la règle des 15 jours pour l'officine légère (§ 4 quater) | Une officine inactive peut rester visible des patients et des confrères | Critère d'activité du portail (seuil à décider) | À confirmer |
| B5 | Ordonnances, voie C : clé dans le navigateur (§ 5) | Aujourd'hui la clé est dans un fichier protégé du serveur de l'officine ; dans un navigateur, elle est exposée à un script injecté et à un ordinateur partagé | — | **Écartée** (titulaire, 2026-12-10) |
| B5 bis | Ordonnances, voie B : déchiffrement au central (§ 5) | Rompt l'engagement « le central ne peut pas lire l'ordonnance » | Aucune mesure ne compense entièrement | **Écartée** (même règle que B5, 2026-12-10) |
| B6 | Courriels de notification (§ 4 ter) | Nouveau canal hors du logiciel, non chiffré de bout en bout | S8 (aucune donnée du patient ni contenu d'ordonnance) | **ok** (titulaire, 2026-12-10) |
| B7 | Annonces et campagnes (§ 8, § 8 bis) | Contenu venu de tiers affiché dans le central | S6, S14 (rien de tiers exécuté, validation de chaque annonce) | À confirmer |
| B8 | Lien sécurisé de première demande, version légère ou complète (plan de l'étape 1, § 3.6) | Première page du central qui accepte une saisie sans compte | Lien envoyé par l'éditeur, usage unique, expiration, code au courriel, limites de débit ; route ajoutée au service patient (`Pharma.Patient`, machine exposée), relevée par le central comme les ordonnances (rien n'est poussé vers le central), demande en attente jusqu'à la validation de l'éditeur | **Ok** (2026-12-10, choix (b)) |
| B9 | Pièce justificative gardée au central, chiffrée (plan de l'étape 1, § 3.5) | Réception de fichiers venus de l'extérieur, garde d'un document professionnel | Type vérifié par le contenu, taille plafonnée, photos JPEG ou PNG seulement (pas de PDF), image redessinée à l'arrivée (métadonnées et GPS retirés), 5 Mo au plus, chiffrement à clé publique dès l'arrivée, lecture par l'éditeur seul avec code et journalisée, suppression au choix de l'éditeur (code et motif) ; durée ANPDP à confirmer avec le juriste | **Ok** (2026-12-10) |

Toute nouvelle baisse trouvée dans le plan ou pendant le code d'une étape s'ajoute à ce tableau et arrête l'étape jusqu'à la décision du titulaire.
