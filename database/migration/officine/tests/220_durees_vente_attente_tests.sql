-- =====================================================================
-- Tests du script 220 (durées de service à la caisse) et de son retour arrière, en transaction ANNULÉE, depuis la racine du dépôt, sur une
-- base où les scripts 001 à 219 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/220_durees_vente_attente_tests.sql
-- Retour puis aller : table et colonnes créées, classement « jamais » ; valeurs de départ des ventes en attente (en attente : depuis cree_le ;
-- reprise en cours : attente close) ; rejeu sans effet sur ces valeurs ; contraintes ; retour deux fois ; aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

-- État de départ forcé : comme avant le 220
\ir ../retour/220_durees_vente_attente_retour.sql

-- Deux ventes en attente d'avant le 220 : l'une en attente depuis 10 minutes, l'autre reprise après 4 minutes d'attente
INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu, cree_le)
SELECT 'TEST-220', u.id, 'Test 220 en attente', 1, 100, '{}'::jsonb, now() - interval '10 minutes' FROM utilisateur u ORDER BY u.id LIMIT 1;
INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu, cree_le, reprise_poste, reprise_jusqua, reprise_depuis)
SELECT 'TEST-220', u.id, 'Test 220 reprise', 1, 100, '{}'::jsonb, now() - interval '10 minutes', 'TEST-220', now() + interval '10 minutes', now() - interval '6 minutes'
FROM utilisateur u ORDER BY u.id LIMIT 1;

\ir ../220_durees_vente_attente.sql

DO $$
DECLARE a record; r record;
BEGIN
    ASSERT to_regclass('public.vente_duree') IS NOT NULL, 'table vente_duree créée';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'vente_duree') = 'jamais', 'vente_duree jamais synchronisée';
    SELECT * INTO a FROM panier_attente WHERE libelle = 'Test 220 en attente';
    ASSERT a.attente_secondes = 0 AND a.attente_depuis = a.cree_le AND a.mises_en_attente = 1, 'vente en attente : attente comptée depuis sa mise en attente';
    SELECT * INTO r FROM panier_attente WHERE libelle = 'Test 220 reprise';
    ASSERT r.attente_secondes = 240 AND r.attente_depuis IS NULL AND r.mises_en_attente = 1, 'vente reprise : 4 minutes d''attente closes à la reprise';
END $$;

-- Rejeu : les valeurs posées au premier passage (et celles écrites depuis par l'application) ne sont pas recalculées
UPDATE panier_attente SET attente_secondes = 77, mises_en_attente = 3 WHERE libelle = 'Test 220 en attente';
\ir ../220_durees_vente_attente.sql
DO $$
BEGIN
    ASSERT (SELECT attente_secondes = 77 AND mises_en_attente = 3 FROM panier_attente WHERE libelle = 'Test 220 en attente'), 'rejeu sans effet sur le cumul';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table = 'vente_duree') = 1, 'classement unique après rejeu';
END $$;

-- Nouvelle vente en attente : valeurs par défaut
INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu)
SELECT 'TEST-220', u.id, 'Test 220 nouvelle', 1, 100, '{}'::jsonb FROM utilisateur u ORDER BY u.id LIMIT 1;
DO $$
BEGIN
    ASSERT (SELECT attente_secondes = 0 AND attente_depuis IS NOT NULL AND mises_en_attente = 1 FROM panier_attente WHERE libelle = 'Test 220 nouvelle'),
        'nouvelle vente en attente : attente ouverte, première mise en attente';
END $$;

-- Contraintes de vente_duree (sur une vente existante, s'il y en a une)
DO $$
DECLARE v bigint;
BEGIN
    SELECT id INTO v FROM vente ORDER BY id DESC LIMIT 1;
    IF v IS NULL THEN RAISE NOTICE 'Tests 220 : aucune vente dans cette base, contraintes de vente_duree non exercées'; RETURN; END IF;
    INSERT INTO vente_duree (vente_id, debut_le, attente_secondes, mises_en_attente, attente_motif_code, attente_motif_texte)
    VALUES (v, now() - interval '5 minutes', 120, 2, 'autre', 'Carte oubliée');
    BEGIN
        INSERT INTO vente_duree (vente_id) VALUES (v);
        ASSERT false, 'une seule ligne par vente';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    DELETE FROM vente_duree WHERE vente_id = v;
    BEGIN
        INSERT INTO vente_duree (vente_id, attente_secondes) VALUES (v, 30);
        ASSERT false, 'attente sans mise en attente refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO vente_duree (vente_id, attente_secondes, mises_en_attente) VALUES (v, -1, 1);
        ASSERT false, 'attente négative refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Retour deux fois, puis aller de nouveau
\ir ../retour/220_durees_vente_attente_retour.sql
\ir ../retour/220_durees_vente_attente_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.vente_duree') IS NULL, 'retour : table supprimée';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'vente_duree'), 'retour : classement supprimé';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'panier_attente'
                       AND column_name IN ('attente_secondes', 'attente_depuis', 'mises_en_attente')), 'retour : colonnes supprimées';
    ASSERT (SELECT count(*) FROM panier_attente WHERE poste = 'TEST-220') = 3, 'retour : les ventes en attente sont gardées';
END $$;
\ir ../220_durees_vente_attente.sql
DO $$
BEGIN
    ASSERT to_regclass('public.vente_duree') IS NOT NULL, 'aller de nouveau : table recréée';
END $$;

\echo Tests 220 : OK (transaction annulée)
ROLLBACK;
