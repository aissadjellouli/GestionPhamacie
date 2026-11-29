-- =====================================================================
-- Tests du script 187 (saut des numéros R-, RC-, RG-, BS- à la promotion) et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, après le script 164, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/187_bascule_saut_sequences_tests.sql
-- Un setval de séquence n'est pas annulé par ROLLBACK : la base jetable en garde la trace (sans effet sur les tests).
-- =====================================================================
BEGIN;

\ir ../migration/187_bascule_saut_sequences.sql
\ir ../migration/187_bascule_saut_sequences.sql

DO $$
BEGIN
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_bascule_saut_compteur' AND conrelid = 'bascule_saut'::regclass) LIKE '%bon_sortie%',
        'les quatre nouveaux compteurs doivent être admis';
END $$;

-- Départ connu pour chaque séquence
SELECT setval('seq_numero_retour', 5, true), setval('seq_numero_recu', 6, true), setval('seq_numero_reglement_fournisseur', 7, true), setval('seq_numero_bon_sortie', 8, true) \gset

-- Première note : rien ne saute
DO $$
DECLARE r record;
BEGIN
    SELECT * INTO r FROM bascule_saut_promotion(1);
    ASSERT NOT r.saut_fait, 'la première note ne saute rien';
    ASSERT (SELECT last_value FROM seq_numero_retour) = 5, 'séquence des retours inchangée à la première note';
END $$;

-- Promotion : +1 000 sur chacune des quatre séquences, notées, journalisées ; une seule fois
DO $$
DECLARE r record;
BEGIN
    SELECT * INTO r FROM bascule_saut_promotion(2);
    ASSERT r.saut_fait AND r.compteurs_sautes >= 8, format('au moins 8 sauts attendus (4 + 4 séquences), obtenu %s', r.compteurs_sautes);
    ASSERT (SELECT last_value FROM seq_numero_retour) = 1005, 'R- : +1 000';
    ASSERT (SELECT last_value FROM seq_numero_recu) = 1006, 'RC- : +1 000';
    ASSERT (SELECT last_value FROM seq_numero_reglement_fournisseur) = 1007, 'RG- : +1 000';
    ASSERT (SELECT last_value FROM seq_numero_bon_sortie) = 1008, 'BS- : +1 000';
    ASSERT (SELECT count(*) FROM bascule_saut s JOIN bascule_promotion p ON p.id = s.promotion_id
            WHERE p.timeline = 2 AND s.compteur IN ('retour', 'recu', 'reglement', 'bon_sortie') AND s.reserve = 1000) = 4, 'quatre sauts notés, réserve 1 000';
    ASSERT (SELECT ancienne || '>' || nouvelle FROM bascule_saut WHERE compteur = 'recu') = '6>1006', 'ancienne et nouvelle valeur des reçus';
    ASSERT (SELECT count(*) FROM journal_audit WHERE action = 'saut_compteur_bascule' AND details ->> 'compteur' IN ('retour', 'recu', 'reglement', 'bon_sortie')) = 4,
        'journal des actions : quatre sauts de séquences';
    ASSERT prochain_numero_retour() = 'R-001006', 'le prochain retour suit la réserve';
    SELECT * INTO r FROM bascule_saut_promotion(2);
    ASSERT NOT r.saut_fait, 'relance : pas de second saut';
    ASSERT (SELECT last_value FROM seq_numero_recu) = 1006, 'rien ne bouge à la relance';
END $$;

-- Retour refusé après un saut (trace à conserver)
SAVEPOINT avant_retour;
\set ON_ERROR_STOP off
\ir ../migration/retour/187_bascule_saut_sequences_retour.sql
\set retour_en_erreur :ERROR
\set ON_ERROR_STOP on
ROLLBACK TO SAVEPOINT avant_retour;
\if :retour_en_erreur
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour arrière aurait dû être refusé après un saut des séquences'; END $$;
\endif

ROLLBACK;
