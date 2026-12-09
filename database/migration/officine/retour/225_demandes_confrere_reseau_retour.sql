-- =====================================================================
-- Retour du script 225 : retire les demandes entre officines par le central (côté officine).
-- Perte : demandes reçues d'une officine du groupe, état au central des demandes envoyées, lien fiche ↔ officine du groupe.
-- Les demandes envoyées restent (canal retiré : elles redeviennent locales). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DELETE FROM sync_table WHERE nom_table IN ('demande_confrere_recue', 'confrere_releve');
DELETE FROM motif_reglable WHERE liste = 'refus_demande_confrere';   -- la contrainte de liste élargie reste (sans effet)
DROP TABLE IF EXISTS confrere_releve;
DROP TABLE IF EXISTS demande_confrere_recue;
ALTER TABLE demande_confrere DROP CONSTRAINT IF EXISTS ck_demande_confrere_canal;
DROP INDEX IF EXISTS ux_demande_confrere_central;
DROP INDEX IF EXISTS ix_demande_confrere_a_envoyer;
ALTER TABLE demande_confrere DROP COLUMN IF EXISTS central_maj;
ALTER TABLE demande_confrere DROP COLUMN IF EXISTS central_remise;
ALTER TABLE demande_confrere DROP COLUMN IF EXISTS central_reponse;
ALTER TABLE demande_confrere DROP COLUMN IF EXISTS central_raison;
ALTER TABLE demande_confrere DROP COLUMN IF EXISTS central_etat;
ALTER TABLE demande_confrere DROP COLUMN IF EXISTS central_id;
ALTER TABLE demande_confrere DROP COLUMN IF EXISTS canal;
DROP INDEX IF EXISTS ux_confrere_officine_reseau;
ALTER TABLE confrere DROP COLUMN IF EXISTS officine_reseau;
