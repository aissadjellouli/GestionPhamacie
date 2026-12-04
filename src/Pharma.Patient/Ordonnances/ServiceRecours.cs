using System.Text.Json;
using Npgsql;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Ordonnances;

/// <summary>
/// Recours du patient après une suspension ou une clôture (plan T13, § 13 Q4 : un seul recours par décision, réponse motivée de l'éditeur
/// en 7 jours). Le texte (500 caractères au plus) n'est jamais journalisé et ne doit contenir aucune donnée de santé (avertissement de la PWA).
/// </summary>
public sealed class ServiceRecours(DepotPatient depot, DepotOrdonnances dep, TimeProvider horloge, ILogger<ServiceRecours> journal)
{
    public const int TexteMax = 500;

    /// <summary>
    /// Dépose un recours. « suspension » exige un compte suspendu, « cloture » un compte clos. Codes : parametres (400 : décision inconnue ou texte
    /// trop long), etat_incompatible (409), recours_deja_depose (409).
    /// </summary>
    public async Task<Resultat<RecoursDto>> DeposerAsync(LigneSession s, string? decision, string? texte, CancellationToken ct)
    {
        if (decision is not ("suspension" or "cloture")) return Resultat<RecoursDto>.Echec(400, "parametres");
        var nettoye = string.IsNullOrWhiteSpace(texte) ? null : texte.Trim();
        if (nettoye is { Length: > TexteMax } || (nettoye?.Any(char.IsControl) ?? false)) return Resultat<RecoursDto>.Echec(400, "parametres");
        var attendu = decision == "suspension" ? EtatsCompte.Suspendu : EtatsCompte.Clos;
        if (s.Etat != attendu) return Resultat<RecoursDto>.Echec(409, "etat_incompatible");
        var (suspenduLe, closLe) = await dep.DatesDecisionAsync(s.CompteId, ct);
        var decisionLe = decision == "suspension" ? suspenduLe : closLe;
        if (decisionLe is null) return Resultat<RecoursDto>.Echec(409, "etat_incompatible");

        var maintenant = horloge.GetUtcNow();
        var id = Guid.NewGuid();
        try
        {
            await depot.TransactionAsync(async tx =>
            {
                await dep.CreerRecoursAsync(tx, id, s.CompteId, decision, decisionLe.Value, nettoye, maintenant, ct);
                await dep.AjouterSortantAsync(tx, "recours", null,
                    JsonSerializer.Serialize<ElementReleveV1>(new ElementRecoursV1(0, id, s.Pseudonyme, decision, decisionLe.Value, nettoye), JsonRelais.Options), maintenant, ct);
                return 0;
            }, ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Resultat<RecoursDto>.Echec(409, "recours_deja_depose");
        }
        journal.LogInformation("Recours déposé ({Decision})", decision);
        return Resultat<RecoursDto>.Ok(new RecoursDto(id, decision, Textes.HeureAlgerie(decisionLe.Value), "ouvert", null, Textes.HeureAlgerie(maintenant), null));
    }

    public async Task<IReadOnlyList<RecoursDto>> ListerAsync(LigneSession s, CancellationToken ct) =>
        (await dep.RecoursDuCompteAsync(s.CompteId, ct))
        .Select(r => new RecoursDto(r.Id, r.Decision, Textes.HeureAlgerie(r.DecisionLe), r.Etat, r.Reponse, Textes.HeureAlgerie(r.CreeLe),
            r.ReponduLe is { } x ? Textes.HeureAlgerie(x) : null)).ToList();
}
