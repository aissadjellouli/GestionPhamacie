using System.Net;
using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>Contrôles et gestes communs aux commandes qui ouvrent un port à UNE adresse (règle à nom fixe, remplacée à chaque lancement).</summary>
public static class OutilsPareFeu
{
    /// <summary>Une seule adresse IPv4, unicast : refuse plage, masque, liste, « Any », 0.0.0.0, boucle locale, diffusion, multicast.</summary>
    public static void ControlerAdresseUnique(string adresse, string message)
    {
        if (!Regex.IsMatch(adresse, @"^\d{1,3}(\.\d{1,3}){3}$") || !IPAddress.TryParse(adresse, out var ip)) throw new ExceptionOutil(message);
        var octets = ip.GetAddressBytes();
        if (octets[0] == 0 || octets[0] == 127 || octets[0] >= 224) throw new ExceptionOutil($"Adresse refusée : {adresse} n'est pas l'adresse d'un poste du réseau local.");
    }

    /// <summary>Équivalent de ShouldProcess : jamais en simulation (-WhatIf) ; avec -Confirm, la personne répond avant chaque action.</summary>
    public static bool Autorise(ContexteOutil c, bool simulation, bool confirmer, string cible, string action)
    {
        if (simulation) return false;
        return !confirmer || c.Saisie.Confirmer($"{action} (cible : {cible})");
    }

    public static bool PortOuvert(ReglePareFeu r, int port) => r.PortsLocaux.Contains(port.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Règles entrantes actives qui autorisent ce port (protocole TCP ou tous si <paramref name="tcpOuTous"/>), hors la règle de ce nom.</summary>
    public static IReadOnlyList<ReglePareFeu> AutresReglesOuvertes(ContexteOutil c, string nomRegle, int port, bool tcpOuTous) =>
        c.PareFeu.Regles()
            .Where(r => r.Entrante && r.Active && r.Autorise && !r.Nom.Equals(nomRegle, StringComparison.OrdinalIgnoreCase)
                        && (!tcpOuTous || r.Protocole is "TCP" or "Any") && PortOuvert(r, port))
            .ToList();

    /// <summary>Contrôle final : aucune autre règle active ne doit ouvrir ce port au reste du réseau.</summary>
    public static void ControlerAutresRegles(ContexteOutil c, string nomRegle, int port)
    {
        var autres = AutresReglesOuvertes(c, nomRegle, port, tcpOuTous: true);
        foreach (var r in autres)
        {
            var distante = string.Join(", ", r.AdressesDistantes);
            var large = r.AdressesDistantes.Any(x => x is "Any" or "*" or "") ? " OUVERTE À TOUT LE RÉSEAU" : "";
            c.Avertissement($"Une autre règle ouvre le port {port} : « {r.Nom} » (adresse distante : {distante}){large}. " +
                $"Le port {port} ne doit être joignable que par le 2e serveur : la désactiver (Disable-NetFirewallRule -DisplayName '{r.Nom}') après vérification.");
        }
        if (autres.Count == 0) c.Sortie.EcrireLigne($"Contrôle : aucune autre règle active n'ouvre le port {port}.");
    }

    public static IReadOnlyList<ReglePareFeu> AvecNom(ContexteOutil c, string nom) =>
        c.PareFeu.Regles().Where(r => r.Nom.Equals(nom, StringComparison.OrdinalIgnoreCase)).ToList();
}
