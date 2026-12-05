using System.Text.RegularExpressions;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Patients.Qarib;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (lot E3) : retrait d'une réservation par son code, à la caisse ----
// Le vendeur scanne le QR de retrait (le code de 8 caractères, rien d'autre) ou le tape. Le central rend les produits mis de côté et leurs prix annoncés ;
// le poste remplit le panier, et l'encaissement suit les règles et contrôles habituels de la caisse (rien n'est contourné). Après l'encaissement, le central est
// prévenu (idempotent sur la référence de la vente) ; s'il ne répond pas, la file de rattrapage locale (patient_retrait_local) renvoie plus tard : la vente
// n'est jamais bloquée. LE CODE N'EST NI JOURNALISÉ NI GARDÉ : il ne vit que le temps de l'appel.

/// <summary>Règles pures du code de retrait (même alphabet et même normalisation que le central : cloud_patient_code_normaliser).</summary>
public static partial class RegleRetraitQarib
{
    public const int LongueurCode = 8;
    public const int RetraitsParPassage = 50;

    [GeneratedRegex("^[0-9A-HJKMNP-TV-Z]{8}$")]
    private static partial Regex FormeCode();

    [GeneratedRegex("^[A-Za-z0-9_.:-]{1,64}$")]
    private static partial Regex FormeReference();

    /// <summary>
    /// Code normalisé : espaces et tirets retirés, majuscules, O devient 0, I et L deviennent 1 (comme au central) ; null si le texte n'a pas la forme d'un code
    /// (8 caractères de l'alphabet 0-9 A-Z sans I, L, O, U). Un texte qui n'a pas cette forme n'est jamais envoyé au central.
    /// </summary>
    public static string? NormaliserCode(string? saisie)
    {
        if (string.IsNullOrWhiteSpace(saisie) || saisie.Length > 40) return null;
        var t = new string(saisie.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant().Replace('O', '0').Replace('I', '1').Replace('L', '1');
        return FormeCode().IsMatch(t) ? t : null;
    }

    public static bool ReservationIdValide(string? id) => id is { Length: 36 } && Guid.TryParseExact(id, "D", out _);

    /// <summary>Référence de la vente envoyée au central (numéro du ticket) : 1 à 64 caractères A-Z a-z 0-9 _ . : -.</summary>
    public static bool ReferenceValide(string? reference) => reference is not null && FormeReference().IsMatch(reference);

    /// <summary>Statuts du central qui mettent fin au rattrapage (la vente est faite, rien ne changera en réessayant) : tout sauf une panne.</summary>
    public static bool StatutFinal(string statut) => statut is "ok" or "deja" or "inconnu" or "expiree" or "annulee" or "format";
}

/// <summary>Ligne mise de côté, avec le nom du produit lu dans le catalogue de l'officine. Prix : prix annoncé au patient (par boîte).</summary>
public sealed record LigneRetraitOuverte(int Ligne, long ProduitId, string Nom, int Quantite, decimal Prix);

/// <summary>Réservation ouverte par son code : Prenom du patient (jamais de nom ni de téléphone), fin de validité, lignes dans l'ordre.</summary>
public sealed record RetraitOuvert(string ReservationId, string? Prenom, DateTime ExpireLeUtc, IReadOnlyList<LigneRetraitOuverte> Lignes);

/// <summary>Résultat d'une ouverture : Ok avec le retrait, ou un statut stable avec son message clair (jamais le code, jamais une donnée du patient).</summary>
public sealed record ResultatOuvertureRetrait(string Statut, string? Message, RetraitOuvert? Retrait)
{
    public const string Ok = "ok", Inactif = "inactif", Format = "format", Inconnu = "inconnu", AutreOfficine = "autre_officine", DejaRetiree = "deja_retiree",
        Expiree = "expiree", Annulee = "annulee", Limite = "limite", Psychotrope = "psychotrope", ProduitInconnu = "produit_inconnu",
        CentralIndisponible = "central_indisponible";
}

/// <summary>
/// Prix annoncés d'une réservation ouverte à la caisse, retenus PAR LE SERVEUR au moment de l'ouverture (réponse du central) : à l'encaissement, le prix annoncé est relu ici,
/// jamais pris du poste. Par produit : prix annoncé (par boîte) et nombre de boîtes réservées. Mémoire seulement (ni le code ni le prénom : prix et quantités) ; une
/// réservation inconnue (serveur relancé, délai dépassé) n'a pas de prix annoncé : la caisse applique son prix et le dit.
/// </summary>
public interface IPrixRetraitsQarib
{
    void Retenir(string reservationId, IReadOnlyList<LigneRetraitOuverte> lignes, DateTime expireLeUtc);
    IReadOnlyDictionary<long, (decimal Prix, int Quantite)>? Lire(string reservationId);
}

/// <summary>Registre en mémoire (singleton). Entrée gardée jusqu'à 24 h après la fin de validité de la réservation (nouvel envoi du même panier), au plus 500 entrées.</summary>
public sealed class PrixRetraitsQaribEnMemoire(IHorloge horloge) : IPrixRetraitsQarib
{
    private const int Maximum = 500;
    private readonly object _verrou = new();
    private readonly Dictionary<string, (DateTime Fin, Dictionary<long, (decimal, int)> Prix)> _entrees = [];

    public void Retenir(string reservationId, IReadOnlyList<LigneRetraitOuverte> lignes, DateTime expireLeUtc)
    {
        // Plusieurs lignes du même produit : le prix annoncé le plus élevé (jamais plus que ce qui a été annoncé sur chaque ligne), quantités additionnées
        var prix = new Dictionary<long, (decimal, int)>();
        foreach (var l in lignes)
            prix[l.ProduitId] = prix.TryGetValue(l.ProduitId, out var d) ? (Math.Max(d.Item1, l.Prix), d.Item2 + l.Quantite) : (l.Prix, l.Quantite);
        lock (_verrou)
        {
            var maintenant = horloge.MaintenantUtc;
            foreach (var cle in _entrees.Where(e => e.Value.Fin < maintenant).Select(e => e.Key).ToList()) _entrees.Remove(cle);
            if (_entrees.Count >= Maximum && !_entrees.ContainsKey(reservationId))
                _entrees.Remove(_entrees.OrderBy(e => e.Value.Fin).First().Key);
            _entrees[reservationId] = (expireLeUtc.AddHours(24), prix);
        }
    }

    public IReadOnlyDictionary<long, (decimal Prix, int Quantite)>? Lire(string reservationId)
    {
        lock (_verrou)
        {
            if (!_entrees.TryGetValue(reservationId, out var e) || e.Fin < horloge.MaintenantUtc) return null;
            return e.Prix.ToDictionary(x => x.Key, x => (x.Value.Item1, x.Value.Item2));
        }
    }
}

/// <summary>Retrait encaissé dont le central n'a pas encore été prévenu (file de rattrapage, table patient_retrait_local).</summary>
public sealed record RetraitAEnvoyer(long Id, string ReservationId, string Reference, long UtilisateurId, int Tentatives);

/// <summary>File de rattrapage de l'encaissement d'un retrait (script 212). La ligne est écrite avec la vente, dans la même transaction (VentesEcritureSql).</summary>
public interface IRetraitsQaribDepot
{
    Task<IReadOnlyList<RetraitAEnvoyer>> ListerAEnvoyerAsync(int max, CancellationToken ct = default);
    /// <summary>Le central a répondu : <paramref name="resultat"/> « ok » ou « deja » = prévenu ; un autre statut final est gardé comme dernière erreur.</summary>
    Task MarquerEnvoyeAsync(long id, string resultat, CancellationToken ct = default);
    /// <summary>Le central n'a pas répondu : une tentative de plus, motif court (jamais le code, jamais de donnée du patient).</summary>
    Task NoterEchecAsync(long id, string motif, CancellationToken ct = default);
    Task<int> CompterAEnvoyerAsync(CancellationToken ct = default);
}

/// <summary>
/// Ouverture d'un retrait à la caisse (droit « patients.retirer »). Contrôles : service Qarib actif avec l'accord du titulaire, forme du code (rien n'est envoyé
/// au central sinon), réponse du central, puis défense en profondeur : aucune ligne psychotrope ou sensible (le central n'en accepte jamais dans une
/// réservation) et tous les produits connus du catalogue. Rien n'est écrit : la réservation n'est consommée qu'après l'encaissement.
/// </summary>
public sealed class OuvrirRetraitQarib(IQaribDepot depot, IClasseProduitsQarib classes, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client,
    IPermissionService droits, IHorloge horloge, IJournal journal, IPrixRetraitsQarib? prix = null)
{
    public const string Action = "patient_retrait_ouvert";

    public const string MessageInactif = "Tracodex Qarib n'est pas actif sur cette officine : retrait par code impossible.";
    public const string MessageFormat = "Code de retrait invalide : 8 caractères (chiffres et lettres, sans I, L, O ni U).";
    public const string MessageInconnu = "Code de retrait inconnu : vérifiez-le et ressaisissez-le.";
    public const string MessageAutreOfficine = "Ce code correspond à une réservation d'une autre officine.";
    public const string MessageDejaRetiree = "Cette réservation a déjà été retirée.";
    public const string MessageExpiree = "Cette réservation a expiré.";
    public const string MessageAnnulee = "Cette réservation a été annulée par le patient.";
    public const string MessageLimite = "Trop de codes erronés en peu de temps : réessayez dans quelques minutes.";
    public const string MessagePsychotrope = "Un produit de cette réservation est psychotrope ou sensible : Qarib ne traite pas ces produits. Le retrait par code est refusé, traitez la vente au comptoir.";
    public const string MessageProduitInconnu = "Un produit de cette réservation n'est plus au catalogue de l'officine : traitez la vente au comptoir.";

    public async Task<ResultatOuvertureRetrait> ExecuterAsync(string? saisie, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsRetirer, "retirer une réservation Tracodex Qarib à la caisse", ct);
        var reglage = await depot.LireReglageAsync(ct);
        if (!reglage.Active || !reglage.Accord) return new(ResultatOuvertureRetrait.Inactif, MessageInactif, null);
        var code = RegleRetraitQarib.NormaliserCode(saisie);
        if (code is null) return new(ResultatOuvertureRetrait.Format, MessageFormat, null);
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse)
            return new(ResultatOuvertureRetrait.CentralIndisponible, CentralVitrine.MessageNonActivee, null);

        RetraitOuvertCentral r;
        try { r = await client.OuvrirRetraitAsync(adresse, code, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { return new(ResultatOuvertureRetrait.CentralIndisponible, CentralVitrine.Message(motif), null); }

        switch (r.Statut)
        {
            case "ok": break;
            case "inconnu": return new(ResultatOuvertureRetrait.Inconnu, MessageInconnu, null);
            case "autre_officine": return new(ResultatOuvertureRetrait.AutreOfficine, MessageAutreOfficine, null);
            case "deja_retiree": return new(ResultatOuvertureRetrait.DejaRetiree, MessageDejaRetiree, null);
            case "expiree": return new(ResultatOuvertureRetrait.Expiree, MessageExpiree, null);
            case "annulee": return new(ResultatOuvertureRetrait.Annulee, MessageAnnulee, null);
            case "limite": return new(ResultatOuvertureRetrait.Limite, MessageLimite, null);
            default: return new(ResultatOuvertureRetrait.Format, MessageFormat, null);
        }
        if (!RegleRetraitQarib.ReservationIdValide(r.ReservationId) || r.ExpireLeUtc is not { } expire || r.Lignes.Count == 0)
            throw new ServeurCentralException("réponse du serveur central incomplète (retrait Tracodex Qarib)");

        var produits = await classes.LireAsync(r.Lignes.Select(l => l.ProduitId).Distinct().ToList(), ct);
        if (produits.Any(p => RegleQarib.PsychotropeOuSensible(p.Classe, p.Sensible))) return new(ResultatOuvertureRetrait.Psychotrope, MessagePsychotrope, null);
        var noms = produits.ToDictionary(p => p.Id, p => p.Nom);
        if (r.Lignes.Any(l => !noms.ContainsKey(l.ProduitId))) return new(ResultatOuvertureRetrait.ProduitInconnu, MessageProduitInconnu, null);

        var retrait = new RetraitOuvert(r.ReservationId!, RegleQarib.TexteAffichable(r.Prenom, 60), expire,
            r.Lignes.OrderBy(l => l.Ligne).Select(l => new LigneRetraitOuverte(l.Ligne, l.ProduitId, noms[l.ProduitId], l.Quantite, l.Prix)).ToList());
        // Prix annoncés retenus par le serveur : l'encaissement les relit ici (jamais du poste)
        prix?.Retenir(retrait.ReservationId, retrait.Lignes, expire);
        // Journal : réservation et nombre de lignes seulement (ni code, ni prénom, ni produit)
        await journal.EcrireAsync(utilisateurId, Action, "patient_retrait_local", null,
            new Dictionary<string, object?> { ["reservation"] = retrait.ReservationId, ["lignes"] = retrait.Lignes.Count, ["role"] = r.Role }, Permissions.PatientsRetirer, ct);
        return new(ResultatOuvertureRetrait.Ok, null, retrait);
    }
}

/// <summary>
/// Rattrapage des retraits encaissés : prévient le central (« consommer », idempotent sur la référence de la vente). Un central injoignable laisse la ligne en
/// file pour le passage suivant ; une réponse du central (même un refus : réservation expirée entre-temps…) met fin au rattrapage, la vente étant faite. La
/// référence et l'employé viennent de la file locale ; jamais le code, jamais de donnée du patient dans les journaux.
/// </summary>
public sealed class RattraperRetraitsQarib(IRetraitsQaribDepot retraits, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IHorloge horloge)
{
    /// <summary>Nombre de retraits dont le central a été prévenu pendant ce passage (ceux qui n'ont pas pu l'être restent en file).</summary>
    public async Task<int> ExecuterAsync(CancellationToken ct = default)
    {
        var aEnvoyer = await retraits.ListerAEnvoyerAsync(RegleRetraitQarib.RetraitsParPassage, ct);
        if (aEnvoyer.Count == 0) return 0;
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return 0;
        var faits = 0;
        foreach (var r in aEnvoyer)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!RegleRetraitQarib.ReservationIdValide(r.ReservationId) || !RegleRetraitQarib.ReferenceValide(r.Reference))
                {
                    await retraits.MarquerEnvoyeAsync(r.Id, "format", ct);
                    continue;
                }
                var statut = await client.ConsommerRetraitAsync(adresse, r.ReservationId, r.Reference, r.UtilisateurId, ct);
                if (!RegleRetraitQarib.StatutFinal(statut)) { await retraits.NoterEchecAsync(r.Id, "reponse_inattendue", ct); continue; }
                await retraits.MarquerEnvoyeAsync(r.Id, statut, ct);
                faits++;
            }
            catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif)
            {
                await retraits.NoterEchecAsync(r.Id, motif, ct);
                break;   // le central ne répond pas : inutile d'insister pour les suivants
            }
        }
        return faits;
    }
}
