-- =====================================================================
-- Retour arrière du script 223 (honorer l'ordonnance avec un confrère)
--   Supprime les tables demande_confrere et demande_confrere_ligne, leurs fonctions et déclencheurs (dont celui de panier_attente) et
--   leur classement de synchronisation ; retire les colonnes parametre_echange.entree_demande et confrere.fournisseur_id et le motif
--   de mise en attente « Demandé à un confrère » s'il n'est pas utilisé par une vente en attente (sinon il est seulement désactivé).
--   Règlements d'échange en espèces (tiroir ou coffre) : colonnes de echange_reglement retirées et listes de mouvement_tiroir.detail
--   et mouvement_tresorerie.nature remises comme avant, SEULEMENT si aucun règlement ne les utilise ; sinon tout est gardé (avis).
--   Liste réglable « demande_malgre_stock » (raisons de demander un produit en stock) retirée, avec sa valeur admise.
--   Aucun stock ne dépend d'une demande : les échanges reçus et les réceptions d'achat restent (avec leurs mouvements).
--   PERDU : l'historique des demandes à un confrère, le réglage « arrivée d'un produit demandé » et le lien entre un confrère et sa
--   fiche fournisseur (la fiche fournisseur reste, avec ses réceptions et sa dette).
--   A faire avec une API d'avant le 223. Sans effet si le 223 n'est pas passé. Rejouable sans erreur. A lancer seul, hors de la suite
--   numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE
    c record;
    restantes text;
BEGIN
    DELETE FROM sync_table WHERE nom_table IN ('demande_confrere', 'demande_confrere_ligne');
    DROP TRIGGER IF EXISTS trg_panier_attente_demande_confrere ON panier_attente;
    DROP TABLE IF EXISTS demande_confrere_ligne;
    DROP TABLE IF EXISTS demande_confrere;
    DROP FUNCTION IF EXISTS clore_demande_confrere_panier();
    DROP FUNCTION IF EXISTS proteger_demande_confrere();
    DROP FUNCTION IF EXISTS numeroter_demande_confrere();
    IF to_regclass('public.parametre_echange') IS NOT NULL THEN
        ALTER TABLE parametre_echange DROP CONSTRAINT IF EXISTS ck_parametre_echange_entree_demande;
        ALTER TABLE parametre_echange DROP COLUMN IF EXISTS entree_demande;
    END IF;
    IF to_regclass('public.confrere') IS NOT NULL THEN
        DROP INDEX IF EXISTS ux_confrere_fournisseur;
        ALTER TABLE confrere DROP COLUMN IF EXISTS fournisseur_id;
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'echange_reglement' AND column_name = 'source') THEN
        IF EXISTS (SELECT 1 FROM echange_reglement WHERE source IS NOT NULL OR annule_id IS NOT NULL)
           OR EXISTS (SELECT 1 FROM mouvement_tiroir WHERE detail = 'confrere')
           OR EXISTS (SELECT 1 FROM mouvement_tresorerie WHERE nature = 'reglement_confrere') THEN
            RAISE NOTICE 'Règlements d''échange en espèces enregistrés : colonnes et valeurs gardées (le tiroir et le coffre en dépendent).';
        ELSE
            DROP INDEX IF EXISTS ux_echange_reglement_annule;
            DROP INDEX IF EXISTS ux_echange_reglement_tiroir;
            DROP INDEX IF EXISTS ux_echange_reglement_tresorerie;
            ALTER TABLE echange_reglement DROP CONSTRAINT IF EXISTS ck_echange_reglement_source, DROP CONSTRAINT IF EXISTS ck_echange_reglement_tiroir,
                DROP CONSTRAINT IF EXISTS ck_echange_reglement_coffre, DROP CONSTRAINT IF EXISTS ck_echange_reglement_part,
                DROP CONSTRAINT IF EXISTS ck_echange_reglement_annulation;
            ALTER TABLE echange_reglement DROP COLUMN IF EXISTS source, DROP COLUMN IF EXISTS session_caisse_id, DROP COLUMN IF EXISTS part_tiroir,
                DROP COLUMN IF EXISTS mouvement_tiroir_id, DROP COLUMN IF EXISTS mouvement_tresorerie_id, DROP COLUMN IF EXISTS annule_id,
                DROP COLUMN IF EXISTS motif_annulation;
            -- Listes : seule la valeur du 223 est retirée, celles des autres scripts restent
            FOR c IN SELECT * FROM (VALUES ('mouvement_tiroir', 'mouvement_tiroir_detail_check', 'detail', 'confrere'),
                                           ('mouvement_tresorerie', 'mouvement_tresorerie_nature_check', 'nature', 'reglement_confrere')) AS t(tab, nom, col, valeur)
            LOOP
                SELECT string_agg(quote_literal(v.m[1]), ', ') INTO restantes
                FROM pg_constraint k CROSS JOIN LATERAL regexp_matches(pg_get_constraintdef(k.oid), '''([a-z_]+)''', 'g') AS v(m)
                WHERE k.conname = c.nom AND k.conrelid = c.tab::regclass AND v.m[1] <> c.valeur;
                IF restantes IS NOT NULL THEN
                    EXECUTE format('ALTER TABLE %I DROP CONSTRAINT %I, ADD CONSTRAINT %I CHECK (%I IN (%s))', c.tab, c.nom, c.nom, c.col, restantes);
                END IF;
            END LOOP;
        END IF;
    END IF;
    IF EXISTS (SELECT 1 FROM panier_attente WHERE motif_code = 'demande_confrere') THEN
        UPDATE motif_reglable SET actif = false, modifie_le = now() WHERE liste = 'attente' AND code = 'demande_confrere';
    ELSE
        DELETE FROM motif_reglable WHERE liste = 'attente' AND code = 'demande_confrere';
    END IF;
    -- Raisons de demander malgré le stock (décision du 2026-12-09) : la liste et sa valeur admise sont retirées (les raisons données
    -- restent au journal d'audit)
    DELETE FROM motif_reglable WHERE liste = 'demande_malgre_stock';
    SELECT string_agg(DISTINCT v.m[1], ',') INTO restantes
    FROM pg_constraint k CROSS JOIN LATERAL regexp_matches(pg_get_constraintdef(k.oid), '[''{,]([a-z0-9_]+)(?=[''},])', 'g') AS v(m)
    WHERE k.conname = 'ck_motif_reglable_liste' AND k.conrelid = 'motif_reglable'::regclass AND v.m[1] <> 'demande_malgre_stock'
      AND v.m[1] <> 'text' AND v.m[1] <> 'liste';
    IF restantes IS NOT NULL AND EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_motif_reglable_liste'
                                         AND pg_get_constraintdef(oid) ~ '[''{,]demande_malgre_stock[''},]') THEN
        EXECUTE format('ALTER TABLE motif_reglable DROP CONSTRAINT ck_motif_reglable_liste, ADD CONSTRAINT ck_motif_reglable_liste CHECK (liste = ANY (%L::text[]))',
                       '{' || restantes || '}');
    END IF;
END $retour$;
