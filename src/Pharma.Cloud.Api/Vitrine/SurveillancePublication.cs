using System.Globalization;
using Npgsql;
using Pharma.Cloud.Api.Depart;

namespace Pharma.Cloud.Api.Vitrine;

/// <summary>Alerte de publication lue en base (script 088) : cause « echec » (dernier essai refusé ou en échec) ou « arret » (API centrale muette).</summary>
public sealed record EtatAlertePublication(bool Alerte, string? Cause, DateTimeOffset? DernierSucces, bool ANotifier, IReadOnlyList<string> Destinataires);

/// <summary>
/// Surveillance de la publication (« alerte de publication » de l'éditeur) : à chaque passage, l'API centrale donne son pouls à la base, qui calcule
/// l'alerte (interrupteur ouvert, aucun envoi abouti depuis 30 minutes et dernier essai en échec) et dit s'il faut prévenir l'éditeur : un e-mail une
/// fois, puis un rappel au plus toutes les 6 heures (règles dans la base, script 088 : elles survivent à un redémarrage). L'e-mail part par le
/// compte SMTP du central (variables TRACODEX_CENTRAL_SMTP_*) vers les comptes ÉDITEUR actifs ; sans compte SMTP, l'alerte reste visible sur la
/// tuile rouge de l'accueil Tracodex Qarib et au journal. Jamais bloquant : une panne de la surveillance n'arrête pas la publication.
/// </summary>
public sealed class SurveillancePublication(IDepotVitrine depot, Func<IEnvoiCourriel?> courriel, TimeProvider temps, ILogger journal)
{
    /// <summary>Un pouls par minute au plus.</summary>
    public static readonly TimeSpan Intervalle = TimeSpan.FromMinutes(1);

    public const string Objet = "Tracodex Qarib : la publication vers la vitrine est en panne";

    private DateTimeOffset prochain = DateTimeOffset.MinValue;
    private bool sansSmtpSignale;

    public async Task PasserAsync(bool adresseReglee, bool force, CancellationToken ct)
    {
        var maintenant = temps.GetUtcNow();
        if (!force && maintenant < prochain) return;
        prochain = maintenant + Intervalle;
        try
        {
            if (await depot.PoulsAsync(adresseReglee, ct) is not { } etat) return;   // script 088 non passé : rien à surveiller
            if (!etat.ANotifier || etat.Destinataires.Count == 0)
            {
                if (etat.Alerte) journal.LogWarning("Vitrine : ALERTE de publication ({Cause}) : aucun envoi abouti depuis plus de 30 minutes", etat.Cause);
                return;
            }
            await PrevenirAsync(etat, ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            journal.LogWarning("Vitrine : surveillance de la publication indisponible ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
        }
    }

    private async Task PrevenirAsync(EtatAlertePublication etat, CancellationToken ct)
    {
        var envoi = courriel();
        if (envoi is null)
        {
            if (!sansSmtpSignale)
                journal.LogWarning("Vitrine : ALERTE de publication ({Cause}) mais aucun compte SMTP du central (variables TRACODEX_CENTRAL_SMTP_*) : seule la tuile de l'éditeur alerte", etat.Cause);
            sansSmtpSignale = true;
            return;
        }
        var ok = false;
        try
        {
            foreach (var adresse in etat.Destinataires)
                await envoi.EnvoyerAsync(adresse, Objet, Texte(etat), NatureCourriel.Alerte, ct);
            ok = true;
            journal.LogWarning("Vitrine : ALERTE de publication ({Cause}), {Nombre} éditeur(s) prévenu(s) par e-mail", etat.Cause, etat.Destinataires.Count);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Type seulement : jamais l'adresse, le serveur ni le détail
            journal.LogWarning("Vitrine : ALERTE de publication ({Cause}), e-mail NON envoyé ({Type}), nouvel essai dans 15 minutes", etat.Cause, e.GetType().Name);
        }
        await depot.CourrielNoterAsync(ok, ct);
    }

    /// <summary>Texte de l'e-mail : cause, heure du dernier envoi réussi, que faire. Aucune donnée personnelle.</summary>
    public static string Texte(EtatAlertePublication etat)
    {
        var dernier = etat.DernierSucces is { } d ? d.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("fr-FR")) : "aucun";
        var cause = etat.Cause == "arret"
            ? "Le service de publication du serveur central ne donne plus signe de vie."
            : "Le dernier envoi à la vitrine a échoué (refus ou vitrine injoignable).";
        return "Aucun envoi à la vitrine publique (Tracodex Qarib) n'a abouti depuis plus de 30 minutes alors que l'interrupteur est ouvert.\r\n\r\n"
            + cause + "\r\n"
            + $"Dernier envoi réussi : {dernier} (heure du serveur central).\r\n\r\n"
            + "À faire : ouvrir l'écran Tracodex Qarib > Envois à la vitrine (résultat et code HTTP du dernier essai), ou lancer sur le serveur central : Pharma.Cloud.Api --vitrine-etat\r\n\r\n"
            + "Sans réponse de la vitrine, les gardes affichées au public vieillissent (masquées après 6 heures). Vous recevrez au plus un rappel toutes les 6 heures.";
    }
}
