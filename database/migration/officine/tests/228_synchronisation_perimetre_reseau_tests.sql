-- Tests du script 228 (à passer après 228, dans une transaction annulée, par le propriétaire de la base ou un superutilisateur).
-- Classement des 9 tables du périmètre réseau ; en périmètre « reseau » : déclencheurs posés seulement sur ces tables, liste des tables
-- envoyées réduite, une modification hors périmètre n'entre pas dans la file et une modification du périmètre y entre ; retour en
-- « complet » : toutes les tables montantes ; valeur inconnue refusée ; retour puis aller.
SET client_encoding = 'UTF8';
BEGIN;
DO $t$
DECLARE v_avant bigint; v_n int; v_montantes int;
BEGIN
    IF (SELECT count(*) FROM sync_table WHERE perimetre_reseau) <> 9 THEN RAISE EXCEPTION '228 : 9 tables attendues dans le périmètre'; END IF;
    IF (SELECT perimetre FROM sync_parametre WHERE id = 1) NOT IN ('complet', 'reseau') THEN RAISE EXCEPTION '228 : périmètre invalide'; END IF;

    UPDATE sync_parametre SET perimetre = 'complet', active = true WHERE id = 1;
    PERFORM sync_installer_declencheurs();
    SELECT count(*) INTO v_montantes FROM sync_tables_envoyees();

    IF NOT sync_definir_perimetre('reseau') THEN RAISE EXCEPTION '228 : passage en reseau non signalé'; END IF;
    IF sync_definir_perimetre('reseau') THEN RAISE EXCEPTION '228 : même valeur signalée comme changée'; END IF;
    SELECT count(*) INTO v_n FROM pg_trigger tg JOIN pg_class c ON c.oid = tg.tgrelid WHERE tg.tgname = 'zz_sync_sortie';
    IF v_n <> (SELECT count(*) FROM sync_table s JOIN pg_tables t ON t.schemaname = 'public' AND t.tablename = s.nom_table WHERE s.perimetre_reseau) THEN
        RAISE EXCEPTION '228 : % déclencheurs en périmètre reseau', v_n;
    END IF;
    IF EXISTS (SELECT 1 FROM sync_tables_envoyees() x JOIN sync_table s ON s.nom_table = x WHERE NOT s.perimetre_reseau) THEN
        RAISE EXCEPTION '228 : table hors périmètre dans la liste des tables envoyées';
    END IF;
    IF (SELECT sync_sens_effectif(s, p) FROM sync_table s, sync_parametre p WHERE s.nom_table = 'parametre_sauvegarde' AND p.id = 1)
       IS DISTINCT FROM 'descendante' THEN RAISE EXCEPTION '228 : bidirectionnelle hors périmètre non ramenée à descendante'; END IF;

    SELECT coalesce(max(id), 0) INTO v_avant FROM sync_sortie;
    UPDATE pharmacie SET nom = nom;
    UPDATE parametre_sauvegarde SET id = id;
    IF NOT EXISTS (SELECT 1 FROM sync_sortie WHERE id > v_avant AND nom_table = 'pharmacie') AND EXISTS (SELECT 1 FROM pharmacie) THEN
        RAISE EXCEPTION '228 : modification du périmètre absente de la file';
    END IF;
    IF EXISTS (SELECT 1 FROM sync_sortie WHERE id > v_avant AND nom_table <> 'pharmacie') THEN
        RAISE EXCEPTION '228 : modification hors périmètre inscrite dans la file';
    END IF;

    IF NOT sync_definir_perimetre('complet') THEN RAISE EXCEPTION '228 : retour en complet non signalé'; END IF;
    IF (SELECT count(*) FROM sync_tables_envoyees()) <> v_montantes THEN RAISE EXCEPTION '228 : complet ne rend pas toutes les tables'; END IF;
    BEGIN
        PERFORM sync_definir_perimetre('tout');
        RAISE EXCEPTION '228 : valeur inconnue acceptée';
    EXCEPTION WHEN raise_exception THEN
        IF SQLERRM LIKE '228 :%' THEN RAISE; END IF;
    END;
    RAISE NOTICE 'Tests 228 : OK';
END $t$;
\ir ../retour/228_synchronisation_perimetre_reseau_retour.sql
DO $r$
BEGIN
    IF to_regprocedure('public.sync_definir_perimetre(text)') IS NOT NULL
       OR EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name IN ('sync_table', 'sync_parametre') AND column_name IN ('perimetre', 'perimetre_reseau')) THEN
        RAISE EXCEPTION '228 : retour incomplet';
    END IF;
END $r$;
\ir ../228_synchronisation_perimetre_reseau.sql
\ir ../228_synchronisation_perimetre_reseau.sql
DO $a$ BEGIN
    IF (SELECT count(*) FROM sync_table WHERE perimetre_reseau) <> 9 THEN RAISE EXCEPTION '228 : aller après retour incomplet'; END IF;
    RAISE NOTICE 'Tests 228 (retour puis aller) : OK';
END $a$;
ROLLBACK;
