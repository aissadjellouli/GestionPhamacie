-- =====================================================================
-- Retour arrière du script 212 (Tracodex Qarib, ordonnance et réservation : réception locale des ordonnances)
--   Retire les tables patient_retrait_local, patient_ordonnance_ouverture, patient_ordonnance_locale, patient_cle et patient_reglage, leurs
--   fonctions et déclencheurs, leur classement sync_table et les six droits « patients.* » (avec leur attribution aux rôles).
--   PERDUS : les enveloppes d'ordonnance reçues et non effacées (les patients devront renvoyer leur photo), le journal local des ouvertures,
--   la file de rattrapage des encaissements, l'accord du titulaire et le réglage, la clé PUBLIQUE de l'officine. La clé PRIVÉE n'est pas en base :
--   son fichier (dossier « Qarib » des données du PC serveur) n'est pas touché par ce script ; le supprimer à la main si Qarib est abandonné.
--   Un droit cité au journal des actions reste défini mais n'est plus attribué (journal jamais modifié).
--   A lancer avec une version de l'API d'avant 212. Les lignes déjà copiées au serveur central (patient_reglage, patient_cle) y restent.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================
SET client_encoding = 'UTF8';

DELETE FROM sync_table WHERE nom_table IN ('patient_retrait_local', 'patient_ordonnance_ouverture', 'patient_ordonnance_locale', 'patient_cle', 'patient_reglage');
DROP TABLE IF EXISTS patient_retrait_local;
DROP TABLE IF EXISTS patient_ordonnance_ouverture;
DROP TABLE IF EXISTS patient_ordonnance_locale;
DROP TABLE IF EXISTS patient_cle;
DROP TABLE IF EXISTS patient_reglage;
DROP FUNCTION IF EXISTS patient_ordonnance_effacer(text);
DROP FUNCTION IF EXISTS patient_ordonnance_purger(timestamptz);
DROP FUNCTION IF EXISTS patient_ordonnance_ouverture_ajout_seul();
DROP FUNCTION IF EXISTS patient_reglage_accord_titulaire();

-- Droits : retirés des rôles (le titulaire compris : déclencheur de protection levé le temps de cette transaction), puis supprimés
-- sauf s'ils sont cités au journal des actions
DO $retour$
DECLARE c text;
BEGIN
    FOREACH c IN ARRAY ARRAY['patients.consulter', 'patients.juger', 'patients.signaler', 'patients.completer', 'patients.retirer', 'patients.activer']
    LOOP
        IF EXISTS (SELECT 1 FROM permission WHERE code = c) THEN
            ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
            DELETE FROM role_permission WHERE permission_code = c;
            ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
            IF NOT EXISTS (SELECT 1 FROM journal_audit WHERE permission_code = c) THEN
                DELETE FROM permission WHERE code = c;
            END IF;
        END IF;
    END LOOP;
END $retour$;
