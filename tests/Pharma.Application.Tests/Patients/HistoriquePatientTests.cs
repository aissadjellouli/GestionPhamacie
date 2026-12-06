using Pharma.Application.Commun;
using Pharma.Application.Ordonnances;
using Pharma.Application.Patients;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests.Patients;

/// <summary>
/// Historique des achats d'un patient (2026-12-06, script 219) : droit « patients.historique », famille de la même carte sur demande, produits
/// sous registre réservés au droit « psychotropes.registre », ordonnance scannée d'une vente du patient seulement, consultations journalisées
/// sans donnée de santé. Dépôts simulés en mémoire.
/// </summary>
public class HistoriquePatientTests
{
    private const long Employe = 7;

    private static readonly FichePatient Ali = new(1, "Benali", "Ali", null, null, null, "850123456789/00", null, false, 0, Lien: "assure");
    private static readonly FichePatient Fatima = new(2, "Benali", "Fatima", null, null, null, "850123456789/01", null, false, 0, Lien: "conjoint", AssurePrincipalId: 1);
    private static readonly FichePatient Autre = new(3, "Cherif", "Omar", null, null, null, "770999888777/00", null, false, 0);

    private sealed class Ventes : IHistoriquePatient
    {
        public List<VenteHistorique> Liste { get; } = [];
        public Dictionary<long, OrdonnanceDeVente> Ordonnances { get; } = [];
        public FiltreHistoriquePatient? DernierFiltre { get; private set; }

        public Task<Page<VenteHistorique>> PageAsync(FiltreHistoriquePatient f, DemandePage page, CancellationToken ct = default)
        {
            DernierFiltre = f;
            var lignes = Liste.Where(v => f.PatientIds.Contains(v.BeneficiaireId)).ToList();
            return Task.FromResult(new Page<VenteHistorique>(lignes, lignes.Count, page.Page, page.Taille));
        }

        public Task<OrdonnanceDeVente?> OrdonnanceAsync(long venteId, CancellationToken ct = default) =>
            Task.FromResult(Ordonnances.GetValueOrDefault(venteId));
    }

    private sealed class Images : IStockageOrdonnances
    {
        public Dictionary<string, byte[]> Fichiers { get; } = [];
        public Task<string> EnregistrerAsync(byte[] contenu, string extension, CancellationToken ct = default) => throw new NotSupportedException();
        public bool Existe(string jeton) => Fichiers.ContainsKey(jeton);
        public Task<byte[]?> LireAsync(string jeton, CancellationToken ct = default) => Task.FromResult(Fichiers.GetValueOrDefault(jeton));
    }

    private static VenteHistorique Vente(long id, long beneficiaire, params ProduitHistorique[] produits) =>
        new(id, $"V-{id}", new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc), "libre", beneficiaire, "x", null, null, "Dr Azzouz", null, null, true, produits);

    private static (ConsulterHistoriquePatient Cas, Ventes Ventes, Images Images, JournalEspion Journal) Monter(params string[] droits)
    {
        var (ventes, images, journal) = (new Ventes(), new Images(), new JournalEspion());
        return (new ConsulterHistoriquePatient(ventes, new FichesFamille(Ali, Fatima, Autre), images, new DroitsFactices(droits), journal), ventes, images, journal);
    }

    [Fact]
    public async Task Sans_le_droit_l_historique_est_refuse_et_rien_n_est_lu_ni_journalise()
    {
        var (cas, ventes, _, journal) = Monter(Permissions.CaisseVendre, Permissions.PsychotropesRegistre);
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(1, false, null, null, new DemandePage(), Employe));
        Assert.Equal(Permissions.PatientsHistorique, e.Permission);
        Assert.Null(ventes.DernierFiltre);
        Assert.Empty(journal.Actions);
    }

    [Fact]
    public async Task Patient_seul_par_defaut_et_famille_de_la_meme_carte_sur_demande()
    {
        var (cas, ventes, _, _) = Monter(Permissions.PatientsHistorique);
        ventes.Liste.AddRange([Vente(10, 1), Vente(11, 2), Vente(12, 3)]);

        var seul = await cas.ExecuterAsync(1, false, null, null, new DemandePage(), Employe);
        Assert.Equal([1L], ventes.DernierFiltre!.PatientIds);
        Assert.Equal([10L], seul.Ventes.Lignes.Select(v => v.VenteId));
        Assert.Equal(0, seul.Proches);
        Assert.Equal("Benali Ali", seul.Patient);

        var famille = await cas.ExecuterAsync(1, true, null, null, new DemandePage(), Employe);
        Assert.Equal([1L, 2L], ventes.DernierFiltre!.PatientIds);
        Assert.Equal([10L, 11L], famille.Ventes.Lignes.Select(v => v.VenteId));   // jamais le patient d'une autre carte
        Assert.Equal(1, famille.Proches);
    }

    [Fact]
    public async Task Sans_le_droit_du_registre_les_produits_sous_registre_sont_retires_comptes_et_l_ordonnance_n_est_plus_proposee()
    {
        var (cas, ventes, _, _) = Monter(Permissions.PatientsHistorique);
        ventes.Liste.AddRange([
            Vente(10, 1, new ProduitHistorique("Doliprane 1 g", 2, 0, false), new ProduitHistorique("Rivotril 2 mg", 1, 0, true)),
            Vente(11, 1, new ProduitHistorique("Amoxicilline 1 g", 1, 1, false))]);

        var h = await cas.ExecuterAsync(1, false, null, null, new DemandePage(), Employe);

        Assert.True(h.RegistreMasque);
        var masquee = h.Ventes.Lignes.Single(v => v.VenteId == 10);
        Assert.Equal(["Doliprane 1 g"], masquee.Produits.Select(p => p.Nom));
        Assert.Equal(1, masquee.ProduitsMasques);
        Assert.False(masquee.OrdonnanceScannee);
        var intacte = h.Ventes.Lignes.Single(v => v.VenteId == 11);
        Assert.Equal(0, intacte.ProduitsMasques);
        Assert.True(intacte.OrdonnanceScannee);
        Assert.Equal(1, intacte.Produits[0].QuantiteRendue);
    }

    [Fact]
    public async Task Avec_le_droit_du_registre_tout_est_montre()
    {
        var (cas, ventes, _, _) = Monter(Permissions.PatientsHistorique, Permissions.PsychotropesRegistre);
        ventes.Liste.Add(Vente(10, 1, new ProduitHistorique("Rivotril 2 mg", 1, 0, true)));

        var h = await cas.ExecuterAsync(1, false, null, null, new DemandePage(), Employe);

        Assert.False(h.RegistreMasque);
        var v = Assert.Single(h.Ventes.Lignes);
        Assert.Equal(["Rivotril 2 mg"], v.Produits.Select(p => p.Nom));
        Assert.Equal(0, v.ProduitsMasques);
        Assert.True(v.OrdonnanceScannee);
    }

    [Fact]
    public async Task Consultation_journalisee_a_l_ouverture_sans_donnee_de_sante_et_pas_aux_pages_suivantes()
    {
        var (cas, ventes, _, journal) = Monter(Permissions.PatientsHistorique);
        ventes.Liste.Add(Vente(10, 1, new ProduitHistorique("Doliprane 1 g", 2, 0, false)));

        await cas.ExecuterAsync(1, true, new DateOnly(2026, 11, 1), null, new DemandePage(1), Employe);
        await cas.ExecuterAsync(1, true, new DateOnly(2026, 11, 1), null, new DemandePage(2), Employe);

        Assert.Equal([ConsulterHistoriquePatient.ActionConsultation], journal.Actions);
        var details = Assert.Single(journal.Details);
        Assert.Equal(["au", "du", "famille", "proches"], details.Keys.Order());
        Assert.Equal(true, details["famille"]);
        Assert.Equal(1, details["proches"]);
    }

    [Fact]
    public async Task Periode_inversee_ou_patient_inconnu_refuses()
    {
        var (cas, _, _, journal) = Monter(Permissions.PatientsHistorique);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(1, false, new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 1), new DemandePage(), Employe));
        Assert.Equal("au", e.Champ);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(99, false, null, null, new DemandePage(), Employe));
        Assert.Empty(journal.Actions);
    }

    [Fact]
    public async Task Ordonnance_ouverte_pour_une_vente_du_patient_ou_d_un_proche_et_journalisee()
    {
        var (cas, ventes, images, journal) = Monter(Permissions.PatientsHistorique);
        ventes.Ordonnances[10] = new OrdonnanceDeVente(1, "aa.png", false);
        ventes.Ordonnances[11] = new OrdonnanceDeVente(2, "bb.jpg", false);
        images.Fichiers["aa.png"] = [1, 2, 3];
        images.Fichiers["bb.jpg"] = [4];

        var (contenu, type) = await cas.OuvrirOrdonnanceAsync(1, 10, Employe);
        Assert.Equal([1, 2, 3], contenu);
        Assert.Equal("image/png", type);
        Assert.Equal("image/jpeg", (await cas.OuvrirOrdonnanceAsync(1, 11, Employe)).TypeMime);   // vente de la conjointe, même carte

        Assert.Equal([ConsulterHistoriquePatient.ActionOrdonnance, ConsulterHistoriquePatient.ActionOrdonnance], journal.Actions);
        Assert.Equal(["patient"], journal.Details[0].Keys);
    }

    [Fact]
    public async Task Ordonnance_d_un_autre_patient_introuvable_et_rien_n_est_lu()
    {
        var (cas, ventes, images, journal) = Monter(Permissions.PatientsHistorique, Permissions.PsychotropesRegistre);
        ventes.Ordonnances[12] = new OrdonnanceDeVente(3, "cc.png", false);
        images.Fichiers["cc.png"] = [9];

        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.OuvrirOrdonnanceAsync(1, 12, Employe));
        Assert.Equal("Vente introuvable.", e.Message);
        Assert.Equal("Vente introuvable.", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.OuvrirOrdonnanceAsync(1, 404, Employe))).Message);
        Assert.Empty(journal.Actions);
    }

    [Fact]
    public async Task Ordonnance_d_une_vente_sous_registre_reservee_au_droit_du_registre()
    {
        var (sans, ventes, images, journal) = Monter(Permissions.PatientsHistorique);
        ventes.Ordonnances[10] = new OrdonnanceDeVente(1, "aa.png", true);
        images.Fichiers["aa.png"] = [1];
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => sans.OuvrirOrdonnanceAsync(1, 10, Employe));
        Assert.Equal(Permissions.PsychotropesRegistre, e.Permission);
        Assert.Empty(journal.Actions);

        var (avec, ventes2, images2, _) = Monter(Permissions.PatientsHistorique, Permissions.PsychotropesRegistre);
        ventes2.Ordonnances[10] = new OrdonnanceDeVente(1, "aa.png", true);
        images2.Fichiers["aa.png"] = [1];
        Assert.Equal([1], (await avec.OuvrirOrdonnanceAsync(1, 10, Employe)).Contenu);
    }

    [Fact]
    public async Task Vente_sans_scan_ou_image_absente_du_serveur_message_clair_sans_journal()
    {
        var (cas, ventes, _, journal) = Monter(Permissions.PatientsHistorique);
        ventes.Ordonnances[10] = new OrdonnanceDeVente(1, null, false);
        ventes.Ordonnances[11] = new OrdonnanceDeVente(1, "perdue.png", false);

        Assert.Equal("Aucune ordonnance scannée pour cette vente.", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.OuvrirOrdonnanceAsync(1, 10, Employe))).Message);
        Assert.Equal("Image de l’ordonnance introuvable sur le serveur.", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.OuvrirOrdonnanceAsync(1, 11, Employe))).Message);
        Assert.Empty(journal.Actions);
    }
}
