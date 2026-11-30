using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Securite;

namespace Pharma.Application.Administration;

/// <summary>Identité de la pharmacie (table pharmacie). Langue : ar, fr ou en.</summary>
public sealed record IdentitePharmacie(
    string? Nom, string? Titulaire, string? Adresse, string? Telephone, string? Nif, string? ChifaOfficine, string LangueDefaut,
    string? Rc = null, string? Nis = null, string? ArticleImposition = null);

public interface IPharmacie
{
    Task<IdentitePharmacie> LireAsync(CancellationToken ct = default);
    Task EnregistrerAsync(IdentitePharmacie identite, CancellationToken ct = default);
}

public sealed class ObtenirPharmacie(IPharmacie pharmacie)
{
    public Task<IdentitePharmacie> ExecuterAsync(CancellationToken ct = default) => pharmacie.LireAsync(ct);
}

/// <summary>
/// « Langue et pharmacie » (droit admin.parametres). Revue n° 53 (validé par le titulaire le 2026-11-30) : changer le NIF est réservé au
/// titulaire, et refusé s'il ne correspond plus au NIF de l'activation signée en vigueur (un NIF différent fermerait toute l'offre).
/// Revue n° 106 : adresse selon la règle unique (<see cref="RegleAdressePharmacie"/>).
/// </summary>
public sealed class ModifierPharmacie(IPharmacie pharmacie, IJournal journal, IPermissionService? droits = null, Offre.OffreCourante? offre = null)
{
    /// <summary>Langues dont l'interface est traduite. L'arabe et l'anglais viendront avec les traductions.</summary>
    public static readonly IReadOnlySet<string> LanguesDisponibles = new HashSet<string> { "fr" };

    public async Task ExecuterAsync(IdentitePharmacie i, long auteurId, CancellationToken ct = default)
    {
        if (!LanguesDisponibles.Contains(i.LangueDefaut))
            throw new RegleMetierException("Seul le français est disponible pour l’instant : les traductions arabe et anglaise sont à venir.");
        static string? Net(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var propre = new IdentitePharmacie(Net(i.Nom), Net(i.Titulaire), RegleAdressePharmacie.Normaliser(i.Adresse), Net(i.Telephone), Net(i.Nif),
            Net(i.ChifaOfficine), i.LangueDefaut, Net(i.Rc), Net(i.Nis), Net(i.ArticleImposition));

        var avant = await pharmacie.LireAsync(ct);
        if (Offre.CodeActivation.NormaliserNif(propre.Nif) != Offre.CodeActivation.NormaliserNif(avant.Nif))
        {
            if (droits is null || !await droits.EstTitulaireAsync(auteurId, ct))
                throw new DroitRefuseException(PermissionServiceExtensions.MarqueTitulaire, "changer le NIF de la pharmacie",
                    "Seul le pharmacien titulaire peut changer le NIF de la pharmacie : il est lié au code d’activation de l’offre.");
            if (offre is not null && await offre.NifActivationAsync(ct) is { Length: > 0 } nifActivation
                && Offre.CodeActivation.NormaliserNif(propre.Nif) != nifActivation)
                throw new RegleMetierException(
                    $"Ce NIF ne correspond pas à celui de l’activation de l’offre en vigueur ({nifActivation}) : il fermerait toutes les options. "
                    + "Vérifiez la saisie ; pour un vrai changement de NIF, demandez d’abord un nouveau code à l’éditeur.", "nif");
        }
        await pharmacie.EnregistrerAsync(propre, ct);
        await journal.EcrireAsync(auteurId, "pharmacie_modifiee", "pharmacie", 1,
            new Dictionary<string, object?> { ["avant"] = avant, ["apres"] = propre }, Permissions.AdminParametres, ct);
    }
}
