using Pharma.Application.Reseau;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

/// <summary>
/// Réseau d'officines, socle (lot RS1, décisions du titulaire des 2026-11-28 et 2026-11-29) : groupe du titulaire sans restriction par
/// défaut ; réseaux d'entraide et zone en « disponible oui/non » avec plafond et limite de recherches toujours présents ; localisation contrôlée ;
/// droit « reseau.regler » ; journal avant et après.
/// </summary>
public class ReseauReglagesTests
{
    private sealed class DepotEnMemoire : IReseauDepot
    {
        public ReglagesReseau Etat { get; set; } = new(new LocalisationPharmacie(null, null, null, null), Defaut());
        public long? Auteur { get; private set; }
        public List<Commun.JournalDansTransaction> Journal { get; } = [];
        public Task<ReglagesReseau> LireAsync(CancellationToken ct = default) => Task.FromResult(Etat);
        public Task EnregistrerAsync(ReglagesReseau r, long utilisateurId, Commun.JournalDansTransaction? journal = null, CancellationToken ct = default)
        {
            (Etat, Auteur) = (r, utilisateurId);
            if (journal is not null) Journal.Add(journal);   // écrit avec l'enregistrement (même transaction côté SQL)
            return Task.CompletedTask;
        }
        public Task<bool> WilayaConnueAsync(string code, CancellationToken ct = default) => Task.FromResult(code is "16" or "31");
        private static readonly CommuneReferentiel[] Communes = [new(1, "Alger Centre", "16", "Sidi M'hamed", false), new(2, "Oran", "31", "Oran", false)];
        public Task<IReadOnlyList<CommuneReferentiel>> CommunesAsync(string wilaya, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CommuneReferentiel>>(Communes.Where(c => c.WilayaCode == wilaya).ToList());
        public Task<CommuneReferentiel?> CommuneAsync(int id, CancellationToken ct = default) => Task.FromResult(Communes.FirstOrDefault(c => c.Id == id));
    }

    private sealed class Journal : Commun.IJournal
    {
        public List<(string Action, IReadOnlyDictionary<string, object?> Details, string? Droit)> Entrees { get; } = [];
        public Task EcrireAsync(long u, string action, string? table, long? id, IReadOnlyDictionary<string, object?> details, string? droit, CancellationToken ct = default)
        {
            Entrees.Add((action, details, droit));
            return Task.CompletedTask;
        }
    }

    /// <summary>Réglages de départ du script 178.</summary>
    private static List<AdhesionReseau> Defaut() =>
    [
        new(CerclesReseau.Groupe, false, NiveauxReseau.Quantite, false, false, null, 0, null),
        new(CerclesReseau.SousReseaux, false, NiveauxReseau.OuiNon, true, true, 5, null, 50),
        new(CerclesReseau.Zone, false, NiveauxReseau.OuiNon, true, true, 5, null, 50)
    ];

    private static ReglagesReseau Avec(Func<AdhesionReseau, AdhesionReseau> changer, LocalisationPharmacie? loc = null) =>
        new(loc ?? new LocalisationPharmacie("16", null, null, null), Defaut().Select(changer).ToList());

    private sealed class PacksFactices(bool g) : Pharma.Application.Offre.IPacksOffre
    {
        public Task<bool> InclusAsync(string pack, CancellationToken ct = default) => Task.FromResult(g || pack != Pharma.Application.Offre.PacksOffre.MultiOfficines);
        public Task<int> ScannersMobilesAsync(CancellationToken ct = default) => Task.FromResult(0);
    }

    [Fact]
    public async Task Sans_le_pack_G_les_reglages_du_reseau_s_enregistrent_mais_le_groupe_du_titulaire_ne_change_pas()
    {
        // Pack G recentré (décision du titulaire du 2026-12-11) : réseaux de base sans le pack G ; le groupe du titulaire reste au pack G
        var depot = new DepotEnMemoire();
        var modifier = new ModifierReseau(depot, new DroitsFactices(Permissions.ReseauRegler), new PacksFactices(false));
        await modifier.ExecuterAsync(Avec(a => a.Cercle == CerclesReseau.Zone ? a with { Actif = true } : a), 7);
        Assert.True(depot.Etat.Adhesions.Single(a => a.Cercle == CerclesReseau.Zone).Actif);

        var e = await Assert.ThrowsAsync<Pharma.Application.Offre.OptionNonIncluseException>(() =>
            modifier.ExecuterAsync(Avec(a => a with { Actif = true }), 7));
        Assert.Contains("G", e.Message);
        Assert.False(depot.Etat.Adhesions.Single(a => a.Cercle == CerclesReseau.Groupe).Actif);

        // Avec le pack G : permis
        await new ModifierReseau(depot, new DroitsFactices(Permissions.ReseauRegler), new PacksFactices(true)).ExecuterAsync(Avec(a => a with { Actif = true }), 7);
        Assert.True(depot.Etat.Adhesions.Single(a => a.Cercle == CerclesReseau.Groupe).Actif);
    }

    [Fact]
    public void Groupe_du_titulaire_sans_restriction_par_defaut_accepte()
    {
        var r = RegleReseau.Verifier(Avec(a => a with { Actif = true }));
        var groupe = r.Adhesions.Single(a => a.Cercle == CerclesReseau.Groupe);
        Assert.Equal((NiveauxReseau.Quantite, (int?)null, (int?)null), (groupe.Niveau, groupe.PlafondBoites, groupe.RecherchesJour));
        Assert.Equal(CerclesReseau.Tous, r.Adhesions.Select(a => a.Cercle));
    }

    [Theory]
    [InlineData(CerclesReseau.SousReseaux)]
    [InlineData(CerclesReseau.Zone)]
    public void Hors_groupe_jamais_la_quantite_et_toujours_plafond_et_limite(string cercle)
    {
        var quantite = Assert.Throws<RegleMetierException>(() => RegleReseau.Verifier(Avec(a => a.Cercle == cercle ? a with { Niveau = NiveauxReseau.Quantite } : a)));
        Assert.Contains("jamais la quantité", quantite.Message);
        Assert.Equal($"{cercle}_niveau", quantite.Champ);
        Assert.Equal($"{cercle}_plafond", Assert.Throws<RegleMetierException>(() =>
            RegleReseau.Verifier(Avec(a => a.Cercle == cercle ? a with { PlafondBoites = null } : a))).Champ);
        Assert.Equal($"{cercle}_recherches", Assert.Throws<RegleMetierException>(() =>
            RegleReseau.Verifier(Avec(a => a.Cercle == cercle ? a with { RecherchesJour = null } : a))).Champ);
    }

    [Theory]
    [InlineData(0, null, null, "plafond")]
    [InlineData(21, null, null, "plafond")]
    [InlineData(null, -1, null, "reserve")]
    [InlineData(null, 1000, null, "reserve")]
    [InlineData(null, null, 0, "recherches")]
    [InlineData(null, null, 501, "recherches")]
    public void Bornes_des_restrictions_du_groupe(int? plafond, int? reserve, int? recherches, string champ)
    {
        var e = Assert.Throws<RegleMetierException>(() => RegleReseau.Verifier(Avec(a => a.Cercle == CerclesReseau.Groupe
            ? a with { PlafondBoites = plafond, ReserveBoites = reserve, RecherchesJour = recherches } : a)));
        Assert.Equal($"groupe_{champ}", e.Champ);
    }

    [Fact]
    public void Le_titulaire_peut_restreindre_son_groupe()
    {
        var r = RegleReseau.Verifier(Avec(a => a.Cercle == CerclesReseau.Groupe
            ? a with { Niveau = NiveauxReseau.OuiNon, PlafondBoites = 3, ReserveBoites = 2, RecherchesJour = 20, ExclurePsychotropes = true } : a));
        Assert.Equal(NiveauxReseau.OuiNon, r.Adhesions[0].Niveau);
    }

    [Fact]
    public void Trois_cercles_chacun_une_fois()
    {
        var sansZone = new ReglagesReseau(new LocalisationPharmacie(null, null, null, null), Defaut().Take(2).ToList());
        Assert.Throws<RegleMetierException>(() => RegleReseau.Verifier(sansZone));
        var double_ = new ReglagesReseau(new LocalisationPharmacie(null, null, null, null), [.. Defaut().Take(2), Defaut()[0]]);
        Assert.Throws<RegleMetierException>(() => RegleReseau.Verifier(double_));
    }

    [Fact]
    public void Localisation_mise_en_forme_et_controlee()
    {
        // Script 181 : plus de coordonnées ; adresse sur une ligne (espaces et retours réduits), 1 000 caractères au plus (revue n° 106)
        var l = RegleReseau.VerifierLocalisation(new LocalisationPharmacie("9", "  Blida  ", "  12, rue des Roses \r\n  Ouled Yaïch "));
        Assert.Equal(("09", "Blida", "12, rue des Roses Ouled Yaïch"), (l.WilayaCode, l.Commune, l.Adresse));
        Assert.Null(RegleReseau.VerifierLocalisation(new LocalisationPharmacie(null, null, "   ")).Adresse);
        Assert.Equal("adresse", Assert.Throws<RegleMetierException>(() =>
            RegleReseau.VerifierLocalisation(new LocalisationPharmacie(null, null, new string('x', 1001)))).Champ);
        Assert.Equal(1000, RegleReseau.VerifierLocalisation(new LocalisationPharmacie(null, null, new string('x', 1000))).Adresse!.Length);
        Assert.Equal("commune", Assert.Throws<RegleMetierException>(() =>
            RegleReseau.VerifierLocalisation(new LocalisationPharmacie(null, new string('x', 81), null, null))).Champ);
        Assert.Equal("wilaya", Assert.Throws<RegleMetierException>(() =>
            RegleReseau.VerifierLocalisation(new LocalisationPharmacie("70", null, null, null))).Champ);
    }

    [Theory]
    [InlineData(CerclesReseau.Groupe)]
    [InlineData(CerclesReseau.SousReseaux)]
    [InlineData(CerclesReseau.Zone)]
    public void Tout_cercle_active_exige_la_wilaya(string cercle)
    {
        // Décision du titulaire du 2026-11-29 : localisation obligatoire pour entrer dans un réseau, quel qu'il soit
        var e = Assert.Throws<RegleMetierException>(() => RegleReseau.Verifier(Avec(a => a.Cercle == cercle ? a with { Actif = true } : a,
            new LocalisationPharmacie(null, "Blida", "1, rue de la Liberté"))));
        Assert.Equal("wilaya", e.Champ);
        // Tous les cercles inactifs : la localisation peut rester vide
        Assert.Null(RegleReseau.Verifier(Avec(a => a, new LocalisationPharmacie(null, null, null, null))).Localisation.WilayaCode);
    }

    [Fact]
    public async Task Enregistrement_exige_le_droit_puis_journalise_avant_et_apres()
    {
        var depot = new DepotEnMemoire();
        var saisie = Avec(a => a.Cercle == CerclesReseau.Groupe ? a with { Actif = true } : a, new LocalisationPharmacie("16", "Alger-Centre", "Rue Didouche Mourad"));

        await Assert.ThrowsAsync<Commun.DroitRefuseException>(() => new ModifierReseau(depot, new DroitsFactices()).ExecuterAsync(saisie, 7));
        await Assert.ThrowsAsync<Commun.DroitRefuseException>(() => new ConsulterReseau(depot, new DroitsFactices()).ExecuterAsync(7));
        Assert.Empty(depot.Journal);

        await new ModifierReseau(depot, new DroitsFactices(Permissions.ReseauRegler)).ExecuterAsync(saisie, 7);
        Assert.Equal(7, depot.Auteur);
        Assert.True(depot.Etat.Adhesions[0].Actif);
        // Le journal part AVEC l'enregistrement (même transaction), jamais dans un second appel
        var entree = Assert.Single(depot.Journal);
        var (action, details, droit) = (entree.Action, entree.Details, entree.PermissionCode);
        Assert.Equal((ModifierReseau.Action, Permissions.ReseauRegler), (action, droit));
        Assert.True(details.ContainsKey("avant") && details.ContainsKey("apres"));
        Assert.Contains("Rue Didouche Mourad", System.Text.Json.JsonSerializer.Serialize(details["apres"]));
    }

    [Fact]
    public async Task Wilaya_absente_du_referentiel_refusee()
    {
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => new ModifierReseau(new DepotEnMemoire(), new DroitsFactices(Permissions.ReseauRegler))
            .ExecuterAsync(Avec(a => a, new LocalisationPharmacie("42", null, null, null)), 7));
        Assert.Equal("wilaya", e.Champ);
    }

    [Fact]
    public async Task Voir_tout_mon_stock_exige_le_pack_G_et_part_au_journal_avant_et_apres()
    {
        // « Go stock réseau » (2026-12-12, script 239) : réglage du groupe du titulaire, donc pack G ; journal « reseau_regle » avec la valeur
        var depot = new DepotEnMemoire();
        var ouvert = Avec(a => a.Cercle == CerclesReseau.Groupe ? a with { Actif = true, VoirToutStock = true } : a);
        await Assert.ThrowsAsync<Pharma.Application.Offre.OptionNonIncluseException>(() =>
            new ModifierReseau(depot, new DroitsFactices(Permissions.ReseauRegler), new PacksFactices(false)).ExecuterAsync(ouvert, 7));
        Assert.False(depot.Etat.Adhesions.Single(a => a.Cercle == CerclesReseau.Groupe).VoirToutStock);

        await new ModifierReseau(depot, new DroitsFactices(Permissions.ReseauRegler), new PacksFactices(true)).ExecuterAsync(ouvert, 7);
        Assert.True(depot.Etat.Adhesions.Single(a => a.Cercle == CerclesReseau.Groupe).VoirToutStock);
        var j = Assert.Single(depot.Journal);
        Assert.Equal(ModifierReseau.Action, j.Action);
        var json = System.Text.Json.JsonSerializer.Serialize(j.Details);
        Assert.Contains("\"voir_tout_stock\":false", json);
        Assert.Contains("\"voir_tout_stock\":true", json);

        // Hors groupe : refusé, rien d'enregistré
        await Assert.ThrowsAsync<RegleMetierException>(() => new ModifierReseau(depot, new DroitsFactices(Permissions.ReseauRegler), new PacksFactices(true))
            .ExecuterAsync(Avec(a => a.Cercle == CerclesReseau.Zone ? a with { VoirToutStock = true } : a), 7));
        Assert.Single(depot.Journal);
    }

    [Fact]
    public async Task Commune_du_referentiel_reprend_son_nom_et_doit_etre_dans_la_wilaya()
    {
        var depot = new DepotEnMemoire();
        var modifier = new ModifierReseau(depot, new DroitsFactices(Permissions.ReseauRegler));

        await modifier.ExecuterAsync(Avec(a => a, new LocalisationPharmacie("16", "saisie ignorée", null, 1)), 7);
        Assert.Equal(("16", "Alger Centre", (int?)1), (depot.Etat.Localisation.WilayaCode, depot.Etat.Localisation.Commune, depot.Etat.Localisation.CommuneId));

        var autre = await Assert.ThrowsAsync<RegleMetierException>(() => modifier.ExecuterAsync(Avec(a => a, new LocalisationPharmacie("16", null, null, 2)), 7));
        var inconnue = await Assert.ThrowsAsync<RegleMetierException>(() => modifier.ExecuterAsync(Avec(a => a, new LocalisationPharmacie("16", null, null, 99)), 7));
        Assert.Equal(("commune", "commune"), (autre.Champ, inconnue.Champ));
        Assert.Equal((int?)1, depot.Etat.Localisation.CommuneId);
    }

    [Fact]
    public async Task Communes_d_une_wilaya_exigent_le_droit_et_une_wilaya()
    {
        var depot = new DepotEnMemoire();
        await Assert.ThrowsAsync<Commun.DroitRefuseException>(() => new ListerCommunes(depot, new DroitsFactices()).ExecuterAsync("16", 7));
        var lister = new ListerCommunes(depot, new DroitsFactices(Permissions.ReseauRegler));
        Assert.Equal("wilaya", (await Assert.ThrowsAsync<RegleMetierException>(() => lister.ExecuterAsync(" ", 7))).Champ);
        Assert.Equal("Oran", Assert.Single(await lister.ExecuterAsync("31", 7)).Nom);
    }
}
