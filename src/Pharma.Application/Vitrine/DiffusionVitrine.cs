using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Securite;
using Pharma.Domain.Vitrine;

namespace Pharma.Application.Vitrine;

// ---- Tracodex Qarib, chantier « Diffusion » (scripts 209 local et 084 central) : affiche et QR du ticket de caisse ----
// Le serveur central tient l'adresse publique officielle de Qarib, l'option « QR sur les tickets » (coupée par défaut) et les textes sous le QR
// (écrans de l'éditeur). Le poste les reçoit avec l'état de sa publication (GET /api/v1/vitrine/etat) et GARDE la dernière valeur reçue en base
// (table vitrine_diffusion_locale) : le ticket et l'affiche s'impriment même si le central est injoignable.

/// <summary>Dernière diffusion reçue du serveur central (adresse validée, textes validés, identifiant public seulement si l'officine est publiée).</summary>
public sealed record DiffusionVitrine(string? AdresseOfficielle, bool QrTicket, string TexteFr, string TexteAr, bool ServiceOuvert, bool Publiee, string? IdPublic,
    DateTime? RecuLeUtc);

/// <summary>QR imprimé en bas du ticket : adresse encodée (fiche de l'officine sur Qarib) et textes sous le QR.</summary>
public sealed record QrTicketVitrine(string Adresse, string TexteFr, string TexteAr);

/// <summary>Garde de la dernière diffusion reçue (une ligne : table vitrine_diffusion_locale, script 209).</summary>
public interface IDiffusionVitrineDepot
{
    Task<DiffusionVitrine?> LireAsync(CancellationToken ct = default);
    /// <summary>Remplace la ligne ; l'heure de réception est celle fournie.</summary>
    Task EnregistrerAsync(DiffusionVitrine diffusion, DateTime recuLeUtc, CancellationToken ct = default);
}

/// <summary>Règles pures de la diffusion : contrôle de ce que dit le central, conditions du QR du ticket, adresse du QR de l'affiche.</summary>
public static class RegleDiffusionVitrine
{
    public const string TexteFrDefaut = "Pharmacies ouvertes et de garde près de chez vous";
    public const string TexteArDefaut = "الصيدليات المفتوحة والمناوبة بالقرب منك";

    /// <summary>Texte sous le QR valable : 3 à 80 caractères, une ligne, sans balise.</summary>
    public static bool TexteValide(string? t) => t is { Length: >= 3 and <= 80 } && t == t.Trim() && !t.Any(c => char.IsControl(c) || c is '<' or '>');

    public static bool IdPublicValide(string? id) => AdresseQarib.IdPublicValide(id);

    /// <summary>
    /// Ce que dit le central, contrôlé avant d'être gardé : une adresse douteuse devient « absente » (aucun QR), un texte douteux revient à la valeur
    /// par défaut, un identifiant public douteux est ignoré, et jamais d'identifiant pour une officine non publiée.
    /// </summary>
    public static DiffusionVitrine Depuis(EtatVitrineCentral e, DateTime recuLeUtc)
    {
        var adresse = AdresseQarib.Valide(e.AdresseOfficielle) ? e.AdresseOfficielle!.TrimEnd('/') : null;
        var publiee = e.ServiceOuvert && e.Publiee;
        return new DiffusionVitrine(adresse, e.QrTicket && adresse is not null, TexteValide(e.TexteFr) ? e.TexteFr! : TexteFrDefaut,
            TexteValide(e.TexteAr) ? e.TexteAr! : TexteArDefaut, e.ServiceOuvert, publiee, publiee && IdPublicValide(e.IdPublic) ? e.IdPublic : null, recuLeUtc);
    }

    /// <summary>
    /// QR du ticket : les TROIS conditions sont nécessaires (option activée, interrupteur de l'éditeur ouvert, officine publiée avec son identifiant
    /// public) et l'adresse officielle doit être valide ; sinon null et rien n'est imprimé.
    /// </summary>
    public static QrTicketVitrine? QrTicket(DiffusionVitrine? d)
    {
        if (d is not { QrTicket: true, ServiceOuvert: true, Publiee: true } || d.AdresseOfficielle is null || !AdresseQarib.Valide(d.AdresseOfficielle) || !IdPublicValide(d.IdPublic))
            return null;
        return new QrTicketVitrine(AdresseQarib.Url(d.AdresseOfficielle, d.IdPublic), d.TexteFr, d.TexteAr);
    }

    /// <summary>Adresse du QR de l'affiche : TOUJOURS la fiche de l'officine sur Qarib (décision du titulaire du 2026-12-06) ; null si l'adresse officielle
    /// n'est pas réglée ou si l'officine n'est pas publiée (jamais l'accueil de Qarib).</summary>
    public static string? AdresseAffiche(DiffusionVitrine? d) =>
        d?.AdresseOfficielle is { } a && AdresseQarib.Valide(a) && d.Publiee && d.IdPublic is { Length: > 0 } id ? AdresseQarib.Url(a, id) : null;
}

/// <summary>
/// Relit la diffusion au serveur central et la garde (table locale). Utilisé par l'écran Tracodex Qarib (état), par l'affiche et par la tâche de fond
/// de l'API (toutes les 30 minutes) : le ticket de caisse ne lit que la valeur gardée, jamais le central.
/// </summary>
public sealed class ActualiserDiffusionVitrine(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientVitrine client, IDiffusionVitrineDepot depot, IHorloge horloge)
{
    /// <summary>Faux : synchronisation non activée, central injoignable ou route absente (la valeur gardée reste en vigueur).</summary>
    public async Task<bool> ExecuterAsync(CancellationToken ct = default)
    {
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return false;
        try
        {
            var etat = await client.EtatAsync(adresse, ct);
            await depot.EnregistrerAsync(RegleDiffusionVitrine.Depuis(etat, horloge.MaintenantUtc), horloge.MaintenantUtc, ct);
            return true;
        }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is not null) { return false; }
    }
}

/// <summary>
/// Affiche A4 personnalisée de l'officine (droit « vitrine.regler », titulaire par défaut), sans aucune saisie : nom, adresse et téléphones de la
/// fiche publique, horaires publics, adresse du QR (toujours la fiche de l'officine sur Qarib ; non publiée : indisponible). Indisponible tant que l'adresse officielle n'est
/// pas réglée au central (ou jamais reçue) : la raison est rendue.
/// </summary>
public sealed class ConsulterAfficheVitrine(IVitrineDepot vitrine, IDiffusionVitrineDepot diffusion, ActualiserDiffusionVitrine actualiser, IPermissionService droits, IHorloge horloge)
{
    public const string AdresseAbsente = "adresse_absente", NonRecue = "non_recue", NonPubliee = "non_publiee";
    public const string MessageNonPubliee = "Votre officine n'est pas encore publiée sur Tracodex Qarib : l'affiche porte le QR de votre fiche, elle s'imprimera dès la publication.";

    public const string MessageAdresseAbsente = "L'adresse publique officielle de Tracodex Qarib n'est pas encore réglée au serveur central : l'affiche ne peut pas être imprimée.";
    public const string MessageNonRecue = "Adresse publique officielle non reçue : serveur central injoignable ou synchronisation non activée. Réessayez dans un instant.";

    public async Task<AfficheVitrine> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "imprimer l'affiche de Tracodex Qarib", ct);
        // Valeur gardée de moins de 5 minutes : utilisée telle quelle ; sinon relecture au central (échec toléré : dernière valeur gardée)
        var d = await diffusion.LireAsync(ct);
        if (d?.RecuLeUtc is not { } recu || horloge.MaintenantUtc - recu > TimeSpan.FromMinutes(5) || recu > horloge.MaintenantUtc)
        {
            await actualiser.ExecuterAsync(ct);
            d = await diffusion.LireAsync(ct);
        }
        var publication = await vitrine.LirePublicationAsync(ct);
        var horaires = await vitrine.LireHorairesAsync(ct);
        var qr = RegleDiffusionVitrine.AdresseAffiche(d);
        var raison = qr is not null ? null : d is null ? NonRecue : d.AdresseOfficielle is { } a && AdresseQarib.Valide(a) ? NonPubliee : AdresseAbsente;
        return new AfficheVitrine(qr, raison, qr is null ? null : d!.AdresseOfficielle, d?.Publiee == true, publication.Fiche, horaires, publication.Feries);
    }
}

/// <summary>Contenu de l'affiche : AdresseQr (null : indisponible, Raison dit pourquoi), AdresseOfficielle (affichée sous le QR), Publiee, fiche et semaine type.</summary>
public sealed record AfficheVitrine(string? AdresseQr, string? Raison, string? AdresseOfficielle, bool Publiee, FichePublique Fiche, IReadOnlyList<JourHoraire> Horaires, string Feries);
