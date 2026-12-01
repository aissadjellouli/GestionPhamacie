using Pharma.Application.Catalogue;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Referentiels;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Referentiels;
using Pharma.Domain.Securite;

namespace Pharma.Application.Reseau;

// ---- Modèles et règle -----------------------------------------------------------------------------------------------------------

/// <summary>Équivalent en stock vendable proposé au vendeur à la place du produit en rupture : nom, dosage, forme et stock vendable.</summary>
public sealed record EquivalentEnStock(long ProduitId, string NomCommercial, string? Dosage, string? Forme, int Stock);

/// <summary>
/// « Disponible ailleurs » sur un produit en rupture : équivalent en stock vendable (null : aucun, la recherche ailleurs est libre),
/// raison déjà donnée par ce vendeur pour ce produit (validité <see cref="RegleEquivalentAilleurs.ValiditeJustification"/>) et droit de
/// poursuivre sans code (« caisse.chercher_malgre_equivalent »).
/// </summary>
public sealed record EtatEquivalentAilleurs(EquivalentEnStock? Equivalent, bool Justifiee, bool DroitPoursuivre);

/// <summary>Raison enregistrée : Requise faux = aucun équivalent en stock (rien n'est journalisé) ; AutoriseePar : responsable dont le code a été saisi.</summary>
public sealed record JustificationAilleurs(bool Requise, string? AutoriseePar = null);

/// <summary>
/// Recherche ailleurs malgré un équivalent en stock (« go alerte équivalent avec recommandations » du titulaire, 2026-12-01, script 202).
/// Équivalent : la règle de substitution du comptoir (<see cref="RechercherAuComptoir.EquivalentExact"/> : même DCI, dosage et forme) ou un
/// remplaçant de la liste blanche du pharmacien (décision du titulaire du 2026-12-01, « ok recommandations équivalent »), autre produit actif,
/// stock VENDABLE (lots ni bloqués ni périmés, même calcul que la vente). Le stock non vendable n'est jamais compté.
/// </summary>
public static class RegleEquivalentAilleurs
{
    /// <summary>Au-delà de ce nombre de recherches justifiées dans la journée, celles d'un même vendeur sont regroupées en une seule alerte.</summary>
    public const int SeuilRegroupement = 5;

    /// <summary>
    /// Durée pendant laquelle la raison donnée vaut pour ce vendeur et ce produit (recherches, « Élargir », autre réseau) ; ensuite, la
    /// recherche ailleurs redemande une raison. Choix de mise en œuvre, réglable dans le code (point à confirmer par le titulaire).
    /// </summary>
    public static readonly TimeSpan ValiditeJustification = TimeSpan.FromMinutes(30);

    public const string ActionJournal = "reseau_malgre_equivalent";
    /// <summary>Type d'anomalie du contrôle interne (alerte_surveillance) : visible du titulaire seul.</summary>
    public const string TypeAnomalie = "ailleurs_malgre_equivalent";
    /// <summary>Champ du refus des routes de recherche quand aucune raison n'a été donnée : le poste ouvre la fenêtre de la raison.</summary>
    public const string ChampEquivalent = "equivalent_en_stock";
    public const string CleRegroupee = "regroupees";

    /// <summary>
    /// Équivalent à montrer (décision du titulaire du 2026-12-01) : remplaçant de la liste blanche du pharmacien d'abord (choix explicite du
    /// pharmacien pour ce produit), puis même DCI, dosage et forme ; dans chaque groupe, fabriqué en Algérie, puis le moins cher, puis le plus
    /// de stock. Toujours un autre produit, en stock vendable. La liste blanche vaut même si la DCI du produit est inconnue.
    /// </summary>
    public static ProduitPrixServi? Choisir(ProduitPrixServi produit, IEnumerable<ProduitPrixServi> enStock,
        IEnumerable<ProduitPrixServi>? listeBlanche = null)
    {
        var blanche = (listeBlanche ?? []).Where(e => e.Id != produit.Id && e.Stock > 0).Select(e => (Produit: e, Blanche: true));
        var exacts = enStock.Where(e => e.Id != produit.Id && e.Stock > 0 && RechercherAuComptoir.EquivalentExact(produit, e)).Select(e => (Produit: e, Blanche: false));
        return blanche.Concat(exacts)
            .OrderByDescending(x => x.Blanche).ThenByDescending(x => x.Produit.FabricationLocale).ThenBy(x => x.Produit.PrixServi)
            .ThenByDescending(x => x.Produit.Stock).ThenBy(x => x.Produit.Id)
            .Select(x => x.Produit).FirstOrDefault();
    }

    /// <summary>
    /// Alerte du titulaire pour la n-ième recherche justifiée du jour d'un vendeur : de 1 à 5, une alerte chacune (« attention ») ; à partir
    /// de la 6e, une seule alerte regroupée (« urgent »), notifiée à la 6e et mise à jour ensuite sans nouveau message.
    /// </summary>
    public static (string Cle, string Niveau, bool Notifier, bool Regroupee) Alerte(int rangDuJour) =>
        rangDuJour <= SeuilRegroupement
            ? ($"n{Math.Max(rangDuJour, 1)}", "attention", true, false)
            : (CleRegroupee, "urgent", rangDuJour == SeuilRegroupement + 1, true);

    /// <summary>Équivalent en clair : « Nom dosage forme » (parties absentes omises).</summary>
    public static string Decrire(EquivalentEnStock e) =>
        string.Join(" ", new[] { e.NomCommercial, e.Dosage, e.Forme }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()));

    /// <summary>Message du refus des recherches réseau sans raison donnée.</summary>
    public static string MessageRefus(EquivalentEnStock e) =>
        $"Un équivalent est disponible dans la pharmacie ({Decrire(e)}, {e.Stock} boîte(s)) : indiquez pourquoi le chercher ailleurs.";
}

// ---- Port -------------------------------------------------------------------------------------------------------------------------

/// <summary>Raisons données (journal d'audit, action « reseau_malgre_equivalent ») et anomalies du contrôle interne qui en découlent.</summary>
public interface IJustificationsEquivalent
{
    /// <summary>Raison donnée par ce vendeur pour ce produit depuis moins de <paramref name="validite"/>.</summary>
    Task<bool> RecenteAsync(long utilisateurId, long produitId, TimeSpan validite, CancellationToken ct = default);

    /// <summary>Nombre de raisons données par ce vendeur dans la journée (celle qui vient d'être journalisée comprise) et son nom.</summary>
    Task<(int Rang, string Employe)> DuJourAsync(long utilisateurId, CancellationToken ct = default);

    /// <summary>Anomalie du jour (alerte_surveillance) : créée, ou mise à jour si la même clé existe déjà (regroupement).</summary>
    Task EnregistrerAnomalieAsync(long utilisateurId, string cle, string niveau, string message, int nombre, CancellationToken ct = default);
}

// ---- Cas d'usage --------------------------------------------------------------------------------------------------------------------

/// <summary>Lecture légère de l'équivalent en stock (requêtes indexées : produit, même DCI, liste blanche ; au clic seulement).</summary>
public sealed class ChercheurEquivalent(IEquivalentsComptoir equivalents)
{
    public async Task<EquivalentEnStock?> ExecuterAsync(long produitId, CancellationToken ct = default)
    {
        var produit = (await equivalents.ProduitsAsync([produitId], ct)).FirstOrDefault();
        if (produit is null) return null;
        var memeDci = produit.DciId is { } dci ? await equivalents.EnStockAsync([dci], ct) : [];
        var blanche = (await equivalents.ListeBlancheEnStockAsync([produitId], ct)).Where(b => b.ProduitId == produitId).Select(b => b.Remplacant);
        var e = RegleEquivalentAilleurs.Choisir(produit, memeDci, blanche);
        return e is null ? null : new EquivalentEnStock(e.Id, e.NomCommercial, e.Dosage, e.Forme, e.Stock);
    }

    /// <summary>Nom du produit cherché (journal, alertes).</summary>
    internal async Task<string> NomAsync(long produitId, CancellationToken ct) =>
        (await equivalents.ProduitsAsync([produitId], ct)).FirstOrDefault()?.NomCommercial ?? $"produit n° {produitId}";
}

/// <summary>Au clic sur « Disponible ailleurs » (et avant une recherche de l'écran Réseau) : équivalent, raison déjà donnée, droit.</summary>
public sealed class VerifierEquivalentAilleurs(ChercheurEquivalent chercheur, IJustificationsEquivalent justifications, IPermissionService droits)
{
    public async Task<EtatEquivalentAilleurs> ExecuterAsync(long produitId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "chercher dans les réseaux d’officines", ct);
        var e = await chercheur.ExecuterAsync(produitId, ct);
        if (e is null) return new EtatEquivalentAilleurs(null, false, true);
        var justifiee = await justifications.RecenteAsync(utilisateurId, produitId, RegleEquivalentAilleurs.ValiditeJustification, ct);
        return new EtatEquivalentAilleurs(e, justifiee, await droits.APermissionAsync(utilisateurId, Permissions.CaisseChercherMalgreEquivalent, ct));
    }
}

/// <summary>
/// Garde des routes de recherche réseau (groupe, réseau, cascade) : un produit dont un équivalent est en stock vendable n'est cherché
/// ailleurs qu'après une raison donnée par ce vendeur (<see cref="JustifierRechercheAilleurs"/>) ; le poste ne peut pas la contourner.
/// </summary>
public sealed class GardeEquivalentAilleurs(ChercheurEquivalent chercheur, IJustificationsEquivalent justifications)
{
    public async Task ExigerAsync(long produitId, long utilisateurId, CancellationToken ct = default)
    {
        if (await chercheur.ExecuterAsync(produitId, ct) is not { } e) return;
        if (await justifications.RecenteAsync(utilisateurId, produitId, RegleEquivalentAilleurs.ValiditeJustification, ct)) return;
        throw new RegleMetierException(RegleEquivalentAilleurs.MessageRefus(e), RegleEquivalentAilleurs.ChampEquivalent);
    }
}

/// <summary>
/// Raison de chercher ailleurs malgré un équivalent en stock : motif de la liste réglable « reseau_malgre_equivalent » (« Autre » avec
/// texte), puis droit « caisse.chercher_malgre_equivalent » (sans lui : refus « Faire autoriser », code comptoir d'un responsable qui l'a,
/// journalisé avec son nom). Journal d'audit (vendeur, poste, produit, équivalent proposé, raison, texte, heure), puis alerte du titulaire
/// (contrôle interne et notification « Contrôle interne ») : une par recherche, regroupées au-delà de 5 par vendeur et par jour (sauf recherche
/// du titulaire lui-même). L'alerte
/// ne bloque jamais le vendeur : un échec est inscrit au journal du serveur.
/// </summary>
public sealed class JustifierRechercheAilleurs(ChercheurEquivalent chercheur, IJustificationsEquivalent justifications, IPermissionService droits,
    MotifsActifs motifs, IJournal journal, IAlertesTitulaire? alertes = null, AutorisationCourante? autorisation = null, ITraceErreurs? trace = null)
{
    public async Task<JustificationAilleurs> ExecuterAsync(long produitId, string? motifCode, string? motifTexte, long utilisateurId, string? poste,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauConsulter, "chercher dans les réseaux d’officines", ct);
        if (await chercheur.ExecuterAsync(produitId, ct) is not { } e) return new JustificationAilleurs(false);
        // Saisie contrôlée avant le droit : le code d'un responsable n'est demandé que pour une raison valable (saisie gardée sinon)
        var motif = await motifs.ChoisirAsync(RegleMotifs.ReseauMalgreEquivalent, motifCode, motifTexte, "de la recherche ailleurs", ct);
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseChercherMalgreEquivalent, "chercher ailleurs malgré un équivalent en stock", ct);
        var autoriseePar = autorisation?.AutoriseParId is { } a && a != utilisateurId ? autorisation.AutoriseParNom : null;
        var produit = await chercheur.NomAsync(produitId, ct);
        await journal.EcrireAsync(utilisateurId, RegleEquivalentAilleurs.ActionJournal, "produit", produitId,
            new Dictionary<string, object?>
            {
                ["poste"] = poste?.Trim(), ["produit"] = produit, ["equivalent_id"] = e.ProduitId, ["equivalent"] = RegleEquivalentAilleurs.Decrire(e),
                ["stock_equivalent"] = e.Stock, ["motif_code"] = motif.Code, ["motif"] = motif.Libelle, ["motif_texte"] = motif.Texte,
                // Le code saisi n'est jamais écrit : seul le nom du responsable (colonne autorise_par et entrée « autorisation_code »)
                ["autorise_par"] = autoriseePar
            }, Permissions.CaisseChercherMalgreEquivalent, ct);
        // Le titulaire qui cherche lui-même n'est pas alerté de sa propre recherche (journalisée comme les autres), comme pour les écarts de réception
        if (!await droits.EstTitulaireAsync(utilisateurId, ct))
            await AlerterAsync(produit, e, motif.Code, motif.Libelle, autoriseePar, utilisateurId, poste);
        return new JustificationAilleurs(true, autoriseePar);
    }

    /// <summary>Contrôle interne et notification : jamais bloquant (la raison est déjà journalisée).</summary>
    private async Task AlerterAsync(string produit, EquivalentEnStock e, string motifCode, string motifLibelle, string? autoriseePar, long utilisateurId,
        string? poste)
    {
        try
        {
            var (rang, employe) = await justifications.DuJourAsync(utilisateurId, CancellationToken.None);
            var (cle, niveau, notifier, regroupee) = RegleEquivalentAilleurs.Alerte(rang);
            var eq = RegleEquivalentAilleurs.Decrire(e);
            var heure = DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            var lieu = string.IsNullOrWhiteSpace(poste) ? "" : $", poste {poste.Trim()}";
            var par = autoriseePar is null ? "" : $", autorisé par {autoriseePar}";
            var message = regroupee
                ? $"{employe} a cherché ailleurs {rang} produits malgré un équivalent en stock aujourd’hui (au-delà de {RegleEquivalentAilleurs.SeuilRegroupement}, regroupés). "
                  + $"Dernier : « {produit} », équivalent « {eq} » ({e.Stock} boîte(s)), raison : {motifLibelle}{par} ({heure}{lieu})."
                : $"{employe} a cherché « {produit} » ailleurs malgré l’équivalent « {eq} » en stock ({e.Stock} boîte(s)) ; raison : {motifLibelle}{par} ({heure}{lieu}).";
            await justifications.EnregistrerAnomalieAsync(utilisateurId, cle, niveau, message, rang, CancellationToken.None);
            if (!notifier || alertes is null) return;
            // E-mail ou SMS : jamais le texte libre de « Autre » (il pourrait citer un patient)
            var raison = motifCode == RegleMotifs.Autre ? "Autre (texte dans le logiciel)" : motifLibelle;
            var notification = regroupee
                ? $"{employe} : plus de {RegleEquivalentAilleurs.SeuilRegroupement} recherches ailleurs malgré un équivalent en stock aujourd’hui ; les suivantes sont regroupées."
                : $"{employe} a cherché « {produit} » ailleurs malgré l’équivalent « {eq} » en stock ({e.Stock} boîte(s)). Raison : {raison}{par}.";
            await AlerteNonEnvoyeeSignalee.SansBlocageAsync(() => alertes.SurveillanceAsync(notification, regroupee, CancellationToken.None),
                "recherche ailleurs malgré un équivalent en stock", trace);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            trace?.Erreur("Alerte « recherche ailleurs malgré un équivalent en stock » non enregistrée", ex);
        }
    }
}
