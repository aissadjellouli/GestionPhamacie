// Posé avant l'affichage (aucun script en ligne : la politique de sécurité l'interdit) : langue, sens d'écriture et thème, sans flash.
(() => {
  try {
    const racine = document.documentElement;
    const reglage = (cle) => { try { return localStorage.getItem(cle); } catch { return null; } };
    let langue = reglage('qarib.langue');
    if (!['fr', 'ar', 'en'].includes(langue)) {
      const navigateur = (navigator.language || 'fr').slice(0, 2).toLowerCase();
      langue = navigateur === 'ar' || navigateur === 'en' ? navigateur : 'fr';
    }
    racine.lang = langue;
    racine.dir = langue === 'ar' ? 'rtl' : 'ltr';
    const theme = reglage('qarib.theme');
    const sombre = theme === 'sombre' || (theme !== 'clair' && window.matchMedia('(prefers-color-scheme: dark)').matches);
    racine.setAttribute('data-theme', sombre ? 'sombre' : 'clair');
  } catch { /* valeurs par défaut du document */ }
})();
