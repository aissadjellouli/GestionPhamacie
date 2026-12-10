# Essai du serveur principal et du 2e serveur dans deux machines virtuelles

Rédigé le 2026-12-10, à la demande du titulaire. But : faire sur un seul PC, avec deux machines virtuelles VirtualBox, l'installation
complète du serveur principal et du 2e serveur (PostgreSQL, base de l'officine, API), puis l'essai de bascule réel exigé avant toute mise
en service (parcours C, étape 16). Ce document ne remplace pas la procédure : il dit **dans quel ordre** suivre
[mise-en-production.md](mise-en-production.md) (parcours A et C) dans ce montage. Les commandes complètes, les comptes et les résultats
attendus sont dans ce document de référence.

## Répartition (proposée, à valider par le titulaire)

| Machine | Rôle | Ce qu'on y installe |
|---|---|---|
| `win11` (machine virtuelle) | Serveur principal | PostgreSQL 18, base de l'officine, API (service « Tracodex API ») |
| `win11-2` (machine virtuelle) | 2e serveur | PostgreSQL 18 (copie de la base tenue à jour), API en veille |
| PC hôte | PC des sources et poste de caisse | Fabrique la livraison ; programme du poste |

**À trancher** :

- Le 2e serveur ne doit porter **aucune session Windows d'employé** (parcours C, étape 7) : `win11-2` ne sert donc pas de poste.
- L'essai de bascule demande **au moins deux postes** (parcours C, étape 16) : ajouter une 3e machine virtuelle comme poste, ou accepter un seul
  poste (le PC hôte) pour un premier essai.
- Le PC hôte porte déjà les variables de développement du poste : les sauvegarder avant l'étape 3, puisque les variables du poste de
  l'essai les remplacent.

## Étape 0 : VirtualBox (machines éteintes pour les réglages 3 à 5)

1. Finir l'installation de Windows dans les deux machines, avec un compte **local** administrateur.
2. Installer les **Additions invité** : menu Périphériques › Insérer l'image CD des Additions invité, lancer l'installeur, redémarrer.
3. Éteindre les deux machines.
4. Configuration › Réseau : activer la **carte 2** en « Réseau privé hôte » (VirtualBox Host-Only Ethernet Adapter). Garder la carte 1 en
   NAT (accès à Internet, téléchargement de PostgreSQL).
5. Configuration › Dossiers partagés : partager **en lecture seule** le dossier de livraison du PC hôte (étape 1).
6. Rallumer et donner une adresse fixe à la carte « privé hôte » de chaque machine (proposition, à vérifier dans Fichier › Outils ›
   Gestionnaire de réseau, la plage peut différer) :
   - `win11` : `192.168.56.10` ;
   - `win11-2` : `192.168.56.11` ;
   - PC hôte : `192.168.56.1` (adresse donnée par VirtualBox).
7. Dans les deux machines : fuseau horaire Algérie (UTC+1), puis prendre un **instantané** « Windows propre » (retour possible à tout moment).

## Étape 1 : la livraison (PC hôte)

Depuis le dossier du dépôt :

```powershell
.\scripts\mep\creer_livraison.ps1 -Sortie "C:\livraison-vm" -SansObfuscation -SansManifeste
```

- `-SansObfuscation` et `-SansManifeste` fabriquent une **livraison d'essai** : elle ne se livre jamais en officine, mais n'exige ni l'outil
  d'obfuscation activé ni la clé privée de livraison de l'éditeur.
- **Attendu** : `C:\livraison-vm\Api\Tracodex.Api.exe`, `C:\livraison-vm\Poste\` et `C:\livraison-vm\scripts\`.

## Étape 2 : `win11`, serveur principal (parcours A)

Suivre [mise-en-production.md](mise-en-production.md), parcours A, dans cet ordre :

1. **2.1 à 2.4** : installer PostgreSQL 18, compte `pharma_app`, fuseau horaire, PostgreSQL fermé au réseau.
2. **4.2 et 4.3** : copier `Api\` vers `C:\Program Files\Tracodex\Api` et le dossier `scripts\` (depuis le dossier partagé).
3. **3.1** : créer la base.
   ```powershell
   .\scripts\mep\creer_base_officine.ps1 -Base tracodex -DossierDepot "C:\Program Files\Tracodex\Api"
   ```
   **Attendu** : « Terminé », compte de départ `titulaire`. Pour l'essai du passage d'une officine légère (lot MN2), ajouter
   `-OfficineId <code de l'officine au central>`.
4. **4.4 à 4.9** : secrets de l'API, autorité HTTPS (**une seule pour toute la pharmacie**), service « Tracodex API », clé de ce serveur,
   vérification de l'API, sauvegarde de la clé de scellement.
5. Instantané « principal installé ».

## Étape 3 : le poste (PC hôte, parcours A, étapes 5 à 8)

1. **5.3 et 5.4** : copier l'autorité de la pharmacie et l'installer dans les racines de confiance de l'ordinateur.
2. **5.5 à 5.7** : installer le programme du poste, régler ses variables (adresse du principal : `192.168.56.10`), ouvrir Tracodex Officine.
3. **7** : vérifier le HTTPS (port 5080 fermé, écoutes, contrôle depuis le poste).
4. **8** : connexion `titulaire`, choix du mot de passe personnel.

## Étape 4 : `win11-2`, 2e serveur (parcours C)

1. Installer PostgreSQL 18 (parcours A, étape 2.1), **sans créer de base** : la copie viendra du principal.
2. **C2** : copier `scripts\second-serveur` sur les deux serveurs (dossier de destination « À CONFIRMER » dans la procédure).
3. **C3 et C4** (sur `win11`) :
   ```powershell
   .\preparer-principal.ps1 -AdresseSecond 192.168.56.11 -AdressePrincipal 192.168.56.10 -Essai
   .\preparer-principal.ps1 -AdresseSecond 192.168.56.11 -AdressePrincipal 192.168.56.10
   ```
   Noter le mot de passe du rôle de réplication (au coffre).
4. **C4 bis et C5** : ouvrir le port 5432 au seul 2e serveur, puis déclarer le 2e serveur à l'API du principal.
5. **C6** : le titulaire exporte la clé de scellement (fichier `.pocle`).
6. **C7 et C8** (sur `win11-2`) : mêmes secrets et variables que le principal ; certificat HTTPS signé par **la même autorité**.
7. **C9** : initialiser la réplique (d'abord avec `-Essai`).
   ```powershell
   .\initialiser-second-serveur.ps1 -Principal 192.168.56.10 -EmpreinteJetonPrincipal <empreinte du principal> -FichierCle <fichier .pocle>
   ```
8. **C10 à C12** : déclarer le principal (`SecondServeur__AutreServeur`), démarrer l'API en veille, clé de ce serveur, contrôler la réplique.
9. **C12 bis à C12 quater** : copie de la GED (partage en lecture seule, essai de copie, copie automatique).
10. **C13 à C15** : adresse de secours sur le poste, alertes, réplication synchrone (aucune vente perdue).
11. Instantané « deux serveurs installés » sur les deux machines.

## Étape 5 : essai de bascule (parcours C, étape 16, obligatoire)

1. Faire une vente sur le poste.
2. Dans VirtualBox, sur `win11` : Machine › **Éteindre** (coupure de courant franche, pas un arrêt de Windows).
3. **Attendu** : `win11-2` se promeut seul, le poste bascule vers lui, aucune vente perdue (voir
   [second-serveur-local.md](second-serveur-local.md) § 15 à 18 pour les essais déjà faits sur un seul PC).
4. Consigner le résultat dans [second-serveur-local.md](second-serveur-local.md) et le RAF ; revenir aux instantanés pour rejouer.

## Inconnus à lever avant de commencer

- Adresses réelles de la plage « privé hôte » de VirtualBox sur ce PC.
- Mémoire et disque donnés à chaque machine (minimum du PC serveur : [mise-en-production.md](mise-en-production.md), « Matériel et Windows du PC serveur »).
- Dossier de destination de `scripts\second-serveur` (« À CONFIRMER » dans la procédure).
