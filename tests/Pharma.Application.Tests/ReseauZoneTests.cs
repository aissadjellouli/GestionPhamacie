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
/// Réseau d'officines, lot RS4 (recherche dans les réseaux par défaut et d'entraide, script central 062), DÉSACTIVÉ par l'interrupteur de
/// l'éditeur : état (rien d'affiché quand il est faux, central injoignable ou synchronisation non activée), recherche (droit, quantité,
/// produit sans clé, réseau, statuts du central en messages clairs, aucune réponse gardée en mémoire).
/// </summary>
public class ReseauZoneTests
{
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000062");

    private sealed class Certificat(CertificatSyncInfo? info) : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => info;
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    private sealed class Central : IClientReseauZone
    {
        public EtatZoneSync Etat { get; set; } = new(true, [new("defaut:commune", "Commune de Kouba", true), new("entraide:11111111-0000-0000-0000-000000000062", "Entraide A", false)]);
        public ReponseZoneSync Reponse { get; set; } = new("ok", [new("Pharmacie B", "021", "2 rue B", "16", "Kouba", "commune", 1.2m, DateTime.UtcNow)]);
        public bool Injoignable { get; set; }
        public int AppelsEtat { get; private set; }
        public List<(string Reseau, string? Num, string? Cb, int Q)> Appels { get; } = [];
        public Task<EtatZoneSync> EtatZoneAsync(string adresse, CancellationToken ct = default)
        {
            AppelsEtat++;
            return Injoignable ? throw new HttpRequestException("coupé") : Task.FromResult(Etat);
        }
        public Task<ReponseZoneSync> RechercherZoneAsync(string adresse, string reseau, string? num, string? cb, int quantite, CancellationToken ct = default)
        {
            Appels.Add((reseau, num, cb, quantite));
            return Injoignable ? throw new HttpRequestException("coupé") : Task.FromResult(Reponse);
        }
    }

    private sealed class Depot : IReseauDepot
    {
        public Task<ReglagesReseau> LireAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task EnregistrerAsync(ReglagesReseau r, long u, Commun.JournalDansTransaction? journal = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> WilayaConnueAsync(string code, CancellationToken ct = default) => Task.FromResult(true);
        public Task<ProduitReseau?> ProduitAsync(long id, CancellationToken ct = default) => Task.FromResult(id switch
        {
            1 => new ProduitReseau(1, "Amoxypen 1 g", "12/A345", null),
            2 => new ProduitReseau(2, "Sans clé", null, "  "),
            _ => (ProduitReseau?)null
        });
    }

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = new(2026, 11, 29, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private static IEnvoiSyncDepot DepotSync(bool active)
    {
        var depot = DispatchProxy.Create<IEnvoiSyncDepot, ReseauStockGroupeTests.DepotParametres>();
        ((ReseauStockGroupeTests.DepotParametres)(object)depot).Parametres =
            new(active, Officine, 1, ContratSync.VersionV1, 0, 0, "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
        return depot;
    }

    private static (ChercherZone Recherche, ConsulterEtatZone Etat, Central Central, Horloge Horloge) Creer(bool active = true, params string[] droits)
    {
        var certificat = new Certificat(new CertificatSyncInfo("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a')));
        var permissions = new DroitsFactices(droits.Length == 0 ? [Permissions.ReseauConsulter] : droits);
        var c = new Central();
        var h = new Horloge();
        var memoire = new MemoireEtatZone();
        return (new ChercherZone(DepotSync(active), certificat, permissions, c, new Depot(), h),
                new ConsulterEtatZone(DepotSync(active), certificat, permissions, c, memoire, h), c, h);
    }

    [Fact]
    public async Task Interrupteur_faux_rien_a_afficher_et_aucun_reseau_rendu()
    {
        var (_, etat, central, _) = Creer();
        central.Etat = new EtatZoneSync(false, [new("defaut:commune", "Ne doit pas sortir", true)]);
        var r = await etat.ExecuterAsync(7);
        Assert.False(r.Actif);
        Assert.Empty(r.Reseaux);
        Assert.Null(r.Indisponible);
    }

    [Fact]
    public async Task Interrupteur_vrai_reseaux_rendus_avec_leur_etat_pret()
    {
        var (_, etat, _, _) = Creer();
        var r = await etat.ExecuterAsync(7);
        Assert.True(r.Actif);
        Assert.Equal(["defaut:commune", "entraide:11111111-0000-0000-0000-000000000062"], r.Reseaux.Select(x => x.Reseau));
        Assert.Equal([true, false], r.Reseaux.Select(x => x.Pret));
    }

    [Fact]
    public async Task Etat_sans_droit_refuse_synchronisation_non_activee_ou_central_coupe_rien_a_afficher()
    {
        await Assert.ThrowsAsync<DroitRefuseException>(() => Creer(true, "stock.consulter").Etat.ExecuterAsync(7));
        var (_, inactive, central, _) = Creer(false);
        var r = await inactive.ExecuterAsync(7);
        Assert.Equal((false, ResultatEtatZone.NonActivee), (r.Actif, r.Indisponible));
        Assert.Equal(0, central.AppelsEtat);
        var (_, etat, coupe, horloge) = Creer();
        coupe.Injoignable = true;
        Assert.Equal((false, ResultatEtatZone.Injoignable), ((await etat.ExecuterAsync(7)).Actif, (await etat.ExecuterAsync(7)).Indisponible));
        // Une réponse de moins de 5 minutes sert si le central se coupe ensuite ; au-delà : plus rien
        coupe.Injoignable = false;
        Assert.True((await etat.ExecuterAsync(7)).Actif);
        coupe.Injoignable = true;
        horloge.MaintenantUtc = horloge.MaintenantUtc.AddMinutes(4);
        Assert.True((await etat.ExecuterAsync(7)).Actif);
        horloge.MaintenantUtc = horloge.MaintenantUtc.AddMinutes(2);
        Assert.False((await etat.ExecuterAsync(7)).Actif);
    }

    [Fact]
    public async Task Recherche_avec_la_cle_du_produit_le_reseau_choisi_et_la_quantite()
    {
        var (cas, _, central, _) = Creer();
        var r = await cas.ExecuterAsync(1, "defaut:commune", 3, 7);
        Assert.Equal(("defaut:commune", "12/A345", (string?)null, 3), Assert.Single(central.Appels));
        Assert.Equal(("Amoxypen 1 g", 3, "defaut:commune"), (r.Produit, r.Quantite, r.Reseau));
        var o = Assert.Single(r.Officines);
        Assert.Equal(("Pharmacie B", "2 rue B", "commune"), (o.Nom, o.Adresse, o.Zone));
    }

    [Fact]
    public async Task Recherche_refusee_sans_droit_sans_synchronisation_quantite_reseau_ou_produit_sans_appel()
    {
        await Assert.ThrowsAsync<DroitRefuseException>(() => Creer(true, "stock.consulter").Recherche.ExecuterAsync(1, "defaut:commune", 1, 7));
        Assert.Equal(ChercherStockGroupe.RefusNonActivee, (await Assert.ThrowsAsync<RegleMetierException>(() => Creer(false).Recherche.ExecuterAsync(1, "defaut:commune", 1, 7))).Message);
        var (cas, _, central, _) = Creer();
        Assert.Equal("quantite", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, "defaut:commune", 0, 7))).Champ);
        Assert.Equal("quantite", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, "defaut:commune", ChercherZone.QuantiteMax + 1, 7))).Champ);
        Assert.Equal("reseau", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, "  ", 1, 7))).Champ);
        Assert.Equal(ChercherStockGroupe.RefusSansCle, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(2, "defaut:commune", 1, 7))).Message);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(99, "defaut:commune", 1, 7));
        Assert.Empty(central.Appels);
    }

    [Theory]
    [InlineData("indisponible_rs4", ChercherZone.RefusEnPreparation)]
    [InlineData("reseau_inconnu", "Ce réseau n’est pas un des vôtres : choisissez-en un dans la liste.")]
    [InlineData("charte", "La charte des réseaux doit être signée par le titulaire, sur le serveur central, avant toute recherche.")]
    [InlineData("limite", "Limite de recherches atteinte pour aujourd’hui. Reprise demain, ou contactez directement l’officine.")]
    [InlineData("rafale", "Trop de recherches en peu de temps : patientez une minute.")]
    [InlineData("produit_exclu", "Ce produit n’est pas partagé dans ce réseau (psychotrope ou produit sensible).")]
    public async Task Statuts_du_central_traduits_en_messages_clairs(string statut, string message)
    {
        var (cas, _, central, _) = Creer();
        central.Reponse = new ReponseZoneSync(statut, []);
        Assert.Equal(message, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, "defaut:commune", 1, 7))).Message);
    }

    [Fact]
    public void Chaque_statut_du_central_a_un_message_et_ok_n_en_a_pas()
    {
        Assert.Null(ChercherZone.Refus("ok"));
        foreach (var s in new[] { "indisponible_rs4", "reseau_inconnu", "non_adherent", "charte", "suspendu", "produit_sans_cle", "quantite_invalide", "limite", "rafale", "essais", "produit_exclu" })
            Assert.False(string.IsNullOrWhiteSpace(ChercherZone.Refus(s)), s);
        Assert.Contains("préparation", ChercherZone.Refus("indisponible_rs4"));
    }

    [Fact]
    public async Task Central_injoignable_message_clair_et_aucune_reponse_gardee()
    {
        var (cas, _, central, _) = Creer();
        var r = await cas.ExecuterAsync(1, "defaut:commune", 1, 7);
        Assert.Single(r.Officines);
        central.Injoignable = true;
        Assert.Equal(ChercherZone.RefusInjoignable, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, "defaut:commune", 1, 7))).Message);
    }

    [Fact]
    public async Task Liste_vide_n_est_pas_un_refus()
    {
        var (cas, _, central, _) = Creer();
        central.Reponse = new ReponseZoneSync("ok", []);
        Assert.Empty((await cas.ExecuterAsync(1, "defaut:commune", 1, 7)).Officines);
    }
}
