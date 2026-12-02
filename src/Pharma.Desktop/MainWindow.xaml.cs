using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using Pharma.Desktop.Services;

namespace Pharma.Desktop;

public partial class MainWindow : Window
{
    private readonly PannesWebView pannes = new();
    private readonly DispatcherTimer minuterieBandeau = new() { Interval = TimeSpan.FromSeconds(20) };
    private BlazorWebView vue;
    private CoreWebView2? coeur;
    /// <summary>Dernière adresse affichée (chemin et paramètres), pour revenir au même écran si le contrôle doit être recréé. Jamais journalisée.</summary>
    private string? dernierChemin;
    private bool relanceEnCours;
    private bool initialise;

    public MainWindow()
    {
        InitializeComponent();
        vue = Vue;
        minuterieBandeau.Tick += (_, _) => FermerBandeau(null, null!);
    }

    /// <summary>
    /// Avant la création du moteur web : réglage « Désactiver l'accélération graphique » de ce poste (poste.json, pris à chaque démarrage et à chaque
    /// recréation du contrôle), ajouté aux arguments existants sans jamais les remplacer ; la variable WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS
    /// est ajoutée par WebView2 lui-même (ArgumentsMoteurWeb).
    /// </summary>
    private void SurWebViewInitialisation(object? sender, BlazorWebViewInitializingEventArgs e)
    {
        var desactiver = Application.Current.Resources["services"] is IServiceProvider services
            && services.GetService<ReglagesPoste>() is { } reglages && reglages.Actuelles.DesactiverAccelerationGraphique;
        e.EnvironmentOptions ??= new CoreWebView2EnvironmentOptions();
        var arguments = ArgumentsMoteurWeb.Calculer(desactiver, e.EnvironmentOptions.AdditionalBrowserArguments,
            Environment.GetEnvironmentVariable(ArgumentsMoteurWeb.VariableEnvironnement));
        if (arguments != e.EnvironmentOptions.AdditionalBrowserArguments) e.EnvironmentOptions.AdditionalBrowserArguments = arguments;
        if (desactiver) App.NoterAvertissement("Moteur web (WebView2) : accélération graphique désactivée sur ce poste (réglage du poste).");
    }

    /// <summary>
    /// La caméra sert à photographier l'ordonnance en caisse : seule cette permission est accordée,
    /// et seulement pour la page interne du poste. Panne d'un processus du moteur web : <see cref="SurPanne"/>.
    /// </summary>
    private void SurWebViewInitialisee(object? sender, BlazorWebViewInitializedEventArgs e)
    {
        var nouveau = e.WebView.CoreWebView2;
        coeur = nouveau;
        initialise = true;
        nouveau.PermissionRequested += (_, demande) =>
        {
            if (demande.PermissionKind == CoreWebView2PermissionKind.Camera
                && Uri.TryCreate(demande.Uri, UriKind.Absolute, out var origine) && origine.Host == "0.0.0.1")
                demande.State = CoreWebView2PermissionState.Allow;
        };
        nouveau.ProcessFailed += SurPanne;
        nouveau.SourceChanged += (_, _) =>
        {
            if (Uri.TryCreate(nouveau.Source, UriKind.Absolute, out var adresse) && adresse.Host == "0.0.0.1") dernierChemin = adresse.PathAndQuery;
        };
    }

    // ---- Panne d'un processus du moteur web (2026-12-02) ----

    internal static GenrePanneWebView Traduire(CoreWebView2ProcessFailedKind genre) => genre switch
    {
        CoreWebView2ProcessFailedKind.BrowserProcessExited => GenrePanneWebView.Navigateur,
        CoreWebView2ProcessFailedKind.RenderProcessExited => GenrePanneWebView.Rendu,
        CoreWebView2ProcessFailedKind.RenderProcessUnresponsive => GenrePanneWebView.SansReponse,
        CoreWebView2ProcessFailedKind.FrameRenderProcessExited => GenrePanneWebView.Cadre,
        CoreWebView2ProcessFailedKind.GpuProcessExited => GenrePanneWebView.Gpu,
        CoreWebView2ProcessFailedKind.UtilityProcessExited or CoreWebView2ProcessFailedKind.SandboxHelperProcessExited
            or CoreWebView2ProcessFailedKind.PpapiPluginProcessExited or CoreWebView2ProcessFailedKind.PpapiBrokerProcessExited => GenrePanneWebView.Utilitaire,
        _ => GenrePanneWebView.Inconnu,
    };

    /// <summary>
    /// Un processus du moteur web est tombé : décision de <see cref="PannesWebView"/>, panier de la Caisse mis de côté en mémoire (rendu à la
    /// réouverture de la Caisse), puis rechargement de la page ou recréation du contrôle. Le journal du poste reçoit le genre de panne,
    /// le code de sortie, la raison et le module en faute (aucune adresse de page, aucune donnée de la pharmacie ni du patient).
    /// </summary>
    private void SurPanne(object? sender, CoreWebView2ProcessFailedEventArgs e) => _ = SurPanneAsync(e);

    private async Task SurPanneAsync(CoreWebView2ProcessFailedEventArgs e)
    {
        try
        {
            var decision = pannes.Decider(Traduire(e.ProcessFailedKind));
            string module;
            try { module = Path.GetFileName(e.FailureSourceModulePath ?? ""); }
            catch (ArgumentException) { module = ""; }
            App.NoterAvertissement($"Moteur web (WebView2) : panne « {e.ProcessFailedKind} », code de sortie {e.ExitCode}, raison {e.Reason}, module « {module} », suite : {decision.Action}.");
            switch (decision.Action)
            {
                case ActionPanneWebView.Rien: break;
                case ActionPanneWebView.Recharger: await RelancerAsync(recreer: false); break;
                case ActionPanneWebView.Recreer: await RelancerAsync(recreer: true); break;
                default: Afficher(decision.Message!, reessayer: true, relancer: true); break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException)
        {
            App.NoterErreur(ex);
        }
    }

    /// <summary>Met la vente de côté puis relance l'affichage. Une relance à la fois ; un rechargement qui échoue passe à la recréation du contrôle.</summary>
    private async Task RelancerAsync(bool recreer)
    {
        if (relanceEnCours) return;
        relanceEnCours = true;
        try
        {
            var venteGardee = await MettreLaVenteDeCoteAsync();
            if (!recreer)
            {
                try { coeur!.Reload(); }
                catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException or NullReferenceException)
                {
                    App.NoterAvertissement($"Moteur web : rechargement impossible ({ex.GetType().Name}), le contrôle est recréé.");
                    recreer = true;
                }
            }
            if (recreer) await RecreerLeControleAsync();
            Afficher(PannesWebView.MessagePourRelance(venteGardee), reessayer: false);
        }
        finally { relanceEnCours = false; }
    }

    /// <summary>
    /// Demande à la Caisse de mettre son panier de côté en mémoire (le même mécanisme que le repli de bascule : lignes, clé d'encaissement,
    /// client, tiers payant, ordonnance, remises). Attente de 3 secondes au plus : la page est peut-être figée, la mémoire du poste ne l'est pas.
    /// </summary>
    private async Task<bool> MettreLaVenteDeCoteAsync()
    {
        try
        {
            if (Application.Current.Resources["services"] is not IServiceProvider services) return false;
            var panier = services.GetRequiredService<PanierBascule>();
            var demande = panier.DemanderAsync(PannesWebView.MessageReprise);
            if (await Task.WhenAny(demande, Task.Delay(TimeSpan.FromSeconds(3))) != demande) return panier.EnAttente;
            return await demande;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException or TaskCanceledException)
        {
            App.NoterErreur(ex);
            return false;
        }
    }

    /// <summary>Contrôle WebView2 et BlazorWebView refaits à neuf (processus navigateur tombé), au même écran qu'avant la panne.</summary>
    private async Task RecreerLeControleAsync()
    {
        var ancienne = vue;
        Conteneur.Children.Remove(ancienne);
        _ = LibererAsync(ancienne);
        coeur = null;
        initialise = false;
        // Le temps de libérer l'ancien affichage (image graphique) avant d'en créer un nouveau
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        var nouvelle = new BlazorWebView { HostPage = @"wwwroot\index.html", StartPath = dernierChemin ?? "/" };
        nouvelle.SetResourceReference(BlazorWebView.ServicesProperty, "services");
        nouvelle.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Routes) });
        nouvelle.BlazorWebViewInitializing += SurWebViewInitialisation;
        nouvelle.BlazorWebViewInitialized += SurWebViewInitialisee;
        Grid.SetRow(nouvelle, 1);
        Conteneur.Children.Add(nouvelle);
        vue = nouvelle;
        // Le nouveau contrôle n'a jamais démarré (création graphique refusée…) : le poste est vide, on propose de le relancer
        _ = SurveillerDemarrageAsync(nouvelle);
    }

    private async Task SurveillerDemarrageAsync(BlazorWebView surveille)
    {
        await Task.Delay(TimeSpan.FromSeconds(25));
        if (initialise || surveille != vue) return;
        App.NoterAvertissement("Moteur web (WebView2) : le contrôle recréé n'a pas démarré, relance du poste proposée.");
        Afficher(PannesWebView.MessageRecreationImpossible, reessayer: true, relancer: true);
    }

    /// <summary>Libère l'ancien contrôle sans attendre : le navigateur est tombé, la libération peut échouer ou traîner (elle ne bloque pas le poste).</summary>
    private static async Task LibererAsync(BlazorWebView ancienne)
    {
        // Le moteur web d'abord : la libération de Blazor attend la page (appels JavaScript d'écrans fermés) et ne finit pas si la page est tombée ;
        // sans cela, l'ancienne page resterait vivante dans le moteur
        try { ancienne.WebView?.Dispose(); }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException)
        {
            App.NoterAvertissement($"Moteur web : ancien contrôle web libéré avec une erreur ({ex.GetType().Name}).");
        }
        try { await ancienne.DisposeAsync(); }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException or IOException or TaskCanceledException)
        {
            App.NoterAvertissement($"Moteur web : ancien contrôle libéré avec une erreur ({ex.GetType().Name}).");
        }
    }

    private void Afficher(string message, bool reessayer, bool relancer = false)
    {
        TexteBandeau.Text = message;
        BoutonReessayer.Visibility = reessayer ? Visibility.Visible : Visibility.Collapsed;
        BoutonRelancer.Visibility = relancer ? Visibility.Visible : Visibility.Collapsed;
        Bandeau.Visibility = Visibility.Visible;
        minuterieBandeau.Stop();
        // Un message d'information s'efface seul ; l'invitation à relancer reste jusqu'à « Réessayer » ou ✕
        if (!reessayer) minuterieBandeau.Start();
    }

    private void FermerBandeau(object? sender, RoutedEventArgs e)
    {
        minuterieBandeau.Stop();
        Bandeau.Visibility = Visibility.Collapsed;
    }

    /// <summary>« Relancer le poste » : le poste se referme et se rouvre (l'écran de connexion revient ; la vente en cours, gardée en mémoire seulement, est à ressaisir).</summary>
    private void RelancerLePoste(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Environment.ProcessPath is { } exe) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            App.NoterErreur(ex);
            return;
        }
        Application.Current.Shutdown();
    }

    /// <summary>« Réessayer » après trop de pannes : compteur remis à zéro, contrôle recréé (panier mis de côté d'abord).</summary>
    private void Reessayer(object sender, RoutedEventArgs e) => _ = ReessayerAsync();

    private async Task ReessayerAsync()
    {
        try
        {
            pannes.Reinitialiser();
            FermerBandeau(null, null!);
            await RelancerAsync(recreer: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException)
        {
            App.NoterErreur(ex);
        }
    }
}
