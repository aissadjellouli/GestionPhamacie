using System.Security.Cryptography;
using Npgsql;

namespace Pharma.Cloud.Api.Patients;

/// <summary>
/// Service de fond du relais vers le service patient (lot C5) : toutes les <c>ReleveSecondes</c> (2 s) un passage de <see cref="ServiceRelaisPatient"/> (relève, événements,
/// annuaire des officines). INACTIF sans adresse configurée (<c>Patient:Relais:Adresse</c>) : aucune connexion, aucune lecture de la base. Jamais bloquant : le démarrage
/// de l'API ne l'attend pas ; toute panne est journalisée (type et code seulement : aucune donnée reçue) et le passage reprend après une attente croissante (jusqu'à
/// 30 s). Une configuration invalide (certificat illisible, adresse non https, clé de signature absente) désactive le service avec un message d'erreur, sans empêcher
/// l'API centrale de servir les officines.
/// </summary>
public sealed class MoteurRelaisPatient(OptionsRelaisPatient options, Func<ServiceRelaisPatient?> fabrique, TimeProvider temps, ILogger<MoteurRelaisPatient> journal) : BackgroundService
{
    public static readonly TimeSpan AttenteMax = TimeSpan.FromSeconds(30);

    /// <summary>Vrai une fois la configuration reconnue valide et le service lancé (tests, journal).</summary>
    public bool EstActif { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();   // le démarrage de l'hôte n'attend pas le relais
        if (!options.Active)
        {
            journal.LogInformation("Relais patient inactif : {Section}:Adresse non renseignée (aucun appel au service patient)", OptionsRelaisPatient.Section);
            return;
        }
        ServiceRelaisPatient? service;
        try
        {
            options.Verifier();
            service = fabrique();
        }
        catch (Exception e) when (e is InvalidOperationException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            journal.LogError("Relais patient désactivé : configuration refusée ({Type} : {Message}) ; corriger puis redémarrer l'API centrale", e.GetType().Name, e.Message);
            return;
        }
        if (service is null)
        {
            journal.LogError("Relais patient désactivé : clé de signature absente (créer la clé avec --patient-cle generer) ; corriger puis redémarrer l'API centrale");
            return;
        }
        EstActif = true;
        journal.LogInformation("Relais patient actif : relève toutes les {Secondes} s", options.ReleveSecondes);
        var echecs = 0;
        var annuaireEnvoye = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            var attente = TimeSpan.FromSeconds(options.ReleveSecondes);
            try
            {
                if (!annuaireEnvoye) annuaireEnvoye = await service.AnnuaireSiBesoinAsync(true, stoppingToken) || annuaireEnvoye;
                await service.PasserAsync(stoppingToken);
                if (echecs > 0) journal.LogInformation("Relais patient : service de nouveau joignable");
                echecs = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e) when (e is RelaisPatientException or NpgsqlException or InvalidOperationException or TimeoutException or IOException)
            {
                echecs++;
                attente = TimeSpan.FromSeconds(Math.Min(AttenteMax.TotalSeconds, options.ReleveSecondes * Math.Pow(2, Math.Min(echecs, 5))));
                // Premier échec, puis un rappel toutes les 30 pannes : le journal ne se remplit pas pendant une longue indisponibilité
                if (echecs == 1 || echecs % 30 == 0)
                    journal.LogWarning("Relais patient : passage en échec ({Type} {Code}), {Echecs} échec(s) de suite, nouvel essai dans {Secondes} s", e.GetType().Name,
                        e is RelaisPatientException r ? r.Code : (e as PostgresException)?.SqlState, echecs, (int)attente.TotalSeconds);
            }
            try
            {
                await Task.Delay(attente, temps, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}

/// <summary>
/// Minuteurs et conservation des dossiers d'ordonnance (lot C5, scripts centraux 092) : <c>cloud_patient_minuteurs()</c> chaque minute (30 min du choix courant, 15 min de
/// proposition, 30 min de confirmation, expirations, photos de 7 jours) et <c>cloud_patient_purger()</c> chaque jour. INACTIF sans adresse du relais configurée
/// (<c>Patient:Relais:Adresse</c>). Jamais bloquant ; toute erreur est journalisée sans donnée de santé et reprise au passage suivant.
/// </summary>
public sealed class MinuteursPatient(OptionsRelaisPatient options, IDepotRelaisPatient depot, TimeProvider temps, ILogger<MinuteursPatient> journal) : BackgroundService
{
    /// <summary>Vrai une fois le service lancé.</summary>
    public bool EstActif { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        if (!options.Active)
        {
            journal.LogInformation("Minuteurs des ordonnances Qarib inactifs : {Section}:Adresse non renseignée", OptionsRelaisPatient.Section);
            return;
        }
        EstActif = true;
        var prochainePurge = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PasserAsync(stoppingToken);
                prochainePurge = await PurgerSiBesoinAsync(prochainePurge, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
            {
                journal.LogWarning("Minuteurs des ordonnances Qarib : passage en échec ({Type} {Code}), reprise au passage suivant", e.GetType().Name, (e as PostgresException)?.SqlState);
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(options.MinuteursSecondes), temps, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>Un passage des minuteurs : nombre d'actions faites (la base journalise ses propres erreurs, sans donnée de santé).</summary>
    public async Task<int> PasserAsync(CancellationToken ct)
    {
        var actions = await depot.MinuteursAsync(ct);
        var faites = actions.Where(a => a.Action != "erreurs").Sum(a => a.Nombre);
        var erreurs = actions.Where(a => a.Action == "erreurs").Sum(a => a.Nombre);
        if (faites > 0) journal.LogInformation("Minuteurs des ordonnances Qarib : {Actions} action(s) ({Detail})", faites,
            string.Join(", ", actions.Where(a => a.Action != "erreurs" && a.Nombre > 0).Select(a => $"{a.Action} {a.Nombre}")));
        if (erreurs > 0) journal.LogWarning("Minuteurs des ordonnances Qarib : {Erreurs} dossier(s) en erreur (voir le journal de sécurité)", erreurs);
        return faites;
    }

    private async Task<DateTimeOffset> PurgerSiBesoinAsync(DateTimeOffset prochaine, CancellationToken ct)
    {
        var maintenant = temps.GetUtcNow();
        if (maintenant < prochaine) return prochaine;
        var purges = await depot.PurgerAsync(ct);
        journal.LogInformation("Conservation des ordonnances Qarib : {Elements}", string.Join(", ", purges.Where(p => p.Nombre > 0).Select(p => $"{p.Element} {p.Nombre}")) is { Length: > 0 } d ? d : "rien à effacer");
        return maintenant.AddHours(options.PurgeHeures);
    }
}
