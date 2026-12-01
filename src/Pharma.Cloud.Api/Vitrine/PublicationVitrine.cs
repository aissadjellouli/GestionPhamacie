using Pharma.Cloud.Api.Depart;
using System.Security.Cryptography;
using Npgsql;

namespace Pharma.Cloud.Api.Vitrine;

/// <summary>
/// Service de publication « Tracodex Qarib » de l'API centrale (lot C2) : toutes les 15 secondes (pas de reprise de 1 minute respecté) il confie un passage à
/// <see cref="MoteurPublicationVitrine"/> (cycle de 5 minutes, envoi si l'empreinte change, battement de 60 minutes, reprise après
/// échec, aucun nouvel essai après un refus 4xx) et, une fois par jour, purge le journal des envois (92 jours).
/// INACTIF sans adresse configurée (<c>Vitrine:Publication:Adresse</c>) : il n'ouvre alors aucune connexion et ne lit pas la base.
/// Jamais bloquant : le démarrage de l'API n'attend pas la publication ; toute erreur est journalisée (sans donnée reçue ni secret) et
/// l'essai reprend au passage suivant. Une configuration invalide (certificat illisible, adresse non https) désactive le service avec
/// un message d'erreur au démarrage, sans empêcher l'API centrale de servir les officines.
/// </summary>
public sealed class PublicationVitrine(OptionsPublicationVitrine options, IDepotVitrine depot, Func<IClientVitrine> fabriqueClient,
    Func<CleSignatureVitrine?> chargerCle, TimeProvider temps, ILogger<PublicationVitrine> journal, SignalPublicationVitrine? signal = null,
    Func<IEnvoiCourriel?>? courriel = null) : BackgroundService
{
    public static readonly TimeSpan Pas = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan IntervallePurge = TimeSpan.FromHours(24);
    public static readonly TimeSpan NouvelEssaiPurge = TimeSpan.FromHours(1);
    public const int JoursJournal = 92;

    private CleSignatureVitrine? cle;

    /// <summary>Pas du service (remplaçable par les tests).</summary>
    public TimeSpan PasDuService { get; init; } = Pas;

    /// <summary>Vrai une fois la configuration reconnue valide et le service lancé (tests, journal).</summary>
    public bool EstActif { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();   // le démarrage de l'hôte n'attend pas la publication
        var surveillance = new SurveillancePublication(depot, courriel ?? (() => null), temps, journal);
        if (!options.Active)
        {
            await surveillance.PasserAsync(adresseReglee: false, force: true, stoppingToken);   // publication non réglée : l'alerte « arret » ne s'applique pas
            journal.LogInformation("Publication Tracodex Qarib inactive : {Section}:Adresse non renseignée (aucun envoi vers la vitrine)", OptionsPublicationVitrine.Section);
            return;
        }
        IClientVitrine client;
        await surveillance.PasserAsync(adresseReglee: true, force: true, stoppingToken);   // adresse réglée : si le service ne démarre pas, l'alerte « arret » s'applique
        try
        {
            options.Verifier();
            client = fabriqueClient();
        }
        catch (Exception e) when (e is InvalidOperationException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            journal.LogError("Publication Tracodex Qarib désactivée : configuration refusée ({Type} : {Message}) ; corriger puis redémarrer l'API centrale", e.GetType().Name, e.Message);
            return;
        }
        EstActif = true;
        try
        {
            var moteur = new MoteurPublicationVitrine(depot, client, ClePourEnvoi, options, temps, journal);
            journal.LogInformation("Publication Tracodex Qarib active : cycle {Cycle} min, battement {Battement} min", options.CycleMinutes, options.BattementMinutes);
            var prochainePurge = DateTimeOffset.MinValue;
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (signal?.Consommer() == true)
                    {
                        journal.LogInformation("Vitrine : un lot reçu touche les tables de la vitrine, recalcul de l'instantané sans attendre le cycle");
                        moteur.Reveiller();
                    }
                    await moteur.PasserAsync(stoppingToken);
                    await surveillance.PasserAsync(adresseReglee: true, force: false, stoppingToken);
                    prochainePurge = await PurgerSiBesoinAsync(prochainePurge, stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Ne devrait pas arriver (le moteur rattrape les pannes connues) : un passage raté ne tue jamais le service
                    journal.LogError("Publication Tracodex Qarib : passage en erreur inattendue ({Type}), reprise au passage suivant", e.GetType().Name);
                }
                if (signal is null) await Task.Delay(PasDuService, temps, stoppingToken);
                else await signal.AttendreAsync(PasDuService, temps, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // arrêt de l'API
        }
        finally
        {
            (client as IDisposable)?.Dispose();
            cle?.Dispose();
        }
    }

    /// <summary>Clé chargée une fois ; si le fichier n'existe pas encore (clé générée plus tard), elle est cherchée à chaque passage.</summary>
    private CleSignatureVitrine? ClePourEnvoi()
    {
        if (cle is not null) return cle;
        try
        {
            cle = chargerCle();
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            journal.LogError("Publication Tracodex Qarib : clé de signature illisible ({Type}) ; aucun envoi", e.GetType().Name);
        }
        return cle;
    }

    private async Task<DateTimeOffset> PurgerSiBesoinAsync(DateTimeOffset prochaine, CancellationToken ct)
    {
        var maintenant = temps.GetUtcNow();
        if (maintenant < prochaine) return prochaine;
        try
        {
            var n = await depot.PurgerAsync(JoursJournal, ct);
            journal.LogInformation("Journal des envois à la vitrine : {Nombre} envoi(s) de plus de {Jours} jours purgé(s)", n, JoursJournal);
            return maintenant + IntervallePurge;
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            journal.LogWarning("Journal des envois à la vitrine : purge impossible ({Type} {Code}), nouvel essai dans {Heures} h", e.GetType().Name,
                (e as PostgresException)?.SqlState, (int)NouvelEssaiPurge.TotalHours);
            return maintenant + NouvelEssaiPurge;
        }
    }
}
