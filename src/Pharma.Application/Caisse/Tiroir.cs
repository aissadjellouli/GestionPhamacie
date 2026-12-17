using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Caisse;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Caisse;

// ---- Modèles ----------------------------------------------------------------

/// <summary>
/// Sortie ou entrée d'argent par le tiroir à écrire, dans une seule transaction avec l'événement d'ouverture du tiroir (script 096).
/// Reglement : paiement d'un grossiste (règlement en espèces pris dans le tiroir) ; null pour les autres détails.
/// </summary>
public sealed record MouvementTiroirAEcrire(long UtilisateurId, string Poste, long SessionId, string MotifCode, string MotifLibelle,
    string Sens, string Detail, decimal Montant, SaisieTiroir Saisie, long? ValidePar, Achats.ReglementAEcrire? Reglement = null);

public sealed record MouvementTiroirEcrit(long Id, string Numero);

/// <summary>Sortie ou entrée du tiroir telle qu'enregistrée (contrôle interne, bon de sortie). Corrigee : une écriture inverse existe.</summary>
public sealed record MouvementTiroir(long Id, string Numero, DateTime Le, long UtilisateurId, string Employe, string? Poste, long SessionId,
    string MotifCode, string Motif, string Sens, string Detail, decimal Montant, string? Categorie, string? Libelle, string? Beneficiaire,
    string? Reference, string? Patient, string? Raison, string? ValidePar, long? CorrigeId, string? MotifCorrection, bool Corrigee,
    long? ReglementFournisseurId = null);

public sealed record FiltreMouvementsTiroir(DateOnly? Du, DateOnly? Au, long? EmployeId, string? Motif, string? Sens);

/// <summary>Une page de sorties et d'entrées du tiroir, avec les totaux (nets des corrections) de tout le filtre.</summary>
public sealed record PageMouvementsTiroir(Page<MouvementTiroir> Page, decimal TotalSorties, decimal TotalEntrees);

/// <summary>Ligne du récapitulatif de relève ou de clôture : sorties (par motif) ou entrées du tiroir de la session, nettes des corrections.</summary>
public sealed record LigneTiroir(string Motif, string Sens, decimal Montant);

/// <summary>
/// Récapitulatif de relève ou de clôture : l'attendu (fond + espèces nettes de la session) comprend déjà les sorties et entrées du tiroir ;
/// elles sont montrées en lignes séparées, et les espèces encaissées (ventes, annulations, retours, crédits…) le sont hors tiroir :
/// fond + encaissées − sorties + entrées = attendu.
/// </summary>
public static class RecapitulatifTiroir
{
    public static decimal Sorties(IEnumerable<LigneTiroir>? lignes) => lignes?.Where(l => l.Sens == RegleTiroir.Sortie).Sum(l => l.Montant) ?? 0;
    public static decimal Entrees(IEnumerable<LigneTiroir>? lignes) => lignes?.Where(l => l.Sens == RegleTiroir.Entree).Sum(l => l.Montant) ?? 0;

    /// <param name="especesSession">Espèces nettes de la session (VentesEspeces), sorties et entrées du tiroir comprises.</param>
    public static decimal Encaissees(decimal especesSession, IReadOnlyList<LigneTiroir>? lignes) => especesSession + Sorties(lignes) - Entrees(lignes);
}

/// <summary>Bon de sortie (ou d'entrée) de caisse, imprimé au format rouleau comme le ticket.</summary>
public sealed record BonSortieCaisse(string Numero, DateTime Le, string Motif, string Sens, decimal Montant, string Employe, string? Poste,
    string? Beneficiaire, IReadOnlyList<string> Details, string? ValidePar, string? Pharmacie, string? Correction);

// ---- Ports ------------------------------------------------------------------

public interface ITiroir
{
    /// <summary>Événement d'ouverture du tiroir, mouvement du tiroir et son écriture (dépense, règlement, coffre) : une transaction.</summary>
    Task<MouvementTiroirEcrit> EnregistrerAsync(MouvementTiroirAEcrire m, CancellationToken ct = default);
    Task<MouvementTiroir?> LireAsync(long id, CancellationToken ct = default);
    Task<PageMouvementsTiroir> ListerAsync(FiltreMouvementsTiroir filtre, DemandePage page, CancellationToken ct = default);
    /// <summary>Écriture inverse (sens opposé, même montant) dans la session ouverte du poste ; refusée si le mouvement est déjà corrigé.</summary>
    Task<MouvementTiroirEcrit> CorrigerAsync(MouvementTiroir original, long sessionId, string poste, string motif, long utilisateurId, CancellationToken ct = default);
    /// <summary>Régularisation Chifa de la vente, vue pour le remboursement de son trop-payé (script 099) ; null : aucune.</summary>
    Task<RegularisationARendre?> RegularisationARendreAsync(long venteId, CancellationToken ct = default);
}

/// <summary>
/// Sortie bornée par les espèces du tiroir (recette du 2026-11-15, D2) : l'attendu n'est cité dans le refus que hors comptage à
/// l'aveugle et pour un employé qui voit les écarts de caisse (caisse.voir_ecart) ; sinon message neutre.
/// </summary>
public static class EspecesTiroir
{
    public static async Task VerifierAsync(ISessionsCaisse sessions, IPermissionService droits, SessionCaisse session, decimal montant, long utilisateurId,
        CancellationToken ct)
    {
        var dans = session.FondCaisse + await sessions.VentesEspecesAsync(session.Id, ct);
        if (montant <= dans) return;
        var montrer = !(await sessions.ParametresAsync(ct)).ComptageAveugle && await droits.APermissionAsync(utilisateurId, Permissions.CaisseVoirEcart, ct);
        RegleTiroir.VerifierDansTiroir(montant, dans, montrer);
    }
}

public interface IDocumentsBonSortie
{
    byte[] BonSortie(BonSortieCaisse bon, int largeurMm = FormatTicket.LargeurParDefaut);
}

// ---- Cas d'usage --------------------------------------------------------------

/// <summary>
/// Ouverture du tiroir avec un motif à effet (F8, règle du titulaire 2026-11-15) : montant obligatoire, détail exigé, sortie au plus des
/// espèces attendues, validation d'un ayant droit au-delà du seuil (droit caisse.cloturer, code comptoir possible), paiement d'un
/// grossiste avec le droit achats.regler. Écrit dans la même transaction l'événement, le mouvement du tiroir et l'écriture de trésorerie.
/// </summary>
public sealed class OuvrirTiroirAvecEffet(ITiroir tiroir, ISessionsCaisse sessions, IPermissionService droits, IJournal journal,
    Referentiels.MotifsActifs motifs, Achats.IReglementsFournisseurs? reglements = null, AutorisationCourante? autorisation = null, IHorloge? horloge = null)
{
    public async Task<MouvementTiroirEcrit> ExecuterAsync(Pharma.Domain.Referentiels.MotifReglable motif, string libelleMotif, SaisieTiroir? saisie,
        long utilisateurId, string? poste, CancellationToken ct = default)
    {
        var montant = RegleTiroir.VerifierMontant(motif.Effet, saisie?.Montant)!.Value;
        var s = RegleTiroir.VerifierDetail(motif.Detail, (saisie ?? new SaisieTiroir(montant)) with { Montant = montant });
        var nomPoste = PosteCaisse.Exiger(poste);
        var session = await sessions.SessionDuPosteAsync(nomPoste, ct)
                      ?? throw new RegleMetierException("Ouvrez la caisse du poste : une sortie ou une entrée d’argent est rattachée à la caisse.");
        if (motif.Effet == RegleTiroir.Sortie)
            await EspecesTiroir.VerifierAsync(sessions, droits, session, montant, utilisateurId, ct);

        // Catégorie de charge : liste réglable existante (catégories actives seulement) ; son libellé va au journal
        string? categorie = null;
        if (motif.Detail == RegleTiroir.Depense)
            categorie = (await motifs.ExecuterAsync(Pharma.Domain.Referentiels.RegleMotifs.Charge, ct)).FirstOrDefault(c => c.Code == s.Categorie)?.Libelle
                        ?? throw new RegleMetierException("Catégorie de dépense inconnue ou désactivée.", "categorie");

        // Remboursement du trop-payé d'une régularisation Chifa (D4, script 099) : lié à la régularisation, montant et patient imposés
        RegularisationARendre? regularisation = null;
        if (s.RegularisationVenteId is { } venteRegularisee)
        {
            if (motif.Detail != RegleTiroir.Patient)
                throw new RegleMetierException("Le trop-payé d’une régularisation Chifa se rend avec un motif « remboursement d’un client ».", "motif");
            regularisation = await tiroir.RegularisationARendreAsync(venteRegularisee, ct)
                             ?? throw new RegleMetierException("Aucune régularisation Chifa sur cette vente.", "regularisation");
            RegleTiroir.VerifierRemboursementRegularisation(regularisation, montant, s.PatientId);
        }

        // Paiement d'un grossiste : droit achats.regler, dette relue, imputé aux factures les plus anciennes
        Achats.ReglementAEcrire? reglement = null;
        string? grossiste = null;
        long? valideurReglement = null;
        if (motif.Detail == RegleTiroir.Fournisseur && s.FournisseurId is { } fournisseurId)
        {
            valideurReglement = await DroitReglementGrossiste.ExigerAsync(droits, autorisation, utilisateurId, "payer un grossiste avec l’argent du tiroir", ct);
            if (reglements is null) throw new InvalidOperationException("Service des règlements absent.");
            var situation = await reglements.SituationAsync(fournisseurId, ct) ?? throw new RegleMetierException("Grossiste introuvable.", "fournisseur");
            if (montant > Arrondi.Centime(Math.Max(situation.Solde, 0)))
                throw new RegleMetierException($"Le montant dépasse la dette envers {situation.Nom} ({situation.Solde:N2} DA).", "montant");
            // Facture désignée par son n° de BL ou de facture (si elle couvre le montant), sinon les plus anciennes
            var designee = situation.Factures.FirstOrDefault(f => f.Reste >= montant
                && (string.Equals(f.NumeroFacture, s.Reference, StringComparison.OrdinalIgnoreCase) || string.Equals(f.NumeroBl, s.Reference, StringComparison.OrdinalIgnoreCase)));
            IReadOnlyList<(long, decimal)> lignes = designee is not null
                ? [(designee.ReceptionId, montant)]
                : Pharma.Domain.Achats.RegleReglement.ImputerAuxPlusAnciennes(montant,
                    situation.Factures.Select(f => new Pharma.Domain.Achats.FactureAPayer(f.ReceptionId, f.Date, f.Reste)));
            reglement = new Achats.ReglementAEcrire(fournisseurId, horloge?.Aujourdhui ?? DateOnly.FromDateTime(DateTime.Now), montant,
                Pharma.Domain.Achats.MoyenReglement.Especes, s.Reference, null, null, montant, session.Id, utilisateurId,
                $"Payé depuis le tiroir ({nomPoste})", lignes);
            grossiste = situation.Nom;
        }

        // Au-delà du seuil : un ayant droit valide (le sien, ou le code comptoir d'un collègue qui a le droit)
        long? validePar = null;
        var parametres = await sessions.ParametresAsync(ct);
        if (RegleTiroir.ValidationRequise(motif.Effet, montant, parametres.SeuilSortieTiroir))
        {
            await droits.ExigerAsync(utilisateurId, Permissions.CaisseCloturer,
                $"valider une sortie de caisse de plus de {parametres.SeuilSortieTiroir:N2} DA", ct);
            validePar = autorisation?.AutoriseParId ?? utilisateurId;
        }

        var ecrit = await tiroir.EnregistrerAsync(new MouvementTiroirAEcrire(utilisateurId, nomPoste, session.Id, motif.Code, libelleMotif,
            motif.Effet, motif.Detail, montant, s, validePar, reglement), ct);

        await journal.EcrireAsync(utilisateurId, "tiroir_ouvert", "session_caisse", session.Id,
            new Dictionary<string, object?>
            {
                ["poste"] = nomPoste, ["motif"] = libelleMotif, ["motif_code"] = motif.Code, ["sens"] = motif.Effet, ["montant"] = montant,
                ["bon"] = ecrit.Numero, ["categorie"] = categorie, ["libelle"] = s.Libelle, ["grossiste"] = grossiste, ["beneficiaire"] = s.Beneficiaire,
                ["reference"] = s.Reference, ["patient_id"] = s.PatientId, ["patient"] = regularisation?.Patient, ["raison"] = s.Raison,
                ["regularisation_chifa"] = regularisation?.Vente
            }, Permissions.CaisseOuvrirTiroir, ct);
        if (reglement is not null)
            await journal.EcrireAsync(utilisateurId, "reglement_grossiste", "mouvement_tiroir", ecrit.Id,
                new Dictionary<string, object?>
                {
                    ["grossiste"] = grossiste, ["montant"] = montant, ["moyen"] = "especes", ["reference"] = s.Reference, ["part_tiroir"] = montant,
                    ["factures"] = reglement.Imputations.Count, ["bon"] = ecrit.Numero, ["vendeur"] = utilisateurId, ["valide_par"] = valideurReglement
                }, Permissions.AchatsRegler, ct);
        return ecrit;
    }
}

/// <summary>
/// Droit de payer un grossiste depuis le tiroir, ou d'annuler ce paiement (décision du titulaire, 2026-11-15) : achats.regler de
/// l'employé, sinon le code comptoir d'un collègue qui l'a, accordé pour cette seule action (CodeComptoir.ActionReglementGrossisteTiroir ;
/// achats.regler n'est pas dans la liste blanche, le reste du module Achats reste fermé au code). Rend le valideur (null : droit propre).
/// </summary>
public static class DroitReglementGrossiste
{
    public static async Task<long?> ExigerAsync(IPermissionService droits, AutorisationCourante? autorisation, long utilisateurId, string action,
        CancellationToken ct)
    {
        if (await droits.APermissionAsync(utilisateurId, Permissions.AchatsRegler, ct)) return null;
        if (await droits.APermissionAsync(utilisateurId, CodeComptoir.ActionReglementGrossisteTiroir, ct))
            return autorisation?.AutoriseParId ?? throw new DroitRefuseException(CodeComptoir.ActionReglementGrossisteTiroir, action);
        throw new DroitRefuseException(CodeComptoir.ActionReglementGrossisteTiroir, action,
            $"Le droit « Régler les grossistes » est nécessaire pour {action} : faites autoriser avec le code d’un collègue qui l’a.");
    }
}

/// <summary>
/// Correction d'une sortie ou d'une entrée du tiroir : jamais de suppression, écriture inverse journalisée (même montant, sens opposé)
/// dans la caisse ouverte du poste ; droit caisse.cloturer (code comptoir possible), motif obligatoire. Le règlement d'un grossiste
/// ne se corrige pas ici (sa dette et ses factures sont touchées) : refusé avec explication.
/// </summary>
public sealed class CorrigerMouvementTiroir(ITiroir tiroir, ISessionsCaisse sessions, IPermissionService droits, IJournal journal)
{
    /// <summary>Motif des bons du tiroir d'un règlement de confrère en espèces (script 223).</summary>
    public const string MotifReglementConfrere = "reglement_confrere";
    /// <summary>Motifs des bons du tiroir d'une avance et d'un salaire du personnel (script 262).</summary>
    public const string MotifAvancePersonnel = "avance_personnel";
    public const string MotifSalairePersonnel = "salaire_personnel";
    /// <summary>Motif des bons du tiroir du paiement d'un service ponctuel (script 263).</summary>
    public const string MotifServicePonctuel = "service_ponctuel";

    public async Task<MouvementTiroirEcrit> ExecuterAsync(long id, string? motif, long utilisateurId, string? poste, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseCloturer, "corriger une sortie ou une entrée du tiroir", ct);
        var m = string.IsNullOrWhiteSpace(motif) ? throw new RegleMetierException("Indiquez le motif de la correction.", "motif_correction") : motif.Trim();
        if (m.Length > RegleTiroir.TexteMax) throw new RegleMetierException($"Motif : {RegleTiroir.TexteMax} caractères au plus.", "motif_correction");
        var original = await tiroir.LireAsync(id, ct) ?? throw new RegleMetierException("Mouvement du tiroir introuvable.");
        if (original.CorrigeId is not null) throw new RegleMetierException("Une écriture inverse ne se corrige pas.");
        if (original.Corrigee) throw new RegleMetierException("Ce mouvement est déjà corrigé.");
        if (original.ReglementFournisseurId is not null)
            throw new RegleMetierException("Le paiement d’un grossiste a réglé ses factures : il ne se corrige pas depuis la caisse (voyez le titulaire, Achats › Règlements).");
        // Script 223 : le règlement d'un confrère s'annule avec son solde, depuis Stock › Échanges › Règlements
        if (original.MotifCode == MotifReglementConfrere)
            throw new RegleMetierException("Règlement d’un confrère : annulez-le depuis Stock › Échanges entre officines › Règlements (le solde du confrère suit).");
        // Script 262 : l'avance ou le salaire d'un membre du personnel s'annule avec sa retenue, depuis Finances › Personnel (titulaire)
        if (original.MotifCode is MotifAvancePersonnel or MotifSalairePersonnel)
            throw new RegleMetierException("Avance ou salaire du personnel : le titulaire l’annule depuis Finances › Personnel (les retenues suivent).");
        if (original.MotifCode == MotifServicePonctuel)
            throw new RegleMetierException("Paiement d’un service : le titulaire l’annule depuis Finances › Personnel › Services ponctuels.");
        var nomPoste = PosteCaisse.Exiger(poste);
        var session = await sessions.SessionDuPosteAsync(nomPoste, ct) ?? throw new RegleMetierException("Ouvrez la caisse du poste pour corriger.");
        // L'inverse d'une entrée sort de l'argent : pas plus que le tiroir n'en contient
        if (original.Sens == RegleTiroir.Entree)
            await EspecesTiroir.VerifierAsync(sessions, droits, session, original.Montant, utilisateurId, ct);
        var ecrit = await tiroir.CorrigerAsync(original, session.Id, nomPoste, m, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, "correction_tiroir", "mouvement_tiroir", ecrit.Id,
            new Dictionary<string, object?>
            {
                ["bon_corrige"] = original.Numero, ["bon"] = ecrit.Numero, ["motif_initial"] = original.Motif, ["montant"] = original.Montant,
                ["sens_initial"] = original.Sens, ["motif"] = m, ["poste"] = nomPoste
            }, Permissions.CaisseCloturer, ct);
        return ecrit;
    }
}

/// <summary>Règlement d'un grossiste payé depuis le tiroir, vu pour son annulation (script 098).</summary>
public sealed record ReglementTiroir(long Id, string Numero, long FournisseurId, string Grossiste, decimal Montant, decimal PartTiroir, string Moyen,
    bool Annule, long? SessionId, bool SessionOuverte);

/// <summary>Annulation à écrire en une transaction : règlement annulé, dette rétablie, factures rouvertes, entrée de correction au tiroir.</summary>
public sealed record AnnulationReglementAEcrire(long ReglementId, MouvementTiroir Mouvement, string Motif, long UtilisateurId, string Poste, long? ValidePar);

public interface IAnnulationsReglementTiroir
{
    Task<ReglementTiroir?> LireAsync(long reglementId, CancellationToken ct = default);
    /// <summary>Écrit l'annulation ; rend l'entrée de correction du tiroir (bon).</summary>
    Task<MouvementTiroirEcrit> AnnulerAsync(AnnulationReglementAEcrire a, CancellationToken ct = default);
}

/// <summary>
/// Annulation d'un règlement de grossiste en espèces payé depuis le tiroir (décision du titulaire, 2026-11-15, script 098) : droit
/// achats.regler ou code d'un collègue qui l'a (pour cette seule action), motif obligatoire, seulement tant que la caisse d'origine est
/// ouverte (sinon : correction en trésorerie par le titulaire). Le règlement n'est jamais supprimé (statut annulé) ; la dette du
/// grossiste revient, ses factures sont rouvertes selon l'imputation d'origine, l'argent revient au tiroir (entrée de correction liée
/// au mouvement d'origine) ; journal reglement_grossiste_annule (vendeur et valideur).
/// </summary>
public sealed class AnnulerReglementGrossisteTiroir(ITiroir tiroir, IAnnulationsReglementTiroir reglements, IPermissionService droits, IJournal journal,
    AutorisationCourante? autorisation = null)
{
    public const string Action = "reglement_grossiste_annule";

    public async Task<MouvementTiroirEcrit> ExecuterAsync(long mouvementTiroirId, string? motif, long utilisateurId, string? poste, CancellationToken ct = default)
    {
        var valideur = await DroitReglementGrossiste.ExigerAsync(droits, autorisation, utilisateurId, "annuler le paiement d’un grossiste fait depuis le tiroir", ct);
        var texte = string.IsNullOrWhiteSpace(motif) ? throw new RegleMetierException("Indiquez le motif de l’annulation.", "motif_correction") : motif.Trim();
        if (texte.Length < 3) throw new RegleMetierException("Motif : 3 caractères au moins.", "motif_correction");
        if (texte.Length > RegleTiroir.TexteMax) throw new RegleMetierException($"Motif : {RegleTiroir.TexteMax} caractères au plus.", "motif_correction");
        var nomPoste = PosteCaisse.Exiger(poste);
        var m = await tiroir.LireAsync(mouvementTiroirId, ct) ?? throw new RegleMetierException("Mouvement du tiroir introuvable.");
        if (m.ReglementFournisseurId is not { } reglementId) throw new RegleMetierException("Ce mouvement n’est pas le paiement d’un grossiste.");
        if (m.Corrigee) throw new RegleMetierException("Ce paiement est déjà annulé.");
        var r = await reglements.LireAsync(reglementId, ct) ?? throw new RegleMetierException("Règlement introuvable.");
        if (r.Annule) throw new RegleMetierException($"Le règlement {r.Numero} est déjà annulé.");
        if (r.Moyen != "especes" || r.PartTiroir != r.Montant)
            throw new RegleMetierException("Seul un règlement en espèces payé entièrement depuis le tiroir s’annule ici.");
        if (!r.SessionOuverte)
            throw new RegleMetierException($"La caisse où le règlement {r.Numero} a été payé est clôturée : l’annulation ne se fait plus depuis la caisse. "
                + "Le titulaire la corrige en trésorerie (entrée d’argent au coffre et correction de la dette du grossiste).");

        var ecrit = await reglements.AnnulerAsync(new AnnulationReglementAEcrire(reglementId, m, texte, utilisateurId, nomPoste, valideur), ct);
        await journal.EcrireAsync(utilisateurId, Action, "reglement_fournisseur", reglementId,
            new Dictionary<string, object?>
            {
                ["reglement"] = r.Numero, ["grossiste"] = r.Grossiste, ["montant"] = r.Montant, ["motif"] = texte, ["bon_origine"] = m.Numero,
                ["bon"] = ecrit.Numero, ["poste"] = nomPoste, ["vendeur"] = utilisateurId, ["valide_par"] = valideur
            }, Permissions.AchatsRegler, ct);
        return ecrit;
    }
}

/// <summary>Contrôle interne du titulaire : sorties et entrées du tiroir par motif, employé et période (paginées).</summary>
public sealed class ListerMouvementsTiroir(ITiroir tiroir, IPermissionService droits)
{
    public async Task<PageMouvementsTiroir> ExecuterAsync(FiltreMouvementsTiroir filtre, DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter les sorties du tiroir", ct);
        if (filtre is { Du: { } du, Au: { } au } && au < du) throw new RegleMetierException("La période est inversée.");
        if (filtre.Sens is not (null or RegleTiroir.Sortie or RegleTiroir.Entree)) throw new RegleMetierException("Sens inconnu.");
        return await tiroir.ListerAsync(filtre with { Motif = string.IsNullOrWhiteSpace(filtre.Motif) ? null : filtre.Motif.Trim() }, page, ct);
    }
}

/// <summary>Bon de sortie de caisse en PDF rouleau : celui qui l'a fait, ou un employé qui voit les écarts de caisse (titulaire compris).</summary>
public sealed class ObtenirBonSortie(ITiroir tiroir, IPermissionService droits, IDocumentsBonSortie documents, Administration.IPharmacie pharmacie)
{
    public static BonSortieCaisse Contenu(MouvementTiroir m, string? nomPharmacie)
    {
        var details = new List<string>();
        if (m.Categorie is { } c) details.Add($"Catégorie : {c}");
        if (m.Libelle is { } l) details.Add(l);
        if (m.Reference is { } r) details.Add($"BL / facture : {r}");
        if (m.Raison is { } raison) details.Add($"Raison : {raison}");
        var correction = m.CorrigeId is not null ? $"Écriture inverse : {m.MotifCorrection}" : null;
        return new BonSortieCaisse(m.Numero, m.Le, m.Motif, m.Sens, m.Montant, m.Employe, m.Poste, m.Beneficiaire ?? m.Patient, details,
            m.ValidePar, nomPharmacie, correction);
    }

    public async Task<(byte[] Contenu, string NomFichier)?> ExecuterAsync(long id, int? largeurMm, long utilisateurId, CancellationToken ct = default)
    {
        if (await tiroir.LireAsync(id, ct) is not { } m) return null;
        if (m.UtilisateurId != utilisateurId && !await droits.APermissionAsync(utilisateurId, Permissions.CaisseVoirEcart, ct)
            && !await droits.EstTitulaireAsync(utilisateurId, ct))
            throw new DroitRefuseException(Permissions.CaisseVoirEcart, "imprimer le bon de sortie d’un collègue");
        var nom = (await pharmacie.LireAsync(ct)).Nom;
        return (documents.BonSortie(Contenu(m, nom), FormatTicket.Borner(largeurMm)), $"bon_{m.Numero}.pdf");
    }
}
