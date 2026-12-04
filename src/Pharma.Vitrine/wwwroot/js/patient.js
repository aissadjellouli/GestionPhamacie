// Tracodex Qarib : compte, activation, envoi d'une ordonnance (lot W1 du plan P1-P2) et suivi du dossier.
// Chargé SEULEMENT quand PATIENT.actif est vrai (config.js) : la vitrine du lot P0 ne change pas tant que l'interrupteur est coupé.
// Aucun HTML interprété (tout passe par h()), aucune photo gardée sur le téléphone, aucun appel hors /api/patient/v1.

import { h } from './util.js';
import { t, existe, langue, fmtDate, fmtDateHeure, fmtJourHeure } from './i18n.js';
import { ErreurApi } from './api.js';
import { PATIENT, VERSIONS } from './config.js';
import { patient, simulation } from './api-patient.js';
import { qrCanvas } from './qr.js';
import { chiffrerEnveloppe } from './chiffrement.js';
import { reencoder, effacerPage, PAGES_MAX, OCTETS_MAX } from './photo.js';

const CHOIX_MAX = 3;
const SONDAGE_ACTIVATION_MS = 5000;
const SONDAGE_SUIVI_MS = 20000;
const MOTIFS = ['illisible', 'expiree', 'incomplete', 'psychotrope', 'falsification'];
const FORMATS_PRIX = { fr: 'fr-FR', ar: 'ar-DZ-u-nu-latn', en: 'en-GB' };

/** Envoi en cours de préparation : en mémoire seulement (jamais dans le stockage du téléphone). */
let envoi = nouvelEnvoi();
function nouvelEnvoi() { return { etape: 1, compris: false, pages: [], choix: [], consent: false, occupe: false }; }
function viderEnvoi() { for (const p of envoi.pages) effacerPage(p); envoi = nouvelEnvoi(); }

// ---------------------------------------------------------------- outils

const nomLocal = (o) => (langue() === 'ar' && o.nomAr ? o.nomAr : o.nom);

/** « 16 · Alger » : le code de wilaya n'est jamais seul (règle du titulaire). */
const texteWilaya = (w) => `${w.code} · ${nomLocal(w)}`;
const noeudWilaya = (w) => h('span', null, h('bdi', { class: 'ltr' }, w.code), ' · ', h('span', { dir: 'auto' }, nomLocal(w)));
const lieuOfficine = (o) => h('span', { class: 'lieu' }, h('span', { dir: 'auto' }, nomLocal(o.commune)), ' · ', noeudWilaya(o.wilaya));
const prix = (v) => new Intl.NumberFormat(FORMATS_PRIX[langue()] ?? 'fr-FR', { style: 'currency', currency: 'DZD', maximumFractionDigits: 0 }).format(v);

const chiffresLatins = (s) => String(s).replace(/[٠-٩]/g, (c) => String(c.charCodeAt(0) - 0x660)).replace(/[۰-۹]/g, (c) => String(c.charCodeAt(0) - 0x6F0));

/** Numéro algérien mobile (05, 06, 07 + 8 chiffres) → « +213… », ou null. [À VÉRIFIER : formats des numéros acceptés par le service patient] */
export function normaliserTelephone(saisie) {
  const s = chiffresLatins(saisie).replace(/[\s.\-()]/g, '');
  const m = /^(?:\+213|00213|0)([567]\d{8})$/.exec(s);
  return m ? '+213' + m[1] : null;
}

export const prenomValide = (p) => { const s = p.trim(); return s.length >= 2 && s.length <= 30 && /^\p{L}[\p{L}\p{M}' -]*\p{L}$/u.test(s); };

function erreurTexte(e, ctx) {
  if (e instanceof ErreurApi && e.code === 'numero_bloque') return t('pat.err.numero_bloque', { date: e.finLe ? fmtDate(e.finLe) : '—' });
  return ctx.messageErreur(e);
}

const bandeauSimulation = () => (PATIENT.simule ? h('p', { class: 'bandeau-attention', role: 'note' }, t('pat.simule')) : null);

function titre(texte) { return h('h1', null, texte); }

/** Annonce lue par les lecteurs d'écran, sans changer de page. */
const zoneAnnonce = () => h('p', { class: 'detail', role: 'status', 'aria-live': 'polite' });

function bouton(libelle, surClic, classe = 'btn', extra = {}) {
  return h('button', { type: 'button', class: classe, onclick: surClic, ...extra }, libelle);
}

function champErreur(id, texte) { return h('p', { class: 'pat-erreur-champ', id, role: 'alert' }, texte); }

function focusTitre() { document.getElementById('principal')?.querySelector('h1')?.focus({ preventScroll: true }); }

// ---------------------------------------------------------------- messages du service (refus, rappels, clôture)

function niveauMessage(m) { return m.type === 'cloture' || m.type === 'suspension' ? 'erreur' : m.type === 'rappel' || m.type === 'dernier' ? 'attention' : 'info'; }

function texteMessage(m) {
  switch (m.type) {
    case 'refus': return t('pat.msg.refus.' + (MOTIFS.includes(m.motif) ? m.motif : 'expiree'));
    case 'rappel': return t('pat.msg.rappel', { restants: m.restants, jours: m.jours });
    case 'dernier': return t('pat.msg.dernier', { restants: m.restants, jours: m.jours });
    case 'cloture': return t('pat.msg.cloture', { date: m.finLe ? fmtDate(m.finLe) : '—' });
    case 'suspension': return t('pat.msg.suspension');
    default: return t('erreur.erreur');
  }
}

function blocMessages(messages, limite = 6) {
  if (!messages || messages.length === 0) return null;
  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-messages-t' },
    h('h2', { id: 'pat-messages-t' }, t('pat.msg.titre')),
    h('ul', { class: 'pat-messages' }, messages.slice(0, limite).map((m) => h('li', { class: `pat-message pat-message-${niveauMessage(m)}` },
      h('p', null, texteMessage(m)), h('p', { class: 'detail' }, fmtDateHeure(m.creeLe))))));
}

// ---------------------------------------------------------------- compte

async function vueCompte(ctx) {
  const jeton = ctx.jeton();
  ctx.monter(t('pat.compte.titre'), titre(t('pat.compte.titre')), ctx.chargement());
  let c;
  try { c = await (await patient()).moi(); } catch (e) { if (jeton === ctx.jeton()) ctx.monter(t('pat.compte.titre'), titre(t('pat.compte.titre')), ctx.blocErreur(e, ctx.router)); return; }
  if (jeton !== ctx.jeton()) return;
  if (!c) { formulaireCreation(ctx); return; }
  if (c.etat === 'a_activer') { await ecranActivation(ctx, c); return; }
  resumeCompte(ctx, c);
}

function resumeCompte(ctx, c) {
  const confirmation = h('div', { class: 'actions', hidden: true });
  const message = zoneAnnonce();
  const supprimer = async () => {
    try { await (await patient()).supprimerCompte(); location.hash = '#/compte'; ctx.router(); }
    catch (e) { message.textContent = erreurTexte(e, ctx); }
  };
  const etatBloc = c.etat === 'actif' ? null
    : h('p', { class: c.etat === 'clos' || c.etat === 'suspendu' ? 'bandeau-erreur' : 'bandeau', role: 'status' },
      c.etat === 'clos' ? t('pat.compte.clos', { date: c.finLe ? fmtDate(c.finLe) : '—' }) : t('pat.compte.suspendu'));
  ctx.monter(t('pat.compte.titre'),
    titre(t('pat.compte.titre')),
    bandeauSimulation(),
    h('div', { class: 'panneau' },
      h('p', null, t('pat.compte.bonjour', { prenom: c.prenom })),
      c.telephoneFin ? h('p', { class: 'detail' }, t('pat.compte.numero'), ' ', h('bdi', { class: 'ltr' }, c.telephoneFin)) : null,
      etatBloc,
      c.etat === 'actif' ? h('div', { class: 'actions' },
        h('a', { class: 'btn btn-principal', href: '#/ordonnance' }, t('pat.compte.envoyer')),
        h('a', { class: 'btn', href: '#/suivi' }, t('pat.compte.mes_ordonnances'))) : null),
    blocMessages(c.messages),
    h('div', { class: 'panneau' },
      h('p', { class: 'detail' }, t('pat.compte.supprimer_aide')),
      bouton(t('pat.compte.supprimer'), () => { confirmation.hidden = false; confirmation.querySelector('button')?.focus(); }),
      confirmation,
      message),
    PATIENT.simule ? h('p', null, h('a', { href: '#/simulation' }, t('pat.simule_lien'))) : null);
  confirmation.append(bouton(t('pat.compte.supprimer_oui'), supprimer, 'btn btn-principal'), bouton(t('pat.annuler'), () => { confirmation.hidden = true; }));
}

// ---- création

function formulaireCreation(ctx) {
  const tel = h('input', { type: 'tel', id: 'pat-tel', name: 'tel', inputmode: 'tel', autocomplete: 'tel', dir: 'ltr', 'aria-describedby': 'pat-tel-aide', required: true });
  const prenom = h('input', { type: 'text', id: 'pat-prenom', name: 'prenom', autocomplete: 'given-name', maxlength: '30', required: true });
  const consent = h('input', { type: 'checkbox', id: 'pat-consent-compte' });
  const erreurs = h('div', { role: 'status', 'aria-live': 'polite' });
  const envoyer = h('button', { type: 'submit', class: 'btn btn-principal' }, t('pat.creer.bouton'));
  const poserErreur = (champ, id, texte) => { champ.setAttribute('aria-invalid', 'true'); champ.setAttribute('aria-describedby', champ === tel ? id + ' pat-tel-aide' : id); return champErreur(id, texte); };

  const surEnvoi = async (ev) => {
    ev.preventDefault();
    erreurs.replaceChildren();
    for (const x of [tel, prenom, consent]) x.removeAttribute('aria-invalid');
    const liste = [];
    const numero = normaliserTelephone(tel.value);
    if (!numero) liste.push([tel, 'pat-e-tel', t('pat.val.telephone')]);
    if (!prenomValide(prenom.value)) liste.push([prenom, 'pat-e-prenom', t('pat.val.prenom')]);
    if (!consent.checked) liste.push([consent, 'pat-e-consent', t('pat.val.consentement')]);
    if (liste.length > 0) {
      erreurs.replaceChildren(...liste.map(([champ, id, texte]) => poserErreur(champ, id, texte)));
      liste[0][0].focus();
      return;
    }
    envoyer.disabled = true;
    try {
      await (await patient()).creerCompte({ telephone: numero, prenom: prenom.value.trim(), langue: langue(), consentements: [{ type: 'compte', version: VERSIONS.compte }] });
      ctx.router();   // les champs ne sont vidés qu'en cas de réussite
    } catch (e) {
      erreurs.replaceChildren(h('p', { class: 'bandeau-erreur', role: 'alert' }, erreurTexte(e, ctx)));   // saisie gardée
      envoyer.disabled = false;
    }
  };

  ctx.monter(t('pat.creer.titre'),
    titre(t('pat.creer.titre')),
    bandeauSimulation(),
    h('p', { class: 'sous-titre' }, t('pat.creer.intro')),
    h('form', { class: 'panneau', novalidate: true, onsubmit: surEnvoi },
      h('div', { class: 'champ' }, h('label', { for: 'pat-tel' }, t('pat.creer.telephone')), tel, h('p', { class: 'detail', id: 'pat-tel-aide' }, t('pat.creer.telephone_aide'))),
      h('div', { class: 'champ' }, h('label', { for: 'pat-prenom' }, t('pat.creer.prenom')), prenom),
      h('label', { class: 'case', for: 'pat-consent-compte' }, consent, h('span', null, t('pat.creer.consentement'))),
      h('p', { class: 'detail' }, h('a', { href: '#/confidentialite' }, t('pied.confidentialite'))),
      erreurs,
      h('div', { class: 'actions' }, envoyer)),
    h('p', { class: 'detail' }, t('provisoire')));
}

// ---- activation (QR de 15 minutes montré au comptoir)

async function ecranActivation(ctx, c) {
  const jeton = ctx.jeton();
  const api = await patient();
  const corps = h('div', { class: 'panneau pat-activation' });
  const minuteur = h('p', { class: 'pat-compteur', role: 'timer' });
  const annonce = zoneAnnonce();
  let activation = null;
  let fini = false;

  const actif = () => !fini && jeton === ctx.jeton() && corps.isConnected;

  const dessiner = () => {
    const reste = Math.max(0, Date.parse(activation.expireLe) - Date.now());
    const expire = reste === 0;
    corps.replaceChildren(
      expire ? h('p', { class: 'bandeau-attention', role: 'status' }, t('pat.act.expire')) : h('div', { class: 'pat-qr-cadre' }, qrCanvas(activation.qr, t('pat.act.qr_etiquette'))),
      expire ? bouton(t('pat.act.nouveau'), renouveler, 'btn btn-principal') : minuteur,
      h('ol', { class: 'pat-pas' }, ['pat.act.pas1', 'pat.act.pas2', 'pat.act.pas3'].map((k) => h('li', null, t(k)))),
      PATIENT.simule ? bouton(t('pat.act.simuler'), async () => { await (await simulation()).activerAuComptoir(); await verifier(); }, 'btn') : null,
      annonce);
    if (!expire) tic();
  };
  const tic = () => {
    const reste = Math.max(0, Date.parse(activation.expireLe) - Date.now());
    const s = Math.ceil(reste / 1000);
    minuteur.textContent = t('pat.act.reste', { duree: `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}` });
    return reste;
  };
  const renouveler = async () => {
    try { const r = await api.renouvelerActivation(); activation = r.activation; dessiner(); }
    catch (e) { annonce.textContent = erreurTexte(e, ctx); }
  };
  const reussi = () => {
    fini = true;
    ctx.monter(t('pat.compte.titre'), titre(t('pat.act.titre')), bandeauSimulation(),
      h('p', { class: 'bandeau', role: 'status' }, t('pat.act.ok', { prenom: c.prenom })),
      h('div', { class: 'actions' }, h('a', { class: 'btn btn-principal', href: '#/ordonnance' }, t('pat.compte.envoyer')), h('a', { class: 'btn', href: '#/compte' }, t('pat.compte.titre'))));
    focusTitre();
  };
  const verifier = async () => {
    if (!actif()) return;
    try {
      const r = await api.activation();
      if (!actif()) return;
      if (r.etat === 'actif') { reussi(); return; }
      if (r.etat !== 'a_activer') { ctx.router(); return; }
      activation = r.activation ?? activation;
    } catch { /* connexion perdue : on réessaie au prochain passage */ }
  };

  try { activation = (await api.activation()).activation; } catch (e) { ctx.monter(t('pat.compte.titre'), titre(t('pat.act.titre')), ctx.blocErreur(e, ctx.router)); return; }
  if (jeton !== ctx.jeton()) return;
  if (!activation) { ctx.router(); return; }
  ctx.monter(t('pat.act.titre'), titre(t('pat.act.titre')), bandeauSimulation(),
    h('p', { class: 'sous-titre' }, t('pat.act.intro', { prenom: c.prenom })), corps);
  dessiner();
  const boucle = setInterval(() => {
    if (!actif()) { clearInterval(boucle); return; }
    const reste = Date.parse(activation.expireLe) - Date.now();
    if (reste <= 0) { clearInterval(boucle); dessiner(); annonce.textContent = t('pat.act.expire'); return; }
    tic();
  }, 1000);
  const sondage = setInterval(() => { if (!actif()) clearInterval(sondage); else verifier(); }, SONDAGE_ACTIVATION_MS);
}

// ---------------------------------------------------------------- envoi d'une ordonnance (4 étapes)

async function vueOrdonnance(ctx) {
  const jeton = ctx.jeton();
  ctx.monter(t('pat.env.titre'), titre(t('pat.env.titre')), ctx.chargement());
  let c;
  try { c = await (await patient()).moi(); } catch (e) { if (jeton === ctx.jeton()) ctx.monter(t('pat.env.titre'), titre(t('pat.env.titre')), ctx.blocErreur(e, ctx.router)); return; }
  if (jeton !== ctx.jeton()) return;
  if (!c || c.etat === 'a_activer') { location.hash = '#/compte'; return; }
  if (c.etat !== 'actif') { resumeCompte(ctx, c); return; }
  etapeEnvoi(ctx);
}

function indicateurEtapes() {
  const noms = ['pat.env.e1', 'pat.env.e2', 'pat.env.e3', 'pat.env.e4'];
  return h('ol', { class: 'pat-etapes', 'aria-label': t('pat.env.etapes') }, noms.map((k, i) =>
    h('li', { 'aria-current': envoi.etape === i + 1 ? 'step' : null, class: envoi.etape > i + 1 ? 'fait' : null }, h('span', { class: 'pat-num', 'aria-hidden': 'true' }, String(i + 1)), h('span', null, t(k)))));
}

function etapeEnvoi(ctx) {
  const vue = [null, etape1, etape2, etape3, etape4][envoi.etape];
  const contenu = vue(ctx);
  ctx.monter(t('pat.env.titre'), titre(t('pat.env.titre')), bandeauSimulation(), indicateurEtapes(), contenu);
  focusTitre();
}

const allerA = (ctx, n) => { envoi.etape = n; etapeEnvoi(ctx); };

const barreNavigation = (ctx, { retour, suivant, libelleSuivant }) => h('div', { class: 'actions' },
  retour ? bouton(t('pat.env.precedent'), () => allerA(ctx, retour)) : bouton(t('pat.annuler'), () => { viderEnvoi(); location.hash = '#/compte'; }),
  suivant ? bouton(libelleSuivant ?? t('pat.env.suivant'), suivant, 'btn btn-principal') : null);

// ---- étape 1 : avertissement « psychotrope »

function etape1(ctx) {
  const case1 = h('input', { type: 'checkbox', id: 'pat-compris', checked: envoi.compris, onchange: (ev) => { envoi.compris = ev.target.checked; } });
  const erreur = h('div', { role: 'status', 'aria-live': 'polite' });
  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-avert-t' },
    h('h2', { id: 'pat-avert-t' }, t('pat.avert.titre')),
    h('div', { class: 'bandeau-attention' },
      h('p', null, h('strong', null, t('pat.avert.phrase'))),
      h('p', null, t('pat.avert.suite'))),
    h('ul', { class: 'liste-simple' }, ['pat.avert.p1', 'pat.avert.p2', 'pat.avert.p3'].map((k) => h('li', null, t(k)))),
    h('label', { class: 'case', for: 'pat-compris' }, case1, h('span', null, h('strong', null, t('pat.avert.compris')))),
    erreur,
    barreNavigation(ctx, {
      suivant: () => {
        if (!case1.checked) { erreur.replaceChildren(h('p', { class: 'bandeau-erreur', role: 'alert' }, t('pat.avert.requis'))); case1.setAttribute('aria-invalid', 'true'); case1.focus(); return; }
        allerA(ctx, 2);
      },
    }),
    h('p', { class: 'detail' }, t('provisoire')));
}

// ---- étape 2 : photo(s)

function etape2(ctx) {
  const annonce = zoneAnnonce();
  const liste = h('ul', { class: 'pat-apercus' });
  const total = h('p', { class: 'detail' });
  const erreur = h('div');
  const prendre = h('input', { type: 'file', accept: 'image/*', capture: 'environment', hidden: true });
  const choisir = h('input', { type: 'file', accept: 'image/*', hidden: true });
  const boutonPrendre = bouton(t('pat.photo.prendre'), () => prendre.click(), 'btn btn-principal');
  const boutonChoisir = bouton(t('pat.photo.choisir'), () => choisir.click());

  const octets = () => envoi.pages.reduce((s, p) => s + p.octets.length, 0);
  const dessiner = () => {
    liste.replaceChildren(...envoi.pages.map((p, i) => h('li', { class: 'pat-apercu' },
      h('div', { class: 'pat-apercu-image' }, (() => { p.apercu.setAttribute('role', 'img'); p.apercu.setAttribute('aria-label', t('pat.photo.page_n', { n: i + 1 })); return p.apercu; })()),
      h('p', null, t('pat.photo.page_n', { n: i + 1 })),
      bouton(t('pat.photo.retirer'), () => { effacerPage(envoi.pages[i]); envoi.pages.splice(i, 1); dessiner(); annonce.textContent = t('pat.photo.retiree'); }, 'btn', { 'aria-label': t('pat.photo.retirer_n', { n: i + 1 }) }))));
    total.textContent = envoi.pages.length === 0 ? t('pat.photo.aucune')
      : t('pat.photo.total', { n: envoi.pages.length, max: PAGES_MAX, mo: (octets() / (1024 * 1024)).toFixed(1), momax: OCTETS_MAX / (1024 * 1024) });
    const plein = envoi.pages.length >= PAGES_MAX || envoi.occupe;
    boutonPrendre.disabled = plein; boutonChoisir.disabled = plein;
  };
  const ajouter = async (ev) => {
    const fichier = ev.target.files?.[0];
    ev.target.value = '';
    if (!fichier || envoi.pages.length >= PAGES_MAX) return;
    erreur.replaceChildren();
    envoi.occupe = true; dessiner();
    annonce.textContent = t('pat.photo.traitement');
    try {
      envoi.pages.push(await reencoder(fichier, octets()));
      annonce.textContent = t('pat.photo.ajoutee', { n: envoi.pages.length });
    } catch (e) {
      annonce.textContent = '';
      erreur.replaceChildren(h('p', { class: 'bandeau-erreur', role: 'alert' }, existe('pat.photo.err.' + e.code) ? t('pat.photo.err.' + e.code) : t('erreur.erreur')));
    } finally { envoi.occupe = false; dessiner(); }
  };
  prendre.addEventListener('change', ajouter);
  choisir.addEventListener('change', ajouter);
  dessiner();

  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-photo-t' },
    h('h2', { id: 'pat-photo-t' }, t('pat.photo.titre')),
    h('ul', { class: 'liste-simple' }, ['pat.photo.c1', 'pat.photo.c2', 'pat.photo.c3'].map((k) => h('li', null, t(k)))),
    h('div', { class: 'actions' }, boutonPrendre, boutonChoisir, prendre, choisir),
    annonce, erreur, liste, total,
    barreNavigation(ctx, {
      retour: 1,
      suivant: () => {
        if (envoi.pages.length === 0) { erreur.replaceChildren(h('p', { class: 'bandeau-erreur', role: 'alert' }, t('pat.photo.requise'))); return; }
        allerA(ctx, 3);
      },
    }));
}

// ---- étape 3 : choix de 1 à 3 pharmacies, par ordre

function etape3(ctx) {
  const annonce = zoneAnnonce();
  const zoneChoix = h('div');
  const zoneResultats = h('div', { class: 'pat-resultats' });
  const erreur = h('div');
  const selWilaya = h('select', { id: 'pat-wilaya' }, h('option', { value: '' }, t('pat.choix.wilaya_ph')));
  const selCommune = h('select', { id: 'pat-commune', disabled: true }, h('option', { value: '' }, t('pat.choix.commune_ph')));
  let r = null;

  const estChoisie = (o) => envoi.choix.some((x) => x.id === o.id);
  const dessinerChoix = () => {
    zoneChoix.replaceChildren(
      h('h3', { id: 'pat-choisies-t' }, t('pat.choix.vos', { n: envoi.choix.length, max: CHOIX_MAX })),
      envoi.choix.length === 0 ? h('p', { class: 'detail' }, t('pat.choix.aucune'))
        : h('ol', { class: 'pat-choisies', 'aria-labelledby': 'pat-choisies-t' }, envoi.choix.map((o, i) => h('li', { class: 'pat-choisie' },
          h('span', { class: 'pat-rang' }, t('pat.choix.rang', { n: i + 1 })),
          h('div', { class: 'pat-choisie-texte' }, h('strong', { dir: 'auto' }, o.nom), h('span', { dir: 'auto' }, o.adresse), lieuOfficine(o)),
          h('div', { class: 'pat-choisie-actions' },
            bouton(t('pat.choix.monter'), () => deplacer(i, -1), 'btn', { 'aria-label': t('pat.choix.monter_nom', { nom: o.nom }), disabled: i === 0 }),
            bouton(t('pat.choix.descendre'), () => deplacer(i, 1), 'btn', { 'aria-label': t('pat.choix.descendre_nom', { nom: o.nom }), disabled: i === envoi.choix.length - 1 }),
            bouton(t('pat.choix.retirer'), () => { envoi.choix.splice(i, 1); annonce.textContent = t('pat.choix.retiree', { nom: o.nom }); dessinerChoix(); majBoutons(); }, 'btn', { 'aria-label': t('pat.choix.retirer_nom', { nom: o.nom }) }))))),
      h('p', { class: 'bandeau' }, t('pat.choix.confidentialite')));
  };
  const deplacer = (i, sens) => {
    const j = i + sens;
    if (j < 0 || j >= envoi.choix.length) return;
    [envoi.choix[i], envoi.choix[j]] = [envoi.choix[j], envoi.choix[i]];
    annonce.textContent = t('pat.choix.deplacee', { nom: envoi.choix[j].nom, n: j + 1 });
    dessinerChoix();
    document.querySelectorAll('.pat-choisie')[j]?.querySelectorAll('button')[sens < 0 ? 0 : 1]?.focus();
  };
  let derniers = [];
  const majBoutons = () => {
    for (const b of zoneResultats.querySelectorAll('button[data-id]')) {
      const o = derniers.find((x) => x.id === b.dataset.id);
      b.disabled = !o || estChoisie(o) || envoi.choix.length >= CHOIX_MAX;
    }
  };
  const afficher = (liste) => {
    derniers = liste;
    zoneResultats.replaceChildren(liste.length === 0 ? h('p', { class: 'bandeau', role: 'status' }, t('pat.choix.vide'))
      : h('ul', { class: 'cartes' }, liste.map((o) => h('li', null, h('article', { class: 'officine' },
        h('h3', { dir: 'auto' }, o.nom), h('p', { dir: 'auto' }, o.adresse), h('p', { class: 'lieu' }, lieuOfficine(o)),
        h('div', { class: 'actions' }, bouton(t('pat.choix.ajouter'), () => {
          if (estChoisie(o) || envoi.choix.length >= CHOIX_MAX) return;
          envoi.choix.push(o); annonce.textContent = t('pat.choix.ajoutee', { nom: o.nom, n: envoi.choix.length }); dessinerChoix(); majBoutons();
        }, 'btn btn-principal', { 'data-id': o.id, 'aria-label': t('pat.choix.ajouter_nom', { nom: o.nom }) })))))));
    majBoutons();
  };

  const surWilaya = () => {
    selCommune.replaceChildren(h('option', { value: '' }, t('pat.choix.commune_ph')));
    zoneResultats.replaceChildren();
    const code = selWilaya.value;
    selCommune.disabled = !code;
    if (!code || !r) return;
    for (const c of r.communes.filter((x) => x.wilaya === code).sort((a, b) => ctx.nomCommune(a).localeCompare(ctx.nomCommune(b), langue()))) selCommune.append(h('option', { value: String(c.id) }, ctx.nomCommune(c)));
  };
  const surCommune = async () => {
    erreur.replaceChildren();
    const c = r?.parId.get(Number(selCommune.value));
    if (!c) { zoneResultats.replaceChildren(); return; }
    zoneResultats.replaceChildren(ctx.chargement());
    try {
      const w = r.wilayas.get(c.wilaya) ?? { code: c.wilaya, nom: c.wilaya };
      afficher(await (await patient()).officines({ id: c.id, nom: c.nom, nomAr: c.nomAr, wilaya: { code: w.code, nom: w.nom, nomAr: w.nomAr } }));
    } catch (e) { zoneResultats.replaceChildren(); erreur.replaceChildren(ctx.blocErreur(e, surCommune)); }
  };
  selWilaya.addEventListener('change', surWilaya);
  selCommune.addEventListener('change', surCommune);
  ctx.referentiel().then((ref) => {
    r = ref;
    for (const w of [...ref.wilayas.values()].sort((a, b) => a.code.localeCompare(b.code, 'en', { numeric: true }))) selWilaya.append(h('option', { value: w.code }, texteWilaya(w)));
  }).catch((e) => erreur.replaceChildren(ctx.blocErreur(e, ctx.router)));
  dessinerChoix();

  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-choix-t' },
    h('h2', { id: 'pat-choix-t' }, t('pat.choix.titre')),
    h('p', { class: 'sous-titre' }, t('pat.choix.intro', { max: CHOIX_MAX })),
    zoneChoix,
    h('div', { class: 'champ' }, h('label', { for: 'pat-wilaya' }, t('accueil.wilaya')), selWilaya),
    h('div', { class: 'champ' }, h('label', { for: 'pat-commune' }, t('pat.choix.commune')), selCommune),
    annonce, erreur, zoneResultats,
    barreNavigation(ctx, {
      retour: 2,
      suivant: () => {
        if (envoi.choix.length === 0) { erreur.replaceChildren(h('p', { class: 'bandeau-erreur', role: 'alert' }, t('pat.choix.requise'))); return; }
        allerA(ctx, 4);
      },
    }));
}

// ---- étape 4 : récapitulatif, consentement, chiffrement et envoi

function etape4(ctx) {
  const consent = h('input', { type: 'checkbox', id: 'pat-consent-ord', checked: envoi.consent, onchange: (ev) => { envoi.consent = ev.target.checked; } });
  const etat = zoneAnnonce();
  const erreur = h('div');
  const boutonEnvoyer = h('button', { type: 'button', class: 'btn btn-principal' }, t('pat.rec.envoyer'));
  const bloquer = (v) => { boutonEnvoyer.disabled = v; consent.disabled = v; };

  boutonEnvoyer.addEventListener('click', async () => {
    erreur.replaceChildren();
    if (!consent.checked) { erreur.replaceChildren(h('p', { class: 'bandeau-erreur', role: 'alert' }, t('pat.rec.consentement_requis'))); consent.setAttribute('aria-invalid', 'true'); consent.focus(); return; }
    bloquer(true);
    try {
      const pages = envoi.pages.map((p) => ({ type: p.type, octets: p.octets }));
      const choix = [];
      for (let i = 0; i < envoi.choix.length; i++) {
        etat.textContent = t('pat.rec.chiffrement', { n: i + 1, total: envoi.choix.length });
        choix.push({ officine: envoi.choix[i], enveloppe: await chiffrerEnveloppe(pages, envoi.choix[i]) });
      }
      etat.textContent = t('pat.rec.envoi');
      const { id } = await (await patient()).envoyerOrdonnance({
        choix, nbPages: pages.length,
        versions: [{ type: 'ordonnance', version: VERSIONS.ordonnance }, { type: 'avertissement_psychotrope', version: VERSIONS.avertissement_psychotrope }],
      }, (n, total) => { etat.textContent = t('pat.rec.envoi_n', { n, total }); });
      for (const c of choix) c.enveloppe.fill(0);
      viderEnvoi();   // photos effacées du téléphone dès l'envoi réussi
      location.hash = '#/suivi/' + encodeURIComponent(id);
    } catch (e) {
      etat.textContent = '';
      const code = e instanceof ErreurApi ? e.code : (e?.code ?? 'erreur');
      erreur.replaceChildren(h('p', { class: 'bandeau-erreur', role: 'alert' }, code === 'cle_officine_invalide' ? t('pat.rec.err.cle') : erreurTexte(e, ctx)));
      bloquer(false);   // tout est gardé : le patient peut réessayer sans rien ressaisir
    }
  });

  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-rec-t' },
    h('h2', { id: 'pat-rec-t' }, t('pat.rec.titre')),
    h('p', null, t('pat.rec.pages', { n: envoi.pages.length })),
    h('ol', { class: 'pat-choisies' }, envoi.choix.map((o, i) => h('li', { class: 'pat-choisie' },
      h('span', { class: 'pat-rang' }, t('pat.choix.rang', { n: i + 1 })),
      h('div', { class: 'pat-choisie-texte' }, h('strong', { dir: 'auto' }, o.nom), lieuOfficine(o))))),
    h('p', { class: 'bandeau' }, t('pat.choix.confidentialite')),
    h('label', { class: 'case', for: 'pat-consent-ord' }, consent, h('span', null, t('pat.rec.consentement'))),
    etat, erreur,
    h('div', { class: 'actions' }, bouton(t('pat.env.precedent'), () => allerA(ctx, 3)), boutonEnvoyer),
    h('p', { class: 'detail' }, t('provisoire')));
}

// ---------------------------------------------------------------- suivi du dossier

const TONS = { reserve: 'ouverte', retire: 'ouverte', refuse_illisible: 'fermee', refuse_motif: 'fermee', refuse_psychotrope: 'fermee', signale: 'fermee' };
const toneEtat = (etat) => TONS[etat] ?? 'inconnu';
const etatBase = (etat) => (etat.startsWith('chez_choix_') ? 'chez_choix' : etat);
const libelleEtat = (d) => { const base = etatBase(d.etat); return existe('pat.etat.' + base) ? t('pat.etat.' + base, { n: d.choixCourant }) : t('pat.etat.inconnu'); };
const termine = (d) => !d.etat.startsWith('chez_choix_') && d.etat !== 'recu';

function etatDuChoix(d, c) {
  if (c.ordre < d.choixCourant) return 'pat.choix.passe';
  if (c.ordre > d.choixCourant) return 'pat.choix.non_ouvert';
  if (d.etat.startsWith('chez_choix_')) return 'pat.choix.courant';
  if (d.etat === 'reserve' || d.etat === 'retire') return 'pat.choix.reserve';
  if (d.etat === 'annule') return 'pat.choix.annule';
  return d.etat === 'sans_reponse' ? 'pat.choix.passe' : 'pat.choix.refuse';
}

/** Le service ne pousse rien : on relit toutes les 20 s et on ne redessine la page que si quelque chose a changé (pas de saut de défilement). */
function surveiller(ctx, jeton, lire, initial) {
  const signature = JSON.stringify(initial);
  const boucle = setInterval(async () => {
    if (jeton !== ctx.jeton()) { clearInterval(boucle); return; }
    if (document.hidden) return;
    try { if (JSON.stringify(await lire()) !== signature) { clearInterval(boucle); ctx.router(); } } catch { /* connexion perdue : prochain passage */ }
  }, SONDAGE_SUIVI_MS);
}

function carteDossier(d) {
  return h('li', null, h('article', { class: 'officine' },
    h('h2', null, h('a', { href: '#/suivi/' + encodeURIComponent(d.id) }, t('pat.suivi.du', { date: fmtDateHeure(d.creeLe) }))),
    h('span', { class: `statut statut-${toneEtat(d.etat)}` }, libelleEtat(d)),
    d.officineCourante ? h('p', { dir: 'auto' }, d.officineCourante.nom) : null,
    h('div', { class: 'actions' }, h('a', { class: 'btn', href: '#/suivi/' + encodeURIComponent(d.id) }, t('pat.suivi.ouvrir')))));
}

async function vueSuivi(ctx) {
  const jeton = ctx.jeton();
  ctx.monter(t('pat.suivi.titre'), titre(t('pat.suivi.titre')), ctx.chargement());
  let liste; let c;
  try { const api = await patient(); [c, liste] = await Promise.all([api.moi(), api.ordonnances()]); }
  catch (e) { if (jeton === ctx.jeton()) ctx.monter(t('pat.suivi.titre'), titre(t('pat.suivi.titre')), ctx.blocErreur(e, ctx.router)); return; }
  if (jeton !== ctx.jeton()) return;
  if (!c) { location.hash = '#/compte'; return; }
  ctx.monter(t('pat.suivi.titre'), titre(t('pat.suivi.titre')), bandeauSimulation(),
    blocMessages(c.messages, 3),
    liste.length === 0 ? h('p', { class: 'bandeau', role: 'status' }, t('pat.suivi.vide')) : h('ul', { class: 'cartes' }, liste.map(carteDossier)),
    h('div', { class: 'actions' }, c.etat === 'actif' ? h('a', { class: 'btn btn-principal', href: '#/ordonnance' }, t('pat.compte.envoyer')) : null, h('a', { class: 'btn', href: '#/compte' }, t('pat.compte.titre'))));
  surveiller(ctx, jeton, async () => (await (await patient()).ordonnances()), liste);
}

function blocReservation(r) {
  return h('article', { class: 'officine' },
    h('h3', { dir: 'auto' }, r.officine.nom), h('p', { dir: 'auto' }, r.officine.adresse), h('p', { class: 'lieu' }, lieuOfficine(r.officine)),
    h('table', { class: 'horaires' }, h('tbody', null, r.lignes.map((l) => h('tr', null,
      h('th', { scope: 'row', dir: 'auto' }, l.nom), h('td', null, h('bdi', { class: 'ltr' }, `× ${l.quantite}`)), h('td', null, h('bdi', { class: 'ltr' }, prix(l.prix * l.quantite))))))),
    h('p', null, h('strong', null, t('pat.suivi.code')), ' ', h('bdi', { class: 'pat-code ltr' }, r.code)),
    h('div', { class: 'pat-qr-cadre' }, qrCanvas(r.code, t('pat.suivi.qr_etiquette'))),   // TODO(W2) : contenu du QR de retrait à figer avec le lot du poste (retrait par code)
    h('p', { class: 'detail' }, t('pat.suivi.limite', { date: fmtJourHeure(r.limiteLe) })));
}

async function vueDossier(ctx, id) {
  const jeton = ctx.jeton();
  ctx.monter(t('pat.suivi.titre'), titre(t('pat.suivi.titre')), ctx.chargement());
  let d; let c;
  try { const api = await patient(); [c, d] = await Promise.all([api.moi(), api.ordonnance(id)]); }
  catch (e) { if (jeton === ctx.jeton()) ctx.monter(t('pat.suivi.titre'), titre(t('pat.suivi.titre')), ctx.blocErreur(e, ctx.router)); return; }
  if (jeton !== ctx.jeton()) return;
  if (!c) { location.hash = '#/compte'; return; }
  const message = zoneAnnonce();
  const confirmation = h('div', { class: 'actions', hidden: true });
  const annuler = async () => { try { await (await patient()).annuler(d.id); ctx.router(); } catch (e) { message.textContent = erreurTexte(e, ctx); } };
  const lieMotif = d.motif && MOTIFS.includes(d.motif) ? d.motif : null;
  const annulable = !termine(d);
  ctx.monter(t('pat.suivi.titre'),
    titre(t('pat.suivi.du', { date: fmtDateHeure(d.creeLe) })),
    bandeauSimulation(),
    h('div', { class: 'panneau' },
      h('span', { class: `statut statut-${toneEtat(d.etat)}` }, libelleEtat(d)),
      lieMotif ? h('p', { class: 'bandeau-attention', role: 'status' }, t('pat.msg.refus.' + lieMotif)) : null,
      d.etat === 'reserve' ? h('p', { class: 'bandeau', role: 'status' }, t('pat.suivi.reserve_aide')) : null),
    h('section', { class: 'panneau', 'aria-labelledby': 'pat-chrono-t' },
      h('h2', { id: 'pat-chrono-t' }, t('pat.suivi.choix')),
      h('ol', { class: 'pat-choisies' }, d.choix.map((ch) => h('li', { class: 'pat-choisie', 'aria-current': ch.ordre === d.choixCourant && !termine(d) ? 'step' : null },
        h('span', { class: 'pat-rang' }, t('pat.choix.rang', { n: ch.ordre })),
        h('div', { class: 'pat-choisie-texte' }, h('strong', { dir: 'auto' }, ch.officine.nom), h('span', { dir: 'auto' }, ch.officine.adresse), lieuOfficine(ch.officine), h('span', { class: 'detail' }, t(etatDuChoix(d, ch)))))))),
    d.reservations?.length > 0 ? h('section', { class: 'panneau', 'aria-labelledby': 'pat-res-t' }, h('h2', { id: 'pat-res-t' }, t('pat.suivi.reservations')), d.reservations.map(blocReservation)) : null,
    annulable ? h('div', { class: 'panneau' },
      bouton(t('pat.suivi.annuler'), () => { confirmation.hidden = false; confirmation.querySelector('button')?.focus(); }),
      confirmation, h('p', { class: 'detail' }, t('pat.suivi.annuler_aide')), message) : null,
    h('div', { class: 'actions' }, h('a', { class: 'btn', href: '#/suivi' }, t('retour'))));
  confirmation.append(bouton(t('pat.suivi.annuler_oui'), annuler, 'btn btn-principal'), bouton(t('pat.annuler'), () => { confirmation.hidden = true; }));
  if (!termine(d)) surveiller(ctx, jeton, async () => (await patient()).ordonnance(d.id), d);
}

// ---------------------------------------------------------------- écran de simulation (essais seulement, jamais en mode réel)

async function vueSimulation(ctx) {
  const sim = await simulation();
  if (!sim) { ctx.monter('', titre(t('accueil.titre')), ctx.blocErreur(new ErreurApi('introuvable', 404))); return; }
  const e = sim.etat();
  const action = (libelle, f) => bouton(libelle, async () => { await f(); ctx.router(); });
  const reponse = (libelle, type) => action(libelle, () => sim.repondre(type));
  const refus30 = e.refus.length;
  ctx.monter('Simulation',
    titre('Simulation du service patient'),
    h('p', { class: 'bandeau-attention', role: 'note' }, 'Écran d\'essai : actif seulement tant que le service patient est simulé (config.js). Rien n\'est envoyé. Textes volontairement non traduits.'),
    h('div', { class: 'panneau' },
      h('p', null, `Compte : ${e.compte ? `${e.compte.prenom} · ${e.compte.etat}` : 'aucun'} · refus comptés (30 j) : ${refus30} · dossiers : ${e.dossiers.length}`),
      e.dernierEnvoi ? h('p', { class: 'detail' }, `Dernier envoi ${e.dernierEnvoi.id} : ${e.dernierEnvoi.verifiees}/${e.dernierEnvoi.sur} enveloppes rouvertes avec la clé privée d'essai ; tailles ${e.dernierEnvoi.enveloppes.join(', ')} octets.`) : null,
      h('div', { class: 'actions' }, action('Activer au comptoir', () => sim.activerAuComptoir()), action('Lever la suspension', () => sim.leverSuspension()), action('Tout réinitialiser', () => sim.reinitialiser()))),
    h('div', { class: 'panneau' },
      h('h2', null, 'Réponse du pharmacien du choix courant (dernier dossier en cours)'),
      h('div', { class: 'actions' }, reponse('Conforme (code 1)', 'conforme'), reponse('Silence 30 min', 'silence')),
      h('div', { class: 'actions' }, reponse('Illisible (non compté)', 'illisible'), reponse('Expirée', 'expiree'), reponse('Incomplète', 'incomplete')),
      h('div', { class: 'actions' }, reponse('Psychotrope ou sensible', 'psychotrope'), reponse('Falsification', 'falsification'))),
    h('div', { class: 'actions' }, h('a', { class: 'btn', href: '#/compte' }, t('pat.compte.titre')), h('a', { class: 'btn', href: '#/suivi' }, t('pat.suivi.titre'))));
}

// ---------------------------------------------------------------- routes

/** Onglet ajouté à la navigation quand la fonction est active. */
export const CHEMINS = ['/compte', '/ordonnance', '/suivi', '/simulation'];
export const estRoutePatient = (chemin) => CHEMINS.includes(chemin) || /^\/suivi\/[A-Za-z0-9_-]{1,40}$/.test(chemin);

/** Retourne vrai si la route est celle du patient et a été traitée. */
export async function vue(chemin, ctx) {
  if (chemin === '/compte') await vueCompte(ctx);
  else if (chemin === '/ordonnance') await vueOrdonnance(ctx);
  else if (chemin === '/suivi') await vueSuivi(ctx);
  else if (chemin.startsWith('/suivi/')) await vueDossier(ctx, decodeURIComponent(chemin.slice('/suivi/'.length)));
  else if (chemin === '/simulation' && PATIENT.simule) await vueSimulation(ctx);
  else return false;
  return true;
}
