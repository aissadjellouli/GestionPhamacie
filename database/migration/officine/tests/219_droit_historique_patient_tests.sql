-- =====================================================================
-- Tests du script 219 (droit patients.historique) et de son retour arrière, en transaction ANNULÉE, depuis la racine du dépôt, sur une base
-- où les scripts 001 à 218 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/219_droit_historique_patient_tests.sql
-- Premier passage : droit créé (module Patients, sensible), donné au titulaire seul, aucun autre droit touché ; rejeu sans effet ; un droit
-- retiré ou donné ensuite n'est PAS changé par une réexécution ; retour (aucun rôle, droit supprimé) deux fois ; aller de nouveau ;
-- droit cité au journal : le retour le garde sans aucun rôle, l'aller suivant le rend au titulaire seul.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

-- État de départ forcé : comme avant le 219 (le droit n'existe pas ; aucune ligne du journal ne le cite sur une base d'essai)
ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
DELETE FROM role_permission WHERE permission_code = 'patients.historique';
ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM journal_audit WHERE permission_code = 'patients.historique'),
        'base déjà utilisée avec le droit patients.historique : lancer ces tests sur une base où il n''a jamais servi';
END $$;
DELETE FROM permission WHERE code = 'patients.historique';
CREATE TEMP TABLE avant AS SELECT r.code AS role, count(*) AS n FROM role_permission rp JOIN role r ON r.id = rp.role_id GROUP BY r.code;

\ir ../219_droit_historique_patient.sql
\ir ../219_droit_historique_patient.sql

DO $$
BEGIN
    ASSERT (SELECT count(*) FROM permission WHERE code = 'patients.historique' AND module = 'Patients' AND sensible) = 1, 'droit créé une fois, module Patients, sensible';
    ASSERT (SELECT array_agg(r.code ORDER BY r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'patients.historique') = ARRAY['titulaire'], 'le titulaire seul reçoit le droit';
    ASSERT NOT EXISTS (SELECT 1 FROM (SELECT r.code AS role, count(*) AS n FROM role_permission rp JOIN role r ON r.id = rp.role_id
                       WHERE rp.permission_code <> 'patients.historique' GROUP BY r.code) x
                       FULL JOIN avant a ON a.role = x.role WHERE a.n IS DISTINCT FROM x.n), 'aucun autre droit modifié';
END $$;

-- Le titulaire délègue le droit au pharmacien assistant : une réexécution ne le retire pas et n'en donne à personne d'autre
INSERT INTO role_permission (role_id, permission_code) SELECT id, 'patients.historique' FROM role WHERE code = 'assistant';
\ir ../219_droit_historique_patient.sql
DO $$
BEGIN
    ASSERT (SELECT array_agg(r.code ORDER BY r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'patients.historique') = ARRAY['assistant', 'titulaire'], 'délégation gardée, aucun autre rôle servi';
END $$;

-- Retour arrière, deux fois
\ir ../retour/219_droit_historique_patient_retour.sql
\ir ../retour/219_droit_historique_patient_retour.sql
DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM role_permission WHERE permission_code = 'patients.historique'), 'retour : plus aucun rôle';
    ASSERT NOT EXISTS (SELECT 1 FROM permission WHERE code = 'patients.historique'), 'retour : droit supprimé (jamais cité au journal)';
    ASSERT NOT EXISTS (SELECT 1 FROM (SELECT r.code AS role, count(*) AS n FROM role_permission rp JOIN role r ON r.id = rp.role_id GROUP BY r.code) x
                       FULL JOIN avant a ON a.role = x.role WHERE a.n IS DISTINCT FROM x.n), 'retour : droits comme avant le 219';
END $$;

-- Aller après retour : le droit revient au titulaire seul
\ir ../219_droit_historique_patient.sql
DO $$
BEGIN
    ASSERT (SELECT array_agg(r.code ORDER BY r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'patients.historique') = ARRAY['titulaire'], 'aller après retour : titulaire seul';
END $$;

-- Droit déjà cité au journal (une consultation a eu lieu) : le retour garde le droit, sans aucun rôle ; l'aller suivant le rend au titulaire
INSERT INTO role_permission (role_id, permission_code) SELECT id, 'patients.historique' FROM role WHERE code = 'assistant';
INSERT INTO journal_audit (action, permission_code) VALUES ('patient_historique_consulte', 'patients.historique');
\ir ../retour/219_droit_historique_patient_retour.sql
DO $$
BEGIN
    ASSERT EXISTS (SELECT 1 FROM permission WHERE code = 'patients.historique'), 'retour : droit gardé (cité au journal)';
    ASSERT NOT EXISTS (SELECT 1 FROM role_permission WHERE permission_code = 'patients.historique'), 'retour : plus aucun rôle';
END $$;
\ir ../219_droit_historique_patient.sql
\ir ../219_droit_historique_patient.sql
DO $$
BEGIN
    ASSERT (SELECT array_agg(r.code ORDER BY r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'patients.historique') = ARRAY['titulaire'], 'aller après un retour qui a gardé le droit : titulaire seul';
    ASSERT (SELECT count(*) FROM permission WHERE code = 'patients.historique') = 1, 'droit toujours unique';
END $$;

\echo 'Tests 219 : OK (transaction annulée)'
ROLLBACK;
