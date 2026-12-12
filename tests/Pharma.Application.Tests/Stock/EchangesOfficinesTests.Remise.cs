using Pharma.Application.Commun;
using Pharma.Application.Referentiels;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests.Stock;

/// <summary>
/// Lot 2c-4 (« go 2C-4 » du 2026-12-09) : remise d'une demande reçue acceptée par un échange donné. Lots du produit reconnu, ni bloqués ni
/// périmés, chaque ligne accordée servie en entier ; échange écrit d'abord (demande reliée), puis remise annoncée au central ; central
/// injoignable : la relève l'annonce ; demande plus acceptée au central : avertissement. Préparation : lots proposés, péremption la plus proche d'abord.
/// </summary>
public partial class EchangesOfficinesTests
{
    private static DemandeRecue DemandeAcceptee(long? confrere = 10, long? echange = null, string etat = "acceptee") =>
        DemandeRecueEssai(3, etat) with { ConfrereId = confrere, Reponse = [new(1, 3), new(2, 0)], EchangeId = echange, EchangeNumero = echange is null ? null : "ECH-2026-00009" };

    private static (GererDemandesRecues Cas, ReseauFaux Depot, CentralConfreres Central, Faux Base) CreerRemise(DemandeRecue? d = null)
    {
        var depot = new ReseauFaux();
        depot.Recues[3] = d ?? DemandeAcceptee();
        depot.ProduitsLocaux[1] = 1;   // Doliprane 1 g reconnu ; Amoxicilline (non accordée) inconnue
        var central = new CentralConfreres();
        var b = new Faux();
        var s = new Signaux();
        return (new GererDemandesRecues(depot, central, SyncReseau(), new CertificatReseau(true), new Horloge(), new Droits(), new MotifsActifs(new MotifsRefus()),
            b, s, new EnregistrerEchange(b, new Droits(), new Horloge(), s)), depot, central, b);
    }

    [Fact]
    public async Task Accepter_la_demande_d_une_legere_refuse_un_psychotrope_accorde()
    {
        // H2-5 (central 126) : une demande reçue d'une officine légère (fiche reliée) ne peut pas faire accorder un psychotrope ou un stupéfiant
        var (cas, depot, central, b) = CreerRemise(DemandeRecueEssai() with { ConfrereId = 10 });
        b.Confreres[10] = b.Confreres[10] with { OfficineLegere = true };
        depot.ProduitsLocaux[1] = 1;
        depot.ProduitsLocaux[2] = 2;   // Rivotril 2 mg : sous registre
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.AccepterAsync(3, [new(1, 3), new(2, 1)], Assistant));
        Assert.Contains("officine légère", e.Message);
        Assert.Empty(central.Appels);

        await cas.AccepterAsync(3, [new(1, 3), new(2, 0)], Assistant);   // psychotrope non accordé : la réponse part
        Assert.True(central.Reponse!.Value.Accepte);
    }

    [Fact]
    public async Task Accepter_la_demande_d_un_confrere_equipe_garde_le_psychotrope()
    {
        var (cas, depot, central, _) = CreerRemise(DemandeRecueEssai() with { ConfrereId = 10 });
        depot.ProduitsLocaux[2] = 2;
        await cas.AccepterAsync(3, [new(1, 3), new(2, 1)], Assistant);
        Assert.True(central.Reponse!.Value.Accepte);
    }

    [Fact]
    public async Task Remettre_ecrit_l_echange_donne_relie_puis_annonce_les_lots_au_central()
    {
        var (cas, depot, central, b) = CreerRemise();
        var r = await cas.RemettreAsync(3, "achat", [new(1, 100, 3)], Assistant);
        Assert.Null(r.Avertissement);
        Assert.Equal("donne", b.Ecrit!.Sens);
        Assert.Equal(10, b.Ecrit.ConfrereId);
        Assert.Equal(3, b.Ecrit.Remise!.DemandeRecueId);
        Assert.Equal([new LotRemis(1, "L100", new(2027, 6, 30), 3)], b.Ecrit.Remise.Lots);
        Assert.Equal("DEM-2026-00007", b.Journal!.Details!["demande_recue"]);
        Assert.Equal(b.Ecrit.Remise.Lots, central.LotsRemis);
        Assert.Equal([3L], depot.Remises);
    }

    [Theory]
    [InlineData(100, 2, "3 boîte(s) accordée(s), 2 choisie(s)")]
    [InlineData(101, 3, "choisissez un lot de ce produit")]
    [InlineData(103, 3, "lot bloqué")]
    [InlineData(102, 3, "lot périmé")]
    [InlineData(100, 1000, "de 1 à 999 boîtes")]
    public async Task Remise_refusee_avant_toute_ecriture(long lot, int quantite, string attendu)
    {
        var (cas, _, central, b) = CreerRemise();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.RemettreAsync(3, "achat", [new(1, lot, quantite)], Assistant));
        Assert.Contains(attendu, e.Message);
        Assert.Null(b.Ecrit);
        Assert.DoesNotContain("remettre", central.Appels);
    }

    [Fact]
    public async Task Ligne_non_accordee_ne_se_remet_pas()
    {
        var (cas, _, _, b) = CreerRemise();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.RemettreAsync(3, "achat", [new(1, 100, 3), new(2, 104, 1)], Assistant));
        Assert.Contains("aucune boîte accordée", e.Message);
        Assert.Null(b.Ecrit);
    }

    [Fact]
    public async Task Sans_fiche_reliee_ou_deja_servie_ou_non_acceptee_la_remise_est_refusee()
    {
        var (sansFiche, _, _, _) = CreerRemise(DemandeAcceptee(confrere: null));
        Assert.Contains("Confrères", (await Assert.ThrowsAsync<RegleMetierException>(() => sansFiche.RemettreAsync(3, "achat", [new(1, 100, 3)], Assistant))).Message);
        var (servie, _, _, _) = CreerRemise(DemandeAcceptee(echange: 9));
        Assert.Contains("déjà servie", (await Assert.ThrowsAsync<RegleMetierException>(() => servie.RemettreAsync(3, "achat", [new(1, 100, 3)], Assistant))).Message);
        var (envoyee, _, _, _) = CreerRemise(DemandeAcceptee(etat: "envoyee"));
        Assert.Contains("pas acceptée", (await Assert.ThrowsAsync<RegleMetierException>(() => envoyee.RemettreAsync(3, "achat", [new(1, 100, 3)], Assistant))).Message);
    }

    [Fact]
    public async Task Remise_exige_le_droit_d_echanger_et_refuse_le_montant_libre()
    {
        var (cas, _, _, b) = CreerRemise();
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.RemettreAsync(3, "achat", [new(1, 100, 3)], Vendeur));
        Assert.Contains("prix d’achat ou au prix public",
            (await Assert.ThrowsAsync<RegleMetierException>(() => cas.RemettreAsync(3, "libre", [new(1, 100, 3)], Assistant))).Message);
        Assert.Null(b.Ecrit);
    }

    [Fact]
    public async Task Central_injoignable_a_la_remise_l_echange_reste_et_la_releve_l_annoncera()
    {
        var (cas, depot, central, b) = CreerRemise();
        central.Panne = new HttpRequestException("refusé");
        // La préparation ne contacte pas le central ; la panne n'arrive qu'à l'annonce
        var r = await cas.RemettreAsync(3, "public", [new(1, 100, 3)], Assistant);
        Assert.NotNull(b.Ecrit);
        Assert.Contains("injoignable", r.Avertissement);
        Assert.Empty(depot.Remises);
    }

    [Fact]
    public async Task Demande_annulee_au_central_entre_temps_avertit_l_employe()
    {
        var (cas, depot, central, b) = CreerRemise();
        central.StatutEcriture = "fige";
        var r = await cas.RemettreAsync(3, "achat", [new(1, 100, 3)], Assistant);
        Assert.NotNull(b.Ecrit);
        Assert.Contains("échange reçu", r.Avertissement);
        Assert.Empty(depot.Remises);
    }

    [Fact]
    public async Task Preparation_propose_les_lots_donnables_peremption_proche_d_abord()
    {
        var (cas, _, _, b) = CreerRemise();
        b.Lots[105] = new(105, 1, "Doliprane 1 g", "L105", new(2027, 1, 31), 2, false, false, 120m, 195m);
        var p = await cas.PreparerRemiseAsync(3, Assistant);
        var ligne = Assert.Single(p.Lignes);   // ligne 2 non accordée : absente
        Assert.Equal(3, ligne.Accordee);
        Assert.Equal([105L, 100L], ligne.Lots.Select(l => l.LotId));   // L102 périmé et L103 bloqué écartés
        Assert.Equal("achat", p.ValorisationDefaut);
    }

    [Fact]
    public async Task Releve_annonce_les_remises_en_attente_avant_la_lecture()
    {
        var (cas, depot, central, _) = CreerReleve();
        depot.ARemettre.Add((4, Guid.NewGuid(), [new LotRemis(1, "L1", new(2027, 1, 1), 2)]));
        var r = await cas.ExecuterAsync();
        Assert.Equal(["remettre", "file"], central.Appels);
        Assert.Equal([4L], depot.Remises);
        Assert.Equal(1, r.Changees);
    }

    [Fact]
    public async Task Remise_refusee_par_le_central_a_la_releve_ne_change_pas_l_etat()
    {
        var (cas, depot, central, _) = CreerReleve();
        central.StatutEcriture = "expiree";
        depot.ARemettre.Add((4, Guid.NewGuid(), [new LotRemis(1, "L1", new(2027, 1, 1), 2)]));
        await cas.ExecuterAsync();
        Assert.Empty(depot.Remises);
    }
}
