using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Stock;

namespace Pharma.Application.Stock;

// Inventaire à plusieurs employés et répartition des rayons (script 230, lot 5 « inventaire au téléphone », décisions du titulaire
// du 2026-12-11). Le compte d'une ligne est la somme des comptes des employés (une saisie à la main remplace le compte de celui qui
// saisit, un scan ajoute une boîte au compte de celui qui scanne) ; en « un seul employé par produit », le premier qui ouvre un
// produit le garde ; pendant un inventaire complet, les rayons sont conseillés (aide après avertissement, notée au journal) ou imposés.

/// <summary>Comptage : plusieurs ou un_seul ; Repartition : conseilles ou imposes (RegleInventaireEquipe).</summary>
public sealed record ParametresEquipeInventaire(string Comptage, string Repartition)
{
    public static readonly ParametresEquipeInventaire ParDefaut = new(RegleInventaireEquipe.ComptagePlusieurs, RegleInventaireEquipe.RepartitionConseilles);
}

/// <summary>Employé qui tient un produit (mode « un seul employé par produit »).</summary>
public sealed record TenuPar(long UtilisateurId, string Nom);

/// <summary>Employé qui peut compter (actif, droit stock.ajuster).</summary>
public sealed record EmployeInventaire(long Id, string Nom);

/// <summary>Rayon d'un inventaire complet attribué à un employé.</summary>
public sealed record RayonAttribue(string Rayon, long UtilisateurId, string Nom);

/// <summary>Rayon de l'inventaire complet vu par un employé : Mien = attribué à lui ; Attribues = employés à qui il est attribué.</summary>
public sealed record RayonEquipe(string Rayon, int NombreLots, long? InventaireId, string Statut, bool Mien, IReadOnlyList<EmployeInventaire> Attribues);

/// <summary>
/// Accès d'un employé à un rayon de l'inventaire complet : Attribue (à lui), Aide (aide déjà confirmée et notée), Autres (employés à qui
/// le rayon est attribué, lui exclu : vide = rayon attribué à personne, compté librement en « rayons conseillés »).
/// </summary>
public sealed record AccesRayonLu(bool Attribue, bool Aide, IReadOnlyList<EmployeInventaire> Autres);

/// <summary>« Repartir de zéro » : comptes remis à zéro (employé, total de ses lots du produit) et boîtes identifiées déjà vues gardées.</summary>
public sealed record RemiseAZeroInventaire(IReadOnlyList<(long UtilisateurId, int Compte)> Avant, int BoitesIdentifieesGardees);

/// <summary>CampagneId null : aucun inventaire complet en cours (la répartition ne joue pas, Rayons vide).</summary>
public sealed record EquipeInventaire(ParametresEquipeInventaire Parametres, long? CampagneId, IReadOnlyList<RayonEquipe> Rayons,
    IReadOnlyList<EmployeInventaire> Employes);

public interface IInventairesEquipe
{
    Task<ParametresEquipeInventaire> ParametresAsync(CancellationToken ct = default);
    Task ModifierParametresAsync(ParametresEquipeInventaire p, long utilisateurId, CancellationToken ct = default);
    /// <summary>Inventaire complet en cours, sinon null.</summary>
    Task<long?> CampagneEnCoursAsync(CancellationToken ct = default);
    /// <summary>Réserve le produit à l'employé s'il n'est tenu par personne (atomique) ; renvoie celui qui le tient.</summary>
    Task<TenuPar> ReserverAsync(long inventaireId, long produitId, long utilisateurId, CancellationToken ct = default);
    /// <summary>Retire la réservation ; renvoie celui qui tenait le produit, null s'il n'était tenu par personne.</summary>
    Task<TenuPar?> LibererAsync(long inventaireId, long produitId, CancellationToken ct = default);
    /// <summary>Attribue : rayon attribué à l'employé ; Aide : aide déjà confirmée (et notée) ; Autres : employés à qui il est attribué.</summary>
    Task<AccesRayonLu> AccesRayonAsync(long campagneId, string rayon, long utilisateurId, CancellationToken ct = default);
    /// <summary>
    /// « Repartir de zéro » sur un produit (tous ses lots de l'inventaire en cours), en une transaction, lignes verrouillées : les comptes
    /// de tous les employés sont retirés ; les boîtes identifiées déjà vues à cet inventaire (un scan ne les compte jamais deux fois) restent
    /// comptées, au nom de l'employé qui repart de zéro ; le total de chaque ligne est recalculé (ligne sans boîte : à compter).
    /// </summary>
    Task<RemiseAZeroInventaire> RepartirDeZeroAsync(long inventaireId, long produitId, long utilisateurId, CancellationToken ct = default);
    /// <summary>Note l'aide confirmée ; faux si elle l'était déjà.</summary>
    Task<bool> NoterAideAsync(long campagneId, string rayon, long utilisateurId, CancellationToken ct = default);
    Task AttribuerAsync(long campagneId, string rayon, long employeId, long par, CancellationToken ct = default);
    /// <summary>Retire l'attribution ; faux si le rayon n'était pas attribué à cet employé.</summary>
    Task<bool> RetirerAsync(long campagneId, string rayon, long employeId, CancellationToken ct = default);
    Task<IReadOnlyList<RayonAttribue>> AttributionsAsync(long campagneId, CancellationToken ct = default);
    /// <summary>Employés actifs qui ont le droit de compter (stock.ajuster), par nom.</summary>
    Task<IReadOnlyList<EmployeInventaire>> EmployesAsync(CancellationToken ct = default);
}

/// <summary>Contrôles communs au comptage, au scan et à l'ouverture d'un produit : rayon (inventaire complet) puis produit tenu.</summary>
internal static class ControleEquipe
{
    public static async Task VerifierAsync(IInventairesEquipe equipe, InventaireDetail d, LigneInventaire ligne, long utilisateurId, CancellationToken ct)
    {
        var p = await equipe.ParametresAsync(ct);
        if (d.CampagneEnCoursId is { } campagne)
        {
            var a = await equipe.AccesRayonAsync(campagne, d.Rayon, utilisateurId, ct);
            if (RegleInventaireEquipe.Refus(RegleInventaireEquipe.Acces(p.Repartition, true, a.Attribue, a.Aide, a.Autres.Count > 0)) is { } refus)
                throw refus;
        }
        if (p.Comptage != RegleInventaireEquipe.ComptageUnSeul || ligne.ProduitId <= 0) return;
        var tenu = await equipe.ReserverAsync(d.Id, ligne.ProduitId, utilisateurId, ct);
        RegleInventaireEquipe.VerifierReservation(p.Comptage, tenu.UtilisateurId, tenu.Nom, utilisateurId);
    }

    /// <summary>
    /// Entrée dans un rayon d'inventaire complet (commencer ou reprendre) : imposés, refus hors de ses rayons ; conseillés, aide sur le
    /// rayon d'un collègue confirmée une fois et notée au journal (« a aidé sur le rayon de … ») ; rayon attribué à personne : libre.
    /// </summary>
    public static async Task EntrerRayonAsync(IInventairesEquipe equipe, IJournal? journal, string rayon, bool aide, long utilisateurId, CancellationToken ct)
    {
        if (await equipe.CampagneEnCoursAsync(ct) is not { } campagne) return;
        var p = await equipe.ParametresAsync(ct);
        var a = await equipe.AccesRayonAsync(campagne, rayon, utilisateurId, ct);
        var acces = RegleInventaireEquipe.Acces(p.Repartition, true, a.Attribue, a.Aide, a.Autres.Count > 0);
        if (acces == AccesRayon.Refuse || (acces == AccesRayon.AvertirAide && !aide)) throw RegleInventaireEquipe.Refus(acces)!;
        if (acces != AccesRayon.AvertirAide) return;
        if (await equipe.NoterAideAsync(campagne, rayon, utilisateurId, ct) && journal is not null)
            await journal.EcrireAsync(utilisateurId, "inventaire_aide_rayon", "campagne_inventaire", campagne,
                new Dictionary<string, object?>
                {
                    ["rayon"] = rayon, ["rayon_de"] = string.Join(", ", a.Autres.Select(x => x.Nom)),
                    ["rayon_de_ids"] = a.Autres.Select(x => x.Id).ToArray()
                }, Permissions.StockAjuster, ct);
    }
}

/// <summary>Réglages et rayons de l'inventaire complet vus par l'employé connecté (poste et téléphone).</summary>
public sealed class ConsulterEquipeInventaire(IInventairesEquipe equipe, ICampagnesInventaire campagnes)
{
    public async Task<EquipeInventaire> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        var p = await equipe.ParametresAsync(ct);
        var employes = await equipe.EmployesAsync(ct);
        if (await campagnes.EnCoursAsync(ct) is not { } c) return new EquipeInventaire(p, null, [], employes);
        var attributions = await equipe.AttributionsAsync(c.Id, ct);
        var rayons = (await campagnes.RayonsAsync(c.Id, ct)).Select(r =>
        {
            var a = attributions.Where(x => x.Rayon == r.Rayon).Select(x => new EmployeInventaire(x.UtilisateurId, x.Nom)).ToList();
            return new RayonEquipe(r.Rayon, r.NombreLots, r.InventaireId, r.Statut, a.Any(x => x.Id == utilisateurId), a);
        }).ToList();
        return new EquipeInventaire(p, c.Id, rayons, employes);
    }
}

/// <summary>Deux réglages du titulaire (Inventaire › Seuils de correction) : jamais imposés par le serveur central (table locale).</summary>
public sealed class ModifierParametresEquipeInventaire(IInventairesEquipe equipe, IPermissionService droits, IJournal journal)
{
    public async Task ExecuterAsync(ParametresEquipeInventaire p, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "régler le comptage à plusieurs employés", ct);
        RegleInventaireEquipe.VerifierReglages(p.Comptage, p.Repartition);
        var avant = await equipe.ParametresAsync(ct);
        if (avant == p) return;
        await equipe.ModifierParametresAsync(p, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, "reglages_inventaire_equipe", "parametre_inventaire_equipe", 1,
            new Dictionary<string, object?>
            {
                ["avant"] = new { comptage = avant.Comptage, repartition = avant.Repartition },
                ["apres"] = new { comptage = p.Comptage, repartition = p.Repartition }
            }, Permissions.AdminParametres, ct);
    }
}

/// <summary>
/// Ouverture d'un produit à compter (le téléphone l'appelle quand l'employé touche la ligne) : rayon permis, et en « un seul employé
/// par produit », produit réservé à l'employé ou refus « en cours de comptage par … ».
/// </summary>
public sealed class OuvrirProduitInventaire(IInventaires inventaires, IInventairesEquipe equipe, IPermissionService droits,
    IMouvementsComptage? mouvements = null)
{
    public async Task ExecuterAsync(long inventaireId, long ligneId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        var d = await CompterLot.EnCours(inventaires, inventaireId, ct);
        var ligne = d.Lignes.FirstOrDefault(l => l.Id == ligneId) ?? throw new RegleMetierException("Ligne introuvable dans cet inventaire.");
        await ControleEquipe.VerifierAsync(equipe, d, ligne, utilisateurId, ct);
        // Saisie à la main : mouvements du lot notés dès l'ouverture (script 238)
        if (mouvements is not null) await mouvements.NoterOuvertureAsync(ligneId, utilisateurId, ct);
    }
}

/// <summary>Le titulaire libère un produit tenu par un employé (absent, parti…) : un collègue peut alors le compter. Tracé au journal.</summary>
public sealed class LibererProduitInventaire(IInventaires inventaires, IInventairesEquipe equipe, IPermissionService droits, IJournal journal)
{
    public async Task ExecuterAsync(long inventaireId, long ligneId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "libérer un produit en cours de comptage", ct);
        var d = await CompterLot.EnCours(inventaires, inventaireId, ct);
        var ligne = d.Lignes.FirstOrDefault(l => l.Id == ligneId) ?? throw new RegleMetierException("Ligne introuvable dans cet inventaire.");
        var tenu = await equipe.LibererAsync(d.Id, ligne.ProduitId, ct) ?? throw new RegleMetierException("Ce produit n’est tenu par personne.");
        await journal.EcrireAsync(utilisateurId, "inventaire_produit_libere", "inventaire", d.Id,
            new Dictionary<string, object?> { ["rayon"] = d.Rayon, ["produit"] = ligne.Produit, ["produit_id"] = ligne.ProduitId, ["tenu_par_id"] = tenu.UtilisateurId },
            Permissions.StockAjuster, ct);
    }
}

/// <summary>
/// « Repartir de zéro » (mode « un seul employé par produit », décision du titulaire du 2026-12-11) : après la libération d'un produit, le
/// compte déjà saisi est gardé et le suivant voit « Déjà compté : N, par … » ; ce bouton remet à zéro les comptes de ce produit (tous ses
/// lots, tous les employés) pour que le suivant recompte tout. Les boîtes identifiées déjà scannées restent comptées à son nom (elles ne
/// peuvent pas être rescannées dans cet inventaire) : aucune boîte perdue ni comptée deux fois. Journalisé.
/// </summary>
public sealed class RepartirDeZeroInventaire(IInventaires inventaires, IInventairesEquipe equipe, IPermissionService droits, IJournal journal)
{
    public const string ActionJournal = "inventaire_compte_remis_a_zero";

    public async Task<RemiseAZeroInventaire> ExecuterAsync(long inventaireId, long ligneId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.StockAjuster, "faire un inventaire", ct);
        var d = await CompterLot.EnCours(inventaires, inventaireId, ct);
        var ligne = d.Lignes.FirstOrDefault(l => l.Id == ligneId) ?? throw new RegleMetierException("Ligne introuvable dans cet inventaire.");
        var p = await equipe.ParametresAsync(ct);
        var lignesProduit = d.Lignes.Where(l => l.ProduitId == ligne.ProduitId).ToList();
        RegleInventaireEquipe.VerifierRepartirDeZero(p.Comptage,
            lignesProduit.SelectMany(l => l.Comptes ?? []).Any(c => c.UtilisateurId != utilisateurId));
        // Rayon permis et produit tenu par l'employé (réservé s'il est libre) : jamais sur le produit d'un collègue
        await ControleEquipe.VerifierAsync(equipe, d, ligne, utilisateurId, ct);
        var r = await equipe.RepartirDeZeroAsync(d.Id, ligne.ProduitId, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, ActionJournal, "inventaire", d.Id,
            new Dictionary<string, object?>
            {
                ["rayon"] = d.Rayon, ["produit"] = ligne.Produit, ["produit_id"] = ligne.ProduitId,
                ["comptes_avant"] = r.Avant.Select(a => new { employe_id = a.UtilisateurId, compte = a.Compte }).ToArray(),
                ["boites_identifiees_gardees"] = r.BoitesIdentifieesGardees
            }, Permissions.StockAjuster, ct);
        return r;
    }
}

/// <summary>Attribution des rayons de l'inventaire complet aux employés : titulaire seul (comme le lancement et la clôture).</summary>
public sealed class RepartirRayonsInventaire(IInventairesEquipe equipe, ICampagnesInventaire campagnes, IPermissionService droits, IJournal journal)
{
    public async Task AttribuerAsync(long campagneId, string? rayon, long employeId, long utilisateurId, CancellationToken ct = default)
    {
        var (r, employe) = await VerifierAsync(campagneId, rayon, employeId, utilisateurId, ct);
        await equipe.AttribuerAsync(campagneId, r, employeId, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, "inventaire_rayon_attribue", "campagne_inventaire", campagneId,
            new Dictionary<string, object?> { ["rayon"] = r, ["employe_id"] = employe.Id }, null, ct);
    }

    public async Task RetirerAsync(long campagneId, string? rayon, long employeId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "répartir les rayons de l’inventaire complet", ct);
        await CampagneEnCoursAsync(campagneId, ct);
        var r = rayon?.Trim() ?? "";
        if (!await equipe.RetirerAsync(campagneId, r, employeId, ct)) throw new RegleMetierException("Ce rayon n’était pas attribué à cet employé.");
        await journal.EcrireAsync(utilisateurId, "inventaire_rayon_retire", "campagne_inventaire", campagneId,
            new Dictionary<string, object?> { ["rayon"] = r, ["employe_id"] = employeId }, null, ct);
    }

    private async Task<(string Rayon, EmployeInventaire Employe)> VerifierAsync(long campagneId, string? rayon, long employeId, long utilisateurId, CancellationToken ct)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "répartir les rayons de l’inventaire complet", ct);
        await CampagneEnCoursAsync(campagneId, ct);
        var r = (await campagnes.RayonsAsync(campagneId, ct)).FirstOrDefault(x => string.Equals(x.Rayon, rayon?.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new RegleMetierException("Rayon inconnu dans cet inventaire complet.");
        var e = (await equipe.EmployesAsync(ct)).FirstOrDefault(x => x.Id == employeId)
                ?? throw new RegleMetierException("Cet employé ne peut pas compter (compte désactivé ou sans le droit « stock.ajuster »).");
        return (r.Rayon, e);
    }

    private async Task CampagneEnCoursAsync(long campagneId, CancellationToken ct)
    {
        if ((await campagnes.EnCoursAsync(ct))?.Id != campagneId) throw new RegleMetierException("Cet inventaire complet n’est plus en cours.");
    }
}
