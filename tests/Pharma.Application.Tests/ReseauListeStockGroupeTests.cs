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
/// « Go stock réseau » (décision du titulaire du 2026-12-12, scripts 239 et central 130) : réglage « Les officines du groupe peuvent voir
/// tout mon stock » (groupe seulement, désactivé par défaut, journalisé, pack G) ; liste du stock d'une officine du groupe (droit, filtre,
/// pagination bornée, refus du central en message clair) ; pages vues de mon stock ; réponse « Majorité » hors groupe.
/// </summary>
public class ReseauListeStockGroupeTests
{
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000130");
    private static readonly Guid Autre = Guid.Parse("11111111-2222-3333-4444-000000000131");

    private sealed class Certificat : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => new("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'));
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    private sealed class Central : IClientReseauStockGroupe
    {
        public string Statut { get; set; } = "ok";
        public bool Injoignable { get; set; }
        public List<(Guid Officine, string? Filtre, int Page, int Taille)> Appels { get; } = [];
        public Task<IReadOnlyList<OfficineStockOuvert>> OfficinesStockOuvertAsync(string adresse, CancellationToken ct = default) =>
            Injoignable ? throw new HttpRequestException("coupé")
                : Task.FromResult<IReadOnlyList<OfficineStockOuvert>>([new(Autre, "Pharmacie B", "16", "Kouba", DateTime.UtcNow)]);
        public Task<ReponseStockGroupeSync> StockGroupeAsync(string adresse, Guid officine, string? filtre, int page, int taille, CancellationToken ct = default)
        {
            Appels.Add((officine, filtre, page, taille));
            if (Injoignable) throw new HttpRequestException("coupé");
            return Task.FromResult(Statut == "ok"
                ? new ReponseStockGroupeSync("ok", 41, [new("Doliprane", "1 g", "comprimé", 9, new DateOnly(2027, 6, 30), DateTime.UtcNow)])
                : new ReponseStockGroupeSync(Statut, 0, []));
        }
        public Task<Page<VueStockGroupe>> VuesStockGroupeAsync(string adresse, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<VueStockGroupe>([new(DateTime.UtcNow, "Pharmacie A", 1, true)], 1, page.Page, page.Taille));
    }

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = new(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private static IEnvoiSyncDepot DepotSync()
    {
        var depot = DispatchProxy.Create<IEnvoiSyncDepot, ReseauStockGroupeTests.DepotParametres>();
        ((ReseauStockGroupeTests.DepotParametres)(object)depot).Parametres =
            new(true, Officine, 1, ContratSync.VersionV1, 0, 0, "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
        return depot;
    }

    private static (ConsulterListeStockGroupe Liste, ListerOfficinesStockGroupe Officines, ConsulterVuesStockGroupe Vues, Central Central) Creer(params string[] droits)
    {
        var permissions = new DroitsFactices(droits.Length == 0 ? [Permissions.ReseauConsulter] : droits);
        var c = new Central();
        var h = new Horloge();
        return (new ConsulterListeStockGroupe(DepotSync(), new Certificat(), permissions, c, h),
                new ListerOfficinesStockGroupe(DepotSync(), new Certificat(), permissions, c, h),
                new ConsulterVuesStockGroupe(DepotSync(), new Certificat(), permissions, c, h), c);
    }

    [Fact]
    public void Voir_tout_le_stock_permis_pour_le_groupe_seulement_et_desactive_par_defaut()
    {
        Assert.False(new AdhesionReseau(CerclesReseau.Groupe, true, NiveauxReseau.Quantite, false, false, null, 0, null).VoirToutStock);
        Assert.False(new AdhesionReseauDto(CerclesReseau.Groupe, true, NiveauxReseau.Quantite, false, false, null, 0, null).VoirToutStock);
        RegleReseau.VerifierAdhesion(new AdhesionReseau(CerclesReseau.Groupe, true, NiveauxReseau.Quantite, false, false, null, 0, null, true));
        foreach (var cercle in new[] { CerclesReseau.SousReseaux, CerclesReseau.Zone })
        {
            var e = Assert.Throws<RegleMetierException>(() =>
                RegleReseau.VerifierAdhesion(new AdhesionReseau(cercle, true, NiveauxReseau.OuiNon, true, true, 5, null, 50, true)));
            Assert.Equal($"{cercle}_voir_tout_stock", e.Champ);
            Assert.Contains("groupe du titulaire", e.Message);
        }
    }

    [Fact]
    public async Task Liste_avec_droit_filtre_et_pagination_bornes()
    {
        var (liste, _, _, central) = Creer();
        var p = await liste.ExecuterAsync(Autre, "  doli ", 0, 500, 7);
        Assert.Equal((Autre, (string?)"doli", 1, RegleListeStockGroupe.TailleMax), Assert.Single(central.Appels));
        Assert.Equal((41, 1, RegleListeStockGroupe.TailleMax), (p.Total, p.Numero, p.Taille));
        var l = Assert.Single(p.Lignes);
        Assert.Equal(("Doliprane", 9), (l.Nom, l.Quantite));
        await liste.ExecuterAsync(Autre, "   ", 99_999, 1, 7);
        Assert.Equal(((string?)null, RegleListeStockGroupe.PageMax, RegleListeStockGroupe.TailleMin), (central.Appels[1].Filtre, central.Appels[1].Page, central.Appels[1].Taille));
    }

    [Fact]
    public async Task Liste_refusee_sans_droit_officine_vide_filtre_trop_long_ou_hors_groupe()
    {
        await Assert.ThrowsAsync<DroitRefuseException>(() => Creer("stock.consulter").Liste.ExecuterAsync(Autre, null, 1, 20, 7));
        await Assert.ThrowsAsync<DroitRefuseException>(() => Creer("stock.consulter").Officines.ExecuterAsync(7));
        await Assert.ThrowsAsync<DroitRefuseException>(() => Creer("stock.consulter").Vues.ExecuterAsync(new DemandePage(), 7));
        var (liste, _, _, central) = Creer();
        Assert.Equal(RegleListeStockGroupe.ChampOfficine, (await Assert.ThrowsAsync<RegleMetierException>(() => liste.ExecuterAsync(Guid.Empty, null, 1, 20, 7))).Champ);
        Assert.Equal(RegleListeStockGroupe.ChampFiltre,
            (await Assert.ThrowsAsync<RegleMetierException>(() => liste.ExecuterAsync(Autre, new string('x', 61), 1, 20, 7))).Champ);
        Assert.Empty(central.Appels);
        central.Statut = "non_autorise";
        Assert.Equal(RegleListeStockGroupe.RefusNonAutorise, (await Assert.ThrowsAsync<RegleMetierException>(() => liste.ExecuterAsync(Autre, null, 1, 20, 7))).Message);
        central.Statut = "vide";
        Assert.Empty((await liste.ExecuterAsync(Autre, "inconnu", 1, 20, 7)).Lignes);
        central.Injoignable = true;
        Assert.Equal(RegleListeStockGroupe.RefusInjoignable, (await Assert.ThrowsAsync<RegleMetierException>(() => liste.ExecuterAsync(Autre, null, 1, 20, 7))).Message);
    }

    [Fact]
    public async Task Officines_ouvertes_et_pages_vues_rendues()
    {
        var (_, officines, vues, _) = Creer();
        Assert.Equal("Pharmacie B", Assert.Single(await officines.ExecuterAsync(7)).Nom);
        var v = Assert.Single((await vues.ExecuterAsync(new DemandePage(1, 20), 7)).Lignes);
        Assert.Equal(("Pharmacie A", 1, true), (v.Officine, v.Page, v.Filtre));
    }

    [Fact]
    public void Hors_groupe_la_reponse_majorite_passe_sans_quantite()
    {
        // OfficineZone et OfficineZoneDto : aucune propriété de quantité ; « disponible » par défaut (central antérieur au 130)
        Assert.DoesNotContain(typeof(OfficineZone).GetProperties(), p => p.Name.Contains("Quantite"));
        Assert.DoesNotContain(typeof(OfficineZoneDto).GetProperties(), p => p.Name.Contains("Quantite"));
        Assert.Equal("disponible", new OfficineZoneDto("B", null, null, null, null, "commune", null, null).Resultat);
        Assert.Equal("majorite", new OfficineZone("B", null, null, null, null, "commune", null, null, "majorite").Resultat);
    }
}
