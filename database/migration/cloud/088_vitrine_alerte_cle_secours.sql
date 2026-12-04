-- =====================================================================
-- 088 -- Tracodex Qarib : alerte de publication et bascule sur la clé de secours (« go » du titulaire du 2026-12-01).
--   * vitrine_alerte (UNE ligne, id = 1) : état de surveillance de la publication (aucun droit direct) : l'API centrale y note son « pouls »
--     (publication active = adresse réglée, dernier passage) et le dernier e-mail d'alerte envoyé à l'éditeur ; début de l'alerte en cours.
--   * cloud_vitrine_alerte_calculer(maintenant) : ALERTE si l'interrupteur de l'éditeur est OUVERT et qu'aucun envoi n'a abouti depuis 30 minutes
--     (depuis l'ouverture si l'interrupteur a été ouvert plus tard que le dernier succès) ET que le dernier essai a échoué (cause « echec ») OU que
--     l'API centrale ne donne plus signe de vie alors que sa publication était active, adresse réglée (cause « arret »). Un contenu inchangé
--     n'envoie qu'au battement (60 minutes par défaut) : l'absence de succès pendant 30 minutes n'est donc PAS une alerte à elle seule.
--   * cloud_vitrine_alerte_pouls(adresse_reglee) : API centrale seulement ; note le pouls, suit le début et la fin de l'alerte et dit s'il faut
--     envoyer un e-mail : une fois au début de l'alerte, puis un rappel au plus toutes les 6 heures ; une nouvelle alerte envoie tout de suite,
--     sauf si un e-mail est parti il y a moins de 30 minutes ; un envoi d'e-mail en échec est retenté au plus toutes les 15 minutes.
--     Rend les adresses des comptes ÉDITEUR actifs (seulement quand il faut envoyer).
--   * cloud_vitrine_alerte_courriel_noter(envoye) : API centrale ; note la tentative d'e-mail (réussie ou non).
--   * cloud_ecran_vitrine_alerte(jeton) : tuile de l'accueil Tracodex Qarib (éditeur seulement) : alerte, cause, dernier envoi réussi.
--   * cloud_vitrine_cle_promouvoir(cle secours, confirmation) : console (propriétaire de la base) ; la clé de SECOURS active devient PRINCIPALE et
--     l'ancienne principale est retirée (elle ne se réutilise jamais) ; la confirmation est l'identifiant de l'ancienne principale (« aucune » s'il
--     n'y en a plus) ; journalisée. Libère l'emplacement « secours » pour la nouvelle clé de secours (--vitrine-cle secours).
--   Aucune donnée existante modifiée ; une ligne créée. Retour arrière : database/migration/cloud/retour/088_vitrine_alerte_cle_secours_retour.sql.
--   Prérequis : 080. Idempotent et rejouable.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.vitrine_reglage') IS NULL OR to_regclass('public.vitrine_cle_publique') IS NULL OR to_regclass('public.vitrine_envoi_essai') IS NULL
       OR to_regprocedure('public.cloud_ecran_editeur(text)') IS NULL OR to_regprocedure('public.cloud_vitrine_cle_retirer(text)') IS NULL THEN
        RAISE EXCEPTION 'Script 080 exigé avant 088. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Table de surveillance (une ligne) ----
CREATE TABLE IF NOT EXISTS vitrine_alerte (
    id                   smallint    PRIMARY KEY CONSTRAINT ck_vitrine_alerte_id CHECK (id = 1),
    publication_active   boolean     NOT NULL DEFAULT false,
    pouls_le             timestamptz,
    alerte_depuis        timestamptz,
    courriel_le          timestamptz,
    courriel_essai_le    timestamptz
);
COMMENT ON TABLE vitrine_alerte IS 'Tracodex Qarib (script 088) : surveillance de la publication (pouls de l''API centrale, début de l''alerte, dernier e-mail d''alerte) ; une seule ligne ; aucun droit direct.';
INSERT INTO vitrine_alerte (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE vitrine_alerte ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON vitrine_alerte FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON vitrine_alerte FROM %I', r); END IF;
    END LOOP;
END $droits$;

-- ---- 2. Calcul de l'alerte (interne) ----
CREATE OR REPLACE FUNCTION cloud_vitrine_alerte_calculer(p_maintenant timestamptz DEFAULT now())
RETURNS TABLE (alerte boolean, cause text, dernier_succes_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE g vitrine_reglage; a vitrine_alerte; v_succes timestamptz; v_dernier text; v_reference timestamptz;
BEGIN
    SELECT * INTO g FROM vitrine_reglage x WHERE x.id = 1;
    SELECT * INTO a FROM vitrine_alerte x WHERE x.id = 1;
    SELECT max(x.le) INTO v_succes FROM vitrine_envoi_essai x WHERE x.resultat IN ('applique', 'deja_recu');
    SELECT x.resultat INTO v_dernier FROM vitrine_envoi_essai x ORDER BY x.le DESC, x.id DESC LIMIT 1;
    IF g.active IS NOT TRUE THEN
        RETURN QUERY SELECT false, NULL::text, v_succes; RETURN;
    END IF;
    -- Point de départ : le dernier succès, ou l'ouverture de l'interrupteur si elle est plus récente
    v_reference := coalesce(greatest(v_succes, g.active_le), v_succes, g.active_le, p_maintenant);
    IF v_reference >= p_maintenant - interval '30 minutes' THEN
        RETURN QUERY SELECT false, NULL::text, v_succes; RETURN;
    END IF;
    IF v_dernier IN ('refuse', 'echec') THEN
        RETURN QUERY SELECT true, 'echec'::text, v_succes;
    ELSIF a.publication_active AND a.pouls_le IS NOT NULL AND a.pouls_le < p_maintenant - interval '30 minutes' THEN
        RETURN QUERY SELECT true, 'arret'::text, v_succes;
    ELSE
        RETURN QUERY SELECT false, NULL::text, v_succes;
    END IF;
END $$;

-- ---- 3. Pouls de l'API centrale (travail interne puis enveloppe accordée à l'API) ----
CREATE OR REPLACE FUNCTION cloud_vitrine_alerte_pouls_a(p_adresse_reglee boolean, p_maintenant timestamptz)
RETURNS TABLE (alerte boolean, cause text, dernier_succes_le timestamptz, a_notifier boolean, destinataires text[])
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE a vitrine_alerte; c record; v_notifier boolean; v_dest text[];
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_alerte', 0));
    UPDATE vitrine_alerte SET publication_active = coalesce(p_adresse_reglee, false), pouls_le = p_maintenant WHERE id = 1;
    SELECT * INTO c FROM cloud_vitrine_alerte_calculer(p_maintenant);
    SELECT * INTO a FROM vitrine_alerte x WHERE x.id = 1;
    IF c.alerte AND a.alerte_depuis IS NULL THEN
        UPDATE vitrine_alerte SET alerte_depuis = p_maintenant WHERE id = 1;
        a.alerte_depuis := p_maintenant;
    ELSIF NOT c.alerte AND a.alerte_depuis IS NOT NULL THEN
        UPDATE vitrine_alerte SET alerte_depuis = NULL WHERE id = 1;
        a.alerte_depuis := NULL;
    END IF;
    v_notifier := c.alerte
        AND (a.courriel_essai_le IS NULL OR a.courriel_essai_le < p_maintenant - interval '15 minutes')
        AND (a.courriel_le IS NULL
             OR (a.alerte_depuis > a.courriel_le AND a.courriel_le < p_maintenant - interval '30 minutes')
             OR a.courriel_le < p_maintenant - interval '6 hours');
    IF v_notifier THEN
        SELECT array_agg(x.email ORDER BY x.email) INTO v_dest FROM compte_distant x WHERE x.role = 'editeur' AND x.actif AND x.email IS NOT NULL;
    END IF;
    RETURN QUERY SELECT c.alerte, c.cause, c.dernier_succes_le, coalesce(v_notifier, false), coalesce(v_dest, ARRAY[]::text[]);
END $$;

CREATE OR REPLACE FUNCTION cloud_vitrine_alerte_pouls(p_adresse_reglee boolean)
RETURNS TABLE (alerte boolean, cause text, dernier_succes_le timestamptz, a_notifier boolean, destinataires text[])
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT * FROM cloud_vitrine_alerte_pouls_a(p_adresse_reglee, now());
$$;

CREATE OR REPLACE FUNCTION cloud_vitrine_alerte_courriel_noter_a(p_envoye boolean, p_maintenant timestamptz) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_alerte', 0));
    UPDATE vitrine_alerte SET courriel_essai_le = p_maintenant, courriel_le = CASE WHEN p_envoye THEN p_maintenant ELSE courriel_le END WHERE id = 1;
    PERFORM cloud_journaliser(NULL, NULL, 'vitrine_alerte_courriel', CASE WHEN p_envoye THEN 'e-mail d''alerte de publication envoyé à l''éditeur' ELSE 'e-mail d''alerte de publication NON envoyé (nouvel essai dans 15 minutes)' END);
END $$;

CREATE OR REPLACE FUNCTION cloud_vitrine_alerte_courriel_noter(p_envoye boolean) RETURNS void
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT cloud_vitrine_alerte_courriel_noter_a(p_envoye, now());
$$;

-- ---- 4. Écran de l'éditeur (tuile de l'accueil Tracodex Qarib) ----
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_alerte(p_empreinte_jeton text)
RETURNS TABLE (alerte boolean, cause text, dernier_succes_le timestamptz, depuis timestamptz, courriel_le timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; c record; a vitrine_alerte;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO c FROM cloud_vitrine_alerte_calculer(now());
    SELECT * INTO a FROM vitrine_alerte x WHERE x.id = 1;
    RETURN QUERY SELECT c.alerte, c.cause, c.dernier_succes_le, CASE WHEN c.alerte THEN coalesce(a.alerte_depuis, now()) END, a.courriel_le;
END $$;

-- ---- 5. Bascule sur la clé de secours (console, propriétaire de la base) ----
CREATE OR REPLACE FUNCTION cloud_vitrine_cle_promouvoir(p_cle_secours text, p_confirmation text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_ancienne text;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_cle', 0));
    IF NOT EXISTS (SELECT 1 FROM vitrine_cle_publique k WHERE k.cle_id = p_cle_secours AND k.role = 'secours' AND k.retiree_le IS NULL) THEN
        RAISE EXCEPTION 'La clé % n''est pas la clé de secours active.', p_cle_secours;
    END IF;
    SELECT k.cle_id INTO v_ancienne FROM vitrine_cle_publique k WHERE k.role = 'principale' AND k.retiree_le IS NULL;
    IF p_confirmation IS DISTINCT FROM coalesce(v_ancienne, 'aucune') THEN
        RAISE EXCEPTION 'Confirmation refusée : donner l''identifiant de la clé principale à remplacer (%).', coalesce(v_ancienne, 'aucune');
    END IF;
    IF v_ancienne IS NOT NULL THEN
        UPDATE vitrine_cle_publique SET retiree_le = now() WHERE cle_id = v_ancienne AND retiree_le IS NULL;
    END IF;
    UPDATE vitrine_cle_publique SET role = 'principale' WHERE cle_id = p_cle_secours;
    PERFORM cloud_journaliser(NULL, NULL, 'vitrine_cle_promue',
        left(format('clé de secours %s devenue principale ; ancienne principale %s retirée', p_cle_secours, coalesce(v_ancienne, '(aucune)')), 500));
    RETURN coalesce(v_ancienne, 'aucune');
END $$;

-- ---- 6. Droits : l'API (pouls et e-mail), les écrans (tuile) ; la bascule reste au propriétaire ----
REVOKE ALL ON FUNCTION cloud_vitrine_alerte_calculer(timestamptz), cloud_vitrine_alerte_pouls_a(boolean, timestamptz), cloud_vitrine_alerte_pouls(boolean),
    cloud_vitrine_alerte_courriel_noter_a(boolean, timestamptz), cloud_vitrine_alerte_courriel_noter(boolean), cloud_ecran_vitrine_alerte(text),
    cloud_vitrine_cle_promouvoir(text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_vitrine_alerte_pouls(boolean), cloud_vitrine_alerte_courriel_noter(boolean) TO pharma_cloud_api;
GRANT EXECUTE ON FUNCTION cloud_ecran_vitrine_alerte(text) TO pharma_cloud_ecrans;

COMMENT ON FUNCTION cloud_vitrine_alerte_calculer(timestamptz) IS 'Tracodex Qarib (script 088) : alerte de publication (interrupteur ouvert, aucun envoi abouti depuis 30 minutes et dernier essai en échec, ou API centrale muette) ; interne.';
COMMENT ON FUNCTION cloud_vitrine_alerte_pouls(boolean) IS 'Tracodex Qarib (script 088) : pouls de la publication (API centrale) ; rend l''alerte, s''il faut envoyer un e-mail (une fois, rappel toutes les 6 heures) et les adresses des éditeurs actifs.';
COMMENT ON FUNCTION cloud_vitrine_alerte_courriel_noter(boolean) IS 'Tracodex Qarib (script 088) : note la tentative d''e-mail d''alerte (API centrale).';
COMMENT ON FUNCTION cloud_ecran_vitrine_alerte(text) IS 'Tracodex Qarib (script 088) : alerte de publication, cause et dernier envoi réussi pour la tuile de l''accueil ; éditeur seulement.';
COMMENT ON FUNCTION cloud_vitrine_cle_promouvoir(text, text) IS 'Tracodex Qarib (script 088) : la clé de secours active devient principale, l''ancienne principale est retirée ; console du propriétaire ; journalisée.';
