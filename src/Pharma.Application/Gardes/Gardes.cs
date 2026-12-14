using System.Globalization;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;

namespace Pharma.Application.Gardes;

// ---- Pharmacies de garde sur le poste (lot RSG, script central 063 ; docs/regles-metier.md) ----
// Le tableau de garde est établi au serveur central (responsable de zone ou liste officielle contrôlée par l'éditeur, confirmé par chaque
// officine). Le poste n'écrit rien : il relit au central les gardes du jour de sa zone et les siennes à venir, les garde en mémoire
// (jamais de lecture du central au moment d'un ticket ou d'un affichage client) et en tire le ticket de caisse, l'afficheur client,
// l'écran du poste et le rappel de la veille (alerte e-mail ; pas de SMS, aucun fournisseur).

/// <summary>Types de garde (liste fermée, identique au central).</summary>
public static class TypesGarde
{
    public const string Nuit = "nuit", WeekEnd = "week_end", Ferie = "ferie";

    public static string Libelle(string type) => type switch
    {
        Nuit => "nuit",
        WeekEnd => "vendredi",   // code interne « week_end » gardé ; libellé « vendredi » de l'arrêté (2026-12-13)
        Ferie => "jour férié",
        _ => type
    };

    /// <summary>« commune » ou « wilaya » : zone couverte par la garde.</summary>
    public static string LibelleZone(string niveau) => niveau == "wilaya" ? "wilaya" : "commune";
}

/// <summary>Pharmacie de garde du jour dans la zone de l'officine : informations publiques (nom, adresse, téléphone). Moi : c'est cette officine.</summary>
public sealed record GardeJour(string Nom, string? Adresse, string? Telephone, string Type, string ZoneNiveau, DateTime DebutUtc, DateTime FinUtc, bool Moi);

/// <summary>Garde de cette officine à venir ; Confirmee : le titulaire l'a confirmée au central.</summary>
public sealed record GardeMienne(string Type, string ZoneNiveau, DateTime DebutUtc, DateTime FinUtc, bool Confirmee);

public sealed record EtatGardes(IReadOnlyList<GardeJour> Jour, IReadOnlyList<GardeMienne> Mes);

/// <summary>Accès au serveur central pour les gardes (implémentation : client du central, même certificat que la synchronisation).</summary>
public interface IClientGardes
{
    Task<EtatGardes> GardesAsync(string adresse, CancellationToken ct = default);
}

/// <summary>
/// Gardes lues au central. Etat vide : Indisponible dit pourquoi (« injoignable » : central injoignable et aucune lecture du jour ;
/// « non_activee » : synchronisation non activée). DeLaMemoire : dernière lecture du même jour, à montrer avec ReponduLeUtc.
/// </summary>
public sealed record ResultatGardes(EtatGardes? Etat, DateTime? ReponduLeUtc, bool DeLaMemoire, string? Indisponible)
{
    public const string Injoignable = "injoignable", NonActivee = "non_activee";
}

/// <summary>
/// Dernière lecture des gardes (mémoire du serveur de l'officine, singleton). Valable seulement le jour où elle a été faite : le
/// lendemain, les gardes du jour ne sont plus celles lues la veille, rien n'est donc montré (ni imprimé) avant la nouvelle lecture.
/// </summary>
public sealed class MemoireGardes
{
    private readonly object verrou = new();
    private (EtatGardes Etat, DateTime Le, DateOnly Jour)? derniere;

    public void Garder(EtatGardes etat, DateTime leUtc, DateOnly jour) { lock (verrou) derniere = (etat, leUtc, jour); }

    public (EtatGardes Etat, DateTime Le)? Lire(DateOnly aujourdhui)
    {
        lock (verrou) return derniere is { } d && d.Jour == aujourdhui ? (d.Etat, d.Le) : null;
    }
}

/// <summary>Une pharmacie de garde prête à être écrite (ticket de caisse, afficheur client) : horaire local « de 20:00 à 08:00 ».</summary>
public sealed record GardeAffichee(string Nom, string? Adresse, string? Telephone, string Horaire, bool Moi);

/// <summary>Mise en forme commune du ticket de caisse, de l'afficheur client et de l'écran du poste.</summary>
public static class TexteGardes
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Nombre de pharmacies écrites sur le ticket (rouleau étroit) ; les autres sont comptées dans « et N autre(s) ».</summary>
    public const int MaxTicket = 3;

    public static DateTime Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();

    /// <summary>
    /// Gardes du jour encore utiles à cet instant (la garde terminée n'est plus montrée), la plus proche d'abord, au plus <paramref name="max"/>.
    /// Aucune lecture du jour : liste vide (rien n'est imprimé ni affiché).
    /// </summary>
    public static IReadOnlyList<GardeAffichee> Du(EtatGardes? etat, DateTime maintenantUtc, int max = int.MaxValue) =>
        etat is null ? [] : etat.Jour.Where(g => g.FinUtc > maintenantUtc).OrderBy(g => g.DebutUtc).ThenBy(g => g.Nom, StringComparer.CurrentCulture)
            .Take(max).Select(g => new GardeAffichee(g.Nom, g.Adresse, g.Telephone, Horaire(g.DebutUtc, g.FinUtc), g.Moi)).ToList();

    /// <summary>Nombre de gardes du jour encore utiles au-delà de celles montrées.</summary>
    public static int Autres(EtatGardes? etat, DateTime maintenantUtc, int montrees) =>
        Math.Max((etat?.Jour.Count(g => g.FinUtc > maintenantUtc) ?? 0) - montrees, 0);

    /// <summary>« de 20:00 à 08:00 » ; quand la garde finit un autre jour que celui où elle commence : « de 20:00 à 08:00 le lendemain » n'est pas supposé, la date de fin est donnée.</summary>
    public static string Horaire(DateTime debutUtc, DateTime finUtc)
    {
        var (d, f) = (Local(debutUtc), Local(finUtc));
        return d.Date == f.Date ? $"de {d:HH:mm} à {f:HH:mm}" : $"de {d:HH:mm} à {f:HH:mm} (fin le {f:dd/MM})";
    }

    /// <summary>
    /// Lignes du ticket de caisse : titre puis, pour chaque pharmacie, son nom, son adresse et son téléphone, son horaire. Liste vide si rien à
    /// dire. Mêmes mots pour le ticket imprimé et le ticket en PDF.
    /// </summary>
    public static IReadOnlyList<string> PourTicket(EtatGardes? etat, DateTime maintenantUtc)
    {
        var gardes = Du(etat, maintenantUtc, MaxTicket);
        if (gardes.Count == 0) return [];
        var lignes = new List<string> { gardes.Count == 1 && Autres(etat, maintenantUtc, gardes.Count) == 0 ? "Pharmacie de garde aujourd’hui :" : "Pharmacies de garde aujourd’hui :" };
        foreach (var g in gardes)
        {
            lignes.Add(g.Nom + (g.Moi ? " (notre officine)" : ""));
            if (!string.IsNullOrWhiteSpace(g.Adresse)) lignes.Add(g.Adresse!.Trim());
            lignes.Add((string.IsNullOrWhiteSpace(g.Telephone) ? "" : $"Tél. {g.Telephone!.Trim()} · ") + g.Horaire);
        }
        var autres = Autres(etat, maintenantUtc, gardes.Count);
        if (autres > 0) lignes.Add(autres == 1 ? "et 1 autre pharmacie de garde" : $"et {autres} autres pharmacies de garde");
        return lignes;
    }

    /// <summary>Texte du rappel de la veille (e-mail).</summary>
    public static string Rappel(GardeMienne g)
    {
        var (d, f) = (Local(g.DebutUtc), Local(g.FinUtc));
        return $"Votre officine est de garde ({TypesGarde.Libelle(g.Type)}, zone : {TypesGarde.LibelleZone(g.ZoneNiveau)}) {d.ToString("dddd dd/MM/yyyy", Fr)}, de {d:HH:mm} au {f:dd/MM/yyyy} à {f:HH:mm}."
               + (g.Confirmee ? "\n\nCette garde est confirmée." : "\n\nCette garde n’est pas encore confirmée : le titulaire la confirme dans les écrans du central (Gardes).");
    }
}

/// <summary>
/// Lecture des gardes au central et mise en mémoire. Ne bloque jamais : synchronisation non activée ou central injoignable = résultat
/// « indisponible » ; central injoignable avec une lecture du jour = cette lecture, marquée « de la mémoire ».
/// </summary>
public sealed class ActualiserGardes(IEnvoiSyncDepot depot, ICertificatSync certificat, IClientGardes client, MemoireGardes memoire, IHorloge horloge)
{
    public async Task<ResultatGardes> ExecuterAsync(CancellationToken ct = default)
    {
        string adresse;
        try { adresse = await Reseau.ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct); }
        catch (RegleMetierException)
        {
            return new ResultatGardes(null, null, false, ResultatGardes.NonActivee);
        }
        var aujourdhui = horloge.Aujourdhui;
        try
        {
            var etat = await client.GardesAsync(adresse, ct);
            var le = horloge.MaintenantUtc;
            memoire.Garder(etat, le, aujourdhui);
            return new ResultatGardes(etat, le, false, null);
        }
        catch (Exception e) when (e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return memoire.Lire(aujourdhui) is { } d
                ? new ResultatGardes(d.Etat, d.Le, true, null)
                : new ResultatGardes(null, null, false, ResultatGardes.Injoignable);
        }
    }
}

/// <summary>
/// Écran du poste : gardes du jour de la zone et gardes de l'officine. Sans actualisation demandée, la lecture du jour gardée en mémoire est
/// rendue telle quelle (jamais d'appel au central) ; sans lecture du jour, une lecture est tentée.
/// </summary>
public sealed class ConsulterGardes(MemoireGardes memoire, ActualiserGardes actualiser, IHorloge horloge)
{
    public async Task<ResultatGardes> ExecuterAsync(bool rafraichir, CancellationToken ct = default)
    {
        if (!rafraichir && memoire.Lire(horloge.Aujourdhui) is { } d) return new ResultatGardes(d.Etat, d.Le, false, null);
        return await actualiser.ExecuterAsync(ct);
    }

    /// <summary>Mémoire seulement (ticket de caisse, afficheur client) : jamais d'attente du central.</summary>
    public ResultatGardes DeLaMemoire() =>
        memoire.Lire(horloge.Aujourdhui) is { } d ? new ResultatGardes(d.Etat, d.Le, false, null) : new ResultatGardes(null, null, false, ResultatGardes.Injoignable);
}

/// <summary>Rappels déjà faits : une seule alerte par garde (journal des actions du poste).</summary>
public interface IGardesRappelDepot
{
    Task<bool> RappelFaitAsync(string cle, CancellationToken ct = default);
    Task<bool> NoterRappelAsync(string cle, CancellationToken ct = default);
}

/// <summary>
/// Rappel de la veille (décision Q13) : le jour d'avant une garde de l'officine, une alerte part par e-mail aux destinataires des alertes
/// techniques (une seule fois par garde, même si la lecture du central est refaite). Le même jour, la garde est montrée sur le poste (pastille
/// de la barre d'état, écran des pharmacies de garde). Aucun SMS. Mise en file d'abord, note ensuite : un arrêt entre les deux donne au pire
/// un rappel en double, jamais un rappel perdu ; aucun message mis en file (aucun destinataire) : non noté, nouvel essai à la lecture suivante.
/// </summary>
public sealed class RappelsGarde(IAlertesTitulaire alertes, IGardesRappelDepot depot, IHorloge horloge)
{
    /// <summary>Clé d'une garde pour le journal : début (UTC, à la minute) et type.</summary>
    public static string Cle(GardeMienne g) => $"{g.DebutUtc:yyyyMMddHHmm}:{g.Type}";

    /// <summary>Gardes de l'officine qui commencent demain (jour local).</summary>
    public static IReadOnlyList<GardeMienne> Demain(EtatGardes etat, DateOnly aujourdhui) =>
        etat.Mes.Where(g => DateOnly.FromDateTime(TexteGardes.Local(g.DebutUtc)) == aujourdhui.AddDays(1)).OrderBy(g => g.DebutUtc).ToList();

    /// <returns>Nombre de rappels mis en file.</returns>
    public async Task<int> ExecuterAsync(EtatGardes etat, CancellationToken ct = default)
    {
        var envoyes = 0;
        foreach (var g in Demain(etat, horloge.Aujourdhui))
        {
            var cle = Cle(g);
            if (await depot.RappelFaitAsync(cle, ct)) continue;
            var objet = $"Garde demain : {TypesGarde.Libelle(g.Type)}";
            if (await alertes.GardeAsync(objet, TexteGardes.Rappel(g), ct) <= 0) continue;
            await depot.NoterRappelAsync(cle, ct);
            envoyes++;
        }
        return envoyes;
    }
}

/// <summary>
/// Rappel montré sur le poste : prochaine garde de l'officine aujourd'hui (« garde ce soir ») ou demain (« garde demain »), d'après la lecture
/// du jour gardée en mémoire. Null : rien à rappeler.
/// </summary>
public static class RappelPoste
{
    public static (GardeMienne Garde, bool Aujourdhui)? Prochaine(EtatGardes? etat, DateOnly aujourdhui, DateTime maintenantUtc)
    {
        if (etat is null) return null;
        foreach (var g in etat.Mes.Where(g => g.FinUtc > maintenantUtc).OrderBy(g => g.DebutUtc))
        {
            var jour = DateOnly.FromDateTime(TexteGardes.Local(g.DebutUtc));
            if (jour <= aujourdhui) return (g, true);   // commencée plus tôt et pas finie : « en garde »
            if (jour == aujourdhui.AddDays(1)) return (g, false);
        }
        return null;
    }
}
