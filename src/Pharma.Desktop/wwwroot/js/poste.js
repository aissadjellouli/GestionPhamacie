// Fonctions du poste appelées depuis Blazor : raccourci F12 en caisse et suivi de l'inactivité.
window.pharma = {
  // Son discret d'une ordonnance Qarib (2 notes courtes, volume bas), sans fichier audio (2026-12-05)
  sonQarib() {
    try {
      const c = new (window.AudioContext || window.webkitAudioContext)();
      [[880, 0], [1175, 0.18]].forEach(([f, t]) => { const o = c.createOscillator(), g = c.createGain(); o.frequency.value = f; g.gain.setValueAtTime(0.0001, c.currentTime + t); g.gain.exponentialRampToValueAtTime(0.08, c.currentTime + t + 0.02); g.gain.exponentialRampToValueAtTime(0.0001, c.currentTime + t + 0.16); o.connect(g).connect(c.destination); o.start(c.currentTime + t); o.stop(c.currentTime + t + 0.18); });
      setTimeout(() => c.close(), 600);
    } catch { /* son indisponible : l'avis visible suffit */ }
  },
  _caisse: null,
  _derniereActivite: Date.now(),

  // La page Caisse s'abonne au raccourci F12 (Encaisser) et se désabonne en quittant la page
  ecouterF12: function (reference) { this._caisse = reference; },
  arreterF12: function () { this._caisse = null; },
  // Caisse : amène une ligne du panier dans son cadre (produit ajouté ou scanné), sans faire défiler l'écran
  voirLigne: function (index) {
    // Après le calcul de la hauteur du cadre (pharma.tableaux, planifié après chaque changement de l'écran)
    // et encore après un bandeau apparu dans la foulée (lot périmé remplacé…), qui réduit le cadre une seconde fois
    function voir() {
      var ligne = document.querySelector('.panier [data-ligne="' + index + '"]');
      if (ligne) ligne.scrollIntoView({ block: 'nearest' });
    }
    setTimeout(voir, 150);
    setTimeout(voir, 500);
  },
  // Amène une zone ouverte (formulaire sous un tableau) dans son cadre défilant, sans faire défiler l'écran
  voirZone: function (selecteur) {
    function voir() { var z = document.querySelector(selecteur); if (z) z.scrollIntoView({ block: 'nearest' }); }
    setTimeout(voir, 150);
    setTimeout(voir, 500);
  },

  // Liste de propositions (.suggestions, flèches haut et bas) : amène l'option active dans le cadre de la liste, en ne faisant
  // défiler que la liste, jamais l'écran
  voirOption: function (id) {
    var option = document.getElementById(id);
    var liste = option && option.closest('.suggestions');
    if (!liste) return;
    var cadre = liste.getBoundingClientRect(), r = option.getBoundingClientRect();
    if (r.bottom > cadre.bottom) liste.scrollTop += r.bottom - cadre.bottom;
    else if (r.top < cadre.top) liste.scrollTop -= cadre.top - r.top;
  },

  // Menu de gauche de l'Administration : amène le lien affiché (bandeau ambre) dans le cadre du menu, au plus près
  // (comme scrollIntoView block « nearest »), en ne déplaçant que le menu, jamais l'écran
  voirLienActif: function (nav) {
    if (!nav) return;
    var lien = nav.querySelector("a.active");
    if (!lien) return;
    var cadre = nav.getBoundingClientRect(), r = lien.getBoundingClientRect(), marge = 8;
    if (r.bottom > cadre.bottom) nav.scrollTop += r.bottom - cadre.bottom + marge;
    else if (r.top < cadre.top) nav.scrollTop -= cadre.top - r.top + marge;
  },

  // Champ dont la saisie a été corrigée par l'écran (ex. remise : « 05 » → « 5 », champ vidé → « 0 ») : valeur affichée réécrite,
  // curseur en fin de champ
  fixerValeur: function (champ, valeur) {
    if (!champ || champ.value === valeur) return;
    champ.value = valeur;
    try { champ.setSelectionRange(valeur.length, valeur.length); } catch (e) { }
  },

  // Secondes écoulées depuis la dernière action (clavier, souris, scanner)
  inactiviteSecondes: function () { return Math.floor((Date.now() - this._derniereActivite) / 1000); }
};

// Fenêtre de bascule (2026-12-03) : aucun serveur joignable, TOUT le poste est bloqué. Écouteurs en phase de capture sur window, avant
// ceux de la page et de Blazor : touches (et scanner, qui tape comme un clavier) arrêtées hors de la fenêtre, focus ramené dans la fenêtre.
(function () {
  function fenetreBascule() { return document.querySelector('.fenetre-bascule'); }
  window.addEventListener('keydown', function (e) {
    var f = fenetreBascule();
    if (!f) return;
    if (e.key === 'Escape' || !f.contains(e.target)) {
      e.preventDefault();
      e.stopImmediatePropagation();
      var b = f.querySelector('button:not([disabled])');
      if (b) b.focus();
    }
  }, true);
  window.addEventListener('focusin', function (e) {
    var f = fenetreBascule();
    if (f && !f.contains(e.target)) {
      var b = f.querySelector('button:not([disabled])');
      if (b) b.focus();
    }
  }, true);
})();

document.addEventListener('keydown', function (e) {
  window.pharma._derniereActivite = Date.now();
  if (e.key === 'F12' && window.pharma._caisse) {
    e.preventDefault();
    // Fenêtre ouverte par-dessus la caisse (confirmation, validation, ordonnance agrandie…) : F12 n'encaisse pas derrière elle
    if (!document.querySelector('.voile, [aria-modal="true"]')) window.pharma._caisse.invokeMethodAsync('SurF12');
  }
  // Caisse : F7 place le curseur dans « Scanner ou rechercher un produit », d'où qu'on soit sur l'écran de vente
  if (e.key === 'F7' && window.pharma._caisse) {
    var scan = document.getElementById('scan');
    if (scan) { e.preventDefault(); scan.focus(); scan.select(); }
  }
  // Caisse (2026-11-15) : F6 patient, F5 médecin prescripteur (jamais le rechargement de la page : il viderait le panier),
  // F8 ouvrir le tiroir (la confirmation du menu s'affiche). Un lien « Ajouter un patient » déplie d'abord le bloc client.
  if ((e.key === 'F5' || e.key === 'F6' || e.key === 'F8') && window.pharma._caisse) {
    e.preventDefault();
    if (document.querySelector('.voile, [aria-modal="true"]')) return;
    var nom = e.key === 'F6' ? 'patient' : e.key === 'F5' ? 'medecin' : 'tiroir';
    var cible = document.querySelector('[data-raccourci="' + nom + '"]');
    // Caisse, maquette A (2026-12-01) : le médecin est dans un panneau de la ligne patient ; F5 ouvre ce panneau (data-raccourci
    // « medecin-ouvrir ») puis place le curseur dans la recherche du médecin. Bloc client résumé en une ligne (2026-11-18) : « client ».
    if (!cible && nom !== 'tiroir') cible = document.querySelector('[data-raccourci="' + nom + '-ouvrir"]') || document.querySelector('[data-raccourci="client"]');
    if (!cible) return;
    if (cible.tagName === 'INPUT') { cible.focus(); cible.select(); return; }
    // Revue : F5 ouvre, ne bascule jamais ; un panneau déjà ouvert (aria-expanded) n'est pas refermé par le clic, seul le curseur y va
    if (cible.getAttribute('aria-expanded') !== 'true') cible.click();
    if (nom !== 'tiroir') setTimeout(function () { var champ = document.querySelector('input[data-raccourci="' + nom + '"]'); if (champ) champ.focus(); }, 150);
  }
  // Navigation (docs/navigation.md) : Ctrl + K ouvre la recherche partout ; Ctrl + Maj + lettre ouvre le domaine qui l'affiche
  // dans le menu du haut (data-touche ; un domaine sans droit n'y est pas, le raccourci ne fait alors rien)
  if (e.ctrlKey && !e.altKey && !e.shiftKey && e.key.toLowerCase() === 'k') {
    var bouton = document.querySelector('.entete .bouton-recherche');
    if (bouton) { e.preventDefault(); bouton.click(); }
  } else if (e.ctrlKey && e.shiftKey && !e.altKey && /^[a-z]$/i.test(e.key)) {
    var domaine = document.querySelector('.entete [data-touche="' + e.key.toUpperCase() + '"]');
    if (domaine) { e.preventDefault(); domaine.click(); }
  }
}, true);

['mousedown', 'mousemove', 'wheel', 'touchstart'].forEach(function (evenement) {
  document.addEventListener(evenement, function () { window.pharma._derniereActivite = Date.now(); }, { passive: true });
});

// Clavier cohérent (docs/navigation.md) : à l'ouverture d'un écran ou d'une rubrique, le curseur va dans sa première recherche
// (on tape directement) ; jamais s'il est déjà dans un champ. Échap efface la recherche où l'on est, sauf si une liste de
// propositions est ouverte (Échap la ferme) ou dans une fenêtre (Échap la ferme).
(function () {
  var dernier = null, prevu = false;
  function placer() {
    prevu = false;
    var ecran = location.pathname + location.search;
    if (ecran === dernier) return;
    // Vue agrandie de l'ordonnance ouverte (2026-11-28) : jamais de curseur placé dans la caisse, derrière elle
    if (document.querySelector('.lecture-ordonnance')) return;
    var actif = document.activeElement;
    var libre = !actif || actif === document.body || actif.tagName === 'A' || actif.tagName === 'BUTTON'
      || (actif.closest && actif.closest('.entete, .nav-laterale, .admin-nav'));
    if (!libre) { dernier = ecran; return; }
    // Recherche principale désignée par l'écran (autofocus) d'abord : à la caisse, la zone produit et jamais la recherche du patient
    // placée au-dessus d'elle (2026-12-14 : le produit était tapé dans la zone patient)
    var champs = Array.prototype.slice.call(document.querySelectorAll('.page input[type="search"][autofocus]'))
      .concat(Array.prototype.slice.call(document.querySelectorAll('.page input[type="search"]')));
    for (var i = 0; i < champs.length; i++) {
      var c = champs[i];
      if (c.offsetParent !== null && !c.disabled && !c.readOnly && !c.closest('.voile')) { dernier = ecran; c.focus(); return; }
    }
  }
  new MutationObserver(function () { if (!prevu) { prevu = true; requestAnimationFrame(placer); } })
    .observe(document.documentElement, { childList: true, subtree: true });

  // Échap dans un champ dont la liste de propositions est ouverte (2026-11-18) : la liste se ferme (Blazor) et le texte tapé reste
  // (sans cela, un champ « search » se vide de lui-même) ; un second Échap, liste fermée, efface la recherche comme ci-dessous
  document.addEventListener('keydown', function (e) {
    if (e.key !== 'Escape') return;
    var c = document.activeElement;
    var cadre = c && c.closest && c.closest('.recherche');
    if (cadre && cadre.querySelector('.suggestions')) e.preventDefault();
  }, true);

  document.addEventListener('keydown', function (e) {
    if (e.key !== 'Escape' || e.defaultPrevented) return;
    var c = document.activeElement;
    if (!c || !c.matches || !c.matches('.page input[type="search"]') || !c.value || c.closest('.voile')) return;
    if (document.querySelector('.suggestions')) return;
    e.preventDefault();
    c.value = '';
    c.dispatchEvent(new Event('input', { bubbles: true }));
    c.dispatchEvent(new Event('change', { bubbles: true }));
  });
})();

// Listes de propositions (.suggestions, 2026-11-18) : jamais au-delà du bas de la fenêtre (écran sans défilement, la barre d'état
// comprise). Si la place manque sous le champ (moins de 160 px) et qu'il y en a plus au-dessus, la liste s'ouvre vers le haut ; sinon elle est
// raccourcie et défile seule. Recalculé à chaque changement de l'écran et à chaque redimensionnement.
(function () {
  var prevu = false;
  function placer() {
    prevu = false;
    var zoom = parseFloat(document.documentElement.style.zoom) || 1;
    var entete = document.querySelector('.entete');
    var haut = entete ? entete.getBoundingClientRect().bottom : 0;
    document.querySelectorAll('.suggestions').forEach(function (l) {
      if (l.classList.contains('calendrier-maison')) return;   // le calendrier se place lui-même (fixe, au-dessus de la page)
      var cadre = l.parentElement;
      if (!cadre) return;
      var c = cadre.getBoundingClientRect();
      // Cadre qui défile autour du champ (relevé dans « Encaisser une dette »…) : la liste ne doit pas non plus en sortir, elle y serait coupée
      var bas = window.innerHeight - 40 * zoom, plafond = haut;
      for (var e = cadre.parentElement; e && e !== document.body; e = e.parentElement) {
        var oy = getComputedStyle(e).overflowY;
        if (oy === 'auto' || oy === 'scroll' || oy === 'hidden') {
          var r = e.getBoundingClientRect();
          bas = Math.min(bas, r.bottom); plafond = Math.max(plafond, r.top);
          break;
        }
      }
      // Place libre sous et au-dessus du champ, marge et bord de la liste déduits (12 px)
      var dessous = Math.floor((bas - c.bottom) / zoom) - 4 - 12;
      var dessus = Math.floor((c.top - plafond) / zoom) - 4 - 12 - 8;
      var naturel = Math.min(360, l.scrollHeight);
      // Vers le bas tant qu'il y a la place pour quelques propositions (160 px) ; vers le haut seulement s'il y en a plus là
      if (naturel <= dessous || dessous >= 160 || dessous >= dessus) {
        l.style.top = ''; l.style.bottom = '';
        l.style.maxHeight = naturel > dessous ? Math.max(dessous, 80) + 'px' : '';
      } else {
        l.style.top = 'auto'; l.style.bottom = 'calc(100% + 4px)';
        l.style.maxHeight = Math.min(360, dessus) + 'px';
      }
    });
  }
  function planifier() { if (!prevu) { prevu = true; requestAnimationFrame(placer); } }
  new MutationObserver(function (changes) {
    // Nos propres changements de style ne relancent rien (attributs non observés) : seulement les ajouts et retraits d'éléments
    if (document.querySelector('.suggestions')) planifier();
  }).observe(document.documentElement, { childList: true, subtree: true });
  window.addEventListener('resize', planifier);
})();

// Caméra au comptoir : photo de l'ordonnance (l'autorisation est accordée par la fenêtre du poste)
window.pharma.camera = {
  _flux: null,
  // Numéro de la dernière demande : un arrêt demandé pendant l'attente de la caméra rend la demande en cours caduque
  _demande: 0,
  demarrer: async function (idVideo) {
    const demande = ++this._demande;
    const flux = await navigator.mediaDevices.getUserMedia({
      video: { width: { ideal: 1920 }, height: { ideal: 1080 }, facingMode: 'environment' }, audio: false });
    const video = document.getElementById(idVideo);
    // Caméra fermée (ou écran quitté) pendant l'attente : les pistes sont coupées aussitôt, la caméra ne reste pas allumée
    if (demande !== this._demande || !video) {
      flux.getTracks().forEach(function (t) { t.stop(); });
      return;
    }
    this._flux = flux;
    video.srcObject = flux;
    await video.play();
  },
  // Image JPEG en base64 (sans l'en-tête data:)
  capturer: function (idVideo) {
    const video = document.getElementById(idVideo);
    const toile = document.createElement('canvas');
    toile.width = video.videoWidth; toile.height = video.videoHeight;
    toile.getContext('2d').drawImage(video, 0, 0);
    return toile.toDataURL('image/jpeg', 0.92).split(',')[1];
  },
  arreter: function () {
    this._demande++;
    if (this._flux) this._flux.getTracks().forEach(function (t) { t.stop(); });
    this._flux = null;
  }
};

// Affichage choisi par l'employé : clair, sombre, ou auto (suit le réglage de Windows, même s'il change en cours de journée)
window.pharma.affichage = {
  _poste: null,
  _requete: window.matchMedia('(prefers-color-scheme: dark)'),
  appliquer: function (mode) {
    if (mode === 'clair' || mode === 'sombre') document.documentElement.dataset.theme = mode;
    else delete document.documentElement.dataset.theme;
    return this.estSombre();
  },
  estSombre: function () {
    const force = document.documentElement.dataset.theme;
    return force ? force === 'sombre' : this._requete.matches;
  },
  // Le poste est prévenu quand Windows passe en clair ou en sombre (pour la barre de titre)
  suivre: function (reference) { this._poste = reference; }
};
window.pharma.affichage._requete.addEventListener('change', function () {
  const a = window.pharma.affichage;
  if (a._poste) a._poste.invokeMethodAsync('SurChangementAffichage', a.estSombre());
});

// Retour à l'écran précédent : Alt + ← et bouton « précédent » de la souris passent par l'historique du poste (qui
// rouvre l'écran avec son état), jamais par le retour du navigateur intégré.
window.pharma.retour = {
  _poste: null,
  suivre: function (reference) { this._poste = reference; },
  _demander: function (e) {
    e.preventDefault();
    if (window.pharma.retour._poste) window.pharma.retour._poste.invokeMethodAsync('Retour');
  }
};
document.addEventListener('keydown', function (e) {
  if (e.altKey && e.key === 'ArrowLeft') window.pharma.retour._demander(e);
});
// Bouton 3 = précédent : empêché à l'appui et au relâché (sinon le navigateur intégré reviendrait seul)
document.addEventListener('mousedown', function (e) { if (e.button === 3) e.preventDefault(); });
document.addEventListener('mouseup', function (e) { if (e.button === 3) window.pharma.retour._demander(e); });

// ---- Accord automatique des « (s) » dans tout le texte affiché (écrans, messages du serveur et de la base) ----
/**
 * Accord automatique des « (s) » selon le nombre qui précède : 0 ou 1 (et tout nombre inférieur à 2) → singulier, 2 et plus →
 * pluriel. « 3 lot(s) » → « 3 lots », « 1 boîte(s) ajoutée(s) » → « 1 boîte ajoutée ». Le nombre vaut jusqu'à la prochaine
 * ponctuation ou le prochain nombre ; un « (s) » sans nombre devant reste tel quel. Même règle que Pharma.Domain.Commun.Accord.
 */
function accorder(texte, nombre) {
  if (!texte) return { texte: texte ?? "", nombre };
  let sortie = "", i = 0;
  const chiffre = (c) => c >= "0" && c <= "9";
  const lettre = (c) => !!c && c.toLowerCase() !== c.toUpperCase();
  while (i < texte.length) {
    const c = texte[i];
    if (chiffre(c)) {
      const debut = i; let valeur = ""; let decimale = false;
      while (i < texte.length) {
        const d = texte[i], suivant = texte[i + 1];
        if (chiffre(d)) { valeur += d; i++; }
        else if ((d === " " || d === " " || d === " ") && chiffre(suivant) && valeur) i++;
        else if ((d === "," || d === ".") && chiffre(suivant) && !decimale) { valeur += "."; decimale = true; i++; }
        else break;
      }
      sortie += texte.slice(debut, i);
      nombre = parseFloat(valeur);
      continue;
    }
    if (texte.startsWith("(s)", i) && i > 0 && lettre(texte[i - 1])) {
      sortie += nombre === null || nombre === undefined || isNaN(nombre) ? "(s)" : nombre >= 2 ? "s" : "";
      i += 3;
      continue;
    }
    if (",;:.·()\n!?".includes(c)) nombre = null;
    sortie += c;
    i++;
  }
  return { texte: sortie, nombre };
}
const accord = (texte) => accorder(texte, null).texte;

// Le texte d'origine (avec « (s) ») de chaque nœud est gardé : quand Blazor change un nombre voisin (« 2 » devient « 1 »),
// l'accord est recalculé depuis l'original. Le nombre peut être dans un nœud voisin (« @n lot(s) » donne deux nœuds de texte).
window.pharma.accord = (function () {
  const origine = new WeakMap(), ecrit = new WeakMap();
  const ignores = new Set(["SCRIPT", "STYLE", "TEXTAREA", "INPUT", "SELECT", "OPTION"]);
  const source = (n) => { if (ecrit.get(n) !== n.data) origine.set(n, n.data); return origine.get(n); };
  const aTraiter = (n) => (origine.get(n) ?? n.data).includes("(s)");

  function parent(el) {
    if (!el || ignores.has(el.nodeName) || el.isContentEditable) return;
    let nombre = null;
    for (const n of el.childNodes) {
      if (n.nodeType === 3) {
        const texte = source(n);
        const r = accorder(texte, nombre);
        nombre = r.nombre;
        if (texte.includes("(s)") && n.data !== r.texte) n.data = r.texte;
        if (texte.includes("(s)")) ecrit.set(n, n.data);
      } else if (n.nodeType === 1) {
        // Élément en ligne (ex. <strong>3</strong> lot(s)) : son texte compte pour le nombre en cours
        nombre = accorder(n.textContent, nombre).nombre;
      }
    }
  }

  function tout(racine) {
    const marcheur = document.createTreeWalker(racine, NodeFilter.SHOW_TEXT);
    const parents = new Set();
    for (let n = marcheur.nextNode(); n; n = marcheur.nextNode()) if (aTraiter(n)) parents.add(n.parentNode);
    parents.forEach(parent);
  }

  const observateur = new MutationObserver(function (mutations) {
    const parents = new Set();
    for (const m of mutations) {
      if (m.type === "characterData") parents.add(m.target.parentNode);
      else {
        parents.add(m.target);
        m.addedNodes.forEach(function (n) { if (n.nodeType === 1) tout(n); else if (n.nodeType === 3) parents.add(n.parentNode); });
      }
    }
    parents.forEach(function (p) {
      if (p && [...p.childNodes].some(function (n) { return n.nodeType === 3 && aTraiter(n); })) parent(p);
    });
  });

  function demarrer() {
    tout(document.body);
    observateur.observe(document.body, { subtree: true, childList: true, characterData: true });
  }
  if (document.body) demarrer(); else document.addEventListener("DOMContentLoaded", demarrer);
  return { accorder: accorder, texte: accord };
})();

// Zoom de tout l'écran (menu à son nom › Zoom), de 80 à 150 %, retenu par le poste (navigateur intégré) et réappliqué au démarrage
window.pharma.zoom = {
  _cle: "pharma.zoom",
  lire: function () {
    let v = 100;
    try { v = parseInt(localStorage.getItem(this._cle) || "100", 10) || 100; } catch (e) { }
    return Math.min(150, Math.max(80, v));
  },
  appliquer: function (v) {
    document.documentElement.style.zoom = v === 100 ? "" : (v / 100).toString();
    try { localStorage.setItem(this._cle, String(v)); } catch (e) { }
    window.pharma.largeur.maj();
  }
};

// Largeur utile de l'écran (fenêtre ÷ zoom) : les règles « @media (max-width) » ne voient pas le zoom (propriété CSS zoom) ;
// ces classes, si : l'en-tête se compacte par étapes (app.css, « Menu des domaines toujours sur une ligne »)
window.pharma.largeur = {
  maj: function () {
    const zoom = parseFloat(document.documentElement.style.zoom) || 1;
    const utile = window.innerWidth / zoom;
    const c = document.documentElement.classList;
    c.toggle("largeur-1850", utile <= 1850);
    c.toggle("largeur-1650", utile <= 1650);
    c.toggle("largeur-1450", utile <= 1450);
    c.toggle("largeur-1250", utile <= 1250);
  }
};
window.addEventListener("resize", function () { window.pharma.largeur.maj(); });

// Vue agrandie de l'ordonnance (Caisse, 2026-11-28) : Échap revient à la caisse où que soit le curseur (il restait souvent sur la
// miniature ou la recherche de produit, derrière la vue, et Échap ne faisait rien) ; Ctrl + « + », « − », « 0 » et Ctrl + molette
// sur l'image zooment l'ordonnance au lieu de tout l'écran. Les boutons de la vue portent data-lecture.
(function () {
  function bouton(nom) { return document.querySelector('.lecture-ordonnance [data-lecture="' + nom + '"]'); }
  document.addEventListener('keydown', function (e) {
    if (!document.querySelector('.lecture-ordonnance') || e.altKey) return;
    var b = null;
    if (e.key === 'Escape') b = bouton('fermer');
    else if (e.ctrlKey && (e.key === '+' || e.key === '=' || e.code === 'NumpadAdd')) b = bouton('plus');
    else if (e.ctrlKey && (e.key === '-' || e.code === 'NumpadSubtract')) b = bouton('moins');
    else if (e.ctrlKey && (e.key === '0' || e.key === 'à' || e.code === 'Numpad0')) b = bouton('page');
    if (!b) return;
    e.preventDefault();
    e.stopPropagation();
    b.click();
  }, true);
  document.addEventListener('wheel', function (e) {
    if (!e.ctrlKey || !e.target.closest || !e.target.closest('.lecture-defilement')) return;
    e.preventDefault();
    var b = bouton(e.deltaY < 0 ? 'plus' : 'moins');
    if (b) b.click();
  }, { passive: false });
})();
// Fenêtre redimensionnée : le lien affiché du menu de l'Administration reste visible
window.addEventListener("resize", function () { window.pharma.voirLienActif(document.querySelector(".admin-nav")); });
window.pharma.zoom.appliquer(window.pharma.zoom.lire());

// Tableaux : l'écran reste fixe (titre, menu, filtres, pagination), seul le tableau défile dans son cadre
// (règle des listes, docs/charte-graphique.md). La hauteur de chaque cadre est ajustée à la place qui reste dans la fenêtre,
// sous ce qui le précède et au-dessus de ce qui le suit de près (pagination, total, note) et de la barre d'état.
window.pharma.tableaux = (function () {
  // Le panier de la caisse (cadre prioritaire) peut descendre plus bas : le bloc client ouvert passe avant lui, un temps
  const BARRE_ETAT = 32, MARGE = 24, MIN = 240, MIN_PRIORITAIRE = 110;   // 110 (2026-11-15) : volet sur deux lots avec carte « lot plus ancien », page à 0
  // data-hauteur-min : un cadre peut accepter moins de 240 px quand l'écran porte déjà un bandeau (ex. « Fixé par le serveur central », lot M7)
  function minimum(c) { return parseInt(c.dataset.hauteurMin, 10) || (c.classList.contains("cadre-prioritaire") ? MIN_PRIORITAIRE : MIN); }
  // Hauteur d'un cadre : plafonnée ; le cadre prioritaire (panier de la caisse) prend en plus toute cette hauteur, vide ou non
  function poser(c, h) {
    const valeur = h + "px";
    if (c.style.maxHeight !== valeur) c.style.maxHeight = valeur;
    if (c.classList.contains("cadre-prioritaire") && c.style.height !== valeur) c.style.height = valeur;
  }
  function hautDansPage(el) { let y = 0; for (let e = el; e; e = e.offsetParent) y += e.offsetTop; return y; }
  // Ce qui suit le cadre dans son conteneur et dans le conteneur au-dessus (petits éléments seulement : pagination, pied)
  function dessous(cadre) {
    let total = 0, niveau = cadre;
    for (let i = 0; i < 2 && niveau && !niveau.classList.contains("page"); i++, niveau = niveau.parentElement) {
      for (let s = niveau.nextElementSibling; s; s = s.nextElementSibling) {
        const h = s.offsetHeight;
        if (h > 160) return total;          // un autre panneau suit : la page défilera de toute façon jusqu'à lui
        total += h + 16;
      }
      const st = niveau.parentElement ? getComputedStyle(niveau.parentElement) : null;
      if (st) total += parseFloat(st.paddingBottom) || 0;
    }
    return total;
  }
  // Cadre placé dans un « cadre-unique » (2026-11-15, Encaisser une dette) : c'est le cadre englobant qui défile seul,
  // le cadre intérieur n'a pas de hauteur propre (pas de barres de défilement imbriquées)
  function interieur(c) { return !!(c.parentElement && c.parentElement.closest(".cadre-unique")); }
  // Listes de propositions ouvertes (.suggestions) écartées de la mesure (2026-11-18) : flottantes et déjà gardées dans la
  // fenêtre par leur propre placement, elles ne sont pas un débordement de l'écran. Comptées, elles réduisaient le panier le
  // temps de leur placement : le champ patient ou médecin sautait d'environ 130 px pendant la frappe.
  function ajuster() {
    const listes = Array.from(document.querySelectorAll(".suggestions")).filter(function (l) { return l.style.display !== "none"; })
      .map(function (l) { return { l: l, haut: l.scrollTop }; });
    listes.forEach(function (x) { x.l.style.display = "none"; });
    try { ajusterCadres(); }
    finally { listes.forEach(function (x) { x.l.style.display = ""; x.l.scrollTop = x.haut; }); }
  }
  function ajusterCadres() {
    const zoom = parseFloat(document.documentElement.style.zoom) || 1;
    const fenetre = window.innerHeight / zoom;
    // Bandeau posé au-dessus de la barre d'état (synchronisation en attente, bascule ; 2026-12-07) : sa hauteur est réservée sous la
    // page, comme celle de la barre d'état ; il ne couvre plus le bas de l'écran
    const bandeauBas = document.querySelector(".bandeau-bas");
    const BAS = BARRE_ETAT + (bandeauBas ? Math.ceil(bandeauBas.offsetHeight) : 0);
    const reserve = bandeauBas ? BAS + "px" : "";
    if (document.body.style.paddingBottom !== reserve) document.body.style.paddingBottom = reserve;
    const hauteurBandeau = bandeauBas ? (BAS - BARRE_ETAT) + "px" : "";
    if (document.documentElement.style.getPropertyValue("--bandeau-bas") !== hauteurBandeau) {
      if (bandeauBas) document.documentElement.style.setProperty("--bandeau-bas", hauteurBandeau); else document.documentElement.style.removeProperty("--bandeau-bas");
    }
    if (document.body.classList.contains("avec-bandeau-bas") !== !!bandeauBas) document.body.classList.toggle("avec-bandeau-bas", !!bandeauBas);
    // Caisse, maquette A (2026-12-01) : l'ensemble (ligne patient, panier, paiement, ligne d'informations) prend toute la hauteur
    // sous l'en-tête, au-dessus de la barre d'état ; seul le panier défile, dans son cadre (règle de hauteur en CSS, flex)
    const caisse = document.querySelector(".caisse-a");
    if (caisse) {
      const page = caisse.closest(".page");
      // sous la page : sa marge basse, puis la place de la barre d'état réservée dans le corps du document
      const bas = (page ? parseFloat(getComputedStyle(page).paddingBottom) || 0 : 0) + BAS;
      const h = Math.max(380, Math.floor(fenetre - hautDansPage(caisse) - bas));
      if (caisse.style.height !== h + "px") caisse.style.height = h + "px";
    }
    document.querySelectorAll(".cadre-unique .tableau-cadre, .cadre-unique .cadre-defilant").forEach(function (c) {
      if (c.style.maxHeight) c.style.maxHeight = "";
      if (c.style.height) c.style.height = "";
    });
    document.querySelectorAll(".tableau-cadre, .cadre-defilant").forEach(function (c) {
      if (c.closest(".voile, .suggestions") || interieur(c)) return;   // fenêtres au-dessus de l'écran : leur propre défilement
      const h = Math.max(minimum(c), Math.floor(fenetre - hautDansPage(c) - dessous(c) - BAS - MARGE));
      poser(c, h);
    });
    // Correction : tant qu'il reste un débordement de l'écran (marges, notes, ligne de filtres ajoutée…), le plus grand cadre le reprend
    const d = document.scrollingElement;
    for (let essai = 0; essai < 8; essai++) {
      // Fractions de pixel comprises : un dépassement de 0,4 px suffit à faire apparaître la barre de défilement de la fenêtre
      const hauteurPage = document.documentElement.getBoundingClientRect().height;
      const deborde = Math.ceil(Math.max(d.scrollHeight - d.clientHeight, hauteurPage - window.innerHeight) / zoom);
      if (deborde <= 0) break;
      const cadres = Array.from(document.querySelectorAll(".tableau-cadre, .cadre-defilant")).filter(function (c) { return !c.closest(".voile, .suggestions") && !interieur(c); });
      // Un cadre marqué « prioritaire » (le panier de la caisse) reprend le débordement avant les autres
      const tries = cadres.sort(function (a, b) {
        const pa = a.classList.contains('cadre-prioritaire') ? 1 : 0, pb = b.classList.contains('cadre-prioritaire') ? 1 : 0;
        return pb - pa || b.clientHeight - a.clientHeight;
      });
      // Le plus grand cadre qui peut encore céder de la place (hauteur réelle au-dessus de son minimum) reprend le débordement ;
      // hauteur réelle, car le contenu peut être plus court que la hauteur permise (sinon la réduction reste sans effet)
      let reduit = false;
      for (const grand of tries) {
        const permise = parseFloat(grand.style.maxHeight) || grand.clientHeight;
        const actuel = Math.min(permise, grand.clientHeight);
        const h = Math.max(minimum(grand), actuel - deborde);
        if (h < actuel) { poser(grand, h); reduit = true; break; }
      }
      if (!reduit) break;   // plus rien à reprendre : l'écran est trop chargé (à découper en rubriques)
    }
    // Panier de la caisse : il descend jusqu'au-dessus de la barre d'état (écran fixe, rien d'autre ne défile)
    const prioritaire = document.querySelector('.cadre-prioritaire');
    const barre = bandeauBas || document.querySelector('.barre-etat');
    const colonne = prioritaire && prioritaire.closest('.colonnes');
    if (prioritaire && barre && colonne && !prioritaire.closest('.voile')) {
      const libre = Math.floor((barre.getBoundingClientRect().top - colonne.getBoundingClientRect().bottom) / zoom) - MARGE;
      const actuel = parseFloat(prioritaire.style.height) || prioritaire.clientHeight;
      if (libre > 2) poser(prioritaire, actuel + libre);
      // Marges sous les colonnes : si la fenêtre déborde encore, le panier rend l'excédent
      const reste = Math.ceil(Math.max(d.scrollHeight - d.clientHeight, document.documentElement.getBoundingClientRect().height - window.innerHeight) / zoom);
      if (reste > 0) poser(prioritaire, Math.max(minimum(prioritaire), (parseFloat(prioritaire.style.height) || prioritaire.clientHeight) - reste));
    }
    // Caisse (2026-11-18) : panier à sa hauteur minimale et écran qui déborde encore (1366 × 768, bandeau de lot…) : le bloc client
    // se résume en une ligne, jamais pendant sa saisie (curseur dans le bloc) ; la page Caisse dit si le repli est permis (data-repli-auto)
    const bloc = document.querySelector('.bloc-client[data-repli-auto]');
    if (bloc && window.pharma._caisse && !bloc.contains(document.activeElement)) {
      const encore = Math.ceil(Math.max(d.scrollHeight - d.clientHeight, document.documentElement.getBoundingClientRect().height - window.innerHeight) / zoom);
      if (encore > 0) window.pharma._caisse.invokeMethodAsync('ReplierClientAuto');
    }
  }
  let prevu = false;
  function planifier()
  {
    if (prevu) return;
    prevu = true;
    requestAnimationFrame(function () { prevu = false; ajuster(); });
    // Second passage après l'affichage complet (polices, données arrivées juste après)
    clearTimeout(planifier._t);
    planifier._t = setTimeout(ajuster, 300);
  }
  function demarrer() {
    new MutationObserver(planifier).observe(document.body, { subtree: true, childList: true });
    window.addEventListener("resize", planifier);
    // Dépliage d'un <details> (relevé de la dette, 2026-11-15) : aucun nœud ajouté, l'observateur ne voit rien ; recalcul au dépliage
    document.addEventListener("toggle", planifier, true);
    planifier();
  }
  if (document.body) demarrer(); else document.addEventListener("DOMContentLoaded", demarrer);
  return { ajuster: ajuster };
})();
// Propositions d'une liste de valeurs (2026-11-30, décision du titulaire) : la liste du système d'un champ <input list> est blanche et ne
// se règle pas ; un champ marqué data-liste="<id de la datalist>" montre à la place la même liste que les propositions pendant la frappe
// (« .suggestions », couleurs du thème clair ou sombre) : valeurs qui contiennent le texte tapé (sans tenir compte des majuscules ni des
// accents, partie tapée surlignée), 10 au plus ; flèches haut et bas, Entrée pour choisir, Échap pour fermer ; le texte tapé reste
// accepté. Choisir remplit le champ et déclenche « input » et « change » (liaison Blazor du poste, formulaire du central).
(function () {
  var MAX = 10;
  var ouvert = null;   // { champ, ul, valeurs, actif }
  function cle(t) { return (t || "").normalize("NFD").replace(/[̀-ͯ]/g, "").toLowerCase(); }
  function liste(champ) {
    var dl = document.getElementById(champ.getAttribute("data-liste"));
    return dl ? Array.prototype.map.call(dl.querySelectorAll("option"), function (o) { return o.value; }).filter(Boolean) : [];
  }
  // Valeurs relues au serveur pendant la frappe (ex. Stock › Produits) : la liste ouverte suit la datalist mise à jour
  var champSuivi = null;
  var suivi = new MutationObserver(function () {
    if (champSuivi && document.activeElement === champSuivi) ouvrir(champSuivi);
  });
  function fermer() {
    suivi.disconnect();
    champSuivi = null;
    if (!ouvert) return;
    if (ouvert.ul.parentNode) ouvert.ul.parentNode.removeChild(ouvert.ul);
    ouvert.champ.setAttribute("aria-expanded", "false");
    ouvert.champ.removeAttribute("aria-activedescendant");
    ouvert = null;
  }
  // Partie tapée surlignée (<mark>), comme Surlignage.Surligner côté poste
  function texteSurligne(valeur, tape, cible) {
    var i = tape ? cle(valeur).indexOf(cle(tape)) : -1;
    if (i < 0) { cible.textContent = valeur; return; }
    cible.appendChild(document.createTextNode(valeur.slice(0, i)));
    var m = document.createElement("mark");
    m.textContent = valeur.slice(i, i + tape.length);
    cible.appendChild(m);
    cible.appendChild(document.createTextNode(valeur.slice(i + tape.length)));
  }
  function marquer(i) {
    if (!ouvert) return;
    ouvert.actif = i;
    Array.prototype.forEach.call(ouvert.ul.querySelectorAll("button"), function (b, j) {
      b.classList.toggle("actif", j === i);
      b.parentNode.setAttribute("aria-selected", j === i ? "true" : "false");
    });
    if (i >= 0) {
      var li = ouvert.ul.children[i];
      ouvert.champ.setAttribute("aria-activedescendant", li.id);
      li.scrollIntoView({ block: "nearest" });
    } else ouvert.champ.removeAttribute("aria-activedescendant");
  }
  function choisir(valeur) {
    if (!ouvert) return;
    var champ = ouvert.champ;
    fermer();
    champ.value = valeur;
    champ.dataset.listeChoisi = "1";
    champ.dispatchEvent(new Event("input", { bubbles: true }));
    champ.dispatchEvent(new Event("change", { bubbles: true }));
    delete champ.dataset.listeChoisi;
  }
  function ouvrir(champ) {
    var tape = champ.value.trim();
    var valeurs = liste(champ).filter(function (v) { return !tape || cle(v).indexOf(cle(tape)) >= 0; });
    // Valeur déjà choisie telle quelle : rien à proposer
    if (valeurs.length === 1 && cle(valeurs[0]) === cle(tape)) valeurs = [];
    valeurs = valeurs.slice(0, MAX);
    fermer();
    var dl = document.getElementById(champ.getAttribute("data-liste"));
    if (dl) { champSuivi = champ; suivi.observe(dl, { childList: true, subtree: true, attributes: true }); }
    if (!valeurs.length) return;
    var parent = champ.parentNode;
    if (getComputedStyle(parent).position === "static") parent.style.position = "relative";
    var ul = document.createElement("ul");
    ul.className = "suggestions propositions-liste";
    ul.id = (champ.id || "champ") + "-propositions";
    ul.setAttribute("role", "listbox");
    valeurs.forEach(function (v, i) {
      var li = document.createElement("li");
      li.id = ul.id + "-" + i;
      li.setAttribute("role", "option");
      li.setAttribute("aria-selected", "false");
      var b = document.createElement("button");
      b.type = "button";
      b.tabIndex = -1;
      var s = document.createElement("strong");
      texteSurligne(v, tape, s);
      b.appendChild(s);
      b.addEventListener("mousedown", function (e) { e.preventDefault(); choisir(v); });
      b.addEventListener("mouseenter", function () { marquer(i); });
      li.appendChild(b);
      ul.appendChild(li);
    });
    // Juste après le champ : la liste se place sous lui (.suggestions : position absolue dans son conteneur)
    parent.insertBefore(ul, champ.nextSibling);
    champ.setAttribute("role", "combobox");
    champ.setAttribute("aria-autocomplete", "list");
    champ.setAttribute("aria-controls", ul.id);
    champ.setAttribute("aria-expanded", "true");
    ouvert = { champ: champ, ul: ul, valeurs: valeurs, actif: -1 };
  }
  function champListe(e) { var c = e.target; return c && c.matches && c.matches("input[data-liste]") ? c : null; }
  document.addEventListener("input", function (e) {
    var c = champListe(e);
    if (c && !c.dataset.listeChoisi) ouvrir(c);
  }, true);
  document.addEventListener("focusin", function (e) {
    var c = champListe(e);
    if (c && !c.disabled && !c.readOnly) { c.setAttribute("autocomplete", "off"); ouvrir(c); }
  });
  document.addEventListener("focusout", function (e) { if (ouvert && e.target === ouvert.champ) fermer(); });
  document.addEventListener("keydown", function (e) {
    var c = champListe(e);
    if (!c) return;
    if (!ouvert || ouvert.champ !== c) {
      if (e.key === "ArrowDown") { ouvrir(c); if (ouvert) { e.preventDefault(); marquer(0); } }
      return;
    }
    var n = ouvert.valeurs.length;
    if (e.key === "ArrowDown") { e.preventDefault(); marquer((ouvert.actif + 1) % n); }
    else if (e.key === "ArrowUp") { e.preventDefault(); marquer(ouvert.actif <= 0 ? n - 1 : ouvert.actif - 1); }
    else if (e.key === "Enter" && ouvert.actif >= 0) { e.preventDefault(); e.stopPropagation(); choisir(ouvert.valeurs[ouvert.actif]); }
    else if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); fermer(); }
  }, true);
  window.addEventListener("resize", fermer);
})();
// Calendrier maison (2026-11-30, décision du titulaire) : la fenêtre du calendrier de Windows ne se règle pas ; tout champ date (et la
// partie date d'un champ date et heure) ouvre à la place un calendrier au style des propositions pendant la frappe (« .suggestions »,
// couleurs du thème clair ou sombre). Ouverture : clic dans le champ, Alt + flèche bas ou F4. Mois et année en tête avec flèches, semaine
// du lundi au dimanche, aujourd'hui entouré, date choisie en gras sur fond vert clair avec liseré, jours hors des bornes (min, max)
// grisés ; « Aujourd'hui » et « Effacer ». Clavier, calendrier ouvert : flèches (jour, semaine), Page préc. / Page suiv. (mois), Entrée
// pour choisir, Échap pour fermer. La saisie au clavier dans le champ reste possible (le calendrier la suit). Choisir remplit le champ
// et déclenche « input » et « change » (liaison Blazor du poste, formulaire du central). Date et heure : l'heure déjà saisie est gardée
// (00:00 si aucune).
(function () {
  var MOIS = new Intl.DateTimeFormat("fr-FR", { month: "long", year: "numeric", timeZone: "UTC" });
  var JOUR = new Intl.DateTimeFormat("fr-FR", { weekday: "long", day: "numeric", month: "long", year: "numeric", timeZone: "UTC" });
  var SEMAINE = ["lu", "ma", "me", "je", "ve", "sa", "di"];
  // Champs mois (titulaire, 2026-12-17 : « il faut qu'il soit maison partout ») : même calendrier, une grille de 12 mois sous l'année
  var MOIS_COURT = new Intl.DateTimeFormat("fr-FR", { month: "short", timeZone: "UTC" });
  var ANNEE = new Intl.DateTimeFormat("fr-FR", { year: "numeric", timeZone: "UTC" });
  var cal = null;   // { champ, panneau, actif }
  var BAS = 40;      // barre d'état du poste, jamais recouverte
  function estChamp(c) {
    return !!(c && c.matches && c.matches('input[type="date"], input[type="datetime-local"], input[type="month"], input[type="time"]') && !c.disabled && !c.readOnly);
  }
  function estMois(c) { return c.type === "month"; }
  function estHeure(c) { return c.type === "time"; }
  function deux(n) { return (n < 10 ? "0" : "") + n; }
  // « 2026-12-17 », « 2026-12-17T09:30 » ou « 2026-12 » (champ mois : le 1er du mois)
  function versDate(t) {
    var m = /^(\d{4})-(\d{2})(?:-(\d{2}))?/.exec(t || "");
    return m ? new Date(Date.UTC(+m[1], +m[2] - 1, m[3] ? +m[3] : 1)) : null;
  }
  function enTexte(d, mois) { return d.toISOString().slice(0, mois ? 7 : 10); }
  function aujourdhui() { var n = new Date(); return new Date(Date.UTC(n.getFullYear(), n.getMonth(), n.getDate())); }
  function moisCourant() { var n = new Date(); return new Date(Date.UTC(n.getFullYear(), n.getMonth(), 1)); }
  function plusJours(d, n) { return new Date(d.getTime() + n * 86400000); }
  function plusMois(d, n) {
    var r = new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() + n, 1));
    var dernier = new Date(Date.UTC(r.getUTCFullYear(), r.getUTCMonth() + 1, 0)).getUTCDate();
    r.setUTCDate(Math.min(d.getUTCDate(), dernier));
    return r;
  }
  function permis(c, d) { var min = versDate(c.min), max = versDate(c.max); return (!min || d >= min) && (!max || d <= max); }
  function dansBornes(c, d) {
    var min = versDate(c.min), max = versDate(c.max);
    return min && d < min ? min : max && d > max ? max : d;
  }
  function memeJour(a, b) { return !!(a && b) && a.getTime() === b.getTime(); }
  // Sous le champ s'il y a la place avant le bas, sinon au-dessus, sinon le plus bas possible sans passer sous l'en-tête
  function placer() {
    if (!cal) return;
    var c = cal.champ, p = cal.panneau;
    if (!c.isConnected) { fermer(); return; }
    var zoom = parseFloat(document.documentElement.style.zoom) || 1;
    var rc = c.getBoundingClientRect();
    var ent = document.querySelector(".entete"), plafond = ent ? ent.getBoundingClientRect().bottom : 0;
    var bas = window.innerHeight - BAS * zoom;
    if (rc.bottom < plafond || rc.top > bas) { fermer(); return; }
    var h = p.offsetHeight * zoom, w = p.offsetWidth * zoom, marge = 4 * zoom;
    var haut = rc.bottom + marge;
    if (haut + h > bas) haut = rc.top - marge - h >= plafond ? rc.top - marge - h : Math.max(plafond, bas - h);
    var gauche = rc.left;
    if (gauche + w > document.documentElement.clientWidth - 8) gauche = Math.max(8, rc.right - w);
    p.style.top = haut / zoom + "px";
    p.style.left = gauche / zoom + "px";
  }
  function fermer() {
    if (!cal) return;
    if (cal.panneau.parentNode) cal.panneau.parentNode.removeChild(cal.panneau);
    cal.champ.setAttribute("aria-expanded", "false");
    cal = null;
  }
  function choisir(d) {
    if (!cal) return;
    var c = cal.champ;
    fermer();
    var v = d ? enTexte(d, estMois(c)) : "";
    if (d && c.type === "datetime-local") v += "T" + ((/T(\d{2}:\d{2})/.exec(c.value) || [])[1] || "00:00");
    c.value = v;
    c.dispatchEvent(new Event("input", { bubbles: true }));
    c.dispatchEvent(new Event("change", { bubbles: true }));
  }
  function bouton(texte, classe, etiquette, action, inactif) {
    var b = document.createElement("button");
    b.type = "button";
    b.tabIndex = -1;
    b.className = classe;
    b.textContent = texte;
    if (etiquette) b.setAttribute("aria-label", etiquette);
    if (inactif) b.disabled = true;
    else b.addEventListener("click", action);
    return b;
  }
  // Champ mois : année en tête (flèches grisées quand toute l'année voisine est hors des bornes), 12 mois sur 3 lignes, « Ce mois-ci »
  function dessinerMois() {
    var p = cal.panneau, c = cal.champ, a = cal.actif, choisie = versDate(c.value), courant = moisCourant();
    var an = a.getUTCFullYear(), min = versDate(c.min), max = versDate(c.max);
    p.textContent = "";
    var entete = document.createElement("div");
    entete.className = "cal-entete";
    entete.appendChild(bouton("‹", "cal-nav", "Année précédente", function () { cal.actif = dansBornes(c, plusMois(cal.actif, -12)); dessiner(); },
      !!(min && new Date(Date.UTC(an - 1, 11, 1)) < min)));
    var titre = document.createElement("span");
    titre.className = "cal-titre";
    titre.setAttribute("aria-live", "polite");
    titre.textContent = ANNEE.format(a);
    entete.appendChild(titre);
    entete.appendChild(bouton("›", "cal-nav", "Année suivante", function () { cal.actif = dansBornes(c, plusMois(cal.actif, 12)); dessiner(); },
      !!(max && new Date(Date.UTC(an + 1, 0, 1)) > max)));
    p.appendChild(entete);
    var grille = document.createElement("div");
    grille.className = "cal-grille cal-grille-mois";
    grille.setAttribute("role", "grid");
    for (var i = 0; i < 12; i++) {
      (function (d) {
        var classes = "cal-jour" + (memeJour(d, courant) ? " aujourdhui" : "") + (memeJour(d, choisie) ? " choisi" : "") + (memeJour(d, a) ? " actif" : "");
        var b = bouton(MOIS_COURT.format(d), classes, MOIS.format(d), function () { choisir(d); }, !permis(c, d));
        b.setAttribute("role", "gridcell");
        b.setAttribute("aria-selected", memeJour(d, choisie) ? "true" : "false");
        if (memeJour(d, a)) { b.id = p.id + "-actif"; c.setAttribute("aria-activedescendant", b.id); }
        grille.appendChild(b);
      })(new Date(Date.UTC(an, i, 1)));
    }
    p.appendChild(grille);
    var pied = document.createElement("div");
    pied.className = "cal-pied";
    pied.appendChild(bouton("Ce mois-ci", "cal-action", null, function () { choisir(courant); }, !permis(c, courant)));
    pied.appendChild(bouton("Effacer", "cal-action", null, function () { choisir(null); }, !c.value));
    p.appendChild(pied);
  }
  // Champ heure (titulaire, 2026-12-17 : sélecteur d'heure maison) : heure choisie en tête, grille des heures 00 à 23 puis des minutes
  // de 5 en 5 ; un clic sur une heure garde les minutes déjà saisies (00 sinon), un clic sur les minutes ferme. La saisie au clavier dans
  // le champ reste possible (une minute hors des pas de 5 n'est simplement pas en avant). Pied « Effacer » et « OK ».
  function dessinerHeure() {
    var p = cal.panneau, c = cal.champ, m = /^(\d{2}):(\d{2})/.exec(c.value || ""), h = m ? +m[1] : null, mn = m ? +m[2] : null;
    p.textContent = "";
    var entete = document.createElement("div");
    entete.className = "cal-entete";
    var titre = document.createElement("span");
    titre.className = "cal-titre";
    titre.setAttribute("aria-live", "polite");
    titre.textContent = m ? m[1] + ":" + m[2] : "Heure";
    entete.appendChild(titre);
    p.appendChild(entete);
    function section(nom, valeurs, courante, action, etiquette) {
      var t = document.createElement("div");
      t.className = "cal-jour-semaine cal-section";
      t.textContent = nom;
      t.setAttribute("aria-hidden", "true");
      p.appendChild(t);
      var g = document.createElement("div");
      g.className = "cal-grille cal-grille-heure";
      g.setAttribute("role", "grid");
      valeurs.forEach(function (v) {
        var b = bouton(deux(v), "cal-jour" + (v === courante ? " choisi" : ""), etiquette(v), function () { action(v); });
        b.setAttribute("role", "gridcell");
        b.setAttribute("aria-selected", v === courante ? "true" : "false");
        g.appendChild(b);
      });
      p.appendChild(g);
    }
    var heures = [], minutes = [];
    for (var i = 0; i < 24; i++) heures.push(i);
    for (var j = 0; j < 60; j += 5) minutes.push(j);
    section("Heures", heures, h, function (v) { poserHeure(deux(v) + ":" + deux(mn === null ? 0 : mn), false); }, function (v) { return v + " h"; });
    section("Minutes", minutes, mn, function (v) { poserHeure(deux(h === null ? 0 : h) + ":" + deux(v), true); }, function (v) { return v + " min"; });
    var pied = document.createElement("div");
    pied.className = "cal-pied";
    pied.appendChild(bouton("Effacer", "cal-action", null, function () { poserHeure("", true); }, !c.value));
    pied.appendChild(bouton("OK", "cal-action", null, fermer));
    p.appendChild(pied);
  }
  function poserHeure(v, fin) {
    var c = cal.champ;
    c.value = v;
    c.dispatchEvent(new Event("input", { bubbles: true }));
    c.dispatchEvent(new Event("change", { bubbles: true }));
    if (fin) fermer(); else dessiner();
  }
  function dessiner() {
    if (estHeure(cal.champ)) { dessinerHeure(); return; }
    if (estMois(cal.champ)) { dessinerMois(); return; }
    var p = cal.panneau, c = cal.champ, a = cal.actif, choisie = versDate(c.value), auj = aujourdhui();
    p.textContent = "";
    var entete = document.createElement("div");
    entete.className = "cal-entete";
    // Flèches de mois grisées quand tout le mois voisin est hors des bornes du champ (min, max)
    var min = versDate(c.min), max = versDate(c.max);
    var avant = new Date(Date.UTC(a.getUTCFullYear(), a.getUTCMonth(), 0)), apres = new Date(Date.UTC(a.getUTCFullYear(), a.getUTCMonth() + 1, 1));
    entete.appendChild(bouton("‹", "cal-nav", "Mois précédent", function () { cal.actif = dansBornes(c, plusMois(cal.actif, -1)); dessiner(); }, !!(min && avant < min)));
    var titre = document.createElement("span");
    titre.className = "cal-titre";
    titre.setAttribute("aria-live", "polite");
    titre.textContent = MOIS.format(a);
    entete.appendChild(titre);
    entete.appendChild(bouton("›", "cal-nav", "Mois suivant", function () { cal.actif = dansBornes(c, plusMois(cal.actif, 1)); dessiner(); }, !!(max && apres > max)));
    p.appendChild(entete);
    var grille = document.createElement("div");
    grille.className = "cal-grille";
    grille.setAttribute("role", "grid");
    SEMAINE.forEach(function (s) {
      var j = document.createElement("span");
      j.className = "cal-jour-semaine";
      j.textContent = s;
      j.setAttribute("aria-hidden", "true");
      grille.appendChild(j);
    });
    var premier = new Date(Date.UTC(a.getUTCFullYear(), a.getUTCMonth(), 1));
    var debut = plusJours(premier, -((premier.getUTCDay() + 6) % 7));
    for (var i = 0; i < 42; i++) {
      (function (d) {
        var classes = "cal-jour" + (d.getUTCMonth() !== a.getUTCMonth() ? " autre-mois" : "") + (memeJour(d, auj) ? " aujourdhui" : "")
          + (memeJour(d, choisie) ? " choisi" : "") + (memeJour(d, a) ? " actif" : "");
        var b = bouton(String(d.getUTCDate()), classes, JOUR.format(d), function () { choisir(d); }, !permis(c, d));
        b.setAttribute("role", "gridcell");
        b.setAttribute("aria-selected", memeJour(d, choisie) ? "true" : "false");
        if (memeJour(d, a)) { b.id = p.id + "-actif"; c.setAttribute("aria-activedescendant", b.id); }
        grille.appendChild(b);
      })(plusJours(debut, i));
    }
    p.appendChild(grille);
    var pied = document.createElement("div");
    pied.className = "cal-pied";
    pied.appendChild(bouton("Aujourd’hui", "cal-action", null, function () { choisir(auj); }, !permis(c, auj)));
    pied.appendChild(bouton("Effacer", "cal-action", null, function () { choisir(null); }, !c.value));
    p.appendChild(pied);
  }
  function ouvrir(c) {
    if (cal && cal.champ === c) return;
    fermer();
    var p = document.createElement("div");
    p.className = "suggestions calendrier-maison";
    p.id = (c.id || "date") + "-calendrier";
    p.setAttribute("role", "dialog");
    p.setAttribute("aria-label", estHeure(c) ? "Choix de l’heure" : estMois(c) ? "Choix du mois" : "Calendrier");
    if (estHeure(c)) p.classList.add("selecteur-heure");
    // Le curseur reste dans le champ : un clic dans le calendrier ne lui retire jamais le focus
    p.addEventListener("mousedown", function (e) { e.preventDefault(); });
    // Recette du 2026-12-17 : posé au-dessus de toute la page (fixe, dans body), contre le champ ; plus coupé par un cadre défilant
    // ni recouvert par la suite du formulaire. Replacé quand un cadre défile ; fermé si le champ sort de la vue ou disparaît.
    document.body.appendChild(p);
    c.setAttribute("aria-haspopup", "dialog");
    c.setAttribute("aria-expanded", "true");
    c.setAttribute("aria-controls", p.id);
    cal = { champ: c, panneau: p, actif: estHeure(c) ? null : dansBornes(c, versDate(c.value) || (estMois(c) ? moisCourant() : aujourdhui())) };
    dessiner();
    placer();
  }
  document.addEventListener("click", function (e) { if (estChamp(e.target)) ouvrir(e.target); });
  document.addEventListener("input", function (e) {
    if (cal && e.target === cal.champ) {
      if (estHeure(cal.champ)) { dessiner(); return; }
      var d = versDate(cal.champ.value); if (d) { cal.actif = d; dessiner(); }
    }
  });
  document.addEventListener("focusout", function (e) { if (cal && e.target === cal.champ) fermer(); });
  window.addEventListener("resize", fermer);
  document.addEventListener("scroll", function () { if (cal) placer(); }, true);
  document.addEventListener("keydown", function (e) {
    var c = e.target;
    if (!estChamp(c)) return;
    if (!cal || cal.champ !== c) {
      if ((e.altKey && e.key === "ArrowDown") || e.key === "F4") { e.preventDefault(); e.stopImmediatePropagation(); ouvrir(c); }
      return;
    }
    // Champ heure : les flèches restent au champ (heure, minutes) ; Entrée et Échap ferment le sélecteur
    if (estHeure(c)) {
      if (e.key === "Enter" || e.key === "Escape") { e.preventDefault(); e.stopImmediatePropagation(); fermer(); }
      else if (e.key === "Tab" || (e.altKey && e.key === "ArrowUp")) fermer();
      return;
    }
    // Champ mois : flèches d'un mois (gauche, droite) ou d'une ligne de 4 (haut, bas), Page préc. / suiv. d'une année
    var a = cal.actif, n = null, mo = estMois(c);
    switch (e.key) {
      case "ArrowLeft": n = mo ? plusMois(a, -1) : plusJours(a, -1); break;
      case "ArrowRight": n = mo ? plusMois(a, 1) : plusJours(a, 1); break;
      case "ArrowUp": if (e.altKey) { fermer(); e.preventDefault(); return; } n = mo ? plusMois(a, -4) : plusJours(a, -7); break;
      case "ArrowDown": n = mo ? plusMois(a, 4) : plusJours(a, 7); break;
      case "PageUp": n = plusMois(a, mo ? -12 : -1); break;
      case "PageDown": n = plusMois(a, mo ? 12 : 1); break;
      case "Enter":
        e.preventDefault(); e.stopImmediatePropagation();
        if (permis(c, a)) choisir(a);
        return;
      case "Escape": e.preventDefault(); e.stopImmediatePropagation(); fermer(); return;
      case "Tab": fermer(); return;
      default: return;
    }
    e.preventDefault();
    e.stopImmediatePropagation();
    // Le clavier reste dans les dates permises (min, max) : Entrée choisit toujours une date valable
    cal.actif = dansBornes(c, n);
    dessiner();
  }, true);
})();

// Lecture complète d'un texte long (Tracodex Qarib, charte de publication) : le composant est prévenu une seule fois, quand le cadre
// a été défilé jusqu'à sa fin (ou quand tout le texte tient sans défiler). Le contrôle attend la mise en place du cadre par
// window.pharma.tableaux (hauteur ajustée à la fenêtre), sinon un texte encore déployé serait pris pour lu.
window.pharma.lecture = (function () {
  function surveiller(cadre, reference) {
    if (!cadre || !reference) return;
    let fait = false;
    function verifier() {
      if (fait || !cadre.isConnected) return;
      if (cadre.scrollTop + cadre.clientHeight >= cadre.scrollHeight - 4) {
        fait = true;
        cadre.removeEventListener("scroll", verifier);
        window.removeEventListener("resize", verifier);
        reference.invokeMethodAsync("LectureTerminee").catch(function () { });
      }
    }
    cadre.addEventListener("scroll", verifier, { passive: true });
    window.addEventListener("resize", verifier);
    setTimeout(verifier, 500);
  }
  return { surveiller: surveiller };
})();

// Effet d'appui (titulaire, 2026-12-15 : « ça le fait reculer puis avancer en bronze, à faire sur tous les boutons ») : au relâchement
// (pointerup, ou Entrée et Espace au clavier), la classe « appui-relache » est reposée sur le bouton pour rejouer l'avance en bronze
// (animation CSS de 250 ms, feuille de style), même sur un bouton déjà focalisé ; elle est retirée à la fin de l'animation. L'état
// enfoncé pendant l'appui est en CSS seul (:active). Bouton inactif : rien.
(function () {
  var CIBLES = "button, a[href], summary, [role='button'], [role='tab'], .puce, .etiquette-caisse, .carte-role";
  function rejouer(evenement) {
    var cible = evenement.target && evenement.target.closest ? evenement.target.closest(CIBLES) : null;
    if (!cible || cible.matches(":disabled, [aria-disabled='true']")) return;
    cible.classList.remove("appui-relache");
    void cible.offsetWidth;   // relance l'animation même si la classe était encore posée
    cible.classList.add("appui-relache");
    setTimeout(function () { cible.classList.remove("appui-relache"); }, 600);   // si l'animation ne démarre pas (mouvement réduit)
  }
  document.addEventListener("pointerup", rejouer, true);
  document.addEventListener("keyup", function (e) { if (e.key === "Enter" || e.key === " ") rejouer(e); }, true);
  document.addEventListener("animationend", function (e) {
    if (e.animationName && e.animationName.indexOf("appui-bronze") === 0 && e.target.classList) e.target.classList.remove("appui-relache");
  }, true);
})();
