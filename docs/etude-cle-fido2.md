# Étude : clé de sécurité USB (FIDO2) pour la connexion et les actions sensibles

> Étude du 2026-12-18. **Aucun code** : document de décision. Le code ne commence qu'après le « go » du titulaire, lot par lot.
> Légende : **[CONSTATÉ]** lu dans le dépôt ou la doc ; **[À VÉRIFIER]** non établi, à essayer ou à confirmer avant le code.

## 1. Décisions du titulaire (2026-12-18, « ok reco »)

| N° | Question | Décision |
|---|---|---|
| D1 | Pour qui la clé est obligatoire | Titulaire, puis administrateurs ; facultative pour les vendeurs (activée par le titulaire) |
| D2 | Quand la clé est demandée | À la connexion et à chaque action sensible ; jamais pour une simple vente |
| D3 | Code PIN sur la clé | Oui (vérifié par la clé elle-même, jamais connu de Tracodex) |
| D4 | Même clé pour le poste et le serveur central | Oui, une seule clé par personne |
| D5 | Fourniture des clés | Achetées neuves par le titulaire (modèles conseillés), jamais fournies par l'éditeur |

Configuration retenue (même message) :
- le **titulaire** enregistre lui-même ses clés ; il enregistre celles d'un employé **en sa présence**, depuis la fiche de l'employé ;
- le technicien d'installation peut montrer la procédure, ne garde jamais de clé et ne connaît jamais le PIN ;
- l'**éditeur n'a aucun accès** : ni lecture, ni ajout, ni retrait à distance ;
- **deux clés** au moins avant d'activer la protection (une principale, une de secours au coffre) ;
- ajout et retrait : mot de passe ressaisi **et** code à 6 chiffres par e-mail ou SMS ; journal et alerte au titulaire.

## 2. Ce qui existe aujourd'hui [CONSTATÉ]

Source : `docs/securite-et-droits.md`, `docs/regles-metier.md` (Connexion et verrouillage).

| Protection | État |
|---|---|
| Poste autorisé (clé de poste dans le TPM, non exportable) | Fait (`IdentitePoste.cs`) |
| Mot de passe bcrypt, message d'échec unique, blocage 5 min après 5 erreurs | Fait (`SeConnecter.cs`, `EssaisConnexion.cs`) |
| Code comptoir (droits du comptoir seulement, blocage progressif jusqu'à 24 h) | Fait (`CodeComptoir.cs`) |
| Mot de passe ressaisi pour export, clé de scellement, matrice des droits, notifications | Fait |
| Code à 6 chiffres par SMS ou e-mail | **Super admin seulement** (`SuperAdmin.cs`) |
| Second facteur pour le titulaire | **Aucun** |

Faiblesses relevées :
1. tout repose sur un secret connu (mot de passe, code) : un mot de passe vu par-dessus l'épaule suffit ;
2. compteurs d'essais de mot de passe gardés **en mémoire** : remis à zéro au redémarrage du serveur (les codes comptoir, eux, sont comptés en base) ;
3. connexion de 12 h hors Administration.

La clé FIDO2 répond au point 1. Le point 2 est un lot séparé, indépendant (« compteurs en base »).

## 3. Contrainte technique principale : le poste n'est pas un navigateur [CONSTATÉ + À VÉRIFIER]

[CONSTATÉ] `Pharma.Desktop` est une application **WPF** (.NET 10, Windows) qui affiche des écrans Blazor dans
`Microsoft.AspNetCore.Components.WebView.Wpf` (moteur WebView2). Aucune trace de WebAuthn ni de FIDO dans le code.

La norme FIDO2 lie chaque clé enregistrée à un **identifiant de site** (« RP ID », un nom de domaine). Dans un navigateur, c'est
le navigateur qui vérifie que la page vient bien de ce domaine.

| Voie | Principe | Avantages | Risques |
|---|---|---|---|
| **A. API WebAuthn de Windows** (`webauthn.dll`) appelée par l'application WPF | Le poste demande lui-même à Windows d'utiliser la clé ; Windows affiche sa fenêtre « Touchez votre clé » et le PIN | Indépendant de WebView2 ; même fenêtre que le reste de Windows ; RP ID choisi par l'application (D4 possible) | [À VÉRIFIER] appel depuis .NET (bibliothèque existante ou déclarations d'appel natif à écrire) ; version de Windows minimale |
| B. WebAuthn dans la page Blazor (WebView2) | La page appelle `navigator.credentials` comme un site web | Code web classique | [À VÉRIFIER, probable blocage] l'adresse interne de la WebView n'est pas un vrai domaine : WebAuthn la refuse en général ; comportement de WebView2 non garanti |

**Recommandation : voie A.** Le serveur (Pharma.Api) vérifie la signature de la clé ; le poste ne fait que relayer.

Serveur central (`Pharma.Cloud.Web`, navigateur sur un vrai domaine) : WebAuthn classique du navigateur. Pour D4 (même
clé partout), le RP ID doit être **le domaine du central** sur le poste aussi [À VÉRIFIER : domaine non choisi tant que
l'hébergeur ne l'est pas ; la voie A permet de fixer ce RP ID ; à défaut, une clé = deux enregistrements, un par logiciel,
transparents pour le titulaire].

Vérification côté serveur : bibliothèque .NET de vérification FIDO2 [À VÉRIFIER : choix, licence, maintenance, prise en charge
de .NET 10] ou vérification écrite par nous (signature ECDSA P-256 et compteur) ; je recommande une bibliothèque reconnue,
après vérification de sa licence et de son suivi.

## 4. Parcours proposés

### 4.1 Enregistrer une clé (titulaire)
1. Réglages › Sécurité › **Mes clés de sécurité** : mot de passe ressaisi, puis code à 6 chiffres (e-mail ou SMS ; mécanisme du super admin réutilisé).
2. « Ajouter une clé » : Windows demande de brancher la clé, de **créer le PIN** (clé neuve) ou de le saisir, puis de **toucher la clé**.
3. Nom de la clé (« principale », « coffre »). Enregistré : identifiant public de la clé, clé publique, compteur, modèle si lisible, date, poste. **Jamais** le PIN, jamais de secret.
4. Protection active **seulement à la 2e clé** ; avant, bandeau « Ajoutez une clé de secours pour activer la protection ».
5. Journal (`cle_securite_ajoutee`) et alerte e-mail + SMS au titulaire.

### 4.2 Enregistrer la clé d'un employé
Fiche de l'employé (titulaire seul), employé présent : mêmes étapes ; c'est l'employé qui choisit son PIN et touche la clé.
Journal avec les deux noms.

### 4.3 Se connecter
Identifiant + mot de passe, puis « Touchez votre clé » (PIN demandé par Windows). Sans clé valable : connexion refusée,
message « Clé de sécurité requise ». Code comptoir inchangé (D2 : pas de clé pour la vente).

### 4.4 Action sensible
Liste proposée : export, matrice des droits, utilisateurs et droits, Mon offre, 2e serveur et clé de scellement,
notifications, sécurité de la base, droits des patients, ajout ou retrait de clé, nouvelle époque de synchronisation.
La clé **remplace** la ressaisie du mot de passe pour ces actions (plus rapide et plus sûr) [À DÉCIDER : remplacer ou
s'ajouter ; reco : remplacer].

### 4.5 Clé perdue, PIN oublié, départ
| Cas | Parcours |
|---|---|
| Une clé perdue | Retrait avec l'autre clé ; refusée immédiatement ; acheter une nouvelle clé |
| Les deux clés perdues | Compte super admin (fichier chiffré du PC serveur + code à 6 chiffres) : retrait des clés, puis réenregistrement |
| PIN oublié ou bloqué | Réinitialisation de la clé (efface tout dessus) puis réenregistrement |
| Employé qui part | Désactiver le compte retire ses clés |
| Clé oubliée à la maison | [À DÉCIDER] reco : code de secours à usage unique imprimé à l'activation, rangé au coffre, journalisé et alerté |

## 5. Sécurité : pas de baisse, une seule ouverture à surveiller

- Aucune protection actuelle n'est retirée.
- **Point sensible** : la procédure de secours (super admin, code de secours) devient la porte d'entrée d'un attaquant. Compensation : alerte au titulaire à chaque usage, journal, code de secours à usage unique.
- Le 2e serveur doit connaître les clés : la table est répliquée comme les autres (aucune table non journalisée).

## 6. Données et scripts (prévision, rien d'écrit)

- Une table officine des clés (employé, identifiant public, clé publique, compteur, nom, dates, poste d'enregistrement, état) ;
  script numéroté à la suite, idempotent, avec retour arrière et init à jour (règle des scripts SQL).
- Central : même table côté éditeur pour D4, sans aucun accès de l'éditeur aux clés (lecture refusée à son rôle).
- Journaux : ajout, retrait, refus, usage du secours.

## 7. Lots proposés (chacun sur « go »)

| Lot | Contenu |
|---|---|
| F0 | Essai technique sans rien livrer : voie A sur un poste Windows réel avec une vraie clé ; résultat consigné ici |
| F1 | Enregistrement et retrait des clés (titulaire), table, journal, alertes |
| F2 | Connexion avec clé (titulaire, administrateurs) |
| F3 | Actions sensibles avec clé |
| F4 | Clés des employés, réglage « facultative » pour les vendeurs |
| F5 | Secours : code de secours, reprise par le super admin |
| F6 | Serveur central (D4) : après le choix de l'hébergeur et du domaine |

Chaque lot : tests, docs (`regles-metier.md`, `securite-et-droits.md`, `fonctionnalites.md`), charte graphique, essai réel.

## 8. Points à vérifier avant le lot F0

1. Version minimale de Windows des postes pour l'API WebAuthn (postes réels en officine).
2. Appel de l'API WebAuthn de Windows depuis .NET 10 (bibliothèque ou appel natif).
3. Bibliothèque de vérification côté serveur : licence, suivi, compatibilité .NET 10.
4. Comportement si Windows Hello (empreinte, visage) est proposé à la place de la clé USB : l'accepter ou non [À DÉCIDER ; reco : clé USB seulement, pour que l'accès ne reste pas attaché à un seul PC].
5. Modèles de clés trouvables en Algérie, prix et import (douane).
6. Domaine du central pour D4 (dépend de l'hébergeur).

## 9. Questions au titulaire (avec recommandation)

| N° | Question | Recommandation |
|---|---|---|
| Q1 | La clé remplace-t-elle la ressaisie du mot de passe pour les actions sensibles ? | Oui, remplacer |
| Q2 | Code de secours imprimé si la clé est oubliée ? | Oui, à usage unique, au coffre, alerte à chaque usage |
| Q3 | Windows Hello accepté à la place de la clé ? | Non, clé USB seulement |
| Q4 | Ordre des lots | F0 d'abord (essai), puis F1 à F5 ; F6 après l'hébergeur |
