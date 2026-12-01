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
        public EtatMesReseaux MesReseaux { get; set; } = new(2, 1, true, 1, 1, 0, 0, [], []);
        public int AppelsMesReseaux { get; private set; }
        public Task<EtatMesReseaux> MesReseauxAsync(string adresse, CancellationToken ct = default)
        {
            AppelsMesReseaux++;
            return Injoignable ? throw new HttpRequestException("coupé") : Task.FromResult(MesReseaux);
        }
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

    private sealed class EquivalentEnStockFactice : Pharma.Application.Catalogue.IEquivalentsComptoir
    {
        private static readonly Pharma.Application.Catalogue.ProduitPrixServi Produit = new(1, "Amoxypen 1 g", 10, "1 g", "comprimé", 0, 300);
        private static readonly Pharma.Application.Catalogue.ProduitPrixServi Equivalent = new(6, "Amoxicilline Saidal", 10, "1 g", "comprimé", 4, 250);
        public Task<IReadOnlyList<Pharma.Application.Catalogue.ProduitPrixServi>> ProduitsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Pharma.Application.Catalogue.ProduitPrixServi>>(new[] { Produit, Equivalent }.Where(p => ids.Contains(p.Id)).ToList());
        public Task<IReadOnlyList<Pharma.Application.Catalogue.ProduitPrixServi>> EnStockAsync(IReadOnlyCollection<long> dciIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Pharma.Application.Catalogue.ProduitPrixServi>>([Equivalent]);
    }

    private sealed class AucuneRaison : IJustificationsEquivalent
    {
        public bool Donnee { get; set; }
        public Task<bool> RecenteAsync(long u, long p, TimeSpan v, CancellationToken ct = default) => Task.FromResult(Donnee);
        public Task<(int Rang, string Employe)> DuJourAsync(long u, CancellationToken ct = default) => throw new NotSupportedException();
        public Task EnregistrerAnomalieAsync(long u, string c, string n, string m, int x, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Equivalent_en_stock_sans_raison_donnee_refus_avant_tout_appel_au_central()
    {
        // Script 202 : la garde est vérifiée par le serveur, le poste ne peut pas la contourner
        var depot = DispatchProxy.Create<IEnvoiSyncDepot, DepotParametres>();
        ((DepotParametres)(object)depot).Parametres = Parametres();
        var central = new Central();
        var raison = new AucuneRaison();
        var cas = new ChercherStockGroupe(depot, new Certificat(new CertificatSyncInfo("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'))),
            new DroitsFactices(Permissions.ReseauConsulter), central, new Depot(), new MemoireStockGroupe(), new Horloge(), null,
            new GardeEquivalentAilleurs(new ChercheurEquivalent(new EquivalentEnStockFactice()), raison));
        Assert.Equal(RegleEquivalentAilleurs.ChampEquivalent, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, 2, 7))).Champ);
        Assert.Empty(central.Appels);
        raison.Donnee = true;
        await cas.ExecuterAsync(1, 2, 7);
        Assert.Single(central.Appels);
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

    [Fact]
    public async Task Reponse_gardee_lue_sans_appel_au_central_pour_le_meme_produit_et_la_meme_quantite()
    {
        // Décision du titulaire du 2026-11-30 : central injoignable, le poste montre la dernière réponse gardée sans nouvelle recherche
        var (cas, central, _) = Creer();
        Assert.Null(await cas.ReponseGardeeAsync(1, 2, 7));
        var fraiche = await cas.ExecuterAsync(1, 2, 7);
        central.Injoignable = true;
        var appels = central.Appels.Count;
        var gardee = await cas.ReponseGardeeAsync(1, 2, 7);
        Assert.NotNull(gardee);
        Assert.True(gardee.DeLaMemoire);
        Assert.Equal(fraiche.ReponduLeUtc, gardee.ReponduLeUtc);
        Assert.Equal(appels, central.Appels.Count);                 // aucune recherche au central, aucune consultation comptée
        Assert.Null(await cas.ReponseGardeeAsync(1, 5, 7));          // autre quantité
        Assert.Null(await cas.ReponseGardeeAsync(1, 0, 7));          // quantité hors bornes
        await Assert.ThrowsAsync<DroitRefuseException>(() => Creer(true, "stock.consulter").Cas.ReponseGardeeAsync(1, 2, 7));
    }

    [Fact]
    public void Poste_reponse_gardee_montree_seulement_central_injoignable_avec_son_heure()
    {
        EtatZonePosteDto Etat(string? blocage, string? message) => new(blocage is null, null, true, [], true, blocage, message);
        Assert.True(Pharma.Desktop.Services.RegleReseauAilleurs.MontrerReponseGardee(Etat("injoignable", RefusReseaux.Injoignable)));
        Assert.False(Pharma.Desktop.Services.RegleReseauAilleurs.MontrerReponseGardee(Etat("synchronisation", RefusReseaux.SynchronisationNonActivee)));
        Assert.False(Pharma.Desktop.Services.RegleReseauAilleurs.MontrerReponseGardee(Etat("non_membre", RefusReseaux.NonMembre)));
        Assert.False(Pharma.Desktop.Services.RegleReseauAilleurs.MontrerReponseGardee(Etat(null, null)));
        Assert.False(Pharma.Desktop.Services.RegleReseauAilleurs.MontrerReponseGardee(null));
        // La nouvelle recherche reste grisée avec le message court
        Assert.Equal(RefusReseaux.Injoignable, Pharma.Desktop.Services.RegleReseauAilleurs.Blocage(Etat("injoignable", RefusReseaux.Injoignable)));
        Assert.Equal("injoignable", ResultatEtatZone.BlocageInjoignable);   // même code que le serveur de l'officine
        var maintenant = new DateTime(2026, 11, 30, 16, 0, 0);
        Assert.Equal("Réponse de 14 h 05 — serveur central injoignable",
            Pharma.Desktop.Services.RegleReseauAilleurs.BandeauReponseGardee(new DateTime(2026, 11, 30, 14, 5, 0), maintenant));
        Assert.Equal("Réponse de 9 h 07 — serveur central injoignable",
            Pharma.Desktop.Services.RegleReseauAilleurs.BandeauReponseGardee(new DateTime(2026, 11, 30, 9, 7, 0), maintenant));
        Assert.Equal("Réponse du 29/11 à 18 h 30 — serveur central injoignable",
            Pharma.Desktop.Services.RegleReseauAilleurs.BandeauReponseGardee(new DateTime(2026, 11, 29, 18, 30, 0), maintenant));
    }

    // ---- « Mes réseaux » sur le poste (script central 061) : lecture seule ----

    private static (ConsulterMesReseaux Cas, Central Central, Horloge Horloge) CreerMesReseaux(bool active = true, params string[] droits)
    {
        var depot = DispatchProxy.Create<IEnvoiSyncDepot, DepotParametres>();
        ((DepotParametres)(object)depot).Parametres = Parametres(active);
        var c = new Central();
        var h = new Horloge();
        var cas = new ConsulterMesReseaux(depot, new Certificat(new CertificatSyncInfo("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'))),
            new DroitsFactices(droits.Length == 0 ? [Permissions.ReseauRegler] : droits), c, new MemoireMesReseaux(), h);
        return (cas, c, h);
    }

    [Fact]
    public async Task Mes_reseaux_relus_au_central_avec_la_charte_et_l_etat_du_groupe()
    {
        var (cas, central, horloge) = CreerMesReseaux();
        central.MesReseaux = new EtatMesReseaux(2, 1, true, 2, 1, 3, 1,
            [new("national", "Réseau national"), new("wilaya", "Wilaya 16 · Alger")], [new("Entraide Alger", true, 5, 3, 1)]);
        var r = await cas.ExecuterAsync(7);
        Assert.Equal(1, central.AppelsMesReseaux);
        Assert.False(r.DeLaMemoire);
        Assert.Null(r.Indisponible);
        Assert.Equal(horloge.MaintenantUtc, r.ReponduLeUtc);
        Assert.Equal(2, r.Etat!.Defaut.Count);
        Assert.True(r.Etat.Entraide.Single().Prive);
        Assert.False(r.Etat.CharteSignee);       // version courante 2, dernière signée : 1
        Assert.False(r.Etat.GroupeActif);        // une seule des deux autres officines a confirmé
        Assert.Equal((3, 1), (r.Etat.DemandesEnAttente, r.Etat.VotesEnAttente));
    }

    [Fact]
    public async Task Mes_reseaux_refus_sans_droit_et_synchronisation_non_activee_sans_appel_ni_blocage()
    {
        await Assert.ThrowsAsync<DroitRefuseException>(() => CreerMesReseaux(true, "stock.consulter").Cas.ExecuterAsync(7));
        var (cas, central, _) = CreerMesReseaux(false);
        var r = await cas.ExecuterAsync(7);
        Assert.Null(r.Etat);
        Assert.Equal(ResultatMesReseaux.NonActivee, r.Indisponible);
        Assert.Equal(0, central.AppelsMesReseaux);
    }

    [Fact]
    public async Task Mes_reseaux_central_injoignable_indisponible_sans_exception_puis_memoire_de_cinq_minutes_au_plus_avec_sa_date()
    {
        var (cas, central, horloge) = CreerMesReseaux();
        central.Injoignable = true;
        var vide = await cas.ExecuterAsync(7);
        Assert.Equal((null, ResultatMesReseaux.Injoignable, false), (vide.Etat, vide.Indisponible, vide.DeLaMemoire));
        central.Injoignable = false;
        var fraiche = await cas.ExecuterAsync(7);
        central.Injoignable = true;
        horloge.MaintenantUtc = horloge.MaintenantUtc.AddMinutes(4);
        var gardee = await cas.ExecuterAsync(7);
        Assert.True(gardee.DeLaMemoire);
        Assert.NotNull(gardee.Etat);
        Assert.Equal(fraiche.ReponduLeUtc, gardee.ReponduLeUtc);   // date de la réponse d'origine, jamais présentée comme fraîche
        horloge.MaintenantUtc = horloge.MaintenantUtc.AddMinutes(2);   // 6 minutes : trop ancienne
        var perimee = await cas.ExecuterAsync(7);
        Assert.Null(perimee.Etat);
        Assert.Equal(ResultatMesReseaux.Injoignable, perimee.Indisponible);
    }

    [Fact]
    public void Etat_mes_reseaux_groupe_actif_seulement_si_chaque_officine_a_confirme_et_charte_signee_a_la_version_courante()
    {
        EtatMesReseaux Etat(int? courante, int? signee, bool confirme, int autres, int confirmees) => new(courante, signee, confirme, autres, confirmees, 0, 0, [], []);
        Assert.True(Etat(2, 2, true, 2, 2).GroupeActif);
        Assert.False(Etat(2, 2, false, 2, 2).GroupeActif);
        Assert.False(Etat(2, 2, true, 0, 0).GroupeActif);
        Assert.False(Etat(2, 2, true, 2, 1).GroupeActif);
        Assert.True(Etat(2, 2, true, 1, 1).CharteSignee);
        Assert.False(Etat(2, null, true, 1, 1).CharteSignee);
        Assert.False(Etat(null, null, true, 1, 1).CharteSignee);
    }

    [Fact]
    public void Charte_version_2_signature_de_la_version_1_valable_selon_le_central_078()
    {
        // Script central 078 : la version 2 retire l'engagement de réciprocité sans en ajouter ; la signature de la version 1 reste valable
        Assert.True(new EtatMesReseaux(2, 1, true, 1, 1, 0, 0, [], [], CharteValable: true).CharteSignee);
        Assert.False(new EtatMesReseaux(2, 2, true, 1, 1, 0, 0, [], [], CharteValable: false).CharteSignee);
        // Central antérieur au 078 (CharteValable absent) : signature de la version courante exigée, comme avant
        Assert.False(new EtatMesReseaux(2, 1, true, 1, 1, 0, 0, [], []).CharteSignee);
    }
}
