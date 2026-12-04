-- =====================================================================
-- Retour arrière du script central 074 (votes lisibles au central : objet en une phrase, demandeur, motif et faits)
--   Rend la définition du 059 de cloud_ecran_titulaire_reseau_votes (sans objet_libelle, demandeur, motif ni faits ; droits rendus),
--   retire le déclencheur de l'intitulé d'avant et les fonctions internes du 074. La colonne reseau_vote.intitule_avant est GARDÉE
--   (intitulés d'avant notés depuis le 074 ; ignorée par la définition du 059 ; le 074 repassé la reprend) : aucune donnée perdue.
--   Après ce retour, l'écran du central (version du 074) n'affiche plus l'objet ni le demandeur : repasser l'application d'avant.
--   A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts ; ce dossier n'est jamais lu par les outils
--   de mise à jour ni par 00_creer_base_centrale.ps1. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP TRIGGER IF EXISTS trg_reseau_vote_intitule_avant ON reseau_vote;
DROP FUNCTION IF EXISTS cloud_reseau_vote_intitule_avant();

-- Définition du 059 (copie exacte)
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_reseau_votes(text, uuid);
CREATE FUNCTION cloud_ecran_titulaire_reseau_votes(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (vote_id bigint, entraide_id uuid, intitule text, objet text, valeur text, vise text, vise_moi boolean, raison_categorie text,
               raison_texte text, reponse text, ouvert_le timestamptz, echeance timestamptz, statut text, pour integer, contre integer,
               abstentions integer, votants_possibles integer, a_vote boolean, peut_voter boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    PERFORM cloud_reseau_clore_votes();
    RETURN QUERY
        SELECT x.id, x.entraide_id, e.intitule, x.objet, x.valeur, CASE WHEN x.vise_officine IS NOT NULL THEN cloud_entraide_libelle(x.vise_officine) END,
               x.vise_officine IS NOT DISTINCT FROM p_officine, x.raison_categorie, x.raison_texte, x.reponse, x.ouvert_le, x.echeance, x.statut,
               CASE WHEN x.votants_possibles >= 4 THEN x.pour END, CASE WHEN x.votants_possibles >= 4 THEN x.contre END,
               CASE WHEN x.votants_possibles >= 4 THEN x.abstentions END, x.votants_possibles,
               EXISTS (SELECT 1 FROM reseau_vote_votant b WHERE b.vote_id = x.id AND b.officine_id = p_officine),
               x.statut = 'ouvert' AND x.vise_officine IS DISTINCT FROM p_officine AND cloud_reseau_membre(p_officine, x.entraide_id)
                   AND NOT EXISTS (SELECT 1 FROM reseau_vote_votant b WHERE b.vote_id = x.id AND b.officine_id = p_officine)
        FROM reseau_vote x JOIN reseau_entraide e ON e.id = x.entraide_id
        WHERE (cloud_reseau_membre(p_officine, x.entraide_id) OR x.vise_officine = p_officine)
          AND (x.statut = 'ouvert' OR x.clos_le > now() - interval '30 days')
        ORDER BY (x.statut = 'ouvert') DESC, x.ouvert_le DESC
        LIMIT 50;
END $$;
REVOKE ALL ON FUNCTION cloud_ecran_titulaire_reseau_votes(text, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_reseau_votes(text, uuid) TO pharma_cloud_ecrans;

-- Fonctions internes du 074 (après la définition du 059 : plus rien ne les appelle ; leur absence rend au 059 sa définition s'il est rejoué)
DROP FUNCTION IF EXISTS cloud_reseau_vote_faits(bigint);
DROP FUNCTION IF EXISTS cloud_reseau_officine_nom_wilaya(uuid);
