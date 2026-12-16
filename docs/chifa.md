# Chifa et cadre réglementaire

## Position

Nous ne remplaçons pas Chifa_Officine. La CNAS fournit ce logiciel aux pharmacies conventionnées ; nous n’avons pas trouvé de procédure publique d’agrément permettant à un éditeur privé de le remplacer.

## Coexistence

- Le pharmacien sert l’assuré dans Chifa_Officine.
- Notre logiciel lit **uniquement les fichiers exportés** (factures signées) pour déstocker par lot, suivre les bordereaux et traiter les rejets.
- Aucun accès à la base interne de la CNAS.

Le connecteur est `ChifaFichiersConnecteur` (dossier configuré dans `appsettings.json`, clé `Chifa:DossierExport`). **Le format des fichiers n’est pas encore connu** : il faut un exemple anonymisé fourni par la pharmacie pilote, ou les spécifications de la CNAS. Le connecteur reste isolé derrière `IChifaConnecteur` pour évoluer sans toucher au reste.

## Volet Chifa et son QR code (constats du 11/11/2026)

Relevé sur de vrais volets (dossier `docs/EXEMPLE/aid`) : n° d'assuré (12 chiffres et suffixe « /NN »), n° de bordereau, n° de facture, organisme, une ligne par produit (quantité, montant), nombre de vignettes, montant de l'ordonnance, montant officine, vignettes collées et un QR code. Les montants sont **au centime** ; la part officine vaut 80 %, 100 % ou un taux ramené au tarif de référence.

Le QR d'un volet a été lu : `06930126;11/11/2026;690755003842;80;24;2;09/11/2026;07607,3,156.48;` = n° de facture ; date ; n° d'assuré ; suffixe « /80 » ; deux champs de sens inconnu ; une seconde date ; puis « code produit, quantité, prix unitaire ». Le n° de bordereau et le montant officine n'y figurent pas.

**Usage dans le logiciel (script 060)** : scanné à la caisse, ce QR reprend la vente en tiers payant CNAS (assuré retrouvé, produits ajoutés avec leurs quantités, écarts de prix signalés ; depuis le script 086, écart sous le seuil aligné d'office sur le prix Chifa, au-delà choix d'un employé qui peut modifier les prix ou le plus élevé d'office, part de l'organisme toujours calculée sur le prix Chifa : voir `docs/regles-metier.md`) ; un code produit Chifa inconnu est associé une fois à un produit du catalogue, puis reconnu ; le volet (n° de facture, date, QR brut) est gardé sur la vente et ne peut être repris qu'une fois. **Format à confirmer avec l'éditeur de Chifa** : voir `docs/a-faire.md`.

**Organisme du volet (règle du titulaire, 15/11/2026)** : CNAS et CASNOS utilisent la même carte Chifa et CHIFA-Officine ; hypothèse retenue : même format de QR, qui ne contient pas l'organisme. Au scan, l'organisme proposé est celui de la fiche du patient retrouvé s'il s'agit de CNAS ou CASNOS, sinon CNAS (patient nouveau, sans organisme ou autre organisme). Le vendeur le change en un clic (CNAS / CASNOS) dans le bandeau du volet avant d'encaisser ; il est enregistré sur la vente. Le serveur refuse tout autre organisme pour une vente reprise d'un volet. Écart de prix Chifa et part de l'organisme : règles identiques pour les deux. Le QR complet reste enregistré sur la vente pour analyse ultérieure.

## Champs du QR à identifier (à vérifier)

Rien ci-dessous n'est confirmé.

- **Champ « 24 » (5e champ)** : piste, le code du centre payeur ou de l'agence CNAS. Les logiciels d'officine demandent le centre payeur (CNAS ou CASNOS) avant de facturer (manuel CTI Pharm : https://ctib.dz/adm/gfichiers/upload/files/MesDoc/Manuel_cti_pharm.pdf) ; chaque agence a son centre payeur qui reçoit les bordereaux (CNAS Batna : https://sorpbatna.wordpress.com/wp-content/uploads/2017/11/batna_chifa.pdf). Mais le centre payeur fait 5 chiffres dans les déclarations employeurs, ce qui ne correspond pas à « 24 ».
- **Champ « 2 » (6e champ)** : pistes, le code de la caisse (CNAS / CASNOS), un type de prestation ou une version de format.
- **Seconde date (7e champ, ex. 09/11/2026)** : hypothèse retenue le 15/11/2026, **date de l'ordonnance** (antérieure à la date de la facture) ; reprise d'office comme date de l'ordonnance de la vente. **À confirmer.**
  *Hypothèse fragilisée (modèle Pharma, 2026-11-15, D-1)* : cette date pourrait aussi être la **date des soins**. Elle n'est **pas** rangée d'office en date des soins (`vente.chifa_date_soins`, script 100) : la date des soins se saisit au volet (Finances › Chifa › « Infos Chifa ») ou au rattachement ; au rattachement, la 2e date du QR est seulement proposée (« Reprendre la 2e date du QR »), marquée « à vérifier sur le volet ». À confirmer sur un volet réel avant toute reprise automatique.
- **Prix unitaire d'une ligne et SHP** : le QR ne donne qu'un prix par boîte (aucun champ SHP séparé) ; 3 × 156,48 = 469,44 = « Montant Ord » du volet. Sources non officielles : le PPA s'entend SHP inclus, SHP de 2,50 DA (classe I), 1,50 DA (classe II), 0 hors liste. Décision du titulaire (15/11/2026) : on garde la comparaison avec notre prix SHP compris ; l'écart possible (≤ 2,50 DA par boîte) reste sous le seuil d'écart Chifa (5 DA) et est aligné d'office, donc sans effet. ~~**À confirmer** sur une vignette réelle (PPA + SHP = prix du volet ?) ou auprès de la CNAS.~~ **Tranché par le titulaire (2026-12-01) : « SHP hors tarif de référence ».** Le SHP s'ajoute au tarif de référence : pour une ligne de catalogue, c'est le prix hors SHP qui se compare au tarif de référence (note « écart au tarif de référence », possibilité de la majoration 10 %, contrôle avant signature) ; un produit de liste I vendu à son tarif plus 2,50 DA de SHP n'a pas d'écart. Pour une ligne reprise d'un volet, le prix complet, SHP compris, se compare au prix Chifa du volet (note « écart au prix Chifa ») ; la comparaison du prix Chifa avec notre prix SHP compris (règle des écarts, 15/11/2026) est inchangée. Voir `docs/regles-metier.md` (« SHP hors tarif de référence »).
- **SHP et PPA des factures de grossiste (2026-11-15)** : le PPA des factures de grossiste n'inclut pas la SHP ; reste à vérifier si le prix du volet Chifa l'inclut (comparer un même médicament sur un volet et une facture).
- **Suffixe du n° d'assuré (« /00 », « /80 »…)** : sens non confirmé (assuré / ayant droit, ou clé de contrôle). Ne rien en déduire ; comparer les cartes Chifa d'un assuré et d'un membre de sa famille. Depuis le 15/11/2026 (script 102, modèle Pharma qui affiche un « Rang » de 2 chiffres), le suffixe est affiché « rang NN » à côté du n° d'assuré (fonction `rang_assure`) : **sens du suffixe = rang de l'ayant droit, à confirmer sur cartes réelles** ; rien d'autre n'en est déduit.
- **Hypothèse « même QR pour CNAS et CASNOS »** : également à vérifier.
- **Méthode de vérification** : comparer un volet CASNOS, deux volets CNAS d'agences différentes et deux volets du même assuré ; regarder le centre payeur affiché par CHIFA-Officine ou par l’ancien logiciel ; demander le format à la CNAS.
- **Suite** : quand l'organisme sera identifiable dans le QR, le choix de l'organisme pourra devenir automatique.

## Vente en instance d'ordonnance et tiers payant (script 229, décision Q2 du 2026-12-09)

Réglage (Administration › Caisse › Instances d'ordonnance, droit des réglages) « Tiers payant des boîtes prises avant la date de l'ordonnance »,
**désactivé par défaut** : une boîte prise en instance avant la date de prescription est alors payée par le patient (part libre) à la
reprise ; prise le jour de la prescription ou après, elle peut être couverte. Réglage activé : couverte selon l'ordonnance. Imposé par le
serveur à la reprise (lot 3b, 2026-12-11). Boîte d'une autre marque ou d'un générique : couverte seulement par décision d'un ayant droit
(Q4, journalisée), sinon payée par le patient. **Décision du titulaire du 2026-12-11** : une vente Chifa avec des boîtes payées par le
patient reste **une seule vente** ; ces lignes n'ont aucune part de l'organisme (`montant_organisme` = 0), elles sont donc **exclues du
bordereau** (`v_vente_part_organisme`) et jamais reprises du volet.

## Reste d'ordonnance délivré à une visite suivante (scripts 231 et 232)

Une 2e délivrance en tiers payant sur la même ordonnance n'est documentée nulle part (aucune source Chifa trouvée). **Décision du
titulaire du 2026-12-11** : réglage « Tiers payant sur un reste d'ordonnance » (Administration › Caisse › Instances d'ordonnance,
titulaire, journal `instance_reglages`), **désactivé par défaut** : « À activer seulement si votre caisse accepte une 2e délivrance en
tiers payant sur la même ordonnance. »

- **Désactivé** : dans une vente en tiers payant, le serveur impose que les boîtes du reste soient payées par le patient (ligne hors
  tiers payant, aucune part de l'organisme, exclue du bordereau), avec ou sans volet.
- **Activé** : les contrôles Chifa habituels s'appliquent (volet, droits, taux) et la part de l'organisme est calculée normalement.

## Délivrance sur une ancienne ordonnance : jamais en tiers payant (script 233)

**Décision du titulaire du 2026-12-09 (A4)** : une délivrance sur une ancienne ordonnance du patient est **toujours une vente
libre**, sans part de l'organisme, donc jamais sur un bordereau. Le serveur refuse le tiers payant, le volet Chifa et la vente
« facturée par Chifa » quand la vente porte une ancienne ordonnance (aperçu et encaissement).

## Bordereaux, rejets et paiements (2026-11-15, script 110)

Décisions du titulaire (« go bordereaux complet ») ; écran **Finances › Bordereaux Chifa** (droit `chifa.bordereaux`, titulaire et assistant par défaut) :

- **Le n° de bordereau est attribué par CHIFA-Officine** : saisi tel quel dans notre logiciel (jamais numéroté par lui), unique par organisme. Le QR du volet ne contient pas ce n° (voir plus haut).
- **Un bordereau par organisme (CNAS, CASNOS) et par centre payeur** ; MDN : même mécanisme, canal `mdn`, centre facultatif. Il contient plusieurs factures Chifa, **une par ordonnance, donc par vente** ; une vente n'est que sur un seul bordereau.
- **Ventes « à déposer »** : ventes Chifa rattachées à leur volet (n° de facture Chifa) ou ventes MDN, sur aucun bordereau ; signalées en retard au-delà de 7 jours (réglable, Administration › Caisse). On les rattache cochées, « toutes », ou en scannant / saisissant le n° de facture Chifa.
- **Montant attendu** = somme des parts organisme retenues (après régularisation du volet, majoration comprise) ; **montant déclaré** = total de CHIFA-Officine, saisi ; l'écart s'affiche en rouge.
- **Statuts** : en préparation → déposé (ventes figées, plus d'annulation ni de retour d'une boîte remboursée : « Vente déposée à la CNAS : retour impossible dans le logiciel tant que la procédure de la CNAS n’est pas connue », 2026-11-21) → payé en partie / payé → soldé.
- **Rejets** : facture rejetée (motif réglable, montant ≤ part organisme), puis redéposer (vente de nouveau « à déposer »), passer en perte, ou réclamer au patient (sa dette).
- **Paiement** : la CNAS / CASNOS paie **par bordereau**, en entier ou en partie (factures rejetées retenues), environ un mois après le dépôt (information du titulaire). Trésorerie › « Versement d'un organisme » impute un virement à un ou plusieurs bordereaux ; l'écart reste à justifier ; un bordereau dont rien ne reste à recevoir (hors rejets) passe à « soldé ». Alerte au-delà de 45 jours après le dépôt (réglable).
- **Non fait** : import d'un export de bordereaux ou de factures de CHIFA-Officine (format inconnu, voir « Coexistence »).

Règles détaillées : `docs/regles-metier.md` (section « Bordereaux »).

## Retour d'un médicament remboursé (2026-11-21, option A, script 155)

- **Avant tout dépôt** (vente sur aucun bordereau, ou retirée d'un bordereau en préparation) : le retour partiel est permis ; la part de l'organisme des boîtes rendues est retirée de la créance (attendu du bordereau à venir diminué) ; la facture Chifa **signée** doit être corrigée dans CHIFA-Officine : liste **Finances › Chifa › « Retours à corriger dans CHIFA-Officine »**, puis « Corrigé dans CHIFA-Officine ».
- **Après dépôt** : refusé dans le logiciel tant que la procédure de la CNAS n'est pas connue (une boîte non remboursée se rend toujours).
- **Volet rapproché après un retour** (script 157) : la comparaison porte sur les boîtes servies nettes des retours ; une régularisation ne porte que sur les boîtes gardées, la part déjà rendue n'est jamais déduite deux fois de la créance (voir regles-metier.md, « Rapprochement d'un volet après un retour »).
- **Retour après une régularisation du volet** : écart « à la charge du patient » : sa part des boîtes rendues lui est rendue (script 158) ; écart « rendu au patient » (l'organisme a couvert plus) : sa part des boîtes rendues, déjà rendue, est retenue sur le remboursement, le reste non couvert devient une dette du patient après l'alerte au vendeur (script 159). La part organisme retirée suit la part Chifa dans les deux cas (voir regles-metier.md, « Retour et dettes du patient » et « Retour d'une vente régularisée « rendu au patient » »).
- **Ticket** : sur le ticket de la vente réimprimé (imprimé et PDF), la ligne du retour porte « Part organisme retirée : X DA » et, tant que le retour n'est pas marqué corrigé, « facture à corriger dans CHIFA-Officine ».
- **Questions à poser à la CNAS** (lettre du titulaire, avec celles du format du QR) :
  1. Comment corriger dans CHIFA-Officine une facture **signée par l'assuré, pas encore déposée**, quand le patient rend une partie des médicaments (annulation et nouvelle facture ? avenant ? nouvelle signature de la carte ?) ;
  2. Même question pour une facture **déjà déposée** (bordereau transmis) : correction possible, ou seulement après paiement ;
  3. **Procédure d'indu** : la pharmacie doit-elle signaler et rembourser d'elle-même la part d'une boîte rendue après paiement, ou la CNAS la retient-elle sur un paiement suivant ;
  4. **Retour d'un médicament remboursé** par l'assuré : la pharmacie a-t-elle le droit de le reprendre et de le remettre en stock (médicament remboursé, vignette décollée) ;
  5. **Avoir sur un bordereau** : CHIFA-Officine sait-il produire un avoir (ou une facture négative) sur un bordereau suivant, et sous quelle forme.
- **Vente MDN** : même mécanisme côté logiciel (créance diminuée avant dépôt, refus après) ; procédure de correction auprès du MDN non connue.

## Majoration, FAE et nomenclature CNAS (2026-12-01, scripts 203 et 204)

Étude du 2026-12-01 sur une base du logiciel officiel de la CNAS (lecture seule, agrégats et exemples fabriqués seulement). Règles codées
(détail : `regles-metier.md`, « Majoration Chifa calculée », « FAE par facture Chifa », « Indicateurs de majoration ») :

- **Dû par la caisse = part organisme + majoration + FAE** (constaté sur toutes les factures étudiées). Le patient ne paie ni l'une ni l'autre.
- **FAE** : 5 DA par facture sur toutes les factures étudiées (CNAS et CASNOS), réglable. **Sens du sigle : À VÉRIFIER** ; **MDN : À VÉRIFIER** (non appliqué).
- **Majoration 20 % produit local** : 20 % de la part organisme des seules lignes de produits locaux, arrondie ligne par ligne (99,4 % des factures à 20 % expliquées).
- **Majoration 10 %** : 10 % de la part organisme de toute la facture hors bandelettes de glycémie (03672, 03719), arrondie sur le total au centime pair (29 cas à mi-centime sur 29) ; jamais quand une ligne est au-dessus du tarif de référence. **Le reste du critère n'est pas connu** (âge, maladie chronique, convention ?) : **À VÉRIFIER auprès de la CNAS** ; le vendeur choisit.
- **Une seule majoration par facture**, la plus élevée retenue quand le vendeur demande la 10 %. L'étude montre 805 factures où la 20 % a été gardée alors que la 10 % était possible et plus élevée : **règle exacte du plafond À VÉRIFIER** (texte de la convention).
- **Non-cumul avec le montant de substitution** : non observable (aucune colonne dans les données) : **À VÉRIFIER, non codé**.
- **Produit local** : aucune colonne CNAS ne le dit ; déduit des factures pour 1 420 produits ; le pays « Algérie » de la nomenclature nationale ne suffit pas (137 produits fabriqués en Algérie jamais majorés) : indicateurs propres sur la nomenclature CNAS, à valider par le titulaire (2 576 codes à valider : 142 douteux d'après les factures et 2 434 fabriqués en Algérie absents des factures, script 205). Majoration et FAE : facture Chifa signée seulement, jamais le canal « logiciel » (décision du titulaire du 2026-12-01).
- **Code produit du QR = n° CNAS** (vérifié sur le volet ci-dessus : 07607 = VIT D3 SALEM, 156,48 DA) : un volet reconnaît le produit par la nomenclature CNAS quand la correspondance est sûre ; l'association manuelle reste prioritaire.
- **Reprise de l'historique** de ce logiciel (factures, lignes, bordereaux) : pas encore faite (lot à venir).

## Petits ajouts Chifa à la caisse (2026-12-01, lot A, sans script)

- **Vignettes à coller** : à la caisse, une vente CNAS ou CASNOS affiche en grand, dans la colonne de paiement, le nombre de boîtes des lignes que l'organisme rembourse (part organisme > 0 ; ni prestation, ni produit non pris en charge) ; le ticket (imprimé et PDF) porte « Vignettes à coller : N ». Avec un volet scanné, le nombre attendu par le volet reste affiché à côté de son bandeau (script 060). **À VÉRIFIER** : une boîte = une vignette (règle retenue) ; vignettes à la MDN et aux autres organismes (non affichées).
- **« Saisie dans Chifa par »** : choisi à la caisse quand la facture existe déjà dans Chifa (volet scanné ou n° saisi ; par défaut le vendeur), enregistré à l'encaissement (`vente.chifa_saisi_par`, script 100) ; sans n°, choisi au rattachement du volet ; toujours modifiable dans Finances › Chifa ; un autre employé que le vendeur est inscrit au journal (`vente_chifa_saisie_par`).
- **Pastilles du patient** : « +75 ans » (rouge, calculée depuis la date de naissance de la fiche, 75 ans révolus) et « MC » (case « Malade chronique » de la fiche, existante) à côté du patient de la vente et dans sa fiche. **À VÉRIFIER** : seuil CNAS « 75 ans et plus » (retenu) ou « plus de 75 ans ». Le taux de prise en charge (80 % / 100 %) est déjà visible dans la colonne de paiement ; aucun taux n'est enregistré par patient.

## Passerelle vers CHIFA-Officine : liste CHIFA de la vente (2026-12-01, lot P1, sans script)

Étude `docs/taches/2026-12-01-etude-chifa/passerelle.md` (hors dépôt) : écrire dans `STOCK.mdb` est écarté ; pas de saisie automatisée (décision du 2026-11-15). Voie retenue pour commencer, **sans risque** : la liste de la vente à recopier.

- **Où** : bloc « Liste CHIFA » à la caisse (vente CNAS ou CASNOS), section « Liste CHIFA » du ticket imprimé et du ticket PDF.
- **Contenu, dans l'ordre** : code CNAS, nom CNAS, quantité, durée. Un produit remboursable sans code CNAS est signalé « code CNAS à associer ». Prestations et produits non remboursables exclus.
- **Durée et posologie (script 261, puis 2026-12-16)** : reprises de l'ordonnance lue quand elle est scannée, sinon du réglage (produit, puis général) ; le vendeur les corrige dans « Durée et posologie ». Psychotrope ou stupéfiant : durée de l'ordonnance, jamais changée. Le nombre de boîtes du traitement (posologie × durée, contenance de la boîte) est servi d'office depuis l'ordonnance quand aucun nombre de boîtes n'y est écrit, sur plusieurs lots si besoin.
- **Vente en tiers payant collée à l'ordonnance (décision du titulaire du 2026-12-16)** : des boîtes en plus du traitement ne sont jamais facturées à l'organisme ni coupées d'office. Le vendeur les ramène au traitement, ou choisit « Vendre les boîtes en plus à part » : elles sont reprises dans une **seconde vente au même patient, sans tiers payant**, ouverte juste après l'encaissement. La liste CHIFA reste donc égale à ce qui est prescrit.
- **À VÉRIFIER sur un poste CHIFA** (prérequis du lot P2, codes-barres) : le champ « Médicament » accepte-t-il le code CNAS à 5 chiffres, et que faut-il taper ensuite (Entrée, Tab, quantité, durée, posologie) ?
- Règles : `docs/regles-metier.md` (« Liste CHIFA de la vente »).

## Démarche officielle à mener

- Créer la société (registre de commerce, NIF).
- Écrire à la CNAS (direction des systèmes d’information) pour obtenir les formats d’échange ou un cadre de partenariat.
- S’appuyer sur des pharmacies pilotes et sur le syndicat des pharmaciens d’officine.

## Autres obligations

- **Data Matrix** : le ministère prépare la sérialisation des boîtes. Le logiciel lit déjà le format GS1. Calendrier d’obligation à suivre ; prévoir des scanners 2D.
- **Psychotropes** : registre numérique non modifiable, délivrance réservée aux rôles autorisés, patient obligatoire.
- **Données de santé** : données conservées dans la pharmacie, accès par rôle, journal d’audit ; respect de la loi 18-07 à intégrer au contrat avec chaque pharmacie.

## Circuit de travail souhaité par le titulaire (2026-11-15)

1. **La caisse d'abord** : le vendeur scanne les boîtes et l'ordonnance dans Tracodex Officine (stock, lots, prix, patient).
2. **Transmission à CHIFA-Officine, si c'est possible** : seule la liste des produits (codes Chifa, quantités) est transmise à CHIFA-Officine, pour éviter la recherche manuelle des produits dans Chifa. **L'assuré est identifié par CHIFA-Officine, qui lit la carte Chifa** (précision du titulaire, 2026-11-15) : notre logiciel ne transmet pas l'identité de l'assuré ; il la récupère ensuite par le QR du volet. **Dépend du format d'échange de CHIFA-Officine, inconnu** : demandé à la CNAS (docs/taches/2026-11-15-recette-complete/demande-cnas.md). Aucune solution par simulation du clavier ou modification de CHIFA-Officine.
3. **Chifa édite la facture** : lecture de la carte, signature, impression du volet (rôle de la CNAS, inchangé).
4. **Le logiciel scanne le volet** : le QR est rapproché de la vente déjà faite à la caisse (produits, quantités, prix Chifa, écarts signalés), au lieu de créer une nouvelle vente. **Réalisé le 2026-11-15** (script 095) : la vente est encaissée avec la case « Facturée par Chifa » sans n° (elle attend son volet) ; au scan du QR, panier vide, les ventes Chifa en attente des 7 derniers jours (même assuré d'abord) sont proposées, comparées ligne à ligne (différences en rouge, assuré compris) ; « Rattacher » enregistre le volet sur la vente sans la modifier ; différences : droit « modifier les prix » et motif obligatoire, liste « Volets avec écart » (Finances › Chifa, avec « Ventes en attente de volet »). Le circuit « Chifa d'abord » reste disponible (aucune candidate, ou « Nouvelle vente depuis le volet »). Règles détaillées : `docs/regles-metier.md` (section « Volet Chifa repris par son QR code »). **Décisions du titulaire du 2026-11-15** (script 097) : une vente « Facturée par Chifa » sans n° de facture exige un motif (liste réglable « Vente Chifa sans n° de facture » : pas de carte Chifa, CHIFA-Officine indisponible, volet à éditer plus tard, autre), visible dans « Ventes en attente de volet » ; aucune expiration : au-delà du délai réglable (Administration › Caisse, 7 jours par défaut) la vente est « en retard » et reste rattachable à la main ; sans vente du même assuré, celles de la même carte (ayants droit) sont proposées d'abord ; un écart de part organisme est régularisé (créance ramenée à la part Chifa ; manque à la charge du patient ou perte pharmacie au choix d'un ayant droit ; trop-payé du patient rendu, dette d'abord), visible dans « Volets avec écart ».
