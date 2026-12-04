-- =====================================================================
-- Retour arrière du script 207 (Tracodex Qarib, vitrine publique : horaires, fiche publique et accord de publication)
--   Retire les tables vitrine_exception, vitrine_horaire et vitrine_publication, leurs fonctions et déclencheurs, leur classement
--   sync_table et le droit « vitrine.regler » (avec son attribution aux rôles).
--   PERDUS : les horaires publics, les exceptions, la fiche publique et l'accord de publication saisis au poste (la trace des accords,
--   retraits et modifications reste au journal des actions). A lancer avec une version de l'API d'avant 207. Les lignes déjà copiées au
--   serveur central y restent (miroir) : les retirer par un script central si besoin.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DELETE FROM sync_table WHERE nom_table IN ('vitrine_exception', 'vitrine_horaire', 'vitrine_publication');
DROP TABLE IF EXISTS vitrine_exception;
DROP TABLE IF EXISTS vitrine_horaire;
DROP TABLE IF EXISTS vitrine_publication;
DROP FUNCTION IF EXISTS vitrine_exception_saisie();
DROP FUNCTION IF EXISTS vitrine_plages_valides(smallint[]);
DROP FUNCTION IF EXISTS vitrine_publication_accord_titulaire();

-- Droit : retiré des rôles (le titulaire compris : déclencheur de protection levé le temps de cette transaction), puis supprimé,
-- sauf s'il est cité au journal des actions (journal jamais modifié : le droit reste alors défini, attribué à personne)
DO $retour$
BEGIN
    IF EXISTS (SELECT 1 FROM permission WHERE code = 'vitrine.regler') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM role_permission WHERE permission_code = 'vitrine.regler';
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        IF NOT EXISTS (SELECT 1 FROM journal_audit WHERE permission_code = 'vitrine.regler') THEN
            DELETE FROM permission WHERE code = 'vitrine.regler';
        END IF;
    END IF;
END $retour$;
