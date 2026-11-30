using Microsoft.Extensions.Options;

namespace Pharma.Api.Securite;

/// <summary>
/// Revue n° 112 : section « SecondServeur » de la configuration lue au fonctionnement (adresse de l'autre serveur, adresse explicite de son
/// API), liée par AddOptions et injectée en IOptions, au lieu de chaînes magiques relues dans IConfiguration. Les lectures du démarrage
/// (Program.cs, avant la construction de l'hôte) restent l'exception documentée.
/// </summary>
public sealed class ReglagesSecondServeur
{
    public const string Section = "SecondServeur";

    /// <summary>Adresse (nom ou IP) de l'autre serveur ; vide : un seul serveur.</summary>
    public string? AutreServeur { get; set; }

    /// <summary>Adresse explicite (https) de l'API de l'autre serveur ; vide : https://AutreServeur:5443.</summary>
    public string? AutreServeurApi { get; set; }

    /// <summary>Lecture de la section (tests, et lectures de démarrage qui en ont besoin).</summary>
    public static ReglagesSecondServeur Depuis(IConfiguration c) =>
        new() { AutreServeur = c[Section + ":AutreServeur"], AutreServeurApi = c[Section + ":AutreServeurApi"] };

    public static IOptions<ReglagesSecondServeur> Options(IConfiguration c) => Microsoft.Extensions.Options.Options.Create(Depuis(c));
}
