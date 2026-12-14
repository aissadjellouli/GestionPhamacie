-- =====================================================================
-- 089 — Filtres des listes des écrans du central (refonte des écrans du central, 2026-12-02, « go filtres 089 » du titulaire)
--
-- Quatre listes paginées n'avaient aucun filtre (la fonction de la base n'en acceptait pas) :
--   1. Comptes (éditeur)                  cloud_ecran_comptes_liste_filtre(jeton, texte, role, etat, page, taille)
--        texte : identifiant ou nom (contient, sans casse, 60 caractères au plus ; % et _ pris tels quels) ;
--        role : titulaire | editeur ; etat : actif | inactif | provisoire | provisoire_expire.
--   2. Mon journal des accès (deux rôles)  cloud_ecran_mon_journal_filtre(jeton, du, au, resultat, page, taille)
--        du / au : jours à l'heure d'Algérie (Africa/Algiers), bornes comprises ; resultat : ok | refus.
--   3. Journal des accès d'une officine    cloud_ecran_titulaire_journal_filtre(jeton, officine, du, au, page, taille)
--        (titulaire, droit « journal_acces » comme avant).
--   4. Envois de Tracodex Qarib (éditeur)  cloud_ecran_vitrine_envois_filtre(jeton, resultat, du, au, page, taille)
--        resultat (dernier essai) : applique | deja_recu | refuse | echec ; du / au : jour de génération (Africa/Algiers).
--
-- Règles communes : un filtre vide (NULL) ne filtre rien ; une valeur hors des listes fermées est ignorée (jamais une erreur, jamais
-- un texte libre recopié dans une requête) ; mêmes contrôles d'accès, mêmes colonnes, même journalisation et même pagination que
-- les fonctions d'origine. Les anciennes signatures restent valables : elles appellent la nouvelle fonction sans filtre (aucun
-- écran ni outil existant ne change de comportement).
--
-- Idempotent (CREATE OR REPLACE). Aucune donnée modifiée. Retour arrière : database/migration/cloud/retour/089_filtres_listes_ecrans_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

-- Motif LIKE d'un texte saisi (contient) : % _ et \ pris tels quels, 60 caractères au plus ; NULL si vide — interne, jamais accordée
CREATE OR REPLACE FUNCTION cloud_ecran_motif_contient(p_texte text) RETURNS text
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT CASE WHEN btrim(coalesce(p_texte, '')) = '' THEN NULL
                ELSE '%' || replace(replace(replace(left(btrim(p_texte), 60), '\', '\\'), '%', '\%'), '_', '\_') || '%' END
$$;

-- ---- 1. Comptes (éditeur) ----
CREATE OR REPLACE FUNCTION cloud_ecran_comptes_liste_filtre(p_empreinte_jeton text, p_texte text, p_role text, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, identifiant text, role text, actif boolean, email_masque text, telephone_masque text,
               derniere_connexion_le timestamptz, mot_de_passe_etat text, provisoire_expire_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_motif text := cloud_ecran_motif_contient(p_texte);
        v_role text := CASE WHEN p_role IN ('titulaire', 'editeur') THEN p_role END;
        v_etat text := CASE WHEN p_etat IN ('actif', 'inactif', 'provisoire', 'provisoire_expire') THEN p_etat END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'liste_comptes', 'ok', NULL);
    RETURN QUERY
        WITH c AS (
            SELECT x.*, CASE WHEN NOT x.mot_de_passe_provisoire THEN NULL
                             WHEN cloud_compte_provisoire_echeance(x.mot_de_passe_change_le, x.cree_le) < now() THEN 'provisoire_expire'
                             ELSE 'provisoire' END AS etat_mdp
            FROM compte_distant x
            WHERE (v_motif IS NULL OR x.identifiant ILIKE v_motif ESCAPE '\' OR x.nom ILIKE v_motif ESCAPE '\')
              AND (v_role IS NULL OR x.role = v_role))
        SELECT count(*) OVER (), c.id, c.identifiant, c.role, c.actif,
               CASE WHEN c.email IS NOT NULL THEN left(c.email, 1) || '***' || substr(c.email, strpos(c.email, '@')) END,
               CASE WHEN c.telephone IS NOT NULL THEN '***' || right(c.telephone, 2) END,
               c.derniere_connexion_le, c.etat_mdp,
               CASE WHEN c.mot_de_passe_provisoire THEN cloud_compte_provisoire_echeance(c.mot_de_passe_change_le, c.cree_le) END
        FROM c
        WHERE v_etat IS NULL
           OR (v_etat = 'actif' AND c.actif AND c.etat_mdp IS NULL)
           OR (v_etat = 'inactif' AND NOT c.actif)
           OR (v_etat = c.etat_mdp)
        ORDER BY c.role, c.identifiant OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_comptes_liste(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, identifiant text, role text, actif boolean, email_masque text, telephone_masque text,
               derniere_connexion_le timestamptz, mot_de_passe_etat text, provisoire_expire_le timestamptz)
LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT * FROM cloud_ecran_comptes_liste_filtre(p_empreinte_jeton, NULL, NULL, NULL, p_page, p_taille)
$$;

-- ---- 2. Mon journal des accès (deux rôles) ----
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_mon_journal_filtre(text,date,date,text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_mon_journal_filtre : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_mon_journal_filtre(p_empreinte_jeton text, p_du date, p_au date, p_resultat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, le timestamptz, evenement text, resultat text, objet text, officine_id uuid, officine text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_resultat text := CASE WHEN p_resultat IN ('ok', 'refus') THEN p_resultat END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_session_ouverte(p_empreinte_jeton);
    RETURN QUERY SELECT count(*) OVER (), j.id, j.le, j.evenement, j.resultat, j.objet, j.officine_id, o.libelle
                 FROM journal_acces_distant j LEFT JOIN officine o ON o.id = j.officine_id
                 WHERE j.compte_id = v.compte_id
                   AND (p_du IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
                   AND (p_au IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
                   AND (v_resultat IS NULL OR j.resultat = v_resultat)
                 ORDER BY j.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

CREATE OR REPLACE FUNCTION cloud_ecran_mon_journal(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, le timestamptz, evenement text, resultat text, objet text, officine_id uuid, officine text)
LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT * FROM cloud_ecran_mon_journal_filtre(p_empreinte_jeton, NULL, NULL, NULL, p_page, p_taille)
$$;

-- ---- 3. Journal des accès d'une officine du titulaire (droit « journal_acces », comme 033) ----
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_journal_filtre(text,uuid,date,date,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_journal_filtre : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_journal_filtre(p_empreinte_jeton text, p_officine uuid, p_du date, p_au date, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, le timestamptz, acteur text, evenement text, resultat text, objet text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'journal_acces', 'journal_officine_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY SELECT count(*) OVER (), j.id, j.le,
                        CASE WHEN j.objet LIKE 'poste%' THEN 'poste'
                             WHEN j.objet = 'console' OR j.compte_id IS NULL THEN 'console' WHEN j.compte_id = v.compte_id THEN 'vous'
                             WHEN c.role = 'editeur' THEN 'editeur' WHEN c.role = 'titulaire' THEN 'titulaire' ELSE 'console' END,
                        j.evenement, j.resultat, j.objet
                 FROM journal_acces_distant j LEFT JOIN compte_distant c ON c.id = j.compte_id
                 WHERE j.officine_id = p_officine
                   AND (p_du IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
                   AND (p_au IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
                 ORDER BY j.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_journal(p_empreinte_jeton text, p_officine uuid, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, le timestamptz, acteur text, evenement text, resultat text, objet text)
LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT * FROM cloud_ecran_titulaire_journal_filtre(p_empreinte_jeton, p_officine, NULL, NULL, p_page, p_taille)
$$;

-- ---- 4. Envois de Tracodex Qarib (éditeur) ----
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_envois_filtre(p_empreinte_jeton text, p_resultat text, p_du date, p_au date, p_page int, p_taille int)
RETURNS TABLE (total bigint, numero bigint, genere_le timestamptz, empreinte_abregee text, etat text, nb_officines integer, nb_gardes integer, octets bigint,
               resultat text, code_http integer, duree_ms integer, essais bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_resultat text := CASE WHEN p_resultat IN ('applique', 'deja_recu', 'refuse', 'echec') THEN p_resultat END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), e.numero, e.genere_le, left(e.empreinte, 12), e.etat, e.nb_officines, e.nb_gardes, e.octets,
               d.resultat, d.code_http, d.duree_ms, (SELECT count(*) FROM vitrine_envoi_essai s WHERE s.numero = e.numero)
        FROM vitrine_envoi e
        LEFT JOIN LATERAL (SELECT s.resultat, s.code_http, s.duree_ms FROM vitrine_envoi_essai s WHERE s.numero = e.numero ORDER BY s.le DESC, s.id DESC LIMIT 1) d ON true
        WHERE (v_resultat IS NULL OR d.resultat = v_resultat)
          AND (p_du IS NULL OR (e.genere_le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
          AND (p_au IS NULL OR (e.genere_le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
        ORDER BY e.numero DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_envois(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, numero bigint, genere_le timestamptz, empreinte_abregee text, etat text, nb_officines integer, nb_gardes integer, octets bigint,
               resultat text, code_http integer, duree_ms integer, essais bigint)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT * FROM cloud_ecran_vitrine_envois_filtre(p_empreinte_jeton, NULL, NULL, NULL, p_page, p_taille)
$$;

-- ---- Droits : rien pour PUBLIC ; les écrans exécutent les quatre fonctions filtrées et les anciennes signatures ----
REVOKE ALL ON FUNCTION cloud_ecran_motif_contient(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION cloud_ecran_comptes_liste_filtre(text, text, text, text, int, int), cloud_ecran_comptes_liste(text, int, int),
    cloud_ecran_mon_journal_filtre(text, date, date, text, int, int), cloud_ecran_mon_journal(text, int, int),
    cloud_ecran_titulaire_journal_filtre(text, uuid, date, date, int, int), cloud_ecran_titulaire_journal(text, uuid, int, int),
    cloud_ecran_vitrine_envois_filtre(text, text, date, date, int, int), cloud_ecran_vitrine_envois(text, int, int) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_comptes_liste_filtre(text, text, text, text, int, int), cloud_ecran_comptes_liste(text, int, int),
    cloud_ecran_mon_journal_filtre(text, date, date, text, int, int), cloud_ecran_mon_journal(text, int, int),
    cloud_ecran_titulaire_journal_filtre(text, uuid, date, date, int, int), cloud_ecran_titulaire_journal(text, uuid, int, int),
    cloud_ecran_vitrine_envois_filtre(text, text, date, date, int, int), cloud_ecran_vitrine_envois(text, int, int) TO pharma_cloud_ecrans;

COMMENT ON FUNCTION cloud_ecran_comptes_liste_filtre(text, text, text, text, int, int) IS 'Script 089 : comptes distants filtrés (texte, rôle, état), éditeur seulement.';
COMMENT ON FUNCTION cloud_ecran_mon_journal_filtre(text, date, date, text, int, int) IS 'Script 089 : journal des accès du compte filtré (période à l''heure d''Algérie, résultat).';
COMMENT ON FUNCTION cloud_ecran_titulaire_journal_filtre(text, uuid, date, date, int, int) IS 'Script 089 : journal des accès d''une officine filtré par période (droit journal_acces).';
COMMENT ON FUNCTION cloud_ecran_vitrine_envois_filtre(text, text, date, date, int, int) IS 'Script 089 : envois de Tracodex Qarib filtrés (résultat du dernier essai, période).';
