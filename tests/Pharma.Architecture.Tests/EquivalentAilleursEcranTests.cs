namespace Pharma.Architecture.Tests;

/// <summary>
/// « Disponible ailleurs » malgré un équivalent en stock (script 202, 2026-12-01) : câblage de la Caisse et de l'écran Réseau (fenêtre rouge,
/// vérification au clic), routes protégées, garde serveur dans les trois recherches réseau (le poste ne peut pas la contourner), retour à la
/// caisse et lien grisé avec sa cause inchangés.
/// </summary>
public class EquivalentAilleursEcranTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void Caisse_verifie_l_equivalent_au_clic_et_ouvre_la_fenetre_avant_la_recherche_ailleurs()
    {
        var caisse = Lire("src", "Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("@onclick=\"() => OrienterAsync(p.Id, p.NomCommercial)\">Disponible ailleurs</button>", caisse);
        Assert.Contains("var (etat, _) = await Api.EquivalentAilleursAsync(produitId);", caisse);
        Assert.Contains("if (etat is { Equivalent: not null, Justifiee: false })", caisse);
        Assert.Contains("<FenetreEquivalentEnStock Etat=\"eqa\" ProduitId=\"od.Id\" Produit=\"@od.Nom\" OnPoursuivre=\"PoursuivreAilleurs\" OnAnnuler=\"GarderEquivalent\" />", caisse);
        // Retour à la caisse (commit 4e700d3) et lien grisé avec sa cause : inchangés
        Assert.Contains("&orientation=1", caisse);
        Assert.Contains("(lignes.Any(l => l.Quantite > 0) ? \"&panier=1\" : \"\")", caisse);
        Assert.Contains("<button type=\"button\" class=\"lien-bouton\" data-champ=\"disponible_ailleurs\" disabled title=\"@zoneMessage\">Disponible ailleurs</button>", caisse);
    }

    [Fact]
    public void Ecran_reseau_demande_la_raison_avant_toute_recherche()
    {
        var reseau = Lire("src", "Pharma.Desktop", "Composants", "Pages", "ReseauStock.razor");
        Assert.Contains("var (eq, _) = await Api.EquivalentAilleursAsync(produit.Id);", reseau);
        Assert.Contains("if (eq is { Equivalent: not null, Justifiee: false }) { equivalentAilleurs = eq; return; }", reseau);
        Assert.Contains("<FenetreEquivalentEnStock Etat=\"eqa\" ProduitId=\"produit.Id\"", reseau);
        Assert.Contains("← Revenir à la caisse", reseau);
    }

    [Fact]
    public void Fenetre_rouge_avec_l_equivalent_son_stock_et_la_raison_de_la_liste_reglable()
    {
        var fenetre = Lire("src", "Pharma.Desktop", "Composants", "Caisse", "FenetreEquivalentEnStock.razor");
        Assert.Contains("Un équivalent est disponible dans la pharmacie : pourquoi le chercher ailleurs ?", fenetre);
        Assert.Contains("<div id=\"d-equivalent-stock\" class=\"bandeau\" role=\"alert\">", fenetre);
        Assert.Contains("<section class=\"panneau fenetre-equivalent\"", fenetre);
        Assert.Contains("@Etat.Equivalent.Stock boîte(s)", fenetre);
        Assert.Contains("Api.MotifsAsync(\"reseau_malgre_equivalent\")", fenetre);
        Assert.Contains("@if (motif == \"autre\")", fenetre);
        Assert.Contains("Api.JustifierAilleursAsync(", fenetre);
        var css = Lire("src", "Pharma.Desktop", "wwwroot", "css", "app.css");
        Assert.Contains(".panneau.fenetre-equivalent {", css);
        Assert.Contains("border: 2px solid var(--urgent-vif)", css);
        Assert.Contains(".fenetre-equivalent h2 { margin: 0; color: var(--urgent); }", css);
    }

    [Fact]
    public void Message_du_poste_efface_des_que_le_champ_est_corrige_refus_du_serveur_garde()
    {
        // Recette 2026-12-09 : « Raison « Autre » : précisez-la » restait affiché une fois le texte saisi
        var fenetre = Lire("src", "Pharma.Desktop", "Composants", "Caisse", "FenetreEquivalentEnStock.razor");
        Assert.Contains("@bind=\"motif\" @bind:after=\"ChampCorrige\"", fenetre);
        Assert.Contains("@bind=\"texte\" @bind:event=\"oninput\" @bind:after=\"ChampCorrige\"", fenetre);
        Assert.Contains("\"motif_texte\" => motif != \"autre\" || !string.IsNullOrWhiteSpace(texte),", fenetre);
        Assert.Contains("_ => false", fenetre);
        Assert.Contains("Refuser(\"motif_texte\", \"Raison « Autre » : précisez-la.\")", fenetre);
        // Refus du serveur : message gardé (aucun champ visé)
        Assert.Contains("if (r is null) { erreur = e ?? \"Raison non enregistrée : réessayez.\"; return; }", fenetre);
    }

    [Fact]
    public void Routes_protegees_et_garde_dans_les_trois_recherches_reseau()
    {
        var routes = Lire("src", "Pharma.Api", "Endpoints", "ReseauEndpoints.cs");
        foreach (var route in new[] { "g.MapGet(\"/equivalent\"", "g.MapPost(\"/equivalent/justification\"" })
        {
            var i = routes.IndexOf(route, StringComparison.Ordinal);
            Assert.True(i >= 0, route);
            var suite = routes[i..routes.IndexOf("ExigerPack(PacksOffre.MultiOfficines);", i, StringComparison.Ordinal)];
            Assert.Contains(".ExigerPermission(Permissions.ReseauConsulter)", suite);
        }
        foreach (var fichier in new[] { "StockGroupe.cs", "ZoneReseau.cs", "CascadeReseau.cs" })
        {
            var source = Lire("src", "Pharma.Application", "Reseau", fichier);
            Assert.Contains("GardeEquivalentAilleurs? garde = null)", source);
            Assert.Contains("if (garde is not null) await garde.ExigerAsync(produitId, utilisateurId, ct);", source);
        }
        var di = Lire("src", "Pharma.Application", "DependencyInjection.cs");
        Assert.Contains("services.AddScoped<Reseau.GardeEquivalentAilleurs>();", di);
        Assert.Contains("services.AddScoped<Reseau.JustifierRechercheAilleurs>();", di);
        Assert.Contains("services.AddScoped<Application.Reseau.IJustificationsEquivalent, Reseau.JustificationsEquivalentSql>();",
            Lire("src", "Pharma.Infrastructure", "DependencyInjection.cs"));
    }

    [Fact]
    public void Liste_de_motifs_reglable_en_administration_et_libelles_du_journal_et_du_controle_interne()
    {
        Assert.Contains("(\"reseau_malgre_equivalent\", \"Recherche ailleurs malgré un équivalent en stock\")",
            Lire("src", "Pharma.Desktop", "Composants", "Pages", "AdminMotifs.razor"));
        var libelles = Lire("src", "Pharma.Desktop", "Services", "Libelles.cs");
        Assert.Contains("[\"caisse.chercher_malgre_equivalent\"] = \"Chercher ailleurs malgré un équivalent en stock\"", libelles);
        Assert.Contains("\"reseau_malgre_equivalent\" => \"Recherche ailleurs malgré un équivalent en stock\"", libelles);
        Assert.Contains("\"ailleurs_malgre_equivalent\" => \"Recherche ailleurs malgré un équivalent en stock\"",
            Lire("src", "Pharma.Desktop", "Composants", "Pages", "Surveillance.razor"));
    }
}
