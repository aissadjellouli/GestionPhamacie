namespace Pharma.Cloud.Api.Vitrine;

/// <summary>
/// Réglages de la publication vers le service vitrine « Tracodex Qarib » (section « Vitrine:Publication » du appsettings.json ou variables
/// « Vitrine__Publication__… »). Aucun secret ici : le mot de passe du certificat client est lu dans la variable d'environnement dont
/// le NOM est donné par <see cref="VariableMotDePasseCertificat"/>. Sans <see cref="Adresse"/>, le service de publication est inactif
/// (installation par défaut : l'API centrale ne contacte jamais la vitrine).
/// </summary>
public sealed class OptionsPublicationVitrine
{
    public const string Section = "Vitrine:Publication";
    public const string DossierClesParDefaut = "cles-vitrine";
    public const string VariableMotDePasseParDefaut = "TRACODEX_VITRINE_CLIENT_MDP";

    /// <summary>Adresse du port d'ingestion de la vitrine (ex. « https://10.0.0.5:5097 ») ; vide : service inactif.</summary>
    public string? Adresse { get; set; }

    /// <summary>Fichier PFX du certificat client du central (son empreinte est épinglée dans <c>Vitrine:Ingestion:EmpreintesClients</c> de la vitrine).</summary>
    public string? CertificatClient { get; set; }

    /// <summary>NOM de la variable d'environnement qui porte le mot de passe du PFX (jamais le mot de passe lui-même).</summary>
    public string VariableMotDePasseCertificat { get; set; } = VariableMotDePasseParDefaut;

    /// <summary>Empreinte SHA-256 (hexadécimal, deux-points tolérés) du certificat TLS du port d'ingestion ; vide : validation du système.</summary>
    public string? EmpreinteServeur { get; set; }

    /// <summary>Dossier de la clé de signature (hors dépôt) ; vide : sous-dossier « cles-vitrine » du dossier du serveur central.</summary>
    public string? DossierCles { get; set; }

    /// <summary>Calcul de l'instantané et détection de changement (minutes) : 5 (décision Q3).</summary>
    public int CycleMinutes { get; set; } = 5;

    /// <summary>Envoi « battement » même sans changement (minutes) : 60 (décision Q3).</summary>
    public int BattementMinutes { get; set; } = 60;

    /// <summary>Anti-rebond d'un recalcul demandé par un lot de synchronisation (accord, retrait, fiche, horaires) : au plus un calcul toutes les N secondes (20).</summary>
    public int AntiRebondSecondes { get; set; } = 20;

    /// <summary>Un instantané en attente de reprise plus vieux que cela est abandonné et remplacé par un neuf (la vitrine refuse plus de 2 h).</summary>
    public int AttenteMaxMinutes { get; set; } = 60;

    /// <summary>Délai d'attente d'un envoi (secondes).</summary>
    public int DelaiEnvoiSecondes { get; set; } = 120;

    /// <summary>Le service est actif seulement si une adresse est renseignée.</summary>
    public bool Active => !string.IsNullOrWhiteSpace(Adresse);

    /// <summary>Reprise après un échec réseau, un 5xx, un 408 ou un 429 : nouvel essai du même instantané après 1, 2, 5, 10 minutes, puis à chaque cycle.</summary>
    public static readonly TimeSpan[] Reprises = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)];

    /// <summary>Contrôle des valeurs lues ; refuse une valeur absurde plutôt que de l'appliquer en silence.</summary>
    public void Verifier()
    {
        if (CycleMinutes is < 1 or > 60) throw new InvalidOperationException("Vitrine:Publication:CycleMinutes : de 1 à 60.");
        if (BattementMinutes < CycleMinutes || BattementMinutes > 720) throw new InvalidOperationException("Vitrine:Publication:BattementMinutes : du cycle à 720 minutes.");
        if (AntiRebondSecondes is < 1 or > 300) throw new InvalidOperationException("Vitrine:Publication:AntiRebondSecondes : de 1 à 300.");
        if (AttenteMaxMinutes is < 5 or > 90) throw new InvalidOperationException("Vitrine:Publication:AttenteMaxMinutes : de 5 à 90 (la vitrine refuse un instantané de plus de 2 h).");
        if (DelaiEnvoiSecondes is < 10 or > 600) throw new InvalidOperationException("Vitrine:Publication:DelaiEnvoiSecondes : de 10 à 600.");
        if (!Active) return;
        if (!Uri.TryCreate(Adresse, UriKind.Absolute, out var adresse)) throw new InvalidOperationException("Vitrine:Publication:Adresse : adresse absolue attendue.");
        if (adresse.Scheme != Uri.UriSchemeHttps) throw new InvalidOperationException("Vitrine:Publication:Adresse : https exigé (certificat client).");
    }
}
