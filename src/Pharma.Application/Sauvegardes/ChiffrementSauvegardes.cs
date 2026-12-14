using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pharma.Domain.Commun;

namespace Pharma.Application.Sauvegardes;

// ---- Chiffrement des sauvegardes (« go chiffrement sauvegardes » du titulaire, 2026-12-12) ----------------------------------------
// Chiffrement ASYMÉTRIQUE : le serveur de l'officine ne garde que la clé PUBLIQUE (table cle_sauvegarde, script 251) ; la clé privée
// de restauration n'existe que dans le fichier de clé du titulaire, chiffrée par son mot de passe ET, à part, par son code de secours.
// Primitives .NET standard uniquement : RSA-3072 OAEP-SHA256 (enveloppe de la clé de fichier), AES-256-GCM (données, en blocs
// authentifiés), PBKDF2-SHA256 600 000 itérations (comme l'export de la clé de scellement, CoffreCle). Aucune cryptographie maison :
// seul le découpage en blocs (nonce = numéro du bloc + marque du dernier bloc, en-tête en données associées) est propre au format.

/// <summary>
/// Fichier de sauvegarde chiffré (base ou document de la GED) : « PHOSAV01 » | SHA-256 de la clé publique (32) | longueur de la clé
/// enveloppée (2, gros-boutiste) | clé de fichier AES-256 aléatoire enveloppée par RSA-OAEP-SHA256 | taille des blocs (4) ; puis les
/// blocs : chiffré AES-256-GCM + étiquette (16). Nonce d'un bloc : octet 0 = 1 pour le dernier bloc, octets 4 à 11 = numéro du bloc ;
/// l'en-tête entier est la donnée associée de chaque bloc. Un bloc retiré, déplacé, tronqué ou modifié, un en-tête changé : refusé.
/// La clé de fichier est tirée au sort pour chaque fichier (jamais réutilisée) : le nonce par numéro de bloc ne se répète jamais.
/// </summary>
public static class ChiffrementSauvegarde
{
    /// <summary>Extension ajoutée au nom d'un fichier chiffré (pharmacie_….dump.pochif, document.pdf.pochif).</summary>
    public const string Extension = ".pochif";
    public const int TailleBlocParDefaut = 1 << 20;
    private const int TailleBlocMin = 4096, TailleBlocMax = 16 << 20;
    private const int TailleEtiquette = 16, TailleCleFichier = 32, TailleEmpreinte = 32, TailleNonce = 12;
    private static readonly byte[] Magique = "PHOSAV01"u8.ToArray();

    public const string RefusFormat = "Ce fichier n’est pas une sauvegarde chiffrée Tracodex Officine.";
    public const string RefusAlteree =
        "Sauvegarde altérée ou incomplète : le contrôle d’intégrité a échoué. Rien n’a été restauré ; prenez une sauvegarde plus ancienne.";

    public static bool EstChiffre(string fichier) => fichier.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Nom du fichier en clair (sans l'extension .pochif).</summary>
    public static string NomEnClair(string fichier) => EstChiffre(fichier) ? fichier[..^Extension.Length] : fichier;

    /// <summary>Vrai si le fichier commence par l'en-tête d'un fichier chiffré.</summary>
    public static bool CommenceParEnTete(string fichier)
    {
        try
        {
            using var f = File.OpenRead(fichier);
            Span<byte> debut = stackalloc byte[8];
            return f.ReadAtLeast(debut, 8, throwOnEndOfStream: false) == 8 && debut.SequenceEqual(Magique);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Chiffre le flux pour la clé publique (SubjectPublicKeyInfo DER).</summary>
    public static void Chiffrer(Stream source, Stream destination, byte[] clePublique, int tailleBloc = TailleBlocParDefaut)
    {
        if (tailleBloc is < TailleBlocMin or > TailleBlocMax) throw new ArgumentOutOfRangeException(nameof(tailleBloc));
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(clePublique, out _);
        if (rsa.KeySize < 3072) throw new CryptographicException("Clé publique trop courte (RSA 3072 bits au moins).");
        var cle = RandomNumberGenerator.GetBytes(TailleCleFichier);
        try
        {
            var enveloppee = rsa.Encrypt(cle, RSAEncryptionPadding.OaepSHA256);
            var entete = new byte[Magique.Length + TailleEmpreinte + 2 + enveloppee.Length + 4];
            Magique.CopyTo(entete, 0);
            SHA256.HashData(clePublique).CopyTo(entete, Magique.Length);
            BinaryPrimitives.WriteUInt16BigEndian(entete.AsSpan(Magique.Length + TailleEmpreinte, 2), (ushort)enveloppee.Length);
            enveloppee.CopyTo(entete, Magique.Length + TailleEmpreinte + 2);
            BinaryPrimitives.WriteInt32BigEndian(entete.AsSpan(entete.Length - 4, 4), tailleBloc);
            destination.Write(entete);

            using var aes = new AesGcm(cle, TailleEtiquette);
            var (clair, suivant, chiffre) = (new byte[tailleBloc], new byte[tailleBloc], new byte[tailleBloc]);
            Span<byte> etiquette = stackalloc byte[TailleEtiquette], nonce = stackalloc byte[TailleNonce];
            var n = source.ReadAtLeast(clair, tailleBloc, throwOnEndOfStream: false);
            for (long index = 0; ; index++)
            {
                // Lecture du bloc suivant : un bloc est le dernier si rien ne le suit (bloc vide si le flux est vide)
                var m = n == tailleBloc ? source.ReadAtLeast(suivant, tailleBloc, throwOnEndOfStream: false) : 0;
                var dernier = m == 0;
                Nonce(nonce, index, dernier);
                aes.Encrypt(nonce, clair.AsSpan(0, n), chiffre.AsSpan(0, n), etiquette, entete);
                destination.Write(chiffre, 0, n);
                destination.Write(etiquette);
                if (dernier) break;
                (clair, suivant) = (suivant, clair);
                n = m;
            }
            CryptographicOperations.ZeroMemory(clair);
            CryptographicOperations.ZeroMemory(suivant);
        }
        finally { CryptographicOperations.ZeroMemory(cle); }
    }

    /// <summary>Empreinte (SHA-256 hexadécimal) de la clé publique pour laquelle le fichier a été chiffré ; RegleMetierException sinon.</summary>
    public static string EmpreinteDuFichier(string fichier)
    {
        using var f = File.OpenRead(fichier);
        return Convert.ToHexStringLower(LireEnTete(f).Empreinte);
    }

    /// <summary>
    /// Déchiffre en vérifiant chaque bloc. Clé privée d'une autre clé, fichier altéré, tronqué ou allongé : RegleMetierException. Le
    /// destinataire doit écrire dans un fichier temporaire et ne s'en servir qu'au retour SANS exception (contrôle complet).
    /// </summary>
    public static void Dechiffrer(Stream source, Stream destination, RSA clePrivee)
    {
        var e = LireEnTete(source);
        var empreinteCle = SHA256.HashData(clePrivee.ExportSubjectPublicKeyInfo());
        if (!CryptographicOperations.FixedTimeEquals(empreinteCle, e.Empreinte))
            throw new RegleMetierException($"Cette sauvegarde a été chiffrée avec une autre clé de restauration (empreinte {CleRestauration.EmpreinteCourte(Convert.ToHexStringLower(e.Empreinte))}) : "
                + "utilisez le fichier de clé de cette époque.");
        byte[] cle;
        try { cle = clePrivee.Decrypt(e.Enveloppee, RSAEncryptionPadding.OaepSHA256); }
        catch (CryptographicException) { throw new RegleMetierException(RefusAlteree); }
        try
        {
            if (cle.Length != TailleCleFichier) throw new RegleMetierException(RefusAlteree);
            using var aes = new AesGcm(cle, TailleEtiquette);
            var tailleLue = e.TailleBloc + TailleEtiquette;
            var (bloc, suivant, clair) = (new byte[tailleLue], new byte[tailleLue], new byte[e.TailleBloc]);
            Span<byte> nonce = stackalloc byte[TailleNonce];
            var n = source.ReadAtLeast(bloc, tailleLue, throwOnEndOfStream: false);
            for (long index = 0; ; index++)
            {
                var m = n == tailleLue ? source.ReadAtLeast(suivant, tailleLue, throwOnEndOfStream: false) : 0;
                var dernier = m == 0;
                if (n < TailleEtiquette || (!dernier && n != tailleLue)) throw new RegleMetierException(RefusAlteree);
                var longueur = n - TailleEtiquette;
                Nonce(nonce, index, dernier);
                try { aes.Decrypt(nonce, bloc.AsSpan(0, longueur), bloc.AsSpan(longueur, TailleEtiquette), clair.AsSpan(0, longueur), e.Octets); }
                catch (AuthenticationTagMismatchException) { throw new RegleMetierException(RefusAlteree); }
                destination.Write(clair, 0, longueur);
                if (dernier) break;
                (bloc, suivant) = (suivant, bloc);
                n = m;
            }
            CryptographicOperations.ZeroMemory(clair);
        }
        finally { CryptographicOperations.ZeroMemory(cle); }
    }

    /// <summary>Chiffre un fichier : écrit « destination.partiel » puis le renomme (le fichier n'apparaît qu'une fois complet).</summary>
    public static long ChiffrerFichier(string source, string destination, byte[] clePublique)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        var temporaire = destination + ".partiel";
        try
        {
            using (var entree = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            using (var sortie = new FileStream(temporaire, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                Chiffrer(entree, sortie, clePublique);
            File.Move(temporaire, destination, overwrite: true);
            return new FileInfo(destination).Length;
        }
        catch
        {
            try { File.Delete(temporaire); } catch (IOException) { }
            throw;
        }
    }

    /// <summary>
    /// Déchiffre un fichier en entier dans « destination.partiel », renommé seulement si TOUT le fichier a passé le contrôle d'intégrité ;
    /// sinon le fichier partiel est supprimé et RegleMetierException est levée.
    /// </summary>
    public static void DechiffrerFichier(string source, string destination, RSA clePrivee)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        var temporaire = destination + ".partiel";
        try
        {
            using (var entree = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            using (var sortie = new FileStream(temporaire, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                Dechiffrer(entree, sortie, clePrivee);
            File.Move(temporaire, destination, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporaire); } catch (IOException) { }
            throw;
        }
    }

    private static void Nonce(Span<byte> nonce, long index, bool dernier)
    {
        nonce.Clear();
        nonce[0] = dernier ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt64BigEndian(nonce[4..], index);
    }

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    private sealed record EnTeteFichier(byte[] Octets, byte[] Empreinte, byte[] Enveloppee, int TailleBloc);

    private static EnTeteFichier LireEnTete(Stream source)
    {
        var debut = new byte[Magique.Length + TailleEmpreinte + 2];
        if (source.ReadAtLeast(debut, debut.Length, throwOnEndOfStream: false) != debut.Length || !debut.AsSpan(0, Magique.Length).SequenceEqual(Magique))
            throw new RegleMetierException(RefusFormat);
        var longueur = BinaryPrimitives.ReadUInt16BigEndian(debut.AsSpan(Magique.Length + TailleEmpreinte, 2));
        if (longueur is < 256 or > 1024) throw new RegleMetierException(RefusAlteree);
        var reste = new byte[longueur + 4];
        if (source.ReadAtLeast(reste, reste.Length, throwOnEndOfStream: false) != reste.Length) throw new RegleMetierException(RefusAlteree);
        var tailleBloc = BinaryPrimitives.ReadInt32BigEndian(reste.AsSpan(longueur, 4));
        if (tailleBloc is < TailleBlocMin or > TailleBlocMax) throw new RegleMetierException(RefusAlteree);
        return new EnTeteFichier([.. debut, .. reste], debut.AsSpan(Magique.Length, TailleEmpreinte).ToArray(), reste.AsSpan(0, longueur).ToArray(), tailleBloc);
    }
}

/// <summary>Clé de restauration créée : clé publique (gardée par le serveur), fichier de clé (clé USB), code de secours (feuille imprimée).</summary>
public sealed record CleRestaurationCreee(byte[] ClePublique, string Empreinte, byte[] FichierCle, string CodeSecours);

/// <summary>Clé privée ouverte et le secret qui l'a ouverte (« mot_de_passe » ou « code_secours »). À libérer après usage.</summary>
public sealed record CleRestaurationOuverte(RSA ClePrivee, string Empreinte, string SecretUtilise) : IDisposable
{
    public void Dispose() => ClePrivee.Dispose();
}

/// <summary>
/// Fichier de la clé de restauration (JSON, extension .porest) : clé publique, empreinte, et la clé privée (PKCS#8) chiffrée DEUX fois,
/// à part : par le mot de passe du titulaire et par le code de secours (PBKDF2-SHA256 puis AES-256-GCM ; donnée associée = format, type
/// d'enveloppe et empreinte). Le même fichier sert pour la clé USB et pour la copie gardée au serveur central (illisible sans l'un des
/// deux secrets). Mot de passe ET code de secours perdus : les sauvegardes chiffrées sont définitivement illisibles.
/// </summary>
public static class CleRestauration
{
    public const string Format = "tracodex-cle-restauration-sauvegardes-v1";
    public const string ExtensionFichier = ".porest";
    public const int TailleRsa = 3072;
    public const int IterationsParDefaut = 600_000;
    private const int IterationsMin = 100_000, IterationsMax = 10_000_000, TailleSel = 16, TailleNonce = 12, TailleEtiquette = 16;
    public const string MotDePasse = "mot_de_passe", CodeSecours = "code_secours";

    /// <summary>Alphabet du code de secours (base 32 de Crockford : ni I, L, O ni U) ; 25 caractères = 125 bits.</summary>
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    public const int LongueurCode = 25;

    public const string RefusSecret =
        "Mot de passe ou code de secours incorrect, ou fichier de clé abîmé : la clé de restauration n’a pas été ouverte.";
    public const string RefusFichier = "Ce fichier n’est pas une clé de restauration des sauvegardes Tracodex Officine (.porest).";

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    private sealed record Enveloppe(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("kdf")] string Kdf,
        [property: JsonPropertyName("iterations")] int Iterations,
        [property: JsonPropertyName("sel")] string Sel,
        [property: JsonPropertyName("nonce")] string Nonce,
        [property: JsonPropertyName("etiquette")] string Etiquette,
        [property: JsonPropertyName("chiffre")] string Chiffre);

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    private sealed record FichierCle(
        [property: JsonPropertyName("format")] string Format,
        [property: JsonPropertyName("empreinte")] string Empreinte,
        [property: JsonPropertyName("cle_publique")] string ClePublique,
        [property: JsonPropertyName("creee_le")] DateTime CreeeLe,
        [property: JsonPropertyName("enveloppes")] List<Enveloppe> Enveloppes);

    /// <summary>Empreinte d'une clé publique : SHA-256 de son SubjectPublicKeyInfo, en hexadécimal minuscule (64 caractères).</summary>
    public static string Empreinte(byte[] clePublique) => Convert.ToHexStringLower(SHA256.HashData(clePublique));

    /// <summary>Empreinte à montrer et à imprimer : 16 premiers caractères en 4 groupes (ex. 1a2b 3c4d 5e6f 7a8b).</summary>
    public static string EmpreinteCourte(string empreinte) =>
        string.Join(' ', Enumerable.Range(0, 4).Select(i => empreinte.Length >= (i + 1) * 4 ? empreinte.Substring(i * 4, 4) : ""));

    /// <summary>Code de secours tiré au sort : 25 caractères en 5 groupes de 5 (ex. 7K2QM-…).</summary>
    public static string GenererCode()
    {
        var c = new char[LongueurCode];
        for (var i = 0; i < LongueurCode; i++) c[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return string.Join('-', Enumerable.Range(0, 5).Select(i => new string(c, i * 5, 5)));
    }

    /// <summary>Code saisi ramené à sa forme canonique (majuscules, sans espace ni tiret ; O→0, I et L→1) ; null s'il est mal formé.</summary>
    public static string? NormaliserCode(string? saisi)
    {
        if (string.IsNullOrWhiteSpace(saisi)) return null;
        var sb = new StringBuilder(LongueurCode);
        foreach (var ch in saisi.ToUpperInvariant())
        {
            if (ch is ' ' or '-' or '\t') continue;
            var c = ch switch { 'O' => '0', 'I' or 'L' => '1', _ => ch };
            if (Alphabet.IndexOf(c) < 0) return null;
            sb.Append(c);
        }
        return sb.Length == LongueurCode ? sb.ToString() : null;
    }

    /// <summary>
    /// Crée la paire de clés RSA-3072 et le fichier de clé. Le mot de passe est contrôlé par l'appelant (12 caractères au moins, confirmé).
    /// La clé privée en clair n'existe qu'en mémoire, effacée avant le retour.
    /// </summary>
    public static CleRestaurationCreee Creer(string motDePasse, DateTime creeeLeUtc, int iterations = IterationsParDefaut)
    {
        using var rsa = RSA.Create(TailleRsa);
        var publique = rsa.ExportSubjectPublicKeyInfo();
        var empreinte = Empreinte(publique);
        var code = GenererCode();
        var privee = rsa.ExportPkcs8PrivateKey();
        try
        {
            var fichier = new FichierCle(Format, empreinte, Convert.ToBase64String(publique), DateTime.SpecifyKind(creeeLeUtc, DateTimeKind.Utc),
                [Envelopper(privee, motDePasse, MotDePasse, empreinte, iterations), Envelopper(privee, NormaliserCode(code)!, CodeSecours, empreinte, iterations)]);
            return new CleRestaurationCreee(publique, empreinte, JsonSerializer.SerializeToUtf8Bytes(fichier, new JsonSerializerOptions { WriteIndented = true }), code);
        }
        finally { CryptographicOperations.ZeroMemory(privee); }
    }

    /// <summary>Empreinte et clé publique lues dans le fichier de clé (sans secret) ; RegleMetierException si ce n'en est pas un.</summary>
    public static (string Empreinte, byte[] ClePublique) LirePublique(byte[] fichierCle)
    {
        var f = Lire(fichierCle);
        byte[] publique;
        try { publique = Convert.FromBase64String(f.ClePublique); }
        catch (FormatException) { throw new RegleMetierException(RefusFichier); }
        if (Empreinte(publique) != f.Empreinte) throw new RegleMetierException(RefusFichier);
        return (f.Empreinte, publique);
    }

    /// <summary>
    /// Ouvre la clé privée avec le mot de passe OU le code de secours (essayés dans cet ordre). Secret faux ou fichier abîmé :
    /// RegleMetierException (sans dire lequel). La clé ouverte est contrôlée : sa clé publique doit être celle du fichier.
    /// </summary>
    public static CleRestaurationOuverte Ouvrir(byte[] fichierCle, string? secret)
    {
        var f = Lire(fichierCle);
        if (string.IsNullOrEmpty(secret)) throw new RegleMetierException(RefusSecret, "secret");
        foreach (var e in f.Enveloppes)
        {
            var essai = e.Type switch { MotDePasse => secret, CodeSecours => NormaliserCode(secret), _ => null };
            if (essai is null) continue;
            var privee = Desenvelopper(e, essai, f.Empreinte);
            if (privee is null) continue;
            try
            {
                var rsa = RSA.Create();
                try
                {
                    rsa.ImportPkcs8PrivateKey(privee, out _);
                    if (Empreinte(rsa.ExportSubjectPublicKeyInfo()) != f.Empreinte) throw new RegleMetierException(RefusFichier);
                    return new CleRestaurationOuverte(rsa, f.Empreinte, e.Type);
                }
                catch (CryptographicException) { rsa.Dispose(); throw new RegleMetierException(RefusFichier); }
                catch { rsa.Dispose(); throw; }
            }
            finally { CryptographicOperations.ZeroMemory(privee); }
        }
        throw new RegleMetierException(RefusSecret, "secret");
    }

    private static FichierCle Lire(byte[] fichierCle)
    {
        FichierCle? f;
        try { f = JsonSerializer.Deserialize<FichierCle>(fichierCle); }
        catch (JsonException) { throw new RegleMetierException(RefusFichier); }
        if (f is null || f.Format != Format || f.Enveloppes is null || f.Empreinte is null || f.ClePublique is null)
            throw new RegleMetierException(RefusFichier);
        return f;
    }

    private static byte[] DonneeAssociee(string type, string empreinte) => Encoding.UTF8.GetBytes($"{Format}|{type}|{empreinte}");

    private static Enveloppe Envelopper(byte[] privee, string secret, string type, string empreinte, int iterations)
    {
        if (iterations is < IterationsMin or > IterationsMax) throw new ArgumentOutOfRangeException(nameof(iterations));
        var sel = RandomNumberGenerator.GetBytes(TailleSel);
        var nonce = RandomNumberGenerator.GetBytes(TailleNonce);
        var chiffre = new byte[privee.Length];
        var etiquette = new byte[TailleEtiquette];
        var cle = Deriver(secret, sel, iterations);
        try
        {
            using var aes = new AesGcm(cle, TailleEtiquette);
            aes.Encrypt(nonce, privee, chiffre, etiquette, DonneeAssociee(type, empreinte));
        }
        finally { CryptographicOperations.ZeroMemory(cle); }
        return new Enveloppe(type, "pbkdf2-sha256", iterations, Convert.ToBase64String(sel), Convert.ToBase64String(nonce),
            Convert.ToBase64String(etiquette), Convert.ToBase64String(chiffre));
    }

    /// <summary>Clé privée PKCS#8, ou null si le secret ne l'ouvre pas.</summary>
    private static byte[]? Desenvelopper(Enveloppe e, string secret, string empreinte)
    {
        if (e.Kdf != "pbkdf2-sha256" || e.Iterations is < IterationsMin or > IterationsMax) return null;
        byte[] sel, nonce, etiquette, chiffre;
        try
        {
            (sel, nonce, etiquette, chiffre) = (Convert.FromBase64String(e.Sel), Convert.FromBase64String(e.Nonce),
                Convert.FromBase64String(e.Etiquette), Convert.FromBase64String(e.Chiffre));
        }
        catch (FormatException) { return null; }
        if (sel.Length != TailleSel || nonce.Length != TailleNonce || etiquette.Length != TailleEtiquette || chiffre.Length is 0 or > 8192) return null;
        var cle = Deriver(secret, sel, e.Iterations);
        var privee = new byte[chiffre.Length];
        try
        {
            using var aes = new AesGcm(cle, TailleEtiquette);
            aes.Decrypt(nonce, chiffre, etiquette, privee, DonneeAssociee(e.Type, empreinte));
            return privee;
        }
        catch (AuthenticationTagMismatchException)
        {
            CryptographicOperations.ZeroMemory(privee);
            return null;
        }
        finally { CryptographicOperations.ZeroMemory(cle); }
    }

    private static byte[] Deriver(string secret, byte[] sel, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), sel, iterations, HashAlgorithmName.SHA256, 32);
}
