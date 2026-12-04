-- =====================================================================
-- 197 -- Reprise de l'ancien logiciel : contrôles avant chargement et chargement unique (revue de code du 2026-11-30, n° 71 et 73)
--   1. import.controler (n° 71) : nouvelles anomalies BLOQUANTES, expliquées ligne par ligne, au lieu d'un échec global du chargement :
--      * produit à créer dont le code-barres ou le n° d'enregistrement est déjà pris par un produit du catalogue ou par une autre ligne
--        à créer (clés uniques produit_code_barre_key et produit_num_enregistrement_key) ;
--      * prix de vente illisible ou négatif d'un produit à créer (il était créé à 0 DA sans anomalie) ;
--      * prix d'achat illisible ou négatif d'un produit de l'export (repris à 0 DA pour ses lots sans prix d'achat).
--      Un prix vide reste permis (comportement inchangé).
--   2. import.charger (n° 73) : la session est lue SOUS VERROU (FOR UPDATE) : deux chargements simultanés de la même session ne passent
--      plus le contrôle tous les deux ; le second attend la fin du premier, puis est refusé (« déjà chargée ou annulée »). Le passage à
--      « charge » n'a lieu que si la session est toujours « en_cours ». Le reste du chargement est inchangé (script 154).
--   Aucune donnée existante modifiée.
--   Retour arrière : database/migration/officine/retour/197_reprise_controles_chargement_unique_retour.sql.
-- Idempotent et rejouable sur une base plus récente. A exécuter après 196_retour_arriere_avance_numeros_documents.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';
CREATE OR REPLACE FUNCTION import.controler(p_session bigint) RETURNS integer
    LANGUAGE plpgsql
    AS $$
DECLARE
    nb_bloquants integer;
BEGIN
    DELETE FROM import.anomalie WHERE session_id = p_session;

    -- Nombres ambigus (« 12.500 ») : jamais devinés, à corriger dans l'export puis à recharger
    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, a.entite, a.ref_source, 'bloquant',
           format('%s : valeur ambiguë « %s » (douze mille cinq cents, ou douze et demi ?). Écrivez-la sans point de milliers (12500) ou avec une virgule décimale (12,5) dans le fichier, puis rechargez-le', a.champ, a.valeur)
    FROM (SELECT 'stock' AS entite, st.ref_produit AS ref_source, 'Quantité en stock' AS champ, st.quantite AS valeur
          FROM import.stock_src st WHERE st.session_id = p_session
          UNION ALL SELECT 'produit', s.ref_source, 'Prix de vente', s.prix_vente FROM import.produit_src s WHERE s.session_id = p_session
          UNION ALL SELECT 'produit', s.ref_source, 'Prix d''achat', s.prix_achat FROM import.produit_src s WHERE s.session_id = p_session
          UNION ALL SELECT 'stock', st.ref_produit, 'Prix d''achat du lot', st.prix_achat FROM import.stock_src st WHERE st.session_id = p_session
          UNION ALL SELECT 'client', c.ref_source, 'Solde crédit de ' || c.nom, c.solde_credit FROM import.client_src c WHERE c.session_id = p_session
          UNION ALL SELECT 'fournisseur', f.ref_source, 'Solde de ' || f.raison_sociale, f.solde FROM import.fournisseur_src f WHERE f.session_id = p_session) a
    WHERE import.nombre_ambigu(a.valeur);

    -- Produits à créer : même nom, dosage et forme qu'un produit du catalogue ou qu'un autre produit à créer
    -- (la base refuse ce doublon : sans ce contrôle, le chargement échouerait sans explication)
    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'produit', n.ref_source, 'bloquant',
           format('« %s %s %s » à créer : un produit de même nom, dosage et forme existe déjà (catalogue ou autre ligne de l''export). Rapprochez-le de ce produit, ou distinguez son nom', n.nom, COALESCE(n.dosage, ''), COALESCE(n.forme, ''))
    FROM (SELECT s.ref_source, s.nom, s.dosage, s.forme,
                 count(*) OVER (PARTITION BY lower(s.nom), lower(COALESCE(s.dosage, '')), lower(COALESCE(s.forme, ''))) AS memes
          FROM import.correspondance_produit c
          JOIN import.produit_src s ON s.session_id = c.session_id AND s.ref_source = c.ref_source
          WHERE c.session_id = p_session AND c.methode = 'nouveau' AND c.produit_id IS NULL) n
    WHERE n.memes > 1
       OR EXISTS (SELECT 1 FROM produit p WHERE lower(p.nom_commercial) = lower(n.nom)
                  AND lower(COALESCE(p.dosage, '')) = lower(COALESCE(n.dosage, '')) AND lower(COALESCE(p.forme, '')) = lower(COALESCE(n.forme, '')));

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'produit', s.ref_source, 'bloquant',
           format('« %s » sans correspondance : à rapprocher à la main ou à créer', s.nom)
    FROM import.produit_src s
    LEFT JOIN import.correspondance_produit c
           ON c.session_id = s.session_id AND c.ref_source = s.ref_source
    WHERE s.session_id = p_session AND c.ref_source IS NULL;

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'produit', c.ref_source, 'bloquant',
           format('Correspondance par nom à confirmer (ressemblance %s)', c.score)
    FROM import.correspondance_produit c
    WHERE c.session_id = p_session AND NOT c.valide;

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'stock', st.ref_produit, 'bloquant',
           format('Quantité illisible ou négative : « %s »', st.quantite)
    FROM import.stock_src st
    WHERE st.session_id = p_session
      AND NOT import.nombre_ambigu(st.quantite)
      AND (import.nombre(st.quantite) IS NULL OR import.nombre(st.quantite) < 0);

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'stock', st.ref_produit, 'bloquant',
           'Ligne de stock d''un produit absent de l''export produits'
    FROM import.stock_src st
    LEFT JOIN import.produit_src s
           ON s.session_id = st.session_id AND s.ref_source = st.ref_produit
    WHERE st.session_id = p_session AND s.ref_source IS NULL;

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'stock', st.ref_produit, 'avertissement',
           'Date de péremption absente ou illisible : à vérifier lors de l''inventaire de démarrage'
    FROM import.stock_src st
    WHERE st.session_id = p_session
      AND import.nombre(st.quantite) > 0
      AND import.date_src(st.date_peremption) IS NULL;

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'stock', st.ref_produit, 'avertissement',
           format('Lot déjà périmé (%s) : sera importé et bloqué à la vente', st.date_peremption)
    FROM import.stock_src st
    WHERE st.session_id = p_session
      AND import.nombre(st.quantite) > 0
      AND import.date_src(st.date_peremption) <= current_date;

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'client', c.ref_source, 'bloquant',
           format('Solde crédit illisible pour %s : « %s »', c.nom, c.solde_credit)
    FROM import.client_src c
    WHERE c.session_id = p_session
      AND c.solde_credit IS NOT NULL AND btrim(c.solde_credit) <> ''
      AND NOT import.nombre_ambigu(c.solde_credit)
      AND import.nombre(c.solde_credit) IS NULL;

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'fournisseur', f.ref_source, 'bloquant',
           format('Solde illisible pour %s : « %s »', f.raison_sociale, f.solde)
    FROM import.fournisseur_src f
    WHERE f.session_id = p_session
      AND f.solde IS NOT NULL AND btrim(f.solde) <> ''
      AND NOT import.nombre_ambigu(f.solde)
      AND import.nombre(f.solde) IS NULL;

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'stock', st.ref_produit, 'bloquant',
           format('Prix d''achat du lot illisible ou négatif : « %s »', st.prix_achat)
    FROM import.stock_src st
    WHERE st.session_id = p_session
      AND st.prix_achat IS NOT NULL AND btrim(st.prix_achat) <> ''
      AND NOT import.nombre_ambigu(st.prix_achat)
      AND (import.nombre(st.prix_achat) IS NULL OR import.nombre(st.prix_achat) < 0);

    -- Classe réglementaire de l'ancien logiciel non reconnue : la nomenclature décide, sinon le produit sera à vérifier
    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'produit', s.ref_source, 'avertissement',
           format('« %s » : classe « %s » non reconnue (attendu : libre, liste I, liste II, psychotrope, stupéfiant). Classe de la nomenclature appliquée, sinon produit à vérifier', s.nom, s.classe)
    FROM import.produit_src s
    WHERE s.session_id = p_session
      AND s.classe IS NOT NULL AND btrim(s.classe) <> ''
      AND import.classe_src(s.classe) IS NULL;

    -- Produits à créer sans classe connue de la nomenclature : créés « à vérifier », non vendables avant confirmation
    IF NOT EXISTS (SELECT 1 FROM v_nomenclature) THEN
        INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
        VALUES (p_session, 'produit', NULL, 'avertissement',
                'Nomenclature nationale non importée : tous les produits créés seront à vérifier avant la vente. Importez-la d''abord (Administration › Nomenclature nationale), puis relancez la reprise');
    ELSE
        INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
        SELECT p_session, 'produit', NULL, 'avertissement',
               format('%s produit(s) à créer absent(s) de la nomenclature nationale ou sans n° d''enregistrement : créés « à vérifier », non vendables avant que le titulaire confirme leur classe', count(*))
        FROM import.correspondance_produit c
        JOIN import.produit_src s ON s.session_id = c.session_id AND s.ref_source = c.ref_source
        WHERE c.session_id = p_session AND c.methode = 'nouveau' AND c.produit_id IS NULL
          AND import.classe_nomenclature(s.num_enregistrement) IS NULL
        HAVING count(*) > 0;
    END IF;

    -- Doublons de n° d'assuré (092) : jamais bloquants ; le premier patient du n° est repris, les suivants sont
    -- mis en attente de validation au chargement (import.doublon_patient)
    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'client', NULL, 'avertissement',
           format('%s doublon(s) de n° d''assuré ignoré(s) : le premier patient de chaque n° est repris, les suivants ne sont pas créés et attendent la validation du titulaire (Administration › Doublons d''import), avec leur dette éventuelle', count(*))
    FROM import.doublons_clients(p_session)
    HAVING count(*) > 0;

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'client', d.ref_source, 'avertissement',
           format('Ligne %s — %s — n° %s (déjà : %s%s)%s',
                  COALESCE(d.ligne::text, '?'), btrim(d.nom || ' ' || COALESCE(d.prenom, '')), d.num_assure,
                  d.existant_nom, CASE d.origine WHEN 'base' THEN ', patient déjà en base' ELSE ', ligne ' || COALESCE(d.existant_ligne::text, '?') || ' du fichier' END,
                  CASE WHEN d.solde_credit <> 0
                       THEN format(' ; dette reprise %s DA mise en attente (rattachée à la fiche gardée ou abandonnée à la validation)', d.solde_credit)
                       ELSE '' END)
    FROM import.doublons_clients(p_session) d
    ORDER BY d.ligne NULLS LAST, d.ref_source;

    -- Revue n° 71 : produits à créer dont le code-barres ou le n° d'enregistrement est déjà pris (catalogue ou autre ligne à créer) :
    -- la base les refuse (clés uniques de produit) ; sans ce contrôle, tout le chargement échouait sur une erreur générique
    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'produit', n.ref_source, 'bloquant',
           format('« %s » à créer : %s « %s » déjà pris (%s). Rapprochez-le de ce produit, ou corrigez ce code dans l''export',
                  n.nom, n.libelle, n.valeur, CASE WHEN n.memes > 1 THEN 'autre ligne de l''export' ELSE 'catalogue' END)
    FROM (SELECT x.ref_source, x.nom, x.libelle, x.valeur, count(*) OVER (PARTITION BY x.libelle, x.valeur) AS memes, x.colonne
          FROM (SELECT s.ref_source, s.nom, 'code-barres' AS libelle, 'code_barre' AS colonne, NULLIF(btrim(s.code_barre), '') AS valeur
                FROM import.correspondance_produit c
                JOIN import.produit_src s ON s.session_id = c.session_id AND s.ref_source = c.ref_source
                WHERE c.session_id = p_session AND c.methode = 'nouveau' AND c.produit_id IS NULL
                UNION ALL
                SELECT s.ref_source, s.nom, 'n° d''enregistrement', 'num_enregistrement', NULLIF(btrim(s.num_enregistrement), '')
                FROM import.correspondance_produit c
                JOIN import.produit_src s ON s.session_id = c.session_id AND s.ref_source = c.ref_source
                WHERE c.session_id = p_session AND c.methode = 'nouveau' AND c.produit_id IS NULL) x
          WHERE x.valeur IS NOT NULL) n
    WHERE n.memes > 1
       OR (n.colonne = 'code_barre' AND EXISTS (SELECT 1 FROM produit p WHERE p.code_barre = n.valeur))
       OR (n.colonne = 'num_enregistrement' AND EXISTS (SELECT 1 FROM produit p WHERE p.num_enregistrement = n.valeur));

    -- Revue n° 71 : prix de vente d'un produit à créer illisible ou négatif (il était créé à 0 DA sans anomalie) ; prix d'achat d'un
    -- produit illisible ou négatif (repris à 0 DA pour ses lots sans prix d'achat)
    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'produit', s.ref_source, 'bloquant',
           format('« %s » à créer : prix de vente illisible ou négatif « %s »', s.nom, s.prix_vente)
    FROM import.correspondance_produit c
    JOIN import.produit_src s ON s.session_id = c.session_id AND s.ref_source = c.ref_source
    WHERE c.session_id = p_session AND c.methode = 'nouveau' AND c.produit_id IS NULL
      AND s.prix_vente IS NOT NULL AND btrim(s.prix_vente) <> ''
      AND NOT import.nombre_ambigu(s.prix_vente)
      AND (import.nombre(s.prix_vente) IS NULL OR import.nombre(s.prix_vente) < 0);

    INSERT INTO import.anomalie (session_id, entite, ref_source, gravite, message)
    SELECT p_session, 'produit', s.ref_source, 'bloquant',
           format('« %s » : prix d''achat illisible ou négatif « %s »', s.nom, s.prix_achat)
    FROM import.produit_src s
    WHERE s.session_id = p_session
      AND s.prix_achat IS NOT NULL AND btrim(s.prix_achat) <> ''
      AND NOT import.nombre_ambigu(s.prix_achat)
      AND (import.nombre(s.prix_achat) IS NULL OR import.nombre(s.prix_achat) < 0);

    SELECT count(*) INTO nb_bloquants
    FROM import.anomalie WHERE session_id = p_session AND gravite = 'bloquant';
    RETURN nb_bloquants;
END;
$$;

CREATE OR REPLACE FUNCTION import.charger(p_session bigint, p_utilisateur_id bigint) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_reprise  bigint;
    v_id       bigint;
    v_ref      text := 'REPRISE-' || p_session;
    v_nomencl  text;
    v_ancien   text;
    v_classe   text;
    v_categorie text;
    v_existant bigint;
    r          record;
    v_statut   text;
BEGIN
    -- Revue n° 73 : session verrouillée jusqu'à la fin du chargement ; un second chargement simultané attend la fin du premier, puis
    -- est refusé (jamais deux fois le stock, les dettes, les soldes des grossistes ni le registre des psychotropes)
    SELECT s.statut INTO v_statut FROM import.session s WHERE s.id = p_session FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Session % introuvable', p_session;
    END IF;
    IF v_statut <> 'en_cours' THEN
        RAISE EXCEPTION 'Session % déjà chargée ou annulée', p_session;
    END IF;
    IF import.controler(p_session) > 0 THEN
        RAISE EXCEPTION 'Anomalies bloquantes restantes : chargement refusé';
    END IF;

    -- Produits absents du catalogue, créés à la demande du pharmacien. Classe : la plus stricte entre la nomenclature
    -- et l'ancien logiciel. Absent de la nomenclature : à vérifier par le titulaire, non vendable d'ici là (037).
    -- Catégorie (154) : n° trouvé dans la nomenclature, médicament ; sinon parapharmacie seulement si la règle stricte
    -- (parapharmacie_certaine) est remplie ; sinon médicament, à classer par le titulaire (Administration › Nomenclature)
    FOR r IN
        SELECT s.*
        FROM import.correspondance_produit c
        JOIN import.produit_src s ON s.session_id = c.session_id AND s.ref_source = c.ref_source
        WHERE c.session_id = p_session AND c.methode = 'nouveau' AND c.produit_id IS NULL
    LOOP
        v_nomencl := import.classe_nomenclature(r.num_enregistrement);
        v_ancien  := import.classe_src(r.classe);
        v_classe  := CASE WHEN COALESCE(import.rang_classe(v_ancien), -1) > COALESCE(import.rang_classe(v_nomencl), -1)
                          THEN v_ancien ELSE COALESCE(v_nomencl, 'libre') END;
        v_categorie := CASE WHEN v_nomencl IS NULL
                                 AND parapharmacie_certaine(r.num_enregistrement, NULL, v_classe, false, NULL, r.nom)
                            THEN 'parapharmacie' ELSE 'medicament' END;
        INSERT INTO produit (code_barre, num_enregistrement, nom_commercial, dosage, forme, prix_public, classe, a_verifier, categorie)
        VALUES (NULLIF(btrim(r.code_barre), ''), NULLIF(btrim(r.num_enregistrement), ''),
                r.nom, r.dosage, r.forme, COALESCE(import.nombre(r.prix_vente), 0),
                v_classe, v_nomencl IS NULL, v_categorie)
        RETURNING id INTO v_id;
        UPDATE import.correspondance_produit SET produit_id = v_id
        WHERE session_id = p_session AND ref_source = r.ref_source;
    END LOOP;

    -- Grossistes et leurs dettes
    FOR r IN SELECT * FROM import.fournisseur_src WHERE session_id = p_session LOOP
        INSERT INTO fournisseur (raison_sociale, telephone, solde)
        VALUES (r.raison_sociale, r.telephone, COALESCE(import.nombre(r.solde), 0))
        RETURNING id INTO v_id;
        UPDATE import.fournisseur_src SET fournisseur_id = v_id
        WHERE session_id = p_session AND ref_source = r.ref_source;
    END LOOP;

    -- Grossiste fictif, seulement pour du stock dont la provenance est inconnue
    IF EXISTS (SELECT 1
               FROM import.stock_src st
               LEFT JOIN import.fournisseur_src fs
                      ON fs.session_id = st.session_id AND fs.ref_source = st.fournisseur_ref
               WHERE st.session_id = p_session AND import.nombre(st.quantite) > 0 AND fs.fournisseur_id IS NULL) THEN
        INSERT INTO fournisseur (raison_sociale) VALUES ('Reprise de stock (ancien logiciel)')
        RETURNING id INTO v_reprise;
    END IF;

    -- Une réception de reprise par grossiste
    DROP TABLE IF EXISTS _rec;
    CREATE TEMP TABLE _rec (fournisseur_id bigint PRIMARY KEY, reception_id bigint) ON COMMIT DROP;

    FOR r IN
        SELECT DISTINCT COALESCE(fs.fournisseur_id, v_reprise) AS fid
        FROM import.stock_src st
        LEFT JOIN import.fournisseur_src fs
               ON fs.session_id = st.session_id AND fs.ref_source = st.fournisseur_ref
        WHERE st.session_id = p_session AND import.nombre(st.quantite) > 0
    LOOP
        INSERT INTO reception (fournisseur_id, numero_bl, utilisateur_id)
        VALUES (r.fid, v_ref, p_utilisateur_id)
        RETURNING id INTO v_id;
        INSERT INTO _rec VALUES (r.fid, v_id);
    END LOOP;

    -- Lots : un par produit, grossiste, n° de lot et date (date inconnue : provisoirement à un an, et signalée à vérifier).
    -- Prix d'achat : celui du lot, sinon celui du produit ; moyenne pondérée si plusieurs lignes forment le même lot
    INSERT INTO lot (produit_id, reception_id, fournisseur_id, numero_lot,
                     date_peremption, quantite_disponible, prix_achat_ht, date_a_verifier)
    SELECT c.produit_id, rc.reception_id, rc.fournisseur_id, x.lot_reprise,
           COALESCE(x.dte, current_date + 365),
           SUM(x.qte)::int,
           round(SUM(x.qte * x.pa) / SUM(x.qte), 2),
           x.dte IS NULL
    FROM (
        SELECT st.*,
               import.nombre(st.quantite)        AS qte,
               import.date_src(st.date_peremption) AS dte,
               COALESCE(import.nombre(st.prix_achat), import.nombre(ps.prix_achat), 0) AS pa,
               upper(COALESCE(NULLIF(btrim(st.numero_lot), ''),
                        'REPRISE-' || COALESCE(to_char(import.date_src(st.date_peremption), 'YYYYMM'), 'ND')))
                                                 AS lot_reprise   -- normalisé comme à la réception (018)
        FROM import.stock_src st
        JOIN import.produit_src ps
             ON ps.session_id = st.session_id AND ps.ref_source = st.ref_produit
        WHERE st.session_id = p_session
    ) x
    JOIN import.correspondance_produit c
         ON c.session_id = x.session_id AND c.ref_source = x.ref_produit
    LEFT JOIN import.fournisseur_src fs
         ON fs.session_id = x.session_id AND fs.ref_source = x.fournisseur_ref
    JOIN _rec rc ON rc.fournisseur_id = COALESCE(fs.fournisseur_id, v_reprise)
    WHERE x.qte > 0
    GROUP BY c.produit_id, rc.reception_id, rc.fournisseur_id, x.lot_reprise, x.dte;

    -- Mouvements d'entrée pour la traçabilité
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id, reception_id, prix_achat_ht)
    SELECT l.id, 'entree', l.quantite_disponible, v_ref, p_utilisateur_id, l.reception_id, l.prix_achat_ht
    FROM lot l
    WHERE l.reception_id IN (SELECT reception_id FROM _rec);

    -- Solde d'ouverture du registre des psychotropes
    INSERT INTO registre_psychotrope (lot_id, type_mouvement, quantite, solde_apres, utilisateur_id)
    SELECT l.id, 'entree', l.quantite_disponible, l.quantite_disponible, p_utilisateur_id
    FROM lot l
    JOIN produit p ON p.id = l.produit_id
    WHERE l.reception_id IN (SELECT reception_id FROM _rec)
      AND p.classe IN ('psychotrope', 'stupefiant');

    -- Clients et crédits en cours, dans l'ordre de l'export. N° d'assuré déjà pris (patient en base, ou ligne précédente
    -- de l'export) : patient non créé, mis en attente de validation avec sa dette (092) ; le reste de l'import continue
    FOR r IN SELECT * FROM import.client_src WHERE session_id = p_session ORDER BY ligne NULLS LAST, ref_source LOOP
        v_existant := NULL;
        IF r.num_assure IS NOT NULL AND regexp_replace(r.num_assure, '\D', '', 'g') <> '' THEN
            SELECT pt.id INTO v_existant FROM patient pt
            WHERE pt.num_assure IS NOT NULL AND regexp_replace(pt.num_assure, '\D', '', 'g') <> ''
              AND regexp_replace(pt.num_assure, '\D', '', 'g') = regexp_replace(r.num_assure, '\D', '', 'g')
            ORDER BY pt.id LIMIT 1;
        END IF;
        IF v_existant IS NOT NULL THEN
            INSERT INTO import.doublon_patient (session_id, ref_source, ligne, nom, prenom, telephone, num_assure, solde_credit,
                                                patient_existant_id, origine)
            VALUES (p_session, r.ref_source, r.ligne, r.nom, r.prenom, r.telephone, r.num_assure,
                    COALESCE(import.nombre(r.solde_credit), 0), v_existant,
                    CASE WHEN EXISTS (SELECT 1 FROM import.client_src x WHERE x.session_id = p_session AND x.patient_id = v_existant)
                         THEN 'fichier' ELSE 'base' END)
            ON CONFLICT (session_id, ref_source) DO NOTHING;
            CONTINUE;
        END IF;
        INSERT INTO patient (nom, prenom, telephone, num_assure, solde_credit)
        VALUES (r.nom, r.prenom, r.telephone, r.num_assure, COALESCE(import.nombre(r.solde_credit), 0))
        RETURNING id INTO v_id;
        UPDATE import.client_src SET patient_id = v_id
        WHERE session_id = p_session AND ref_source = r.ref_source;
    END LOOP;

    UPDATE import.session SET statut = 'charge' WHERE id = p_session AND statut = 'en_cours';
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Session % déjà chargée ou annulée', p_session;
    END IF;
END;
$$;
