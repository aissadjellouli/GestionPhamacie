-- =====================================================================
-- 209 -- Tracodex Qarib, chantier « Diffusion » : dernière diffusion reçue du serveur central, gardée au poste
--   (« go » du titulaire du 2026-12-01 : affiche QR et QR sur le ticket de caisse, option réglable dans l'admin central).
--   Le serveur central (script central 084) tient l'adresse publique officielle de Qarib, l'option « QR sur les tickets de caisse » (coupée par
--   défaut) et les textes sous le QR ; il les rend avec l'état de publication de l'officine (route d'état existante), avec, SI l'officine est
--   publiée, son identifiant public. Le serveur de l'officine GARDE la dernière valeur reçue pour imprimer le ticket et l'affiche même si le
--   central est injoignable.
--   * vitrine_diffusion_locale (UNE ligne, id = 1, créée à la première réception) : adresse officielle (https, sans barre finale), option
--     des tickets, textes fr et ar (3 à 80 caractères, une ligne), interrupteur de l'éditeur ouvert ou non, officine publiée ou non,
--     identifiant public (12 caractères a-z, 2-7, seulement si publiée), heure de réception.
--   * Classée « jamais » dans sync_table : propre au poste, ne part jamais au central (le central en est la source).
--   Aucune ligne créée par ce script ; aucune donnée existante modifiée. Retour : retour/209_vitrine_diffusion_locale_retour.sql.
--   Idempotent et rejouable sur une base plus récente. A exécuter après 208_referentiel_commune_1384_espace.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.sync_table') IS NULL THEN
        RAISE EXCEPTION 'Synchronisation absente (scripts 128 et suivants) : passer toute la suite avant 209. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS vitrine_diffusion_locale (
    id                  integer     NOT NULL DEFAULT 1,
    adresse_officielle  text,
    qr_ticket           boolean     NOT NULL DEFAULT false,
    texte_fr            text        NOT NULL,
    texte_ar            text        NOT NULL,
    service_ouvert      boolean     NOT NULL DEFAULT false,
    publiee             boolean     NOT NULL DEFAULT false,
    id_public           text,
    recu_le             timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT vitrine_diffusion_locale_pkey PRIMARY KEY (id),
    CONSTRAINT ck_vitrine_diffusion_locale_id CHECK (id = 1),
    CONSTRAINT ck_vitrine_diffusion_locale_adresse CHECK (adresse_officielle IS NULL OR (char_length(adresse_officielle) BETWEEN 8 AND 200 AND adresse_officielle ~ '^https://[^[:space:][:cntrl:]<>"?#]+$')),
    CONSTRAINT ck_vitrine_diffusion_locale_texte_fr CHECK (char_length(texte_fr) BETWEEN 3 AND 80 AND texte_fr !~ '[<>[:cntrl:]]'),
    CONSTRAINT ck_vitrine_diffusion_locale_texte_ar CHECK (char_length(texte_ar) BETWEEN 3 AND 80 AND texte_ar !~ '[<>[:cntrl:]]'),
    CONSTRAINT ck_vitrine_diffusion_locale_id_public CHECK (id_public IS NULL OR (publiee AND id_public ~ '^[a-z2-7]{12}$')),
    CONSTRAINT ck_vitrine_diffusion_locale_qr CHECK (NOT qr_ticket OR adresse_officielle IS NOT NULL)
);
COMMENT ON TABLE vitrine_diffusion_locale IS 'Tracodex Qarib (script 209) : dernière diffusion reçue du serveur central (adresse publique officielle, option « QR sur les tickets de caisse », textes fr et ar, interrupteur, officine publiée, identifiant public) ; une ligne ; ne part jamais au central.';
COMMENT ON COLUMN vitrine_diffusion_locale.id_public IS 'Identifiant public de l''officine sur Qarib : renseigné seulement si l''officine est publiée (QR de la fiche sur le ticket et l''affiche)';
COMMENT ON COLUMN vitrine_diffusion_locale.recu_le IS 'Heure de la dernière lecture réussie au serveur central';

INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('vitrine_diffusion_locale', 'jamais', '{}', '{}', false, 'Tracodex Qarib : dernière diffusion reçue du serveur central (adresse officielle, option QR des tickets), script 209')
ON CONFLICT (nom_table) DO NOTHING;
UPDATE sync_table SET cle_colonnes = '{id}' WHERE nom_table = 'vitrine_diffusion_locale' AND cle_colonnes IS DISTINCT FROM '{id}';
