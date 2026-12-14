# Questions à l'expert-comptable

> Version 1, 2026-12-13. Document de travail de l'éditeur de Tracodex, **à faire répondre par écrit par l'expert-comptable**. Chaque
> question donne : le contexte, le texte cité, ce que fait Tracodex aujourd'hui (constaté dans [regles-metier.md](regles-metier.md)),
> la recommandation de l'éditeur (ce que le logiciel garde en attendant la réponse). Rien n'est tranché ici.
>
> **Légende** : **[LU-JO]** = lu dans le PDF du Journal officiel ; **[OFFICIEL-COMPILÉ]** = compilation de l'administration fiscale
> (édition 2017 du code des taxes sur le chiffre d'affaires, hébergée par les douanes) ; **[SECONDAIRE]** = compilation non officielle ;
> **[NON LU]** = texte introuvable ou illisible (PDF scanné) ; **[À COMPLÉTER PAR LE COMPTABLE]**.
> Dans les citations du décret 05-468, les accents altérés par l'extraction du PDF ont été rétablis, sans autre changement.
>
> Voir aussi [conformite-fiscale.md](conformite-fiscale.md) (engagement de l'éditeur, 1er janvier 2027) et
> [dossier-juriste.md](dossier-juriste.md). Les numéros entre parenthèses renvoient à l'inventaire des 99 points de l'éditeur.

## Sommaire

1. Durée de conservation : 6 ou 10 ans
2. Taux de TVA des produits vendus en officine
3. Correction d'une facture « même numéro, version + 1 »
4. Mentions obligatoires de la facture (décret 05-468, art. 3)
5. Droit de timbre sur les paiements en espèces
6. Signes et journal fiscal des retours, avoirs et régularisations ; TVA des sorties sans vente
7. Facture de l'éditeur aux officines
8. Autres points de l'inventaire (82 à 97)

---

## 1. Durée de conservation : 6 ou 10 ans (59, 61, 74, 98 ; I1 de la veille)

**Contexte.** Tracodex protège les données fiscales pendant une durée réglable ; le serveur central purge ses copies après la même
durée. Il faut savoir si cette durée doit être de 6 ou de 10 ans, et à partir de quand elle court.

**Textes.**
- Code des procédures fiscales, art. 64, al. 1 **[SECONDAIRE]** (compilation ; texte officiel des al. 1 et 2 non lu, modifiés par la
  LF 2025 non localisée) : les livres, documents comptables et pièces justificatives « doivent être conservés pendant le délai de dix (10)
  ans prévu par l'article 12 du code du commerce, à compter, en ce qui concerne les livres, de la date de la dernière écriture et pour les
  pièces justificatives, de la date à laquelle elles ont été établies. »
- Art. 64, al. 2 **[SECONDAIRE]** : autres documents et pièces : « six (6) ans, à compter de la date à laquelle ils ont été établis ou de
  la clôture de l'exercice fiscal concerné. »
- Art. 64, al. 3 **[LU-JO]** (LF 2026, art. 82, JO n° 88 du 31/12/2025) : « Les livres, les registres, les documents, les fichiers ou les
  pièces tenus sur support informatique, doivent être conservés sous cette forme pendant les durées prévues aux paragraphes précédents. »
- Art. 64, al. 4 **[LU-JO]** : les données et traitements soumis au contrôle « ainsi que la documentation relative aux analyses, à la
  programmation et à l'exécution des traitements, doivent être conservés sur support informatique, jusqu'à l'expiration de la sixième (6)
  année suivant celle à laquelle elle se rapporte. »
- Code de commerce, art. 12 : **[NON LU]** (JO n° 101 de 1975, PDF scanné).

**Ce que fait Tracodex.** Le journal fiscal, les sceaux et les clôtures fiscales ne se suppriment **jamais** ; ventes, paiements,
annulations et retours de moins de **6 ans** ne peuvent pas être supprimés (`parametre_fiscal.conservation_annees`, 6 au moins,
réglable). Au central : copies purgées après **6 ans civils** ; données d'une officine partie gardées 6 ans au minimum.

**Questions.**
- Q1.1 Les tickets de caisse, factures, avoirs et le journal fiscal des ventes sont-ils des « pièces justificatives » ou des « livres »
  (al. 1 : 10 ans) ou des « autres documents » (al. 2 : 6 ans) ?
- Q1.2 Point de départ : date de chaque pièce, dernière écriture, clôture de l'exercice, ou fin de l'année civile ?
- Q1.3 Si la réponse est 10 ans : la copie au serveur central doit-elle aussi être gardée 10 ans, ou la conservation dans l'officine
  suffit-elle ?

**Recommandation de l'éditeur.** En attendant la réponse : régler `conservation_annees` sur **10** à l'installation et **ne rien purger
au central** ; garder 6 ans pour la documentation des traitements (al. 4).

---

## 2. Taux de TVA des produits vendus en officine (83, 96 ; I2)

**Contexte.** Tracodex applique à chaque produit un taux de TVA choisi dans une liste réglable.

**Textes** (code des taxes sur le chiffre d'affaires, édition **2017** **[OFFICIEL-COMPILÉ]** ; l'édition 2026 n'a pas été obtenue).
- Art. 9 : « Sont exemptés de la taxe sur la valeur ajoutée : […] 3) les opérations de vente portant sur les produits pharmaceutiques
  figurant dans la nomenclature nationale du médicament » ; 2) laits et crèmes de lait, « y compris les laits infantiles (n° 19-01 du
  TDA) » ; 8) « Les fauteuils roulants et véhicules similaires pour invalides ».
- LF 2010, art. 64 (reproduit dans l'édition 2017) : « les laits infantiles médicaux spéciaux figurant sur la nomenclature nationale des
  médicaments » exemptés.
- Art. 21 : « La taxe sur la valeur ajoutée est perçue au taux normal de 19 %. »
- Art. 23 : taux réduit de 9 %, dont (édition 2017) « 20) les matelas anti escarres […] » et « 22) articles et appareils d'orthopédie
  […] articles et appareils de prothèse, appareils pour faciliter l'audition aux sourds […] ».
- LF 2026, art. 53 **[LU-JO]** : « Le taux réduit de la taxe sur la valeur ajoutée est fixé à 9% » ; les points sont renumérotés
  (36 points) : **le maintien des points orthopédie, prothèses auditives et matelas anti-escarres n'est pas vérifié**.

**Ce que fait Tracodex.** Liste de départ : **0 % « Exonéré »** et **19 % « Taux normal »** ; médicaments à 0 %, parapharmacie à 19 % ;
le titulaire peut ajouter un taux. Le taux 0 n'est **pas lié** à l'inscription du produit à la nomenclature.

**Questions.**
- Q2.1 Faut-il ajouter le **taux de 9 %** à la liste de départ ? Quels produits d'officine en relèvent en 2026 ?
- Q2.2 Laits infantiles, laits infantiles médicaux spéciaux, fauteuils roulants : exonérés (0 %) en 2026 ?
- Q2.3 Un médicament **absent de la nomenclature nationale** (non renouvelé, retiré, importation particulière) est-il taxé à 19 % ?
- Q2.4 Quels autres produits de parapharmacie sont exonérés ou au taux réduit (liste par catégorie) ?
- Q2.5 La règle « parapharmacie = 19 % » est-elle acceptable comme valeur proposée, le titulaire corrigeant produit par produit ?

**Recommandation de l'éditeur.** Ajouter le taux 9 % à la liste de départ (inutilisé tant que le titulaire ne l'attribue pas) ; proposer
0 % seulement aux médicaments inscrits à la nomenclature importée ; signaler au titulaire tout produit à 0 % hors nomenclature ; **rien
coder avant la réponse**.

---

## 3. Correction d'une facture « même numéro, version + 1 » (I3)

**Contexte.** Une facture rejetée par un organisme peut être corrigée ou remplacée.

**Texte.** Décret exécutif 05-468 du 10/12/2005, JO n° 80 du 11/12/2005 **[LU-JO]**, art. 10 : « La facture doit être lisible et ne
comprendre aucune tâche, rature ou surcharge. La facture est réputée régulière lorsqu'elle est extraite d'un carnet à souches dénommé
facturier quelle que soit sa forme ou établie sous la forme dématérialisée à travers le recours à un procédé informatique. Le facturier
est un carnet à souches comprenant une série ininterrompue et chronologique de factures […]. La facture régulièrement annulée doit faire
l'objet d'une mention « facture annulée » inscrite clairement en diagonale. »

**Ce que fait Tracodex.** Numéros sans trou par année (F-AAAA-NNNN, avoirs AV-AAAA-NNNN). **Correction : même numéro, version + 1**, la
version précédente reste consultable et imprimable. **Remplacement : nouveau numéro**, l'ancienne facture passe « remplacée ». Une
facture rejetée qui a déjà un règlement ou un avoir ne se remplace pas : elle se corrige.

**Questions.**
- Q3.1 Une facture réémise sous le **même numéro** (version + 1) est-elle régulière au regard de l'art. 10, ou est-ce une « surcharge » ?
- Q3.2 La bonne forme est-elle : annuler (mention « facture annulée ») et émettre une nouvelle facture sous un nouveau numéro, ou émettre
  un avoir puis une nouvelle facture ?
- Q3.3 Si la correction est refusée : comment traiter une facture rejetée déjà partiellement réglée (le remplacement sortirait le
  règlement du suivi) ?

**Recommandation de l'éditeur.** Tant que la réponse n'est pas écrite : conseiller au titulaire le **remplacement** (nouveau numéro)
plutôt que la correction ; à terme, si la correction est jugée irrégulière, la remplacer par « avoir total + nouvelle facture » et
imprimer « facture annulée » en diagonale sur l'ancienne.

---

## 4. Mentions obligatoires de la facture (décret 05-468, art. 3) (91 ; I3)

**Texte [LU-JO]**, art. 3, mentions du vendeur : « nom et prénom (s) de la personne physique » ; « adresse, numéros de téléphone et de
fax ainsi que, le cas échéant, l'adresse électronique » ; « forme juridique de l'agent économique et nature de l'activité » ; « capital
social, le cas échéant » ; « numéro du registre du commerce » ; « numéro d'identification statistique » ; « mode de paiement et date de
règlement de la facture » ; « date d'établissement et numéro d'ordre de la facture » ; « dénomination et quantité des biens vendus » ;
« prix unitaire hors taxes » ; « prix total hors taxes » ; « nature et taux des taxes et/ou droits et/ou contributions dus […]. La taxe sur
la valeur ajoutée n'est pas mentionnée si l'acheteur en est exonéré » ; « prix total toutes taxes comprises, libellé en chiffres et en
lettres ». Mentions de l'acheteur : nom ou raison sociale, forme juridique et nature de l'activité, adresse, RC, NIS ; « Si l'acheteur
est un consommateur, la facture doit mentionner ses nom, prénom (s) et adresse. » Art. 4 : « cachet humide et […] signature du vendeur,
sauf lorsqu'elle est établie par voie télématique ».

Le NIF n'est pas dans la liste de l'art. 3, mais la loi 04-02 (art. 34, rédaction de 2010) cite son omission comme défaut de facturation
**[LU-JO, d'après le rapport de veille]**.

**Ce que fait Tracodex.** Montant en lettres ; HT déduit du TTC ligne par ligne ; remises en lignes négatives ; nom et coordonnées du
destinataire figés ; les mentions de la pharmacie manquantes (adresse, NIF, RC, NIS, article d'imposition) sont **signalées**. **Non
vérifié dans la documentation** : forme juridique et nature de l'activité, mode de paiement et date de règlement, PU HT par ligne, nature
et taux de chaque taxe, RC et NIS de l'acheteur professionnel, adresse du patient, emplacement du cachet et de la signature.

**Questions.**
- Q4.1 Une officine (personne physique) doit-elle porter « forme juridique » et « capital social » ? Quelle formule ?
- Q4.2 Sur une facture à un **organisme** (CNAS, CASNOS) ou à une entreprise exonérée : faut-il omettre la TVA (art. 3, dernière phrase du
  1°) ou la porter à 0 % ?
- Q4.3 Facture à un **patient** : l'adresse est-elle obligatoire (le logiciel la demande-t-il toujours) ?
- Q4.4 Faut-il un modèle de facture validé par le comptable avant la mise en service ?

**Recommandation de l'éditeur.** Faire valider **un modèle imprimé** de chaque type (patient, entreprise, organisme) avant la mise en
service ; ajouter les mentions manquantes au même signalement que l'adresse et le NIF ; rien bloquer à l'émission en attendant.

---

## 5. Droit de timbre sur les paiements en espèces (91)

**Texte.** Code du timbre, art. 100 : **[NON LU]** (texte officiel introuvable ; la LF 2025 qui l'aurait modifié n'a pas été localisée).
Une source secondaire (commentaire d'une circulaire de la DGI de mars 2025) décrit un barème par tranches et une exonération des
paiements électroniques, avec des chiffres **contradictoires** dans la même page : rien n'en est repris ici.

**Ce que fait Tracodex.** Timbre géré seulement sur les **factures d'achat** des grossistes ; **aucun timbre** sur le ticket ni sur les
factures de vente ; factures de l'éditeur : question ouverte.

**Questions.**
- Q5.1 Le droit de timbre s'applique-t-il aux **tickets** de caisse réglés en espèces ? aux **factures** de vente réglées en espèces ?
- Q5.2 Barème en vigueur en 2026, seuil, arrondi, exonérations (paiement électronique, montants faibles, organismes).
- Q5.3 Doit-il figurer sur le document (ligne distincte) ? Qui le reverse, et sur quelle déclaration ?

**Recommandation de l'éditeur.** Ne rien coder avant la réponse écrite et la lecture de l'art. 100 en vigueur.

---

## 6. Signes et journal fiscal des retours, avoirs et régularisations ; TVA des sorties sans vente (82, 84, 86 à 90)

**Contexte.** Le journal fiscal des ventes (`journal_vente`) est en ajout seul, chaîné et scellé. Chaque événement fiscal y écrit une
ligne : vente encaissée, annulation, retour client, avoir (saisi à la main, trop-payé de régularisation, remboursé), régularisation
Chifa et son annulation.

**Ce que fait Tracodex.**
- **Signes** : vente positive ; **annulation et retour négatifs** ; **avoir et régularisation à TTC nul** (ni chiffre d'affaires ni TVA),
  montant porté dans une colonne « mouvement » ou dans le déplacement entre part patient et part organisme. Marqué **[À VÉRIFIER avec le
  comptable]** dans `regles-metier.md`.
- Une vente annulée garde son n° de ticket ; l'annulation est une nouvelle ligne au montant encore acquis (boîtes déjà rendues exclues).
- Numérotation des tickets sans trou ; un saut après une restauration est enregistré (compteur avancé) ; trous de l'historique signalés,
  jamais corrigés.
- **Sorties sans vente** (périmés, casses, dons, échantillons) : « TVA à reverser » calculée seulement si le titulaire règle le motif à
  « oui » ; **« non » par défaut** pour tous.
- **Don partiel** (réduction sur un médicament) : ligne négative sur la facture ; aucune TVA (médicament exonéré).

**Questions.**
- Q6.1 Un **retour** client au TTC complet doit-il réduire le chiffre d'affaires et la TVA de la période du retour, ou de la période de
  la vente ? (86)
- Q6.2 Un retour **après régularisation** Chifa : quel montant et quelle part (patient, organisme) réduire ? (87)
- Q6.3 Un **avoir** ou une **régularisation** (déplacement entre part patient et part organisme) peut-il rester à TTC nul dans le journal,
  sans effet sur le chiffre d'affaires ? (88)
- Q6.4 **TVA à reverser** sur les périmés, casses, dons et échantillons de produits taxés : oui ou non, et sur quelle base (prix d'achat
  HT) ? (82)
- Q6.5 **Don partiel** sur un médicament : aucune incidence de TVA, confirmé ? (84)
- Q6.6 **Numéros de tickets sautés** après une restauration de sauvegarde, et trou dû à l'essai avant la mise en service : un
  procès-verbal suffit-il ? Modèle ? (89, 90, et 66 : lignes perdues après une restauration)

**Recommandation de l'éditeur.** Garder les signes actuels et le réglage « non » par défaut ; produire un **procès-verbal** daté et signé
par le titulaire pour chaque saut de numéros ; corriger après la réponse écrite, sans jamais modifier les lignes déjà écrites (seulement
de nouvelles lignes).

---

## 7. Facture de l'éditeur aux officines (91, 92)

**Contexte.** L'éditeur facture aux officines : abonnement ou licence, packs et options, services (reprise de données, installation,
formation, 2e serveur), et peut-être du matériel ou une mise en relation.

**Ce que fait Tracodex.** Le serveur central ne produit **aucune facture** aujourd'hui. Les références de matériel affichent des
montants « en DA, **sans mention de taxe** » tant que le comptable n'a pas tranché. Aucune règle de facture d'abonnement trouvée.

**Textes.** Décret 05-468, art. 3 (§ 4 ci-dessus) : nature et taux des taxes, HT, TTC en chiffres et en lettres ; code des taxes sur le
chiffre d'affaires, art. 64 (édition 2017 **[OFFICIEL-COMPILÉ]**) : montant de TVA porté de façon distincte entre redevables.

**Questions.**
- Q7.1 Régime fiscal et TVA des prestations de l'éditeur (licence de logiciel, abonnement, services, matériel) : taux, exonération
  éventuelle des logiciels **[À COMPLÉTER PAR LE COMPTABLE]**.
- Q7.2 Mentions et numérotation de la facture de l'éditeur ; droit de timbre si payée en espèces.
- Q7.3 Mise en relation (matériel acheté par l'officine auprès d'un fournisseur) : commission ou prestation, et facturée à qui ? (92)
- Q7.4 Revente de matériel : registre du commerce adapté ? (93)
- Q7.5 Si une souscription en ligne est ajoutée plus tard : obligations de la loi 18-05 (facture, art. 20) — voir le juriste.

**Recommandation de l'éditeur.** Aucune facture émise avant un modèle validé par écrit ; ne pas revendre de matériel avant l'avis.

---

## 8. Autres points de l'inventaire (82 à 97)

| N° | Question | Aujourd'hui | Recommandation de l'éditeur |
|---|---|---|---|
| 85 | TVA des intérêts ou de la marge des prêts (mourabaha) | Comptés en charges financières | Garder |
| 94 | Marges réglementées (décret 98-44) : barème en vigueur | Aucun contrôle de marge (JO scanné, barème non lisible) | Ne rien coder avant le barème officiel |
| 95 | Format de l'export d'audit pour un contrôle (CPF art. 20 ter 3-B, fixé par arrêté non paru) | CSV « csv-v1 » ou PDF | Garder ; adapter à la parution de l'arrêté |
| 97 | Calendrier de la facture électronique | Aucune disposition trouvée dans la LF 2026 ni les JO 2026 jusqu'au n° 85 | Suivre la loi de finances 2027 |
| — | L'art. 20 ter 1) (logiciel de **comptabilité**) vise-t-il Tracodex, qui ne tient pas le livre journal comptable ? | Considéré comme hors champ | Confirmer par écrit |
| — | Engagement de l'éditeur (CTCA art. 51 bis, CPF art. 20 ter 2), en vigueur le 1/1/2027 : relecture du projet (`conformite-fiscale.md` § 7) | Projet provisoire | Relire avant le 1er janvier 2027 |

## Réponses

Réponses écrites du comptable, avec date et références : **[À COMPLÉTER PAR LE COMPTABLE]**.

### Points du lot du 2026-12-13 (en attendant les réponses)

- **§ 1 (conservation)** : 10 ans appliqués (décision du titulaire du 2026-12-13, CPF art. 64 dans la rédaction de la LF 2025) ; aucune purge au central avant 10 années civiles.
- **§ 3 (correction de facture)** : la correction sous le même numéro est retirée ; une facture rejetée se remplace (nouveau numéro), règlements et avoirs gardés et reportés.
- **§ 5 (droit de timbre)** : codé désactivé par défaut ; le montant encaissé ne change pas, le droit est montré et totalisé « à reverser ». **Question** : faut-il l'ajouter au montant payé par le client ? [À VÉRIFIER]
- **§ 2 (TVA)** : 9 % disponible au choix ; laits infantiles, fauteuils roulants, produits vétérinaires et produits chimiques non thérapeutiques : rien classé d'office [À VÉRIFIER].
