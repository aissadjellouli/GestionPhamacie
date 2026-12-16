using Pharma.Application.Administration;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;

namespace Pharma.Application.Caisse;

/// <summary>
/// Shp : par boîte, compris dans PrixUnitaire ; Medicament : catégorie comptée dans « médicaments » ; Reduction : remise (ou don partiel
/// sur un médicament) de la ligne, au pourcentage PctReduction.
/// </summary>
public sealed record LigneTicket(string Produit, int Quantite, decimal PrixUnitaire, decimal Montant, decimal PartOrganisme, decimal Shp = 0, bool Medicament = true,
    decimal Reduction = 0, decimal PctReduction = 0, bool DonPartiel = false, decimal? TauxTva = null, long? ProduitId = null, int? DureeJours = null,
    string? Posologie = null)
{
    /// <summary>Libellé imprimé : prestation (TauxTva renseigné, script 105) suivie de son taux de TVA.</summary>
    public string Designation => LibelleTicket.Ligne(Produit, TauxTva);
}

/// <summary>Libellé d'une ligne de ticket : une prestation (sans stock, script 105) porte son taux de TVA.</summary>
public static class LibelleTicket
{
    public static string Ligne(string produit, decimal? tauxTva) =>
        tauxTva is { } t ? $"{produit} (prestation, TVA {t.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))} %)" : produit;
}

/// <summary>
/// Ligne « Retour du … » du ticket d'une vente (imprimé et PDF : même texte). Rendu, avoir recrédité, part déduite de la dette ; retour
/// d'une vente en tiers payant (script 155) : « Part organisme retirée : X DA », et pour une vente Chifa dont la facture n'est pas encore
/// marquée corrigée, le rappel « facture à corriger dans CHIFA-Officine ». Sans part organisme : rien de plus qu'avant.
/// </summary>
public static class RetourTicket
{
    public const string RappelChifa = "facture à corriger dans CHIFA-Officine";

    public static string PartOrganisme(decimal montant) => $"Part organisme retirée : {montant:N2} DA";

    /// <param name="quandLocal">Date et heure du retour, heure locale.</param>
    /// <param name="chifaACorriger">Vente Chifa, retour avec part organisme pas encore marqué « Corrigé dans CHIFA-Officine ».</param>
    public static string Libelle(DateTime quandLocal, string? produits, decimal rendu, decimal deduit, decimal avoir, decimal partOrganisme = 0,
        bool chifaACorriger = false) =>
        $"Retour du {quandLocal:dd/MM/yyyy HH:mm} : {produits ?? "produits"}"
        + (avoir > 0 ? $" · recrédité en avoir {avoir:N2} DA" : "")
        + (rendu > 0 || (deduit == 0 && avoir == 0) ? $" · rendu {rendu:N2} DA" : "")
        + (deduit > 0 ? $" · déduit de la dette {deduit:N2} DA" : "")
        + (partOrganisme > 0 ? $" · {PartOrganisme(partOrganisme)}" + (chifaACorriger ? $" · {RappelChifa}" : "") : "");
}

/// <summary>Contenu du ticket de caisse ; le poste le met en page et l'imprime.</summary>
public sealed record TicketVente(
    string Numero, DateTime Date, string Vendeur, string? Poste, string Statut,
    string? Organisme, decimal? TauxTiersPayant, IReadOnlyList<LigneTicket> Lignes,
    decimal MontantBrut, decimal Remise, decimal PartOrganisme, decimal PartPatient, string? Mode,
    string? Pharmacie, string? Adresse, string? Telephone, string? Nif, IReadOnlyList<string>? Retours = null, decimal DonPartiel = 0,
    decimal EcartChifa = 0, string? Client = null, decimal MajorationChifa = 0, decimal PayeParAvoir = 0,
    IReadOnlyList<string>? Garde = null, decimal FaeChifa = 0, string? MajorationLibelle = null, Vitrine.QrTicketVitrine? Qr = null,
    IReadOnlyList<Pharma.Domain.Ventes.LigneListeChifa>? ListeChifa = null, decimal DroitTimbre = 0, string Langue = "fr")
{
    /// <summary>
    /// Vignettes à coller (lot A, 2026-12-01) : vente CNAS ou CASNOS, boîtes des lignes produit à part organisme (une prestation, TauxTva
    /// renseigné, n'en a pas) ; 0 pour les autres ventes.
    /// </summary>
    public int Vignettes => Pharma.Domain.Ventes.VignettesVente.Concerne(Organisme)
        ? Pharma.Domain.Ventes.VignettesVente.Nombre(Lignes.Select(l => (l.Quantite, l.PartOrganisme, l.TauxTva is not null)))
        : 0;
}

/// <summary>
/// Ticket en PDF (2026-11-15) : montré à l'écran quand l'imprimante de tickets du poste enregistre un fichier (Microsoft Print to PDF…)
/// au lieu d'imprimer ; même contenu que le ticket imprimé. Rendu : monnaie rendue (espèces), sinon null.
/// </summary>
public interface IDocumentsTicket
{
    /// <summary>Page au format rouleau (largeur bornée par FormatTicket, hauteur selon le contenu).</summary>
    byte[] Ticket(TicketVente t, decimal? rendu, int largeurMm = Pharma.Domain.Caisse.FormatTicket.LargeurParDefaut);
}

/// <summary>Reçu d'un règlement de crédit tel qu'enregistré : ResteDu = dette du patient juste après ce règlement.</summary>
public sealed record RecuCreditEnregistre(string Numero, DateTime Date, decimal Montant, string Mode, decimal ResteDu, string? Employe, string? Poste);

public interface IRecusCredit
{
    Task<RecuCreditEnregistre?> LireAsync(string numero, CancellationToken ct = default);
}

/// <summary>
/// Reçu de règlement de crédit en PDF (2026-11-15), comme le ticket de vente : montré à l'écran quand l'imprimante de tickets du poste
/// enregistre un fichier. Même contenu que le reçu imprimé : montant, mode, reste dû, sans le nom du patient.
/// </summary>
public sealed class ImprimerRecuCredit(IRecusCredit recus, IDocumentsTicket documents, IPharmacie pharmacie, ILangueTicket? langue = null)
{
    public static TicketVente Contenu(RecuCreditEnregistre r) => new(r.Numero, r.Date, r.Employe ?? "", r.Poste, "validee", null, null,
        [new LigneTicket($"Encaissement de dette (reste dû {r.ResteDu.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))} DA)", 1, r.Montant, r.Montant, 0)],
        r.Montant, 0, 0, r.Montant, r.Mode, null, null, null, null);

    /// <returns>null si le reçu n'existe pas (404 côté API, revue 2026-11-15 M5).</returns>
    public async Task<(byte[] Contenu, string NomFichier)?> ExecuterAsync(string numero, int? largeurMm, CancellationToken ct = default)
    {
        if (await recus.LireAsync(numero.Trim(), ct) is not { } r) return null;
        var p = await pharmacie.LireAsync(ct);
        var t = Contenu(r) with { Pharmacie = p.Nom, Adresse = p.Adresse, Telephone = p.Telephone, Nif = p.Nif,
            Langue = langue is null ? "fr" : await langue.LireAsync(ct) };
        return (documents.Ticket(t, null, Pharma.Domain.Caisse.FormatTicket.Borner(largeurMm)), $"recu_{r.Numero}.pdf");
    }
}

/// <summary>
/// Langue du ticket (lot « petits correctifs », 2026-12-13) : « fr » par défaut ; « ar » seulement si l'ÉDITEUR l'a réglée au serveur central
/// (élément descendant reglage_central, clé « reglage_editeur », champ « langue_ticket »). Le titulaire ne la change pas. Absente, illisible
/// ou autre valeur : « fr ».
/// </summary>
public interface ILangueTicket
{
    Task<string> LireAsync(CancellationToken ct = default);
}

public interface ITicketLecture
{
    /// <summary>Vente et ses lignes, sans les coordonnées de la pharmacie ; null si introuvable.</summary>
    Task<TicketVente?> LireAsync(long venteId, CancellationToken ct = default);
}

/// <summary>
/// Ticket d'une vente (impression au comptoir ou réimpression). Aucune donnée du patient n'y figure, sauf « Remis à » / « Pour » (Client : « Karim · remis à Ali », 2026-11-15).
/// Pharmacie de garde du jour (lot RSG, 2026-11-29) : lignes tirées de la mémoire des gardes lues au serveur central, jamais d'un appel au
/// central au moment du ticket ; rien lu aujourd'hui (central injoignable, synchronisation non activée) : aucune ligne. QR de Qarib : voir ci-dessous.
/// </summary>
public sealed class ObtenirTicket(ITicketLecture tickets, IPharmacie pharmacie, Gardes.MemoireGardes? gardes = null, IHorloge? horloge = null,
    Vitrine.IDiffusionVitrineDepot? diffusion = null, Chifa.IProduitsControleChifa? produitsChifa = null, ILangueTicket? langue = null,
    Chifa.ITraitementsChifa? traitementsChifa = null)
{
    public async Task<TicketVente> ExecuterAsync(long venteId, CancellationToken ct = default)
    {
        var t = await tickets.LireAsync(venteId, ct) ?? throw new RegleMetierException("Vente introuvable.");
        var p = await pharmacie.LireAsync(ct);
        var etat = horloge is null ? null : gardes?.Lire(horloge.Aujourdhui)?.Etat;
        var garde = horloge is null ? [] : Gardes.TexteGardes.PourTicket(etat, horloge.MaintenantUtc);
        // QR de Tracodex Qarib (chantier « Diffusion ») : valeur gardée en base, jamais d'appel au central au moment du ticket ; seulement si l'option est
        // active, l'interrupteur de l'éditeur ouvert et l'officine publiée (sinon rien n'est imprimé)
        var qr = diffusion is null ? null : Vitrine.RegleDiffusionVitrine.QrTicket(await diffusion.LireAsync(ct));
        var liste = await ListeChifaAsync(t, venteId, ct);
        if (liste is null) t = t with { Lignes = await PosologiesAsync(t, venteId, ct) };
        // Langue du ticket : réglage de l'éditeur descendu du central (jamais un appel au central au moment du ticket)
        var langueTicket = langue is null ? "fr" : await langue.LireAsync(ct);
        return t with { Pharmacie = p.Nom, Adresse = p.Adresse, Telephone = p.Telephone, Nif = p.Nif, Garde = garde.Count == 0 ? null : garde, Qr = qr, ListeChifa = liste,
            Langue = langueTicket };
    }

    /// <summary>
    /// Durée et posologie écrites avec une vente avec ordonnance hors Chifa (demande du titulaire du 2026-12-16), imprimées sous le médicament
    /// (première ligne du produit) : « 1 comprimé × 3 par jour · 7 j ». Rien d'autre que ce qui a été écrit avec la vente (jamais le réglage) ;
    /// une vente CNAS ou CASNOS les porte dans sa liste CHIFA.
    /// </summary>
    private async Task<IReadOnlyList<LigneTicket>> PosologiesAsync(TicketVente t, long venteId, CancellationToken ct)
    {
        if (traitementsChifa is null || t.Statut != "validee") return t.Lignes;
        var ecrits = (await traitementsChifa.LireVenteAsync(venteId, ct)).ToDictionary(x => x.ProduitId);
        if (ecrits.Count == 0) return t.Lignes;
        var vus = new HashSet<long>();
        return t.Lignes.Select(l => l.ProduitId is { } id && ecrits.TryGetValue(id, out var e) && vus.Add(id)
            && Pharma.Domain.Ventes.RegleTraitementChifa.TexteTicket(e) is { } texte ? l with { Posologie = texte } : l).ToList();
    }

    /// <summary>
    /// Liste CHIFA du ticket (passerelle, lot P1, 2026-12-01) : vente validée en tiers payant CNAS ou CASNOS seulement ; mêmes règles que l'aperçu
    /// de la caisse (ListeChifaVente). Aucune liste si aucun produit n'est retenu. Durée et posologie : celles écrites avec la vente (script
    /// 261), sinon la durée du registre (psychotrope ou stupéfiant) et la posologie réglée pour le produit (Réglages › Chifa).
    /// </summary>
    private async Task<IReadOnlyList<Pharma.Domain.Ventes.LigneListeChifa>?> ListeChifaAsync(TicketVente t, long venteId, CancellationToken ct)
    {
        if (produitsChifa is null || t.Statut != "validee" || !Pharma.Domain.Ventes.VignettesVente.Concerne(t.Organisme)) return null;
        var ecrits = traitementsChifa is null ? new Dictionary<long, Pharma.Domain.Ventes.TraitementChifa>()
            : (await traitementsChifa.LireVenteAsync(venteId, ct)).ToDictionary(x => x.ProduitId);
        var lignes = t.Lignes.Where(l => l.ProduitId is not null).ToList();
        if (lignes.Count == 0) return null;
        var lus = (await produitsChifa.LireAsync(lignes.Select(l => l.ProduitId!.Value).Distinct().ToList(),
            horloge?.Aujourdhui ?? DateOnly.FromDateTime(DateTime.Now), ct)).ToDictionary(x => x.ProduitId);
        var entrees = lignes.Select(l =>
        {
            var id = l.ProduitId!.Value;
            var e = ecrits.GetValueOrDefault(id);
            return new Pharma.Domain.Ventes.EntreeListeChifa(id, l.Quantite, e?.DureeJours ?? l.DureeJours,
                e?.Posologie ?? lus.GetValueOrDefault(id)?.PosologieDefaut);
        }).ToList();
        var liste = Pharma.Domain.Ventes.ListeChifaVente.Construire(entrees, lus);
        return liste.Count == 0 ? null : liste;
    }
}
