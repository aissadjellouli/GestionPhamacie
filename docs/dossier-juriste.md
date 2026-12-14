# Dossier à remettre au juriste (droit de la santé et du numérique)

> Version 1, 2026-12-13. Document de travail de l'éditeur de Tracodex, **à relire, corriger et compléter par le juriste**. Il ne
> constitue pas un avis juridique : les lectures de textes qu'il contient sont celles de l'éditeur et doivent être confirmées.
>
> **Légende** : **[LU-JO]** = texte lu dans le PDF du Journal officiel (joradp.dz) ; **[SECONDAIRE]** = presse, compilation, site
> d'un organisme sans texte normatif ; **[À VÉRIFIER]** = non établi ; **[À COMPLÉTER PAR LE JURISTE]** = rédaction ou choix réservé
> au juriste. Les citations sont recopiées des textes extraits des PDF du JO ; quand l'extraction a altéré les accents, ils ont été
> rétablis sans rien changer d'autre.
>
> **Aucun montant de peine** n'est repris ici : les articles de sanction sont seulement signalés, leur portée est à apprécier par le
> juriste.
>
> Sources internes : [veille-reglementaire.md](veille-reglementaire.md) (§ 2, 8, 9, 10), [conformite-fiscale.md](conformite-fiscale.md),
> [engagement-confidentialite-intervenant.md](engagement-confidentialite-intervenant.md), [synchronisation-inventaire.md](synchronisation-inventaire.md),
> [regles-metier.md](regles-metier.md) ; inventaire des 99 points réglementaires et rapports de veille du 2026-12-13 (A santé, B fiscal,
> C données), gardés hors dépôt par l'éditeur.

## Sommaire

- A. Qarib (application patient) face à la loi 18-05 et à la loi 18-11
- B. Projet de contrat de sous-traitance éditeur ↔ officine (loi 18-07, art. 39)
- C. Procédure en cas de violation de données (loi 18-07, art. 43)
- D. Projets de déclaration ou de demande d'autorisation à l'ANPDP (officine et éditeur)
- E. Questions ouvertes au juriste, avec la recommandation de l'éditeur

---

## A. Qarib face à la loi 18-05 (commerce électronique) et à la loi 18-11 (santé)

### A.1 Ce qu'est Qarib (décision du titulaire du 2026-12-13)

Qarib est une application destinée au patient. Son rôle, fixé par le titulaire le 2026-12-13 :

1. **Service d'information seulement** : aider le patient à trouver une officine qui peut honorer son ordonnance, ou qui dispose d'un
   produit vendu sans ordonnance **quand la loi le permet** (liste officielle à obtenir, voir A.2, art. 179 et 240).
2. **Aucun prix, nulle part** : ni dans les résultats, ni dans la réponse de l'officine, ni dans une notification.
3. **Mise de côté** (gardée par le titulaire), sous une forme qui ne fait pas d'elle une vente :
   - aucun prix, aucun paiement ni acompte ;
   - **aucune obligation pour le patient** (il peut ne pas venir) ;
   - durée courte ;
   - **la délivrance est décidée au comptoir** par le pharmacien, après lecture de l'ordonnance originale ; il peut refuser.
4. **Psychotropes et produits sensibles exclus** : jamais recherchés ni mis de côté. Une ordonnance qui en contient est refusée en
   entier, sa photo effacée tout de suite, rien n'est transmis à une autre officine (règle déjà codée, `regles-metier.md`, Qarib vague 1).
5. **Ordre des officines neutre** : par distance, jamais payant ni sponsorisé ; aucune mise en avant d'un produit, d'une marque ou
   d'une officine ; aucune notification de promotion.
6. **Jamais de livraison** : le patient se rend à l'officine.
7. **Photo d'ordonnance** : fermée tant que le consentement et la déclaration à l'ANPDP ne sont pas réglés (recherche sans photo
   seulement).

**État du logiciel (constaté dans `regles-metier.md`)** : tout Qarib est **coupé par défaut**. Le code déjà écrit (vague 1 du
2026-12-04) prévoit encore une « réservation » de 2 h à 48 h et un « prix seulement dans la réponse de chaque pharmacien ». Cette partie
sera mise en conformité avec la décision du 2026-12-13 dans un **lot Qarib à part**, sur go du titulaire. Préalables déjà inscrits avant
tout pilote : avis du juriste, déclaration ANPDP, avis de l'Ordre des pharmaciens.

### A.2 Textes lus

**Loi n° 18-05 du 10 mai 2018 relative au commerce électronique, JO n° 28 du 16/05/2018 [LU-JO]** (modifications ultérieures non
recherchées : [À VÉRIFIER]).

- Art. 3 : « Le commerce électronique s'exerce dans le cadre de la législation et de la réglementation en vigueur. Toutefois, est
  interdite toute transaction par voie de communications électroniques portant sur : […] — les produits pharmaceutiques ; […] »
- Art. 6 : « Commerce électronique : activité par laquelle un e-fournisseur propose ou assure, à un e-consommateur, à distance et par
  voie de communications électroniques la fourniture de biens et de services. »
  « e-consommateur : toute personne physique ou morale qui acquiert, à titre onéreux ou gratuit, un bien ou un service par voie de
  communications électroniques auprès d'un e-fournisseur pour une utilisation finale. »
  « e-fournisseur : toute personne physique ou morale qui commercialise ou propose la fourniture des biens ou des services par voie de
  communications électroniques. »
  « Publicité électronique : toute annonce ayant pour objectif direct ou indirect de promouvoir la vente de biens ou de services par voie
  de communications électroniques. »
  « Précommande : engagement de vente qui peut être proposé par le e-fournisseur au e-consommateur en cas d'indisponibilité du produit en
  stock. »
- Art. 34 : « Est interdite la diffusion de toute publicité ou promotion par voie de communications électroniques de tout produit ou
  service dont la commercialisation par voie de communications électroniques est interdite par la législation et la réglementation en
  vigueur. » (Sanctions : art. 37 et suivants, à apprécier par le juriste.)

**Loi n° 18-11 du 2 juillet 2018 relative à la santé, JO n° 46 du 29/07/2018 [LU-JO]**, modifiée par l'ordonnance n° 20-02 du
30/08/2020, JO n° 50 [LU-JO].

- Art. 179 : « Le pharmacien ne peut dispenser des produits pharmaceutiques que sur prescription médicale. Toutefois, il peut dispenser,
  sans prescription médicale, certains produits dont la liste est fixée par le ministre chargé de la santé. » (liste non obtenue :
  [À VÉRIFIER])
- Art. 187 : « Est assimilé à un exercice illégal de la profession de santé, tout débit, stockage, entreposage, étalage ou dispensation
  de médicaments sur la voie publique ou dans d'autres lieux non autorisés par le ministre chargé de la santé, effectué par toute personne
  même titulaire du diplôme de pharmacien. »
- Art. 237 : « La publicité pour les produits pharmaceutiques en direction des professionnels de santé consiste en toute activité de
  promotion de la prescription et de la délivrance des produits pharmaceutiques. Elle est soumise à l'autorisation préalable de l'agence
  nationale des produits pharmaceutiques […] » ; et, dans le même article : « La publicité pour les produits pharmaceutiques et la
  promotion en direction du public sont interdits quels que soient les moyens d'information utilisés. »
- Art. 238 : « L'information scientifique ainsi que la publicité sur les produits pharmaceutiques sont effectuées par les fabricants de
  produits pharmaceutiques et les sociétés spécialisées dans la promotion médicale de droit algérien. » (alinéa ajouté par l'ordonnance
  20-02 : agrément de ces sociétés par le ministère chargé de l'industrie pharmaceutique).
- Art. 239 : information scientifique et publicité « à des fins non promotionnelles » permises à certaines institutions publiques et
  associations (scientifiques, sociales, de consommateurs).
- Art. 240 (rédaction de l'ordonnance 20-02) : « La publicité des produits pharmaceutiques ne relevant pas de la prescription
  obligatoire, est autorisée en direction des professionnels de la santé. Elle est soumise au visa technique des services du ministère
  chargé de l'industrie pharmaceutique qui fixe la liste de ces produits ».
- Art. 249 : « La pharmacie d'officine est l'établissement affecté à la dispensation au détail des produits pharmaceutiques et
  dispositifs médicaux ainsi qu'à l'exécution des préparations magistrales et officinales. Elle peut accessoirement assurer la
  distribution au détail des produits parapharmaceutiques. »

**Loi n° 18-07 du 10 juin 2018, JO n° 34 [LU-JO]**, art. 18 : « Est interdit le traitement des données sensibles. Toutefois, le
traitement des données sensibles, peut être autorisé, pour des motifs d'intérêt public indispensable pour garantir l'exercice des
fonctions légales ou statutaires du responsable du traitement ou lorsque la personne concernée a donné son consentement exprès, en cas
d'une disposition légale qui le consacre ou avec l'autorisation de l'autorité nationale. » Une recherche à partir d'une ordonnance touche
des données de santé (données sensibles au sens de l'art. 3).

**Non lu** : code de déontologie (décret exécutif 92-276 du 6/07/1992, JO n° 52, PDF scanné) : sollicitation de clientèle, compérage,
répartition de la clientèle **[À VÉRIFIER]**.

### A.3 Lecture de l'éditeur (à confirmer)

| Élément de Qarib | Texte | Lecture de l'éditeur |
|---|---|---|
| Information « telle officine peut honorer votre ordonnance » | 18-05 art. 3 et 6 | Aucun prix, aucune commande, aucun paiement : pas de « transaction » ni de « fourniture à distance » ; aucun texte lu n'interdit ce service, aucun ne l'autorise expressément |
| Mise de côté sans prix, sans paiement, sans obligation | 18-05 art. 6 (« précommande : engagement de vente ») | Sans prix ni paiement et avec un refus possible au comptoir, il n'y a ni contrat de vente ni engagement de vente ; **c'est le point le plus sensible** |
| Délivrance au comptoir seulement | 18-11 art. 187, 249 | Conforme : la dispensation reste dans l'officine |
| Ordre neutre, aucune mise en avant | 18-11 art. 237 à 240 ; 18-05 art. 34 | Pas de publicité ni de promotion vers le public ; à confirmer que l'affichage du nom d'une officine dans une liste neutre n'est pas une « promotion » |
| Produits sans ordonnance | 18-11 art. 179, 240 | Limiter aux produits de la liste du ministre, quand elle sera obtenue |
| Psychotropes exclus | décret 19-379 ; loi 04-18 modifiée par la loi 23-05 | Exclusion totale, déjà codée |
| Recherche à partir d'une ordonnance | 18-07 art. 18 | Données de santé : consentement exprès, texte légal ou autorisation de l'ANPDP |

### A.4 Questions précises sur Qarib

| N° | Question | Recommandation de l'éditeur |
|---|---|---|
| QA1 | Un service gratuit qui indique au patient quelles officines peuvent honorer son ordonnance, sans prix ni commande ni paiement, est-il une « transaction par voie de communications électroniques portant sur les produits pharmaceutiques » (18-05 art. 3) ? | Considérer que non, sous réserve de l'avis écrit ; ne rien ouvrir avant |
| QA2 | La mise de côté (sans prix, sans paiement ni acompte, sans obligation pour le patient, durée courte, délivrance décidée au comptoir) peut-elle être qualifiée de « précommande » ou de contrat électronique (18-05 art. 6) ? Quelles conditions la rendent sûre (durée maximale, texte affiché au patient, mot à employer : « mise de côté », « information de disponibilité ») ? | Garder la mise de côté avec ces garde-fous ; texte affiché : « information, sans engagement, délivrance décidée par le pharmacien » ; faire valider le vocabulaire |
| QA3 | L'éditeur de Qarib est-il un « e-fournisseur » (18-05 art. 6) alors qu'il ne vend rien au patient ? Les obligations des art. 8 et suivants (registre du commerce, site en « .com.dz ») s'appliquent-elles ? | Considérer que non tant que rien n'est vendu en ligne ; prévoir l'inscription si une souscription en ligne des officines est ajoutée |
| QA4 | Une liste d'officines classée par distance, avec nom, adresse, horaires et indication « peut honorer », est-elle une publicité ou une promotion au sens des art. 237 à 240 de la loi 18-11 ou de l'art. 34 de la loi 18-05 ? | Ordre par distance, aucune mise en avant, aucune option payante ; le confirmer par écrit |
| QA5 | Le code de déontologie (décret 92-276) interdit-il à une officine d'apparaître dans un tel service (sollicitation de clientèle, compérage) ? Faut-il l'avis de l'Ordre ou suffit-il d'une information ? | Demander l'avis écrit de la section ordinale et du Conseil national avant ouverture |
| QA6 | Quelle base légale pour traiter une ordonnance (même sans photo, liste de produits) dans Qarib (18-07 art. 18) : consentement exprès du patient, ou autorisation de l'ANPDP ? Forme du consentement (case versionnée, texte) ? | Consentement exprès, case versionnée et tracée, **et** demande d'autorisation à l'ANPDP ; photo fermée en attendant |
| QA7 | Un mineur peut-il utiliser Qarib (18-07 art. 8 : consentement du représentant légal) ? | Réserver Qarib aux majeurs (déclaration d'âge à l'inscription) en attendant |
| QA8 | Responsabilité de l'éditeur si une officine indiquée ne délivre pas (refus, rupture) | Mention « à titre indicatif, la délivrance reste décidée par le pharmacien » ; clause dans la charte des officines |
| QA9 | Liste officielle des produits délivrables sans ordonnance (18-11 art. 179, 240) : existe-t-elle, et où l'obtenir ? | Aucune recherche de produit sans ordonnance avant de l'avoir |

---

## B. Projet de contrat de sous-traitance éditeur ↔ officine

### B.1 Base légale [LU-JO]

Loi 18-07, art. 39 : « Lorsque le traitement est effectué pour le compte du responsable du traitement, il doit choisir un sous-traitant
qui apporte des garanties suffisantes inhérentes aux mesures de sécurité technique et d'organisation relatives aux traitements à effectuer
et doit veiller au respect de ses mesures. La réalisation de traitement en sous-traitance doit être régie par un contrat ou un acte
juridique qui lie le sous-traitant au responsable du traitement et qui prévoit notamment que le sous-traitant n'agit que sous la seule
instruction du responsable du traitement et dans le respect des obligations prévues à l'article 38 ci-dessus. Aux fins de la conservation
des preuves, les éléments du contrat ou de l'acte juridique relatifs à la protection des données et les exigences portant sur les mesures
prévues au paragraphe 1er de l'article 38 ci-dessus, sont consignés par écrit ou sous une autre forme équivalente. »

Articles liés : 38 (sécurité), 40 (secret professionnel), 41 (traitement sur instruction), 43 (violations), 44 (transfert à l'étranger),
41 bis 2 (registre du sous-traitant) et 41 bis 3 (carnet des opérations du sous-traitant), ajoutés par la loi n° 25-11 du 24/07/2025,
JO n° 48 [LU-JO]. Sanction de l'inobservation des art. 38 et 39 : art. 65 (à apprécier par le juriste).

### B.2 Ce que l'éditeur traite pour l'officine (constaté dans la documentation)

- **Synchronisation vers le serveur central** : **désactivée par défaut** ; aucun vrai serveur central n'existe encore ; hébergeur non
  choisi, prévu **en Algérie** (`synchronisation-inventaire.md`, `veille-reglementaire.md` § 2).
- Une fois activée, le central reçoit (synthèse de `synchronisation-inventaire.md`) : ventes et paiements (montants, produits, dates,
  employé par identifiant) ; journal fiscal et sceaux ; **patients sous code `P-…`** (nom, prénom, date de naissance, téléphone, n°
  d'assuré, courriel **retirés**) ; registre des psychotropes avec **porteur sous code `R-…`** (nom, adresse, pièce retirés) ; Chifa
  (montants, états) ; stock ; caisse et trésorerie ; achats ; factures (sans destinataire ni contenu) ; réglages ; employés par
  identifiant ; fiche de la pharmacie. Les textes libres sont filtrés. **Jamais envoyés** : la table de correspondance code ↔ personne,
  ordonnances et images, clé de scellement, mots de passe. Des données sous code **restent des données personnelles**.
- **Chiffrement des données au central** : lot 9, **non lancé** (décision du titulaire : en dernier, sur go).
- **Réseau d'officines** (consultation du stock entre officines) : journal des consultations au central, détail 92 jours, résumés 6 ans
  civils ; aucune donnée de patient.
- **Pharmacies de garde** : tableau au central ; noms, adresses, téléphones des officines (informations publiques).
- **Qarib** : base distincte au central (comptes patients : téléphone chiffré au repos, pseudonyme) ; coupé par défaut.
- **Envoi d'e-mails par le central** (codes, mot de passe de l'archive de départ) : par le **compte SMTP de l'éditeur** ; fournisseur
  non choisi **[À VÉRIFIER : il doit être en Algérie, sinon art. 44]**. SMS : par modem GSM local.
- **Départ d'une officine** : export complet remis au titulaire dans une archive chiffrée AES-256 ; conservation au central 6 ans par
  défaut et au minimum après le départ **[À VÉRIFIER : avis du juriste et durée fiscale]**.

**Question de qualification (E, QE1)** : pour la synchronisation, l'éditeur agit pour l'officine (sous-traitant). Pour le réseau
d'officines, les gardes et Qarib, il **détermine lui-même** finalités et moyens : il pourrait être **responsable du traitement** (art. 3).
Le contrat ci-dessous ne couvre que la sous-traitance.

### B.3 Projet de contrat (trame à rédiger par le juriste)

> **CONTRAT DE SOUS-TRAITANCE DE DONNÉES À CARACTÈRE PERSONNEL**
> (article 39 de la loi n° 18-07 du 10 juin 2018, modifiée et complétée par la loi n° 25-11 du 24 juillet 2025)
>
> **Entre** l'officine [nom], titulaire [nom et prénom], n° d'agrément [ ], adresse [ ], commune [ ], wilaya [code et nom],
> NIF [ ], RC [ ], NIS [ ], ci-après « le responsable du traitement » ;
>
> **et** l'éditeur [raison sociale], [forme juridique], adresse [ ], RC [ ], NIF [ ], NIS [ ], représenté par [nom, qualité],
> ci-après « le sous-traitant ».
>
> **Article 1 — Objet.** Le sous-traitant traite, pour le compte et sur instruction du responsable du traitement, les données décrites à
> l'annexe 1, pour la seule finalité de la sauvegarde distante, de la consultation à distance par le titulaire et de la continuité de
> service de l'officine (serveur central de Tracodex). Toute autre finalité est exclue.
>
> **Article 2 — Instructions.** Le sous-traitant n'agit que sur instruction documentée du responsable du traitement (loi 18-07, art. 39
> et 41), sauf obligation légale ; dans ce cas il l'informe avant le traitement, sauf interdiction légale. Les réglages de la
> synchronisation (familles de données envoyées, conservation) choisis par le titulaire valent instructions écrites ; leur historique est
> gardé au journal des réglages du central.
>
> **Article 3 — Confidentialité.** Le sous-traitant et toute personne agissant sous son autorité sont tenus au secret professionnel, même
> après la fin de leurs fonctions (art. 40). Chaque intervenant signe l'engagement de confidentialité de l'éditeur. Aucune personne de
> l'éditeur ne consulte les données de l'officine hors d'une demande écrite du titulaire, tracée.
>
> **Article 4 — Sécurité.** Le sous-traitant met en œuvre les mesures de l'annexe 2 (art. 38). Il informe le responsable du traitement de
> tout changement qui en baisse le niveau, avant de l'appliquer.
>
> **Article 5 — Lieu des données ; aucun transfert.** Les données sont hébergées **en Algérie** ; aucune donnée n'est transférée hors
> d'Algérie (art. 44), y compris par un service d'envoi de courriels, de sauvegarde ou de supervision.
>
> **Article 6 — Sous-traitants ultérieurs.** Le sous-traitant ne recourt à un autre sous-traitant (hébergeur, envoi de courriels,
> intervenant technique) qu'avec l'accord écrit préalable du responsable du traitement, et lui impose les mêmes obligations par écrit.
> Liste à la date de signature : annexe 3. [À COMPLÉTER PAR LE JURISTE : accord au cas par cas ou accord général avec droit
> d'opposition.]
>
> **Article 7 — Droits des personnes.** Le sous-traitant aide le responsable du traitement à répondre aux demandes d'accès,
> rectification, effacement, verrouillage et opposition (art. 34 à 36), dans un délai qui lui permet de respecter le délai légal de
> dix (10) jours (art. 35) : [délai proposé : 3 jours ouvrables]. Une demande reçue directement par le sous-traitant est transmise au
> titulaire sans y répondre.
>
> **Article 8 — Violation de données.** Le sous-traitant informe le responsable du traitement de toute violation (destruction, perte,
> altération, divulgation ou accès non autorisé) **dès qu'il en a connaissance**, au plus tard dans un délai de [24 heures, proposé],
> avec les éléments de la fiche de la partie C ; il l'aide à prévenir l'autorité nationale et les personnes (art. 43) et tient son propre
> inventaire des violations.
>
> **Article 9 — Registre et carnet.** Le sous-traitant tient le registre des activités de traitement faites pour le compte du responsable
> (art. 41 bis 2) et un carnet automatisé des opérations (art. 41 bis 3) ; il les met à disposition du responsable du traitement et de
> l'autorité nationale sur demande.
>
> **Article 10 — Contrôle.** Le responsable du traitement peut demander, une fois par an et en cas d'incident, un compte rendu des
> mesures de sécurité et l'extrait du carnet des opérations qui le concerne. [À COMPLÉTER PAR LE JURISTE : audit sur place, coût.]
>
> **Article 11 — Demande d'une autorité.** Toute demande d'une autorité portant sur les données de l'officine est transmise au titulaire,
> sauf interdiction légale ; le sous-traitant ne remet que ce que la loi l'oblige à remettre et le consigne. [À COMPLÉTER PAR LE
> JURISTE]
>
> **Article 12 — Fin du contrat ; sort des données.** À la fin du contrat, le sous-traitant : (1) arrête toute synchronisation
> (révocation des certificats de l'officine) ; (2) remet au titulaire un export complet dans une archive chiffrée, le mot de passe par un
> autre canal ; (3) conserve les données seulement pendant la durée de l'annexe 1 (obligations fiscales ou légales), sans autre usage ;
> (4) les efface ensuite et remet une attestation d'effacement. Le journal de sécurité et le journal des départs, sans donnée de patient,
> sont gardés [durée À VÉRIFIER].
>
> **Article 13 — Durée, résiliation.** Le contrat suit la durée du contrat de licence ou d'abonnement. [À COMPLÉTER PAR LE JURISTE :
> résiliation pour manquement, préavis.]
>
> **Article 14 — Responsabilité.** [À COMPLÉTER PAR LE JURISTE]
>
> **Article 15 — Droit applicable et litiges.** Droit algérien. [Juridiction : À COMPLÉTER PAR LE JURISTE]
>
> Fait à [ ], le [ ], en deux exemplaires. Signatures et cachets.
>
> **Annexe 1 — Description du traitement** : catégories de personnes (patients sous code, porteurs du registre sous code, employés par
> identifiant, fournisseurs, clients facturés, médecins seulement si l'option est cochée) ; catégories de données (voir B.2) ; données
> sensibles : oui (santé : produits délivrés, registre des psychotropes, Chifa), sous code ; opérations : réception, conservation,
> contrôle d'intégrité, consultation par le titulaire, export, effacement ; durées : [6 ans civils pour les données fiscales, À VÉRIFIER
> 6 ou 10 ans ; autres données : À COMPLÉTER].
>
> **Annexe 2 — Mesures de sécurité** (état constaté, à tenir à jour) : liaison HTTPS (TLS 1.2 minimum) avec certificat client par
> officine ; jeton de courte durée lié au certificat ; séparation des officines en base (sécurité par ligne) ; minimisation et
> pseudonymisation avant envoi ; journaux en ajout seul, chaînés et vérifiés ; journal de sécurité sans donnée personnelle ; codes de
> confirmation pour les actions sensibles ; archive de départ chiffrée ; **chiffrement des données au repos au central : non fait (lot 9)**.
>
> **Annexe 3 — Sous-traitants ultérieurs** : hébergeur [À COMPLÉTER, en Algérie] ; fournisseur d'envoi de courriels [À COMPLÉTER] ;
> intervenants techniques agréés [liste tenue par l'éditeur].

---

## C. Procédure en cas de violation de données

### C.1 Textes [LU-JO]

- Loi 18-07, art. 43 : « Lorsque le traitement des données à caractère personnel sur les réseaux de communications électroniques ouverts
  au public, entraîne la destruction, la perte, l'altération, la divulgation ou l'accès non autorisé à ces données, le fournisseur de
  services avertit, sans délai, l'autorité nationale et la personne concernée lorsque cette violation peut porter atteinte à sa vie
  privée. La notification d'une violation des données à caractère personnel à l'intéressé n'est toutefois pas nécessaire si l'autorité
  nationale constate que des mesures de protection appropriées des données ont été mises en œuvre par le fournisseur. Chaque fournisseur
  de services tient à jour un inventaire des violations de données à caractère personnel et des mesures prises pour y remédier. »
  (Sanction du défaut de notification : art. 66, à apprécier par le juriste.)
- Loi 25-11, nouvelle définition à l'art. 3 : « Violation des données à caractère personnel : toute violation de la sécurité entraînant,
  de manière accidentelle ou illicite, la destruction, la perte, la modification, la divulgation ou l'accès non autorisés aux données à
  caractère personnel transmises, conservées ou traitées d'une autre manière ».
- Loi 25-11, art. 45 bis 8 (titre V bis, traitements à des fins pénales) : notification « au plus tard, cinq (5) jours après en avoir
  pris connaissance ». **Par sa place, il ne vise que les autorités compétentes en matière pénale** (lecture de l'éditeur, QE5).

**Recommandation de l'éditeur** : appliquer la procédure ci-dessous **au central, à Qarib et dans chaque officine**, et viser le délai de
**5 jours au plus** pour prévenir l'ANPDP, tant que le juriste n'a pas confirmé qu'il ne s'applique pas ; « sans délai » reste la règle.

### C.2 Procédure (proposition)

| Étape | Qui | Quoi | Délai proposé |
|---|---|---|---|
| 1. Détection | Tout employé, intervenant, alerte du logiciel (rupture de chaîne, anomalie d'intégrité, accès refusé en série, vol de matériel) | Signaler au titulaire (officine) ou au responsable sécurité de l'éditeur (central, Qarib) | Immédiat |
| 2. Ouverture de la fiche | Titulaire ou éditeur | Remplir la fiche C.3, numéro d'ordre | Le jour même |
| 3. Mesures d'urgence | Titulaire ou éditeur | Couper l'accès en cause (révoquer un certificat, désactiver un compte, couper la synchronisation ou Qarib), garder les traces | Le jour même |
| 4. Information croisée | Éditeur → officines touchées ; officine → éditeur | Prévenir l'autre partie (contrat, art. 8) | 24 heures au plus |
| 5. Évaluation | Titulaire et éditeur, avec le délégué à la protection des données | Données touchées, personnes, risque pour la vie privée | 48 heures |
| 6. Notification ANPDP | Le responsable du traitement (et le fournisseur de services au sens de l'art. 43) | Par le canal de l'ANPDP **[À VÉRIFIER : formulaire et canal, site en panne le 2026-12-13]** | Sans délai, 5 jours au plus (prudence) |
| 7. Information des personnes | Responsable du traitement | Si la violation peut porter atteinte à leur vie privée, sauf constat contraire de l'ANPDP | Sans délai |
| 8. Clôture | Titulaire ou éditeur | Mesures correctives, mise à jour de l'inventaire | — |

### C.3 Modèle de fiche de l'inventaire des violations

| Rubrique | Contenu |
|---|---|
| N° d'ordre | V-AAAA-NNN (sans trou) |
| Structure | Officine [nom, wilaya code et nom] / central / Qarib |
| Date et heure de la violation (si connue) | |
| Date et heure de la découverte ; par qui | |
| Nature | destruction / perte / altération / divulgation / accès non autorisé |
| Cause | vol, erreur, attaque, panne, intervenant, autre |
| Données touchées | catégories (patients, registre, ventes, employés…), sensibles : oui / non, chiffrées ou sous code : oui / non |
| Nombre de personnes (estimé) | |
| Conséquences possibles pour les personnes | |
| Mesures d'urgence prises | |
| ANPDP prévenue | oui / non ; date, heure, canal, référence ; sinon motif |
| Personnes prévenues | oui / non ; date, moyen ; sinon motif |
| Autre partie prévenue (éditeur ou officine) | date, heure |
| Mesures pour éviter le retour | |
| Clôture | date, signature du titulaire ou du responsable de l'éditeur |

L'inventaire est tenu **en ajout seul** (papier numéroté ou registre électronique) ; une fiche ne se supprime pas, elle se complète.
**Outil dans Tracodex : aucun aujourd'hui** (proposition à faire au titulaire, code sur go).

---

## D. Projets de déclaration ou de demande d'autorisation à l'ANPDP

### D.1 Textes [LU-JO] et limites

- Loi 18-07, art. 12 : « toute opération de traitement des données à caractère personnel, est soumise à une déclaration préalable à
  l'autorité nationale ou à son autorisation ».
- Art. 13 : déclaration « par voie électronique » possible ; récépissé « immédiatement ou, au plus tard, dans les quarante-huit (48)
  heures » ; mise en œuvre « dès réception du récépissé » ; déclaration unique pour des traitements « ayant des finalités identiques ou
  liées entre elles ».
- Art. 14 : contenu de la déclaration (9 rubriques, reprises en D.2 et D.3) ; toute modification « sans délai ».
- Art. 15 : déclaration simplifiée pour les catégories fixées par l'autorité (liste non lue).
- Art. 17 : passage au régime d'autorisation en cas de « dangers manifestes ».
- Art. 18 : données sensibles (santé) : interdiction, sauf consentement exprès, disposition légale ou **autorisation de l'autorité**.
- Art. 44 : transfert à l'étranger sur autorisation : **aucun transfert prévu**.
- Sanctions : art. 56 (défaut de déclaration), art. 57 (données sensibles), à apprécier par le juriste.

**Les formulaires officiels de l'ANPDP n'ont pas été lus** : le site (anpdp.dz) répondait par une erreur 500 et l'espace des
responsables de traitement ne répondait pas le 2026-12-13. Selon des sources secondaires, un portail de pré-déclaration et de demandes
d'autorisation existe depuis août 2023 **[SECONDAIRE]**. Les projets ci-dessous suivent l'art. 14 et seront recopiés dans le formulaire
officiel quand il sera accessible.

### D.2 Projet pour l'officine (responsable du traitement)

| Rubrique (art. 14) | Projet |
|---|---|
| 1. Responsable | Officine [nom], titulaire [nom], adresse, commune, wilaya [code et nom] ; délégué à la protection des données : [À COMPLÉTER, voir QE7] |
| 2. Finalités | Délivrance et suivi des produits pharmaceutiques ; tiers payant (CNAS, CASNOS, conventions) ; registre des psychotropes (décret 19-379) ; facturation et obligations fiscales ; crédits des patients ; avis par SMS avec accord ; sauvegarde et consultation à distance par le serveur central (si activé) |
| 3. Personnes et données | Patients : identité, téléphone, n° d'assuré, organisme, ayants droit, date de naissance, produits délivrés, ordonnances (images), dettes ; porteurs du registre (nom, adresse, pièce) ; médecins prescripteurs ; employés ; fournisseurs ; clients facturés. **Données sensibles : oui (santé)** |
| 4. Destinataires | Organismes de sécurité sociale (Chifa), autorités de contrôle sur demande (DSP, commission de wilaya pour les psychotropes, administration fiscale), éditeur comme sous-traitant (données sous code) |
| 5. Transfert à l'étranger | **Aucun** |
| 6. Durées | Fiscal : 6 ans [À VÉRIFIER : 6 ou 10 ans] ; registre des psychotropes : 5 ans après clôture (décret 19-379, art. 33) ; ordonnance de psychotrope : 2 ans (art. 34) ; autres ordonnances : [À VÉRIFIER] ; patients inactifs : **aujourd'hui sans limite, durée à fixer (QE9)** |
| 7. Droits des personnes | Au comptoir, auprès du titulaire ; réponse sous 10 jours (art. 35) |
| 8. Sécurité | Comptes nominatifs et droits, journaux en ajout seul et chaînés, sauvegardes, masquage des noms pour les employés sur le registre, ordonnances jamais envoyées au central ; sauvegardes chiffrées dès la création de la clé de restauration du titulaire (2026-12-13) |
| 9. Interconnexions, sous-traitance | Sous-traitance à l'éditeur (contrat partie B) ; lecture des volets Chifa |
| Base légale des données de santé (art. 18) | **[À COMPLÉTER PAR LE JURISTE]** : disposition légale (dispensation, registre), consentement exprès ou autorisation de l'ANPDP |

Recommandation : **une déclaration type** préparée par l'éditeur (ou par le syndicat), que chaque officine dépose à son nom ; demander à
l'ANPDP si une déclaration simplifiée (art. 15) ou une procédure groupée est possible.

### D.3 Projet pour l'éditeur

Deux volets : **sous-traitant** pour la synchronisation (pas de déclaration propre en principe, registre art. 41 bis 2 ; **à confirmer**,
QE1) ; **responsable du traitement** pour ses propres services (réseau d'officines, pharmacies de garde, Qarib, comptes des officines et
des intervenants).

| Rubrique (art. 14) | Projet |
|---|---|
| 1. Responsable | [raison sociale de l'éditeur], adresse, RC, NIF ; délégué [À COMPLÉTER] |
| 2. Finalités | (a) serveur central pour le compte des officines ; (b) réseau d'officines (consultation du stock entre officines) ; (c) tableau des pharmacies de garde ; (d) Qarib : information du patient sur les officines, mise de côté sans prix ; (e) gestion des comptes des titulaires et des intervenants |
| 3. Personnes et données | (a) voir D.2, sous code ; (b) officines, comptes des titulaires ; (c) officines (données publiques) ; (d) patients de Qarib : téléphone (chiffré au repos), pseudonyme, officines choisies, ordonnance (si la photo est ouverte : chiffrée de bout en bout pour l'officine, effacée 7 jours au plus après réception) ; **données sensibles : oui** pour (a) et (d) |
| 4. Destinataires | Officines choisies par le patient (d) ; officines du réseau (b) ; aucun tiers commercial |
| 5. Transfert à l'étranger | **Aucun** ; hébergement en Algérie |
| 6. Durées | Journal des consultations du réseau : détail 92 jours, résumés 6 ans civils ; compte Qarib fermé après 2 ans sans connexion ; photo d'ordonnance 7 jours au plus ; journal d'accès de la vitrine : 30 jours ; données d'une officine partie : 6 ans [À VÉRIFIER] |
| 7. Droits | Contact de l'éditeur (adresse postale, courriel) ; suppression du compte Qarib par le patient |
| 8. Sécurité | Voir annexe 2 de la partie B ; chiffrement de bout en bout des photos d'ordonnance |
| 9. Interconnexions | Central ↔ officines ; Qarib ↔ officines |
| Données de santé (art. 18) | **Demande d'autorisation** à l'ANPDP pour (a) et (d) (recommandation de l'éditeur) |

---

## E. Questions ouvertes au juriste

Chaque question porte la recommandation de l'éditeur (ce que le logiciel garde en attendant). Les numéros entre parenthèses renvoient à
l'inventaire des 99 points de l'éditeur.

| N° | Question | Recommandation de l'éditeur |
|---|---|---|
| QE1 | L'éditeur est-il sous-traitant (synchronisation) et responsable du traitement (réseau, gardes, Qarib) ? Quelles formalités pour chacun ? (46) | Contrat de sous-traitance pour la synchronisation ; déclaration et demande d'autorisation propres pour les autres services |
| QE2 | Base légale du traitement des données de santé par l'officine (art. 18) : la dispensation et le registre sont-ils des « dispositions légales qui le consacrent », ou faut-il le consentement exprès ou l'autorisation de l'ANPDP ? Portée de l'exception de l'art. 5 (suivi thérapeutique individuel) | Demander l'autorisation de l'ANPDP par prudence ; information affichée en officine |
| QE3 | Information des patients (art. 32) : affiche en officine suffisante ? Contenu ? (52) | Affiche et note remise sur demande ; modèle à rédiger avec le juriste |
| QE4 | Synchronisation sous code (pseudonymisation) : suffisante, ou faut-il le chiffrement au central avant toute mise en service ? (58) | Pseudonymiser ; ne pas mettre le central en service avec des données réelles avant l'avis |
| QE5 | Le délai de 5 jours (art. 45 bis 8) s'applique-t-il à une officine ou à l'éditeur ? L'officine est-elle « fournisseur de services » au sens de l'art. 43 ? | Appliquer 5 jours au plus et la procédure C partout |
| QE6 | Le central et Qarib sont-ils « fournisseurs de services » au sens de la loi 09-04 (art. 11, conservation des données de trafic) ? Durée imposée ? (64, 65) | Garder les durées actuelles (92 jours, 30 jours) en attendant ; aucune purge plus courte |
| QE7 | Délégué à la protection des données (art. 41 bis) : un délégué commun à plusieurs officines (proposé par le syndicat ou par l'éditeur) est-il accepté ? Qualités exigées ? (51) | Proposer un délégué commun, validé par l'ANPDP |
| QE8 | Carnet automatisé (art. 41 bis 3) : le texte réglementaire est-il paru ? Le « motif » doit-il être saisi par l'employé pour chaque consultation ? (51 ter) | Voir l'étude `etude-carnet-registre-loi-25-11.md` ; rien coder avant le texte, sauf les étapes sans regret |
| QE9 | Durée de conservation des fiches de patients inactifs (art. 9) (62) | Fixer une durée (proposition : 6 ans après le dernier passage, sauf obligation plus longue) et la déclarer |
| QE10 | Durée de conservation des ordonnances hors psychotropes (63) ; des échanges hors psychotropes (75) ; des sauvegardes du central (98) | Au moins 2 ans pour les ordonnances ; 6 ans pour les échanges ; sauvegardes : alignées sur la durée fiscale |
| QE11 | Données d'une officine partie : qui garde le fiscal, combien de temps, à quel titre ? (59) | Archive remise au titulaire ; copie au central 6 ans au minimum, sans autre usage |
| QE12 | Réponse à une autorité (police, justice, impôts) sans le titulaire ; secret professionnel (56) | L'éditeur ne peut rien ouvrir de lisible : le dire dans le contrat ; transmettre toute demande au titulaire |
| QE13 | Titulaire indisponible (décès, incapacité) : qui accède aux données ? (57) | Suppléant facultatif désigné à l'avance |
| QE14 | Valeur d'une acceptation électronique (case cochée et journalisée) pour les chartes et les contrats (loi 26-02, art. 2, 7, 16, 54 à 61) (67, 80) | Garder l'acceptation journalisée, liée à l'empreinte du texte exact ; faire re-signer à chaque nouvelle version |
| QE15 | Hébergement en Algérie : aucun texte lu ne l'impose pour les données de santé, seul l'art. 44 vise les transferts. Confirmer qu'aucun agrément d'hébergeur n'est exigé (55) | Héberger en Algérie par prudence ; e-mails par un fournisseur en Algérie |
| QE16 | Échange de médicaments non psychotropes entre officines : cadre légal (29) ; recherche dans le stock des confrères (28) | Garder l'échange des non psychotropes, psychotropes exclus ; recherche réseau désactivée par défaut |
| QE17 | Publicité auprès des pharmaciens (offre de passage, parrainage) (77) ; commission sur des médicaments remboursés (78) | Ni parrainage ni commission avant avis |
| QE18 | Langue des documents remis au patient (tickets, factures, affiches, chartes) : l'arabe est-il obligatoire ? | Prévoir l'arabe ; faire relire les textes |
| QE19 | Dépôt du logiciel (droit d'auteur, ONDA) et clause de cession des droits dans les contrats des développeurs (79) | Dépôt avant diffusion large ; clause à rédiger |
| QE20 | Le texte consolidé de la loi 18-07 après la loi 25-11 : la lecture de l'éditeur (art. 41 bis à 41 bis 3 applicables à tout responsable ; titre V bis réservé au pénal) est-elle juste ? (53) | Retenir cette lecture en attendant |
