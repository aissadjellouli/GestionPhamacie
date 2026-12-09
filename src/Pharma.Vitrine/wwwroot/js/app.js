// Tracodex Qarib : application patient (lot P1). Une seule page, routes par « # » (aucune requête de navigation), textes en fr, ar, en.
// Rien n'est calculé ici sur les horaires : le statut (ouverte, fermée, de garde) et son libellé viennent de l'API.
// Aucune position n'est envoyée ni gardée : la position du navigateur sert seulement à trouver la commune la plus proche, sur le téléphone.

import { h, norm, distanceKm, lienTel, lienItineraire, attributsItineraire } from './util.js';
import { LANGUES, charger, existe, langue, t, fmtHeure, fmtDateHeure, fmtJourHeure, fmtDate, fmtJour, jourIsoAlger } from './i18n.js';
import { get, ErreurApi } from './api.js';
import { PATIENT } from './config.js';   // interrupteur « Ordonnance et réservation » : coupé = vitrine du lot P0 inchangée

const principal = document.getElementById('principal');
// officine : pharmacie de l'affiche ou du ticket scanné (« Ma pharmacie ») ; plusTard : invitation à installer refusée ; ouverture : première
// ouverture de l'application installée faite sur cette pharmacie
const CLES = { langue: 'qarib.langue', theme: 'qarib.theme', commune: 'qarib.commune', officine: 'qarib.officine', plusTard: 'qarib.installer_plus_tard',
  ouverture: 'qarib.ouverture_officine' };
const ID_PUBLIC = /^[a-z2-7]{12}$/;
const STATUTS = ['ouverte', 'fermee', 'de_garde', 'fermee_exceptionnellement', 'inconnu'];
const QUAND = ['maintenant', 'aujourdhui', 'demain'];
const HEURES_GARDES_VALIDES = 6;       // même valeur que Vitrine:Fraicheur:GardesHeures par défaut (À VÉRIFIER : l'API ne la donne pas)
const DISTANCE_MAX_KM = 150;           // au-delà, la position n'est pas en Algérie : la commune la plus proche n'a pas de sens
const MINUTE = 60 * 1000;

let generation = 0;
let patientOuvert = false;   // fonction des ordonnances proposée : interrupteur levé ET service patient ouvert (pas de 503 « service_ferme »)
let nbAvis = 0;
let invitationInstall = null;
let premierAffichage = true;

// ---------------------------------------------------------------- préférences (stockage local : jamais de cookie)

const lire = (cle) => { try { return localStorage.getItem(cle); } catch { return null; } };
const ecrire = (cle, valeur) => { try { localStorage.setItem(cle, valeur); } catch { /* stockage refusé : l'application fonctionne sans */ } };
const effacerTout = () => { try { Object.values(CLES).forEach((c) => localStorage.removeItem(c)); } catch { /* idem */ } };

function appliquerTheme() {
  const choix = lire(CLES.theme) ?? 'systeme';
  const sombre = choix === 'sombre' || (choix !== 'clair' && window.matchMedia('(prefers-color-scheme: dark)').matches);
  document.documentElement.setAttribute('data-theme', sombre ? 'sombre' : 'clair');
}
window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', appliquerTheme);

// ---------------------------------------------------------------- référentiel (communes et wilayas)

let promesseReferentiel = null;

function referentiel() {
  promesseReferentiel ??= get('/referentiel').then(({ data }) => {
    const wilayas = new Map(data.wilayas.map((w) => [w.code, w]));
    const communes = data.communes.map((c) => ({ ...c, n: norm(c.nom + ' ' + (c.nomAr ?? '')) }));
    return { wilayas, communes, parId: new Map(communes.map((c) => [c.id, c])) };
  }).catch((e) => { promesseReferentiel = null; throw e; });
  return promesseReferentiel;
}

const nomCommune = (c) => (langue() === 'ar' && c.nomAr ? c.nomAr : c.nom);
const nomWilaya = (w) => (langue() === 'ar' && w.nomAr ? w.nomAr : w.nom);

// ---------------------------------------------------------------- éléments communs

function monter(titreDocument, ...noeuds) {
  document.title = titreDocument ? `${titreDocument} · ${t('nom')}` : t('nom');
  principal.replaceChildren(...noeuds.flat(Infinity).filter((n) => n !== null && n !== undefined && n !== false));
  principal.querySelector('h1')?.setAttribute('tabindex', '-1');
}

const chargement = () => h('p', { class: 'chargement', role: 'status' }, t('chargement'));

function messageErreur(e) {
  if (!(e instanceof ErreurApi)) return t('erreur.erreur');
  if (e.code === 'reseau') return navigator.onLine === false ? t('hors_ligne.rien') : t('erreur.reseau');
  if (e.code === 'trop_de_requetes') return t('erreur.trop_de_requetes', { s: e.attente ?? 60 });
  return existe('erreur.' + e.code) ? t('erreur.' + e.code) : t('erreur.erreur');
}

function blocErreur(e, rejouer) {
  const doux = e instanceof ErreurApi && e.code === 'service_ferme';
  return h('div', { class: 'panneau' },
    h('p', { class: doux ? 'bandeau' : 'bandeau-erreur', role: 'alert' }, messageErreur(e)),
    h('div', { class: 'actions' },
      rejouer ? h('button', { type: 'button', class: 'btn btn-principal', onclick: rejouer }, t('reessayer')) : null,
      h('a', { class: 'btn', href: '#/' }, t('accueil_lien'))));
}

function pastilleStatut(statut) {
  const code = STATUTS.includes(statut?.code) ? statut.code : 'inconnu';
  return h('span', { class: `statut statut-${code}` }, statut?.libelle ?? '');
}

const bandeauHorsLigne = (copieLe, repli) =>
  h('p', { class: 'bandeau-hors-ligne', role: 'status' }, t('hors_ligne.bandeau', { date: fmtDateHeure(copieLe ?? repli) }));

const texteDistance = (o) => (o.memeCommune ? t('dist.meme') : o.distanceKm !== null && o.distanceKm !== undefined ? t('dist.km', { n: o.distanceKm }) : '');

function boutonsContact({ nom, telephone, adresse, commune, wilaya }) {
  return h('div', { class: 'actions' },
    telephone ? h('a', { class: 'btn btn-principal', href: lienTel(telephone), 'aria-label': t('carte.appeler_nom', { nom }) }, t('carte.appeler')) : null,
    adresse ? h('a', { class: 'btn', ...attributsItineraire(lienItineraire(adresse, commune, wilaya)), 'aria-label': t('carte.itineraire_nom', { nom }) }, t('carte.itineraire')) : null);
}

// ---------------------------------------------------------------- choix du lieu (position du téléphone ou commune)

function autourDeMoi(cible, message, bouton) {
  if (!('geolocation' in navigator)) { message.textContent = t('geo.non_supporte'); document.getElementById('champ-commune')?.focus(); return; }
  message.textContent = t('geo.recherche');
  bouton.disabled = true;
  const fin = () => { bouton.disabled = false; };
  navigator.geolocation.getCurrentPosition(async (position) => {
    try {
      const { communes } = await referentiel();
      const { latitude, longitude } = position.coords;
      let meilleure = null;
      let ecart = Infinity;
      for (const c of communes) {
        const d = distanceKm(latitude, longitude, c.lat, c.lon);
        if (d < ecart) { ecart = d; meilleure = c; }
      }
      if (!meilleure || ecart > DISTANCE_MAX_KM) { message.textContent = t('geo.hors_zone'); document.getElementById('champ-commune')?.focus(); }
      else { message.textContent = ''; location.hash = `#/${cible}?autour=${meilleure.id}`; }
    } catch (e) {
      message.textContent = messageErreur(e);
    } finally { fin(); }
  }, (erreur) => {
    message.textContent = erreur.code === 1 ? t('geo.refuse') : t('geo.introuvable');
    fin();
    document.getElementById('champ-commune')?.focus();
  }, { enableHighAccuracy: false, timeout: 10000, maximumAge: 5 * MINUTE });
}

function selecteurCommune(zone, cible, r) {
  const wilayas = [...r.wilayas.values()].sort((a, b) => a.code.localeCompare(b.code, 'en', { numeric: true }));
  const liste = h('select', { id: 'champ-wilaya' },
    h('option', { value: '' }, t('accueil.toutes_wilayas')),
    wilayas.map((w) => h('option', { value: w.code }, `${w.code} · ${nomWilaya(w)}`)));
  const saisie = h('input', { type: 'search', id: 'champ-commune', autocomplete: 'off', autocapitalize: 'none', spellcheck: 'false', enterkeyhint: 'search', 'aria-describedby': 'aide-commune' });
  const resultats = h('ul', { class: 'liste-communes', id: 'resultats-communes', hidden: true });
  const annonce = h('p', { class: 'detail', role: 'status', 'aria-live': 'polite' });

  const maj = () => {
    const mot = norm(saisie.value);
    const wilaya = liste.value;
    if (mot.length < 2 && !wilaya) { resultats.hidden = true; resultats.replaceChildren(); annonce.textContent = ''; return; }
    const trouvees = r.communes
      .filter((c) => (!wilaya || c.wilaya === wilaya) && (mot.length < 2 || c.n.includes(mot)))
      .sort((a, b) => (b.n.startsWith(mot) - a.n.startsWith(mot)) || nomCommune(a).localeCompare(nomCommune(b), langue()))
      .slice(0, 60);
    resultats.replaceChildren(...trouvees.map((c) => h('li', null,
      h('a', { href: `#/${cible}?autour=${c.id}` }, h('span', { dir: 'auto' }, nomCommune(c)), h('small', null, nomWilaya(r.wilayas.get(c.wilaya) ?? { nom: c.wilaya }))))));
    resultats.hidden = trouvees.length === 0;
    annonce.textContent = trouvees.length === 0 ? t('accueil.aucune') : '';
  };
  saisie.addEventListener('input', maj);
  liste.addEventListener('change', maj);

  zone.replaceChildren(
    h('h2', null, t('accueil.choisir')),
    h('div', { class: 'champ' }, h('label', { for: 'champ-wilaya' }, t('accueil.wilaya')), liste),
    h('div', { class: 'champ' }, h('label', { for: 'champ-commune' }, t('accueil.commune')), saisie, h('p', { class: 'detail', id: 'aide-commune' }, t('accueil.commune_aide'))),
    annonce,
    resultats);
}

/** Deux panneaux : « autour de moi » (position du téléphone) et choix d'une commune. cible : « liste » ou « gardes ». */
function blocLieu(cible) {
  const message = h('p', { class: 'detail', role: 'status', 'aria-live': 'polite' });
  const bouton = h('button', { type: 'button', class: 'btn btn-principal', onclick: () => autourDeMoi(cible, message, bouton) }, t('accueil.autour'));
  const panneauPosition = h('section', { class: 'panneau' }, bouton, h('p', { class: 'detail' }, t('accueil.autour_aide')), message);
  const panneauCommune = h('section', { class: 'panneau' }, h('h2', null, t('accueil.choisir')), chargement());
  const jeton = generation;
  referentiel().then((r) => { if (jeton === generation) selecteurCommune(panneauCommune, cible, r); })
    .catch((e) => { if (jeton === generation) panneauCommune.replaceChildren(h('h2', null, t('accueil.choisir')), blocErreur(e, router)); });
  return [panneauPosition, panneauCommune];
}

// ---------------------------------------------------------------- vues

async function vueAccueil() {
  const derniere = lire(CLES.commune);
  const lienGardes = derniere && /^\d{1,9}$/.test(derniere) ? `#/gardes?autour=${derniere}&quand=maintenant` : '#/gardes';
  const maPharmacie = lire(CLES.officine);
  const noeuds = [
    h('h1', null, t('accueil.titre')),
    h('p', { class: 'sous-titre' }, t('accroche')),
    // Pharmacie de l'affiche ou du ticket scanné (QR) : accès direct à sa fiche
    maPharmacie && ID_PUBLIC.test(maPharmacie) ? h('a', { class: 'carte-garde carte-ma-pharmacie', href: `#/officine/${maPharmacie}`, 'data-champ': 'ma_pharmacie' },
      h('div', null, h('strong', null, t('accueil.ma_pharmacie')), h('span', null, t('accueil.ma_pharmacie_aide'))),
      h('span', { class: 'fleche', 'aria-hidden': 'true' }, '›')) : null,
    h('a', { class: 'carte-garde', href: lienGardes },
      h('div', null, h('strong', null, t('accueil.garde_titre')), h('span', null, t('accueil.garde_aide'))),
      h('span', { class: 'fleche', 'aria-hidden': 'true' }, '›')),
    ...blocLieu('liste'),
  ];
  const jeton = generation;
  monter('', noeuds);
  if (derniere && /^\d{1,9}$/.test(derniere)) {
    try {
      const r = await referentiel();
      const c = r.parId.get(Number(derniere));
      if (c && jeton === generation) {
        principal.querySelector('.carte-garde:not(.carte-ma-pharmacie)')?.after(h('a', { class: 'btn', href: `#/liste?autour=${c.id}` }, t('accueil.derniere', { lieu: nomCommune(c) })));
      }
    } catch { /* la liste de communes affiche déjà l'erreur */ }
  }
}

function carteOfficine(o) {
  return h('li', null, h('article', { class: 'officine' },
    h('h2', null, h('a', { href: `#/officine/${o.id}`, dir: 'auto' }, o.nom)),
    pastilleStatut(o.statut),
    h('p', { dir: 'auto' }, o.adresse),
    h('p', { class: 'lieu' }, h('span', { dir: 'auto' }, `${o.commune.nom} · ${o.wilaya.nom}`), ' ', h('span', { class: 'distance' }, texteDistance(o) && `· ${texteDistance(o)}`)),
    o.telephone ? h('p', null, h('span', { class: 'tel' }, o.telephone)) : null,
    h('div', { class: 'actions' },
      o.telephone ? h('a', { class: 'btn btn-principal', href: lienTel(o.telephone), 'aria-label': t('carte.appeler_nom', { nom: o.nom }) }, t('carte.appeler')) : null,
      h('a', { class: 'btn', ...attributsItineraire(lienItineraire(o.adresse, o.commune.nom, o.wilaya.nom)), 'aria-label': t('carte.itineraire_nom', { nom: o.nom }) }, t('carte.itineraire')),
      h('a', { class: 'btn', href: `#/officine/${o.id}`, 'aria-label': `${t('carte.details')} : ${o.nom}` }, t('carte.details')))));
}

async function vueListe(params) {
  const id = params.get('autour') ?? '';
  const page = Math.min(5, Math.max(1, Number.parseInt(params.get('p') ?? '1', 10) || 1));
  const ouvertes = params.get('o') === '1';
  const jeton = generation;
  if (!/^\d{1,9}$/.test(id)) { monter('', h('h1', null, t('accueil.titre')), blocErreur(new ErreurApi('parametres', 400))); return; }
  monter('', h('h1', null, t('accueil.titre')), chargement());
  let lieu;
  let reponse;
  try {
    const r = await referentiel();
    lieu = r.parId.get(Number(id));
    if (!lieu) throw new ErreurApi('parametres', 400);
    reponse = await get('/officines', { autour: id, ouvertes: ouvertes ? 'true' : undefined, page, taille: 20, langue: langue() });
  } catch (e) {
    if (jeton === generation) monter('', h('h1', null, t('accueil.titre')), blocErreur(e, router));
    return;
  }
  if (jeton !== generation) return;
  ecrire(CLES.commune, id);
  const d = reponse.data;
  const nbPages = Math.max(1, Math.ceil(d.total / d.taille));
  if (d.elements.length === 0 && page > 1) { location.hash = `#/liste?autour=${id}${ouvertes ? '&o=1' : ''}`; return; }
  const lien = (p, o) => `#/liste?autour=${id}${o ? '&o=1' : ''}${p > 1 ? `&p=${p}` : ''}`;
  const titre = t('liste.titre', { lieu: nomCommune(lieu) });
  monter(titre,
    h('h1', { dir: 'auto' }, titre),
    reponse.horsLigne ? bandeauHorsLigne(reponse.copieLe, d.majLe) : null,
    h('div', { class: 'barre' },
      h('label', { class: 'case' },
        h('input', { type: 'checkbox', checked: ouvertes, onchange: (ev) => { location.hash = lien(1, ev.target.checked); } }), t('liste.ouvertes')),
      h('a', { class: 'btn', href: '#/' }, t('liste.changer'))),
    h('div', { class: 'barre' },
      h('p', { class: 'detail' }, t('liste.total', { n: d.total })),
      h('p', { class: 'detail' }, t('maj_a', { heure: fmtHeure(d.majLe) }))),
    d.elements.length === 0
      ? h('p', { class: 'bandeau', role: 'status' }, ouvertes ? t('liste.vide_ouvertes') : t('liste.vide'))
      : h('ul', { class: 'cartes' }, d.elements.map(carteOfficine)),
    d.total >= 100 ? h('p', { class: 'detail' }, t('liste.limite', { n: 100 })) : null,
    nbPages > 1 ? h('nav', { class: 'pagination', 'aria-label': t('liste.pagination') },
      page > 1 ? h('a', { class: 'btn', href: lien(page - 1, ouvertes), rel: 'prev' }, t('liste.precedent')) : h('span', { class: 'btn', 'aria-disabled': 'true' }, t('liste.precedent')),
      h('span', { class: 'page' }, t('liste.page', { p: page, n: nbPages })),
      page < nbPages ? h('a', { class: 'btn', href: lien(page + 1, ouvertes), rel: 'next' }, t('liste.suivant')) : h('span', { class: 'btn', 'aria-disabled': 'true' }, t('liste.suivant'))) : null);
}

function tableauHoraires(semaine) {
  const aujourdhui = jourIsoAlger();
  return h('table', { class: 'horaires' },
    h('tbody', null, semaine.map((j) => h('tr', { class: j.jour === aujourdhui ? 'aujourdhui' : null, 'aria-current': j.jour === aujourdhui ? 'date' : null },
      h('th', { scope: 'row' }, j.libelle, j.jour === aujourdhui ? h('span', { class: 'detail' }, ` (${t('fiche.aujourdhui')})`) : null),
      j.plages.length === 0
        ? h('td', { class: 'ferme' }, t('fiche.ferme'))
        : h('td', null, j.plages.map((p, i) => [i > 0 ? ' · ' : '', h('bdi', { class: 'ltr' }, `${p.debut}–${p.fin}`)]))))));
}

function texteException(e) {
  const quand = e.du === e.au ? t('fiche.exception_le', { du: fmtJour(e.du) }) : t('fiche.exception_du_au', { du: fmtJour(e.du), au: fmtJour(e.au) });
  const quoi = e.nature === 'fermee' || e.plages.length === 0 ? t('fiche.exception_fermee') : e.plages.map((p) => `${p.debut}–${p.fin}`).join(' · ');
  return [quand, ' : ', h('bdi', null, quoi)];
}

// ---------------------------------------------------------------- invitation à installer (QR de l'affiche et du ticket, décision du 2026-12-09)

const estInstallee = () => window.matchMedia('(display-mode: standalone)').matches || navigator.standalone === true;
// iPhone et iPad (iPadOS se présente comme un Mac tactile) : pas d'invitation du navigateur, seulement « Partager › Sur l'écran d'accueil »
const estApple = () => /iphone|ipad|ipod/i.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
let surInvitation = null;   // redessine le bandeau quand l'invitation du navigateur arrive après l'affichage

/** Bandeau « Installez Tracodex Qarib » en haut de la fiche ouverte par un QR ; rien si l'application est installée ou si le patient a dit « Plus tard ». */
function bandeauInstallation() {
  if (estInstallee() || lire(CLES.plusTard)) return null;
  const zone = h('section', { class: 'panneau bandeau-installer', 'aria-labelledby': 'titre-installer', 'data-champ': 'installer' });
  const remplir = () => {
    let action;
    if (invitationInstall) {
      action = h('button', { type: 'button', class: 'btn btn-principal', onclick: async () => {
        const invitation = invitationInstall;
        invitationInstall = null;   // une invitation ne sert qu'une fois
        await invitation.prompt();
        const choix = await invitation.userChoice.catch(() => null);
        if (choix?.outcome === 'accepted') zone.remove(); else remplir();
      } }, t('installer.bouton'));
    } else action = h('p', null, t(estApple() ? 'installer.apple' : 'installer.navigateur'));
    zone.replaceChildren(
      h('h2', { id: 'titre-installer' }, t('installer.titre')),
      h('p', null, t('installer.texte')),
      h('div', { class: 'actions-installer' }, action,
        h('button', { type: 'button', class: 'btn', onclick: () => { ecrire(CLES.plusTard, '1'); surInvitation = null; zone.remove(); } }, t('installer.plus_tard'))));
  };
  remplir();
  surInvitation = () => { if (zone.isConnected) remplir(); };
  return zone;
}

async function vueFiche(id, params = new URLSearchParams()) {
  const jeton = generation;
  // Arrivée par le QR de l'affiche ou du ticket : cette pharmacie devient « Ma pharmacie » et l'invitation à installer s'affiche
  const parQr = params.get('via') === 'qr';
  if (parQr) ecrire(CLES.officine, id);
  monter('', h('h1', null, t('fiche.titre')), chargement());
  let reponse;
  try { reponse = await get('/officines/' + encodeURIComponent(id), { langue: langue() }); }
  catch (e) { if (jeton === generation) monter('', h('h1', null, t('fiche.titre')), blocErreur(e, router)); return; }
  if (jeton !== generation) return;
  const f = reponse.data;
  const adresseCommune = f.daira && f.daira.nom !== f.commune.nom ? `${f.commune.nom} · ${f.daira.nom} · ${f.wilaya.nom}` : `${f.commune.nom} · ${f.wilaya.nom}`;
  const message = h('p', { class: 'detail', role: 'status', 'aria-live': 'polite' });
  const url = `${location.origin}/#/officine/${f.id}`;
  const partager = (navigator.share || navigator.clipboard) ? h('button', { type: 'button', class: 'btn', onclick: async () => {
    try {
      if (navigator.share) await navigator.share({ title: f.nom, url });
      else { await navigator.clipboard.writeText(url); message.textContent = t('fiche.lien_copie'); }
    } catch { /* partage annulé */ }
  } }, t('fiche.partager')) : null;
  monter(f.nom,
    h('h1', { dir: 'auto' }, f.nom),
    parQr ? bandeauInstallation() : null,
    reponse.horsLigne ? bandeauHorsLigne(reponse.copieLe, f.majLe) : null,
    pastilleStatut(f.statut),
    h('div', { class: 'panneau' },
      h('div', null, h('h3', null, t('fiche.adresse')), h('p', { dir: 'auto' }, f.adresse), h('p', { class: 'lieu detail', dir: 'auto' }, adresseCommune)),
      h('div', null, h('h3', null, t('fiche.telephone')),
        h('p', null, h('a', { class: 'tel', href: lienTel(f.telephone) }, f.telephone)),
        f.telephone2 ? h('p', null, h('a', { class: 'tel', href: lienTel(f.telephone2) }, f.telephone2)) : null),
      boutonsContact({ nom: f.nom, telephone: f.telephone, adresse: f.adresse, commune: f.commune.nom, wilaya: f.wilaya.nom }),
      partager, message,
      h('p', { class: 'detail' }, t('fiche.position'))),
    h('div', { class: 'infos' },
      h('section', { class: 'panneau' }, h('h2', null, t('fiche.horaires')), tableauHoraires(f.semaine),
        h('p', { class: 'detail' }, t(f.feries === 'ferme' ? 'fiche.feries.ferme' : 'fiche.feries.normal'))),
      f.exceptions.length > 0 || f.gardes.length > 0 ? h('div', { class: 'panneau' },
        f.exceptions.length > 0 ? [h('h2', null, t('fiche.fermetures')), h('ul', { class: 'liste-simple' }, f.exceptions.map((e) => h('li', null, texteException(e))))] : null,
        f.gardes.length > 0 ? [h('h2', null, t('fiche.gardes')), h('ul', { class: 'liste-simple' }, f.gardes.map((g) => h('li', null,
          h('strong', null, existe('garde.type.' + g.type) ? t('garde.type.' + g.type) : g.type), h('br'),
          t('garde.du_au', { debut: fmtJourHeure(g.debut), fin: fmtJourHeure(g.fin) }))))] : null) : null),
    h('p', { class: 'detail' }, t('fiche.maj', { date: fmtDate(f.majLe) })),
    h('a', { class: 'btn', href: '#/' }, t('retour')));
}

function carteGarde(g) {
  const nom = h('span', { dir: 'auto' }, g.nom);
  return h('li', null, h('article', { class: 'officine' },
    h('h2', null, g.officineId ? h('a', { href: `#/officine/${g.officineId}`, dir: 'auto' }, g.nom) : nom),
    g.enCours ? h('span', { class: 'statut statut-de_garde' }, t('garde.en_cours')) : null,
    h('p', { class: 'garde-periode' }, h('strong', null, existe('garde.type.' + g.type) ? t('garde.type.' + g.type) : g.type), h('br'),
      t('garde.du_au', { debut: fmtJourHeure(g.debut), fin: fmtJourHeure(g.fin) })),
    h('p', { dir: 'auto' }, g.adresse ?? t('gardes.sans_adresse')),
    h('p', { class: 'lieu' }, h('span', { dir: 'auto' }, `${g.commune.nom} · ${g.wilaya.nom}`), ' ', h('span', { class: 'distance' }, texteDistance(g) && `· ${texteDistance(g)}`)),
    g.telephone ? h('p', null, h('span', { class: 'tel' }, g.telephone)) : null,
    boutonsContact({ nom: g.nom, telephone: g.telephone, adresse: g.adresse, commune: g.commune.nom, wilaya: g.wilaya.nom })));
}

async function vueGardes(params) {
  const jeton = generation;
  const candidat = params.get('autour') ?? lire(CLES.commune) ?? '';
  const id = /^\d{1,9}$/.test(candidat) ? candidat : '';
  const quand = QUAND.includes(params.get('quand')) ? params.get('quand') : 'maintenant';
  if (!id) {
    monter(t('gardes.titre'), h('h1', null, t('gardes.titre')), h('p', { class: 'bandeau' }, t('gardes.choisir')), ...blocLieu('gardes'));
    return;
  }
  monter(t('gardes.titre'), h('h1', null, t('gardes.titre')), chargement());
  let lieu;
  let reponse;
  try {
    const r = await referentiel();
    lieu = r.parId.get(Number(id));
    if (!lieu) throw new ErreurApi('parametres', 400);
    reponse = await get('/gardes', { autour: id, quand, langue: langue() });
  } catch (e) {
    if (jeton === generation) monter(t('gardes.titre'), h('h1', null, t('gardes.titre')), blocErreur(e, router));
    return;
  }
  if (jeton !== generation) return;
  ecrire(CLES.commune, id);
  const d = reponse.data;
  const trop = d.majLe && Date.now() - new Date(d.majLe).getTime() > HEURES_GARDES_VALIDES * 60 * MINUTE;
  let corps;
  if (!d.aJour) corps = h('p', { class: 'bandeau-attention', role: 'status' }, t('gardes.pas_a_jour', { date: d.majLe ? fmtDateHeure(d.majLe) : '—' }));
  else if (reponse.horsLigne && trop) corps = h('p', { class: 'bandeau-attention', role: 'status' }, t('hors_ligne.gardes'));
  else if (d.gardes.length === 0) corps = h('p', { class: 'bandeau', role: 'status' }, t('gardes.vide'));
  else corps = [h('p', { class: 'detail' }, t('gardes.prudence')), h('ul', { class: 'cartes' }, d.gardes.map(carteGarde))];
  monter(t('gardes.titre'),
    h('h1', null, t('gardes.titre')),
    reponse.horsLigne ? bandeauHorsLigne(reponse.copieLe, d.majLe) : null,
    h('p', { class: 'sous-titre', dir: 'auto' }, t('gardes.lieu', { lieu: nomCommune(lieu) })),
    h('nav', { class: 'puces', 'aria-label': t('gardes.periode') },
      QUAND.map((q) => h('a', { class: 'puce', href: `#/gardes?autour=${id}&quand=${q}`, 'aria-current': q === quand ? 'true' : null }, t('gardes.' + q)))),
    corps,
    d.majLe ? h('p', { class: 'detail' }, t('maj_a', { heure: fmtHeure(d.majLe) })) : null,
    h('details', null, h('summary', null, t('gardes.changer')), ...blocLieu('gardes')));
}

function groupeRadio(nom, legende, valeurs, courant, surChoix) {
  return h('fieldset', null, h('legend', null, legende),
    valeurs.map(([valeur, libelle]) => h('label', { class: 'case' },
      h('input', { type: 'radio', name: nom, value: valeur, checked: valeur === courant, onchange: () => surChoix(valeur) }), libelle)));
}

function vueReglages() {
  const message = h('p', { class: 'detail', role: 'status', 'aria-live': 'polite' });
  const installer = invitationInstall ? h('div', { class: 'panneau' },
    h('p', { class: 'detail' }, t('reglages.installer_aide')),
    h('button', { type: 'button', class: 'btn btn-principal', onclick: async () => {
      const invitation = invitationInstall;
      invitationInstall = null;
      await invitation.prompt();
      router();
    } }, t('reglages.installer'))) : null;
  monter(t('reglages.titre'),
    h('h1', null, t('reglages.titre')),
    groupeRadio('langue', t('reglages.langue'), [['fr', 'Français'], ['ar', 'العربية'], ['en', 'English']], langue(), async (l) => {
      ecrire(CLES.langue, l);
      await charger(l);
      habillerPage();
      router();
    }),
    groupeRadio('theme', t('reglages.theme'), [['systeme', t('theme.systeme')], ['clair', t('theme.clair')], ['sombre', t('theme.sombre')]], lire(CLES.theme) ?? 'systeme', (v) => {
      ecrire(CLES.theme, v);
      appliquerTheme();
    }),
    installer,
    h('div', { class: 'panneau' },
      h('p', { class: 'detail' }, t('reglages.effacer_aide')),
      h('button', { type: 'button', class: 'btn', onclick: async () => {
        effacerTout();
        if ('caches' in window) await caches.delete('qarib-donnees');
        appliquerTheme();
        message.textContent = t('reglages.efface');
      } }, t('reglages.effacer')),
      message));
}

function vueApropos() {
  monter(t('apropos.titre'),
    h('h1', null, t('apropos.titre')),
    h('div', { class: 'panneau texte' },
      h('p', null, t(patientOuvert ? 'pat.apropos.texte' : 'apropos.texte')),
      h('p', null, t('apropos.absente')),
      h('p', { class: 'bandeau-attention' }, t('apropos.prudence'))),
    h('div', { class: 'actions' },
      h('a', { class: 'btn', href: '#/mentions' }, t('pied.mentions')),
      h('a', { class: 'btn', href: '#/confidentialite' }, t('pied.confidentialite'))));
}

/** Valeur reçue, ou « À COMPLÉTER » (mise en évidence) quand l'éditeur ne l'a pas renseignée. */
const valeurOuAcompleter = (v) => (typeof v === 'string' && v.trim() !== '' ? h('span', { dir: 'auto' }, v) : h('span', { class: 'a-completer' }, t('acompleter')));

/** Ligne « Libellé : valeur » (valeur reçue ou À COMPLÉTER). */
const ligneMention = (cleLibelle, v) => h('p', null, h('strong', null, t(cleLibelle) + ' : '), valeurOuAcompleter(v));

/** Texte traduit dont les {marques} sont remplacées par des nœuds (jamais du HTML). */
function phrase(cle, noeuds) {
  const morceaux = t(cle).split(/(\{[a-z]+\})/);
  return h('p', null, morceaux.map((m) => { const nom = /^\{([a-z]+)\}$/.exec(m)?.[1]; return nom && nom in noeuds ? noeuds[nom] : m; }));
}

const SECTIONS_MENTIONS = [
  { cle: 'editeur', corps: (m) => [
    ligneMention('mentions.l.raison', m.editeur.raisonSociale), ligneMention('mentions.l.forme', m.editeur.formeJuridique),
    ligneMention('mentions.l.adresse', m.editeur.adresse), ligneMention('mentions.l.rc', m.editeur.rc), ligneMention('mentions.l.nif', m.editeur.nif),
    ligneMention('mentions.l.directeur', m.editeur.directeur), ligneMention('mentions.l.tel', m.editeur.telephone), ligneMention('mentions.l.courriel', m.editeur.courriel)] },
  { cle: 'hebergeur', corps: (m) => [
    ligneMention('mentions.l.nom', m.hebergeur.nom), ligneMention('mentions.l.adresse', m.hebergeur.adresse), ligneMention('mentions.l.tel', m.hebergeur.telephone)] },
  'contenu', 'position', 'polices',
];

const SECTIONS_CONFIDENTIALITE = [
  'aucun', 'position', 'stockage',
  { cle: 'serveur', corps: (m) => [phrase('confidentialite.serveur', {
    duree: Number.isInteger(m.journalProxyJours) ? h('span', null, t('duree.jours', { n: m.journalProxyJours })) : valeurOuAcompleter(null) })] },
  { cle: 'droits', corps: (m) => {
    const postal = m.droits.adresse; const mel = m.droits.courriel;
    const present = (v) => typeof v === 'string' && v.trim() !== '';
    if (!present(postal) && !present(mel)) return [h('p', null, valeurOuAcompleter(null))];
    return [present(postal) ? ligneMention('mentions.l.postal', postal) : null, present(mel) ? ligneMention('mentions.l.mel', mel) : null];
  } },
];

/** Avec l'étape « Ordonnance et réservation » active, la page dit la vérité sur le compte, le cookie de session et la photo chiffrée (textes à faire relire par le juriste). */
const sectionsConfidentialite = () => (patientOuvert
  ? ['aucun_pat', 'position', 'stockage', SECTIONS_CONFIDENTIALITE[3], 'pat_compte', 'pat_photo', SECTIONS_CONFIDENTIALITE[4]]
  : SECTIONS_CONFIDENTIALITE);

/** Page de texte : les sections « fixes » sont des clés de texte ; les autres reçoivent les mentions légales lues auprès du service (GET /api/v1/mentions). */
async function vueTexte(cle, sections) {
  const jeton = generation;
  const dynamique = sections.some((x) => typeof x !== 'string');
  let mentions = null;
  let echec = null;
  if (dynamique) {
    monter(t(cle + '.titre'), h('h1', null, t(cle + '.titre')), chargement());
    try { mentions = (await get('/mentions', { langue: langue() })).data; } catch (e) { echec = e; }
    if (jeton !== generation) return;
  }
  const corps = (x) => {
    if (typeof x === 'string') return h('p', null, t(`${cle}.${x}`));
    if (mentions) return x.corps(mentions);
    return h('div', null,
      h('p', { class: 'bandeau-erreur', role: 'alert' }, t('mentions.indisponible') + ' ' + messageErreur(echec)),
      h('button', { type: 'button', class: 'btn btn-principal', onclick: router }, t('reessayer')));
  };
  monter(t(cle + '.titre'),
    h('h1', null, t(cle + '.titre')),
    h('p', { class: 'provisoire' }, t('provisoire')),
    h('div', { class: 'panneau texte' }, sections.map((x) => [h('h2', null, t(`${cle}.${typeof x === 'string' ? x : x.cle}_t`)), corps(x)])));
}

/** Routes de l'envoi d'ordonnance quand le service patient est fermé ou injoignable : message explicite, jamais « page inexistante ». */
const ROUTES_PATIENT = ['/compte', '/ordonnance', '/suivi', '/simulation'];
function estRoutePatientConnue(chemin) { return ROUTES_PATIENT.includes(chemin) || chemin.startsWith('/suivi/'); }
function vuePatientIndisponible() {
  monter(t('patient.indisponible_t'),
    h('h1', null, t('patient.indisponible_t')),
    h('p', { class: 'bandeau-erreur', role: 'alert' }, t('patient.indisponible')),
    h('div', { class: 'actions' },
      h('button', { type: 'button', class: 'btn btn-principal', onclick: async () => { patientOuvert = await serviceOuvert(); router(); } }, t('reessayer')),
      h('a', { class: 'btn', href: '#/' }, t('patient.indisponible_accueil'))));
}

function vueIntrouvable() {
  monter('', h('h1', null, t('accueil.titre')), blocErreur(new ErreurApi('introuvable', 404)));
}

// ---------------------------------------------------------------- étape « Ordonnance et réservation » (chargée seulement si PATIENT.actif)

/** Routes du compte, de l'envoi et du suivi (js/patient.js, chargé à la demande). Retourne faux si la route n'est pas la leur. */
async function vuePatient(chemin) {
  const m = await import('./patient.js');
  if (!m.estRoutePatient(chemin)) return false;
  return m.vue(chemin, { monter, chargement, blocErreur, messageErreur, router, referentiel, nomCommune, nomWilaya, jeton: () => generation });
}

/** Le service patient répond-il ? 503 (« service_ferme », interrupteur coupé) ou service injoignable : l'onglet « Mon compte » n'est pas proposé. */
async function serviceOuvert() {
  if (!PATIENT.actif) return false;
  if (PATIENT.simule) return true;
  try { return (await fetch('/api/patient/v1/avertissement', { headers: { Accept: 'application/json' }, credentials: 'same-origin' })).status !== 503; } catch { return false; }
}

/** Pastille des avis non lus sur l'onglet « Mon compte » (messages du compte et changements d'état des dossiers, js/patient.js). */
function poserPastille() {
  const lien = document.getElementById('onglet-compte');
  if (!lien) return;
  lien.replaceChildren(t('nav.compte'));
  lien.removeAttribute('aria-label');
  if (nbAvis > 0) {
    lien.append(h('span', { class: 'pastille', 'aria-hidden': 'true' }, nbAvis > 9 ? '9+' : String(nbAvis)));
    lien.setAttribute('aria-label', t('nav.compte_avis', { n: nbAvis }));
  }
}

async function majPastille() {
  if (!patientOuvert) return;
  try { nbAvis = await (await import('./patient.js')).compterAvis(); } catch { nbAvis = 0; }
  poserPastille();
}

function ajouterOngletPatient() {
  const lien = h('a', { href: '#/compte', 'data-onglet': 'compte', id: 'onglet-compte' }, t('nav.compte'));
  document.getElementById('onglet-reglages').before(lien);
}

// ---------------------------------------------------------------- routes

function marquerOnglet(chemin) {
  const actif = chemin === '/' || chemin === '/liste' || chemin.startsWith('/officine/') ? 'accueil'
    : patientOuvert && (['/compte', '/ordonnance', '/suivi', '/simulation'].includes(chemin) || chemin.startsWith('/suivi/')) ? 'compte'
    : chemin === '/gardes' ? 'gardes' : chemin === '/reglages' ? 'reglages' : ['/apropos', '/mentions', '/confidentialite'].includes(chemin) ? 'apropos' : '';
  document.querySelectorAll('#onglets a').forEach((a) => {
    if (a.dataset.onglet === actif) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current');
  });
}

async function router() {
  generation += 1;
  const [chemin, requete] = (location.hash.slice(1) || '/').split('?');
  const params = new URLSearchParams(requete ?? '');
  marquerOnglet(chemin);
  window.scrollTo(0, 0);
  if (chemin === '/') await vueAccueil();
  else if (chemin === '/liste') await vueListe(params);
  else if (/^\/officine\/[a-z2-7]{12}$/.test(chemin)) await vueFiche(chemin.slice('/officine/'.length), params);
  else if (chemin === '/gardes') await vueGardes(params);
  else if (chemin === '/reglages') vueReglages();
  else if (chemin === '/apropos') vueApropos();
  else if (chemin === '/mentions') vueTexte('mentions', SECTIONS_MENTIONS);
  else if (chemin === '/confidentialite') vueTexte('confidentialite', sectionsConfidentialite());
  else if (!patientOuvert && estRoutePatientConnue(chemin)) vuePatientIndisponible();
  else if (!(patientOuvert && await vuePatient(chemin))) vueIntrouvable();
  if (!premierAffichage) principal.querySelector('h1')?.focus({ preventScroll: true });   // lecteur d'écran : on annonce la nouvelle vue ; pas au premier affichage
  premierAffichage = false;
}

/** Textes fixes de la page (en-tête, onglets, pied) dans la langue courante. */
function habillerPage() {
  const fixe = { 'marque-nom': 'nom', saut: 'aller_contenu', 'onglet-accueil': 'nav.pharmacies', 'onglet-gardes': 'nav.gardes', 'onglet-reglages': 'nav.reglages',
    'onglet-apropos': 'nav.apropos', 'pied-mentions': 'pied.mentions', 'pied-confidentialite': 'pied.confidentialite' };
  for (const [id, cle] of Object.entries(fixe)) document.getElementById(id).textContent = t(cle);
  poserPastille();
  document.getElementById('onglets').setAttribute('aria-label', t('nav.principale'));
}

window.addEventListener('beforeinstallprompt', (evenement) => { evenement.preventDefault(); invitationInstall = evenement; surInvitation?.(); });
window.addEventListener('appinstalled', () => { invitationInstall = null; document.querySelector('.bandeau-installer')?.remove(); });
window.addEventListener('hashchange', async () => { await router(); majPastille(); });
window.addEventListener('online', () => { if (document.querySelector('.bandeau-hors-ligne, .bandeau-erreur')) router(); });

async function demarrer() {
  appliquerTheme();
  const choisie = lire(CLES.langue);
  const l = LANGUES.includes(choisie) ? choisie : document.documentElement.lang;
  await charger(LANGUES.includes(l) ? l : 'fr');
  patientOuvert = await serviceOuvert();
  if (patientOuvert) ajouterOngletPatient();
  habillerPage();
  // Première ouverture de l'application installée : elle s'ouvre sur la pharmacie de l'affiche (une seule fois ; ensuite « Ma pharmacie » à l'accueil).
  // Sur iPhone, l'application installée a son propre stockage : la pharmacie n'y est pas connue, l'accueil s'ouvre.
  const maPharmacie = lire(CLES.officine);
  if (estInstallee() && !lire(CLES.ouverture) && maPharmacie && ID_PUBLIC.test(maPharmacie) && (location.hash === '' || location.hash === '#/')) {
    ecrire(CLES.ouverture, '1');
    history.replaceState(null, '', `#/officine/${maPharmacie}`);
  }
  await router();
  majPastille();
  if (patientOuvert) {
    window.addEventListener('qarib-avis', majPastille);
    setInterval(() => { if (!document.hidden) majPastille(); }, 60000);
  }
  if ('serviceWorker' in navigator) navigator.serviceWorker.register('/sw.js').catch(() => { /* sans service worker : pas de lecture hors ligne */ });
}

demarrer();
