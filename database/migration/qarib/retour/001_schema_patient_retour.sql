-- =====================================================================
-- Retour arrière du script 001 (base qarib_patient). DESTRUCTIF : efface tous les comptes, sessions, blocages, consentements,
-- refus comptés et messages. À ne passer que sur une base d'essai ou après décision explicite du titulaire et sauvegarde.
-- Idempotent. Le rôle qarib_patient_app est supprimé s'il ne possède plus aucun droit dans cette base.
-- =====================================================================
SET client_encoding = 'UTF8';
DROP TABLE IF EXISTS message_patient, refus_compte, activation, consentement, session, appareil, blocage_numero, compte;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'qarib_patient_app') THEN
        BEGIN
            EXECUTE 'REVOKE USAGE ON SCHEMA public FROM qarib_patient_app';
            EXECUTE 'DROP ROLE qarib_patient_app';
        EXCEPTION WHEN others THEN
            RAISE NOTICE 'Rôle qarib_patient_app conservé (encore utilisé ailleurs dans le cluster) : %', SQLERRM;
        END;
    END IF;
END $$;
