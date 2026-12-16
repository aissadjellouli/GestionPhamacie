using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Caisse;

public sealed record BoiteVendue(long Id, string NumeroSerie);

/// <summary>
/// Ligne de la vente : ce qui peut encore être rendu, et les boîtes identifiées encore chez le patient. MontantOrganisme : part de
/// l'organisme de la ligne enregistrée à la caisse (0 : ligne non remboursée, toujours rendable).
/// </summary>
public sealed record LigneRetournable(long LigneVenteId, long LotId, string Produit, string NumeroLot, int QuantiteVendue, int DejaRendue,
    decimal MontantPatient, IReadOnlyList<BoiteVendue> Boites, decimal MontantOrganisme = 0, long ProduitId = 0);

/// <summary>
/// Reste d'ordonnance gardé ou délivré par la vente (script 232) : DelivreParLaVente, boîtes de ce reste délivrées par cette vente ;
/// RemisDeLaVente, boîtes déjà remises dans le reste par des retours de cette vente.
/// </summary>
public sealed record ResteLieRetour(long ResteId, long ProduitId, string Produit, string Statut, int Prescrit, int Delivre, int DelivreParLaVente,
    int RemisDeLaVente);

/// <summary>Boîtes rendues remises dans le reste à délivrer (script 232), relues sous verrou dans la transaction du retour.</summary>
public sealed record RemiseResteAEcrire(long ResteId, string Produit, int Quantite);

/// <summary>
/// Part de l'organisme de la vente vue pour un retour (script 155). PartRetenue : part Chifa si la vente a été régularisée, sinon part
/// de la caisse (majoration non comprise) ; DejaRetiree : part organisme déjà retirée par des retours ; Canal : logiciel, chifa ou mdn ;
/// FactureOrganisme : facture d'organisme émise par le logiciel qui porte la vente (canal logiciel : avoir AV- manuel à faire) ;
/// FactureChifa : n° de facture Chifa de la vente (à corriger dans CHIFA-Officine).
/// </summary>
public sealed record OrganismeRetour(decimal PartRetenue, decimal DejaRetiree, string Canal, string? FactureOrganisme = null, string? FactureChifa = null)
{
    public static readonly OrganismeRetour Aucun = new(0, 0, "logiciel");
}

/// <summary>PartPatientPrestations : part payée par le patient pour les prestations de la vente (une prestation ne se rend pas, D-12).</summary>
public sealed record VenteRetournable(VenteAnnulable Vente, IReadOnlyList<LigneRetournable> Lignes, OrganismeRetour? Organisme = null,
    decimal PartPatientPrestations = 0, IReadOnlyList<ResteLieRetour>? Restes = null);

/// <summary>Produit rendu : quantité, destination choisie, boîtes identifiées rendues (si la ligne en a).</summary>
public sealed record LigneRetourDemandee(long LigneVenteId, int Quantite, string? Destination, IReadOnlyList<long>? Boites);

/// <summary>
/// Montant : part payée par le patient rendue ; MontantOrganisme : part de l'organisme retirée de sa créance (script 155) ;
/// MontantRegularisation : part de la régularisation « à la charge du patient » des boîtes rendues, rendue au patient (script 158) ;
/// MontantAvoirRetenu : part de la régularisation « rendu au patient » des boîtes rendues, retenue (script 159 ; Montant reste brut).
/// </summary>
public sealed record LigneRetourAEcrire(long LigneVenteId, long LotId, int Quantite, DestinationRetour Destination, decimal Montant, IReadOnlyList<long> Boites,
    decimal MontantOrganisme = 0, decimal MontantRegularisation = 0, decimal MontantAvoirRetenu = 0);

/// <summary>
/// Montant : tout ce que le retour rend au patient (part payée par le patient pour les boîtes rendues, plus la part de la régularisation à
/// sa charge, script 158). Vente à crédit : ReductionDette en est la part retirée de la dette, le reste (déjà remboursé par le patient)
/// lui est rendu en espèces depuis la caisse ouverte du poste. ReductionRegularisation : part impayée de la régularisation retirée de sa
/// dette (relevé : correction rattachée à la vente). ImputationDettes : argent dû au patient imputé sur ses dettes comme un encaissement
/// de dette (relevé : remboursement, ventes les plus anciennes d'abord), sans passer par le tiroir.
/// Script 159 : Montant est déjà diminué de la retenue couverte (régularisation « rendu au patient ») ; DetteAvoirRetenu : part non
/// couverte de la retenue, ajoutée à la dette du patient (relevé : correction rattachée à la vente).
/// </summary>
public sealed record RetourAEcrire(long VenteId, string Numero, string Motif, long UtilisateurId, long ValidePar, string? Mode, decimal Montant,
    long? SessionCaisseId, string Poste, IReadOnlyList<LigneRetourAEcrire> Lignes, decimal ReductionDette = 0, long? PatientDetteId = null,
    bool AccordClient = false, string? MotifCode = null, string? MotifTexte = null, decimal AvoirRecredite = 0, long? PatientAvoirId = null,
    decimal ReductionRegularisation = 0, decimal ImputationDettes = 0, decimal DetteAvoirRetenu = 0, LectureDette? Lecture = null,
    IReadOnlyList<JournalAEcrire>? Journaux = null, decimal? ARendre = null, IReadOnlyList<RemiseResteAEcrire>? RemisesReste = null)
{
    /// <summary>Reste du montant une fois l'avoir et les dettes servis.</summary>
    public decimal Reste => Montant - ReductionDette - ReductionRegularisation - ImputationDettes - AvoirRecredite;

    /// <summary>
    /// Argent réellement rendu par le tiroir (ou la carte, le chèque) : ARendre calculé par le retour, jamais plus que le reste. Vente à
    /// crédit dont la dette est plus basse que l'impayé : la différence n'est ni rendue ni retirée de la dette (écriture « credit » sans argent).
    /// </summary>
    public decimal Rendu => ARendre is { } a ? Math.Min(a, Reste) : Reste;

    /// <summary>Part du montant ni rendue ni retirée de la dette (écrite « credit », sans sortie du tiroir).</summary>
    public decimal NonRendu => Math.Max(Reste - Rendu, 0);
}

public interface IRetoursClient
{
    Task<VenteRetournable?> LireAsync(long venteId, CancellationToken ct = default);
    Task EnregistrerAsync(RetourAEcrire r, CancellationToken ct = default);
}

/// <summary>
/// DetteDiminuee : part du retour retirée de la dette du patient (vente à crédit, ou dette soldée à la demande du caissier).
/// PartOrganismeRetiree : part de l'organisme des boîtes rendues, retirée de sa créance (script 155) ; Canal, FactureOrganisme et
/// FactureChifa : pour le rappel affiché (correction dans CHIFA-Officine, avoir AV- manuel d'une facture d'organisme).
/// Script 158 : DetteDiminuee comprend aussi la part impayée de la régularisation et ImputeSurDettes (argent dû imputé sur ses dettes) ;
/// PartRegularisation : part de la régularisation à la charge du patient des boîtes rendues ; DetteRestante : ce qu'il doit encore.
/// Script 159 : AvoirRetenu (part de la régularisation « rendu au patient » des boîtes rendues, retenue) et DetteAvoirRetenu (sa part
/// non couverte, ajoutée à sa dette, comprise dans DetteRestante).
/// </summary>
public sealed record ResultatRetour(string Numero, decimal ARendre, string? Mode, int RemisEnStock, int ADetruire, string? ValidePar,
    decimal DetteDiminuee = 0, decimal AvoirRecredite = 0, decimal PartOrganismeRetiree = 0, string? Canal = null, string? FactureOrganisme = null,
    string? FactureChifa = null, decimal ImputeSurDettes = 0, decimal PartRegularisation = 0, decimal DetteRestante = 0, decimal AvoirRetenu = 0,
    decimal DetteAvoirRetenu = 0, IReadOnlyList<string>? MessagesRestes = null);

public sealed class LireVenteRetournable(IRetoursClient retours)
{
    public async Task<VenteRetournable> ExecuterAsync(long venteId, CancellationToken ct = default) =>
        await retours.LireAsync(venteId, ct) ?? throw new RegleMetierException("Vente introuvable.");
}

/// <summary>
/// Retour de médicaments par le patient, à l'appréciation du pharmacien (droit « caisse.retour_especes ») ou validé sur place
/// par le code d'un employé qui l'a. Chaque produit est remis en stock sur son lot, ou mis à détruire. L'argent rendu sort de
/// la caisse ouverte du poste ; vente à crédit : la dette du patient diminue, et ce qu'il a déjà remboursé lui est rendu en espèces.
/// Remboursement d'une vente payée entièrement retiré de la dette, avec l'accord du client : rien ne sort de la caisse, le
/// caissier valide seul.
/// Vente en tiers payant (script 155, option A du 2026-11-21) : la part de l'organisme des boîtes rendues est retirée de sa créance
/// (prorata de la part retenue) si la vente n'est sur aucun bordereau ; déposée, refus ; ligne non remboursée, toujours permise.
/// Taux 100 % : rien n'est rendu au patient (stock et créance seulement), motif et validation du droit « caisse.retour_especes » exigés.
/// </summary>
public sealed class EnregistrerRetourClient(IRetoursClient retours, ISessionsCaisse sessions, IPermissionService droits,
    VerificationCodeComptoir codes, Patients.IPatients? patients = null, Securite.AutorisationCourante? autorisation = null,
    Referentiels.MotifsActifs? motifs = null, Stock.ICampagnesInventaire? campagnes = null)
{
    public async Task<ResultatRetour> ExecuterAsync(long venteId, string? motif, IReadOnlyList<LigneRetourDemandee> demandees, long utilisateurId,
        string? poste, string? validateurIdentifiant, string? validateurCode, bool solderDette = false, long? patientDetteId = null,
        CancellationToken ct = default, bool accordClient = false, string? motifCode = null, string? dettes = null, bool detteRetenue = false,
        bool remettreReste = true)
    {
        var nomPoste = PosteCaisse.Exiger(poste);
        // Motif choisi dans la liste réglable « retour_client » (script 104), obligatoire ; « Autre » avec un texte, sinon le texte
        // est une précision facultative. Sans la liste (anciens appels internes) : motif libre comme avant.
        string? code = null, precision = null;
        string texte;
        if (motifs is not null)
        {
            (code, texte, precision) = await motifs.ChoisirAsync(Domain.Referentiels.RegleMotifs.RetourClient, motifCode, motif, "du retour", ct);
            var detail = string.IsNullOrWhiteSpace(motif) ? null : motif.Trim();
            if (code != Domain.Referentiels.RegleMotifs.Autre && detail is not null)
            {
                if (detail.Length > Domain.Referentiels.RegleMotifs.TexteMax)
                    throw new RegleMetierException($"Motif : {Domain.Referentiels.RegleMotifs.TexteMax} caractères au plus.", "motif_texte");
                (texte, precision) = ($"{texte} : {detail}", detail);
            }
        }
        else texte = RegleAnnulation.Motif(motif);
        var vr = await retours.LireAsync(venteId, ct) ?? throw new RegleMetierException("Vente introuvable.");
        var v = vr.Vente;
        RegleRetour.VerifierVente(v.Statut);
        // Inventaire complet « pharmacie fermée » : boîtes rendues remises en stock ou détruites (deux mouvements de stock)
        await Stock.StockFige.VerifierAsync(campagnes, "les retours client reprennent", ct);
        if (demandees.Count == 0) throw new RegleMetierException("Choisissez au moins un produit rendu.");

        // Part organisme (script 155, ajusté par le script 157) : ce qui reste de la part retenue (Chifa si régularisée), réparti au
        // prorata de la part de la caisse des boîtes remboursées encore chez le patient ; majoration à part (v_vente_part_organisme)
        var organisme = vr.Organisme ?? OrganismeRetour.Aucun;
        var partCaisseRestante = vr.Lignes.Sum(l => RegleRetour.PartCaisseRestante(l.MontantOrganisme, l.QuantiteVendue, l.DejaRendue));
        var ratioOrganisme = RegleRetour.RatioRetenu(organisme.PartRetenue - organisme.DejaRetiree, partCaisseRestante);
        // Régularisation « à la charge du patient » faite au rattachement du volet (décision du titulaire du 2026-11-21, script 158) :
        // ce qui en reste est rendu au prorata de la part de la caisse des boîtes rendues (même base que la part organisme).
        // Régularisation « rendu au patient » (script 159) : même prorata, la part déjà rendue est retenue sur le remboursement
        var ecartRegul = v.Regularisation is { Sort: RegularisationPartOrganisme.ChargePatient or RegularisationPartOrganisme.AvoirPatient } g
            && g.Restante > 0 ? g : null;
        var regul = ecartRegul is { Sort: RegularisationPartOrganisme.ChargePatient } ? ecartRegul : null;

        // Lignes nettes de leurs réductions (remise, don partiel) ; ventes antérieures sans réduction par ligne : prorata de ce que le patient a payé
        var brutPatient = vr.Lignes.Sum(l => l.MontantPatient);
        var lignes = new List<LigneRetourAEcrire>();
        foreach (var d in demandees)
        {
            var l = vr.Lignes.FirstOrDefault(x => x.LigneVenteId == d.LigneVenteId)
                    ?? throw new RegleMetierException("Ce produit ne fait pas partie de la vente.");
            if (lignes.Any(x => x.LigneVenteId == l.LigneVenteId)) throw new RegleMetierException($"{l.Produit} : produit indiqué deux fois.");
            RegleRetour.VerifierQuantite(l.Produit, d.Quantite, l.QuantiteVendue, l.DejaRendue);
            // Boîte remboursée : vente sur aucun bordereau (en préparation : la retirer d'abord ; déposée : refus)
            if (l.MontantOrganisme > 0) RegleRetour.VerifierPartOrganisme(v.Deposee, v.DansUnBordereau);
            var destination = RegleRetour.Destination(d.Destination);

            // Boîtes identifiées cochées parmi celles de la vente ; le reste de la quantité, ce sont des boîtes vendues sans
            // être scannées (scan facultatif) : au plus celles encore chez le patient
            var boites = (d.Boites ?? []).Distinct().ToList();
            if (boites.Any(b => l.Boites.All(x => x.Id != b)))
                throw new RegleMetierException($"{l.Produit} : une boîte cochée ne fait pas partie de cette vente (n° de série ou étiquette).");
            var nonIdentifiees = Math.Max(l.QuantiteVendue - l.DejaRendue - l.Boites.Count, 0);
            if (boites.Count > d.Quantite || d.Quantite - boites.Count > nonIdentifiees)
                throw new RegleMetierException(nonIdentifiees == 0
                    ? $"{l.Produit} : cochez les {d.Quantite} boîte(s) rendue(s) parmi celles vendues (n° de série ou étiquette)."
                    : $"{l.Produit} : {nonIdentifiees} boîte(s) vendue(s) sans identité ; cochez les autres boîtes rendues parmi celles vendues.");
            lignes.Add(new LigneRetourAEcrire(l.LigneVenteId, l.LotId, d.Quantite, destination,
                RegleRetour.MontantPaye(l.MontantPatient, l.QuantiteVendue, d.Quantite, v.PartPatient, brutPatient), boites,
                RegleRetour.MontantOrganisme(l.MontantOrganisme, l.QuantiteVendue, d.Quantite, ratioOrganisme),
                ecartRegul is null ? 0 : RegleRetour.MontantRegularisation(l.MontantOrganisme, l.QuantiteVendue, d.Quantite, ecartRegul.Restante, partCaisseRestante)));
        }
        // Part organisme : au plus ce qui reste de la part retenue ; dernières boîtes remboursées rendues : le solde exact (arrondis),
        // l'écart porté sur la dernière ligne rendue qui a une part organisme
        var avecOrganisme = vr.Lignes.Where(l => l.MontantOrganisme > 0).ToList();
        var toutRembourseRendu = avecOrganisme.Count > 0 && lignes.Any(x => x.MontantOrganisme > 0)
            && avecOrganisme.All(l => l.DejaRendue + (lignes.FirstOrDefault(x => x.LigneVenteId == l.LigneVenteId)?.Quantite ?? 0) >= l.QuantiteVendue);
        var calculeOrganisme = lignes.Sum(l => l.MontantOrganisme);
        var totalOrganisme = ratioOrganisme == 0 ? 0
            : RegleRetour.TotalOrganisme(calculeOrganisme, organisme.PartRetenue, organisme.DejaRetiree, toutRembourseRendu);
        if (totalOrganisme != calculeOrganisme && lignes.FindLastIndex(x => x.MontantOrganisme > 0) is var dernier and >= 0)
            lignes[dernier] = lignes[dernier] with { MontantOrganisme = Math.Max(lignes[dernier].MontantOrganisme + totalOrganisme - calculeOrganisme, 0) };
        var partOrganismeRetiree = lignes.Sum(l => l.MontantOrganisme);
        // Part de la régularisation : au plus ce qui en reste ; dernières boîtes remboursées rendues : le solde exact (arrondis)
        if (ecartRegul is not null)
        {
            var dernieresRendues = avecOrganisme.Count > 0
                && avecOrganisme.All(l => l.DejaRendue + (lignes.FirstOrDefault(x => x.LigneVenteId == l.LigneVenteId)?.Quantite ?? 0) >= l.QuantiteVendue);
            var calculeRegul = lignes.Sum(l => l.MontantRegularisation);
            var totalRegul = dernieresRendues ? ecartRegul.Restante : Math.Min(calculeRegul, ecartRegul.Restante);
            var porteuse = lignes.FindLastIndex(x => vr.Lignes.First(l => l.LigneVenteId == x.LigneVenteId).MontantOrganisme > 0);
            if (totalRegul != calculeRegul && porteuse >= 0)
                lignes[porteuse] = lignes[porteuse] with { MontantRegularisation = Math.Max(lignes[porteuse].MontantRegularisation + totalRegul - calculeRegul, 0) };
        }
        // « Rendu au patient » : la part calculée est à retenir, pas à rendre (script 159)
        if (ecartRegul is { Sort: RegularisationPartOrganisme.AvoirPatient })
            for (var i = 0; i < lignes.Count; i++)
                lignes[i] = lignes[i] with { MontantAvoirRetenu = lignes[i].MontantRegularisation, MontantRegularisation = 0 };
        var partRegularisation = lignes.Sum(l => l.MontantRegularisation);
        var avoirRetenu = lignes.Sum(l => l.MontantAvoirRetenu);
        // Total au plus ce qui reste de la part payée ; dernier retour : le solde exact (arrondis)
        var toutRendu = vr.Lignes.All(l => l.DejaRendue + (lignes.FirstOrDefault(x => x.LigneVenteId == l.LigneVenteId)?.Quantite ?? 0) >= l.QuantiteVendue);
        // Le solde exact porte sur la part payée des seules lignes produit : une prestation ne se rend jamais (D-12)
        var partPatientProduits = RegleRetour.PartPatientProduits(v.PartPatient, vr.PartPatientPrestations);
        var total = RegleRetour.TotalARendre(lignes.Sum(l => l.Montant), partPatientProduits, v.DejaRendu, toutRendu);
        if (total != lignes.Sum(l => l.Montant) && lignes.Count > 0)
        {
            // Écart d'arrondi porté sur la dernière ligne, pour que le détail corresponde au total rendu
            var ecart = total - lignes.Sum(l => l.Montant);
            lignes[^1] = lignes[^1] with { Montant = Math.Max(lignes[^1].Montant + ecart, 0) };
        }

        // Part payée par le patient pour les boîtes rendues : rendue, ou retirée de sa dette pour une vente à crédit
        // (ce que le patient a déjà remboursé lui est rendu en espèces, comme pour une annulation)
        var montantPatient = lignes.Sum(l => l.Montant);

        // Vente payée en partie par avoir (2026-11-15, D2, script 109) : l'avoir est recrédité d'abord, à hauteur de ce qui a été payé par
        // avoir et pas encore recrédité ; seul le reste suit le mode d'origine (espèces, carte, chèque, crédit)
        var (avoirRecredite, resteAutreMode) = v.PatientId is null ? (0m, montantPatient)
            : RegleAvoir.RetourPayeParAvoir(montantPatient, v.PayeParAvoir, v.AvoirRecrediteParRetours);
        // Vente sans patient : s'il s'est nommé au retour (patientDetteId) et l'accepte, c'est sa dette, relue ici, qui est diminuée.
        var dette = v.SoldeCreditPatient;
        long? patientDette = null;
        if (solderDette && v.ModeAnnulation != "credit" && patientDetteId is { } pid)
        {
            if (v.Patient is not null) throw new RegleMetierException("Cette vente a déjà un patient : c’est sa dette qui peut être soldée.");
            var patient = (patients is null ? null : await patients.TrouverAsync(pid, ct)) ?? throw new RegleMetierException("Patient introuvable.");
            (dette, patientDette) = (patient.SoldeCredit, pid);
        }
        // Vente à crédit, ou payée par un chèque revenu impayé (décision du titulaire du 2026-12-16) : la dette baisse au plus de ce qui reste impayé sur la vente ; seul ce qui a vraiment été payé est rendu
        var (reductionDette, renduPartPatient) = v.ModeAnnulation == "credit"
            ? RegleAnnulation.RemboursementCredit(resteAutreMode, Math.Max(partPatientProduits - v.PayeParAvoir - (v.DejaRendu - v.AvoirRecrediteParRetours), 0), v.PayeSurVente, dette)
            : patientDette is not null ? (Math.Min(Math.Max(dette, 0), resteAutreMode), resteAutreMode - Math.Min(Math.Max(dette, 0), resteAutreMode)) : (0m, resteAutreMode);
        var deduitAuChoix = patientDette is not null && reductionDette > 0;

        // Retenue de la régularisation « rendu au patient » (script 159), AVANT la règle des dettes : sur l'argent payé que le retour rendrait,
        // puis sur l'avoir recrédité ; le reste non couvert devient une dette du patient (alerte au vendeur, confirmation exigée)
        // Vente à crédit (revue n° 2, validé le 2026-11-30) : d'abord sur la part de dette que le retour diminuerait, qui baisse d'autant
        var retenue = RegleRetour.Retenir(avoirRetenu, renduPartPatient, avoirRecredite, v.PatientId is not null, detteRetenue,
            v.ModeAnnulation == "credit" ? reductionDette : 0);
        (reductionDette, renduPartPatient, avoirRecredite) =
            (reductionDette - retenue.SurDette, renduPartPatient - retenue.SurArgent, avoirRecredite - retenue.SurAvoir);
        // Tout ce que le retour rend au patient : sa part des boîtes rendues et la part de la régularisation à sa charge (script 158), moins la
        // retenue couverte (script 159)
        var montant = montantPatient + partRegularisation - retenue.Couverte;

        // Patient de la vente qui doit encore de l'argent (décision du titulaire du 2026-11-21, script 158) : l'argent qu'il a payé et que le
        // retour lui rend n'est rendu qu'après le choix du vendeur : « déduire de ses dettes » (recommandé ; imputé comme un encaissement de
        // dette) ou « rendre quand même ». Ancienne demande « solder la dette » : vaut « déduire ». Patient inconnu : rendu normalement.
        var patientVente = v.PatientId is not null || v.Patient is not null;
        var choix = dettes ?? (solderDette && patientVente && patientDetteId is null ? RegleRetour.DettesDeduire : null);
        var rem = patientVente
            ? RegleRetour.Rembourser(reductionDette, renduPartPatient, partRegularisation, regul?.Due ?? 0, dette, true, choix)
            : new RemboursementRetour(reductionDette, 0, 0, renduPartPatient, false, 0);
        var aRendre = rem.ARendre;
        // Déduire de la dette une vente payée : jamais sans l'accord du client
        if ((deduitAuChoix || rem.ImputeSurDettes > 0) && !accordClient) throw RegleAnnulation.AccordClientManquant();

        // Le pharmacien décide : droit de l'employé, sinon validation sur place. Tout déduit de la dette avec l'accord du
        // client (rien ne sort de la caisse) : le caissier valide seul ; « rendre quand même » garde la validation
        long validePar = utilisateurId;
        string? nomValidateur = null;
        var sansArgentRendu = (deduitAuChoix || rem.ImputeSurDettes > 0) && aRendre == 0;
        if (!sansArgentRendu && !await droits.APermissionAsync(utilisateurId, Permissions.CaisseRetourEspeces, ct))
        {
            if (string.IsNullOrWhiteSpace(validateurIdentifiant))
                throw new RegleMetierException("Le retour d’un produit est décidé par le pharmacien ou l’assistant : il doit valider avec son code.");
            var validateur = await codes.VerifierAsync(validateurIdentifiant, validateurCode, nomPoste, ct, utilisateurId);
            if (!await droits.APermissionAsync(validateur.Id, Permissions.CaisseRetourEspeces, ct))
                throw new DroitRefuseException(Permissions.CaisseRetourEspeces, "valider le retour d’un produit");
            (validePar, nomValidateur) = (validateur.Id, validateur.NomComplet);
        }
        // Droit donné sur place par le code d'un collègue (en-têtes d'autorisation) : c'est ce collègue qui valide
        else if (autorisation?.AutoriseParId is { } par) (validePar, nomValidateur) = (par, autorisation.AutoriseParNom);

        // Argent rendu : mode de la vente ; vente à crédit, ou sans paiement (part du patient nulle) : en espèces
        var modeRendu = v.ModeAnnulation is null or "credit" ? "especes" : v.ModeAnnulation;
        var session = await sessions.SessionDuPosteAsync(nomPoste, ct);
        if (modeRendu == "especes" && aRendre > 0 && session is null)
            throw new RegleMetierException("Ouvrez la caisse du poste : l’argent rendu au patient doit en sortir.");

        var detteDiminuee = rem.DetteVenteDiminuee + rem.RegularisationDiminuee + rem.ImputeSurDettes;
        // Journaux obligatoires : écrits dans la transaction du retour (jamais après, avec un jeton annulable)
        var autorisePar = autorisation?.AutoriseParId;
        var journaux = new List<JournalAEcrire>
        {
            JournalAEcrire.Fixe(utilisateurId, "retour_client", "vente", v.Id,
                new Dictionary<string, object?>
                {
                    ["ticket"] = v.Numero, ["motif"] = texte, ["motif_code"] = code, ["montant"] = montant, ["mode"] = v.Mode, ["cheque_impaye"] = v.ChequeImpaye ? true : null,
                    ["dette_diminuee"] = detteDiminuee, ["rendu"] = aRendre, ["dette_soldee_au_choix"] = deduitAuChoix || rem.ImputeSurDettes > 0,
                    ["patient_dette"] = rem.DetteVenteDiminuee > 0 ? patientDette : null, ["accord_client"] = deduitAuChoix || rem.ImputeSurDettes > 0 ? true : null,
                    ["avoir_recredite"] = avoirRecredite > 0 ? avoirRecredite : null,
                    ["part_organisme_retiree"] = partOrganismeRetiree > 0 ? partOrganismeRetiree : null,
                    ["canal_organisme"] = partOrganismeRetiree > 0 ? organisme.Canal : null,
                    // Script 158 : part de la régularisation à la charge du patient rendue, sa part impayée retirée de la dette, choix du vendeur
                    ["part_regularisation"] = partRegularisation > 0 ? partRegularisation : null,
                    ["regularisation_dette_diminuee"] = rem.RegularisationDiminuee > 0 ? rem.RegularisationDiminuee : null,
                    ["choix_dettes"] = rem.ChoixExige ? choix : null,
                    ["dette_patient"] = rem.ChoixExige ? rem.DetteRestante : null,
                    ["impute_sur_dettes"] = rem.ImputeSurDettes > 0 ? rem.ImputeSurDettes : null,
                    // Script 159 : part de la régularisation « rendu au patient » retenue, dont la part ajoutée à sa dette
                    ["avoir_retenu"] = avoirRetenu > 0 ? avoirRetenu : null,
                    ["avoir_retenu_sur_remboursement"] = avoirRetenu > 0 ? retenue.Couverte : null,
                    ["avoir_retenu_sur_dette"] = retenue.SurDette > 0 ? retenue.SurDette : null,
                    ["dette_avoir_retenu"] = retenue.Dette > 0 ? retenue.Dette : null,
                    ["remis_en_stock"] = lignes.Where(l => l.Destination == DestinationRetour.Stock).Sum(l => l.Quantite),
                    ["a_detruire"] = lignes.Where(l => l.Destination == DestinationRetour.Destruction).Sum(l => l.Quantite),
                    ["valide_par"] = validePar,
                    ["remettre_reste"] = (vr.Restes ?? []).Count > 0 ? remettreReste : null
                }, Permissions.CaisseRetourEspeces, autorisePar)
        };
        // Reste d'ordonnance (script 232, décision du titulaire du 2026-12-11) : vente qui a gardé ou délivré un reste, case « Remettre ces
        // boîtes dans le reste à délivrer » (cochée par défaut) ; choix journalisé, remise relue sous verrou dans la transaction du retour
        var (remises, messagesRestes) = Restes(vr, lignes, remettreReste, utilisateurId, autorisePar, journaux);
        // Imputation sur les dettes : inscrite au journal comme un encaissement de dette (sans argent, origine : le retour)
        if (rem.ImputeSurDettes > 0)
            journaux.Add(JournalAEcrire.Fixe(utilisateurId, "reglement_credit", "patient", v.PatientId,
                new Dictionary<string, object?>
                {
                    ["montant"] = rem.ImputeSurDettes, ["mode"] = "retour_client", ["reste_du"] = rem.DetteRestante - rem.ImputeSurDettes,
                    ["origine"] = "retour_client", ["ticket"] = v.Numero
                }, null, autorisePar));

        // Dette et part payée relues sous verrou du patient à l'écriture : refus si elles ont changé depuis l'affichage. Seule la dette
        // réellement utilisée par le retour est surveillée
        var patientLu = patientDette ?? v.PatientId;
        var detteUtilisee = v.ModeAnnulation == "credit" || patientDette is not null || rem.ChoixExige || detteDiminuee > 0 || retenue.Dette > 0;
        var lecture = patientLu is { } pl && detteUtilisee ? new LectureDette(pl, dette, v.ModeAnnulation == "credit" ? v.PayeSurVente : null) : null;

        await retours.EnregistrerAsync(new RetourAEcrire(v.Id, v.Numero, texte, utilisateurId, validePar, v.ModeAnnulation, montant, session?.Id, nomPoste, lignes,
            rem.DetteVenteDiminuee, rem.DetteVenteDiminuee > 0 ? patientDette : null, deduitAuChoix || rem.ImputeSurDettes > 0, code, precision, avoirRecredite,
            avoirRecredite > 0 ? v.PatientId : null, rem.RegularisationDiminuee, rem.ImputeSurDettes, retenue.Dette, lecture, journaux, aRendre, remises), ct);
        return new ResultatRetour(v.Numero, aRendre, aRendre > 0 ? modeRendu : v.ModeAnnulation,
            lignes.Where(l => l.Destination == DestinationRetour.Stock).Sum(l => l.Quantite),
            lignes.Where(l => l.Destination == DestinationRetour.Destruction).Sum(l => l.Quantite), nomValidateur, detteDiminuee, avoirRecredite,
            partOrganismeRetiree, organisme.Canal, organisme.FactureOrganisme, organisme.FactureChifa, rem.ImputeSurDettes, partRegularisation,
            Math.Max(Math.Max(dette, 0) - detteDiminuee, 0) + retenue.Dette, avoirRetenu, retenue.Dette, messagesRestes);
    }

    public const string ActionResteRemis = "reste_ordonnance_remis", ActionResteNonRemis = "reste_ordonnance_non_remis";

    /// <summary>
    /// Restes liés aux produits rendus : cochée, boîtes remises (au plus ce que la vente a délivré sur le reste, jamais au-delà du prescrit ;
    /// rien pour un reste clos avec motif) ; décochée, rien ne change. Une entrée de journal par reste concerné.
    /// </summary>
    private static (IReadOnlyList<RemiseResteAEcrire> Remises, IReadOnlyList<string> Messages) Restes(VenteRetournable vr,
        IReadOnlyList<LigneRetourAEcrire> lignes, bool remettre, long utilisateurId, long? autorisePar, List<JournalAEcrire> journaux)
    {
        var remises = new List<RemiseResteAEcrire>();
        var messages = new List<string>();
        if (vr.Restes is not { Count: > 0 } restes) return (remises, messages);
        var rendus = lignes.GroupBy(l => vr.Lignes.First(x => x.LigneVenteId == l.LigneVenteId).ProduitId)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Quantite));
        foreach (var r in restes.OrderBy(r => r.ResteId))
        {
            if (!rendus.TryGetValue(r.ProduitId, out var rendu) || rendu <= 0) continue;
            var q = remettre
                ? RegleResteOrdonnance.QuantiteRemise(r.Statut, r.Delivre, r.DelivreParLaVente, r.RemisDeLaVente, rendu) : 0;
            if (remettre && r.Statut == RegleResteOrdonnance.Clos) messages.Add(RegleResteOrdonnance.MessageResteClos(r.Produit));
            else if (q > 0)
            {
                remises.Add(new RemiseResteAEcrire(r.ResteId, r.Produit, q));
                messages.Add($"{r.Produit} : {q} boîte(s) remise(s) dans le reste à délivrer ({r.Prescrit - r.Delivre + q} à délivrer).");
            }
            journaux.Add(JournalAEcrire.Fixe(utilisateurId, remettre ? ActionResteRemis : ActionResteNonRemis, "reste_ordonnance", r.ResteId,
                new Dictionary<string, object?>
                {
                    ["ticket"] = vr.Vente.Numero, ["vente_id"] = vr.Vente.Id, ["produit_id"] = r.ProduitId, ["produit"] = r.Produit,
                    ["rendu"] = rendu, ["remis"] = q, ["statut_avant"] = r.Statut,
                    ["statut_apres"] = RegleResteOrdonnance.StatutApresRemise(r.Statut, r.Prescrit, r.Delivre, q),
                    ["clos"] = r.Statut == RegleResteOrdonnance.Clos ? true : null
                }, Permissions.CaisseRetourEspeces, autorisePar));
        }
        return (remises, messages);
    }
}
