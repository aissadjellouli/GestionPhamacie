using System.Globalization;
using System.Text;
using Pharma.Application.Commun;

namespace Pharma.Application.SecondServeur;

// ---- Rapport de bascule (décision du titulaire, 2026-11-29, script 189) ---------------------------------------------------------
// Produit automatiquement à chaque promotion du 2e serveur, conservé en base en ajout seul, affiché dans Administration › 2e serveur,
// envoyé au titulaire (sujet « second_serveur ») et imprimable en PDF. Noms de postes et numéros seulement : aucune donnée de patient.

/// <summary>Numéros sautés d'un compteur : du premier au dernier numéro sauté (<see cref="Detail"/> : préfixe ou année du compteur).</summary>
public sealed record SautRapport(string Compteur, string? Detail, long Du, long Au);

public sealed record RapportDeBascule(
    long Id, string Cas, DateTime? PanneLeUtc, DateTime PromuLeUtc, int? TimelineAvant, int? TimelineApres,
    int PostesConnus, int PostesSignalants, int SignalementsAuthentifies,
    DateTime? DerniereDonneeRecueUtc, int? EcartSecondes, string? DerniereVenteNumero, DateTime? DerniereVenteLeUtc,
    IReadOnlyList<SautRapport> Sauts, IReadOnlyList<string> AFaire, DateTime CreeLeUtc);

/// <summary>Accès aux rapports de bascule (table bascule_rapport) : ajout seul, jamais de modification.</summary>
public interface IRapportsBasculeDepot
{
    /// <summary>
    /// Construit et inscrit le rapport de la décision (cas, instant) ; nul si la décision est absente ou a déjà son rapport.
    /// À appeler APRÈS le saut des compteurs.
    /// </summary>
    Task<RapportDeBascule?> CreerAsync(DateTime decideLeUtc, string cas, int postesConnus, int postesSignalants, int signalementsAuthentifies, CancellationToken ct = default);
    Task<Page<RapportDeBascule>> PageAsync(DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default);
    Task<RapportDeBascule?> LireAsync(long id, CancellationToken ct = default);
}

/// <summary>Mise en forme du rapport (texte de l'alerte, lignes du PDF). Heures affichées à l'heure d'Alger (UTC+1 toute l'année).</summary>
public static class RapportBasculeTexte
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static string Heure(DateTime? utc) =>
        utc is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc).AddHours(1).ToString("dd/MM/yyyy HH:mm:ss", Fr) : "inconnue";

    public static string CasLibelle(string cas) => cas switch
    {
        CasBascule.Promotion => "Cas 1 : le serveur 1 ne répondait plus (base et API) et la majorité des postes le perdait",
        CasBascule.RetraitPromotion => "Cas 2 : le serveur 1 répondait encore mais aucun poste ne le joignait ; il a été mis hors jeu puis le 2e serveur s'est promu",
        _ => cas
    };

    public static string CompteurLibelle(string compteur) => compteur switch
    {
        "ticket" => "Tickets",
        "facture" => "Factures",
        "avoir" => "Avoirs",
        "commande" => "Bons de commande",
        "retour" => "Retours fournisseurs",
        "recu" => "Reçus d'encaissement de dette",
        "reglement" => "Règlements fournisseurs",
        "bon_sortie" => "Bons de sortie du tiroir",
        "code_interne" => "Codes d'étiquettes internes",
        _ => compteur
    };

    /// <summary>Numéro tel qu'il s'écrit (T-000123, F-2026-1008, AV-2026-1002, C-001013, R-001006…).</summary>
    public static string Numero(string compteur, string? detail, long n) => compteur switch
    {
        "ticket" => $"{detail ?? "T-"}{n.ToString("000000", Fr)}",
        "facture" => $"F-{detail}-{n.ToString("0000", Fr)}",
        "avoir" => $"AV-{detail}-{n.ToString("0000", Fr)}",
        "commande" => $"{detail ?? "C-"}{n.ToString("000000", Fr)}",
        // Revue n° 36 (script 195) : base EAN-13 d'une étiquette interne « 20 » + 10 chiffres (sans la clé de contrôle)
        "code_interne" => $"{detail ?? "20"}{n.ToString("0000000000", Fr)}",
        _ => $"{detail}{n.ToString("000000", Fr)}"
    };

    public static string Plage(SautRapport s) =>
        $"{CompteurLibelle(s.Compteur)}{(s.Compteur is "facture" or "avoir" && s.Detail is { } a ? $" {a}" : "")} : du {Numero(s.Compteur, s.Detail, s.Du)} au {Numero(s.Compteur, s.Detail, s.Au)}";

    public static string Ecart(RapportDeBascule r) =>
        r.EcartSecondes is { } s
            ? $"{s} s entre la dernière donnée reçue du serveur 1 et la panne ; ce que le serveur 1 a écrit ensuite (s'il écrivait encore) n'est pas dans ce serveur"
            : "non connu (le serveur 1 ne répondait plus, ou la dernière donnée reçue est inconnue)";

    public static string Objet(RapportDeBascule r) => $"Rapport de bascule du 2e serveur : promotion du {Heure(r.PromuLeUtc)}";

    /// <summary>Corps du message au titulaire (e-mail) : les mêmes rubriques que le PDF.</summary>
    public static string Corps(RapportDeBascule r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Panne constatée : {Heure(r.PanneLeUtc)}").AppendLine($"Promotion du 2e serveur : {Heure(r.PromuLeUtc)} (heure d'Alger)").AppendLine(CasLibelle(r.Cas) + ".").AppendLine();
        sb.AppendLine($"Postes ayant signalé la panne : {r.PostesSignalants} sur {r.PostesConnus} connus, dont {r.SignalementsAuthentifies} signalement(s) authentifié(s).");
        sb.AppendLine($"Dernière donnée reçue du serveur 1 : {Heure(r.DerniereDonneeRecueUtc)}. Écart : {Ecart(r)}.");
        sb.AppendLine(r.DerniereVenteNumero is { } v
            ? $"Dernière vente reçue : {v} ({Heure(r.DerniereVenteLeUtc)})."
            : "Dernière vente reçue : aucune vente connue sur ce serveur.").AppendLine();
        sb.AppendLine("Numéros sautés (aucun n° ne peut exister sur les deux serveurs) :");
        if (r.Sauts.Count == 0) sb.AppendLine("- aucun saut noté (voir le journal du serveur)");
        foreach (var s in r.Sauts) sb.AppendLine("- " + Plage(s));
        sb.AppendLine().AppendLine("Ventes interrompues par la panne : les postes les renvoient seuls après la bascule (une seule fois chacune) ; le serveur ne les distingue pas des autres ventes, vérifiez-les à la caisse.").AppendLine();
        sb.AppendLine("À faire :");
        foreach (var f in r.AFaire) sb.AppendLine("- " + f);
        return sb.ToString().TrimEnd();
    }

    public static string Sms(RapportDeBascule r) =>
        "Rapport de bascule du 2e serveur disponible (Administration, 2e serveur). Promotion a " + DateTime.SpecifyKind(r.PromuLeUtc, DateTimeKind.Utc).AddHours(1).ToString("HH:mm", Fr) + ".";
}

/// <summary>Écran Administration › 2e serveur (titulaire) : liste des rapports et lecture d'un rapport.</summary>
public sealed class ConsulterRapportsBascule(IRapportsBasculeDepot depot)
{
    public Task<Page<RapportDeBascule>> PageAsync(DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default) => depot.PageAsync(du, au, page, ct);
    public Task<RapportDeBascule?> LireAsync(long id, CancellationToken ct = default) => depot.LireAsync(id, ct);
}

public interface IDocumentsRapportBascule
{
    byte[] RapportBascule(RapportDeBascule rapport, string? pharmacie);
}
