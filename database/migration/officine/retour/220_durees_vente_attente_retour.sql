-- =====================================================================
-- Retour arrière du script 220 (durées de service à la caisse)
--   Supprime la table vente_duree, son classement de synchronisation et les trois colonnes ajoutées à panier_attente.
--   PERDU : toutes les durées et tous les motifs de mise en attente gardés pour les ventes encaissées depuis le 220 ; le cumul des attentes
--   des ventes encore en attente (les ventes en attente elles-mêmes, leur motif et leur contenu ne sont pas touchés).
--   A faire avec une API d'avant le 220 : l'API de cette version écrit dans ces colonnes à chaque mise en attente et à chaque encaissement,
--   elle serait en erreur. Sans effet si le 220 n'est pas passé. Un seul bloc DO, sans BEGIN ni COMMIT. Rejouable sans erreur.
--   A lancer seul, hors de la suite numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF to_regclass('public.sync_table') IS NOT NULL THEN
        DELETE FROM sync_table WHERE nom_table = 'vente_duree';
    END IF;
    DROP TABLE IF EXISTS vente_duree;
    IF to_regclass('public.panier_attente') IS NOT NULL THEN
        ALTER TABLE panier_attente DROP CONSTRAINT IF EXISTS ck_panier_attente_attente_secondes;
        ALTER TABLE panier_attente DROP CONSTRAINT IF EXISTS ck_panier_attente_mises_en_attente;
        ALTER TABLE panier_attente DROP COLUMN IF EXISTS attente_secondes;
        ALTER TABLE panier_attente DROP COLUMN IF EXISTS attente_depuis;
        ALTER TABLE panier_attente DROP COLUMN IF EXISTS mises_en_attente;
    END IF;
END $retour$;
