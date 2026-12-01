// Textes (fr, ar, en), langue, sens d'écriture et formats de date : heures toujours à l'heure d'Algérie.

export const LANGUES = ['fr', 'ar', 'en'];
const LOCALES = { fr: 'fr-FR', ar: 'ar-DZ-u-nu-latn', en: 'en-GB' };
const FUSEAU = 'Africa/Algiers';

let dictionnaire = {};
let courante = document.documentElement.lang || 'fr';

export const langue = () => courante;

/** Charge la langue (fichier /i18n/<langue>.json), pose lang et dir sur la page. */
export async function charger(l) {
  if (!LANGUES.includes(l)) l = 'fr';
  const reponse = await fetch(`/i18n/${l}.json`);
  if (!reponse.ok) throw new Error('langue');
  dictionnaire = await reponse.json();
  courante = l;
  document.documentElement.lang = l;
  document.documentElement.dir = l === 'ar' ? 'rtl' : 'ltr';
}

export const existe = (cle) => cle in dictionnaire;

/** Texte traduit ; {nom} remplacé par la valeur donnée. Clé inconnue : la clé elle-même (visible aux essais). */
export function t(cle, valeurs) {
  let texte = dictionnaire[cle] ?? cle;
  for (const [nom, valeur] of Object.entries(valeurs ?? {})) texte = texte.replaceAll(`{${nom}}`, String(valeur));
  return texte;
}

const format = (options) => new Intl.DateTimeFormat(LOCALES[courante], { hourCycle: 'h23', timeZone: FUSEAU, ...options });

export const fmtHeure = (iso) => format({ hour: '2-digit', minute: '2-digit' }).format(new Date(iso));
export const fmtDateHeure = (iso) => format({ day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }).format(new Date(iso));
export const fmtJourHeure = (iso) => format({ weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }).format(new Date(iso));
export const fmtDate = (iso) => format({ day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(iso));

/** Date « AAAA-MM-JJ » sans heure : formatée en UTC pour ne jamais changer de jour. */
export const fmtJour = (aaaammjj) =>
  new Intl.DateTimeFormat(LOCALES[courante], { day: 'numeric', month: 'short', timeZone: 'UTC' }).format(new Date(aaaammjj + 'T12:00:00Z'));

/** Jour ISO (1 = lundi … 7 = dimanche) à l'heure d'Algérie. */
export function jourIsoAlger() {
  const court = new Intl.DateTimeFormat('en-US', { weekday: 'short', timeZone: FUSEAU }).format(new Date());
  return { Mon: 1, Tue: 2, Wed: 3, Thu: 4, Fri: 5, Sat: 6, Sun: 7 }[court] ?? 0;
}
