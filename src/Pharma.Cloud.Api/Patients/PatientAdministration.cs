using Microsoft.Extensions.Configuration;

namespace Pharma.Cloud.Api.Patients;

/// <summary>
/// Commandes d'administration du relais vers le service patient (lot C5), sans base de données :
///   --patient-cle generer         crée la paire ECDSA P-256 de signature du relais (clé privée chiffrée dans le dossier des clés, jamais remplacée) et affiche la clé
///                                 publique à recopier dans <c>Patient:Relais:ClesPubliques</c> du service patient ;
///   --patient-cle afficher        affiche l'identifiant et la clé publique du fichier existant ;
///   --patient-cle certificat [--noms a] [--sortie fichier.pfx]
///                                 crée le certificat client du central (auto-signé, ECDSA P-256, 3 ans) et affiche son empreinte SHA-256 à épingler dans
///                                 <c>Patient:Relais:EmpreintesClients</c> du service patient.
/// Le mot de passe du serveur central protège la clé et le PFX ; rien n'est écrit dans le dépôt.
/// </summary>
public static class PatientAdministration
{
    public static readonly string[] Commandes = ["--patient-cle"];

    public static bool Concerne(string commande) => Commandes.Contains(commande);

    public static IConfiguration LireConfiguration() =>
        new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory).AddJsonFile("appsettings.json", optional: true).AddEnvironmentVariables().Build();

    public static OptionsRelaisPatient LireOptions(IConfiguration configuration) =>
        configuration.GetSection(OptionsRelaisPatient.Section).Get<OptionsRelaisPatient>() ?? new OptionsRelaisPatient();

    public static int Executer(string[] args, string dossierCentral, Func<string> motDePasse, IConfiguration configuration, TextWriter sortie)
    {
        var options = LireOptions(configuration);
        var dossierCles = CleSignatureRelais.Dossier(Option(args, "--dossier-cles") ?? options.DossierCles, dossierCentral);
        var action = args.Length > 1 ? args[1] : throw new ArgumentException("Attendu : --patient-cle generer|afficher|certificat.");
        switch (action)
        {
            case "generer":
                {
                    using var cle = CleSignatureRelais.Generer(dossierCles, motDePasse());
                    sortie.WriteLine($"Clé de signature du relais créée : {CleSignatureRelais.Chemin(dossierCles)} (chiffrée par le mot de passe du serveur central ; à sauvegarder hors ligne).");
                    Afficher(cle, sortie);
                    return 0;
                }
            case "afficher":
                {
                    using var cle = CleSignatureRelais.Charger(dossierCles, motDePasse()) ?? throw new InvalidOperationException($"Aucune clé de signature du relais dans {dossierCles} : --patient-cle generer.");
                    Afficher(cle, sortie);
                    return 0;
                }
            case "certificat":
                {
                    var nom = (Option(args, "--noms") ?? "central-tracodex").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
                    var chemin = Option(args, "--sortie") ?? Path.Combine(dossierCentral, "patient-client.pfx");
                    var empreinte = Vitrine.CertificatClientVitrine.Creer(chemin, motDePasse(), nom, TimeProvider.System.GetUtcNow());
                    sortie.WriteLine($"Certificat client créé : {chemin} (3 ans, protégé par le mot de passe du serveur central).");
                    sortie.WriteLine($"Empreinte SHA-256 à épingler dans Patient:Relais:EmpreintesClients du service patient : {empreinte}");
                    sortie.WriteLine($"Réglages du central : Patient:Relais:CertificatClient = {chemin} ; variable d'environnement {OptionsRelaisPatient.VariableMotDePasseParDefaut} = mot de passe du PFX.");
                    return 0;
                }
            default:
                throw new ArgumentException("Action inconnue : " + action + ". Attendu : generer, afficher ou certificat.");
        }
    }

    private static void Afficher(CleSignatureRelais cle, TextWriter sortie)
    {
        sortie.WriteLine($"Identifiant de la clé : {cle.Id}");
        sortie.WriteLine($"À recopier dans Patient:Relais:ClesPubliques du service patient : {{ \"Id\": \"{cle.Id}\", \"Cle\": \"{cle.PubliqueBase64}\", \"Role\": \"principale\" }}");
    }

    private static string? Option(string[] args, string nom)
    {
        var i = Array.IndexOf(args, nom);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
