// Photo d'ordonnance : lecture, redressement, ré-encodage JPEG par le navigateur (les métadonnées EXIF, dont la position GPS, disparaissent)
// et aperçu dessiné dans un canvas. Rien n'est écrit sur le téléphone (ni stockage, ni adresse « blob: ») : les octets restent en mémoire
// jusqu'au chiffrement, puis sont effacés.

export const PAGES_MAX = 4;
export const OCTETS_MAX = 8 * 1024 * 1024;        // total des pages ré-encodées (plan P1-P2, § 4.1)
const SOURCE_MAX = 40 * 1024 * 1024;              // fichier d'origine accepté avant ré-encodage
const COTE_MAX = 2200;                            // pixels du grand côté : texte d'ordonnance lisible, poids raisonnable
const QUALITES = [0.85, 0.75, 0.65, 0.55];
const COTE_APERCU = 280;

export class ErreurPhoto extends Error {
  constructor(code) { super(code); this.code = code; }
}

const versBlob = (toile, qualite) => new Promise((resolve) => toile.toBlob(resolve, 'image/jpeg', qualite));

async function decoder(fichier) {
  try { return await createImageBitmap(fichier, { imageOrientation: 'from-image' }); }
  catch { /* option inconnue ou format non lu : second essai sans option */ }
  try { return await createImageBitmap(fichier); } catch { throw new ErreurPhoto('photo_illisible'); }
}

/**
 * @param {File} fichier
 * @param {number} dejaOctets  octets déjà pris par les autres pages
 * @param {{typesSource?: string[], octetsMax?: number}} [limites]  photo de l'agrément (première demande) : JPEG et PNG seulement, 5 Mio
 * @returns {Promise<{type: number, octets: Uint8Array, largeur: number, hauteur: number, apercu: HTMLCanvasElement}>}
 */
export async function reencoder(fichier, dejaOctets = 0, { typesSource = null, octetsMax = OCTETS_MAX } = {}) {
  if (!(fichier instanceof Blob) || !/^image\//.test(fichier.type)) throw new ErreurPhoto('photo_type');
  if (typesSource && !typesSource.includes(fichier.type)) throw new ErreurPhoto('photo_type');
  if (fichier.size > SOURCE_MAX) throw new ErreurPhoto('photo_trop_lourde');
  const image = await decoder(fichier);
  try {
    const echelle = Math.min(1, COTE_MAX / Math.max(image.width, image.height));
    const largeur = Math.max(1, Math.round(image.width * echelle));
    const hauteur = Math.max(1, Math.round(image.height * echelle));
    const toile = document.createElement('canvas');
    toile.width = largeur; toile.height = hauteur;
    const c = toile.getContext('2d');
    c.fillStyle = '#FFFFFF'; c.fillRect(0, 0, largeur, hauteur);   // transparence aplatie en blanc
    c.drawImage(image, 0, 0, largeur, hauteur);
    let octets = null;
    for (const qualite of QUALITES) {
      const blob = await versBlob(toile, qualite);
      if (!blob || blob.type !== 'image/jpeg') throw new ErreurPhoto('photo_illisible');
      octets = new Uint8Array(await blob.arrayBuffer());
      if (dejaOctets + octets.length <= octetsMax) break;
    }
    if (!octets || dejaOctets + octets.length > octetsMax) throw new ErreurPhoto('photo_trop_lourde');
    const apercu = document.createElement('canvas');
    const e = Math.min(1, COTE_APERCU / Math.max(largeur, hauteur));
    apercu.width = Math.max(1, Math.round(largeur * e)); apercu.height = Math.max(1, Math.round(hauteur * e));
    apercu.getContext('2d').drawImage(toile, 0, 0, apercu.width, apercu.height);
    toile.width = 0; toile.height = 0;   // libère la mémoire de la grande image
    return { type: 1, octets, largeur, hauteur, apercu };   // type 1 = JPEG (format de l'enveloppe v1)
  } finally {
    image.close?.();
  }
}

/** Efface les octets d'une page (au mieux : le ramasse-miettes fait le reste). */
export const effacerPage = (page) => { page.octets?.fill(0); page.octets = null; };
