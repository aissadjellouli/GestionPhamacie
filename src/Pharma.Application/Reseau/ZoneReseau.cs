using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Reseau;

// ---- Réseau d'officines, lot RS4 : recherche dans les réseaux par défaut et d'entraide, orientation des patients (script central 062) ----
// DÉSACTIVÉ par l'interrupteur « RS4 activé » de l'éditeur (central), faux par défaut, jusqu'à la levée des conditions R1 à R5.

/// <summary>Officine qui PEUT fournir la quantité, ou au moins la moitié (jamais une quantité réelle). Zone : niveau commun (commune, daira, wilaya,
/// region, national). Resultat (script central 130) : « disponible » (Oui : toute la quantité demandée, réserve déduite) ou « majorite » (au moins
/// la moitié, sans le tout) ; moins de la moitié : l'officine n'est pas rendue.</summary>
public sealed record OfficineZone(string Nom, string? Telephone, string? Adresse, string? WilayaCode, string? Commune, string Zone, decimal? DistanceKm, DateTime? MajLeUtc,
    string Resultat = "disponible");

/// <summary>Réponse du central à une recherche. Statut : ok (liste éventuellement vide), indisponible_rs4, reseau_inconnu, non_adherent, charte, suspendu,
/// produit_sans_cle, quantite_invalide, limite, rafale, essais, produit_exclu.</summary>
public sealed record ReponseZoneSync(string Statut, IReadOnlyList<OfficineZone> Officines);

/// <summary>Réseau de recherche de l'officine : clé (« defaut:commune », « entraide:&lt;uuid&gt; »), libellé, prêt (cercle activé et charte signée).</summary>
public sealed record ReseauRecherche(string Reseau, string Libelle, bool Pret);

/// <summary>État de l'interrupteur « RS4 activé » et réseaux de recherche (aucun quand il est faux). Membre (script central 076) : l'officine est
/// membre d'au moins un réseau, même interrupteur faux ; null : central antérieur (inconnu).</summary>
public sealed record EtatZoneSync(bool Actif, IReadOnlyList<ReseauRecherche> Reseaux, bool? Membre = null);

/// <summary>Résultat de l'état pour le poste. Indisponible : « injoignable » ou « non_activee » ; Actif faux : le poste n'affiche rien de RS4.
/// Membre : selon le central (null : inconnu).</summary>
public sealed record ResultatEtatZone(bool Actif, IReadOnlyList<ReseauRecherche> Reseaux, string? Indisponible, bool? Membre = null)
{
    public const string Injoignable = "injoignable", NonActivee = "non_activee";
    public const string BlocageSynchronisation = "synchronisation", BlocageInjoignable = "injoignable", BlocageNonMembre = "non_membre";

    /// <summary>
    /// Pourquoi la recherche ailleurs est montrée DÉSACTIVÉE (décision du titulaire du 2026-11-30), avec son message court ; null : rien ne
    /// l'empêche (ou rien n'est à montrer : interrupteur de l'éditeur faux, pack G absent, géré par l'écran). Ordre : synchronisation non
    /// activée, central injoignable, membre d'aucun réseau (état du central). Le code d'activation « non lié au serveur » (version 1) ne bloque
    /// pas la recherche : il n'est pas une cause (OffreCourante : ce code reste accepté, ses packs aussi).
    /// </summary>
    public (string Code, string Message)? Blocage => Indisponible switch
    {
        NonActivee => (BlocageSynchronisation, RefusReseaux.SynchronisationNonActivee),
        Injoignable => (BlocageInjoignable, RefusReseaux.Injoignable),
        _ => Membre == false ? (BlocageNonMembre, RefusReseaux.NonMembre) : null
    };
}

/// <summary>Résultat d'une recherche dans un réseau : officines qui peuvent fournir, les plus proches d'abord.</summary>
public sealed record ResultatZone(string Produit, int Quantite, string Reseau, IReadOnlyList<OfficineZone> Officines, DateTime ReponduLeUtc);

/// <summary>Accès au serveur central pour RS4 (implémentation : client du central, même certificat que la synchronisation).</summary>
public interface IClientReseauZone
{
    Task<EtatZoneSync> EtatZoneAsync(string adresse, CancellationToken ct = default);
    Task<ReponseZoneSync> RechercherZoneAsync(string adresse, string reseau, string? numEnregistrement, string? codeBarre, int quantite, CancellationToken ct = default);
}

/// <summary>Dernier état connu de l'interrupteur (mémoire du serveur de l'officine, singleton) : 5 minutes au plus, jamais présenté comme frais.</summary>
public sealed class MemoireEtatZone
{
    public static readonly TimeSpan Duree = TimeSpan.FromMinutes(5);

    private readonly object verrou = new();
    private (EtatZoneSync Etat, DateTime Le)? derniere;

    public void Garder(EtatZoneSync etat, DateTime leUtc) { lock (verrou) derniere = (etat, leUtc); }

    public EtatZoneSync? Lire(DateTime maintenantUtc)
    {
        lock (verrou) return derniere is { } d && maintenantUtc >= d.Le && maintenantUtc - d.Le <= Duree ? d.Etat : null;
    }
}

/// <summary>
/// État de la recherche dans les réseaux (droit « reseau.consulter » ; pack G par la route). Ne bloque jamais un écran : central injoignable
/// ou synchronisation non activée = « indisponible », rien n'est affiché de RS4. Interrupteur faux = Actif faux.
/// </summary>
public sealed class ConsulterEtatZone(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseauZone client,
    MemoireEtatZone memoire, IHorloge horloge)
{
    public async Task<ResultatEtatZone> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "voir les réseaux de recherche", ct);
        string adresse;
        try { adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct); }
        catch (RegleMetierException) { return new ResultatEtatZone(false, [], ResultatEtatZone.NonActivee); }
        try
        {
            var etat = await client.EtatZoneAsync(adresse, ct);
            memoire.Garder(etat, horloge.MaintenantUtc);
            return new ResultatEtatZone(etat.Actif, etat.Actif ? etat.Reseaux : [], null, etat.Membre);
        }
        catch (Exception e) when (e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return memoire.Lire(horloge.MaintenantUtc) is { } d
                ? new ResultatEtatZone(d.Actif, d.Actif ? d.Reseaux : [], null, d.Membre)
                : new ResultatEtatZone(false, [], ResultatEtatZone.Injoignable);
        }
    }
}

/// <summary>
/// Recherche d'un produit dans UN réseau par défaut ou d'entraide de l'officine (droit « reseau.consulter »). Réponse oui/non pour la quantité
/// souhaitée (1 à 20) : jamais une quantité réelle, un prix ni un fournisseur. Toutes les règles (interrupteur de l'éditeur, adhésion,
/// charte, limites, plafond, catégorie du produit, détection des abus) sont appliquées par le serveur central (script 062). Aucune réponse
/// gardée en mémoire : un réseau hors groupe n'est jamais rejoué du cache.
/// </summary>
public sealed class ChercherZone(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseauZone client,
    IReseauDepot reseau, IHorloge horloge, DemandesReseauEnAttente? attente = null, GardeEquivalentAilleurs? garde = null)
{
    public const int QuantiteMax = 20;
    public const string ChampQuantite = "quantite", ChampProduit = "produit", ChampReseau = "reseau";
    public const string RefusEnPreparation = RefusReseaux.Desactivee;
    public const string RefusInjoignable = RefusReseaux.Injoignable;

    /// <summary>Message court pour chaque statut de refus du central (table RefusReseaux ; aucun détail sur les autres officines).</summary>
    public static string? Refus(string statut) => RefusReseaux.DuStatut(statut, RechercheReseau.Zone, QuantiteMax)?.Message;

    /// <param name="poste">Poste qui cherche : un refus pour indisponibilité est gardé pour le prévenir au retour du service.</param>
    public async Task<ResultatZone> ExecuterAsync(long produitId, string? reseauChoisi, int quantite, long utilisateurId, CancellationToken ct = default,
        string? poste = null)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "chercher dans un réseau", ct);
        if (quantite < 1 || quantite > QuantiteMax) throw new RegleMetierException($"Quantité souhaitée : de 1 à {QuantiteMax} boîtes.", ChampQuantite);
        if (string.IsNullOrWhiteSpace(reseauChoisi)) throw new RegleMetierException("Choisissez un réseau.", ChampReseau);
        // Script 202 : équivalent en stock vendable dans la pharmacie → raison donnée par ce vendeur exigée (le poste ne peut pas la contourner)
        if (garde is not null) await garde.ExigerAsync(produitId, utilisateurId, ct);
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        var produit = await reseau.ProduitAsync(produitId, ct) ?? throw new RegleMetierException("Produit introuvable.", ChampProduit);
        if (string.IsNullOrWhiteSpace(produit.NumEnregistrement) && string.IsNullOrWhiteSpace(produit.CodeBarre))
            throw new RegleMetierException(ChercherStockGroupe.RefusSansCle, ChampProduit);

        ReponseZoneSync r;
        try { r = await client.RechercherZoneAsync(adresse, reseauChoisi.Trim(), produit.NumEnregistrement, produit.CodeBarre, quantite, ct); }
        catch (Exception e) when (RefusReseaux.EstTransport(e, ct))
        {
            var refus = RefusReseaux.DeLErreur(e, ct)!;
            if (refus.Transitoire && poste is not null) attente?.Noter(poste, utilisateurId, produitId, produit.Nom, quantite, "zone", reseauChoisi.Trim());
            throw new RegleMetierException(refus.Message);
        }
        if (RefusReseaux.DuStatut(r.Statut, RechercheReseau.Zone, QuantiteMax) is { } refusCentral)
            throw new RegleMetierException(refusCentral.Message, refusCentral.Champ);
        return new ResultatZone(produit.Nom, quantite, reseauChoisi.Trim(), r.Officines, horloge.MaintenantUtc);
    }
}
