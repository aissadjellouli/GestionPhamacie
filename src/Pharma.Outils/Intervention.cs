using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>Accès à la base de l'officine pour les commandes d'intervention (psql, valeurs passées en variables, jamais collées dans le SQL).</summary>
internal sealed class BaseIntervention
{
    private readonly ContexteOutil _c;
    private readonly string _psql, _hote, _base, _compte, _port;
    private readonly string? _pgpass, _motDePasse;

    private BaseIntervention(ContexteOutil c, string psql, string hote, int port, string baseNom, string compte, string? pgpass, string? motDePasse)
    {
        _c = c; _psql = psql; _hote = hote; _port = port.ToString(CultureInfo.InvariantCulture); _base = baseNom; _compte = compte; _pgpass = pgpass; _motDePasse = motDePasse;
    }

    /// <summary>Dossier bin de PostgreSQL : paramètre, sinon version la plus récente installée.</summary>
    public static string TrouverBin(ContexteOutil c, string donne)
    {
        var bin = donne.Length > 0 ? donne
            : InstallationPostgres.Chercher(c.Systeme, "psql.exe") ?? InstallationPostgres.DansPath(c.Systeme, "psql.exe") ?? "";
        if (bin.Length == 0) throw new ExceptionOutil("PostgreSQL introuvable (C:\\Program Files\\PostgreSQL ou variable PATH). Préciser -PgBin.");
        if (!File.Exists(Path.Combine(bin, "psql.exe"))) throw new ExceptionOutil($"psql.exe introuvable dans {bin} (préciser -PgBin, dossier bin de PostgreSQL).");
        return bin;
    }

    /// <summary>
    /// Mot de passe : jamais en paramètre. Fichier pgpass.conf du dossier des données du logiciel, sinon PGPASSWORD / pgpass de l'utilisateur, sinon
    /// saisie sans écho (impossible pour la tâche automatique : elle repart avec le code 2 et la fermeture se termine à la main).
    /// </summary>
    public static BaseIntervention Ouvrir(ContexteOutil c, string pgBin, string hote, int port, string baseNom, string compte, bool automatique)
    {
        OutilsPostgres.ControlerNomBase(baseNom);
        var pgpass = Path.Combine(DonneesProgramme.Racine(c.Systeme), "pgpass.conf");
        string? fichier = File.Exists(pgpass) ? pgpass : null;
        string? mdp = null;
        if (fichier is null && string.IsNullOrEmpty(c.Systeme.Variable("PGPASSWORD")))
        {
            var perso = c.Systeme.Variable("PGPASSFILE") is { Length: > 0 } f ? f : Path.Combine(c.Systeme.DossierAppData, "postgresql", "pgpass.conf");
            if (!File.Exists(perso))
            {
                if (automatique) throw new ExceptionOutil("Mot de passe de la base indisponible pour la tâche automatique (fichier pgpass.conf absent) : relancer fermer-intervention à la main.", 2);
                mdp = c.Saisie.DemanderSecret($"Mot de passe PostgreSQL du compte {compte}");
                if (mdp.Length == 0) throw new ExceptionOutil($"Mot de passe vide pour le compte {compte}.");
            }
        }
        return new BaseIntervention(c, Path.Combine(pgBin, "psql.exe"), hote, port, baseNom, compte, fichier, mdp);
    }

    public async Task<string> ScalaireAsync(string sql, IReadOnlyDictionary<string, string> variables, CancellationToken ct)
    {
        var env = new Dictionary<string, string?> { ["PGCLIENTENCODING"] = "UTF8" };
        if (_pgpass is not null) env["PGPASSFILE"] = _pgpass;
        if (_motDePasse is not null) env["PGPASSWORD"] = _motDePasse;
        var r = await _c.Lanceur.LancerAsync(new DemandeProcessus(_psql,
            ["-h", _hote, "-p", _port, "-U", _compte, "-d", _base, "-w", "-X", "-q", "-tA", "-v", "ON_ERROR_STOP=1", "-f", "-"])
        { Environnement = env, Entree = OutilsPostgres.EntreeAvecVariables(sql, variables) }, ct);
        if (r.Code != 0) throw new ExceptionOutil($"psql a échoué (compte {_compte}, base {_base}) :\n{string.Join("\n", r.Lignes)}");
        return string.Join("\n", r.Sortie.Where(l => l.Trim().Length > 0)).Trim();
    }
}

internal static class Intervention
{
    public const string NomFichierEtat = "intervention-en-cours.txt";

    public static string DossierEtat(ContexteOutil c, ArgumentsOutil a) =>
        a.Texte("DossierEtat") is { Length: > 0 } d ? d : Path.Combine(DonneesProgramme.Racine(c.Systeme), "Intervention");

    public static string Date(DateTimeOffset d) => d.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    public static string Base64(string texte) => Convert.ToBase64String(new UTF8Encoding(false).GetBytes(texte));

    public static void ControlerExecutable(ContexteOutil c)
    {
        if (!Path.GetFileName(c.ExecutableOutil).Equals("Tracodex.Api.exe", StringComparison.OrdinalIgnoreCase))
            throw new ExceptionOutil($"La tâche de secours doit relancer Tracodex.Api.exe : lancer le script livré (exécutable en cours : « {Path.GetFileName(c.ExecutableOutil)} »).");
    }

    /// <summary>Dossier d'état : SYSTEM et Administrateurs seulement (identifiants fixes de Windows).</summary>
    public static async Task ProtegerDossierAsync(ContexteOutil c, string dossier, CancellationToken ct)
    {
        Directory.CreateDirectory(dossier);
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [dossier, "/inheritance:r", "/grant:r", "*S-1-5-32-544:(OI)(CI)F", "/grant:r", "*S-1-5-18:(OI)(CI)F"]), ct);
        if (r.Code != 0) throw new ExceptionOutil($"Droits du dossier {dossier} non réglés (icacls, code {r.Code}) : {string.Join(' ', r.Lignes)}");
    }
}

/// <summary>
/// Ouvre un compte Windows « intervention » temporaire pour un réparateur ou un tiers (lot « export », 2026-12-13). À lancer dans une invite ouverte en
/// administrateur (script livré ouvrir-intervention.ps1) : l'API, qui tourne sous un compte de service sans droit d'administrateur, ne crée aucun compte
/// Windows. Compte à nom fixe, mot de passe aléatoire affiché UNE fois à l'écran, expiration à la fin prévue, tâche de secours SYSTEM qui ferme à l'échéance,
/// traces Windows activées (ouvertures de session, accès au dossier des données PostgreSQL), ligne dans intervention_technique. Niveau de droits explicite.
/// </summary>
public sealed class OuvrirIntervention : CommandeOutil
{
    public override string Nom => "ouvrir-intervention";
    public override IReadOnlyList<string> Parametres =>
        ["Intervenant", "Societe", "Motif", "ReferenceCentrale", "DureeHeures", "Niveau", "Base", "CompteBase", "Hote", "Port", "PgBin", "DossierDonneesPostgres", "DossierEtat"];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        c.ExigerAdministrateur(false, "À lancer dans une fenêtre PowerShell ouverte en administrateur : l'API ne crée aucun compte Windows.");

        // ---- Contrôles : rien n'est modifié tant qu'un seul échoue ----
        var intervenant = RegleIntervention.Ligne(a, "Intervenant", true, 100);
        var societe = RegleIntervention.Ligne(a, "Societe", false, 100);
        var motif = RegleIntervention.Ligne(a, "Motif", true, 300);
        long? reference = null;
        if (a.Present("ReferenceCentrale"))
            reference = long.TryParse(a.Texte("ReferenceCentrale"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n
                : throw new ExceptionOutil("-ReferenceCentrale : n° d'intervention du serveur central (nombre entier positif).");
        var heures = RegleIntervention.Duree(a);
        var administrateur = RegleIntervention.Administrateur(a);
        var ouvertePar = $"{c.Systeme.Variable("USERDOMAIN")}\\{c.Systeme.Variable("USERNAME")}";
        if (ouvertePar.Length < 3 || ouvertePar.StartsWith('\\') || ouvertePar.EndsWith('\\')) throw new ExceptionOutil("Compte Windows de l'administrateur non identifié (USERDOMAIN, USERNAME) : intervention non ouverte.");
        Intervention.ControlerExecutable(c);

        var dossierEtat = Intervention.DossierEtat(c, a);
        var fichierEtat = Path.Combine(dossierEtat, Intervention.NomFichierEtat);
        if (File.Exists(fichierEtat)) throw new ExceptionOutil($"Une intervention est déjà ouverte (état local {fichierEtat}) : la fermer d'abord (fermer-intervention).");
        if (c.ComptesTemporaires.Existe(RegleIntervention.CompteWindows))
            throw new ExceptionOutil($"Le compte {RegleIntervention.CompteWindows} existe déjà : une intervention n'est pas fermée. Lancer fermer-intervention.");

        var pgBin = BaseIntervention.TrouverBin(c, a.Texte("PgBin"));
        var donneesPg = a.Texte("DossierDonneesPostgres");
        if (donneesPg.Length == 0)
        {
            var parDefaut = Path.Combine(Directory.GetParent(pgBin)?.FullName ?? pgBin, "data");
            if (!Directory.Exists(parDefaut))
                throw new ExceptionOutil("Dossier des données PostgreSQL introuvable : préciser -DossierDonneesPostgres (la lecture de ce dossier doit être tracée pendant l'intervention).");
            donneesPg = parDefaut;
        }
        if (!Directory.Exists(donneesPg)) throw new ExceptionOutil($"Dossier des données PostgreSQL introuvable : {donneesPg}.");
        var hote = a.Texte("Hote", "localhost");
        var port = a.Entier("Port", 5432);
        var baseNom = a.Texte("Base", "tracodex");
        var compteBase = a.Texte("CompteBase", "pharma_app");

        var base_ = BaseIntervention.Ouvrir(c, pgBin, hote, port, baseNom, compteBase, automatique: false);
        var ouvertes = await base_.ScalaireAsync("SELECT count(*) FROM intervention_technique WHERE fermee_le IS NULL;", new Dictionary<string, string>(), ct);
        if (ouvertes != "0") throw new ExceptionOutil("Une intervention est déjà ouverte dans la base (intervention_technique) : la fermer d'abord (fermer-intervention).");

        // ---- Ouverture : chaque étape ajoute son annulation ; au moindre échec, tout ce qui a été fait est défait ----
        var maintenant = new DateTimeOffset(c.Systeme.Maintenant());
        var finPrevue = maintenant.AddHours(heures);
        var annulations = new Stack<(string Libelle, Func<Task> Action)>();
        var reussi = false;
        var motDePasse = RegleIntervention.GenererMotDePasse();
        try
        {
            c.Etape($"Ouverture de l'intervention de {intervenant} ({(administrateur ? "droits ADMINISTRATEUR" : "droits standard")}, {heures} h)");

            await Intervention.ProtegerDossierAsync(c, dossierEtat, ct);

            // 1. Audit Windows : état d'avant noté, puis ouvertures de session et accès aux fichiers tracés
            var sauvegardeAudit = Path.Combine(dossierEtat, "audit-avant.csv");
            var lecture = await c.Lanceur.LancerAsync(new DemandeProcessus("auditpol.exe", ["/backup", "/file:" + sauvegardeAudit]), ct);
            if (lecture.Code != 0 || !File.Exists(sauvegardeAudit)) throw new ExceptionOutil($"État de l'audit Windows non lu (auditpol, code {lecture.Code}) : intervention non ouverte. {string.Join(' ', lecture.Lignes)}");
            IReadOnlyDictionary<string, int> avant;
            try { avant = AuditIntervention.LireSauvegarde(await File.ReadAllTextAsync(sauvegardeAudit, ct)); }
            finally { File.Delete(sauvegardeAudit); }
            foreach (var guid in AuditIntervention.SousCategories)
            {
                var voulu = AuditIntervention.Voulu(guid, avant[guid]);
                if (voulu == avant[guid]) continue;
                var r = await c.Lanceur.LancerAsync(new DemandeProcessus("auditpol.exe", AuditIntervention.Arguments(guid, voulu)), ct);
                var valeurAvant = avant[guid];
                annulations.Push(($"audit {guid} remis comme avant", async () => await c.Lanceur.LancerAsync(new DemandeProcessus("auditpol.exe", AuditIntervention.Arguments(guid, valeurAvant)), CancellationToken.None)));
                if (r.Code != 0) throw new ExceptionOutil($"Audit Windows non activé (auditpol, code {r.Code}) : {string.Join(' ', r.Lignes)}");
            }
            c.Ok("audit Windows activé (ouvertures de session, accès aux fichiers) ; état d'avant noté");

            // 2. Compte local temporaire (mot de passe en mémoire seulement)
            c.ComptesTemporaires.CreerTemporaire(RegleIntervention.CompteWindows, motDePasse,
                "Compte d'intervention temporaire Tracodex (ne pas utiliser en dehors d'une intervention)", finPrevue.LocalDateTime, administrateur);
            annulations.Push(("compte supprimé", () => { c.ComptesTemporaires.SupprimerAvecProfil(RegleIntervention.CompteWindows); return Task.CompletedTask; }));
            c.Ok($"compte {RegleIntervention.CompteWindows} créé, expire le {finPrevue.LocalDateTime:yyyy-MM-dd HH:mm}");

            // 3. Accès au dossier des données PostgreSQL : tracé (SACL lecture)
            c.AuditFichiers.AjouterLecture(donneesPg, RegleIntervention.CompteWindows);
            annulations.Push(("audit du dossier des données retiré", () => { c.AuditFichiers.Retirer(donneesPg, RegleIntervention.CompteWindows); return Task.CompletedTask; }));
            c.Ok($"accès au dossier des données PostgreSQL tracé : {donneesPg}");

            // 4. Tâche de secours SYSTEM : ferme l'intervention à l'échéance, même si personne ne la ferme
            if (c.Planificateur.Existe(RegleIntervention.TacheSecours)) c.Planificateur.Supprimer(RegleIntervention.TacheSecours);
            c.Planificateur.CreerUneFoisSysteme(RegleIntervention.TacheSecours, c.ExecutableOutil, "outil fermer-intervention --Automatique",
                Path.GetDirectoryName(c.ExecutableOutil) ?? "", finPrevue.LocalDateTime, "Ferme l'intervention d'un tiers à l'échéance (compte d'intervention, audit, rapport)");
            annulations.Push(("tâche de secours supprimée", () => { c.Planificateur.Supprimer(RegleIntervention.TacheSecours); return Task.CompletedTask; }));
            c.Ok($"tâche de secours « {RegleIntervention.TacheSecours} » : fermeture automatique le {finPrevue.LocalDateTime:yyyy-MM-dd HH:mm}");

            // 5. État local (sans mot de passe)
            var etat = new EtatIntervention(0, RegleIntervention.CompteWindows, maintenant, finPrevue, administrateur, intervenant, societe, motif, ouvertePar, reference,
                donneesPg, hote, port, baseNom, compteBase, pgBin, avant, null);
            await File.WriteAllTextAsync(fichierEtat, etat.Serialiser(), new UTF8Encoding(false), ct);
            annulations.Push(("état local supprimé", () => { File.Delete(fichierEtat); return Task.CompletedTask; }));

            // 6. Ligne de la base : dernière étape (la table ne se supprime jamais)
            const string sql = """
                INSERT INTO intervention_technique (ouverte_le, fin_prevue_le, compte_windows, intervenant, societe, motif, ouverte_par, reference_centrale)
                VALUES (:'ouverte'::timestamptz, :'fin'::timestamptz, :'compte', :'intervenant', NULLIF(:'societe', ''), :'motif', :'ouverte_par', NULLIF(:'reference', '')::bigint)
                RETURNING id;
                """;
            var sortie = await base_.ScalaireAsync(sql, new Dictionary<string, string>
            {
                ["ouverte"] = Intervention.Date(maintenant),
                ["fin"] = Intervention.Date(finPrevue),
                ["compte"] = RegleIntervention.CompteWindows,
                ["intervenant"] = intervenant,
                ["societe"] = societe,
                ["motif"] = motif,
                ["ouverte_par"] = ouvertePar,
                ["reference"] = reference?.ToString(CultureInfo.InvariantCulture) ?? "",
            }, ct);
            var id = sortie.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => Regex.IsMatch(l, @"^\d+$"));
            if (id is null || !long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var numero))
                throw new ExceptionOutil("La base n'a pas rendu le numéro de l'intervention : ouverture annulée.");
            try { await File.WriteAllTextAsync(fichierEtat, (etat with { Id = numero }).Serialiser(), new UTF8Encoding(false), ct); }
            catch (IOException e) { c.Attention($"N° de l'intervention non noté dans l'état local ({e.Message}) : la fermeture le retrouvera dans la base."); }
            c.Ok($"intervention n° {numero} inscrite dans la base (intervention_technique)");
            reussi = true;

            c.Sortie.EcrireLigne();
            c.Sortie.EcrireLigne("   COMPTE : " + RegleIntervention.CompteWindows, CouleurSortie.Cyan);
            // Seul endroit où le mot de passe est écrit : l'écran, une fois. Ni disque, ni base, ni journal : il ne peut pas être relu.
            c.Sortie.EcrireLigne("   MOT DE PASSE (affiché une seule fois, à remettre à l'intervenant) : " + motDePasse, CouleurSortie.Cyan);
            c.Sortie.EcrireLigne();
            c.Info($"Fermeture : automatique le {finPrevue.LocalDateTime:yyyy-MM-dd HH:mm}, ou avant par « fermer-intervention.ps1 ». Le rapport est remis au titulaire à la fermeture.");
            return 0;
        }
        finally
        {
            if (!reussi)
                while (annulations.Count > 0)
                {
                    var (libelle, action) = annulations.Pop();
                    try { await action(); }
                    catch (Exception e) when (e is ExceptionOutil or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
                    {
                        c.Attention($"Annulation incomplète : {libelle} a échoué ({e.Message}). Lancer fermer-intervention pour terminer.");
                    }
                }
        }
    }
}

/// <summary>
/// Ferme l'intervention : désactive puis supprime le compte, remet l'audit comme avant, rassemble les traces de la fenêtre de l'intervention (sessions et accès
/// au dossier des données, arrêts et démarrages de PostgreSQL, connexions à la base hors API), écrit le rapport dans intervention_technique et le met en file
/// pour le titulaire (e-mail, type « surveillance »). Manuelle, ou automatique à l'échéance par la tâche SYSTEM de secours (-Automatique).
/// Code de retour : 0 fermée et rapport écrit ; 2 compte fermé mais base inaccessible (relancer à la main) ; 1 refus.
/// </summary>
public sealed class FermerIntervention : CommandeOutil
{
    public override string Nom => "fermer-intervention";
    public override IReadOnlyList<string> Parametres => ["Automatique", "Base", "CompteBase", "Hote", "Port", "PgBin", "DossierEtat"];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        c.ExigerAdministrateur(false, "À lancer dans une fenêtre PowerShell ouverte en administrateur.");
        var automatique = a.Drapeau("Automatique");
        var dossierEtat = Intervention.DossierEtat(c, a);
        var fichierEtat = Path.Combine(dossierEtat, Intervention.NomFichierEtat);
        var maintenant = new DateTimeOffset(c.Systeme.Maintenant());
        var etapes = new List<string>();

        EtatIntervention? etat = File.Exists(fichierEtat) ? EtatIntervention.Lire(await File.ReadAllTextAsync(fichierEtat, ct)) : null;
        BaseIntervention? base_ = null;
        async Task<BaseIntervention> BaseAsync()
        {
            if (base_ is not null) return base_;
            var bin = BaseIntervention.TrouverBin(c, a.Texte("PgBin", etat?.PgBin ?? ""));
            return base_ = BaseIntervention.Ouvrir(c, bin, a.Texte("Hote", etat?.Hote is { Length: > 0 } h ? h : "localhost"), a.Entier("Port", etat?.Port ?? 5432),
                a.Texte("Base", etat?.Base is { Length: > 0 } b ? b : "tracodex"), a.Texte("CompteBase", etat?.CompteBase is { Length: > 0 } cb ? cb : "pharma_app"), automatique);
        }

        try
        {
            if (etat is null)
            {
                // État local absent (fichier perdu) : l'intervention ouverte est retrouvée dans la base
                var json = await (await BaseAsync()).ScalaireAsync(
                    "SELECT COALESCE(json_agg(json_build_object('id', id, 'ouverte', ouverte_le, 'fin', fin_prevue_le, 'compte', compte_windows, 'intervenant', intervenant, "
                    + "'societe', COALESCE(societe, ''), 'motif', motif, 'ouverte_par', ouverte_par, 'reference', reference_centrale)), '[]'::json) FROM intervention_technique WHERE fermee_le IS NULL;",
                    new Dictionary<string, string>(), ct);
                using var doc = JsonDocument.Parse(json);
                var ligne = doc.RootElement.EnumerateArray().FirstOrDefault();
                if (ligne.ValueKind != JsonValueKind.Object) { c.Sortie.EcrireLigne("Aucune intervention ouverte : rien à fermer."); return 0; }
                etat = new EtatIntervention(ligne.GetProperty("id").GetInt64(), ligne.GetProperty("compte").GetString() ?? RegleIntervention.CompteWindows,
                    ligne.GetProperty("ouverte").GetDateTimeOffset(), ligne.GetProperty("fin").GetDateTimeOffset(), null, ligne.GetProperty("intervenant").GetString() ?? "",
                    ligne.GetProperty("societe").GetString() ?? "", ligne.GetProperty("motif").GetString() ?? "", ligne.GetProperty("ouverte_par").GetString() ?? "",
                    ligne.GetProperty("reference").ValueKind == JsonValueKind.Number ? ligne.GetProperty("reference").GetInt64() : null, "", "", 0, "", "", "",
                    new Dictionary<string, int>(), null);
                etapes.Add("État local de l'intervention absent : niveau de droits et état d'audit d'avant non connus ; l'audit n'a pas été remis à la main par l'outil.");
                c.Attention(etapes[^1]);
            }
        }
        catch (ExceptionOutil e) when (etat is null)
        {
            // Sans état local ni accès à la base, rien n'indique quel compte fermer : on ferme celui qui porte le nom fixe
            etat = new EtatIntervention(0, RegleIntervention.CompteWindows, maintenant, maintenant, null, "", "", "", "", null, "", "", 0, "", "", "", new Dictionary<string, int>(), null);
            etapes.Add($"Base inaccessible et état local absent ({e.Message}) : seul le compte Windows a été fermé, rapport non écrit.");
        }

        var courant = etat!;
        var fermeeLe = courant.WindowsFermeLe ?? maintenant;
        if (courant.WindowsFermeLe is null)
        {
            c.Etape($"Fermeture du compte {courant.Compte}");

            async Task EtapeAsync(string libelle, Func<Task> action)
            {
                try { await action(); etapes.Add(libelle + " : fait."); c.Ok(libelle); }
                catch (Exception e) when (e is ExceptionOutil or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or System.Security.SecurityException)
                {
                    etapes.Add($"{libelle} : ÉCHEC ({e.Message}) : à faire à la main.");
                    c.Attention($"{libelle} : échec ({e.Message})");
                }
            }

            // Sessions encore ouvertes : fermées d'abord, pour qu'aucune session ne survive au compte
            await EtapeAsync("sessions ouvertes du compte fermées", async () =>
            {
                var q = await c.Lanceur.LancerAsync(new DemandeProcessus("query.exe", ["user"]), ct);
                foreach (var ligne in q.Sortie.Where(l => l.Contains(courant.Compte, StringComparison.OrdinalIgnoreCase)))
                {
                    var id = ligne.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault(t => t.All(char.IsAsciiDigit));
                    if (id is not null) await c.Lanceur.LancerAsync(new DemandeProcessus("logoff.exe", [id]), ct);
                }
            });
            await EtapeAsync("compte désactivé", () => { if (c.ComptesTemporaires.Existe(courant.Compte)) c.ComptesTemporaires.Desactiver(courant.Compte); return Task.CompletedTask; });
            if (courant.DossierDonneesPostgres.Length > 0)
                await EtapeAsync("audit du dossier des données retiré", () => { if (c.ComptesTemporaires.Existe(courant.Compte)) c.AuditFichiers.Retirer(courant.DossierDonneesPostgres, courant.Compte); return Task.CompletedTask; });
            await EtapeAsync("audit Windows remis comme avant", async () =>
            {
                foreach (var (guid, valeur) in courant.AuditAvant)
                {
                    var r = await c.Lanceur.LancerAsync(new DemandeProcessus("auditpol.exe", AuditIntervention.Arguments(guid, valeur)), ct);
                    if (r.Code != 0) throw new ExceptionOutil($"auditpol, code {r.Code}");
                }
            });
            await EtapeAsync("compte supprimé", () =>
            {
                if (!c.ComptesTemporaires.Existe(courant.Compte)) return Task.CompletedTask;
                if (!c.ComptesTemporaires.SupprimerAvecProfil(courant.Compte))
                    etapes.Add($"Profil Windows de {courant.Compte} non supprimé (session encore chargée) : supprimer C:\\Users\\{courant.Compte} après un redémarrage.");
                return Task.CompletedTask;
            });
            await EtapeAsync("tâche de secours supprimée", () => { if (c.Planificateur.Existe(RegleIntervention.TacheSecours)) c.Planificateur.Supprimer(RegleIntervention.TacheSecours); return Task.CompletedTask; });

            fermeeLe = maintenant;
            courant = courant with { WindowsFermeLe = fermeeLe };
            if (Directory.Exists(dossierEtat)) await File.WriteAllTextAsync(fichierEtat, courant.Serialiser(), new UTF8Encoding(false), ct);
        }

        // ---- Traces de la fenêtre de l'intervention ----
        c.Etape("Traces de l'intervention");
        var debut = courant.Ouverte.AddMinutes(-1);
        var fin = fermeeLe.AddMinutes(1);
        var securite = new List<EvenementWindows>();
        var services = new List<EvenementWindows>();
        var effacement = false;
        var illisible = false;
        async Task<IReadOnlyList<EvenementWindows>> LireAsync(string journal, string requete)
        {
            var r = await c.Lanceur.LancerAsync(new DemandeProcessus("wevtutil.exe", JournauxIntervention.ArgumentsRequete(journal, requete)), ct);
            if (r.Code != 0) throw new ExceptionOutil($"wevtutil, code {r.Code} : {string.Join(' ', r.Lignes)}");
            return JournauxIntervention.Analyser(string.Join("\n", r.Sortie));
        }
        try
        {
            securite.AddRange(await LireAsync("Security", JournauxIntervention.RequeteSecurite(courant.Compte, debut, fin)));
            effacement = (await LireAsync("Security", JournauxIntervention.RequeteEffacement(debut, fin))).Count > 0;
        }
        catch (ExceptionOutil e) { illisible = true; c.Attention($"Journal Sécurité illisible : {e.Message}"); etapes.Add("Journal Sécurité illisible : relevés de sessions et d'accès absents du rapport."); }
        try { services.AddRange(await LireAsync("System", JournauxIntervention.RequeteServices(debut, fin))); }
        catch (ExceptionOutil e) { c.Attention($"Journal Système illisible : {e.Message}"); etapes.Add("Journal Système illisible : arrêts et démarrages de PostgreSQL absents du rapport."); }
        c.Ok($"{securite.Count} événement(s) de sécurité, {services.Count} événement(s) de service");

        // ---- Base : connexions hors API, rapport, file des notifications ----
        try
        {
            var db = await BaseAsync();
            if (courant.Id == 0)
            {
                var id = await db.ScalaireAsync("SELECT id FROM intervention_technique WHERE fermee_le IS NULL ORDER BY id DESC LIMIT 1;", new Dictionary<string, string>(), ct);
                if (!long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var numero)) { c.Sortie.EcrireLigne("Aucune intervention ouverte dans la base : rapport non écrit."); await Terminer(); return 0; }
                courant = courant with { Id = numero };
            }
            var variables = new Dictionary<string, string> { ["id"] = courant.Id.ToString(CultureInfo.InvariantCulture), ["debut"] = Intervention.Date(courant.Ouverte), ["fin"] = Intervention.Date(fermeeLe.AddSeconds(5)) };
            var jsonConnexions = await db.ScalaireAsync(
                "SELECT COALESCE(json_agg(json_build_object('detectee_le', detectee_le, 'compte', compte, 'application', application, 'adresse', host(adresse), 'outil', outil_tracodex) ORDER BY detectee_le), '[]'::json) "
                + "FROM connexion_base_externe WHERE (detectee_le >= :'debut'::timestamptz AND detectee_le <= :'fin'::timestamptz) OR intervention_id = :'id'::bigint;", variables, ct);
            var connexions = new List<ConnexionExterneRapport>();
            using (var doc = JsonDocument.Parse(jsonConnexions.Length == 0 ? "[]" : jsonConnexions))
                foreach (var x in doc.RootElement.EnumerateArray())
                    connexions.Add(new ConnexionExterneRapport(x.GetProperty("detectee_le").GetDateTimeOffset(), Texte(x, "compte"), Texte(x, "application"), Texte(x, "adresse"),
                        x.GetProperty("outil").ValueKind == JsonValueKind.True));
            c.Ok($"{connexions.Count} connexion(s) à la base hors API relevée(s) pendant la période");

            var rapport = RapportIntervention.Construire(courant, fermeeLe, automatique, etapes, securite, effacement, services, connexions, illisible);
            var ecrit = await db.ScalaireAsync(
                "UPDATE intervention_technique SET fermee_le = :'fermee'::timestamptz, rapport = convert_from(decode(:'rapport', 'base64'), 'UTF8') "
                + "WHERE id = :'id'::bigint AND fermee_le IS NULL RETURNING id;",
                new Dictionary<string, string> { ["id"] = variables["id"], ["fermee"] = Intervention.Date(fermeeLe), ["rapport"] = Intervention.Base64(rapport) }, ct);
            c.Ok(ecrit.Length > 0 ? "rapport écrit dans intervention_technique" : "rapport déjà écrit lors d'un passage précédent");

            // File des notifications : message_sortant, type « surveillance » (destinataires actifs, vérifiés, canal e-mail) ; le rapport est relu dans la base
            const string sqlFile = """
                WITH ins AS (
                    INSERT INTO message_sortant (canal, destinataire_id, adresse, type, objet, corps, prochaine_tentative)
                    SELECT 'email', d.id, d.email, 'surveillance', :'objet', i.rapport, now()
                    FROM destinataire_notification d CROSS JOIN intervention_technique i
                    WHERE i.id = :'id'::bigint AND i.rapport IS NOT NULL AND i.rapport_envoye_le IS NULL
                      AND d.actif AND d.valide AND d.canal_email AND d.email IS NOT NULL AND 'surveillance' = ANY (d.types)
                    RETURNING 1)
                SELECT count(*) FROM ins;
                """;
            var mis = await db.ScalaireAsync(sqlFile, new Dictionary<string, string>
            { ["id"] = variables["id"], ["objet"] = $"Rapport d'intervention n° {courant.Id} sur le PC serveur" }, ct);
            if (int.TryParse(mis, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0)
            {
                await db.ScalaireAsync("UPDATE intervention_technique SET rapport_envoye_le = now() WHERE id = :'id'::bigint AND rapport_envoye_le IS NULL AND rapport IS NOT NULL RETURNING id;",
                    new Dictionary<string, string> { ["id"] = variables["id"] }, ct);
                c.Ok($"rapport mis en file pour le titulaire ({n} message(s) e-mail)");
            }
            else c.Attention("Aucun destinataire e-mail actif et vérifié pour les messages de contrôle interne : rapport non envoyé (lisible dans la base, table intervention_technique). Transmettre le rapport au titulaire.");

            c.Sortie.EcrireLigne();
            foreach (var l in rapport.Split('\n')) c.Sortie.EcrireLigne(l);
            await Terminer();
            return 0;
        }
        catch (ExceptionOutil e)
        {
            c.Sortie.EcrireLigne();
            c.Sortie.EcrireLigne($"Compte d'intervention fermé, mais le rapport n'a pas pu être écrit dans la base : {e.Message}", CouleurSortie.Rouge);
            c.Sortie.EcrireLigne("Relancer « fermer-intervention.ps1 » dans une invite ouverte en administrateur pour terminer (l'état est gardé).", CouleurSortie.Rouge);
            return 2;
        }

        async Task Terminer()
        {
            if (File.Exists(fichierEtat)) File.Delete(fichierEtat);
            await Task.CompletedTask;
        }
    }

    private static string? Texte(JsonElement x, string nom) => x.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>
/// Liste les membres du groupe Administrateurs local du PC serveur et avertit si le compte Windows du titulaire en fait partie (jamais administrateur du PC
/// serveur : procédure docs/mise-en-production.md, lot « export », 2026-12-13). Code de retour : 0 conforme, 2 le titulaire est administrateur.
/// </summary>
public sealed class VerifierAdministrateurs : CommandeOutil
{
    public override string Nom => "verifier-administrateurs";
    public override IReadOnlyList<string> Parametres => ["CompteTitulaire"];

    public override Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var titulaire = a.Obligatoire("CompteTitulaire").Trim();
        c.Etape("Membres du groupe Administrateurs de ce PC");
        var membres = c.ComptesTemporaires.MembresAdministrateurs();
        foreach (var m in membres) c.Info(m);
        var trouves = membres.Where(m => RegleIntervention.MembreCorrespond(m, titulaire)).ToList();
        if (membres.Any(m => RegleIntervention.MembreCorrespond(m, RegleIntervention.CompteWindows)))
            c.Attention($"Le compte {RegleIntervention.CompteWindows} est administrateur : une intervention est ouverte (fermer-intervention) ou n'a pas été fermée.");
        if (trouves.Count > 0)
        {
            c.Sortie.EcrireLigne();
            c.Sortie.EcrireLigne($"NON CONFORME : le compte du titulaire ({string.Join(", ", trouves)}) est administrateur de ce PC. Le retirer du groupe Administrateurs : le titulaire ne doit pas pouvoir lire la base ni les journaux avec ce compte (docs\\mise-en-production.md).", CouleurSortie.Rouge);
            return Task.FromResult(2);
        }
        c.Sortie.EcrireLigne();
        c.Sortie.EcrireLigne($"Conforme : le compte « {titulaire} » n'est pas administrateur de ce PC. Vérifier aussi que les membres ci-dessus sont tous connus de l'éditeur.", CouleurSortie.Vert);
        return Task.FromResult(0);
    }
}
