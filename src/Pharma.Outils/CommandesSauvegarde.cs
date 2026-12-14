using System.Globalization;

namespace Pharma.Outils;

/// <summary>Réglages de la sauvegarde de dépannage (valeurs d'origine du script ; seuls les tests en changent).</summary>
public sealed record ConfigSauvegarde(
    string Base = "tracodex", string Compte = "pharma_app", string Hote = "localhost", int Port = 5432,
    string DossierLocal = "D:\\Sauvegardes\\Pharmacie", string DossierExterne = "E:\\Sauvegardes\\Pharmacie", int RetentionJours = 30);

/// <summary>
/// Sauvegarde automatique de la base PostgreSQL de l'officine (script livré sauvegarde_pharmacie.ps1), à planifier chaque soir. DÉPANNAGE SEULEMENT
/// (décision du titulaire du 2026-11-26) : la sauvegarde de l'officine est celle de l'application. Mot de passe : jamais dans la commande, fichier
/// pgpass.conf du dossier des données. Chaque passage est inscrit au journal des sauvegardes de l'application (table journal_sauvegarde).
/// Codes de retour : 0 réussie, 1 pg_dump a échoué, 2 fichier illisible, 3 PostgreSQL introuvable, 4 pgpass.conf absent, 5 dossier local inaccessible
/// (revue n° 44 ; paramètres -Base, -DossierLocal, -DossierExterne, -RetentionJours).
/// </summary>
public sealed class SauvegardePharmacie(ConfigSauvegarde? config = null) : CommandeOutil
{
    private readonly ConfigSauvegarde _cfg = config ?? new ConfigSauvegarde();

    public override string Nom => "sauvegarde_pharmacie";

    /// <summary>Préfixe des fichiers de sauvegarde, commun à l'API et à la restauration (pharmacie_*.dump).</summary>
    public const string PrefixeFichier = "pharmacie_";
    /// <summary>Nom d'une sauvegarde de dépannage : pharmacie_AAAA-MM-JJ_HHMM.dump.</summary>
    public const string MotifFichierDepannage = @"^pharmacie_\d{4}-\d{2}-\d{2}_\d{4}\.dump$";
    public override IReadOnlyList<string> Parametres => ["Base", "DossierLocal", "DossierExterne", "RetentionJours"];

    /// <summary>Revue n° 44 : base, dossiers et conservation réglables par paramètres du script livré (valeurs d'origine par défaut).</summary>
    private ConfigSauvegarde Appliquer(ArgumentsOutil a)
    {
        var cfg = _cfg with
        {
            Base = a.Texte("Base", _cfg.Base), DossierLocal = a.Texte("DossierLocal", _cfg.DossierLocal),
            DossierExterne = a.Texte("DossierExterne", _cfg.DossierExterne), RetentionJours = a.Entier("RetentionJours", _cfg.RetentionJours)
        };
        OutilsPostgres.ControlerNomBase(cfg.Base);
        if (cfg.RetentionJours is < 1 or > 3650) throw new ExceptionOutil("-RetentionJours : de 1 à 3650 jours.");
        if (string.IsNullOrWhiteSpace(cfg.DossierLocal)) throw new ExceptionOutil("-DossierLocal : dossier obligatoire.");
        return cfg;
    }

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var cfg = Appliquer(a);
        var donnees = DonneesProgramme.Racine(c.Systeme);
        var journal = Path.Combine(donnees, "sauvegarde.log");
        var pgBin = InstallationPostgres.Chercher(c.Systeme, "pg_dump.exe");
        if (pgBin is null) { c.Sortie.EcrireLigne("ERREUR : PostgreSQL introuvable dans C:\\Program Files\\PostgreSQL"); return 3; }

        var pgpass = Path.Combine(donnees, "pgpass.conf");
        if (!File.Exists(pgpass)) { c.Sortie.EcrireLigne($"ERREUR : {pgpass} absent (voir l'en-tête du script)"); return 4; }
        var env = new Dictionary<string, string?> { ["PGPASSFILE"] = pgpass, ["PGCLIENTENCODING"] = "UTF8" };
        var port = cfg.Port.ToString(CultureInfo.InvariantCulture);
        var debutUtc = c.Systeme.Maintenant().ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        void Journaliser(string message)
        {
            var ligne = $"{c.Systeme.Maintenant():yyyy-MM-dd HH:mm:ss}  {message}";
            File.AppendAllText(journal, ligne + Environment.NewLine);
            c.Sortie.EcrireLigne(ligne);
        }

        void Purger(string dossier)
        {
            if (!Directory.Exists(dossier)) return;
            var limite = c.Systeme.Maintenant().AddDays(-cfg.RetentionJours);
            // Seulement les sauvegardes de dépannage (pharmacie_AAAA-MM-JJ_HHMM.dump) : jamais les sauvegardes d'avant mise à jour ni celles de l'API (revue)
            foreach (var f in new DirectoryInfo(dossier).GetFiles(PrefixeFichier + "*.dump")
                         .Where(f => System.Text.RegularExpressions.Regex.IsMatch(f.Name, MotifFichierDepannage) && f.LastWriteTime < limite))
            {
                f.Delete();
                Journaliser($"Supprime (ancien) : {f.Name}");
            }
        }

        // Inscription au journal des sauvegardes de l'application (valeurs passées en variables psql, jamais collées dans le SQL)
        async Task InscrireAsync(string statut, string fichierSauvegarde, string taille, string message)
        {
            try
            {
                message = message.Replace('"', '\'');
                const string sql = "INSERT INTO journal_sauvegarde (debut, fin, statut, declenchement, fichier, taille_octets, message) " +
                                   "VALUES (:'debut'::timestamptz, now(), :'statut', 'automatique', NULLIF(:'fichier', ''), NULLIF(:'taille', '')::bigint, :'message');";
                var r = await c.Lanceur.LancerAsync(new DemandeProcessus(Path.Combine(pgBin, "psql.exe"),
                [
                    "-h", cfg.Hote, "-p", port, "-U", cfg.Compte, "-w", "-d", cfg.Base, "-q", "-X", "-v", "ON_ERROR_STOP=1",
                    "-v", $"debut={debutUtc}", "-v", $"statut={statut}", "-v", $"fichier={fichierSauvegarde}", "-v", $"taille={taille}",
                    "-v", $"message={message} (script sauvegarde_pharmacie.ps1)",
                ])
                { Environnement = env, Entree = sql }, ct);
                if (r.Code != 0) Journaliser($"ATTENTION : inscription au journal des sauvegardes impossible (code {r.Code})");
            }
            catch (ExceptionOutil e)
            {
                Journaliser($"ATTENTION : inscription au journal des sauvegardes impossible : {e.Message}");
            }
        }

        // --- 1. Sauvegarde ---
        Directory.CreateDirectory(Path.GetDirectoryName(journal)!);
        // Revue n° 44 : lecteur du dossier local absent (PC sans D:) ou dossier impossible à créer : échec écrit au journal, jamais une trace .NET
        var lecteurLocal = Texte.Qualificatif(cfg.DossierLocal);
        string? erreurLocal = lecteurLocal.Length > 0 && !Directory.Exists(lecteurLocal + "\\") ? $"lecteur {lecteurLocal} absent" : null;
        if (erreurLocal is null)
        {
            try { Directory.CreateDirectory(cfg.DossierLocal); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { erreurLocal = e.Message; }
        }
        if (erreurLocal is not null)
        {
            Journaliser($"ERREUR : dossier local {cfg.DossierLocal} inaccessible ({erreurLocal}) : regler -DossierLocal");
            await InscrireAsync("echouee", "", "", $"Dossier local {cfg.DossierLocal} inaccessible ({erreurLocal})");
            return 5;
        }
        var horodatage = c.Systeme.Maintenant().ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture);
        // Préfixe pharmacie_ (revue) : celui que la restauration et l'écran du super admin cherchent, quel que soit le nom de la base
        var fichier = Path.Combine(cfg.DossierLocal, $"{PrefixeFichier}{horodatage}.dump");
        Journaliser($"Debut de la sauvegarde vers {fichier}");

        var dump = await c.Lanceur.LancerAsync(new DemandeProcessus(Path.Combine(pgBin, "pg_dump.exe"),
            ["-h", cfg.Hote, "-p", port, "-U", cfg.Compte, "-w", "--format=custom", "--exclude-table-data=public.patient_ordonnance_locale", "--compress=6", $"--file={fichier}", cfg.Base])
        { Environnement = env, Afficher = true }, ct);
        if (dump.Code != 0 || !File.Exists(fichier))
        {
            Journaliser($"ERREUR : pg_dump a echoue (code {dump.Code})");
            await InscrireAsync("echouee", "", "", $"pg_dump a echoue (code {dump.Code})");
            return 1;
        }

        // --- 2. Vérification : le fichier doit être lisible ---
        var lecture = await c.Lanceur.LancerAsync(new DemandeProcessus(Path.Combine(pgBin, "pg_restore.exe"), ["--list", fichier]) { Environnement = env }, ct);
        if (lecture.Code != 0)
        {
            Journaliser("ERREUR : fichier de sauvegarde illisible");
            await InscrireAsync("echouee", fichier, "", "Fichier de sauvegarde illisible (pg_restore --list)");
            return 2;
        }

        var tailleOctets = new FileInfo(fichier).Length;
        var tailleMo = Math.Round(tailleOctets / 1048576.0, 2).ToString(CultureInfo.CurrentCulture);
        Journaliser($"Sauvegarde OK ({tailleMo} Mo)");
        var tailleTexte = tailleOctets.ToString(CultureInfo.InvariantCulture);

        // --- 3. Copie sur le disque externe ---
        var lecteurExterne = Texte.Qualificatif(cfg.DossierExterne);
        if (lecteurExterne.Length > 0 && Directory.Exists(lecteurExterne + "\\"))
        {
            Directory.CreateDirectory(cfg.DossierExterne);
            try
            {
                File.Copy(fichier, Path.Combine(cfg.DossierExterne, Path.GetFileName(fichier)), overwrite: true);
                Journaliser("Copie sur le disque externe OK");
                await InscrireAsync("reussie", Path.Combine(cfg.DossierExterne, Path.GetFileName(fichier)), tailleTexte, $"Sauvegarde de {tailleMo} Mo, copiee sur le disque externe");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Journaliser($"ERREUR : copie sur le disque externe impossible : {e.Message}");
                await InscrireAsync("echouee", fichier, tailleTexte, $"Copie sur le disque externe impossible : {e.Message}");
            }
            Purger(cfg.DossierExterne);
        }
        else
        {
            Journaliser("ATTENTION : disque externe absent, copie non faite");
            await InscrireAsync("disque_absent", fichier, tailleTexte, $"Disque externe absent : sauvegarde gardee seulement sur {cfg.DossierLocal}");
        }

        // --- 4. Rotation ---
        Purger(cfg.DossierLocal);
        Journaliser("Fin de la sauvegarde");
        return 0;
    }
}

/// <summary>
/// Restaure la base de la pharmacie et/ou les documents de la GED à partir des sauvegardes du disque externe (script livré restaurer_pharmacie.ps1).
/// Une base existante du même nom n'est jamais supprimée : sans -Remplacer, rien n'est fait ; avec -Remplacer, elle est renommée
/// « &lt;base&gt;_avant_restauration_AAAAMMJJ_HHMM » et reste disponible.
/// </summary>
public sealed class RestaurerPharmacie : CommandeOutil
{
    public override string Nom => "restaurer_pharmacie";
    public override IReadOnlyList<string> Parametres =>
        ["Sauvegardes", "Fichier", "Base", "SourceGed", "DossierGed", "PgBin", "HostPg", "Port", "SuperUser", "AppUser", "Remplacer", "SansBase", "SansGed"];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var sauvegardes = a.Texte("Sauvegardes");
        var fichier = a.Texte("Fichier");
        var baseNom = a.Texte("Base", "tracodex");
        var sourceGed = a.Texte("SourceGed");
        var dossierGed = a.Texte("DossierGed");
        var pgBin = a.Texte("PgBin");
        var hote = a.Texte("HostPg", "localhost");
        var port = a.Entier("Port", 5432).ToString(CultureInfo.InvariantCulture);
        var superUser = a.Texte("SuperUser", "postgres");
        var appUser = a.Texte("AppUser", "pharma_app");
        var remplacer = a.Drapeau("Remplacer");
        var sansBase = a.Drapeau("SansBase");
        var sansGed = a.Drapeau("SansGed");

        // GED : C:\ProgramData\Tracodex\GED ; l'ancien C:\ProgramData\PharmaOfficine est gardé tel quel s'il existe seul
        if (dossierGed.Length == 0) dossierGed = Path.Combine(DonneesProgramme.Racine(c.Systeme), "GED");
        if (sansBase && sansGed) throw new ExceptionOutil("-SansBase et -SansGed ensemble : rien à restaurer.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(baseNom, "^[a-z_][a-z0-9_]*$")) throw new ExceptionOutil($"Nom de base invalide : {baseNom} (lettres minuscules, chiffres et _).");

        // GED chiffrée (script 251) : refusée AVANT de restaurer la base (rien n'est modifié)
        var gedPrevue = sourceGed.Length > 0 ? sourceGed : sauvegardes.Length > 0 ? Path.Combine(sauvegardes, "GED") : "";
        if (!sansGed && gedPrevue.Length > 0 && SauvegardesChiffrees.GedChiffree(gedPrevue)) throw new ExceptionOutil(SauvegardesChiffrees.MessageGed(gedPrevue));
        if (!sansBase) await RestaurerBaseAsync();
        if (!sansGed) await RestaurerGedAsync();
        return 0;

        async Task RestaurerBaseAsync()
        {
            if (pgBin.Length == 0)
                pgBin = InstallationPostgres.Chercher(c.Systeme, "pg_restore.exe") ?? throw new ExceptionOutil("PostgreSQL introuvable dans C:\\Program Files\\PostgreSQL (préciser -PgBin)");
            var psql = Path.Combine(pgBin, "psql.exe");
            var pgRestore = Path.Combine(pgBin, "pg_restore.exe");

            // 1. Sauvegarde à restaurer
            if (fichier.Length == 0)
            {
                if (sauvegardes.Length == 0) throw new ExceptionOutil("Préciser -Sauvegardes (dossier du disque externe) ou -Fichier.");
                // pharmacie_AAAAMMJJ_HHMMSS.dump (module de l'API) ou pharmacie_AAAA-MM-JJ_HHMM.dump (script planifié) : la date de modification départage
                var dernier = Directory.Exists(sauvegardes)
                    ? new DirectoryInfo(sauvegardes).GetFiles("pharmacie_*.dump").OrderByDescending(f => f.LastWriteTime).FirstOrDefault()
                    : null;
                // Sauvegarde chiffrée plus récente (script 251) : jamais de restauration silencieuse d'une sauvegarde en clair plus ancienne
                if (SauvegardesChiffrees.PlusRecente(sauvegardes) is { } chiffree && (dernier is null || chiffree.LastWriteTimeUtc >= dernier.LastWriteTimeUtc))
                    throw new ExceptionOutil(SauvegardesChiffrees.MessageBase(chiffree.FullName));
                fichier = dernier?.FullName ?? throw new ExceptionOutil($"Aucune sauvegarde pharmacie_*.dump dans {sauvegardes}");
            }
            if (!File.Exists(fichier)) throw new ExceptionOutil($"Sauvegarde introuvable : {fichier}");
            if (SauvegardesChiffrees.EstChiffre(fichier)) throw new ExceptionOutil(SauvegardesChiffrees.MessageBase(fichier));
            var info = new FileInfo(fichier);
            c.Sortie.EcrireLigne(string.Format(CultureInfo.CurrentCulture, "Sauvegarde : {0} ({1} Mo, du {2:dd/MM/yyyy 'à' HH:mm})", info.FullName, DonneesProgramme.Mo(info.Length), info.LastWriteTime));

            // 2. Fichier lisible et complet
            if ((await c.Lanceur.LancerAsync(new DemandeProcessus(pgRestore, ["--list", fichier]), ct)).Code != 0)
                throw new ExceptionOutil($"Sauvegarde illisible ou incomplète : {fichier}. Choisir une sauvegarde plus ancienne (-Fichier).");

            var motDePasse = c.Saisie.DemanderSecret($"Mot de passe de {superUser}");
            var env = new Dictionary<string, string?> { ["PGCLIENTENCODING"] = "UTF8", ["PGPASSWORD"] = motDePasse };

            // Revue n° 110 : valeurs en variables psql (:'nom'), jamais collées dans le texte SQL
            async Task<string> SuperAsync(string sql, string db = "postgres", IReadOnlyDictionary<string, string>? variables = null)
            {
                var r = variables is { Count: > 0 }
                    ? await c.Lanceur.LancerAsync(new DemandeProcessus(psql, ["-h", hote, "-p", port, "-U", superUser, "-d", db, "-v", "ON_ERROR_STOP=1", "-qtA", "-f", "-"])
                        { Environnement = env, Entree = OutilsPostgres.EntreeAvecVariables(sql, variables) }, ct)
                    : await c.Lanceur.LancerAsync(new DemandeProcessus(psql, ["-h", hote, "-p", port, "-U", superUser, "-d", db, "-v", "ON_ERROR_STOP=1", "-qtA", "-c", sql]) { Environnement = env }, ct);
                if (r.Code != 0) throw new ExceptionOutil($"Échec psql : {sql}");
                return string.Join("\n", r.Sortie).Trim();
            }

            // 3. Base existante : jamais supprimée, remplacée seulement si demandé, et seulement après une restauration réussie
            var existe = (await SuperAsync("SELECT 1 FROM pg_database WHERE datname = :'base'", variables: new Dictionary<string, string> { ["base"] = baseNom })).Length > 0;
            if (existe && !remplacer)
                throw new ExceptionOutil($"La base {baseNom} existe déjà : rien n'a été fait. Relancer avec -Remplacer (elle sera gardée sous un autre nom), ou choisir un autre nom avec -Base.");
            var horodatage = c.Systeme.Maintenant().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            var cible = existe ? $"{baseNom}_restauration_{horodatage}" : baseNom;

            // 4. Base neuve (nom provisoire si la base existe), restaurée par son propriétaire (extensions pg_trgm et pgcrypto permises)
            await SuperAsync($"CREATE DATABASE {cible} OWNER {appUser} ENCODING 'UTF8' TEMPLATE template0");
            c.Sortie.EcrireLigne($"Restauration dans {cible}...");
            var restauration = await c.Lanceur.LancerAsync(new DemandeProcessus(pgRestore,
                ["-h", hote, "-p", port, "-U", superUser, "-d", cible, $"--role={appUser}", "--no-owner", "--no-privileges", "--exit-on-error", fichier])
            { Environnement = env, Afficher = true }, ct);
            if (restauration.Code != 0)
            {
                // Restauration ratée : la base incomplète est supprimée, la base en service n'a pas été touchée
                await SuperAsync($"DROP DATABASE IF EXISTS {cible} WITH (FORCE)");
                throw new ExceptionOutil($"Échec de pg_restore (code {restauration.Code}) : rien n'a changé{(existe ? $" (la base {baseNom} en service est intacte)" : "")}. Recommencer avec une autre sauvegarde.");
            }

            // 5. Restauration réussie : la base en service est gardée sous un autre nom, la restaurée prend son nom
            if (existe)
            {
                var ancienne = $"{baseNom}_avant_restauration_{horodatage}";
                await SuperAsync("SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = :'base' AND pid <> pg_backend_pid()",
                    variables: new Dictionary<string, string> { ["base"] = baseNom });
                await SuperAsync($"ALTER DATABASE {baseNom} RENAME TO {ancienne}");
                await SuperAsync($"ALTER DATABASE {cible} RENAME TO {baseNom}");
                c.Sortie.EcrireLigne($"Base précédente gardée sous le nom {ancienne}");
            }

            // 6. Contrôle : contenu restauré (requête sans accent, phrase composée ici)
            var lecture = await c.Lanceur.LancerAsync(new DemandeProcessus(psql,
                ["-h", hote, "-p", port, "-U", superUser, "-d", baseNom, "-qtA", "-c",
                 "SELECT (SELECT count(*) FROM vente), COALESCE(to_char((SELECT max(date_vente) FROM vente), 'DD/MM/YYYY HH24:MI'), '-'), (SELECT count(*) FROM produit), (SELECT count(*) FROM utilisateur)"])
            { Environnement = env }, ct);
            var v = string.Join("", lecture.Sortie).Split('|');
            var resume = lecture.Code == 0 && v.Length == 4 ? $"Ventes : {v[0]}, dernière le {v[1]} · produits : {v[2]} · employés : {v[3]}" : "(résumé non lu)";
            c.Sortie.EcrireLigne($"Base {baseNom} restaurée. {resume}");
            c.Sortie.EcrireLigne("Les opérations faites après cette sauvegarde sont à ressaisir. Rejouer ensuite toute la suite database/migration/officine depuis le script 001 (mettre_a_jour_base_officine.ps1), jamais un script isolé.");
            // Revue n° 41 : la sauvegarde ne contient ni les rôles ni les droits accordés par le superutilisateur
            c.Sortie.EcrireLigne($"Attention : la base restaurée appartient à {appUser} ; la séparation des rôles (111b) et les droits des scripts 163b, 166b et 245b ne sont pas dans la sauvegarde. "
                + "La mise à jour de la base demandera le mot de passe du superutilisateur pour les refaire (ajouter -SeparerRoles si la séparation était faite).");
        }

        async Task RestaurerGedAsync()
        {
            if (sourceGed.Length == 0)
            {
                if (sauvegardes.Length == 0) throw new ExceptionOutil("Préciser -Sauvegardes (dossier du disque externe) ou -SourceGed.");
                sourceGed = Path.Combine(sauvegardes, "GED");
            }
            if (!Directory.Exists(sourceGed) && !File.Exists(sourceGed)) throw new ExceptionOutil($"Copie de la GED introuvable : {sourceGed}");
            if (SauvegardesChiffrees.GedChiffree(sourceGed)) throw new ExceptionOutil(SauvegardesChiffrees.MessageGed(sourceGed));
            Directory.CreateDirectory(dossierGed);
            // /E : sous-dossiers ; /XO : un document plus récent sur le serveur est gardé ; jamais /MIR (il supprimerait des documents)
            var r = await c.Lanceur.LancerAsync(new DemandeProcessus("robocopy.exe",
                [sourceGed, dossierGed, "/E", "/XO", "/COPY:DAT", "/DCOPY:T", "/R:1", "/W:1", "/NP", "/NDL", "/NJH"])
            { Afficher = true }, ct);
            // robocopy : 0 à 7 = réussite (1 = fichiers copiés), 8 et plus = échec
            if (r.Code >= 8) throw new ExceptionOutil($"Échec de la copie de la GED (robocopy code {r.Code}).");
            c.Sortie.EcrireLigne($"GED restaurée dans {dossierGed} depuis {sourceGed}");
        }
    }
}
