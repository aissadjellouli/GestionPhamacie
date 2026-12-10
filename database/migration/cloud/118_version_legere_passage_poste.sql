-- =====================================================================
-- 118 — Version légère, lot MN2 : passage au logiciel complet, côté poste (« go MN2 » du titulaire, 2026-12-10)
--
--   * cloud_code_passage_legere(empreinte du code) : vrai si le code d'activation valable est celui d'une officine encore LÉGÈRE (code de
--     mise à niveau du script 116). L'API centrale refuse alors, AVANT de signer un certificat, un poste dont la base n'a pas l'identifiant
--     de cette officine (base installée sans -OfficineId) : même message que tout autre refus (aucune raison dévoilée).
--   * cloud_passage_legere_fiche(officine) : nom, adresse et téléphone saisis par l'éditeur pour l'officine légère, rendus à l'API centrale
--     dans la réponse d'activation pour pré-remplir la fiche publique du poste (sans l'accord de publication, que le titulaire donne au
--     poste). Seulement pour une officine passée équipée depuis moins d'un jour (l'activation qui vient de réussir).
-- Aucune table modifiée. Idempotent. Retour arrière : retour/118_version_legere_passage_poste_retour.sql. Prérequis : 001 à 117.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_legere_mise_a_niveau_ouverte(uuid)') IS NULL OR to_regprocedure('public.cloud_texte_sans_invisibles(text)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 116 et 117 exigés avant 118. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE OR REPLACE FUNCTION cloud_code_passage_legere(p_empreinte_code text) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM code_activation c JOIN officine o ON o.id = c.officine_id
                   WHERE c.empreinte_code = p_empreinte_code AND c.utilise_le IS NULL AND c.expire_le > now() AND o.resiliee_le IS NULL
                     AND o.type = 'legere')
$$;

CREATE OR REPLACE FUNCTION cloud_passage_legere_fiche(p_officine uuid)
RETURNS TABLE (nom text, adresse text, telephone text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT l.nom, l.adresse, l.telephone FROM officine_legere l JOIN officine o ON o.id = l.officine_id
    WHERE l.officine_id = p_officine AND o.type = 'equipee' AND l.passee_equipee_le > now() - interval '1 day'
$$;

DO $droits$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_code_passage_legere(text)', 'cloud_passage_legere_fiche(uuid)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);
    END LOOP;
END $droits$;

COMMENT ON FUNCTION cloud_code_passage_legere(text) IS 'Script 118 : code d''activation valable d''une officine encore légère (passage au logiciel complet, lot MN2).';
COMMENT ON FUNCTION cloud_passage_legere_fiche(uuid) IS 'Script 118 : fiche de l''officine légère rendue au poste qui vient de l''activer (moins d''un jour), pour pré-remplir sa fiche publique.';
