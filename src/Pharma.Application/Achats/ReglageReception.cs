using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Achats;
using Pharma.Domain.Securite;

namespace Pharma.Application.Achats;

/// <summary>Réglage de la réception des livraisons (table parametre_reception, script 255).</summary>
public interface IReglageReception
{
    /// <summary>Durée minimale de péremption en mois (0 : contrôle désactivé ; 6 si la ligne manque).</summary>
    Task<int> PeremptionMinMoisAsync(CancellationToken ct = default);
    /// <summary>Réglage et journal (avant → après) dans une seule transaction.</summary>
    Task EnregistrerPeremptionMinMoisAsync(int mois, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
}

/// <summary>
/// Durée minimale de péremption à la réception (décision du titulaire du 2026-12-15) : lue par qui réceptionne, réglée par qui a le
/// droit des réglages (admin.parametres) ; journal avant → après.
/// </summary>
public sealed class ReglerPeremptionReception(IReglageReception reglage, IPermissionService droits)
{
    public const string ActionReglage = "reglage_peremption_reception";

    public Task<int> LireAsync(CancellationToken ct = default) => reglage.PeremptionMinMoisAsync(ct);

    public async Task EnregistrerAsync(int mois, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "régler la durée minimale de péremption à la réception", ct);
        RegleAchats.VerifierPeremptionMinMois(mois);
        var avant = await reglage.PeremptionMinMoisAsync(ct);
        await reglage.EnregistrerPeremptionMinMoisAsync(mois, utilisateurId, new JournalDansTransaction(ActionReglage, "parametre_reception", 1,
            new Dictionary<string, object?> { ["avant"] = avant, ["apres"] = mois }, Permissions.AdminParametres), ct);
    }
}
