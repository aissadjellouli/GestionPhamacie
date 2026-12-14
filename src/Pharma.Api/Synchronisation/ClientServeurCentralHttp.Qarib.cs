using System.Net.Http.Headers;
using System.Net.Http.Json;
using Pharma.Application.Patients.Qarib;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Shared;

namespace Pharma.Api.Synchronisation;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (lot C5) : client HTTP du serveur central pour les routes du poste /api/v1/patients ----
// Même client, même certificat, même jeton que la synchronisation (aucun port entrant : toutes les connexions partent de l'officine). Le central rend 200 avec un
// « statut » stable pour tout résultat métier ; une autre réponse (401, 404, 503…) devient une ServeurCentralException (le poste affiche « central indisponible » ou
// « service absent » pour un 404). Aucune donnée de santé ni jeton d'activation dans les messages d'erreur.

public sealed partial class ClientServeurCentralHttp : IClientQaribCentral, IClientQaribReservations, IClientQaribReservationsTerminees, IClientQaribRefus
{
    private const string Racine = "api/v1/patients";

    /// <summary>File des ordonnances de l'officine : les demandes à juger (type « ordonnance »), avec l'empreinte et la taille de l'enveloppe.</summary>
    public async Task<IReadOnlyList<DemandeCentrale>> ReleverAsync(string adresse, CancellationToken ct = default)
    {
        var file = await LireGetAsync<FileQaribCentralDto>(adresse, Racine + "/file", ct) ?? throw new ServeurCentralException("réponse du serveur central vide (file Tracodex Qarib)");
        return (file.Elements ?? [])
            .Where(e => e is { Type: "ordonnance", CleId: { Length: > 0 }, EnveloppeEmpreinte: { Length: > 0 }, TailleOctets: > 0, EffacerAvant: not null, RangChoix: not null })
            .Select(e => new DemandeCentrale(e.DossierId.ToString("D"), e.RangChoix!.Value, e.CleId!, e.LibellePatient ?? "", e.Prenom ?? "", e.EffacerAvant!.Value.UtcDateTime,
                e.Echeance?.UtcDateTime, e.TailleOctets!.Value, e.EnveloppeEmpreinte!))
            .ToList();
    }

    public async Task<byte[]> TelechargerEnveloppeAsync(string adresse, string dossierId, CancellationToken ct = default)
    {
        var (http, cert) = await ClientCertifieAsync(adresse, ct);
        var jetonCourant = await JetonAsync(http, cert, ct);
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Racine}/dossiers/{Uri.EscapeDataString(dossierId)}/enveloppe");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jetonCourant);
        using var rep = await http.SendAsync(req, ct);
        if (rep.StatusCode == System.Net.HttpStatusCode.Unauthorized) await OublierJetonAsync(ct);
        if (!rep.IsSuccessStatusCode) throw new ServeurCentralException($"serveur central : {(int)rep.StatusCode} enveloppe Tracodex Qarib", (int)rep.StatusCode);
        return await rep.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task AccuserReceptionAsync(string adresse, string dossierId, string empreinteHex, CancellationToken ct = default)
    {
        var r = await PosterAsync<AccuseEnveloppeQaribRequete, StatutQaribCentralDto>(adresse, $"{Racine}/dossiers/{Uri.EscapeDataString(dossierId)}/accuse", new(empreinteHex), ct);
        // ok et deja : fait ; inconnu : le dossier a changé de main entre-temps (rien à effacer) ; empreinte : l'enveloppe rangée n'est pas celle du central
        if (r.Statut == "empreinte") throw new ServeurCentralException("serveur central : empreinte d'enveloppe refusée", 409);
    }

    /// <summary>
    /// Jugement : le pharmacien prend le dossier (verrou du central), le juge, puis, s'il est conforme, désigne ses lignes. Un jugement refait après une panne (le central a déjà
    /// jugé « conforme » et attend les lignes, ou a déjà enregistré le refus) reprend là où il s'était arrêté. Refus métier du central : RegleMetierException (message clair).
    /// </summary>
    public async Task EnvoyerJugementAsync(string adresse, JugementCentral jugement, CancellationToken ct = default)
    {
        var dossier = Uri.EscapeDataString(jugement.DossierId);
        var prise = await PosterAsync<PrendreQaribRequete, StatutQaribCentralDto>(adresse, $"{Racine}/dossiers/{dossier}/prendre", new(jugement.EmployeId), ct);
        if (prise.Statut == "prise") throw new RegleMetierException("Ce dossier est pris par un autre pharmacien : attendez qu'il l'ait jugé ou que sa prise expire.");
        var conforme = jugement.Jugement == RegleQarib.Conforme;
        var commentaire = jugement.Commentaire ?? (jugement.Motif == RegleQarib.MotifFalsification ? "Falsification suspectée par le pharmacien (jugement)." : null);
        var j = await PosterAsync<JugerQaribRequete, JugerQaribCentralDto>(adresse, $"{Racine}/dossiers/{dossier}/juger",
            new(conforme ? "conforme" : "non_conforme", conforme ? null : jugement.Motif, jugement.EmployeId, false, commentaire), ct);
        // Un jugement déjà enregistré répond « etat » (HTTP 200, jamais une erreur) avec l'état du dossier. Conforme : « juge_conforme » (lignes encore à désigner) ou, si les lignes
        // ont déjà été désignées par un essai précédent, l'état qui en découle (réservé, réservé en partie, complément en proposition) : succès, jamais « n'est plus à juger »
        // (qui serait classé « certainement non reçu » et libérerait la mise de côté d'un jugement pourtant accepté).
        var dejaFait = j.Statut == "etat" && (conforme ? j.EtatDossier is "juge_conforme" or "reserve" or "reserve_partiel" or "complement_en_proposition"
            : j.EtatDossier is "refuse_illisible" or "refuse_motif" or "refuse_psychotrope" or "signale");
        if (j.Statut != "ok" && !dejaFait) throw new RegleMetierException(MessageJugement(j.Statut));
        if (!conforme) return;

        var lignes = (jugement.Lignes ?? []).Select(l => new LigneQaribCentralRequete(string.IsNullOrWhiteSpace(l.Libelle) ? $"Produit {l.ProduitId}" : l.Libelle!, l.Quantite, l.ProduitId, l.EnStock)).ToList();
        var d = await PosterAsync<DesignerLignesQaribRequete, DesignerLignesQaribCentralDto>(adresse, $"{Racine}/dossiers/{dossier}/lignes", new(lignes, jugement.EmployeId), ct);
        // Lignes déjà désignées lors d'un essai précédent : le dossier a quitté « juge_conforme »
        var lignesDejaFaites = d.Statut == "etat" && d.EtatDossier is not (null or "juge_conforme");
        if (d.Statut != "ok" && !lignesDejaFaites) throw new RegleMetierException(MessageLignes(d.Statut));
    }

    /// <summary>Refus à la réception sans ouvrir la photo (script central 099) : rend le statut du central (ok, format, inconnu, ouverte).</summary>
    public async Task<string> DeclinerAsync(string adresse, string dossierId, string motif, long employeId, CancellationToken ct = default) =>
        (await PosterAsync<DeclinerQaribRequete, DeclinerQaribCentralDto>(adresse, $"{Racine}/dossiers/{Uri.EscapeDataString(dossierId)}/decliner", new(motif, employeId), ct)).Statut;

    public async Task SignalerAsync(string adresse, string dossierId, string motif, string? commentaire, long employeId, CancellationToken ct = default)
    {
        var r = await PosterAsync<SignalerQaribRequete, SignalerQaribCentralDto>(adresse, $"{Racine}/dossiers/{Uri.EscapeDataString(dossierId)}/signaler", new(motif, commentaire, employeId), ct);
        if (r.Statut != "ok") throw new RegleMetierException(MessageJugement(r.Statut));
    }

    async Task<CharteQarib> IClientQaribCentral.CharteAsync(string adresse, string langue, CancellationToken ct)
    {
        var r = await LireGetAsync<CharteQaribCentralDto>(adresse, Racine + "/charte?langue=" + Uri.EscapeDataString(langue), ct)
                ?? throw new ServeurCentralException("réponse du serveur central vide (charte Tracodex Qarib)");
        return new CharteQarib(r.Version, r.Langue, r.Texte, r.Empreinte);
    }

    public async Task<PropositionCentrale> OfficinesProposablesAsync(string adresse, string dossierId, CancellationToken ct = default)
    {
        var r = await LireGetAsync<PropositionQaribCentralDto>(adresse, $"{Racine}/dossiers/{Uri.EscapeDataString(dossierId)}/officines-proposables", ct)
                ?? throw new ServeurCentralException("réponse du serveur central vide (officines proposables)");
        return new PropositionCentrale(
            (r.Officines ?? []).Select(o => new OfficineProposableCentrale(o.OfficineId.ToString("D"), o.Nom, o.Adresse, o.Commune, o.WilayaCode, o.WilayaNom, o.DistanceKm, o.EstChoixPatient,
                o.RangChoix, o.Reseau, o.NbLignes, o.CouvreTout, o.HorsWilaya, o.Lignes ?? [])).ToList(),
            (r.Manquants ?? []).Select(l => new LigneComplementCentrale(l.Ligne, l.Libelle, l.Quantite, l.Cle)).ToList(),
            r.Echeance?.UtcDateTime);
    }

    public async Task<ResultatProposerCentral> ProposerAsync(string adresse, string dossierId, string officineId, long employeId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(officineId, out var officine)) return new ResultatProposerCentral("format", null, null);
        var r = await PosterAsync<ProposerQaribCentralRequete, ProposerQaribCentralDto>(adresse, $"{Racine}/dossiers/{Uri.EscapeDataString(dossierId)}/proposer", new(officine, employeId), ct);
        return new ResultatProposerCentral(r.Statut, r.EtatComplement, r.AccordRequis);
    }

    public async Task<IReadOnlyList<ComplementCentral>> ComplementsAsync(string adresse, CancellationToken ct = default)
    {
        var r = await LireGetAsync<ComplementsQaribCentralDto>(adresse, Racine + "/complements", ct) ?? throw new ServeurCentralException("réponse du serveur central vide (compléments Tracodex Qarib)");
        return (r.Complements ?? []).Select(c => new ComplementCentral(c.ComplementId, c.Prenom, c.Etat, c.RecuLe.UtcDateTime, c.Echeance?.UtcDateTime,
            (c.Lignes ?? []).Select(l => new LigneComplementCentrale(l.Ligne, l.Libelle, l.Quantite, l.Cle)).ToList(), c.DossierId.ToString("D"))).ToList();
    }

    public async Task<ResultatReponseCentral> RepondreComplementAsync(string adresse, long complementId, bool confirme, string? motif, IReadOnlyList<LigneReponseCentrale>? lignes,
        long employeId, CancellationToken ct = default)
    {
        var r = await PosterAsync<RepondreComplementQaribRequete, RepondreComplementQaribCentralDto>(adresse, $"{Racine}/complements/{complementId}/repondre",
            new(confirme, motif, lignes?.Select(l => new LigneReponseQaribRequete(l.Ligne, l.ProduitId)).ToList(), employeId), ct);
        return new ResultatReponseCentral(r.Statut, r.EtatDossier);
    }

    public async Task<ActivationLueCentrale> LireActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default)
    {
        var r = await PosterAsync<ActivationQaribRequete, ActivationLueQaribCentralDto>(adresse, Racine + "/activation/lecture", new(jeton, employeId), ct);
        return new ActivationLueCentrale(r.Statut, r.Prenom, r.QuatreDerniers);
    }

    public async Task<ResultatActivationCentral> ConfirmerActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default)
    {
        var r = await PosterAsync<ActivationQaribRequete, StatutQaribCentralDto>(adresse, Racine + "/activation", new(jeton, employeId), ct);
        return new ResultatActivationCentral(r.Statut);
    }

    // ---- Retrait par code à la caisse et accusé d'effacement (lot E3) ----
    // Le code voyage dans le CORPS de la demande (jamais dans l'adresse) et n'est repris dans aucun message d'erreur.

    public async Task<RetraitOuvertCentral> OuvrirRetraitAsync(string adresse, string code, CancellationToken ct = default)
    {
        var r = await PosterAsync<RetraitOuvrirQaribRequete, RetraitOuvrirQaribCentralDto>(adresse, Racine + "/retrait/ouvrir", new(code), ct);
        return new RetraitOuvertCentral(r.Statut, r.ReservationId?.ToString("D"), r.Role, r.Prenom, r.ExpireLe?.UtcDateTime,
            (r.Lignes ?? []).Select(l => new LigneRetraitCentrale(l.Ligne, l.ProduitId, l.Quantite)).ToList());
    }

    public async Task<string> ConsommerRetraitAsync(string adresse, string reservationId, string reference, long employeId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(reservationId, out var reservation)) return "format";
        var r = await PosterAsync<RetraitConsommerQaribRequete, StatutQaribCentralDto>(adresse, Racine + "/retrait/consommer", new(reservation, reference, employeId), ct);
        return r.Statut;
    }

    public async Task<IReadOnlyList<string>> OrdresEffacementAsync(string adresse, CancellationToken ct = default)
    {
        var file = await LireGetAsync<FileQaribCentralDto>(adresse, Racine + "/file", ct) ?? throw new ServeurCentralException("réponse du serveur central vide (file Tracodex Qarib)");
        return (file.Elements ?? []).Where(e => e.Type == "effacement").Select(e => e.DossierId.ToString("D")).ToList();
    }

    public async Task<string> AccuserEffacementAsync(string adresse, string dossierId, CancellationToken ct = default)
    {
        var r = await PosterAsync<object, StatutQaribCentralDto>(adresse, $"{Racine}/dossiers/{Uri.EscapeDataString(dossierId)}/effacement", new { }, ct);
        return r.Statut;
    }

    // ---- Ticket de préparation et annulation sans encaissement (script central 096, 2026-12-05) ----

    public async Task<IReadOnlyList<ReservationCentrale>> ReservationsAsync(string adresse, string? dossierId, CancellationToken ct = default)
    {
        var chemin = dossierId is null ? $"{Racine}/reservations" : $"{Racine}/dossiers/{Uri.EscapeDataString(dossierId)}/reservations";
        var r = await LireGetAsync<ReservationsQaribCentralDto>(adresse, chemin, ct)
            ?? throw new ServeurCentralException("réponse du serveur central vide (réservations Tracodex Qarib)");
        return (r.Reservations ?? []).Select(x => new ReservationCentrale(x.ReservationId.ToString("D"), x.DossierId.ToString("D"), x.Role, x.Prenom, x.CodeFin, x.ExpireLe.UtcDateTime,
            (x.Lignes ?? []).Select(l => new LigneRetraitCentrale(l.Ligne, l.ProduitId, l.Quantite)).ToList())).ToList();
    }

    /// <summary>Réservations annulées ou échues (script central 101) : l'auteur de la fin pour le journal statistique ; le central ancien répond 404 (ServeurCentralException).</summary>
    public async Task<IReadOnlyList<ReservationTerminee>> ReservationsTermineesAsync(string adresse, DateTime? depuisUtc, CancellationToken ct = default)
    {
        var chemin = depuisUtc is { } d ? $"{Racine}/reservations/terminees?depuis={Uri.EscapeDataString(DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("O", System.Globalization.CultureInfo.InvariantCulture))}" : $"{Racine}/reservations/terminees";
        var r = await LireGetAsync<ReservationsTermineesQaribCentralDto>(adresse, chemin, ct)
            ?? throw new ServeurCentralException("réponse du serveur central vide (réservations terminées Tracodex Qarib)");
        return (r.Reservations ?? []).Select(x => new ReservationTerminee(x.ReservationId.ToString("D"), x.DossierId.ToString("D"), x.Etat, x.FinAuteur, x.FinEmploye, x.FinLe.UtcDateTime)).ToList();
    }

    public async Task<ResultatAnnulationCentral> AnnulerReservationAsync(string adresse, string reservationId, long employeId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(reservationId, out var reservation)) return new("format", null, null);
        var r = await PosterAsync<AnnulerReservationQaribRequete, AnnulerReservationQaribCentralDto>(adresse, $"{Racine}/reservations/{reservation:D}/annuler", new(employeId), ct);
        return new ResultatAnnulationCentral(r.Statut, r.EtatDossier, r.Suite);
    }

    private static string MessageJugement(string statut) => statut switch
    {
        "prise" => "Ce dossier est pris par un autre pharmacien.",
        "etat" => "Ce dossier n'est plus à juger (déjà jugé, passé au choix suivant ou annulé par le patient).",
        "inconnu" => "Ce dossier n'est plus connu du serveur central.",
        _ => "Le serveur central a refusé le jugement (forme invalide)."
    };

    private static string MessageLignes(string statut) => statut switch
    {
        "psychotrope" => "Un produit désigné est psychotrope ou sensible : Qarib ne traite pas cette ordonnance.",
        // Qarib ne donne jamais de prix (2026-12-13) : un central qui en exige encore n'est pas à jour (script central 137)
        "prix" => "Le serveur central n'est pas à jour (il attend encore un prix) : prévenez l'éditeur.",
        "etat" => "Ce dossier n'attend plus la désignation des lignes.",
        "inconnu" => "Ce dossier n'est plus connu du serveur central.",
        _ => "Le serveur central a refusé les lignes (forme invalide)."
    };
}
