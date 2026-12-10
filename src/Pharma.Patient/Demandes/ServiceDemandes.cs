using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Ordonnances;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Demandes;

public sealed record CleDemandeDto(string Id, string Publique);

/// <summary>Ce que la page voit d'un lien valable : adresse masquée, fin de validité, essais restants, clé de l'éditeur, version du texte. Rien d'autre.</summary>
public sealed record VueLienDto(string Indice, DateTimeOffset ExpireLe, int EssaisRestants, CleDemandeDto Cle, string VersionTexte, int TailleMorceauMax);

public sealed record DepotOuvertDto(Guid Id, string Secret, int TailleMorceauMax);

public sealed record MorceauDemandeDto(int N, int Recus, int Morceaux, bool Complet);

/// <summary>Corps de POST /demandes-tracodex (aucun texte libre). Le jeton du lien n'est jamais dans l'adresse.</summary>
public sealed record DepotDemandeDto(string? Jeton, string? Code, string? Formule, OfficineDemandeDto? Officine, TitulaireDemandeDto? Titulaire, PieceDemandeDto? Piece,
    string? VersionTexte);

public sealed record OfficineDemandeDto(string? Nom, string? Adresse, string? Wilaya, int CommuneId, string? Telephone);

public sealed record TitulaireDemandeDto(string? Nom, string? Telephone);

public sealed record PieceDemandeDto(string? Nature, string? Numero, int Taille, int Morceaux);

/// <summary>
/// Premières demandes par un lien sécurisé (version légère, sous-lot 1f ; décisions B8 et B9 du titulaire, 2026-12-10).
/// Le lien vient du central (empreintes du jeton et du code seulement) ; la demande repart vers le central par la relève. La photo de la pièce
/// arrive CHIFFRÉE (clé de l'éditeur) : seuls l'en-tête, la taille et l'empreinte sont contrôlés ici. Un lien inconnu, échu, utilisé, annulé ou
/// bloqué donne toujours la même réponse (404 « lien_invalide ») ; 5 codes faux bloquent le lien et préviennent l'éditeur.
/// </summary>
public sealed partial class ServiceDemandes(DepotPatient depot, DepotDemandes dep, OptionsPatient options, TimeProvider horloge, ILogger<ServiceDemandes> journal)
{
    [GeneratedRegex("^[A-Za-z0-9_-]{43}$")] private static partial Regex Jeton();
    [GeneratedRegex("^[0-9]{6}$")] private static partial Regex Code();
    [GeneratedRegex("^[0-9a-f]{64}$")] private static partial Regex Hex64();
    [GeneratedRegex("^[0-9]{2}$")] private static partial Regex Wilaya();
    [GeneratedRegex(@"^\+?[0-9]{8,15}$")] private static partial Regex Telephone();

    private OptionsDemandes O => options.Demandes;

    /// <summary>Empreinte SHA-256 du jeton du lien (43 caractères base64url, 32 octets) ; null si la forme est fausse.</summary>
    public static byte[]? EmpreinteJeton(string? jeton)
    {
        if (jeton is null || !Jeton().IsMatch(jeton)) return null;
        var octets = new byte[33];
        if (!Convert.TryFromBase64String(jeton.Replace('-', '+').Replace('_', '/') + "=", octets, out var n) || n != 32) return null;
        return SHA256.HashData(octets.AsSpan(0, 32));
    }

    private static bool Utilisable(LigneLien l, DateTimeOffset maintenant) => l.Etat is "actif" or "en_depot" && l.ExpireLe > maintenant;

    private static Resultat<T> Invalide<T>() => Resultat<T>.Echec(404, "lien_invalide");

    // ===== Page publique ==========================================================================================================

    public async Task<Resultat<VueLienDto>> ConsulterAsync(string? jeton, CancellationToken ct)
    {
        if (EmpreinteJeton(jeton) is not { } empreinte) return Invalide<VueLienDto>();
        var l = await dep.LienParJetonAsync(empreinte, ct);
        if (l is null || !Utilisable(l, horloge.GetUtcNow())) return Invalide<VueLienDto>();
        return Resultat<VueLienDto>.Ok(new VueLienDto(l.Indice, l.ExpireLe, OptionsDemandes.EssaisMax - l.Essais, new CleDemandeDto(l.CleId, l.ClePublique), O.VersionTexte,
            O.TailleMorceauMaxOctets));
    }

    /// <summary>
    /// Texte d'une saisie : sans espace en trop, longueur bornée, sans caractère de contrôle (Cc) ni caractère de mise en forme invisible (Cf :
    /// U+202E qui inverse le sens du texte, espaces de largeur nulle…) qui pourrait tromper l'éditeur à l'écran (audit 1e, point 5) ; null si refusé.
    /// </summary>
    public static string? Texte(string? s, int min, int max)
    {
        var t = s?.Trim();
        if (t is null || t.Length < min || t.Length > max || !SansInvisibles(t)) return null;
        return t;
    }

    /// <summary>Vrai si le texte n'a aucun caractère des catégories Unicode Cc ni Cf (paires de substitution comprises).</summary>
    public static bool SansInvisibles(string t) =>
        !t.EnumerateRunes().Any(r => Rune.GetUnicodeCategory(r) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format);

    private static string? Tel(string? s)
    {
        var t = s?.Replace(" ", "", StringComparison.Ordinal).Trim();
        return t is not null && Telephone().IsMatch(t) ? t : null;
    }

    /// <summary>Contrôle des champs (avant tout accès à la base : un refus de forme ne consomme aucun essai de code).</summary>
    public Resultat<(string Formule, ChampsDemandeV1 Champs, int Taille, int Morceaux)> ControlerChamps(DepotDemandeDto d)
    {
        static Resultat<(string, ChampsDemandeV1, int, int)> Refus(string champ) => Resultat<(string, ChampsDemandeV1, int, int)>.Echec(400, "champ_" + champ);
        if (d.Formule is not ("legere" or "complete")) return Refus("formule");
        if (d.Officine is null || d.Titulaire is null || d.Piece is null) return Refus("manquant");
        if (Texte(d.Officine.Nom, 2, 120) is not { } nom) return Refus("nom");
        if (Texte(d.Officine.Adresse, 5, 300) is not { } adresse) return Refus("adresse");
        if (d.Officine.Wilaya is null || !Wilaya().IsMatch(d.Officine.Wilaya) || d.Officine.CommuneId <= 0) return Refus("commune");
        if (Tel(d.Officine.Telephone) is not { } telephone) return Refus("telephone");
        if (Texte(d.Titulaire.Nom, 2, 120) is not { } titulaire) return Refus("titulaire");
        string? telTitulaire = null;
        if (!string.IsNullOrWhiteSpace(d.Titulaire.Telephone) && (telTitulaire = Tel(d.Titulaire.Telephone)) is null) return Refus("telephone_titulaire");
        if (d.Piece.Nature != "agrement") return Refus("piece");
        if (Texte(d.Piece.Numero, 3, 40) is not { } numero) return Refus("agrement");
        if (d.VersionTexte != O.VersionTexte) return Refus("texte");
        if (d.Piece.Taille < EnveloppeV1.TailleMinimale || d.Piece.Taille > OptionsDemandes.EnveloppeMaxOctets) return Resultat<(string, ChampsDemandeV1, int, int)>.Echec(413, "trop_gros");
        var attendus = (d.Piece.Taille + O.TailleMorceauMaxOctets - 1) / O.TailleMorceauMaxOctets;
        if (d.Piece.Morceaux != attendus) return Refus("morceaux");
        return Resultat<(string, ChampsDemandeV1, int, int)>.Ok((d.Formule, new ChampsDemandeV1(nom, adresse, d.Officine.Wilaya, d.Officine.CommuneId, telephone, titulaire,
            telTitulaire, "agrement", numero), d.Piece.Taille, d.Piece.Morceaux));
    }

    /// <summary>
    /// Dépôt : champs contrôlés, puis lien, puis code (comparaison à temps constant de l'empreinte). Code faux : 422 « code_faux » (essai compté) ;
    /// au 5e : 423 « lien_bloque ». Code juste : un dépôt est ouvert (secret rendu une fois, gardé haché) pour envoyer la photo chiffrée en morceaux.
    /// </summary>
    public async Task<Resultat<DepotOuvertDto>> DeposerAsync(DepotDemandeDto d, CancellationToken ct)
    {
        if (EmpreinteJeton(d.Jeton) is not { } empreinte) return Invalide<DepotOuvertDto>();
        var champs = ControlerChamps(d);
        if (!champs.Succes) return Resultat<DepotOuvertDto>.Echec(champs.Erreur!.Statut, champs.Erreur.Code);
        if (d.Code is null || !Code().IsMatch(d.Code)) return Resultat<DepotOuvertDto>.Echec(400, "champ_code");
        var (formule, c, taille, morceaux) = champs.Valeur;
        var maintenant = horloge.GetUtcNow();
        var resultat = await depot.TransactionAsync(async tx =>
        {
            var l = await dep.LienParJetonAsync(empreinte, ct, tx, verrou: true);
            if (l is null || !Utilisable(l, maintenant)) return Invalide<DepotOuvertDto>();
            var attendu = Encoding.ASCII.GetBytes(l.CodeEmpreinte);
            var recu = Encoding.ASCII.GetBytes(EmpreinteCodeDemandeV1.Calculer(l.Id, d.Code));
            if (!CryptographicOperations.FixedTimeEquals(attendu, recu))
            {
                var bloque = JsonSerializer.Serialize<ElementReleveV1>(new ElementLienBloqueV1(0, l.Id, maintenant), JsonRelais.Options);
                var essais = await dep.CompterEssaiAsync(tx, l.Id, OptionsDemandes.EssaisMax, bloque, maintenant, ct);
                return essais >= OptionsDemandes.EssaisMax ? Resultat<DepotOuvertDto>.Echec(423, "lien_bloque") : Resultat<DepotOuvertDto>.Echec(422, "code_faux");
            }
            var secret = RandomNumberGenerator.GetBytes(32);
            var id = Guid.NewGuid();
            await dep.CreerDepotAsync(tx, id, l.Id, SHA256.HashData(secret), formule, JsonSerializer.Serialize(c, JsonRelais.Options), O.VersionTexte, taille, morceaux, maintenant, ct);
            return Resultat<DepotOuvertDto>.Ok(new DepotOuvertDto(id, Base64Url(secret), O.TailleMorceauMaxOctets));
        }, ct);
        if (resultat.Erreur?.Code == "lien_bloque") journal.LogWarning("Lien de première demande bloqué après {Essais} codes faux", OptionsDemandes.EssaisMax);
        return resultat;
    }

    private static string Base64Url(byte[] octets) => Convert.ToBase64String(octets).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// Un morceau de la photo chiffrée. Secret du dépôt exigé (en-tête X-Depot) ; tout écart rend 404 « introuvable ». Morceau 0 : en-tête de
    /// l'enveloppe contrôlé face à la clé de l'éditeur du lien. Complet et de la bonne taille : demande posée dans la file du relais, lien utilisé.
    /// </summary>
    public async Task<Resultat<MorceauDemandeDto>> RecevoirMorceauAsync(Guid id, string? secret, int n, byte[] contenu, CancellationToken ct)
    {
        if (contenu.Length == 0) return Resultat<MorceauDemandeDto>.Echec(400, "parametres");
        if (contenu.Length > O.TailleMorceauMaxOctets) return Resultat<MorceauDemandeDto>.Echec(413, "trop_gros");
        var secretOctets = SecretOctets(secret);
        var maintenant = horloge.GetUtcNow();
        var resultat = await depot.TransactionAsync(async tx =>
        {
            // Audit 1e, point 3 : le LIEN est verrouillé avant le dépôt, dans le même ordre que DeposerAsync (lien, puis dépôt) : un dépôt relancé
            // pendant l'envoi d'un morceau attend au lieu de se bloquer mutuellement avec lui (erreur 500)
            if (secretOctets is null || await dep.LienDuDepotAsync(tx, id, ct) is not { } lienId) return Resultat<MorceauDemandeDto>.Echec(404, "introuvable");
            var l = await dep.LienAsync(lienId, ct, tx, verrou: true);
            var d = await dep.DepotAsync(tx, id, ct);
            if (d is null || !CryptographicOperations.FixedTimeEquals(d.SecretSha256, SHA256.HashData(secretOctets)))
                return Resultat<MorceauDemandeDto>.Echec(404, "introuvable");
            if (d.Statut != "en_envoi") return Resultat<MorceauDemandeDto>.Echec(409, "envoi_termine");
            if (l is null || d.LienId != lienId || l.Etat != "en_depot" || l.ExpireLe <= maintenant) return Resultat<MorceauDemandeDto>.Echec(404, "introuvable");
            if (n < 0 || n >= d.Morceaux) return Resultat<MorceauDemandeDto>.Echec(400, "parametres");
            if (n == 0)
            {
                switch (EnveloppeV1.Controler(contenu, l.CleId))
                {
                    case ControleEntete.AutreCle: return Resultat<MorceauDemandeDto>.Echec(409, "cle_obsolete");
                    case not ControleEntete.Ok: return Resultat<MorceauDemandeDto>.Echec(422, "enveloppe_invalide");
                }
            }
            await dep.EnregistrerMorceauAsync(tx, id, n, contenu, ct);
            var (recus, octets) = await dep.ReceptionAsync(tx, id, ct);
            if (octets > d.Taille || (recus == d.Morceaux && octets != d.Taille))
            {
                await dep.EffacerMorceauxAsync(tx, id, ct);
                return Resultat<MorceauDemandeDto>.Echec(422, "taille_incoherente");
            }
            var complet = recus == d.Morceaux;
            if (complet)
            {
                var empreinte = Convert.ToHexStringLower(await dep.EmpreinteAsync(tx, id, ct));
                var champs = JsonSerializer.Deserialize<ChampsDemandeV1>(d.ChampsJson, JsonRelais.Options)!;
                var element = new ElementDemandeTracodexV1(0, d.Id, d.LienId, d.Formule, champs, d.VersionConsentement, maintenant, l.CleId, d.Taille, d.Morceaux, empreinte);
                await dep.TerminerAsync(tx, d, empreinte, JsonSerializer.Serialize<ElementReleveV1>(element, JsonRelais.Options), maintenant, ct);
            }
            return Resultat<MorceauDemandeDto>.Ok(new MorceauDemandeDto(n, recus, d.Morceaux, complet));
        }, ct);
        if (resultat.Valeur is { Complet: true }) journal.LogInformation("Première demande complète, prête pour la relève du central");
        return resultat;
    }

    private static byte[]? SecretOctets(string? secret)
    {
        if (secret is null || !Jeton().IsMatch(secret)) return null;
        var octets = new byte[33];
        return Convert.TryFromBase64String(secret.Replace('-', '+').Replace('_', '/') + "=", octets, out var n) && n == 32 ? octets[..32] : null;
    }

    // ===== Événements du central (relais) =========================================================================================

    /// <summary>Lien créé par l'éditeur : formes contrôlées (empreintes, validité de 7 jours au plus, clé de l'éditeur valide et cohérente).</summary>
    public async Task<string> RecevoirLienAsync(EvenementLienDemandeV1 e, DateTimeOffset maintenant, CancellationToken ct)
    {
        if (e.LienId == Guid.Empty || e.JetonEmpreinte is null || !Hex64().IsMatch(e.JetonEmpreinte) || e.CodeEmpreinte is null || !Hex64().IsMatch(e.CodeEmpreinte))
            return "parametres";
        if (e.ExpireLe <= maintenant || e.ExpireLe > maintenant.AddDays(7).AddMinutes(5)) return "validite";
        if (Texte(e.Indice, 1, 80) is not { } indice) return "parametres";
        if (!EnveloppeV1.CleOfficineValide(e.ClePublique, out var cleId) || cleId != e.CleId) return "cle_invalide";
        await depot.TransactionAsync(async tx => await dep.CreerLienAsync(tx, e.LienId, Convert.FromHexString(e.JetonEmpreinte), e.CodeEmpreinte, indice, cleId, e.ClePublique,
            e.ExpireLe, maintenant, ct), ct);
        return "ok";
    }

    /// <summary>Lien annulé par l'éditeur : l'annulation l'emporte (décision du 2026-12-10) ; une demande pas encore relevée est effacée.</summary>
    public async Task<string> AnnulerLienAsync(EvenementLienAnnuleV1 e, DateTimeOffset maintenant, CancellationToken ct)
    {
        var connu = await depot.TransactionAsync(async tx => await dep.AnnulerLienAsync(tx, e.LienId, maintenant, ct), ct);
        return connu ? "ok" : "lien_inconnu";
    }

    /// <summary>Morceau de la pièce chiffrée pour le central (relais, lecture signée).</summary>
    public Task<byte[]?> MorceauPourRelaisAsync(Guid depotId, int n, CancellationToken ct) => dep.MorceauAsync(depotId, n, ct);
}
