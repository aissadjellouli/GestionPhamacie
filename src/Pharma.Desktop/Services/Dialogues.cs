using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Pharma.Desktop.Services;

/// <summary>Fenêtres Windows de choix de dossier ou de fichier (ouvertes sur ce poste).</summary>
public static class Dialogues
{
    /// <summary>
    /// Ouvre une fenêtre modale (choix de fichier, de dossier, scanner…) HORS du traitement en cours du moteur web (2026-12-02).
    /// Un clic de la page arrive par un événement de WebView2 ; ouvrir une fenêtre modale pendant cet événement lance une boucle de
    /// messages imbriquée, que WebView2 n'admet pas : le poste s'est fermé (EmbeddedBrowserWebView.dll, 0x80000003) pendant que la
    /// fenêtre « Ordonnance à importer » était ouverte. La fenêtre est donc mise en file du répartiteur WPF : l'événement de
    /// WebView2 se termine d'abord, la fenêtre s'ouvre au tour suivant.
    /// </summary>
    public static async Task<T> ModaleAsync<T>(Func<T> ouvrir)
    {
        var repartiteur = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        return await repartiteur.InvokeAsync(ouvrir, DispatcherPriority.Background);
    }

    /// <summary>Null si l'utilisateur annule.</summary>
    public static Task<string?> ChoisirDossierAsync(string titre, string? depart = null) => ModaleAsync(() =>
    {
        var d = new OpenFolderDialog { Title = titre, InitialDirectory = Directory.Exists(depart) ? depart : null };
        return d.ShowDialog() == true ? d.FolderName : null;
    });

    public static Task<string?> ChoisirFichierAsync(string titre, string filtre, string? depart = null) => ModaleAsync(() =>
    {
        var d = new OpenFileDialog { Title = titre, Filter = filtre, InitialDirectory = Directory.Exists(depart) ? depart : null, CheckFileExists = true };
        return d.ShowDialog() == true ? d.FileName : null;
    });
}
