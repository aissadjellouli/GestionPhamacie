-- =====================================================================
-- 215 -- Tracodex Qarib : le stock réservé pour une ordonnance est RETIRÉ DE LA VENTE jusqu'au retrait ou à l'annulation
--   (décisions du titulaire du 2026-12-05 : « go stock jugement », choix A, B, C).
--   * Table patient_stock_reserve : copie locale, PAR PRODUIT (choix A : le lot est choisi au retrait, premier à expirer), des quantités
--     mises de côté pour une ordonnance Qarib. Créée au jugement conforme (clé : dossier + produit), reliée à la réservation du serveur
--     central (reservation_id) dès que celui-ci la donne ; date limite de retrait (expire_le).
--   * États : « active » (retirée de la vente), « retiree » (encaissée à la caisse, dans la transaction de la vente), « annulee »
--     (« le patient n'est pas venu », ou réservation refusée par le central). Une réservation dont la date limite est passée ne compte plus
--     (choix B : libérée d'elle-même, sans action). Un retour de la vente du retrait remet le stock sans rouvrir la réservation (choix C).
--   * qarib_quantite_reservee(produit) : quantité active non échue ; qarib_stock_libre(produit) : stock vendable (lots ni périmés ni
--     bloqués, même calcul que la recherche) moins cette quantité. La caisse refuse une vente qui rendrait le stock libre négatif.
--   * Jamais synchronisée (classée « jamais ») : propre à l'officine, rebâtie depuis le central.
--   Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/215_qarib_stock_reserve_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 214.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.patient_retrait_local') IS NULL OR to_regclass('public.sync_table') IS NULL THEN
        RAISE EXCEPTION 'Tables Tracodex Qarib absentes : passer 212_ordonnances_patients_reception_locale.sql avant 215. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS patient_stock_reserve (
    id              bigint      GENERATED ALWAYS AS IDENTITY,
    dossier_id      text        NOT NULL,
    reservation_id  text,
    produit_id      bigint      NOT NULL,
    quantite        integer     NOT NULL,
    expire_le       timestamptz NOT NULL,
    etat            text        NOT NULL DEFAULT 'active',
    cree_le         timestamptz NOT NULL DEFAULT now(),
    maj_le          timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT patient_stock_reserve_pkey PRIMARY KEY (id),
    CONSTRAINT uq_patient_stock_reserve_dossier_produit UNIQUE (dossier_id, produit_id),
    CONSTRAINT ck_patient_stock_reserve_dossier CHECK (dossier_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_patient_stock_reserve_reservation CHECK (reservation_id IS NULL OR reservation_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_patient_stock_reserve_quantite CHECK (quantite > 0 AND quantite <= 1000),
    CONSTRAINT ck_patient_stock_reserve_etat CHECK (etat IN ('active', 'retiree', 'annulee')),
    CONSTRAINT fk_patient_stock_reserve_produit FOREIGN KEY (produit_id) REFERENCES produit (id)
);
CREATE INDEX IF NOT EXISTS ix_patient_stock_reserve_produit_actif ON patient_stock_reserve (produit_id) WHERE etat = 'active';
CREATE INDEX IF NOT EXISTS ix_patient_stock_reserve_reservation ON patient_stock_reserve (reservation_id) WHERE reservation_id IS NOT NULL;
COMMENT ON TABLE patient_stock_reserve IS 'Tracodex Qarib (script 215) : quantités mises de côté pour une ordonnance, retirées de la vente jusqu''au retrait, à l''annulation ou à la date limite ; par produit ; jamais synchronisée';

-- Quantité réservée active et non échue d'un produit
CREATE OR REPLACE FUNCTION qarib_quantite_reservee(p_produit bigint) RETURNS integer
    LANGUAGE sql STABLE AS $f$
    SELECT COALESCE(sum(quantite), 0)::integer FROM patient_stock_reserve
    WHERE produit_id = p_produit AND etat = 'active' AND expire_le > now()
$f$;
COMMENT ON FUNCTION qarib_quantite_reservee(bigint) IS 'Tracodex Qarib (script 215) : quantité mise de côté (active, non échue) d''un produit';

-- Stock libre : stock vendable (lots ni périmés ni bloqués) moins la quantité réservée ; peut être négatif (la caisse le refuse alors)
CREATE OR REPLACE FUNCTION qarib_stock_libre(p_produit bigint) RETURNS integer
    LANGUAGE sql STABLE AS $f$
    SELECT (COALESCE((SELECT sum(l.quantite_disponible) FROM lot l
                      WHERE l.produit_id = p_produit AND l.date_peremption > current_date AND NOT l.bloque), 0)
            - qarib_quantite_reservee(p_produit))::integer
$f$;
COMMENT ON FUNCTION qarib_stock_libre(bigint) IS 'Tracodex Qarib (script 215) : stock vendable moins la quantité réservée pour des ordonnances';

INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('patient_stock_reserve', 'jamais', '{}', '{}', false, 'Tracodex Qarib : stock mis de côté pour une ordonnance, propre à l''officine, script 215')
ON CONFLICT (nom_table) DO NOTHING;
