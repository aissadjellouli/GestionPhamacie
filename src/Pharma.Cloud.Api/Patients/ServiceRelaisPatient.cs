using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using Pharma.Shared.Patient;

namespace Pharma.Cloud.Api.Patients;

/// <summary>Bilan d'un passage du relais (nombres seulement : aucune donnée de santé ni téléphone).</summary>
public sealed record BilanRelaisPatient(int Releves, int Evenements, int Refuses, bool Annuaire);

/// <summary>
/// Relais du central vers le service patient « Tracodex Qarib » (lot C5, contrat <c>Pharma.Shared/Patient/RelaisPatientV1.cs</c>) :
///  - relève (toutes les 2 s) des dépôts des patients : ordonnances (enveloppes chiffrées téléchargées, vérifiées par leur empreinte, remises à
///    <c>cloud_patient_ordonnance_recevoir</c>), annulations, réponses aux propositions, ajouts d'officine, recours, comptes supprimés ; un élément n'est
///    accusé (et effacé du service) qu'après avoir été rangé en base ;
///  - événements du central (file <c>patient_relais_file</c>) : états des dossiers (vue sans code, codes remis UNE fois), refus, suspensions, rétablissements,
///    effacements, confirmation d'activation, réponses aux recours ; un message n'est accusé qu'après le résultat « ok » ou « refuse » du service ;
///  - annuaire des officines adhérentes (changement ou battement).
/// Le central ne voit jamais la photo (enveloppe chiffrée pour l'officine) ni le téléphone. Aucun pseudonyme, prénom, produit, code ni jeton dans les journaux.
/// </summary>
public sealed partial class ServiceRelaisPatient(OptionsRelaisPatient options, IDepotRelaisPatient depot, IClientRelaisPatient client, TimeProvider temps,
    ILogger<ServiceRelaisPatient> journal)
{
    private readonly SemaphoreSlim passage = new(1, 1);
    private readonly List<long> accuses = [];
    private readonly ConcurrentDictionary<long, (string Code, DateTimeOffset Le)> activations = new();
    private string? empreinteAnnuaire;
    private (int, int)? limitesEnvoyees;   // dernières limites d'envoi acceptées par le service patient (script 098)
    private DateTimeOffset limitesEnvoyeesLe = DateTimeOffset.MinValue;
    private bool? interrupteurEnvoye;   // dernier état de l'interrupteur accepté par le service patient (2026-12-08)
    private DateTimeOffset interrupteurEnvoyeLe = DateTimeOffset.MinValue;
    private DateTimeOffset annuaireEnvoyeLe = DateTimeOffset.MinValue, prochainControleAnnuaire = DateTimeOffset.MinValue;

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex PseudonymeService();

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256Hex();

    /// <summary>Identifiant d'événement déterministe pour un message de la file (un renvoi après panne porte le même identifiant : le service ne le rejoue pas).</summary>
    public static Guid GuidDepuis(long id, char genre)
    {
        var o = new byte[16];
        BitConverter.TryWriteBytes(o.AsSpan(0, 8), id);
        o[8] = (byte)genre;
        "qarib-5"u8.CopyTo(o.AsSpan(9));
        return new Guid(o);
    }

    // ================================================================================================================
    // Passage complet
    // ================================================================================================================

    /// <summary>Un passage : relève, événements, annuaire. Un seul passage à la fois (le moteur, ou une activation demandée par un poste).</summary>
    public async Task<BilanRelaisPatient> PasserAsync(CancellationToken ct)
    {
        await passage.WaitAsync(ct);
        try
        {
            var releves = await ReleverAsync(ct);
            var (evenements, refuses) = await PousserAsync(ct);
            var annuaire = await AnnuaireSiBesoinAsync(false, ct);
            await LimitesSiBesoinAsync(ct);
            await InterrupteurSiBesoinAsync(ct);
            return new BilanRelaisPatient(releves, evenements, refuses, annuaire);
        }
        finally
        {
            passage.Release();
        }
    }

    /// <summary>Envoie tout de suite les messages en attente (confirmation d'une activation demandée au comptoir) ; attend au plus <paramref name="attente"/> un passage en cours.</summary>
    public async Task<bool> PousserMaintenantAsync(TimeSpan attente, CancellationToken ct)
    {
        if (!await passage.WaitAsync(attente, ct)) return false;
        try
        {
            await PousserAsync(ct);
            return true;
        }
        finally
        {
            passage.Release();
        }
    }

    // ================================================================================================================
    // Relève : service patient -> central
    // ================================================================================================================

    private async Task<int> ReleverAsync(CancellationToken ct)
    {
        var demande = new DemandeReleveV1(SignatureRelais.Format, accuses.ToList(), options.ElementsParAppel);
        var reponse = await client.ReleverAsync(demande, ct);
        accuses.Clear();   // le service a pris les accusés avec cet appel
        var traites = 0;
        foreach (var element in reponse.Elements)
        {
            ct.ThrowIfCancellationRequested();
            bool fini;
            try { fini = await TraiterElementAsync(element, ct); }
            catch (Exception e) when (e is NpgsqlException or RelaisPatientException or InvalidOperationException)
            {
                // Rien n'est accusé pour cet élément ni pour les suivants : le service les rend à la prochaine relève
                journal.LogWarning("Relais patient : élément {Type} non traité ({Erreur}), repris à la prochaine relève", ElementType(element), e is RelaisPatientException r ? r.Code : e.GetType().Name);
                break;
            }
            if (!fini) continue;
            accuses.Add(element.Id);
            traites++;
        }
        if (traites > 0) journal.LogInformation("Relais patient : {Elements} élément(s) relevé(s) et rangé(s)", traites);
        return traites;
    }

    private static string ElementType(ElementReleveV1 e) => e switch
    {
        ElementOrdonnanceV1 => "ordonnance",
        ElementAnnulationV1 => "annulation",
        ElementReponsePropositionV1 => "reponse_proposition",
        ElementAjoutOfficineV1 => "ajout_officine",
        ElementRecoursV1 => "recours",
        ElementCompteSupprimeV1 => "compte_supprime",
        ElementDemandeTracodexV1 => "demande_tracodex",
        ElementLienBloqueV1 => "lien_bloque",
        _ => "inconnu",
    };

    /// <summary>Vrai si l'élément est rangé (ou définitivement refusé) et peut être accusé ; faux s'il doit être repris plus tard.</summary>
    private async Task<bool> TraiterElementAsync(ElementReleveV1 element, CancellationToken ct)
    {
        switch (element)
        {
            case ElementOrdonnanceV1 o:
                return await OrdonnanceAsync(o, ct);
            case ElementAnnulationV1 a:
                if (!PseudonymeService().IsMatch(a.Pseudonyme ?? "") || await depot.DossierParRefAsync(a.Pseudonyme!, a.OrdonnanceId.ToString("D"), ct) is not { } dossierAnnule) return true;
                await depot.AnnulerAsync(a.Pseudonyme!, dossierAnnule, ct);
                return true;
            case ElementReponsePropositionV1 r:
                if (!PseudonymeService().IsMatch(r.Pseudonyme ?? "") || await depot.DossierParRefAsync(r.Pseudonyme!, r.OrdonnanceId.ToString("D"), ct) is not { } dossierProposition) return true;
                var accord = await depot.AccordPropositionAsync(r.Pseudonyme!, dossierProposition, r.Accepte, ct);
                if (accord != "ok") journal.LogInformation("Relais patient : réponse à une proposition non appliquée ({Statut})", accord);
                return true;
            case ElementAjoutOfficineV1 j:
                if (!PseudonymeService().IsMatch(j.Pseudonyme ?? "") || !Guid.TryParse(j.OfficineId, out var officine)
                    || await depot.DossierParRefAsync(j.Pseudonyme!, j.OrdonnanceId.ToString("D"), ct) is not { } dossierAjout) return true;
                var ajout = await depot.AjouterOfficineAsync(j.Pseudonyme!, dossierAjout, officine, ct);
                if (ajout != "ok") journal.LogInformation("Relais patient : ajout d'officine non appliqué ({Statut})", ajout);
                return true;
            case ElementRecoursV1 c:
                if (!PseudonymeService().IsMatch(c.Pseudonyme ?? "")) return true;
                var recours = await depot.DeposerRecoursAsync(c.RecoursId, c.Pseudonyme!, c.Decision, c.Texte, ct);
                if (recours is not ("ok" or "deja")) journal.LogInformation("Relais patient : recours non enregistré ({Statut})", recours);
                return true;
            case ElementCompteSupprimeV1 s:
                if (!PseudonymeService().IsMatch(s.Pseudonyme ?? "")) return true;
                var effaces = await depot.CompteSupprimeAsync(s.Pseudonyme!, ct);
                journal.LogInformation("Relais patient : compte supprimé, {Dossiers} dossier(s) effacé(s)", effaces);
                return true;
            case ElementDemandeTracodexV1 dt:
                return await DemandeAsync(dt, ct);
            case ElementLienBloqueV1 lb:
                var bloque = await depot.DemandeLienBloqueAsync(lb.LienId, ct);
                journal.LogInformation("Relais patient : lien de première demande bloqué après des codes faux ({Statut})", bloque);
                return true;
            default:
                return true;   // type inconnu de ce central : accusé pour ne pas bloquer la file
        }
    }

    private async Task<bool> OrdonnanceAsync(ElementOrdonnanceV1 o, CancellationToken ct)
    {
        // Service fermé (interrupteur de l'éditeur) : l'ordonnance reste chez le service patient, rien n'est téléchargé
        if (!await depot.ServiceOuvertAsync(ct)) return false;
        var choix = (o.Choix ?? []).OrderBy(c => c.Ordre).ToList();
        if (!PseudonymeService().IsMatch(o.Pseudonyme ?? "") || string.IsNullOrWhiteSpace(o.Prenom) || o.Langue is not ("fr" or "ar" or "en") || choix.Count is < 1 or > 3
            || choix.Select((c, i) => c.Ordre == i + 1).Contains(false) || choix.Any(c => !Guid.TryParse(c.OfficineId, out _) || c.Taille < 119 || c.Taille > options.EnveloppeMaxOctets
                || c.Morceaux < 1 || c.Morceaux > 64 || !Sha256Hex().IsMatch(c.Empreinte ?? "")))
            return await RefuserOrdonnanceAsync(o, "format", ct);

        var officines = new Guid[choix.Count];
        var cles = new string[choix.Count];
        var enveloppes = new byte[choix.Count][];
        for (var i = 0; i < choix.Count; i++)
        {
            var c = choix[i];
            using var flux = new MemoryStream(c.Taille);
            for (var n = 0; n < c.Morceaux; n++)
            {
                var morceau = await client.MorceauAsync(o.OrdonnanceId, c.Ordre, n, ct);
                if (morceau is null) return true;   // annulée ou effacée entre-temps : rien à ranger
                if (flux.Length + morceau.Length > c.Taille) return await RefuserOrdonnanceAsync(o, "taille", ct);
                flux.Write(morceau);
            }
            var contenu = flux.ToArray();
            if (contenu.Length != c.Taille || !string.Equals(Convert.ToHexStringLower(SHA256.HashData(contenu)), c.Empreinte, StringComparison.OrdinalIgnoreCase) || contenu[0] != 0x01)
                return await RefuserOrdonnanceAsync(o, "empreinte", ct);
            officines[i] = Guid.Parse(c.OfficineId);
            cles[i] = Convert.ToHexStringLower(contenu.AsSpan(1, 8));   // identifiant de la clé de l'officine, en clair dans l'en-tête de l'enveloppe
            enveloppes[i] = contenu;
        }
        Guid? origine = null;
        if (o.RenvoiDe is { } renvoi)
        {
            origine = await depot.DossierParRefAsync(o.Pseudonyme!, renvoi.ToString("D"), ct);
            if (origine is null) return await RefuserOrdonnanceAsync(o, "renvoi_refuse", ct);
        }
        var r = await depot.RecevoirAsync(o.OrdonnanceId.ToString("D"), o.Pseudonyme!, o.Prenom.Trim(), o.Langue, officines, cles, enveloppes, NumeroVersion(o.VersionAvertissement), origine, ct);
        if (r.Statut is "ok" or "deja_recu") return true;
        if (r.Statut == "ferme") return false;
        return await RefuserOrdonnanceAsync(o, r.Statut, ct);
    }

    /// <summary>
    /// Première demande de la version légère (sous-lot 1f) : pas d'interrupteur Qarib ici (verrou propre du service patient). La pièce est
    /// téléchargée morceau par morceau puis contrôlée (taille, empreinte, version et clé de l'enveloppe) ; elle reste CHIFFRÉE. Un refus de
    /// forme est accusé sans rien ranger (le demandeur ne voit rien : l'éditeur recrée un lien) ; une exception laisse l'élément pour la relève suivante.
    /// </summary>
    private async Task<bool> DemandeAsync(ElementDemandeTracodexV1 d, CancellationToken ct)
    {
        if (d.Formule is not ("legere" or "complete") || d.Champs is null || d.Taille < 119 || d.Taille > DemandeEnveloppeMaxOctets || d.Morceaux is < 1 or > 16
            || !Sha256Hex().IsMatch(d.Empreinte ?? "") || d.CleId is null || !CleIdHex().IsMatch(d.CleId) || string.IsNullOrWhiteSpace(d.VersionConsentement))
        {
            journal.LogInformation("Relais patient : première demande refusée (format)");
            return true;
        }
        using var flux = new MemoryStream(d.Taille);
        for (var n = 0; n < d.Morceaux; n++)
        {
            var morceau = await client.MorceauDemandeAsync(d.DemandeId, n, ct);
            if (morceau is null) return true;   // annulée ou effacée entre-temps : rien à ranger
            if (flux.Length + morceau.Length > d.Taille) { journal.LogInformation("Relais patient : première demande refusée (taille)"); return true; }
            flux.Write(morceau);
        }
        var contenu = flux.ToArray();
        if (contenu.Length != d.Taille || !string.Equals(Convert.ToHexStringLower(SHA256.HashData(contenu)), d.Empreinte, StringComparison.OrdinalIgnoreCase)
            || contenu[0] != 0x01 || Convert.ToHexStringLower(contenu.AsSpan(1, 8)) != d.CleId)
        {
            journal.LogInformation("Relais patient : première demande refusée (empreinte)");
            return true;
        }
        var champs = JsonSerializer.Serialize(d.Champs, JsonRelais.Options);
        var statut = await depot.DemandeRecevoirAsync(d.DemandeId, d.LienId, d.Formule, champs, d.VersionConsentement, d.CleId, contenu, d.Empreinte!.ToLowerInvariant(),
            d.RecueLe, ct);
        journal.LogInformation("Relais patient : première demande {Statut}", statut);
        return true;
    }

    /// <summary>Taille maximale de l'enveloppe de la pièce : 5 Mio de photo + 124 octets.</summary>
    public const int DemandeEnveloppeMaxOctets = 5 * 1024 * 1024 + 124;

    /// <summary>Entier d'une version de texte « 2026-12-04-1 » : le dernier nombre (au moins 1) ; le central ne garde que ce numéro avec le dossier.</summary>
    public static int NumeroVersion(string? version)
    {
        var dernier = version?.Split('-').LastOrDefault();
        return int.TryParse(dernier, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 ? n : 1;
    }

    /// <summary>Refus définitif d'une ordonnance (forme, empreinte, compte suspendu ou clos, officine inactive, renvoi refusé) : le patient la voit « annulée » ; faux si l'événement n'a pas pu partir (reprise).</summary>
    private async Task<bool> RefuserOrdonnanceAsync(ElementOrdonnanceV1 o, string raison, CancellationToken ct)
    {
        journal.LogInformation("Relais patient : ordonnance refusée ({Raison})", raison);
        var vue = new DossierVueV1(o.OrdonnanceId, o.Id, EtatsDossierV1.Annule, null, null, [], [], null);
        var evenement = new EvenementDossierV1(GuidDepuis(o.Id, 'O'), vue);
        var reponse = await client.EvenementsAsync(new LotEvenementsV1(SignatureRelais.Format, [evenement]), ct);
        return reponse.Resultats.Any(x => x.Id == evenement.Id);
    }

    // ================================================================================================================
    // Événements : central -> service patient
    // ================================================================================================================

    private sealed record Envoi(EvenementRelaisV1 Evenement, List<long> Lignes, long? Activation = null);

    private sealed record ReservationSql(Guid ReservationId, Guid OfficineId, int Rang, DateTimeOffset LimiteLe, List<LigneVueV1> Lignes);

    private sealed record VueSql(string Ref, string Etat, int? ChoixCourant, string? Motif, List<ReservationSql> Reservations, List<ManquantVueV1> Manquants, PropositionVueV1? Proposition);

    private async Task<(int Evenements, int Refuses)> PousserAsync(CancellationToken ct)
    {
        var lignes = await depot.ProchainsAsync(options.ElementsParAppel, ct);
        if (lignes.Count == 0) return (0, 0);
        var envois = new List<Envoi>();
        var sansEnvoi = new List<long>();

        // Les codes en clair ne sont remis qu'une fois : ils partent avec la vue du même dossier (même lot), jamais seuls
        var codes = new Dictionary<Guid, string>();
        var lignesCode = new Dictionary<Guid, List<long>>();
        var dernierDossier = new Dictionary<Guid, long>();
        var lignesDossier = new Dictionary<Guid, List<long>>();
        foreach (var l in lignes)
        {
            if (l.DossierId is not { } d) continue;
            if (l.Type == "code" && l.Charge.TryGetProperty("reservation", out var res) && Guid.TryParse(res.GetString(), out var reservation) && l.Charge.TryGetProperty("code", out var code)
                && code.GetString() is { Length: > 0 } texte)
            {
                codes[reservation] = texte;
                (lignesCode.TryGetValue(d, out var lc) ? lc : lignesCode[d] = []).Add(l.Id);
            }
            else if (l.Type == "dossier")
            {
                dernierDossier[d] = l.Id;
                (lignesDossier.TryGetValue(d, out var ld) ? ld : lignesDossier[d] = []).Add(l.Id);
            }
        }

        foreach (var l in lignes)
        {
            switch (l.Type)
            {
                case "code":
                    // Accusé avec la vue de son dossier. Une ligne « code » lisible dont la vue n'est pas dans ce lot attend le lot suivant (le code en clair ne revient pas) ;
                    // une ligne illisible ou sans dossier n'a rien à remettre.
                    if (l.DossierId is not { } dc || !lignesCode.TryGetValue(dc, out var lcc) || !lcc.Contains(l.Id)) sansEnvoi.Add(l.Id);
                    break;
                case "dossier":
                    if (l.DossierId is not { } d || dernierDossier[d] != l.Id) break;   // seule la dernière ligne d'un dossier produit un événement ; les autres l'accompagnent
                    var vueJson = await depot.VueAsync(d, ct);
                    var groupe = new List<long>(lignesDossier[d]);
                    if (lignesCode.TryGetValue(d, out var cl)) groupe.AddRange(cl);
                    if (vueJson is null) { sansEnvoi.AddRange(groupe); break; }
                    var vue = JsonSerializer.Deserialize<VueSql>(vueJson, JsonRelais.Options);
                    if (vue is null || !Guid.TryParse(vue.Ref, out var ordonnance)) { sansEnvoi.AddRange(groupe); break; }
                    var reservations = vue.Reservations.Select(r => new ReservationVueV1(r.OfficineId.ToString("D"), r.Rang, codes.GetValueOrDefault(r.ReservationId, ""), r.LimiteLe, r.Lignes)).ToList();
                    envois.Add(new Envoi(new EvenementDossierV1(GuidDepuis(l.Id, 'D'), new DossierVueV1(ordonnance, l.Id, vue.Etat, vue.ChoixCourant, vue.Motif, reservations, vue.Manquants, vue.Proposition)), groupe));
                    break;
                case "message":
                    if (Evenement(l) is { } refus) envois.Add(new Envoi(refus, [l.Id])); else sansEnvoi.Add(l.Id);
                    break;
                case "sanction":
                case "sanction_levee":
                    if (Evenement(l) is { } sanction) envois.Add(new Envoi(sanction, [l.Id])); else sansEnvoi.Add(l.Id);
                    break;
                case "effacement":
                    if (l.DossierId is { } de && await depot.VueAsync(de, ct) is { } vueEff && JsonSerializer.Deserialize<VueSql>(vueEff, JsonRelais.Options) is { } v && Guid.TryParse(v.Ref, out var ordEff))
                    {
                        var motif = l.Charge.TryGetProperty("motif", out var m) && m.GetString() is { } mt && MotifTechnique().IsMatch(mt) ? mt : "efface";
                        envois.Add(new Envoi(new EvenementEffacementV1(GuidDepuis(l.Id, 'E'), ordEff, motif), [l.Id]));
                    }
                    else sansEnvoi.Add(l.Id);
                    break;
                case "activation":
                    if (l.Charge.TryGetProperty("jeton", out var jeton) && jeton.GetString() is { Length: > 0 } code2 && l.Charge.TryGetProperty("activation", out var ac) && ac.TryGetInt64(out var idAct))
                    {
                        var officineRef = l.Charge.TryGetProperty("officine", out var of) ? of.GetString() : null;
                        envois.Add(new Envoi(new EvenementActivationConfirmerV1(GuidDepuis(l.Id, 'A'), code2, officineRef), [l.Id], idAct));
                    }
                    else sansEnvoi.Add(l.Id);   // jeton déjà vidé (accusé perdu) : rien à confirmer
                    break;
                case "demande_lien":
                    if (EvenementLien(l) is { } lien) envois.Add(new Envoi(lien, [l.Id])); else sansEnvoi.Add(l.Id);
                    break;
                case "demande_lien_annule":
                    if (l.Charge.TryGetProperty("lien", out var la) && Guid.TryParse(la.GetString(), out var lienAnnule))
                        envois.Add(new Envoi(new EvenementLienAnnuleV1(GuidDepuis(l.Id, 'X'), lienAnnule), [l.Id]));
                    else sansEnvoi.Add(l.Id);
                    break;
                case "recours":
                    if (l.Charge.TryGetProperty("recours", out var rc) && rc.TryGetInt64(out var idRecours) && await depot.RecoursReferenceAsync(idRecours, ct) is { } refRecours)
                    {
                        var accepte = l.Charge.TryGetProperty("decision", out var dec) && dec.GetString() == "accepte";
                        var reponse = l.Charge.TryGetProperty("reponse", out var rep) ? rep.GetString() : null;
                        if (string.IsNullOrWhiteSpace(reponse)) { sansEnvoi.Add(l.Id); break; }
                        envois.Add(new Envoi(new EvenementRecoursReponseV1(GuidDepuis(l.Id, 'P'), refRecours, accepte, reponse), [l.Id]));
                    }
                    else sansEnvoi.Add(l.Id);
                    break;
                default:
                    sansEnvoi.Add(l.Id);
                    break;
            }
        }

        var aAccuser = new List<long>(sansEnvoi);
        var refuses = 0;
        if (envois.Count > 0)
        {
            var reponse = await client.EvenementsAsync(new LotEvenementsV1(SignatureRelais.Format, envois.Select(e => e.Evenement).ToList()), ct);
            var resultats = reponse.Resultats.ToDictionary(r => r.Id, r => r);
            foreach (var e in envois)
            {
                if (!resultats.TryGetValue(e.Evenement.Id, out var r)) continue;   // non traité : repris au prochain passage
                aAccuser.AddRange(e.Lignes);
                if (r.Statut != "ok")
                {
                    refuses++;
                    journal.LogWarning("Relais patient : événement {Type} refusé par le service ({Code})", e.Evenement.GetType().Name, r.Code);
                }
                if (e.Activation is { } activation)
                {
                    var code = r.Statut == "ok" ? "ok" : r.Code ?? "refuse";
                    activations[activation] = (code, temps.GetUtcNow());
                    await depot.ResultatActivationAsync(activation, r.Statut == "ok" ? "actif" : code == "code_expire" ? "expire" : "refuse", ct);
                }
            }
        }
        if (aAccuser.Count > 0) await depot.AccuserAsync(aAccuser, ct);
        foreach (var vieux in activations.Where(a => temps.GetUtcNow() - a.Value.Le > TimeSpan.FromMinutes(10)).Select(a => a.Key).ToList()) activations.TryRemove(vieux, out _);
        if (envois.Count > 0) journal.LogInformation("Relais patient : {Evenements} événement(s) remis au service, {Refuses} refusé(s)", envois.Count, refuses);
        return (envois.Count, refuses);
    }

    [GeneratedRegex("^[a-z_]{1,40}$")]
    private static partial Regex MotifTechnique();

    [GeneratedRegex("^[0-9a-f]{16}$")]
    private static partial Regex CleIdHex();

    /// <summary>Lien de première demande (file « demande_lien ») : empreintes du jeton et du code, validité, indice, clé de l'éditeur ; null si la charge est illisible.</summary>
    internal static EvenementLienDemandeV1? EvenementLien(LigneRelais l)
    {
        string? Texte(string nom) => l.Charge.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (!Guid.TryParse(Texte("lien"), out var lien) || Texte("jetonEmpreinte") is not { } jeton || Texte("codeEmpreinte") is not { } code
            || !l.Charge.TryGetProperty("expireLe", out var e) || !e.TryGetDateTimeOffset(out var expire) || Texte("indice") is not { } indice
            || Texte("cleId") is not { } cle || Texte("clePublique") is not { } publique)
            return null;
        return new EvenementLienDemandeV1(GuidDepuis(l.Id, 'L'), lien, jeton, code, expire, indice, cle, publique);
    }

    /// <summary>Événement d'un message « message », « sanction » ou « sanction_levee » ; null s'il n'y a rien à dire au service (il compte lui-même rappel, avertissement et clôture).</summary>
    private static EvenementRelaisV1? Evenement(LigneRelais l)
    {
        if (l.Pseudonyme is null) return null;
        switch (l.Type)
        {
            case "message":
                if (!l.Charge.TryGetProperty("code", out var c) || c.GetString() is not { } code) return null;
                // Réservation non retirée (script central 096) : le central décide (rappel, suspension), le service affiche et garde la suspension
                if (code == "non_retiree") return EvenementNonRetiree(l);
                if (!code.StartsWith("refus_", StringComparison.Ordinal)) return null;
                var motif = code["refus_".Length..];
                return MotifsRelais.Tous.Contains(motif) ? new EvenementRefusV1(GuidDepuis(l.Id, 'R'), l.Pseudonyme, motif, l.CreeLe) : null;
            case "sanction":
                var type = l.Charge.TryGetProperty("type", out var t) ? t.GetString() : null;
                return type switch
                {
                    "suspension_signalement" => new EvenementSuspensionV1(GuidDepuis(l.Id, 'S'), l.Pseudonyme),
                    "blocage_signalement" => new EvenementSignalementConfirmeV1(GuidDepuis(l.Id, 'C'), l.Pseudonyme),
                    _ => null,   // « cloture » : le service ferme lui-même le compte au 5e refus compté en 30 jours (mêmes seuils)
                };
            case "sanction_levee":
                return new EvenementRetablissementV1(GuidDepuis(l.Id, 'T'), l.Pseudonyme);
            default:
                return null;
        }
    }

    private static EvenementRelaisV1? EvenementNonRetiree(LigneRelais l)
    {
        var suite = l.Charge.TryGetProperty("suite", out var s) ? s.GetString() : null;
        if (!SuitesNonRetireeV1.Toutes.Contains(suite ?? "") || !l.Charge.TryGetProperty("nombre", out var n) || !n.TryGetInt32(out var nombre) || nombre < 1
            || !l.Charge.TryGetProperty("restants", out var r) || !r.TryGetInt32(out var restants) || restants < 0) return null;
        DateTimeOffset? fin = l.Charge.TryGetProperty("fin", out var f) && f.ValueKind == JsonValueKind.String && f.TryGetDateTimeOffset(out var d) ? d : null;
        if (suite == SuitesNonRetireeV1.Suspension && fin is null) return null;
        return new EvenementNonRetireeV1(GuidDepuis(l.Id, 'N'), l.Pseudonyme!, suite!, nombre, restants, fin, l.CreeLe);
    }

    // ================================================================================================================
    // Activation au comptoir : lecture (prénom, 4 derniers chiffres) et résultat de la confirmation
    // ================================================================================================================

    /// <summary>Lecture d'un QR d'activation (événement « activation_resume », sans effet de bord) : statut « ok » ou code stable du service, prénom et 4 derniers chiffres. Le jeton n'est jamais journalisé.</summary>
    public async Task<(string Statut, string? Prenom, string? QuatreDerniers)> ActivationResumeAsync(string jeton, CancellationToken ct)
    {
        var evenement = new EvenementActivationResumeV1(Guid.NewGuid(), jeton);
        var reponse = await client.EvenementsAsync(new LotEvenementsV1(SignatureRelais.Format, [evenement]), ct);
        var r = reponse.Resultats.FirstOrDefault(x => x.Id == evenement.Id) ?? throw new RelaisPatientException(200, "reponse_incomplete");
        return r.Statut == "ok" ? ("ok", r.Donnees?.Prenom, r.Donnees?.QuatreDerniers) : (r.Code ?? "refuse", null, null);
    }

    /// <summary>Résultat de la confirmation demandée (« ok » ou code stable) ; null tant que le service n'a pas répondu.</summary>
    public string? ResultatActivation(long activation) => activations.TryGetValue(activation, out var r) ? r.Code : null;

    // ================================================================================================================
    // Limites d'envoi réglées par l'éditeur (script central 098, « go A B » du 2026-12-05)
    // ================================================================================================================

    /// <summary>Remet au service patient les limites d'envoi quand elles changent, et au plus tard au battement de l'annuaire.</summary>
    public async Task<bool> LimitesSiBesoinAsync(CancellationToken ct)
    {
        var maintenant = temps.GetUtcNow();
        var limites = await depot.LimitesAsync(ct);
        if (limitesEnvoyees == limites && maintenant - limitesEnvoyeesLe < TimeSpan.FromMinutes(options.AnnuaireBattementMinutes)) return false;
        var evenement = new EvenementLimitesV1(Guid.NewGuid(), limites.ActivesMax, limites.JourMax);
        var reponse = await client.EvenementsAsync(new LotEvenementsV1(SignatureRelais.Format, [evenement]), ct);
        if (reponse.Resultats.FirstOrDefault(x => x.Id == evenement.Id) is not { Statut: "ok" } r)
        {
            journal.LogWarning("Relais patient : limites d'envoi refusées par le service ({Code})", reponse.Resultats.FirstOrDefault(x => x.Id == evenement.Id)?.Code ?? "sans_reponse");
            return false;
        }
        if (limitesEnvoyees != limites) journal.LogInformation("Relais patient : limites d'envoi remises au service ({Actives} en cours, {Jour} par 24 h)", limites.ActivesMax, limites.JourMax);
        (limitesEnvoyees, limitesEnvoyeesLe) = (limites, maintenant);
        return true;
    }

    // ================================================================================================================
    // Interrupteur de l'éditeur (« go fermeture qarib », 2026-12-08)
    // ================================================================================================================

    /// <summary>
    /// Remet au service patient l'état de l'interrupteur quand il change (au passage suivant, quelques secondes) et au plus tard au battement de
    /// l'annuaire : coupé, l'application n'accepte plus de nouveau compte ni de nouvel envoi.
    /// </summary>
    public async Task<bool> InterrupteurSiBesoinAsync(CancellationToken ct)
    {
        var maintenant = temps.GetUtcNow();
        var ouvert = await depot.ServiceOuvertAsync(ct);
        if (interrupteurEnvoye == ouvert && maintenant - interrupteurEnvoyeLe < TimeSpan.FromMinutes(options.AnnuaireBattementMinutes)) return false;
        var evenement = new EvenementInterrupteurV1(Guid.NewGuid(), ouvert);
        var reponse = await client.EvenementsAsync(new LotEvenementsV1(SignatureRelais.Format, [evenement]), ct);
        if (reponse.Resultats.FirstOrDefault(x => x.Id == evenement.Id) is not { Statut: "ok" })
        {
            journal.LogWarning("Relais patient : état de l'interrupteur refusé par le service ({Code})", reponse.Resultats.FirstOrDefault(x => x.Id == evenement.Id)?.Code ?? "sans_reponse");
            return false;
        }
        if (interrupteurEnvoye != ouvert) journal.LogInformation("Relais patient : envois des patients {Etat} au service", ouvert ? "ouverts" : "fermés");
        (interrupteurEnvoye, interrupteurEnvoyeLe) = (ouvert, maintenant);
        return true;
    }

    // ================================================================================================================
    // Annuaire des officines adhérentes
    // ================================================================================================================

    /// <summary>Envoie l'annuaire complet s'il a changé, ou au plus tous les <c>AnnuaireBattementMinutes</c> ; contrôle au plus tous les <c>AnnuaireCycleMinutes</c> (ou tout de suite avec <paramref name="force"/>).</summary>
    public async Task<bool> AnnuaireSiBesoinAsync(bool force, CancellationToken ct)
    {
        var maintenant = temps.GetUtcNow();
        if (!force && maintenant < prochainControleAnnuaire) return false;
        prochainControleAnnuaire = maintenant.AddMinutes(options.AnnuaireCycleMinutes);
        var toutes = await depot.AnnuaireAsync(ct);
        var valides = toutes.Where(AnnuaireValide).ToList();
        if (valides.Count < toutes.Count) journal.LogWarning("Relais patient : {Ecartees} officine(s) écartée(s) de l'annuaire (champ invalide)", toutes.Count - valides.Count);
        var empreinte = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(valides, JsonRelais.Options)));
        if (!force && empreinte == empreinteAnnuaire && maintenant - annuaireEnvoyeLe < TimeSpan.FromMinutes(options.AnnuaireBattementMinutes)) return false;
        var evenement = new EvenementOfficinesV1(Guid.NewGuid(), valides);
        var reponse = await client.EvenementsAsync(new LotEvenementsV1(SignatureRelais.Format, [evenement]), ct);
        var r = reponse.Resultats.FirstOrDefault(x => x.Id == evenement.Id);
        if (r is not { Statut: "ok" })
        {
            journal.LogError("Relais patient : annuaire des officines refusé par le service ({Code})", r?.Code ?? "sans_reponse");
            return false;
        }
        empreinteAnnuaire = empreinte;
        annuaireEnvoyeLe = maintenant;
        journal.LogInformation("Relais patient : annuaire de {Officines} officine(s) adhérente(s) remis au service", valides.Count);
        return true;
    }

    private static bool AnnuaireValide(OfficineAdherenteV1 o) =>
        !string.IsNullOrWhiteSpace(o.Nom) && o.Nom.Length <= 120 && !string.IsNullOrWhiteSpace(o.Adresse) && o.Adresse.Length <= 200 && !string.IsNullOrWhiteSpace(o.CommuneNom) && o.CommuneNom.Length <= 80
        && (o.CommuneNomAr is null || o.CommuneNomAr.Length <= 80) && o.CommuneId > 0 && o.WilayaCode.Length == 2 && o.WilayaNom.Length is >= 1 and <= 60 && (o.WilayaNomAr is null || o.WilayaNomAr.Length <= 60)
        && o.ClePublique.Length == 87 && !(o.Nom + o.Adresse + o.CommuneNom + o.WilayaNom).Any(char.IsControl);
}
