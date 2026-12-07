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
| Ordonnances des patients (Qarib) | Pas par le portail seul | Fort | La photo ne se déchiffre que sur le serveur de l'officine |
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
2. **Droit « reseaux »** : accordé seulement depuis le poste.
3. **Localisation et fiche** : saisies sur le poste, montées par la synchronisation.
4. **Officine silencieuse** : écartée après 15 jours sans synchronisation.

## 5. Ordonnances : deux voies

| Voie | Principe | Avantage | Inconvénient |
| --- | --- | --- | --- |
| Petit programme installé chez le pharmacien (conseillée) | Il garde la clé, reçoit et affiche l'ordonnance, sonne à l'arrivée ; jugement à la main, sans réservation de stock ni vente | Le principe de sécurité est conservé | Un programme à installer et à maintenir à côté d'un autre logiciel |
| Déchiffrement au central | Le portail affiche l'ordonnance | Rien à installer | Contraire à l'engagement actuel (« le central ne peut pas la lire »), plus lourd devant le juriste |

Conseil : sortir les ordonnances de la première version ; Qarib est de toute façon coupé tant que les avis juridiques manquent.

## 6. Prérequis techniques

- Type d'officine « légère » au central : inscription, pièce justificative, validation par l'éditeur.
- Saisie au central de la localisation, des horaires, de la fiche et de l'accord de publication, pour ce type d'officine seulement.
- Droit « reseaux » accordé à l'inscription ; exemption de la règle des 15 jours.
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
| Devenir du pack G, qui vend aujourd'hui les réseaux aux clients | Décision du titulaire |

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

## 9. Parcours vers le logiciel complet

1. Inscription gratuite, validée par l'éditeur.
2. Usage des services, avec la mention « automatique avec le logiciel complet » là où la saisie est manuelle.
3. Relance après quelques semaines : démonstration, puis offre de migration.
4. Passage au logiciel complet avec le même compte.

Argument de vente tiré de la limite technique : sans le logiciel, l'officine n'apparaît pas dans les recherches des confrères et répond à la main.

## 10. Ordre conseillé

| Étape | Contenu |
| --- | --- |
| 1 | Officine légère : inscription, validation, fiche et localisation au central |
| 2 | Gardes et réseaux d'entraide ouverts à ces officines |
| 3 | Recherche de produit en consultation, fiche publique |
| 4 | Campagnes et annonces |
| 5 | Ordonnances, par un programme installé, après les avis juridiques |

Les étapes 1 à 3 suffisent pour faire connaître le logiciel.
