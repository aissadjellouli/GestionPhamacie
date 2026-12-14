using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;

namespace Pharma.Application.Patients;

// ---- Patients inactifs : anonymisation (lot « petits correctifs », décisions du titulaire du 2026-12-13 ; loi 18-07 ; script 248) ----
// Anonymisation, jamais suppression : nom remplacé par « Patient anonymisé », prénom, date de naissance, téléphone, n° d'assuré, e-mail,
// lien et droits effacés ; la fiche garde son identifiant (ventes, factures et journaux chaînés intacts). N années (6 par défaut, réglable
// de 6 à 30) après le dernier passage. DÉSACTIVÉE par défaut (à valider par le juriste) ; titulaire seul. Exclus : registre des
// psychotropes et ordonnancier, pièces fiscales encore à conserver, crédit en cours, dossier Chifa non soldé, demande de droit ouverte,
// achat d'un lot rappelé (bloqué). Chaque passage est noté au journal des actions (nombre seulement, aucun nom).

public sealed record ReglageAnonymisation(bool Active, int Annees, DateTime? DerniereExecution, int? DernierNombre);

public interface IAnonymisationPatients
{
    Task<ReglageAnonymisation> LireAsync(CancellationToken ct = default);
    Task EnregistrerAsync(bool active, int annees, long utilisateurId, CancellationToken ct = default);
    /// <summary>Simulation : nombre de patients concernés, rien n'est modifié. Sinon : anonymise (au plus 1 000 par passage).</summary>
    Task<int> ExecuterAsync(bool simulation, long? utilisateurId, CancellationToken ct = default);
}

public static class RegleAnonymisation
{
    public const int AnneesMin = 6, AnneesMax = 30;

    public static void VerifierAnnees(int annees)
    {
        if (annees is < AnneesMin or > AnneesMax)
            throw new RegleMetierException($"Anonymisation des patients inactifs : de {AnneesMin} à {AnneesMax} ans après le dernier passage.", "annees");
    }
}

public sealed class AnonymiserPatientsInactifs(IAnonymisationPatients depot, IPermissionService droits, IJournal journal)
{
    public async Task<ReglageAnonymisation> LireAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter l'anonymisation des patients inactifs", ct);
        return await depot.LireAsync(ct);
    }

    public async Task ReglerAsync(bool active, int annees, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "régler l'anonymisation des patients inactifs", ct);
        RegleAnonymisation.VerifierAnnees(annees);
        var avant = await depot.LireAsync(ct);
        if (avant.Active == active && avant.Annees == annees) return;
        await depot.EnregistrerAsync(active, annees, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, "anonymisation_reglage", "parametre_anonymisation", 1, new Dictionary<string, object?>
        {
            ["avant"] = new { active = avant.Active, annees = avant.Annees }, ["apres"] = new { active, annees }
        }, null, ct);
    }

    /// <summary>Simulation (toujours permise au titulaire) ou passage réel (réglage activé) ; le passage réel est journalisé.</summary>
    public async Task<int> ExecuterAsync(bool simulation, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "anonymiser les patients inactifs", ct);
        if (!simulation && !(await depot.LireAsync(ct)).Active)
            throw new RegleMetierException("L’anonymisation des patients inactifs est désactivée : activez-la d’abord (titulaire).", "active");
        var n = await depot.ExecuterAsync(simulation, utilisateurId, ct);
        if (!simulation && n > 0)
            await journal.EcrireAsync(utilisateurId, "patients_anonymises", "patient", null, new Dictionary<string, object?> { ["nombre"] = n }, null, ct);
        return n;
    }

    /// <summary>Passage automatique quotidien (tâche de fond) : rien si le réglage est désactivé ; trace sans utilisateur.</summary>
    public async Task<int> ExecuterAutomatiqueAsync(CancellationToken ct = default)
    {
        if (!(await depot.LireAsync(ct)).Active) return 0;
        var n = await depot.ExecuterAsync(false, null, ct);
        if (n > 0)
            await journal.EcrireSansUtilisateurAsync("patients_anonymises", "patient", null,
                new Dictionary<string, object?> { ["nombre"] = n, ["automatique"] = true }, ct);
        return n;
    }
}
