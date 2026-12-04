namespace Pharma.Cloud.Web.Donnees;

/// <summary>Une étape d'un état vide : texte, adresse relative (balise base « / ») si elle est cliquable, faite ou à faire.</summary>
public sealed record EtapeVide(string Libelle, string? Adresse = null, bool Faite = false);

/// <summary>État vide qui dit pourquoi la liste est vide et quoi faire maintenant : titre, raison, 0 à 3 étapes dans l'ordre.</summary>
public sealed record ContenuVide(string Titre, string Raison, IReadOnlyList<EtapeVide> Etapes);

/// <summary>
/// États vides des écrans du central (proposition de design n° 2, décision du titulaire du 2026-11-29) : au lieu d'une phrase négative,
/// la raison et 1 à 3 étapes cliquables, dans l'ordre (signer la charte, rejoindre ou créer un réseau, inviter). Règle pure, testée :
/// les adresses sont celles d'écrans du titulaire de la liste fermée (ControleAcces), jamais un texte saisi ; une étape déjà faite
/// (charte signée) reste affichée, cochée, sans lien.
/// </summary>
public static class EtatsVides
{
    private static string Officine(Guid id) => $"mes-officines/{id}";

    private static EtapeVide Charte(Guid id, bool signee) =>
        signee ? new("Charte des réseaux signée", null, true) : new("Lire et signer la charte des réseaux", $"{Officine(id)}/charte");

    /// <summary>Contexte d'un état vide « sans réseau d'entraide » : propose, signalements, plaintes ou liste des réseaux.</summary>
    public static ContenuVide SansReseauEntraide(Guid id, bool charteSignee, string contexte) => new(
        "Pas encore de réseau d'entraide pour cette officine",
        contexte switch
        {
            "votes" => "Les votes ne concernent que les réseaux d'entraide de l'officine.",
            "signalements" => "Les signalements et les membres sont ceux de vos réseaux d'entraide.",
            _ => "Un réseau d'entraide est nommé par ses membres ; on y entre si tous les membres acceptent. Pour commencer :",
        },
        [
            Charte(id, charteSignee),
            new("Rejoindre un réseau public", $"{Officine(id)}/entraide-liste"),
            new("Entrer un code d'invitation ou créer son propre réseau", $"{Officine(id)}/entraide?onglet=nouveau"),
        ]);

    public static ContenuVide AucuneDemande(Guid id) => new(
        "Aucune demande d'entrée",
        "Une demande arrive quand une officine veut entrer dans l'un de vos réseaux, ou part quand vous en faites une (30 derniers jours).",
        [
            new("Voir mes réseaux d'entraide", $"{Officine(id)}/entraide"),
            new("Chercher un réseau public où entrer", $"{Officine(id)}/entraide-liste"),
        ]);

    public static ContenuVide AucunReseauPublic(Guid id, bool recherche) => recherche
        ? new("Aucun réseau public pour cette recherche",
            "La recherche porte sur l'intitulé ; les réseaux privés n'apparaissent jamais dans cette liste.",
            [new("Effacer la recherche", $"{Officine(id)}/entraide-liste"), new("Créer son propre réseau", $"{Officine(id)}/entraide?onglet=nouveau")])
        : new("Aucun réseau d'entraide public",
            "Les réseaux privés n'apparaissent jamais dans cette liste.",
            [new("Créer le premier réseau", $"{Officine(id)}/entraide?onglet=nouveau")]);

    public static ContenuVide AucunVote(Guid id) => new(
        "Aucun vote ouvert ni clos depuis 30 jours",
        "Un vote s'ouvre quand un membre le propose : expulsion d'un membre, nouvel intitulé ou nouvelle visibilité du réseau.",
        [new("Proposer un vote", $"{Officine(id)}/entraide-votes?onglet=proposer")]);

    public static ContenuVide AucunSignalement(Guid id) => new(
        "Aucun signalement depuis 90 jours",
        "Un signalement note l'un de ces faits : limites de recherches dépassées, essais de quantités successifs, recherches sans être consultable.",
        [new("Voir les votes des réseaux", $"{Officine(id)}/entraide-votes"), new("Voir les plaintes", $"{Officine(id)}/entraide-votes?onglet=plaintes")]);

    public static ContenuVide AucunePlainte(Guid id, bool peutPorter) => new(
        "Aucune plainte",
        "Ni déposée par votre officine, ni confirmée contre elle. Une plainte se fonde sur des faits vérifiables dans les journaux du central.",
        peutPorter ? [new("Porter plainte contre un membre", $"{Officine(id)}/entraide-votes?onglet=plaintes#t-plainte")] : []);

    public static ContenuVide AucunAutreMembre(Guid id) => new(
        "Aucun autre membre dans vos réseaux d'entraide",
        "Une plainte vise un autre membre d'un de vos réseaux.",
        [new("Inviter une pharmacie dans un réseau", $"{Officine(id)}/entraide")]);

    /// <summary>Panneau « Quitter un réseau » sans réseau rejoint : la charte d'abord, puis le choix d'un réseau.</summary>
    public static ContenuVide AucunReseauDefautRejoint(Guid id, bool charteSignee, bool unReseauDisponible)
    {
        var etapes = new List<EtapeVide> { Charte(id, charteSignee) };
        if (unReseauDisponible) etapes.Add(new("Entrer dans un réseau", $"{Officine(id)}/reseaux#niveau-adhesion"));
        return new("Aucun réseau par défaut rejoint",
            "L'entrée est facultative, réseau par réseau, après la signature de la charte pour cette officine.", etapes);
    }

    /// <summary>Panneau « Entrer dans un réseau » sans réseau à rejoindre : tous rejoints, ou localisation à compléter sur le poste.</summary>
    public static ContenuVide AucunReseauARejoindre(bool tousRejoints) => new(
        "Aucun autre réseau à rejoindre",
        tousRejoints
            ? "Tous les réseaux par défaut proposés à l'officine sont déjà rejoints."
            : "Les réseaux indisponibles se déduisent de la localisation saisie sur le poste de l'officine (Administration › Réseau d'officines).",
        []);

    public static ContenuVide AucuneOfficine() => new(
        "Aucune officine rattachée à votre compte",
        "Les officines, leurs réseaux et leur journal s'ouvrent une fois l'officine rattachée avec le code donné par son poste.",
        [
            new("Obtenir le code sur le poste de l'officine (Administration › Synchronisation › Accès à distance)"),
            new("Rattacher une officine", "rattacher"),
        ]);

    public static ContenuVide AucunNomRefuse(bool filtre) => new(
        "Aucun nom refusé" + (filtre ? " pour ce filtre" : ""),
        filtre
            ? "Aucun nom de la liste ne correspond au filtre choisi."
            : "Aucun intitulé de réseau d'entraide n'est écarté pour le moment (marques, laboratoires, grossistes, mots injurieux).",
        filtre ? [new("Effacer le filtre", "noms-refuses")] : [new("Ajouter un nom (formulaire ci-dessus)", "noms-refuses#libelle")]);

    public static ContenuVide AucuneVersionReference() => new(
        "Aucune version de la référence publiée",
        "Les officines ne sont comparées à aucune référence tant qu'une première version n'est pas publiée.",
        [new("Publier la première version (formulaire ci-dessus)", "reference-referentiels#source")]);

    // ---- Tracodex Qarib (scripts centraux 080 et 083, éditeur) ----

    public static ContenuVide AucuneOfficineVitrine(bool filtre) => new(
        "Aucune officine" + (filtre ? " pour ce filtre" : ""),
        filtre ? "Aucune officine ne correspond au filtre choisi." : "Aucune officine n'est inscrite au serveur central.",
        filtre ? [new("Effacer le filtre", "vitrine/officines")] : [new("Voir les officines du central", "officines")]);

    public static ContenuVide AucuneExclusion(bool filtre) => new(
        "Aucune exclusion" + (filtre ? " pour ce filtre" : ""),
        filtre ? "Aucune exclusion ne correspond au filtre choisi." : "Aucune officine n'a été retirée de Tracodex Qarib par l'éditeur.",
        filtre ? [new("Voir toutes les exclusions", "vitrine/exclusions")] : [new("Exclure une officine (depuis la liste des officines)", "vitrine/officines")]);

    public static ContenuVide AucunEnvoi() => new(
        "Aucun envoi à la vitrine",
        "Le serveur central n'a encore envoyé aucun instantané : le service d'envoi est inactif tant que l'adresse de la vitrine n'est pas réglée, ou rien n'a changé.",
        [new("Voir l'interrupteur", "vitrine")]);

    public static ContenuVide AucunFerie(int? annee) => new(
        "Aucun jour férié" + (annee is { } a ? $" en {a}" : " cette année"),
        "Les dates des fêtes religieuses changent chaque année : l'éditeur les ajoute ici ; l'officine choisit seulement « fermée les jours fériés » ou « horaires normaux ».",
        [new("Ajouter un jour férié", "vitrine/feries?fenetre=ajouter")]);

    // ---- Tracodex Qarib « ordonnance et réservation » (scripts centraux 091 et 092, lot C7, éditeur) ----

    public static ContenuVide AucuneVersionCharteQarib() => new(
        "Aucune version de la charte Qarib",
        "L'étape « ordonnance et réservation » ne peut pas s'ouvrir tant que la version 1 de la charte n'est pas publiée par l'éditeur, en trois langues.",
        [new("Publier la version 1 (bouton « Publier une version »)", "patients/charte?fenetre=publier"), new("Voir l'interrupteur", "patients")]);

    public static ContenuVide AucunSignalementQarib(bool filtre) => new(
        "Aucun signalement" + (filtre ? " pour ce filtre" : ""),
        filtre ? "Aucun signalement ne correspond à l'état choisi." : "Aucun pharmacien n'a signalé d'ordonnance : un signalement suspend aussitôt le compte du patient jusqu'à votre décision.",
        filtre ? [new("Voir tous les signalements", "patients/signalements")] : [new("Voir l'interrupteur", "patients")]);

    public static ContenuVide AucunRecoursQarib(bool filtre) => new(
        "Aucun recours" + (filtre ? " pour ce filtre" : ""),
        filtre ? "Aucun recours ne correspond à l'état choisi." : "Aucun patient n'a déposé de recours contre une suspension, un blocage ou une clôture.",
        filtre ? [new("Voir tous les recours", "patients/recours")] : [new("Voir les sanctions", "patients/sanctions")]);

    public static ContenuVide AucuneSanctionQarib(bool filtre) => new(
        "Aucune sanction" + (filtre ? " pour ce type" : ""),
        filtre ? "Aucune sanction de ce type n'est enregistrée." : "Aucun compte patient n'est suspendu, bloqué ou clos. Les rappels et derniers avertissements se choisissent dans le filtre.",
        filtre ? [new("Voir les trois types principaux", "patients/sanctions")] : [new("Voir les signalements", "patients/signalements")]);

    public static ContenuVide RelaisVideQarib() => new(
        "Aucun message dans le relais",
        "Le relais n'a encore rien à envoyer au service patient : il se remplit dès qu'un dossier, un code, une sanction ou une réponse part vers lui.",
        [new("Voir l'interrupteur", "patients")]);
}

/// <summary>Une étape de la ligne « Localisation › Charte › Réseaux ».</summary>
public sealed record EtapeEntree(int Numero, string Libelle, string? Adresse, EtatEtape Etat);

public enum EtatEtape { AVenir, Courante, Faite }

/// <summary>
/// Ligne d'étapes pour entrer dans un réseau (proposition de design n° 3) : 1. localisation (saisie sur le poste, état reçu par le
/// central), 2. charte, 3. réseaux. La première étape non faite est la courante. Règle pure, testée.
/// </summary>
public static class ParcoursEntree
{
    /// <summary>Lit l'état dans les lignes de cloud_ecran_titulaire_reseaux (une par niveau) ; liste vide si l'ouverture a été refusée.</summary>
    public static IReadOnlyList<EtapeEntree> Depuis(Guid id, TableEcran reseaux, bool charteSignee, string pageCourante)
    {
        if (reseaux.Lignes.Count == 0) return [];
        var indisponibles = reseaux.Lignes.Select(l => reseaux.Valeur(l, "indisponible") as string).Where(x => x is not null).ToList();
        var rejoints = reseaux.Lignes.Count(l => reseaux.Valeur(l, "adherent") is true);
        return Calculer(id, !indisponibles.Contains("wilaya"), !indisponibles.Contains("commune"), charteSignee, rejoints, pageCourante);
    }

    public static IReadOnlyList<EtapeEntree> Calculer(Guid id, bool wilayaConnue, bool communeConnue, bool charteSignee, int reseauxRejoints, string pageCourante)
    {
        var localisation = !wilayaConnue ? "Localisation à renseigner sur le poste"
            : communeConnue ? "Localisation" : "Localisation (commune à renseigner sur le poste)";
        var etapes = new List<(string Libelle, string? Adresse, bool Faite)>
        {
            (localisation, null, wilayaConnue),
            (charteSignee ? "Charte signée" : "Charte à signer", pageCourante == "charte" ? null : $"mes-officines/{id}/charte", charteSignee),
            (reseauxRejoints > 0 ? $"Réseaux ({reseauxRejoints} rejoint{(reseauxRejoints > 1 ? "s" : "")})" : "Choisir ses réseaux",
                pageCourante == "reseaux" ? null : $"mes-officines/{id}/reseaux", reseauxRejoints > 0),
        };
        var premiere = etapes.FindIndex(e => !e.Faite);
        return etapes.Select((e, i) => new EtapeEntree(i + 1, e.Libelle, e.Adresse, e.Faite ? EtatEtape.Faite : i == premiere ? EtatEtape.Courante : EtatEtape.AVenir)).ToList();
    }
}
