-- =====================================================================
-- 074 -- Réseaux d'entraide : votes lisibles au central (décisions du titulaire du 2026-11-30)
--   Constat : à l'écran « Votes, signalements et plaintes », le titulaire ne voyait ni l'objet du vote ni l'officine concernée.
--   * Objet en une phrase (colonne objet_libelle) : « Renommer le réseau « <intitulé d'avant> » en « <nouveau> » », « Rendre le réseau
--     privé » / « Rendre le réseau public », « Exclure <pharmacie visée> (<wilaya>) » ou « Exclure votre officine ».
--     L'intitulé d'avant est noté à l'ouverture du vote (reseau_vote.intitule_avant, déclencheur) ; votes ouverts déjà en cours : intitulé
--     actuel repris au passage du script ; votes de renommage déjà clos : intitulé d'avant inconnu (non noté à l'époque) →
--     « Renommer le réseau en « <nouveau> » ».
--   * Demandeur (colonne demandeur), filtré ICI et jamais transmis à l'écran pour une expulsion : « Automatique (paliers de
--     signalements) » si le vote vient des paliers ; « Un membre du réseau » pour toute expulsion demandée par un membre (faute grave
--     comprise) ; sinon « Votre officine » ou « <nom> (<wilaya>) ».
--   * Expulsion : motif (catégorie, colonne motif_vote) et faits reprochés (colonne faits, 1 000 caractères au plus) : faute grave prouvée →
--     motif et faits de la demande (reseau_faute_grave.vote_id) ; paliers → signalements du membre visé dans ce réseau retenus pour le
--     vote (même règle de comptage que les paliers : 30 jours avant l'ouverture, plaintes confirmées comprises, sans nom de plaignant) ;
--     proposé par un membre → raison écrite à la proposition. Membre visé : « <nom> (<wilaya>) » (colonne vise).
--   * Vote toujours secret : aucun bulletin ni votant rendu ; décompte publié comme avant (059, F4).
--   * cloud_ecran_titulaire_reseau_votes : mêmes colonnes qu'au 059, dans le même ordre, plus objet_libelle, demandeur, motif_vote, faits
--     (type de retour changé : DROP puis CREATE, droits rendus).
--   Garde de rejeu dans le 059 (marqueur : cloud_reseau_vote_faits(bigint)). Retour : retour/074_reseau_votes_objet_demandeur_retour.sql.
--   Prérequis : 060 (reseau_faute_grave). Idempotent. Aucune donnée existante modifiée (sauf intitule_avant des votes de renommage ouverts).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_faute_grave') IS NULL OR to_regclass('public.reseau_vote_votant') IS NULL THEN
        RAISE EXCEPTION 'Scripts 059 et 060 absents : les passer avant 074. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Intitulé d'avant d'un vote de renommage ----
ALTER TABLE reseau_vote ADD COLUMN IF NOT EXISTS intitule_avant text;
COMMENT ON COLUMN reseau_vote.intitule_avant IS 'Script 074 : intitulé du réseau à l''ouverture d''un vote de renommage (objet « intitule »), noté par déclencheur ; NULL pour les votes clos avant le script.';

CREATE OR REPLACE FUNCTION cloud_reseau_vote_intitule_avant() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF NEW.objet = 'intitule' AND NEW.intitule_avant IS NULL THEN
        SELECT e.intitule INTO NEW.intitule_avant FROM reseau_entraide e WHERE e.id = NEW.entraide_id;
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_reseau_vote_intitule_avant ON reseau_vote;
CREATE TRIGGER trg_reseau_vote_intitule_avant BEFORE INSERT ON reseau_vote FOR EACH ROW EXECUTE FUNCTION cloud_reseau_vote_intitule_avant();

-- Votes de renommage ouverts : l'intitulé actuel est celui d'avant (un seul vote ouvert par réseau et par objet, index uq_reseau_vote_ouvert)
UPDATE reseau_vote v SET intitule_avant = e.intitule FROM reseau_entraide e
WHERE e.id = v.entraide_id AND v.objet = 'intitule' AND v.statut = 'ouvert' AND v.intitule_avant IS NULL;

-- ---- 2. Libellés (internes, jamais accordés) ----
-- Nom de la pharmacie et sa wilaya : « Pharmacie X (Alger) » ; sans wilaya connue : le nom seul
CREATE OR REPLACE FUNCTION cloud_reseau_officine_nom_wilaya(p_officine uuid) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT cloud_entraide_libelle(p_officine) || coalesce(' (' || w.nom || ')', '')
    FROM (SELECT 1) s LEFT JOIN reseau_officine r ON r.officine_id = p_officine LEFT JOIN ref_wilaya w ON w.code = r.wilaya_code
$$;

-- Faits reprochés d'un vote (1 000 caractères au plus) : faute grave prouvée, signalements retenus par les paliers, ou raison du membre
CREATE OR REPLACE FUNCTION cloud_reseau_vote_faits(p_vote bigint) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT left(CASE
        WHEN x.objet = 'expulsion' AND f.id IS NOT NULL THEN
            'Prouvée par l''éditeur (' || cloud_reseau_faute_motif_libelle(f.motif) || ') : ' || f.faits
        WHEN x.objet = 'expulsion' AND x.origine = 'paliers' THEN
            coalesce(x.raison_texte, 'signalements répétés') || coalesce('. Signalements retenus : ' || (
                SELECT string_agg(to_char(s.jour, 'DD/MM/YYYY') || ', ' || cloud_reseau_regle_libelle(s.regle) || ' : ' || s.faits, ' ; ' ORDER BY s.jour, s.id)
                FROM reseau_signalement s
                WHERE s.officine_id = x.vise_officine AND s.reseau = 'entraide:' || x.entraide_id
                  AND s.cree_le > x.ouvert_le - interval '30 days' AND s.cree_le <= x.ouvert_le), '')
        ELSE x.raison_texte END, 1000)
    FROM reseau_vote x LEFT JOIN reseau_faute_grave f ON f.vote_id = x.id
    WHERE x.id = p_vote
$$;

-- ---- 3. Écran du titulaire : votes (droit « reseaux ») ----
-- Colonnes du 059 inchangées (même ordre), puis objet_libelle, demandeur (masqué pour une expulsion), motif_vote (catégorie ; « motif » est un nom de colonne refusé aux écrans, test 031) et faits
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_reseau_votes(text, uuid);
CREATE FUNCTION cloud_ecran_titulaire_reseau_votes(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (vote_id bigint, entraide_id uuid, intitule text, objet text, valeur text, vise text, vise_moi boolean, raison_categorie text,
               raison_texte text, reponse text, ouvert_le timestamptz, echeance timestamptz, statut text, pour integer, contre integer,
               abstentions integer, votants_possibles integer, a_vote boolean, peut_voter boolean,
               objet_libelle text, demandeur text, motif_vote text, faits text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    PERFORM cloud_reseau_clore_votes();
    RETURN QUERY
        SELECT x.id, x.entraide_id, e.intitule, x.objet, x.valeur, CASE WHEN x.vise_officine IS NOT NULL THEN cloud_reseau_officine_nom_wilaya(x.vise_officine) END,
               x.vise_officine IS NOT DISTINCT FROM p_officine, x.raison_categorie, x.raison_texte, x.reponse, x.ouvert_le, x.echeance, x.statut,
               CASE WHEN x.votants_possibles >= 4 THEN x.pour END, CASE WHEN x.votants_possibles >= 4 THEN x.contre END,
               CASE WHEN x.votants_possibles >= 4 THEN x.abstentions END, x.votants_possibles,
               EXISTS (SELECT 1 FROM reseau_vote_votant b WHERE b.vote_id = x.id AND b.officine_id = p_officine),
               x.statut = 'ouvert' AND x.vise_officine IS DISTINCT FROM p_officine AND cloud_reseau_membre(p_officine, x.entraide_id)
                   AND NOT EXISTS (SELECT 1 FROM reseau_vote_votant b WHERE b.vote_id = x.id AND b.officine_id = p_officine),
               -- Objet en une phrase
               CASE x.objet
                   WHEN 'expulsion' THEN 'Exclure ' || CASE WHEN x.vise_officine = p_officine THEN 'votre officine' ELSE cloud_reseau_officine_nom_wilaya(x.vise_officine) END
                   WHEN 'intitule' THEN
                       CASE WHEN coalesce(x.intitule_avant, CASE WHEN x.statut = 'ouvert' THEN e.intitule END) IS DISTINCT FROM x.valeur
                                 AND coalesce(x.intitule_avant, CASE WHEN x.statut = 'ouvert' THEN e.intitule END) IS NOT NULL
                            THEN format('Renommer le réseau « %s » en « %s »', coalesce(x.intitule_avant, e.intitule), x.valeur)
                            ELSE format('Renommer le réseau en « %s »', x.valeur) END
                   ELSE CASE WHEN x.valeur = 'prive' THEN 'Rendre le réseau privé' ELSE 'Rendre le réseau public' END END,
               -- Demandeur : jamais rendu pour une expulsion (seulement « automatique » ou « un membre du réseau »)
               CASE WHEN x.origine = 'paliers' THEN 'Automatique (paliers de signalements)'
                    WHEN x.objet = 'expulsion' THEN 'Un membre du réseau'
                    WHEN x.demande_officine = p_officine THEN 'Votre officine'
                    WHEN x.demande_officine IS NOT NULL THEN cloud_reseau_officine_nom_wilaya(x.demande_officine) END,
               CASE x.raison_categorie WHEN 'comportement_signale' THEN 'Comportement signalé' WHEN 'accord_non_respecte' THEN 'Accord non respecté'
                                       WHEN 'faute_grave' THEN 'Faute grave' WHEN 'autre' THEN 'Autre motif' END,
               cloud_reseau_vote_faits(x.id)
        FROM reseau_vote x JOIN reseau_entraide e ON e.id = x.entraide_id
        WHERE (cloud_reseau_membre(p_officine, x.entraide_id) OR x.vise_officine = p_officine)
          AND (x.statut = 'ouvert' OR x.clos_le > now() - interval '30 days')
        ORDER BY (x.statut = 'ouvert') DESC, x.ouvert_le DESC
        LIMIT 50;
END $$;
COMMENT ON FUNCTION cloud_ecran_titulaire_reseau_votes(text, uuid) IS 'Script 074 : votes des réseaux d''entraide de l''officine (50 au plus) avec objet en une phrase, demandeur (masqué pour une expulsion), motif et faits reprochés ; bulletins jamais rendus.';

REVOKE ALL ON FUNCTION cloud_reseau_vote_intitule_avant(), cloud_reseau_officine_nom_wilaya(uuid), cloud_reseau_vote_faits(bigint),
    cloud_ecran_titulaire_reseau_votes(text, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_reseau_votes(text, uuid) TO pharma_cloud_ecrans;
