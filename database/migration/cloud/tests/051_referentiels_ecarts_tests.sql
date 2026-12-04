-- =====================================================================
-- Tests du script 051 (référentiels proposés par le serveur central, lot RS3d), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/051_referentiels_ecarts_tests.sql
-- Empreintes reçues : format contrôlé, écarts (ajout, correction, en trop utilisée ou non), référentiel non comparable si une colonne
-- manque au central, une réception par heure ; écran du titulaire (droit « ordres ») ; proposition : contrôles avant le code, ordre(s)
-- « referentiel » publiés (format, version, retraits des lignes inutilisées seulement), une seule proposition ouverte, refus mémorisé
-- jusqu'à une nouvelle version ; publication réservée au propriétaire ; aucun droit direct.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'referentiel_ecart', 'SELECT'), 'écarts : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'referentiel_reception', 'INSERT'), 'réceptions : aucun droit direct';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_referentiels_empreintes(text, jsonb)', 'EXECUTE'), 'réception pour l''API';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_proposer_referentiel(text, uuid, text)', 'EXECUTE'), 'proposition pour les écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_referentiel_publier(text)', 'EXECUTE'), 'publication : propriétaire seulement';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_referentiels_empreintes(text, jsonb)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_ordre_central_type') LIKE '%''referentiel''%'
       AND (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_ordre_central_type') LIKE '%''activation_offre''%', 'type ajouté, types existants gardés';
END $$;

INSERT INTO officine (id, libelle) VALUES ('11111111-0000-0000-0000-000000000511', 'Essai 0511');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '1', '11111111-0000-0000-0000-000000000511', 'principal', '5111', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t511', 'Titulaire T 0511', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't511@exemple.invalid', 'tests 051');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par)
SELECT c.id, '11111111-0000-0000-0000-000000000511', 'tests 051' FROM compte_distant c WHERE c.identifiant = 'titulaire.t511';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('51', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t511';

CREATE FUNCTION pg_temp.code_action() RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = repeat('51', 32);
    SELECT repeat('c', 64);
$$;

-- Empreintes « parfaites » d'un référentiel, calculées comme l'officine (script local 183)
CREATE FUNCTION pg_temp.empreintes(p_table text, p_cols text[]) RETURNS jsonb LANGUAGE plpgsql AS $$
DECLARE expr text; res jsonb;
BEGIN
    SELECT string_agg(format('coalesce(%I::text, '''')', c), ', ' ORDER BY o) INTO expr FROM unnest(p_cols) WITH ORDINALITY x(c, o);
    EXECUTE format('SELECT jsonb_agg(jsonb_build_object(''c'', %1$I::text, ''e'', left(md5(concat_ws(''|'', %2$s)), 16), ''u'', false)) FROM %3$I',
                   p_cols[1], expr, 'ref_' || p_table) INTO res;
    RETURN jsonb_build_object('nom', p_table, 'colonnes', to_jsonb(p_cols), 'lignes', res);
END $$;

DO $$
DECLARE cert text := repeat('a', 63) || '1'; j text := repeat('51', 32); off uuid := '11111111-0000-0000-0000-000000000511';
        reg jsonb; com jsonb; r record; v int; refuse boolean := false;
BEGIN
    PERFORM set_config('app.officine_id', off::text, true);
    -- Format refusé, puis empreintes : région identique ; communes : une absente (ajout), une différente (correction), une en trop
    -- utilisée, une en trop inutilisée
    ASSERT (SELECT statut FROM cloud_poste_referentiels_empreintes(cert, '{"format": "autre"}'::jsonb)) = 'format', 'format contrôlé';
    reg := pg_temp.empreintes('region', ARRAY['code', 'nom']);
    com := pg_temp.empreintes('commune', ARRAY['id', 'wilaya_code', 'daira_id', 'nom', 'nom_ar', 'daira_a_confirmer', 'source']);
    com := jsonb_set(com, '{lignes}', (SELECT jsonb_agg(CASE WHEN l ->> 'c' = '2' THEN jsonb_set(l, '{e}', '"0000000000000000"') ELSE l END)
                                       FROM jsonb_array_elements(com -> 'lignes') l WHERE l ->> 'c' <> '1')
                                      || '[{"c": "99001", "e": "1111111111111111", "u": true}, {"c": "99002", "e": "2222222222222222", "u": false}]'::jsonb);
    ASSERT (SELECT statut FROM cloud_poste_referentiels_empreintes(cert, jsonb_build_object('format', 'empreintes-v1', 'referentiels', jsonb_build_array(reg, com)))) = 'ok', 'empreintes reçues';
    ASSERT (SELECT string_agg(nature || ':' || cle || ':' || utilisee, ',' ORDER BY nature, cle) FROM referentiel_ecart WHERE officine_id = off)
         = 'ajout:1:false,correction:2:false,en_trop:99001:true,en_trop:99002:false', 'écarts calculés';
    ASSERT (SELECT statut FROM cloud_poste_referentiels_empreintes(cert, jsonb_build_object('format', 'empreintes-v1', 'referentiels', jsonb_build_array(reg)))) = 'trop_tot', 'une réception par heure';
    -- Colonne inconnue du central : non comparable (aucun écart pour ce référentiel)
    UPDATE referentiel_reception SET recue_le = now() - interval '2 hours' WHERE officine_id = off;
    ASSERT (SELECT statut FROM cloud_poste_referentiels_empreintes(cert, jsonb_build_object('format', 'empreintes-v1', 'referentiels',
            jsonb_build_array(jsonb_build_object('nom', 'region', 'colonnes', '["code", "nom", "inconnue"]'::jsonb, 'lignes', '[]'::jsonb))))) = 'format',
        'colonne hors de la liste permise : format';

    -- Écran sans droit « ordres » : rien ; avec : une ligne par référentiel
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_referentiels(j, off)), 'droit « ordres » exigé';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_proposer_referentiel(j, off, pg_temp.code_action())) = 'refuse', 'proposition : droit exigé';
    UPDATE compte_officine SET droits = array_append(droits, 'ordres') WHERE officine_id = off;
    SELECT * INTO r FROM cloud_ecran_titulaire_referentiels(j, off) x WHERE x.referentiel = 'commune';
    ASSERT r.ajouts = 1 AND r.corrections = 1 AND r.en_trop = 2 AND r.retirables = 1 AND r.comparable AND r.version_reference = 1, 'écran : écarts de la commune';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_referentiels(j, off)) = 4, 'une ligne par référentiel';

    -- Proposition : code faux (rien n'est créé), puis ordre publié ; une seule ouverte
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_proposer_referentiel(j, off, repeat('d', 64))) = 'faux', 'code faux';
    ASSERT NOT EXISTS (SELECT 1 FROM ordre_central WHERE officine_id = off AND type = 'referentiel'), 'rien avant le bon code';
    SELECT * INTO r FROM cloud_ecran_titulaire_proposer_referentiel(j, off, pg_temp.code_action());
    ASSERT r.statut = 'ok' AND r.ordres = 1, 'une proposition, un ordre';
    SELECT * INTO r FROM ordre_central WHERE officine_id = off AND type = 'referentiel';
    ASSERT r.origine = 'titulaire' AND r.donnees ->> 'format' = 'referentiel-v1' AND (r.donnees ->> 'version')::int = 1
       AND (SELECT string_agg(l ->> 'id', ',' ORDER BY l ->> 'id') FROM jsonb_array_elements(r.donnees -> 'tables' -> 'commune') l) = '1,2'
       AND r.donnees -> 'retraits' -> 'commune' = '["99002"]'::jsonb, 'ordre : ajout et correction, retrait de la seule ligne inutilisée';
    ASSERT EXISTS (SELECT 1 FROM descendant d WHERE d.officine_id = off AND d.nom_table = 'ordre_central'), 'ordre publié sur la voie descendante';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_proposer_referentiel(j, off, pg_temp.code_action())) = 'deja_en_cours', 'une seule proposition ouverte';
    -- Refus de l'officine mémorisé jusqu'à une nouvelle version
    UPDATE ordre_central SET statut = 'refuse' WHERE officine_id = off AND type = 'referentiel';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_proposer_referentiel(j, off, pg_temp.code_action())) = 'refus_memorise', 'refus mémorisé';
    v := cloud_referentiel_publier('Essai 051 : nouvelle version');
    ASSERT v = 2, 'version publiée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_proposer_referentiel(j, off, pg_temp.code_action())) = 'ok', 'nouvelle version : nouvelle proposition';
    -- Ordre du titulaire hors format refusé par la table
    BEGIN
        INSERT INTO ordre_central (officine_id, type, donnees, auteur, expire_le, origine) VALUES (off, 'referentiel', '{"format": "x"}', 'essai', now() + interval '1 hour', 'titulaire');
    EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'données de l''ordre contrôlées par la table';
END $$;

\echo 'Tests 051 : tous réussis (transaction annulée)'
ROLLBACK;
