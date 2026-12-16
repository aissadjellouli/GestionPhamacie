using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tresorerie;

/// <summary>
/// Chèque client remis en banque (script 258) : n°, banque, tireur, patient, remise ; DateRejet renseignée s'il est revenu impayé.
/// VenteAnnulee : la vente payée par ce chèque a été annulée depuis (impayé refusé : à traiter avec le titulaire).
/// </summary>
public sealed record ChequeRemis(long PaiementId, DateTime Recu, decimal Montant, string? Numero, string? Banque, DateOnly? DateCheque, string? Tireur,
    long? PatientId, string? Patient, string Origine, long RemiseId, DateOnly DateRemise, string Compte, DateOnly? DateRejet, bool VenteAnnulee);

/// <summary>Impayé à écrire : la dette est rattachée aux ventes que le chèque payait (RegleChequeImpaye.Rattacher).</summary>
public sealed record ImpayeAEcrire(long PaiementId, DateOnly DateRejet, decimal Frais, string Motif, long UtilisateurId);

/// <summary>Impayé écrit : nombre d'impayés du patient, celui-ci compris (alerte au titulaire à partir de 2).</summary>
public sealed record ImpayeEcrit(long Id, long PatientId, string Patient, int ImpayesDuPatient);

public interface IChequesImpayes
{
    /// <summary>Chèques remis en banque, du plus récent au plus ancien ; recherche sur le n°, le tireur, la banque ou le patient.</summary>
    Task<Page<ChequeRemis>> ChequesRemisAsync(string? recherche, DemandePage page, CancellationToken ct = default);
    Task<ChequeRemis?> ChequeRemisAsync(long paiementId, CancellationToken ct = default);
    /// <summary>
    /// Dans une transaction, sous verrou du paiement et du patient : dette du patient augmentée (mouvement « cheque_impaye »),
    /// rattachée aux ventes, impayé écrit, journal écrit. Refus (RegleMetierException) si le chèque est déjà impayé ou n'est plus remis.
    /// </summary>
    Task<ImpayeEcrit> DeclarerAsync(ImpayeAEcrire impaye, CancellationToken ct = default);
}

/// <summary>Trésorerie › Chèques remis : consultation et déclaration d'un impayé (droit tresorerie.gerer).</summary>
public sealed class ChequesImpayes(IChequesImpayes cheques, IPermissionService droits, IHorloge horloge, IAlertesTitulaire? alertes = null)
{
    public const int RechercheMax = 100;

    public async Task<Page<ChequeRemis>> ListerAsync(string? recherche, DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.TresorerieGerer, "consulter les chèques remis en banque", ct);
        var q = string.IsNullOrWhiteSpace(recherche) ? null : recherche.Trim();
        if (q is { Length: > RechercheMax }) throw new RegleMetierException($"Recherche trop longue ({RechercheMax} caractères au plus).", "recherche");
        return await cheques.ChequesRemisAsync(q, page, ct);
    }

    public async Task<ImpayeEcrit> DeclarerAsync(long paiementId, DateOnly dateRejet, decimal frais, string? motif, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.TresorerieGerer, "déclarer un chèque impayé", ct);
        var c = await cheques.ChequeRemisAsync(paiementId, ct)
                ?? throw new RegleMetierException("Ce chèque n’a pas été remis en banque : un impayé ne se déclare qu’après la remise.");
        if (c.DateRejet is { } deja) throw new RegleMetierException($"Ce chèque est déjà déclaré impayé (rejet du {deja:dd/MM/yyyy}).");
        if (c.PatientId is null)
            throw new RegleMetierException("Ce chèque n’a pas de fiche patient (encaissé avant le script 258) : la dette ne peut être rattachée à personne.");
        if (c.VenteAnnulee)
            throw new RegleMetierException("La vente payée par ce chèque a été annulée : l’impayé ne se rattache plus à elle. Voyez avec le titulaire.");
        var (m, f) = RegleChequeImpaye.Verifier(dateRejet, c.DateRemise, horloge.Aujourdhui, frais, motif);
        var ecrit = await cheques.DeclarerAsync(new ImpayeAEcrire(paiementId, dateRejet, f, m, utilisateurId), ct);
        if (ecrit.ImpayesDuPatient >= RegleChequeImpaye.AlerteImpayesPatient && alertes is not null)
            await alertes.SurveillanceAsync(MessageAlerte(ecrit.ImpayesDuPatient), false, ct);
        return ecrit;
    }

    /// <summary>
    /// Alerte au titulaire (e-mail, SMS) : aucune donnée de patient, comme tout point du contrôle interne ; le nom se lit à l'officine,
    /// dans Trésorerie › Chèques remis.
    /// </summary>
    public static string MessageAlerte(int impayesDuPatient) =>
        $"Chèque impayé : un patient en est à {impayesDuPatient} chèques revenus impayés. Voir Trésorerie › Chèques remis ; pensez à refuser ses chèques.";
}
