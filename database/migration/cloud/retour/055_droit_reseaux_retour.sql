-- =====================================================================
-- Retour arrière du script central 055 (droit « reseaux » des comptes distants)
--   Ramène la base à l'état qu'elle avait AVANT le script 055. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : aucune (le droit « reseaux » est retiré des comptes ; ils gardent les autres droits qu'ils avaient).
-- Aucune définition à restaurer.
-- =====================================================================
SET client_encoding = 'UTF8';

-- Le droit « reseaux » est retiré ; un compte qui n'avait que lui garde « consulter » (jamais un droit plus large que celui qu'il avait)
DO $retour$
DECLARE r record;
BEGIN
    FOR r IN UPDATE compte_officine x SET droits = CASE WHEN cardinality(array_remove(x.droits, 'reseaux')) >= 1 THEN array_remove(x.droits, 'reseaux')
                                                        ELSE ARRAY['consulter'] END
             WHERE 'reseaux' = ANY (x.droits) RETURNING x.compte_id, x.officine_id LOOP
        INSERT INTO journal_securite (officine_id, certificat_empreinte, evenement, detail)
        VALUES (r.officine_id, NULL, 'droits_compte_distant', 'retour du script central 055 : droit « reseaux » retiré du compte n° ' || left(r.compte_id::text, 8));
    END LOOP;
    ALTER TABLE compte_officine DROP CONSTRAINT IF EXISTS ck_compte_officine_droits;
    ALTER TABLE compte_officine ADD CONSTRAINT ck_compte_officine_droits
        CHECK (cardinality(droits) >= 1 AND droits <@ ARRAY['consulter', 'journal_acces', 'ordres']::text[]);
END $retour$;

-- Fonctions des écrans des réseaux : ouverture de nouveau avec « ordres » (réécriture de leur définition courante)
DO $retour$
DECLARE
    v_noms text[] := ARRAY['cloud_ecran_titulaire_reseaux', 'cloud_ecran_titulaire_charte', 'cloud_ecran_titulaire_signer_charte',
        'cloud_ecran_titulaire_adherer_reseau', 'cloud_ecran_titulaire_quitter_reseau', 'cloud_ecran_titulaire_entraide_reseaux',
        'cloud_ecran_titulaire_entraide_demandes', 'cloud_ecran_titulaire_entraide_liste', 'cloud_ecran_titulaire_entraide_creer',
        'cloud_ecran_titulaire_entraide_demander', 'cloud_ecran_titulaire_entraide_rejoindre', 'cloud_ecran_titulaire_entraide_repondre',
        'cloud_ecran_titulaire_entraide_inviter', 'cloud_ecran_titulaire_entraide_quitter', 'cloud_ecran_titulaire_reseau_membres',
        'cloud_ecran_titulaire_reseau_votes', 'cloud_ecran_titulaire_reseau_proposer_vote', 'cloud_ecran_titulaire_reseau_voter',
        'cloud_ecran_titulaire_reseau_repondre_vote', 'cloud_ecran_titulaire_reseau_signalements', 'cloud_ecran_titulaire_reseau_plaintes',
        'cloud_ecran_titulaire_reseau_porter_plainte'];
    f record; v_def text; v_nouvelle text;
BEGIN
    FOR f IN SELECT p.oid FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (v_noms) LOOP
        v_def := pg_get_functiondef(f.oid);
        v_nouvelle := regexp_replace(v_def, '(cloud_ecran_ouvrir_titulaire\([^;]*?)''reseaux''', '\1''ordres''', 'g');
        IF v_nouvelle <> v_def THEN EXECUTE v_nouvelle; END IF;
    END LOOP;
    -- cloud_poste_compte_droits : « reseaux » n'est plus accepté
    SELECT pg_get_functiondef('cloud_poste_compte_droits(text, text, text[])'::regprocedure) INTO v_def;
    v_nouvelle := replace(v_def, 'ARRAY[''consulter'', ''journal_acces'', ''ordres'', ''reseaux'']', 'ARRAY[''consulter'', ''journal_acces'', ''ordres'']');
    IF v_nouvelle <> v_def THEN EXECUTE v_nouvelle; END IF;
END $retour$;
