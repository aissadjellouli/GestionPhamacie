-- =====================================================================
-- 112 -- Version légère, étape 1, sous-lot 1c : écrans du titulaire et courriels de changement (« go 1c » du titulaire, 2026-12-10 ;
-- plan docs/taches/2026-12-10-version-legere-etape1).
-- Prérequis : 001 à 111.
--   * cloud_ecran_titulaire_legere_etats(jeton) : pour le TITULAIRE, état (active, suspendue, résiliée) de chacune de SES officines
--     légères encore rattachées ; sert à « Mes officines » (mention « Version légère », état propre au lieu de « en attente » d'un
--     certificat qui ne viendra jamais) et au menu de l'officine ; aucune donnée personnelle ;
--   * cloud_ecran_legere_noter_avis(jeton, officine, sujet, resultat) : ÉDITEUR seulement ; note au journal des accès le sort du
--     courriel envoyé au titulaire après un changement (fiche, état, service de l'officine, service général) : parti, échec, ou
--     aucun envoi faute de réglage du compte d'envoi. Listes fermées ; jamais l'adresse ni le texte du courriel.
-- Idempotent (CREATE OR REPLACE). Aucune donnée modifiée. Retour : retour/112_version_legere_titulaire_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.officine_legere') IS NULL OR to_regprocedure('public.cloud_ecran_officine_identite(text,uuid)') IS NULL THEN
        RAISE EXCEPTION 'Script central 112 : passer d''abord les scripts 001 à 111. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- État de chaque officine légère du titulaire (rattachement non retiré) ; un éditeur ou une session sans titulaire : refus (28000)
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_etats(p_empreinte_jeton text)
RETURNS TABLE (id uuid, etat text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_titulaire(p_empreinte_jeton);
    RETURN QUERY SELECT o.id, l.etat
        FROM compte_officine x JOIN officine o ON o.id = x.officine_id JOIN officine_legere l ON l.officine_id = o.id
        WHERE x.compte_id = v.compte_id AND x.retire_le IS NULL AND o.type = 'legere'
        ORDER BY o.id;
END $$;

-- Sort du courriel de changement envoyé au titulaire (journal des accès seulement : ce n'est pas un changement de l'officine)
CREATE OR REPLACE FUNCTION cloud_ecran_legere_noter_avis(p_empreinte_jeton text, p_officine uuid, p_sujet text, p_resultat text)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_sujet IS NULL OR p_sujet NOT IN ('fiche', 'etat', 'service', 'general') OR p_resultat IS NULL OR p_resultat NOT IN ('ok', 'echec', 'sans_reglage') THEN
        RETURN;   -- valeur hors liste : rien n'est noté (aucun texte libre au journal)
    END IF;
    IF p_officine IS NOT NULL AND NOT cloud_legere_existe(p_officine) THEN
        RETURN;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'legere_avis',
        CASE WHEN p_resultat = 'ok' THEN 'ok' ELSE 'refus' END, p_sujet || ':' || p_resultat);
END $$;

DO $droits$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_ecran_titulaire_legere_etats(text)', 'cloud_ecran_legere_noter_avis(text,uuid,text,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $droits$;

COMMENT ON FUNCTION cloud_ecran_titulaire_legere_etats(text) IS
    'Version légère (script 112) : état de chacune des officines légères du titulaire (Mes officines, menu de l''officine).';
COMMENT ON FUNCTION cloud_ecran_legere_noter_avis(text, uuid, text, text) IS
    'Version légère (script 112) : sort du courriel de changement envoyé au titulaire, au journal des accès (listes fermées).';
