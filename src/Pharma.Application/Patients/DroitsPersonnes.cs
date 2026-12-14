using Pharma.Application.Administration;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Patients;

// ---- Droits des patients : accès et rectification gratuits sous 10 jours (loi 18-07, art. 35 ; script 243) ----

/// <summary>
/// Demande d'un patient. <paramref name="Delai"/> : « en_retard », « proche », « dans_les_temps » ou « close ». <paramref name="IdentiteVerifiee"/> :
/// comment l'identité a été vérifiée (jamais le numéro de la pièce). <paramref name="Rectification"/> : ce qui a été rectifié ; <paramref name="RefusMotif"/> : motif du refus.
/// </summary>
public sealed record DemandeDroitPersonne(long Id, long PatientId, string Patient, string Nature, DateOnly RecueLe, DateOnly EcheanceLe,
    string IdentiteVerifiee, string? Objet, string Statut, DateTime? AccesEditeLe, DateTime? TraiteeLe, string? TraiteePar, string? Rectification,
    string? RefusMotif, DateTime CreeLe, string CreePar, int JoursRestants, string Delai);

/// <summary>Filtres du tableau : statut, nature, période sur la date de réception, « en retard » (reçue et échéance dépassée), patient ou recherche sur son nom.</summary>
public sealed record FiltreDemandesDroits(string? Statut, string? Nature, DateOnly? Du, DateOnly? Au, bool EnRetard, DateOnly Aujourdhui,
    long? PatientId = null, string? Recherche = null);

/// <summary>Demandes à traiter : en retard (échéance dépassée) et proches de l'échéance (3 jours ou moins).</summary>
public sealed record CompteursDroitsPersonnes(int EnRetard, int Proches);

/// <summary>Section de l'édition des données : titre, colonnes et lignes déjà mises en texte (une section vide est dite « Aucune donnée »).</summary>
public sealed record SectionDonnees(string Titre, IReadOnlyList<string> Colonnes, IReadOnlyList<IReadOnlyList<string>> Lignes);

public sealed record DonneesPatientEdition(string Patient, IReadOnlyList<SectionDonnees> Sections);

public sealed record ContenuEditionDonnees(IdentitePharmacie? Pharmacie, string Patient, string Demande, DateOnly Date, DateOnly Echeance,
    IReadOnlyList<SectionDonnees> Sections);

public interface IDemandesDroitsPersonnes
{
    Task<long> CreerAsync(long patientId, string nature, DateOnly recueLe, DateOnly echeanceLe, string identiteVerifiee, string? objet, long utilisateurId,
        CancellationToken ct = default);
    Task<DemandeDroitPersonne?> LireAsync(long id, DateOnly aujourdhui, CancellationToken ct = default);
    Task<Page<DemandeDroitPersonne>> PageAsync(FiltreDemandesDroits filtre, DemandePage page, CancellationToken ct = default);
    Task MarquerEditionAsync(long id, DateTime quandUtc, CancellationToken ct = default);
    /// <summary>Clôture une demande encore « reçue » (faux : déjà close ou absente).</summary>
    Task<bool> CloturerAsync(long id, string statut, DateTime quandUtc, long utilisateurId, string? rectification, string? refusMotif, CancellationToken ct = default);
    Task<CompteursDroitsPersonnes> CompterAsync(DateOnly aujourdhui, CancellationToken ct = default);
    /// <summary>Toutes les données personnelles du patient détenues par l'officine (voir docs/securite-et-droits.md, inventaire) ; null si le patient n'existe pas.</summary>
    Task<DonneesPatientEdition?> DonneesAsync(long patientId, CancellationToken ct = default);
}

public interface IDocumentsDroitsPersonnes
{
    byte[] EditionDonnees(ContenuEditionDonnees contenu);
}

/// <summary>
/// Droits des patients (loi 18-07, art. 35). Droit « patients.droits_personnes » (titulaire par défaut, délégable), revérifié ici ; tout est gratuit
/// (aucun montant). Enregistrer : patient existant, nature, date de réception (pas dans le futur, pas plus de 60 jours en arrière), identité
/// vérifiée obligatoire ; échéance = réception + 10 jours calendaires. Accès : l'édition du PDF (toutes les données) est journalisée à chaque
/// fois, elle seule permet de clore la demande. Rectification : la correction se fait dans la fiche du patient, puis la note de ce qui a été
/// rectifié est obligatoire. Refus : motif obligatoire. Journal : identifiants et nature seulement (ni nom, ni contenu, ni motif).
/// </summary>
public sealed class DroitsPersonnes(IDemandesDroitsPersonnes demandes, IPatients patients, IDocumentsDroitsPersonnes documents, IPharmacie pharmacie,
    IPermissionService droits, IJournal journal, IHorloge horloge)
{
    public const string ActionDemande = "droit_personne_demande";
    public const string ActionEdition = "droit_personne_acces_edite";
    public const string ActionTraitee = "droit_personne_traitee";
    public const string ActionRefusee = "droit_personne_refusee";
    public const string ActionConsultee = "droit_personne_consultee";

    public async Task<long> EnregistrerAsync(long patientId, string? nature, DateOnly? recueLe, string? identiteVerifiee, string? objet, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsDroitsPersonnes, "enregistrer une demande d’accès ou de rectification", ct);
        if (!RegleDroitsPersonnes.NatureValide(nature)) throw new RegleMetierException("Choisissez la nature de la demande : accès ou rectification.", "nature");
        if (await patients.FicheAsync(patientId, ct) is null) throw new RegleMetierException("Patient introuvable.", "patient");
        var aujourdhui = horloge.Aujourdhui;
        var recue = recueLe ?? aujourdhui;
        if (recue > aujourdhui) throw new RegleMetierException("La date de réception ne peut pas être dans le futur.", "recue_le");
        if (aujourdhui.DayNumber - recue.DayNumber > RegleDroitsPersonnes.AncienneteMaxJours)
            throw new RegleMetierException($"La date de réception remonte à plus de {RegleDroitsPersonnes.AncienneteMaxJours} jours : vérifiez-la.", "recue_le");
        var identite = identiteVerifiee?.Trim();
        if (string.IsNullOrEmpty(identite))
            throw new RegleMetierException("Indiquez comment l’identité de la personne a été vérifiée (pièce présentée, par exemple).", "identite_verifiee");
        if (identite.Length > RegleDroitsPersonnes.IdentiteMax)
            throw new RegleMetierException($"Identité vérifiée : {RegleDroitsPersonnes.IdentiteMax} caractères au plus.", "identite_verifiee");
        var detail = string.IsNullOrWhiteSpace(objet) ? null : objet.Trim();
        if (detail is { Length: > RegleDroitsPersonnes.ObjetMax })
            throw new RegleMetierException($"Objet de la demande : {RegleDroitsPersonnes.ObjetMax} caractères au plus.", "objet");

        var echeance = RegleDroitsPersonnes.Echeance(recue);
        var id = await demandes.CreerAsync(patientId, nature!, recue, echeance, identite, detail, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, ActionDemande, "demande_droit_personne", id,
            new Dictionary<string, object?> { ["patient_id"] = patientId, ["nature"] = nature, ["recue_le"] = recue, ["echeance_le"] = echeance },
            Permissions.PatientsDroitsPersonnes, ct);
        return id;
    }

    public async Task<Page<DemandeDroitPersonne>> ListerAsync(string? statut, string? nature, DateOnly? du, DateOnly? au, bool enRetard, string? recherche,
        long? patientId, DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsDroitsPersonnes, "consulter les demandes d’accès et de rectification", ct);
        if (du is { } d && au is { } a && a < d) throw new RegleMetierException("La date de fin précède la date de début.", "au");
        statut = string.IsNullOrWhiteSpace(statut) ? null : statut.Trim();
        nature = string.IsNullOrWhiteSpace(nature) ? null : nature.Trim();
        if (statut is not null and not (RegleDroitsPersonnes.StatutRecue or RegleDroitsPersonnes.StatutTraitee or RegleDroitsPersonnes.StatutRefusee))
            throw new RegleMetierException("Statut inconnu.", "statut");
        if (nature is not null && !RegleDroitsPersonnes.NatureValide(nature)) throw new RegleMetierException("Nature inconnue.", "nature");
        var texte = string.IsNullOrWhiteSpace(recherche) ? null : recherche.Trim();
        return await demandes.PageAsync(new FiltreDemandesDroits(statut, nature, du, au, enRetard, horloge.Aujourdhui, patientId, texte), page, ct);
    }

    public async Task<DemandeDroitPersonne> LireAsync(long id, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsDroitsPersonnes, "consulter une demande d’accès ou de rectification", ct);
        return await demandes.LireAsync(id, horloge.Aujourdhui, ct) ?? throw new RegleMetierException("Demande introuvable.");
    }

    /// <summary>PDF de toutes les données personnelles du patient (demande d'accès encore à traiter ou déjà traitée) ; l'édition est journalisée.</summary>
    public async Task<(byte[] Contenu, string NomFichier)> EditerDonneesAsync(long id, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsDroitsPersonnes, "éditer les données d’un patient", ct);
        var d = await demandes.LireAsync(id, horloge.Aujourdhui, ct) ?? throw new RegleMetierException("Demande introuvable.");
        if (d.Nature != RegleDroitsPersonnes.NatureAcces) throw new RegleMetierException("L’édition des données ne concerne qu’une demande d’accès.");
        if (d.Statut == RegleDroitsPersonnes.StatutRefusee) throw new RegleMetierException("Cette demande a été refusée : aucune édition.");
        var donnees = await demandes.DonneesAsync(d.PatientId, ct) ?? throw new RegleMetierException("Patient introuvable.");
        var pdf = documents.EditionDonnees(new ContenuEditionDonnees(await pharmacie.LireAsync(ct), donnees.Patient, "Demande d’accès", d.RecueLe, d.EcheanceLe,
            donnees.Sections));
        // Une édition après la clôture est tracée mais ne change pas la demande close
        if (d.Statut == RegleDroitsPersonnes.StatutRecue) await demandes.MarquerEditionAsync(id, horloge.MaintenantUtc, ct);
        await journal.EcrireAsync(utilisateurId, ActionEdition, "demande_droit_personne", id,
            new Dictionary<string, object?> { ["patient_id"] = d.PatientId, ["sections"] = donnees.Sections.Count, ["apres_cloture"] = d.Statut != RegleDroitsPersonnes.StatutRecue },
            Permissions.PatientsDroitsPersonnes, ct);
        return (pdf, $"donnees_patient_{d.PatientId}_demande_{id}.pdf");
    }

    /// <summary>Clôt la demande : accès (PDF édité obligatoire) ou rectification (note de ce qui a été rectifié obligatoire).</summary>
    public async Task TraiterAsync(long id, string? rectification, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsDroitsPersonnes, "clore une demande d’accès ou de rectification", ct);
        var d = await demandes.LireAsync(id, horloge.Aujourdhui, ct) ?? throw new RegleMetierException("Demande introuvable.");
        if (d.Statut != RegleDroitsPersonnes.StatutRecue) throw new RegleMetierException("Cette demande est déjà close.");
        string? note = null;
        if (d.Nature == RegleDroitsPersonnes.NatureAcces)
        {
            if (d.AccesEditeLe is null) throw new RegleMetierException("Éditez d’abord le PDF des données de la personne, puis clôturez la demande.");
        }
        else
        {
            note = string.IsNullOrWhiteSpace(rectification) ? null : rectification.Trim();
            if (note is null)
                throw new RegleMetierException("Notez ce qui a été rectifié (la correction se fait dans la fiche du patient).", "rectification");
            if (note.Length > RegleDroitsPersonnes.NoteMax)
                throw new RegleMetierException($"Rectification : {RegleDroitsPersonnes.NoteMax} caractères au plus.", "rectification");
        }
        if (!await demandes.CloturerAsync(id, RegleDroitsPersonnes.StatutTraitee, horloge.MaintenantUtc, utilisateurId, note, null, ct))
            throw new RegleMetierException("Cette demande est déjà close.");
        await journal.EcrireAsync(utilisateurId, ActionTraitee, "demande_droit_personne", id,
            new Dictionary<string, object?> { ["patient_id"] = d.PatientId, ["nature"] = d.Nature, ["en_retard"] = horloge.Aujourdhui > d.EcheanceLe },
            Permissions.PatientsDroitsPersonnes, ct);
    }

    public async Task RefuserAsync(long id, string? motif, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsDroitsPersonnes, "refuser une demande d’accès ou de rectification", ct);
        var d = await demandes.LireAsync(id, horloge.Aujourdhui, ct) ?? throw new RegleMetierException("Demande introuvable.");
        if (d.Statut != RegleDroitsPersonnes.StatutRecue) throw new RegleMetierException("Cette demande est déjà close.");
        var raison = string.IsNullOrWhiteSpace(motif) ? null : motif.Trim();
        if (raison is null) throw new RegleMetierException("Un refus doit être motivé : indiquez le motif.", "refus_motif");
        if (raison.Length > RegleDroitsPersonnes.MotifMax)
            throw new RegleMetierException($"Motif du refus : {RegleDroitsPersonnes.MotifMax} caractères au plus.", "refus_motif");
        if (!await demandes.CloturerAsync(id, RegleDroitsPersonnes.StatutRefusee, horloge.MaintenantUtc, utilisateurId, null, raison, ct))
            throw new RegleMetierException("Cette demande est déjà close.");
        await journal.EcrireAsync(utilisateurId, ActionRefusee, "demande_droit_personne", id,
            new Dictionary<string, object?> { ["patient_id"] = d.PatientId, ["nature"] = d.Nature, ["en_retard"] = horloge.Aujourdhui > d.EcheanceLe },
            Permissions.PatientsDroitsPersonnes, ct);
    }
}
