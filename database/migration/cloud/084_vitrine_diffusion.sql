-- =====================================================================
-- 084 -- Tracodex Qarib, chantier « Diffusion » : adresse publique officielle, QR sur les tickets de caisse et texte de l'affiche
--   (« go » du titulaire du 2026-12-01 : « affiche QR et QR sur le ticket de caisse, option réglable dans l'admin central »).
--   * vitrine_diffusion (UNE ligne, id = 1) : adresse publique officielle de Qarib (https, sans barre finale, vide tant que l'éditeur ne l'a pas
--     réglée), option « QR sur les tickets de caisse » (FAUX par défaut), texte court sous le QR en français et en arabe (valeurs par défaut :
--     « Pharmacies ouvertes et de garde près de chez vous » ; traduction arabe À FAIRE RELIRE par un arabophone). Aucun droit direct :
--     lue et écrite par des fonctions SECURITY DEFINER seulement (comme vitrine_reglage).
--   * cloud_ecran_vitrine_diffusion(jeton) : lecture (éditeur seulement).
--   * cloud_ecran_vitrine_diffusion_regler(jeton, adresse, qr_ticket, texte_fr, texte_ar, empreinte_code) : réglage avec code de confirmation ;
--     les contrôles de forme passent AVANT le code. Statuts : ok, format (option absente), adresse (https, 8 à 200 caractères, sans espace,
--     requête ni ancre), adresse_requise (QR sur les tickets sans adresse officielle), texte_fr, texte_ar (3 à 80 caractères, une ligne, sans
--     balise), inchange (rien n'a changé : aucun code consommé), puis ceux du code (faux, expire, epuise, aucun).
--   * cloud_poste_vitrine_diffusion(certificat) : lecture pour le poste de l'officine du certificat (route GET /api/v1/vitrine/etat, champs
--     ajoutés) : adresse, option, textes, interrupteur de l'éditeur, officine publiée et, SI elle est publiée, son identifiant public.
--   Aucune donnée existante modifiée ; une ligne créée (option coupée, adresse vide). Retour arrière :
--   database/migration/cloud/retour/084_vitrine_diffusion_retour.sql. Prérequis : 080. Idempotent et rejouable.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.vitrine_reglage') IS NULL OR to_regprocedure('public.cloud_ecran_editeur(text)') IS NULL
       OR to_regprocedure('public.cloud_vitrine_evaluer(uuid)') IS NULL OR to_regprocedure('public.cloud_poste_vitrine_etat(text)') IS NULL THEN
        RAISE EXCEPTION 'Script 080 exigé avant 084. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Table (une ligne) ----
CREATE TABLE IF NOT EXISTS vitrine_diffusion (
    id                  smallint    PRIMARY KEY CONSTRAINT ck_vitrine_diffusion_id CHECK (id = 1),
    adresse_officielle  text        CONSTRAINT ck_vitrine_diffusion_adresse CHECK (adresse_officielle IS NULL OR (char_length(adresse_officielle) BETWEEN 8 AND 200
        AND adresse_officielle ~ '^https://[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?\.[A-Za-z]{2,}(:[0-9]{1,5})?(/[A-Za-z0-9._~%!$&''()*+,;=:@/-]*[A-Za-z0-9._~%!$&''()*+,;=:@-])?$')),
    qr_ticket           boolean     NOT NULL DEFAULT false,
    texte_fr            text        NOT NULL DEFAULT 'Pharmacies ouvertes et de garde près de chez vous'
        CONSTRAINT ck_vitrine_diffusion_texte_fr CHECK (char_length(texte_fr) BETWEEN 3 AND 80 AND texte_fr = btrim(regexp_replace(texte_fr, '\s+', ' ', 'g')) AND texte_fr !~ '[<>[:cntrl:]]'),
    texte_ar            text        NOT NULL DEFAULT 'الصيدليات المفتوحة والمناوبة بالقرب منك'
        CONSTRAINT ck_vitrine_diffusion_texte_ar CHECK (char_length(texte_ar) BETWEEN 3 AND 80 AND texte_ar = btrim(regexp_replace(texte_ar, '\s+', ' ', 'g')) AND texte_ar !~ '[<>[:cntrl:]]'),
    modifie_le          timestamptz NOT NULL DEFAULT now(),
    modifie_par         uuid        REFERENCES compte_distant (id),
    CONSTRAINT ck_vitrine_diffusion_qr_adresse CHECK (NOT qr_ticket OR adresse_officielle IS NOT NULL)
);
CREATE INDEX IF NOT EXISTS ix_vitrine_diffusion_modifie_par ON vitrine_diffusion (modifie_par) WHERE modifie_par IS NOT NULL;
COMMENT ON TABLE vitrine_diffusion IS 'Tracodex Qarib (script 084) : adresse publique officielle, option « QR sur les tickets de caisse » (FAUX par défaut) et texte sous le QR (fr, ar) ; une seule ligne ; aucun droit direct.';
INSERT INTO vitrine_diffusion (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE vitrine_diffusion ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON vitrine_diffusion FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON vitrine_diffusion FROM %I', r); END IF;
    END LOOP;
END $droits$;

-- ---- 2. Écrans de l'éditeur ----
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_diffusion(p_empreinte_jeton text)
RETURNS TABLE (adresse_officielle text, qr_ticket boolean, texte_fr text, texte_ar text, modifie_le timestamptz, modifie_par text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT d.adresse_officielle, d.qr_ticket, d.texte_fr, d.texte_ar, d.modifie_le, c.nom
        FROM vitrine_diffusion d LEFT JOIN compte_distant c ON c.id = d.modifie_par WHERE d.id = 1;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_diffusion_regler(p_empreinte_jeton text, p_adresse text, p_qr_ticket boolean, p_texte_fr text, p_texte_ar text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; d vitrine_diffusion; v_adresse text; v_fr text; v_ar text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_diffusion', 0));
    SELECT * INTO d FROM vitrine_diffusion x WHERE x.id = 1;
    -- Adresse : espaces de bord et barres finales retirés ; vide = non réglée
    v_adresse := nullif(regexp_replace(btrim(coalesce(p_adresse, '')), '/+$', ''), '');
    v_fr := btrim(regexp_replace(coalesce(p_texte_fr, ''), '\s+', ' ', 'g'));
    v_ar := btrim(regexp_replace(coalesce(p_texte_ar, ''), '\s+', ' ', 'g'));
    r := CASE WHEN p_qr_ticket IS NULL THEN 'format'
              WHEN v_adresse IS NOT NULL AND (char_length(v_adresse) NOT BETWEEN 8 AND 200
                   OR v_adresse !~ '^https://[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?\.[A-Za-z]{2,}(:[0-9]{1,5})?(/[A-Za-z0-9._~%!$&''()*+,;=:@/-]*[A-Za-z0-9._~%!$&''()*+,;=:@-])?$') THEN 'adresse'
              WHEN p_qr_ticket AND v_adresse IS NULL THEN 'adresse_requise'
              WHEN char_length(v_fr) NOT BETWEEN 3 AND 80 OR v_fr ~ '[<>[:cntrl:]]' THEN 'texte_fr'
              WHEN char_length(v_ar) NOT BETWEEN 3 AND 80 OR v_ar ~ '[<>[:cntrl:]]' THEN 'texte_ar'
              WHEN v_adresse IS NOT DISTINCT FROM d.adresse_officielle AND p_qr_ticket = d.qr_ticket AND v_fr = d.texte_fr AND v_ar = d.texte_ar THEN 'inchange' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_diffusion', 'refus', 'reglage:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE vitrine_diffusion SET adresse_officielle = v_adresse, qr_ticket = p_qr_ticket, texte_fr = v_fr, texte_ar = v_ar, modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_diffusion', 'ok', 'reglage');
    PERFORM cloud_journaliser(NULL, NULL, 'vitrine_diffusion', left(format('diffusion de Tracodex Qarib changée par l''éditeur : adresse %s, QR sur les tickets %s',
        CASE WHEN v_adresse IS NULL THEN 'non réglée' ELSE 'réglée' END, CASE WHEN p_qr_ticket THEN 'activé' ELSE 'coupé' END), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 3. Poste de l'officine (certificat) ----
-- Identifiant public rendu seulement si l'officine est publiée (service ouvert ET motif « ok ») : jamais celui d'une officine non visible.
CREATE OR REPLACE FUNCTION cloud_poste_vitrine_diffusion(p_certificat text)
RETURNS TABLE (adresse_officielle text, qr_ticket boolean, texte_fr text, texte_ar text, service_ouvert boolean, publiee boolean, id_public text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_reg vitrine_reglage; v_motif text; v_id text; d vitrine_diffusion;
BEGIN
    SELECT * INTO v_reg FROM vitrine_reglage x WHERE x.id = 1;
    SELECT * INTO d FROM vitrine_diffusion x WHERE x.id = 1;
    SELECT e.motif, e.id_public INTO v_motif, v_id FROM cloud_vitrine_evaluer(v_off) e;
    RETURN QUERY SELECT d.adresse_officielle, d.qr_ticket, d.texte_fr, d.texte_ar, v_reg.active, v_reg.active AND v_motif = 'ok',
        CASE WHEN v_reg.active AND v_motif = 'ok' THEN v_id END;
END $$;

REVOKE ALL ON FUNCTION cloud_ecran_vitrine_diffusion(text), cloud_ecran_vitrine_diffusion_regler(text, text, boolean, text, text, text), cloud_poste_vitrine_diffusion(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_vitrine_diffusion(text), cloud_ecran_vitrine_diffusion_regler(text, text, boolean, text, text, text) TO pharma_cloud_ecrans;
GRANT EXECUTE ON FUNCTION cloud_poste_vitrine_diffusion(text) TO pharma_cloud_api;

COMMENT ON FUNCTION cloud_ecran_vitrine_diffusion(text) IS 'Tracodex Qarib (script 084) : adresse officielle, option QR des tickets et textes (une ligne) ; éditeur seulement.';
COMMENT ON FUNCTION cloud_ecran_vitrine_diffusion_regler(text, text, boolean, text, text, text) IS 'Tracodex Qarib (script 084) : règle la diffusion (adresse https, option QR des tickets, textes fr et ar) ; contrôles de forme avant le code de confirmation ; éditeur seulement.';
COMMENT ON FUNCTION cloud_poste_vitrine_diffusion(text) IS 'Tracodex Qarib (script 084) : diffusion pour le poste de l''officine du certificat (adresse, option, textes, service ouvert, publiée, identifiant public seulement si publiée).';
