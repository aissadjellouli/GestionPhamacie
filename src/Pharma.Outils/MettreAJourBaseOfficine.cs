using System.Diagnostics;
using System.Globalization;

namespace Pharma.Outils;

/// <summary>
/// Met à jour la base d'une officine EN SERVICE : sauvegarde obligatoire, puis tous les scripts numérotés rejoués dans l'ordre, depuis le script 001
/// (script livré mettre_a_jour_base_officine.ps1). Ne lance jamais 01_schema.sql, clean.sql ni 101b.
/// </summary>
public sealed class MettreAJourBaseOfficine : CommandeOutil
{
    private const string RoleApp = "pharma_app";
    private const string RoleProprietaire = "pharma_proprietaire";

    public override string Nom => "mettre_a_jour_base_officine";
    public override IReadOnlyList<string> Parametres =>
    [
        "Base", "DossierSauvegarde", "Hote", "Port", "CompteSuperUtilisateur", "NomService", "SansControleService", "SeparerRoles",
        "ContinuerMalgreConflitsChifa", "ScriptDepart", "DossierMigration", "Script111b", "Script163b", "SansDroitIdentifiantBase",
        "Script166b", "SansDroitPromotion", "Script245b", "SansVisibiliteConnexions", "PgBin", "DossierDepot", "WhatIf",
    ];

    public override Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct) =>
        OutilsPostgres.PrincipalAsync(c, () => MettreAJourAsync(a, c, ct));

    private enum EtatRoles { Separee, NonSeparee, Incoherent }

    private static async Task<(EtatRoles Etat, string Texte)> LireEtatRolesAsync(OutilsPostgres pg, string baseNom, CancellationToken ct)
    {
        var proprioBase = await pg.ScalaireAsync(RoleApp, baseNom, "SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname = current_database()", ct);
        var roleExiste = await pg.ScalaireAsync(RoleApp, baseNom, $"SELECT count(*) FROM pg_roles WHERE rolname = '{RoleProprietaire}'", ct) != "0";
        var parApp = int.Parse(await pg.ScalaireAsync(RoleApp, baseNom, $"SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tableowner = '{RoleApp}'", ct), CultureInfo.InvariantCulture);
        var parProprio = int.Parse(await pg.ScalaireAsync(RoleApp, baseNom, $"SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tableowner = '{RoleProprietaire}'", ct), CultureInfo.InvariantCulture);
        var texte = $"rôle {RoleProprietaire} : {(roleExiste ? "présent" : "absent")} ; propriétaire de la base : {proprioBase} ; tables à {RoleApp} : {parApp} ; tables à {RoleProprietaire} : {parProprio}";
        var etat = EtatRoles.Incoherent;
        if (roleExiste && proprioBase == RoleProprietaire && parApp == 0 && parProprio > 0) etat = EtatRoles.Separee;
        else if (proprioBase != RoleProprietaire && parProprio == 0) etat = EtatRoles.NonSeparee;
        return (etat, texte);
    }

    /// <summary>Contrôle en lecture seule des n° de facture Chifa (manuel, parcours B). Retourne les familles d'anomalies trouvées et leurs lignes.</summary>
    private static async Task<List<(string Titre, List<string> Lignes)>> LireConflitsChifaAsync(OutilsPostgres pg, string baseNom, string compte, string? role, CancellationToken ct)
    {
        (string Titre, string Sql)[] requetes =
        [
            ("N° de facture Chifa non conformes (8 chiffres)", "SELECT id, numero, date_vente, chifa_facture, num_facture_chifa FROM vente WHERE chifa_facture !~ '^[0-9]{8}$' OR num_facture_chifa !~ '^[0-9]{8}$' ORDER BY id"),
            ("Conflits : les deux colonnes remplies et différentes", "SELECT id, numero, date_vente, num_facture_chifa, chifa_facture FROM vente WHERE num_facture_chifa IS NOT NULL AND chifa_facture IS NOT NULL AND btrim(num_facture_chifa) <> btrim(chifa_facture) ORDER BY id"),
            ("Recopie impossible : n° déjà porté par une autre vente non annulée", "SELECT v.id, v.numero, v.num_facture_chifa, a.numero AS deja_sur FROM vente v JOIN vente a ON a.id <> v.id AND a.statut <> 'annulee' AND a.chifa_facture = btrim(v.num_facture_chifa) WHERE v.chifa_facture IS NULL AND v.statut <> 'annulee'"),
        ];
        var trouve = new List<(string, List<string>)>();
        foreach (var (titre, sql) in requetes)
        {
            var r = await pg.PsqlAsync(compte, baseNom, ["-A", "-F", " | ", "-P", "footer=off", "-c", sql], ct, role);
            var lignes = r.Lignes.Where(l => l != "").ToList();
            if (lignes.Count > 1) trouve.Add((titre, lignes));
        }
        return trouve;
    }

    private static async Task MettreAJourAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var chrono = Stopwatch.StartNew();
        var baseNom = a.Obligatoire("Base");
        var dossierSauvegarde = a.Obligatoire("DossierSauvegarde");
        var hote = a.Texte("Hote", "localhost");
        var port = a.Entier("Port", 5432);
        var superCompte = a.Texte("CompteSuperUtilisateur", "postgres");
        var nomService = a.Texte("NomService", "Tracodex API");
        var sansControleService = a.Drapeau("SansControleService");
        var separerRoles = a.Drapeau("SeparerRoles");
        var continuerChifa = a.Drapeau("ContinuerMalgreConflitsChifa");
        var scriptDepart = a.Entier("ScriptDepart", 0);
        var sansDroitIdentifiant = a.Drapeau("SansDroitIdentifiantBase");
        var sansDroitPromotion = a.Drapeau("SansDroitPromotion");
        var sansVisibiliteConnexions = a.Drapeau("SansVisibiliteConnexions");
        var simulation = a.Drapeau("WhatIf");
        var depot = a.Texte("DossierDepot");
        if (depot.Length == 0) depot = DossiersScripts.RacineDepot(a);
        var dossierMigration = a.Texte("DossierMigration");
        if (dossierMigration.Length == 0) dossierMigration = Path.Combine(depot, "database", "migration", "officine");

        var pg = new OutilsPostgres(c);
        c.Etape("Contrôles préalables (sans connexion à la base)");
        OutilsPostgres.ControlerNomBase(baseNom);
        pg.Initialiser(a.Texte("PgBin"), hote, port, simulation);

        var scripts = OutilsPostgres.ScriptsNumerotes(dossierMigration);
        OutilsPostgres.ControlerSuiteSansTrou(scripts);
        c.Ok($"{scripts.Count} scripts numérotés dans {dossierMigration} (du {scripts[0].Name[..3]} au {scripts[^1].Name[..3]}).");

        string Chercher(string param, string nomFichier)
        {
            var donne = a.Texte(param);
            if (donne.Length > 0) return donne;
            var p = Path.Combine(dossierMigration, "init", "officine", nomFichier);
            return File.Exists(p) ? p : Path.Combine(depot, "database", "init", "officine", nomFichier);
        }
        var script111b = Chercher("Script111b", "04_111b_roles_integrite.sql");
        var script163b = Chercher("Script163b", "05_163b_droit_identifiant_base.sql");
        var script166b = Chercher("Script166b", "06_166b_droit_promotion_base.sql");
        if (!sansDroitPromotion && !File.Exists(script166b)) throw new ExceptionOutil($"Script 166b introuvable ({script166b}). Le copier depuis le dépôt (il n'est pas dans le dossier publié), préciser -Script166b ou donner -SansDroitPromotion.");
        var script245b = Chercher("Script245b", "07_245b_connexions_visibles_sonde.sql");
        if (!sansVisibiliteConnexions && !File.Exists(script245b)) throw new ExceptionOutil($"Script 245b introuvable ({script245b}). Le copier depuis le dépôt (il n'est pas dans le dossier publié), préciser -Script245b ou donner -SansVisibiliteConnexions.");
        if (!sansDroitIdentifiant && !File.Exists(script163b)) throw new ExceptionOutil($"Script 163b introuvable ({script163b}). Le copier depuis le dépôt (il n'est pas dans le dossier publié), préciser -Script163b ou donner -SansDroitIdentifiantBase.");
        if (separerRoles && !File.Exists(script111b)) throw new ExceptionOutil($"-SeparerRoles : script 111b introuvable ({script111b}). Le copier depuis le dépôt (il n'est pas dans le dossier publié) ou préciser -Script111b.");

        if (sansControleService) c.Attention("-SansControleService : le service de l'API n'est pas contrôlé (essai sur une copie seulement).");
        else
        {
            var etatService = await ServicesWindows.EtatAsync(c, nomService, ct);
            if (etatService is null) throw new ExceptionOutil($"Service « {nomService} » introuvable. Si ce n'est pas le PC serveur de l'officine (essai sur une copie), ajouter -SansControleService.");
            if (etatService != "Stopped") throw new ExceptionOutil($"Le service « {nomService} » est {etatService}. L'arrêter (Stop-Service \"{nomService}\") puis relancer.");
            c.Ok($"Service « {nomService} » arrêté.");
        }

        var connexion = pg.DemanderMotDePasse(RoleApp, $"Mot de passe PostgreSQL du compte {RoleApp}");
        (EtatRoles Etat, string Texte)? etat = null;
        if (connexion)
        {
            c.Etape("État de la base");
            var version = await pg.ScalaireAsync(RoleApp, baseNom, "SHOW server_version", ct);
            c.Ok($"Base « {baseNom} » joignable ({hote}:{port}), PostgreSQL {version}.");
            var autres = await pg.ScalaireAsync(RoleApp, baseNom, "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid()", ct);
            if (autres != "0") c.Attention($"{autres} autre(s) connexion(s) ouverte(s) sur la base (API arrêtée ? outil d'administration ?).");
            etat = await LireEtatRolesAsync(pg, baseNom, ct);
            c.Info(etat.Value.Texte);
            switch (etat.Value.Etat)
            {
                case EtatRoles.Separee: c.Ok($"Séparation des rôles (111b) : DÉJÀ FAITE. Les scripts passent par {superCompte} + SET ROLE {RoleProprietaire}."); break;
                case EtatRoles.NonSeparee: c.Ok($"Séparation des rôles (111b) : pas encore faite. Les scripts passent par {RoleApp}."); break;
                default: throw new ExceptionOutil("État des rôles incohérent (séparation partielle). Relancer d'abord 111b à la main avec le superutilisateur (il est idempotent), puis ce script.");
            }
        }
        else c.Simul("Pas de mot de passe disponible : état de la base non lu (connexion, rôles).");

        var separee = etat is { Etat: EtatRoles.Separee };
        // Revue n° 41 : 163b et 166b passent toujours par le superutilisateur ; son mot de passe est demandé dès qu'ils vont tourner, AVANT la
        // sauvegarde préalable et le rejeu (après une restauration, rôles non séparés, le rejeu échouait sur 163b sans 166b ni vérifications)
        var superRequis = separee || separerRoles || !sansDroitIdentifiant || !sansDroitPromotion || !sansVisibiliteConnexions;
        if (superRequis)
        {
            var superOk = pg.DemanderMotDePasse(superCompte, $"Mot de passe PostgreSQL du superutilisateur {superCompte}"
                + (separee || separerRoles ? "" : " (scripts 163b, 166b et 245b)"));
            if (superOk)
            {
                var estSuper = await pg.ScalaireAsync(superCompte, baseNom, "SELECT rolsuper::text FROM pg_roles WHERE rolname = current_user", ct);
                if (estSuper != "true") throw new ExceptionOutil($"Le compte {superCompte} n'est pas superutilisateur.");
                if (separee)
                {
                    var essai = await pg.ScalaireAsync(superCompte, baseNom, "SELECT current_user", ct, RoleProprietaire);
                    if (essai != RoleProprietaire) throw new ExceptionOutil($"SET ROLE {RoleProprietaire} n'a pas donné le rôle attendu (« {essai} »). Méthode [À VÉRIFIER] : voir docs\\scripts-base-de-donnees.md.");
                }
                c.Ok($"Superutilisateur {superCompte} vérifié{(separee ? $" (SET ROLE {RoleProprietaire} possible)" : "")}.");
            }
        }

        // Point de départ du rejeu : toujours 001, sauf reprise manuelle après incident (-ScriptDepart)
        var depart = scriptDepart > 0 ? scriptDepart : 1;
        if (scriptDepart > 1) c.Info($"Reprise manuelle à partir du script {scriptDepart} (incident) : rejouer ensuite toute la suite depuis 001.");
        var aRejouer = scripts.Where(s => OutilsPostgres.Numero(s) >= depart).ToList();
        if (aRejouer.Count == 0) throw new ExceptionOutil($"Aucun script à partir du numéro {depart}.");
        c.Ok($"Rejeu : {aRejouer.Count} scripts, du {aRejouer[0].Name[..3]} au {aRejouer[^1].Name[..3]}.");

        var idHorodatage = c.Systeme.Maintenant().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var fichierDump = Path.Combine(dossierSauvegarde, $"{baseNom}_avant_maj_{idHorodatage}.dump");

        if (simulation)
        {
            c.Sortie.EcrireLigne($"Simulation (-WhatIf) : sauvegarder, puis rejouer {aRejouer.Count} scripts sur base « {baseNom} » ({hote}:{port})", CouleurSortie.Jaune);
            c.Simul($"Sauvegarde : pg_dump -Fc -> {fichierDump} (puis pg_restore --list)");
            var compte = separee ? $"{superCompte} + SET ROLE {RoleProprietaire}" : RoleApp;
            var fait111b = separee;
            foreach (var s in aRejouer)
            {
                if (separerRoles && !fait111b && OutilsPostgres.Numero(s) > 111)
                {
                    c.Simul($"04_111b_roles_integrite.sql ({superCompte}, superutilisateur), puis les suivants avec SET ROLE {RoleProprietaire}");
                    compte = $"{superCompte} + SET ROLE {RoleProprietaire}"; fait111b = true;
                }
                if (s.Name.StartsWith("101_", StringComparison.Ordinal)) c.Simul("Contrôle des n° de facture Chifa (lecture seule, si 101 pas encore appliqué), puis arrêt s'il y a des lignes (sauf -ContinuerMalgreConflitsChifa)");
                c.Simul($"{s.Name} ({compte})");
            }
            if (separerRoles && !fait111b) c.Simul($"04_111b_roles_integrite.sql ({superCompte}, superutilisateur)");
            if (!sansDroitIdentifiant) c.Simul($"05_163b_droit_identifiant_base.sql ({superCompte}, superutilisateur), en fin de rejeu");
            if (!sansDroitPromotion) c.Simul($"06_166b_droit_promotion_base.sql ({superCompte}, superutilisateur), en fin de rejeu");
            if (!sansVisibiliteConnexions) c.Simul($"07_245b_connexions_visibles_sonde.sql ({superCompte}, superutilisateur), en fin de rejeu");
            c.Simul("Le script 101b n'est jamais lancé.");
            return;
        }

        // Sauvegarde obligatoire
        c.Etape("Sauvegarde avant modification");
        Directory.CreateDirectory(dossierSauvegarde);
        if (File.Exists(fichierDump)) throw new ExceptionOutil($"Le fichier de sauvegarde existe déjà : {fichierDump}");
        var dump = await pg.LancerAsync(pg.PgDump, RoleApp, ["-h", hote, "-p", port.ToString(CultureInfo.InvariantCulture), "-U", RoleApp, "-w", "-Fc", "-f", fichierDump, baseNom], null, ct);
        if (dump.Code != 0) throw new ExceptionOutil($"pg_dump a échoué (aucune modification faite) :\n{dump.Texte}");
        if (!File.Exists(fichierDump) || new FileInfo(fichierDump).Length < 1024) throw new ExceptionOutil($"Sauvegarde vide ou absente : {fichierDump}");
        var liste = await pg.LancerAsync(pg.PgRestore, null, ["--list", fichierDump], null, ct);
        if (liste.Code != 0 || liste.Lignes.Count < 20) throw new ExceptionOutil($"La sauvegarde n'est pas lisible (pg_restore --list, code {liste.Code}) : {fichierDump}");
        c.Ok(string.Format(CultureInfo.CurrentCulture, "Sauvegarde : {0} ({1:N1} Mo), lisible ({2} lignes de table des matières).", fichierDump, new FileInfo(fichierDump).Length / 1048576.0, liste.Lignes.Count));
        c.Attention("Copier cette sauvegarde hors du PC serveur, ainsi que super-admin.dat et cle-integrite.dat (parcours A, étape 4.9).");

        // Rejeu
        c.Etape("Rejeu des scripts numérotés (dans l'ordre, hors transaction)");
        var joues = 0;
        var separationFaiteIci = false;

        async Task Faire111bAsync(string message)
        {
            var r = await pg.PsqlAsync(superCompte, baseNom, ["-f", script111b], ct);
            foreach (var l in r.Lignes.Where(l => l.Length > 0)) c.Info("  " + l);
            separationFaiteIci = true;
            c.Ok(message);
        }

        foreach (var s in aRejouer)
        {
            var numero = OutilsPostgres.Numero(s);
            // Départ après 111 : 111b est lancé avant le premier script suivant
            if (separerRoles && !separee && !separationFaiteIci && numero > 111)
                await Faire111bAsync($"04_111b_roles_integrite.sql : séparation des rôles faite. Les scripts suivants passent par {superCompte} + SET ROLE {RoleProprietaire}.");
            if (s.Name.StartsWith("101_", StringComparison.Ordinal))
            {
                var absent = await pg.ScalaireAsync(RoleApp, baseNom, "SELECT (to_regclass('public.vente_chifa_facture_conflit') IS NULL)::text", ct) == "true";
                var colonnes = await pg.ScalaireAsync(RoleApp, baseNom, "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'vente' AND column_name IN ('chifa_facture', 'num_facture_chifa')", ct);
                if (absent && colonnes == "2")
                {
                    c.Info("Contrôle des n° de facture Chifa avant le script 101 (lecture seule)...");
                    var parSuper = separee || separationFaiteIci;
                    var conflits = await LireConflitsChifaAsync(pg, baseNom, parSuper ? superCompte : RoleApp, parSuper ? RoleProprietaire : null, ct);
                    if (conflits.Count > 0)
                    {
                        foreach (var (titre, lignes) in conflits)
                        {
                            c.Sortie.EcrireLigne();
                            c.Sortie.EcrireLigne($"   {titre} :", CouleurSortie.Jaune);
                            foreach (var l in lignes) c.Sortie.EcrireLigne($"     {l}");
                        }
                        c.Sortie.EcrireLigne();
                        if (!continuerChifa)
                            throw new ExceptionOutil($"ARRÊT avant le script 101 : n° de facture Chifa à examiner (liste ci-dessus). NE PAS CONTINUER sans en parler au titulaire : ces anomalies ne se corrigent pas sans lui. Après sa décision, relancer avec -ContinuerMalgreConflitsChifa. Les scripts 001 à 100 déjà rejoués sont sans danger (idempotents) ; sauvegarde : {fichierDump}");
                        c.Attention("-ContinuerMalgreConflitsChifa : reprise après décision du titulaire.");
                    }
                    else c.Ok("Aucun n° de facture Chifa à examiner.");
                }
                else c.Info("Contrôle Chifa sans objet (script 101 déjà appliqué ou colonnes absentes).");
            }

            try
            {
                var rejeu = separee || separationFaiteIci
                    ? await pg.PsqlAsync(superCompte, baseNom, ["-f", s.FullName], ct, RoleProprietaire)
                    : await pg.PsqlAsync(RoleApp, baseNom, ["-f", s.FullName], ct);
                // Avertissements du script (ex. 089 : « index unique NON créé ») : montrés, jamais jetés
                foreach (var m in rejeu.Messages) c.Attention($"{s.Name} : {m}");
            }
            catch (ExceptionOutil e)
            {
                throw new ExceptionOutil($"Arrêt sur {s.Name} ({joues} script(s) joué(s) avant). Corriger la cause puis relancer le même script, sans -ScriptDepart (toute la suite est rejouable ; -ScriptDepart {numero} seulement en cas d'incident) ; sauvegarde : {fichierDump}\n{e.Message}");
            }
            joues++;
            c.Info(s.Name);

            // 111b juste après 111 (une fois par base)
            if (separerRoles && !separee && !separationFaiteIci && s.Name.StartsWith("111_", StringComparison.Ordinal))
                await Faire111bAsync($"04_111b_roles_integrite.sql : séparation des rôles faite. Les scripts suivants passent par {superCompte} + SET ROLE {RoleProprietaire}.");
        }
        if (separerRoles && !separee && !separationFaiteIci)
            await Faire111bAsync("04_111b_roles_integrite.sql : séparation des rôles faite."); // la liste s'arrête au script 111 ou avant : 111b en dernier
        c.Ok($"{joues} scripts rejoués sans erreur.");

        // 163b : droit de lire l'identifiant de la base (superutilisateur, rejouable, avec ou sans séparation des rôles)
        if (sansDroitIdentifiant) c.Attention("-SansDroitIdentifiantBase : 163b non lancé. La détection de lignée de l'API rendra « inconnu » (aucun serveur écarté).");
        else
        {
            var r = await pg.PsqlAsync(superCompte, baseNom, ["-f", script163b], ct);
            foreach (var l in r.Lignes.Where(l => l.Length > 0)) c.Info("  " + l);
            c.Ok($"05_163b_droit_identifiant_base.sql : droit de lire l'identifiant de la base accordé à {RoleApp}.");
        }
        // 166b : droit de promouvoir la base (superutilisateur, rejouable) : promotion automatique du 2e serveur
        if (sansDroitPromotion) c.Attention("-SansDroitPromotion : 166b non lancé. Aucune promotion automatique du 2e serveur (promotion manuelle seulement).");
        else
        {
            var r = await pg.PsqlAsync(superCompte, baseNom, ["-f", script166b], ct);
            foreach (var l in r.Lignes.Where(l => l.Length > 0)) c.Info("  " + l);
            c.Ok($"06_166b_droit_promotion_base.sql : droit de promouvoir la base accordé à {RoleApp}.");
        }
        // 245b : visibilité des connexions pour la sonde de l'API (superutilisateur, rejouable, jamais par pharma_app)
        if (sansVisibiliteConnexions) c.Attention("-SansVisibiliteConnexions : 245b non lancé. Le relevé de sécurité de la base ne verra que les sessions du compte de l'API (le titulaire en est averti à l'écran).");
        else
        {
            var r = await pg.PsqlAsync(superCompte, baseNom, ["-f", script245b], ct);
            foreach (var l in r.Lignes.Where(l => l.Length > 0)) c.Info("  " + l);
            c.Ok($"07_245b_connexions_visibles_sonde.sql : fonction de visibilité des connexions créée pour {RoleApp}.");
        }

        // Vérifications finales
        c.Etape("Vérifications finales");
        var utilisateurs = await pg.ScalaireAsync(RoleApp, baseNom, "SELECT count(*) FROM utilisateur", ct);
        c.Ok($"{RoleApp} lit la base (utilisateurs : {utilisateurs}).");
        var etatFinal = await LireEtatRolesAsync(pg, baseNom, ct);
        c.Info(etatFinal.Texte);
        if (etatFinal.Etat == EtatRoles.Separee)
        {
            var restants = await pg.ScalaireAsync(RoleApp, baseNom, $"SELECT count(*) FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner WHERE r.rolname = '{RoleApp}' AND c.relnamespace = 'public'::regnamespace", ct);
            if (restants != "0") throw new ExceptionOutil($"objets_encore_a_pharma_app = {restants} (0 attendu).");
            c.Ok("objets_encore_a_pharma_app = 0.");
        }
        else if (etatFinal.Etat == EtatRoles.Incoherent) throw new ExceptionOutil($"État des rôles incohérent après le rejeu : {etatFinal.Texte}");

        c.Etape("Résumé");
        c.Info($"Scripts joués : {joues} (de {aRejouer[0].Name[..3]} à {aRejouer[^1].Name[..3]}).");
        c.Info(string.Format(CultureInfo.CurrentCulture, "Durée du rejeu : {0:N0} s.", chrono.Elapsed.TotalSeconds));
        c.Info($"État des rôles : {(etatFinal.Etat == EtatRoles.Separee ? "séparés (111b fait)" : "NON séparés : journaux non protégés, relancer avec -SeparerRoles (ou 111b à la main)")}.");
        c.Info($"Sauvegarde : {fichierDump}");
        c.Info("Script 101b : jamais lancé (décision du titulaire). Suite : parcours B, étape 11 (remplacer les fichiers de l'API).");
    }
}
