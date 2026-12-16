using System.Globalization;
using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>
/// 2e serveur, étape 1 (script livré preparer-principal.ps1) : prépare le serveur PRINCIPAL à envoyer sa base en continu au 2e serveur
/// (réplication physique native) : rôle de réplication, postgresql.conf (ALTER SYSTEM), pg_hba.conf, slot, droit pg_monitor, rechargement.
/// Idempotent : relancé, il ne refait que ce qui manque. -Essai : n'écrit rien.
/// </summary>
public sealed class PreparerPrincipal : CommandeOutil
{
    public override string Nom => "preparer-principal";
    public override IReadOnlyList<string> Parametres =>
        ["AdresseSecond", "AdressePrincipal", "Base", "RoleReplication", "Slot", "AppUser", "SuperUser", "Port", "PgBin", "ServicePg", "PlafondWal", "Redemarrer", "Essai"];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var adresseSecond = a.Obligatoire("AdresseSecond");
        var adressePrincipal = a.Obligatoire("AdressePrincipal");
        var baseNom = a.Texte("Base", "tracodex");
        var roleRepl = a.Texte("RoleReplication", "pharma_replication");
        var slot = a.Texte("Slot", "second_serveur");
        var appUser = a.Texte("AppUser", "pharma_app");
        var superUser = a.Texte("SuperUser", "postgres");
        var port = a.Entier("Port", 5432);
        var servicePg = a.Texte("ServicePg");
        var plafond = a.Texte("PlafondWal", "20GB");
        var redemarrer = a.Drapeau("Redemarrer");
        var essai = a.Drapeau("Essai");

        foreach (var ip in new[] { adresseSecond, adressePrincipal }) OutilsSecondServeur.ControlerIp(ip, $"Adresse IPv4 invalide : {ip}");
        foreach (var nom in new[] { baseNom, roleRepl, slot, appUser })
            if (!OutilsSecondServeur.NomSimple.IsMatch(nom)) throw new ExceptionOutil($"Nom invalide : {nom} (lettres minuscules, chiffres et _).");
        if (!Regex.IsMatch(plafond, @"^\d+(MB|GB)$")) throw new ExceptionOutil($"PlafondWal invalide : {plafond} (ex. 20GB).");
        var mode = OutilsSecondServeur.Mode(essai);
        var pgBin = OutilsSecondServeur.PgBin(c, a.Texte("PgBin"));
        var mdpSuper = c.Saisie.DemanderSecret($"Mot de passe du superutilisateur PostgreSQL {superUser}");
        var psql = new PsqlSecond(c, pgBin, "localhost", port, superUser, baseNom, mdpSuper);
        Task<string> Sql(string requete, Dictionary<string, string>? v = null, params string[] masquer) => psql.ValeurAsync(requete, ct, v, masquer);

        // 0. État actuel (lecture seule)
        if (await Sql("SELECT rolsuper FROM pg_roles WHERE rolname = current_user") != "t") throw new ExceptionOutil($"{superUser} n'est pas superutilisateur.");
        if (await Sql("SELECT pg_is_in_recovery()") == "t") throw new ExceptionOutil("Ce serveur est en lecture seule (c'est un 2e serveur) : lancez ce script sur le serveur principal.");
        var version = await Sql("SHOW server_version");
        var hba = await Sql("SHOW hba_file");
        var reglages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in await psql.LignesAsync("SELECT name || '=' || setting FROM pg_settings WHERE name IN ('wal_level','max_wal_senders','max_replication_slots','hot_standby','listen_addresses','max_slot_wal_keep_size')", null, ct))
        {
            var morceaux = l.Split('=', 2);
            if (morceaux.Length == 2) reglages[morceaux[0]] = morceaux[1];
        }
        c.Sortie.EcrireLigne($"PostgreSQL {version} · pg_hba.conf : {hba}");
        foreach (var r in reglages.OrderBy(r => r.Key, StringComparer.OrdinalIgnoreCase)) c.Sortie.EcrireLigne($"  {r.Key} = {r.Value}");

        // 1. Rôle de réplication
        var roleExiste = await Sql("SELECT count(*) FROM pg_roles WHERE rolname = :'r'", new() { ["r"] = roleRepl }) == "1";
        if (roleExiste) c.Sortie.EcrireLigne($"Rôle {roleRepl} : existe.");
        else if (essai) OutilsSecondServeur.Etape(c, mode, $"Création du rôle {roleRepl} (LOGIN REPLICATION, mot de passe demandé).");
        else
        {
            var mdpRepl = c.Saisie.DemanderSecret($"Mot de passe à donner au rôle {roleRepl} (à noter pour initialiser-second-serveur.ps1)");
            if (mdpRepl.Length < 12) throw new ExceptionOutil("Mot de passe de réplication : 12 caractères au moins.");
            await Sql("SELECT format('CREATE ROLE %I LOGIN REPLICATION PASSWORD %L', :'r', :'p') \\gexec", new() { ["r"] = roleRepl, ["p"] = mdpRepl }, mdpRepl);
            c.Sortie.EcrireLigne($"Rôle {roleRepl} créé.");
        }

        // 2. postgresql.conf (ALTER SYSTEM : postgresql.auto.conf)
        // listen_addresses (2026-12-16) : la base n'écoute que sur ce PC et sur l'adresse de ce serveur (pour le 2e serveur) ; une autre valeur
        // (« * », autres adresses) est montrée et remplacée seulement avec l'accord de l'installateur, sinon l'adresse est ajoutée comme avant
        var ecoute = reglages.GetValueOrDefault("listen_addresses", "");
        var ecouteVoulue = ReseauBase.EcouteVoulue(adressePrincipal);
        string? nouvelleEcoute;
        if (ReseauBase.EcouteLimitee(ecoute, adressePrincipal)) nouvelleEcoute = null;
        else if (essai)
        {
            OutilsSecondServeur.Etape(c, mode, $"listen_addresses = '{ecoute}' : remplacement proposé par '{ecouteVoulue}' (ce PC et le 2e serveur seulement).");
            nouvelleEcoute = null;
        }
        else if (c.Saisie.Confirmer($"PostgreSQL écoute sur « {ecoute} ». Le limiter à « {ecouteVoulue} » (ce PC et le 2e serveur seulement) ?"))
            nouvelleEcoute = ecouteVoulue;
        else
        {
            nouvelleEcoute = ecoute == "*" || ecoute.Split(',').Select(s => s.Trim()).Contains(adressePrincipal) ? null : $"{ecoute},{adressePrincipal}";
            c.Avertissement($"listen_addresses gardé (« {ecoute} ») : vérifiez pg_hba.conf et le pare-feu, l'API le signalera à chaque démarrage.");
        }
        var voulus = new List<KeyValuePair<string, string>>
        {
            new("wal_level", "replica"), new("max_wal_senders", "10"), new("max_replication_slots", "10"), new("hot_standby", "on"), new("max_slot_wal_keep_size", plafond),
        };
        if (nouvelleEcoute is not null) voulus.Add(new("listen_addresses", nouvelleEcoute));
        var redemarrageNecessaire = false;
        foreach (var (k, voulu) in voulus)
        {
            var actuel = reglages.GetValueOrDefault(k, "");
            var deja = k switch
            {
                "max_slot_wal_keep_size" => actuel != "-1",   // déjà plafonné : on garde le plafond choisi
                "max_wal_senders" or "max_replication_slots" => int.TryParse(actuel, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 10,
                _ => actuel == voulu,
            };
            if (deja) continue;
            if (k is "wal_level" or "max_wal_senders" or "max_replication_slots" or "listen_addresses") redemarrageNecessaire = true;
            if (essai) { OutilsSecondServeur.Etape(c, mode, $"ALTER SYSTEM SET {k} = '{voulu}' (actuel : {actuel})"); continue; }
            await Sql("SELECT format('ALTER SYSTEM SET %s = %L', :'k', :'v') \\gexec", new() { ["k"] = k, ["v"] = voulu });
            c.Sortie.EcrireLigne($"{k} = {voulu} (était {actuel})");
        }

        // 3. pg_hba.conf : lignes pour le 2e serveur seulement. Les deux adresses : pg_hba.conf est recopié sur le 2e serveur par pg_basebackup ;
        // chaque serveur accepte ainsi l'autre, avant comme après une bascule (contrôle « deux principaux », retour)
        string[] lignes =
        [
            $"host    replication     {roleRepl}    {adresseSecond}/32    scram-sha-256    # 2e serveur : réplication",
            $"host    replication     {roleRepl}    {adressePrincipal}/32    scram-sha-256    # principal : réplication après une bascule",
            $"host    {baseNom}    {appUser}    {adresseSecond}/32    scram-sha-256    # 2e serveur : contrôle et relevé",
            $"host    {baseNom}    {appUser}    {adressePrincipal}/32    scram-sha-256    # principal : contrôle « deux principaux »",
        ];
        var contenu = File.Exists(hba) ? File.ReadAllLines(hba) : [];
        var maintenantHba = c.Systeme.Maintenant();
        var copieHba = $"{hba}.avant-second-serveur-{maintenantHba.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";

        // 3 bis (2026-12-16). Règles qui ouvrent la base à plus d'une machine distante (all, samenet, domaine, plage d'adresses) : montrées, puis
        // mises en commentaire (jamais supprimées) avec l'accord de l'installateur. Lues dans pg_hba_file_rules (superutilisateur).
        // Seules celles du fichier principal sont modifiées : le n° de ligne d'une règle d'un fichier inclus (include, include_dir) est
        // celui de ce fichier-là ; elle est seulement signalée (revue du 2026-12-16)
        var regles = await psql.LignesAsync(
            "SELECT line_number || '|' || type || '|' || coalesce(address, '') || '|' || coalesce(netmask, '') || '|' || coalesce(auth_method, '') || '|' || coalesce(file_name, '') FROM pg_hba_file_rules WHERE error IS NULL ORDER BY file_name, line_number",
            null, ct);
        var toutesLarges = regles.Select(ReseauBase.LireRegle).Where(r => r is not null && ReseauBase.EstLarge(r)).Select(r => r!).ToList();
        foreach (var r in toutesLarges.Where(r => !ReseauBase.DansFichier(r, hba)))
            c.Avertissement($"Règle trop large dans {r.Fichier ?? "un fichier inconnu"}, ligne {r.Ligne} ({r.Type} {r.Adresse} {r.Masque}) : non modifiée, à corriger par l'administrateur.");
        var larges = toutesLarges.Where(r => ReseauBase.DansFichier(r, hba))
            .Where(r => r.Ligne >= 1 && r.Ligne <= contenu.Length && contenu[r.Ligne - 1].TrimStart().StartsWith("host", StringComparison.OrdinalIgnoreCase)).ToList();
        if (larges.Count > 0)
        {
            foreach (var r in larges) c.Avertissement($"pg_hba.conf, ligne {r.Ligne} trop large : {contenu[r.Ligne - 1].Trim()}");
            if (essai) OutilsSecondServeur.Etape(c, mode, $"{larges.Count} règle(s) trop large(s) mises en commentaire après accord.");
            else if (c.Saisie.Confirmer($"Mettre en commentaire ces {larges.Count} règle(s) (copie gardée : {copieHba}) ? Les postes passent par l'API, pas par la base."))
            {
                if (!File.Exists(copieHba)) File.Copy(hba, copieHba);
                foreach (var r in larges)
                    contenu[r.Ligne - 1] = $"# retiré par preparer-principal le {maintenantHba.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} : {contenu[r.Ligne - 1]}";
                File.WriteAllLines(hba, contenu, OutilsSecondServeur.Utf8SansSignature);
                c.Sortie.EcrireLigne($"pg_hba.conf : {larges.Count} règle(s) trop large(s) mise(s) en commentaire.");
            }
            else c.Avertissement("Règles trop larges gardées : la base reste joignable depuis le réseau ; l'API le signalera à chaque démarrage.");
        }
        var manquantes = lignes.Where(l =>
        {
            var voulue = OutilsSecondServeur.NormaliserLigne(l);
            return !contenu.Any(x => Regex.Replace(x, @"\s+", " ").Trim().StartsWith(voulue, StringComparison.Ordinal));
        }).ToList();
        if (manquantes.Count == 0) c.Sortie.EcrireLigne("pg_hba.conf : lignes du 2e serveur déjà présentes.");
        else if (essai) foreach (var l in manquantes) OutilsSecondServeur.Etape(c, mode, $"pg_hba.conf, ligne ajoutée : {l}");
        else
        {
            if (!File.Exists(copieHba)) File.Copy(hba, copieHba);
            File.AppendAllLines(hba, ["", $"# ---- 2e serveur de l'officine ({maintenantHba.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}) ----", .. manquantes], OutilsSecondServeur.Utf8SansSignature);
            c.Sortie.EcrireLigne($"pg_hba.conf complété (copie gardée : {copieHba}).");
        }

        // 4. Slot de réplication
        if (await Sql("SELECT count(*) FROM pg_replication_slots WHERE slot_name = :'s'", new() { ["s"] = slot }) == "1") c.Sortie.EcrireLigne($"Slot {slot} : existe.");
        else if (essai) OutilsSecondServeur.Etape(c, mode, $"Création du slot physique {slot}.");
        else if (reglages.GetValueOrDefault("wal_level") == "minimal") c.Avertissement("Slot créé après le redémarrage seulement (wal_level = minimal) : relancez ce script après -Redemarrer.");
        else
        {
            await Sql("SELECT pg_create_physical_replication_slot(:'s', true)", new() { ["s"] = slot });
            c.Sortie.EcrireLigne($"Slot {slot} créé.");
        }

        // 5. Lecture du retard par l'API (écran « 2e serveur »)
        if (await Sql("SELECT pg_has_role(:'u', 'pg_monitor', 'MEMBER')", new() { ["u"] = appUser }) == "t") c.Sortie.EcrireLigne($"{appUser} : membre de pg_monitor.");
        else if (essai) OutilsSecondServeur.Etape(c, mode, $"GRANT pg_monitor TO {appUser}.");
        else
        {
            await Sql("SELECT format('GRANT pg_monitor TO %I', :'u') \\gexec", new() { ["u"] = appUser });
            c.Sortie.EcrireLigne($"pg_monitor donné à {appUser}.");
        }

        // 6. Prise en compte
        if (essai)
        {
            OutilsSecondServeur.Etape(c, mode, "Rechargement de la configuration" + (redemarrageNecessaire ? " ; REDÉMARRAGE de PostgreSQL nécessaire (-Redemarrer)" : "") + ".");
            c.Sortie.EcrireLigne($"{mode} Simulation terminée : rien n'a été modifié.");
            return 0;
        }
        await Sql("SELECT pg_reload_conf()");
        if (redemarrageNecessaire)
        {
            if (servicePg.Length == 0) servicePg = await OutilsSecondServeur.ServicePostgresAsync(c, ct) ?? "";
            if (redemarrer)
            {
                c.Sortie.EcrireLigne($"Redémarrage de {servicePg} (les postes attendent quelques secondes)...");
                await ServicesWindows.RedemarrerAsync(c, servicePg, ct);
                if (await Sql("SELECT count(*) FROM pg_replication_slots WHERE slot_name = :'s'", new() { ["s"] = slot }) != "1")
                    await Sql("SELECT pg_create_physical_replication_slot(:'s', true)", new() { ["s"] = slot });
                c.Sortie.EcrireLigne("PostgreSQL redémarré.");
            }
            else c.Avertissement($"Redémarrage de PostgreSQL nécessaire (wal_level, listen_addresses…) : à un moment calme, relancez avec -Redemarrer ou redémarrez le service {servicePg}.");
        }
        c.Sortie.EcrireLigne($"Principal prêt. Ensuite, sur le 2e serveur : initialiser-second-serveur.ps1 -Principal {adressePrincipal}.");
        c.Sortie.EcrireLigne($"Dans l'appsettings de l'API de ce serveur : « SecondServeur:AutreServeur » = {adresseSecond} (contrôle « jamais deux principaux »).");
        return 0;
    }
}
