using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Pharma.Desktop.Services;

/// <summary>
/// Écoute du flux d'événements du serveur (GET api/caisse/evenements, décision du titulaire du 2026-11-29) : ouverte tant qu'un employé
/// est connecté (ni super admin, ni Administration seulement), quel que soit l'écran. Chaque signal (attentes, dispo, compteurs) ne porte
/// AUCUNE donnée : les écrans abonnés à <see cref="Signal"/> relisent par les routes habituelles. Même client HTTP que le reste du poste
/// (preuve de poste, adresse courante après une bascule) ; la route a son propre délai (sans fin) et n'allume pas la barre de chargement
/// (<see cref="DelaisAppels"/>, <see cref="SuiviAppels"/>). Sans nouvelle ligne pendant <see cref="Silence"/> (le serveur en écrit une
/// toutes les 15 s), la connexion est tenue pour morte et rouverte. Coupée (réseau, API arrêtée, serveur en veille), elle est rouverte
/// après 1, 2, 5, 10 puis 30 s (plus un peu de hasard) ; pendant ce temps, les écrans gardent leur relecture régulière.
/// </summary>
public sealed class EcouteCaisse(HttpClient http, SessionPoste session, AdresseApiCourante? adresse = null) : IDisposable
{
    public const string Route = RegleEcoute.Route;
    public static readonly TimeSpan Silence = RegleEcoute.Silence;

    private readonly CancellationTokenSource arret = new();
    private CancellationTokenSource? connexion;
    private int demarre;
    private volatile bool actif;

    /// <summary>Signal reçu (sorte : attentes, dispo, compteurs), levé hors du fil de l'écran : passer par InvokeAsync.</summary>
    public event Action<string>? Signal;

    /// <summary>Flux ouvert et vivant : les écrans espacent leur relecture de secours (liste 60 s, barre 2 min).</summary>
    public bool Actif => actif;

    public void Demarrer()
    {
        if (Interlocked.Exchange(ref demarre, 1) == 1) return;
        // Employé changé, déconnecté ou reconnecté : la connexion en cours est refermée, la boucle rouvre avec le nouveau jeton
        session.Changee += SurSession;
        // Bascule vers le 2e serveur : le flux ouvert sur l'ancien serveur est refermé et rouvert sur le nouveau
        if (adresse is not null) adresse.Changee += Rouvrir;
        _ = BouclerAsync(arret.Token);
    }

    private string? jetonOuvert;

    // Session : rouverte seulement si l'employé (son jeton) change, pas aux droits ou à l'affichage chargés ensuite
    private void SurSession()
    {
        if (session.EstConnecte && session.Jeton == jetonOuvert) return;
        Rouvrir();
    }

    private void Rouvrir()
    {
        try { connexion?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private static TimeSpan AttenteAvant(int tentative) => RegleEcoute.AttenteAvant(tentative);
    private static bool Ouvrable(bool connecte, bool superAdmin, bool administrationSeule) => RegleEcoute.Ouvrable(connecte, superAdmin, administrationSeule);

    private async Task BouclerAsync(CancellationToken ct)
    {
        var echecs = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!Ouvrable(session.EstConnecte, session.SuperAdmin, session.AdministrationSeule) || session.Jeton is not { } jeton)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
                    continue;
                }
                using var c = CancellationTokenSource.CreateLinkedTokenSource(ct);
                (connexion, jetonOuvert) = (c, jeton);
                var recu = await LireAsync(jeton, c.Token);
                // Flux lu au moins une fois : la reprise suivante repart de 1 s
                echecs = recu ? 0 : echecs + 1;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException)
            {
                echecs++;
            }
            finally
            {
                actif = false;
                connexion = null;
            }
            try { await Task.Delay(AttenteAvant(echecs - 1), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Une connexion, jusqu'à sa fin ; vrai si au moins une ligne a été reçue.</summary>
    private async Task<bool> LireAsync(string jeton, CancellationToken ct)
    {
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(ct);
        silence.CancelAfter(Silence);
        using var req = new HttpRequestMessage(HttpMethod.Get, Route);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jeton);
        req.Headers.Accept.ParseAdd("text/event-stream");
        using var rep = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, silence.Token);
        if (!rep.IsSuccessStatusCode) return false;
        await using var flux = await rep.Content.ReadAsStreamAsync(silence.Token);
        using var lecteur = new StreamReader(flux);
        var lecture = new LectureFlux();
        var recu = false;
        while (await lecteur.ReadLineAsync(silence.Token) is { } ligne)
        {
            silence.CancelAfter(Silence);
            (recu, actif) = (true, true);
            if (lecture.Lire(ligne) is { } sorte)
            {
                try { Signal?.Invoke(sorte); }
                catch (Exception) { /* un écran en erreur n'arrête pas l'écoute des autres */ }
            }
        }
        return recu;
    }

    public void Dispose()
    {
        session.Changee -= SurSession;
        if (adresse is not null) adresse.Changee -= Rouvrir;
        arret.Cancel();
        arret.Dispose();
    }
}
