using System.Globalization;

namespace Pharma.Outils;

/// <summary>
/// Prépare le dossier commun des journaux du logiciel (C:\Logs\Tracodex) et règle ses droits (script livré creer_dossier_journaux.ps1).
/// Api et Central : administrateurs et compte système seulement (plus le compte du service s'il est donné) ; Poste : en plus, les utilisateurs du PC peuvent y écrire.
/// </summary>
public sealed class CreerDossierJournaux : CommandeOutil
{
    // Comptes désignés par leur identifiant, indépendant de la langue de Windows
    private const string Administrateurs = "*S-1-5-32-544";
    private const string Systeme = "*S-1-5-18";
    private const string Utilisateurs = "*S-1-5-11";

    public override string Nom => "creer_dossier_journaux";
    public override IReadOnlyList<string> Parametres => ["Roles", "Racine", "CompteService", "WhatIf"];

    public override Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct) =>
        AppliquerAsync(c, a.Liste("Roles", "Api", "Poste"), a.Texte("Racine"), a.Texte("CompteService"), a.Drapeau("WhatIf"), ct);

    /// <summary>Racine par défaut : <lecteur du système>\Logs\Tracodex ; l'ancien Logs\PharmaOfficine n'est gardé que s'il existe seul (PC de développement).</summary>
    public static string RacineParDefaut(ISysteme systeme)
    {
        var logs = systeme.DossierLogs;
        var nouveau = Path.Combine(logs, "Tracodex");
        var ancien = Path.Combine(logs, "PharmaOfficine");
        return !Directory.Exists(nouveau) && Directory.Exists(ancien) ? ancien : nouveau;
    }

    public static async Task<int> AppliquerAsync(ContexteOutil c, IReadOnlyList<string> roles, string racine, string compteService, bool simulation, CancellationToken ct)
    {
        foreach (var r in roles)
            if (r is not ("Api" or "Poste" or "Central")) throw new ExceptionOutil($"Rôle « {r} » refusé : Api, Poste ou Central.");
        if (racine.Length == 0) racine = RacineParDefaut(c.Systeme);
        c.ExigerAdministrateur(simulation, $"À lancer dans une fenêtre PowerShell ouverte en administrateur (droits du dossier {racine}).");

        async Task PoserDroitsAsync(string dossier, IReadOnlyList<string> droits)
        {
            if (simulation)
            {
                c.Sortie.EcrireLigne($"Simulation (-WhatIf) : créer le dossier et régler ses droits ({string.Join(" ; ", droits)}) sur {dossier}", CouleurSortie.Jaune);
                return;
            }
            Directory.CreateDirectory(dossier);
            var arguments = new List<string> { dossier, "/inheritance:r" };
            foreach (var d in droits) { arguments.Add("/grant:r"); arguments.Add(d); }
            var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", arguments), ct);
            if (r.Code != 0) throw new ExceptionOutil($"Droits non réglés sur {dossier} (icacls, code {r.Code}) : {string.Join(' ', r.Lignes)}");
            c.Sortie.EcrireLigne($"   [OK] {dossier}");
        }

        c.Sortie.EcrireLigne();
        c.Sortie.EcrireLigne($"== Dossier commun des journaux : {racine}", CouleurSortie.Cyan);
        var reserve = new List<string> { $"{Administrateurs}:(OI)(CI)F", $"{Systeme}:(OI)(CI)F" };
        if (compteService.Length > 0) reserve.Add($"{compteService}:(OI)(CI)M");

        // La racine se traverse par tous (pour atteindre Poste\) sans que son contenu soit listé ni lu
        await PoserDroitsAsync(racine, [.. reserve, $"{Utilisateurs}:(X)"]);
        foreach (var role in roles)
        {
            var dossier = Path.Combine(racine, role);
            if (role == "Poste") await PoserDroitsAsync(dossier, [.. reserve, $"{Utilisateurs}:(OI)(CI)M"]);
            else await PoserDroitsAsync(dossier, reserve);
        }

        c.Sortie.EcrireLigne();
        c.Sortie.EcrireLigne($"Terminé. Les anciens journaux restent à leur place ; le logiciel écrit dans {racine} à son prochain démarrage.", CouleurSortie.Vert);
        return 0;
    }
}

/// <summary>
/// Déplace les secrets (clé des jetons, clé entre serveurs, chaîne de connexion) des variables d'environnement « machine » vers le fichier protégé des
/// secrets du serveur, puis retire ces variables (script livré migrer-secrets-serveur.ps1). Jamais une valeur dans la sortie ni le journal.
/// </summary>
public sealed class MigrerSecretsServeur : CommandeOutil
{
    private static readonly string[] Variables = ["Jwt__Cle", "InterServeurs__Cle", "ConnectionStrings__Pharmacie"];

    public override string Nom => "migrer-secrets-serveur";
    public override IReadOnlyList<string> Parametres => ["DossierApi", "ServiceApi", "CompteService", "Redemarrer", "WhatIf", "Confirm"];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var dossierApi = a.Texte("DossierApi", "C:\\Program Files\\Tracodex\\Api");
        var service = a.Texte("ServiceApi", "Tracodex API");
        var compteService = a.Texte("CompteService");
        var simulation = a.Drapeau("WhatIf");
        c.ExigerAdministrateur(simulation, "À lancer dans une fenêtre PowerShell ouverte en administrateur.");

        var exe = Path.Combine(dossierApi, "Tracodex.Api.exe");
        if (!File.Exists(exe)) throw new ExceptionOutil($"API introuvable ({exe}) : indiquer -DossierApi.");

        c.Sortie.EcrireLigne();
        c.Sortie.EcrireLigne("== Secrets du serveur : variables machine vers le fichier protégé", CouleurSortie.Cyan);
        var presentes = Variables.Where(v => !string.IsNullOrEmpty(c.Systeme.VariableMachine(v))).ToList();
        foreach (var v in Variables) c.Sortie.EcrireLigne($"   {v,-32} {(presentes.Contains(v) ? "variable machine présente" : "absente")}");

        var argumentsMigration = new List<string> { "--migrer-secrets" };
        if (compteService.Length > 0) argumentsMigration.AddRange(["--compte-service", compteService]);

        if (presentes.Count == 0)
        {
            c.Sortie.EcrireLigne("Aucune variable machine à déplacer. Contrôle du fichier :", CouleurSortie.Jaune);
            var controle = await c.Lanceur.LancerAsync(new DemandeProcessus(exe, ["--verifier-secrets"]) { Afficher = true }, ct);
            if (controle.Code != 0) throw new ExceptionOutil("Le fichier des secrets est incomplet : saisir les secrets manquants avec « Tracodex.Api.exe --definir-secret Jwt:Cle » (valeur sur l'entrée standard). La clé entre serveurs (InterServeurs:Cle) est facultative pendant la transition.");
            return 0;
        }

        var action = $"copier {string.Join(", ", presentes)} dans le fichier protégé, puis retirer les variables machine";
        if (simulation)
        {
            c.Sortie.EcrireLigne($"Simulation (-WhatIf) : {action} sur ce PC", CouleurSortie.Jaune);
            return 0;
        }

        // Opération à fort impact : confirmation demandée, sauf -Confirm:$false (comportement de PowerShell pour ConfirmImpact « High »)
        if (!(a.Present("Confirm") && !a.Drapeau("Confirm")) && !c.Saisie.Confirmer($"{action} (ce PC)"))
        {
            c.Sortie.EcrireLigne("Opération refusée : rien n'a été modifié.", CouleurSortie.Jaune);
            return 0;
        }
        var migration = await c.Lanceur.LancerAsync(new DemandeProcessus(exe, argumentsMigration) { Afficher = true }, ct);
        if (migration.Code != 0) throw new ExceptionOutil($"Migration refusée (code {migration.Code}) : les variables machine n'ont pas été touchées.");
        var verification = await c.Lanceur.LancerAsync(new DemandeProcessus(exe, ["--verifier-secrets"]) { Afficher = true }, ct);
        if (verification.Code != 0) throw new ExceptionOutil("Le fichier des secrets ne passe pas le contrôle : les variables machine n'ont pas été retirées.");

        foreach (var v in presentes)
        {
            c.Systeme.PoserVariableMachine(v, null);
            c.Sortie.EcrireLigne($"   [OK] variable machine {v} retirée");
        }
        c.Sortie.EcrireLigne();
        c.Sortie.EcrireLigne("Terminé. Les processus déjà lancés gardent leur environnement d'avant jusqu'à leur redémarrage.", CouleurSortie.Vert);

        if (a.Drapeau("Redemarrer"))
        {
            if (await ServicesWindows.EtatAsync(c, service, ct) is null) throw new ExceptionOutil($"Service « {service} » introuvable.");
            await ServicesWindows.RedemarrerAsync(c, service, ct);
            var reponse = await ServicesWindows.AttendreHealthcheckAsync(c, ct);
            if (ServicesWindows.AvertissementHttps(reponse) is { } https) c.Avertissement(https);
            else if (reponse is { } code) c.Sortie.EcrireLigne($"API redémarrée : /api/healthcheck répond ({code.Code}, {code.Url}).", CouleurSortie.Vert);
            else c.Avertissement("L'API ne répond pas après le redémarrage : voir son journal (C:\\Logs\\Tracodex\\Api). Retour arrière : remettre les variables machine.");
        }
        else c.Sortie.EcrireLigne($"Redémarrer le service « {service} » quand l'officine est fermée pour que l'API lise le fichier protégé.", CouleurSortie.Jaune);
        return 0;
    }
}

internal static class DonneesProgramme
{
    /// <summary>C:\ProgramData\Tracodex ; l'ancien C:\ProgramData\PharmaOfficine n'est gardé que s'il existe seul (PC de développement : rien ne se déplace).</summary>
    public static string Racine(ISysteme systeme)
    {
        var pd = systeme.DossierProgramData;
        var nouveau = Path.Combine(pd, "Tracodex");
        var ancien = Path.Combine(pd, "PharmaOfficine");
        return !Directory.Exists(nouveau) && Directory.Exists(ancien) ? ancien : nouveau;
    }

    public static string Mo(long octets) => string.Format(CultureInfo.CurrentCulture, "{0:N1}", octets / 1048576.0);
}
