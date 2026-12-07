using Pharma.Application.Commun;
using Pharma.Application.Rapports;
using Pharma.Domain.Commun;
using Pharma.Domain.Rapports;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

internal sealed class RemisesDonsEnMemoire : IRemisesDons
{
    public List<ActiviteCaissierPoste> Lignes { get; } = [];
    public List<PatientBeneficiaire> Patients { get; } = [];
    public FiltreBeneficiaires? Filtre { get; private set; }
    public int SansPatient { get; set; }
    public Task<IReadOnlyList<ActiviteCaissierPoste>> ParCaissierEtPosteAsync(DateOnly du, DateOnly au, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ActiviteCaissierPoste>>(Lignes);
    public Task<Page<PatientBeneficiaire>> BeneficiairesAsync(FiltreBeneficiaires filtre, DemandePage page, CancellationToken ct = default)
    {
        Filtre = filtre;
        return Task.FromResult(new Page<PatientBeneficiaire>(Patients, Patients.Count, page.Page, page.Taille));
    }
    public Task<int> VentesReduitesSansPatientAsync(DateOnly du, DateOnly au, CancellationToken ct = default) => Task.FromResult(SansPatient);
}

/// <summary>
/// Remises et dons par caissier et par poste, et patients bénéficiaires (2026-12-07) : noms des caissiers réservés au titulaire ; liste des
/// patients sous le droit des rapports ET celui de l'historique des patients, consultation journalisée sans nom ni produit.
/// </summary>
public class RemisesDonsTests
{
    private static readonly PeriodeRapport Mois = PeriodeRapport.Calculer(TypePeriode.Mois, new DateOnly(2026, 12, 7));

    private static RemisesDonsEnMemoire Depot()
    {
        var d = new RemisesDonsEnMemoire();
        d.Lignes.AddRange([
            new(2, "Amel", "Caisse 1", 10, 2, 300, 1, 50),
            new(2, "Amel", "Caisse 2", 5, 1, 100, 0, 0),
            new(3, "Samir", "Caisse 1", 8, 0, 0, 3, 900),
            new(3, "Samir", "", 1, 0, 0, 0, 0)]);
        return d;
    }

    [Fact]
    public async Task Sans_le_droit_des_rapports_refus()
    {
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new ObtenirRemisesDons(Depot(), new DroitsFactices(Permissions.CaisseVendre)).ExecuterAsync(Mois, 7));
        Assert.Equal(Permissions.RapportsVentes, e.Permission);
    }

    [Fact]
    public async Task Titulaire_totaux_par_caissier_et_par_poste_le_plus_gros_montant_d_abord()
    {
        var r = await new ObtenirRemisesDons(Depot(), new DroitsFactices(Permissions.RapportsVentes) { Titulaire = true }).ExecuterAsync(Mois, 7);

        Assert.False(r.NomsReserves);
        Assert.Equal(new LigneRemisesDons("Samir", 3, 9, 0, 0, 3, 900), r.ParCaissier![0]);
        Assert.Equal(new LigneRemisesDons("Amel", 2, 15, 3, 400, 1, 50), r.ParCaissier[1]);
        Assert.Equal(new LigneRemisesDons("Caisse 1", null, 18, 2, 300, 4, 950), r.ParPoste[0]);
        Assert.Equal(new LigneRemisesDons("Caisse 2", null, 5, 1, 100, 0, 0), r.ParPoste[1]);
        Assert.Equal(new LigneRemisesDons(ObtenirRemisesDons.SansSession, null, 1, 0, 0, 0, 0), r.ParPoste[2]);
        Assert.Equal(new LigneRemisesDons("Total", null, 24, 3, 400, 4, 950), r.Total);
    }

    [Fact]
    public async Task Autre_employe_par_poste_seulement_jamais_de_nom_de_caissier()
    {
        var r = await new ObtenirRemisesDons(Depot(), new DroitsFactices(Permissions.RapportsVentes)).ExecuterAsync(Mois, 7);
        Assert.True(r.NomsReserves);
        Assert.Null(r.ParCaissier);
        Assert.Equal(3, r.ParPoste.Count);
        Assert.All(r.ParPoste, l => Assert.Null(l.EmployeId));
    }

    private static PatientBeneficiaire Patient() =>
        new(1, "Benali Ali", true, "assure", "CNAS", 4, 5200, 1, 150, 2, 600, new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc), "Amel, Samir", "Parapharmacie", "Médicament", 61);

    [Theory]
    [InlineData(Permissions.RapportsVentes, Permissions.PatientsHistorique)]
    [InlineData(Permissions.PatientsHistorique, Permissions.RapportsVentes)]
    public async Task Liste_des_patients_il_faut_les_deux_droits(string possede, string manquant)
    {
        var (depot, journal) = (Depot(), new JournalEspion());
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new ListerBeneficiairesRemises(depot, new DroitsFactices(possede), journal).ExecuterAsync(Mois, null, null, new DemandePage(), 7));
        Assert.Equal(manquant, e.Permission);
        Assert.Null(depot.Filtre);
        Assert.Empty(journal.Actions);
    }

    [Fact]
    public async Task Titulaire_filtre_par_type_et_par_caissier_et_la_consultation_est_journalisee_sans_nom()
    {
        var (depot, journal) = (Depot(), new JournalEspion());
        depot.Patients.Add(Patient());
        depot.SansPatient = 6;
        depot.Lignes.Add(new(4, "Zohra", "Caisse 2", 12, 0, 0, 0, 0));   // a vendu, mais sans remise ni don : jamais proposée dans le filtre
        var cas = new ListerBeneficiairesRemises(depot, new DroitsFactices(Permissions.RapportsVentes, Permissions.PatientsHistorique) { Titulaire = true }, journal);

        var r = await cas.ExecuterAsync(Mois, " DON ", 3, new DemandePage(), 7);
        await cas.ExecuterAsync(Mois, "don", 3, new DemandePage(2), 7);

        Assert.Equal(new FiltreBeneficiaires(Mois.Du, Mois.Au, "don", 3), depot.Filtre);
        Assert.Equal("Amel, Samir", r.Page.Lignes[0].Caissiers);
        // Seuls ceux qui ont accordé une remise ou un don, une fois chacun même sur deux caisses (les nombres par caissier viennent de la
        // base : RemisesDonsSqlTests)
        Assert.Equal(["Amel", "Samir"], r.Caissiers.Select(c => c.Nom));
        Assert.Equal(6, r.VentesSansPatient);
        // Chaque page lue est journalisée, avec son numéro : aucune partie de la liste ne se lit sans trace
        Assert.Equal([ListerBeneficiairesRemises.ActionConsultation, ListerBeneficiairesRemises.ActionConsultation], journal.Actions);
        Assert.Equal(["au", "du", "page", "patients", "type"], journal.Details[0].Keys.Order());
        Assert.Equal([1, 2], journal.Details.Select(d => d["page"]));
    }

    [Fact]
    public async Task Autre_employe_ni_nom_ni_filtre_de_caissier()
    {
        var depot = Depot();
        depot.Patients.Add(Patient());
        var r = await new ListerBeneficiairesRemises(depot, new DroitsFactices(Permissions.RapportsVentes, Permissions.PatientsHistorique), new JournalEspion())
            .ExecuterAsync(Mois, "tous", 3, new DemandePage(), 7);

        Assert.Equal(new FiltreBeneficiaires(Mois.Du, Mois.Au, null, null), depot.Filtre);
        Assert.True(r.NomsReserves);
        Assert.Empty(r.Caissiers);
        Assert.Null(r.Page.Lignes[0].Caissiers);
        Assert.Equal("Benali Ali", r.Page.Lignes[0].Patient);
    }

    [Fact]
    public async Task Type_inconnu_refuse()
    {
        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            new ListerBeneficiairesRemises(Depot(), new DroitsFactices(Permissions.RapportsVentes, Permissions.PatientsHistorique), new JournalEspion())
                .ExecuterAsync(Mois, "cadeau", null, new DemandePage(), 7));
        Assert.Equal("type", e.Champ);
    }
}
