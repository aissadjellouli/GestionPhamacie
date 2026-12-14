-- =====================================================================
-- Tests du script central 132 (engagement de confidentialité de l'intervenant technique) et de son retour, en transaction ANNULÉE, sur une base
-- où les scripts centraux jusqu'au 132 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/132_engagement_confidentialite_intervenant_tests.sql
-- Aller, retour ×2, aller ×2 ; version 1 (empreinte, gabarit) ; ajout seul ; droits ; technicien sans acceptation (rien d'ouvert, société refusée,
-- version ou empreinte différente refusée) ; acceptation liée à l'empreinte du texte exact (texte, empreinte, date, adresse gardés) ; rejeu refusé ;
-- éditeur : liste des techniciens et affectation refusée tant que la version n'est pas acceptée ; nouvelle version : tout est à refaire ;
-- journal des accès sans texte ; le retour est refusé tant qu'une acceptation existe.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../retour/132_engagement_confidentialite_intervenant_retour.sql
\ir ../retour/132_engagement_confidentialite_intervenant_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.engagement_intervenant_version') IS NULL AND to_regclass('public.engagement_intervenant_acceptation') IS NULL
       AND to_regprocedure('public.cloud_ecran_technicien_session(text)') IS NULL AND to_regprocedure('public.cloud_engagement_normaliser(text)') IS NULL
       AND to_regprocedure('public.cloud_ecran_techengagement_accepter(text,integer,text,text,text)') IS NULL, 'retour : tout retiré';
    ASSERT to_regprocedure('public.cloud_ecran_technicien(text)') IS NOT NULL, 'retour : la session du technicien (106) reste';
END $$;
\ir ../132_engagement_confidentialite_intervenant.sql
\ir ../132_engagement_confidentialite_intervenant.sql

CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e132', 'Éditeur 132', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e132@exemple.invalid', 'tests 132');
    PERFORM cloud_compte_distant_creer('titulaire.t132', 'Titulaire 132', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't132@exemple.invalid', 'tests 132');
    PERFORM cloud_compte_distant_creer('tech.a132', 'Amine Technicien', 'technicien', '$2a$12$' || repeat('a', 53), NULL, 'a132@exemple.invalid', 'tests 132');
    PERFORM cloud_compte_distant_creer('tech.b132', 'Brahim Technicien', 'technicien', '$2a$12$' || repeat('b', 53), NULL, 'b132@exemple.invalid', 'tests 132');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e132', 'titulaire.t132', 'tech.a132', 'tech.b132');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT j, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES (repeat('a7', 32), 'editeur.e132'), (repeat('b7', 32), 'titulaire.t132'), (repeat('c7', 32), 'tech.a132'), (repeat('d7', 32), 'tech.b132')) v(j, i)
JOIN compte_distant c ON c.identifiant = v.i;
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000132', 'Essai 132');
INSERT INTO materiel_intervention (numero, officine_id, nature, description) VALUES ('I-2026-9132', 'aaaaaaaa-0000-0000-0000-000000000132', 'panne', 'Écran noir à la caisse 1');

DO $$
DECLARE e text := repeat('a7', 32); ti text := repeat('b7', 32); ta text := repeat('c7', 32); tb text := repeat('d7', 32);
        techa uuid; techb uuid; v1 record; x record; t1 text; h1 text; i1 bigint; n bigint; fn text; refus boolean; t2 text;
BEGIN
    SELECT id INTO techa FROM compte_distant WHERE identifiant = 'tech.a132';
    SELECT id INTO techb FROM compte_distant WHERE identifiant = 'tech.b132';
    SELECT id INTO i1 FROM materiel_intervention WHERE numero = 'I-2026-9132';

    -- ---- Version 1 ----
    SELECT * INTO v1 FROM engagement_intervenant_version WHERE version = 1;
    ASSERT v1.version = 1 AND v1.publiee_le IS NOT NULL, 'version 1 publiée';
    ASSERT v1.empreinte = encode(sha256(convert_to(v1.texte, 'UTF8')), 'hex'), 'empreinte du gabarit = SHA-256 de son UTF-8';
    ASSERT v1.empreinte = cloud_engagement_empreinte(v1.texte) AND v1.texte = cloud_engagement_normaliser(v1.texte), 'gabarit normalisé';
    ASSERT v1.texte LIKE 'Engagement de confidentialité de l''intervenant technique — version 1%', 'titre';
    ASSERT position('[nom et prénom]' IN v1.texte) > 0 AND position('[société]' IN v1.texte) > 0 AND position('le [date et heure]' IN v1.texte) > 0
       AND position('[n°]' IN v1.texte) > 0, 'champs à remplir';
    ASSERT position('**' IN v1.texte) = 0 AND position('☐' IN v1.texte) = 0 AND position('Points à faire valider' IN v1.texte) = 0, 'ni gras, ni case, ni points juriste';
    ASSERT position('article 41 bis 3' IN v1.texte) > 0 AND position('article 301 du code pénal' IN v1.texte) > 0 AND v1.texte LIKE '%8. Sanctions.%', 'huit clauses';
    ASSERT (SELECT count(*) FROM engagement_intervenant_version) = 1, 'une seule version après deux rejeux';

    -- ---- Normalisation ----
    ASSERT cloud_engagement_normaliser(E'  a  \r\nb\t\n\n\n\nc \n') = E'a\nb\n\nc', 'normalisation : LF, fins de ligne, lignes vides, bords';
    ASSERT cloud_engagement_empreinte(E'a\r\nb') = cloud_engagement_empreinte(E'a\nb'), 'CRLF = LF';

    -- ---- Ajout seul ----
    FOREACH fn IN ARRAY ARRAY['UPDATE engagement_intervenant_version SET texte = texte', 'DELETE FROM engagement_intervenant_version', 'TRUNCATE engagement_intervenant_version'] LOOP
        BEGIN EXECUTE fn; ASSERT false, 'refusé : ' || fn; EXCEPTION WHEN raise_exception OR feature_not_supported THEN NULL; END;
    END LOOP;

    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_techengagement_etat(text)', 'cloud_ecran_techengagement_texte(text,text)',
                              'cloud_ecran_techengagement_accepter(text,integer,text,text,text)', 'cloud_ecran_engagement_techniciens(text)',
                              'cloud_ecran_matinter_affecter(text,bigint,uuid,text)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_etat', fn, 'EXECUTE'), 'droits de ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_engagement_normaliser(text)', 'cloud_engagement_empreinte(text)', 'cloud_engagement_remplir(text,text,text,integer)',
                              'cloud_engagement_societe_valide(text)', 'cloud_engagement_ajout_seul()', 'cloud_engagement_version_en_vigueur()',
                              'cloud_engagement_a_jour(uuid)', 'cloud_ecran_technicien_session(text)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE'), 'interne : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['engagement_intervenant_version', 'engagement_intervenant_acceptation'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_ecrans', fn, 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', fn, 'SELECT')
               AND NOT has_table_privilege('public', fn, 'SELECT'), 'table fermée : ' || fn;
    END LOOP;

    -- ---- Technicien A sans acceptation : rien d'ouvert, sauf l'engagement ----
    BEGIN PERFORM * FROM cloud_ecran_techinter_liste(ta, NULL, 1, 10); ASSERT false, 'liste refusée'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM * FROM cloud_ecran_techinter_fiche(ta, i1); ASSERT false, 'fiche refusée'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM * FROM cloud_ecran_techinter_rapport(ta, i1, 'constat', 'travail', NULL, NULL, '{}', false, false, false); ASSERT false, 'rapport refusé'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM * FROM cloud_ecran_techengagement_etat(e); ASSERT false, 'engagement : pas pour l''éditeur'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM * FROM cloud_ecran_techengagement_etat(ti); ASSERT false, 'engagement : pas pour le titulaire'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM * FROM cloud_ecran_engagement_techniciens(ta); ASSERT false, 'liste des techniciens : éditeur seulement'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    SELECT * INTO x FROM cloud_ecran_techengagement_etat(ta);
    ASSERT x.version = 1 AND NOT x.a_jour AND x.nom = 'Amine Technicien' AND x.acceptee_version IS NULL AND x.acceptee_le IS NULL AND x.empreinte_gabarit = v1.empreinte, 'état avant acceptation';

    -- Société : vide, trop courte, crochets, balises
    FOREACH fn IN ARRAY ARRAY['', 'A', '[société]', 'Société <b>', repeat('x', 121)] LOOP
        ASSERT (SELECT statut FROM cloud_ecran_techengagement_texte(ta, fn)) = 'societe', 'société refusée : ' || left(fn, 12);
    END LOOP;
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_texte(ta, NULL)) = 'societe', 'société absente';

    -- Texte affiché
    SELECT * INTO x FROM cloud_ecran_techengagement_texte(ta, '  Maintenance Alger SARL ');
    ASSERT x.statut = 'ok' AND x.version = 1, 'texte affiché';
    t1 := x.texte; h1 := x.empreinte;
    ASSERT position('Amine Technicien' IN t1) > 0 AND position('Maintenance Alger SARL' IN t1) > 0 AND position('pour la version 1 du présent' IN t1) > 0
       AND position('à la date et à l''heure enregistrées par le serveur central lors de l''acceptation' IN t1) > 0, 'champs remplis';
    ASSERT position('[' IN t1) = 0 AND position(']' IN t1) = 0, 'plus aucun champ à remplir';
    ASSERT h1 = encode(sha256(convert_to(t1, 'UTF8')), 'hex'), 'empreinte = SHA-256 du texte affiché';
    ASSERT (SELECT empreinte FROM cloud_ecran_techengagement_texte(ta, 'Maintenance Alger SARL')) = h1, 'même texte, même empreinte';
    ASSERT (SELECT empreinte FROM cloud_ecran_techengagement_texte(ta, 'Autre société')) <> h1, 'autre société, autre empreinte';
    ASSERT (SELECT empreinte FROM cloud_ecran_techengagement_texte(tb, 'Maintenance Alger SARL')) <> h1, 'autre compte, autre empreinte';

    -- Refus : version, empreinte, société
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, 2, 'Maintenance Alger SARL', h1, NULL)) = 'version', 'mauvaise version';
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, NULL, 'Maintenance Alger SARL', h1, NULL)) = 'version', 'version absente';
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, 1, 'Maintenance Alger SARL', repeat('0', 64), NULL)) = 'texte_change', 'empreinte différente';
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, 1, 'Maintenance Alger SARL', NULL, NULL)) = 'texte_change', 'empreinte absente';
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, 1, 'Maintenance Alger SARL', upper(h1), NULL)) = 'texte_change', 'empreinte en majuscules refusée';
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, 1, 'Autre société', h1, NULL)) = 'texte_change', 'société changée après l''affichage';
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, 1, 'X', h1, NULL)) = 'societe', 'société trop courte';
    ASSERT NOT EXISTS (SELECT 1 FROM engagement_intervenant_acceptation), 'aucune acceptation après les refus';

    -- Éditeur : A et B non à jour ; affectation refusée AVANT le code
    ASSERT (SELECT count(*) FROM cloud_ecran_engagement_techniciens(e) WHERE NOT a_jour AND acceptee_version IS NULL AND version_en_vigueur = 1) = 2, 'deux techniciens sans engagement';
    ASSERT (SELECT statut FROM cloud_ecran_matinter_affecter(e, i1, techa, 'faux')) = 'engagement', 'affectation refusée avant le code';
    ASSERT (SELECT technicien_id FROM materiel_intervention WHERE id = i1) IS NULL, 'rien affecté';
    ASSERT (SELECT statut FROM cloud_ecran_matinter_affecter(e, i1, NULL, pg_temp.code_action(e))) = 'ok', 'l''éditeur peut prendre l''intervention lui-même';
    UPDATE materiel_intervention SET technicien_id = NULL WHERE id = i1;

    -- ---- Acceptation (adresse IPv6 + IPv4) ----
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, 1, 'Maintenance Alger SARL', h1, '::1')) = 'ok', 'acceptation';
    SELECT * INTO x FROM engagement_intervenant_acceptation WHERE compte_id = techa;
    ASSERT x.version = 1 AND x.societe = 'Maintenance Alger SARL' AND x.texte = t1 AND x.empreinte = h1 AND x.adresse = '::1'
       AND x.accepte_le > now() - interval '1 minute', 'acceptation gardée : texte exact, empreinte, société, adresse, date';
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, 1, 'Maintenance Alger SARL', h1, NULL)) = 'deja', 'rejeu refusé';
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_texte(ta, 'Maintenance Alger SARL')) = 'deja', 'texte : déjà accepté';
    SELECT * INTO x FROM cloud_ecran_techengagement_etat(ta);
    ASSERT x.a_jour AND x.acceptee_version = 1 AND x.acceptee_empreinte = h1 AND x.acceptee_societe = 'Maintenance Alger SARL' AND x.acceptee_texte = t1
       AND x.acceptee_le IS NOT NULL, 'état après acceptation : version, date, empreinte';
    FOREACH fn IN ARRAY ARRAY['UPDATE engagement_intervenant_acceptation SET societe = societe', 'DELETE FROM engagement_intervenant_acceptation',
                              'TRUNCATE engagement_intervenant_acceptation'] LOOP
        BEGIN EXECUTE fn; ASSERT false, 'refusé : ' || fn; EXCEPTION WHEN raise_exception OR feature_not_supported THEN NULL; END;
    END LOOP;
    -- Une adresse illisible n'est pas gardée ; la société n'est jamais prise dans l'adresse
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(tb, 1, 'Brahim SPA', (SELECT empreinte FROM cloud_ecran_techengagement_texte(tb, 'Brahim SPA')), '10.0.0.1; drop')) = 'ok', 'acceptation de B';
    ASSERT (SELECT adresse FROM engagement_intervenant_acceptation WHERE compte_id = techb) IS NULL, 'adresse illisible : non gardée';

    -- ---- Technicien A à jour : ses écrans s'ouvrent ----
    ASSERT (SELECT count(*) FROM cloud_ecran_techinter_liste(ta, NULL, 1, 10)) = 0, 'liste ouverte (vide : rien d''affecté)';
    ASSERT (SELECT count(*) FROM cloud_ecran_engagement_techniciens(e) WHERE a_jour AND acceptee_version = 1 AND acceptee_le IS NOT NULL) = 2, 'éditeur : deux techniciens à jour';
    ASSERT (SELECT statut FROM cloud_ecran_matinter_affecter(e, i1, techa, pg_temp.code_action(e))) = 'ok', 'affectation d''un technicien à jour';
    ASSERT (SELECT count(*) FROM cloud_ecran_techinter_liste(ta, NULL, 1, 10)) = 1, 'le technicien voit son intervention';

    -- ---- Nouvelle version : tout est à refaire ----
    t2 := replace(v1.texte, 'version 1', 'version 2');
    INSERT INTO engagement_intervenant_version (version, texte, empreinte) VALUES (2, t2, cloud_engagement_empreinte(t2));
    ASSERT (SELECT version FROM cloud_ecran_techengagement_etat(ta)) = 2 AND NOT (SELECT a_jour FROM cloud_ecran_techengagement_etat(ta)), 'version 2 en vigueur, A n''est plus à jour';
    ASSERT (SELECT acceptee_version FROM cloud_ecran_techengagement_etat(ta)) = 1, 'A voit sa version acceptée (1)';
    BEGIN PERFORM * FROM cloud_ecran_techinter_liste(ta, NULL, 1, 10); ASSERT false, 'liste refusée (version 2)'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    ASSERT (SELECT statut FROM cloud_ecran_matinter_affecter(e, i1, techb, pg_temp.code_action(e))) = 'engagement', 'affectation refusée (version 2)';
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, 1, 'Maintenance Alger SARL', h1, NULL)) = 'version', 'l''ancienne version ne s''accepte plus';
    SELECT * INTO x FROM cloud_ecran_techengagement_texte(ta, 'Maintenance Alger SARL');
    ASSERT x.version = 2 AND position('version 2' IN x.texte) > 0 AND x.empreinte <> h1, 'texte de la version 2';
    ASSERT (SELECT statut FROM cloud_ecran_techengagement_accepter(ta, 2, 'Maintenance Alger SARL', x.empreinte, '192.168.1.5')) = 'ok', 'acceptation de la version 2';
    ASSERT (SELECT count(*) FROM engagement_intervenant_acceptation WHERE compte_id = techa) = 2, 'les deux acceptations sont gardées';
    ASSERT (SELECT count(*) FROM cloud_ecran_techinter_liste(ta, NULL, 1, 10)) = 1, 'A voit de nouveau ses interventions';
    ASSERT (SELECT acceptee_version FROM cloud_ecran_engagement_techniciens(e) WHERE id = techa) = 2, 'éditeur : A a accepté la version 2';
    ASSERT (SELECT acceptee_version FROM cloud_ecran_engagement_techniciens(e) WHERE id = techb) = 1 AND NOT (SELECT a_jour FROM cloud_ecran_engagement_techniciens(e) WHERE id = techb), 'éditeur : B a accepté la version 1 seulement';

    -- ---- Journal des accès : sans texte saisi ----
    ASSERT (SELECT count(*) FROM journal_acces_distant WHERE evenement = 'technicien_engagement' AND resultat = 'ok' AND compte_id = techa AND objet ~ '^v[12]:[0-9a-f]{12}$') = 2,
           'journal : deux acceptations de A (version et début d''empreinte)';
    ASSERT (SELECT count(*) FROM journal_acces_distant WHERE evenement = 'technicien_engagement' AND resultat = 'refus') >= 6, 'journal : les refus';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement LIKE 'technicien\_engagement%' AND (objet LIKE '%Maintenance%' OR objet LIKE '%Alger%')), 'journal : aucune société';
END $$;

-- ---- Le retour est refusé tant qu'une acceptation existe (preuves) ----
\echo 'Les deux erreurs qui suivent (retour refusé, transaction annulée jusqu au point de sauvegarde) sont ATTENDUES.'
\set ON_ERROR_STOP off
SAVEPOINT avant_retour;
\ir ../retour/132_engagement_confidentialite_intervenant_retour.sql
\set retour_refuse :ERROR
ROLLBACK TO avant_retour;
\set ON_ERROR_STOP on
\if :retour_refuse
\else
    \echo 'ECHEC : le retour aurait dû être refusé avec des acceptations'
    SELECT 1 / 0;
\endif
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM engagement_intervenant_acceptation) = 3 AND to_regprocedure('public.cloud_ecran_techengagement_accepter(text,integer,text,text,text)') IS NOT NULL,
           'le retour refusé n''a rien changé';
END $$;

ROLLBACK;
\echo 'Tests du script central 132 : tous réussis (transaction annulée)'
