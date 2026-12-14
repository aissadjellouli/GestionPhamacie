-- Retour arrière du script d'administrateur 245b : la sonde de l'API ne voit plus que les sessions du compte de l'API
-- (PostgreSQL masque les autres). Superutilisateur ; idempotent.
SET client_encoding = 'UTF8';
DO $$
BEGIN
    IF NOT (SELECT rolsuper FROM pg_roles WHERE rolname = current_user) THEN
        RAISE EXCEPTION '245b retour : à exécuter par un superutilisateur PostgreSQL (pas par pharma_app)';
    END IF;
END;
$$;
DROP FUNCTION IF EXISTS public.connexions_base_visibles();
