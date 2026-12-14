using Pharma.Patient.Donnees;
using Pharma.Patient.Ordonnances;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Comptes;

/// <summary>
/// Sanctions appliquées au compte (plan T13, T14, D10). Appelées par le relais du central (lot Q2) avec le PSEUDONYME du compte : le central
/// décide (refus compté, signalement confirmé ou infirmé), ce service applique l'état et le blocage du numéro, et garde la trace des refus
/// (date + motif seulement). Rien ici ne reçoit ni ne journalise d'ordonnance, de produit ou de commentaire.
/// À VÉRIFIER (écart D10) : le plan fait calculer les refus au central ; la consigne du lot Q1 demande aussi les compteurs ici. Le comptage
/// est donc local, sur l'empreinte du numéro, avec les seuils du plan réglables ; le central peut garder le sien (même règle).
/// </summary>
public sealed class ServiceSanctions(DepotPatient depot, OptionsPatient options, TimeProvider horloge, ILogger<ServiceSanctions> journal)
{
    /// <summary>
    /// Enregistre un refus d'ordonnance. « illisible » ne compte pas ; les autres motifs comptent pour 1. Au 3e refus en 30 jours : rappel ;
    /// au 4e : dernier avertissement ; au 5e : compte clos et numéro bloqué 1 an. Codes : motif_inconnu (400), compte_inconnu (404).
    /// </summary>
    public async Task<Resultat<ResultatRefus>> EnregistrerRefusAsync(string pseudonyme, string? motif, DateTimeOffset? survenuLe, CancellationToken ct)
    {
        if (!MotifsRefus.Connu(motif)) return Resultat<ResultatRefus>.Echec(400, "motif_inconnu");
        var maintenant = horloge.GetUtcNow();
        var date = survenuLe is { } d && d < maintenant ? d : maintenant;
        var o = options.Sanctions;
        var resultat = await depot.TransactionAsync(async tx =>
        {
            await Carnet.NoterAsync(tx, Carnet.Origines.Relais, Carnet.Motifs.RefusOrdonnance, ct);
            var compte = await depot.CompteParPseudonymeAsync(pseudonyme, ct, tx, verrou: true);
            if (compte is null) return Resultat<ResultatRefus>.Echec(404, "compte_inconnu");
            // Un compte déjà clos ne reçoit plus de refus : le blocage est déjà posé
            if (compte.Etat == EtatsCompte.Clos) return Resultat<ResultatRefus>.Ok(new ResultatRefus(0, SuiteRefus.Aucune, null));
            await depot.AjouterMessageAsync(tx, compte.Id, "refus", motif, null, null, maintenant, ct);
            if (!MotifsRefus.EstCompte(motif!)) return Resultat<ResultatRefus>.Ok(new ResultatRefus(0, SuiteRefus.Aucune, null));

            await depot.AjouterRefusAsync(tx, compte.TelephoneEmpreinte, motif!, date, ct);
            var nombre = await depot.CompterRefusAsync(tx, compte.TelephoneEmpreinte, maintenant.AddDays(-o.PeriodeJours), ct);
            var suite = PolitiqueRefus.Evaluer(nombre, o);
            DateTimeOffset? fin = null;
            switch (suite)
            {
                case SuiteRefus.Rappel:
                    await depot.AjouterMessageAsync(tx, compte.Id, "rappel", null, o.SeuilCloture - nombre, null, maintenant, ct);
                    break;
                case SuiteRefus.DernierAvertissement:
                    await depot.AjouterMessageAsync(tx, compte.Id, "dernier_avertissement", null, o.SeuilCloture - nombre, null, maintenant, ct);
                    break;
                case SuiteRefus.Cloture:
                    fin = maintenant.AddDays(o.BlocageClotureJours);
                    await depot.ChangerEtatAsync(tx, compte.Id, EtatsCompte.Clos, maintenant, ct);
                    await depot.AjouterBlocageAsync(tx, compte.TelephoneEmpreinte, "cloture", maintenant, fin.Value, ct);
                    await depot.AjouterMessageAsync(tx, compte.Id, "cloture", motif, null, fin, maintenant, ct);
                    break;
            }
            return Resultat<ResultatRefus>.Ok(new ResultatRefus(nombre, suite, fin is { } f ? Textes.HeureAlgerie(f) : null));
        }, ct);
        if (resultat.Valeur is { Suite: SuiteRefus.Cloture }) journal.LogInformation("Compte clos : seuil de refus atteint");
        return resultat;
    }

    /// <summary>
    /// Réservation non retirée (annulée par le pharmacien ou échue), décidée et comptée au central (script central 096 : seuils, période et durée réglables par l'éditeur).
    /// Le service affiche au patient « réservation annulée : vous n'êtes pas venu la retirer », le rappel à l'ordre ou la suspension des réservations, et garde la suspension
    /// sous l'empreinte du numéro (le compte reste ouvert ; seules les nouvelles ordonnances sont refusées jusqu'à la fin). Rien ici ne compte : le central est le seul compteur.
    /// Codes : suite_inconnue (400), compte_inconnu (404). Idempotent sur la suspension (même fin).
    /// </summary>
    public async Task<Resultat<bool>> EnregistrerNonRetireeAsync(string pseudonyme, string? suite, int restants, DateTimeOffset? fin, CancellationToken ct)
    {
        if (!SuitesNonRetireeV1.Toutes.Contains(suite ?? "") || (suite == SuitesNonRetireeV1.Suspension && fin is null)) return Resultat<bool>.Echec(400, "suite_inconnue");
        var maintenant = horloge.GetUtcNow();
        return await depot.TransactionAsync(async tx =>
        {
            var compte = await depot.CompteParPseudonymeAsync(pseudonyme, ct, tx, verrou: true);
            if (compte is null) return Resultat<bool>.Echec(404, "compte_inconnu");
            await depot.AjouterMessageAsync(tx, compte.Id, "non_retiree", null, null, null, maintenant, ct);
            switch (suite)
            {
                case SuitesNonRetireeV1.Rappel:
                    await depot.AjouterMessageAsync(tx, compte.Id, "rappel_non_retiree", null, Math.Clamp(restants, 0, 100), null, maintenant, ct);
                    break;
                case SuitesNonRetireeV1.Suspension:
                    await depot.AjouterSuspensionReservationsAsync(tx, compte.TelephoneEmpreinte, maintenant, fin!.Value, ct);
                    await depot.AjouterMessageAsync(tx, compte.Id, "reservations_suspendues", null, null, fin, maintenant, ct);
                    break;
            }
            return Resultat<bool>.Ok(true);
        }, ct);
    }

    /// <summary>Suspension immédiate (signalement ouvert, T13) : un compte actif ou à activer devient suspendu ; déjà suspendu : sans effet.</summary>
    public async Task<Resultat<bool>> SuspendreAsync(string pseudonyme, CancellationToken ct)
    {
        var maintenant = horloge.GetUtcNow();
        return await depot.TransactionAsync(async tx =>
        {
            await Carnet.NoterAsync(tx, Carnet.Origines.Relais, Carnet.Motifs.Signalement, ct);
            var compte = await depot.CompteParPseudonymeAsync(pseudonyme, ct, tx, verrou: true);
            if (compte is null) return Resultat<bool>.Echec(404, "compte_inconnu");
            if (compte.Etat == EtatsCompte.Suspendu) return Resultat<bool>.Ok(true);
            if (compte.Etat == EtatsCompte.Clos) return Resultat<bool>.Echec(409, "etat_incompatible");
            await depot.ChangerEtatAsync(tx, compte.Id, EtatsCompte.Suspendu, maintenant, ct);
            await depot.AjouterMessageAsync(tx, compte.Id, "suspension", "signalement", null, null, maintenant, ct);
            return Resultat<bool>.Ok(true);
        }, ct);
    }

    /// <summary>Signalement confirmé par l'éditeur : compte clos et numéro bloqué 2 ans.</summary>
    public async Task<Resultat<DateTimeOffset>> ConfirmerSignalementAsync(string pseudonyme, CancellationToken ct)
    {
        var maintenant = horloge.GetUtcNow();
        var fin = maintenant.AddDays(options.Sanctions.BlocageSignalementJours);
        return await depot.TransactionAsync(async tx =>
        {
            await Carnet.NoterAsync(tx, Carnet.Origines.Relais, Carnet.Motifs.SignalementConfirme, ct);
            var compte = await depot.CompteParPseudonymeAsync(pseudonyme, ct, tx, verrou: true);
            if (compte is null) return Resultat<DateTimeOffset>.Echec(404, "compte_inconnu");
            await depot.ChangerEtatAsync(tx, compte.Id, EtatsCompte.Clos, maintenant, ct);
            await depot.AjouterBlocageAsync(tx, compte.TelephoneEmpreinte, "signalement", maintenant, fin, ct);
            await depot.AjouterMessageAsync(tx, compte.Id, "cloture", "signalement", null, fin, maintenant, ct);
            return Resultat<DateTimeOffset>.Ok(Textes.HeureAlgerie(fin));
        }, ct);
    }

    /// <summary>
    /// Signalement infirmé, ou révision acceptée (recours) : compte rétabli (actif), blocages du numéro levés. Un compte jamais activé
    /// (état « à activer ») n'est pas concerné.
    /// </summary>
    public async Task<Resultat<bool>> RetablirAsync(string pseudonyme, CancellationToken ct)
    {
        var maintenant = horloge.GetUtcNow();
        return await depot.TransactionAsync(async tx =>
        {
            await Carnet.NoterAsync(tx, Carnet.Origines.Relais, Carnet.Motifs.Retablissement, ct);
            var compte = await depot.CompteParPseudonymeAsync(pseudonyme, ct, tx, verrou: true);
            if (compte is null) return Resultat<bool>.Echec(404, "compte_inconnu");
            if (compte.Etat is not (EtatsCompte.Suspendu or EtatsCompte.Clos)) return Resultat<bool>.Echec(409, "etat_incompatible");
            await depot.LeverBlocagesAsync(tx, compte.TelephoneEmpreinte, maintenant, ct);
            await depot.ChangerEtatAsync(tx, compte.Id, EtatsCompte.Actif, maintenant, ct);
            await depot.AjouterMessageAsync(tx, compte.Id, "retablissement", null, null, null, maintenant, ct);
            return Resultat<bool>.Ok(true);
        }, ct);
    }
}

/// <summary>
/// Effacements périodiques (appelés chaque heure par EntretienPatient) : envois d'ordonnances jamais terminés, enveloppes de plus de 7 jours,
/// dossiers terminés conservés trop longtemps, événements du relais anciens, sessions échues, codes d'activation périmés, comptes jamais activés,
/// comptes clos dont le blocage est terminé (avec la trace des refus), blocages terminés, refus hors période, comptes inactifs depuis 2 ans
/// (avec un message 30 jours avant).
/// </summary>
public sealed class ServiceEntretien(DepotPatient depot, OptionsPatient options, TimeProvider horloge, ILogger<ServiceEntretien> journal)
{
    private const string BlocageActif = "b.levee_le IS NULL AND b.fin_le > @now";

    public async Task<ResumeEntretien> ExecuterAsync(CancellationToken ct)
    {
        var maintenant = horloge.GetUtcNow();
        var inact = options.Inactivite;

        // 1. Avertissement 30 jours avant la fermeture pour inactivité (une seule fois, effacé à la prochaine connexion)
        var avertis = await depot.ExecuterEntretienAsync(
            "WITH cibles AS (UPDATE compte SET inactivite_avertie_le = @now WHERE etat = 'actif' AND inactivite_avertie_le IS NULL "
            + "AND derniere_activite_le < @now - make_interval(days => @j) RETURNING id, derniere_activite_le) "
            + "INSERT INTO message_patient (compte_id, type, fin_le, cree_le) SELECT id, 'inactivite', derniere_activite_le + make_interval(days => " + inact.ComptesJours + "), @now FROM cibles",
            maintenant, inact.ComptesJours - inact.PreavisJours, ct);

        // 2. Comptes inactifs depuis la durée fixée : effacés (cascade : sessions, consentements, messages). Comme pour une suppression demandée par le patient, le
        //    central est prévenu dans la même instruction (élément « compte_supprime ») pour qu'il efface dossiers, enveloppes et réservations (décision du titulaire,
        //    2026-12-04) : le pseudonyme et les identifiants d'ordonnances seulement, jamais de téléphone.
        var inactifs = await depot.ExecuterEntretienAsync(
            "WITH cibles AS (SELECT id, pseudonyme FROM compte WHERE etat = 'actif' AND derniere_activite_le < @now - make_interval(days => @j) FOR UPDATE), "
            + "o AS (SELECT c.pseudonyme, array_agg(o.id) AS ids FROM cibles c JOIN ordonnance o ON o.compte_id = c.id AND o.statut <> 'en_envoi' GROUP BY c.pseudonyme), "
            + "i AS (INSERT INTO relais_sortant (type, contenu) SELECT 'compte_supprime', jsonb_build_object('type', 'compte_supprime', 'id', 0, 'pseudonyme', o.pseudonyme, "
            + "'ordonnanceIds', to_jsonb(o.ids)) FROM o RETURNING 1) "
            + "DELETE FROM compte WHERE id IN (SELECT id FROM cibles)", maintenant, inact.ComptesJours, ct, Carnet.Motifs.Inactivite);

        // 3. Comptes jamais activés
        var nonActives = await depot.ExecuterEntretienAsync(
            "DELETE FROM compte WHERE etat = 'a_activer' AND cree_le < @now - make_interval(days => @j)", maintenant, options.Activation.ComptesNonActivesJours, ct, Carnet.Motifs.JamaisActive);

        // 4. Comptes clos dont plus aucun blocage n'est actif : la clôture est terminée, le compte est effacé
        var clos = await depot.ExecuterEntretienAsync(
            "DELETE FROM compte c WHERE c.etat = 'clos' AND NOT EXISTS (SELECT 1 FROM blocage_numero b WHERE b.telephone_hmac = c.telephone_hmac AND " + BlocageActif + ")",
            maintenant, 0, ct, Carnet.Motifs.ClotureTerminee);

        // 5. Refus comptés : hors période et sans blocage de clôture actif (la trace reste pendant toute la clôture, effacée à sa fin)
        var refus = await depot.ExecuterEntretienAsync(
            "DELETE FROM refus_compte r WHERE r.survenu_le < @now - make_interval(days => @j) AND NOT EXISTS "
            + "(SELECT 1 FROM blocage_numero b WHERE b.telephone_hmac = r.telephone_hmac AND b.motif = 'cloture' AND " + BlocageActif + ")",
            maintenant, options.Sanctions.PeriodeJours, ct);

        // 6. Blocages terminés ou levés
        var blocages = await depot.ExecuterEntretienAsync("DELETE FROM blocage_numero WHERE fin_le <= @now OR levee_le IS NOT NULL", maintenant, 0, ct);
        //    Suspensions de réservations terminées (script 004)
        blocages += await depot.ExecuterEntretienAsync("DELETE FROM suspension_reservation WHERE fin_le <= @now", maintenant, 0, ct);

        // 7. Sessions échues ou révoquées, codes d'activation périmés (un jour de marge)
        var sessions = await depot.ExecuterEntretienAsync(
            "DELETE FROM session WHERE expire_le < @now - interval '1 day' OR revoque_le < @now - interval '1 day'", maintenant, 0, ct);
        var activations = await depot.ExecuterEntretienAsync(
            "DELETE FROM activation WHERE expire_le < @now - interval '1 day'", maintenant, 0, ct);

        // 8. Ordonnances (lot Q2) : envois jamais terminés effacés ; enveloppes de plus de 7 jours effacées (dossier « expire ») ; dossiers terminés oubliés
        var envoisIncomplets = await depot.ExecuterEntretienAsync(
            "DELETE FROM ordonnance WHERE statut = 'en_envoi' AND cree_le < @now - make_interval(hours => @j)", maintenant, options.Ordonnances.EnvoiIncompletHeures, ct, Carnet.Motifs.EnvoiIncomplet);
        var enveloppes = await depot.ExecuterEntretienAsync(
            "WITH p AS (UPDATE ordonnance SET statut = 'effacee', efface_le = @now WHERE statut = 'complete' AND efface_avant < @now RETURNING id), "
            + "v AS (UPDATE dossier_vue SET etat = 'expire', mis_a_jour_le = @now WHERE ordonnance_id IN (SELECT id FROM p) AND etat NOT IN (" + DepotOrdonnances.ListeTerminaux + ")), "
            + "s AS (DELETE FROM relais_sortant WHERE type = 'ordonnance' AND ordonnance_id IN (SELECT id FROM p)) "
            + "DELETE FROM ordonnance_morceau WHERE ordonnance_id IN (SELECT id FROM p)", maintenant, 0, ct, Carnet.Motifs.ConservationPhotos);
        var dossiers = await depot.ExecuterEntretienAsync(
            "DELETE FROM ordonnance o USING dossier_vue v WHERE v.ordonnance_id = o.id AND v.etat IN (" + DepotOrdonnances.ListeTerminaux + ") "
            + "AND v.mis_a_jour_le < @now - make_interval(days => @j)", maintenant, options.Ordonnances.VueConservationJours, ct, Carnet.Motifs.ConservationDossier);
        var evenements = await depot.ExecuterEntretienAsync("DELETE FROM relais_evenement WHERE traite_le < @now - interval '30 days'", maintenant, 0, ct);

        // 9. Premières demandes (version légère, 1f) : dépôts jamais terminés (le lien redevient utilisable s'il n'a pas expiré) ; demandes complètes
        //    jamais relevées, et liens échus, annulés, bloqués ou utilisés, après la durée de conservation (7 jours au plus)
        var demandes = await depot.ExecuterEntretienAsync(
            "WITH d AS (DELETE FROM demande_depot WHERE statut = 'en_envoi' AND cree_le < @now - make_interval(hours => @j) RETURNING lien_id) "
            + "UPDATE lien_demande SET etat = 'actif', change_le = @now WHERE id IN (SELECT lien_id FROM d) AND etat = 'en_depot'", maintenant, options.Demandes.DepotIncompletHeures, ct, Carnet.Motifs.DepotDemandeIncomplet);
        demandes += await depot.ExecuterEntretienAsync(
            "DELETE FROM demande_depot WHERE statut = 'complete' AND complete_le < @now - make_interval(days => @j)", maintenant, options.Demandes.ConservationJours, ct, Carnet.Motifs.ConservationDemande);
        demandes += await depot.ExecuterEntretienAsync(
            "DELETE FROM lien_demande WHERE (expire_le < @now - make_interval(days => @j)) "
            + "OR (etat IN ('annule', 'bloque', 'utilise') AND change_le < @now - make_interval(days => @j) AND NOT EXISTS (SELECT 1 FROM demande_depot d WHERE d.lien_id = lien_demande.id))",
            maintenant, options.Demandes.ConservationJours, ct, Carnet.Motifs.ConservationDemande);
        if (demandes > 0) journal.LogInformation("Entretien : {Demandes} premières demandes ou liens effacés", demandes);

        // 10. Carnet des opérations (script 009) : purge des lignes échues, sans effet tant que l'administrateur ne l'a pas activée
        var carnet = await depot.PurgerCarnetAsync(ct);
        if (carnet > 0) journal.LogInformation("Entretien : {Lignes} lignes échues du carnet des opérations purgées", carnet);

        var resume = new ResumeEntretien(avertis, inactifs, nonActives, clos, refus, blocages, sessions, activations, envoisIncomplets, enveloppes, dossiers, evenements);
        journal.LogInformation("Entretien : {Avertis} avertis, {Inactifs} inactifs, {NonActives} non activés, {Clos} clos effacés, {Refus} refus, {Blocages} blocages, {Sessions} sessions, {Activations} codes, "
            + "{Envois} envois incomplets, {Enveloppes} enveloppes périmées, {Dossiers} dossiers terminés, {Evenements} événements du relais",
            avertis, inactifs, nonActives, clos, refus, blocages, sessions, activations, envoisIncomplets, enveloppes, dossiers, evenements);
        return resume;
    }
}

public sealed record ResumeEntretien(int Avertis, int ComptesInactifs, int ComptesNonActives, int ComptesClos, int Refus, int Blocages, int Sessions, int Activations,
    int EnvoisIncomplets = 0, int EnveloppesPerimees = 0, int DossiersTermines = 0, int EvenementsRelais = 0);
