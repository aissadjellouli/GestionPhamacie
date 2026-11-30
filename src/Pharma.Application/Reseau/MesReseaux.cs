using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Reseau;

// ---- Réseau d'officines : « Mes réseaux » sur le poste, en lecture seule (script central 061) ----

/// <summary>Réseau par défaut rejoint (niveau : national, region, wilaya, daira, commune) avec son libellé.</summary>
public sealed record ReseauDefautRejoint(string Niveau, string Libelle);

/// <summary>
/// Un réseau de l'officine pour le tableau du poste (script central 066) : réseaux par défaut, rejoints ou non, et réseaux d'entraide dont elle est
/// membre. Reseau : clé « defaut:niveau » ou « entraide:identifiant » (celle des exceptions de réglage). Genre : defaut ou entraide. Indisponible :
/// pourquoi un réseau par défaut ne peut pas être rejoint (wilaya, commune, daira_a_confirmer). Jamais un nom de membre.
/// </summary>
public sealed record ReseauListe(string Reseau, string Genre, string? Niveau, string Libelle, bool Prive, bool Rejoint, int Membres,
    int DemandesEnAttente, int VotesEnAttente, string? Indisponible)
{
    public bool EstDefaut => Genre == "defaut";
}

/// <summary>Réseau d'entraide dont l'officine est membre : intitulé, public ou privé, nombre de membres, demandes d'entrée et votes en attente. Jamais de nom de membre.</summary>
public sealed record ReseauEntraideRejoint(string Intitule, bool Prive, int Membres, int DemandesEnAttente, int VotesEnAttente);

/// <summary>
/// État des réseaux de l'officine relu au serveur central. CharteVersion : version courante ; CharteSigneeVersion : dernière version
/// signée par l'officine (vide si jamais signée). Le groupe du titulaire n'est actif que si chaque officine du groupe a confirmé.
/// CharteValable (script central 078) : la signature de l'officine vaut pour la version courante (signature de cette version, ou d'une
/// version antérieure encore valable : la version 2 ne fait que retirer l'engagement de réciprocité) ; null : central antérieur au 078.
/// </summary>
public sealed record EtatMesReseaux(int? CharteVersion, int? CharteSigneeVersion, bool GroupeConfirme, int AutresOfficines, int AutresConfirmees,
    int DemandesEnAttente, int VotesEnAttente, IReadOnlyList<ReseauDefautRejoint> Defaut, IReadOnlyList<ReseauEntraideRejoint> Entraide,
    IReadOnlyList<ReseauListe>? Liste = null, bool? CharteValable = null)
{
    /// <summary>Tous les réseaux de l'officine (script central 066) ; vide si le central est d'avant le 066.</summary>
    public IReadOnlyList<ReseauListe> Reseaux => Liste ?? [];

    /// <summary>La charte est valablement signée : réponse du central (078), sinon signature de la version courante (central antérieur).</summary>
    public bool CharteSignee => CharteValable ?? (CharteVersion is { } v && CharteSigneeVersion == v);

    /// <summary>Le groupe fonctionne pour cette officine : elle a confirmé, il existe d'autres officines et chacune a confirmé.</summary>
    public bool GroupeActif => GroupeConfirme && AutresOfficines > 0 && AutresConfirmees == AutresOfficines;
}

/// <summary>
/// Résultat de la consultation. Etat vide : Indisponible dit pourquoi (« injoignable » : serveur central injoignable et aucune réponse
/// assez récente ; « non_activee » : synchronisation non activée). DeLaMemoire : dernière réponse gardée, à montrer avec ReponduLeUtc.
/// </summary>
public sealed record ResultatMesReseaux(EtatMesReseaux? Etat, DateTime? ReponduLeUtc, bool DeLaMemoire, string? Indisponible)
{
    public const string Injoignable = "injoignable", NonActivee = "non_activee";
}

/// <summary>Dernière réponse « Mes réseaux » (mémoire du serveur de l'officine, singleton) : quelques minutes au plus, jamais présentée comme fraîche.</summary>
public sealed class MemoireMesReseaux
{
    /// <summary>Âge maximal d'une réponse gardée, quand le central est injoignable.</summary>
    public static readonly TimeSpan Duree = TimeSpan.FromMinutes(5);

    private readonly object verrou = new();
    private (EtatMesReseaux Etat, DateTime Le)? derniere;

    public void Garder(EtatMesReseaux etat, DateTime leUtc) { lock (verrou) derniere = (etat, leUtc); }

    public (EtatMesReseaux Etat, DateTime Le)? Lire(DateTime maintenantUtc)
    {
        lock (verrou) return derniere is { } d && maintenantUtc - d.Le <= Duree && maintenantUtc >= d.Le ? d : null;
    }
}

/// <summary>
/// Réseaux de l'officine, relus au serveur central (droit « reseau.regler », celui des réglages du réseau ; pack G par la route). Lecture
/// seule : l'adhésion se fait au central par le titulaire. Ne bloque jamais l'écran : central injoignable ou synchronisation non activée
/// = résultat « indisponible » ; central injoignable avec une réponse de moins de 5 minutes = cette réponse, marquée « de la mémoire ».
/// </summary>
public sealed class ConsulterMesReseaux(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseau client,
    MemoireMesReseaux memoire, IHorloge horloge)
{
    public async Task<ResultatMesReseaux> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler, "voir les réseaux de l’officine", ct);
        string adresse;
        try { adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct); }
        catch (RegleMetierException)
        {
            return new ResultatMesReseaux(null, null, false, ResultatMesReseaux.NonActivee);
        }
        try
        {
            var etat = await client.MesReseauxAsync(adresse, ct);
            var le = horloge.MaintenantUtc;
            memoire.Garder(etat, le);
            return new ResultatMesReseaux(etat, le, false, null);
        }
        catch (Exception e) when (e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return memoire.Lire(horloge.MaintenantUtc) is { } d
                ? new ResultatMesReseaux(d.Etat, d.Le, true, null)
                : new ResultatMesReseaux(null, null, false, ResultatMesReseaux.Injoignable);
        }
    }
}
