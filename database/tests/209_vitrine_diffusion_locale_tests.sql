-- =====================================================================
-- Tests du script 209 (Tracodex Qarib, diffusion : dernière diffusion reçue du serveur central, gardée au poste) et de son retour arrière,
-- en transaction ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 208 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/tests/209_vitrine_diffusion_locale_tests.sql
-- Rejeu sans erreur ; aucune ligne créée par le script ; une seule ligne (id = 1) ; adresse https sans espace, requête ni ancre ; textes de
-- 3 à 80 caractères sans balise ; QR sans adresse refusé ; identifiant public (12 caractères a-z, 2-7) seulement si l'officine est publiée ;
-- classement sync_table « jamais » (aucun déclencheur de sortie) ; aller, retour, aller. Données fabriquées, annulées avec la transaction.
-- =====================================================================
BEGIN;

\ir ../migration/209_vitrine_diffusion_locale.sql
\ir ../migration/209_vitrine_diffusion_locale.sql

DO $$
DECLARE refuse boolean;
BEGIN
    ASSERT (SELECT count(*) FROM vitrine_diffusion_locale) = 0, 'aucune ligne créée par le script';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'vitrine_diffusion_locale') = 'jamais', 'classée « jamais » : ne part jamais au central';
    ASSERT (SELECT cle_colonnes FROM sync_table WHERE nom_table = 'vitrine_diffusion_locale') = '{id}', 'clé de la ligne';

    INSERT INTO vitrine_diffusion_locale (adresse_officielle, qr_ticket, texte_fr, texte_ar, service_ouvert, publiee, id_public)
    VALUES ('https://qarib.exemple.dz', true, 'Pharmacies ouvertes et de garde près de chez vous', 'الصيدليات المفتوحة والمناوبة بالقرب منك', true, true, 'abcdefghij23');
    ASSERT (SELECT count(*) FROM vitrine_diffusion_locale) = 1 AND (SELECT id FROM vitrine_diffusion_locale) = 1, 'ligne créée avec id = 1';
    UPDATE vitrine_diffusion_locale SET adresse_officielle = 'https://qarib.exemple.dz/qarib', recu_le = now();
    ASSERT (SELECT adresse_officielle FROM vitrine_diffusion_locale) = 'https://qarib.exemple.dz/qarib', 'adresse avec un chemin acceptée';

    -- Une seule ligne
    refuse := false;
    BEGIN INSERT INTO vitrine_diffusion_locale (id, texte_fr, texte_ar) VALUES (2, 'Texte', 'نص طويل'); EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'deuxième ligne refusée';
    -- Adresse
    DECLARE a text; BEGIN
        FOREACH a IN ARRAY ARRAY['http://qarib.exemple.dz', 'https://', 'https://qa rib.dz', 'https://qarib.dz/?x=1', 'https://qarib.dz/#/x', 'https://qarib.dz/<b>', repeat('h', 8)] LOOP
            refuse := false;
            BEGIN UPDATE vitrine_diffusion_locale SET adresse_officielle = a; EXCEPTION WHEN check_violation THEN refuse := true; END;
            ASSERT refuse, 'adresse refusée : ' || a;
        END LOOP;
    END;
    -- Textes
    refuse := false;
    BEGIN UPDATE vitrine_diffusion_locale SET texte_fr = 'ab'; EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'texte français trop court refusé';
    refuse := false;
    BEGIN UPDATE vitrine_diffusion_locale SET texte_ar = 'نص <b>'; EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'balise refusée';
    refuse := false;
    BEGIN UPDATE vitrine_diffusion_locale SET texte_fr = repeat('x', 81); EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'texte français trop long refusé';
    -- QR sans adresse
    refuse := false;
    BEGIN UPDATE vitrine_diffusion_locale SET adresse_officielle = NULL; EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'QR des tickets sans adresse officielle refusé';
    UPDATE vitrine_diffusion_locale SET qr_ticket = false, adresse_officielle = NULL, publiee = false, id_public = NULL;
    -- Identifiant public : seulement si publiée, 12 caractères a-z 2-7
    refuse := false;
    BEGIN UPDATE vitrine_diffusion_locale SET id_public = 'abcdefghij23'; EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'identifiant public d''une officine non publiée refusé';
    refuse := false;
    BEGIN UPDATE vitrine_diffusion_locale SET publiee = true, id_public = 'ABCDEFGHIJ23'; EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'identifiant public en majuscules refusé';
    refuse := false;
    BEGIN UPDATE vitrine_diffusion_locale SET publiee = true, id_public = 'abcdefghij01'; EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'chiffres 0 et 1 refusés (alphabet base32)';
    UPDATE vitrine_diffusion_locale SET publiee = true, id_public = 'abcdefghij23';
    ASSERT (SELECT id_public FROM vitrine_diffusion_locale) = 'abcdefghij23', 'identifiant public valide';
    -- Rien ne part au central
    ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid = 'vitrine_diffusion_locale'::regclass AND NOT t.tgisinternal), 'aucun déclencheur de sortie';
END $$;

-- ---- Retour arrière (rejouable), puis aller de nouveau ----
\ir ../migration/retour/209_vitrine_diffusion_locale_retour.sql
\ir ../migration/retour/209_vitrine_diffusion_locale_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('vitrine_diffusion_locale') IS NULL, 'retour : table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'vitrine_diffusion_locale'), 'retour : sync_table nettoyée';
    ASSERT to_regclass('vitrine_publication') IS NOT NULL, 'retour : tables du 207 intactes';
END $$;
\ir ../migration/209_vitrine_diffusion_locale.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM vitrine_diffusion_locale) = 0, 'aller après retour : aucune ligne';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'vitrine_diffusion_locale') = 'jamais', 'aller après retour : classement rétabli';
END $$;

\echo 'Tests 209 : OK (transaction annulée)'
ROLLBACK;
