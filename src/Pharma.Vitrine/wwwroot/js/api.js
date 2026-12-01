// Appels de l'API publique du service vitrine (GET seulement, même origine, aucun cookie, aucun en-tête personnalisé).
// Contrat : plan P0 § 5 (routes, DTO camelCase, ProblemDetails) ; les formes des réponses sont décrites au § 5.4 du plan.

const RACINE = '/api/v1';

export class ErreurApi extends Error {
  /** @param {string} code code public (parametres, officine_inconnue, trop_de_requetes, service_ferme, indisponible…) ou « reseau » */
  constructor(code, statut, attente = null) {
    super(code);
    this.code = code;
    this.statut = statut;
    this.attente = attente;
  }
}

/**
 * GET JSON. Retourne { data, horsLigne, copieLe } : horsLigne est vrai quand le service worker répond avec la copie gardée
 * (en-têtes X-Qarib-Hors-Ligne et X-Qarib-Copie-Le posés par sw.js).
 */
export async function get(chemin, parametres = {}) {
  const q = new URLSearchParams();
  for (const [cle, valeur] of Object.entries(parametres)) if (valeur !== undefined && valeur !== null) q.set(cle, String(valeur));
  const suite = q.toString();
  let reponse;
  try {
    reponse = await fetch(RACINE + chemin + (suite ? '?' + suite : ''), { headers: { Accept: 'application/json' } });
  } catch {
    throw new ErreurApi('reseau', 0);
  }
  if (!reponse.ok) {
    let code = 'erreur';
    try {
      const probleme = await reponse.json();
      if (typeof probleme?.code === 'string') code = probleme.code;
    } catch { /* corps absent ou illisible */ }
    throw new ErreurApi(code, reponse.status, Number(reponse.headers.get('Retry-After')) || null);
  }
  let data;
  try { data = await reponse.json(); } catch { throw new ErreurApi('erreur', reponse.status); }
  return { data, horsLigne: reponse.headers.get('X-Qarib-Hors-Ligne') === '1', copieLe: reponse.headers.get('X-Qarib-Copie-Le') };
}
