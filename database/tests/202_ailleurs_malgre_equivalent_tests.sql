-- =====================================================================
-- Tests du script 202 (recherche ailleurs malgré un équivalent en stock) et de son retour arrière, en transaction ANNULÉE, depuis la
-- racine du dépôt, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/202_ailleurs_malgre_equivalent_tests.sql
-- =====================================================================
BEGIN;
SELECT set_config('pharma.reglage_central', 'on', true);

-- Aller, retour, retour, aller, aller
\ir ../migration/202_ailleurs_malgre_equivalent.sql
\ir ../migration/retour/202_ailleurs_malgre_equivalent_retour.sql
\ir ../migration/retour/202_ailleurs_malgre_equivalent_retour.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM motif_reglable WHERE liste = 'reseau_malgre_equivalent'), 'retour : motifs retirés';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_motif_reglable_liste') !~ 'reseau_malgre_equivalent', 'retour : liste retirée';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_alerte_surveillance_type') NOT LIKE '%ailleurs_malgre_equivalent%', 'retour : type retiré';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_alerte_surveillance_type') LIKE '%''reception_abandonnee''::text%', 'retour : écriture ARRAY gardée (gardes des anciens scripts)';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_motif_reglable_liste') ~ '[''{,]rejet_chifa[''},]', 'retour : autres listes gardées';
    ASSERT NOT EXISTS (SELECT 1 FROM role_permission WHERE permission_code = 'caisse.chercher_malgre_equivalent'), 'retour : droit retiré des rôles';
END $$;
\ir ../migration/202_ailleurs_malgre_equivalent.sql
\ir ../migration/202_ailleurs_malgre_equivalent.sql

DO $$
DECLARE def text;
BEGIN
    -- Liste et motifs de départ
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_motif_reglable_liste') ~ '[''{,]reseau_malgre_equivalent[''},]', 'liste admise';
    ASSERT (SELECT count(*) FROM motif_reglable WHERE liste = 'reseau_malgre_equivalent') = 5, 'cinq motifs de départ, une seule fois';
    ASSERT (SELECT systeme FROM motif_reglable WHERE liste = 'reseau_malgre_equivalent' AND code = 'autre'), '« Autre » indispensable';
    -- Droit : titulaire et pharmacien assistant seulement
    ASSERT (SELECT sensible FROM permission WHERE code = 'caisse.chercher_malgre_equivalent'), 'droit sensible';
    ASSERT (SELECT array_agg(r.code ORDER BY r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'caisse.chercher_malgre_equivalent') = ARRAY['assistant', 'titulaire'], 'titulaire et assistant';
    -- Type d'anomalie, écriture ARRAY gardée (les gardes des scripts 168… la lisent entre apostrophes), autres valeurs gardées
    SELECT pg_get_constraintdef(oid) INTO def FROM pg_constraint WHERE conname = 'ck_alerte_surveillance_type';
    ASSERT def LIKE '%''ailleurs_malgre_equivalent''::text%', 'type admis';
    ASSERT def LIKE '%''reception_abandonnee''::text%' AND def LIKE '%''lignes_retirees''::text%', 'autres types gardés';
END $$;

-- Un choix du titulaire n'est jamais annulé par une réexécution : droit retiré à l'assistant, puis rejeu
ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
DELETE FROM role_permission WHERE permission_code = 'caisse.chercher_malgre_equivalent'
    AND role_id = (SELECT id FROM role WHERE code = 'assistant');
ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
\ir ../migration/202_ailleurs_malgre_equivalent.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id
                       WHERE rp.permission_code = 'caisse.chercher_malgre_equivalent' AND r.code = 'assistant'), 'choix du titulaire gardé';
END $$;

-- Anomalie : une par clé et par jour ; même clé = mise à jour (regroupement)
INSERT INTO alerte_surveillance (type, niveau, utilisateur_id, jour, cle, message, valeur)
SELECT 'ailleurs_malgre_equivalent', 'urgent', min(id), current_date, 'regroupees', 'essai 6', 6 FROM utilisateur;
INSERT INTO alerte_surveillance (type, niveau, utilisateur_id, jour, cle, message, valeur)
SELECT 'ailleurs_malgre_equivalent', 'urgent', min(id), current_date, 'regroupees', 'essai 7', 7 FROM utilisateur
ON CONFLICT (type, (COALESCE(utilisateur_id, (0)::bigint)), jour, cle) DO UPDATE SET message = EXCLUDED.message, valeur = EXCLUDED.valeur;
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM alerte_surveillance WHERE type = 'ailleurs_malgre_equivalent') = 1, 'une seule alerte regroupée';
    ASSERT (SELECT valeur FROM alerte_surveillance WHERE type = 'ailleurs_malgre_equivalent') = 7, 'nombre mis à jour';
END $$;

-- Retour avec une anomalie présente : supprimée, contrainte remise
\ir ../migration/retour/202_ailleurs_malgre_equivalent_retour.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM alerte_surveillance WHERE type = 'ailleurs_malgre_equivalent'), 'retour : anomalies supprimées';
END $$;

ROLLBACK;
\echo '202 : tous réussis'
