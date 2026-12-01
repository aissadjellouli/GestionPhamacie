// Outils sans dépendance : construction du DOM (texte seulement, jamais de HTML), recherche, distance, liens téléphone et itinéraire.

/** Crée un élément. Les enfants textuels passent par textContent : aucune donnée reçue n'est interprétée comme du HTML. */
export function h(balise, attributs, ...enfants) {
  const e = document.createElement(balise);
  for (const [cle, valeur] of Object.entries(attributs ?? {})) {
    if (valeur === undefined || valeur === null || valeur === false) continue;
    if (cle === 'class') e.className = valeur;
    else if (cle.startsWith('on') && typeof valeur === 'function') e.addEventListener(cle.slice(2), valeur);
    else e.setAttribute(cle, valeur === true ? '' : String(valeur));
  }
  for (const enfant of enfants.flat(Infinity)) {
    if (enfant === undefined || enfant === null || enfant === false) continue;
    e.append(enfant instanceof Node ? enfant : document.createTextNode(String(enfant)));
  }
  return e;
}

/** Forme de recherche : sans accents ni voyelles brèves, minuscules, variantes de l'alef, du ya et du ta marbouta unifiées. */
export function norm(texte) {
  return String(texte ?? '')
    .normalize('NFD').replace(/[̀-ًͯ-ٰٟـ]/g, '')
    .replace(/[أإآٱ]/g, 'ا').replace(/ى/g, 'ي').replace(/ة/g, 'ه')
    .toLowerCase().replace(/[-'’_.]/g, ' ').replace(/\s+/g, ' ').trim();
}

/** Distance approchée en km entre deux points (formule de haversine). */
export function distanceKm(lat1, lon1, lat2, lon2) {
  const rad = Math.PI / 180;
  const a = Math.sin(((lat2 - lat1) * rad) / 2) ** 2
    + Math.cos(lat1 * rad) * Math.cos(lat2 * rad) * Math.sin(((lon2 - lon1) * rad) / 2) ** 2;
  return 6371 * 2 * Math.asin(Math.sqrt(a));
}

/** Lien téléphonique : chiffres et « + » seulement (rien d'autre n'entre dans l'adresse du lien). */
export function lienTel(numero) {
  return 'tel:' + String(numero ?? '').replace(/[^0-9+]/g, '');
}

export function estIos() {
  return /iPad|iPhone|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
}

/** Itinéraire : lien « geo: » (application de cartes du téléphone) ; iPhone et iPad : lien « maps: » d'Apple. Aucune requête n'est faite par l'application. */
export function lienItineraire(adresse, commune, wilaya, lienApi) {
  if (!estIos() && typeof lienApi === 'string' && lienApi.startsWith('geo:')) return lienApi;
  const q = encodeURIComponent([adresse, commune, wilaya].filter(Boolean).join(', '));
  return estIos() ? 'maps://?q=' + q : 'geo:0,0?q=' + q;
}
