// Écrans du central (lot S7.1) : seul script de la page (CSP « script-src 'self' », aucun script en ligne).
// 1. Écran fixe : chaque tableau (.tableau-cadre) prend la hauteur restante de la fenêtre et défile seul dans son cadre
//    (même règle que poste.js du poste, en plus simple : pas de zoom, pas de caisse).
// 2. Bouton « Copier » du code d'activation (data-copier = id de l'élément à copier).
// 3. Choix de l'affichage (clair, sombre, automatique) appliqué dès qu'il change.
// 4. Après une saisie refusée, les champs remplis sont remis (jamais un mot de passe ni un code).
// 5. Déconnexion après inactivité (script central 040) : bandeau « Rester connecté » une minute avant l'échéance, puis déconnexion
//    d'elle-même (les données quittent l'écran). Un utilisateur actif n'est jamais déconnecté : clic, touche, défilement dans la page
//    retardent le bandeau et préviennent le serveur une fois par minute au plus ; aucune requête sans action de l'utilisateur.
// 6. Zones de texte libre (ZoneTexte, 2026-11-30) : grandissent avec le texte de 4 à 8 lignes puis défilent, un seul paragraphe
//    (Entrée n'insère rien et envoie le formulaire, retour à la ligne collé remplacé par une espace), compteur « 123 / 500 » en
//    attention dès 90 %, longueur minimale contrôlée (minlength) ; les tableaux et panneaux gardent leur défilement (2026-12-01).
(function () {
  "use strict";
  var MARGE = 16, MINIMUM = 140;

  function dessous(cadre) {
    var total = 0;
    for (var n = cadre; n && !n.classList.contains("page"); n = n.parentElement) {
      // Seuls les éléments placés SOUS n comptent : une colonne voisine (grille à deux colonnes, ex. Comptes) est à côté, pas dessous
      var bas = n.getBoundingClientRect().bottom - 1;
      for (var s = n.nextElementSibling; s; s = s.nextElementSibling)
        if (s.getBoundingClientRect().top >= bas) total += s.offsetHeight + 16;
      var st = n.parentElement ? getComputedStyle(n.parentElement) : null;
      if (st) total += parseFloat(st.paddingBottom) || 0;
    }
    return total;
  }

  // Zone à deux colonnes (data-hauteur-restante, ex. Réglages communs) : hauteur réelle restante de la fenêtre (messages compris),
  // ses panneaux défilent dedans ; rien sous 1 100 px de large (colonnes empilées, hauteur libre)
  function zones() {
    var liste = Array.prototype.slice.call(document.querySelectorAll("[data-hauteur-restante]"));
    liste.forEach(function (z) { z.style.height = ""; });
    if (window.innerWidth <= 1100) return [];
    liste.forEach(function (z) {
      var haut = z.getBoundingClientRect().top + window.scrollY;
      z.style.height = Math.max(260, Math.floor(window.innerHeight - haut - dessous(z) - MARGE)) + "px";
    });
    return liste;
  }

  // Hauteur minimale d'un cadre : MINIMUM, ou data-hauteur-min d'un parent (page chargée en formulaires, ex. Ordres de l'officine)
  function minimum(c) {
    var p = c.closest("[data-hauteur-min]");
    var v = p ? parseInt(p.getAttribute("data-hauteur-min"), 10) : NaN;
    return isNaN(v) ? MINIMUM : Math.max(80, v);
  }

  // Position de défilement des conteneurs qui défilent (tableaux, panneaux d'une zone à deux colonnes, zones de texte) : remettre leur
  // hauteur à vide le temps de la mesure les ramène en haut ; ajuster() les remet là où l'utilisateur les avait laissés (revue du 2026-12-01)
  function positions() {
    var l = [];
    Array.prototype.forEach.call(document.querySelectorAll(".tableau-cadre, [data-hauteur-restante], [data-hauteur-restante] *"), function (n) {
      if (n.scrollTop > 0) l.push([n, n.scrollTop]);
    });
    return l;
  }

  function ajuster() {
    var gardees = positions();
    ajusterHauteurs();
    gardees.forEach(function (p) { p[0].scrollTop = p[1]; });
  }

  function ajusterHauteurs() {
    var zonesFixes = zones();
    var cadres = Array.prototype.slice.call(document.querySelectorAll(".tableau-cadre"));
    cadres.forEach(function (c) { c.style.maxHeight = ""; });
    cadres.forEach(function (c) {
      var haut = c.getBoundingClientRect().top + window.scrollY;
      var h = Math.max(minimum(c), Math.floor(window.innerHeight - haut - dessous(c) - MARGE));
      c.style.maxHeight = h + "px";
    });
    // Reste un débordement (marges, notes) : le plus grand cadre le reprend
    var d = document.scrollingElement;
    for (var essai = 0; essai < 4; essai++) {
      var deborde = Math.ceil(d.scrollHeight - d.clientHeight);
      if (deborde <= 0) break;
      if (zonesFixes.length > 0) {
        var z = zonesFixes[0], hz = parseFloat(z.style.height) || z.clientHeight, nz = Math.max(260, hz - deborde);
        if (nz < hz) { z.style.height = nz + "px"; continue; }
      }
      if (cadres.length === 0) break;
      var grand = cadres.slice().sort(function (a, b) { return b.clientHeight - a.clientHeight; })[0];
      var actuel = parseFloat(grand.style.maxHeight) || grand.clientHeight;
      var h = Math.max(minimum(grand), actuel - deborde);
      if (h >= actuel) break;
      grand.style.maxHeight = h + "px";
    }
    // Espace encore libre sous la page (estimation de « dessous » trop large) : la zone le reprend, sans jamais faire défiler
    zonesFixes.forEach(function (z) {
      var libre = Math.floor(window.innerHeight - document.documentElement.getBoundingClientRect().height);
      if (libre > 2) z.style.height = (parseFloat(z.style.height) + libre - 2) + "px";
    });
  }

  function copier(e) {
    var bouton = e.target.closest("[data-copier]");
    if (!bouton) return;
    var cible = document.getElementById(bouton.getAttribute("data-copier"));
    if (!cible || !navigator.clipboard) return;
    navigator.clipboard.writeText(cible.textContent.trim()).then(function () {
      var fait = document.querySelector('[data-copie-faite="' + bouton.getAttribute("data-copier") + '"]');
      if (fait) fait.hidden = false;
    });
  }

  // 4. Saisie gardée après un refus (« Enregistrer », e-mail d'essai, contact, ordres…) : à l'envoi d'un formulaire, ses valeurs
  //    sont gardées pour l'onglet (sessionStorage, jamais dans l'adresse ni au serveur) ; si la page revient avec « ?erreur= », elles
  //    sont remises dans les champs de même nom ; « ?ok= » les efface. JAMAIS gardés : mot de passe, code de confirmation, champs
  //    cachés (jeton anti-falsification, retour), code d'invitation d'un réseau d'entraide.
  var CLE_SAISIE = "pharma-saisie:";
  function gardable(c) {
    if (!c.name || c.disabled) return false;
    var type = (c.type || "").toLowerCase();
    if (type === "password" || type === "hidden" || type === "submit" || type === "button" || type === "file") return false;
    return !/^(code|__RequestVerificationToken|mot_de_passe|retour|confirmation|invitation)$/i.test(c.name);
  }
  function garderSaisie(e) {
    var f = e.target;
    if (!f || f.tagName !== "FORM" || (f.method || "").toLowerCase() !== "post") return;
    var valeurs = {};
    Array.prototype.forEach.call(f.elements, function (c) {
      if (!gardable(c)) return;
      if (c.type === "checkbox" || c.type === "radio") { if (c.checked) valeurs[c.name + "=" + c.value] = true; }
      else valeurs[c.name] = c.value;
    });
    try { sessionStorage.setItem(CLE_SAISIE + location.pathname, JSON.stringify(valeurs)); } catch (x) { /* stockage indisponible */ }
  }
  function remettreSaisie() {
    var cle = CLE_SAISIE + location.pathname, texte = null;
    var params = new URLSearchParams(location.search);
    try {
      if (params.has("ok")) { sessionStorage.removeItem(cle); return; }
      if (!params.has("erreur")) return;
      texte = sessionStorage.getItem(cle);
    } catch (x) { return; }
    if (!texte) return;
    var valeurs;
    try { valeurs = JSON.parse(texte); } catch (x) { return; }
    Array.prototype.forEach.call(document.querySelectorAll("main form[method=post] [name], form[method=post] [name]"), function (c) {
      if (!gardable(c)) return;
      if (c.type === "checkbox" || c.type === "radio") c.checked = !!valeurs[c.name + "=" + c.value];
      else if (Object.prototype.hasOwnProperty.call(valeurs, c.name)) c.value = valeurs[c.name];
    });
  }

  // 6. Zones de texte libre (textarea[data-zone-texte], composant ZoneTexte) : sans script, zone de 4 lignes redimensionnable et
  //    compteur masqué ; avec le script, la zone suit son texte (hauteur bornée par app.css : 4 à 8 lignes, puis défilement dans la
  //    zone), le texte reste en un seul paragraphe comme le champ d'une ligne d'avant et le compteur s'affiche. Le serveur web remet
  //    aussi les retours à la ligne en espaces (TexteSaisi.UnParagraphe) : une saisie sans script n'est jamais refusée pour ça.
  var ATTENTION = 0.9;
  function compter(z) {
    var c = document.querySelector('[data-compteur-de="' + z.id + '"]');
    if (!c) return;
    var max = parseInt(z.getAttribute("maxlength"), 10), n = z.value.length;
    c.textContent = n + " / " + (max > 0 ? max : "");
    c.classList.toggle("texte-attention", max > 0 && n >= Math.ceil(max * ATTENTION));
    c.hidden = false;
  }
  function suivreHauteur(z) {
    if (!z.offsetParent) return;   // zone masquée : rien à mesurer (hauteur minimale de 4 lignes par app.css)
    var d = document.scrollingElement, avant = z.offsetHeight, defile = z.scrollTop;
    var permis = Math.max(0, Math.ceil(d.scrollHeight - d.clientHeight));   // défilement déjà là (formulaire ouvert à la demande)
    z.style.height = "auto";
    var bord = z.offsetHeight - z.clientHeight, voulu = z.scrollHeight + bord;
    // Zone déjà bridée (plus de place sous elle) et texte toujours plus haut : elle garde sa hauteur, sans grandir puis être
    // rebridée à chaque frappe ; les tableaux ne bougent pas
    var bridee = parseFloat(z.getAttribute("data-hauteur-bridee")) || 0;
    if (bridee > 0 && voulu >= bridee) { z.style.height = bridee + "px"; z.scrollTop = defile; return; }
    z.removeAttribute("data-hauteur-bridee");
    z.style.height = voulu + "px";
    z.scrollTop = defile;
    if (z.offsetHeight === avant) return;
    ajuster();   // la page reste fixe : les tableaux reprennent la place
    // Plus de place sous la zone : elle cesse de grandir (jamais sous 4 lignes) et son texte défile dedans, la page ne défile pas
    var deborde = Math.ceil(d.scrollHeight - d.clientHeight) - permis;
    if (deborde > 0) {
      var h = Math.max(parseFloat(getComputedStyle(z).minHeight) || 0, z.offsetHeight - deborde);
      if (h < z.offsetHeight) { z.style.height = h + "px"; z.setAttribute("data-hauteur-bridee", String(h)); ajuster(); }
    }
  }
  // minlength n'est plus contrôlé par le navigateur quand le script réécrit la valeur (unParagraphe) : contrôle remis à la main,
  // l'envoi reste bloqué par le navigateur tant que le texte est trop court (zone vide : « required » décide)
  function longueurMinimale(z) {
    var min = parseInt(z.getAttribute("minlength"), 10), n = z.value.length;
    z.setCustomValidity(min > 0 && n > 0 && n < min ? "Au moins " + min + " caractères (" + n + " actuellement)." : "");
  }
  // Entrée envoie le formulaire, comme l'ancien champ d'une ligne (« La touche Entrée valide le formulaire ») : premier bouton
  // d'envoi du formulaire, par requestSubmit (validation du navigateur gardée : champ obligatoire vide, code manquant = envoi bloqué)
  function envoyer(z) {
    var f = z.form;
    if (!f) return;
    var bouton = Array.prototype.filter.call(f.elements, function (c) { return c.type === "submit"; })[0];
    if (bouton && bouton.disabled) return;   // comme le navigateur : bouton d'envoi par défaut inactif, rien n'est envoyé
    if (f.requestSubmit) f.requestSubmit(bouton || undefined);
    else if (bouton) bouton.click();
  }
  function unParagraphe(z) {
    if (!/[\r\n]/.test(z.value)) return;
    // Même longueur (le navigateur rend chaque retour à la ligne en un caractère) : le curseur reste à sa place
    var debut = z.selectionStart, fin = z.selectionEnd;
    z.value = z.value.replace(/\r\n|[\r\n]/g, " ");
    try { z.setSelectionRange(debut, fin); } catch (x) { /* zone sans sélection */ }
  }
  function zoneTexte(e) { var z = e.target; return z && z.matches && z.matches("textarea[data-zone-texte]") ? z : null; }
  function zonesTexte() {
    // Ordre (revue du 2026-12-01) : texte et compteur de toutes les zones, puis une mise en page, puis la hauteur de chaque zone
    // (le défilement « permis » se mesure sur la page déjà ajustée)
    var liste = Array.prototype.slice.call(document.querySelectorAll("textarea[data-zone-texte]"));
    liste.forEach(function (z) { unParagraphe(z); longueurMinimale(z); compter(z); });
    ajuster();
    liste.forEach(suivreHauteur);
    document.addEventListener("keydown", function (e) {
      var z = e.key === "Enter" && !e.isComposing ? zoneTexte(e) : null;
      if (z) { e.preventDefault(); envoyer(z); }
    });
    document.addEventListener("input", function (e) {
      var z = zoneTexte(e);
      if (z) { unParagraphe(z); longueurMinimale(z); compter(z); suivreHauteur(z); }
    });
    // Fenêtre redimensionnée : la place sous chaque zone a changé, sa hauteur bridée ne vaut plus
    window.addEventListener("resize", function () {
      liste.forEach(function (z) { z.removeAttribute("data-hauteur-bridee"); });
    });
  }

  // 5. Déconnexion après inactivité
  var UNE_MINUTE = 60000;
  function inactivite() {
    var entete = document.querySelector("[data-session-restant]");
    var bandeau = document.getElementById("bandeau-inactivite");
    var texte = document.getElementById("bandeau-inactivite-texte");
    var formActivite = document.getElementById("form-activite");
    var formFin = document.getElementById("form-deconnexion");
    if (!entete || !bandeau || !texte || !formActivite || !formFin || !window.fetch || !window.FormData) return;
    var restant = parseInt(entete.getAttribute("data-session-restant"), 10);
    if (!(restant > 0)) return;
    var echeance = Date.now() + restant * 1000, dernierSignal = Date.now(), enCours = false, fini = false;

    function terminer() {
      if (fini) return;
      fini = true;
      var page = document.querySelector("main");
      if (page) page.hidden = true;            // les données ne restent pas affichées
      bandeau.hidden = true;
      if (formFin.elements.motif) formFin.elements.motif.value = "inactivite";
      formFin.submit();
    }
    // Signal d'activité : seulement après une action de l'utilisateur ; une fois par minute au plus, sauf « Rester connecté »
    function signaler(force) {
      if (enCours || fini || (!force && Date.now() - dernierSignal < UNE_MINUTE)) return;
      enCours = true;
      dernierSignal = Date.now();
      fetch(formActivite.action, { method: "POST", body: new FormData(formActivite), credentials: "same-origin", redirect: "manual",
                                   headers: { "Accept": "application/json" } })
        .then(function (r) {
          // Session refusée par le serveur (401, ou renvoi vers la connexion) : fin ; autre réponse en erreur (500, 502…) : passagère
          if (r.status === 401 || r.type === "opaqueredirect") return { fin: true };
          if (!r.ok) throw new Error("passager");
          return r.json();
        })
        .then(function (d) {
          if (d && d.restant > 0) { echeance = Date.now() + d.restant * 1000; bandeau.hidden = true; } else terminer();
        })
        .catch(function () {
          // Coupure réseau ou erreur passagère : la session n'est pas finie ; échéance gardée (la minuterie déconnecte à son terme),
          // nouveau signal permis dès la prochaine action
          dernierSignal = 0;
        })
        .then(function () { enCours = false; });
    }
    function activite() { signaler(!bandeau.hidden); }
    ["keydown", "mousedown", "wheel", "touchstart", "scroll"].forEach(function (t) {
      document.addEventListener(t, activite, { capture: true, passive: true });
    });
    var bouton = bandeau.querySelector("[data-rester-connecte]");
    if (bouton) bouton.addEventListener("click", function (e) { e.stopPropagation(); signaler(true); });
    setInterval(function () {
      var reste = Math.ceil((echeance - Date.now()) / 1000);
      if (reste <= 0) { terminer(); return; }
      if (reste <= 60) {
        texte.textContent = "Vous allez être déconnecté dans " + reste + " s";
        bandeau.hidden = false;
      }
    }, 1000);
  }

  function demarrer() {
    remettreSaisie();
    document.addEventListener("submit", garderSaisie, true);
    zonesTexte();   // fait aussi la première mise en page (ajuster)
    window.addEventListener("resize", ajuster);
    if (document.fonts && document.fonts.ready) document.fonts.ready.then(ajuster);
    document.addEventListener("click", copier);
    inactivite();
    // 3. Affichage clair / sombre / automatique : appliqué dès le choix dans la liste (le bouton « Appliquer » reste pour un navigateur sans script)
    document.addEventListener("change", function (e) {
      var choix = e.target.closest ? e.target.closest("select.choix-theme") : null;
      if (choix && choix.form) choix.form.submit();
    });
  }
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", demarrer); else demarrer();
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
  var BAS = 8;       // marge du bas de la fenêtre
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
// Fenêtre d'un formulaire long (2026-12-01, FenetreFormulaire) : Échap la ferme (lien « Fermer » : l'écran sans la fenêtre), sauf si une
// liste de propositions ou un calendrier ouverts ont déjà pris la touche ; le curseur va dans le premier champ à l'ouverture.
(function () {
  const fenetre = document.querySelector("[data-fenetre-formulaire]");
  if (!fenetre) return;
  const premier = fenetre.querySelector("select:not([disabled]), textarea, input:not([type=hidden]):not([disabled])");
  if (premier && !document.activeElement?.closest?.("[data-fenetre-formulaire]")) premier.focus();
  document.addEventListener("keydown", function (e) {
    if (e.key !== "Escape" || e.defaultPrevented) return;
    const fermer = fenetre.querySelector("[data-fermer-fenetre]");
    if (fermer) { e.preventDefault(); window.location.assign(fermer.href); }
  });
})();// Affiche de Tracodex Qarib (2026-12-01, écran « vitrine/affiche ») : le bouton [data-imprimer] ouvre l'impression du navigateur (CSP : aucun script en ligne).
(function () {
  document.addEventListener("click", function (e) {
    const bouton = e.target.closest ? e.target.closest("[data-imprimer]") : null;
    if (bouton) { e.preventDefault(); window.print(); }
  });
})();
// Liste qui recharge l'écran dès qu'elle change (2026-12-08, Catalogue du matériel : le type de l'article met à jour la liste des marques et
// modèles) : select[data-envoyer-au-changement] envoie son formulaire (GET) ; sans script, le bouton placé dans <noscript> le remplace.
(function () {
  document.addEventListener("change", function (e) {
    const liste = e.target.closest ? e.target.closest("select[data-envoyer-au-changement]") : null;
    if (liste && liste.form) liste.form.requestSubmit ? liste.form.requestSubmit() : liste.form.submit();
  });
})();
// Groupe de cases à cocher (2026-12-08, design du central : wilayas couvertes d'un fournisseur) : fieldset[data-cases-groupe] ; les boutons
// [data-cocher="tout"|"rien"] (cachés sans script) cochent ou décochent toutes les cases, [data-cases-compte] dit combien sont cochées.
(function () {
  function compter(groupe) {
    const compte = groupe.querySelector("[data-cases-compte]");
    if (!compte) return;
    const n = groupe.querySelectorAll("input[type=checkbox]:checked").length;
    compte.textContent = n + (n > 1 ? " choisies" : " choisie");
  }
  Array.prototype.forEach.call(document.querySelectorAll("[data-cases-groupe]"), function (groupe) {
    const outils = groupe.querySelector("[data-cases-outils]");
    if (outils) outils.hidden = false;
    compter(groupe);
  });
  document.addEventListener("click", function (e) {
    const bouton = e.target.closest ? e.target.closest("[data-cocher]") : null;
    const groupe = bouton ? bouton.closest("[data-cases-groupe]") : null;
    if (!groupe) return;
    const cocher = bouton.getAttribute("data-cocher") === "tout";
    Array.prototype.forEach.call(groupe.querySelectorAll("input[type=checkbox]"), function (c) { c.checked = cocher; });
    compter(groupe);
  });
  document.addEventListener("change", function (e) {
    const groupe = e.target.closest ? e.target.closest("[data-cases-groupe]") : null;
    if (groupe) compter(groupe);
  });
})();
// Fin de garantie pendant la saisie (2026-12-08, Parc installé) : [data-fin-garantie] montre date de pose (data-pose = id du champ date)
// + nombre de mois (data-mois = id du champ), même calcul que la base : fin du mois si le jour n'existe pas (31/01 + 1 mois = 28/02).
(function () {
  function deux(n) { return (n < 10 ? "0" : "") + n; }
  function calculer(zone) {
    const pose = document.getElementById(zone.getAttribute("data-pose"));
    const mois = document.getElementById(zone.getAttribute("data-mois"));
    if (!pose || !mois) return;
    const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(pose.value);
    const n = /^\d{1,3}$/.test(mois.value) ? parseInt(mois.value, 10) : 0;
    if (!m || n < 1 || n > 120) { zone.textContent = "Fin de garantie : aucune"; return; }
    const total = parseInt(m[2], 10) - 1 + n;
    const an = parseInt(m[1], 10) + Math.floor(total / 12), moisFin = total % 12 + 1;
    const dernier = new Date(Date.UTC(an, moisFin, 0)).getUTCDate();
    const jour = Math.min(parseInt(m[3], 10), dernier);
    zone.textContent = "Fin de garantie : " + deux(jour) + "/" + deux(moisFin) + "/" + an;
  }
  const zones = document.querySelectorAll("[data-fin-garantie]");
  if (!zones.length) return;
  Array.prototype.forEach.call(zones, calculer);
  document.addEventListener("input", function (e) {
    const id = e.target && e.target.id;
    if (!id) return;
    Array.prototype.forEach.call(zones, function (z) { if (z.getAttribute("data-pose") === id || z.getAttribute("data-mois") === id) calculer(z); });
  });
})();
// Demandes de confrères à traiter (H2-2, script central 122) : sur les écrans d'une officine légère, [data-alerte-demandes] lit le compteur
// toutes les 30 secondes (data-compteur, lu SANS prolonger la session : l'inactivité déconnecte toujours), montre le bandeau flottant,
// met le nombre dans le titre de l'onglet « (2) … » et joue un son court à chaque nouvelle demande. Le son n'est possible qu'après un
// premier clic ou une touche dans la page (règle des navigateurs). Session fermée (401) : la lecture s'arrête.
(function () {
  const zone = document.querySelector("[data-alerte-demandes]");
  if (!zone || !window.fetch) return;
  const lien = zone.querySelector("[data-alerte-texte]");
  const titre = document.title.replace(/^\(\d+\) /, "");
  let dernier = parseInt(zone.getAttribute("data-n"), 10) || 0;
  let audio = null;
  function preparerSon() {
    if (audio || !(window.AudioContext || window.webkitAudioContext)) return;
    try { audio = new (window.AudioContext || window.webkitAudioContext)(); } catch (e) { audio = null; }
  }
  document.addEventListener("pointerdown", preparerSon, { capture: true, passive: true });
  document.addEventListener("keydown", preparerSon, { capture: true, passive: true });
  function sonner() {
    if (!audio) return;
    if (audio.state === "suspended") audio.resume();
    [0, 0.22].forEach(function (decale) {
      const o = audio.createOscillator(), g = audio.createGain(), t = audio.currentTime + decale;
      o.type = "sine"; o.frequency.value = decale ? 1046 : 880;
      g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(0.2, t + 0.02); g.gain.exponentialRampToValueAtTime(0.0001, t + 0.18);
      o.connect(g); g.connect(audio.destination); o.start(t); o.stop(t + 0.2);
    });
  }
  function afficher(n) {
    zone.hidden = n <= 0;
    if (lien) lien.textContent = n <= 1 ? "1 demande de confrère à traiter" : n + " demandes de confrères à traiter";
    document.title = n > 0 ? "(" + n + ") " + titre : titre;
  }
  afficher(dernier);
  const minuteur = window.setInterval(function () {
    fetch(new URL(zone.getAttribute("data-compteur"), document.baseURI), { credentials: "same-origin", cache: "no-store" })
      .then(function (r) {
        if (r.status === 401) { window.clearInterval(minuteur); return null; }
        return r.ok ? r.json() : null;
      })
      .then(function (d) {
        if (!d || typeof d.n !== "number") return;
        if (d.n > dernier) sonner();
        dernier = d.n;
        afficher(d.n);
      })
      .catch(function () { /* réseau coupé : nouvel essai au tour suivant */ });
  }, 30000);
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
