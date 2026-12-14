using Pharma.Patient.Donnees;

namespace Pharma.Patient.Comptes;

/// <summary>
/// Au démarrage : enregistre les textes exacts des consentements des versions réglées (script qarib 008). Un texte changé sans nouvelle version
/// empêche le démarrage (exception) : jamais de consentement tracé contre un texte autre que celui montré.
/// </summary>
public sealed class EnregistrementTextesConsentement(DepotPatient depot, OptionsPatient options, ILogger<EnregistrementTextesConsentement> journal) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await depot.EnregistrerTextesConsentementAsync(options.Textes, cancellationToken);
        journal.LogInformation("Textes des consentements enregistrés (versions {Conditions}, {Ordonnance}, {Avertissement})",
            options.Textes.VersionConditions, options.Textes.VersionOrdonnance, options.Textes.VersionAvertissement);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
