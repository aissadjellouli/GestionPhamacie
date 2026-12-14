// Tracodex Qarib : compte, activation, envoi d'une ordonnance (lot W1), suivi, renvoi, proposition d'officine, recours (lot W2).
// Chargé SEULEMENT quand PATIENT.actif est vrai (config.js) : la vitrine du lot P0 ne change pas tant que l'interrupteur est coupé.
// Aucun HTML interprété (tout passe par h()), aucune photo gardée sur le téléphone, aucun appel hors /api/patient/v1.
// Contrat : docs/taches/2026-12-01-application-patient/contrat-api-ordonnance.md.

import { h } from './util.js';
import { t, existe, langue, fmtDate, fmtDateHeure, fmtJourHeure } from './i18n.js';
import { ErreurApi } from './api.js';
import { PATIENT, VERSIONS } from './config.js';
import { patient, simulation } from './api-patient.js';
import { qrCanvas } from './qr.js';
import { chiffrerEnveloppe } from './chiffrement.js';
import { reencoder, effacerPage, PAGES_MAX, OCTETS_MAX } from './photo.js';

const CHOIX_MAX = 3;
const AJOUTS_MAX = 3;                       // limite du service (« limite_ajouts »)
const SONDAGE_ACTIVATION_MS = 5000;
const SONDAGE_SUIVI_MS = 20000;
const MOTIFS = ['illisible', 'expiree', 'incomplete', 'psychotrope_sensible', 'falsification'];
// Annulable aussi après la réservation (décision du titulaire du 2026-12-05) : les produits mis de côté sont remis en vente
const ANNULABLES = ['recu', 'chez_choix_1', 'chez_choix_2', 'chez_choix_3', 'juge_conforme', 'complement_en_proposition', 'complement_en_attente_patient', 'complement_en_confirmation', 'reserve', 'reserve_partiel'];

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

const chiffresLatins = (s) => String(s).replace(/[٠-٩]/g, (c) => String(c.charCodeAt(0) - 0x660)).replace(/[۰-۹]/g, (c) => String(c.charCodeAt(0) - 0x6F0));

/** Numéro algérien mobile (05, 06, 07 + 8 chiffres) → « +213… », ou null. Mêmes règles que le service (Saisies.TryNormaliserTelephone). */
export function normaliserTelephone(saisie) {
  const s = chiffresLatins(saisie).replace(/[\s.\-()]/g, '');
  const m = /^(?:\+213|00213|0)([567]\d{8})$/.exec(s);
  return m ? '+213' + m[1] : null;
}

/** Prénom : 1 à 40 caractères, lettres de toutes écritures, espace, tiret, apostrophe, point (mêmes règles que le service). */
export const prenomValide = (p) => /^[\p{L}\p{M}][\p{L}\p{M} '’.\-]{0,39}$/u.test(p.trim().replace(/\s+/g, ' '));

/** Texte d'une erreur : les codes du service patient (pat.err.*) d'abord, puis les messages communs de la vitrine. */
function erreurTexte(e, ctx) {
  if (e instanceof ErreurApi) {
    if (e.code === 'numero_bloque') return t('pat.err.numero_bloque', { date: e.finLe ? fmtDate(e.finLe) : '—' });
    if (e.code === 'reservations_suspendues') return t('pat.err.reservations_suspendues', { date: e.finLe ? fmtDate(e.finLe) : '—' });
  if (e.code === 'limite_jour') return t('pat.err.limite_jour', { date: e.finLe ? fmtDateHeure(e.finLe) : '—' });   // motif explicite et heure du prochain envoi (2026-12-05)
    if (e.code !== 'trop_de_requetes' && e.code !== 'reseau' && existe('pat.err.' + e.code)) return t('pat.err.' + e.code);
  }
  return ctx.messageErreur(e);
}

function blocErreur(ctx, e, rejouer) {
  const sansSession = e instanceof ErreurApi && e.code === 'non_connecte';
  return h('div', { class: 'panneau' },
    h('p', { class: 'bandeau-erreur', role: 'alert' }, erreurTexte(e, ctx)),
    h('div', { class: 'actions' },
      sansSession ? h('a', { class: 'btn btn-principal', href: '#/compte' }, t('pat.compte.titre')) : (rejouer ? bouton(t('reessayer'), rejouer, 'btn btn-principal') : null),
      h('a', { class: 'btn', href: '#/' }, t('accueil_lien'))));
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

const messageErreurBloc = (texte) => h('p', { class: 'bandeau-erreur', role: 'alert' }, texte);

/** Durée restante : « m:ss » ou « h:mm:ss » (chiffres latins dans les trois langues). */
function duree(ms) {
  const s = Math.max(0, Math.ceil(ms / 1000));
  const hh = Math.floor(s / 3600); const mm = Math.floor((s % 3600) / 60); const ss = s % 60;
  return hh > 0 ? `${hh}:${String(mm).padStart(2, '0')}:${String(ss).padStart(2, '0')}` : `${mm}:${String(ss).padStart(2, '0')}`;
}

/** Décompte vivant dans un élément : s'arrête seul quand l'élément quitte la page ou que le délai est passé. */
function decompte(element, finIso, cle, surFin) {
  const fin = Date.parse(finIso);
  const tic = () => {
    const reste = fin - Date.now();
    element.textContent = reste > 0 ? t(cle, { duree: duree(reste) }) : t('pat.delai_passe');
    return reste;
  };
  if (tic() <= 0) { surFin?.(); return; }
  const boucle = setInterval(() => {
    if (!element.isConnected) { clearInterval(boucle); return; }
    if (tic() <= 0) { clearInterval(boucle); surFin?.(); }
  }, 1000);
}

// ---------------------------------------------------------------- avis non lus (pastille de l'onglet « Mon compte »)
// Le service patient ne rend aucun indicateur « lu » : l'état « vu » est gardé dans ce navigateur seulement (localStorage, la page marche sans).
// À VÉRIFIER : une route côté service (lu / non lu, partagé entre appareils) serait préférable.
// Un avis = un message du compte (rappel, avertissement, clôture, suspension, rétablissement…) ou un changement d'état d'un dossier
// (réponse du pharmacien, proposition, accord hors wilaya demandé, code 2, refus, sans réponse, à voir au comptoir).
// Lu = le patient l'a consulté (page du compte, liste des messages, page du dossier).

const CLE_VU = 'qarib.vu';
const CLE_COMPTE = 'qarib.compte';        // un compte existe sur cet appareil : sans lui, aucune requête n'est faite pour la pastille
const ETATS_SANS_AVIS = ['recu', 'chez_choix_1'];

const lireVu = () => {
  try { const v = JSON.parse(localStorage.getItem(CLE_VU) ?? '{}'); return { messages: Array.isArray(v.messages) ? v.messages : [], dossiers: v.dossiers && typeof v.dossiers === 'object' ? v.dossiers : {} }; }
  catch { return { messages: [], dossiers: {} }; }
};
const garderVu = (v) => { try { localStorage.setItem(CLE_VU, JSON.stringify({ messages: v.messages.slice(-100), dossiers: v.dossiers })); } catch { /* stockage refusé : pas de pastille persistante */ } };
const compteConnu = () => { try { return localStorage.getItem(CLE_COMPTE) === '1'; } catch { return false; } };
function noterCompte(present) { try { if (present) localStorage.setItem(CLE_COMPTE, '1'); else { localStorage.removeItem(CLE_COMPTE); localStorage.removeItem(CLE_VU); } } catch { /* idem */ } }
const avertirAvis = () => window.dispatchEvent(new Event('qarib-avis'));

const cleMessage = (m) => `${m.type}|${m.motif ?? ''}|${m.creeLe}`;
const signature = (d) => `${d.etat}|${d.choixCourant ?? ''}`;
const messageNonLu = (m, vu) => !vu.messages.includes(cleMessage(m));
const dossierNonLu = (d, vu) => (d.id in vu.dossiers ? vu.dossiers[d.id] !== signature(d) : !ETATS_SANS_AVIS.includes(d.etat) && !d.etat.startsWith('chez_choix_1'));

function marquerMessagesVus(messages) {
  const vu = lireVu();
  for (const m of messages) if (messageNonLu(m, vu)) vu.messages.push(cleMessage(m));
  garderVu(vu);
  avertirAvis();
}
function marquerDossierVu(d) { const vu = lireVu(); vu.dossiers[d.id] = signature(d); garderVu(vu); avertirAvis(); }

/** Nombre d'avis non lus (rend 0 sans compte sur cet appareil, sans session ou en cas d'erreur). */
export async function compterAvis() {
  if (!compteConnu()) return 0;
  try {
    const api = await patient();
    const [c, liste] = await Promise.all([api.moi(), api.ordonnances()]);
    if (!c) { noterCompte(false); return 0; }
    const vu = lireVu();
    return (c.messages ?? []).filter((m) => messageNonLu(m, vu)).length + liste.filter((d) => dossierNonLu(d, vu)).length;
  } catch { return 0; }
}

const pastilleNouveau = () => h('span', { class: 'pat-nouveau' }, t('pat.avis.nouveau'));

// ---------------------------------------------------------------- messages du service (refus, rappels, clôture)

function niveauMessage(m) {
  return m.type === 'cloture' || m.type === 'suspension' || m.type === 'reservations_suspendues' ? 'erreur'
    : m.type === 'rappel' || m.type === 'dernier_avertissement' || m.type === 'rappel_non_retiree' ? 'attention' : 'info';
}

function texteMessage(m) {
  switch (m.type) {
    case 'refus': return t('pat.msg.refus.' + (MOTIFS.includes(m.motif) ? m.motif : 'expiree'));
    case 'rappel': return t('pat.msg.rappel', { restants: m.restant });
    case 'dernier_avertissement': return t('pat.msg.dernier', { restants: m.restant });
    case 'cloture': return t(m.motif === 'signalement' ? 'pat.msg.cloture_signalement' : 'pat.msg.cloture', { date: m.finLe ? fmtDate(m.finLe) : '—' });
    case 'suspension': return t('pat.msg.suspension');
    case 'non_retiree': return t('pat.msg.non_retiree');
    case 'rappel_non_retiree': return t('pat.msg.rappel_non_retiree', { restants: m.restant });
    case 'reservations_suspendues': return t('pat.msg.reservations_suspendues', { date: m.finLe ? fmtDate(m.finLe) : '—' });
    case 'retablissement': return t('pat.msg.retablissement');
    case 'inactivite': return t('pat.msg.inactivite', { date: m.finLe ? fmtDate(m.finLe) : '—' });
    default: return t('erreur.erreur');
  }
}

function blocMessages(messages, limite = 6) {
  if (!messages || messages.length === 0) return null;
  const vu = lireVu();
  const nouveaux = new Set(messages.filter((m) => messageNonLu(m, vu)));
  queueMicrotask(() => marquerMessagesVus(messages.slice(0, limite)));   // consultés = lus (après le dessin, les « Nouveau » restent visibles dans cette vue)
  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-messages-t' },
    h('h2', { id: 'pat-messages-t' }, t('pat.msg.titre')),
    h('ul', { class: 'pat-messages' }, messages.slice(0, limite).map((m) => h('li', { class: `pat-message pat-message-${niveauMessage(m)}` },
      h('p', null, nouveaux.has(m) ? [pastilleNouveau(), ' '] : null, texteMessage(m)), h('p', { class: 'detail' }, fmtDateHeure(m.creeLe))))));
}

// ---------------------------------------------------------------- compte

async function vueCompte(ctx) {
  const jeton = ctx.jeton();
  ctx.monter(t('pat.compte.titre'), titre(t('pat.compte.titre')), ctx.chargement());
  let c;
  try { c = await (await patient()).moi(); } catch (e) { if (jeton === ctx.jeton()) ctx.monter(t('pat.compte.titre'), titre(t('pat.compte.titre')), blocErreur(ctx, e, ctx.router)); return; }
  if (jeton !== ctx.jeton()) return;
  noterCompte(!!c);
  if (!c) {
    // Interrupteur coupé au central (2026-12-08) : pas de nouveau compte, message explicite
    if (!(await envoisOuvertsOuVrai())) { if (jeton === ctx.jeton()) blocEnvoisSuspendus(ctx, t('pat.compte.titre'), 'pat.ferme.compte'); return; }
    await chargerTextesConsentement();
    if (jeton !== ctx.jeton()) return;
    formulaireCreation(ctx);
    return;
  }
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
  const sanctionne = c.etat === 'clos' || c.etat === 'suspendu';
  const resSuspendues = c.etat === 'actif' && c.reservationsSuspenduesJusquau;   // le compte reste ouvert ; seules les ordonnances pour réservation sont suspendues
  const etatBloc = c.etat === 'actif' ? null
    : h('p', { class: sanctionne ? 'bandeau-erreur' : 'bandeau', role: 'status' },
      c.etat === 'clos' ? t('pat.compte.clos', { date: c.bloqueJusquau ? fmtDate(c.bloqueJusquau) : '—' }) : t('pat.compte.suspendu'));
  ctx.monter(t('pat.compte.titre'),
    titre(t('pat.compte.titre')),
    bandeauSimulation(),
    h('div', { class: 'panneau' },
      h('p', null, t('pat.compte.bonjour', { prenom: c.prenom })),
      etatBloc,
      resSuspendues ? h('p', { class: 'bandeau-erreur', role: 'status' }, t('pat.compte.reservations_suspendues', { date: fmtDate(c.reservationsSuspenduesJusquau) })) : null,
      h('div', { class: 'actions' },
        c.etat === 'actif' && !resSuspendues ? h('a', { class: 'btn btn-principal', href: '#/ordonnance' }, t('pat.compte.envoyer')) : null,
        h('a', { class: 'btn', href: '#/suivi' }, t('pat.compte.mes_ordonnances')))),
    blocMessages(c.messages, 20),
    sanctionne ? blocRecours(ctx, c) : null,
    h('div', { class: 'panneau' },
      h('p', { class: 'detail' }, t('pat.compte.supprimer_aide')),
      sanctionne ? h('p', { class: 'detail' }, t('pat.compte.supprimer_impossible')) : bouton(t('pat.compte.supprimer'), () => { confirmation.hidden = false; confirmation.querySelector('button')?.focus(); }),
      confirmation,
      message),
    PATIENT.simule ? h('p', null, h('a', { href: '#/simulation' }, t('pat.simule_lien'))) : null);
  confirmation.append(bouton(t('pat.compte.supprimer_oui'), supprimer, 'btn btn-principal'), bouton(t('pat.annuler'), () => { confirmation.hidden = true; }));
}

// ---- recours (un par décision ; réponse de l'éditeur en 7 jours)

function blocRecours(ctx, c) {
  const decision = c.etat === 'suspendu' ? 'suspension' : 'cloture';
  const corps = h('div', { class: 'pat-recours' }, ctx.chargement());
  const section = h('section', { class: 'panneau', 'aria-labelledby': 'pat-recours-t' }, h('h2', { id: 'pat-recours-t' }, t('pat.recours.titre')), corps);

  const dessiner = (liste) => {
    const ouvert = liste.some((r) => r.decision === decision && r.etat === 'ouvert');
    const texte = h('textarea', { id: 'pat-recours-texte', name: 'texte', rows: '4', maxlength: '500', 'aria-describedby': 'pat-recours-aide' });
    const annonce = zoneAnnonce();
    const envoyer = h('button', { type: 'submit', class: 'btn btn-principal' }, t('pat.recours.envoyer'));
    const surEnvoi = async (ev) => {
      ev.preventDefault();
      annonce.textContent = '';
      envoyer.disabled = true;
      try {
        await (await patient()).deposerRecours({ decision, texte: texte.value.trim() });
        dessiner(await (await patient()).recours());   // le texte n'est vidé qu'en cas de réussite
        corps.querySelector('.pat-recours-liste')?.focus();
      } catch (e) {
        annonce.textContent = erreurTexte(e, ctx);   // saisie gardée
        envoyer.disabled = false;
      }
    };
    corps.replaceChildren(...[
      h('p', { class: 'detail' }, t(decision === 'suspension' ? 'pat.recours.aide_suspension' : 'pat.recours.aide_cloture')),
      liste.length === 0 ? null : h('ul', { class: 'pat-messages pat-recours-liste', tabindex: '-1', 'aria-label': t('pat.recours.liste') }, liste.map((r) => h('li', { class: `pat-message pat-message-${r.etat === 'accepte' ? 'info' : r.etat === 'refuse' ? 'attention' : 'info'}` },
        h('p', null, h('strong', null, t('pat.recours.etat.' + r.etat))),
        r.reponse ? h('p', { dir: 'auto' }, r.reponse) : null,
        h('p', { class: 'detail' }, r.etat === 'ouvert' ? t('pat.recours.delai', { date: fmtDateHeure(r.creeLe) }) : fmtDateHeure(r.reponduLe ?? r.creeLe))))),
      ouvert ? null : h('form', { novalidate: true, onsubmit: surEnvoi, class: 'pat-recours-form' },
        h('div', { class: 'champ' },
          h('label', { for: 'pat-recours-texte' }, t('pat.recours.texte')), texte,
          h('p', { class: 'detail', id: 'pat-recours-aide' }, t('pat.recours.texte_aide'))),
        annonce,
        h('div', { class: 'actions' }, envoyer))].filter(Boolean));
  };
  (async () => {
    try { dessiner(await (await patient()).recours()); }
    catch (e) { corps.replaceChildren(messageErreurBloc(erreurTexte(e, ctx))); }
  })();
  return section;
}

// ---- textes des consentements (2026-12-13) : le texte montré est celui du service, son empreinte SHA-256 est renvoyée avec le consentement

let textesServis = null;
/** Charge une fois les textes servis par le service (à appeler avant de monter un écran de consentement). */
async function chargerTextesConsentement() {
  if (textesServis) return;
  try { textesServis = (await (await patient()).textesConsentement())?.textes ?? []; } catch { textesServis = null; }
}
/** { texte, consentement: { type, version, langue, empreinte } } dans la langue de l'écran ; sans texte servi, celui de l'application (identique, sans empreinte). */
function texteConsentement(type, cle) {
  const l = langue();
  const servi = (textesServis ?? []).find((x) => x.type === type && x.langue === l && x.version === VERSIONS[type]);
  return servi
    ? { texte: servi.texte, consentement: { type, version: servi.version, langue: l, empreinte: servi.empreinte } }
    : { texte: t(cle), consentement: { type, version: VERSIONS[type], langue: l } };
}

// ---- création

function formulaireCreation(ctx) {
  const lu = texteConsentement('compte', 'pat.creer.consentement');
  const tel = h('input', { type: 'tel', id: 'pat-tel', name: 'tel', inputmode: 'tel', autocomplete: 'tel', dir: 'ltr', 'aria-describedby': 'pat-tel-aide', required: true });
  const prenom = h('input', { type: 'text', id: 'pat-prenom', name: 'prenom', autocomplete: 'given-name', maxlength: '40', required: true });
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
      const nom = prenom.value.trim().replace(/\s+/g, ' ');
      await (await patient()).creerCompte({ telephone: numero, prenom: nom, langue: langue(), versionConditions: lu.consentement.version, empreinteConditions: lu.consentement.empreinte });
      await ecranActivation(ctx, { prenom: nom });   // même écran pour un nouveau compte et pour un numéro déjà inscrit : le service ne les distingue pas
    } catch (e) {
      erreurs.replaceChildren(messageErreurBloc(erreurTexte(e, ctx)));   // saisie gardée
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
      h('label', { class: 'case', for: 'pat-consent-compte' }, consent, h('span', null, lu.texte)),
      h('p', { class: 'detail' }, h('a', { href: '#/confidentialite' }, t('pied.confidentialite'))),
      erreurs,
      h('div', { class: 'actions' }, envoyer)),
    h('p', { class: 'detail' }, t('provisoire')));
}

// ---- activation (QR montré au comptoir ; la durée vient du service, jamais écrite en dur)

async function ecranActivation(ctx, c) {
  const jeton = ctx.jeton();
  const api = await patient();
  const corps = h('div', { class: 'panneau pat-activation' });
  const minuteur = h('p', { class: 'pat-compteur', role: 'timer' });
  const annonce = zoneAnnonce();
  let activation = null;   // { qr, expireLe } ; null = expiré, ou plus connu de cet appareil (le service ne rend pas le QR deux fois)
  let fini = false;
  let boucle = null;
  let ambigu = false;   // le service répond 401 au suivi : on ne sait pas si le compte existe (message neutre, pas de promesse de mise à jour)

  const actif = () => !fini && jeton === ctx.jeton() && corps.isConnected;
  const valide = () => activation && Date.parse(activation.expireLe) > Date.now();

  const dessiner = () => {
    clearInterval(boucle);
    // replaceChildren écrit « null » pour un enfant absent (essai réel du 2026-12-05) : on ne garde que les nœuds présents
    corps.replaceChildren(...[
      valide() ? h('div', { class: 'pat-qr-cadre' }, qrCanvas(activation.qr, t('pat.act.qr_etiquette'))) : h('p', { class: 'bandeau-attention', role: 'status' }, t('pat.act.expire')),
      // Code en clair pour un comptoir sans lecteur de QR (2026-12-05) : groupes de 4, le poste ignore les espaces
      valide() ? h('p', { class: 'pat-code-texte' }, h('span', { class: 'detail' }, t('pat.act.code_texte')), h('br'),
        h('code', { translate: 'no' }, activation.qr.replace(/^QARIB-ACT:/, '').replace(/(.{4})(?=.)/g, '$1 '))) : null,
      valide() ? minuteur : bouton(t('pat.act.nouveau'), renouveler, 'btn btn-principal'),
      h('ol', { class: 'pat-pas' }, ['pat.act.pas1', 'pat.act.pas2'].concat(ambigu ? [] : ['pat.act.pas3']).map((k) => h('li', null, t(k)))),
      ambigu ? h('p', { class: 'bandeau', role: 'status' }, t('pat.act.neutre')) : null,
      PATIENT.simule ? bouton(t('pat.act.simuler'), async () => { await (await simulation()).activerAuComptoir(); await verifier(); }, 'btn') : null,
      annonce].filter(Boolean));
    if (valide()) {
      tic();
      boucle = setInterval(() => {
        if (!actif()) { clearInterval(boucle); return; }
        if (!valide()) { clearInterval(boucle); dessiner(); annonce.textContent = t('pat.act.expire'); return; }
        tic();
      }, 1000);
    }
  };
  const tic = () => { minuteur.textContent = t('pat.act.reste', { duree: duree(Date.parse(activation.expireLe) - Date.now()) }); };
  const renouveler = async () => {
    try { const r = await api.renouvelerActivation(); activation = r.activation; dessiner(); }
    catch (e) {
      if (e instanceof ErreurApi && e.code === 'deja_active') { ctx.router(); return; }
      annonce.textContent = erreurTexte(e, ctx);
    }
  };
  const reussi = () => {
    fini = true;
    clearInterval(boucle);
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
      if (r.etat === 'inconnu') return;   // 401 : rien à dire de plus
      if (r.etat !== 'a_activer') { ctx.router(); return; }
      if (r.activation && !valide()) { activation = r.activation; dessiner(); }
    } catch { /* connexion perdue : on réessaie au prochain passage */ }
  };

  try {
    const r = await api.activation();
    if (jeton !== ctx.jeton()) return;
    if (r.etat !== 'a_activer' && r.etat !== 'inconnu') { ctx.router(); return; }
    activation = r.activation;
    ambigu = r.etat === 'inconnu';
  } catch (e) { ctx.monter(t('pat.compte.titre'), titre(t('pat.act.titre')), blocErreur(ctx, e, ctx.router)); return; }
  ctx.monter(t('pat.act.titre'), titre(t('pat.act.titre')), bandeauSimulation(),
    h('p', { class: 'sous-titre' }, t('pat.act.intro', { prenom: c.prenom })), corps);
  dessiner();
  const sondage = setInterval(() => { if (!actif()) clearInterval(sondage); else verifier(); }, SONDAGE_ACTIVATION_MS);
}

// ---------------------------------------------------------------- envoi d'une ordonnance (4 étapes)

async function vueOrdonnance(ctx) {
  const jeton = ctx.jeton();
  ctx.monter(t('pat.env.titre'), titre(t('pat.env.titre')), ctx.chargement());
  let c;
  try { c = await (await patient()).moi(); } catch (e) { if (jeton === ctx.jeton()) ctx.monter(t('pat.env.titre'), titre(t('pat.env.titre')), blocErreur(ctx, e, ctx.router)); return; }
  if (jeton !== ctx.jeton()) return;
  if (!c || c.etat === 'a_activer') { location.hash = '#/compte'; return; }
  if (c.etat !== 'actif' || c.reservationsSuspenduesJusquau) { resumeCompte(ctx, c); return; }
  // Interrupteur coupé au central (2026-12-08) : pas de nouvel envoi ; le suivi des demandes reste ouvert
  if (envoi.etape === 1 && !(await envoisOuvertsOuVrai())) { if (jeton === ctx.jeton()) blocEnvoisSuspendus(ctx, t('pat.env.titre'), 'pat.ferme.envoi', true); return; }
  await chargerTextesConsentement();
  if (jeton !== ctx.jeton()) return;
  etapeEnvoi(ctx);
}

/** État de l'interrupteur de l'éditeur ; en cas d'erreur de lecture, vrai : le service refuse lui-même (503 « envois_suspendus »). */
async function envoisOuvertsOuVrai() {
  try { return await (await patient()).envoisOuverts(); } catch { return true; }
}

/** Message « Envoi d'ordonnance indisponible » quand l'éditeur a coupé les envois au central ; lien vers le suivi si le patient a un compte. */
function blocEnvoisSuspendus(ctx, titreEcran, cleTexte, avecSuivi = false) {
  ctx.monter(titreEcran, titre(titreEcran),
    h('p', { class: 'bandeau-attention', role: 'status' }, h('strong', null, t('pat.ferme.titre')), ' ', t(cleTexte)),
    h('div', { class: 'actions' },
      avecSuivi ? h('a', { class: 'btn btn-principal', href: '#/suivi' }, t('pat.suivi.titre')) : null,
      h('a', { class: 'btn', href: '#/' }, t('patient.indisponible_accueil'))));
  focusTitre();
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
      h('p', null, h('strong', null, texteConsentement('avertissement_psychotrope', 'pat.avert.phrase').texte)),
      h('p', null, t('pat.avert.suite'))),
    h('ul', { class: 'liste-simple' }, ['pat.avert.p1', 'pat.avert.p2', 'pat.avert.p3'].map((k) => h('li', null, t(k)))),
    h('label', { class: 'case', for: 'pat-compris' }, case1, h('span', null, h('strong', null, t('pat.avert.compris')))),
    erreur,
    barreNavigation(ctx, {
      suivant: () => {
        if (!case1.checked) { erreur.replaceChildren(messageErreurBloc(t('pat.avert.requis'))); case1.setAttribute('aria-invalid', 'true'); case1.focus(); return; }
        allerA(ctx, 2);
      },
    }),
    h('p', { class: 'detail' }, t('provisoire')));
}

// ---- photos (étape 2 de l'envoi, et renvoi après « illisible »)

/** Bloc de prise de photo : pages dans envoi.pages. barre : nœud de navigation en bas (ou null) ; verifier() est appelé par la barre. */
function blocPhotos(ctx, fabriquerBarre, titreBloc = 'pat.photo.titre') {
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
      erreur.replaceChildren(messageErreurBloc(existe('pat.photo.err.' + e.code) ? t('pat.photo.err.' + e.code) : t('erreur.erreur')));
    } finally { envoi.occupe = false; dessiner(); }
  };
  prendre.addEventListener('change', ajouter);
  choisir.addEventListener('change', ajouter);
  dessiner();

  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-photo-t' },
    h('h2', { id: 'pat-photo-t' }, t(titreBloc)),
    h('ul', { class: 'liste-simple' }, ['pat.photo.c1', 'pat.photo.c2', 'pat.photo.c3'].map((k) => h('li', null, t(k)))),
    h('div', { class: 'actions' }, boutonPrendre, boutonChoisir, prendre, choisir),
    annonce, erreur, liste, total,
    fabriquerBarre ? fabriquerBarre(erreur) : null);
}

function etape2(ctx) {
  return blocPhotos(ctx, (erreur) => barreNavigation(ctx, {
    retour: 1,
    suivant: () => {
      if (envoi.pages.length === 0) { erreur.replaceChildren(messageErreurBloc(t('pat.photo.requise'))); return; }
      allerA(ctx, 3);
    },
  }));
}

// ---- choix d'officines : sélecteur commun (étape 3 de l'envoi et ajout d'une pharmacie au complément)

/**
 * Liste déroulante wilaya (code · nom) puis commune, puis les officines de la commune avec un bouton d'action.
 * opts : libelle(o), libelleAria(o), surChoix(o), desactive(o), surListe(liste) (facultatif : appelé à chaque liste reçue).
 */
function selecteurOfficines(ctx, opts) {
  const zoneResultats = h('div', { class: 'pat-resultats' });
  const erreur = h('div');
  const selWilaya = h('select', { id: 'pat-wilaya' }, h('option', { value: '' }, t('pat.choix.wilaya_ph')));
  const selCommune = h('select', { id: 'pat-commune', disabled: true }, h('option', { value: '' }, t('pat.choix.commune_ph')));
  let r = null;
  let derniers = [];

  const majBoutons = () => {
    for (const b of zoneResultats.querySelectorAll('button[data-id]')) {
      const o = derniers.find((x) => x.id === b.dataset.id);
      b.disabled = !o || opts.desactive(o);
    }
  };
  const afficher = (liste) => {
    derniers = liste;
    opts.surListe?.(liste);
    zoneResultats.replaceChildren(liste.length === 0 ? h('p', { class: 'bandeau', role: 'status' }, t('pat.choix.vide'))
      : h('ul', { class: 'cartes' }, liste.map((o) => h('li', null, h('article', { class: 'officine' },
        h('h3', { dir: 'auto' }, o.nom), h('p', { dir: 'auto' }, o.adresse), h('p', { class: 'lieu' }, lieuOfficine(o)),
        h('div', { class: 'actions' }, bouton(opts.libelle(o), () => { if (!opts.desactive(o)) opts.surChoix(o); }, 'btn btn-principal', { 'data-id': o.id, 'aria-label': opts.libelleAria(o) })))))));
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
      const liste = await (await patient()).officines({ id: c.id, nom: c.nom, nomAr: c.nomAr, wilaya: { code: w.code, nom: w.nom, nomAr: w.nomAr } });
      afficher(liste);
    } catch (e) { zoneResultats.replaceChildren(); erreur.replaceChildren(blocErreur(ctx, e, surCommune)); }
  };
  selWilaya.addEventListener('change', surWilaya);
  selCommune.addEventListener('change', surCommune);
  // Lieux où une officine adhérente reçoit les ordonnances (service patient, 2026-12-05) ; le simulateur garde le référentiel de la vitrine
  const lieux = PATIENT.simule ? ctx.referentiel() : patient().then((p) => p.lieux()).then((l) => {
    const wilayas = new Map(l.wilayas.map((w) => [w.code, w]));
    const communes = l.communes.map((c) => ({ id: c.id, nom: c.nom, nomAr: c.nomAr, wilaya: c.wilaya }));
    return { wilayas, communes, parId: new Map(communes.map((c) => [c.id, c])) };
  });
  lieux.then((ref) => {
    r = ref;
    for (const w of [...ref.wilayas.values()].sort((a, b) => a.code.localeCompare(b.code, 'en', { numeric: true }))) selWilaya.append(h('option', { value: w.code }, texteWilaya(w)));
  }).catch((e) => erreur.replaceChildren(blocErreur(ctx, e, ctx.router)));

  return {
    majBoutons, erreur, zoneResultats,
    champs: [
      h('div', { class: 'champ' }, h('label', { for: 'pat-wilaya' }, t('accueil.wilaya')), selWilaya),
      h('div', { class: 'champ' }, h('label', { for: 'pat-commune' }, t('pat.choix.commune')), selCommune),
    ],
  };
}

/** Officine avec sa clé publique, relue par l'identifiant de sa commune (officine.commune.id, rendu par le suivi comme par GET /officines). */
async function officineAvecCle(ctx, o) {
  const liste = await (await patient()).officines({ id: o.commune.id, nom: o.commune.nom, nomAr: o.commune.nomAr, wilaya: o.wilaya });
  const trouvee = liste.find((x) => x.id === o.id);
  if (!trouvee) throw new ErreurApi('officine_inconnue', 422);
  return trouvee;
}

// ---- étape 3 : choix de 1 à 3 pharmacies, par ordre

function etape3(ctx) {
  const annonce = zoneAnnonce();
  const zoneChoix = h('div');
  const erreurEtape = h('div');

  const estChoisie = (o) => envoi.choix.some((x) => x.id === o.id);
  const selecteur = selecteurOfficines(ctx, {
    libelle: () => t('pat.choix.ajouter'),
    libelleAria: (o) => t('pat.choix.ajouter_nom', { nom: o.nom }),
    desactive: (o) => estChoisie(o) || envoi.choix.length >= CHOIX_MAX,
    surChoix: (o) => { envoi.choix.push(o); annonce.textContent = t('pat.choix.ajoutee', { nom: o.nom, n: envoi.choix.length }); dessinerChoix(); selecteur.majBoutons(); },
    // une officine déjà choisie reprend la clé qu'on vient de lire (la clé d'une officine peut changer)
    surListe: (liste) => { for (const o of liste) { const i = envoi.choix.findIndex((x) => x.id === o.id); if (i >= 0) envoi.choix[i] = o; } },
  });
  const deplacer = (i, sens) => {
    const j = i + sens;
    if (j < 0 || j >= envoi.choix.length) return;
    [envoi.choix[i], envoi.choix[j]] = [envoi.choix[j], envoi.choix[i]];
    annonce.textContent = t('pat.choix.deplacee', { nom: envoi.choix[j].nom, n: j + 1 });
    dessinerChoix();
    document.querySelectorAll('.pat-choisie')[j]?.querySelectorAll('button')[sens < 0 ? 0 : 1]?.focus();
  };
  function dessinerChoix() {
    zoneChoix.replaceChildren(
      h('h3', { id: 'pat-choisies-t' }, t('pat.choix.vos', { n: envoi.choix.length, max: CHOIX_MAX })),
      envoi.choix.length === 0 ? h('p', { class: 'detail' }, t('pat.choix.aucune'))
        : h('ol', { class: 'pat-choisies', 'aria-labelledby': 'pat-choisies-t' }, envoi.choix.map((o, i) => h('li', { class: 'pat-choisie' },
          h('span', { class: 'pat-rang' }, t('pat.choix.rang', { n: i + 1 })),
          h('div', { class: 'pat-choisie-texte' }, h('strong', { dir: 'auto' }, o.nom), h('span', { dir: 'auto' }, o.adresse), lieuOfficine(o)),
          h('div', { class: 'pat-choisie-actions' },
            bouton(t('pat.choix.monter'), () => deplacer(i, -1), 'btn', { 'aria-label': t('pat.choix.monter_nom', { nom: o.nom }), disabled: i === 0 }),
            bouton(t('pat.choix.descendre'), () => deplacer(i, 1), 'btn', { 'aria-label': t('pat.choix.descendre_nom', { nom: o.nom }), disabled: i === envoi.choix.length - 1 }),
            bouton(t('pat.choix.retirer'), () => { envoi.choix.splice(i, 1); annonce.textContent = t('pat.choix.retiree', { nom: o.nom }); dessinerChoix(); selecteur.majBoutons(); }, 'btn', { 'aria-label': t('pat.choix.retirer_nom', { nom: o.nom }) }))))),
      h('p', { class: 'bandeau' }, t('pat.choix.confidentialite')));
  }
  dessinerChoix();

  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-choix-t' },
    h('h2', { id: 'pat-choix-t' }, t('pat.choix.titre')),
    h('p', { class: 'sous-titre' }, t('pat.choix.intro', { max: CHOIX_MAX })),
    zoneChoix,
    selecteur.champs,
    annonce, selecteur.erreur, erreurEtape, selecteur.zoneResultats,
    barreNavigation(ctx, {
      retour: 2,
      suivant: () => {
        if (envoi.choix.length === 0) { erreurEtape.replaceChildren(messageErreurBloc(t('pat.choix.requise'))); return; }
        allerA(ctx, 4);
      },
    }));
}

// ---- étape 4 : récapitulatif, consentement, chiffrement et envoi

/** La clé d'une officine a changé (409 cle_obsolete) : on relit la clé de chaque officine choisie avant de proposer un nouvel envoi. */
async function actualiserCles(ctx) {
  const api = await patient();
  for (let i = 0; i < envoi.choix.length; i++) {
    const o = envoi.choix[i];
    const liste = await api.officines({ id: o.commune.id, nom: o.commune.nom, nomAr: o.commune.nomAr, wilaya: o.wilaya });
    const neuve = liste.find((x) => x.id === o.id);
    if (!neuve) throw new ErreurApi('officine_inconnue', 422);
    envoi.choix[i] = neuve;
  }
}

function etape4(ctx) {
  const luOrdonnance = texteConsentement('ordonnance', 'pat.rec.consentement');
  const consent = h('input', { type: 'checkbox', id: 'pat-consent-ord', checked: envoi.consent, onchange: (ev) => { envoi.consent = ev.target.checked; } });
  const etat = zoneAnnonce();
  const erreur = h('div');
  const boutonEnvoyer = h('button', { type: 'button', class: 'btn btn-principal' }, t('pat.rec.envoyer'));
  const bloquer = (v) => { boutonEnvoyer.disabled = v; consent.disabled = v; };

  boutonEnvoyer.addEventListener('click', async () => {
    erreur.replaceChildren();
    if (!consent.checked) { erreur.replaceChildren(messageErreurBloc(t('pat.rec.consentement_requis'))); consent.setAttribute('aria-invalid', 'true'); consent.focus(); return; }
    bloquer(true);
    let choix = [];
    try {
      const pages = envoi.pages.map((p) => ({ type: p.type, octets: p.octets }));
      for (let i = 0; i < envoi.choix.length; i++) {
        etat.textContent = t('pat.rec.chiffrement', { n: i + 1, total: envoi.choix.length });
        choix.push({ officine: envoi.choix[i], enveloppe: await chiffrerEnveloppe(pages, envoi.choix[i]) });
      }
      etat.textContent = t('pat.rec.envoi');
      const { id } = await (await patient()).envoyerOrdonnance({
        choix, nbPages: pages.length,
        versions: [luOrdonnance.consentement, texteConsentement('avertissement_psychotrope', 'pat.avert.phrase').consentement],
      }, (n, total) => { etat.textContent = t('pat.rec.envoi_n', { n, total }); });
      viderEnvoi();   // photos effacées du téléphone dès l'envoi réussi
      location.hash = '#/suivi/' + encodeURIComponent(id);
    } catch (e) {
      etat.textContent = '';
      const code = e instanceof ErreurApi ? e.code : (e?.code ?? 'erreur');
      if (code === 'cle_obsolete') {
        try { await actualiserCles(ctx); erreur.replaceChildren(h('p', { class: 'bandeau-attention', role: 'alert' }, t('pat.rec.err.cle_actualisee'))); }
        catch { erreur.replaceChildren(messageErreurBloc(t('pat.rec.err.cle_obsolete'))); }
      } else erreur.replaceChildren(messageErreurBloc(code === 'cle_officine_invalide' ? t('pat.rec.err.cle') : erreurTexte(e, ctx)));
      bloquer(false);   // tout est gardé : le patient peut réessayer sans rien ressaisir
    } finally { for (const c of choix) c.enveloppe.fill(0); }
  });

  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-rec-t' },
    h('h2', { id: 'pat-rec-t' }, t('pat.rec.titre')),
    h('p', null, t('pat.rec.pages', { n: envoi.pages.length })),
    h('ol', { class: 'pat-choisies' }, envoi.choix.map((o, i) => h('li', { class: 'pat-choisie' },
      h('span', { class: 'pat-rang' }, t('pat.choix.rang', { n: i + 1 })),
      h('div', { class: 'pat-choisie-texte' }, h('strong', { dir: 'auto' }, o.nom), lieuOfficine(o))))),
    h('p', { class: 'bandeau' }, t('pat.choix.confidentialite')),
    h('label', { class: 'case', for: 'pat-consent-ord' }, consent, h('span', null, luOrdonnance.texte)),
    etat, erreur,
    h('div', { class: 'actions' }, bouton(t('pat.env.precedent'), () => allerA(ctx, 3)), boutonEnvoyer),
    h('p', { class: 'detail' }, t('provisoire')));
}

// ---------------------------------------------------------------- suivi du dossier

const TONS = { reserve: 'ouverte', reserve_partiel: 'ouverte', retire: 'ouverte', refuse_illisible: 'fermee', refuse_motif: 'fermee', refuse_psychotrope: 'fermee', signale: 'fermee' };
const toneEtat = (etat) => TONS[etat] ?? 'inconnu';
const etatBase = (etat) => (etat.startsWith('chez_choix_') ? 'chez_choix' : etat);
/** Réservation annulée par le pharmacien ou échue sans retrait : « annulée : non retirée » (même motif dans les deux cas). */
const nonRetiree = (d) => d.motif === 'non_retiree' && (d.etat === 'annule' || d.etat === 'expire');
const libelleEtat = (d) => { if (nonRetiree(d)) return t('pat.etat.non_retiree'); const base = etatBase(d.etat); return existe('pat.etat.' + base) ? t('pat.etat.' + base, { n: d.choixCourant ?? 1 }) : t('pat.etat.inconnu'); };
/** Un dossier est « en cours » tant que le patient peut encore l'annuler (champ du service ; repli sur la liste des états du contrat). */
const enCours = (d) => (typeof d.annulable === 'boolean' ? d.annulable : ANNULABLES.includes(d.etat));
const termine = (d) => !ANNULABLES.includes(d.etat) && !['reserve', 'reserve_partiel'].includes(d.etat);

function etatDuChoix(d, c) {
  const courant = d.choixCourant ?? 1;
  if (c.ordre < courant) return 'pat.choix.passe';
  if (c.ordre > courant) return 'pat.choix.non_ouvert';
  if (d.etat.startsWith('chez_choix_') || d.etat === 'recu') return 'pat.choix.courant';
  if (['reserve', 'reserve_partiel', 'retire', 'juge_conforme', 'complement_en_proposition', 'complement_en_attente_patient', 'complement_en_confirmation'].includes(d.etat)) return 'pat.choix.reserve';
  if (d.etat === 'annule' || d.etat === 'expire') return 'pat.choix.annule';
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

function carteDossier(d, vu) {
  return h('li', null, h('article', { class: 'officine' },
    h('h2', null, h('a', { href: '#/suivi/' + encodeURIComponent(d.id) }, t('pat.suivi.du', { date: fmtDateHeure(d.creeLe) })), dossierNonLu(d, vu) ? [' ', pastilleNouveau()] : null),
    h('span', { class: `statut statut-${toneEtat(d.etat)}` }, libelleEtat(d)),
    d.etat === 'complement_en_attente_patient' ? h('p', { class: 'bandeau-attention', role: 'status' }, t('pat.suivi.action_proposition')) : null,
    d.officineCourante ? h('p', { dir: 'auto' }, d.officineCourante.nom) : null,
    h('div', { class: 'actions' }, h('a', { class: 'btn', href: '#/suivi/' + encodeURIComponent(d.id) }, t('pat.suivi.ouvrir')))));
}

async function vueSuivi(ctx) {
  const jeton = ctx.jeton();
  ctx.monter(t('pat.suivi.titre'), titre(t('pat.suivi.titre')), ctx.chargement());
  let liste; let c;
  try { const api = await patient(); [c, liste] = await Promise.all([api.moi(), api.ordonnances()]); }
  catch (e) { if (jeton === ctx.jeton()) ctx.monter(t('pat.suivi.titre'), titre(t('pat.suivi.titre')), blocErreur(ctx, e, ctx.router)); return; }
  if (jeton !== ctx.jeton()) return;
  if (!c) { location.hash = '#/compte'; return; }
  noterCompte(true);
  const vu = lireVu();
  ctx.monter(t('pat.suivi.titre'), titre(t('pat.suivi.titre')), bandeauSimulation(),
    blocMessages(c.messages, 3),
    liste.length === 0 ? h('p', { class: 'bandeau', role: 'status' }, t('pat.suivi.vide')) : h('ul', { class: 'cartes' }, liste.map((d) => carteDossier(d, vu))),
    h('div', { class: 'actions' }, c.etat === 'actif' ? h('a', { class: 'btn btn-principal', href: '#/ordonnance' }, t('pat.compte.envoyer')) : null, h('a', { class: 'btn', href: '#/compte' }, t('pat.compte.titre'))));
  surveiller(ctx, jeton, async () => (await (await patient()).ordonnances()), liste);
}

/** Réservation chez une officine : rang 1 = code 1 (officine du jugement), rang 2 = code 2 (officine du complément, seulement après sa confirmation). */
function blocReservation(r) {
  return h('article', { class: 'officine' },
    h('h3', { dir: 'auto' }, t(r.rang === 2 ? 'pat.suivi.code2_titre' : 'pat.suivi.code1_titre')),
    h('p', null, h('strong', { dir: 'auto' }, r.officine.nom)), h('p', { dir: 'auto' }, r.officine.adresse), h('p', { class: 'lieu' }, lieuOfficine(r.officine)),
    h('table', { class: 'horaires' }, h('tbody', null, r.lignes.map((l) => h('tr', null,
      // Qarib ne donne JAMAIS de prix (décision du titulaire du 2026-12-13) : produit et quantité seulement
      h('th', { scope: 'row', dir: 'auto' }, l.nom), h('td', null, h('bdi', { class: 'ltr' }, `× ${l.quantite}`)))))),
    h('p', null, h('strong', null, t(r.rang === 2 ? 'pat.suivi.code2' : 'pat.suivi.code')), ' ', h('bdi', { class: 'pat-code ltr' }, r.code)),
    // Le QR de retrait porte le code seul (8 caractères) : le champ de la caisse reconnaît « le code ou le QR » (plan § 7.1). À VÉRIFIER au lot E3 (retrait par code à la caisse).
    h('div', { class: 'pat-qr-cadre' }, qrCanvas(r.code, t('pat.suivi.qr_etiquette'))),
    h('p', { class: 'detail' }, t('pat.suivi.limite', { date: fmtJourHeure(r.limiteLe) })),
    h('p', { class: 'detail' }, t('pat.suivi.sans_engagement')));
}

/** Proposition d'officine pour le complément : accepter ou garder son choix (30 min) ; hors wilaya : accord explicite, à chaque dossier. */
function blocProposition(ctx, d) {
  const p = d.proposition;
  const compteur = h('p', { class: 'pat-compteur', role: 'timer' });
  const annonce = zoneAnnonce();
  const accord = h('input', { type: 'checkbox', id: 'pat-accord-hors', 'aria-describedby': 'pat-accord-aide' });
  const expire = Date.parse(p.expireLe) <= Date.now();
  const boutons = [];
  const repondre = async (accepte) => {
    annonce.textContent = '';
    accord.removeAttribute('aria-invalid');
    if (accepte && p.horsWilaya && !accord.checked) {
      annonce.replaceChildren(champErreur('pat-e-accord', t('pat.prop.accord_requis')));
      accord.setAttribute('aria-invalid', 'true'); accord.focus();
      return;
    }
    for (const b of boutons) b.disabled = true;
    try {
      await (await patient()).repondreProposition(d.id, { accepte, accordHorsWilaya: accepte && p.horsWilaya && accord.checked });
      ctx.router();
    } catch (e) {
      annonce.textContent = erreurTexte(e, ctx);
      if (e instanceof ErreurApi && ['etat_incompatible', 'deja_repondu', 'proposition_expiree'].includes(e.code)) setTimeout(() => { if (annonce.isConnected) ctx.router(); }, 2500);
      else for (const b of boutons) b.disabled = false;
    }
  };
  boutons.push(bouton(t('pat.prop.accepter'), () => repondre(true), 'btn btn-principal'), bouton(t('pat.prop.garder'), () => repondre(false)));
  if (expire) { compteur.textContent = t('pat.delai_passe'); for (const b of boutons) b.disabled = true; }
  else decompte(compteur, p.expireLe, 'pat.prop.reste', () => { for (const b of boutons) b.disabled = true; });
  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-prop-t' },
    h('h2', { id: 'pat-prop-t' }, t('pat.prop.titre')),
    h('p', null, t('pat.prop.intro')),
    h('article', { class: 'officine' }, h('h3', { dir: 'auto' }, p.officine.nom), h('p', { dir: 'auto' }, p.officine.adresse), h('p', { class: 'lieu' }, lieuOfficine(p.officine))),
    p.horsWilaya ? h('div', { class: 'bandeau-attention' },
      h('p', null, t('pat.prop.hors_wilaya', { wilaya: texteWilaya(p.officine.wilaya) })),
      h('label', { class: 'case', for: 'pat-accord-hors' }, accord, h('span', { id: 'pat-accord-aide' }, t('pat.prop.accord', { wilaya: texteWilaya(p.officine.wilaya) })))) : null,
    h('p', { class: 'detail' }, t('pat.prop.garder_aide')),
    compteur, annonce,
    h('div', { class: 'actions' }, boutons));
}

/** Produits non réservés : « à voir au comptoir » ou « manquant partout » (avec la possibilité d'ajouter une pharmacie). */
function blocManquants(d) {
  if (!d.manquants || d.manquants.length === 0) return null;
  const partout = d.manquants.some((m) => m.statut === 'manquant_partout');
  const peutAjouter = partout && !termine(d) && (d.ajouts?.length ?? 0) < AJOUTS_MAX;
  return h('section', { class: 'panneau', 'aria-labelledby': 'pat-manq-t' },
    h('h2', { id: 'pat-manq-t' }, t('pat.manq.titre')),
    h('ul', { class: 'liste-simple' }, d.manquants.map((m) => h('li', null,
      h('span', { dir: 'auto' }, m.nom), ' ', h('bdi', { class: 'ltr' }, `× ${m.quantite}`), ' : ', h('strong', null, t(m.statut === 'manquant_partout' ? 'pat.manq.partout' : 'pat.manq.comptoir'))))),
    h('p', { class: 'detail' }, t(partout ? 'pat.manq.partout_aide' : 'pat.manq.comptoir_aide')),
    d.ajouts?.length > 0 ? h('div', null, h('p', null, h('strong', null, t('pat.manq.ajoutees'))), h('ul', { class: 'liste-simple' }, d.ajouts.map((a) => h('li', null, h('span', { dir: 'auto' }, a.nom), ' · ', lieuOfficine(a))))) : null,
    peutAjouter ? h('div', { class: 'actions' }, h('a', { class: 'btn btn-principal', href: `#/suivi/${encodeURIComponent(d.id)}/ajouter` }, t('pat.manq.ajouter'))) : null,
    partout && !termine(d) && !peutAjouter ? h('p', { class: 'detail' }, t('pat.manq.limite')) : null);
}

/** « Illisible » : renvoi d'une photo à la même pharmacie (2 renvois au plus), sinon « voir au comptoir ». */
function blocIllisible(d) {
  if (d.renvoyable) {
    return h('div', { class: 'panneau' },
      h('p', null, t('pat.renvoi.aide', { n: d.renvoisRestants })),
      h('div', { class: 'actions' }, h('a', { class: 'btn btn-principal', href: `#/suivi/${encodeURIComponent(d.id)}/renvoyer` }, t('pat.renvoi.bouton'))));
  }
  return h('p', { class: 'bandeau-attention', role: 'status' }, t(d.renvoisRestants > 0 ? 'pat.renvoi.deja' : 'pat.renvoi.epuise'));
}

async function vueDossier(ctx, id) {
  const jeton = ctx.jeton();
  ctx.monter(t('pat.suivi.titre'), titre(t('pat.suivi.titre')), ctx.chargement());
  let d; let c;
  try { const api = await patient(); [c, d] = await Promise.all([api.moi(), api.ordonnance(id)]); }
  catch (e) {
    if (jeton !== ctx.jeton()) return;
    // Demande qui n'existe plus (annulée, effacée) : message clair et retour à « Mes ordonnances », jamais « Réessayer » (2026-12-05)
    const absente = e instanceof ErreurApi && (e.statut === 404 || e.code === 'introuvable');
    ctx.monter(t('pat.suivi.titre'), titre(t('pat.suivi.titre')), absente
      ? h('div', { class: 'panneau' }, h('p', { class: 'bandeau', role: 'status' }, t('pat.suivi.introuvable')),
          h('div', { class: 'actions' }, h('a', { class: 'btn btn-principal', href: '#/suivi' }, t('pat.compte.mes_ordonnances'))))
      : blocErreur(ctx, e, ctx.router));
    return;
  }
  if (jeton !== ctx.jeton()) return;
  if (!c) { location.hash = '#/compte'; return; }
  noterCompte(true);
  marquerDossierVu(d);
  const message = zoneAnnonce();
  const confirmation = h('div', { class: 'actions', hidden: true });
  const annuler = async () => { try { await (await patient()).annuler(d.id); ctx.router(); } catch (e) { message.textContent = erreurTexte(e, ctx); } };
  const lieMotif = d.motif && MOTIFS.includes(d.motif) ? d.motif : null;
  const base = etatBase(d.etat);
  const reservations = (d.reservations ?? []).slice().sort((a, b) => a.rang - b.rang);
  const complement = reservations.find((r) => r.rang === 2);
  ctx.monter(t('pat.suivi.titre'),
    titre(t('pat.suivi.du', { date: fmtDateHeure(d.creeLe) })),
    bandeauSimulation(),
    h('div', { class: 'panneau' },
      h('span', { class: `statut statut-${toneEtat(d.etat)}` }, libelleEtat(d)),
      existe('pat.aide.' + base) && !nonRetiree(d) ? h('p', { class: 'detail' }, t('pat.aide.' + base)) : null,
      lieMotif ? h('p', { class: 'bandeau-attention', role: 'status' }, t('pat.msg.refus.' + lieMotif)) : null,
      nonRetiree(d) ? h('p', { class: 'bandeau-attention', role: 'status' }, t('pat.msg.non_retiree')) : null,
      d.etat === 'refuse_illisible' ? blocIllisible(d) : null,
      d.etat === 'sans_reponse' ? h('div', null, h('p', { class: 'bandeau-attention', role: 'status' }, t('pat.sans_reponse.aide')),
        c.etat === 'actif' ? h('div', { class: 'actions' }, h('a', { class: 'btn btn-principal', href: '#/ordonnance' }, t('pat.sans_reponse.renvoyer'))) : null) : null,
      (d.etat === 'reserve' || d.etat === 'reserve_partiel') && reservations.length > 0 ? h('p', { class: 'bandeau', role: 'status' }, t('pat.suivi.reserve_aide')) : null,
      complement ? h('p', { class: 'bandeau', role: 'status' }, t('pat.suivi.complement_confirme', { nom: complement.officine.nom })) : null),
    d.etat === 'complement_en_attente_patient' && d.proposition && !d.proposition.repondue ? blocProposition(ctx, d) : null,
    reservations.length > 0 && d.etat !== 'annule' ? h('section', { class: 'panneau', 'aria-labelledby': 'pat-res-t' }, h('h2', { id: 'pat-res-t' }, t('pat.suivi.reservations')), reservations.map(blocReservation)) : null,
    d.etat !== 'annule' ? blocManquants(d) : null,   // demande annulée (2026-12-05) : ni code de retrait, ni QR, ni recherche des manquants
    h('section', { class: 'panneau', 'aria-labelledby': 'pat-chrono-t' },
      h('h2', { id: 'pat-chrono-t' }, t('pat.suivi.choix')),
      h('ol', { class: 'pat-choisies' }, d.choix.map((ch) => h('li', { class: 'pat-choisie', 'aria-current': ch.ordre === (d.choixCourant ?? 1) && enCours(d) ? 'step' : null },
        h('span', { class: 'pat-rang' }, t('pat.choix.rang', { n: ch.ordre })),
        h('div', { class: 'pat-choisie-texte' }, h('strong', { dir: 'auto' }, ch.officine.nom), h('span', { dir: 'auto' }, ch.officine.adresse), lieuOfficine(ch.officine), h('span', { class: 'detail' }, t(etatDuChoix(d, ch)))))))),
    d.annulable ? h('div', { class: 'panneau' },
      bouton(t('pat.suivi.annuler'), () => { confirmation.hidden = false; confirmation.querySelector('button')?.focus(); }),
      confirmation, h('p', { class: 'detail' }, t('pat.suivi.annuler_aide')), message) : null,
    h('div', { class: 'actions' }, h('a', { class: 'btn', href: '#/suivi' }, t('retour'))));
  confirmation.append(bouton(t('pat.suivi.annuler_oui'), annuler, 'btn btn-principal'), bouton(t('pat.annuler'), () => { confirmation.hidden = true; }));
  if (!['retire', 'expire', 'annule', 'refuse_illisible', 'refuse_motif', 'refuse_psychotrope', 'signale', 'sans_reponse'].includes(d.etat)) surveiller(ctx, jeton, async () => (await patient()).ordonnance(d.id), d);
}

// ---------------------------------------------------------------- renvoi d'une photo après « illisible »

async function vueRenvoi(ctx, id) {
  const jeton = ctx.jeton();
  ctx.monter(t('pat.renvoi.titre'), titre(t('pat.renvoi.titre')), ctx.chargement());
  let d; let c;
  try { const api = await patient(); [c, d] = await Promise.all([api.moi(), api.ordonnance(id)]); }
  catch (e) { if (jeton === ctx.jeton()) ctx.monter(t('pat.renvoi.titre'), titre(t('pat.renvoi.titre')), blocErreur(ctx, e, ctx.router)); return; }
  if (jeton !== ctx.jeton()) return;
  if (!c) { location.hash = '#/compte'; return; }
  if (c.etat !== 'actif' || !d.renvoyable) { location.hash = '#/suivi/' + encodeURIComponent(id); return; }
  viderEnvoi();
  const officine = (d.choix.find((x) => x.ordre === (d.choixCourant ?? 1)) ?? d.choix[0]).officine;
  const consent = h('input', { type: 'checkbox', id: 'pat-consent-renvoi' });
  const etat = zoneAnnonce();
  const erreur = h('div');
  const boutonEnvoyer = h('button', { type: 'button', class: 'btn btn-principal' }, t('pat.renvoi.envoyer'));
  const bloquer = (v) => { boutonEnvoyer.disabled = v; consent.disabled = v; };

  boutonEnvoyer.addEventListener('click', async () => {
    erreur.replaceChildren();
    consent.removeAttribute('aria-invalid');
    if (envoi.pages.length === 0) { erreur.replaceChildren(messageErreurBloc(t('pat.photo.requise'))); return; }
    if (!consent.checked) { erreur.replaceChildren(messageErreurBloc(t('pat.renvoi.consentement_requis'))); consent.setAttribute('aria-invalid', 'true'); consent.focus(); return; }
    bloquer(true);
    let enveloppe = null;
    try {
      etat.textContent = t('pat.rec.chiffrement', { n: 1, total: 1 });
      const cible = await officineAvecCle(ctx, officine);
      enveloppe = await chiffrerEnveloppe(envoi.pages.map((p) => ({ type: p.type, octets: p.octets })), cible);
      etat.textContent = t('pat.rec.envoi');
      const { id: nouveau } = await (await patient()).renvoyer(id, { officine: cible, enveloppe, nbPages: envoi.pages.length });
      viderEnvoi();
      location.hash = '#/suivi/' + encodeURIComponent(nouveau);
    } catch (e) {
      etat.textContent = '';
      const code = e instanceof ErreurApi ? e.code : (e?.code ?? 'erreur');
      erreur.replaceChildren(messageErreurBloc(code === 'cle_officine_invalide' ? t('pat.rec.err.cle') : erreurTexte(e, ctx)));
      bloquer(false);   // les photos sont gardées : le patient peut réessayer sans les reprendre
    } finally { enveloppe?.fill(0); }
  });

  ctx.monter(t('pat.renvoi.titre'), titre(t('pat.renvoi.titre')), bandeauSimulation(),
    h('section', { class: 'panneau', 'aria-labelledby': 'pat-renvoi-t' },
      h('h2', { id: 'pat-renvoi-t' }, t('pat.renvoi.pour')),
      h('article', { class: 'officine' }, h('h3', { dir: 'auto' }, officine.nom), h('p', { dir: 'auto' }, officine.adresse), h('p', { class: 'lieu' }, lieuOfficine(officine))),
      h('p', { class: 'bandeau' }, t('pat.renvoi.reste', { n: d.renvoisRestants })),
      h('p', { class: 'detail' }, t('pat.renvoi.non_compte'))),
    blocPhotos(ctx, null, 'pat.renvoi.photo'),
    h('div', { class: 'panneau' },
      h('label', { class: 'case', for: 'pat-consent-renvoi' }, consent, h('span', null, t('pat.renvoi.consentement'))),
      etat, erreur,
      h('div', { class: 'actions' }, h('a', { class: 'btn', href: '#/suivi/' + encodeURIComponent(id) }, t('pat.annuler')), boutonEnvoyer)));
  focusTitre();
}

// ---------------------------------------------------------------- ajout d'une pharmacie après « manquant partout »

async function vueAjout(ctx, id) {
  const jeton = ctx.jeton();
  ctx.monter(t('pat.manq.ajouter'), titre(t('pat.manq.ajouter')), ctx.chargement());
  let d; let c;
  try { const api = await patient(); [c, d] = await Promise.all([api.moi(), api.ordonnance(id)]); }
  catch (e) { if (jeton === ctx.jeton()) ctx.monter(t('pat.manq.ajouter'), titre(t('pat.manq.ajouter')), blocErreur(ctx, e, ctx.router)); return; }
  if (jeton !== ctx.jeton()) return;
  if (!c) { location.hash = '#/compte'; return; }
  if (c.etat !== 'actif' || termine(d) || !d.manquants.some((m) => m.statut === 'manquant_partout') || (d.ajouts?.length ?? 0) >= AJOUTS_MAX) { location.hash = '#/suivi/' + encodeURIComponent(id); return; }
  const annonce = zoneAnnonce();
  const exclues = new Set([...d.choix.map((x) => x.officine.id), ...(d.ajouts ?? []).map((a) => a.id)]);
  let occupe = false;
  const selecteur = selecteurOfficines(ctx, {
    libelle: () => t('pat.manq.ajouter_bouton'),
    libelleAria: (o) => t('pat.manq.ajouter_nom', { nom: o.nom }),
    desactive: (o) => occupe || exclues.has(o.id),
    surChoix: async (o) => {
      occupe = true; selecteur.majBoutons();
      annonce.textContent = '';
      try { await (await patient()).ajouterOfficine(id, o.id); location.hash = '#/suivi/' + encodeURIComponent(id); }
      catch (e) { annonce.textContent = erreurTexte(e, ctx); occupe = false; selecteur.majBoutons(); }
    },
  });
  ctx.monter(t('pat.manq.ajouter'), titre(t('pat.manq.ajouter')), bandeauSimulation(),
    h('section', { class: 'panneau', 'aria-labelledby': 'pat-ajout-t' },
      h('h2', { id: 'pat-ajout-t' }, t('pat.manq.ajouter_titre')),
      h('p', { class: 'sous-titre' }, t('pat.manq.ajouter_intro')),
      h('p', { class: 'bandeau' }, t('pat.manq.ajouter_sans_photo')),
      selecteur.champs, annonce, selecteur.erreur, selecteur.zoneResultats,
      h('div', { class: 'actions' }, h('a', { class: 'btn', href: '#/suivi/' + encodeURIComponent(id) }, t('pat.annuler')))));
  focusTitre();
}

// ---------------------------------------------------------------- écran de simulation (essais seulement, jamais en mode réel)

async function vueSimulation(ctx) {
  const sim = await simulation();
  if (!sim) { ctx.monter('', titre(t('accueil.titre')), ctx.blocErreur(new ErreurApi('introuvable', 404))); return; }
  const e = sim.etat();
  const action = (libelle, f) => bouton(libelle, async () => { await f(); ctx.router(); });
  const reponse = (libelle, type) => action(libelle, () => sim.repondre(type));
  const suite = (libelle, type) => action(libelle, () => sim.avancerComplement(type));
  const refus30 = e.refus.length;
  ctx.monter('Simulation',
    titre('Simulation du service patient'),
    h('p', { class: 'bandeau-attention', role: 'note' }, 'Écran d\'essai : actif seulement tant que le service patient est simulé (config.js). Rien n\'est envoyé. Textes volontairement non traduits.'),
    h('div', { class: 'panneau' },
      h('p', null, `Compte : ${e.compte ? `${e.compte.prenom} · ${e.compte.etat}` : 'aucun'} · refus comptés (30 j) : ${refus30} · non retirées (30 j) : ${(e.nonRetirees ?? []).length} · dossiers : ${e.dossiers.length}`),
      e.dernierEnvoi ? h('p', { class: 'detail' }, `Dernier envoi ${e.dernierEnvoi.id} : ${e.dernierEnvoi.verifiees}/${e.dernierEnvoi.sur} enveloppes rouvertes avec la clé privée d'essai ; tailles ${e.dernierEnvoi.enveloppes.join(', ')} octets.`) : null,
      h('div', { class: 'actions' }, action('Activer au comptoir', () => sim.activerAuComptoir()), action('Lever la suspension', () => sim.leverSuspension()), action('Produits retirés au comptoir', () => sim.retirer()), action('Tout réinitialiser', () => sim.reinitialiser()))),
    h('div', { class: 'panneau' },
      h('h2', null, 'Réponse du pharmacien du choix courant (dernier dossier en cours)'),
      h('div', { class: 'actions' }, reponse('Conforme complet (code 1)', 'conforme'), reponse('Conforme partiel (code 1 + complément)', 'partiel'), reponse('Silence 30 min', 'silence')),
      h('div', { class: 'actions' }, reponse('Illisible (non compté)', 'illisible'), reponse('Expirée', 'expiree'), reponse('Incomplète', 'incomplete')),
      h('div', { class: 'actions' }, reponse('Psychotrope ou sensible', 'psychotrope_sensible'), reponse('Falsification', 'falsification'))),
    h('div', { class: 'panneau' },
      h('h2', null, 'Suite du complément (dernier dossier en cours)'),
      h('div', { class: 'actions' }, suite('Proposer une officine', 'proposer'), suite('Proposer hors wilaya', 'proposer_hors_wilaya'), suite('Patient sans réponse (30 min)', 'delai_patient')),
      h('div', { class: 'actions' }, suite('Complément confirmé (code 2)', 'confirme'), suite('Confirmé + à voir au comptoir', 'confirme_partiel'), suite('Manquant partout', 'manquant_partout'))),
    h('div', { class: 'panneau' },
      h('h2', null, 'Réservation non retirée (dernier dossier réservé)'),
      h('div', { class: 'actions' }, action('Annulée par le pharmacien (patient non venu)', () => sim.nonRetiree('annulee')), action('Échue sans retrait', () => sim.nonRetiree('echue')), action('Lever la suspension des réservations', () => sim.leverReservationsSuspendues()))),
    h('div', { class: 'panneau' },
      h('h2', null, 'Recours (éditeur)'),
      h('div', { class: 'actions' }, action('Accepter le recours', () => sim.repondreRecours(true)), action('Refuser le recours', () => sim.repondreRecours(false)))),
    h('div', { class: 'actions' }, h('a', { class: 'btn', href: '#/compte' }, t('pat.compte.titre')), h('a', { class: 'btn', href: '#/suivi' }, t('pat.suivi.titre'))));
}

// ---------------------------------------------------------------- routes

/** Onglet ajouté à la navigation quand la fonction est active. */
export const CHEMINS = ['/compte', '/ordonnance', '/suivi', '/simulation'];
const ID = '[A-Za-z0-9_-]{1,40}';
export const estRoutePatient = (chemin) => CHEMINS.includes(chemin) || new RegExp(`^/suivi/${ID}(/renvoyer|/ajouter)?$`).test(chemin);

/** Retourne vrai si la route est celle du patient et a été traitée. */
export async function vue(chemin, ctx) {
  const m = new RegExp(`^/suivi/(${ID})/(renvoyer|ajouter)$`).exec(chemin);
  if (chemin === '/compte') await vueCompte(ctx);
  else if (chemin === '/ordonnance') await vueOrdonnance(ctx);
  else if (chemin === '/suivi') await vueSuivi(ctx);
  else if (m) await (m[2] === 'renvoyer' ? vueRenvoi : vueAjout)(ctx, decodeURIComponent(m[1]));
  else if (chemin.startsWith('/suivi/')) await vueDossier(ctx, decodeURIComponent(chemin.slice('/suivi/'.length)));
  else if (chemin === '/simulation' && PATIENT.simule) await vueSimulation(ctx);
  else return false;
  return true;
}
