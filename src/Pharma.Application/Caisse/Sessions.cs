using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Caisse;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Caisse;

/// <summary>VersementCloture : « manuel » (saisi en Trésorerie) ou « automatique » (compté moins le fond par défaut porté au coffre à la clôture).</summary>
public sealed record ParametresCaisse(bool ComptageAveugle, decimal FondCaisseDefaut, decimal SeuilEcart, int DeconnexionMinutes, string VersementCloture = "manuel",
    decimal PlafondCreditDefaut = 0, int SeuilAnnulations = 0, bool AutorisationParCode = true,
    decimal SeuilEcartChifa = Pharma.Domain.Ventes.EcartPrixChifa.SeuilParDefaut, decimal SeuilSortieTiroir = 2000,
    int DelaiVoletChifaJours = RapprocherVoletChifa.DelaiParDefaut, int JoursAlerteFinDroit = 30,
    int DelaiDepotChifaJours = Pharma.Domain.Ventes.RegleBordereau.DelaiDepotParDefaut,
    int DelaiPaiementBordereauJours = Pharma.Domain.Ventes.RegleBordereau.DelaiPaiementParDefaut,
    bool ExigerProduitsRepriseHistorique = true, decimal FaeChifa = Pharma.Domain.Ventes.RegleFaeChifa.ParDefaut,
    int SeuilRefusQaribJour = 2, int SeuilRefusQaribSemaine = 5,   // script 216 : alerte au-delà de ces refus Qarib par employé (0 : pas d'alerte)
    int AttenteMaxParPoste = GererVentesEnAttente.MaxParPoste);   // script 224 : ventes en attente par poste, 5 à 200 (décision du 2026-12-09)

/// <summary>Données d'une session pour l'écran et le rapport.</summary>
public sealed record DetailSession(
    long Id, long UtilisateurId, string Employe, string Poste, DateTime OuverteLe, decimal FondCaisse,
    DateTime? FermeeLe, decimal? VentesEspeces, decimal? Attendu, decimal? Compte, decimal? Ecart,
    int NombreVentes, decimal TotalVentes, IReadOnlyList<LigneComptage> Comptage, IReadOnlyList<string>? Vendeurs = null, bool Releve = false,
    IReadOnlyList<LigneTiroir>? LignesTiroir = null, decimal AvoirsUtilises = 0, string? SceauFiscal = null)
{
    /// <summary>Titre du rapport PDF : une relève laisse la caisse ouverte (une nouvelle session la suit), ce n'est pas une clôture.</summary>
    public string TitreRapport => Releve ? "Rapport de relève de caisse" : "Rapport de clôture de caisse";
    /// <summary>Libellé de l'heure de fin dans le rapport.</summary>
    public string LibelleFin => Releve ? "Relève" : "Clôture";
}

public sealed record Vendeur(long Id, string Nom);

/// <summary>
/// Une caisse ouverte par poste (un tiroir) : plusieurs employés y vendent, chaque vente garde son vendeur.
/// </summary>
public interface ISessionsCaisse
{
    Task<SessionCaisse?> SessionDuPosteAsync(string poste, CancellationToken ct = default);
    /// <param name="releveDe">Session clôturée par une relève, juste avant celle-ci.</param>
    Task<long> OuvrirAsync(long utilisateurId, string poste, decimal fondCaisse, long? releveDe = null, CancellationToken ct = default);
    /// <summary>Employés qui ont vendu pendant la session.</summary>
    Task<IReadOnlyList<Vendeur>> VendeursAsync(long sessionId, CancellationToken ct = default);
    Task<decimal> VentesEspecesAsync(long sessionId, CancellationToken ct = default);
    Task CloturerAsync(long sessionId, Comptage comptage, ResultatCloture resultat, CancellationToken ct = default);
    Task<DetailSession?> DetailAsync(long sessionId, CancellationToken ct = default);
    /// <summary>Nom de l'employé (celui qui clôture ou fait la relève, nommé dans l'alerte d'écart), null s'il est introuvable.</summary>
    Task<string?> NomEmployeAsync(long utilisateurId, CancellationToken ct = default);
    Task<ParametresCaisse> ParametresAsync(CancellationToken ct = default);
    Task ModifierParametresAsync(ParametresCaisse parametres, CancellationToken ct = default);
    /// <summary>Sorties (par motif) et entrées du tiroir de la session (script 096), nettes des corrections, pour le récapitulatif.</summary>
    Task<IReadOnlyList<LigneTiroir>> LignesTiroirAsync(long sessionId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LigneTiroir>>([]);
}

/// <summary>État de la caisse pour le poste. Les montants attendus ne sont donnés qu'avec le droit de voir les écarts.</summary>
public sealed record EtatCaisse(
    long? SessionId, DateTime? OuverteLe, decimal? FondCaisse, string? Poste,
    ParametresCaisse Parametres, bool PeutVoirEcart, decimal? VentesEspecesVisibles, string? OuvertePar = null);

public static class PosteCaisse
{
    /// <summary>Le poste identifie le tiroir : sans nom de poste, pas de caisse.</summary>
    public static string Exiger(string? poste) => string.IsNullOrWhiteSpace(poste)
        ? throw new RegleMetierException("Poste inconnu : le poste doit être nommé (TRACODEX_POSTE) pour utiliser la caisse.")
        : poste.Trim();
}

public sealed class ObtenirEtatCaisse(ISessionsCaisse sessions, IPermissionService droits)
{
    public async Task<EtatCaisse> ExecuterAsync(long utilisateurId, string? poste, CancellationToken ct = default)
    {
        var parametres = await sessions.ParametresAsync(ct);
        var voirEcart = await droits.APermissionAsync(utilisateurId, Permissions.CaisseVoirEcart, ct);
        var session = await sessions.SessionDuPosteAsync(PosteCaisse.Exiger(poste), ct);
        if (session is null)
            return new EtatCaisse(null, null, null, null, parametres, voirEcart, null);

        // Comptage aveugle : l'attendu reste caché tant que la caisse n'est pas comptée
        decimal? especes = !parametres.ComptageAveugle && voirEcart
            ? await sessions.VentesEspecesAsync(session.Id, ct)
            : null;
        return new EtatCaisse(session.Id, session.OuverteLe, session.FondCaisse, session.Poste, parametres, voirEcart, especes, session.OuvertePar);
    }
}

public sealed class OuvrirSessionCaisse(ISessionsCaisse sessions)
{
    public async Task<long> ExecuterAsync(long utilisateurId, string? poste, decimal? fondCaisse, CancellationToken ct = default)
    {
        var nomPoste = PosteCaisse.Exiger(poste);
        if (await sessions.SessionDuPosteAsync(nomPoste, ct) is { } ouverte)
            throw new RegleMetierException(
                $"La caisse de ce poste est déjà ouverte (par {ouverte.OuvertePar ?? "un collègue"}) : vendez dessus, ou faites une relève.");
        var fond = fondCaisse ?? (await sessions.ParametresAsync(ct)).FondCaisseDefaut;
        SessionCaisse.VerifierFond(fond);
        return await sessions.OuvrirAsync(utilisateurId, nomPoste, fond, null, ct);
    }
}

/// <summary>
/// Résultat de clôture tel qu'affiché : sans le droit « caisse.voir_ecart », seul le total compté est rendu.
/// </summary>
public sealed record ClotureVue(
    long SessionId, decimal Compte, decimal? FondCaisse, decimal? VentesEspeces, decimal? Attendu,
    decimal? Ecart, bool? AuDelaDuSeuil, decimal? SeuilEcart, IReadOnlyList<LigneTiroir>? LignesTiroir = null);

public sealed class CloturerSessionCaisse(ISessionsCaisse sessions, IPermissionService droits, IJournal journal, Notifications.IAlertesTitulaire? alertes = null,
    ITraceErreurs? trace = null, Fiscal.ScellerClotureCaisse? scellerFiscal = null)
{
    /// <summary>Message (et champ) du refus d'une clôture à 0 DA compté sans confirmation explicite.</summary>
    public const string ConfirmationZero = "Vous clôturez avec 0 DA compté : confirmez.";

    /// <param name="confirmerZero">Clôture avec 0 DA compté : accepté seulement sur confirmation explicite (oubli de saisie fréquent).</param>
    /// <param name="releve">Clôture faite par une relève (<see cref="ReleverCaisse"/>) : dite ainsi au journal et dans l'alerte.</param>
    public async Task<ClotureVue> ExecuterAsync(long utilisateurId, string? poste, IReadOnlyDictionary<string, decimal> saisies, CancellationToken ct = default,
        bool confirmerZero = false, bool releve = false)
    {
        // Relève et clôture : droit « caisse.cloturer » (085), autorisable par le code comptoir d'un ayant droit
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseCloturer, releve ? "faire la relève" : "clôturer la caisse", ct);
        var session = await sessions.SessionDuPosteAsync(PosteCaisse.Exiger(poste), ct)
                      ?? throw new RegleMetierException("Aucune caisse ouverte à clôturer sur ce poste.");
        var parametres = await sessions.ParametresAsync(ct);
        var comptage = Comptage.Depuis(saisies);
        if (comptage.Total == 0 && !confirmerZero) throw new RegleMetierException(ConfirmationZero, "confirmer_zero");
        var resultat = session.Cloturer(comptage, await sessions.VentesEspecesAsync(session.Id, ct), parametres.SeuilEcart);

        await sessions.CloturerAsync(session.Id, comptage, resultat, ct);
        // Clôture journalière scellée (lot 3) : sceau du journal des ventes, rapport archivé. Un échec ne défait pas la clôture :
        // la tâche planifiée rattrape les sessions non scellées
        if (scellerFiscal is not null)
            try
            {
                await scellerFiscal.ExecuterAsync(session.Id, utilisateurId, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                trace?.Erreur($"Sceau de la clôture de caisse {session.Id} impossible (rattrapé par la tâche planifiée)", e);
            }
        // Tout écart non nul est inscrit au journal des actions (notifié dans le logiciel), au nom de celui qui clôture (ou fait la relève) ;
        // au-delà du seuil, il est marqué
        if (resultat.Ecart != 0)
        {
            var details = new Dictionary<string, object?>
            {
                ["attendu"] = resultat.Attendu, ["compte"] = resultat.Compte,
                ["ecart"] = resultat.Ecart, ["seuil"] = parametres.SeuilEcart, ["au_dela_du_seuil"] = resultat.AuDelaDuSeuil
            };
            if (releve) details["releve"] = true;
            await journal.EcrireAsync(utilisateurId, "ecart_caisse", "session_caisse", session.Id, details, null, ct);
        }

        // Alerte du titulaire (e-mail pour tout écart, SMS au-delà du seuil d'alerte) : la clôture reste valide même si la mise en file
        // échoue (journal du serveur, bandeau de l'accueil du titulaire). L'alerte nomme celui qui a compté la caisse (clôture ou relève),
        // pas celui qui l'a ouverte.
        if (alertes is not null && resultat.Ecart != 0)
            await Notifications.AlerteNonEnvoyeeSignalee.SansBlocageAsync(async () =>
                    await alertes.EcartCaisseAsync(await sessions.NomEmployeAsync(utilisateurId, ct) ?? "employé", session.Poste, resultat.Ecart,
                        parametres.SeuilEcart, ct, releve),
                $"écart de caisse ({session.Poste})", trace);

        if (!await droits.APermissionAsync(utilisateurId, Permissions.CaisseVoirEcart, ct))
            return new ClotureVue(session.Id, resultat.Compte, null, null, null, null, null, null);
        // Sorties et entrées du tiroir (script 096) : lignes séparées du récapitulatif, déjà comprises dans l'attendu
        return new ClotureVue(session.Id, resultat.Compte, resultat.FondCaisse, resultat.VentesEspeces,
            resultat.Attendu, resultat.Ecart, resultat.AuDelaDuSeuil, parametres.SeuilEcart, await sessions.LignesTiroirAsync(session.Id, ct));
    }
}

public sealed record Releve(ClotureVue Cloture, long NouvelleSessionId);

/// <summary>
/// Relève au changement d'équipe (facultative) : le tiroir est compté, la session se clôture avec ce comptage
/// et une nouvelle s'ouvre aussitôt, avec l'argent compté comme fond. L'écart de chaque période est ainsi attribué.
/// </summary>
public sealed class ReleverCaisse(ISessionsCaisse sessions, CloturerSessionCaisse cloturer, IJournal journal)
{
    public async Task<Releve> ExecuterAsync(long utilisateurId, string? poste, IReadOnlyDictionary<string, decimal> saisies, CancellationToken ct = default,
        bool confirmerZero = false)
    {
        var nomPoste = PosteCaisse.Exiger(poste);
        var precedente = await sessions.SessionDuPosteAsync(nomPoste, ct) ?? throw new RegleMetierException("Aucune caisse ouverte sur ce poste.");
        var cloture = await cloturer.ExecuterAsync(utilisateurId, nomPoste, saisies, ct, confirmerZero, releve: true);
        var nouvelle = await sessions.OuvrirAsync(utilisateurId, nomPoste, cloture.Compte, precedente.Id, ct);
        await journal.EcrireAsync(utilisateurId, "releve_caisse", "session_caisse", nouvelle,
            new Dictionary<string, object?> { ["poste"] = nomPoste, ["session_precedente"] = precedente.Id, ["fond"] = cloture.Compte }, null, ct);
        return new Releve(cloture, nouvelle);
    }
}

public interface IDocumentsPdf
{
    /// <summary>Rapport de clôture ; avec <paramref name="avecEcart"/> faux, ni attendu ni écart n'y figurent.</summary>
    byte[] RapportCloture(DetailSession session, bool avecEcart, decimal seuilEcart, string? pharmacie);
}

/// <summary>Rapport PDF d'une session : la sienne, ou n'importe laquelle avec le droit de voir les écarts.</summary>
public sealed class ObtenirRapportCloture(ISessionsCaisse sessions, IPermissionService droits, IDocumentsPdf pdf, Administration.IPharmacie pharmacie,
    Fiscal.IJournalFiscalDepot? fiscal = null, Integrite.IIntegriteDepot? integrite = null)
{
    public async Task<(byte[] Contenu, string NomFichier)?> ExecuterAsync(long sessionId, long utilisateurId, CancellationToken ct = default)
    {
        var detail = await sessions.DetailAsync(sessionId, ct);
        if (detail is null) return null;
        var voirEcart = await droits.APermissionAsync(utilisateurId, Permissions.CaisseVoirEcart, ct);
        // Caisse partagée : celui qui l'a ouverte et ceux qui y ont vendu ont accès au rapport
        var vendeurs = await sessions.VendeursAsync(sessionId, ct);
        if (detail.UtilisateurId != utilisateurId && vendeurs.All(v => v.Id != utilisateurId) && !voirEcart)
            throw new DroitRefuseException(Permissions.CaisseVoirEcart, "consulter la clôture d’une caisse où vous n’avez pas vendu");
        detail = detail with { Vendeurs = vendeurs.Select(v => v.Nom).ToList(), LignesTiroir = await sessions.LignesTiroirAsync(sessionId, ct) };
        if (detail.FermeeLe is null)
            throw new RegleMetierException("La session n’est pas encore clôturée.");
        // Sceau de la clôture journalière (lot 3), imprimé sur le rapport
        if (fiscal is not null && integrite is not null && await fiscal.ClotureSessionAsync(sessionId, ct) is { } scellee)
            detail = detail with { SceauFiscal = Fiscal.TexteSceau.Pour(scellee, (await integrite.ParametresAsync(ct)).FormatExportSceau) };
        var parametres = await sessions.ParametresAsync(ct);
        var nomPharmacie = (await pharmacie.LireAsync(ct)).Nom;
        var contenu = pdf.RapportCloture(detail, voirEcart, parametres.SeuilEcart, nomPharmacie);
        return (contenu, $"{(detail.Releve ? "releve" : "cloture")}_{detail.FermeeLe.Value.ToLocalTime():yyyyMMdd_HHmm}_{sessionId}.pdf");
    }
}

public sealed class ObtenirParametresCaisse(ISessionsCaisse sessions)
{
    public Task<ParametresCaisse> ExecuterAsync(CancellationToken ct = default) => sessions.ParametresAsync(ct);
}

public sealed class ModifierParametresCaisse(ISessionsCaisse sessions, IJournal journal)
{
    public async Task ExecuterAsync(ParametresCaisse p, long utilisateurId, CancellationToken ct = default)
    {
        if (p.FondCaisseDefaut < 0 || p.SeuilEcart < 0)
            throw new RegleMetierException("Le fond de caisse et le seuil d’écart ne peuvent pas être négatifs.", "fond_caisse");
        if (p.SeuilRefusQaribJour is < 0 or > 50 || p.SeuilRefusQaribSemaine is < 0 or > 200)
            throw new RegleMetierException("Les seuils de refus Tracodex Qarib vont de 0 (pas d’alerte) à 50 par jour et 200 par semaine.", "seuil_refus_qarib_jour");
        if (p.AttenteMaxParPoste is < GererVentesEnAttente.MaxParPosteMin or > GererVentesEnAttente.MaxParPosteMax)
            throw new RegleMetierException($"Ventes en attente par poste : de {GererVentesEnAttente.MaxParPosteMin} à {GererVentesEnAttente.MaxParPosteMax}.", "attente_max_par_poste");
        if (p.SeuilAnnulations is < 0 or > 100)
            throw new RegleMetierException("Le seuil d’annulations doit être compris entre 0 (pas d’alerte) et 100.", "seuil_annulations");
        if (p.PlafondCreditDefaut < 0)
            throw new RegleMetierException("Le plafond de crédit proposé ne peut pas être négatif.", "plafond_defaut");
        if (p.SeuilSortieTiroir is < 0 or > 100_000_000)
            throw new RegleMetierException("Le seuil de validation des sorties du tiroir doit être positif ou nul (DA).", "seuil_sortie_tiroir");
        if (p.SeuilEcartChifa is < 0 or > 1_000_000)
            throw new RegleMetierException("Le seuil d’écart de prix Chifa doit être positif ou nul (DA par boîte).", "seuil_ecart_chifa");
        Pharma.Domain.Ventes.RegleFaeChifa.Verifier(p.FaeChifa);
        if (p.DelaiVoletChifaJours is < 1 or > 365)
            throw new RegleMetierException("Le délai des ventes en attente de volet Chifa doit être compris entre 1 et 365 jours.", "delai_volet_chifa");
        if (p.DelaiDepotChifaJours is < 1 or > 365)
            throw new RegleMetierException("Le délai de dépôt des ventes Chifa doit être compris entre 1 et 365 jours.", "delai_depot_chifa");
        if (p.DelaiPaiementBordereauJours is < 1 or > 365)
            throw new RegleMetierException("Le délai de paiement d’un bordereau doit être compris entre 1 et 365 jours.", "delai_paiement_bordereau");
        if (p.JoursAlerteFinDroit is < 0 or > 365)
            throw new RegleMetierException("L’alerte de fin de droits Chifa doit être comprise entre 0 et 365 jours.", "jours_alerte_fin_droit");
        if (p.DeconnexionMinutes is < 0 or > 240)
            throw new RegleMetierException("La déconnexion automatique doit être comprise entre 0 (désactivée) et 240 minutes.", "deconnexion");
        if (p.VersementCloture is not ("manuel" or "automatique"))
            throw new RegleMetierException("Versement des caisses au coffre : « manuel » ou « automatique ».");
        var avant = await sessions.ParametresAsync(ct);
        await sessions.ModifierParametresAsync(p, ct);
        await journal.EcrireAsync(utilisateurId, "parametres_caisse", "parametre_caisse", 1,
            new Dictionary<string, object?> { ["avant"] = avant, ["apres"] = p }, Permissions.AdminParametres, ct);
    }
}

public sealed class ConsulterJournal(IJournalLecture journal)
{
    public Task<IReadOnlyList<EntreeJournal>> ExecuterAsync(CancellationToken ct = default) => journal.DernieresAsync(200, ct);

    /// <summary>Employés du journal, pour la liste du filtre « Employé ».</summary>
    public Task<IReadOnlyList<string>> EmployesAsync(CancellationToken ct = default) => journal.EmployesAsync(ct);

    /// <summary>Journal paginé et filtré (période, employé) : plus aucune action n'est hors d'atteinte au-delà des 200 dernières.</summary>
    public Task<Page<EntreeJournal>> PageAsync(DateOnly? du, DateOnly? au, string? employe, DemandePage page, CancellationToken ct = default,
        string? categorie = null)
    {
        if (du is { } d && au is { } a && a < d) throw new RegleMetierException("La période du journal est inversée.");
        string[]? actions = null;
        if (!string.IsNullOrWhiteSpace(categorie) && !CategoriesJournal.Actions.TryGetValue(categorie.Trim(), out actions))
            throw new RegleMetierException("Catégorie du journal inconnue.");
        return journal.PageAsync(new FiltreJournal(du, au, string.IsNullOrWhiteSpace(employe) ? null : employe.Trim(), actions), page, ct);
    }
}
