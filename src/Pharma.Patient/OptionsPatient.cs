namespace Pharma.Patient;

/// <summary>
/// Réglages du service patient (section « Patient » du appsettings.json, ou variables d'environnement Patient__…). Valeurs par défaut
/// sûres : service FERMÉ au public, écoute sur l'adresse locale seulement, aucun proxy de confiance. AUCUN secret ici : les deux clés
/// (chiffrement du téléphone, empreinte HMAC) sont lues dans des variables d'environnement dont seul le NOM est réglé ; la chaîne de
/// connexion de la base vient de la variable PHARMA_QARIB_CONNEXION (comme PHARMA_CLOUD_CONNEXION du central), sinon de ConnectionStrings:Patient (variable ConnectionStrings__Patient, hébergeur et Docker), jamais du dépôt.
/// </summary>
public sealed class OptionsPatient
{
    public const string Section = "Patient";

    /// <summary>Second verrou (plan D13) : faux à l'installation ; aucune route /api/patient n'est servie tant qu'il reste faux.</summary>
    public bool Ouvert { get; set; }

    public OptionsPublic Public { get; set; } = new();
    public List<string> ProxysDeConfiance { get; set; } = [];

    /// <summary>
    /// Vrai : le service est exposé SANS proxy inverse (les clients arrivent directement, l'adresse vue est la bonne). Faux (défaut) : en
    /// production (environnement autre que Development), le service refuse de démarrer si ProxysDeConfiance est vide, car derrière un proxy
    /// toutes les requêtes auraient la même adresse et les limites par IP frapperaient tout le monde à la fois.
    /// </summary>
    public bool ExposeSansProxy { get; set; }

    /// <summary>Origines (https://hote) acceptées en plus de l'hôte de la requête pour les requêtes qui modifient (contrôle de l'en-tête Origin).</summary>
    public List<string> OriginesAutorisees { get; set; } = [];

    public OptionsCles Cles { get; set; } = new();
    public OptionsSessions Sessions { get; set; } = new();
    public OptionsActivation Activation { get; set; } = new();
    public OptionsInactivite Inactivite { get; set; } = new();
    public OptionsTextes Textes { get; set; } = new();
    public OptionsSanctions Sanctions { get; set; } = new();
    public OptionsLimites Limites { get; set; } = new();
    public OptionsOrdonnances Ordonnances { get; set; } = new();
    public OptionsRelais Relais { get; set; } = new();
    public OptionsDemandes Demandes { get; set; } = new();

    /// <summary>Contrôle au démarrage (hors environnement Development) : liste de proxys de confiance obligatoire, ou ExposeSansProxy explicite.</summary>
    public IReadOnlyList<string> ControlerProxy(bool developpement) =>
        developpement || ExposeSansProxy || ProxysDeConfiance.Count > 0
            ? []
            : ["Patient:ProxysDeConfiance est vide en production : renseigner l'adresse du proxy inverse (sinon toutes les requêtes ont la même adresse et les limites par IP bloquent tout le monde). "
               + "Si le service est exposé SANS proxy, le déclarer explicitement avec Patient:ExposeSansProxy = true."];

    /// <summary>Réglages hors bornes : liste des refus (vide si tout va bien).</summary>
    public IReadOnlyList<string> Controler()
    {
        var e = new List<string>();
        if (Public.Port is < 0 or > 65535) e.Add("Patient:Public:Port hors bornes.");
        if (!System.Net.IPAddress.TryParse(Public.Adresse, out _)) e.Add("Patient:Public:Adresse invalide.");
        foreach (var p in ProxysDeConfiance)
            if (!System.Net.IPAddress.TryParse(p, out _)) e.Add("Patient:ProxysDeConfiance : adresse invalide.");
        if (Sessions.InactiviteJours is < 1 or > 365) e.Add("Patient:Sessions:InactiviteJours hors bornes (1 à 365).");
        if (Sessions.DureeMaxJours < Sessions.InactiviteJours || Sessions.DureeMaxJours > 730) e.Add("Patient:Sessions:DureeMaxJours hors bornes.");
        if (!Sessions.NomCookie.StartsWith("__Host-", StringComparison.Ordinal)) e.Add("Patient:Sessions:NomCookie doit commencer par « __Host- ».");
        if (Activation.ValiditeHeures is < 1 or > 720) e.Add("Patient:Activation:ValiditeHeures hors bornes (1 à 720).");
        if (Activation.ComptesNonActivesJours is < 1 or > 90) e.Add("Patient:Activation:ComptesNonActivesJours hors bornes (1 à 90).");
        if (Inactivite.ComptesJours is < 60 or > 3650) e.Add("Patient:Inactivite:ComptesJours hors bornes (60 à 3650).");
        if (Inactivite.PreavisJours < 1 || Inactivite.PreavisJours >= Inactivite.ComptesJours) e.Add("Patient:Inactivite:PreavisJours hors bornes.");
        if (string.IsNullOrWhiteSpace(Textes.VersionConditions) || string.IsNullOrWhiteSpace(Textes.VersionOrdonnance) || string.IsNullOrWhiteSpace(Textes.VersionAvertissement))
            e.Add("Patient:Textes : les trois versions sont obligatoires.");
        var s = Sanctions;
        if (s.SeuilRappel < 1 || s.SeuilDernierAvertissement <= s.SeuilRappel || s.SeuilCloture <= s.SeuilDernierAvertissement || s.SeuilCloture > 50)
            e.Add("Patient:Sanctions : il faut 1 <= SeuilRappel < SeuilDernierAvertissement < SeuilCloture <= 50.");
        if (s.PeriodeJours is < 1 or > 365) e.Add("Patient:Sanctions:PeriodeJours hors bornes (1 à 365).");
        if (s.BlocageClotureJours is < 1 or > 3650) e.Add("Patient:Sanctions:BlocageClotureJours hors bornes.");
        if (s.BlocageSignalementJours is < 1 or > 3650) e.Add("Patient:Sanctions:BlocageSignalementJours hors bornes.");
        var l = Limites;
        if (l.ParMinute < 1 || l.CreationsParHeure < 1 || l.CreationsParJour < 1 || l.CreationsParNumeroParHeure < 1 || l.GlobalParMinute < 1)
            e.Add("Patient:Limites : toutes les limites doivent être positives.");
        e.AddRange(Ordonnances.Controler());
        e.AddRange(Demandes.Controler());
        e.AddRange(Relais.Controler(Public.Port));
        return e;
    }
}

/// <summary>Port public (derrière le proxy inverse qui termine TLS).</summary>
public sealed class OptionsPublic
{
    public string Adresse { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5098;

    /// <summary>Adresse publique (ex. https://qarib.dz) pour le champ « type » des ProblemDetails ; vide : chemin relatif « /erreurs/… ».</summary>
    public string UrlPublique { get; set; } = "";
}

/// <summary>Noms des variables d'environnement qui portent les clés (base64, 32 octets chacune, différentes). Jamais les clés elles-mêmes.</summary>
public sealed class OptionsCles
{
    public string VariableChiffrement { get; set; } = "PHARMA_QARIB_CLE_CHIFFREMENT";
    public string VariableEmpreinte { get; set; } = "PHARMA_QARIB_CLE_EMPREINTE";
}

public sealed class OptionsSessions
{
    /// <summary>Une session non utilisée pendant ce nombre de jours expire (glissant).</summary>
    public int InactiviteJours { get; set; } = 30;

    /// <summary>Durée absolue d'une session, quelle que soit l'activité.</summary>
    public int DureeMaxJours { get; set; } = 90;

    /// <summary>Préfixe « __Host- » exigé : Secure, Path=/, sans Domain.</summary>
    public string NomCookie { get; set; } = "__Host-qarib_session";
}

public sealed class OptionsActivation
{
    /// <summary>Validité d'un code d'activation (QR à présenter au comptoir).</summary>
    public int ValiditeHeures { get; set; } = 48;

    /// <summary>Un compte jamais activé est effacé après ce nombre de jours.</summary>
    public int ComptesNonActivesJours { get; set; } = 7;
}

/// <summary>Plan § 13 Q1 : fermeture après 2 ans sans connexion, avec un message 30 jours avant.</summary>
public sealed class OptionsInactivite
{
    public int ComptesJours { get; set; } = 730;
    public int PreavisJours { get; set; } = 30;
}

/// <summary>Versions des textes acceptés (tracées avec chaque consentement). Une nouvelle version impose un nouveau consentement.</summary>
public sealed class OptionsTextes
{
    // Textes exacts dans Comptes/TextesConsentement.cs (empreinte SHA-256 tracée, script qarib 008) ; un texte changé exige une nouvelle version
    public string VersionConditions { get; set; } = Comptes.TextesConsentement.Version;
    public string VersionOrdonnance { get; set; } = Comptes.TextesConsentement.Version;
    public string VersionAvertissement { get; set; } = Comptes.TextesConsentement.Version;
}

/// <summary>Refus comptés et clôture (décisions T13 et T14, valeurs du plan ; réglables).</summary>
public sealed class OptionsSanctions
{
    /// <summary>Rappel au 3e refus compté (« encore 2 refus et votre compte sera fermé »).</summary>
    public int SeuilRappel { get; set; } = 3;

    /// <summary>Dernier avertissement au 4e refus.</summary>
    public int SeuilDernierAvertissement { get; set; } = 4;

    /// <summary>Clôture du compte au 5e refus dans la période.</summary>
    public int SeuilCloture { get; set; } = 5;

    public int PeriodeJours { get; set; } = 30;

    /// <summary>Numéro bloqué 1 an après une clôture.</summary>
    public int BlocageClotureJours { get; set; } = 365;

    /// <summary>Numéro bloqué 2 ans après un signalement confirmé.</summary>
    public int BlocageSignalementJours { get; set; } = 730;
}

/// <summary>Limites publiques, par adresse vue (IPv6 : préfixe /64), en mémoire du service.</summary>
public sealed class OptionsLimites
{
    public int ParMinute { get; set; } = 120;
    public int CreationsParHeure { get; set; } = 5;
    public int CreationsParJour { get; set; } = 20;
    public int CreationsParNumeroParHeure { get; set; } = 3;
    public int GlobalParMinute { get; set; } = 6000;
}

/// <summary>
/// Envoi des ordonnances (lot Q2). Les valeurs par défaut des limites par compte ne sont PAS fixées par le plan : elles sont proposées ici et
/// à confirmer par le titulaire. L'enveloppe chiffrée ne dépasse jamais 4 pages de 8 Mo (format v1 de l'enveloppe).
/// </summary>
/// <summary>
/// Premières demandes par un lien sécurisé (version légère, sous-lot 1f, 2026-12-10). Verrou PROPRE, fermé par défaut (décision du titulaire) :
/// fermé, les routes /demandes-tracodex répondent 503 « service_ferme » ; le verrou général Patient:Ouvert coupe toujours tout.
/// </summary>
public sealed class OptionsDemandes
{
    public bool Ouvertes { get; set; }

    /// <summary>Version du texte d'information accepté sur la page (gardée avec la demande).</summary>
    public string VersionTexte { get; set; } = "2026-12-10-1";

    /// <summary>Taille d'un morceau de la photo chiffrée (la page envoie des morceaux de cette taille ; 11 au plus pour 5 Mo).</summary>
    public int TailleMorceauMaxOctets { get; set; } = 512 * 1024;

    /// <summary>Consultations d'un lien par adresse et par heure.</summary>
    public int ConsultationsParHeure { get; set; } = 30;

    /// <summary>Dépôts (chacun est un essai de code) par adresse : par heure et par jour. En plus, 5 essais par lien puis blocage.</summary>
    public int DepotsParHeure { get; set; } = 10;
    public int DepotsParJour { get; set; } = 20;

    /// <summary>Un dépôt jamais terminé est effacé après ce nombre d'heures (le lien redevient utilisable s'il n'a pas expiré).</summary>
    public int DepotIncompletHeures { get; set; } = 2;

    /// <summary>Liens échus, annulés, bloqués ou utilisés, et demandes complètes jamais relevées : effacés après ce nombre de jours.</summary>
    public int ConservationJours { get; set; } = 7;

    /// <summary>Essais de code par lien avant blocage.</summary>
    public const int EssaisMax = 5;

    /// <summary>Taille maximale de l'enveloppe chiffrée de la photo : 5 Mio de photo + 124 octets (encadrement de page et en-tête de l'enveloppe).</summary>
    public const int EnveloppeMaxOctets = 5 * 1024 * 1024 + 124;

    public IReadOnlyList<string> Controler()
    {
        var e = new List<string>();
        if (string.IsNullOrWhiteSpace(VersionTexte) || !System.Text.RegularExpressions.Regex.IsMatch(VersionTexte, "^[A-Za-z0-9._-]{1,20}$")) e.Add("Patient:Demandes:VersionTexte invalide.");
        if (TailleMorceauMaxOctets is < 64 * 1024 or > 1024 * 1024 || (EnveloppeMaxOctets + TailleMorceauMaxOctets - 1) / TailleMorceauMaxOctets > 16)
            e.Add("Patient:Demandes:TailleMorceauMaxOctets hors bornes (de 512 Kio à 1 Mio conseillé ; 16 morceaux au plus pour 5 Mo).");
        if (ConsultationsParHeure < 1 || DepotsParHeure < 1 || DepotsParJour < DepotsParHeure) e.Add("Patient:Demandes : limites invalides.");
        if (DepotIncompletHeures is < 1 or > 48) e.Add("Patient:Demandes:DepotIncompletHeures hors bornes (1 à 48).");
        if (ConservationJours is < 1 or > 7) e.Add("Patient:Demandes:ConservationJours hors bornes (1 à 7).");
        return e;
    }
}

public sealed class OptionsOrdonnances
{
    /// <summary>Taille maximale d'un morceau reçu (la PWA envoie des morceaux de 512 Kio).</summary>
    public int TailleMorceauMaxOctets { get; set; } = 1024 * 1024;

    /// <summary>Ordonnances non terminées en même temps pour un compte (envois en cours compris). À confirmer.</summary>
    public int ActivesMax { get; set; } = 3;

    /// <summary>Ordonnances envoyées par compte et par jour glissant. À confirmer.</summary>
    public int ParJourMax { get; set; } = 10;

    /// <summary>Morceaux reçus par adresse et par minute (une photo de 4 pages en 3 enveloppes fait jusqu'à ~200 morceaux). À confirmer.</summary>
    public int MorceauxParMinute { get; set; } = 600;

    /// <summary>Un envoi jamais terminé est effacé après ce nombre d'heures.</summary>
    public int EnvoiIncompletHeures { get; set; } = 24;

    /// <summary>Les enveloppes chiffrées ne restent JAMAIS plus de ce nombre de jours (plan D12 : effacement à 7 jours au plus).</summary>
    public int EnveloppesJoursMax { get; set; } = 7;

    /// <summary>Un dossier terminé (et sa vue) est effacé après ce nombre de jours. Durée NON fixée par le plan : à confirmer.</summary>
    public int VueConservationJours { get; set; } = 30;

    /// <summary>Renvois de photo après « illisible » (plan § 13 Q5 : 2).</summary>
    public int RenvoisMax { get; set; } = 2;

    /// <summary>Taille maximale d'une enveloppe : 4 pages de 8 Mo + en-têtes (contenu : 1 + 4 × (5 + 8 Mo), plus 102 octets d'en-tête et 16 d'étiquette).</summary>
    public const int EnveloppeMaxOctets = 1 + 4 * (5 + 8 * 1024 * 1024) + 102 + 16;

    public const int EnveloppeMinOctets = 119;

    public IEnumerable<string> Controler()
    {
        if (TailleMorceauMaxOctets is < 16 * 1024 or > 4 * 1024 * 1024) yield return "Patient:Ordonnances:TailleMorceauMaxOctets hors bornes (16 Kio à 4 Mio).";
        if (ActivesMax is < 1 or > 20) yield return "Patient:Ordonnances:ActivesMax hors bornes (1 à 20).";
        if (ParJourMax is < 1 or > 200) yield return "Patient:Ordonnances:ParJourMax hors bornes (1 à 200).";
        if (MorceauxParMinute is < 10 or > 10_000) yield return "Patient:Ordonnances:MorceauxParMinute hors bornes.";
        if (EnvoiIncompletHeures is < 1 or > 72) yield return "Patient:Ordonnances:EnvoiIncompletHeures hors bornes (1 à 72).";
        if (EnveloppesJoursMax is < 1 or > 7) yield return "Patient:Ordonnances:EnveloppesJoursMax hors bornes (1 à 7 : les enveloppes ne restent jamais plus de 7 jours).";
        if (VueConservationJours is < 1 or > 365) yield return "Patient:Ordonnances:VueConservationJours hors bornes (1 à 365).";
        if (RenvoisMax is < 0 or > 2) yield return "Patient:Ordonnances:RenvoisMax hors bornes (0 à 2).";
        // Au plus 400 morceaux par enveloppe (contrainte de la base)
        if ((long)TailleMorceauMaxOctets * 400 < EnveloppeMaxOctets) yield return "Patient:Ordonnances:TailleMorceauMaxOctets trop petite : une enveloppe de taille maximale dépasserait 400 morceaux.";
    }
}

/// <summary>
/// Port PRIVÉ du relais (appelé seulement par le central) : TLS 1.2+, certificat client du central épinglé, signature du contenu. Fermé tant
/// qu'aucun certificat de serveur n'est réglé. Aucun secret ici : le mot de passe du PFX vient d'une variable d'environnement.
/// </summary>
public sealed class OptionsRelais
{
    public string Adresse { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5099;

    /// <summary>Certificat TLS du port de relais (fichier PFX). Vide : port de relais fermé.</summary>
    public string CertificatServeur { get; set; } = "";

    /// <summary>Nom de la variable d'environnement qui porte le mot de passe du PFX (jamais le mot de passe lui-même).</summary>
    public string VariableMotDePasse { get; set; } = "QARIB_PATIENT_RELAIS_CERTIFICAT_MDP";

    /// <summary>Empreintes SHA-256 (hexadécimal, deux-points tolérés) des certificats clients du central acceptés : courante et suivante. Vide : tout refusé.</summary>
    public List<string> EmpreintesClients { get; set; } = [];

    /// <summary>Clés publiques de signature du central : SubjectPublicKeyInfo ECDSA P-256 en base64 ; Role « principale » ou « secours ».</summary>
    public List<OptionsClePublique> ClesPubliques { get; set; } = [];

    /// <summary>Écart de date toléré entre l'heure signée et l'heure du service (minutes), dans les deux sens.</summary>
    public int FenetreMinutes { get; set; } = 5;

    public int AppelsParMinute { get; set; } = 600;
    public int ElementsParReleveMax { get; set; } = 100;
    public int EvenementsParLotMax { get; set; } = 500;
    public int OfficinesMax { get; set; } = 20_000;
    public int CorpsMaxOctets { get; set; } = 8 * 1024 * 1024;

    /// <summary>Faux : GET /sante exige aussi le certificat client épinglé. Vrai : réponse sans certificat (supervision de l'hébergeur).</summary>
    public bool SanteSansCertificat { get; set; }

    public IEnumerable<string> Controler(int portPublic)
    {
        if (Port is < 0 or > 65535) yield return "Patient:Relais:Port hors bornes.";
        if (Port != 0 && Port == portPublic) yield return "Patient:Relais:Port doit différer du port public.";
        if (!System.Net.IPAddress.TryParse(Adresse, out _)) yield return "Patient:Relais:Adresse invalide.";
        if (FenetreMinutes is < 1 or > 60) yield return "Patient:Relais:FenetreMinutes hors bornes (1 à 60).";
        if (AppelsParMinute is < 1 or > 100_000) yield return "Patient:Relais:AppelsParMinute hors bornes.";
        if (ElementsParReleveMax is < 1 or > 1000) yield return "Patient:Relais:ElementsParReleveMax hors bornes (1 à 1000).";
        if (EvenementsParLotMax is < 1 or > 5000) yield return "Patient:Relais:EvenementsParLotMax hors bornes (1 à 5000).";
        if (OfficinesMax is < 1 or > 100_000) yield return "Patient:Relais:OfficinesMax hors bornes.";
        if (CorpsMaxOctets is < 1024 or > 64 * 1024 * 1024) yield return "Patient:Relais:CorpsMaxOctets hors bornes (1 Ko à 64 Mo).";
    }
}

/// <summary>Clé publique de signature : Cle = SubjectPublicKeyInfo en base64 ; Id facultatif, contrôlé s'il est donné ; Role : principale | secours.</summary>
public sealed class OptionsClePublique
{
    public string? Id { get; set; }
    public string Cle { get; set; } = "";
    public string Role { get; set; } = "principale";
}
