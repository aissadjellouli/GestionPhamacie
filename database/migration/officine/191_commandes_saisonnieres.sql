-- =====================================================================
-- 191 -- Commandes intelligentes selon les saisons (demande du titulaire, « go stock saisonnier », 2026-11-29)
--   Le réassort tient compte des saisons (Ramadan, été, hiver, et d'autres que le titulaire active) : un produit dont les ventes montent
--   en saison est suggéré à la commande AVANT la saison, d'après les ventes de l'officine (coefficient de saison = ventes journalières de
--   la saison ÷ moyenne journalière de l'année), ou d'après un coefficient réglé par famille de produits quand l'historique manque
--   (après une reprise). Jamais de valeur inventée : sans historique ni coefficient réglé, aucune suggestion saisonnière pour ce produit.
--   Le calcul est fait par l'application ; la base ne garde que les réglages (aucune donnée de patient, aucune vente copiée) :
--   * parametre_saison : une ligne ; bornes des coefficients (0,50 à 3,00), avance par défaut (30 jours), majoration pour rupture chez
--     les grossistes (script 116), nombre d'années d'historique, ventes minimales sur les 12 mois de référence ;
--   * saison : les saisons proposées (désactivées par défaut sauf Ramadan, été et hiver), dates fixes (mois et jour) ou mobiles (jour
--     d'un événement hégirien : le calcul des dates est fait par l'application avec le calendrier Umm al-Qura de .NET), avance propre
--     à la saison (vide : avance par défaut) ;
--   * saison_correction : jour réel d'un événement mobile une année donnée (annonce officielle), qui remplace la date calculée ;
--   * saison_famille_coefficient : coefficient réglé par le titulaire pour une saison et une famille de produits (catégorie de produit
--     ou classe suivie), utilisé seulement sans historique suffisant.
--   v_etat_stock et la commande suggérée habituelle ne changent pas : la saison ajoute des produits à la liste « À commander » et relève
--   une quantité, jamais ne la baisse.
--   Classement sync_table : « jamais » pour les quatre tables (réglages propres à l'officine, dates annoncées et coefficients de sa
--   clientèle ; aucun besoin au central ; une table qui deviendrait montante se classe par un script ultérieur).
--   Retour arrière : database/migration/officine/retour/191_commandes_saisonnieres_retour.sql (retire les quatre tables ; seuls des réglages sont perdus).
-- Idempotent et rejouable sur une base plus récente. A exécuter après 190_rapport_reprise.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

-- ---- 1. Réglages généraux (une ligne) ---------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS parametre_saison (
    id                     integer      NOT NULL DEFAULT 1,
    coefficient_min        numeric(5,2) NOT NULL DEFAULT 0.50,
    coefficient_max        numeric(5,2) NOT NULL DEFAULT 3.00,
    avance_defaut_jours    integer      NOT NULL DEFAULT 30,
    rupture_fenetre_jours  integer      NOT NULL DEFAULT 365,
    rupture_plafond_jours  integer      NOT NULL DEFAULT 30,
    annees_historique      integer      NOT NULL DEFAULT 3,
    ventes_min_reference   integer      NOT NULL DEFAULT 6,
    modifie_le             timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT parametre_saison_pkey PRIMARY KEY (id),
    CONSTRAINT parametre_saison_id_check CHECK (id = 1),
    CONSTRAINT ck_parametre_saison_coefficients CHECK (coefficient_min > 0 AND coefficient_min <= 1 AND coefficient_max >= 1 AND coefficient_max <= 20),
    CONSTRAINT ck_parametre_saison_avance CHECK (avance_defaut_jours BETWEEN 0 AND 120),
    CONSTRAINT ck_parametre_saison_rupture CHECK (rupture_fenetre_jours BETWEEN 1 AND 1095 AND rupture_plafond_jours BETWEEN 0 AND 120),
    CONSTRAINT ck_parametre_saison_historique CHECK (annees_historique BETWEEN 1 AND 5 AND ventes_min_reference >= 1)
);
COMMENT ON TABLE parametre_saison IS 'Réglages des commandes saisonnières (script 191) : bornes des coefficients, avance par défaut, majoration pour rupture chez les grossistes, années d''historique, ventes minimales de référence';
COMMENT ON COLUMN parametre_saison.coefficient_min IS 'Borne basse du coefficient de saison (une vente exceptionnelle ne le fait pas descendre plus bas)';
COMMENT ON COLUMN parametre_saison.coefficient_max IS 'Borne haute du coefficient de saison (une vente exceptionnelle ne le fait pas monter plus haut)';
COMMENT ON COLUMN parametre_saison.avance_defaut_jours IS 'Avance de préparation d''une saison avant son début (30 jours : environ 1 mois), allongée par produit selon les ruptures et le délai du grossiste';
COMMENT ON COLUMN parametre_saison.rupture_fenetre_jours IS 'Les ruptures chez les grossistes des N derniers jours allongent l''avance du produit';
COMMENT ON COLUMN parametre_saison.rupture_plafond_jours IS 'Allongement maximal de l''avance dû à une rupture chez un grossiste';
COMMENT ON COLUMN parametre_saison.annees_historique IS 'Nombre de saisons passées (années précédentes) prises en compte pour le coefficient d''un produit';
COMMENT ON COLUMN parametre_saison.ventes_min_reference IS 'Boîtes vendues au moins sur les 12 mois de référence d''une année pour que son coefficient compte (sinon : historique insuffisant)';
INSERT INTO parametre_saison (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- ---- 2. Saisons -------------------------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS saison (
    code          text        NOT NULL,
    libelle       text        NOT NULL,
    description   text,
    actif         boolean     NOT NULL DEFAULT false,
    type_dates    text        NOT NULL,
    debut_mois    smallint,
    debut_jour    smallint,
    fin_mois      smallint,
    fin_jour      smallint,
    evenement     text,
    decalage_jours integer,
    duree_jours   integer,
    avance_jours  integer,
    ordre         integer     NOT NULL DEFAULT 0,
    modifie_le    timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT saison_pkey PRIMARY KEY (code),
    CONSTRAINT ck_saison_code CHECK (code ~ '^[a-z0-9_]{2,40}$'),
    CONSTRAINT ck_saison_type CHECK (type_dates IN ('fixe', 'mobile')),
    CONSTRAINT ck_saison_fixe CHECK (type_dates <> 'fixe' OR COALESCE(
        debut_mois BETWEEN 1 AND 12 AND debut_jour BETWEEN 1 AND 31 AND fin_mois BETWEEN 1 AND 12 AND fin_jour BETWEEN 1 AND 31
        AND evenement IS NULL AND decalage_jours IS NULL AND duree_jours IS NULL, false)),
    CONSTRAINT ck_saison_mobile CHECK (type_dates <> 'mobile' OR COALESCE(
        evenement IN ('ramadan', 'aid_adha', 'hadj') AND decalage_jours BETWEEN -120 AND 120 AND duree_jours BETWEEN 1 AND 120
        AND debut_mois IS NULL AND debut_jour IS NULL AND fin_mois IS NULL AND fin_jour IS NULL, false)),
    CONSTRAINT ck_saison_avance CHECK (avance_jours IS NULL OR avance_jours BETWEEN 0 AND 120)
);
COMMENT ON TABLE saison IS 'Saisons de vente (script 191) : dates fixes (mois et jour, un jour absent du mois est ramené à son dernier jour) ou mobiles (jour d''un événement hégirien + décalage, durée) ; avance propre à la saison (vide : avance par défaut)';
COMMENT ON COLUMN saison.type_dates IS 'fixe : debut/fin en mois et jour (la fin avant le début passe l''année) ; mobile : evenement (ramadan = 1er jour du mois de Ramadan, aid_adha = 10 Dhou al-Hijja, hadj = 1er Dhou al-Hijja), decalage_jours depuis cet événement, duree_jours';
COMMENT ON COLUMN saison.actif IS 'Désactivée par défaut, sauf Ramadan, été et hiver : une saison inactive ne produit ni suggestion ni alerte';

-- Saisons proposées : valeurs de départ ; jamais écrasées si le titulaire les a modifiées
INSERT INTO saison (code, libelle, description, actif, type_dates, debut_mois, debut_jour, fin_mois, fin_jour, evenement, decalage_jours, duree_jours, ordre) VALUES
    ('ramadan',   'Ramadan',                          'Mois de Ramadan (date calculée par le calendrier hégirien, à corriger selon l''annonce officielle) : troubles digestifs (acidité, reflux), hydratation, vitamines, produits pour diabétiques et hypertendus dont les horaires de prise changent.', true,  'mobile', NULL, NULL, NULL, NULL, 'ramadan', 0, 30, 10),
    ('ete',       'Été',                              'Juin à août : chaleur, soleil, voyages ; solaires, après-soleil, hydratation, antidiarrhéiques, antihistaminiques, répulsifs, produits de voyage.', true,  'fixe', 6, 1, 8, 31, NULL, NULL, NULL, 20),
    ('hiver',     'Hiver',                            'Décembre à février : rhumes, grippe, toux, maux de gorge ; antipyrétiques, antitussifs, vitamines, produits pour le nez et la gorge.', true,  'fixe', 12, 1, 2, 29, NULL, NULL, NULL, 30),
    ('aid_adha',  'Aïd el-Adha',                      'Semaine de l''Aïd (date calculée, à corriger selon l''annonce officielle) : troubles digestifs après les repas, tension et diabète déséquilibrés, petites coupures.', false, 'mobile', NULL, NULL, NULL, NULL, 'aid_adha', -7, 10, 40),
    ('rentree',   'Rentrée scolaire',                 'Septembre : poux et infections de la rentrée, vitamines et fortifiants des enfants, produits d''hygiène.', false, 'fixe', 9, 1, 9, 30, NULL, NULL, NULL, 50),
    ('printemps', 'Printemps et pollens',             'Mars à mai : allergies aux pollens ; antihistaminiques, collyres, sprays nasaux.', false, 'fixe', 3, 1, 5, 31, NULL, NULL, NULL, 60),
    ('hadj_omra', 'Départs au hadj et à la omra',     'Mois qui précède le hadj (date calculée, à corriger selon l''annonce officielle) : trousse de voyage, antidiarrhéiques, antalgiques, produits pour les pieds, désinfectants, masques.', false, 'mobile', NULL, NULL, NULL, NULL, 'hadj', -35, 30, 70),
    ('examens',   'Examens (baccalauréat)',           'Mi-mai à fin juin : révisions et examens ; vitamines, magnésium, produits contre la fatigue et le stress.', false, 'fixe', 5, 15, 6, 20, NULL, NULL, NULL, 80)
ON CONFLICT (code) DO NOTHING;

-- ---- 3. Correction d'un événement mobile (annonce officielle) ---------------------------------------------------------
CREATE TABLE IF NOT EXISTS saison_correction (
    saison_code       text        NOT NULL,
    annee_hegirienne  integer     NOT NULL,
    jour_evenement    date        NOT NULL,
    modifie_le        timestamptz NOT NULL DEFAULT now(),
    modifie_par       bigint,
    CONSTRAINT saison_correction_pkey PRIMARY KEY (saison_code, annee_hegirienne),
    CONSTRAINT ck_saison_correction_annee CHECK (annee_hegirienne BETWEEN 1300 AND 1600),
    CONSTRAINT saison_correction_saison_code_fkey FOREIGN KEY (saison_code) REFERENCES saison (code) ON DELETE CASCADE,
    CONSTRAINT saison_correction_modifie_par_fkey FOREIGN KEY (modifie_par) REFERENCES utilisateur (id)
);
COMMENT ON TABLE saison_correction IS 'Jour réel de l''événement d''une saison mobile pour une année hégirienne (annonce officielle), à la place du jour calculé (script 191) ; la fenêtre de la saison s''en déduit par son décalage et sa durée';
CREATE INDEX IF NOT EXISTS ix_saison_correction_modifie_par ON saison_correction (modifie_par);

-- ---- 4. Coefficients par famille (sans historique suffisant) ----------------------------------------------------------
CREATE TABLE IF NOT EXISTS saison_famille_coefficient (
    id              bigint GENERATED ALWAYS AS IDENTITY,
    saison_code     text         NOT NULL,
    categorie_code  text,
    classe_code     text,
    coefficient     numeric(5,2) NOT NULL,
    modifie_le      timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT saison_famille_coefficient_pkey PRIMARY KEY (id),
    CONSTRAINT ck_saison_famille_une CHECK ((categorie_code IS NULL) <> (classe_code IS NULL)),
    CONSTRAINT ck_saison_famille_coefficient CHECK (coefficient > 0 AND coefficient <= 20),
    CONSTRAINT saison_famille_coefficient_saison_code_fkey FOREIGN KEY (saison_code) REFERENCES saison (code) ON DELETE CASCADE,
    CONSTRAINT saison_famille_coefficient_categorie_code_fkey FOREIGN KEY (categorie_code) REFERENCES categorie_produit (code) ON DELETE CASCADE,
    CONSTRAINT saison_famille_coefficient_classe_code_fkey FOREIGN KEY (classe_code) REFERENCES classe_suivie (code) ON DELETE CASCADE
);
COMMENT ON TABLE saison_famille_coefficient IS 'Coefficient de saison réglé par le titulaire pour une famille de produits (catégorie de produit ou classe suivie), utilisé seulement quand l''historique de ventes du produit ne suffit pas (script 191) ; aucune valeur de départ';
CREATE UNIQUE INDEX IF NOT EXISTS ux_saison_famille_categorie ON saison_famille_coefficient (saison_code, categorie_code) WHERE categorie_code IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_saison_famille_classe ON saison_famille_coefficient (saison_code, classe_code) WHERE classe_code IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_saison_famille_categorie ON saison_famille_coefficient (categorie_code);
CREATE INDEX IF NOT EXISTS ix_saison_famille_classe ON saison_famille_coefficient (classe_code);

-- ---- 5. Classement de la synchronisation : jamais ---------------------------------------------------------------------
-- Même forme que le script 186 (lue par le générateur du miroir du central)
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('parametre_saison', 'jamais', '{id}', '{}', '{}', false, 'Réglages des commandes saisonnières, propres à l''officine, script 191'),
    ('saison', 'jamais', '{code}', '{}', '{}', false, 'Saisons de vente et leurs dates, propres à l''officine, script 191'),
    ('saison_correction', 'jamais', '{saison_code,annee_hegirienne}', '{}', '{}', false, 'Dates annoncées des saisons mobiles, propres à l''officine, script 191'),
    ('saison_famille_coefficient', 'jamais', '{id}', '{}', '{}', false, 'Coefficients de saison par famille de produits, propres à l''officine, script 191')
ON CONFLICT (nom_table) DO NOTHING;
