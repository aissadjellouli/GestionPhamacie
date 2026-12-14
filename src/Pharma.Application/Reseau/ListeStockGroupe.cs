using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Reseau;

// ---- Liste du stock dans le groupe du titulaire (« go stock réseau », décision du titulaire du 2026-12-12 ; scripts 239 et central 130) ----
// Une officine du groupe (confirmée des deux côtés) qui a coché « Les officines du groupe peuvent voir tout mon stock » ouvre la liste de son
// stock aux autres officines du groupe. Jamais hors groupe. Toutes les règles (groupe, réglage, réserve, exclusions, niveau de détail, journal
// des pages vues) sont appliquées par le serveur central ; le poste ne reçoit que la page demandée. Jamais de prix, fournisseur, vente,
// patient ni médecin.

/// <summary>Officine du groupe qui a ouvert la liste de son stock ; MajLeUtc : dernier résumé de stock reçu par le central.</summary>
public sealed record OfficineStockOuvert(Guid Officine, string Nom, string? WilayaCode, string? Commune, DateTime? MajLeUtc);

/// <summary>Ligne de la liste : produit (nom, dosage, forme) ; Quantite et PeremptionProche seulement si cette officine répond en
/// « quantité exacte » au groupe (sinon « En stock », sans quantité).</summary>
public sealed record LigneStockGroupe(string Nom, string? Dosage, string? Forme, int? Quantite, DateOnly? PeremptionProche, DateTime? MajLeUtc);

/// <summary>Réponse du central : Statut ok, vide (aucun produit pour ce filtre ou cette page) ou non_autorise (hors groupe, réglage
/// inactif, groupe non confirmé : même réponse dans tous les cas).</summary>
public sealed record ReponseStockGroupeSync(string Statut, long Total, IReadOnlyList<LigneStockGroupe> Lignes);

/// <summary>Page de la liste de MON stock vue par une autre officine du groupe (nommée : même titulaire).</summary>
public sealed record VueStockGroupe(DateTime LeUtc, string? Officine, int Page, bool Filtre);

/// <summary>Accès au serveur central pour la liste du stock dans le groupe (implémentation : client du central, même certificat que la synchronisation).</summary>
public interface IClientReseauStockGroupe
{
    Task<IReadOnlyList<OfficineStockOuvert>> OfficinesStockOuvertAsync(string adresse, CancellationToken ct = default);
    Task<ReponseStockGroupeSync> StockGroupeAsync(string adresse, Guid officine, string? filtre, int page, int taille, CancellationToken ct = default);
    Task<Page<VueStockGroupe>> VuesStockGroupeAsync(string adresse, DemandePage page, CancellationToken ct = default);
}

/// <summary>Règles de la liste du stock dans le groupe, testées sans base (le script central 130 les reprend).</summary>
public static class RegleListeStockGroupe
{
    public const int FiltreMax = 60, TailleMin = 5, TailleMax = 50, TailleDefaut = 20, PageMax = 10_000;
    public const string ChampOfficine = "officine", ChampFiltre = "filtre";
    public const string RefusNonAutorise = "Cette officine n'a pas ouvert la liste de son stock au groupe du titulaire (ou le groupe n'est plus confirmé).";
    public const string RefusInjoignable = "Serveur central injoignable : la liste du stock du groupe n'est pas disponible pour l'instant.";

    public static string? Filtre(string? f)
    {
        if (string.IsNullOrWhiteSpace(f)) return null;
        var t = f.Trim();
        if (t.Length > FiltreMax) throw new RegleMetierException($"Recherche : {FiltreMax} caractères au plus.", ChampFiltre);
        return t;
    }

    public static (int Page, int Taille) Bornes(int? page, int? taille) =>
        (Math.Clamp(page ?? 1, 1, PageMax), Math.Clamp(taille ?? TailleDefaut, TailleMin, TailleMax));
}

/// <summary>Officines du groupe qui ont ouvert la liste de leur stock (droit « reseau.consulter » ; pack G contrôlé par la route).</summary>
public sealed class ListerOfficinesStockGroupe(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseauStockGroupe client,
    IHorloge horloge)
{
    public async Task<IReadOnlyList<OfficineStockOuvert>> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "voir le stock du groupe", ct);
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        try { return await client.OfficinesStockOuvertAsync(adresse, ct); }
        catch (Exception e) when (RefusReseaux.EstTransport(e, ct)) { throw new RegleMetierException(RegleListeStockGroupe.RefusInjoignable); }
    }
}

/// <summary>
/// Une page de la liste du stock d'une officine du groupe (droit « reseau.consulter » ; pack G contrôlé par la route). Filtre et pagination
/// faits par le serveur central ; chaque page vue est notée au central et montrée à l'officine consultée. Aucune réponse gardée en mémoire.
/// </summary>
public sealed class ConsulterListeStockGroupe(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseauStockGroupe client,
    IHorloge horloge)
{
    public async Task<Page<LigneStockGroupe>> ExecuterAsync(Guid officine, string? filtre, int? page, int? taille, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "voir le stock du groupe", ct);
        if (officine == Guid.Empty) throw new RegleMetierException("Choisissez une officine du groupe.", RegleListeStockGroupe.ChampOfficine);
        var f = RegleListeStockGroupe.Filtre(filtre);
        var (p, t) = RegleListeStockGroupe.Bornes(page, taille);
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        ReponseStockGroupeSync r;
        try { r = await client.StockGroupeAsync(adresse, officine, f, p, t, ct); }
        catch (Exception e) when (RefusReseaux.EstTransport(e, ct)) { throw new RegleMetierException(RegleListeStockGroupe.RefusInjoignable); }
        return r.Statut switch
        {
            "ok" => new Page<LigneStockGroupe>(r.Lignes, (int)Math.Min(int.MaxValue, r.Total), p, t),
            "vide" => new Page<LigneStockGroupe>([], (int)Math.Min(int.MaxValue, r.Total), p, t),
            _ => throw new RegleMetierException(RegleListeStockGroupe.RefusNonAutorise, RegleListeStockGroupe.ChampOfficine)
        };
    }
}

/// <summary>Pages de la liste de MON stock vues par les autres officines du groupe (droit « reseau.consulter »), journal tenu par le central.</summary>
public sealed class ConsulterVuesStockGroupe(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseauStockGroupe client,
    IHorloge horloge)
{
    public async Task<Page<VueStockGroupe>> ExecuterAsync(DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "voir qui a consulté le stock", ct);
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        try { return await client.VuesStockGroupeAsync(adresse, page, ct); }
        catch (Exception e) when (RefusReseaux.EstTransport(e, ct))
        {
            throw new RegleMetierException("Serveur central injoignable : le journal des consultations n’est pas disponible pour l’instant.");
        }
    }
}
