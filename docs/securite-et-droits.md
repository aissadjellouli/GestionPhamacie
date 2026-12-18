# Sécurité et droits

## Comptes

- Un compte par employé, jamais de compte partagé. Mot de passe haché en bcrypt ; code court (PIN) prévu pour la caisse.
- Connexion : `POST /api/auth/connexion` renvoie un jeton JWT (12 h par défaut).
- Chaque connexion réussie (mot de passe ou code comptoir) est tracée avec le poste (table `connexion_employe`, script 058) : la surveillance signale un employé actif sur deux postes à la fois.
- La clé `Jwt:Cle` de `appsettings.json` est une valeur de développement : la remplacer en production par une clé aléatoire de 64 caractères au moins, propre à chaque pharmacie.

## Droits

- 34 permissions (table `permission`, constantes `Pharma.Domain.Securite.Permissions`, `database/init/officine/03_seed_referentiel.sql`) ; la liste complète, avec les droits de départ de chaque rôle, est dans `docs/regles-metier.md` (Sécurité et droits, Droits par défaut). Ajouts : « stock.donner » (échantillon, gratuité, don ; script 056), « achats.valider_ecart » (écart de réception à l'aveugle ; script 057) et « caisse.remises_auto » (remises automatiques ; scripts 071-072).
- **Droits réglés par personne** (script 071) : 3 des 34 droits ne se règlent plus par rôle mais sur chaque employé, par le titulaire seul (fiche de l'employé, Utilisateurs et droits) : « caisse.remise » (remise maximale en %, 0 = pas de remise), « stock.donner » (peut faire un don) et « caisse.remises_auto » (peut gérer les remises automatiques). Ils sont absents de la matrice des rôles. Remise au-delà du maximum : la fenêtre « Faire autoriser » ne propose que les employés dont le maximum couvre la remise demandée. Le droit « rapports.marges » montre aussi la valeur d'achat et la TVA des pertes et dons, et la marge après pertes et dons.
- Rôles de départ : titulaire (tout, non modifiable), pharmacien assistant, vendeur, stagiaire. Le titulaire ajuste les droits depuis l’administration.
- Chaque point d’accès déclare sa permission : `.ExigerPermission(Permissions.StockConsulter)`. La vérification se fait en base à chaque appel, donc un droit retiré s’applique immédiatement.
- **Aucune route sans connexion** (revue de code du 2026-11-22) : chaque route porte un `Exiger*` (sur elle-même ou sur son groupe), même quand
  le droit est vérifié par le cas d'usage. Seules exceptions : connexion (`/api/auth/connexion`, `/api/auth/connexion-code`,
  `/api/super-admin/connexion`), `/api/healthcheck` et `/api/demo`. Corrigé : groupes `/api/psychotropes`
  (un jeton de mot de passe provisoire passait, un appel sans jeton finissait en erreur 500) et `/api/substitution` (réglage et
  auteur lisibles sans jeton). Contrôlé par `tests/Pharma.Architecture.Tests/RoutesProtegeesTests.cs`.
- Certaines actions sont **réservées au titulaire** quel que soit le réglage des droits : `.ExigerTitulaire()` côté API et `ExigerTitulaireAsync` dans les cas d'usage (rôle système). C'est le cas des notifications : réglages, destinataires, messages de test et file d'attente ; et du réglage de la TVA à reverser sur les pertes et dons (Rapports, script 061, inscrit au journal `tva_sorties`) ; et du réglage « facture et retour fournisseur laissés » sur les postes (Caisse et contrôle › Règles, script 156, journal `taches_laissees_poste`, voir « Fichier local du poste » plus bas). Le poste reçoit le marqueur `role.titulaire` dans la liste des droits pour afficher ces écrans. Ce marqueur n'est **pas un droit du catalogue** : une action réservée au titulaire s'inscrit au journal (`journal_audit`) **sans code de droit**, car la clé étrangère `permission_code` n'accepte que les droits de la table `permission` (sinon erreur technique 500 ; corrigé le 2026-11-17 pour les réglages des serveurs, les seuils de réplication et l'export de la clé de scellement).
- **Nouvelle époque de synchronisation** (Administration › Synchronisation, après un retour en arrière de la base) : titulaire seul, mot de passe ressaisi (même vérification que « Changer mon mot de passe », `VerificationMotDePasseActuel`), aucun code SMS ni e-mail (décision du 2026-11-19) ; journal `synchronisation_nouvelle_epoque` avec `validation = mot_de_passe`, jamais le mot de passe. — `src/Pharma.Application/Synchronisation/RetourArriere.cs`
- **Patients › Patients en attente** (écran `patients/attente`, fenêtre et lien de la Caisse) : `caisse.vendre`, comme ses routes (`api/caisse/demandes-patients*`, `api/patients/{id}/consentement-sms`, `formulaire-sms*`). Recherche du produit (`ChoixProduit`, 2026-11-20) : `GET /api/produits` avec `stock.consulter`, sinon `GET /api/caisse/produits` avec `caisse.vendre`, sinon aucun produit ; `GET /api/produits` n'est **pas** ouvert à `caisse.vendre`.
- **Stock › Échanges entre officines** (écran `echanges`, script 222, 2026-12-09) : droit sensible `stock.echanger` (« Échanger des produits avec un confrère »), donné au départ au titulaire et au pharmacien assistant ; exigé par toutes les routes `api/echanges*`, bon d'échange PDF compris (`ExigerPermission`) et par les cas d'usage (`GererConfreres`, `EnregistrerEchange`) ; seul le titulaire change les réglages (`PUT api/echanges/parametres`, `ExigerTitulaire`, journal `echange_reglages` avec l'ancienne valeur) : psychotropes échangeables ou non (non par défaut) et valeur proposée. Journal : `confrere_cree`, `confrere_modifie`, `confrere_desactive`, `confrere_reactive`, `echange_donne`, `echange_recu`, `echange_reglement`, `echange_notifie_commission`. Rien ne se modifie ni ne se supprime en base (`proteger_echange`).
- **Honorer l'ordonnance avec un confrère** (script 223, 2026-12-09) : la liste des confrères proposés à la Caisse (`GET api/caisse/confreres`) et la mise en attente avec le motif « Demandé à un confrère » demandent `caisse.vendre` (nom, wilaya, téléphone ; jamais le solde) ; la rubrique Demandes (`api/echanges/demandes*` : liste, annulation, relance, achat) demande `stock.echanger` à l'API et dans `GererDemandesConfrere` ; l'achat au confrère passe par la réception. Règlement d'un confrère en espèces : tiroir avec `stock.echanger` et la caisse ouverte du poste ; coffre, et annulation d'un règlement passé par le coffre, avec `tresorerie.gerer` (vérifié dans `EnregistrerEchange`) ; journal `echange_reglement` et `echange_reglement_annule`.
- **Demandes entre officines du groupe par le serveur central** (lot 2c, scripts 225 et central 109, 2026-12-09) : routes `api/echanges/recues*` (liste, compteur de la pastille, accepter, refuser), `api/echanges/groupe` et `PUT api/echanges/confreres/{id}/officine` : `stock.echanger` à l'API (`ExigerPermission`) et dans `GererDemandesRecues` (avant tout appel au central). Le lien d'une fiche n'accepte qu'une officine du groupe lue au central. Côté central, les fonctions `cloud_poste_confrere_*` exigent le certificat de l'officine (SECURITY DEFINER, groupe confirmé des deux côtés, interrupteur RS4) ; toutes les connexions partent de l'officine (aucun port entrant). Données échangées : n° DEM, produits, quantités, patient qui attend ou revient, nom de l'employé ; jamais de donnée du patient ; le journal technique ne contient que des nombres. Pastille au poste seulement avec `stock.echanger`. Remise (2c-4) : `GET api/echanges/recues/{id}/remise` et `POST api/echanges/recues/{id}/remettre`, `stock.echanger` à l'API et dans `GererDemandesRecues` puis `EnregistrerEchange` (droit revérifié) ; l'échange donné ne sert qu'une demande acceptée de la fiche reliée (contrôlé en SQL dans la transaction). Historique : `GET api/echanges/totaux`, `api/echanges/balance/confreres/{id}/historique`, `api/echanges/balance/produits`, `api/echanges/balance/a-date` : `stock.echanger` (valeurs au prix d'achat).
- **Mise en relation avec une officine légère** (lot 6 H2-1, scripts 235 et central 121, 2026-12-11) : poste : `POST api/echanges/confreres/{id}/relation-legere` et `…/relation-legere/retrait` : `stock.echanger` à l'API (`ExigerPermission`) et dans `GererDemandesRecues` avant tout appel au central ; journal `confrere_relation_legere_demandee` (n° d'agrément) et `_retiree` ; états lus à la relève journalisés sans utilisateur. Central : `cloud_poste_relation_*` exigent le certificat (SECURITY DEFINER, aucun droit direct sur `relation_legere`, RLS) ; **non-énumération** (même réponse pour un n° inconnu, une équipée ou un service fermé) et **10 essais par jour** ; identité de la légère rendue à l'équipée seulement après acceptation ; n° d'agrément jamais écrit dans les journaux techniques. Portail : le titulaire léger accepte avec le **code de l'action « relation »** (nouvelle action de la liste fermée `ActionsCode`, journal de sécurité), refuse sans code (journal des accès), retire avec le code « relation » ; routes `actions/mes-officines/{id}/relation-repondre` et `…/relation-retirer` au titulaire seulement (`ControleAcces`), débit « code » ; la base vérifie le rattachement, le type léger et le service « echanges ». Nouvelles écritures du compte du titulaire léger (après la demande de démonstration du 115) : compensées par le code, le journal de sécurité et le service ouvert par l'éditeur. **Psychotropes et stupéfiants toujours refusés** avec une fiche reliée à une légère (poste), quel que soit le réglage E3.
- **Demandes reçues par une officine légère** (lot 6 H2-2, script central 122, 2026-12-11) : portail `mes-officines/{id}/demandes-recues` et `actions/mes-officines/{id}/demande-repondre` au titulaire seulement (`ControleAcces`) ; la base vérifie le rattachement (droit « consulter »), le type léger, le service « echanges », la relation acceptée et l'état de la demande. **Réponse sans code** (Q2, décision du titulaire) : compensée par le journal des accès (`legere_demande_acceptee`, `_refusee`, refus avec leur statut), le journal des deux officines, le service ouvert par l'éditeur et la relation acceptée ; la réponse ne touche aucun stock. Le nom de l'employé qui demande est montré à la légère (Q5). **Compteur** `…/demandes-recues/compteur` (GET, JSON `{n}`, `no-store`) : **hors du contrôle d'accès et hors du journal des accès**, pour ne pas prolonger la session à chaque lecture (toutes les 30 s) ; compensation : la base revérifie la session (ouverte, non échue par inactivité, compte titulaire actif, droit « consulter » sur l'officine) sans la prolonger ni écrire, rend un nombre seulement (aucune donnée nominative), 401 sinon ; débit limité à 20 lectures par minute et par adresse. **Courriels** (service hébergé de l'API centrale, `cloud_legere_avis_*` accordées à `pharma_cloud_api` seulement) : ni produit ni patient, adresse jamais écrite dans les journaux ; 3 essais au plus par demande et par nature.
- **Remise et registre d'une officine légère** (lot 6 H2-3, script central 123, 2026-12-11) : portail `mes-officines/{id}/echanges`, `mes-officines/{id}/echange-imprimable` et `actions/mes-officines/{id}/demande-remettre` au titulaire seulement (`ControleAcces`) ; la remise exige le **code de l'action « echange »** (vérifié par la base après les contrôles de forme) et la limite de débit « code » ; relation acceptée, service ouvert, demande acceptée et non échue vérifiés par la base ; table `echange_legere` sous RLS, aucun droit direct, lue par les fonctions `cloud_ecran_titulaire_legere_*` (la légère ne voit que ses propres échanges) ; pas d'employé ni de patient au registre ; journal de sécurité « legere_demande_remise » ; courriel au titulaire après chaque remise (compensation du code : une remise faite avec un compte volé est vue). L'éditeur n'a aucun écran sur ce registre.
- **Règlements et échanges hors demande avec une officine légère** (lot 6 H2-4, scripts central 124 et officine 236, 2026-12-11) : portail `mes-officines/{id}/reglements`, `actions/mes-officines/{id}/reglement-declarer` et `…/mouvement-traiter` au titulaire seulement (`ControleAcces`), limite de débit « code » ; **déclarer et confirmer exigent le code de l'action « echange »** (vérifié par la base après les contrôles de forme) ; contester (raison) et annuler son propre règlement encore sans réponse : sans code (n'engagent pas le solde). Table `reglement_legere` sous RLS, aucun droit direct, lue et écrite par les fonctions `cloud_ecran_titulaire_legere_*` (la légère ne voit que ses mouvements) et `cloud_poste_legere_*` (certificat du poste exigé, l'officine ne voit que ses mouvements, relation acceptée et service ouvert vérifiés). Au poste : endpoints `/api/v1/echanges/legeres…` avec le droit `stock.echanger` ; table locale `legere_mouvement` jamais synchronisée. Aucun employé ni patient envoyé ; courriel au titulaire léger pour chaque règlement déclaré depuis son compte (compensation : un compte volé est vu).
- **Référentiel des produits au central** (lot 6 H2-0, script central 125, 2026-12-11) : écran `legeres/produits` et action `actions/legeres/produits/charger` à l'**éditeur seul** (`SessionsEcrans`, `cloud_ecran_editeur`) ; chargement avec le **code de l'action « legere »**, limite « code », journal des accès et journal de sécurité ; tables `referentiel_produit`, `referentiel_produit_version` et `referentiel_substance_surveillee` sans aucun droit direct ; fonctions de classement fermées à l'API et aux écrans. Le contenu d'un fichier gardé n'est remis qu'à l'éditeur, et lu par le serveur des écrans avec le lecteur du poste (sans DTD ni entité externe). Aucune baisse de sécurité.
- **Demandes envoyées par une officine légère** (lot 6 H2-5, script central 126, 2026-12-11) : pages `mes-officines/{id}/demander` et `demandes-envoyees`, actions `demande-envoyer`, `demande-envoyee-annuler`, `demande-envoyee-recue` au **titulaire seul** (`SessionsEcrans`, droit « consulter » sur son officine légère, service « echanges » ouvert) ; fonctions aux écrans seulement ; **sans code** (Q2 : une demande n'engage pas le solde ; la session a son code à la connexion). Produits par n° du référentiel du central seulement (jamais de texte libre, H-S3) ; psychotropes, stupéfiants et retirés jamais proposés et refusés par la base ; le poste refuse aussi un psychotrope dès l'acceptation et à la remise. Limites du 109 (30 par jour, 20 ouvertes par confrère). Journal des accès et journal des deux officines. Aucune baisse de sécurité.
- **Reprise des échanges de la version légère** (lot 6 H2-6, scripts officine 237 et central 127, 2026-12-12) : routes du poste `GET /api/v1/confreres/legeres/reprise/etat`, `GET /api/v1/confreres/legeres/reprise`, `POST /api/v1/confreres/legeres/reprise/notee` (certificat du poste exigé, limite de débit « officine ») ; fonctions `cloud_poste_legere_reprise*` au **compte de l'API seulement**, fonctions internes fermées ; rendu à la seule officine passée (type équipée, non résiliée, `passee_equipee_le` posée) ; ni patient ni employé ; journal : nombres seulement. Au poste : droit `stock.echanger` (`/api/echanges/reprise-legere`), une seule reprise (verrou), historique en ajout seul (déclencheur), solde repris jamais annulé (contrôle du cas d'usage et contrainte `ck_echange_reglement_reprise`).
- **Invitation depuis le poste** (lot 6 H2-7, script central 128, 2026-12-12) : route du poste `POST /api/v1/confreres/legeres/invitations` (certificat, limite de débit « officine ») et fonction `cloud_poste_legere_inviter` au compte de l'API seulement ; table `invitation_legere` sans droit direct (RLS) ; 10 invitations par jour et par officine, une par fiche ; données de l'officine seulement (téléphone confirmé « de l'officine » par l'employé au poste) ; écran de l'éditeur `legeres/invitations` et action `actions/legeres/invitations/traiter` à l'**éditeur seul** (`SessionsEcrans`), sans code (rien n'est créé ni ouvert), journal des accès. Au poste : droit `stock.echanger` (`/api/echanges/confreres/{id}/invitation`), journal `confrere_invite`.
- **Petit lot du 2026-12-12** (scripts officine 238 et central 129, décisions du titulaire) :
  - **Continuité des relations après le passage au logiciel complet** (décision du titulaire du 2026-12-12) : il est normal que l'officine reprise garde ses relations acceptées et l'historique de ses échanges. `cloud_poste_confrere_demander` (certificat exigé, inchangé sinon) accepte une demande entre une ancienne légère passée au logiciel complet et un confrère **seulement si leur mise en relation avait été acceptée des deux côtés avant le passage** (`cloud_relation_legere_passee`, fonction interne fermée à l'API et aux écrans) ; **aucune nouvelle officine par ce chemin** ; relation retirée : refus. Chez le confrère, la relève remet `officine_legere` à faux (journal `confrere_relation_legere_passee`) : les psychotropes suivent alors le réglage E3 de chaque titulaire (désactivé par défaut), comme entre deux officines complètes. Une demande transmet les mêmes informations qu'avec une légère ou le groupe (même fonction de file) : n° DEM, produits, quantités, patient attend ou revient, nom de l'employé ; à la remise, n° de lot et péremption ; jamais de donnée du patient ni de stock. `cloud_poste_relations_passees` au compte de l'API seulement.
  - **Fiches reprises reliées au central** : seulement pour une relation acceptée au central ; jamais une fiche déjà reliée à une autre officine ni une fiche en mise en relation (contrôle sous transaction, index unique `ux_confrere_officine_reseau`).
  - **Courriel de mise en relation à la légère** : `cloud_legere_relations_avis_*` au compte de l'API seulement, table `relation_legere_avis` sous RLS sans droit direct ; nom et wilaya de l'officine qui demande, jamais de patient ; adresse jamais écrite dans les journaux ; 3 essais au plus. Sans compte SMTP du central : rien n'est envoyé.
  - **Pharmacie fermée** : contrôle en base dans la transaction de chaque écriture de stock (déclencheur `trg_mouvement_pharmacie_fermee`, campagne relue FOR SHARE, verrou de la table des campagnes au lancement) : le contrôle ne dépend plus seulement des écrans.
  - **Question « les aviez-vous comptées ? »** : réponse refusée par le serveur à un employé qui n'a pas compté le lot ; le titulaire peut répondre à sa place, noté au journal (`a_la_place_de`).
  - **Invitations** : effacées un an après leur traitement (`cloud_legere_invitations_purger`, compte de l'API seulement).
  - Aucune baisse de sécurité nouvelle.
- **Vente en instance d'ordonnance** (script 229, 2026-12-11, lots 3a et 3c) : nouveau droit sensible `caisse.vente_instance`, donné au départ au titulaire et au pharmacien assistant ; un autre employé fait valider la prise par le code d'un ayant droit (`CodeComptoir.AutorisablesParCollegue`, journal avec `autorise_par`). Toutes les routes `api/caisse/instances*` (liste, détail, instances d'un patient, bon PDF, prise, suites, réglages) demandent `caisse.vendre` à l'API ; les cas d'usage revérifient : prise, annulation et **prolongation** (`caisse.vente_instance`, sinon code d'un ayant droit ; prolongation élargie le 2026-12-11, avant réservée au titulaire, journal `instance_prolongee` avec l'ancienne et la nouvelle date et qui a donné son code), médicament rendu, classement en perte et vente sans ordonnance avec dette (`ExigerTitulaireAsync`) ; réglages (`admin.parametres`, Administration › Caisse, 2026-12-11). Reprise à la Caisse (lot 3b) : décision « autre marque couverte » (`caisse.vente_instance` ou code, journal `instance_decision_couverture`), vente sans ordonnance d'une instance échue (`ExigerTitulaireAsync`), instance relue sous verrou dans la transaction de la vente, vente de reprise jamais annulée (refus dans `AnnulationsVenteSql`). Le serveur contrôle seul le produit (liste I ou II, jamais psychotrope ni stupéfiant), le lot, le stock, la fiche patient et les limites (relues sous verrou de la fiche du patient dans la transaction). Journal : `instance_prise`, `instance_ajout`, `instance_prolongee`, `instance_rendue`, `instance_perdue`, `instance_annulee`, `instance_reglages` (avant → après). Aucune suppression en base (`proteger_vente_instance`). **Baisse de sécurité signalée** : des boîtes de liste I ou II sortent sans ordonnance ni paiement ; compensations : droit dédié ou code d'un ayant droit, fiche patient obligatoire, limites par patient (1 instance, 5 000 DA par défaut), délai borné, alerte quotidienne du titulaire après le délai, psychotropes exclus, journal de chaque étape. Pastille « instances échues » envoyée au titulaire seul (un nombre, aucune donnée du patient). **Prolongation élargie (2026-12-11, baisse de sécurité décidée par le titulaire)** : un employé avec le droit d'instance repousse la date limite ; compensations : bornes inchangées (au plus la durée maximale après aujourd'hui), code d'un ayant droit sans le droit, journal de chaque prolongation, une instance échue n'accepte plus de boîtes (refus du serveur).
- **Inventaire complet « pharmacie fermée »** (2026-12-11) : tout mouvement de stock hors du comptage refusé **par le serveur** (`StockFige`, cas d'usage par cas d'usage, liste dans regles-metier.md) ; **questions « les aviez-vous comptées ? »** (script 234) : routes `api/inventaires/{id}/questions` sous `stock.ajuster`, revérifié par les cas d'usage, réponse journalisée `inventaire_mouvement_pendant_comptage`, le stock du logiciel n'est jamais montré.
- **Reste d'ordonnance à délivrer** (script 231, 2026-12-11) : routes `api/caisse/restes-ordonnance*` (liste, restes d'un patient, clôture) sous `caisse.vendre` à l'API ; création et délivrance seulement avec l'encaissement (droit de vendre revérifié), reste relu **sous verrou** dans la transaction de la vente (même patient, ouvert, au plus ce qui reste) ; jamais un psychotrope ou un stupéfiant ; clôture avec motif. Journal : `reste_ordonnance_cree`, `reste_ordonnance_delivre`, `reste_ordonnance_clos`, et depuis le script 232 `reste_ordonnance_remis` / `reste_ordonnance_non_remis` (retour d'une vente liée, permission `caisse.retour_especes` comme le retour, reste relu sous verrou dans la transaction du retour). Réglage « Tiers payant sur un reste d'ordonnance » : titulaire, journal `instance_reglages`, désactivé par défaut ; aucune baisse de sécurité (désactivé, rien ne change pour l'organisme ; activé, contrôles Chifa habituels). Aucune suppression (`proteger_reste_ordonnance`), vente liée jamais annulée. Aucune baisse de sécurité : le reste ne permet pas de délivrer sans ordonnance (contrôles habituels de la vente) et, sans volet, aucune part de l'organisme.
- **Délivrance sur une ancienne ordonnance du patient** (script 233, 2026-12-11, lot 4) : nouveau droit sensible `caisse.ancienne_ordonnance`, donné au départ au titulaire et au pharmacien assistant ; un autre employé fait valider par le code d'un ayant droit (`CodeComptoir.AutorisablesParCollegue`, journal avec `autorise_par`). Routes `api/caisse/anciennes-ordonnances/patient/{id}` et `GET …/reglages` sous `caisse.vendre` (lecture) ; `PUT …/reglages` sous `admin.parametres` à l'API et dans `ReglerAnciennesOrdonnances` (journal `ancienne_ordonnance_reglages`, avant → après). Le droit est revérifié dans `Encaisser` à l'encaissement ; ordonnance, patient, âge et compteur relus **sous verrou** de l'ordonnance dans la transaction de la vente (`VentesEcritureSql`, après les verrous des produits et des lots). Journal `delivrance_ancienne_ordonnance` à chaque vente ; aucune modification ni suppression en base (`proteger_delivrance_ancienne_ordonnance`). **Baisse de sécurité signalée** : des boîtes de liste I ou II sortent sans présentation d'une nouvelle ordonnance. Compensations : psychotropes et stupéfiants exclus (serveur), même patient seulement, ordonnance enregistrée (médecin ou image) avec une vente validée, âge maximal (12 mois par défaut, 24 au plus), maximum de délivrances réglable, produits et quantités de la vente d'origine seulement, toujours en vente libre (aucune part de l'organisme), droit dédié ou code d'un ayant droit, journal de chaque délivrance et de chaque réglage.
- **Finances › Chifa › « Retours à corriger dans CHIFA-Officine »** (script 155) : `caisse.vendre` pour la liste (`GET api/chifa/retours-a-corriger`) comme pour « Corrigé dans CHIFA-Officine » (`POST api/chifa/retours-a-corriger/{id}/corrige`), à l'API (`ExigerPermission`) et dans le cas d'usage (`ConsulterVentesChifa`, `EnregistrerInfosChifa`) ; décision du titulaire du 2026-11-21 : droit gardé, comme les autres listes Chifa.
- Action sensible non autorisée : le poste demande le code d'un employé qui a le droit ; le journal enregistre qui a agi et qui a autorisé, et l'opération (annulation ancienne, retour) garde ce collègue comme validateur. Jamais par code : la délivrance d'un psychotrope (un employé habilité reprend la vente), et, sur une connexion par code comptoir, un droit hors du comptoir.
- Mot de passe provisoire : aucun droit, ni par mot de passe ni par code comptoir, tant qu'il n'est pas changé. Les routes sans droit particulier (`ExigerConnexion`) refusent aussi le provisoire et le super admin, sauf ce qui leur reste permis.
- Connexions révoquées (script 063) : mot de passe changé ou réinitialisé, compte désactivé, code comptoir effacé ou base restaurée → les connexions déjà ouvertes sont refusées à l'appel suivant (l'API relit l'état du compte à chaque appel).
- Réseau : chiffrer les échanges en HTTPS à la mise en production (parcours A, étape 4.6 de [mise-en-production.md](mise-en-production.md)).
- **Stock réseau** (« go stock réseau », 2026-12-12, scripts 239 et central 130 ; règles dans [regles-metier.md](regles-metier.md), « Stock réseau ») :
  - **Liste du stock dans le groupe du titulaire** : réglage « Les officines du groupe peuvent voir tout mon stock » désactivé par défaut, groupe
    seulement (contrainte en base, règle `RegleReseau`), changé par `reseau.regler` (route et cas d'usage `ModifierReseau`), pack G (réglage du
    groupe), journal `reseau_regle` avant → après dans la même transaction. Routes du poste `api/reseau/groupe/stock`, `…/stock/officines`,
    `…/stock/vues` sous `reseau.consulter` et pack G, revérifié par les cas d'usage (`ConsulterListeStockGroupe`, `ListerOfficinesStockGroupe`,
    `ConsulterVuesStockGroupe`). Routes du central `api/v1/reseau/groupe/stock*` : officine du certificat client (jamais un champ de la
    demande), `no-store`, limite de débit « officine » ; la base (fonctions `SECURITY DEFINER`, fermées à PUBLIC et aux écrans, ouvertes à
    l'API des postes) revérifie le groupe confirmé des deux côtés, le cercle actif et le réglage ; refus identique dans tous les cas. Tables
    `reseau_produit_nom` et `reseau_groupe_stock_vue` sans aucun droit direct, RLS activé ; pages vues en ajout seul. Jamais de prix,
    fournisseur, vente, patient ni médecin ; quantité seulement si le groupe répond en quantité exacte ; exclusions et réserve appliquées.
    Aucune donnée de stock nouvelle envoyée au central (noms tirés du miroir produit déjà reçu). Pas de baisse de sécurité hors groupe : la
    liste reste fermée aux confrères.
  - **Baisse de sécurité ACCEPTÉE par le titulaire (2026-12-12) : « Majorité » hors groupe.** Les réseaux d'entraide et par défaut (cascade
    comprise) répondent « Oui » / « Majorité » / « Non » au lieu de « oui/non » : « Majorité » révèle une fourchette (au moins la moitié de
    la quantité demandée, sans le tout). La quantité détenue ne quitte jamais la base centrale vers l'officine qui cherche (ni API du central,
    ni API du poste, ni écran, ni journal de l'autre côté). **Compensation** : plafond par recherche inchangé (5 par défaut, 20 au plus),
    limite de recherches par jour et par officine (Majorité comptée comme Oui), détection des rafales et des essais de quantités (inchangée),
    réserve toujours déduite, psychotropes et sensibles exclus par défaut hors groupe, journal visible par l'officine consultée
    (« Majorité » en clair).

## Garanties en base

- Le titulaire garde tous ses droits, et il reste toujours au moins un titulaire actif.
- `journal_audit`, `registre_psychotrope` et `boite_evenement` ne peuvent être ni modifiés ni supprimés.
- PostgreSQL n’accepte que les connexions locales de l’API (à régler dans `pg_hba.conf` à l’installation).
- Journaux chaînés (script 111, 2026-11-16) : chaque ligne porte l’empreinte SHA-256 de son contenu et de la ligne précédente ; ni modification, ni suppression, ni vidage (déclencheurs). Vérification chaque nuit et à la demande du titulaire.

## Intervention d'un tiers sur le PC serveur (2026-12-13)

- Le compte Windows « intervention » (`TracodexIntervention`) est créé **par l'administrateur du PC** (invite ouverte en administrateur), jamais par l'API : l'API tourne sous un compte de service sans droit d'administrateur, et lui permettre de créer un compte (par une tâche SYSTEM) donnerait un chemin d'élévation API → administrateur local, donc une baisse de sécurité (non codé). Procédure : mise-en-production.md, F9.
- Le compte expire tout seul ; sa tâche de fermeture SYSTEM n'est créée que par l'administrateur, avec un seul programme et des arguments fixes. Le niveau de droits (standard ou administrateur) est explicite et noté dans le rapport.
- Le rapport remis au titulaire (table `intervention_technique`, jamais effacée, et e-mail) liste sessions, accès au dossier des données PostgreSQL, arrêts de PostgreSQL et connexions hors API. Limite : un administrateur du PC peut effacer les journaux Windows (le rapport signale un effacement) ; le compte du titulaire ne doit pas être administrateur du PC (`verifier-administrateurs.ps1`).
- Le dossier `Api` installé est fermé aux utilisateurs (§ 10.7 bis de protection-du-code.md).

## Intégrité des journaux : clé de scellement et rôles (2026-11-16)

- **Clé de scellement** : 32 octets aléatoires créés au premier démarrage de l’API dans `C:\ProgramData\Tracodex\cle-integrite.dat` (réglable par `Integrite:FichierCle`), chiffrés par DPAPI en portée machine (illisibles sur un autre PC) ; fichier accessible seulement au système, aux administrateurs et au compte de l’API. Jamais en base, jamais dans `appsettings`, jamais dans un journal : seule son empreinte (16 caractères hexadécimaux) est affichée. Une clé illisible n’est jamais remplacée en silence (erreur). — `src/Pharma.Infrastructure/Securite/ScelleurIntegriteLocal.cs`
- **Clé de scellement : export et import (2026-11-16, 2e serveur, approuvé par le titulaire)** : **export réservé au titulaire** (Administration › 2e serveur › Clé de scellement ; route `POST /api/admin/second-serveur/cle/exporter`, `ExigerTitulaire`) dans un fichier `.pocle` chiffré par un mot de passe qu’il choisit (12 caractères au moins, saisi deux fois) : PBKDF2-SHA256 (600 000 tours, sel aléatoire de 16 octets) puis AES-256-GCM (nonce aléatoire, en-tête authentifié), fonctions intégrées à .NET, sans paquet externe. Le fichier est écrit sur le poste du titulaire, à ranger hors du PC (clé USB au coffre), le mot de passe à part. **Import** sur le 2e serveur (ou le PC de secours) en ligne de commande, l’API de secours ne servant pas tant que sa base est en lecture seule : `Tracodex.Api.exe --importer-cle <fichier> [--remplacer]`, le titulaire tape le mot de passe ; la clé est rechiffrée DPAPI machine dans `Integrite:FichierCle`. Mauvais mot de passe ou fichier abîmé : refus, rien n’est écrit. Une autre clé déjà présente n’est remplacée qu’avec `--remplacer` (l’ancienne est gardée à côté, datée). **Jamais la clé ni le mot de passe au journal** : l’export est inscrit au journal des actions (empreinte et nom du fichier), l’import au journal du serveur (empreinte). `Tracodex.Api.exe --empreinte-cle` affiche l’empreinte pour comparer les deux serveurs. Ce chiffrement porte sur la **clé seulement** : le chiffrement des données (lot 9) reste interdit sans l’approbation du titulaire. — `src/Pharma.Application/SecondServeur/CleScellementExport.cs`, `src/Pharma.Api/Securite/ConsoleCleScellement.cs`
- **2e serveur** : écran « 2e serveur » réservé au titulaire ; réplication par un rôle PostgreSQL dédié (`pharma_replication`, LOGIN REPLICATION) autorisé dans `pg_hba.conf` pour la seule adresse du 2e serveur (`scram-sha-256`) ; mots de passe demandés par les scripts, jamais écrits dans un fichier. La bascule se fait sur le 2e serveur par un administrateur (script), aucun service réseau n’a le droit de promouvoir la base. **Copie de la GED (2026-11-17)** : la fréquence se règle dans l’écran (titulaire seul, journal avant/après) ; la tâche de copie du 2e serveur la lit dans sa base locale avec le rôle `pharma_ged_lecture` (connexion seulement, sessions en lecture seule, droit de lire une seule colonne, aucun mot de passe stocké) ; connexion par **authentification Windows (SSPI)**, décision du titulaire du 2026-11-17 : le `pg_ident.conf` n'associe à ce rôle que le compte Windows de la tâche de copie sur ce PC (`PharmaGedCopie@<NOM DU PC>`), et le `pg_hba.conf` porte pour ce seul rôle deux lignes `sspi map=pharma_ged_copie` limitées à la boucle locale (127.0.0.1 et ::1), sans autre règle ni ouverture réseau ; un autre programme du PC, sous un autre compte Windows, est refusé ; les anciennes lignes `trust` sont retirées (`autoriser-lecture-copie-ged.ps1`). — [mise-en-production.md](mise-en-production.md), « 2e serveur »
- **Sceau** : HMAC-SHA256 calculé par l’application avec cette clé sur le dernier rang et la dernière empreinte d’un journal : quelqu’un qui a accès à la base seule peut recalculer les empreintes, pas les sceaux. Version cloud : adaptateur `IScelleurIntegrite` à venir (coffre de clés de l’hébergeur).
- **Rôles PostgreSQL** : `pharma_app` est encore propriétaire de la base et peut donc désactiver un déclencheur. La séparation (propriétaire `pharma_proprietaire`, `pharma_app` sans `UPDATE`/`DELETE`/`TRUNCATE` sur les journaux) est écrite dans `database/init/officine/04_111b_roles_integrite.sql`, **non exécuté** : à faire par l’administrateur (superutilisateur), voir [mise-en-production.md](mise-en-production.md), « Séparation des rôles ».


## Réglages mutualisés (2026-11-17)

Détail : [conception-synchronisation.md](conception-synchronisation.md) § 16 bis ; règles : [regles-metier.md](regles-metier.md).

- **Seul l'administrateur du serveur central publie** un modèle, change le mode (proposé, imposé), libère ou rétablit une officine : outil `Pharma.Cloud.Api --publier-reglage`, `--mode-reglage`, `--liberer-reglages`, `--retablir-reglages`, avec `--auteur` obligatoire. Les fonctions SQL d'administration (scripts centraux 010 et 011) n'ont pas de droit `EXECUTE` pour `PUBLIC` ni pour `pharma_cloud_api` : l'API centrale ne fait que lire (`cloud_descendants`).
- **Double validation** : à la publication (outil) et à la réception (officine), par les mêmes règles du domaine ; liste fermée de 11 tables ; une valeur invalide est rejetée en bloc pour sa table, journalisée, sans arrêter la synchronisation.
- **Dans l'officine** : la liste des 11 réglages (`GET /api/reglages-mutualises`) exige `admin.parametres` ; consulter une table et adopter sa valeur proposée (« Adopter ») exigent le droit de saisir cette table : `admin.parametres` (motifs, alertes, substitution, formulaire SMS), `caisse.remises_auto` (remises automatiques), sinon le titulaire.
- **Table imposée** : toute modification locale est refusée par le cas d'usage (409, champ `reglage_impose`) **et** par la base (déclencheur `zz_reglage_garde`, script 141). Seules les heures d'ouverture et de fermeture du contrôle interne restent modifiables.
- **Marqueur `pharma.reglage_central`** : il laisse passer l'écriture d'un modèle reçu. Il est posé seulement par `ReglagesMutualisesSql` (dans sa transaction) et par les outils de rejeu et de restauration (`PGOPTIONS`). Il protège contre une erreur de l'application, pas contre le compte de la base de l'API.
- **Traçabilité** : journal du central (`--journal-reglages` : qui, quand, compte Windows, poste, mode et version) ; journal de l'officine (`journal_audit`, valeurs avant et après de chaque application, adoption, libération ou modification locale).
- **Données** : aucun nom de patient ni mot de passe dans un modèle ; l'auteur est l'identifiant de l'administrateur du central.

## Fichier local du poste avec des données personnelles : tâches laissées (2026-11-21)

- **Fichier** : `%LOCALAPPDATA%\Tracodex\taches-laissees.dat` (profil Windows de la session du poste). Il garde la facture et le retour fournisseur laissés au « Changer d'utilisateur » ; la facture peut contenir le **nom, le prénom et le n° d'assuré d'un patient**, le nom de l'employé qui l'a laissée et des textes libres (commentaire, lignes libres).
- **Protection** : contenu JSON chiffré par **DPAPI en portée utilisateur Windows** (`DataProtectionScope.CurrentUser`, complément propre au fichier) : illisible sous un autre compte Windows ou sur un autre PC ; le fichier temporaire d'écriture est chiffré lui aussi : **rien n'est écrit en clair**. Contrôlé par `tests/Pharma.Application.Tests/FichierTachesLaisseesTests.cs` (« Aucune donnée en clair »).
- **Durée** : 7 jours au plus ; tâche reprise retirée du fichier ; fichier supprimé quand il n'y a plus de tâche ; fichier illisible mis de côté puis supprimé après 7 jours.
- **Réglage de l'officine, titulaire seul** (script 156, `parametre_caisse.taches_laissees_poste`) : « Chiffré (AES-256, compte Windows) » (défaut) ou « Désactivé (gardé en mémoire seulement, perdu au redémarrage) » ; aucune valeur « en clair » possible (contrainte en base, contrôle dans `ConservationTachesLaissees.Verifier`). Changement : `PUT /api/admin/reglage-taches-laissees`, **rôle de titulaire exigé** (filtre `ExigerTitulaire` et `ExigerTitulaireAsync` dans le cas d'usage ; le droit `admin.parametres` seul ne suffit pas), inscrit au journal des actions (avant / après). Lecture : `GET /api/reglage-taches-laissees`, **tout employé connecté** (mot de passe provisoire compris), droit minimal car la valeur n'est pas sensible et chaque poste doit la connaître. « Désactivé » : le poste supprime le fichier, son fichier temporaire et ses copies mises de côté à la prochaine connexion (ou à la prochaine écriture) et n'écrit plus rien sur le disque. Avant la première connexion qui suit le démarrage, le poste ne lit, n'écrit ni ne supprime le fichier.
- **Journal** : seuls le nom du fichier et le type d'erreur vont dans `erreurs.log`, jamais le contenu.
- Ce chiffrement local ne relève pas du lot 9 (chiffrement des données en base, des sauvegardes et au central), qui reste soumis au « go chiffrement ».

## Journaux sans données personnelles

Règle (2026-11-16) : les fichiers journaux du serveur (`C:\Logs\Tracodex\Api\pharma-api-*.log`), du serveur central (`C:\Logs\Tracodex\Central\central-api-*.log`, `central-ecrans-*.log`) et du poste (`C:\Logs\Tracodex\Poste\<nom du PC>\erreurs.log`, `liaison.log`) (dossier commun depuis le 2026-11-28 ; avant : `C:\ProgramData\Tracodex\Journaux` et `%LOCALAPPDATA%\Tracodex`, qui restent les dossiers de repli) ne contiennent aucune donnée personnelle : ni nom ou prénom de patient, de médecin ou d'employé, ni n° d'assuré, n° de pièce, téléphone, e-mail, adresse, ni texte libre saisi (motifs, observations). Le journal d'audit en base (`journal_audit`) n'est pas concerné.

- **À la source** : on journalise des identifiants techniques (id, code d'action, type d'alerte, code d'erreur), jamais le texte. Refus métier : chemin, type d'exception, champ et statut, jamais le message (qui part au poste seulement). Refus de la base : code SQL, contrainte, table, sans le texte de la base. Requête mal formée : nom du paramètre seulement. Code super admin : action et canal (SMS ou e-mail), jamais le destinataire.
- **Filet de sécurité** : `Pharma.Shared.MasqueurJournal` est appliqué à chaque ligne écrite (message rendu et pile d'exception complète) par `Pharma.Shared.Journalisation.JournalFichierProvider` (serveur de l'officine et serveur central) et par `App.NoterErreur` (poste). Il masque : e-mail → `a***@d***.dz` (1er caractère, 1er caractère du domaine, extension) ; téléphone mobile algérien 05/06/07 ou +213/00213, séparateurs espace, point ou tiret admis → `06******12` ; nombre de 9 à 12 chiffres avec suffixe `/NN` facultatif (n° d'assuré) → `6907******42/80`. Les noms et textes libres ne sont pas reconnaissables : seule la règle « à la source » les protège.
- Contrôlé par `tests/Pharma.Architecture.Tests/JournauxSansDonneesPersonnellesTests.cs`.

## Barre d'état (2026-11-21)

- `GET /api/etat-poste`, `GET /api/etat-poste/compteurs` et `GET /api/synchronisation/etat-poste` : ouvertes à **tout employé
  connecté** (aucun droit d'administration), nombres et états techniques seulement (ni nom, ni montant, ni adresse du central) ;
  chaque compteur n'est rendu qu'à l'employé qui a le droit de son écran (0 sinon). Détail : regles-metier.md « Barre d'état ».

## Comptes distants des écrans du serveur central (lot S7.1, 2026-11-21)

Détail : [ecrans-central.md](ecrans-central.md) § 5. En local seulement à ce jour.

- **Comptes** (`compte_distant`, script central 030) distincts des employés de l'officine : rôle `editeur` (S7.1) ou `titulaire` (S7.2). Créés
  par la console du central (`--creer-compte-editeur`, `--creer-compte-titulaire`) **ou, depuis le 2026-11-21 (décision du titulaire), par
  l'éditeur dans l'écran « Comptes »** (« Ajouter un compte » : éditeur seulement, code de confirmation exigé, script central 039 ; jamais par un
  titulaire) ; le premier éditeur d'une installation est toujours créé par la console. Mot de passe **provisoire** tiré au sort par le central,
  affiché une fois (seule l'empreinte est gardée), à changer à la première connexion ; empreinte BCrypt coût 12 ; second facteur obligatoire à chaque connexion **et** à chaque action sensible.
- **Éditeur** : état technique de toutes les officines, **jamais** de donnée nominative ni de contenu (décision n° 4) ; actions : créer une
  officine, nouveau code d'activation, révoquer un certificat ou un serveur (motif obligatoire, ressaisie, journal des accès et journal de
  sécurité). Départ, effacement, purges, familles et autorité restent en console.
- **Base** : rôle `pharma_cloud_ecrans` sans connexion et **sans aucun droit sur les tables** ; seulement les fonctions `cloud_ecran_*`, qui
  revérifient le jeton de session ; l'officine courante est posée par la base après vérification du droit.
- **Verrouillage** 5 échecs → 15 min, doublé jusqu'à 24 h ; même message pour un identifiant inconnu ou un mot de passe faux ; limites de débit.
- **Journal des accès** au central : ajout seul, chaîné SHA-256, sans texte libre ni donnée nominative ; « Mon journal des accès » pour chaque compte.
- **Titulaire (lot S7.2a, script central 032)** : compte créé par la console (`--creer-compte-titulaire … --auteur`), jamais par un écran ;
  il ne voit que **ses** officines, rattachées par un **code de rattachement** (un compte, une officine, 30 minutes, usage unique, empreinte
  seule en base ; 5 refus par quart d'heure ; code d'un autre compte : même réponse qu'un code inconnu). Droits par officine : `consulter`
  (tableau de bord : **totaux seulement**, aucun patient, aucune vente détaillée) et `journal_acces` (journal des accès de l'officine, y
  compris ceux de l'éditeur, sans identifiant ni nom). Sessions : voir « Déconnexion après inactivité » (script central 040).
- **Réglages communs du titulaire (lot S7.4, script central 035)** : un titulaire à distance **propose** des seuils d'alerte (liste
  fermée de 9 réglages, bornes) à ses officines où il a le droit `ordres` (**chacune**, sinon rien n'est envoyé) ; code de second facteur
  à chaque envoi, 5 envois par heure ; jamais prix, TVA, droits, comptes ni rien de fiscal (refusé par l'écran, la base et le poste).
  **Rien ne s'applique** sans l'acceptation du titulaire de l'officine sur son poste, **mot de passe ressaisi** (aussi pour refuser) ; un
  autre employé ne décide pas. Le titulaire à distance ne voit que ses propres envois et leur état, jamais le motif d'un refus local.
- **Envoi des codes de second facteur (lot S7.6, script central 037)** : canal (e-mail, SMS, les deux) et serveur d'e-mail réglés dans
  l'écran « Envoi des codes » par l'**éditeur seulement** (titulaire refusé par l'écran et par la base), **code de second facteur** pour
  enregistrer. Le **mot de passe SMTP** est chiffré par l'application (protection des données, clés dans le dossier du central, hors
  dépôt ; DPAPI machine sous Windows) : la base ne garde que le texte chiffré (un texte en clair est refusé par la contrainte), la
  lecture de l'éditeur ne rend que « renseigné oui/non », le champ n'est jamais réaffiché (vide = inchangé), jamais dans une adresse,
  un journal ni la console. Chaque lecture, modification, e-mail d'essai et envoi de code est noté au journal des accès (chaîné) ;
  chaque modification au journal de sécurité, sans mot de passe, identifiant, adresse ni numéro. Contact d'un compte (e-mail ET
  téléphone, au moins un) modifiable par l'éditeur avec un code, affiché masqué. SMS : aucun fournisseur, refus clair, jamais un
  faux succès. Réglage incomplet en production : refus clair (ou variables `TRACODEX_CENTRAL_SMTP_*` si elles sont complètes).
- **Lignes absentes (lot S7.5, script central 036)** : l'éditeur (fiche d'une officine) et le titulaire (ses officines, droit
  `consulter`) ne voient que des **nombres** : lignes absentes par table, n° du chargement qui les a constatées, date, cause probable ;
  jamais le contenu ni la clé d'une ligne. Les fonctions comptent dans les tables miroir avec l'officine posée par la base (RLS forcée)
  et ne lisent que `officine_id`, `sync_epoque` et `sync_absente_le` ; le regroupement interne n'est accordé à aucun rôle.
- **Multi-officines et ordres du titulaire (lot S7.3, script central 034)** : le droit `ordres` d'un compte distant sur une officine ne
  s'accorde (et ne se retire) que **depuis le poste** de l'officine, par le titulaire, mot de passe ressaisi ; le retrait d'un compte
  coupe l'accès **tout de suite** et annule ses ordres encore ouverts. Ordres du titulaire : liste fermée (essai, sauvegarde, vérification
  d'intégrité ; aucun sur les ventes, stocks, prix ou comptes, revérifiée par la base), code de second facteur à usage unique par ordre,
  24 heures, 10 par heure ; la sauvegarde attend la confirmation du titulaire local. Vue d'ensemble : officines du compte seulement,
  totaux seulement.
- **Accès à distance depuis le poste (lot S7.2b, script central 033)** : seul le **titulaire** de l'officine génère un code de rattachement
  (Administration › Synchronisation › Accès à distance), avec son **mot de passe ressaisi** (essais comptés, blocage) et la synchronisation
  activée. Le poste demande le code au central par `POST /api/v1/rattachement` (certificat client + jeton) : **l'officine est celle du
  certificat**, jamais un champ ; la base revérifie le certificat. Compte inconnu, non titulaire ou désactivé : **même réponse** (aucune
  énumération) ; 5 demandes par heure et par officine. Le code est montré une fois, jamais gardé ni journalisé (empreinte seule au central).
- **Remise à zéro d'un mot de passe (script central 038)** : par l'**éditeur** seulement, jamais sur son propre compte (refus de l'écran
  et de la base), compte actif ; motif, identifiant ressaisi et **code de second facteur**. Le mot de passe provisoire est tiré par les
  écrans, **montré une seule fois à l'éditeur** (mémoire du processus, 2 minutes, même session) et **jamais envoyé par e-mail** (le code
  de connexion part déjà sur ce canal : les deux facteurs ne voyagent jamais ensemble) ; seule l'empreinte BCrypt va en base ; jamais
  dans un journal, une adresse ou la console. Effets : changement obligatoire à la connexion suivante, toutes les sessions du compte
  fermées, codes en cours annulés, verrou levé ; journal des accès (aussi dans le journal du compte remis à zéro) et journal de sécurité
  (avec le motif).
- **Retrait d'un rattachement par le titulaire (script central 038)** : le titulaire retire lui-même une de ses officines (nom ressaisi,
  code de second facteur) ; accès coupé **tout de suite**, ses ordres encore ouverts annulés ; l'éditeur ne retire aucun rattachement.
- **Message à afficher sur les postes (script central 038, script local 160)** : ordre du titulaire à distance (droit `ordres`, code de
  second facteur) ; **texte simple** de 200 caractères au plus, une ligne, sans balise, caractère invisible ni lien, affiché 7 jours au
  plus, contrôlé par l'écran, la base centrale (fonction et contrainte) et le poste ; affiché en texte (jamais interprété ni cliquable)
  à **tous les employés connectés** ; seul le **titulaire de l'officine** peut le fermer (journal des actions, sans le texte). Le texte
  n'est jamais écrit au journal de sécurité du central.
- **Comptes distants : création, import, mot de passe provisoire (scripts centraux 039 et 040)** : un compte se crée par l'**éditeur**
  (écran « Comptes », code de second facteur ; import CSV de 200 comptes au plus : aperçu sans code, **un seul code** pour tout le
  fichier, **tout ou rien**) ou par la console du central (propriétaire). Le mot de passe est **provisoire** (tiré par l'application,
  empreinte BCrypt seule en base), montré **une seule fois** à l'éditeur, jamais en base, au journal ni dans une adresse ; **jamais
  envoyé par e-mail** (SMS seulement si un fournisseur est en service ; aujourd'hui : à transmettre manuellement). Seul l'**identifiant**
  peut partir par e-mail (case cochée par défaut). Un mot de passe provisoire **non utilisé** expire après la durée réglée par l'éditeur
  (1 à 30 jours, 7 par défaut) : connexion refusée (« Mot de passe provisoire expiré »), seulement après un mot de passe juste ;
  l'éditeur en régénère un (remise à zéro, nouvelle durée complète). Journaux : jamais l'identifiant, le nom, le contact ni le mot de passe.
- **Déconnexion après inactivité (script central 040)** : chaque session ouverte des écrans du central est fermée après l'**inactivité**
  réglée par l'éditeur pour son rôle (5 à 60 minutes ; éditeur 15, titulaire 30 par défaut ; code de second facteur ; journal de
  sécurité). **Plus de durée maximale pour une session active, décision du titulaire du 2026-11-21** (2 h éditeur et 8 h titulaire
  abandonnées) : un utilisateur actif n'est jamais déconnecté ; chaque requête de l'utilisateur repousse l'échéance. Une minute avant,
  la page propose « Rester connecté » ; à l'échéance, elle masque ses données et se déconnecte (« Session fermée après inactivité »).
  Aucune requête automatique ne prolonge une session (signal d'activité seulement après un clic, une touche ou un défilement, une fois
  par minute au plus). Étapes de connexion (code, mot de passe à changer) : 10 minutes, inchangées.
- **Rôles étanches** : le titulaire n'ouvre aucun écran ni aucune action de l'éditeur, l'éditeur aucun écran du titulaire ; refus par les
  écrans (« Accès refusé ») **et** par la base (rôle revérifié dans chaque fonction).

## Revue complète et bascule du 2e serveur (2026-11-23 et 2026-11-24)

**Connexion et postes**
- Le nom du poste est lié au jeton de connexion (claim `poste`) : une requête dont l'en-tête `X-Pharma-Poste` diffère est refusée (403). Un jeton sans poste n'en a aucun (reconnexion nécessaire après la mise à jour).
- La référence `#numéro` d'un valideur n'est acceptée que pour un demandeur connecté, jamais par la connexion par code anonyme ; les listes de valideurs ne renvoient jamais l'identifiant de connexion.
- Route `GET /api/auth/comptoir` supprimée : aucune route ouverte ne dit si la caisse d'un poste est ouverte.
- Seul un titulaire efface le code comptoir d'un titulaire.
- Ressaisie du mot de passe exigée pour : l'export de la clé de scellement, les réglages des notifications, le marquage « traité » d'une anomalie, l'enregistrement de la matrice des droits (essais comptés avec ceux de la connexion, blocage après 5).
- Déconnexion après inactivité : 15 minutes par défaut pour une installation neuve (script 162).

**Données et fichiers**
- Dossier des sauvegardes limité aux disques du poste (chemin réseau refusé) ; le changer est réservé au titulaire et journalisé.
- GED : type réel du fichier contrôlé au dépôt (extension et contenu), chaque dépôt journalisé (empreinte SHA-256).
- Exports CSV protégés contre les formules (apostrophe devant `=`, `+`, `-`, `@`, tabulation, retour).
- Connexion super administrateur refusée : l'identifiant saisi n'est pas journalisé.

**Entre les deux serveurs (bascule du 2e serveur)**
- Tout appel est signé (HMAC-SHA256, clé dérivée par HKDF de la clé dédiée `InterServeurs:Cle`, distincte de la clé des jetons depuis le 2026-11-29 ; tant qu'elle est absente, de la clé des jetons, avec un avertissement au journal, horodatage à ±60 s, usage unique conservé 5 minutes) ; la réponse est signée à son tour et liée à la requête. Appel non signé, rejoué, périmé ou venant d'une autre adresse que celle de l'autre serveur : refusé (401 identique quelle que soit la cause, 403 pour l'adresse). Ni la clé ni sa dérivée ne passent par un journal ou une réponse.
- Les deux serveurs ont la même clé des jetons, comparée par empreinte (jamais divulguée) ; l'installation du 2e serveur s'arrête si l'empreinte diffère.
- Droits ciblés donnés au compte de l'API par des scripts d'administrateur (superutilisateur), hors suite numérotée : `163b` (exécuter `pg_control_system()`, lire l'identifiant de la base) `166b` (exécuter `pg_promote`, promotion automatique) et `245b` (fonction `connexions_base_visibles()` : voir les sessions des autres comptes, sans texte de requête). Aucun autre droit.
- Rapports des postes au 2e serveur (`/api/vigie/rapport`) : jeton facultatif ; seuls les rapports avec un jeton valide dont le poste correspond comptent pour la mise hors jeu du serveur 1.
- Présence des postes et votes : **authentifiés seulement** (revue de sécurité du 2026-11-24). Le serveur principal ne compte un poste que pour une requête authentifiée, nom pris dans le jeton (jamais dans l'en-tête `X-Pharma-Poste`) ; seuls les rapports authentifiés votent, en cas 1 comme en cas 2 ; un rapport anonyme ne remplace jamais un rapport authentifié récent. Un tiers sans jeton ne peut donc ni créer de poste connu, ni voter, ni bloquer une majorité authentifiée. Relais : limite de débit par poste et par adresse d'origine, anti-rejeu séparé ; alertes « problème réseau » plafonnées.
- Mise hors jeu du serveur 1 (`POST /api/inter-serveurs/retrait`) et alertes du 2e serveur (`POST /api/inter-serveurs/alerte`) : routes signées seulement ; la promotion automatique exige trois preuves (cas 2), la même lignée des deux côtés et le droit du script `166b` ; une seule promotion par processus.
- Relais (cas 3) : le serveur principal ne reprend l'adresse d'origine annoncée par le 2e serveur que si l'appel vient de l'adresse déclarée du 2e serveur ET si les en-têtes `X-Pharma-Relais-*` sont signés, non rejoués et dans la fenêtre (sinon ils sont ignorés, sans erreur) ; une adresse locale n'est jamais reprise ; aucune requête relayée ne reçoit de privilège « PC serveur » ; le 2e serveur retire les en-têtes de saut à saut, `Host`, `Forwarded`, `X-Forwarded-*`, `X-Real-IP` et tout `X-Pharma-Relais-*` venu du poste ; ni jeton ni corps n'est journalisé.
- **Risque levé le 2026-11-24 par la liste des postes autorisés (section ci-dessous)**, en modes `transition` et `exige` ; avant : à la connexion, le nom de poste du jeton est recopié de l'en-tête `X-Pharma-Poste` sans contrôle ; un employé connecté peut donc se présenter sous plusieurs noms et voter plusieurs fois dans la règle de majorité. Correction décidée par le titulaire : enrôlement des postes (plan `docs/taches/2026-11-24-postes-autorises/plan.md`).
- Officine à un seul serveur : tout ce mécanisme est inactif.

## Liste des postes autorisés (2026-11-24, script 167)

Plan : `docs/taches/2026-11-24-postes-autorises/plan.md` ; contrat : `contrat-api.md` (même dossier). Décisions D1 à D8 et Q1 à Q9 du titulaire.

- **Preuve du poste à chaque requête** : à l'enrôlement, le poste crée une paire de clés ECDSA P-256 dans le magasin de clés de Windows (clé
  **machine**, **non exportable** ; TPM si présent, sinon fournisseur logiciel) ; le serveur ne garde que la clé publique (`poste_autorise`).
  Chaque requête porte quatre en-têtes signés (`X-Pharma-Poste-Id`, `-Horodatage`, `-Nonce`, `-Preuve`) sur la méthode, le chemin et la requête,
  l'heure (± 120 s), un nonce jamais rejoué (5 min) et l'empreinte du jeton. Le nom du poste vient de la table, jamais d'un en-tête.
- **Jeton lié au poste prouvé** : le jeton reçoit le claim `poste_id` ; il n'est accepté que sur ce poste (401 `poste_non_prouve` sinon). Un jeton
  recopié sur un autre PC est inutilisable.
- **Enrôlement** : code de 8 caractères à usage unique, valable 15 min (réglable), seul son hachage est gardé ; même réponse pour tout code faux ;
  5 échecs invalident tous les codes en attente et alertent le titulaire ; limite de débit des routes de connexion. Démarrage : commande
  `Tracodex.Api.exe --autoriser-poste "<nom>"` sur le serveur (titulaire, mot de passe contrôlé), ou depuis le PC lui-même par la connexion du
  titulaire en Administration seulement (ci-dessous).
- **Jeton d'employé sans poste : page mobile seulement** (décision du titulaire du 2026-11-28, « go all points ») : un client qui ne
  s'annonce pas comme poste n'est pas contrôlé par la liste des postes ; son jeton (sans nom ni identifiant de poste) est limité à la liste
  fermée `JetonsSansPoste` : `/api/mobile`, `/api/inventaires` (toutes méthodes), les seules routes `/api/auth/connexion`,
  `/api/auth/permissions` et `/api/auth/deconnexion`, `/api/emplacements` (GET), `/api/pilotage` exactement (GET : jamais ses sous-routes
  financier, marges, dormants ni exports, « ni les finances », correctif de revue du 2026-11-30), `PUT /api/produits/{id}/emplacement`. Hors liste : 403 `poste_requis` (ProblemDetails), session gardée. Un test vérifie que chaque appel
  de `wwwroot/mobile/mobile.js` est couvert : **toute route ajoutée à la page mobile doit entrer dans cette liste**. Les outils qui
  appelaient l'API sans poste (`scripts/dev/essai_cloud_officine.ps1`) s'annoncent maintenant par `X-Pharma-Poste` et passent par le jeton
  « Administration seulement » du titulaire. `/api/demo` rejoint les routes ouvertes (preuve lue, jamais exigée).
- **Administration seulement : déconnexion après 15 minutes d'inactivité** (décision du titulaire du 2026-11-28 ; durée fixe, avant :
  session ouverte jusqu'à la fin du jeton, 12 heures).
- **Titulaire sur un PC non autorisé : Administration seulement** (choix du jeton : marque dans le jeton EN PLUS du contrôle de la preuve à chaque requête, pour qu'un jeton ouvert sur ce PC reste limité partout, même rejoué sans en-tête de poste comme un client sans poste) (décision du titulaire du 2026-11-27, « le titulaire peut accéder à partir d'un
  poste non autorisé ») : depuis un PC non prouvé (sans preuve, ou preuve d'un poste révoqué, remplacé ou inconnu ; une horloge décalée reste
  refusée), seul le **pharmacien titulaire** se connecte (`/api/auth/connexion`) ; tout autre employé est refusé (403, « Ce PC n'est pas
  autorisé : seul le pharmacien titulaire peut s'y connecter, pour l'Administration seulement… »), après la vérification du mot de passe, sans
  jeton. Le jeton émis porte la marque `acces = administration_seule`, sans nom ni identifiant de poste : il n'ouvre que la **liste fermée**
  `AccesAdministrationSeule.Prefixes` (session : connexion, mot de passe, droits, affichage ; `/api/admin/postes`, `/api/offre`,
  `/api/admin/pharmacie`, `/api/pharmacie`, `/api/admin/organismes`, `/api/medecins`, `/api/wilayas`, `/api/suggestions/specialite_medecin` ;
  `/api/admin/utilisateurs`, `/api/admin/droits`, `/api/admin/notifications`, `/api/parametres/formulaire-sms` ; `/api/admin/sauvegardes`,
  `/api/admin/second-serveur`, `/api/admin/synchronisation`, `/api/reglages-mutualises`), sur tout PC (même rejoué sans en-tête de poste, même
  après l'autorisation du PC : il faut se reconnecter) ; toute autre route : 403 `administration_seule` « Depuis un PC non autorisé, le
  titulaire n'a accès qu'à l'Administration ; autorisez ce PC (Administration › Postes autorisés) pour le reste. » (403 : la session reste
  ouverte). Jamais caisse, vente, stock, achats, patients ni finances. Ce PC n'est pas un poste : il n'entre pas dans le maximum. Poste :
  lien « Connexion du titulaire (Administration seulement) » sous la saisie du code ; une fois connecté, menu du haut réduit à « Réglages »
  (mention « PC non autorisé : Administration seulement »), accueil = Postes autorisés, écrans permis : Utilisateurs et droits, Notifications,
  Imprimantes, Sauvegardes, 2e serveur, Synchronisation, Langue et pharmacie, Postes autorisés, Mon offre ; toute autre adresse ramène aux
  Postes autorisés avec le bandeau « PC non autorisé : Administration seulement ; autorisez ce PC dans Postes autorisés. ». Pour autoriser ce
  PC : le créer dans Postes autorisés, se déconnecter, taper son code. — `src/Pharma.Api/Securite/AccesAdministrationSeule.cs`,
  `src/Pharma.Application/Securite/SeConnecter.cs`, `src/Pharma.Desktop/Services/AdministrationSeule.cs`
- **Gestion réservée au titulaire** (Administration › Postes autorisés) : autoriser, nouveau code, renommer, remplacer le PC, révoquer (motif
  obligatoire), durée du code. Tout est inscrit au journal des actions, sans donnée personnelle. Un poste révoqué qui se présente alerte le titulaire.
- **Preuve toujours exigée** (décision du titulaire du 2026-11-27, script 174) : les anciens modes `inactif` et `transition` ne s'appliquent plus,
  `parametre_postes.mode` n'est plus lu ; tout PC qui s'annonce sans preuve valide est refusé. Poste révoqué et horloge décalée : toujours
  refusés. Page mobile (aucun poste) : inchangée. Super admin : ses routes (`/api/super-admin/*`, `/api/admin/reprise/*`) ne sont jamais
  refusées par la preuve, pour qu'il garde son accès depuis n'importe quel PC (restauration sur un serveur neuf) ; elles restent protégées
  par son jeton et le code de chaque action sensible.
- **Constaté à l'essai réel du 2026-11-24** : un compte Windows **standard** ne peut pas créer la clé machine (« Accès refusé »). **Décision D4,
  option 1 (titulaire, 2026-11-24)** : sur un compte standard, « Autoriser ce poste » relance le logiciel par la demande d'élévation de Windows
  (`Tracodex.exe --creer-cle-poste <nom>`, nom de clé de forme fixe contrôlé, aucune fenêtre) ; ce processus crée la clé avec son descripteur
  (lecture pour les utilisateurs authentifiés, toujours posé) et ouvre `%ProgramData%\PharmaOfficine\Poste` (dossier de l'identité du poste ; jamais la racine, qui porte les données de l'API quand le PC serveur sert de poste) en modification aux utilisateurs authentifiés,
  puis s'arrête ; le compte standard ouvre ensuite la clé et termine l'autorisation. Demande d'élévation refusée : message, rien n'est enregistré.
  L'usage courant reste en compte standard. **Non vérifié** (demande d'élévation à accepter par une personne) : utilisation par le compte standard
  de la clé ainsi créée.

## Sécurité de la base et export protégé (lot « export », 2026-12-13, script 241 et script d'administrateur 245b)

**Menaces visées** : un employé, un voleur ou un intervenant tiers qui copie les données de l'officine (hors des usages de la pharmacie elle-même).

**Connexions à la base hors du logiciel.** Une tâche de fond de l'API relève `pg_stat_activity` toutes les 5 secondes. Une session est reconnue comme celle du logiciel par son **couple (pid, début de session)**
enregistré par l'API à l'ouverture de chacune de ses connexions (deux pools : `PharmaOfficine.Api` et `PharmaOfficine.Api.Ecart`), jamais par son seul nom ; une session au nom de l'API mais absente du registre est suspecte.
Les connexions ponctuelles de l'API (marqueur de démonstration, relevé des serveurs, contrôles du 2e serveur) portent `Tracodex.Api.<jeton>`, les sauvegardes et restaurations de l'API `Tracodex.Sauvegarde.<jeton>` (revue du 2026-12-16, point 5) : le jeton, tiré au hasard, n'existe que dans la mémoire de l'API ; il est lié à la première session qui le présente (pid et début) et expire s'il n'est pas vu dans les 10 minutes. Une telle session, sous le compte de l'API, n'est ni inscrite ni signalée ; le même nom repris par une autre session, un jeton inventé ou un nom sans jeton sont traités comme toute autre session. Les connexions de l'API de l'autre serveur (contrôle « deux principaux », relevé) sont reconnues au nom `Tracodex.Api…`, au compte de l'API **et** à l'adresse du 2e serveur déclaré (`SecondServeur:AutreServeur`, nom résolu au besoin). Les outils en ligne de commande `Tracodex.Outil.<commande>` (souvent lancés API arrêtée, nom non prouvable) sous le compte de l'API : ligne inscrite (`outil_tracodex = true`) et **alerte normale** (non urgente, contrôle interne) au titulaire. Sous un autre compte, superutilisateur compris, tout nom est traité comme toute autre session. Toute autre session : une ligne dans `connexion_base_externe` (une par session, jamais
supprimée), rattachée à l'intervention technique ouverte s'il y en a une, écriture au `journal_audit` (`connexion_base_externe`), et **une alerte urgente** au titulaire (e-mail et SMS, quelle que soit l'offre ; le SMS part
si un modem est réglé) ; non envoyée, elle est retentée au passage suivant. Délai de grâce de 3 secondes pour une session de l'API pas encore inscrite. Le registre n'oublie une session absente du relevé que si elle a été ouverte plus de 3 secondes avant le relevé : une connexion ouverte par le pool pendant le relevé reste reconnue (correctif de revue du 2026-12-13, fausse alerte possible sinon). Lignes à alerter et non vues lues par index partiels (script 241). La tâche est suspendue sur un serveur écarté et absente en démonstration.
Le titulaire marque la ligne « vue » (Administration › Sécurité de la base ; qui et quand sont gardés ; `connexion_base_externe_vue` au journal).

**Limites constatées ou assumées.** (1) Une connexion plus courte que l'intervalle de 5 secondes peut échapper au relevé. (2) Un administrateur Windows peut arrêter PostgreSQL et copier le dossier de la base : le relevé
ne le voit pas, c'est couvert par les traces Windows des interventions (outils, autre lot). (3) **Constat sur la base d'essai** : PostgreSQL ne montre au compte du logiciel (ni superutilisateur, ni `pg_read_all_stats`)
que le `pid` et le compte des sessions des autres comptes, pas l'application ni l'heure de début ni l'adresse. Le script d'administrateur **`database/init/officine/07_245b_connexions_visibles_sonde.sql`** (livré avec l'API, lancé par `creer_base_officine`, `mettre_a_jour_base_officine` et `basculer-pc-secours`, sinon à la main ; compte `postgres`, une fois par base, après une
restauration sur une base neuve aussi) crée `public.connexions_base_visibles()` (SECURITY DEFINER, `search_path` figé, aucun texte de requête, droit d'exécution au seul compte du logiciel ; retour `database/migration/officine/retour/245b_…_retour.sql`).
Sans lui, le relevé retombe sur la vue ordinaire (sessions du même compte seulement) et l'écran, la pastille de la barre d'état et le bandeau l'affichent (`VisibiliteComplete = false`). Le script 245b n'a pas été
passé ici (le compte de l'agent n'est pas superutilisateur) : seule la syntaxe du corps de la fonction a été validée, dans une transaction annulée. (4) La base du serveur patient (`Pharma.Patient`, chaîne propre) n'est pas relevée : **non vérifié** si elle est distincte.

**Contrôle de la séparation des rôles (F3).** Le relevé vérifie que les tables des journaux inaltérables n'appartiennent pas au compte du logiciel (ou à un rôle dont il est membre) et que leurs déclencheurs
d'immuabilité ne sont pas désactivés (`pg_trigger.tgenabled = 'D'`). Sinon : texte rouge dans Administration › Sécurité de la base › Contrôles et pastille rouge « Base : rôles non séparés » chez le titulaire, avec la marche
à suivre de `docs/mise-en-production.md` (« Séparation des rôles », script `111b`).

**Export protégé.** Tout export de données demande de nouveau le **mot de passe Tracodex** de l'employé connecté : `POST /api/auth/export/jeton` (corps : mot de passe, famille d'export) rend un jeton à usage unique,
valable 2 minutes, lié à l'employé, à sa session (`jti`) et à la famille d'export (famille connue seulement), conservé haché en mémoire. Les routes d'export le lisent dans l'en-tête `X-Jeton-Export` et répondent 403 sans lui,
avec le code `export.jeton_requis` ou `export.jeton_invalide` (champ `Permission` de la réponse d'erreur). Un mot de passe faux est compté et bloque comme à la connexion (5 refus), avec l'écriture
`mot_de_passe_actuel_refuse` ; au plus 30 jetons par employé et par heure. Journal : `export_jeton_delivre`, puis `export_donnees` (famille, route, paramètres de période ou de filtre, taille en octets, nombre de lignes du
fichier pour le CSV ; jamais de nom de patient ni de prescripteur : seulement s'il y avait un filtre) ou `export_refuse`. L'export qui se fait sur le poste (liste des patients à contacter d'un rappel de lot) demande le
jeton puis se **déclare** (`POST /api/auth/export/declaration`) avant d'écrire le fichier : le serveur ne peut pas l'empêcher, il en garde la trace. Au poste : fenêtre commune (`FenetreExportProtege`), l'erreur reste
dans la fenêtre, seul le mot de passe est à ressaisir.

**Inventaire des exports.**

| Export | Route | Droit exigé | Jeton de mot de passe | Journal | Limites |
| --- | --- | --- | --- | --- | --- |
| Registre des psychotropes (PDF, xlsx, CSV) | `GET /api/registre/export` | `psychotropes.registre` | Oui (`registre`) | `export_donnees` | 366 jours au plus (déjà en place) ; noms en clair au titulaire seul |
| Suivi par classe (xlsx) | `GET /api/psychotropes/classes/{code}/suivi?format=xlsx` | `rapports.ventes` (constaté dans le cas d'usage ; à vérifier si `psychotropes.registre` est voulu) | Oui, seulement pour le xlsx (`suivi_classe`) | `export_donnees` | 1 827 jours (5 ans) au plus, **à confirmer** ; l'affichage à l'écran n'est pas un export |
| Journal fiscal des ventes | `GET /api/surveillance/journal-fiscal/export` | Titulaire | Oui (`journal_fiscal`) | `export_journal_fiscal` + `export_donnees` | Aucune : export légal, **non restreint** |
| Rapports (ventes, marges…) | `GET /api/rapports/export` | `rapports.ventes` | Oui (`rapport`) | `export_donnees` | 366 jours au plus, **à confirmer** |
| Tableau de bord financier | `GET /api/pilotage/financier/export` | `rapports.marges` (voit les prix d'achat) et pack Finances | Oui (`pilotage_financier`) | `export_donnees` | 366 jours au plus, **à confirmer** |
| État d'inventaire complet | `GET /api/inventaire-complet/{id}/etat` | Titulaire | Oui (`inventaire_etat`) | `export_donnees` | Un inventaire à la fois |
| Contenances manquantes (CSV) | `GET /api/catalogue/contenances-manquantes/export` | `catalogue.creer` | Oui (`contenances`) | `export_donnees` | Aucune : bornée par le catalogue |
| Liste des patients à contacter (CSV, écrit par le poste) | Poste, déclaration `POST /api/auth/export/declaration` | Droit de l'écran Traçabilité | Oui (`rappel_lot`), déclaration avant écriture | `export_donnees` | Un lot de rappel |
| Clé de scellement du 2e serveur | `POST /api/admin/second-serveur/cle/exporter` | Titulaire | Mot de passe du titulaire déjà redemandé dans le corps (en place) | Journal très sensible (en place) | Laissé tel quel |
| Documents unitaires (ticket, facture, bon d'échange ou d'instance, reçu de crédit, bordereau Chifa PDF, rapport de clôture de caisse, rapport de bascule, bon de sortie du tiroir, formulaire SMS, étiquettes, PDF d'achats) | routes de leur écran | Droit de l'écran | **Non** (document d'une vente ou d'une pièce, pas un export de données) | Selon l'écran | Une pièce à la fois : **à confirmer** |
| PDF des données d'un patient (droit d'accès, loi 18-07, script 243) | `GET /api/patients/droits-personnes/{id}/donnees.pdf` | `patients.droits_personnes` | **Non** (document remis au patient pour UNE demande enregistrée, comme un document unitaire) | Journalisé à chaque édition | Une demande à la fois ; jeton de mot de passe **[À VÉRIFIER] par le titulaire** (relevé à la revue du 2026-12-13) |
| Extrait du carnet des opérations pour l'ANPDP (PDF, CSV ; script 253) | `POST /api/protection-donnees/carnet/extrait` | `protection.donnees` | Oui (`carnet`) | `export_donnees` + `carnet_extrait` (format, période, filtres, lignes, empreinte SHA-256) | Période obligatoire, 366 jours au plus ; 5 000 lignes en PDF, 100 000 en CSV ; sans les détails des actions |
| Rejets de la reprise de données (`rejets.csv`, PDF de reprise) | `/api/admin/reprise/…` | Super admin | **Non** (super admin hors base, réservé à la reprise) | Journal de la reprise | **à confirmer** |
| Sauvegarde / restauration | Aucune route de téléchargement | n/a | n/a | n/a | Constaté : aucune route ne renvoie une sauvegarde au poste |

Les valeurs « à confirmer » (366 jours, 1 827 jours, 30 jetons par heure et par employé, 2 minutes) sont des bornes raisonnables choisies sans décision du titulaire.

**Verrouillage d'inactivité.** Constat : le poste ferme la session après `DeconnexionMinutes` minutes sans activité (`MiseEnPage.razor`, réglé dans Administration › Caisse, 1 à 240 minutes, 0 = jamais) ; **non modifié**.
Question et recommandation au titulaire dans le rapport du lot.

## Chiffrement des sauvegardes (2026-12-13, script 251 et script central 138)

« Go chiffrement sauvegardes » du titulaire (2026-12-12) : sauvegardes seulement ; les colonnes de patients et le reste du lot 9 ne sont pas concernés.

- **Qui** : créer ou remplacer la clé de restauration, confirmer le rangement des copies, déposer ou récupérer la copie centrale, faire un essai de restauration : **titulaire seul** (création : mot de passe de connexion ressaisi, essais comptés). Voir l'état du chiffrement : droit `admin.sauvegardes`. Restaurer : super admin (inchangé) avec le fichier de clé et le secret du titulaire.
- **Clés** : le serveur garde la clé **publique** (table `cle_sauvegarde`, ajout seul, une clé en service, anciennes gardées) ; il ne peut pas relire les sauvegardes qu'il produit. La clé privée n'existe en clair qu'en mémoire, le temps d'une création, d'un essai, d'une restauration ou d'un déchiffrement par la console ; le secret saisi n'est jamais écrit (ni base, ni journal, ni fichier) ; le poste vide le champ après l'envoi.
- **Fichier de clé (.porest)** : clé privée chiffrée deux fois (mot de passe, code de secours), PBKDF2-SHA256 600 000 + AES-256-GCM, empreinte contrôlée à l'ouverture. Code de secours : 125 bits, montré une seule fois, imprimé sur une feuille qui ne porte ni la clé ni le fichier (vol de la feuille seule = rien à déchiffrer).
- **Copie centrale** : le fichier chiffré seulement (table centrale `cle_restauration_officine`, ajout seul, aucun droit direct, RLS) ; dépôt et lecture par fonctions `SECURITY DEFINER` qui revérifient le certificat de l'officine ; journal de sécurité du central (empreinte, jamais le contenu) ; 20 copies au plus par officine. Le central et l'éditeur n'ont ni le mot de passe ni le code : copie illisible pour eux.
- **Routes** : `/api/admin/sauvegardes/chiffrement` (lecture, `admin.sauvegardes`), `…/chiffrement/cle`, `…/copies-confirmees`, `…/central` (POST, GET), `…/essai` (titulaire) ; réponses contenant le fichier de clé ou le code de secours en `Cache-Control: no-store`. Central : `POST`/`GET /api/v1/cle-restauration` (certificat et jeton de l'officine, limitation « officine »).
- **Intégrité** : AES-GCM par blocs, en-tête authentifié, dernier bloc marqué : altération, troncature, ajout ou mauvaise clé refusés ; restauration et essai déchiffrent entièrement et contrôlent **avant** de restaurer ; la base en service n'est jamais touchée par un essai.
- **Baisse de sécurité** : aucune. Limites connues : sauvegardes antérieures à la clé, copie de sécurité avant restauration et script de dépannage `sauvegarde_pharmacie.ps1` en clair ; mot de passe ET code de secours perdus = sauvegardes chiffrées illisibles (avertissement accepté à la création).

## Lecture seule après l'essai (2026-12-12, script 240)

Sans code d'offre version 2 lié au serveur, après 30 jours d'essai, le serveur refuse lui-même toute écriture (403, permission
`offre.lecture_seule`), quel que soit le droit de l'employé. Restent permis : toute lecture (GET, export compris) et une **liste fermée**
d'écritures : `/api/auth` (connexion, déconnexion, mot de passe), `/api/offre` (saisie du code), `/api/super-admin` (assistance de
l'éditeur), `/api/admin/sauvegardes`, `/api/healthcheck`, `/api/vigie`, `/api/inter-serveurs`. Ni caisse, ni vente, ni stock, ni achats (seule exception : terminer une vente déjà ouverte, voir plus bas).
Liste figée par `tests/Pharma.Architecture.Tests/CodeOffreObligatoireTests.cs` ; aucun réglage ne la désactive. Une ligne
`offre_lecture_seule` au journal par fin d'essai. Retrait d'une relation par une ancienne officine légère : droit « stock.echanger »,
relation retrouvée au central par l'officine de la fiche (script central 131).

### Vente ouverte avant la lecture seule (2026-12-13, décision Q5)

Exception à la liste fermée, pour deux routes seulement : `POST /api/caisse/calculer` et `POST /api/caisse/encaisser` (chemins exacts). Elles
ne passent en lecture seule qu'avec un **jeton de vente ouverte** remis par le serveur au premier calcul d'un panier (hors lecture seule) :
protégé par Data Protection (non lisible, non modifiable par le poste), lié au poste, à l'employé et à la clé d'encaissement du panier (une
vente), émis avant le début de la lecture seule (premier constat du serveur) et depuis moins de **4 heures (valeur à confirmer par le
titulaire)**. Jeton absent, falsifié, expiré, émis après, d'un autre poste, d'un autre employé ou d'un autre panier : 403 `offre.lecture_seule`
avec un message précis. Toute autre écriture reste refusée, dont la mise en attente et la reprise d'une vente en attente. Limites : le début
de la lecture seule est constaté par processus ; les jetons ne valent pas sur le 2e serveur (autres clés de machine), le poste recalcule alors.
Tests : `CodeOffreObligatoireTests`, `JetonVenteOuverteTests`. Aucune baisse de sécurité hors cette exception décidée.

## Droits des patients (2026-12-13, script 243)

- Droit `patients.droits_personnes` (module Patients, **sensible**) : titulaire par défaut, délégable ; il ouvre l'écran Droits des patients et les
  routes `/api/patients/droits-personnes*` (liste, lecture, enregistrement, PDF des données, clôture, refus), sans donner celui de chercher un
  patient (`caisse.vendre` ou factures) : un employé délégué avec ce seul droit ne peut pas rechercher un patient.
- Le PDF d'accès contient **toutes** les données rattachées à la fiche : identité et Chifa, accords SMS, proches, ventes, ordonnances, restes,
  instances, demandes, crédit, avoirs, paiements, factures, registre des psychotropes, autres traces. **Exclus** : les dossiers Qarib
  (pseudonymes, sans lien avec une fiche) et le journal d'audit. Réponses en `Cache-Control: no-store` ; journal sans donnée personnelle.
- Table `demande_droit_personne` : ni suppression, ni vidage, demande close figée ; non synchronisée (reste à l'officine).
## Protection des données (2026-12-14, script 253)

- Droit `protection.donnees` (module Administration, **sensible**) : titulaire par défaut, délégable ; il ouvre Réglages › Protection des données
  (carnet des opérations, extrait pour l'ANPDP, inventaire des violations) et les routes `/api/protection-donnees/*`, revérifié par les cas d'usage.
- Réponses en `Cache-Control: no-store` ; l'extrait est un export protégé (mot de passe ressaisi) ; il ne contient pas les détails des actions.
- Tables `violation_donnees` et `violation_donnees_suivi` en ajout seul (ni modification, ni suppression, ni vidage) ; non synchronisées ;
  journal sans les descriptions saisies.

## Décisions du titulaire du 2026-11-29 : code d'une autre action, jetons révoqués, clé de l'offre

- **Code demandé pour une autre action (script central 065)** : le code de confirmation d'une action est refusé sur une autre (empreinte HMAC liée à l'action, clé en
  mémoire des écrans). La base note aussi **en clair l'action de la demande** (`code_second_facteur.action_code`, forme contrôlée, jamais le code ni son empreinte) et
  répond **`autre_action`** (au lieu de « faux ») quand l'action en cours diffère : code refusé, **essai compté** dans la limite de 5 (au 5e : code épuisé). L'étiquette
  d'action jointe à l'empreinte n'ouvre aucun droit : une étiquette mensongère donne une empreinte différente de celle gardée, donc « faux ». Pas de seconde empreinte (elle
  aurait révélé à la base qu'un code est « bon pour une autre action »). Le journal des accès note `code_faux` (objet `action:autre_action`), jamais le code.
- **Révocation des jetons à la déconnexion (script local 186)** : table `jeton_revoque` (identifiant aléatoire du jeton et fin de validité ; aucune donnée personnelle, jamais le
  jeton), durable au redémarrage et copiée sur le 2e serveur par la réplication (table ordinaire, jamais non journalisée). Cache mémoire court (5 s) ; jetons expirés purgés à
  chaque révocation. Limite connue : base illisible ou en lecture seule (2e serveur en veille) : la déconnexion réussit, l'erreur est notée au journal (une ligne par minute,
  sans identifiant de jeton) et seule la mémoire du serveur protège jusqu'au retour de la base ; le contrôle de l'état du compte, lui aussi en base, échoue dans les mêmes cas.
- **Droits propres de la clé de l'offre** : le descripteur de sécurité de la clé CNG « PharmaOfficine-Serveur » (SYSTEM et Administrateurs) peut recevoir, pour le **seul compte
  virtuel du service de l'API**, la lecture et l'usage (jamais l'écriture ni le changement des droits) : `Tracodex.Api.exe --autoriser-cle-serveur "<compte>"` (administrateur,
  idempotent, relu après écriture), seul ou avec `--creer-cle-serveur` ; retrait par `--retirer-cle-serveur`. Un groupe ou un compte large (Tout le monde, Utilisateurs,
  Utilisateurs authentifiés, Invités, Anonyme, Utilisateurs du domaine) est refusé ; SYSTEM et Administrateurs ne se retirent jamais. `passer-api-compte-service.ps1` l'appelle avant
  le changement de compte et le retire avec `-Annuler`. **Non essayé sur une vraie clé de machine ni sur TPM.**

## Droit sur les prix d'achat au central (2026-12-08, script central 107)

- Le masquage est fait **par la base** : les fonctions d'origine (`cloud_materiel_brut_*`) ne sont accordées à personne ; celles des écrans
  rendent `NULL` à la place du prix d'achat, de la marge et du total d'achat quand le compte n'a pas le droit (`cloud_materiel_voit_prix`,
  interne : éditeur actif avec la case). Les écrans cachent en plus les colonnes et les champs.
- Réglage : `cloud_ecran_prixachat_regler` (éditeur avec le droit, cible éditeur, code de confirmation, jamais le dernier) ; journalisé.

## Interventions et compte technicien au central (2026-12-08, script central 106)

- **Rôle `technicien`** : contrainte `ck_compte_distant_role` (éditeur, titulaire, technicien). Session vérifiée par `cloud_ecran_technicien` (42501 sinon) ; le technicien n'appelle que les trois fonctions `cloud_ecran_techinter_*` et **ne voit que les interventions qui lui sont affectées** (une autre : aucune ligne, ou « inconnu ») ; aucune fonction de l'éditeur ne lui répond (42501). Côté écrans : liste fermée (`/interventions`, `/actions/interventions/rapport`, écrans communs).
- **Aucun prix** n'est rendu au technicien (ni catalogue, ni commande, ni parc).
- Tables `materiel_intervention`, `materiel_intervention_suivi` : sécurité par ligne activée, **aucun droit direct** ; fonctions internes (`cloud_materiel_intervention_suivre`, `cloud_materiel_parc_libelle`, `cloud_materiel_rapport_refus`, `cloud_materiel_rapport_ecrire`, `cloud_ecran_technicien`) jamais accordées.
- **Code de confirmation réservé à l'action pour toute écriture de l'éditeur** ; contrôles de forme avant le code. **Rapport du technicien sans code** (décision par défaut annoncée : sa session a déjà le second facteur), limité à ses interventions prises en charge.
- `cloud_ecran_matinter_techniciens` rend le nom des comptes techniciens actifs (éditeur seulement) : exception ajoutée au test 031.
- Journaux : consultation d'une fiche, chaque décision et chaque refus (compte, identifiant de l'intervention, officine) ; **jamais la description, le contact, le rapport ni le numéro de série**.

## Parc installé et garanties au central (2026-12-08, script central 105)

- Table `materiel_parc` : sécurité par ligne activée, **aucun droit direct** ; le rôle des écrans n'appelle que les sept fonctions `cloud_ecran_matparc_*` (session de l'éditeur exigée, jamais PUBLIC). La fonction de calcul des fins de garantie n'est accordée à personne.
- **Code de confirmation réservé à l'action pour toute écriture** (ajout ou modification d'un matériel, mise en service, état) ; contrôles de forme faits avant le code (une saisie mal formée ne consomme pas le code).
- Journaux : consultation d'une fiche, chaque décision et chaque refus (compte, date, identifiant du matériel, officine) ; **jamais le numéro de série**, l'emplacement ni le nom du technicien.

## Référentiel des marques et modèles du matériel (2026-12-08, script central 104)

- Tables `materiel_marque`, `materiel_modele` : sécurité par ligne activée, **aucun droit direct** ; lues par `cloud_ecran_matref_marques` et `cloud_ecran_matref_modeles` (session `editeur`, `SECURITY DEFINER`, `search_path` fixé) ; écrites seulement par l'enregistrement d'un article (code de confirmation) ou par le déclencheur de la table des articles (fonction interne accordée à personne).
- Ajout d'une marque ou d'un modèle : journal des accès (compte, identifiant de l'objet).

## Commandes de matériel au central (2026-12-07, script central 103)

- Tables `materiel_commande`, `materiel_commande_ligne`, `materiel_commande_piece` : sécurité par ligne activée, **aucun droit direct** ; le rôle des écrans n'appelle que les treize fonctions `cloud_ecran_matcommande_*` (`SECURITY DEFINER`, `search_path` fixé), toutes réservées à une session `editeur`. La fonction interne de date d'étape n'est accordée à personne.
- **Code de confirmation réservé à l'action pour toute écriture**, sans exception (création, devis, ligne, formule, installation, étape, pièce, annulation).
- Journaux : création, étape franchie et annulation (compte, date, identifiant de la commande, officine) ; **jamais de prix, de marge, de montant ni le motif** d'annulation.
- Recherche d'officine : nom seulement, officines non résiliées, 20 résultats au plus.
- Prix d'achat et marges des commandes : lus par tout compte `editeur`, comme le catalogue ; le droit séparé reste prévu au lot 4.

## Service matériel au central (2026-12-07, script central 102)

- Tables `materiel_*` : sécurité par ligne activée, **aucun droit direct** ; le rôle des écrans (`pharma_cloud_ecrans`) n'appelle que les treize fonctions `cloud_ecran_materiel_*` (`SECURITY DEFINER`, `search_path` fixé), toutes réservées à une session `editeur`.
- Code de confirmation réservé à l'action pour toute écriture, sauf la note de suivi.
- Le contact d'un fournisseur (nom, fonction, téléphone, e-mail professionnels) n'est jamais écrit dans les journaux ; les journaux gardent l'événement et l'identifiant de l'objet.
- Prix d'achat et marges : lus par tout compte `editeur`. **Pas encore de droit séparé** : aucune fonction ne rend le catalogue sans les prix ; elle sera ajoutée avec le compte du technicien (lot 4) et la demande depuis le poste (lot 5).
