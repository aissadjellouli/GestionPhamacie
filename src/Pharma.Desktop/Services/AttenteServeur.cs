using System.Net.Http;

namespace Pharma.Desktop.Services;

/// <summary>
/// Attente du serveur au lancement du poste (2026-12-02, « le poste attend l'API ») : tant que l'API de l'officine ne répond pas (PC serveur
/// encore en démarrage, service relancé), le poste affiche « Connexion au serveur… » au lieu d'ouvrir ses écrans sur des erreurs.
/// Il interroge /api/healthcheck chaque seconde ; toute réponse HTTP (même 503 « serveur écarté » ou « restauration ») veut dire que
/// l'API est démarrée : la suite (bascule, message) est l'affaire des écrans. Au-delà du délai (3 minutes par défaut depuis le 2026-12-07, réglable dans poste.json,
/// DelaiAttenteServeurSecondes), ou sur « Ouvrir sans attendre », le poste ouvre ses écrans comme avant : bandeau « Serveur injoignable »
/// et bascule sur le 2e serveur si elle est réglée.
/// </summary>
public sealed class AttenteServeur
{
    public static readonly TimeSpan DelaiParDefaut = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan Pas = TimeSpan.FromSeconds(1);

    /// <summary>Délai d'attente réglé (10 à 600 s), ou 3 minutes.</summary>
    public static TimeSpan Delai(ReglagesPoste.Valeurs v) =>
        v.DelaiAttenteServeurSecondes is int s ? TimeSpan.FromSeconds(Math.Clamp(s, 10, 600)) : DelaiParDefaut;

    /// <summary>
    /// État du serveur montré par la barre du bas pendant l'attente (2026-12-07, demande du titulaire) : tant que le poste attend encore l'API (« Connexion au serveur… »),
    /// un serveur qui ne répond pas n'est pas annoncé « injoignable » : l'état reste indéterminé. Le rouge ne vient qu'après le délai ou
    /// « Ouvrir sans attendre ».
    /// </summary>
    public static bool? EtatAffiche(bool joignable, bool demarragePret) => joignable ? true : demarragePret ? false : null;

    /// <summary>
    /// Règle pure : interroge la sonde jusqu'à une réponse, l'abandon demandé ou la fin du délai. Vrai si le serveur a répondu.
    /// </summary>
    public static async Task<bool> AttendreAsync(Func<CancellationToken, Task<bool>> sonde, TimeSpan delai, TimeSpan pas, TimeProvider horloge,
        Action<TimeSpan>? ecoule, CancellationToken ct)
    {
        var debut = horloge.GetTimestamp();
        while (!ct.IsCancellationRequested)
        {
            bool repond;
            try { repond = await sonde(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
            if (repond) return true;
            var passe = horloge.GetElapsedTime(debut);
            ecoule?.Invoke(passe);
            if (passe >= delai) return false;
            try { await Task.Delay(pas, horloge, ct); }
            catch (OperationCanceledException) { return false; }
        }
        return false;
    }

    /// <summary>Sonde HTTP : vrai pour toute réponse du serveur, faux s'il est injoignable (connexion refusée, délai de 3 s, erreur réseau).</summary>
    public static Func<CancellationToken, Task<bool>> SondeHttp(HttpClient http, AdresseApiCourante adresse) => async ct =>
    {
        try
        {
            using var minuterie = CancellationTokenSource.CreateLinkedTokenSource(ct);
            minuterie.CancelAfter(TimeSpan.FromSeconds(3));
            using var reponse = await http.GetAsync(new Uri(adresse.Actuelle, "api/healthcheck"), minuterie.Token);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.IO.IOException) { return false; }
    };
}

/// <summary>
/// État du lancement du poste, lu par Routes.razor : « Pret » quand l'API a répondu, quand le délai est passé ou quand l'utilisateur ouvre
/// sans attendre. Les tâches qui parlent au serveur en continu (écoute de la caisse) ne démarrent qu'à ce moment.
/// </summary>
public sealed class DemarragePoste(Func<CancellationToken, Task<bool>> sonde, TimeSpan delai, Action aOuvrir, TimeProvider? horloge = null)
{
    private readonly CancellationTokenSource abandon = new();
    private int ouvert;

    public bool Pret { get; private set; }
    /// <summary>Vrai si les écrans se sont ouverts sans réponse du serveur (délai passé ou « Ouvrir sans attendre »).</summary>
    public bool SansReponse { get; private set; }
    public TimeSpan Ecoule { get; private set; }
    public TimeSpan Delai => delai;
    public event Action? Change;

    public async Task LancerAsync()
    {
        var repond = await AttenteServeur.AttendreAsync(sonde, delai, AttenteServeur.Pas, horloge ?? TimeProvider.System,
            e => { Ecoule = e; Change?.Invoke(); }, abandon.Token);
        Ouvrir(sansReponse: !repond);
    }

    /// <summary>« Ouvrir sans attendre » : les écrans s'ouvrent tout de suite (bandeau « Serveur injoignable » si besoin).</summary>
    public void OuvrirSansAttendre()
    {
        abandon.Cancel();
        Ouvrir(sansReponse: true);
    }

    private void Ouvrir(bool sansReponse)
    {
        if (Interlocked.Exchange(ref ouvert, 1) == 1) return;
        SansReponse = sansReponse;
        Pret = true;
        aOuvrir();
        Change?.Invoke();
    }
}
