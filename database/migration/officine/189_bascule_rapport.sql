-- =====================================================================
-- 189 -- Rapport de bascule : produit à chaque promotion du 2e serveur (décision du titulaire, 2026-11-29)
--   Une ligne par promotion (une par décision de bascule_decision, script 166), AJOUT SEUL, jamais envoyée au serveur central :
--   heure de la panne et de la promotion, cas déclencheur (1 : serveur 1 injoignable ; 2 : serveur 1 mis hors jeu), postes qui ont signalé
--   la panne (dont signalements authentifiés), dernière donnée et dernière vente reçues, écart avec le serveur 1 s'il est connu, numéros
--   sautés (du 1er au dernier n° sauté, par compteur), et ce qu'il reste à faire. Noms de postes et numéros seulement : aucune donnée de patient.
--   Le cas 3 (relais de quelques postes) n'est pas une promotion : il ne produit aucun rapport.
--   * bascule_rapport (ajout seul) ;
--   * bascule_rapport_creer(décision, postes connus, signalants, authentifiés) : construit et inscrit le rapport ; appelée par l'API au
--     redémarrage en principal, APRÈS le saut des compteurs (scripts 164 et 187) ; rejouable : un seul rapport par décision ;
--   * classement sync_table « jamais ».
--   Les ventes interrompues renvoyées par les postes arrivent après la promotion : le serveur ne les distingue pas des autres ventes, elles
--   sont donc listées dans « à faire » (vérification à la caisse), pas comptées.
--   Retour arrière : database/migration/officine/retour/189_bascule_rapport_retour.sql (refusé s'il existe un rapport : trace à conserver).
-- Idempotent et rejouable sur une base plus récente. A exécuter après 187_bascule_saut_sequences.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

CREATE TABLE IF NOT EXISTS bascule_rapport (
    id                        bigint       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    decision_id               bigint       NOT NULL REFERENCES bascule_decision (id),
    cas                       varchar(30)  NOT NULL,
    panne_le                  timestamptz,
    promu_le                  timestamptz  NOT NULL,
    timeline_avant            int,
    timeline_apres            int,
    postes_connus             int          NOT NULL CHECK (postes_connus >= 0),
    postes_signalants         int          NOT NULL CHECK (postes_signalants >= 0),
    signalements_authentifies int          NOT NULL CHECK (signalements_authentifies >= 0),
    derniere_donnee_recue     timestamptz,
    ecart_secondes            int          CHECK (ecart_secondes IS NULL OR ecart_secondes >= 0),
    derniere_vente_numero     varchar(30),
    derniere_vente_le         timestamptz,
    sauts                     jsonb        NOT NULL DEFAULT '[]'::jsonb,
    a_faire                   jsonb        NOT NULL DEFAULT '[]'::jsonb,
    cree_le                   timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT ux_bascule_rapport_decision UNIQUE (decision_id),
    CONSTRAINT ck_bascule_rapport_cas CHECK (cas::text = ANY (ARRAY['promotion'::text, 'retrait_promotion'::text]))
);
CREATE INDEX IF NOT EXISTS ix_bascule_rapport_promu_le ON bascule_rapport (promu_le DESC);
COMMENT ON TABLE bascule_rapport IS 'Rapport de bascule : une ligne par promotion du 2e serveur (panne, promotion, cas, postes signalants, dernière donnée et vente reçues, numéros sautés, à faire) ; ajout seul ; jamais envoyée au central (script 189).';

DROP TRIGGER IF EXISTS trg_bascule_rapport_ajout_seul ON bascule_rapport;
CREATE TRIGGER trg_bascule_rapport_ajout_seul BEFORE UPDATE OR DELETE ON bascule_rapport FOR EACH ROW EXECUTE FUNCTION integrite_ajout_seul_restauration();
DROP TRIGGER IF EXISTS trg_bascule_rapport_non_vidable ON bascule_rapport;
CREATE TRIGGER trg_bascule_rapport_non_vidable BEFORE TRUNCATE ON bascule_rapport FOR EACH STATEMENT EXECUTE FUNCTION integrite_ajout_seul_restauration();

INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, colonnes_texte, porteur, motif) VALUES
    ('bascule_rapport', 'jamais', '{id}', '{}', '{}', '{}', false, 'Rapports de bascule du 2e serveur (une ligne par promotion), script 189')
ON CONFLICT (nom_table) DO NOTHING;

-- Construit et inscrit le rapport d'une décision ; renvoie l'identifiant du rapport (null si la décision n'existe pas ou a déjà son rapport).
-- Lecture des rapports de postes et des sondes de bascule_decision (noms de clés en camelCase, écrits par l'API).
CREATE OR REPLACE FUNCTION bascule_rapport_creer(p_decision bigint, p_connus int, p_signalants int, p_authentifies int)
RETURNS bigint
LANGUAGE plpgsql AS $$
DECLARE
    d            bascule_decision%ROWTYPE;
    v_panne      timestamptz;
    v_ecart      int;
    v_vente      record;
    v_timeline   int;
    v_sauts      jsonb;
    v_a_faire    jsonb;
    v_id         bigint;
BEGIN
    IF pg_is_in_recovery() THEN
        RAISE EXCEPTION 'Rapport de bascule refusé : la base est en lecture seule' USING ERRCODE = 'read_only_sql_transaction';
    END IF;
    SELECT * INTO d FROM bascule_decision WHERE id = p_decision;
    IF NOT FOUND OR EXISTS (SELECT 1 FROM bascule_rapport WHERE decision_id = p_decision) THEN
        RETURN NULL;
    END IF;

    -- Heure de la panne : le plus ancien constat parmi les postes (début de la perte du serveur 1) et les sondes (base ou API muette)
    SELECT min(x.t) INTO v_panne FROM (
        SELECT NULLIF(r ->> 'perteDepuisUtc', '')::timestamptz AS t FROM jsonb_array_elements(d.rapports) r
        UNION ALL SELECT NULLIF(d.sondes ->> 'baseMuetteDepuisUtc', '')::timestamptz
        UNION ALL SELECT NULLIF(d.sondes ->> 'apiMuetteDepuisUtc', '')::timestamptz
    ) x WHERE x.t IS NOT NULL;
    IF v_panne IS NOT NULL AND d.derniere_donnee_recue IS NOT NULL THEN
        v_ecart := GREATEST(0, floor(extract(epoch FROM (v_panne - d.derniere_donnee_recue)))::int);
    END IF;

    SELECT v.numero, v.date_vente INTO v_vente FROM vente v ORDER BY v.id DESC LIMIT 1;

    -- Sauts de cette promotion (écrits au démarrage par bascule_saut_promotion) : du 1er au dernier n° sauté, par compteur
    v_timeline := COALESCE(d.timeline_apres, (SELECT max(b.timeline) FROM bascule_promotion b WHERE b.saut));
    SELECT COALESCE(jsonb_agg(jsonb_build_object('compteur', s.compteur, 'detail', s.detail, 'du', s.ancienne + 1, 'au', s.nouvelle) ORDER BY s.id), '[]'::jsonb)
      INTO v_sauts
      FROM bascule_saut s JOIN bascule_promotion p ON p.id = s.promotion_id WHERE p.saut AND p.timeline = v_timeline;

    v_a_faire := jsonb_build_array(
        'Ne pas redémarrer l''ancien serveur 1 tant que la procédure de retour (F4) n''est pas faite : l''isoler (arrêter ses services ou débrancher son câble).',
        'Remettre en état l''ancien serveur 1, puis le remettre en 2e serveur (copie) par la procédure de retour F4.',
        'Vérifier la caisse du jour : ventes enregistrées depuis la promotion, ventes interrompues par la panne et renvoyées par les postes (une seule fois chacune), écart à la clôture.')
        || CASE WHEN d.cas = 'promotion'
                THEN jsonb_build_array('Le serveur 1 ne répondait plus : ce qu''il a pu écrire après la dernière donnée reçue n''est pas dans ce serveur, à reprendre (ventes, réceptions, saisies de la période de la panne).')
                ELSE jsonb_build_array('Le serveur 1 a été mis hors jeu à la demande du 2e serveur : l''écart « retrait » reste gardé ; ne le lever qu''après la procédure F4.') END
        || jsonb_build_array(
            'Faire les étapes restantes de la bascule manuelle F3 : dernière copie de la GED si l''ancien serveur est joignable, arrêt de la copie de la GED sur ce serveur, contrôle de l''écran « 2e serveur ».',
            'Reposer les réglages de réplication synchrone sur ce nouveau principal (ils ne suivent pas la réplication).',
            'Synchronisation avec le serveur central : vérifier l''état, nouvelle époque si demandée.',
            'Mon offre : vérifier que ce serveur est déclaré dans le code de l''offre (sinon délai de grâce de 15 jours).');

    INSERT INTO bascule_rapport (decision_id, cas, panne_le, promu_le, timeline_avant, timeline_apres, postes_connus, postes_signalants, signalements_authentifies,
                                 derniere_donnee_recue, ecart_secondes, derniere_vente_numero, derniere_vente_le, sauts, a_faire)
    VALUES (d.id, d.cas, v_panne, d.decidee_le, d.timeline_avant, d.timeline_apres, GREATEST(p_connus, 0), GREATEST(p_signalants, 0), GREATEST(p_authentifies, 0),
            d.derniere_donnee_recue, v_ecart, v_vente.numero, v_vente.date_vente, v_sauts, v_a_faire)
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;
COMMENT ON FUNCTION bascule_rapport_creer(bigint, int, int, int) IS 'Construit et inscrit le rapport de bascule d''une décision (un seul par décision), après le saut des compteurs (script 189).';
