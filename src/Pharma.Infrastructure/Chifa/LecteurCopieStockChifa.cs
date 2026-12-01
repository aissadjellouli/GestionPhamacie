using System.Data;
using System.Data.OleDb;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Pharma.Application.Chifa;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Chifa;

/// <summary>
/// Lecture d'une COPIE de STOCK.mdb (base Access de CHIFA-Officine), réglée sur le serveur (Chifa:CopieStock) : le fichier réglé est d'abord
/// recopié dans un dossier temporaire privé (lecture partagée, aucun verrou posé sur le fichier réglé), puis cette copie privée est ouverte
/// en lecture seule par le fournisseur ACE.OLEDB.16.0 (Mode=Read, sans réserve de connexions) et supprimée après la lecture (plusieurs essais ;
/// les dossiers privés restés d'une lecture précédente de plus d'une heure sont purgés à la première lecture). Aucune écriture dans une base de
/// CHIFA-Officine, jamais. Les colonnes attendues sont vérifiées avant toute lecture (une autre version de CHIFA-Officine est refusée avec la
/// colonne manquante). Facture ignorée : n° qui n'a pas 8 chiffres, date de facture absente ou qui n'est pas une date native, code CNAS d'une ligne qui n'est pas en
/// chiffres, valeur illisible ou hors bornes (montant, quantité, durée, date), n° déjà lu (doublon : une seule occurrence gardée).
/// </summary>
public sealed class LecteurCopieStockChifa(string? chemin, ILogger<LecteurCopieStockChifa> logger, string? racineTemporaire = null) : ILecteurCopieStockChifa
{
    /// <summary>Fournisseur exigé (Microsoft Access Database Engine 2016, 64 bits).</summary>
    public const string Fournisseur = "Microsoft.ACE.OLEDB.16.0";

    /// <summary>Taille maximale d'une base Access (2 Go) : au-delà, le fichier n'est pas une copie de STOCK.mdb.</summary>
    public const long OctetsMax = 2L * 1024 * 1024 * 1024;

    /// <summary>Préfixe des dossiers privés de lecture, dans le dossier temporaire du serveur.</summary>
    public const string PrefixeTemporaire = "tracodex-chifa-";

    /// <summary>Âge à partir duquel un dossier privé resté d'une lecture précédente est purgé (une lecture en cours n'est jamais touchée).</summary>
    public static readonly TimeSpan AgePurge = TimeSpan.FromHours(1);

    /// <summary>Montant maximal accepté (colonnes numeric(12,2) de la base) : au-delà, la facture est ignorée.</summary>
    public const decimal MontantMax = 9_999_999_999.99m;

    /// <summary>Colonnes lues, par table (vérifiées avant la lecture).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ColonnesAttendues = new Dictionary<string, string[]>
    {
        ["facture"] = ["num_fact", "num_bord", "date_fact", "date_soin", "maj_fae", "mont_maj", "mont_as", "mont_ps", "mont_fact", "total_mont_ps", "type_maj", "caisse"],
        ["detail_facture"] = ["num_fact", "num_enreg", "prix", "duree_trait", "quantite", "mont", "mont_as", "mont_ps"],
        ["bordereau"] = ["num_bord", "etat"]
    };

    private int purgeFaite;

    public string? Chemin => string.IsNullOrWhiteSpace(chemin) ? null : chemin.Trim();

    private string Racine => string.IsNullOrWhiteSpace(racineTemporaire) ? Path.GetTempPath() : racineTemporaire;

    public async Task<CopieStockLue> LireAsync(CancellationToken ct = default)
    {
        var reglee = Chemin ?? throw new RegleMetierException("Copie de STOCK.mdb non réglée sur le serveur (réglage Chifa:CopieStock).", "copie");
        if (!OperatingSystem.IsWindows())
            throw new RegleMetierException("La lecture de STOCK.mdb n’est possible que sur un serveur Windows (fournisseur Access).", "copie");
        var source = new FileInfo(reglee);
        if (!source.Exists)
            throw new RegleMetierException($"Copie de STOCK.mdb introuvable ({source.Name}) : vérifiez que la copie a bien été faite.", "copie");
        if (source.Length == 0 || source.Length > OctetsMax)
            throw new RegleMetierException($"Le fichier {source.Name} n’est pas une copie de STOCK.mdb ({source.Length} octets).", "copie");

        if (Interlocked.Exchange(ref purgeFaite, 1) == 0) PurgerRestants();

        var dossier = Path.Combine(Racine, PrefixeTemporaire + Guid.NewGuid().ToString("N"));
        try { Directory.CreateDirectory(dossier); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogError(e, "Dossier temporaire de lecture de STOCK.mdb non créé");
            throw new RegleMetierException("Dossier temporaire du serveur inaccessible : droits du compte du service ou place disque à vérifier.", "copie");
        }
        var prive = Path.Combine(dossier, "copie.mdb");
        try
        {
            await using (var src = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, useAsync: true))
            await using (var dst = new FileStream(prive, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                await src.CopyToAsync(dst, ct);
            string sha;
            await using (var f = new FileStream(prive, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true))
                sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct));
            var (factures, ignorees, doublons) = await Task.Run(() => LireFichier(prive, logger), ct);
            logger.LogInformation("Copie de STOCK.mdb lue : {Factures} factures, {Ignorees} ignorées dont {Doublons} doublons", factures.Count, ignorees, doublons);
            return new CopieStockLue(source.Name, source.Length, source.LastWriteTimeUtc, sha, factures, ignorees, doublons);
        }
        catch (IOException e)
        {
            // Le message de l'exception peut contenir un chemin du serveur : journalisé ici, jamais renvoyé au poste
            logger.LogWarning(e, "Copie de STOCK.mdb illisible");
            throw new RegleMetierException($"Copie de STOCK.mdb illisible ({source.Name}) : fichier en cours d’écriture ou disque indisponible, réessayez.", "copie");
        }
        catch (UnauthorizedAccessException)
        {
            throw new RegleMetierException($"Accès refusé à la copie de STOCK.mdb ({source.Name}) : droits du compte du service à vérifier.", "copie");
        }
        finally
        {
            if (OperatingSystem.IsWindows()) OleDbConnection.ReleaseObjectPool();
            await SupprimerAsync(dossier);
        }
    }

    /// <summary>Supprime le dossier privé, en plusieurs essais (le fournisseur Access peut libérer le fichier avec un léger retard).</summary>
    private async Task SupprimerAsync(string dossier)
    {
        for (var essai = 1; ; essai++)
        {
            try
            {
                if (Directory.Exists(dossier)) Directory.Delete(dossier, recursive: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (essai >= 5)
                {
                    logger.LogWarning("Copie privée de STOCK.mdb non supprimée après {Essais} essais : {Dossier} ({Type}), purgée à un prochain démarrage",
                        essai, dossier, e.GetType().Name);
                    return;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(200 * essai), CancellationToken.None);
            }
        }
    }

    /// <summary>Purge les dossiers privés restés d'une lecture précédente (plus d'une heure) ; journalisé.</summary>
    private void PurgerRestants()
    {
        string[] restants;
        try { restants = Directory.GetDirectories(Racine, PrefixeTemporaire + "*"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Purge des copies privées de STOCK.mdb impossible ({Type})", e.GetType().Name);
            return;
        }
        int purges = 0, gardes = 0;
        foreach (var d in restants)
        {
            try
            {
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d) < AgePurge) { gardes++; continue; }
                Directory.Delete(d, recursive: true);
                purges++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Copie privée de STOCK.mdb restante non purgée : {Dossier} ({Type})", d, e.GetType().Name);
            }
        }
        if (purges > 0 || gardes > 0)
            logger.LogInformation("Copies privées de STOCK.mdb restantes : {Purges} purgées, {Gardes} récentes gardées", purges, gardes);
    }

    /// <summary>
    /// Lit un fichier .mdb en lecture seule (fournisseur ACE, Mode=Read, sans réserve de connexions). Public pour les tests (fichier fabriqué).
    /// Ignorees comprend les Doublons.
    /// </summary>
    public static (IReadOnlyList<FactureSignee> Factures, int Ignorees, int Doublons) LireFichier(string fichier, ILogger? logger = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Fournisseur Access disponible seulement sous Windows.");
        var b = new OleDbConnectionStringBuilder { Provider = Fournisseur, DataSource = fichier };
        b["Mode"] = "Read";
        b["OLE DB Services"] = -4;   // pas de réserve de connexions : le fichier est libéré à la fermeture
        using var cx = new OleDbConnection(b.ConnectionString);
        try { cx.Open(); }
        catch (Exception e) when (e is InvalidOperationException or OleDbException)
        {
            logger?.LogWarning(e, "Ouverture de STOCK.mdb impossible");
            throw new RegleMetierException($"Ouverture de STOCK.mdb impossible : fournisseur {Fournisseur} absent du serveur ou fichier abîmé.", "copie");
        }
        try
        {
            return Lire(cx, logger);
        }
        catch (OleDbException e)
        {
            logger?.LogWarning(e, "Lecture de STOCK.mdb impossible");
            throw new RegleMetierException("Lecture de STOCK.mdb impossible : fichier abîmé ou table illisible. Refaites la copie, puis relisez.", "copie");
        }
    }

    // Appelée seulement après la garde OperatingSystem.IsWindows() de LireFichier (fournisseur Access, Windows uniquement)
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static (IReadOnlyList<FactureSignee> Factures, int Ignorees, int Doublons) Lire(OleDbConnection cx, ILogger? logger)
    {
        VerifierStructure(cx);

        var etats = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var cmd = new OleDbCommand("SELECT num_bord, etat FROM bordereau", cx))
        using (var r = cmd.ExecuteReader()!)
            while (r.Read())
                if (Texte(r, 0) is { } nb && Texte(r, 1) is { } etat && !etats.ContainsKey(nb)) etats[nb] = etat;

        var lignes = new Dictionary<string, List<LigneFactureSignee>>(StringComparer.Ordinal);
        var invalides = new HashSet<string>(StringComparer.Ordinal);
        using (var cmd = new OleDbCommand("SELECT num_fact, num_enreg, prix, duree_trait, quantite, mont, mont_as, mont_ps FROM detail_facture", cx))
        using (var r = cmd.ExecuteReader()!)
            while (r.Read())
            {
                string? nf = null;
                try
                {
                    if ((nf = Texte(r, 0)) is null) continue;
                    var code = Texte(r, 1);
                    if (code is null || code.Length > 10 || !code.All(char.IsAsciiDigit)) { invalides.Add(nf); continue; }
                    var ligne = new LigneFactureSignee(code, Montant(r, 2), EntierBorne(Entier(r, 4)) ?? 0, EntierBorne(Entier(r, 3)),
                        Montant(r, 5), Montant(r, 6), Montant(r, 7));
                    if (!lignes.TryGetValue(nf, out var l)) lignes[nf] = l = [];
                    l.Add(ligne);
                }
                catch (Exception e) when (EstConversion(e))
                {
                    // Ligne illisible : toute la facture est ignorée (jamais une facture incomplète)
                    if (nf is not null) invalides.Add(nf);
                }
            }

        var lues = new List<FactureSignee>();
        var ignorees = 0;
        using (var cmd = new OleDbCommand("""
            SELECT num_fact, num_bord, date_fact, date_soin, maj_fae, mont_maj, mont_as, mont_ps, mont_fact, total_mont_ps, type_maj, caisse FROM facture
            """, cx))
        using (var r = cmd.ExecuteReader()!)
            while (r.Read())
            {
                try
                {
                    var numero = Texte(r, 0);
                    var date = Date(r, 2);
                    if (numero is null || numero.Length != 8 || !numero.All(char.IsAsciiDigit) || date is null || invalides.Contains(numero))
                    {
                        ignorees++;
                        continue;
                    }
                    var bord = Texte(r, 1);
                    lues.Add(new FactureSignee(numero, date.Value, Date(r, 3), bord, bord is not null && etats.TryGetValue(bord, out var e) ? e : null,
                        Texte(r, 11)?.ToUpperInvariant(), Montant(r, 8), Montant(r, 6), Montant(r, 7), Texte(r, 10), Montant(r, 5), Montant(r, 4),
                        Montant(r, 9), lignes.TryGetValue(numero, out var l) ? OrdonnerLignes(l) : []));
                }
                catch (Exception e) when (EstConversion(e))
                {
                    ignorees++;
                }
            }

        // Doublons (même n° plusieurs fois) : une seule occurrence gardée, choisie sans dépendre de l'ordre de la copie (plus petite empreinte)
        var factures = new List<FactureSignee>(lues.Count);
        var numerosDoublons = new List<string>();
        foreach (var g in lues.GroupBy(f => f.Numero, StringComparer.Ordinal))
        {
            var occurrences = g.ToList();
            if (occurrences.Count > 1)
            {
                numerosDoublons.Add(g.Key);
                factures.Add(occurrences.MinBy(f => f.Empreinte(), StringComparer.Ordinal)!);
            }
            else factures.Add(occurrences[0]);
        }
        var doublons = lues.Count - factures.Count;
        if (doublons > 0)
            logger?.LogWarning("Copie de STOCK.mdb : {Doublons} doublons de n° de facture ignorés ({Numeros})", doublons,
                string.Join(", ", numerosDoublons.Take(10)) + (numerosDoublons.Count > 10 ? ", …" : ""));
        return (factures, ignorees + doublons, doublons);
    }

    /// <summary>Ordre des lignes stable (aucun n° de ligne dans la base) : sur toutes les colonnes, pour une empreinte stable.</summary>
    public static IReadOnlyList<LigneFactureSignee> OrdonnerLignes(IEnumerable<LigneFactureSignee> lignes) =>
        lignes.OrderBy(x => x.CodeCnas, StringComparer.Ordinal).ThenBy(x => x.Prix).ThenBy(x => x.Quantite).ThenBy(x => x.DureeJours ?? -1)
              .ThenBy(x => x.Montant).ThenBy(x => x.PartAssure).ThenBy(x => x.PartOrganisme).ToList();

    /// <summary>Entier de la copie ramené à un int : hors bornes (négatif ou trop grand) ⇒ OverflowException (facture ignorée).</summary>
    public static int? EntierBorne(long? valeur) => valeur switch
    {
        null => null,
        < 0 or > int.MaxValue => throw new OverflowException("Entier hors bornes."),
        { } v => (int)v
    };

    /// <summary>
    /// Date de la copie : type date natif seulement (date_fact et date_soin sont des colonnes Date dans STOCK.mdb, vérifié sur une vraie copie
    /// le 2026-12-01) ; un texte ou tout autre type n'est jamais analysé ⇒ FormatException (facture ignorée et comptée).
    /// </summary>
    public static DateOnly DateDe(object valeur) => valeur switch
    {
        DateTime d => DateOnly.FromDateTime(d),
        _ => throw new FormatException("Date illisible (attendu : une date native).")
    };

    private static bool EstConversion(Exception e) => e is FormatException or InvalidCastException or OverflowException or ArgumentException;

    private static void VerifierStructure(OleDbConnection cx)
    {
        if (!OperatingSystem.IsWindows()) return;
        var colonnes = cx.GetSchema("Columns");
        var presentes = colonnes.Rows.Cast<DataRow>()
            .Select(x => ($"{x["TABLE_NAME"]}".ToLowerInvariant(), $"{x["COLUMN_NAME"]}".ToLowerInvariant()))
            .ToHashSet();
        foreach (var (table, cols) in ColonnesAttendues)
            foreach (var c in cols)
                if (!presentes.Contains((table, c)))
                    throw new RegleMetierException(
                        $"Structure de STOCK.mdb inattendue (autre version de CHIFA-Officine ?) : colonne {table}.{c} absente. Rien n’a été lu.", "copie");
    }

    private static string? Texte(IDataRecord r, int i) => r.IsDBNull(i) ? null : r.GetValue(i)?.ToString()?.Trim() is { Length: > 0 } t ? t : null;

    private static decimal Montant(IDataRecord r, int i)
    {
        if (r.IsDBNull(i)) return 0m;
        var m = Math.Round(Convert.ToDecimal(r.GetValue(i), CultureInfo.InvariantCulture), 2);
        return Math.Abs(m) > MontantMax ? throw new OverflowException("Montant hors bornes.") : m;
    }

    private static long? Entier(IDataRecord r, int i) => r.IsDBNull(i) ? null : Convert.ToInt64(r.GetValue(i), CultureInfo.InvariantCulture);

    private static DateOnly? Date(IDataRecord r, int i) => r.IsDBNull(i) ? null : DateDe(r.GetValue(i));
}
