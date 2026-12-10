// Première demande d'adhésion (version légère, sous-lot 1f) : appels au SERVICE PATIENT, même origine, JSON, ProblemDetails { code }.
// Le jeton du lien ne passe jamais dans une adresse (corps JSON seulement) ; aucun cookie, aucun stockage.
// Routes : src/Pharma.Patient/Api/ApiDemandes.cs.

import { ErreurApi } from './api.js';

const RACINE = '/api/patient/v1/demandes-tracodex';
const REPRISES = 2;   // reprises d'un morceau après une coupure du réseau (un morceau renvoyé remplace le précédent)

async function appel(chemin, corps, entetesEnPlus = null) {
  const brut = corps instanceof Uint8Array;
  const entetes = { Accept: 'application/json', 'Content-Type': brut ? 'application/octet-stream' : 'application/json', ...(entetesEnPlus ?? {}) };
  let reponse;
  try { reponse = await fetch(RACINE + chemin, { method: 'POST', headers: entetes, body: brut ? corps : JSON.stringify(corps), credentials: 'omit', cache: 'no-store' }); }
  catch { throw new ErreurApi('reseau', 0); }
  if (!reponse.ok) {
    let probleme = {};
    try { probleme = await reponse.json(); } catch { /* corps absent ou illisible */ }
    throw new ErreurApi(typeof probleme?.code === 'string' ? probleme.code : 'erreur', reponse.status, Number(reponse.headers.get('Retry-After')) || null);
  }
  try { return await reponse.json(); } catch { throw new ErreurApi('erreur', reponse.status); }
}

/** Lien valable : { indice, expireLe, essaisRestants, cle: { id, publique }, versionTexte, tailleMorceauMax } ; sinon 404 « lien_invalide ». */
export const consulterLien = (jeton) => appel('/lien', { jeton });

/** Dépôt : champs et code ; rend { id, secret, tailleMorceauMax }. Code faux : 422 « code_faux » ; 5e code faux : 423 « lien_bloque ». */
export const deposer = (corps) => appel('', corps);

/** Envoie l'enveloppe en morceaux, dans l'ordre ; rend la réponse du dernier morceau ({ complet: true } attendu). */
export async function envoyerEnveloppe(id, secret, enveloppe, tailleMorceau, progression) {
  const morceaux = Math.max(1, Math.ceil(enveloppe.length / tailleMorceau));
  let derniere = null;
  for (let n = 0; n < morceaux; n++) {
    const octets = enveloppe.subarray(n * tailleMorceau, (n + 1) * tailleMorceau);
    for (let essai = 0; ; essai++) {
      try { derniere = await appel(`/${encodeURIComponent(id)}/morceaux?n=${n}`, octets, { 'X-Depot': secret }); break; }
      catch (e) { if (!(e instanceof ErreurApi) || e.code !== 'reseau' || essai >= REPRISES) throw e; }
    }
    progression?.(n + 1, morceaux);
  }
  return derniere;
}
