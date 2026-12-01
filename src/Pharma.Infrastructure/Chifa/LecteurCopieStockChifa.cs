using System.Data;
using System.Data.OleDb;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Pharma.Application.Chifa;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Chifa;

/// <summary>
/// Lecture d'une COPIE de STOCK.mdb (base Access de CHIFA-Officine), réglée sur le serveur (Chifa:CopieStock) : le fichier réglé est d'abord
/// recopié dans un dossier temporaire privé (lecture partagée, aucun verrou posé sur le fichier réglé), puis cette copie privée est ouverte
/// en lecture seule par le fournisseur ACE.OLEDB.16.0 (Mode=Read) et supprimée après la lecture. Aucune écriture dans une base de
/// CHIFA-Officine, jamais. Les colonnes attendues sont vérifiées avant toute lecture (une autre version de CHIFA-Officine est refusée avec la
/// colonne manquante). Facture ignorée : n° qui n'a pas 8 chiffres, date de facture absente, code CNAS d'une ligne qui n'est pas en chiffres.
/// </summary>
public sealed class LecteurCopieStockChifa(string? chemin, ILogger<LecteurCopieStockChifa> logger) : ILecteurCopieStockChifa
{
    /// <summary>Fournisseur exigé (Microsoft Access Database Engine 2016, 64 bits).</summary>
    public const string Fournisseur = "Microsoft.ACE.OLEDB.16.0";

    /// <summary>Taille maximale d'une base Access (2 Go) : au-delà, le fichier n'est pas une copie de STOCK.mdb.</summary>
    public const long OctetsMax = 2L * 1024 * 1024 * 1024;

    /// <summary>Colonnes lues, par table (vérifiées avant la lecture).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ColonnesAttendues = new Dictionary<string, string[]>
    {
        ["facture"] = ["num_fact", "num_bord", "date_fact", "date_soin", "maj_fae", "mont_maj", "mont_as", "mont_ps", "mont_fact", "total_mont_ps", "type_maj", "caisse"],
        ["detail_facture"] = ["num_fact", "num_enreg", "prix", "duree_trait", "quantite", "mont", "mont_as", "mont_ps"],
        ["bordereau"] = ["num_bord", "etat"]
    };

    public string? Chemin => string.IsNullOrWhiteSpace(chemin) ? null : chemin.Trim();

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

        var dossier = Path.Combine(Path.GetTempPath(), "tracodex-chifa-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dossier);
        var prive = Path.Combine(dossier, "copie.mdb");
        try
        {
            await using (var src = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, useAsync: true))
            await using (var dst = new FileStream(prive, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                await src.CopyToAsync(dst, ct);
            string sha;
            await using (var f = new FileStream(prive, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true))
                sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct));
            var (factures, ignorees) = await Task.Run(() => LireFichier(prive), ct);
            logger.LogInformation("Copie de STOCK.mdb lue : {Factures} factures, {Ignorees} ignorées", factures.Count, ignorees);
            return new CopieStockLue(source.Name, source.Length, source.LastWriteTimeUtc, sha, factures, ignorees);
        }
        catch (IOException e)
        {
            throw new RegleMetierException($"Copie de STOCK.mdb illisible ({source.Name}) : {e.Message}", "copie");
        }
        catch (UnauthorizedAccessException)
        {
            throw new RegleMetierException($"Accès refusé à la copie de STOCK.mdb ({source.Name}) : droits du compte du service à vérifier.", "copie");
        }
        finally
        {
            try { Directory.Delete(dossier, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Copie privée de STOCK.mdb non supprimée : {Dossier} ({Type})", dossier, e.GetType().Name);
            }
        }
    }

    /// <summary>Lit un fichier .mdb en lecture seule (fournisseur ACE, Mode=Read). Public pour les tests (fichier fabriqué).</summary>
    public static (IReadOnlyList<FactureSignee> Factures, int Ignorees) LireFichier(string fichier)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Fournisseur Access disponible seulement sous Windows.");
        var b = new OleDbConnectionStringBuilder { Provider = Fournisseur, DataSource = fichier };
        b["Mode"] = "Read";
        using var cx = new OleDbConnection(b.ConnectionString);
        try { cx.Open(); }
        catch (Exception e) when (e is InvalidOperationException or OleDbException)
        {
            throw new RegleMetierException($"Ouverture de STOCK.mdb impossible : fournisseur {Fournisseur} absent du serveur ou fichier abîmé ({e.Message}).", "copie");
        }
        VerifierStructure(cx);

        var etats = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var cmd = new OleDbCommand("SELECT num_bord, etat FROM bordereau", cx))
        using (var r = cmd.ExecuteReader()!)
            while (r.Read())
                if (Texte(r, 0) is { } nb && Texte(r, 1) is { } etat && !etats.ContainsKey(nb)) etats[nb] = etat;

        var lignes = new Dictionary<string, List<LigneFactureSignee>>(StringComparer.Ordinal);
        var codesInvalides = new HashSet<string>(StringComparer.Ordinal);
        using (var cmd = new OleDbCommand("SELECT num_fact, num_enreg, prix, duree_trait, quantite, mont, mont_as, mont_ps FROM detail_facture", cx))
        using (var r = cmd.ExecuteReader()!)
            while (r.Read())
            {
                if (Texte(r, 0) is not { } nf) continue;
                var code = Texte(r, 1);
                if (code is null || code.Length > 10 || !code.All(char.IsAsciiDigit)) { codesInvalides.Add(nf); continue; }
                if (!lignes.TryGetValue(nf, out var l)) lignes[nf] = l = [];
                l.Add(new LigneFactureSignee(code, Montant(r, 2), (int)Entier(r, 4).GetValueOrDefault(), Entier(r, 3) is { } d ? (int)d : null,
                    Montant(r, 5), Montant(r, 6), Montant(r, 7)));
            }

        var factures = new List<FactureSignee>();
        var ignorees = 0;
        using (var cmd = new OleDbCommand("""
            SELECT num_fact, num_bord, date_fact, date_soin, maj_fae, mont_maj, mont_as, mont_ps, mont_fact, total_mont_ps, type_maj, caisse FROM facture
            """, cx))
        using (var r = cmd.ExecuteReader()!)
            while (r.Read())
            {
                var numero = Texte(r, 0);
                var date = Date(r, 2);
                if (numero is null || numero.Length != 8 || !numero.All(char.IsAsciiDigit) || date is null || codesInvalides.Contains(numero))
                {
                    ignorees++;
                    continue;
                }
                var bord = Texte(r, 1);
                // Ordre des lignes stable (aucun n° de ligne dans la base) : code CNAS, prix, quantité
                var ls = lignes.TryGetValue(numero, out var l)
                    ? l.OrderBy(x => x.CodeCnas, StringComparer.Ordinal).ThenBy(x => x.Prix).ThenBy(x => x.Quantite).ToList()
                    : [];
                factures.Add(new FactureSignee(numero, date.Value, Date(r, 3), bord, bord is not null && etats.TryGetValue(bord, out var e) ? e : null,
                    Texte(r, 11)?.ToUpperInvariant(), Montant(r, 8), Montant(r, 6), Montant(r, 7), Texte(r, 10), Montant(r, 5), Montant(r, 4),
                    Montant(r, 9), ls));
            }
        return (factures, ignorees);
    }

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

    private static decimal Montant(IDataRecord r, int i) => r.IsDBNull(i) ? 0m : Math.Round(Convert.ToDecimal(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture), 2);

    private static long? Entier(IDataRecord r, int i) => r.IsDBNull(i) ? null : Convert.ToInt64(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture);

    private static DateOnly? Date(IDataRecord r, int i) => r.IsDBNull(i) ? null : DateOnly.FromDateTime(Convert.ToDateTime(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture));
}
