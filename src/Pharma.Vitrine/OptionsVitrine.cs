namespace Pharma.Vitrine;

/// <summary>
/// Réglages du service vitrine (section « Vitrine » du appsettings.json, ou variables d'environnement Vitrine__…). Valeurs par défaut
/// sûres : service FERMÉ au public, écoute sur l'adresse locale seulement, aucune empreinte de certificat client (ingestion refusée),
/// aucune clé publique (aucun instantané accepté), aucun proxy de confiance (en-tête X-Forwarded-For ignoré). Aucun secret ici : le mot
/// de passe du certificat TLS d'ingestion est lu dans une variable d'environnement dont seul le NOM est réglé.
/// </summary>
public sealed class OptionsVitrine
{
    public const string Section = "Vitrine";

    /// <summary>Second verrou (D14) : faux à l'installation ; rien n'est servi au public tant qu'il reste faux.</summary>
    public bool Ouverte { get; set; }

    /// <summary>
    /// Essai de l'application patient en développement (2026-12-08) : « simule » sert /js/config.js avec l'interrupteur « Ordonnance et
    /// réservation » ouvert et les réponses simulées sur le téléphone (rien n'est envoyé) ; « reel » l'ouvre avec les vraies réponses et
    /// renvoie /api/patient/ vers le service patient (PatientEssaiAdresse), comme le fait le serveur d'accès en production. Vide par
    /// défaut : le fichier est servi tel quel. Refusé hors développement : en production, seul le fichier livré décide.
    /// </summary>
    public string PatientEssai { get; set; } = "";

    /// <summary>Service patient joint en mode « reel » (développement, boucle locale seulement).</summary>
    public string PatientEssaiAdresse { get; set; } = "http://127.0.0.1:5098";

    /// <summary>Dossier des données (sous-dossier « instantanes ») ; obligatoire hors développement.</summary>
    public string Dossier { get; set; } = "";

    /// <summary>Fuseau des calculs d'horaires et de gardes (Algérie, sans heure d'été).</summary>
    public string Fuseau { get; set; } = Pharma.Shared.Vitrine.FormatVitrineV1.FuseauAlgerie;

    /// <summary>Clés publiques de signature (principale et secours), SubjectPublicKeyInfo en base64.</summary>
    public List<OptionsCle> ClesPubliques { get; set; } = [];

    /// <summary>Adresses des proxys inverses dont l'en-tête X-Forwarded-For est cru (vide : jamais cru).</summary>
    public List<string> ProxysDeConfiance { get; set; } = [];

    public OptionsIngestion Ingestion { get; set; } = new();
    public OptionsPublic Public { get; set; } = new();
    public OptionsLimites Limites { get; set; } = new();
    public OptionsFraicheur Fraicheur { get; set; } = new();

    /// <summary>Contrôle des bornes ; renvoie la liste des réglages refusés (vide : réglages valides).</summary>
    public IReadOnlyList<string> Controler(bool developpement)
    {
        var e = new List<string>();
        if (!developpement && string.IsNullOrWhiteSpace(Dossier)) e.Add("Vitrine:Dossier est obligatoire hors développement.");
        if (Ingestion.Port is < 0 or > 65535) e.Add("Vitrine:Ingestion:Port hors bornes.");
        if (Public.Port is < 0 or > 65535) e.Add("Vitrine:Public:Port hors bornes.");
        if (Public.HttpsDeveloppement && !developpement) e.Add("Vitrine:Public:HttpsDeveloppement est réservé au développement (en production, TLS est terminé par le proxy inverse).");
        if (PatientEssai is { Length: > 0 } essai && essai is not ("simule" or "reel")) e.Add("Vitrine:PatientEssai : « simule » ou « reel » seulement (vide : fichier livré).");
        else if (PatientEssai.Length > 0 && !developpement) e.Add("Vitrine:PatientEssai est réservé au développement.");
        if (PatientEssai == "reel" && !(Uri.TryCreate(PatientEssaiAdresse, UriKind.Absolute, out var u) && u.IsLoopback && u.Scheme == Uri.UriSchemeHttp))
            e.Add("Vitrine:PatientEssaiAdresse : adresse http de la boucle locale attendue.");
        if (Ingestion.Port != 0 && Ingestion.Port == Public.Port) e.Add("Les ports public et d'ingestion doivent être distincts.");
        if (!System.Net.IPAddress.TryParse(Ingestion.Adresse, out _)) e.Add("Vitrine:Ingestion:Adresse : adresse IP attendue.");
        if (!System.Net.IPAddress.TryParse(Public.Adresse, out _)) e.Add("Vitrine:Public:Adresse : adresse IP attendue.");
        foreach (var p in ProxysDeConfiance)
            if (!System.Net.IPAddress.TryParse(p, out _)) e.Add("Vitrine:ProxysDeConfiance : adresse IP attendue.");
        if (Ingestion.TailleCompresseeMaxOctets is < 1024 or > 64 * 1024 * 1024) e.Add("Vitrine:Ingestion:TailleCompresseeMaxOctets hors bornes (1 Ko à 64 Mo).");
        if (Ingestion.TailleDecompresseeMaxOctets is < 1024 or > 256 * 1024 * 1024) e.Add("Vitrine:Ingestion:TailleDecompresseeMaxOctets hors bornes (1 Ko à 256 Mo).");
        if (Ingestion.AvanceMaxMinutes is < 0 or > 60) e.Add("Vitrine:Ingestion:AvanceMaxMinutes hors bornes (0 à 60).");
        if (Ingestion.RetardMaxMinutes is < 1 or > 24 * 60) e.Add("Vitrine:Ingestion:RetardMaxMinutes hors bornes (1 à 1440).");
        if (Ingestion.InstantanesGardes is < 1 or > 50) e.Add("Vitrine:Ingestion:InstantanesGardes hors bornes (1 à 50).");
        if (Ingestion.EnvoisParMinute is < 1 or > 600) e.Add("Vitrine:Ingestion:EnvoisParMinute hors bornes (1 à 600).");
        if (Limites.ParMinute is < 1 or > 100_000) e.Add("Vitrine:Limites:ParMinute hors bornes.");
        if (Limites.ParJour is < 1 or > 10_000_000) e.Add("Vitrine:Limites:ParJour hors bornes.");
        if (Limites.ReferentielParHeure is < 1 or > 100_000) e.Add("Vitrine:Limites:ReferentielParHeure hors bornes.");
        if (Limites.EtatParMinute is < 1 or > 100_000) e.Add("Vitrine:Limites:EtatParMinute hors bornes.");
        if (Limites.GlobalParMinute is < 1 or > 10_000_000) e.Add("Vitrine:Limites:GlobalParMinute hors bornes.");
        if (Limites.TailleMax is < 1 or > 50) e.Add("Vitrine:Limites:TailleMax hors bornes (1 à 50).");
        if (Limites.ResultatsMax is < 1 or > 500) e.Add("Vitrine:Limites:ResultatsMax hors bornes (1 à 500).");
        if (Limites.GardesMax is < 1 or > 500) e.Add("Vitrine:Limites:GardesMax hors bornes (1 à 500).");
        if (Limites.SeuilElargissement is < 0 or > 100) e.Add("Vitrine:Limites:SeuilElargissement hors bornes (0 à 100).");
        if (Limites.RayonVoisinageKm is < 1 or > 200) e.Add("Vitrine:Limites:RayonVoisinageKm hors bornes (1 à 200).");
        if (Fraicheur.GardesHeures is < 1 or > 48) e.Add("Vitrine:Fraicheur:GardesHeures hors bornes (1 à 48).");
        if (Fraicheur.AnnuaireJours is < 1 or > 60) e.Add("Vitrine:Fraicheur:AnnuaireJours hors bornes (1 à 60).");
        return e;
    }
}

/// <summary>Clé publique de signature : Cle = SubjectPublicKeyInfo en base64 ; Id facultatif, contrôlé s'il est donné ; Role : principale | secours.</summary>
public sealed class OptionsCle
{
    public string? Id { get; set; }
    public string Cle { get; set; } = "";
    public string Role { get; set; } = "principale";
}

/// <summary>Port d'ingestion (privé, jamais routé par le proxy public) : TLS 1.2+, certificat client du central épinglé.</summary>
public sealed class OptionsIngestion
{
    public string Adresse { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5097;

    /// <summary>Empreintes SHA-256 (hexadécimal, deux-points tolérés) des certificats clients acceptés : courante et suivante. Vide : tout refusé.</summary>
    public List<string> EmpreintesClients { get; set; } = [];

    /// <summary>Certificat TLS du port d'ingestion (fichier PFX). Vide : port d'ingestion fermé (l'API publique sert le dernier instantané).</summary>
    public string CertificatServeur { get; set; } = "";

    /// <summary>Nom de la variable d'environnement qui porte le mot de passe du PFX (jamais le mot de passe lui-même).</summary>
    public string VariableMotDePasse { get; set; } = "TRACODEX_VITRINE_CERTIFICAT_MDP";

    public long TailleCompresseeMaxOctets { get; set; } = 8L * 1024 * 1024;
    public long TailleDecompresseeMaxOctets { get; set; } = 32L * 1024 * 1024;
    public int AvanceMaxMinutes { get; set; } = 5;
    public int RetardMaxMinutes { get; set; } = 120;
    public int InstantanesGardes { get; set; } = 5;
    public int EnvoisParMinute { get; set; } = 30;

    /// <summary>Faux : GET /sante exige aussi le certificat client épinglé. Vrai : réponse sans certificat (outil de supervision de l'hébergeur).</summary>
    public bool SanteSansCertificat { get; set; }
}

/// <summary>Port public (derrière le proxy inverse qui termine TLS).</summary>
public sealed class OptionsPublic
{
    public string Adresse { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5096;

    /// <summary>Adresse publique (ex. https://qarib.dz) pour le champ « type » des ProblemDetails ; vide : chemin relatif « /erreurs/… ».</summary>
    public string UrlPublique { get; set; } = "";

    /// <summary>Développement seulement : sert le port public en https avec le certificat de développement ASP.NET (« dotnet dev-certs https »),
    /// pour essayer en local les liens en https (ex. Ecrans:AdresseDemande = https://localhost:5096/). Refusé hors développement : en
    /// production, TLS est terminé par le proxy inverse.</summary>
    public bool HttpsDeveloppement { get; set; }
}

/// <summary>Limites publiques (Q13), par adresse vue (IPv6 : préfixe /64).</summary>
public sealed class OptionsLimites
{
    public int ParMinute { get; set; } = 60;
    public int ParJour { get; set; } = 1000;
    public int ReferentielParHeure { get; set; } = 30;
    public int EtatParMinute { get; set; } = 60;
    public int GlobalParMinute { get; set; } = 3000;
    public int TailleMax { get; set; } = 20;
    public int ResultatsMax { get; set; } = 100;
    public int GardesMax { get; set; } = 50;
    public int SeuilElargissement { get; set; } = 5;
    public double RayonVoisinageKm { get; set; } = 30;
}

/// <summary>Seuils de fraîcheur (Q12) : gardes masquées au-delà de 6 h, service en 503 au-delà de 7 jours.</summary>
public sealed class OptionsFraicheur
{
    public int GardesHeures { get; set; } = 6;
    public int AnnuaireJours { get; set; } = 7;
}
