using Pharma.Patient.Donnees;
using Pharma.Patient.Securite;

namespace Pharma.Patient.Comptes;

/// <summary>Sessions : cookie opaque (256 bits), seule son empreinte SHA-256 est en base ; expiration glissante bornée par une durée absolue.</summary>
public sealed class ServiceSessions(DepotPatient depot, OptionsPatient options, TimeProvider horloge)
{
    /// <summary>La prolongation n'écrit en base qu'au plus une fois par ce délai (limite les écritures).</summary>
    private static readonly TimeSpan PasProlongation = TimeSpan.FromMinutes(10);

    /// <summary>Session du jeton du cookie ; null si absent, inconnu, expiré ou révoqué.</summary>
    public async Task<LigneSession?> AuthentifierAsync(string? jeton, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(jeton) || jeton.Length > 128) return null;
        var maintenant = horloge.GetUtcNow();
        var s = await depot.SessionParJetonAsync(CoffreCles.HacherJeton(jeton), maintenant, ct);
        if (s is null) return null;
        if (maintenant - s.VuLe >= PasProlongation)
        {
            var expire = Min(maintenant.AddDays(options.Sessions.InactiviteJours), s.CreeLe.AddDays(options.Sessions.DureeMaxJours));
            await depot.ProlongerSessionAsync(s.SessionId, s.CompteId, maintenant, expire, ct);
            s = s with { VuLe = maintenant, ExpireLe = expire };
        }
        return s;
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}

/// <summary>Consentements du patient : compte, ordonnance, avertissement « psychotrope » (version tracée).</summary>
public sealed class ServiceConsentements(DepotPatient depot, OptionsPatient options, TimeProvider horloge)
{
    private string VersionCourante(string type) => type switch
    {
        TypesConsentement.Compte => options.Textes.VersionConditions,
        TypesConsentement.Ordonnance => options.Textes.VersionOrdonnance,
        _ => options.Textes.VersionAvertissement,
    };

    /// <summary>
    /// Donne un consentement. Codes : type_inconnu (400), version_obsolete (422 : le patient doit lire la version en vigueur),
    /// compte_non_actif (403 : « ordonnance » et « avertissement » exigent un compte activé au comptoir).
    /// </summary>
    public async Task<Resultat<ConsentementDonne>> DonnerAsync(LigneSession s, string? type, string? version, CancellationToken ct, string? langueLue = null, string? empreinte = null)
    {
        if (!TypesConsentement.Connu(type)) return Resultat<ConsentementDonne>.Echec(400, "type_inconnu");
        if (string.IsNullOrWhiteSpace(version)) return Resultat<ConsentementDonne>.Echec(400, "parametres");
        var autorise = type == TypesConsentement.Compte ? s.Etat is EtatsCompte.AActiver or EtatsCompte.Actif : s.Etat == EtatsCompte.Actif;
        if (!autorise) return Resultat<ConsentementDonne>.Echec(403, "compte_non_actif");
        if (version != VersionCourante(type!)) return Resultat<ConsentementDonne>.Echec(422, "version_obsolete");
        if (TextesConsentement.Controler(type!, langueLue, s.Langue, empreinte, out var langue) is { } refus) return Resultat<ConsentementDonne>.Echec(refus.Statut, refus.Code);
        var maintenant = horloge.GetUtcNow();
        var existants = await depot.ConsentementsAsync(s.CompteId, ct);
        if (existants.FirstOrDefault(c => c.Type == type && c.Version == version) is { } deja)
            return Resultat<ConsentementDonne>.Ok(new ConsentementDonne(deja.Type, deja.Version, Textes.HeureAlgerie(deja.DonneLe)));
        await depot.DonnerConsentementAsync(s.CompteId, type!, version, langue, maintenant, ct);
        return Resultat<ConsentementDonne>.Ok(new ConsentementDonne(type!, version, Textes.HeureAlgerie(maintenant)));
    }

    /// <summary>Retire un consentement (toujours possible, quel que soit l'état). Le consentement « compte » ne se retire qu'en supprimant le compte (409).</summary>
    public async Task<Resultat<bool>> RetirerAsync(LigneSession s, string? type, CancellationToken ct)
    {
        if (!TypesConsentement.Connu(type)) return Resultat<bool>.Echec(400, "type_inconnu");
        if (type == TypesConsentement.Compte) return Resultat<bool>.Echec(409, "consentement_obligatoire");
        return await depot.RetirerConsentementAsync(s.CompteId, type!, horloge.GetUtcNow(), ct)
            ? Resultat<bool>.Ok(true)
            : Resultat<bool>.Echec(404, "consentement_absent");
    }

    /// <summary>
    /// Vrai si le compte peut envoyer une ordonnance : activé, consentement « ordonnance » ET avertissement « psychotrope » donnés dans la version
    /// en vigueur. Utilisé par l'envoi d'ordonnance (lot Q2, 403 sinon).
    /// </summary>
    public async Task<bool> PeutEnvoyerOrdonnanceAsync(LigneSession s, CancellationToken ct)
    {
        if (s.Etat != EtatsCompte.Actif) return false;
        var c = await depot.ConsentementsAsync(s.CompteId, ct);
        return c.Any(x => x.Type == TypesConsentement.Ordonnance && x.Version == options.Textes.VersionOrdonnance)
               && c.Any(x => x.Type == TypesConsentement.Avertissement && x.Version == options.Textes.VersionAvertissement);
    }
}
