namespace Pharma.Cloud.Web.Donnees;

/// <summary>Ce que le résumé des réseaux (script 056, fonction cloud_ecran_titulaire_reseaux_resume) dit d'une officine du compte.</summary>
public sealed record ResumeOfficine(Guid Id, string Libelle, bool Acces, bool CharteASigner, int Demandes, int Votes);

/// <summary>Une action en attente, toutes officines confondues : nombre, libellé accordé au nombre, tuile qui mène à son écran.</summary>
public sealed record ActionAFaire(string Cle, int Nombre, string Libelle, string Note, LienTuile Lien, string Bouton);

/// <summary>
/// Carte « À faire » de l'accueil du titulaire (proposition de design n° 1, décision du 2026-11-29) : chartes à signer, demandes
/// d'entrée à traiter, votes ouverts, de toutes ses officines. Aucune requête de plus que la page « Réseaux » (même fonction, script
/// 056) ; règle pure, testée. Une tuile mène à l'écran de l'unique officine concernée, sinon à la page « Réseaux » (une ligne par
/// officine, avec ses liens directs). Une officine dont le droit « Réseaux d'officines » n'est pas accordé n'a aucun compte (la base
/// ne rend aucun chiffre) : elle est comptée à part, jamais comme « rien à faire ».
/// </summary>
public static class AFaire
{
    public const string PageReseaux = "reseaux";

    public static IReadOnlyList<ResumeOfficine> Lire(TableEcran t) => t.Lignes
        .Where(l => t.Valeur(l, "id") is Guid)
        .Select(l => new ResumeOfficine(
            (Guid)t.Valeur(l, "id")!,
            t.Valeur(l, "libelle") as string ?? "",
            t.Valeur(l, "acces") is true,
            t.Valeur(l, "acces") is true && t.Valeur(l, "charte_version") is not null && t.Valeur(l, "charte_signee_le") is null,
            t.Valeur(l, "demandes_a_traiter") is int d ? d : 0,
            t.Valeur(l, "votes_ouverts") is int v ? v : 0))
        .ToList();

    /// <summary>Les trois actions, dans l'ordre de la carte (y compris à zéro : la tuile reste, avec « rien à faire »).</summary>
    public static IReadOnlyList<ActionAFaire> Calculer(IReadOnlyList<ResumeOfficine> officines)
    {
        var avecAcces = officines.Where(o => o.Acces).ToList();
        var chartes = avecAcces.Where(o => o.CharteASigner).ToList();
        var demandes = avecAcces.Where(o => o.Demandes > 0).ToList();
        var votes = avecAcces.Where(o => o.Votes > 0).ToList();
        return
        [
            Action("charte", chartes.Count, chartes, "charte à signer", "chartes à signer", "Signer", o => $"mes-officines/{o.Id}/charte",
                "la charte des réseaux de"),
            Action("demandes", demandes.Sum(o => o.Demandes), demandes, "demande d'entrée", "demandes d'entrée", "Répondre",
                o => $"mes-officines/{o.Id}/entraide?onglet=demandes", "les demandes d'entrée de"),
            Action("votes", votes.Sum(o => o.Votes), votes, "vote ouvert", "votes ouverts", "Voter", o => $"mes-officines/{o.Id}/entraide-votes",
                "les votes de"),
        ];
    }

    /// <summary>Nombre d'actions en attente (somme des trois tuiles).</summary>
    public static int Total(IReadOnlyList<ActionAFaire> actions) => actions.Sum(a => a.Nombre);

    /// <summary>Officines sans le droit « Réseaux d'officines » : leurs réseaux ne sont pas comptés dans la carte.</summary>
    public static int SansDroit(IReadOnlyList<ResumeOfficine> officines) => officines.Count(o => !o.Acces);

    private static ActionAFaire Action(string cle, int nombre, List<ResumeOfficine> concernees, string singulier, string pluriel, string bouton,
        Func<ResumeOfficine, string> adresse, string ouvre)
    {
        var libelle = nombre > 1 ? pluriel : singulier;
        if (nombre == 0)
            return new(cle, 0, libelle, "rien à faire", new(PageReseaux, "Ouvre « Réseaux » : l'état des réseaux de chacune de vos officines"), bouton);
        return concernees.Count == 1
            ? new(cle, nombre, libelle, concernees[0].Libelle, new(adresse(concernees[0]), $"Ouvre {ouvre} {concernees[0].Libelle}"), bouton)
            : new(cle, nombre, libelle, $"{concernees.Count} officines", new(PageReseaux, "Ouvre « Réseaux » : une ligne par officine, avec ses liens directs"), bouton);
    }
}
