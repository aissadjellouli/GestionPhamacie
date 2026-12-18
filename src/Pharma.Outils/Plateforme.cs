using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text.Json;

// Ces classes ne servent que sous Windows (l'outil est livré win-x64) : elles refusent proprement ailleurs ou sont simulées par les tests.
#pragma warning disable CA1416

namespace Pharma.Outils;

// Tout ce que les commandes du 2e serveur et des certificats demandent à Windows en dehors des programmes externes (qui passent par
// ILanceurProcessus, arguments en liste) : isolé derrière des interfaces pour que les tests les simulent. Aucune de ces classes ne touche
// le système tant qu'une commande ne l'appelle pas.

/// <summary>Sondes réseau et poste.</summary>
public interface IPlateforme
{
    Task<bool> PortOuvertAsync(string hote, int port, TimeSpan delai, CancellationToken ct);
    /// <summary>Rôle publié par /api/healthcheck (principal, veille, ecarte) ; « inconnu » si l'API répond sans rôle ; null si elle ne répond pas.</summary>
    Task<string?> RoleApiAsync(string url, TimeSpan delai, CancellationToken ct);
    /// <summary>Noms des imprimantes Windows déclarées.</summary>
    IReadOnlyList<string> Imprimantes();
}

public sealed class PlateformeWindows : IPlateforme
{
    public async Task<bool> PortOuvertAsync(string hote, int port, TimeSpan delai, CancellationToken ct)
    {
        using var client = new TcpClient();
        using var delaiFixe = CancellationTokenSource.CreateLinkedTokenSource(ct);
        delaiFixe.CancelAfter(delai);
        try
        {
            await client.ConnectAsync(hote, port, delaiFixe.Token);
            return client.Connected;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or IOException or ArgumentException)
        {
            if (ct.IsCancellationRequested) throw;
            return false;
        }
    }

    public async Task<string?> RoleApiAsync(string url, TimeSpan delai, CancellationToken ct)
    {
        try
        {
            using var client = new HttpClient { Timeout = delai };
            var texte = await client.GetStringAsync(url, ct);
            using var json = JsonDocument.Parse(texte);
            if (json.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var p in json.RootElement.EnumerateObject())
                    if (p.Name.Equals("role", StringComparison.OrdinalIgnoreCase))
                        return p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { Length: > 0 } r ? r : "inconnu";
            return "inconnu";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            if (ct.IsCancellationRequested) throw;
            return null;
        }
    }

    public IReadOnlyList<string> Imprimantes()
    {
        if (!OperatingSystem.IsWindows()) return [];
        using var cle = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Printers");
        return cle?.GetSubKeyNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList() ?? [];
    }
}

// ---- Pare-feu Windows ------------------------------------------------------------------------------------------------

/// <summary>
/// Règle du pare-feu. <see cref="Protocole"/> : « TCP », « UDP », « Any » ou le numéro. <see cref="PortsLocaux"/> : « 5443 », « 5000-6000 », « Any ».
/// <see cref="AdressesDistantes"/> : « Any » ou la liste (une adresse seule sans masque : « 192.168.1.21 »).
/// </summary>
public sealed record ReglePareFeu(string Nom, bool Entrante, bool Active, bool Autorise, string Protocole, IReadOnlyList<string> PortsLocaux, IReadOnlyList<string> AdressesDistantes);

public interface IPareFeu
{
    IReadOnlyList<ReglePareFeu> Regles();
    /// <summary>Supprime toutes les règles de ce nom.</summary>
    void Supprimer(string nom);
    /// <summary>Règle entrante TCP, autorisée, profil Privé. <paramref name="adresseDistante"/> null : toutes les adresses.</summary>
    void AjouterEntrante(string nom, int port, string? adresseDistante, string description);
}

/// <summary>API COM du pare-feu (HNetCfg.FwPolicy2) : indépendante de la langue de Windows, aucune chaîne de commande.</summary>
public sealed class PareFeuWindows : IPareFeu
{
    private const int Entree = 1;      // NET_FW_RULE_DIR_IN
    private const int Autoriser = 1;   // NET_FW_ACTION_ALLOW
    private const int ProfilPrive = 2; // NET_FW_PROFILE2_PRIVATE

    private static dynamic Politique()
    {
        var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2") ?? throw new ExceptionOutil("Pare-feu Windows indisponible (HNetCfg.FwPolicy2).");
        return Activator.CreateInstance(type)!;
    }

    public IReadOnlyList<ReglePareFeu> Regles()
    {
        var liste = new List<ReglePareFeu>();
        foreach (dynamic r in Politique().Rules)
        {
            string nom = r.Name ?? "";
            int protocole = r.Protocol;
            string ports = r.LocalPorts ?? "";
            string distantes = r.RemoteAddresses ?? "";
            liste.Add(new ReglePareFeu(nom, (int)r.Direction == Entree, (bool)r.Enabled, (int)r.Action == Autoriser,
                protocole switch { 6 => "TCP", 17 => "UDP", 256 => "Any", _ => protocole.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                Separer(ports, "Any"), Separer(distantes, "Any")));
        }
        return liste;
    }

    private static IReadOnlyList<string> Separer(string texte, string parDefaut)
    {
        var parties = texte.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p == "*" ? "Any" : p.EndsWith("/255.255.255.255", StringComparison.Ordinal) ? p[..^"/255.255.255.255".Length] : p).ToList();
        return parties.Count == 0 ? [parDefaut] : parties;
    }

    public void Supprimer(string nom)
    {
        var politique = Politique();
        // Remove(nom) retire une règle à la fois : on recommence tant qu'il en reste une de ce nom
        for (var i = 0; i < 50 && Regles().Any(r => r.Nom.Equals(nom, StringComparison.OrdinalIgnoreCase)); i++) politique.Rules.Remove(nom);
    }

    public void AjouterEntrante(string nom, int port, string? adresseDistante, string description)
    {
        var type = Type.GetTypeFromProgID("HNetCfg.FWRule") ?? throw new ExceptionOutil("Pare-feu Windows indisponible (HNetCfg.FWRule).");
        dynamic regle = Activator.CreateInstance(type)!;
        regle.Name = nom;
        regle.Description = description;
        regle.Direction = Entree;
        regle.Protocol = 6;
        regle.LocalPorts = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (adresseDistante is not null) regle.RemoteAddresses = adresseDistante;
        regle.Action = Autoriser;
        regle.Profiles = ProfilPrive;
        regle.Enabled = true;
        Politique().Rules.Add(regle);
    }
}

// ---- Tâche planifiée -------------------------------------------------------------------------------------------------

/// <summary>Tâche répétée toutes les <see cref="Minutes"/> minutes, sous un compte sans droit d'administrateur, une seule instance à la fois.</summary>
public sealed record TachePlanifiee(string Nom, string Executable, string Arguments, string DossierTravail, string Compte, string Description, int Minutes = 1);

public interface IPlanificateur
{
    bool Existe(string nom);
    /// <summary>Crée ou remplace la tâche. Le mot de passe n'est gardé que par le Planificateur de tâches de Windows.</summary>
    void Creer(TachePlanifiee tache, string motDePasse);
    void Supprimer(string nom);
    /// <summary>Tâche exécutée UNE fois à l'heure donnée sous le compte SYSTEM (secours : fermeture d'une intervention à l'échéance). Par défaut : non gérée.</summary>
    void CreerUneFoisSysteme(string nom, string executable, string arguments, string dossierTravail, DateTime quand, string description) =>
        throw new ExceptionOutil("Tâche planifiée sous le compte système non disponible.");
}

/// <summary>Planificateur de tâches de Windows par son interface COM (Schedule.Service) : le mot de passe ne passe jamais sur une ligne de commande.</summary>
public sealed class PlanificateurWindows : IPlanificateur
{
    private static dynamic Service()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new ExceptionOutil("Planificateur de tâches indisponible (Schedule.Service).");
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        return service;
    }

    public bool Existe(string nom)
    {
        var dossier = Service().GetFolder("\\");
        foreach (dynamic t in dossier.GetTasks(1)) if (string.Equals((string)t.Name, nom, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public void Creer(TachePlanifiee tache, string motDePasse)
    {
        var service = Service();
        dynamic definition = service.NewTask(0);
        definition.RegistrationInfo.Description = tache.Description;
        definition.Principal.RunLevel = 0;   // TASK_RUNLEVEL_LUA : sans droit d'administrateur
        definition.Settings.MultipleInstancesPolicy = 2;   // TASK_INSTANCES_IGNORE_NEW
        definition.Settings.StartWhenAvailable = true;
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;
        definition.Settings.ExecutionTimeLimit = "PT4H";
        dynamic declencheur = definition.Triggers.Create(1);   // TASK_TRIGGER_TIME
        declencheur.StartBoundary = DateTime.Now.AddMinutes(1).ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        declencheur.Repetition.Interval = $"PT{tache.Minutes}M";
        declencheur.Repetition.Duration = "P3650D";
        declencheur.Enabled = true;
        dynamic action = definition.Actions.Create(0);   // TASK_ACTION_EXEC
        action.Path = tache.Executable;
        action.Arguments = tache.Arguments;
        action.WorkingDirectory = tache.DossierTravail;
        const int creerOuMettreAJour = 6, ouvertureAvecMotDePasse = 1;
        service.GetFolder("\\").RegisterTaskDefinition(tache.Nom, definition, creerOuMettreAJour, tache.Compte, motDePasse, ouvertureAvecMotDePasse);
    }

    public void Supprimer(string nom) => Service().GetFolder("\\").DeleteTask(nom, 0);

    public void CreerUneFoisSysteme(string nom, string executable, string arguments, string dossierTravail, DateTime quand, string description)
    {
        var service = Service();
        dynamic definition = service.NewTask(0);
        definition.RegistrationInfo.Description = description;
        definition.Principal.RunLevel = 1;   // TASK_RUNLEVEL_HIGHEST : la tâche ferme un compte Windows
        definition.Settings.StartWhenAvailable = true;   // ordinateur éteint à l'échéance : la tâche part dès qu'il se rallume
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;
        definition.Settings.ExecutionTimeLimit = "PT1H";
        dynamic declencheur = definition.Triggers.Create(1);   // TASK_TRIGGER_TIME
        declencheur.StartBoundary = quand.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        declencheur.Enabled = true;
        dynamic action = definition.Actions.Create(0);   // TASK_ACTION_EXEC
        action.Path = executable;
        action.Arguments = arguments;
        action.WorkingDirectory = dossierTravail;
        const int creerOuMettreAJour = 6, compteDeService = 5;
        service.GetFolder("\\").RegisterTaskDefinition(nom, definition, creerOuMettreAJour, "SYSTEM", null, compteDeService);
    }
}

// ---- Comptes locaux ----------------------------------------------------------------------------------------------------

public interface IComptesLocaux
{
    bool Existe(string nom);
    /// <summary>Compte local sans groupe ajouté par l'outil, mot de passe sans expiration, non modifiable, compte sans expiration.</summary>
    void Creer(string nom, string motDePasse, string description);
}

[SupportedOSPlatform("windows")]
internal static class NetApi
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct UserInfo1
    {
        public string Nom;
        public string MotDePasse;
        public uint AgeMotDePasse;
        public uint Privilege;
        public string Repertoire;
        public string Commentaire;
        public uint Drapeaux;
        public string Script;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ShareInfo2
    {
        public string Nom;
        public uint Type;
        public string Remarque;
        public uint Permissions;
        public uint UtilisationsMax;
        public uint UtilisationsCourantes;
        public string Chemin;
        public string MotDePasse;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ShareInfo502
    {
        public string Nom;
        public uint Type;
        public string Remarque;
        public uint Permissions;
        public uint UtilisationsMax;
        public uint UtilisationsCourantes;
        public string Chemin;
        public string MotDePasse;
        public uint Reserve;
        public IntPtr DescripteurSecurite;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint NetUserAdd(string? serveur, uint niveau, ref UserInfo1 tampon, out uint parametreEnErreur);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint NetUserGetInfo(string? serveur, string nom, uint niveau, out IntPtr tampon);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint NetShareAdd(string? serveur, uint niveau, ref ShareInfo502 tampon, out uint parametreEnErreur);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint NetShareGetInfo(string? serveur, string nom, uint niveau, out IntPtr tampon);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint NetShareSetInfo(string? serveur, string nom, uint niveau, ref uint tampon, out uint parametreEnErreur);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint NetShareDel(string? serveur, string nom, uint reserve);

    [DllImport("netapi32.dll")]
    public static extern uint NetApiBufferFree(IntPtr tampon);

    [DllImport("advapi32.dll")]
    public static extern uint GetSecurityDescriptorLength(IntPtr descripteur);

    public const uint Reussi = 0;
    public const uint UtilisateurIntrouvable = 2221;   // NERR_UserNotFound
    public const uint PartageIntrouvable = 2310;       // NERR_NetNameNotFound
}

/// <summary>Comptes locaux par NetUserAdd (mot de passe en mémoire seulement : ni ligne de commande, ni fichier).</summary>
public sealed class ComptesLocauxWindows : IComptesLocaux
{
    private const uint ScriptExecute = 0x0001, MotDePasseSansExpiration = 0x10000, MotDePasseNonModifiable = 0x0040;

    public bool Existe(string nom)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var code = NetApi.NetUserGetInfo(null, nom, 1, out var tampon);
        if (code == NetApi.Reussi) { NetApi.NetApiBufferFree(tampon); return true; }
        if (code == NetApi.UtilisateurIntrouvable) return false;
        throw new ExceptionOutil($"Lecture du compte local {nom} impossible (code Windows {code}).");
    }

    public void Creer(string nom, string motDePasse, string description)
    {
        if (!OperatingSystem.IsWindows()) throw new ExceptionOutil("Création de compte local : Windows seulement.");
        var info = new NetApi.UserInfo1
        {
            Nom = nom,
            MotDePasse = motDePasse,
            Privilege = 1,
            Commentaire = description,
            Drapeaux = ScriptExecute | MotDePasseSansExpiration | MotDePasseNonModifiable,
            Repertoire = "",
            Script = "",
        };
        var code = NetApi.NetUserAdd(null, 1, ref info, out _);
        if (code != NetApi.Reussi) throw new ExceptionOutil($"Compte local {nom} non créé (code Windows {code} : mot de passe refusé par la stratégie du PC, ou compte déjà présent).");
    }
}

// ---- Partages SMB -------------------------------------------------------------------------------------------------------

public sealed record AccesPartage(string Compte, string Droit);

public interface IPartagesSmb
{
    /// <summary>Dossier du partage, null s'il n'existe pas.</summary>
    string? Chemin(string nom);
    void Supprimer(string nom);
    /// <summary>Partage en lecture seule pour ce compte seulement, chiffrement SMB exigé, énumération selon les droits, sans mise en cache hors ligne.</summary>
    void CreerLectureSeule(string nom, string chemin, string compte, string description);
    IReadOnlyList<AccesPartage> Acces(string nom);
}

public sealed class PartagesSmbWindows : IPartagesSmb
{
    private const uint LectureMasque = 0x1200A9, ModificationMasque = 0x1301BF, ToutMasque = 0x1F01FF;
    // SHI1005 : énumération selon les droits (0x0800) + chiffrement des données (0x8000) + pas de mise en cache hors ligne (0x0030)
    private const uint DrapeauxPartage = 0x0800 | 0x8000 | 0x0030;

    public string? Chemin(string nom)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var code = NetApi.NetShareGetInfo(null, nom, 2, out var tampon);
        if (code == NetApi.PartageIntrouvable) return null;
        if (code != NetApi.Reussi) throw new ExceptionOutil($"Lecture du partage {nom} impossible (code Windows {code}).");
        try { return Marshal.PtrToStructure<NetApi.ShareInfo2>(tampon).Chemin; }
        finally { NetApi.NetApiBufferFree(tampon); }
    }

    public void Supprimer(string nom)
    {
        if (!OperatingSystem.IsWindows()) return;
        var code = NetApi.NetShareDel(null, nom, 0);
        if (code != NetApi.Reussi && code != NetApi.PartageIntrouvable) throw new ExceptionOutil($"Partage {nom} non supprimé (code Windows {code}).");
    }

    public void CreerLectureSeule(string nom, string chemin, string compte, string description)
    {
        if (!OperatingSystem.IsWindows()) throw new ExceptionOutil("Partage SMB : Windows seulement.");
        var descripteur = DescripteurLecture(compte);
        var memoire = Marshal.AllocHGlobal(descripteur.Length);
        try
        {
            Marshal.Copy(descripteur, 0, memoire, descripteur.Length);
            var info = new NetApi.ShareInfo502
            {
                Nom = nom,
                Type = 0,
                Remarque = description,
                Permissions = 0,
                UtilisationsMax = 0xFFFFFFFF,
                Chemin = chemin,
                MotDePasse = "",
                DescripteurSecurite = memoire,
            };
            var code = NetApi.NetShareAdd(null, 502, ref info, out _);
            if (code != NetApi.Reussi) throw new ExceptionOutil($"Partage {nom} non créé (code Windows {code}).");
        }
        finally { Marshal.FreeHGlobal(memoire); }
        var drapeaux = DrapeauxPartage;
        var suite = NetApi.NetShareSetInfo(null, nom, 1005, ref drapeaux, out _);
        if (suite != NetApi.Reussi)
        {
            NetApi.NetShareDel(null, nom, 0);   // jamais un partage sans chiffrement exigé
            throw new ExceptionOutil($"Chiffrement SMB non exigé sur le partage {nom} (code Windows {suite}) : partage supprimé.");
        }
    }

    /// <summary>Descripteur de sécurité du partage : une seule entrée, lecture seule pour ce compte. Aucun autre accès (jamais « Tout le monde »).</summary>
    public static byte[] DescripteurLecture(string compte) =>
        DescripteurLecture((SecurityIdentifier)new NTAccount(compte).Translate(typeof(SecurityIdentifier)));

    public static byte[] DescripteurLecture(SecurityIdentifier sid)
    {
        var liste = new RawAcl(2, 1);
        liste.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, unchecked((int)LectureMasque), sid, false, null));
        var descripteur = new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent | ControlFlags.SelfRelative, null, null, null, liste);
        var octets = new byte[descripteur.BinaryLength];
        descripteur.GetBinaryForm(octets, 0);
        return octets;
    }

    public IReadOnlyList<AccesPartage> Acces(string nom)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var code = NetApi.NetShareGetInfo(null, nom, 502, out var tampon);
        if (code != NetApi.Reussi) throw new ExceptionOutil($"Droits du partage {nom} illisibles (code Windows {code}).");
        try
        {
            var info = Marshal.PtrToStructure<NetApi.ShareInfo502>(tampon);
            if (info.DescripteurSecurite == IntPtr.Zero) return [new AccesPartage("Tout le monde", "Full")];   // sans descripteur : tout le monde, en entier
            var octets = new byte[NetApi.GetSecurityDescriptorLength(info.DescripteurSecurite)];
            Marshal.Copy(info.DescripteurSecurite, octets, 0, octets.Length);
            return Lire(octets);
        }
        finally { NetApi.NetApiBufferFree(tampon); }
    }

    /// <summary>Entrées « accès autorisé » du descripteur (octets relatifs) : compte et droit (Read, Change, Full, ou le masque).</summary>
    public static IReadOnlyList<AccesPartage> Lire(byte[] octets)
    {
        var descripteur = new RawSecurityDescriptor(octets, 0);
        var resultat = new List<AccesPartage>();
        if (descripteur.DiscretionaryAcl is null) return resultat;
        foreach (var ace in descripteur.DiscretionaryAcl.OfType<CommonAce>())
        {
            if (ace.AceQualifier != AceQualifier.AccessAllowed) continue;
            string compte;
            try { compte = ace.SecurityIdentifier.Translate(typeof(NTAccount)).Value; }
            catch (IdentityNotMappedException) { compte = ace.SecurityIdentifier.Value; }
            var masque = unchecked((uint)ace.AccessMask);
            var droit = (masque & ToutMasque) == ToutMasque ? "Full" : (masque & ModificationMasque) == ModificationMasque ? "Change"
                : (masque & LectureMasque) == LectureMasque ? "Read" : "0x" + masque.ToString("X", System.Globalization.CultureInfo.InvariantCulture);
            resultat.Add(new AccesPartage(compte, droit));
        }
        return resultat;
    }
}

// ---- Magasin de certificats ----------------------------------------------------------------------------------------------

public interface IMagasinCertificats
{
    /// <summary>Certificats d'un magasin (« My », « Root ») de l'emplacement « LocalMachine » ou « CurrentUser ».</summary>
    IReadOnlyList<X509Certificate2> Lister(string magasin, string emplacement);
    /// <summary>Ajoute le PFX à « My », clé NON exportable ; donne le nom convivial s'il est fourni ; rend le certificat tel que le magasin le porte.</summary>
    X509Certificate2 Ajouter(byte[] pfx, string phrase, string emplacement, string? nomConvivial);
    void Retirer(string empreinte, string magasin, string emplacement);

    /// <summary>
    /// Fichier(s) de la clé privée d'un certificat de « My » (clés de machine : Crypto\Keys pour CNG, Crypto\RSA\MachineKeys pour CAPI), pour
    /// en donner la lecture au compte d'un service. Vide si le certificat ou sa clé est introuvable. Rien n'est lu du contenu de la clé.
    /// </summary>
    IReadOnlyList<string> FichiersClePrivee(string empreinte, string emplacement) => [];
}

public sealed class MagasinCertificatsWindows : IMagasinCertificats
{
    private static StoreLocation Lieu(string emplacement) => emplacement == "CurrentUser" ? StoreLocation.CurrentUser : StoreLocation.LocalMachine;

    public IReadOnlyList<X509Certificate2> Lister(string magasin, string emplacement)
    {
        using var s = new X509Store(magasin, Lieu(emplacement));
        s.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        return s.Certificates.Cast<X509Certificate2>().ToList();
    }

    public X509Certificate2 Ajouter(byte[] pfx, string phrase, string emplacement, string? nomConvivial)
    {
        // Aucun drapeau Exportable : la clé importée ne peut plus sortir du magasin
        var cle = emplacement == "LocalMachine" ? X509KeyStorageFlags.MachineKeySet : X509KeyStorageFlags.UserKeySet;
        using var certificat = X509CertificateLoader.LoadPkcs12(pfx, phrase, cle | X509KeyStorageFlags.PersistKeySet);
        using var s = new X509Store("My", Lieu(emplacement));
        s.Open(OpenFlags.ReadWrite);
        s.Add(certificat);
        var dansMagasin = s.Certificates.Find(X509FindType.FindByThumbprint, certificat.Thumbprint, false).Cast<X509Certificate2>().First();
        if (!string.IsNullOrEmpty(nomConvivial)) dansMagasin.FriendlyName = nomConvivial;
        return dansMagasin;
    }

    public void Retirer(string empreinte, string magasin, string emplacement)
    {
        using var s = new X509Store(magasin, Lieu(emplacement));
        s.Open(OpenFlags.ReadWrite);
        foreach (var c in s.Certificates.Find(X509FindType.FindByThumbprint, empreinte, false)) s.Remove(c);
    }

    public IReadOnlyList<string> FichiersClePrivee(string empreinte, string emplacement)
    {
        if (emplacement != "LocalMachine") return [];
        using var s = new X509Store("My", StoreLocation.LocalMachine);
        s.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var certificat = s.Certificates.Find(X509FindType.FindByThumbprint, empreinte, false).Cast<X509Certificate2>().FirstOrDefault();
        if (certificat is null || !certificat.HasPrivateKey) return [];
        string? nom = null;
        using (var rsa = certificat.GetRSAPrivateKey())
        {
            nom = rsa switch
            {
                System.Security.Cryptography.RSACng cng => cng.Key.UniqueName,
                System.Security.Cryptography.RSACryptoServiceProvider csp => csp.CspKeyContainerInfo.UniqueKeyContainerName,
                _ => null
            };
        }
        if (string.IsNullOrEmpty(nom)) return [];
        var racine = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Crypto");
        return new[] { Path.Combine(racine, "Keys", nom), Path.Combine(racine, "RSA", "MachineKeys", nom) }.Where(File.Exists).ToList();
    }
}
