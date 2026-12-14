// Couche d'accès au SERVICE PATIENT (/api/patient/v1). Les vues n'appellent que ce module.
// - PATIENT.simule = true (config.js) : les réponses viennent de simule.js, rien n'est envoyé.
// - PATIENT.simule = false : appels réels, même origine, cookie de session HttpOnly posé par le service (jamais lu ici), JSON, ProblemDetails { code }.
// Contrat : docs/taches/2026-12-01-application-patient/contrat-api-ordonnance.md (sources : src/Pharma.Patient/Api/*.cs, src/Pharma.Shared/Patient/*).
// Les mêmes fonctions, avec les mêmes formes de réponse, existent dans simule.js.

import { PATIENT } from './config.js';
import { ErreurApi } from './api.js';

const RACINE = '/api/patient/v1';
const MORCEAU = 512 * 1024;      // taille d'un morceau d'enveloppe : sous le maximum du service (1 Mio par défaut, réponse « tailleMorceauMax ») ; le service contrôle morceaux × maximum ≥ taille
const REPRISES = 2;              // reprises d'un morceau après une coupure du réseau (un morceau renvoyé remplace le précédent)
const CLE_ACTIVATION = 'qarib.act';

// ---- code d'activation : le service ne le rend qu'à la création et au renouvellement (GET /comptes/activation ne rend pas le QR).
// Il est gardé le temps de l'onglet (sessionStorage) pour que le QR survive à un rechargement de la page ; sans lui, on demande un nouveau QR.

const lireActivation = () => { try { return JSON.parse(sessionStorage.getItem(CLE_ACTIVATION) ?? 'null'); } catch { return null; } };
const garderActivation = (a) => { try { if (a) sessionStorage.setItem(CLE_ACTIVATION, JSON.stringify(a)); else sessionStorage.removeItem(CLE_ACTIVATION); } catch { /* stockage refusé : un nouveau QR sera demandé */ } };
/** Contenu du QR lu au comptoir : « QARIB-ACT: » + le code de 22 caractères (même forme que celle attendue par le poste). */
const qrActivation = (a) => ({ qr: 'QARIB-ACT:' + a.code, expireLe: a.expireLe });

async function appel(methode, chemin, corps, { brut = false, tolere401 = false } = {}) {
  const entetes = { Accept: 'application/json' };
  let body;
  if (brut) { entetes['Content-Type'] = 'application/octet-stream'; body = corps; }
  else if (corps !== undefined) { entetes['Content-Type'] = 'application/json'; body = JSON.stringify(corps); }
  let reponse;
  try { reponse = await fetch(RACINE + chemin, { method: methode, headers: entetes, body, credentials: 'same-origin' }); }
  catch { throw new ErreurApi('reseau', 0); }
  if (tolere401 && reponse.status === 401) return null;
  if (!reponse.ok) {
    let probleme = {};
    try { probleme = await reponse.json(); } catch { /* corps absent ou illisible */ }
    const e = new ErreurApi(typeof probleme?.code === 'string' ? probleme.code : 'erreur', reponse.status, Number(reponse.headers.get('Retry-After')) || null);
    if (typeof probleme?.finLe === 'string') e.finLe = probleme.finLe;   // 423 : fin du blocage du numéro (message neutre, sans le motif)
    throw e;
  }
  if (reponse.status === 204) return null;
  try { return await reponse.json(); } catch { throw new ErreurApi('erreur', reponse.status); }
}

const tailleEtMorceaux = (enveloppe) => ({ taille: enveloppe.length, morceaux: Math.max(1, Math.ceil(enveloppe.length / MORCEAU)) });

async function envoyerMorceau(id, officineId, n, octets) {
  for (let essai = 0; ; essai++) {
    try { return await appel('POST', `/ordonnances/${encodeURIComponent(id)}/morceaux?officine=${encodeURIComponent(officineId)}&n=${n}`, octets, { brut: true }); }
    catch (e) { if (!(e instanceof ErreurApi) || e.code !== 'reseau' || essai >= REPRISES) throw e; }
  }
}

/** Envoie les morceaux de chaque enveloppe, dans l'ordre. Si l'envoi échoue, l'ordonnance non terminée est annulée (le service ne l'a pas transmise). */
async function televerser(id, enveloppes, progression) {
  try {
    for (let i = 0; i < enveloppes.length; i++) {
      const { officineId, enveloppe } = enveloppes[i];
      const { morceaux } = tailleEtMorceaux(enveloppe);
      for (let m = 0; m < morceaux; m++) await envoyerMorceau(id, officineId, m, enveloppe.subarray(m * MORCEAU, (m + 1) * MORCEAU));
      progression?.(i + 1, enveloppes.length);
    }
  } catch (e) {
    try { await appel('DELETE', '/ordonnances/' + encodeURIComponent(id)); } catch { /* au pire, le service efface l'envoi incomplet après 24 h */ }
    throw e;
  }
}

const reel = {
  /** 401 (non_connecte) quand il n'y a pas de session : rendu null. */
  moi: () => appel('GET', '/moi', undefined, { tolere401: true }),
  /** Interrupteur de l'éditeur (central) : faux = nouveaux comptes et nouveaux envois suspendus, le suivi reste ouvert (2026-12-08). Ouvert seulement sur un « vrai » explicite (fermé par défaut, 2026-12-13). */
  async envoisOuverts() { return (await appel('GET', '/avertissement'))?.envois === true; },
  /** Textes EXACTS des consentements (2026-12-13) : { textes: [{ type, version, langue, texte, empreinte }] } ; l'écran montre ce texte et renvoie son empreinte SHA-256. */
  textesConsentement: () => appel('GET', '/consentements/textes'),
  async creerCompte(d) {
    const r = await appel('POST', '/comptes', { telephone: d.telephone, prenom: d.prenom, langue: d.langue, versionConditions: d.versionConditions, empreinteConditions: d.empreinteConditions });
    const a = { code: r.activation.code, expireLe: r.activation.expireLe };
    garderActivation(a);
    return { etat: r.compte.etat, activation: qrActivation(a) };
  },
  /** { etat ('a_activer', 'actif'… ou 'inconnu' si le service répond 401), expireLe, activation: { qr, expireLe } | null } : activation est null quand le code n'est plus connu de cet onglet. */
  async activation() {
    // 401 : le service répond de la même façon pour un numéro déjà inscrit (cookie sans valeur) : état « inconnu », jamais une erreur ni « compte existant »
    let r;
    try { r = await appel('GET', '/comptes/activation'); } catch (e) { if (e instanceof ErreurApi && e.statut === 401) { const l = lireActivation(); return { etat: 'inconnu', expireLe: null, activation: l ? qrActivation(l) : null }; } throw e; }
    if (r.etat !== 'a_activer') { garderActivation(null); return { etat: r.etat, expireLe: null, activation: null }; }
    const local = lireActivation();
    const memeCode = local && r.expireLe && Math.abs(Date.parse(local.expireLe) - Date.parse(r.expireLe)) < 2000;
    return { etat: r.etat, expireLe: r.expireLe, activation: memeCode ? qrActivation(local) : null };
  },
  async renouvelerActivation() {
    const r = await appel('POST', '/comptes/activation/renouveler');
    const a = { code: r.code, expireLe: r.expireLe };
    garderActivation(a);
    return { etat: 'a_activer', activation: qrActivation(a) };
  },
  async supprimerCompte() { await appel('DELETE', '/moi'); garderActivation(null); },
  officines: (commune) => appel('GET', '/officines?commune=' + encodeURIComponent(commune.id)),
  /** Wilayas et communes où une officine adhérente reçoit les ordonnances (2026-12-05) : { wilayas: [{ code, nom, nomAr }], communes: [{ id, nom, nomAr, wilaya }] }. */
  lieux: () => appel('GET', '/lieux'),
  /** choix : [{ officine, enveloppe }] dans l'ordre du patient ; versions : [{ type, version, langue, empreinte }]. Rend { id }. */
  async envoyerOrdonnance({ choix, nbPages, versions }, progression) {
    const cree = await appel('POST', '/ordonnances', {
      choix: choix.map((c, i) => ({ officineId: c.officine.id, ordre: i + 1, ...tailleEtMorceaux(c.enveloppe) })),
      nbPages, consentements: versions,
    });
    await televerser(cree.id, choix.map((c) => ({ officineId: c.officine.id, enveloppe: c.enveloppe })), progression);
    return { id: cree.id };
  },
  /** Nouvelle photo après « illisible » : la MÊME officine que celle qui l'a refusée. Rend { id } (nouvelle ordonnance, liée à l'ancienne). */
  async renvoyer(id, { officine, enveloppe, nbPages }, progression) {
    const cree = await appel('POST', `/ordonnances/${encodeURIComponent(id)}/renvoyer`, { ...tailleEtMorceaux(enveloppe), nbPages });
    await televerser(cree.id, [{ officineId: cree.choix?.[0]?.officineId ?? officine.id, enveloppe }], progression);
    return { id: cree.id };
  },
  ordonnances: () => appel('GET', '/ordonnances'),
  ordonnance: (id) => appel('GET', '/ordonnances/' + encodeURIComponent(id)),
  annuler: (id) => appel('DELETE', '/ordonnances/' + encodeURIComponent(id)),
  repondreProposition: (id, { accepte, accordHorsWilaya }) => appel('POST', `/ordonnances/${encodeURIComponent(id)}/proposition`, { accepte, accordHorsWilaya }),
  ajouterOfficine: (id, officineId) => appel('POST', `/ordonnances/${encodeURIComponent(id)}/ajouter-officine`, { officineId }),
  deposerRecours: ({ decision, texte }) => appel('POST', '/recours', { decision, texte: texte || undefined }),
  recours: () => appel('GET', '/recours'),
};

let service = null;

/** Retourne le service (simulé ou réel). Chargement à la demande : simule.js ne quitte jamais le serveur en mode réel. */
export async function patient() {
  service ??= PATIENT.simule ? await import('./simule.js') : reel;
  return service;
}

/** Pilotage de la simulation (écran « simulation ») ; null en mode réel. */
export async function simulation() {
  return PATIENT.simule ? (await import('./simule.js')).simulation : null;
}
