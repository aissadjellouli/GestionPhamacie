# Configuration minimale du poste (caisse)

Page du 2026-12-02. Concerne chaque **poste** (Tracodex.exe). Pour le PC serveur : [mise-en-production.md](mise-en-production.md), « Matériel et Windows du PC serveur ».

| Élément | Minimum | Conseillé | Source ou mesure |
| --- | --- | --- | --- |
| Windows | 10 version 22H2 ou 11, à jour (le programme exige au moins Windows 10 version 2004, build 19041) | Windows 11 à jour | `Pharma.Desktop.csproj` (`net10.0-windows10.0.19041.0`). Windows 10 n'a plus de mises à jour de sécurité depuis octobre 2025 (voir mise-en-production.md) |
| Moteur d'affichage (Microsoft Edge WebView2 Runtime) | **135.0.3179.45** | la dernière version (mise à jour automatique) | Voir ci-dessous. Vérifié à chaque démarrage |
| Écran | **1366 × 768** | 1920 × 1080 | Taille de mesure de tous les écrans (0 px de défilement de la page) |
| Mémoire vive | **4 Go** (plancher de Windows 11) : **À VÉRIFIER** sur un vrai PC de 4 Go | **8 Go** | Mesure ci-dessous |
| Pilote graphique | à jour (site du fabricant ou Windows Update) | à jour | Parade : « Désactiver l’accélération graphique » |

**Windows 10 (2026-12-05)** : accepté au poste à partir de la version 2004 (build 19041), conseillé 22H2 à jour. Plus de mises à jour de sécurité depuis octobre 2025 (programme payant ESU de Microsoft À VÉRIFIER pour l'Algérie). **Avertissement fait le 2026-12-10** (« go avertissement windows 10 ») : bandeau non bloquant en haut du poste sous Windows 10 (build inférieur à 22000), dès la page de connexion, une fois par lancement jusqu'à « J'ai compris » (`Services/SystemeWindows.cs`). Windows 11 pour le PC serveur : **conseillé** dans le texte de l'avertissement, **pas exigé** par le logiciel (le serveur sous Windows 10 reste accepté, sans blocage : règle du chiffrement, chiffrement-data.md § 3 ter) ; l'exiger à l'installation reste une décision du titulaire. Hébergement et systèmes par partie : [mise-en-production.md](mise-en-production.md), « Systèmes d'exploitation par partie ».

## Moteur d'affichage (WebView2) : version minimale 135.0.3179.45

- Le poste embarque le SDK Microsoft.Web.WebView2 **1.0.3179.45** (tiré par Microsoft.AspNetCore.Components.WebView.Wpf 10.0.20, constaté dans les paquets restaurés).
- Notes de version Microsoft de ce SDK, « Release SDK 1.0.3179.45, for Runtime 135 (Apr. 7, 2025) » : pour une compatibilité complète des API, il demande le **WebView2 Runtime 135.0.3179.45 ou plus récent**
  (`learn.microsoft.com/microsoft-edge/webview2/release-notes/sdk/1-0-3179-45`).
- Le seuil absolu pour créer un WebView2 est plus bas (86.0.616.0, `learn.microsoft.com/microsoft-edge/webview2/concepts/versioning`) ; le poste retient le seuil de compatibilité complète du SDK livré **[À VÉRIFIER avec le titulaire : bloquer ou seulement avertir pour une version entre les deux]**.
- À chaque démarrage, avant d'afficher quoi que ce soit, le poste lit la version installée (`CoreWebView2Environment.GetAvailableBrowserVersionString`) et la compare (`CompareBrowserVersions`) :
  - **absent** : message « Le moteur d'affichage du poste (Microsoft Edge WebView2 Runtime) n'est pas installé… » avec le lien officiel, puis le poste se ferme ;
  - **trop ancien** : message « Mettez à jour Microsoft Edge WebView2 Runtime… » avec le lien, puis le poste démarre quand même ;
  - dans les deux cas une ligne est écrite au journal du poste (`erreurs.log`, « Moteur web (WebView2) : contrôle au démarrage… »).
- Téléchargement officiel : <https://developer.microsoft.com/microsoft-edge/webview2> (installeur « Evergreen », gratuit). Un changement de la version du paquet WebView impose de relire cette valeur (test d'architecture associé).
- Constaté sur le PC de développement (2026-12-02) : WebView2 Runtime 158.0.4370.45.

## Pilote graphique et « Désactiver l’accélération graphique »

Après l'arrêt du poste du 2026-12-02 à 00:31 (module du moteur web, puis erreur Direct3D 9 0x8876086C), la première chose à faire est de **mettre à jour le pilote de la carte vidéo**.
Si l'affichage se fige, se vide ou se ferme encore : Réglages › Imprimantes et étiquettes › **Affichage du poste** › cocher « Désactiver l'accélération graphique (ce poste) » › Enregistrer, puis **fermer et rouvrir Tracodex** (pris en compte au prochain démarrage).

- Réglage **propre à ce poste** (`poste.json`, champ `DesactiverAccelerationGraphique`), même droit que les autres réglages du poste (`admin.parametres`).
- Effet : le moteur web démarre avec `--disable-gpu` (documenté par Microsoft : « désactive l'accélération matérielle du GPU »). L'affichage est calculé par le processeur : un peu moins fluide, plus stable.
- Microsoft indique de ne pas laisser ses « browser flags » dans une application de production : ici l'option n'est posée que sur demande explicite, poste par poste **[À VÉRIFIER avec le titulaire]**.
- La variable `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS` reste respectée : le poste ne l'écrase jamais, WebView2 l'ajoute lui-même aux arguments du programme (documentation de `CreateCoreWebView2EnvironmentWithOptions`). Constaté : avec la variable `--remote-debugging-port` et la case cochée, le processus navigateur reçoit les deux options.
- Un programme lancé « en administrateur » ignore les options posées par variable d'environnement (documentation Microsoft « Develop secure WebView2 apps ») ; l'option du réglage, posée par le programme, est prise.

## Mémoire vive : mesure du 2026-12-02

Mesure sur le PC de développement (Windows 11, WebView2 158.0.4370.45), poste d'essai sur la base d'essai, **Caisse avec un panier de 4 lignes** (aucune vente encaissée),
somme de la **mémoire privée** de `Tracodex.exe` et de ses 6 processus `msedgewebview2.exe` enfants (la mémoire partagée n'est pas comptée deux fois) :

| Moment | Tracodex.exe | msedgewebview2 (6) | Total privé |
| --- | --- | --- | --- |
| Caisse, panier de 4 lignes, juste après le remplissage | 284 Mo | 459 Mo | **743 Mo** |
| Même état, environ une minute plus tard | 285 Mo | 320 Mo | **605 Mo** |
| Écran de connexion, accélération graphique désactivée (poste relancé) | 205 Mo | 135 Mo | 340 Mo (non comparable : pas de panier) |

Constat : le poste consomme **de l'ordre de 0,6 à 0,75 Go** en caisse (mesure unique, un seul poste ; le pic sur une longue journée n'est pas mesuré **[À VÉRIFIER : poste ouvert 8 h, plusieurs écrans visités]**).
Ce chiffre ne comprend ni Windows ni les autres programmes de l'officine (imprimante, messagerie, navigateur, Chifa_Officine…), non mesurés.

**Proposition (argumentée, pas mesurée sur PC réel)** :
- **Minimum 4 Go** : c'est le plancher de Windows 11 ; le poste (≈ 0,75 Go) y tient, mais il reste environ 3 Go pour Windows et le reste, ce qui est juste **[À VÉRIFIER sur un PC de 4 Go]**.
- **Conseillé 8 Go** : marge confortable pour Windows, le poste, un navigateur et Chifa_Officine, et pour que la mémoire ne soit pas écrite sur le disque en pleine vente.

## Écran

1366 × 768 est la taille de mesure de tous les écrans (clair et sombre, 0 px de défilement de la page). Moins que cela : des éléments peuvent défiler ou être coupés (non mesuré).
