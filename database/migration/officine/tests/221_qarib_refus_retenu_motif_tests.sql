-- Tests du 221 (transaction annulée) : raison gardée pendant la retenue seulement, vidée dès que la retenue est levée ou que l'état change
-- (rendue, ouverte, effacée par la fonction du 212), liste fermée, commentaire obligatoire pour « autre », aller, retour, aller.
BEGIN;
\ir ../221_qarib_refus_retenu_motif.sql
\ir ../221_qarib_refus_retenu_motif.sql
DO $t$
DECLARE u bigint; v_cle text;
BEGIN
    SELECT id INTO u FROM utilisateur ORDER BY id LIMIT 1;
    SELECT cle_id INTO v_cle FROM patient_cle ORDER BY version DESC LIMIT 1;
    IF v_cle IS NULL THEN
        v_cle := '4269889431e31319';
        INSERT INTO patient_cle (cle_id, cle_publique, version, cree_par)
        VALUES (v_cle, 'BFFcPW6545a5BNP-yn9U_c0MwemXvzddylFa0KbDtANfRTa-OlDzGPv5pUdZAqIhUCvvDVfgjFOyzApW8X2fk1Q', 1, u);
    END IF;
    INSERT INTO patient_ordonnance_locale (dossier_id, rang_choix, cle_id, pseudonyme, prenom, enveloppe, enveloppe_empreinte, taille_octets, efface_avant)
    VALUES ('essai-221-a', 1, v_cle, 'Patient 4F2A', 'Fatima', decode(repeat('ab', 150), 'hex'), repeat('b', 64), 150, now() + interval '3 days'),
           ('essai-221-b', 1, v_cle, 'Patient 4F2B', 'Karim', decode(repeat('ab', 150), 'hex'), repeat('c', 64), 150, now() + interval '3 days');

    -- Sans retenue, la raison ne tient pas : le déclencheur la vide (aucune écriture refusée)
    UPDATE patient_ordonnance_locale SET refus_motif = 'surcharge', refus_poste = 'POSTE1' WHERE dossier_id = 'essai-221-a';
    IF EXISTS (SELECT 1 FROM patient_ordonnance_locale WHERE dossier_id = 'essai-221-a' AND (refus_motif IS NOT NULL OR refus_poste IS NOT NULL)) THEN
        RAISE EXCEPTION '221 : raison gardée sans retenue';
    END IF;

    -- Retenue de refus : raison, commentaire et poste gardés
    UPDATE patient_ordonnance_locale SET pris_par = u, pris_le = now(), prise_jusqua = now() + interval '10 minutes',
           refus_motif = 'autre', refus_commentaire = 'Panne de courant', refus_poste = 'POSTE1' WHERE dossier_id = 'essai-221-a';
    IF NOT EXISTS (SELECT 1 FROM patient_ordonnance_locale WHERE dossier_id = 'essai-221-a' AND refus_motif = 'autre'
                   AND refus_commentaire = 'Panne de courant' AND refus_poste = 'POSTE1') THEN
        RAISE EXCEPTION '221 : raison non gardée pendant la retenue';
    END IF;

    -- Liste fermée ; commentaire obligatoire pour « autre » ; commentaire ou poste sans raison refusés
    BEGIN
        UPDATE patient_ordonnance_locale SET refus_motif = 'motif_libre' WHERE dossier_id = 'essai-221-a';
        RAISE EXCEPTION '221 : motif hors liste accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE patient_ordonnance_locale SET refus_commentaire = NULL WHERE dossier_id = 'essai-221-a';
        RAISE EXCEPTION '221 : « autre » sans commentaire accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE patient_ordonnance_locale SET refus_motif = NULL WHERE dossier_id = 'essai-221-a';
        RAISE EXCEPTION '221 : commentaire sans raison accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;

    -- Ordonnance rendue (retenue levée) : tout est vidé
    UPDATE patient_ordonnance_locale SET pris_par = NULL, pris_le = NULL, prise_jusqua = NULL WHERE dossier_id = 'essai-221-a';
    IF EXISTS (SELECT 1 FROM patient_ordonnance_locale WHERE dossier_id = 'essai-221-a'
               AND (refus_motif IS NOT NULL OR refus_commentaire IS NOT NULL OR refus_poste IS NOT NULL)) THEN
        RAISE EXCEPTION '221 : raison gardée après la levée de la retenue';
    END IF;

    -- Ordonnance ouverte par un pharmacien (état « prise ») : vidé
    UPDATE patient_ordonnance_locale SET pris_par = u, pris_le = now(), prise_jusqua = now() + interval '10 minutes', refus_motif = 'fermeture'
    WHERE dossier_id = 'essai-221-a';
    UPDATE patient_ordonnance_locale SET etat = 'prise' WHERE dossier_id = 'essai-221-a';
    IF EXISTS (SELECT 1 FROM patient_ordonnance_locale WHERE dossier_id = 'essai-221-a' AND refus_motif IS NOT NULL) THEN
        RAISE EXCEPTION '221 : raison gardée sur une ordonnance ouverte';
    END IF;

    -- Effacement par la fonction du script 212 (non modifiée) : vidé, sans erreur
    UPDATE patient_ordonnance_locale SET pris_par = u, pris_le = now(), prise_jusqua = now() + interval '10 minutes',
           refus_motif = 'surcharge', refus_poste = 'POSTE2' WHERE dossier_id = 'essai-221-b';
    IF NOT patient_ordonnance_effacer('essai-221-b') THEN
        RAISE EXCEPTION '221 : effacement refusé';
    END IF;
    IF EXISTS (SELECT 1 FROM patient_ordonnance_locale WHERE dossier_id = 'essai-221-b' AND (refus_motif IS NOT NULL OR refus_poste IS NOT NULL)) THEN
        RAISE EXCEPTION '221 : raison gardée sur une ordonnance effacée';
    END IF;
END $t$;

-- Aller, retour (deux fois), aller : structure revenue puis reposée
\ir ../retour/221_qarib_refus_retenu_motif_retour.sql
\ir ../retour/221_qarib_refus_retenu_motif_retour.sql
DO $r$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'patient_ordonnance_locale'
               AND column_name IN ('refus_motif', 'refus_commentaire', 'refus_poste'))
       OR EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'trg_patient_ordonnance_locale_refus_retenu')
       OR to_regprocedure('public.patient_ordonnance_locale_refus_retenu()') IS NOT NULL THEN
        RAISE EXCEPTION '221 : le retour laisse des colonnes, le déclencheur ou la fonction';
    END IF;
END $r$;
\ir ../221_qarib_refus_retenu_motif.sql
DO $a$
BEGIN
    IF (SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'patient_ordonnance_locale'
        AND column_name IN ('refus_motif', 'refus_commentaire', 'refus_poste')) <> 3
       OR NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'trg_patient_ordonnance_locale_refus_retenu') THEN
        RAISE EXCEPTION '221 : colonnes ou déclencheur absents après le second aller';
    END IF;
END $a$;
\echo 'Tests 221 : OK (transaction annulée)'
ROLLBACK;
