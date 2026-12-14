using Pharma.Application.Commun;
using Pharma.Application.Securite;

namespace Pharma.Application.Fiscal;

// ---- Droit de timbre (lot « petits correctifs », décisions du titulaire du 2026-12-13 ; code du timbre art. 100 et 258 quinquies,
// LF 2025 art. 46-47 ; script 247) ----
// Paiement en espèces seulement : par tranche de 100 DA ou fraction, 1 DA de 301 à 30 000 DA, 1,5 DA de 30 001 à 100 000 DA, 2 DA au-delà ;
// 5 DA au minimum ; rien jusqu'à 300 DA ; paiement électronique exempté. Calcul fait par la base (droit_timbre_calculer) sur la seule
// part payée en espèces, et noté au journal chaîné journal_droit_timbre. DÉSACTIVÉ par défaut : l'éditeur règle la valeur de toutes les
// officines au central (descendante) ; le titulaire peut la changer pour son officine (journal des actions, avant / après).
// Le montant encaissé n'est pas changé : le droit est montré sur le ticket et la facture, et totalisé « à reverser ».

/// <summary>
/// Réglage du droit de timbre : valeur en vigueur des deux cases, choix propre au titulaire (null = valeur de l'éditeur) et valeur de
/// l'éditeur reçue du central (désactivée sans central).
/// </summary>
public sealed record ReglageDroitTimbre(bool Factures, bool Tickets, bool? FacturesLocal, bool? TicketsLocal, bool FacturesEditeur, bool TicketsEditeur);

/// <summary>Total d'une période : pièces, montant payé en espèces et droit de timbre à reverser.</summary>
public sealed record TotalDroitTimbre(long Pieces, decimal Especes, decimal Droit);

public interface IDroitTimbreDepot
{
    Task<ReglageDroitTimbre> LireAsync(CancellationToken ct = default);
    Task EnregistrerAsync(bool? factures, bool? tickets, long utilisateurId, CancellationToken ct = default);
}

public sealed class ConsulterDroitTimbre(IDroitTimbreDepot depot)
{
    public Task<ReglageDroitTimbre> ExecuterAsync(CancellationToken ct = default) => depot.LireAsync(ct);
}

public sealed class ModifierDroitTimbre(IDroitTimbreDepot depot, IPermissionService droits, IJournal journal)
{
    /// <summary>Choix du titulaire pour son officine : true / false, ou null pour suivre la valeur de l'éditeur.</summary>
    public async Task ExecuterAsync(bool? factures, bool? tickets, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "régler le droit de timbre", ct);
        var avant = await depot.LireAsync(ct);
        if (avant.FacturesLocal == factures && avant.TicketsLocal == tickets) return;
        await depot.EnregistrerAsync(factures, tickets, utilisateurId, ct);
        var apres = await depot.LireAsync(ct);
        await journal.EcrireAsync(utilisateurId, "droit_timbre_reglage", "parametre_droit_timbre", 1, new Dictionary<string, object?>
        {
            ["avant"] = Valeur(avant), ["apres"] = Valeur(apres)
        }, null, ct);
    }

    private static object Valeur(ReglageDroitTimbre r) => new
    {
        factures_especes = Texte(r.FacturesLocal, r.Factures), tickets_especes = Texte(r.TicketsLocal, r.Tickets)
    };

    private static string Texte(bool? local, bool effectif) =>
        (local is null ? "valeur de l'éditeur : " : "choix du titulaire : ") + (effectif ? "activé" : "désactivé");
}
