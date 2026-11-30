using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Securite;

/// <summary>Adresse du client de la requête en cours (revue n° 52) ; null hors requête.</summary>
public interface IAdresseClient
{
    string? Adresse { get; }
}

/// <summary>
/// Ressaisie du mot de passe de l'employé connecté avant une action sensible (mécanisme de « Changer mon mot de passe », extrait
/// le 2026-11-18 pour « Repartir sur une nouvelle époque ») : chaque refus inscrit au journal ; bloqué, l'action est refusée avant même
/// la vérification. Revue n° 52 (validé par le titulaire le 2026-11-30) : un mot de passe faux est compté sous la même partition que la
/// connexion (identifiant + adresse du client, même blocage) ET sous l'identifiant seul (ressaisies venues de plusieurs adresses).
/// </summary>
public sealed class VerificationMotDePasseActuel(IComptesLecture comptes, IVerificateurMotDePasse verificateur, IJournal journal,
    EssaisConnexion? essais = null, IHorloge? horloge = null, IAdresseClient? client = null)
{
    /// <param name="contexte">Action demandée (détail du journal en cas de refus).</param>
    /// <param name="champ">Champ de l'écran où afficher le refus.</param>
    public async Task<Utilisateur> VerifierAsync(long utilisateurId, string? motDePasse, string contexte, string champ, CancellationToken ct = default)
    {
        var compte = await comptes.ParIdAsync(utilisateurId, ct);
        if (compte is null || !compte.Actif) throw new RegleMetierException("Compte introuvable ou désactivé.");
        var maintenant = horloge?.MaintenantUtc ?? DateTime.UtcNow;
        var nom = compte.Identifiant.Trim();
        var partition = EssaisConnexion.Partition(nom, client?.Adresse);
        var cles = partition == nom ? new[] { nom } : [partition, nom];
        if (essais is not null && cles.Select(c => essais.BloqueJusqu(c, maintenant)).Where(j => j is not null).Max() is { } jusqu)
            throw new RegleMetierException(
                $"Mot de passe bloqué après {EssaisConnexion.EssaisMax} mots de passe faux : réessayez après {jusqu.ToLocalTime():HH:mm}.", champ);
        if (string.IsNullOrEmpty(motDePasse) || !verificateur.Verifier(motDePasse, compte.MotDePasseHash))
        {
            // Les deux compteurs sont toujours notés (jamais court-circuités)
            var bloque = essais is not null && cles.Select(c => essais.NoterEchec(c, maintenant)).ToList().Any(b => b);
            await journal.EcrireAsync(compte.Id, bloque ? "connexion_bloquee" : "mot_de_passe_actuel_refuse", "utilisateur", compte.Id,
                new Dictionary<string, object?> { ["contexte"] = contexte }, null, ct);
            throw new RegleMetierException(bloque
                ? $"Mot de passe bloqué {EssaisConnexion.Blocage.TotalMinutes:0} minutes après {EssaisConnexion.EssaisMax} mots de passe faux."
                : "Mot de passe actuel incorrect.", champ);
        }
        if (essais is not null) foreach (var c in cles) essais.NoterSucces(c);
        return compte;
    }
}
