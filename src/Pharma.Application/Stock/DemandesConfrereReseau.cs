using Pharma.Application.Commun;
using Pharma.Application.Referentiels;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Stock;

// =====================================================================================================================================
// Lot 2c (« go lot 2c » du 2026-12-09, scripts 225 et central 109) : demande d'un produit à une officine du GROUPE du titulaire, par le
// serveur central. Même « pipe » que les ordonnances Tracodex Qarib : toutes les connexions partent de l'officine ; une relève (15 s)
// envoie les demandes à transmettre, les annulations et les clôtures, puis lit la file du central (demandes reçues et état des demandes
// envoyées) ; un signal sans donnée (« confreres ») prévient les postes, qui affichent la pastille et sonnent.
// Fiche confrère non reliée à une officine Tracodex (pharmacie hors Tracodex) : circuit local inchangé (appel, échange saisi à la main).
// Le central ne voit jamais de donnée du patient : produits, quantités, patient qui attend ou revient, nom de l'employé qui demande.
// =====================================================================================================================================

/// <summary>Officine du groupe du titulaire, proposée pour relier une fiche confrère. Relation (central 121) : « groupe », ou « legere » pour une
/// officine légère reliée par une mise en relation acceptée.</summary>
public sealed record OfficineGroupe(Guid Id, string Nom, string? Telephone, string? WilayaCode, string? Commune, string Relation = RegleRelationsLegeres.Groupe);

/// <summary>Mise en relation avec une officine légère, vue au central (H2-1, central 121). Identité de la légère seulement une fois acceptée.
/// RetireePar : « equipee » ou « legere ». Passee (script central 129) : relation acceptée dont la légère est passée au logiciel complet :
/// la fiche n'est plus marquée « officine légère » (continuité des relations, décision du titulaire du 2026-12-12).</summary>
/// <summary>Script central 131 : relation acceptée avant le passage de cette officine (ancienne légère) au logiciel complet.</summary>
public sealed record RelationPasseeCentrale(Guid Id, Guid Officine, string? Nom, string? WilayaCode, string? Commune);

public sealed record RelationLegereCentrale(Guid Id, string Etat, Guid? Legere, string? Nom, string? Telephone, string? WilayaCode, string? Commune,
    string? RetireePar, DateTime ModifieLeUtc, bool Passee = false);

/// <summary>Produit d'une demande entre officines : rang (1, 2…), nom, n° d'enregistrement et code-barres (reconnaissance chez l'autre officine), boîtes.</summary>
public sealed record LigneDemandeReseau(int Rang, string Produit, string? NumEnregistrement, string? CodeBarre, int Quantite);

/// <summary>Quantité accordée par l'officine qui reçoit la demande, par ligne (0 : ligne refusée).</summary>
public sealed record QuantiteAccordee(int Rang, int Quantite);

/// <summary>Lot remis (échange donné) : ligne, n° de lot, péremption, boîtes.</summary>
public sealed record LotRemis(int Rang, string Lot, DateOnly Peremption, int Quantite);

/// <summary>Demande à transmettre au central (canal réseau, état « a_envoyer », demande encore ouverte).</summary>
public sealed record DemandeReseauAEnvoyer(long Id, string Numero, Guid Destinataire, string Employe, bool PatientAttend, IReadOnlyList<LigneDemandeReseau> Lignes);

/// <summary>Demande vue au central. Sens : « recue » (l'officine est la destinataire) ou « envoyee ».</summary>
public sealed record DemandeCentraleConfrere(string Sens, Guid Id, string Numero, Guid OfficineId, string OfficineNom, string? OfficineTelephone,
    string? OfficineWilaya, string Employe, bool PatientAttend, IReadOnlyList<LigneDemandeReseau> Lignes, string Etat, string? Raison,
    IReadOnlyList<QuantiteAccordee>? Reponse, IReadOnlyList<LotRemis>? Remise, DateTime EcheanceUtc, DateTime CreeLeUtc, DateTime ModifieLeUtc);

/// <summary>Demande reçue d'une officine du groupe, lue en local. Confrere : fiche reliée à l'officine qui demande (null : aucune).</summary>
public sealed record DemandeRecue(long Id, Guid CentralId, string Numero, string OfficineNom, string? OfficineTelephone, string? OfficineWilaya,
    long? ConfrereId, string Employe, bool PatientAttend, IReadOnlyList<LigneDemandeReseau> Lignes, string Etat, string? Raison,
    IReadOnlyList<QuantiteAccordee>? Reponse, IReadOnlyList<LotRemis>? Remise, DateTime EcheanceUtc, DateTime EnvoyeeLeUtc, DateTime RecueLeUtc,
    string? ReponduePar, DateTime? RepondueLeUtc, long? EchangeId, string? EchangeNumero)
{
    /// <summary>À traiter : envoyée, pas encore répondue, échéance non passée.</summary>
    public bool ATraiter(DateTime maintenantUtc) => Etat == RegleDemandesReseau.Envoyee && EcheanceUtc > maintenantUtc;
}

/// <summary>Lot 2c-4 : ligne accordée à servir. ProduitId : produit de l'officine reconnu (code-barres, puis n° d'enregistrement, puis nom) ;
/// null : produit inconnu ici, la remise est impossible. Lots : lots qui peuvent être donnés (ni bloqués ni périmés), péremption la plus proche d'abord.</summary>
public sealed record LigneRemise(int Rang, string ProduitDemande, int Demandee, int Accordee, long? ProduitId, string? ProduitLocal,
    IReadOnlyList<LotEchangeable> Lots);

/// <summary>Préparation de la remise d'une demande acceptée : lignes accordées et valeur proposée de l'échange (réglage du titulaire).</summary>
public sealed record PreparationRemise(DemandeRecue Demande, IReadOnlyList<LigneRemise> Lignes, string ValorisationDefaut);

/// <summary>Boîtes d'un lot remises pour une ligne de la demande.</summary>
/// <summary>Boites (revue du 2026-12-16) : codes des boîtes identifiées scannées qui partent, comme pour un échange donné.</summary>
public sealed record SaisieLotRemis(int Rang, long LotId, int Quantite, IReadOnlyList<string>? Boites = null);

/// <summary>Remise faite : échange donné écrit ; Avertissement : le central n'a pas encore pris la remise (injoignable : elle partira à la
/// relève) ou ne l'accepte plus (demande annulée ou expirée entre-temps).</summary>
public sealed record ResultatRemise(EchangeEcrit Echange, string? Avertissement);

/// <summary>Bilan d'une relève : demandes transmises, reçues (nouvelles), changements d'état vus, motif d'arrêt éventuel.</summary>
public sealed record ResultatReleveConfreres(int Envoyees, int Recues, int Changees, string? Arret)
{
    public const string NonActivee = CentralVitrine.NonActivee, Injoignable = CentralVitrine.Injoignable, ServiceAbsent = CentralVitrine.ServiceAbsent;
}

/// <summary>Bilan de l'application de la file du central en local.</summary>
public sealed record BilanFileConfreres(int Recues, int Changees);

/// <summary>Client HTTP du central, routes /api/v1/confreres (certificat et jeton de la synchronisation). Résultat métier : statut stable.</summary>
public interface IClientConfreresCentral
{
    Task<IReadOnlyList<OfficineGroupe>> OfficinesAsync(string adresse, CancellationToken ct = default);
    Task<(string Statut, Guid? Id)> DemanderAsync(string adresse, DemandeReseauAEnvoyer demande, CancellationToken ct = default);
    Task<IReadOnlyList<DemandeCentraleConfrere>> FileAsync(string adresse, DateTime? depuisUtc, CancellationToken ct = default);
    Task<string> RepondreAsync(string adresse, Guid id, bool accepte, string? raison, IReadOnlyList<QuantiteAccordee>? quantites, CancellationToken ct = default);
    Task<string> RemettreAsync(string adresse, Guid id, IReadOnlyList<LotRemis> lots, CancellationToken ct = default);
    Task<string> AnnulerAsync(string adresse, Guid id, string raison, CancellationToken ct = default);
    Task<string> CloturerAsync(string adresse, Guid id, CancellationToken ct = default);

    /// <summary>H2-1 : demande de mise en relation avec une officine légère par son n° d'agrément (statut : envoyee, non_trouvee, deja_reliee, limite).</summary>
    Task<(string Statut, Guid? Id)> DemanderRelationAsync(string adresse, string agrement, CancellationToken ct = default);
    /// <summary>H2-1 : retrait d'une mise en relation en attente ou acceptée (statut : ok, inconnu).</summary>
    Task<string> RetirerRelationAsync(string adresse, Guid id, CancellationToken ct = default);
    /// <summary>H2-1 : mises en relation de l'officine avec des officines légères (200 au plus, les plus récentes).</summary>
    Task<IReadOnlyList<RelationLegereCentrale>> RelationsAsync(string adresse, CancellationToken ct = default);
    /// <summary>Script central 131 : relations acceptées avant le passage de cette officine (ancienne légère) au logiciel complet.</summary>
    Task<IReadOnlyList<RelationPasseeCentrale>> RelationsPasseesAsync(string adresse, CancellationToken ct = default);
    /// <summary>Script central 131 : retrait par l'ancienne légère (statut : ok, inconnu) ; même effet qu'un retrait ordinaire.</summary>
    Task<string> RetirerRelationPasseeAsync(string adresse, Guid id, CancellationToken ct = default);
}

/// <summary>Dépôt local des demandes entre officines par le central (script 225).</summary>
public interface IDemandesConfrereReseau
{
    /// <summary>Demandes ouvertes à transmettre (canal réseau, « a_envoyer »), les plus anciennes d'abord.</summary>
    Task<IReadOnlyList<DemandeReseauAEnvoyer>> AEnvoyerAsync(int max, CancellationToken ct = default);
    Task MarquerEnvoyeeAsync(long id, Guid centralId, CancellationToken ct = default);
    /// <summary>Le central a refusé de transmettre (hors groupe, interrupteur coupé, limite…) : état « refusee » et raison ; la demande reste ouverte (relance locale possible).</summary>
    Task MarquerNonTransmiseAsync(long id, string raison, CancellationToken ct = default);
    /// <summary>Demandes closes en local avant d'avoir été transmises : état « annulee » sans appel au central ; nombre.</summary>
    Task<int> AbandonnerNonTransmisesAsync(CancellationToken ct = default);
    /// <summary>Demandes annulées en local (relance comprise) encore actives au central : identifiant central et raison.</summary>
    Task<IReadOnlyList<(long Id, Guid CentralId, string Raison)>> AAnnulerAsync(int max, CancellationToken ct = default);
    /// <summary>Demandes reçues en local (produit arrivé) dont le central attend la clôture (état « remise »).</summary>
    Task<IReadOnlyList<(long Id, Guid CentralId)>> ACloturerAsync(int max, CancellationToken ct = default);
    /// <summary>Demandes reçues servies par un échange donné (lots en local) dont le central n'a pas encore pris la remise.</summary>
    Task<IReadOnlyList<(long Id, Guid CentralId, IReadOnlyList<LotRemis> Lots)>> ARemettreAsync(int max, CancellationToken ct = default);
    /// <summary>Remise prise par le central : la demande reçue passe à « remise ».</summary>
    Task MarquerRemiseAsync(long id, CancellationToken ct = default);
    /// <summary>Produit de l'officine reconnu pour chaque ligne (code-barres, puis n° d'enregistrement, puis nom exact) ; ligne absente : inconnu.</summary>
    Task<IReadOnlyDictionary<int, long>> ProduitsLocauxAsync(IReadOnlyList<LigneDemandeReseau> lignes, CancellationToken ct = default);
    /// <summary>État au central d'une demande envoyée, après une écriture réussie.</summary>
    Task MarquerEtatAsync(long id, string etat, CancellationToken ct = default);
    Task<DateTime?> CurseurAsync(CancellationToken ct = default);
    /// <summary>File du central appliquée en une transaction (demandes reçues insérées ou mises à jour, état des envoyées), curseur avancé.</summary>
    Task<BilanFileConfreres> AppliquerAsync(IReadOnlyList<DemandeCentraleConfrere> file, DateTime? curseurUtc, CancellationToken ct = default);

    Task<Page<DemandeRecue>> RecuesAsync(string? etat, DemandePage page, CancellationToken ct = default);
    Task<DemandeRecue?> RecueAsync(long id, CancellationToken ct = default);
    /// <summary>Demandes reçues à traiter (envoyées, non échues) : pastille des postes.</summary>
    Task<int> RecuesATraiterAsync(CancellationToken ct = default);
    /// <summary>Réponse enregistrée en local après l'accord du central, journal dans la même transaction.</summary>
    Task EnregistrerReponseAsync(long id, string etat, string? raison, IReadOnlyList<QuantiteAccordee>? quantites, long utilisateurId,
        JournalDansTransaction journal, CancellationToken ct = default);

    /// <summary>Fiche confrère reliée (ou déliée : null) à une officine du groupe ; une officine n'est reliée qu'à une fiche.</summary>
    Task RelierAsync(long confrereId, Guid? officine, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);

    /// <summary>H2-1 : mise en relation demandée depuis la fiche (état « demandee »), journal dans la même transaction.</summary>
    Task EnregistrerRelationAsync(long confrereId, Guid relation, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>H2-1 : mise en relation retirée depuis la fiche : état « retiree », fiche déliée de la légère, journal dans la même transaction.</summary>
    Task RetirerRelationAsync(long confrereId, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Script central 131 : relation reprise de la version légère retirée : fiche déliée de l'officine (si elle l'est encore), journal dans la même transaction.</summary>
    Task RetirerRelationPasseeAsync(long confrereId, Guid officine, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>H2-1 : une fiche a-t-elle une mise en relation en attente ou acceptée (la relève lit alors les relations au central) ?</summary>
    Task<bool> RelationsASuivreAsync(CancellationToken ct = default);
    /// <summary>H2-1 : état des mises en relation lu au central appliqué aux fiches (acceptée : reliée à la légère ; refusée ou retirée :
    /// déliée), journal sans utilisateur ; rend le nombre de fiches changées.</summary>
    Task<int> AppliquerRelationsAsync(IReadOnlyList<RelationLegereCentrale> relations, CancellationToken ct = default);
}

/// <summary>Règles de la mise en relation avec une officine légère (H2-1, central 121 et officine 235), sans accès à la base.</summary>
public static class RegleRelationsLegeres
{
    public const string Groupe = "groupe", Legere = "legere";
    public const string Demandee = "demandee", Acceptee = "acceptee", Refusee = "refusee", Retiree = "retiree";
    public static readonly string[] Etats = [Demandee, Acceptee, Refusee, Retiree];
    public const int AgrementMax = 40;

    /// <summary>N° d'agrément saisi : obligatoire, 40 caractères au plus (normalisé au central : majuscules, espaces retirés).</summary>
    public static string Agrement(string? saisi)
    {
        var a = saisi?.Trim();
        if (string.IsNullOrEmpty(a)) throw new RegleMetierException("Indiquez le n° d'agrément de l'officine légère.", "agrement");
        if (a.Length > AgrementMax) throw new RegleMetierException($"N° d'agrément : {AgrementMax} caractères au plus.", "agrement");
        return a;
    }

    /// <summary>Refus du central à la demande : même message pour une officine inconnue, équipée ou au service fermé (aucune énumération).</summary>
    public static string? MessageDemande(string statut) => statut switch
    {
        "envoyee" => null,
        "non_trouvee" => "Aucune officine légère n'accepte de mise en relation avec ce n° d'agrément : vérifiez-le auprès du confrère.",
        "deja_reliee" => "Une mise en relation avec cette officine est déjà en attente ou acceptée (peut-être depuis une autre fiche).",
        "limite" => "Trop de recherches de n° d'agrément aujourd'hui (10 au plus) : réessayez demain.",
        _ => $"Refus du central ({statut})."
    };

    /// <summary>Libellé de l'état pour le journal et l'écran.</summary>
    public static string Libelle(string? etat) => etat switch
    {
        Demandee => "en attente de la réponse de l'officine légère",
        Acceptee => "acceptée",
        Refusee => "refusée par l'officine légère",
        Retiree => "retirée",
        _ => "aucune"
    };
}

/// <summary>Règles des demandes entre officines par le central, sans accès à la base (testées seules).</summary>
public static class RegleDemandesReseau
{
    public const string Local = "local", Reseau = "reseau";
    public const string AEnvoyer = "a_envoyer", Envoyee = "envoyee", Acceptee = "acceptee", Refusee = "refusee", Remise = "remise",
        Annulee = "annulee", Expiree = "expiree", Recue = "recue";
    public static readonly string[] EtatsCentral = [AEnvoyer, Envoyee, Acceptee, Refusee, Remise, Annulee, Expiree, Recue];
    public static readonly string[] EtatsRecues = [Envoyee, Acceptee, Refusee, Remise, Annulee, Expiree, Recue];
    public const string ListeRefus = Pharma.Domain.Referentiels.RegleMotifs.RefusDemandeConfrere;
    public const int ParReleve = 20, EmployeMax = 80;

    /// <summary>Statuts du central à l'envoi qui ferment la transmission : la raison est montrée au vendeur (relance locale possible).</summary>
    public static string? RaisonNonTransmise(string statut) => statut switch
    {
        "ok" => null,
        "destinataire" => "Officine du groupe inconnue au central : vérifiez le lien de la fiche confrère.",
        "hors_groupe" => "Cette officine ne fait plus partie de votre groupe : appelez le confrère.",
        "indisponible_rs4" => "Demandes entre officines coupées au central pour le moment : appelez le confrère.",
        "limite" => "Trop de demandes envoyées aujourd'hui (30 au plus) : appelez le confrère.",
        "ouvertes" => "Trop de demandes en cours chez ce confrère (20 au plus) : appelez-le.",
        "lignes" => "Produits refusés par le central (1 à 20 lignes, quantités 1 à 999).",
        "employe" => "Nom de l'employé refusé par le central.",
        "numero" => "N° de demande refusé par le central.",
        "relation" => "Mise en relation avec cette officine légère retirée ou pas encore acceptée : appelez le confrère.",
        "service_ferme" => "Les échanges de cette officine légère sont fermés pour le moment : appelez le confrère.",
        _ => $"Refus du central ({statut})."
    };

    /// <summary>Nom de l'employé transmis : nettoyé, 80 caractères au plus (le central le refuse vide).</summary>
    public static string Employe(string? nom)
    {
        var n = string.IsNullOrWhiteSpace(nom) ? "Employé" : string.Join(' ', nom.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return n.Length > EmployeMax ? n[..EmployeMax] : n;
    }

    /// <summary>Quantités accordées : une par ligne demandée, entre 0 et la quantité demandée, au moins une ligne servie.</summary>
    public static IReadOnlyList<QuantiteAccordee> Quantites(DemandeRecue d, IReadOnlyList<QuantiteAccordee>? saisies)
    {
        if (saisies is null || saisies.Count == 0) throw new RegleMetierException("Indiquez les quantités accordées.", "quantites");
        var parRang = new Dictionary<int, int>();
        foreach (var q in saisies)
        {
            var ligne = d.Lignes.FirstOrDefault(l => l.Rang == q.Rang) ?? throw new RegleMetierException("Ligne inconnue dans la demande.", "quantites");
            if (q.Quantite < 0 || q.Quantite > ligne.Quantite)
                throw new RegleMetierException($"{ligne.Produit} : entre 0 et {ligne.Quantite} boîte(s).", "quantites");
            if (!parRang.TryAdd(q.Rang, q.Quantite)) throw new RegleMetierException("Une quantité par ligne.", "quantites");
        }
        if (parRang.Values.All(v => v == 0)) throw new RegleMetierException("Aucune boîte accordée : refusez la demande avec une raison.", "quantites");
        return d.Lignes.Select(l => new QuantiteAccordee(l.Rang, parRang.GetValueOrDefault(l.Rang))).ToList();
    }

    /// <summary>Lots remis 60 au plus, 999 boîtes au plus par lot (limites du central).</summary>
    public const int LotsRemisMax = 60, BoitesParLotMax = 999;

    /// <summary>
    /// Lots de la remise (lot 2c-4) : seulement les lignes accordées, chaque ligne servie en entier (total égal à la quantité accordée), lots du
    /// produit reconnu, ni bloqués ni périmés, sans doublon ; n° de lot accepté par le central (40 caractères, sans caractère de contrôle ni « &lt; &gt; »).
    /// </summary>
    public static IReadOnlyList<LotRemis> LotsRemis(DemandeRecue d, IReadOnlyList<SaisieLotRemis>? saisies, IReadOnlyDictionary<int, long> produits,
        IReadOnlyDictionary<long, LotEchangeable> lots, DateOnly aujourdhui)
    {
        var accordees = (d.Reponse ?? []).Where(q => q.Quantite > 0).ToDictionary(q => q.Rang, q => q.Quantite);
        var servies = (saisies ?? []).Where(s => s.Quantite != 0).ToList();
        if (servies.Count == 0) throw new RegleMetierException("Choisissez les lots à remettre.", "lots");
        if (servies.Count > LotsRemisMax) throw new RegleMetierException($"{LotsRemisMax} lots au plus par remise.", "lots");
        var resultat = new List<LotRemis>();
        foreach (var s in servies)
        {
            var ligne = d.Lignes.FirstOrDefault(l => l.Rang == s.Rang) ?? throw new RegleMetierException("Ligne inconnue dans la demande.", "lots");
            if (!accordees.ContainsKey(s.Rang)) throw new RegleMetierException($"{ligne.Produit} : aucune boîte accordée.", "lots");
            if (!produits.TryGetValue(s.Rang, out var produitId))
                throw new RegleMetierException($"{ligne.Produit} : produit introuvable dans votre stock.", "lots");
            if (!lots.TryGetValue(s.LotId, out var lot) || lot.ProduitId != produitId)
                throw new RegleMetierException($"{ligne.Produit} : choisissez un lot de ce produit.", "lots");
            if (s.Quantite < 1 || s.Quantite > BoitesParLotMax)
                throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : de 1 à {BoitesParLotMax} boîtes.", "lots");
            if (s.Quantite > lot.Quantite) throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : {lot.Quantite} boîte(s) en stock.", "lots");
            if (lot.Bloque) throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : lot bloqué.", "lots");
            if (lot.DatePeremption <= aujourdhui) throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : lot périmé.", "lots");
            if (lot.NumeroLot.Length > 40 || lot.NumeroLot.Any(c => char.IsControl(c) || c is '<' or '>'))
                throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : n° de lot refusé par le serveur central.", "lots");
            if (resultat.Any(r => r.Rang == s.Rang && r.Lot == lot.NumeroLot && r.Peremption == lot.DatePeremption)
                || servies.Count(x => x.LotId == s.LotId) > 1)
                throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : déjà dans la remise.", "lots");
            resultat.Add(new LotRemis(s.Rang, lot.NumeroLot, lot.DatePeremption, s.Quantite));
        }
        foreach (var (rang, accordee) in accordees)
        {
            var total = resultat.Where(r => r.Rang == rang).Sum(r => r.Quantite);
            if (total != accordee)
            {
                var produit = d.Lignes.FirstOrDefault(l => l.Rang == rang)?.Produit ?? $"Ligne {rang}";
                throw new RegleMetierException($"{produit} : {accordee} boîte(s) accordée(s), {total} choisie(s). Remettez exactement les boîtes accordées.", "lots");
            }
        }
        return resultat;
    }

    /// <summary>Réponse du central à une réponse, une remise ou une annulation : message clair ; null si « ok ».</summary>
    public static string? MessageEcriture(string statut, string numero) => statut switch
    {
        "ok" => null,
        "inconnu" => $"La demande {numero} n'existe plus au central.",
        "fige" => $"La demande {numero} a déjà changé d'état (répondue, annulée ou close).",
        "expiree" => $"La demande {numero} a expiré : l'officine qui demande a été prévenue.",
        "raison" => "Raison : 3 à 200 caractères.",
        "quantites" => "Quantités refusées par le central.",
        "lots" => "Lots refusés par le central.",
        _ => $"Refus du central ({statut})."
    };
}

/// <summary>
/// Relève des demandes entre officines (toutes les 15 s) : transmissions, annulations et clôtures d'abord (une écriture jamais en attente
/// derrière la lecture), puis la file du central depuis le curseur. Inactive tant que la synchronisation n'est pas activée. Une panne du
/// central arrête la relève sans rien perdre : tout ce qui reste à transmettre l'est au passage suivant.
/// </summary>
public sealed class ReleverDemandesConfrere(IDemandesConfrereReseau depot, IClientConfreresCentral client, IEnvoiSyncDepot sync, ICertificatSync certificat,
    IHorloge horloge, Caisse.ISignauxCaisse? signaux = null, ReleverMouvementsLegeres? legeres = null,
    ReleverRepriseLegere? reprise = null)
{
    /// <summary>Chevauchement de la relève : la file est relue depuis le curseur moins 2 secondes (application idempotente), aucune modification perdue.</summary>
    public static readonly TimeSpan Chevauchement = TimeSpan.FromSeconds(2);

    public async Task<ResultatReleveConfreres> ExecuterAsync(CancellationToken ct = default)
    {
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(0, 0, 0, ResultatReleveConfreres.NonActivee);
        var envoyees = 0;
        var changees = await depot.AbandonnerNonTransmisesAsync(ct);
        try
        {
            foreach (var d in await depot.AEnvoyerAsync(RegleDemandesReseau.ParReleve, ct))
            {
                var (statut, id) = await client.DemanderAsync(adresse, d, ct);
                if (statut == "ok" && id is { } centralId) { await depot.MarquerEnvoyeeAsync(d.Id, centralId, ct); envoyees++; }
                else await depot.MarquerNonTransmiseAsync(d.Id, RegleDemandesReseau.RaisonNonTransmise(statut) ?? "Réponse du central incomplète.", ct);
                changees++;
            }
            foreach (var (id, centralId, raison) in await depot.AAnnulerAsync(RegleDemandesReseau.ParReleve, ct))
            {
                // ok : annulée au central ; fige, inconnu, expiree : l'état réel arrive avec la file (aucune boucle : l'état quitte « envoyee »/« acceptee »)
                if (await client.AnnulerAsync(adresse, centralId, raison, ct) == "ok") { await depot.MarquerEtatAsync(id, RegleDemandesReseau.Annulee, ct); changees++; }
            }
            // Lot 2c-4 : remises écrites en local (échange donné) que le central n'a pas encore prises ; fige, inconnu, expiree : l'état réel
            // arrive avec la file (la demande quitte « acceptee », aucune boucle)
            foreach (var (id, centralId, lots) in await depot.ARemettreAsync(RegleDemandesReseau.ParReleve, ct))
            {
                if (await client.RemettreAsync(adresse, centralId, lots, ct) == "ok") { await depot.MarquerRemiseAsync(id, ct); changees++; }
            }
            foreach (var (id, centralId) in await depot.ACloturerAsync(RegleDemandesReseau.ParReleve, ct))
            {
                if (await client.CloturerAsync(adresse, centralId, ct) == "ok") { await depot.MarquerEtatAsync(id, RegleDemandesReseau.Recue, ct); changees++; }
            }
            var curseur = await depot.CurseurAsync(ct);
            var file = await client.FileAsync(adresse, curseur is { } c ? c - Chevauchement : null, ct);
            var plusRecent = file.Count == 0 ? (DateTime?)null : file.Max(f => f.ModifieLeUtc);
            var nouveau = plusRecent is { } m && (curseur is null || m > curseur) ? m : curseur;
            var bilan = file.Count == 0 ? new BilanFileConfreres(0, 0) : await depot.AppliquerAsync(file, nouveau, ct);
            changees += bilan.Changees;
            // H2-1 : mises en relation avec une officine légère, lues seulement quand une fiche en attend une réponse ou en a une acceptée
            if (await depot.RelationsASuivreAsync(ct))
                changees += await depot.AppliquerRelationsAsync(await client.RelationsAsync(adresse, ct), ct);
            // H2-4 (scripts 236 et central 124) : règlements et échanges hors demande avec les légères reliées, en dernier (une panne du
            // central ici n'empêche rien de ce qui précède)
            if (legeres is not null) changees += await legeres.ExecuterAsync(adresse, ct);
            // H2-6 (scripts 237 et central 127) : état de la reprise de la version légère (lu tant qu'il n'est pas connu), reprise à noter
            if (reprise is not null) changees += await reprise.ExecuterAsync(adresse, ct);
            if (bilan.Recues > 0 || changees > 0) signaux?.Signaler(Caisse.SortesSignal.Confreres);
            return new(envoyees, bilan.Recues, changees, null);
        }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif)
        {
            if (envoyees > 0 || changees > 0) signaux?.Signaler(Caisse.SortesSignal.Confreres);
            return new(envoyees, 0, changees, motif);
        }
    }
}

/// <summary>
/// Demandes reçues d'une officine du groupe (droit stock.echanger) : liste, réponse (accepter avec les quantités, ou refuser avec une raison
/// de la liste réglable « refus_demande_confrere »). La réponse part tout de suite au central (comme le jugement Qarib) : enregistrée en
/// local seulement s'il l'accepte. Lien d'une fiche confrère à une officine du groupe.
/// </summary>
public sealed class GererDemandesRecues(IDemandesConfrereReseau depot, IClientConfreresCentral client, IEnvoiSyncDepot sync, ICertificatSync certificat,
    IHorloge horloge, IPermissionService droits, MotifsActifs motifs, IEchangesOfficines echanges, Caisse.ISignauxCaisse? signaux = null,
    EnregistrerEchange? enregistrer = null)
{
    public Task<Page<DemandeRecue>> ListerAsync(string? etat, DemandePage page, CancellationToken ct = default)
    {
        var e = string.IsNullOrWhiteSpace(etat) ? null : etat.Trim().ToLowerInvariant();
        if (e is not null && e != "a_traiter" && !RegleDemandesReseau.EtatsRecues.Contains(e)) throw new RegleMetierException("État inconnu.", "etat");
        return depot.RecuesAsync(e, page, ct);
    }

    public Task<DemandeRecue?> LireAsync(long id, CancellationToken ct = default) => depot.RecueAsync(id, ct);

    public Task<int> ATraiterAsync(CancellationToken ct = default) => depot.RecuesATraiterAsync(ct);

    public async Task AccepterAsync(long id, IReadOnlyList<QuantiteAccordee>? quantites, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var d = await ATraiterAsync(id, ct);
        var q = RegleDemandesReseau.Quantites(d, quantites);
        // H2-5 (central 126) : demande d'une officine légère (fiche reliée) : psychotropes et stupéfiants refusés dès l'acceptation, en plus du
        // refus du central (référentiel) et de celui de la remise (double contrôle, H-S3)
        if (d.ConfrereId is { } confrereId && await echanges.ConfrereAsync(confrereId, ct) is { OfficineLegere: true } legere)
        {
            var produits = await depot.ProduitsLocauxAsync(d.Lignes, ct);
            foreach (var l in d.Lignes.Where(l => q.Any(x => x.Rang == l.Rang && x.Quantite > 0)))
                if (produits.TryGetValue(l.Rang, out var pid))
                    RegleEchanges.ExigerHorsLegere((await echanges.ProduitAsync(pid, ct))?.SousRegistre == true, legere, l.Produit, "quantites");
        }
        await EcrireAsync(d, true, null, q, utilisateurId, "demande_recue_acceptee", new Dictionary<string, object?>
        {
            ["numero"] = d.Numero, ["officine"] = d.OfficineNom, ["employe_demandeur"] = d.Employe,
            ["quantites"] = string.Join(" ; ", d.Lignes.Select(l => $"{l.Produit} : {q.First(x => x.Rang == l.Rang).Quantite}/{l.Quantite}"))
        }, ct);
    }

    public async Task RefuserAsync(long id, string? code, string? texte, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var d = await ATraiterAsync(id, ct);
        // Libellé retenu : « Autre : texte » pour « Autre » (règle des listes réglables)
        var (codeRetenu, libelle, _) = await motifs.ChoisirAsync(RegleDemandesReseau.ListeRefus, code, texte, "la raison du refus", ct);
        var raison = libelle.Length > 200 ? libelle[..200] : libelle;   // le central refuse au-delà de 200 caractères
        await EcrireAsync(d, false, raison, null, utilisateurId, "demande_recue_refusee", new Dictionary<string, object?>
        {
            ["numero"] = d.Numero, ["officine"] = d.OfficineNom, ["employe_demandeur"] = d.Employe, ["raison_code"] = codeRetenu, ["raison"] = raison
        }, ct);
    }

    /// <summary>
    /// Lot 2c-4 : préparation de la remise d'une demande acceptée (pas encore servie, non échue) : pour chaque ligne accordée, le produit
    /// reconnu dans le stock et ses lots qui peuvent être donnés.
    /// </summary>
    public async Task<PreparationRemise> PreparerRemiseAsync(long id, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var d = await ARemettreAsync(id, ct);
        var produits = await depot.ProduitsLocauxAsync(d.Lignes, ct);
        var aujourdhui = horloge.Aujourdhui;
        var lignes = new List<LigneRemise>();
        foreach (var l in d.Lignes)
        {
            var accordee = d.Reponse?.FirstOrDefault(q => q.Rang == l.Rang)?.Quantite ?? 0;
            if (accordee == 0) continue;
            if (!produits.TryGetValue(l.Rang, out var pid)) { lignes.Add(new(l.Rang, l.Produit, l.Quantite, accordee, null, null, [])); continue; }
            var lots = (await echanges.LotsAsync(pid, ct)).Where(x => !x.Bloque && x.DatePeremption > aujourdhui && x.Quantite > 0)
                .OrderBy(x => x.DatePeremption).ThenBy(x => x.LotId).ToList();
            var nom = lots.FirstOrDefault()?.Produit ?? (await echanges.ProduitAsync(pid, ct))?.Produit;
            lignes.Add(new(l.Rang, l.Produit, l.Quantite, accordee, pid, nom, lots));
        }
        return new PreparationRemise(d, lignes, (await echanges.ParametresAsync(ct)).ValorisationDefaut);
    }

    /// <summary>
    /// Lot 2c-4 : remise d'une demande acceptée. L'échange donné est écrit d'abord (stock sorti, mouvements, journal, demande reliée à l'échange
    /// avec les lots, une seule transaction), puis la remise part au central. Central injoignable : la relève l'enverra ; demande annulée ou
    /// expirée entre-temps au central : l'échange reste (les boîtes sont sorties) et l'employé est prévenu.
    /// </summary>
    public async Task<ResultatRemise> RemettreAsync(long id, string? valorisation, IReadOnlyList<SaisieLotRemis>? saisies, long utilisateurId,
        CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        if (enregistrer is null) throw new RegleMetierException("Échanges indisponibles.");
        var d = await ARemettreAsync(id, ct);
        if (d.ConfrereId is not { } confrereId)
            throw new RegleMetierException($"Aucune fiche confrère n'est reliée à {d.OfficineNom} : créez-la dans « Confrères » et reliez-la à son officine du groupe.", "confrere");
        var adresse = await AdresseAsync(ct);
        var produits = await depot.ProduitsLocauxAsync(d.Lignes, ct);
        var lots = new Dictionary<long, LotEchangeable>();
        foreach (var s in saisies ?? [])
            if (!lots.ContainsKey(s.LotId) && await echanges.LotAsync(s.LotId, ct) is { } lot) lots[s.LotId] = lot;
        var remis = RegleDemandesReseau.LotsRemis(d, saisies, produits, lots, horloge.Aujourdhui);
        var v = string.IsNullOrWhiteSpace(valorisation) ? null : valorisation.Trim().ToLowerInvariant();
        if (v == RegleEchanges.Libre) throw new RegleMetierException("Remise : valeur au prix d’achat ou au prix public.", "valorisation");

        var ecrit = await enregistrer.ExecuterAsync(new SaisieEchange(confrereId, RegleEchanges.Donne, v, $"Demande {d.Numero} de {d.OfficineNom}",
            (saisies ?? []).Where(s => s.Quantite != 0).Select(s => new SaisieLigneEchange(s.LotId, null, null, null, s.Quantite, null, Boites: s.Boites)).ToList(),
            Remise: new RemiseDemandeRecue(d.Id, d.Numero, remis)), utilisateurId, ct);
        signaux?.Signaler(Caisse.SortesSignal.Confreres);
        string statut;
        try { statut = await client.RemettreAsync(adresse, d.CentralId, remis, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is not null)
        {
            return new ResultatRemise(ecrit, $"Échange {ecrit.Numero} enregistré. Serveur central injoignable : la remise sera annoncée au confrère dès qu'il répondra.");
        }
        if (statut == "ok") { await depot.MarquerRemiseAsync(d.Id, ct); signaux?.Signaler(Caisse.SortesSignal.Confreres); return new ResultatRemise(ecrit, null); }
        return new ResultatRemise(ecrit, $"Échange {ecrit.Numero} enregistré, mais le serveur central ne prend plus la remise : "
            + (RegleDemandesReseau.MessageEcriture(statut, d.Numero) ?? statut)
            + " Si les boîtes ne sont pas parties, enregistrez un échange reçu de ce confrère pour les remettre en stock.");
    }

    private async Task<DemandeRecue> ARemettreAsync(long id, CancellationToken ct)
    {
        var d = await depot.RecueAsync(id, ct) ?? throw new RegleMetierException("Demande introuvable.");
        if (d.EchangeId is not null) throw new RegleMetierException($"La demande {d.Numero} est déjà servie (échange {d.EchangeNumero}).");
        if (d.Etat != RegleDemandesReseau.Acceptee) throw new RegleMetierException($"La demande {d.Numero} n'est pas acceptée : rien à remettre.");
        if (d.EcheanceUtc <= horloge.MaintenantUtc) throw new RegleMetierException($"La demande {d.Numero} a expiré.");
        return d;
    }

    /// <summary>Officines du groupe du titulaire (central) pour relier une fiche confrère.</summary>
    public async Task<IReadOnlyList<OfficineGroupe>> OfficinesGroupeAsync(long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var adresse = await AdresseAsync(ct);
        try { return (await client.OfficinesAsync(adresse, ct)).Where(o => o.Relation == RegleRelationsLegeres.Groupe).ToList(); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { throw new RegleMetierException(MessageCentral(motif)); }
    }

    /// <summary>
    /// H2-1 : demande de mise en relation de la fiche avec une officine légère, par son n° d'agrément. La légère accepte (avec son code) ou
    /// refuse sur le portail ; la relève lit la réponse. Fiche reliée à une officine du groupe, ou déjà en relation : refusée.
    /// </summary>
    public async Task DemanderRelationAsync(long confrereId, string? agrement, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var c = await echanges.ConfrereAsync(confrereId, ct) ?? throw new RegleMetierException("Confrère introuvable.", "confrere");
        if (!c.Actif) throw new RegleMetierException($"{c.Nom} est désactivé : réactivez sa fiche d'abord.", "confrere");
        if (c.RelationOuverte) throw new RegleMetierException($"{c.Nom} : mise en relation déjà {RegleRelationsLegeres.Libelle(c.RelationEtat)}.", "agrement");
        if (c.OfficineReseau is not null)
            throw new RegleMetierException($"{c.Nom} est reliée à une officine de votre groupe : déliez-la d'abord.", "agrement");
        var a = RegleRelationsLegeres.Agrement(agrement);
        var adresse = await AdresseAsync(ct);
        (string Statut, Guid? Id) r;
        try { r = await client.DemanderRelationAsync(adresse, a, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { throw new RegleMetierException(MessageRelation(motif)); }
        if (RegleRelationsLegeres.MessageDemande(r.Statut) is { } message) throw new RegleMetierException(message, "agrement");
        if (r.Id is not { } relation) throw new RegleMetierException("Réponse du central incomplète, réessayez.", "agrement");
        await depot.EnregistrerRelationAsync(confrereId, relation, utilisateurId, new JournalDansTransaction("confrere_relation_legere_demandee", "confrere",
            confrereId, new Dictionary<string, object?> { ["confrere"] = c.Nom, ["agrement"] = a }, Permissions.StockEchanger), ct);
        signaux?.Signaler(Caisse.SortesSignal.Confreres);
    }

    /// <summary>H2-1 : retrait de la mise en relation (en attente ou acceptée) depuis la fiche ; les demandes en cours avec la légère sont annulées au central.</summary>
    public async Task RetirerRelationAsync(long confrereId, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var c = await echanges.ConfrereAsync(confrereId, ct) ?? throw new RegleMetierException("Confrère introuvable.", "confrere");
        if (!c.RelationOuverte || c.RelationLegere is not { } relation)
            throw new RegleMetierException($"{c.Nom} n'a pas de mise en relation en cours avec une officine légère.", "confrere");
        var adresse = await AdresseAsync(ct);
        string statut;
        try { statut = await client.RetirerRelationAsync(adresse, relation, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { throw new RegleMetierException(MessageRelation(motif)); }
        // inconnu : déjà refusée ou retirée par l'officine légère ; la fiche est déliée de la même façon
        if (statut is not ("ok" or "inconnu")) throw new RegleMetierException($"Refus du central ({statut}).");
        await depot.RetirerRelationAsync(confrereId, utilisateurId, new JournalDansTransaction("confrere_relation_legere_retiree", "confrere", confrereId,
            new Dictionary<string, object?> { ["confrere"] = c.Nom, ["etat_avant"] = c.RelationEtat, ["deja_close_au_central"] = statut == "inconnu" ? true : null },
            Permissions.StockEchanger), ct);
        signaux?.Signaler(Caisse.SortesSignal.Confreres);
    }

    /// <summary>
    /// Script central 131 (décision du titulaire du 2026-12-12) : relations reprises de la version légère, vues par l'ancienne officine
    /// légère passée au logiciel complet (vide pour une officine qui n'a jamais été légère).
    /// </summary>
    public async Task<IReadOnlyList<RelationPasseeCentrale>> RelationsPasseesAsync(long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var adresse = await AdresseAsync(ct);
        try { return await client.RelationsPasseesAsync(adresse, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { throw new RegleMetierException(MessageRelation(motif)); }
    }

    /// <summary>
    /// Script central 131 : l'ancienne officine légère retire, depuis la fiche, une relation reprise de la version légère. Même effet qu'un
    /// retrait ordinaire (demandes ouvertes annulées au central, journal des deux officines) ; la fiche est déliée. La relation est
    /// retrouvée au central par l'officine de la fiche (jamais fournie par l'écran).
    /// </summary>
    public async Task RetirerRelationPasseeAsync(long confrereId, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var c = await echanges.ConfrereAsync(confrereId, ct) ?? throw new RegleMetierException("Confrère introuvable.", "confrere");
        const string Aucune = "n'a pas de relation reprise de votre version légère.";
        if (c.OfficineReseau is not { } officine || c.RelationOuverte) throw new RegleMetierException($"{c.Nom} {Aucune}", "confrere");
        var adresse = await AdresseAsync(ct);
        string statut;
        try
        {
            var relation = (await client.RelationsPasseesAsync(adresse, ct)).FirstOrDefault(r => r.Officine == officine)
                ?? throw new RegleMetierException($"{c.Nom} {Aucune}", "confrere");
            statut = await client.RetirerRelationPasseeAsync(adresse, relation.Id, ct);
        }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { throw new RegleMetierException(MessageRelation(motif)); }
        if (statut != "ok") throw new RegleMetierException($"{c.Nom} {Aucune}", "confrere");
        await depot.RetirerRelationPasseeAsync(confrereId, officine, utilisateurId, new JournalDansTransaction("confrere_relation_passee_retiree", "confrere",
            confrereId, new Dictionary<string, object?> { ["confrere"] = c.Nom }, Permissions.StockEchanger), ct);
        signaux?.Signaler(Caisse.SortesSignal.Confreres);
    }

    private static string MessageRelation(string motif) => motif == CentralVitrine.ServiceAbsent
        ? "La mise en relation avec une officine légère n'est pas encore disponible sur le serveur central."
        : "Serveur central injoignable, réessayez dans un instant.";

    /// <summary>Relie la fiche à une officine du groupe (vérifiée au central), ou la délie (null : circuit local, pharmacie hors Tracodex).</summary>
    public async Task RelierAsync(long confrereId, Guid? officine, long utilisateurId, CancellationToken ct = default)
    {
        await GererConfreres.ExigerAsync(droits, utilisateurId, ct);
        var c = await echanges.ConfrereAsync(confrereId, ct) ?? throw new RegleMetierException("Confrère introuvable.", "confrere");
        if (c.OfficineLegere || c.RelationOuverte)
            throw new RegleMetierException($"{c.Nom} a une mise en relation avec une officine légère : retirez-la d'abord.", "officine");
        string? nom = null;
        if (officine is { } o)
        {
            var groupe = await OfficinesGroupeAsync(utilisateurId, ct);
            nom = groupe.FirstOrDefault(g => g.Id == o)?.Nom ?? throw new RegleMetierException("Cette officine ne fait pas partie de votre groupe.", "officine");
        }
        await depot.RelierAsync(confrereId, officine, utilisateurId, new JournalDansTransaction("confrere_relie_reseau", "confrere", confrereId,
            new Dictionary<string, object?> { ["confrere"] = c.Nom, ["officine_groupe"] = nom, ["relie"] = officine is not null }, Permissions.StockEchanger), ct);
    }

    private async Task<DemandeRecue> ATraiterAsync(long id, CancellationToken ct)
    {
        var d = await depot.RecueAsync(id, ct) ?? throw new RegleMetierException("Demande introuvable.");
        if (d.Etat != RegleDemandesReseau.Envoyee) throw new RegleMetierException($"La demande {d.Numero} est déjà traitée.");
        if (d.EcheanceUtc <= horloge.MaintenantUtc) throw new RegleMetierException($"La demande {d.Numero} a expiré.");
        return d;
    }

    private async Task EcrireAsync(DemandeRecue d, bool accepte, string? raison, IReadOnlyList<QuantiteAccordee>? q, long utilisateurId, string action,
        Dictionary<string, object?> details, CancellationToken ct)
    {
        var adresse = await AdresseAsync(ct);
        string statut;
        try { statut = await client.RepondreAsync(adresse, d.CentralId, accepte, raison, q, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { throw new RegleMetierException(MessageCentral(motif)); }
        if (statut == "expiree")
        {
            await depot.EnregistrerReponseAsync(d.Id, RegleDemandesReseau.Expiree, null, null, utilisateurId,
                new JournalDansTransaction("demande_recue_expiree", "demande_confrere_recue", d.Id, new Dictionary<string, object?> { ["numero"] = d.Numero },
                    Permissions.StockEchanger), ct);
            signaux?.Signaler(Caisse.SortesSignal.Confreres);
        }
        if (RegleDemandesReseau.MessageEcriture(statut, d.Numero) is { } message) throw new RegleMetierException(message);
        await depot.EnregistrerReponseAsync(d.Id, accepte ? RegleDemandesReseau.Acceptee : RegleDemandesReseau.Refusee, raison, q, utilisateurId,
            new JournalDansTransaction(action, "demande_confrere_recue", d.Id, details, Permissions.StockEchanger), ct);
        signaux?.Signaler(Caisse.SortesSignal.Confreres);
    }

    private async Task<string> AdresseAsync(CancellationToken ct) =>
        await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct)
        ?? throw new RegleMetierException("Synchronisation avec le serveur central non activée : demandes entre officines indisponibles.");

    private static string MessageCentral(string motif) => motif == CentralVitrine.ServiceAbsent
        ? "Les demandes entre officines ne sont pas encore disponibles sur le serveur central."
        : "Serveur central injoignable, réessayez dans un instant.";
}
