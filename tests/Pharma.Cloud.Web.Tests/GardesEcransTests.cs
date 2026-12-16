using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Scripts centraux 063 et 064 (pharmacies de garde, lot RSG, décisions du titulaire du 2026-11-29) : accès aux écrans par listes fermées,
/// lecture d'une liste officielle (CSV), messages de chaque statut de la base, codes de confirmation par action, formulaires protégés,
/// heure d'Algérie, fil d'Ariane.
/// </summary>
public class GardesEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), .. chemin]));

    private static string Page(string nom) => Lire("src", "Pharma.Cloud.Web", "Composants", "Pages", nom);

    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-555555555555");

    [Theory]
    [InlineData("vendredi", "week_end")]
    [InlineData("Vendredi", "week_end")]
    [InlineData("week-end", "week_end")]
    [InlineData("weekend", "week_end")]
    [InlineData("Nuit", "nuit")]
    [InlineData("jour férié", "ferie")]
    public void Le_type_vendredi_de_l_arrete_est_lu_avec_le_code_interne_week_end(string brut, string attendu)
    {
        // Décision du titulaire du 2026-12-13 : libellé « vendredi » partout ; code interne week_end gardé (données existantes compatibles)
        Assert.Equal(attendu, ImportGardesCsv.Type(brut));
        Assert.Contains(ActionsGardes.Types, t => t.Cle == "week_end" && t.Libelle == "Vendredi");
        Assert.DoesNotContain("Week-end", Page("Gardes.razor"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Ecran_des_gardes_pour_l_editeur_et_le_titulaire_jamais_sans_session()
    {
        foreach (var c in new[] { "/gardes", "/actions/gardes/ajouter", "/actions/gardes/retirer", "/actions/gardes/import/deposer" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));   // la base revérifie la désignation du compte
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
    }

    [Fact]
    public void Designation_des_responsables_et_decision_sur_une_liste_pour_l_editeur_seulement()
    {
        foreach (var c in new[] { "/actions/gardes/responsables/designer", "/actions/gardes/responsables/retirer", "/actions/gardes/import/publier", "/actions/gardes/import/rejeter" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        // Liste fermée : aucune route voisine n'est ouverte par prudence
        Assert.Equal("/acces-refuse", ControleAcces.Redirection("/actions/gardes/responsables", S("editeur")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection("/gardes/autre", S("editeur")));
    }

    [Fact]
    public void Confirmation_d_une_garde_par_le_titulaire_de_l_officine_seulement()
    {
        Assert.Null(ControleAcces.Redirection($"/mes-officines/{Officine}/gardes", S("titulaire")));
        Assert.Null(ControleAcces.Redirection($"/actions/mes-officines/{Officine}/garde-confirmer", S("titulaire")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/mes-officines/{Officine}/gardes", S("editeur")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/actions/mes-officines/{Officine}/garde-confirmer", S("editeur")));
        Assert.Equal("/connexion", ControleAcces.Redirection($"/mes-officines/{Officine}/gardes", null));
        // Identifiant d'officine invalide : refusé
        Assert.Equal("/acces-refuse", ControleAcces.Redirection("/mes-officines/pas-un-uuid/gardes", S("titulaire")));
    }

    [Fact]
    public void Codes_par_action_garde_et_editeur_dans_la_liste_fermee()
    {
        Assert.NotNull(ActionsCode.Trouver(ActionsCode.Garde));
        Assert.Equal("garde", ActionsCode.Garde);
        Assert.Equal("action", ActionsCode.ObjetBase(ActionsCode.Garde));
        Assert.Equal("action:garde", ActionsCode.ObjetEmpreinte(ActionsCode.Garde));
        // Chaque champ de code des pages demande une action de la liste, et la bonne
        foreach (var (page, actions) in new[] { ("Gardes.razor", new[] { "garde", "editeur" }), ("GardesOfficine.razor", new[] { "garde" }) })
        {
            var texte = Page(page);
            var demandees = Regex.Matches(texte, "<ChampCode Action=\"([a-z_]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.NotEmpty(demandees);
            Assert.All(demandees, a => { Assert.NotNull(ActionsCode.Trouver(a)); Assert.Contains(a, actions); });
        }
        var actionsGardes = Lire("src", "Pharma.Cloud.Web", "Points", "ActionsGardes.cs");
        Assert.Contains("ActionsCode.Garde", actionsGardes);
        Assert.Contains("ActionsCode.Editeur", actionsGardes);
    }

    [Fact]
    public void Formulaires_proteges_sans_style_en_ligne_et_avec_leur_code()
    {
        foreach (var nom in new[] { "Gardes.razor", "GardesOfficine.razor" })
        {
            var texte = Page(nom);
            Assert.Equal(Regex.Matches(texte, "<form method=\"post\"").Count, Regex.Matches(texte, "<AntiforgeryToken />").Count);
            Assert.DoesNotContain("style=\"", texte);
            Assert.Contains("<ChampCode ", texte);
        }
        // Dépôt de fichier : formulaire multipart protégé
        var gardes = Page("Gardes.razor");
        Assert.Contains("enctype=\"multipart/form-data\"", gardes);
        // Saisie gardée : chaque formulaire a son nom, repris par le champ du code
        foreach (var f in new[] { "gardes-ajouter", "gardes-retirer", "gardes-responsables-designer", "gardes-responsables-retirer", "gardes-import-publier", "gardes-import-rejeter" })
            Assert.Contains($"Formulaire=\"{f}\"", gardes);
        Assert.Contains("Formulaire=\"gardes-confirmer\"", Page("GardesOfficine.razor"));
    }

    [Fact]
    public void Chaque_statut_des_fonctions_de_la_base_a_son_message()
    {
        var sql = Lire("database", "migration", "cloud", "063_pharmacies_de_garde.sql") + Lire("database", "migration", "cloud", "064_gardes_import_liste_officielle.sql");
        var attendus = new Dictionary<string, string[]>
        {
            ["garde_"] = ["pharmacie", "ambigue", "zone", "type", "periode", "passee", "localisation", "hors_zone", "existe", "inconnue", "terminee", "refuse"],
            ["gardesresp_"] = ["compte", "zone", "existe", "inconnu", "refuse"],
            ["gardeconf_"] = ["inconnue", "terminee", "deja", "refuse"],
            ["gardeimport_"] = ["organisme", "format", "vide", "trop", "inconnu", "decide", "motif", "taille", "encodage", "entete", "trop_de_lignes", "refuse"],
        };
        foreach (var (prefixe, statuts) in attendus)
            foreach (var s in statuts)
                Assert.NotNull(Messages.Erreur(prefixe + s));
        // Les statuts de la base sont tous couverts (hors statuts du code de confirmation, déjà traduits)
        foreach (var s in new[] { "pharmacie", "ambigue", "localisation", "hors_zone", "existe", "inconnue", "terminee", "deja", "compte", "inconnu", "decide", "motif", "organisme", "trop", "vide", "format" })
            Assert.Contains($"'{s}'", sql);
        foreach (var cle in new[] { "garde_ajoutee", "garde_retiree", "gardesresp_designe", "gardesresp_retire", "gardeconf_ok", "gardeimport_depose", "gardeimport_publie", "gardeimport_rejete" })
            Assert.NotNull(Messages.Reussite(cle));
        // Code de confirmation et statut imprévu
        Assert.Equal("faux", ActionsGardes.Cle("garde_", "faux"));
        Assert.Equal("garde_refuse", ActionsGardes.Cle("garde_", "imprevu"));
        Assert.Equal("gardeimport_decide", ActionsGardes.Cle("gardeimport_", "decide"));
    }

    [Fact]
    public void Types_et_zones_identiques_a_la_base()
    {
        var sql = Lire("database", "migration", "cloud", "063_pharmacies_de_garde.sql");
        Assert.Contains("type         text NOT NULL CHECK (type IN (" + string.Join(", ", ActionsGardes.Types.Select(t => $"'{t.Cle}'")) + "))", sql);
        Assert.Contains("zone_niveau  text NOT NULL CHECK (zone_niveau IN (" + string.Join(", ", ActionsGardes.Zones.Select(t => $"'{t.Cle}'")) + "))", sql);
        Assert.Equal(["nuit", "week_end", "ferie"], ActionsGardes.Types.Select(t => t.Cle));
    }

    [Fact]
    public void Vues_de_l_ecran_liste_fermee_responsables_pour_l_editeur_seulement()
    {
        Assert.Equal("tableau", ActionsGardes.Vue(null, false));
        Assert.Equal("tableau", ActionsGardes.Vue("n'importe quoi", true));
        Assert.Equal("import", ActionsGardes.Vue("import", false));
        Assert.Equal("responsables", ActionsGardes.Vue("responsables", true));
        Assert.Equal("tableau", ActionsGardes.Vue("responsables", false));
    }

    [Fact]
    public void Horodatage_d_un_champ_datetime_local_et_refus_des_textes_illisibles()
    {
        Assert.Equal(new DateTime(2026, 12, 4, 20, 0, 0), ActionsGardes.Horodatage("2026-12-04T20:00"));
        Assert.Equal(new DateTime(2026, 12, 4, 20, 0, 0), ActionsGardes.Horodatage(" 2026-12-04 20:00 "));
        Assert.Null(ActionsGardes.Horodatage("demain"));
        Assert.Null(ActionsGardes.Horodatage(null));
    }

    [Fact]
    public void Heure_d_Algerie_un_de_plus_que_UTC_toute_l_annee()
    {
        Assert.Equal(new DateTime(2026, 12, 4, 20, 0, 0), HeureAlger.Convertir(new DateTime(2026, 12, 4, 19, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 7, 4, 20, 0, 0), HeureAlger.Convertir(new DateTimeOffset(2026, 7, 4, 19, 0, 0, TimeSpan.Zero)));
        Assert.Equal("04/12/2026 20:00", HeureAlger.Texte(new DateTime(2026, 12, 4, 19, 0, 0, DateTimeKind.Utc)));
        Assert.Equal("—", HeureAlger.Texte(null));
        Assert.Equal(new DateOnly(2026, 12, 5), HeureAlger.Aujourdhui(new DateTimeOffset(2026, 12, 4, 23, 30, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Fil_d_Ariane_de_la_page_des_gardes_d_une_officine()
    {
        var fil = FilAriane.Construire($"/mes-officines/{Officine}/gardes", "Pharmacie Aube");
        Assert.Equal(["Mes officines", "Pharmacie Aube", "Pharmacies de garde"], fil.Select(m => m.Libelle));
        Assert.Null(fil[^1].Adresse);
        Assert.Equal(FilAriane.OngletMesOfficines, FilAriane.Onglet($"/mes-officines/{Officine}/gardes"));
        Assert.Equal(FilAriane.OngletMesOfficines, FilAriane.Onglet("/gardes"));
    }

    [Fact]
    public void Liste_officielle_lue_telle_quelle_formes_normalisees_seulement()
    {
        var csv = "﻿Pharmacie;Commune;Zone;Type;Début;Fin\r\n"
                  + "Pharmacie de l'Espoir;Bab El Oued;commune;Nuit;2026-12-04 20:00;2026-12-05 08:00\r\n"
                  + "\"Pharmacie \"\"Horizon\"\"\";Alger Centre;Wilaya;week-end;04/12/2026 12:00;05/12/2026 08:00\r\n"
                  + "\r\n"
                  + "Pharmacie du Port;Oran;commune;Jour férié;2026-12-25T08:00;2026-12-25T20:00\r\n";
        var lecture = ImportGardesCsv.Lire(Encoding.UTF8.GetBytes(csv));
        Assert.Null(lecture.Refus);
        Assert.Equal(3, lecture.Lignes.Count);
        Assert.Equal([1, 2, 3], lecture.Lignes.Select(l => l.Numero));
        var a = lecture.Lignes[0];
        Assert.Equal(("Pharmacie de l'Espoir", "Bab El Oued", "commune", "nuit", "2026-12-04T20:00", "2026-12-05T08:00"), (a.Pharmacie, a.Commune, a.Zone, a.Type, a.Debut, a.Fin));
        var b = lecture.Lignes[1];
        Assert.Equal(("Pharmacie \"Horizon\"", "wilaya", "week_end", "2026-12-04T12:00"), (b.Pharmacie, b.Zone, b.Type, b.Debut));
        Assert.Equal("ferie", lecture.Lignes[2].Type);
        // JSON envoyé à la base : une entrée par ligne, mêmes clés que la fonction du script 064
        using var json = JsonDocument.Parse(ImportGardesCsv.Json(lecture.Lignes));
        Assert.Equal(3, json.RootElement.GetArrayLength());
        Assert.Equal(["pharmacie", "commune", "zone", "type", "debut", "fin"], json.RootElement[0].EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void Liste_officielle_ordre_des_colonnes_libre_virgule_et_valeurs_inconnues_gardees_pour_etre_refusees_par_la_base()
    {
        var csv = "fin,debut,type,zone,commune,pharmacie\n2026-12-05 08:00,2026-12-04 20:00,matin,quartier,Alger Centre,Pharmacie X\n";
        var lecture = ImportGardesCsv.Lire(Encoding.UTF8.GetBytes(csv));
        var l = Assert.Single(lecture.Lignes);
        Assert.Equal(("Pharmacie X", "matin", "quartier", "2026-12-04T20:00"), (l.Pharmacie, l.Type, l.Zone, l.Debut));   // rien n'est deviné ni corrigé
        // Date illisible : vide, la base refuse la période
        var mauvaise = ImportGardesCsv.Lire(Encoding.UTF8.GetBytes("pharmacie;commune;zone;type;debut;fin\nP;C;commune;nuit;demain;2026-12-05 08:00\n"));
        Assert.Equal("", mauvaise.Lignes[0].Debut);
        Assert.False(mauvaise.Lignes[0].Illisible);
    }

    [Fact]
    public void Liste_officielle_refus_de_forme_et_ligne_illisible_envoyee_comme_texte()
    {
        Assert.Equal("vide", ImportGardesCsv.Lire(null).Refus);
        Assert.Equal("vide", ImportGardesCsv.Lire([]).Refus);
        Assert.Equal("vide", ImportGardesCsv.Lire(Encoding.UTF8.GetBytes("pharmacie;commune;zone;type;debut;fin\n")).Refus);
        Assert.Equal("taille", ImportGardesCsv.Lire(new byte[ImportGardesCsv.OctetsMax + 1]).Refus);
        Assert.Equal("encodage", ImportGardesCsv.Lire([0xFF, 0xFE, 0xFA, 0x41]).Refus);
        Assert.Equal("entete", ImportGardesCsv.Lire(Encoding.UTF8.GetBytes("pharmacie;commune;zone\nP;C;commune\n")).Refus);
        Assert.Equal("entete", ImportGardesCsv.Lire(Encoding.UTF8.GetBytes("pharmacie;pharmacie;zone;type;debut;fin\nP;P;commune;nuit;a;b\n")).Refus);
        var trop = new StringBuilder("pharmacie;commune;zone;type;debut;fin\n");
        for (var i = 0; i <= ImportGardesCsv.LignesMax; i++) trop.Append("P;C;commune;nuit;2026-12-04 20:00;2026-12-05 08:00\n");
        Assert.Equal("trop_de_lignes", ImportGardesCsv.Lire(Encoding.UTF8.GetBytes(trop.ToString())).Refus);
        Assert.All(ImportGardesCsv.LibellesRefus.Keys, k => Assert.NotNull(Messages.Erreur("gardeimport_" + k)));
        // Mauvais nombre de colonnes : ligne illisible, jugée « format » par la base
        var lecture = ImportGardesCsv.Lire(Encoding.UTF8.GetBytes("pharmacie;commune;zone;type;debut;fin\nseulement;trois;colonnes\n"));
        Assert.True(lecture.Lignes[0].Illisible);
        using var json = JsonDocument.Parse(ImportGardesCsv.Json(lecture.Lignes));
        Assert.Equal(JsonValueKind.String, json.RootElement[0].ValueKind);
    }

    [Fact]
    public void Liste_de_choix_des_pharmacies_et_des_zones_seulement_pour_qui_peut_les_choisir()
    {
        // Les zones (2 000 lignes) ne sont chargées que pour la désignation d'un responsable, jamais pour le tableau ni l'import
        var page = Page("Gardes.razor");
        var tableau = page[page.IndexOf("case \"tableau\":", StringComparison.Ordinal)..page.IndexOf("case \"import\":", StringComparison.Ordinal)];
        Assert.DoesNotContain("GardeZonesAsync", tableau);
        Assert.Contains("GardePharmaciesAsync", tableau);
        Assert.Contains("GardeZonesAsync", page[page.IndexOf("default:", StringComparison.Ordinal)..]);
    }

    [Fact]
    public void Menus_les_liens_vers_les_gardes_sans_onglet_de_plus()
    {
        // Refonte du central (lot 2) : les gardes sont une rubrique du domaine « Officines » de l'éditeur (menu latéral, domaine actif),
        // et leurs trois vues restent des onglets de l'écran des gardes
        var officines = Pharma.Cloud.Web.Donnees.Navigation.Editeur.Single(d => d.Cle == "officines");
        Assert.Contains(Pharma.Cloud.Web.Donnees.Navigation.Ecrans(officines), r => r.Adresse == "gardes");
        Assert.Same(officines, Pharma.Cloud.Web.Donnees.Navigation.DomaineEditeur("gardes"));
        var gardes = Page("Gardes.razor");
        Assert.Contains("href=\"gardes?vue=tableau\"", gardes);
        Assert.Contains("href=\"gardes?vue=responsables\"", gardes);
        Assert.Contains("/gardes\"", Page("MesOfficines.razor").Replace("href=\"gardes\"", "/gardes\""));
    }
}
