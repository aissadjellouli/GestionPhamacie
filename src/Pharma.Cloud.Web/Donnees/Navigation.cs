namespace Pharma.Cloud.Web.Donnees;

/// <summary>
/// Un écran d'un domaine, proposé dans le menu latéral du domaine. Onglets : écrans d'un même métier, affichés en onglets au-dessus de
/// l'écran (découpage du menu « Officines », demande du titulaire du 2026-12-16 : 16 entrées, libellés coupés) ; Court : libellé de
/// l'onglet, le libellé complet restant celui du fil d'Ariane.
/// </summary>
public sealed record EcranDomaine(string Libelle, string Adresse, IReadOnlyList<EcranDomaine>? Onglets = null, string? Court = null);

/// <summary>
/// Un domaine de l'en-tête : libellé, écran d'arrivée, rubriques (menu latéral quand il y en a plusieurs) et débuts de chemin qui en relèvent.
/// </summary>
public sealed record Domaine(string Cle, string Libelle, string Adresse, IReadOnlyList<EcranDomaine> Rubriques, IReadOnlyList<string> Chemins);

/// <summary>
/// Navigation des écrans du central (refonte du 2026-12-02, lot 2) : une seule structure pour les deux rôles, cinq domaines chacun
/// (l'en-tête de l'éditeur, à neuf domaines, débordait de 74 px à 1 280 px), menu latéral des rubriques d'un domaine, fil d'Ariane
/// de l'éditeur. Règle pure et testée : tout se déduit du chemin de la page, jamais d'un texte saisi.
/// </summary>
public static class Navigation
{
    public static readonly IReadOnlyList<Domaine> Editeur =
    [
        new("officines", "Officines", "officines",
            // Script central 102 : le service matériel est rangé sous « Officines » (l'en-tête garde cinq domaines)
            // Scripts centraux 110 et 111 : la version légère est rangée sous « Officines » (officines sans le logiciel complet)
            // 2026-12-16 : trois métiers dans le menu latéral, leurs écrans en onglets (usage quotidien d'abord, paramétrage ensuite)
            [new EcranDomaine("Officines", "officines",
                 [new("Officines", "officines", Court: "Liste"), new("Pharmacies de garde", "gardes", Court: "Gardes")]),
             new EcranDomaine("Version légère", "legeres",
                 [new("Officines légères", "legeres"), new("Services de la version légère", "legeres/services", Court: "Services"),
                  new("Demandes d'adhésion", "legeres/demandes", Court: "Adhésions"), new("Invitations des postes", "legeres/invitations", Court: "Invitations"),
                  new("Passage au logiciel complet", "legeres/passage", Court: "Passage"), new("Référentiel des produits", "legeres/produits", Court: "Référentiel")]),
             new EcranDomaine("Matériel", "materiel/commandes",
                 [new("Commandes de matériel", "materiel/commandes", Court: "Commandes"), new("Parc installé", "materiel/parc", Court: "Parc"),
                  new("Interventions", "materiel/interventions"), new("Demandes des officines", "materiel/demandes", Court: "Demandes"),
                  new("Catalogue du matériel", "materiel/catalogue", Court: "Catalogue"), new("Formules de matériel", "materiel/formules", Court: "Formules"),
                  new("Fournisseurs de matériel", "materiel/fournisseurs", Court: "Fournisseurs")])],
            ["officines", "legeres", "gardes", "materiel"]),
        new("comptes", "Comptes et codes", "comptes",
            [new EcranDomaine("Comptes", "comptes"), new EcranDomaine("Envoi des codes", "envoi-codes")], ["comptes", "envoi-codes"]),
        new("reseaux", "Réseaux", "recherche-reseaux",
            [new EcranDomaine("Recherche dans les réseaux", "recherche-reseaux"), new EcranDomaine("Dossiers réseau", "dossiers-reseau"), new EcranDomaine("Fautes graves", "fautes-reseau"),
             new EcranDomaine("Noms refusés", "noms-refuses"), new EcranDomaine("Référence des référentiels", "reference-referentiels")],
            ["recherche-reseaux", "dossiers-reseau", "fautes-reseau", "noms-refuses", "reference-referentiels"]),
        // Lot C7 : l'étape « ordonnance et réservation » est rangée sous Tracodex Qarib (le domaine reste unique : l'en-tête garde cinq domaines)
        new("vitrine", "Tracodex Qarib", "vitrine",
            [new EcranDomaine("Annuaire public", "vitrine"), new EcranDomaine("Ordonnance et réservation", "patients"), new EcranDomaine("Délais et seuils", "patients/delais"),
             new EcranDomaine("Charte Qarib", "patients/charte"), new EcranDomaine("Signalements", "patients/signalements"), new EcranDomaine("Statistiques", "patients/statistiques"), new EcranDomaine("Recours", "patients/recours"),
             new EcranDomaine("Sanctions", "patients/sanctions"), new EcranDomaine("Journal du relais", "patients/relais")],
            ["vitrine", "patients"]),
        new("journal", "Journal", "mon-journal", [new EcranDomaine("Mon journal des accès", "mon-journal")], ["mon-journal"]),
    ];

    public static readonly IReadOnlyList<Domaine> Titulaire =
    [
        new("mes-officines", "Mes officines", "mes-officines", [], ["mes-officines", "rattacher", "gardes"]),
        new("ensemble", "Vue d'ensemble", "mes-officines/ensemble", [], ["mes-officines/ensemble"]),
        new("reseaux", "Réseaux", "reseaux", [], ["reseaux"]),
        new("reglages", "Réglages communs", "mes-officines/reglages", [], ["mes-officines/reglages"]),
        new("journal", "Journal", "mon-journal", [], ["mon-journal"]),
    ];

    /// <summary>Script central 106 : le technicien n'a que ses interventions et son journal.</summary>
    public static readonly IReadOnlyList<Domaine> Technicien =
    [
        new("interventions", "Mes interventions", "interventions", [], ["interventions"]),
        new("journal", "Journal", "mon-journal", [], ["mon-journal"]),
    ];

    /// <summary>Domaine du chemin pour le technicien ; null hors domaine.</summary>
    public static Domaine? DomaineTechnicien(string? chemin) => Chercher(Technicien, Chemin(chemin) is { Length: 0 } ? "interventions" : Chemin(chemin));

    /// <summary>Domaine du chemin pour l'éditeur ; null hors domaine (mot de passe, connexion…). Le plus long début de chemin gagne.</summary>
    public static Domaine? DomaineEditeur(string? chemin) => Chercher(Editeur, Chemin(chemin) is { Length: 0 } ? "officines" : Chemin(chemin));

    /// <summary>Domaine du chemin pour le titulaire : les pages réseaux d'une officine relèvent de « Réseaux » (FilAriane.Onglet).</summary>
    public static Domaine? DomaineTitulaire(string? chemin)
    {
        var c = Chemin(chemin);
        if (c.Length == 0) return Titulaire[0];
        if (FilAriane.Officine(c) is not null) return FilAriane.Onglet(c) == FilAriane.OngletReseaux ? Titulaire[2] : Titulaire[0];
        return Chercher(Titulaire, c);
    }

    /// <summary>Tous les écrans d'un domaine : ses rubriques et leurs onglets (une adresse une fois).</summary>
    public static IReadOnlyList<EcranDomaine> Ecrans(Domaine domaine) =>
        domaine.Rubriques.SelectMany(r => (r.Onglets ?? []).Prepend(r)).DistinctBy(e => e.Adresse.ToLowerInvariant()).ToList();

    /// <summary>Rubrique du menu latéral qui contient l'écran du chemin (elle-même ou un de ses onglets) ; null sinon.</summary>
    public static EcranDomaine? Rubrique(Domaine? domaine, string? chemin)
    {
        var c = Chemin(chemin) is { Length: 0 } ? "officines" : Chemin(chemin);
        return domaine?.Rubriques.FirstOrDefault(r => Egal(r.Adresse, c) || (r.Onglets ?? []).Any(o => Egal(o.Adresse, c)));
    }

    /// <summary>Onglets à afficher au-dessus de l'écran : ceux de sa rubrique, s'il y en a au moins deux.</summary>
    public static IReadOnlyList<EcranDomaine> Onglets(Domaine? domaine, string? chemin) =>
        Rubrique(domaine, chemin)?.Onglets is { Count: > 1 } o ? o : [];

    /// <summary>Menu latéral du domaine : seulement sur un écran de premier niveau d'un domaine à plusieurs rubriques (rubrique ou un de
    /// ses onglets ; la fiche d'une officine porte son propre menu de rubriques).</summary>
    public static bool MenuLateral(Domaine? domaine, string? chemin) => domaine is { Rubriques.Count: > 1 } && Rubrique(domaine, chemin) is not null;

    /// <summary>Fil d'Ariane de l'éditeur : domaine, puis écran (et fiche d'une officine). Vide sur l'écran d'arrivée d'un domaine.</summary>
    public static IReadOnlyList<Miette> FilEditeur(string? chemin)
    {
        var c = Chemin(chemin);
        if (DomaineEditeur(c) is not { } d || c.Length == 0 || Egal(c, d.Adresse)) return [];
        var racine = new Miette(d.Libelle, d.Adresse);
        if (Rubrique(d, c) is { } rubrique)
        {
            // Écran d'arrivée de la rubrique : domaine › rubrique ; onglet : domaine › rubrique › écran (la rubrique de même adresse
            // que le domaine, « Officines › Officines », n'est pas répétée)
            if (Egal(rubrique.Adresse, c)) return [racine, new(rubrique.Libelle, null)];
            var ecran = rubrique.Onglets!.First(o => Egal(o.Adresse, c));
            return Egal(rubrique.Adresse, d.Adresse) ? [racine, new(ecran.Libelle, null)] : [racine, new(rubrique.Libelle, rubrique.Adresse), new(ecran.Libelle, null)];
        }
        var morceaux = c.Split('/');
        if (d.Cle == "officines" && morceaux.Length == 2 && Egal(morceaux[0], "legeres") && Egal(morceaux[1], "nouvelle"))
            return [racine, new("Version légère", "legeres"), new("Créer une officine légère", null)];
        if (d.Cle == "officines" && morceaux.Length >= 2 && Egal(morceaux[0], "officines"))
        {
            if (Egal(morceaux[1], "nouvelle")) return [racine, new("Créer une officine", null)];
            if (Guid.TryParseExact(morceaux[1], "D", out var id))
            {
                var fiche = new Miette("Fiche de l'officine", $"officines/{id:D}");
                if (morceaux.Length == 2) return [racine, fiche with { Adresse = null }];
                return [racine, fiche, new(morceaux[2].ToLowerInvariant() switch
                {
                    "nouveau-code" => "Nouveau code d'activation",
                    "code-affiche" => "Code d'activation",
                    "revoquer-certificat" => "Révoquer le certificat",
                    "revoquer-serveur" => "Révoquer le serveur",
                    "agrement" => "N° d'agrément",
                    _ => "Écran",
                }, null)];
            }
        }
        if (d.Cle == "comptes" && morceaux.Length == 2) return [racine, new("Mots de passe provisoires", null)];
        if (d.Cle == "vitrine" && morceaux.Length == 2)
            return [racine, new(morceaux[1].ToLowerInvariant() switch
            {
                "affiche" => "Affiche", "chartes" => "Charte de publication", "cles" => "Clés de signature", "diffusion" => "Diffusion",
                "envois" => "Envois à la vitrine", "exclusions" => "Exclusions", "feries" => "Jours fériés", "mentions" => "Mentions légales",
                "officines" => "Officines", "seuils" => "Seuils", _ => "Écran",
            }, null)];
        return [racine, new("Écran", null)];
    }

    private static Domaine? Chercher(IReadOnlyList<Domaine> domaines, string c) =>
        domaines.SelectMany(d => d.Chemins.Select(p => (d, p)))
            .Where(x => Egal(c, x.p) || c.StartsWith(x.p + "/", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.p.Length).Select(x => x.d).FirstOrDefault();

    private static string Chemin(string? chemin) => (chemin ?? "").Trim('/');

    private static bool Egal(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
