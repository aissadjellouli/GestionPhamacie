-- =====================================================================
-- Retour du 110 -- version légère, socle. REFUSÉ s'il existe une officine de la version légère (elle deviendrait une officine équipée
-- sans certificat) : la résilier et la retirer d'abord, ou garder le 110. Sinon : fonctions, déclencheurs, tables des interrupteurs et
-- des officines légères supprimés ; colonnes officine.type et officine.agrement_numero supprimées (DONNÉES PERDUES : n° d'agrément
-- des officines équipées). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DO $controle$
DECLARE n bigint := 0;
BEGIN
    IF to_regclass('public.officine_legere') IS NOT NULL THEN
        EXECUTE 'SELECT count(*) FROM officine_legere' INTO n;   -- dynamique : la table peut ne plus exister (retour rejoué)
    END IF;
    IF n > 0 THEN
        RAISE EXCEPTION 'Retour 110 refusé : il existe au moins une officine de la version légère. Rien n''a été modifié.';
    END IF;
END $controle$;

DROP TRIGGER IF EXISTS trg_officine_type_fige ON officine;
DROP TRIGGER IF EXISTS trg_code_activation_legere ON code_activation;
DROP TRIGGER IF EXISTS trg_certificat_legere ON certificat;
DROP TRIGGER IF EXISTS trg_code_rattachement_legere ON code_rattachement;
DROP TRIGGER IF EXISTS trg_compte_officine_legere ON compte_officine;

DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_services(text, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere(text, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_officines_types(text, uuid[]);
DROP FUNCTION IF EXISTS cloud_ecran_legere_destinataires(text, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_legere_service_regler(text, text, uuid, text, boolean, text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_services(text, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_officine_agrement(text, text, uuid, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_etat(text, text, uuid, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_modifier(text, text, uuid, text, text, text, text, text, integer);
DROP FUNCTION IF EXISTS cloud_ecran_legere_fiche(text, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_legere_liste(text, text, text, text, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_legere_creer(text, text, text, text, boolean, text, text, text, text, integer, text, text, text, text, text);
DROP FUNCTION IF EXISTS cloud_legere_existe(uuid);
DROP FUNCTION IF EXISTS cloud_legere_fiche_refus(text, text, text, text, integer);
DROP FUNCTION IF EXISTS cloud_legere_agrement_pris(text, uuid);
DROP FUNCTION IF EXISTS cloud_legere_agrement(text);
DROP FUNCTION IF EXISTS cloud_legere_service_ouvert(uuid, text);
DROP FUNCTION IF EXISTS cloud_legere_garde_compte();
DROP FUNCTION IF EXISTS cloud_legere_garde_poste();
DROP FUNCTION IF EXISTS cloud_legere_garde_type();

DROP TABLE IF EXISTS legere_service_officine;
DROP TABLE IF EXISTS legere_service;
DROP TABLE IF EXISTS officine_legere;

DROP INDEX IF EXISTS ux_officine_agrement;
ALTER TABLE officine DROP CONSTRAINT IF EXISTS ck_officine_agrement;
ALTER TABLE officine DROP CONSTRAINT IF EXISTS ck_officine_type;
ALTER TABLE officine DROP COLUMN IF EXISTS agrement_numero;
ALTER TABLE officine DROP COLUMN IF EXISTS type;
