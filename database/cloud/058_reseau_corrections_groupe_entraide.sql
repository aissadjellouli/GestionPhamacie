-- =====================================================================
-- 058 -- Réseaux d'officines : corrections des revues (1/2 : groupe, réseaux d'entraide, référentiels, pages, éditeur)
--   Décisions du titulaire du 2026-11-29 (« corrige tous les points » des revues de la branche). Nouvelles définitions ici ; les
--   anciens scripts 046, 047, 049 et 051 reçoivent une garde de rejeu (DO $rejeu$) : rejoués seuls après le 058, ils ne ramènent
--   plus l'ancienne définition. Suite : 059 (signalements, votes secrets, plaintes).
--   * I1 sécurité (031) : cloud_ecran_editeur refuse tout rôle différent de « editeur », même un rôle absent (IS DISTINCT FROM).
--   * I3 (046) : début de la journée des recherches du groupe à l'heure d'Africa/Algiers (et non à minuit du serveur).
--   * F2 (046) : résultat « exclu » selon la catégorie du produit (psychotrope, sensible), que l'officine consultée le détienne ou non.
--     La catégorie est connue par le résumé de n'importe quelle officine qui le détient (aucun stock, aucune quantité lue) ou par le
--     catalogue de l'officine qui cherche ; si personne ne la connaît, le produit est traité comme ordinaire.
--   * I5 (049) : le départ d'un membre appelle cloud_entraide_dissoudre_si_seul (dissolution, demandes et votes ouverts annulés,
--     votes visant le membre parti annulés) puis relance la conclusion des demandes ouvertes.
--   * Membres dont l'officine est résiliée : exclus de l'unanimité des demandes d'entrée et des comptes affichés
--     (cloud_entraide_membres_actifs).
--   * I6 (051) : la proposition de mise à jour des référentiels compte les retraits : ils ont leurs propres parties ; aucun ordre ne
--     dépasse 60 000 octets (parties de 50 000 octets au plus pour le contenu).
--   * F6 sécurité : « nom_officine » et « nom_pris » remplacés par un statut unique « intitule_indisponible » (création d'un réseau d'entraide).
--   * I4 sécurité : numéro de page borné (1 à 10 000) dans les listes paginées des scripts 046, 049, 052 (et 053 au 059) : plus de
--     dépassement d'entier.
--   Droit d'ouverture des écrans des réseaux : « reseaux » (script 055) ; les référentiels (051) gardent « ordres ».
--   Prérequis : 056. Idempotent. À passer après 056 (057 : autre lot, sans lien).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_ecran_titulaire_reseaux_resume(text)') IS NULL
       AND to_regprocedure('public.cloud_ecran_titulaire_reseau_votes(text,uuid)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 053 à 056 absents : les passer avant 058. Rien n''a été modifié.';
    END IF;
    IF to_regprocedure('public.cloud_entraide_dissoudre_si_seul(uuid)') IS NULL OR to_regclass('public.reseau_vote') IS NULL THEN
        RAISE EXCEPTION 'Script 053 absent : le passer avant 058. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Membres dont l'officine n'est pas résiliée (interne, jamais accordée ; sert aussi de marqueur de rejeu aux scripts 046, 049, 051) ----
CREATE OR REPLACE FUNCTION cloud_entraide_membres_actifs(p_reseau uuid) RETURNS integer
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT count(*)::int FROM reseau_entraide_membre m JOIN officine o ON o.id = m.officine_id AND o.resiliee_le IS NULL WHERE m.reseau_id = p_reseau
$$;

-- ---- 2. I1 sécurité (031) : écran réservé à l'éditeur, rôle absent compris ----
CREATE OR REPLACE FUNCTION cloud_ecran_editeur(p_empreinte_jeton text, OUT session_id bigint, OUT compte_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_session_ouverte(p_empreinte_jeton);
    IF v.role IS DISTINCT FROM 'editeur' THEN
        RAISE EXCEPTION 'écran réservé à l''éditeur' USING ERRCODE = '42501';
    END IF;
    session_id := v.session_id; compte_id := v.compte_id;
END $$;

-- ---- 3. Recherche dans le groupe (046) : jour d'Algérie (I3), catégorie du produit (F2) ----
-- Garde de rejeu (script 062) : fonction redéfinie par le script 062 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regclass('public.reseau_rs4_reglage') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_groupe') THEN
        RAISE NOTICE 'cloud_poste_reseau_groupe : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_groupe(p_certificat text, p_num_enregistrement text, p_code_barre text, p_quantite int)
RETURNS TABLE (statut text, officine_id uuid, nom text, telephone text, wilaya_code text, commune text,
               resultat text, quantite integer, peremption_proche date, maj_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_cle text := cloud_reseau_cle(p_num_enregistrement, p_code_barre);
        g record; d reseau_disponibilite; v_res text; v_qte int; v_reserve int; v_utilisable int; v_jour int;
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_psy boolean := false; v_sens boolean := false;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM reseau_cercle r WHERE r.officine_id = v_off AND r.cercle = 'groupe' AND r.actif) THEN
        RETURN QUERY SELECT 'non_adherent'::text, NULL::uuid, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::int, NULL::date, NULL::timestamptz;
        RETURN;
    END IF;
    IF v_cle IS NULL THEN
        RETURN QUERY SELECT 'produit_sans_cle'::text, NULL::uuid, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::int, NULL::date, NULL::timestamptz;
        RETURN;
    END IF;
    IF p_quantite IS NULL OR p_quantite < 1 OR p_quantite > 999 THEN
        RETURN QUERY SELECT 'quantite_invalide'::text, NULL::uuid, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::int, NULL::date, NULL::timestamptz;
        RETURN;
    END IF;
    -- Catégorie du produit : résumés des officines qui le détiennent (indicateurs seuls), catalogue de l'officine qui cherche (RLS : la sienne)
    SELECT coalesce(bool_or(z.psychotrope), false), coalesce(bool_or(z.sensible), false) INTO v_psy, v_sens FROM reseau_disponibilite z WHERE z.cle = v_cle;
    IF NOT (v_psy AND v_sens) THEN
        SELECT v_psy OR coalesce(bool_or(nullif(btrim(p.liste_psychotrope), '') IS NOT NULL), false), v_sens OR coalesce(bool_or(coalesce(p.sensible, false)), false)
        INTO v_psy, v_sens FROM produit p
        WHERE p.officine_id = v_off AND p.sync_absente_le IS NULL AND cloud_reseau_cle(p.num_enregistrement, p.code_barre) = v_cle;
    END IF;
    -- Recherches comptées l'une après l'autre pour une même officine qui cherche (limites justes même en parallèle)
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_consultation:' || v_off::text, 0));
    FOR g IN SELECT r.*, o.nom AS o_nom, o.telephone AS o_tel, o.wilaya_code AS o_wilaya, o.commune AS o_commune, f.libelle AS libelle
             FROM cloud_reseau_groupe_officines(v_off) x(id)
             JOIN reseau_cercle r ON r.officine_id = x.id AND r.cercle = 'groupe' AND r.actif
             JOIN officine f ON f.id = x.id
             LEFT JOIN reseau_officine o ON o.officine_id = x.id
             ORDER BY coalesce(o.nom, f.libelle) LOOP
        SELECT * INTO d FROM reseau_disponibilite z WHERE z.officine_id = g.officine_id AND z.cle = v_cle;
        v_qte := NULL;
        IF (g.exclure_psychotropes AND v_psy) OR (g.exclure_sensibles AND v_sens) THEN
            v_res := 'exclu';
        ELSIF g.plafond_boites IS NOT NULL AND p_quantite > g.plafond_boites THEN
            v_res := 'plafond';
        ELSE
            IF g.recherches_jour IS NOT NULL THEN
                SELECT count(*) INTO v_jour FROM reseau_consultation c
                WHERE c.officine_cherche = v_off AND c.officine_consultee = g.officine_id AND c.cercle = 'groupe'
                  AND c.le >= v_debut AND c.resultat IN ('quantite', 'disponible', 'indisponible');
            END IF;
            IF g.recherches_jour IS NOT NULL AND v_jour >= g.recherches_jour THEN
                v_res := 'limite';
            ELSE
                -- Réserve : réglée, sinon stock minimum du produit, sinon 2 ; 0 : aucune
                v_reserve := coalesce(g.reserve_boites, d.stock_minimum, 2);
                v_utilisable := greatest(coalesce(d.quantite, 0) - v_reserve, 0);
                IF g.niveau = 'quantite' THEN
                    v_res := 'quantite';
                    v_qte := v_utilisable;
                ELSE
                    v_res := CASE WHEN v_utilisable >= p_quantite THEN 'disponible' ELSE 'indisponible' END;
                END IF;
            END IF;
        END IF;
        INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat)
        VALUES (v_off, g.officine_id, 'groupe', v_cle, p_quantite, v_res);
        RETURN QUERY SELECT 'ok'::text, g.officine_id, coalesce(g.o_nom, g.libelle), g.o_tel, g.o_wilaya, g.o_commune, v_res, v_qte,
                            CASE WHEN v_res = 'quantite' THEN d.peremption_proche END, coalesce(d.maj_le, g.maj_le);
    END LOOP;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Qui a consulté mon stock (page bornée : I4 sécurité)
-- Garde de rejeu (script 062) : fonction redéfinie par le script 062 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regclass('public.reseau_rs4_reglage') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_consultations') THEN
        RAISE NOTICE 'cloud_poste_reseau_consultations : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_consultations(p_certificat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, le timestamptz, officine text, cercle text, cle text, quantite_demandee integer, resultat text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    RETURN QUERY
        SELECT count(*) OVER (), c.le,
               -- Groupe du titulaire : l'officine est nommée ; autres cercles (lots suivants) : selon leurs règles d'anonymat
               CASE WHEN c.cercle = 'groupe' THEN coalesce(o.nom, f.libelle) ELSE NULL END,
               c.cercle, c.cle, c.quantite_demandee, c.resultat
        FROM reseau_consultation c
        JOIN officine f ON f.id = c.officine_cherche
        LEFT JOIN reseau_officine o ON o.officine_id = c.officine_cherche
        WHERE c.officine_consultee = v_off
        ORDER BY c.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 4. Réseaux d'entraide (049) : membres actifs, pages bornées, départ ----
-- Conclusion d'une demande ouverte : un refus d'un membre actuel → refusée ; tous les membres actuels (officine non résiliée) ont accepté → entrée
CREATE OR REPLACE FUNCTION cloud_entraide_conclure(p_demande bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d reseau_entraide_demande;
BEGIN
    SELECT * INTO d FROM reseau_entraide_demande x WHERE x.id = p_demande FOR UPDATE;
    IF d.statut IS DISTINCT FROM 'ouverte' THEN RETURN d.statut; END IF;
    IF EXISTS (SELECT 1 FROM reseau_entraide_reponse p
               JOIN reseau_entraide_membre m ON m.reseau_id = d.reseau_id AND m.officine_id = p.officine_id
               JOIN officine o ON o.id = m.officine_id AND o.resiliee_le IS NULL
               WHERE p.demande_id = d.id AND NOT p.accepte) THEN
        UPDATE reseau_entraide_demande SET statut = 'refusee', close_le = now() WHERE id = d.id;
        PERFORM cloud_journaliser(d.officine_id, NULL, 'entraide_refus', format('demande d''entrée n° %s refusée par un membre du réseau d''entraide', d.id));
        RETURN 'refusee';
    END IF;
    IF cloud_entraide_membres_actifs(d.reseau_id) > 0
       AND NOT EXISTS (SELECT 1 FROM reseau_entraide_membre m JOIN officine o ON o.id = m.officine_id AND o.resiliee_le IS NULL
                       WHERE m.reseau_id = d.reseau_id
                       AND NOT EXISTS (SELECT 1 FROM reseau_entraide_reponse p WHERE p.demande_id = d.id AND p.officine_id = m.officine_id AND p.accepte)) THEN
        INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id) VALUES (d.reseau_id, d.officine_id, d.compte_id) ON CONFLICT DO NOTHING;
        UPDATE reseau_entraide_demande SET statut = 'acceptee', close_le = now() WHERE id = d.id;
        PERFORM cloud_journaliser(d.officine_id, NULL, 'entraide_entree', format('entrée dans un réseau d''entraide acceptée par tous les membres (demande n° %s)', d.id));
        RETURN 'acceptee';
    END IF;
    RETURN 'ouverte';
END $$;

-- Réseaux d'entraide de l'officine (membres comptés sans les officines résiliées)
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_reseaux(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (reseau_id uuid, intitule text, visibilite text, membres integer, wilayas text, cree_le timestamptz, entre_le timestamptz,
               demandes_ouvertes integer, charte_signee boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'entraide_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    PERFORM cloud_entraide_expirer();
    RETURN QUERY
        SELECT e.id, e.intitule, e.visibilite,
               cloud_entraide_membres_actifs(e.id),
               (SELECT string_agg(DISTINCT o.wilaya_code, ', ' ORDER BY o.wilaya_code) FROM reseau_entraide_membre x
                JOIN officine f ON f.id = x.officine_id AND f.resiliee_le IS NULL
                JOIN reseau_officine o ON o.officine_id = x.officine_id WHERE x.reseau_id = e.id),
               e.cree_le, m.entre_le,
               (SELECT count(*)::int FROM reseau_entraide_demande d WHERE d.reseau_id = e.id AND d.statut = 'ouverte'),
               cloud_entraide_charte_signee(p_officine)
        FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
        WHERE m.officine_id = p_officine
        ORDER BY e.intitule;
END $$;

-- Demandes reçues et envoyées, ouvertes ou closes depuis 30 jours (acceptations et membres requis sans les officines résiliées)
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_demandes(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (sens text, demande_id bigint, reseau_id uuid, intitule text, demandeur text, demandeur_wilaya text, creee_le timestamptz,
               expire_le timestamptz, statut text, ma_reponse text, acceptations integer, membres_requis integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'entraide_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    PERFORM cloud_entraide_expirer();
    RETURN QUERY
        SELECT CASE WHEN d.officine_id = p_officine THEN 'envoyee' ELSE 'recue' END, d.id, e.id, e.intitule,
               cloud_entraide_libelle(d.officine_id), o.wilaya_code, d.creee_le, d.expire_le, d.statut,
               (SELECT CASE WHEN p.accepte THEN 'acceptee' ELSE 'refusee' END FROM reseau_entraide_reponse p
                WHERE p.demande_id = d.id AND p.officine_id = p_officine),
               (SELECT count(*)::int FROM reseau_entraide_reponse p JOIN reseau_entraide_membre m ON m.reseau_id = d.reseau_id AND m.officine_id = p.officine_id
                JOIN officine f ON f.id = m.officine_id AND f.resiliee_le IS NULL
                WHERE p.demande_id = d.id AND p.accepte),
               cloud_entraide_membres_actifs(d.reseau_id)
        FROM reseau_entraide_demande d
        JOIN reseau_entraide e ON e.id = d.reseau_id
        LEFT JOIN reseau_officine o ON o.officine_id = d.officine_id
        WHERE (d.officine_id = p_officine
               OR (d.officine_id <> p_officine AND EXISTS (SELECT 1 FROM reseau_entraide_membre m WHERE m.reseau_id = d.reseau_id AND m.officine_id = p_officine)))
          AND (d.statut = 'ouverte' OR d.close_le > now() - interval '30 days')
        ORDER BY (d.statut = 'ouverte') DESC, d.creee_le DESC
        LIMIT 100;
END $$;

-- Liste publique (N2) : page bornée (I4 sécurité), membres comptés sans les officines résiliées
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_liste(p_empreinte_jeton text, p_officine uuid, p_recherche text, p_page int, p_taille int)
RETURNS TABLE (total bigint, reseau_id uuid, intitule text, membres integer, wilayas text, cree_le timestamptz, est_membre boolean, demande_ouverte boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_cle text := cloud_entraide_cle(left(p_recherche, 60));
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'entraide_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    PERFORM cloud_entraide_expirer();
    RETURN QUERY
        SELECT count(*) OVER (), e.id, e.intitule,
               cloud_entraide_membres_actifs(e.id),
               (SELECT string_agg(DISTINCT o.wilaya_code, ', ' ORDER BY o.wilaya_code) FROM reseau_entraide_membre x
                JOIN officine f ON f.id = x.officine_id AND f.resiliee_le IS NULL
                JOIN reseau_officine o ON o.officine_id = x.officine_id WHERE x.reseau_id = e.id),
               e.cree_le,
               EXISTS (SELECT 1 FROM reseau_entraide_membre x WHERE x.reseau_id = e.id AND x.officine_id = p_officine),
               EXISTS (SELECT 1 FROM reseau_entraide_demande d WHERE d.reseau_id = e.id AND d.officine_id = p_officine AND d.statut = 'ouverte')
        FROM reseau_entraide e
        WHERE e.visibilite = 'public' AND e.dissous_le IS NULL AND (v_cle = '' OR position(v_cle IN e.intitule_cle) > 0)
        ORDER BY e.intitule OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Départ (I5). Statuts : ok (rend aussi « dissous » si le réseau disparaît : E6), refuse, reseau (non membre), puis ceux du code.
-- La dissolution est celle de cloud_entraide_dissoudre_si_seul (au plus un membre actif restant) ; sinon les demandes ouvertes sont
-- reconclues sans le membre parti. Les votes ouverts qui visaient le membre parti sont annulés.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_quitter(p_empreinte_jeton text, p_officine uuid, p_reseau uuid, p_empreinte_code text)
RETURNS TABLE (statut text, dissous boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_dissous boolean; d bigint;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'entraide_depart');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text, false; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    r := CASE WHEN NOT EXISTS (SELECT 1 FROM reseau_entraide e JOIN reseau_entraide_membre m ON m.reseau_id = e.id AND m.officine_id = p_officine
                               WHERE e.id = p_reseau AND e.dissous_le IS NULL) THEN 'reseau' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_depart', 'refus', 'depart:' || r);
        RETURN QUERY SELECT r, false; RETURN;
    END IF;
    DELETE FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau AND m.officine_id = p_officine;
    UPDATE reseau_vote z SET statut = 'annule', clos_le = now() WHERE z.entraide_id = p_reseau AND z.vise_officine = p_officine AND z.statut = 'ouvert';
    PERFORM cloud_journaliser(p_officine, NULL, 'entraide_depart',
        format('départ du réseau d''entraide %s par l''écran du titulaire, compte n° %s', left(p_reseau::text, 8), left(v.compte_id::text, 8)));
    v_dissous := cloud_entraide_dissoudre_si_seul(p_reseau);
    IF NOT v_dissous THEN
        -- Le membre parti ne compte plus : une demande peut alors être acceptée par tous les membres restants
        FOR d IN SELECT x.id FROM reseau_entraide_demande x WHERE x.reseau_id = p_reseau AND x.statut = 'ouverte' ORDER BY x.id LOOP
            PERFORM cloud_entraide_conclure(d);
        END LOOP;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_depart', 'ok',
        'depart:' || left(p_reseau::text, 8) || CASE WHEN v_dissous THEN ':dissous' ELSE '' END);
    RETURN QUERY SELECT 'ok'::text, v_dissous;
END $$;

-- F6 sécurité : « nom_officine » et « nom_pris » ne se distinguent plus (oracle sur les noms des officines et des réseaux) : un seul statut
-- « intitule_indisponible ». Création. Statuts : ok, refuse, partie, charte, intitule (longueur ou caractères), visibilite, nom_refuse,
-- intitule_indisponible, trop (20 réseaux d'entraide au plus par officine), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_creer(p_empreinte_jeton text, p_officine uuid, p_intitule text, p_visibilite text,
                                                                p_empreinte_code text)
RETURNS TABLE (statut text, reseau_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_intitule text := btrim(regexp_replace(coalesce(p_intitule, ''), '\s+', ' ', 'g')); v_cle text; v_id uuid;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'entraide_creation');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text, NULL::uuid; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    v_cle := cloud_entraide_cle(v_intitule);
    r := CASE WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN 'partie'
              WHEN NOT cloud_entraide_charte_signee(p_officine) THEN 'charte'
              WHEN length(v_intitule) NOT BETWEEN 3 AND 60 OR v_intitule ~ '[<>[:cntrl:]]' OR length(v_cle) < 3 THEN 'intitule'
              WHEN p_visibilite IS NULL OR p_visibilite NOT IN ('public', 'prive') THEN 'visibilite'
              WHEN EXISTS (SELECT 1 FROM reseau_nom_refuse n WHERE position(n.nom_cle IN v_cle) > 0) THEN 'nom_refuse'
              WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id <> p_officine AND cloud_entraide_cle(cloud_entraide_libelle(o.id)) = v_cle)
                   OR EXISTS (SELECT 1 FROM reseau_entraide e WHERE e.intitule_cle = v_cle AND e.dissous_le IS NULL) THEN 'intitule_indisponible'
              WHEN (SELECT count(*) FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
                    WHERE m.officine_id = p_officine) >= 20 THEN 'trop' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_creation', 'refus', 'creation:' || r);
        RETURN QUERY SELECT r, NULL::uuid; RETURN;
    END IF;
    INSERT INTO reseau_entraide (intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
    VALUES (v_intitule, v_cle, p_visibilite, p_officine, v.compte_id) RETURNING id INTO v_id;
    INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id) VALUES (v_id, p_officine, v.compte_id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_creation', 'ok', 'creation:' || left(v_id::text, 8) || ':' || p_visibilite);
    PERFORM cloud_journaliser(p_officine, NULL, 'entraide_reseau_cree',
        format('réseau d''entraide « %s » (%s) créé par l''écran du titulaire, compte n° %s', v_intitule, p_visibilite, left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- ---- 5. Référentiels (051), I6 : retraits comptés, parties de 50 000 octets au plus, jamais plus de 60 000 octets par ordre ----
-- Proposition de mise à jour. Statuts : ok, refuse (officine non rattachée ou droit « ordres » absent), partie, sans_empreinte, aucun_ecart,
-- deja_en_cours, refus_memorise, trop_d_ordres, puis ceux du code. Les lignes à ajouter ou corriger sont réparties en parties de 50 000
-- octets au plus ; les clés à retirer sont comptées : avec la dernière partie si le total reste sous 50 000 octets, sinon dans leurs propres
-- parties (50 000 octets au plus), placées après les précédentes.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_proposer_referentiel(p_empreinte_jeton text, p_officine uuid, p_empreinte_code text)
RETURNS TABLE (statut text, ordres integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; c compte_distant; r text; vv referentiel_version; t text; cols text[]; v_auteur text; v_id uuid; n integer := 0;
        v_lignes jsonb; v_parts jsonb := '[]'::jsonb; v_courant jsonb := '{}'::jsonb; v_taille integer := 0; v_ligne jsonb;
        v_rparts jsonb := '[]'::jsonb; v_rcourant jsonb := '{}'::jsonb; v_rtaille integer := 0; k text;
        v_total integer; i integer; v_tables jsonb; v_retraits jsonb; v_donnees jsonb; v_fusion jsonb := '{}'::jsonb;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'referentiel_titulaire');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text, 0; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('ordre_officine:' || p_officine::text, 0));
    SELECT * INTO vv FROM referentiel_version x WHERE x.id = 1;
    r := CASE WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN 'partie'
              WHEN (SELECT count(*) FROM journal_acces_distant j WHERE j.compte_id = v.compte_id AND j.evenement = 'referentiel_titulaire'
                    AND j.resultat = 'ok' AND j.le > now() - interval '1 hour') >= 3 THEN 'trop_d_ordres'
              WHEN NOT EXISTS (SELECT 1 FROM referentiel_reception x WHERE x.officine_id = p_officine) THEN 'sans_empreinte'
              WHEN NOT EXISTS (SELECT 1 FROM referentiel_ecart e WHERE e.officine_id = p_officine AND (e.nature <> 'en_trop' OR NOT e.utilisee)) THEN 'aucun_ecart'
              WHEN EXISTS (SELECT 1 FROM ordre_central o WHERE o.officine_id = p_officine AND o.type = 'referentiel'
                           AND o.statut IN ('en_attente', 'a_confirmer') AND o.expire_le > now()) THEN 'deja_en_cours'
              WHEN EXISTS (SELECT 1 FROM ordre_central o WHERE o.officine_id = p_officine AND o.type = 'referentiel' AND o.statut = 'refuse'
                           AND (o.donnees ->> 'version')::integer = vv.version) THEN 'refus_memorise' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'referentiel_titulaire', 'refus', 'proposition:' || r);
        RETURN QUERY SELECT r, 0; RETURN;
    END IF;
    FOREACH t IN ARRAY ARRAY['region', 'wilaya', 'daira', 'commune'] LOOP
        SELECT x.colonnes INTO cols FROM referentiel_reception x WHERE x.officine_id = p_officine AND x.referentiel = t AND x.comparable;
        CONTINUE WHEN cols IS NULL;
        EXECUTE format('SELECT coalesce(jsonb_agg(to_jsonb(s) ORDER BY s.%1$I), ''[]''::jsonb) FROM (SELECT %2$s FROM %3$I '
                       || 'WHERE %1$I::text IN (SELECT e.cle FROM referentiel_ecart e WHERE e.officine_id = $1 AND e.referentiel = $2 AND e.nature <> ''en_trop'')) s',
                       cols[1], (SELECT string_agg(quote_ident(x.col), ', ') FROM unnest(cols) x(col)), 'ref_' || t)
            INTO v_lignes USING p_officine, t;
        FOR v_ligne IN SELECT * FROM jsonb_array_elements(v_lignes) LOOP
            IF v_taille + octet_length(v_ligne::text) > 50000 AND v_taille > 0 THEN
                v_parts := v_parts || jsonb_build_array(v_courant); v_courant := '{}'::jsonb; v_taille := 0;
            END IF;
            v_courant := jsonb_set(v_courant, ARRAY[t], coalesce(v_courant -> t, '[]'::jsonb) || jsonb_build_array(v_ligne));
            v_taille := v_taille + octet_length(v_ligne::text) + 2;
        END LOOP;
        -- Clés à retirer (inutilisées seulement) : parties à part, comptées elles aussi
        FOR k IN SELECT e.cle FROM referentiel_ecart e
                 WHERE e.officine_id = p_officine AND e.referentiel = t AND e.nature = 'en_trop' AND NOT e.utilisee ORDER BY e.cle LOOP
            IF v_rtaille + octet_length(k) + 6 > 50000 AND v_rtaille > 0 THEN
                v_rparts := v_rparts || jsonb_build_array(v_rcourant); v_rcourant := '{}'::jsonb; v_rtaille := 0;
            END IF;
            v_rcourant := jsonb_set(v_rcourant, ARRAY[t], coalesce(v_rcourant -> t, '[]'::jsonb) || to_jsonb(k));
            v_rtaille := v_rtaille + octet_length(k) + 6;
        END LOOP;
    END LOOP;
    -- Peu de retraits : ils rejoignent la dernière partie de lignes si le total reste sous 50 000 octets
    IF v_courant <> '{}'::jsonb AND v_rcourant <> '{}'::jsonb AND jsonb_array_length(v_rparts) = 0 AND v_taille + v_rtaille <= 50000 THEN
        v_fusion := v_rcourant; v_rcourant := '{}'::jsonb;
    END IF;
    IF v_courant <> '{}'::jsonb THEN v_parts := v_parts || jsonb_build_array(v_courant); END IF;
    IF v_rcourant <> '{}'::jsonb THEN v_rparts := v_rparts || jsonb_build_array(v_rcourant); END IF;
    v_total := jsonb_array_length(v_parts) + jsonb_array_length(v_rparts);
    IF v_total = 0 THEN v_parts := jsonb_build_array('{}'::jsonb); v_total := 1; END IF;
    SELECT * INTO c FROM compte_distant x WHERE x.id = v.compte_id;
    v_auteur := left('titulaire à distance (' || c.identifiant || ')', 100);
    FOR i IN 0 .. v_total - 1 LOOP
        IF i < jsonb_array_length(v_parts) THEN
            v_tables := v_parts -> i; v_retraits := CASE WHEN i = jsonb_array_length(v_parts) - 1 THEN v_fusion ELSE '{}'::jsonb END;
        ELSE
            v_tables := '{}'::jsonb; v_retraits := v_rparts -> (i - jsonb_array_length(v_parts));
        END IF;
        v_donnees := jsonb_build_object('format', 'referentiel-v1', 'version', vv.version, 'source', vv.source, 'partie', i + 1, 'parties', v_total,
                                        'tables', v_tables, 'retraits', v_retraits);
        IF octet_length(v_donnees::text) > 60000 THEN
            RAISE EXCEPTION 'Proposition de référentiels : une partie dépasse 60 000 octets (% octets)', octet_length(v_donnees::text);
        END IF;
        INSERT INTO ordre_central (officine_id, type, cible, attendu, donnees, auteur, expire_le, origine, compte_id)
        VALUES (p_officine, 'referentiel', NULL, '{}'::jsonb, v_donnees, v_auteur, now() + interval '24 hours', 'titulaire', v.compte_id)
        RETURNING id INTO v_id;
        INSERT INTO ordre_central_journal (officine_id, ordre_id, statut, par) VALUES (p_officine, v_id, 'en_attente', v_auteur);
        PERFORM cloud_ordre_publier(v_id);
        n := n + 1;
    END LOOP;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'referentiel_titulaire', 'ok', 'proposition:v' || vv.version);
    PERFORM cloud_journaliser(p_officine, NULL, 'ordre_cree',
        left(format('référentiels géographiques, version %s : %s ordre(s) « referentiel » par l''écran du titulaire, compte n° %s, échéance 24 h',
                    vv.version, n, left(v.compte_id::text, 8)), 500));
    RETURN QUERY SELECT 'ok'::text, n;
END $$;

-- ---- 6. Écrans de l'éditeur (052) : pages bornées (I4 sécurité) ----
CREATE OR REPLACE FUNCTION cloud_ecran_nomrefuse_liste(p_empreinte_jeton text, p_recherche text, p_categorie text, p_page int, p_taille int)
RETURNS TABLE (total bigint, forme text, libelle text, categorie text, ajoute_le timestamptz, par text, reseaux_concernes bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_cle text := cloud_entraide_cle(left(p_recherche, 60));
        v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), n.nom_cle, n.libelle, n.categorie, n.ajoute_le, coalesce(c.nom, 'propriétaire de la base'),
               (SELECT count(*) FROM reseau_entraide e WHERE e.dissous_le IS NULL AND position(n.nom_cle IN e.intitule_cle) > 0)
        FROM reseau_nom_refuse n LEFT JOIN compte_distant c ON c.id = n.compte_id
        WHERE (v_cle = '' OR position(v_cle IN n.nom_cle) > 0) AND (p_categorie IS NULL OR p_categorie = '' OR n.categorie = p_categorie)
        ORDER BY n.libelle, n.nom_cle OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_reference_versions(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, version integer, source text, publiee_le timestamptz, par text, courante boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), h.version, h.source, h.publiee_le, coalesce(c.nom, 'propriétaire de la base'),
               h.version = (SELECT x.version FROM referentiel_version x WHERE x.id = 1)
        FROM referentiel_version_historique h LEFT JOIN compte_distant c ON c.id = h.compte_id
        ORDER BY h.version DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- ---- 7. Droits : rien pour PUBLIC ; mêmes accès qu'avant pour les écrans et l'API (CREATE OR REPLACE garde les droits déjà accordés) ----
REVOKE ALL ON FUNCTION cloud_entraide_membres_actifs(uuid), cloud_ecran_editeur(text), cloud_poste_reseau_groupe(text, text, text, int),
    cloud_poste_reseau_consultations(text, int, int), cloud_entraide_conclure(bigint), cloud_ecran_titulaire_entraide_reseaux(text, uuid),
    cloud_ecran_titulaire_entraide_demandes(text, uuid), cloud_ecran_titulaire_entraide_liste(text, uuid, text, int, int),
    cloud_ecran_titulaire_entraide_quitter(text, uuid, uuid, text), cloud_ecran_titulaire_proposer_referentiel(text, uuid, text),
    cloud_ecran_titulaire_entraide_creer(text, uuid, text, text, text),
    cloud_ecran_nomrefuse_liste(text, text, text, int, int), cloud_ecran_reference_versions(text, int, int) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_reseau_groupe(text, text, text, int), cloud_poste_reseau_consultations(text, int, int) TO pharma_cloud_api;
GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_entraide_reseaux(text, uuid), cloud_ecran_titulaire_entraide_demandes(text, uuid),
    cloud_ecran_titulaire_entraide_liste(text, uuid, text, int, int), cloud_ecran_titulaire_entraide_quitter(text, uuid, uuid, text),
    cloud_ecran_titulaire_proposer_referentiel(text, uuid, text), cloud_ecran_titulaire_entraide_creer(text, uuid, text, text, text),
    cloud_ecran_nomrefuse_liste(text, text, text, int, int), cloud_ecran_reference_versions(text, int, int) TO pharma_cloud_ecrans;
