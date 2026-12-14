// SERVICE PATIENT SIMULÉ. Ce module répond à la place du service patient (src/Pharma.Patient), sur ce téléphone seulement : rien n'est envoyé à un serveur.
// Il suit le contrat réel (docs/taches/2026-12-01-application-patient/contrat-api-ordonnance.md) : mêmes champs, mêmes états de dossier
// (EtatsDossierV1), mêmes codes d'erreur, mêmes règles (3 ordonnances en cours, 2 renvois, accord hors wilaya, un recours par décision…).
// L'état de la simulation (compte d'essai, dossiers d'essai, messages) est gardé dans localStorage sous « qarib.sim.v2 » ;
// les photos ne sont JAMAIS gardées : seules leurs tailles. Les officines d'essai ont de vraies clés ECDH P-256 créées en mémoire à chaque chargement :
// l'enveloppe envoyée est rouverte ici pour prouver que le chiffrement de la PWA est lisible par le détenteur de la clé privée.
// Mêmes signatures que api-patient.js (couche réelle) : le commutateur est PATIENT.simule dans config.js.

import { ErreurApi } from './api.js';
import { COURBE, ouvrirEnveloppe, versBase64Url } from './chiffrement.js';

const CLE = 'qarib.sim.v2';
const MINUTE = 60 * 1000;
const JOUR = 24 * 60 * MINUTE;
const ACTIVATION_MS = 48 * 60 * MINUTE;             // le service garde le code 48 h par défaut (Patient:Activation:ValiditeHeures)
const PROPOSITION_MS = 30 * MINUTE;                 // Q8 : le patient répond en 30 min, sinon son choix est gardé
const PERIODE_REFUS_MS = 30 * JOUR;                 // T14 : 30 jours (réglable au central)
const SEUIL_RAPPEL = 3;                             // T14 : rappel au 3e refus compté, dernier avertissement au 4e, clôture au 5e
const SEUIL_DERNIER = 4;
const SEUIL_CLOTURE = 5;
const BLOCAGE_CLOTURE_MS = 365 * JOUR;              // T14 : numéro bloqué 1 an
const SEUIL_NR_RAPPEL = 3;                         // réservations non retirées (central, script 096) : rappel au 3e en 30 jours, suspension des réservations au 5e
const SEUIL_NR_SUSPENSION = 5;
const SUSPENSION_NR_MS = 30 * JOUR;                 // 30 jours par défaut, réglables au central
const RENVOIS_MAX = 2;                              // Q5
const ACTIVES_MAX = 3;                              // limite du service : ordonnances non terminées en même temps
const AJOUTS_MAX = 3;
const MOTIFS_COMPTES = ['expiree', 'incomplete', 'psychotrope_sensible', 'falsification'];   // « illisible » n'est pas compté
const ANNULABLES = ['recu', 'chez_choix_1', 'chez_choix_2', 'chez_choix_3', 'juge_conforme', 'complement_en_proposition', 'complement_en_attente_patient', 'complement_en_confirmation'];
const TERMINES = ['retire', 'expire', 'annule', 'refuse_illisible', 'refuse_motif', 'refuse_psychotrope', 'signale', 'sans_reponse'];

const vide = () => ({ compte: null, dossiers: [], messages: [], refus: [], nonRetirees: [], recours: [], suite: 1, dernierEnvoi: null });
let etat = charger();
const cles = new Map();       // identifiant d'officine → { privee, publique } (mémoire seulement)
const demandes = new Map();    // numéro → nombre de créations demandées (mémoire seulement)
let fantome = null;           // code remis pour un numéro déjà inscrit (sans effet)
const connues = new Map();    // identifiant d'officine → officine (annuaire d'essai vu pendant cette page)

function charger() {
  try { return { ...vide(), ...JSON.parse(localStorage.getItem(CLE) ?? '{}') }; } catch { return vide(); }
}
const garder = () => { try { localStorage.setItem(CLE, JSON.stringify(etat)); } catch { /* stockage refusé : la simulation vit seulement dans cette page */ } };
const iso = (ms) => new Date(ms).toISOString();
const alea = (n, alphabet = 'ABCDEFGHJKMNPQRSTUVWXYZ23456789') =>
  Array.from(crypto.getRandomValues(new Uint8Array(n)), (o) => alphabet[o % alphabet.length]).join('');
const jeton = (n) => alea(n, 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_');
const attendre = (ms = 150) => new Promise((r) => setTimeout(r, ms));
const idMessage = () => alea(6);

/** Fait vivre le temps : durée de blocage passée. */
function actualiser() {
  const c = etat.compte;
  if (c && c.etat === 'clos' && c.finLe && Date.parse(c.finLe) < Date.now()) { etat.compte = null; garder(); }
}

const refus403 = () => {
  const c = etat.compte;
  if (!c) return new ErreurApi('non_connecte', 401);
  if (c.etat === 'a_activer') return new ErreurApi('compte_non_actif', 403);
  if (c.etat === 'suspendu') return new ErreurApi('compte_suspendu', 403);
  if (c.etat === 'clos') return new ErreurApi('compte_clos', 403);
  // Réservations suspendues : le compte reste ouvert, mais plus d'ordonnance pour réservation jusqu'à la fin (le service rend la date dans l'erreur)
  if (c.reservationsSuspenduesJusquau && Date.parse(c.reservationsSuspenduesJusquau) > Date.now()) {
    const e = new ErreurApi('reservations_suspendues', 403);
    e.finLe = c.reservationsSuspenduesJusquau;
    return e;
  }
  return null;
};

const message = (type, extra = {}) => etat.messages.unshift({ type, motif: null, restant: null, finLe: null, creeLe: iso(Date.now()), texte: '', ...extra });

// ------------------------------------------------------------------ compte

/** Interrupteur de l'éditeur : toujours ouvert dans la simulation. */
export async function envoisOuverts() { await attendre(20); return true; }
/** Simulation : aucun texte servi ; l'écran montre ses propres textes (identiques à ceux du service) et n'envoie aucune empreinte. */
export async function textesConsentement() { await attendre(10); return { textes: [] }; }

export async function moi() {
  await attendre(60);
  actualiser();
  const c = etat.compte;
  if (!c) return null;
  return {
    prenom: c.prenom, langue: c.langue ?? 'fr', etat: c.etat, bloqueJusquau: (c.etat === 'clos' || c.etat === 'suspendu') ? (c.finLe ?? null) : null,
    consentements: [], messages: structuredClone(etat.messages), avertissementAJour: true, ordonnanceAJour: true,
    reservationsSuspenduesJusquau: c.reservationsSuspenduesJusquau && Date.parse(c.reservationsSuspenduesJusquau) > Date.now() ? c.reservationsSuspenduesJusquau : null,
  };
}

const nouvelleActivation = () => ({ code: jeton(22), expireLe: iso(Date.now() + ACTIVATION_MS) });
const vueActivation = (a) => ({ qr: 'QARIB-ACT:' + a.code, expireLe: a.expireLe });

export async function creerCompte({ telephone, prenom, langue }) {
  await attendre();
  actualiser();
  const fin = telephone.slice(-3);
  if (fin === '423') { const e = new ErreurApi('numero_bloque', 423); e.finLe = iso(Date.now() + 200 * JOUR); throw e; }   // numéro d'essai : bloqué
  if (fin === '429') throw new ErreurApi('trop_de_requetes', 429, 60);
  if (fin === '400') throw new ErreurApi('telephone_invalide', 400);
  // 429 dès la 3e demande pour un même numéro (le service limite par numéro)
  demandes.set(telephone, (demandes.get(telephone) ?? 0) + 1);
  if (demandes.get(telephone) >= 3) throw new ErreurApi('trop_de_requetes', 429, 60);
  // Numéro déjà inscrit : 201 de MÊME forme qu'une vraie création, code qui ne sert à rien ; le suivi GET /comptes/activation répond alors 401
  if (fin === '409' || etat.compte) { fantome = nouvelleActivation(); return { etat: 'a_activer', activation: vueActivation(fantome) }; }
  fantome = null;
  etat = { ...vide(), compte: { prenom, langue: langue ?? 'fr', etat: 'a_activer', activation: nouvelleActivation() } };
  garder();
  return { etat: 'a_activer', activation: vueActivation(etat.compte.activation) };
}

export async function activation() {
  await attendre(60);
  const c = etat.compte;
  if (!c || (fantome && c.etat !== 'a_activer')) return { etat: 'inconnu', expireLe: null, activation: fantome ? vueActivation(fantome) : null };   // le service répond 401 : état « inconnu »
  const a = c.etat === 'a_activer' ? c.activation : null;
  return { etat: c.etat, expireLe: a?.expireLe ?? null, activation: a ? vueActivation(a) : null };
}

/** Nouveau QR quand le précédent a expiré ou n'est plus connu de l'onglet. */
export async function renouvelerActivation() {
  await attendre();
  const c = etat.compte;
  if (!c) throw new ErreurApi('non_connecte', 401);
  if (c.etat !== 'a_activer') throw new ErreurApi('deja_active', 409);
  c.activation = nouvelleActivation();
  garder();
  return { etat: c.etat, activation: vueActivation(c.activation) };
}

export async function supprimerCompte() {
  await attendre();
  if (etat.compte && ['suspendu', 'clos'].includes(etat.compte.etat)) throw new ErreurApi('suppression_impossible', 409);
  etat = vide();
  garder();
}

// ------------------------------------------------------------------ officines et envoi

async function clesOfficine(id) {
  if (!cles.has(id)) {
    const paire = await crypto.subtle.generateKey(COURBE, true, ['deriveBits']);
    cles.set(id, { privee: paire.privateKey, publique: new Uint8Array(await crypto.subtle.exportKey('raw', paire.publicKey)) });
  }
  return cles.get(id);
}

/** Officines d'essai de la commune (3). commune : { id, nom, nomAr, wilaya: { code, nom, nomAr } }. */
export async function officines(commune) {
  await attendre();
  const noms = ['Pharmacie d\'essai A', 'Pharmacie d\'essai B', 'Pharmacie d\'essai C'];
  const liste = [];
  for (let k = 0; k < noms.length; k++) {
    const id = `sim-${commune.id}-${k + 1}`;
    const { publique } = await clesOfficine(id);
    const o = {
      id, nom: `${noms[k]} (simulation)`, adresse: `${12 + k * 7} rue d'essai`,
      commune: { id: commune.id, nom: commune.nom, nomAr: commune.nomAr ?? null }, wilaya: { code: commune.wilaya.code, nom: commune.wilaya.nom, nomAr: commune.wilaya.nomAr ?? null },
    };
    connues.set(id, o);
    liste.push({ ...o, clePublique: versBase64Url(publique) });
  }
  return liste;
}

const sansCle = (o) => ({ id: o.id, nom: o.nom, adresse: o.adresse, commune: o.commune, wilaya: o.wilaya });

async function verifierEnveloppe(officine, enveloppe) {
  const k = cles.get(officine.id);
  if (!k) return false;
  try { await ouvrirEnveloppe(enveloppe, k.privee, k.publique); return true; } catch { return false; }
}

const actifs = () => etat.dossiers.filter((d) => !TERMINES.includes(d.etat)).length;

function nouveauDossier({ choix, nbPages, renvoiRang = 0, renvoiDe = null }) {
  const id = crypto.randomUUID();
  etat.dossiers.push({
    id, creeLe: iso(Date.now()), etat: 'chez_choix_1', choixCourant: 1, motif: null, nbPages, renvoiRang, renvoiDe, renvoye: false,
    choix: choix.map((officine, i) => ({ ordre: i + 1, officine: sansCle(officine) })), reservations: [], manquants: [], proposition: null, ajouts: [],
  });
  return id;
}

/** choix : [{ officine, enveloppe }] dans l'ordre du patient. */
export async function envoyerOrdonnance({ choix, nbPages }, progression) {
  actualiser();
  const refus = refus403();
  if (refus) throw refus;
  if (actifs() >= ACTIVES_MAX) throw new ErreurApi('limite_ordonnances', 429);
  let verifiees = 0;
  for (let i = 0; i < choix.length; i++) {
    progression?.(i + 1, choix.length);
    await attendre(120);
    if (await verifierEnveloppe(choix[i].officine, choix[i].enveloppe)) verifiees++;
  }
  const id = nouveauDossier({ choix: choix.map((c) => c.officine), nbPages });
  etat.dernierEnvoi = { id, enveloppes: choix.map((x) => x.enveloppe.length), verifiees, sur: choix.length };
  garder();
  return { id };
}

/** Nouvelle photo après « illisible » : même officine, nouveau dossier lié à l'ancien (2 renvois au plus). */
export async function renvoyer(id, { officine, enveloppe, nbPages }, progression) {
  const refus = refus403();
  if (refus) throw refus;
  const parent = etat.dossiers.find((x) => x.id === id);
  if (!parent) throw new ErreurApi('introuvable', 404);
  if (parent.etat !== 'refuse_illisible') throw new ErreurApi('etat_incompatible', 409);
  if (parent.renvoiRang >= RENVOIS_MAX) throw new ErreurApi('renvois_epuises', 409);
  if (parent.renvoye) throw new ErreurApi('deja_renvoyee', 409);
  if (actifs() >= ACTIVES_MAX) throw new ErreurApi('limite_ordonnances', 429);
  const cible = parent.choix[(parent.choixCourant ?? 1) - 1]?.officine ?? parent.choix[0].officine;
  if (officine.id !== cible.id) throw new ErreurApi('officine_inconnue', 422);
  progression?.(1, 1);
  await attendre(150);
  const ok = await verifierEnveloppe(officine, enveloppe);
  const nouvel = nouveauDossier({ choix: [cible], nbPages, renvoiRang: parent.renvoiRang + 1, renvoiDe: parent.id });
  parent.renvoye = true;
  etat.dernierEnvoi = { id: nouvel, enveloppes: [enveloppe.length], verifiees: ok ? 1 : 0, sur: 1 };
  garder();
  return { id: nouvel };
}

// ------------------------------------------------------------------ suivi

const resume = (d) => ({ id: d.id, creeLe: d.creeLe, etat: d.etat, choixCourant: d.choixCourant, motif: d.motif ?? null, officineCourante: d.choix[(d.choixCourant ?? 1) - 1]?.officine ?? null });

const detail = (d) => ({
  id: d.id, creeLe: d.creeLe, etat: d.etat, choixCourant: d.choixCourant, motif: d.motif, nbPages: d.nbPages,
  renvoisRestants: Math.max(0, RENVOIS_MAX - d.renvoiRang), renvoiDe: d.renvoiDe,
  choix: structuredClone(d.choix), reservations: structuredClone(d.reservations), manquants: structuredClone(d.manquants),
  proposition: d.proposition ? structuredClone(d.proposition) : null, ajouts: structuredClone(d.ajouts),
  annulable: ANNULABLES.includes(d.etat), renvoyable: d.etat === 'refuse_illisible' && d.renvoiRang < RENVOIS_MAX && !d.renvoye,
});

export async function ordonnances() {
  await attendre(60);
  if (!etat.compte) throw new ErreurApi('non_connecte', 401);
  return etat.dossiers.slice().reverse().map(resume);
}

function trouver(id) {
  const d = etat.dossiers.find((x) => x.id === id);
  if (!d) throw new ErreurApi('introuvable', 404);
  return d;
}

export async function ordonnance(id) {
  await attendre(60);
  return detail(trouver(id));
}

export async function annuler(id) {
  await attendre();
  const d = trouver(id);
  if (!ANNULABLES.includes(d.etat)) throw new ErreurApi('etat_incompatible', 409);
  d.etat = 'annule';
  garder();
}

/** Réponse à la proposition d'officine pour le complément : accepter, ou garder son choix. Hors wilaya, accord explicite pour accepter. */
export async function repondreProposition(id, { accepte, accordHorsWilaya }) {
  await attendre();
  const d = trouver(id);
  if (d.etat !== 'complement_en_attente_patient' || !d.proposition) throw new ErreurApi('etat_incompatible', 409);
  if (d.proposition.repondue) throw new ErreurApi('deja_repondu', 409);
  if (Date.parse(d.proposition.expireLe) <= Date.now()) throw new ErreurApi('proposition_expiree', 409);
  if (accepte && d.proposition.horsWilaya && !accordHorsWilaya) throw new ErreurApi('accord_requis', 400);
  d.proposition.repondue = true;
  d.etat = 'complement_en_confirmation';
  garder();
  return { envoye: true };
}

/** Après « manquant partout » : une pharmacie de plus pour le complément (sans photo), 3 au plus. */
export async function ajouterOfficine(id, officineId) {
  await attendre();
  const d = trouver(id);
  if (TERMINES.includes(d.etat) || !d.manquants.some((m) => m.statut === 'manquant_partout')) throw new ErreurApi('etat_incompatible', 409);
  const o = connues.get(officineId);
  if (!o) throw new ErreurApi('officine_inconnue', 422);
  if (d.ajouts.some((a) => a.id === officineId) || d.choix.some((c) => c.officine.id === officineId)) throw new ErreurApi('deja_ajoutee', 409);
  if (d.ajouts.length >= AJOUTS_MAX) throw new ErreurApi('limite_ajouts', 409);
  d.ajouts.push(sansCle(o));
  d.etat = 'complement_en_proposition';
  garder();
  return { envoye: true };
}

// ------------------------------------------------------------------ recours

export async function deposerRecours({ decision, texte }) {
  await attendre();
  const c = etat.compte;
  if (!c) throw new ErreurApi('non_connecte', 401);
  if (!['suspension', 'cloture'].includes(decision) || (texte && texte.length > 500)) throw new ErreurApi('parametres', 400);
  if (c.etat !== (decision === 'suspension' ? 'suspendu' : 'clos')) throw new ErreurApi('etat_incompatible', 409);
  const decisionLe = decision === 'suspension' ? c.suspenduLe : c.closLe;
  if (etat.recours.some((r) => r.decision === decision && r.decisionLe === decisionLe)) throw new ErreurApi('recours_deja_depose', 409);
  const r = { id: crypto.randomUUID(), decision, decisionLe, etat: 'ouvert', reponse: null, creeLe: iso(Date.now()), reponduLe: null };
  etat.recours.push(r);
  garder();
  return structuredClone(r);
}

export async function recours() {
  await attendre(60);
  return structuredClone(etat.recours).reverse();
}

// ------------------------------------------------------------------ pilotage de la simulation (écran « simulation », jamais en mode réel)

const enCours = () => etat.dossiers.slice().reverse().find((x) => !TERMINES.includes(x.etat)) ?? null;
const chezChoix = () => etat.dossiers.slice().reverse().find((x) => x.etat.startsWith('chez_choix_')) ?? null;

const LIGNES = [{ nom: 'Produit d\'essai 1', quantite: 2 }, { nom: 'Produit d\'essai 2', quantite: 1 }];   // jamais de prix (2026-12-13)
const reservation = (officine, rang, lignes) => ({ officine: sansCle(officine), rang, code: alea(8), limiteLe: iso(Date.now() + JOUR), lignes: structuredClone(lignes) });

function autreOfficine(d, horsWilaya) {
  const base = d.choix[0].officine;
  return {
    id: 'sim-autre-' + (horsWilaya ? 'hors' : 'meme'), nom: 'Pharmacie d\'essai D (simulation)', adresse: '5 avenue d\'essai',
    commune: horsWilaya ? { id: 3101, nom: 'Oran', nomAr: 'وهران' } : base.commune,
    wilaya: horsWilaya ? { code: '31', nom: 'Oran', nomAr: 'وهران' } : base.wilaya,
  };
}

export const simulation = {
  etat: () => structuredClone(etat),
  async activerAuComptoir() { if (etat.compte?.etat === 'a_activer') { etat.compte.etat = 'actif'; delete etat.compte.activation; garder(); } },
  async reinitialiser() { etat = vide(); garder(); },
  async leverSuspension() { if (etat.compte?.etat === 'suspendu') { etat.compte.etat = 'actif'; garder(); } },
  /** Le pharmacien du choix courant répond. type : conforme | partiel | illisible | expiree | incomplete | psychotrope_sensible | falsification | silence */
  async repondre(type) {
    const d = chezChoix();
    if (!d) return false;
    const ch = d.choix[d.choixCourant - 1];
    if (type === 'conforme') {
      d.etat = 'reserve';
      d.reservations.push(reservation(ch.officine, 1, LIGNES));
    } else if (type === 'partiel') {
      d.etat = 'complement_en_proposition';   // jugée conforme, une partie réservée au code 1, le complément se cherche
      d.reservations.push(reservation(ch.officine, 1, LIGNES.slice(0, 1)));
    } else if (type === 'silence') {
      if (d.choixCourant < d.choix.length) { d.choixCourant++; d.etat = 'chez_choix_' + d.choixCourant; } else d.etat = 'sans_reponse';
    } else refuser(d, type);
    garder();
    return true;
  },
  /** Suite d'un complément. type : proposer | proposer_hors_wilaya | delai_patient | confirme | confirme_partiel | manquant_partout */
  async avancerComplement(type) {
    const d = enCours();
    if (!d) return false;
    if ((type === 'proposer' || type === 'proposer_hors_wilaya') && d.etat === 'complement_en_proposition') {
      const hors = type === 'proposer_hors_wilaya';
      d.etat = 'complement_en_attente_patient';
      d.proposition = { officine: sansCle(autreOfficine(d, hors)), horsWilaya: hors, expireLe: iso(Date.now() + PROPOSITION_MS), origine: 'pharmacien', repondue: false };
    } else if (type === 'delai_patient' && d.etat === 'complement_en_attente_patient') {
      d.proposition.repondue = true;   // sans réponse du patient dans les 30 min : son choix est gardé (cascade normale)
      d.etat = 'complement_en_confirmation';
    } else if ((type === 'confirme' || type === 'confirme_partiel') && ['complement_en_confirmation', 'complement_en_proposition'].includes(d.etat)) {
      const o = d.proposition?.officine ?? sansCle(autreOfficine(d, false));
      d.reservations.push(reservation(o, 2, LIGNES.slice(1)));   // le code 2 n'existe qu'après la confirmation de l'officine du complément
      d.proposition = null;
      d.manquants = type === 'confirme_partiel' ? [{ nom: 'Produit d\'essai 3', quantite: 1, statut: 'a_voir_comptoir' }] : [];
      d.etat = type === 'confirme_partiel' ? 'reserve_partiel' : 'reserve';
    } else if (type === 'manquant_partout' && ['complement_en_confirmation', 'complement_en_proposition'].includes(d.etat)) {
      d.proposition = null;
      d.manquants = [{ nom: 'Produit d\'essai 2', quantite: 1, statut: 'manquant_partout' }];
      d.etat = 'reserve_partiel';
    } else return false;
    garder();
    return true;
  },
  /** Le patient retire ses produits au comptoir : toutes les réservations passent à « retirée ». */
  async retirer() {
    let n = 0;
    for (const d of etat.dossiers) if (d.etat === 'reserve' || d.etat === 'reserve_partiel') { d.etat = 'retire'; n++; }
    garder();
    return n > 0;
  },
  /**
   * Réservation non retirée : le pharmacien annule sans encaissement (type « annulee », dossier annulé) ou la réservation arrive à échéance (type « echue », dossier expiré) ;
   * même motif « non_retiree » dans les deux cas. Compteur du central : rappel au 3e en 30 jours, réservations suspendues 30 jours au 5e (le compte reste ouvert).
   */
  async nonRetiree(type) {
    const d = etat.dossiers.slice().reverse().find((x) => x.etat === 'reserve' || x.etat === 'reserve_partiel');
    if (!d || !etat.compte) return false;
    const maintenantMs = Date.now();
    d.etat = type === 'echue' ? 'expire' : 'annule';
    d.motif = 'non_retiree';
    message('non_retiree');
    etat.nonRetirees = [...(etat.nonRetirees ?? []), maintenantMs].filter((m) => maintenantMs - m <= PERIODE_REFUS_MS);
    const n = etat.nonRetirees.length;
    if (n >= SEUIL_NR_SUSPENSION) {
      if (!etat.compte.reservationsSuspenduesJusquau || Date.parse(etat.compte.reservationsSuspenduesJusquau) <= maintenantMs) {
        etat.compte.reservationsSuspenduesJusquau = iso(maintenantMs + SUSPENSION_NR_MS);
        message('reservations_suspendues', { finLe: etat.compte.reservationsSuspenduesJusquau });
      }
    } else if (n >= SEUIL_NR_RAPPEL) message('rappel_non_retiree', { restant: SEUIL_NR_SUSPENSION - n });
    garder();
    return true;
  },
  async leverReservationsSuspendues() { if (etat.compte) { delete etat.compte.reservationsSuspenduesJusquau; etat.nonRetirees = []; garder(); } },
  /** L'éditeur répond au dernier recours ouvert. */
  async repondreRecours(accepte) {
    const r = etat.recours.slice().reverse().find((x) => x.etat === 'ouvert');
    if (!r) return false;
    r.etat = accepte ? 'accepte' : 'refuse';
    r.reponduLe = iso(Date.now());
    r.reponse = accepte ? 'Après examen, votre compte est rétabli.' : 'Après examen, la décision est maintenue.';
    if (accepte && etat.compte) { etat.compte.etat = 'actif'; etat.compte.finLe = null; message('retablissement'); }
    garder();
    return true;
  },
};

function refuser(d, motif) {
  const maintenantMs = Date.now();
  d.motif = motif;
  d.etat = { illisible: 'refuse_illisible', psychotrope_sensible: 'refuse_psychotrope', falsification: 'signale' }[motif] ?? 'refuse_motif';
  message('refus', { motif });
  if (MOTIFS_COMPTES.includes(motif)) {
    etat.refus.push(maintenantMs);
    etat.refus = etat.refus.filter((m) => maintenantMs - m <= PERIODE_REFUS_MS);
    const n = etat.refus.length;
    if (n === SEUIL_RAPPEL) message('rappel', { restant: SEUIL_CLOTURE - n });
    else if (n === SEUIL_DERNIER) message('dernier_avertissement', { restant: SEUIL_CLOTURE - n });
    else if (n >= SEUIL_CLOTURE) {
      etat.compte.etat = 'clos';
      etat.compte.closLe = iso(maintenantMs);
      etat.compte.finLe = iso(maintenantMs + BLOCAGE_CLOTURE_MS);
      message('cloture', { finLe: etat.compte.finLe });
    }
  }
  if (motif === 'falsification') {
    if (etat.compte.etat !== 'clos') { etat.compte.etat = 'suspendu'; etat.compte.suspenduLe = iso(maintenantMs); }
    message('suspension');
    for (const x of etat.dossiers) if (x !== d && ANNULABLES.includes(x.etat)) x.etat = 'annule';   // T13 : ordonnance annulée partout
  }
}
