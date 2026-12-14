using System.Globalization;

namespace Pharma.Outils;

/// <summary>
/// Crée une base NEUVE d'officine : rôle pharma_app, base, structure, référentiel de départ, séparation des rôles (script livré 00_creer_base_officine.ps1).
/// Ne sert JAMAIS à une base existante : si la base existe déjà, la commande refuse et ne supprime rien. Code de sortie : 0 (ou simulation), 1 en cas d'échec.
/// Mots de passe : jamais en paramètre, saisis sans écho, transmis à PostgreSQL par PGPASSWORD du processus enfant seulement.
/// </summary>
public sealed class CreerBaseOfficine : CommandeOutil
{
    private const string RoleApp = "pharma_app";

    public override string Nom => "creer_base_officine";
    public override IReadOnlyList<string> Parametres => ["Base", "Hote", "Port", "CompteAdmin", "SansSeparationRoles", "PgBin", "DossierDepot", "OfficineId", "WhatIf"];

    public override Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct) =>
        OutilsPostgres.PrincipalAsync(c, () => CreerAsync(a, c, ct));

    private static async Task CreerAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var baseNom = a.Obligatoire("Base");
        var hote = a.Texte("Hote", "localhost");
        var port = a.Entier("Port", 5432);
        var compteAdmin = a.Texte("CompteAdmin", "postgres");
        var sansSeparation = a.Drapeau("SansSeparationRoles");
        var simulation = a.Drapeau("WhatIf");
        var depot = a.Texte("DossierDepot");
        if (depot.Length == 0) depot = DossiersScripts.RacineDepot(a);
        var officineImposee = IdentifiantImpose(a.Texte("OfficineId"));

        var pg = new OutilsPostgres(c);
        c.Etape("Contrôles préalables (sans connexion à la base)");
        OutilsPostgres.ControlerNomBase(baseNom);
        pg.Initialiser(a.Texte("PgBin"), hote, port, simulation);

        var dossierInit = Path.Combine(depot, "database", "init", "officine");
        var dossierMigration = Path.Combine(depot, "database", "migration", "officine");
        // Livraison (dossier publié de l'API) : les scripts numérotés sont à plat dans database\, l'init dans database\init\officine
        if (!Directory.Exists(dossierMigration)) dossierMigration = Path.Combine(depot, "database");
        var schema = Path.Combine(dossierInit, "01_schema.sql");
        var seed = Path.Combine(dossierInit, "03_seed_referentiel.sql");
        var scriptFuseau = new FileInfo(Path.Combine(dossierInit, "02_fuseau_horaire.sql"));
        var script111b = Path.Combine(dossierInit, "04_111b_roles_integrite.sql");
        var script163b = Path.Combine(dossierInit, "05_163b_droit_identifiant_base.sql");
        if (!File.Exists(script163b)) throw new ExceptionOutil($"Script introuvable : {script163b}");
        var script166b = Path.Combine(dossierInit, "06_166b_droit_promotion_base.sql");
        if (!File.Exists(script166b)) throw new ExceptionOutil($"Script introuvable : {script166b}");
        var script245b = Path.Combine(dossierInit, "07_245b_connexions_visibles_sonde.sql");
        if (!File.Exists(script245b)) throw new ExceptionOutil($"Script introuvable : {script245b}");
        if (!scriptFuseau.Exists) throw new ExceptionOutil($"Script 083 (fuseau horaire) introuvable dans {dossierMigration}");
        if (!sansSeparation && !File.Exists(script111b)) throw new ExceptionOutil($"Script introuvable : {script111b}");
        var scriptsOfficine = OutilsPostgres.ScriptsNumerotes(dossierMigration);
        OutilsPostgres.ControlerSuiteSansTrou(scriptsOfficine);
        var dernier = scriptsOfficine[^1].Name[..3];
        OutilsPostgres.ControlerEnteteInit(schema, dernier);
        OutilsPostgres.ControlerEnteteInit(seed, dernier);
        c.Ok($"L'init (01_schema.sql, 03_seed_referentiel.sql) couvre les scripts 001 à {dernier} : il est à jour.");
        if (sansSeparation)
            c.Attention($"-SansSeparationRoles : 111b ne sera PAS lancé. Les journaux ne sont pas protégés : {RoleApp} reste propriétaire et peut désactiver les déclencheurs d'immuabilité. À faire avant la vraie mise en service (docs\\scripts-base-de-donnees.md, « 111b »).");

        // Mots de passe (en simulation : aucune saisie, les contrôles qui ont besoin du serveur sont ignorés)
        var connexion = pg.DemanderMotDePasse(compteAdmin, $"Mot de passe PostgreSQL du compte {compteAdmin}");
        string? mdpNouveauRole = null;
        var roleExiste = false;

        if (connexion)
        {
            c.Etape("Contrôles du serveur");
            var version = await pg.ScalaireAsync(compteAdmin, "postgres", "SHOW server_version", ct);
            c.Ok($"PostgreSQL joignable ({hote}:{port}), version {version}, compte {compteAdmin}.");
            var baseExiste = await pg.ScalaireAsync(compteAdmin, "postgres", "SELECT count(*) FROM pg_database WHERE datname = :'base'",
                new Dictionary<string, string> { ["base"] = baseNom }, ct) != "0";
            if (baseExiste) throw new ExceptionOutil($"La base « {baseNom} » existe déjà. Ce script ne crée que des bases NEUVES et ne supprime jamais rien. Pour une base en service : mettre_a_jour_base_officine.ps1.");
            c.Ok($"La base « {baseNom} » n'existe pas.");
            var admin = (await pg.ScalaireAsync(compteAdmin, "postgres", "SELECT rolsuper::text || '|' || rolcreatedb::text || '|' || rolcreaterole::text FROM pg_roles WHERE rolname = current_user", ct)).Split('|');
            if (!sansSeparation && admin[0] != "true") throw new ExceptionOutil($"Le compte {compteAdmin} n'est pas superutilisateur : requis pour la séparation des rôles (111b). Utiliser postgres, ou -SansSeparationRoles pour un essai.");
            if (admin[0] != "true" && admin[1] != "true") throw new ExceptionOutil($"Le compte {compteAdmin} n'a pas le droit de créer une base (CREATEDB).");
            roleExiste = await pg.ScalaireAsync(compteAdmin, "postgres", $"SELECT count(*) FROM pg_roles WHERE rolname = '{RoleApp}'", ct) != "0";
            if (roleExiste) c.Ok($"Le rôle {RoleApp} existe.");
            else
            {
                if (admin[0] != "true" && admin[2] != "true") throw new ExceptionOutil($"Le rôle {RoleApp} n'existe pas et le compte {compteAdmin} ne peut pas le créer.");
                c.Info($"Le rôle {RoleApp} n'existe pas : il sera créé (LOGIN CREATEDB).");
            }
        }
        else c.Simul("Pas de mot de passe disponible : contrôles du serveur (connexion, base absente, rôle) non exécutés.");

        // Mot de passe de pharma_app : à définir (rôle neuf) ou à fournir (init lancé avec ce compte)
        if (connexion && !roleExiste)
        {
            if (simulation) c.Simul($"Le mot de passe du nouveau rôle {RoleApp} serait demandé.");
            else
            {
                var s1 = c.Saisie.DemanderSecret($"Mot de passe à donner au nouveau compte {RoleApp} (12 caractères au moins, propre à cette pharmacie)");
                var s2 = c.Saisie.DemanderSecret("Retapez ce mot de passe");
                if (!string.Equals(s1, s2, StringComparison.Ordinal)) throw new ExceptionOutil("Les deux saisies sont différentes : rien n'a été fait.");
                if (s1.Length < 12) throw new ExceptionOutil("Mot de passe trop court (12 caractères au moins) : rien n'a été fait.");
                mdpNouveauRole = s1;
                pg.RetenirMotDePasse(RoleApp, s1);
            }
        }
        else if (compteAdmin == RoleApp) { if (pg.MotDePasseConnu(compteAdmin)) pg.RetenirMotDePasse(RoleApp, pg.MotDePasse(compteAdmin)); }
        else _ = pg.DemanderMotDePasse(RoleApp, $"Mot de passe PostgreSQL du compte {RoleApp}");

        c.Etape("Création");
        var libelle = $"créer la base « {baseNom} » : rôle {RoleApp}, structure, référentiel" + (sansSeparation ? "" : ", séparation des rôles");
        if (!simulation)
        {
            // 1. rôle
            if (!roleExiste)
            {
                // Le mot de passe voyage par l'entrée standard de psql (jamais sur la ligne de commande), en variable psql (revue n° 110 : jamais
                // collé dans le texte SQL)
                await pg.PsqlAsync(compteAdmin, "postgres", ["-f", "-"], ct, entree: OutilsPostgres.EntreeAvecVariables(
                    $"CREATE ROLE {RoleApp} LOGIN CREATEDB PASSWORD :'mdp';", new Dictionary<string, string> { ["mdp"] = mdpNouveauRole ?? "" }));
                c.Ok($"Rôle {RoleApp} créé (LOGIN, CREATEDB).");
            }
            else if (await pg.ScalaireAsync(compteAdmin, "postgres", $"SELECT rolcreatedb::text FROM pg_roles WHERE rolname = '{RoleApp}'", ct) != "true")
            {
                await pg.PsqlAsync(compteAdmin, "postgres", ["-c", $"ALTER ROLE {RoleApp} CREATEDB"], ct);
                c.Ok($"Droit CREATEDB ajouté à {RoleApp} (restauration depuis l'application).");
            }
            else c.Ok($"Rôle {RoleApp} déjà conforme (CREATEDB).");

            // 2. base
            await pg.PsqlAsync(compteAdmin, "postgres", ["-c", $"CREATE DATABASE \"{baseNom}\" OWNER {RoleApp} ENCODING 'UTF8' TEMPLATE template0"], ct);
            c.Ok($"Base « {baseNom} » créée (propriétaire {RoleApp}, UTF8).");

            // 3 à 5. structure, fuseau, référentiel (compte pharma_app)
            await pg.PsqlAsync(RoleApp, baseNom, ["-f", schema], ct);
            var tables = await pg.ScalaireAsync(RoleApp, baseNom, "SELECT count(*) FROM pg_tables WHERE schemaname = 'public'", ct);
            if (int.Parse(tables, CultureInfo.InvariantCulture) < 10) throw new ExceptionOutil($"01_schema.sql n'a pas créé la structure ({tables} tables seulement).");
            c.Ok($"Structure créée par 01_schema.sql ({tables} tables).");

            await pg.PsqlAsync(RoleApp, baseNom, ["-f", scriptFuseau.FullName], ct);
            c.Ok($"Fuseau horaire : {scriptFuseau.Name}.");

            // Lot MN2 (2026-12-10) : officine qui passe de la version légère au logiciel complet. Son code d'officine est celui du serveur
            // central (donné par l'éditeur) ; il est posé AVANT le référentiel et avant toute donnée, car il ne se modifie plus ensuite
            // (déclencheur du script 128) et chaque ligne synchronisée le porte.
            if (officineImposee is { } imposee)
            {
                var fichier = Path.Combine(Path.GetTempPath(), $"tracodex-officine-{Guid.NewGuid():N}.sql");
                await File.WriteAllTextAsync(fichier, "INSERT INTO sync_parametre (id, officine_id) VALUES (1, :'officine_id'::uuid);\n", ct);
                try { await pg.PsqlAsync(RoleApp, baseNom, ["-v", $"officine_id={imposee:D}", "-f", fichier], ct); }
                finally { File.Delete(fichier); }
                c.Ok($"Code de l'officine posé : {imposee:D} (celui du serveur central).");
            }

            await Afficher(c, await pg.PsqlAsync(RoleApp, baseNom, ["-f", seed], ct));
            c.Ok("Référentiel chargé (03_seed_referentiel.sql).");
            if (officineImposee is { } attendue)
            {
                var pose = await pg.ScalaireAsync(RoleApp, baseNom, "SELECT officine_id::text FROM sync_parametre WHERE id = 1", ct);
                if (!string.Equals(pose, attendue.ToString("D"), StringComparison.OrdinalIgnoreCase))
                    throw new ExceptionOutil($"Code de l'officine de la base : {pose} au lieu de {attendue:D}. La base ne doit pas servir : la supprimer et recommencer.");
                c.Ok("Code de l'officine vérifié après le référentiel.");
            }

            // 6. séparation des rôles
            if (!sansSeparation)
            {
                await Afficher(c, await pg.PsqlAsync(compteAdmin, baseNom, ["-f", script111b], ct));
                c.Ok("Séparation des rôles faite (111b).");
            }
            // 6 bis. droit de lire l'identifiant de la base (163b, superutilisateur, avec ou sans séparation des rôles)
            await Afficher(c, await pg.PsqlAsync(compteAdmin, baseNom, ["-f", script163b], ct));
            c.Ok($"Droit de lire l'identifiant de la base accordé à {RoleApp} (163b).");
            // 6 ter. droit de promouvoir la base (166b, superutilisateur) : promotion automatique du 2e serveur
            await Afficher(c, await pg.PsqlAsync(compteAdmin, baseNom, ["-f", script166b], ct));
            c.Ok($"Droit de promouvoir la base accordé à {RoleApp} (166b).");
            // 6 quater. visibilité des connexions pour la sonde de l'API (245b, superutilisateur)
            await Afficher(c, await pg.PsqlAsync(compteAdmin, baseNom, ["-f", script245b], ct));
            c.Ok($"Fonction de visibilité des connexions créée pour {RoleApp} (245b).");

            // 7. vérifications finales
            c.Etape("Vérifications finales");
            var tz = await pg.ScalaireAsync(RoleApp, baseNom, "SHOW timezone", ct);
            if (tz != "Africa/Algiers") throw new ExceptionOutil($"Fuseau de la base : « {tz} » au lieu de Africa/Algiers.");
            c.Ok($"Fuseau horaire de la base : {tz}.");

            var comptes = new Dictionary<string, int>();
            foreach (var t in new[] { "wilaya", "daira", "commune", "region", "role", "utilisateur", "vente" })
                comptes[t] = int.Parse(await pg.ScalaireAsync(RoleApp, baseNom, $"SELECT count(*) FROM {t}", ct), CultureInfo.InvariantCulture);
            if (comptes["wilaya"] < 69) throw new ExceptionOutil($"Référentiel incomplet : {comptes["wilaya"]} wilaya(s), 69 au moins attendues.");
            // Référentiel géographique (script 180) : 548 daïras, 1 541 communes, 5 régions, chaque wilaya rattachée à une région
            var sansRegion = int.Parse(await pg.ScalaireAsync(RoleApp, baseNom, "SELECT count(*) FROM wilaya WHERE region_code IS NULL", ct), CultureInfo.InvariantCulture);
            if (comptes["daira"] < 548 || comptes["commune"] < 1541 || comptes["region"] != 5 || sansRegion != 0)
                throw new ExceptionOutil($"Référentiel géographique incomplet : daira={comptes["daira"]} (548), commune={comptes["commune"]} (1541), region={comptes["region"]} (5), wilaya sans région={sansRegion} (0).");
            if (comptes["role"] < 1 || comptes["utilisateur"] < 1) throw new ExceptionOutil($"Référentiel incomplet : role={comptes["role"]}, utilisateur={comptes["utilisateur"]}.");
            if (comptes["vente"] != 0) throw new ExceptionOutil($"La base n'est pas vierge : {comptes["vente"]} vente(s).");
            c.Ok($"Comptages : wilaya={comptes["wilaya"]}, daira={comptes["daira"]}, commune={comptes["commune"]}, region={comptes["region"]}, role={comptes["role"]}, utilisateur={comptes["utilisateur"]}, vente=0.");

            // lecture et écriture par pharma_app (écriture annulée)
            var ecr = await pg.ScalaireAsync(RoleApp, baseNom, "BEGIN; WITH u AS (UPDATE utilisateur SET identifiant = identifiant WHERE id = (SELECT min(id) FROM utilisateur) RETURNING 1) SELECT count(*) FROM u; ROLLBACK;", ct);
            if (ecr != "1") throw new ExceptionOutil($"{RoleApp} ne peut pas écrire dans la base (résultat « {ecr} »).");
            c.Ok($"{RoleApp} lit et écrit (écriture d'essai annulée).");

            var proprietaireBase = await pg.ScalaireAsync(RoleApp, baseNom, "SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname = current_database()", ct);
            if (!sansSeparation)
            {
                var restants = await pg.ScalaireAsync(RoleApp, baseNom, $"SELECT count(*) FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner WHERE r.rolname = '{RoleApp}' AND c.relnamespace = 'public'::regnamespace", ct);
                if (restants != "0") throw new ExceptionOutil($"objets_encore_a_pharma_app = {restants} (0 attendu) : séparation des rôles incomplète.");
                if (proprietaireBase != "pharma_proprietaire") throw new ExceptionOutil($"Propriétaire de la base : {proprietaireBase} (pharma_proprietaire attendu).");
                var peutModifier = await pg.ScalaireAsync(RoleApp, baseNom, $"SELECT has_table_privilege('{RoleApp}', 'journal_audit', 'UPDATE')::text", ct);
                if (peutModifier != "false") throw new ExceptionOutil($"{RoleApp} peut encore modifier journal_audit : séparation des rôles inefficace.");
                // Revue n° 10 : la reprise de l'ancien logiciel écrit dans le schéma import (111b y accorde les droits)
                var peutReprendre = await pg.ScalaireAsync(RoleApp, baseNom, $"SELECT (has_schema_privilege('{RoleApp}', 'import', 'USAGE') AND coalesce((SELECT has_table_privilege('{RoleApp}', c.oid, 'INSERT') FROM pg_class c WHERE c.relnamespace = 'import'::regnamespace AND c.relname = 'session'), false))::text", ct);
                if (peutReprendre != "true") throw new ExceptionOutil($"{RoleApp} n'a pas les droits sur le schéma import : la reprise de l'ancien logiciel échouerait (111b incomplet).");
                c.Ok($"objets_encore_a_pharma_app = 0 ; propriétaire = pharma_proprietaire ; {RoleApp} ne peut plus modifier les journaux ; schéma import accessible.");
            }
            else c.Attention($"Rôles NON séparés (propriétaire de la base : {proprietaireBase}). Journaux non protégés.");

            c.Etape("Résumé");
            c.Info($"Base « {baseNom} » créée et vérifiée. Compte de départ : titulaire (mot de passe provisoire indiqué par le référentiel, à changer à la première connexion).");
            c.Info($"Séparation des rôles : {(sansSeparation ? "NON FAITE" : "faite")}. Script 101b : jamais lancé.");
            c.Info("Suite : parcours A, étape 4 (API). Les scripts suivants se lanceront avec mettre_a_jour_base_officine.ps1.");
        }
        else
        {
            c.Sortie.EcrireLigne($"Simulation (-WhatIf) : {libelle} sur serveur {hote}:{port}", CouleurSortie.Jaune);
            c.Simul($"Rôle {RoleApp} : {(roleExiste ? "déjà présent" : "à créer (LOGIN CREATEDB)")}");
            c.Simul($"CREATE DATABASE {baseNom} OWNER {RoleApp} ENCODING 'UTF8' TEMPLATE template0 (compte {compteAdmin})");
            c.Simul($"{schema} (compte {RoleApp})");
            c.Simul($"{scriptFuseau.Name} (compte {RoleApp})");
            if (officineImposee is { } o) c.Simul($"Code de l'officine posé avant le référentiel : {o:D} (serveur central)");
            c.Simul($"{seed} (compte {RoleApp})");
            if (!sansSeparation) c.Simul($"04_111b_roles_integrite.sql (compte {compteAdmin}, superutilisateur)");
            c.Simul($"05_163b_droit_identifiant_base.sql (compte {compteAdmin}, superutilisateur)");
            c.Simul($"06_166b_droit_promotion_base.sql (compte {compteAdmin}, superutilisateur)");
            c.Simul($"07_245b_connexions_visibles_sonde.sql (compte {compteAdmin}, superutilisateur)");
            c.Simul("Vérifications finales : fuseau, comptages, lecture et écriture, objets_encore_a_pharma_app = 0");
        }
    }

    /// <summary>
    /// Code d'officine imposé (paramètre -OfficineId, lot MN2) : vide = tiré au hasard par la base comme avant ; sinon un uuid non nul,
    /// sous la forme donnée par l'écran « Passage au logiciel complet » du central.
    /// </summary>
    public static Guid? IdentifiantImpose(string? texte)
    {
        if (string.IsNullOrWhiteSpace(texte)) return null;
        if (!Guid.TryParseExact(texte.Trim(), "D", out var g) || g == Guid.Empty)
            throw new ExceptionOutil("-OfficineId : code de l'officine attendu sous la forme xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx (écran « Passage au logiciel complet » du serveur central).");
        return g;
    }

    private static Task Afficher(ContexteOutil c, SortiePg r)
    {
        foreach (var l in r.Lignes.Where(l => l.Length > 0)) c.Info(l);
        return Task.CompletedTask;
    }
}

/// <summary>Emplacements déduits du dossier du script qui appelle l'outil (transmis par le script livré : -DossierScript).</summary>
public static class DossiersScripts
{
    public const string Parametre = "DossierScript";

    /// <summary>Racine de la livraison : deux niveaux au-dessus du script (scripts\mep\x.ps1 vers la racine). Sans information : le dossier courant.</summary>
    public static string RacineDepot(ArgumentsOutil a)
    {
        var dossier = a.Texte(Parametre).TrimEnd('\\', '/');
        if (dossier.Length == 0) return Directory.GetCurrentDirectory();
        // Script du dépôt rangé avec son init (database/init/officine/x.ps1) : la racine est trois niveaux plus haut
        if (string.Equals(Path.GetFileName(dossier), "officine", StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetFileName(Path.GetDirectoryName(dossier)), "init", StringComparison.OrdinalIgnoreCase))
        {
            var racine = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(dossier)));
            if (racine is not null) return racine;
        }
        var parent = Path.GetDirectoryName(dossier);
        return (parent is null ? null : Path.GetDirectoryName(parent)) ?? dossier;
    }
}
