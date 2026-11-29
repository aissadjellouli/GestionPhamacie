using System.Globalization;
using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>
/// Permet à la tâche de copie de la GED de lire, sans mot de passe, la fréquence réglée dans l'application (script livré autoriser-lecture-copie-ged.ps1) :
/// rôle PostgreSQL « pharma_ged_lecture » (connexion seule, sessions en lecture seule, droit de lire UNE colonne) + authentification Windows (SSPI) limitée
/// au seul compte de la tâche, sur ce PC, par pg_ident.conf et deux lignes de pg_hba.conf (boucle locale). Copie datée de chaque fichier avant modification,
/// fichiers d'origine remis si PostgreSQL refuse la configuration. Idempotent. -Essai : n'écrit rien.
/// </summary>
public sealed class AutoriserLectureCopieGed : CommandeOutil
{
    public override string Nom => "autoriser-lecture-copie-ged";
    public override IReadOnlyList<string> Parametres => ["Base", "Role", "SuperUser", "CompteWindows", "Port", "PgBin", "Essai"];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var baseNom = a.Texte("Base", "tracodex");
        var role = a.Texte("Role", "pharma_ged_lecture");
        var superUser = a.Texte("SuperUser", "postgres");
        var compteWindows = a.Texte("CompteWindows", "PharmaGedCopie");
        var port = a.Entier("Port", 5432);
        var essai = a.Drapeau("Essai");

        foreach (var nom in new[] { baseNom, role })
            if (!OutilsSecondServeur.NomSimple.IsMatch(nom)) throw new ExceptionOutil($"Nom invalide : {nom} (lettres minuscules, chiffres et _).");
        if (!Regex.IsMatch(compteWindows, @"^[A-Za-z0-9_.-]{1,20}$")) throw new ExceptionOutil($"Compte Windows invalide : {compteWindows} (lettres, chiffres, _ . -, 20 caractères au plus).");
        const string carte = "pharma_ged_copie";
        var identite = $"{compteWindows}@{OutilsSecondServeur.NomOrdinateur(c)}";
        var mode = OutilsSecondServeur.Mode(essai);
        c.ExigerAdministrateur(essai, "À lancer dans PowerShell en administrateur.");
        var pgBin = OutilsSecondServeur.PgBin(c, a.Texte("PgBin"));
        var mdpSuper = c.Saisie.DemanderSecret($"Mot de passe du superutilisateur PostgreSQL {superUser}");
        var psql = new PsqlSecond(c, pgBin, "localhost", port, superUser, baseNom, mdpSuper);
        Task<string> Sql(string requete, Dictionary<string, string>? v = null) => psql.ValeurAsync(requete, ct, v);

        if (await Sql("SELECT rolsuper FROM pg_roles WHERE rolname = current_user") != "t") throw new ExceptionOutil($"{superUser} n'est pas superutilisateur.");
        var secondServeur = await Sql("SELECT pg_is_in_recovery()") == "t";
        c.Sortie.EcrireLigne($"Ce serveur est {(secondServeur ? "un 2e serveur (base en lecture seule)" : "le serveur principal")}.");

        // 1. Rôle et droit de lecture (sur le principal ; le 2e serveur les reçoit par la réplication)
        var roleExiste = await Sql("SELECT count(*) FROM pg_roles WHERE rolname = :'r'", new() { ["r"] = role }) == "1";
        if (secondServeur)
        {
            if (roleExiste) c.Sortie.EcrireLigne($"Rôle {role} : présent (reçu du principal).");
            else c.Avertissement($"Rôle {role} absent : lancer d'abord ce script sur le serveur principal, attendre la réplication, puis relancer ici.");
        }
        else
        {
            if (roleExiste) c.Sortie.EcrireLigne($"Rôle {role} : existe.");
            else if (essai) OutilsSecondServeur.Etape(c, mode, $"Création du rôle {role} (LOGIN, sans droit, sans mot de passe, sessions en lecture seule).");
            else
            {
                await Sql("SELECT format('CREATE ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION CONNECTION LIMIT 5', :'r') \\gexec", new() { ["r"] = role });
                await Sql("SELECT format('ALTER ROLE %I SET default_transaction_read_only = on', :'r') \\gexec", new() { ["r"] = role });
                c.Sortie.EcrireLigne($"Rôle {role} créé.");
                roleExiste = true;
            }
            var colonne = await Sql("SELECT count(*) FROM information_schema.columns WHERE table_name = 'surveillance_replication' AND column_name = 'ged_copie_minutes'") == "1";
            if (!colonne) c.Avertissement("La colonne surveillance_replication.ged_copie_minutes n'existe pas : passer d'abord la mise à jour de la base (script 143).");
            else if (essai) OutilsSecondServeur.Etape(c, mode, $"GRANT SELECT (ged_copie_minutes) ON surveillance_replication TO {role} (cette seule colonne).");
            else if (roleExiste)
            {
                await Sql("SELECT format('GRANT SELECT (ged_copie_minutes) ON public.surveillance_replication TO %I', :'r') \\gexec", new() { ["r"] = role });
                c.Sortie.EcrireLigne($"Droit de lecture de la seule colonne ged_copie_minutes donné à {role}.");
            }
        }

        // 2. Authentification Windows (SSPI) : ce rôle seul, boucle locale seulement, et seulement pour le compte Windows de la tâche
        var modifie = false;
        var copiesGardees = new Dictionary<string, string>();   // fichier modifié -> copie gardée (remise si le rechargement signale une erreur)
        string CopierAvant(string fichier)
        {
            var copie = $"{fichier}.avant-lecture-copie-ged-{c.Systeme.Maintenant().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";
            File.Copy(fichier, copie);
            copiesGardees[fichier] = copie;
            return copie;
        }
        var date = c.Systeme.Maintenant().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        // 2a. pg_ident.conf : correspondance « compte Windows de la tâche » -> pharma_ged_lecture
        var ident = await Sql("SHOW ident_file");
        var ligneIdent = $"{carte}    {identite}    {role}    # compte Windows de la tâche de copie de la GED (copier-ged.ps1), ce PC seulement";
        var contenuIdent = File.Exists(ident) ? File.ReadAllLines(ident) : [];
        if (contenuIdent.Any(l => OutilsSecondServeur.NormaliserLigne(l) == OutilsSecondServeur.NormaliserLigne(ligneIdent))) c.Sortie.EcrireLigne($"pg_ident.conf : correspondance déjà présente ({identite}).");
        else if (essai) OutilsSecondServeur.Etape(c, mode, $"pg_ident.conf, ligne ajoutée : {ligneIdent}");
        else
        {
            var copie = File.Exists(ident) ? CopierAvant(ident) : "aucune (fichier absent)";
            string[] bloc = [$"# ---- Lecture de la fréquence de copie de la GED ({date}) ----", ligneIdent];
            File.WriteAllLines(ident, [.. contenuIdent, .. bloc], OutilsSecondServeur.Utf8SansSignature);
            c.Sortie.EcrireLigne($"pg_ident.conf complété : {identite} -> {role} (copie gardée : {copie}).");
            modifie = true;
        }

        // 2b. pg_hba.conf : « sspi » pour ce rôle seul, boucle locale seulement, avant toute autre règle ; anciennes lignes « trust » retirées
        var hba = await Sql("SHOW hba_file");
        string[] lignes =
        [
            $"host    {baseNom}    {role}    127.0.0.1/32    sspi    map={carte}    # lecture de la fréquence de copie de la GED (copier-ged.ps1), ce PC seulement",
            $"host    {baseNom}    {role}    ::1/128         sspi    map={carte}    # idem, IPv6 local",
        ];
        var contenu = (File.Exists(hba) ? File.ReadAllLines(hba) : []).ToList();
        var ancienTrust = new Regex($@"^\s*host\s+{Regex.Escape(baseNom)}\s+{Regex.Escape(role)}\s+\S+\s+trust\b");
        var anciennes = contenu.Where(l => ancienTrust.IsMatch(l)).ToList();
        var manquantes = lignes.Where(l => !contenu.Any(x => OutilsSecondServeur.NormaliserLigne(x) == OutilsSecondServeur.NormaliserLigne(l))).ToList();
        if (manquantes.Count == 0 && anciennes.Count == 0) c.Sortie.EcrireLigne("pg_hba.conf : lignes de lecture (sspi) déjà présentes.");
        else if (essai)
        {
            foreach (var l in anciennes) OutilsSecondServeur.Etape(c, mode, $"pg_hba.conf, ancienne ligne « trust » retirée : {l}");
            foreach (var l in manquantes) OutilsSecondServeur.Etape(c, mode, $"pg_hba.conf, ligne ajoutée avant les autres règles : {l}");
        }
        else
        {
            var copie = CopierAvant(hba);
            contenu = contenu.Where(l => !ancienTrust.IsMatch(l)).ToList();
            if (manquantes.Count > 0)
            {
                var premiere = contenu.FindIndex(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#'));
                if (premiere < 0) premiere = 0;
                List<string> bloc = [$"# ---- Lecture de la fréquence de copie de la GED, authentification Windows ({date}) ----", .. manquantes, ""];
                contenu.InsertRange(premiere, bloc);
            }
            File.WriteAllLines(hba, contenu, OutilsSecondServeur.Utf8SansSignature);
            if (anciennes.Count > 0) c.Sortie.EcrireLigne($"pg_hba.conf : {anciennes.Count} ancienne(s) ligne(s) « trust » retirée(s).");
            c.Sortie.EcrireLigne($"pg_hba.conf complété (copie gardée : {copie}).");
            modifie = true;
        }
        if (modifie)
        {
            // Un fichier en erreur n'est pas laissé en place (PostgreSQL ne redémarrerait plus) : les copies gardées sont remises, puis la commande s'arrête
            try
            {
                await Sql("SELECT pg_reload_conf()");
                var erreurs = await Sql("SELECT count(*) FROM pg_hba_file_rules WHERE error IS NOT NULL");
                var erreursIdent = await Sql("SELECT count(*) FROM pg_ident_file_mappings WHERE error IS NOT NULL");
                if (erreurs != "0" || erreursIdent != "0")
                    throw new ExceptionOutil($"pg_hba.conf : {erreurs} ligne(s) en erreur ; pg_ident.conf : {erreursIdent} ligne(s) en erreur (vues pg_hba_file_rules et pg_ident_file_mappings).");
            }
            catch (ExceptionOutil e)
            {
                foreach (var (fichier, copie) in copiesGardees)
                {
                    File.Copy(copie, fichier, overwrite: true);
                    c.Avertissement($"Copie gardée remise : {fichier}");
                }
                try { await Sql("SELECT pg_reload_conf()"); }
                catch (ExceptionOutil) { c.Avertissement("Rechargement après remise des copies impossible : vérifier le service PostgreSQL."); }
                throw new ExceptionOutil($"Configuration refusée par PostgreSQL, fichiers d'origine remis : {e.Message}");
            }
            c.Sortie.EcrireLigne("Configuration rechargée (aucun redémarrage).");
        }
        if (essai) c.Sortie.EcrireLigne($"{mode} Simulation terminée : rien n'a été modifié.");
        else c.Sortie.EcrireLigne("Contrôle : copier-ged.ps1 -Source <partage> -Installer -Essai affiche « Réglage de l'application : toutes les N minute(s) ».");
        return 0;
    }
}
