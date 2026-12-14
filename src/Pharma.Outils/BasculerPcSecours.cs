using System.Globalization;
using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>
/// Bascule sur le PC de secours : restaure la dernière copie de secours dans une base neuve, remet le schéma à la version du logiciel, échange les bases,
/// démarre l'API et donne l'adresse à saisir sur les postes (script livré basculer-pc-secours.ps1). La base en service est gardée, jamais supprimée.
/// </summary>
public sealed class BasculerPcSecours : CommandeOutil
{
    public override string Nom => "basculer-pc-secours";
    public override IReadOnlyList<string> Parametres =>
    [
        "Copies", "Fichier", "Base", "DossierApi", "Service", "PgBin", "HostPg", "Port", "PortApi", "SuperUser", "AppUser", "RoleProprietaire",
        "Script111b", "Script163b", "Script166b", "Script245b", "SeparerRoles", "Essai",
    ];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var copies = a.Obligatoire("Copies");
        var fichier = a.Texte("Fichier");
        var baseNom = a.Texte("Base", "tracodex");
        var dossierApi = a.Texte("DossierApi", "C:\\Program Files\\Tracodex\\Api");
        var service = a.Texte("Service", "Tracodex API");
        var pgBin = a.Texte("PgBin");
        var hote = a.Texte("HostPg", "localhost");
        var port = a.Entier("Port", 5432).ToString(CultureInfo.InvariantCulture);
        var portApi = a.Entier("PortApi", 5443);
        var superUser = a.Texte("SuperUser", "postgres");
        var appUser = a.Texte("AppUser", "pharma_app");
        var roleProprietaire = a.Texte("RoleProprietaire", "pharma_proprietaire");
        var script111b = a.Texte("Script111b");
        var script163b = a.Texte("Script163b");
        var script166b = a.Texte("Script166b");
        var script245b = a.Texte("Script245b");
        var separerRoles = a.Drapeau("SeparerRoles");
        var essai = a.Drapeau("Essai");

        // Noms de base et de rôles : contrôlés avant tout usage (ils entrent dans des commandes SQL comme identifiants, qui ne se passent pas en paramètre)
        foreach (var nom in new[] { baseNom, appUser, roleProprietaire })
            if (!Regex.IsMatch(nom, "^[a-z_][a-z0-9_]*$")) throw new ExceptionOutil($"Nom invalide : {nom} (lettres minuscules, chiffres et _).");
        var mode = essai ? "[ESSAI : rien n'est modifié] " : "";

        // 0. Outils PostgreSQL
        if (pgBin.Length == 0)
            pgBin = InstallationPostgres.Chercher(c.Systeme, "pg_restore.exe") ?? throw new ExceptionOutil("PostgreSQL introuvable dans C:\\Program Files\\PostgreSQL (préciser -PgBin).");
        var psql = Path.Combine(pgBin, "psql.exe");
        var pgRestore = Path.Combine(pgBin, "pg_restore.exe");

        // 1. Dernière copie
        if (fichier.Length == 0)
        {
            var dernierFichier = Directory.Exists(copies) ? new DirectoryInfo(copies).GetFiles("pharmacie_*.dump").OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault() : null;
            // Copie chiffrée plus récente (script 251) : jamais de bascule silencieuse sur une copie en clair plus ancienne
            if (SauvegardesChiffrees.PlusRecente(copies) is { } chiffree && (dernierFichier is null || chiffree.LastWriteTimeUtc >= dernierFichier.LastWriteTimeUtc))
                throw new ExceptionOutil(SauvegardesChiffrees.MessageBase(chiffree.FullName));
            fichier = dernierFichier?.FullName ?? throw new ExceptionOutil($"Aucune copie pharmacie_*.dump dans {copies}.");
        }
        if (!File.Exists(fichier)) throw new ExceptionOutil($"Copie introuvable : {fichier}");
        if (SauvegardesChiffrees.EstChiffre(fichier)) throw new ExceptionOutil(SauvegardesChiffrees.MessageBase(fichier));
        var info = new FileInfo(fichier);
        c.Sortie.EcrireLigne(string.Format(CultureInfo.CurrentCulture, "{0}Copie : {1} ({2} Mo, du {3:dd/MM/yyyy 'à' HH:mm})", mode, info.FullName, DonneesProgramme.Mo(info.Length), info.LastWriteTime));

        // 2. Intégrité : empreinte SHA-256 notée lors de la copie, puis lecture complète par pg_restore
        var fichierEmpreinte = fichier + ".sha256";
        if (File.Exists(fichierEmpreinte))
        {
            var notee = (await File.ReadAllTextAsync(fichierEmpreinte, ct)).Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant() ?? "";
            string calculee;
            await using (var flux = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
                calculee = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(flux, ct));
            if (notee != calculee) throw new ExceptionOutil($"Copie abîmée : empreinte SHA-256 différente de celle notée ({fichierEmpreinte}). Prendre une copie plus ancienne (-Fichier).");
            c.Sortie.EcrireLigne("Empreinte SHA-256 vérifiée.");
        }
        else c.Avertissement($"Pas d'empreinte notée ({fichierEmpreinte}) : seule la lecture par pg_restore est contrôlée.");
        if ((await c.Lanceur.LancerAsync(new DemandeProcessus(pgRestore, ["--list", fichier]), ct)).Code != 0)
            throw new ExceptionOutil($"Copie illisible ou incomplète : {fichier}. Prendre une copie plus ancienne (-Fichier).");
        c.Sortie.EcrireLigne("Copie lisible et complète (pg_restore --list).");

        // Scripts de la base livrés avec l'API
        var dossierScripts = Path.Combine(dossierApi, "database");
        var scripts = Directory.Exists(dossierScripts)
            ? new DirectoryInfo(dossierScripts).GetFiles("*.sql").Where(f => Regex.IsMatch(f.Name, @"^\d{3}_")).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : [];
        if (scripts.Count == 0) throw new ExceptionOutil($"Scripts de la base introuvables dans {dossierScripts} : installer l'API sur le PC de secours (même version que le PC serveur).");
        c.Sortie.EcrireLigne($"Scripts à rejouer : {scripts.Count} (dernier : {scripts[^1].Name})");

        var adresses = c.Systeme.AdressesIPv4();

        if (essai)
        {
            c.Sortie.EcrireLigne($"{mode} Restauration dans la base {baseNom} (une base {baseNom} existante serait gardée sous {baseNom}_avant_bascule_<date>).");
            c.Sortie.EcrireLigne($"{mode} Scripts rejoués sous SET ROLE {appUser} (ou {roleProprietaire} si la séparation des rôles est en place sur ce PC, 111b rétabli après le script 111), avec le marqueur pharma.reglage_central=on.");
            c.Sortie.EcrireLigne($"{mode} Démarrage du service « {service} ».");
            foreach (var ip in adresses) c.Sortie.EcrireLigne($"{mode} Adresse à donner aux postes (PC de secours) : https://{ip}:{portApi}/ (un nom ou une IP présent dans le certificat de ce PC)");
            c.Sortie.EcrireLigne($"{mode} Simulation terminée : aucune base ni aucun service n'a été modifié.");
            return 0;
        }

        // 3. Restauration
        var motDePasse = c.Saisie.DemanderSecret($"Mot de passe de {superUser}");
        var env = new Dictionary<string, string?> { ["PGCLIENTENCODING"] = "UTF8", ["PGPASSWORD"] = motDePasse };

        // Valeurs passées en variables psql (« \set » sur l'entrée standard, :'nom' dans le SQL), jamais collées dans le texte de la requête
        async Task<string> SuperAsync(string sql, string db = "postgres", IReadOnlyDictionary<string, string>? variables = null)
        {
            ResultatProcessus r;
            if (variables is { Count: > 0 })
            {
                var poses = variables.Select(kv => $"\\set {kv.Key} '" + kv.Value.Replace("\\", "\\\\").Replace("'", "''") + "'");
                r = await c.Lanceur.LancerAsync(new DemandeProcessus(psql, ["-h", hote, "-p", port, "-U", superUser, "-d", db, "-v", "ON_ERROR_STOP=1", "-qtA", "-f", "-"])
                { Environnement = env, Entree = string.Join("\n", [.. poses, sql]) }, ct);
            }
            else
                r = await c.Lanceur.LancerAsync(new DemandeProcessus(psql, ["-h", hote, "-p", port, "-U", superUser, "-d", db, "-v", "ON_ERROR_STOP=1", "-qtA", "-c", sql]) { Environnement = env }, ct);
            if (r.Code != 0) throw new ExceptionOutil($"Échec psql : {sql}");
            return string.Join("\n", r.Sortie).Trim();
        }

        string? Trouver(string donne, string nomFichier, string message)
        {
            if (donne.Length > 0) return File.Exists(donne) ? donne : throw new ExceptionOutil(message);
            foreach (var candidat in new[]
            {
                Path.Combine(dossierScripts, nomFichier),
                Path.Combine(dossierApi, "database", "init", "officine", nomFichier),
                Path.Combine(Path.GetDirectoryName(a.Texte(DossiersScripts.Parametre).TrimEnd('\\', '/')) ?? "", "database", "init", "officine", nomFichier),
            })
                if (File.Exists(candidat)) return candidat;
            throw new ExceptionOutil(message);
        }

        // Séparation des rôles (111b) : en place sur ce PC si le rôle pharma_proprietaire y existe (les rôles sont communs à tout le serveur PostgreSQL), ou si -SeparerRoles
        var separee = separerRoles || (await SuperAsync("SELECT 1 FROM pg_roles WHERE rolname = :'role'", variables: new Dictionary<string, string> { ["role"] = roleProprietaire })).Length > 0;
        if (separee)
        {
            script111b = Trouver(script111b, "04_111b_roles_integrite.sql", "Séparation des rôles en place sur ce PC : script 04_111b_roles_integrite.sql introuvable (préciser -Script111b). Rien n'a été modifié.")!;
            c.Sortie.EcrireLigne($"Séparation des rôles (111b) en place sur ce PC : elle sera rétablie sur la base restaurée ({script111b}).");
        }
        else c.Avertissement($"Séparation des rôles (111b) non en place sur ce PC ({roleProprietaire} absent) : les journaux ne seront pas protégés contre {appUser}. Pour la rétablir : -SeparerRoles.");
        script163b = Trouver(script163b, "05_163b_droit_identifiant_base.sql", "Script 05_163b_droit_identifiant_base.sql introuvable (préciser -Script163b). Rien n'a été modifié.")!;
        script166b = Trouver(script166b, "06_166b_droit_promotion_base.sql", "Script 06_166b_droit_promotion_base.sql introuvable (préciser -Script166b). Rien n'a été modifié.")!;
        script245b = Trouver(script245b, "07_245b_connexions_visibles_sonde.sql", "Script 07_245b_connexions_visibles_sonde.sql introuvable (préciser -Script245b). Rien n'a été modifié.")!;

        await c.Lanceur.LancerAsync(new DemandeProcessus("sc.exe", ["stop", service]), ct);   // service éventuellement démarré : arrêté pendant la bascule
        var horodatage = c.Systeme.Maintenant().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var neuve = $"{baseNom}_bascule_{horodatage}";
        await SuperAsync($"CREATE DATABASE {neuve} OWNER {appUser} ENCODING 'UTF8' TEMPLATE template0");
        c.Sortie.EcrireLigne($"Restauration dans {neuve}...");
        var restauration = await c.Lanceur.LancerAsync(new DemandeProcessus(pgRestore,
            ["-h", hote, "-p", port, "-U", superUser, "-d", neuve, $"--role={appUser}", "--no-owner", "--no-privileges", "--exit-on-error", fichier])
        { Environnement = env, Afficher = true }, ct);
        if (restauration.Code != 0)
        {
            await SuperAsync($"DROP DATABASE IF EXISTS {neuve} WITH (FORCE)");
            throw new ExceptionOutil($"Échec de pg_restore (code {restauration.Code}) : rien n'a changé. Recommencer avec une copie plus ancienne (-Fichier).");
        }

        // 4. Version du schéma : scripts rejoués dans l'ordre, arrêt au premier échec. Même méthode que mettre_a_jour_base_officine : marqueur
        // pharma.reglage_central=on ; jamais le superutilisateur seul (les objets créés lui appartiendraient) : SET ROLE pharma_app, puis pharma_proprietaire après 111b.
        var envScripts = new Dictionary<string, string?>(env) { ["PGOPTIONS"] = "-c client_min_messages=warning -c pharma.reglage_central=on" };
        var roleScripts = appUser;
        async Task ScriptAsync(string chemin, string nomAffiche, string? role)
        {
            var arguments = new List<string> { "-h", hote, "-p", port, "-U", superUser, "-d", neuve, "-v", "ON_ERROR_STOP=1", "-q" };
            if (role is not null) arguments.AddRange(["-c", $"SET ROLE {role}"]);
            arguments.AddRange(["-f", chemin]);
            if ((await c.Lanceur.LancerAsync(new DemandeProcessus(psql, arguments) { Environnement = envScripts }, ct)).Code != 0)
                throw new ExceptionOutil($"Script {nomAffiche} en échec sur {neuve} : base laissée telle quelle pour examen, {baseNom} n'a pas été touchée.");
        }
        foreach (var s in scripts)
        {
            await ScriptAsync(s.FullName, s.Name, roleScripts);
            if (separee && roleScripts == appUser && s.Name.StartsWith("111_", StringComparison.Ordinal))
            {
                // La base restaurée appartient à appUser : 111b (superutilisateur, sans SET ROLE) rend la propriété à roleProprietaire, puis la suite passe sous ce rôle
                await ScriptAsync(script111b, "111b", null);
                roleScripts = roleProprietaire;
                c.Sortie.EcrireLigne($"Séparation des rôles rétablie (111b) : les scripts suivants passent sous {roleProprietaire}.");
            }
        }
        // 163b : droit de lire l'identifiant de la base (propre à chaque base : à refaire sur la base restaurée)
        await ScriptAsync(script163b, "163b", null);
        c.Sortie.EcrireLigne($"Droit de lire l'identifiant de la base accordé à {appUser} (163b).");
        // 166b : droit de promouvoir la base (propre à chaque base ; promotion automatique d'un futur 2e serveur)
        await ScriptAsync(script166b, "166b", null);
        c.Sortie.EcrireLigne($"Droit de promouvoir la base accordé à {appUser} (166b).");
        // 245b : visibilité des connexions pour la sonde de l'API (propre à chaque base ; superutilisateur)
        await ScriptAsync(script245b, "245b", null);
        c.Sortie.EcrireLigne($"Fonction de visibilité des connexions créée pour {appUser} (245b).");
        if (separee)
        {
            var restes = await SuperAsync("SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tableowner = :'proprio'", neuve, new Dictionary<string, string> { ["proprio"] = appUser });
            if (restes != "0") throw new ExceptionOutil($"Séparation des rôles incomplète sur {neuve} : {restes} table(s) encore à {appUser}. Base laissée telle quelle pour examen, {baseNom} n'a pas été touchée.");
        }
        c.Sortie.EcrireLigne($"Schéma à jour : dernier script rejoué {scripts[^1].Name}.");

        // Échange : la base existante est gardée, jamais supprimée
        if ((await SuperAsync("SELECT 1 FROM pg_database WHERE datname = :'base'", variables: new Dictionary<string, string> { ["base"] = baseNom })).Length > 0)
        {
            var ancienne = $"{baseNom}_avant_bascule_{horodatage}";
            await SuperAsync("SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = :'base' AND pid <> pg_backend_pid()", variables: new Dictionary<string, string> { ["base"] = baseNom });
            await SuperAsync($"ALTER DATABASE {baseNom} RENAME TO {ancienne}");
            c.Sortie.EcrireLigne($"Base précédente gardée sous le nom {ancienne}");
        }
        await SuperAsync($"ALTER DATABASE {neuve} RENAME TO {baseNom}");
        // Résumé : il ne bloque jamais la suite (redémarrage du service, adresse à donner aux postes)
        var resume = "";
        try
        {
            var v = (await SuperAsync("SELECT (SELECT count(*) FROM vente), COALESCE(to_char((SELECT max(date_vente) FROM vente), 'DD/MM/YYYY HH24:MI'), '-'), (SELECT count(*) FROM utilisateur)", baseNom)).Split('|');
            if (v.Length == 3) resume = $"Ventes : {v[0]}, dernière le {v[1]} · employés : {v[2]}";
        }
        catch (ExceptionOutil e) { c.Avertissement($"Résumé de la base non lu (la bascule continue) : {e.Message}"); }
        c.Sortie.EcrireLigne($"Base {baseNom} prête. {resume}");

        // 5. API et adresse pour les postes
        if (await ServicesWindows.DemarrerAsync(c, service, ct) != 0)
            c.Avertissement("Le service « " + service + " » n'a pas démarré : voir les journaux de l'API (clé de scellement des journaux, procédure « PC serveur en panne »).");
        else c.Sortie.EcrireLigne($"Service « {service} » démarré.");
        foreach (var ip in adresses) c.Sortie.EcrireLigne($"Adresse à donner aux postes (PC de secours) : https://{ip}:{portApi}/ (un nom ou une IP présent dans le certificat de ce PC)");
        c.Sortie.EcrireLigne("Sur chaque poste : bouton « Utiliser le PC de secours » du bandeau, ou Administration › Imprimantes › Serveur et PC de secours, puis redémarrer le poste.");
        c.Sortie.EcrireLigne("Les opérations faites après cette copie sont à ressaisir.");
        return 0;
    }
}
