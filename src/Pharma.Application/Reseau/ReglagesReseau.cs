using System.Globalization;
using Pharma.Application.Commun;
using Pharma.Application.Psychotropes;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Reseau;

// ---- Réseau d'officines, socle (lot RS1, décisions du titulaire des 2026-11-28 et 2026-11-29 ; docs/regles-metier.md) ----
// Le partage du stock passe uniquement par le serveur central (pack G). Ce lot règle, sur le poste, la localisation de la pharmacie
// et l'adhésion à chaque cercle avec ses restrictions ; les tables partent au central par la synchronisation (script 178), où le
// résumé du stock est tenu à jour (script central 045). Les recherches entre officines viendront au lot RS2.

/// <summary>Cercles du réseau : groupe du titulaire, réseaux d'entraide, réseaux par défaut (national, région, wilaya, daïra, commune ; code interne « zone »).</summary>
public static class CerclesReseau
{
    public const string Groupe = "groupe", SousReseaux = "sous_reseaux", Zone = "zone";
    public static readonly IReadOnlyList<string> Tous = [Groupe, SousReseaux, Zone];
}

/// <summary>Niveau de détail montré aux autres officines du cercle.</summary>
public static class NiveauxReseau
{
    /// <summary>Quantité exacte : groupe du titulaire seulement.</summary>
    public const string Quantite = "quantite";
    /// <summary>« Disponible oui/non » pour la quantité demandée, jamais la quantité.</summary>
    public const string OuiNon = "oui_non";
}

/// <summary>
/// Adhésion à un cercle. PlafondBoites : quantité demandable au plus par recherche (vide : sans plafond, groupe seulement) ;
/// ReserveBoites : boîtes jamais annoncées (vide : stock minimum du produit, sinon 2 ; 0 : aucune) ; RecherchesJour : recherches au plus
/// par jour et par officine qui cherche (vide : sans limite, groupe seulement). VoirToutStock (script 239, décision du titulaire du 2026-12-12) :
/// les officines du groupe du titulaire peuvent voir la liste du stock de cette officine ; cercle groupe seulement, faux par défaut.
/// </summary>
public sealed record AdhesionReseau(string Cercle, bool Actif, string Niveau, bool ExclurePsychotropes, bool ExclureSensibles,
    int? PlafondBoites, int? ReserveBoites, int? RecherchesJour, bool VoirToutStock = false);

/// <summary>
/// Localisation de la pharmacie (recherche par zone : même commune, sinon même wilaya ; position déduite du centre de la commune,
/// jamais de coordonnées saisies : script 181). CommuneId : commune du référentiel (script 180) ; Commune : son nom (affichage) ;
/// Adresse : rue, numéro, quartier (pharmacie.adresse, la même que sur les factures).
/// </summary>
public sealed record LocalisationPharmacie(string? WilayaCode, string? Commune, string? Adresse, int? CommuneId = null);

/// <summary>Commune du référentiel (script 180) : daïra (vide si à confirmer après la réforme de 2026).</summary>
public sealed record CommuneReferentiel(int Id, string Nom, string WilayaCode, string? Daira, bool DairaAConfirmer);

public sealed record ReglagesReseau(LocalisationPharmacie Localisation, IReadOnlyList<AdhesionReseau> Adhesions);

public interface IReseauDepot
{
    Task<ReglagesReseau> LireAsync(CancellationToken ct = default);
    /// <summary>Localisation et adhésions enregistrées ensemble (tout ou rien), auteur et date posés sur chaque cercle.</summary>
    /// <param name="journal">Entrée du journal des actions, écrite dans la MÊME transaction que l'enregistrement (tout ou rien).</param>
    Task EnregistrerAsync(ReglagesReseau reglages, long utilisateurId, JournalDansTransaction? journal = null, CancellationToken ct = default);
    Task<bool> WilayaConnueAsync(string code, CancellationToken ct = default);
    /// <summary>Nom de la wilaya (référentiel), pour la montrer « code · nom » dans les messages (2026-12-04) ; null si inconnu.</summary>
    Task<string?> NomWilayaAsync(string code, CancellationToken ct = default) => Task.FromResult<string?>(null);
    /// <summary>Produit de cette officine pour une recherche dans le réseau (lot RS2) ; null s'il n'existe pas.</summary>
    Task<ProduitReseau?> ProduitAsync(long produitId, CancellationToken ct = default) => Task.FromResult<ProduitReseau?>(null);
    /// <summary>Communes d'une wilaya (référentiel, script 180), par nom.</summary>
    Task<IReadOnlyList<CommuneReferentiel>> CommunesAsync(string wilaya, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CommuneReferentiel>>([]);
    Task<CommuneReferentiel?> CommuneAsync(int id, CancellationToken ct = default) => Task.FromResult<CommuneReferentiel?>(null);
    /// <summary>Wilayas, daïras et communes (référentiel, script 180) dont le nom contient le texte, sans majuscules ni accents (recherche en cascade, 067).</summary>
    Task<IReadOnlyList<LieuReferentiel>> LieuxAsync(string texte, int max, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<LieuReferentiel>>([]);
}

/// <summary>Règles des réglages du réseau, testées sans base (les contraintes du script 178 les reprennent).</summary>
public static class RegleReseau
{
    public const int PlafondMax = 20, ReserveMax = 999, RecherchesMax = 500, CommuneMax = 80;
    /// <summary>Revue n° 106 : même règle que « Langue et pharmacie » (<see cref="RegleAdressePharmacie"/>).</summary>
    public const int AdresseMax = RegleAdressePharmacie.LongueurMax;
    /// <summary>Valeurs de départ hors groupe du titulaire (décisions P1 et P4 du 2026-11-29).</summary>
    public const int PlafondDefaut = 5, RecherchesDefaut = 50;

    /// <summary>Contrôle et met en forme ; refus clair, sur le champ en cause.</summary>
    public static ReglagesReseau Verifier(ReglagesReseau r)
    {
        var loc = VerifierLocalisation(r.Localisation);
        var cercles = r.Adhesions.Select(a => a.Cercle).ToList();
        if (cercles.Count != CerclesReseau.Tous.Count || CerclesReseau.Tous.Any(c => cercles.Count(x => x == c) != 1))
            throw new RegleMetierException("Réseau : les trois cercles (groupe, réseaux d'entraide, zone) doivent être réglés, chacun une fois.");
        var adhesions = r.Adhesions.Select(VerifierAdhesion).OrderBy(a => CerclesReseau.Tous.ToList().IndexOf(a.Cercle)).ToList();
        // Localisation obligatoire pour entrer dans un réseau, quel qu'il soit (décision du titulaire du 2026-11-29) : la wilaya au moins
        // (la commune affine la recherche par zone ; sans elle, repli sur la wilaya)
        if (adhesions.Any(a => a.Actif) && loc.WilayaCode is null)
            throw new RegleMetierException("Réseau d'officines : renseignez au moins la wilaya de la pharmacie pour activer un cercle.", "wilaya");
        return new ReglagesReseau(loc, adhesions);
    }

    public static LocalisationPharmacie VerifierLocalisation(LocalisationPharmacie l)
    {
        var wilaya = RegleWilaya.Normaliser(l.WilayaCode);
        var commune = string.IsNullOrWhiteSpace(l.Commune) ? null : l.Commune.Trim();
        if (commune is { Length: > CommuneMax }) throw new RegleMetierException($"Commune : {CommuneMax} caractères au plus.", "commune");
        // Adresse : règle unique de l'adresse de la pharmacie (revue n° 106 : sur une ligne, espaces réduits, 1 000 caractères au plus)
        var adresse = RegleAdressePharmacie.Normaliser(l.Adresse);
        return new LocalisationPharmacie(wilaya, commune, adresse, l.CommuneId);
    }

    public static AdhesionReseau VerifierAdhesion(AdhesionReseau a)
    {
        if (!CerclesReseau.Tous.Contains(a.Cercle)) throw new RegleMetierException($"Réseau : cercle inconnu ({a.Cercle}).");
        var nom = Nom(a.Cercle);
        if (a.Niveau is not (NiveauxReseau.Quantite or NiveauxReseau.OuiNon)) throw new RegleMetierException($"{nom} : niveau de détail inconnu.", Champ(a, "niveau"));
        var groupe = a.Cercle == CerclesReseau.Groupe;
        // Hors groupe du titulaire : jamais la quantité, toujours un plafond et une limite de recherches (contre l'espionnage du stock)
        if (!groupe && a.Niveau != NiveauxReseau.OuiNon)
            throw new RegleMetierException($"{nom} : seule la réponse « disponible oui/non » est permise, jamais la quantité.", Champ(a, "niveau"));
        if (a.PlafondBoites is { } p && (p < 1 || p > PlafondMax))
            throw new RegleMetierException($"{nom} : quantité demandable de 1 à {PlafondMax} boîtes.", Champ(a, "plafond"));
        if (!groupe && a.PlafondBoites is null)
            throw new RegleMetierException($"{nom} : la quantité demandable au plus est obligatoire (1 à {PlafondMax} boîtes).", Champ(a, "plafond"));
        if (a.ReserveBoites is { } r && (r < 0 || r > ReserveMax))
            throw new RegleMetierException($"{nom} : réserve de 0 à {ReserveMax} boîtes.", Champ(a, "reserve"));
        if (a.RecherchesJour is { } n && (n < 1 || n > RecherchesMax))
            throw new RegleMetierException($"{nom} : de 1 à {RecherchesMax} recherches par jour.", Champ(a, "recherches"));
        if (!groupe && a.RecherchesJour is null)
            throw new RegleMetierException($"{nom} : le nombre de recherches par jour est obligatoire (1 à {RecherchesMax}).", Champ(a, "recherches"));
        // Liste du stock (script 239) : groupe du titulaire seulement, jamais hors groupe
        if (!groupe && a.VoirToutStock)
            throw new RegleMetierException($"{nom} : la liste de tout le stock ne s'ouvre qu'aux officines du groupe du titulaire.", Champ(a, "voir_tout_stock"));
        return a;
    }

    public static string Nom(string cercle) => cercle switch
    {
        CerclesReseau.Groupe => "Groupe du titulaire",
        CerclesReseau.SousReseaux => "Réseaux d'entraide",
        CerclesReseau.Zone => "Réseaux par défaut (national, région, wilaya, daïra, commune)",
        _ => cercle
    };

    private static string Champ(AdhesionReseau a, string champ) => $"{a.Cercle}_{champ}";

}

/// <summary>Lecture des réglages du réseau (droit « reseau.regler »).</summary>
public sealed class ConsulterReseau(IReseauDepot depot, IPermissionService droits)
{
    public async Task<ReglagesReseau> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler, "voir les réglages du réseau d'officines", ct);
        return await depot.LireAsync(ct);
    }
}

/// <summary>Communes d'une wilaya, pour choisir celle de la pharmacie (droit « reseau.regler »).</summary>
public sealed class ListerCommunes(IReseauDepot depot, IPermissionService droits)
{
    public async Task<IReadOnlyList<CommuneReferentiel>> ExecuterAsync(string? wilaya, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler, "voir les communes", ct);
        var w = RegleWilaya.Normaliser(wilaya) ?? throw new RegleMetierException("Wilaya attendue.", "wilaya");
        return await depot.CommunesAsync(w, ct);
    }
}

/// <summary>
/// Réglage du réseau (droit « reseau.regler », titulaire par défaut ; pack G contrôlé par la route) : localisation et adhésions
/// enregistrées ensemble ; inscrit au journal des actions sensibles avec la valeur avant et après (action « reseau_regle »), dans la même
/// transaction que l'enregistrement (convention des opérations sensibles : pas de réglage sans trace, pas de trace sans réglage).
/// </summary>
public sealed class ModifierReseau(IReseauDepot depot, IPermissionService droits, Offre.IPacksOffre? packs = null)
{
    public const string Action = "reseau_regle";

    public async Task ExecuterAsync(ReglagesReseau saisie, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler, "régler le réseau d'officines", ct);
        var r = RegleReseau.Verifier(saisie);
        if (r.Localisation.WilayaCode is { } w && !await depot.WilayaConnueAsync(w, ct))
            throw new RegleMetierException($"Wilaya {w} : absente du référentiel des wilayas.", "wilaya");
        // Commune du référentiel (script 180) : son nom est repris ; elle doit être dans la wilaya choisie
        if (r.Localisation.CommuneId is { } id)
        {
            var c = await depot.CommuneAsync(id, ct) ?? throw new RegleMetierException("Commune inconnue du référentiel des communes.", "commune");
            if (r.Localisation.WilayaCode is { } wc && wc != c.WilayaCode)
            {
                var nomWilaya = await depot.NomWilayaAsync(wc, ct);
                throw new RegleMetierException($"La commune {c.Nom} n'est pas dans la wilaya {(nomWilaya is null ? wc : $"{wc} · {nomWilaya}")} : choisissez une commune de cette wilaya.", "commune");
            }
            r = r with { Localisation = r.Localisation with { WilayaCode = c.WilayaCode, Commune = c.Nom } };
        }
        var avant = await depot.LireAsync(ct);
        // Pack G recentré (décision du titulaire du 2026-12-11) : réglages du réseau ouverts sans le pack G, sauf le groupe du titulaire (pack G) :
        // son adhésion enregistrée ne change pas sans lui
        if (packs is not null && !Pareil(Groupe(avant), Groupe(r)) && !await packs.InclusAsync(Offre.PacksOffre.MultiOfficines, ct))
            throw new Offre.OptionNonIncluseException(Offre.PacksOffre.MultiOfficines);
        await depot.EnregistrerAsync(r, utilisateurId, new JournalDansTransaction(Action, "reseau_adhesion", null, new Dictionary<string, object?>
        {
            ["avant"] = Valeur(avant), ["apres"] = Valeur(r)
        }, Permissions.ReseauRegler), ct);
    }

    private static AdhesionReseau? Groupe(ReglagesReseau r) => r.Adhesions.FirstOrDefault(a => a.Cercle == CerclesReseau.Groupe);

    /// <summary>Adhésion au groupe inchangée ; absente et inactive valent pareil (rien de partagé dans les deux cas).</summary>
    private static bool Pareil(AdhesionReseau? a, AdhesionReseau? b) => a == b || (a is null or { Actif: false }) && (b is null or { Actif: false });

    private static object Valeur(ReglagesReseau r) => new
    {
        wilaya = r.Localisation.WilayaCode, commune = r.Localisation.Commune, commune_id = r.Localisation.CommuneId,
        adresse = r.Localisation.Adresse,
        cercles = r.Adhesions.Select(a => new
        {
            cercle = a.Cercle, actif = a.Actif, niveau = a.Niveau, exclure_psychotropes = a.ExclurePsychotropes, exclure_sensibles = a.ExclureSensibles,
            plafond = a.PlafondBoites, reserve = a.ReserveBoites, recherches_jour = a.RecherchesJour, voir_tout_stock = a.VoirToutStock
        }).ToList()
    };
}
