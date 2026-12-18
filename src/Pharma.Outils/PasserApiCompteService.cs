using System.Text;

namespace Pharma.Outils;

/// <summary>
/// Fait tourner le service de l'API sous son compte virtuel « NT SERVICE\&lt;service&gt; » au lieu de LocalSystem, avec les droits strictement utiles
/// (script livré passer-api-compte-service.ps1) : modification de la racine des données, droit explicite sur ses fichiers protégés (secrets,
/// clé de scellement, date plancher de l'offre), lecture de la clé privée du certificat HTTPS, lecture seule du fichier de la clé de l'offre, droit propre
/// de la clé (commandes de l'API), droits des journaux. -Annuler remet LocalSystem. Les droits sont posés avant le changement de compte (aucune coupure).
/// </summary>
public sealed class PasserApiCompteService : CommandeOutil
{
    public override string Nom => "passer-api-compte-service";

    /// <summary>
    /// Fichiers de la racine des données créés avec des droits restreints (héritage coupé) que l'API lit ou écrit sous son compte :
    /// secrets du serveur et clé de scellement en lecture seule, date plancher de l'offre en modification (l'API la réécrit).
    /// </summary>
    public static readonly IReadOnlyList<(string Nom, string Droit)> FichiersProtegesDonnees =
        [("secrets-serveur.dat", "R"), ("cle-integrite.dat", "R"), (Path.Combine("Offre", "date-plancher.json"), "M")];
    public override IReadOnlyList<string> Parametres =>
        ["ServiceApi", "DossierDonnees", "DossiersEnPlus", "Redemarrer", "Annuler", "NomCleOffre", "DossierApi", "DossiersCles", "WhatIf"];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var service = a.Texte("ServiceApi", "Tracodex API");
        var donnees = a.Texte("DossierDonnees");
        var enPlus = a.Liste("DossiersEnPlus");
        var redemarrer = a.Drapeau("Redemarrer");
        var annuler = a.Drapeau("Annuler");
        var nomCle = a.Texte("NomCleOffre", "PharmaOfficine-Serveur");
        var dossierApi = a.Texte("DossierApi", "C:\\Program Files\\Tracodex\\Api");
        var simulation = a.Drapeau("WhatIf");
        var dossiersCles = a.Present("DossiersCles")
            ? a.Liste("DossiersCles")
            : [Path.Combine(c.Systeme.DossierProgramData, "Microsoft", "Crypto", "Keys"), Path.Combine(c.Systeme.DossierProgramData, "Microsoft", "Crypto", "PCPKSP")];

        if (donnees.Length == 0) donnees = DonneesProgramme.Racine(c.Systeme);
        c.ExigerAdministrateur(simulation, "À lancer dans une fenêtre PowerShell ouverte en administrateur.");
        if (await ServicesWindows.EtatAsync(c, service, ct) is null) throw new ExceptionOutil($"Service « {service} » introuvable : le créer d'abord (docs\\mise-en-production.md).");
        var compte = $"NT SERVICE\\{service}";
        var exeApi = Path.Combine(dossierApi, "Tracodex.Api.exe");

        void Simule(string action, string cible) =>
            c.Sortie.EcrireLigne($"Simulation (-WhatIf) : {action} sur {cible}", CouleurSortie.Jaune);

        async Task RedemarrerServiceAsync()
        {
            if (!redemarrer) { c.Sortie.EcrireLigne($"Redémarrer le service « {service} » (officine fermée) pour que le changement s'applique.", CouleurSortie.Jaune); return; }
            await ServicesWindows.RedemarrerAsync(c, service, ct);
            var reponse = await ServicesWindows.AttendreHealthcheckAsync(c, ct);
            if (ServicesWindows.AvertissementHttps(reponse) is { } https) c.Avertissement(https);
            else if (reponse is { } etat) c.Sortie.EcrireLigne($"API redémarrée : /api/healthcheck répond ({etat.Code}, {etat.Url}).", CouleurSortie.Vert);
            else c.Avertissement("L'API ne répond pas : voir son journal (C:\\Logs\\Tracodex\\Api), puis -Annuler si besoin.");
        }

        // Fichier(s) de la clé de CE serveur pour l'offre : ceux des dossiers de clés de machine qui contiennent le nom de la clé (ASCII ou UTF-16).
        // Lecture seule des fichiers, rien n'est affiché de leur contenu.
        IReadOnlyList<string> TrouverFichiersCle()
        {
            var motifs = new[] { Encoding.Latin1.GetString(Encoding.ASCII.GetBytes(nomCle)), Encoding.Latin1.GetString(Encoding.Unicode.GetBytes(nomCle)) };
            var trouves = new List<string>();
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
            foreach (var dossier in dossiersCles)
            {
                if (!Directory.Exists(dossier)) continue;
                foreach (var f in Directory.EnumerateFiles(dossier, "*", options))
                {
                    try
                    {
                        if (new FileInfo(f).Length > 1048576) continue;
                        var texte = Encoding.Latin1.GetString(File.ReadAllBytes(f));
                        if (motifs.Any(m => texte.Contains(m, StringComparison.Ordinal))) trouves.Add(f);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }
            return trouves;
        }

        async Task<ResultatProcessus> CommandeCleApiAsync(params string[] arguments)
        {
            if (!File.Exists(exeApi)) throw new ExceptionOutil($"API introuvable ({exeApi}) : indiquer -DossierApi.");
            return await c.Lanceur.LancerAsync(new DemandeProcessus(exeApi, arguments), ct);
        }

        async Task DonnerLectureCleOffreAsync()
        {
            var fichiers = TrouverFichiersCle();
            if (fichiers.Count == 0)
            {
                c.Avertissement($"Fichier de la clé de l'offre (« {nomCle} ») introuvable dans {string.Join(", ", dossiersCles)} : clé non créée sur ce PC (Tracodex.Api.exe --creer-cle-serveur) ou fichier non identifiable. Aucun droit posé ; contrôler Administration › Mon offre après le changement de compte, et régler le droit à la main si besoin (docs\\mise-en-production.md, « Compte du service »).");
                return;
            }
            foreach (var f in fichiers)
            {
                if (simulation) { Simule($"donner le droit de LECTURE seule à {compte}", f); continue; }
                var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [f, "/grant", $"{compte}:(R)", "/C", "/Q"]), ct);
                if (r.Code != 0) throw new ExceptionOutil($"Droit de lecture non posé sur la clé de l'offre (icacls, code {r.Code}) : {string.Join(' ', r.Lignes)}");
                c.Sortie.EcrireLigne($"   [OK] lecture seule de la clé de l'offre : {f}");
            }
        }

        async Task RetirerLectureCleOffreAsync()
        {
            var fichiers = TrouverFichiersCle();
            if (fichiers.Count == 0) { c.Avertissement("Fichier de la clé de l'offre introuvable : aucun droit à retirer (contrôler à la main si le droit avait été posé)."); return; }
            foreach (var f in fichiers)
            {
                if (simulation) { Simule($"retirer le droit de lecture de {compte}", f); continue; }
                var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [f, "/remove:g", compte, "/C", "/Q"]), ct);
                if (r.Code != 0) throw new ExceptionOutil($"Droit de lecture non retiré sur la clé de l'offre (icacls, code {r.Code}) : {string.Join(' ', r.Lignes)}");
                c.Sortie.EcrireLigne($"   [OK] droit de lecture de la clé de l'offre retiré : {f}");
            }
        }

        // Droits PROPRES de la clé (descripteur de sécurité CNG) : commandes de l'API, jamais sur un groupe : seulement le compte virtuel du service
        async Task DonnerDescripteurCleOffreAsync()
        {
            if (simulation) { Simule($"donner à {compte} le droit de lecture et d'usage dans le descripteur de la clé de l'offre", exeApi); return; }
            if ((await CommandeCleApiAsync("--empreinte-serveur")).Code != 0)
            {
                c.Avertissement($"Clé de l'offre absente de ce PC : droit propre non posé. La créer avec : & \"{exeApi}\" --creer-cle-serveur --autoriser-cle-serveur \"{compte}\"");
                return;
            }
            var r = await CommandeCleApiAsync("--autoriser-cle-serveur", compte);
            if (r.Code != 0) throw new ExceptionOutil($"Droit propre de la clé de l'offre non posé (code {r.Code}) : {string.Join(' ', r.Lignes)}. Le compte du service n'a pas été changé.");
            c.Sortie.EcrireLigne($"   [OK] lecture et usage de la clé de l'offre donnés à {compte} (descripteur de la clé)");
        }

        async Task RetirerDescripteurCleOffreAsync()
        {
            if (simulation) { Simule($"retirer à {compte} le droit dans le descripteur de la clé de l'offre", exeApi); return; }
            if (!File.Exists(exeApi)) { c.Avertissement($"API introuvable ({exeApi}) : droit du descripteur de la clé non retiré (retirer avec Tracodex.Api.exe --retirer-cle-serveur \"{compte}\")."); return; }
            if ((await CommandeCleApiAsync("--empreinte-serveur")).Code != 0) { c.Avertissement("Clé de l'offre absente de ce PC : aucun droit à retirer."); return; }
            var r = await CommandeCleApiAsync("--retirer-cle-serveur", compte);
            if (r.Code != 0) throw new ExceptionOutil($"Droit propre de la clé de l'offre non retiré (code {r.Code}) : {string.Join(' ', r.Lignes)}");
            c.Sortie.EcrireLigne($"   [OK] droit de la clé de l'offre retiré à {compte} (descripteur de la clé)");
        }

        if (annuler)
        {
            if (simulation) { Simule("remettre le compte LocalSystem", service); return 0; }
            await ServicesWindows.ConfigurerCompteAsync(c, service, "LocalSystem", ct);
            c.Sortie.EcrireLigne($"Service « {service} » : compte LocalSystem remis.", CouleurSortie.Vert);
            await RetirerLectureCleOffreAsync();
            await RetirerDescripteurCleOffreAsync();
            await RedemarrerServiceAsync();
            return 0;
        }

        c.Sortie.EcrireLigne();
        c.Sortie.EcrireLigne($"== Compte du service : {compte}", CouleurSortie.Cyan);

        async Task DonnerModificationAsync(string dossier)
        {
            if (simulation) { Simule($"donner le droit de modification à {compte}", dossier); return; }
            Directory.CreateDirectory(dossier);
            // /T : les fichiers déjà présents, dont ceux à droits protégés (secrets), reçoivent aussi le droit ; /C : continue si un fichier est verrouillé
            var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [dossier, "/grant", $"{compte}:(OI)(CI)M", "/T", "/C", "/Q"]), ct);
            if (r.Code != 0) throw new ExceptionOutil($"Droits non réglés sur {dossier} (icacls, code {r.Code}) : {string.Join(' ', r.Lignes)}");
            c.Sortie.EcrireLigne($"   [OK] {dossier}");
        }

        // Fichiers protégés de la racine des données (héritage coupé à la création : FichiersProteges.CreerProtege) : « /grant (OI)(CI) /T »
        // ne leur pose rien et répond pourtant « réussi » (constaté le 2026-12-18 dans l'essai en machines virtuelles : l'API s'arrêtait,
        // « Jwt:Cle absente »). Droit explicite, sans héritage, puis contrôle par la liste des droits du fichier.
        async Task DonnerDroitsFichiersProtegesAsync()
        {
            foreach (var (nom, droit) in FichiersProtegesDonnees)
            {
                var f = Path.Combine(donnees, nom);
                if (!File.Exists(f)) continue;
                if (simulation) { Simule($"donner le droit {(droit == "R" ? "de lecture seule" : "de modification")} à {compte}", f); continue; }
                var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [f, "/grant", $"{compte}:({droit})", "/C", "/Q"]), ct);
                if (r.Code != 0) throw new ExceptionOutil($"Droit non posé sur {f} (icacls, code {r.Code}) : {string.Join(' ', r.Lignes)}. Le compte du service n'a pas été changé.");
                var liste = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [f]), ct);
                if (!liste.Lignes.Any(l => l.Contains(compte, StringComparison.OrdinalIgnoreCase)))
                    throw new ExceptionOutil($"Droit absent de {f} après icacls : le service ne pourrait pas le lire. Le compte du service n'a pas été changé.");
                c.Sortie.EcrireLigne($"   [OK] {(droit == "R" ? "lecture seule" : "modification")} : {f}");
            }
        }

        // Clé privée du certificat HTTPS du serveur (magasin de l'ordinateur) : sans lecture, le port 5443 refuse toute connexion (poignée
        // de main TLS coupée), constaté dans l'essai en machines virtuelles du 2026-12-18. Lecture seule, puis contrôle.
        async Task DonnerLectureCleHttpsAsync()
        {
            var certificats = c.Certificats.Lister("My", "LocalMachine").Where(x => x.Subject == FabriqueCertificats.SujetServeur).ToList();
            if (certificats.Count == 0) { c.Avertissement($"Certificat HTTPS du serveur ({FabriqueCertificats.SujetServeur}) absent : aucun droit posé (scripts\\certificat_https.ps1, puis relancer ce script)."); return; }
            foreach (var cert in certificats)
            {
                var fichiers = c.Certificats.FichiersClePrivee(cert.Thumbprint, "LocalMachine");
                if (fichiers.Count == 0) { c.Avertissement($"Clé privée du certificat HTTPS {cert.Thumbprint} introuvable : droit non posé, le port HTTPS risque de refuser les connexions."); continue; }
                foreach (var f in fichiers)
                {
                    if (simulation) { Simule($"donner le droit de LECTURE seule à {compte} (clé du certificat HTTPS {cert.Thumbprint})", f); continue; }
                    var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [f, "/grant", $"{compte}:(R)", "/C", "/Q"]), ct);
                    if (r.Code != 0) throw new ExceptionOutil($"Droit de lecture non posé sur la clé du certificat HTTPS (icacls, code {r.Code}) : {string.Join(' ', r.Lignes)}. Le compte du service n'a pas été changé.");
                    var liste = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [f]), ct);
                    if (!liste.Lignes.Any(l => l.Contains(compte, StringComparison.OrdinalIgnoreCase)))
                        throw new ExceptionOutil($"Droit absent de la clé du certificat HTTPS après icacls ({f}). Le compte du service n'a pas été changé.");
                    c.Sortie.EcrireLigne($"   [OK] lecture seule de la clé du certificat HTTPS ({cert.Thumbprint})");
                }
            }
        }

        // Le compte virtuel est connu de Windows dès que le service existe ; les droits sont posés avant le changement de compte (aucune coupure)
        await DonnerModificationAsync(donnees);
        foreach (var d in enPlus) await DonnerModificationAsync(d);
        await DonnerDroitsFichiersProtegesAsync();
        await DonnerLectureCleHttpsAsync();

        if (simulation) Simule("droits des journaux pour " + compte, "C:\\Logs\\Tracodex\\Api");
        else await CreerDossierJournaux.AppliquerAsync(c, ["Api"], "", compte, simulation: false, ct);

        // Dossier des scripts livrés (à côté de l'API) : lecture et exécution pour le compte du service (droits restreints du 2026-11-29),
        // sinon le contrôle de livraison du démarrage ne peut plus le lire (revue)
        var scripts = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dossierApi)) ?? dossierApi, "scripts");
        if (Directory.Exists(scripts))
        {
            if (simulation) Simule($"donner le droit de lecture et d'exécution à {compte}", scripts);
            else
            {
                var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [scripts, "/grant", $"{compte}:(OI)(CI)RX", "/T", "/C", "/Q"]), ct);
                if (r.Code != 0) throw new ExceptionOutil($"Droit de lecture non posé sur {scripts} (icacls, code {r.Code}) : {string.Join(' ', r.Lignes)}");
                c.Sortie.EcrireLigne($"   [OK] lecture des scripts livrés : {scripts}");
            }
        }

        // Dossier de l'API : fermé aux utilisateurs depuis le 2026-12-13 (DroitsLivraison.Api) : le nouveau compte du service doit y lire et exécuter,
        // sinon le service ne redémarre plus (posé avant le changement de compte, aucune coupure)
        if (Directory.Exists(dossierApi))
        {
            if (simulation) Simule($"donner le droit de lecture et d'exécution à {compte}", dossierApi);
            else
            {
                var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [dossierApi, "/grant", $"{compte}:(OI)(CI)RX", "/T", "/C", "/Q"]), ct);
                if (r.Code != 0) throw new ExceptionOutil($"Droit de lecture non posé sur {dossierApi} (icacls, code {r.Code}) : {string.Join(' ', r.Lignes)}");
                c.Sortie.EcrireLigne($"   [OK] lecture et exécution de l'API : {dossierApi}");
            }
        }

        // Clé de CE serveur pour l'offre : lecture seule (décision du 2026-11-29), posée avant le changement de compte (aucune coupure)
        await DonnerLectureCleOffreAsync();
        await DonnerDescripteurCleOffreAsync();

        if (simulation) { Simule($"régler le service sur {compte}", service); return 0; }
        await ServicesWindows.ConfigurerCompteAsync(c, service, compte, ct);
        c.Sortie.EcrireLigne($"Service « {service} » : compte {compte}.", CouleurSortie.Vert);
        c.Avertissement("Contrôler Administration › Mon offre (clé de ce serveur), une sauvegarde manuelle et la GED. Retour arrière : -Annuler.");
        await RedemarrerServiceAsync();
        return 0;
    }
}
