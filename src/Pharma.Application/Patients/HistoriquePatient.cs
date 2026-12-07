using Pharma.Application.Commun;
using Pharma.Application.Ordonnances;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Patients;

/// <summary>Ligne d'une vente de l'historique : produit (ou prestation), boîtes vendues, boîtes rendues depuis, produit sous registre.</summary>
public sealed record ProduitHistorique(string Nom, int Quantite, int QuantiteRendue, bool SousRegistre);

/// <summary>
/// Vente validée de l'historique d'un patient. Bénéficiaire : la personne « Pour » quand elle a une fiche, sinon le patient de la vente ;
/// <paramref name="AchetePar"/> : patient de la vente quand ce n'est pas le bénéficiaire ; <paramref name="PourAutre"/> : nom libre « Pour »
/// (personne sans fiche : la vente reste chez le patient de la vente). <paramref name="ProduitsMasques"/> : produits sous registre retirés
/// de la réponse faute du droit de consulter le registre.
/// </summary>
public sealed record VenteHistorique(long VenteId, string Numero, DateTime Date, string Type, long BeneficiaireId, string Beneficiaire,
    string? AchetePar, string? PourAutre, string? Medecin, DateOnly? DatePrescription, string? NumeroOrdonnance, bool OrdonnanceScannee,
    IReadOnlyList<ProduitHistorique> Produits, int ProduitsMasques = 0);

/// <summary>Patients dont on lit les ventes (le patient, et ses proches si demandé) et période sur la date de vente (dates incluses).</summary>
public sealed record FiltreHistoriquePatient(IReadOnlyList<long> PatientIds, DateOnly? Du, DateOnly? Au);

/// <summary>Ordonnance d'une vente validée : bénéficiaire de la vente, jeton de l'image (null : pas de scan), vente avec un produit sous registre.</summary>
public sealed record OrdonnanceDeVente(long BeneficiaireId, string? Jeton, bool SousRegistre);

public interface IHistoriquePatient
{
    /// <summary>Ventes validées dont le bénéficiaire est l'un des patients du filtre, la plus récente d'abord.</summary>
    Task<Page<VenteHistorique>> PageAsync(FiltreHistoriquePatient filtre, DemandePage page, CancellationToken ct = default);

    /// <summary>Ordonnance d'une vente validée ; null si la vente n'existe pas, n'est pas validée ou n'a aucun patient.</summary>
    Task<OrdonnanceDeVente?> OrdonnanceAsync(long venteId, CancellationToken ct = default);
}

/// <summary>Une page de l'historique ; <paramref name="Proches"/> : membres de la famille inclus ; <paramref name="RegistreMasque"/> : produits sous registre non montrés.</summary>
public sealed record HistoriquePatient(Page<VenteHistorique> Ventes, string Patient, int Proches, bool RegistreMasque);

/// <summary>
/// Historique des achats d'un patient dans l'officine (2026-12-06, script 219 ; niveau « sans la CNAS » : ventes de cette officine seulement,
/// où le patient a été saisi). Droit « patients.historique ». Avec la famille : assuré principal, ayants droit et fiches de même n° d'assuré
/// de base (les mêmes proches que « Remis à » / « Pour ») ; depuis la fiche d'un ayant droit, la famille est aussi celle de son assuré
/// principal (ses autres ayants droit), même sans n° d'assuré de même base. Produits sous registre (psychotropes, stupéfiants) : montrés seulement avec le
/// droit « psychotropes.registre » ; sinon retirés de la réponse et comptés, l'ordonnance de la vente ne s'ouvre pas, et son médecin, sa date
/// et son n° ne sont pas transmis.
/// Journal : « patient_historique_consulte » à chaque page lue (ouverture, changement de filtre, page suivante ; le numéro de page est noté),
/// « patient_ordonnance_ouverte » à chaque image ouverte ; ni produit, ni médecin, ni nom dans le journal.
/// </summary>
public sealed class ConsulterHistoriquePatient(IHistoriquePatient historique, IPatients patients, IStockageOrdonnances stockage,
    IPermissionService droits, IJournal journal)
{
    public const string ActionConsultation = "patient_historique_consulte";
    public const string ActionOrdonnance = "patient_ordonnance_ouverte";

    public async Task<HistoriquePatient> ExecuterAsync(long patientId, bool famille, DateOnly? du, DateOnly? au, DemandePage page,
        long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsHistorique, "consulter l’historique d’un patient", ct);
        if (du is { } d && au is { } a && a < d)
            throw new RegleMetierException("La date de fin précède la date de début.", "au");
        var fiche = await patients.FicheAsync(patientId, ct) ?? throw new RegleMetierException("Patient introuvable.");
        var proches = famille ? await FamilleAsync(patientId, fiche.AssurePrincipalId, ct) : [];
        var registre = await droits.APermissionAsync(utilisateurId, Permissions.PsychotropesRegistre, ct);

        var lue = await historique.PageAsync(new FiltreHistoriquePatient([patientId, .. proches], du, au), page, ct);
        // Toute page lue est journalisée : aucune partie de l'historique ne se lit sans trace (page demandée directement, retour arrière)
        await journal.EcrireAsync(utilisateurId, ActionConsultation, "patient", patientId,
            new Dictionary<string, object?> { ["famille"] = famille, ["proches"] = proches.Count, ["du"] = du, ["au"] = au, ["page"] = lue.Numero },
            Permissions.PatientsHistorique, ct);
        return new HistoriquePatient(registre ? lue : lue.Vers(Masquer), $"{fiche.Nom} {fiche.Prenom}".Trim(), proches.Count, !registre);
    }

    /// <summary>
    /// Famille du patient, lui exclu : ses proches, et, s'il est ayant droit, son assuré principal et les proches de celui-ci (les autres ayants
    /// droit), qu'une fiche sans n° d'assuré de même base ne trouve pas seule.
    /// </summary>
    private async Task<List<long>> FamilleAsync(long patientId, long? principalId, CancellationToken ct)
    {
        var ids = (await patients.ProchesAsync(patientId, ct)).Select(p => p.Id).ToList();
        if (principalId is { } principal && principal != patientId)
        {
            ids.Add(principal);
            ids.AddRange((await patients.ProchesAsync(principal, ct)).Select(p => p.Id));
        }
        return ids.Where(id => id != patientId).Distinct().ToList();
    }

    /// <summary>
    /// Sans le droit du registre, pour une vente qui contient un produit sous registre : ces produits sont retirés et comptés, l'ordonnance
    /// de la vente n'est plus proposée, et le médecin, la date et le n° de cette ordonnance ne sont plus transmis (décision du titulaire du
    /// 2026-12-07 : ils désignent la prescription d'un psychotrope ou d'un stupéfiant). Les autres ventes ne changent pas.
    /// </summary>
    internal static VenteHistorique Masquer(VenteHistorique v)
    {
        var masques = v.Produits.Count(p => p.SousRegistre);
        return masques == 0 ? v : v with
        {
            Produits = v.Produits.Where(p => !p.SousRegistre).ToList(), ProduitsMasques = masques, OrdonnanceScannee = false,
            Medecin = null, DatePrescription = null, NumeroOrdonnance = null
        };
    }

    /// <summary>
    /// Image de l'ordonnance scannée d'une vente de l'historique du patient (ou d'un de ses proches). Une vente d'un autre patient est
    /// « introuvable », sans autre détail. Vente avec un produit sous registre : droit « psychotropes.registre » en plus.
    /// </summary>
    public async Task<(byte[] Contenu, string TypeMime)> OuvrirOrdonnanceAsync(long patientId, long venteId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsHistorique, "ouvrir l’ordonnance d’une vente de l’historique", ct);
        var o = await historique.OrdonnanceAsync(venteId, ct) ?? throw new RegleMetierException("Vente introuvable.");
        // Même famille que la liste « Avec la famille » : une vente montrée dans la liste s'ouvre, toute autre est introuvable
        if (o.BeneficiaireId != patientId
            && !(await FamilleAsync(patientId, (await patients.FicheAsync(patientId, ct))?.AssurePrincipalId, ct)).Contains(o.BeneficiaireId))
            throw new RegleMetierException("Vente introuvable.");
        if (o.SousRegistre)
            await droits.ExigerAsync(utilisateurId, Permissions.PsychotropesRegistre, "ouvrir l’ordonnance d’un produit sous registre", ct);
        if (o.Jeton is null) throw new RegleMetierException("Aucune ordonnance scannée pour cette vente.");
        var contenu = await stockage.LireAsync(o.Jeton, ct)
            ?? throw new RegleMetierException("Image de l’ordonnance introuvable sur le serveur.");
        await journal.EcrireAsync(utilisateurId, ActionOrdonnance, "vente", venteId,
            new Dictionary<string, object?> { ["patient"] = patientId }, Permissions.PatientsHistorique, ct);
        return (contenu, o.Jeton.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg");
    }
}
