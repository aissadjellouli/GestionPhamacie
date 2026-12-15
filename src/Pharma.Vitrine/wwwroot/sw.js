// Service worker de Tracodex Qarib (lot P1).
// - L'application (pages, styles, scripts, textes, polices, icônes) est gardée pour s'ouvrir sans connexion.
// - Les réponses de l'API déjà consultées (liste, fiche, gardes, référentiel) sont gardées ; sans connexion, la dernière copie est rendue
//   avec les en-têtes X-Qarib-Hors-Ligne et X-Qarib-Copie-Le : l'application affiche alors « Hors ligne — informations du … ».
// - Hors ligne seulement : si le service répond (même par une erreur), la réponse du service est toujours rendue telle quelle
//   (service fermé : jamais de copie ancienne à la place).
// Aucune requête vers un autre domaine : seules les requêtes de la même origine sont traitées.

const VERSION = 'qarib-v14';   // v14 le 2026-12-15 : style du poste repris et homogénéisé (qarib.css, icones/coche.svg)
const CACHE_APP = `${VERSION}-app`;
const CACHE_DONNEES = 'qarib-donnees';
const COPIES_MAX = 40;

const FICHIERS = [
  '/', '/index.html', '/manifest.webmanifest',
  '/css/qarib.css',
  '/js/app.js', '/js/api.js', '/js/i18n.js', '/js/util.js', '/js/theme-init.js',
  '/js/config.js', '/js/patient.js', '/js/api-patient.js', '/js/simule.js', '/js/qr.js', '/js/chiffrement.js', '/js/photo.js',
  '/i18n/fr.json', '/i18n/ar.json', '/i18n/en.json',
  '/polices/poppins-400.woff2', '/polices/poppins-500.woff2', '/polices/poppins-600.woff2', '/polices/NotoNaskhArabic-variable.ttf',
  '/icones/icone.svg', '/icones/favicon.svg', '/icones/coche.svg', '/icones/icone-180.png', '/icones/icone-192.png', '/icones/icone-512.png', '/icones/icone-masquable-512.png',
];

self.addEventListener('install', (evenement) => {
  evenement.waitUntil(caches.open(CACHE_APP).then((cache) => cache.addAll(FICHIERS)).then(() => self.skipWaiting()));
});

self.addEventListener('activate', (evenement) => {
  evenement.waitUntil((async () => {
    for (const nom of await caches.keys()) {
      if (nom.startsWith('qarib-v') && nom !== CACHE_APP) await caches.delete(nom);
    }
    await self.clients.claim();
  })());
});

self.addEventListener('fetch', (evenement) => {
  const demande = evenement.request;
  if (demande.method !== 'GET') return;
  const url = new URL(demande.url);
  if (url.origin !== self.location.origin) return;
  if (url.pathname === '/api/v1/etat') return;
  if (url.pathname.startsWith('/api/patient/')) return;   // service patient : jamais de copie gardée (données personnelles), le navigateur va toujours au réseau
  if (url.pathname.startsWith('/api/v1/')) { evenement.respondWith(donnees(demande)); return; }
  if (url.pathname.startsWith('/polices/') || url.pathname.startsWith('/icones/')) { evenement.respondWith(cacheDabord(demande)); return; }
  evenement.respondWith(reseauDabord(demande));
});

async function cacheDabord(demande) {
  const copie = await caches.match(demande);
  if (copie) return copie;
  const reponse = await fetch(demande);
  if (reponse.ok) (await caches.open(CACHE_APP)).put(demande, reponse.clone());
  return reponse;
}

async function reseauDabord(demande) {
  try {
    const reponse = await fetch(demande);
    if (reponse.ok) (await caches.open(CACHE_APP)).put(demande, reponse.clone());
    return reponse;
  } catch {
    const copie = await caches.match(demande, { ignoreSearch: true });
    if (copie) return copie;
    if (demande.mode === 'navigate') {
      const accueil = await caches.match('/index.html');
      if (accueil) return accueil;
    }
    return Response.error();
  }
}

async function donnees(demande) {
  const cache = await caches.open(CACHE_DONNEES);
  try {
    const reponse = await fetch(demande);
    if (reponse.status === 200) await garder(cache, demande.url, reponse);
    return reponse;
  } catch {
    const copie = await cache.match(demande.url);
    if (!copie) return Response.error();
    const entetes = new Headers(copie.headers);
    entetes.set('X-Qarib-Hors-Ligne', '1');
    return new Response(copie.body, { status: 200, statusText: 'OK', headers: entetes });
  }
}

/** Garde la réponse avec l'heure de la copie ; les plus anciennes copies sont supprimées au-delà de COPIES_MAX. */
async function garder(cache, cle, reponse) {
  const entetes = new Headers(reponse.headers);
  entetes.set('X-Qarib-Copie-Le', new Date().toISOString());
  const copie = new Response(await reponse.clone().blob(), { status: 200, statusText: 'OK', headers: entetes });
  await cache.delete(cle);
  await cache.put(cle, copie);
  const cles = (await cache.keys()).filter((k) => !k.url.endsWith('/api/v1/referentiel'));
  for (const ancienne of cles.slice(0, Math.max(0, cles.length - COPIES_MAX))) await cache.delete(ancienne);
}
