using System.Globalization;
using Pharma.Shared;

namespace Pharma.Desktop.Services;

/// <summary>
/// Pastille de la barre d'état : libellé court, niveau (null : à traiter, gris ; « attention » : orange ; « anormal » : rouge), écran ouvert
/// par un clic (null : texte simple, l'employé n'a pas le droit de l'ouvrir), infobulle.
/// </summary>
public sealed record Pastille(string Cle, string Libelle, string? Niveau, string? Lien, string? Titre = null);

/// <summary>
/// Ce que sait le poste au moment de dessiner la barre. Les dates reçues du serveur sont converties en heure locale ; Maintenant est l'heure
/// locale du poste. SecondesAvantDeconnexion : temps restant avant la déconnexion automatique (null : pas de déconnexion automatique).
/// Message : message du titulaire à distance encore affichable (reste du lot S7.3), lu par le serveur.
/// </summary>
public sealed record EtatBarre(bool ServeurJoignable, DateTime Maintenant, Func<string, bool> Droit, EtatPosteDto? Poste = null,
    EtatLiaisonsPosteDto? Liaisons = null, CompteursBarreDto? Compteurs = null, int? SecondesAvantDeconnexion = null, string? ErreurImprimante = null,
    MessageCentralDto? Message = null, RappelGardeDto? Garde = null, IReadOnlyList<SaisonSuivieDto>? Saisons = null, int? QaribAJuger = null,
    PacksOffreDto? Offre = null, EtatSecuriteBaseDto? SecuriteBase = null);

/// <summary>
/// Pastilles à dessiner. Regroupe : au moins une pastille orange ou rouge est affichée, les pastilles grises passent dans « À traiter (N) »
/// (avec les anomalies au-delà de <see cref="PastillesBarre.AnomaliesVisiblesMax"/>). NiveauGroupe : niveau le plus grave de la liste,
/// repris par le bouton « À traiter » (une anomalie rangée dans la liste reste signalée).
/// </summary>
public sealed record AffichageBarre(IReadOnlyList<Pastille> Visibles, IReadOnlyList<Pastille> ATraiter)
{
    public bool Regroupe => ATraiter.Count > 0;
    public string? NiveauGroupe => ATraiter.Any(p => p.Niveau == PastillesBarre.Anormal) ? PastillesBarre.Anormal
        : ATraiter.Any(p => p.Niveau == PastillesBarre.Attention) ? PastillesBarre.Attention : null;
}

/// <summary>
/// Règles de la barre d'état (maquette validée le 2026-11-21) : une pastille seulement s'il y a une information, cliquable vers l'écran
/// concerné pour qui a le droit de l'ouvrir ; pastilles techniques (central, 2e serveur, sauvegarde) réservées au titulaire et à qui a le
/// droit de les régler (2026-11-27). Serveur injoignable : seules restent les pastilles qui ne dépendent pas du serveur
/// (imprimante de tickets, déconnexion automatique). Sans dépendance à l'interface (testées).
/// </summary>
public static class PastillesBarre
{
    public const string Attention = "attention";
    public const string Anormal = "anormal";

    /// <summary>Déconnexion automatique annoncée dans les 5 dernières minutes.</summary>
    public const int PreavisDeconnexionSecondes = 5 * 60;

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>
    /// Anomalies affichées au plus dans la barre : 4 tiennent sur une ligne en 1366 px avec « À traiter » et les éléments fixes (cas le
    /// plus chargé de la maquette, mesuré le 2026-11-21) ; au-delà, les moins graves passent dans la liste « À traiter ».
    /// </summary>
    public const int AnomaliesVisiblesMax = 4;

    /// <summary>
    /// Pastilles grises affichées au plus sans regroupement : 6 (cas mesuré le 2026-11-21 : 6 grises et un nom long, 17 px libres à
    /// 1366). Reste du lot S7.3 : le message du titulaire peut en faire une 7e ; au-delà de 6, elles passent toutes dans « À traiter ».
    /// </summary>
    public const int GrisesVisiblesMax = 6;

    /// <summary>Liste des produits à renforcer pour la saison (alerte avant saison).</summary>
    public const string LienSaison = "achats?onglet=commandes&vue=a-commander&etat=saison";

    /// <summary>Lien réservé de la pastille du message : la barre ouvre sa petite fenêtre au lieu de changer d'écran.</summary>
    public const string LienMessage = "#message-central";

    public static AffichageBarre Calculer(EtatBarre e)
    {
        var toutes = Toutes(e).ToList();
        var anomalies = toutes.Where(p => p.Niveau is not null).ToList();
        var grises = toutes.Where(p => p.Niveau is null).ToList();
        if ((anomalies.Count == 0 && grises.Count <= GrisesVisiblesMax) || (grises.Count == 0 && anomalies.Count <= AnomaliesVisiblesMax))
            return new AffichageBarre(toutes, []);
        // Rouges d'abord pour choisir celles qui restent visibles ; l'ordre de la barre est gardé
        var gardees = anomalies.Select((p, i) => (p, i)).OrderBy(x => x.p.Niveau == Anormal ? 0 : 1).ThenBy(x => x.i)
            .Take(AnomaliesVisiblesMax).OrderBy(x => x.i).Select(x => x.p).ToList();
        return new AffichageBarre(gardees, anomalies.Except(gardees).Concat(grises).ToList());
    }

    /// <summary>Poste et vendeur connecté (« Caisse 1 · Karim ») ; le poste reçu est TRACODEX_POSTE, sinon le nom de l'ordinateur (ConfigurationPoste.NomCourt) ; partie vide omise.</summary>
    public static string Identite(string? posteDeclare, string? vendeur) =>
        string.Join(" · ", new[] { posteDeclare, vendeur }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));

    /// <summary>Date et heure à droite : « sam. 21/11 · 10:42 », raccourcie « 21/11 · 10:42 » quand les pastilles sont regroupées.</summary>
    public static string Date(DateTime maintenant, bool courte) => maintenant.ToString(courte ? "dd/MM · HH:mm" : "ddd dd/MM · HH:mm", Fr);

    private static DateTime Local(DateTime d) => d.Kind == DateTimeKind.Utc ? d.ToLocalTime() : d;

    private static string Pluriel(int n, string un, string plusieurs) => n == 1 ? $"1 {un}" : $"{n} {plusieurs}";

    private static IEnumerable<Pastille> Toutes(EtatBarre e)
    {
        // Ne dépendent pas du serveur : affichées même serveur injoignable
        if (e.SecondesAvantDeconnexion is > 0 and <= PreavisDeconnexionSecondes and var s)
            yield return new("deconnexion", $"Déconnexion dans {(s + 59) / 60} min", Attention, null,
                "Déconnexion automatique après une période sans activité : une touche ou un clic la repousse.");
        if (e.ErreurImprimante is { Length: > 0 } erreur)
            yield return new("imprimante", "Ticket non imprimé", Anormal, e.Droit("admin.parametres") ? "admin/imprimantes" : null,
                $"Dernier ticket non imprimé : {erreur}");

        if (!e.ServeurJoignable) yield break;

        // Anomalies connues du serveur. Pastilles techniques (central, 2e serveur, sauvegarde) : seulement pour le titulaire et pour qui a le
        // droit de les régler (décision du titulaire, revue d'ergonomie du 2026-11-27, n° 19) ; un vendeur n'en voit aucune
        var titulaire = e.Droit("role.titulaire");
        // Code d'activation obligatoire (décision du titulaire du 2026-12-12) : lecture seule pour TOUS les employés (rouge : les ventes sont
        // refusées) ; période d'essai pour le titulaire seul (orange), un clic ouvre Mon offre
        if (e.Offre is { LectureSeule: true })
            yield return new("offre-lecture-seule", "Lecture seule", Anormal, titulaire ? "admin/offre" : null,
                "Période d’essai terminée sans code d’activation lié à ce serveur : consultation et export seulement. "
                + (titulaire ? "Saisissez le code dans Administration › Mon offre." : "Prévenez le titulaire."));
        else if (e.Offre is { EssaiJoursRestants: { } restants } && titulaire)
            yield return new("offre-essai", $"Essai : {Pluriel(restants, "jour", "jours")}", Attention, "admin/offre",
                $"Période d’essai : {Pluriel(restants, "jour restant", "jours restants")} avant la lecture seule. Saisissez le code d’activation lié à ce serveur (Administration › Mon offre).");
        if (e.Liaisons?.Central is { } central && (titulaire || e.Droit("admin.parametres")))
            yield return new("liaison-central", central.Libelle, NiveauLiaison(central), e.Droit("admin.parametres") ? "admin/synchronisation" : null, central.Detail);
        if (e.Liaisons?.Second is { } second && titulaire)
            yield return new("liaison-second", second.Libelle, NiveauLiaison(second), e.Droit("role.titulaire") ? "admin/second-serveur" : null, second.Detail);
        if ((titulaire || e.Droit("admin.sauvegardes")) && Sauvegarde(e) is { } sauvegarde) yield return sauvegarde;
        if (e.Compteurs is { JournauxEnAnomalie: true } && e.Droit("role.titulaire"))
            yield return new("journaux", "Journaux : à vérifier", Anormal, "admin/controle-interne?rubrique=integrite",
                "Intégrité des journaux : une chaîne est rompue ou n’a pas pu être vérifiée.");

        // Sécurité de la base (lot « export », 2026-12-13) : titulaire seul ; connexion à la base hors du logiciel non vue (rouge), séparation des rôles
        // (111b) non faite (rouge), relevé qui ne voit pas les autres comptes faute du script 245b (orange) ; un clic ouvre Administration › Sécurité de la base
        if (e.SecuriteBase is { } sb && titulaire)
        {
            if (sb.ConnexionsNonVues > 0)
                yield return new("securite-connexion", $"Base : {Pluriel(sb.ConnexionsNonVues, "connexion", "connexions")} hors logiciel", Anormal, "admin/securite-base",
                    "Une connexion à la base de données qui ne vient pas du logiciel a été relevée : à vérifier, puis « Marquer comme vue ».");
            if (!sb.SeparationRolesFaite)
                yield return new("securite-roles", "Base : rôles non séparés", Anormal, "admin/securite-base?rubrique=controles",
                    "Le compte du logiciel possède les journaux inaltérables (script 111b non passé) : il pourrait désactiver leurs déclencheurs. Marche à suivre dans Sécurité de la base › Contrôles.");
            else if (!sb.VisibiliteComplete)
                yield return new("securite-sonde", "Base : relevé limité", Attention, "admin/securite-base?rubrique=controles",
                    "Le script d’administrateur 245b n’est pas passé : les connexions des autres comptes à la base ne sont pas relevées.");
        }

        // Reste du lot S7.3 : message du titulaire à distance, pour TOUS les employés connectés (pastille d'information grise) ; un clic
        // ouvre sa petite fenêtre (texte, fin d'affichage ; « Ne plus afficher » pour le titulaire). Échu : le serveur ne le rend plus.
        if (e.Message is { } m && Local(m.JusquAu) > e.Maintenant)
            yield return new("message-central", "Message", null, LienMessage,
                $"Message du titulaire (à distance), jusqu’au {Local(m.JusquAu):dd/MM à HH:mm} : {m.Texte}");

        // Garde de l'officine (lot RSG, rappel de la veille sur le poste) : grise, pour tout employé qui vend ; « De garde demain » la veille,
        // « De garde aujourd'hui » le jour même (et pendant la garde) ; un clic ouvre Patients › Pharmacies de garde
        if (e.Garde is { } garde && e.Droit("caisse.vendre") && garde.Fin.LocalDateTime > e.Maintenant)
            yield return new("garde", garde.Aujourdhui ? "De garde aujourd’hui" : "De garde demain", null, "patients/gardes",
                $"Garde {(garde.Type switch { "nuit" => "de nuit", "week_end" => "du vendredi", "ferie" => "d’un jour férié", _ => garde.Type })} de {garde.Debut.LocalDateTime:dd/MM HH:mm} à {garde.Fin.LocalDateTime:dd/MM HH:mm}"
                + (garde.Confirmee ? " (confirmée)" : " (à confirmer par le titulaire, écrans du central)"));

        // Alerte avant saison (script 191) : grise, pour qui peut commander ; « Ramadan dans 4 semaines : 12 à renforcer » ; un clic ouvre la liste des
        // produits concernés (Achats › Commandes › À commander, état « Saison »). La première saison (la plus proche) ; les autres sont dans l'infobulle.
        if (e.Saisons is { Count: > 0 } saisons && e.Droit("achats.commander") && saisons.FirstOrDefault(x => x.ARenforcer > 0) is { } saison)
            yield return new("saison", $"{saison.Libelle} {saison.Delai} : {saison.ARenforcer} à renforcer", null, LienSaison,
                string.Join(" ; ", saisons.Where(x => x.ARenforcer > 0).Select(x => x.Alerte)));

        // Caisse du poste : grise, orange si elle a été ouverte un autre jour (clôture oubliée)
        if (e.Droit("caisse.vendre") && e.Poste?.CaisseOuverteLe is { } ouverte)
        {
            var o = Local(ouverte);
            yield return o.Date == e.Maintenant.Date
                ? new("caisse", $"Caisse depuis {o:HH:mm}", null, "cloture", "Relève et clôture de la caisse")
                : new("caisse", $"Caisse du {o:dd/MM} à fermer", Attention, "cloture", "Caisse ouverte un autre jour : relève et clôture de la caisse");
        }

        // Tracodex Qarib (lots E1 et E3) : ordonnances reçues des patients, à juger ; grise comme tout travail à faire (l’échéance de réponse est dite dans la
        // file), seulement pour qui peut voir la file ; un clic ouvre Patients › Ordonnances Qarib. Aucune donnée du patient dans la pastille.
        if (e.QaribAJuger is > 0 and var qarib && e.Droit("patients.consulter") && RegleQaribPoste.TextePastille(qarib) is { } texteQarib)
            yield return new("qarib", texteQarib, null, RegleQaribPoste.Lien,
                "Ordonnances envoyées par les patients à cette officine : à ouvrir, juger et désigner dans le catalogue.");

        // Compteurs (déjà filtrés par les droits au serveur ; revérifiés ici pour le lien et l'affichage)
        if (e.Compteurs is not { } c) yield break;
        if (c.VentesEnAttente > 0 && e.Droit("caisse.vendre"))
            // 2026-11-29 : ouvre la liste « En attente » de la Caisse, ventes au produit dû redevenu disponible en tête
            yield return new("ventes-attente", Pluriel(c.VentesEnAttente, "vente en attente", "ventes en attente"), null, "caisse?attentes=1",
                "Ventes en attente de tous les postes, à reprendre depuis ce poste");
        if (c.ProduitsDisponibles > 0 && e.Droit("caisse.vendre"))
            yield return new("produits-revenus", Pluriel(c.ProduitsDisponibles, "produit revenu", "produits revenus"), null, "patients/attente",
                "Produits redevenus disponibles : patients à prévenir et produits dus des ventes en attente");
        // Script 223 : demandes à un confrère sans arrivée après 24 heures : la vente reste en attente, le patient est à rappeler
        if (c.DemandesConfrereExpirees > 0 && e.Droit("caisse.vendre"))
            yield return new("demandes-confrere", Pluriel(c.DemandesConfrereExpirees, "demande au confrère expirée", "demandes au confrère expirées"),
                Attention, "caisse?attentes=1", "Produits demandés à un confrère, pas arrivés après 24 heures : rappeler le patient, relancer ou annuler");
        // 2c-4 (2026-12-09) : le confrère a remis les produits par le central ; le vendeur est prévenu (pastille grise, travail à faire) : recevoir
        // à l'arrivée (« Reçu », lots pré-remplis) depuis la vente en attente, puis servir le patient
        if (c.DemandesConfrereServies > 0 && e.Droit("caisse.vendre"))
            yield return new("demandes-servies", Pluriel(c.DemandesConfrereServies, "demande servie par le confrère", "demandes servies par les confrères"),
                null, "caisse?attentes=1", "Le confrère a remis les produits demandés : à recevoir à leur arrivée (« Reçu », lots déjà remplis), puis servir le patient");
        // Script 229 (V2) : instances d'ordonnance au délai dépassé, au titulaire chaque jour tant qu'il n'a pas choisi (prolonger, vendre sans
        // ordonnance avec le reste en dette, médicament rendu) ; orange : décision attendue
        if (c.InstancesEchues > 0 && e.Droit("role.titulaire"))
            yield return new("instances-echues", Pluriel(c.InstancesEchues, "instance d’ordonnance échue", "instances d’ordonnance échues"), Attention,
                "patients/instances?etat=echues", "Délai dépassé : prolonger, vendre sans ordonnance (reste en dette) ou constater le médicament rendu");
        // Script 243 : demandes d'accès ou de rectification des patients (réponse due sous 10 jours, loi 18-07 art. 35) : rouge en retard, orange à 3 jours ou moins
        if (c.DroitsPersonnesEnRetard > 0 && e.Droit("patients.droits_personnes"))
            yield return new("droits-personnes-retard", Pluriel(c.DroitsPersonnesEnRetard, "demande de patient en retard", "demandes de patients en retard"), Anormal,
                "patients/droits-personnes?retard=1", "Accès ou rectification demandé par un patient : le délai légal de 10 jours est dépassé");
        if (c.DroitsPersonnesProches > 0 && e.Droit("patients.droits_personnes"))
            yield return new("droits-personnes-proches", Pluriel(c.DroitsPersonnesProches, "demande de patient à traiter", "demandes de patients à traiter"), Attention,
                "patients/droits-personnes?statut=recue", "Accès ou rectification demandé par un patient : l'échéance de 10 jours approche");
        // Script 253 : violations de données à notifier à l'ANPDP sous 5 jours (loi 18-07 modifiée) : rouge en retard, orange sinon
        if (c.ViolationsEnRetard > 0 && e.Droit("protection.donnees"))
            yield return new("violations-retard", Pluriel(c.ViolationsEnRetard, "violation de données non notifiée", "violations de données non notifiées"), Anormal,
                "admin/protection-donnees?rubrique=violations&etat=en_retard", "Le délai de 5 jours pour notifier l’ANPDP est dépassé : notifiez sans attendre et inscrivez la notification");
        if (c.ViolationsANotifier - c.ViolationsEnRetard > 0 && e.Droit("protection.donnees"))
            yield return new("violations-a-notifier", Pluriel(c.ViolationsANotifier - c.ViolationsEnRetard, "violation de données à notifier", "violations de données à notifier"),
                Attention, "admin/protection-donnees?rubrique=violations&etat=a_notifier", "Notifiez l’ANPDP dans les 5 jours qui suivent la découverte");
        // Nomenclature nationale importée depuis plus de 2 mois : titulaire (qui seul l'importe), renvoi vers l'écran de l'import
        if (c.NomenclatureJours > 0 && e.Droit("role.titulaire"))
            yield return new("nomenclature-ancienne", "Nomenclature à mettre à jour", Attention, "admin/nomenclature",
                $"La nomenclature nationale a été importée il y a {c.NomenclatureJours} jours (plus de 2 mois) : importer la dernière version du ministère");
        if (c.VoletsChifa > 0 && e.Droit("caisse.vendre"))
            yield return new("volets-chifa", Pluriel(c.VoletsChifa, "volet Chifa", "volets Chifa"), null, "chifa", "Ventes Chifa en attente de volet");
        if (c.ChifaADeposer > 0 && e.Droit("chifa.bordereaux"))
            yield return new("chifa-a-deposer", $"{c.ChifaADeposer} Chifa à déposer", null, "bordereaux-chifa?rubrique=a-deposer",
                "Ventes Chifa à déposer en bordereau");
        if (c.TraitesAPayer > 0 && e.Droit("achats.regler"))
            yield return new("traites", Pluriel(c.TraitesAPayer, "traite à payer", "traites à payer"), null, "achats?onglet=traites",
                "Traites échues ou à échéance sous 7 jours");
    }

    /// <summary>Seules les deux classes de la charte sont permises (toute autre valeur reçue : « attention »).</summary>
    private static string NiveauLiaison(AnomalieLiaisonDto a) => a.Niveau == Anormal ? Anormal : Attention;

    /// <summary>
    /// Sauvegarde seulement en retard ou en échec (rien quand elle est à jour) : échouée ou disque absent en rouge ; jamais faite,
    /// automatique désactivée ou dernière réussie plus vieille qu'hier en orange.
    /// </summary>
    private static Pastille? Sauvegarde(EtatBarre e)
    {
        if (e.Poste is not { } p) return null;
        var lien = e.Droit("admin.sauvegardes") ? "admin/sauvegardes" : null;
        var quand = p.DerniereSauvegarde is { } d ? $"le {Local(d):dd/MM à HH:mm}" : null;
        return p.StatutSauvegarde switch
        {
            "echouee" => new("sauvegarde", "Sauvegarde échouée", Anormal, lien, $"Dernière sauvegarde échouée {quand}"),
            "disque_absent" => new("sauvegarde", "Sauvegarde : branchez le disque", Anormal, lien, $"Disque de sauvegarde absent {quand}"),
            null => new("sauvegarde", p.SauvegardeActive ? "Sauvegarde jamais faite" : "Sauvegarde désactivée", Attention, lien,
                p.SauvegardeActive ? "Aucune sauvegarde n’a encore été faite" : "Sauvegarde automatique désactivée"),
            _ when !p.SauvegardeActive => new("sauvegarde", "Sauvegarde désactivée", Attention, lien,
                $"Sauvegarde automatique désactivée ; dernière sauvegarde {quand}"),
            _ when p.DerniereSauvegarde is { } r && Local(r).Date < e.Maintenant.Date.AddDays(-1) => new("sauvegarde", "Sauvegarde en retard",
                Attention, lien, $"Dernière sauvegarde réussie {quand}"),
            _ => null
        };
    }
}
