-- =====================================================================
-- Retour arrière du script central 089 (filtres des listes des écrans du central)
--   Remet les quatre fonctions d'origine telles que les scripts 040, 031, 033 et 080 les avaient posées, puis retire les fonctions
--   filtrées. Le code des écrans qui appelle les fonctions « _filtre » doit être retiré avant (sinon ces listes échouent).
--   Aucune donnée touchée. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION cloud_ecran_comptes_liste(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, identifiant text, role text, actif boolean, email_masque text, telephone_masque text,
               derniere_connexion_le timestamptz, mot_de_passe_etat text, provisoire_expire_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'liste_comptes', 'ok', NULL);
    RETURN QUERY SELECT count(*) OVER (), c.id, c.identifiant, c.role, c.actif,
                        CASE WHEN c.email IS NOT NULL THEN left(c.email, 1) || '***' || substr(c.email, strpos(c.email, '@')) END,
                        CASE WHEN c.telephone IS NOT NULL THEN '***' || right(c.telephone, 2) END,
                        c.derniere_connexion_le,
                        CASE WHEN NOT c.mot_de_passe_provisoire THEN NULL
                             WHEN cloud_compte_provisoire_echeance(c.mot_de_passe_change_le, c.cree_le) < now() THEN 'provisoire_expire'
                             ELSE 'provisoire' END,
                        CASE WHEN c.mot_de_passe_provisoire THEN cloud_compte_provisoire_echeance(c.mot_de_passe_change_le, c.cree_le) END
                 FROM compte_distant c ORDER BY c.role, c.identifiant OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_mon_journal(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, le timestamptz, evenement text, resultat text, objet text, officine_id uuid, officine text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_session_ouverte(p_empreinte_jeton);
    RETURN QUERY SELECT count(*) OVER (), j.id, j.le, j.evenement, j.resultat, j.objet, j.officine_id, o.libelle
                 FROM journal_acces_distant j LEFT JOIN officine o ON o.id = j.officine_id
                 WHERE j.compte_id = v.compte_id ORDER BY j.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_journal(p_empreinte_jeton text, p_officine uuid, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, le timestamptz, acteur text, evenement text, resultat text, objet text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'journal_acces', 'journal_officine_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY SELECT count(*) OVER (), j.id, j.le,
                        CASE WHEN j.objet LIKE 'poste%' THEN 'poste'
                             WHEN j.objet = 'console' OR j.compte_id IS NULL THEN 'console' WHEN j.compte_id = v.compte_id THEN 'vous'
                             WHEN c.role = 'editeur' THEN 'editeur' WHEN c.role = 'titulaire' THEN 'titulaire' ELSE 'console' END,
                        j.evenement, j.resultat, j.objet
                 FROM journal_acces_distant j LEFT JOIN compte_distant c ON c.id = j.compte_id
                 WHERE j.officine_id = p_officine ORDER BY j.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_envois(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, numero bigint, genere_le timestamptz, empreinte_abregee text, etat text, nb_officines integer, nb_gardes integer, octets bigint,
               resultat text, code_http integer, duree_ms integer, essais bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), e.numero, e.genere_le, left(e.empreinte, 12), e.etat, e.nb_officines, e.nb_gardes, e.octets,
               d.resultat, d.code_http, d.duree_ms, (SELECT count(*) FROM vitrine_envoi_essai s WHERE s.numero = e.numero)
        FROM vitrine_envoi e
        LEFT JOIN LATERAL (SELECT s.resultat, s.code_http, s.duree_ms FROM vitrine_envoi_essai s WHERE s.numero = e.numero ORDER BY s.le DESC, s.id DESC LIMIT 1) d ON true
        ORDER BY e.numero DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

REVOKE ALL ON FUNCTION cloud_ecran_comptes_liste(text, int, int), cloud_ecran_mon_journal(text, int, int),
    cloud_ecran_titulaire_journal(text, uuid, int, int), cloud_ecran_vitrine_envois(text, int, int) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_comptes_liste(text, int, int), cloud_ecran_mon_journal(text, int, int),
    cloud_ecran_titulaire_journal(text, uuid, int, int), cloud_ecran_vitrine_envois(text, int, int) TO pharma_cloud_ecrans;

DROP FUNCTION IF EXISTS cloud_ecran_comptes_liste_filtre(text, text, text, text, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_mon_journal_filtre(text, date, date, text, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_journal_filtre(text, uuid, date, date, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_envois_filtre(text, text, date, date, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_motif_contient(text);
