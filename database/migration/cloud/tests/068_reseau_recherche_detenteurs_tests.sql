-- =====================================================================
-- Tests du script 068 (recherche tenue en charge : seules les officines qui détiennent le produit sont évaluées), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/068_reseau_recherche_detenteurs_tests.sql
-- Définitions du 068 en place, droits inchangés ; résultat identique (officine qui détient le produit rendue, officines sans le produit ni
-- rendues ni inscrites au journal) ; produit psychotrope exclu partout : statut produit_exclu gardé même sans détenteur ; cascade : même
-- ordre ; rejouer 066 puis 067 garde les définitions du 068 (gardes de rejeu).
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT (SELECT prosrc LIKE '%Script 068%' AND prosrc LIKE '%reseau_disponibilite dd%' FROM pg_proc WHERE proname = 'cloud_poste_reseau_zone'), 'zone : définition du 068';
    ASSERT (SELECT prosrc LIKE '%Script 068%' AND prosrc LIKE '%reseau_disponibilite dd%' FROM pg_proc WHERE proname = 'cloud_poste_reseau_cascade'), 'cascade : définition du 068';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_zone(text, text, text, text, integer)', 'EXECUTE'), 'zone : API des postes';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid)', 'EXECUTE'), 'cascade : API des postes';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_reseau_zone(text, text, text, text, integer)', 'EXECUTE'), 'zone : fermée à PUBLIC';
END $$;

-- A cherche ; B détient T68 et le psychotrope T68P ; C à J (8 officines) ne détiennent rien. Tous au réseau national.
INSERT INTO officine (id, libelle) SELECT ('a0000000-0000-0000-0000-0000000068' || lpad(x::text, 2, '0'))::uuid, 'Essai 068 ' || x FROM generate_series(1, 10) x;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '8', 'a0000000-0000-0000-0000-000000006801', 'principal', '6801', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t68', 'Titulaire 068', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't68@exemple.invalid', 'tests 068');
END $$;
INSERT INTO reseau_officine (officine_id, nom, telephone, adresse, wilaya_code, commune, commune_id)
SELECT o.id, 'Pharmacie ' || substr(o.libelle, 11), '0210000' || substr(o.libelle, 11), NULL, '16', 'Kouba',
       (SELECT id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba')
FROM officine o WHERE o.libelle LIKE 'Essai 068 %';
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c WHERE o.libelle LIKE 'Essai 068 %' AND c.identifiant = 'titulaire.t68';
INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
SELECT o.id, 'national', 'dz', (SELECT max(version) FROM reseau_charte), c.id FROM officine o, compte_distant c WHERE o.libelle LIKE 'Essai 068 %' AND c.identifiant = 'titulaire.t68';
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, 'zone', true, 'oui_non', true, true, NULL, NULL, NULL FROM officine o WHERE o.libelle LIKE 'Essai 068 %';
INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible) VALUES
    ('a0000000-0000-0000-0000-000000006802', 'N:T68', 8, 2, false, false), ('a0000000-0000-0000-0000-000000006802', 'N:T68P', 8, 2, true, false);
UPDATE reseau_rs4_reglage SET active = true, limite_minute = 100, limite_jour = 1000 WHERE id = 1;

DO $$
DECLARE c text := repeat('a', 63) || '8'; noms text; v_rech uuid; n int; s text;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000006801', true);
    -- Recherche réseau par réseau : B seule, journal de B seule (les officines sans le produit ne sont ni lues ni inscrites)
    SELECT string_agg(z.nom, ',') INTO noms FROM cloud_poste_reseau_zone(c, 'defaut:national', 'T68', NULL, 2) z WHERE z.statut = 'ok';
    ASSERT noms = 'Pharmacie 2', format('zone : B seule (%s)', noms);
    SELECT count(*) INTO n FROM reseau_consultation WHERE officine_cherche = 'a0000000-0000-0000-0000-000000006801' AND reseau = 'defaut:national' AND officine_consultee <> officine_cherche;
    ASSERT n = 1, format('zone : une seule officine au journal (%s)', n);
    -- Psychotrope : toutes les officines l'excluent (catégorie) → produit_exclu, même pour celles qui ne l'ont pas
    SELECT z.statut INTO s FROM cloud_poste_reseau_zone(c, 'defaut:national', 'T68P', NULL, 2) z LIMIT 1;
    ASSERT s = 'produit_exclu', format('psychotrope : produit_exclu gardé (%s)', s);
    -- Produit que personne ne détient : liste vide, rien au journal pour les autres officines
    SELECT count(*) INTO n FROM cloud_poste_reseau_zone(c, 'defaut:national', 'T68X', NULL, 2) z WHERE z.statut = 'ok';
    ASSERT n = 0, 'produit absent partout : aucune officine';
    -- Cascade : B au niveau national, une fois ; journal : B seule
    SELECT string_agg(x.nom || ':' || x.niveau, ','), max(x.recherche_id::text)::uuid INTO noms, v_rech
    FROM cloud_poste_reseau_cascade(c, 'T68', NULL, 2, NULL, NULL, NULL) x WHERE x.statut = 'ok';
    ASSERT noms = 'Pharmacie 2:national', format('cascade : B au national (%s)', noms);
    SELECT count(*) INTO n FROM reseau_consultation WHERE recherche_id = v_rech AND officine_consultee <> officine_cherche;
    ASSERT n = 1, format('cascade : une seule officine au journal (%s)', n);
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- Rejouer 066 puis 067 garde les définitions du 068
\ir ../066_reseau_exceptions_poste.sql
\ir ../067_reseau_recherche_cascade.sql
DO $$ BEGIN
    ASSERT (SELECT prosrc LIKE '%Script 068%' FROM pg_proc WHERE proname = 'cloud_poste_reseau_zone'), 'rejeu 066 : définition du 068 gardée';
    ASSERT (SELECT prosrc LIKE '%Script 068%' FROM pg_proc WHERE proname = 'cloud_poste_reseau_cascade'), 'rejeu 067 : définition du 068 gardée';
END $$;

\echo 'Tests 068 : tous réussis (transaction annulée)'
ROLLBACK;
