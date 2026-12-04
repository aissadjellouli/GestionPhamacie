// Couche d'accès au SERVICE PATIENT (plan P1-P2 § 6.1 : /api/patient/v1). Les vues n'appellent que ce module.
// - PATIENT.simule = true (config.js) : les réponses viennent de simule.js, rien n'est envoyé.
// - PATIENT.simule = false : appels réels, même origine, cookie de session HttpOnly posé par le service (jamais lu ici), JSON, ProblemDetails { code }.
// Le contrat détaillé (contrat-api-ordonnance.md) n'existe pas encore : tout ce qui n'est pas dans la table du § 6.1 est marqué TODO(Q2) et reste À VÉRIFIER.

import { PATIENT } from './config.js';
import { ErreurApi } from './api.js';

const RACINE = '/api/patient/v1';
const MORCEAU = 512 * 1024;   // TODO(Q2) : taille d'un morceau d'envoi, à figer avec le service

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
    if (typeof probleme?.finLe === 'string') e.finLe = probleme.finLe;   // 423 : date de fin du blocage (message neutre, § 6.1)
    throw e;
  }
  if (reponse.status === 204) return null;
  try { return await reponse.json(); } catch { throw new ErreurApi('erreur', reponse.status); }
}

const reel = {
  moi: () => appel('GET', '/moi', undefined, { tolere401: true }),                       // TODO(Q2) : 401 quand la session est absente (hypothèse)
  creerCompte: (d) => appel('POST', '/comptes', { telephone: d.telephone, prenom: d.prenom, langue: d.langue, consentements: d.consentements }),
  activation: () => appel('GET', '/comptes/activation'),
  renouvelerActivation: () => appel('POST', '/comptes/activation'),                       // TODO(Q2) : route absente du § 6.1
  supprimerCompte: () => appel('DELETE', '/moi'),
  officines: (commune) => appel('GET', '/officines?commune=' + encodeURIComponent(commune.id)),
  /** TODO(Q2) : protocole d'envoi « en morceaux » à figer. Hypothèse : création du dossier (métadonnées, sans enveloppe) puis un POST binaire par morceau et par officine. */
  async envoyerOrdonnance({ choix, versions }, progression) {
    const cree = await appel('POST', '/ordonnances', {
      choix: choix.map((c, i) => ({ officineId: c.officine.id, ordre: i + 1, taille: c.enveloppe.length, morceaux: Math.ceil(c.enveloppe.length / MORCEAU) })),
      consentements: versions,
    });
    for (let i = 0; i < choix.length; i++) {
      const { officine, enveloppe } = choix[i];
      const n = Math.ceil(enveloppe.length / MORCEAU);
      for (let m = 0; m < n; m++) {
        await appel('POST', `/ordonnances/${encodeURIComponent(cree.id)}/morceaux?officine=${encodeURIComponent(officine.id)}&n=${m}`, enveloppe.subarray(m * MORCEAU, (m + 1) * MORCEAU), { brut: true });
        progression?.(i + 1, choix.length);
      }
    }
    return cree;
  },
  ordonnances: () => appel('GET', '/ordonnances'),
  ordonnance: (id) => appel('GET', '/ordonnances/' + encodeURIComponent(id)),
  annuler: (id) => appel('DELETE', '/ordonnances/' + encodeURIComponent(id)),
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
