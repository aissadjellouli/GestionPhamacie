// Chiffrement de la photo d'ordonnance dans le téléphone (plan P1-P2 : D3, D4, D12). WebCrypto seulement, aucune bibliothèque.
// Une enveloppe COMPLÈTE par officine choisie (1 à 3) : la photo est rechiffrée pour chacune avec des clés neuves. Seule l'officine
// qui détient la clé privée « Qarib » correspondante peut l'ouvrir (au poste, en mémoire). Le service patient et le central ne voient que des octets.
//
// Procédé de l'enveloppe, format v1 : EXACTEMENT celui du fichier de vecteurs docs/qarib-vecteurs-enveloppe-v1.json (lot L1) :
//   1. contenu = nombre de pages N (1 octet, 1 à 4) puis, pour chaque page : type (1 = JPEG, 2 = PNG, 3 = WebP), longueur (4 octets, grand-boutiste), octets ;
//   2. clé publique de l'officine = point P-256 non compressé de 65 octets (base64url) ; cle_id = 8 premiers octets de son SHA-256 ;
//   3. pour CHAQUE officine : paire ECDH P-256 éphémère neuve, sel de 16 octets et IV de 12 octets tirés au hasard ;
//   4. secret = ECDH(privée éphémère, publique officine), 256 bits ; clé AES-256 = HKDF-SHA-256(secret, sel, info = « qarib-ordonnance-v1 » || cle_id) ;
//   5. entête = 0x01 || cle_id (8) || éphémère publique (65) || sel (16) = 90 octets ;
//   6. AES-256-GCM, IV, étiquette de 128 bits, données associées = entête ; enveloppe = entête || IV (12) || chiffré || étiquette (16).

export const VERSION_ENVELOPPE = 1;
export const COURBE = { name: 'ECDH', namedCurve: 'P-256' };
export const TYPES_IMAGE = Object.freeze({ jpeg: 1, png: 2, webp: 3 });
const INFO = new TextEncoder().encode('qarib-ordonnance-v1');
/** Domaine de la photo de l'agrément (première demande d'adhésion, chiffrée pour la clé de l'éditeur) : séparé des ordonnances. */
export const INFO_AGREMENT = 'tracodex-agrement-v1';
const TAILLE_POINT = 65;
const TAILLE_CLE_ID = 8;
const TAILLE_SEL = 16;
const TAILLE_IV = 12;
const TAILLE_ENTETE = 1 + TAILLE_CLE_ID + TAILLE_POINT + TAILLE_SEL;   // 90
const TAILLE_MIN = TAILLE_ENTETE + TAILLE_IV + 1 + 16;                  // 119 : au moins l'étiquette et le contenu minimal

export class ErreurChiffrement extends Error {
  constructor(code) { super(code); this.code = code; }
}

const concat = (...parties) => {
  const sortie = new Uint8Array(parties.reduce((s, p) => s + p.length, 0));
  let i = 0;
  for (const p of parties) { sortie.set(p, i); i += p.length; }
  return sortie;
};

export function versBase64Url(octets) {
  let s = '';
  for (let i = 0; i < octets.length; i += 0x8000) s += String.fromCharCode(...octets.subarray(i, i + 0x8000));
  return btoa(s).replaceAll('+', '-').replaceAll('/', '_').replace(/=+$/, '');
}

export function depuisBase64Url(texte) {
  if (typeof texte !== 'string' || !/^[A-Za-z0-9_-]*$/.test(texte)) throw new ErreurChiffrement('base64_invalide');
  const s = texte.replaceAll('-', '+').replaceAll('_', '/');
  const binaire = atob(s + '='.repeat((4 - (s.length % 4)) % 4));
  return Uint8Array.from(binaire, (c) => c.charCodeAt(0));
}

const egal = (a, b) => a.length === b.length && a.every((x, i) => x === b[i]);

/** Identifiant de la clé de l'officine : 8 premiers octets du SHA-256 du point P-256 non compressé. */
export async function cleId(publique65) {
  return new Uint8Array(await crypto.subtle.digest('SHA-256', publique65)).slice(0, TAILLE_CLE_ID);
}

/** pages : [{ type, octets }] (1 à 4) → contenu en clair de l'enveloppe. */
export function encadrerPages(pages) {
  if (!Array.isArray(pages) || pages.length < 1 || pages.length > 4) throw new ErreurChiffrement('pages_invalides');
  const parties = [Uint8Array.of(pages.length)];
  for (const { type, octets } of pages) {
    if (![1, 2, 3].includes(type) || !(octets instanceof Uint8Array) || octets.length === 0) throw new ErreurChiffrement('pages_invalides');
    const taille = new Uint8Array(4);
    new DataView(taille.buffer).setUint32(0, octets.length, false);
    parties.push(Uint8Array.of(type), taille, octets);
  }
  return concat(...parties);
}

/** Contenu en clair → [{ type, octets }]. Refuse un type inconnu, une longueur incohérente ou des octets en trop. */
export function separerPages(clair) {
  const n = clair[0];
  if (!(n >= 1 && n <= 4)) throw new ErreurChiffrement('pages_invalides');
  const pages = [];
  let i = 1;
  for (let p = 0; p < n; p++) {
    if (i + 5 > clair.length) throw new ErreurChiffrement('pages_invalides');
    const type = clair[i];
    const taille = new DataView(clair.buffer, clair.byteOffset + i + 1, 4).getUint32(0, false);
    i += 5;
    if (![1, 2, 3].includes(type) || taille === 0 || i + taille > clair.length) throw new ErreurChiffrement('pages_invalides');
    pages.push({ type, octets: clair.slice(i, i + taille) });
    i += taille;
  }
  if (i !== clair.length) throw new ErreurChiffrement('pages_invalides');
  return pages;
}

async function cleAes(secretBits, sel, id, usage, info = INFO) {
  const base = await crypto.subtle.importKey('raw', secretBits, 'HKDF', false, ['deriveKey']);
  return crypto.subtle.deriveKey({ name: 'HKDF', hash: 'SHA-256', salt: sel, info: concat(info, id) }, base, { name: 'AES-GCM', length: 256 }, false, [usage]);
}

const octetsInfo = (info) => (info === undefined ? INFO : new TextEncoder().encode(info));

/**
 * Enveloppe d'une officine.
 * @param {{type: number, octets: Uint8Array}[]} pages  pages déjà ré-encodées
 * @param {{clePublique: string}} officine  clePublique : base64url du point P-256 non compressé (65 octets)
 * @param {{ephemereD?: Uint8Array, ephemerePublique?: Uint8Array, sel?: Uint8Array, iv?: Uint8Array}} [essai]  RÉSERVÉ aux vecteurs de test : jamais fourni par l'application
 * @param {string} [info]  chaîne « info » de HKDF : « qarib-ordonnance-v1 » par défaut, INFO_AGREMENT pour la photo de l'agrément
 */
export async function chiffrerEnveloppe(pages, officine, essai = {}, info = undefined) {
  let publique;
  try { publique = depuisBase64Url(officine.clePublique); } catch { throw new ErreurChiffrement('cle_officine_invalide'); }
  if (publique.length !== TAILLE_POINT || publique[0] !== 0x04) throw new ErreurChiffrement('cle_officine_invalide');
  let cleOfficine;
  try { cleOfficine = await crypto.subtle.importKey('raw', publique, COURBE, false, []); } catch { throw new ErreurChiffrement('cle_officine_invalide'); }
  const id = await cleId(publique);
  let privee;
  let epk;
  if (essai.ephemereD) {
    const x = essai.ephemerePublique.slice(1, 33); const y = essai.ephemerePublique.slice(33, 65);
    privee = await crypto.subtle.importKey('jwk', { kty: 'EC', crv: 'P-256', x: versBase64Url(x), y: versBase64Url(y), d: versBase64Url(essai.ephemereD), ext: true }, COURBE, false, ['deriveBits']);
    epk = essai.ephemerePublique;
  } else {
    const paire = await crypto.subtle.generateKey(COURBE, true, ['deriveBits']);
    privee = paire.privateKey;
    epk = new Uint8Array(await crypto.subtle.exportKey('raw', paire.publicKey));   // seule la clé publique sort ; la privée n'est pas extractable
  }
  const sel = essai.sel ?? crypto.getRandomValues(new Uint8Array(TAILLE_SEL));
  const iv = essai.iv ?? crypto.getRandomValues(new Uint8Array(TAILLE_IV));
  const secret = new Uint8Array(await crypto.subtle.deriveBits({ name: 'ECDH', public: cleOfficine }, privee, 256));
  const cle = await cleAes(secret, sel, id, 'encrypt', octetsInfo(info));
  secret.fill(0);
  const entete = concat(Uint8Array.of(VERSION_ENVELOPPE), id, epk, sel);
  const clair = encadrerPages(pages);
  const chiffre = new Uint8Array(await crypto.subtle.encrypt({ name: 'AES-GCM', iv, tagLength: 128, additionalData: entete }, cle, clair));
  clair.fill(0);
  return concat(entete, iv, chiffre);
}

/**
 * Ouverture : utile aux essais et à la simulation (au poste, c'est l'API locale qui déchiffre).
 * Toute altération, version inconnue, clé d'une autre officine ou point hors courbe : ErreurChiffrement, jamais de contenu partiel.
 * @param {CryptoKey} clePriveeOfficine  clé ECDH privée de l'officine ; publiqueOfficine : ses 65 octets
 */
export async function ouvrirEnveloppe(enveloppe, clePriveeOfficine, publiqueOfficine, info = undefined) {
  if (!(enveloppe instanceof Uint8Array) || enveloppe.length < TAILLE_MIN || enveloppe[0] !== VERSION_ENVELOPPE) throw new ErreurChiffrement('enveloppe_invalide');
  const id = enveloppe.slice(1, 1 + TAILLE_CLE_ID);
  if (!egal(id, await cleId(publiqueOfficine))) throw new ErreurChiffrement('enveloppe_invalide');
  const epk = enveloppe.slice(1 + TAILLE_CLE_ID, 1 + TAILLE_CLE_ID + TAILLE_POINT);
  const sel = enveloppe.slice(1 + TAILLE_CLE_ID + TAILLE_POINT, TAILLE_ENTETE);
  const iv = enveloppe.slice(TAILLE_ENTETE, TAILLE_ENTETE + TAILLE_IV);
  const chiffre = enveloppe.slice(TAILLE_ENTETE + TAILLE_IV);
  let cleEphemere;
  try { cleEphemere = await crypto.subtle.importKey('raw', epk, COURBE, false, []); } catch { throw new ErreurChiffrement('enveloppe_invalide'); }
  const secret = new Uint8Array(await crypto.subtle.deriveBits({ name: 'ECDH', public: cleEphemere }, clePriveeOfficine, 256));
  const cle = await cleAes(secret, sel, id, 'decrypt', octetsInfo(info));
  let clair;
  try { clair = new Uint8Array(await crypto.subtle.decrypt({ name: 'AES-GCM', iv, tagLength: 128, additionalData: enveloppe.slice(0, TAILLE_ENTETE) }, cle, chiffre)); }
  catch { throw new ErreurChiffrement('enveloppe_refusee'); }
  return separerPages(clair);
}
