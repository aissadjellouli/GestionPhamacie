-- =====================================================================
-- Retour arrière du script central 051 (référentiels proposés par le central)
--   Ramène la base à l'état qu'elle avait AVANT le script 051. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : versions de la référence, empreintes reçues des officines et écarts calculés (se reconstruisent à la réception suivante) ; refus si des ordres « referentiel » existent.
-- Aucune définition ancienne à restaurer.
-- =====================================================================
SET client_encoding = 'UTF8';

-- Refus si des ordres « referentiel » existent encore : les supprimer ou les laisser expirer avant le retour
DO $retour$
BEGIN
    IF EXISTS (SELECT 1 FROM ordre_central WHERE type = 'referentiel') THEN
        RAISE EXCEPTION 'Retour 051 refusé : des ordres « referentiel » existent encore (ordre_central). Rien n''a été modifié.';
    END IF;
END $retour$;
ALTER TABLE ordre_central DROP CONSTRAINT IF EXISTS ck_ordre_central_titulaire;
ALTER TABLE ordre_central ADD CONSTRAINT ck_ordre_central_titulaire
    CHECK ((type <> 'reglages' OR (origine = 'titulaire' AND envoi_id IS NOT NULL))
           AND (type <> 'message' OR origine = 'titulaire')
           AND (envoi_id IS NULL OR type = 'reglages')
           AND (origine <> 'titulaire' OR (cible IS NULL AND expire_le <= cree_le + interval '24 hours'
                AND ((type IN ('essai', 'sauvegarde', 'verification_integrite') AND donnees = '{}'::jsonb)
                     OR (type = 'reglages' AND cloud_reglages_communs_controle(donnees) IS NULL)
                     OR (type = 'message' AND cloud_message_poste_controle(donnees, cree_le) IS NULL)))));
DO $retour$
DECLARE v_def text; v_types text[];
BEGIN
    SELECT pg_get_constraintdef(oid) INTO v_def FROM pg_constraint WHERE conname = 'ck_ordre_central_type' AND conrelid = 'ordre_central'::regclass;
    IF v_def LIKE '%''referentiel''%' THEN
        SELECT array_agg(m[1] ORDER BY n) INTO v_types FROM regexp_matches(v_def, '''([a-z_]+)''', 'g') WITH ORDINALITY x(m, n);
        ALTER TABLE ordre_central DROP CONSTRAINT ck_ordre_central_type;
        EXECUTE format('ALTER TABLE ordre_central ADD CONSTRAINT ck_ordre_central_type CHECK (type IN (%s))',
                       (SELECT string_agg(quote_literal(t), ', ') FROM unnest(array_remove(v_types, 'referentiel')) t));
    END IF;
END $retour$;
DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_ecran_titulaire_referentiels',
        'cloud_ecran_titulaire_proposer_referentiel',
        'cloud_poste_referentiels_empreintes',
        'cloud_referentiel_ordre_controle',
        'cloud_referentiel_colonnes_permises',
        'cloud_referentiel_publier']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

DROP TABLE IF EXISTS referentiel_ecart;
DROP TABLE IF EXISTS referentiel_reception;
DROP TABLE IF EXISTS referentiel_version;
