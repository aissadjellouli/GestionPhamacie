using System.Security.Cryptography;
using Npgsql;

namespace Pharma.Cloud.Api.Patients;

/// <summary>
/// Crée UNE fois le service de relais (certificat client, clé de signature) pour le moteur de fond et pour les routes des postes qui ont besoin du service patient
/// (lecture et confirmation d'un QR d'activation). Null si le relais n'est pas configuré (<c>Patient:Relais:Adresse</c> vide) ou si la clé de signature est absente ;
/// une configuration invalide lève une exception (InvalidOperationException, CryptographicException, IOException) que l'appelant journalise.
/// </summary>
public sealed class FournisseurRelaisPatient(OptionsRelaisPatient options, IDepotRelaisPatient depot, TimeProvider temps, ILoggerFactory journaux, string dossierCentral, string motDePasseServeur)
{
    private readonly Lazy<ServiceRelaisPatient?> service = new(() => Creer(options, depot, temps, journaux, dossierCentral, motDePasseServeur), LazyThreadSafetyMode.ExecutionAndPublication);

    public bool Configure => options.Active;

    public ServiceRelaisPatient? Obtenir() => service.Value;

    /// <summary>Comme <see cref="Obtenir"/>, mais une configuration invalide rend null (les routes répondent « service absent »).</summary>
    public ServiceRelaisPatient? ObtenirOuNull()
    {
        try { return service.Value; }
        catch (Exception e) when (e is InvalidOperationException or CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static ServiceRelaisPatient? Creer(OptionsRelaisPatient o, IDepotRelaisPatient depot, TimeProvider temps, ILoggerFactory journaux, string dossierCentral, string motDePasse)
    {
        if (!o.Active) return null;
        o.Verifier();
        var cle = CleSignatureRelais.Charger(CleSignatureRelais.Dossier(o.DossierCles, dossierCentral), motDePasse);
        if (cle is null) return null;
        var client = ClientRelaisPatient.Creer(o, Pharma.Shared.NomsProduit.Variable(o.VariableMotDePasseCertificat), cle, temps);
        return new ServiceRelaisPatient(o, depot, client, temps, journaux.CreateLogger<ServiceRelaisPatient>());
    }
}
