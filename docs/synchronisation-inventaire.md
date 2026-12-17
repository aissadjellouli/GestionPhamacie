# Synchronisation : inventaire des tables (lot S1)

> Lot S1 de [conception-synchronisation.md](conception-synchronisation.md) (GO « go S1 », 2026-11-16). Côté officine seulement : rien n'est envoyé.
> Source de vérité : la table `sync_table` (script `126_synchronisation_sortie.sql`). Ce tableau la recopie ; le test d'architecture
> `SynchronisationInventaireTests` échoue si une table du schéma public n'est pas classée par un script, ou si ce document ne suit pas le classement.
> En base, `sync_tables_non_classees()` liste les oubliées et `sync_definir_active(true)` refuse d'activer tant qu'il en reste.

## Sens

| Sens | Effet en S1 |
|---|---|
| **montante** | Déclencheur `zz_sync_sortie` (si la synchronisation est active) : chaque création, modification ou suppression inscrit une ligne minimisée dans `sync_sortie`, dans la même transaction. Le local fait foi. |
| **bidirectionnelle** | Comme montante (état montant) ; les ordres descendants (prix, réglages, commandes en brouillon, employés et droits : décision 3) seront appliqués par l'API locale au lot S5. |
| **descendante** | Référentiel diffusé par le serveur central (lot S5) ; aucune ligne de file. Aujourd'hui livré par les scripts ou l'import de nomenclature. |
| **jamais** | Ne quitte jamais l'officine. |

## Minimisation

- **Clé stable** : clé primaire de la table (constatée dans le catalogue PostgreSQL), valeurs jointes par `|` ; identité globale = (officine de l'en-tête du lot, table, clé).
- **Colonnes exclues** : retirées de la ligne avant inscription dans la file (jamais présentes dans `sync_sortie`).
- **Sous code** : la valeur (identifiant de patient) est remplacée par un code aléatoire stable `P-` + 24 caractères hexadécimaux ; pour la table `patient`, la clé elle-même devient le code. Les porteurs du registre reçoivent un code `R-…` (colonne ajoutée `porteur_code`) ; leur nom, adresse et pièce sont retirés.
- La correspondance personne ↔ code est dans `sync_pseudonyme` (classée **jamais**) ; pour un porteur, la clé locale est l'empreinte SHA-256 du nom et de la pièce normalisés (le nom n'y est pas recopié). Aucun chiffrement (lot 9 non lancé).

**Récapitulatif** : 265 tables — 95 montantes, 22 bidirectionnelles, 16 descendantes, 132 jamais envoyées (compté dans `sync_table` le 2026-12-16, plus les 4 tables du script 262 et celle du script 263 le 2026-12-17 ; `paiement_service` ajoutée, jamais, script 263 (paiement d'un service ponctuel, nom de la personne payée gardé dans l'officine) ; `parametre_personnel`, `personnel_membre`, `personnel_avance` et `personnel_versement` ajoutées, jamais, script 262 (paie et avances du personnel, données personnelles gardées dans l'officine) ; `parametre_traitement_chifa`, `traitement_defaut_produit` (clé `produit_id`) et `vente_traitement_chifa` (clé `vente_id, produit_id`) ajoutées, jamais, script 261 ; `fond_caisse_poste` (clé `poste`) et `comptage_ouverture_caisse` (clé `session_id, coupure`), jamais, par le script 260 (fond de caisse par poste et comptage d'ouverture, gardés dans l'officine) ; `cheque_impaye` (motif exclu) et `cheque_impaye_vente`, montantes, par le script 258 (chèque client revenu impayé), avec les n°, banque, date et tireur du chèque exclus de `paiement`, ainsi que le montant reçu en espèces (script 259) ; `mouvement_detail`, montante, et `produit_vente_detail`, jamais (clé `produit_id`), par le script 256 (vente au détail : mouvements d'unités des boîtes ouvertes envoyés au central comme les mouvements de stock, autorisation du titulaire gardée dans l'officine) ; `parametre_reception`, jamais, par le script 255 (durée minimale de péremption à la réception, réglage local du titulaire) ; `journal_destinataire`, `journal_destinataire_regle`, `violation_donnees` et `violation_donnees_suivi`, jamais, par le script 253 (destinataires du carnet et inventaire des violations de données, gardés dans l'officine) ; `journal_motif`, `journal_motif_regle`, `parametre_carnet` et `journal_audit_chaine`, jamais, par le script 252 (carnet des opérations, loi 25-11 : motifs, règles, chaînage du journal des actions, gardés dans l'officine) et colonnes `motif_code`, `motif_texte`, `poste` de `journal_audit` exclues de l'envoi ; `cle_sauvegarde` et `essai_restauration`, jamais, par le script 251 (chiffrement des sauvegardes : clé publique de restauration et essais trimestriels, gardés dans l'officine) ; `identite_reglementaire`, `psychotrope_risque_avere`, `produit_risque_avere_marque`, `edition_registre_legal`, `parametre_registre_legal`, `justification_ecart_psychotrope`, `depot_inventaire_psychotrope`, `decharge_psychotrope`, `service_fait_reception` et `signalement_dsp`, jamais, par le script 250 (registre des psychotropes conforme au décret 19-379, gardé dans l'officine) ; `parametre_droit_timbre` et `journal_droit_timbre`, jamais, par le script 247 (droit de timbre) ; `parametre_anonymisation` et `patient_anonymisation`, jamais, par le script 248 (patients inactifs) ; `parametre_ancienne_ordonnance`, `delivrance_ancienne_ordonnance` et `delivrance_ancienne_ordonnance_ligne`, jamais, par le script 233 (délivrance sur une ancienne ordonnance du patient, gardée dans l'officine) ; `reste_ordonnance_remise`, jamais, par le script 232 (boîtes rendues remises dans le reste à délivrer, gardées dans l'officine) ; `reste_ordonnance` et `reste_ordonnance_delivrance`, jamais, par le script 231 (reste d'ordonnance à délivrer, gardé dans l'officine) ; `vente_duree`, jamais, par le script 220 (durées de service à la caisse et motifs de mise en attente, gardés dans l'officine) ; `patient_qarib_evenement` et `patient_qarib_sel`, jamais, par le script 217 (Tracodex Qarib, journal des étapes pour les statistiques et sel local des empreintes) ; `patient_refus_reception_locale`, jamais, par le script 216 (Tracodex Qarib, ordonnances déclinées à la réception) ; `patient_stock_reserve`, jamais, par le script 215 (Tracodex Qarib, stock mis de côté pour une ordonnance) ; `patient_reglage` et `patient_cle`, montantes, et `patient_ordonnance_locale`, `patient_ordonnance_ouverture` et `patient_retrait_local`, jamais, par le script 212 (Tracodex Qarib, ordonnance et réservation) ; `vitrine_diffusion_locale`, jamais, par le script 209 (Tracodex Qarib, diffusion) ; `vitrine_publication`, `vitrine_horaire` (clé `jour, plage`) et `vitrine_exception` (note locale exclue), montantes, par le script 207 (Tracodex Qarib) ; `chifa_officine_lecture`, `chifa_officine_facture` et `chifa_officine_ligne`, jamais, par le script 206 ; `reseau_exception`, montante (clé `reseau`), par le script 192 ; `parametre_saison`, `saison`, `saison_correction` et `saison_famille_coefficient`, jamais, par le script 191 ; `jeton_revoque`, jamais, par le script 186 ; `bascule_rapport`, jamais, par le script 189 ; `rapport_reprise`, jamais, par le script 190 ; `region`, `daira` et `commune`, jamais, par le script 180 ; `reseau_adhesion`, montante (clé `cercle`), par le script 178 ; `activation_offre`, jamais, par le script 172 ; `taux_tva` et `taux_tva_categorie`, jamais, par le script 171 ; `remboursement_anticipe_pret`, montante, par le script 170 ; `poste_autorise` et `parametre_postes`, jamais, par le script 167 ; `bascule_decision`, jamais, par le script 166 ; `presence_poste`, jamais, par le script 165 ; `bascule_promotion` et `bascule_saut`, jamais, par le script 164 ; `serveur_ecarte`, jamais, par le script 163 ; `integrite_prise_acte`, montante, `compteur_ticket_saut` et `sync_declaration_epoque`, jamais, par le script 151, lot S6.5.4 ; `chifa_code_produit` et `produit_indication` passées de descendantes à montantes par le script 147 ; `commande_ordre_central`, jamais, par le script 146, lot S5.4 ; `sync_ordre_resultat`, montante, et `sync_ordre_recu`, jamais, par le script 145, lots S5.1 et S5.5 ; `compteur_ticket` passée de jamais à montante par le script 144, lot S4 ; `reglage_mutualise`, montante, par le script 141 ; `sync_journal_descendant` par le script 136 ; `sync_chargement` ajoutée par le script 129, lot S6 ; `sync_famille_colonne` par le script 130 ; `reglage_central`, descendante, par le script 131).

## Ce que reçoit le serveur central : vue d'ensemble (2026-11-17)

**En pratique aujourd'hui : rien.** La synchronisation est désactivée par défaut (`sync_parametre.active = false` : aucun déclencheur
posé, rien en file) ; l'hébergeur n'est pas choisi, il n'existe pas de vrai serveur central ; les essais de bout en bout ont été faits sur
des copies jetables, supprimées (`pharmacie_dev` et `pharmacie_test` : synchronisation inactive, 0 lot).

**Une fois activée** (détail table par table plus bas ; colonnes non nominatives restantes de chaque table : voir le schéma) :

| Famille | Exemples de tables | Ce qui part |
|---|---|---|
| Ventes et paiements | `vente`, `ligne_vente`, `paiement`, `annulation_vente`, `retour_client` | Montants, produits, dates, employé par son identifiant ; retirés : `remis_a_nom`, `pour_nom`, `chifa_qr` |
| Journal fiscal et intégrité | `journal_vente`, `cloture_fiscale`, `sceau_integrite`, `verification_integrite` | Tel quel : rangs, empreintes, sceaux |
| Patients | `patient`, `credit_*`, `demande_patient` | **Sous code `P-…`** ; retirés : nom, prénom, date de naissance, téléphone, n° d'assuré, courriel |
| Registre des psychotropes | `registre_psychotrope`, `journal_registre_psychotrope`, `forcage_alerte_psychotrope` | Porteur **sous code `R-…`** ; retirés : nom, adresse, pièce |
| Chifa | `bordereau`, `bordereau_vente`, `regularisation_part_organisme` | Montants et états, sous code |
| Stock et traçabilité | `lot`, `boite`, `boite_evenement`, `mouvement_stock`, `inventaire` | Tel quel |
| Caisse et trésorerie | `session_caisse`, `comptage_caisse`, `mouvement_tresorerie`, `pret_bancaire` | Montants ; banque et références **non par défaut** (famille `banque`) |
| Achats et fournisseurs | `reception`, `commande_fournisseur`, `fournisseur`, `retour_fournisseur` | Raison sociale, soldes ; coordonnées **oui par défaut** (famille `fournisseurs`) |
| Factures clients | `facture_client`, `client_facture` | Raison sociale et identifiants d'entreprise ; retirés : destinataire, contenu ; adresse **non par défaut** (famille `clients_factures`) |
| Réglages | `parametre_*`, `motif_reglable`, `remise_automatique`, `produit` | Tel quel |
| Employés et droits | `utilisateur`, `role`, `role_permission` | Identifiant et rôle ; nom et identifiant de connexion **non par défaut** (famille `employes`) ; **jamais** : mots de passe, PIN, codes comptoir |
| Pharmacie | `pharmacie` | Nom, NIF, adresse… **oui par défaut** (famille `pharmacie`) |

- **Textes libres** (motifs, commentaires, `journal_audit.details`…) : filtrés avant envoi (`[COURRIEL]`, `[TÉL]`, `[N°]`, nom d'un patient →
  son code `P-…`, nom d'un porteur → `[NOM]`), ou non envoyés du tout (`sync_parametre.textes_libres = 'retires'`) ; limite : un nom mal
  orthographié ou inconnu de la base n'est pas repéré.
- **Jamais envoyés** : `sync_pseudonyme` (correspondance code ↔ personne), clé de scellement, ordonnances et GED, médecins (sauf option
  `sync_parametre.envoyer_medecins`), mots de passe et identifiants SMTP.
- **Familles nominatives** (`employes`, `pharmacie`, `fournisseurs`, `banque`, `clients_factures`, `courriel_commandes`) : réglées au
  serveur central par officine, le réglage descend, l'officine retire elle-même les colonnes avant envoi (§ suivant).
- **Cadre légal** : des données sous code restent des données personnelles (loi 18-07) : [chiffrement-data.md](chiffrement-data.md) § 12.

## Familles de données nominatives (script 130, 2026-11-16)

Réglées **au serveur central** (case à cocher globale + surcharge par officine, script central `004`) ; le réglage **descend** par la synchronisation dans la table locale `reglage_central` (script 131, voie descendante : réponse au dépôt d'un lot et échange léger à chaque passage), seule source lue par l'API locale (aucun appel au serveur central pour l'obtenir ; central en panne : dernière version reçue), affichée en lecture seule dans « Admin › Synchronisation › Réglages » ; l'officine **retire avant envoi** les colonnes d'une famille non autorisée (à la constitution des lots : une ligne déjà en file est filtrée elle aussi ; un lot non accusé est reformé). Réglage jamais reçu : **aucune** famille envoyée. Le serveur central efface à la réception toute colonne d'une famille non autorisée (double sécurité). Liste commune : `sync_famille_colonne` (officine), `cloud_famille_colonne` (central), `Pharma.Shared.FamillesNominativesSync` (test `FamillesNominativesTests`).

| Famille | Colonnes | Défaut (titulaire) | Ce qui part si décochée |
|---|---|---|---|
| `employes` | `utilisateur.nom_complet`, `utilisateur.identifiant` | **Non** | Le code (`utilisateur.id`, identifiant local opaque, déjà la clé de la ligne au central), le rôle (`role_id`) et les autres colonnes non nominatives. Les autres tables ne désignent le personnel que par cet id (`utilisateur_id`, `traitee_par`…). |
| `pharmacie` | `pharmacie.titulaire`, `.adresse`, `.telephone`, `parametre_notification.smtp_expediteur` ; **script 133** : `pharmacie.nom`, `.nif`, `.nis`, `.rc`, `.article_imposition` | Oui | N° Chifa (`chifa_officine`), langue ; **script 178** : localisation pour le réseau d'officines (`wilaya_code`, `commune`, `latitude`, `longitude` : lieu de l'officine, aucune donnée de personne). |
| `fournisseurs` | `fournisseur.telephone`, `fournisseur.email`, `fournisseur.adresse` | Oui | Raison sociale, `nif`, `rc`, soldes et délais. |
| `courriel_commandes` | `commande_fournisseur.envoyee_email_a` | Oui | La date d'envoi (`envoyee_email_le`). |
| `banque` (scripts 133 et 135) | `compte_tresorerie.numero_compte`, `.banque`, `pret_bancaire.preteur`, `.reference`, `reglement_fournisseur.banque`, `.reference`, `paiement_effet.reference`, `remise_cheques.reference` | **Non** | Nom du compte, montants, dates. |
| `clients_factures` (script 133) | `client_facture.adresse` | **Non** | Raison sociale, `nif`, `rc`, `nis`, `article_imposition` du client (identifiants d'entreprise, pas des coordonnées). |

Décision du titulaire (2026-11-16, « ok proposition familles ») : `parametre_formulaire_sms.texte` (modèle de message) reste **toujours envoyé**. Décision « ok banque » (2026-11-16) : la famille `banque` couvre aussi la banque et les références des règlements, effets, remises de chèques et prêts (script 135) ; vérifié : aucune n'est dans la clé de sa table (clé = `id`) ni utilisée par le serveur central pour une jointure ou un contrôle. `correspondance_echeancier_preteur.preteur` **n'est pas** ajoutée : c'est la clé de sa ligne (la retirer rendrait la ligne non identifiable au serveur central). Restent hors familles : identifiants fiscaux des fournisseurs et des clients facturés, `client_facture.raison_sociale`. `utilisateur.telephone` et `utilisateur.email` sont déjà exclus (script 126). Textes libres : filtrés (script 127).

**Points [À VÉRIFIER] / [DÉCISION]** relevés pendant l'inventaire :
- Champs de texte libre envoyés (motifs, commentaires, messages d'alerte, `chifa_ecart_detail`…) : **décision du titulaire (script 127)** : listés dans `sync_table.colonnes_texte` et **filtrés** avant envoi (courriel → `[COURRIEL]`, téléphone → `[TÉL]`, suite de 9 chiffres et plus → `[N°]`, nom ou prénom d'un patient → son code `P-…`, ou `[NOM]` s'il est porté par plusieurs patients, nom d'un porteur du registre → `[NOM]`) ; option `sync_parametre.textes_libres = 'retires'` pour ne pas les envoyer du tout (valeur nulle). Limite : un nom inconnu de la base ou mal orthographié n'est pas repéré. `journal_audit.details`, `forcage_alerte_psychotrope.messages`, `facture_client_version.contenu` et `demande_patient.sms_erreur` sont déjà exclus par prudence.
- `journal_registre_psychotrope` est chaîné : les colonnes du porteur étant retirées, le serveur central **ne pourra pas recalculer** l'empreinte de ces lignes (§ 5 de la conception) ; il pourra contrôler la continuité des rangs et conserver les empreintes reçues, la vérification complète restant dans l'officine. **Validé par le titulaire le 2026-11-16 ; réalisé au lot S4 (2026-11-17, conception § 22).**
- `medecin` classée jamais par défaut ; **option du titulaire** `sync_parametre.envoyer_medecins` (script 127, défaut non) : activée, nom, spécialité et wilaya sont envoyés (téléphone, adresse, courriel, n° d'ordre et code prestataire retirés) ; les ordonnances restent dans l'officine ; les médecins déjà enregistrés partent avec le prochain chargement complet (lot S6, « Recharger toutes les données ») ; `catalogue_grossiste` montante (volume à mesurer) ; référentiels descendants : diffusion à concevoir au lot S5.
- Le schéma `import` (tables de reprise) n'est pas synchronisé.

## Inventaire

| Table | Sens | Clé stable | Colonnes exclues | Sous code | Remarque |
|---|---|---|---|---|---|
| `activation_offre` | jamais | id | - | - | Script 172 : activations de l'offre signées par l'éditeur (copiées sur le 2e serveur par la réplication, jamais au central) |
| `commune` | jamais | id | - | - | Script 180 : référentiel des communes, livré par les scripts (identique dans chaque officine) |
| `jeton_revoque` | jamais | jti | - | - | Script 186 : jetons de connexion révoqués par la déconnexion (identifiant du jeton et fin de validité seulement ; copiés sur le 2e serveur par la réplication, jamais au central) |
| `daira` | jamais | id | - | - | Script 180 : référentiel des daïras, livré par les scripts |
| `intervention_technique` | jamais | id | - | - | Script 241 : compte Windows « intervention » temporaire ouvert pour un tiers (réparateur), fermeture et rapport remis au titulaire ; jamais effacée, jamais envoyée |
| `connexion_base_externe` | jamais | id | - | - | Script 241 : session PostgreSQL ouverte sur la base par autre chose que l'API, relevée par l'API, alerte au titulaire ; jamais effacée, jamais envoyée |
| `demande_droit_personne` | jamais | id | - | - | Script 243 : demandes d'accès et de rectification des patients (loi 18-07, art. 35), propres à l'officine (identité vérifiée, échéance, issue) |
| `parametre_droit_timbre` | jamais | id | - | - | Script 247 : choix du titulaire pour le droit de timbre (NULL = valeur de l'éditeur, reçue par `reglage_central`) |
| `identite_reglementaire` | jamais | id | - | - | Script 250 : n° d'agrément de l'officine et d'inscription à l'Ordre du titulaire (décret 21-196, art. 9), saisis dans l'officine |
| `psychotrope_risque_avere` | jamais | code | - | - | Script 250 : liste des psychotropes à risque avéré de l'arrêté interministériel du 11/08/2021 (référentiel livré par le script) |
| `produit_vente_detail` | jamais | produit_id | - | - | Script 256 : produits autorisés par le titulaire à la vente au détail (à l'unité) |
| `fond_caisse_poste` | jamais | poste | - | - | Script 260 : fond de caisse réglé par le titulaire pour un poste (remplace le fond général à l'ouverture) |
| `comptage_ouverture_caisse` | jamais | session_id, coupure | - | - | Script 260 : fond compté par coupure à l'ouverture de la caisse (facultatif) |
| `parametre_traitement_chifa` | jamais | id | - | - | Script 261 : durée du traitement proposée par défaut dans une vente Chifa |
| `traitement_defaut_produit` | jamais | produit_id | - | - | Script 261 : durée et posologie proposées pour un produit dans une vente Chifa |
| `vente_traitement_chifa` | jamais | vente_id, produit_id | - | - | Script 261 : durée et posologie retenues pour un produit d'une vente CNAS ou CASNOS (prescription, gardée à l'officine) |
| `parametre_personnel` | jamais | id | - | - | Script 262 : plafond général des avances du personnel (% du salaire net) |
| `personnel_membre` | jamais | id | - | - | Script 262 : membres du personnel et salaires nets (données personnelles, gardées à l'officine) |
| `personnel_avance` | jamais | id | - | - | Script 262 : avances au personnel ; la sortie du tiroir ou de la trésorerie part au central sans nom ni note |
| `personnel_versement` | jamais | id | - | - | Script 262 : salaires versés, avances retenues et reportées |
| `paiement_service` | jamais | id | - | - | Script 263 : paiements de services ponctuels (ménage, livraison…) ; la sortie du tiroir ou de la trésorerie part au central sans nom ni note |
| `produit_risque_avere_marque` | jamais | produit_id | - | - | Script 250 : choix du titulaire (marqué ou retiré, motif) |
| `edition_registre_legal` | jamais | id | - | - | Script 250 : éditions légales du registre (art. 32), ajout seul, empreinte SHA-256 |
| `parametre_registre_legal` | jamais | id | - | - | Script 250 : date de départ des rappels, récapitulatif mensuel des échanges |
| `cle_sauvegarde` | jamais | id | - | - | Script 251 : clé PUBLIQUE de restauration des sauvegardes (la clé privée reste au titulaire) |
| `essai_restauration` | jamais | id | - | - | Script 251 : essais de restauration trimestriels (qui, quand, fichier, résultat) |
| `journal_motif` | jamais | code | - | - | Script 252 : motifs du carnet des opérations (loi 18-07 art. 41 bis 3), référentiel livré par le script |
| `journal_motif_regle` | jamais | cle | - | - | Script 252 : règles de déduction du motif d'une action du journal |
| `parametre_carnet` | jamais | id | - | - | Script 252 : début du chaînage du journal des actions |
| `journal_audit_chaine` | jamais | rang | - | - | Script 252 : chaînage SHA-256 du journal des actions, ajout seul |
| `journal_destinataire` | jamais | code | - | - | Script 253 : destinataires du carnet (interne, central, organisme, confrère, patient, ANPDP) |
| `journal_destinataire_regle` | jamais | cle | - | - | Script 253 : règles de déduction du destinataire d'une action |
| `violation_donnees` | jamais | id | - | - | Script 253 : inventaire des violations de données, ajout seul |
| `violation_donnees_suivi` | jamais | id | - | - | Script 253 : suites d'une violation (notification ANPDP, information, mesures, clôture), ajout seul |
| `justification_ecart_psychotrope` | jamais | ligne_inventaire_id | - | - | Script 250 : justification d'un écart d'inventaire (art. 36), ajout seul |
| `depot_inventaire_psychotrope` | jamais | annee, trimestre | - | - | Script 250 : date du dépôt de l'inventaire trimestriel à la commission de wilaya (art. 35) |
| `decharge_psychotrope` | jamais | echange_id | - | - | Script 250 : n° DEC-AAAA-NNNN de la décharge d'un échange (art. 29), date de signature |
| `service_fait_reception` | jamais | reception_id | - | - | Script 250 : contrôle de la réception de psychotropes (art. 11), ajout seul |
| `signalement_dsp` | jamais | id | - | - | Script 250 : ordonnance non conforme signalée aux services de santé (loi 23-05, art. 5 bis 7) ; reste dans l'officine |
| `journal_droit_timbre` | jamais | id | - | - | Script 247 : journal chaîné des droits de timbre (ticket ou facture payé en espèces), en ajout seul, gardé dans l'officine [À VÉRIFIER : remontée au central] |
| `parametre_anonymisation` | jamais | id | - | - | Script 248 : réglage de l'anonymisation des patients inactifs (désactivée par défaut) |
| `patient_anonymisation` | jamais | patient_id | - | - | Script 248 : trace des fiches patient anonymisées (date, années d'inactivité), en ajout seul |
| `region` | jamais | code | - | - | Script 180 : régions du réseau d'officines, livrées par les scripts |
| `alerte` | montante | id | - | - | |
| `alerte_surveillance` | montante | id | - | - | |
| `annulation_registre` | montante | id | - | - | |
| `annulation_vente` | montante | id | - | - | |
| `avoir_mouvement` | montante | id | - | patient_id | |
| `boite` | montante | id | - | - | |
| `boite_evenement` | montante | id | - | patient_id | |
| `bordereau` | montante | id | - | - | |
| `bordereau_vente` | montante | id | - | - | |
| `campagne_inventaire` | montante | id | - | - | |
| `cheque_impaye` | montante | id | motif | patient_id | Script 258 : chèque client revenu impayé |
| `cheque_impaye_vente` | montante | id | - | - | Script 258 : ventes auxquelles l'impayé est rattaché |
| `campagne_inventaire_ligne` | montante | campagne_id, lot_id | - | - | |
| `catalogue_grossiste` | montante | fournisseur_id, produit_id | - | - | |
| `client_facture` | montante | id | telephone, email | - | |
| `cloture_fiscale` | montante | id | - | - | |
| `comptage_caisse` | montante | session_id, coupure | - | - | |
| `comptage_intermediaire` | montante | id | - | - | |
| `comptage_reception` | montante | id | - | - | |
| `comptage_reception_ligne` | montante | id | - | - | |
| `compte_carte_periode` | montante | id | - | - | |
| `compte_tresorerie` | montante | id | - | - | |
| `compteur_ticket` | montante | id | - | - | Compteur des tickets : continuité « T- » vérifiée au serveur central (lot S4, script 144 ; jamais envoyée avant) |
| `connexion_employe` | montante | id | - | - | |
| `correction_lot` | montante | id | - | - | |
| `correspondance_echeancier` | montante | compte_id | - | - | |
| `correspondance_echeancier_preteur` | montante | preteur | - | - | |
| `credit_imputation` | montante | id | - | - | |
| `credit_mouvement` | montante | id | - | patient_id | |
| `credit_ouverture` | montante | patient_id | - | patient_id | |
| `demande_patient` | montante | id | sms_erreur | patient_id | |
| `ecart_caisse_vu` | montante | session_id | - | - | |
| `echeance_pret` | montante | id | - | - | |
| `emplacement` | montante | id | - | - | |
| `evenement_caisse` | montante | id | - | - | |
| `facture_client` | montante | id | destinataire_nom, destinataire_infos | patient_id | |
| `facture_client_ligne` | montante | id | - | - | |
| `facture_client_version` | montante | facture_id, version | contenu | - | Contenu figé retiré (nom du destinataire) |
| `forcage_alerte_psychotrope` | montante | id | messages | patient_id | |
| `fournisseur` | montante | id | - | - | |
| `fournisseur_mouvement` | montante | id | - | - | |
| `inventaire` | montante | id | - | - | |
| `journal_audit` | montante | id | details, motif_code, motif_texte, poste | - | Détails libres retirés (peuvent contenir des données personnelles) ; motif, motif saisi et poste du carnet des opérations gardés dans l'officine (script 252) |
| `journal_registre_psychotrope` | montante | id | porteur_nom, porteur_adresse, porteur_piece | patient_id, porteur_code | Journal chaîné : colonnes du porteur retirées, le serveur central ne peut pas recalculer l'empreinte (lot S4) |
| `journal_sauvegarde` | montante | id | - | - | |
| `journal_vente` | montante | id | - | - | Journal chaîné, envoyé avec rang et empreinte |
| `ligne_inventaire` | montante | id | - | - | |
| `ligne_retour_fournisseur` | montante | id | - | - | |
| `ligne_vente` | montante | id | - | - | |
| `lot` | montante | id | - | - | |
| `mouvement_detail` | montante | id | - | - | Script 256 : mouvements d'unités des boîtes ouvertes (ouverture, vente, annulation, retour) ; script 257 : inventaire, périmé, cassé et boîte identifiée (`boite_id`), colonnes envoyées au central |
| `mouvement_stock` | montante | id | - | - | |
| `mouvement_tiroir` | montante | id | - | - | |
| `mouvement_tresorerie` | montante | id | - | - | |
| `paiement` | montante | id | cle_idempotence, cheque_numero, cheque_banque, cheque_date, cheque_tireur, montant_recu | patient_id | Scripts 258 et 259 : détails du chèque et montant reçu gardés à l'officine |
| `paiement_echeance_pret` | montante | id | - | - | |
| `paiement_effet` | montante | id | - | - | |
| `patient` | montante | id | nom, prenom, date_naissance, telephone, num_assure, email | id, assure_principal_id | Pseudonyme : le code remplace l'identifiant |
| `patient_cle` | montante | cle_id | - | - | Script 212 : Tracodex Qarib (ordonnance et réservation), clé PUBLIQUE de l'officine (ECDH P-256, identifiant dérivé de la clé) ; la clé privée n'est jamais en base ; le central la diffuse à la vitrine |
| `patient_reglage` | montante | id | - | - | Script 212 : Tracodex Qarib (ordonnance et réservation), interrupteur local, validité d'une réservation, accord du titulaire sur la charte ; le central lit le niveau d'adhésion |
| `pharmacie` | montante | id | - | - | colonnes `wilaya_code`, `commune` ajoutées par le script 178, `commune_id` par le 180 ; `latitude`, `longitude` retirées par le 181 (miroir `002` régénéré, central 048) |
| `pret_bancaire` | montante | id | - | - | |
| `reception` | montante | id | - | - | |
| `reception_ligne` | montante | id | - | - | |
| `registre_psychotrope` | montante | id | porteur_nom, porteur_adresse, porteur_piece, valideur_id | patient_id, porteur_code | `valideur_id` (script 210, valideur d'une délivrance sans image d'ordonnance) ne part pas : le miroir central n'a pas la colonne. À VÉRIFIER |
| `reglement_facture` | montante | reglement_id, reception_id | - | - | |
| `reglement_facture_client` | montante | mouvement_id, facture_id | - | - | |
| `reglement_fournisseur` | montante | id | - | - | |
| `regularisation_part_organisme` | montante | id | - | - | |
| `remboursement_anticipe_pret` | montante | id | - | - | Script 170 : remboursement anticipé d'un prêt (capital, frais) |
| `remboursement_titulaire` | montante | id | - | - | |
| `remise_cheque_paiement` | montante | remise_id, paiement_id | - | - | |
| `remise_cheques` | montante | id | - | - | |
| `reseau_adhesion` | montante | cercle | - | - | Script 178 : réseau d'officines, adhésion à chaque cercle et restrictions du partage du stock (le central les applique avant de répondre à une autre officine) Script 239 : colonne `voir_tout_stock` (liste du stock ouverte au groupe du titulaire ; le central la copie dans `reseau_cercle`, script central 130). |
| `reseau_exception` | montante | reseau | - | - | Script 192 : exception de réglage d'UN réseau (par défaut ou d'entraide) au réglage de sa catégorie ; valeur vide = comme la catégorie ; le central applique l'exception du réseau concerné (script central 066) |
| `retour_client` | montante | id | - | - | colonnes `chifa_corrige_le`, `chifa_corrige_par` ajoutées par le script 155 (miroir `002` à repasser) |
| `retour_client_ligne` | montante | id | - | - | colonne `montant_organisme` ajoutée par le script 155 (miroir `002` à repasser) |
| `retour_fournisseur` | montante | id | - | - | |
| `rupture_grossiste` | montante | id | - | - | |
| `sceau_integrite` | montante | id | - | - | Sceaux recopiés tels quels ; la clé ne part jamais |
| `session_caisse` | montante | id | - | - | |
| `sync_ordre_resultat` | montante | ordre_id | - | - | Résultat des ordres du serveur central (état, motif filtré, date), script 145 |
| `chifa_code_produit` | montante | code | - | - | Code CHIFA associé à un produit dans l'officine (n° de produit local), script 147 |
| `produit_indication` | montante | produit_id, indication_id | - | - | Indications associées à un produit dans l'officine (n° de produit local), script 147 |
| `integrite_prise_acte` | montante | id | - | - | Prise d'acte du titulaire d'une restauration constatée par le serveur central (cause filtrée), script 151 |
| `utilisation_financement` | montante | id | - | - | |
| `vente` | montante | id | remis_a_nom, pour_nom, chifa_qr | patient_id, remis_a_patient_id, pour_patient_id | |
| `vente_chifa_facture_conflit` | montante | vente_id | - | - | |
| `verification_integrite` | montante | id | - | - | Avec la fin de chaîne constatée (`dernier_rang`, `dernier_hash`, script 144) : vérification croisée au serveur central |
| `verification_serialisation` | montante | id | - | - | |
| `versement_bordereau` | montante | id | - | - | |
| `vitrine_diffusion_locale` | jamais | id | - | - | Script 209 : Tracodex Qarib, dernière diffusion reçue du serveur central (adresse officielle, option QR des tickets, textes, identifiant public) ; propre au poste, gardée pour imprimer sans le central |
| `vitrine_exception` | montante | id | note | - | Script 207 : Tracodex Qarib, fermetures et horaires particuliers ; la note locale ne part jamais |
| `vitrine_horaire` | montante | jour, plage | - | - | Script 207 : Tracodex Qarib, horaires publics de la semaine type |
| `vitrine_publication` | montante | id | - | - | Script 207 : Tracodex Qarib, fiche publique, jours fériés et accord du titulaire ; le central seul décide de la publication (script central 080) |
| `reglage_mutualise` | montante | nom_table | modele | - | État de la mutualisation des réglages par table (mode, version appliquée, rejet) ; la valeur du modèle reçue ne repart pas ; texte libre `motif_rejet` filtré, script 141 |
| `commande_fournisseur` | bidirectionnelle | id | - | - | Commande en brouillon préparée à distance |
| `ligne_commande` | bidirectionnelle | id | - | - | |
| `motif_reglable` | bidirectionnelle | id | - | - | |
| `parametre_alerte` | bidirectionnelle | id | - | - | |
| `parametre_caisse` | bidirectionnelle | id | - | - | |
| `parametre_fiscal` | bidirectionnelle | id | - | - | |
| `parametre_formulaire_sms` | bidirectionnelle | id | - | - | |
| `parametre_inventaire` | bidirectionnelle | id | - | - | |
| `parametre_notification` | bidirectionnelle | id | smtp_identifiant, smtp_mot_de_passe | - | Jamais le compte de messagerie |
| `parametre_rapport` | bidirectionnelle | id | - | - | |
| `parametre_sauvegarde` | bidirectionnelle | id | - | - | |
| `parametre_serialisation` | bidirectionnelle | id | - | - | |
| `parametre_substitution` | bidirectionnelle | id | - | - | |
| `parametre_surveillance` | bidirectionnelle | id | - | - | |
| `parametre_tracabilite` | bidirectionnelle | id | - | - | |
| `produit` | bidirectionnelle | id | - | - | Prix et marges |
| `regle_alerte_psychotrope` | bidirectionnelle | code | - | - | |
| `remise_automatique` | bidirectionnelle | id | - | - | |
| `role` | bidirectionnelle | id | - | - | |
| `role_permission` | bidirectionnelle | role_id, permission_code | - | - | |
| `substitution_liste_blanche` | bidirectionnelle | produit_id, remplacant_id | - | - | |
| `utilisateur` | bidirectionnelle | id | mot_de_passe_hash, pin_hash, code_comptoir_essais, code_comptoir_bloque_jusqu, telephone, email, jetons_revoques_le | - | Jamais de mot de passe ni de code comptoir ; nom et identifiant : famille `employes` (défaut non) |
| `categorie_produit` | descendante | code | - | - | |
| `centre_payeur` | descendante | id | - | - | |
| `classe_suivie` | descendante | code | - | - | |
| `classe_suivie_dci` | descendante | classe_code, dci_id | - | - | |
| `dci` | descendante | id | - | - | |
| `indication` | descendante | id | - | - | |
| `laboratoire` | descendante | id | - | - | |
| `nomenclature_produit` | descendante | id | - | - | |
| `nomenclature_version` | descendante | id | - | - | |
| `organisme` | descendante | id | - | - | |
| `parametre_gs1_ai` | descendante | code | - | - | |
| `substance_surveillee` | descendante | motif | - | - | |
| `taux_tva` | jamais | id | - | - | Script 171 : liste des taux de TVA de l'officine (réglage local) |
| `taux_tva_categorie` | jamais | id | - | - | Script 171 : taux de TVA par défaut des catégories (réglage local) |
| `type_prestation` | descendante | id | - | - | |
| `wilaya` | descendante | code | - | - | |
| `zone_psychotrope_wilaya` | descendante | wilaya | - | - | |
| `reglage_central` | descendante | cle | - | - | Réglages décidés au serveur central (familles nominatives), voie descendante, script 131 |
| `alerte_non_envoyee` | jamais | id | - | - | Technique, local |
| `bascule_decision` | jamais | id | - | - | Décisions de promotion automatique du 2e serveur, script 166 |
| `bascule_rapport` | jamais | id | - | - | Rapports de bascule du 2e serveur (une ligne par promotion), script 189 |
| `bascule_promotion` | jamais | id | - | - | Promotions notées : saut des compteurs fait une seule fois par timeline, script 164 |
| `bascule_saut` | jamais | id | - | - | Sauts de compteurs faits à une promotion (ancienne et nouvelle valeur), script 164 |
| `chaine_integrite` | jamais | journal | - | - | Registre technique local |
| `commande_ordre_central` | jamais | commande_id | - | - | Lien commande / ordre du serveur central (local), script 146 |
| `compteur_ticket_saut` | jamais | id | - | - | Plages de n° de tickets sautées après un retour en arrière (preuve locale), script 151 |
| `destinataire_notification` | jamais | id | - | - | Coordonnées personnelles |
| `facture_compteur` | jamais | type, annee | - | - | Compteur local |
| `historique_chifa` | jamais | id | - | - | Reprise : nom et n° d'assuré en clair |
| `nomenclature_cnas` | jamais | code | - | - | Liste des médicaments de la CNAS et indicateurs de majoration validés dans l'officine, script 203 |
| `chifa_officine_lecture` | jamais | id | - | - | Lectures d'une copie de STOCK.mdb de CHIFA-Officine (qui, quand, fichier, empreinte), script 206 |
| `chifa_officine_facture` | jamais | num_facture | - | - | Factures signées de CHIFA-Officine lues dans l'officine et leur exclusion du traitement, script 206 |
| `chifa_officine_ligne` | jamais | num_facture, rang | - | - | Lignes des factures signées de CHIFA-Officine, script 206 |
| `import_catalogue_grossiste` | jamais | id | - | - | Journal d'import local |
| `integrite_essai` | jamais | id | - | - | Table d'essai interne |
| `medecin` | jamais | id | - | - | Coordonnées des prescripteurs : aucun usage central identifié |
| `message_sortant` | jamais | id | - | - | Contenu et adresse des SMS et courriels |
| `offre_essai` | jamais | id | - | - | Script 240 : début de la période d'essai sans code d'offre lié au serveur (une ligne, jamais modifiée) |
| `ordonnance` | jamais | id | - | - | Ordonnances et images scannées restent dans l'officine (décision 2) |
| `panier_attente` | jamais | id | - | - | Transitoire |
| `vente_duree` | jamais | vente_id | - | - | Script 220 : durées de service à la caisse (début de la vente, attente cumulée, motif de mise en attente) ; restent dans l'officine |
| `confrere` | jamais | id | - | - | Script 222 : échanges entre officines, fiches des confrères (équipés de Tracodex ou non) ; restent dans l'officine |
| `parametre_echange` | jamais | id | - | - | Script 222 : réglages des échanges (psychotropes échangeables, valeur proposée, grossiste technique) |
| `echange_officine` | jamais | id | - | - | Script 222 : échanges donnés ou reçus d'un confrère (les mouvements de stock et le registre des psychotropes suivent leur propre classement) |
| `echange_ligne` | jamais | id | - | - | Script 222 : lignes des échanges (lot, boîtes, valeur unitaire) |
| `echange_reglement` | jamais | id | - | - | Script 222 : règlements en argent du solde d'un confrère (script 223 : source des espèces, tiroir ou coffre, et annulations) |
| `demande_confrere` | jamais | id | - | - | Script 223 : produits demandés à un confrère pour honorer une vente en attente (24 heures, reçue ou annulée) |
| `demande_confrere_ligne` | jamais | id | - | - | Script 223 : produits et quantités demandés |
| `parametre_instance` | jamais | id | - | - | Script 229 : réglages de la vente en instance d'ordonnance (limites par patient, durée maximale, tiers payant avant l'ordonnance) |
| `vente_instance` | jamais | id | - | - | Script 229 : instances d'ordonnance (médicaments pris sans ordonnance, rien payé, à régulariser) ; restent dans l'officine |
| `vente_instance_ligne` | jamais | id | - | - | Script 229 : boîtes prises en instance (lot, quantité, prix à la prise, sort à la clôture) |
| `vente_instance_boite` | jamais | ligne_id, boite_id | - | - | Script 234 : boîtes identifiées prises en instance (statut « en instance » jusqu'à la reprise, au rendu ou à la perte) |
| `reste_ordonnance` | jamais | id | - | - | Script 231 : reste d'ordonnance à délivrer (boîtes prescrites, boîtes délivrées, ouvert, délivré ou clos avec motif) ; reste dans l'officine |
| `reste_ordonnance_delivrance` | jamais | id | - | - | Script 231 : délivrances d'un reste d'ordonnance (vente, quantité), jamais modifiées |
| `reste_ordonnance_remise` | jamais | id | - | - | Script 232 : boîtes rendues remises dans le reste à délivrer (retour, vente, quantité, auteur), jamais modifiées |
| `parametre_ancienne_ordonnance` | jamais | id | - | - | Script 233 : réglages du titulaire pour la délivrance sur une ancienne ordonnance (âge maximal, maximum de délivrances) |
| `delivrance_ancienne_ordonnance` | jamais | id | - | - | Script 233 : délivrances sur une ancienne ordonnance du patient (ordonnance d'origine, vente, auteur, autorisé par), jamais modifiées |
| `delivrance_ancienne_ordonnance_ligne` | jamais | id | - | - | Script 233 : produits et boîtes de chaque délivrance sur une ancienne ordonnance |
| `parametre_inventaire_equipe` | jamais | id | - | - | Script 230 : réglages du titulaire pour l'inventaire à plusieurs employés (comptage, répartition des rayons) ; locaux, jamais imposés par le central |
| `ligne_inventaire_compte` | jamais | ligne_id, utilisateur_id | - | - | Script 230 : compte de chaque employé sur une ligne d'inventaire (le total reste dans `ligne_inventaire`) |
| `inventaire_reservation` | jamais | inventaire_id, produit_id | - | - | Script 230 : produit tenu par un employé pendant un inventaire (« un seul employé par produit ») |
| `ligne_inventaire_mouvement` | jamais | id | - | - | Script 234 : mouvements de stock d'un lot pendant son comptage (quantité nette par transaction, réponse de l'employé qui corrige l'écart) |
| `ligne_inventaire_ouverture` | jamais | ligne_id, utilisateur_id | - | - | Script 238 : lot d'inventaire ouvert par un employé (saisie touchée) ; ses mouvements de stock sont notés dès l'ouverture |
| `campagne_rayon_employe` | jamais | campagne_id, rayon, utilisateur_id | - | - | Script 230 : rayons d'un inventaire complet attribués ou aidés |
| `demande_confrere_recue` | jamais | id | - | - | Script 225 : demandes reçues d'une officine du groupe par le serveur central (relève de l'officine, jamais renvoyées) |
| `confrere_releve` | jamais | id | - | - | Script 225 : curseur de la relève des demandes entre officines |
| `legere_historique` | jamais | id | - | - | Script 237 : historique de la version légère repris du serveur central par une officine passée au logiciel complet, en lecture (ajout seul) |
| `legere_mouvement` | jamais | id | - | - | Script 236 : règlements et échanges avec les officines légères vus du serveur central (lien avec le règlement ou l'échange local, état relu à la relève) |
| `legere_reprise` | jamais | id | - | - | Script 237 : état de la reprise des échanges de la version légère (une ligne : vu du central, faite, notée au central) |
| `parametre_integrite` | jamais | id | - | - | Technique, local |
| `patient_ordonnance_locale` | jamais | id | - | - | Script 212 : Tracodex Qarib, enveloppes chiffrées d'ordonnances reçues (la photo n'est jamais en clair), effacement 7 jours au plus ; jamais synchronisée et exclue des sauvegardes de l'application |
| `patient_ordonnance_ouverture` | jamais | id | - | - | Script 212 : Tracodex Qarib, journal local en ajout seul des ouvertures de photo, jugements et effacements |
| `patient_qarib_evenement` | jamais | id | - | - | Script 217 : Tracodex Qarib, journal en ajout seul des étapes des dossiers pour les statistiques (empreintes salées, aucune donnée du patient), conservé 6 ans civils |
| `patient_qarib_sel` | jamais | id | - | - | Script 217 : Tracodex Qarib, sel local des empreintes du journal statistique, créé à la première utilisation |
| `patient_retrait_local` | jamais | id | - | - | Script 212 : Tracodex Qarib, file de rattrapage de l'encaissement d'une réservation (le central est prévenu après la vente) |
| `patient_stock_reserve` | jamais | id | - | - | Script 215 : Tracodex Qarib, stock mis de côté pour une ordonnance, retiré de la vente jusqu'au retrait, à l'annulation ou à la date limite ; propre à l'officine |
| `patient_refus_reception_locale` | jamais | id | - | - | Script 216 : Tracodex Qarib, ordonnances déclinées à la réception sans ouvrir la photo, suivi du vendeur et alertes ; propre à l'officine |
| `permission` | jamais | code | - | - | Livrée par les scripts du logiciel |
| `parametre_postes` | jamais | id | - | - | Réglage local de la liste des postes autorisés, script 167 |
| `parametre_reception` | jamais | id | - | - | Script 255 : durée minimale de péremption à la réception (6 mois par défaut, 0 = contrôle désactivé), réglage du titulaire |
| `parametre_saison` | jamais | id | - | - | Script 191 : bornes, avance et historique des commandes saisonnières, réglage propre à l'officine |
| `poste_autorise` | jamais | id | - | - | Postes autorisés de l'officine (enrôlement, clés publiques), script 167 |
| `presence_poste` | jamais | poste | - | - | Présence des postes vue par le serveur principal (règle de majorité du 2e serveur), script 165 |
| `profil_catalogue_grossiste` | jamais | fournisseur_id | - | - | Réglage d'import local |
| `rapport_reprise` | jamais | id | - | - | Script 190 : rapport de reprise des données (journal chaîné en ajout seul), propre à la machine qui a fait la reprise ; aucun nom de patient |
| `reception_attente` | jamais | id | - | - | Transitoire |
| `saison` | jamais | code | - | - | Script 191 : saisons de vente et leurs dates, réglage propre à l'officine |
| `saison_correction` | jamais | saison_code, annee_hegirienne | - | - | Script 191 : jour annoncé des saisons mobiles, propre à l'officine |
| `saison_famille_coefficient` | jamais | id | - | - | Script 191 : coefficients de saison par famille de produits, propres à l'officine |
| `scan_reception` | jamais | id | - | - | Transitoire |
| `serialisation_reponse_factice` | jamais | id | - | - | Essai |
| `serveur_ecarte` | jamais | id | - | - | État local « serveur écarté » (lecture seule après bascule), script 163 |
| `serveur_officine` | jamais | nom | - | - | Réglages propres à chaque serveur |
| `surveillance_replication` | jamais | id | - | - | Réplication locale |
| `sync_chargement` | jamais | numero | - | - | Synchronisation elle-même (chargements complets, script 129) |
| `sync_declaration_epoque` | jamais | nouvelle_epoque | - | - | Déclaration du changement d'époque (envoyée par la route du serveur central, pas comme table), script 151 |
| `sync_famille_colonne` | jamais | famille, nom_table, colonne | - | - | Synchronisation elle-même (familles nominatives, script 130) |
| `sync_journal_descendant` | jamais | id | - | - | Synchronisation elle-même (journal de la voie descendante, script 136) |
| `sync_lot` | jamais | epoque, numero | - | - | Synchronisation elle-même |
| `sync_ordre_recu` | jamais | id | - | - | Ordres reçus du serveur central (données d'employés possibles), script 145 |
| `sync_parametre` | jamais | id | - | - | Synchronisation elle-même |
| `sync_pseudonyme` | jamais | nature, cle_locale | - | - | Correspondance personne <-> code : ne quitte jamais l'officine |
| `sync_sortie` | jamais | id | - | - | Synchronisation elle-même |
| `sync_table` | jamais | nom_table | - | - | Synchronisation elle-même |
