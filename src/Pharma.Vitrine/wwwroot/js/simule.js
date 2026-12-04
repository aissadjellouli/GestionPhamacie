// SERVICE PATIENT SIMULÉ (lot W1). Le service patient réel (lot Q2) n'existe pas encore : ce module répond à sa place, sur ce téléphone seulement.
// Rien n'est envoyé à un serveur. L'état de la simulation (compte d'essai, dossiers d'essai, messages) est gardé dans localStorage sous « qarib.sim » ;
// les photos ne sont JAMAIS gardées : seules leurs tailles. Les officines d'essai ont de vraies clés ECDH P-256 créées en mémoire à chaque chargement :
// l'enveloppe envoyée est rouverte ici pour prouver que le chiffrement de la PWA est lisible par le détenteur de la clé privée.
// Mêmes signatures que api-patient.js (couche réelle) : le commutateur est PATIENT.simule dans config.js.

import { ErreurApi } from './api.js';
import { COURBE, ouvrirEnveloppe, versBase64Url } from './chiffrement.js';

const CLE = 'qarib.sim';
const MINUTE = 60 * 1000;
const JOUR = 24 * 60 * MINUTE;
const ACTIVATION_MS = 15 * MINUTE;                  // QR d'activation : 15 minutes (plan P1-P2, § 1 et lot W1)
const PERIODE_REFUS_MS = 30 * JOUR;                 // T14 : 30 jours (réglable au central)
const SEUIL_CLOTURE = 5;                            // T14 : clôture au 5e refus compté
const BLOCAGE_CLOTURE_MS = 365 * JOUR;              // T14 : numéro bloqué 1 an
const MOTIFS_COMPTES = ['expiree', 'incomplete', 'psychotrope', 'falsification'];   // « illisible » n'est pas compté

const vide = () => ({ compte: null, dossiers: [], messages: [], refus: [], suite: 1, dernierEnvoi: null });
let etat = charger();
const cles = new Map();   // identifiant d'officine → { privee, publique } (mémoire seulement)

function charger() {
  try { return { ...vide(), ...JSON.parse(localStorage.getItem(CLE) ?? '{}') }; } catch { return vide(); }
}
const garder = () => { try { localStorage.setItem(CLE, JSON.stringify(etat)); } catch { /* stockage refusé : la simulation vit seulement dans cette page */ } };
const maintenant = () => new Date();
const iso = (ms) => new Date(ms).toISOString();
const alea = (n, alphabet = 'ABCDEFGHJKMNPQRSTUVWXYZ23456789') =>
  Array.from(crypto.getRandomValues(new Uint8Array(n)), (o) => alphabet[o % alphabet.length]).join('');
const attendre = (ms = 150) => new Promise((r) => setTimeout(r, ms));

/** Fait vivre le temps : QR expiré, durée de blocage passée. */
function actualiser() {
  const c = etat.compte;
  if (c && c.etat === 'clos' && c.finLe && Date.parse(c.finLe) < Date.now()) { etat.compte = null; garder(); }
}

export async function moi() {
  await attendre(60);
  actualiser();
  const c = etat.compte;
  if (!c) return null;
  return { prenom: c.prenom, etat: c.etat, telephoneFin: c.telephoneFin, finLe: c.finLe ?? null, messages: etat.messages.slice().reverse() };
}

export async function creerCompte({ telephone, prenom }) {
  await attendre();
  actualiser();
  const fin = telephone.slice(-3);
  if (fin === '423') { const e = new ErreurApi('numero_bloque', 423); e.finLe = iso(Date.now() + 200 * JOUR); throw e; }   // numéro d'essai : bloqué
  if (fin === '429') throw new ErreurApi('trop_de_requetes', 429, 60);
  if (fin === '409' || etat.compte) throw new ErreurApi('compte_existant', 409);
  if (fin === '400') throw new ErreurApi('parametres', 400);
  etat = { ...vide(), compte: { prenom, telephoneFin: telephone.slice(-4), etat: 'a_activer', activation: nouvelleActivation() } };
  garder();
  return { etat: 'a_activer', activation: etat.compte.activation };
}

function nouvelleActivation() {
  const jeton = alea(16);
  return { jeton, qr: 'QARIB-ACT:' + jeton, expireLe: iso(Date.now() + ACTIVATION_MS) };   // TODO(Q2) : contenu exact du QR à figer avec le lot du poste (activation)
}

export async function activation() {
  await attendre(60);
  const c = etat.compte;
  if (!c) throw new ErreurApi('introuvable', 404);
  return { etat: c.etat, activation: c.etat === 'a_activer' ? c.activation : null };
}

/** Nouveau QR quand le précédent a expiré. TODO(Q2) : route non prévue dans la table du § 6.1 du plan, hypothèse POST /comptes/activation. */
export async function renouvelerActivation() {
  await attendre();
  const c = etat.compte;
  if (!c || c.etat !== 'a_activer') throw new ErreurApi('conflit', 409);
  c.activation = nouvelleActivation();
  garder();
  return { etat: c.etat, activation: c.activation };
}

export async function supprimerCompte() {
  await attendre();
  etat = vide();
  garder();
}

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
    liste.push({
      id, nom: `${noms[k]} (simulation)`, adresse: `${12 + k * 7} rue d'essai`,
      commune: { nom: commune.nom, nomAr: commune.nomAr ?? null }, wilaya: { code: commune.wilaya.code, nom: commune.wilaya.nom, nomAr: commune.wilaya.nomAr ?? null },
      clePublique: versBase64Url(publique),
    });
  }
  return liste;
}

/** choix : [{ officine, enveloppe: Uint8Array }] dans l'ordre du patient. */
export async function envoyerOrdonnance({ choix, nbPages }, progression) {
  actualiser();
  const c = etat.compte;
  if (!c || c.etat !== 'actif') throw new ErreurApi('compte_inactif', 403);
  let verifiees = 0;
  for (let i = 0; i < choix.length; i++) {
    progression?.(i + 1, choix.length);
    await attendre(120);
    const { officine, enveloppe } = choix[i];
    const k = cles.get(officine.id);
    if (k) {
      try { await ouvrirEnveloppe(enveloppe, k.privee, k.publique); verifiees++; } catch { /* échec compté plus bas : dernierEnvoi.verifiees */ }
    }
  }
  const id = 'D' + String(etat.suite++).padStart(4, '0');
  etat.dossiers.push({
    id, creeLe: iso(Date.now()), etat: 'chez_choix_1', choixCourant: 1, motif: null, nbPages, renvoisRestants: 2, reservations: [],
    choix: choix.map(({ officine }, i) => ({ ordre: i + 1, officine: { id: officine.id, nom: officine.nom, adresse: officine.adresse, commune: officine.commune, wilaya: officine.wilaya } })),
  });
  etat.dernierEnvoi = { id, enveloppes: choix.map((x) => x.enveloppe.length), verifiees, sur: choix.length };
  garder();
  return { id };
}

const resume = (d) => ({ id: d.id, creeLe: d.creeLe, etat: d.etat, choixCourant: d.choixCourant, officineCourante: d.choix[d.choixCourant - 1]?.officine ?? null });

export async function ordonnances() {
  await attendre(60);
  return etat.dossiers.slice().reverse().map(resume);
}

export async function ordonnance(id) {
  await attendre(60);
  const d = etat.dossiers.find((x) => x.id === id);
  if (!d) throw new ErreurApi('introuvable', 404);
  return structuredClone(d);
}

export async function annuler(id) {
  await attendre();
  const d = etat.dossiers.find((x) => x.id === id);
  if (!d) throw new ErreurApi('introuvable', 404);
  if (['reserve', 'retire', 'expire', 'annule'].includes(d.etat)) throw new ErreurApi('conflit', 409);
  d.etat = 'annule';
  garder();
}

// ------------------------------------------------------------------ pilotage de la simulation (écran « simulation », jamais en mode réel)

export const simulation = {
  etat: () => structuredClone(etat),
  async activerAuComptoir() { if (etat.compte?.etat === 'a_activer') { etat.compte.etat = 'actif'; delete etat.compte.activation; garder(); } },
  async reinitialiser() { etat = vide(); garder(); },
  async leverSuspension() { if (etat.compte?.etat === 'suspendu') { etat.compte.etat = 'actif'; garder(); } },
  /** Le pharmacien du choix courant répond. type : conforme | illisible | expiree | incomplete | psychotrope | falsification | silence */
  async repondre(type) {
    const d = etat.dossiers.slice().reverse().find((x) => x.etat.startsWith('chez_choix_'));
    if (!d) return false;
    const ch = d.choix[d.choixCourant - 1];
    if (type === 'conforme') {
      d.etat = 'reserve';
      d.reservations.push({
        officine: ch.officine, code: alea(8), limiteLe: iso(Date.now() + JOUR),
        lignes: [{ nom: 'Produit d\'essai 1', quantite: 2, prix: 420 }, { nom: 'Produit d\'essai 2', quantite: 1, prix: 1250 }],
      });
    } else if (type === 'silence') {
      if (d.choixCourant < d.choix.length) { d.choixCourant++; d.etat = 'chez_choix_' + d.choixCourant; } else d.etat = 'sans_reponse';
    } else refuser(d, type);
    garder();
    return true;
  },
};

function refuser(d, motif) {
  const maintenantMs = Date.now();
  d.motif = motif;
  d.etat = { illisible: 'refuse_illisible', psychotrope: 'refuse_psychotrope', falsification: 'signale' }[motif] ?? 'refuse_motif';
  etat.messages.push({ id: alea(6), type: 'refus', motif, dossierId: d.id, creeLe: iso(maintenantMs) });
  if (MOTIFS_COMPTES.includes(motif)) {
    etat.refus.push(maintenantMs);
    etat.refus = etat.refus.filter((m) => maintenantMs - m <= PERIODE_REFUS_MS);
    const n = etat.refus.length;
    if (n === SEUIL_CLOTURE - 2) etat.messages.push({ id: alea(6), type: 'rappel', restants: 2, jours: 30, creeLe: iso(maintenantMs) });
    else if (n === SEUIL_CLOTURE - 1) etat.messages.push({ id: alea(6), type: 'dernier', restants: 1, jours: 30, creeLe: iso(maintenantMs) });
    else if (n >= SEUIL_CLOTURE) {
      etat.compte.etat = 'clos';
      etat.compte.finLe = iso(maintenantMs + BLOCAGE_CLOTURE_MS);
      etat.messages.push({ id: alea(6), type: 'cloture', finLe: etat.compte.finLe, creeLe: iso(maintenantMs) });
    }
  }
  if (motif === 'falsification') {
    if (etat.compte.etat !== 'clos') etat.compte.etat = 'suspendu';
    etat.messages.push({ id: alea(6), type: 'suspension', creeLe: iso(maintenantMs) });
    for (const x of etat.dossiers) if (x !== d && x.etat.startsWith('chez_choix_')) x.etat = 'annule';   // T13 : ordonnance annulée partout
  }
}
