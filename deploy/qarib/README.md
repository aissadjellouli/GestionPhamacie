# Proxy inverse Caddy de Tracodex Qarib

Caddy (choix acté le 2026-12-05) termine le HTTPS devant la vitrine (`src/Pharma.Vitrine`) et le service patient (`src/Pharma.Patient`).
Contexte et règles : [docs/vitrine-exploitation.md](../../docs/vitrine-exploitation.md) § 13. Le système de la machine exposée (Linux ou
Windows Server) n'est **pas encore connu** : les deux installations sont décrites. Aucun secret dans ces fichiers.

| Fichier | Rôle |
|---|---|
| `Caddyfile` | `/api/patient/*` vers le service patient, `/ingestion/*` refusé (404), tout le reste vers la vitrine |
| `installer_proxy_qarib.ps1` | Windows : dossiers, droits, variables du service, service Windows, pare-feu (`-WhatIf` pour voir le plan) |

## 1. Ce que fait le Caddyfile
- **HTTPS automatique** pour `{$QARIB_DOMAINE}` (défaut `qarib.dz`) et **redirection 80 vers 443** (réponse 308).
- **Adresse réelle** : Caddy remplace `X-Forwarded-For` par l'adresse de la connexion (une valeur envoyée par le client est écartée) et pose
  `X-Forwarded-Proto: https`. Le service patient (`ForwardLimit = 1`) lit cette adresse.
- **Corps** : 2 Mio au plus vers `/api/patient/*` (morceaux d'ordonnance chiffrés de 512 Kio, 1 Mio au plus par défaut :
  `Patient:Ordonnances:TailleMorceauMaxOctets`, **à relever ici si ce réglage dépasse 2 Mio**), 16 Kio vers la vitrine (GET/HEAD seulement) ; au-delà : 413.
- **En-têtes** : la CSP, HSTS, etc. posés par la vitrine (page web) et par le service patient (API JSON, CSP différente) ne sont **pas écrasés** ;
  Caddy ne pose des valeurs de repli (`?nom`) que si le service n'en a pas posé, et pour ses propres erreurs (502, 413). `Server` et `Via` retirés.
- **Aucun cache** de `/api/patient/*` (`Cache-Control: no-store` imposé ; Caddy ne met rien en cache par défaut) ; pas de compression de l'API patient.
- **Journal d'accès** (`{$QARIB_JOURNAL}`, JSON) : adresse tronquée (/24 IPv4, /56 IPv6), **sans chaîne de requête**, sans cookie, sans
  `Authorization`, `Origin`, `Referer` ni `X-Forwarded-For` ; rotation à 50 Mio, **30 jours** de conservation (la valeur annoncée au public par
  les mentions légales doit être la même : **À VÉRIFIER**, obligation légale de conservation des journaux de connexion).

Variables (toutes facultatives) : `QARIB_DOMAINE`, `QARIB_VITRINE` (`127.0.0.1:5096`), `QARIB_PATIENT` (`127.0.0.1:5098`), `QARIB_JOURNAL`,
`QARIB_PORT_HTTP` / `QARIB_PORT_HTTPS` (80 / 443 ; autres valeurs : essais seulement).

## 2. Règles à respecter (toutes installations)
- **Ports** : 80 et 443 (TCP ; UDP 443 si HTTP/3) ouverts sur internet, **rien d'autre**. Vitrine (5096) et service patient (5098) n'écoutent que
  sur `127.0.0.1` (réglages par défaut).
- **Jamais derrière ce proxy** : le port d'ingestion de la vitrine (5097) et le **relais du central** du service patient (5099). Ils restent sur
  le réseau privé, pare-feu limité à l'adresse du central, certificat client épinglé. Le Caddyfile n'y fait aucune référence.
- **Proxys de confiance** : sur la même machine, `Patient:ProxysDeConfiance` = `127.0.0.1` et `::1` (variables `Patient__ProxysDeConfiance__0`
  et `__1`), et de même `Vitrine:ProxysDeConfiance`. Vide : le service patient refuse de démarrer en production (audit A1).
- `Patient:OriginesAutorisees` : l'hôte de la requête est accepté seul ; ajouter `https://qarib.dz` seulement si l'hôte vu par le service diffère.
- Cookie de session `__Host-` : exige HTTPS de bout en bout côté navigateur (assuré par le proxy) et aucun `Domain`.
- Aucune route publique ne porte jeton, téléphone ou code dans l'URL (le journal ne garde pas la chaîne de requête, mais le chemin reste écrit).

## 3. Installation Linux (Debian ou Ubuntu : paquet officiel ; sinon binaire)
1. Paquet : dépôt officiel de Caddy pour Debian/Ubuntu (voir la documentation « Install » de Caddy). Il crée l'utilisateur `caddy`, l'unité
   `caddy.service` (démarre `caddy run --environ --config /etc/caddy/Caddyfile`) et le dossier de données `/var/lib/caddy`.
   Sans paquet : binaire officiel de la publication GitHub `caddyserver/caddy` (vérifier la somme SHA-512 du fichier `*_checksums.txt`), dans
   `/usr/local/bin/caddy`, utilisateur système `caddy`, et l'unité d'exemple fournie par le projet Caddy (`caddy.service`).
2. `sudo cp Caddyfile /etc/caddy/Caddyfile`, puis `sudo install -d -o caddy -g caddy /var/log/caddy`.
3. Variables : `sudo systemctl edit caddy` puis
   ```ini
   [Service]
   Environment=QARIB_DOMAINE=qarib.dz
   Environment=QARIB_JOURNAL=/var/log/caddy/qarib-acces.log
   ```
4. `caddy validate --config /etc/caddy/Caddyfile --adapter caddyfile` (avec les mêmes variables exportées), puis
   `sudo systemctl enable --now caddy` ; après une modification : `sudo systemctl reload caddy` (sans coupure).
5. Pare-feu (ex. ufw) : `ufw allow 80/tcp`, `ufw allow 443/tcp`, `ufw allow 443/udp` ; rien d'autre depuis internet.
6. Les certificats et les clés privées sont dans `/var/lib/caddy` (droits du compte `caddy` seulement) : à sauvegarder si l'on veut éviter une nouvelle émission.

## 4. Installation Windows Server
1. Télécharger **caddy.exe** (publication GitHub `caddyserver/caddy`, version stable, fichier `caddy_<version>_windows_amd64.zip`) ; vérifier sa
   somme **SHA-512** avec le fichier `caddy_<version>_checksums.txt` de la même publication :
   `Get-FileHash caddy_<version>_windows_amd64.zip -Algorithm SHA512`.
2. Console PowerShell **administrateur**, depuis ce dossier :
   ```powershell
   .\installer_proxy_qarib.ps1 -CaddyExe C:\Outils\caddy.exe -WhatIf     # voir le plan
   .\installer_proxy_qarib.ps1 -CaddyExe C:\Outils\caddy.exe -Domaine qarib.dz
   Start-Service TracodexQaribProxy
   ```
   Le script copie `caddy.exe` et le `Caddyfile` dans `C:\Qarib\proxy`, crée `donnees` (certificats, clés privées) et `journaux`, règle les droits du
   compte `LocalService`, valide le Caddyfile, crée le service `TracodexQaribProxy` (démarrage automatique différé, redémarrage en cas d'échec),
   ouvre les ports 80/443 au pare-feu. Désinstallation : `-Desinstaller` (dossiers et certificats conservés). Le script a été essayé en `-WhatIf`
   seulement ; la création réelle du service n'a **pas** été essayée sur ce poste (**À VÉRIFIER** sur le serveur : exécution de `caddy run` sous le gestionnaire de services).
3. Le service patient et la vitrine sont des services Windows séparés (`Tracodex Qarib Patient`, vitrine) : démarrer les deux **avant** le proxy.
4. Après une modification du Caddyfile : copier le fichier dans `C:\Qarib\proxy`, puis `Restart-Service TracodexQaribProxy`.

## 5. Contrôle après installation
```text
curl -I http://qarib.dz/                     # 308 vers https
curl -s https://qarib.dz/api/v1/etat         # {"etat":"fermee",...} tant que la vitrine est fermée
curl -s -i https://qarib.dz/api/patient/v1/x # 404 « introuvable » du service patient, Cache-Control: no-store, CSP default-src 'none'
curl -s -o /dev/null -w "%{http_code}" https://qarib.dz:5097/        # doit échouer : port privé fermé depuis internet
```
Puis vérifier dans le journal d'accès : adresse tronquée, aucun « ? » dans `uri`.

## 6. Renouvellement des certificats
Automatique : Caddy renouvelle seul bien avant l'échéance (environ 30 jours) tant que les ports 80 et 443 restent joignables depuis internet et
que le dossier de données est conservé. Surveiller le journal du service (`journalctl -u caddy` ou le journal de Caddy) et l'échéance du certificat
(`curl -vI https://qarib.dz 2>&1 | grep expire`). Ne jamais supprimer le dossier de données (limites d'émission des autorités).

## 7. À VÉRIFIER (non connu à ce jour)
- Autorité de certification pour un nom en **`.dz`** : Let's Encrypt délivre-t-il pour ce domaine, et le DNS (enregistrement A/AAAA vers la machine
  exposée) est-il géré par le titulaire ou par l'hébergeur ? Sinon : certificat fourni par l'hébergeur ou une autre autorité (Caddy accepte un
  certificat fourni : `tls <certificat.pem> <clé.pem>` à la place de l'émission automatique).
- Machine exposée : Linux ou Windows Server ; l'hébergeur fournit-il déjà un proxy ou un pare-feu applicatif ?
- Conservation légale des journaux de connexion (durée du journal d'accès, 30 jours réglés ici).
- Version de Caddy retenue (essai local de ce dossier : 2.11.9).
