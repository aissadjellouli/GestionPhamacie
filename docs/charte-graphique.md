# Charte graphique du poste

Règle permanente : **tout écran, nouveau ou modifié, respecte cette charte.** On ne s'en écarte que sur demande explicite du
titulaire du projet, et l'écart est alors noté ici. Le modèle de référence est l'Administration : titre, sous-titre, panneaux
et notes explicatives discrètes.

Tout est défini dans `src/Pharma.Desktop/wwwroot/css/app.css`. Un écran ne redéfinit ni taille, ni couleur, ni police : il
utilise les classes ci-dessous. Pas de `style="font-size: …"`, `style="color: …"` ni `style="height: …"` dans un écran.

## Logo

**Logo Tracodex** (gélule verte et ambre, croissant et serpent blancs), adopté le 2026-11-18 à la place de la croix verte :
fichiers sources, couleurs, tailles minimales et règles dans [branding/logo.md](branding/logo.md). Dans le poste, l'icône seule
(`wwwroot/img/logo.svg`) est posée sur une vignette blanche arrondie de 40 px dans l'en-tête vert (`.logo`) et sans fond sur l'écran
de connexion (`.logo-connexion`, 64 px). Le logo n'est jamais redessiné, recoloré, déformé ni ombré, et son croissant n'est jamais
rouge. Depuis le 2026-11-18, le vert de l'interface est celui du logo (« Fonds » ci-dessous). Vérifié le 2026-11-18 à
1 366 × 768, clair et sombre (connexion, en-tête).

## En-tête et menu

Une seule ligne, dans cet ordre : logo et nom de la pharmacie (lien vers l'accueil), **« ← *écran précédent* »**, menu des
**domaines** (Caisse, Stock, Achats, Finances, Pilotage ; chacun suivi de son raccourci « ⇧lettre » dans un petit cadre),
**« ⌕ Rechercher… Ctrl K »**, puis outils de l'employé. Pas de menu déroulant : les écrans d'un domaine sont dans le menu de
gauche (docs/navigation.md).

**Pictos du menu de gauche et menu réduit (2026-12-08, maquette validée par le titulaire)** : un picto (SVG 24 × 24, trait 2 px,
couleur du texte, 20 px affiché) devant chaque écran des domaines, chaque thème et chaque écran des Réglages, chaque groupe des Achats et
chaque rubrique de l'accueil ; les rubriques d'un écran n'en ont pas. Un seul catalogue : `Services/IconesMenu.cs` (composant
`IconeMenu`, paramètre `Icone` de `GroupeMenu`), aussi lu par la Caisse ; un test exige un picto pour chaque écran et chaque thème. En bas
de chaque menu (déplacé le 2026-12-08 à la demande du titulaire, poussé en bas de la colonne et collé en bas quand le menu défile), bouton
**« « »**, vert plein de l'accent et texte `--sur-accent` (clair comme sombre, comme un bouton principal). **Une ligne par entrée,
aucun texte non cliquable** (demande du titulaire du 2026-12-08) : menu de 272 px (en-tête `.marque` aligné), entrées en `nowrap` ;
un libellé trop long est raccourci dans le menu (le titre de l'écran garde le nom complet : « Fin de droits Chifa », « Nomenclature
CNAS », « Organismes repris », « Conflits de n° de facture », « Psychotropes, antibiotiques ») ; les résumés (valeur du stock, à
risque, solde du coffre, dû au titulaire, à recevoir, à payer, fond de caisse) sont des liens d'une ligne `a.nav-resume` vers leur
écran de détail, le reste en infobulle ; pas de titre de thème dans le menu des Réglages (nom du thème dans l'infobulle de
« ← Tous les réglages »). Contrôle : `demo-tracodex/outils/menus-texte.mjs` et `menus-largeur.mjs` sur les 129 adresses, 0 cas.
**Relief des entrées** (règle en vigueur, décision du titulaire du 2026-12-14) : chaque entrée des menus de gauche, chaque onglet et
chaque entrée de sous-menu est une touche de 44 px en relief vert ; l'entrée affichée a son texte, son picto et ses bords gauche et bas
en bronze, fond inchangé (tableau « Relief vert au repos, sélection en bronze », section « Contrôles »).
**Sous-menus de 2e niveau** (`.puces-ecran`, ex. Achats › Autres : « Payer un grossiste / Traites à payer / Grossistes » ; décision du
titulaire du 2026-12-14) : plus de bande de fond (le vert d'eau `--accent-clair` était lu comme du bleu) ; entrées en relief comme les
autres menus, 8 px entre deux (6 px pour 8 entrées et plus jusqu'à 1 480 px de large, décision du titulaire du 2026-12-14). Bleus gardés car ils ont un sens :
`--info-fond` (`.info`, `.indice`, `.badge-code`, étapes de la reprise, vente en attente « en cours »), `--bandeau-fond` (`.info-bandeau`,
bandeaux d'information, vente en attente « signalée »).
**Menu du haut** (décisions du titulaire du 2026-12-14 : « espace-les », puis « réduis un petit peu l'espace ») : 8 px entre deux
domaines (12 px dans un premier temps, un tiers de moins) ; écart avec la recherche et les outils inchangé (`.entete-interieur`) ; boutons de l'en-tête à 44 px (marges de l'en-tête
12 px : il ne grandit pas, 71 px au lieu de 72 à 73) ; sur le vert de l'en-tête, relief en blanc translucide (filet `--sur-accent` à
28 %, bords gauche 4 px et bas 3 px à 50 %, décision du titulaire du 2026-12-14), nom du domaine centré en hauteur comme « Réglages » et la recherche (la lettre
du raccourci, affichée au survol, se place tout en bas du bouton). **Domaine ouvert** (décisions du titulaire du 2026-12-14 : « il ne faut pas changer le texte, que le contour des boutons » et
« garde le contour des boutons du menu principal bronze ») : **contour seul en `--bronze`**, même bronze que l'entrée ouverte du menu
de gauche : filet fin et bords gauche 4 px et bas 3 px ; texte blanc et fond du repos inchangés ; pastille du compteur inchangée ; aucune
mesure ne bouge. Contraste mesuré du contour sur le vert `--accent` : 1,08 en clair, 2,62 en sombre : choix confirmé du titulaire du
2026-12-14 malgré ce contraste (ambre 2,04 / 2,56 et bronze clair 4,61 proposés, écartés par lui). **2026-12-15 (décision du titulaire)** : contour en `--bronze-selection-entete` `#E3A869`, 2,62 sur le vert en clair comme en sombre. Règle générale : menu du haut (fond
vert) = contour seul en bronze ; menus et boutons sur fond clair = texte, picto et bords en `--bronze`, fond inchangé.
**Bouton « Réglages »** (décision du titulaire du 2026-12-14 : « à aligner comme les autres boutons : style, couleur et filet
bronze ») : style des domaines (44 px, majuscules grasses 14 px, texte blanc à 90 %, même relief) ; picto ⚙ à gauche du libellé (décision du titulaire du 2026-12-14 ; les
domaines n'ont pas de picto au-dessus : l'ensemble est sur une ligne) ; dans les Réglages, sélectionné comme un domaine ouvert
(contour seul en `--bronze`, texte blanc, fond inchangé) ; jusqu'à 1 250 px de large, picto seul. Recherche « Ctrl K », menu de l'employé et
« ⇄ Changer » : 44 px comme le reste de la rangée ; leur style propre est gardé (cadre translucide, pastille du nom, pastille blanche
de « Changer », voulue pour ne pas la confondre avec un écran). Mesuré : en-tête de 71 px, 0 px de débordement, une seule ligne,
1 366 × 768 et 1 536 × 890, clair et sombre ; 63 px de marge de chaque côté du menu à 1 536, 89 px à 1 366. Menu des Réglages : 4 px entre deux entrées sous 800 px de haut, pour tenir sans défiler à
1 366 × 768 ; menu de la caisse (deux groupes dépliés) : sous 800 px de haut, le lien d'aide partage la bande du bouton « « » (lien à
gauche, bouton à droite, sans chevauchement) au lieu de réserver 52 px dessous : 0 px de débordement à 1 366 × 768 (34 px sinon).
**Gras** : menu principal du haut en gras (700) ; onglets d'un écran en majuscules grasses, comme le menu principal. Bouton « « » fixé
en bas de la colonne du menu, au-dessus de la barre d'état (le menu garde 52 px de place en bas). Bouton « « » : réduit le menu aux pictos (64 px, libellé en infobulle, rubriques masquées) ; **« » »** le rouvre ; un
clic sur un thème ou un groupe d'un menu réduit le rouvre aussi. Choix retenu pour chaque employé tant que le poste est ouvert (commun aux
domaines et aux Réglages ; la Caisse garde le sien). Mesuré le 2026-12-08 (Stock, Achats, Accueil, Patients, Trésorerie, Réglages,
Caisse ; déplié et réduit, clair et sombre, 1 536 × 890 et 1 366 × 768) : menu sans débordement en largeur, page à 0 px sauf Caisse et
contrôle › Règles (9 px et 129 px, déjà avant le changement). Captures : `C:\MesAtlassian\essai-v28-captures\2026-12-08-pictos-menu\`
(outil `demo-tracodex/outils/mesure-pictos-menu.mjs`).
« ← *écran précédent* » (à gauche) et « ⇄ Changer » (à droite) sont des **pastilles blanches à texte vert** : repérables d'un coup
d'œil, et éloignées du menu pour ne pas être confondues avec un écran. Leurs libellés restent courts pour garder l'en-tête sur une ligne.

L'en-tête occupe **toute la largeur de la fenêtre** (validé le 2026-11-13) : logo et nom dans les 272 px de gauche (240 px jusqu'au 2026-12-08), au-dessus de la
colonne du menu vertical, le reste réparti jusqu'au bord droit. Nom du logiciel et « pharmacie · poste » restent sur une ligne,
coupés par « … » s'ils sont trop longs (texte complet au survol). Quand la fenêtre se resserre (≤ 1 450 px, dont 1 366 × 768), le nom de
la pharmacie est **le premier masqué** (logo seul, nom au survol) : le libellé de « ← *écran précédent* » reste lisible **en entier**
(« Administration », « Dettes et créances », « Tableau de bord financier »…, plafond 200 px) ; si la place manquait vraiment (nom d'employé très
long, zoom), seul ce bouton se coupe par « … » (complet en infobulle et pour les lecteurs d'écran), jamais un retour à la ligne ni un
chevauchement. Règle de vérification d'un changement d'en-tête : 1 366 × 768 et 1 536 × 890, clair et sombre, sans défilement, sans
libellé tronqué, rectangles des éléments sans chevauchement.

**En-tête des écrans du central** (`Pharma.Cloud.Web`, corrigé le 2026-12-01) : une ligne de 73 px (13 px en haut et en bas, liseré
de 3 px) : logo et nom du logiciel, domaines (8 pour l'éditeur, 4 pour le titulaire), puis le bouton du compte « Nom ▾ ». Liens des
domaines et bouton du compte de **44 px** de haut. Jusqu'à 1 700 px de large (dont 1 536 × 890 et 1 366 × 768), domaines resserrés
(13 px, 5 px de marge) et écarts de 12 px. Quand la place manque : le nom du logiciel se coupe d'abord par « … » (150 px au moins), puis le
nom du compte (bouton de 110 à 250 px) ; nom complet et identifiant au survol (`title`). Pas de menu « Plus » : toutes les entrées restent
visibles. Mesuré à 1 536 × 890 et 1 366 × 768, clair et sombre, éditeur et titulaire, et avec un nom de compte de 44 caractères : 0 px de
débordement de l'en-tête et de la page.

- **Premier niveau : les écrans du quotidien** : Caisse, Stock, Achats, Alertes (avec le compteur des alertes urgentes).
- **Groupes déroulants** : **Finances ▾** (Factures, Trésorerie, Dettes et créances, Chifa « à venir ») et **Pilotage ▾**
  (Rapports, Contrôle interne). Le groupe qui contient l'écran ouvert est souligné en ambre ; dans le menu ouvert, l'écran
  ouvert est marqué d'un trait ambre à gauche.
- **Outils à droite**, dans cet ordre : ⚙ Administration (si l'employé y a droit), le **menu à son nom ▾** (l'employé
  connecté : Mon code comptoir, Mot de passe, Affichage, Zoom de l’écran − 80 à 150 % + retenu par le poste, Guide et retours,
  Changer d’utilisateur, Se déconnecter), puis
  **⇄ Changer** (changer d'utilisateur, la caisse du poste reste ouverte), le plus à droite.
- **Un écran sans droit n'apparaît pas** (pas de lien grisé) ; un groupe sans écran permis disparaît. Seul un écran pas
  encore disponible (Chifa) reste visible, grisé, avec « (à venir) ».
- Un menu déroulant s'ouvre au clic et se ferme avec Échap, un clic à côté ou un changement d'écran.
- Un nouvel écran se range dans un groupe existant ; le premier niveau reste limité aux écrans du quotidien.

## Structure d'un écran

```html
<div class="page">
    <div class="titre-page">
        <div>
            <h1>Titre de l'écran</h1>
            <p class="sous-titre">Une phrase : à quoi sert l'écran</p>
        </div>
        <!-- actions principales de l'écran -->
    </div>

    <section class="panneau" aria-labelledby="t-…">
        <h2 id="t-…">Titre du panneau</h2>
        …
    </section>

    <p class="pied-page">Note explicative de bas d'écran.</p>
</div>
```

### Écran fixe, sans défilement (règle valable sur tous les écrans, demandée le 2026-11-13)

**Précision du titulaire (2026-11-18)** : la règle vaut pour les **écrans principaux**, mesurés à l'arrivée, formulaires fermés,
à 1 536 × 890 et à 1 366 × 768. Un formulaire ouvert à la demande (correction d'un médecin, fiche prêt, usage d'un financement…)
peut faire défiler la page s'il est trop haut : on le signale, ce n'est pas un défaut.

**Un écran ne défile jamais** : titre, menu, filtres, boutons et pagination restent en place dans la fenêtre (1 536 × 890 sur le
poste de référence, zoom 100 %). Seul un tableau défile, dans son cadre (règle des listes ci-dessous). Un écran dont le contenu
dépasse la fenêtre est **découpé en rubriques** avec le menu vertical à gauche (ci-dessous) : une rubrique = ce qui tient dans
la fenêtre. Exceptions : les fenêtres au-dessus de l'écran (`.voile`), qui défilent dans leur cadre.

### Vérification de l’écran fixe

**Méthode de mesure** (poste lancé à 1 536 × 890, zoom 100 %, WebView2 ouvert au débogage distant) : sur chaque écran, chaque
rubrique (`?rubrique=`, `?onglet=`, `?vue=`) et les états qui ajoutent du contenu (formulaires « Nouveau … », panneaux
dépliés), la valeur `document.scrollingElement.scrollHeight - innerHeight` doit valoir **0**. Un dépassement se corrige
dans cet ordre : contenu dans un cadre défilant (`.tableau-cadre` ou `.cadre-defilant`, hauteur ajustée par `poste.js` ;
`.cadre-unique` pour un seul cadre englobant), éléments regroupés sur une ligne ou en colonnes, sinon rubriques à gauche.
Aucune information n’est masquée pour gagner de la place. Accueil : les tuiles (ventes du jour, à faire, contrôle) sont
dans un cadre défilant (`.accueil-tuiles`), grille dense (tuiles de 150 px au moins).

Le test `tests/Pharma.Architecture.Tests/EcranFixeTests.cs` exige que chaque écran du poste (`@page`) figure dans la liste
ci-dessous : un nouvel écran est mesuré, puis ajouté ici avec la date.

**Écrans vérifiés le 2026-11-16 (0 px partout ; titulaire, toutes rubriques ; Accueil et Caisse aussi en assistant et
vendeur)** : `/`, `/accueil`, `/caisse`, `/caisse/etat`, `/cloture`, `/stock`, `/stock/etiquettes`, `/stock/registre`,
`/inventaire`, `/tracabilite`, `/achats`, `/factures`, `/dettes`, `/tresorerie`, `/financements`, `/admin/caisse?rubrique=fonds` (Fond par poste, 2026-12-17 : rubrique à part, groupée sous « Ouverture et alertes », postes dans un cadre défilant ; `/admin/caisse` revenu à 0 px), `/personnel` (Personnel, 2026-12-17 : liste, nouveau membre, fiche avec avance, refus de plafond et aperçu du salaire, fiche dans un cadre défilant), `/rapports`,
`/surveillance`, `/surveillance/risques`, `/surveillance/tiroir`, `/bordereaux-chifa`, `/chifa`, `/patients/droits-chifa`, `/patients/instances` (Instances d’ordonnance, 2026-12-11 sur la copie m108 : 0 px vertical et horizontal, clair et sombre, 1 536 × 890 et 1 366 × 768 ; fenêtres Prolonger et Réglages 0 px ; fenêtre « Prendre en instance » de la Caisse 0 px à 1 536 × 890 ; lot 3b : Caisse avec instance reprise, fenêtre « Instances d’ordonnance de … » et Administration › Caisse › Instances d’ordonnance, 0 px clair et sombre aux deux tailles), `/patients/restes-ordonnance` (Restes d’ordonnance, script 231, 2026-12-11 sur la copie m108 : 0 px vertical et horizontal, clair et sombre, 1 536 × 890 et 1 366 × 768 ; fenêtre « Clore le reste d’ordonnance » 0 px ; à la Caisse, fenêtre « Restes d’ordonnance de … », panier avec un reste délivré et saisie « délivrance partielle » 0 px aux deux tailles, clair et sombre),
`/admin/caisse`, `/admin/centres-payeurs`, `/admin/doublons-import`, `/admin/conflits-facture-chifa`, `/admin/indications`,
`/admin/motifs`, `/admin/prestations`, `/admin/controle-interne`, `/admin/droits`, `/admin/emplacements`,
`/admin/imprimantes`, `/admin/nomenclature`, `/admin/notifications`, `/admin/pharmacie`, `/admin/reprise`,
`/admin/profils-reprise` et `/admin/historique-chifa` (ajoutés le 2026-11-16, lot 4 : liste paginée et filtrée, seul le tableau défile,
édition du profil dans une fenêtre `.voile` qui défile dans son cadre ; `/admin/historique-chifa` remesuré par la campagne du
2026-11-20 ci-dessous ; reprise et profils de reprise à 1 366 × 768 : non mesurés, voir plus bas),
`/admin/restauration`, `/admin/sauvegardes`, `/admin/seuils`, `/guide`, `/mon-code`, `/mot-de-passe` ; `/admin/contenances` (ajouté le
2026-11-26 : 0 px aux deux tailles, clair et sombre, voir « Mesures du 2026-11-26 : Administration › Contenances des produits ») ;
`/admin/taux-tva` (ajouté le 2026-11-26 : 0 px aux deux tailles, clair et sombre, voir « Mesures du 2026-11-26 : Administration › Taux de TVA ») ;
`/admin/offre` (ajouté le 2026-11-26 : 0 px aux deux tailles, clair et sombre, voir « Mesures du 2026-11-26 : Administration › Mon offre ») ;
`/admin/protection-donnees` (ajouté le 2026-12-14, script 253 : deux onglets — Carnet des opérations, Violations de données —, filtres sur une ligne, tableau paginé dont seul le cadre défile, inscription et suites d'une violation dans une fenêtre `.voile` (formulaire ouvert : défilement de la fenêtre toléré) ; mesuré le 2026-12-14 sur la copie m108 : 0 px vertical et horizontal, clair et sombre, 1 536 × 890 et 1 366 × 768, pour les deux onglets ; Réglages › Notifications avec l'avertissement d'hébergement : 0 px aux mêmes tailles) ; `/admin/securite-base` (ajouté le 2026-12-13, lot « export » : une rubrique à la fois — Connexions hors logiciel, Contrôles en deux panneaux côte à côte, Interventions —, tableaux paginés et filtrés dont seul le cadre défile, rapport d’intervention dans une fenêtre `.voile` ; mesuré le 2026-12-13 sur la copie m108 : 0 px vertical et horizontal, clair et sombre, 1 536 × 890 et 1 366 × 768, pour les trois rubriques) ;
`/patients/droits-personnes` (ajouté le 2026-12-13, lot « export » : 2026-12-13 : 0 px vertical et horizontal, clair et sombre, 1 536 × 890 et 1 366 × 768 ; fenêtre « Nouvelle demande » entière à l’écran).
**`/admin/indications/{IndicationId:long}/produits` mesuré le 2026-12-01 (lot C, Produits de l’indication)** : titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768, 0 px de défilement vertical et horizontal dans tous les états (liste vide, DCI inconnue refusée, aperçu « tous les produits d’une DCI », 10 lignes après ajout avec message, filtre et produits cochés, après retrait). Premier passage : 75 px à 1 366 × 768 (bouton « Retour » passé sous le titre, en double du fil « ← Indications thérapeutiques ») ; corrigé en retirant ce bouton et en resserrant les espacements de l’écran à 12 px (`.page-indication-produits`). Seul le tableau défile (244 px à 1 366 × 768, 349 px à 1 536 × 890). Caisse : recherche « toux » avec la pastille-filtre (relâchée puis enfoncée) et la mention « Indication : Toux » : 0 px aux deux tailles, liste de propositions entièrement dans l’écran. Captures : `C:\MesAtlassian\essai-v28-captures\2026-12-01-lot-C\` (outil `demo-tracodex/outils/mesure-indications-lot-c.mjs`).
**`/admin/vitrine` mesuré le 2026-12-01 (lot V2, Tracodex Qarib)** : titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768, rubriques Horaires, Exceptions, Fiche publique et Accord, dans tous les états (horaires saisis, refus « passe minuit » avec ligne en rouge, après « Couper à minuit », exception refusée puis ajoutée, fenêtre d'ajout, fiche refusée puis enregistrée, aperçu en arabe de droite à gauche et en anglais) : 0 px de défilement vertical et horizontal partout. Seul le tableau défile (grille des horaires dans son cadre : 40 à 73 px cachés à 1 366 × 768 quand un message s'ajoute ; liste des exceptions dans son cadre). Premier passage : Fiche publique défilait de 15 à 21 px à 1 366 × 768 ; corrigé en mettant « Reprendre l'identité » à côté d'« Enregistrer », en retirant la phrase d'aide des téléphones (reprise dans le libellé) et en resserrant la carte d'aperçu. Aucun style en ligne ni couleur fixe : jetons de la charte seulement (`.vitrine-*` en fin de `app.css`, testé). Boutons radio (`.puce`) pour les valeurs bornées (fériés, nature, langue), aucune liste déroulante. Charte de publication : cadre défilant focalisable au clavier, case d'acceptation inactive jusqu'à la fin du texte. Non capturé : le texte de la charte lui-même (le serveur central n'a pas encore les routes du lot C2). Captures : `C:\MesAtlassian\essai-v28-captures\2026-12-01-vitrine-v2\` (outil `demo-tracodex/outils/mesure-vitrine-v2.mjs`).
**`/patients/qarib`, `/patients/qarib/{DossierId}` et `/admin/qarib` mesurés le 2026-12-04 (lots E1 et E3, Ordonnances Qarib)** : titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768, 0 px de défilement vertical et horizontal dans tous les états : file (3 ordonnances, filtre « À juger »), compléments à confirmer et activation d'un compte (central absent : « pas encore disponible », code QR gardé après le refus), jugement avant ouverture, photo déchiffrée ouverte (filigrane, cadre défilant 330 px à 1 366 × 768), refus avec ses motifs, refus « psychotrope » avec case de confirmation, refus renvoyé par le central absent (saisie gardée), conforme avec une ligne, bascule automatique « psychotrope ou sensible », fenêtre de signalement ; Administration › Ordonnances Qarib (réglage et clé, clé créée, charte non lisible faute de central). Seuls la photo et les tableaux défilent, dans leur cadre. Réserve : le bandeau de synchronisation fixe de l'environnement d'essai (central absent) recouvre le bas de la zone (pagination, bas de la photo) ; il n'entre pas dans la mesure de la page. Tableaux paginés et filtrés par état, valeurs bornées en boutons radio (aucune liste déroulante propre aux écrans), jetons de la charte seulement (`.qarib-*` en fin de `app.css`, testé). Non mesuré : liste des compléments avec des lignes, liste des officines proposables et activation réussie (routes pas encore servies, central absent). Captures : `C:\MesAtlassian\essai-v28-captures\2026-12-04-qarib-poste\` (outil `demo-tracodex/outils/mesure-qarib.mjs`).
**`/admin/materiel` mesuré le 2026-12-08 (service matériel, lot 5, script central 108)** : titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768, poste d'essai relié à un central d'essai (copies), rubriques Offre et devis (11 lignes, 2 pages), Mon matériel (7 matériels) et Mes demandes, et les trois fenêtres (« Demander un devis » avec deux lignes choisies, « Signaler une panne », lignes d'un devis) : 0 px de défilement vertical et horizontal partout (48 mesures). Seuls les tableaux défilent, dans leur cadre. Premier passage : fenêtres rangées comme une colonne de la grille d'administration (`.page.admin > *` les remettait en `position: relative`) et page qui défilait de 61 à 168 px ; corrigé en plaçant les fenêtres dans `.admin-contenu`. Tableau « Mon matériel » passé de 10 à 5 colonnes (type et n° de série, date de pose, intervention et garant en seconde ligne `.detail`) : il défilait de 20 px en largeur à 1 366 × 768 ; lignes d'un devis : « (DA) » retiré des en-têtes (déjà dans les montants), fenêtre `.fenetre-materiel` de 900 px. Écran du central « Demandes des officines » (`/materiel/demandes`, liste, fiche d'une demande et pannes signalées) : 0 px aux deux tailles, clair et sombre (12 mesures). Captures : `C:\MesAtlassian\essai-v28-captures\2026-12-08-materiel-lot5\` (outils `demo-tracodex/outils/capture-materiel-108.mjs` et `capture-materiel-105.mjs`).
**`/admin` (accueil des réglages) et simplification S1 à S5 mesurés le 2026-12-08** : titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768 : `/admin` (cartes et recherche), les 16 écrans de réglages à onglets (Règles de la caisse, Utilisateurs et droits avec la vue par niveaux et le détail expert, Synchronisation…), `/stock`, `/factures`, `/patients/qarib/pilotage` et `/rapports/risques` (tableaux à 6 colonnes, « Voir les N colonnes »), `/caisse`, `/achats`, `/accueil` : 0 px de défilement vertical et horizontal partout. Premier passage : Règles de la caisse défilait de 47 px et Utilisateurs et droits de 4 px à 1 366 × 768, Risques de 2 px ; corrigé (textes raccourcis, lignes d'aide masquées sous 800 px de haut, onglets resserrés). Outils `demo-tracodex/outils/mesure-ecrans.mjs`, `verifier-onglets.mjs` et `verifier-droits-niveaux.mjs` (clics réels) ; captures `C:\MesAtlassian\essai-v28-captures\2026-12-08-simplification-s1\`.
**`/echanges` mesuré le 2026-12-09 (échanges entre officines, script 222)** : titulaire, poste d'essai sur une copie, clair et sombre, 1 536 × 890 et 1 366 × 768, rubriques Échanges (3 échanges), Solde (9 jours), Règlements, Confrères (2 fiches) et Réglages : 0 px de défilement vertical et horizontal partout (20 mesures). Fenêtre « Nouvel échange » (sens « Je reçois », montant libre, une ligne ajoutée) : entièrement dans l’écran, sans défilement ni texte coupé, aux deux tailles et dans les deux thèmes (le seul élément « coupé » relevé est le texte caché des lecteurs d’écran, `.visuellement-cache`, exclu de la mesure). Seuls les tableaux défilent. Premier passage : champs « N° de lot », « Commentaire » et ceux de la fiche du confrère sans `type="text"`, donc hors du style de la charte (plus petits, mal alignés) ; corrigé. Essai réel par les écrans : deux confrères créés, un échange reçu (prix public : le produit n’avait aucun prix d’achat connu, refus attendu au premier essai), un échange donné, un règlement de 100 DA, solde « 1 850,00 DA à rendre » juste. Outils `demo-tracodex/outils/essai-echanges.mjs`, `mesure-ecrans.mjs` et `mesure-fenetre-echange.mjs` ; captures `C:\MesAtlassian\essai-v28-captures\2026-12-09-echanges\`. **Bouton « Bon » ajouté (bon d'échange PDF), remesuré le même jour** : premier passage avec un bandeau « Bon … ouvert » après le clic, 42 px de défilement en 1 366 × 768 ; bandeau retiré (l'ouverture du PDF suffit, comme les autres PDF du poste) ; 0 px partout ensuite (4 mesures). Essai réel : bons ECH-2026-00003 (donné) et ECH-2026-00002 (reçu) ouverts, PDF relu (officine qui cède et qui reçoit, wilaya 09 · Blida, lot, péremption, valeur, signatures). Outil `essai-bon-echange.mjs` ; captures `C:\MesAtlassian\essai-v28-captures\2026-12-09-bon-echange\`.
**Campagne complète du 2026-12-09 (onglets des domaines, plus de titre, Achats dans le Stock)** : les 129 adresses, titulaire, clair
et sombre, 1 536 × 890 et 1 366 × 768 (516 mesures) : 0 px après correction de Journal fiscal (TVA serré, historique sur la ligne de
la chaîne, sceaux 120 px au moins) et de Nomenclature › Classer ; onglets et 2e niveau sur une ligne à 1 536, 1 366, 1 280 et 1 100 px
de large. Attention : les campagnes « complètes » précédentes passaient une liste d'adresses sans nom à l'outil de mesure, qui
naviguait vers une mauvaise adresse ; seules les mesures écran par écran étaient fiables (outil corrigé le 2026-12-09).
**Campagne complète du 2026-12-08 soir (menu de 272 px, relief des menus, gras)** : les 129 adresses du poste, titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768 (516 mesures) : 0 px de défilement partout après corrections. Premier passage à 1 366 × 768 : Traçabilité 161 px (colonnes empilées : colonne du parcours ramenée à 420 px au minimum), Nomenclature nationale 48 px (tuile « Version » sur deux colonnes, note d'import raccourcie), Langue et pharmacie 7 px (phrase d'explication réunie avec la note), Règles de la caisse 3 px (libellé raccourci). Écrans mesurés après un passage par Reprise de données : le bandeau « Connexion super admin » restait affiché et faussait la mesure ; remesurés après relance du poste. Journal fiscal et Tableau de bord financier ne défilent plus. Captures `C:\MesAtlassian\essai-v28-captures\2026-12-08-menus-une-ligne\`.
**`/admin/postes` mesuré le 2026-11-24** (titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768) : 0 px de défilement vertical et horizontal ; liste paginée et filtrée (statut, nom ou ordinateur), seul le tableau défile ; autorisation, code, renommage, révocation et passage en « exigé » dans une fenêtre `.voile`. Code d'autorisation affiché en 32 px (`.code-enrolement`, voulu pour être recopié sans erreur). Écran de connexion : bandeau `.info-bandeau` (transition) ou `.bandeau-attention` (exigé, révoqué), carte « Autoriser ce poste » ; 0 px.
**`/admin/seuils?rubrique=produits` corrigé le 2026-11-18** (l'écran défilait de 75 px à 1 366 × 768, défaut déjà présent avant
le filtre avec propositions : le tableau restait à son minimum de 240 px sous le choix du produit) : deux colonnes dans le panneau
(`.colonnes` : « Produit à régler » et la carte du produit à gauche, 340 px ; filtres, tableau et pagination à droite). Mesuré
(titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768) : 0 px liste fermée, liste du produit ouverte, liste du filtre ouverte,
carte d'un produit affichée (seuil automatique ou saisi).
**Campagne 1 366 × 768 du 2026-11-20** (poste compilé à part, titulaire, toutes rubriques des écrans de la liste ci-dessus) :
17 écrans défilaient de 1 à 195 px, corrigés puis remesurés à 0 px à 1 366 × 768 et à 1 536 × 890, captures clair et sombre
regardées. Corrections : rubriques à gauche (Caisse et contrôle : « Chifa : délais et seuils » séparé des « Règles » ;
Notifications : « E-mail » et « SMS » séparés) ; cadres de tableau acceptant 140 px (`data-hauteur-min="140"` : Achats › À
commander, En attente, Grossistes, Notifications › File d'attente, Suivi des antibiotiques) ; titre et boutons sur une ligne
(`titre-actions-cote` : Nomenclature, Sauvegardes, Suivi des antibiotiques) ; histogramme de la Synthèse financière à 90 px
en fenêtre basse (≤ 800 px) ; marge du bas des pages à menu ramenée de 36 à 20 px en fenêtre basse. Reste : la fiche d'un prêt
ouvert (Financements, formulaire ouvert à la demande, toléré) défile de 77 à 226 px.
**Fiche d'un prêt ouvert revue le 2026-11-21** (Financements › Prêts bancaires, `/financements?rubrique=prets&pret=<id>` ; elle
défilait de 77 à 226 px à 1 366 × 768) : les cinq tuiles du résumé en `.tuiles.tuiles-compactes.tuiles-pret` (une seule rangée,
pied en 12 px), affichées sauf pendant la saisie de l'échéancier ; tableaux Échéancier et Usages en `.tableau-cadre`
`data-hauteur-min="140"` ; onglets « Prêt et document… » et « Employer l'argent… » dans un `.cadre-defilant` (160 px au moins) ;
saisie ou import de l'échéancier dans un `.cadre-defilant.cadre-unique` (un seul cadre, ses tableaux sans hauteur propre). Aucune
information retirée. **Mesurée le 2026-11-21** sur les quatre onglets : 0 px, clair et sombre, 1 366 × 768 et 1 536 × 890 (voir
« Caisse et contrôle › Règles » ci-dessous) ; « Modifier ou réimporter l'échéancier… » (saisie et étape « correspondance des
colonnes ») : aucune mesure notée, à vérifier.
**Fenêtre « Équivalent en stock » ajoutée le 2026-12-01 (script 202, écart voulu par le titulaire : fenêtre en rouge)** : Caisse et Stock › Réseau
d'officines, `.voile` + `.panneau.fenetre-equivalent` (600 px au plus, cadre 2 px `--urgent-vif`, titre `h2` en `--urgent`), question en
`.bandeau` (rouge de la charte), équivalent en liste à deux colonnes (`dt` 13 px gris, `dd` 15 px), raison en liste déroulante (valeurs
bornées de la liste réglable), « Précisez » pour « Autre », note `.detail` quand le code d'un responsable sera demandé, boutons « Garder
l'équivalent » (`.btn-principal`) et « Chercher ailleurs » (`.btn-danger`) à droite. Jetons de la charte seulement (clair et sombre).
**Non mesurée** : captures clair et sombre à 1 536 × 890 et 1 366 × 768 à faire.

**Fenêtre « Changement d'utilisateur impossible » ajoutée le 2026-11-21** (en-tête, « ⇄ Changer » quand la vente de la Caisse n'a
pas pu être mise en attente) : `.voile` + `.panneau.fenetre-releve` (comme la relève), message en `.erreur`, boutons en `.actions`
(« Réessayer » principal, « Rester sur la vente ») ; aucun style en ligne. Mesurée et capturée en clair et en sombre le 2026-11-21 (« Mesures du 2026-11-21 (fin de journée) » ; cas : Caisse panier rempli,
serveur arrêté).
**Rapports › Synthèse revu le 2026-11-20** : la vue Mois défilait de 102 px à 1 366 × 768 (tuile Chiffre d'affaires sur dix
lignes : répartition médicaments · parapharmacie · prestations et retours clients dans son pied) ; tuiles « Parapharmacie »
(répartition) et « Retours clients » à part, affichées seulement quand elles ont une valeur. Mesuré 0 px en Jour, Semaine et Mois,
1 366 × 768 et 1 536 × 890, clair et sombre. Écrans de la parapharmacie (Nomenclature › Produits à classer et Version et
catégories, Stock › Produits avec la pastille Parapharmacie, Nouveau produit) : 0 px aux deux tailles, clair et sombre.
**Rapports, campagne du 2026-12-07 à 1 366 × 768** (titulaire, période « Année », clair et sombre) : cinq rubriques faisaient défiler la
page (Affluence 91 px, Clôtures de caisse 52 px, Patients bénéficiaires 52 px, Synthèse 29 px, Remises et dons 11 px). Corrections : cadres
de tableau acceptant 140 px (`data-hauteur-min="140"` : Affluence, Remises et dons, Patients bénéficiaires, Clôtures de caisse) ; tuiles de
la Synthèse resserrées en fenêtre basse (`.tuiles-synthese`, ≤ 800 px de haut : marges 10 × 16 px, écart 10 px, pied en 12 px). Aucune
information retirée. Remesuré à 0 px, vertical et horizontal, à 1 366 × 768 et à 1 536 × 890, clair et sombre : Synthèse, Affluence, Par
vendeur, Remises et dons, Durées de service, Clôtures de caisse, Patients bénéficiaires (avec et sans filtre caissier), Historique des
achats et sa fenêtre d'ordonnance.
**Bandeau du bas : place réservée (2026-12-07, décision du titulaire)** : le bandeau posé au-dessus de la barre d'état (« Synchronisation
en attente », bascule vers le second serveur ; classe `.bandeau-bas`) ne couvre plus le bas de l'écran. `poste.js` réserve sa hauteur sous
la page (marge basse du corps = barre d'état + bandeau), en tient compte dans la hauteur des cadres et de la Caisse, et pose
`body.avec-bandeau-bas` : la marge basse de la page passe alors à 4 px (le bandeau sépare déjà la page de la barre d'état).
**Rapports › Ventes par semaine sur l'année (2026-12-09)** : au-delà de 14 semaines, les dates sous les barres se chevauchaient ; seule la première semaine de chaque mois porte le nom court du mois (« janv. », « févr. »…, `.histogramme-mois`, aligné à gauche et débordant sur les colonnes suivantes), jusqu'à 14 semaines chaque barre garde sa date. Même règle pour « Chiffre d'affaires par jour » du Tableau de bord financier : numéro du jour jusqu'à 31 jours, au-delà (dates choisies) nom du mois sous son premier jour. Détail au survol et dans « Voir en tableau ». Mesuré à 0 px, vertical et horizontal, à 1 366 × 768 et à 1 536 × 890, clair et sombre. — `src/Pharma.Desktop/Services/EtiquettesHistogramme.cs`

**Rapports › Affluence en graphique (2026-12-09)** : histogramme de la charte (`.histogramme`, une seule série, couleur `--graphique`, extrémité arrondie 4 px, écart de 2 px), hauteur `.affluence-graphe` 260 px (184 px sous 800 px de haut) ; seule la barre de pointe porte son chiffre (`.affluence-valeur`, encre `--texte`), son heure en gras (`.affluence-pointe`) ; échelle à 115 % du maximum ; survol par `title`, `role="img"` et libellé qui renvoie au tableau. Mesuré à 0 px, vertical et horizontal, à 1 366 × 768 et à 1 536 × 890, clair et sombre (tous les jours et samedi).

**Rapports › Affluence (2026-12-07)** : titre et filtres Caissier et Poste sur une ligne (`.affluence-entete`, libellé à gauche de sa liste),
note d'explication repliée (`details.note-calcul.affluence-note`, la phrase d'introduction et le total restent visibles), détail du jour
sur une ligne, cases moins hautes en fenêtre basse. À 1 366 × 768 le cadre du tableau passe de 140 à 217 px (trois jours visibles au lieu
d'un). Autres corrections de la même campagne : cadres à 140 px au moins pour Par vendeur, Retours clients et Détail des sorties ;
« Produits les plus vendus » dans un `.cadre-defilant`.
**Campagne du 2026-12-07 avec le bandeau affiché** (titulaire, clair et sombre) : les 12 rubriques des Rapports sur six périodes (Jour,
Semaine, Mois, 7 jours, 30 jours, Année) : 0 px, vertical et horizontal, à 1 366 × 768 et à 1 536 × 890, note de l'Affluence dépliée
comprise. 55 écrans du poste à l'arrivée (une rubrique par écran, formulaires fermés) : six défilaient à 1 366 × 768 avec le bandeau,
corrigés le même jour : `/surveillance/risques` (cadres à 140 px au moins), `/pilotage-qarib` et le menu de gauche (hauteurs calculées
sur la fenêtre : la hauteur du bandeau en est retirée, variable `--bandeau-bas` posée par `poste.js` ; le menu faisait défiler
`/admin/synchronisation` de 5 px), `/admin/imprimantes` (les deux panneaux de « Tickets et afficheur » dans un
`.cadre-defilant.cadre-empile`), `/admin/sauvegardes` (panneau des réglages dans un `.cadre-defilant.cadre-empile`), `/admin/offre`
(`.offre-grille` en `.cadre-defilant.cadre-unique`). Aucune information retirée. **Remesuré : 0 px, vertical et horizontal, sur les
55 écrans, à 1 366 × 768 et à 1 536 × 890, clair et sombre, avec le bandeau puis sans le bandeau** ; les 12 rubriques des Rapports sur
six périodes aussi sans le bandeau, aux deux tailles. Méthode sans bandeau : le bandeau est écarté par le script de mesure (classe
retirée, masqué), le serveur central n'étant pas joint sur le poste d'essai. Non mesuré : les autres rubriques de chaque écran hors
Rapports, le bandeau de bascule (même classe, jamais affiché pendant les mesures), un bandeau sur deux lignes.
**Caisse et contrôle › Règles, mesuré le 2026-11-21** après l'ajout du réglage « Facture et retour fournisseur laissés »
(script 156) : 36 px de défilement à 1 366 × 768 ; intitulé et deux choix sur une ligne (libellés courts, détail dans la bulle),
puis les deux choix du versement au coffre côte à côte de la même façon : 0 px à 1 366 × 768 et 1 536 × 890, clair et sombre,
captures regardées. Mesurés le même jour, 0 px aux deux tailles, clair et sombre : fiche d'un prêt (quatre onglets), panneau de
retour d'une vente en tiers payant, Chifa › « Retours à corriger dans CHIFA-Officine ».
**Caisse › Annulation ou retour, panneau de retour, mesuré le 2026-11-21** (script 158, retour et dettes du patient) : avec
l'alerte des dettes en bas, le panneau défilait de 218 px à 1 366 × 768 et de 112 px à 1 536 × 890, alerte sous le pli ;
réorganisé : résumé de la vente, alerte des dettes et ses choix juste dessous (toujours visibles), lignes, motif et précision dans
un seul `.cadre-defilant.retour-cadre`, bouton « Enregistrer le retour » sous le cadre. Mesuré 0 px, bouton visible, à
1 366 × 768 et 1 536 × 890, clair et sombre, captures regardées : vente en tiers payant sans dette, patient endetté (« Déduire de
ses dettes »), patient endetté (« Rendre quand même »).
**Mesures du 2026-12-01 (lot Chifa, scripts 203 et 204)** : poste et API d'essai sur `pharmacie_test` (port 5083), compte de tournage titulaire :
- **`/admin/nomenclature-cnas`** (Administration › Nomenclature CNAS et majoration, liste paginée et filtrée, 142 codes à valider) : 0 px de
  défilement de la page et 0 px horizontal à 1 536 × 890 et 1 366 × 768, clair et sombre ; seul le tableau défile dans son cadre.
- **`/admin/caisse?rubrique=chifa`** (champ « FAE par facture Chifa (DA) » ajouté) : 0 px aux deux tailles, clair et sombre.
- **`/admin/nomenclature-cnas` remesuré (filtre laboratoire, « Lien incertain », boutons de validation groupée et fenêtre de confirmation)** : 0 px de
  défilement de la page et 0 px horizontal à 1 536 × 890 et 1 366 × 768, clair et sombre, pour les filtres « À valider » et « Lien incertain » et
  la fenêtre « Valider tout le filtre » (annulée).
- **Caisse, ligne « + maj. … et FAE » et case « 10 % »** dans la colonne de paiement : **non mesurée** (il faut une vente en tiers payant CNAS
  facturée par Chifa) : à vérifier.
**Mesures du 2026-11-21 (fin de journée)** :
- **Caisse, fenêtre « Changement d'utilisateur impossible »** (serveur arrêté pendant une vente, puis « Changer ») : fenêtre
  entière à l'écran, 0 px de défilement de la page à 1 366 × 768 et 1 536 × 890, clair et sombre ; « Rester sur la vente »
  referme la fenêtre et garde le panier.
- **Panneau de retour, régularisation « rendu au patient »** (script 159) : ligne compacte de la retenue dans la zone des
  alertes, 0 px aux deux tailles, clair et sombre, bouton visible. Les états « boîtes à 100 % » et « patient endetté avec
  retenue » n'ont pas de vente d'exemple dans `pharmacie_test` (couverts par les tests d'écran).
- **Écrans du central (S7.1, `Pharma.Cloud.Web`)**, navigateur sans fenêtre, compte `editeur.dev` : connexion, code, mot de passe,
  liste des officines, fiche (résumé et 12 rubriques), nouvelle officine, nouveau code, révocation de serveur, mon journal,
  accès refusé : 19 pages, 0 px à 1 366 × 768 et 1 536 × 890, thèmes clair et sombre. Défaut trouvé et corrigé : la CSP
  `base-uri 'none'` faisait ignorer `<base href="/">` ; sur les pages imbriquées (`/officines/…`), feuille de style, script et
  logo étaient cherchés sous `/officines/` (404) et la rubrique « Lots reçus » défilait de 532 px (654 px à 1 536 × 890) ;
  `base-uri 'self'`, test `La_balise_base_est_permise…`.
**Seuils par produit revu le 2026-11-20** (Administration › Alertes et seuils › Seuils par produit, demande du titulaire : 8 à 10
lignes visibles à 1 366 × 768 ; avant : 2 lignes entières, lignes de 70 px) : titre du panneau retiré (il répétait celui de la
page), explication en `.detail` dans la colonne de gauche (masquée quand un produit est choisi), tableau `tableau-serre`, cellules
sur une ligne sauf le nom du produit, action de ligne « Automatique » (bulle et nom accessible « Revenir au seuil automatique »).
**Écart à la règle « filtres au-dessus du tableau », imposé par la demande** : les filtres du tableau (Produit, État, Tout afficher)
sont dans la colonne de gauche, sous le choix du produit, avec sa carte, dans un `.cadre-defilant` ; le tableau prend toute la
hauteur de la colonne de droite. Mesuré (poste à part, titulaire, clair et sombre, captures regardées) : 0 px de défilement de la
page et 0 px horizontal, 8 lignes visibles à 1 366 × 768, 10 à 1 536 × 890 ; produit choisi et filtre actif : 0 px, la colonne
de gauche défile dans son cadre. Caisse avec le lien « Patients en attente » (colonne Comptoir) : 0 px à 1 366 × 768 et
1 536 × 890, clair et sombre.
**Écran ajouté le 2026-11-16 (lot 10, sérialisation), conçu fixe (seul le tableau défile, paginé et filtré par statut) ; mesure
à 1 536 × 890 à faire à l'écran** : `/admin/serialisation`. **Mesuré le 2026-11-21** : 0 px (« Mesures du 2026-11-21 (après-midi) »).
**Écran ajouté le 2026-11-16 (lot 5, 2e serveur), conçu fixe 1 536 × 890 (trois sous-rubriques à gauche : État de la réplication,
Réglages par serveur, Clé de scellement ; tableau des serveurs seul défilant) ; mesure à 0 px à faire à l'écran** : `/admin/second-serveur`. **Mesuré le 2026-11-21** : 0 px (« Mesures du 2026-11-21 (après-midi) »).
**Écran ajouté le 2026-11-16 (lot S2, synchronisation), conçu fixe 1 536 × 890 (trois sous-rubriques à gauche : État, Réglages,
Activation ; aucun tableau, aucun défilement) ; mesure à 0 px à faire à l'écran** : `/admin/synchronisation`.
Mesurée le 2026-11-16 (titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768) : 0 px dans les trois rubriques, y compris
synchronisation activée avec bandeaux d'attention, chargement en cours et confirmation « Tout renvoyer » ; rubrique État : bandeaux
au-dessus, panneaux État et Chargement complet dans un `.cadre-defilant` ; titre et boutons sur une ligne (`.titre-actions-cote`).
**Écran ajouté le 2026-11-16 (lot 11, tableau de bord financier), conçu fixe 1 536 × 890 (sept rubriques à gauche : Synthèse,
Créances, Stock et dormant, Marges, Achats par grossiste, Rejets Chifa, TVA par taux ; tuiles, puis un seul tableau défilant,
paginé ; marges et stock dormant filtrés et paginés par le serveur) ; mesure à 0 px à faire à l'écran** : `/pilotage-financier`.
Synthèse mesurée le 2026-11-16 (voir plus bas) ; autres rubriques : couvertes par la campagne 1 366 × 768 du 2026-11-20 (ci-dessus).
Corrigés ce jour : Accueil (27 px), Administration › Contrôle interne (29 px, horaires sous « Stock et réception » sur une
ligne), Trésorerie › Chèques à remettre (4 632 px, liste en cadre défilant) et › Caisses à verser (10 px), Achats ›
Réceptions › En attente (272 px : pastilles dès qu’il y a des livraisons comptées), Achats › À commander avec un produit
choisi (33 px : produit, bouton et note sur une ligne).

Trésorerie › Chèques à remettre (2026-12-07) : la liste de cases devient un tableau paginé et filtré (`.filtres-liste`, `.tableau-cadre` à hauteur minimale 140, `<Pagination>`) ; banque, n° de bordereau et bouton « Remettre » sur une seule ligne, rappel des chèques cochés hors de la page à droite du titre. Mesuré à 0 px à 1 366 × 768 et 1 536 × 890, clair et sombre.

Lancement du poste (2026-12-07) : pendant « Connexion au serveur… », la barre du bas affiche le même texte sans voyant rouge ; « Serveur injoignable » ne s’affiche qu’après le délai ou « Ouvrir sans attendre ».

Campagne des rubriques (2026-12-07) : toutes les rubriques des écrans du poste (70 à 76 selon les données) mesurées à 1 366 × 768 et 1 536 × 890, clair et sombre, avec et sans bandeau du bas. Sans bandeau : 0 px partout. Avec bandeau à 1 366 × 768, quatre rubriques dépassaient de 11 à 21 px ; corrigées : Trésorerie › Saisir un mouvement, Administration › Synchronisation › Réglages et Vitrine › Affiche (panneau placé dans un `.cadre-defilant.cadre-empile`, hauteur minimale 200 : le formulaire défile dans son cadre quand la place manque), Trésorerie › Caisses à verser (hauteur minimale du cadre ramenée de 240 à 140). Remesurées à 0 px aux deux tailles, avec et sans bandeau. Campagne complète rejouée ensuite : seul Bordereaux Chifa › Ventes à déposer dépassait à 1 366 × 768 (4 px sans bandeau, 32 px avec) ; hauteur minimale du tableau ramenée à 140, 0 px. Trésorerie › Saisir un mouvement : référence et bouton « Enregistrer » sur une ligne, le formulaire de dépense tient sans défiler à 1 366 × 768 avec bandeau.
**Écran ajouté le 2026-12-06 (lot 5, statistiques Tracodex Qarib), conçu fixe** : `/pilotage-qarib` (barre de période, neuf tuiles cliquables, quatre blocs, tableau de comparaison de deux lignes, détail paginé à 10 lignes, seul à défiler). Mesuré le 2026-12-06 (titulaire puis compte non titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768) : 0 px de défilement de page, ni vertical ni horizontal ; seul le tableau de détail défile (57 px cachés à 1 536 × 890, 200 px à 1 366 × 768).

**Écran ajouté le 2026-12-06 (historique des achats d'un patient, script 219), conçu fixe** : `/patients/historique` (filtres de période et case « Avec la famille », tableau paginé à 10 lignes, seul à défiler ; l'ordonnance scannée s'ouvre dans une fenêtre au-dessus de l'écran, dans le cadre défilant de la visionneuse). **NON MESURÉ** : écran écrit sans être lancé ; à mesurer à 1 536 × 890 et 1 366 × 768, thèmes clair et sombre, fenêtre de l'ordonnance comprise, avant de le tenir pour vérifié.

**Rubriques ajoutées le 2026-12-07 à `/rapports`, NON MESURÉES** : « Par vendeur » (un tableau borné par l'équipe, huit colonnes) et puce « Année » dans la barre des périodes, « Durées de service » (trois tableaux bornés par l'équipe, les postes et la liste des motifs), « Remises et dons » (deux tableaux bornés par l'équipe et les postes) et « Patients bénéficiaires » (tableau paginé à 10 lignes, seul à défiler) ; les filtres de l'affluence (caissier, poste) ajoutent une ligne au-dessus de la grille.

**Rubrique ajoutée le 2026-12-06 à `/rapports`** : « Affluence » (`rapports?rubrique=affluence`), grille de sept lignes (lundi à dimanche) et d'une colonne par heure d'activité, dans son cadre défilant. Teinte d'un seul ton (`--graphique`, quatre niveaux `.affluence-1` à `.affluence-4`), le nombre restant écrit dans chaque case. **NON MESURÉE** : rubrique écrite sans être lancée ; à vérifier à 1 536 × 890 et 1 366 × 768, thèmes clair et sombre (lisibilité des nombres sur la teinte la plus soutenue, largeur de la grille pour une officine ouverte tard).
**Reprise de données mesurée et corrigée le 2026-11-16** (1 536 × 890, super admin, thèmes clair et sombre, 0 px après
correction, ni vertical ni horizontal) : étape 1 Source (393 px avant : « Où est l’ancienne base ? » à gauche, liste des
sources en `.cadre-defilant` ; à droite « Connexion » en cadre défilant quand un pilote est choisi, puis le tableau des
reprises précédentes, seul à défiler, et sa pagination) ; étapes 3 à 5 avec une reprise ouverte (260 px et 686 px avant :
en-tête sur une ligne, douze compteurs compacts sur deux lignes, contrôles filtrés et paginés à gauche, à confirmer,
chargement et vérification à droite dans un cadre défilant). Étape 2 non mesurée (demande une ancienne base réelle).
**Écrans du super admin corrigés le 2026-11-16** (1 536 × 890, clair et sombre, captures comparées) : en-tête sur une ligne,
« Connecté : … » à droite (il était collé au bord gauche, sur une 2e ligne) ; un écran `.page.admin` sans menu de gauche
(`NavAdmin` vide pour le super admin) n'a plus la colonne vide de 240 px ni le contenu collé au bord : page centrée de
1 280 px au plus, comme les écrans sans menu vertical. Écrans des employés inchangés (Accueil, Administration › Notifications,
captures identiques). Restauration : 104 px → 0 (sauvegardes à gauche, seul le tableau défile ; suivi et GED à droite, 360 px).
Reprise de données : 0 px à toutes les étapes mesurées (filtres des contrôles resserrés). Profils de reprise (ajouté aux
écrans du super admin) : liste 0 px ; fenêtre « Nouveau profil » / « Modifier… » : 77 px de défilement du voile → 0, seule
la fenêtre défile dans son cadre (hauteur 88 vh, marges comprises).
Mesurés et corrigés le 2026-11-16 (1 536 × 890, titulaire, 0 px après correction, ni vertical ni horizontal) :
Contrôle interne › Journal fiscal (505 px en largeur : colonnes `minmax(0, 1fr) 380px` et tableaux de la colonne de droite
en `min-width: 0`), `/pilotage-financier` › Synthèse (248 px : six tuiles compactes sur une ligne, histogramme de 200 px),
Psychotropes › Alertes du registre (206 px : panneau « Wilayas de la zone » en ligne, liste des voisines de 128 px) et
› Suivi des antibiotiques (30 px : deux colonnes égales), Achats › Patients en attente et › Catalogues des grossistes
(défilement horizontal du tableau : file à droite élargie, colonnes égales), Stock › Modifier un produit (DCI et forme
tronquées : champs élargis). Fenêtre de modification de la fiche patient (157 px, boutons cachés) : fenêtre élargie
(`.fenetre-contact-large`, 1 000 px), tout tient à l'écran. `/admin/synchronisation` › État mesuré à 0 px.
`/admin/reprise` et `/admin/profils-reprise` (super admin) : non mesurés à 1 366 × 768 (mesurés à 1 536 × 890 le 2026-11-16, étape 2
exceptée, voir plus haut) ; le 2026-11-21, le mot de passe noté du compte d'essai `super.essai` est refusé : à demander au titulaire.

**Ajouté le 2026-11-16 (lot 2, à mesurer sur le poste)** : Administration › Contrôle interne › Intégrité des journaux
(`/admin/controle-interne?rubrique=integrite`) : titre et bouton « Vérifier maintenant » sur une ligne, un seul tableau en
cadre défilant (`.tableau-cadre`), page attendue à 0 px. **Mesuré le 2026-11-21** : 0 px (« Mesures du 2026-11-21 (après-midi) »).

**Ajouté le 2026-11-16 (lot 3, à mesurer sur le poste)** : Administration › Contrôle interne › Journal fiscal
(`/admin/controle-interne?rubrique=journal-fiscal`) : titre, période, ticket et boutons d’export sur une ligne ; une ligne d’état
(chaîne, compteur des tickets, conservation) ; à gauche le tableau des lignes en cadre défilant et paginé, à droite le récapitulatif
TVA et les sceaux de la période (cadre défilant). Page attendue à 0 px. **Mesuré et corrigé le 2026-11-16** (voir plus haut).

**Ajouté le 2026-11-16 (lot 6, à mesurer sur le poste)** : Achats › Commander (multi-grossistes)
(`/achats?onglet=commander`) : filtres sur une ligne, un seul tableau en cadre défilant (`.tableau-cadre`), pagination,
barre de répartition sur une ligne ; Achats › Catalogues des grossistes (`/achats?onglet=catalogues`) : profil et import
dans un panneau défilant à gauche, imports en tableau paginé à droite (`.achats-grille`). Page attendue à 0 px. **Mesurés le
2026-11-21** : Commander et Catalogues des grossistes, 0 px (« Mesures du 2026-11-21 (après-midi) »).

**Ajouté le 2026-11-16 (lot 7, à mesurer sur le poste)** : Achats › Ruptures chez les grossistes (`/achats?onglet=ruptures`) :
filtres sur une ligne, un seul tableau en cadre défilant, pagination ; Achats › Patients en attente
(`/achats?onglet=patients-attente`) et Achats › Substitution (`/achats?onglet=substitution`) : saisie et réglages dans un panneau
défilant à gauche, liste paginée et filtrée à droite (`.achats-grille`) ; bandeau « Produit redevenu disponible » de la Caisse
(`.info-bandeau`, une ligne). Page attendue à 0 px. **Mesurés le 2026-11-21** : Ruptures et Substitution, 0 px (« Mesures du
2026-11-21 (après-midi) ») ; Patients en attente mesurés avec le domaine Patients le 2026-11-18.
Patients en attente déplacés le 2026-11-18 dans le domaine Patients (`/patients/attente`, voir ci-dessous) ; l'ancienne adresse y renvoie.

**Domaine Patients mesuré le 2026-11-18** (poste lancé sur `pharmacie_test`, titulaire, thèmes sombre et clair, 1 536 × 890 et
1 366 × 768 ; défilement de la page 0 px en vertical et en horizontal, 0 px de défilement horizontal du tableau, captures regardées) :
`/patients` (Fichier des patients : six filtres sur une ligne `.filtres-liste` — à 1 366 px aussi, libellés courts « Non assuré »,
« Expirés ou bientôt expirés » —, un seul tableau en cadre défilant, 8 colonnes, téléphone sur une ligne, pagination en bas) et
`/patients/attente` (Patients en attente : même mise en page que l'ancien onglet d'Achats, saisie à gauche, file paginée à droite).

**Ajouté le 2026-11-29 (lot RSG pharmacies de garde, À MESURER sur le poste : non mesuré)** : Patients › Pharmacies de garde
(`/patients/gardes`) : bandeau de rappel d'une ligne, deux panneaux en cadre défilant (pharmacies de garde du jour de la zone, gardes de
l'officine), aucun formulaire ; page attendue à 0 px, jamais vérifiée avec un poste lancé. Afficheur client : l'accueil se resserre
(« Bienvenue » en 44 pt) pour trois pharmacies de garde au plus, sans défilement ; non vérifié sur un écran secondaire. Pastille « De garde
demain » de la barre d'état : grise, une ligne, non mesurée avec sept pastilles. Écrans du central (`/gardes`, `/mes-officines/{id}/gardes`) : voir
`docs/ecrans-central.md` (non mesurés).

**Défauts à 1 366 × 768 corrigés et mesurés le 2026-11-18** (poste compilé à part sur `pharmacie_test`, titulaire, thèmes sombre et
clair, 1 366 × 768 et 1 536 × 890, captures regardées) :
- `/caisse` en tiers payant, produit et bandeau de lot (avant : 164 px) → 0 px. En-tête du bloc client sur une rangée
  (`.bloc-client-actions` : « Réduire », Vente libre / Tiers payant), consigne `.indice` seule sur la rangée suivante ; libellé du
  panier sur une ligne ; **repli automatique du bloc client** quand l'écran déborde encore, panier à sa hauteur minimale
  (`data-repli-auto` posé par la page, déclenché par `pharma.tableaux` dans `poste.js`, jamais curseur dans le bloc ; règle dans
  regles-metier.md « Caisse en trois parties ») ; colonne de paiement resserrée sous 800 px de haut (marges 14 px). Bloc rouvert
  (F6, F5, « Modifier ») : la page peut défiler, formulaire ouvert à la demande. 1 536 × 890 : bloc ouvert, 0 px.
- Propositions de la recherche de la caisse : sur toute la largeur de `.ligne-scan` (champ et boutons), 545 px au lieu de 152 px,
  plus de défilement horizontal (produits en rupture, remplaçants).
- `/surveillance` (toutes rubriques) : menu de gauche 37 px trop haut → 0 ; « Sorties et entrées du tiroir » et « Produits
  sensibles » rangés dans le groupe « Pertes et vigilance » (groupes « Caisse » et « Stock » d'une entrée supprimés).
- `/admin/emplacements`, fiche ouverte : Rayon, Étagère et Tiroir gardaient 213 px (largeur naturelle d'un champ texte), la ligne
  passait à la ligne et « Zone » tombait sous la liste ouverte des rayons ; classe **`.achats-ligne.champs-courts`** (champs à leur
  largeur prévue, `min-width: 0`) : les cinq champs tiennent sur une ligne aux deux tailles.
- `/surveillance/risques` (Par employé) : défilait de 33 px à 1 366 × 768, tableau de 11 colonnes avec barre horizontale → 0 px,
  sans barre horizontale : titre du panneau pour les lecteurs d'écran seulement (`.visuellement-cache`, le titre de la page et la
  période le disent déjà), tableau **`.tableau.tableau-serre`** (cellules 10 × 8 px, à réserver aux tableaux d'une dizaine de
  colonnes) avec `min-width: 0`, cadre `data-hauteur-min="200"`. Onglet Jour par jour (49 px → 0) : même titre caché et même cadre de 200 px.
- N° de tickets après une restauration (2026-11-19, scripts 152 et central 025) : **Caisse**, bandeau « Contrôle de démarrage avec le
  serveur central : encaissement possible dans 1 min 58 au plus » (`bandeau-attention`, `data-champ="attente_encaissement"`, relu
  toutes les 5 s, retiré à 0) ; **Synchronisation › Réglages**, champ « Attente au démarrage (s) » sur la première rangée (explication
  dans l'infobulle) ; **Restaurations constatées**, colonne « Tickets réutilisés » (« 2 : T-017618, T-017619 », 5 n° au plus, liste
  complète dans l'infobulle). Mesurés sur l'essai de bout en bout : 0 px, sans défilement horizontal, à 1 536 × 890 et 1 366 × 768,
  clair et sombre, captures regardées (Caisse panier vide). Réglages : 119 px puis 79 px puis 19 px avant correction (champ seul sur
  une rangée, puis sur la rangée des cases, puis phrase ajoutée sous les réglages retirée).
- Administration › Synchronisation (2026-11-19, lot S6.5.4) : nouvelle rubrique **« Restaurations constatées »**
  (`?rubrique=restaurations` : tableau borné par nature, prise d'acte du titulaire au-dessous, champ « cause » avec `data-champ`) ; la
  rubrique « Intégrité au central » porte un lien « n restauration(s) » dans le titre de son panneau, ses champs sont resserrés sur une
  rangée (`.champs-courts`) et le tableau des anomalies descend à 120 px au moins (`data-hauteur-min`). Mesurées avec un résumé de
  démonstration (copie jetable, supprimée) : 0 px, sans défilement horizontal, à 1 536 × 890 et 1 366 × 768, clair et sombre, captures
  regardées (avant correction : 187 et 428 px avec les trois panneaux empilés).
- Administration › Synchronisation (2026-11-19, essai S6.5.5) : le message de réussite d'une rubrique est effacé au changement de
  rubrique (après une prise d'acte, il faisait dépasser « Intégrité au central » de 52 px à 1 366 × 768) ; rubriques mesurées avec de
  vraies données d'essai (restauration constatée, puis « Aucune anomalie ») : 0 px aux deux tailles, clair et sombre.
- Caisse : un champ ne bouge plus pendant la frappe. Les listes de propositions ouvertes sont écartées du calcul des cadres
  (`pharma.tableaux`, `poste.js`) ; « Nouveau médecin » est à droite du libellé, comme « Nouveau patient » (plus de lien qui
  apparaît sous le champ). Règle : **rien n'apparaît ni ne disparaît dans le flux d'un formulaire pendant la frappe** ; ce qui dépend
  du texte tapé va dans la liste de propositions (flottante) ou sur la ligne du libellé.

**Mutualisation des réglages mesurée le 2026-11-16 (lot M7 ; poste lancé sur deux copies jetables de la base de démonstration, titulaire, thèmes clair et sombre, 1 536 × 890 et 1 366 × 768 ; états « fixé » et « proposé » des neuf écrans, puis états mélangés ; 0 px de défilement de la page, aucun élément coupé ni chevauché, dans les 133 vues mesurées)** : écrans ajoutés `/admin/reglage-fiscal` et `/admin/reglage-tracabilite` (un panneau, aucun tableau, bouton Enregistrer à côté du titre) ; Administration › Synchronisation › Réglages mutualisés (`/admin/synchronisation?rubrique=reglages-mutualises` : tableau de 11 lignes dans son cadre, liste fermée). **Bandeau « serveur central »** (composant `ReglageCentral`, `.info-bandeau.compact.bandeau-central`, une ligne : texte à gauche, « Comparer » et « Adopter » en `.lien-bouton` à droite) sous le titre de Alertes et seuils (rubriques Péremption et Stock seulement), Motifs, Remises automatiques, Contrôle interne, Substitution, Inventaire › Seuils, Psychotropes › Alertes, Notifications › Formulaire SMS et Sérialisation ; un panneau fixé est un `fieldset.panneau` désactivé (champs grisés, même aspect). Fenêtre « Comparer » : `.voile` + `.fenetre-facture`, tableau filtré et paginé. Pour tenir avec le bandeau : un cadre défilant peut déclarer `data-hauteur-min` (minimum de hauteur posé par `poste.js` ; 240 px par défaut, inchangé) — Psychotropes (120 px : à 1 366 × 768 le tableau des règles ne montre qu'une ligne et défile) ; Contrôle interne place ses trois panneaux dans un `.cadre-defilant` ; Psychotropes garde son bouton à côté du titre (`.titre-actions-cote`) ; le texte du formulaire SMS passe de 12 à 8 lignes.

**Vérifié le 2026-11-29 (réseau d'officines, lot RS1 ; poste sur `pharmacie_test`, titulaire, clair et sombre, 1 366 × 768 et 1 536 × 890 : 0 px de défilement de la page, aucun élément hors de la fenêtre)** : Administration › Réseau d'officines (`/admin/reseau`) : panneau de localisation (quatre champs sur une ligne depuis le 2026-11-29 : wilaya, daïra et commune en saisie avec autocomplétion par le menu natif du champ, hors de la page ; adresse complète à la place de la latitude et de la longitude, script 181 ; champs de saisie de même hauteur (type texte) ; revérifié le 2026-11-29 à 1 366 × 768 et 1 536 × 890, clair et sombre, 0 px) et tableau des trois cercles affiché en entier (`cadre-unique`, cellules et champs resserrés, noms des cercles sur une ligne) ; refus « Zone géographique : renseignez au moins la wilaya » signalé sur le champ, saisie gardée.

**Réalisé, NON mesuré (2026-11-29, « go réseaux sur poste », scripts 192 et central 066)** : Administration › Réseau d'officines, onglet « Groupe et mes réseaux » : le cadre en surimpression « Mes réseaux » est remplacé par un **tableau pagine et filtré** de tous les réseaux (`.reseau-mes-liste`, cadre `.tableau-cadre` de 120 px au moins ajusté par `poste.js`, colonnes Réseau, Type, État, Réglage, actions « Régler » et « Quitter ») sous le panneau « Groupe du titulaire » ; seul le tableau défile. « Régler » ouvre la fiche d'exception (`.reseau-exception`, deux lignes de trois champs, trois boutons) **à la place de la liste** (écran fixe) ; « Quitter » ouvre la fenêtre de ressaisie du mot de passe (`FenetreMotDePasseTitulaire`, étiquette « Votre mot de passe »). Aucune capture ni mesure faite : **0 px de défilement à 1 366 × 768 et 1 536 × 890, en clair et en sombre, à vérifier** (onglet « Groupe et mes réseaux » avec 5 réseaux par défaut et jusqu'à 20 réseaux d'entraide par page ; fiche d'exception ; fenêtre du mot de passe).

**Corrigé et mesuré (2026-11-29, défaut vu par le titulaire)** : le panneau « Groupe du titulaire » occupait près de la moitié de l'écran (390 px pour une case et une ligne, texte centré) et la page défilait sous le tableau. Cause : `.panneau` est en colonne, la base `flex: 1 1 260px` de la phrase d'état s'appliquait à sa hauteur ; `.reseau-confirmation` passe en ligne (`flex-direction: row`, marges de 8 px), le message d'erreur prend toute la largeur. Liens « Régler » et « Quitter » séparés (`.actions-ligne`, 10 px, ils étaient collés « RéglerQuitter »). Bouton « Enregistrer » absent de l'onglet « Groupe et mes réseaux » (il n'y servait pas et restait grisé). Phrase d'état accordée (« 1 autre officine sur 2 a confirmé », « Groupe actif : les N officines ont confirmé »). Mesures CDP : **0 px de défilement à 1 366 × 768 et 1 536 × 890, clair et sombre**, panneau du groupe sur une ligne, tableau de 6 réseaux entièrement visible (lignes insérées pour la mesure, central de mesure sans réponse aux demandes de réseaux). Restent à mesurer : fiche d'exception et fenêtre du mot de passe avec un central qui répond.

**Refait et mesuré (2026-11-29, décision du titulaire : un seul tableau)** : Administration › Réseau d'officines sans onglets. En haut, un panneau `.reseau-entete` de deux lignes : localisation (`.reseau-lieu`, lien « Modifier ») et case du groupe du titulaire (`.reseau-confirmation`). Une troisième ligne « Réglages par défaut » (2026-11-30) : les trois catégories (`.reseau-categorie`, pastille « activé » verte ou « désactivé » neutre, lien « Régler »), hors du tableau. Puis le tableau unique paginé et filtré, seulement les réseaux qui existent au central (colonne « Catégorie » : « Réseau par défaut » ou « Réseau privé ») ; champ de recherche « Réseau » réduit (260 px au plus, à droite à côté de « État ») ; colonnes État et Réglage passent à la ligne, Réseau et Catégorie restent sur une ligne, jamais de défilement en largeur. « Régler » (lien) et « Quitter » (`lien-bouton danger`, rouge) séparés de 10 px. Fiches de localisation, de catégorie et de réseau (`.reseau-fiche`) à la place du tableau, cases sur une ligne (`.reseau-cases`), champs nombres de hauteur normale (`type="text"`). Mesures CDP avec un central qui répond (6 réseaux, catégories hors du tableau, 2026-11-30 ; champ de recherche réduit ensuite, non remesuré) : **0 px de défilement à 1 366 × 768 et 1 536 × 890, clair et sombre**, tableau, fiche de catégorie, fiche de réseau et fiche de localisation ; seul le tableau défile (191 px à 1 366 × 768). Reste : fenêtre du mot de passe (« Quitter »), non ouverte pendant la mesure.

**Réalisé, NON mesuré (2026-11-29, proposition de design n° 9, REMPLACÉ par le tableau ci-dessus)** : Administration › Réseau d'officines, cadre « Mes réseaux » (lecture seule) placé à côté du panneau « Groupe du titulaire » (`.reseau-bas`, `.reseau-mes`) : replié, il tient sur une ligne (titre, pastille du nombre de réseaux ou « indisponible » en gris, date de lecture) plus la phrase d'adhésion ; ouvert, son contenu s'affiche en **surimpression vers le haut** (`position: absolute`, 300 px au plus, défilement propre) pour ne jamais allonger la page. Ligne « Réseaux par défaut » du tableau des cercles sur deux lignes (nom, puis parenthèse en petit). **À mesurer par capture, clair et sombre, 1 366 × 768 et 1 536 × 890 (0 px de défilement de la page, cadre replié et ouvert) : le poste n'a pas pu être lancé avec ses données.**

**Vérifié le 2026-11-29 (réseau d'officines, lot RS2 ; même montage, 1 366 × 768 et 1 536 × 890, clair et sombre : 0 px de défilement de la page, aucun élément hors de la fenêtre)** : Stock › Réseau d'officines (`/reseau`) : rubrique « Chercher un produit » (champ produit avec 8 produits proposés au plus, boîtes souhaitées, « Chercher » ; refus « Synchronisation non activée » sous le panneau) et rubrique « Qui a consulté mon stock » (tableau paginé dans son cadre défilant). Tableau des réponses non montré (aucun serveur central réel relié à cette base) : à mesurer à l'essai avec le central.

**Vérifié le 2026-12-12 (« go stock réseau », scripts 239 et central 130 ; copie d'essai m108 et central m105, titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768)** : Réseau d'officines › « Stock du groupe » (choix de l'officine, liste de 167 produits, liste filtrée), « Dans mes réseaux » (cascade : groupe en quantité, réseau privé « Majorité (au moins la moitié de 5 boîte(s)) » ; recherche dans un réseau privé : « Majorité »), « Qui a consulté mon stock › Listes de mon stock », Administration › Réseau d'officines › fiche « Groupe du titulaire » (case « Les officines du groupe peuvent voir tout mon stock ») : **0 px de défilement de la page et 0 px en largeur partout**. Premier passage : la liste du stock défilait de 40 px à 1 366 × 768 (panneau défilant autour du tableau, pagination cachée) ; corrigé : titre du choix retiré (libellés suffisants), le tableau seul défile (hauteur posée par `poste.js`) et la pagination reste visible sous lui. Nouveau code sans style en ligne (classes `.reseau-stock-*` et `.reseau-vues-choix` en fin de `app.css`) ; liste déroulante seulement pour les officines du groupe (valeurs bornées). Outil `demo-tracodex/outils/essai-stock-reseau.mjs`, captures `C:\MesAtlassian\essai-v28-captures\2026-12-12-stock-reseau\`.

**Réalisé, NON mesuré (2026-11-29, commandes saisonnières, script 191)** : Administration › Saisons et commandes (`/admin/saisons`) : quatre rubriques (Saisons, Dates annoncées, Coefficients par famille, Bornes et avance), chacune un seul panneau dans le cadre commun des écrans d'administration ; tableaux dans leur cadre défilant (`.tableau-cadre`, hauteur ajustée par `poste.js`), familles de produits paginées et filtrées ; Achats › Commandes › À commander : colonne « Saison » (infobulle du calcul, focus clavier), filtre d'état « À renforcer (saison) » et une ligne de note quand des produits n'ont pas de coefficient ; barre d'état : pastille grise « Ramadan dans 4 semaines : 12 à renforcer ». **À mesurer sur le poste (0 px de défilement à 1 366 × 768 et 1 536 × 890, clair et sombre, rubriques, note des produits sans coefficient, pastille de la barre) : aucune capture ni mesure n'a été faite, aucun navigateur ni poste n'étant lancé pour ce lot.**

**Ajouté le 2026-11-16 (lot 8, à mesurer sur le poste)** : Administration › Psychotropes et antibiotiques
(`/admin/psychotropes`, rubriques « Alertes du registre » : un tableau de 4 règles ; « Suivi des antibiotiques » : deux
panneaux côte à côte, chaque tableau en cadre défilant et paginé). Registre : nouvelle rubrique « Alertes forcées »
(`/stock/registre?rubrique=forcages`, liste paginée et filtrée par le serveur) ; ligne des filtres des inscriptions avec
« Prescripteur (export) » et trois boutons PDF, Excel, CSV (à vérifier : tient-elle sur une ligne ?). Caisse : fenêtre
« Alerte du registre des psychotropes » (voile). Alertes du registre et Suivi des antibiotiques **mesurés et corrigés le 2026-11-16**
(voir plus haut) ; ligne des filtres du registre et fenêtre de la Caisse : à vérifier.

**Ajouté le 2026-12-16 (lot 2 du connecteur Chifa, script 261, À MESURER sur le poste : non mesuré)** : Réglages › Chifa › Durées et posologies
(`/admin/traitements-chifa`) : deux panneaux (durée générale, réglage par produit avec recherche), une ligne par produit réglé ; page attendue
à 0 px avec peu de produits, jamais vérifiée avec un poste lancé (une longue liste de produits réglés peut défiler). Fenêtre « Liste CHIFA » de la
Caisse : colonnes Durée (boutons 3, 7, 10, 14, 21 j et « autre ») et Posologie ajoutées, avertissement de quantité sous la ligne ; non mesurée
(elle défile déjà dans son cadre).

### Écran trop chargé : menu vertical de rubriques

Un écran qui empile trop de panneaux est découpé en **rubriques**, avec le menu vertical de l'Administration (même rendu :
liens à gauche, rubrique active au texte et aux bords gauche et bas en bronze : décision du titulaire du 2026-12-14).

**Le menu de gauche liste les écrans du domaine** (composant `NavDomaine`, docs/navigation.md) : titre du domaine (gris,
majuscules), puis ses écrans ; l'écran affiché est écrit en vert, ses rubriques en retrait dessous (13 px), la rubrique affichée
avec le bandeau ambre. Un écran garde ses rubriques et son résumé (`nav-resume`) en les passant à `NavDomaine` ; il ne liste
jamais lui-même les autres écrans. Accueil : tuiles cliquables (`.tuile.tuile-lien` : toute la carte ouvre l'écran, bordure verte au
survol, seul « … → » souligné). Même règle pour les écrans du central : toutes leurs tuiles sont des liens `.tuile.tuile-lien`
(bordure verte au survol, contour de focus au clavier, infobulle qui dit où la tuile mène ; ecrans-central.md § 3 septies).

**Tuiles navigables (règle du 2026-11-21, tout le poste)** : toute tuile est navigable, vers son écran de détail ou l'écran le
plus proche ; infobulle (`title`) qui dit où elle mène ; non cliquable seulement sans le droit d'ouvrir la cible. Trois écritures,
même rendu que l'accueil (bordure verte au survol et au focus clavier, clair et sombre, aucun style en ligne) :
- composant `TuileLien` (`Lien`, `Infobulle`, `Explication`, `Classe`, `DroitsRubrique`) : rend `a.tuile.tuile-lien` si
  `AccesEcrans.PeutOuvrir` (même contrôle que le menu et la garde de la mise en page : droits de l'écran, écrans réservés,
  écrans du super admin) et, s'il y a lieu, l'un des droits de la rubrique visée ; sinon un `div.tuile` (chiffre seul, pas de lien
  mort). Rubrique ou filtre passés dans l'adresse quand l'écran cible en accepte (`?rubrique=`, `?onglet=`) ;
- lien vers une rubrique de l'écran affiché (ex. Alertes « Ruptures » → `./?rubrique=stock`) : le filtre est appliqué ;
- filtre d'un tableau du même écran, sans adresse : `button.tuile.tuile-lien` (`type="button"`, `title`, `aria-pressed` ; filtre
  appliqué : bordure verte). Ex. résultat d'inventaire, compte du titulaire, fiche d'un prêt, stock dormant.
Test d'architecture `TuilesNavigablesTests` : une tuile `class="tuile"` qui n'est ni l'un ni l'autre fait échouer la construction.

Compléments (2026-11-13) : **compteurs** du travail en attente dans le menu du haut (fond blanc, chiffre vert ; rouge si urgent)
et à gauche (`.compteur.neutre`, ou `.compteur` si urgent) ; le menu du haut reste sur une ligne (`nowrap`, 8 px de marge par
domaine). **Étape suivante** sous une liste vide : un seul bouton principal « … → » (`.action-suivante`), centré dans une cellule
de tableau. **Produit ou lot cliquable** : rendu des noms de contact (souligné en pointillé). **Aide** : rond « ? » de 30 px à
côté du titre, panneau de 380 px à droite (titre vert 17 px, liste courte, raccourcis en gris, « Guide complet » et « Fermer »).

**Le menu est collé au bord gauche de la fenêtre** (demandé le 2026-11-13) : colonne de 272 px sur toute la hauteur (240 px jusqu'au 2026-12-08), de l'en-tête
à la barre d'état, fond `--menu-fond` et filet `--menu-filet` à droite, élément actif `--menu-actif` ; la page n'est plus centrée ni limitée à 1 280 px, le contenu
prend toute la largeur restante (32 px d'écart avec la colonne). Tout vient de `.page.admin` et `.page.avec-menu` dans `app.css` :
aucun écran n'a de style propre pour cela. Les écrans sans menu vertical restent centrés (1 280 px au plus).

**Bandeau ambre : toujours sur l'écran ou la sous-rubrique affichés, et sur eux seuls.** Dans l'Administration, l'écran affiché qui a
des sous-rubriques (Alertes et seuils, Utilisateurs et droits…) devient une **rubrique repliable** (composant `GroupeMenu`), comme
les groupes des autres menus : un bouton qui replie ou déplie ses sous-rubriques ; sa sous-rubrique affichée porte le bandeau. Les autres écrans de l'Administration restent des liens. Utilisé par l'Administration (`.admin`, `.admin-nav`,
`.admin-contenu`, composant `NavAdmin`), la Trésorerie, Dettes et créances, Stock, Alertes, Registre, Inventaire, Achats, Rapports,
Contrôle interne (composant `NavControleInterne`, commun aux anomalies et aux pertes et vigilance), le Guide et la Caisse (composant
`NavCaisse`, commun à la vente, à l'annulation ou au retour, au règlement d'un crédit, à l'état de la caisse, à la relève et à la clôture ;
une action qui n'est pas un écran, comme ouvrir le tiroir, demande une confirmation dans le menu) (classes génériques ci-dessous).

```html
<div class="page avec-menu">
    <nav class="nav-laterale" aria-label="Rubriques de …">
        <a href="ecran?rubrique=…" class="active" aria-current="page">Rubrique <span class="compteur">2</span></a>
        …
        <div class="nav-resume"><span class="detail">Solde du coffre</span><strong>…</strong></div>
    </nav>
    <div class="contenu-rubrique">
        <div class="titre-page"><div><h1>Écran · Rubrique</h1><p class="sous-titre">…</p></div></div>
        <section class="panneau">…</section>
    </div>
</div>
```

- La rubrique est **dans l'adresse** (`?rubrique=…`) : « Retour » revient à la rubrique précédente (voir `navigation.md`).
- `.compteur` (rouge) à côté d'une rubrique : nombre de choses qui attendent ou sont en alerte (caisses à verser, chèques à remettre,
  alertes), absent à zéro. `.compteur.neutre` (gris) : simple nombre de lignes (patients, grossistes…), affiché même à zéro.
- **Rubriques repliables (décision du titulaire du 2026-11-27)** : toute rubrique qui a des sous-rubriques (nom du domaine, écran
  affiché déplié, groupe comme « À recevoir », thème ou écran de l'Administration) est un bouton (composant `GroupeMenu`,
  `.groupe-menu-titre`) qui replie ou déplie ses sous-rubriques. Chevron `.chevron-menu` « › » replié, « ⌄ » déplié, **à droite de la
  ligne** depuis le 2026-12-08 (après le libellé et son compteur, petit et gris ; le picto est en tête de ligne) ; `aria-expanded`,
  `aria-controls`, Entrée et Espace, focus visible. Par défaut déplié (thèmes de l'Administration : seul celui de l'écran affiché). Le
  choix de l'employé est gardé tant que le poste est ouvert (`EtatMenus`) ; un groupe replié qui contient l'élément affiché se rouvre à
  l'arrivée sur un autre de ses éléments. Titre en petites capitales grises, en vert quand il contient l'élément affiché ; mêmes
  hauteurs que les anciens titres de groupe ; rubriques du groupe en retrait (`class="sous-rubrique"`). Depuis le 2026-12-08, les
  écrans des domaines n'ont plus de rubriques dans le menu (onglets, ci-dessous) : leurs liens n'ont plus de chevron. Plus aucun titre de groupe statique (`.nav-groupe-titre`), vérifié par `ChevronsMenusTests`.
- **Rubriques des écrans en onglets (décision du titulaire du 2026-12-08, « ok pour tous les écrans »)** : sur Gestion du stock,
  Inventaire, Registre, Alertes, Trésorerie, Financements, Dettes, Rapports, Tableau de bord financier, Contrôle interne et Achats,
  les rubriques ne se déplient plus sous l'écran dans le menu de gauche : elles sont des **onglets sous le titre** (`NavDomaine
  Onglets="true"` les envoie dans `OngletsDomaine`, placé juste après le `.titre-page`). Le menu de gauche ne garde que les écrans du
  domaine, sur un niveau, sans chevron, et les résumés (`Resume`). Chaque onglet garde son adresse (`?rubrique=…`). Libellé court dans
  l'onglet (`OngletsDomaine.Court` : « Entrées », « Remises auto », « Balance »…), nom complet en infobulle. Achats : un écran du Stock
  (menu de gauche du Stock, plus d'entrée dans le menu principal, même jour). Domaine d'un seul écran : pas de menu de gauche. Écran à deux niveaux (Alertes, Dettes, Rapports, Contrôle interne, Achats) : les
  groupes sont les onglets (`GroupeMenu EnOnglet`, l'onglet mène à la première rubrique du groupe), les rubriques du groupe affiché
  sont dessous. **Hiérarchie visible** (demande du titulaire du même jour : « le menu prime sur les pastilles ») : 1er niveau en
  languettes majuscules grasses posées sur une barre d'accent de 3 px, l'onglet affiché plein (`--accent`, texte `--sur-accent`)
  avec le filet bronze du menu principal (`inset 0 -3px 0 var(--ambre)`) ;
  2e niveau en bandeau `.puces-ecran` clair (`--accent-clair`) accroché sous la barre, liens en casse normale sans bulle ni bordure,
  le lien affiché sur fond `--surface` souligné d'ambre. Rien n'y ressemble aux puces de filtre de la page (7 jours, En stock…).
  **Plus de titre au-dessus des onglets** (même jour, le titre répétait la ligne du menu de gauche et l'onglet affiché) : les onglets
  sont l'en-tête de l'écran ; le `h1` reste pour les lecteurs d'écran (taille nulle). Le texte qui explique la partie affichée
  (`.sous-titre.texte-onglet`), le « ? », les options et les boutons de l'écran sont **à l'intérieur de l'onglet** : sous la barre
  (et sous le 2e niveau), texte à gauche, « ? » et boutons à droite. Règle commune en CSS (grille sur le parent d'un `.titre-page`
  suivi des onglets, et sur `.admin-contenu` à onglets) ; les Réglages ont le même dessin d'onglets. **Toujours une seule ligne** :
  barre et 2e niveau sans retour à la ligne, onglets resserrés selon la largeur de la fenêtre (moins de 1 480 px, puis 1 300 px — écran de 1 280 : 12,5 px, marges 5 à 11 px —, puis 1 230 px ; pas de requête de conteneur, interdite par
  `CaisseOrdonnanceRepliableTests`), en
  dernier recours abrégés (« … »). **Infobulle sur chaque onglet et chaque lien du 2e niveau** (même jour) : nom complet, suivi de
  ce que contient la partie quand l'écran la décrit (`OngletsDomaine.Bulle(libellé, sous-titre)`).
  **Listes d'un écran** (même jour) : des puces qui changent tout l'écran sont des onglets (`.onglets-ecran.onglets-domaine.onglets-vue`,
  boutons `role="tab"`) : Chifa (six listes, libellés courts, nom complet en infobulle) et Bordereaux Chifa. Restent des puces : les
  filtres d'une liste (Factures › Suivi, périodes) et les choix d'un formulaire ou d'une fiche (type de mouvement, prêteur, opération).
- **Caisse (même décision)** : la colonne de la caisse reste verticale ; elle commence par **CAISSE** (majuscules grasses,
  `a.entree-caisse`, « Ouvrir la caisse » tant qu'elle est fermée), l'écran ouvert à l'arrivée ; « Patients en attente » n'y est plus
  (il est dans le menu principal).
- `.nav-resume` sous le menu : un seul chiffre utile partout dans l'écran (ex. solde du coffre), facultatif.
- Le titre reprend l'écran et la rubrique (« Trésorerie · Mouvements ») ; le sous-titre dit à quoi sert la rubrique.
- **Administration : menu à deux niveaux.** Sous l'écran affiché, ses sous-rubriques (`admin/…?rubrique=…`, déclarées dans
  `NavAdmin`, en retrait et plus petites) ; une seule partie à la fois. Le titre devient « Écran · Sous-rubrique ». Un formulaire
  d'ajout ou de modification trop long pour tenir sous sa liste a sa propre sous-rubrique (ex. Notifications › Ajouter ou modifier).
- **La rubrique est lue dès l'ouverture de l'écran** (dans `OnInitialized`, avant tout chargement) : le titre affiché pendant le
  chargement est déjà le bon, il ne change pas sous les yeux.
- **Le lien affiché reste visible dans le menu** : `NavAdmin` fait défiler le menu de gauche jusqu'à lui (au plus près, sans
  faire défiler l'écran) à l'ouverture, au changement de sous-rubrique et au redimensionnement de la fenêtre (`pharma.voirLienActif`).
- Réglages nombreux (seuils) : groupés par thème en colonnes, une ligne par réglage, libellé à gauche et petite valeur à droite
  (`.reglages-groupes`, `.reglage-ligne`), pour tenir sans défilement.
- Valeurs en lecture seule sur une ligne (état d'un service) : `.achats-ligne.ligne-lecture` (étiquettes alignées en haut),
  étiquette `.etiquette-champ`, pastille ajustée à son texte (`.champ > .pastille`, jamais étirée). Titre long avec boutons :
  `.titre-page.titre-actions-cote` garde les boutons à droite, le sous-titre passe à la ligne.

## Hiérarchie du texte

| Rôle | Balise ou classe | Taille | Couleur |
| --- | --- | --- | --- |
| Titre de page | `h1` | 26 px, gras 600 | accent (vert) |
| Sous-titre de page | `.sous-titre` | 14 px | texte secondaire (gris) |
| Titre de panneau | `h2` | 17 px, gras 600 | texte |
| Sous-titre de section, dans un panneau | `h3`, `.sous-titre-panneau` | 15 px, gras 600 | texte |
| Information principale | texte courant, cellules de tableau | 15 px | texte |
| Information secondaire explicative | `.detail` | 13 px | texte secondaire (gris) |
| Note de bas d'écran | `.pied-page` | 13 px, filet au-dessus | texte secondaire (gris) |
| Étiquette de champ | `label` dans `.champ` ; `.etiquette-champ` pour une valeur en lecture seule | 13 px | texte secondaire (gris) |
| En-tête de tableau | `th` dans `.tableau thead` | 12 px, majuscules, gras 600 | texte 3, bandeau `--surface-2` souligné de 2 px |
| Liste vide | `.vide` | 15 px | texte secondaire (gris) |

Une seule police : Poppins. L'information principale n'est jamais en gris ; une explication, une précision ou une aide à la
saisie n'est jamais en blanc ni plus grosse que le texte qu'elle accompagne.

## Fonds

| Élément | Variable | Remarque |
| --- | --- | --- |
| Page | `--fond` | le même sur tous les écrans |
| Panneau, cadre de tableau | `--surface`, bordure `--bordure`, coins 12 px, marge intérieure 20 px | classe `.panneau`, `.tableau-cadre` |
| En-tête de tableau | `--surface-2` | |
| Bandeau d'information | `.info-bandeau` | information à lire avant d'agir |
| Bandeau d'attention | `.bandeau-attention` | mise en garde |
| Erreur, réussite | `.erreur`, `.succes` | résultat d'une action |

Thème clair adouci (2026-11-15) : jamais de blanc pur pour les grandes surfaces, qui fatiguait l'œil. Page `--fond` #EEE9E1 (beige),
panneaux et champs `--surface` #F7F4EE (blanc cassé chaud), en-têtes de tableau `--surface-2` #F0EBE3, bordures `--bordure` #E0D8CB.
Colonne du menu vertical (2026-11-18, choix du titulaire « grès » : le blanc cassé fatiguait l'œil) : `--menu-fond` #E3DBCE, élément
actif `--menu-actif` #CDE4E0 (avec la barre ambre), filet `--menu-filet` #D2C7B6 ; en thème sombre ces variables reprennent
`--surface`, `--accent-clair` et `--bordure` (inchangé).
Seuls le logo, les images (ordonnances) et les pastilles de l'en-tête vert restent en blanc. Le thème sombre ne change pas.

Les couleurs passent toujours par les variables (`var(--…)`) : c'est ce qui fait fonctionner les thèmes clair et sombre.

**Vert de l'interface = vert du logo Tracodex** (décision du titulaire, 2026-11-18 ; avant : vert #0E5A32) :

| Variable | Clair | Sombre | Usage |
|---|---|---|---|
| `--accent` | #0F766E | #0F766E | fond des boutons principaux, en-tête, « À payer » (texte blanc : contraste 5,47) |
| `--accent-fonce` | #0B5D57 | #99F0E0 | survol des boutons ; texte des messages de réussite |
| `--accent-clair` | #E3F3F0 | #123A36 | fonds légers (réussite, survol des menus, élément actif en sombre) |
| `--accent-trait` | #99D3CB | #1F5F59 | bordures vertes |
| `--accent-texte` | #0C655E | #2DD4BF | liens, titres et texte vert (contraste ≥ 5 sur le menu « grès » en clair, 8,7 en sombre) |
| `--menu-actif` | #CDE4E0 | (`--accent-clair`) | élément actif du menu vertical |
| `--graphique` | #0D9488 | #14B8A6 | barres des graphiques |

**Bronze : le rendu de monnaie** (demande du titulaire, 2026-11-18) : `--bronze` #8A5A24 / #E3A869 (sombre), `--bronze-fond`
#F5EADB / #2E2317, `--bronze-trait` #C99A64 / #7A5530. Caisse : dès qu'il y a de la monnaie à rendre, le montant (`.rendu-caisse.a-rendre`,
30 px, cadre de 2 px) et son libellé « Rendu » passent en bronze ; après l'encaissement, « Rendu : … » est rappelé en bronze, 22 px
(`.rendu-vente`). Contrastes : 4,95 en clair, 7,4 en sombre. Le bronze est réservé au rendu.

Le texte vert est un peu plus foncé que le logo : #0F766E ne fait que 3,99 sur le menu « grès ». L'**ambre reste #E08A1E**
(#F0A040 en sombre) : l'ambre du logo (#F59E0B) ne ferait que 2,55 sous l'en-tête vert, contre 3,1. Mêmes valeurs dans l'application
mobile (`mobile.css`, `theme-color`, manifeste), le titre des PDF (#0C655E), le titre des e-mails de notification (#0C655E) ; écran du
client sur fond « encre » #102A33 (texte #CCEEEA). Fonds neutres du thème clair (beige, « grès ») inchangés.
**Thème sombre sur l'« encre » du logo** (2026-11-18 ; avant : gris-vert #121915…) : `--fond` #0D1A20, `--surface` #132329,
`--surface-2` #182B32, `--bordure` #29414A, `--bordure-2` #1F343C, `--bordure-champ` #45616B, `--texte` #E4EEF0, `--texte-2`
#AFC3C8, `--texte-3` #C8D7DA, `--info-fond` #21363E, `--texte-inactif` #7C9097 (mêmes valeurs dans `mobile.css`) ; contrastes
égaux ou meilleurs qu'avant (texte secondaire 8,8, texte vert 8,7, texte inactif 4,8 sur `--surface`). Vérifié le
2026-11-18 à 1 536 × 890, clair et sombre, captures avant et après (Accueil, Caisse, Stock, Achats, Emplacements, Contrôle interne :
0 px de défilement).

## Contrôles

**Champs côte à côte alignés (2026-12-08, demande du titulaire)** : les cases de saisie d'une même ligne sont toujours au même niveau,
même quand un libellé passe sur deux ou trois lignes. Règle commune dans `app.css` : `.champ` aligne sa case en bas (un libellé long
remonte) ; dans une grille `.tuiles` dont un champ porte une note sous la case (`.tuile-note`), chaque champ est une sous-grille
libellé / case / note, la case reste alignée même si une note passe sur deux lignes ou manque. Aucun réglage écran par écran. Contrôle
sur les 129 adresses du poste aux deux tailles : `demo-tracodex/outils/alignement-champs.mjs` (0 défaut le 2026-12-08 ; avant : Caisse et
contrôle › Règles, Ordonnances Qarib › Réglage, Saisons et commandes › Règles, Réglages fiscaux, Tracodex Qarib › Fiche publique).

| Contrôle | Classe | Hauteur |
| --- | --- | --- |
| Bouton d'action | `.btn` | 44 px, coins 8 px |
| Action principale de l'écran | `.btn .btn-principal` | 44 px |
| Action irréversible | `.btn .btn-danger` | 44 px |
| Filtre, période, onglet | `.puce` | 44 px, coins 8 px (décision du titulaire du 2026-12-14 : « carré partout » ; plus de pilules) |
| Action dans une ligne ou une phrase | `.lien-bouton`, `.lien` | texte seul |
| Champ, liste déroulante, date | sans classe, dans `.champ` | 44 px, coins 8 px, texte 15 px |
| Champ dans une cellule de tableau | sans classe | 36 px, coins 6 px |
| Texte libre du central (motif, faits, réponse ; 2026-11-30) | composant `ZoneTexte` (`textarea.zone-texte`), dans `.champ` | 4 lignes (110 px) à 8 lignes (198 px), texte 15 px, coins 8 px ; compteur `.detail .compteur-saisie` dessous, `.texte-attention` dès 90 % |
| Pied de liste | composant `Pagination` | boutons et liste de 36 px |

Seule exception de taille : « Encaisser » à la caisse (`.btn-large`, 52 px).

**Hauteur commune sur une rangée** (décision du titulaire du 2026-12-14 : « la hauteur des boutons alignés sur le même écran doit être
identique », « y compris les menus ») : sur une même rangée (barre d'actions, en-tête, ligne patient, ligne du libellé produit,
onglets, sous-menus, barres de filtres), boutons, étiquettes, puces, listes déroulantes **et entrées de menu** ont la même hauteur :
44 px. Les entrées d'un même menu ont toutes 44 px (libellé sur une ligne, `nowrap` ; un libellé trop long est raccourci dans le menu,
nom complet au titre de l'écran) : menu de gauche, onglets, sous-menus et boutons de l'en-tête. Exceptions de la charte gardées, jamais
mêlées à d'autres hauteurs sur une rangée : « Encaisser » 52 px, champs de tableau 36 px, pagination 36 px. Les résumés du menu de
gauche (`a.nav-resume`, montant et libellé) ne sont pas des entrées et gardent leur hauteur (décision du titulaire du 2026-12-14). Contrôle :
`demo-tracodex/outils/hauteurs-rangees.mjs` (éléments cliquables d'une même rangée, centres à ± 4 px, et entrées de chaque menu) sur
70 adresses du poste aux deux tailles : avant 174 menus hors règle par taille (menu de gauche 39 px, onglets 39 px, sous-menus 32 px,
en-tête 37 et 38 px) ; après 0 rangée mélangée et 0 menu hors règle, menu de gauche sans débordement ; défilement : 0 px partout, À payer › Grossistes compris
(son tableau accepte 140 px, `data-hauteur-min="140"`, décision du titulaire du 2026-12-14 ; 79 px avant).

**Relief vert au repos, sélection en bronze** (décision du titulaire du 2026-12-14) : règle commune aux entrées du menu de gauche, aux
onglets, aux sous-menus, aux boutons de la ligne produit et aux étiquettes et boutons de la ligne patient :

| État | Fond | Texte et picto | Bords |
| --- | --- | --- | --- |
| Repos | `--menu-entree` | `--accent-texte` | filet fin `--accent` en haut et à droite ; bord gauche 4 px et bord bas 3 px `--accent` (ombres intérieures) |
| Survol, focus | `--accent-clair` | `--accent-texte` | mêmes bords |
| Clic | inchangé | inchangé | mêmes bords, aucun déplacement |
| Sélectionné (entrée ouverte, onglet affiché, `aria-pressed`, `aria-expanded`, `aria-current`, `aria-selected`, `aria-checked`, radio cochée) | **inchangé** (fond du repos, aussi au survol) | `--bronze-selection` | filet fin `--bronze-selection` ; bord gauche 4 px et bord bas 3 px `--bronze-selection-bord` (2026-12-15) |

Seule la couleur change entre les états : aucune mesure ni position de texte ne bouge (mesuré : 0 décalage). Boutons et puces hors de
ces menus : au repos, leur règle propre (`.btn`, `.puce`) ; sélectionnés : fond du repos (`--surface`), texte et bords gauche et bas en
bronze. Contraste du texte `--bronze-selection` : 4,52 en clair sur `--surface` (2026-12-15 ; `--bronze` donnait 5,36), 7,75 en sombre. Jamais touchés :
boutons principaux, rouges, désactivés (pointillés), étiquette « médecin exigé ». **Groupes de boutons et d'onglets** (décision du titulaire du 2026-12-14 : « le style du bouton est à mettre à jour ») : même relief au repos
et même sélection (texte et bords gauche et bas en `--bronze`, fond du repos) pour les rubriques en boutons (`.groupe-rubriques` :
Ordonnances Qarib, Échanges, Réseau de stock ; l'onglet affiché porte `aria-current="page"` ou `aria-pressed="true"`, plus de
`.btn-principal`), les boutons bascule (`.btn[aria-pressed]`, ex. « Page » / « Largeur » de la lecture d'ordonnance), les puces
(filtres, périodes, choix), les onglets d'affichage (`.onglets-vue`), les onglets de la connexion, les niveaux des rôles (`.niveaux`) et
les cartes de rôle (`.carte-role`). 44 px, coins 8 px, 8 px entre deux. Plus aucune sélection pleine (vert foncé, texte blanc).
Restent à leur règle : cases à cocher, boutons radio et interrupteurs (contrôles natifs, pas des boutons) ; puces de `.choix-regle`
(36 px, choix dans une ligne de réglage) ; boutons principaux, rouges et désactivés.

**Relief + ombre de la sélection** (décisions du titulaire du 2026-12-15 : « le bouton sélectionné avance légèrement, les autres
reculent », option « Relief + ombre », partout ; puis « les boutons qui reculent et qui avancent doivent rester alignés ») : aucun
déplacement, l'effet passe par le relief seul (règle commune en fin de `app.css`, jetons et `color-mix` seulement).
- **Sélectionné** (mêmes sélecteurs que la sélection bronze) : bords bronze gardés, ombre portée `--ombre-choisi` en plus, vers le
  bas seulement (`0 6px 8px -4px`, noir bleuté à 45 % en clair, noir à 75 % en sombre) ; fond inchangé.
- **Les autres entrées du même groupe** : relief aplati (`--filet-plat` : bord gauche 2 px et bas 1 px en ombres intérieures, au lieu
  de 4 et 3 px), sans ombre, texte `--accent-texte` à 85 % (`color-mix` vers transparent) : contraste mesuré 4,58 en clair et 6,12 en
  sombre (≥ 4,5). Au survol, au focus et au clic : relief normal.
- **Menu du haut** (fond vert) : texte blanc et contour bronze seul gardés ; seule l'ombre s'ajoute ; ses voisins ne changent pas.
- Seul `box-shadow` change (ni `transform`, ni `margin`, ni `border-width`) : haut, bas et gauche identiques au pixel entre le
  sélectionné et ses voisins (mesuré : 0 px d'écart). Transition de 120 ms, aucune avec `prefers-reduced-motion: reduce`.

**Bronze de la sélection plus clair, thème clair seulement** (décision du titulaire du 2026-12-15) : jetons propres à la sélection,
déclarés en tête d'`app.css` ; la règle commune de fin de fichier n'emploie que ces jetons. Le rendu de monnaie à la caisse (`--bronze`
`#8A5A24`, `--rendu-*`) ne change pas ; le thème sombre garde ses valeurs (`#E3A869` pour les trois jetons).

| Jeton (thème clair) | Valeur | Emploi | Contraste |
| --- | --- | --- | --- |
| `--bronze-selection` | `#9C6327` | texte, picto et filet fin de la sélection (menus, onglets, sous-menus, boutons, puces, cartes de rôle) | 4,52 sur `--surface` `#F7F4EE` |
| `--bronze-selection-bord` | `#B5762F` | bord gauche 4 px et bord bas 3 px de la sélection (`--filet-choisi`), filet de la zone active de la caisse (patient ou produit) | 3,42 sur `--surface` |
| `--bronze-selection-entete` | `#E3A869` | contour (filet fin, bords gauche et bas) du domaine ouvert du menu du haut et du bouton « Réglages » | 2,62 sur le vert `--accent` (1,08 avant) |

**Listes ouvertes : même rendu que les propositions pendant la frappe** (décision du titulaire du 2026-11-30, poste et central, règles
communes dans les deux `app.css`, aucun écran modifié) :
- **Liste déroulante** (`select` à un choix) : stylée par le moteur (`appearance: base-select`, WebView2 du poste et Edge ou Chrome
  récents). Liste ouverte sur `--surface`, bordure `--bordure`, coins 10 px, ombre, comme `.suggestions` ; ligne survolée sur
  `--accent-clair` ; ligne choisie sur `--accent-clair`, en gras, liseré `--accent-trait` ; jamais de coche ni de blanc sur blanc.
  Champ fermé : texte centré en hauteur, flèche à droite (`::picker-icon`) toujours visible, même dans un champ étroit (le texte trop
  long passe dessous). Navigateur sans `base-select` : liste du système aux couleurs du thème. Listes à plusieurs choix (`multiple`,
  `size`) : inchangées.
- **Liste de valeurs** (ancienne `datalist`) : le champ porte `data-liste="<id de la datalist>"` au lieu de `list` ; `poste.js` et
  `ecrans.js` montrent une liste `.suggestions .propositions-liste` (320 px au moins, une ligne par valeur, partie tapée surlignée,
  10 au plus, flèches, Entrée, Échap) ; le texte tapé reste accepté. Jamais `list=` (la liste du système est blanche et ne se règle pas).
- **Calendrier maison** (champs date, date et heure et, depuis le 2026-12-17, mois ; le calendrier de Windows ne se règle pas ; aucun champ
  semaine ; Tracodex Qarib n'a aucun champ date) :
  `poste.js` et `ecrans.js` ouvrent `.suggestions .calendrier-maison` (296 px) au clic dans le champ, à Alt + flèche bas ou F4 :
  mois et année en tête avec flèches « ‹ › » (grisées quand le mois voisin est hors des bornes `min`, `max`), semaine du lundi au
  dimanche (« lu … di »), jours de 36 px ; aujourd'hui entouré (`--accent-trait`), date choisie en gras sur `--accent-clair` avec
  liseré, jour en avant au clavier sur `--accent-clair`, jours hors des bornes grisés et non cliquables ; pied « Aujourd'hui » et
  « Effacer ». Clavier : flèches (jour, semaine), Page préc. / Page suiv. (mois), toujours dans les bornes ; Entrée choisit, Échap ferme.
  La saisie au clavier dans le champ reste possible et le calendrier la suit. Date et heure : l'heure saisie est gardée (00:00 si
  aucune). **Posé au-dessus de toute la page** (recette du 2026-12-17) : le calendrier est ajouté à `body`, en `position: fixed`,
  `z-index: 1000` (au-dessus des fenêtres `.voile`), placé contre le champ ; jamais raccourci par le calage des listes (`placer()` l'ignore),
  jamais coupé par un cadre défilant ni recouvert par la suite du formulaire. Sous le champ, ou au-dessus quand la place manque (jamais
  sous l'en-tête ni sur la barre d'état du poste) ; suit le champ quand un cadre défile, se ferme si le champ sort de la vue. Icône du thème
  (`img/icone-calendrier-clair.svg`, `-sombre.svg`, variable `--icone-calendrier` ; fichier servi par le site, le central refusant les
  images « data: »), icône du système masquée.
  **Champ heure** (titulaire, 2026-12-17 : sélecteur d'heure maison) : même cadre ; l'heure choisie en tête (« Heure » si vide), « Heures »
  de 00 à 23 puis « Minutes » de 5 en 5, 6 cases par ligne ; un clic sur l'heure garde les minutes saisies (00 sinon), un clic sur les
  minutes ferme ; pied « Effacer » et « OK » ; Entrée et Échap ferment, les flèches restent au champ (saisie au clavier, toute minute).
  Icône d'horloge du thème (`img/icone-heure-clair.svg`, `-sombre.svg`, variable `--icone-heure`). Vérifié au poste : Notifications
  (heure du rapport), Sauvegardes (heure), Contrôle interne (ouverture) ; 08 puis 30 donne 08:30.
  **Champ mois** (titulaire, 2026-12-17 : « il faut qu'il soit maison partout », choix « grille des 12 mois ») : même cadre, mêmes couleurs ;
  l'année en tête avec « ‹ › » (grisées quand toute l'année voisine est hors des bornes), les 12 mois abrégés (« janv. » … « déc. ») sur
  3 lignes de 4 cases de 44 px ; mois en cours entouré, mois choisi en gras sur `--accent-clair` ; pied « Ce mois-ci » et « Effacer ». Clavier :
  ← → d'un mois, ↑ ↓ de 4 mois, Page préc. / Page suiv. d'une année. Le champ mois a le même cadre que les champs date (44 px, bordure, fond).
  Vérifié le 2026-12-17 au poste : Personnel (mois de la liste) et Chifa › non traitées (mois de la facture), choix au clavier compris.
- Mesures (2026-11-30, 1 366 × 768, clair et sombre) : liste ouverte capturée (Réseau d'officines « État », Gardes du central),
  propositions de commune, du stock et des pharmacies de garde ; 0 px de défilement sur 13 écrans du poste à 1 366 × 768 et
  1 536 × 890, clair et sombre, et sur les gardes du central. Calendrier maison : ouvert, clavier et choix vérifiés au poste
  (Rapports) et au central (gardes, date et date et heure), captures clair et sombre, 0 px de défilement.
  Après le correctif du 2026-12-17 : 43 calendriers ouverts sur 26 écrans du poste (onglets et formulaires « Nouveau… »), aucun jour
  coupé ni recouvert (avant : Factures › Nouvelle facture, Du / Au, coupés par le cadre ; Personnel, jours débordant du fond) ; gardes du central.

**Accessibilité du poste** (revue de design n° 8, 2026-11-29 ; règles communes en fin de `app.css`, aucun style en ligne) :
- **Focus visible** : contour `--focus` de 3 px, décalé de 2 px, sur tout élément cliquable (boutons, liens, onglets, champs,
  cases), clair et sombre. **`--focus`** (décision du titulaire du 2026-12-15) : ambre plus foncé en clair, `#B86408` (contraste 3,93 sur
  `--surface`, 3,57 sur `--fond` ; l'ambre `#E08A1E` donnait 2,45, sous le seuil de 3) ; en sombre `#F0A040` (même valeur que `--ambre`).
  `--ambre` reste celui des filets et repères. Exceptions : l'en-tête vert garde un contour blanc (l'ambre y est trop peu contrasté) et le champ de la
  palette de recherche (cadre déjà marqué).
  **Champs de saisie** (décision du titulaire du 2026-12-15 : « le contour des inputs lors du clic, rends-le un peu fin ») : même ambre,
  **1,5 px décalé de 1 px** (affiné encore le 2026-12-15 sur demande du titulaire ; 2 px auparavant) (champs texte, nombre, date, recherche, téléphone, e-mail, listes déroulantes, zones de texte) ; boutons,
  liens, onglets, cases et radios gardent 3 px (navigation au clavier). Contour (`outline`), pas bordure : aucune hauteur ne change.
  Contraste de `--ambre` mesuré : clair `#E08A1E` 2,45 sur `--surface`, 2,22 sur `--fond`, 2,26 sur `--surface-2` (sous le seuil de 3
  pour un contour, déjà le cas à 3 px) ; sombre `#F0A040` 7,54 / 8,27 / 6,86.
- **Formulaires « Nouveau patient »** (décision du titulaire du 2026-12-15, caisse et Patients › Fichier) : étiquette visible au-dessus de
  chaque champ, sans texte grisé à la place.
- **Cases à cocher et boutons radio** : zone de clic de 32 × 32 px (`input[type=checkbox|radio]`, tracé de 18 px au centre, bordure
  `--texte-2`, coche blanche sur `--accent`). La zone déborde par une marge de −7 px : elle ne pousse rien, aucune hauteur de ligne
  ne change. Une étiquette `.case` fait au moins 32 × 32 px et se clique en entier.
- **Textes indicatifs** (`placeholder` : « aucun », « stock min. », « 1 à 20 »…) : gris `--texte-2`, jamais `--texte-inactif`, réservé
  aux éléments désactivés (menu grisé, élément annulé).

## Listes et fenêtres

- **Règle des listes, valable sur tous les écrans** (demandée par le titulaire du projet le 2026-11-13) : tout tableau dont le
  nombre de lignes peut grandir avec l'activité (ventes, patients, produits, lots, factures, journaux, historiques…) est
  1. **paginé** avec le composant `Pagination` (10 lignes par défaut, taille réglable en bas, toujours visible) : le nombre
     total de lignes est toujours affiché, et les totaux sont calculés par le serveur sur toutes les pages ;
  2. **filtré** par des filtres au-dessus du tableau (`.filtres-liste`, voir plus bas), appliqués par le serveur ;
  3. **retenu par « Retour »** : filtres et page (`Historique.Suivre` / `Historique.Restaurer`) ;
  4. **défilant dans son cadre** : c'est le tableau qui défile, jamais l'écran. La hauteur du cadre (`.tableau-cadre`) est
     ajustée à la place qui reste dans la fenêtre (`pharma.tableaux` dans `wwwroot/js/poste.js`, automatique) et la ligne
     d'en-tête reste visible pendant le défilement.

  Seuls échappent à la pagination les tableaux **bornés par nature**, dont la taille ne dépend pas de l'activité : contenu
  d'un document (lignes d'une facture, d'un bon, d'un retour), réglages (droits par rôle), rayons, synthèses (échéancier,
  tableau par jour d'un rapport), résultats d'une recherche plafonnée (médecins). Exceptions choisies par le pharmacien
  le 2026-11-13 : **utilisateurs** (court en pratique), levée le 2026-12-05 : la liste des employés est paginée et filtrée par le
  serveur ; organismes payeurs et emplacements sont paginés et filtrés par le serveur depuis le 2026-11-15 (décision du
  titulaire). La matrice des droits par rôle reste entière (bornée) avec un filtre par module. Le test d'architecture
  `ListesTests` (`tests/Pharma.Architecture.Tests/ListesTests.cs`) liste ces exceptions avec leur raison et refuse tout
  nouveau tableau qui n'y est pas et n'est pas paginé.
- **Pagination par le serveur ou à l'écran.** Une liste que le serveur plafonnait (« les 20 derniers ») est paginée par le
  serveur, sans plafond (journal des sauvegardes, historique des inventaires, ventes de la caisse, patients en crédit). Une
  liste que le serveur renvoie déjà complète et de taille modérée est filtrée et paginée à l'écran (produits bloqués, seuils
  saisis, grossistes des seuils, produits à vérifier, écarts et feuille d'inventaire, balance du registre, livraisons
  comptées, sauvegardes à restaurer, contrôles de reprise) ; le filtre de texte ignore majuscules et accents
  (`RechercheTexte` côté poste, seule fonction de comparaison des écrans, `TexteRecherche` côté serveur). Le total vient de la
  même requête que les lignes (`count(*) OVER ()`, `PaginationSql`). Une liste n'est lue que lorsque sa rubrique est affichée.
- **La page reste valide.** Quand la liste raccourcit (ligne traitée, filtre, données changées avant « ← Retour »), le pied de
  liste ramène la page à la dernière qui existe : jamais de tableau vide avec « Page 2 sur 1 ». Changer de produit, de période
  ou de session (registre, reprise) repart de la première page et, pour la reprise, sans filtres ; une relecture de la même
  feuille (comptage d'un lot, scan) garde filtres et page. Un filtre ne porte jamais sur la valeur en cours de saisie dans la
  même ligne (ex. « délai de reprise à renseigner » : valeur enregistrée), pour que la ligne ne disparaisse pas sous le curseur.
- **Règle des listes déroulantes, valable sur tous les écrans** (filtres comme saisies ; demandée le 2026-11-13) :
  - **valeurs peu nombreuses et bornées** (employé, poste, grossiste, organisme, banque, statut, type, rayon, motif…) : une
    **liste préremplie**, jamais une saisie libre ; valeurs prises dans les données (par exemple les employés présents dans le
    journal ou sur la période) ;
  - **valeurs sans fin** (patient, entreprise cliente, produit, médecin, lot, n° de facture ou de BL…) : **jamais une liste de
    toutes les valeurs**, mais un **champ de recherche avec propositions** : propositions dès 2 lettres (dès la 1re pour un
    produit), 10 au plus, sans tenir compte des majuscules ni des accents, flèches haut et bas, Entrée pour choisir, Échap pour
    fermer, message « Aucun … pour « saisie » » quand rien ne répond ; le choix fait s'affiche avec un lien « Changer ». Dans
    un filtre de tableau, le tableau suit la saisie (filtre sur une partie du nom) avant même qu'une proposition soit choisie.
  - **Composant commun (2026-11-18) : `ChampSuggestions`** (`src/Pharma.Desktop/Composants/Mise/ChampSuggestions.razor`), à utiliser pour
    tout nouveau champ avec propositions ; ne pas recopier de liste à la main. Règles qu'il applique : propositions dès `LettresMin`
    lettres (2 ; 1 pour un produit ; 0 en valeur libre seulement, pour un champ à valeurs très courtes dont toutes les valeurs sont
    proposées dès l'entrée dans le champ : rayon d'un emplacement), 250 ms après la dernière touche, réponses périmées ignorées, **10 au plus**, comparaison sans
    accents ni majuscules, partie tapée surlignée (`mark`), flèches haut et bas **circulaires**, Entrée choisit, Échap ferme la liste
    **sans vider le champ** (un second Échap efface la recherche, `poste.js`), message « Aucun … pour « … » », accessibilité combobox
    (`role="combobox"`, `aria-expanded`, `aria-controls`, `aria-activedescendant`, `role="listbox"` / `option`), liste de classe
    **`.suggestions`** (obligatoire : `poste.js` s'en sert pour Échap et pour le calcul des cadres). La liste ne sort jamais du bas
    de la fenêtre ni du cadre qui défile autour du champ : raccourcie, ou ouverte vers le haut s'il reste moins de 160 px dessous
    (`poste.js`). Le composant ne prend jamais le curseur de lui-même (seul `poste.js` met le curseur dans la première recherche de
    l'écran) ; en valeur libre le champ est de type `text`, jamais pris pour la recherche de l'écran.
    - **Deux modes** : `ModeSuggestions.ChoixObligatoire` (une entité ; `Choix` = libellé choisi, affiché avec « Changer » qui
      appelle `OnEfface` ; `ChangerPermis="false"` pour une entité imposée) et `ModeSuggestions.ValeurLibre` (`@bind-Valeur`, valeurs
      déjà saisies, le texte tapé reste accepté, rien de présélectionné, pas de message quand rien ne répond).
    - **Paramètres** : `Id`, `Rechercher` (`Func<string, Task<(List<T>, string?)>>`, signature des méthodes d'`ApiClient`), `TexteDe`,
      `DetailDe` (seconde ligne), `Complement` (gabarit à droite : montant, pastille), `Mode`, `LettresMin`, `LibelleAucun`,
      `ComplementAucun`, `LibelleListe`, `Libelle`, `Requis`, `Invalide` (aria-invalid), `Style`, `Cadre` (faux : seulement le champ
      et sa liste dans un conteneur `.recherche` du parent), `Type`, `TexteInitial`, `OnChoisi`, `OnTexte`, `OnEfface`, `OnFocus` ;
      tout autre attribut (`data-champ`, `data-raccourci`, `aria-label`, `placeholder`, `class`, `maxlength`, `disabled`) est posé
      tel quel sur le champ (le test `ChampsObligatoiresTests` lit les `data-champ` écrits dans l'écran).
    - **Dérivés** : `ChoixPatient` et `ChoixMedecin` (choix obligatoire, 10 propositions, sans accents) ; `ValeursSaisies`
      (valeur libre, `Champ` = clé de la liste blanche du serveur, `GET /api/suggestions/{champ}?q=`, docs/regles-metier.md
      « Suggestions pendant la frappe » ; `ValeursDeDepart` facultatif : valeurs usuelles proposées après celles de la base, sans
      doublon, quand elles contiennent la saisie, ex. les formes d'un produit). Exemple :
      `<ChoixPatient Id="ti-patient" Libelle="Patient remboursé" Requis="true" data-champ="patient" Choix="@(p is null ? null : ChoixPatient.Nom(p))" OnChoisi="x => p = x" OnEfface="() => p = null" />`
      ou `<ValeursSaisies Id="nm-specialite" Champ="specialite_medecin" @bind-Valeur="fiche.Specialite" aria-label="Spécialité" maxlength="120" />`.
    - **Mise en avant** (revue 2026-11-18) : une proposition mise en avant par les flèches ou la souris reste en avant à l'arrivée
      d'une nouvelle réponse si elle y figure encore (même élément, ou même texte et seconde ligne), sinon rien n'est en avant
      (jamais un autre élément) ; chaque frappe et la fermeture du composant (`IDisposable`) annulent l'attente en cours ; le
      nombre de propositions est annoncé aux lecteurs d'écran (`aria-live="polite"`, classe `.visuellement-cache`).
    - `ChoixProduit` reste un composant à part (16 usages) ; paramètre **`PremierSurEntree`** (vrai par défaut) : Entrée pendant
      une recherche en attente prend le premier résultat (douchette) ; **`PremierSurEntree="false"` partout où ce n'est pas un
      scan de comptoir ou de réception** (Entrée affiche la liste à jour sans rien choisir : jamais un produit non vu) ;
      **`PremierSurEntreeSiCode="true"`** sur un écran où l'on tape et où l'on scanne (Achats › Commandes, 2026-11-18) : Entrée
      prend le premier résultat seulement si le texte ressemble à un scan (8 à 14 chiffres, ou Data Matrix GS1 « 01 » + 14 chiffres). Le
      panier de la caisse garde sa propre liste (scan, volet Chifa) avec les flèches, `role="none"` sur ses `<li>`.
    - **Filtre « Produit » d'un tableau : `FiltreProduit`** (2026-11-18, `src/Pharma.Desktop/Composants/Mise/FiltreProduit.razor`) :
      valeur libre (`@bind-Valeur`), champ de type `search` (il reste la recherche de l'écran), propositions du catalogue dès la
      1re lettre ; le tableau suit chaque touche, choisir une proposition met le nom commercial dans le filtre. Propositions selon
      le droit (`stock.consulter` : `api/produits`, sinon `caisse.vendre` : `api/caisse/produits`, sinon aucune). **Pas de
      propositions** pour un filtre qui porte aussi sur un n° de lot, un code-barres ou un laboratoire : saisie libre telle quelle.
  - Exemples : choix du produit (composant `ChoixProduit`), du patient et du médecin à la caisse, du patient et de l'entreprise dans
    l'éditeur de facture, filtre « Tiers » de Dettes et créances (recherche pour patients, factures clients et organismes des
    bordereaux, demandée le 2026-11-13 ; liste pour grossistes et effets).
- **Tout tableau paginé a des filtres au-dessus** (`.filtres-liste` : grossiste ou tiers, statut ou type, période « Du » / « Au »,
  recherche selon le tableau), appliqués par le serveur pour que le total et les pages les suivent, avec un bouton
  « Tout afficher » dès qu'un filtre est actif et un message « Aucun … pour ces filtres » quand rien ne répond.
  Seul écart : Seuils par produit, filtres dans la colonne de gauche (demande du titulaire du 2026-11-20, voir « Seuils par produit revu »).
- **Retour à l'écran précédent** (`docs/navigation.md`) : tout écran avec des filtres ou une pagination déclare son état à
  l'historique (`Historique.Suivre` et `Historique.Restaurer`) ; tout nouvel onglet passe par l'adresse (`?onglet=…`).
- **Bouton mis en évidence au survol et au clavier** (`.btn`, `.puce`, automatique) : bord et texte verts, fond vert clair et
  halo ; bouton principal plus foncé ; bouton rouge plus foncé avec halo rouge. Aucun effet sur un bouton inactif, jamais
  d'agrandissement.
- **Texte cliquable mis en évidence** (liens, `.lien`, `.lien-bouton`, nom de contact) : vert, gras et souligné au repos ; au survol ou au clavier, fond vert clair arrondi et soulignement plein ; inactif : gris sans soulignement (`.lien-bouton:disabled` : `--texte-inactif`, curseur interdit ; 2026-11-30 : « Disponible ailleurs » grisé, sa cause en une ligne à côté en `.message-reseau`, 12 px `--texte-2`, et dans l'infobulle). **Sauf les menus verticaux** (`.admin-nav`, `.nav-laterale`, 2026-11-26, décision du titulaire) : jamais soulignés ; l'écran ouvert se signale par son fond et son trait ambre, le survol par le fond vert clair. L’en-tête vert garde son texte blanc.
- **Relief des tableaux** (automatique avec `.tableau`, rien à ajouter dans un écran) : bandeau d'en-tête souligné, trait
  vertical léger entre les colonnes, une ligne sur deux teintée, ligne survolée mise en avant (contour vert et ombre ; jamais d'agrandissement, qui ferait apparaître une barre de défilement dans le cadre du tableau), pied de total séparé par un
  trait de 2 px. Valable en thème clair comme en sombre.
- **La taille de page se règle en bas du tableau**, toujours visible même pour une liste courte ou vide : 5, 10, 20, 30, 50,
  100 ou 200 lignes, 10 par défaut (`Pagination.TailleParDefaut`, `DemandePage.TailleParDefaut`).
- Un relevé propre à un tiers (dette d'un patient, dette envers un grossiste) permet de changer de tiers depuis ses filtres,
  sans quitter le relevé ; la période et le type choisis sont gardés.
- Le détail d'un élément d'une liste s'ouvre dans une fenêtre au-dessus de la liste (`.voile` et un panneau), fermée par
  « Fermer », la touche Échap, ou un clic à côté quand aucune saisie n'est en cours.

### Fenêtre d'export protégé et rapport d'intervention (2026-12-13, lot « export »)

Deux fenêtres `.voile` communes, sans style en ligne. **Export protégé** (`FenetreExportProtege`, posée une fois dans la mise en page, classe `.fenetre-export`, 520 px au plus) : demandée par un écran avant
chaque export de données (`DemandesExport`) ; un seul champ « Votre mot de passe » (obligatoire, focalisé à l'ouverture), boutons « Exporter » et « Annuler ». Refus : la fenêtre reste ouverte,
le message du serveur s'affiche (`.erreur`), seul le mot de passe est à ressaisir ; la saisie de l'écran qui a demandé l'export n'est jamais touchée. **Rapport d'intervention**
(Administration › Sécurité de la base › Interventions, classe `.fenetre-rapport`, 760 px au plus) : texte du rapport dans `.texte-rapport` (retours à la ligne gardés, défilement dans son cadre, 50 % de la hauteur au plus), bouton « Fermer ».
Pastilles de la barre d'état du titulaire : « Base : N connexion(s) hors logiciel » (rouge), « Base : rôles non séparés » (rouge), « Base : relevé limité » (orange), un clic ouvre Administration › Sécurité de la base.

## Erreurs de saisie

- Un champ obligatoire vide ou invalide passe en rouge (`Obligatoire.Classe` et `aria-invalid="true"`), et le message d'erreur
  s'affiche dans un bloc `.erreur` (`role="alert"`).
- L'erreur est toujours mise sous les yeux, sur tous les écrans, par `wwwroot/js/erreurs.js` : après un clic, l'écran défile
  jusqu'au premier champ en rouge, y place le curseur et affiche le message dans une bulle à côté ; sans champ en rouge, il
  défile jusqu'au message, qui clignote. Un écran n'a rien à ajouter pour en profiter : il lui suffit de marquer ses champs
  avec `aria-invalid` et d'afficher ses messages avec la classe `.erreur`.
- **Bulle seulement après une tentative (2026-11-20)** : `aria-invalid="true"` déclenche la bulle **et place le curseur** ; il ne
  se pose donc qu'après une tentative de validation (clic sur le bouton, F12 à la caisse : drapeau `controle` / `alerter…`), ou sur
  une saisie déjà fausse (caractère interdit, confirmation complète différente), jamais à l'apparition d'un champ ni pendant la
  frappe. Le champ obligatoire vide est en rouge tout de suite (`Obligatoire.Classe`), sans bulle. Un champ dont le bouton reste
  grisé tant qu'il est vide n'a pas de bulle du tout. Le curseur dans un bloc empêche aussi son repli automatique (caisse à
  1 366 × 768).
- **Panneau flottant ouvert depuis le menu de gauche** (aide de la caisse) : la colonne du menu passe au-dessus du contenu
  (`app.css`, `:has(.panneau-aide)`), comme pour une fenêtre `.voile` ; sinon le contenu le recouvre.
- **Erreurs du serveur** : une règle qui vise un champ le désigne (`throw new RegleMetierException(message, "montant")`) ; la réponse
  d'erreur porte ce nom (`ErreurDto.Champ`) et le poste met en rouge le champ qui porte `data-champ="montant"` (dans la fenêtre
  ouverte au premier plan, sinon dans la page). Un contrôle fait sur le poste sans aller au serveur passe par le même chemin :
  `erreur = Api.SignalerChamp("montant", "…")`. Noms en minuscules avec soulignés (`montant`, `email`, `motif`, `nom_patient`…).
- **Tout champ obligatoire** (libellé `requis`) porte `aria-invalid` (contrôle sur le poste) ou `data-champ` (désigné par le
  serveur) ; et tout nom de champ utilisé par le serveur existe en `data-champ` sur un écran. Les deux règles sont vérifiées par
  `tests/Pharma.Architecture.Tests/ChampsObligatoiresTests.cs`.
- **Une saisie refusée ne vide jamais les champs (2026-11-21, demande du titulaire)** : après un refus (« Enregistrer », e-mail
  d'essai, contact, ordre, message…), l'écran revient avec ce qui avait été saisi ; seuls le **mot de passe** et le **code de
  confirmation** sont à ressaisir. Poste : les formulaires Blazor gardent leurs valeurs (ne pas les remettre à zéro sur une erreur).
  Écrans du central (formulaires envoyés puis page rechargée) : `wwwroot/js/ecrans.js` garde les valeurs du formulaire envoyé pour
  l'onglet (`sessionStorage`, jamais dans l'adresse, jamais au serveur ni au journal) et les remet si la page revient avec
  `?erreur=` ; `?ok=` les efface. Jamais gardés : champs `password`, cachés, `code`, `mot_de_passe`, `confirmation`, jeton
  anti-falsification.

## Chargement

- **Écran, panneau ou fenêtre dont les données arrivent** : composant `<Chargement />` (roue qui tourne et texte, par défaut
  « Chargement… » ; `Texte="Calcul du rapport…"` pour préciser). Jamais un simple texte « Chargement… ».
  Il n'apparaît qu'au bout de 0,4 s : un écran qui charge vite passe directement à son contenu, sans éclair du message
  (changement d'écran sans clignotement).
- **Pas de clignotement au changement d'écran** :
  - message « Aucun… » (`.vide`) invisible pendant ses 0,3 premières secondes : si les données arrivent avant, il n'apparaît jamais ;
  - une partie qui se remplit en plusieurs lectures reste cachée (`visibility: hidden`, la place est gardée) jusqu'à la première
    lecture complète, puis apparaît d'un coup (ex. Achats › Bons de commande) ;
  - la barre fine du haut, une fois affichée, reste au moins 0,6 s et ne s'éteint qu'après 0,25 s sans appel.
- **Tout appel au serveur de plus de 0,3 s** (filtre, page suivante, enregistrement…) : barre fine ambre en haut de la fenêtre,
  affichée automatiquement par la mise en page (`BarreChargement`, appels comptés par `AppelsEnCours`). Un écran n'a rien à
  ajouter. Un appel plus rapide n'affiche rien, pour éviter le clignotement ; des appels enchaînés gardent la barre allumée.

## Barre d'état

- Une bande fixe de 32 px en bas de la fenêtre, sur tous les écrans et tous les postes (`Composants/Mise/BarreEtat.razor`, maquette
  validée le 2026-11-21). **Éléments fixes**, toujours affichés, en texte 13 px gris (`.element-etat`) : voyant « Connecté » /
  « Serveur injoignable » à gauche, poste · vendeur connecté (`.identite-etat`, 260 px au plus, « … » au-delà), date et heure à droite
  (`.element-etat.droite`, version dans l'infobulle). Le nom de la base n'y figure pas (Administration › Sauvegardes).
- **Pastilles** (`.pastille` dans `.barre-etat`, zone `.pastilles-etat` qui coupe ce qui dépasse) : seulement s'il y a une
  information ; 22 px de haut, rayon 11 px, 12,5 px. Trois niveaux, jetons de la charte (clair et sombre, aucune couleur écrite en dur) :
  gris « à traiter » (fond `--texte-2` à 12 %, texte `--texte`, 500) ; orange `.attention` « à surveiller » (`--attention-fond`,
  `--attention`, 600) ; rouge `.anormal` « anomalie » (`--urgent-fond`, `--urgent`, 600). Bouton quand l'employé a le droit d'ouvrir
  l'écran (souligné et contour `--accent-texte` au survol et au clavier), texte simple sinon. Règles d'affichage : regles-metier.md
  « Barre d'état : éléments fixes et pastilles ».
- **« À traiter (N) ▾ »** (`.pastille.groupe`, hors de la zone des pastilles) : dès qu'une pastille orange ou rouge s'affiche, les
  grises y sont regroupées ; petite liste (`.liste-etat`, `role="dialog"`, `aria-expanded`, `aria-controls`) posée au-dessus de la
  barre, alignée à droite du bouton, fermée par Échap (le curseur revient sur le bouton), un clic dehors (`.fond-liste-etat`
  transparent sur toute la fenêtre) ou le choix d'un écran. Au plus 4 anomalies visibles ; le bouton prend la couleur de l'anomalie la
  plus grave rangée dans la liste.
- **Pastille « Message »** (reste du lot S7.3, 2026-11-21) : pastille grise, toujours cliquable ; elle ouvre une petite fenêtre
  (`.fenetre-message-etat`, `role="dialog"`) posée au centre au-dessus de la barre, 520 px au plus, fond `--surface`, bordure
  `--bordure`, texte sur plusieurs lignes (`white-space: normal`), boutons de la charte (« Fermer » principal, « Ne plus afficher » et
  « Ordres du central » en contour) ; fermée par Échap (curseur posé sur « Fermer » à l'ouverture), un clic dehors ou « Fermer ». Au-delà
  de 6 pastilles grises, toutes passent dans « À traiter ». **Non mesurée** à ce jour.
- La barre ne passe jamais à la ligne : `white-space: nowrap`, `overflow-x: clip` (la liste peut s'ouvrir au-dessus). Aucun style en
  ligne (taille, couleur, hauteur) dans la barre. **Mesurée le 2026-11-21** (page de mesure avec le vrai app.css et les polices Poppins)
  : une ligne à 1 366 × 768 et 1 536 × 890, clair et sombre, dans le cas le plus chargé de la maquette (4 anomalies et « À traiter (4) » :
  205 px libres à 1 366), avec 4 anomalies rouges et « À traiter (8) » (4 px libres à 1 366) et avec 6 pastilles grises sans regroupement
  et un nom long (17 px libres à 1 366).

## Tiers et fiche contact

- **Tout nom de tiers affiché dans une ligne est cliquable** : patient, grossiste, organisme, entreprise cliente, employé. On
  l'écrit avec le composant `<LienContact Type="…" Id="…" Nom="…" />` (types : `patient`, `grossiste`, `organisme`, `client`, `employe`) ;
  sans identifiant, le nom reste du texte simple. Le lien garde la taille et la couleur du texte qui l'entoure, souligné en
  pointillé.
- Le clic ouvre la **fiche contact**, une fenêtre unique posée dans la mise en page (`FenetreContact`), au-dessus de tout, y
  compris d'une autre fenêtre : coordonnées, situation (dette, factures ouvertes, rôle…) et raccourcis vers les écrans du tiers
  que l'employé a le droit d'ouvrir. Fermeture par « Fermer », Échap ou clic à côté.
- Une liste, une requête ou un échange qui affiche un nom de tiers transporte aussi son identifiant, pour que le nom soit
  cliquable. Ne pas placer un lien de contact à l'intérieur d'un autre bouton.

## Contrôle

Avant de livrer un écran : le comparer à un écran d'Administration (par exemple Sauvegardes), dans les deux thèmes. Le relevé
de styles fait le 10 novembre 2026 sur les 21 écrans donnait, après alignement, les mêmes valeurs partout pour chaque ligne du
tableau « Hiérarchie du texte ».

### Code d'accès à distance (S7.2b, 2026-11-21)

`.code-acces-distant` (Administration › Synchronisation › Accès à distance) : code montré une seule fois, en grand (32 px, chasse fixe,
espacé), couleurs par variables (`--surface-2`, `--accent-texte`, `--bordure`) donc lisible en clair et en sombre ; champs de la ligne
`.achats-ligne` avec `.champ-compte-distant` et `.champ-bouton`. Aucun style en ligne dans la rubrique. **Mesurée le 2026-11-21** (voir « Mesures du
2026-11-21 (Synchronisation › Accès à distance, poste relié au central) »).

### Mesures du 2026-11-21 (S7.2a, écrans du titulaire au central)

Compte `titulaire.dev`, officine de développement rattachée par un code de la console ; Edge sans fenêtre, 1 366 × 768 et 1 536 × 890,
clair et sombre : « Mes officines », « Rattacher une officine », tableau de bord (13 tuiles sur deux rangées), journal des accès de
l'officine : **0 px** partout ; un titulaire renvoyé de `/officines` (écran de l'éditeur) arrive sur « Mes officines ».

### Mesures du 2026-11-21 (barre d'état : éléments fixes et pastilles, application lancée)

Poste lancé sur `pharmacie_test` (API 5081), comptes `titulaire` et `vendeur`, 1 366 × 768 et 1 536 × 890, clair et sombre :
barre de 32 px sur une ligne, **0 px** de débordement, 0 px de défilement de page. Titulaire : « Sauvegarde : disque absent »
(rouge), « Caisse depuis le 18/11 à 20:44 » (orange), « À traiter (4) » (10 ventes en attente, 1 produit revenu, 12 Chifa à
déposer, 2 traites à payer). Vendeur : mêmes alertes, « À traiter (2) » (ventes en attente, produit revenu), sauvegarde en texte
simple (pas de droit sur l'écran). Liste « À traiter » ouverte vers le haut dans la fenêtre ; Échap la ferme et rend la main au bouton.

### Mesures du 2026-11-21 (S7.3, vue d'ensemble et ordres du titulaire au central)

Compte `titulaire.dev`, 1 366 × 768 et 1 536 × 890, clair et sombre : « Mes officines », « Vue d'ensemble », « Ordres à distance »
(état « droit non accordé ») : **0 px**. Défaut corrigé : le tableau de la vue d'ensemble (12 colonnes) défilait horizontalement à
1 366 px, colonne « Ordres en attente » coupée → dernier contact sous le nom de l'officine, en-têtes courts (« CA jour », « Mois préc. »,
« Péremption »…), montants sur une ligne (`.tableau-ensemble`) : 0 px horizontal et vertical. Mesurés ensuite le 2026-11-21 : rubrique
« Accès à distance » du poste (section suivante) et ordres avec le droit accordé (1 366 × 768, essai de bout en bout, statut « Appliqué ») : 0 px.

### Mesures du 2026-11-21 (Synchronisation › Accès à distance, poste relié au central)

`pharmacie_test` reliée au central de développement, compte `titulaire`, 1 366 × 768 et 1 536 × 890, clair et sombre. Défaut
corrigé : la page défilait (205 px à 1 366, 99 px à 1 536) → les deux panneaux (code, comptes rattachés) dans un cadre défilant
(`.cadre-defilant.cadre-empile`, comme les autres sous-rubriques) : **0 px** de page ; la zone « Droits » ou « Retirer », ouverte
sous le tableau, est amenée dans le cadre (`pharma.voirZone`) et reste entièrement visible aux deux tailles.

### Mesures du 2026-11-21 (après-midi)

`pharmacie_test`, compte `titulaire` (et `titulaire.dev` au central), 1 366 × 768 et 1 536 × 890, clair et sombre.

- **Central, `/mes-officines/reglages`** (S7.4) : défilait (35 px à 1 366 × 768, 104 px avec un message ; 62 px à 1 536 × 890 avec un
  message) → hauteur du cadre posée par `ecrans.js` (`data-hauteur-restante`) au lieu de `calc(100vh - 330px)` : **0 px** partout. Tableau
  « Propositions envoyées » : défilement horizontal, colonne Statut cachée → texte qui passe à la ligne : **0 px**.
- **Poste, Réglages mutualisés** avec une proposition en attente : **0 px** aux deux tailles, clair et sombre.
- **Poste, page de Connexion** : défilait de 53 px à 1 366 × 768 avec le message « … a quitté le poste » → marges resserrées
  (`.page.connexion`) : **0 px** dans les trois états (code comptoir, mot de passe, super admin).
- **Achats › Commander** : accord du texte corrigé (« 10 produits cochés chez 4 grossistes »).
- **Mesurés à 0 px de page** : Achats › Commander (le tableau seul défile), Catalogues des grossistes, Ruptures chez les grossistes,
  Substitution, Contrôle interne › Intégrité des journaux, Sérialisation DataMatrix, 2e serveur ; ordres à distance avec le droit
  accordé (1 366 × 768, essai de bout en bout, statut « Appliqué »).
- **Non mesurés** : `/admin/reprise` et `/admin/profils-reprise` à 1 366 × 768 (mot de passe noté du compte `super.essai` refusé ; ne
  pas réessayer, risque de blocage ; à demander au titulaire).

### Mesures du 2026-11-21 (fin d'après-midi : reprise, cadres du poste, S7.5)

- **Reprise de données** (super admin `super.essai`, API lancée avec `SuperAdmin__Fichier`) : défilait de 55 px à 1 366 × 768 →
  en-tête resserré (`.page-reprise`), aide d'une ligne, tableau « Reprises précédentes » à 160 px au plus bas (`data-hauteur-min`) :
  **0 px** ; Profils de reprise : 0 px ; 1 536 × 890 : 0 px ; clair et sombre.
- **`poste.js`, correction des cadres** : quand l'écran déborde encore, la réduction part de la hauteur **réelle** du cadre (et non de
  sa hauteur permise, parfois plus grande que son contenu : la réduction restait sans effet) et passe au cadre suivant si le plus grand
  est à son minimum (8 essais au plus). Contre-mesure sur 20 écrans (accueil, caisse, stock, achats, finances, patients, pilotage,
  synchronisation, sauvegardes, utilisateurs…) aux deux tailles : 0 px, sauf deux défauts anciens corrigés ci-dessous.
- **Caisse › État de la caisse** : la 5e tuile passait seule en 2e ligne (65 px à 1 366) → toutes les tuiles sur une ligne
  (`.tuiles-etat-caisse`) : 0 px.
- **Pilotage financier › Synthèse** : 9 px à 1 366 × 768 → histogramme de 76 px sous 800 px de haut : 0 px.
- **S7.5, lignes absentes** (central) : rubrique de l'éditeur (`?rubrique=absentes`, les deux officines), tableau de bord du titulaire
  (14 tuiles sur deux rangées) : 0 px aux deux tailles, clair et sombre ; vue d'ensemble : le tableau à 11 colonnes défilait de 51 px
  sur le côté → cellules resserrées (`.tableau-ensemble`, 5 px) : 0 px horizontal et vertical. Aucune ligne absente sur les deux
  officines de développement (état « 0 » vu, état avec lignes non provoqué).

### Vérifications du 2026-11-21 (soir) : tuiles de la Reprise et des Rapports

- **Reprise, étape 5 (Vérification)** : 3 px de défilement à 1 366 × 768 (colonne sans cadre) → marge du bas de la page Reprise 6 px :
  0 px aux deux tailles, clair et sombre. La tuile vers `#t-verif` amène la section en haut de son cadre, sans faire défiler la
  page, l'assistant reste sur sa reprise et son étape. À l'étape 4 (section non affichée), les tuiles restent des chiffres.
- **Période gardée** : Rapports en « Mois » → tuile Retours → `?rubrique=retours` toujours en novembre 2026 ; Pilotage financier en
  « Semaine » → tuile Marge → `?rubrique=marges` sur la même semaine.

### Mesures du 2026-11-21 (soir) : envoi des codes et contacts des comptes (central, éditeur)

- `/envoi-codes` : avec un message, la page défilait de 101 px à 1 366 × 768 (colonne des consignes Gmail) → zone à deux colonnes
  dont la hauteur est posée par `ecrans.js` (`data-hauteur-restante`), chaque panneau défilant en lui-même ; `ecrans.js` rend en
  outre à la zone l'espace resté libre sous la page. **0 px** aux deux tailles, clair et sombre, avec et sans message.
- `/comptes` et `/comptes?compte=…` (formulaire ouvert) : 0 px ; en-tête de l'éditeur à 4 liens sur une ligne.
- Contre-mesure de `/mes-officines/reglages` (même mécanisme) : 0 px avec et sans message.

### Mesures du 2026-11-25 (soir) : Caisse, encaissement en suspens après une panne du serveur

Bandeau « Encaissement interrompu par la panne du serveur… » (`bandeau-attention`, `data-champ="renvoi_encaissement"`, bouton « Annuler le
renvoi automatique ») au-dessus des colonnes de la Caisse ; panier et paiement figés par l'attribut `inert` (opacité 0,6, rien de masqué).
Mesuré sur le poste d'essai (titulaire, panier d'une ligne, suspens réel) : **0 px** à 1 366 × 768 et 1 536 × 890, clair et sombre ; mention
« renvoyée automatiquement après la panne du serveur » dans le bandeau de la vente encaissée : 0 px à 1 366 × 768 en sombre. Première version en
`bandeau` (rouge d'erreur) remplacée : une attente n'est pas une erreur.

### Mesures du 2026-11-26 : Administration › Postes autorisés, résultat d'une action

Le message « Poste … renommé en … » (et toute erreur ou réussite de l'écran) s'empilait sous le titre : **37 px** de débordement à
1 366 × 768, le tableau étant déjà à sa hauteur minimale (un seul poste). Il s'affiche désormais **à la place du sous-titre**
(`.sous-titre.texte-reussite`, couleur `--accent-texte` ; erreur en `.texte-urgent`, `data-champ="resultat"`) : la hauteur de l'écran ne
change pas. Mesuré sur le poste d'essai (titulaire, message affiché après un vrai renommage) : **0 px** à 1 366 × 768 et 1 536 × 890, clair et
sombre, captures regardées. Règle : sur un écran fixe, le résultat d'une action prend la place du sous-titre plutôt qu'une ligne de plus.

**Avertissement « maximum baissé » (2026-11-26)** : même place, en `.texte-attention` (`--attention`, orange). Un premier texte plus long
que le sous-titre faisait passer le bouton « Autoriser un poste » sous le titre (+21 px) : raccourci, il garde la hauteur du sous-titre.
Mesuré sur le poste d'essai avec **4 postes** (message affiché après un vrai enregistrement) : 1 536 × 890 **0 px**, clair et sombre ;
1 366 × 768 117 px, comme sans le message : dès 3 postes, le tableau (plancher de 240 px, `poste.js`) ne pouvait plus céder de place
(la mesure précédente, 0 px, était faite avec un seul poste).

**Écran compacté (« go réglages compacts », 2026-11-26)** : bouton « Autoriser un poste » à droite du titre (`.titre-actions-cote`) ; réglage
(preuve, postes au plus, code en minutes, Enregistrer) et recherche (nom, statut, « Tout afficher ») **sur une seule ligne** `.postes-barre`,
séparés par un trait (`.postes-reglage`, bordure droite) ; la recherche cède sa largeur (`min-width: 0`) au bouton « Tout afficher » ;
l'explication du mode passe en tête de la note du bas (gras). Mesuré sur le poste d'essai avec **4 postes** : **0 px** à 1 366 × 768 et
1 536 × 890, clair et sombre, sans message, avec l'avertissement orange et avec un filtre actif ; tableau de 253 px à 1 366 × 768 (2 à
3 lignes visibles), captures regardées.

### Mesures du 2026-11-26 : prêts, paiement partiel et remboursement anticipé (script 170)

Poste d'essai, base jetable, titulaire : Financements › Échéances à payer (champ « Montant payé », ligne « Payée en partie »), fiche d'un prêt
(onglet « Remboursement anticipé… », état « échéancier à remplacer ») : **0 px** à 1 366 × 768 et 1 536 × 890, clair et sombre. Constat corrigé
avant livraison : un bandeau « Remboursement anticipé enregistré… » au-dessus des onglets faisait déborder la fiche de 41 px à 1 366 × 768
(tableau déjà à 140 px) ; l'avertissement prend la place du pied de la tuile « Mensualité » (`.tuile-pied.texte-attention`, orange : la règle
`.tuile-pied`, déclarée après `.texte-attention`, l'emportait) et chaque échéance bloquée porte la pastille « Nouveau tableau à importer ».

### Mesures du 2026-11-26 : bandeau « Option non incluse » (lot O6)

Poste d'essai à l'offre de base : bandeau sous le titre (`OptionNonIncluse`, `.info-bandeau.texte-attention`) sur Trésorerie, Contrôle
interne, 2e serveur et Synchronisation : **0 px** à 1 366 × 768, clair et sombre ; après activation des packs A et D, Trésorerie et Contrôle
interne sans bandeau : 0 px.

### Mesures du 2026-11-26 : Administration › Mon offre (`/admin/offre`)

Poste d'essai, base jetable, titulaire : offre en vigueur (état, postes « N autorisés sur M », échéance, 8 packs sur deux colonnes) et saisie
d'un code avec l'historique dans son cadre, côte à côte (`.offre-grille`) : **0 px** à 1 366 × 768 et 1 536 × 890, clair et sombre, avant
puis après l'activation (bandeau « Code accepté » affiché). Administration › Postes autorisés avec le maximum en lecture seule
(« Postes (offre) 4 sur 6 ») : **0 px** aux deux tailles, clair et sombre.

### Mesures du 2026-11-26 : Administration › Taux de TVA (`/admin/taux-tva`)

Poste d'essai, base jetable, titulaire : liste des taux (ajout, libellé, actif) et taux par défaut des catégories côte à côte (`.tva-reglage`),
chaque tableau dans son cadre : **0 px** à 1 366 × 768 et 1 536 × 890, clair et sombre. Constat corrigé avant livraison : placés sous les
réglages fiscaux, ils faisaient déborder la page de 77 px à 1 366 × 768 (tableaux réduits à une ligne) : écran à part. Réglages fiscaux
remesurés sans eux : 0 px. Fiche « Nouveau produit » avec la TVA en liste : 0 px à 1 366 × 768, clair et sombre.

### Mesures du 2026-11-26 : Administration › Contenances des produits (`/admin/contenances`)

Même écran que Stock › Contenances, avec le menu de l'Administration : filtres (recherche, « À compléter / Toutes »), « Exporter la liste »,
« Importer un fichier… » sur une ligne ; **0 px** à 1 366 × 768 et 1 536 × 890, clair et sombre, en « À compléter » et en « Toutes » avec le
message d'une correction. L'aperçu d'import est une fenêtre au-dessus de l'écran (`.voile`), tableau dans son cadre défilant (320 px au plus).

### Mesures du 2026-11-26 : Stock › Contenance manquante

Poste d'essai, base jetable, titulaire, 10 lignes : **0 px** à 1 366 × 768 et 1 536 × 890, clair et sombre, avec et sans message. Constat
corrigé avant livraison : une étiquette `.visuellement-cache` par ligne (positionnée en absolu) sortait du cadre défilant du tableau et
allongeait la page de 213 px (91 px à 1 536 × 890) ; remplacée par un `aria-label` sur le champ. **Règle** : dans un tableau défilant, jamais
d'élément `.visuellement-cache` dans les lignes (le cadre n'est pas positionné) ; nommer le champ par `aria-label`.

### Mesures du 2026-11-26 : tuiles navigables du poste (lot 1)

Poste d'essai, base jetable (copie des données de démonstration), titulaire ; mesure après la fin du chargement (la base jetable est
lente : une mesure faite pendant « Chargement… » ne voit aucune tuile). 1 366 × 768 et 1 536 × 890, clair et sombre : **0 px partout**.
Accueil (18 tuiles), Alertes › Vue d'ensemble (8), Stock › Vue d'ensemble (3), Dettes et créances › Vue d'ensemble (3), État de la caisse
(5, caisse ouverte), Financements › Compte du titulaire (3), fiche d'un prêt (5), Pilotage financier (6), Rapports (5) : **toutes
navigables**. Non vues : tuiles de l'Inventaire (inventaire complet en cours et lots comptés nécessaires).

### Ergonomie du 2026-11-27 (détail : [ergonomie-2026-11-27.md](ergonomie-2026-11-27.md))

- **Boutons grisés** : plus d'opacité à 50 % ; fond gris, texte `--texte-2` (contraste AA en clair et en sombre), bord en pointillé ; la
  raison est écrite à côté du bouton (texte court).
- **Menu du haut** : la lettre du raccourci (⇧ lettre, petit cadre) est toujours affichée **sous** le nom du domaine (elle ne prend aucune
  largeur ; remplace « lettres masquées sous 1 850 px ») ; « Réglages » sous l'icône ⚙.
- **Tableaux compacts** (`.tableau-compact`) : une ligne par élément, information secondaire en petit sur la même ligne, actions en fin de
  ligne. **Règle (tranchée le 2026-11-27)** : cellules en **14 px** pour ces listes denses seulement (plus de lignes visibles sans
  défilement, lisibilité vérifiée à l'essai réel) ; tous les autres tableaux restent en 15 px.
- **Pastille `.pastille.neutre`** (gris) : statut sans gravité (« Pas en stock »).
- **Compteurs des menus (tranché le 2026-11-27)** : affichés **même à 0**, en `.compteur.neutre` (gris) ; le rouge (`.compteur`) seulement pour
  des alertes réelles. Dans un menu étroit (Dettes et créances), libellé et compteur restent sur une ligne : compteur aligné à droite,
  libellé coupé par « … », texte entier dans l'infobulle.

### Caisse : mise en page A (maquette validée par le titulaire le 2026-12-01)

Disposition de la vente (`Caisse.razor`, `.caisse-a`, fin de `app.css`) : ligne patient en haut (52 px, 48 px sous 800 px de haut), panier
à gauche (tableau dont seules les lignes défilent), colonne Paiement de 400 px à droite, ligne d'informations en bas (48 px, 44 px). La
hauteur de `.caisse-a` est posée par `pharma.tableaux` (poste.js) : fenêtre − haut de la caisse − marge basse de la page − barre d'état ;
l'intérieur est en flex, le panier prend la place qui reste. Menu de la caisse repliable : 64 px, icônes seules (`.nav-replie`).

Écarts à la charte, demandés par la maquette (explicites) :
- **Montant reçu** en vert : champ de 54 px (46 px sous 800 px de haut), chiffres de 28 px (24) gras, à droite ; variables `--recu-texte`,
  `--recu-fond`, `--recu-trait` (clair #14532D / #E3F4E8 / #1F7A43 ; sombre #9FF0B8 / #173B26 / #2F7A4A). Rouge (`champ-invalide`) tant
  qu'il manque ou ne suffit pas.
- **Rendu** en bronze : bloc d'une ligne, montant de 28 px (24) ; `--rendu-texte`, `--rendu-fond`, `--rendu-trait` (clair #6B3F14 /
  #F6E6D4 / #A86A32 ; sombre #F0C08A / #3A2615 / #A86A32). Les variables `--bronze*` du rendu rappelé après la vente sont inchangées.
- **ENCAISSER** : 60 px (52 px sous 800 px de haut), 20 px gras ; raison d'un bouton grisé au-dessus, en rouge quand le médecin exigé manque.
- Ligne patient : étiquettes (`.etiquette-caisse`, rouge `.exige` quand le médecin exigé manque) et boutons à 44 px, coins 8 px
  (décision du titulaire du 2026-12-14, section « Caisse : zones patient et produit ») ; ligne d'informations : boutons `.btn-ligne` à 36 px.
- **Pastille « MC »** (malade chronique, 2026-12-01) en **violet de la maquette**, texte blanc gras : `.pastille.pastille-mc`, variables
  `--mc-texte`, `--mc-fond` (clair #FFFFFF sur #5B3FA8, contraste 7,7:1 ; sombre #FFFFFF sur #6A4FC0, un peu éclairci sur le fond sombre,
  contraste 6,0:1 : AA). Même pastille dans la fiche du patient (fenêtre contact). Le violet est réservé à cette pastille.
- **Part par ligne en tiers payant CNAS ou CASNOS** (2026-12-01) : petite ligne de 12 px sous le produit, comme sa note (`.parts-ligne`),
  **aucune colonne ajoutée** : part de l'organisme en vert du texte (`--accent-texte`, gras), part du patient, majoration de la ligne, notes
  « majorable 20 % » et « exclu de la 10 % » (`--texte-3`, gras), « écart au tarif de référence » en `--attention` ; passe à la ligne si
  la place manque (jamais coupée : seul le tableau défile), texte entier aussi au survol.

### Mesures du 2026-12-01 : Caisse, mise en page A

Instance d'essai (API 5083 sur pharmacie_test, poste piloté par CDP), clair et sombre identiques ; captures dans
`C:\MesAtlassian\essai-v28-captures\2026-12-01-caisse-A\`. Défilement de la page / horizontal / colonne Paiement ; ENCAISSER visible partout.

| État de la caisse | 1 536 × 890 | 1 366 × 768 |
| --- | --- | --- |
| Vente simple, panier vide | 0 / 0 / 0 | 0 / 0 / 0 |
| Panier de 15 lignes (seul le tableau défile : 1 610 px à 1 536, 1 703 px à 1 366) | 0 / 0 / 0 | 0 / 0 / 0 |
| Panneau « type de vente » ouvert (tiers payant CNAS) | — | 0 / 0 / 0 |
| Tiers payant CNAS, médecin exigé manquant (étiquette rouge, raison au-dessus d'ENCAISSER) | 0 / 0 / 0 | 0 / 0 / 0 |
| Panneau « médecin et ordonnance » ouvert | 0 / 0 / 0 | 0 / 0 / 0 |
| Facturée par Chifa avec n° : vignettes et « Saisie dans Chifa par » | 0 / 0 / 0 | 0 / 0 / 0 |
| Montant reçu saisi, rendu en bronze | 0 / 0 / 0 | — |
| Nouveau patient (fenêtre) | 0 / 0 / 0 | 0 / 0 / 0 |
| Menu de la caisse replié (icônes) | 0 / 0 / 0 | 0 / 0 / 0 |
| Volet Chifa scanné (assuré connu) | 0 / 0 / 0 | 0 / 0 / 0 |
| Panneau du volet ouvert | — | 0 / 0 / 0 |
| Ordonnance scannée (image fictive, dépliée, 3 médicaments à traiter) | 0 / 0 / 0 | 0 / 0 / 0 |

Non reproduit à l'essai : la consigne « en doute » (elle suit une panne pendant un encaissement ; rien n'est encaissé à l'essai) ; sa
place (au-dessus du panier, hors de la ligne d'informations) est vérifiée par `CaisseMaquetteATests`.

### Caisse : zone patient et zone produit distinctes (2026-12-14)

Demande du titulaire (le produit était tapé dans la zone patient) : ligne patient dans son bandeau (filet `--accent-texte` de 4 px à
gauche, fond `--surface-2`), libellé « Patient » (picto personne du catalogue `IconesMenu`, clé `caisse:patient`, 15 px gras vert, touche
F6) en tête de ligne, 8 px de plus avant la zone produit (18 px entre le bas de la ligne patient et « Produit, code-barres ou QR du
volet » à 1 536, 16 px à 1 366 ; 10 px avant), picto boîte (`caisse:produit`) devant ce libellé ; classes `.libelle-zone-patient`,
`.icone-zone`, `.action-aucun` ; aucun style en ligne. Proposition « chercher le produit » : une seule ligne de la liste du patient, mise en
avant, texte vert gras. Message discret « Code produit déplacé dans la zone produit. » : `.detail` dans le libellé de la zone produit (à la
place des rappels « 3 * » et « + − »).

Mesures (copie d'essai `pharmacie_test_m108_essai`, API 5083, poste piloté par CDP ; captures clair et sombre dans
`C:\MesAtlassian\demo-tracodex\outils\captures-zone-patient-1214\apres\`). Défilement de la page / horizontal / colonne Paiement /
débordement de la ligne patient :

| État de la caisse | 1 536 × 890 | 1 366 × 768 |
| --- | --- | --- |
| Arrivée, « amo » tapé dans la zone patient (proposition « chercher le produit ») | 0 / 0 / 0 / 0 | 0 / 0 / 0 / 0 |
| Après Entrée : « amo » dans la zone produit, 21 produits proposés | 0 / 0 / 0 / 0 | 0 / 0 / 0 / 0 |
| EAN-13 renvoyé de la zone patient, une ligne au panier, message affiché | 0 / 0 / 0 / 0 | 0 / 0 / 0 / 0 |
| Patient choisi (« Patient », nom, « +75 ans », « Anciennes ordonnances (3) », « Modifier le patient ») | 0 / 0 / 0 / 0 | 0 / 0 / 0 / 0 |

Constat antérieur au lot : avec 33 ventes en attente, les boutons « + Prestation », « Attente », « Instance » et « En attente (33) »
laissaient ≈ 154 px au champ du produit à 1 536 et presque rien à 1 366 ; corrigé par le lot suivant.

### Caisse : zones patient et produit (règles en vigueur, décision du titulaire du 2026-12-14)

- **Zone produit pleine largeur** : « + Prestation », « ⏸ Attente », « ⧗ Instance » et « En attente (n) » sont sur la ligne du libellé
  « Produit, code-barres ou QR du volet F7 3 * + − » (`.entete-scan`, à droite) ; `#scan` est seul sur sa ligne (740 px à 1 536 × 890,
  585 px à 1 366 × 768, dans le bandeau). « En attente (n) ▾ » sur deux rangées : titre, puis pastilles « dispo » et « servies » (11 px).
  Jusqu'à 1 450 px de large : « + Prest. » et « ⧗ Inst. » (`.texte-court`), police 13 px, nom complet dans `aria-label` et `title`
  (décision du titulaire du 2026-12-14).
- **Champs patient et produit identiques** : 44 px, coins 8 px, marges 14 px, Poppins 15 px, bordure de la règle commune.
- **Coins de 8 px partout à la caisse** (comme sur tout le poste : `.puce` à 8 px) : étiquettes (patient, Vente libre, Médecin,
  Ordonnance, « médecin exigé »), boutons et puces de la caisse ; plus de pilules. Hauteur 44 px (sauf « Encaisser », 52 px).
- **Deux bandeaux de même habillage** : ligne patient et ligne produit (libellé, boutons et champ) : fond `--surface-2`, bordure
  `--bordure`, coins 12 px, marges 6 × 14 px (4 px en hauteur sous 800 px), filet gauche de 4 px.
- **Filet gauche de la zone active** : bronze (`--bronze-selection-bord` `#B5762F` en clair depuis le 2026-12-15, décision du titulaire ; `--bronze` auparavant) sur la zone qui a le curseur (`:focus-within`) ou dont un panneau est ouvert
  (ligne patient `.panneau-ouvert`, décision du titulaire du 2026-12-14) ; vert `--accent-texte` sur l'autre ; les deux en vert sans curseur dans aucune. Seule la couleur
  change (transition 120 ms), aucune mesure ne bouge. Vérifié en vrai (copie m108) : F6 ou clic patient → patient bronze ; F7, clic ou
  code produit renvoyé de la zone patient → produit bronze ; panneau « Type de vente » ouvert → patient bronze ; curseur ramené dans
  `#scan` → produit bronze. Fermeture d'un panneau (patient, « En attente », informations) par un clic à côté : le curseur revient dans
  `#scan`, filet produit en bronze (décision du titulaire du 2026-12-14 ; le fond transparent du panneau reçoit le clic, aucun autre
  champ ni bouton n'est touché).
- **Libellés des deux zones** : « Patient » et « Produit, code-barres ou QR du volet » en `--accent-texte`, 15 px, gras 700, picto de
  la même couleur (personne / boîte) ; contraste sur `--surface-2` : 5,82 en clair, 7,89 en sombre.
- **Boutons en relief** : boutons de la ligne produit, étiquettes et « Modifier le patient » de la ligne patient ont le relief des
  menus (section « Contrôles », relief vert et sélection bronze). Jamais touchés : « médecin exigé » (`.exige`, rouge), liens, boutons
  principaux, rouges et désactivés.
- **Espèces et filtres choisis en bronze** (décision du titulaire du 2026-12-14 : bronze gardé) : texte et bords gauche et bas en bronze,
  fond inchangé.

Mesures (copie d'essai m108, API 5083, poste piloté par CDP ; outils `demo-tracodex/outils/essai-largeur-scan-1214.mjs`,
`essai-filet-actif-1214.mjs` ; captures clair et sombre dans `C:\MesAtlassian\demo-tracodex\outils\captures-largeur-scan-1214\`) :
panier vide avec 34 ventes en attente, liste « En attente » ouverte, patient choisi et panier de 3 lignes, « 3 * » tapé, code produit
renvoyé de la zone patient : 0 px de défilement de page, 0 px horizontal, 0 px de débordement des lignes patient et produit, aux deux
tailles, clair et sombre. Pendant le message « Code produit déplacé dans la zone produit. » à 1 366, le libellé passe sur 3 lignes et
seules les lignes du panier défilent.

### Mesures du 2026-12-01 : Finances › Chifa « CHIFA non traitées » et contrôle avant signature (lot B)

Poste compilé à part (`bin\horsvs`), API d'essai sur `pharmacie_test` avec une copie **fabriquée** de STOCK.mdb (25 factures), compte
video.titulaire ; captures clair et sombre dans `C:\MesAtlassian\essai-v28-captures\2026-12-01-lot-B\`. Défilement de page (vertical / horizontal) :

| État | 1 536 × 890 | 1 366 × 768 |
|---|---|---|
| `/chifa`, onglet « CHIFA non traitées » : avant et après lecture, filtre de mois, états « exclues » et « toutes » | 0 / 0 | 0 / 0 |
| Fenêtre « Facture CHIFA » (détail des lignes) et fenêtre « Exclure la facture CHIFA … du traitement » | 0 / 0 | 0 / 0 |
| Caisse en tiers payant CNAS, bloc « Contrôle CHIFA » sur la ligne Chifa du paiement (colonne Paiement : 0 px de débordement) | 0 / 0 | 0 / 0 |
| Fenêtre « Contrôle avant signature dans CHIFA-Officine » | 0 / 0 | 0 / 0 |

Pour tenir à 1 366 × 768 (73 px de défilement au premier essai : sixième onglet sur deux lignes) : le résultat de la lecture et la
synthèse (« N non traitée(s) · … DA dû ») sont écrits sur la ligne des filtres au lieu d'un bandeau, et le cadre du tableau accepte
140 px (`data-hauteur-min="140"`, comme les autres écrans chargés). Le bloc « Contrôle CHIFA » prend place sur la ligne des vignettes,
sans hauteur ajoutée ; vert « ✓ conforme » (jetons `--accent`) ou rouge « N écart(s) » (jetons `--urgent`), détail en fenêtre `.voile`.

## Application patient « Tracodex Qarib » (2026-12-01, lot P1)

Application web pour les patients (`src/Pharma.Vitrine/wwwroot`), hors poste : mêmes **jetons de couleur** que le poste, clair et sombre (fond, surface, texte, bordures, `--accent` #0F766E, `--accent-texte`, `--ambre`, `--urgent`, `--attention`, bleu des gardes), repris dans `css/qarib.css`. En-tête vert avec liseré ambre, onglets Pharmacies, Gardes, Réglages, À propos. Poppins pour le latin, **Noto Naskh Arabic** pour l'arabe (embarquées, licence OFL).

- **Téléphone d'abord** : corps 16 px (pas de zoom automatique des champs), boutons et champs de 44 px au moins, cartes pleine largeur ; dès 720 px, deux colonnes. Pas de défilement horizontal (vérifié à 390 × 844 et 1 366 × 768). La règle « écran fixe » du poste ne s'applique pas : la page défile verticalement.
- **Statut** en pastille avec forme et texte, jamais la couleur seule : ouverte (disque plein, vert), fermée (cercle vide, rouge), de garde (losange, bleu), inconnue (cercle pointillé, gris).
- **Arabe** : `dir="rtl"` sur la page, propriétés logiques (`margin-inline`, `inset-inline`), noms d'officines et adresses en `dir="auto"`, numéros de téléphone et plages d'heures isolés de gauche à droite, flèches inversées.
- **Thème** : clair, sombre ou système (par défaut) ; choisi avant l'affichage (pas de flash).
- **Focus visible** : contour ambre de 3 px ; lien d'évitement « Aller au contenu ».
- **Icône** (identité Tracodex, sans croix) : épingle blanche sur fond #0F766E avec point ambre #F59E0B ; versions 180, 192, 512 et masquable 512.
- Mesures et captures : `C:\MesAtlassian\essai-v28-captures\2026-12-01-vitrine-p1\` (hors dépôt).


## Écrans de l'éditeur « Tracodex Qarib » au central (2026-12-01, lot C3)

- Mêmes jetons que le central (clair et sombre) ; aucun style en ligne. Menu : « Tracodex Qarib » en neuvième domaine de l'en-tête, qui reste sur une ligne.
- **Écran sans défilement** : accueil (interrupteur sur une ligne : titre et phrase d'état côte à côte, trois cases, code, bouton, puis dix tuiles `.tuiles-compactes`), listes (filtres sur une ligne, seul `.tableau-cadre` défile, pagination dessous), formulaires longs en `FenetreFormulaire` (exclure, lever, jour férié).
- **Pastilles** : publiée `ok` (vert), retrait de l'éditeur ou officine partie `urgent` (rouge), autres motifs `attention` (ambre), jamais la couleur seule (le texte du motif est écrit).
- **Tuiles** : toutes cliquables (`TuileTableau` avec lien et infobulle) ; une tuile en alerte (dernier envoi échoué, gardes sans commune) passe en `urgent`.
- Classes ajoutées à `app.css` : `.vitrine-etat`, `.vitrine-etat-tete`, `.vitrine-conditions` (groupe de cases ou de boutons radio), `.vitrine-seuils`, `.champ input.champ-court`.
- **Mesuré le 2026-12-01** (copie jetable avec données d'essai) : 0 px de défilement de la page et 0 px horizontal, clair et sombre, 1 536 × 890 et 1 366 × 768, sur les huit écrans et les fenêtres (exclure avec refus, lever, ajouter un jour férié) ; accueil avec message de réussite à 1 366 × 768 : 0 px après resserrement du bloc de l'interrupteur (30 px avant). Captures regardées : `C:\MesAtlassian\essai-v28-captures\2026-12-01-vitrine-c3\` (hors dépôt).

## Tracodex Qarib : logo, diffusion et affiche (2026-12-01)

- **Logo de l'application patient** : le logo Tracodex (`src/Pharma.Desktop/wwwroot/img/logo.svg`, gélule verte et ambre) remplace l'ancienne icône (épingle blanche sur fond vert). `icone.svg` (en-tête, icône « any ») : logo sur vignette blanche arrondie, lisible sur l'en-tête vert ; `favicon.svg` : logo seul sur fond transparent ; `icone-masquable.svg` et `icone-masquable-512.png` : fond plein blanc, logo dans la **zone sûre** (cercle central de 80 %, logo à 59 % de la largeur) ; PNG 180 (carré plein pour iOS), 192, 512. Fabriqués avec `demo-tracodex\outils\icones-qarib.mjs` à partir des SVG.
- **Affiches** (central générique, poste personnalisée) : feuille A4 **noir sur blanc quel que soit le thème**, tout en proportion de la largeur de la feuille (central : unités de conteneur `cqw` ; poste : millimètres réels avec `--u` = 2,1 mm, aperçu réduit par `zoom` selon la hauteur de la fenêtre, car le poste interdit `container-type`) pour que l'aperçu et la page imprimée aient la même mise en page ; vert du logo `#0F766E` pour les titres et les filets ; arabe de droite à gauche ; jamais de défilement de la page (feuille à la hauteur restante), 0 px mesuré en clair et sombre à 1 536 × 890 et 1 366 × 768.
- Classes : `.affiche-zone`, `.affiche-feuille`, `.affiche-contenu`, `.affiche-bloc`, `.affiche-officine`, `.affiche-semaine`, `.affiche-qr` (poste et central) ; règle `@media print` (A4, marges nulles, tout le reste masqué).
- **Ticket de caisse** : QR de 32 mm sur 57 et 58 mm, 40 mm sur 80 mm, noir sur blanc, texte français puis arabe centrés dessous.

## Refonte des écrans du central (2026-12-02)

Maquettes validées (planche « Refonte écrans du central »), contrôle du 2026-12-02 : 18 écrans des deux rôles à 1 280 × 720 et
1 366 × 768, clair et sombre : **aucun défilement de page, en-tête sans débordement** (compte toujours visible).

- Feuille src/Pharma.Cloud.Web/wwwroot/css/app.css : seules les règles employées par le central sont gardées (389 règles propres au
  poste retirées, 1 447 → ~1 000 lignes) ; après un changement de la charte du poste, reporter les **tokens**, ne plus recopier le fichier.
- Champs de 44 px, texte des tableaux à 15 px, onglets en **pastilles** (.puce, composant Onglets, onglet courant ria-current).
- Liens soulignés, sauf boutons (.btn), pastilles, menus latéraux et tuiles-liens.
- Domaines de l'en-tête en casse normale ; menu latéral d'un domaine (.cadre-domaine ; largeur et position revues le 2026-12-08, voir plus bas) ;
  « Retirer l'officine » en rouge, isolé en bas du menu des rubriques.
- Tuiles groupées par thème (.groupe-tuiles, titre en petites capitales), grilles régulières (.tuiles-4, -5, -6), flèche « › »
  qui signale le lien, montants jamais coupés ; libellé et note sur une ligne (texte entier au survol).
- Grille de formulaire générique (.grille-formulaire) ; champ du code et bouton « Envoyer un code » toujours sur une ligne.
- Liste vide : cadre en pointillés centré.

### Mise à jour du design du central (2026-12-08)

Contrôle du 2026-12-08 : 39 écrans de l'éditeur (dont fiches et formulaires ouverts), 1 366 × 768 et 1 536 × 890, clair et sombre
(156 mesures) : **aucun défilement de page, aucun défilement en largeur** des tableaux, sauf un tableau trop long qui défile en hauteur.

- **Pleine largeur** : la page n'est plus centrée dans 1 280 px. Le menu latéral d'un domaine (.nav-domaine, 208 px) est **collé au
  bord gauche** de la fenêtre ; le contenu prend toute la
  largeur restante (fenêtre jusqu'à 1 920 px). Le fil d'Ariane s'aligne sur le contenu. Écrans sans menu latéral : 1 600 px au plus, centrés.
- **Choix multiple** : jamais de liste à choix multiple (Ctrl + clic). Une **grille de cases à cocher** (fieldset .cases-groupe, cadre
  qui défile, colonnes de 150 px au moins), avec le **nombre de cases cochées** dans le titre et les boutons **« Toutes »** et
  **« Aucune »** (ecrans.js, cachés sans script). Exemple : wilayas couvertes d'un fournisseur, « 16 · Alger ».
- **Lisibilité** : textes secondaires (.detail) à 13,5 px. Dans un tableau générique, le texte passe à la ligne **entre les mots**,
  jamais au milieu d'un mot, plutôt que d'élargir le tableau : première colonne (le nom), états, dates, en-têtes longs. Une adresse e-mail
  passe à la ligne avant « @ » seulement.
- **Fiche en fenêtre flottante** (« go fenêtres A », 2026-12-08) : jamais de colonne fixe à droite d'un tableau. La fiche d'une ligne,
  « Ajouter… » et les rubriques s'ouvrent dans une **fenêtre centrée** sur l'écran assombri (composant FenetreFiche, 980 px au plus,
  formulaire sur trois colonnes), qui défile seule si elle est longue ; « Fermer » en haut à droite ou Échap revient à la liste (page et
  filtres gardés). Refus et réussites s'affichent en tête de la fenêtre. Écrans : Comptes (aperçu d'un import dans la fenêtre, 1 180 px),
  Fournisseurs, Catalogue, Formules, Commandes et Parc du matériel.
- **Menu latéral sur toute la hauteur** : sa couleur de fond occupe toute la colonne gauche, de l'en-tête au bas de la fenêtre ; il
  défile seul s'il est long (au-dessus de 1 100 px de large ; en dessous, il passe au-dessus du contenu).

## Caisse et bascule : retour du relecteur (2026-12-03)

- **Ligne de psychotrope ou de stupéfiant au panier** : `.panier-ligne.sous-registre`, fond `--alerte-fond` (rouge léger, clair et
  sombre), filet `inset 4px` en `--urgent-vif` (aucun changement de taille de la ligne), mention `.mention-registre` « Registre »
  (`--urgent-fond` / `--urgent`, bord `--alerte-bord`) après le nom : la couleur n'est jamais le seul signal.
- **Fenêtre de bascule** : `.voile.voile-bascule` (z-index 90, au-dessus de la recherche et de la barre d'état, centrée) +
  `.panneau.fenetre-bascule` (520 px au plus, cadre 2 px `--urgent-vif`, titre `h2` en `--urgent`, texte centré), cercle
  `.decompte-bascule` de 120 px (piste `--bordure-2`, reste `--urgent-vif`, temps « m:ss » 26 px en chiffres tabulaires), sans
  animation si « réduire les animations » ; boutons centrés, « Vérifier maintenant » en `.btn-principal`. Jetons de la charte seulement.
- **Mesurés le 2026-12-04** (poste lancé, API d'essai sur pharmacie_test, titulaire, clair et sombre, 1 536 × 890 et 1 366 × 768) :
  caisse avec Amoxicilline + Tramadol : 0 px de défilement vertical et horizontal, fond rouge léger seulement sur le Tramadol
  (`rgb(254,243,242)` clair, `rgb(45,26,24)` sombre). Fenêtre de bascule (API arrêtée) : ouverte seule, entièrement dans l'écran,
  0 px de défilement du voile ; clavier, F12, Échap et clic sur le panier bloqués, focus gardé dans la fenêtre ; à 0:00 le message
  « appelez le responsable » s'affiche et la fenêtre reste ; fermée seule au retour de l'API, vente intacte. Défaut vu sur capture et
  corrigé : point rouge restant du cercle à zéro (arc masqué en `.depasse`, vérifié). Captures :
  `C:\MesAtlassian\demo-tracodex\outils\captures\ux-caisse-2026-12-03\`.

## Écrans simples pour un utilisateur non informaticien (2026-12-08, simplification S1 à S5, maquettes validées)

Maquettes : `C:\MesAtlassian\essai-v28-captures\2026-12-08-maquettes-simplification\`. Règles pour tout écran nouveau ou revu :

- **Réglages à deux niveaux (S1)** : `/admin` est l'accueil des réglages, une carte par thème (picto, titre, une phrase qui dit à quoi il sert, nombre d'écrans) et une recherche (« fond de caisse », « imprimante »… mène à l'écran ou à l'onglet ; mots cherchés sans accents, tous exigés : `Services/RechercheReglages.cs`). Le menu de gauche ne montre que « ← Tous les réglages », le nom du thème courant et ses écrans. Les rubriques d'un écran ne sont plus dans le menu : ce sont des **onglets** sous le titre (`OngletsAdmin`, `.onglets-ecran`, même adresse `?rubrique=`). Toute nouvelle rubrique d'un écran de réglages s'ajoute à `NavAdmin.SousRubriques` (onglet et recherche). Chaque thème a une description (20 caractères au moins) et chaque écran des mots-clés.
- **Mots de tous les jours (S2)** : la barre d'état dit ce qu'il faut faire (« Sauvegarde : branchez le disque », « Caisse du 05/12 à fermer ») ; le bandeau de synchronisation rassure d'abord (« Votre travail est bien enregistré dans la pharmacie »). États du stock : « Stock bas », « Se vend peu », « Trop en stock ». Les lettres de raccourci du menu du haut n'apparaissent qu'au survol.
- **Tableaux de 6 colonnes au plus (S3)** : une action principale par ligne, les informations secondaires en seconde ligne `.detail` ou en infobulle. Un tableau d'analyse qui a besoin de plus de colonnes montre les 6 premières et un bouton « Voir les N colonnes » (`ColonnesTableau`, classe `.colonnes-essentielles`).
- **Réglages en phrases (S4)** : une ligne par réglage (`.ligne-regle`) : à gauche ce que fait le réglage en une phrase et une aide courte, à droite la valeur (champ avec unité, interrupteur `.interrupteur` pour oui/non, puces `.choix-regle` pour un choix court). Les réglages sont rangés en cartes par question (« Ouverture et fermeture », « Prévenir le titulaire quand… ») ; les réglages rares vont dans « Réglages avancés (N) : … » (`<details class="reglages-avances">`), fermé par défaut. Couleur posée sur l'accent : jeton `--sur-accent`, jamais de couleur écrite en dur. **Suite (2026-12-09)** : Saisons › Bornes et avance (« Quantité proposée pour la saison », « Quand commencer à commander », 4 réglages avancés), Seuils › Péremption (« Prévenir avant la péremption ») et Qarib › Horaires (jours fériés en une phrase, choix en puces `[aria-checked]`, aides à la saisie à droite ; la semaine reste en tableau). Une liste (Seuils › grossistes) reste un tableau : titre en phrase, colonnes aux mots de tous les jours, réglage général rappelé.
- **Onglets trop nombreux pour une ligne (Réglages)** : regroupés sur deux niveaux (`NavAdmin.GroupesOnglets`) : le groupe en onglet, ses parties dans le bandeau dessous, adresses inchangées. Synchronisation (9 parties) : Envoi, Contrôles du central, Venant du central (2026-12-09). Contrôle : `onglets-lignes.mjs` signale aussi les onglets abrégés (« ABREGES ») ; aucun à 1 536 et 1 366 px.
- **Droits en quatre niveaux (S5)** : Utilisateurs et droits › Droits par rôle s'ouvre sur une vue simple : un rôle à gauche (cartes), et pour chaque partie du logiciel un choix Rien / Regarder / Travailler / Tout (`.ligne-niveau`, boutons `aria-pressed`). Un niveau qui donne les mêmes cases qu'un autre n'est pas proposé (grisé, avec la raison en infobulle). Des cases choisies une à une montrent « Sur mesure ». « Détail des droits (expert) » ouvre la matrice case par case ; « ← Vue simple par niveaux » y revient. Correspondance des niveaux : `docs/regles-metier.md`.

## Message d'enregistrement dans la ligne du titre (2026-12-09, « go défilement »)
- Écran de réglages avec un bouton « Enregistrer » dans la ligne du titre (Administration › Caisse) : le message de succès ou de refus
  s'affiche **à gauche du bouton**, dans la même ligne (`.actions-titre.messages-titre`, 13 px, 560 px au plus), jamais en bloc sous le
  titre : il ne pousse pas la page (0 px de défilement mesuré en 1536 × 890 et 1366 × 768, clair et sombre, message affiché ; avant :
  34 px en 1366 × 768). Couleurs des classes `.succes` et `.erreur` (jetons `--accent-*`), saisie gardée après un refus.

## Inventaire complet et comptage du rayon à 1366 × 768 (2026-12-11, « go 1366 »)
- **Défaut corrigé** : Inventaire › Inventaire complet (campagne en cours) et Comptage du rayon défilaient à 1366 × 768 (102 et 88 px
  sans bandeau du bas ; 130 et 116 px avec le bandeau « Envoi au serveur central en attente », 173 px pour un rayon de 27 lots).
- **Inventaire complet** : actions dans la ligne du titre du panneau (`.entete-panneau.entete-inventaire-complet` : « Inventaires
  clôturés (n) », « Répartir les rayons », « Annuler l’inventaire complet », « Clôturer… ») ; le commentaire imprimé et le bouton
  « Clôturer et imprimer l’état » passent dans une fenêtre `.voile` (commentaire gardé après un refus) ; la liste des inventaires
  complets clôturés (qui grandit chaque année) passe dans une fenêtre, avec « État d’inventaire (PDF) ».
- **Comptage du rayon** : « Terminer l’inventaire », « Abandonner » et « Plus tard » dans la ligne du titre, à droite de la pastille
  (`.entete-comptage`) ; scan et filtres sur une seule ligne (`.inventaire-saisie`, `.champ-scan`). **Écart** : le tableau des lots
  déclare `data-hauteur-min="180"` (180 px au lieu de 240) pour tenir quand le bandeau du bas est affiché.
- Mesures (copie d'essai `pharmacie_test_i1_essai`, titulaire, bandeau du bas affiché) : 0 px vertical et horizontal, clair et sombre,
  1366 × 768 et 1536 × 890, pour Inventaire complet, fenêtres Répartir, Clôturer et Inventaires clôturés, Comptage (rayon de 2 lots et
  de 27 lots), et les rubriques voisines Seuils de correction, Derniers inventaires, Écarts à valider, Produits sensibles. Boutons
  44 px et tailles de police inchangés ; aucun style en ligne ajouté. Non mesuré : inventaire complet sans campagne en cours (non
  modifié hormis le bouton « Inventaires clôturés »). Captures : `C:\MesAtlassian\demo-tracodex\outils\i1\captures-apres\`
  (outil `i1\mesure-1366.mjs`).

**Carnet des opérations du central mesuré le 2026-12-14 (script central 139 ; copie d'essai `pharmacie_cloud_m105_essai`, éditeur, clair et
sombre, 1 536 × 890 et 1 366 × 768)** : « Mon journal des accès » (colonnes Motif et Motif saisi), fiche d'une officine › Journal de
sécurité (colonne Motif), Version légère, Tracodex Qarib › Signalements, Comptes et codes › Envoi des codes (avertissement sur
l'hébergeur du serveur d'e-mail, classe `.avertissement` de la charte, visible sans défilement) : **0 px de défilement de la page et
0 px en largeur partout**. Aucun style en ligne ajouté (seules les hauteurs posées par le script des tableaux). Constaté, non lié à ce
lot : à 1 366 × 768, dans « Envoi des codes », le bouton « Enregistrer » chevauche « Envoyer un code » (aussi sans l'avertissement).
Outil `demo-tracodex/outils/mesure-carnet-central.mjs`.

## Mêmes règles pour le central et Qarib (2026-12-15)
**Bouton « réduire / ouvrir le menu vertical » : poignée ronde** (choix B du titulaire du 2026-12-15, sur maquette de 4 propositions) : bouton rond de 32 px (zone de clic de 44 px) à cheval sur le bord droit du menu, centré sur la première entrée, chevron ‹ (réduire) ou › (rouvrir), fond `--surface`, bord `--bordure-champ`, chevron `--accent-texte`, ombre `--ombre-poignee` ; survol et focus : fond `--accent`, chevron blanc ; appui : `--ombre-appui`. Placé par ancrage CSS sur le menu (non coupé par le défilement du menu), fixé en bas sur le bord si l'ancrage manque. Remplace le bloc vert « « » / « » » de 34 px en bas du menu. Tous les menus verticaux du poste (domaines, Réglages, caisse). Le central n'a pas de menu réductible. Mesuré sur m108 (Réglages, Stock, Caisse ; 1366 et 1536 ; clair et sombre ; ouvert et réduit) : centre de la poignée sur le bord à 0 px, 32 × 32, cliquable, aucun défilement (test `PictosMenusTests`).

**Nom du compte dans l'en-tête du central** (go du titulaire du 2026-12-15) : voile blanc 6 % au repos (contraste 4,87 ; 12 % donnait 4,33), voile sombre 14 % au survol et menu ouvert (6,86 ; le voile blanc 22 % donnait 3,57). **Effet d'appui** : texte vert foncé pendant l'appui (validé le 2026-12-15 : le bronze passerait sous 4,5 sur le fond assombri), le bronze arrive au relâchement.

**Pages d'accès du central** (connexion, code, mot de passe ; défaut signalé par le titulaire le 2026-12-15) : carte étroite de 420 px, `.page.connexion { max-width: 420px; }` placée après la largeur générale `.page { max-width: 1600px; }` qui l'emportait et étalait les champs sur toute la page. Mesuré : page 420 px, champ 330 px, aucun défilement, aux deux tailles, clair et sombre (test `CentralPagesAccesEtroitesTests`).


Go du titulaire du 2026-12-15 : le style du poste de l'officine est la référence, reporté sur les écrans du central
(`src/Pharma.Cloud.Web/wwwroot/css/app.css`) et sur Tracodex Qarib (`src/Pharma.Vitrine/wwwroot/css/qarib.css`). Règles posées en
blocs de fin de feuille (« Style du poste repris… »), jetons et `color-mix` seulement, aucune couleur écrite en dur ; l'`app.css` du
poste n'est pas modifiée.

**Jetons communs** (mêmes noms, mêmes valeurs dans les trois feuilles, clair et sombre ; test `JetonsCommunsTroisFeuillesTests`) :
couleurs de base (`--fond`, `--surface`, `--surface-2`, `--texte*`, `--bordure*`, `--accent*`, `--urgent*`, `--attention*`, `--info*`,
`--avert-*`), `--ambre`, `--focus` (contour de focus, décision du titulaire du 2026-12-15 : `#B86408` en clair, contraste 3,93 sur
`--surface` contre 2,45 pour l'ambre ; `#F0A040` en sombre ; `--ambre` reste pour les filets et repères), `--sur-accent`, `--bronze-selection` / `-bord` / `-entete` (`#9C6327`, `#B5762F`, `#E3A869` en clair ;
`#E3A869` en sombre), `--menu-entree` (`--surface` en clair, `--surface-2` en sombre), `--menu-entree-bord`. Filets composés repris
du poste : `--filet-repos`, `--filet-choisi`, `--filet-entete`, et `--contour-entete-choisi` (contour seul en bronze clair sur le vert).
Coins de 8 px : écrits en clair sur `.btn`, `.puce` et les onglets (pas de jeton de rayon : il aurait fallu toucher l'`app.css` du poste).

**Écrans du central — tout est repris** :
- Menu du haut : domaines en majuscules grasses (700), 44 px, coins de 8 px, 8 px entre deux, relief en blanc translucide ; domaine
  ouvert : contour seul en `--bronze-selection-entete`, texte blanc, fond inchangé. Bouton du compte : 44 px, coins de 8 px (plus de
  pilule). En-tête gardé à 73 px (marges de 13 px : le menu latéral fixé à `top: 73px` en dépend).
- Menu latéral d'un domaine (`.nav-laterale`, `.nav-domaine`) : touches de 44 px en relief vert, une ligne par entrée (libellé trop
  long raccourci par « … », nom complet en infobulle `title`), 5 px entre deux (4 px sous 800 px de haut) ; entrée affichée : texte et
  bords en bronze, fond du repos. « Retirer l'officine » garde son rouge (44 px, coins de 8 px).
- Onglets (`a.puce`, dans `.onglets` ou une barre d'actions) : majuscules grasses 13 px ; puces de filtre en casse normale. Puces et
  rubriques en boutons (`.choix-action-compte`, l'ancien vert plein `.btn-principal` de la rubrique affichée est neutralisé) : relief
  vert, survol `--accent-clair`, sélection en bronze. Bouton bascule ou de la page courante hors groupe : sélection en bronze.
- Hauteur commune de 44 px, champs compris : Tracodex Qarib › Délais et seuils passe de 36 à 44 px (rangée « Code reçu / Envoyer un
  code » homogène) ; sous 800 px de haut, panneau et rangées resserrés pour tenir sans défilement.
- Focus : `--focus` 3 px partout (règle existante, auparavant ambre), 1,5 px décalé de 1 px sur les champs ; blanc sur l'en-tête vert (hors menu déroulant).
- Gardés : pastilles d'information rondes (`.compteur`, `.pastille`), boutons de ligne de tableau (32 px), pagination (36 px), boutons
  « Tout cocher / Rien » d'une liste de cases (32 px), étapes « Localisation › Charte › Réseaux » (indicateur, pas un bouton).

**Tracodex Qarib — repris** : coins de 8 px sur boutons, onglets, puces et champs (plus de pilules) ; relief vert au repos et
sélection en bronze sur les onglets principaux, les puces de période des gardes et les boutons secondaires (le bouton principal reste
plein, vert de l'accent) ; choix de la langue sur l'en-tête vert (demande d'adhésion) au style du menu du haut (relief blanc
translucide, langue choisie : contour seul en bronze clair) ; 44 px ; focus `--focus` 3 px, 1,5 px décalé de 1 px sur les champs, blanc
sur l'en-tête. Cache de l'application en `qarib-v14` (les téléphones reçoivent la nouvelle feuille).
**Qarib — ce qui diffère (mise en page mobile)** : pas de menu vertical du poste ; onglets en bande sous l'en-tête, largeur selon le
libellé, 4 px entre deux, 12 px sur mobile (13 px dès 420 px), casse normale (place sur 390 px, arabe sans majuscules), libellé
possible sur deux lignes dans les 44 px (« Mon compte ») ; bouton dont le libellé passe à la ligne : 44 px au moins (non bloqué) ;
pastilles d'information rondes (statut, « provisoire », avis non lus, rang) ; lignes de la liste des communes à 48 px (liste, pas
des boutons) ; la page défile en hauteur (application mobile), jamais en largeur. Boutons des cartes (Appeler, Itinéraire,
Détails) : libellé jamais coupé dans un mot, marges de 6 px (« Itinérair/e » sur deux lignes, 66 px, avant ce lot).

**Mesures (2026-12-15, applications lancées)** — outils `demo-tracodex/outils/mesure-style-central-qarib-1215.mjs` et
`capture-qarib-commune-1215.mjs`, captures avant et après dans `C:\MesAtlassian\demo-tracodex\outils\captures-style-central-qarib-1215\` :
- Central d'essai (5198, copie `pharmacie_cloud_m105_essai`), éditeur (13 écrans) et titulaire (9 écrans dont une officine, entraide,
  votes, gardes), connexion, 1 536 × 890 et 1 366 × 768, clair et sombre : **0 px de défilement de page et 0 px en largeur partout** ;
  **toutes les commandes à 44 px** (hors tableaux et pagination) ; **0 rangée aux hauteurs mélangées** ; coins à 8 px seulement.
  Avant : entrées du menu latéral de 61,5 à 64 px (libellés sur deux lignes), pilules (999 px), champs de Délais et seuils à 36 px
  mêlés à un bouton de 44 px, sélections en vert plein ou fond vert d'eau avec trait ambre.
- Qarib d'essai (5290, mode simulé, données fictives `vitrine-p1`), 390 × 844 (mobile) et 1 366 × 768, clair et sombre, accueil,
  liste et gardes d'une commune, réglages, à propos, mon compte, demande d'adhésion : **0 px en largeur partout** ; **toutes les
  commandes à 44 px** (avant : onglets 48 à 50 px, langues 36 px, boutons des cartes 66 px sur mobile). La bande d'onglets passe de 49
  à 57 px de haut : +6 à +8 px de défilement vertical sur les pages déjà plus hautes que l'écran (défilement vertical admis dans Qarib).
- [VALIDÉ par le titulaire le 2026-12-15 : gardé ainsi] Menu latéral « Officines » de l'éditeur (15 entrées) à 1 366 × 768 : il ne tient pas en hauteur (15 × 44 px) et défile
  dans sa propre colonne, comme avant ce lot (la page ne défile pas). Recommandation : le garder ainsi, ou regrouper le matériel (7
  entrées) dans un domaine à part.
- [VALIDÉ par le titulaire le 2026-12-15 : majuscules] Domaines du menu du haut du central en majuscules (règle du poste), alors que la refonte du 2026-12-02 les avait mis en
  casse normale. Recommandation : majuscules, comme le poste (mesuré sans débordement à 1 366 px).

**Règle permanente (titulaire, 2026-12-15 : « homogénéise le style partout dans les 3 logiciels »)** : toute nouvelle règle de style
validée sur le poste est reportée, dans la même modification, au central (`Cloud.Web/wwwroot/css/app.css`) et dans Qarib (`qarib.css`),
avec les mêmes jetons (noms et valeurs, clair et sombre). Le test `JetonsCommunsTroisFeuillesTests` vérifie les jetons communs et les
règles clés (titres, 44 px, 8 px, boutons, cases, relief de la sélection) dans les trois feuilles. Qarib garde seulement sa mise en page
mobile (une colonne, onglets en bande, page qui défile en hauteur).

**Homogénéisation du 2026-12-15 — écarts relevés avant correction** (feuilles comparées règle par règle, puis rendu mesuré) :
- Central : texte de détail à 13,5 px (poste 13 px) ; bouton inactif à l'opacité 0,5 (poste : fond `--surface-2`, texte `--texte-2`,
  bord en pointillé) ; cases à cocher, boutons radio et interrupteurs natifs (poste : case dessinée de 18 px dans une zone de clic de
  32 px, interrupteur glissant) ; `.case` à coins de 6 px ; lien et rubrique inactifs d'une autre couleur ; champs d'une rangée alignés en
  haut (poste : en bas) ; bouton bascule sans relief au repos ; pas d'effet « relief + ombre » de la sélection ; jeton `--ombre-choisi`
  absent. Identiques au poste dès avant : titres (`h1` 26 px, `.sous-titre` 14 px, `h2` de panneau 17 px, `h3` 15 px), boutons principal
  et danger, champs et listes de 44 px, tableaux (en-têtes, lignes, pagination), panneaux, tuiles, voile des fenêtres, messages, pastilles.
- Qarib : `h1` à 22 px sur mobile ; boutons secondaires en `--accent-texte`, 16 px, relief vert (poste : `--texte-3` sur `--surface`,
  14 px, sans relief hors des groupes de choix) ; principal en 600 avec survol vert foncé (poste : 500, halo) ; pas de bouton danger ;
  inactif à l'opacité 0,5 ; champs à 6 px 12 px et 16 px (poste : 15 px, marges de 14 px, 10 px pour une liste) ; étiquette à 4 px du
  champ (6 px) ; messages à coins de 12 px, erreur sur le fond d'urgence (poste : 8 px, `--alerte-fond` et `--alerte-bord`) ; pastilles de
  statut à 13 px (12 px) ; panneaux à 16 px de marge et 12 px d'écart (20 et 14) ; cases à cocher natives de 22 px ; contour de focus
  effacé par le survol d'un bouton (pas de `!important`) ; jetons `--urgent-vif`, `--texte-inactif`, `--alerte-fond`, `--alerte-bord`,
  `--ombre-choisi` absents.

**Corrigé** (blocs « Homogénéisation avec le poste » et « Relief + ombre de la sélection » en fin de feuille) : tous les écarts ci-dessus,
rendu du poste. Effet « relief + ombre » repris à l'identique (titulaire, 2026-12-15, puis « les boutons doivent rester alignés ») :
sélection = bords bronze et ombre `--ombre-choisi`, les autres du groupe reculent (`--filet-plat`, texte à 85 %), aucun `transform`,
seul `box-shadow` change (120 ms, rien sous mouvement réduit). Focus des champs : 1,5 px décalé de 1 px (titulaire, 2026-12-15).
**Gardé dans Qarib (mise en page mobile)** : panneaux à 16 px de marge sous 720 px de large ; boutons à 44 px au moins (libellé sur deux
lignes possible) ; pagination à 44 px (poste : 36 px, souris) ; tableau des horaires sans en-tête de colonnes (jours en en-tête de ligne).
**Gardé au central** : largeur de page (1 600 px) et menu latéral de 240 px (poste : 1 280 et 272 px), mise en page des écrans à tableaux.

**Effet d'appui sur tous les boutons (titulaire, 2026-12-15 : « le click sur le bouton doit donner impression qu'on appuie : ça le fait
reculer puis avancer en bronze, à faire sur tous les boutons »)** — poste, central et Qarib, même bloc « Effet d'appui sur tous les
boutons » en fin de feuille. Les boutons restent alignés : aucun déplacement ni changement de taille, de marge ou de bordure.
- Pendant l'appui (`:active`, souris, toucher, Entrée, Espace) : enfoncé. Relief aplati, ombre intérieure en haut à gauche (jeton
  `--ombre-appui` : `inset 2px 2px 5px rgba(16, 24, 40, 0.35)` en clair, `inset 2px 2px 6px rgba(0, 0, 0, 0.8)` en sombre), fond assombri
  de 8 % (`color-mix` sur `--menu-entree`), aucune ombre portée, texte `--accent-texte` (contraste mesuré 5,27 en clair, 8,23 en sombre ;
  le bronze sur un fond assombri passerait sous 4,5). Bouton principal et danger : fond plein assombri (`--accent`, `--urgent-vif`),
  texte blanc (7,33). Menu du haut et en-tête : voile noir de 16 %, texte blanc (7,09).
- Au relâchement : l'avance en bronze (bords `--bronze-selection-bord`, `--bronze-selection-entete` sur l'en-tête, ombre `--ombre-choisi`)
  est rejouée en 250 ms, puis le bouton revient à son état ; un bouton de sélection reste ensuite en bronze. La classe `appui-relache` est
  posée par le script du logiciel (`poste.js`, `ecrans.js`, `theme-init.js` de Qarib ; aucun script en ligne) au `pointerup` et à Entrée
  ou Espace, retirée à la fin de l'animation.
- Mouvement réduit : l'état enfoncé reste, sans animation. Boutons inactifs : rien.
- Couverture : boutons principal, secondaire, danger, menu du haut, onglets, puces, entrées des menus verticaux, tuiles cliquables,
  boutons d'icône (✕, qui sont des `.btn` ou des `.lien-bouton`), liens présentés en bouton.
- Vérifié en vrai le 2026-12-15 (poste m108, central 5198, Qarib 5290), en clair et en sombre : alignement à 0 px pendant l'appui, pendant
  l'animation et après (`getBoundingClientRect` de toute la rangée) ; aucun `transform` ; ombre non coupée ; captures dans
  `C:\MesAtlassian\demo-tracodex\outils\captures-appui-1215\`. Test : `JetonsCommunsTroisFeuillesTests` (jeton commun, règle et script
  dans les trois logiciels).
