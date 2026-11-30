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
/// Réseau d'officines (décisions du titulaire du 2026-11-30) : table de correspondance de TOUS les refus d'une recherche ailleurs (statuts du
/// central, erreurs HTTP, coupure) en message court et nature (indisponible / patienter / définitif) ; cause qui désactive la recherche sur le
/// poste ; demandes refusées pour indisponibilité gardées jusqu'à la fin de la journée et vendeur prévenu au retour du service, jamais relancées.
/// </summary>
public class ReseauRefusRetourTests
{
    // ---- Table de correspondance ----

    public static TheoryData<string, NatureRefusReseau, string?> Statuts => new()
    {
        { "indisponible_rs4", NatureRefusReseau.Definitif, null },
        { "reseau_inconnu", NatureRefusReseau.Definitif, "reseau" },
        { "non_membre", NatureRefusReseau.Definitif, "reseau" },
        { "non_adherent", NatureRefusReseau.Definitif, null },
        { "charte", NatureRefusReseau.Definitif, null },
        { "suspendu", NatureRefusReseau.Definitif, null },
        { "produit_sans_cle", NatureRefusReseau.Definitif, "produit" },
        { "quantite_invalide", NatureRefusReseau.Definitif, "quantite" },
        { "lieu_invalide", NatureRefusReseau.Definitif, "lieu" },
        { "precedente_inconnue", NatureRefusReseau.Definitif, null },
        { "limite", NatureRefusReseau.Definitif, null },
        { "rafale", NatureRefusReseau.Patienter, null },
        { "essais", NatureRefusReseau.Definitif, null },
        { "produit_exclu", NatureRefusReseau.Definitif, null },
        { "statut_jamais_vu", NatureRefusReseau.Patienter, null },
    };

    [Theory]
    [MemberData(nameof(Statuts))]
    public void Chaque_statut_du_central_a_un_message_court_et_sa_nature(string statut, NatureRefusReseau nature, string? champ)
    {
        var r = RefusReseaux.DuStatut(statut, RechercheReseau.Zone, 20);
        Assert.NotNull(r);
        Assert.Equal(nature, r.Nature);
        Assert.Equal(champ, r.Champ);
        Assert.False(r.Transitoire, "un statut du central n'est jamais une indisponibilité du service");
        Assert.DoesNotContain('\n', r.Message);
        Assert.True(r.Message.Length <= 110, $"message court : {r.Message}");
    }

    [Fact]
    public void Ok_n_est_pas_un_refus_et_non_membre_depend_de_la_recherche()
    {
        Assert.Null(RefusReseaux.DuStatut("ok", RechercheReseau.Cascade, 999));
        Assert.Equal(RefusReseaux.NonMembre, RefusReseaux.DuStatut("non_membre", RechercheReseau.Cascade, 999)!.Message);
        Assert.Equal(RefusReseaux.NonMembreGroupe, RefusReseaux.DuStatut("non_membre", RechercheReseau.Groupe, 999)!.Message);
        Assert.Equal(RefusReseaux.NonMembreReseau, RefusReseaux.DuStatut("non_membre", RechercheReseau.Zone, 20)!.Message);
        Assert.Contains("de 1 à 20 boîtes", RefusReseaux.DuStatut("quantite_invalide", RechercheReseau.Zone, 20)!.Message);
        Assert.Contains("de 1 à 999 boîtes", RefusReseaux.DuStatut("quantite_invalide", RechercheReseau.Groupe, 999)!.Message);
        // Le message « membre d'aucun réseau » ne parle plus d'activer le partage
        Assert.DoesNotContain("partage", RefusReseaux.NonMembre);
        // Décision du 2026-11-30 : on rejoint un réseau depuis l'espace titulaire du serveur central (pas depuis Stock › Réseau d'officines)
        Assert.Equal("Rejoignez un réseau depuis votre espace titulaire du serveur central.", RefusReseaux.NonMembre);
        Assert.Equal(RefusReseaux.NonMembre, new ResultatEtatZone(true, [], null, false).Blocage?.Message);
        // Décision du 2026-11-30 (« ok recommandations charte ») : le groupe du titulaire se confirme au poste, pas en rejoignant un réseau
        Assert.Equal("Groupe du titulaire non actif : confirmez-le dans Administration › Réseau d’officines.", RefusReseaux.NonMembreGroupe);
        Assert.DoesNotContain("rejoignez un réseau", RefusReseaux.NonMembreGroupe, StringComparison.OrdinalIgnoreCase);
    }

    public static TheoryData<int?, NatureRefusReseau, string> CodesHttp => new()
    {
        { null, NatureRefusReseau.Indisponible, RefusReseaux.Injoignable },
        { 401, NatureRefusReseau.Definitif, RefusReseaux.CertificatRefuse },
        { 403, NatureRefusReseau.Definitif, RefusReseaux.AccesRefuse },
        { 404, NatureRefusReseau.Definitif, RefusReseaux.CentralAncien },
        { 400, NatureRefusReseau.Definitif, "Demande refusée par le serveur central." },
        { 408, NatureRefusReseau.Indisponible, RefusReseaux.Injoignable },
        { 429, NatureRefusReseau.Patienter, RefusReseaux.Patienter },
        { 500, NatureRefusReseau.Indisponible, RefusReseaux.Injoignable },
        { 502, NatureRefusReseau.Indisponible, RefusReseaux.Injoignable },
        { 503, NatureRefusReseau.Indisponible, RefusReseaux.Sature },
    };

    [Theory]
    [MemberData(nameof(CodesHttp))]
    public void Erreurs_HTTP_du_central_en_message_court(int? code, NatureRefusReseau nature, string message)
    {
        var r = RefusReseaux.DeLErreur(new ServeurCentralException("serveur central : x", code));
        Assert.Equal((nature, message), (r!.Nature, r.Message));
    }

    [Fact]
    public void Coupure_et_delai_sont_une_indisponibilite_annulation_du_poste_n_en_est_pas_une()
    {
        Assert.True(RefusReseaux.DeLErreur(new HttpRequestException("coupé"))!.Transitoire);
        Assert.True(RefusReseaux.DeLErreur(new TaskCanceledException("délai"))!.Transitoire);
        using var annule = new CancellationTokenSource();
        annule.Cancel();
        Assert.Null(RefusReseaux.DeLErreur(new TaskCanceledException("annulé"), annule.Token));
        Assert.False(RefusReseaux.EstTransport(new TaskCanceledException("annulé"), annule.Token));
        Assert.Null(RefusReseaux.DeLErreur(new InvalidOperationException("autre")));
    }

    // ---- Cause qui désactive la recherche sur le poste ----

    [Fact]
    public void Blocage_synchronisation_puis_injoignable_puis_membre_d_aucun_reseau()
    {
        Assert.Equal(ResultatEtatZone.BlocageSynchronisation, new ResultatEtatZone(false, [], ResultatEtatZone.NonActivee).Blocage?.Code);
        Assert.Equal(RefusReseaux.SynchronisationNonActivee, new ResultatEtatZone(false, [], ResultatEtatZone.NonActivee).Blocage?.Message);
        Assert.Equal(ResultatEtatZone.BlocageInjoignable, new ResultatEtatZone(false, [], ResultatEtatZone.Injoignable).Blocage?.Code);
        Assert.Equal(ResultatEtatZone.BlocageNonMembre, new ResultatEtatZone(true, [], null, false).Blocage?.Code);
        // Interrupteur de l'éditeur faux mais membre d'aucun réseau : la cause reste dite (le groupe ne dépend pas de l'interrupteur)
        Assert.Equal(ResultatEtatZone.BlocageNonMembre, new ResultatEtatZone(false, [], null, false).Blocage?.Code);
        Assert.Null(new ResultatEtatZone(true, [], null, true).Blocage);
        // Central antérieur au script 076 : appartenance inconnue, rien n'est désactivé pour elle
        Assert.Null(new ResultatEtatZone(true, [], null, null).Blocage);
    }

    // ---- Demandes en attente et retour du service ----

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    [Fact]
    public void Demande_gardee_pour_son_poste_et_son_employe_seulement_une_par_recherche_jusqu_a_la_fin_de_la_journee()
    {
        var h = new Horloge();
        var d = new DemandesReseauEnAttente(h);
        d.Noter("CAISSE-1", 7, 1, "Amoxypen 1 g", 2, "cascade", null);
        d.Noter("CAISSE-1", 7, 1, "Amoxypen 1 g", 2, "cascade", null);   // même demande : une seule gardée
        d.Noter("CAISSE-2", 8, 1, "Amoxypen 1 g", 2, "groupe", null);
        d.Noter("CAISSE-1", 7, 3, "Doliprane", 1, "inconnue", null);      // recherche inconnue : ignorée
        d.Noter(" ", 7, 3, "Doliprane", 1, "groupe", null);               // sans poste : ignorée
        Assert.True(d.EnAttente);
        Assert.Empty(d.Pretes("CAISSE-1", 7));                            // pas encore prête
        Assert.Equal(["CAISSE-1", "CAISSE-2"], d.MarquerPretes().Order());
        Assert.Empty(d.MarquerPretes());                                  // prévenus une seule fois
        Assert.False(d.EnAttente);
        var siennes = d.Pretes("caisse-1", 7);
        Assert.Single(siennes);
        Assert.Equal(("Amoxypen 1 g", 2, "cascade"), (siennes[0].Produit, siennes[0].Quantite, siennes[0].Recherche));
        Assert.Empty(d.Pretes("CAISSE-1", 8));                            // un autre employé du même poste ne la voit pas
        Assert.False(d.Fermer(siennes[0].Id, "CAISSE-2", 7));             // ni un autre poste ne la ferme
        Assert.True(d.Fermer(siennes[0].Id, "CAISSE-1", 7));
        Assert.Empty(d.Pretes("CAISSE-1", 7));
        // Lendemain : tout est oublié
        h.MaintenantUtc = h.MaintenantUtc.AddDays(1);
        Assert.Empty(d.Pretes("CAISSE-2", 8));
        Assert.False(d.EnAttente);
    }

    [Fact]
    public void Au_plus_Max_demandes_les_plus_anciennes_oubliees()
    {
        var d = new DemandesReseauEnAttente(new Horloge());
        for (var i = 0; i < DemandesReseauEnAttente.Max + 5; i++) d.Noter("CAISSE-1", 7, i, "P" + i, 1, "groupe", null);
        d.MarquerPretes();
        var pretes = d.Pretes("CAISSE-1", 7);
        Assert.Equal(DemandesReseauEnAttente.Max, pretes.Count);
        Assert.DoesNotContain(pretes, x => x.ProduitId < 5);
    }

    private sealed class Certificat : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => new("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'));
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    private sealed class Central : IClientReseauZone
    {
        public Exception? Erreur { get; set; } = new HttpRequestException("coupé");
        public int AppelsEtat { get; private set; }
        public int Recherches { get; private set; }
        public Task<EtatZoneSync> EtatZoneAsync(string adresse, CancellationToken ct = default)
        {
            AppelsEtat++;
            return Erreur is { } e ? throw e : Task.FromResult(new EtatZoneSync(true, [], true));
        }
        public Task<ReponseZoneSync> RechercherZoneAsync(string adresse, string reseau, string? num, string? cb, int quantite, CancellationToken ct = default)
        {
            Recherches++;
            return Erreur is { } e ? throw e : Task.FromResult(new ReponseZoneSync("ok", []));
        }
    }

    private sealed class Produits : IReseauDepot
    {
        public Task<ReglagesReseau> LireAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task EnregistrerAsync(ReglagesReseau r, long u, JournalDansTransaction? journal = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> WilayaConnueAsync(string code, CancellationToken ct = default) => Task.FromResult(true);
        public Task<ProduitReseau?> ProduitAsync(long id, CancellationToken ct = default) => Task.FromResult<ProduitReseau?>(new ProduitReseau(id, "Amoxypen 1 g", "12/A345", null));
    }

    private static IEnvoiSyncDepot DepotSync()
    {
        var depot = DispatchProxy.Create<IEnvoiSyncDepot, ReseauStockGroupeTests.DepotParametres>();
        ((ReseauStockGroupeTests.DepotParametres)(object)depot).Parametres =
            new(true, Guid.NewGuid(), 1, ContratSync.VersionV1, 0, 0, "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
        return depot;
    }

    [Fact]
    public async Task Refus_pour_indisponibilite_garde_la_demande_puis_le_retour_previent_le_poste_sans_rien_relancer()
    {
        var h = new Horloge();
        var demandes = new DemandesReseauEnAttente(h);
        var central = new Central();
        var droits = new DroitsFactices([Permissions.ReseauConsulter]);
        var cas = new ChercherZone(DepotSync(), new Certificat(), droits, central, new Produits(), h, demandes);
        var sonde = new SonderRetourReseau(demandes, DepotSync(), new Certificat(), central, h);

        // Aucune demande : aucun essai du central
        Assert.Empty(await sonde.ExecuterAsync());
        Assert.Equal(0, central.AppelsEtat);

        // Refus définitif (certificat refusé) : rien n'est gardé
        central.Erreur = new ServeurCentralException("serveur central : 401", 401);
        Assert.Equal(RefusReseaux.CertificatRefuse, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, "defaut:commune", 2, 7, default, "CAISSE-1"))).Message);
        Assert.False(demandes.EnAttente);

        // Central saturé : refus court, demande gardée
        central.Erreur = new ServeurCentralException("serveur central : 503", 503);
        Assert.Equal(RefusReseaux.Sature, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, "defaut:commune", 2, 7, default, "CAISSE-1"))).Message);
        Assert.True(demandes.EnAttente);

        // Toujours injoignable : rien n'est prévenu
        central.Erreur = new HttpRequestException("coupé");
        Assert.Empty(await sonde.ExecuterAsync());
        Assert.True(demandes.EnAttente);

        // Retour du service : le poste est rendu, la demande est prête, AUCUNE recherche n'a été relancée
        var recherchesAvant = central.Recherches;
        central.Erreur = null;
        Assert.Equal(["CAISSE-1"], await sonde.ExecuterAsync());
        Assert.Equal(recherchesAvant, central.Recherches);
        var pretes = demandes.Pretes("CAISSE-1", 7);
        Assert.Equal(("zone", "defaut:commune", 2), (pretes.Single().Recherche, pretes.Single().Reseau, pretes.Single().Quantite));
    }

    [Fact]
    public void Signal_reseau_dispo_envoye_aux_seuls_postes_concernes()
    {
        var d = new Pharma.Application.Caisse.DiffuseurCaisse();
        var a1 = d.Abonner("CAISSE-1")!;
        var a2 = d.Abonner("CAISSE-2")!;
        d.SignalerPostes(Pharma.Application.Caisse.SortesSignal.ReseauDispo, ["caisse-1"]);
        Assert.True(a1.Lecteur.TryRead(out var s));
        Assert.Equal(Pharma.Application.Caisse.SortesSignal.ReseauDispo, s!.Sorte);
        Assert.False(a2.Lecteur.TryRead(out _));
        d.SignalerPostes("inconnue", ["CAISSE-1"]);
        d.SignalerPostes(Pharma.Application.Caisse.SortesSignal.ReseauDispo, []);
        Assert.False(a1.Lecteur.TryRead(out _));
    }
}
