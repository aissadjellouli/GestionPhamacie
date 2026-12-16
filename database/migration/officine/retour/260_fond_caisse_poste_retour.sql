-- =====================================================================
-- Retour du script 260 : les fonds de caisse réglés par poste et les comptages d'ouverture par coupure sont retirés avec leurs
-- valeurs (le montant du fond de chaque session reste dans session_caisse) ; le versement au coffre reprend le fond général.
-- Confirmer avec le titulaire avant de le passer. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

-- Versement au coffre : retour au fond général (définition du script 030), avant de retirer la table dont la vue dépend
CREATE OR REPLACE VIEW v_caisse_a_verser AS
SELECT s.id AS session_caisse_id, s.poste, s.fermee_le, u.nom_complet AS ouverte_par,
       COALESCE(s.montant_compte, s.montant_attendu) AS compte,
       GREATEST(COALESCE(s.montant_compte, s.montant_attendu) - (SELECT fond_caisse_defaut FROM parametre_caisse WHERE id = 1), 0) AS propose
FROM session_caisse s
JOIN utilisateur u ON u.id = s.utilisateur_id
WHERE s.fermee_le IS NOT NULL
  AND s.fermee_le::date >= (SELECT date_initiale FROM compte_tresorerie WHERE type = 'coffre')
  AND NOT EXISTS (SELECT 1 FROM session_caisse n WHERE n.releve_de = s.id)
  AND NOT EXISTS (SELECT 1 FROM mouvement_tresorerie m WHERE m.session_caisse_id = s.id AND NOT m.pendant_session);

DELETE FROM sync_table WHERE nom_table IN ('fond_caisse_poste', 'comptage_ouverture_caisse');
DROP TABLE IF EXISTS comptage_ouverture_caisse;
DROP TABLE IF EXISTS fond_caisse_poste;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
