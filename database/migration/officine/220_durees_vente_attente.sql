-- =====================================================================
-- 220 -- Durées de service à la caisse (demande du titulaire du 2026-12-07)
--   * vente_duree : une ligne par vente encaissée dont la caisse a noté l'heure du premier produit ou qui a été mise en attente :
--     début de la vente (premier produit ajouté au panier), durée cumulée passée en attente, nombre de mises en attente et dernier motif
--     de mise en attente (code de la liste « attente », texte de « Autre »). La durée totale (avec attente) est l'écart entre le début et
--     l'encaissement (vente.date_vente) ; la durée sans attente est ce total moins l'attente.
--     Table à part, et non des colonnes de « vente » : elle reste dans l'officine (classée « jamais » pour la synchronisation), la table des
--     ventes recopiée au serveur central n'est pas modifiée.
--   * panier_attente : cumul des attentes d'une vente mise en attente plusieurs fois (attente_secondes), début de l'attente en cours
--     (attente_depuis, vide pendant une reprise) et nombre de mises en attente (mises_en_attente). Ces valeurs sont recopiées dans vente_duree
--     à l'encaissement, dans la transaction qui supprime la vente en attente.
--   Ventes en attente déjà présentes : attente comptée depuis leur mise en attente (cree_le), jusqu'à leur reprise si elles sont reprises.
--   Aucune vente existante n'est modifiée ; les ventes déjà encaissées n'ont pas de durée.
--   Retour : retour/220_durees_vente_attente_retour.sql. Idempotent et rejouable. A exécuter après 219.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.panier_attente') IS NULL OR to_regclass('public.vente') IS NULL OR to_regclass('public.sync_table') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns
                      WHERE table_schema = 'public' AND table_name = 'panier_attente' AND column_name = 'reprise_depuis')
       OR NOT EXISTS (SELECT 1 FROM permission WHERE code = 'patients.historique') THEN
        RAISE EXCEPTION 'Passer 219_droit_historique_patient.sql avant 220. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- Ventes en attente : cumul des attentes. Les valeurs de départ ne sont posées qu'à la création des colonnes (rejeu sans effet).
-- ---------------------------------------------------------------------
DO $attente$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = 'public' AND table_name = 'panier_attente' AND column_name = 'attente_secondes') THEN
        ALTER TABLE panier_attente ADD COLUMN attente_secondes integer NOT NULL DEFAULT 0;
        ALTER TABLE panier_attente ADD COLUMN attente_depuis timestamptz DEFAULT now();
        ALTER TABLE panier_attente ADD COLUMN mises_en_attente integer NOT NULL DEFAULT 1;
        -- En attente : l'attente court depuis la mise en attente. Reprise en cours : attente close à la reprise.
        UPDATE panier_attente
        SET attente_depuis = CASE WHEN reprise_poste IS NULL THEN cree_le END,
            attente_secondes = CASE WHEN reprise_poste IS NULL THEN 0
                                    ELSE GREATEST(0, EXTRACT(EPOCH FROM COALESCE(reprise_depuis, now()) - cree_le))::integer END;
    END IF;
END $attente$;

DO $contraintes$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_panier_attente_attente_secondes') THEN
        ALTER TABLE panier_attente ADD CONSTRAINT ck_panier_attente_attente_secondes CHECK (attente_secondes >= 0);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_panier_attente_mises_en_attente') THEN
        ALTER TABLE panier_attente ADD CONSTRAINT ck_panier_attente_mises_en_attente CHECK (mises_en_attente >= 1);
    END IF;
END $contraintes$;

COMMENT ON COLUMN panier_attente.attente_secondes IS 'Script 220 : secondes passées en attente lors des mises en attente précédentes (closes à chaque reprise)';
COMMENT ON COLUMN panier_attente.attente_depuis IS 'Script 220 : début de l''attente en cours ; vide pendant une reprise';
COMMENT ON COLUMN panier_attente.mises_en_attente IS 'Script 220 : nombre de mises en attente de cette vente (1 à la première)';

-- ---------------------------------------------------------------------
-- Durées d'une vente encaissée
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS vente_duree (
    vente_id            bigint      NOT NULL,
    debut_le            timestamptz,
    attente_secondes    integer     NOT NULL DEFAULT 0,
    mises_en_attente    integer     NOT NULL DEFAULT 0,
    attente_motif_code  text,
    attente_motif_texte text,
    cree_le             timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT vente_duree_pkey PRIMARY KEY (vente_id),
    CONSTRAINT fk_vente_duree_vente FOREIGN KEY (vente_id) REFERENCES vente (id) ON DELETE CASCADE,
    CONSTRAINT ck_vente_duree_attente CHECK (attente_secondes >= 0 AND mises_en_attente >= 0),
    CONSTRAINT ck_vente_duree_motif_code CHECK (attente_motif_code IS NULL OR attente_motif_code ~ '^[a-z0-9_]{1,40}$'),
    CONSTRAINT ck_vente_duree_motif_texte CHECK (attente_motif_texte IS NULL OR char_length(btrim(attente_motif_texte)) BETWEEN 1 AND 200),
    CONSTRAINT ck_vente_duree_sans_attente CHECK (mises_en_attente > 0 OR (attente_secondes = 0 AND attente_motif_code IS NULL AND attente_motif_texte IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_vente_duree_motif ON vente_duree (attente_motif_code) WHERE attente_motif_code IS NOT NULL;

COMMENT ON TABLE vente_duree IS 'Script 220 : durées de service d''une vente encaissée (début, attente cumulée, motif de mise en attente) ; reste dans l''officine, jamais synchronisée';
COMMENT ON COLUMN vente_duree.debut_le IS 'Heure du premier produit ajouté au panier, donnée par le poste et bornée par le serveur ; vide si inconnue';
COMMENT ON COLUMN vente_duree.attente_secondes IS 'Secondes passées en attente, toutes mises en attente confondues ; 0 si la vente n''a jamais été mise en attente';
COMMENT ON COLUMN vente_duree.mises_en_attente IS 'Nombre de mises en attente de la vente avant son encaissement';
COMMENT ON COLUMN vente_duree.attente_motif_code IS 'Dernier motif de mise en attente (motif_reglable, liste « attente ») ; le libellé est lu au moment du rapport';
COMMENT ON COLUMN vente_duree.attente_motif_texte IS 'Texte du motif « Autre » de la dernière mise en attente';

INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('vente_duree', 'jamais', '{vente_id}', '{}', '{}', false, 'Durées de service à la caisse et motifs de mise en attente : restent dans l''officine, script 220')
ON CONFLICT (nom_table) DO NOTHING;
