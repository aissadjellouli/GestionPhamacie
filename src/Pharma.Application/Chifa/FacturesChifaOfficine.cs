using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Pharma.Application.Commun;
using Pharma.Application.Referentiels;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Referentiels;
using Pharma.Domain.Securite;

namespace Pharma.Application.Chifa;

// ---- Lot B Chifa (« go » du titulaire du 2026-12-01, script 206) : factures signées lues dans une copie de STOCK.mdb ----

/// <summary>Ligne d'une facture signée de CHIFA-Officine (detail_facture) : code CNAS, prix, quantité, durée de traitement, parts.</summary>
public sealed record LigneFactureSignee(string CodeCnas, decimal Prix, int Quantite, int? DureeJours, decimal Montant, decimal PartAssure,
    decimal PartOrganisme);

/// <summary>
/// Facture signée de CHIFA-Officine (facture et son bordereau) : n° à 8 chiffres, dates, bordereau et état (E/O, null tant qu'il n'est pas
/// clos), caisse, montants de la CNAS (TotalOrganisme = part organisme + majoration + FAE), lignes dans l'ordre de la copie.
/// </summary>
public sealed record FactureSignee(string Numero, DateOnly DateFacture, DateOnly? DateSoins, string? NumBordereau, string? EtatBordereau,
    string? Caisse, decimal MontantOrdonnance, decimal PartAssure, decimal PartOrganisme, string? MajorationType, decimal MajorationMontant,
    decimal Fae, decimal TotalOrganisme, IReadOnlyList<LigneFactureSignee> Lignes)
{
    /// <summary>SHA-256 du contenu (en-tête et lignes, culture invariante) : une facture relue identique ne change pas.</summary>
    public string Empreinte()
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append(Numero).Append('|').Append(DateFacture.ToString("yyyy-MM-dd", c)).Append('|').Append(DateSoins?.ToString("yyyy-MM-dd", c))
          .Append('|').Append(NumBordereau).Append('|').Append(EtatBordereau).Append('|').Append(Caisse)
          .Append('|').Append(MontantOrdonnance.ToString("0.00", c)).Append('|').Append(PartAssure.ToString("0.00", c))
          .Append('|').Append(PartOrganisme.ToString("0.00", c)).Append('|').Append(MajorationType).Append('|').Append(MajorationMontant.ToString("0.00", c))
          .Append('|').Append(Fae.ToString("0.00", c)).Append('|').Append(TotalOrganisme.ToString("0.00", c));
        foreach (var l in Lignes)
            sb.Append('\n').Append(l.CodeCnas).Append('|').Append(l.Prix.ToString("0.00", c)).Append('|').Append(l.Quantite.ToString(c))
              .Append('|').Append(l.DureeJours?.ToString(c)).Append('|').Append(l.Montant.ToString("0.00", c))
              .Append('|').Append(l.PartAssure.ToString("0.00", c)).Append('|').Append(l.PartOrganisme.ToString("0.00", c));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}

/// <summary>
/// Copie de STOCK.mdb lue : nom du fichier (sans dossier), taille, date de la copie, empreinte SHA-256, factures reprises et ignorées
/// (Ignorees comprend les Doublons : n° de facture présent plusieurs fois dans la copie, une seule occurrence gardée).
/// </summary>
public sealed record CopieStockLue(string Fichier, long Octets, DateTime CopieDuUtc, string Sha256, IReadOnlyList<FactureSignee> Factures, int Ignorees,
    int Doublons = 0);

/// <summary>
/// Lecture d'une copie de STOCK.mdb (base de CHIFA-Officine) : ouverte en lecture seule (fournisseur ACE.OLEDB.16.0, Mode=Read), après une
/// copie privée du fichier, jamais d'écriture. Copie absente, fournisseur absent ou structure inattendue : RegleMetierException (message clair).
/// </summary>
public interface ILecteurCopieStockChifa
{
    /// <summary>Chemin réglé de la copie (réglage Chifa:CopieStock sur le serveur), null s'il n'est pas réglé.</summary>
    string? Chemin { get; }
    Task<CopieStockLue> LireAsync(CancellationToken ct = default);
}

/// <summary>Résultat d'une lecture enregistrée : n° de lecture et nombres (factures lues, lignes, nouvelles, modifiées, ignorées).</summary>
public sealed record LectureChifaOfficine(long Id, DateTime LuLe, string LuPar, string Fichier, long Octets, DateTime CopieDu, int Factures, int Lignes,
    int Nouvelles, int Modifiees, int Ignorees);

/// <summary>
/// Facture signée vue dans « CHIFA non traitées » : VenteId / VenteNumero : vente validée de même n° (rapprochée) ; Exclusion : motif lisible ;
/// AbsenteDerniereCopie : la facture ne figurait plus dans la dernière copie lue (signalée, jamais supprimée).
/// </summary>
public sealed record FactureChifaOfficine(string Numero, DateOnly DateFacture, DateOnly? DateSoins, string? NumBordereau, string? EtatBordereau,
    string? Caisse, int Lignes, int Boites, decimal MontantOrdonnance, decimal PartAssure, decimal PartOrganisme, string? MajorationType,
    decimal MajorationMontant, decimal Fae, decimal TotalOrganisme, long? VenteId, string? VenteNumero, DateTime? ExclueLe, string? ExcluePar,
    string? ExclusionCode, string? Exclusion, bool AbsenteDerniereCopie, DateTime PremiereLecture);

/// <summary>
/// Ligne d'une facture signée avec notre correspondance : nom CNAS (nomenclature CNAS), produit du catalogue (association du volet, sinon
/// correspondance sûre), stock vendable de ce produit (ni périmé, ni bloqué).
/// </summary>
public sealed record LigneFactureChifaOfficine(int Rang, string CodeCnas, string? NomCnas, long? ProduitId, string? Produit, decimal Prix,
    int Quantite, int? DureeJours, decimal Montant, decimal PartAssure, decimal PartOrganisme, int? StockVendable);

/// <summary>Synthèse du filtre : nombre de factures non traitées et dû par la caisse correspondant.</summary>
public sealed record SyntheseChifaOfficine(int NonTraitees, decimal TotalNonTraitees);

/// <summary>Filtre de « CHIFA non traitées » : recherche (n° de facture ou de bordereau), mois de la facture (aaaa-mm), état.</summary>
public sealed record FiltreFacturesChifaOfficine(string? Recherche, string? Mois, string Etat = FiltreFacturesChifaOfficine.NonTraitees)
{
    public const string NonTraitees = "non_traitees";
    public const string Rapprochees = "rapprochees";
    public const string Exclues = "exclues";
    public const string Toutes = "toutes";

    public static string LireEtat(string? etat) => etat?.Trim().ToLowerInvariant() switch
    {
        Rapprochees => Rapprochees,
        Exclues => Exclues,
        Toutes => Toutes,
        _ => NonTraitees
    };

    /// <summary>Mois « aaaa-mm » (année 2000 à 2100), null si vide ; tout autre texte est refusé.</summary>
    public static string? LireMois(string? mois)
    {
        if (string.IsNullOrWhiteSpace(mois)) return null;
        var m = mois.Trim();
        if (DateOnly.TryParseExact(m + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 2000 and <= 2100)
            return m;
        throw new RegleMetierException("Mois attendu au format aaaa-mm.", "mois");
    }
}

public interface IFacturesChifaOfficine
{
    /// <summary>
    /// Enregistre une copie lue, en une transaction (une lecture à la fois) : facture nouvelle ajoutée, facture changée mise à jour avec ses
    /// lignes, facture identique seulement marquée « vue » ; jamais de suppression, l'exclusion est gardée. Un n° de facture présent plusieurs
    /// fois dans la copie n'est enregistré qu'une fois : les autres occurrences sont comptées dans les ignorées.
    /// </summary>
    Task<LectureChifaOfficine> EnregistrerAsync(CopieStockLue copie, long utilisateurId, CancellationToken ct = default);
    /// <summary>Dernière lecture enregistrée, null s'il n'y en a aucune.</summary>
    Task<LectureChifaOfficine?> DerniereLectureAsync(CancellationToken ct = default);
    Task<Page<FactureChifaOfficine>> ListerAsync(FiltreFacturesChifaOfficine filtre, DemandePage page, CancellationToken ct = default);
    Task<SyntheseChifaOfficine> SyntheseAsync(string? mois, CancellationToken ct = default);
    Task<FactureChifaOfficine?> LireAsync(string numero, CancellationToken ct = default);
    Task<IReadOnlyList<LigneFactureChifaOfficine>> LignesAsync(string numero, CancellationToken ct = default);
    /// <summary>Exclut la facture si elle n'est ni exclue ni rapprochée d'une vente validée (faux sinon).</summary>
    Task<bool> ExclureAsync(string numero, string motifCode, string? texte, long utilisateurId, CancellationToken ct = default);
    /// <summary>Rétablit la facture si elle est exclue (faux sinon).</summary>
    Task<bool> RetablirAsync(string numero, CancellationToken ct = default);
}

/// <summary>Règles de « CHIFA non traitées » (testables sans base).</summary>
public static class RegleFacturesChifaOfficine
{
    /// <summary>N° de facture CHIFA : 8 chiffres exactement (comme vente.chifa_facture), espaces retirés ; sinon refus.</summary>
    public static string Numero(string? saisie)
    {
        var n = saisie?.Trim() ?? "";
        return n.Length == 8 && n.All(char.IsAsciiDigit) ? n : throw new RegleMetierException("N° de facture CHIFA attendu : 8 chiffres.", "facture");
    }

    /// <summary>Exclusion : seulement une facture non exclue et sans vente validée de même n° (déjà traitée sinon).</summary>
    public static void VerifierExclusion(FactureChifaOfficine f)
    {
        if (f.ExclueLe is not null) throw new RegleMetierException("Cette facture est déjà exclue du traitement.", "facture");
        if (f.VenteId is not null)
            throw new RegleMetierException($"Cette facture est déjà rapprochée de la vente {f.VenteNumero} : elle n’est plus à traiter.", "facture");
    }
}

/// <summary>
/// « CHIFA non traitées » (Finances › Chifa) : lecture d'une copie de STOCK.mdb (droit chifa.importer, journalisée), liste filtrée par
/// mois et état, paginée (droit de vendre, comme les autres listes Chifa), détail des lignes avec notre stock ; « Exclure du traitement » et
/// « Rétablir » (droit chifa.exclure, jamais par code comptoir, motif de la liste « chifa_exclusion », journalisés).
/// </summary>
public sealed class FacturesChifaOfficineService(IFacturesChifaOfficine factures, ILecteurCopieStockChifa lecteur, IPermissionService droits,
    IJournal journal, IMotifsReglables? motifs = null)
{
    public const string ActionLecture = "chifa_officine_lue";
    public const string ActionExclure = "facture_chifa_exclue";
    public const string ActionRetablir = "facture_chifa_retablie";

    /// <summary>Copie réglée sur le serveur (nom du fichier seulement) et dernière lecture.</summary>
    public async Task<(bool Reglee, string? Fichier, LectureChifaOfficine? Derniere)> EtatAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "voir les factures CHIFA non traitées", ct);
        var chemin = lecteur.Chemin;
        return (!string.IsNullOrWhiteSpace(chemin), string.IsNullOrWhiteSpace(chemin) ? null : Path.GetFileName(chemin),
            await factures.DerniereLectureAsync(ct));
    }

    /// <summary>Délai maximum de l'enregistrement d'une copie lue (indépendant de la requête du poste).</summary>
    public static readonly TimeSpan DelaiEnregistrement = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Lit la copie de STOCK.mdb et enregistre les factures ; journalisé (fichier, empreinte, nombres). Une fois la copie lue, l'enregistrement
    /// et le journal ne dépendent plus de la requête du poste (poste fermé ou délai d'attente dépassé) : la lecture aboutit et est journalisée,
    /// dans la limite de DelaiEnregistrement.
    /// </summary>
    public async Task<LectureChifaOfficine> LireCopieAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ChifaImporter, "lire la copie de STOCK.mdb de CHIFA-Officine", ct);
        if (string.IsNullOrWhiteSpace(lecteur.Chemin))
            throw new RegleMetierException("Copie de STOCK.mdb non réglée sur le serveur (réglage Chifa:CopieStock) : voir l’installateur.", "copie");
        var copie = await lecteur.LireAsync(ct);
        using var fin = new CancellationTokenSource(DelaiEnregistrement);
        var lecture = await factures.EnregistrerAsync(copie, utilisateurId, fin.Token);
        await journal.EcrireAsync(utilisateurId, ActionLecture, "chifa_officine_lecture", lecture.Id,
            new Dictionary<string, object?>
            {
                ["fichier"] = copie.Fichier, ["octets"] = copie.Octets, ["copie_du"] = copie.CopieDuUtc, ["sha256"] = copie.Sha256,
                ["factures"] = lecture.Factures, ["lignes"] = lecture.Lignes, ["nouvelles"] = lecture.Nouvelles, ["modifiees"] = lecture.Modifiees,
                ["ignorees"] = lecture.Ignorees, ["doublons"] = copie.Doublons + Math.Max(0, lecture.Ignorees - copie.Ignorees)
            }, Permissions.ChifaImporter, fin.Token);
        return lecture;
    }

    public async Task<(Page<FactureChifaOfficine> Page, SyntheseChifaOfficine Synthese)> ListerAsync(FiltreFacturesChifaOfficine filtre, DemandePage page,
        long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "voir les factures CHIFA non traitées", ct);
        var q = string.IsNullOrWhiteSpace(filtre.Recherche) ? null : filtre.Recherche.Trim()[..Math.Min(filtre.Recherche.Trim().Length, 60)];
        var f = filtre with { Recherche = q, Mois = FiltreFacturesChifaOfficine.LireMois(filtre.Mois), Etat = FiltreFacturesChifaOfficine.LireEtat(filtre.Etat) };
        return (await factures.ListerAsync(f, page, ct), await factures.SyntheseAsync(f.Mois, ct));
    }

    public async Task<(FactureChifaOfficine Facture, IReadOnlyList<LigneFactureChifaOfficine> Lignes)> DetailAsync(string? numero, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "voir une facture CHIFA", ct);
        var n = RegleFacturesChifaOfficine.Numero(numero);
        var f = await factures.LireAsync(n, ct) ?? throw new RegleMetierException("Facture CHIFA introuvable : relisez la copie de STOCK.mdb.", "facture");
        return (f, await factures.LignesAsync(n, ct));
    }

    public async Task ExclureAsync(string? numero, string? motifCode, string? texte, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ChifaExclure, "exclure une facture CHIFA du traitement", ct);
        var n = RegleFacturesChifaOfficine.Numero(numero);
        var f = await factures.LireAsync(n, ct) ?? throw new RegleMetierException("Facture CHIFA introuvable : relisez la copie de STOCK.mdb.", "facture");
        RegleFacturesChifaOfficine.VerifierExclusion(f);
        string code, libelle;
        string? precision;
        if (motifs is not null)
            (code, libelle, precision) = await new MotifsActifs(motifs).ChoisirAsync(RegleMotifs.ChifaExclusion, motifCode, texte, "de l’exclusion", ct);
        else
        {
            // Liste non branchée (tests) : code exigé, « Autre » avec texte
            if (string.IsNullOrWhiteSpace(motifCode)) throw new RegleMetierException("Choisissez le motif de l’exclusion.", "motif");
            code = motifCode.Trim();
            precision = code == RegleMotifs.Autre && !string.IsNullOrWhiteSpace(texte) ? texte.Trim() : null;
            if (code == RegleMotifs.Autre && precision is null) throw new RegleMetierException("Motif « Autre » : précisez le motif.", "motif_texte");
            libelle = precision is null ? code : $"Autre : {precision}";
        }
        if (!await factures.ExclureAsync(n, code, precision, utilisateurId, ct))
            throw new RegleMetierException("Cette facture vient d’être exclue ou rapprochée d’une vente : rechargez la liste.", "facture");
        await journal.EcrireAsync(utilisateurId, ActionExclure, "chifa_officine_facture", null,
            new Dictionary<string, object?>
            {
                ["facture_chifa"] = n, ["motif"] = libelle, ["motif_code"] = code, ["date_facture"] = f.DateFacture.ToString("yyyy-MM-dd"),
                ["caisse"] = f.Caisse, ["total_organisme"] = f.TotalOrganisme
            }, Permissions.ChifaExclure, ct);
    }

    public async Task RetablirAsync(string? numero, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ChifaExclure, "rétablir une facture CHIFA exclue", ct);
        var n = RegleFacturesChifaOfficine.Numero(numero);
        var f = await factures.LireAsync(n, ct) ?? throw new RegleMetierException("Facture CHIFA introuvable.", "facture");
        if (f.ExclueLe is null) throw new RegleMetierException("Cette facture n’est pas exclue du traitement.", "facture");
        if (!await factures.RetablirAsync(n, ct)) throw new RegleMetierException("Cette facture vient d’être rétablie.", "facture");
        await journal.EcrireAsync(utilisateurId, ActionRetablir, "chifa_officine_facture", null,
            new Dictionary<string, object?>
            {
                ["facture_chifa"] = n, ["motif"] = f.Exclusion, ["exclue_le"] = f.ExclueLe, ["exclue_par"] = f.ExcluePar
            }, Permissions.ChifaExclure, ct);
    }
}
