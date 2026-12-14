using Npgsql;
using Pharma.Patient.Donnees;
using Pharma.Patient.Securite;

namespace Pharma.Patient.Comptes;

/// <summary>
/// Comptes patients : création, activation au comptoir, consultation, export et suppression. Aucun journal ne contient de téléphone,
/// de prénom, de code ni de jeton.
/// </summary>
public sealed class ServiceComptes(DepotPatient depot, CoffreCles coffre, OptionsPatient options, TimeProvider horloge, ILogger<ServiceComptes> journal)
{
    private const int MessagesMax = 20;

    /// <summary>Crée le compte (état « à activer »), sa première session et son code d'activation.</summary>
    public async Task<Resultat<CompteCree>> CreerAsync(DemandeCreation d, CancellationToken ct)
    {
        // Interrupteur de l'éditeur coupé au central (script 006) : aucun nouveau compte
        if (!await depot.EnvoisOuvertsAsync(ct)) return Resultat<CompteCree>.Echec(503, "envois_suspendus");
        if (!Saisies.TryNormaliserTelephone(d.Telephone, out var e164)) return Resultat<CompteCree>.Echec(400, "telephone_invalide");
        if (!Saisies.TryNormaliserPrenom(d.Prenom, out var prenom)) return Resultat<CompteCree>.Echec(400, "prenom_invalide");
        var langue = d.Langue ?? "fr";
        if (!Saisies.LangueConnue(langue)) return Resultat<CompteCree>.Echec(400, "langue_invalide");
        if (string.IsNullOrEmpty(d.VersionConditions)) return Resultat<CompteCree>.Echec(422, "consentement_requis");
        if (d.VersionConditions != options.Textes.VersionConditions) return Resultat<CompteCree>.Echec(422, "version_obsolete");
        // Texte lu dans la langue de la création : son empreinte est contrôlée si l'application l'envoie ; la base la trace (script 008)
        if (TextesConsentement.Controler(TypesConsentement.Compte, langue, langue, d.EmpreinteConditions, out _) is { } refusTexte) return Resultat<CompteCree>.Echec(refusTexte.Statut, refusTexte.Code);

        var maintenant = horloge.GetUtcNow();
        var empreinte = coffre.EmpreinteTelephone(e164);
        if (await depot.BlocageActifAsync(empreinte, maintenant, ct) is { } fin) return Resultat<CompteCree>.Echec(423, "numero_bloque", Textes.HeureAlgerie(fin));
        var doublon = false;
        if (await depot.CompteParEmpreinteAsync(empreinte, ct) is { } existant)
        {
            // Compte clos dont le blocage est terminé : la réouverture repart d'un compte neuf (activation au comptoir)
            if (existant.Etat != EtatsCompte.Clos) doublon = true;
            else await depot.SupprimerCompteAsync(existant.Id, Carnet.Origines.Patient, Carnet.Motifs.ReouvertureApresCloture, ct);
        }

        var id = Guid.NewGuid();
        var jeton = CoffreCles.NouveauJeton();
        var code = CoffreCles.NouveauJeton(16);
        var session = maintenant.AddDays(options.Sessions.InactiviteJours);
        var activationExpire = maintenant.AddHours(options.Activation.ValiditeHeures);
        var reponse = new CompteCree(id, prenom, langue, jeton, session, code, activationExpire);
        if (doublon) return await ReponseNeutreAsync(e164, empreinte, prenom, langue, reponse, ct);
        try
        {
            await depot.CreerCompteAsync(new NouveauCompte(id, coffre.Pseudonyme(id), coffre.Chiffrer(e164, id), empreinte, prenom, langue,
                Guid.NewGuid(), Guid.NewGuid(), CoffreCles.HacherJeton(jeton), session, CoffreCles.HacherJeton(code), activationExpire,
                options.Textes.VersionConditions, maintenant, langue), ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // Création simultanée du même numéro : l'autre a gagné ; réponse neutre, aucun second compte
            return await ReponseNeutreAsync(e164, empreinte, prenom, langue, reponse, ct);
        }
        journal.LogInformation("Compte créé (à activer au comptoir)");
        return Resultat<CompteCree>.Ok(reponse);
    }

    /// <summary>
    /// Création demandée pour un numéro qui a déjà un compte : la réponse est identique à une vraie création (même statut, même forme, jeton et
    /// code d'activation aléatoires qui ne correspondent à rien), pour qu'un tiers ne puisse pas savoir si un numéro utilise le service. Le
    /// travail est le même (chiffrement, hachage, écritures annulées) pour un délai comparable. Aucun compte créé, aucun écrasement : le compte
    /// existant n'est pas touché. À VÉRIFIER : le titulaire du numéro n'est pas prévenu (aucun SMS ni e-mail disponible).
    /// </summary>
    private async Task<Resultat<CompteCree>> ReponseNeutreAsync(string e164, byte[] empreinte, string prenom, string langue, CompteCree reponse, CancellationToken ct)
    {
        var fictif = Guid.NewGuid();
        var maintenant = horloge.GetUtcNow();
        try
        {
            await depot.EssaiCreationAnnuleeAsync(new NouveauCompte(fictif, coffre.Pseudonyme(fictif), coffre.Chiffrer(e164, fictif),
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(empreinte.Length), prenom, langue, Guid.NewGuid(), Guid.NewGuid(),
                CoffreCles.HacherJeton(reponse.JetonSession), reponse.SessionExpireLe, CoffreCles.HacherJeton(reponse.CodeActivation),
                reponse.ActivationExpireLe, options.Textes.VersionConditions, maintenant), ct);
        }
        catch (PostgresException e)
        {
            // Le test annulé ne doit jamais changer la réponse ; seul le type d'erreur est journalisé
            journal.LogWarning("Essai de création annulé en erreur {Etat}", e.SqlState);
        }
        journal.LogInformation("Création demandée pour un numéro déjà utilisé : réponse neutre, aucun compte créé");
        return Resultat<CompteCree>.Ok(reponse);
    }

    /// <summary>État de l'activation, pour l'écran d'attente du patient.</summary>
    public async Task<EtatActivation> EtatActivationAsync(LigneSession s, CancellationToken ct) =>
        new(s.Etat, s.Etat == EtatsCompte.AActiver ? await depot.ActivationEnCoursAsync(s.CompteId, horloge.GetUtcNow(), ct) : null);

    /// <summary>Nouveau code d'activation (le précédent cesse de valoir) : QR perdu ou expiré.</summary>
    public async Task<Resultat<CodeActivation>> RenouvelerActivationAsync(LigneSession s, CancellationToken ct)
    {
        if (s.Etat != EtatsCompte.AActiver) return Resultat<CodeActivation>.Echec(409, "deja_active");
        var maintenant = horloge.GetUtcNow();
        var code = CoffreCles.NouveauJeton(16);
        var expire = maintenant.AddHours(options.Activation.ValiditeHeures);
        await depot.RemplacerActivationAsync(s.CompteId, CoffreCles.HacherJeton(code), maintenant, expire, ct);
        return Resultat<CodeActivation>.Ok(new CodeActivation(code, expire));
    }

    /// <summary>
    /// Ce que le comptoir voit avant de confirmer (lu par le relais du central, lot Q2) : prénom et quatre derniers chiffres seulement.
    /// Codes d'erreur : code_inconnu (404), code_expire (410), code_utilise (409), compte_non_activable (409).
    /// </summary>
    public async Task<Resultat<ResumeActivation>> ResumeActivationAsync(string? code, CancellationToken ct)
    {
        var (activation, compte, refus) = await ChargerActivationAsync(code, null, false, ct);
        if (refus is not null) return Resultat<ResumeActivation>.Echec(refus.Statut, refus.Code);
        return Resultat<ResumeActivation>.Ok(new ResumeActivation(compte!.Pseudonyme, compte.Prenom,
            Saisies.QuatreDerniers(coffre.Dechiffrer(compte.TelephoneChiffre, compte.Id)), compte.Langue));
    }

    /// <summary>Active le compte (confirmation au comptoir). L'officine n'est connue que par une référence opaque (pseudonyme), jamais par son nom.</summary>
    public async Task<Resultat<string>> ActiverAsync(string? code, string? officineRef, CancellationToken ct)
    {
        if (officineRef is { Length: > 64 }) return Resultat<string>.Echec(400, "parametres");
        var maintenant = horloge.GetUtcNow();
        var resultat = await depot.TransactionAsync(async tx =>
        {
            var (activation, compte, refus) = await ChargerActivationAsync(code, tx, true, ct);
            if (refus is not null) return Resultat<string>.Echec(refus.Statut, refus.Code);
            // Carnet (script 009) : activation au comptoir ; l'officine n'y figure que par sa référence opaque
            await Carnet.NoterAsync(tx, Carnet.Origines.Comptoir, Carnet.Motifs.ActivationComptoir, ct, string.IsNullOrWhiteSpace(officineRef) ? null : officineRef);
            await depot.MarquerActivationUtiliseeAsync(tx, activation!.Id, officineRef, maintenant, ct);
            await depot.ChangerEtatAsync(tx, compte!.Id, EtatsCompte.Actif, maintenant, ct);
            return Resultat<string>.Ok(compte.Pseudonyme);
        }, ct);
        if (resultat.Succes) journal.LogInformation("Compte activé au comptoir");
        return resultat;
    }

    private async Task<(LigneActivation?, LigneCompte?, Refus?)> ChargerActivationAsync(string? code, Tx? tx, bool verrou, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64) return (null, null, new Refus(404, "code_inconnu"));
        var activation = await depot.ActivationParCodeAsync(CoffreCles.HacherJeton(code.Trim()), ct, tx, verrou);
        if (activation is null) return (null, null, new Refus(404, "code_inconnu"));
        if (activation.UtiliseeLe is not null) return (activation, null, new Refus(409, "code_utilise"));
        if (activation.ExpireLe <= horloge.GetUtcNow()) return (activation, null, new Refus(410, "code_expire"));
        var compte = await depot.CompteParIdAsync(activation.CompteId, ct, tx, verrou);
        if (compte is null || compte.Etat != EtatsCompte.AActiver) return (activation, compte, new Refus(409, "compte_non_activable"));
        return (activation, compte, null);
    }

    /// <summary>
    /// Nouveau téléphone (plan T15) : révoque l'appareil et toutes les sessions d'un compte. Appelé par le relais après un passage au comptoir.
    /// À VÉRIFIER : le parcours complet (comment le nouveau téléphone obtient sa session) n'est pas décrit au plan ; seul ce pivot existe en Q1.
    /// </summary>
    public async Task<Resultat<bool>> RevoquerAppareilAsync(string pseudonyme, CancellationToken ct)
    {
        var compte = await depot.CompteParPseudonymeAsync(pseudonyme, ct);
        if (compte is null) return Resultat<bool>.Echec(404, "compte_inconnu");
        await depot.TransactionAsync(async tx => { await depot.RevoquerAppareilAsync(tx, compte.Id, horloge.GetUtcNow(), ct); return 0; }, ct);
        return Resultat<bool>.Ok(true);
    }

    /// <summary>Consultation du compte (GET /moi) : état, consentements, messages dans la langue du compte.</summary>
    public async Task<VueCompte> VueAsync(LigneSession s, CancellationToken ct)
    {
        var maintenant = horloge.GetUtcNow();
        var consentements = await depot.ConsentementsAsync(s.CompteId, ct);
        var messages = await Messages(s.CompteId, s.Langue, ct);
        DateTimeOffset? bloque = null;
        if (s.Etat is EtatsCompte.Clos or EtatsCompte.Suspendu)
        {
            var compte = await depot.CompteParIdAsync(s.CompteId, ct);
            if (compte is not null && await depot.BlocageActifAsync(compte.TelephoneEmpreinte, maintenant, ct) is { } fin) bloque = Textes.HeureAlgerie(fin);
        }
        // Réservations suspendues (script 004) : le compte reste ouvert ; la PWA n'offre plus l'envoi d'une ordonnance jusqu'à cette date
        DateTimeOffset? suspendues = null;
        if (s.Etat == EtatsCompte.Actif && await depot.CompteParIdAsync(s.CompteId, ct) is { } actif
            && await depot.SuspensionReservationsActiveAsync(actif.TelephoneEmpreinte, maintenant, ct) is { } finSuspension) suspendues = Textes.HeureAlgerie(finSuspension);
        return new VueCompte(s.Prenom, s.Langue, s.Etat, bloque, consentements.Select(c => new ConsentementDonne(c.Type, c.Version, Textes.HeureAlgerie(c.DonneLe))).ToList(),
            messages, consentements.Any(c => c.Type == TypesConsentement.Avertissement && c.Version == options.Textes.VersionAvertissement),
            consentements.Any(c => c.Type == TypesConsentement.Ordonnance && c.Version == options.Textes.VersionOrdonnance), suspendues);
    }

    private async Task<IReadOnlyList<MessageRendu>> Messages(Guid compteId, string langue, CancellationToken ct) =>
        (await depot.MessagesAsync(compteId, MessagesMax, ct))
        .Select(m => new MessageRendu(m.Type, m.Motif, m.Restant, m.FinLe is { } f ? Textes.HeureAlgerie(f) : null, Textes.HeureAlgerie(m.CreeLe), Textes.Message(m, langue))).ToList();

    /// <summary>Export des données du compte (GET /moi/donnees) : le téléphone est déchiffré pour son propriétaire seulement.</summary>
    public async Task<ExportDonnees?> ExporterAsync(LigneSession s, CancellationToken ct)
    {
        var compte = await depot.CompteParIdAsync(s.CompteId, ct);
        if (compte is null) return null;
        var consentements = await depot.ConsentementsAsync(s.CompteId, ct);
        return new ExportDonnees(compte.Prenom, coffre.Dechiffrer(compte.TelephoneChiffre, compte.Id), compte.Langue, compte.Etat, Textes.HeureAlgerie(compte.CreeLe),
            compte.ActiveLe is { } a ? Textes.HeureAlgerie(a) : null, consentements.Select(c => new ConsentementDonne(c.Type, c.Version, Textes.HeureAlgerie(c.DonneLe))).ToList(),
            await Messages(s.CompteId, compte.Langue, ct));
    }

    /// <summary>
    /// Suppression du compte (DELETE /moi). Refusée pour un compte suspendu ou clos : sinon un patient sanctionné efface son compte pour
    /// repartir à zéro (le blocage du numéro et les refus comptés survivent de toute façon à la suppression).
    /// </summary>
    public async Task<Resultat<bool>> SupprimerAsync(LigneSession s, CancellationToken ct)
    {
        if (s.Etat is EtatsCompte.Suspendu or EtatsCompte.Clos) return Resultat<bool>.Echec(409, "suppression_impossible");
        var supprime = await depot.SupprimerCompteAsync(s.CompteId, Carnet.Origines.Patient, Carnet.Motifs.DemandePatient, ct);
        if (supprime) journal.LogInformation("Compte supprimé à la demande du patient");
        return Resultat<bool>.Ok(supprime);
    }
}
