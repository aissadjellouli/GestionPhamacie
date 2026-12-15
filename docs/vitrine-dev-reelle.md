# Tracodex Qarib sur la base de développement : procédure

But : voir dans l'application Tracodex Qarib les **officines réelles de la base centrale de développement** (`pharmacie_cloud_dev`),
publiées par le central local, au lieu de l'image fictive de l'essai P1 (profil « Vitrine (essai) »).
Poste de développement seulement. Pour la production : [vitrine-exploitation.md](vitrine-exploitation.md), § 10.

Règles :
- **Les secrets sont posés par le titulaire**, par commande PowerShell, en variables **utilisateur** Windows, comme pour le central et
  l'officine. Aucun mot de passe dans un fichier, dans `launchSettings.json` ni dans le dépôt.
- **Clés, certificats et données de la vitrine restent hors du dépôt.**
- **L'interrupteur de l'éditeur reste coupé** tant que le titulaire n'a pas dit de l'ouvrir, même sur la base de développement.

## 0. Script de préparation (2026-12-10, « go script publication dev »)

`scripts\dev\preparer_publication_vitrine.ps1` fait les étapes 2 à 5 ci-dessous pour une base centrale de **développement ou de test** (`pharmacie_cloud_dev`, `pharmacie_cloud_test` ou une copie d'essai ; toute autre base est refusée) : il compile l'outil du central hors du dépôt, réutilise la clé et les certificats s'ils existent (jamais remplacés), et écrit **un fichier de réglages sans secret** (`<dossier du site>\reglages-publication-<base>.txt`) que le titulaire recopie lui-même. Il n'écrit dans aucune configuration réelle et ne touche jamais l'interrupteur de l'éditeur. L'étape 1 (variables utilisateur) reste au titulaire. Connexion du propriétaire de la base : `PHARMA_CLOUD_ADMIN_CONNEXION` posée pour la fenêtre seulement, sinon demandée sans écho.

```powershell
.\scripts\dev\preparer_publication_vitrine.ps1                 # dev ; -Base pharmacie_cloud_test pour le test
.\scripts\dev\preparer_publication_vitrine.ps1 -Verifier       # contrôle du site, une fois les réglages posés
```

Essayé le 2026-12-10 sur `pharmacie_cloud_dev` : clé et certificats réutilisés, valeurs identiques à celles des profils du 2026-12-01. **Il n'existe pas encore de base `pharmacie_cloud_test`** : pour le test, la créer d'abord (scripts centraux, init) puis lancer le script avec `-Base`.

## 1. Variables utilisateur (titulaire, une seule fois)

PowerShell de Windows (5.1) : coller **une seule ligne à la fois** (un collage de plusieurs lignes peut en inverser l'ordre).

| Variable | Valeur | Lue par |
|---|---|---|
| `PHARMA_CLOUD_MOT_DE_PASSE` | mot de passe du central (déjà posée) | console du central (`TRACODEX_CENTRAL_MOT_DE_PASSE`, nom ancien accepté) : chiffre la clé de signature et le certificat client |
| `TRACODEX_VITRINE_CLIENT_MDP` | même valeur que le mot de passe du central | API centrale : ouvre le PFX du certificat client |
| `TRACODEX_VITRINE_CERTIFICAT_MDP` | tirée au hasard, jamais affichée | vitrine : ouvre le PFX du certificat TLS du port d'ingestion |

```powershell
[Environment]::SetEnvironmentVariable('TRACODEX_VITRINE_CLIENT_MDP', [Environment]::GetEnvironmentVariable('PHARMA_CLOUD_MOT_DE_PASSE','User'), 'User')
```
```powershell
$b = New-Object byte[] 24; (New-Object System.Security.Cryptography.RNGCryptoServiceProvider).GetBytes($b); [Environment]::SetEnvironmentVariable('TRACODEX_VITRINE_CERTIFICAT_MDP', [Convert]::ToBase64String($b), 'User'); $b = $null
```
Contrôle (affiche `True` deux fois, jamais la valeur) :
```powershell
'TRACODEX_VITRINE_CERTIFICAT_MDP','TRACODEX_VITRINE_CLIENT_MDP' | % { "$_ : " + [bool][Environment]::GetEnvironmentVariable($_,'User') }
```
Puis **redémarrer Visual Studio** (il ne lit les variables utilisateur qu'au démarrage).

Fait le 2026-12-01 sur le poste de développement.

## 2. Clé de signature du central

Console de l'API centrale, avec les variables du central (`PHARMA_CLOUD_CONNEXION`, `PHARMA_CLOUD_DOSSIER`, mot de passe) :
```powershell
dotnet src\Pharma.Cloud.Api\bin\Debug\net10.0\Pharma.Cloud.Api.dll --vitrine-cle generer
```
- Crée la paire ECDSA P-256 ; la clé privée, chiffrée, va dans `<PHARMA_CLOUD_DOSSIER>\cles-vitrine\signature-principale.pem` (jamais
  remplacée par une nouvelle génération) ; la clé publique est enregistrée dans `pharmacie_cloud_dev` et **affichée** : la noter pour
  l'étape 5.
- `--vitrine-cle afficher` la réaffiche.

## 3. Certificat client du central

```powershell
dotnet src\Pharma.Cloud.Api\bin\Debug\net10.0\Pharma.Cloud.Api.dll --vitrine-cle certificat --sortie <PHARMA_CLOUD_DOSSIER>\cles-vitrine\client-dev.pfx
```
Auto-signé, usage client seulement, 3 ans ; PFX protégé par le mot de passe du central. **Noter l'empreinte SHA-256 affichée** (étape 5).

## 4. Certificat TLS du port d'ingestion de la vitrine (5097)

Certificat de test auto-signé pour `localhost`, rangé hors du dépôt dans `C:\MesAtlassian\demo-tracodex\outils\qarib-dev\` (une ligne) :
```powershell
$c = New-SelfSignedCertificate -DnsName localhost -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(2); Export-PfxCertificate -Cert $c -FilePath C:\MesAtlassian\demo-tracodex\outils\qarib-dev\ingestion-localhost.pfx -Password (ConvertTo-SecureString ([Environment]::GetEnvironmentVariable('TRACODEX_VITRINE_CERTIFICAT_MDP','User')) -AsPlainText -Force) | Out-Null; Remove-Item ("Cert:\CurrentUser\My\" + $c.Thumbprint); [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($c.RawData)).Replace('-','')
```
La dernière valeur affichée est l'**empreinte SHA-256** du certificat : le central l'épingle (`Vitrine:Publication:EmpreinteServeur`).

## 5. Réglages (profils Visual Studio, sans mot de passe)

**Vitrine** (profil « Vitrine (dev réelle) ») :

| Variable | Valeur |
|---|---|
| `Vitrine__Ouverte` | `true` (développement ; l'interrupteur du central décide encore de ce qui est montré) |
| `Vitrine__Dossier` | `C:\MesAtlassian\demo-tracodex\outils\qarib-dev\donnees` (distinct de l'image fictive) |
| `Vitrine__ClesPubliques__0__Cle` / `__Role` | clé publique de l'étape 2 / `principale` |
| `Vitrine__Ingestion__EmpreintesClients__0` | empreinte de l'étape 3 |
| `Vitrine__Ingestion__CertificatServeur` | `C:\MesAtlassian\demo-tracodex\outils\qarib-dev\ingestion-localhost.pfx` |
| `Vitrine__Public__Port` / `Vitrine__Ingestion__Port` | `5096` / `5097` |
| `Journaux__Dossier` | `C:\MesAtlassian\demo-tracodex\outils\qarib-dev\journaux` |

**Central** (profil « Central (publication dev) » de `Pharma.Cloud.Api`) :

| Variable | Valeur |
|---|---|
| `Vitrine__Publication__Adresse` | `https://localhost:5097` |
| `Vitrine__Publication__CertificatClient` | `<PHARMA_CLOUD_DOSSIER>\cles-vitrine\client-dev.pfx` |
| `Vitrine__Publication__EmpreinteServeur` | empreinte de l'étape 4 |

Le mot de passe du PFX client est lu dans `TRACODEX_VITRINE_CLIENT_MDP`, celui du certificat TLS dans `TRACODEX_VITRINE_CERTIFICAT_MDP`.
**Service patient** (profil « Qarib (dev réelle) » de `Pharma.Patient`, port 5098, où la vitrine renvoie `/api/patient/`) :

| Variable | Valeur |
|---|---|
| `Patient__Ouvert` | `true` (développement seulement) |
| `Patient__Demandes__Ouvertes` | `true` : page de première demande `https://localhost:5096/demande.html` utilisable (développement seulement) |
| `Patient__OriginesAutorisees__0` | `https://localhost:5096` (la vitrine dev réelle est servie en https) |

Base et clés lues dans les variables utilisateur `PHARMA_QARIB_CONNEXION`, `PHARMA_CLOUD_CONNEXION`, `PHARMA_QARIB_CLE_CHIFFREMENT`, `PHARMA_QARIB_CLE_EMPREINTE`. En production les deux verrous restent fermés tels que livrés.

Configuration de démarrage multiple : « API + Poste + Central + Vitrine (dev réelle) » (`PharmaOfficine.slnLaunch`), service patient compris (2026-12-15). Sans lui, la page de demande affiche « Les demandes sont fermées pour le moment ».

## 6. Vérifier l'envoi

1. Lancer la configuration « API + Poste + Central + Vitrine (dev réelle) ».
2. `dotnet src\Pharma.Cloud.Api\bin\Debug\net10.0\Pharma.Cloud.Api.dll --vitrine-envoyer` (ou attendre le cycle de 5 minutes), puis
   `--vitrine-etat` : dernier envoi reçu par la vitrine.
3. `http://localhost:5096/api/v1/etat` répond `fermee` tant que l'interrupteur est coupé (comportement attendu). Ou
   `scripts\mep\verifier_vitrine.ps1 -EtatAttendu fermee` (voir [scripts-mep.md](scripts-mep.md)).

Un accord, un retrait, une fiche ou des horaires changés au poste de développement arrivent au central par la synchronisation (une fois par période du poste) ; le central refait alors l'image **tout de suite** (signal en mémoire, au plus un calcul toutes les 20 s), sans attendre le cycle de 5 minutes : l'officine apparaît ou disparaît de la vitrine environ 1 seconde après la réception du lot (journal du central : « un lot reçu touche les tables de la vitrine »). Une exclusion de l'éditeur ou la coupure de l'interrupteur suivent encore le cycle de 5 minutes. Alerte de publication (tuile rouge sur l'accueil Tracodex Qarib) : [vitrine-exploitation.md](vitrine-exploitation.md) § 9.7 ; sans les variables `TRACODEX_CENTRAL_SMTP_*` l'API centrale n'envoie pas d'e-mail (la tuile alerte quand même).

## 7. Voir des officines

1. **Accord des officines** : sur le poste de chaque officine de développement, Administration › Tracodex Qarib : fiche publique,
   horaires, charte lue jusqu'au bout, accord (titulaire, mot de passe). Le 2026-12-01, aucune officine de développement n'avait
   d'accord actif (celui de `pharmacie_test` a été retiré après l'essai C2).
2. **Interrupteur de l'éditeur**, **sur décision explicite du titulaire** : écrans du central › Tracodex Qarib, cases R1, R4 et R7 et
   code. Les officines publiables apparaissent au cycle suivant (5 minutes au plus).
3. **Refermer** après l'essai : couper l'interrupteur (code seul) ; la vitrine se vide au cycle suivant.

## 8. Revenir à l'image fictive

Configuration « API + Poste + Central + Vitrine (essai) » : image fictive de l'essai P1, sans clé ni central. Les deux profils ont des
dossiers de données distincts et ne se mélangent pas.

## 9. Mentions légales fictives de développement (2026-12-01)

**Données FICTIVES, sur `pharmacie_cloud_dev` seulement. Elles ne vont JAMAIS en production** : aucun script du dépôt ne les pose (le script 085 ne pose rien), elles ont été saisies par une requête paramétrée hors dépôt. Chaque valeur se termine par « (fictif) ».

| Champ | Valeur de développement |
|---|---|
| Éditeur : raison sociale | Éditeur d'essai (fictif) |
| Forme juridique | SARL (fictif) |
| Adresse | 00, rue de l'Exemple, Hydra 16035, Alger (fictif) |
| N° RC | 16/00-0000000 B 26 (fictif) |
| NIF | 000000000000000 (fictif) |
| Directeur de la publication | Directeur d'essai (fictif) |
| Téléphone | 021 00 00 00 (fictif) |
| Courriel | contact@exemple.dz (fictif) |
| Hébergeur : nom | Hébergeur d'essai (fictif) |
| Hébergeur : adresse | 00, rue de l'Hébergement, Bab Ezzouar 16024, Alger (fictif) |
| Hébergeur : téléphone | 021 00 00 01 (fictif) |
| Droits (loi 18-07) : adresse postale | 00, rue des Droits, Hydra 16035, Alger (fictif) |
| Droits : courriel | droits@exemple.dz (fictif) |
| Durée du journal d'accès du proxy | 30 jours |

Avant l'ouverture de Qarib, **l'éditeur saisit les vraies valeurs** à l'écran Tracodex Qarib › Mentions légales ; sur une base de production, tant qu'un champ est vide, l'application affiche « À COMPLÉTER ».
Pour retirer les valeurs fictives de développement : même écran, champs vidés, code de confirmation.

## Points à vérifier

- **Fait le 2026-12-01** sur le poste du titulaire : étapes 1 à 6 (clés et certificats créés par le titulaire dans sa fenêtre
  PowerShell, avec `TRACODEX_CENTRAL_ADMIN_CONNEXION` posée pour la fenêtre seulement ; profils « Vitrine (dev réelle) » et
  « Central (publication dev) » et configuration « API + Poste + Central + Vitrine (dev réelle) » ajoutés au dépôt sans aucun mot de
  passe ; instantané n° 15 signé, vérifié et appliqué, `/api/v1/etat` = `fermee`, interrupteur coupé). Pas à pas complet, pièges
  compris : [nouveau-poste-developpeur.md](nouveau-poste-developpeur.md) § 6 bis (étapes A à J).
- Sur un autre poste, la clé publique et les deux empreintes des profils sont à remplacer par celles du poste.
- Le chemin de la DLL de la console suppose une compilation Debug ; adapter si l'API centrale est compilée ailleurs (`bin\horsvs\…`).
