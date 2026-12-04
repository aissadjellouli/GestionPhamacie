namespace Pharma.Cloud.Api.Patients;

/// <summary>
/// Réglages du relais vers le service patient « Tracodex Qarib » (section « Patient:Relais » du appsettings.json ou variables « Patient__Relais__… »). Aucun
/// secret ici : le mot de passe du certificat client est lu dans la variable d'environnement dont le NOM est donné par <see cref="VariableMotDePasseCertificat"/>.
/// Sans <see cref="Adresse"/>, le relais, les minuteurs et la purge sont INACTIFS (installation par défaut : l'API centrale ne contacte jamais le service patient).
/// Connexions initiées par le central seulement ; le service patient n'appelle jamais le central.
/// </summary>
public sealed class OptionsRelaisPatient
{
    public const string Section = "Patient:Relais";
    public const string DossierClesParDefaut = "cles-patient";
    public const string VariableMotDePasseParDefaut = "TRACODEX_PATIENT_CLIENT_MDP";

    /// <summary>Adresse du port de relais du service patient (ex. « https://10.0.0.7:5099 ») ; vide : tout est inactif.</summary>
    public string? Adresse { get; set; }

    /// <summary>Fichier PFX du certificat client du central (son empreinte est épinglée dans <c>Patient:Relais:EmpreintesClients</c> du service patient).</summary>
    public string? CertificatClient { get; set; }

    /// <summary>NOM de la variable d'environnement qui porte le mot de passe du PFX (jamais le mot de passe lui-même).</summary>
    public string VariableMotDePasseCertificat { get; set; } = VariableMotDePasseParDefaut;

    /// <summary>Empreinte SHA-256 (hexadécimal, deux-points tolérés) du certificat TLS du port de relais ; vide : validation du système.</summary>
    public string? EmpreinteServeur { get; set; }

    /// <summary>Dossier de la clé de signature du relais (hors dépôt) ; vide : sous-dossier « cles-patient » du dossier du serveur central.</summary>
    public string? DossierCles { get; set; }

    /// <summary>Relève des dépôts des patients (secondes) : 2.</summary>
    public int ReleveSecondes { get; set; } = 2;

    /// <summary>Éléments relevés ou événements envoyés par appel (au plus 100).</summary>
    public int ElementsParAppel { get; set; } = 100;

    /// <summary>Annuaire des officines : renvoyé au service s'il a changé, et au plus tous les N minutes sans changement (battement).</summary>
    public int AnnuaireBattementMinutes { get; set; } = 60;

    /// <summary>Contrôle de changement de l'annuaire (minutes).</summary>
    public int AnnuaireCycleMinutes { get; set; } = 5;

    /// <summary>Minuteurs des dossiers (<c>cloud_patient_minuteurs</c>) : toutes les N secondes (60).</summary>
    public int MinuteursSecondes { get; set; } = 60;

    /// <summary>Conservation (<c>cloud_patient_purger</c>) : toutes les N heures (24).</summary>
    public int PurgeHeures { get; set; } = 24;

    /// <summary>Délai d'attente d'un appel au service patient (secondes).</summary>
    public int DelaiAppelSecondes { get; set; } = 30;

    /// <summary>Taille maximale d'une enveloppe téléchargée (octets) : 40 000 000, comme le contrôle de la base.</summary>
    public long EnveloppeMaxOctets { get; set; } = 40_000_000;

    /// <summary>Le relais est actif seulement si une adresse est renseignée.</summary>
    public bool Active => !string.IsNullOrWhiteSpace(Adresse);

    public void Verifier()
    {
        if (ReleveSecondes is < 1 or > 60) throw new InvalidOperationException("Patient:Relais:ReleveSecondes : de 1 à 60.");
        if (ElementsParAppel is < 1 or > 100) throw new InvalidOperationException("Patient:Relais:ElementsParAppel : de 1 à 100.");
        if (AnnuaireCycleMinutes is < 1 or > 60) throw new InvalidOperationException("Patient:Relais:AnnuaireCycleMinutes : de 1 à 60.");
        if (AnnuaireBattementMinutes < AnnuaireCycleMinutes || AnnuaireBattementMinutes > 720) throw new InvalidOperationException("Patient:Relais:AnnuaireBattementMinutes : du cycle à 720 minutes.");
        if (MinuteursSecondes is < 5 or > 600) throw new InvalidOperationException("Patient:Relais:MinuteursSecondes : de 5 à 600.");
        if (PurgeHeures is < 1 or > 168) throw new InvalidOperationException("Patient:Relais:PurgeHeures : de 1 à 168.");
        if (DelaiAppelSecondes is < 5 or > 300) throw new InvalidOperationException("Patient:Relais:DelaiAppelSecondes : de 5 à 300.");
        if (EnveloppeMaxOctets is < 1_000_000 or > 40_000_000) throw new InvalidOperationException("Patient:Relais:EnveloppeMaxOctets : de 1 000 000 à 40 000 000.");
        if (!Active) return;
        if (!Uri.TryCreate(Adresse, UriKind.Absolute, out var adresse)) throw new InvalidOperationException("Patient:Relais:Adresse : adresse absolue attendue.");
        if (adresse.Scheme != Uri.UriSchemeHttps) throw new InvalidOperationException("Patient:Relais:Adresse : https exigé (certificat client).");
    }
}
