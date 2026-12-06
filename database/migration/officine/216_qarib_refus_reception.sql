-- =====================================================================
-- 216 -- Tracodex Qarib : refus d'une ordonnance à la réception, sans ouvrir la photo (décision du titulaire du 2026-12-05, « go C », lot C2)
--   * patient_refus_reception_locale : chaque refus (dossier, employé, poste, motif de la liste fermée, commentaire obligatoire pour « autre »,
--     date) ; suivi du vendeur et alerte au titulaire. Jamais synchronisée (classée « jamais ») ; ni photo ni donnée de santé.
--   * parametre_caisse.seuil_refus_qarib_jour (2) et seuil_refus_qarib_semaine (5) : alerte au titulaire au-delà de ce nombre de refus par
--     employé, sur le jour ou sur 7 jours glissants (0 : pas d'alerte), réglés dans Administration › Caisse comme le seuil d'annulations.
--   Aucune donnée existante modifiée. Retour : retour/216_qarib_refus_reception_retour.sql. Idempotent et rejouable. A exécuter après 215.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.patient_stock_reserve') IS NULL OR to_regclass('public.parametre_caisse') IS NULL THEN
        RAISE EXCEPTION 'Passer 215_qarib_stock_reserve.sql avant 216. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS patient_refus_reception_locale (
    id              bigint      GENERATED ALWAYS AS IDENTITY,
    dossier_id      text        NOT NULL,
    utilisateur_id  bigint      NOT NULL,
    poste           text,
    motif           text        NOT NULL,
    commentaire     text,
    refuse_le       timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT patient_refus_reception_locale_pkey PRIMARY KEY (id),
    CONSTRAINT ck_patient_refus_reception_locale_dossier CHECK (dossier_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_patient_refus_reception_locale_motif CHECK (motif IN ('pas_de_pharmacien', 'fermeture', 'surcharge', 'autre')),
    CONSTRAINT ck_patient_refus_reception_locale_commentaire CHECK (
        (motif <> 'autre' OR (commentaire IS NOT NULL AND char_length(btrim(commentaire)) BETWEEN 3 AND 300))
        AND (commentaire IS NULL OR (char_length(commentaire) <= 300 AND commentaire !~ '[<>[:cntrl:]]'))),
    CONSTRAINT ck_patient_refus_reception_locale_poste CHECK (poste IS NULL OR char_length(poste) BETWEEN 1 AND 64),
    CONSTRAINT fk_patient_refus_reception_locale_utilisateur FOREIGN KEY (utilisateur_id) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_patient_refus_reception_locale_utilisateur ON patient_refus_reception_locale (utilisateur_id, refuse_le);
COMMENT ON TABLE patient_refus_reception_locale IS 'Tracodex Qarib (script 216) : ordonnances déclinées à la réception sans ouvrir la photo (motif, commentaire pour « autre ») ; suivi du vendeur ; jamais synchronisée';

ALTER TABLE parametre_caisse ADD COLUMN IF NOT EXISTS seuil_refus_qarib_jour int NOT NULL DEFAULT 2;
ALTER TABLE parametre_caisse ADD COLUMN IF NOT EXISTS seuil_refus_qarib_semaine int NOT NULL DEFAULT 5;
DO $contraintes$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_seuil_refus_qarib_jour') THEN
        ALTER TABLE parametre_caisse ADD CONSTRAINT ck_seuil_refus_qarib_jour CHECK (seuil_refus_qarib_jour BETWEEN 0 AND 50);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_seuil_refus_qarib_semaine') THEN
        ALTER TABLE parametre_caisse ADD CONSTRAINT ck_seuil_refus_qarib_semaine CHECK (seuil_refus_qarib_semaine BETWEEN 0 AND 200);
    END IF;
END $contraintes$;
COMMENT ON COLUMN parametre_caisse.seuil_refus_qarib_jour IS 'Alerte au titulaire au-delà de ce nombre d''ordonnances Qarib déclinées par un employé dans la journée (0 : pas d''alerte), script 216';
COMMENT ON COLUMN parametre_caisse.seuil_refus_qarib_semaine IS 'Alerte au titulaire au-delà de ce nombre d''ordonnances Qarib déclinées par un employé sur 7 jours glissants (0 : pas d''alerte), script 216';

INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('patient_refus_reception_locale', 'jamais', '{}', '{}', false, 'Tracodex Qarib : ordonnances déclinées à la réception, suivi du vendeur, script 216')
ON CONFLICT (nom_table) DO NOTHING;
