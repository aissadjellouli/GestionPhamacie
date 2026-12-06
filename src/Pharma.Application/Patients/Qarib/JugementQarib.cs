using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Patients.Qarib;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (lot L1) : file, prise, ouverture de la photo, jugement, signalement ----
// Le central tient le dossier (D1). L'officine garde l'enveloppe chiffrée, la déchiffre en mémoire pour le pharmacien qui a pris la demande, et
// prévient le central de son jugement. Aucune photo, aucun produit rattaché à un patient dans les journaux.

/// <summary>File des ordonnances (droit « patients.consulter ») : page filtrée par état, de la plus récente à la plus ancienne.</summary>
public sealed class ListerFileQarib(IQaribDepot depot, IPermissionService droits)
{
    public async Task<Page<DemandeQarib>> ExecuterAsync(string? etat, DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsConsulter, "voir les ordonnances Tracodex Qarib", ct);
        if (etat is not null && !RegleQarib.Etats.Contains(etat)) throw new RegleMetierException("État de demande inconnu.", "etat");
        return await depot.ListerAsync(etat, page, ct);
    }

    /// <summary>
    /// Vrai si un AUTRE employé est en train de décliner cette ordonnance (retenue de refus de 10 minutes non échue) : la file n'offre alors ni « Juger » ni « Décliner ».
    /// Celui qui décline garde son écran normal. Calculé ici avec l'horloge, sans rien changer en base.
    /// </summary>
    public static bool DeclineParUnCollegue(DemandeQarib d, long utilisateurId, DateTime maintenantUtc) =>
        PrendreDemandeQarib.DeclinaisonEnCours(d, maintenantUtc) && d.PrisParId != utilisateurId;

    public async Task<DemandeQarib?> LireAsync(string dossierId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsConsulter, "voir les ordonnances Tracodex Qarib", ct);
        return RegleQarib.DossierIdValide(dossierId) ? await depot.LireAsync(dossierId, ct) : null;
    }
}

/// <summary>Prise de la demande par un pharmacien (verrou de 15 minutes) : un seul pharmacien à la fois ouvre la photo.</summary>
public sealed class PrendreDemandeQarib(IQaribDepot depot, IPermissionService droits, IHorloge horloge, ISignauxCaisse? signaux = null)
{
    public const string RefusInconnue = "Demande introuvable (déjà effacée ?).";
    public const string RefusDeclinaisonEnCours = "Un collègue est en train de décliner cette ordonnance.";

    /// <summary>
    /// Vrai si la demande est retenue par un refus à la réception (<see cref="DeclinerDemandeQarib"/>) : l'état stocké reste « à juger » mais une prise non échue est posée
    /// (une vraie prise passe l'état à « prise »). Sert seulement à choisir le message montré à un collègue.
    /// </summary>
    public static bool DeclinaisonEnCours(DemandeQarib d, DateTime maintenantUtc) =>
        d.Etat == RegleQarib.EtatAJuger && d.PriseJusquaUtc is { } jusqua && jusqua > maintenantUtc;

    public async Task<ResultatPrise> ExecuterAsync(string dossierId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsJuger, "prendre une ordonnance Tracodex Qarib", ct);
        var d = RegleQarib.DossierIdValide(dossierId) ? await depot.LireAsync(dossierId, ct) : null;
        if (d is null || d.Etat == RegleQarib.EtatEffacee) throw new RegleMetierException(RefusInconnue);
        var r = await depot.PrendreAsync(dossierId, utilisateurId, RegleQarib.PriseMinutes, horloge.MaintenantUtc, ct);
        if (r.Accordee) signaux?.Signaler(SortesSignal.QaribFile);
        return r;
    }

    public async Task<bool> RelacherAsync(string dossierId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsJuger, "rendre une ordonnance Tracodex Qarib", ct);
        var ok = RegleQarib.DossierIdValide(dossierId) && await depot.RelacherAsync(dossierId, utilisateurId, ct);
        if (ok) signaux?.Signaler(SortesSignal.QaribFile);
        return ok;
    }
}

/// <summary>Pages déchiffrées, rendues au poste seulement (en mémoire : jamais écrites, jamais mises en cache).</summary>
public sealed record OrdonnanceOuverte(string DossierId, string Pseudonyme, string Prenom, IReadOnlyList<PageOrdonnance> Pages);

/// <summary>
/// Ouverture de la photo (droit « patients.juger », demande prise par cet employé) : déchiffrement en mémoire avec la clé privée de l'officine,
/// entrée au journal des ouvertures (qui, quand, quel poste) AVANT de rendre les pages. Enveloppe refusée : message clair, aucun contenu.
/// </summary>
public sealed class OuvrirOrdonnanceQarib(IQaribDepot depot, IMagasinCleQarib magasin, IPermissionService droits, IHorloge horloge)
{
    public const string RefusPrise = "Prenez d'abord la demande : un seul pharmacien à la fois ouvre la photo.";
    public const string RefusEffacee = "La photo est déjà effacée.";
    public const string RefusCle = "La clé de cette ordonnance n'est plus sur ce serveur : refusez-la comme illisible.";
    public const string RefusEnveloppe = "La photo ne peut pas être déchiffrée (enveloppe refusée) : refusez-la comme illisible.";

    public async Task<OrdonnanceOuverte> ExecuterAsync(string dossierId, string? poste, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsJuger, "ouvrir une ordonnance Tracodex Qarib", ct);
        if (!RegleQarib.DossierIdValide(dossierId) || await depot.LireAsync(dossierId, ct) is not { } d) throw new RegleMetierException(PrendreDemandeQarib.RefusInconnue);
        if (!await depot.PriseParAsync(dossierId, utilisateurId, horloge.MaintenantUtc, ct))
            throw new RegleMetierException(PrendreDemandeQarib.DeclinaisonEnCours(d, horloge.MaintenantUtc) ? PrendreDemandeQarib.RefusDeclinaisonEnCours : RefusPrise);
        if (await depot.LireEnveloppeAsync(dossierId, ct) is not { } e) throw new RegleMetierException(RefusEffacee);
        if (!magasin.Existe(e.CleId)) throw new RegleMetierException(RefusCle);
        ContenuOrdonnance contenu;
        try { contenu = magasin.Dechiffrer(e.CleId, e.Enveloppe); }
        catch (EnveloppeInvalideException) { throw new RegleMetierException(RefusEnveloppe); }
        await depot.EcrireOuvertureAsync(dossierId, utilisateurId, NomPosteJournal(poste), "ouverture", ct);
        return new OrdonnanceOuverte(dossierId, d.Pseudonyme, d.Prenom, contenu.Pages);
    }

    internal static string? NomPosteJournal(string? poste) =>
        poste is { Length: >= 1 and <= 64 } && !poste.Any(c => char.IsControl(c) || c is '<' or '>') ? poste : null;
}

/// <summary>Ligne proposée par le pharmacien (produit du catalogue, quantité, en stock ou non, prix de cette officine).</summary>
public sealed record LigneProposee(long ProduitId, int Quantite, bool EnStock, decimal? Prix);

/// <summary>Résultat du contrôle des lignes : produits psychotropes ou sensibles repérés. Basculer = refuser l'ordonnance entière (T5, D6).</summary>
public sealed record ControleLignes(bool Basculer, IReadOnlyList<ClasseProduitQarib> Sensibles, IReadOnlyList<ClasseProduitQarib>? Lues = null)
{
    public static readonly ControleLignes Aucun = new(false, []);
}

/// <summary>
/// Contrôle psychotrope ou sensible (décision D6) : la colonne <c>produit.classe</c> (psychotrope ou stupéfiant, registre des psychotropes) ou
/// <c>produit.sensible</c> classe le produit désigné. Un seul produit classé suffit : l'ordonnance entière bascule en jugement « psychotrope ».
/// </summary>
public sealed class ControlerLignesQarib(IClasseProduitsQarib classes, IPermissionService droits)
{
    public async Task<ControleLignes> ExecuterAsync(IReadOnlyList<LigneProposee>? lignes, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsJuger, "désigner les produits d'une ordonnance Tracodex Qarib", ct);
        return await ControlerAsync(Verifier(lignes), classes, ct);
    }

    internal static IReadOnlyList<LigneProposee> Verifier(IReadOnlyList<LigneProposee>? lignes)
    {
        if (lignes is null or { Count: 0 }) throw new RegleMetierException("Désignez au moins un produit.", "lignes");
        if (lignes.Count > RegleQarib.LignesMax) throw new RegleMetierException($"Au plus {RegleQarib.LignesMax} lignes.", "lignes");
        if (lignes.Select(l => l.ProduitId).Distinct().Count() != lignes.Count) throw new RegleMetierException("Un produit ne figure qu'une fois : cumulez les quantités.", "lignes");
        foreach (var l in lignes)
        {
            if (l.ProduitId <= 0) throw new RegleMetierException("Produit invalide.", "lignes");
            if (l.Quantite is < 1 or > RegleQarib.QuantiteMax) throw new RegleMetierException($"Quantité de 1 à {RegleQarib.QuantiteMax}.", "lignes");
            if (l.Prix is < 0 or > 100_000_000m) throw new RegleMetierException("Prix invalide.", "lignes");
        }
        return lignes;
    }

    internal static async Task<ControleLignes> ControlerAsync(IReadOnlyList<LigneProposee> lignes, IClasseProduitsQarib classes, CancellationToken ct)
    {
        var lues = await classes.LireAsync(lignes.Select(l => l.ProduitId).ToList(), ct);
        if (lues.Count != lignes.Count) throw new RegleMetierException("Un produit désigné est introuvable dans le catalogue.", "lignes");
        var sensibles = lues.Where(p => RegleQarib.PsychotropeOuSensible(p.Classe, p.Sensible)).ToList();
        return new ControleLignes(sensibles.Count > 0, sensibles, lues);
    }
}

/// <summary>Résultat d'un jugement : Ok, CentralIndisponible (rien n'a changé) ; PhotoEffacee et CentralPrevenu pour un refus.</summary>
public sealed record ResultatJugementQarib(string Statut, bool PhotoEffacee, bool CentralPrevenu, string? Motif = null)
{
    public const string Ok = "ok", CentralIndisponible = "central_indisponible";
}

/// <summary>
/// Jugement de l'ordonnance par le pharmacien qui l'a prise (droit « patients.juger ») : conforme (lignes désignées et contrôlées) ou non conforme
/// (motif de la liste fermée). Conforme avec un produit psychotrope ou sensible : REFUSÉ par le serveur, le poste bascule en « psychotrope » (D6).
/// Psychotrope ou sensible : confirmation exigée, photo effacée TOUT DE SUITE ici (avant l'appel au central, jamais perdue en route). Autres refus :
/// le central est prévenu d'abord (rien ne change ici s'il ne répond pas), puis la photo est effacée. Journal « patient_jugement » sans produit.
/// </summary>
public sealed class JugerDemandeQarib(IQaribDepot depot, IClasseProduitsQarib classes, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client,
    IPermissionService droits, IHorloge horloge, ISignauxCaisse? signaux = null, IStockReserveQarib? stock = null, IClientQaribReservations? reservations = null,
    ITraceErreurs? trace = null, IAlertesTitulaire? alertes = null)
{
    public const string Action = "patient_jugement";
    public const string RefusConfirmation = "Confirmez le refus « psychotrope ou sensible » : la photo sera effacée tout de suite.";
    public const string RefusBascule = "Un produit désigné est psychotrope ou sensible : Qarib ne traite pas cette ordonnance. Jugez-la « psychotrope ou sensible ».";

    public async Task<ResultatJugementQarib> ExecuterAsync(string dossierId, bool conforme, string? motif, IReadOnlyList<LigneProposee>? lignes, bool confirme,
        long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsJuger, "juger une ordonnance Tracodex Qarib", ct);
        var d = await DemandePriseAsync(depot, dossierId, utilisateurId, horloge, ct);

        if (conforme)
        {
            var verifiees = ControlerLignesQarib.Verifier(lignes);
            var controle = await ControlerLignesQarib.ControlerAsync(verifiees, classes, ct);
            if (controle.Basculer) throw new RegleMetierException(RefusBascule, "lignes");
            var noms = (controle.Lues ?? []).ToDictionary(p => p.Id, p => p.Nom);
            // Prix annoncé au patient SHP INCLUS (décision du titulaire du 2026-12-05) : le pharmacien saisit le prix hors SHP, le SHP du produit est ajouté ici
            var shp = (controle.Lues ?? []).ToDictionary(p => p.Id, p => Pharma.Domain.Achats.RegleShp.ParBoite(p.Classe));
            if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(ResultatJugementQarib.CentralIndisponible, false, false, CentralVitrine.NonActivee);

            // Nouvel essai après un échec : le central a peut-être déjà accepté le jugement (patient prévenu). S'il reste une trace d'un essai précédent (une mise de côté de ce
            // dossier, quel que soit son état), sa réservation pour ce dossier est lue AVANT toute écriture : si elle existe, elle est reliée à la mise de côté (reprise si la relève
            // l'avait annulée, avec contrôle du stock libre) et le jugement se termine comme un succès (jamais renvoyé) ; sinon la mise de côté provisoire non reliée d'un essai
            // précédent est supprimée, SAUF si elle a été modifiée depuis moins de 15 minutes (le central peut encore traiter l'envoi : le nouvel essai la met à jour).
            // Sans trace d'essai précédent, le central n'est pas interrogé. Lecture en échec : rien n'est libéré.
            if (stock is not null && reservations is not null && await stock.MiseDeCoteExisteAsync(dossierId, ct))
            {
                IReadOnlyList<ReservationAMiroiter> existantes;
                try
                {
                    existantes = RegleStockReserveQarib.Miroir((await reservations.ReservationsAsync(adresse, dossierId, ct)).Where(r => r.DossierId == dossierId).ToList());
                }
                catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } m) { return new(ResultatJugementQarib.CentralIndisponible, false, false, m); }
                if (existantes.Count > 0)
                {
                    await stock.MiroiterAsync(existantes, listeComplete: false, ct);
                    await VerifierReliureAsync(stock, existantes, dossierId, ct);
                    await depot.MarquerConformeAsync(dossierId, utilisateurId, Journal(dossierId, d, RegleQarib.Conforme, null, verifiees.Count), ct);
                    signaux?.Signaler(SortesSignal.QaribFile);
                    return new(ResultatJugementQarib.Ok, false, true);
                }
                await stock.LibererNonTransmiseSaufRecenteAsync(dossierId, RegleStockReserveQarib.DelaiProvisoireIncertain, ct);
            }

            // Script 215 : « J'ai » est décidé ici par le stock LIBRE, jamais d'après le seul poste. Mise de côté AVANT de prévenir le central (décision du titulaire du
            // 2026-12-05) : le patient n'est jamais annoncé « en stock » pour une boîte vendue entre-temps au comptoir. MettreDeCoteAsync relit le stock libre sous verrou
            // (sa propre mise de côté active comptant comme libre) et rend les quantités réellement retenues ; une ligne non couverte part « à compléter dans une autre officine ».
            if (stock is not null && RegleStockReserveQarib.AMettreDeCote(verifiees) is { Count: > 0 } aMettre)
                verifiees = RegleStockReserveQarib.AppliquerStock(verifiees,
                    await stock.MettreDeCoteAsync(dossierId, aMettre, horloge.MaintenantUtc + RegleStockReserveQarib.DelaiProvisoire, ct));
            try
            {
                await client.EnvoyerJugementAsync(adresse, new JugementCentral(dossierId, RegleQarib.Conforme, null,
                    verifiees.Select(l => new LigneJugee(l.ProduitId, l.Quantite, l.EnStock, l.Prix is { } p && l.EnStock ? p + shp.GetValueOrDefault(l.ProduitId) : l.Prix, noms.GetValueOrDefault(l.ProduitId))).ToList(), utilisateurId), ct);
            }
            catch (Exception e)
            {
                // Jugement certainement NON reçu (central qui refuse, connexion ou TLS impossibles) : la mise de côté provisoire non reliée est rendue à la vente.
                // Quand la lecture des réservations est branchée, elle a été faite plus haut et le central n'avait pas de réservation pour ce dossier au début de cet
                // essai : rien de déjà accepté n'est libéré (une ligne reliée à une réservation n'est jamais touchée, de toute façon).
                // Réception incertaine (délai dépassé, réponse coupée) : le central a pu accepter et annoncer « en stock » au patient ; la mise de côté provisoire est
                // gardée (reliée à la prochaine lecture des réservations, ou à la relève), avec une date limite COURTE pour ne pas bloquer les boîtes à la caisse.
                if (stock is not null)
                {
                    try
                    {
                        if (JugementCertainementNonRecu(e)) await stock.LibererNonTransmiseAsync(dossierId, CancellationToken.None);
                        else await stock.RaccourcirProvisoireAsync(dossierId, horloge.MaintenantUtc + RegleStockReserveQarib.DelaiProvisoireIncertain, CancellationToken.None);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // Base indisponible : la date limite provisoire rendra la boîte ; l'erreur du central reste celle rapportée
                        trace?.Erreur("Mise de côté Qarib non libérée ou non raccourcie après un échec du jugement (la date limite la rendra)", ex);
                    }
                }
                if (CentralVitrine.Motif(e, ct) is { } m) return new(ResultatJugementQarib.CentralIndisponible, false, false, m);
                throw;
            }
            await depot.MarquerConformeAsync(dossierId, utilisateurId, Journal(dossierId, d, RegleQarib.Conforme, null, verifiees.Count), ct);
            await RelierReservationAsync(adresse, dossierId, ct);
            signaux?.Signaler(SortesSignal.QaribFile);
            return new(ResultatJugementQarib.Ok, false, true);
        }

        return await RefuserAsync(dossierId, motif, confirme, utilisateurId, d, ct);
    }

    /// <summary>
    /// Vrai seulement si le central n'a certainement pas reçu le jugement : il a répondu par un refus (code 4xx), ou la connexion n'a pas pu s'établir
    /// (nom introuvable, connexion refusée, négociation TLS échouée : tout cela précède l'envoi de la requête). Une erreur de connexion qui enveloppe une
    /// erreur d'entrée-sortie (coupure en cours d'écriture) reste incertaine. Un délai de connexion dépassé n'est PAS classé ici : .NET le rend comme un délai de
    /// requête (annulation avec délai dépassé), indiscernable du délai total de la requête ; il reste « incertain » (mise de côté gardée à date limite courte).
    /// </summary>
    public static bool JugementCertainementNonRecu(Exception e) => e switch
    {
        ServeurCentralException { CodeHttp: >= 400 and < 500 } => true,
        RegleMetierException => true,
        System.Net.Http.HttpRequestException { HttpRequestError: System.Net.Http.HttpRequestError.SecureConnectionError or System.Net.Http.HttpRequestError.NameResolutionError } => true,
        System.Net.Http.HttpRequestException { HttpRequestError: System.Net.Http.HttpRequestError.ConnectionError, InnerException: not System.IO.IOException } => true,
        _ => false
    };

    /// <summary>
    /// Après la liaison d'une réservation déjà acceptée par le central : chaque produit doit avoir une mise de côté ACTIVE reliée. Sinon (provisoire annulée par la relève, ou jamais
    /// créée), les mises de côté non reliées annulées sont supprimées et le dossier est remis de côté avec contrôle du stock libre ; un produit que le stock ne couvre plus est
    /// signalé au titulaire (aucune donnée de patient). Le jugement reste un succès : le central l'a accepté et le patient est prévenu.
    /// </summary>
    private async Task VerifierReliureAsync(IStockReserveQarib stock, IReadOnlyList<ReservationAMiroiter> existantes, string dossierId, CancellationToken ct)
    {
        var reliees = await stock.ProduitsReliesActifsAsync(dossierId, ct);
        var lignes = existantes.SelectMany(r => r.Lignes).GroupBy(l => l.ProduitId).Select(g => new LigneAMettreDeCote(g.Key, g.Sum(l => l.Quantite))).ToList();
        if (lignes.All(l => reliees.Contains(l.ProduitId))) return;
        await stock.LibererNonTransmiseSaufRecenteAsync(dossierId, RegleStockReserveQarib.DelaiProvisoireIncertain, ct);
        // Toutes les lignes de la réservation (jamais seulement les manquantes : un produit absent de la liste rendue serait annulé), puis liaison à la vraie date limite
        var retenues = await stock.MettreDeCoteAsync(dossierId, lignes, horloge.MaintenantUtc + RegleStockReserveQarib.DelaiProvisoire, ct);
        await stock.MiroiterAsync(existantes, listeComplete: false, ct);
        var nonCouverts = lignes.Count(l => !retenues.ContainsKey(l.ProduitId));
        if (nonCouverts > 0 && alertes is not null)
        {
            try { await alertes.SurveillanceAsync(RegleStockReserveQarib.AlerteStockInsuffisant(nonCouverts), true, CancellationToken.None); }
            catch (Exception e) when (e is not OperationCanceledException) { trace?.Erreur("Alerte Qarib (stock insuffisant au nouvel essai) non envoyée", e); }
        }
    }

    /// <summary>Script 215 : ce que le pharmacien a est retiré de la vente tout de suite (date limite provisoire), puis relié à la réservation
    /// du central (code et vraie date limite) ; si le central ne répond pas, la liaison se fait à la prochaine lecture des réservations.</summary>
    private async Task RelierReservationAsync(string adresse, string dossierId, CancellationToken ct)
    {
        if (stock is null || reservations is null) return;
        try { await stock.MiroiterAsync(RegleStockReserveQarib.Miroir(await reservations.ReservationsAsync(adresse, dossierId, ct)), listeComplete: false, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is not null)
        {
            // Central injoignable : la liaison se fera à la prochaine lecture ou à la relève
            trace?.Erreur("Réservation Qarib non reliée à la mise de côté après le jugement (liaison à la relève)", e);
        }
    }

    private async Task<ResultatJugementQarib> RefuserAsync(string dossierId, string? motif, bool confirme, long utilisateurId, DemandeQarib d, CancellationToken ct)
    {
        if (motif is null || !RegleQarib.MotifsRefus.Contains(motif)) throw new RegleMetierException("Choisissez le motif du refus.", "motif");
        if (motif == RegleQarib.MotifPsychotrope)
        {
            if (!confirme) throw new RegleMetierException(RefusConfirmation, "confirme");
            // Photo effacée d'abord : le refus psychotrope ne dépend d'aucun réseau
            await depot.RefuserAsync(dossierId, utilisateurId, motif, Journal(dossierId, d, RegleQarib.NonConforme, motif, 0), ct);
            signaux?.Signaler(SortesSignal.QaribFile);
            var prevenu = await PrevenirAsync(sync, certificat, client, horloge, new JugementCentral(dossierId, RegleQarib.NonConforme, motif, null, utilisateurId), ct);
            if (prevenu) await AccuserEffacementAsync(sync, certificat, client, horloge, dossierId, ct);
            return new(ResultatJugementQarib.Ok, true, prevenu);
        }

        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } central) return new(ResultatJugementQarib.CentralIndisponible, false, false, CentralVitrine.NonActivee);
        try { await client.EnvoyerJugementAsync(central, new JugementCentral(dossierId, RegleQarib.NonConforme, motif, null, utilisateurId), ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } m) { return new(ResultatJugementQarib.CentralIndisponible, false, false, m); }
        await depot.RefuserAsync(dossierId, utilisateurId, motif, Journal(dossierId, d, RegleQarib.NonConforme, motif, 0), ct);
        signaux?.Signaler(SortesSignal.QaribFile);
        await AccuserEffacementAsync(sync, certificat, client, horloge, dossierId, ct);
        return new(ResultatJugementQarib.Ok, true, true);
    }

    /// <summary>
    /// Accusé d'effacement envoyé tout de suite après l'effacement de la photo ici. Sans réponse du central, rien n'est perdu : il rend l'ordre d'effacement à chaque
    /// relève (ReleverQarib) et l'accusé repart alors. Jamais bloquant, jamais d'erreur remontée au pharmacien.
    /// </summary>
    internal static async Task AccuserEffacementAsync(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IHorloge horloge, string dossierId, CancellationToken ct)
    {
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return;
        try { await client.AccuserEffacementAsync(adresse, dossierId, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is not null) { return; }   // central injoignable : l'ordre d'effacement sera rendu à la relève
    }

    internal static async Task<DemandeQarib> DemandePriseAsync(IQaribDepot depot, string dossierId, long utilisateurId, IHorloge horloge, CancellationToken ct)
    {
        if (!RegleQarib.DossierIdValide(dossierId) || await depot.LireAsync(dossierId, ct) is not { } d || d.Etat == RegleQarib.EtatEffacee)
            throw new RegleMetierException(PrendreDemandeQarib.RefusInconnue);
        if (!await depot.PriseParAsync(dossierId, utilisateurId, horloge.MaintenantUtc, ct))
            throw new RegleMetierException(PrendreDemandeQarib.DeclinaisonEnCours(d, horloge.MaintenantUtc) ? PrendreDemandeQarib.RefusDeclinaisonEnCours : OuvrirOrdonnanceQarib.RefusPrise);
        return d;
    }

    internal static async Task<bool> PrevenirAsync(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IHorloge horloge, JugementCentral j, CancellationToken ct)
    {
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return false;
        try { await client.EnvoyerJugementAsync(adresse, j, ct); return true; }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is not null) { return false; }
    }

    private static JournalDansTransaction Journal(string dossierId, DemandeQarib d, string jugement, string? motif, int lignes) =>
        new(Action, "patient_ordonnance_locale", null, new Dictionary<string, object?>
        {
            ["dossier"] = dossierId, ["rang_choix"] = d.RangChoix, ["jugement"] = jugement, ["motif"] = motif, ["lignes"] = lignes, ["compte"] = motif is not null && RegleQarib.MotifCompte(motif)
        }, Permissions.PatientsJuger);
}

/// <summary>
/// Signalement d'une ordonnance (droit « patients.signaler », demande prise par l'employé) : motif de la liste fermée, commentaire de 500
/// caractères au plus (jamais de donnée de santé : le poste avertit « ne recopiez pas l'ordonnance »). Le central est prévenu d'abord ; la photo est
/// ensuite effacée ici. Journal « patient_signalement » : motif et longueur du commentaire seulement.
/// </summary>
public sealed class SignalerDemandeQarib(IQaribDepot depot, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IPermissionService droits,
    IHorloge horloge, ISignauxCaisse? signaux = null)
{
    public const string Action = "patient_signalement";

    public async Task<ResultatJugementQarib> ExecuterAsync(string dossierId, string? motif, string? commentaire, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsSignaler, "signaler une ordonnance Tracodex Qarib", ct);
        if (motif is null || !RegleQarib.MotifsSignalement.Contains(motif)) throw new RegleMetierException("Choisissez le motif du signalement.", "motif");
        var texte = commentaire?.Trim();
        if (texte is { Length: > RegleQarib.CommentaireSignalementMax }) throw new RegleMetierException($"Le commentaire est de {RegleQarib.CommentaireSignalementMax} caractères au plus.");
        if (texte is not null && texte.Any(c => char.IsControl(c) && c is not '\n' and not '\r' || c is '<' or '>')) throw new RegleMetierException("Le commentaire contient un caractère interdit.");
        if (string.IsNullOrEmpty(texte)) texte = null;
        var d = await JugerDemandeQarib.DemandePriseAsync(depot, dossierId, utilisateurId, horloge, ct);

        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(ResultatJugementQarib.CentralIndisponible, false, false, CentralVitrine.NonActivee);
        try { await client.SignalerAsync(adresse, dossierId, motif, texte, utilisateurId, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } m) { return new(ResultatJugementQarib.CentralIndisponible, false, false, m); }
        // Un signalement vaut refus « falsification » (compté, photo effacée partout, T13 et T14)
        await depot.RefuserAsync(dossierId, utilisateurId, RegleQarib.MotifFalsification, new JournalDansTransaction(Action, "patient_ordonnance_locale", null,
            new Dictionary<string, object?> { ["dossier"] = dossierId, ["rang_choix"] = d.RangChoix, ["motif"] = motif, ["commentaire_longueur"] = texte?.Length ?? 0 },
            Permissions.PatientsSignaler), ct, parSignalement: true);
        signaux?.Signaler(SortesSignal.QaribFile);
        await JugerDemandeQarib.AccuserEffacementAsync(sync, certificat, client, horloge, dossierId, ct);
        return new(ResultatJugementQarib.Ok, true, true);
    }
}
