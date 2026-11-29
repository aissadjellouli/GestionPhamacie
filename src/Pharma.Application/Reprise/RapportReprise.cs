using System.Globalization;
using System.Text;
using System.Text.Json;
using Pharma.Application.Administration;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Reprise;

namespace Pharma.Application.Reprise;

// ---- Rapport de reprise des données (script 190) -----------------------------------------------------------------
// Produit à la fin de chaque reprise (chargée ou abandonnée), gardé en ajout seul dans un journal chaîné (rapport_reprise).
// Données personnelles : le rapport ne contient que des comptes, des numéros de ligne et des identifiants techniques ; jamais le nom
// ni une valeur d'une ligne du fichier. Les messages de contrôle de l'écran (qui citent des noms de patients) n'y sont pas recopiés.

/// <summary>Fichier lu pour une catégorie : nom sans dossier, taille et empreinte SHA-256 (null : base ODBC sans fichier).</summary>
public sealed record FichierRapport(string Categorie, string TableSource, string? NomFichier, long? Octets, string? Sha256);

/// <summary>Une catégorie du rapport. Lues = Importées + Rejetées + Fusionnées + Non chargées.</summary>
public sealed record CategorieRapport(string Code, string Libelle, int Lues, int Importees, int Rejetees, int Fusionnees, int NonChargees);

/// <summary>Total de contrôle : valeur lue dans les lignes retenues du fichier, valeur chargée dans la base (null : reprise abandonnée).</summary>
public sealed record TotalControleRapport(string Indicateur, decimal Source, decimal? Charge, decimal? Ecart);

/// <summary>Ligne refusée à la lecture : n° de la ligne de données (la première sous l'en-tête est la 1 ; null : indéterminé) et raison.</summary>
public sealed record RejetRapport(string Categorie, int? Ligne, string Raison);

/// <summary>Ce qui est gardé en JSON dans rapport_reprise.contenu (les premières lignes rejetées seulement ; toutes sont dans le CSV).</summary>
public sealed record ContenuRapportReprise(IReadOnlyList<FichierRapport> Fichiers, IReadOnlyList<CategorieRapport> Categories,
    IReadOnlyList<TotalControleRapport> Totaux, IReadOnlyList<string> Avertissements, IReadOnlyList<RejetRapport> Rejets);

/// <summary>Rapport à inscrire (Issue : charge ou annule).</summary>
public sealed record NouveauRapportReprise(long SessionId, string Issue, string Logiciel, string? LancePar, DateTime Debut, DateTime TermineLe,
    string? TerminePar, int Lues, int Importees, int Rejetees, int Fusionnees, int Avertissements, ContenuRapportReprise Contenu, int RejetsTotal, string? RejetsCsv);

/// <summary>Rapport relu. RejetsTotal : toutes les lignes rejetées ; Contenu.Rejets n'en montre que les premières.</summary>
public sealed record RapportReprise(long Id, long SessionId, string Issue, string Logiciel, string? LancePar, DateTime Debut, DateTime TermineLe,
    string? TerminePar, DateTime CreeLe, int Lues, int Importees, int Rejetees, int Fusionnees, int Avertissements, int RejetsTotal, bool AUnCsv,
    ContenuRapportReprise Contenu);

/// <summary>Ligne de la liste des rapports.</summary>
public sealed record ResumeRapportReprise(long Id, long SessionId, string Issue, string Logiciel, string? LancePar, DateTime Debut, DateTime TermineLe,
    int Lues, int Importees, int Rejetees, int Fusionnees, int Avertissements);

/// <summary>Lecture d'une catégorie pendant l'extraction : lignes lues, retenues (copiées en zone de transit) et rejetées.</summary>
public sealed record LectureReprise(string Cible, int Lues, int Retenues, int Rejetees);

/// <summary>Ce que le chargement a fait d'une catégorie : lignes créées (Importées) et lignes rapprochées de l'existant (Fusionnées).</summary>
public sealed record ChargementCategorie(int Importees, int Fusionnees);

/// <summary>Tout ce que la base sait d'une reprise pour en faire le rapport.</summary>
public sealed record DonneesRapportReprise(SessionReprise Session, IReadOnlyList<FichierRapport> Fichiers, IReadOnlyList<LectureReprise> Lectures,
    IReadOnlyDictionary<string, int> Retenues, IReadOnlyDictionary<string, ChargementCategorie> Chargement, IReadOnlyList<RejetRapport> Rejets, int RejetsTotal,
    IReadOnlyList<LigneVerification> Verification, IReadOnlyDictionary<string, int> AvertissementsControle,
    int LotsDateAVerifier, int DoublonsAValider, int ProduitsAVerifier);

public interface IRapportsReprise
{
    /// <summary>Fichiers lus à l'extraction (un par catégorie).</summary>
    Task EnregistrerFichiersAsync(long session, IReadOnlyList<FichierRapport> fichiers, CancellationToken ct = default);
    Task<DonneesRapportReprise?> DonneesAsync(long session, CancellationToken ct = default);
    /// <summary>Inscrit le rapport (ajout seul) ; un rapport existe déjà pour cette reprise : son identifiant, rien n'est ajouté.</summary>
    Task<long> InscrireAsync(NouveauRapportReprise rapport, CancellationToken ct = default);
    Task<Page<ResumeRapportReprise>> ListerAsync(string? recherche, DemandePage page, CancellationToken ct = default);
    Task<RapportReprise?> LireAsync(long id, CancellationToken ct = default);
    Task<long?> IdDeLaSessionAsync(long session, CancellationToken ct = default);
    Task<string?> RejetsCsvAsync(long id, CancellationToken ct = default);
}

/// <summary>Empreintes des fichiers que la reprise va lire (calculées avant la lecture, fichiers jamais modifiés).</summary>
public interface IFichiersSourceReprise
{
    Task<IReadOnlyList<FichierRapport>> EmpreintesAsync(string chaineConnexion, IReadOnlyList<(CibleReprise Cible, string Table)> tables, CancellationToken ct = default);
}

public interface IDocumentsRapportReprise
{
    byte[] Rapport(RapportReprise rapport, string? pharmacie);
}

public static class RapportsReprise
{
    /// <summary>Nombre de lignes rejetées gardées dans le rapport (JSON) et imprimées dans le PDF.</summary>
    public const int RejetsAffiches = 200;
    /// <summary>Nombre de lignes rejetées gardées dans le fichier CSV ; au-delà, seul le total est donné.</summary>
    public const int RejetsCsvMax = 50_000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static readonly IReadOnlyList<string> Codes = ["produits", "stock", "fournisseurs", "clients", "historique_chifa", "historique_mdn"];

    public static string Code(CibleReprise c) => c switch
    {
        CibleReprise.Produits => "produits",
        CibleReprise.Stock => "stock",
        CibleReprise.Fournisseurs => "fournisseurs",
        CibleReprise.HistoriqueChifa => "historique_chifa",
        CibleReprise.HistoriqueMdn => "historique_mdn",
        _ => "clients"
    };

    public static string Libelle(string code) => code switch
    {
        "produits" => "Produits",
        "stock" => "Stock par lot",
        "fournisseurs" => "Grossistes et dettes",
        "clients" => "Clients et crédits",
        "historique_chifa" => "Historique des factures Chifa",
        "historique_mdn" => "Historique des factures MDN",
        _ => code
    };

    public static string LibelleIssue(string issue) => issue == "charge" ? "Chargée" : "Abandonnée";

    public static string VersJson(ContenuRapportReprise c) => JsonSerializer.Serialize(c, Json);

    public static ContenuRapportReprise LireJson(string json) =>
        JsonSerializer.Deserialize<ContenuRapportReprise>(json, Json) ?? throw new InvalidOperationException("Contenu du rapport de reprise illisible.");

    /// <summary>Fichier CSV des lignes rejetées (séparateur point-virgule, UTF-8) : catégorie, n° de ligne, raison. Aucune valeur de ligne.</summary>
    public static string Csv(IEnumerable<RejetRapport> rejets)
    {
        var sb = new StringBuilder("categorie;ligne;raison\r\n");
        foreach (var r in rejets)
            sb.Append(r.Categorie).Append(';').Append(r.Ligne?.ToString(CultureInfo.InvariantCulture)).Append(';').Append(Champ(r.Raison)).Append("\r\n");
        return sb.ToString();
    }

    private static string Champ(string v) => v.IndexOfAny([';', '"', '\r', '\n']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;

    /// <summary>Construit le rapport. Issue : charge ou annule (abandon : rien n'a été chargé, aucune valeur « chargée »).</summary>
    public static NouveauRapportReprise Construire(DonneesRapportReprise d, string issue, DateTime termineLe, string? terminePar)
    {
        var charge = issue == "charge";
        var avertissements = new List<string>();
        var categories = new List<CategorieRapport>();
        var releveConnu = d.Lectures.Count > 0;

        foreach (var code in Codes)
        {
            var lecture = d.Lectures.FirstOrDefault(l => l.Cible == code);
            var retenues = d.Retenues.GetValueOrDefault(code);
            if (lecture is null && retenues == 0 && !d.Fichiers.Any(f => f.Categorie == code)) continue;
            // Sans relevé (reprise d'avant le script 190) : seules les lignes retenues sont connues
            var lues = lecture?.Lues ?? retenues;
            var rejetees = lecture?.Rejetees ?? 0;
            var c = charge ? d.Chargement.GetValueOrDefault(code) ?? new ChargementCategorie(0, 0) : new ChargementCategorie(0, 0);
            var nonChargees = lues - rejetees - c.Importees - c.Fusionnees;
            if (nonChargees < 0)
            {
                avertissements.Add($"{Libelle(code)} : les nombres chargés dépassent les lignes lues ({-nonChargees} de trop) ; à vérifier avec le journal.");
                nonChargees = 0;
            }
            categories.Add(new CategorieRapport(code, Libelle(code), lues, c.Importees, rejetees, c.Fusionnees, nonChargees));
        }

        var totaux = d.Verification
            .Select(v => new TotalControleRapport(v.Indicateur, v.Ancien, charge ? v.Nouveau : null, charge ? v.Nouveau - v.Ancien : null)).ToList();

        // ---- Avertissements -------------------------------------------------------------------------------------------
        if (!charge) avertissements.Add("Reprise abandonnée : rien n'a été chargé dans la base.");
        if (!releveConnu)
            avertissements.Add("Relevé de lecture non conservé (reprise faite avant le script 190) : lignes rejetées et empreintes des fichiers inconnues ; " +
                               "les nombres lus sont ceux de la zone de transit.");
        else if (d.Fichiers.Count == 0)
            avertissements.Add("Aucune empreinte de fichier conservée pour cette reprise.");
        if (d.Fichiers.Any(f => f.Sha256 is null))
            avertissements.Add("Source sans fichier (base ODBC) : pas d'empreinte SHA-256 pour " +
                               string.Join(", ", d.Fichiers.Where(f => f.Sha256 is null).Select(f => Libelle(f.Categorie))) + ".");
        foreach (var e in d.AvertissementsControle.OrderBy(e => e.Key))
            avertissements.Add($"{e.Value} avertissement(s) de contrôle sur « {e.Key} » (détail dans l'écran de la reprise).");
        if (charge)
        {
            foreach (var t in totaux.Where(t => t.Ecart is { } e && e != 0))
                avertissements.Add($"Écart sur « {t.Indicateur} » : source {t.Source.ToString("N2", Fr)}, chargé {t.Charge?.ToString("N2", Fr)}.");
            if (d.LotsDateAVerifier > 0)
                avertissements.Add($"{d.LotsDateAVerifier} lot(s) chargé(s) avec une date de péremption inconnue (date à vérifier, provisoirement à un an).");
            if (d.ProduitsAVerifier > 0)
                avertissements.Add($"{d.ProduitsAVerifier} produit(s) créé(s) « à vérifier » (classe inconnue de la nomenclature) : non vendables avant confirmation du titulaire.");
            if (d.DoublonsAValider > 0)
                avertissements.Add($"{d.DoublonsAValider} patient(s) en doublon de n° d'assuré en attente de décision du titulaire (Administration › Doublons d'import).");
        }
        if (d.RejetsTotal > d.Rejets.Count)
            avertissements.Add($"{d.RejetsTotal} lignes rejetées, dont {d.Rejets.Count} listées dans le fichier CSV : les autres ne sont que comptées.");
        avertissements.Add("Les totaux « source » sont calculés sur les lignes lues et retenues du fichier (les lignes rejetées n'y figurent pas) : " +
                           "aucun total déclaré par l'ancien logiciel n'est lu par la reprise.");

        var contenu = new ContenuRapportReprise(d.Fichiers, categories, totaux, avertissements, d.Rejets.Take(RejetsAffiches).ToList());
        return new NouveauRapportReprise(d.Session.Id, issue, d.Session.Logiciel, d.Session.LancePar, d.Session.Debut, termineLe, terminePar,
            categories.Sum(c => c.Lues), categories.Sum(c => c.Importees), categories.Sum(c => c.Rejetees), categories.Sum(c => c.Fusionnees),
            avertissements.Count, contenu, d.RejetsTotal, d.Rejets.Count == 0 ? null : Csv(d.Rejets));
    }

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
}

// ---- Cas d'usage (super admin seulement, comme tout le module Reprise) ----------------------------------------------

/// <summary>
/// Fait le rapport d'une reprise terminée (chargée ou abandonnée) et l'inscrit en ajout seul. Appelé par le chargement et par l'abandon ;
/// appelable aussi à la demande pour une reprise plus ancienne ou si l'inscription a échoué. Un rapport existant n'est jamais refait.
/// </summary>
public sealed class GenererRapportReprise(IRapportsReprise rapports, SuperAdmin.SuperAdminCourant superAdmin, IJournal journal)
{
    public async Task<long> ExecuterAsync(long session, long utilisateurId, CancellationToken ct = default)
    {
        superAdmin.Exiger("produire le rapport de reprise de données");
        if (await rapports.IdDeLaSessionAsync(session, ct) is { } existant) return existant;
        var d = await rapports.DonneesAsync(session, ct) ?? throw new RegleMetierException("Session de reprise introuvable.");
        if (d.Session.Statut == "en_cours")
            throw new RegleMetierException("Cette reprise n’est pas terminée : le rapport est produit au chargement ou à l’abandon.");
        var charge = d.Session.Statut == "charge";
        var rapport = RapportsReprise.Construire(d, charge ? "charge" : "annule",
            charge ? d.Session.ChargeLe ?? DateTime.UtcNow : DateTime.UtcNow, charge ? d.Session.ChargePar ?? superAdmin.Auteur : superAdmin.Auteur);
        var id = await rapports.InscrireAsync(rapport, ct);
        var details = superAdmin.Trace();
        details["session"] = session;
        details["issue"] = rapport.Issue;
        details["lues"] = rapport.Lues;
        details["importees"] = rapport.Importees;
        details["rejetees"] = rapport.Rejetees;
        details["fusionnees"] = rapport.Fusionnees;
        details["avertissements"] = rapport.Avertissements;
        await journal.EcrireAsync(utilisateurId, "reprise_rapport", "rapport_reprise", id, details, null, ct);
        return id;
    }

    /// <summary>
    /// Pour le chargement et l'abandon, déjà faits et définitifs : une panne du rapport ne doit pas faire croire qu'ils ont échoué.
    /// L'échec est inscrit au journal (type de l'erreur seulement) et le rapport se produit ensuite depuis l'écran de la reprise.
    /// </summary>
    public async Task ExecuterOuSignalerAsync(long session, long utilisateurId, CancellationToken ct = default)
    {
        try
        {
            await ExecuterAsync(session, utilisateurId, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            var details = superAdmin.Trace();
            details["session"] = session;
            details["erreur"] = e.GetType().Name;
            await journal.EcrireAsync(utilisateurId, "reprise_rapport_echec", "import.session", session, details, null, ct);
        }
    }
}

/// <summary>Liste, détail, PDF et CSV des rapports de reprise.</summary>
public sealed class ConsulterRapportsReprise(IRapportsReprise rapports, SuperAdmin.SuperAdminCourant superAdmin, IDocumentsRapportReprise documents,
    IPharmacie pharmacie)
{
    private const string Action = "consulter les rapports de reprise de données";

    public async Task<Page<ResumeRapportReprise>> ListerAsync(string? recherche, DemandePage page, CancellationToken ct = default)
    {
        superAdmin.Exiger(Action);
        var r = string.IsNullOrWhiteSpace(recherche) ? null : recherche.Trim();
        if (r is { Length: > 100 }) throw new RegleMetierException("Recherche : 100 caractères au plus.", "recherche");
        return await rapports.ListerAsync(r, page, ct);
    }

    public async Task<RapportReprise?> LireAsync(long id, CancellationToken ct = default)
    {
        superAdmin.Exiger(Action);
        return await rapports.LireAsync(id, ct);
    }

    public async Task<long?> IdDeLaSessionAsync(long session, CancellationToken ct = default)
    {
        superAdmin.Exiger(Action);
        return await rapports.IdDeLaSessionAsync(session, ct);
    }

    public async Task<(byte[] Contenu, string NomFichier)> PdfAsync(long id, CancellationToken ct = default)
    {
        superAdmin.Exiger(Action);
        var r = await rapports.LireAsync(id, ct) ?? throw new RegleMetierException("Rapport de reprise introuvable.");
        return (documents.Rapport(r, (await pharmacie.LireAsync(ct)).Nom), $"rapport_reprise_{r.SessionId}.pdf");
    }

    /// <summary>Toutes les lignes rejetées (n° de ligne et raison), en UTF-8 avec marque d'ordre des octets pour Excel.</summary>
    public async Task<(byte[] Contenu, string NomFichier)> RejetsCsvAsync(long id, CancellationToken ct = default)
    {
        superAdmin.Exiger(Action);
        var r = await rapports.LireAsync(id, ct) ?? throw new RegleMetierException("Rapport de reprise introuvable.");
        var csv = await rapports.RejetsCsvAsync(id, ct) ?? RapportsReprise.Csv([]);
        return ([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv)], $"rapport_reprise_{r.SessionId}_lignes_rejetees.csv");
    }
}
