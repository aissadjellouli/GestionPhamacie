using System.Text.RegularExpressions;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Reseau;

// ---- Réseau d'officines : réglage réseau par réseau (exceptions, script 192) et départ d'un réseau depuis le poste (script central 066) ----
// Décision du titulaire du 2026-11-29, « go réseaux sur poste ». Le réglage par catégorie (reseau_adhesion, script 178) reste la valeur par
// défaut ; une exception ne porte que ce qui diffère. Le central reste la seule vérité des adhésions : le poste n'en garde aucune liste.

/// <summary>
/// Exception de réglage d'UN réseau (Reseau : « defaut:national|region|wilaya|daira|commune » ou « entraide:identifiant »). Une valeur vide suit
/// le réglage de la catégorie. La réponse reste « disponible oui/non » : la quantité exacte est réservée au groupe du titulaire.
/// </summary>
public sealed record ExceptionReseau(string Reseau, bool? Actif, bool? ExclurePsychotropes, bool? ExclureSensibles, int? PlafondBoites,
    int? ReserveBoites, int? RecherchesJour)
{
    /// <summary>Aucune valeur réglée : ce n'est pas une exception (le réseau suit sa catégorie).</summary>
    public bool Vide => Actif is null && ExclurePsychotropes is null && ExclureSensibles is null && PlafondBoites is null && ReserveBoites is null && RecherchesJour is null;
}

public interface IReseauExceptionsDepot
{
    Task<IReadOnlyList<ExceptionReseau>> ListerAsync(CancellationToken ct = default);
    /// <summary>Crée ou remplace l'exception du réseau ; l'entrée du journal est écrite dans la MÊME transaction.</summary>
    Task EnregistrerAsync(ExceptionReseau exception, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Supprime l'exception (retour au réglage de la catégorie) ; l'entrée du journal est écrite dans la même transaction, seulement si une ligne existait. Faux : aucune exception.</summary>
    Task<bool> RetirerAsync(string reseau, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Supprime l'exception d'un réseau quitté, sans journal propre (le départ a le sien).</summary>
    Task PurgerAsync(string reseau, CancellationToken ct = default);
}

/// <summary>Règles des exceptions, testées sans base (les contraintes du script 192 les reprennent).</summary>
public static partial class RegleExceptionReseau
{
    public const string Champ = "exception";

    [GeneratedRegex("^(entraide:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|defaut:(national|region|wilaya|daira|commune))$")]
    private static partial Regex CleReseau();

    public static bool CleValide(string? reseau) => reseau is not null && CleReseau().IsMatch(reseau);

    /// <summary>Contrôle ; refus clair, sur le champ en cause. Le groupe du titulaire n'a pas d'exception (un seul réseau dans sa catégorie).</summary>
    public static ExceptionReseau Verifier(ExceptionReseau e)
    {
        if (!CleValide(e.Reseau)) throw new RegleMetierException("Réseau inconnu : seuls les réseaux par défaut et d'entraide ont une exception.", "reseau");
        if (e.PlafondBoites is { } p && (p < 1 || p > RegleReseau.PlafondMax))
            throw new RegleMetierException($"Quantité demandable de 1 à {RegleReseau.PlafondMax} boîtes.", $"{Champ}_plafond");
        if (e.ReserveBoites is { } r && (r < 0 || r > RegleReseau.ReserveMax))
            throw new RegleMetierException($"Réserve de 0 à {RegleReseau.ReserveMax} boîtes.", $"{Champ}_reserve");
        if (e.RecherchesJour is { } n && (n < 1 || n > RegleReseau.RecherchesMax))
            throw new RegleMetierException($"De 1 à {RegleReseau.RecherchesMax} recherches par jour.", $"{Champ}_recherches");
        if (e.Vide)
            throw new RegleMetierException("Réglez au moins une valeur, ou revenez au réglage de la catégorie.", $"{Champ}_vide");
        return e;
    }

    internal static object Valeur(ExceptionReseau? e) => e is null ? new { exception = false } : new
    {
        exception = true, actif = e.Actif, exclure_psychotropes = e.ExclurePsychotropes, exclure_sensibles = e.ExclureSensibles,
        plafond = e.PlafondBoites, reserve = e.ReserveBoites, recherches_jour = e.RecherchesJour
    };
}

/// <summary>Exceptions de réglage enregistrées sur ce poste (droit « reseau.regler »).</summary>
public sealed class ConsulterExceptionsReseau(IReseauExceptionsDepot depot, IPermissionService droits)
{
    public async Task<IReadOnlyList<ExceptionReseau>> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler, "voir les exceptions de réglage des réseaux", ct);
        return await depot.ListerAsync(ct);
    }
}

/// <summary>
/// Règle UNE exception pour un réseau (droit « reseau.regler » ; pack G contrôlé par la route) : action « reseau_exception_regle » au journal
/// des actions avec la valeur avant et après, dans la même transaction. Activer un réseau exige, comme pour une catégorie, la wilaya de la pharmacie.
/// </summary>
public sealed class EnregistrerExceptionReseau(IReseauExceptionsDepot depot, IReseauDepot reseau, IPermissionService droits)
{
    public const string Action = "reseau_exception_regle";

    public async Task ExecuterAsync(ExceptionReseau saisie, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler, "régler un réseau d'officines", ct);
        var e = RegleExceptionReseau.Verifier(saisie);
        if (e.Actif == true && (await reseau.LireAsync(ct)).Localisation.WilayaCode is null)
            throw new RegleMetierException("Réseau d'officines : renseignez au moins la wilaya de la pharmacie pour activer un réseau.", "wilaya");
        var avant = (await depot.ListerAsync(ct)).FirstOrDefault(x => x.Reseau == e.Reseau);
        await depot.EnregistrerAsync(e, utilisateurId, new JournalDansTransaction(Action, "reseau_exception", null, new Dictionary<string, object?>
        {
            ["reseau"] = e.Reseau, ["avant"] = RegleExceptionReseau.Valeur(avant), ["apres"] = RegleExceptionReseau.Valeur(e)
        }, Permissions.ReseauRegler), ct);
    }
}

/// <summary>Revient au réglage de la catégorie pour un réseau (supprime son exception) ; journal « reseau_exception_retiree ».</summary>
public sealed class RetirerExceptionReseau(IReseauExceptionsDepot depot, IPermissionService droits)
{
    public const string Action = "reseau_exception_retiree";

    public async Task ExecuterAsync(string reseau, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler, "régler un réseau d'officines", ct);
        if (!RegleExceptionReseau.CleValide(reseau)) throw new RegleMetierException("Réseau inconnu.", "reseau");
        var avant = (await depot.ListerAsync(ct)).FirstOrDefault(x => x.Reseau == reseau);
        await depot.RetirerAsync(reseau, utilisateurId, new JournalDansTransaction(Action, "reseau_exception", null, new Dictionary<string, object?>
        {
            ["reseau"] = reseau, ["avant"] = RegleExceptionReseau.Valeur(avant)
        }, Permissions.ReseauRegler), ct);
    }
}

// ---- Quitter un réseau depuis le poste ----

/// <summary>Réponse du central au départ. Statut : ok, reseau (clé invalide), auteur, non_membre. Libelle : réseau quitté (message au titulaire).</summary>
public sealed record ReponseQuitter(string Statut, bool Dissous, string? Libelle = null);

/// <summary>Accès au serveur central pour quitter un réseau (implémentation : client du central, même certificat que la synchronisation).</summary>
public interface IClientReseauPoste
{
    /// <summary>Script central 066 : l'officine du certificat quitte le réseau ; <paramref name="auteur"/> : numéro de l'employé du poste, pour le journal du central.</summary>
    Task<ReponseQuitter> QuitterAsync(string adresse, string reseau, long auteur, CancellationToken ct = default);
}

/// <summary>
/// Quitter un réseau (par défaut ou d'entraide) depuis le poste. Droit « reseau.regler » (jamais un simple vendeur), mot de passe de l'employé
/// ressaisi (mécanisme des actions sensibles : mot de passe faux compté avec les essais de connexion), puis demande au serveur central avec le
/// certificat de l'officine : le central applique exactement les règles de ses écrans (départ, dissolution s'il ne reste qu'un membre, votes
/// visant le partant annulés, demandes conclues sans lui ; retrait de l'adhésion pour un réseau par défaut) et reste la seule vérité : le poste ne
/// garde aucune liste d'adhésions. Journal des actions du poste (« reseau_quitte » : qui, réseau, depuis le poste) ; le titulaire est prévenu
/// par une notification quand quelqu'un d'autre que lui quitte un réseau. Rejoindre reste au central (charte, vote, invitation).
/// </summary>
public sealed class QuitterReseau(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, VerificationMotDePasseActuel verification,
    IClientReseauPoste client, IJournal journal, IReseauExceptionsDepot exceptions, IHorloge horloge, IAlertesTitulaire? alertes = null)
{
    public const string Action = "reseau_quitte";
    public const string ChampMotDePasse = "mot_de_passe";
    public const string RefusInjoignable = "Serveur central injoignable : le départ n’a pas été enregistré. Réessayez dans un instant.";
    public const string RefusInattendu = "Réponse du serveur central inattendue : le départ n’a pas été enregistré.";
    public const string RefusNonMembre = "Cette officine n’est plus membre de ce réseau (le serveur central l’a déjà retirée) : la liste va être actualisée.";

    public async Task<ReponseQuitter> ExecuterAsync(string reseau, string? motDePasse, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler, "quitter un réseau d'officines", ct);
        if (!RegleExceptionReseau.CleValide(reseau)) throw new RegleMetierException("Réseau inconnu.", "reseau");
        // Central injoignable ou synchronisation non activée : refusé AVANT de compter un essai de mot de passe
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        var employe = await verification.VerifierAsync(utilisateurId, motDePasse, "reseau_quitter", ChampMotDePasse, ct);

        ReponseQuitter r;
        try { r = await client.QuitterAsync(adresse, reseau, utilisateurId, ct); }
        catch (Exception e) when (e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new RegleMetierException(RefusInjoignable);
        }
        if (r.Statut == "non_membre")
        {
            await exceptions.PurgerAsync(reseau, ct);
            throw new RegleMetierException(RefusNonMembre);
        }
        if (r.Statut != "ok") throw new RegleMetierException(RefusInattendu);

        // Le réseau quitté n'a plus d'exception : un retour dans ce réseau repart du réglage de la catégorie
        await exceptions.PurgerAsync(reseau, ct);
        await journal.EcrireAsync(utilisateurId, Action, "reseau_adhesion", null, new Dictionary<string, object?>
        {
            ["reseau"] = reseau, ["depuis"] = "poste", ["dissous"] = r.Dissous
        }, Permissions.ReseauRegler, ct);
        if (alertes is not null && !await droits.EstTitulaireAsync(utilisateurId, ct))
        {
            var nom = string.IsNullOrWhiteSpace(employe.NomComplet) ? employe.Identifiant : employe.NomComplet;
            var libelle = string.IsNullOrWhiteSpace(r.Libelle) ? "un réseau" : $"« {r.Libelle.Trim()} »";
            await alertes.ReseauQuitteAsync("Réseau d’officines : départ d’un réseau depuis le poste",
                $"{nom} a quitté {libelle} depuis le poste de l’officine" + (r.Dissous ? " ; le réseau d’entraide est dissous (il ne restait plus qu’un membre)." : ".")
                + "\n\nPour y revenir, le titulaire passe par les écrans du serveur central (Réseaux).", ct);
        }
        return r;
    }
}
