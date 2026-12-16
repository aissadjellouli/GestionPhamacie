using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;

namespace Pharma.Application.Ordonnances;

/// <summary>Produit du catalogue rapproché d'une ligne lue sur l'ordonnance (score de 0 à 1).</summary>
public sealed record ProduitCandidat(
    long ProduitId, string NomCommercial, string? Dci, string? Dosage, string? Forme,
    decimal PrixPublic, int Stock, ClasseReglementaire Classe, double Score);

/// <summary>
/// Ligne lue et produits proposés ; NombreBoites quand l'ordonnance l'écrit (« 2 boîtes »), sinon null. DureeJours (« QSP 3 mois ») et
/// Posologie (« 1CP 2*/J ») lues sur la rangée du médicament ou sur la suivante (2026-12-16) ; null : non écrites ou non lues.
/// </summary>
public sealed record LigneLue(string Texte, IReadOnlyList<ProduitCandidat> Candidats, int? NombreBoites = null,
    int? DureeJours = null, Pharma.Domain.Ventes.PosologieChifa? Posologie = null);

/// <summary>Résultat de l'analyse : lignes rapprochées du catalogue, nombre de lignes sans correspondance, en-tête lu.</summary>
public sealed record AnalyseOrdonnance(IReadOnlyList<LigneLue> Lignes, int LignesIgnorees, EnteteLue? Entete = null);

public interface IRapprochementCatalogue
{
    /// <summary>Produits actifs dont le nom ou la DCI ressemble au texte, meilleurs d'abord, score minimal compris.</summary>
    Task<IReadOnlyList<ProduitCandidat>> RapprocherAsync(string texte, int limite, double scoreMinimal, CancellationToken ct = default);
}

public interface IStockageOrdonnances
{
    /// <summary>Enregistre l'image et renvoie son jeton (nom de fichier généré, jamais fourni par le poste).</summary>
    Task<string> EnregistrerAsync(byte[] contenu, string extension, CancellationToken ct = default);
    bool Existe(string jeton);

    /// <summary>
    /// Contenu de l'image désignée par son jeton (historique d'un patient, script 219) ; null si le jeton n'a pas la forme attendue ou si
    /// le fichier n'est plus sur le serveur. Sans implémentation (doublures de tests) : null.
    /// </summary>
    Task<byte[]?> LireAsync(string jeton, CancellationToken ct = default) => Task.FromResult<byte[]?>(null);
}

/// <summary>
/// Rapproche les lignes lues par l'OCR du poste avec le catalogue. Ne décide rien : le caissier valide chaque ligne.
/// Depuis le 2026-12-16 (<see cref="LectureTexteOrdonnance"/>) : rangées d'en-tête, de pied et de tampon écartées (cabinet, médecin,
/// coordonnées, patient), rangée de posologie ou de durée seule rattachée au médicament qui la précède, seul le nom du médicament
/// (sans numéro, durée ni posologie) envoyé au catalogue, en-tête (date, médecin, patient) relevé.
/// </summary>
public sealed class AnalyserOrdonnance(IRapprochementCatalogue catalogue)
{
    public const int MaxLignes = 60;
    public const int CandidatsParLigne = 3;
    public const double ScoreMinimal = 0.45;

    public async Task<AnalyseOrdonnance> ExecuterAsync(IReadOnlyList<string> lignes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lignes);
        var rangees = lignes.Take(MaxLignes).Select(Nettoyer).ToList();
        var resultat = new List<LigneLue>();
        var ignorees = 0;
        int? derniere = null;   // ligne du dernier médicament lu : reçoit la posologie ou la durée de la rangée suivante
        foreach (var brute in rangees)
        {
            var texte = LectureTexteOrdonnance.Corriger(brute);
            if (LectureTexteOrdonnance.EstComplement(texte))
            {
                if (derniere is { } i) resultat[i] = Completer(resultat[i], LectureTexteOrdonnance.Medicament(texte));
                else ignorees++;
                continue;
            }
            derniere = null;
            if (!PeutEtreUnMedicament(texte) || LectureTexteOrdonnance.HorsMedicament(texte)) { ignorees++; continue; }
            var lu = LectureTexteOrdonnance.Medicament(texte);
            if (LectureTexteOrdonnance.PremierMot(lu.Nom) is null) { ignorees++; continue; }
            var candidats = await catalogue.RapprocherAsync(lu.Nom, CandidatsParLigne, ScoreMinimal, ct);
            if (candidats.Count == 0) { ignorees++; continue; }
            // Un même produit lu sur deux lignes n'est proposé qu'une fois
            if (resultat.Any(l => l.Candidats[0].ProduitId == candidats[0].ProduitId)) continue;
            resultat.Add(new LigneLue(texte, candidats, lu.Boites, lu.DureeJours, lu.Posologie));
            derniere = resultat.Count - 1;
        }
        return new AnalyseOrdonnance(resultat, ignorees, LectureTexteOrdonnance.Entete(rangees));
    }

    /// <summary>Ce qui manque à la ligne est pris sur la rangée suivante ; ce que la ligne porte déjà est gardé.</summary>
    private static LigneLue Completer(LigneLue l, MedicamentLu suite) => l with
    {
        NombreBoites = l.NombreBoites ?? suite.Boites,
        DureeJours = l.DureeJours ?? suite.DureeJours,
        Posologie = l.Posologie ?? suite.Posologie
    };

    private static string Nettoyer(string? ligne) =>
        string.Join(' ', (ligne ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '-', '•', '*', '.', ':');

    /// <summary>Au moins 4 lettres : écarte les dates, numéros et signatures lus par l'OCR.</summary>
    private static bool PeutEtreUnMedicament(string texte) => texte.Count(char.IsLetter) >= 4 && texte.Length <= 200;
}

/// <summary>Image de l'ordonnance (JPEG, PNG) conservée sur le serveur et liée ensuite à la vente.</summary>
public sealed class EnregistrerScanOrdonnance(IStockageOrdonnances stockage, Commun.IJournal? journal = null)
{
    public const int TailleMax = 10 * 1024 * 1024;

    public Task<string> ExecuterAsync(byte[] contenu, CancellationToken ct = default) => ExecuterAsync(contenu, null, ct);

    /// <summary>
    /// Carnet des opérations (script 253, E11) : la collecte de l'image est inscrite (« ordonnance_scannee » : format et taille du
    /// fichier ; ni patient, ni contenu, ni jeton du fichier), par l'employé qui l'a scannée.
    /// </summary>
    public async Task<string> ExecuterAsync(byte[] contenu, long? utilisateurId, CancellationToken ct = default)
    {
        if (contenu.Length == 0)
            throw new RegleMetierException("Image d’ordonnance vide.");
        if (contenu.Length > TailleMax)
            throw new RegleMetierException("Image d’ordonnance trop lourde (10 Mo au maximum).");
        var extension = Format(contenu)
            ?? throw new RegleMetierException("Format d’image non reconnu : JPEG ou PNG attendu.");
        var reference = await stockage.EnregistrerAsync(contenu, extension, ct);
        if (journal is not null && utilisateurId is { } u)
            await journal.EcrireAsync(u, Commun.ActionsCarnet.OrdonnanceScannee, "ordonnance_scan", null, new Dictionary<string, object?>
                { ["format"] = extension, ["taille_octets"] = contenu.Length },
                Domain.Securite.Permissions.CaisseVendre, ct);
        return reference;
    }

    /// <summary>Le format est lu dans le contenu (signature du fichier), jamais dans un nom fourni par le poste.</summary>
    private static string? Format(byte[] c) =>
        c is [0xFF, 0xD8, 0xFF, ..] ? "jpg"
        : c is [0x89, 0x50, 0x4E, 0x47, ..] ? "png"
        : null;
}
