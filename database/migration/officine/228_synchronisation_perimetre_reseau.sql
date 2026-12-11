-- =====================================================================
-- 228 -- Synchronisation : périmètre « réseau » sans le pack G (décision du titulaire du 2026-12-11, « ok recommandations pack G »,
--        lot B1 ; docs/offre-et-options.md, « Étude (b) »)
--   Une officine équipée n'a jamais moins qu'une officine légère : sans le pack G, elle garde les réseaux, les gardes, la fiche publique et
--   les ordonnances de Tracodex Qarib. Pour cela, seules les tables que le central lit pour ces services partent :
--     pharmacie (nom, téléphone, wilaya, commune ; colonnes toujours filtrées par la famille « pharmacie »), reseau_adhesion,
--     reseau_exception, vitrine_publication, vitrine_horaire, vitrine_exception, patient_reglage et patient_cle (réglages et clé de
--     l'officine, aucune donnée de patient), sync_ordre_resultat (résultats des ordres du central).
--   * sync_table.perimetre_reseau : vrai pour ces 9 tables (classement modifiable par les scripts seulement, script 227).
--   * sync_parametre.perimetre : « complet » (pack G : tout part, comme avant) ou « reseau ». Posé par l'API selon l'offre
--     (sync_definir_perimetre). Valeur de départ « complet » : rien ne change tant que l'API ne l'a pas réglé.
--   * sync_sens_effectif : en périmètre « reseau », une table hors périmètre ne monte plus (montante -> jamais, bidirectionnelle ->
--     descendante). Comme cette fonction décide déjà pour le déclencheur (sync_inscrire), la pose des déclencheurs, la liste des tables
--     envoyées et l'instantané d'un chargement complet, la file n'inscrit plus rien hors périmètre et un chargement n'annonce que le
--     périmètre (le central ne marque absentes que les lignes des tables annoncées).
--   Rien n'est retiré de la file (ajout seul, script 126) : les lignes déjà inscrites avant le passage en « reseau » attendent, ne partent
--   pas sans le pack G (lots formés sur la liste des tables envoyées) et partent à son retour.
-- Aucune donnée modifiée. Retour : retour/228_synchronisation_perimetre_reseau_retour.sql. Idempotent et rejouable. A exécuter après 227.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.sync_installer_declencheurs()') IS NULL
       OR NOT (SELECT p.prosecdef FROM pg_proc p WHERE p.oid = to_regprocedure('public.sync_installer_declencheurs()')) THEN
        RAISE EXCEPTION 'Passer 226 et 227 avant 228. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE sync_table ADD COLUMN IF NOT EXISTS perimetre_reseau boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN sync_table.perimetre_reseau IS 'Script 228 : table envoyée aussi sans le pack G (périmètre « reseau » : réseaux, gardes, fiche et ordonnances Qarib).';

UPDATE sync_table SET perimetre_reseau = (nom_table IN ('pharmacie', 'reseau_adhesion', 'reseau_exception', 'vitrine_publication',
    'vitrine_horaire', 'vitrine_exception', 'patient_reglage', 'patient_cle', 'sync_ordre_resultat'))
WHERE perimetre_reseau IS DISTINCT FROM (nom_table IN ('pharmacie', 'reseau_adhesion', 'reseau_exception', 'vitrine_publication',
    'vitrine_horaire', 'vitrine_exception', 'patient_reglage', 'patient_cle', 'sync_ordre_resultat'));

DO $controle$
BEGIN
    IF (SELECT count(*) FROM sync_table WHERE perimetre_reseau AND sens = 'montante') <> 9 THEN
        RAISE EXCEPTION '228 : les 9 tables du périmètre réseau doivent être classées « montante » dans sync_table';
    END IF;
END $controle$;

ALTER TABLE sync_parametre ADD COLUMN IF NOT EXISTS perimetre text NOT NULL DEFAULT 'complet';
DO $contrainte$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_sync_parametre_perimetre') THEN
        ALTER TABLE sync_parametre ADD CONSTRAINT ck_sync_parametre_perimetre CHECK (perimetre IN ('complet', 'reseau'));
    END IF;
END $contrainte$;
COMMENT ON COLUMN sync_parametre.perimetre IS 'Script 228 : « complet » (pack G : toutes les tables montantes) ou « reseau » (sans le pack G : sync_table.perimetre_reseau seulement).';

CREATE OR REPLACE FUNCTION sync_sens_effectif(p_table sync_table, p_param sync_parametre) RETURNS text
LANGUAGE sql STABLE AS $$
    SELECT CASE
        WHEN coalesce(p_param.perimetre, 'complet') = 'reseau' AND NOT coalesce(p_table.perimetre_reseau, false) THEN
            CASE b.sens WHEN 'montante' THEN 'jamais' WHEN 'bidirectionnelle' THEN 'descendante' ELSE b.sens END
        ELSE b.sens END
    FROM (SELECT CASE WHEN p_table.nom_table = 'medecin' AND p_param.envoyer_medecins THEN 'montante' ELSE p_table.sens END AS sens) b
$$;

-- Réglé par l'API à chaque passage selon le pack G ; déclencheurs reposés seulement si la valeur change. Renvoie vrai si elle a changé.
CREATE OR REPLACE FUNCTION sync_definir_perimetre(p_perimetre text) RETURNS boolean
LANGUAGE plpgsql AS $$
DECLARE v_avant text;
BEGIN
    IF p_perimetre IS NULL OR p_perimetre NOT IN ('complet', 'reseau') THEN
        RAISE EXCEPTION 'Synchronisation : périmètre inconnu : %', p_perimetre;
    END IF;
    SELECT perimetre INTO v_avant FROM sync_parametre WHERE id = 1 FOR UPDATE;
    IF NOT FOUND OR v_avant = p_perimetre THEN RETURN false; END IF;
    -- Essai réel du 2026-12-11 : reposer les déclencheurs verrouille chaque table ; derrière une longue lecture, l'attente bloquerait la
    -- caisse. 3 secondes au plus, sinon erreur 55P03 et rien de changé : l'API réessaie au passage suivant.
    PERFORM set_config('lock_timeout', '3s', true);
    UPDATE sync_parametre SET perimetre = p_perimetre, modifie_le = now() WHERE id = 1;
    PERFORM sync_installer_declencheurs();
    RETURN true;
END $$;
COMMENT ON FUNCTION sync_definir_perimetre(text) IS 'Script 228 : périmètre envoyé (complet avec le pack G, reseau sans lui) ; repose les déclencheurs si la valeur change.';
