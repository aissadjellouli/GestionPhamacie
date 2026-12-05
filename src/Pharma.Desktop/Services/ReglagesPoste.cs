using System.IO;
using System.Text.Json;
using Pharma.Shared;

namespace Pharma.Desktop.Services;

/// <summary>
/// Réglages propres à ce PC (imprimantes), enregistrés dans C:\ProgramData\Tracodex\poste.json :
/// chaque poste a ses propres imprimantes. Les variables d'environnement servent de valeur par défaut.
/// </summary>
public sealed class ReglagesPoste : IReglagesVigie
{
    public sealed class Valeurs
    {
        /// <summary>Nom de l'imprimante Windows des tickets ; null : TRACODEX_IMPRIMANTE_TICKETS, sinon l'imprimante par défaut.</summary>
        public string? ImprimanteTickets { get; set; }
        public int? LargeurTicketMm { get; set; }
        public bool TicketAutomatique { get; set; }
        /// <summary>Adresse IP de l'imprimante d'étiquettes (ZPL, port 9100).</summary>
        public string? ImprimanteEtiquettes { get; set; }
        /// <summary>Afficheur client : aucun, ecran (écran secondaire), vfd (2 lignes sur port série) ou les_deux.</summary>
        public string? Afficheur { get; set; }
        /// <summary>Numéro de l'écran client (1, 2…) ; null : le premier écran qui n'est pas le principal.</summary>
        public int? EcranClient { get; set; }
        public string? PortAfficheur { get; set; }
        public int? VitesseAfficheur { get; set; }
        /// <summary>epson (par défaut) ou cd5220.</summary>
        public string? ProtocoleAfficheur { get; set; }
        /// <summary>Adresse de l'API utilisée par ce poste (prise au démarrage) ; null : variable TRACODEX_API, sinon http://localhost:5080/.</summary>
        public string? AdresseApi { get; set; }
        /// <summary>Adresse de l'API du PC de secours (affichée dans le bandeau « Serveur injoignable », proposée pour basculer le poste).</summary>
        public string? AdresseApiSecours { get; set; }
        /// <summary>Case « Basculer automatiquement » de ce poste (lot V2-6) ; null : cochée dès qu'une adresse de secours est réglée.</summary>
        public bool? BasculeAutomatique { get; set; }
        /// <summary>Délai (secondes) avant la fenêtre de bascule quand le serveur ne répond plus (2026-12-04) ; null : 15 s ; borné de 10 à 30 s (BlocageServeur).</summary>
        public int? DelaiServeurInjoignableSecondes { get; set; }
        /// <summary>
        /// Attente du serveur au lancement du poste (2026-12-02) : durée maximale (secondes) pendant laquelle le poste attend que l'API réponde
        /// avant d'ouvrir ses écrans ; null : 90 secondes (AttenteServeur.DelaiParDefaut). Borné de 10 à 600 secondes.
        /// </summary>
        public int? DelaiAttenteServeurSecondes { get; set; }
        /// <summary>Dernier onglet choisi à l'écran de connexion de ce poste : « code » (code comptoir) ou « mot_de_passe » ; null : mot de passe.</summary>
        public string? OngletConnexion { get; set; }
        /// <summary>
        /// « Désactiver l'accélération graphique » de CE poste (2026-12-02) : le moteur web (WebView2) démarre avec « --disable-gpu » au démarrage suivant
        /// (ArgumentsMoteurWeb). Parade après des pannes graphiques répétées (pilote de la carte vidéo) ; faux par défaut.
        /// </summary>
        public bool DesactiverAccelerationGraphique { get; set; }

        /// <summary>Son discret à l'arrivée d'une ordonnance Qarib et au rappel avant l'échéance (null : activé, 2026-12-05).</summary>
        public bool? SonQarib { get; set; }

        /// <summary>Son des alertes Qarib choisi parmi 5 (1 à 5 ; null : n° 4 « alerte rapide », 2026-12-05). Le son ne se coupe pas.</summary>
        public int? SonQaribChoix { get; set; }
    }

    public const int DelaiInjoignableParDefaut = 15;

    /// <summary>Adresse de l'API au démarrage : poste.json (AdresseApi), sinon TRACODEX_API (ou l'ancien PHARMA_API), sinon le PC lui-même ; barre finale ajoutée.</summary>
    public static string AdresseApiDemarrage(Valeurs v, string? variableEnvironnement)
    {
        var api = v.AdresseApi is { Length: > 0 } p ? p.Trim()
            : variableEnvironnement is { Length: > 0 } a ? a.Trim() : "http://localhost:5080/";
        return api.EndsWith('/') ? api : api + "/";
    }

    /// <summary>Adresse d'API valide (http ou https absolue) ; sinon message d'erreur bloquant.</summary>
    public static string? ControlerAdresse(string? adresse) => AdresseApiPoste.Controler(adresse);

    /// <summary>Avertissement non bloquant : adresse http:// qui n'est pas celle du PC lui-même (réseau en HTTPS seul).</summary>
    public static string? AvertirAdresse(string? adresse) => AdresseApiPoste.Avertir(adresse);

    /// <summary>
    /// C:\ProgramData\Tracodex\poste.json (ou l'ancien C:\ProgramData\PharmaOfficine\poste.json s'il existe seul), sauf variable TRACODEX_POSTE_REGLAGES (ancien nom PHARMA_POSTE_REGLAGES ; dossier) : plusieurs postes d'essai sur un même PC, chacun avec
    /// ses réglages (adresse de secours, bascule), sans toucher au poste.json du PC (même principe que TRACODEX_POSTE_IDENTITE).
    /// </summary>
    private static readonly string Fichier = Path.Combine(
        NomsProduit.Variable("TRACODEX_POSTE_REGLAGES") is { Length: > 0 } dossier
            ? dossier
            : NomsProduit.Combiner(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)),
        "poste.json");

    public Valeurs Actuelles { get; private set; } = Lire();

    /// <summary>Copie de l'avant-dernier enregistrement, relue si poste.json est illisible (coupure de courant pendant l'écriture).</summary>
    private static string Secours => Fichier + ".precedent";

    private static Valeurs Lire()
    {
        foreach (var f in new[] { Fichier, Secours })
        {
            try
            {
                if (File.Exists(f) && JsonSerializer.Deserialize<Valeurs>(File.ReadAllText(f)) is { } v) return v;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return new();   // fichiers absents ou illisibles : réglages par défaut (variables d'environnement)
    }

    /// <summary>Enregistre ; renvoie un message d'erreur lisible, ou null.</summary>
    public string? Enregistrer(Valeurs v)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
            // Écriture atomique (revue) : fichier temporaire écrit jusqu'au disque, l'ancien gardé en secours, puis remplacement
            var temporaire = Fichier + ".partiel";
            using (var flux = new FileStream(temporaire, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            using (var ecrivain = new StreamWriter(flux))
                ecrivain.Write(JsonSerializer.Serialize(v, new JsonSerializerOptions { WriteIndented = true }));
            if (File.Exists(Fichier)) File.Copy(Fichier, Secours, overwrite: true);
            File.Move(temporaire, Fichier, overwrite: true);
            Actuelles = v;
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"Réglages non enregistrés ({Fichier}) : {e.Message}";
        }
    }

    /// <summary>Applique des réglages sans les enregistrer (impression d'essai).</summary>
    public void Appliquer(Valeurs v) => Actuelles = v;

    public static string CheminFichier => Fichier;
}
