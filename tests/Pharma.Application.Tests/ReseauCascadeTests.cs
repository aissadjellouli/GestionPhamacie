using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Commun;
using Pharma.Application.Reseau;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Recherche en cascade dans tous les réseaux (« go cascade », décisions du titulaire du 2026-11-30, script central 067) : droit, quantité
/// (1 à 999), lieu préféré (commune, daïra, wilaya bien formés), produit sans clé, statuts du central en messages clairs, « Élargir » (recherche
/// précédente transmise), niveaux sautés rendus, central injoignable ; lieux du référentiel (2 lettres au moins, 10 au plus).
/// </summary>
public class ReseauCascadeTests
{
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000067");

    private sealed class Certificat(CertificatSyncInfo? info) : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => info;
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    private sealed class Central : IClientReseauCascade
    {
        public static readonly Guid Recherche = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000067");
        public ReponseCascadeSync Reponse { get; set; } = new("ok", Recherche,
            [new("groupe", "groupe", "Groupe du titulaire", "Pharmacie B", "021", "2 rue B", "16", "Kouba", 0m, "quantite", 9, new DateOnly(2027, 1, 1), DateTime.UtcNow),
             new("commune", "defaut:commune", "Commune de Kouba", "Pharmacie E", "021", "5 rue E", "16", "Kouba", 0.4m, "disponible", null, null, DateTime.UtcNow)],
            [new("entraide", null, "Réseaux privés", "non_membre")]);
        public bool Injoignable { get; set; }
        public List<(string? Num, string? Cb, int Q, string? LieuType, string? Lieu, Guid? Precedente)> Appels { get; } = [];
        public Task<ReponseCascadeSync> RechercherCascadeAsync(string adresse, string? num, string? cb, int quantite, string? lieuType, string? lieu,
            Guid? precedente, CancellationToken ct = default)
        {
            Appels.Add((num, cb, quantite, lieuType, lieu, precedente));
            return Injoignable ? throw new HttpRequestException("coupé") : Task.FromResult(Reponse);
        }
    }

    private sealed class Depot : IReseauDepot
    {
        public string? DernierTexte { get; private set; }
        public Task<ReglagesReseau> LireAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task EnregistrerAsync(ReglagesReseau r, long u, Commun.JournalDansTransaction? journal = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> WilayaConnueAsync(string code, CancellationToken ct = default) => Task.FromResult(true);
        public Task<ProduitReseau?> ProduitAsync(long id, CancellationToken ct = default) => Task.FromResult(id switch
        {
            1 => new ProduitReseau(1, "Loxamox 750", "12/A345", null),
            2 => new ProduitReseau(2, "Sans clé", null, "  "),
            _ => (ProduitReseau?)null
        });
        public Task<IReadOnlyList<LieuReferentiel>> LieuxAsync(string texte, int max, CancellationToken ct = default)
        {
            DernierTexte = texte;
            return Task.FromResult<IReadOnlyList<LieuReferentiel>>([new("commune", "30", "Ain Merane", "daïra de Ain Merane, 02 · Chlef")]);
        }
    }

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private static IEnvoiSyncDepot DepotSync(bool active)
    {
        var depot = DispatchProxy.Create<IEnvoiSyncDepot, ReseauStockGroupeTests.DepotParametres>();
        ((ReseauStockGroupeTests.DepotParametres)(object)depot).Parametres =
            new(active, Officine, 1, ContratSync.VersionV1, 0, 0, "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
        return depot;
    }

    private static (ChercherCascade Recherche, RechercherLieux Lieux, Central Central, Depot Depot) Creer(bool active = true, params string[] droits)
    {
        var certificat = new Certificat(new CertificatSyncInfo("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a')));
        var permissions = new DroitsFactices(droits.Length == 0 ? [Permissions.ReseauConsulter] : droits);
        var c = new Central();
        var d = new Depot();
        return (new ChercherCascade(DepotSync(active), certificat, permissions, c, d, new Horloge()), new RechercherLieux(d, permissions), c, d);
    }

    [Fact]
    public async Task Cascade_rend_les_officines_dans_l_ordre_du_central_et_les_niveaux_sautes()
    {
        var (recherche, _, central, _) = Creer();
        var r = await recherche.ExecuterAsync(1, 3, null, null, null, 7);
        Assert.Equal(["Pharmacie B", "Pharmacie E"], r.Officines.Select(o => o.Nom));
        Assert.Equal((9, "quantite"), (r.Officines[0].Quantite!.Value, r.Officines[0].Resultat));
        Assert.Null(r.Officines[1].Quantite);
        Assert.Equal("non_membre", Assert.Single(r.Sautes).Raison);
        Assert.Equal(Central.Recherche, r.RechercheId);
        Assert.Equal(("12/A345", (string?)null, 3, (string?)null, (string?)null, (Guid?)null), Assert.Single(central.Appels));
    }

    [Fact]
    public async Task Lieu_prefere_et_recherche_precedente_transmis_au_central()
    {
        var (recherche, _, central, _) = Creer();
        var precedente = Guid.NewGuid();
        var r = await recherche.ExecuterAsync(1, 2, " daira ", " 101 ", precedente, 7);
        Assert.Equal(new LieuPrefere("daira", "101"), r.Lieu);
        Assert.Equal(("daira", "101", precedente), (central.Appels[0].LieuType, central.Appels[0].Lieu, central.Appels[0].Precedente));
    }

    [Theory]
    [InlineData("commune", null)]
    [InlineData(null, "30")]
    [InlineData("pays", "30")]
    [InlineData("wilaya", "2")]
    [InlineData("commune", "3a")]
    [InlineData("daira", "1234567")]
    public async Task Lieu_mal_forme_refuse_sans_appel_au_central(string? type, string? id)
    {
        var (recherche, _, central, _) = Creer();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => recherche.ExecuterAsync(1, 2, type, id, null, 7));
        Assert.Equal(ChercherCascade.ChampLieu, e.Champ);
        Assert.Empty(central.Appels);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public async Task Quantite_hors_bornes_refusee(int quantite)
    {
        var (recherche, _, central, _) = Creer();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => recherche.ExecuterAsync(1, quantite, null, null, null, 7));
        Assert.Equal(ChercherCascade.ChampQuantite, e.Champ);
        Assert.Empty(central.Appels);
    }

    [Fact]
    public async Task Quantite_au_dela_de_20_permise_le_central_ne_cherche_que_dans_le_groupe()
    {
        var (recherche, _, central, _) = Creer();
        await recherche.ExecuterAsync(1, 150, null, null, null, 7);
        Assert.Equal(150, Assert.Single(central.Appels).Q);
    }

    [Fact]
    public async Task Sans_droit_produit_sans_cle_ou_synchronisation_non_activee_refuse()
    {
        await Assert.ThrowsAsync<DroitRefuseException>(() => Creer(true, "stock.consulter").Recherche.ExecuterAsync(1, 2, null, null, null, 7));
        var (recherche, _, central, _) = Creer();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => recherche.ExecuterAsync(2, 2, null, null, null, 7));
        Assert.Equal(ChercherCascade.ChampProduit, e.Champ);
        await Assert.ThrowsAsync<RegleMetierException>(() => Creer(false).Recherche.ExecuterAsync(1, 2, null, null, null, 7));
        Assert.Empty(central.Appels);
    }

    [Theory]
    [InlineData("lieu_invalide", ChercherCascade.ChampLieu)]
    [InlineData("quantite_invalide", ChercherCascade.ChampQuantite)]
    [InlineData("produit_sans_cle", ChercherCascade.ChampProduit)]
    [InlineData("precedente_inconnue", null)]
    [InlineData("inconnu", null)]
    public async Task Refus_global_du_central_en_message_clair(string statut, string? champ)
    {
        var (recherche, _, central, _) = Creer();
        central.Reponse = new ReponseCascadeSync(statut, null, [], []);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => recherche.ExecuterAsync(1, 2, null, null, null, 7));
        Assert.Equal(champ, e.Champ);
        Assert.Equal(ChercherCascade.Refus(statut), e.Message);
    }

    [Fact]
    public async Task Central_injoignable_message_clair_rien_de_garde()
    {
        var (recherche, _, central, _) = Creer();
        central.Injoignable = true;
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => recherche.ExecuterAsync(1, 2, null, null, null, 7));
        Assert.Equal(ChercherZone.RefusInjoignable, e.Message);
    }

    [Fact]
    public void Chaque_raison_de_saut_et_chaque_niveau_ont_un_libelle_clair()
    {
        foreach (var r in new[] { "non_membre", "non_adherent", "suspendu", "charte", "indisponible_rs4", "quantite", "limite", "rafale", "essais" })
            Assert.NotEqual("non interrogé", ChercherCascade.RaisonSaut(r));
        foreach (var n in new[] { "groupe", "entraide", "commune", "daira", "wilaya", "region", "national" })
            Assert.NotEqual(n, ChercherCascade.LibelleNiveau(n));
    }

    [Fact]
    public async Task Lieux_deux_lettres_au_moins_texte_borne_et_droit_exige()
    {
        var (_, lieux, _, depot) = Creer();
        Assert.Empty(await lieux.ExecuterAsync(" a ", 7));
        Assert.Null(depot.DernierTexte);
        Assert.Equal("Ain Merane", Assert.Single(await lieux.ExecuterAsync("  ain mer ", 7)).Libelle);
        Assert.Equal("ain mer", depot.DernierTexte);
        await lieux.ExecuterAsync(new string('x', 200), 7);
        Assert.Equal(60, depot.DernierTexte!.Length);
        await Assert.ThrowsAsync<DroitRefuseException>(() => Creer(true, "stock.consulter").Lieux.ExecuterAsync("ain", 7));
    }
}
