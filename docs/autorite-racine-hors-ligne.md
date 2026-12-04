# Autorité racine hors ligne et autorité intermédiaire en ligne (cadrage du 2026-11-29)

> Document de cadrage, **aucun code ni aucune base modifiés**. À valider par le titulaire avant tout développement.
> Origine : revue de sécurité (OWASP, point M3) et [a-faire.md](a-faire.md) ligne 76 (« clé de l'autorité de certification du serveur
> central : la garder hors ligne, clé intermédiaire en production ») ; décision laissée ouverte dans
> [conception-synchronisation.md](conception-synchronisation.md) § 12.2 (ligne 277, « **[DÉCISION]** »).

## Résumé pour décision

- **Aujourd'hui** : la clé privée de l'autorité racine est chargée au démarrage du serveur central et signe directement les certificats
  des officines. Si le serveur central est compromis, la racine l'est aussi ; or **toutes les officines épinglent cette racine** : la
  remplacer impose de réactiver chaque officine.
- **Point dur constaté** : la racine actuelle est créée avec une profondeur de chaîne nulle (`pathLen = 0`,
  `AutoriteCertification.cs:53`) : elle **ne peut pas** signer une autorité intermédiaire X.509 valable. Il faut donc soit une **racine
  neuve** (option A), soit une **intermédiaire « attestée »** vérifiée par notre code (option D), voir § 3.1.
- **Recommandation** :
  - si **aucune officine n'est activée sur un central de production** (question Q1 ; l'hébergeur n'est pas encore choisi) :
    **option A**, racine neuve créée hors ligne (`pathLen = 1`) et intermédiaire standard ; seules les officines de développement sont
    réactivées ;
  - sinon : **option D**, même racine (déjà épinglée, déjà dans les codes d'activation), clé privée sortie du serveur, intermédiaire
    attestée par la racine.
  - Dans les deux cas : la clé racine vit sur un **PC hors ligne** (support chiffré, deux copies) ; le central ne garde qu'une
    **autorité intermédiaire limitée à l'authentification client**, qui signe les certificats d'officine ; le **certificat HTTPS du
    central reste signé directement par la racine**, lors d'une courte cérémonie hors ligne tous les deux ans.
- **Compatibilité** (option D) : rien à refaire pour les officines déjà activées ni pour les certificats déjà émis. Seul point bloquant :
  une officine en **ancienne version** ne sait pas installer un certificat signé par l'intermédiaire (contrainte C4, § 2) ; il faut donc
  **livrer d'abord la mise à jour des officines**, puis basculer la signature au central.
- **Lots** : R0 (décisions et cérémonie, titulaire), R1 (officine), R2 (central), R3 (base centrale : émetteur de chaque certificat),
  R4 (documentation et procédure), R5 (bascule réelle). R1, R2 et R3 se développent en parallèle ; R5 attend R1 déployé (option D).
- **8 questions au titulaire** en fin de document (§ 8).

## 1. Constat dans le code (2026-11-29)

### 1.1 Serveur central

| Fichier:ligne | Constat |
|---|---|
| `src/Pharma.Cloud.Api/Program.cs:22-27` | Au démarrage, `AutoriteCertification.Charger(dossier, motDePasse)` charge le certificat **et la clé privée** de la racine ; le certificat HTTPS est lu dans le même dossier (`serveur.pfx`), avec le même mot de passe. |
| `src/Pharma.Cloud.Api/Program.cs:37` | Kestrel envoie la racine avec le certificat HTTPS (`ServerCertificateChain = [autorite.Racine]`) : c'est ce qui permet à une officine **pas encore activée** de reconnaître la racine par le début d'empreinte de son code d'activation. |
| `src/Pharma.Cloud.Api/Program.cs:45`, `:88` | L'objet qui porte la clé racine est un singleton de l'API ; chaque appel valide le certificat client contre la racine (`ValiderClient`). |
| `src/Pharma.Cloud.Api/Securite/AutoriteCertification.cs:43-60` | `Creer` : clé ECDSA P-256, certificat racine auto-signé **10 ans** ; ligne 53 : `X509BasicConstraintsExtension(true, true, 0, true)`, soit autorité avec **profondeur de chaîne 0** (*pathLen = 0* : la racine ne peut signer que des certificats finaux, **pas** une autorité intermédiaire) ; ligne 54 : usages `KeyCertSign` et `CrlSign`. |
| `AutoriteCertification.cs:62-71` | `Charger` déchiffre `autorite.cle` (PKCS#8, AES-256, 600 000 itérations) avec le mot de passe de la variable `TRACODEX_CENTRAL_MOT_DE_PASSE`. |
| `AutoriteCertification.cs:74-95` | `SignerDemande` : certificat client de 3 ans signé **par la racine** (ligne 94), identifiant d'autorité pris sur la racine (ligne 91), échéance plafonnée à celle de la racine (ligne 93). |
| `AutoriteCertification.cs:98-114` | `CreerCertificatServeur` : certificat HTTPS de 2 ans signé **par la racine** (ligne 111) ; la clé du certificat HTTPS est générée au même endroit et exportée en PFX. |
| `AutoriteCertification.cs:117-126` | `ValiderClient` : chaîne construite avec la seule racine comme ancre (`CustomRootTrust`), révocation non lue dans la chaîne (elle est lue en base à chaque appel), dernier maillon = racine exigé. Aucun certificat intermédiaire fourni (`ExtraStore` vide). |
| `src/Pharma.Cloud.Api/ConsoleAdministration.cs:54-67` | `--initialiser-autorite` et `--certificat-serveur` : la seconde **charge la clé racine** pour signer le certificat HTTPS. |
| `ConsoleAdministration.cs:406-410` | `--creer-officine` / `--code-activation` : ne lisent que le certificat **public** (`autorite.crt`) pour calculer l'empreinte épinglée dans le code. |
| `src/Pharma.Cloud.Api/PointsEntree.cs:22` | Activation : le début d'empreinte du code doit correspondre à `ac.EmpreinteRacine`. |
| `PointsEntree.cs:38`, `:50` | Activation : signature de la demande (CSR), réponse = certificat client + `AutoritePem` = **racine**. |
| `PointsEntree.cs:400`, `:406` | Renouvellement : idem (signature par la racine, `AutoritePem` = racine). |
| `PointsEntree.cs:452-470` | Tout appel : chaîne validée **et** empreinte du certificat cherchée en base (`depot.CertificatAsync`) : un certificat inconnu de la table `certificat`, révoqué, échu ou d'une officine résiliée est refusé (401). |
| `src/Pharma.Cloud.Api/Securite/JetonsCentral.cs:37-41` | La clé des jetons (`jetons.cle`) est dans le même dossier, chiffrée par le même mot de passe. |
| `src/Pharma.Cloud.Web/Points/ActionsEcrans.cs:346`, `:758` ; `src/Pharma.Cloud.Web/ReglagesEcrans.cs:63` | Les écrans du central ne lisent que `autorite.crt` (public) pour composer les codes d'activation. Jamais la clé. |
| `docs/manuel-mep.md:1500-1502`, `docs/mise-en-production.md:1231-1234` | La procédure fait créer l'autorité **sur le serveur central** et sauvegarder `autorite.cle` « à part ». |

### 1.2 Officine

| Fichier:ligne | Constat |
|---|---|
| `src/Pharma.Shared/DtosServeurCentral.cs:195-210` | Code d'activation = secret + `.` + **32 premiers caractères hexadécimaux de l'empreinte SHA-256 du certificat racine**. |
| `src/Pharma.Shared/EpinglageServeur.cs:16-35` | Certificat HTTPS du central accepté seulement s'il chaîne vers la racine épinglée (enregistrée, ou reconnue par l'empreinte du code). La chaîne est **reconstruite avec la seule racine** (`CustomTrustStore`), sans reprendre les intermédiaires reçus pendant la poignée de main TLS : un certificat HTTPS signé par une intermédiaire **serait refusé** par les officines actuelles. |
| `src/Pharma.Api/Synchronisation/ClientServeurCentralHttp.cs:32-39`, `:58-69` | Activation et renouvellement : `AutoritePem` reçu transmis à l'installation. |
| `ClientServeurCentralHttp.cs:290-311`, `:334-348` | Le client HTTP est recréé quand l'autorité enregistrée change ; validation TLS par `EpinglageServeur.Accepter`. |
| `src/Pharma.Infrastructure/Synchronisation/CertificatSyncFichier.cs:45-65` | `Installer` : (ligne 52) autorité reçue = celle du code à l'activation ; (ligne 54) au renouvellement, autorité reçue **identique** à l'autorité déjà épinglée, sinon refus ; (ligne 59) le certificat reçu doit chaîner vers l'autorité. |
| `CertificatSyncFichier.cs:95-102` | `Chaine` : ancre = autorité seule, **aucun intermédiaire** fourni : un certificat client signé par une intermédiaire **serait refusé** (« Certificat reçu non signé par l'autorité. »). |
| `src/Pharma.Application/Synchronisation/EnvoiLots.cs:717-740` | Renouvellement tenté à chaque passage dans les 60 jours avant l'échéance ; un échec n'arrête pas l'envoi (note, nouvel essai). |

### 1.3 Ce que cela implique

1. **Racine en ligne.** La clé racine et son mot de passe (variable d'environnement) sont sur le serveur central exposé à Internet.
   Qui prend la main sur ce serveur peut signer un **certificat HTTPS** accepté par toutes les officines (attaque de l'intermédiaire
   sur la synchronisation, réponses descendantes falsifiées : ordres, référentiels, réglages), et la seule parade est de **changer de
   racine**, donc de réactiver toutes les officines (codes d'activation à refaire).
2. **Certificats clients forgés : risque déjà limité.** Un certificat client forgé avec la clé volée est refusé tant que son empreinte
   n'est pas dans la table `certificat` (`PointsEntree.cs:463-467`). Ce n'est pas la clé qui protège ici, c'est la base.
3. **Sauvegardes.** Les sauvegardes du dossier du central contiennent `autorite.cle` ; le mot de passe est le même que pour
   `serveur.pfx` et `jetons.cle`. **[À VÉRIFIER : où sont ces sauvegardes, qui y a accès.]**
4. **Contrainte technique actuelle** : la racine a `pathLen = 0` (`AutoriteCertification.cs:53`). Une intermédiaire signée par **cette**
   racine ne passe pas la validation de chaîne X.509 (profondeur dépassée). Voir § 3.1 : c'est le point dur de la migration.
   **[À VÉRIFIER par un test au lot R1/R2]** : refus effectif par `X509Chain` sous Windows et sous Linux (attendu d'après la norme).

## 2. Contraintes de compatibilité (à ne pas casser)

| N° | Contrainte | Source |
|---|---|---|
| C1 | Les officines activées gardent leur racine épinglée ; une autre racine au renouvellement est refusée. | `CertificatSyncFichier.cs:54` |
| C2 | Les codes d'activation déjà remis portent l'empreinte du certificat racine actuel. | `DtosServeurCentral.cs:209`, `PointsEntree.cs:22` |
| C3 | Le certificat HTTPS du central doit chaîner **directement** vers la racine pour les officines actuelles. | `EpinglageServeur.cs:29-34` |
| C4 | Un certificat client signé par une intermédiaire est refusé à l'installation par les officines actuelles. | `CertificatSyncFichier.cs:59`, `:95-102` |
| C5 | Les certificats clients déjà émis (signés par la racine, 3 ans) restent valables jusqu'à leur échéance. | `AutoriteCertification.cs:117-126` |
| C6 | Une officine non encore activée reconnaît la racine parmi les certificats envoyés par le serveur. | `EpinglageServeur.cs:23-27`, `Program.cs:37` |

## 3. Options comparées

### 3.1 Comment obtenir une intermédiaire malgré `pathLen = 0` (décision D1)

| Option | Principe | Effet sur les officines | Avis |
|---|---|---|---|
| **A. Nouvelle racine** | Créer une racine hors ligne neuve (`pathLen = 1`) et son intermédiaire X.509 standard. | **Toutes** les officines à réactiver (C1, C2 cassés). | **Recommandée si aucune officine n'est en production** (Q1) : la plus propre, aucune vérification « maison ». |
| **B. Ré-émettre la racine avec la même clé** | Nouveau certificat racine auto-signé, **même clé privée, même nom**, sans `pathLen = 0`. | L'officine épingle le **certificat** (empreinte de ses octets, `EpinglageServeur.cs:26`, `CertificatSyncFichier.cs:51-55`), pas la clé : le nouveau certificat a une autre empreinte → refusé (C1, C2 cassés). | **Écartée.** |
| **C. Seconde autorité autonome** | La racine ne signe plus que le certificat HTTPS (hors ligne) ; une autorité **non rattachée** à la racine signe les certificats clients. | L'officine ferait confiance à une autorité qu'elle ne peut pas rattacher à la racine. | **Écartée** (aucune preuve d'origine). |
| **D. Intermédiaire attestée par la racine** | La racine (hors ligne) signe, en plus du certificat HTTPS, un **certificat de l'intermédiaire**. Comme `pathLen = 0` interdit la chaîne X.509 complète, la vérification se fait **en deux temps**, par notre code : (1) signature de ce certificat par la racine épinglée, dates, extension CA, usage limité à l'authentification client ; (2) certificat client vérifié contre l'intermédiaire ainsi approuvée, prise comme ancre. Le central fait de même. | C1 à C6 tenus ; la racine reste la seule chose épinglée. | **Recommandée si des officines sont déjà en production** (Q1 = oui). Écart à la norme X.509 assumé, isolé et testé. |
| **E. Nouvelle racine annoncée par l'ancienne** | Nouvelle racine (`pathLen = 1`) signée aussi par l'ancienne ; l'officine mise à jour accepte de changer d'épinglage si l'ancienne racine a signé la nouvelle. | Mise à jour des officines obligatoire, logique d'épinglage à deux racines. | Plus lourde ; à garder pour le **remplacement de la racine en fin de validité** (§ 7). |

### 3.2 Qui signe le certificat HTTPS du central (décision D2)

| Option | Avis |
|---|---|
| **Racine, hors ligne (recommandée)** | Seule solution compatible avec C3 (officines actuelles). Cérémonie tous les 2 ans (durée actuelle, `AutoriteCertification.cs:111`) ; la clé HTTPS est générée **sur le central** et seule sa demande (CSR) part vers le PC hors ligne. |
| Intermédiaire en ligne | Casse C3 ; et une intermédiaire capable de signer un certificat HTTPS redonne au central compromis le pouvoir d'usurper le central. **Écartée.** |

### 3.3 Où garder la clé racine (décision D3, titulaire)

| Support | Coût | Avis |
|---|---|---|
| **Fichier chiffré (format actuel) sur deux clés USB**, dans deux lieux sûrs, utilisé sur un PC jamais relié au réseau | Aucun achat | Recommandé pour commencer ; mot de passe **distinct** de celui du central. |
| Jeton matériel (clé de sécurité à puce gérant ECDSA P-256) | Achat **[À VÉRIFIER : modèle, prix, disponibilité en Algérie]** | La clé ne sort jamais du jeton ; demande une adaptation du code de signature (pilote du jeton) **[À VÉRIFIER]**. |
| Coffre de clés d'un hébergeur | Abonnement | Contraire à « hors ligne » ; écarté. |

### 3.4 Officines en ancienne version au moment de la bascule (décision D4, option D seulement)

| Option | Avis |
|---|---|
| **Refus clair au renouvellement (recommandé)** : le central sait si l'officine accepte l'intermédiaire (nouveau champ facultatif `AccepteIntermediaire` dans la demande) ; sinon réponse 426 ProblemDetails « mettez à jour le logiciel de l'officine » | L'officine garde son certificat jusqu'à son échéance (renouvellement tenté pendant 60 jours, `EnvoiLots.cs:724-740`) : le temps de la mettre à jour. |
| Signature par la racine lors d'une cérémonie (demandes en attente traitées à la main) | Possible pour quelques cas ; lourd. Repli seulement. |
| Garder la racine en ligne pour les anciennes versions | Annule le bénéfice. **Écartée.** |

## 4. Cible recommandée

```
Racine (hors ligne, 10 ans, PC jamais relié au réseau)
 ├── signe : certificat HTTPS du central (2 ans, cérémonie)           → épinglage inchangé côté officine
 └── signe : autorité intermédiaire « émission officines » (5 ans)    → seule clé d'autorité présente sur le central
               usage : signature de certificats ; EKU limité à l'authentification client ; pathLen = 0
               └── signe : certificats clients des officines (3 ans, à l'activation et au renouvellement)
```

- **Durées** : intermédiaire 5 ans, **remplacée tous les 2 ans** (cérémonie couplée à celle du certificat HTTPS), pour que chaque
  certificat client garde ses 3 ans pleins (l'échéance d'un certificat client est plafonnée à celle de son émettrice, comme aujourd'hui
  à `AutoriteCertification.cs:93`). Plusieurs intermédiaires peuvent coexister : le central reconnaît la courante et les précédentes non
  échues.
- **Mot de passe** : l'intermédiaire a le mot de passe du central (variable `TRACODEX_CENTRAL_MOT_DE_PASSE`, inchangée) ; la racine a un mot
  de passe **différent**, jamais saisi sur le central.
- **Garde au démarrage** : le central refuse de démarrer si une clé racine est présente dans son dossier, sauf réglage explicite de
  développement (`Cloud:RacineEnLigne=true`, refusé hors environnement `Development`). Les scripts de développement
  (`scripts/dev/preparer_central_vs.ps1`, `scripts/dev/essai_cloud_officine.ps1`) et les tests gardent le mode « racine en ligne ».
- **Compromission de l'intermédiaire** : nouvelle intermédiaire à la cérémonie suivante (ou d'urgence) ; révocation en base de tous les
  certificats signés par l'ancienne (nouvelle colonne `certificat.emetteur`, lot R3) ; les officines ne changent rien (racine inchangée).
  Comme l'intermédiaire est limitée à l'authentification client, elle ne permet pas de fabriquer un certificat HTTPS du central
  **[À VÉRIFIER par test : refus d'un certificat HTTPS signé par l'intermédiaire, sous Windows]**.
- **Compromission du certificat HTTPS du central** : les officines ne consultent aucune liste de révocation (`EpinglageServeur.cs:32`) ;
  risque résiduel jusqu'à l'échéance du certificat (2 ans). Réduction possible : durée de 1 an (question Q5).

### 4.1 Cérémonie (procédure, sans code)

1. Sur le **central** : `--demande-intermediaire` (clé de l'intermédiaire créée et chiffrée sur place, demande CSR écrite) et
   `--demande-certificat-serveur --noms …` (clé HTTPS créée sur place, CSR écrite).
2. Copie des **deux CSR** (publiques) sur une clé USB vierge.
3. Sur le **PC hors ligne** : `--signer-intermediaire` et `--signer-certificat-serveur`, avec la racine branchée (clé USB chiffrée,
   mot de passe saisi au clavier, jamais en variable) ; contrôle à l'écran des noms, des durées et des empreintes ; journal papier signé.
4. Retour des **deux certificats** (publics) sur le central : `--installer-intermediaire`, `--installer-certificat-serveur` ;
   redémarrage ; `--verifier-autorite` affiche le mode (racine hors ligne), les échéances et les empreintes.
5. La racine est rangée ; le PC hors ligne est éteint. Rien ne repart du PC hors ligne hormis les deux certificats.

### 4.2 Migration d'un central existant

- **Option A** (aucune officine en production) : `--initialiser-racine` sur le PC hors ligne (`pathLen = 1`), cérémonie § 4.1, codes
  d'activation des officines de développement refaits, réactivation. Les bases de développement gardent leurs données (la table
  `certificat` garde l'historique ; anciens certificats révoqués avec un motif).
- **Option D** (officines en production) : (1) livrer R1 à toutes les officines ; (2) copier `autorite.crt` et `autorite.cle` sur le
  support hors ligne et changer le mot de passe de la racine ; (3) cérémonie § 4.1 ; (4) **retirer `autorite.cle` du central** et de
  ses sauvegardes (suppression de données : **validation explicite du titulaire**) ; (5) contrôle `--verifier-autorite`. Les certificats
  déjà émis restent valables (C5) ; les officines passent sur l'intermédiaire à leur prochain renouvellement.

## 5. Découpage en lots

| Lot | Contenu | Fichiers (à créer / modifier) | Dépend de | Terminé quand |
|---|---|---|---|---|
| **R0** Décisions (titulaire, hors code) | Réponses Q1 à Q8 ; choix A ou D ; support de la racine ; lieu et personnes de la cérémonie. | — | — | Réponses notées dans ce document. |
| **R1** Officine | Installation d'un certificat signé par l'intermédiaire (attestation vérifiée contre la racine épinglée, option D ; chaîne standard, option A) ; champ `AccepteIntermediaire` envoyé ; épinglage HTTPS **inchangé** (le certificat HTTPS reste signé directement par la racine : test qui le fige). | `src/Pharma.Shared/DtosServeurCentral.cs` (champs facultatifs en fin de `DemandeActivationDto` ligne 10, `DemandeRenouvellementDto` ligne 16, `ReponseActivationDto` ligne 13 : `IntermediairePem`) ; `src/Pharma.Application/Synchronisation/EnvoiLots.cs` (`ICertificatSync.Installer`, `ReponseActivationSync`) ; `src/Pharma.Infrastructure/Synchronisation/CertificatSyncFichier.cs` ; `src/Pharma.Api/Synchronisation/ClientServeurCentralHttp.cs` ; `src/Pharma.Shared/EpinglageServeur.cs` (règle inchangée, test ajouté) ; tests `tests/Pharma.Cloud.Tests/ServeurCentralTests.cs` et tests de l'application. | R0 (option A ou D) | Officine nouvelle version : accepte racine seule **et** racine + intermédiaire ; refuse une intermédiaire non signée par la racine épinglée, échue, sans usage « authentification client » ; JSON compatible dans les deux sens (ancien central / nouvelle officine et l'inverse). |
| **R2** Central | `AutoriteCertification` séparée en « racine publique » + « autorité d'émission » (intermédiaire, ou racine en mode développement) ; `SignerDemande` par l'émettrice ; `ValiderClient` avec les intermédiaires connues ; commandes de cérémonie (`--initialiser-racine`, `--demande-intermediaire`, `--signer-intermediaire`, `--installer-intermediaire`, `--demande-certificat-serveur`, `--signer-certificat-serveur`, `--installer-certificat-serveur`, `--verifier-autorite`, `--revoquer-emetteur`) ; garde au démarrage ; réponse 426 aux anciennes officines (D4). | `src/Pharma.Cloud.Api/Securite/AutoriteCertification.cs` ; `src/Pharma.Cloud.Api/Program.cs` ; `src/Pharma.Cloud.Api/PointsEntree.cs` ; `src/Pharma.Cloud.Api/ConsoleAdministration.cs` ; `src/Pharma.Cloud.Api/Reception/DepotCentral.cs` (émetteur enregistré) ; `scripts/dev/preparer_central_vs.ps1`, `scripts/dev/essai_cloud_officine.ps1` (mode développement) ; `tests/Pharma.Cloud.Tests/ServeurCentralTests.cs`, `tests/Pharma.Cloud.Charge/Program.cs`. | R0 ; R3 pour la colonne `emetteur` | Central démarré sans clé racine ; activation et renouvellement signés par l'intermédiaire ; anciens certificats (racine) toujours acceptés ; ancienne officine : 426 clair au renouvellement, aucun autre refus ; écrans du central inchangés (lecture de `autorite.crt`). |
| **R3** Base centrale | Colonne `certificat.emetteur` (empreinte de l'autorité qui a signé ; anciens certificats = racine), fonction de révocation par émetteur journalisée. Script central idempotent + script de retour dans `database/migration/cloud/retour/`. | `database/migration/cloud/0NN_emetteur_certificat.sql` (numéro à réserver au tableau du RAF juste avant de commencer : 061 est déjà pris le 2026-11-29, et la suite des scripts centraux doit rester sans trou, `database/init/cloud/00_creer_base_centrale.ps1:96-101` ; [decoupage-tables-central.md](decoupage-tables-central.md) demande aussi des numéros), `database/migration/cloud/retour/…_retour.sql`, `database/migration/cloud/tests/…_tests.sql`, `database/migration/cloud/README.md`. | — | Script rejoué deux fois sans erreur ; retour testé ; tests SQL au vert. |
| **R4** Documentation | Procédure de cérémonie, sauvegarde de la racine, garde au démarrage, règles métier. | `docs/manuel-mep.md` (autour de la ligne 1500), `docs/mise-en-production.md` (autour de la ligne 1231), `docs/conception-synchronisation.md` § 12.2, `docs/regles-metier.md`, `docs/fonctionnalites.md`, `docs/securite-et-droits.md`, RAF. | R1, R2 | Une personne qui ne connaît pas le code peut dérouler la cérémonie. |
| **R5** Bascule réelle | Option A ou D (§ 4.2) sur le central de développement puis sur le central réel. | Aucun fichier du dépôt. | R1 **déployé** sur les officines (option D), R2, R3, R4 | `--verifier-autorite` : racine hors ligne ; une officine renouvelle sur l'intermédiaire ; clé racine absente du central et de ses sauvegardes (après validation du titulaire). |

**Parallélisme** : R1, R2 et R3 peuvent avancer en même temps (le contrat commun est le DTO de R1, à figer en premier). R4 suit. R5 attend
le déploiement de R1 sur les officines réelles (option D) ; avec l'option A, R5 suit directement R1 et R2.

## 6. Risques

| Risque | Parade |
|---|---|
| Option D : vérification « en deux temps » écrite par nous (écart à la chaîne X.509 standard) | Code court et isolé, tests de refus exhaustifs (signature, dates, usages, profondeur, autre racine) ; revue de sécurité dédiée. Option A si possible. |
| Une officine ancienne ne se met pas à jour avant son échéance (option D) | Réponse 426 explicite et note sur l'écran Synchronisation ; repli : signature à la cérémonie (D4). |
| Perte de la clé racine (les deux copies) | Plus de certificat HTTPS possible à l'échéance : toutes les officines à réactiver. Deux copies dans deux lieux, contrôle de lecture à chaque cérémonie. |
| Perte du mot de passe de la racine | Même effet ; mot de passe conservé selon Q3 (ex. enveloppe scellée au coffre). |
| Clé racine restée dans une ancienne sauvegarde du central | Inventaire et purge des sauvegardes (suppression de données : validation du titulaire) ; tant que ce n'est pas fait, le bénéfice est nul. |
| Écart de comportement de la validation de chaîne entre Windows (officines) et Linux (central de démonstration) | Tests sur les deux systèmes **[À VÉRIFIER : système du central réel]**. |
| Certificat HTTPS du central oublié à l'échéance (2 ans) | `--verifier-autorite` et la page d'état signalent toute échéance à moins de 90 jours (à concevoir dans R2). |

## 7. Hors périmètre, à prévoir

- **Fin de la racine** (10 ans après sa création ; date exacte à lire dans `autorite.crt`) : l'officine devra accepter une nouvelle
  racine annoncée par l'ancienne (option E). À concevoir au plus tard 2 ans avant l'échéance.
- **Clé des jetons** (`jetons.cle`) : reste en ligne (nécessaire à chaque appel) ; elle ne permet pas d'usurper le central auprès des
  officines.

## 8. Questions au titulaire

| N° | Question | Proposition |
|---|---|---|
| Q1 | Des officines sont-elles **déjà activées sur un central de production** (pas de développement) ? Combien, et dans quelle version ? | Si aucune : option A. |
| Q2 | Option A (racine neuve, réactivation des officines de développement) ou option D (même racine, intermédiaire attestée) ? | Dépend de Q1. |
| Q3 | Support de la racine : deux clés USB chiffrées (aucun achat) ou jeton matériel (achat) ? Qui garde le mot de passe de la racine ? | Deux clés USB, mot de passe distinct, conservé hors du central. |
| Q4 | Quel PC sert de PC hors ligne (jamais relié au réseau) et où est-il rangé ? | PC dédié ou portable sans réseau actif. |
| Q5 | Durée du certificat HTTPS du central : 2 ans (actuel) ou 1 an (moins de risque, une cérémonie par an) ? | 2 ans au départ. |
| Q6 | Officine en ancienne version au renouvellement (option D) : refus clair « mettez à jour » (recommandé) ou signature manuelle à la cérémonie ? | Refus clair. |
| Q7 | Où sont les sauvegardes actuelles du dossier du central (qui contiennent `autorite.cle`) ? Accord pour les purger après la bascule ? | Purge après bascule, sur validation écrite. |
| Q8 | Nom affiché de l'intermédiaire (ex. « Autorite PharmaOfficine - Emission officines ») ? | Le nom proposé. |
