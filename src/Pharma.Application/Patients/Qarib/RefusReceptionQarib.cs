using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Patients.Qarib;

// Refus d'une ordonnance Tracodex Qarib à la réception, SANS ouvrir la photo (décisions du titulaire du 2026-12-05, « go C » ; scripts central 099
// et officine 216). Réservé à ceux qui jugent (droit « patients.juger »). Raison obligatoire (liste fermée ; commentaire obligatoire pour « autre »).
// Une photo déjà ouverte ne se décline plus : il faut juger ou signaler. Chaque refus est journalisé, compté dans le suivi du vendeur et, au-delà
// des seuils réglés dans Administration › Caisse (2 par jour, 5 par semaine par défaut), alerte le titulaire comme les annulations de la caisse.

/// <summary>Motifs du refus à la réception (liste fermée, mêmes codes au central). Le motif n'est jamais montré au patient.</summary>
public static class RegleRefusQarib
{
    public const string PasDePharmacien = "pas_de_pharmacien", Fermeture = "fermeture", Surcharge = "surcharge", Autre = "autre";

    public static readonly IReadOnlyList<(string Code, string Libelle)> Motifs =
    [
        (PasDePharmacien, "Pas de pharmacien disponible"), (Fermeture, "Fermeture imminente"), (Surcharge, "Surcharge"), (Autre, "Autre (préciser)"),
    ];

    public static string Libelle(string code) => Motifs.FirstOrDefault(m => m.Code == code).Libelle ?? code;

    /// <summary>Motif de la liste ; commentaire de 3 à 300 caractères, obligatoire pour « autre », sans balise ni caractère de contrôle.</summary>
    public static (string Motif, string? Commentaire) Verifier(string? motif, string? commentaire)
    {
        if (motif is null || Motifs.All(m => m.Code != motif)) throw new RegleMetierException("Choisissez la raison du refus.", "motif");
        var c = string.IsNullOrWhiteSpace(commentaire) ? null : commentaire.Trim();
        if (motif == Autre && c is null) throw new RegleMetierException("Précisez la raison du refus.", "commentaire");
        if (c is not null && (c.Length is < 3 or > 300 || c.Any(ch => char.IsControl(ch) || ch is '<' or '>')))
            throw new RegleMetierException("Commentaire de 3 à 300 caractères, sans < ni >.", "commentaire");
        return (motif, c);
    }

    /// <summary>Alerte seulement au franchissement du seuil (le refus qui le dépasse), une fois par période ; seuil 0 : jamais.</summary>
    public static bool Franchit(int nombre, int seuil) => seuil > 0 && nombre == seuil + 1;
}

/// <summary>Appel du central (script 099). Statuts : ok, format, inconnu, ouverte.</summary>
public interface IClientQaribRefus
{
    Task<string> DeclinerAsync(string adresse, string dossierId, string motif, long employeId, CancellationToken ct = default);
}

/// <summary>Refus enregistré localement (table patient_refus_reception_locale, script 216).</summary>
public sealed record RefusReceptionQarib(long Id, string DossierId, long UtilisateurId, string Employe, string? Poste, string Motif, string? Commentaire, DateTime RefuseLeUtc);

/// <summary>Suivi du vendeur : refus par employé (jour, 7 jours, 30 jours) et par motif sur 30 jours.</summary>
public sealed record SuiviRefusQarib(long UtilisateurId, string Employe, int Jour, int Semaine, int Mois, IReadOnlyDictionary<string, int> ParMotif);

public interface IRefusReceptionQaribDepot
{
    /// <summary>
    /// Dans une seule transaction : le refus, l'effacement de la photo (la ligne quitte la file de tous les postes) et l'entrée du journal ;
    /// rend le nom de l'employé et ses refus du jour et des 7 jours, refus compris, comptés sous verrou de l'employé (alerte de seuil jamais perdue),
    /// et si la photo a bien été effacée par ce refus (faux si un collègue la tenait : elle reste alors à la relève du central).
    /// </summary>
    Task<(string Employe, int Jour, int Semaine, bool Effacee)> EnregistrerAsync(string dossierId, long utilisateurId, string? poste, string motif, string? commentaire, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Retient l'ordonnance pour ce refus, en une seule écriture : seulement si elle est « à juger » et que personne ne l'a prise
    /// (ou que sa prise est échue). Pendant l'appel au central, aucun collègue ne peut l'ouvrir. Faux si un autre l'a déjà prise.
    /// La raison, le commentaire et le poste sont gardés avec la retenue (script 221) : si l'API s'arrête après l'accord du central,
    /// la relève enregistre le refus à l'arrivée de l'ordre d'effacement (<see cref="ConfirmerRetenuAsync"/>).</summary>
    Task<bool> RetenirPourRefusAsync(string dossierId, long utilisateurId, string motif, string? commentaire, string? poste, CancellationToken ct = default);
    /// <summary>
    /// Relève (script 221) : si l'ordonnance est encore retenue pour un refus (raison gardée), enregistre ce refus au nom de l'employé qui la
    /// retenait, à l'heure de la retenue, exactement comme <see cref="EnregistrerAsync"/> (refus, photo effacée, journal, compte sous verrou) ;
    /// null si elle n'est pas retenue pour un refus. Le journal est bâti avec la raison et le poste gardés.
    /// </summary>
    Task<RefusConfirmeQarib?> ConfirmerRetenuAsync(string dossierId, Func<string, string?, JournalDansTransaction> journal, CancellationToken ct = default);
    /// <summary>Rend l'ordonnance retenue par <see cref="RetenirPourRefusAsync"/> quand le central n'a pas accepté le refus.</summary>
    Task RendreApresRefusAsync(string dossierId, long utilisateurId, CancellationToken ct = default);
    /// <summary>Nom de l'employé et ses refus depuis le début du jour (fuseau de l'officine, calculé par la base) et sur 7 jours glissants.</summary>
    Task<(string Employe, int Jour, int Semaine)> CompterAsync(long utilisateurId, CancellationToken ct = default);
    Task<IReadOnlyList<SuiviRefusQarib>> SuiviAsync(CancellationToken ct = default);
    Task<Page<RefusReceptionQarib>> ListerAsync(DemandePage page, CancellationToken ct = default);
}

/// <summary>Refus resté en cours puis enregistré par la relève (script 221) : employé et ses refus du jour et des 7 jours, refus compris.</summary>
public sealed record RefusConfirmeQarib(long UtilisateurId, string Employe, int Jour, int Semaine);

/// <summary>Alerte au titulaire au franchissement des seuils de refus (par employé), comme les annulations de la caisse ; jamais bloquante.</summary>
public static class AlerteSeuilRefusQarib
{
    public static async Task EnvoyerAsync(ISessionsCaisse sessions, IAlertesTitulaire? alertes, string employe, int jour, int semaine, CancellationToken ct)
    {
        if (alertes is null) return;
        var p = await sessions.ParametresAsync(ct);
        if (RegleRefusQarib.Franchit(jour, p.SeuilRefusQaribJour))
            await Notifications.AlerteNonEnvoyeeSignalee.SansBlocageAsync(() => alertes.RefusQaribAsync(employe, jour, p.SeuilRefusQaribJour, "aujourd’hui", ct), "refus Qarib du jour", null);
        if (RegleRefusQarib.Franchit(semaine, p.SeuilRefusQaribSemaine))
            await Notifications.AlerteNonEnvoyeeSignalee.SansBlocageAsync(() => alertes.RefusQaribAsync(employe, semaine, p.SeuilRefusQaribSemaine, "7 derniers jours", ct), "refus Qarib de la semaine", null);
    }
}

public sealed record ResultatRefusQarib(string Statut, string? Message)
{
    public const string Ok = "ok", CentralIndisponible = "central_indisponible", NonEnregistre = "non_enregistre";
}

public sealed class DeclinerDemandeQarib(IQaribDepot depot, IRefusReceptionQaribDepot refus, IClientQaribRefus client, IClientQaribCentral clientCentral, IEnvoiSyncDepot sync, ICertificatSync certificat,
    ISessionsCaisse sessions, IPermissionService droits, IHorloge horloge, IJournal journal, IAlertesTitulaire? alertes = null, ISignauxCaisse? signaux = null)
{
    public const string Action = "patient_refus_reception";
    public const string MessageOuverte = "Cette ordonnance a déjà été ouverte : jugez-la ou signalez-la.";
    public const string MessageInconnue = "Cette ordonnance n’est plus chez votre officine.";
    public const string ActionNonEnregistre = "patient_refus_reception_non_enregistre";
    public const string MessageNonEnregistre =
        "Le refus est parti au serveur central (le patient passe à l’officine suivante), mais il n’a pas pu être enregistré ici. Prévenez le titulaire.";

    public const string MessageReponseIncertaine =
        "Le serveur central n’a pas répondu : le refus est peut-être parti. L’ordonnance reste retenue 10 minutes au plus. "
        + "Si le refus est arrivé, il sera enregistré ici ; sinon l’ordonnance reviendra à juger. Ne recommencez pas tout de suite.";

    /// <summary>Journal d'un refus : mêmes détails que le refus soit enregistré tout de suite ou par la relève (script 221).</summary>
    public static JournalDansTransaction JournalRefus(string dossierId, string motif, string? poste, bool parLaReleve = false)
    {
        var details = new Dictionary<string, object?> { ["dossier"] = dossierId, ["motif"] = motif, ["poste"] = poste };
        if (parLaReleve) details["enregistre_par"] = "releve";
        return new JournalDansTransaction(Action, "patient_ordonnance_locale", null, details, Permissions.PatientsJuger);
    }

    public async Task<ResultatRefusQarib> ExecuterAsync(string dossierId, string? motif, string? commentaire, long utilisateurId, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsJuger, "décliner une ordonnance Tracodex Qarib", ct);
        if (!RegleQarib.DossierIdValide(dossierId)) throw new RegleMetierException(MessageInconnue, "dossier");
        var (m, c) = RegleRefusQarib.Verifier(motif, commentaire);
        var d = await depot.LireAsync(dossierId, ct) ?? throw new RegleMetierException(MessageInconnue, "dossier");
        if (d.Etat != RegleQarib.EtatAJuger) throw new RegleMetierException(d.Etat == RegleQarib.EtatPrise ? MessageOuverte : MessageInconnue, "dossier");
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(ResultatRefusQarib.CentralIndisponible, CentralVitrine.MessageNonActivee);
        // Ordonnance retenue AVANT d'appeler le central : un collègue ne peut plus l'ouvrir pendant le refus (photo jamais effacée sous ses yeux).
        // La raison est gardée avec la retenue (script 221) : un arrêt de l'API après l'accord du central ne perd plus le refus.
        if (!await refus.RetenirPourRefusAsync(dossierId, utilisateurId, m, c, poste, ct))
        {
            // Retenue par un collègue qui décline (état « à juger » conservé, prise non échue) : message propre ; sinon quelqu'un l'a vraiment ouverte
            var apres = await depot.LireAsync(dossierId, ct);
            throw new RegleMetierException(apres is not null && PrendreDemandeQarib.DeclinaisonEnCours(apres, horloge.MaintenantUtc) ? PrendreDemandeQarib.RefusDeclinaisonEnCours : MessageOuverte, "dossier");
        }
        // Les autres postes voient aussitôt « Refus en cours par un collègue » (sinon jusqu'à 60 s plus tard)
        signaux?.Signaler(SortesSignal.QaribFile);
        string statut;
        try { statut = await client.DeclinerAsync(adresse, dossierId, m, utilisateurId, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motifCentral)
        {
            // Central certainement pas atteint (connexion impossible, refus net) : l'ordonnance est rendue tout de suite, on peut réessayer
            if (JugerDemandeQarib.JugementCertainementNonRecu(e))
            {
                await refus.RendreApresRefusAsync(dossierId, utilisateurId, CancellationToken.None);
                return new(ResultatRefusQarib.CentralIndisponible, CentralVitrine.Message(motifCentral));
            }
            // Réponse non reçue (délai dépassé, erreur du central, connexion coupée) : le central a peut-être enregistré le refus. La retenue et
            // sa raison sont gardées : si l'ordre d'effacement arrive, la relève enregistre le refus (script 221) ; sinon le filet remet
            // l'ordonnance à juger au bout de 10 minutes et alerte le titulaire.
            return new(ResultatRefusQarib.CentralIndisponible, MessageReponseIncertaine);
        }
        catch { await refus.RendreApresRefusAsync(dossierId, utilisateurId, CancellationToken.None); throw; }
        if (statut != "ok") await refus.RendreApresRefusAsync(dossierId, utilisateurId, CancellationToken.None);
        if (statut == "ouverte") throw new RegleMetierException(MessageOuverte, "dossier");
        if (statut != "ok") throw new RegleMetierException(MessageInconnue, "dossier");

        // Refus, effacement de la photo et journal : tout ou rien. Le central a déjà accepté : un échec ici est tracé à part, jamais silencieux.
        var journalRefus = JournalRefus(dossierId, m, poste);
        var details = journalRefus.Details;
        (string Employe, int Jour, int Semaine, bool Effacee) compte;
        try
        {
            compte = await refus.EnregistrerAsync(dossierId, utilisateurId, poste, m, c, journalRefus, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // La retenue n'est PAS rendue : la raison y reste gardée, et la relève enregistrera le refus à l'arrivée de l'ordre d'effacement
            // du central (script 221). Sans ordre, le filet remet l'ordonnance à juger au bout de 10 minutes.
            try { await journal.EcrireAsync(utilisateurId, ActionNonEnregistre, "patient_ordonnance_locale", null, details, Permissions.PatientsJuger, ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { /* base indisponible : le message au pharmacien reste la trace */ }
            signaux?.Signaler(SortesSignal.QaribFile);
            return new(ResultatRefusQarib.NonEnregistre, MessageNonEnregistre);
        }
        signaux?.Signaler(SortesSignal.QaribFile);
        // Accusé seulement si la photo a été effacée ici : sinon un collègue la tenait, et l'ordre d'effacement sera rendu par le central à la relève
        if (compte.Effacee) await AccuserEffacementAsync(dossierId, ct);

        // Alerte au titulaire au franchissement des seuils (par employé), comme les annulations de la caisse ; jamais bloquante
        await AlerteSeuilRefusQarib.EnvoyerAsync(sessions, alertes, compte.Employe, compte.Jour, compte.Semaine, ct);
        return new(ResultatRefusQarib.Ok, null);
    }

    // Accusé d'effacement au central, jamais bloquant (rendu à la relève sinon)
    private Task AccuserEffacementAsync(string dossierId, CancellationToken ct) =>
        JugerDemandeQarib.AccuserEffacementAsync(sync, certificat, clientCentral, horloge, dossierId, ct);
}

/// <summary>Suivi des refus à la réception (droit « patients.juger » : pharmaciens et titulaire).</summary>
public sealed class SuivreRefusQarib(IRefusReceptionQaribDepot refus, IPermissionService droits)
{
    public async Task<(IReadOnlyList<SuiviRefusQarib> Suivi, Page<RefusReceptionQarib> Derniers)> ExecuterAsync(DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsJuger, "voir le suivi des refus Tracodex Qarib", ct);
        return (await refus.SuiviAsync(ct), await refus.ListerAsync(page, ct));
    }
}
