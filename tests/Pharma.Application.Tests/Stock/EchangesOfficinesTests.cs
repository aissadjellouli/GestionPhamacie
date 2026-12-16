using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests.Stock;

/// <summary>
/// Échanges entre officines (script 222, décisions du titulaire du 2026-12-09, E1 à E5) : fiche du confrère, valeur au choix (prix
/// d'achat, prix public, montant libre), lots donnés ou reçus, psychotropes selon le réglage du titulaire, droit « stock.echanger »,
/// règlements, notification à la commission de wilaya, découpe de la balance.
/// </summary>
public partial class EchangesOfficinesTests
{
    private const long Assistant = 3, Vendeur = 9, Titulaire = 1;
    private static readonly DateOnly Aujourdhui = new(2026, 12, 9);

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc => new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => EchangesOfficinesTests.Aujourdhui;
    }

    private sealed class Droits : IPermissionService
    {
        public Task<bool> APermissionAsync(long u, string permission, CancellationToken ct = default) =>
            Task.FromResult(u != Vendeur && permission == Permissions.StockEchanger || permission == Permissions.CaisseVendre
                || u == Titulaire && (permission == Permissions.TresorerieGerer || permission == Permissions.PrixModifier));
        public Task<IReadOnlyList<string>> ListerAsync(long u, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<decimal> RemiseMaxAsync(long u, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<bool> EstTitulaireAsync(long u, CancellationToken ct = default) => Task.FromResult(u == Titulaire);
    }

    private sealed class Signaux : ISignauxCaisse
    {
        public List<string> Recus { get; } = [];
        public void Signaler(string sorte) => Recus.Add(sorte);
    }

    /// <summary>Base en mémoire : seules les méthodes utiles répondent.</summary>
    private sealed class Faux : IEchangesOfficines
    {
        public Dictionary<long, Confrere> Confreres { get; } = new()
        {
            [10] = new(10, "Pharmacie du Centre", null, null, "16", "Alger", null, null, null, null, false, null, true),
            [11] = new(11, "Pharmacie fermée", null, null, null, null, null, null, null, null, false, null, false)
        };
        public Dictionary<long, LotEchangeable> Lots { get; } = new()
        {
            [100] = new(100, 1, "Doliprane 1 g", "L100", new(2027, 6, 30), 20, false, false, 120m, 195m),
            [101] = new(101, 2, "Rivotril 2 mg", "R1", new(2027, 6, 30), 5, false, true, 80m, 130m),
            [102] = new(102, 1, "Doliprane 1 g", "L102", new(2026, 12, 9), 4, false, false, 120m, 195m),
            [103] = new(103, 1, "Doliprane 1 g", "L103", new(2027, 6, 30), 4, true, false, 120m, 195m),
            [104] = new(104, 3, "Sirop sans prix", "S1", new(2027, 6, 30), 4, false, false, 0m, null)
        };
        public Dictionary<long, ProduitEchangeable> Produits { get; } = new()
        {
            [1] = new(1, "Doliprane 1 g", false, 118m, 195m),
            [2] = new(2, "Rivotril 2 mg", true, 80m, 130m),
            [4] = new(4, "Nouveau produit", false, null, 250m)
        };
        public Dictionary<long, Echange> Echanges { get; } = [];
        public ParametresEchange Parametres { get; set; } = new(false, "achat");
        public EchangeAEcrire? Ecrit { get; private set; }
        public JournalDansTransaction? Journal { get; private set; }
        public SaisieReglementEchange? Reglement => ReglementEcrit?.Saisie;
        public ReglementEchangeAEcrire? ReglementEcrit { get; private set; }
        public Dictionary<long, ReglementEchange> Reglements { get; } = [];
        public (ReglementEchange Original, string Motif)? Annulation { get; private set; }
        public DateOnly? Notifie { get; private set; }

        public Task<Page<Confrere>> ConfreresAsync(string? texte, bool inactifs, DemandePage page, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Confrere?> ConfrereAsync(long id, CancellationToken ct = default) => Task.FromResult(Confreres.GetValueOrDefault(id));
        public Task<long> EnregistrerConfrereAsync(long? id, SaisieConfrere s, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            Journal = journal;
            return Task.FromResult(id ?? 12L);
        }
        public Task ActiverConfrereAsync(long id, bool actif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            Journal = journal;
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<LotEchangeable>> LotsAsync(long produitId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LotEchangeable>>(Lots.Values.Where(l => l.ProduitId == produitId).ToList());
        public Task<LotEchangeable?> LotAsync(long lotId, CancellationToken ct = default) => Task.FromResult(Lots.GetValueOrDefault(lotId));
        public Dictionary<long, List<Pharma.Application.Achats.BoiteEnStock>> Boites { get; } = [];
        public Task<IReadOnlyList<Pharma.Application.Achats.BoiteEnStock>> BoitesEnStockAsync(long lotId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Pharma.Application.Achats.BoiteEnStock>>(Boites.GetValueOrDefault(lotId) ?? []);
        public Task<ProduitEchangeable?> ProduitAsync(long produitId, CancellationToken ct = default) => Task.FromResult(Produits.GetValueOrDefault(produitId));
        public Task<EchangeEcrit> EcrireEchangeAsync(EchangeAEcrire e, Func<EchangeEcrit, JournalDansTransaction> journal, CancellationToken ct = default)
        {
            Ecrit = e;
            var ecrit = new EchangeEcrit(50, "ECH-2026-00001", e.Lignes.Sum(l => l.Quantite * l.PrixUnitaire));
            Journal = journal(ecrit);
            return Task.FromResult(ecrit);
        }
        public Task<long> EcrireReglementAsync(ReglementEchangeAEcrire r, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            (ReglementEcrit, Journal) = (r, journal);
            return Task.FromResult(7L);
        }
        public Task<ReglementEchange?> ReglementAsync(long id, CancellationToken ct = default) => Task.FromResult(Reglements.GetValueOrDefault(id));
        public Task<long> AnnulerReglementAsync(ReglementEchange original, string motif, long utilisateurId, JournalDansTransaction journal,
            CancellationToken ct = default)
        {
            (Annulation, Journal) = ((original, motif), journal);
            return Task.FromResult(8L);
        }
        public Task NoterNotificationAsync(long echangeId, DateOnly le, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            (Notifie, Journal) = (le, journal);
            return Task.CompletedTask;
        }
        public Task<Page<Echange>> EchangesAsync(FiltreEchanges filtre, DemandePage page, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Echange?> EchangeAsync(long id, CancellationToken ct = default) => Task.FromResult(Echanges.GetValueOrDefault(id));
        public Task<Page<ReglementEchange>> ReglementsAsync(long? confrereId, DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<BalanceEchanges> BalanceAsync(long? confrereId, DateOnly du, DateOnly au, string pas, CancellationToken ct = default) =>
            Task.FromResult(new BalanceEchanges(0, [], 0));
        public Task<BalanceParConfrere> BalanceParConfrereAsync(DateOnly du, DateOnly au, bool nonRegles, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new BalanceParConfrere(new Page<BalanceConfrere>([], 0, 1, page.Taille), new BalanceConfrere(0, "Total", 0, 0, 0, 0, 0, 0)));
        public Task<(string Confrere, decimal Solde, IReadOnlyList<EchangeValeur> Echanges)?> SoldeEtEchangesAsync(long confrereId, string sens, int limite,
            CancellationToken ct = default) => Task.FromResult<(string, decimal, IReadOnlyList<EchangeValeur>)?>(null);
        public FiltreEchanges? FiltreTotaux { get; private set; }
        public (DateOnly Du, DateOnly Au)? PeriodeLue { get; private set; }
        public Task<TotauxEchanges> TotauxEchangesAsync(FiltreEchanges filtre, CancellationToken ct = default)
        {
            FiltreTotaux = filtre;
            return Task.FromResult(new TotauxEchanges(2, 5, 500m, 3, 200m));
        }
        public Task<HistoriqueConfrere?> HistoriqueAsync(long confrereId, DateOnly du, DateOnly au, DemandePage page, CancellationToken ct = default)
        {
            PeriodeLue = (du, au);
            return Task.FromResult(Confreres.TryGetValue(confrereId, out var c)
                ? new HistoriqueConfrere(c.Id, c.Nom, 0, new Page<MouvementConfrere>([], 0, 1, page.Taille), 0) : null);
        }
        public Task<BalanceParProduit> BalanceParProduitAsync(long? confrereId, DateOnly du, DateOnly au, string? produit, DemandePage page, CancellationToken ct = default)
        {
            (PeriodeLue, FiltreTotaux) = ((du, au), new FiltreEchanges(confrereId, Produit: produit));
            return Task.FromResult(new BalanceParProduit(new Page<BalanceProduit>([], 0, 1, page.Taille), new BalanceProduit(0, "Total", 0, "", 0, 0, 0, 0)));
        }
        public Task<ParametresEchange> ParametresAsync(CancellationToken ct = default) => Task.FromResult(Parametres);
        public Task EnregistrerParametresAsync(ParametresEchange p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            (Parametres, Journal) = (p, journal);
            return Task.CompletedTask;
        }
    }

    private static (EnregistrerEchange Cas, Faux Base, Signaux Signaux) Creer()
    {
        var b = new Faux();
        var s = new Signaux();
        return (new EnregistrerEchange(b, new Droits(), new Horloge(), s), b, s);
    }

    private static SaisieEchange Don(params SaisieLigneEchange[] lignes) => new(10, "donne", "achat", null, lignes);
    private static SaisieLigneEchange Lot(long lot, int quantite, decimal? prix = null) => new(lot, null, null, null, quantite, prix);
    private static SaisieLigneEchange Recue(long produit, string? numero, DateOnly? peremption, int quantite = 2, decimal? prix = null) =>
        new(null, produit, numero, peremption, quantite, prix);

    // ---------------------------------------------------------------- Règles seules

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("A")]
    public void Confrere_sans_nom_valable_est_refuse(string? nom) =>
        Assert.Equal("nom", Assert.Throws<RegleMetierException>(() => RegleEchanges.Confrere(new(nom, null, null, null, null, null, null, false, null))).Champ);

    [Theory]
    [InlineData("0550 12 34 56", null, true)]
    [InlineData("+213 (0)21-63.00.00", null, true)]
    [InlineData("0550abc", null, false)]
    [InlineData(null, "contact@pharmacie.dz", true)]
    [InlineData(null, "@pharmacie.dz", false)]
    [InlineData(null, "contact pharmacie@x.dz", false)]
    [InlineData(null, "contact", false)]
    public void Confrere_telephone_et_email_controles(string? tel, string? email, bool valable)
    {
        var s = new SaisieConfrere("Pharmacie El Amel", null, null, null, null, tel, email, false, null);
        if (valable) Assert.Equal("Pharmacie El Amel", RegleEchanges.Confrere(s).Nom);
        else Assert.Throws<RegleMetierException>(() => RegleEchanges.Confrere(s));
    }

    [Fact]
    public void Confrere_textes_nettoyes()
    {
        var s = RegleEchanges.Confrere(new("  Pharmacie El Amel ", "  ", " Rue 1 ", "16", null, null, null, true, " note "));
        Assert.Equal(("Pharmacie El Amel", null, "Rue 1", "note"), (s.Nom, s.Pharmacien, s.Adresse, s.Note));
    }

    [Fact]
    public void Confrere_nom_trop_long_refuse() =>
        Assert.Throws<RegleMetierException>(() => RegleEchanges.Confrere(new(new string('a', 121), null, null, null, null, null, null, false, null)));

    private static decimal? D(string? v) => v is null ? null : decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("achat", "120.004", "195", null, "120")]
    [InlineData("public", "120", "195.005", null, "195.01")]
    [InlineData("libre", "120", "195", "0", "0")]
    [InlineData("libre", null, null, "75.5", "75.5")]
    public void Prix_unitaire_selon_le_choix(string valorisation, string? achat, string? publique, string? libre, string attendu) =>
        Assert.Equal(D(attendu), RegleEchanges.PrixUnitaire(valorisation, D(achat), D(publique), D(libre), "P"));

    [Theory]
    [InlineData("achat", null, "195", null, "valorisation")]
    [InlineData("achat", "0", "195", null, "valorisation")]
    [InlineData("public", "120", null, null, "valorisation")]
    [InlineData("libre", "120", "195", null, "prix")]
    [InlineData("libre", "120", "195", "-1", "prix")]
    [InlineData("libre", "120", "195", "10000001", "prix")]
    public void Prix_unitaire_impossible_refuse(string valorisation, string? achat, string? publique, string? libre, string champ) =>
        Assert.Equal(champ, Assert.Throws<RegleMetierException>(() =>
            RegleEchanges.PrixUnitaire(valorisation, D(achat), D(publique), D(libre), "P")).Champ);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(100_000, true)]
    [InlineData(100_001, false)]
    public void Quantite_bornee(int quantite, bool valable)
    {
        if (valable) RegleEchanges.Quantite(quantite, "P");
        else Assert.Throws<RegleMetierException>(() => RegleEchanges.Quantite(quantite, "P"));
    }

    [Fact]
    public void Lot_recu_numero_en_majuscules_et_peremption_future()
    {
        Assert.Equal(("AB12", new DateOnly(2027, 1, 1)), RegleEchanges.LotRecu(" ab12 ", new(2027, 1, 1), Aujourdhui, "P"));
        Assert.Equal("numero_lot", Assert.Throws<RegleMetierException>(() => RegleEchanges.LotRecu(" ", new(2027, 1, 1), Aujourdhui, "P")).Champ);
        Assert.Equal("peremption", Assert.Throws<RegleMetierException>(() => RegleEchanges.LotRecu("A", null, Aujourdhui, "P")).Champ);
        Assert.Equal("peremption", Assert.Throws<RegleMetierException>(() => RegleEchanges.LotRecu("A", Aujourdhui, Aujourdhui, "P")).Champ);
    }

    [Theory]
    [InlineData(null, "2026-01-01", "2026-12-31", "mois")]
    [InlineData(" JOUR ", "2026-01-01", "2027-02-04", "jour")]
    [InlineData("annee", "1990-01-01", "2026-12-31", "annee")]
    public void Pas_de_balance_accepte(string? pas, string du, string au, string attendu) =>
        Assert.Equal(attendu, RegleEchanges.PasBalance(pas, DateOnly.Parse(du), DateOnly.Parse(au)));

    [Theory]
    [InlineData("semaine", "2026-01-01", "2026-12-31")]
    [InlineData("mois", "2026-12-31", "2026-01-01")]
    [InlineData("jour", "2026-01-01", "2027-02-05")]
    [InlineData("mois", "2006-01-01", "2026-01-01")]
    [InlineData("annee", "1900-01-01", "2026-01-01")]
    public void Pas_de_balance_refuse(string pas, string du, string au) =>
        Assert.Throws<RegleMetierException>(() => RegleEchanges.PasBalance(pas, DateOnly.Parse(du), DateOnly.Parse(au)));

    // ---------------------------------------------------------------- Échange

    [Fact]
    public async Task Sans_le_droit_rien_n_est_ecrit()
    {
        var (cas, b, _) = Creer();
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(Don(Lot(100, 1)), Vendeur));
        Assert.Contains("stock.echanger", e.Message);
        Assert.Null(b.Ecrit);
    }

    [Fact]
    public async Task Don_au_prix_d_achat_ecrit_et_journalise()
    {
        var (cas, b, signaux) = Creer();
        var r = await cas.ExecuterAsync(Don(Lot(100, 3)), Assistant);
        Assert.Equal(360m, r.Valeur);
        var l = Assert.Single(b.Ecrit!.Lignes);
        Assert.Equal((100L, 3, 120m), (l.LotId!.Value, l.Quantite, l.PrixUnitaire));
        Assert.False(b.Ecrit.SousRegistre);
        Assert.Equal(("echange_donne", "echange_officine", 50L), (b.Journal!.Action, b.Journal.TableCible, b.Journal.EnregistrementId!.Value));
        Assert.Equal(Permissions.StockEchanger, b.Journal.PermissionCode);
        Assert.Empty(signaux.Recus);
    }

    [Fact]
    public async Task Don_partiel_d_un_lot_suivi_a_la_boite_exige_le_scan_des_boites_qui_partent()
    {
        // Revue du 2026-12-16 : jamais les plus anciennes boîtes du lot à la place de celles qui partent
        var (cas, b, _) = Creer();
        var lot = b.Lots[100];
        b.Boites[100] = [.. Enumerable.Range(1, lot.Quantite).Select(i => new Pharma.Application.Achats.BoiteEnStock(i, $"BX{i}"))];
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Don(Lot(100, 2)), Assistant));
        Assert.Equal("boites_sortie", e.Champ);
        Assert.Null(b.Ecrit);

        await cas.ExecuterAsync(Don(Lot(100, 2) with { Boites = ["BX3", "BX5"] }), Assistant);
        Assert.Equal([3L, 5L], Assert.Single(b.Ecrit!.Lignes).Boites!);
    }

    [Fact]
    public async Task Don_de_tout_le_lot_sans_scan_toutes_ses_boites_partent()
    {
        var (cas, b, _) = Creer();
        var lot = b.Lots[100];
        b.Boites[100] = [new(1, "BX1")];
        await cas.ExecuterAsync(Don(Lot(100, lot.Quantite)), Assistant);
        Assert.Null(Assert.Single(b.Ecrit!.Lignes).Boites);
    }

    [Fact]
    public async Task Don_au_prix_public_ou_libre()
    {
        var (cas, b, _) = Creer();
        await cas.ExecuterAsync(Don(Lot(100, 2)) with { Valorisation = " PUBLIC " }, Assistant);
        Assert.Equal(195m, b.Ecrit!.Lignes[0].PrixUnitaire);
        await cas.ExecuterAsync(Don(Lot(100, 2, 99.999m)) with { Valorisation = "libre" }, Assistant);
        Assert.Equal(100m, b.Ecrit!.Lignes[0].PrixUnitaire);
    }

    [Theory]
    [InlineData(100, 21, "quantite")]
    [InlineData(102, 1, "lot")]
    [InlineData(103, 1, "lot")]
    [InlineData(999, 1, "lot")]
    public async Task Don_impossible_refuse(long lot, int quantite, string champ)
    {
        var (cas, b, _) = Creer();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Don(Lot(lot, quantite)), Assistant));
        Assert.Equal(champ, e.Champ);
        Assert.Null(b.Ecrit);
    }

    [Fact]
    public async Task Meme_lot_deux_fois_refuse()
    {
        var (cas, _, _) = Creer();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Don(Lot(100, 1), Lot(100, 2)), Assistant));
        Assert.Contains("déjà dans l’échange", e.Message);
    }

    [Fact]
    public async Task Don_sans_prix_d_achat_demande_un_autre_choix()
    {
        var (cas, _, _) = Creer();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Don(Lot(104, 1)), Assistant));
        Assert.Equal("valorisation", e.Champ);
    }

    [Theory]
    [InlineData(null, "achat", "sens")]
    [InlineData("prete", "achat", "sens")]
    [InlineData("donne", null, "valorisation")]
    [InlineData("donne", "moyen", "valorisation")]
    public async Task Sens_et_valeur_obligatoires(string? sens, string? valorisation, string champ)
    {
        var (cas, _, _) = Creer();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(new SaisieEchange(10, sens, valorisation, null, [Lot(100, 1)]), Assistant));
        Assert.Equal(champ, e.Champ);
    }

    [Fact]
    public async Task Confrere_inconnu_ou_desactive_refuse()
    {
        var (cas, _, _) = Creer();
        Assert.Equal("confrere", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Don(Lot(100, 1)) with { ConfrereId = 99 }, Assistant))).Champ);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Don(Lot(100, 1)) with { ConfrereId = 11 }, Assistant));
        Assert.Contains("désactivé", e.Message);
    }

    [Fact]
    public async Task Echange_vide_ou_trop_long_refuse()
    {
        var (cas, _, _) = Creer();
        Assert.Equal("lignes", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Don(), Assistant))).Champ);
        var trop = Enumerable.Range(0, RegleEchanges.LignesMax + 1).Select(_ => Lot(100, 1)).ToArray();
        Assert.Equal("lignes", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Don(trop), Assistant))).Champ);
    }

    [Fact]
    public async Task Psychotrope_refuse_tant_que_le_titulaire_ne_l_a_pas_permis()
    {
        var (cas, b, _) = Creer();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Don(Lot(101, 1)), Assistant));
        Assert.Contains("psychotrope", e.Message);
        Assert.Null(b.Ecrit);

        b.Parametres = new(true, "achat");
        await cas.ExecuterAsync(Don(Lot(100, 1), Lot(101, 1)), Assistant);
        Assert.True(b.Ecrit!.SousRegistre);
        Assert.Equal(true, b.Journal!.Details["sous_registre"]);
    }

    [Fact]
    public async Task Reception_cree_le_lot_et_signale_la_disponibilite()
    {
        var (cas, b, signaux) = Creer();
        var r = await cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", " merci ", [Recue(1, "nx-1", new(2027, 3, 31), 4)]), Assistant);
        var l = Assert.Single(b.Ecrit!.Lignes);
        Assert.Null(l.LotId);
        Assert.Equal(("NX-1", new DateOnly(2027, 3, 31), 118m, 118m), (l.NumeroLot, l.DatePeremption!.Value, l.PrixUnitaire, l.PrixAchatLot));
        Assert.Equal(472m, r.Valeur);
        Assert.Equal("merci", b.Ecrit.Commentaire);
        Assert.Equal("echange_recu", b.Journal!.Action);
        Assert.Equal([SortesSignal.Dispo], signaux.Recus);
    }

    [Fact]
    public async Task Reception_sans_prix_d_achat_connu_coute_la_valeur_de_l_echange()
    {
        var (cas, b, _) = Creer();
        await cas.ExecuterAsync(new SaisieEchange(10, "recu", "public", null, [Recue(4, "A", new(2027, 3, 31))]), Assistant);
        Assert.Equal((250m, 250m), (b.Ecrit!.Lignes[0].PrixUnitaire, b.Ecrit.Lignes[0].PrixAchatLot));
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", null, [Recue(4, "A", new(2027, 3, 31))]), Assistant));
    }

    [Fact]
    public async Task Reception_meme_lot_deux_fois_ou_produit_inconnu_refuse()
    {
        var (cas, _, _) = Creer();
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", null,
            [Recue(1, "a", new(2027, 3, 31)), Recue(1, "A ", new(2027, 3, 31))]), Assistant));
        Assert.Equal("produit", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", null, [Recue(99, "A", new(2027, 3, 31))]), Assistant))).Champ);
    }

    [Fact]
    public async Task Reception_de_psychotrope_suit_le_reglage()
    {
        var (cas, b, _) = Creer();
        var saisie = new SaisieEchange(10, "recu", "achat", null, [Recue(2, "R9", new(2027, 3, 31))]);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(saisie, Assistant));
        b.Parametres = new(true, "public");
        await cas.ExecuterAsync(saisie, Assistant);
        Assert.True(b.Ecrit!.SousRegistre);
    }

    // ---------------------------------------------------------------- Règlements et notification

    [Fact]
    public async Task Reglement_controle_et_arrondi()
    {
        var (cas, b, _) = Creer();
        await cas.ReglerAsync(new(10, " RECU ", "Cheque", 1500.005m, " CH-1 ", null), Assistant);
        Assert.Equal(("recu", "cheque", 1500.01m, "CH-1"), (b.Reglement!.Sens!, b.Reglement.Mode!, b.Reglement.Montant, b.Reglement.Reference));
        Assert.Equal((null, null), (b.Reglement.Source, b.ReglementEcrit!.SessionId));
        Assert.Equal(("echange_reglement", "confrere", 10L), (b.Journal!.Action, b.Journal.TableCible, b.Journal.EnregistrementId!.Value));
    }

    [Theory]
    [InlineData("rendu", "especes", "10", "sens")]
    [InlineData("verse", "troc", "10", "mode")]
    [InlineData("verse", "cheque", "0", "montant")]
    [InlineData("verse", "cheque", "100000001", "montant")]
    public async Task Reglement_invalide_refuse(string sens, string mode, string montant, string champ)
    {
        var (cas, b, _) = Creer();
        Assert.Equal(champ, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ReglerAsync(new(10, sens, mode, D(montant)!.Value, null, null), Assistant))).Champ);
        Assert.Null(b.Reglement);
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ReglerAsync(new(10, "recu", "cheque", 10, null, null), Vendeur));
    }

    private static Echange EchangeLu(bool sousRegistre, DateOnly? notifie) =>
        new(50, "ECH-2026-00001", new DateTime(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc), 10, "Pharmacie du Centre", "donne", "achat", 80m, 1,
            sousRegistre, notifie, "Assistant", null, []);

    [Fact]
    public async Task Notification_notee_une_fois_entre_l_echange_et_aujourd_hui()
    {
        var (cas, b, _) = Creer();
        b.Echanges[50] = EchangeLu(true, null);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.NoterNotificationAsync(50, Aujourdhui.AddDays(1), Assistant));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.NoterNotificationAsync(50, new(2026, 12, 6), Assistant));
        await cas.NoterNotificationAsync(50, new(2026, 12, 8), Assistant);
        Assert.Equal(new DateOnly(2026, 12, 8), b.Notifie);
        Assert.Equal("echange_notifie_commission", b.Journal!.Action);

        b.Echanges[50] = EchangeLu(true, new(2026, 12, 8));
        Assert.Contains("déjà", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.NoterNotificationAsync(50, Aujourdhui, Assistant))).Message);
        b.Echanges[50] = EchangeLu(false, null);
        Assert.Contains("aucun psychotrope", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.NoterNotificationAsync(50, Aujourdhui, Assistant))).Message);
    }

    // ---------------------------------------------------------------- Confrères et réglages

    [Fact]
    public async Task Confrere_cree_modifie_desactive_journalise()
    {
        var b = new Faux();
        var cas = new GererConfreres(b, new Droits());
        Assert.Equal(12, await cas.EnregistrerAsync(null, new("Pharmacie El Amel", null, null, "16", null, null, null, false, null), Assistant));
        Assert.Equal("confrere_cree", b.Journal!.Action);
        await cas.EnregistrerAsync(10, new("Pharmacie du Centre", "Dr B.", null, "16", null, null, null, true, null), Assistant);
        Assert.Equal("confrere_modifie", b.Journal!.Action);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.EnregistrerAsync(99, new("Inconnue", null, null, null, null, null, null, false, null), Assistant));
        await cas.ActiverAsync(10, false, Assistant);
        Assert.Equal("confrere_desactive", b.Journal!.Action);
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ActiverAsync(10, false, Vendeur));
    }

    [Fact]
    public async Task Reglages_par_le_titulaire_seul_avec_l_ancienne_valeur()
    {
        var b = new Faux();
        var cas = new ReglerEchanges(b, new Droits());
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.EnregistrerAsync(new(true, "achat"), Assistant));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.EnregistrerAsync(new(true, "moyen"), Titulaire));
        await cas.EnregistrerAsync(new(true, "public"), Titulaire);
        Assert.Equal(new ParametresEchange(true, "public"), b.Parametres);
        Assert.Equal((false, true), ((bool)b.Journal!.Details["psychotropes_avant"]!, (bool)b.Journal.Details["psychotropes"]!));
    }

    [Fact]
    public async Task Lecture_controle_les_periodes()
    {
        var cas = new ConsulterEchanges(new Faux());
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.EchangesAsync(new(Du: new(2026, 12, 9), Au: new(2026, 12, 1)), new DemandePage()));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.EchangesAsync(new(Sens: "prete"), new DemandePage()));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.BalanceAsync(null, new(2026, 1, 1), new(2028, 1, 1), "jour"));
        Assert.Equal(0m, (await cas.BalanceAsync(null, new(2026, 1, 1), new(2026, 12, 31), null)).SoldeFin);
    }

    // ---- Bon d'échange (décharge) en PDF ------------------------------------------------------------------------------------------

    private sealed class PharmacieFixe : Administration.IPharmacie
    {
        public Task<Administration.IdentitePharmacie> LireAsync(CancellationToken ct = default) =>
            Task.FromResult(new Administration.IdentitePharmacie("Pharmacie Essai", "Dr Essai", "1 rue Essai", "000", null, null, "fr"));
        public Task EnregistrerAsync(Administration.IdentitePharmacie identite, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class DocumentsFaux : IDocumentsEchanges
    {
        public ContenuBonEchange? Contenu { get; private set; }
        public byte[] BonEchange(ContenuBonEchange contenu) { Contenu = contenu; return [1, 2, 3]; }
    }

    private static Echange EchangeLu(long confrereId) => new(7, "ECH-2026-00007", new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc), confrereId,
        "Pharmacie du Centre", "donne", "achat", 240m, 2, false, null, "Employé", null, [new("Doliprane 1 g", "L100", new(2027, 6, 30), 2, 120m)]);

    [Fact]
    public async Task Bon_echange_avec_pharmacie_fiche_du_confrere_et_nom_de_fichier()
    {
        var faux = new Faux();
        faux.Echanges[7] = EchangeLu(10);
        var docs = new DocumentsFaux();

        var r = await new ImprimerBonEchange(faux, new PharmacieFixe(), docs).ExecuterAsync(7);

        Assert.NotNull(r);
        Assert.Equal("bon_echange_ECH-2026-00007.pdf", r.Value.NomFichier);
        Assert.Equal([1, 2, 3], r.Value.Pdf);
        Assert.Equal("Pharmacie Essai", docs.Contenu!.Pharmacie.Nom);
        Assert.Equal("Alger", docs.Contenu.Confrere.Wilaya);
        Assert.Equal("ECH-2026-00007", docs.Contenu.Echange.Numero);
    }

    [Fact]
    public async Task Bon_echange_introuvable_renvoie_null()
    {
        var docs = new DocumentsFaux();
        Assert.Null(await new ImprimerBonEchange(new Faux(), new PharmacieFixe(), docs).ExecuterAsync(999));
        Assert.Null(docs.Contenu);
    }

    [Fact]
    public async Task Bon_echange_sans_fiche_garde_le_nom_lu_avec_l_echange()
    {
        var faux = new Faux();
        faux.Echanges[7] = EchangeLu(55);
        var docs = new DocumentsFaux();

        await new ImprimerBonEchange(faux, new PharmacieFixe(), docs).ExecuterAsync(7);

        Assert.Equal("Pharmacie du Centre", docs.Contenu!.Confrere.Nom);
        Assert.Null(docs.Contenu.Confrere.WilayaCode);
    }
}
