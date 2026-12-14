using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Ordonnances;

/// <summary>
/// Ordonnances du patient (lot Q2) : envoi en morceaux d'enveloppes CHIFFRÉES (une par officine choisie, 1 à 3, par ordre de choix), suivi,
/// annulation, renvoi après « illisible », réponse à une proposition d'officine, ajout d'une officine. Le central est maître de l'état du
/// dossier : ce service recopie ce qu'il envoie et lui relaie les actions du patient par la file « relais_sortant ». Aucune image n'est jamais
/// lue ici (aucune clé) ; aucune donnée de santé ni numéro de téléphone n'est journalisé.
/// </summary>
public sealed partial class ServiceOrdonnances(DepotPatient depot, DepotOrdonnances dep, ServiceConsentements consentements, OptionsPatient options, TimeProvider horloge,
    ILogger<ServiceOrdonnances> journal)
{
    private const int ListeMax = 50;
    private const int OfficinesMax = 50;

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex IdOfficine();

    private static Refus? RefusEtat(string etat) => etat switch
    {
        EtatsCompte.Actif => null,
        EtatsCompte.Suspendu => new Refus(403, "compte_suspendu"),
        EtatsCompte.Clos => new Refus(403, "compte_clos"),
        _ => new Refus(403, "compte_non_actif"),
    };

    private static Resultat<T> Echec<T>(Refus r) => Resultat<T>.Echec(r.Statut, r.Code, r.FinLe);

    // ===== Officines ==============================================================================================================

    /// <summary>Officines adhérentes de la commune, avec leur clé publique Qarib. 400 « parametres » si la commune n'est pas un nombre.</summary>
    /// <summary>GET /lieux : wilayas et communes où une officine adhérente reçoit les ordonnances (choix de la pharmacie dans Qarib).</summary>
    public async Task<LieuxDto> LieuxAsync(CancellationToken ct)
    {
        var lieux = await dep.LieuxAsync(ct);
        var wilayas = lieux.GroupBy(l => l.WilayaCode).Select(g => new WilayaDto(g.Key, g.First().WilayaNom, g.First().WilayaNomAr)).ToList();
        return new LieuxDto(wilayas, lieux.Select(l => new LieuCommuneDto(l.CommuneId, l.CommuneNom, l.CommuneNomAr, l.WilayaCode)).ToList());
    }

    public async Task<Resultat<IReadOnlyList<OfficineListeDto>>> OfficinesAsync(string? commune, CancellationToken ct)
    {
        if (!int.TryParse(commune, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0)
            return Resultat<IReadOnlyList<OfficineListeDto>>.Echec(400, "parametres");
        var liste = await dep.OfficinesDeLaCommuneAsync(id, OfficinesMax, RotationNeutre.JourAlgerie(horloge.GetUtcNow()), ct);
        return Resultat<IReadOnlyList<OfficineListeDto>>.Ok(liste.Select(o => new OfficineListeDto(o.Id, o.Nom, o.Adresse, new CommuneDto(o.CommuneNom, o.CommuneNomAr, o.CommuneId),
            new WilayaDto(o.WilayaCode, o.WilayaNom, o.WilayaNomAr), o.ClePublique)).ToList());
    }

    /// <summary>Contenu détaillé de la vue (vide tant que le central n'a rien envoyé : « {} » en base).</summary>
    private static ContenuVue Contenu(LigneVue? vue)
    {
        var c = vue is null ? null : JsonSerializer.Deserialize<ContenuVue>(vue.Contenu, JsonRelais.OptionsVueEnregistree);
        return new ContenuVue(c?.Reservations ?? [], c?.Manquants ?? [], c?.Proposition);
    }

    private static OfficineDto Vers(LigneOfficine o) =>
        new(o.Id, o.Nom, o.Adresse, new CommuneDto(o.CommuneNom, o.CommuneNomAr, o.CommuneId), new WilayaDto(o.WilayaCode, o.WilayaNom, o.WilayaNomAr));

    private static OfficineDto Vers(string id, IReadOnlyDictionary<string, LigneOfficine> officines) =>
        officines.TryGetValue(id, out var o) ? Vers(o) : new OfficineDto(id, id, "", new CommuneDto("", null), new WilayaDto("", "", null));

    // ===== Envoi ==================================================================================================================

    /// <summary>
    /// Crée l'envoi (aucune photo encore) : les morceaux suivent par POST /ordonnances/{id}/morceaux. Codes : compte_non_actif, compte_suspendu,
    /// compte_clos (403), parametres (400), enveloppe_trop_grosse (413), version_obsolete et consentement_requis et officine_inconnue (422),
    /// limite_ordonnances (429).
    /// </summary>
    public Task<Resultat<OrdonnanceCreee>> CreerAsync(LigneSession s, DemandeEnvoi d, CancellationToken ct) =>
        CreerInterneAsync(s, d.Choix, d.NbPages, d.Consentements, null, 0, ct);

    private async Task<Resultat<OrdonnanceCreee>> CreerInterneAsync(LigneSession s, IReadOnlyList<ChoixDemande>? choix, int? nbPages, IReadOnlyList<VersionAcceptee>? versions,
        Guid? renvoiDe, int rang, CancellationToken ct)
    {
        if (RefusEtat(s.Etat) is { } r) return Echec<OrdonnanceCreee>(r);
        // Interrupteur de l'éditeur coupé au central (script 006) : aucun nouvel envoi (renvoi compris) ; le suivi reste permis
        if (!await depot.EnvoisOuvertsAsync(ct)) return Resultat<OrdonnanceCreee>.Echec(503, "envois_suspendus");
        // Réservations suspendues (script 004) : le compte reste ouvert, mais plus d'ordonnance pour réservation jusqu'à la fin de la suspension (suspension sous l'empreinte du numéro)
        if (await dep.ReservationsSuspenduesJusquAAsync(s.CompteId, horloge.GetUtcNow(), ct) is { } finSuspension) return Echec<OrdonnanceCreee>(new Refus(403, "reservations_suspendues", finSuspension));
        var o = options.Ordonnances;
        if (choix is null || choix.Count is < 1 or > 3 || nbPages is < 1 or > 4 || (renvoiDe is not null && choix.Count != 1))
            return Resultat<OrdonnanceCreee>.Echec(400, "parametres");
        var attendus = new List<ChoixAttendu>();
        for (var i = 0; i < choix.Count; i++)
        {
            var c = choix[i];
            if (c.Ordre != i + 1 || c.OfficineId is null || !IdOfficine().IsMatch(c.OfficineId) || choix.Count(x => x.OfficineId == c.OfficineId) > 1)
                return Resultat<OrdonnanceCreee>.Echec(400, "parametres");
            if (c.Taille > OptionsOrdonnances.EnveloppeMaxOctets) return Resultat<OrdonnanceCreee>.Echec(413, "enveloppe_trop_grosse");
            if (c.Taille < OptionsOrdonnances.EnveloppeMinOctets || c.Morceaux < 1 || c.Morceaux > 400 || c.Morceaux > c.Taille || (long)c.Morceaux * o.TailleMorceauMaxOctets < c.Taille)
                return Resultat<OrdonnanceCreee>.Echec(400, "parametres");
            attendus.Add(new ChoixAttendu(c.Ordre, c.OfficineId, c.Taille, c.Morceaux));
        }
        if (await VerifierConsentementsAsync(s, versions, ct) is { } refusConsentement) return Echec<OrdonnanceCreee>(refusConsentement);
        var officines = await dep.OfficinesAsync(attendus.Select(x => x.OfficineId), ct);
        if (attendus.Any(x => !officines.TryGetValue(x.OfficineId, out var l) || !l.Actif)) return Resultat<OrdonnanceCreee>.Echec(422, "officine_inconnue");

        var maintenant = horloge.GetUtcNow();
        var id = Guid.NewGuid();
        var resultat = await depot.TransactionAsync(async tx =>
        {
            await dep.VerrouillerCompteAsync(tx, s.CompteId, ct);
            var (actives, recentes, plusAncienne) = await dep.CompterAsync(tx, s.CompteId, maintenant.AddDays(-1), ct);
            // Un motif explicite par limite (décision du titulaire du 2026-12-05) : ordonnances en cours, ou envois sur 24 h (avec l'heure du prochain envoi possible)
            // Limites réglées par l'éditeur au central (script 098, reçues par le relais), sinon celles du fichier de configuration
            var (activesMax, jourMax) = await dep.LimitesAsync(tx, ct) ?? (o.ActivesMax, o.ParJourMax);
            if (actives >= activesMax) return Resultat<OrdonnanceCreee>.Echec(429, "limite_actives");
            if (recentes >= jourMax) return Resultat<OrdonnanceCreee>.Echec(429, "limite_jour", (plusAncienne ?? maintenant).AddDays(1));
            try
            {
                await dep.CreerOrdonnanceAsync(tx, id, s.CompteId, nbPages, options.Textes.VersionOrdonnance, options.Textes.VersionAvertissement, renvoiDe, rang, maintenant,
                    maintenant.AddDays(o.EnveloppesJoursMax), attendus, ct);
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return Resultat<OrdonnanceCreee>.Echec(409, "deja_renvoyee");
            }
            return Resultat<OrdonnanceCreee>.Ok(new OrdonnanceCreee(id, attendus, o.TailleMorceauMaxOctets));
        }, ct);
        if (resultat.Succes) journal.LogInformation("Envoi d'ordonnance créé : {Choix} choix", attendus.Count);
        return resultat;
    }

    private async Task<Refus?> VerifierConsentementsAsync(LigneSession s, IReadOnlyList<VersionAcceptee>? versions, CancellationToken ct)
    {
        foreach (var (type, courante) in new[] { (TypesConsentement.Ordonnance, options.Textes.VersionOrdonnance), (TypesConsentement.Avertissement, options.Textes.VersionAvertissement) })
        {
            if (versions?.FirstOrDefault(x => x.Type == type) is not { } v) continue;
            if (v.Version != courante) return new Refus(422, "version_obsolete");
            if (TextesConsentement.Controler(type, v.Langue, s.Langue, v.Empreinte, out var langue) is { } refus) return refus;
            var existants = await depot.ConsentementsAsync(s.CompteId, ct);
            if (!existants.Any(c => c.Type == type && c.Version == courante)) await depot.DonnerConsentementAsync(s.CompteId, type, courante, langue, horloge.GetUtcNow(), ct);
        }
        return await consentements.PeutEnvoyerOrdonnanceAsync(s, ct) ? null : new Refus(422, "consentement_requis");
    }

    /// <summary>
    /// Reçoit un morceau d'enveloppe (octets chiffrés, opaques). Le morceau 0 porte l'en-tête, contrôlé (version, clé de l'officine, point de
    /// la courbe). Quand toutes les enveloppes sont complètes et de la bonne taille, l'ordonnance est posée dans la file du relais.
    /// Codes : introuvable (404), envoi_termine (409), cle_obsolete (409), enveloppe_invalide et taille_incoherente et officine_inconnue (422).
    /// </summary>
    public async Task<Resultat<ResultatMorceau>> RecevoirMorceauAsync(LigneSession s, Guid id, string? officineId, int n, byte[] contenu, CancellationToken ct)
    {
        if (RefusEtat(s.Etat) is { } r) return Echec<ResultatMorceau>(r);
        if (contenu.Length == 0) return Resultat<ResultatMorceau>.Echec(400, "parametres");
        if (contenu.Length > options.Ordonnances.TailleMorceauMaxOctets) return Resultat<ResultatMorceau>.Echec(413, "trop_gros");
        var maintenant = horloge.GetUtcNow();
        var resultat = await depot.TransactionAsync(async tx =>
        {
            var ordonnance = await dep.OrdonnanceDuCompteAsync(id, s.CompteId, ct, tx, verrou: true);
            if (ordonnance is null) return Resultat<ResultatMorceau>.Echec(404, "introuvable");
            if (ordonnance.Statut != "en_envoi") return Resultat<ResultatMorceau>.Echec(409, "envoi_termine");
            var tous = await dep.ChoixAsync(id, ct, tx);
            var choix = tous.FirstOrDefault(x => x.OfficineId == officineId);
            if (choix is null) return Resultat<ResultatMorceau>.Echec(404, "introuvable");
            if (n < 0 || n >= choix.Morceaux) return Resultat<ResultatMorceau>.Echec(400, "parametres");
            if (n == 0)
            {
                var officine = (await dep.OfficinesAsync([choix.OfficineId], ct, tx)).GetValueOrDefault(choix.OfficineId);
                if (officine is not { Actif: true }) return Resultat<ResultatMorceau>.Echec(422, "officine_inconnue");
                switch (EnveloppeV1.Controler(contenu, officine.CleId))
                {
                    case ControleEntete.AutreCle: return Resultat<ResultatMorceau>.Echec(409, "cle_obsolete");
                    case not ControleEntete.Ok: return Resultat<ResultatMorceau>.Echec(422, "enveloppe_invalide");
                }
            }
            await dep.EnregistrerMorceauAsync(tx, id, choix.Ordre, n, contenu, maintenant, ct);
            var reception = await dep.ReceptionAsync(tx, id, ct);
            var (recus, octets) = reception.GetValueOrDefault(choix.Ordre);
            // Trop d'octets pour la taille annoncée, ou choix complet mais de mauvaise taille : on efface et le patient recommence ce choix
            if (octets > choix.Taille || (recus == choix.Morceaux && octets != choix.Taille))
            {
                await dep.EffacerMorceauxDuChoixAsync(tx, id, choix.Ordre, ct);
                return Resultat<ResultatMorceau>.Echec(422, "taille_incoherente");
            }
            var complet = tous.All(c => reception.TryGetValue(c.Ordre, out var x) && x.Morceaux == c.Morceaux && x.Octets == c.Taille);
            if (complet)
            {
                var envoyes = new List<ChoixEnveloppeV1>();
                foreach (var c in tous)
                {
                    var empreinte = await dep.EmpreinteEnveloppeAsync(tx, id, c.Ordre, c.Morceaux, ct);
                    await dep.DefinirEmpreinteAsync(tx, id, c.Ordre, empreinte, ct);
                    envoyes.Add(new ChoixEnveloppeV1(c.Ordre, c.OfficineId, c.Taille, c.Morceaux, Convert.ToHexStringLower(empreinte)));
                }
                var element = new ElementOrdonnanceV1(0, id, s.Pseudonyme, s.Prenom, s.Langue, ordonnance.CreeLe, ordonnance.NbPages, ordonnance.RenvoiDe,
                    ordonnance.VersionOrdonnance, ordonnance.VersionAvertissement, envoyes);
                await dep.TerminerEnvoiAsync(tx, id, maintenant, JsonSerializer.Serialize<ElementReleveV1>(element, JsonRelais.Options), ct);
            }
            return Resultat<ResultatMorceau>.Ok(new ResultatMorceau(n, recus, choix.Morceaux, complet));
        }, ct);
        if (resultat.Valeur is { Complet: true }) journal.LogInformation("Ordonnance complète, prête pour la relève du central");
        return resultat;
    }

    // ===== Suivi ==================================================================================================================

    public async Task<IReadOnlyList<ResumeOrdonnanceDto>> ListerAsync(LigneSession s, CancellationToken ct)
    {
        var lignes = await dep.OrdonnancesDuCompteAsync(s.CompteId, ListeMax, ct);
        var choixParOrdonnance = new Dictionary<Guid, IReadOnlyList<LigneChoix>>();
        foreach (var (o, _) in lignes) choixParOrdonnance[o.Id] = await dep.ChoixAsync(o.Id, ct);
        var officines = await dep.OfficinesAsync(choixParOrdonnance.Values.SelectMany(c => c).Select(c => c.OfficineId), ct);
        return lignes.Select(x =>
        {
            var etat = x.Vue?.Etat ?? EtatsDossierV1.Recu;
            var courant = x.Vue?.ChoixCourant;
            var officine = courant is { } k && choixParOrdonnance[x.Ordonnance.Id].FirstOrDefault(c => c.Ordre == k) is { } c ? Vers(c.OfficineId, officines) : null;
            return new ResumeOrdonnanceDto(x.Ordonnance.Id, Textes.HeureAlgerie(x.Ordonnance.CreeLe), etat, courant, officine, x.Vue?.Motif == MotifsRelais.NonRetiree ? MotifsRelais.NonRetiree : null);
        }).ToList();
    }

    /// <summary>Détail d'une ordonnance du compte (envois terminés seulement) ; 404 « introuvable » sinon.</summary>
    public async Task<Resultat<DetailOrdonnanceDto>> DetailAsync(LigneSession s, Guid id, CancellationToken ct)
    {
        var o = await dep.OrdonnanceDuCompteAsync(id, s.CompteId, ct);
        if (o is null || o.Statut == "en_envoi") return Resultat<DetailOrdonnanceDto>.Echec(404, "introuvable");
        var vue = await dep.VueAsync(id, ct);
        var choix = await dep.ChoixAsync(id, ct);
        var contenu = Contenu(vue);
        var ids = choix.Select(c => c.OfficineId).Concat(contenu.Reservations.Select(x => x.OfficineId)).Concat(vue?.Ajouts ?? []).ToList();
        if (contenu.Proposition is { } p) ids.Add(p.OfficineId);
        var officines = await dep.OfficinesAsync(ids, ct);
        var etat = vue?.Etat ?? EtatsDossierV1.Recu;
        var renvoyable = etat == EtatsDossierV1.RefuseIllisible && o.RenvoiRang < options.Ordonnances.RenvoisMax && !await dep.RenvoiExisteAsync(id, ct);
        return Resultat<DetailOrdonnanceDto>.Ok(new DetailOrdonnanceDto(o.Id, Textes.HeureAlgerie(o.CreeLe), etat, vue?.ChoixCourant, vue?.Motif, o.NbPages,
            Math.Max(0, options.Ordonnances.RenvoisMax - o.RenvoiRang), o.RenvoiDe,
            choix.Select(c => new ChoixDto(c.Ordre, Vers(c.OfficineId, officines))).ToList(),
            contenu.Reservations.Select(r => new ReservationDto(Vers(r.OfficineId, officines), r.Rang, r.Code, Textes.HeureAlgerie(r.LimiteLe),
                r.Lignes.Select(l => new LigneReservationDto(l.Nom, l.Quantite)).ToList())).ToList(),
            contenu.Manquants,
            contenu.Proposition is { } pr ? new PropositionDto(Vers(pr.OfficineId, officines), pr.HorsWilaya, Textes.HeureAlgerie(pr.ExpireLe), pr.Origine, vue!.PropositionRepondueLe is not null) : null,
            (vue?.Ajouts ?? []).Select(a => Vers(a, officines)).ToList(),
            EtatsDossierV1.Annulable(etat), renvoyable));
    }

    // ===== Actions du patient =====================================================================================================

    /// <summary>
    /// Annule l'ordonnance : toutes les enveloppes sont effacées ici, et le central est prévenu (annulation) s'il avait déjà relevé le dossier.
    /// 404 « introuvable », 409 « etat_incompatible » (déjà réservée ou terminée : le plan ne prévoit pas l'annulation d'une réservation, à confirmer).
    /// </summary>
    public async Task<Resultat<bool>> AnnulerAsync(LigneSession s, Guid id, CancellationToken ct)
    {
        if (RefusEtat(s.Etat) is { } r) return Echec<bool>(r);
        var maintenant = horloge.GetUtcNow();
        var resultat = await depot.TransactionAsync(async tx =>
        {
            var o = await dep.OrdonnanceDuCompteAsync(id, s.CompteId, ct, tx, verrou: true);
            if (o is null) return Resultat<bool>.Echec(404, "introuvable");
            await Carnet.NoterAsync(tx, Carnet.Origines.Patient, Carnet.Motifs.AnnulationPatient, ct);
            if (o.Statut == "en_envoi")
            {
                await dep.SupprimerOrdonnanceAsync(tx, id, ct);   // le central ne l'a jamais vue : aucune trace
                return Resultat<bool>.Ok(true);
            }
            var vue = await dep.VueAsync(id, ct, tx, verrou: true);
            if (!EtatsDossierV1.Annulable(vue?.Etat ?? EtatsDossierV1.Recu)) return Resultat<bool>.Echec(409, "etat_incompatible");
            var remise = await dep.DejaRemiseAsync(tx, id, ct);
            await dep.EffacerEnveloppesAsync(tx, id, maintenant, ct);
            await dep.MarquerVueAsync(tx, id, EtatsDossierV1.Annule, maintenant, ct);
            if (remise)
                await dep.AjouterSortantAsync(tx, "annulation", id, JsonSerializer.Serialize<ElementReleveV1>(new ElementAnnulationV1(0, id, s.Pseudonyme), JsonRelais.Options), maintenant, ct);
            return Resultat<bool>.Ok(true);
        }, ct);
        if (resultat.Succes) journal.LogInformation("Ordonnance annulée par le patient");
        return resultat;
    }

    /// <summary>
    /// Nouvelle photo après « illisible » (plan T4, § 13 Q5 : 2 renvois au plus), vers la MÊME officine, en nouveau dossier lié. Comme l'envoi :
    /// les morceaux suivent. Codes : introuvable (404), etat_incompatible et renvois_epuises et deja_renvoyee (409), plus ceux de l'envoi.
    /// </summary>
    public async Task<Resultat<OrdonnanceCreee>> RenvoyerAsync(LigneSession s, Guid id, DemandeRenvoi d, CancellationToken ct)
    {
        if (RefusEtat(s.Etat) is { } r) return Echec<OrdonnanceCreee>(r);
        var parent = await dep.OrdonnanceDuCompteAsync(id, s.CompteId, ct);
        if (parent is null || parent.Statut == "en_envoi") return Resultat<OrdonnanceCreee>.Echec(404, "introuvable");
        var vue = await dep.VueAsync(id, ct);
        if (vue?.Etat != EtatsDossierV1.RefuseIllisible) return Resultat<OrdonnanceCreee>.Echec(409, "etat_incompatible");
        if (parent.RenvoiRang >= options.Ordonnances.RenvoisMax) return Resultat<OrdonnanceCreee>.Echec(409, "renvois_epuises");
        if (await dep.RenvoiExisteAsync(id, ct)) return Resultat<OrdonnanceCreee>.Echec(409, "deja_renvoyee");
        var choix = await dep.ChoixAsync(id, ct);
        var officine = choix.FirstOrDefault(c => c.Ordre == (vue.ChoixCourant ?? 1)) ?? choix.FirstOrDefault();
        if (officine is null) return Resultat<OrdonnanceCreee>.Echec(409, "etat_incompatible");
        return await CreerInterneAsync(s, [new ChoixDemande(officine.OfficineId, 1, d.Taille, d.Morceaux)], d.NbPages, null, id, parent.RenvoiRang + 1, ct);
    }

    /// <summary>
    /// Réponse à la proposition d'officine pour le complément : accepter, ou garder son choix. Hors wilaya, l'accord explicite est exigé pour
    /// accepter (plan § 13 Q7). Codes : introuvable (404), etat_incompatible et proposition_expiree et deja_repondu (409), accord_requis (400).
    /// </summary>
    public async Task<Resultat<bool>> RepondreAsync(LigneSession s, Guid id, bool accepte, bool accordHorsWilaya, CancellationToken ct)
    {
        if (RefusEtat(s.Etat) is { } r) return Echec<bool>(r);
        var maintenant = horloge.GetUtcNow();
        return await depot.TransactionAsync(async tx =>
        {
            var o = await dep.OrdonnanceDuCompteAsync(id, s.CompteId, ct, tx, verrou: true);
            if (o is null || o.Statut == "en_envoi") return Resultat<bool>.Echec(404, "introuvable");
            var vue = await dep.VueAsync(id, ct, tx, verrou: true);
            if (vue?.Etat != EtatsDossierV1.ComplementEnAttentePatient) return Resultat<bool>.Echec(409, "etat_incompatible");
            var proposition = Contenu(vue).Proposition;
            if (proposition is null) return Resultat<bool>.Echec(409, "etat_incompatible");
            if (vue.PropositionRepondueLe is not null) return Resultat<bool>.Echec(409, "deja_repondu");
            if (proposition.ExpireLe <= maintenant) return Resultat<bool>.Echec(409, "proposition_expiree");
            if (accepte && proposition.HorsWilaya && !accordHorsWilaya) return Resultat<bool>.Echec(400, "accord_requis");
            await dep.MarquerPropositionRepondueAsync(tx, id, maintenant, ct);
            await dep.AjouterSortantAsync(tx, "reponse_proposition", id,
                JsonSerializer.Serialize<ElementReleveV1>(new ElementReponsePropositionV1(0, id, s.Pseudonyme, accepte, accepte && proposition.HorsWilaya && accordHorsWilaya), JsonRelais.Options), maintenant, ct);
            return Resultat<bool>.Ok(true);
        }, ct);
    }

    /// <summary>
    /// Après « manquant partout » : le patient ajoute une officine à la recherche du complément (aucune photo n'est envoyée). Trois ajouts au plus.
    /// Codes : introuvable (404), etat_incompatible et deja_ajoutee et limite_ajouts (409), officine_inconnue (422), parametres (400).
    /// </summary>
    public async Task<Resultat<bool>> AjouterOfficineAsync(LigneSession s, Guid id, string? officineId, CancellationToken ct)
    {
        if (RefusEtat(s.Etat) is { } r) return Echec<bool>(r);
        if (officineId is null || !IdOfficine().IsMatch(officineId)) return Resultat<bool>.Echec(400, "parametres");
        var maintenant = horloge.GetUtcNow();
        return await depot.TransactionAsync(async tx =>
        {
            var o = await dep.OrdonnanceDuCompteAsync(id, s.CompteId, ct, tx, verrou: true);
            if (o is null || o.Statut == "en_envoi") return Resultat<bool>.Echec(404, "introuvable");
            var vue = await dep.VueAsync(id, ct, tx, verrou: true);
            if (vue is null || EtatsDossierV1.Termine(vue.Etat)) return Resultat<bool>.Echec(409, "etat_incompatible");
            var contenu = Contenu(vue);
            if (!contenu.Manquants.Any(m => m.Statut == "manquant_partout")) return Resultat<bool>.Echec(409, "etat_incompatible");
            var officine = (await dep.OfficinesAsync([officineId], ct, tx)).GetValueOrDefault(officineId);
            if (officine is not { Actif: true }) return Resultat<bool>.Echec(422, "officine_inconnue");
            if (vue.Ajouts.Contains(officineId) || (await dep.ChoixAsync(id, ct, tx)).Any(c => c.OfficineId == officineId)) return Resultat<bool>.Echec(409, "deja_ajoutee");
            if (vue.Ajouts.Count >= 3) return Resultat<bool>.Echec(409, "limite_ajouts");
            await dep.AjouterAjoutAsync(tx, id, officineId, ct);
            await dep.AjouterSortantAsync(tx, "ajout_officine", id,
                JsonSerializer.Serialize<ElementReleveV1>(new ElementAjoutOfficineV1(0, id, s.Pseudonyme, officineId), JsonRelais.Options), maintenant, ct);
            return Resultat<bool>.Ok(true);
        }, ct);
    }
}
