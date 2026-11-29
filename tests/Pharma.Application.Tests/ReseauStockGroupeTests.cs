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
/// Réseau d'officines, stock du groupe du titulaire (lot RS2) : droit « reseau.consulter », synchronisation activée exigée, quantité
/// bornée, produit sans clé refusé avant tout appel, statuts du central traduits en messages clairs, dernière réponse gardée et montrée
/// avec son heure quand le central est injoignable.
/// </summary>
public class ReseauStockGroupeTests
{
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000046");

    public class DepotParametres : DispatchProxy
    {
        public ParametresEnvoiSync Parametres { get; set; } = null!;
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            m?.Name == nameof(IEnvoiSyncDepot.ParametresAsync) ? Task.FromResult(Parametres) : throw new NotSupportedException(m?.Name);
    }

    private sealed class Certificat(CertificatSyncInfo? info) : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => info;
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    private sealed class Central : IClientReseau
    {
        public ReponseGroupeSync Reponse { get; set; } = new("ok", [new(Guid.NewGuid(), "Pharmacie B", "021", "16", "Alger-Centre", "quantite", 10, null, DateTime.UtcNow)]);
        public bool Injoignable { get; set; }
        public List<(string? Num, string? Cb, int Q)> Appels { get; } = [];
        public Task<ReponseGroupeSync> RechercherGroupeAsync(string adresse, string? num, string? cb, int quantite, CancellationToken ct = default)
        {
            Appels.Add((num, cb, quantite));
            return Injoignable ? throw new HttpRequestException("coupé") : Task.FromResult(Reponse);
        }
        public Task<Page<ConsultationReseau>> ConsultationsAsync(string adresse, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<ConsultationReseau>([], 0, page.Page, page.Taille));
        public EtatConfirmationGroupe Etat { get; set; } = new(false, null, 1, 0);
        public Task<EtatConfirmationGroupe> EtatGroupeAsync(string adresse, CancellationToken ct = default) => Task.FromResult(Etat);
        public Task<EtatConfirmationGroupe> ConfirmerGroupeAsync(string adresse, bool confirme, CancellationToken ct = default) =>
            Task.FromResult(Etat = Etat with { Confirme = confirme, ConfirmeLeUtc = confirme ? DateTime.UtcNow : null });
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

    private static ParametresEnvoiSync Parametres(bool active = true) =>
        new(active, Officine, 1, ContratSync.VersionV1, 0, 0, "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);

    private static (ChercherStockGroupe Cas, Central Central, Horloge Horloge) Creer(bool active = true, params string[] droits)
    {
        var depot = DispatchProxy.Create<IEnvoiSyncDepot, DepotParametres>();
        ((DepotParametres)(object)depot).Parametres = Parametres(active);
        var c = new Central();
        var h = new Horloge();
        var cas = new ChercherStockGroupe(depot, new Certificat(new CertificatSyncInfo("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'))),
            new DroitsFactices(droits.Length == 0 ? [Permissions.ReseauConsulter] : droits), c, new Depot(), new MemoireStockGroupe(), h);
        return (cas, c, h);
    }

    [Fact]
    public async Task Recherche_avec_le_numero_d_enregistrement_et_la_quantite_souhaitee()
    {
        var (cas, central, _) = Creer();
        var r = await cas.ExecuterAsync(1, 3, 7);
        Assert.Equal(("12/A345", (string?)null, 3), Assert.Single(central.Appels));
        Assert.False(r.DeLaMemoire);
        Assert.Equal(("Amoxypen 1 g", 3, 10), (r.Produit, r.Quantite, r.Officines.Single().Quantite));
    }

    [Fact]
    public async Task Refus_sans_droit_sans_synchronisation_quantite_hors_bornes_ou_produit_sans_cle_sans_appel()
    {
        await Assert.ThrowsAsync<DroitRefuseException>(() => Creer(true, "stock.consulter").Cas.ExecuterAsync(1, 1, 7));
        Assert.Equal(ChercherStockGroupe.RefusNonActivee, (await Assert.ThrowsAsync<RegleMetierException>(() => Creer(false).Cas.ExecuterAsync(1, 1, 7))).Message);
        var (cas, central, _) = Creer();
        Assert.Equal("quantite", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, 0, 7))).Champ);
        Assert.Equal("quantite", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, 1000, 7))).Champ);
        Assert.Equal(ChercherStockGroupe.RefusSansCle, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(2, 1, 7))).Message);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(99, 1, 7));
        Assert.Empty(central.Appels);
    }

    [Theory]
    [InlineData("non_adherent", ChercherStockGroupe.RefusNonAdherent)]
    [InlineData("produit_sans_cle", ChercherStockGroupe.RefusSansCle)]
    public async Task Statuts_du_central_traduits_en_messages_clairs(string statut, string message)
    {
        var (cas, central, _) = Creer();
        central.Reponse = new ReponseGroupeSync(statut, []);
        Assert.Equal(message, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, 1, 7))).Message);
    }

    [Fact]
    public async Task Central_injoignable_derniere_reponse_avec_son_heure_sinon_message_clair()
    {
        var (cas, central, horloge) = Creer();
        central.Injoignable = true;
        Assert.Equal(ChercherStockGroupe.RefusInjoignable, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, 2, 7))).Message);
        central.Injoignable = false;
        var fraiche = await cas.ExecuterAsync(1, 2, 7);
        horloge.MaintenantUtc = horloge.MaintenantUtc.AddMinutes(30);
        central.Injoignable = true;
        var gardee = await cas.ExecuterAsync(1, 2, 7);
        Assert.True(gardee.DeLaMemoire);
        Assert.Equal(fraiche.ReponduLeUtc, gardee.ReponduLeUtc);   // heure de la réponse d'origine, jamais présentée comme fraîche
        // Autre quantité : pas de réponse gardée pour elle
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, 5, 7));
    }
}
