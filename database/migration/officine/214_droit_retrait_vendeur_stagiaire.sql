-- =====================================================================
-- 214 -- Tracodex Qarib, retrait par code à la caisse : le droit « patients.retirer » est donné par défaut aux rôles qui vendent déjà
--   (décision du titulaire, 2026-12-05). Le script 212 l'avait réservé au titulaire et au pharmacien assistant.
--   * Rôles de départ qui vendent (droit caisse.vendre, script 006) : vendeur et stagiaire reçoivent patients.retirer. Titulaire et pharmacien
--     assistant l'ont déjà (212). Un rôle créé depuis par le titulaire n'est jamais touché : ses droits restent son choix.
--   * Donné UNE SEULE FOIS : le libellé du droit sert de marqueur (le libellé du 212 est remplacé par le nouveau). Une réexécution ne rend donc
--     jamais le droit à un rôle auquel le titulaire l'a retiré depuis. Le droit reste délégable (Administration › Utilisateurs et droits).
--   * Numéro 213 : réservé aux promotions Tracodex Qarib (jamais pris par un autre lot) ; ce script prend le suivant libre.
--   Aucune table créée, aucune donnée supprimée, aucun autre droit modifié.
--   Retour : retour/214_droit_retrait_vendeur_stagiaire_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 212.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.role_permission') IS NULL OR NOT EXISTS (SELECT 1 FROM permission WHERE code = 'patients.retirer') THEN
        RAISE EXCEPTION 'Droit patients.retirer absent : passer 212_ordonnances_patients_reception_locale.sql avant 214. Rien n''a été modifié.';
    END IF;
END $prerequis$;

DO $droit$
DECLARE
    ancien CONSTANT text := 'Retirer une réservation Tracodex Qarib à la caisse par son code';
    nouveau CONSTANT text := 'Retirer une réservation Tracodex Qarib à la caisse par son code (vendeur et stagiaire par défaut)';
BEGIN
    -- Libellé du 212 encore là : premier passage. Libellé déjà remplacé (ou changé à la main) : rien n'est donné de nouveau.
    IF EXISTS (SELECT 1 FROM permission WHERE code = 'patients.retirer' AND libelle = ancien) THEN
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'patients.retirer' FROM role r WHERE r.code IN ('vendeur', 'stagiaire')
        ON CONFLICT DO NOTHING;
        UPDATE permission SET libelle = nouveau WHERE code = 'patients.retirer' AND libelle = ancien;
    END IF;
END $droit$;
