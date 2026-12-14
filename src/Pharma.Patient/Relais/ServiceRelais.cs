using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Ordonnances;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Relais;

/// <summary>Appel du relais tel que reçu (en-têtes bruts, corps déjà lu et borné).</summary>
public sealed record DemandeRelais(X509Certificate2? Certificat, string Methode, string Chemin, string? Cle, string? Signature, string? Numero, string? Date,
    string? Idempotence, byte[] Corps);

/// <summary>Réponse du relais : statut HTTP, code stable (ProblemDetails) ou « ok » / « deja_recu », et corps JSON ou octets.</summary>
public sealed record ReponseRelais(int Statut, string Code, byte[]? Corps = null, string TypeContenu = "application/json; charset=utf-8", bool DejaRecu = false)
{
    public bool Succes => Statut == 200;
    public static ReponseRelais Refus(int statut, string code) => new(statut, code);
}

/// <summary>
/// Relais avec le central (lot Q2) : relève des dépôts des patients, téléchargement des enveloppes chiffrées, événements du central.
/// Contrôles, dans l'ordre : certificat client épinglé, numéro et date, fenêtre de temps, signature du contenu (ECDSA P-256), empreinte
/// = Idempotency-Key, JSON valide et format « qarib-relais-v1 », numéro strictement croissant par canal (même numéro et même empreinte :
/// réponse mémorisée rendue ; plus ancien : 409). Un seul appel est traité à la fois par canal. Le central n'envoie jamais de téléphone et
/// ce service n'en journalise aucun.
/// </summary>
public sealed partial class ServiceRelais
{
    private const int AccusesMax = 1000;

    private readonly DepotPatient depot;
    private readonly DepotOrdonnances dep;
    private readonly ServiceComptes comptes;
    private readonly ServiceSanctions sanctions;
    private readonly Pharma.Patient.Demandes.ServiceDemandes demandes;
    private readonly OptionsPatient options;
    private readonly IReadOnlyList<ClePubliqueRelais> cles;
    private readonly HashSet<string> empreintesClients;
    private readonly TimeProvider horloge;
    private readonly ILogger<ServiceRelais> journal;
    private readonly Dictionary<string, SemaphoreSlim> verrous = new() { [SignatureRelais.CanalReleve] = new(1, 1), [SignatureRelais.CanalEvenements] = new(1, 1) };

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex Pseudonyme();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex IdOfficine();

    [GeneratedRegex("^[A-Za-z0-9]{6,16}$")]
    private static partial Regex CodeReservation();

    [GeneratedRegex("^[a-z_]{1,40}$")]
    private static partial Regex MotifTechnique();

    public ServiceRelais(DepotPatient depot, DepotOrdonnances dep, ServiceComptes comptes, ServiceSanctions sanctions, Pharma.Patient.Demandes.ServiceDemandes demandes, OptionsPatient options,
        IReadOnlyList<ClePubliqueRelais> cles, TimeProvider horloge, ILogger<ServiceRelais> journal)
    {
        this.depot = depot;
        this.dep = dep;
        this.comptes = comptes;
        this.sanctions = sanctions;
        this.demandes = demandes;
        this.options = options;
        this.cles = cles;
        this.horloge = horloge;
        this.journal = journal;
        empreintesClients = options.Relais.EmpreintesClients.Select(NormaliserEmpreinte).Where(e => e.Length == 64).ToHashSet(StringComparer.Ordinal);
    }

    public static string NormaliserEmpreinte(string empreinte) => new string(empreinte.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();

    /// <summary>Vrai si le certificat client est présent, en cours de validité et épinglé (SHA-256 du certificat).</summary>
    public bool CertificatAccepte(X509Certificate2? certificat)
    {
        if (certificat is null || empreintesClients.Count == 0) return false;
        var maintenant = horloge.GetUtcNow().UtcDateTime;
        if (maintenant < certificat.NotBefore.ToUniversalTime() || maintenant > certificat.NotAfter.ToUniversalTime()) return false;
        return empreintesClients.Contains(Convert.ToHexStringLower(SHA256.HashData(certificat.RawData)));
    }

    /// <summary>Contrôles communs : certificat, date dans la fenêtre, signature. Renvoie le refus, ou null si l'appel est authentique. « numeroSigne » : 0 pour une lecture.</summary>
    private ReponseRelais? Authentifier(DemandeRelais d, long numeroSigne, out long date)
    {
        date = 0;
        if (!CertificatAccepte(d.Certificat)) return ReponseRelais.Refus(401, "certificat");
        if (!long.TryParse(d.Date, NumberStyles.None, CultureInfo.InvariantCulture, out date)) return ReponseRelais.Refus(400, "format");
        var ecart = Math.Abs(horloge.GetUtcNow().ToUnixTimeSeconds() - date);
        if (ecart > options.Relais.FenetreMinutes * 60L) return ReponseRelais.Refus(422, "date");
        if (!SignatureRelais.Verifier(d.Methode, d.Chemin, numeroSigne, date, d.Corps, d.Cle?.Trim(), d.Signature, cles)) return ReponseRelais.Refus(403, "signature");
        return null;
    }

    /// <summary>Un morceau d'enveloppe chiffrée (GET, lecture signée avec le numéro 0). 404 « introuvable » s'il n'existe plus.</summary>
    public async Task<ReponseRelais> MorceauAsync(DemandeRelais d, Guid ordonnanceId, int ordre, int n, CancellationToken ct)
    {
        if (Authentifier(d with { Corps = [] }, 0, out _) is { } refus) return refus;
        var octets = await dep.MorceauAsync(ordonnanceId, ordre, n, ct);
        return octets is null ? ReponseRelais.Refus(404, "introuvable") : new ReponseRelais(200, "ok", octets, "application/octet-stream");
    }

    /// <summary>Un morceau de la pièce chiffrée d'une première demande (GET, lecture signée avec le numéro 0). 404 « introuvable » s'il n'existe plus.</summary>
    public async Task<ReponseRelais> MorceauDemandeAsync(DemandeRelais d, Guid demandeId, int n, CancellationToken ct)
    {
        if (Authentifier(d with { Corps = [] }, 0, out _) is { } refus) return refus;
        var octets = await demandes.MorceauPourRelaisAsync(demandeId, n, ct);
        return octets is null ? ReponseRelais.Refus(404, "introuvable") : new ReponseRelais(200, "ok", octets, "application/octet-stream");
    }

    /// <summary>POST /relais/v1/releve ou /relais/v1/evenements.</summary>
    public async Task<ReponseRelais> TraiterAsync(DemandeRelais d, string canal, CancellationToken ct)
    {
        if (!long.TryParse(d.Numero, NumberStyles.None, CultureInfo.InvariantCulture, out var numero) || numero < 1) return ReponseRelais.Refus(400, "format");
        if (Authentifier(d, numero, out _) is { } refus) return refus;
        var empreinte = SignatureRelais.Empreinte(d.Corps);
        if (!string.Equals(d.Idempotence?.Trim(), empreinte, StringComparison.OrdinalIgnoreCase)) return ReponseRelais.Refus(400, "format");

        DemandeReleveV1? releve = null;
        LotEvenementsV1? lot = null;
        try
        {
            if (canal == SignatureRelais.CanalReleve) releve = JsonSerializer.Deserialize<DemandeReleveV1>(d.Corps, JsonRelais.Options);
            else lot = JsonSerializer.Deserialize<LotEvenementsV1>(d.Corps, JsonRelais.Options);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException) { return ReponseRelais.Refus(400, "format"); }
        if (releve is { Format: not SignatureRelais.Format } || lot is { Format: not SignatureRelais.Format } || (releve is null && lot is null)) return ReponseRelais.Refus(400, "format");
        if (releve is { Accuses: null } || lot is { Evenements: null }) return ReponseRelais.Refus(400, "format");
        if (releve is { Accuses.Count: > AccusesMax } || (lot is not null && lot.Evenements.Count > options.Relais.EvenementsParLotMax)) return ReponseRelais.Refus(413, "trop_gros");
        if (lot is not null && lot.Evenements.Any(e => e is null)) return ReponseRelais.Refus(400, "format");

        var verrou = verrous[canal];
        await verrou.WaitAsync(ct);
        try
        {
            var maintenant = horloge.GetUtcNow();
            return await depot.TransactionAsync(async tx =>
            {
                var precedent = await dep.NumeroAsync(tx, canal, ct);
                if (precedent is { } p)
                {
                    if (numero == p.Dernier && p.Empreinte == empreinte && p.Reponse is not null)
                        return new ReponseRelais(200, "deja_recu", System.Text.Encoding.UTF8.GetBytes(p.Reponse), DejaRecu: true);
                    if (numero <= p.Dernier) return ReponseRelais.Refus(409, "numero_ancien");
                }
                byte[] corps;
                string aGarder;
                if (releve is not null)
                {
                    var r = await ReleverAsync(tx, releve, maintenant, ct);
                    corps = JsonSerializer.SerializeToUtf8Bytes(r, JsonRelais.Options);
                    aGarder = System.Text.Encoding.UTF8.GetString(corps);
                    journal.LogInformation("Relève {Numero} : {Elements} éléments, {Accuses} accusés", numero, r.Elements.Count, releve.Accuses.Count);
                }
                else
                {
                    var resultats = new List<ResultatEvenementV1>();
                    foreach (var e in lot!.Evenements) resultats.Add(await TraiterEvenementAsync(e, maintenant, ct));
                    var r = new ReponseEvenementsV1(SignatureRelais.Format, resultats);
                    corps = JsonSerializer.SerializeToUtf8Bytes(r, JsonRelais.Options);
                    // On ne garde pas les données d'activation (prénom, 4 derniers chiffres) : un renvoi du même lot rend les statuts seulement
                    aGarder = JsonSerializer.Serialize(r with { Resultats = resultats.Select(x => x with { Donnees = null }).ToList() }, JsonRelais.Options);
                    journal.LogInformation("Événements {Numero} : {Evenements} traités, {Refuses} refusés", numero, resultats.Count, resultats.Count(x => x.Statut == "refuse"));
                }
                await dep.EnregistrerNumeroAsync(tx, canal, numero, empreinte, aGarder, maintenant, ct);
                return new ReponseRelais(200, "ok", corps);
            }, ct);
        }
        finally
        {
            verrou.Release();
        }
    }

    // ===== Relève ================================================================================================================

    private async Task<ReponseReleveV1> ReleverAsync(Tx tx, DemandeReleveV1 d, DateTimeOffset maintenant, CancellationToken ct)
    {
        await dep.AccuserAsync(tx, d.Accuses.Distinct().ToList(), maintenant, ct);
        var limite = Math.Clamp(d.Limite, 1, options.Relais.ElementsParReleveMax);
        var lignes = await dep.SortantsAsync(limite, ct, tx);
        await dep.MarquerRemisAsync(tx, lignes.Select(l => l.Id).ToList(), maintenant, ct);
        var elements = new List<ElementReleveV1>();
        foreach (var l in lignes)
        {
            var e = JsonSerializer.Deserialize<ElementReleveV1>(l.Contenu, JsonRelais.Options) ?? throw new InvalidOperationException("Élément de relève illisible.");
            elements.Add(e with { Id = l.Id });
        }
        var reste = lignes.Count > 0 && await dep.ResteSortantsAsync(lignes[^1].Id, ct, tx);
        return new ReponseReleveV1(SignatureRelais.Format, elements, reste);
    }

    // ===== Événements ============================================================================================================

    private static ResultatEvenementV1 Ok(EvenementRelaisV1 e, string? code = null, DonneesActivationV1? donnees = null) => new(e.Id, "ok", code, donnees);

    private static ResultatEvenementV1 Refuse(EvenementRelaisV1 e, string code) => new(e.Id, "refuse", code, null);

    private static ResultatEvenementV1 Depuis<T>(EvenementRelaisV1 e, Resultat<T> r) => r.Succes ? Ok(e) : Refuse(e, r.Erreur!.Code);

    private async Task<ResultatEvenementV1> TraiterEvenementAsync(EvenementRelaisV1 e, DateTimeOffset maintenant, CancellationToken ct)
    {
        // La lecture du résumé d'activation n'a aucun effet de bord : jamais mémorisée (le comptoir peut la redemander)
        if (e is not EvenementActivationResumeV1 && await dep.EvenementTraiteAsync(e.Id, ct) is { } vu)
            return new ResultatEvenementV1(e.Id, vu.Statut, vu.Code, null);
        var resultat = await AppliquerAsync(e, maintenant, ct);
        if (e is not EvenementActivationResumeV1) await dep.MarquerEvenementTraiteAsync(e.Id, resultat.Statut, resultat.Code, maintenant, ct);
        return resultat;
    }

    private async Task<ResultatEvenementV1> AppliquerAsync(EvenementRelaisV1 e, DateTimeOffset maintenant, CancellationToken ct)
    {
        switch (e)
        {
            case EvenementOfficinesV1 o: return await OfficinesAsync(o, maintenant, ct);
            case EvenementLimitesV1 l: return await LimitesAsync(l, maintenant, ct);
            case EvenementInterrupteurV1 i:
                // Interrupteur de l'éditeur (script 006) : fermé, nouveaux comptes et nouveaux envois refusés
                await depot.TransactionAsync(async tx => { await depot.SauverInterrupteurAsync(tx, i.EnvoisOuverts, maintenant, ct); return 0; }, ct);
                journal.LogInformation("Interrupteur de l'éditeur reçu : envois {Etat}", i.EnvoisOuverts ? "ouverts" : "fermés");
                return Ok(e);
            case EvenementDossierV1 d: return await DossierAsync(d, maintenant, ct);
            case EvenementRefusV1 r:
                if (!Pseudonyme().IsMatch(r.Pseudonyme ?? "")) return Refuse(e, "pseudonyme_invalide");
                return Depuis(e, await sanctions.EnregistrerRefusAsync(r.Pseudonyme!, r.Motif, r.SurvenuLe, ct));
            case EvenementSuspensionV1 s:
                return Pseudonyme().IsMatch(s.Pseudonyme ?? "") ? Depuis(e, await sanctions.SuspendreAsync(s.Pseudonyme!, ct)) : Refuse(e, "pseudonyme_invalide");
            case EvenementSignalementConfirmeV1 c:
                return Pseudonyme().IsMatch(c.Pseudonyme ?? "") ? Depuis(e, await sanctions.ConfirmerSignalementAsync(c.Pseudonyme!, ct)) : Refuse(e, "pseudonyme_invalide");
            case EvenementRetablissementV1 t:
                return Pseudonyme().IsMatch(t.Pseudonyme ?? "") ? Depuis(e, await sanctions.RetablirAsync(t.Pseudonyme!, ct)) : Refuse(e, "pseudonyme_invalide");
            case EvenementAppareilRevoqueV1 a:
                return Pseudonyme().IsMatch(a.Pseudonyme ?? "") ? Depuis(e, await comptes.RevoquerAppareilAsync(a.Pseudonyme!, ct)) : Refuse(e, "pseudonyme_invalide");
            case EvenementActivationResumeV1 ar:
                {
                    var r = await comptes.ResumeActivationAsync(ar.Code, ct);
                    return r.Succes ? Ok(e, null, new DonneesActivationV1(r.Valeur!.Pseudonyme, r.Valeur.Prenom, r.Valeur.QuatreDerniers, r.Valeur.Langue)) : Refuse(e, r.Erreur!.Code);
                }
            case EvenementActivationConfirmerV1 ac:
                {
                    var r = await comptes.ActiverAsync(ac.Code, ac.OfficineRef, ct);
                    return r.Succes ? Ok(e, null, new DonneesActivationV1(r.Valeur!, null, null, null)) : Refuse(e, r.Erreur!.Code);
                }
            case EvenementNonRetireeV1 nr:
                return Pseudonyme().IsMatch(nr.Pseudonyme ?? "") ? Depuis(e, await sanctions.EnregistrerNonRetireeAsync(nr.Pseudonyme!, nr.Suite, nr.Restants, nr.Fin, ct)) : Refuse(e, "pseudonyme_invalide");
            case EvenementEffacementV1 ef: return await EffacementAsync(ef, maintenant, ct);
            case EvenementRecoursReponseV1 rr:
                {
                    if (string.IsNullOrWhiteSpace(rr.Texte) || rr.Texte.Length > 1000) return Refuse(e, "parametres");
                    return await dep.RepondreRecoursAsync(rr.RecoursId, rr.Accepte, rr.Texte.Trim(), maintenant, ct) switch
                    {
                        "ok" => Ok(e),
                        "deja_repondu" => Refuse(e, "deja_repondu"),
                        _ => Refuse(e, "recours_inconnu"),
                    };
                }
            case EvenementLienDemandeV1 ld:
                {
                    // Lien de première demande (version légère, 1f) : empreintes du jeton et du code seulement ; le statut seul est mémorisé
                    var r = await demandes.RecevoirLienAsync(ld, maintenant, ct);
                    return r == "ok" ? Ok(e) : Refuse(e, r);
                }
            case EvenementLienAnnuleV1 la:
                {
                    var r = await demandes.AnnulerLienAsync(la, maintenant, ct);
                    return r == "ok" ? Ok(e) : Refuse(e, r);
                }
            default: return Refuse(e, "type_inconnu");
        }
    }

    /// <summary>Limites d'envoi réglées par l'éditeur (script central 098) : bornes contrôlées, une seule ligne gardée ; appliquées aux nouveaux envois.</summary>
    private async Task<ResultatEvenementV1> LimitesAsync(EvenementLimitesV1 e, DateTimeOffset maintenant, CancellationToken ct)
    {
        if (e.OrdonnancesActivesMax is < 1 or > 20 || e.OrdonnancesJourMax is < 1 or > 50) return Refuse(e, "limites_invalides");
        await depot.TransactionAsync(async tx => { await dep.SauverLimitesAsync(tx, e.OrdonnancesActivesMax, e.OrdonnancesJourMax, maintenant, ct); return 0; }, ct);
        return Ok(e);
    }

    private async Task<ResultatEvenementV1> OfficinesAsync(EvenementOfficinesV1 e, DateTimeOffset maintenant, CancellationToken ct)
    {
        if (e.Officines is null || e.Officines.Count > options.Relais.OfficinesMax) return Refuse(e, "officines_invalides");
        var lignes = new List<LigneOfficine>();
        foreach (var o in e.Officines)
        {
            if (o is null || !IdOfficine().IsMatch(o.Id ?? "") || !EnveloppeV1.CleOfficineValide(o.ClePublique, out var cleId)
                || !Borne(o.Nom, 1, 120) || !Borne(o.Adresse, 1, 200) || !Borne(o.CommuneNom, 1, 80) || !BorneOuNull(o.CommuneNomAr, 80) || o.CommuneId <= 0
                || o.WilayaCode is null || !Regex.IsMatch(o.WilayaCode, "^[0-9]{2}$") || !Borne(o.WilayaNom, 1, 60) || !BorneOuNull(o.WilayaNomAr, 60))
                return Refuse(e, "officines_invalides");
            lignes.Add(new LigneOfficine(o.Id!, o.Nom, o.Adresse, o.CommuneId, o.CommuneNom, o.CommuneNomAr, o.WilayaCode, o.WilayaNom, o.WilayaNomAr, o.ClePublique, cleId, true));
        }
        if (lignes.Select(l => l.Id).Distinct().Count() != lignes.Count) return Refuse(e, "officines_invalides");
        await depot.TransactionAsync(async tx => { await dep.RemplacerOfficinesAsync(tx, lignes, maintenant, ct); return 0; }, ct);
        return Ok(e);
    }

    private static bool Borne(string? s, int min, int max) => s is not null && s.Length >= min && s.Length <= max && !s.Any(char.IsControl);

    private static bool BorneOuNull(string? s, int max) => s is null || Borne(s, 1, max);

    private static string? ControlerVue(DossierVueV1? v)
    {
        if (v is null || v.OrdonnanceId == Guid.Empty || v.Version < 1 || !EtatsDossierV1.Tous.Contains(v.Etat ?? "")) return "vue_invalide";
        if (v.ChoixCourant is < 1 or > 3 || (v.Motif is not null && !MotifsRelais.Tous.Contains(v.Motif) && v.Motif != MotifsRelais.NonRetiree)) return "vue_invalide";
        if (v.Reservations is null || v.Manquants is null || v.Reservations.Count > 3 || v.Manquants.Count > 50) return "vue_invalide";
        foreach (var r in v.Reservations)
        {
            if (r is null || !IdOfficine().IsMatch(r.OfficineId ?? "") || r.Rang is < 1 or > 2 || r.Code is null || (r.Code.Length > 0 && !CodeReservation().IsMatch(r.Code)) || r.Lignes is null || r.Lignes.Count is < 1 or > 50) return "vue_invalide";
            if (r.Lignes.Any(l => l is null || !Borne(l.Nom, 1, 200) || l.Quantite is < 1 or > 999)) return "vue_invalide";
        }
        if (v.Manquants.Any(m => m is null || !Borne(m.Nom, 1, 200) || m.Quantite is < 1 or > 999 || m.Statut is not ("a_voir_comptoir" or "manquant_partout"))) return "vue_invalide";
        if (v.Proposition is { } p && (!IdOfficine().IsMatch(p.OfficineId ?? "") || p.Origine is not ("pharmacien" or "choix_patient" or "cascade"))) return "vue_invalide";
        return null;
    }

    private async Task<ResultatEvenementV1> DossierAsync(EvenementDossierV1 e, DateTimeOffset maintenant, CancellationToken ct)
    {
        if (ControlerVue(e.Vue) is { } invalide) return Refuse(e, invalide);
        var v = e.Vue;
        return await depot.TransactionAsync(async tx =>
        {
            var o = await dep.OrdonnanceAsync(v.OrdonnanceId, ct, tx, verrou: true);
            if (o is null || o.Statut == "en_envoi") return Refuse(e, "ordonnance_inconnue");
            // Le code d'une réservation n'est remis qu'une fois par le central (il ne le garde qu'en HMAC) : un code vide veut dire « inchangé », repris de
            // la vue déjà connue (même officine, même rang) ; sans code connu, la vue est refusée plutôt qu'affichée sans code.
            if (v.Reservations.Any(r => r.Code.Length == 0))
            {
                var connues = Contenu(await dep.VueAsync(v.OrdonnanceId, ct, tx, verrou: true)).Reservations;
                var completees = new List<ReservationVueV1>();
                foreach (var r in v.Reservations)
                {
                    var code = r.Code.Length > 0 ? r.Code : connues.FirstOrDefault(c => c.OfficineId == r.OfficineId && c.Rang == r.Rang)?.Code;
                    if (string.IsNullOrEmpty(code)) return Refuse(e, "code_manquant");
                    completees.Add(r with { Code = code });
                }
                v = v with { Reservations = completees };
            }
            var json = JsonSerializer.Serialize(new ContenuVue(v.Reservations, v.Manquants, v.Proposition), JsonRelais.Options);
            if (!await dep.AppliquerVueAsync(tx, v, json, maintenant, ct)) return Ok(e, "version_ancienne");
            // Dossier terminé : plus aucune enveloppe ne doit rester ici (minimisation)
            if (EtatsDossierV1.Termine(v.Etat))
            {
                await Carnet.NoterAsync(tx, Carnet.Origines.Relais, Carnet.Motifs.DossierTermine, ct);
                await dep.EffacerEnveloppesAsync(tx, v.OrdonnanceId, maintenant, ct);
            }
            return Ok(e);
        }, ct);
    }

    private static ContenuVue Contenu(LigneVue? vue)
    {
        var c = vue is null ? null : JsonSerializer.Deserialize<ContenuVue>(vue.Contenu, JsonRelais.OptionsVueEnregistree);
        return new ContenuVue(c?.Reservations ?? [], c?.Manquants ?? [], c?.Proposition);
    }

    private async Task<ResultatEvenementV1> EffacementAsync(EvenementEffacementV1 e, DateTimeOffset maintenant, CancellationToken ct)
    {
        if (!MotifTechnique().IsMatch(e.Motif ?? "")) return Refuse(e, "parametres");
        var resultat = await depot.TransactionAsync(async tx =>
        {
            var o = await dep.OrdonnanceAsync(e.OrdonnanceId, ct, tx, verrou: true);
            if (o is null) return Refuse(e, "ordonnance_inconnue");
            await Carnet.NoterAsync(tx, Carnet.Origines.Relais, Carnet.Motifs.OrdreEffacement, ct);
            await dep.EffacerEnveloppesAsync(tx, e.OrdonnanceId, maintenant, ct);
            return Ok(e);
        }, ct);
        if (resultat.Statut == "ok") journal.LogInformation("Ordre d'effacement appliqué ({Motif})", e.Motif);
        return resultat;
    }
}
