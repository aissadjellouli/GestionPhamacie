// Première demande d'adhésion d'une officine (version légère, sous-lot 1f).
// 1. Le jeton du lien est lu dans le fragment de l'adresse (#…), puis effacé de la barre d'adresse et de l'historique ; il reste en mémoire.
// 2. Le service patient dit si le lien vaut, et rend la clé publique de l'éditeur. La page recalcule elle-même l'identifiant de cette clé et
//    exige que le pharmacien saisisse l'empreinte reçue dans le courriel du code : si elles diffèrent, RIEN n'est envoyé.
// 3. La photo de l'agrément (JPEG ou PNG) est redessinée par le navigateur (métadonnées et position GPS retirées), puis chiffrée ici pour la
//    clé de l'éditeur (domaine « tracodex-agrement-v1 ») : le service patient ne la voit jamais en clair. Octets effacés après l'envoi.

import { h, norm } from './util.js';
import { charger, t, langue, LANGUES, fmtDateHeure } from './i18n.js';
import { get, ErreurApi } from './api.js';
import { VERSION_DEMANDE } from './config.js';
import { cleId, depuisBase64Url, chiffrerEnveloppe, INFO_AGREMENT, ErreurChiffrement } from './chiffrement.js';
import { reencoder, effacerPage, ErreurPhoto } from './photo.js';
import { consulterLien, deposer, envoyerEnveloppe } from './api-demande.js';

const TYPES_SOURCE = ['image/jpeg', 'image/png'];
const PHOTO_MAX = 5 * 1024 * 1024;
const JETON = /^[A-Za-z0-9_-]{43}$/;

const principal = () => document.getElementById('principal');
let jeton = null;
let lien = null;
let page = null;   // photo redessinée : { type, octets, apercu }
let referentiel = null;

/** Jeton du fragment, puis fragment effacé (barre d'adresse et historique) : il ne sera ni copié ni envoyé avec la page. */
function lireJeton() {
  const brut = location.hash.startsWith('#') ? location.hash.slice(1) : '';
  try { history.replaceState(null, '', location.pathname); } catch { /* navigateur ancien : le fragment reste affiché */ }
  return JETON.test(brut) ? brut : null;
}

const hex = (octets) => Array.from(octets, (o) => o.toString(16).padStart(2, '0')).join('');

function afficher(...enfants) {
  const m = principal();
  m.replaceChildren(...enfants.flat());
  m.focus();
}

function message(cle, classe = 'bandeau-erreur') {
  return h('p', { class: classe, role: classe === 'bandeau-erreur' ? 'alert' : 'status' }, t(cle));
}

function menuLangues() {
  const nav = document.getElementById('langues');
  nav.replaceChildren(...LANGUES.map((l) => h('button', {
    type: 'button', class: 'btn btn-langue', lang: l, 'aria-pressed': String(l === langue()),
    onclick: async () => {
      try { localStorage.setItem('qarib.langue', l); } catch { /* stockage refusé */ }
      await charger(l);
      document.title = t('dem.titre');
      document.getElementById('marque-nom').textContent = t('dem.titre');
      menuLangues();
      if (lien) formulaire(); else if (!jeton) afficher(message('dem.lien_invalide'));
    },
  }, { fr: 'Français', ar: 'العربية', en: 'English' }[l])));
}

/** Wilayas et communes du site public ; null si le site ne les sert pas (site fermé au public, sans instantané, ou trop de requêtes). */
async function chargerReferentiel() {
  referentiel ??= get('/referentiel').then(({ data }) => (data?.wilayas?.length && data?.communes?.length ? data : null)).catch(() => null);
  const ref = await referentiel;
  if (!ref) referentiel = null;   // échec jamais gardé : « Réessayer » relance la requête
  return ref;
}

/** Sans liste des wilayas, le formulaire n'est pas affiché (le pharmacien ne saisirait rien pour rien) : message et « Réessayer ». */
function referentielIndisponible() {
  afficher(h('section', { class: 'panneau', 'aria-labelledby': 'titre-demande' },
    h('h1', { id: 'titre-demande', tabindex: '-1' }, t('dem.titre')),
    message('dem.referentiel_indisponible'),
    h('div', { class: 'actions' }, h('button', { type: 'button', class: 'btn btn-principal', onclick: () => formulaire() }, t('reessayer')))));
}

const nomLocal = (o) => (langue() === 'ar' && o.nomAr ? o.nomAr : o.nom);

function champ(id, cle, entree, aide) {
  return h('div', { class: 'champ' },
    h('label', { for: id, class: entree.required !== false ? 'requis' : null }, t(cle)),
    entree,
    aide ? h('small', { class: 'aide', id: id + '-aide' }, t(aide)) : null);
}

const saisie = (id, attributs = {}) => h('input', { id, name: id, required: true, autocomplete: 'off', ...attributs });

const RESULTATS_MAX = 60;

/**
 * Champ à autocomplétion (motif « combobox » ARIA 1.2) : on tape, la liste se filtre (sans accents, français ou arabe), on choisit à la
 * souris ou au clavier (flèches, Entrée, Échap). La valeur retenue (code de wilaya, identifiant de commune) est dans un champ caché
 * #<id> lu à l'envoi ; un texte tapé sans choix dans la liste rend le champ invalide (« choisissez dans la liste »).
 */
function autocompletion(id, elements) {
  const saisieId = id + '-saisie';
  const cache = h('input', { type: 'hidden', id, name: id });
  const liste = h('ul', { class: 'liste-choix', id: id + '-liste', role: 'listbox', hidden: true });
  const entree = h('input', {
    id: saisieId, type: 'text', required: true, role: 'combobox', autocomplete: 'off', spellcheck: 'false', dir: 'auto',
    'aria-autocomplete': 'list', 'aria-expanded': 'false', 'aria-controls': liste.id, 'aria-describedby': saisieId + '-aide',
  });
  let trouves = [];
  let actif = -1;
  const api = { surChoix: null };

  const fermer = () => { liste.hidden = true; entree.setAttribute('aria-expanded', 'false'); entree.removeAttribute('aria-activedescendant'); actif = -1; };
  const marquer = (n) => {
    actif = n;
    [...liste.children].forEach((li, i) => li.setAttribute('aria-selected', String(i === n)));
    const li = liste.children[n];
    if (li) { entree.setAttribute('aria-activedescendant', li.id); li.scrollIntoView({ block: 'nearest' }); } else entree.removeAttribute('aria-activedescendant');
  };
  const retenir = (e) => {
    cache.value = e ? e.valeur : '';
    if (e) entree.value = e.libelle;
    entree.setCustomValidity(e || !entree.value.trim() ? '' : t('dem.choisir_liste'));
    fermer();
    api.surChoix?.();
  };
  const ouvrir = () => {
    if (entree.disabled) return;
    const mot = norm(entree.value);
    const tous = elements();
    const exact = tous.find((e) => e.valeur === cache.value && e.libelle === entree.value);
    trouves = (exact || !mot ? tous : tous.filter((e) => e.cle.includes(mot) || norm(e.libelle).includes(mot))).slice(0, RESULTATS_MAX);
    liste.replaceChildren(...(trouves.length
      ? trouves.map((e, i) => h('li', { id: `${id}-option-${i}`, role: 'option', 'aria-selected': 'false', dir: 'auto',
        onmousedown: (ev) => { ev.preventDefault(); retenir(e); } }, e.libelle))
      : [h('li', { class: 'vide', role: 'option', 'aria-disabled': 'true' }, t('dem.aucun_resultat'))]));
    liste.hidden = false;
    entree.setAttribute('aria-expanded', 'true');
    marquer(-1);
  };

  entree.addEventListener('input', () => {
    if (cache.value) { cache.value = ''; api.surChoix?.(); }
    entree.setCustomValidity(entree.value.trim() ? t('dem.choisir_liste') : '');
    ouvrir();
  });
  entree.addEventListener('focus', ouvrir);
  entree.addEventListener('click', () => { if (liste.hidden) ouvrir(); });
  entree.addEventListener('blur', () => {
    // un seul résultat qui correspond au texte tapé : retenu sans clic
    if (!cache.value && trouves.length === 1 && entree.value.trim()) retenir(trouves[0]); else fermer();
  });
  entree.addEventListener('keydown', (ev) => {
    if (ev.key === 'ArrowDown' || ev.key === 'ArrowUp') {
      ev.preventDefault();
      if (liste.hidden) { ouvrir(); return; }
      if (!trouves.length) return;
      marquer(ev.key === 'ArrowDown' ? (actif + 1) % trouves.length : (actif <= 0 ? trouves.length : actif) - 1);
    } else if (ev.key === 'Enter' && !liste.hidden) {
      ev.preventDefault();   // Entrée choisit, elle n'envoie pas le formulaire
      if (actif >= 0) retenir(trouves[actif]); else if (trouves.length === 1) retenir(trouves[0]);
    } else if (ev.key === 'Escape' && !liste.hidden) { ev.preventDefault(); fermer(); }
  });

  return Object.assign(api, {
    valeur: () => cache.value,
    vider: () => { cache.value = ''; entree.value = ''; entree.setCustomValidity(''); trouves = []; fermer(); },
    activer: (oui) => { entree.disabled = !oui; },
    champ: (cle, aide) => h('div', { class: 'champ' },
      h('label', { for: saisieId, class: 'requis' }, t(cle)), h('div', { class: 'champ-choix' }, entree, liste), cache,
      h('small', { class: 'aide', id: saisieId + '-aide' }, t(aide))),
  });
}

async function formulaire() {
  const ref = await chargerReferentiel();
  if (!ref) { referentielIndisponible(); return; }
  const wilayas = [...ref.wilayas].sort((a, b) => a.code.localeCompare(b.code, 'en', { numeric: true }));
  // Wilaya toujours affichée avec son code ET son nom ; recherche sur le code, le nom français et le nom arabe
  const choixWilaya = autocompletion('wilaya', () => wilayas.map((w) => ({
    valeur: w.code, libelle: `${w.code} · ${nomLocal(w)}`, cle: `${w.code} ${norm(w.nom)} ${norm(w.nomAr)}`,
  })));
  const choixCommune = autocompletion('commune', () => ref.communes.filter((c) => c.wilaya === choixWilaya.valeur())
    .sort((a, b) => nomLocal(a).localeCompare(nomLocal(b), langue()))
    .map((c) => ({ valeur: String(c.id), libelle: nomLocal(c), cle: `${norm(c.nom)} ${norm(c.nomAr)}` })));
  choixCommune.activer(false);
  choixWilaya.surChoix = () => { choixCommune.vider(); choixCommune.activer(Boolean(choixWilaya.valeur())); };

  const apercu = h('div', { class: 'demande-apercu', id: 'apercu', 'aria-live': 'polite' });
  const photo = h('input', { id: 'photo', name: 'photo', type: 'file', accept: TYPES_SOURCE.join(','), required: true, 'aria-describedby': 'photo-aide' });
  photo.addEventListener('change', async () => {
    if (page) { effacerPage(page); page = null; }
    apercu.replaceChildren();
    const fichier = photo.files?.[0];
    if (!fichier) return;
    try {
      page = await reencoder(fichier, 0, { typesSource: TYPES_SOURCE, octetsMax: PHOTO_MAX });
      apercu.replaceChildren(page.apercu);
    } catch (e) {
      photo.value = '';
      apercu.replaceChildren(message(e instanceof ErreurPhoto ? 'dem.' + e.code : 'dem.photo_illisible'));
    }
  });

  const formule = (valeur) => h('label', { class: 'case' },
    h('input', { type: 'radio', name: 'formule', value: valeur, required: true }), h('span', null, t(valeur === 'legere' ? 'dem.formule_legere' : 'dem.formule_complete')));
  const erreur = h('div', { id: 'erreur', 'aria-live': 'assertive' });
  const progression = h('p', { class: 'bandeau', id: 'progression', role: 'status', hidden: true });
  const envoyer = h('button', { type: 'submit', class: 'btn btn-principal' }, t('dem.envoyer'));

  const form = h('form', { class: 'panneau demande-formulaire', novalidate: true, 'aria-labelledby': 'titre-demande' },
    h('h1', { id: 'titre-demande', tabindex: '-1' }, t('dem.titre')),
    h('p', { class: 'bandeau', role: 'status' }, t('dem.lien_pour', { indice: lien.indice, fin: fmtDateHeure(lien.expireLe) })),
    h('fieldset', { class: 'demande-groupe' }, h('legend', null, t('dem.formule')), formule('legere'), formule('complete')),
    h('fieldset', { class: 'demande-groupe demande-grille' }, h('legend', null, t('dem.officine')),
      champ('nom', 'dem.nom', saisie('nom', { minlength: 2, maxlength: 120 })),
      champ('adresse', 'dem.adresse', saisie('adresse', { minlength: 5, maxlength: 300 })),
      choixWilaya.champ('dem.wilaya', 'dem.wilaya_aide'),
      choixCommune.champ('dem.commune', 'dem.commune_aide'),
      champ('telephone', 'dem.telephone', saisie('telephone', { type: 'tel', inputmode: 'tel', maxlength: 20 }))),
    h('fieldset', { class: 'demande-groupe demande-grille' }, h('legend', null, t('dem.titulaire')),
      champ('titulaire', 'dem.titulaire_nom', saisie('titulaire', { minlength: 2, maxlength: 120 })),
      champ('telephone-titulaire', 'dem.titulaire_telephone', saisie('telephone-titulaire', { type: 'tel', inputmode: 'tel', maxlength: 20, required: false }))),
    h('fieldset', { class: 'demande-groupe' }, h('legend', null, t('dem.agrement')),
      champ('agrement', 'dem.agrement_numero', saisie('agrement', { minlength: 3, maxlength: 40 })),
      champ('photo', 'dem.photo', photo, 'dem.photo_aide'),
      apercu),
    h('fieldset', { class: 'demande-groupe demande-grille' }, h('legend', null, t('dem.confirmation')),
      champ('code', 'dem.code', saisie('code', { inputmode: 'numeric', pattern: '[0-9]{6}', maxlength: 6, autocomplete: 'one-time-code', dir: 'ltr' }), 'dem.code_aide'),
      champ('empreinte', 'dem.empreinte', saisie('empreinte', { maxlength: 19, pattern: '[0-9a-fA-F]{4}([ \\-]?[0-9a-fA-F]{4}){3}', dir: 'ltr', spellcheck: 'false' }), 'dem.empreinte_aide')),
    lien.essaisRestants < 5 ? h('p', { class: 'bandeau-attention' }, t('dem.essais_restants', { n: lien.essaisRestants })) : null,
    h('label', { class: 'case' }, h('input', { type: 'checkbox', id: 'accord', name: 'accord', required: true }), h('span', null, t('dem.accord'))),
    erreur, progression, h('div', { class: 'actions' }, envoyer));

  form.addEventListener('submit', async (ev) => {
    ev.preventDefault();
    erreur.replaceChildren();
    const v = (id) => form.querySelector('#' + id)?.value.trim() ?? '';
    const choixFormule = form.querySelector('input[name="formule"]:checked')?.value;
    // wilaya et commune : valeurs dans des champs cachés, que le navigateur ne contrôle pas ; exigées ici
    if (!choixWilaya.valeur() || !choixCommune.valeur()) {
      const vide = form.querySelector(choixWilaya.valeur() ? '#commune-saisie' : '#wilaya-saisie');
      if (vide.value.trim()) vide.setCustomValidity(t('dem.choisir_liste'));
    }
    if (!form.checkValidity() || !choixFormule || !page || !choixWilaya.valeur() || !choixCommune.valeur()) {
      erreur.replaceChildren(message(page ? 'dem.incomplet' : 'dem.photo_manquante'));
      form.reportValidity();
      return;
    }
    envoyer.disabled = true;
    let enveloppe = null;
    try {
      // Clé de l'éditeur : l'identifiant est recalculé ici, et l'empreinte saisie (courriel du code) doit lui être ÉGALE (16 caractères,
      // 64 bits ; audit 1e : 8 caractères se fabriquaient par force brute) ; espaces et tirets de la saisie ignorés
      const publique = depuisBase64Url(lien.cle.publique);
      const id = hex(await cleId(publique));
      const saisie = v('empreinte').replace(/[\s-]/g, '').toLowerCase();
      if (id !== lien.cle.id || id.length !== 16 || saisie !== id) {
        erreur.replaceChildren(message('dem.empreinte_fausse'));
        return;
      }
      if (lien.versionTexte !== VERSION_DEMANDE) { erreur.replaceChildren(message('dem.page_ancienne')); return; }
      enveloppe = await chiffrerEnveloppe([{ type: page.type, octets: page.octets }], { clePublique: lien.cle.publique }, {}, INFO_AGREMENT);
      const morceaux = Math.max(1, Math.ceil(enveloppe.length / lien.tailleMorceauMax));
      const depot = await deposer({
        jeton, code: v('code'), formule: choixFormule, versionTexte: VERSION_DEMANDE,
        officine: { nom: v('nom'), adresse: v('adresse'), wilaya: v('wilaya'), communeId: Number(v('commune')), telephone: v('telephone') },
        titulaire: { nom: v('titulaire'), telephone: v('telephone-titulaire') || null },
        piece: { nature: 'agrement', numero: v('agrement'), taille: enveloppe.length, morceaux },
      });
      progression.hidden = false;
      const fin = await envoyerEnveloppe(depot.id, depot.secret, enveloppe, depot.tailleMorceauMax,
        (n, total) => { progression.textContent = t('dem.envoi', { n, total }); });
      if (!fin?.complet) throw new ErreurApi('erreur', 0);
      effacerPage(page); page = null; jeton = null; lien = null;
      afficher(h('section', { class: 'panneau' }, h('h1', { tabindex: '-1' }, t('dem.recue_titre')), h('p', null, t('dem.recue'))));
    } catch (e) {
      progression.hidden = true;
      const code = e instanceof ErreurApi ? e.code : e instanceof ErreurChiffrement ? 'cle_invalide' : 'erreur';
      if (code === 'code_faux') { lien.essaisRestants = Math.max(0, lien.essaisRestants - 1); }
      if (code === 'lien_bloque' || code === 'lien_invalide') { afficher(message('dem.' + code)); lien = null; return; }
      const cle = `dem.err_${code}`;
      erreur.replaceChildren(message(t(cle) !== cle ? cle : code.startsWith('champ_') ? 'dem.err_champ' : 'dem.err_erreur'));
      if (code === 'code_faux') erreur.append(h('p', { class: 'bandeau-attention' }, t('dem.essais_restants', { n: lien.essaisRestants })));
    } finally {
      enveloppe?.fill(0);
      envoyer.disabled = false;
    }
  });
  afficher(form);
}

async function demarrer() {
  await charger(document.documentElement.lang);
  document.title = t('dem.titre');
  document.getElementById('marque-nom').textContent = t('dem.titre');
  document.getElementById('saut').textContent = t('aller_contenu');
  menuLangues();
  jeton = lireJeton();
  if (!jeton) { afficher(message('dem.lien_invalide')); return; }
  try {
    lien = await consulterLien(jeton);
  } catch (e) {
    afficher(message(e instanceof ErreurApi && e.code !== 'lien_invalide'
      ? (e.statut === 503 ? 'dem.err_service_ferme' : e.statut === 429 ? 'dem.err_trop_de_requetes' : 'dem.err_reseau') : 'dem.lien_invalide'));
    return;
  }
  await formulaire();
}

demarrer();
