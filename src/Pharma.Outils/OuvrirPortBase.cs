namespace Pharma.Outils;

/// <summary>
/// Ouvre le port PostgreSQL (5432) du serveur PRINCIPAL à l'adresse du 2e serveur, et à elle seule (script livré ouvrir-port-base.ps1) : règle de pare-feu
/// entrante TCP, profil Privé, adresse distante unique, à nom fixe, REMPLACÉE à chaque lancement. -Retirer la supprime. -WhatIf : rien n'est écrit.
/// Ne touche NI postgresql.conf NI pg_hba.conf (preparer-principal.ps1).
/// </summary>
public sealed class OuvrirPortBase : CommandeOutil
{
    public const string NomRegle = "Tracodex PostgreSQL 5432 (2e serveur)";   // nom fixe : la règle est retrouvée et remplacée à chaque lancement

    public override string Nom => "ouvrir-port-base";
    public override IReadOnlyList<string> Parametres => ["AdresseSecond", "Port", "Retirer", "WhatIf", "Confirm"];

    public override Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var adresse = a.Obligatoire("AdresseSecond");
        var port = a.Entier("Port", 5432);
        var retirer = a.Drapeau("Retirer");
        var simulation = a.Drapeau("WhatIf");
        var confirmer = a.Drapeau("Confirm");

        OutilsPareFeu.ControlerAdresseUnique(adresse, $"Adresse IPv4 invalide : « {adresse} ». Une seule adresse du 2e serveur (ex. 192.168.1.21), ni plage, ni masque, ni « Any ».");
        if (port < 1 || port > 65535) throw new ExceptionOutil($"Port invalide : {port}.");
        var etiquette = simulation ? "[SIMULATION] " : "";
        c.ExigerAdministrateur(simulation, "À lancer dans PowerShell en administrateur.");

        var anciennes = OutilsPareFeu.AvecNom(c, NomRegle);
        if (retirer)
        {
            if (anciennes.Count == 0) c.Sortie.EcrireLigne($"Aucune règle « {NomRegle} » : rien à retirer.");
            else if (OutilsPareFeu.Autorise(c, simulation, confirmer, NomRegle, "Supprimer la règle de pare-feu"))
            {
                c.PareFeu.Supprimer(NomRegle);
                c.Sortie.EcrireLigne($"Règle « {NomRegle} » supprimée : le port {port} n'est plus ouvert au 2e serveur.");
            }
            else c.Sortie.EcrireLigne($"{etiquette}{anciennes.Count} règle(s) « {NomRegle} » seraient supprimées.");
        }
        else
        {
            var anciennesAdresses = string.Join(", ", anciennes.SelectMany(r => r.AdressesDistantes));
            c.Sortie.EcrireLigne(anciennes.Count > 0 ? $"Règle actuelle : {anciennes.Count} règle(s) « {NomRegle} » (adresse distante : {anciennesAdresses})." : "Règle actuelle : aucune.");
            if (OutilsPareFeu.Autorise(c, simulation, confirmer, NomRegle, $"Créer la règle (entrée TCP {port}, profil Privé, adresse distante {adresse}), en remplaçant l'ancienne"))
            {
                if (anciennes.Count > 0) c.PareFeu.Supprimer(NomRegle);
                c.PareFeu.AjouterEntrante(NomRegle, port, adresse, "Réplication PostgreSQL vers le 2e serveur : cette adresse seulement (scripts/second-serveur/ouvrir-port-base.ps1)");
                c.Sortie.EcrireLigne($"Pare-feu : port {port} ouvert en entrée, profil Privé, au seul 2e serveur ({adresse}).");
            }
            else c.Sortie.EcrireLigne($"{etiquette}Pare-feu : {anciennes.Count} règle(s) « {NomRegle} » remplacée(s) par une règle unique : entrée TCP {port}, profil Privé, adresse distante {adresse}.");
        }

        // Contrôle : aucune autre règle active ne doit ouvrir ce port (au reste du réseau, jamais)
        OutilsPareFeu.ControlerAutresRegles(c, NomRegle, port);
        if (!retirer)
            c.Sortie.EcrireLigne($"Vérifier aussi (preparer-principal.ps1 s'en charge) : listen_addresses contient l'adresse de ce serveur ; pg_hba.conf : lignes « replication » et base limitées à {adresse}/32.");
        return Task.FromResult(0);
    }
}
