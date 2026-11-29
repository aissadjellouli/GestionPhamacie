using System.Diagnostics;
using System.Globalization;

namespace Pharma.Outils;

/// <summary>
/// 2e serveur, étape 2 (script livré initialiser-second-serveur.ps1) : fait de CE PC le 2e serveur (copie en continu de la base du principal, en lecture
/// seule). Clé des jetons et clé entre serveurs saisies masquées, contrôlées par leur empreinte AVANT toute modification, puis enregistrées dans le
/// fichier protégé des secrets par « Tracodex.Api.exe --definir-secret » (valeur par l'entrée standard). -Essai : n'arrête rien, n'écrit rien.
/// </summary>
public sealed class InitialiserSecondServeur : CommandeOutil
{
    public override string Nom => "initialiser-second-serveur";
    public override IReadOnlyList<string> Parametres =>
    [
        "Principal", "RoleReplication", "Slot", "Port", "PgBin", "ServicePg", "DossierDonnees", "DossierApi", "ServiceApi", "FichierCle",
        "EmpreinteJetonPrincipal", "EmpreinteCleInterServeursPrincipal", "CompteService", "Essai",
    ];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var principal = a.Obligatoire("Principal");
        var roleRepl = a.Texte("RoleReplication", "pharma_replication");
        var slot = a.Texte("Slot", "second_serveur");
        var port = a.Entier("Port", 5432);
        var servicePg = a.Texte("ServicePg");
        var dossierDonnees = a.Texte("DossierDonnees");
        var dossierApi = a.Texte("DossierApi", "C:\\Program Files\\Tracodex\\Api");
        var serviceApi = a.Texte("ServiceApi", "Tracodex API");
        var fichierCle = a.Texte("FichierCle");
        var empreinteJetons = a.Obligatoire("EmpreinteJetonPrincipal");
        var empreinteInter = a.Texte("EmpreinteCleInterServeursPrincipal");
        var compteService = a.Texte("CompteService");
        var essai = a.Drapeau("Essai");

        OutilsSecondServeur.ControlerIp(principal, $"Adresse IPv4 invalide : {principal}");
        if (!OutilsSecondServeur.NomSimple.IsMatch(roleRepl) || !OutilsSecondServeur.NomSimple.IsMatch(slot)) throw new ExceptionOutil("Nom de rôle ou de slot invalide.");
        var mode = OutilsSecondServeur.Mode(essai);
        var pgBin = OutilsSecondServeur.PgBin(c, a.Texte("PgBin"));

        // 1. Contrôles
        if (!await c.Plateforme.PortOuvertAsync(principal, port, TimeSpan.FromSeconds(3), ct))
            throw new ExceptionOutil($"Principal {principal} injoignable sur le port {port} (pare-feu, listen_addresses, PC éteint ?).");
        c.Sortie.EcrireLigne($"Principal {principal} joignable (port {port}).");
        if (servicePg.Length == 0) servicePg = await OutilsSecondServeur.ServicePostgresAsync(c, ct) ?? "";
        if (servicePg.Length == 0) throw new ExceptionOutil("Service PostgreSQL introuvable sur ce PC : installer PostgreSQL (même version majeure que le principal).");
        if (dossierDonnees.Length == 0) dossierDonnees = await OutilsSecondServeur.DossierDonneesDuServiceAsync(c, servicePg, ct);
        if (dossierDonnees.Length == 0) throw new ExceptionOutil("Dossier de données introuvable (préciser -DossierDonnees).");
        var versionLocale = await OutilsSecondServeur.VersionBaseBackupAsync(c, pgBin, ct);
        c.Sortie.EcrireLigne($"PostgreSQL local : service {servicePg}, données {dossierDonnees}, pg_basebackup {versionLocale} (pg_basebackup refuse une version majeure différente).");
        var exeApi = Path.Combine(dossierApi, "Tracodex.Api.exe");
        if (!File.Exists(exeApi)) c.Avertissement($"API introuvable ({exeApi}) : installer l'API sur ce PC avec le même installateur que le principal.");
        else c.Sortie.EcrireLigne($"API de secours : version {FileVersionInfo.GetVersionInfo(exeApi).FileVersion}");
        if (fichierCle.Length > 0 && !Path.Exists(fichierCle)) throw new ExceptionOutil($"Fichier de clé introuvable : {fichierCle}");

        // Clé des jetons : contrôle bloquant AVANT toute modification (aussi en -Essai : lecture seule, la clé reste en mémoire)
        var cleJetons = OutilsSecondServeur.LireCleJetonsControlee(c, empreinteJetons);
        // Clé entre serveurs : même contrôle bloquant, avant toute modification
        string? cleInterServeurs = null;
        if (empreinteInter.Length > 0) cleInterServeurs = OutilsSecondServeur.LireCleInterServeursControlee(c, empreinteInter, cleJetons);
        else c.Avertissement("Aucune clé entre serveurs (InterServeurs__Cle) posée : la signature entre les deux serveurs reste dérivée de la clé des jetons (transition). Si le principal a déjà cette clé, relancer avec -EmpreinteCleInterServeursPrincipal : sinon les deux serveurs ne se reconnaîtront pas.");

        var horodatage = OutilsSecondServeur.Horodatage(c);
        var ancien = $"{dossierDonnees.TrimEnd('\\')}_avant_second_{horodatage}";
        if (essai)
        {
            OutilsSecondServeur.Etape(c, mode, "Clé des jetons contrôlée (empreinte identique) puis enregistrée dans le fichier protégé des secrets (Tracodex.Api.exe --definir-secret Jwt:Cle).");
            if (cleInterServeurs is not null) OutilsSecondServeur.Etape(c, mode, "Clé entre serveurs contrôlée (empreinte identique) puis enregistrée dans le même fichier (Tracodex.Api.exe --definir-secret InterServeurs:Cle).");
            OutilsSecondServeur.Etape(c, mode, $"Service « {serviceApi} » arrêté, démarrage automatique et relance sur erreur (démarré à la fin si SecondServeur:AutreServeur est déjà réglé : voir le message final).");
            OutilsSecondServeur.Etape(c, mode, $"Service {servicePg} arrêté ; {dossierDonnees} renommé en {ancien} (gardé).");
            OutilsSecondServeur.Etape(c, mode, $"pg_basebackup -h {principal} -U {roleRepl} -S {slot} -X stream -R -D {dossierDonnees} (mot de passe de {roleRepl} demandé) ; application_name={slot} ajouté à primary_conninfo (réplication synchrone).");
            OutilsSecondServeur.Etape(c, mode, $"Droits du service PostgreSQL sur {dossierDonnees}, démarrage de {servicePg}, contrôle pg_is_in_recovery() = vrai.");
            if (fichierCle.Length > 0) OutilsSecondServeur.Etape(c, mode, $"Import de la clé : \"{exeApi}\" --importer-cle \"{fichierCle}\" (mot de passe tapé par le titulaire).");
            c.Sortie.EcrireLigne($"{mode} Simulation terminée : rien n'a été modifié.");
            return 0;
        }

        var confirmation = c.Saisie.DemanderTexte($"La base PostgreSQL de CE PC va être remplacée par la copie du principal (l'ancienne est gardée sous {ancien}). Taper OUI pour continuer");
        if (confirmation != "OUI") { c.Sortie.EcrireLigne("Abandon : rien n'a été modifié."); return 0; }

        // Clé des jetons : fichier protégé des secrets (comme sur le principal), lu par le service au prochain démarrage de l'API.
        // La valeur passe par l'entrée standard de l'API : ni variable d'environnement, ni argument visible dans la liste des processus.
        if (!File.Exists(exeApi)) throw new ExceptionOutil($"API introuvable ({exeApi}) : installer l'API sur ce PC avant d'enregistrer la clé des jetons.");
        var codeJetons = await OutilsSecondServeur.DefinirSecretAsync(c, exeApi, "Jwt:Cle", cleJetons, compteService, ct);
        if (codeJetons != 0) throw new ExceptionOutil($"Clé des jetons non enregistrée (Tracodex.Api.exe --definir-secret, code {codeJetons}) : rien d'autre n'a été modifié.");
        c.Sortie.EcrireLigne("Clé des jetons enregistrée dans le fichier protégé des secrets (empreinte contrôlée).");
        if (cleInterServeurs is not null)
        {
            var codeInter = await OutilsSecondServeur.DefinirSecretAsync(c, exeApi, "InterServeurs:Cle", cleInterServeurs, compteService, ct);
            if (codeInter != 0) throw new ExceptionOutil($"Clé entre serveurs non enregistrée (Tracodex.Api.exe --definir-secret, code {codeInter}) : rien d'autre n'a été modifié, sauf la clé des jetons déjà enregistrée.");
            c.Sortie.EcrireLigne("Clé entre serveurs enregistrée dans le fichier protégé des secrets (empreinte contrôlée).");
        }

        // 2. API de secours en veille
        if (await ServicesWindows.EtatAsync(c, serviceApi, ct) is not null)
        {
            await ServicesWindows.ArreterSiPresentAsync(c, serviceApi, ct);
            await ServicesWindows.ConfigurerRelanceAsync(c, serviceApi, ct);
            c.Sortie.EcrireLigne($"Service « {serviceApi} » arrêté, démarrage automatique avec relance sur erreur (il sera démarré après le réglage de SecondServeur:AutreServeur).");
        }

        // 3. Ancien dossier de données gardé
        await ServicesWindows.ArreterAsync(c, servicePg, ct);
        if (Directory.Exists(dossierDonnees)) { Directory.Move(dossierDonnees, ancien); c.Sortie.EcrireLigne($"Ancien dossier gardé : {ancien}"); }

        // 4. Copie de base et réplication continue
        var mdpRepl = c.Saisie.DemanderSecret($"Mot de passe du rôle {roleRepl} (donné à preparer-principal.ps1)");
        if (await OutilsSecondServeur.BaseBackupAsync(c, pgBin, principal, port, roleRepl, dossierDonnees, slot, mdpRepl, ct) != 0)
            throw new ExceptionOutil($"pg_basebackup a échoué : l'ancien dossier reste disponible sous {ancien} (le renommer pour revenir en arrière).");
        // Nom de la copie (réplication synchrone des ventes, factures et registre) : pg_basebackup -R ne l'écrit pas
        c.Sortie.EcrireLigne($"Nom de la copie pour la réplication synchrone (application_name={slot}) : {OutilsSecondServeur.PoserNomCopieSynchrone(dossierDonnees, slot)}.");

        // 5. Droits du compte du service, démarrage, contrôle
        await OutilsSecondServeur.DonnerDroitsAuServiceAsync(c, servicePg, dossierDonnees, ct);
        await ServicesWindows.DemarrerEtAttendreAsync(c, servicePg, ct);
        await c.Systeme.AttendreAsync(TimeSpan.FromSeconds(5), ct);
        var mdpSuper = c.Saisie.DemanderSecret("Mot de passe du superutilisateur PostgreSQL (postgres, le même que sur le principal : la copie est complète)");
        var etat = await new PsqlSecond(c, pgBin, "localhost", port, "postgres", "postgres", mdpSuper)
            .ValeurAsync("SELECT pg_is_in_recovery() || '|' || COALESCE((SELECT status FROM pg_stat_wal_receiver), 'aucune réception')", ct);
        c.Sortie.EcrireLigne($"Base en lecture seule | réception : {etat}");
        // Booléen concaténé à un texte : « true » (et non « t »)
        if (!(etat.StartsWith('t') && etat.IndexOf('|', 1) > 0)) c.Avertissement($"La base n'est pas en lecture seule : vérifiez standby.signal dans {dossierDonnees}.");

        // 6. Clé de scellement : le titulaire tape le mot de passe du fichier (la console de l'outil est laissée au programme)
        if (fichierCle.Length > 0 && File.Exists(exeApi))
        {
            c.Sortie.EcrireLigne("Import de la clé de scellement : le titulaire tape le mot de passe du fichier.");
            var r = await c.Lanceur.LancerAsync(new DemandeProcessus(exeApi, ["--importer-cle", fichierCle]) { Interactif = true }, ct);
            if (r.Code != 0) c.Avertissement($"Clé non importée : relancer « \"{exeApi}\" --importer-cle \"{fichierCle}\" ».");
        }
        c.Sortie.EcrireLigne($"2e serveur prêt. Contrôle : verifier-second-serveur.ps1 -Principal {principal} (relève aussi la version et la clé pour l'écran « 2e serveur »).");
        c.Sortie.EcrireLigne($"Dans l'appsettings de l'API de CE serveur : « SecondServeur:AutreServeur » = {principal}, puis démarrer le service « {serviceApi} » : l'API démarre en veille (healthcheck : role = veille).");
        c.Sortie.EcrireLigne("Sans ce réglage l'API refuse de démarrer sur une base en lecture seule (le service relancé en boucle : ne pas le démarrer avant).");
        return 0;
    }
}
