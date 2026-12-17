using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Tresorerie;
using Pharma.Domain.Commun;
using Pharma.Domain.Personnel;

namespace Pharma.Application.Personnel;

// ---- Modèles ----------------------------------------------------------------

/// <summary>
/// Membre du personnel avec sa situation du mois : avances du mois, avances pas encore retenues (toutes, depuis le début), plafond du mois
/// (null : aucun), salaire du mois déjà versé ou non.
/// </summary>
public sealed record MembrePersonnel(long Id, string Nom, string? Fonction, long? UtilisateurId, string? Compte, decimal SalaireNet, decimal? PlafondAvance,
    DateOnly? DateEntree, bool Actif, decimal AvancesDuMois, decimal AvancesNonRetenues, decimal? PlafondDuMois, bool MoisVerse);

/// <summary>Origine : n° du bon de sortie du tiroir ou nom du compte de trésorerie.</summary>
public sealed record AvancePersonnel(long Id, long MembreId, DateOnly Date, decimal Montant, string Source, string Origine, string? Note, string Employe,
    DateTime? AnnuleeLe, string? MotifAnnulation);

public sealed record VersementPersonnel(long Id, long MembreId, DateOnly Mois, DateOnly Date, decimal Salaire, decimal Retenue, decimal Verse, decimal Report,
    string? Source, string? Origine, string? Note, string Employe, DateTime? AnnuleeLe, string? MotifAnnulation);

public sealed record FichePersonnel(MembrePersonnel Membre, IReadOnlyList<AvancePersonnel> Avances, IReadOnlyList<VersementPersonnel> Versements);

/// <summary>Compte de connexion sans fiche du personnel (à lier à une nouvelle fiche).</summary>
/// <summary>Compte de connexion sans fiche ; Role : nom du rôle, proposé comme fonction quand le titulaire choisit ce compte.</summary>
public sealed record CompteSansFiche(long UtilisateurId, string Nom, string Identifiant, string? Role = null);

public sealed record MembreAEcrire(long? Id, string Nom, string? Fonction, long? UtilisateurId, decimal SalaireNet, decimal? PlafondAvance,
    DateOnly? DateEntree, bool Actif);

/// <summary>Tiroir : SessionId et Poste ; trésorerie : CompteId. Plafond revérifié sous verrou du membre.</summary>
public sealed record AvanceAEcrire(long MembreId, DateOnly Date, decimal Montant, string Source, long? SessionId, string? Poste, long? CompteId,
    string? Note, long UtilisateurId, long? ValidePar, decimal? Plafond);

/// <summary>Salaire du mois saisi ; la retenue se recalcule sous verrou du membre (deux postes ne retiennent pas deux fois).</summary>
public sealed record VersementAEcrire(long MembreId, DateOnly Mois, DateOnly Date, decimal Salaire, string? Source, long? SessionId, string? Poste,
    long? CompteId, string? Note, long UtilisateurId);

/// <summary>Annulation : tiroir de la caisse ouverte de ce poste (SessionId, Poste) quand l'argent y était sorti.</summary>
public sealed record AnnulationPersonnel(long Id, string Motif, long UtilisateurId, long? SessionId, string? Poste, DateOnly Jour);

/// <summary>Ligne de l'état mensuel : salaire versé (ou salaire de la fiche si rien n'est versé), avances du mois, retenue, versé, report.</summary>
public sealed record LigneEtatPersonnel(string Nom, string? Fonction, decimal Salaire, decimal AvancesDuMois, decimal Retenue, decimal Verse, decimal Report,
    bool MoisVerse);

public sealed record EtatMensuelPersonnel(DateOnly Mois, string? Pharmacie, IReadOnlyList<LigneEtatPersonnel> Lignes);

/// <summary>Reçu d'avance à faire signer par le membre.</summary>
public sealed record RecuAvancePersonnel(long Id, string? Pharmacie, string Membre, string? Fonction, DateOnly Date, decimal Montant, string Source,
    string Origine, string? Note, decimal ResteARetenir, string Employe, bool Annulee);

// ---- Ports ------------------------------------------------------------------

public interface IPersonnel
{
    Task<decimal?> PlafondPourcentageAsync(CancellationToken ct = default);
    Task ModifierPlafondPourcentageAsync(decimal? pourcentage, long utilisateurId, CancellationToken ct = default);
    /// <summary>Membres (actifs d'abord, puis par nom) avec leur situation du mois.</summary>
    Task<IReadOnlyList<MembrePersonnel>> MembresAsync(DateOnly mois, bool inclureInactifs, CancellationToken ct = default);
    Task<FichePersonnel?> FicheAsync(long membreId, DateOnly mois, CancellationToken ct = default);
    Task<IReadOnlyList<CompteSansFiche>> ComptesSansFicheAsync(CancellationToken ct = default);
    /// <summary>Création (Id null) ou modification ; refus si le nom ou le compte est déjà pris.</summary>
    Task<long> EnregistrerMembreAsync(MembreAEcrire m, long utilisateurId, CancellationToken ct = default);
    /// <summary>Avance et sa sortie (tiroir ou trésorerie, dépense « salaires ») : une transaction ; rend l'id de l'avance.</summary>
    Task<long> AvancerAsync(AvanceAEcrire a, CancellationToken ct = default);
    /// <summary>Versement et sa sortie : une transaction ; retenue recalculée sous verrou.</summary>
    Task<(long Id, VersementCalcule Calcul)> VerserAsync(VersementAEcrire v, CancellationToken ct = default);
    Task<AvancePersonnel?> AvanceAsync(long id, CancellationToken ct = default);
    Task<VersementPersonnel?> VersementAsync(long id, CancellationToken ct = default);
    /// <summary>Écriture inverse ; refus si l'avance est déjà retenue sur un salaire (le reste pas encore retenu ne la couvre plus).</summary>
    Task AnnulerAvanceAsync(AnnulationPersonnel a, CancellationToken ct = default);
    /// <summary>Écriture inverse ; seul le dernier versement actif du membre s'annule.</summary>
    Task AnnulerVersementAsync(AnnulationPersonnel a, CancellationToken ct = default);
    Task<EtatMensuelPersonnel> EtatMensuelAsync(DateOnly mois, CancellationToken ct = default);
    Task<RecuAvancePersonnel?> RecuAvanceAsync(long avanceId, CancellationToken ct = default);
}

public interface IDocumentsPersonnel
{
    byte[] RecuAvance(RecuAvancePersonnel recu);
    byte[] EtatMensuel(EtatMensuelPersonnel etat);
}

// ---- Cas d'usage --------------------------------------------------------------

/// <summary>Personnel, salaires et avances : écran Finances › Personnel, titulaire seul (décision du 2026-12-17).</summary>
public sealed class ConsulterPersonnel(IPersonnel personnel, IPermissionService droits, IHorloge horloge, ITresorerie tresorerie,
    IDocumentsPersonnel? documents = null)
{
    /// <summary>Premier jour du mois demandé, ou du mois en cours de l'officine.</summary>
    public DateOnly Mois(DateOnly? mois) => RegleAvancePersonnel.Mois(mois ?? horloge.Aujourdhui);

    /// <summary>Comptes de trésorerie actifs d'où peut sortir une avance ou un salaire, avec leur solde.</summary>
    public async Task<IReadOnlyList<CompteTresorerie>> ComptesAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter le personnel", ct);
        return (await tresorerie.ComptesAsync(ct)).Where(c => c.Actif).ToList();
    }

    public async Task<IReadOnlyList<MembrePersonnel>> MembresAsync(long utilisateurId, DateOnly? mois, bool inclureInactifs, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter le personnel", ct);
        return await personnel.MembresAsync(RegleAvancePersonnel.Mois(mois ?? horloge.Aujourdhui), inclureInactifs, ct);
    }

    public async Task<FichePersonnel> FicheAsync(long utilisateurId, long membreId, DateOnly? mois, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter le personnel", ct);
        return await personnel.FicheAsync(membreId, RegleAvancePersonnel.Mois(mois ?? horloge.Aujourdhui), ct)
               ?? throw new RegleMetierException("Membre du personnel introuvable.", "membre");
    }

    public async Task<decimal?> PlafondPourcentageAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter le personnel", ct);
        return await personnel.PlafondPourcentageAsync(ct);
    }

    public async Task<IReadOnlyList<CompteSansFiche>> ComptesSansFicheAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter le personnel", ct);
        return await personnel.ComptesSansFicheAsync(ct);
    }

    public async Task<byte[]> EtatMensuelPdfAsync(long utilisateurId, DateOnly? mois, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "imprimer l’état des salaires", ct);
        if (documents is null) throw new InvalidOperationException("Documents du personnel absents.");
        return documents.EtatMensuel(await personnel.EtatMensuelAsync(RegleAvancePersonnel.Mois(mois ?? horloge.Aujourdhui), ct));
    }

    public async Task<byte[]> RecuAvancePdfAsync(long utilisateurId, long avanceId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "imprimer un reçu d’avance", ct);
        if (documents is null) throw new InvalidOperationException("Documents du personnel absents.");
        var recu = await personnel.RecuAvanceAsync(avanceId, ct) ?? throw new RegleMetierException("Avance introuvable.", "membre");
        return documents.RecuAvance(recu);
    }
}

public sealed class EnregistrerMembrePersonnel(IPersonnel personnel, IPermissionService droits, IJournal journal)
{
    public async Task<long> ExecuterAsync(long? id, string? nom, string? fonction, long? compteId, decimal salaireNet, decimal? plafondAvance,
        DateOnly? dateEntree, bool actif, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "gérer le personnel", ct);
        var n = (nom ?? "").Trim();
        if (n.Length is 0 or > 120) throw new RegleMetierException("Le nom du membre est obligatoire (120 caractères au plus).", "nom");
        var f = string.IsNullOrWhiteSpace(fonction) ? null : fonction.Trim();
        if (f is { Length: > 80 }) throw new RegleMetierException("La fonction tient en 80 caractères au plus.", "fonction");
        var m = new MembreAEcrire(id, n, f, compteId, RegleAvancePersonnel.VerifierSalaire(salaireNet),
            RegleAvancePersonnel.VerifierPlafondMembre(plafondAvance), dateEntree, actif);
        var ecrit = await personnel.EnregistrerMembreAsync(m, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, id is null ? "personnel_membre_cree" : "personnel_membre_modifie", "personnel_membre", ecrit,
            new Dictionary<string, object?>
            {
                ["salaire_net"] = m.SalaireNet, ["plafond_avance"] = m.PlafondAvance, ["actif"] = m.Actif, ["compte"] = m.UtilisateurId
            }, null, ct);
        return ecrit;
    }
}

public sealed class ModifierPlafondPersonnel(IPersonnel personnel, IPermissionService droits, IJournal journal)
{
    public async Task ExecuterAsync(decimal? pourcentage, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "régler le plafond des avances", ct);
        var p = RegleAvancePersonnel.VerifierPourcentage(pourcentage);
        var avant = await personnel.PlafondPourcentageAsync(ct);
        await personnel.ModifierPlafondPourcentageAsync(p, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, "personnel_plafond_modifie", "parametre_personnel", 1,
            new Dictionary<string, object?> { ["avant"] = avant, ["apres"] = p }, null, ct);
    }
}

/// <summary>Où sort l'argent : caisse ouverte du poste (espèces du tiroir) ou compte actif de trésorerie (solde suffisant).</summary>
internal static class SourcePersonnel
{
    public static async Task<(long? SessionId, string? Poste, long? CompteId, string Origine, long? ValidePar)> ExigerAsync(string source, decimal montant,
        string? poste, long? compteId, long utilisateurId, ISessionsCaisse sessions, IPermissionService droits, ITresorerie tresorerie, CancellationToken ct)
    {
        if (source == RegleAvancePersonnel.SourceTiroir)
        {
            var nomPoste = PosteCaisse.Exiger(poste);
            var session = await sessions.SessionDuPosteAsync(nomPoste, ct)
                          ?? throw new RegleMetierException("Ouvrez la caisse de ce poste pour sortir l’argent du tiroir, ou choisissez un compte de trésorerie.", "source");
            await EspecesTiroir.VerifierAsync(sessions, droits, session, montant, utilisateurId, ct);
            var seuil = (await sessions.ParametresAsync(ct)).SeuilSortieTiroir;
            return (session.Id, nomPoste, null, $"tiroir ({nomPoste})", Domain.Caisse.RegleTiroir.ValidationRequise(Domain.Caisse.RegleTiroir.Sortie, montant, seuil) ? utilisateurId : null);
        }
        if (compteId is not { } id) throw new RegleMetierException("Choisissez le compte de trésorerie d’où sort l’argent.", "compte");
        var compte = (await tresorerie.ComptesAsync(ct)).FirstOrDefault(c => c.Id == id && c.Actif)
                     ?? throw new RegleMetierException("Compte de trésorerie inconnu ou désactivé.", "compte");
        if (compte.Solde < montant) throw new RegleMetierException($"Solde insuffisant sur {compte.Nom} ({compte.Solde:N2} DA).", "montant");
        return (null, null, id, compte.Nom, null);
    }
}

/// <summary>
/// Avance au personnel : titulaire seul ; membre actif ; plafond du mois (celui du membre, sinon le pourcentage général du salaire) ; argent
/// sorti du tiroir de la caisse ouverte du poste ou d'un compte de trésorerie, en dépense « salaires ».
/// </summary>
public sealed class AvancerPersonnel(IPersonnel personnel, IPermissionService droits, IHorloge horloge, IJournal journal, ISessionsCaisse sessions,
    ITresorerie tresorerie)
{
    public async Task<long> ExecuterAsync(long membreId, decimal montant, string? source, long? compteId, string? note, long utilisateurId, string? poste,
        CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "verser une avance au personnel", ct);
        var m = RegleAvancePersonnel.VerifierMontant(montant);
        var s = RegleAvancePersonnel.Source(source);
        var jour = horloge.Aujourdhui;
        var fiche = await personnel.FicheAsync(membreId, RegleAvancePersonnel.Mois(jour), ct)
                    ?? throw new RegleMetierException("Membre du personnel introuvable.", "membre");
        if (!fiche.Membre.Actif) throw new RegleMetierException("Ce membre n’est plus actif : réactivez sa fiche avant de lui verser une avance.", "membre");
        RegleAvancePersonnel.VerifierSalairePourAvance(fiche.Membre.SalaireNet);
        var plafond = RegleAvancePersonnel.Plafond(fiche.Membre.SalaireNet, fiche.Membre.PlafondAvance, await personnel.PlafondPourcentageAsync(ct));
        RegleAvancePersonnel.VerifierPlafond(fiche.Membre.AvancesDuMois, m, plafond);
        var n = Note(note);
        var (sessionId, nomPoste, compte, origine, validePar) = await SourcePersonnel.ExigerAsync(s, m, poste, compteId, utilisateurId, sessions, droits, tresorerie, ct);
        var id = await personnel.AvancerAsync(new AvanceAEcrire(membreId, jour, m, s, sessionId, nomPoste, compte, n, utilisateurId, validePar, plafond), ct);
        await journal.EcrireAsync(utilisateurId, "personnel_avance", "personnel_avance", id,
            new Dictionary<string, object?> { ["membre_id"] = membreId, ["montant"] = m, ["source"] = s, ["origine"] = origine, ["plafond"] = plafond }, null, ct);
        return id;
    }

    internal static string? Note(string? note)
    {
        var n = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (n is { Length: > 200 }) throw new RegleMetierException("La note tient en 200 caractères au plus.", "note");
        return n;
    }
}

/// <summary>
/// Versement du salaire d'un mois : titulaire seul ; un seul versement actif par membre et par mois ; toutes les avances pas encore
/// retenues le sont (au plus le salaire), le reste passe au mois suivant ; montant versé sorti du tiroir ou d'un compte (aucune sortie s'il est nul).
/// </summary>
public sealed class VerserSalairePersonnel(IPersonnel personnel, IPermissionService droits, IHorloge horloge, IJournal journal, ISessionsCaisse sessions,
    ITresorerie tresorerie)
{
    /// <summary>Aperçu sans rien écrire : salaire du mois, retenue, versé, report.</summary>
    public async Task<VersementCalcule> ApercuAsync(long membreId, decimal? salaire, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "verser un salaire", ct);
        var fiche = await personnel.FicheAsync(membreId, RegleAvancePersonnel.Mois(horloge.Aujourdhui), ct)
                    ?? throw new RegleMetierException("Membre du personnel introuvable.", "membre");
        return RegleAvancePersonnel.Calculer(salaire ?? fiche.Membre.SalaireNet, fiche.Membre.AvancesNonRetenues);
    }

    public async Task<(long Id, VersementCalcule Calcul)> ExecuterAsync(long membreId, DateOnly? mois, decimal? salaire, string? source, long? compteId,
        string? note, long utilisateurId, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "verser un salaire", ct);
        var jour = horloge.Aujourdhui;
        var leMois = RegleAvancePersonnel.Mois(mois ?? jour);
        if (leMois > RegleAvancePersonnel.Mois(jour)) throw new RegleMetierException("Le salaire d’un mois à venir ne se verse pas encore.", "mois");
        var fiche = await personnel.FicheAsync(membreId, leMois, ct) ?? throw new RegleMetierException("Membre du personnel introuvable.", "membre");
        if (fiche.Membre.MoisVerse)
            throw new RegleMetierException($"Le salaire de {leMois:MM/yyyy} est déjà versé : annulez ce versement pour le refaire.", "mois");
        var calcul = RegleAvancePersonnel.Calculer(salaire ?? fiche.Membre.SalaireNet, fiche.Membre.AvancesNonRetenues);
        string? s = null; long? sessionId = null, compte = null; string? nomPoste = null, origine = null;
        if (calcul.Verse > 0)
        {
            s = RegleAvancePersonnel.Source(source);
            (sessionId, nomPoste, compte, origine, _) = await SourcePersonnel.ExigerAsync(s, calcul.Verse, poste, compteId, utilisateurId, sessions, droits, tresorerie, ct);
        }
        var ecrit = await personnel.VerserAsync(new VersementAEcrire(membreId, leMois, jour, calcul.Salaire, s, sessionId, nomPoste, compte,
            AvancerPersonnel.Note(note), utilisateurId), ct);
        await journal.EcrireAsync(utilisateurId, "personnel_versement", "personnel_versement", ecrit.Id,
            new Dictionary<string, object?>
            {
                ["membre_id"] = membreId, ["mois"] = leMois, ["salaire"] = ecrit.Calcul.Salaire, ["retenue"] = ecrit.Calcul.Retenue,
                ["verse"] = ecrit.Calcul.Verse, ["report"] = ecrit.Calcul.Report, ["source"] = s, ["origine"] = origine
            }, null, ct);
        return ecrit;
    }
}

/// <summary>Annulation d'une avance ou d'un versement : titulaire seul, motif obligatoire, écriture inverse (jamais de suppression).</summary>
public sealed class AnnulerPersonnel(IPersonnel personnel, IPermissionService droits, IHorloge horloge, IJournal journal, ISessionsCaisse sessions)
{
    public async Task AvanceAsync(long avanceId, string? motif, long utilisateurId, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "annuler une avance", ct);
        var m = Motif(motif);
        var a = await personnel.AvanceAsync(avanceId, ct) ?? throw new RegleMetierException("Avance introuvable.", "membre");
        if (a.AnnuleeLe is not null) throw new RegleMetierException("Cette avance est déjà annulée.");
        var (sessionId, nomPoste) = await SessionAsync(a.Source, poste, ct);
        await personnel.AnnulerAvanceAsync(new AnnulationPersonnel(avanceId, m, utilisateurId, sessionId, nomPoste, horloge.Aujourdhui), ct);
        await journal.EcrireAsync(utilisateurId, "personnel_avance_annulee", "personnel_avance", avanceId,
            new Dictionary<string, object?> { ["membre_id"] = a.MembreId, ["montant"] = a.Montant, ["source"] = a.Source, ["motif"] = m }, null, ct);
    }

    public async Task VersementAsync(long versementId, string? motif, long utilisateurId, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "annuler un versement de salaire", ct);
        var m = Motif(motif);
        var v = await personnel.VersementAsync(versementId, ct) ?? throw new RegleMetierException("Versement introuvable.", "membre");
        if (v.AnnuleeLe is not null) throw new RegleMetierException("Ce versement est déjà annulé.");
        var (sessionId, nomPoste) = v.Source is { } s ? await SessionAsync(s, poste, ct) : (null, null);
        await personnel.AnnulerVersementAsync(new AnnulationPersonnel(versementId, m, utilisateurId, sessionId, nomPoste, horloge.Aujourdhui), ct);
        await journal.EcrireAsync(utilisateurId, "personnel_versement_annule", "personnel_versement", versementId,
            new Dictionary<string, object?> { ["membre_id"] = v.MembreId, ["mois"] = v.Mois, ["verse"] = v.Verse, ["retenue"] = v.Retenue, ["motif"] = m }, null, ct);
    }

    internal static string Motif(string? motif)
    {
        var m = (motif ?? "").Trim();
        if (m.Length is < 3 or > 200) throw new RegleMetierException("Indiquez le motif de l’annulation (3 à 200 caractères).", "motif");
        return m;
    }

    /// <summary>L'argent sorti du tiroir y revient : caisse ouverte de ce poste exigée.</summary>
    private Task<(long? SessionId, string? Poste)> SessionAsync(string source, string? poste, CancellationToken ct) => SessionAsync(sessions, source, poste, ct);

    internal static async Task<(long? SessionId, string? Poste)> SessionAsync(ISessionsCaisse sessions, string source, string? poste, CancellationToken ct)
    {
        if (source != RegleAvancePersonnel.SourceTiroir) return (null, null);
        var nomPoste = PosteCaisse.Exiger(poste);
        var session = await sessions.SessionDuPosteAsync(nomPoste, ct)
                      ?? throw new RegleMetierException("L’argent revient dans le tiroir : ouvrez la caisse de ce poste pour annuler.", "motif");
        return (session.Id, nomPoste);
    }
}
