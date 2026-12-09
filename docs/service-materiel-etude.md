# Service matériel et installation — étude (2026-12-07)

> **État : étude seulement, rien n'est codé.** Décisions du titulaire prises le 2026-12-07 ; les points marqués « À CONFIRMER » ou « INCONNU » restent ouverts.
> Origine : idée « Partenariat avec des fabricants ou vendeurs d'imprimantes et de scanners » de `idees-pharma.md` § 8, étendue par le titulaire à tout le matériel utilisé (ordinateurs compris).

## 1. Besoin

Proposer au pharmacien le matériel de l'officine (ordinateur, imprimante ticket, imprimante d'étiquettes, scanner et douchette, tiroir-caisse, afficheur client, onduleur, monnayeur, lecteur de carte) avec son installation, et suivre ce service depuis le serveur central : fournisseurs, offres, contacts, commandes, parc installé, garanties, interventions.

Constat du 2026-12-07 : aucune notion de partenaire ni de fournisseur de matériel dans le serveur central (recherche dans `src`).

## 2. Décisions du titulaire

| Sujet | Décision |
| --- | --- |
| Modèle | L'éditeur vend le matériel et son installation ; le fournisseur est un sous-traitant, pas un annonceur |
| Montage du matériel | Délégué au fournisseur ou fait par les techniciens de l'éditeur |
| Logiciel de l'officine | Toujours installé par l'éditeur (un changement d'ordinateur impose son intervention) |
| Garantie | Portée par le fournisseur |
| Paiement du pharmacien | Comptant |
| Prix d'achat et marges | Visibles par l'éditeur et ses ayants droit seulement |
| Techniciens | Accès limité au central, pour renseigner le rapport d'intervention |
| Marge | Souple, modifiable, réductible à zéro |
| Facturation | Trois modes (section 3) ; le mode C viendra plus tard |

## 3. Les trois modes de vente

Le mode est choisi à chaque commande (valeur par défaut sur le fournisseur).

| | Mode A — Revente | Mode B — Mise en relation | Mode C — Tout par le central (à venir) |
| --- | --- | --- | --- |
| Qui facture le pharmacien | Le central | Le fournisseur | Le central |
| Facture reçue par le central | Celle du fournisseur (achat) | Aucune | Celle du fournisseur (achat) |
| Facture émise par le central | Au pharmacien | Au fournisseur, pour la marge reversée | Au pharmacien |
| Marge du central | Prix de vente moins prix d'achat | Commission reversée | Prix de vente moins prix d'achat |
| Installation | Fournisseur ou techniciens de l'éditeur | Fournisseur ou techniciens de l'éditeur | Le central |
| Garantie face au pharmacien | Fournisseur | Fournisseur | Le central, couvert par celle du fournisseur |

### Marge souple

- Valeur par défaut sur chaque article du catalogue, en montant ou en pourcentage.
- Modifiable à chaque commande, ligne par ligne, jusqu'à zéro.
- Marge à zéro en mode B : aucune facture du central au fournisseur.
- Ni le technicien ni le pharmacien ne voient le prix d'achat ou la marge.

## 4. Offre au pharmacien

- **Poste clé en main** : matériel, logiciel installé et réglé.
- **Trois formules** : poste de caisse, poste de gestion (sans tiroir ni afficheur), serveur de l'officine.
- **Matériel à l'unité** pour compléter ou remplacer une pièce.
- **Contrat de service** : remplacement d'un poste en panne avec réinstallation du logiciel par l'éditeur.
- **Liste de matériel validé** : un ou deux modèles par type, essayés avec le logiciel avant la vente. Un matériel acheté ailleurs reste accepté, sans garantie de fonctionnement de la part de l'éditeur. Cette liste lèverait le blocage de l'impression directe ESC/POS et du tiroir-caisse (modèle à définir, `fonctionnalites.md`).

## 5. Stratégie de mise en place

| Étape | Contenu | But |
| --- | --- | --- |
| 1. Préparation | Choisir 2 ou 3 fournisseurs, essayer les modèles, fixer prix et marges | Avoir une liste validée |
| 2. Pilote | 3 à 5 officines d'une même wilaya, installées par les techniciens de l'éditeur | Mesurer le temps d'installation et les pannes |
| 3. Ouverture régionale | Wilayas où un technicien ou un fournisseur délégué est disponible | Tenir les délais d'intervention |
| 4. Extension | Montage délégué aux fournisseurs dans les autres wilayas | Couvrir sans embaucher |

Présentation au pharmacien :
- à l'installation du logiciel, proposer le poste clé en main avec la licence ;
- aux officines déjà équipées, proposer d'abord le contrat de service, puis le renouvellement du matériel au fil des pannes ;
- arguments : un seul responsable en cas de panne, matériel garanti compatible, poste remis en route sans perte de données.

Fiche de mise en service signée par le pharmacien à chaque installation : matériel livré, numéros de série, essais faits (ticket, tiroir, douchette, sauvegarde).

## 6. Découpage en lots

Chaque lot est livrable seul et demande un « go ». Les lots 1 à 4 sont au serveur central ; le lot 5 est sur le poste de l'officine.

### Lot 1 — Fournisseurs et catalogue (central)

**Fait le 2026-12-07** (script central 102, écrans `/materiel/fournisseurs`, `/materiel/catalogue`, `/materiel/formules` ; détail dans [ecrans-central.md](ecrans-central.md) et [regles-metier.md](regles-metier.md)). Choix retenus : prix d'achat et marge enregistrés, prix de vente calculé ; trois types de formule fixes ; code de confirmation à chaque écriture sauf la note de suivi ; **le droit séparé sur les prix d'achat et les marges est reporté au lot 4** (à ce lot, tout compte éditeur les voit) ; écrans rangés sous « Officines » ; mode C non ouvert.

- Fournisseurs : raison sociale, contact, wilayas couvertes, délai de livraison, montage assuré ou non, mode de vente par défaut, notes de suivi datées, statut (en discussion, actif, arrêté).
- Catalogue : type de matériel, marque, modèle, fournisseur, prix d'achat, prix de vente, marge par défaut, durée de garantie du fournisseur, mention « essayé avec le logiciel » et date de l'essai.
- Formules : poste de caisse, poste de gestion, serveur, composées à partir du catalogue.
- Droit « voir les prix d'achat et les marges » : éditeur et ayants droit.
- Écrans : liste et fiche des fournisseurs, liste et fiche du catalogue.

**Complément du 2026-12-08** (script central 104) : référentiel des marques et modèles par type (liste de départ de 144 modèles courants), marque et modèle d'un article choisis dans ce référentiel, « Autre » pour en ajouter ; détail dans [regles-metier.md](regles-metier.md).

### Lot 2 — Commandes des officines (central)

**Fait le 2026-12-07** (script central 103, écran `/materiel/commandes` ; détail dans [ecrans-central.md](ecrans-central.md) et [regles-metier.md](regles-metier.md)). Réponses du titulaire : pièces en **références seulement** (pas de pièce jointe, contrairement à la ligne ci-dessous), étapes en **ordre strict**, envoi du devis **suivi seulement**. Choix par défaut : formule dépliée en ses articles, numéro D-AAAA-NNNN, code de confirmation à chaque écriture, devis accepté non modifiable.

- Devis pour une officine : formules ou matériel à l'unité, prix, date de validité.
- Mode de vente choisi à la commande ; marge ajustable ligne par ligne.
- Étapes : devis envoyé, accepté, payé, matériel commandé au fournisseur, livré, installé.
- Paiement comptant : un seul règlement par commande (date, mode), pas d'échéancier.
- Installation : qui monte (fournisseur ou technicien), date prévue, date faite.
- Pièces suivies selon le mode :
  - A : facture au pharmacien, facture d'achat du fournisseur reçue ;
  - B : facture du fournisseur au pharmacien (référence seulement), facture de marge au fournisseur, reversement (dû, reçu).
- Dans un premier temps, le central **suit** les factures (numéro, date, montant, pièce jointe) sans les produire ; la production en PDF attend les mentions légales (section 7).

### Lot 3 — Parc installé et garantie (central)

**Fait le 2026-12-08** (script central 105, écran `/materiel/parc` ; détail dans [ecrans-central.md](ecrans-central.md) et [regles-metier.md](regles-metier.md)). Choix retenus : emplacement saisi en texte libre (pas de liste des postes au central), garant dû au pharmacien = le fournisseur par défaut, garanties comptées depuis la date de pose.

- Parc par officine et par poste : matériel, numéro de série, date de pose, fin de garantie calculée, garant.
- Deux garanties prévues dès la conception : celle due au pharmacien et celle reçue du fournisseur (prépare le mode C sans refonte).
- Fiche de mise en service : essais faits, technicien, accord du pharmacien.
- Alerte : garanties qui finissent dans les 30 jours.

### Lot 4 — Interventions (central)

- Demande : panne, remplacement de poste, réinstallation du logiciel.
- Suivi : ouverte, prise en charge, renvoyée au fournisseur sous garantie, terminée.
- Compte « technicien » limité à ses interventions : il renseigne le rapport (constat, travail fait, pièce changée, durée, essais), sans accès aux prix, aux marges ni aux autres officines.
- Changement d'ordinateur : étape obligatoire « logiciel réinstallé par l'éditeur », avec mise à jour du parc.
- Historique par officine et par matériel.

**Fait le 2026-12-08** (script central 106, écrans `/materiel/interventions` et `/interventions` ; détail dans [ecrans-central.md](ecrans-central.md) et [regles-metier.md](regles-metier.md)). Réponses du titulaire : interventions affectées par l'éditeur ; renvoi hors garantie averti sans blocage ; changement d'ordinateur : nos logiciels installés sur le nouveau **et retirés de l'ancien**, ancien retiré et nouveau ajouté au parc. Droit « voit les prix d'achat et marges » par compte éditeur : fait aussi (script 107).

### Lot 5 — Écran « Matériel et service » (poste de l'officine)

- Voir les formules et le matériel validé, avec les prix de vente.
- Demander un devis, signaler une panne.
- Voir son parc, ses garanties et l'état de ses demandes.
- Réservé au titulaire.

**Fait le 2026-12-08** (script central 108, écran du poste `/admin/materiel`, écran de l'éditeur `/materiel/demandes` ; détail dans [regles-metier.md](regles-metier.md) et [ecrans-central.md](ecrans-central.md)). Réponses du titulaire : écran sur le **poste** (lecture et écriture au central avec le certificat, rien gardé au poste) ; devis demandé par **choix et message**, transformé par l'éditeur en devis relié ou classé ; panne signalée = **intervention ouverte** non affectée « demandée par l'officine » ; devis en **lecture seule** au poste. Choix par défaut à confirmer : offre = articles actifs et essayés d'un fournisseur actif et formules dont tous les articles le sont ; 3 demandes non traitées et 5 pannes ouvertes au plus par officine ; offre non filtrée par wilaya.

### Ordre et dépendances

| Lot | Dépend de | Utile dès |
| --- | --- | --- |
| 1 | Rien | La préparation |
| 2 | 1 | Le pilote |
| 3 | 2 | Le pilote |
| 4 | 3 | La première panne |
| 5 | 1 à 4 | L'ouverture régionale |

Pendant le pilote, les lots 1 à 3 suffisent : les demandes arrivent par téléphone et sont saisies au central.

## 7. Points ouverts

| Point | État |
| --- | --- |
| Mentions des factures émises par le central (numérotation, TVA, timbre) | INCONNU — à confirmer avec le comptable |
| Nature de la marge en mode B (commission ou prestation de service) | INCONNU — à confirmer avec le comptable |
| Activité de revente de matériel à déclarer au registre du commerce | INCONNU — à confirmer avec le comptable |
| Données personnelles des contacts professionnels (loi 18-07) | À CONFIRMER avec le juriste, en même temps que l'avis attendu pour Qarib |
| Nombre de techniciens et wilayas couvertes aujourd'hui | INCONNU |
| Fournisseurs retenus, modèles validés, prix | À définir à l'étape de préparation |
| Mode C (le central porte installation et garantie) | Prévu, non daté |
| Inscription libre des fournisseurs par une page publique | Envisagée dans la première proposition, non retenue à ce stade (les fournisseurs sont saisis par l'éditeur) ; à redécider |

## 8. Technique, à préciser au moment du go

- Tables nouvelles au serveur central : un script de migration `cloud` avec retour arrière et tests, et l'alignement des scripts d'initialisation.
- Données du central seulement : rien à synchroniser vers l'officine ; le lot 5 lit et écrit au central à la demande (certificat de l'officine), sans copie au poste.
- Aucun fichier ni écran n'a été étudié en détail pour ce chantier : l'emplacement exact des écrans dans le central reste à lire avant de coder.
