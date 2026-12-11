using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;

namespace Pharma.Application.Tests;

internal sealed class EquipeEnMemoire : IInventairesEquipe
{
    public ParametresEquipeInventaire Parametres { get; set; } = ParametresEquipeInventaire.ParDefaut;
    public long? Campagne { get; set; }
    /// <summary>(inventaire, produit) → employé qui le tient.</summary>
    public Dictionary<(long, long), TenuPar> Tenus { get; } = [];
    /// <summary>(campagne, rayon, employé) → nature (attribue ou aide).</summary>
    public Dictionary<(long, string, long), string> Rayons { get; } = [];
    public List<EmployeInventaire> Employes { get; } = [new(14, "Amina Haddad"), new(15, "Karim Mansouri")];
    public int Modifications { get; private set; }

    public Task<ParametresEquipeInventaire> ParametresAsync(CancellationToken ct = default) => Task.FromResult(Parametres);
    public Task ModifierParametresAsync(ParametresEquipeInventaire p, long u, CancellationToken ct = default) { Parametres = p; Modifications++; return Task.CompletedTask; }
    public Task<long?> CampagneEnCoursAsync(CancellationToken ct = default) => Task.FromResult(Campagne);
    public Task<TenuPar> ReserverAsync(long inv, long produit, long u, CancellationToken ct = default)
    {
        if (!Tenus.TryGetValue((inv, produit), out var t)) Tenus[(inv, produit)] = t = new TenuPar(u, Employes.FirstOrDefault(e => e.Id == u)?.Nom ?? "?");
        return Task.FromResult(t);
    }
    public Task<TenuPar?> LibererAsync(long inv, long produit, CancellationToken ct = default) =>
        Task.FromResult(Tenus.Remove((inv, produit), out var t) ? t : null);
    public Task<AccesRayonLu> AccesRayonAsync(long c, string rayon, long u, CancellationToken ct = default) =>
        Task.FromResult(new AccesRayonLu(Rayons.GetValueOrDefault((c, rayon, u)) == "attribue", Rayons.GetValueOrDefault((c, rayon, u)) == "aide",
            Rayons.Where(x => x.Key.Item1 == c && x.Key.Item2 == rayon && x.Key.Item3 != u && x.Value == "attribue")
                .Select(x => Employes.First(e => e.Id == x.Key.Item3)).ToList()));
    public (long Inventaire, long Produit, long Par)? RemisAZero { get; private set; }
    public Task<RemiseAZeroInventaire> RepartirDeZeroAsync(long inv, long produit, long u, CancellationToken ct = default)
    {
        RemisAZero = (inv, produit, u);
        return Task.FromResult(new RemiseAZeroInventaire([(Amina, 3)], 1));
    }
    private const long Amina = 14;
    public Task<bool> NoterAideAsync(long c, string rayon, long u, CancellationToken ct = default) => Task.FromResult(Rayons.TryAdd((c, rayon, u), "aide"));
    public Task AttribuerAsync(long c, string rayon, long e, long par, CancellationToken ct = default) { Rayons[(c, rayon, e)] = "attribue"; return Task.CompletedTask; }
    public Task<bool> RetirerAsync(long c, string rayon, long e, CancellationToken ct = default) =>
        Task.FromResult(Rayons.GetValueOrDefault((c, rayon, e)) == "attribue" && Rayons.Remove((c, rayon, e)));
    public Task<IReadOnlyList<RayonAttribue>> AttributionsAsync(long c, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<RayonAttribue>>(Rayons.Where(x => x.Key.Item1 == c && x.Value == "attribue")
            .Select(x => new RayonAttribue(x.Key.Item2, x.Key.Item3, Employes.First(e => e.Id == x.Key.Item3).Nom)).ToList());
    public Task<IReadOnlyList<EmployeInventaire>> EmployesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<EmployeInventaire>>(Employes);
}

/// <summary>Inventaire à plusieurs employés et répartition des rayons (script 230, décisions du titulaire du 2026-12-11).</summary>
public class InventaireEquipeTests
{
    private sealed class HorlogeFixe : IHorloge
    {
        public DateTime MaintenantUtc => new(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => new(2026, 12, 11);
    }

    private const long Amina = 14, Karim = 15;
    private static readonly DroitsFactices Compteur = new("stock.ajuster");
    private static readonly DroitsFactices Titulaire = new("stock.ajuster", "role.titulaire") { Titulaire = true };

    /// <summary>Rayon C : produits 501 (Metformine, ligne 1), 502 (Amlodipine, ligne 2), 503 (Sintrom, ligne 3) ; campagne 9 si demandée.</summary>
    private static InventairesEnMemoire Depot(long? campagne = null)
    {
        var d = new InventairesEnMemoire();
        d.Detail = d.Detail with { CampagneEnCoursId = campagne, Lignes = d.Detail.Lignes.Select(l => l with { ProduitId = 400 + l.LotId }).ToList() };
        return d;
    }

    private static CompterLot Compter(InventairesEnMemoire d, EquipeEnMemoire e) => new(d, Compteur, new HorlogeFixe(), e);

    [Fact]
    public async Task Plusieurs_employes_comptent_le_meme_produit_sans_reservation()
    {
        var (d, e) = (Depot(), new EquipeEnMemoire());
        await Compter(d, e).ExecuterAsync(5, 1, 3, null, Amina);
        await Compter(d, e).ExecuterAsync(5, 1, 2, null, Karim);
        Assert.Equal([(1L, 3), (1L, 2)], d.Comptages);
        Assert.Empty(e.Tenus);
    }

    [Fact]
    public async Task Un_seul_employe_par_produit_le_premier_le_garde()
    {
        var (d, e) = (Depot(), new EquipeEnMemoire { Parametres = new("un_seul", "conseilles") });
        await Compter(d, e).ExecuterAsync(5, 1, 3, null, Amina);
        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => Compter(d, e).ExecuterAsync(5, 1, 2, null, Karim));
        Assert.Equal("En cours de comptage par Amina Haddad.", refus.Message);
        // Le scan d'un collègue est refusé de même (boîte du lot 101), le premier continue
        d.LotScanne = 101;
        await Assert.ThrowsAsync<RegleMetierException>(() => new ScannerBoiteInventaire(d, Compteur, e).ExecuterAsync(5, "boite", Karim));
        await Compter(d, e).ExecuterAsync(5, 1, 4, null, Amina);
        Assert.Equal([(1L, 3), (1L, 4)], d.Comptages);
        // Un autre produit reste libre pour le collègue
        await Compter(d, e).ExecuterAsync(5, 3, 20, null, Karim);
    }

    [Fact]
    public async Task Ouvrir_un_produit_le_reserve_en_un_seul_employe()
    {
        var (d, e) = (Depot(), new EquipeEnMemoire { Parametres = new("un_seul", "conseilles") });
        await new OuvrirProduitInventaire(d, e, Compteur).ExecuterAsync(5, 2, Karim);
        Assert.Equal(Karim, e.Tenus[(5, 502)].UtilisateurId);
        await Assert.ThrowsAsync<RegleMetierException>(() => new OuvrirProduitInventaire(d, e, Compteur).ExecuterAsync(5, 2, Amina));
    }

    [Fact]
    public async Task Le_titulaire_libere_un_produit_tenu_et_c_est_journalise()
    {
        var (d, e, journal) = (Depot(), new EquipeEnMemoire { Parametres = new("un_seul", "conseilles") }, new JournalEspion());
        await new OuvrirProduitInventaire(d, e, Compteur).ExecuterAsync(5, 2, Karim);
        await Assert.ThrowsAsync<DroitRefuseException>(() => new LibererProduitInventaire(d, e, Compteur, journal).ExecuterAsync(5, 2, Amina));
        await new LibererProduitInventaire(d, e, Titulaire, journal).ExecuterAsync(5, 2, 1);
        Assert.Equal(["inventaire_produit_libere"], journal.Actions);
        Assert.Equal(Karim, journal.Details[0]["tenu_par_id"]);
        await Compter(d, e).ExecuterAsync(5, 2, 6, null, Amina);   // libéré : un collègue le prend
        await Assert.ThrowsAsync<RegleMetierException>(() => new LibererProduitInventaire(d, e, Titulaire, journal).ExecuterAsync(5, 1, 1));
    }

    [Fact]
    public async Task Rayons_imposes_hors_de_ses_rayons_refuse_par_le_serveur()
    {
        var (d, e) = (Depot(campagne: 9), new EquipeEnMemoire { Parametres = new("plusieurs", "imposes"), Campagne = 9 });
        e.Rayons[(9, "C", Amina)] = "attribue";
        await Compter(d, e).ExecuterAsync(5, 1, 3, null, Amina);
        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => Compter(d, e).ExecuterAsync(5, 1, 3, null, Karim));
        Assert.Contains("Rayons imposés", refus.Message);
        await Assert.ThrowsAsync<RegleMetierException>(() => new ScannerBoiteInventaire(d, Compteur, e).ExecuterAsync(5, "boite", Karim));
        await Assert.ThrowsAsync<RegleMetierException>(() => new CommencerInventaire(d, Compteur, e, new JournalEspion()).ExecuterAsync("C", Karim, aide: true));
    }

    [Fact]
    public async Task Rayons_conseilles_aide_apres_avertissement_notee_au_journal_une_fois()
    {
        var (d, e, journal) = (Depot(campagne: 9), new EquipeEnMemoire { Campagne = 9 }, new JournalEspion());
        e.Rayons[(9, "C", Amina)] = "attribue";
        var commencer = new CommencerInventaire(d, Compteur, e, journal);
        // Sans confirmation : avertissement, rien n'est noté ; le comptage direct est refusé de même
        var avertissement = await Assert.ThrowsAsync<RegleMetierException>(() => commencer.ExecuterAsync("C", Karim));
        Assert.Contains("noté au journal", avertissement.Message);
        await Assert.ThrowsAsync<RegleMetierException>(() => Compter(d, e).ExecuterAsync(5, 1, 2, null, Karim));
        Assert.Empty(journal.Actions);
        // Aide confirmée : journal, puis comptage permis ; une seconde entrée dans le rayon n'écrit plus rien
        Assert.Equal(5, await commencer.ExecuterAsync("C", Karim, aide: true));
        await Compter(d, e).ExecuterAsync(5, 1, 2, null, Karim);
        await commencer.ExecuterAsync("C", Karim, aide: true);
        Assert.Equal(["inventaire_aide_rayon"], journal.Actions);
        Assert.Equal("C", journal.Details[0]["rayon"]);
        // Son propre rayon : jamais d'avertissement
        await commencer.ExecuterAsync("C", Amina);
    }

    [Fact]
    public async Task Hors_inventaire_complet_la_repartition_ne_joue_pas()
    {
        var (d, e) = (Depot(), new EquipeEnMemoire { Parametres = new("plusieurs", "imposes") });
        await new CommencerInventaire(d, Compteur, e).ExecuterAsync("C", Karim);
        await Compter(d, e).ExecuterAsync(5, 1, 2, null, Karim);
    }

    [Fact]
    public async Task Repartition_des_rayons_par_le_titulaire_seul()
    {
        var c = new CampagnesEnMemoire();
        await c.CommencerAsync("ouverte", 1);
        c.Rayons.Add(new RayonCampagne("C", 3, null, "a_compter", 0));
        var (e, journal) = (new EquipeEnMemoire { Campagne = 9 }, new JournalEspion());
        await Assert.ThrowsAsync<DroitRefuseException>(() => new RepartirRayonsInventaire(e, c, Compteur, journal).AttribuerAsync(9, "C", Karim, Amina));
        var cas = new RepartirRayonsInventaire(e, c, Titulaire, journal);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AttribuerAsync(9, "Z", Karim, 1));      // rayon inconnu
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AttribuerAsync(9, "C", 3, 1));         // vendeur sans droit de compter
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AttribuerAsync(8, "C", Karim, 1));     // autre campagne
        await cas.AttribuerAsync(9, " c ", Karim, 1);
        Assert.Equal("attribue", e.Rayons[(9, "C", Karim)]);
        var vu = await new ConsulterEquipeInventaire(e, c).ExecuterAsync(Karim);
        Assert.True(vu.Rayons.Single().Mien);
        Assert.Equal(["Karim Mansouri"], vu.Rayons.Single().Attribues.Select(a => a.Nom));
        Assert.False((await new ConsulterEquipeInventaire(e, c).ExecuterAsync(Amina)).Rayons.Single().Mien);
        await cas.RetirerAsync(9, "C", Karim, 1);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RetirerAsync(9, "C", Karim, 1));
        Assert.Equal(["inventaire_rayon_attribue", "inventaire_rayon_retire"], journal.Actions);
    }

    [Fact]
    public async Task Sans_inventaire_complet_aucun_rayon_a_repartir()
    {
        var vu = await new ConsulterEquipeInventaire(new EquipeEnMemoire(), new CampagnesEnMemoire()).ExecuterAsync(Amina);
        Assert.Null(vu.CampagneId);
        Assert.Empty(vu.Rayons);
        Assert.Equal(ParametresEquipeInventaire.ParDefaut, vu.Parametres);
    }

    [Fact]
    public async Task Reglages_par_le_titulaire_avec_journal_avant_apres()
    {
        var (e, journal) = (new EquipeEnMemoire(), new JournalEspion());
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new ModifierParametresEquipeInventaire(e, Compteur, journal).ExecuterAsync(new("un_seul", "imposes"), Amina));
        var cas = new ModifierParametresEquipeInventaire(e, Titulaire, journal);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(new("tous", "imposes"), 1));
        await cas.ExecuterAsync(new("un_seul", "imposes"), 1);
        await cas.ExecuterAsync(new("un_seul", "imposes"), 1);   // rien de changé : ni écriture ni journal
        Assert.Equal(new ParametresEquipeInventaire("un_seul", "imposes"), e.Parametres);
        Assert.Equal(1, e.Modifications);
        Assert.Equal(["reglages_inventaire_equipe"], journal.Actions);
    }

    // ---- Décisions du titulaire du 2026-12-11 (« go recommandations ») ----

    [Fact]
    public async Task Rayons_conseilles_un_rayon_attribue_a_personne_se_compte_sans_avertissement_ni_journal()
    {
        // Campagne sans aucune attribution, puis avec un autre rayon attribué : le rayon C reste libre
        var (d, e, journal) = (Depot(campagne: 9), new EquipeEnMemoire { Campagne = 9 }, new JournalEspion());
        var commencer = new CommencerInventaire(d, Compteur, e, journal);
        Assert.Equal(5, await commencer.ExecuterAsync("C", Karim));
        await Compter(d, e).ExecuterAsync(5, 1, 2, null, Karim);
        e.Rayons[(9, "V", Amina)] = "attribue";
        await commencer.ExecuterAsync("C", Karim);
        Assert.Empty(journal.Actions);
        // « Rayons imposés » inchangé : hors de ses rayons, refusé même si le rayon n'est attribué à personne
        e.Parametres = new("plusieurs", "imposes");
        await Assert.ThrowsAsync<RegleMetierException>(() => commencer.ExecuterAsync("C", Karim));
    }

    [Fact]
    public async Task Rayons_conseilles_l_aide_sur_le_rayon_d_un_collegue_nomme_ce_collegue_au_journal()
    {
        var (d, e, journal) = (Depot(campagne: 9), new EquipeEnMemoire { Campagne = 9 }, new JournalEspion());
        e.Rayons[(9, "C", Amina)] = "attribue";
        await new CommencerInventaire(d, Compteur, e, journal).ExecuterAsync("C", Karim, aide: true);
        Assert.Equal("Amina Haddad", journal.Details.Single()["rayon_de"]);
    }

    private static InventairesEnMemoire AvecComptes(params CompteEmploye[] comptes)
    {
        var d = Depot();
        d.Detail = d.Detail with { Lignes = d.Detail.Lignes.Select(l => l.Id == 2 ? l with { Comptes = comptes } : l).ToList() };
        return d;
    }

    private static readonly DateTime Maintenant = new(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Terminer_refuse_sans_confirmation_si_un_collegue_a_compte_depuis_moins_de_10_minutes()
    {
        var d = AvecComptes(new CompteEmploye(Karim, "Karim Mansouri", 6, Maintenant.AddMinutes(-3)));
        var cas = new TerminerInventaire(d, Compteur, horloge: new HorlogeFixe());
        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(5, Amina));
        Assert.Equal("Karim Mansouri a compté il y a 3 min : terminer quand même ?", refus.Message);
        Assert.Null(d.Decisions);
        // Confirmé : terminé, la confirmation est dans le journal de clôture
        await cas.ExecuterAsync(5, Amina, confirme: true);
        Assert.NotNull(d.Decisions);
        Assert.Equal(refus.Message, d.JournalClôture!.Details["termine_malgre_comptage_recent"]);
    }

    [Fact]
    public async Task Terminer_sans_question_pour_son_propre_comptage_ou_un_comptage_ancien()
    {
        var d = AvecComptes(new CompteEmploye(Amina, "Amina Haddad", 6, Maintenant.AddMinutes(-1)),
            new CompteEmploye(Karim, "Karim Mansouri", 2, Maintenant.AddMinutes(-11)));
        await new TerminerInventaire(d, Compteur, horloge: new HorlogeFixe()).ExecuterAsync(5, Amina);
        Assert.Null(d.JournalClôture!.Details["termine_malgre_comptage_recent"]);
    }

    [Fact]
    public async Task Repartir_de_zero_un_produit_libere_en_un_seul_employe_journalise()
    {
        var d = AvecComptes(new CompteEmploye(Amina, "Amina Haddad", 3, Maintenant.AddMinutes(-30)));
        var (e, journal) = (new EquipeEnMemoire { Parametres = new("un_seul", "conseilles") }, new JournalEspion());
        var r = await new RepartirDeZeroInventaire(d, e, Compteur, journal).ExecuterAsync(5, 2, Karim);
        Assert.Equal((5L, 502L, Karim), e.RemisAZero);
        Assert.Equal(Karim, e.Tenus[(5, 502)].UtilisateurId);     // le produit est désormais tenu par celui qui recompte
        Assert.Equal(1, r.BoitesIdentifieesGardees);
        Assert.Equal([RepartirDeZeroInventaire.ActionJournal], journal.Actions);
        Assert.Equal(1, journal.Details[0]["boites_identifiees_gardees"]);
    }

    [Fact]
    public async Task Repartir_de_zero_refuse_en_plusieurs_employes_sans_compte_d_un_collegue_ou_sur_le_produit_d_un_autre()
    {
        var d = AvecComptes(new CompteEmploye(Amina, "Amina Haddad", 3, Maintenant.AddMinutes(-30)));
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            new RepartirDeZeroInventaire(d, new EquipeEnMemoire(), Compteur, new JournalEspion()).ExecuterAsync(5, 2, Karim));
        var e = new EquipeEnMemoire { Parametres = new("un_seul", "conseilles") };
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            new RepartirDeZeroInventaire(d, e, Compteur, new JournalEspion()).ExecuterAsync(5, 2, Amina));   // son propre compte
        e.Tenus[(5, 502)] = new TenuPar(Amina, "Amina Haddad");
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            new RepartirDeZeroInventaire(d, e, Compteur, new JournalEspion()).ExecuterAsync(5, 2, Karim));
        Assert.Null(e.RemisAZero);
    }
}
