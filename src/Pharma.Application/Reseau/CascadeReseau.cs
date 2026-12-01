using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Reseau;

// ---- Réseau d'officines : recherche en cascade dans tous les réseaux (« go cascade », décisions du titulaire du 2026-11-30, script central 067) ----
// Ordre : groupe du titulaire → réseaux privés → commune → daïra → wilaya → région → national ; une officine interrogée une seule fois.
// Toutes les règles (niveaux, réciprocité, charte, suspensions, limites, plafond, réserve, exclusions, journal) sont appliquées par le central.

/// <summary>
/// Officine trouvée par la cascade. Niveau : groupe, entraide, commune, daira, wilaya, region, national. Resultat : « quantite » (groupe :
/// Quantite et PeremptionProche renseignées) ou « disponible » (ailleurs : jamais la quantité). DistanceKm : depuis le lieu préféré, sinon
/// depuis la commune de l'officine.
/// </summary>
public sealed record OfficineCascade(string Niveau, string? Reseau, string? Libelle, string Nom, string? Telephone, string? Adresse, string? WilayaCode,
    string? Commune, decimal? DistanceKm, string Resultat, int? Quantite, DateOnly? PeremptionProche, DateTime? MajLeUtc);

/// <summary>Niveau (ou réseau privé) non interrogé, avec sa raison (voir <see cref="ChercherCascade.RaisonSaut"/>).</summary>
public sealed record NiveauSaute(string Niveau, string? Reseau, string? Libelle, string Raison);

/// <summary>Réponse du central : Statut « ok » (liste éventuellement vide) ou refus global (non_membre depuis le script central 076, produit_sans_cle,
/// quantite_invalide, lieu_invalide, precedente_inconnue).</summary>
public sealed record ReponseCascadeSync(string Statut, Guid? RechercheId, IReadOnlyList<OfficineCascade> Officines, IReadOnlyList<NiveauSaute> Sautes);

/// <summary>Lieu préféré du patient (facultatif) : Type commune (Id = identifiant), daira (identifiant) ou wilaya (code à deux chiffres).</summary>
public sealed record LieuPrefere(string Type, string Id);

/// <summary>Lieu du référentiel proposé pendant la frappe : Type, Id, libellé et précision (daïra, wilaya) ; Parent : lieu plus large pour « Élargir »
/// (commune → sa daïra, sinon sa wilaya ; daïra → sa wilaya ; wilaya : aucun).</summary>
public sealed record LieuReferentiel(string Type, string Id, string Libelle, string? Detail, string? ParentType = null, string? ParentId = null, string? ParentLibelle = null);

public sealed record ResultatCascade(string Produit, int Quantite, Guid? RechercheId, LieuPrefere? Lieu, IReadOnlyList<OfficineCascade> Officines,
    IReadOnlyList<NiveauSaute> Sautes, DateTime ReponduLeUtc);

/// <summary>Accès au serveur central pour la cascade (implémentation : client du central, même certificat que la synchronisation).</summary>
public interface IClientReseauCascade
{
    Task<ReponseCascadeSync> RechercherCascadeAsync(string adresse, string? numEnregistrement, string? codeBarre, int quantite, string? lieuType,
        string? lieu, Guid? precedente, CancellationToken ct = default);
}

/// <summary>Règles du lieu préféré, testées sans base (le central les revérifie).</summary>
public static class RegleLieu
{
    public static readonly string[] Types = ["commune", "daira", "wilaya"];

    /// <summary>Message d'erreur, ou null si le lieu est absent ou bien formé.</summary>
    public static string? Verifier(string? type, string? id)
    {
        var t = string.IsNullOrWhiteSpace(type) ? null : type.Trim();
        var i = string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        if (t is null && i is null) return null;
        if (t is null || i is null || !Types.Contains(t)) return "Lieu inconnu : choisissez une commune, une daïra ou une wilaya dans la liste.";
        var forme = t == "wilaya" ? i.Length == 2 && i.All(char.IsAsciiDigit) : i.Length is >= 1 and <= 6 && i.All(char.IsAsciiDigit);
        return forme ? null : "Lieu inconnu : choisissez une commune, une daïra ou une wilaya dans la liste.";
    }
}

/// <summary>
/// Lieux du référentiel (wilayas, daïras, communes, script 180 : mêmes identifiants qu'au central) dont le nom contient le texte tapé, sans
/// majuscules ni accents ; 2 lettres au moins, 10 propositions au plus (droit « reseau.consulter »).
/// </summary>
public sealed class RechercherLieux(IReseauDepot depot, IPermissionService droits)
{
    public const int Max = 10;

    public async Task<IReadOnlyList<LieuReferentiel>> ExecuterAsync(string? texte, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "chercher un lieu", ct);
        var t = (texte ?? "").Trim();
        if (t.Length < 2) return [];
        return await depot.LieuxAsync(t.Length > 60 ? t[..60] : t, Max, ct);
    }
}

/// <summary>
/// Recherche en cascade d'un produit dans tous les réseaux de l'officine (droit « reseau.consulter »). Quantité de 1 à 999 (au-delà de 20,
/// seul le groupe du titulaire est interrogé). Lieu préféré facultatif ; « Élargir » : <paramref name="precedente"/> = identifiant rendu
/// par la recherche précédente (les officines déjà interrogées ne le sont pas de nouveau). Aucune réponse gardée en mémoire.
/// </summary>
public sealed class ChercherCascade(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseauCascade client,
    IReseauDepot reseau, IHorloge horloge, DemandesReseauEnAttente? attente = null, GardeEquivalentAilleurs? garde = null)
{
    public const int QuantiteMax = 999, QuantiteMaxHorsGroupe = 20;
    public const string ChampQuantite = "quantite", ChampProduit = "produit", ChampLieu = "lieu";

    /// <summary>Message court pour un refus global du central (table RefusReseaux).</summary>
    public static string? Refus(string statut) => RefusReseaux.DuStatut(statut, RechercheReseau.Cascade, QuantiteMax)?.Message;

    /// <summary>Raison d'un niveau non interrogé, en clair.</summary>
    public static string RaisonSaut(string raison) => raison switch
    {
        "non_membre" => "vous n’en êtes pas membre",
        "non_adherent" => "serveur central à mettre à jour (il exige encore le partage de votre stock)",
        "suspendu" => "vos recherches y sont suspendues",
        "charte" => "charte des réseaux non signée",
        "indisponible_rs4" => "recherche hors groupe en préparation",
        "quantite" => $"plus de {QuantiteMaxHorsGroupe} boîtes : groupe du titulaire seulement",
        "limite" => "limite de recherches du jour atteinte",
        "rafale" => "trop de recherches en peu de temps : patientez une minute",
        "essais" => "trop de quantités différentes pour ce produit aujourd’hui",
        _ => "non interrogé"
    };

    /// <summary>Libellé d'un niveau (colonne « Trouvée dans »).</summary>
    public static string LibelleNiveau(string niveau) => niveau switch
    {
        "groupe" => "Groupe du titulaire",
        "entraide" => "Réseau privé",
        "commune" => "Commune",
        "daira" => "Daïra",
        "wilaya" => "Wilaya",
        "region" => "Région",
        "national" => "National",
        _ => niveau
    };

    /// <param name="poste">Poste qui cherche : un refus pour indisponibilité est gardé pour le prévenir au retour du service.</param>
    public async Task<ResultatCascade> ExecuterAsync(long produitId, int quantite, string? lieuType, string? lieu, Guid? precedente, long utilisateurId,
        CancellationToken ct = default, string? poste = null)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "chercher dans les réseaux", ct);
        if (quantite < 1 || quantite > QuantiteMax) throw new RegleMetierException($"Quantité souhaitée : de 1 à {QuantiteMax} boîtes.", ChampQuantite);
        if (RegleLieu.Verifier(lieuType, lieu) is { } erreurLieu) throw new RegleMetierException(erreurLieu, ChampLieu);
        // Script 202 : équivalent en stock vendable dans la pharmacie → raison donnée par ce vendeur exigée (le poste ne peut pas la contourner)
        if (garde is not null) await garde.ExigerAsync(produitId, utilisateurId, ct);
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        var produit = await reseau.ProduitAsync(produitId, ct) ?? throw new RegleMetierException("Produit introuvable.", ChampProduit);
        if (string.IsNullOrWhiteSpace(produit.NumEnregistrement) && string.IsNullOrWhiteSpace(produit.CodeBarre))
            throw new RegleMetierException(ChercherStockGroupe.RefusSansCle, ChampProduit);
        var lieuChoisi = string.IsNullOrWhiteSpace(lieuType) ? null : new LieuPrefere(lieuType.Trim(), lieu!.Trim());

        ReponseCascadeSync r;
        try { r = await client.RechercherCascadeAsync(adresse, produit.NumEnregistrement, produit.CodeBarre, quantite, lieuChoisi?.Type, lieuChoisi?.Id, precedente, ct); }
        catch (Exception e) when (RefusReseaux.EstTransport(e, ct))
        {
            var refus = RefusReseaux.DeLErreur(e, ct)!;
            // « Élargir » (recherche précédente) n'est pas gardé : il dépend d'une recherche qui aura expiré
            if (refus.Transitoire && poste is not null && precedente is null)
                attente?.Noter(poste, utilisateurId, produitId, produit.Nom, quantite, "cascade", null);
            throw new RegleMetierException(refus.Message);
        }
        if (RefusReseaux.DuStatut(r.Statut, RechercheReseau.Cascade, QuantiteMax) is { } refusCentral)
            throw new RegleMetierException(refusCentral.Message, refusCentral.Champ);
        return new ResultatCascade(produit.Nom, quantite, r.RechercheId, lieuChoisi, r.Officines, r.Sautes, horloge.MaintenantUtc);
    }
}
