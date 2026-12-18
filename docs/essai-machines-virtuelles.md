# Essai de l'officine, du 2e serveur, du central et de deux postes dans des machines virtuelles

Rédigé le 2026-12-10 (plan), réécrit le 2026-12-18 en **manuel** : il décrit ce qui a été **réellement fait**, dans l'ordre, avec les
commandes, les résultats constatés et les pièges rencontrés. But : faire sur un seul PC, avec des machines virtuelles VirtualBox,
l'installation complète du serveur principal et du 2e serveur (PostgreSQL, base de l'officine, API), d'un serveur central et de deux postes
de caisse, puis l'essai de bascule réel exigé avant toute mise en service (parcours C, étape 16).

Ce manuel ne remplace pas la procédure : pour chaque étape de l'officine, il renvoie à [mise-en-production.md](mise-en-production.md)
(parcours A, C et E), document de référence des commandes, comptes et résultats attendus. Il ajoute ce qui est propre aux machines
virtuelles et la façon de tout piloter **depuis le PC hôte**, sans clavier ni souris dans les machines.

État : les étapes marquées **[FAIT]** ont été exécutées et constatées ; **[EN COURS]** et **[À FAIRE]** ne le sont pas encore.

**Outils** (`scripts\dev\vm\`, développement seulement, jamais en officine ; aide : `Get-Help .\scripts\dev\vm\<script>.ps1 -Full`) :

| Script | Rôle |
|---|---|
| `generer_secrets.ps1` | Tire les secrets de l'essai (§ 2) dans le dossier d'essai, hors dépôt ; ne remplace jamais un secret existant |
| `creer_vm.ps1` | Crée ou réinstalle une machine (§ 3 et 4) : matériel, carte 2, adresse réservée, installation sans assistance, fin d'installation complétée, démarrage sur le DVD |
| `surveiller_vm.ps1` | Relance à froid une machine figée au redémarrage ; s'arrête quand les machines acceptent les commandes (§ 4) |
| `lancer_dans_vm.ps1` | Copie secrets, livraison, installeur PostgreSQL et script dans une machine, l'exécute en administrateur, rapatrie le journal (§ 5) |
| `vm_communs.ps1` | Fonctions communes (chargé par les autres) |
| `invite\second-serveur-1.ps1` | Exécuté dans `win11-2` : réseau, PostgreSQL sans base, API et scripts (§ 7) |
| `invite\serveur-principal.ps1` | Exécuté dans `win11` : parcours A, étapes 2 à 4 (§ 8) |

Dossier d'essai : `essai-vm`, à côté du dossier du dépôt (ici `C:\MesAtlassian\essai-vm`, hors dépôt ; ou la variable `TRACODEX_ESSAI_VM`) : `motdepasse.txt`, `secrets\`, `journaux\`.
Droits limités à l'utilisateur courant et au système. Les scripts exécutés dans une machine effacent `C:\essai\secrets` en fin de course.

Enchaînement complet depuis le dossier du dépôt (PowerShell du PC hôte) :

```powershell
.\scripts\dev\vm\generer_secrets.ps1
$iso = "<image Windows11_Client_x64_fr-fr.iso>"
.\scripts\dev\vm\creer_vm.ps1 -Nom win11 -Adresse 192.168.56.10 -Iso $iso -Reinstaller      # -Reinstaller : machine existante, disque effacé
.\scripts\dev\vm\creer_vm.ps1 -Nom win11-2 -Adresse 192.168.56.11 -Iso $iso -Reinstaller
.\scripts\dev\vm\creer_vm.ps1 -Nom win11-central -Adresse 192.168.56.12 -Iso $iso
.\scripts\dev\vm\creer_vm.ps1 -Nom win11-poste1 -Adresse 192.168.56.13 -Iso $iso
.\scripts\dev\vm\creer_vm.ps1 -Nom win11-poste2 -Adresse 192.168.56.14 -Iso $iso
.\scripts\dev\vm\creer_vm.ps1 -Nom win11-qarib -Adresse 192.168.56.15 -Iso $iso
.\scripts\dev\vm\surveiller_vm.ps1 -Vm win11, win11-2, win11-central, win11-poste1, win11-poste2, win11-qarib
.\scripts\mep\creer_livraison.ps1 -Sortie "C:\livraison-vm" -SansObfuscation -SansManifeste
$pg = "<postgresql-18.x-windows-x64.exe>"
.\scripts\dev\vm\lancer_dans_vm.ps1 -Vm win11-2 -Script .\scripts\dev\vm\invite\second-serveur-1.ps1 -Livraison C:\livraison-vm `
    -InstalleurPostgres $pg -Secrets pg_postgres
.\scripts\dev\vm\lancer_dans_vm.ps1 -Vm win11 -Script .\scripts\dev\vm\invite\serveur-principal.ps1 -Livraison C:\livraison-vm `
    -InstalleurPostgres $pg -Secrets pg_postgres, pharma_app, jwt, interserveurs, phrase_pfx
```

## 1. Répartition

| Machine (VirtualBox) | Rôle | Adresse « privé hôte » | Ce qu'on y installe |
|---|---|---|---|
| `win11` | Serveur principal | `192.168.56.10` | PostgreSQL 18, base `tracodex`, API (service « Tracodex API »), autorité HTTPS de la pharmacie |
| `win11-2` | 2e serveur | `192.168.56.11` | PostgreSQL 18 (copie de la base tenue à jour), API en veille |
| `win11-central` | Serveur central (hébergement de l'éditeur) | `192.168.56.12` | Base centrale, API centrale, portail (parcours E) |
| `win11-poste1` | Poste « Caisse 1 » | `192.168.56.13` | Programme du poste |
| `win11-poste2` | Poste « Caisse 2 » | `192.168.56.14` | Programme du poste (l'essai de bascule exige deux postes) |
| `win11-qarib` | Machine exposée de l'éditeur (Qarib) | `192.168.56.15` | PostgreSQL 18, base `qarib_patient`, vitrine, service patient (installé **fermé**), proxy Caddy |
| PC hôte | PC des sources ; joue le patient | `192.168.56.1` | Fabrique la livraison ; pilote les machines ; navigateur du « patient » qui ouvre la vitrine de `win11-qarib` (rien de Qarib n'y est installé) |

- Le 2e serveur ne porte **aucune session Windows d'employé** (parcours C, étape 7) : `win11-2` ne sert pas de poste.
- Le PC hôte **n'est pas** un poste de l'essai : ses variables `TRACODEX_API` / `TRACODEX_POSTE` et ses certificats de confiance servent au
  développement et ne sont pas touchés.
- Qarib est sur sa propre machine, **séparée du central** (parcours E, étapes 2.1 bis, 2.1 ter et 12.4) ; il n'est **jamais ouvert au public** (R1, R4, R7).
- La machine `essai-poste-charge-w11`, antérieure à cet essai, n'est pas utilisée.

Chaque machine : Windows 11 Professionnel (fr-FR), UEFI avec démarrage sécurisé, TPM 2.0, 4 Go de mémoire, carte 1 en NAT (Internet),
carte 2 en « Réseau privé hôte » (`VirtualBox Host-Only Ethernet Adapter`). `win11` et `win11-2` gardent leur disque et leurs réglages
d'origine (3 et 2 processeurs) ; les trois autres sont créées avec 2 processeurs et un disque de 60 Go.

## 2. Secrets de l'essai

Tous les secrets sont **générés aléatoirement sur le PC hôte**, rangés dans le dossier d'essai `C:\MesAtlassian\essai-vm\secrets` (hors dépôt), jamais
affichés, jamais écrits dans ce manuel ni dans un script :

| Secret | Longueur | Sert à |
|---|---|---|
| Mot de passe du compte Windows `tracodex` (toutes les machines) | 17 | Session et commandes à distance |
| Superutilisateur PostgreSQL `postgres` (même valeur sur les deux serveurs) | 20 | Installation, procédures de la base |
| Compte `pharma_app` | 20 | Chaîne de connexion de l'API |
| `Jwt:Cle` | 72 | Clé des jetons, identique sur les deux serveurs |
| `InterServeurs:Cle` | 72 | Clé entre serveurs, différente de `Jwt:Cle` |
| Phrase de passe du PFX de l'autorité | 20 | Sauvegarde de l'autorité de la pharmacie |

Ils sont copiés dans `C:\essai\secrets` de la machine qui en a besoin, et lus par les scripts d'installation qui les passent aux outils
**par l'entrée standard** (jamais en argument) : les outils de `Pharma.Outils` lisent une ligne sur l'entrée standard quand elle est
redirigée (`Reel.cs`, `DemanderSecret`), et PostgreSQL lit le fichier `pgpass.conf` du compte.

Génération : `.\scripts\dev\vm\generer_secrets.ps1` (ne remplace jamais un secret existant : les machines installées s'en servent).

## 3. VirtualBox : réseau privé hôte et adresses fixes **[FAIT]**

Constaté : réseau « privé hôte » du PC = `192.168.56.1/24`, serveur DHCP de VirtualBox en `192.168.56.100`, plage `.101` à `.254`.

1. **Carte 2** (machine **éteinte** : VirtualBox refuse d'ajouter une carte à une machine allumée ou « sauvegardée ») :
   ```powershell
   VBoxManage modifyvm <vm> --nic2 hostonly --hostonlyadapter2 "VirtualBox Host-Only Ethernet Adapter"
   ```
2. **Adresses fixes sans toucher à Windows** : réservation dans le serveur DHCP de VirtualBox, liée à la carte 2 de chaque machine
   (`--nic=2` désigne la carte 2). Windows reçoit l'adresse au renouvellement du bail.
   ```powershell
   $reseau = "HostInterfaceNetworking-VirtualBox Host-Only Ethernet Adapter"
   VBoxManage dhcpserver modify --network=$reseau --vm=win11 --nic=2 --fixed-address=192.168.56.10
   VBoxManage dhcpserver modify --network=$reseau --vm=win11-2 --nic=2 --fixed-address=192.168.56.11
   # idem win11-central .12, win11-poste1 .13, win11-poste2 .14
   VBoxManage dhcpserver restart --network=$reseau
   ```
   Pour forcer le renouvellement sur une machine allumée : `VBoxManage controlvm <vm> setlinkstate2 off`, puis `on`.
3. **Contrôle depuis le PC hôte** : `arp -a | findstr 192.168.56.` montre chaque adresse avec l'adresse matérielle de la carte 2 de la bonne
   machine. Le `ping` ne répond pas tant que Windows bloque l'ICMP (comportement par défaut) : ce n'est pas un défaut.

## 4. Windows : installation automatique **[FAIT pour `win11-2` ; EN COURS pour les autres]**

Constaté au départ : `win11` et `win11-2` étaient restées à l'assistant de première mise en route de Windows (question du pays, du nom de
l'appareil) : aucun compte, rien d'installé. Le pilotage au clavier depuis l'hôte (`keyboardputscancode`) n'y suffit pas : l'assistant garde
le focus et VirtualBox n'envoie pas de souris. Windows a donc été **réinstallé** (disques effacés, décision du titulaire du 2026-12-17 : machines
d'essai, rien à garder) avec l'**installation sans assistance** de VirtualBox.

1. **Créer une machine neuve** (`win11-central`, `win11-poste1`, `win11-poste2`) :
   ```powershell
   VBoxManage createvm --name <vm> --ostype Windows11_64 --register
   VBoxManage modifyvm <vm> --memory 4096 --cpus 2 --firmware efi --tpm-type 2.0 --graphicscontroller vboxsvga --vram 128 `
     --nic1 nat --nic2 hostonly --hostonlyadapter2 "VirtualBox Host-Only Ethernet Adapter" --boot1 dvd --boot2 disk --boot3 none --boot4 none
   VBoxManage createmedium disk --filename "<dossier de la vm>\<vm>.vdi" --size 61440 --format VDI
   VBoxManage storagectl <vm> --name SATA --add sata --controller IntelAhci
   VBoxManage storageattach <vm> --storagectl SATA --port 0 --device 0 --type hdd --medium "<dossier de la vm>\<vm>.vdi"
   VBoxManage storageattach <vm> --storagectl SATA --port 1 --device 0 --type dvddrive --medium emptydrive
   VBoxManage modifynvram <vm> inituefivarstore
   VBoxManage modifynvram <vm> enrollmssignatures
   VBoxManage modifynvram <vm> enrollorclpk
   VBoxManage modifynvram <vm> secureboot --enable
   ```
2. **Préparer l'installation sans assistance** (image n° 6 = Windows 11 Professionnel ; `unattended detect --iso=<iso>` liste les images) :
   ```powershell
   VBoxManage unattended install <vm> --iso=<Windows11_Client_x64_fr-fr.iso> --image-index=6 --user=tracodex --full-user-name=Tracodex `
     --password-file=<fichier du mot de passe> --install-additions --locale=fr_FR --country=FR --language=fr-FR `
     --time-zone="Romance Standard Time" --hostname=<vm>.tracodex.test
   ```
   Le compte `tracodex` est administrateur local. Les **Additions invité** sont installées en fin d'installation : elles permettent de lancer
   des commandes et de copier des fichiers depuis l'hôte (§ 5).
3. **Compléter le script de fin d'installation** `Unattended-<uuid>-VBOXPOST.CMD` (dossier de la machine), lancé une fois, en
   administrateur, à la première ouverture de session. Trois lignes ajoutées après `@echo off` :
   ```bat
   reg.exe add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System" /v EnableLUA /t REG_DWORD /d 0 /f
   tzutil /s "W. Central Africa Standard Time"
   powercfg /change standby-timeout-ac 0
   ```
   - **Contrôle de compte d'utilisateur désactivé** : les commandes lancées depuis l'hôte (`guestcontrol`) recevraient sinon un jeton
     **non élevé**, et toute la procédure demande un administrateur. **Machines d'essai seulement** : ne jamais le faire sur un vrai PC.
   - Fuseau horaire de l'Algérie (parcours A, étape 2.3) et pas de mise en veille (étape 1.1).
   - Si la machine a **déjà démarré** sur l'image auxiliaire, le fichier doit garder **exactement sa taille** (retirer autant d'octets de
     lignes `rem`) : VirtualBox a pu relever sa taille au démarrage.
4. **Démarrer sur le DVD** : `VBoxManage startvm <vm> --type gui`, puis envoyer « Entrée » pendant une quinzaine de secondes
   (`VBoxManage controlvm <vm> keyboardputscancode 1c 9c`, toutes les 0,7 s) pour répondre à « Press any key to boot from CD or DVD ».
   Ne pas continuer au-delà : une touche « Entrée » de trop active le lien « Support » de l'assistant (message à refermer, sans conséquence).

**Pièges rencontrés et parades** :

| Constat | Cause | Parade |
|---|---|---|
| L'installation redémarre sur l'**ancien** Windows du disque | `unattended install` remet le disque en premier, et l'entrée de démarrage de l'ancien Windows reste dans la mémoire UEFI | `--boot1 dvd --boot2 disk`, puis `modifynvram inituefivarstore` + `enrollmssignatures` + `enrollorclpk` + `secureboot --enable`, puis démarrage avec « Entrée » |
| Écran noir après un redémarrage de l'installation, la machine ne repart pas | Le micrologiciel UEFI de VirtualBox se fige au **redémarrage à chaud** (journal `VBox.log` arrêté sur `PciHostBridgeDxe.efi`) | **Relance à froid** : `controlvm <vm> poweroff` puis `startvm`. L'installation reprend où elle en était. Une surveillance depuis l'hôte le fait seule (dernière ligne du journal = `PciHostBridgeDxe` depuis plus de 90 s) |
| Assistant bloqué sur « Recherche de disques » | Non élucidé | Relance à froid, réinitialisation de la mémoire UEFI et nouveau démarrage sur le DVD |
| Capture d'écran noire ou en erreur (`E_FAIL`) alors que Windows tourne | Écran du système invité éteint (`bpp=0` dans le journal) | Une touche (`keyboardputscancode 2a aa`) le rallume |
| « Le service d'exécution de l'invité n'est pas prêt » alors que les Additions tournent | Le service système des Additions ne démarre qu'après un redémarrage qui suit leur installation | Arrêter Windows puis rallumer la machine ; vérifier `GuestAdditionsFacility_VirtualBox System Service=50` dans `showvminfo --machinereadable` |
| `controlvm <vm> acpipowerbutton` sans effet | Windows ignore le bouton d'alimentation dans cet état | Au clavier : Windows+D, Alt+F4, « Entrée » (fenêtre « Arrêt de Windows », choix « Arrêter ») |
| Une machine fermée avec « Sauvegarder l'état » refuse toute modification (`The machine is not mutable (state is Saved)`) | État sauvegardé = pause, Windows toujours ouvert | La rallumer, puis Démarrer › Arrêter dans Windows |
| Écran noir, Additions absentes, `VBox.log` immobile depuis longtemps (constaté sur `win11-central` et `win11-poste1`, 2026-12-18) | Non élucidé (gel pendant l'installation) | Relance à froid ; `surveiller_vm.ps1` le fait seul après 45 min d'immobilité |
| `win11` en `169.254.x.x` malgré la réservation DHCP du réseau privé hôte | Non élucidé (renouvellement sans effet) | Adresse **fixe** posée par les scripts invités d'après le nom de la machine (`.10` à `.15`) |
| Script invité arrêté, code 33, sans message | `$ErrorActionPreference = "Stop"` et un outil natif qui écrit sur la sortie d'erreur (PowerShell 5.1 : `NativeCommandError`) | Scripts invités en `Continue` ; le lanceur rattrape désormais l'erreur bloquante et l'écrit dans le journal (`ARRÊT : …`) |
| Le clavier virtuel (`keyboardputstring`) n'atteint pas le champ « Code du poste » du programme du poste | Le contrôle WebView2 n'a pas le focus clavier | Cliquer dans le champ à la souris dans la fenêtre de la machine, puis taper le code |

Contrôle de fin : `GuestAdditionsRunLevel=3` et le service système des Additions actif ; puis la commande du § 5 renvoie
`<vm>\tracodex`, le niveau obligatoire **élevé** (`S-1-16-12288`), `W. Central Africa Standard Time`, `EnableLUA = 0` et l'adresse fixe.
Constaté pour `win11-2` le 2026-12-18 à 01:10.

## 5. Piloter les machines depuis le PC hôte **[FAIT]**

Tout passe par `VBoxManage guestcontrol`, avec le compte `tracodex` et son mot de passe **dans un fichier** (`--passwordfile`) :

```powershell
$g = "--username", "tracodex", "--passwordfile", "<fichier du mot de passe>"
VBoxManage guestcontrol <vm> mkdir @g --parents "C:\essai\secrets"
VBoxManage guestcontrol <vm> copyto @g "<fichier ou dossier>" "C:\essai\<destination>"        # --recursive pour un dossier
VBoxManage guestcontrol <vm> copyfrom @g "C:\essai\<fichier>" "<destination sur l'hôte>"
VBoxManage guestcontrol <vm> run @g --timeout 60000 --exe "C:\Windows\System32\hostname.exe" --wait-stdout
```

- **Lancer un script PowerShell** : `.\scripts\dev\vm\lancer_dans_vm.ps1 -Vm <vm> -Script <script> [-Fichiers …] [-Secrets …]
  [-RemplacerLivraison]` fait tout. Il copie le script (`C:\essai\<nom>.ps1`) **et** un lanceur
  `try { & 'C:\essai\<nom>.ps1' *>&1 | Out-File … } catch { "ARRÊT : …" >> journal ; exit 1 }`, exécute le lanceur avec
  `run --exe powershell.exe -- powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File C:\essai\lanceur-<nom>.ps1`, puis
  rapatrier le journal avec `copyfrom`.
- **À éviter** (constaté) : `cmd /c "a & b | c"` ne rend jamais la main ; `powershell -Command "<texte>"` perd les virgules du texte.
- Les scripts sont enregistrés en **UTF-8 avec BOM** : Windows PowerShell 5.1 lit sinon les accents de travers.

## 6. Livraison d'essai (PC hôte) **[FAIT]**

> **Défaut trouvé et corrigé le 2026-12-18** : la livraison écartait **tout** script SQL dont le nom contient `b_`, donc aussi
> `215_qarib_*` à `218_qarib_*` et `221_qarib_*` ; `creer_base_officine.ps1` refusait alors la base (suite des numéros incomplète).
> Filtre corrigé en `???b_*.sql` (seuls les scripts administrateur numérotés, comme `101b_*`) dans `src\Pharma.Api\Pharma.Api.csproj` et
> `scripts\creer_paquet_essai.ps1`, avec un test (`InitCompletMepTests`). Livraisons refaites : `C:\livraison-vm-2` (filtre),
> `C:\livraison-vm-3` (plus droits des fichiers protégés), `C:\livraison-vm-4` (plus lecture de la clé HTTPS, § 8).

```powershell
.\scripts\mep\creer_livraison.ps1 -Sortie "C:\livraison-vm" -SansObfuscation -SansManifeste
```

- `-SansObfuscation` et `-SansManifeste` : **livraison d'essai**, jamais livrée en officine.
- Constaté le 2026-12-17 : `C:\livraison-vm\Api\Tracodex.Api.exe`, `Poste\`, `scripts\` (23 scripts, sans commentaires), 260 scripts SQL,
  dernier script `263_service_ponctuel.sql`, version 2026.11.0 ; dossier technique dans `C:\livraison-vm-dossier-technique\`.
- Copie dans une machine : `copyto --recursive "C:\livraison-vm" "C:\essai\livraison"` (1 149 fichiers), avec l'installeur PostgreSQL
  (`postgresql-18.6-5-windows-x64.exe`, renommé `C:\essai\postgresql-18-windows-x64.exe`).

## 7. `win11-2`, 2e serveur, première partie **[FAIT]**

Script exécuté dans la machine (§ 5), le 2026-12-18 de 01:12 à 01:18 :

1. Carte « privé hôte » en profil réseau **Privé** (les règles de pare-feu de l'API ne s'ouvrent qu'au profil Privé) :
   `Set-NetConnectionProfile -InterfaceIndex <carte 192.168.56.x> -NetworkCategory Private`.
2. **PostgreSQL 18 sans base** (parcours A, étape 2.1 ; parcours C, étape 1), installation silencieuse, sans pgAdmin ni Stack Builder :
   ```powershell
   Start-Process C:\essai\postgresql-18-windows-x64.exe -Wait -ArgumentList "--mode","unattended","--unattendedmodeui","none",
     "--superpassword",<mot de passe postgres>,"--serverport","5432","--servicename","postgresql-x64-18",
     "--enable-components","server,commandlinetools","--disable-components","pgAdmin,stackbuilder"
   ```
   Constaté : code 0, `psql (PostgreSQL) 18.6`, service `postgresql-x64-18` `Running`, `Automatic`.
3. API et scripts de la livraison copiés dans `C:\Program Files\Tracodex\Api` et `C:\Program Files\Tracodex\scripts` (parcours C, étape 2 ;
   dossier retenu d'après parcours G, étape G4.1). Constaté : `Tracodex.Api.exe` présent, 9 scripts dans `scripts\second-serveur`.
4. `Chifa__DossierExport` = `C:\CHIFA_OFFICINE\CNAS_SIGNED` (dossier vide, essai).

## 8. `win11`, serveur principal **[FAIT]**

Scripts `scripts\dev\vm\invite\serveur-principal.ps1` puis `serveur-principal-suite.ps1`, le 2026-12-18 entre 01:30 et 02:40, dans l'ordre
du parcours A ; chaque secret passe par l'entrée standard :

1. Adresse fixe `192.168.56.10`, réseau Privé, fuseau, pas de veille.
2. **2.1** PostgreSQL 18.6. Constaté : le serveur écoute sur `*` après l'installation silencieuse (l'API le signale) ; le parcours C
   (`ouvrir-port-base.ps1`) règle l'écoute, à reprendre avec le 2e serveur.
3. **3.1** base `tracodex` : 265 tables, compte `titulaire` / mot de passe provisoire.
4. **4.4** secrets, **4.6** autorité (empreinte SHA-256 `AC:59:53:94:…:7F:89`) et certificat du serveur (valable jusqu'au 22/03/2029),
   pare-feu 5443 au profil Privé.
5. **4.7** service « Tracodex API », puis `passer-api-compte-service.ps1` : service sous `NT SERVICE\Tracodex API`.
   **Deux défauts trouvés et corrigés dans `PasserApiCompteService`** (commande `passer-api-compte-service`) :
   - `secrets-serveur.dat`, `cle-integrite.dat` et `Offre\date-plancher.json` ont des droits **protégés** : `icacls … (OI)(CI)M /T` sur le
     dossier les saute sans erreur, et l'API s'arrêtait (« Jwt:Cle absente »). L'outil pose maintenant un droit **explicite** sur chacun
     (lecture, ou modification pour `date-plancher.json`) et contrôle qu'il est présent, avant de changer le compte du service ;
   - la clé privée du certificat HTTPS (`CN=PharmaOfficine Mobile`, magasin de l'ordinateur) n'était lisible que par Système et les
     administrateurs : poignée de main TLS refusée sur 5443. L'outil donne maintenant la lecture de ce fichier de clé au compte du service.
   **Reste ouvert** : « Droit propre de la clé de l'offre non posé : le fournisseur de la clé ne l'a pas retenu » avec le TPM virtuel de
   VirtualBox (fournisseur « Microsoft Platform Crypto Provider ») ; le service tourne quand même. À vérifier sur un vrai TPM.
6. **4.7 bis** clé du serveur : empreinte de l'offre `AE6F-BE3C-5B7B-B29B-A3C3-A75A-3524-352C`.
7. **4.8** `/api/healthcheck` = ok, rôle principal.
8. **8.1 et 8.2** (`invite\titulaire-officine.ps1`, par `http://localhost:5080`) : première connexion du titulaire, mot de passe d'essai
   (secret `titulaire_officine`), offre « base », sans pack, **essai de 30 jours** jusqu'au 16/01/2027 ; postes « Caisse 1 » et « Caisse 2 »
   créés (mode « exige », 2 postes au plus), codes d'enrôlement valables 15 min.

## 8 bis. `win11-poste2`, Caisse 2 **[FAIT, enrôlement à faire à la main]**

Script `invite\poste.ps1` (parcours A, étapes 5.1 à 5.7) : adresse fixe `.14`, WebView2 152, autorité installée dans les racines de
l'ordinateur **après** contrôle de son empreinte, programme dans `C:\Program Files\Tracodex\Poste`, raccourci du bureau,
`TRACODEX_API = https://192.168.56.10:5443/`, `TRACODEX_POSTE = Caisse 2`.
Constaté depuis le poste : 5443 du principal joignable, 5080 et 5432 fermés, `/api/healthcheck` en HTTPS = 200 **sans contournement du
certificat**. Le programme s'ouvre sur « Autoriser ce poste » ; le code se tape à la main (piège du § 4), un nouveau code se demande par
Administration › Postes autorisés ou en relançant `titulaire-officine.ps1`.

## 8 ter. `win11-qarib`, machine exposée de l'éditeur **[FAIT, fermée]**

Scripts `invite\qarib.ps1` puis `qarib-suite.ps1` (parcours E, 2.1 bis, 2.1 ter et 12.4) :
- base `qarib_patient` (propriétaire `qarib_proprietaire`), connexion du rôle `qarib_patient_app` ;
- vitrine (service « Tracodex Qarib ») et service patient (« Tracodex Qarib Patient », compte `NT SERVICE\…`), installés **fermés** ;
  clé de registre du service patient réservée aux administrateurs et au système avant d'y poser ses secrets ;
  `verifier_service_patient.ps1` : « Rien à signaler », code 0 ;
- proxy Caddy 2.11.9 (SHA-512 contrôlé) en service « TracodexQaribProxy », écoute 80 et 443.
  **Deux défauts corrigés dans `deploy\qarib\installer_proxy_qarib.ps1`** : noms de comptes anglais dans `icacls` (« Administrators »
  n'existe pas sur un Windows français : remplacés par les SID, avec un test `ComptesWindowsParSidTests`) et `caddy validate`, qui écrit
  ses messages sur la sortie d'erreur, arrêtait l'installation sous PowerShell 5.1.
Constaté depuis l'hôte : `http://192.168.56.15/` → 308 vers HTTPS ; `https://192.168.56.15/api/v1/etat` = 200 `{"etat":"fermee"}` ;
`/` = 503 (vitrine fermée, attendu).

## 8 quater. `win11-central`, serveur central, et liaison de l'officine **[FAIT ; envoi des données bloqué par l'offre (pack G)]**

Script `invite\central.ps1` (parcours E, étapes 1.2 à 4.2 et 12.2 à 12.3), le 2026-12-18 entre 03:28 et 03:38 :
- base `tracodex_central` par `00_creer_base_centrale.ps1` (init du central) ; API centrale (« Tracodex Central », 5090) et portail
  (« Tracodex Central Ecrans », 5094) en services Windows ; pare-feu limité à `192.168.56.0/24` ; autorité du central
  `0C8257EE…26BBF` (SHA-256 du fichier `autorite.crt`).
- **Écarts constatés** :
  - **E-05 (`-AvecTests`) impossible sous Windows** : 28 fichiers de `database\migration\cloud\tests` écrivent `\g /dev/null`
    (171 lignes ; chemin inconnu de `psql.exe` sous Windows). Relancés avec `\g NUL` : ces 28 fichiers passent, sauf 022. Restent
    **14 tests en retard sur des scripts plus récents** (aucun défaut du schéma trouvé) :
    005, 007, 009, 010 (`cloud_descendants` publie aussi `reglage_editeur` depuis le script 135 : `version_max` = 2) ; 022 (conservation
    portée à 10 ans par le 135) ; 091 (la fonction de déclencheur `cloud_patient_reservation_ligne_sans_prix` du 137 n'a pas à être
    `SECURITY DEFINER`) ; 092, 093, 095, 096 (les tests envoient un membre « prix », refusé par le 137 : statut « format ») ; 088, 100,
    110, 121 (causes non examinées). Le central de l'essai est créé sans `-AvecTests` (E-04). **Non corrigé** : valeurs attendues à
    revoir avec le titulaire (ne pas affaiblir les assertions).
  - `installer_central_services.ps1` : `Get-Acl -LiteralPath` sur la clé de registre du service échoue sous Windows PowerShell 5.1
    (« n'existe pas ») : **corrigé** (API .NET du registre, test `ComptesWindowsParSidTests`).
  - L'installeur exige l'autorité et le certificat du serveur **avant** l'installation de l'API : le script d'essai les crée d'abord
    avec l'exécutable publié (`Cloud\Pharma.Cloud.Api.exe --initialiser-autorite`, puis `--certificat-serveur`).
- Officine d'essai créée sur le central (`invite\central-officine.ps1`, étape 8.1) ; code d'activation rapatrié dans les secrets de
  l'essai, jamais affiché.
- **Activation de l'officine (8.4) refusée** : « Activation refusée » (422). **Cause** : Kestrel n'envoie pas la racine auto-signée avec
  le certificat du central (`ServerCertificateChain = [racine]` sans effet ; constaté avec `openssl s_client` et une sonde .NET : un seul
  certificat reçu, `ExtraStore` vide), et l'officine cherchait l'autorité du code dans cette chaîne : aucune officine ne pouvait
  s'activer sans avoir l'autorité du central dans les racines Windows. **Corrigé** : route publique `GET /api/v1/autorite` du central ;
  l'officine lit l'autorité sur une connexion qui ne transporte rien de secret, la reconnaît par l'épinglage du code (128 bits) et
  vérifie qu'elle signe le certificat vu (au bon nom), puis envoie le code sur une connexion épinglée
  (`EpinglageServeur.AutoriteDuCode`, `ClientServeurCentralHttp.ActiverAsync`, tests `ActivationEpinglageTlsTests` sur un vrai
  serveur HTTPS). **Éprouvé** le 2026-12-18 à 04:25 : API centrale mise à jour (`invite\central-maj.ps1`), API de l'officine mise à
  jour avec `C:\livraison-vm-4` (`invite\officine-maj.ps1`), activation acceptée (certificat de synchronisation jusqu'au 18/12/2029),
  « Officine … activée (serveur principal) » dans le journal du central.
- **Rien n'est encore envoyé** (chargement complet « demandé », aucun lot, aucune erreur) : la tâche d'envoi exige le **pack G**
  (« Multi-officines et accès à distance », `EnvoiSynchronisation.PackSynchronisationAsync`) et l'officine d'essai est en offre « base ».
  Suite : code d'offre signé par l'éditeur. Remarque : l'écran État ne dit pas que le pack manque (bandeau « Aucun » sans pack G).
- Mise à jour de l'API de l'officine : le renommage de `Api` est refusé quelques secondes après l'arrêt du service (processus encore
  présent) : attendre la fin du processus. Le nouveau dossier `Api` n'a plus le droit explicite de lecture du compte du service
  (celui de l'ancien dossier) : le service démarre quand même (droits hérités de `Program Files`), à confirmer avec la procédure.
- Premier démarrage de l'API centrale après une mise à jour : délai de 30 s du gestionnaire de services dépassé (7009), puis démarrage
  en 4 s à la tentative suivante (analyse des 361 nouveaux fichiers au premier lancement, probablement).

## 8 quinquies. Reprise de données : anciennes bases de tous types sur `win11` **[EN COURS]**

Le 2026-12-18. Bases **fictives** (données inventées, même contenu partout : 58 produits, 87 lots, 5 164 unités, 45 clients, 8 grossistes,
60 factures Chifa ; totaux attendus dans `C:\MesAtlassian\essai-vm\reprise\attendus.md`), fabriquées par
`scripts\dev\vm\reprise\generer_bases_reprise.py` et `construire_access.ps1`, installées par `invite\reprise-bases.ps1` :

| Type | Où | Organisation |
|---|---|---|
| PostgreSQL | base `tiers_essai`, compte `ancien_tiers` (secret `ancien_postgres`), sans source ODBC | Table de tiers commune : clients et grossistes dans `tiers`, codes-barres à part |
| SQL Server 2025 Express | instance `SQLEXPRESS`, base `GestPharma`, compte `gestpharma` (`ancien_sqlserver`), source ODBC `GestPharma` | `T_ARTICLE`, `T_LOT`… |
| MariaDB 11.8 | base `officine_db`, compte `officine` (`ancien_mariadb`), source ODBC `OfficineMySQL` | Noms anglais |
| Firebird 5 | `C:\AncienLogiciel\MedicFB\MEDIC.FDB`, `SYSDBA` (`ancien_firebird`) | Noms abrégés |
| Access .accdb / .mdb | `C:\AncienLogiciel\GestOfficine\Data`, `C:\AncienLogiciel\Pharma2000` | Espaces et accents / Access 2000 |
| dBase, CSV, Excel | `C:\AncienLogiciel\PharmaDBF`, `Exports\CSV`, `Exports\Excel` | ANSI, « ; », virgule décimale |
| SQLite | `C:\AncienLogiciel\PharmaSoft\pharmasoft.db` | **7 anomalies voulues** (contrôles bloquants) |
| SQLite, noms abrégés | `C:\AncienLogiciel\GestAbrege\abrege.db` | `prd`, `stk`, `fou`, `cli` ; `prd_des`, `fou_rsoc`, `cli_pnm`… |
| SQLite, noms illisibles | `C:\AncienLogiciel\GestIllisible\illisible.db` | `T1` à `T4`, colonnes `C0`, `C1`… : contenu et liens seuls |
| Faux HFSQL | `C:\AncienLogiciel\GestWin\Donnees` | Reconnaissance seule |

Plus une source ODBC 32 bits seule (`AncienPharma32`). Pilotes 64 bits installés : Access 2016, psqlODBC 17, SQLite3 ODBC (HTTP, non signé,
accepté pour la machine d'essai), MySQL Connector/ODBC 9.5 (refusé en téléchargement depuis la machine, 403 : copié depuis l'hôte), ODBC
Driver 17 et 18 for SQL Server, Firebird ODBC.

Défauts du script d'essai corrigés en route : SQL Server en français lit `aaaa-mm-jj` comme `aaaa-jj-mm` (`SET DATEFORMAT ymd`) ; `isql` de
Firebird ne lit pas un fichier de commandes avec en-tête UTF-8 (BOM), sans message d'erreur.

**Détection (nouveau, 2026-12-18)** constatée avec le code de la livraison `C:\livraison-vm-5` (sonde lancée en administrateur) : 16 sources ;
les 4 serveurs reconnus d'après les services (port, état, pilote) ; « Lister les bases » : `officine_db`, `GestPharma`, `tiers_essai`
(`tracodex` jamais proposée) ; lecture de `tracodex` refusée. Défauts trouvés et corrigés : pilote ODBC 18 de SQL Server (chiffrement
obligatoire, certificat auto-signé de SQL Express : `TrustServerCertificate=yes` pour un serveur local seulement) ; PostgreSQL sans base (le
pilote prend le nom de l'utilisateur) ; pilote MySQL ANSI choisi avant l'Unicode.

**Correspondance proposée** (à confirmer par une personne, comme prévu). Premier passage : fausse ou absente pour MariaDB (noms anglais),
`.accdb` (« N° », « Lots en stock », « Prix d'achat »), l'organisation à table de tiers commune (`produits` non trouvée, lot rattaché à `code_entree`, vues des
tiers non lues : `GetSchema("Tables")` d'ODBC ne rend pas les vues) et `T_LOT` (produit pris sur `LOT_FRS_CODE`). Corrigé le même jour
(`DetectionReprise.cs`, vues lues par `SourceOdbc.cs`) : **les 11 sources donnent la bonne table et les bonnes colonnes** pour les produits,
lots, grossistes et clients. Reste pour l'organisation à table de tiers commune : codes-barres dans une table à part (`produits_codes_barre`), non repris par la correspondance.

Puis abréviations, contenu et liens entre tables (même jour) : base abrégée entièrement reconnue (scores 0,61 à 0,91) ; base illisible
reconnue par le contenu et les liens (produits `T1`, lots `T2` reliés aux produits et aux grossistes, grossistes `T3`, patients `T4` ; scores
0,39 à 0,59, n° de lot laissé à choisir). Les 13 sources gardent leur bonne correspondance. Défaut des données d'essai, pas du produit :
`num_piece_id` (pièce d'identité) y porte le n° d'assuré, il est donc proposé comme tel.

Comparaison avec la nomenclature nationale (même jour) : vérifiée par les tests (dont `ReferentielRepriseSqlTests` sur une copie de base),
**pas encore dans `win11`** : nomenclature et catalogue y sont vides (0 ligne, constaté). L'import par l'API depuis la machine elle-même est
refusé (403) : un PC qui n'est pas un poste autorisé n'a que la liste fermée des routes d'administration (`AccesAdministrationSeule`), voulu.
À faire depuis un poste enrôlé : Administration › Nomenclature, fichier `database\data\NOMENCLATURE NATIONALE - VERSION JUIN 2026.xlsx`.

Suite : super admin (e-mail réglé d'abord), `invite\reprise-purge.ps1 -Sauver`, une reprise complète par type, puis
`reprise-purge.ps1 -Restaurer` entre deux.

## 9. Suite **[À FAIRE]**

- **2e serveur** (parcours C, étapes 3 à 15) : `preparer-principal.ps1` sur `win11` (`-AdresseSecond 192.168.56.11
  -AdressePrincipal 192.168.56.10`, d'abord `-Essai`), `ouvrir-port-base.ps1`, `SecondServeur__AutreServeur`, export de la clé de scellement
  par le titulaire, certificat du 2e serveur signé par la même autorité, `initialiser-second-serveur.ps1` sur `win11-2`, API en veille,
  copie de la GED, réplication synchrone.
- **Poste** `win11-poste1` (Caisse 1) : même script que le § 8 bis, quand Windows sera installé.
- **Central** `win11-central` (parcours E, étape 12, jamais essayée en réel) : script prêt, `invite\central.ps1` (base centrale, API
  centrale sur 5090, portail sur 5094, pare-feu limité à `192.168.56.0/24`) ; puis liaison officine → central.
- **Code d'offre** (tous les packs A à H) : à signer par l'éditeur avec sa clé (`Pharma.Editeur signer`), pour l'empreinte du § 8 et
  celle de `win11-2`. Sans lui, le 2e serveur bloque à l'export de la clé de scellement (pack F).
- **Envoi d'ordonnances depuis Qarib** : ouverture du service patient, relais entre le central et Qarib (certificats et clés), interrupteur
  de l'éditeur par le portail (envoi d'un code par e-mail : SMTP nécessaire), accord du titulaire. Le PC hôte joue le patient : il doit
  faire confiance à la racine de Caddy (magasin de l'utilisateur, avec confirmation, retirée en fin d'essai).
- **Essai de bascule** (parcours C, étape 16) : vente en cours sur un poste, panne franche de `win11` (VirtualBox › Machine › Éteindre),
  promotion de `win11-2` attendue en 1 min 30 à 2 min, bascule seule des deux postes, aucune vente perdue. Résultat à consigner dans
  [second-serveur-local.md](second-serveur-local.md) et le RAF.
- Instantanés VirtualBox à prendre : « Windows propre », « principal installé », « deux serveurs installés ».

## Inconnus

- Dossier de destination officiel de `scripts\second-serveur` (« À CONFIRMER » dans la procédure) : `C:\Program Files\Tracodex\scripts`
  retenu pour l'essai.
- Cause du blocage de l'assistant sur « Recherche de disques » (§ 4).
