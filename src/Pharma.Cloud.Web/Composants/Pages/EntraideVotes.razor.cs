using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Pharma.Cloud.Web.Composants.Partages;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Composants.Pages;

/// <summary>
/// Logique de l'écran des votes, signalements, plaintes et fautes graves d'un réseau d'entraide (refonte du central, 2026-12-02 :
/// séparée du balisage, EntraideVotes.razor, qui ne garde que l'affichage).
/// </summary>
public partial class EntraideVotes
{
    [Parameter] public Guid Id { get; set; }
    [CascadingParameter] private HttpContext? Contexte { get; set; }
    [SupplyParameterFromQuery(Name = "onglet")] private string? OngletDemande { get; set; }
    [SupplyParameterFromQuery(Name = "erreur")] private string? Erreur { get; set; }
    [SupplyParameterFromQuery(Name = "ok")] private string? Ok { get; set; }
    [SupplyParameterFromQuery(Name = "s")] private string? Sref { get; set; }

    // Revue I7 : saisie du formulaire refusé (ou de « Envoyer un code »), relue du serveur ; jamais dans l'adresse
    private SaisieLue Saisie { get; set; } = SaisieLue.Aucune;
    private string RetourPage => $"/mes-officines/{Id}/entraide-votes?onglet={Onglet}";
    /// <summary>Fenêtre ouverte (« voter », « repondre », « plainte », « faute ») et vote choisi sur sa ligne ; la saisie revenue du serveur la rouvre aussi.</summary>
    [SupplyParameterFromQuery(Name = "fenetre")] private string? Fenetre { get; set; }
    [SupplyParameterFromQuery(Name = "vote")] private long? VoteDemande { get; set; }
    private string AvecFenetre(string fenetre, long? vote) => $"{RetourPage}&fenetre={fenetre}{(vote is { } v ? $"&vote={v}" : "")}";

    private TableEcran Charte { get; set; } = TableEcran.Vide;
    private TableEcran Reseaux { get; set; } = TableEcran.Vide;
    private TableEcran Votes { get; set; } = TableEcran.Vide;
    private TableEcran Signalements { get; set; } = TableEcran.Vide;
    private TableEcran Plaintes { get; set; } = TableEcran.Vide;
    private TableEcran Fautes { get; set; } = TableEcran.Vide;
    private List<(string Intitule, TableEcran Table, object?[] Ligne)> Membres { get; } = [];

    private string Onglet => OngletDemande is "proposer" or "signalements" or "plaintes" or "fautes" ? OngletDemande : "votes";
    // La base ne rend aucune ligne si l'ouverture est refusée (rattachement retiré, droit « ordres » absent : noté au journal)
    private bool Refuse => Charte.Lignes.Count == 0;
    private bool CharteSignee => Charte.Lignes.Count > 0 && Charte.Valeur(Charte.Lignes[0], "signee_le") is not null;
    private int VotesOuverts => Votes.Lignes.Count(l => Votes.Valeur(l, "statut") is "ouvert");

    private List<(long Vote, string Libelle)> AVoter => Votes.Lignes.Where(l => Votes.Valeur(l, "peut_voter") is true)
        .Select(l => ((long)Votes.Valeur(l, "vote_id")!, $"{Votes.Valeur(l, "intitule")} · {Objet(l)}")).ToList();

    private List<(long Vote, string Libelle)> ARepondre => Votes.Lignes
        .Where(l => Votes.Valeur(l, "vise_moi") is true && Votes.Valeur(l, "statut") is "ouvert" && Votes.Valeur(l, "reponse") is null)
        .Select(l => ((long)Votes.Valeur(l, "vote_id")!, $"{Votes.Valeur(l, "intitule")} · échéance {Rubriques.Afficher("echeance", Votes.Valeur(l, "echeance"))}")).ToList();

    private List<(Guid Officine, string Libelle)> AutresMembres => Membres.Where(m => m.Table.Valeur(m.Ligne, "moi") is false)
        .Select(m => ((Guid)m.Table.Valeur(m.Ligne, "officine_id")!, $"{m.Table.Valeur(m.Ligne, "pharmacie")} ({m.Intitule})")).ToList();

    private object? SuspenduJusquAu => Plaintes.Lignes.Count > 0 ? Plaintes.Valeur(Plaintes.Lignes[0], "plaintes_suspendues_jusqu_au") : null;

    // Script central 074 : objet en une phrase, demandeur (masqué par la base pour une expulsion), motif et faits reprochés, écrits par la base
    private string Objet(object?[] l) => Votes.Valeur(l, "objet_libelle") as string ?? "";

    private string Demandeur(object?[] l) => Votes.Valeur(l, "demandeur") as string ?? "—";

    private string Motif(object?[] l) => (Votes.Valeur(l, "motif_vote") as string, Votes.Valeur(l, "faits") as string) switch
    {
        ({ } m, { } f) => $"{m} : {f}",
        ({ } m, null) => m,
        (null, { } f) => f,
        _ => "—",
    };

    // Texte long : coupé à l'écran (une ou deux lignes), entier dans l'infobulle (title)
    private static string Tronquer(string? texte, int max = 110) =>
        string.IsNullOrEmpty(texte) ? "—" : texte.Length <= max ? texte : texte[..(max - 1)].TrimEnd(' ', ':', ';', ',', '.') + "…";

    private string EtatVote(object?[] l) => Votes.Valeur(l, "statut") switch
    {
        "ouvert" => "Ouvert (résultat à l'échéance)",
        "adopte" => $"Adopté{Decompte(l)}",
        "rejete" => $"Rejeté{Decompte(l)}",
        "annule" => "Annulé",
        var s => s as string ?? "",
    };

    // Script central 059 (F4) : sous 4 votants possibles la base ne rend aucun décompte (pour, contre et abstentions NULL) : « adopté » ou « rejeté » seulement
    private string Decompte(object?[] l) =>
        Votes.Valeur(l, "pour") is int pour && Votes.Valeur(l, "contre") is int contre && Votes.Valeur(l, "abstentions") is int abstentions
            ? $" : {pour} pour, {contre} contre, {abstentions} abst." + (Votes.Valeur(l, "votants_possibles") is int possibles ? $" / {possibles}" : "")
            : "";

    private static string EtatFaute(string? statut) => statut switch
    {
        "ouverte" => "En attente de l'éditeur",
        "prouvee" => "Prouvée : vote d'expulsion ouvert",
        "non_prouvee" => "Non prouvée : demande refusée",
        _ => statut ?? "",
    };

    private static string Regle(string? regle) => regle switch
    {
        "limites" => "Limites dépassées",
        "essais_quantites" => "Essais de quantités",
        "sans_reciprocite" => "Sans réciprocité",
        "plainte" => "Plainte confirmée",
        _ => regle ?? "",
    };

    private static string Palier(string? palier) => palier switch
    {
        "rappel" => "Rappel à l'ordre",
        "suspension" => "Recherches suspendues 7 jours",
        "vote" => "Vote d'expulsion",
        "dossier" => "Dossier soumis à l'éditeur",
        _ => palier ?? "",
    };

    private static string Resultat(string? resultat) => resultat switch
    {
        "confirmee" => "Confirmée",
        "infirmee" => "Infirmée",
        "non_verifiable" => "Non vérifiable",
        _ => resultat ?? "",
    };

    // Code → nom des wilayas (script central 090) : « 16 · Alger » dans les cellules
    private IReadOnlyDictionary<string, string> Wilayas = new Dictionary<string, string>();

    protected override async Task OnInitializedAsync()
    {
        Saisie = Saisies.Lire(Sref, Contexte);
        if (Contexte?.EmpreinteJeton() is not { } jeton) return;
        Wilayas = await Depot.WilayasAsync(jeton, Contexte.RequestAborted);
        var ct = Contexte.RequestAborted;
        Charte = await Depot.TitulaireCharteAsync(jeton, Id, ct);
        if (Refuse) return;
        Reseaux = await Depot.EntraideReseauxAsync(jeton, Id, ct);
        Votes = await Depot.ReseauVotesAsync(jeton, Id, ct);
        if (Onglet is "proposer" or "signalements" or "plaintes" or "fautes")
        {
            foreach (var r in Reseaux.Lignes)
            {
                var t = await Depot.ReseauMembresAsync(jeton, Id, (Guid)Reseaux.Valeur(r, "reseau_id")!, ct);
                Membres.AddRange(t.Lignes.Select(l => ((string)Reseaux.Valeur(r, "intitule")!, t, l)));
            }
        }
        if (Onglet == "signalements") Signalements = await Depot.ReseauSignalementsAsync(jeton, Id, ct);
        if (Onglet == "plaintes") Plaintes = await Depot.ReseauPlaintesAsync(jeton, Id, ct);
        if (Onglet == "fautes") Fautes = await Depot.ReseauFautesAsync(jeton, Id, ct);
    }
}
