-- =====================================================================
-- Tests du script 222 (registre des échanges entre officines) et de son retour arrière, en transaction ANNULÉE, depuis la racine du
-- dépôt, sur une base où les scripts 001 à 221 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/222_echanges_entre_officines_tests.sql
-- Retour puis aller (deux fois) ; tables, droit, grossiste technique, classement « jamais » ; numéros ECH-AAAA-NNNNN sans trou ;
-- ajout seul (modification et suppression refusées, notification à la commission une fois) ; échange d'un psychotrope inscrit au
-- registre (entrée et sortie) ; solde par confrère ; doublon de fiche refusé ; retour refusé quand un échange existe.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../retour/222_echanges_entre_officines_retour.sql
\ir ../retour/222_echanges_entre_officines_retour.sql
\ir ../222_echanges_entre_officines.sql
\ir ../222_echanges_entre_officines.sql

DO $$
BEGIN
    ASSERT (SELECT count(*) FROM pg_tables WHERE schemaname = 'public'
            AND tablename IN ('confrere', 'parametre_echange', 'echange_officine', 'echange_ligne', 'echange_reglement')) = 5, 'cinq tables';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table IN ('confrere', 'parametre_echange', 'echange_officine', 'echange_ligne', 'echange_reglement')
            AND sens = 'jamais') = 5, 'tables jamais envoyées au central';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_tables_non_classees()), 'aucune table oubliée';
    ASSERT (SELECT NOT psychotropes_autorises AND valorisation_defaut = 'achat' FROM parametre_echange), 'psychotropes NON par défaut, prix d''achat proposé';
    ASSERT (SELECT NOT f.actif FROM parametre_echange p JOIN fournisseur f ON f.id = p.fournisseur_id), 'grossiste technique inactif';
    ASSERT (SELECT count(*) FROM fournisseur WHERE raison_sociale = 'Échanges entre officines') = 1, 'un seul grossiste technique après rejeu';
    ASSERT (SELECT array_agg(r.code ORDER BY r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'stock.echanger') = ARRAY['assistant', 'titulaire'], 'droit au titulaire et à l''assistant';
END $$;

-- Données d'essai : un employé, un confrère, un lot d'un produit sous registre (rendu psychotrope dans la transaction)
CREATE TEMP TABLE _t AS
SELECT (SELECT u.id FROM utilisateur u JOIN role r ON r.id = u.role_id WHERE r.code = 'titulaire' ORDER BY u.id LIMIT 1) AS u,
       (SELECT l.id FROM lot l WHERE l.quantite_disponible >= 3 ORDER BY l.id LIMIT 1) AS lot;
UPDATE produit SET classe = 'psychotrope' WHERE id = (SELECT produit_id FROM lot WHERE id = (SELECT lot FROM _t));

INSERT INTO confrere (nom, wilaya_code, cree_par) SELECT 'Pharmacie Essai 222', (SELECT code FROM wilaya ORDER BY code LIMIT 1), u FROM _t;
DO $$
BEGIN
    BEGIN
        INSERT INTO confrere (nom, wilaya_code, cree_par) SELECT ' pharmacie essai 222 ', (SELECT code FROM wilaya ORDER BY code LIMIT 1), u FROM _t;
        ASSERT false, 'doublon (même nom, même wilaya) refusé';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO confrere (nom, cree_par) SELECT 'X', u FROM _t;
        ASSERT false, 'nom trop court refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Échange donné : 2 boîtes du lot, sortie du stock, inscrite au registre (sortie « echange_donne »)
DO $$
DECLARE t record; e bigint; m bigint; c bigint;
BEGIN
    SELECT * INTO t FROM _t;
    SELECT id INTO c FROM confrere WHERE nom = 'Pharmacie Essai 222';
    INSERT INTO echange_officine (confrere_id, sens, valorisation, utilisateur_id, sous_registre, cree_le)
    VALUES (c, 'donne', 'achat', t.u, true, '2026-12-09 10:00+01') RETURNING id INTO e;
    UPDATE lot SET quantite_disponible = quantite_disponible - 2 WHERE id = t.lot;
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'echange_donne', -2, 'ECH essai', t.u) RETURNING id INTO m;
    INSERT INTO echange_ligne (echange_id, lot_id, quantite, prix_unitaire, mouvement_id) VALUES (e, t.lot, 2, 150, m);
    ASSERT (SELECT numero FROM echange_officine WHERE id = e) = 'ECH-2026-00001', 'premier numéro de l''année';
    ASSERT (SELECT type_mouvement FROM registre_psychotrope WHERE mouvement_id = m) = 'echange_donne', 'sortie inscrite au registre';
    ASSERT (SELECT sortie FROM v_registre_psychotrope v JOIN registre_psychotrope r ON r.numero_ordre = v.numero WHERE r.mouvement_id = m) = 2,
        'le registre la lit en sortie';

    -- Échange reçu : 1 boîte, entrée au registre
    INSERT INTO echange_officine (confrere_id, sens, valorisation, utilisateur_id, sous_registre, reception_id, cree_le)
    SELECT c, 'recu', 'libre', t.u, true, (SELECT id FROM reception ORDER BY id LIMIT 1), '2026-12-09 11:00+01' RETURNING id INTO e;
    UPDATE lot SET quantite_disponible = quantite_disponible + 1 WHERE id = t.lot;
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'echange_recu', 1, 'ECH essai', t.u) RETURNING id INTO m;
    INSERT INTO echange_ligne (echange_id, lot_id, quantite, prix_unitaire, mouvement_id) VALUES (e, t.lot, 1, 100, m);
    ASSERT (SELECT numero FROM echange_officine WHERE id = e) = 'ECH-2026-00002', 'numéro suivant sans trou';
    ASSERT (SELECT entree FROM v_registre_psychotrope v JOIN registre_psychotrope r ON r.numero_ordre = v.numero WHERE r.mouvement_id = m) = 1,
        'le registre la lit en entrée';

    -- Solde : donné 300, reçu 100, règlement reçu 50 → le confrère nous doit 150
    INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id, cree_le) VALUES (c, 'recu', 'especes', 50, t.u, '2026-12-09 12:00+01');
    ASSERT echange_solde(c, '2026-12-10') = 150, 'solde = donné − reçu − argent reçu';
    ASSERT echange_solde(c, '2026-12-09 10:30+01') = 300, 'solde à une date';
END $$;

-- Ajout seul
DO $$
DECLARE e bigint := (SELECT id FROM echange_officine WHERE numero = 'ECH-2026-00001'); u bigint := (SELECT u FROM _t);
BEGIN
    BEGIN
        UPDATE echange_officine SET commentaire = 'modifié' WHERE id = e;
        ASSERT false, 'modification refusée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        DELETE FROM echange_reglement;
        ASSERT false, 'suppression d''un règlement refusée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        UPDATE echange_ligne SET quantite = 9 WHERE echange_id = e;
        ASSERT false, 'ligne non modifiable';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    -- Notification à la commission de wilaya : une fois
    UPDATE echange_officine SET notifie_commission_le = '2026-12-09', notifie_par = u WHERE id = e;
    BEGIN
        UPDATE echange_officine SET notifie_commission_le = '2026-12-10' WHERE id = e;
        ASSERT false, 'notification déjà notée : refusée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        UPDATE echange_officine SET notifie_commission_le = '2026-12-09' WHERE numero = 'ECH-2026-00002';
        ASSERT false, 'date sans auteur refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Retour refusé tant qu'un échange existe (erreur attendue, annulée au point de reprise)
SAVEPOINT avant_retour;
\set ON_ERROR_STOP 0
\ir ../retour/222_echanges_entre_officines_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour;
DO $$
BEGIN
    ASSERT (SELECT prosrc LIKE '%echange_recu%' FROM pg_proc WHERE proname = 'inscrire_mouvement_registre'), 'fonction du 222 gardée';
    ASSERT (SELECT definition LIKE '%echange_recu%' FROM pg_views WHERE viewname = 'v_registre_psychotrope'), 'vue du 222 gardée';
END $$;
DO $$
BEGIN
    ASSERT to_regclass('public.echange_officine') IS NOT NULL AND (SELECT count(*) FROM echange_officine) = 2, 'retour refusé : rien supprimé';
END $$;

\echo 'Tests 222 : OK'
ROLLBACK;
