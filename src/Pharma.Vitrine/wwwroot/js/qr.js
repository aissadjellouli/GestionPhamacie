// Code QR (ISO 18004) sans bibliothèque : mode octets, correction d'erreur M, versions 1 à 10 (jusqu'à 213 octets), 8 masques.
// Sert à montrer au comptoir le QR d'activation du compte (et plus tard celui des codes de retrait). Rien n'est envoyé : le dessin est fait sur le téléphone.

// version : [octets de correction par bloc, [[nombre de blocs, octets de données par bloc], …]]
const BLOCS = {
  1: [10, [[1, 16]]], 2: [16, [[1, 28]]], 3: [26, [[1, 44]]], 4: [18, [[2, 32]]], 5: [24, [[2, 43]]],
  6: [16, [[4, 27]]], 7: [18, [[4, 31]]], 8: [22, [[2, 38], [2, 39]]], 9: [22, [[3, 36], [2, 37]]], 10: [26, [[4, 43], [1, 44]]],
};
const ALIGNEMENT = { 1: [], 2: [6, 18], 3: [6, 22], 4: [6, 26], 5: [6, 30], 6: [6, 34], 7: [6, 22, 38], 8: [6, 24, 42], 9: [6, 26, 46], 10: [6, 28, 50] };
const BITS_RESTANTS = { 1: 0, 2: 7, 3: 7, 4: 7, 5: 7, 6: 7, 7: 0, 8: 0, 9: 0, 10: 0 };
export const QR_OCTETS_MAX = 213;

// Corps de Galois GF(256), polynôme 0x11D
const EXP = new Uint8Array(512);
const LOG = new Uint8Array(256);
for (let i = 0, x = 1; i < 255; i++) { EXP[i] = x; LOG[x] = i; x <<= 1; if (x & 0x100) x ^= 0x11D; }
for (let i = 255; i < 512; i++) EXP[i] = EXP[i - 255];
const mul = (a, b) => (a === 0 || b === 0 ? 0 : EXP[LOG[a] + LOG[b]]);

function octetsCorrection(donnees, n) {
  let gen = [1];
  for (let i = 0; i < n; i++) {
    const suite = new Array(gen.length + 1).fill(0);
    for (let j = 0; j < gen.length; j++) { suite[j] ^= gen[j]; suite[j + 1] ^= mul(gen[j], EXP[i]); }
    gen = suite;
  }
  const reste = new Array(n).fill(0);
  for (const octet of donnees) {
    const f = octet ^ reste.shift();
    reste.push(0);
    if (f) for (let i = 0; i < n; i++) reste[i] ^= mul(gen[i + 1], f);
  }
  return reste;
}

function codesMots(octets, version) {
  const [ecc, groupes] = BLOCS[version];
  const capacite = groupes.reduce((s, [nb, d]) => s + nb * d, 0);
  const bits = [];
  const poser = (valeur, n) => { for (let i = n - 1; i >= 0; i--) bits.push((valeur >>> i) & 1); };
  poser(0b0100, 4);
  poser(octets.length, version < 10 ? 8 : 16);
  for (const o of octets) poser(o, 8);
  for (let i = 0; i < 4 && bits.length < capacite * 8; i++) bits.push(0);
  while (bits.length % 8 !== 0) bits.push(0);
  for (let pad = 0xEC; bits.length < capacite * 8; pad = pad === 0xEC ? 0x11 : 0xEC) poser(pad, 8);
  const donnees = [];
  for (let i = 0; i < bits.length; i += 8) donnees.push(parseInt(bits.slice(i, i + 8).join(''), 2));
  const blocs = [];
  let p = 0;
  for (const [nb, d] of groupes) for (let i = 0; i < nb; i++) { const bloc = donnees.slice(p, p + d); p += d; blocs.push({ bloc, ecc: octetsCorrection(bloc, ecc) }); }
  const sortie = [];
  const maxD = Math.max(...blocs.map((b) => b.bloc.length));
  for (let i = 0; i < maxD; i++) for (const b of blocs) if (i < b.bloc.length) sortie.push(b.bloc[i]);
  for (let i = 0; i < ecc; i++) for (const b of blocs) sortie.push(b.ecc[i]);
  return sortie;
}

const MASQUES = [
  (r, c) => (r + c) % 2 === 0,
  (r) => r % 2 === 0,
  (r, c) => c % 3 === 0,
  (r, c) => (r + c) % 3 === 0,
  (r, c) => (Math.floor(r / 2) + Math.floor(c / 3)) % 2 === 0,
  (r, c) => ((r * c) % 2) + ((r * c) % 3) === 0,
  (r, c) => (((r * c) % 2) + ((r * c) % 3)) % 2 === 0,
  (r, c) => ((((r + c) % 2) + ((r * c) % 3)) % 2) === 0,
];

function bitsFormat(masque) {   // niveau M = 00
  const d = masque;
  let r = d << 10;
  for (let i = 14; i >= 10; i--) if ((r >>> i) & 1) r ^= 0x537 << (i - 10);
  return ((d << 10) | r) ^ 0x5412;
}

function penalite(m, taille) {
  let p = 0;
  for (let sens = 0; sens < 2; sens++) {
    for (let a = 0; a < taille; a++) {
      let serie = 1;
      let historique = '';
      for (let b = 0; b < taille; b++) {
        const v = sens === 0 ? m[a][b] : m[b][a];
        historique += v ? '1' : '0';
        if (b > 0) {
          const avant = sens === 0 ? m[a][b - 1] : m[b - 1][a];
          if (v === avant) { serie++; if (serie === 5) p += 3; else if (serie > 5) p += 1; } else serie = 1;
        }
      }
      const re = /(?=(10111010000|00001011101))/g;
      while (re.exec(historique)) { p += 40; re.lastIndex++; }
    }
  }
  for (let y = 0; y < taille - 1; y++) for (let x = 0; x < taille - 1; x++) {
    const v = m[y][x];
    if (v === m[y][x + 1] && v === m[y + 1][x] && v === m[y + 1][x + 1]) p += 3;
  }
  let noirs = 0;
  for (const ligne of m) for (const v of ligne) if (v) noirs++;
  p += Math.floor(Math.abs((noirs * 100) / (taille * taille) - 50) / 5) * 10;
  return p;
}

/** Matrice du QR (tableau de lignes de booléens, vrai = module sombre) pour un texte UTF-8. masqueImpose (0 à 7) : essais seulement. */
export function qrMatrice(texte, masqueImpose = -1) {
  const octets = new TextEncoder().encode(texte);
  let version = 0;
  for (let v = 1; v <= 10; v++) {
    const cap = BLOCS[v][1].reduce((s, [nb, d]) => s + nb * d, 0) * 8 - 4 - (v < 10 ? 8 : 16);
    if (octets.length * 8 <= cap) { version = v; break; }
  }
  if (version === 0) throw new RangeError('qr_trop_long');
  const taille = 17 + 4 * version;
  const mots = codesMots(octets, version);
  const base = Array.from({ length: taille }, () => new Array(taille).fill(false));
  const fonction = Array.from({ length: taille }, () => new Array(taille).fill(false));
  const poser = (x, y, v) => { base[y][x] = v; fonction[y][x] = true; };

  for (let i = 0; i < taille; i++) { poser(6, i, i % 2 === 0); poser(i, 6, i % 2 === 0); }
  for (const [cx, cy] of [[3, 3], [taille - 4, 3], [3, taille - 4]]) {
    for (let dy = -4; dy <= 4; dy++) for (let dx = -4; dx <= 4; dx++) {
      const d = Math.max(Math.abs(dx), Math.abs(dy));
      const x = cx + dx; const y = cy + dy;
      if (x >= 0 && x < taille && y >= 0 && y < taille) poser(x, y, d !== 2 && d !== 4);
    }
  }
  const pos = ALIGNEMENT[version];
  for (let i = 0; i < pos.length; i++) for (let j = 0; j < pos.length; j++) {
    if ((i === 0 && j === 0) || (i === 0 && j === pos.length - 1) || (i === pos.length - 1 && j === 0)) continue;
    for (let dy = -2; dy <= 2; dy++) for (let dx = -2; dx <= 2; dx++) poser(pos[i] + dx, pos[j] + dy, Math.max(Math.abs(dx), Math.abs(dy)) !== 1);
  }
  const ecrireFormat = (m, masque) => {
    const f = bitsFormat(masque);
    const b = (i) => ((f >>> i) & 1) === 1;
    for (let i = 0; i <= 5; i++) m[i][8] = b(i);
    m[7][8] = b(6); m[8][8] = b(7); m[8][7] = b(8);
    for (let i = 9; i < 15; i++) m[8][14 - i] = b(i);
    for (let i = 0; i < 8; i++) m[8][taille - 1 - i] = b(i);
    for (let i = 8; i < 15; i++) m[taille - 15 + i][8] = b(i);
    m[taille - 8][8] = true;
  };
  ecrireFormat(base, 0);
  // zones réservées du format (les deux copies) et module sombre
  for (let i = 0; i <= 8; i++) { fonction[i][8] = true; fonction[8][i] = true; }
  for (let i = 0; i < 8; i++) { fonction[8][taille - 1 - i] = true; fonction[taille - 1 - i][8] = true; }
  fonction[taille - 8][8] = true;
  if (version >= 7) {
    let reste = version;
    for (let i = 0; i < 12; i++) reste = (reste << 1) ^ ((reste >>> 11) * 0x1F25);
    const bits = (version << 12) | reste;
    for (let i = 0; i < 18; i++) {
      const v = ((bits >>> i) & 1) === 1;
      const a = taille - 11 + (i % 3); const b = Math.floor(i / 3);
      poser(a, b, v); poser(b, a, v);
    }
  }
  // données en zigzag
  let k = 0;
  const total = mots.length * 8;
  for (let droite = taille - 1; droite >= 1; droite -= 2) {
    if (droite === 6) droite = 5;
    for (let vert = 0; vert < taille; vert++) for (let j = 0; j < 2; j++) {
      const x = droite - j;
      const y = ((droite + 1) & 2) === 0 ? taille - 1 - vert : vert;
      if (!fonction[y][x] && k < total) { base[y][x] = ((mots[k >>> 3] >>> (7 - (k & 7))) & 1) === 1; k++; }
    }
  }
  let meilleure = null;
  let meilleurScore = Infinity;
  for (let masque = 0; masque < 8; masque++) {
    if (masqueImpose >= 0 && masque !== masqueImpose) continue;
    const m = base.map((l) => l.slice());
    for (let y = 0; y < taille; y++) for (let x = 0; x < taille; x++) if (!fonction[y][x] && MASQUES[masque](y, x)) m[y][x] = !m[y][x];
    ecrireFormat(m, masque);
    const score = penalite(m, taille);
    if (score < meilleurScore) { meilleurScore = score; meilleure = m; }
  }
  return meilleure;
}

/** Élément canvas du QR (zone blanche de 4 modules comprise, modules de 8 points) : dessiné par le DOM, aucun HTML interprété, aucune image externe. */
export function qrCanvas(texte, etiquette) {
  const m = qrMatrice(texte);
  const module = 8;
  const n = (m.length + 8) * module;
  const toile = document.createElement('canvas');
  toile.width = n; toile.height = n;
  toile.className = 'pat-qr';
  toile.setAttribute('role', 'img');
  toile.setAttribute('aria-label', etiquette);
  const c = toile.getContext('2d');
  c.fillStyle = '#FFFFFF'; c.fillRect(0, 0, n, n);
  c.fillStyle = '#000000';
  for (let y = 0; y < m.length; y++) for (let x = 0; x < m.length; x++) if (m[y][x]) c.fillRect((x + 4) * module, (y + 4) * module, module, module);
  return toile;
}
