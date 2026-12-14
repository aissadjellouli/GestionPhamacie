using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>
/// 2e serveur : recopie la GED (documents) du serveur principal vers ce serveur, SANS JAMAIS RIEN SUPPRIMER, à la fréquence réglée dans l'application
/// (script livré copier-ged.ps1). Robocopy /E /XO (nouveaux et modifiés seulement, jamais /MIR ni /PURGE, jamais un fichier plus ancien par-dessus un plus
/// récent). Codes de retour : 0 = terminé (copie faite, rien à copier, ou pas encore l'heure) ; 1 = refus avant toute copie ; 2 = copie faite mais des
/// fichiers n'ont pas pu être copiés. -Installer crée la tâche planifiée (chaque minute, compte local dédié sans droit d'administrateur, qui relance
/// Tracodex.Api.exe outil copier-ged : le dossier scripts n'est lisible que par les administrateurs et le service) ; -Desinstaller la supprime.
/// -Essai : simulation (robocopy /L), n'écrit ni fichier, ni journal, ni repère, ni tâche.
/// </summary>
public sealed class CopierGed : CommandeOutil
{
    public override string Nom => "copier-ged";
    public override IReadOnlyList<string> Parametres =>
    [
        "Source", "Destination", "SourceOrdonnances", "DestinationOrdonnances", "DossierJournaux", "Tentatives", "AttenteSecondes", "Compte", "NomTache",
        "ToutesLesMinutes", "HoteBase", "PortBase", "Base", "CompteLecture", "PgBin", "Maintenant", "Installer", "Desinstaller", "Essai",
    ];

    private const int MinutesParDefaut = 5;
    private const int ToleranceSecondes = 20;

    /// <summary>Sortie anticipée après un refus déjà affiché (code de retour).</summary>
    private sealed class SortieDemandee(int code) : Exception { public int Code { get; } = code; }

    private sealed record Paire(string Nom, string Source, string Destination);
    private sealed record Reglage(int Minutes, string? Erreur);
    private sealed record EtatCopie(DateTime? Copie, DateTime? Echec, string Lecture);

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        try { return await CopierAsync(a, c, ct); }
        catch (SortieDemandee s) { return s.Code; }
    }

    private static async Task<int> CopierAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var source = a.Obligatoire("Source");
        var destination = a.Texte("Destination");
        var sourceOrdonnances = a.Texte("SourceOrdonnances");
        var destinationOrdonnances = a.Texte("DestinationOrdonnances");
        var dossierJournaux = a.Texte("DossierJournaux");
        var tentatives = a.Entier("Tentatives", 3);
        var attente = a.Entier("AttenteSecondes", 10);
        var compte = a.Texte("Compte", "PharmaGedCopie");
        var nomTache = a.Texte("NomTache", "Tracodex copie de la GED (2e serveur)");
        var toutesLesMinutes = a.Entier("ToutesLesMinutes", 0);
        var hoteBase = a.Texte("HoteBase", "localhost");
        var portBase = a.Entier("PortBase", 5432);
        var baseNom = a.Texte("Base", "tracodex");
        var compteLecture = a.Texte("CompteLecture", "pharma_ged_lecture");
        var pgBin = a.Texte("PgBin");
        var maintenant = a.Drapeau("Maintenant");
        var installer = a.Drapeau("Installer");
        var desinstaller = a.Drapeau("Desinstaller");
        var essai = a.Drapeau("Essai");

        var mode = OutilsSecondServeur.Mode(essai);
        if (dossierJournaux.Length == 0) dossierJournaux = OutilsSecondServeur.DossierProduit(c.Systeme.DossierProgramData, "Journaux\\Copie-GED");
        var fichierEtat = Path.Combine(dossierJournaux, "derniere-copie-ged.txt");

        void Journal(string ligne, IEnumerable<string>? details = null)
        {
            if (essai) return;
            try
            {
                Directory.CreateDirectory(dossierJournaux);
                var fichier = Path.Combine(dossierJournaux, $"copie-ged-{c.Systeme.Maintenant().ToString("yyyyMM", CultureInfo.InvariantCulture)}.log");
                File.AppendAllLines(fichier, [$"{c.Systeme.Maintenant().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} | {ligne}", .. details ?? []], OutilsSecondServeur.Utf8SansSignature);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { c.Avertissement($"Journal non écrit : {e.Message}"); }
        }

        // Refus : message clair, journal, code 1, rien n'a été copié
        Exception Refuser(string message)
        {
            c.Sortie.EcrireLigne($"REFUS : {message}", CouleurSortie.Rouge);
            Journal($"REFUS : {message}");
            return new SortieDemandee(1);
        }

        // Chemin complet, sans « \ » final (qui casserait la ligne de commande de robocopy) ; jamais une racine de disque
        string Normaliser(string chemin, string nom)
        {
            if (chemin.Length == 0) throw Refuser($"{nom} : chemin vide.");
            string complet;
            try { complet = Path.GetFullPath(chemin); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            { throw Refuser($"{nom} : chemin invalide « {chemin} » (attendu : \\\\serveur\\partage ou C:\\dossier)."); }
            if (Regex.IsMatch(complet.TrimEnd('\\'), "^[A-Za-z]:?$") || Regex.IsMatch(complet, @"^\\\\[^\\]+\\?$"))
                throw Refuser($"{nom} : « {chemin} » est une racine (disque ou serveur) : indiquer le dossier de la GED.");
            return complet.TrimEnd('\\');
        }

        // Fréquence réglée dans l'application, lue dans la base LOCALE (copie répliquée : lecture seule par nature, et session en lecture seule par
        // précaution). Rôle sans mot de passe, limité à la lecture de cette colonne.
        async Task<Reglage> LireReglageAsync()
        {
            try
            {
                var psql = Path.Combine(OutilsSecondServeur.PgBin(c, pgBin), "psql.exe");
                var r = await c.Lanceur.LancerAsync(new DemandeProcessus(psql,
                    ["-h", hoteBase, "-p", portBase.ToString(CultureInfo.InvariantCulture), "-U", compteLecture, "-d", baseNom, "-w", "-X", "-qtA", "-v", "ON_ERROR_STOP=1",
                     "-c", "SELECT ged_copie_minutes FROM surveillance_replication WHERE id = 1"])
                {
                    Environnement = new Dictionary<string, string?>
                    {
                        ["PGCONNECT_TIMEOUT"] = "5",
                        ["PGCLIENTENCODING"] = "UTF8",
                        ["PGOPTIONS"] = "-c default_transaction_read_only=on -c statement_timeout=5000",
                    },
                }, ct);
                var texte = string.Join(" ", r.Lignes.Select(l => l.Trim()).Where(l => l.Length > 0));
                if (r.Code != 0) throw new ExceptionOutil($"psql code {r.Code} : {texte}");
                if (!int.TryParse(texte, NumberStyles.Integer, CultureInfo.InvariantCulture, out var valeur) || valeur < 1 || valeur > 60)
                    throw new ExceptionOutil($"valeur illisible ou hors de 1 à 60 : « {texte} »");
                return new Reglage(valeur, null);
            }
            catch (ExceptionOutil e)
            {
                var erreur = Regex.Replace(e.Message, @"\s+", " ");
                return new Reglage(MinutesParDefaut, erreur.Length > 300 ? erreur[..300] : erreur);
            }
        }

        // Repère : début de la dernière copie RÉUSSIE (UTC), dernière tentative en échec ou refusée (UTC : elle n'est retentée qu'après N minutes, pour
        // ne pas remplir le journal toutes les minutes quand le principal est éteint) et état de la lecture du réglage ; absent ou illisible : copie due
        EtatCopie LireEtat()
        {
            DateTime? copie = null, echec = null;
            var lecture = "ok";
            try
            {
                foreach (var l in File.ReadAllLines(fichierEtat))
                {
                    var morceaux = l.Split('=', 2);
                    if (morceaux.Length < 2) continue;
                    if ((morceaux[0] is "copie" or "echec") && DateTime.TryParse(morceaux[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d))
                    {
                        if (morceaux[0] == "copie") copie = d.ToUniversalTime(); else echec = d.ToUniversalTime();
                    }
                    if (morceaux[0] == "lecture" && morceaux[1].Trim().Length > 0) lecture = morceaux[1].Trim();
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* repère absent ou illisible : copie due */ }
            return new EtatCopie(copie, echec, lecture);
        }

        void EcrireEtat(DateTime? copieUtc, DateTime? echecUtc, string lecture)
        {
            if (essai) return;
            var lignes = new List<string> { $"lecture={lecture}" };
            if (copieUtc is { } cu) lignes.Add("copie=" + cu.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
            if (echecUtc is { } eu) lignes.Add("echec=" + eu.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
            try
            {
                Directory.CreateDirectory(dossierJournaux);
                File.WriteAllLines(fichierEtat, lignes, OutilsSecondServeur.Utf8SansSignature);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { c.Avertissement($"Repère de dernière copie non écrit : {e.Message}"); }
        }

        // --- Réglages locaux ---
        if (installer && desinstaller) throw Refuser("-Installer et -Desinstaller ne se combinent pas.");
        if (tentatives < 0 || tentatives > 10) throw Refuser("-Tentatives doit être compris entre 0 et 10.");
        if (attente < 1 || attente > 120) throw Refuser("-AttenteSecondes doit être compris entre 1 et 120.");
        if (toutesLesMinutes != 0 && (toutesLesMinutes < 1 || toutesLesMinutes > 60)) throw Refuser("-ToutesLesMinutes doit être compris entre 1 et 60 (ou absent : réglage de l'application).");
        if ((installer || desinstaller) && (toutesLesMinutes != 0 || maintenant)) throw Refuser("-ToutesLesMinutes et -Maintenant ne servent qu'à copier en ligne de commande : la fréquence de la tâche est le réglage de l'application.");
        foreach (var nom in new[] { baseNom, compteLecture })
            if (!Regex.IsMatch(nom, "^[A-Za-z_][A-Za-z0-9_]{0,62}$")) throw Refuser($"Nom invalide : « {nom} ».");
        if (portBase < 1 || portBase > 65535) throw Refuser("-PortBase invalide.");
        if (!Regex.IsMatch(compte, @"^[A-Za-z][A-Za-z0-9_.-]{0,19}$")) throw Refuser($"Nom de compte invalide : « {compte} ».");
        if ((sourceOrdonnances.Length > 0) != (destinationOrdonnances.Length > 0)) throw Refuser("-SourceOrdonnances et -DestinationOrdonnances vont ensemble.");

        if (destination.Length == 0)
            destination = c.Systeme.VariableMachine("Ged__Dossier") is { Length: > 0 } m ? m
                : c.Systeme.Variable("Ged__Dossier") is { Length: > 0 } e ? e
                : OutilsSecondServeur.DossierProduit(c.Systeme.DossierProgramData, "GED");
        source = Normaliser(source, "Source");
        destination = Normaliser(destination, "Destination");
        var paires = new List<Paire> { new("GED", source, destination) };
        if (sourceOrdonnances.Length > 0) paires.Add(new("Ordonnances", Normaliser(sourceOrdonnances, "SourceOrdonnances"), Normaliser(destinationOrdonnances, "DestinationOrdonnances")));
        foreach (var p in paires)
        {
            var x = p.Source + '\\';
            var y = p.Destination + '\\';
            if (x.StartsWith(y, StringComparison.OrdinalIgnoreCase) || y.StartsWith(x, StringComparison.OrdinalIgnoreCase))
                throw Refuser($"{p.Nom} : la source et la destination sont le même dossier (ou l'une est dans l'autre) : {p.Source} / {p.Destination}.");
        }

        // --- Tâche planifiée (-Installer / -Desinstaller) ---
        if (installer || desinstaller)
        {
            c.ExigerAdministrateur(essai, "À lancer dans PowerShell en administrateur.");
            var existante = c.Planificateur.Existe(nomTache);

            if (desinstaller)
            {
                if (!existante) c.Sortie.EcrireLigne($"Aucune tâche « {nomTache} » : rien à supprimer.");
                else if (essai) OutilsSecondServeur.Etape(c, mode, $"La tâche « {nomTache} » serait supprimée (le compte {compte} et les fichiers copiés sont gardés).");
                else
                {
                    c.Planificateur.Supprimer(nomTache);
                    c.Sortie.EcrireLigne($"Tâche « {nomTache} » supprimée. Le compte {compte} et les fichiers copiés sont gardés.");
                }
                return 0;
            }

            c.Sortie.EcrireLigne($"Tâche actuelle : {(existante ? $"« {nomTache} » existe (elle sera remplacée, pas de doublon)" : "aucune")}");
            if (!Directory.Exists(source))
                c.Avertissement($"La source {source} n'est pas joignable depuis cette session (vérifier : partager-ged.ps1 lancé sur le principal, pare-feu 445, compte {compte}).");
            var compteExiste = c.Comptes.Existe(compte);
            // La tâche relance l'outil lui-même (Tracodex.Api.exe outil copier-ged) ; elle ne porte ni -Maintenant ni -ToutesLesMinutes : la fréquence est celle de l'application.
            // Les valeurs sont entre guillemets : un guillemet dans une valeur est refusé (la ligne de la tâche est une chaîne, imposée par le Planificateur)
            var valeurs = new List<string> { source, destination, dossierJournaux, hoteBase, baseNom, compteLecture };
            if (pgBin.Length > 0) valeurs.Add(pgBin);
            if (paires.Count > 1) valeurs.AddRange([paires[1].Source, paires[1].Destination]);
            if (valeurs.Any(v => v.Contains('"'))) throw Refuser("Un guillemet n'est pas admis dans les chemins et noms de la tâche.");
            var arguments = $"outil copier-ged --Source \"{source}\" --Destination \"{destination}\" --DossierJournaux \"{dossierJournaux}\" --Tentatives {tentatives.ToString(CultureInfo.InvariantCulture)} --AttenteSecondes {attente.ToString(CultureInfo.InvariantCulture)}" +
                $" --HoteBase \"{hoteBase}\" --PortBase {portBase.ToString(CultureInfo.InvariantCulture)} --Base \"{baseNom}\" --CompteLecture \"{compteLecture}\"";
            if (pgBin.Length > 0) arguments += $" --PgBin \"{pgBin}\"";
            if (paires.Count > 1) arguments += $" --SourceOrdonnances \"{paires[1].Source}\" --DestinationOrdonnances \"{paires[1].Destination}\"";
            var lu = await LireReglageAsync();

            if (essai)
            {
                OutilsSecondServeur.Etape(c, mode, $"Compte local « {compte} » : {(compteExiste ? "existe déjà" : "serait créé (aucun groupe, mot de passe demandé, sans expiration)")}.");
                OutilsSecondServeur.Etape(c, mode, $"Droit « modification » donné à {compte} sur {destination} et sur {dossierJournaux} (et sur {paires[^1].Destination} si les ordonnances sont à part).");
                OutilsSecondServeur.Etape(c, mode, $"Réglage de l'application : {(lu.Erreur is not null ? $"illisible ({lu.Erreur}) : 5 minutes par défaut ; voir autoriser-lecture-copie-ged.ps1" : $"toutes les {lu.Minutes} minute(s)")}.");
                OutilsSecondServeur.Etape(c, mode, $"Tâche « {nomTache} » : déclenchée chaque minute (copie seulement si la fréquence de l'application, 5 minutes par défaut, est écoulée), compte {OutilsSecondServeur.NomOrdinateur(c)}\\{compte} (mot de passe demandé, gardé par Windows), sans droit d'administrateur, une seule copie à la fois.");
                OutilsSecondServeur.Etape(c, mode, $"Commande : \"{c.ExecutableOutil}\" {arguments}");
                c.Sortie.EcrireLigne($"{mode} Simulation terminée : aucune tâche, aucun compte, aucun droit n'a été créé.");
                return 0;
            }

            if (!Path.GetFileName(c.ExecutableOutil).Equals("Tracodex.Api.exe", StringComparison.OrdinalIgnoreCase))
                throw new ExceptionOutil($"La tâche doit relancer Tracodex.Api.exe : lancer le script livré (exécutable en cours : « {Path.GetFileName(c.ExecutableOutil)} »).");
            c.Sortie.EcrireLigne($"Mot de passe du compte local {compte} : le MÊME que sur le serveur principal (partager-ged.ps1). Il n'est écrit nulle part.");
            var mdp = c.Saisie.DemanderSecret($"Mot de passe du compte {compte}");
            if (!compteExiste)
            {
                if (mdp.Length < 14) throw new ExceptionOutil("Mot de passe trop court (14 caractères au moins).");
                if (!string.Equals(mdp, c.Saisie.DemanderSecret("Confirmer le mot de passe"), StringComparison.Ordinal)) throw new ExceptionOutil("Les deux saisies sont différentes.");
                c.Comptes.Creer(compte, mdp, "Copie de la GED vers le 2e serveur (copier-ged.ps1)");
                c.Sortie.EcrireLigne($"Compte local {compte} créé (aucun groupe, pas d'administrateur).");
            }
            // Droits NTFS : modification de la GED locale et des journaux de la copie seulement (ajout, rien n'est retiré)
            foreach (var d in paires.Select(p => p.Destination).Append(dossierJournaux))
            {
                Directory.CreateDirectory(d);
                var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [d, "/grant", $"{compte}:(OI)(CI)M"]), ct);
                if (r.Code != 0) throw new ExceptionOutil($"Droit de modification non accordé à {compte} sur {d}.");
            }
            // Le dossier de l'API est fermé aux utilisateurs (DroitsLivraison.Api, 2026-12-13) : la tâche lance Tracodex.Api.exe, le compte doit le lire et l'exécuter
            var dossierApi = Path.GetDirectoryName(c.ExecutableOutil);
            if (!string.IsNullOrEmpty(dossierApi) && Directory.Exists(dossierApi))
            {
                var lecture = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [dossierApi, "/grant", $"{compte}:(OI)(CI)RX"]), ct);
                if (lecture.Code != 0) throw new ExceptionOutil($"Droit de lecture et d'exécution non accordé à {compte} sur {dossierApi} : la tâche ne pourrait pas lancer l'outil.");
                if (!compte.Equals(DroitsLivraison.CompteCopieGed, StringComparison.OrdinalIgnoreCase))
                    c.Avertissement($"Le compte {compte} n'est pas « {DroitsLivraison.CompteCopieGed} » : le droit donné sur {dossierApi} sera retiré au prochain contrôle des droits de la livraison. Garder le nom {DroitsLivraison.CompteCopieGed}.");
            }
            c.Planificateur.Creer(new TachePlanifiee(nomTache, c.ExecutableOutil, arguments, Path.GetDirectoryName(c.ExecutableOutil) ?? "",
                $"{OutilsSecondServeur.NomOrdinateur(c)}\\{compte}", "Copie de la GED du principal vers ce serveur, sans suppression, à la fréquence réglée dans l'application (scripts/second-serveur/copier-ged.ps1)"), mdp);
            c.Sortie.EcrireLigne($"Tâche « {nomTache} » créée : déclenchée chaque minute, sous le compte {compte} ; la copie suit le réglage de l'application (5 minutes par défaut), première copie dans 1 minute.");
            if (lu.Erreur is not null) c.Avertissement($"Réglage de l'application illisible depuis ce serveur ({lu.Erreur}) : la copie se fera toutes les 5 minutes tant que la lecture échoue. Voir autoriser-lecture-copie-ged.ps1.");
            else c.Sortie.EcrireLigne($"Réglage actuel de l'application : toutes les {lu.Minutes} minute(s).");
            c.Sortie.EcrireLigne($"Contrôle : Get-ScheduledTaskInfo -TaskName '{nomTache}' (LastTaskResult 0 = bon) et le journal {dossierJournaux}.");
            return 0;
        }

        // --- Copie ---
        // Fréquence : copie seulement si N minutes se sont écoulées depuis le début de la dernière copie réussie
        // (priorité : -Maintenant, puis -ToutesLesMinutes, puis le réglage de l'application, puis 5 minutes)
        var etat = LireEtat();
        var lectureEtat = "ok";
        string reglage;
        if (maintenant) reglage = "copie immédiate (-Maintenant)";
        else
        {
            int minutes;
            if (toutesLesMinutes > 0) { minutes = toutesLesMinutes; reglage = $"{minutes} min (ligne de commande)"; }
            else
            {
                var lu = await LireReglageAsync();
                minutes = lu.Minutes;
                if (lu.Erreur is not null)
                {
                    lectureEtat = "echec";
                    reglage = $"{minutes} min (défaut : réglage illisible)";
                    c.Avertissement($"Réglage de l'application illisible ({lu.Erreur}) : {minutes} minutes par défaut.");
                    if (etat.Lecture != "echec") Journal($"Réglage de la fréquence illisible : {lu.Erreur} ; 5 minutes par défaut jusqu'au retour de la lecture.");
                }
                else
                {
                    reglage = $"{minutes} min (application)";
                    if (etat.Lecture == "echec") Journal($"Réglage de la fréquence de nouveau lisible : {minutes} minute(s).");
                }
            }
            var maintenantUtc = c.Systeme.Maintenant().ToUniversalTime();
            var ecoule = etat.Copie is { } k ? (maintenantUtc - k).TotalSeconds : double.PositiveInfinity;
            var ecouleEchec = etat.Echec is { } f ? (maintenantUtc - f).TotalSeconds : double.PositiveInfinity;
            var limite = minutes * 60 - ToleranceSecondes;
            // Une date dans le futur (horloge changée) n'empêche jamais la copie
            if (!essai && ((ecoule >= 0 && ecoule < limite) || (ecouleEchec >= 0 && ecouleEchec < limite)))
            {
                c.Sortie.EcrireLigne(string.Format(CultureInfo.CurrentCulture, "Pas encore l'heure : dernière copie réussie il y a {0:N0} s, fréquence {1}.", ecoule, reglage));
                if (lectureEtat != etat.Lecture) EcrireEtat(etat.Copie, etat.Echec, lectureEtat);
                return 0;
            }
        }

        // Contrôles AVANT toute copie : source joignable (sinon refus, rien n'est touché ; retenté après N minutes seulement)
        var debutPassage = c.Systeme.Maintenant().ToUniversalTime();
        foreach (var p in paires)
        {
            if (!Directory.Exists(p.Source))
            {
                EcrireEtat(etat.Copie, debutPassage, lectureEtat);
                throw Refuser($"{p.Nom} : source injoignable ({p.Source}). Rien n'a été copié ni modifié. Vérifier le serveur principal, le partage (partager-ged.ps1), le pare-feu (445) et le compte.");
            }
        }
        if (await ServicesWindows.EtatAsync(c, "Tracodex API", ct) == "Running")
            c.Avertissement("Le service de l'API tourne sur ce serveur : ce serveur est-il bien celui qui doit RECEVOIR la GED ? (sans suppression : rien n'est perdu).");

        var pire = 0;
        foreach (var p in paires)
        {
            var journalRobocopie = Path.Combine(Path.GetTempPath(), $"copier-ged-{Guid.NewGuid():N}.log");
            // Jamais /MIR ni /PURGE : seulement ajout et mise à jour. /XO : jamais un fichier plus ancien par-dessus un plus récent.
            var robocopie = new List<string>
            {
                p.Source, p.Destination, "/E", "/XO", "/COPY:DAT", "/DCOPY:DAT", "/XJ", $"/R:{tentatives.ToString(CultureInfo.InvariantCulture)}", $"/W:{attente.ToString(CultureInfo.InvariantCulture)}",
                "/XD", "$RECYCLE.BIN", "System Volume Information", "/NP", "/NDL", "/NJH", $"/UNILOG:{journalRobocopie}",
            };
            if (essai) robocopie.Add("/L");
            var debut = c.Systeme.Maintenant();
            var resultat = await c.Lanceur.LancerAsync(new DemandeProcessus("robocopy.exe", robocopie), ct);
            var code = resultat.Code;
            List<string> detail = [];
            try
            {
                if (File.Exists(journalRobocopie)) detail = File.ReadAllLines(journalRobocopie).Where(l => l.Trim().Length > 0).ToList();
            }
            finally
            {
                try { File.Delete(journalRobocopie); } catch (IOException) { /* fichier temporaire : sans importance */ }
            }

            var copie = (code & 1) != 0;
            var echec = code >= 8;
            var resume = echec ? $"ECHEC (code robocopy {code})" : copie ? (essai ? "fichiers à copier (simulation)" : "fichiers copiés") : "rien à copier";
            OutilsSecondServeur.Etape(c, mode, string.Format(CultureInfo.CurrentCulture, "{0} : {1} ({2:N0} s).", p.Nom, resume, (c.Systeme.Maintenant() - debut).TotalSeconds));
            if (copie || echec) foreach (var l in detail.Take(40)) c.Sortie.EcrireLigne($"    {l}");
            if (echec) c.Sortie.EcrireLigne($"ERREUR : des fichiers n'ont pas été copiés ; relancer, ou lire le journal {dossierJournaux}.", CouleurSortie.Rouge);
            // Journal : une ligne par copie ; le détail (200 lignes au plus) seulement si copie ou échec
            Journal($"{p.Nom} | {p.Source} -> {p.Destination} | {resume} (code robocopy {code}) | fréquence : {reglage}", copie || echec ? detail.Take(200).Select(l => "    " + l) : []);
            if (echec) pire = 2;
        }
        // Repère : seulement si TOUT a été copié (une copie en échec est retentée au passage suivant)
        if (pire == 0) EcrireEtat(debutPassage, null, lectureEtat);
        else EcrireEtat(etat.Copie, debutPassage, lectureEtat);
        if (essai) c.Sortie.EcrireLigne($"{mode} Simulation terminée : rien n'a été écrit.");
        return pire;
    }
}
