namespace Pharma.Outils;

/// <summary>
/// Pose les droits des dossiers d'une livraison installée (appelée par verifier_livraison.ps1 -Proteger, APRÈS le contrôle du manifeste signé que
/// fait ce script). Dossier « scripts » : SYSTEM, Administrateurs et compte du service de l'API SEULEMENT (aucun accès pour Utilisateurs, Utilisateurs
/// authentifiés ni Tout le monde : un employé ne lit pas les scripts) ; autres dossiers : lecture et exécution pour les utilisateurs.
/// L'API repose les mêmes droits à son démarrage (ControleLivraisonDemarrage).
/// </summary>
public sealed class PoserDroitsLivraison : CommandeOutil
{
    public override string Nom => "droits_livraison";
    public override string ScriptLivre => "verifier_livraison.ps1";
    public override IReadOnlyList<string> Parametres => ["Racine", "Dossiers", "ServiceApi", "CompteService"];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var racine = a.Obligatoire("Racine");
        if (!Directory.Exists(racine)) throw new ExceptionOutil("Racine de la livraison introuvable : précisez -Racine.");
        racine = Path.GetFullPath(racine);
        var dossiers = a.Liste("Dossiers").ToList();
        if (dossiers.Count == 0) throw new ExceptionOutil("Aucun dossier à protéger.");
        var compte = a.Texte("CompteService");
        if (compte.Length == 0) compte = await ServicesWindows.CompteAsync(c, a.Texte("ServiceApi", "Tracodex API"), ct) ?? "";
        foreach (var d in dossiers)
        {
            var chemin = Path.Combine(racine, d);
            if (!Directory.Exists(chemin)) throw new ExceptionOutil($"Dossier absent : {chemin}");
            c.Droits.Appliquer(chemin, DroitsLivraison.PourDossier(d, compte));
        }
        c.Sortie.EcrireLigne($"[OK] Droits posés : {string.Join(", ", dossiers)} (scripts : administrateurs, système et compte du service seulement).", CouleurSortie.Vert);
        return 0;
    }
}

/// <summary>Pose des droits sur un dossier : isolée pour que les tests vérifient la règle sans toucher au système.</summary>
public interface IPoseDroits
{
    void Appliquer(string dossier, IReadOnlyList<RegleDroit> regles);
}

public sealed class PoseDroitsWindows : IPoseDroits
{
    public void Appliquer(string dossier, IReadOnlyList<RegleDroit> regles) => DroitsLivraison.Appliquer(dossier, regles);
}

internal static class Registre
{
    public static IReadOnlyList<CommandeOutil> Toutes() =>
    [
        new CreerBaseOfficine(),
        new MettreAJourBaseOfficine(),
        new SauvegardePharmacie(),
        new RestaurerPharmacie(),
        new MigrerSecretsServeur(),
        new PasserApiCompteService(),
        new CreerDossierJournaux(),
        new BasculerPcSecours(),
        new PoserDroitsLivraison(),
        new CertificatHttps(),
        new PreparerPrincipal(),
        new OuvrirPortBase(),
        new InitialiserSecondServeur(),
        new BasculerSecondServeur(),
        new RemettreEnSecond(),
        new VerifierSecondServeur(),
        new PartagerGed(),
        new CopierGed(),
        new AutoriserLectureCopieGed(),
        new OuvrirIntervention(),
        new FermerIntervention(),
        new VerifierAdministrateurs(),
    ];
}
