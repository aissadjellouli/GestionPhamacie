namespace Pharma.Desktop.Services;

/// <summary>
/// Export protégé (décision C du titulaire, 2026-12-13) : tout export de données redemande le mot de passe de l'employé connecté, même session
/// ouverte. Un écran demande l'export ici ; la fenêtre commune (FenetreExportProtege) vérifie le mot de passe auprès du serveur, qui rend un jeton
/// d'export à usage unique (2 minutes), puis lance l'export de l'écran.
/// </summary>
public sealed class DemandesExport
{
    /// <param name="Famille">Famille d'export (Pharma.Shared.FamillesExport) : le jeton n'est valable que pour elle.</param>
    /// <param name="Lancer">Export de l'écran, avec le jeton ; rend le message d'erreur à afficher dans la fenêtre, ou null si réussi.</param>
    /// <param name="EnteteHttp">Vrai : le jeton est joint à la prochaine requête (en-tête X-Jeton-Export) ; faux : l'écran le transmet lui-même (export fabriqué par le poste).</param>
    public sealed record Demande(string Famille, string Titre, string Explication, Func<string, Task<string?>> Lancer, bool EnteteHttp = true);

    public Demande? EnCours { get; private set; }

    public event Action? Changee;

    public Task Demander(string famille, string titre, Func<Task<string?>> lancer, string? explication = null) =>
        Poser(new Demande(famille, titre, explication ?? Explication, _ => lancer()));

    /// <summary>Export fabriqué par le poste : le jeton est transmis à l'export, qui le déclare au serveur avant d'écrire le fichier.</summary>
    public Task DemanderFichierPoste(string famille, string titre, Func<string, Task<string?>> lancer, string? explication = null) =>
        Poser(new Demande(famille, titre, explication ?? Explication, lancer, EnteteHttp: false));

    public const string Explication = "Un export sort des données de la pharmacie : confirmez votre identité en ressaisissant votre mot de passe. Il est inscrit au journal.";

    private Task Poser(Demande d)
    {
        EnCours = d;
        Changee?.Invoke();
        return Task.CompletedTask;
    }

    public void Fermer()
    {
        EnCours = null;
        Changee?.Invoke();
    }
}
