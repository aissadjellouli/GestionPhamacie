using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Tresorerie;
using Pharma.Domain.Commun;
using Pharma.Domain.Personnel;

namespace Pharma.Application.Personnel;

// Paiement d'un service ponctuel (décision du titulaire du 2026-12-17, script 263) : ménage, livraison, serrurerie… payés à une personne
// qui n'est pas salariée ; titulaire seul ; argent sorti du tiroir de la caisse ouverte du poste ou d'un compte, dépense « services ».

public sealed record PaiementService(long Id, DateOnly Date, string Beneficiaire, string Service, string? Precision, decimal Montant, string Source,
    string Origine, string? Note, string Employe, DateTime? AnnuleeLe, string? MotifAnnulation);

public sealed record PaiementServiceAEcrire(DateOnly Date, string Beneficiaire, string Service, string? Precision, decimal Montant, string Source,
    long? SessionId, string? Poste, long? CompteId, string? Note, long UtilisateurId, long? ValidePar);

/// <summary>Reçu d'un paiement de service, signé par la personne payée.</summary>
public sealed record RecuServicePonctuel(long Id, string? Pharmacie, string Beneficiaire, string Service, string? Precision, DateOnly Date,
    decimal Montant, string Source, string Origine, string? Note, string Employe, bool Annule);

public interface IServicesPonctuels
{
    Task<Page<PaiementService>> ListerAsync(DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default);
    /// <summary>Personnes déjà payées (les plus récentes d'abord), proposées à la saisie.</summary>
    Task<IReadOnlyList<string>> BeneficiairesAsync(CancellationToken ct = default);
    Task<long> PayerAsync(PaiementServiceAEcrire p, CancellationToken ct = default);
    Task<PaiementService?> LireAsync(long id, CancellationToken ct = default);
    Task AnnulerAsync(AnnulationPersonnel a, CancellationToken ct = default);
    Task<RecuServicePonctuel?> RecuAsync(long id, CancellationToken ct = default);
}

public interface IDocumentsServices
{
    byte[] RecuService(RecuServicePonctuel recu);
}

public sealed class ConsulterServicesPonctuels(IServicesPonctuels services, IPermissionService droits, IDocumentsServices? documents = null)
{
    public async Task<Page<PaiementService>> ListerAsync(long utilisateurId, DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter les paiements de services", ct);
        if (du is { } d && au is { } a && a < d) throw new RegleMetierException("La fin de la période précède son début.", "au");
        return await services.ListerAsync(du, au, page, ct);
    }

    public async Task<IReadOnlyList<string>> BeneficiairesAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter les paiements de services", ct);
        return await services.BeneficiairesAsync(ct);
    }

    public async Task<byte[]> RecuPdfAsync(long utilisateurId, long id, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "imprimer un reçu de service", ct);
        if (documents is null) throw new InvalidOperationException("Documents des services absents.");
        var recu = await services.RecuAsync(id, ct) ?? throw new RegleMetierException("Paiement introuvable.");
        return documents.RecuService(recu);
    }
}

public sealed class PayerServicePonctuel(IServicesPonctuels services, IPermissionService droits, IHorloge horloge, IJournal journal,
    ISessionsCaisse sessions, ITresorerie tresorerie)
{
    public async Task<long> ExecuterAsync(string? beneficiaire, string? service, string? precision, decimal montant, string? source, long? compteId,
        string? note, long utilisateurId, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "payer un service", ct);
        var b = RegleServicePonctuel.Beneficiaire(beneficiaire);
        var s = RegleServicePonctuel.Service(service);
        var p = RegleServicePonctuel.Precision(s, precision);
        var m = RegleAvancePersonnel.VerifierMontant(montant);
        var src = RegleAvancePersonnel.Source(source);
        var n = AvancerPersonnel.Note(note);
        var (sessionId, nomPoste, compte, origine, validePar) = await SourcePersonnel.ExigerAsync(src, m, poste, compteId, utilisateurId, sessions, droits, tresorerie, ct);
        var id = await services.PayerAsync(new PaiementServiceAEcrire(horloge.Aujourdhui, b, s, p, m, src, sessionId, nomPoste, compte, n, utilisateurId, validePar), ct);
        // Journal : sans le nom de la personne payée (donnée personnelle), comme les sorties d'argent
        await journal.EcrireAsync(utilisateurId, "service_ponctuel_paye", "paiement_service", id,
            new Dictionary<string, object?> { ["service"] = s, ["montant"] = m, ["source"] = src, ["origine"] = origine }, null, ct);
        return id;
    }
}

public sealed class AnnulerServicePonctuel(IServicesPonctuels services, IPermissionService droits, IHorloge horloge, IJournal journal, ISessionsCaisse sessions)
{
    public async Task ExecuterAsync(long id, string? motif, long utilisateurId, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "annuler le paiement d’un service", ct);
        var m = AnnulerPersonnel.Motif(motif);
        var p = await services.LireAsync(id, ct) ?? throw new RegleMetierException("Paiement introuvable.");
        if (p.AnnuleeLe is not null) throw new RegleMetierException("Ce paiement est déjà annulé.");
        var (sessionId, nomPoste) = await AnnulerPersonnel.SessionAsync(sessions, p.Source, poste, ct);
        await services.AnnulerAsync(new AnnulationPersonnel(id, m, utilisateurId, sessionId, nomPoste, horloge.Aujourdhui), ct);
        await journal.EcrireAsync(utilisateurId, "service_ponctuel_annule", "paiement_service", id,
            new Dictionary<string, object?> { ["service"] = p.Service, ["montant"] = p.Montant, ["source"] = p.Source, ["motif"] = m }, null, ct);
    }
}
