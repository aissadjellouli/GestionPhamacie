# Protection du code livré en officine (étude du 2026-11-27)

> Demande du titulaire (2026-11-27) : le logiciel livré ne doit être ni lisible ni copiable par un tiers. **Étude seulement, aucun code**
> (« étude P2 ») ; lots et décisions dans [reste-a-faire-synthese.md](reste-a-faire-synthese.md). Recherches documentaires faites le
> 2026-11-27 : chaque fait sur un outil est daté et sourcé ; « non vérifié » signifie qu'aucune source fiable ne l'a confirmé.

## 1. Objectif réaliste

Aucune protection n'est absolue contre un administrateur du serveur de l'officine. Le but est que **lire, comprendre ou reprendre le
logiciel coûte plus cher que de l'écrire**, et que l'éditeur **puisse agir en justice** (volet juridique, § 7).

## 2. Ce qui est livré et lisible (constaté dans `scripts/creer_paquet_essai.ps1`)

| Livré | Lisible aujourd'hui | Risque |
|---|---|---|
| Nos `.dll` .NET (API, poste, règles) | Oui : un décompilateur gratuit restitue un C# presque identique | Élevé |
| Fichiers `.pdb` (symboles) | Oui ; ils aident la décompilation | Inutiles en officine |
| Scripts SQL 001 à 175, **avec commentaires** | Oui, en clair | Élevé (schéma, fonctions, règles expliquées) |
| Base installée (tables, fonctions, déclencheurs) | Oui, pour qui a accès à PostgreSQL sur le serveur | Moyen ; ne peut pas être caché au propriétaire de la base |
| Écrans (CSS, images) | Oui | Faible |
| Serveur central, outil de l'éditeur | Non livrés | Aucun |

Déjà protégé : aucun secret dans le programme (seulement les clés publiques de l'éditeur) ; clés des serveurs et des postes dans le TPM ;
mots de passe en configuration et en base.

## 3. Signature des fichiers (rappel)

- **Signature Authenticode** (certificat de signature de code acheté à une autorité, au nom de la société, clé sur support matériel,
  `signtool.exe` gratuit du SDK Windows, avec horodatage) : prouve l'éditeur, détecte un fichier modifié ; **ne protège pas de la lecture**.
  Aucune édition de Visual Studio ne fournit ce certificat ; Visual Studio peut seulement appeler `signtool` à la compilation ou à la
  publication. Un certificat « auto-signé » de test n'est pas reconnu par Windows.
- **Signature de nom fort** (onglet « Signature » d'un projet, fichier `.snk`) : identité technique de l'assembly, **non vérifiée par
  .NET depuis .NET Core**, n'affiche pas l'éditeur : **sans intérêt** pour ce besoin.
- Ordre de fabrication du paquet : `dotnet publish` → **obfuscation** → signature Authenticode (la signature scelle le fichier final).

## 4. Ce que l'obfuscation ne doit pas renommer dans notre code (constaté le 2026-11-27)

| Élément | Quantité | Pourquoi |
|---|---|---|
| Paramètres des composants d'écran (`[Parameter]`, `[CascadingParameter]`) | 264 | Blazor les remplit par leur nom |
| Services injectés dans les écrans (`@inject`) | 354 | Liés par nom de propriété |
| Méthodes appelées depuis JavaScript (`[JSInvokable]`) | 4 | Appelées par leur nom |
| Objets échangés en JSON (poste ↔ API ↔ central) | 80 fichiers ; aucune génération de source JSON | Les noms des propriétés sont le format d'échange |
| JSON enregistré en base ou en fichier (écarts de réception, profils de reprise, état intermédiaire de caisse, ventes en attente, date plancher, copie de secours) | ~10 endroits, dont 2 types anonymes | Données déjà enregistrées illisibles après mise à jour |
| Réglages lus depuis la configuration (`GetSection`, `Bind`) | 7 | Liés aux noms des propriétés |
| Lecture d'ordonnance (`dynamic`, composant Windows) | 1 | Appel par nom |

Sans risque : contenu des codes d'activation (noms JSON fixés par `JsonPropertyName`, signatures inchangées) ; lecture SQL (713 lectures
par position, 93 par nom de **colonne**, chaînes SQL non touchées) ; aucun chargement dynamique d'assembly ni `Reflection.Emit` ; pas d'EF Core.

**Réglage retenu pour le premier essai** : brouillage du flux de contrôle et chiffrement des chaînes **partout** ; renommage **seulement du
privé et de l'interne**, en excluant les types échangés ou enregistrés en JSON (dont `Pharma.Shared`) et les composants d'écran. Les
projets non livrés (serveur central, outil de l'éditeur, tests) ne sont pas obfusqués ; seuls **nos** assemblys le sont, jamais ceux de .NET.

## 5. Comparaison des outils (recherche du 2026-11-27)

| Outil | .NET 10 | Blazor / WPF | Ligne de commande | Techniques | Prix / licence | Désobfuscateur public | Verdict |
|---|---|---|---|---|---|---|---|
| **Obfuscar** (gratuit, MIT) | Outil global .NET 10 « en préversion » depuis 2.2.42 ; stable 2.2.50 (2025-12-15) | Non mentionnés | Oui (configuration XML) | Renommage, masquage des chaînes ; **pas** de flux de contrôle ni d'anti-modification | Gratuit | Oui : de4dot annule le renommage | Ralentisseur seulement |
| **ConfuserEx** et dérivés (gratuit) | **Non** (jusqu'à .NET Core 2.2) | — | Oui | Complet mais ancien | Gratuit | Oui, nombreux | **À écarter** |
| **.NET Reactor** | **Oui** : 7.5.0.0 (2025-11-12) | **Blazor : oui** (annoncé) ; WPF non nommé | Oui (générateur de ligne de commande, intégration continue) | NecroBit (corps de méthodes chiffrés), virtualisation, anti-modification, chiffrement | **199 USD** (1 développeur nommé, 2 machines) ou 349 USD (toute la société, machines illimitées, une seule entité juridique), **perpétuel**, 1 an de mises à jour puis maintenance annuelle facultative ; **nombre de logiciels protégés illimité, sans redevance** (contrat de licence lu le 2026-11-27) | Aucun universel confirmé (non vérifié) | **Meilleur rapport coût / effet** |
| **Dotfuscator Pro** | Oui : 7.5.0 (2025-12-22) ; 7.8.0 (2026-07-28) | Blazor WebAssembly / WebApp nommés ; **Hybrid non nommé** ; bureau : oui | Oui (ligne de commande, MSBuild) | Renommage, chaînes, flux de contrôle, protection à l'exécution (anti-modification, anti-débogage) | **Sur devis** (non public) | Non vérifié | Haut de gamme, coût inconnu |
| **Babel Obfuscator 12** | Oui | Non nommés | Oui (ligne de commande, MSBuild) | Renommage, chaînes, flux de contrôle, machine virtuelle pour les corps de méthodes, anti-modification | **Non public** (devis) | Non vérifié | Alternative à .NET Reactor |
| **Eazfuscator.NET** | **Non vérifié** (.NET 9 préliminaire en 2024) | Non mentionnés | Non vérifié | Virtualisation, autres non vérifiées | ~399 USD (source secondaire, non vérifié) | Non vérifié | Incertain |
| **ArmDot** | Annoncé, **non vérifié** | Non confirmés | Oui (ligne de commande, MSBuild) | Flux de contrôle, virtualisation | 499 USD (1 développeur) | Non vérifié | À tester avant tout achat |
| **SmartAssembly** | **Non vérifié** | Non confirmés | Historiquement oui | Renommage, chaînes, flux de contrôle | Par serveur et développeur, dès ~710 USD/an | Non vérifié | Incertain |

Sources principales : eziriz.com (history.htm, dotnet_reactor.htm, order.htm), preemptive.com (blog 7.5.0 et 7.8.0, pricing),
babelfor.net, github.com/obfuscar/obfuscar, github.com/mkaring/ConfuserEx, github.com/de4dot/de4dot, softanics.com/armdot,
gapotchenko.com, red-gate.com.

**Points communs à tous les outils** :
- **Traces d'erreurs** illisibles après renommage : garder, pour chaque version livrée, le **fichier de correspondance** (hors paquet, comme
  une clé) pour décoder une erreur remontée d'une officine.
- **Performances** : la virtualisation et le chiffrement des corps de méthodes coûtent du temps d'exécution : les réserver aux parties
  sensibles (contrôle de l'offre, preuve des postes, règles fiscales), jamais à la caisse entière sans mesure.
- **Anti-débogage** : peut gêner un diagnostic sur site ; garder une version interne non protégée.

## 6. Compilation native de l'API (NativeAOT), alternative pour l'API seulement

- **Possible en principe** (documentation Microsoft) : les routes simples (minimal APIs, notre cas : 412 routes, aucun contrôleur) sont
  prises en charge ; l'injection de dépendances aussi ; **Npgsql est compatible depuis la version 8** (sans EF Core, notre cas).
- **Travail important** : tout le JSON doit passer par la **génération de source** (contexte JSON listant tous les objets échangés) ; aucune
  réflexion libre.
- **Gain** : code machine sans métadonnées .NET ; les décompilateurs C# ne s'appliquent plus ; nettement plus dur à lire qu'un `.dll`
  obfusqué. Les noms des objets JSON restent visibles.
- **Impossible pour le poste** (WPF + WebView2). Stratégie cohérente à terme : **NativeAOT pour l'API + obfuscation pour le poste et les
  bibliothèques communes**. À étudier après P2 (lot P4).

### 6.1 Étude P4 (2026-11-27, « go étude P4 », aucun code)

Méthode : lecture des projets, comptage dans les sources de l'API (`Pharma.Api`, `Pharma.Application`, `Pharma.Domain`,
`Pharma.Infrastructure`, `Pharma.Shared` : 521 fichiers), lecture de la marque de compatibilité inscrite dans chaque bibliothèque publiée,
et **essai de publication native** de l'API dans un dossier temporaire (`dotnet publish -p:PublishAot=true`, dépôt non modifié).

**Ce que NativeAOT protégerait.** Le poste ne livre que `Tracodex.dll` et `Pharma.Shared.dll` ; les règles (`Pharma.Domain`,
`Pharma.Application`, `Pharma.Infrastructure`, `Pharma.Api` : 9,7 Mo de `.dll` sur 11,4 Mo côté serveur) ne sont livrées **qu'avec l'API**.
Compilées en code machine, elles ne seraient plus lisibles par un décompilateur C#. Resteraient en `.dll` : le poste et `Pharma.Shared`
(objets échangés, pas les règles) : c'est le périmètre de l'obfuscation (P2).

**Résultat de l'essai de publication native (constaté).**
- Arrêt à la dernière étape : « Platform linker not found » : **les outils C++ de Visual Studio ne sont pas installés** sur ce PC
  (charge « Développement Desktop en C++ »). Les avertissements de nos sources sont produits avant cet arrêt ; ceux des bibliothèques
  (analyse du compilateur natif) **ne le sont pas** : ils restent à relever une fois les outils installés.
- **69 appels à corriger dans 35 fichiers**, tous de la même famille (JSON par réflexion) : 29 `JsonSerializer.Serialize`,
  15 `Deserialize`, 7 `Results.Json`, 6 `WriteAsJsonAsync`, 3 `ReadFromJsonAsync`, 3 `JsonArray.Add`, 2 `JsonContent.Create`,
  2 `SerializeToUtf8Bytes`, 1 `PostAsJsonAsync`, 1 `SerializeToNode` (36 dans Infrastructure, 21 dans l'API, 8 dans Application, 4 dans Shared).
- 1 création de tâche de fond par type (`TacheSuspendueSiEcarte.cs`, ligne 38) à annoter.
- **Aucun avertissement** pour la lecture de la configuration (5 lectures par `Get<T>` / `Configure<T>` : prises en charge par le
  générateur) ni pour les 488 déclarations de routes. **Attention** : l'absence d'avertissement sur les routes ne prouve rien pour leur
  JSON ; un objet de requête ou de réponse non déclaré échoue **à l'exécution**, pas à la compilation.

**Comptages dans les sources (constatés).** Aucune réflexion libre (`Activator`, `GetProperties`, `MakeGenericType`, chargement
d'assembly : 0), aucun `dynamic`, aucune sérialisation XML, aucun appel natif direct, aucune option JSON globale, aucun contexte JSON
généré (0 `JsonSerializerContext`) ; 8 types anonymes renvoyés ou sérialisés (6 dans des routes, 2 ailleurs) à remplacer par des types
nommés. Types candidats au contexte JSON : **plusieurs centaines** (614 classes ou enregistrements publics dans `Pharma.Shared`, 593
enregistrements dans l'API et Application ; le nombre réellement échangé n'est pas mesuré).

**Bibliothèques : marque de compatibilité lue dans l'assembly publié.** Une bibliothèque non marquée n'est pas forcément incompatible :
elle n'est simplement **pas garantie** par son éditeur ; seul un essai le dira.

| Bibliothèque (version publiée) | Marquée compatible AOT | Usage chez nous | Risque |
|---|---|---|---|
| Npgsql 10.0.0 | Oui | Toute la base | Faible |
| MailKit 4.18.2, MimeKit 4.18.1 | Oui | E-mails | Faible |
| BouncyCastle.Cryptography 2.7.0 (amené par MimeKit) | Non | Indirect | À essayer |
| PdfSharp 6.2.4 | Oui | PDF | Faible |
| **MigraDoc 6.2.4** (modèle et rendu), PdfSharp.Charting | **Non** | **Tous les PDF** (tickets, factures, rapports) | **Élevé** : point à essayer en premier |
| BCrypt.Net-Next 4.0.3 | Non | Mots de passe | À essayer (calcul pur) |
| JwtBearer 10.0.0, Microsoft.IdentityModel 8.0.1 | Non (découpage seulement) | Jetons de connexion | À essayer ; la documentation Microsoft classe l'authentification JWT « prise en charge » |
| **System.Data.Odbc 10.0.13** | **Non** | Reprise de données (3 fichiers) | **Élevé** : à sortir de l'API ou à remplacer |
| System.IO.Ports 10.0.13 | Oui | Modem GSM | Faible |
| ProtectedData 10.0.13 | Oui | Secrets locaux (DPAPI) | Faible |
| Hébergement en service Windows 10.0.0 | Oui | Service de l'API | Faible |

Documentation Microsoft (lue le 2026-11-27, « ASP.NET Core support for Native AOT », .NET 10) : routes simples **partiellement** prises
en charge (tout objet de requête ou de réponse doit figurer dans un contexte JSON généré), authentification JWT prise en charge, MVC non.

**Chantier, s'il est décidé (lots proposés).**
1. **P4-0, faisabilité (court, à faire avant tout engagement)** : installer les outils C++ sur le PC de fabrication ; publier l'API en
   natif telle quelle ; relever les avertissements des bibliothèques ; lancer l'exécutable et essayer un PDF (MigraDoc), une connexion
   (jeton, BCrypt), un e-mail, la reprise ODBC. **Si MigraDoc échoue, P4 s'arrête là** ou impose de changer de bibliothèque PDF.
2. **P4-1, JSON** : contexte(s) JSON générés listant tous les objets échangés ou enregistrés, branchés sur les routes et sur les 69 appels ;
   8 types anonymes remplacés ; test d'architecture qui échoue si un objet d'une route manque au contexte. Les noms JSON ne changent pas
   (données déjà enregistrées et échanges avec le poste et le central inchangés) : à prouver par test.
3. **P4-2, bibliothèques à risque** selon P4-0 (ODBC, PDF).
4. **P4-3, recette sur l'exécutable natif** : les tests unitaires tournent sur les `.dll`, pas sur l'exécutable ; une erreur propre au
   natif n'apparaît qu'à l'exécution. Il faut rejouer la recette par l'API (routes GET, scénarios de caisse, synchronisation, PDF,
   sauvegarde) sur l'exécutable natif, sur base jetable.
5. **P4-4, fabrication** : `creer_livraison.ps1` publie l'API en natif (le poste reste en `.dll`), manuels à jour.

**Autres conséquences.** Compilation plus longue ; un exécutable par système (Windows x64 ; la démonstration sous Linux demanderait sa
propre compilation) ; traces d'erreur sans numéro de ligne (déjà le cas depuis P1) mais **noms de méthodes gardés** par défaut, donc
journaux plus lisibles qu'après obfuscation ; les commandes de console de l'API (`--autoriser-poste`, `--creer-cle-serveur`…) restent
dans le même exécutable. Les textes (messages, SQL, noms JSON) restent lisibles dans l'exécutable.

**Avis.** Le code est favorable (aucune réflexion, tout le blocage est du JSON, mécanique) ; l'incertitude est dans deux bibliothèques
(MigraDoc, ODBC). Le lot **P4-0** lève cette incertitude sans rien changer au dépôt. P4 protège les règles mieux que P2 ; P2 reste
nécessaire pour le poste et `Pharma.Shared`.

## 6 bis. Zipper, hacher ou chiffrer les scripts livrés : ce que cela protège (question du titulaire, 2026-11-27)

Idée examinée : mettre les scripts (`.sql`, `.ps1`) dans une archive avec une empreinte, que le logiciel rouvrirait à l'installation.

- **Un hash (empreinte) protège l'intégrité, pas le secret.** Il sert à détecter une modification ; le fichier haché reste lisible. Pour
  empêcher la lecture, il faudrait **chiffrer**, pas hacher.
- **Le logiciel qui rouvre l'archive contient la clé.** Le programme est livré sur le serveur de l'officine : qui décompile nos `.dll` y
  trouve la clé de déchiffrement et rouvre l'archive. Un chiffrement des scripts **n'a donc de sens qu'après l'obfuscation des `.dll` (P2)** ;
  sans elle, c'est un simple ralentisseur.
- **Deux limites subsistent même après P2** : (1) PostgreSQL exige du SQL **en clair** pour l'exécuter — à l'installation, les scripts
  déchiffrés passent en clair vers la base, captables par un administrateur du serveur (journal des requêtes, interception) ; (2) une fois
  installées, les **fonctions SQL se lisent dans la base** par qui a accès à PostgreSQL : chiffrer les fichiers ne cache pas la base.
- **Gain réel** : un paquet **signé** (lot P3, § 3) vaut mieux qu'un simple hash — le logiciel **refuse d'installer un paquet modifié** et
  détecte tout remplacement de script. Le chiffrement des scripts, après P2, gêne la lecture sans la rendre impossible.
- **Seul vrai gain sur le fond** : déplacer en **C#** (obfusqué) les règles SQL qui ont de la valeur, au lieu de les laisser en clair dans un
  `.sql`. Chantier à cibler sur les règles sensibles, après inventaire (lot P5 éventuel).
- **Ordre d'efficacité** : signature du paquet (P3) > obfuscation des `.dll` (P2) > chiffrement des scripts (après P2) > réécriture en C# des
  règles sensibles. Le zip + hash seul **n'empêche ni la lecture ni la copie**.

## 7. Volet juridique (titulaire, hors code)

Dépôt du logiciel pour dater la création (droit d'auteur ; organisme et démarche **à confirmer avec un juriste**) ; contrat de licence signé
par chaque officine (interdiction de copier, décompiler, céder) ; historique du dépôt et codes d'activation signés comme preuves
d'antériorité et d'usage.

## 8. Recommandation et suite

1. **Lot P1 — fait le 2026-11-27** (« go P1, script nettoyer à la livraison, pas dans git ») : `scripts\mep\creer_livraison.ps1` publie
   l'API et le poste sans symboles de débogage puis lance `scripts\mep\nettoyer_livraison.ps1` (aussi appelé par
   `creer_paquet_essai.ps1`) : plus de `.pdb` ni de `appsettings.Development.json`, scripts SQL **sans commentaires** (analyse du SQL comme
   PostgreSQL : textes, `E'…'`, commandes psql, corps `$…$` et en-têtes « 001 à NNN » respectés ; `NettoyageSql.cs`), contrôles (aucun
   `.pdb`, nettoyage stable, en-têtes présents, aucun fichier de clé). Le dépôt garde tout. Essai réel (Windows PowerShell 5.1) : 178 scripts
   nettoyés, 26 % plus légers. Tests : `NettoyageLivraisonTests` (cas limites, tous les scripts livrés, et **base créée puis mise à jour avec
   les scripts nettoyés identique** à celle des scripts du dépôt : structure et données). Les `COMMENT ON` (descriptions stockées dans la
   base) restent : ce sont des instructions, pas des commentaires.
   **Lot P1 bis — fait le 2026-11-27** (« go P1 bis ») : la livraison porte son propre dossier `scripts\`, limité aux **17 scripts utiles (20 depuis le lot S2, § 10.6)
   en officine** (liste fermée `$scriptsLivres` de `creer_livraison.ps1` : certificat HTTPS, sauvegarde, restauration, PC de secours,
   `mep\` pour la base de l'officine, `second-serveur\`) ; jamais `dev\`, `paquet\`, les scripts du PC des sources ni
   `00_creer_base_centrale.ps1`. `nettoyer_livraison.ps1` retire les commentaires des `.ps1` par l'analyse du langage PowerShell (un « # »
   dans un texte n'est pas touché), en gardant `#Requires` et le bloc d'aide de tête (`Get-Help`), et **refuse le script si la suite de
   ses instructions change** ou si un second nettoyage le modifie ; signature UTF-8 gardée (accents sous Windows PowerShell 5.1). Les
   manuels font copier le `scripts` de la livraison, plus celui du dépôt. Essai réel (Windows PowerShell 5.1) : livraison fabriquée,
   17 scripts 10 % plus légers, aucun `.ps1` ailleurs dans la livraison, `creer_base_officine.ps1 -WhatIf` lancé depuis la copie nettoyée
   avec les scripts SQL nettoyés. Tests : `ScriptsLivraisonTests` (tout fichier de `scripts\` classé livré ou non livré, aucun script livré
   n'appelle un script non livré, nettoyage des 17 scripts). **Limites** : la logique des scripts reste lisible (comme le SQL) ; l'aide de
   tête est gardée et décrit le rôle de chaque script ; `sauvegarde_pharmacie.ps1` et `outils_mep.ps1` n'ont pas de bloc d'aide, leur
   en-tête en commentaires part donc avec le reste (le manuel de MEP reste la référence) ; signature des scripts : lot P3.
2. **Lot P2, essai** avec **.NET Reactor** (version d'essai d'abord, puis licence perpétuelle à 199 USD si l'essai est concluant) :
   obfusquer une copie du paquet avec le réglage du § 4 ; lancer tous les tests sur le paquet obfusqué ; essai réel complet (caisse, écrans,
   synchronisation avec le central, codes d'activation, données JSON déjà enregistrées) ; mesurer les temps de la caisse. Repli gratuit :
   Obfuscar (protection plus faible). Le résultat dira si Blazor Hybrid fonctionne obfusqué (aucun éditeur ne le confirme).
   **Essai P2 en cours (2026-11-27, « go P2 », version d'essai 7.7.2.0 ; rien dans le dépôt, tout dans un dossier temporaire).**
   - Outil : installateur officiel (signature « Eziriz e.K. » valide), ligne de commande `dotNET_Reactor.Console.exe`. La version d'essai
     affiche : « The protected file(s) will stop working after 14 days » : ses fichiers ne sont **jamais livrables**.
   - Nos 7 assemblys (5 de l'API, 2 du poste) obfusqués un par un, sans erreur, en 3 à 20 s chacun ; taille multipliée par 1,4 à 2 ;
     un fichier de correspondance `.nrmap` par assembly (à archiver par version, hors paquet).
   - Réglage 1 (`-obfuscation 1 -obfuscate_public_types 0 -control_flow_obfuscation 1 -stringencryption 1 -mapping_file 1`) : l'API
     démarre, la connexion fonctionne ; 115 routes GET rejouées en titulaire sur l'API obfusquée et sur l'API témoin (même base
     jetable) : **7 erreurs 500, une seule cause** : l'enregistrement privé `Contenu` de `DatePlancherFichier` (date plancher de
     l'offre, JSON en fichier), dont les propriétés sont renommées (fichier écrit `{}` puis illisible).
   - Réglage 2 (réglage 1 + `-exclude_properties 1`, propriétés jamais renommées) : **115 réponses identiques** au témoin (écarts
     restants dus au montage : dossiers, clé de scellement, lignes de journal) ; il reste **une** erreur au démarrage sur ce même
     enregistrement privé : à exclure nommément ou à fixer dans le code (noms JSON explicites) avant toute livraison obfusquée.
   - **Poste (Blazor Hybrid) obfusqué** : il démarre, la fenêtre s'ouvre et l'écran de connexion s'affiche (code d'autorisation,
     « Connexion du titulaire », « Connexion super admin »), sans bandeau d'erreur. Rien d'autre n'est encore essayé à l'écran.
   - **Journaux** : constaté : les méthodes privées sortent brouillées dans les traces (`DatePlancherFichier.cf2e1Vd0wI()`), les classes
     et méthodes publiques restent lisibles, les catégories des journaux (`Pharma.Api.Taches.EnvoiNotifications`) aussi.
   - **Reste à essayer** : écrans et parcours du poste (vente, retour, impression PDF), écritures par l'API, code d'activation,
     JSON déjà enregistré (ventes en attente, profils de reprise), synchronisation avec le central, temps de la caisse (premier
     relevé : première passe des 115 routes en 3,9 s contre 1,3 s pour le témoin, seconde passe 1,2 s contre 0,8 s ; à mesurer
     proprement), décodage d'une trace avec le fichier de correspondance, anti-modification et NecroBit (non activés).
   - **Prix relevés le 2026-11-27 sur la page de commande de l'éditeur** : 249 USD (un développeur nommé, 2 machines, serveur de
     fabrication non compris) et 549 USD (toute la société, une entité juridique, serveur de fabrication compris), hors taxes ;
     licence perpétuelle, 12 mois de mises à jour. Ces prix **diffèrent** des 199 et 349 USD notés plus haut le même jour : à
     revérifier au moment de l'achat.
3. **Lot P3** dès que le certificat est disponible : signature après obfuscation, et contrôle des signatures au démarrage de l'API.
   **Préparé le 2026-11-29** (lots S2 et S3, § 10.4 et 10.5) : manifeste signé par l'éditeur et refus de démarrer **faits** ; chaîne
   Authenticode **prête et essayée avec un certificat de test** ; reste l'achat du certificat réel.
4. **Lot P4** : étude faite le 2026-11-27 (§ 6.1). **ABANDONNÉ le 2026-11-29** (décision du titulaire : « API autonome seulement : pas de
   compilation native, l'obfuscation suffit », § 10.7) : pas de P4-0, les outils C++ ne sont pas nécessaires.

## 9. .NET Reactor : installation, licence, activation, usage (constaté et lu le 2026-11-27)

> Ce qui est « constaté » a été fait sur le PC de développement ; ce qui est « lu » vient du site et de l'aide de l'éditeur
> (eziriz.com, aide installée avec l'outil) ; « non indiqué » : l'éditeur ne le dit pas, à lui demander avant l'achat.

### 9.1 Installation (constaté)

- Téléchargement : page `https://www.eziriz.com/reactor_download.htm`, installateur Windows `dotnet_reactor_setup_7_7_2_0.exe`
  (version 7.7.2.0 du 18 novembre 2026, 41 Mo, interface et ligne de commande). L'éditeur ne publie pas d'empreinte du fichier.
- Contrôle fait avant de lancer : signature Authenticode **valide**, signataire « Eziriz e.K. » (Allemagne), horodatage DigiCert
  (`Get-AuthenticodeSignature`). SHA-256 relevé : `170EA712EAA7DB22430E003FCAE1A013A0A3D3C19425FF23EAB9497983C1420C`.
- Installation silencieuse (installateur Inno Setup) : `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR="<dossier>"` ; elle demande
  les droits d'administrateur. Dossier retenu sur le PC de développement : `%LOCALAPPDATA%\Programs\dotNET_Reactor`.
- Programmes : `dotNET_Reactor.exe` (interface), `dotNET_Reactor.Console.exe` (ligne de commande, la seule utilisée par nos scripts),
  aide complète dans `Help\`. Désinstallation : `unins000.exe` du même dossier.
- **Version d'essai** : toutes les fonctions sont utilisables, mais l'outil affiche à chaque protection « The protected file(s) will
  stop working after 14 days ». Un fichier obfusqué par la version d'essai **ne se livre jamais**.

### 9.2 Licences et prix (lu sur la page de commande, 2026-11-27)

| Licence | Prix hors taxes | Couvre |
|---|---|---|
| Single Developer | 249 USD | un seul développeur nommé, activation sur 2 machines au plus, **serveur de fabrication non compris** |
| Company | 549 USD | toute la société (une seule entité juridique : ni filiale ni maison mère), plusieurs développeurs, **serveur de fabrication compris** |

- **Paiement en une fois, licence perpétuelle** (« Perpetual license with 1 year update support ») : pas d'abonnement. La version
  achetée et toutes celles sorties pendant les 12 mois suivants restent utilisables sans limite de durée.
- **Après 12 mois** : plus de nouvelles versions ni d'assistance par e-mail, sauf maintenance annuelle **facultative** (prix non
  indiqué). Elle ne devient utile que pour suivre une nouvelle version de .NET (l'outil prend en charge .NET 10 aujourd'hui).
- **« Serveur de fabrication »** (*build server*) : machine qui fabrique le logiciel seule, sans personne devant (Azure DevOps,
  GitHub Actions…). Nous n'en avons pas : la livraison se fabrique à la main sur le PC des sources (`creer_livraison.ps1`). Tant
  qu'une seule personne fabrique, sur son PC activé, la licence Single Developer suffit sur ce point. La licence Company devient
  nécessaire si plusieurs personnes lancent l'obfuscation ou si une fabrication automatique est mise en place (l'éditeur fournit
  alors, sur demande à son assistance, une licence pour le serveur).
- **Achat** : `https://www.eziriz.com/order.htm` ; le paiement et la facture sont faits par le revendeur **PayPro Global**. Taxes
  ajoutées au paiement selon le pays. **Non indiqué** : moyens de paiement acceptés, restriction par pays (paiement depuis l'Algérie à
  vérifier sur la page de paiement avant de valider), passage ultérieur de Single Developer à Company en payant la différence.
- Le contrat (lu le 2026-11-27) : nombre de logiciels protégés illimité, sans redevance par logiciel ni par officine.
- Écart à lever : 199 et 349 USD relevés le matin du 2026-11-27 (§ 5), 249 et 549 USD sur la page de commande le soir.

### 9.3 Activation (aide de l'éditeur ; faite sur le PC de développement le 2026-11-27)

**Fait le 2026-11-27 (constaté)** : licence achetée par le titulaire ; `license.license` et `license.v3lic` rangés hors dépôt
(`C:\MesAtlassian\NetReactor`). Voie sans l'interface, qui a fonctionné : (1) `dotNET_Reactor.Console.exe -gethardwareid` affiche le
Hardware ID du PC ; (2) le titulaire demande le `license.v3lic` sur le site d'activation (étapes 4 et 5 ci-dessous) ; (3) copie de
`license.v3lic` **à côté de `dotNET_Reactor.Console.exe`** ; (4) contrôle : une protection lancée avec `-licensed` rend le code 0 et
le message « Demo Version … 14 days » n'apparaît plus. Les sept assemblys ont été refaits en version complète en 54 s au total.

Procédure par l'interface, telle que l'éditeur la décrit :

1. À l'achat, un fichier **`license.license`** arrive par e-mail (autoriser `eziriz.com` dans la messagerie ; délai non indiqué).
   **Le garder en lieu sûr, hors dépôt** : il sert à toute activation future.
2. Ouvrir .NET Reactor, menu **Help > Registration**, choisir `license.license`, valider, relancer l'outil.
3. L'outil affiche le **Hardware ID** du PC.
4. Sur `https://www.reactoractivation.com/` : envoyer `license.license`, saisir le Hardware ID et l'adresse e-mail.
5. Un fichier **`license.v3lic`**, lié à ce PC, arrive par e-mail (en général en quelques minutes).
6. **Help > Registration**, choisir `license.v3lic`, relancer ; **Help > About** doit indiquer la version complète.

- Les deux fichiers ne sont pas interchangeables : `license.license` prouve l'achat, `license.v3lic` active un PC précis.
- Autre PC ou matériel changé : redemander un `license.v3lic` avec le même `license.license` et le nouveau Hardware ID.
- **Non indiqué** : s'il faut désinstaller la version d'essai avant ; pendant combien de temps le site d'activation reste garanti.
- Ni `license.license` ni `license.v3lic` ne vont dans le dépôt ni dans une livraison.

### 9.4 Ce qu'une nouvelle version change

- **Nouvelle version de .NET Reactor** : aucune obligation. Ce qui est déjà en officine continue de fonctionner : l'outil ne sert
  qu'à la fabrication, les fichiers obfusqués sont autonomes (constaté : l'API obfusquée tourne sans l'outil ; l'éditeur ne l'écrit
  pas en toutes lettres). Avec la version payante, pas de date de fin (la limite de 14 jours est celle de la version d'essai).
  Avant de fabriquer avec une nouvelle version de l'outil : **refaire l'essai du § 9.6**.
- **Nouvelle version de notre logiciel** : on refabrique et on redéploie comme aujourd'hui ; l'obfuscation est une étape de plus de
  `creer_livraison.ps1` (environ une minute pour les sept assemblys d'après l'essai).
- **Fichier de correspondance** (`.nrmap`, un par assembly) : les noms brouillés changent à chaque fabrication ; l'archiver **avec
  chaque version livrée**, hors paquet, sinon les traces d'erreur de cette version ne se décodent plus.

### 9.5 Commande d'obfuscation retenue (constaté) ; intégrée à la fabrication le 2026-11-28

**Intégration (« go intégration P2 », 2026-11-28)** : `scripts\mep\creer_livraison.ps1` obfusque lui-même les huit assemblys après la
publication et avant le nettoyage, avec la commande ci-dessous et `-licensed`. Il cherche l'outil avant de publier (paramètre
`-Obfuscateur`, sinon `%LOCALAPPDATA%\Programs\dotNET_Reactor` puis `Program Files`), **refuse la livraison** si l'outil manque, s'il
n'est pas activé (code 101), si un assembly n'a pas changé, si sa correspondance manque, ou si un `Pharma.*.dll` publié n'est pas dans
sa liste (projet ajouté). Les correspondances vont dans `<Sortie>-correspondances\<date-heure>\` (paramètre `-Correspondances`), hors
de la livraison ; `nettoyer_livraison.ps1` refuse toute livraison contenant un `.nrmap`, `.license`, `.v3lic` ou `.nrproj`.
`-SansObfuscation` fabrique une livraison en clair pour un essai interne (témoin du § 9.6), avec un avertissement. Tests :
`ScriptsLivraisonTests` (liste = tous les projets référencés par l'API et le poste ; `-licensed` et réglages présents). Depuis le « go paquet d'essai » du 2026-11-28, l'obfuscation est dans un script commun, `scripts\mep\obfusquer_livraison.ps1` (liste des assemblys, réglage, contrôles, correspondances), appelé par `creer_livraison.ps1` **et** par `creer_paquet_essai.ps1` : le paquet d'essai remis à un pharmacien est obfusqué de la même façon (fabrication réelle faite : 7 assemblys, 7 correspondances hors paquet ; paquet non installé ni lancé).

```powershell
dotNET_Reactor.Console.exe -file "<livraison>\Api\Pharma.Application.dll" -targetfile "<sortie>\Pharma.Application.dll" `
    -obfuscation 1 -obfuscate_public_types 0 -exclude_properties 1 -control_flow_obfuscation 1 -stringencryption 1 `
    -mapping_file 1 -necrobit 0 -antitamp 0 -suppressildasm 1 -q
```

- Un appel par assembly : `Tracodex.Api.dll`, `Pharma.Application.dll`, `Pharma.Domain.dll`, `Pharma.Infrastructure.dll`,
  `Pharma.Outils.dll`, `Pharma.Shared.dll` (API) ; `Tracodex.dll`, `Pharma.Shared.dll` (poste). Jamais les assemblys de .NET ni des bibliothèques.
- `-obfuscate_public_types 0` : le public garde son nom (objets échangés en JSON, composants d'écran). `-exclude_properties 1` : aucune
  propriété renommée (sans lui, le JSON d'un type privé casse : § 8, essai P2).
- En fabrication réelle, ajouter **`-licensed`** : la commande échoue (code 101) si l'outil n'est pas en version complète ; aucun
  fichier « 14 jours » ne peut alors partir par erreur.
- Pour `Tracodex.Api.dll` et `Tracodex.dll`, l'outil recopie aussi l'`.exe`, le `.deps.json` et le `.runtimeconfig.json` dans le
  dossier de sortie ; seul le `.dll` est à reprendre.
- Non activés à ce stade : NecroBit, anti-modification, virtualisation (coût à l'exécution, à mesurer avant).

### 9.6 Procédure d'essai d'une livraison obfusquée (constaté, à refaire à chaque changement d'outil ou de réglage)

1. Fabriquer une livraison dans un dossier d'essai (`creer_livraison.ps1 -Sortie <essai>\livraison`), la copier (`<essai>\obf`),
   obfusquer les huit assemblys de la copie (§ 9.5), ranger les `.nrmap` à part.
2. Base **jetable** (jamais `pharmacie_dev` ni `pharmacie_test`), créée avec le compte applicatif puis
   `initialiser_base_locale.ps1 -MiseAJour -Bases <base jetable>`.
3. Lancer **deux API** sur cette base, chacune avec ses dossiers (`Donnees__Racine`, `Journaux__Dossier`, `Ged__Dossier`) et son port
   (`Urls` et `--urls`) : l'API **témoin** (livraison non obfusquée) et l'API **obfusquée**. Vérifier les ports avant
   ([poste-de-developpement.md](poste-de-developpement.md)).
4. Rejouer les mêmes requêtes sur les deux et comparer les réponses (dates masquées). Essai du 2026-11-27 : 115 routes GET sans
   paramètre, connecté en titulaire. Une seule session par employé : une API après l'autre.
5. Lire le journal de l'API obfusquée : toute exception absente du témoin est un défaut d'obfuscation.
6. Lancer le poste obfusqué sur l'API obfusquée, avec ses propres dossiers (`TRACODEX_API`, `TRACODEX_POSTE_REGLAGES`,
   `TRACODEX_POSTE_IDENTITE`, `WEBVIEW2_USER_DATA_FOLDER`), et dérouler les parcours (autorisation du poste, connexion, vente, retour,
   PDF, code d'activation).
7. En fin d'essai : arrêter les instances lancées, supprimer la base jetable et le dossier d'essai.

### 9.7 Objets relus depuis du JSON : la règle (correctif du 2026-11-27, « go correctif JSON »)

**Constaté par une expérience isolée** (petit programme obfusqué avec nos réglages, relecture de JSON) :

| Forme de l'objet | Sans `-exclude_properties` | Avec `-exclude_properties 1` (notre réglage) |
|---|---|---|
| Enregistrement **public** positionnel | fonctionne | fonctionne |
| Enregistrement **privé ou interne** positionnel (`record X(…)`) | **échec à la relecture** | **échec à la relecture** |
| Le même avec `[Obfuscation(Exclude = true, ApplyToMembers = true)]` | fonctionne | fonctionne |
| Type privé à propriétés (`{ get; set; }` ou `{ get; init; }`) | écrit `{}` | fonctionne |
| Type interne placé dans un objet public | écrit `{}` | fonctionne |
| Type anonyme (`new { … }`) écrit en JSON | fonctionne | fonctionne |

Cause : l'outil renomme les paramètres du constructeur des types non publics ; `System.Text.Json` ne retrouve plus la propriété de
chaque paramètre (« Each parameter in the deserialization constructor … must bind to an object property »). Effet réel constaté
avant le correctif : fichier de la date plancher de l'offre illisible, donc lecture de l'offre en erreur, autorisation d'un poste
impossible et routes gardées par un pack en erreur 500.

**Règle** : dans un fichier source livré qui lit ou écrit du JSON, tout enregistrement positionnel **non public** porte
`[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]` (attribut standard de .NET, sans effet hors obfuscation ;
l'outil le respecte même sans son option « Declarative Protection »). Les types publics n'en ont pas besoin (jamais renommés).
17 objets marqués le 2026-11-27 : 1 dans l'API, 2 dans Application, 4 dans Infrastructure (dont la date plancher, les écarts de
réception, les profils de reprise, la copie de secours), 10 dans le poste (réception mise de côté, retour laissé, facture en
préparation, panier capturé, tâches laissées). Figé par le test d'architecture `ObjetsJsonObfuscationTests` : il échoue dès qu'un
nouvel enregistrement non public apparaît sans l'attribut dans un fichier qui manie du JSON.

**Limites de la règle** : elle ne voit que les enregistrements déclarés en début de ligne ; une classe non publique à constructeur
paramétré relue depuis du JSON n'est pas détectée (aucune trouvée à ce jour) ; seul l'essai du § 9.6 prouve le résultat.

**Routes de l'API (constaté le 2026-12-18, livraison de production 18c en machine virtuelle)** : l'API obfusquée refusait de démarrer
(« An item with the same key has already been added », `RequestDelegateFactory`). Cause : la route des événements de caisse
(`FluxPostes`, ajoutée le 2026-11-29, après l'essai du § 9.8) était branchée sur une **méthode privée nommée** ; l'outil renomme les
paramètres des méthodes non publiques, alors qu'ASP.NET Core relie les paramètres d'une route **par leur nom**. Les lambdas gardent les
leurs (essai du § 9.8). Règle : une route a toujours une **lambda** pour traitement, jamais un nom de méthode ; figée par
`RoutesObfuscationTests`. Leçon : une livraison obfusquée se démarre réellement (§ 9.6) avant d'être remise, à chaque version.

### 9.8 Résultat de l'essai après correctif (2026-11-27 au soir, outil en version complète)

- Livraison refabriquée, 7 assemblys obfusqués avec `-licensed` (54 s au total), API témoin et API obfusquée sur la même base jetable,
  en gardant le fichier de date plancher déjà écrit (cas d'une mise à jour).
- **API** : `--autoriser-poste` réussit sur l'API obfusquée (il échouait) ; le maximum de postes de l'offre est bien refusé au 3e ;
  **115 routes GET sur 115 identiques** au témoin (4 écarts dus au montage : dossiers, clé de scellement, journal des connexions) ;
  journaux des deux API identiques (seulement les mêmes refus métier 422).
- **Temps** (115 routes, connecté en titulaire) : première passe 3,8 s contre 2,5 s pour le témoin (démarrage à froid) ; passes
  suivantes 1,03 s contre 1,02 à 1,09 s : **aucun écart mesurable** à chaud sur ces lectures. Écritures et caisse non mesurées.
- **Poste (Blazor Hybrid) obfusqué relié à l'API obfusquée** : autorisation du poste par son code (preuve signée du poste acceptée),
  connexion du titulaire, tableau de bord affiché ; **57 écrans sans paramètre balayés : aucun bandeau d'erreur, aucun écran vide** ;
  les 2 écrans du super admin renvoient à l'accueil avec leur message (comportement normal pour le titulaire).
- **Fichier de correspondance** (constaté) : fichier texte lisible, un bloc par type, puis des paires « nom brouillé, nom réel »
  (exemple relevé : `noqQqBe6na` → `LireContenu` dans `Pharma.Infrastructure.Offre.DatePlancherFichier`). Une trace se décode donc
  par simple recherche dans le fichier de la **même fabrication** ; l'outil fournit aussi un décodeur (« Stack Trace Deobfuscator »,
  interface et bibliothèque, non essayés). **Ce fichier contient tous les noms réels : il ne part jamais en officine.**
- **Essai à la main par le titulaire** (2026-11-28, vers 00 h 10) : caisse ouverte et produit mis au panier sur le poste obfusqué ;
  à ce moment, aucune erreur au journal de l'API obfusquée ni au journal Windows. Résultat de cet essai à noter par le titulaire.
- **Parcours de caisse sur le poste obfusqué relié à l'API obfusquée (2026-11-28, piloté par l'assistant)** : lot périmé refusé et
  lot suivant proposé (règle normale) ; **vente libre T-000001 encaissée** (352,50 DA, espèces) ; **ticket PDF** demandé aux deux API :
  PDF valide, même taille (74 080 octets) et mêmes données de ticket que le témoin ; **retour partiel** de la boîte enregistré
  (« 1 boîte remise en stock… À rendre au patient : 352,50 DA ») ; aucun bandeau d'erreur à l'écran, aucune erreur ni trace au
  journal de l'API obfusquée.
- **Non fait** : impression réelle sur imprimante, tiers payant, code d'activation de l'offre, relecture des JSON déjà enregistrés
  par une version non obfusquée (réception mise de côté, vente en attente, profil de reprise), synchronisation avec le central,
  connexion super admin, écrans à paramètre (fiches), mesure des temps en écriture.

**Décisions attendues du titulaire** : « go P1 » ; accord pour l'essai de .NET Reactor (version d'essai, puis achat éventuel) ou choix d'un
autre outil ; démarche juridique.

## 10. Point du 2026-11-29

> Point fait à la lecture des fichiers du dépôt le 2026-11-29 (aucun code modifié, aucune commande lancée) ; sources : ce document,
> [reste-a-faire-synthese.md](reste-a-faire-synthese.md) lignes 117 à 190, `scripts/mep/*.ps1`, tests d'architecture. L'état des commits
> (fait mais « non commité » selon le RAF des 27 et 28 novembre) **n'a pas été vérifié** ici.

### 10.1 État exact des lots

| Lot | État | Preuve dans le dépôt | Reste | Bloqué par |
|---|---|---|---|---|
| **P1** Livraison nettoyée | **Fait** (2026-11-27) | `scripts/mep/creer_livraison.ps1` (publication sans symboles, ligne 76), `scripts/mep/nettoyer_livraison.ps1`, test `tests/Pharma.Architecture.Tests/NettoyageLivraisonTests.cs` | — | — |
| **P1 bis** Scripts livrés | **Fait** (2026-11-27) | Liste fermée `$scriptsLivres` (`creer_livraison.ps1:143-164`), contrôle de la liste (lignes 177-178), `tests/Pharma.Architecture.Tests/ScriptsLivraisonTests.cs` | **Écart corrigé le 2026-11-29** : la liste compte **20 scripts** (constaté : 20 entrées dans `$scriptsLivres` ; ajouts depuis P1 bis : `creer_dossier_journaux.ps1`, `migrer-secrets-serveur.ps1`, `passer-api-compte-service.ps1`). Le RAF et `fonctionnalites.md` sont alignés sur 20. | — |
| **P2** Obfuscation | **Fait pour la fabrication** (2026-11-28) ; **essais en cours** | Licence achetée et activée (2026-11-27, § 9.3) ; `scripts/mep/obfusquer_livraison.ps1`, appelé par `creer_livraison.ps1:91` et par `scripts/creer_paquet_essai.ps1` ; `-licensed` exigé ; correspondances hors livraison ; test `tests/Pharma.Architecture.Tests/ObjetsJsonObfuscationTests.cs` (17 objets marqués) | Essais du § 9.8 « Non fait » : impression réelle, tiers payant, code d'activation de l'offre, relecture des JSON enregistrés par une version non obfusquée, synchronisation avec le central, connexion super admin, écrans à paramètre, temps en écriture ; paquet d'essai obfusqué jamais installé ; NecroBit, anti-modification et virtualisation non activés (mesure à faire). | Rien (aucun achat) ; les essais de synchronisation demandent un central relié. |
| **P3** Signature | **Préparé le 2026-11-29** (S2 et S3 faits, § 10.4 et 10.5) ; certificat réel non acheté. Ancien constat : non commencé | Aucune signature dans les scripts (constaté : ni `signtool` ni `Set-AuthenticodeSignature` sous `scripts/`) ; `signtool.exe` absent du PC (dossier `C:\Program Files (x86)\Windows Kits\10\bin` inexistant, constaté le 2026-11-29) | Tout le lot | **Achat du certificat de signature de code** (OV ou EV, au nom de la société, clé sur support matériel ou signature en ligne ; prix, délai et accès depuis l'Algérie **à vérifier** par le titulaire). Une partie se prépare sans achat (§ 10.2). |
| **P4** API en code machine | **ABANDONNÉ** (décision du titulaire du 2026-11-29, § 10.7) ; étude faite le 2026-11-27 (§ 6.1) | Aucun fichier (essai fait dans un dossier temporaire) ; outils C++ toujours absents (aucun dossier `VC\Tools\MSVC` sous `C:\Program Files\Microsoft Visual Studio`, constaté le 2026-11-29) | P4-0 puis P4-1 à P4-4 | **Installation des outils C++** (gratuite ; conditions de licence de Visual Studio selon la taille de la société **à vérifier**) ; aucun achat de certificat. |
| Volet juridique | **Non commencé** (connu du dépôt) | — | Dépôt du logiciel, contrat de licence | Titulaire et juriste. |

Rattachés au même chapitre du RAF : **preuve de poste** (lignes 171-175) : décision prise le 2026-11-28 (jetons sans poste limités à la
page mobile, RAF ligne 48) ; **journaux dans `C:\Logs`** : faits (lignes 175-178), essai en compte Windows standard encore à faire ;
**à nettoyer sur accord** : bases `pharmacie_jetable_p2_20261127` et `pharmacie_jetable_paquet_20261128`, API d'essai, poste et dossiers
d'essai (RAF lignes 51 et 182-183).

### 10.2 Ce qui peut être fait sans aucun achat

| N° | Travail | Gain | Fichiers à toucher | Condition |
|---|---|---|---|---|
| **S1** | **Finir les essais P2** du § 9.8 (« Non fait ») sur une livraison obfusquée, procédure du § 9.6 ; puis mesurer NecroBit et l'anti-modification sur les seules parties sensibles (offre, preuve des postes, règles fiscales) | Livrer obfusqué sans surprise | Aucun en principe ; si un défaut apparaît : le fichier source fautif et `scripts/mep/obfusquer_livraison.ps1` (réglage) ; résultat noté ici (§ 9.8) | Base jetable ; central relié pour la synchronisation |
| **S2** | **Manifeste de livraison signé par l'éditeur** : à la fabrication, empreinte SHA-256 de chaque fichier livré (`Api`, `Poste`, `scripts`) dans un manifeste signé par une **paire de clés dédiée aux livraisons**, distincte de celle de l'offre (Q2, décision du 2026-11-29 ; outil `Pharma.Editeur`) ; vérifié **avant installation** par un script livré et **au démarrage de l'API** (refus de démarrer dès le départ, Q3 du 2026-11-29). Détecte tout fichier remplacé ou modifié, `.ps1` et `.sql` compris. Ne remplace pas Authenticode (Windows ne le reconnaît pas, pas d'effet sur SmartScreen) et un administrateur peut toujours modifier le contrôle lui-même : c'est un frein, pas une barrière. | Intégrité du paquet dès maintenant (meilleur gain cité au § 6 bis) | `src/Pharma.Editeur/Program.cs` (commande `signer-livraison`) ; `scripts/mep/creer_livraison.ps1` (manifeste après `nettoyer_livraison.ps1`, ligne 126, et avant le déplacement final, lignes 141-142) ; nouveau `scripts/mep/verifier_livraison.ps1` (livré : à ajouter à `$scriptsLivres`) ; contrôle au démarrage : nouvelle classe dans `src/Pharma.Infrastructure` (ex. `Livraison/ControleLivraison.cs`) appelée depuis `src/Pharma.Api/Program.cs` ; clé publique `CleLivraison` (`src/Pharma.Application/Livraison/ManifesteLivraison.cs`), distincte de `CleEditeur` (`src/Pharma.Application/Offre/ActivationOffre.cs:211-216`) ; `scripts/creer_paquet_essai.ps1` ; tests `ScriptsLivraisonTests` + tests du contrôle ; `docs/manuel-mep.md`, `docs/mise-en-production.md`, `docs/regles-metier.md`, `docs/fonctionnalites.md` | Décision Q1 et Q2 ci-dessous ; aucune clé d'essai dans les sources (seulement la clé publique réelle, générée par le titulaire) |
| **S3** | **Chaîne de signature Authenticode prête** : script commun `signer_livraison.ps1` (signe `.exe`, nos `.dll` et `.ps1` **après** nettoyage et obfuscation, avec horodatage ; contrôle `Get-AuthenticodeSignature` de chaque fichier ; refus de livrer un fichier non signé, sauf `-SansSignature` avec avertissement, comme `-SansObfuscation`), essayé avec un **certificat de test auto-signé** créé sur le PC des sources, jamais livré (la livraison est refusée si le signataire n'est pas le certificat réel, sauf option d'essai). Outil : `Set-AuthenticodeSignature` de PowerShell (inclus dans Windows), ou `signtool.exe` (SDK Windows, gratuit, à installer). | Le jour de l'achat, il ne reste qu'à brancher le certificat | Nouveau `scripts/mep/signer_livraison.ps1` (non livré, à classer dans `ScriptsLivraisonTests`) ; `scripts/mep/creer_livraison.ps1` (appel juste avant le déplacement final, lignes 141-142 : `nettoyer_livraison.ps1` réécrit les `.ps1`, la signature doit venir après) ; `scripts/creer_paquet_essai.ps1` ; `tests/Pharma.Architecture.Tests/ScriptsLivraisonTests.cs` ; `docs/manuel-mep.md`, `docs/mise-en-production.md` | Compatibilité de `Set-AuthenticodeSignature` avec le support du futur certificat (jeton USB ou signature en ligne) **[À VÉRIFIER auprès du fournisseur choisi]** |
| **S4** | **Contrôle Authenticode au démarrage de l'API** (refus si un de ses fichiers n'est pas signé par l'éditeur attendu), écrit et testé avec le certificat de test, **désactivé** tant que l'empreinte du certificat réel n'est pas connue | Lot P3 prêt côté code | `src/Pharma.Infrastructure` (nouvelle classe de contrôle), `src/Pharma.Api/Program.cs`, réglage de l'éditeur attendu, tests | Redondant avec S2 si S2 est fait : à faire seulement si le titulaire veut les deux |
| **S5** | **P4-0, essai de faisabilité** (§ 6.1) : installer les outils C++, publier l'API en natif dans un dossier temporaire, essayer PDF, connexion, e-mail, reprise ODBC | Décider P4 sur des faits | Aucun fichier du dépôt | Outils C++ installés (licence à vérifier) ; « go P4-0 » |
| **S6** | **Inventaire des règles SQL sensibles** (lot P5 éventuel, § 6 bis) : liste des fonctions SQL livrées qui portent une règle de valeur, à déplacer en C# obfusqué | Prépare le seul vrai gain sur le SQL | Aucun (document) | — |

**Ordre conseillé** : S1 (avant toute livraison obfusquée réelle), puis S2 (gain immédiat sur l'intégrité), puis S3 ; S5 en parallèle si
les outils C++ sont acceptés ; S4 seulement après le choix du certificat.

### 10.3 Questions au titulaire

| N° | Question | Proposition |
|---|---|---|
| Q1 | Manifeste signé (S2) : le faire maintenant, sans attendre le certificat ? | Oui. |
| Q2 | Clé du manifeste : la **clé principale de l'éditeur** (celle des codes d'offre, avec un contexte de signature distinct) ou une **nouvelle paire** dédiée aux livraisons (à générer par vous, comme la clé de l'offre) ? | Nouvelle paire dédiée (une fuite de l'une n'atteint pas l'autre). |
| Q3 | Au démarrage, manifeste absent ou fichier modifié : journal et alerte seulement, ou refus de démarrer ? | Journal et alerte pendant une version, puis refus. |
| Q4 | Certificat de signature de code : fournisseur, type (OV ou EV) et support (jeton USB ou signature en ligne) choisis ? Accès et paiement depuis l'Algérie vérifiés ? | À choisir ; S3 est prêt pour les deux supports si l'outil le permet. |
| Q5 | Installation des outils C++ de Visual Studio sur le PC des sources pour P4-0 : accord (et licence compatible avec la société) ? | Oui, si la licence le permet. |
| Q6 | Liste des scripts livrés : confirmer les 20 scripts actuels (3 ajoutés depuis P1 bis) et corriger « 17 » dans le RAF et `fonctionnalites.md` ? | Oui. |

### 10.4 Lot S2 fait le 2026-11-29 : manifeste de livraison signé, refus de démarrer, sortie de secours

**Décisions du titulaire (2026-11-29)** : S2 à faire maintenant, avec une **nouvelle paire de clés de l'éditeur**, distincte de celle des
codes d'offre (Q1 et Q2) ; si un fichier livré (DLL, exe, script) est modifié, **refus de démarrer** avec un message clair et une trace au
journal (Q3, sans période « journal seul »), au démarrage de l'API **et** à l'installation.

**Ce qui est fait (code et scripts écrits et essayés ; installation réelle chez un client non essayée)**

| Élément | Rôle | Fichier |
|---|---|---|
| Manifeste | `manifeste-livraison.json` : SHA-256 et taille de chaque fichier livré (`Api`, `Poste`, `scripts`, dont le runtime .NET inclus) ; `manifeste-livraison.sig` : signature ECDSA P-256 / SHA-256 du fichier tel quel (base64) | `src/Pharma.Application/Livraison/ManifesteLivraison.cs` |
| Clé publique | `CleLivraison.PrincipaleBase64` et `SecoursBase64` (même mécanisme que `CleEditeur`, **paire distincte**). **Vides tant que le titulaire n'a pas généré sa paire** : aucune livraison réelle ne peut être fabriquée avant | même fichier |
| Contrôle | chaque fichier des dossiers contrôlés : présent, même taille, même empreinte ; un programme ou script (`.dll`, `.exe`, `.ps1`, `.cmd`…) **absent du manifeste** est refusé ; les configurations écrites sur le PC (`appsettings.Https.json`, `appsettings.Production.json`) ne sont pas contrôlées | `src/Pharma.Application/Livraison/ControleLivraison.cs` |
| Démarrage de l'API | avant toute autre commande : refus de démarrer (code 1, message, ligne `CRI` au journal `Pharma.Livraison` : détail des fichiers, jamais de clé ni de chemin de clé) ; si le contrôle réussit, droits posés sur `Api` et `Poste` (lecture et exécution pour les utilisateurs) et sur `scripts` (fermé aux utilisateurs : SYSTEM et Administrateurs en contrôle total, compte du service en lecture et exécution ; § 10.8) | `src/Pharma.Api/Securite/ControleLivraisonDemarrage.cs`, `src/Pharma.Outils/DroitsLivraison.cs`, `Program.cs` |
| Outil de l'éditeur | `Pharma.Editeur signer-livraison --cle <pem> --dossier <livraison> [--essai]` et `verifier-livraison --dossier <livraison> [--cle-publique <base64>]` | `src/Pharma.Editeur/Program.cs` |
| Fabrication | `creer_livraison.ps1 -ClePrivee <chemin de la clé privée>` : clé et mot de passe (demandé, ou `PHARMA_EDITEUR_MDP`) jamais écrits ; la clé publique de la clé donnée doit être celle de `CleLivraison` (sinon refus) ; manifeste relu par **deux implémentations** (C# et PowerShell) avant que la livraison ne soit rendue | `scripts/mep/creer_livraison.ps1`, `scripts/mep/proteger_livraison.ps1` |
| Garde des scripts | `garde_script.ps1` (livré) : contrôle la signature du manifeste (clé publique écrite dans le script **à la fabrication**), puis l'empreinte du script appelant et de la garde ; ajouté en tête de chaque script livré (après son bloc `param`) par la fabrication, jamais dans le dépôt | `scripts/garde_script.ps1` |
| Contrôle à l'installation | `verifier_livraison.ps1 -Racine <livraison>` (livré) : tous les fichiers de `Api`, `Poste` et `scripts` ; `-Proteger` pose la lecture seule (PowerShell en administrateur) ; `creer_base_officine.ps1` et `mettre_a_jour_base_officine.ps1` contrôlent aussi `Api` (ils lisent ses scripts SQL) | `scripts/verifier_livraison.ps1` |

**Où se trouve le manifeste** : à la racine de la livraison, à côté de `Api`, `Poste` et `scripts` ; sur le PC serveur, dans
`C:\Program Files\Tracodex` (le dossier parent de `Api`). Au démarrage, l'API contrôle son propre dossier et `scripts` s'il est à côté ;
`Poste` est contrôlé à l'installation par `verifier_livraison.ps1` (le poste n'a pas de contrôle à son démarrage : **non fait**).
**Droits** (§ 10.8) : `Api` et `Poste` en lecture et exécution pour les utilisateurs ; `scripts` fermé aux utilisateurs (SYSTEM et administrateurs
en contrôle total, compte du service en lecture et exécution). Posés par l'API à chaque démarrage (`Api`, `scripts`) et par `verifier_livraison.ps1 -Proteger` (les trois dossiers).

**Pas de réglage local** : l'API de développement n'a aucun contrôle ; seule la publication de `creer_livraison.ps1` (`-p:ControleLivraison=true`) pose
la métadonnée d'assembly qui l'active ; aucun réglage de configuration ni variable d'environnement ne le désactive (test d'architecture).

**Essai** : `-CleEssai` avec une clé de test générée à part (`Pharma.Editeur generer-cle --dossier <dossier jetable>`) : la livraison est marquée
« essai » (manifeste et avertissement à chaque script), reconnaît cette seule clé de test (métadonnée `ClePubliqueEssai`) et **ne se livre jamais**.
Aucune clé d'essai n'est dans les sources.

**Générer la paire de l'éditeur (titulaire, une fois)** :
```powershell
dotnet run --project src\Pharma.Editeur -c Release -- generer-cle --dossier E:\cles\livraison            # hors dépôt, mot de passe de 12 caractères au moins
```
Copier `cle-editeur.pem` sur une clé USB rangée à part, écrire la clé publique affichée dans `CleLivraison.PrincipaleBase64`, recompiler. Une
seconde paire (autre dossier, autre mot de passe, rangée ailleurs) va dans `SecoursBase64`.

**Sortie de secours de l'éditeur (jamais un réglage local)**
1. **Un fichier livré doit changer** (correctif urgent, fichier abîmé) : l'éditeur fabrique et signe une nouvelle livraison (`creer_livraison.ps1`) ou, pour un
   seul fichier validé, remplace le fichier sur une copie de la livraison puis relance `Pharma.Editeur signer-livraison --cle <cle> --dossier <livraison>` ;
   il fournit au client **le fichier et les deux fichiers de manifeste** ; le technicien les copie, puis lance `verifier_livraison.ps1`.
2. **Livraison refusée par erreur** : réinstaller la livraison d'origine (clé USB), puis `verifier_livraison.ps1`.
3. **Clé privée perdue ou volée** : la clé de secours (`SecoursBase64`) signe ; si les deux sont perdues, nouvelle paire, nouvelle version du programme
   et **nouvelle livraison complète** (les clés publiques sont dans le programme).
Un administrateur du PC qui remplacerait lui-même `Tracodex.Api.dll` par une version sans contrôle n'est pas arrêté : **c'est un frein, pas une
barrière** ; la signature Authenticode (S3) et `AllSigned` (§ 10.5) réduisent ce risque.

**Tests** : `tests/Pharma.Application.Tests/LivraisonSigneeTests.cs` (manifeste, DLL ou script modifié, fichier supprimé ou ajouté, manifeste
refait ou signé par une autre clé, clé publique absente) ; `tests/Pharma.Architecture.Tests/LivraisonSigneeTests.cs` (garde ajoutée aux 20 scripts
livrés, scripts qui s'exécutent puis refusent, manifeste écrit par C# relu par PowerShell, signature Authenticode d'essai, aucun réglage de contournement,
aucune clé privée dans le dépôt). **Essai réel** (livraison complète fabriquée sans obfuscation, clé et certificat de test) : 1 067 fichiers au manifeste ;
`Tracodex.Api.exe` démarre intact (« 612 fichier(s) conformes ») puis **refuse** après modification d'un fichier de configuration livré, avec la ligne au
journal ; un script livré s'exécute avec sa garde. **Non vérifié** : installation réelle sur un PC serveur, service Windows, droits en lecture seule sur
`C:\Program Files`, mise à jour d'une officine déjà installée, livraison obfusquée (le contrôle porte sur les fichiers finaux ; l'outil d'obfuscation n'a pas été lancé).

### 10.5 Lot S3 préparé le 2026-11-29 : chaîne Authenticode

- `scripts/mep/signer_livraison.ps1` (non livré) : signe avec `Set-AuthenticodeSignature` les `.exe`, nos `.dll` (`Pharma.*`) et tous les `.ps1`
  **après** le nettoyage, l'obfuscation et la garde, **avant** le manifeste (qui scelle les octets finaux, signature comprise) ; contrôle chaque fichier
  avec `Get-AuthenticodeSignature` (signataire attendu, statut `Valid` pour un certificat réel) ; certificat réel : `-Certificat <empreinte>` avec
  `-Horodatage <serveur>` obligatoire. Appelé par `creer_livraison.ps1 -Certificat …` et `creer_paquet_essai.ps1`.
- **Essayé avec un certificat de test** auto-signé (`-CertificatEssai`), créé pour l'occasion dans le magasin de l'utilisateur et supprimé ensuite, jamais livré :
  33 fichiers signés et contrôlés (essai réel de fabrication) ; le test d'architecture signe un script jetable. Windows ne reconnaît pas ce certificat : un script
  signé par lui est **refusé sous `AllSigned`** (constaté), ce qui prouve que la politique fonctionne.
- Sans certificat, la fabrication avertit : « programmes et scripts NON signés en Authenticode » ; seul le manifeste les protège.
- **`ExecutionPolicy AllSigned` (pour plus tard)** : une fois le certificat réel acheté, installer son certificat public comme « éditeur approuvé » sur les PC
  (`Import-Certificate -CertStoreLocation Cert:\LocalMachine\TrustedPublisher`), puis `Set-ExecutionPolicy AllSigned -Scope LocalMachine`. Tout script non signé
  ou modifié depuis sa signature est alors refusé par Windows lui-même, en plus de la garde. À essayer avant de le généraliser (les scripts appelés par des tâches
  planifiées doivent tous être signés).
- Compatibilité de `Set-AuthenticodeSignature` avec un jeton USB ou une signature en ligne : **à vérifier auprès du fournisseur** (Q4, choix du certificat toujours ouvert).
  `signtool.exe` (SDK Windows) reste possible : il se branche dans `signer_livraison.ps1`.

### 10.6 Inventaire des scripts (Q6, 2026-11-29)

« Nécessaire » : indispensable chez un client ou pour fabriquer sa livraison. Rien n'est retiré d'office ; les retraits sont **proposés**.
Protection des scripts livrés (tous) : listés dans `$scriptsLivres`, inclus dans le manifeste signé, garde en tête (refus d'exécution si modifiés),
lecture seule pour les utilisateurs (`verifier_livraison.ps1 -Proteger`), signature Authenticode quand le certificat existera, `AllSigned` documenté.

| Script | Rôle | Nécessaire ? | Protection |
|---|---|---|---|
| `scripts\certificat_https.ps1` | HTTPS de l'API sur le réseau de la pharmacie | Oui (A23) | livré, manifeste, garde |
| `scripts\sauvegarde_pharmacie.ps1` | sauvegarde planifiée de secours | Dépannage seulement (la sauvegarde normale est faite par l'application) : **à retirer ?** | livré, manifeste, garde |
| `scripts\restaurer_pharmacie.ps1` | restauration de la base et de la GED | Oui (sinistre) | livré, manifeste, garde |
| `scripts\basculer-pc-secours.ps1` | remise en service sur le PC de secours | Seulement si l'officine a un PC de secours | livré, manifeste, garde |
| `scripts\garde_script.ps1` | garde commune (S2) | Oui | livré, manifeste, se contrôle lui-même |
| `scripts\verifier_livraison.ps1` | contrôle de la livraison avant et après installation (S2) | Oui | livré, manifeste, garde |
| `scripts\mep\creer_base_officine.ps1` | base neuve d'officine | Oui (installation) | livré, manifeste, garde, contrôle de `Api` |
| `scripts\mep\mettre_a_jour_base_officine.ps1` | mise à jour de la base | Oui | livré, manifeste, garde, contrôle de `Api` |
| `scripts\mep\outils_mep.ps1` | fonctions communes (serveur central seulement depuis le 2026-11-29) | Non en officine | non livré (la logique officine est dans l'outil compilé, § 10.8) |
| `scripts\mep\creer_dossier_journaux.ps1` | dossier `C:\Logs\Tracodex` et ses droits | Facultatif pour le fonctionnement, utile à la sécurité des journaux | livré, manifeste, garde |
| `scripts\mep\passer-api-compte-service.ps1` | API sous un compte de service virtuel | Facultatif (renforce la sécurité) | livré, manifeste, garde |
| `scripts\mep\migrer-secrets-serveur.ps1` | clés et chaîne de connexion des variables d'environnement vers le fichier protégé | **Inutile sur une installation neuve** (`--definir-secret`) ; utile seulement pour les officines déjà installées : **à retirer** quand plus aucune ne l'est | livré, manifeste, garde |
| `scripts\second-serveur\*.ps1` (9 : `preparer-principal`, `initialiser-second-serveur`, `ouvrir-port-base`, `partager-ged`, `autoriser-lecture-copie-ged`, `copier-ged`, `verifier-second-serveur`, `basculer-second-serveur`, `remettre-en-second`) | installation, surveillance et bascule du 2e serveur | **Seulement si l'officine a un 2e serveur** : à ne livrer qu'à celles-là ? | livrés, manifeste, garde |
| `scripts\mep\creer_livraison.ps1`, `nettoyer_livraison.ps1`, `obfusquer_livraison.ps1`, `garde_livraison.ps1`, `proteger_livraison.ps1`, `signer_livraison.ps1`, `NettoyageSql.cs` | fabrication de la livraison (PC des sources) | Oui, **jamais livrés** | non livrés (aucune garde : ils ne sortent pas du PC des sources) |
| `scripts\creer_paquet_essai.ps1` | paquet d'essai remis à un pharmacien | Oui, jamais livré en officine | non livré |
| `scripts\paquet\installer.ps1` | installation du paquet d'essai | Oui (essai) | dans le paquet : manifeste, garde, contrôle de `api` et `database` |
| `scripts\paquet\demarrer.cmd`, `autoriser_poste.cmd`, `LISEZMOI.txt` | lancement du paquet d'essai | Oui (essai) | manifeste signé seulement (un `.cmd` ne peut pas se contrôler lui-même) |
| `scripts\initialiser_base_locale.ps1`, `scripts\dev\*.ps1` (2) | développement | Oui, jamais livrés | non livrés |
| `database\init\cloud\00_creer_base_centrale.ps1` | base du serveur central | Oui, jamais en officine | non livré |

Constat : le paquet d'essai embarque les 9 scripts du 2e serveur et `basculer-pc-secours.ps1`, inutiles à un pharmacien qui essaie : **à retirer du paquet ?**
**Nombre de scripts livrés en officine : 23** (liste `$scriptsLivres` de `creer_livraison.ps1`, 23 entrées : les 20 constatées le 2026-11-29, plus `ouvrir-intervention.ps1`, `fermer-intervention.ps1` et `verifier-administrateurs.ps1` du 2026-12-13). `outils_mep.ps1` et `second-serveur\commun.ps1` ne sont pas livrés (leur logique est dans l'outil, § 10.8).

### 10.7 Décisions du titulaire du 2026-11-29

| Question | Décision |
|---|---|
| Q1 manifeste signé maintenant | **Oui** (S2 fait, § 10.4) |
| Q2 clé | **Nouvelle paire dédiée aux livraisons**, clé privée jamais dans le dépôt |
| Q3 fichier modifié au démarrage | **Refus de démarrer**, message clair, trace au journal ; sortie de secours = nouveau manifeste signé par l'éditeur |
| Q5 outils C++ / compilation native | **Refus : « API autonome seulement : pas de compilation native, l'obfuscation suffit »**. **P4 (NativeAOT) abandonné** ; les outils C++ ne sont pas nécessaires. L'API **et** le poste sont livrés **autonomes** (runtime .NET inclus, rien à installer chez le client) et **obfusqués** (P2) |
| Q6 scripts | Inventaire fait (§ 10.6) ; protection identique aux DLL ; retraits **proposés**, non faits |

**Constat (2026-11-29)** : `creer_livraison.ps1` et `creer_paquet_essai.ps1` publient déjà l'API et le poste avec `-r win-x64 --self-contained true` ; rien à corriger. Le
manifeste signé couvre tous les fichiers publiés, **runtime .NET compris** (612 fichiers pour l'API et `scripts` dans l'essai réel). Le test d'architecture vérifie ces deux options.

### 10.7 bis Clés de l'éditeur pour les codes d'offre : contrôle à la fabrication (décision du titulaire du 2026-12-12)

`creer_livraison.ps1` appelle `Assert-CleEditeurOffre` (`proteger_livraison.ps1`) avant toute publication, quelles que soient les options
(`-SansManifeste`, `-CleEssai`) : si `CleEditeur.PrincipaleBase64` et `CleEditeur.SecoursBase64` sont vides dans
`src/Pharma.Application/Offre/ActivationOffre.cs`, la fabrication s'arrête. Sans ces clés, le code d'offre obligatoire serait inactif (essai
et lecture seule désactivés). Aucune clé d'essai dans les sources.

**Dossier `Api` installé (point 3 de la décision du 2026-12-12) : FERMÉ (recommandation appliquée le 2026-12-13, lot « export »).** Constat de départ : la tâche
planifiée « copier-ged » tourne chaque minute sous le compte local `PharmaGedCopie` (sans groupe ni droit d'administrateur) et lance
`Api\Tracodex.Api.exe outil copier-ged` (`src/Pharma.Outils/CopierGed.cs`) ; fermer `Api` sans règle explicite l'aurait cassée. Désormais
`DroitsLivraison.Api(compteService)` (`src/Pharma.Outils/DroitsLivraison.cs`, posé par `verifier_livraison.ps1 -Proteger` et par l'API à son démarrage quand elle tourne en service) donne :
SYSTEM et Administrateurs en contrôle total, compte du service de l'API en lecture et exécution, **compte `PharmaGedCopie` en lecture et exécution** (règle facultative : ignorée si ce compte
n'existe pas sur ce PC, car il n'existe que sur un 2e serveur), et **rien** à Utilisateurs, Utilisateurs authentifiés ni Tout le monde ; l'héritage est coupé. `Poste` reste en lecture et exécution pour les utilisateurs
(`DroitsLivraison.Programmes()`). Autres usages du dossier `Api` par un compte non administrateur, recherchés dans le code et les procédures :
- **le service de l'API** (compte virtuel `NT SERVICE\Tracodex API`) : couvert. `passer-api-compte-service.ps1` lui donne lui-même la lecture et l'exécution sur `Api` avant le changement de compte (sinon le service ne redémarrerait plus) ;
- **la tâche « copier-ged »** : couverte. `copier-ged.ps1 -Installer` donne aussi la lecture et l'exécution au compte choisi sur le dossier de l'outil ; si ce compte n'est pas `PharmaGedCopie`, le droit sera retiré au prochain contrôle (avertissement affiché : garder le nom `PharmaGedCopie`) ;
- **les postes de caisse** : ils appellent l'API par le réseau (HTTPS), ils ne lisent pas le dossier `Api` du serveur ; leur dossier est `Poste` (inchangé) ;
- **la sauvegarde planifiée de dépannage** (`sauvegarde_pharmacie.ps1`) : le compte de sa tâche n'est pas décrit dans la documentation ; elle lit déjà `scripts`, fermé aux utilisateurs, donc ce compte est déjà administrateur, système ou compte du service : sans changement. **[À CONFIRMER sur le PC réel]** ;
- **les commandes `Tracodex.Api.exe --…` lancées à la main** (empreinte du serveur, super admin, postes, clés) : elles lisent le fichier des secrets, réservé au système, aux administrateurs et au compte du service : elles se lançaient déjà en administrateur ;
- **la tâche de fermeture d'une intervention** (F9 de mise-en-production.md) : compte SYSTEM, couvert.
Non constaté, à vérifier à l'essai réel : un antivirus, une sauvegarde de fichiers ou un outil de supervision qui lirait `Api` sous un autre compte (aucun n'est décrit dans le dépôt).

### 10.8 Scripts illisibles : la logique dans un outil compilé et obfusqué (décision du titulaire du 2026-11-29)

**But** : un employé ou un curieux qui ouvre le dossier `scripts` ne doit pas pouvoir lire la logique d'installation et d'exploitation. Le manifeste signé continue
d'empêcher toute modification.

**Choix : des commandes dans `Tracodex.Api.exe` (projet `src/Pharma.Outils`, bibliothèque référencée par l'API), pas un second exécutable.** Raisons : l'API est déjà
publiée autonome, **obfusquée**, couverte par le manifeste signé et contrôlée au démarrage ; un second exécutable autonome aurait doublé le runtime livré (environ 70 Mo),
ajouté un dossier à installer, à protéger et à signer, et un point de plus à oublier dans la liste d'obfuscation. `Pharma.Outils.dll` est dans `$assemblysObfusques`
(`Api\Pharma.Outils.dll`, vérifié par `ScriptsLivraisonTests`) et dans le manifeste avec le reste de `Api`. Appel : `Tracodex.Api.exe outil <commande> [--Paramètre valeur…]`,
traité **avant** le démarrage du serveur web (`Program.cs`).

**Scripts livrés** : le `.ps1` garde son aide (`.SYNOPSIS`…), son bloc `param` (mêmes noms, mêmes valeurs par défaut affichées, mêmes contrôles `ValidateSet`/`Mandatory`)
et **une seule ligne d'appel** : `. garde_script.ps1; & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil '<commande>' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE`.
La garde du manifeste est ajoutée avant cette ligne par la fabrication, comme pour les autres scripts. Aucune procédure de mise en production ne change. Hors livraison
(PC de développement, clé de livraison non écrite), `Get-OutilTracodex` retrouve l'exécutable compilé du dépôt (`src\Pharma.Api\bin`).

| Script livré | Commande de l'outil (`Tracodex.Api.exe outil <commande>`) | Code |
|---|---|---|
| `mep\creer_base_officine.ps1` | `creer_base_officine` | `src/Pharma.Outils/CreerBaseOfficine.cs` |
| `mep\mettre_a_jour_base_officine.ps1` | `mettre_a_jour_base_officine` | `src/Pharma.Outils/MettreAJourBaseOfficine.cs` |
| `sauvegarde_pharmacie.ps1` | `sauvegarde_pharmacie` | `src/Pharma.Outils/CommandesSauvegarde.cs` |
| `restaurer_pharmacie.ps1` | `restaurer_pharmacie` | `src/Pharma.Outils/CommandesSauvegarde.cs` |
| `mep\migrer-secrets-serveur.ps1` | `migrer-secrets-serveur` | `src/Pharma.Outils/CommandesSysteme.cs` |
| `mep\passer-api-compte-service.ps1` | `passer-api-compte-service` | `src/Pharma.Outils/PasserApiCompteService.cs` |
| `mep\creer_dossier_journaux.ps1` | `creer_dossier_journaux` | `src/Pharma.Outils/CommandesSysteme.cs` |
| `basculer-pc-secours.ps1` | `basculer-pc-secours` | `src/Pharma.Outils/BasculerPcSecours.cs` |
| `verifier_livraison.ps1 -Proteger` (le contrôle du manifeste reste dans la garde) | `droits_livraison` | `src/Pharma.Outils/VerifierLivraison.cs`, `DroitsLivraison.cs` |
| `certificat_https.ps1` | `certificat_https` | `src/Pharma.Outils/CertificatHttps.cs`, `FabriqueCertificats.cs` |
| `second-serveur\preparer-principal.ps1` | `preparer-principal` | `src/Pharma.Outils/PreparerPrincipal.cs` |
| `second-serveur\ouvrir-port-base.ps1` | `ouvrir-port-base` | `src/Pharma.Outils/OuvrirPortBase.cs`, `PareFeuCommun.cs` |
| `second-serveur\initialiser-second-serveur.ps1` | `initialiser-second-serveur` | `src/Pharma.Outils/InitialiserSecondServeur.cs` |
| `second-serveur\basculer-second-serveur.ps1` | `basculer-second-serveur` | `src/Pharma.Outils/BasculerSecondServeur.cs` |
| `second-serveur\remettre-en-second.ps1` | `remettre-en-second` | `src/Pharma.Outils/RemettreEnSecond.cs` |
| `second-serveur\verifier-second-serveur.ps1` | `verifier-second-serveur` | `src/Pharma.Outils/VerifierSecondServeur.cs` |
| `second-serveur\partager-ged.ps1` | `partager-ged` | `src/Pharma.Outils/PartagerGed.cs`, `PareFeuCommun.cs` |
| `second-serveur\copier-ged.ps1` | `copier-ged` | `src/Pharma.Outils/CopierGed.cs` |
| `second-serveur\autoriser-lecture-copie-ged.ps1` | `autoriser-lecture-copie-ged` | `src/Pharma.Outils/AutoriserLectureCopieGed.cs` |
| `mep\ouvrir-intervention.ps1` | `ouvrir-intervention` | `src/Pharma.Outils/Intervention.cs`, `InterventionRegles.cs`, `InterventionWindows.cs` |
| `mep\fermer-intervention.ps1` | `fermer-intervention` | `src/Pharma.Outils/Intervention.cs`, `InterventionRegles.cs` |
| `mep\verifier-administrateurs.ps1` | `verifier-administrateurs` | `src/Pharma.Outils/Intervention.cs` |

**Nom d'application PostgreSQL des outils (2026-12-13).** Toute connexion à PostgreSQL ouverte par l'outil (`psql`, `pg_dump`, `pg_restore`, `pg_basebackup`) porte le nom d'application
`Tracodex.Outil.<commande>` (variable `PGAPPNAME`, posée par `LanceurNommeApplication`, `src/Pharma.Outils/Processus.cs`, autour de chaque commande ; un nom déjà donné par la commande n'est jamais écrasé). L'API s'en sert
pour ne pas lever d'alerte urgente sur ces sessions (colonne `outil_tracodex` de `connexion_base_externe`, script 241) ; elle les journalise quand même. Ce nom n'est pas un secret : un tiers peut l'imiter, d'où la journalisation.

**Intervention d'un tiers sur le PC serveur (2026-12-13).** L'API tourne sous un compte de service sans droit d'administrateur : elle ne crée aucun compte Windows. Le faire depuis l'API par une tâche SYSTEM créerait un chemin
d'élévation (API → administrateur local) : une faille de l'API deviendrait une prise de contrôle du PC, ce qui baisserait la sécurité actuelle. **Non codé.** Compensation : les commandes `ouvrir-intervention`, `fermer-intervention` et
`verifier-administrateurs` de l'outil, lancées par l'administrateur du PC dans une invite ouverte en administrateur (procédure F9 de mise-en-production.md). Le compte `TracodexIntervention` (nom fixe) expire tout seul, son mot de passe aléatoire
n'est affiché qu'une fois, l'audit Windows (sessions, lecture du dossier des données PostgreSQL) est activé puis remis comme avant, et un rapport est écrit dans `intervention_technique` et mis en file pour le titulaire. Durée de 1 à 72 heures
(4 par défaut). La tâche SYSTEM de secours qui ferme à l'échéance est créée par l'administrateur à l'ouverture, avec un seul programme et des arguments fixes (`outil fermer-intervention --Automatique`) : ni l'API ni un employé ne peut la modifier
sans être administrateur.

Restent en PowerShell lisible (liste fermée, contrôlée par `ScriptsLivraisonTests.RestentEnPowerShell`) : **seulement** `garde_script.ps1` et le contrôle de
`verifier_livraison.ps1` (la garde du manifeste doit s'exécuter avant tout et ne peut pas dépendre de l'outil qu'elle protège). Depuis la conversion du 2026-11-29 (suite),
`certificat_https.ps1` et les 9 scripts de `second-serveur\` sont eux aussi une ligne d'appel (`second-serveur\commun.ps1` n'existe plus : ses fonctions sont dans
`src/Pharma.Outils/SecondServeurCommun.cs`, classe `OutilsSecondServeur`, et `PsqlSecond`). Mêmes paramètres, mêmes valeurs par défaut, mêmes sorties et mêmes codes de retour
(`copier-ged` : 0, 1 ou 2) ; `-WhatIf` est transmis (`certificat_https`, `ouvrir-port-base`, `partager-ged`), `-Essai` aux autres, `-Confirm` demande une confirmation avant chaque action.

**Appels de Windows de ces commandes** (hors programmes externes) : isolés derrière des interfaces simulables (`src/Pharma.Outils/Plateforme.cs`), jamais une chaîne de commande.

| Besoin | Moyen | Remplace |
|---|---|---|
| Règles du pare-feu (lire, créer, supprimer) | interface COM `HNetCfg.FwPolicy2` (indépendante de la langue de Windows) | `New-NetFirewallRule`, `Get-NetFirewallRule`, `Remove-NetFirewallRule` |
| Tâche planifiée de la copie de la GED | interface COM `Schedule.Service` (le mot de passe du compte n'est gardé que par le Planificateur de tâches) | `Register-ScheduledTask` |
| Compte local dédié (sans groupe) | `NetUserAdd` (netapi32) ; mot de passe en mémoire seulement | `New-LocalUser` |
| Partage SMB en lecture seule | `NetShareAdd` niveau 502 avec descripteur de sécurité à une seule entrée (lecture, ce compte), puis `NetShareSetInfo` 1005 (chiffrement SMB exigé, énumération selon les droits, pas de cache hors ligne) ; contrôle des droits par `NetShareGetInfo` | `New-SmbShare`, `Get-SmbShareAccess` |
| Certificats (autorité, certificat du PC, magasin, PFX) | API .NET `CertificateRequest`, `X509Store`, `X509CertificateLoader` ; clé importée non exportable | fonctions `New-CertificatAutorite`, `Add-AuMagasin`… |
| Droits NTFS, services, copie | `icacls.exe`, `sc.exe`, `robocopy.exe`, `pg_basebackup.exe` par `ArgumentList` | idem, en chaîne |
| Clé de scellement importée (`--importer-cle`) | `Tracodex.Api.exe --importer-cle` lancé en mode **interactif** (il garde la console : le titulaire tape son mot de passe) | idem |

**Tâche de copie de la GED** : elle relance `Tracodex.Api.exe outil copier-ged …` (chemin : l'exécutable en cours) et non plus `powershell.exe -File copier-ged.ps1`. Raison : le dossier
`scripts` n'est plus lisible que par les administrateurs et le service, alors que la tâche tourne sous un compte local sans droit ; `Api\` reste lisible et exécutable par tous.
La ligne de la tâche est une chaîne imposée par le Planificateur : les valeurs y sont entre guillemets et un guillemet dans une valeur est refusé ; elle ne porte jamais de mot de passe.

**Écarts de comportement à valider** (corrigés ou précisés pendant la conversion) :
- `certificat_https -Importer` : l'avertissement « ni le nom ni aucune adresse de ce PC ne figure dans le certificat » ne pouvait jamais se déclencher (la boucle locale 127.0.0.1 est toujours
  dans le certificat et comptait comme adresse de ce PC) ; la boucle locale ne compte plus.
- `copier-ged` : le journal temporaire de robocopy est écrit en Unicode (`/UNILOG`) et non dans la page de code ANSI ; la confirmation du mot de passe d'un nouveau compte (`partager-ged`,
  `copier-ged -Installer`) distingue les majuscules (PowerShell `-ne` ne les distinguait pas).
- Ces scripts n'écrivent plus de signature UTF-8 (BOM) dans `appsettings.Https.json` ; l'API lit les deux.
- `-Confirm` : confirmation O/N de l'outil à la place de celle de PowerShell.

**Appels externes** (`psql`, `pg_dump`, `pg_restore`, `sc.exe`, `icacls`, `robocopy`) : par `System.Diagnostics.Process` avec `ArgumentList`, **jamais une chaîne de commande assemblée**
(test `ScriptsLivraisonTests`). Un mot de passe PostgreSQL est saisi sans écho, gardé en mémoire et transmis par la variable `PGPASSWORD` du **processus enfant** seulement ;
jamais sur la ligne de commande, jamais dans la sortie ni le journal. Les requêtes SQL ne reçoivent aucune valeur collée (variables psql). Journal des passages :
`C:\Logs\Tracodex\Scripts\outils.log` (nom de la commande, début, fin, code ; **aucun paramètre**) ; les refus de livraison vont toujours dans `controle-livraison.log`.

**Droits du dossier `scripts` installé** : **SYSTEM et Administrateurs** (contrôle total : une mise à jour doit pouvoir remplacer les fichiers) et **le compte du service de
l'API** (lecture et exécution) ; **aucun accès** pour Utilisateurs, Utilisateurs authentifiés ni Tout le monde. Posés par `verifier_livraison.ps1 -Proteger`
(commande `droits_livraison` ; le compte du service est lu sur le service, ou donné par `-CompteService`) et **par l'API à chaque démarrage** (là où elle posait déjà la
lecture seule, `ControleLivraisonDemarrage`). `Api` et `Poste` gardent lecture et exécution pour les utilisateurs. Règle testée sans toucher au système :
`OutilsLivraisonTests` (`DroitsLivraison.Scripts`). **Écart à valider** : l'énoncé disait « lecture et exécution » aussi pour SYSTEM et les Administrateurs ; le contrôle total
est gardé pour eux (comme pour les autres dossiers livrés), faute de quoi la copie d'une mise à jour échouerait.

**Limites assumées** : un administrateur du PC reste maître de la machine ; l'obfuscation ralentit la lecture, elle ne la rend pas impossible. Seuls la garde et le contrôle du
manifeste restent lisibles (liste ci-dessus). **Non vérifié en réel** : exécution de chaque commande contre un vrai PostgreSQL, un vrai service Windows et de vrais droits
(essayée seulement avec des appels simulés et, pour la ligne d'appel PowerShell 5.1, sur `creer_dossier_journaux`, `creer_base_officine` et `migrer-secrets-serveur` en simulation ou en refus ;
pour la conversion du 2026-11-29 (suite) : `ouvrir-port-base -WhatIf`, `partager-ged -Essai`, `copier-ged -Installer -Essai` et `certificat_https -Importer -WhatIf`, qui ne font que lire).
**Jamais essayés en réel** : création d'une règle de pare-feu par COM, d'une tâche planifiée par COM, d'un compte local et d'un partage SMB par netapi32 (appartenance éventuelle du compte
au groupe « Utilisateurs » à contrôler, chiffrement SMB exigé), import dans le magasin de certificats de la machine, lecture d'un nom de service PostgreSQL et de son dossier de données par `sc.exe`,
`pg_basebackup`, `--importer-cle` interactif et exécution de la tâche sous le compte dédié (droit de lecture de `Api\` par ce compte).
