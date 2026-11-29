using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>
/// Contrôle de CE serveur (principal ou 2e serveur) et relevé pour l'écran « 2e serveur » (script livré verifier-second-serveur.ps1). Lit sans rien
/// modifier ; avec -Principal et sans -Essai, inscrit le relevé dans la table serveur_officine du PRINCIPAL (requête paramétrée par variables psql).
/// Les clés ne sont jamais affichées : seulement leur empreinte.
/// </summary>
public sealed class VerifierSecondServeur : CommandeOutil
{
    public override string Nom => "verifier-second-serveur";
    public override IReadOnlyList<string> Parametres =>
    [
        "Principal", "Base", "AppUser", "Port", "PgBin", "SuperUser", "DossierApi", "ServiceApi", "DossierChifa", "DossierMdn",
        "EmpreinteJetonPrincipal", "EmpreinteCleInterServeursPrincipal", "Essai",
    ];

    private const string Releve = """
        INSERT INTO serveur_officine (nom, role, version_api, cle_presente, empreinte_cle, imprimantes, dossier_chifa_joignable, dossier_mdn_joignable, releve_le)
        VALUES (:'nom', CASE WHEN :'second' = 'true' THEN 'second' ELSE 'principal' END, NULLIF(:'version', ''), :'cle'::boolean, NULLIF(:'empreinte', ''),
                NULLIF(:'imprimantes', ''), NULLIF(:'chifa', '')::boolean, NULLIF(:'mdn', '')::boolean, now())
        ON CONFLICT (nom) DO UPDATE SET version_api = EXCLUDED.version_api, cle_presente = EXCLUDED.cle_presente, empreinte_cle = EXCLUDED.empreinte_cle,
            imprimantes = EXCLUDED.imprimantes, dossier_chifa_joignable = COALESCE(EXCLUDED.dossier_chifa_joignable, serveur_officine.dossier_chifa_joignable),
            dossier_mdn_joignable = COALESCE(EXCLUDED.dossier_mdn_joignable, serveur_officine.dossier_mdn_joignable), releve_le = now(),
            role = CASE WHEN :'second' = 'true' THEN 'second' ELSE serveur_officine.role END;
        """;

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var principal = a.Texte("Principal");
        var baseNom = a.Texte("Base", "tracodex");
        var appUser = a.Texte("AppUser", "pharma_app");
        var port = a.Entier("Port", 5432);
        var superUser = a.Texte("SuperUser", "postgres");
        var dossierApi = a.Texte("DossierApi", "C:\\Program Files\\Tracodex\\Api");
        var serviceApi = a.Texte("ServiceApi", "Tracodex API");
        var dossierChifa = a.Texte("DossierChifa");
        var dossierMdn = a.Texte("DossierMdn");
        var empJetonPrincipal = a.Texte("EmpreinteJetonPrincipal");
        var empInterPrincipal = a.Texte("EmpreinteCleInterServeursPrincipal");
        var essai = a.Drapeau("Essai");

        if (principal.Length > 0) OutilsSecondServeur.ControlerIp(principal, $"Adresse IPv4 invalide : {principal}");
        if (!OutilsSecondServeur.NomSimple.IsMatch(baseNom) || !OutilsSecondServeur.NomSimple.IsMatch(appUser)) throw new ExceptionOutil("Nom de base ou de compte invalide.");
        var mode = OutilsSecondServeur.Mode(essai);
        var pgBin = OutilsSecondServeur.PgBin(c, a.Texte("PgBin"));
        var nom = OutilsSecondServeur.NomOrdinateur(c).Trim().ToUpperInvariant();

        // Base locale (lecture seule)
        var mdpSuper = c.Saisie.DemanderSecret($"Mot de passe du superutilisateur PostgreSQL local ({superUser})");
        var local = new PsqlSecond(c, pgBin, "localhost", port, superUser, "postgres", mdpSuper);
        var second = await local.ValeurAsync("SELECT pg_is_in_recovery()", ct) == "t";
        c.Sortie.EcrireLigne($"Serveur {nom} : {(second ? "2e serveur (base en lecture seule)" : "principal (base en écriture)")}");
        if (second)
        {
            var r = await local.ValeurAsync("SELECT COALESCE((SELECT status || ' depuis ' || COALESCE(sender_host, '?') FROM pg_stat_wal_receiver), 'AUCUNE RÉCEPTION') || '|' || COALESCE(pg_wal_lsn_diff(pg_last_wal_receive_lsn(), pg_last_wal_replay_lsn())::bigint, 0) || '|' || COALESCE(round(EXTRACT(EPOCH FROM now() - pg_last_xact_replay_timestamp()))::text, '?')", ct);
            var morceaux = r.Split('|');
            c.Sortie.EcrireLigne($"Réception : {morceaux[0]} · à rejouer : {(morceaux.Length > 1 ? morceaux[1] : "")} octets · dernière transaction rejouée il y a {(morceaux.Length > 2 ? morceaux[2] : "")} s (normal si l'officine est calme).");
        }
        else
        {
            var lignes = await local.LignesAsync("SELECT COALESCE(state, '?') || ' · ' || COALESCE(host(client_addr), '?') || ' · retard ' || COALESCE(pg_wal_lsn_diff(pg_current_wal_lsn(), replay_lsn)::bigint::text, '?') || ' octets' FROM pg_stat_replication", null, ct);
            var utiles = lignes.Where(l => l.Trim().Length > 0).ToList();
            if (utiles.Count > 0) foreach (var l in utiles) c.Sortie.EcrireLigne($"Réplication : {l}");
            else c.Avertissement("Aucun 2e serveur connecté.");
            foreach (var l in (await local.LignesAsync("SELECT slot_name || ' · actif : ' || active || ' · ' || COALESCE(wal_status, '?') FROM pg_replication_slots", null, ct)).Where(l => l.Trim().Length > 0))
                c.Sortie.EcrireLigne($"Slot : {l}");
        }

        // API, clé, imprimantes, dossiers
        var exeApi = Path.Combine(dossierApi, "Tracodex.Api.exe");
        string? version = null, empreinte = null;
        if (File.Exists(exeApi))
        {
            var fv = FileVersionInfo.GetVersionInfo(exeApi);
            version = fv.FileBuildPart > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0}.{1:00}.{2}", fv.FileMajorPart, fv.FileMinorPart, fv.FileBuildPart)
                : string.Format(CultureInfo.InvariantCulture, "{0}.{1:00}", fv.FileMajorPart, fv.FileMinorPart);
            var s = await c.Lanceur.LancerAsync(new DemandeProcessus(exeApi, ["--empreinte-cle"]), ct);
            if (s.Code == 0 && Regex.Match(string.Join(" ", s.Sortie), "([0-9a-f]{16})") is { Success: true } m) empreinte = m.Groups[1].Value;
        }
        var etatService = await ServicesWindows.EtatAsync(c, serviceApi, ct);
        var demarrage = etatService is not null ? await ServicesWindows.ModeDemarrageAsync(c, serviceApi, ct) ?? "" : "absent";
        c.Sortie.EcrireLigne($"API : version {version ?? "introuvable"} · service {etatService ?? "absent"}, démarrage {demarrage}");
        if (second && etatService is not null)
        {
            // Vague 2 : le 2e serveur fait tourner l'API en veille (démarrage automatique) ; son rôle publié doit être « veille »
            string? roleApi = null;
            foreach (var url in new[] { "https://localhost:5443/api/healthcheck", "http://localhost:5080/api/healthcheck" })
            {
                roleApi = await c.Plateforme.RoleApiAsync(url, TimeSpan.FromSeconds(3), ct);
                if (!string.IsNullOrEmpty(roleApi)) break;
            }
            c.Sortie.EcrireLigne($"API en veille : rôle publié {(string.IsNullOrEmpty(roleApi) ? "aucune réponse (service arrêté, ou SecondServeur:AutreServeur non réglé)" : roleApi)}");
            if (demarrage != "Auto") c.Avertissement("2e serveur : le service de l'API devrait être en démarrage automatique (initialiser-second-serveur.ps1 le règle).");
            if (!string.IsNullOrEmpty(roleApi) && roleApi != "veille") c.Avertissement("2e serveur : le rôle publié devrait être « veille ».");
        }
        c.Sortie.EcrireLigne($"Clé de scellement : {(empreinte is not null ? $"présente, empreinte {empreinte} (à comparer à celle du principal, écran « 2e serveur »)" : "ABSENTE ou illisible")}");

        // Clé des jetons : lue par l'API elle-même (fichier protégé des secrets, ou variable Jwt__Cle d'une installation ancienne) ; jamais affichée
        string? empJetons = null;
        IReadOnlyList<string> sortieJetons = [];
        if (File.Exists(exeApi))
        {
            var s = await c.Lanceur.LancerAsync(new DemandeProcessus(exeApi, ["--empreinte-jeton"]), ct);
            if (s.Code == 0)
            {
                sortieJetons = s.Sortie;
                if (Regex.Match(string.Join(" ", s.Sortie), "([0-9a-f]{16})") is { Success: true } m) empJetons = m.Groups[1].Value;
            }
        }
        if (empJetons is null) c.Avertissement("Clé des jetons absente ou illisible sur ce PC (Tracodex.Api.exe --verifier-secrets ; installation ancienne : scripts\\mep\\migrer-secrets-serveur.ps1).");
        else
        {
            c.Sortie.EcrireLigne($"Clé des jetons : empreinte {empJetons} (doit être identique sur les deux serveurs).");
            if (empJetonPrincipal.Length > 0 && empJetonPrincipal != empJetons) c.Avertissement($"Clé des jetons DIFFÉRENTE de celle du principal ({empJetonPrincipal}) : bascule sans reconnexion, retrait et relais impossibles.");
        }
        // Clé entre serveurs (InterServeurs__Cle) : seconde ligne de la même commande ; jamais affichée, seulement son empreinte
        string? empInter = null;
        var ligneInter = sortieJetons.FirstOrDefault(l => l.Contains("clé entre serveurs", StringComparison.OrdinalIgnoreCase));
        if (ligneInter is not null && Regex.Match(ligneInter, @":\s*([0-9a-f]{16})\s*$") is { Success: true } mi) empInter = mi.Groups[1].Value;
        if (empInter is null) c.Avertissement("Clé entre serveurs (InterServeurs__Cle) absente : la signature entre les deux serveurs reste dérivée de la clé des jetons (transition ; Tracodex.Api.exe --definir-secret InterServeurs:Cle sur les deux serveurs).");
        else
        {
            c.Sortie.EcrireLigne($"Clé entre serveurs : empreinte {empInter} (doit être identique sur les deux serveurs).");
            if (empInterPrincipal.Length > 0 && empInterPrincipal != empInter) c.Avertissement($"Clé entre serveurs DIFFÉRENTE de celle du principal ({empInterPrincipal}) : les deux serveurs ne se reconnaissent plus (état, retrait, relais, alertes refusés).");
        }
        if (new[] { "Jwt__Cle", "InterServeurs__Cle", "ConnectionStrings__Pharmacie" }.Any(v => !string.IsNullOrEmpty(c.Systeme.VariableMachine(v))))
            c.Avertissement("Des secrets sont encore en variables d'environnement machine (lisibles par tout compte de ce PC) : lancer scripts\\mep\\migrer-secrets-serveur.ps1.");
        var imprimantes = string.Join(", ", c.Plateforme.Imprimantes().Where(n => !Regex.IsMatch(n, "PDF|XPS|OneNote|Fax", RegexOptions.IgnoreCase)));
        c.Sortie.EcrireLigne($"Imprimantes : {(imprimantes.Length > 0 ? imprimantes : "aucune")}");
        static string Joignable(string d) => d.Length == 0 ? "" : Directory.Exists(d) ? "true" : "false";
        var chifaOk = Joignable(dossierChifa);
        var mdnOk = Joignable(dossierMdn);
        if (dossierChifa.Length > 0) c.Sortie.EcrireLigne($"Dossier CHIFA-Officine {dossierChifa} : {(chifaOk == "true" ? "joignable" : "INJOIGNABLE")}");
        if (dossierMdn.Length > 0) c.Sortie.EcrireLigne($"Dossier MDN {dossierMdn} : {(mdnOk == "true" ? "joignable" : "INJOIGNABLE")}");

        // Relevé inscrit sur le principal (requête paramétrée : variables psql)
        if (principal.Length == 0) return 0;
        var variables = new Dictionary<string, string>
        {
            ["nom"] = nom,
            ["second"] = second ? "true" : "false",
            ["version"] = version ?? "",
            ["cle"] = empreinte is not null ? "true" : "false",
            ["empreinte"] = empreinte ?? "",
            ["imprimantes"] = imprimantes,
            ["chifa"] = chifaOk,
            ["mdn"] = mdnOk,
        };
        if (essai)
        {
            OutilsSecondServeur.Etape(c, mode, $"Relevé inscrit sur le principal {principal} (base {baseNom}, compte {appUser}) :");
            foreach (var v in variables.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase)) c.Sortie.EcrireLigne($"    {v.Key} = {v.Value}");
            c.Sortie.EcrireLigne($"{mode} Simulation terminée : rien n'a été écrit.");
            return 0;
        }
        var mdpApp = c.Saisie.DemanderSecret($"Mot de passe du compte {appUser} (base {baseNom} du principal)");
        await new PsqlSecond(c, pgBin, principal, port, appUser, baseNom, mdpApp).LignesAsync(Releve, variables, ct, mdpApp);
        c.Sortie.EcrireLigne("Relevé inscrit sur le principal : visible dans Administration › 2e serveur.");
        return 0;
    }
}
