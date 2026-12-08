-- =====================================================================
-- 104 -- Service matériel : référentiel des marques et des modèles du catalogue (écrans de l'ÉDITEUR)
--   (demande du titulaire du 2026-12-08 : marque et modèle choisis dans une liste remplie depuis la base pour chaque type de matériel ;
--    liste de départ des modèles courants ; nouvelle marque ou nouveau modèle créés depuis le formulaire de l'article s'ils manquent.)
--   Tables (données du central seulement ; aucun droit direct, lues et écrites par les seules fonctions) :
--     * materiel_marque : nom unique sans casse ; origine referentiel (liste de départ) | editeur (ajoutée depuis le formulaire) ;
--     * materiel_modele : marque, type de matériel (les neuf types du 102), nom (gamme ou série pour les ordinateurs), unique sans casse par
--                         marque et type ; même origine.
--   materiel_article.modele_id (obligatoire) : l'article est RELIÉ à son modèle ; ses colonnes marque et modèle restent, écrites avec
--   l'orthographe du référentiel (affichage, désignation des lignes de commande du 103). Articles déjà présents : leurs marques et modèles
--   sont versés au référentiel (origine editeur) avant que le lien devienne obligatoire.
--   cloud_ecran_materiel_article_enregistrer (même signature que le 102) : marque et modèle cherchés sans casse dans le référentiel pour le
--   type ; absents, ils y sont ajoutés (origine editeur), dans la même transaction que l'article, avec le même code de confirmation.
--   Fonctions cloud_ecran_matref_* (lecture seule, session de l'ÉDITEUR) : marques, modèles d'un type.
--   Retour : retour/104_materiel_marques_modeles_retour.sql (référentiel perdu ; les articles gardent leur marque et leur modèle en texte).
--   Prérequis : 102. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.materiel_article') IS NULL OR to_regprocedure('public.cloud_materiel_texte(text)') IS NULL THEN
        RAISE EXCEPTION 'Script 102 exigé avant 104. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Tables ----
CREATE TABLE IF NOT EXISTS materiel_marque (
    id       bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    nom      text        NOT NULL CONSTRAINT ck_materiel_marque_nom CHECK (length(nom) BETWEEN 1 AND 60 AND nom = btrim(nom) AND nom !~ '[<>[:cntrl:]]'),
    origine  text        NOT NULL DEFAULT 'editeur' CONSTRAINT ck_materiel_marque_origine CHECK (origine IN ('referentiel', 'editeur')),
    cree_le  timestamptz NOT NULL DEFAULT now(),
    cree_par uuid        REFERENCES compte_distant (id)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_materiel_marque_nom ON materiel_marque (lower(nom));
COMMENT ON TABLE materiel_marque IS 'Service matériel (script 104) : marques du référentiel (liste de départ ou ajoutées par l''éditeur) ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS materiel_modele (
    id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    marque_id     bigint      NOT NULL REFERENCES materiel_marque (id),
    type_materiel text        NOT NULL CONSTRAINT ck_materiel_modele_type CHECK (type_materiel IN ('ordinateur', 'imprimante_ticket', 'imprimante_etiquettes',
                                  'scanner_douchette', 'tiroir_caisse', 'afficheur_client', 'onduleur', 'monnayeur', 'lecteur_carte')),
    nom           text        NOT NULL CONSTRAINT ck_materiel_modele_nom CHECK (length(nom) BETWEEN 1 AND 80 AND nom = btrim(nom) AND nom !~ '[<>[:cntrl:]]'),
    origine       text        NOT NULL DEFAULT 'editeur' CONSTRAINT ck_materiel_modele_origine CHECK (origine IN ('referentiel', 'editeur')),
    cree_le       timestamptz NOT NULL DEFAULT now(),
    cree_par      uuid        REFERENCES compte_distant (id)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_materiel_modele_nom ON materiel_modele (marque_id, type_materiel, lower(nom));
CREATE INDEX IF NOT EXISTS ix_materiel_modele_type ON materiel_modele (type_materiel);
COMMENT ON TABLE materiel_modele IS 'Service matériel (script 104) : modèles du référentiel par marque et type (gamme ou série pour les ordinateurs) ; aucun droit direct.';

DO $droits$
DECLARE t text; r text;
BEGIN
    FOREACH t IN ARRAY ARRAY['materiel_marque', 'materiel_modele'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', t);
        EXECUTE format('REVOKE ALL ON SEQUENCE %I FROM PUBLIC', t || '_id_seq');
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
                EXECUTE format('REVOKE ALL ON %I FROM %I', t, r);
                EXECUTE format('REVOKE ALL ON SEQUENCE %I FROM %I', t || '_id_seq', r);
            END IF;
        END LOOP;
    END LOOP;
END $droits$;

-- ---- 2. Liste de départ (modèles courants, relevés le 2026-12-08 ; origine referentiel ; jamais en double) ----
DROP TABLE IF EXISTS pg_temp.tmp_materiel_referentiel;
CREATE TEMP TABLE tmp_materiel_referentiel (type_materiel text, marque text, modele text);
-- ordinateur : 19 modèles
INSERT INTO tmp_materiel_referentiel (type_materiel, marque, modele) VALUES
    ('ordinateur', 'Lenovo', 'ThinkCentre M70q Gen 5'),
    ('ordinateur', 'Lenovo', 'ThinkCentre M90q Gen 5'),
    ('ordinateur', 'Lenovo', 'ThinkCentre M70s Gen 5'),
    ('ordinateur', 'Lenovo', 'ThinkCentre neo 50q Gen 4'),
    ('ordinateur', 'Lenovo', 'ThinkCentre neo 50q Gen 5'),
    ('ordinateur', 'HP', 'Pro Mini 400 G9'),
    ('ordinateur', 'HP', 'Elite Mini 600 G9'),
    ('ordinateur', 'HP', 'Elite Mini 800 G9'),
    ('ordinateur', 'HP', 'Pro Tower 400 G9'),
    ('ordinateur', 'Dell', 'OptiPlex 7010 Micro'),
    ('ordinateur', 'Dell', 'OptiPlex 7020 Micro'),
    ('ordinateur', 'Dell', 'OptiPlex 7020 Small Form Factor'),
    ('ordinateur', 'Dell', 'Dell Pro Micro'),
    ('ordinateur', 'Dell', 'Dell Pro Slim'),
    ('ordinateur', 'ASUS', 'ExpertCenter PN54'),
    ('ordinateur', 'ASUS', 'ExpertCenter PN64'),
    ('ordinateur', 'ASUS', 'ExpertCenter PN65'),
    ('ordinateur', 'Acer', 'Veriton N4710GT'),
    ('ordinateur', 'Acer', 'Veriton N2590G');
-- imprimante_ticket : 24 modèles
INSERT INTO tmp_materiel_referentiel (type_materiel, marque, modele) VALUES
    ('imprimante_ticket', 'Epson', 'TM-T20III'),
    ('imprimante_ticket', 'Epson', 'TM-T20IV'),
    ('imprimante_ticket', 'Epson', 'TM-T82III'),
    ('imprimante_ticket', 'Epson', 'TM-T82IV'),
    ('imprimante_ticket', 'Epson', 'TM-m30III'),
    ('imprimante_ticket', 'Epson', 'TM-T88VII'),
    ('imprimante_ticket', 'Star Micronics', 'TSP143IV'),
    ('imprimante_ticket', 'Star Micronics', 'mC-Print3'),
    ('imprimante_ticket', 'Star Micronics', 'TSP654II'),
    ('imprimante_ticket', 'Bixolon', 'SRP-350plusV'),
    ('imprimante_ticket', 'Bixolon', 'SRP-330III'),
    ('imprimante_ticket', 'Bixolon', 'SRP-E300'),
    ('imprimante_ticket', 'Citizen', 'CT-E301'),
    ('imprimante_ticket', 'Citizen', 'CT-E351'),
    ('imprimante_ticket', 'Citizen', 'CT-E601'),
    ('imprimante_ticket', 'Citizen', 'CT-S801III'),
    ('imprimante_ticket', 'HPRT', 'TP80K'),
    ('imprimante_ticket', 'HPRT', 'TP809'),
    ('imprimante_ticket', 'HPRT', 'TP80N'),
    ('imprimante_ticket', 'Rongta', 'RP331'),
    ('imprimante_ticket', 'Rongta', 'RP326'),
    ('imprimante_ticket', 'Rongta', 'ACE H2'),
    ('imprimante_ticket', 'Xprinter', 'XP-Q200'),
    ('imprimante_ticket', 'Xprinter', 'XP-80T');
-- imprimante_etiquettes : 23 modèles
INSERT INTO tmp_materiel_referentiel (type_materiel, marque, modele) VALUES
    ('imprimante_etiquettes', 'Zebra', 'ZD411'),
    ('imprimante_etiquettes', 'Zebra', 'ZD421'),
    ('imprimante_etiquettes', 'Zebra', 'ZD230'),
    ('imprimante_etiquettes', 'Zebra', 'ZD621'),
    ('imprimante_etiquettes', 'TSC', 'TE210'),
    ('imprimante_etiquettes', 'TSC', 'TE310'),
    ('imprimante_etiquettes', 'TSC', 'TX210'),
    ('imprimante_etiquettes', 'TSC', 'DA210'),
    ('imprimante_etiquettes', 'Godex', 'G500'),
    ('imprimante_etiquettes', 'Godex', 'GE300'),
    ('imprimante_etiquettes', 'Godex', 'DT2x'),
    ('imprimante_etiquettes', 'Godex', 'DT4x'),
    ('imprimante_etiquettes', 'Godex', 'RT200i'),
    ('imprimante_etiquettes', 'Brother', 'QL-800'),
    ('imprimante_etiquettes', 'Brother', 'QL-820NWBc'),
    ('imprimante_etiquettes', 'Brother', 'TD-4420DN'),
    ('imprimante_etiquettes', 'Honeywell', 'PC42t Plus'),
    ('imprimante_etiquettes', 'Honeywell', 'PC42d'),
    ('imprimante_etiquettes', 'Honeywell', 'PC45t'),
    ('imprimante_etiquettes', 'Honeywell', 'PC45d'),
    ('imprimante_etiquettes', 'Rongta', 'RP400H'),
    ('imprimante_etiquettes', 'Rongta', 'RP400A'),
    ('imprimante_etiquettes', 'Rongta', 'RP310D');
-- scanner_douchette : 15 modèles
INSERT INTO tmp_materiel_referentiel (type_materiel, marque, modele) VALUES
    ('scanner_douchette', 'Honeywell', 'Voyager XP 1470g'),
    ('scanner_douchette', 'Honeywell', 'Voyager XP 1472g'),
    ('scanner_douchette', 'Honeywell', 'Xenon Ultra 1960g'),
    ('scanner_douchette', 'Honeywell', 'Genesis XP 7680g'),
    ('scanner_douchette', 'Zebra', 'DS2208'),
    ('scanner_douchette', 'Zebra', 'DS2278'),
    ('scanner_douchette', 'Zebra', 'DS4608'),
    ('scanner_douchette', 'Zebra', 'DS4678'),
    ('scanner_douchette', 'Zebra', 'DS9308'),
    ('scanner_douchette', 'Datalogic', 'QuickScan QD2590'),
    ('scanner_douchette', 'Datalogic', 'Gryphon GD4590'),
    ('scanner_douchette', 'Datalogic', 'Magellan 1500i'),
    ('scanner_douchette', 'Newland', 'HR32 Marlin'),
    ('scanner_douchette', 'Newland', 'HR22 Dorada II'),
    ('scanner_douchette', 'Newland', 'HR23 Dorada');
-- tiroir_caisse : 10 modèles
INSERT INTO tmp_materiel_referentiel (type_materiel, marque, modele) VALUES
    ('tiroir_caisse', 'APG', 'Vasario 1616'),
    ('tiroir_caisse', 'APG', 'Series 4000'),
    ('tiroir_caisse', 'APG', 'Series 100'),
    ('tiroir_caisse', 'Star Micronics', 'CD3-1616'),
    ('tiroir_caisse', 'Posiflex', 'CR-2200'),
    ('tiroir_caisse', 'Posiflex', 'CR-3100'),
    ('tiroir_caisse', 'Posiflex', 'CR-4000'),
    ('tiroir_caisse', 'Safescan', 'SD-4141'),
    ('tiroir_caisse', 'Safescan', 'LD-4141'),
    ('tiroir_caisse', 'Safescan', 'LD-3336');
-- afficheur_client : 8 modèles
INSERT INTO tmp_materiel_referentiel (type_materiel, marque, modele) VALUES
    ('afficheur_client', 'Epson', 'DM-D30'),
    ('afficheur_client', 'Epson', 'DM-D70'),
    ('afficheur_client', 'Bixolon', 'BCD-2000'),
    ('afficheur_client', 'Bixolon', 'BCD-3000'),
    ('afficheur_client', 'Posiflex', 'PD-2800UE'),
    ('afficheur_client', 'Posiflex', 'PD-2600'),
    ('afficheur_client', 'Partner Tech', 'CD-7220'),
    ('afficheur_client', 'Star Micronics', 'SCD222U');
-- onduleur : 16 modèles
INSERT INTO tmp_materiel_referentiel (type_materiel, marque, modele) VALUES
    ('onduleur', 'APC', 'Back-UPS 700'),
    ('onduleur', 'APC', 'Back-UPS 1200'),
    ('onduleur', 'APC', 'Easy UPS BVX 700'),
    ('onduleur', 'APC', 'Easy UPS BVX 1200'),
    ('onduleur', 'Eaton', '5E Gen2 700'),
    ('onduleur', 'Eaton', 'Ellipse PRO 650'),
    ('onduleur', 'Eaton', '3S 700'),
    ('onduleur', 'Eaton', '5P 650'),
    ('onduleur', 'CyberPower', 'Value Pro VP1000ELCD'),
    ('onduleur', 'CyberPower', 'Value 1000EILCD'),
    ('onduleur', 'CyberPower', 'UT1000EG'),
    ('onduleur', 'Legrand', 'Keor Multiplug 600'),
    ('onduleur', 'Legrand', 'Keor SP 1000'),
    ('onduleur', 'Legrand', 'Keor SPE Tower 1000'),
    ('onduleur', 'Riello', 'iPlug 600'),
    ('onduleur', 'Riello', 'Vision Dual VSD 1100');
-- monnayeur : 12 modèles
INSERT INTO tmp_materiel_referentiel (type_materiel, marque, modele) VALUES
    ('monnayeur', 'Azkoyen', 'Cashlogy POS 1000'),
    ('monnayeur', 'Azkoyen', 'Cashlogy POS 1500'),
    ('monnayeur', 'Azkoyen', 'Cashlogy POSafe'),
    ('monnayeur', 'Glory', 'CI-5'),
    ('monnayeur', 'Glory', 'CI-10X'),
    ('monnayeur', 'Glory', 'CI-300X'),
    ('monnayeur', 'Strongpoint', 'CashGuard Premium'),
    ('monnayeur', 'Strongpoint', 'CashGuard Core'),
    ('monnayeur', 'Strongpoint', 'CashGuard Uni'),
    ('monnayeur', 'CashDro', 'CashDro 3'),
    ('monnayeur', 'CashDro', 'CashDro 5'),
    ('monnayeur', 'CashDro', 'CashDro 7');
-- lecteur_carte : 17 modèles
INSERT INTO tmp_materiel_referentiel (type_materiel, marque, modele) VALUES
    ('lecteur_carte', 'Ingenico', 'Move/5000'),
    ('lecteur_carte', 'Ingenico', 'Desk/3500'),
    ('lecteur_carte', 'Ingenico', 'Desk/5000'),
    ('lecteur_carte', 'Ingenico', 'Lane/5000'),
    ('lecteur_carte', 'Ingenico', 'AXIUM DX8000'),
    ('lecteur_carte', 'Ingenico', 'AXIUM DX4000'),
    ('lecteur_carte', 'PAX', 'A920Pro'),
    ('lecteur_carte', 'PAX', 'A80'),
    ('lecteur_carte', 'PAX', 'A35'),
    ('lecteur_carte', 'Verifone', 'V200c Plus'),
    ('lecteur_carte', 'Verifone', 'V400c Plus'),
    ('lecteur_carte', 'Verifone', 'V400m'),
    ('lecteur_carte', 'Verifone', 'P400 Plus'),
    ('lecteur_carte', 'Newland', 'N910'),
    ('lecteur_carte', 'Newland', 'N950'),
    ('lecteur_carte', 'Castles Technology', 'Saturn 1000F2'),
    ('lecteur_carte', 'Castles Technology', 'VEGA3000');
INSERT INTO materiel_marque (nom, origine)
SELECT DISTINCT ON (lower(t.marque)) t.marque, 'referentiel' FROM tmp_materiel_referentiel t
WHERE NOT EXISTS (SELECT 1 FROM materiel_marque m WHERE lower(m.nom) = lower(t.marque))
ORDER BY lower(t.marque), t.marque;
INSERT INTO materiel_modele (marque_id, type_materiel, nom, origine)
SELECT DISTINCT ON (m.id, t.type_materiel, lower(t.modele)) m.id, t.type_materiel, t.modele, 'referentiel'
FROM tmp_materiel_referentiel t JOIN materiel_marque m ON lower(m.nom) = lower(t.marque)
WHERE NOT EXISTS (SELECT 1 FROM materiel_modele x WHERE x.marque_id = m.id AND x.type_materiel = t.type_materiel AND lower(x.nom) = lower(t.modele))
ORDER BY m.id, t.type_materiel, lower(t.modele), t.modele;
DROP TABLE tmp_materiel_referentiel;

-- ---- 3. Lien obligatoire de l'article vers son modèle ; articles déjà présents versés au référentiel ----
ALTER TABLE materiel_article ADD COLUMN IF NOT EXISTS modele_id bigint REFERENCES materiel_modele (id);
INSERT INTO materiel_marque (nom, origine)
SELECT DISTINCT ON (lower(a.marque)) a.marque, 'editeur' FROM materiel_article a
WHERE a.modele_id IS NULL AND NOT EXISTS (SELECT 1 FROM materiel_marque m WHERE lower(m.nom) = lower(a.marque))
ORDER BY lower(a.marque), a.marque;
INSERT INTO materiel_modele (marque_id, type_materiel, nom, origine)
SELECT DISTINCT ON (m.id, a.type_materiel, lower(a.modele)) m.id, a.type_materiel, a.modele, 'editeur'
FROM materiel_article a JOIN materiel_marque m ON lower(m.nom) = lower(a.marque)
WHERE a.modele_id IS NULL
  AND NOT EXISTS (SELECT 1 FROM materiel_modele x WHERE x.marque_id = m.id AND x.type_materiel = a.type_materiel AND lower(x.nom) = lower(a.modele))
ORDER BY m.id, a.type_materiel, lower(a.modele), a.modele;
UPDATE materiel_article a SET modele_id = x.id
FROM materiel_marque m JOIN materiel_modele x ON x.marque_id = m.id
WHERE a.modele_id IS NULL AND lower(m.nom) = lower(a.marque) AND x.type_materiel = a.type_materiel AND lower(x.nom) = lower(a.modele);
ALTER TABLE materiel_article ALTER COLUMN modele_id SET NOT NULL;
CREATE INDEX IF NOT EXISTS ix_materiel_article_modele ON materiel_article (modele_id);

-- Garde-fou de la table (toute écriture, fonction ou propriétaire) : modèle absent -> retrouvé sans casse ou ajouté (origine editeur) à partir
-- de la marque et du modèle en texte ; modèle donné -> même type exigé, marque et modèle réécrits avec l'orthographe du référentiel.
CREATE OR REPLACE FUNCTION cloud_materiel_article_modele() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE v_marque_id bigint; v_type text; v_marque text; v_modele text;
BEGIN
    -- Marque, modèle ou type changés en texte sans changer de modèle : le modèle est cherché de nouveau
    IF TG_OP = 'UPDATE' AND NEW.modele_id IS NOT DISTINCT FROM OLD.modele_id
       AND (lower(btrim(NEW.marque)), lower(btrim(NEW.modele)), NEW.type_materiel) IS DISTINCT FROM (lower(OLD.marque), lower(OLD.modele), OLD.type_materiel) THEN
        NEW.modele_id := NULL;
    END IF;
    IF NEW.modele_id IS NULL THEN
        SELECT m.id INTO v_marque_id FROM materiel_marque m WHERE lower(m.nom) = lower(btrim(NEW.marque)) ORDER BY m.id LIMIT 1;
        IF v_marque_id IS NULL THEN
            INSERT INTO materiel_marque (nom, origine, cree_par) VALUES (btrim(NEW.marque), 'editeur', coalesce(NEW.modifie_par, NEW.cree_par))
            RETURNING id INTO v_marque_id;
        END IF;
        SELECT x.id INTO NEW.modele_id FROM materiel_modele x
        WHERE x.marque_id = v_marque_id AND x.type_materiel = NEW.type_materiel AND lower(x.nom) = lower(btrim(NEW.modele)) ORDER BY x.id LIMIT 1;
        IF NEW.modele_id IS NULL THEN
            INSERT INTO materiel_modele (marque_id, type_materiel, nom, origine, cree_par)
            VALUES (v_marque_id, NEW.type_materiel, btrim(NEW.modele), 'editeur', coalesce(NEW.modifie_par, NEW.cree_par)) RETURNING id INTO NEW.modele_id;
        END IF;
    END IF;
    SELECT x.type_materiel, m.nom, x.nom INTO v_type, v_marque, v_modele FROM materiel_modele x JOIN materiel_marque m ON m.id = x.marque_id WHERE x.id = NEW.modele_id;
    IF v_type IS DISTINCT FROM NEW.type_materiel THEN
        RAISE EXCEPTION 'materiel_article : le modèle % n''est pas du type %.', NEW.modele_id, NEW.type_materiel USING ERRCODE = 'check_violation';
    END IF;
    NEW.marque := v_marque;
    NEW.modele := v_modele;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS tg_materiel_article_modele ON materiel_article;
CREATE TRIGGER tg_materiel_article_modele BEFORE INSERT OR UPDATE OF type_materiel, marque, modele, modele_id ON materiel_article
    FOR EACH ROW EXECUTE FUNCTION cloud_materiel_article_modele();
REVOKE ALL ON FUNCTION cloud_materiel_article_modele() FROM PUBLIC;

-- ---- 4. Fonctions des écrans ----
-- Marques du référentiel (toutes, pour proposer une marque connue avec un nouveau modèle)
CREATE OR REPLACE FUNCTION cloud_ecran_matref_marques(p_empreinte_jeton text)
RETURNS TABLE (id bigint, marque text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT m.id, m.nom FROM materiel_marque m ORDER BY lower(m.nom), m.id LIMIT 1000;
END $$;

-- Modèles d'un type, avec leur marque (liste du formulaire de l'article, regroupée par marque)
CREATE OR REPLACE FUNCTION cloud_ecran_matref_modeles(p_empreinte_jeton text, p_type text)
RETURNS TABLE (id bigint, marque text, modele text, origine text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT x.id, m.nom, x.nom, x.origine FROM materiel_modele x JOIN materiel_marque m ON m.id = x.marque_id
                 WHERE x.type_materiel = p_type ORDER BY lower(m.nom), lower(x.nom), x.id LIMIT 2000;
END $$;

-- Création (p_article NULL) ou modification d'un article. Statuts : ceux du 102, inchangés (ok, type, marque, modele, fournisseur, prix, marge,
-- garantie, essai, existe, inconnu, puis ceux du code). Marque et modèle : cherchés sans casse dans le référentiel pour le type ; absents, ajoutés
-- (origine editeur) ; l'article est relié au modèle et garde l'orthographe du référentiel.
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_article_enregistrer(p_empreinte_jeton text, p_article bigint, p_type text, p_marque text, p_modele text,
    p_fournisseur bigint, p_prix_achat numeric, p_marge_type text, p_marge_valeur numeric, p_garantie_mois integer, p_essaye_le date, p_actif boolean,
    p_empreinte_code text)
RETURNS TABLE (statut text, article bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; v_id bigint := p_article; v_marque text := cloud_materiel_texte(p_marque); v_modele text := cloud_materiel_texte(p_modele);
        v_ancien materiel_article; v_marque_id bigint; v_modele_id bigint; v_nom text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('materiel_article', 0));
    SELECT * INTO v_ancien FROM materiel_article a WHERE a.id = p_article;
    r := CASE WHEN p_article IS NOT NULL AND v_ancien.id IS NULL THEN 'inconnu'
              WHEN p_type IS NULL OR p_type NOT IN ('ordinateur', 'imprimante_ticket', 'imprimante_etiquettes', 'scanner_douchette', 'tiroir_caisse',
                                                    'afficheur_client', 'onduleur', 'monnayeur', 'lecteur_carte') THEN 'type'
              WHEN v_marque IS NULL OR length(v_marque) > 60 OR v_marque ~ '[<>[:cntrl:]]' THEN 'marque'
              WHEN v_modele IS NULL OR length(v_modele) > 80 OR v_modele ~ '[<>[:cntrl:]]' THEN 'modele'
              WHEN p_fournisseur IS NULL OR NOT EXISTS (SELECT 1 FROM materiel_fournisseur f WHERE f.id = p_fournisseur) THEN 'fournisseur'
              WHEN p_fournisseur IS DISTINCT FROM v_ancien.fournisseur_id
                   AND EXISTS (SELECT 1 FROM materiel_fournisseur f WHERE f.id = p_fournisseur AND f.statut = 'arrete') THEN 'fournisseur'
              WHEN p_prix_achat IS NULL OR p_prix_achat < 0 OR p_prix_achat > 9999999999.99 OR p_prix_achat <> round(p_prix_achat, 2) THEN 'prix'
              WHEN p_marge_type IS NULL OR p_marge_type NOT IN ('montant', 'pourcentage') OR p_marge_valeur IS NULL OR p_marge_valeur < 0
                   OR p_marge_valeur > 9999999999.99 OR p_marge_valeur <> round(p_marge_valeur, 2)
                   OR (p_marge_type = 'pourcentage' AND p_marge_valeur > 1000) THEN 'marge'
              WHEN p_garantie_mois IS NULL OR p_garantie_mois NOT BETWEEN 0 AND 120 THEN 'garantie'
              WHEN p_essaye_le IS NOT NULL AND p_essaye_le > (now() AT TIME ZONE 'Africa/Algiers')::date THEN 'essai'
              WHEN EXISTS (SELECT 1 FROM materiel_article a WHERE a.fournisseur_id = p_fournisseur AND a.type_materiel = p_type
                           AND lower(a.marque) = lower(v_marque) AND lower(a.modele) = lower(v_modele) AND a.id IS DISTINCT FROM p_article) THEN 'existe' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_article', 'refus', 'enregistrer:' || r);
        RETURN QUERY SELECT r, NULL::bigint; RETURN;
    END IF;
    -- Référentiel : marque, puis modèle du type ; ajoutés s'ils manquent (le verrou ci-dessus sérialise les écritures du catalogue)
    SELECT m.id, m.nom INTO v_marque_id, v_nom FROM materiel_marque m WHERE lower(m.nom) = lower(v_marque) ORDER BY m.id LIMIT 1;
    IF v_marque_id IS NOT NULL THEN
        v_marque := v_nom;
    ELSE
        INSERT INTO materiel_marque (nom, origine, cree_par) VALUES (v_marque, 'editeur', v.compte_id) RETURNING materiel_marque.id INTO v_marque_id;
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_marque', 'ok', 'cree:' || v_marque_id);
    END IF;
    SELECT x.id, x.nom INTO v_modele_id, v_nom FROM materiel_modele x
    WHERE x.marque_id = v_marque_id AND x.type_materiel = p_type AND lower(x.nom) = lower(v_modele) ORDER BY x.id LIMIT 1;
    IF v_modele_id IS NOT NULL THEN
        v_modele := v_nom;
    ELSE
        INSERT INTO materiel_modele (marque_id, type_materiel, nom, origine, cree_par) VALUES (v_marque_id, p_type, v_modele, 'editeur', v.compte_id)
        RETURNING materiel_modele.id INTO v_modele_id;
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_modele', 'ok', 'cree:' || v_modele_id);
    END IF;
    IF p_article IS NULL THEN
        INSERT INTO materiel_article (type_materiel, marque, modele, modele_id, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois, essaye_le, actif, cree_par)
        VALUES (p_type, v_marque, v_modele, v_modele_id, p_fournisseur, p_prix_achat, p_marge_type, p_marge_valeur, p_garantie_mois, p_essaye_le, coalesce(p_actif, true), v.compte_id)
        RETURNING materiel_article.id INTO v_id;
    ELSE
        UPDATE materiel_article a SET type_materiel = p_type, marque = v_marque, modele = v_modele, modele_id = v_modele_id, fournisseur_id = p_fournisseur,
            prix_achat = p_prix_achat, marge_type = p_marge_type, marge_valeur = p_marge_valeur, garantie_mois = p_garantie_mois, essaye_le = p_essaye_le,
            actif = coalesce(p_actif, true), modifie_le = now(), modifie_par = v.compte_id
        WHERE a.id = p_article;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_article', 'ok', CASE WHEN p_article IS NULL THEN 'cree:' ELSE 'modifie:' END || v_id);
    -- Journal de sécurité : jamais un prix ni une marge, seulement le fait qu'ils ont changé
    PERFORM cloud_journaliser(NULL, NULL, CASE WHEN p_article IS NULL THEN 'materiel_article_cree' ELSE 'materiel_article_modifie' END,
        format('article du catalogue de matériel n° %s (%s)%s', v_id, p_type,
               CASE WHEN p_article IS NOT NULL AND (v_ancien.prix_achat, v_ancien.marge_type, v_ancien.marge_valeur) IS DISTINCT FROM (p_prix_achat, p_marge_type, p_marge_valeur)
                    THEN ' : prix d''achat ou marge modifié' ELSE '' END));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- ---- 5. Droits : les deux fonctions de lecture aux écrans seulement (l'enregistrement garde les droits du 102) ----
DO $grants$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_ecran_matref_marques(text)', 'cloud_ecran_matref_modeles(text, text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN
            EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
        END IF;
    END LOOP;
END $grants$;

COMMENT ON FUNCTION cloud_ecran_materiel_article_enregistrer(text, bigint, text, text, text, bigint, numeric, text, numeric, integer, date, boolean, text) IS
    'Service matériel (scripts 102 et 104) : création ou modification d''un article du catalogue relié au référentiel des marques et modèles (ajoutés s''ils manquent) ; éditeur, contrôles avant le code de confirmation, journalisée sans prix ni marge.';
