using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Pharma.Application.Offre;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Offre;

/// <summary>Clé de ce serveur telle que trouvée ou créée : fournisseur et empreinte.</summary>
/// <param name="Fournisseur">Fournisseur de la clé (« Microsoft Platform Crypto Provider » pour le TPM).</param>
/// <param name="Materielle">Vrai si la clé est protégée par le TPM.</param>
/// <param name="Creee">Vrai si la clé vient d'être créée (faux : clé existante, jamais remplacée).</param>
public sealed record InfoCleServeur(string Fournisseur, bool Materielle, string Empreinte, bool Creee);

/// <summary>Clé de ce serveur (point 5 du 2026-11-27) : CNG sous Windows (TPM, sinon logicielle non exportable), fichier ailleurs.</summary>
public static class CleServeurLocale
{
    public static ICleServeurLocale Creer(string racineDonnees) =>
        OperatingSystem.IsWindows() ? new CleServeurCng() : new CleServeurFichier(Path.Combine(racineDonnees, "Serveur", CleServeurFichier.FichierNom));
}

/// <summary>Clé de ce serveur, avec la création (commande d'administrateur) et la lecture de l'empreinte (commandes de l'API).</summary>
public interface ICleServeurLocale : ICleServeur
{
    /// <summary>Clé existante (fournisseur, empreinte), null si absente.</summary>
    InfoCleServeur? Lire();
    /// <summary>Crée la clé si elle n'existe pas (idempotent : une clé existante n'est jamais remplacée). Échec : InvalidOperationException.</summary>
    InfoCleServeur CreerSiAbsente();

    /// <summary>
    /// Comme <see cref="CreerSiAbsente()"/>, avec en plus le droit de lecture et d'usage de la clé pour CE compte (le compte du service de
    /// l'API quand elle ne tourne plus sous LocalSystem), posé dès la création. Clé existante : inchangée (utiliser <see cref="AutoriserCompte"/>).
    /// Windows seulement (clé CNG) ; sans compte : comme <see cref="CreerSiAbsente()"/>.
    /// </summary>
    InfoCleServeur CreerSiAbsente(string? compteAutorise) =>
        compteAutorise is null ? CreerSiAbsente() : throw new InvalidOperationException("Droits propres de la clé : Windows seulement (clé CNG).");

    /// <summary>Ajoute à la clé existante le droit de lecture et d'usage pour ce compte, et pour lui seul (idempotent). Windows seulement.</summary>
    void AutoriserCompte(string compte) => throw new InvalidOperationException("Droits propres de la clé : Windows seulement (clé CNG).");

    /// <summary>Retire à la clé existante les droits donnés à ce compte (retour arrière de <see cref="AutoriserCompte"/>). Windows seulement.</summary>
    void RetirerCompte(string compte) => throw new InvalidOperationException("Droits propres de la clé : Windows seulement (clé CNG).");
}

/// <summary>
/// Clé CNG de MACHINE nommée « PharmaOfficine-Serveur », NON EXPORTABLE, usage signature : fournisseur TPM (« Microsoft Platform Crypto Provider »)
/// essayé d'abord, sinon fournisseur logiciel (« Microsoft Software Key Storage Provider », avec avertissement). Droits posés à la création :
/// SYSTEM (compte du service « Tracodex API », LocalSystem par défaut) et Administrateurs seulement. Quand l'API tourne sous un compte
/// de service virtuel (« NT SERVICE\Tracodex API », scripts\mep\passer-api-compte-service.ps1), ce compte reçoit en plus la lecture et
/// l'usage (décision du 2026-11-29) : à la création (<see cref="CreerSiAbsente(string?)"/>) ou sur la clé existante (<see cref="AutoriserCompte"/>,
/// « --autoriser-cle-serveur »), pour ce compte seulement (<see cref="DescripteurCleServeur"/>). La création demande les droits
/// d'administrateur (clé de machine) ; l'API ne fait qu'ouvrir la clé, à chaque évaluation de l'offre (au plus une fois par minute).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class CleServeurCng : ICleServeurLocale
{
    // NE PAS RENOMMER en « Tracodex-Serveur » (décision du 2026-11-29) : l'activation de l'offre est signée pour cette clé, et le compte du service, les scripts
    // (passer-api-compte-service.ps1) et les tests la désignent par ce nom ; la renommer ferait perdre l'activation. Seul le nom visible du produit change.
    public const string Nom = "PharmaOfficine-Serveur";
    public static readonly CngProvider Tpm = new("Microsoft Platform Crypto Provider");
    private static readonly CngProvider[] Fournisseurs = [Tpm, CngProvider.MicrosoftSoftwareKeyStorageProvider];

    // SYSTEM et Administrateurs : tout ; personne d'autre (un compte Windows standard du PC ne peut pas s'en servir). Le compte du service de
    // l'API (compte virtuel) reçoit en plus la lecture et l'usage, à sa demande seulement : DescripteurCleServeur, --autoriser-cle-serveur.
    private const string ProprieteDescripteur = "Security Descr";
    private const CngPropertyOptions DaclSecurityInformation = (CngPropertyOptions)4;

    private static (ECDsaCng Cle, CngProvider Fournisseur)? Ouvrir()
    {
        foreach (var f in Fournisseurs)
        {
            try
            {
                if (CngKey.Exists(Nom, f, CngKeyOpenOptions.MachineKey)) return (new ECDsaCng(CngKey.Open(Nom, f, CngKeyOpenOptions.MachineKey)), f);
            }
            catch (CryptographicException) { /* fournisseur absent (pas de TPM), clé illisible ou droits insuffisants : fournisseur suivant */ }
        }
        return null;
    }

    /// <summary>Code Windows « Accès refusé » (NTE_PERM) : la clé existe, mais ce compte ne peut pas la lire (constaté le 2026-11-27 ;
    /// une clé inexistante donne NTE_BAD_KEYSET, 0x80090016).</summary>
    public const int AccesRefuseHResult = unchecked((int)0x80090010);

    /// <summary>Clé présente dans un fournisseur mais illisible par ce compte (droits SYSTEM et Administrateurs seulement).</summary>
    public bool AccesRefuse()
    {
        if (Ouvrir() is { } o) { o.Cle.Dispose(); return false; }
        foreach (var f in Fournisseurs)
        {
            try { CngKey.Exists(Nom, f, CngKeyOpenOptions.MachineKey); }
            catch (CryptographicException e) when (e.HResult == AccesRefuseHResult) { return true; }
            catch (CryptographicException) { /* fournisseur absent : suivant */ }
        }
        return false;
    }

    public byte[]? ClePublique()
    {
        if (Ouvrir() is not { } o) return null;
        using var cle = o.Cle;
        try { return cle.ExportSubjectPublicKeyInfo(); }
        catch (CryptographicException) { return null; }
    }

    public byte[]? Signer(byte[] donnees)
    {
        if (Ouvrir() is not { } o) return null;
        using var cle = o.Cle;
        try { return cle.SignData(donnees, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation); }
        catch (CryptographicException) { return null; }
    }

    public InfoCleServeur? Lire()
    {
        if (Ouvrir() is not { } o) return null;
        using var cle = o.Cle;
        return new InfoCleServeur(o.Fournisseur.Provider, o.Fournisseur == Tpm, EmpreinteServeur.Calculer(cle.ExportSubjectPublicKeyInfo()), false);
    }

    /// <summary>Clé ouverte par le fournisseur TPM : vrai ; fournisseur logiciel : faux ; absente : null (sans exporter la clé publique).</summary>
    public bool? Materielle()
    {
        if (Ouvrir() is not { } o) return null;
        o.Cle.Dispose();
        return o.Fournisseur == Tpm;
    }

    public InfoCleServeur CreerSiAbsente() => CreerSiAbsente(null);

    public InfoCleServeur CreerSiAbsente(string? compteAutorise)
    {
        if (Lire() is { } existante) return existante;
        if (!EstAdministrateur())
            throw new InvalidOperationException("Droits d’administrateur nécessaires : ouvrez l’invite de commandes « en tant qu’administrateur » et relancez la commande.");
        // Compte résolu et contrôlé AVANT de créer la clé : un compte inconnu ou refusé ne laisse aucune clé à moitié réglée
        var descripteur = DescripteurCleServeur.Construire(compteAutorise is null ? [] : [ResoudreCompte(compteAutorise)]);
        CryptographicException? derniere = null;
        foreach (var f in Fournisseurs)
        {
            try
            {
                var p = new CngKeyCreationParameters
                {
                    Provider = f,
                    KeyCreationOptions = CngKeyCreationOptions.MachineKey,   // jamais OverwriteExistingKey : une clé existante n'est pas remplacée
                    ExportPolicy = CngExportPolicies.None,
                    KeyUsage = CngKeyUsages.Signing
                };
                p.Parameters.Add(new CngProperty(ProprieteDescripteur, descripteur, DaclSecurityInformation));
                using var cle = new ECDsaCng(CngKey.Create(CngAlgorithm.ECDsaP256, Nom, p));
                return new InfoCleServeur(f.Provider, f == Tpm, EmpreinteServeur.Calculer(cle.ExportSubjectPublicKeyInfo()), true);
            }
            catch (CryptographicException e) { derniere = e; }
        }
        throw new InvalidOperationException("Windows refuse de créer la clé de ce serveur (ni TPM ni fournisseur logiciel).", derniere);
    }

    /// <summary>
    /// Donne au compte (nom Windows « NT SERVICE\PharmaOfficine API », « PC\compte » ou SID « S-1-5-… ») le droit de lecture et d'usage de la clé
    /// existante, et à lui seul : le descripteur de sécurité de la clé est relu, complété d'un seul accès, réécrit puis relu pour contrôle.
    /// Idempotent. Administrateur exigé. Clé absente, compte inconnu ou trop large (groupe), fournisseur qui refuse : InvalidOperationException,
    /// rien n'est changé.
    /// </summary>
    public void AutoriserCompte(string compte)
    {
        var sid = ResoudreCompte(compte);
        ModifierDescripteur(sid, actuel => DescripteurCleServeur.Autoriser(actuel, sid), apres => DescripteurCleServeur.Autorise(apres, sid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid),
            "Le droit n'apparaît pas sur la clé après l'écriture : le fournisseur de la clé ne l'a pas retenu.");
    }

    /// <summary>Retire à la clé les accès donnés à ce compte (SYSTEM et Administrateurs ne se retirent jamais). Idempotent. Administrateur exigé.</summary>
    public void RetirerCompte(string compte)
    {
        var sid = ResoudreCompte(compte);
        ModifierDescripteur(sid, actuel => DescripteurCleServeur.Retirer(actuel, sid), apres => !DescripteurCleServeur.Autorise(apres, sid),
            "Le droit est encore sur la clé après l'écriture : le fournisseur de la clé ne l'a pas retiré.");
    }

    private static void ModifierDescripteur(SecurityIdentifier sid, Func<byte[], byte[]> modifier, Func<byte[], bool> controle, string echecControle)
    {
        if (!EstAdministrateur())
            throw new InvalidOperationException("Droits d’administrateur nécessaires : ouvrez l’invite de commandes « en tant qu’administrateur » et relancez la commande.");
        foreach (var f in Fournisseurs)
        {
            try
            {
                if (!CngKey.Exists(Nom, f, CngKeyOpenOptions.MachineKey)) continue;
                using var cle = CngKey.Open(Nom, f, CngKeyOpenOptions.MachineKey);
                byte[] actuel;
                try { actuel = cle.GetProperty(ProprieteDescripteur, DaclSecurityInformation).GetValue() ?? throw new InvalidOperationException("Descripteur de la clé vide."); }
                catch (CryptographicException e)
                {
                    throw new InvalidOperationException("Le descripteur de sécurité de la clé est illisible : rien n'est changé (ne recréez pas la clé : un nouveau code d'activation serait nécessaire).", e);
                }
                var nouveau = modifier(actuel);
                if (!nouveau.AsSpan().SequenceEqual(actuel))
                    cle.SetProperty(new CngProperty(ProprieteDescripteur, nouveau, DaclSecurityInformation));
                if (!controle(cle.GetProperty(ProprieteDescripteur, DaclSecurityInformation).GetValue() ?? []))
                    throw new InvalidOperationException(echecControle);
                return;
            }
            catch (CryptographicException e)
            {
                throw new InvalidOperationException($"Le fournisseur « {f.Provider} » refuse de régler les droits de la clé ({e.Message.Trim()}) : rien n'est changé.", e);
            }
        }
        throw new InvalidOperationException("Aucune clé sur ce serveur : créez-la d'abord (Tracodex.Api.exe --creer-cle-serveur).");
    }

    /// <summary>SID du compte : « S-1-5-… » tel quel, sinon nom Windows traduit (un compte de service existe pour Windows dès que son service existe).</summary>
    public static SecurityIdentifier ResoudreCompte(string compte)
    {
        var texte = compte?.Trim();
        if (string.IsNullOrEmpty(texte)) throw new InvalidOperationException("Compte à autoriser absent.");
        try
        {
            return texte.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)
                ? new SecurityIdentifier(texte.ToUpperInvariant())
                : (SecurityIdentifier)new NTAccount(texte).Translate(typeof(SecurityIdentifier));
        }
        catch (Exception e) when (e is IdentityNotMappedException or ArgumentException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Compte inconnu de ce PC (le service de l'API doit exister pour que « NT SERVICE\\<nom du service> » soit connu de Windows).", e);
        }
    }

    private static bool EstAdministrateur()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }
}

/// <summary>
/// Hors Windows (pas de TPM accessible par CNG) : clé logicielle P-256 dans un fichier PKCS#8 lisible par le seul compte de l'API (droits 600).
/// Moins protégée qu'une clé TPM (le fichier se copie) : la commande de création l'écrit en avertissement.
/// </summary>
public sealed class CleServeurFichier(string fichier) : ICleServeurLocale
{
    public const string FichierNom = "cle-serveur.pem", Fournisseur = "Fichier logiciel (hors Windows)";

    private ECDsa? Ouvrir()
    {
        try
        {
            if (!File.Exists(fichier)) return null;
            var cle = ECDsa.Create();
            cle.ImportFromPem(File.ReadAllText(fichier));
            return cle;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException) { return null; }
    }

    public byte[]? ClePublique()
    {
        using var cle = Ouvrir();
        return cle?.ExportSubjectPublicKeyInfo();
    }

    public byte[]? Signer(byte[] donnees)
    {
        using var cle = Ouvrir();
        return cle?.SignData(donnees, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    public InfoCleServeur? Lire() =>
        ClePublique() is { } spki ? new InfoCleServeur(Fournisseur, false, EmpreinteServeur.Calculer(spki), false) : null;

    /// <summary>Toujours logicielle (faux) ; null si le fichier est absent ou illisible.</summary>
    public bool? Materielle() => ClePublique() is null ? null : false;

    /// <summary>Fichier présent mais illisible par ce compte (droits 600 d'un autre utilisateur).</summary>
    public bool AccesRefuse()
    {
        if (!File.Exists(fichier)) return false;
        try { using var f = File.OpenRead(fichier); return false; }
        catch (UnauthorizedAccessException) { return true; }
        catch (IOException) { return false; }
    }

    public InfoCleServeur CreerSiAbsente()
    {
        if (Lire() is { } existante) return existante;
        if (File.Exists(fichier)) throw new InvalidOperationException($"Fichier de clé illisible : {fichier} (jamais remplacé ; à examiner).");
        Directory.CreateDirectory(Path.GetDirectoryName(fichier)!);
        using var cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var temporaire = fichier + ".partiel";
        File.WriteAllText(temporaire, cle.ExportPkcs8PrivateKeyPem());
        FichiersProteges.Restreindre(temporaire);
        File.Move(temporaire, fichier, overwrite: false);
        return new InfoCleServeur(Fournisseur, false, EmpreinteServeur.Calculer(cle.ExportSubjectPublicKeyInfo()), true);
    }
}

/// <summary>
/// Date plancher hors base (point 5 du 2026-11-27) : plus grande date déjà vue, dans racine\Offre\date-plancher.json (par défaut
/// C:\ProgramData\Tracodex\Offre\date-plancher.json), écrit à côté puis remplacé, lisible et modifiable par SYSTEM, les Administrateurs et
/// le compte de l'API seulement. Rien de secret : effacer le fichier ne rend que la date du journal fiscal ; le reculer à la main demande un
/// compte d'administrateur. Écriture au plus une fois par jour, jamais d'un saut de plus de 2 jours (OffreCourante). Le même fichier garde la
/// dernière date reçue du serveur central (« Centrale », correction du 2026-11-27, point 4 ; au plus une fois par heure) ; un fichier
/// d'avant cette correction (sans « Centrale ») se relit tel quel.
/// </summary>
public sealed class DatePlancherFichier(string fichier, ILogger<DatePlancherFichier>? journal = null) : IDatePlancherFichier
{
    public const string FichierNom = "date-plancher.json";
    private readonly object verrou = new();

    // Relu depuis un fichier JSON : noms gardés à l'obfuscation (docs/protection-du-code.md § 9.7)
    // Revue n° 49 : Constatations (empreinte du code → première constatation « serveur non déclaré ») et SignatureMax (plus grande date de
    // signature vue) ; un fichier plus ancien (sans ces champs) se relit tel quel
    // Code obligatoire (décision du titulaire du 2026-12-12) : DebutEssai, début de la période d'essai gardé hors base
    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    private sealed record Contenu(DateTime? Utc, DateTime? Centrale = null, DateTime? Vue = null,
        Dictionary<string, DateTime>? Constatations = null, DateTime? SignatureMax = null, DateTime? DebutEssai = null);

    /// <summary>Constatations gardées au plus (les plus anciennes au-delà sont oubliées : un code ne se refuse que sur un serveur non déclaré).</summary>
    public const int ConstatationsMax = 50;

    public static string CheminParDefaut(string racineDonnees) => Path.Combine(racineDonnees, "Offre", FichierNom);

    private static DateTime? Utc(DateTime? d) => d is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    private Contenu? LireContenu()
    {
        try
        {
            if (!File.Exists(fichier)) return null;
            return JsonSerializer.Deserialize<Contenu>(File.ReadAllText(fichier));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            journal?.LogWarning("Date plancher de l'offre illisible ({Fichier}) : seule la date du journal fiscal compte. {Erreur}", fichier, e.Message);
            return null;
        }
    }

    public DateTime? Lire()
    {
        lock (verrou) return Utc(LireContenu()?.Utc);
    }

    public DateTime? LireCentrale()
    {
        lock (verrou) return Utc(LireContenu()?.Centrale);
    }

    public void Ecrire(DateTime utc)
    {
        lock (verrou) EcrireContenu((LireContenu() ?? new Contenu(null)) with { Utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc) });
    }

    public void NoterCentrale(DateTime utc)
    {
        lock (verrou) EcrireContenu((LireContenu() ?? new Contenu(null)) with { Centrale = DateTime.SpecifyKind(utc, DateTimeKind.Utc) });
    }

    public DateTime? LireVue()
    {
        lock (verrou) return Utc(LireContenu()?.Vue);
    }

    public void NoterVue(DateTime utc)
    {
        lock (verrou) EcrireContenu((LireContenu() ?? new Contenu(null)) with { Vue = DateTime.SpecifyKind(utc, DateTimeKind.Utc) });
    }

    public DateTime? LireConstatation(string empreinteCode)
    {
        lock (verrou) return LireContenu()?.Constatations?.TryGetValue(empreinteCode, out var d) == true ? Utc(d) : null;
    }

    public void NoterConstatation(string empreinteCode, DateTime utc)
    {
        lock (verrou)
        {
            var c = LireContenu() ?? new Contenu(null);
            var dates = new Dictionary<string, DateTime>(c.Constatations ?? [], StringComparer.Ordinal);
            if (dates.ContainsKey(empreinteCode)) return;   // une date déjà notée n'est jamais avancée
            dates[empreinteCode] = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            if (dates.Count > ConstatationsMax)
                dates = dates.OrderByDescending(x => x.Value).Take(ConstatationsMax).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
            EcrireContenu(c with { Constatations = dates });
        }
    }

    public void OublierConstatation(string empreinteCode)
    {
        lock (verrou)
        {
            var c = LireContenu();
            if (c?.Constatations is not { } dates || !dates.ContainsKey(empreinteCode)) return;
            var reste = new Dictionary<string, DateTime>(dates, StringComparer.Ordinal);
            reste.Remove(empreinteCode);
            EcrireContenu(c with { Constatations = reste });
        }
    }

    public DateTime? LireSignatureMax()
    {
        lock (verrou) return Utc(LireContenu()?.SignatureMax);
    }

    public void NoterSignatureMax(DateTime utc)
    {
        lock (verrou)
        {
            var c = LireContenu() ?? new Contenu(null);
            var u = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            if (c.SignatureMax is { } d && Utc(d) >= u) return;   // jamais reculée
            EcrireContenu(c with { SignatureMax = u });
        }
    }

    public DateTime? LireDebutEssai()
    {
        lock (verrou) return Utc(LireContenu()?.DebutEssai);
    }

    public void NoterDebutEssai(DateTime utc)
    {
        lock (verrou)
        {
            var c = LireContenu() ?? new Contenu(null);
            var u = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            if (c.DebutEssai is { } d && Utc(d) <= u) return;   // jamais avancé
            EcrireContenu(c with { DebutEssai = u });
        }
    }

    private void EcrireContenu(Contenu c)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fichier)!);
            var temporaire = fichier + ".partiel";
            File.WriteAllText(temporaire, JsonSerializer.Serialize(c with { Utc = Utc(c.Utc), Centrale = Utc(c.Centrale), Vue = Utc(c.Vue), SignatureMax = Utc(c.SignatureMax), DebutEssai = Utc(c.DebutEssai) }));
            FichiersProteges.Restreindre(temporaire);
            File.Move(temporaire, fichier, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            journal?.LogWarning("Date plancher de l'offre non enregistrée ({Fichier}) : {Erreur}", fichier, e.Message);
        }
    }
}
