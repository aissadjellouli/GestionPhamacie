using Pharma.Application.Commun;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;

namespace Pharma.Application.Reseau;

// ---- Réseau d'officines : retour du service après une recherche refusée pour indisponibilité (décision du titulaire du 2026-11-30) ----
// Seul le poste ET l'employé dont la recherche a été refusée pour indisponibilité (central injoignable, en panne ou saturé) sont prévenus,
// par le flux des postes (signal « reseau_dispo », sans donnée). Jamais de recherche relancée d'elle-même : une recherche = une consultation
// comptée chez les autres officines ; le vendeur décide (bouton « Relancer »).

/// <summary>Recherche refusée pour indisponibilité, gardée jusqu'à la fin de la journée (heure du serveur). Recherche : groupe, cascade ou zone
/// (Reseau : réseau choisi). Prete : le service est revenu, le vendeur peut relancer.</summary>
public sealed record DemandeReseauEnAttente(Guid Id, string Poste, long UtilisateurId, long ProduitId, string Produit, int Quantite, string Recherche,
    string? Reseau, DateTime LeUtc, bool Prete);

/// <summary>
/// Demandes refusées pour indisponibilité (mémoire du serveur de l'officine, singleton). Durée de vie : jusqu'à la fin de la journée où la
/// demande a été faite (le patient au comptoir n'attend pas le lendemain ; la clôture de la journée est le repère du comptoir) ; au plus
/// <see cref="Max"/> demandes (les plus anciennes sont oubliées) ; une seule par poste, employé, produit, quantité et recherche (la plus récente).
/// Aucune donnée du patient : produit, quantité, poste, employé et heure seulement. Perdue au redémarrage de l'API (rien d'essentiel).
/// </summary>
public sealed class DemandesReseauEnAttente(IHorloge horloge)
{
    public const int Max = 200;
    public static readonly string[] Recherches = ["groupe", "cascade", "zone"];

    private readonly object verrou = new();
    private readonly List<DemandeReseauEnAttente> demandes = [];

    private static DateOnly Jour(DateTime utc) => DateOnly.FromDateTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime());

    private void Purger()
    {
        var aujourdhui = Jour(horloge.MaintenantUtc);
        demandes.RemoveAll(d => Jour(d.LeUtc) != aujourdhui);
    }

    /// <summary>Note une recherche refusée pour indisponibilité (remplace la même demande déjà notée).</summary>
    public void Noter(string poste, long utilisateurId, long produitId, string produit, int quantite, string recherche, string? reseau)
    {
        if (string.IsNullOrWhiteSpace(poste) || !Recherches.Contains(recherche)) return;
        lock (verrou)
        {
            Purger();
            demandes.RemoveAll(d => string.Equals(d.Poste, poste, StringComparison.OrdinalIgnoreCase) && d.UtilisateurId == utilisateurId
                                    && d.ProduitId == produitId && d.Quantite == quantite && d.Recherche == recherche && d.Reseau == reseau);
            if (demandes.Count >= Max) demandes.RemoveAt(0);
            demandes.Add(new DemandeReseauEnAttente(Guid.NewGuid(), poste.Trim(), utilisateurId, produitId, produit, quantite, recherche, reseau,
                horloge.MaintenantUtc, false));
        }
    }

    /// <summary>Au moins une demande attend le retour du service (l'essai léger n'a lieu que dans ce cas).</summary>
    public bool EnAttente { get { lock (verrou) { Purger(); return demandes.Any(d => !d.Prete); } } }

    /// <summary>Le service est revenu : les demandes en attente deviennent prêtes ; rend les postes à prévenir (une fois chacun).</summary>
    public IReadOnlyList<string> MarquerPretes()
    {
        lock (verrou)
        {
            Purger();
            var postes = demandes.Where(d => !d.Prete).Select(d => d.Poste).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            for (var i = 0; i < demandes.Count; i++) if (!demandes[i].Prete) demandes[i] = demandes[i] with { Prete = true };
            return postes;
        }
    }

    /// <summary>Demandes prêtes de CE poste et de CET employé (jamais celles d'un autre).</summary>
    public IReadOnlyList<DemandeReseauEnAttente> Pretes(string poste, long utilisateurId)
    {
        lock (verrou)
        {
            Purger();
            return demandes.Where(d => d.Prete && d.UtilisateurId == utilisateurId && string.Equals(d.Poste, poste, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => d.LeUtc).ToList();
        }
    }

    /// <summary>Le vendeur a relancé ou écarté la demande : elle est oubliée (seulement la sienne, sur son poste).</summary>
    public bool Fermer(Guid id, string poste, long utilisateurId)
    {
        lock (verrou) return demandes.RemoveAll(d => d.Id == id && d.UtilisateurId == utilisateurId
                                                     && string.Equals(d.Poste, poste, StringComparison.OrdinalIgnoreCase)) > 0;
    }
}

/// <summary>
/// Essai léger du retour du service (tâche de fond de l'API, toutes les <see cref="Intervalle"/>) : SEULEMENT s'il y a des demandes en attente ;
/// lit l'état de zone du central (aucune recherche, aucune consultation comptée). Réponse reçue : les demandes deviennent prêtes et les postes
/// concernés sont rendus (à prévenir). Central toujours injoignable ou synchronisation coupée : rien.
/// </summary>
public sealed class SonderRetourReseau(DemandesReseauEnAttente demandes, IEnvoiSyncDepot depot, ICertificatSync certificat, IClientReseauZone client,
    IHorloge horloge)
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromSeconds(60);

    public async Task<IReadOnlyList<string>> ExecuterAsync(CancellationToken ct = default)
    {
        if (!demandes.EnAttente) return [];
        try
        {
            var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
            await client.EtatZoneAsync(adresse, ct);
        }
        catch (RegleMetierException) { return []; }
        catch (Exception e) when (RefusReseaux.EstTransport(e, ct)) { return []; }
        return demandes.MarquerPretes();
    }
}
