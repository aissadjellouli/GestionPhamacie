using System.Text.RegularExpressions;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Stock;

// =====================================================================================================================================
// Lot 6 H2-7 (« go all H2 » du 2026-12-11, script central 128 ; Q9) : « Inviter ce confrère sur Tracodex » depuis la fiche d'un confrère
// hors Tracodex. Seules les données de l'OFFICINE partent à l'éditeur : nom, wilaya, commune, téléphone de l'officine (confirmé par
// l'employé : jamais un numéro personnel). Une fois par fiche, 10 par jour et par officine (central). Droit « stock.echanger », journal.
// =====================================================================================================================================

/// <summary>Invitation envoyée au central.</summary>
public sealed record InvitationAEnvoyer(long FicheId, string Nom, string WilayaCode, string? Commune, string Telephone);

/// <summary>Client HTTP du central (route /api/v1/confreres/legeres/invitations) : rend le statut.</summary>
public interface IClientInvitationLegere
{
    Task<string> InviterAsync(string adresse, InvitationAEnvoyer invitation, CancellationToken ct = default);
}

public static partial class RegleInvitationLegere
{
    [GeneratedRegex(@"^[0-9+][0-9 .]{5,19}$")]
    private static partial Regex TelephoneValide();

    /// <summary>Fiche qu'on peut inviter : active, hors Tracodex, ni reliée au central, ni reliée à une officine légère.</summary>
    public static bool Invitable(Confrere c) => c.Actif && !c.EquipeTracodex && c.OfficineReseau is null && !c.OfficineLegere && c.RelationEtat is null;

    public static string Telephone(string? saisi)
    {
        var t = (saisi ?? "").Trim();
        if (!TelephoneValide().IsMatch(t))
            throw new RegleMetierException("Indiquez le téléphone de l'officine (6 à 20 chiffres, espaces ou points).", "telephone");
        return t;
    }

    public static string Message(string statut) => statut switch
    {
        "ok" => "Invitation envoyée : l'éditeur contacte cette pharmacie.",
        "deja" => "Cette pharmacie a déjà été invitée depuis cette fiche.",
        "limite" => "Limite atteinte : 10 invitations par jour. Réessayez demain.",
        "wilaya" => "Wilaya inconnue du serveur central : vérifiez la fiche.",
        "nom" or "commune" or "telephone" => "Fiche refusée par le serveur central (" + statut + ") : vérifiez la fiche.",
        "officine" => "Seule une officine équipée peut inviter une pharmacie.",
        _ => "Invitation impossible pour le moment (" + statut + ") : réessayez plus tard.",
    };
}

/// <summary>Fiche confrère › « Inviter sur Tracodex » (droit stock.echanger).</summary>
public sealed class InviterConfrere(IEchangesOfficines echanges, IClientInvitationLegere client, IEnvoiSyncDepot sync, ICertificatSync certificat,
    IHorloge horloge, IPermissionService droits, IJournal journal)
{
    public async Task<string> ExecuterAsync(long confrereId, string? telephone, bool telephoneOfficine, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var c = await echanges.ConfrereAsync(confrereId, ct) ?? throw new RegleMetierException("Confrère introuvable.");
        if (!RegleInvitationLegere.Invitable(c))
            throw new RegleMetierException("Seule une fiche active d'une pharmacie hors Tracodex, sans mise en relation, peut être invitée.");
        if (string.IsNullOrWhiteSpace(c.WilayaCode)) throw new RegleMetierException("Indiquez d'abord la wilaya dans la fiche du confrère.", "wilaya");
        var tel = RegleInvitationLegere.Telephone(string.IsNullOrWhiteSpace(telephone) ? c.Telephone : telephone);
        if (!telephoneOfficine)
            throw new RegleMetierException("Confirmez que c'est le téléphone de l'officine, pas un numéro personnel.", "telephone_officine");
        var adresse = await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct)
                      ?? throw new RegleMetierException("Serveur central non joignable : la synchronisation n'est pas activée.");
        string statut;
        try { statut = await client.InviterAsync(adresse, new InvitationAEnvoyer(c.Id, c.Nom.Trim(), c.WilayaCode, c.Commune, tel), ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif)
        {
            throw new RegleMetierException("Serveur central injoignable (" + motif + ") : réessayez dans un instant.");
        }
        if (statut is not ("ok" or "deja")) throw new RegleMetierException(RegleInvitationLegere.Message(statut));
        if (statut == "ok")
            await journal.EcrireAsync(utilisateurId, "confrere_invite", "confrere", c.Id,
                new Dictionary<string, object?> { ["nom"] = c.Nom, ["wilaya"] = c.WilayaCode }, Permissions.StockEchanger, ct);
        return RegleInvitationLegere.Message(statut);
    }
}
