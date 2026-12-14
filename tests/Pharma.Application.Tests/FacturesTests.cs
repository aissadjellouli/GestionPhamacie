using Pharma.Application.Commun;
using Pharma.Application.Factures;
using Pharma.Domain.Commun;
using Pharma.Domain.Factures;

namespace Pharma.Application.Tests;

internal sealed class FacturesEnMemoire : IFactures
{
    public List<LigneVenteSource> Lignes { get; } =
    [
        // Vente 1 : patient 3, CNAS (organisme 1) ; vente 2 : patient 4, sans organisme
        new(new LigneVendue(1, "T-1", 10, "Produit A", 0, 2, 100, 400, 0), DateTime.UtcNow, 3, "Patient fictif", 1, 50, "ORD-1", false),
        new(new LigneVendue(2, "T-2", 20, "Produit B", 0, 1, 250, 0, 0), DateTime.UtcNow, 4, "Autre patient", null, null, null, false)
    ];
    public List<FactureAEcrire> Emises { get; } = [];
    public long? Remplacee { get; private set; }
    public FactureDetail? Detail { get; set; }
    public (long Id, bool Hors, string? Motif)? Suivi { get; private set; }

    public Task<IReadOnlyList<LigneVenteSource>> CandidatesAsync(string part, long? p, long? o, DateOnly du, DateOnly au, string? q, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LigneVenteSource>>(Lignes);
    public Task<IReadOnlyList<LigneVenteSource>> LignesDesVentesAsync(IReadOnlyList<long> ventes, string part, long? sauf, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LigneVenteSource>>(Lignes.Where(l => ventes.Contains(l.Ligne.VenteId)).ToList());
    public Task<decimal> PayeAuComptoirAsync(IReadOnlyList<long> ventes, CancellationToken ct = default) => Task.FromResult(100m);
    public int Delai { get; set; } = 30;
    public Task<int> DelaiPaiementAsync(Destinataire d, long id, CancellationToken ct = default) => Task.FromResult(d == Destinataire.Patient ? 30 : Delai);
    public Task<(string Nom, string? Infos)?> DestinataireAsync(Destinataire d, long id, CancellationToken ct = default) =>
        Task.FromResult<(string, string?)?>(("Destinataire fictif", null));
    public Task<(long Id, string Numero)> EmettreAsync(FactureAEcrire f, long? remplaceId, CancellationToken ct = default)
    {
        Emises.Add(f);
        Remplacee = remplaceId;
        return Task.FromResult((100L + Emises.Count, $"F-2026-{Emises.Count:0000}"));
    }
    public List<FactureResume> AEncaisser { get; } = [];
    public Task<IReadOnlyList<FactureResume>> AEncaisserParIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<FactureResume>>(AEncaisser.Where(f => ids.Contains(f.Id)).ToList());
    public Task<ListeFactures> PageAsync(FiltreFactures f, Pharma.Application.Commun.DemandePage p, CancellationToken ct = default) =>
        Task.FromResult(new ListeFactures(new Pharma.Application.Commun.Page<FactureResume>([], 0, p.Page, p.Taille), 0, 0));
    public Task<IReadOnlyList<FactureResume>> ListerAsync(FiltreFactures f, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<FactureResume>>([]);
    public Task<FactureDetail?> DetailAsync(long id, int? v, CancellationToken ct = default) => Task.FromResult(Detail);
    public Task<IReadOnlyList<EvenementFacture>> HistoriqueAsync(long id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<EvenementFacture>>([]);
    public Task RejeterAsync(long id, string motif, CancellationToken ct = default) => Task.CompletedTask;
    public Task LeverRejetAsync(long id, CancellationToken ct = default) => Task.CompletedTask;
    public Task CorrigerAsync(long id, FactureAEcrire f, string? motif, CancellationToken ct = default) { Emises.Add(f); return Task.CompletedTask; }
    public Task HorsSuiviAsync(long id, bool h, string? m, CancellationToken ct = default) { Suivi = (id, h, m); return Task.CompletedTask; }
    public Task<IReadOnlyList<ClientFacture>> ClientsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ClientFacture>>([]);
    public Task<long> EnregistrerClientAsync(ClientFacture c, CancellationToken ct = default) => Task.FromResult(1L);
    /// <summary>Organismes enregistrés (aucun par défaut) ; l'enregistrement crée (id null) ou remplace.</summary>
    public List<OrganismeFiche> Organismes { get; } = [];
    public Task<IReadOnlyList<OrganismeFiche>> OrganismesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<OrganismeFiche>>(Organismes.ToList());
    public Task<long> EnregistrerOrganismeAsync(OrganismeFiche o, CancellationToken ct = default)
    {
        var id = o.Id ?? (Organismes.Count == 0 ? 1 : Organismes.Max(x => x.Id!.Value) + 1);
        Organismes.RemoveAll(x => x.Id == id);
        Organismes.Add(o with { Id = id });
        return Task.FromResult(id);
    }
}

public class FacturesTests
{
    private static Facturation Cas(FacturesEnMemoire f, string droit = "factures.gerer") =>
        new(f, new DroitsFactices(droit), new HorlogeFixe(new DateOnly(2026, 11, 9)), new JournalEspion());

    private static DemandeFacture Demande(string dest, long? patient = null, long? organisme = null, params long[] ventes) =>
        new(dest, patient, null, organisme, null, null, null, ventes, [], null);

    private static FactureDetail Detail(string statut) => new(
        new FactureResume(101, "facture", "F-2026-0001", new DateOnly(2026, 11, 9), "organisme", "CNAS", 560, 0, 0, 0, 560, statut, 1, false, null,
            null, null, null, statut == "rejetee" ? "Taux erroné" : null, 1),
        null, null, null, null, null, 560, 0, null, null, "Employé", [], []);

    [Fact]
    public async Task Facture_organisme_part_prise_en_charge_sans_deja_paye()
    {
        var f = new FacturesEnMemoire();
        await Cas(f).EmettreAsync(Demande("organisme", organisme: 1, ventes: 1), 5);
        Assert.Equal((400m, 0m), (f.Emises[0].Totaux.Ttc, f.Emises[0].DejaPaye));
        Assert.Equal(1L, f.Emises[0].OrganismeId);
    }

    [Fact]
    public async Task Facture_patient_refuse_la_vente_d_un_autre_patient_et_compte_le_deja_paye()
    {
        var f = new FacturesEnMemoire();
        await Cas(f).EmettreAsync(Demande("patient", patient: 3, ventes: 1), 5);
        Assert.Equal((100m, 100m), (f.Emises[0].Totaux.Ttc, f.Emises[0].DejaPaye));
        await Assert.ThrowsAsync<RegleMetierException>(() => Cas(f).EmettreAsync(Demande("patient", patient: 3, ventes: [1, 2]), 5));
    }

    [Fact]
    public async Task Vente_deja_facturee_ou_hors_organisme_refusee()
    {
        var f = new FacturesEnMemoire();
        await Assert.ThrowsAsync<RegleMetierException>(() => Cas(f).EmettreAsync(Demande("organisme", organisme: 1, ventes: 2), 5));
        f.Lignes[0] = f.Lignes[0] with { DejaFacturee = true };
        await Assert.ThrowsAsync<RegleMetierException>(() => Cas(f).EmettreAsync(Demande("organisme", organisme: 1, ventes: 1), 5));
        await Assert.ThrowsAsync<DroitRefuseException>(() => Cas(new FacturesEnMemoire(), "caisse.vendre").EmettreAsync(Demande("organisme", organisme: 1, ventes: 1), 5));
    }

    [Fact]
    public async Task Remplacement_seulement_apres_rejet_et_garde_le_destinataire()
    {
        var f = new FacturesEnMemoire { Detail = Detail("emise") };
        await Assert.ThrowsAsync<RegleMetierException>(() => Cas(f).RemplacerAsync(101, Demande("organisme", organisme: 1, ventes: 1), 5));
        f.Detail = Detail("rejetee");
        // Le destinataire demandé est ignoré : celui de la facture rejetée est repris
        await Cas(f).RemplacerAsync(101, Demande("patient", patient: 3, ventes: 1), 5);
        Assert.Equal((101L, Destinataire.Organisme), (f.Remplacee!.Value, f.Emises[0].Destinataire));
    }

    [Fact]
    public async Task Facture_soldee_rejet_correction_et_remplacement_reserves_au_titulaire()
    {
        static FactureDetail Soldee(string statut) { var d = Detail(statut); return d with { Resume = d.Resume with { Reste = 0 } }; }
        var f = new FacturesEnMemoire { Detail = Soldee("emise") };
        var titulaire = new Facturation(f, new DroitsFactices("factures.gerer") { Titulaire = true }, new HorlogeFixe(new DateOnly(2026, 11, 9)), new JournalEspion());

        // Payée en entier : l'employé qui gère les factures ne peut pas la rejeter, le titulaire oui
        await Assert.ThrowsAsync<DroitRefuseException>(() => Cas(f).RejeterAsync(101, "Quantité erronée", 5));
        await titulaire.RejeterAsync(101, "Quantité erronée", 5);

        // Rejetée et soldée : remplacement par le titulaire seulement ; la correction sous le même numéro n'existe plus (2026-12-13)
        f.Detail = Soldee("rejetee");
        await Assert.ThrowsAsync<DroitRefuseException>(() => Cas(f).RemplacerAsync(101, Demande("organisme", organisme: 1, ventes: 1), 5));
        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => titulaire.CorrigerAsync(101, Demande("organisme", organisme: 1, ventes: 1), "Quantité", 5));
        Assert.Equal(Facturation.MessageCorrectionInterdite, refus.Message);
        await titulaire.RemplacerAsync(101, Demande("organisme", organisme: 1, ventes: 1), 5);
        Assert.Equal(101L, f.Remplacee);

        // Pas encore payée : l'employé rejette et remplace ; la correction est refusée sans rien écrire
        f.Detail = Detail("emise");
        await Cas(f).RejeterAsync(101, "Taux erroné", 5);
        f.Detail = Detail("rejetee");
        var emises = f.Emises.Count;
        await Assert.ThrowsAsync<RegleMetierException>(() => Cas(f).CorrigerAsync(101, Demande("organisme", organisme: 1, ventes: 1), "Taux", 5));
        Assert.Equal(emises, f.Emises.Count);
    }

    [Fact]
    public async Task Retrait_du_suivi_demande_un_motif()
    {
        var f = new FacturesEnMemoire { Detail = Detail("emise") };
        await Assert.ThrowsAsync<RegleMetierException>(() => Cas(f).SuiviAsync(101, true, " ", 5));
        await Cas(f).SuiviAsync(101, true, "Créance abandonnée", 5);
        Assert.Equal((101L, true, "Créance abandonnée"), f.Suivi);
    }

    [Fact]
    public async Task Avoir_limite_au_montant_de_la_facture()
    {
        var f = new FacturesEnMemoire { Detail = Detail("emise") };
        await Cas(f).AvoirAsync(101, 60, "Boîte retournée", 5);
        Assert.Equal(("avoir", 60m, 101L), (f.Emises[0].Type, f.Emises[0].Totaux.Ttc, f.Emises[0].FactureOrigineId!.Value));
        await Assert.ThrowsAsync<RegleMetierException>(() => Cas(f).AvoirAsync(101, 600, "Trop", 5));
    }

    [Fact]
    public async Task Ligne_de_l_avoir_porte_le_prix_unitaire_de_l_avoir_et_non_celui_de_la_facture()
    {
        // Recette 2026-11-15 (AV-2026-0005) : quantité × P.U. = montant de l'avoir (500), jamais le prix de la facture (560 ici)
        var f = new FacturesEnMemoire { Detail = Detail("emise") };
        await Cas(f).AvoirAsync(101, 500, "Geste commercial", 5);
        var ligne = Assert.Single(f.Emises[0].Lignes);
        Assert.Equal((1m, 500m, 500m), (ligne.Quantite, ligne.PrixUnitaireTtc, ligne.MontantTtc));
        Assert.Equal(ligne.MontantTtc, ligne.Quantite * ligne.PrixUnitaireTtc);
    }
}
