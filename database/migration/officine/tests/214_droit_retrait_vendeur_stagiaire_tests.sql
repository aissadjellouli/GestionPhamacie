-- =====================================================================
-- Tests du script 214 (droit patients.retirer donné au vendeur et au stagiaire) et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, sur une base où les scripts 001 à 212 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/214_droit_retrait_vendeur_stagiaire_tests.sql
-- Premier passage : vendeur et stagiaire reçoivent le droit, titulaire et assistant le gardent, aucun autre droit n'est touché ; rejeu sans
-- effet ; un droit retiré ensuite n'est PAS rendu par une réexécution ; retour (droit retiré, libellé du 212) puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

-- État de départ forcé : comme après le 212 (libellé d'origine, droit au titulaire et à l'assistant seulement)
UPDATE permission SET libelle = 'Retirer une réservation Tracodex Qarib à la caisse par son code' WHERE code = 'patients.retirer';
DELETE FROM role_permission WHERE permission_code = 'patients.retirer' AND role_id IN (SELECT id FROM role WHERE code IN ('vendeur', 'stagiaire'));
CREATE TEMP TABLE avant AS SELECT r.code AS role, count(*) AS n FROM role_permission rp JOIN role r ON r.id = rp.role_id
    WHERE rp.permission_code <> 'patients.retirer' GROUP BY r.code;

\ir ../214_droit_retrait_vendeur_stagiaire.sql
\ir ../214_droit_retrait_vendeur_stagiaire.sql

DO $$
BEGIN
    ASSERT (SELECT count(*) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'patients.retirer' AND r.code IN ('titulaire', 'assistant', 'vendeur', 'stagiaire')) = 4, 'les quatre rôles de départ ont le droit';
    ASSERT (SELECT libelle FROM permission WHERE code = 'patients.retirer') LIKE '%(vendeur et stagiaire par défaut)', 'libellé marqueur posé';
    ASSERT (SELECT count(*) FROM permission WHERE code = 'patients.retirer') = 1, 'une seule permission';
    ASSERT NOT EXISTS (SELECT 1 FROM (SELECT r.code AS role, count(*) AS n FROM role_permission rp JOIN role r ON r.id = rp.role_id
                       WHERE rp.permission_code <> 'patients.retirer' GROUP BY r.code) x
                       LEFT JOIN avant a ON a.role = x.role WHERE a.n IS DISTINCT FROM x.n), 'aucun autre droit modifié';
END $$;

-- Le titulaire retire le droit au vendeur : une réexécution ne le lui rend pas
DELETE FROM role_permission WHERE permission_code = 'patients.retirer' AND role_id = (SELECT id FROM role WHERE code = 'vendeur');
\ir ../214_droit_retrait_vendeur_stagiaire.sql
DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE rp.permission_code = 'patients.retirer' AND r.code = 'vendeur'),
        'droit retiré par le titulaire : jamais rendu';
    ASSERT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE rp.permission_code = 'patients.retirer' AND r.code = 'stagiaire'), 'stagiaire inchangé';
END $$;

-- Retour arrière
\ir ../retour/214_droit_retrait_vendeur_stagiaire_retour.sql
\ir ../retour/214_droit_retrait_vendeur_stagiaire_retour.sql
DO $$
BEGIN
    ASSERT (SELECT count(*) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'patients.retirer' AND r.code IN ('titulaire', 'assistant')) = 2, 'retour : titulaire et assistant gardent le droit';
    ASSERT NOT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE rp.permission_code = 'patients.retirer' AND r.code IN ('vendeur', 'stagiaire')),
        'retour : droit retiré au vendeur et au stagiaire';
    ASSERT (SELECT libelle FROM permission WHERE code = 'patients.retirer') = 'Retirer une réservation Tracodex Qarib à la caisse par son code', 'retour : libellé du 212';
END $$;
\ir ../214_droit_retrait_vendeur_stagiaire.sql
DO $$
BEGIN
    ASSERT (SELECT count(*) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'patients.retirer' AND r.code IN ('titulaire', 'assistant', 'vendeur', 'stagiaire')) = 4, 'aller après retour : quatre rôles';
END $$;

\echo 'Tests 214 : OK (transaction annulée)'
ROLLBACK;
