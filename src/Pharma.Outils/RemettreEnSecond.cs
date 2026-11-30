namespace Pharma.Outils;

/// <summary>
/// Retour après une bascule (script livré remettre-en-second.ps1) : l'ANCIEN principal (réparé) redevient 2e serveur et rattrape le nouveau principal.
/// Son dossier de données est GARDÉ (« &lt;dossier&gt;_ancien_principal_&lt;date&gt; », jamais supprimé), puis copie complète par pg_basebackup. -Essai : rien n'est arrêté ni écrit.
/// </summary>
public sealed class RemettreEnSecond : CommandeOutil
{
    public override string Nom => "remettre-en-second";
    public override IReadOnlyList<string> Parametres => ["NouveauPrincipal", "RoleReplication", "Slot", "Port", "PgBin", "ServicePg", "DossierDonnees", "ServiceApi", "Essai"];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var nouveau = a.Obligatoire("NouveauPrincipal");
        var roleRepl = a.Texte("RoleReplication", "pharma_replication");
        var slot = a.Texte("Slot", "second_serveur");
        var port = a.Entier("Port", 5432);
        var servicePg = a.Texte("ServicePg");
        var dossierDonnees = a.Texte("DossierDonnees");
        var serviceApi = a.Texte("ServiceApi", "Tracodex API");
        var essai = a.Drapeau("Essai");

        OutilsSecondServeur.ControlerIp(nouveau, $"Adresse IPv4 invalide : {nouveau}");
        if (!OutilsSecondServeur.NomSimple.IsMatch(roleRepl) || !OutilsSecondServeur.NomSimple.IsMatch(slot)) throw new ExceptionOutil("Nom de rôle ou de slot invalide.");
        var mode = OutilsSecondServeur.Mode(essai);
        var pgBin = OutilsSecondServeur.PgBin(c, a.Texte("PgBin"));

        if (!await c.Plateforme.PortOuvertAsync(nouveau, port, TimeSpan.FromSeconds(3), ct)) throw new ExceptionOutil($"Nouveau principal {nouveau} injoignable sur le port {port}.");
        if (servicePg.Length == 0) servicePg = await OutilsSecondServeur.ServicePostgresAsync(c, ct) ?? "";
        if (dossierDonnees.Length == 0) dossierDonnees = await OutilsSecondServeur.DossierDonneesDuServiceAsync(c, servicePg, ct);
        if (dossierDonnees.Length == 0) throw new ExceptionOutil("Dossier de données introuvable (préciser -DossierDonnees).");
        var ancien = $"{dossierDonnees.TrimEnd('\\')}_ancien_principal_{OutilsSecondServeur.Horodatage(c)}";

        if (essai)
        {
            OutilsSecondServeur.Etape(c, mode, $"Service « {serviceApi} » arrêté, démarrage automatique avec relance sur erreur ; à démarrer ensuite (veille) une fois SecondServeur:AutreServeur réglé sur le nouveau principal.");
            OutilsSecondServeur.Etape(c, mode, $"Service {servicePg} arrêté ; {dossierDonnees} gardé sous {ancien} (dernières saisies d'avant la panne à examiner).");
            OutilsSecondServeur.Etape(c, mode, $"pg_basebackup -h {nouveau} -U {roleRepl} -S {slot} -X stream -R -D {dossierDonnees} ; application_name={slot} ajouté à primary_conninfo (réplication synchrone) ; démarrage ; contrôle « lecture seule ».");
            c.Sortie.EcrireLigne($"{mode} Simulation terminée : rien n'a été modifié.");
            return 0;
        }
        var confirmation = c.Saisie.DemanderTexte($"Ce PC redevient 2e serveur : sa base actuelle est mise de côté ({ancien}) et remplacée par la copie de {nouveau}. Taper OUI");
        if (confirmation != "OUI") { c.Sortie.EcrireLigne("Abandon : rien n'a été modifié."); return 0; }

        // Revue n° 100 : contrôles AVANT toute étape destructrice (rien n'est arrêté ni déplacé si l'un échoue) : mot de passe de réplication et
        // connexion de réplication au nouveau principal (IDENTIFY_SYSTEM)
        var mdpRepl = c.Saisie.DemanderSecret($"Mot de passe du rôle {roleRepl}");
        try { await new PsqlSecond(c, pgBin, nouveau, port, roleRepl, "replication=true dbname=postgres", mdpRepl).ValeurAsync("IDENTIFY_SYSTEM", ct, null, mdpRepl); }
        catch (ExceptionOutil)
        {
            throw new ExceptionOutil($"Connexion de réplication à {nouveau} impossible avec le rôle {roleRepl} (mot de passe, pg_hba.conf du nouveau principal : preparer-principal.ps1). "
                + "Rien n'a été arrêté ni déplacé.");
        }

        if (await ServicesWindows.EtatAsync(c, serviceApi, ct) is not null)
        {
            await ServicesWindows.ArreterSiPresentAsync(c, serviceApi, ct);
            await ServicesWindows.ConfigurerRelanceAsync(c, serviceApi, ct);
        }
        await ServicesWindows.ArreterAsync(c, servicePg, ct);
        // Revue n° 100 : l'attente de l'arrêt ne lève rien au bout de 30 s : l'état est contrôlé avant de déplacer le dossier
        var etatPg = await ServicesWindows.EtatAsync(c, servicePg, ct);
        if (etatPg is not null && etatPg != "Stopped")
            throw new ExceptionOutil($"Le service {servicePg} n'est pas arrêté (état : {etatPg}) : dossier de données non déplacé. Arrêtez-le, puis relancez.");
        if (Directory.Exists(dossierDonnees))
        {
            try { Directory.Move(dossierDonnees, ancien); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Dossier intact : PostgreSQL est redémarré sur l'ancienne base, comme avant la commande
                await ServicesWindows.DemarrerEtAttendreAsync(c, servicePg, ct);
                throw new ExceptionOutil($"Dossier de données {dossierDonnees} non déplacé ({e.Message}) : rien n'a été remplacé, PostgreSQL redémarré sur la base actuelle.");
            }
            c.Sortie.EcrireLigne($"Ancienne base gardée : {ancien}");
        }

        if (await OutilsSecondServeur.BaseBackupAsync(c, pgBin, nouveau, port, roleRepl, dossierDonnees, slot, mdpRepl, ct) != 0)
            throw new ExceptionOutil($"pg_basebackup a échoué (slot {slot} créé sur le nouveau principal ? preparer-principal.ps1). Ancienne base : {ancien}.");
        // Nom de la copie (réplication synchrone des ventes, factures et registre) : pg_basebackup -R ne l'écrit pas
        c.Sortie.EcrireLigne($"Nom de la copie pour la réplication synchrone (application_name={slot}) : {OutilsSecondServeur.PoserNomCopieSynchrone(dossierDonnees, slot)}.");
        await OutilsSecondServeur.DonnerDroitsAuServiceAsync(c, servicePg, dossierDonnees, ct);
        await ServicesWindows.DemarrerEtAttendreAsync(c, servicePg, ct);
        c.Sortie.EcrireLigne($"Ce PC est de nouveau 2e serveur (copie en continu de {nouveau}). Contrôle : verifier-second-serveur.ps1 -Principal {nouveau}.");
        c.Sortie.EcrireLigne($"Réglez SecondServeur:AutreServeur = {nouveau} dans l'appsettings de l'API de CE PC, puis démarrez le service « {serviceApi} » : elle démarre en veille (role = veille).");
        c.Sortie.EcrireLigne($"Ancienne base ({ancien}) : à examiner avec le support avant toute suppression.");
        return 0;
    }
}
