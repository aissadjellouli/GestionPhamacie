// Interrupteurs de l'étape « Ordonnance et réservation » (plan P1-P2, décision D13). Rien d'autre n'est lu ici.
// actif : false = la vitrine reste exactement celle du lot P0 (aucun onglet « Mon compte », aucun module du patient chargé, aucun appel /api/patient).
// simule : true = les réponses viennent de js/simule.js, sur ce téléphone seulement, et rien n'est envoyé. Le simulateur suit le contrat réel
//          du service patient (contrat-api-ordonnance.md). À passer à false quand le service patient répond : un seul commutateur.
export const PATIENT = Object.freeze({ actif: false, simule: true });

// Versions des textes que le patient accepte (tracées avec le consentement, § 5.4 : « consentement … avec version »).
// À CHANGER à chaque modification du texte correspondant (fr, ar, en), après relecture du juriste (loi 18-07). Textes exacts :
// Pharma.Patient/Comptes/TextesConsentement.cs (servis par GET /consentements/textes avec leur empreinte SHA-256, 2026-12-13).
// Le service refuse (422 version_obsolete) toute version différente de la sienne (réglage Patient:Textes:Version*, défaut « 2026-12-13-1 ») :
// les deux côtés doivent être changés ensemble.
export const VERSIONS = Object.freeze({ compte: '2026-12-13-1', ordonnance: '2026-12-13-1', avertissement_psychotrope: '2026-12-13-1' });

// Version légère, première demande d'adhésion (demande.html) : version du texte accepté par le pharmacien. Elle doit être celle du service
// patient (réglage Patient:Demandes:VersionTexte, défaut « 2026-12-10-1 ») : la page refuse d'envoyer si le service en annonce une autre.
export const VERSION_DEMANDE = '2026-12-10-1';
