-- =====================================================================
-- 139 -- Carnet automatisé des opérations au CENTRAL (loi 18-07 art. 41 bis 3, rédaction de la loi 25-11), second volet du lot
-- « loi 25-11 » : écarts E1 (motif) et E9 (lectures non tracées) de docs/etude-carnet-registre-loi-25-11.md. Même principe que le
-- poste (script officine 252) :
--   * journal_central_motif : référentiel des motifs du central (finalités du registre des traitements de l'éditeur : comptes et accès,
--     suivi des officines, hébergement, départ, réseau et version légère, Qarib, gardes et vitrine…). Le motif n'est JAMAIS saisi à
--     chaque opération : il est DÉDUIT de l'événement (journal_central_motif_regle : événement exact ou préfixe « xxx% » ; la règle la
--     plus longue l'emporte ; à défaut « non_classe »).
--   * journal_acces_distant : colonnes motif_code (toujours rempli par cloud_ecran_journaliser) et motif_texte (motif déjà saisi par
--     l'éditeur quand l'écran l'exige, recopié : cloud_ecran_motif le dépose pour la transaction, jamais un texte de recherche).
--     Le chaînage couvre le motif : empreinte « acces-v2 » pour les nouvelles lignes ; les lignes écrites avant ce script gardent
--     « acces-v1 » (motif_code vide) et ne sont ni modifiées ni recalculées. cloud_ecran_verifier_journal_acces lit les deux.
--   * journal_securite : colonne motif_code remplie avant chaque ajout (déclencheur), quel que soit l'écrivain (fonctions, API).
--     PAS de texte libre : ce journal reste sans donnée personnelle.
--   * E9 : cloud_ecran_journaliser_lecture (une trace par page lue, une par minute au plus pour un rafraîchissement de la même page,
--     jamais le texte tapé ni un filtre) appelée par les lectures des officines légères (liste, fiche, demandes d'inscription, passages),
--     des confrères (relations, échanges, balance, demandes reçues et envoyées, membres, plaintes et signalements du réseau, dossiers et
--     fautes graves vus par l'éditeur), des comptes Qarib (signalements, recours, sanctions) et des journaux (« Mon journal », journal
--     d'une officine, journal de sécurité d'une officine). Les fonctions de lecture STABLE deviennent VOLATILE (elles écrivent la trace).
--   * Écrans : cloud_ecran_mon_journal_motif, cloud_ecran_titulaire_journal_motif, cloud_ecran_journal_securite_motif (colonnes
--     « motif_operation » et, pour son propre journal seulement, « motif_saisi ») ; les anciennes fonctions (mêmes colonnes qu'avant) passent par
--     elles : aucune lecture sans trace.
-- Aucune donnée existante modifiée. cloud_reglage_editeur non touchée. Retour : retour/139_carnet_operations_central_motif_lectures_retour.sql
-- (refusé dès qu'une ligne d'un des deux journaux porte un motif). Idempotent. A exécuter après 138.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.cle_restauration_officine') IS NULL OR to_regclass('public.journal_acces_distant') IS NULL THEN
        RAISE EXCEPTION 'Passer 138_copie_cle_restauration_sauvegardes.sql avant 139. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Référentiel des motifs du central ------------------------------------------------
CREATE TABLE IF NOT EXISTS journal_central_motif (
    code     text     PRIMARY KEY CONSTRAINT ck_journal_central_motif_code CHECK (code ~ '^[a-z_]{3,40}$'),
    libelle  text     NOT NULL CONSTRAINT ck_journal_central_motif_libelle CHECK (char_length(libelle) BETWEEN 3 AND 120),
    ordre    smallint NOT NULL DEFAULT 100
);
COMMENT ON TABLE journal_central_motif IS 'Script 139 : motifs du carnet des opérations du central (loi 18-07 art. 41 bis 3), alignés sur les finalités du registre des traitements de l''éditeur';
REVOKE ALL ON TABLE journal_central_motif FROM PUBLIC;

INSERT INTO journal_central_motif (code, libelle, ordre) VALUES
    ('comptes_acces', 'Comptes et accès au central (connexion, second facteur, droits)', 10),
    ('suivi_officines', 'Suivi et assistance des officines (sous-traitant)', 20),
    ('hebergement_donnees', 'Hébergement et intégrité des données des officines', 30),
    ('depart_officine', 'Départ d''une officine (export, effacement)', 40),
    ('reseau_legere', 'Réseau de stock, entraide et version légère', 50),
    ('qarib', 'Application patient Qarib (signalements, recours, sanctions)', 60),
    ('garde_vitrine', 'Pharmacies de garde et vitrine', 70),
    ('referentiels', 'Référentiels (produits, nomenclature, noms refusés)', 80),
    ('materiel', 'Matériel, parc et commandes des officines', 90),
    ('intervenants', 'Intervenants techniques (engagement, interventions)', 100),
    ('securite', 'Sécurité du central (certificats, activations, révocations)', 110),
    ('reglages_central', 'Réglages du central', 120),
    ('conservation', 'Conservation et purge', 130),
    ('protection_donnees', 'Protection des données (lecture des journaux, carnet)', 140),
    ('non_classe', 'Non classé (motif à préciser)', 999)
ON CONFLICT (code) DO NOTHING;

-- ---- 2. Règles de déduction du motif ---------------------------------------------
-- cle : événement exact (« ouverture_officine ») ou préfixe (« legere% ») ; la règle la plus longue l'emporte
CREATE TABLE IF NOT EXISTS journal_central_motif_regle (
    cle          text PRIMARY KEY CONSTRAINT ck_journal_central_motif_regle_cle CHECK (cle ~ '^[a-z_0-9]+%?$'),
    motif_code   text NOT NULL REFERENCES journal_central_motif (code)
);
COMMENT ON TABLE journal_central_motif_regle IS 'Script 139 : déduction du motif d''un événement des journaux du central (exact ou préfixe xxx%) ; la règle la plus longue l''emporte';
CREATE INDEX IF NOT EXISTS ix_journal_central_motif_regle_motif ON journal_central_motif_regle (motif_code);
REVOKE ALL ON TABLE journal_central_motif_regle FROM PUBLIC;

INSERT INTO journal_central_motif_regle (cle, motif_code) VALUES
    -- Comptes et accès
    ('connexion%', 'comptes_acces'), ('deconnexion', 'comptes_acces'), ('session%', 'comptes_acces'), ('code%', 'comptes_acces'),
    ('mot_de_passe%', 'comptes_acces'), ('compte%', 'comptes_acces'), ('comptes%', 'comptes_acces'), ('liste_comptes', 'comptes_acces'),
    ('droits_compte%', 'comptes_acces'), ('retrait_compte%', 'comptes_acces'), ('verrouill%', 'comptes_acces'), ('deverrouill%', 'comptes_acces'),
    ('trop_d%', 'comptes_acces'), ('identifiant%', 'comptes_acces'), ('provisoire%', 'comptes_acces'), ('duree%', 'comptes_acces'),
    ('inactivite%', 'comptes_acces'), ('envoi_codes%', 'comptes_acces'), ('sans_contact', 'comptes_acces'), ('facteur%', 'comptes_acces'),
    -- Suivi des officines
    ('ouverture_officine', 'suivi_officines'), ('liste_officines%', 'suivi_officines'), ('officine%', 'suivi_officines'),
    ('vue_ensemble_titulaire', 'suivi_officines'), ('ordre%', 'suivi_officines'), ('ordres%', 'suivi_officines'),
    ('rattachement%', 'suivi_officines'), ('code_rattachement%', 'suivi_officines'), ('retrait_rattachement', 'suivi_officines'),
    ('reglages_titulaire', 'suivi_officines'), ('envoi_reglages_titulaire', 'suivi_officines'), ('message', 'suivi_officines'),
    ('nouveau_code%', 'suivi_officines'), ('lignes_absentes%', 'suivi_officines'),
    -- Hébergement et intégrité des données
    ('lot%', 'hebergement_donnees'), ('lots%', 'hebergement_donnees'), ('chargement%', 'hebergement_donnees'), ('quota%', 'hebergement_donnees'),
    ('changement_epoque%', 'hebergement_donnees'), ('descendant%', 'hebergement_donnees'), ('epoque%', 'hebergement_donnees'),
    ('integrite%', 'hebergement_donnees'), ('equipee', 'hebergement_donnees'),
    -- Départ d'une officine
    ('depart%', 'depart_officine'), ('partie', 'depart_officine'),
    -- Réseau et version légère
    ('reseau%', 'reseau_legere'), ('reseaux%', 'reseau_legere'), ('entraide%', 'reseau_legere'), ('legere%', 'reseau_legere'),
    ('relation_legere%', 'reseau_legere'), ('relation_passee%', 'reseau_legere'), ('confrere%', 'reseau_legere'), ('echange%', 'reseau_legere'),
    -- Qarib
    ('patient%', 'qarib'),
    -- Gardes et vitrine
    ('garde%', 'garde_vitrine'), ('vitrine%', 'garde_vitrine'),
    -- Référentiels
    ('referentiel%', 'referentiels'), ('referentiels%', 'referentiels'), ('reference%', 'referentiels'), ('nomenclature%', 'referentiels'),
    ('nom_refuse%', 'referentiels'),
    -- Matériel et intervenants
    ('materiel%', 'materiel'), ('technicien%', 'intervenants'),
    -- Sécurité
    ('certificat%', 'securite'), ('activation%', 'securite'), ('renouvellement%', 'securite'), ('revocation%', 'securite'),
    -- Réglages du central
    ('reglage%', 'reglages_central'), ('prixachat%', 'reglages_central'), ('limites', 'reglages_central'),
    -- Conservation
    ('purge%', 'conservation'), ('partition_supprimee', 'conservation'), ('familles_effacees%', 'conservation'),
    ('reseau_journal_purge', 'conservation'), ('reseau_groupe_stock_vue_purge', 'conservation'),
    -- Protection des données
    ('journal%', 'protection_donnees'), ('carnet%', 'protection_donnees')
ON CONFLICT (cle) DO NOTHING;

-- Motif d'un événement (règle la plus longue : exacte, puis préfixe) ; « non_classe » à défaut
CREATE OR REPLACE FUNCTION cloud_journal_motif_deduit(p_evenement text) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce(
        (SELECT r.motif_code FROM journal_central_motif_regle r WHERE r.cle = p_evenement),
        (SELECT r.motif_code FROM journal_central_motif_regle r
         WHERE right(r.cle, 1) = '%' AND p_evenement LIKE replace(r.cle, '_', '\_')
         ORDER BY char_length(r.cle) DESC, r.cle LIMIT 1),
        'non_classe');
$$;
COMMENT ON FUNCTION cloud_journal_motif_deduit(text) IS 'Script 139 : motif d''un événement des journaux du central (journal_central_motif_regle, règle la plus longue)';
REVOKE ALL ON FUNCTION cloud_journal_motif_deduit(text) FROM PUBLIC;

-- ---- 3. Colonnes des journaux ------------------------------------------------
ALTER TABLE journal_acces_distant ADD COLUMN IF NOT EXISTS motif_code text REFERENCES journal_central_motif (code);
ALTER TABLE journal_acces_distant ADD COLUMN IF NOT EXISTS motif_texte text CONSTRAINT ck_journal_acces_distant_motif_texte CHECK (motif_texte IS NULL OR char_length(motif_texte) BETWEEN 1 AND 300);
COMMENT ON COLUMN journal_acces_distant.motif_code IS 'Script 139 : motif de l''opération (journal_central_motif), déduit de l''événement ; vide pour les lignes antérieures (empreinte acces-v1)';
COMMENT ON COLUMN journal_acces_distant.motif_texte IS 'Script 139 : motif déjà saisi par l''éditeur quand l''écran l''exige (cloud_ecran_motif), recopié ; sinon vide';
ALTER TABLE journal_securite ADD COLUMN IF NOT EXISTS motif_code text REFERENCES journal_central_motif (code);
COMMENT ON COLUMN journal_securite.motif_code IS 'Script 139 : motif de l''événement (journal_central_motif), déduit avant chaque ajout ; aucun texte libre (journal sans donnée personnelle)';
CREATE INDEX IF NOT EXISTS ix_journal_acces_distant_lecture ON journal_acces_distant (compte_id, evenement, le DESC);
CREATE INDEX IF NOT EXISTS ix_journal_acces_distant_motif ON journal_acces_distant (motif_code);
CREATE INDEX IF NOT EXISTS ix_journal_securite_motif ON journal_securite (motif_code);

-- journal_securite : motif déduit avant chaque ajout, quel que soit l'écrivain (fonctions SQL, API, console)
CREATE OR REPLACE FUNCTION cloud_journal_securite_motif() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF NEW.motif_code IS NULL THEN
        NEW.motif_code := cloud_journal_motif_deduit(NEW.evenement);
    END IF;
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION cloud_journal_securite_motif() FROM PUBLIC;
DROP TRIGGER IF EXISTS trg_journal_securite_motif ON journal_securite;
CREATE TRIGGER trg_journal_securite_motif BEFORE INSERT ON journal_securite FOR EACH ROW EXECUTE FUNCTION cloud_journal_securite_motif();

-- ---- 4. Motif saisi : déposé pour la transaction par la validation du motif ------------------------------------------------
-- Les écrans de l'éditeur valident le motif saisi par cloud_ecran_motif (révocation, agrément, version légère…) ; le texte validé est
-- déposé dans le réglage de transaction tracodex.motif_saisi, puis recopié par cloud_ecran_journaliser dans la ligne du journal.
-- Fonction VOLATILE (elle écrit un réglage de transaction) ; même résultat qu'avant.
CREATE OR REPLACE FUNCTION cloud_ecran_motif(p_motif text) RETURNS text
    LANGUAGE plpgsql
    SET search_path TO 'public', 'pg_temp'
    AS $$
-- Script 139 : le motif validé est déposé pour la transaction (recopié au journal des accès)
DECLARE r text := CASE WHEN length(btrim(coalesce(p_motif, ''))) BETWEEN 5 AND 300 THEN btrim(regexp_replace(p_motif, '[[:cntrl:]]', ' ', 'g')) END;
BEGIN
    PERFORM set_config('tracodex.motif_saisi', coalesce(r, ''), true);
    RETURN r;
END $$;

-- ---- 5. Chaînage acces-v2 (motif compris) et écriture du journal ------------------------------------------------
CREATE OR REPLACE FUNCTION cloud_ecran_journal_canonique_v2(p_id bigint, p_le timestamp with time zone, p_compte uuid, p_session bigint, p_officine uuid, p_evenement text, p_resultat text, p_objet text, p_motif_code text, p_motif_texte text, p_precedente text) RETURNS text
    LANGUAGE sql IMMUTABLE
    SET search_path TO 'public', 'pg_temp'
    AS $$
    SELECT encode(digest(convert_to(concat_ws('|', 'acces-v2', p_id::text,
        to_char(p_le AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"'), coalesce(p_compte::text, ''), coalesce(p_session::text, ''),
        coalesce(p_officine::text, ''), p_evenement, p_resultat, coalesce(p_objet, ''), p_motif_code,
        CASE WHEN p_motif_texte IS NULL THEN '' ELSE encode(digest(convert_to(p_motif_texte, 'UTF8'), 'sha256'), 'hex') END,
        coalesce(p_precedente, '')), 'UTF8'), 'sha256'), 'hex')
$$;
COMMENT ON FUNCTION cloud_ecran_journal_canonique_v2(bigint, timestamp with time zone, uuid, bigint, uuid, text, text, text, text, text, text) IS 'Script 139 : empreinte acces-v2 d''une ligne de journal_acces_distant (motif compris ; texte du motif par son empreinte)';
REVOKE ALL ON FUNCTION cloud_ecran_journal_canonique_v2(bigint, timestamp with time zone, uuid, bigint, uuid, text, text, text, text, text, text) FROM PUBLIC;

CREATE OR REPLACE FUNCTION cloud_ecran_journaliser(p_compte uuid, p_session bigint, p_officine uuid, p_evenement text, p_resultat text, p_objet text) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE v_id bigint; v_le timestamptz := clock_timestamp(); v_prec text;
        v_motif text := cloud_journal_motif_deduit(p_evenement);
        v_texte text := nullif(left(btrim(coalesce(current_setting('tracodex.motif_saisi', true), '')), 300), '');
BEGIN
    -- Script 139 : motif déduit de l'événement, motif saisi recopié, empreinte acces-v2
    PERFORM pg_advisory_xact_lock(hashtextextended('journal_acces_distant', 0));
    SELECT j.empreinte INTO v_prec FROM journal_acces_distant j ORDER BY j.id DESC LIMIT 1;
    v_id := nextval(pg_get_serial_sequence('journal_acces_distant', 'id'));
    INSERT INTO journal_acces_distant (id, le, compte_id, session_id, officine_id, evenement, resultat, objet, motif_code, motif_texte, empreinte_precedente, empreinte)
    OVERRIDING SYSTEM VALUE
    VALUES (v_id, v_le, p_compte, p_session, p_officine, p_evenement, p_resultat, p_objet, v_motif, v_texte, v_prec,
            cloud_ecran_journal_canonique_v2(v_id, v_le, p_compte, p_session, p_officine, p_evenement, p_resultat, p_objet, v_motif, v_texte, v_prec));
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_verifier_journal_acces(OUT lignes bigint, OUT premiere_rupture bigint) RETURNS record
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE r journal_acces_distant; v_prec text := NULL;
BEGIN
    lignes := 0;
    FOR r IN SELECT * FROM journal_acces_distant ORDER BY id LOOP
        lignes := lignes + 1;
        -- Script 139 : lignes antérieures sans motif = acces-v1 ; lignes avec motif = acces-v2 (effacer le motif d'une ligne casse donc la chaîne)
        IF premiere_rupture IS NULL AND (r.empreinte_precedente IS DISTINCT FROM v_prec OR r.empreinte <> CASE WHEN r.motif_code IS NULL
                THEN cloud_ecran_journal_canonique(r.id, r.le, r.compte_id, r.session_id, r.officine_id, r.evenement, r.resultat, r.objet, r.empreinte_precedente)
                ELSE cloud_ecran_journal_canonique_v2(r.id, r.le, r.compte_id, r.session_id, r.officine_id, r.evenement, r.resultat, r.objet,
                                                      r.motif_code, r.motif_texte, r.empreinte_precedente) END) THEN
            premiere_rupture := r.id;
        END IF;
        v_prec := r.empreinte;
    END LOOP;
END $$;

-- ---- 6. Trace des lectures (E9) ------------------------------------------------
-- Une ligne par page lue ; la même page relue par le même compte dans la minute n'ajoute rien (rafraîchissement). Jamais de texte tapé
-- (recherche, filtre) : l'objet ne porte que le numéro de page ou l'identifiant de la fiche.
CREATE OR REPLACE FUNCTION cloud_ecran_journaliser_lecture(p_compte uuid, p_session bigint, p_officine uuid, p_evenement text, p_objet text) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
BEGIN
    IF p_compte IS NOT NULL AND EXISTS (
            SELECT 1 FROM journal_acces_distant j
            WHERE j.compte_id = p_compte AND j.evenement = p_evenement AND j.le > clock_timestamp() - interval '1 minute'
              AND j.officine_id IS NOT DISTINCT FROM p_officine AND j.objet IS NOT DISTINCT FROM p_objet) THEN
        RETURN;
    END IF;
    PERFORM cloud_ecran_journaliser(p_compte, p_session, p_officine, p_evenement, 'ok', p_objet);
END $$;
COMMENT ON FUNCTION cloud_ecran_journaliser_lecture(uuid, bigint, uuid, text, text) IS 'Script 139 : trace d''une page lue au journal des accès (une par minute au plus pour la même page), sans texte tapé';
REVOKE ALL ON FUNCTION cloud_ecran_journaliser_lecture(uuid, bigint, uuid, text, text) FROM PUBLIC;

-- ---- 7. Lectures tracées : officines légères, confrères, comptes Qarib (mêmes colonnes et même logique qu'avant) ------------------------------------------------
CREATE OR REPLACE FUNCTION cloud_ecran_legere_liste(p_empreinte_jeton text, p_texte text, p_etat text, p_wilaya text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, nom text, agrement text, wilaya_code text, wilaya text, commune text, etat text, titulaire text, services_ouverts bigint, cree_le timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
        v_texte text := nullif(btrim(coalesce(p_texte, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    WITH f AS (
        SELECT o.id, l.nom, o.agrement_numero, l.wilaya_code, w.nom AS wilaya, c.nom AS commune, l.etat, o.cree_le
        FROM officine o JOIN officine_legere l ON l.officine_id = o.id
        JOIN ref_wilaya w ON w.code = l.wilaya_code JOIN ref_commune c ON c.id = l.commune_id
        WHERE o.type = 'legere'
          AND (v_texte IS NULL OR strpos(lower(l.nom), lower(v_texte)) > 0 OR strpos(lower(coalesce(o.agrement_numero, '')), lower(v_texte)) > 0)
          AND (p_etat IS NULL OR l.etat = p_etat)
          AND (p_wilaya IS NULL OR l.wilaya_code = p_wilaya))
    SELECT count(*) OVER (), f.id, f.nom, f.agrement_numero, f.wilaya_code, f.wilaya, f.commune, f.etat,
           (SELECT cd.identifiant FROM compte_officine x JOIN compte_distant cd ON cd.id = x.compte_id
            WHERE x.officine_id = f.id AND x.retire_le IS NULL LIMIT 1),
           (SELECT count(*) FROM legere_service_officine so JOIN legere_service s ON s.service = so.service
            WHERE so.officine_id = f.id AND so.ouvert AND s.ouvert),
           f.cree_le
    FROM f ORDER BY f.nom, f.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, NULL, 'legere_liste_lue', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_legere_fiche(p_empreinte_jeton text, p_officine uuid) RETURNS TABLE(id uuid, nom text, adresse text, telephone text, wilaya_code text, wilaya text, commune_id integer, commune text, agrement text, etat text, etat_motif text, etat_le timestamp with time zone, verifie_le timestamp with time zone, verifie_par text, cree_le timestamp with time zone, modifie_le timestamp with time zone, titulaire_identifiant text, titulaire_nom text, titulaire_email text, titulaire_telephone text, titulaire_actif boolean)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT o.id, l.nom, l.adresse, l.telephone, l.wilaya_code, w.nom, l.commune_id, c.nom, o.agrement_numero, l.etat, l.etat_motif, l.etat_le,
           l.verifie_le, (SELECT e.nom FROM compte_distant e WHERE e.id = l.verifie_par), o.cree_le, l.modifie_le,
           t.identifiant, t.nom,
           CASE WHEN t.email IS NOT NULL THEN left(t.email, 1) || '***' || substr(t.email, strpos(t.email, '@')) END,
           CASE WHEN t.telephone IS NOT NULL THEN '***' || right(t.telephone, 2) END,
           t.actif
    FROM officine o JOIN officine_legere l ON l.officine_id = o.id
    JOIN ref_wilaya w ON w.code = l.wilaya_code JOIN ref_commune c ON c.id = l.commune_id
    LEFT JOIN LATERAL (SELECT cd.* FROM compte_officine x JOIN compte_distant cd ON cd.id = x.compte_id
                       WHERE x.officine_id = o.id AND x.retire_le IS NULL LIMIT 1) t ON true
    WHERE o.id = p_officine AND o.type = 'legere';
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, p_officine, 'legere_fiche_lue', NULL);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_liste(p_empreinte_jeton text, p_texte text, p_etat text, p_formule text, p_wilaya text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, formule text, officine text, agrement text, wilaya_code text, wilaya text, commune text, etat text, recue_le timestamp with time zone, piece boolean)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
        v_texte text := nullif(btrim(coalesce(p_texte, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT count(*) OVER (), d.id, d.formule, d.officine_nom, d.agrement, d.wilaya_code, w.nom, c.nom, d.etat, d.recue_le,
           EXISTS (SELECT 1 FROM demande_piece p WHERE p.demande_id = d.id)
    FROM demande_premiere d LEFT JOIN ref_wilaya w ON w.code = d.wilaya_code LEFT JOIN ref_commune c ON c.id = d.commune_id
    WHERE (v_texte IS NULL OR strpos(lower(d.officine_nom), lower(v_texte)) > 0 OR strpos(lower(d.agrement), lower(v_texte)) > 0)
      AND (p_etat IS NULL OR d.etat = p_etat) AND (p_formule IS NULL OR d.formule = p_formule) AND (p_wilaya IS NULL OR d.wilaya_code = p_wilaya)
    ORDER BY d.recue_le DESC, d.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, NULL, 'legere_demandes_lues', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_legere_passage_liste(p_empreinte_jeton text, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, officine_id uuid, officine text, wilaya_code text, wilaya text, commune text, telephone text, creneau text, message text, demandee_le timestamp with time zone, etat text, traitee_le timestamp with time zone, traitee_par text, motif text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT count(*) OVER (), d.id, d.officine_id, l.nom, l.wilaya_code, w.nom, c.nom, l.telephone, d.creneau, d.message, d.demandee_le, d.etat, d.traitee_le,
           cp.identifiant, d.motif
    FROM legere_passage_demande d JOIN officine_legere l ON l.officine_id = d.officine_id
    LEFT JOIN ref_wilaya w ON w.code = l.wilaya_code LEFT JOIN ref_commune c ON c.id = l.commune_id
    LEFT JOIN compte_distant cp ON cp.id = d.traitee_par
    WHERE p_etat IS NULL OR d.etat = p_etat
    ORDER BY d.demandee_le DESC, d.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, NULL, 'legere_passages_lus', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_confreres(p_empreinte_jeton text, p_officine uuid) RETURNS TABLE(confrere uuid, officine text, wilaya_code text, wilaya text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_confreres');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    SELECT r.equipee, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom
    FROM relation_legere r
    JOIN officine f ON f.id = r.equipee
    LEFT JOIN reseau_officine o ON o.officine_id = r.equipee
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE r.legere = p_officine AND r.etat = 'acceptee'
    ORDER BY coalesce(o.nom, f.libelle), r.equipee
    LIMIT 200;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(t.compte_id, t.session_id, p_officine, 'legere_confreres_lus', NULL);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_relations(p_empreinte_jeton text, p_officine uuid, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, etat text, officine text, wilaya_code text, wilaya text, commune text, telephone text, demandee_le timestamp with time zone, repondue_le timestamp with time zone, retiree_le timestamp with time zone, retiree_par text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_relations');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) OR NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN RETURN; END IF;
    RETURN QUERY
    SELECT count(*) OVER (), r.id, r.etat, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, o.commune, o.telephone,
           r.demandee_le, r.repondue_le, r.retiree_le, r.retiree_par
    FROM relation_legere r
    JOIN officine f ON f.id = r.equipee
    LEFT JOIN reseau_officine o ON o.officine_id = r.equipee
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE r.legere = p_officine AND (p_etat IS NULL OR r.etat = p_etat)
    ORDER BY (r.etat = 'demandee') DESC, r.modifie_le DESC, r.id
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(t.compte_id, t.session_id, p_officine, 'legere_relations_lues', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_echanges(p_empreinte_jeton text, p_officine uuid, p_confrere uuid, p_sens text, p_du date, p_au date, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, echange_le timestamp with time zone, confrere uuid, officine text, wilaya_code text, wilaya text, sens text, demande_numero text, boites bigint, valeur numeric, etat text, conteste_raison text, solde_apres numeric, nature text, mode text, origine text, a_traiter boolean)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_echanges');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    WITH m AS (
        SELECT x.id, x.echange_le AS le, x.confrere, x.sens, x.demande_numero,
               (SELECT coalesce(sum((l ->> 'quantite')::int), 0) FROM jsonb_array_elements(x.lignes) l)::bigint AS boites,
               x.valeur AS montant, x.etat, x.conteste_raison AS raison, 'echange'::text AS nature, NULL::text AS mode, x.origine,
               x.etat = 'annonce' AS a_traiter
        FROM echange_legere x WHERE x.legere = p_officine
        UNION ALL
        SELECT g.id, g.declare_le, g.confrere, g.sens, NULL, NULL, g.montant,
               CASE g.etat WHEN 'confirme' THEN 'valide' WHEN 'conteste' THEN 'contestee' ELSE g.etat END, g.raison, 'reglement', g.mode, g.declare_par,
               g.etat = 'annonce' AND g.declare_par = 'equipee'
        FROM reglement_legere g WHERE g.legere = p_officine
    ), s AS (
        SELECT m.*, sum(CASE WHEN m.etat <> 'valide' THEN 0 WHEN m.sens IN ('donne', 'verse') THEN m.montant ELSE -m.montant END)
                        OVER (PARTITION BY m.confrere ORDER BY m.le, m.id) AS solde
        FROM m
    )
    SELECT count(*) OVER (), s.id, s.le, s.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, s.sens, s.demande_numero, s.boites,
           s.montant, s.etat, s.raison, s.solde, s.nature, s.mode, s.origine, s.a_traiter
    FROM s
    JOIN officine f ON f.id = s.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = s.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE (p_confrere IS NULL OR s.confrere = p_confrere)
      AND (p_sens IS NULL OR (p_sens = 'reglement' AND s.nature = 'reglement') OR (p_sens IN ('donne', 'recu') AND s.nature = 'echange' AND s.sens = p_sens))
      AND (p_du IS NULL OR (s.le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
      AND (p_au IS NULL OR (s.le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
    ORDER BY s.le DESC, s.id DESC
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(t.compte_id, t.session_id, p_officine, 'legere_echanges_lus', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_echange(p_empreinte_jeton text, p_officine uuid, p_echange uuid) RETURNS TABLE(id uuid, echange_le timestamp with time zone, sens text, demande_numero text, lignes jsonb, valeur numeric, etat text, conteste_raison text, legere_nom text, legere_adresse text, legere_commune text, legere_wilaya_code text, legere_wilaya text, legere_telephone text, legere_agrement text, officine text, commune text, wilaya_code text, wilaya text, confrere_telephone text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_echange');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    SELECT e.id, e.echange_le, e.sens, e.demande_numero, e.lignes, e.valeur, e.etat, e.conteste_raison,
           ol.nom, ol.adresse, rc.nom, ol.wilaya_code, wl.nom, ol.telephone, fl.agrement_numero,
           coalesce(o.nom, f.libelle), o.commune, o.wilaya_code, w.nom, o.telephone
    FROM echange_legere e
    JOIN officine fl ON fl.id = e.legere
    JOIN officine_legere ol ON ol.officine_id = e.legere
    LEFT JOIN ref_commune rc ON rc.id = ol.commune_id
    LEFT JOIN ref_wilaya wl ON wl.code = ol.wilaya_code
    JOIN officine f ON f.id = e.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = e.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE e.id = p_echange AND e.legere = p_officine;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(t.compte_id, t.session_id, p_officine, 'legere_echange_lu', 'echange:' || p_echange::text);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_balance(p_empreinte_jeton text, p_officine uuid, p_du date, p_au date, p_page integer, p_taille integer) RETURNS TABLE(total bigint, confrere uuid, officine text, wilaya_code text, wilaya text, donne numeric, recu numeric, contestee numeric, echanges bigint, solde numeric, argent_recu numeric, argent_verse numeric, a_confirmer bigint)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_balance');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    WITH m AS (
        SELECT x.confrere, 'echange'::text AS nature, x.sens, x.valeur AS montant,
               CASE x.etat WHEN 'valide' THEN 'confirme' WHEN 'contestee' THEN 'conteste' ELSE x.etat END AS etat,
               (x.echange_le AT TIME ZONE 'Africa/Algiers')::date AS jour
        FROM echange_legere x WHERE x.legere = p_officine
        UNION ALL
        SELECT g.confrere, 'reglement', g.sens, g.montant, g.etat, (g.declare_le AT TIME ZONE 'Africa/Algiers')::date
        FROM reglement_legere g WHERE g.legere = p_officine
    ), b AS (
        SELECT m.confrere,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'echange' AND m.etat = 'confirme' AND m.sens = 'donne' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS donne,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'echange' AND m.etat = 'confirme' AND m.sens = 'recu' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS recu,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'echange' AND m.etat = 'conteste' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS contestee,
               count(*) FILTER (WHERE m.nature = 'echange' AND m.etat <> 'annule' AND (p_du IS NULL OR m.jour >= p_du)) AS echanges,
               coalesce(sum(CASE WHEN m.etat <> 'confirme' THEN 0
                                 WHEN m.sens IN ('donne', 'verse') THEN m.montant ELSE -m.montant END), 0) AS solde,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'reglement' AND m.etat = 'confirme' AND m.sens = 'recu' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS argent_recu,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'reglement' AND m.etat = 'confirme' AND m.sens = 'verse' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS argent_verse,
               count(*) FILTER (WHERE m.etat = 'annonce') AS a_confirmer
        FROM m WHERE p_au IS NULL OR m.jour <= p_au GROUP BY m.confrere
    )
    SELECT count(*) OVER (), b.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, b.donne, b.recu, b.contestee, b.echanges, b.solde,
           b.argent_recu, b.argent_verse, b.a_confirmer
    FROM b
    JOIN officine f ON f.id = b.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = b.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    ORDER BY abs(b.solde) DESC, coalesce(o.nom, f.libelle), b.confrere
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(t.compte_id, t.session_id, p_officine, 'legere_balance_lue', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demandes(p_empreinte_jeton text, p_officine uuid, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, numero text, officine text, wilaya_code text, wilaya text, commune text, telephone text, employe text, patient_attend boolean, lignes jsonb, etat text, raison text, reponse jsonb, echeance timestamp with time zone, cree_le timestamp with time zone, modifie_le timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_demandes');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) OR NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN RETURN; END IF;
    PERFORM cloud_confrere_expirer();
    RETURN QUERY
    SELECT count(*) OVER (), d.id, d.numero, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, o.commune, o.telephone, d.employe,
           d.patient_attend, d.lignes, d.etat, d.raison, d.reponse, d.echeance, d.cree_le, d.modifie_le
    FROM demande_officine d
    JOIN officine f ON f.id = d.emettrice
    LEFT JOIN reseau_officine o ON o.officine_id = d.emettrice
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE d.destinataire = p_officine AND (p_etat IS NULL OR d.etat = p_etat)
    ORDER BY (d.etat = 'envoyee') DESC, CASE WHEN d.etat = 'envoyee' THEN d.echeance END, d.modifie_le DESC, d.id
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(t.compte_id, t.session_id, p_officine, 'legere_demandes_recues_lues', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demandes_envoyees(p_empreinte_jeton text, p_officine uuid, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, numero text, officine text, wilaya_code text, wilaya text, commune text, telephone text, patient_attend boolean, lignes jsonb, etat text, raison text, reponse jsonb, remise jsonb, echeance timestamp with time zone, cree_le timestamp with time zone, modifie_le timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_demandes_envoyees');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) OR NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN RETURN; END IF;
    PERFORM cloud_confrere_expirer();
    RETURN QUERY
    SELECT count(*) OVER (), d.id, d.numero, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, o.commune, o.telephone,
           d.patient_attend, d.lignes, d.etat, d.raison, d.reponse, d.remise, d.echeance, d.cree_le, d.modifie_le
    FROM demande_officine d
    JOIN officine f ON f.id = d.destinataire
    LEFT JOIN reseau_officine o ON o.officine_id = d.destinataire
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE d.emettrice = p_officine AND (p_etat IS NULL OR d.etat = p_etat)
    ORDER BY (d.etat = 'remise') DESC, d.modifie_le DESC, d.id
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(t.compte_id, t.session_id, p_officine, 'legere_demandes_envoyees_lues', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_membres(p_empreinte_jeton text, p_officine uuid, p_entraide uuid) RETURNS TABLE(officine_id uuid, pharmacie text, wilaya text, entre_le timestamp with time zone, signalements_90j integer, moi boolean)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_titulaire');
    IF NOT v.ouverte OR NOT cloud_reseau_membre(p_officine, p_entraide) THEN RETURN; END IF;
    RETURN QUERY
        SELECT m.officine_id, cloud_entraide_libelle(m.officine_id), o.wilaya_code, m.entre_le,
               (SELECT count(*)::int FROM reseau_signalement s WHERE s.officine_id = m.officine_id AND s.reseau = 'entraide:' || p_entraide
                AND s.cree_le > now() - interval '90 days'),
               m.officine_id = p_officine
        FROM reseau_entraide_membre m LEFT JOIN reseau_officine o ON o.officine_id = m.officine_id
        WHERE m.reseau_id = p_entraide
        ORDER BY m.entre_le;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, p_officine, 'reseau_membres_lus', 'reseau:' || p_entraide::text);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_plaintes(p_empreinte_jeton text, p_officine uuid) RETURNS TABLE(plainte_id bigint, intitule text, sens text, autre_pharmacie text, faits_cites text, texte text, deposee_le timestamp with time zone, resultat text, constats text, plaintes_suspendues_jusqu_au timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY
        SELECT p.id, e.intitule, CASE WHEN p.plaignant = p_officine THEN 'deposee' ELSE 'recue' END,
               CASE WHEN p.plaignant = p_officine THEN cloud_entraide_libelle(p.mis_en_cause) END,
               array_to_string(p.faits_cites, ', '), CASE WHEN p.plaignant = p_officine THEN p.texte END, p.deposee_le, p.resultat,
               CASE WHEN p.plaignant = p_officine THEN
                         CASE p.resultat WHEN 'confirmee' THEN 'faits cités constatés dans les journaux du central'
                                         WHEN 'infirmee' THEN 'faits cités non constatés dans les journaux du central'
                                         ELSE 'aucun fait vérifiable cité (limites, essais de quantités, réciprocité)' END
                    ELSE p.constats END,
               (SELECT s.jusqu_au FROM reseau_plaignant_suspendu s WHERE s.officine_id = p_officine AND s.jusqu_au > now())
        FROM reseau_plainte p JOIN reseau_entraide e ON e.id = p.entraide_id
        WHERE p.plaignant = p_officine OR (p.mis_en_cause = p_officine AND p.resultat = 'confirmee')
        ORDER BY p.deposee_le DESC
        LIMIT 50;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, p_officine, 'reseau_plaintes_lues', NULL);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_signalements(p_empreinte_jeton text, p_officine uuid) RETURNS TABLE(signalement_id bigint, reseau_libelle text, pharmacie text, moi boolean, regle text, faits text, nombre integer, jour date, palier text, suspendu_jusqu_au timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY
        SELECT s.id, cloud_reseau_libelle(s.reseau), cloud_entraide_libelle(s.officine_id), s.officine_id = p_officine, s.regle, s.faits, s.nombre, s.jour,
               s.palier,
               (SELECT max(u.fin) FROM reseau_suspension u WHERE u.officine_id = s.officine_id AND u.reseau = s.reseau AND u.fin > now())
        FROM reseau_signalement s
        WHERE s.cree_le > now() - interval '90 days'
          AND (s.officine_id = p_officine
               OR (s.reseau LIKE 'entraide:%' AND cloud_reseau_membre(p_officine, substr(s.reseau, 10)::uuid)))
        ORDER BY s.cree_le DESC
        LIMIT 100;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, p_officine, 'reseau_signalements_lus', NULL);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_dossiers(p_empreinte_jeton text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, dossier_id bigint, pharmacie text, wilaya text, niveau text, ouvert_le timestamp with time zone, signalements integer, faits text, statut text, decide_le timestamp with time zone, decision_texte text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), d.id, cloud_entraide_libelle(d.officine_id), o.wilaya_code, d.niveau, d.ouvert_le, d.signalements,
               (SELECT string_agg(to_char(s.jour, 'DD/MM') || ' ' || s.regle, ' ; ' ORDER BY s.jour DESC) FROM reseau_signalement s
                WHERE s.officine_id = d.officine_id AND s.reseau = 'defaut:' || d.niveau AND s.cree_le > d.ouvert_le - interval '30 days'),
               d.statut, d.decide_le, d.decision_texte
        FROM reseau_dossier d LEFT JOIN reseau_officine o ON o.officine_id = d.officine_id
        ORDER BY (d.statut = 'ouvert') DESC, d.ouvert_le DESC
        OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, NULL, 'reseau_dossiers_lus', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_fautes(p_empreinte_jeton text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, faute_id bigint, intitule text, demandeur text, vise text, motif_faute text, faits text, deposee_le timestamp with time zone, statut text, decide_le timestamp with time zone, decision_texte text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), f.id, e.intitule, cloud_entraide_libelle(f.demande_officine), cloud_entraide_libelle(f.vise_officine),
               cloud_reseau_faute_motif_libelle(f.motif), f.faits, f.deposee_le, f.statut, f.decide_le, f.decision_texte
        FROM reseau_faute_grave f JOIN reseau_entraide e ON e.id = f.entraide_id
        ORDER BY (f.statut = 'ouverte') DESC, f.deposee_le DESC
        OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, NULL, 'reseau_fautes_lues', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_patient_signalements(p_empreinte_jeton text, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, signalement_id bigint, signale_le timestamp with time zone, officine_nom text, wilaya_code text, wilaya_nom text, motif_signalement text, commentaire_pharmacien text, etat text, decision_le timestamp with time zone, decision_texte text, signalements_infirmes bigint)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000); g patient_reglage_editeur;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    RETURN QUERY
        SELECT count(*) OVER (), s.id, s.signale_le, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, s.motif, s.commentaire, s.etat, s.decision_le, s.decision_texte,
               (SELECT count(*) FROM patient_signalement i WHERE i.officine_id = s.officine_id AND i.etat = 'infirme' AND i.decision_le > now() - make_interval(days => g.infirmes_jours))
        FROM patient_signalement s JOIN officine f ON f.id = s.officine_id LEFT JOIN reseau_officine o ON o.officine_id = s.officine_id LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
        WHERE nullif(p_etat, '') IS NULL OR s.etat = p_etat
        ORDER BY (s.etat = 'ouvert') DESC, s.signale_le DESC, s.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, NULL, 'patient_signalements_lus', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_patient_recours(p_empreinte_jeton text, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, recours_id bigint, depose_le timestamp with time zone, echeance timestamp with time zone, type_sanction text, texte_patient text, etat text, reponse text, decide_le timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), r.id, r.depose_le, r.echeance, s.type, r.texte, r.etat, r.reponse, r.decide_le
        FROM patient_recours r JOIN patient_sanction s ON s.id = r.sanction_id
        WHERE nullif(p_etat, '') IS NULL OR r.etat = p_etat
        ORDER BY (r.etat = 'ouvert') DESC, r.echeance, r.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, NULL, 'patient_recours_lus', 'page:' || v_page);
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_patient_sanctions(p_empreinte_jeton text, p_type text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, sanction_id bigint, type_sanction text, debut timestamp with time zone, fin timestamp with time zone, levee_le timestamp with time zone, recours_etat text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), s.id, s.type, s.debut, s.fin, s.levee_le, r.etat
        FROM patient_sanction s LEFT JOIN patient_recours r ON r.sanction_id = s.id
        WHERE (nullif(p_type, '') IS NULL AND s.type IN ('cloture', 'suspension_signalement', 'blocage_signalement', 'suspension_reservations')) OR s.type = p_type
        ORDER BY (s.levee_le IS NULL AND (s.fin IS NULL OR s.fin > now())) DESC, s.debut DESC, s.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    -- Script 139 (loi 25-11, E9) : une trace par page lue (une par minute au plus pour un rafraîchissement), jamais le texte tapé
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, NULL, 'patient_sanctions_lues', 'page:' || v_page);
END $$;


-- ---- 8. Lecture des journaux : motif affiché, lecture tracée ------------------------------------------------
-- « Mon journal » : le compte lit ses propres lignes ; le motif saisi (par lui) est affiché.
CREATE OR REPLACE FUNCTION cloud_ecran_mon_journal_motif(p_empreinte_jeton text, p_du date, p_au date, p_resultat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id bigint, le timestamp with time zone, evenement text, resultat text, objet text, officine_id uuid, officine text, motif_operation text, motif_saisi text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_resultat text := CASE WHEN p_resultat IN ('ok', 'refus') THEN p_resultat END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_session_ouverte(p_empreinte_jeton);
    -- Trace posée avant la lecture : la page lue la montre, et la relire dans la minute rend le même résultat
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, NULL, 'journal_acces_lu', 'compte:page:' || v_page);
    RETURN QUERY SELECT count(*) OVER (), j.id, j.le, j.evenement, j.resultat, j.objet, j.officine_id, o.libelle,
                        coalesce(m.libelle, 'Avant le carnet des opérations'), j.motif_texte
                 FROM journal_acces_distant j LEFT JOIN officine o ON o.id = j.officine_id
                 LEFT JOIN journal_central_motif m ON m.code = j.motif_code
                 WHERE j.compte_id = v.compte_id
                   AND (p_du IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
                   AND (p_au IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
                   AND (v_resultat IS NULL OR j.resultat = v_resultat)
                 ORDER BY j.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
COMMENT ON FUNCTION cloud_ecran_mon_journal_motif(text, date, date, text, integer, integer) IS 'Script 139 : journal des accès du compte avec le motif (carnet des opérations) ; lecture tracée';
REVOKE ALL ON FUNCTION cloud_ecran_mon_journal_motif(text, date, date, text, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_mon_journal_motif(text, date, date, text, integer, integer) TO pharma_cloud_ecrans;

CREATE OR REPLACE FUNCTION cloud_ecran_mon_journal_filtre(p_empreinte_jeton text, p_du date, p_au date, p_resultat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id bigint, le timestamp with time zone, evenement text, resultat text, objet text, officine_id uuid, officine text)
    LANGUAGE sql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
    -- Script 139 : mêmes colonnes qu'avant, par la lecture tracée
    SELECT m.total, m.id, m.le, m.evenement, m.resultat, m.objet, m.officine_id, m.officine
    FROM cloud_ecran_mon_journal_motif(p_empreinte_jeton, p_du, p_au, p_resultat, p_page, p_taille) m
$$;

-- Journal d'une officine (titulaire) : motif affiché (libellé seulement : le texte saisi par l'éditeur reste dans son propre journal)
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_journal_motif(p_empreinte_jeton text, p_officine uuid, p_du date, p_au date, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id bigint, le timestamp with time zone, acteur text, evenement text, resultat text, objet text, motif_operation text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'journal_acces', 'journal_officine_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    -- Trace posée avant la lecture : la page lue la montre, et la relire dans la minute rend le même résultat
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, p_officine, 'journal_acces_lu', 'officine:page:' || v_page);
    RETURN QUERY SELECT count(*) OVER (), j.id, j.le,
                        CASE WHEN j.objet LIKE 'poste%' THEN 'poste'
                             WHEN j.objet = 'console' OR j.compte_id IS NULL THEN 'console' WHEN j.compte_id = v.compte_id THEN 'vous'
                             WHEN c.role = 'editeur' THEN 'editeur' WHEN c.role = 'titulaire' THEN 'titulaire' ELSE 'console' END,
                        j.evenement, j.resultat, j.objet, coalesce(m.libelle, 'Avant le carnet des opérations')
                 FROM journal_acces_distant j LEFT JOIN compte_distant c ON c.id = j.compte_id
                 LEFT JOIN journal_central_motif m ON m.code = j.motif_code
                 WHERE j.officine_id = p_officine
                   AND (p_du IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
                   AND (p_au IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
                 ORDER BY j.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
COMMENT ON FUNCTION cloud_ecran_titulaire_journal_motif(text, uuid, date, date, integer, integer) IS 'Script 139 : journal des accès d''une officine avec le motif (droit journal_acces) ; lecture tracée';
REVOKE ALL ON FUNCTION cloud_ecran_titulaire_journal_motif(text, uuid, date, date, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_journal_motif(text, uuid, date, date, integer, integer) TO pharma_cloud_ecrans;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_journal_filtre(p_empreinte_jeton text, p_officine uuid, p_du date, p_au date, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id bigint, le timestamp with time zone, acteur text, evenement text, resultat text, objet text)
    LANGUAGE sql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
    -- Script 139 : mêmes colonnes qu'avant, par la lecture tracée
    SELECT m.total, m.id, m.le, m.acteur, m.evenement, m.resultat, m.objet
    FROM cloud_ecran_titulaire_journal_motif(p_empreinte_jeton, p_officine, p_du, p_au, p_page, p_taille) m
$$;

-- Journal de sécurité d'une officine (rubrique de la fiche, éditeur) : motif affiché
CREATE OR REPLACE FUNCTION cloud_ecran_journal_securite_motif(p_empreinte_jeton text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id bigint, le timestamp with time zone, evenement text, certificat_courte text, detail text, motif_operation text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_officine_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT count(*) OVER (), j.id, j.le, j.evenement, left(j.certificat_empreinte, 12), j.detail,
                        coalesce(m.libelle, 'Avant le carnet des opérations')
                 FROM journal_securite j LEFT JOIN journal_central_motif m ON m.code = j.motif_code
                 WHERE j.officine_id = v.officine_id ORDER BY j.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    PERFORM cloud_ecran_journaliser_lecture(v.compte_id, v.session_id, v.officine_id, 'journal_securite_lu', 'page:' || v_page);
END $$;
COMMENT ON FUNCTION cloud_ecran_journal_securite_motif(text, integer, integer) IS 'Script 139 : journal de sécurité de l''officine ouverte avec le motif ; lecture tracée';
REVOKE ALL ON FUNCTION cloud_ecran_journal_securite_motif(text, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_journal_securite_motif(text, integer, integer) TO pharma_cloud_ecrans;

CREATE OR REPLACE FUNCTION cloud_ecran_journal_securite(p_empreinte_jeton text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id bigint, le timestamp with time zone, evenement text, certificat_courte text, detail text)
    LANGUAGE sql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
    -- Script 139 : mêmes colonnes qu'avant, par la lecture tracée
    SELECT m.total, m.id, m.le, m.evenement, m.certificat_courte, m.detail FROM cloud_ecran_journal_securite_motif(p_empreinte_jeton, p_page, p_taille) m
$$;
