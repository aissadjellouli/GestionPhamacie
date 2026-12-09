using System.Collections.Concurrent;
using System.Threading.Channels;
using Pharma.Application.Commun;
using Pharma.Application.SecondServeur;

namespace Pharma.Application.Caisse;

/// <summary>
/// Sortes de signal du flux d'événements des postes (décision du titulaire du 2026-11-29, docs/regles-metier.md) : un signal ne porte
/// AUCUNE donnée (ni client, ni montant, ni produit), seulement « ceci a changé » ; le poste relit alors par les routes habituelles.
/// </summary>
public static class SortesSignal
{
    /// <summary>Liste des ventes en attente (mise en attente, remise, reprise, encaissement, annulation, libération, réservation expirée).</summary>
    public const string Attentes = "attentes";
    /// <summary>Alerte « produit redevenu disponible » (réception de livraison, ou changement vu par le guetteur).</summary>
    public const string Dispo = "dispo";
    /// <summary>Compteurs de la barre d'état (changement vu par le guetteur, ou encaissement).</summary>
    public const string Compteurs = "compteurs";
    /// <summary>Réseaux d'officines de nouveau disponibles (2026-11-30) : envoyé SEULEMENT aux postes dont une recherche a été refusée pour
    /// indisponibilité ; le poste relit ses reprises (GET api/reseau/reprises, celles de son employé seulement).</summary>
    public const string ReseauDispo = "reseau_dispo";
    /// <summary>Tracodex Qarib, ordonnance et réservation (lot L1) : la file des ordonnances reçues a changé (demande reçue, effacée, purgée) ; le poste relit GET api/patients/qarib/demandes.</summary>
    public const string QaribFile = "qarib_file";
    /// <summary>Un employé sans le droit de juger demande un avis urgent sur une ordonnance Qarib (2026-12-05).</summary>
    public const string QaribRelance = "qarib_relance";
    /// <summary>Demandes entre officines par le central (lot 2c, script 225) : une demande reçue ou l'état d'une demande a changé ; le poste relit la pastille et l'écran.</summary>
    public const string Confreres = "confreres";

    public static readonly IReadOnlySet<string> Toutes = new HashSet<string>(StringComparer.Ordinal) { Attentes, Dispo, Compteurs, ReseauDispo, QaribFile, QaribRelance, Confreres };
}

/// <summary>Émission d'un signal vers les postes abonnés (sans donnée). Ne lève jamais, ne bloque jamais.</summary>
public interface ISignauxCaisse
{
    void Signaler(string sorte);
}

/// <summary>Signal reçu par un abonné : sorte et numéro de version (croissant, propre à ce serveur depuis son démarrage).</summary>
public sealed record SignalCaisse(string Sorte, long Version);

/// <summary>Abonnement d'un poste au flux : file bornée, seul le plus récent compte (les plus anciens sont jetés si le poste lit mal).</summary>
public sealed class AbonnementCaisse
{
    public const int Capacite = 16;

    private readonly Channel<SignalCaisse> canal = Channel.CreateBounded<SignalCaisse>(
        new BoundedChannelOptions(Capacite) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = false });

    internal AbonnementCaisse(string poste) => Poste = poste;

    public string Poste { get; }
    public ChannelReader<SignalCaisse> Lecteur => canal.Reader;
    internal bool Ecrire(SignalCaisse s) => canal.Writer.TryWrite(s);
    internal void Fermer() => canal.Writer.TryComplete();
}

/// <summary>
/// Diffuseur en mémoire (singleton) des signaux vers les postes abonnés au flux GET api/caisse/evenements. Une seule API principale à la
/// fois (le 2e serveur est en veille) : la mémoire suffit. Au plus <see cref="AbonnementsParPoste"/> abonnements par poste (le plus ancien
/// est fermé : reconnexion) et <see cref="AbonnementsMax"/> en tout. Chaque signal vide aussi la mémoire de 30 s des compteurs de la barre.
/// </summary>
public sealed class DiffuseurCaisse(Administration.MemoireCompteursBarre? memoireCompteurs = null) : ISignauxCaisse
{
    public const int AbonnementsParPoste = 2;
    public const int AbonnementsMax = 400;

    private readonly object verrou = new();
    private readonly List<AbonnementCaisse> abonnements = [];
    private long version;

    /// <summary>Version courante (envoyée à l'ouverture du flux).</summary>
    public long Version => Interlocked.Read(ref version);

    public int Nombre { get { lock (verrou) return abonnements.Count; } }

    public void Signaler(string sorte)
    {
        if (!SortesSignal.Toutes.Contains(sorte)) return;
        memoireCompteurs?.Vider();
        var s = new SignalCaisse(sorte, Interlocked.Increment(ref version));
        AbonnementCaisse[] copie;
        lock (verrou) copie = [.. abonnements];
        foreach (var a in copie) a.Ecrire(s);
    }

    /// <summary>Signal envoyé aux seuls postes nommés (sans donnée) ; les autres ne reçoivent rien.</summary>
    public void SignalerPostes(string sorte, IReadOnlyCollection<string> postes)
    {
        if (!SortesSignal.Toutes.Contains(sorte) || postes.Count == 0) return;
        var s = new SignalCaisse(sorte, Interlocked.Increment(ref version));
        AbonnementCaisse[] copie;
        lock (verrou) copie = [.. abonnements.Where(a => postes.Contains(a.Poste, StringComparer.OrdinalIgnoreCase))];
        foreach (var a in copie) a.Ecrire(s);
    }

    /// <summary>Nouvel abonnement du poste ; null si le serveur en a déjà <see cref="AbonnementsMax"/> (le poste reste sur la relecture).</summary>
    public AbonnementCaisse? Abonner(string poste)
    {
        if (NomPoste.Clair(poste) is not { } nom) return null;
        lock (verrou)
        {
            var siens = abonnements.Where(a => string.Equals(a.Poste, nom, StringComparison.OrdinalIgnoreCase)).ToList();
            for (var i = 0; i <= siens.Count - AbonnementsParPoste; i++)
            {
                abonnements.Remove(siens[i]);
                siens[i].Fermer();
            }
            if (abonnements.Count >= AbonnementsMax) return null;
            var a = new AbonnementCaisse(nom);
            abonnements.Add(a);
            return a;
        }
    }

    public void Desabonner(AbonnementCaisse a)
    {
        lock (verrou) abonnements.Remove(a);
        a.Fermer();
    }

    /// <summary>Le poste a-t-il un flux ouvert sur ce serveur (poste en marche) ?</summary>
    public bool EstAbonne(string poste)
    {
        lock (verrou) return abonnements.Any(a => string.Equals(a.Poste, poste.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Dernière requête authentifiée (ou prouvée) de chaque poste, en mémoire de CE serveur, qu'il y ait un 2e serveur ou non : sert au
/// garde-fou de « Libérer » (un poste vu depuis moins de 2 minutes est en marche). Le poste connecté appelle le serveur toutes les 15 s
/// (barre d'état). Au plus <see cref="PostesMax"/> postes.
/// </summary>
public sealed class ActivitePostes(IHorloge horloge)
{
    public const int PostesMax = 200;
    private readonly ConcurrentDictionary<string, DateTime> vus = new(StringComparer.OrdinalIgnoreCase);

    public void Noter(string? poste)
    {
        if (NomPoste.Clair(poste) is not { } nom) return;
        var maintenant = horloge.MaintenantUtc;
        if (!vus.ContainsKey(nom) && vus.Count >= PostesMax)
        {
            foreach (var kv in vus.Where(kv => maintenant - kv.Value > TimeSpan.FromMinutes(10)).ToList()) vus.TryRemove(kv.Key, out _);
            if (vus.Count >= PostesMax) return;
        }
        vus[nom] = maintenant;
    }

    /// <summary>Vu par ce serveur depuis moins de <paramref name="fenetre"/>.</summary>
    public bool VuDepuis(string poste, TimeSpan fenetre) =>
        vus.TryGetValue(poste.Trim(), out var quand) && horloge.MaintenantUtc - quand < fenetre;
}
