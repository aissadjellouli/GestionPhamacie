-- =====================================================================
-- Retour du script 250 (registre des psychotropes conforme au décret 19-379) : objets du script retirés.
-- REFUSÉ, sans rien changer, dès qu'une donnée légale existe (édition tracée, justification d'écart, dépôt à la commission, décharge,
-- service fait, signalement à la DSP, marquage du titulaire, n° d'agrément ou d'Ordre saisi) : ces traces ne s'effacent jamais ; leur
-- seul retour est la restauration d'une sauvegarde. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE v_table text; v_lignes bigint;
BEGIN
    FOREACH v_table IN ARRAY ARRAY['edition_registre_legal', 'justification_ecart_psychotrope', 'depot_inventaire_psychotrope', 'decharge_psychotrope',
                                   'service_fait_reception', 'signalement_dsp', 'produit_risque_avere_marque'] LOOP
        IF to_regclass('public.' || v_table) IS NOT NULL THEN
            EXECUTE format('SELECT count(*) FROM %I', v_table) INTO v_lignes;
            IF v_lignes > 0 THEN
                RAISE EXCEPTION 'Retour du script 250 refusé : % contient % ligne(s) (traces légales, jamais effacées). Rien n''a été modifié.', v_table, v_lignes;
            END IF;
        END IF;
    END LOOP;
    IF to_regclass('public.identite_reglementaire') IS NOT NULL THEN
        EXECUTE 'SELECT count(*) FROM identite_reglementaire WHERE numero_agrement IS NOT NULL OR numero_ordre IS NOT NULL' INTO v_lignes;
        IF v_lignes > 0 THEN
            RAISE EXCEPTION 'Retour du script 250 refusé : n° d''agrément ou d''Ordre de l''officine saisi. Rien n''a été modifié.';
        END IF;
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'confrere' AND column_name = 'numero_agrement') THEN
        EXECUTE 'SELECT count(*) FROM confrere WHERE numero_agrement IS NOT NULL OR numero_ordre IS NOT NULL' INTO v_lignes;
        IF v_lignes > 0 THEN
            RAISE EXCEPTION 'Retour du script 250 refusé : n° d''agrément ou d''Ordre saisi sur une fiche confrère. Rien n''a été modifié.';
        END IF;
    END IF;
END $retour$;

DROP TRIGGER IF EXISTS trg_ordonnance_psychotrope_conservee ON ordonnance;
DROP FUNCTION IF EXISTS ordonnance_psychotrope_conservee();

DROP TABLE IF EXISTS signalement_dsp;
DROP FUNCTION IF EXISTS proteger_signalement_dsp();
DROP TABLE IF EXISTS service_fait_reception;
DROP TABLE IF EXISTS decharge_psychotrope;
DROP FUNCTION IF EXISTS proteger_decharge_psychotrope();
DROP FUNCTION IF EXISTS numeroter_decharge_psychotrope();
DROP TABLE IF EXISTS depot_inventaire_psychotrope;
DROP TABLE IF EXISTS justification_ecart_psychotrope;
DROP TABLE IF EXISTS parametre_registre_legal;
DROP TABLE IF EXISTS edition_registre_legal;
DROP FUNCTION IF EXISTS produit_risque_avere(bigint);
DROP FUNCTION IF EXISTS produit_risque_avere_code(bigint);
DROP FUNCTION IF EXISTS psychotrope_code_normalise(text);
DROP TABLE IF EXISTS produit_risque_avere_marque;
DROP TABLE IF EXISTS psychotrope_risque_avere;
DROP TABLE IF EXISTS identite_reglementaire;

ALTER TABLE confrere DROP CONSTRAINT IF EXISTS ck_confrere_numero_agrement;
ALTER TABLE confrere DROP CONSTRAINT IF EXISTS ck_confrere_numero_ordre;
ALTER TABLE confrere DROP COLUMN IF EXISTS numero_agrement;
ALTER TABLE confrere DROP COLUMN IF EXISTS numero_ordre;

DELETE FROM sync_table WHERE nom_table IN ('identite_reglementaire', 'psychotrope_risque_avere', 'produit_risque_avere_marque', 'edition_registre_legal',
    'parametre_registre_legal', 'justification_ecart_psychotrope', 'depot_inventaire_psychotrope', 'decharge_psychotrope', 'service_fait_reception',
    'signalement_dsp');
