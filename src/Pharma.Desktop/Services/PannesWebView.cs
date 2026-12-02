namespace Pharma.Desktop.Services;

/// <summary>Genre de panne d'un processus du moteur web (WebView2), sans dépendance au composant : traduction faite par la fenêtre du poste.</summary>
public enum GenrePanneWebView
{
    /// <summary>Processus navigateur tombé : le contrôle WebView2 est inutilisable, il faut le recréer.</summary>
    Navigateur,
    /// <summary>Processus de rendu (la page) tombé.</summary>
    Rendu,
    /// <summary>Processus de rendu qui ne répond plus.</summary>
    SansReponse,
    /// <summary>Processus de rendu d'un cadre tombé.</summary>
    Cadre,
    /// <summary>Processus graphique (GPU) tombé : le moteur le relance seul, l'affichage peut rester vide ou figé.</summary>
    Gpu,
    /// <summary>Processus utilitaire, bac à sable ou module externe tombé : sans effet sur la page, le moteur le relance seul.</summary>
    Utilitaire,
    /// <summary>Processus de genre inconnu.</summary>
    Inconnu,
}

public enum ActionPanneWebView
{
    /// <summary>Rien à faire (la panne est seulement journalisée).</summary>
    Rien,
    /// <summary>Mettre le panier de côté, recharger la page.</summary>
    Recharger,
    /// <summary>Mettre le panier de côté, recréer le contrôle WebView2 et le Blazor qu'il porte.</summary>
    Recreer,
    /// <summary>Limite de relances atteinte : message invitant à relancer le poste, plus aucune relance automatique.</summary>
    InviterARelancer,
}

/// <summary>Décision prise pour une panne : l'action, et le message à montrer (null = rien à montrer).</summary>
public sealed record DecisionPanneWebView(ActionPanneWebView Action, string? Message);

/// <summary>
/// Décision du poste quand un processus du moteur web tombe (2026-12-02, après l'arrêt du poste constaté le 2026-12-02 à 00:31) :
/// page ou cadre tombés ou sans réponse → rechargement ; GPU → rechargement (l'affichage peut rester vide) ; utilitaire → rien ;
/// navigateur tombé → recréation du contrôle. Au plus <see cref="MaximumRelances"/> relances en <see cref="Fenetre"/> : au-delà, plus rien
/// d'automatique, un message invite à relancer le poste (pas de boucle). Seules les relances comptent : « rien » ne compte pas.
/// Logique pure (horloge injectée) : la fenêtre du poste fait le reste (panier, rechargement, message, journal).
/// </summary>
public sealed class PannesWebView(Func<DateTime>? horloge = null)
{
    public const int MaximumRelances = 3;
    public static readonly TimeSpan Fenetre = TimeSpan.FromMinutes(2);

    public const string MessageRelance = "Affichage relancé. La vente en cours est conservée ; ce qui était déjà enregistré sur le serveur le reste.";
    public const string MessageRelanceSansVente = "Affichage relancé. Ce qui était déjà enregistré sur le serveur le reste.";
    /// <summary>Texte de la Caisse quand la vente mise de côté lui est rendue après la relance.</summary>
    public const string MessageReprise = "Affichage relancé : votre vente en cours a été reprise telle qu’elle était.";
    public const string MessageTropDePannes = "L’affichage s’est arrêté plusieurs fois de suite. Fermez puis relancez le poste ; ce qui était déjà enregistré sur le serveur le reste.";

    public const string MessageRecreationImpossible = "L’affichage n’a pas pu être relancé. Fermez puis relancez le poste ; une vente en cours serait à ressaisir, ce qui était déjà enregistré sur le serveur le reste.";

    /// <summary>
    /// Erreur causée par un moteur web tombé ou en cours de recréation (appel de Blazor vers un contrôle devenu invalide, création de l'image
    /// graphique du nouveau contrôle refusée) : déjà traitée par la relance, elle n'a pas à ouvrir la fenêtre « erreur imprévue ».
    /// </summary>
    public static bool EstErreurDeMoteurTombe(Exception? e)
    {
        for (var x = e; x is not null; x = x.InnerException)
        {
            if (x is InvalidOperationException && x.Message.Contains("browser process crashed", StringComparison.OrdinalIgnoreCase)) return true;
            // Ancien affichage disposé que Blazor notifie encore (IpcSender, WpfDispatcher) pendant la recréation
            if (x is ObjectDisposedException && (x.StackTrace?.Contains("Components.WebView", StringComparison.Ordinal) ?? false)) return true;
            if (x is System.Runtime.InteropServices.COMException c && c.HResult == unchecked((int)0x8876086C)
                && (c.StackTrace?.Contains("Direct3DHelper", StringComparison.Ordinal) ?? false)) return true;
        }
        return false;
    }

    private readonly Func<DateTime> maintenant = horloge ?? (() => DateTime.UtcNow);
    private readonly List<DateTime> relances = [];
    private readonly object verrou = new();

    /// <summary>Action naturelle d'un genre de panne, avant la limite de relances.</summary>
    public static ActionPanneWebView ActionPourGenre(GenrePanneWebView genre) => genre switch
    {
        GenrePanneWebView.Navigateur => ActionPanneWebView.Recreer,
        GenrePanneWebView.Rendu or GenrePanneWebView.SansReponse or GenrePanneWebView.Cadre or GenrePanneWebView.Gpu or GenrePanneWebView.Inconnu
            => ActionPanneWebView.Recharger,
        _ => ActionPanneWebView.Rien,
    };

    public DecisionPanneWebView Decider(GenrePanneWebView genre)
    {
        var action = ActionPourGenre(genre);
        if (action == ActionPanneWebView.Rien) return new(ActionPanneWebView.Rien, null);
        lock (verrou)
        {
            var maintenantUtc = maintenant();
            relances.RemoveAll(t => maintenantUtc - t >= Fenetre);
            if (relances.Count >= MaximumRelances) return new(ActionPanneWebView.InviterARelancer, MessageTropDePannes);
            relances.Add(maintenantUtc);
            return new(action, MessageRelanceSansVente);
        }
    }

    /// <summary>Message de relance selon qu'une vente en cours a été mise de côté ou non.</summary>
    public static string MessagePourRelance(bool venteGardee) => venteGardee ? MessageRelance : MessageRelanceSansVente;

    /// <summary>« Réessayer » après la limite : le titulaire ou l'employé redonne trois relances (compteur remis à zéro).</summary>
    public void Reinitialiser() { lock (verrou) relances.Clear(); }
}
