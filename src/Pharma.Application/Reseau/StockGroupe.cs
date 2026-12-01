using System.Collections.Concurrent;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Reseau;

// ---- Réseau d'officines, stock du groupe du titulaire (lot RS2, scripts 179 et central 046 ; docs/regles-metier.md) ----

/// <summary>
/// Une officine du groupe. Resultat : quantite (Quantite = boîtes utilisables : stock moins réserve), disponible ou indisponible (réponse
/// oui/non pour la quantité demandée, restriction choisie par cette officine), plafond (quantité demandée au-dessus de son plafond),
/// limite (recherches du jour épuisées chez elle), exclu (produit qu'elle ne partage pas).
/// </summary>
public sealed record DisponibiliteGroupe(Guid Officine, string Nom, string? Telephone, string? WilayaCode, string? Commune, string Resultat,
    int? Quantite, DateOnly? PeremptionProche, DateTime? MajLeUtc);

/// <summary>Réponse du serveur central. Statut : ok, non_membre (script central 076), non_adherent (central antérieur), produit_sans_cle,
/// quantite_invalide.</summary>
public sealed record ReponseGroupeSync(string Statut, IReadOnlyList<DisponibiliteGroupe> Officines);

/// <summary>Consultation du stock de cette officine par une autre (officine nommée dans le groupe du titulaire).</summary>
public sealed record ConsultationReseau(DateTime LeUtc, string? Officine, string Cercle, string Cle, int QuantiteDemandee, string Resultat);

/// <summary>Résultat d'une recherche : réponse du central, ou dernière réponse gardée si le central est injoignable (DeLaMemoire).</summary>
public sealed record ResultatStockGroupe(string Produit, int Quantite, IReadOnlyList<DisponibiliteGroupe> Officines, DateTime ReponduLeUtc, bool DeLaMemoire);

/// <summary>Produit de cette officine tel qu'il se cherche dans le réseau (clé commune : n° d'enregistrement, sinon code-barres).</summary>
public sealed record ProduitReseau(long Id, string Nom, string? NumEnregistrement, string? CodeBarre);

/// <summary>Accès au serveur central pour le réseau (implémentation : client du central, même certificat que la synchronisation).</summary>
public interface IClientReseau
{
    Task<ReponseGroupeSync> RechercherGroupeAsync(string adresse, string? numEnregistrement, string? codeBarre, int quantite, CancellationToken ct = default);
    Task<Page<ConsultationReseau>> ConsultationsAsync(string adresse, DemandePage page, CancellationToken ct = default);
    /// <summary>Script central 060 : état de la confirmation du groupe du titulaire pour cette officine.</summary>
    Task<EtatConfirmationGroupe> EtatGroupeAsync(string adresse, CancellationToken ct = default);
    /// <summary>Script central 060 : confirme (ou retire la confirmation) ; rend le nouvel état.</summary>
    Task<EtatConfirmationGroupe> ConfirmerGroupeAsync(string adresse, bool confirme, CancellationToken ct = default);
    /// <summary>Script central 061 : réseaux de cette officine (par défaut, entraide, charte, groupe), en lecture seule.</summary>
    Task<EtatMesReseaux> MesReseauxAsync(string adresse, CancellationToken ct = default);
}

/// <summary>
/// Dernière réponse par produit et quantité (mémoire du serveur de l'officine, 200 recherches au plus) : montrée avec son heure quand
/// le serveur central est injoignable ; jamais présentée comme fraîche. Singleton.
/// </summary>
public sealed class MemoireStockGroupe
{
    public const int Max = 200;
    private readonly ConcurrentDictionary<(long, int), ResultatStockGroupe> reponses = new();

    public void Garder(long produitId, ResultatStockGroupe r)
    {
        if (reponses.Count >= Max && !reponses.ContainsKey((produitId, r.Quantite))) reponses.Clear();
        reponses[(produitId, r.Quantite)] = r;
    }

    public ResultatStockGroupe? Lire(long produitId, int quantite) =>
        reponses.TryGetValue((produitId, quantite), out var r) ? r with { DeLaMemoire = true } : null;
}

/// <summary>
/// Recherche d'un produit dans le stock des autres officines du groupe du titulaire (droit « reseau.consulter », pack G par la route).
/// Le partage passe par le serveur central : synchronisation activée exigée. Réciprocité, restrictions de chaque officine, limites et
/// journal des consultations sont appliqués par le central (script 046). Central injoignable : dernière réponse gardée, avec son heure.
/// </summary>
public sealed class ChercherStockGroupe(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseau client,
    IReseauDepot reseau, MemoireStockGroupe memoire, IHorloge horloge, DemandesReseauEnAttente? attente = null, GardeEquivalentAilleurs? garde = null)
{
    public const int QuantiteMax = 999;
    public const string ChampQuantite = "quantite", ChampProduit = "produit";
    public const string RefusNonActivee = RefusReseaux.SynchronisationNonActivee;
    /// <summary>Serveur central antérieur au script 076 (il exige encore le partage du stock de l'officine qui cherche).</summary>
    public const string RefusNonAdherent = "Le serveur central exige encore le partage de votre stock : il doit être mis à jour.";
    public const string RefusSansCle = RefusReseaux.SansCle;
    public const string RefusInjoignable = RefusReseaux.Injoignable;

    /// <param name="poste">Poste qui cherche : un refus pour indisponibilité est gardé pour le prévenir au retour du service.</param>
    public async Task<ResultatStockGroupe> ExecuterAsync(long produitId, int quantite, long utilisateurId, CancellationToken ct = default, string? poste = null)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "chercher dans le stock du réseau d’officines", ct);
        if (quantite < 1 || quantite > QuantiteMax) throw new RegleMetierException($"Quantité souhaitée : de 1 à {QuantiteMax} boîtes.", ChampQuantite);
        // Script 202 : équivalent en stock vendable dans la pharmacie → raison donnée par ce vendeur exigée (le poste ne peut pas la contourner)
        if (garde is not null) await garde.ExigerAsync(produitId, utilisateurId, ct);
        var adresse = await AdresseAsync(depot, certificat, horloge, ct);
        var produit = await reseau.ProduitAsync(produitId, ct) ?? throw new RegleMetierException("Produit introuvable.", ChampProduit);
        if (string.IsNullOrWhiteSpace(produit.NumEnregistrement) && string.IsNullOrWhiteSpace(produit.CodeBarre))
            throw new RegleMetierException(RefusSansCle, ChampProduit);

        ReponseGroupeSync r;
        try { r = await client.RechercherGroupeAsync(adresse, produit.NumEnregistrement, produit.CodeBarre, quantite, ct); }
        catch (Exception e) when (RefusReseaux.EstTransport(e, ct))
        {
            var refus = RefusReseaux.DeLErreur(e, ct)!;
            // Service momentanément hors d'atteinte : dernière réponse gardée, avec son heure ; sinon refus court (et vendeur prévenu au retour)
            if (refus.Transitoire && memoire.Lire(produitId, quantite) is { } gardee) return gardee;
            if (refus.Transitoire && poste is not null) attente?.Noter(poste, utilisateurId, produitId, produit.Nom, quantite, "groupe", null);
            throw new RegleMetierException(refus.Message);
        }
        if (RefusReseaux.DuStatut(r.Statut, RechercheReseau.Groupe, QuantiteMax) is { } refusCentral)
            throw new RegleMetierException(refusCentral.Message, refusCentral.Champ);
        var resultat = new ResultatStockGroupe(produit.Nom, quantite, r.Officines, horloge.MaintenantUtc, false);
        memoire.Garder(produitId, resultat);
        return resultat;
    }

    /// <summary>
    /// Dernière réponse gardée pour ce produit et cette quantité, SANS appel au central (décision du titulaire du 2026-11-30) : quand le
    /// central est injoignable, le poste la montre avec son heure et grise seulement une nouvelle recherche. Null : aucune réponse gardée.
    /// </summary>
    public async Task<ResultatStockGroupe?> ReponseGardeeAsync(long produitId, int quantite, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "chercher dans le stock du réseau d’officines", ct);
        return quantite is < 1 or > QuantiteMax ? null : memoire.Lire(produitId, quantite);
    }

    /// <summary>Adresse du central si la synchronisation est utilisable (activée, adresse réglée, serveur activé, certificat non échu).</summary>
    internal static async Task<string> AdresseAsync(IEnvoiSyncDepot depot, ICertificatSync certificat, IHorloge horloge, CancellationToken ct)
    {
        var p = await depot.ParametresAsync(ct);
        CertificatSyncInfo? c;
        try { c = certificat.Lire(); }
        catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException or System.Security.Cryptography.CryptographicException) { c = null; }
        if (!GenererCodeAccesDistant.Activee(p, c, horloge.MaintenantUtc)) throw new RegleMetierException(RefusNonActivee);
        return p.Adresse!;
    }
}

/// <summary>Qui a consulté le stock de cette officine (droit « reseau.consulter ») : journal tenu par le serveur central, paginé.</summary>
public sealed class ConsulterConsultationsReseau(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseau client, IHorloge horloge)
{
    public async Task<Page<ConsultationReseau>> ExecuterAsync(DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "voir qui a consulté le stock", ct);
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        try { return await client.ConsultationsAsync(adresse, page, ct); }
        catch (Exception e) when (e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new RegleMetierException("Serveur central injoignable : le journal des consultations n’est pas disponible pour l’instant.");
        }
    }
}
