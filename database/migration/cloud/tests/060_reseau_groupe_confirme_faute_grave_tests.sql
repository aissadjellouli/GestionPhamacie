-- =====================================================================
-- Tests du script 060 (réseaux d'officines : groupe confirmé par chaque officine, rappel avant expulsion, faute grave prouvée), en
-- transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/060_reseau_groupe_confirme_faute_grave_tests.sql
-- Groupe : sans confirmation de chaque officine aucun groupe (transition comprise) ; confirmation et retrait depuis le poste ; état.
-- Expulsion : refusée sans rappel préalable (« rappel »), jamais directe avec « faute_grave » ; faute grave : demande du membre, dossier de
-- l'éditeur, vote ouvert seulement après « prouvée », « non prouvée » refusée et notifiée, tout journalisé ; droits.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reseau_groupe_confirmation', 'SELECT'), 'confirmations : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_faute_grave', 'SELECT'), 'fautes graves : aucun droit direct';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_groupe_confirmer(text, boolean)', 'EXECUTE'), 'confirmation pour l''API des postes';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_groupe_etat(text)', 'EXECUTE'), 'état pour l''API des postes';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_editeur_reseau_faute_decider(text, bigint, text, text, text)', 'EXECUTE'), 'décision pour les écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_reseau_groupe_officines(uuid)', 'EXECUTE'), 'fonction interne';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_titulaire_reseau_faute_grave(text, uuid, uuid, uuid, text, text, text)', 'EXECUTE'), 'fermée à PUBLIC';
END $$;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000601', 'Essai 0601 A'), ('bbbbbbbb-0000-0000-0000-000000000601', 'Essai 0601 B'),
    ('cccccccc-0000-0000-0000-000000000601', 'Essai 0601 C'), ('dddddddd-0000-0000-0000-000000000601', 'Essai 0601 D');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '9', 'aaaaaaaa-0000-0000-0000-000000000601', 'principal', '6011', now() + interval '1 year'),
       (repeat('b', 63) || '9', 'bbbbbbbb-0000-0000-0000-000000000601', 'principal', '6012', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t601', 'Titulaire 0601', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't601@exemple.invalid', 'tests 060');
    PERFORM cloud_compte_distant_creer('editeur.e601', 'Éditeur 0601', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e601@exemple.invalid', 'tests 060');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 060', ARRAY['consulter', 'journal_acces', 'ordres', 'reseaux'] FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t601' AND o.libelle LIKE 'Essai 0601 %';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('60', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t601';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('6e', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'editeur.e601';
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c WHERE o.libelle LIKE 'Essai 0601 %' AND c.identifiant = 'titulaire.t601';

CREATE FUNCTION pg_temp.code(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.textes(p_officine uuid, p_sujet text) RETURNS text LANGUAGE plpgsql AS $$
DECLARE t text;
BEGIN
    PERFORM set_config('app.officine_id', p_officine::text, true);
    SELECT string_agg(o.donnees ->> 'texte', ' | ') INTO t FROM ordre_central o WHERE o.officine_id = p_officine AND o.type = 'reseau_message' AND o.donnees ->> 'sujet' = p_sujet;
    PERFORM set_config('app.officine_id', '', true);
    RETURN coalesce(t, '');
END $$;

-- ---- M3 : groupe confirmé par chaque officine (miroirs de A et B : groupe actif, B détient X60) ----
DO $$
DECLARE o record;
BEGIN
    FOR o IN SELECT * FROM (VALUES ('aaaaaaaa-0000-0000-0000-000000000601'::uuid, 'Pharmacie A'), ('bbbbbbbb-0000-0000-0000-000000000601'::uuid, 'Pharmacie B')) x(id, nom) LOOP
        PERFORM set_config('app.officine_id', o.id::text, true);
        INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, telephone, wilaya_code, commune)
        VALUES (o.id, 1, 1, 1, o.nom, '021000000', '16', 'Alger-Centre');
        INSERT INTO reseau_adhesion (officine_id, cercle, sync_epoque, sync_numero, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
        VALUES (o.id, 'groupe', 1, 2, true, 'quantite', false, false, NULL, 0, NULL);
    END LOOP;
    PERFORM set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000000601', true);
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, actif, bloque_vente, liste_psychotrope)
    VALUES ('bbbbbbbb-0000-0000-0000-000000000601', 1, 1, 3, 'X60', true, false, NULL);
    INSERT INTO lot (officine_id, id, sync_epoque, sync_numero, produit_id, quantite_disponible, bloque, date_peremption)
    VALUES ('bbbbbbbb-0000-0000-0000-000000000601', 1, 1, 4, 1, 10, false, current_date + 100);
END $$;
DO $$
DECLARE r record; n int;
BEGIN
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000601', true);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_reseau_groupe_officines('aaaaaaaa-0000-0000-0000-000000000601')), 'transition : aucune confirmation, aucun groupe';
    SELECT count(*) INTO n FROM cloud_poste_reseau_groupe(repeat('a', 63) || '9', 'X60', NULL, 1) g WHERE g.statut = 'ok';
    ASSERT n = 0, 'sans confirmation : la recherche ne voit personne';
    SELECT * INTO r FROM cloud_poste_reseau_groupe_etat(repeat('a', 63) || '9');
    ASSERT NOT r.confirme AND r.autres_officines = 3 AND r.autres_confirmees = 0, 'état : rien de confirmé, trois autres officines du titulaire';
    ASSERT (SELECT statut FROM cloud_poste_reseau_groupe_confirmer(repeat('a', 63) || '9', NULL)) = 'format', 'valeur absente refusée';
    ASSERT (SELECT statut FROM cloud_poste_reseau_groupe_confirmer(repeat('a', 63) || '9', true)) = 'ok', 'A confirme';
    SELECT count(*) INTO n FROM cloud_poste_reseau_groupe(repeat('a', 63) || '9', 'X60', NULL, 1) g WHERE g.statut = 'ok';
    ASSERT n = 0, 'A seule a confirmé : toujours aucun groupe';
    PERFORM set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000000601', true);
    ASSERT (SELECT statut FROM cloud_poste_reseau_groupe_confirmer(repeat('b', 63) || '9', true)) = 'ok', 'B confirme';
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000601', true);
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '9', 'X60', NULL, 1);
    ASSERT r.statut = 'ok' AND r.nom = 'Pharmacie B' AND r.quantite = 10, 'les deux ont confirmé : groupe actif';
    SELECT * INTO r FROM cloud_poste_reseau_groupe_etat(repeat('a', 63) || '9');
    ASSERT r.confirme AND r.confirmee_le IS NOT NULL AND r.autres_confirmees = 1, 'état : confirmé, une autre officine confirmée';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reseau_groupe_confirmation'), 'journalisé';
    -- Retrait de la confirmation par B : le groupe disparaît pour A
    PERFORM set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000000601', true);
    PERFORM cloud_poste_reseau_groupe_confirmer(repeat('b', 63) || '9', false);
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000601', true);
    SELECT count(*) INTO n FROM cloud_poste_reseau_groupe(repeat('a', 63) || '9', 'X60', NULL, 1) g WHERE g.statut = 'ok';
    ASSERT n = 0, 'confirmation retirée : plus de groupe';
END $$;

-- ---- B2 : réseau E1 (A, B, C, D) ----
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT '11111111-0000-0000-0000-000000000601', 'Essai 601', 'essai601', 'public', 'aaaaaaaa-0000-0000-0000-000000000601', id FROM compte_distant WHERE identifiant = 'titulaire.t601';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT '11111111-0000-0000-0000-000000000601', o.id, c.id FROM officine o, compte_distant c WHERE o.libelle LIKE 'Essai 0601 %' AND c.identifiant = 'titulaire.t601';
DO $$
DECLARE j text := repeat('60', 32); je text := repeat('6e', 32); en uuid := '11111111-0000-0000-0000-000000000601';
        a uuid := 'aaaaaaaa-0000-0000-0000-000000000601'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000601';
        c uuid := 'cccccccc-0000-0000-0000-000000000601'; d uuid := 'dddddddd-0000-0000-0000-000000000601'; f1 bigint; f2 bigint; x record; refuse boolean := false;
BEGIN
    -- Expulsion : rappel préalable exigé ; « faute_grave » jamais proposée directement
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, a, en, 'expulsion', c, NULL, 'accord_non_respecte', 'Accord non tenu', pg_temp.code(j))) = 'rappel',
        'sans rappel à l''ordre préalable : refusée (statut rappel)';
    INSERT INTO reseau_signalement (reseau, officine_id, regle, faits, nombre, jour, palier, cree_le)
    VALUES ('entraide:' || en, c, 'limites', 'essai', 3, current_date - 40, 'rappel', now() - interval '40 days');
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, a, en, 'expulsion', c, NULL, 'faute_grave', 'Trop grave', pg_temp.code(j))) = 'raison',
        'faute grave : jamais en proposition directe';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, a, en, 'expulsion', c, NULL, 'accord_non_respecte', 'Accord non tenu', pg_temp.code(j))) = 'ok',
        'avec rappel préalable : vote ouvert';
    UPDATE reseau_vote SET statut = 'annule', clos_le = now() WHERE entraide_id = en AND statut = 'ouvert';

    -- F7 : l'exclusion décidée par vote n'envoie au poste que la catégorie du motif, jamais le texte libre
    PERFORM cloud_reseau_exclure('entraide:' || en, d, 'vote', 'texte libre confidentiel du motif', NULL, NULL);
    ASSERT pg_temp.textes(d, 'exclusion') LIKE '%Catégorie du motif%' AND pg_temp.textes(d, 'exclusion') NOT LIKE '%confidentiel%', 'alerte sans le texte libre : ' || pg_temp.textes(d, 'exclusion');
    ASSERT (SELECT raison FROM reseau_exclusion WHERE officine_id = d) LIKE '%confidentiel%', 'texte libre gardé pour les écrans du central';
    INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id) SELECT en, d, id FROM compte_distant WHERE identifiant = 'titulaire.t601';
    -- Faute grave : contrôles avant le code, puis dépôt
    -- F6 : nom d'une officine non membre et nom d'un autre réseau : un seul statut, sans oracle
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, a, en, 'intitule', NULL, 'Essai 0601 Z', NULL, NULL, pg_temp.code(j))) <> 'nom_officine', 'ancien statut disparu';
    UPDATE reseau_vote SET statut = 'annule', clos_le = now() WHERE entraide_id = en AND statut = 'ouvert';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, a, en, 'intitule', NULL, 'Essai 0601 A', NULL, NULL, pg_temp.code(j))) IN ('ok', 'meme', 'nom_refuse', 'intitule'), 'intitulé libre : pas d''oracle';
    UPDATE reseau_vote SET statut = 'annule', clos_le = now() WHERE entraide_id = en AND statut = 'ouvert';
    INSERT INTO officine (id, libelle) VALUES ('eeeeeeee-0000-0000-0000-000000000601', 'Pharmacie Delta 601');
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, a, en, 'intitule', NULL, 'Pharmacie Delta 601', NULL, NULL, pg_temp.code(j))) = 'intitule_indisponible', 'nom d''officine : statut unique';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_creer(j, a, 'Essai 601', 'public', pg_temp.code(j))) = 'intitule_indisponible', 'nom de réseau pris : même statut';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_faute_grave(j, a, en, a, 'fraude_falsification', 'Faits graves avérés dans le réseau', pg_temp.code(j))) = 'vise', 'pas contre soi-même';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_faute_grave(j, a, en, d, 'autre_motif', 'Faits graves avérés dans le réseau', pg_temp.code(j))) = 'motif', 'motif de la liste fermée seulement';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_faute_grave(j, a, en, d, 'fraude_falsification', 'court', pg_temp.code(j))) = 'texte', 'faits : 10 caractères au moins';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_faute_grave(j, a, en, d, 'fraude_falsification', 'Faits <b>graves</b> avérés', pg_temp.code(j))) = 'texte', 'texte simple';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_faute_grave(j, a, en, d, 'fraude_falsification', 'Faits graves avérés dans le réseau', repeat('d', 64))) = 'faux', 'code faux';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_faute_grave), 'rien avant le bon code';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_faute_grave(j, a, en, c, 'divulgation_donnees', 'Liste des membres communiquée à un tiers', pg_temp.code(j))) = 'ok', 'demande contre C';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_faute_grave(j, b, en, c, 'usurpation_identite', 'Autre demande contre le même membre', pg_temp.code(j))) = 'deja_ouverte', 'une demande ouverte par membre visé';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_faute_grave(j, b, en, d, 'usurpation_identite', 'Usage du compte d''un confrère', pg_temp.code(j))) = 'ok', 'demande contre D';
    SELECT id INTO f1 FROM reseau_faute_grave WHERE vise_officine = c; SELECT id INTO f2 FROM reseau_faute_grave WHERE vise_officine = d;
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_vote WHERE entraide_id = en AND statut = 'ouvert'), 'aucun vote avant la décision de l''éditeur';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_reseau_fautes(j, a)) = 1 AND (SELECT statut FROM cloud_ecran_titulaire_reseau_fautes(j, a)) = 'ouverte', 'le membre suit sa demande';

    -- Éditeur : réservé à l'éditeur ; liste ; décisions
    BEGIN PERFORM cloud_ecran_editeur_reseau_fautes(j, 1, 20); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'dossiers de faute grave réservés à l''éditeur';
    ASSERT (SELECT count(*) FROM cloud_ecran_editeur_reseau_fautes(je, 1, 20) y WHERE y.statut = 'ouverte') = 2, 'deux demandes à décider';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_faute_decider(je, f1, 'peut-etre', 'Examen des pièces', pg_temp.code(je))) = 'decision', 'décision : prouvee ou non_prouvee';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_faute_decider(je, f1, 'prouvee', 'ok', pg_temp.code(je))) = 'texte', 'motif de la décision : 5 caractères au moins';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_faute_decider(je, f1, 'prouvee', 'Pièces vérifiées par l''éditeur', pg_temp.code(je))) = 'ok', 'prouvée';
    SELECT * INTO x FROM reseau_vote WHERE entraide_id = en AND statut = 'ouvert' AND vise_officine = c;
    ASSERT x.id IS NOT NULL AND x.raison_categorie = 'faute_grave' AND x.demande_officine = a AND x.echeance > now() + interval '70 hours', 'vote d''expulsion ouvert pour 72 heures après la décision';
    ASSERT (SELECT vote_id FROM reseau_faute_grave WHERE id = f1) = x.id AND (SELECT statut FROM reseau_faute_grave WHERE id = f1) = 'prouvee', 'dossier lié au vote';
    ASSERT pg_temp.textes(c, 'vote') LIKE '%vote d''expulsion%', 'le membre visé est informé du vote';
    ASSERT pg_temp.textes(a, 'dossier') LIKE '%prouvée%', 'le demandeur est informé';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_faute_decider(je, f1, 'non_prouvee', 'Changement d''avis', pg_temp.code(je))) = 'faute', 'une décision n''est prise qu''une fois';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_faute_decider(je, f2, 'non_prouvee', 'Aucune pièce probante', pg_temp.code(je))) = 'ok', 'non prouvée';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_vote WHERE entraide_id = en AND vise_officine = d), 'non prouvée : aucun vote';
    ASSERT (SELECT statut FROM reseau_faute_grave WHERE id = f2) = 'non_prouvee', 'demande refusée';
    ASSERT pg_temp.textes(b, 'dossier') LIKE '%non prouvée%' AND pg_temp.textes(b, 'dossier') LIKE '%refusée%', 'le membre est informé du refus : ' || pg_temp.textes(b, 'dossier');
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_fautes(j, b)) = 'non_prouvee', 'le membre voit la décision';
    ASSERT (SELECT count(*) FROM journal_acces_distant WHERE evenement = 'reseau_faute_grave') >= 4, 'chaque demande et chaque décision au journal des accès';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'reseau_faute_grave') >= 4, 'et au journal de sécurité des officines';
END $$;

\echo 'Tests 060 : tous réussis (transaction annulée)'
ROLLBACK;
