using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Http.Json;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Synchronisation;
using Pharma.Shared;

namespace Pharma.Api.Synchronisation;

/// <summary>
/// Client du serveur central (lot S2) : HTTPS (TLS 1.2 minimum) avec le certificat client de ce serveur, autorité du serveur central
/// épinglée, jeton court (10 min) redemandé avant expiration. Initié par l'officine seulement (aucun port entrant). Aucune donnée
/// personnelle dans les messages d'erreur rendus (codes et motifs du serveur central).
/// </summary>
public sealed partial class ClientServeurCentralHttp(ICertificatSync certificats, ILogger<ClientServeurCentralHttp> logger) : IClientServeurCentral, IClientChargementCentral,
    Pharma.Application.Reseau.IClientReseau, IClientReferentiels, Pharma.Application.Reseau.IClientReseauZone, Pharma.Application.Reseau.IClientReseauStockGroupe, Pharma.Application.Gardes.IClientGardes, Pharma.Application.Reseau.IClientReseauPoste,
    Pharma.Application.Reseau.IClientReseauCascade, Pharma.Application.Vitrine.IClientVitrine
{
    private static readonly TimeSpan Delai = TimeSpan.FromSeconds(60);
    private readonly SemaphoreSlim verrou = new(1, 1);
    private string? jeton;
    private DateTimeOffset jetonExpire;
    private string? jetonCertificat;
    private (string Cle, HttpClient Http, X509Certificate2 Cert, X509Certificate2? Autorite)? cache;
    private readonly RetraitDiffere<LiberationClient> retires = new(RetraitDiffere<LiberationClient>.DelaiParDefaut);

    /// <summary>Ancien client HTTP et ses certificats, libérés ensemble.</summary>
    private sealed class LiberationClient(HttpClient http, X509Certificate2 cert, X509Certificate2? autorite) : IDisposable
    {
        public void Dispose() { http.Dispose(); cert.Dispose(); autorite?.Dispose(); }
    }

    public async Task<ReponseActivationSync> ActiverAsync(string adresse, string code, string demandePem, Guid officine, CancellationToken ct = default)
    {
        if (CodeActivationSync.Lire(code) is not { } lu) throw new ServeurCentralException("code d'activation mal formé (vérifiez la saisie, point compris)");
        using var autorite = await AutoriteEpingleeAsync(adresse, lu.Epinglage, ct);
        using var http = Client(adresse, null, autorite, null);
        using var rep = await http.PostAsJsonAsync("api/v1/activation", new DemandeActivationDto(code, demandePem, officine), ct);
        var r = await LireAsync<ReponseActivationDto>(rep, ct);
        return new ReponseActivationSync(r.OfficineId, r.Serveur, r.CertificatPem, r.AutoritePem, r.Echeance.UtcDateTime, lu.Epinglage,
            r.FicheLegere is { } f ? new FicheLegereSync(f.Nom, f.Adresse, f.Telephone) : null);
    }

    /// <summary>
    /// Autorité du serveur central avant activation : lue sur sa route publique, sur une connexion qui ne transporte RIEN de secret, puis
    /// acceptée seulement si elle correspond à l'épinglage du code et signe le certificat vu pendant cette poignée de main
    /// (<see cref="EpinglageServeur.AutoriteDuCode"/>). Le code part ensuite sur une connexion épinglée à cette autorité.
    /// </summary>
    private static async Task<X509Certificate2> AutoriteEpingleeAsync(string adresse, string epinglage, CancellationToken ct)
    {
        X509Certificate2? vu = null;
        var erreursVues = SslPolicyErrors.None;
        var gestionnaire = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(20),
            SslOptions =
            {
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                // Certificat seulement noté ici : il est jugé avec l'autorité lue, avant tout envoi du code
                RemoteCertificateValidationCallback = (_, c, _, erreurs) =>
                {
                    if (c is not null && vu is null) { vu = X509CertificateLoader.LoadCertificate(c.GetRawCertData()); erreursVues = erreurs; }
                    return c is not null;
                }
            }
        };
        using var http = new HttpClient(gestionnaire, disposeHandler: true) { BaseAddress = new Uri(adresse.TrimEnd('/') + "/"), Timeout = Delai, MaxResponseContentBufferSize = 64 * 1024 };
        try
        {
            string pem;
            using (var rep = await http.GetAsync("api/v1/autorite", ct))
            {
                if (!rep.IsSuccessStatusCode) throw new ServeurCentralException($"serveur central : {(int)rep.StatusCode} autorité non publiée (serveur central à mettre à jour ?)", (int)rep.StatusCode);
                pem = await rep.Content.ReadAsStringAsync(ct);
            }
            return EpinglageServeur.AutoriteDuCode(pem, epinglage, vu, erreursVues)
                ?? throw new ServeurCentralException("le serveur central ne présente pas l'autorité du code d'activation : activation abandonnée (adresse ou code à vérifier)");
        }
        finally { vu?.Dispose(); }
    }

    public async Task<AccuseLotSync> DeposerAsync(string adresse, byte[] lot, long versionDescendante, CancellationToken ct = default)
    {
        var (http, cert) = await ClientCertifieAsync(adresse, ct);
        var j = await JetonAsync(http, cert, ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, "api/v1/lots") { Content = new ByteArrayContent(lot) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", j);
        req.Headers.Add(ChangementsDescendantsDto.EnTeteVersion, versionDescendante.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var rep = await http.SendAsync(req, ct);
        // Trou ou lot déjà reçu avec un autre contenu : accusé JSON portant le dernier lot reçu (retour en arrière détecté par EnvoiLots)
        if (await AccuseConflitLot.LireAsync(rep, ct) is { } a)
            return new AccuseLotSync(a.Epoque, a.Numero, a.Statut, a.DernierRecu, Descendants(a.Descendants));
        if (rep.StatusCode == System.Net.HttpStatusCode.Unauthorized) await OublierJetonAsync(ct);
        var acc = await LireAsync<AccuseLotDto>(rep, ct);
        return new AccuseLotSync(acc.Epoque, acc.Numero, acc.Statut, acc.DernierRecu, Descendants(acc.Descendants));
    }

    public async Task<ReponseActivationSync> RenouvelerAsync(string adresse, string demandePem, CancellationToken ct = default)
    {
        var (http, cert) = await ClientCertifieAsync(adresse, ct);
        var j = await JetonAsync(http, cert, ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, "api/v1/certificat/renouveler") { Content = JsonContent.Create(new DemandeRenouvellementDto(demandePem)) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", j);
        using var rep = await http.SendAsync(req, ct);
        var r = await LireAsync<ReponseActivationDto>(rep, ct);
        await OublierJetonAsync(ct); // nouveau certificat : nouveau jeton (et nouveau client au prochain appel)
        logger.LogInformation("Certificat de synchronisation renouvelé jusqu'au {Echeance:yyyy-MM-dd}", r.Echeance);
        return new ReponseActivationSync(r.OfficineId, r.Serveur, r.CertificatPem, r.AutoritePem, r.Echeance.UtcDateTime, null);
    }

    /// <summary>Échange léger de la voie descendante (chaque passage, même sans lot à envoyer).</summary>
    public async Task<DescendantsRecus> EchangerAsync(string adresse, long versionAppliquee, CancellationToken ct = default) =>
        Descendants(await PosterAsync<EchangeDescendantDto, ChangementsDescendantsDto>(adresse, "api/v1/echange", new EchangeDescendantDto(versionAppliquee), ct));

    /// <summary>Plafonds de la voie descendante, communs avec le serveur central : réponse (toutes routes), éléments, taille d'un élément.</summary>
    public const int MaxReponse = ChangementsDescendantsDto.MaxReponse, MaxElements = ChangementsDescendantsDto.MaxElements,
        MaxDonnees = ChangementsDescendantsDto.MaxDonnees;

    /// <summary>
    /// Contrat desc-v1 seulement ; au-delà de MaxElements, seuls les premiers par version sont gardés (les suivants reviennent au
    /// passage suivant, la version acquittée ne dépassant pas le dernier gardé). Un élément trop gros, sans table ni clé ou dont les
    /// données ne sont pas un objet JSON est ÉCARTÉ (journalisé sans données, compté dans Ecartes et signalé dans la note du passage) :
    /// il ne redeviendra pas valable, il n'est donc pas redonné.
    /// </summary>
    public DescendantsRecus Descendants(ChangementsDescendantsDto? d)
    {
        // Date du serveur central (champ facultatif, 2026-11-27) : gardée même sans élément et quel que soit le contrat des éléments
        var aucun = DescendantsRecus.Aucun with { DateCentraleUtc = d?.DateCentrale?.UtcDateTime };
        if (d is null || d.Changements is null || d.Changements.Count == 0) return aucun;
        if (d.Contrat != ChangementsDescendantsDto.ContratV1)
        {
            logger.LogWarning("Synchronisation : contrat descendant {Contrat} non pris en charge, éléments ignorés", d.Contrat);
            return aucun;
        }
        var gardes = new List<ChangementDescendantSync>();
        var ecartes = 0;
        long ecarteeMax = 0;
        foreach (var c in d.Changements.Where(c => c is not null).OrderBy(c => c.Version).Take(MaxElements))
        {
            if (string.IsNullOrEmpty(c.Table) || string.IsNullOrEmpty(c.Cle) || c.DonneesJson is null || c.DonneesJson.Length > MaxDonnees || !ObjetJson(c.DonneesJson))
            {
                logger.LogWarning("Synchronisation : élément descendant {Table} version {Version} écarté (mal formé ou trop gros)", c.Table?.Length > 63 ? "?" : c.Table, c.Version);
                ecartes++;
                ecarteeMax = Math.Max(ecarteeMax, c.Version);
                continue;
            }
            gardes.Add(new ChangementDescendantSync(c.Table, c.Cle, c.Version, c.DonneesJson));
        }
        if (d.Changements.Count > MaxElements)
            logger.LogWarning("Synchronisation : {Nombre} éléments descendants reçus, {Max} gardés pour ce passage", d.Changements.Count, MaxElements);
        return new DescendantsRecus(gardes, d.VersionMax, ecartes, ecarteeMax, aucun.DateCentraleUtc);
    }

    private static bool ObjetJson(string json)
    {
        try { using var doc = System.Text.Json.JsonDocument.Parse(json); return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object; }
        catch (System.Text.Json.JsonException) { return false; }
    }
    // ---- Lot S6 : chargement complet ----
    public async Task<ReponseDebutChargementSync> DebuterAsync(string adresse, DebutChargementSync d, CancellationToken ct = default)
    {
        var r = await PosterAsync<DebutChargementDto, ReponseDebutChargementDto>(adresse, "api/v1/chargement/debut",
            new DebutChargementDto(d.Numero, d.Epoque, d.Repere, d.ReprendreApres, d.Motif, d.Tables), ct);
        if (r.LotsAbandonnes > 0)
            logger.LogWarning("Synchronisation : {Lots} lot(s) perdus par le serveur central remplacés par le chargement complet {Numero}", r.LotsAbandonnes, r.Numero);
        return new ReponseDebutChargementSync(r.Numero, r.DernierRecu, r.LotsAbandonnes);
    }

    public async Task<ReponseFinChargementSync> TerminerAsync(string adresse, int numero, IReadOnlyDictionary<string, long> lignes, CancellationToken ct = default)
    {
        var r = await PosterAsync<FinChargementDto, ReponseFinChargementDto>(adresse, "api/v1/chargement/fin", new FinChargementDto(numero, lignes), ct);
        return new ReponseFinChargementSync(r.Numero, r.Absentes, r.AbsentesParTable);
    }

    /// <summary>
    /// Lot S5.3 : fichier de référentiel (nomenclature). Lu en flux, hors du plafond des réponses JSON, et arrêté au-delà de
    /// <paramref name="octetsMax"/> octets (taille annoncée par l'ordre).
    /// </summary>
    public async Task<byte[]> TelechargerReferentielAsync(string adresse, long fichier, long octetsMax, CancellationToken ct = default)
    {
        var (http, cert) = await ClientCertifieAsync(adresse, ct);
        var j = await JetonAsync(http, cert, ct);
        using var req = new HttpRequestMessage(HttpMethod.Get, $"api/v1/referentiels/{fichier}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", j);
        using var rep = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (rep.StatusCode == System.Net.HttpStatusCode.Unauthorized) await OublierJetonAsync(ct);
        if (!rep.IsSuccessStatusCode) await LireAsync<object>(rep, ct); // lève ServeurCentralException avec le motif
        if (rep.Content.Headers.ContentLength is > 0 and var l && l > octetsMax)
            throw new ServeurCentralException("fichier plus gros que la taille annoncée par l'ordre");
        await using var flux = await rep.Content.ReadAsStreamAsync(ct);
        using var memoire = new MemoryStream();
        var tampon = new byte[81920];
        int lus;
        while ((lus = await flux.ReadAsync(tampon, ct)) > 0)
        {
            if (memoire.Length + lus > octetsMax) throw new ServeurCentralException("fichier plus gros que la taille annoncée par l'ordre");
            memoire.Write(tampon, 0, lus);
        }
        return memoire.ToArray();
    }

    // ---- Lot S6.2 : base revenue en arrière ----
    /// <summary>Dernier lot de l'époque reçu par le serveur central ; réponse pour une autre époque : null (pas de contrôle).</summary>
    public async Task<long?> DernierLotCentralAsync(string adresse, int epoque, CancellationToken ct = default)
    {
        var r = await LireGetAsync<EtatCentralDto>(adresse, $"api/v1/etat?epoque={epoque.ToString(System.Globalization.CultureInfo.InvariantCulture)}", ct);
        return r.Epoque == epoque && r.DernierRecu >= 0 ? r.DernierRecu : null;
    }

    /// <summary>Plus grande époque connue du serveur central pour cette officine (champ facultatif de /etat ; null : serveur central
    /// antérieur à cette correction).</summary>
    public async Task<int?> EpoqueMaxCentralAsync(string adresse, int epoque, CancellationToken ct = default)
    {
        var r = await LireGetAsync<EtatCentralDto>(adresse, $"api/v1/etat?epoque={epoque.ToString(System.Globalization.CultureInfo.InvariantCulture)}", ct);
        return r.EpoqueMax is >= 0 ? r.EpoqueMax : null;
    }

    /// <summary>Plus grand id reçu par table (aucune donnée de ligne) ; route absente : ServeurCentralException 404.</summary>
    public async Task<IReadOnlyDictionary<string, long>> MaximumsAsync(string adresse, CancellationToken ct = default) =>
        (await LireGetAsync<MaximumsCentralDto>(adresse, "api/v1/maximums", ct)).Tables ?? new Dictionary<string, long>();

    /// <summary>Lot S6.5.4 : déclaration du changement d'époque (POST /api/v1/epoque) ; route absente : ServeurCentralException 404.</summary>
    public async Task<ReponseDeclarationSync> DeclarerEpoqueAsync(string adresse, DeclarationEpoqueSync d, CancellationToken ct = default)
    {
        var dto = new DeclarationEpoqueDto(d.AncienneEpoque, d.NouvelleEpoque, d.DernierLotLocal, d.DernierLotCentral,
            d.DetecteLeUtc is { } det ? new DateTimeOffset(DateTime.SpecifyKind(det, DateTimeKind.Utc)) : null,
            new DateTimeOffset(DateTime.SpecifyKind(d.DecideLeUtc, DateTimeKind.Utc)), d.TitulaireId,
            d.FinsChaine.Select(f => new FinChaineDto(f.Journal, f.CleChaine, f.Rang, f.Id, f.Hash)).ToList());
        var r = await PosterAsync<DeclarationEpoqueDto, ReponseDeclarationEpoqueDto>(adresse, "api/v1/epoque", dto, ct);
        return new ReponseDeclarationSync(r.DejaDeclaree, r.AvantPremierLot);
    }

    /// <summary>Lot S7.2b : code de rattachement (POST /api/v1/rattachement) ; le code n'est jamais journalisé ici.</summary>
    public async Task<CodeRattachementSync> CodeRattachementAsync(string adresse, string compte, CancellationToken ct = default)
    {
        var r = await PosterAsync<DemandeCodeRattachementDto, ReponseCodeRattachementDto>(adresse, "api/v1/rattachement", new DemandeCodeRattachementDto(compte), ct);
        if (ComptesDistants.NormaliserCodeRattachement(r.Code) is null) throw new ServeurCentralException("réponse du serveur central mal formée (code de rattachement)");
        return new CodeRattachementSync(r.Code, r.Expire.UtcDateTime);
    }

    /// <summary>Lot S7.3 : comptes distants rattachés à l'officine du certificat (GET /api/v1/acces-distants).</summary>
    public async Task<IReadOnlyList<CompteDistantSync>> ComptesDistantsAsync(string adresse, CancellationToken ct = default) =>
        (await LireGetAsync<List<CompteDistantRattacheDto>>(adresse, "api/v1/acces-distants", ct) ?? [])
            .Select(c => new CompteDistantSync(c.Identifiant, c.Nom, c.Droits, c.RattacheLe.UtcDateTime, c.Actif)).ToList();

    /// <summary>Lot S7.3 : droits d'un compte rattaché (POST /api/v1/acces-distants/droits) ; ordres ouverts annulés.</summary>
    public async Task<int> DroitsCompteDistantAsync(string adresse, string compte, IReadOnlyList<string> droits, CancellationToken ct = default) =>
        (await PosterAsync<DemandeDroitsCompteDistantDto, ReponseCompteDistantDto>(adresse, "api/v1/acces-distants/droits",
            new DemandeDroitsCompteDistantDto(compte, droits), ct)).OrdresAnnules;

    /// <summary>Lot S7.3 : retrait d'un compte rattaché (POST /api/v1/acces-distants/retrait) ; ordres ouverts annulés.</summary>
    public async Task<int> RetirerCompteDistantAsync(string adresse, string compte, CancellationToken ct = default) =>
        (await PosterAsync<DemandeRetraitCompteDistantDto, ReponseCompteDistantDto>(adresse, "api/v1/acces-distants/retrait",
            new DemandeRetraitCompteDistantDto(compte), ct)).OrdresAnnules;

    /// <summary>Script central 138 : copie CHIFFRÉE du fichier de clé de restauration des sauvegardes (illisible au central).</summary>
    public async Task DeposerCleRestaurationAsync(string adresse, string empreinte, byte[] fichierCle, CancellationToken ct = default) =>
        await PosterAsync<DepotCleRestaurationDto, object>(adresse, "api/v1/cle-restauration", new DepotCleRestaurationDto(empreinte, Convert.ToBase64String(fichierCle)), ct);

    /// <summary>Script central 138 : copies gardées au central pour l'officine du certificat, la plus récente d'abord.</summary>
    public async Task<IReadOnlyList<Pharma.Application.Sauvegardes.CopieCleCentrale>> ClesRestaurationAsync(string adresse, CancellationToken ct = default) =>
        (await LireGetAsync<List<CleRestaurationCentraleDto>>(adresse, "api/v1/cle-restauration", ct) ?? [])
            .Select(c => new Pharma.Application.Sauvegardes.CopieCleCentrale(c.Empreinte, Convert.FromBase64String(c.FichierBase64), c.DeposeeLe.UtcDateTime)).ToList();

    /// <summary>Lot RS2 : recherche dans le stock du groupe du titulaire (POST /api/v1/reseau/groupe) ; aucun nom de patient, aucun prix.</summary>
    public async Task<Pharma.Application.Reseau.ReponseGroupeSync> RechercherGroupeAsync(string adresse, string? numEnregistrement, string? codeBarre,
        int quantite, CancellationToken ct = default)
    {
        var r = await PosterAsync<DemandeReseauGroupeDto, ReponseReseauGroupeDto>(adresse, "api/v1/reseau/groupe",
            new DemandeReseauGroupeDto(numEnregistrement, codeBarre, quantite), ct);
        return new Pharma.Application.Reseau.ReponseGroupeSync(r.Statut, (r.Officines ?? []).Select(o => new Pharma.Application.Reseau.DisponibiliteGroupe(
            o.Officine, o.Nom, o.Telephone, o.WilayaCode, o.Commune, o.Resultat, o.Quantite, o.PeremptionProche, o.MajLe?.UtcDateTime)).ToList());
    }

    /// <summary>Lot RS2 : qui a consulté le stock de cette officine (GET /api/v1/reseau/consultations), page par page.</summary>
    public async Task<Pharma.Application.Commun.Page<Pharma.Application.Reseau.ConsultationReseau>> ConsultationsAsync(string adresse,
        Pharma.Application.Commun.DemandePage page, CancellationToken ct = default)
    {
        var r = await LireGetAsync<PageConsultationsReseauDto>(adresse, $"api/v1/reseau/consultations?page={page.Page}&taille={page.Taille}", ct);
        return new Pharma.Application.Commun.Page<Pharma.Application.Reseau.ConsultationReseau>((r?.Lignes ?? []).Select(c =>
            new Pharma.Application.Reseau.ConsultationReseau(c.Le.UtcDateTime, c.Officine, c.Cercle, c.Cle, c.QuantiteDemandee, c.Resultat)).ToList(),
            (int)Math.Min(int.MaxValue, r?.Total ?? 0), page.Page, page.Taille);
    }

    /// <summary>Script central 060 : état de la confirmation du groupe du titulaire (GET /api/v1/reseau/groupe/confirmation).</summary>
    public async Task<Pharma.Application.Reseau.EtatConfirmationGroupe> EtatGroupeAsync(string adresse, CancellationToken ct = default) =>
        VersEtat(await LireGetAsync<EtatConfirmationGroupeDto>(adresse, "api/v1/reseau/groupe/confirmation", ct)
                 ?? throw new ServeurCentralException("réponse du serveur central vide (confirmation du groupe)"));

    /// <summary>Script central 060 : confirme, ou retire la confirmation de, l'appartenance au groupe du titulaire
    /// (POST /api/v1/reseau/groupe/confirmation) ; rend le nouvel état.</summary>
    public async Task<Pharma.Application.Reseau.EtatConfirmationGroupe> ConfirmerGroupeAsync(string adresse, bool confirme, CancellationToken ct = default)
    {
        var r = await PosterAsync<DemandeConfirmationGroupeDto, ReponseConfirmationGroupeDto>(adresse, "api/v1/reseau/groupe/confirmation",
            new DemandeConfirmationGroupeDto(confirme), ct);
        if (r.Statut != "ok" || r.Etat is null) throw new ServeurCentralException("réponse du serveur central refusée (confirmation du groupe)");
        return VersEtat(r.Etat);
    }

    /// <summary>Script central 061 : réseaux de cette officine, en lecture seule (GET /api/v1/reseau/mes-reseaux).</summary>
    public async Task<Pharma.Application.Reseau.EtatMesReseaux> MesReseauxAsync(string adresse, CancellationToken ct = default)
    {
        var r = await LireGetAsync<ReponseMesReseauxDto>(adresse, "api/v1/reseau/mes-reseaux", ct)
                ?? throw new ServeurCentralException("réponse du serveur central vide (mes réseaux)");
        return new Pharma.Application.Reseau.EtatMesReseaux(r.CharteVersion, r.CharteSigneeVersion, r.GroupeConfirme, r.AutresOfficines, r.AutresConfirmees,
            r.DemandesEnAttente, r.VotesEnAttente,
            (r.Defaut ?? []).Select(d => new Pharma.Application.Reseau.ReseauDefautRejoint(d.Niveau, d.Libelle)).ToList(),
            (r.Entraide ?? []).Select(e => new Pharma.Application.Reseau.ReseauEntraideRejoint(e.Intitule, e.Prive, e.Membres, e.DemandesEnAttente, e.VotesEnAttente)).ToList(),
            (r.Reseaux ?? []).Select(x => new Pharma.Application.Reseau.ReseauListe(x.Reseau, x.Genre, x.Niveau, x.Libelle, x.Prive, x.Rejoint, x.Membres,
                x.DemandesEnAttente, x.VotesEnAttente, x.Indisponible)).ToList(), r.CharteValable);
    }

    /// <summary>Script central 066 : l'officine quitte un réseau depuis le poste (POST /api/v1/reseau/quitter) ; auteur : numéro de l'employé, pour le journal du central.</summary>
    public async Task<Pharma.Application.Reseau.ReponseQuitter> QuitterAsync(string adresse, string reseau, long auteur, CancellationToken ct = default)
    {
        var r = await PosterAsync<DemandeQuitterReseauCentralDto, ReponseQuitterReseauCentralDto>(adresse, "api/v1/reseau/quitter",
            new DemandeQuitterReseauCentralDto(reseau, auteur), ct);
        return new Pharma.Application.Reseau.ReponseQuitter(r.Statut, r.Dissous, r.Libelle);
    }

    /// <summary>Lot RS4 (script central 062) : état de l'interrupteur « RS4 activé » et réseaux de recherche (GET /api/v1/reseau/zone/etat).</summary>
    public async Task<Pharma.Application.Reseau.EtatZoneSync> EtatZoneAsync(string adresse, CancellationToken ct = default)
    {
        var r = await LireGetAsync<EtatReseauZoneDto>(adresse, "api/v1/reseau/zone/etat", ct)
                ?? throw new ServeurCentralException("réponse du serveur central vide (état de la recherche dans les réseaux)");
        return new Pharma.Application.Reseau.EtatZoneSync(r.Actif, (r.Reseaux ?? []).Select(x => new Pharma.Application.Reseau.ReseauRecherche(x.Reseau, x.Libelle, x.Pret)).ToList(),
            r.Membre);
    }

    /// <summary>Lot RS4 : recherche dans un réseau par défaut ou d'entraide (POST /api/v1/reseau/zone) ; réponse oui/non, aucun prix.</summary>
    public async Task<Pharma.Application.Reseau.ReponseZoneSync> RechercherZoneAsync(string adresse, string reseau, string? numEnregistrement, string? codeBarre,
        int quantite, CancellationToken ct = default)
    {
        var r = await PosterAsync<DemandeReseauZoneDto, ReponseReseauZoneDto>(adresse, "api/v1/reseau/zone",
            new DemandeReseauZoneDto(reseau, numEnregistrement, codeBarre, quantite), ct);
        return new Pharma.Application.Reseau.ReponseZoneSync(r.Statut, (r.Officines ?? []).Select(o => new Pharma.Application.Reseau.OfficineZone(
            o.Nom, o.Telephone, o.Adresse, o.WilayaCode, o.Commune, o.Zone, o.DistanceKm, o.MajLe?.UtcDateTime,
            string.IsNullOrEmpty(o.Resultat) ? "disponible" : o.Resultat)).ToList());
    }

    /// <summary>« Go stock réseau » (script central 130) : officines du groupe qui ont ouvert la liste de leur stock (GET /api/v1/reseau/groupe/stock/officines).</summary>
    public async Task<IReadOnlyList<Pharma.Application.Reseau.OfficineStockOuvert>> OfficinesStockOuvertAsync(string adresse, CancellationToken ct = default)
    {
        var r = await LireGetAsync<List<OfficineStockGroupeDto>>(adresse, "api/v1/reseau/groupe/stock/officines", ct);
        return (r ?? []).Select(o => new Pharma.Application.Reseau.OfficineStockOuvert(o.Officine, o.Nom, o.WilayaCode, o.Commune, o.MajLe?.UtcDateTime)).ToList();
    }

    /// <summary>Script central 130 : une page de la liste du stock d'une officine du groupe (POST /api/v1/reseau/groupe/stock).</summary>
    public async Task<Pharma.Application.Reseau.ReponseStockGroupeSync> StockGroupeAsync(string adresse, Guid officine, string? filtre, int page, int taille,
        CancellationToken ct = default)
    {
        var r = await PosterAsync<DemandeStockGroupeDto, ReponseStockGroupeDto>(adresse, "api/v1/reseau/groupe/stock",
            new DemandeStockGroupeDto(officine, filtre, page, taille), ct);
        return new Pharma.Application.Reseau.ReponseStockGroupeSync(r.Statut, r.Total, (r.Lignes ?? []).Select(l => new Pharma.Application.Reseau.LigneStockGroupe(
            l.Nom, l.Dosage, l.Forme, l.Quantite, l.PeremptionProche, l.MajLe?.UtcDateTime)).ToList());
    }

    /// <summary>Script central 130 : pages de la liste de MON stock vues par les autres officines du groupe (GET /api/v1/reseau/groupe/stock/vues).</summary>
    public async Task<Pharma.Application.Commun.Page<Pharma.Application.Reseau.VueStockGroupe>> VuesStockGroupeAsync(string adresse,
        Pharma.Application.Commun.DemandePage page, CancellationToken ct = default)
    {
        var r = await LireGetAsync<PageVuesStockGroupeDto>(adresse, $"api/v1/reseau/groupe/stock/vues?page={page.Page}&taille={page.Taille}", ct);
        return new Pharma.Application.Commun.Page<Pharma.Application.Reseau.VueStockGroupe>((r?.Lignes ?? []).Select(v =>
            new Pharma.Application.Reseau.VueStockGroupe(v.Le.UtcDateTime, v.Officine, v.Page, v.Filtre)).ToList(),
            (int)Math.Min(int.MaxValue, r?.Total ?? 0), page.Page, page.Taille);
    }

    /// <summary>« Go cascade » (script central 067) : recherche en cascade dans tous les réseaux (POST /api/v1/reseau/cascade) ; groupe en quantité, ailleurs oui/non.</summary>
    public async Task<Pharma.Application.Reseau.ReponseCascadeSync> RechercherCascadeAsync(string adresse, string? numEnregistrement, string? codeBarre,
        int quantite, string? lieuType, string? lieu, Guid? precedente, CancellationToken ct = default)
    {
        var r = await PosterAsync<DemandeReseauCascadeDto, ReponseReseauCascadeDto>(adresse, "api/v1/reseau/cascade",
            new DemandeReseauCascadeDto(numEnregistrement, codeBarre, quantite, lieuType, lieu, precedente), ct);
        return new Pharma.Application.Reseau.ReponseCascadeSync(r.Statut, r.RechercheId,
            (r.Officines ?? []).Select(o => new Pharma.Application.Reseau.OfficineCascade(o.Niveau, o.Reseau, o.Libelle, o.Nom, o.Telephone, o.Adresse,
                o.WilayaCode, o.Commune, o.DistanceKm, o.Resultat, o.Quantite, o.PeremptionProche, o.MajLe?.UtcDateTime)).ToList(),
            (r.Sautes ?? []).Select(s => new Pharma.Application.Reseau.NiveauSaute(s.Niveau, s.Reseau, s.Libelle, s.Raison)).ToList());
    }

    /// <summary>Lot RSG, script central 063 : gardes du jour de la zone et gardes à venir de cette officine, en lecture seule (GET /api/v1/gardes).</summary>
    public async Task<Pharma.Application.Gardes.EtatGardes> GardesAsync(string adresse, CancellationToken ct = default)
    {
        var r = await LireGetAsync<ReponseGardesCentralDto>(adresse, "api/v1/gardes", ct)
                ?? throw new ServeurCentralException("réponse du serveur central vide (pharmacies de garde)");
        static DateTime Utc(DateTimeOffset d) => d.UtcDateTime;
        return new Pharma.Application.Gardes.EtatGardes(
            (r.Jour ?? []).Select(g => new Pharma.Application.Gardes.GardeJour(g.Nom, g.Adresse, g.Telephone, g.Type, g.ZoneNiveau, Utc(g.Debut), Utc(g.Fin), g.Moi)).ToList(),
            (r.Mes ?? []).Select(g => new Pharma.Application.Gardes.GardeMienne(g.Type, g.ZoneNiveau, Utc(g.Debut), Utc(g.Fin), g.Confirmee)).ToList());
    }

    /// <summary>Tracodex Qarib (lot C2) : charte de publication dans la langue demandée (GET /api/v1/vitrine/charte), version, texte, empreinte.</summary>
    public async Task<Pharma.Application.Vitrine.CharteVitrine> CharteAsync(string adresse, string langue, CancellationToken ct = default)
    {
        var r = await LireGetAsync<CharteVitrineCentralDto>(adresse, "api/v1/vitrine/charte?langue=" + Uri.EscapeDataString(langue), ct)
                ?? throw new ServeurCentralException("réponse du serveur central vide (charte Tracodex Qarib)");
        return new Pharma.Application.Vitrine.CharteVitrine(r.Version, langue, r.Texte, r.Empreinte);
    }

    /// <summary>Tracodex Qarib (lot C2) : état de publication de l'officine du certificat (GET /api/v1/vitrine/etat), en lecture seule.</summary>
    public async Task<Pharma.Application.Vitrine.EtatVitrineCentral> EtatAsync(string adresse, CancellationToken ct = default)
    {
        var r = await LireGetAsync<EtatVitrineCentralDto>(adresse, "api/v1/vitrine/etat", ct)
                ?? throw new ServeurCentralException("réponse du serveur central vide (état Tracodex Qarib)");
        return new Pharma.Application.Vitrine.EtatVitrineCentral(r.ServiceOuvert, r.Publiee, r.Motif, r.CharteVersionExigee, r.PublieeDepuis?.UtcDateTime,
            r.DernierEnvoi?.UtcDateTime, r.AdresseOfficielle, r.QrTicket, r.TexteFr, r.TexteAr, r.IdPublic);
    }

    private static Pharma.Application.Reseau.EtatConfirmationGroupe VersEtat(EtatConfirmationGroupeDto e) =>
        new(e.Confirme, e.ConfirmeLe?.UtcDateTime, e.AutresOfficines, e.AutresConfirmees);

    /// <summary>Lot RS3d : empreintes des référentiels géographiques (POST /api/v1/referentiels/empreintes, JSON empreintes-v1 tel quel).</summary>
    public async Task<(string Statut, int Ecarts)> EnvoyerEmpreintesAsync(string adresse, string empreintesJson, CancellationToken ct = default)
    {
        var r = await PosterAsync<ReponseEmpreintesReferentielsDto>(adresse, "api/v1/referentiels/empreintes",
            new StringContent(empreintesJson, System.Text.Encoding.UTF8, "application/json"), ct);
        return (r.Statut, r.Ecarts);
    }

    private async Task<T> LireGetAsync<T>(string adresse, string route, CancellationToken ct)
    {
        var (http, cert) = await ClientCertifieAsync(adresse, ct);
        var j = await JetonAsync(http, cert, ct);
        using var req = new HttpRequestMessage(HttpMethod.Get, route);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", j);
        using var rep = await http.SendAsync(req, ct);
        if (rep.StatusCode == System.Net.HttpStatusCode.Unauthorized) await OublierJetonAsync(ct);
        return await LireAsync<T>(rep, ct);
    }

    private Task<TOut> PosterAsync<TIn, TOut>(string adresse, string route, TIn corps, CancellationToken ct) =>
        PosterAsync<TOut>(adresse, route, JsonContent.Create(corps), ct);

    /// <summary>POST avec le jeton du central ; le contenu (JSON ou texte déjà sérialisé) est libéré avec la requête.</summary>
    private async Task<TOut> PosterAsync<TOut>(string adresse, string route, HttpContent contenu, CancellationToken ct)
    {
        using var _ = contenu;
        var (http, cert) = await ClientCertifieAsync(adresse, ct);
        var j = await JetonAsync(http, cert, ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, route) { Content = contenu };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", j);
        using var rep = await http.SendAsync(req, ct);
        if (rep.StatusCode == System.Net.HttpStatusCode.Unauthorized) await OublierJetonAsync(ct);
        return await LireAsync<TOut>(rep, ct);
    }

    /// <summary>Client HTTP réutilisé tant que l'adresse, le certificat et l'autorité ne changent pas (connexions TLS gardées).</summary>
    private async Task<(HttpClient, X509Certificate2)> ClientCertifieAsync(string adresse, CancellationToken ct)
    {
        await verrou.WaitAsync(ct);
        try
        {
            var info = certificats.Lire() ?? throw new ServeurCentralException("certificat de synchronisation absent");
            var cle = adresse + "|" + info.Empreinte + "|" + info.EmpreinteAutorite;
            retires.Purger(DateTime.UtcNow);
            if (cache is { } c && c.Cle == cle) return (c.Http, c.Cert);
            // Libération DIFFÉRÉE (revue du 2026-11-22) : un appel en cours (téléchargement de référentiel, appel admin) peut encore
            // utiliser l'ancien client et l'ancien certificat, obtenus avant le renouvellement
            if (cache is { } ancien) retires.Retirer(new LiberationClient(ancien.Http, ancien.Cert, ancien.Autorite), DateTime.UtcNow);
            cache = null;
            jeton = null;
            var cert = certificats.CertificatClient() ?? throw new ServeurCentralException("certificat de synchronisation absent");
            var autorite = certificats.Autorite();
            var http = Client(adresse, cert, autorite, null);
            cache = (cle, http, cert, autorite);
            return (http, cert);
        }
        finally { verrou.Release(); }
    }

    private async Task OublierJetonAsync(CancellationToken ct)
    {
        await verrou.WaitAsync(ct);
        try { jeton = null; }
        finally { verrou.Release(); }
    }

    private async Task<string> JetonAsync(HttpClient http, X509Certificate2 cert, CancellationToken ct)
    {
        await verrou.WaitAsync(ct);
        try
        {
            if (jeton is not null && jetonCertificat == cert.Thumbprint && jetonExpire > DateTimeOffset.UtcNow.AddMinutes(1)) return jeton;
            using var rep = await http.PostAsync("api/v1/jeton", null, ct);
            var r = await LireAsync<ReponseJetonDto>(rep, ct);
            (jeton, jetonExpire, jetonCertificat) = (r.Jeton, r.Expire, cert.Thumbprint);
            return r.Jeton;
        }
        finally { verrou.Release(); }
    }

    private static HttpClient Client(string adresse, X509Certificate2? cert, X509Certificate2? autorite, string? epinglage)
    {
        var gestionnaire = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(20),
            SslOptions =
            {
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificates = cert is null ? null : new X509CertificateCollection { cert },
                RemoteCertificateValidationCallback = (_, c, chaine, erreurs) =>
                    EpinglageServeur.Accepter(c as X509Certificate2 ?? (c is null ? null : X509CertificateLoader.LoadCertificate(c.GetRawCertData())), chaine, erreurs, autorite, epinglage)
            }
        };
        return new HttpClient(gestionnaire, disposeHandler: true) { BaseAddress = new Uri(adresse.TrimEnd('/') + "/"), Timeout = Delai, MaxResponseContentBufferSize = MaxReponse };
    }

    private static async Task<T> LireAsync<T>(HttpResponseMessage rep, CancellationToken ct)
    {
        if (!rep.IsSuccessStatusCode)
        {
            string? detail = null;
            try { detail = (await rep.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>(ct))?.Detail; }
            catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException or InvalidOperationException) { }
            // 429 avec un motif = quota ou plafond du serveur central (limite par jour, par chargement, chargements sur 24 h) ;
            // la limite de débit seule répond 429 sans motif
            throw new ServeurCentralException($"serveur central : {(int)rep.StatusCode} {detail ?? rep.ReasonPhrase}".Trim(), (int)rep.StatusCode,
                quota: (int)rep.StatusCode == 429 && !string.IsNullOrWhiteSpace(detail));
        }
        return await rep.Content.ReadFromJsonAsync<T>(ct) ?? throw new ServeurCentralException("réponse vide du serveur central");
    }
}

/// <summary>
/// Objets remplacés mais peut-être encore utilisés par un appel en cours : libérés seulement une fois le délai passé (au passage
/// suivant qui purge). Non sûr entre fils : l'appelant tient son propre verrou.
/// </summary>
public sealed class RetraitDiffere<T>(TimeSpan delai) where T : IDisposable
{
    /// <summary>Bien au-delà d'un appel au central (60 s) ou d'un téléchargement de référentiel.</summary>
    public static readonly TimeSpan DelaiParDefaut = TimeSpan.FromMinutes(30);

    private readonly List<(DateTime RetireLe, T Objet)> attente = [];

    public int EnAttente => attente.Count;

    public void Retirer(T objet, DateTime maintenantUtc) => attente.Add((maintenantUtc, objet));

    /// <returns>Nombre d'objets libérés.</returns>
    public int Purger(DateTime maintenantUtc)
    {
        var echus = attente.Where(a => maintenantUtc - a.RetireLe >= delai).ToList();
        foreach (var a in echus) { a.Objet.Dispose(); attente.Remove(a); }
        return echus.Count;
    }
}
