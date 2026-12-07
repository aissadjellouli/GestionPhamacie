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
        public List<string> Lectures { get; } = [];
        public Task<byte[]?> LireAsync(string jeton, CancellationToken ct = default)
        {
            Lectures.Add(jeton);
            return Task.FromResult(Fichiers.GetValueOrDefault(jeton));
        }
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
            Vente(10, 1, new ProduitHistorique("Doliprane 1 g", 2, 0, false), new ProduitHistorique("Rivotril 2 mg", 1, 0, true))
                with { DatePrescription = new DateOnly(2026, 11, 28), NumeroOrdonnance = "A-12" },
            Vente(11, 1, new ProduitHistorique("Amoxicilline 1 g", 1, 1, false)) with { DatePrescription = new DateOnly(2026, 11, 30), NumeroOrdonnance = "B-7" }]);

        var h = await cas.ExecuterAsync(1, false, null, null, new DemandePage(), Employe);

        Assert.True(h.RegistreMasque);
        var masquee = h.Ventes.Lignes.Single(v => v.VenteId == 10);
        Assert.Equal(["Doliprane 1 g"], masquee.Produits.Select(p => p.Nom));
        Assert.Equal(1, masquee.ProduitsMasques);
        Assert.False(masquee.OrdonnanceScannee);
        // Médecin, date et n° de l'ordonnance d'un produit sous registre : jamais transmis sans le droit du registre
        Assert.Equal(((string?)null, (DateOnly?)null, (string?)null), (masquee.Medecin, masquee.DatePrescription, masquee.NumeroOrdonnance));
        var intacte = h.Ventes.Lignes.Single(v => v.VenteId == 11);
        Assert.Equal(("Dr Azzouz", new DateOnly(2026, 11, 30), "B-7"), (intacte.Medecin, intacte.DatePrescription!.Value, intacte.NumeroOrdonnance));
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
    public async Task Consultation_journalisee_a_chaque_page_lue_sans_donnee_de_sante()
    {
        var (cas, ventes, _, journal) = Monter(Permissions.PatientsHistorique);
        ventes.Liste.Add(Vente(10, 1, new ProduitHistorique("Doliprane 1 g", 2, 0, false)));

        await cas.ExecuterAsync(1, true, new DateOnly(2026, 11, 1), null, new DemandePage(1), Employe);
        await cas.ExecuterAsync(1, true, new DateOnly(2026, 11, 1), null, new DemandePage(2), Employe);

        // La page 2 demandée directement est tracée comme la première
        Assert.Equal([ConsulterHistoriquePatient.ActionConsultation, ConsulterHistoriquePatient.ActionConsultation], journal.Actions);
        Assert.Equal([1, 2], journal.Details.Select(d => d["page"]));
        var details = journal.Details[0];
        Assert.Equal(["au", "du", "famille", "page", "proches"], details.Keys.Order());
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
        Assert.Empty(images.Lectures);   // « rien n'est lu » : l'image n'est jamais demandée au stockage
    }

    [Fact]
    public async Task Depuis_un_ayant_droit_sans_numero_la_famille_est_celle_de_son_assure_principal()
    {
        // Enfant rattaché à l'assuré principal, sans n° d'assuré : ses seuls proches directs sont l'assuré ; la conjointe est trouvée par l'assuré
        var enfant = new FichePatient(4, "Benali", "Yanis", null, null, null, null, null, false, 0, Lien: "enfant", AssurePrincipalId: 1);
        var (ventes, images, journal) = (new Ventes(), new Images(), new JournalEspion());
        var cas = new ConsulterHistoriquePatient(ventes, new FichesFamille(Ali, Fatima, Autre, enfant), images, new DroitsFactices(Permissions.PatientsHistorique), journal);
        ventes.Liste.AddRange([Vente(10, 1), Vente(11, 2), Vente(12, 3), Vente(13, 4)]);

        var famille = await cas.ExecuterAsync(4, true, null, null, new DemandePage(), Employe);
        Assert.Equal([1L, 2L, 4L], ventes.DernierFiltre!.PatientIds.Order());
        Assert.Equal([10L, 11L, 13L], famille.Ventes.Lignes.Select(v => v.VenteId).Order());   // jamais le patient d'une autre carte
        Assert.Equal(2, famille.Proches);

        // Une vente de la conjointe, montrée dans la liste, s'ouvre depuis la fiche de l'enfant ; celle d'une autre carte reste introuvable
        ventes.Ordonnances[11] = new OrdonnanceDeVente(2, "bb.jpg", false);
        ventes.Ordonnances[12] = new OrdonnanceDeVente(3, "cc.png", false);
        images.Fichiers["bb.jpg"] = [4];
        images.Fichiers["cc.png"] = [9];
        Assert.Equal("image/jpeg", (await cas.OuvrirOrdonnanceAsync(4, 11, Employe)).TypeMime);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.OuvrirOrdonnanceAsync(4, 12, Employe));
        Assert.Equal(["bb.jpg"], images.Lectures);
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
