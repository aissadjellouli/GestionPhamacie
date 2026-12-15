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

// Effet d'appui (titulaire, 2026-12-15 : « ça le fait reculer puis avancer en bronze, à faire sur tous les boutons ») : au relâchement
// (pointerup, ou Entrée et Espace au clavier), la classe « appui-relache » est reposée sur le bouton pour rejouer l'avance en bronze
// (animation CSS de 250 ms, feuille de style), même sur un bouton déjà focalisé ; elle est retirée à la fin de l'animation. L'état
// enfoncé pendant l'appui est en CSS seul (:active). Bouton inactif : rien.
(function () {
  var CIBLES = "button, a[href], summary, [role='button'], [role='tab'], .puce, .etiquette-caisse, .carte-role";
  function rejouer(evenement) {
    var cible = evenement.target && evenement.target.closest ? evenement.target.closest(CIBLES) : null;
    if (!cible || cible.matches(":disabled, [aria-disabled='true']")) return;
    cible.classList.remove("appui-relache");
    void cible.offsetWidth;   // relance l'animation même si la classe était encore posée
    cible.classList.add("appui-relache");
    setTimeout(function () { cible.classList.remove("appui-relache"); }, 600);   // si l'animation ne démarre pas (mouvement réduit)
  }
  document.addEventListener("pointerup", rejouer, true);
  document.addEventListener("keyup", function (e) { if (e.key === "Enter" || e.key === " ") rejouer(e); }, true);
  document.addEventListener("animationend", function (e) {
    if (e.animationName && e.animationName.indexOf("appui-bronze") === 0 && e.target.classList) e.target.classList.remove("appui-relache");
  }, true);
})();
