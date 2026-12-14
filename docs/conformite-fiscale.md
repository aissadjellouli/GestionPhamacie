# Dossier de conformité fiscale de Tracodex (logiciel de gestion et système de caisse d'officine)

> Version 1, 2026-12-13. Document de travail de l'éditeur, **à faire relire par l'expert-comptable et le juriste**. Il prépare
> l'obligation du **1er janvier 2027** ; le modèle officiel de l'engagement de l'éditeur sera fixé par un **arrêté du ministre des
> finances non paru** au JO n° 85 du 6/12/2026 : ce dossier et le projet d'engagement (§ 7) seront adaptés à sa parution.
> Chaque affirmation sur Tracodex renvoie à `docs/regles-metier.md` (règle et fichier source). Ce qui n'est pas vérifié est marqué
> **[À VÉRIFIER]**. Voir aussi [veille-reglementaire.md](veille-reglementaire.md) § 8 (C1).

## 1. Textes (loi n° 25-17 du 14/12/2025 portant loi de finances pour 2026, JO n° 88 du 31/12/2025 — lu)

| Article de la LF 2026 | Texte créé ou modifié | Contenu (citation courte) |
|---|---|---|
| 58 | Code des taxes sur le chiffre d'affaires, **art. 51 bis** | Tout assujetti à la TVA qui effectue des opérations « ne donnant pas lieu à facturation » et « enregistre ces opérations, au moyen d'un logiciel ou d'un système de caisse » doit « présenter un engagement de l'éditeur du logiciel ou d'un système de caisse, ou un certificat délivré par un organisme habilité », attestant que le système « satisfait aux conditions d'**inaltérabilité, de sécurisation, de conservation et d'archivage** des données, en vue de tout contrôle fiscal » |
| 74 | Code des procédures fiscales, **art. 20 ter** | 1) comptabilité informatisée : engagement de l'éditeur du logiciel de comptabilité ; 2) caisse : même engagement ou certificat ; « les modalités d'application de cet alinéa ainsi que les **modèles de l'engagement et du certificat**, sont fixées par **arrêté** du ministre chargé des finances » ; 3) A. le contrôle porte sur l'ensemble des informations, données et traitements |
| 81 | Code des procédures fiscales, **art. 51 sexies** | Les éditeurs de logiciels de gestion ou de systèmes de caisse « sont tenus de présenter à l'administration fiscale, sur sa demande, **tous codes, données, traitements ou documentation** qui s'y rattachent » |
| 82 | Code des procédures fiscales, **art. 64** | Les livres, registres, documents, fichiers ou pièces sur support informatique sont conservés **sous cette forme** pendant les durées légales ; les données et traitements soumis au contrôle et « la **documentation relative aux analyses, à la programmation et à l'exécution des traitements** » sont conservés sur support informatique « jusqu'à l'expiration de la **sixième (6) année** suivant celle à laquelle elle se rapporte » |
| 109 | — | Ces dispositions « prennent effet, à compter du **1er janvier 2027** » |

**Qui est concerné.** L'officine (contribuable) vend au comptoir avec un **ticket** (sans facture) enregistré dans Tracodex : elle doit
présenter l'**engagement de l'éditeur** (art. 51 bis, art. 20 ter 2). L'éditeur de Tracodex doit le fournir et répondre aux demandes de
l'art. 51 sexies. Tracodex **ne tient pas le livre journal comptable** (aucune écriture comptable dans le logiciel, constat sur la
documentation) : l'art. 20 ter 1) vise le logiciel de comptabilité du cabinet comptable, pas Tracodex **[À VÉRIFIER avec le comptable]**.

**Inconnus.** Modèle de l'engagement et du certificat ; organismes habilités ; format des fichiers remis au contrôle ; sanctions
(le projet de LF 2027 évoquerait une amende par logiciel : non paru) ; durée de conservation des livres et pièces (10 ans selon une
source secondaire : art. 64 CPF renvoyant à l'art. 12 du code de commerce).

## 2. Inaltérabilité

| Exigence | Ce que fait Tracodex | Source (regles-metier.md) |
|---|---|---|
| Chaque opération de caisse est enregistrée et ne peut pas disparaître | Chaque événement fiscal (vente encaissée, annulation, retour, avoir, régularisation Chifa et son annulation) écrit une ligne au **journal des ventes** `journal_vente`, **dans la même transaction** que l'opération : une opération sans sa ligne est impossible | Journal fiscal des ventes |
| Aucune ligne ne peut être modifiée ni supprimée | Journal **en ajout seul** ; déclencheurs refusant modification, suppression et vidage (`trg_integrite_immuable`, `trg_integrite_non_vidable`) | Intégrité des journaux |
| Toute altération est détectable | Chaque ligne porte un **rang continu** et une **empreinte SHA-256** de son contenu et de l'empreinte précédente (chaîne) ; **sceaux HMAC-SHA256** à chaque clôture de caisse et chaque mois, avec une clé **hors de la base** (détecte aussi la suppression des dernières lignes) | Intégrité des journaux ; Journal fiscal |
| Une erreur se corrige sans effacer | Une vente annulée **garde son n° de ticket** ; l'annulation, le retour ou l'avoir sont de **nouvelles lignes** (montants négatifs ou déplacements) | Journal fiscal des ventes |
| Numérotation continue | Tickets « T- » **sans trou**, compteur verrouillé, jamais remis à zéro ; factures `F-AAAA-NNNN` et avoirs `AV-AAAA-NNNN` sans trou par année | Journal fiscal ; Factures |
| Caisse clôturée figée | Une caisse clôturée ne se modifie plus (refus en base, `trg_session_fermee`) | Clôture, comptage et relève |

**Limites connues (à traiter avant l'engagement)** :
- Le propriétaire des tables dans PostgreSQL (`pharma_app`) peut désactiver un déclencheur tant que le script `04_111b_roles_integrite.sql`
  n'est pas passé par l'administrateur : il fait partie de l'init de mise en production (à vérifier à chaque installation).
- Factures aux organismes : la **correction** garde le même numéro avec « version + 1 » (versions précédentes consultables). Le décret
  05-468 (art. 10) interdit rature et surcharge et ne prévoit que la mention « facture annulée » : **écart à trancher avec le comptable**
  (remplacer la correction par annulation + nouvelle facture, ou faire valider la version).

## 3. Sécurisation

| Exigence | Ce que fait Tracodex | Source |
|---|---|---|
| Accès contrôlé | Droits par employé revérifiés par le serveur ; journal du serveur et journal des actions (employé, action, date, droit utilisé, « autorisé par »), journal des actions immuable et non vidable | Journal et audit |
| Contrôle automatique | **Vérification chaque nuit** (et « Vérifier maintenant ») de chaque chaîne, des sceaux et de la **continuité des numéros** ; toute rupture est inscrite et **signalée au titulaire en urgent** (SMS ou e-mail) | Intégrité des journaux ; Journal fiscal |
| Restauration encadrée | Seul le super admin restaure, après double validation (mot de passe + code SMS/e-mail) ; la base remplacée est gardée ; restauration journalisée | Restauration (super admin) |
| Protection du code | Obfuscation, manifeste signé, code d'offre lié au serveur **[en cours de développement]** | docs/livrables-et-cibles.md |

**Limites connues** : la clé de scellement n'est lisible que sur le PC serveur qui l'a créée (son export protégé n'est pas encore fait :
sans elle, les anciens sceaux sont signalés « faits avec une autre clé », la chaîne reste vérifiable) ; après une restauration, les
opérations postérieures à la sauvegarde sont à ressaisir et des numéros peuvent manquer : un **procès-verbal de restauration** est prévu
(inventaire, points 66 et 89).

## 4. Conservation

| Exigence | Ce que fait Tracodex | Source |
|---|---|---|
| Garder les données sous forme informatique | Le journal fiscal, les sceaux et les clôtures fiscales **ne se suppriment jamais** ; ventes, tickets, factures, paiements, annulations, retours et clôtures de moins de **10 ans** ne peuvent pas être supprimés (`parametre_fiscal.conservation_annees` : **10 par défaut et 10 au minimum**, jusqu'à 30, script 246) | Journal fiscal des ventes |
| Durée | **10 ans** : code des procédures fiscales, art. 64, dans sa rédaction issue de la loi de finances 2025 (loi 24-08, art. 99, JO n° 84 du 26/12/2024), décision du titulaire du 2026-12-13. Les bases déjà installées sont remontées à 10 ans par le script 246 ; un réglage à moins de 10 ans est refusé (poste, modèle du central, base) | CPF art. 64 (LF 2025) |
| Copies au serveur central | **Aucune purge avant 10 années civiles** (script central 135 : `cloud_journal_conservation_limite` = 1er janvier de l'année − 10 ; lots bruts et données d'une officine partie : 10 ans par défaut). Les purges du central restent **fermées par défaut** (verrous `purge_journaux_active`, `purge_miroir_active`, `purge_lots_active`) | Script central 135 |
| Documentation des traitements (6 ans) | `docs/regles-metier.md`, `docs/base-de-donnees.md` (format canonique de l'empreinte), scripts SQL numérotés et leurs retours : à **figer par version livrée** et garder 6 ans (§ 6) | — |

## 5. Archivage

| Exigence | Ce que fait Tracodex | Source |
|---|---|---|
| Archives périodiques | **Rapport de clôture PDF** avec son sceau, archivé sur le PC serveur ; **rapport mensuel** (totaux, récapitulatif TVA, sceaux) archivé dans `C:\ProgramData\Tracodex\archives-fiscales\AAAA\MM`, **jamais écrasé**, empreinte SHA-256 du fichier gardée en base | Journal fiscal des ventes |
| Copies hors du serveur | Sauvegarde quotidienne sur disque externe (deux disques en rotation sans 2e serveur, dont un hors de l'officine), copie dans la GED, journal des sauvegardes immuable ; **sauvegardes chiffrées** (base, GED copiée, copie de secours) dès que le titulaire a créé sa clé de restauration (script 251, 2026-12-13 ; avant : en clair, alerte hebdomadaire), essai de restauration trimestriel tracé | Sauvegardes |
| Remise au contrôle | **Export d'audit** d'une période (un an au plus) : CSV « csv-v1 » (lignes avec rang et empreinte, TVA, sceaux) ou PDF, inscrit au journal ; consultation réservée au titulaire | Journal fiscal des ventes |

**Écart** : le format des fichiers à remettre sera fixé par l'arrêté ; « csv-v1 » n'est **pas** déclaré conforme tant qu'il n'est pas paru.

## 6. Obligations de l'éditeur (art. 51 sexies et 64 CPF) — à mettre en place

1. **Dossier technique par version livrée**, gardé 6 ans après l'année de la version : description des traitements fiscaux (ce
   document), `regles-metier.md` (sections Journal fiscal, Intégrité, Sauvegardes), `base-de-donnees.md`, liste des scripts SQL de la
   version, empreinte des fichiers livrés (manifeste signé). **Fait (F4, 2026-12-13)** : produit par `creer_livraison.ps1` à chaque livraison réussie, par `scripts\mep\dossier_technique_livraison.ps1`,
   dans `<-DossierTechnique>\<version>_script-<dernier script>_<date UTC>` (par défaut `<Sortie>-dossier-technique`, à côté de la livraison ; **à déplacer dans l'archivage de l'éditeur**).
   Contenu : `LISEZMOI-dossier-technique.md` (version, date, commit des sources et indication de fichiers modifiés, contenu, conservation), `conformite-fiscale.md` (ce document), `regles-metier-extraits.md`
   (sections « Caisse et ventes », « Journal et audit », « Intégrité des journaux », « Journal fiscal des ventes », « Sauvegardes et restauration » de `regles-metier.md` ; une section absente arrête la fabrication),
   `base-de-donnees.md`, `scripts-sql-sha256.txt` (chaque script SQL livré avec son SHA-256), `manifeste-livraison.json` et `.sig`, `empreintes-dossier-technique.txt` (SHA-256 de chaque fichier du dossier).
   Le dossier est **hors du paquet livré**, en lecture seule, **jamais effacé ni écrasé par le script** (un dossier par fabrication, même celles d'essai : suffixe `-essai`). Il est refusé dans le dépôt des sources ou dans la livraison.
   Test : `tests/Pharma.Architecture.Tests/DossierTechniqueLivraisonTests.cs`. **À faire par l'éditeur** : sauvegarder ce dossier hors du PC et le garder jusqu'à l'expiration de la 6e année suivant celle de la version.
2. **Code source** de chaque version livrée conservé 6 ans (étiquette git de la version), présentable sur demande de l'administration.
3. **Registre des engagements délivrés** : officine, n° d'agrément, version, date, signataire. **Fait (F4, 2026-12-13)** : fichier de l'éditeur (jamais livré), une ligne JSON par engagement, **chaîné par empreintes**
   (chaque ligne porte le SHA-256 de la précédente et le sien). Commandes de `Tracodex.Editeur` (`src/Pharma.Editeur/RegistreEngagements.cs`) :
   `Tracodex.Editeur engagement-ajouter --registre <fichier> --officine <nom> --agrement <n°> --version <version> --signataire <nom> [--date AAAA-MM-JJ]` et `Tracodex.Editeur engagement-lister --registre <fichier>`
   (liste et contrôle la chaîne ; code de retour 1 si elle est rompue ; un registre rompu n'est jamais complété). Limite : la suppression de la DERNIÈRE ligne laisse une chaîne intacte ; noter l'empreinte de tête
   affichée à chaque ajout ailleurs (sauvegarde, dossier technique). Ranger le registre dans le dossier gardé 6 ans de l'éditeur ; il n'est pas écrit dans le dépôt.
4. **Procédure de réponse** à une demande de l'administration fiscale (délai, interlocuteur, contenu remis).

## 7. Projet d'engagement de l'éditeur (provisoire, à remplacer par le modèle de l'arrêté)

> **ENGAGEMENT DE L'ÉDITEUR DU LOGICIEL DE CAISSE**
> (article 51 bis du code des taxes sur le chiffre d'affaires et article 20 ter du code des procédures fiscales)
>
> L'éditeur soussigné : [raison sociale], [forme juridique], [adresse], RC n° [ ], NIF [ ], NIS [ ],
> représenté par [nom, qualité],
>
> s'engage à ce que le logiciel **Tracodex**, version [n°] (empreinte du manifeste : [ ]), installé à l'officine [nom], n° d'agrément [ ],
> wilaya [code et nom], titulaire [nom] :
>
> 1. enregistre chaque opération de caisse dans un journal en ajout seul, numéroté sans interruption, dont aucune ligne ne peut être
>    modifiée ou supprimée, toute correction prenant la forme d'une nouvelle écriture (**inaltérabilité**) ;
> 2. rende détectable toute altération par un chaînage cryptographique des écritures et des sceaux périodiques, vérifiés
>    automatiquement chaque jour, toute anomalie étant signalée au titulaire (**sécurisation**) ;
> 3. conserve sous forme informatique les données des opérations, les journaux et les sceaux pendant la durée légale de conservation,
>    sans possibilité de suppression avant son terme (**conservation**) ;
> 4. produise des archives périodiques (clôtures de caisse, récapitulatifs mensuels) et permette l'extraction des données d'une période
>    sous une forme lisible et vérifiable, à remettre à l'administration fiscale (**archivage**).
>
> L'éditeur s'engage en outre à présenter à l'administration fiscale, sur sa demande, les codes, données, traitements et documentation
> se rattachant au logiciel (article 51 sexies du code des procédures fiscales), et à conserver la documentation des traitements
> jusqu'à l'expiration de la sixième année suivant celle à laquelle elle se rapporte (article 64 du même code).
>
> Le présent engagement ne couvre pas : une version modifiée par un tiers ; une installation où les protections de la base n'ont pas été
> mises en place selon la procédure de l'éditeur ; les opérations faites hors du logiciel.
>
> Fait à [ ], le [ ]. Signature et cachet de l'éditeur.

## 8. À faire avant le 1er janvier 2027 (proposition, sur go)

| # | Action | Type |
|---|---|---|
| F1 | Faire relire ce dossier et l'engagement par le comptable et le juriste | relecture |
| F2 | Trancher : durée de conservation (6 ou 10 ans) ; correction de facture « version + 1 » | décision |
| F3 | (lot export, validé 2026-12-13) Vérifier à chaque installation que `04_111b_roles_integrite.sql` est passé (ajouter un contrôle visible au titulaire) | code |
| F4 | (lot export, validé 2026-12-13) Dossier technique par version dans `creer_livraison.ps1` (§ 6.1) et registre des engagements délivrés | code + doc. **Fait le 2026-12-13** (essai réel de `creer_livraison.ps1` de bout en bout à faire par le coordinateur) |
| F5 | Export protégé de la clé de scellement (avec le chiffrement des sauvegardes) | code. **Fait** : l'export existait déjà (Administration › 2e serveur, titulaire seul, mot de passe de connexion ressaisi, fichier `.pocle` chiffré par un mot de passe d'export, PBKDF2-SHA256 600 000 + AES-256-GCM, action `export_cle_scellement` au journal ; constaté le 2026-12-13). Même mécanisme de dérivation et de chiffrement que la clé de restauration des sauvegardes (script 251) ; pas de code de secours pour la clé de scellement (non demandé) |
| F6 | Surveiller le JO : arrêté des modèles, format des fichiers, LF 2027 ; adapter l'engagement et l'export | veille |
