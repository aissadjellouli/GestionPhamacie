-- =====================================================================
-- 136 -- Restes de la relecture du 2026-12-13 (lot « petits correctifs », point 10) :
--   1. Règlement « à confirmer » d'une ancienne officine légère : après son passage au logiciel complet (officine_legere.passee_equipee_le,
--      cloud_legere_passee du 134), l'annulation par le poste d'un règlement qu'il avait annoncé (encore « annonce ») ne le retire plus :
--      statut « fige » (gardé au poste seulement). Sans cela l'historique repris de la légère changeait (le solde d'ouverture, lui, ne
--      comptait déjà pas ce règlement). cloud_poste_legere_reglement_annoncer (124) redéfinie, même signature, même type de retour.
--   2. Liste du stock du groupe (130) : une page au-delà de la fin répond « vide » avec le VRAI total (et non 0) ; le poste revient alors
--      à la dernière page. cloud_poste_reseau_groupe_stock redéfinie, même signature, même type de retour.
--   Gardes de rejeu ajoutées aux scripts 124 et 130 (marqueur : « Script 136 » dans la définition). Rejeu : 124, 130 puis 136.
--   Prérequis : 001 à 134. Idempotent. Retour : retour/136_restes_relecture_annulation_legere_page_stock_groupe_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_legere_passee(uuid)') IS NULL
       OR to_regprocedure('public.cloud_poste_reseau_groupe_stock(text,uuid,text,integer,integer)') IS NULL THEN
        RAISE EXCEPTION 'Passer les scripts centraux 001 à 134 avant 136. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Annulation par le poste gelée après le passage de la légère (124 redéfinie) ----
CREATE OR REPLACE FUNCTION cloud_poste_legere_reglement_annoncer(p_certificat text, p_legere uuid, p_ref bigint, p_sens text, p_mode text,
    p_montant numeric, p_reference text, p_annule_ref bigint)
RETURNS TABLE (statut text, id uuid)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g reglement_legere; v_sens text; v_ref text := nullif(btrim(p_reference), '');
BEGIN
    SELECT * INTO g FROM reglement_legere x WHERE x.confrere = v_off AND x.poste_ref = p_ref;
    IF g.id IS NOT NULL THEN
        RETURN QUERY SELECT CASE WHEN g.declare_par = 'legere' THEN 'confirme' ELSE 'ok' END, g.id; RETURN;
    END IF;
    v_sens := CASE p_sens WHEN 'recu' THEN 'verse' WHEN 'verse' THEN 'recu' END;
    IF p_ref IS NULL OR p_ref <= 0 THEN RETURN QUERY SELECT 'reference'::text, NULL::uuid; RETURN; END IF;
    IF p_legere IS NULL OR NOT cloud_relation_legere_acceptee(v_off, p_legere) THEN RETURN QUERY SELECT 'relation'::text, NULL::uuid; RETURN; END IF;
    IF v_sens IS NULL THEN RETURN QUERY SELECT 'sens'::text, NULL::uuid; RETURN; END IF;
    IF p_mode IS NULL OR p_mode NOT IN ('especes', 'cheque', 'virement', 'autre') THEN RETURN QUERY SELECT 'mode'::text, NULL::uuid; RETURN; END IF;
    IF p_montant IS NULL OR p_montant <= 0 OR p_montant > 100000000 OR p_montant * 100 <> trunc(p_montant * 100) THEN
        RETURN QUERY SELECT 'montant'::text, NULL::uuid; RETURN;
    END IF;
    IF v_ref IS NOT NULL AND (char_length(v_ref) > 100 OR v_ref ~ '[<>\r\n]') THEN v_ref := left(regexp_replace(v_ref, '[<>\r\n]', ' ', 'g'), 100); END IF;
    -- Annulation locale d'un règlement : encore sans réponse au central, il y est retiré ; contesté, annulé ou jamais annoncé, rien à
    -- défaire (statut annule, aucun mouvement) ; confirmé, l'annulation est annoncée comme un règlement inverse, à confirmer.
    IF p_annule_ref IS NOT NULL THEN
        SELECT * INTO g FROM reglement_legere x WHERE x.confrere = v_off AND x.poste_ref = p_annule_ref FOR UPDATE;
        IF g.id IS NULL OR g.etat IN ('conteste', 'annule') THEN RETURN QUERY SELECT 'annule'::text, g.id; RETURN; END IF;
        -- Script 136 : légère passée au logiciel complet : règlement « à confirmer » gelé (hors du solde d'ouverture repris, historique repris
        -- inchangé) ; l'annulation du poste n'y touche plus (statut fige, gardé au poste seulement)
        IF g.etat = 'annonce' AND cloud_legere_passee(g.legere) THEN RETURN QUERY SELECT 'fige'::text, g.id; RETURN; END IF;
        IF g.etat = 'annonce' AND g.declare_par = 'equipee' THEN
            UPDATE reglement_legere x SET etat = 'annule', traite_le = now(), modifie_le = now() WHERE x.id = g.id;
            PERFORM cloud_journaliser(p_legere, NULL, 'legere_mouvement_annule', format('règlement de %s DA annulé par le confrère avant confirmation', to_char(g.montant, 'FM999999990.00')));
            RETURN QUERY SELECT 'annule'::text, g.id; RETURN;
        END IF;
        g := NULL;
    END IF;
    IF NOT cloud_legere_service_ouvert(p_legere, 'echanges') THEN RETURN QUERY SELECT 'service'::text, NULL::uuid; RETURN; END IF;
    -- Double déclaration : la légère a déjà déclaré ce règlement (même sens, même montant, sans réponse) : le règlement local le confirme
    SELECT * INTO g FROM reglement_legere x
    WHERE x.legere = p_legere AND x.confrere = v_off AND x.declare_par = 'legere' AND x.etat = 'annonce' AND x.sens = v_sens AND x.montant = p_montant
    ORDER BY x.declare_le LIMIT 1 FOR UPDATE;
    IF g.id IS NOT NULL THEN
        UPDATE reglement_legere x SET etat = 'confirme', poste_ref = p_ref, traite_le = now(), modifie_le = now() WHERE x.id = g.id;
        PERFORM cloud_journaliser(p_legere, NULL, 'legere_mouvement_confirme', format('règlement de %s DA confirmé par le confrère', to_char(p_montant, 'FM999999990.00')));
        PERFORM cloud_journaliser(v_off, p_certificat, 'legere_mouvement_confirme', format('règlement de %s DA de l''officine légère confirmé', to_char(p_montant, 'FM999999990.00')));
        RETURN QUERY SELECT 'confirme'::text, g.id; RETURN;
    END IF;
    INSERT INTO reglement_legere (legere, confrere, sens, mode, montant, reference, declare_par, poste_ref)
    VALUES (p_legere, v_off, v_sens, p_mode, p_montant, v_ref, 'equipee', p_ref) RETURNING * INTO g;
    PERFORM cloud_journaliser(p_legere, NULL, 'legere_reglement_annonce', format('règlement de %s DA annoncé par un confrère, à confirmer', to_char(p_montant, 'FM999999990.00')));
    PERFORM cloud_journaliser(v_off, p_certificat, 'legere_reglement_annonce', format('règlement de %s DA annoncé à une officine légère', to_char(p_montant, 'FM999999990.00')));
    RETURN QUERY SELECT 'ok'::text, g.id;
END $$;

-- ---- 2. Page au-delà de la fin de la liste du stock du groupe : vrai total (130 redéfinie) ----
CREATE OR REPLACE FUNCTION cloud_poste_reseau_groupe_stock(p_certificat text, p_officine uuid, p_filtre text, p_page int, p_taille int)
RETURNS TABLE (statut text, total bigint, nom text, dosage text, forme text, quantite integer, peremption_proche date, maj_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        g reseau_cercle;
        v_taille int := least(greatest(coalesce(p_taille, 20), 5), 50);
        v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_filtre text := left(nullif(btrim(coalesce(p_filtre, '')), ''), 60);
        v_motif text;
BEGIN
    -- Script 130
    IF p_officine IS NOT NULL AND EXISTS (SELECT 1 FROM cloud_reseau_groupe_officines(v_off) y(id) WHERE y.id = p_officine) THEN
        SELECT c.* INTO g FROM reseau_cercle c JOIN officine f ON f.id = c.officine_id AND f.resiliee_le IS NULL
        WHERE c.officine_id = p_officine AND c.cercle = 'groupe' AND c.actif AND c.voir_tout_stock;
    END IF;
    IF g.officine_id IS NULL THEN
        statut := 'non_autorise'; RETURN NEXT; RETURN;
    END IF;
    v_motif := CASE WHEN v_filtre IS NOT NULL
                    THEN '%' || replace(replace(replace(lower(v_filtre), '\', '\\'), '%', '\%'), '_', '\_') || '%' END;
    INSERT INTO reseau_groupe_stock_vue (officine_cherche, officine_consultee, page, filtre) VALUES (v_off, p_officine, v_page, v_filtre IS NOT NULL);
    RETURN QUERY
    SELECT 'ok'::text, count(*) OVER (), l.nom, l.dosage, l.forme,
           CASE WHEN g.niveau = 'quantite' THEN l.util END, CASE WHEN g.niveau = 'quantite' THEN l.peremption_proche END, l.maj_le
    FROM (
        SELECT coalesce(n.nom, 'Produit ' || substr(d.cle, 3)) AS nom, n.dosage, n.forme, d.cle, d.peremption_proche, d.maj_le,
               greatest(d.quantite - coalesce(g.reserve_boites, d.stock_minimum, 2), 0) AS util
        FROM reseau_disponibilite d
        LEFT JOIN reseau_produit_nom n ON n.officine_id = d.officine_id AND n.cle = d.cle
        WHERE d.officine_id = p_officine
          -- Exclusions du groupe selon la catégorie du produit (comme la recherche, 058 F2 : toutes les officines qui le détiennent)
          AND NOT (g.exclure_psychotropes AND (d.psychotrope OR EXISTS (SELECT 1 FROM reseau_disponibilite z WHERE z.cle = d.cle AND z.psychotrope)))
          AND NOT (g.exclure_sensibles AND (d.sensible OR EXISTS (SELECT 1 FROM reseau_disponibilite z WHERE z.cle = d.cle AND z.sensible)))
          AND (v_motif IS NULL OR lower(coalesce(n.nom, '')) LIKE v_motif)
    ) l
    WHERE l.util > 0
    ORDER BY lower(l.nom), l.cle
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    IF NOT FOUND THEN
        -- Script 136 : page au-delà de la fin : vrai total (mêmes conditions que la liste), le poste revient à la dernière page ; 0 seulement
        -- s'il n'y a vraiment aucun produit pour ce filtre
        RETURN QUERY SELECT 'vide'::text, count(*), NULL::text, NULL::text, NULL::text, NULL::int, NULL::date, NULL::timestamptz
        FROM reseau_disponibilite d
        LEFT JOIN reseau_produit_nom n ON n.officine_id = d.officine_id AND n.cle = d.cle
        WHERE d.officine_id = p_officine
          AND NOT (g.exclure_psychotropes AND (d.psychotrope OR EXISTS (SELECT 1 FROM reseau_disponibilite z WHERE z.cle = d.cle AND z.psychotrope)))
          AND NOT (g.exclure_sensibles AND (d.sensible OR EXISTS (SELECT 1 FROM reseau_disponibilite z WHERE z.cle = d.cle AND z.sensible)))
          AND (v_motif IS NULL OR lower(coalesce(n.nom, '')) LIKE v_motif)
          AND greatest(d.quantite - coalesce(g.reserve_boites, d.stock_minimum, 2), 0) > 0;
    END IF;
END $$;

-- Droits inchangés (CREATE OR REPLACE les garde) ; reposés pour une base où ils manqueraient
DO $droits$
BEGIN
    REVOKE ALL ON FUNCTION cloud_poste_legere_reglement_annoncer(text, uuid, bigint, text, text, numeric, text, bigint) FROM PUBLIC;
    REVOKE ALL ON FUNCTION cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer) FROM PUBLIC;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN
        REVOKE ALL ON FUNCTION cloud_poste_legere_reglement_annoncer(text, uuid, bigint, text, text, numeric, text, bigint) FROM pharma_cloud_ecrans;
        REVOKE ALL ON FUNCTION cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer) FROM pharma_cloud_ecrans;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN
        GRANT EXECUTE ON FUNCTION cloud_poste_legere_reglement_annoncer(text, uuid, bigint, text, text, numeric, text, bigint) TO pharma_cloud_api;
        GRANT EXECUTE ON FUNCTION cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer) TO pharma_cloud_api;
    END IF;
END $droits$;

COMMENT ON FUNCTION cloud_poste_legere_reglement_annoncer(text, uuid, bigint, text, text, numeric, text, bigint) IS 'Lot 6 H2-4 (script 124), script 136 : règlement du poste avec une officine légère reliée (idempotent) ; double déclaration confirmée ; annulation avant réponse, gelée (fige) après le passage de la légère au logiciel complet.';
COMMENT ON FUNCTION cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer) IS 'Réseau d''officines (script 130), script 136 : liste paginée et filtrée du stock utilisable d''une officine du groupe du titulaire qui l''a ouverte (réserve déduite, exclusions du groupe ; quantité seulement en réponse « quantité exacte ») ; chaque page vue est notée ; page au-delà de la fin : « vide » avec le vrai total.';
