using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;

namespace Pharma.Application.Stock;

// =====================================================================================================================================
// Lot 6 H2-6 (« go all H2» du 2026-12-11, scripts 237 et central 127) : reprise des échanges de la version légère par le poste d'une
// officine passée au logiciel complet (MN3). Q12 : solde d'ouverture par confrère et historique en lecture, AUCUN mouvement de stock.
// La relève demande l'état au central tant qu'il n'est pas connu (aucune : officine jamais légère, la relève s'arrête là). Disponible :
// l'écran Échanges propose la reprise ; un employé qui a le droit « stock.echanger » la lance, une seule fois. Pour chaque confrère : fiche
// reliée (créée, ou fiche existante reliée), solde d'ouverture en règlement « reprise » (aucune caisse), historique en lecture ; puis la
// reprise est notée au central (nombres seulement). Aucun patient, aucun employé.
// =====================================================================================================================================

/// <summary>Confrère repris : officine au central, fiche, relation, solde d'ouverture (positif : le confrère doit à l'officine).</summary>
public sealed record ConfrereRepris(Guid Officine, string Nom, string? Telephone, string? WilayaCode, string? Commune, string? Relation, decimal Solde);

/// <summary>Ligne d'historique reprise (sens vu de l'officine).</summary>
public sealed record LigneReprise(Guid Id, Guid Confrere, string Nature, string Sens, DateTime LeUtc, string? Numero, decimal Montant, string Etat,
    string? Mode, string? Reference, string? Detail, string? Raison);

/// <summary>Reprise lue au central : statut ok, aucune, faite ou volume.</summary>
public sealed record RepriseCentrale(string Statut, IReadOnlyList<ConfrereRepris> Confreres, IReadOnlyList<LigneReprise> Historique);

/// <summary>État de la reprise au central. Geles (script central 129) : mouvements « à confirmer » ou « contestés », hors du solde d'ouverture.</summary>
public sealed record EtatRepriseCentral(string Statut, int? Confreres, int? Lignes, int? Geles = null);

/// <summary>État local : Etat null tant que la relève ne l'a pas lu ; aucune, disponible ou faite ; Geles : mouvements gelés (script 238).</summary>
public sealed record RepriseLocale(string? Etat, int? Confreres, int? Lignes, DateTime? FaiteLe, bool NoteeCentral, int? Geles = null);

/// <summary>Ligne de l'historique de la version légère au poste.</summary>
public sealed record LigneHistoriqueLegere(long Id, long ConfrereId, string Confrere, string Nature, string Sens, DateTime Le, string? Numero, decimal Montant,
    string Etat, string? Mode, string? Reference, string? Detail, string? Raison);

/// <summary>Résultat de la reprise au poste.</summary>
public sealed record RepriseFaite(int Confreres, int Lignes, int FichesCreees, bool NoteeCentral);

/// <summary>Client HTTP du central (routes /api/v1/confreres/legeres/reprise).</summary>
public interface IClientRepriseLegere
{
    Task<EtatRepriseCentral> EtatRepriseAsync(string adresse, CancellationToken ct = default);
    Task<RepriseCentrale> RepriseAsync(string adresse, CancellationToken ct = default);
    Task<string> NoterRepriseAsync(string adresse, int confreres, int lignes, CancellationToken ct = default);
}

/// <summary>Dépôt local (script 237).</summary>
public interface IRepriseLegere
{
    Task<RepriseLocale> LireAsync(CancellationToken ct = default);
    /// <summary>État lu au central (aucune ou disponible) et mouvements gelés ; jamais par-dessus une reprise faite.</summary>
    Task NoterEtatAsync(string etat, int? confreres, int? lignes, CancellationToken ct = default, int? geles = null);
    /// <summary>Fiches, soldes d'ouverture et historique, en une transaction ; rend le nombre de fiches créées. Refus si déjà faite.</summary>
    Task<int> AppliquerAsync(RepriseCentrale reprise, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task NoterCentralAsync(CancellationToken ct = default);
    Task<Page<LigneHistoriqueLegere>> HistoriqueAsync(long? confrereId, DemandePage page, CancellationToken ct = default);
}

public static class RegleRepriseLegere
{
    public const string Aucune = "aucune", Disponible = "disponible", Faite = "faite";
    /// <summary>Relation acceptée au central : la fiche reprise est reliée (demandes en ligne, script central 129).</summary>
    public const string RelationAcceptee = "acceptee";
    public const int LignesMax = 5000, ConfreresMax = 10000;
    public const string Commentaire = "Solde repris de la version légère";
    public static readonly string[] Etats = ["confirme", "annonce", "conteste", "annule"];

    /// <summary>Solde d'ouverture en règlement « reprise » : positif (le confrère doit) = versé ; négatif = reçu ; nul : aucune ligne.</summary>
    public static (string Sens, decimal Montant)? Ouverture(decimal solde) => solde switch
    {
        > 0 => ("verse", Math.Round(solde, 2)),
        < 0 => ("recu", Math.Round(-solde, 2)),
        _ => null,
    };

    /// <summary>Contrôles de la reprise rendue par le central (forme seulement : le central fait foi pour les montants).</summary>
    public static void Verifier(RepriseCentrale r)
    {
        if (r.Confreres.Count > ConfreresMax || r.Historique.Count > LignesMax)
            throw new RegleMetierException("Reprise trop volumineuse : voyez avec l'éditeur.");
        var officines = r.Confreres.Select(c => c.Officine).ToHashSet();
        if (officines.Count != r.Confreres.Count) throw new RegleMetierException("Reprise illisible (confrère en double) : voyez avec l'éditeur.");
        if (r.Confreres.Any(c => string.IsNullOrWhiteSpace(c.Nom) || Math.Abs(c.Solde) > 100_000_000m))
            throw new RegleMetierException("Reprise illisible (fiche ou solde d'un confrère) : voyez avec l'éditeur.");
        foreach (var l in r.Historique)
        {
            var sensOk = l.Nature switch
            {
                RegleMouvementsLegeres.Echange => l.Sens is "donne" or "recu" && l.Mode is null,
                RegleMouvementsLegeres.Reglement => l.Sens is "recu" or "verse" && l.Mode is "especes" or "cheque" or "virement" or "autre",
                _ => false,
            };
            if (!sensOk || !Etats.Contains(l.Etat) || l.Montant < 0 || !officines.Contains(l.Confrere))
                throw new RegleMetierException("Reprise illisible (ligne d'historique) : voyez avec l'éditeur.");
        }
    }

    /// <summary>Message de l'écran pour un statut du central autre que « ok ».</summary>
    public static string MessageStatut(string statut) => statut switch
    {
        Aucune => "Rien à reprendre : cette officine n'a pas utilisé la version légère.",
        Faite => "La reprise a déjà été faite.",
        "volume" => "Trop de lignes à reprendre (plus de 5 000) : l'éditeur fait la reprise avec vous.",
        _ => "Reprise impossible pour le moment (" + statut + ") : réessayez plus tard.",
    };
}

/// <summary>Écran Échanges : état et lancement de la reprise, historique en lecture (droit stock.echanger).</summary>
public sealed class ReprendreEchangesLegere(IRepriseLegere depot, IClientRepriseLegere client, IEnvoiSyncDepot sync, ICertificatSync certificat,
    IHorloge horloge, IPermissionService droits, Caisse.ISignauxCaisse? signaux = null)
{
    public Task<RepriseLocale> EtatAsync(CancellationToken ct = default) => depot.LireAsync(ct);

    public Task<Page<LigneHistoriqueLegere>> HistoriqueAsync(long? confrereId, DemandePage page, CancellationToken ct = default) =>
        depot.HistoriqueAsync(confrereId, page, ct);

    public async Task<RepriseFaite> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var locale = await depot.LireAsync(ct);
        if (locale.Etat == RegleRepriseLegere.Faite) throw new RegleMetierException("La reprise a déjà été faite.");
        if (locale.Etat != RegleRepriseLegere.Disponible) throw new RegleMetierException("Rien à reprendre : cette officine n'a pas utilisé la version légère.");
        var adresse = await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct)
                      ?? throw new RegleMetierException("Serveur central non joignable : la synchronisation n'est pas activée.");
        RepriseCentrale reprise;
        try { reprise = await client.RepriseAsync(adresse, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif)
        {
            throw new RegleMetierException("Serveur central injoignable (" + motif + ") : réessayez dans un instant. Rien n'a été repris.");
        }
        if (reprise.Statut != "ok")
        {
            if (reprise.Statut is RegleRepriseLegere.Aucune) await depot.NoterEtatAsync(RegleRepriseLegere.Aucune, null, null, ct);
            throw new RegleMetierException(RegleRepriseLegere.MessageStatut(reprise.Statut));
        }
        RegleRepriseLegere.Verifier(reprise);
        var creees = await depot.AppliquerAsync(reprise, utilisateurId, new JournalDansTransaction("legere_reprise", "legere_reprise", 1,
            new Dictionary<string, object?> { ["confreres"] = reprise.Confreres.Count, ["lignes"] = reprise.Historique.Count }, Permissions.StockEchanger), ct);
        // Reprise faite au poste : la noter au central ; en cas d'échec, la relève la notera
        bool notee;
        try { notee = await client.NoterRepriseAsync(adresse, reprise.Confreres.Count, reprise.Historique.Count, ct) is "ok" or RegleRepriseLegere.Faite; }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is not null) { notee = false; }
        if (notee) await depot.NoterCentralAsync(ct);
        signaux?.Signaler(Caisse.SortesSignal.Confreres);
        return new RepriseFaite(reprise.Confreres.Count, reprise.Historique.Count, creees, notee);
    }
}

/// <summary>Étape de la relève des confrères : état de la reprise lu au central tant qu'il n'est pas connu ; reprise faite à noter au central.</summary>
public sealed class ReleverRepriseLegere(IRepriseLegere depot, IClientRepriseLegere client)
{
    public async Task<int> ExecuterAsync(string adresse, CancellationToken ct = default)
    {
        var locale = await depot.LireAsync(ct);
        if (locale.Etat == RegleRepriseLegere.Aucune) return 0;
        if (locale.Etat == RegleRepriseLegere.Faite)
        {
            if (locale.NoteeCentral) return 0;
            if (await client.NoterRepriseAsync(adresse, locale.Confreres ?? 0, locale.Lignes ?? 0, ct) is "ok" or RegleRepriseLegere.Faite)
            {
                await depot.NoterCentralAsync(ct);
                return 1;
            }
            return 0;
        }
        var etat = await client.EtatRepriseAsync(adresse, ct);
        // « faite » au central sans reprise locale (base remplacée) : rien à reprendre ici, la relève s'arrête
        var nouvel = etat.Statut == RegleRepriseLegere.Disponible ? RegleRepriseLegere.Disponible : RegleRepriseLegere.Aucune;
        if (etat.Statut is not (RegleRepriseLegere.Aucune or RegleRepriseLegere.Disponible or RegleRepriseLegere.Faite)) return 0;
        // Revue du 2026-12-13 : une réponse sans nombre de mouvements gelés (« aucune » au central) garde le dernier nombre connu ; il n'est
        // jamais remis à vide (le dépôt le garde aussi : coalesce)
        var geles = etat.Geles ?? locale.Geles;
        if (nouvel == locale.Etat && etat.Confreres == locale.Confreres && etat.Lignes == locale.Lignes && geles == locale.Geles) return 0;
        await depot.NoterEtatAsync(nouvel, etat.Confreres, etat.Lignes, ct, geles);
        return 1;
    }
}
