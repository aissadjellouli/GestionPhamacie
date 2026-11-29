using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>
/// Partage la GED du serveur PRINCIPAL en LECTURE SEULE, au seul compte de copie et à la seule adresse du 2e serveur (script livré partager-ged.ps1) :
/// compte local dédié, droit NTFS « lecture et exécution » (ajout), partage SMB masqué en lecture seule pour ce compte seul (chiffrement SMB exigé),
/// règle de pare-feu TCP 445 limitée à l'adresse du 2e serveur. Relancé, il REMPLACE. -Retirer : supprime les partages et la règle (le compte est gardé).
/// -Essai ou -WhatIf : rien n'est écrit.
/// </summary>
public sealed class PartagerGed : CommandeOutil
{
    public const string NomRegle = "Tracodex SMB 445 GED (2e serveur)";   // nom fixe : la règle est retrouvée et remplacée à chaque lancement

    public override string Nom => "partager-ged";
    public override IReadOnlyList<string> Parametres =>
        ["AdresseSecond", "DossierGed", "DossierOrdonnances", "NomPartage", "NomPartageOrdonnances", "Compte", "Port", "Retirer", "Essai", "WhatIf", "Confirm"];

    private sealed record Partage(string Nom, string Dossier);

    public override Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var adresse = a.Obligatoire("AdresseSecond");
        var dossierGed = a.Texte("DossierGed");
        var dossierOrdonnances = a.Texte("DossierOrdonnances");
        var nomPartage = a.Texte("NomPartage", "PharmaGED$");
        var nomPartageOrdonnances = a.Texte("NomPartageOrdonnances", "PharmaOrdonnances$");
        var compte = a.Texte("Compte", "PharmaGedCopie");
        var port = a.Entier("Port", 445);
        var retirer = a.Drapeau("Retirer");
        var simulation = a.Drapeau("Essai") || a.Drapeau("WhatIf");
        var confirmer = a.Drapeau("Confirm");

        OutilsPareFeu.ControlerAdresseUnique(adresse, $"Adresse IPv4 invalide : « {adresse} ». Une seule adresse du serveur qui copie (ex. 192.168.1.21), ni plage, ni masque, ni « Any ».");
        if (!Regex.IsMatch(compte, @"^[A-Za-z][A-Za-z0-9_.-]{0,19}$")) throw new ExceptionOutil($"Nom de compte invalide : « {compte} ».");
        foreach (var n in new[] { nomPartage, nomPartageOrdonnances })
            if (!Regex.IsMatch(n, @"^[A-Za-z0-9_.-]{1,40}\$?$")) throw new ExceptionOutil($"Nom de partage invalide : « {n} ».");

        if (dossierGed.Length == 0)
            dossierGed = c.Systeme.VariableMachine("Ged__Dossier") is { Length: > 0 } m ? m
                : c.Systeme.Variable("Ged__Dossier") is { Length: > 0 } e ? e
                : OutilsSecondServeur.DossierProduit(c.Systeme.DossierProgramData, "GED");
        var partages = new List<Partage> { new(nomPartage, Path.GetFullPath(dossierGed).TrimEnd('\\')) };
        if (dossierOrdonnances.Length > 0) partages.Add(new(nomPartageOrdonnances, Path.GetFullPath(dossierOrdonnances).TrimEnd('\\')));
        foreach (var p in partages)
            if (Regex.IsMatch(p.Dossier, "^[A-Za-z]:?$")) throw new ExceptionOutil($"Dossier refusé : {p.Dossier} est une racine de disque.");

        var etiquette = simulation ? "[SIMULATION] " : "";
        c.ExigerAdministrateur(simulation, "À lancer dans PowerShell en administrateur.");
        var anciennes = OutilsPareFeu.AvecNom(c, NomRegle);

        if (retirer)
        {
            foreach (var p in partages)
            {
                var existant = c.Partages.Chemin(p.Nom);
                if (existant is null) c.Sortie.EcrireLigne($"Aucun partage « {p.Nom} » : rien à retirer.");
                else if (OutilsPareFeu.Autorise(c, simulation, confirmer, p.Nom, "Supprimer le partage (les documents ne sont pas touchés)"))
                {
                    c.Partages.Supprimer(p.Nom);
                    c.Sortie.EcrireLigne($"Partage « {p.Nom} » supprimé (les documents ne sont pas touchés).");
                }
                else c.Sortie.EcrireLigne($"{etiquette}Le partage « {p.Nom} » serait supprimé (les documents ne sont pas touchés).");
            }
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
            return CreerAsync(c, partages, compte, adresse, port, anciennes, simulation, confirmer, etiquette, ct);
        }

        OutilsPareFeu.ControlerAutresRegles(c, NomRegle, port);
        return Task.FromResult(0);
    }

    private static async Task<int> CreerAsync(ContexteOutil c, List<Partage> partages, string compte, string adresse, int port, IReadOnlyList<ReglePareFeu> anciennes,
        bool simulation, bool confirmer, string etiquette, CancellationToken ct)
    {
        foreach (var p in partages)
            if (!Directory.Exists(p.Dossier)) throw new ExceptionOutil($"Dossier de la GED introuvable : {p.Dossier} (préciser -DossierGed).");

        // 1. Compte local dédié
        if (c.Comptes.Existe(compte)) c.Sortie.EcrireLigne($"Compte local {compte} : existe déjà (gardé tel quel).");
        else if (OutilsPareFeu.Autorise(c, simulation, confirmer, compte, "Créer le compte local (aucun groupe, mot de passe demandé)"))
        {
            var mdp = c.Saisie.DemanderSecret($"Mot de passe du nouveau compte {compte} (14 caractères au moins, à saisir à l'identique sur le 2e serveur)");
            if (mdp.Length < 14) throw new ExceptionOutil("Mot de passe trop court (14 caractères au moins).");
            if (!string.Equals(mdp, c.Saisie.DemanderSecret("Confirmer le mot de passe"), StringComparison.Ordinal)) throw new ExceptionOutil("Les deux saisies sont différentes.");
            c.Comptes.Creer(compte, mdp, "Lecture de la GED par le 2e serveur (partager-ged.ps1)");
            c.Sortie.EcrireLigne($"Compte local {compte} créé (aucun groupe, pas d'administrateur). Noter son mot de passe au coffre.");
        }
        else c.Sortie.EcrireLigne($"{etiquette}Le compte local {compte} serait créé (aucun groupe, mot de passe demandé, sans expiration).");

        foreach (var p in partages)
        {
            // 2. Droit NTFS en lecture (ajout : aucun droit existant n'est retiré)
            if (OutilsPareFeu.Autorise(c, simulation, confirmer, p.Dossier, $"Ajouter le droit « lecture et exécution » à {compte} (NTFS)"))
            {
                var r = await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [p.Dossier, "/grant", $"{compte}:(OI)(CI)RX"]), ct);
                if (r.Code != 0) throw new ExceptionOutil($"Droit de lecture non accordé à {compte} sur {p.Dossier}.");
                c.Sortie.EcrireLigne($"Droit NTFS : {compte} en lecture et exécution sur {p.Dossier}.");
            }
            else c.Sortie.EcrireLigne($"{etiquette}{compte} recevrait le droit « lecture et exécution » (NTFS) sur {p.Dossier}.");

            // 3. Partage en lecture seule pour ce compte seulement (remplacé sans doublon)
            var existant = c.Partages.Chemin(p.Nom);
            c.Sortie.EcrireLigne(existant is not null ? $"Partage actuel : « {p.Nom} » -> {existant} (sera remplacé)." : $"Partage actuel : aucun « {p.Nom} ».");
            if (OutilsPareFeu.Autorise(c, simulation, confirmer, p.Nom, $"Créer le partage {p.Dossier} : lecture seule pour {compte} seulement, chiffré, en remplaçant l'ancien"))
            {
                if (existant is not null) c.Partages.Supprimer(p.Nom);
                c.Partages.CreerLectureSeule(p.Nom, p.Dossier, compte, "GED en lecture seule pour le 2e serveur (partager-ged.ps1)");
                c.Sortie.EcrireLigne($"Partage « {p.Nom} » créé : lecture seule, {compte} seulement, chiffrement SMB exigé.");
                // Contrôle : aucun autre compte (surtout pas « Tout le monde »), aucun droit autre que Lecture
                foreach (var acces in c.Partages.Acces(p.Nom))
                {
                    var leCompte = acces.Compte.EndsWith("\\" + compte, StringComparison.OrdinalIgnoreCase) || acces.Compte.Equals(compte, StringComparison.OrdinalIgnoreCase);
                    if (!leCompte) c.Avertissement($"Le partage « {p.Nom} » donne un droit à « {acces.Compte} » ({acces.Droit}) : le retirer (Revoke-SmbShareAccess -Name '{p.Nom}' -AccountName '{acces.Compte}').");
                    else if (acces.Droit != "Read") c.Avertissement($"Le partage « {p.Nom} » donne « {acces.Droit} » à {compte} : seul « Read » est admis.");
                }
            }
            else c.Sortie.EcrireLigne($"{etiquette}Partage « {p.Nom} » ({p.Dossier}) : lecture seule pour {compte} seulement (aucun accès général), chiffrement SMB exigé, remplace l'ancien.");
        }

        // 4. Pare-feu : SMB depuis l'adresse du 2e serveur, et elle seule
        var anciennesAdresses = string.Join(", ", anciennes.SelectMany(r => r.AdressesDistantes));
        c.Sortie.EcrireLigne(anciennes.Count > 0 ? $"Règle actuelle : {anciennes.Count} règle(s) « {NomRegle} » (adresse distante : {anciennesAdresses})." : "Règle actuelle : aucune.");
        if (OutilsPareFeu.Autorise(c, simulation, confirmer, NomRegle, $"Créer la règle (entrée TCP {port}, profil Privé, adresse distante {adresse}), en remplaçant l'ancienne"))
        {
            if (anciennes.Count > 0) c.PareFeu.Supprimer(NomRegle);
            c.PareFeu.AjouterEntrante(NomRegle, port, adresse, "Lecture de la GED par le 2e serveur : cette adresse seulement (scripts/second-serveur/partager-ged.ps1)");
            c.Sortie.EcrireLigne($"Pare-feu : port {port} ouvert en entrée, profil Privé, au seul 2e serveur ({adresse}).");
        }
        else c.Sortie.EcrireLigne($"{etiquette}Pare-feu : {anciennes.Count} règle(s) « {NomRegle} » remplacée(s) par une règle unique : entrée TCP {port}, profil Privé, adresse distante {adresse}.");

        OutilsPareFeu.ControlerAutresRegles(c, NomRegle, port);
        c.Sortie.EcrireLigne($"Sur le 2e serveur : copier-ged.ps1 -Source \\\\<IP de ce serveur>\\{partages[0].Nom} -Essai, puis -Installer (même mot de passe pour {compte}).");
        return 0;
    }
}
