using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;

namespace Pharma.Application.Stock;

// =====================================================================================================================================
// Lot 6 H2-4 (« go all H2 » du 2026-12-11, scripts 236 et central 124) : règlements en argent et échanges hors demande avec une officine
// LÉGÈRE reliée (relation acceptée). Q4 : déclaré par l'un, confirmé par l'autre ; seuls les mouvements confirmés entrent dans le solde de
// la légère au central. Au poste, rien ne change dans le registre local (ajout seul) : la relève annonce au central les règlements et
// échanges hors demande enregistrés pour une fiche reliée, puis relit l'état de chaque mouvement. Un règlement déclaré par la légère se
// confirme en enregistrant le même règlement au poste (même sens, même montant : le central les rapproche) ; il se conteste avec une
// raison. La valeur d'une remise de la légère se conteste pendant 30 jours. Aucun patient, aucun employé n'est envoyé.
// =====================================================================================================================================

/// <summary>Règlement local d'une fiche reliée à annoncer (sens vu du poste : recu, verse ; AnnuleRef : règlement local annulé par celui-ci).</summary>
public sealed record ReglementLegereAAnnoncer(long Id, long ConfrereId, Guid Legere, string Sens, string Mode, decimal Montant, string? Reference, long? AnnuleRef);

/// <summary>Produit d'un échange hors demande (péremption AAAA-MM-JJ).</summary>
public sealed record LigneEchangeLegere(string Produit, string? NumEnregistrement, string? Lot, string? Peremption, int Quantite, decimal Prix);

/// <summary>Échange local hors demande d'une fiche reliée à annoncer (sens vu du poste : donne, recu).</summary>
public sealed record EchangeLegereAAnnoncer(long Id, long ConfrereId, Guid Legere, string Numero, string Sens, decimal Valeur, IReadOnlyList<LigneEchangeLegere> Lignes);

/// <summary>Contestation décidée au poste, à transmettre.</summary>
public sealed record DecisionLegereATransmettre(long Id, string Nature, Guid CentralId, string Raison);

/// <summary>Mouvement lu au central (sens vu du poste). DeclarePar : poste ou legere ; Etat : annonce, confirme, conteste, annule.</summary>
public sealed record MouvementLegereCentral(string Nature, Guid Id, Guid Legere, string? LegereNom, string Sens, string? Mode, decimal Montant, string? Reference,
    string DeclarePar, string Etat, string? Raison, long? PosteRef, string? DemandeNumero, DateTime DeclareLeUtc, DateTime ModifieLeUtc);

/// <summary>Mouvement vu au poste. AConfirmer : règlement déclaré par la légère, sans réponse ; Contestable : à confirmer, ou remise de moins de 30 jours.</summary>
public sealed record MouvementLegereLocal(long Id, string Nature, long ConfrereId, string Confrere, string DeclarePar, string Sens, string? Mode, decimal Montant,
    string? Reference, string? DemandeNumero, string Etat, string? Raison, bool DecisionEnAttente, DateTime DeclareLe, bool AConfirmer, bool Contestable);

/// <summary>Client HTTP du central pour les mouvements avec les officines légères (routes /api/v1/confreres/legeres).</summary>
public interface IClientLegeresCentral
{
    Task<(string Statut, Guid? Id)> AnnoncerReglementAsync(string adresse, ReglementLegereAAnnoncer r, CancellationToken ct = default);
    Task<(string Statut, Guid? Id)> AnnoncerEchangeAsync(string adresse, EchangeLegereAAnnoncer e, CancellationToken ct = default);
    Task<string> TraiterAsync(string adresse, Guid id, string nature, string decision, string? raison, long? reference, CancellationToken ct = default);
    Task<IReadOnlyList<MouvementLegereCentral>> MouvementsAsync(string adresse, DateTime? depuisUtc, CancellationToken ct = default);
}

/// <summary>Dépôt local (script 236).</summary>
public interface IMouvementsLegeres
{
    /// <summary>Vrai quand une fiche est reliée à une légère (relation acceptée) ou qu'un mouvement est connu : la relève les suit.</summary>
    Task<bool> ASuivreAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ReglementLegereAAnnoncer>> ReglementsAAnnoncerAsync(int limite, CancellationToken ct = default);
    Task<IReadOnlyList<EchangeLegereAAnnoncer>> EchangesAAnnoncerAsync(int limite, CancellationToken ct = default);
    /// <summary>Résultat d'une annonce : lien avec le central (ok, confirme, annule) ou refus noté avec sa raison (les autres statuts).</summary>
    Task NoterAnnonceAsync(string nature, long localId, long confrereId, string statut, Guid? centralId, string sens, string? mode, decimal montant,
        string? reference, CancellationToken ct = default);
    Task<IReadOnlyList<DecisionLegereATransmettre>> DecisionsAsync(int limite, CancellationToken ct = default);
    /// <summary>Décision transmise (ok : état mis à jour) ou devenue sans objet (autre statut) : effacée.</summary>
    Task NoterDecisionAsync(long id, string statut, CancellationToken ct = default);
    Task<DateTime?> CurseurAsync(CancellationToken ct = default);
    /// <summary>Applique la file (création ou mise à jour par id du central) et avance le curseur ; rend le nombre de lignes changées.</summary>
    Task<int> AppliquerAsync(IReadOnlyList<MouvementLegereCentral> mouvements, DateTime? curseur, CancellationToken ct = default);
    Task<Page<MouvementLegereLocal>> ListerAsync(bool aTraiter, DemandePage page, CancellationToken ct = default);
    Task<int> ATraiterAsync(CancellationToken ct = default);
    Task<MouvementLegereLocal?> LireAsync(long id, CancellationToken ct = default);
    Task ContesterAsync(long id, string raison, long utilisateurId, CancellationToken ct = default);
}

public static class RegleMouvementsLegeres
{
    public const string Reglement = "reglement", Echange = "echange";
    public const string Annonce = "annonce", Confirme = "confirme", Conteste = "conteste", Annule = "annule", Refuse = "refuse";
    public const int ParReleve = 20, RaisonMin = 3, RaisonMax = 300, JoursContestationRemise = 30;
    public static readonly string[] Etats = [Annonce, Confirme, Conteste, Annule];

    /// <summary>Raison montrée au poste quand le central ne prend pas une annonce.</summary>
    public static string RaisonRefus(string statut) => statut switch
    {
        "relation" => "Mise en relation avec l'officine légère retirée : mouvement gardé au poste seulement.",
        "service" => "Échanges suspendus pour l'officine légère : mouvement gardé au poste seulement.",
        "lignes" => "Produits de l'échange non transmissibles : mouvement gardé au poste seulement.",
        "fige" => "Officine légère passée au logiciel complet : ce mouvement est gelé au serveur central (hors du solde d'ouverture repris), gardé au poste seulement.",
        _ => "Mouvement refusé par le serveur central (" + statut + ") : gardé au poste seulement.",
    };

    /// <summary>Raison de contestation : 3 à 300 caractères, une ligne, sans balise.</summary>
    public static string ExigerRaison(string? raison)
    {
        var r = (raison ?? "").Trim();
        if (r.Length < RaisonMin || r.Length > RaisonMax || r.IndexOfAny(['<', '>', '\r', '\n']) >= 0)
            throw new RegleMetierException($"Indiquez la raison de la contestation ({RaisonMin} à {RaisonMax} caractères, sur une ligne).", "raison");
        return r;
    }

    public static string Libelle(string etat) => etat switch
    {
        Annonce => "à confirmer", Confirme => "confirmé", Conteste => "contesté", Annule => "annulé", Refuse => "non transmis", _ => etat,
    };
}

/// <summary>Écran Échanges › Règlements : mouvements avec les officines légères, contestation (droit stock.echanger).</summary>
public sealed class GererMouvementsLegeres(IMouvementsLegeres depot, IPermissionService droits, Caisse.ISignauxCaisse? signaux = null)
{
    public Task<Page<MouvementLegereLocal>> ListerAsync(bool aTraiter, DemandePage page, CancellationToken ct = default) => depot.ListerAsync(aTraiter, page, ct);

    public Task<int> ATraiterAsync(CancellationToken ct = default) => depot.ATraiterAsync(ct);

    public async Task ContesterAsync(long id, string? raison, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var r = RegleMouvementsLegeres.ExigerRaison(raison);
        var m = await depot.LireAsync(id, ct) ?? throw new RegleMetierException("Mouvement introuvable.");
        if (!m.Contestable) throw new RegleMetierException("Ce mouvement ne se conteste plus (déjà traité, ou remise de plus de 30 jours).", "raison");
        await depot.ContesterAsync(id, r, utilisateurId, ct);
        signaux?.Signaler(Caisse.SortesSignal.Confreres);
    }
}

/// <summary>Étape de la relève des confrères (15 s) : annonces, décisions, puis file des mouvements. Jamais bloquante pour les demandes.</summary>
public sealed class ReleverMouvementsLegeres(IMouvementsLegeres depot, IClientLegeresCentral client)
{
    public static readonly TimeSpan Chevauchement = TimeSpan.FromSeconds(2);

    public async Task<int> ExecuterAsync(string adresse, CancellationToken ct = default)
    {
        if (!await depot.ASuivreAsync(ct)) return 0;
        var changees = 0;
        foreach (var r in await depot.ReglementsAAnnoncerAsync(RegleMouvementsLegeres.ParReleve, ct))
        {
            var (statut, id) = await client.AnnoncerReglementAsync(adresse, r, ct);
            await depot.NoterAnnonceAsync(RegleMouvementsLegeres.Reglement, r.Id, r.ConfrereId, statut, id, r.Sens, r.Mode, r.Montant, r.Reference, ct);
            changees++;
        }
        foreach (var e in await depot.EchangesAAnnoncerAsync(RegleMouvementsLegeres.ParReleve, ct))
        {
            var (statut, id) = await client.AnnoncerEchangeAsync(adresse, e, ct);
            await depot.NoterAnnonceAsync(RegleMouvementsLegeres.Echange, e.Id, e.ConfrereId, statut, id, e.Sens, null, e.Valeur, e.Numero, ct);
            changees++;
        }
        foreach (var d in await depot.DecisionsAsync(RegleMouvementsLegeres.ParReleve, ct))
        {
            await depot.NoterDecisionAsync(d.Id, await client.TraiterAsync(adresse, d.CentralId, d.Nature, "contester", d.Raison, null, ct), ct);
            changees++;
        }
        var curseur = await depot.CurseurAsync(ct);
        var file = await client.MouvementsAsync(adresse, curseur is { } c ? c - Chevauchement : null, ct);
        if (file.Count > 0)
        {
            var plusRecent = file.Max(f => f.ModifieLeUtc);
            changees += await depot.AppliquerAsync(file, curseur is null || plusRecent > curseur ? plusRecent : curseur, ct);
        }
        return changees;
    }
}
