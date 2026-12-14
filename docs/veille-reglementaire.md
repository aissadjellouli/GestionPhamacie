# Veille réglementaire (Algérie)

> Recherche du 2026-12-13, demandée par le titulaire. Textes officiels téléchargés depuis l'Algérie et lus en texte intégral quand c'est
> indiqué « lu » ; le reste vient d'articles de presse ou de sites d'éditeurs, donc **à vérifier**. Aucun code n'a été modifié.
> Voir aussi : [fhir.md](fhir.md) (sérialisation), [engagement-confidentialite-intervenant.md](engagement-confidentialite-intervenant.md)
> (loi 18-07 et loi 25-11).

## 1. Registre des psychotropes — décret exécutif 19-379 du 31/12/2019 (JO n° 1 du 5/01/2020), modifié par le 21-196 du 11/05/2021 (JO n° 36) — **lu**

| Article | Règle | Tracodex aujourd'hui | Écart |
|---|---|---|---|
| 9 (21-196) | Bon de commande des psychotropes **séparé**, signé, avec griffe, n° d'inscription à l'Ordre et **n° d'agrément de l'officine** ; pro forma électronique permis, original papier remis à la livraison | **Fait (script 250)** : bon séparé (pages à part du même PDF), agrément et n° d'Ordre de l'officine (Registre › Obligations, titulaire), cases signature, griffe et cachet ; édition tracée | Original papier signé : geste de l'officine |
| 10-11 | Facture séparée ; à la réception : conformité au bon, lot, quantité, péremption ; mention « service fait » | **Fait (script 250)** : contrôle en 4 points par réception de psychotropes, « service fait » ou réserves (observation obligatoire), journalisé, rappel tant qu'il manque | Mention, date, signature et griffe sur la facture papier : geste de l'officine |
| 16 (21-196) | Ordonnance en 3 exemplaires (blanc, jaune, rose) seulement pour les psychotropes « **à risque avéré** », dont la liste est fixée par arrêté conjoint ; prescription limitée à 3 mois | **Fait (script 250)** : liste de l'arrêté du 11/08/2021 (24 présentations) reconnue par le code DCI du n° d'enregistrement ; le titulaire peut marquer ou retirer un produit (motif, journal) | Correspondance code DCI ↔ produits du catalogue **[À VÉRIFIER]** sur les vraies données |
| 26 | Dispensation des produits « à risque avéré » sur présentation des exemplaires blanc et jaune ; sort de chaque exemplaire (tiers payant : blanc à la caisse, photocopie au patient, jaune gardé) | **Fait (script 250)** : à la caisse, case « exemplaires blanc et jaune présentés » obligatoire, sort des exemplaires rappelé, attestation gardée (nom, poste, heure) | Contrôle physique des exemplaires : geste du pharmacien |
| 27 | Ordonnance valable 3 mois ; quantité délivrée selon le mois de présentation (3, 2 ou 1 mois) | **Fait (script 250)** : ordonnance de plus de 3 mois (ou sans date) refusée à l'encaissement ; durée prescrite au-delà du mois de présentation : alerte qui exige un valideur | Quantité comparée à la **durée de traitement saisie** (posologie non saisie) |
| 29 | **Échanges de psychotropes entre officines permis**, par **décharge** (nature, quantité), **notifiés à la commission de wilaya** (et à la commission nationale) | Échanges de psychotropes **désactivés par défaut** (réglage E3) ; **script 250** : décharge DEC-AAAA-NNNN en 2 exemplaires, notification PDF, dates de signature et de dépôt, rappels, récapitulatif mensuel en option | Canal de notification : dépôt à la main (aucune plateforme) |
| 30 | Officine : **registre des entrées (annexe 12)** et **ordonnancier (annexe 13)** | **Fait (script 250)** : deux éditions distinctes aux colonnes des annexes ; donnée absente imprimée « à compléter » | « Date de soin » = date de prescription et contenu de la colonne « Prescription » **[À VÉRIFIER]** auprès de la DSP |
| **32** | Registres **informatisables** dans un logiciel « sécurisé et fiable », à condition d'une **impression quotidienne** du mouvement, **signée**, conservée 5 ans ; **édition immédiate** à la demande de l'inspection ; inscriptions sans blanc, rature ni surcharge | **Fait (script 250)** : impression du jour guidée (rappel des jours sans impression), édition « inspection » immédiate, chaque édition tracée (qui, quand, poste, empreinte SHA-256) | Signature et classement du papier : geste de l'officine |
| 33-34 | Conservation **5 ans** après clôture ; registres cotés et paraphés par la DSP ; exemplaire d'ordonnance gardé **2 ans** (art. 34) | Conservation 6 ans civils ; **script 250** : garde en base qui refuse d'effacer une ordonnance de psychotrope de moins de 2 ans | Conforme |
| **35** (21-196) | Inventaire physique des psychotropes **trimestriel** + annuel ; copie à la **commission de wilaya** | **Fait (script 250)** : comptage « Psychotropes (trimestriel) » dans l'inventaire, édition pour la commission (wilaya code + nom), date de dépôt notée, rappel des trimestres non déposés | Conforme |
| 36 (21-196) | Écarts d'inventaire **signalés et justifiés** | **Fait (script 250)** : justification par le titulaire (10 caractères au moins, définitive) ; édition trimestrielle refusée tant qu'un écart n'est pas justifié | Conforme |

### 1 bis. Échange de psychotropes entre officines : décharge et notification (art. 29, 38, 39) — **lu**

- **Décharge** : précise la nature et la quantité des produits échangés. Aucun modèle officiel trouvé.
- **Notification** : quantités notifiées à la **commission de wilaya** placée auprès du DSP (art. 38) ; si les deux officines sont dans
  des wilayas différentes, aux deux commissions, qui informent la commission nationale ; la commission nationale est informée « dans tous
  les cas ». **Ni forme, ni délai, ni canal** fixés : renvoyés à un arrêté (art. 39).
- **Webservice** : aucun trouvé. En 2021, le SNAPO signalait qu'aucun arrêté n'avait installé la commission ; la presse évoque un **projet**
  de plateforme numérique des mouvements de psychotropes, non ouverte. Donc aujourd'hui : **dépôt à la main** (papier à la DSP).
- Décision du titulaire (2026-12-13) : **prévoir** décharge et notification dans Tracodex, dans le lot « registre des psychotropes »
  (réglage d'échange toujours fermé par défaut) :
  - **D1** une notification par échange, récapitulatif mensuel en option ;
  - **D2** chaque officine notifie la commission de sa propre wilaya ;
  - **D3** l'échange n'est pas bloqué : décharge « à signer » avec rappel jusqu'à ce qu'elle soit marquée signée ;
  - **D4** livrables : décharge PDF en 2 exemplaires (officines, agrément, wilaya code + nom, pharmacien et n° d'Ordre, produit,
    n° d'enregistrement, lot, péremption, quantité, date, signatures et cachets) ; notification PDF à déposer à la DSP, date de dépôt
    notée et rappel tant qu'elle manque ; adaptateur « commission » factice pour une future plateforme.
- **Format de la décharge** (validé le 2026-12-13 ; aucun modèle officiel trouvé, le décret n'en annexe pas) : A4 portrait,
  2 exemplaires (1/2 cédante, 2/2 bénéficiaire) ; titre et référence à l'art. 29 ; **n° de décharge sans trou propre à chaque officine**
  (DEC-AAAA-NNNN), repris dans le registre des psychotropes ; date et heure ; les deux officines côte à côte (nom, n° d'agrément, adresse,
  wilaya code + nom, pharmacien, n° d'inscription à l'Ordre) ; tableau : désignation (DCI, dosage), forme, n° d'enregistrement, lot,
  péremption, quantité **en chiffres et en lettres** ; total ; motif ; remis par / reçu par ; cachets, griffes et signatures des deux
  officines ; rappel de la notification à la commission de wilaya ; référence Tracodex et pagination. **Français seulement** au départ
  (arabe si la DSP le demande) ; **aucun nom de patient**. Si la DSP impose un modèle local, il remplace celui-ci.

### 1 ter. Ce que fait le script 250 (2026-12-13) et ce qui reste à vérifier

- **Loi 23-05** (JO n° 32 de 2023) modifiant la loi 04-18 du 25 décembre 2004, art. 5 bis 7 : « Le pharmacien est tenu d'informer
  immédiatement les services de santé territorialement compétents, de toute ordonnance qui ne satisfait pas aux prescriptions fixées
  par la réglementation en vigueur. » Fait : Registre › Signalements DSP (motif, description, ordonnance, prescripteur, patient
  facultatif), PDF à déposer, date et mode de transmission notés une fois. Distinct du signalement d'une ordonnance Tracodex Qarib.
- **Choix prudents pris sans le titulaire** (à confirmer) : n° d'agrément et d'Ordre gardés dans l'officine (non envoyés au central) ;
  éditions portant des noms de patients derrière le mot de passe d'export, noms abrégés hors titulaire ; ordonnance expirée : refus
  sans forçage ; l'attestation des exemplaires vaut 30 minutes pour la vente.
- **[À VÉRIFIER]** auprès de la DSP : sens de « date de soin » (annexe 13, pris = date de prescription) ; contenu de la colonne
  « Prescription » (pris = n° d'ordonnance) ; adresse et n° d'identité du malade, aujourd'hui « à compléter » quand ils ne sont pas saisis
  (seul le porteur a ces champs) ; forme exigée de la notification et de l'inventaire trimestriel (aucun modèle trouvé).

## 2. Hébergement et transfert des données — loi 18-07 — **lu**

- **Article 44** : un transfert de données personnelles vers un État étranger exige **l'autorisation de l'ANPDP** et un niveau de
  protection suffisant dans cet État. **Article 67** : 1 à 5 ans d'emprisonnement et 500 000 à 1 000 000 DA d'amende.
- **Article 45** : dérogations (consentement exprès de la personne, sauvegarde de sa vie, intérêt public, contrat…).
- **Aucun texte lu n'impose d'agrément d'hébergeur de données de santé ni d'héberger en Algérie** ; ces affirmations ne viennent que
  de sites d'éditeurs. Conséquence pratique : un central hébergé **hors d'Algérie** exigerait l'autorisation de l'ANPDP ; hébergé **en
  Algérie**, l'article 44 ne s'applique pas. Recommandation : héberger le central en Algérie.

## 3. Ordonnance électronique — loi 23-05 (JO n° 32 de 2023) — **lu** ; état du répertoire : presse

- **Correction (2026-12-13)** : la loi 23-05 modifie la **loi 04-18 sur les stupéfiants**, pas la loi 18-11 sur la santé. Son art. 5 bis 7
  oblige le pharmacien à **signaler à la DSP toute ordonnance non conforme** (à comparer avec l'état « Signalée » de Tracodex).
- La loi de 2023 crée un **répertoire national électronique** des prescriptions de stupéfiants et psychotropes auprès du ministère de
  la Santé. Selon la presse (fin 2026), il **n'est pas opérationnel** et son **texte d'application n'est pas publié** ; l'Ordre et le SNAPO
  demandent un calendrier.
- Tracodex : adaptateur factice, rien transmis. Garder factice jusqu'au texte d'application.

## 4. Facture électronique — **à vérifier**

- Aucun calendrier officiel ni standard national de facture électronique : **rien dans la loi de finances 2026 ni dans les JO 2026
  jusqu'au n° 85** (lu).
- **Correction (2026-12-13)** : les obligations des logiciels ne sont pas à l'article 111 (déclarations en ligne) mais aux articles 58,
  74, 81, 82 et 109 de la loi de finances 2026 (loi n° 25-17, JO n° 88 du 31/12/2025) — voir § 8.
- Projet de loi de finances 2027 (amende par logiciel ou système de caisse) : **non paru** au JO à ce jour.

## 5. Langue des documents — **à vérifier**

- Le décret exécutif 05-468 du 10/12/2005 (mentions de la facture) vise la loi 91-05 sur la généralisation de la langue arabe ; aucun
  texte lu n'impose explicitement une facture ou un ticket en arabe. Le ticket de caisse suffit pour le consommateur, la facture est due
  s'il la demande. À trancher par la Direction du commerce de wilaya ou le juriste.

## 6. Cahier des charges des logiciels d'officine

- **Non publié.** Un article de presse indique que la CNAS et des acteurs du secteur ont rédigé un cahier des charges destiné aux éditeurs
  de logiciels de gestion d'officine, sans le publier. Aucune procédure d'homologation publique trouvée.
- Textes d'exercice de l'officine (recueil de 2016, **lu** pour le sommaire) : arrêté n° 02 du 15/01/2005 (installation, ouverture,
  transfert), arrêté n° 67 du 09/07/1996 (exercice personnel), **arrêté n° 52 du 10/07/1995 fixant la liste des marchandises autorisées
  à la vente en officine** (utile pour les familles de produits du logiciel) ; aucune règle sur les logiciels.
- Démarche : la question est déjà la « question préalable » de la fiche SNAPO ; la poser aussi à la CNAS et à l'Ordre.

## 6 bis. Intégration de CHIFA (recherche du 2026-12-13) — sources publiques, **aucune spécification officielle**

- **Constaté (site CNAS)** : CHIFA-OFFICINE est le logiciel de la CNAS installé dans les officines conventionnées ; il lit et met à jour
  la carte, signe les factures avec le token (clé USB fournie par la CNAS), charge les versions et la liste noire. Depuis 2025 il
  réactive aussi la carte et met à jour les ayants droit (presse).
- **Non trouvé** : portail développeurs, API publique, spécification du token ou de la carte, procédure d'agrément des éditeurs.
  La presse parle d'un cahier des charges CNAS pour les éditeurs, non publié. Une source de 2017 cite un VPN sécurisé et un échange
  « Chifa_Web » entre la CNAS et ses partenaires (indicatif).
- **Sites d'éditeurs** (non vérifiable) : « génération du fichier Chifa au format CNAS », « synchronisation du catalogue CNAS ».
- **Tracodex aujourd'hui** : lecture seule d'une copie de `STOCK.mdb` de CHIFA-Officine (script 206), sans écrire dans CHIFA ; envoi
  des produits vers CHIFA-Officine **bloqué** en attente de la CNAS (points 7, 8, 21, 22, 23 de l'inventaire).
- Voies possibles, de la plus sûre à la moins sûre : (1) **convention écrite avec la CNAS** (direction des systèmes d'information)
  donnant le format d'échange ou l'API ; (2) échange de **fichiers** au format fourni par la CNAS (import / export) ; (3) lecture seule
  de la base de CHIFA-Officine (déjà fait) ; **jamais** d'écriture directe dans la base de CHIFA-Officine, ni d'usage du token ou de la
  carte par Tracodex sans accord écrit.

## 7. Autres textes repérés

- **Loi n° 26-02 du 17/02/2026** (JO n° 14) sur les services de confiance et la signature électronique : téléchargée, **non encore
  analysée** (valeur des journaux scellés et de l'acceptation électronique).

## 8. Vérification complète du 2026-12-13 — écarts classés par gravité

Textes lus au Journal officiel (joradp.dz, depuis l'Algérie) ; rapports détaillés avec citations gardés hors dépôt dans
`C:\MesAtlassian\demo-tracodex\rencontre-snapo\veille-2026-12-13\` (A santé, B fiscal, C données). « Lu » = texte officiel ;
« secondaire » = autre source.

### Critique (obligation datée ou sanction pénale)

| # | Texte | Obligation | Tracodex | Écart |
|---|---|---|---|---|
| C1 | **LF 2026** : art. 51 bis du code des TCA (art. 58), art. 20 ter et 51 sexies du CPF (art. 74, 81), art. 64 CPF (art. 82) ; **en vigueur le 1/1/2027** (art. 109) — lu | Le contribuable qui enregistre ses ventes sans facture par un **logiciel de caisse** présente un **engagement de l'éditeur** (ou un certificat d'un organisme habilité) attestant **inaltérabilité, sécurisation, conservation et archivage** ; modèle fixé par arrêté (**non paru** au n° 85) ; l'éditeur présente à l'administration, sur demande, **codes, données, traitements, documentation** ; documentation des traitements gardée jusqu'à la fin de la **6e année** | Journaux chaînés, tickets numérotés, export d'audit « csv-v1 » | **Pas d'engagement de l'éditeur, pas de dossier technique fiscal** ; format d'export non encore fixé |
| C2 | **Loi 18-05** (commerce électronique), art. 3 — lu | « est interdite toute transaction par voie de communications électroniques portant sur […] les produits pharmaceutiques » | Qarib fermée par défaut (réservation, prix) | Réservation en ligne avec prix : **à trancher par le juriste avant toute ouverture** |
| C3 | **Décret 19-379**, annexes 12 et 13 (JO n° 1 de 2020) — lu | Registre des entrées : date, n° facture, fournisseur, désignation, quantité, lot, **péremption, PPA, observation** ; **ordonnancier mensuel** : date, n° d'ordre, spécialité, **forme, conditionnement**, quantité, **date de soin**, malade (nom, **adresse, n° d'identité**), prescripteur (nom, **adresse**) | **Fait (script 250)** : deux éditions aux colonnes des annexes | Voir § 1 ter (« date de soin », adresse et identité du malade) |
| C4 | **Arrêté interministériel du 11/08/2021** (JO n° 61) ; décret 19-379 art. 16, 26, 27, 34 — lu | Psychotropes « à risque avéré » (24 présentations) : ordonnance en 3 exemplaires, dispensation sur blanc + jaune ; validité 3 mois et **quantité selon le mois de présentation** ; exemplaire gardé **2 ans** | **Fait (script 250)** : liste, exemplaires à la caisse, validité et mois de présentation, garde de 2 ans | Voir § 1 ter |
| C5 | **Loi 18-07**, art. 18, 39, 43 — lu | Données de santé : consentement exprès, texte légal ou **autorisation de l'ANPDP** ; **contrat écrit de sous-traitance** ; violation : prévenir l'ANPDP et la personne **sans délai**, **inventaire des violations** | Accord SMS seulement ; ni contrat, ni procédure de violation | Déclaration ANPDP, contrat, procédure et inventaire des violations à préparer |

### Important

| # | Texte | Écart |
|---|---|---|
| I1 | **CPF art. 64, rédaction de la LF 2025 (loi 24-08, art. 99, JO n° 84 du 26/12/2024) — lu** : « les livres […], les documents comptables ainsi que les pièces justificatives, notamment les factures d'achats […] doivent être conservés pendant le délai de **dix (10) ans** prévu par l'article 12 du code du commerce » ; les autres documents soumis au contrôle : **six (6) ans** | Tracodex garde 6 ans : **passer à 10 ans** pour ventes, tickets, factures, journal fiscal et clôtures (décision du 2026-12-13, désormais fondée sur le texte officiel). **Fait le 2026-12-13** : script 246 (officine, 10 au minimum) et central 135 (aucune purge avant 10 années civiles) |
| I1 bis | **Code du timbre art. 100 et 258 quinquies, rédaction de la LF 2025 (art. 46 et 47) — lu** : quittance de somme payée **en espèces** : par tranche de 100 DA, 1 DA (somme de 301 à 30 000 DA), 1,5 DA (30 001 à 100 000 DA), 2 DA (au-delà), **minimum 5 DA** ; **paiement électronique dispensé** (art. 258 quinquies) | Tracodex ne calcule aucun droit de timbre : **savoir si le ticket de l'officine est une « quittance » soumise** (comptable) ; si oui, calcul sur la part payée en espèces, ligne sur le ticket et le journal fiscal. **Codé le 2026-12-13, désactivé par défaut** (script 247, réglage de l'éditeur et du titulaire) ; ajout au montant payé [À VÉRIFIER comptable] |
| I2 | Code des TCA art. 9, 21, 23 (édition 2017) | Taux 9 % absent ; laits infantiles et fauteuils roulants exonérés ; médicament exonéré **seulement s'il est à la nomenclature** ; « parapharmacie 19 % » trop large. **2026-12-13** : 9 % disponible, alerte non bloquante « 0 % hors nomenclature » (script 249) ; laits infantiles, fauteuils roulants [À VÉRIFIER comptable] |
| I3 | Décret 05-468 art. 3 et 10 — lu | Factures de l'éditeur « sans mention de taxe » non conformes ; correction « version + 1 » non prévue : seule la mention « facture annulée » existe ; mentions de l'art. 3 à vérifier. **2026-12-13** : correction « version + 1 » retirée, remplacement seul (script 246) |
| I4 | Décret 26-381 (JO n° 85 du 6/12/2026, **nouveau**) — lu | Compléments alimentaires vendus seulement par le réseau pharmaceutique (6 mois) ; n° d'attestation de classification sans champ |
| I5 | Loi 18-07 art. 9, 35 ; loi 09-04 art. 11 — lu | Patients inactifs gardés sans limite ; pas de procédure d'accès et de rectification (10 jours) ; central « fournisseur de services » ? données de trafic 1 an contre 30 jours. **2026-12-13** : anonymisation des patients inactifs codée, désactivée par défaut (script 248) |
| I6 | Loi 23-05, art. 5 bis 7 — lu | Signalement à la DSP des ordonnances non conformes : à comparer avec l'état « Signalée » |

### Mineur ou documentaire

- Loi 26-02 : chartes cochées = signature électronique simple, recevable, sans valeur de signature manuscrite ; vérifier que
  l'acceptation est liée à l'empreinte du texte exact. **Fait le 2026-12-13** (script central 135 : signatures et adhésions des réseaux ;
  vitrine et réglage patient déjà liés ; consentement de l'application patient [À VÉRIFIER, lot Qarib]).
- Wilaya 68 : « Bou Saâda » au décret 26-206. **Fait le 2026-12-13** (scripts 249 et central 135 ; `regles-metier.md` corrigé pour la
  wilaya 65 « Aïn Ouessara »). La commune chef-lieu reste « Bou Saada » dans le référentiel des communes (non visée par la décision).
- Arrêté n° 52 de 1995 (secondaire) : catégories vétérinaire et chimique non thérapeutique absentes des familles. **Ajoutées le
  2026-12-13** (script 249).
- Pas d'écart : hébergement en Algérie (aucun texte, seul l'art. 44 vise les transferts), droit d'auteur (dépôt ONDA = preuve), marges
  (barème non lisible : ne rien coder), antibiotiques (aucune liste officielle).

### Toujours inconnu

Droit de timbre sur les paiements en espèces (art. 100 non lu) ; langue des tickets et factures ; tranches du décret 98-44 (JO scanné) ;
arrêtés des commissions de wilaya ; modèle de l'engagement de l'éditeur ; formulaires de l'ANPDP (site en panne) ; loi de finances 2027.

## 9. Qarib : service de recherche d'officine sans prix ni vente (2026-12-13)

Rôle voulu par le titulaire : **ne jamais donner de prix** ; seulement trouver l'officine qui peut honorer une ordonnance ou qui dispose
d'un produit vendu sans ordonnance quand la loi le permet ; la délivrance se fait **à l'officine**.

| Texte (lu au JO) | Ce qu'il dit | Conséquence pour Qarib |
|---|---|---|
| Loi 18-05, art. 3 | Interdit « toute transaction par voie de communications électroniques portant sur […] les produits pharmaceutiques » | Pas de vente, de commande, de paiement ni de livraison par Qarib |
| Loi 18-05, art. 6 | Commerce électronique : un e-fournisseur « propose ou assure […] à distance […] la fourniture de biens » ; **précommande** : « engagement de vente […] en cas d'indisponibilité du produit » ; publicité électronique : annonce visant à « promouvoir la vente » | Une **information de disponibilité**, sans prix ni engagement, n'est pas une fourniture à distance ; une **réservation qui engage l'officine** pourrait être lue comme une précommande : **risque** |
| Loi 18-11, art. 249 | L'officine est le lieu de « dispensation au détail des produits pharmaceutiques » | Conforme si la délivrance reste au comptoir |
| Loi 18-11, art. 187 | Dispensation « dans d'autres lieux non autorisés » assimilée à l'exercice illégal | Jamais de livraison |
| Loi 18-11, art. 237 à 240 | Publicité des produits pharmaceutiques réservée aux fabricants et sociétés de promotion, sur autorisation ; celle des produits sans prescription obligatoire seulement **vers les professionnels** ; le ministère fixe la liste de ces produits | Aucune mise en avant d'un produit, d'une marque ou d'une officine ; réponse neutre à la recherche du patient ; la liste officielle des produits sans ordonnance reste à obtenir |
| Loi 18-07, art. 18 | Données de santé : consentement exprès, texte légal ou autorisation de l'ANPDP | Une recherche par ordonnance (photo ou liste) touche des données de santé |

**Conclusion** : aucun texte lu n'interdit un service d'**information** sans prix, sans commande et sans paiement ; aucun ne
l'autorise expressément. Le code de déontologie (décret 92-276, JO n° 52 de 1992) n'a pas pu être lu (JO scanné) : sollicitation de
clientèle et compérage restent à vérifier. **Avis écrit de l'Ordre et du juriste avant ouverture** (inventaire, points 27, 30, 31).

Décision du titulaire (2026-12-13) : recommandations validées, **lot Qarib à part** ; la **mise de côté est gardée**, sous une forme qui
ne fait pas d'elle une vente : aucun prix, aucun paiement ni acompte, aucune obligation pour le patient, durée courte, délivrance décidée
au comptoir par le pharmacien après lecture de l'ordonnance originale (il peut refuser), psychotropes exclus. Sans prix ni paiement, il n'y
a ni contrat de vente ni « engagement de vente » au sens de l'art. 6 de la loi 18-05 ; à confirmer par le juriste.

Garde-fous retenus (code sur go) : aucun prix, nulle part ; ordre des officines neutre (distance), jamais payant ni sponsorisé ; aucune notification de promotion ; psychotropes
exclus de la recherche ; produits sans ordonnance limités à la liste officielle quand elle sera obtenue ; recherche par ordonnance
sans photo tant que le consentement et l'ANPDP ne sont pas réglés.

**Codé le 2026-12-13 (lot « Qarib conforme », en local, non commité ; règles : `docs/regles-metier.md` « Tracodex Qarib conforme »)** :
aucun prix nulle part (script central 137, tests d'architecture) ; mise de côté sans prix, sans paiement, sans obligation, durée limitée et
libération automatique, dite à l'écran ; psychotropes exclus aussi par la classe au central ; classement par distance, ordre neutre dans
une commune, lot « promotions » abandonné ; produits sans ordonnance : filtre prudent (libre, non remboursable, non sensible) en attendant
la liste officielle **[À VÉRIFIER liste officielle]** ; Qarib **fermé par défaut** (central, service patient sans état reçu, application) ;
consentements liés à l'empreinte SHA-256 du texte accepté (script qarib 008). Reste ouvert : avis de l'Ordre et du juriste, relecture des
textes (arabe compris), ANPDP, déontologie (décret 92-276) **[À VÉRIFIER]**.

## 10. Sources de données : pharmacies de garde et nomenclature (2026-12-13)

### Pharmacies de garde — arrêté du 20/08/2014 (JO n° 54 du 21/09/2014) — **lu**

- **Horaires (art. 2)** : vendredis et jours fériés de 8 h à 19 h ; nuit de 19 h à 8 h ; ouverture normale continue de 8 h à 19 h
  (jusqu'à 22 h avec l'accord du DSP). Moins de 4 officines dans la commune : garde de jour seulement les vendredis et fériés (art. 5).
- **Qui fait la liste (art. 3)** : le **DSP de wilaya**, par commune, **15 jours avant chaque mois**, avec les représentants des pharmaciens.
- **Diffusion (art. 6)** : affichage (commune, daïra, DSP, établissements de santé, officines) et « le cas échéant » presse ou « tout autre
  moyen approprié » ; contenu : **noms, adresses et téléphones** ; copie à la section ordinale.
- **Remplacement (art. 8)** : demande au DSP une semaine avant. Exemption (art. 7) : maladie, grossesse au 3e trimestre.
- **Canal numérique** : **aucune API ni liste nationale**. Certaines DSP publient un tableau sur leur site (Béjaïa, Bouira : documents de
  2023 trouvés) ; des annuaires privés reprennent les listes.
- **Tracodex** : tableau de garde au central (scripts centraux 063, 064) saisi par un **responsable de zone** ou importé d'une **liste
  officielle en CSV** contrôlée puis publiée par l'éditeur ; chaque officine confirme ses gardes. **Conforme au mode de diffusion de
  l'arrêté**. Libellé aligné le 2026-12-13 : le type de code `week_end` s'affiche « vendredi » partout (écart corrigé).
- **Convention DSP (recherche du 2026-12-13)** : **aucune convention type** entre une DSP et une application trouvée. Historique : portail
  du ministère de la Santé ouvert en avril 2016 (`sante.gov.dz/garde/garde.php`, listes par wilaya et commune publiées 15 jours avant)
  → **répond 404** aujourd'hui (essai depuis l'Algérie) ; application « SIHA-DZ » annoncée en 2017 (pannes signalées, état actuel
  inconnu) ; la page « Pharmacie » du site du ministère ne contient plus de liste de garde. Les applications privées ne sont pas
  officielles. Conséquence : la convention est **à proposer** par l'éditeur (modèle à rédiger : objet, format et date de remise du
  tableau mensuel, usage limité à l'affichage, absence de données personnelles, durée, résiliation), en commençant par la DSP de la
  wilaya du titulaire, avec l'appui de la section ordinale et du SNAPO.
- **Voie recommandée** : convention avec chaque DSP (ou la section ordinale) pour recevoir le tableau mensuel (PDF ou tableur) et
  l'importer ; en attendant, saisie par le responsable de zone. Ne pas reprendre les annuaires privés (droits sur les données).

### Nomenclature nationale des produits pharmaceutiques — MIPH

- Publiée par le **ministère de l'Industrie pharmaceutique** en **fichier Excel** sur miph.gov.dz : édition mensuelle (versions citées
  par des sources secondaires : avril, juin, juillet et août 2026), plus les produits nouvellement enregistrés et deux annexes
  (non renouvelés, retraits).
- **Accès** : le site répond par une **erreur 500** à un téléchargement automatique (déjà constaté) : le fichier se télécharge **à la
  main dans un navigateur** par le titulaire.
- **Tracodex** : import du fichier Excel officiel (en vigueur, non renouvelés, retraits), création de produit depuis la nomenclature,
  psychotropes reconnus par leur DCI (Administration › Nomenclature). **Conforme**.
- Reprises par des tiers (dépôts GitHub, applications) : **ne pas les utiliser** (exactitude et droits non garantis ; inventaire,
  point 40 sur le droit de redistribuer).
- Le fichier sert aussi pour la TVA : un médicament n'est exonéré que s'il est **inscrit à la nomenclature** (§ 8, I2).

## Sources

| Texte | Source |
|---|---|
| Décret 19-379 consolidé | https://onlcdt.mjustice.gov.dz/wp-content/uploads/2025/06/19-379-fr.pdf |
| JO n° 36 de 2021 (décret 21-196) | https://avocatalgerien.com/wp-content/uploads/2021/05/F2021036.pdf |
| Loi 18-07 (JO n° 34 de 2018) | https://aece.dz/static/docs/Loi_n_18-07.pdf |
| Loi 25-11 (JO n° 48 de 2025) | https://www.douane.gov.dz/IMG/pdf/loi_18-07_du_24_07_2025_fr_dz.pdf |
| Décret 05-468 (facture) | https://univ-bejaia.dz/doc/vrdpo2018/Decret%20ex%C3%A9cutif%2005-468.pdf |
| JO n° 14 de 2026 (loi 26-02) | https://www.arpce.dz/fr/file/j5n3k2 |
| Recueil des textes de l'officine (2016) | https://sorpbatna.wordpress.com/wp-content/uploads/2019/02/recueil-textes-officne-2016b.pdf |
| Répertoire des ordonnances (presse) | https://www.algerie360.com/psychotropes-prescription-electronique-pharmaciens-cnop/ |
| Cahier des charges des LGO (presse) | https://www.lematindz.net/5018-le-systeme-de-la-carte-chifa-est-onoperant-voire-dangereux/ |
| Journal officiel (tous les JO cités au § 8) | https://www.joradp.dz/FTP/JO-FRANCAIS/AAAA/FAAAANNN.pdf (ex. F2025088 = LF 2026, F2020001 = décret 19-379 avec annexes, F2021061 = liste « à risque avéré », F2018028 = loi 18-05, F2026085 = décret 26-381) |
| Facture électronique (sites d'éditeurs) | https://buyini.com/blog/facturation-electronique-algerie-2026-loi-finances ; https://sindansolutions.com/blog/lois-2025-2026-2027-logiciels-entreprise-algerie/ ; https://e-facture-dz.org/ |
