using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Lot 6 H2-0 (« go all H2 » du 2026-12-11, script central 125, Q15) : référentiel des produits au central. Écran et action à l'éditeur seul ;
/// chargement avec le code « legere » ; classeur lu avec le MÊME lecteur que le poste (fichier lié, même contrôle des 100 médicaments) ;
/// classement de la base identique à celui du poste (mêmes substances, même règle de liste que le script officine 023) ; recherche
/// paginée filtrée côté base ; listes déroulantes bornées ; chaque statut a son message ; aucun style en ligne.
/// </summary>
public class ReferentielProduitsEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static string Source(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), "src", "Pharma.Cloud.Web", .. chemin]));
    private static string Page => Source("Composants", "Pages", "ReferentielProduits.razor");
    private static string Actions => Source("Points", "ActionsReferentielProduits.cs");
    private static string Script(string dossier, string nom) => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", dossier, nom));
    private static string Sql => Script("cloud", "125_referentiel_produits_central.sql");

    [Fact]
    public void Ecran_et_chargement_a_l_editeur_seulement()
    {
        foreach (var c in new[] { "/legeres/produits", "/actions/legeres/produits/charger" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        Assert.Contains("if (ctx.Session() is not { Editeur: true }) return Results.Redirect(\"/acces-refuse\");", Actions);
        Assert.Contains(Navigation.Ecrans(Navigation.Editeur.Single(d => d.Cle == "officines")), r => r.Adresse == "legeres/produits" && r.Libelle == "Référentiel des produits");
        Assert.Equal("Référentiel des produits", Navigation.FilEditeur("legeres/produits").Last().Libelle);
        Assert.Contains("SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);", Sql);
    }

    [Fact]
    public void Chargement_avec_le_code_legere_et_journal()
    {
        Assert.NotNull(ActionsCode.Trouver(ActionsCode.Legere));
        Assert.Contains("codes.EmpreinteAction(ActionsCode.Legere, code), id, json", Actions);
        Assert.Contains(".RequireRateLimiting(\"code\");", Actions);
        Assert.Single(Regex.Matches(Page, @"<ChampCode Action=""legere"" Id=""code"" Formulaire=""@FC"""));
        Assert.Single(Regex.Matches(Sql, @"r := cloud_ecran_controler_code\(v\.session_id, 'action', p_empreinte_code\);"));
        Assert.Contains("'referentiel_produits_charge', 'ok'", Sql);
    }

    [Fact]
    public void Chaque_statut_a_son_message()
    {
        foreach (var statut in new[] { "inconnu", "vide", "situation", "illisible", "refuse" })
            Assert.True(Messages.Erreurs.ContainsKey("produits_" + statut), statut);
        Assert.True(Messages.Succes.ContainsKey("produits_charge"));
        Assert.Equal("produits_vide", ActionsReferentielProduits.Cle("vide"));
        Assert.Equal("produits_refuse", ActionsReferentielProduits.Cle("autre"));
        Assert.Equal("faux", ActionsReferentielProduits.Cle("faux"));
    }

    [Fact]
    public void Meme_lecteur_que_le_poste()
    {
        var projet = Source("Pharma.Cloud.Web.csproj");
        Assert.Contains("<Compile Include=\"..\\Pharma.Infrastructure\\Catalogue\\LecteurXlsx.cs\" Link=\"Donnees\\LecteurXlsx.cs\" />", projet);
        Assert.Contains("LecteurXlsx.Lire(", Actions);
        Assert.Contains("Nomenclature.Lire(f.Nom, f.Lignes)", Actions);
        Assert.Contains("Nomenclature.Verifier(lues);", Actions);
    }

    [Fact]
    public void Classement_identique_au_poste()
    {
        var poste = Script("officine", "023_nomenclature.sql");
        static string Substances(string s) => Regex.Match(s, @"FROM unnest\(ARRAY\[(?<l>[^\]]+)\]\) AS m", RegexOptions.Singleline).Groups["l"].Value
            .Replace("\n", " ").Replace("\r", " ");
        static string Normaliser(string s) => Regex.Replace(s, @"\s+", " ").Trim();
        Assert.NotEqual("", Substances(poste));
        Assert.Equal(Normaliser(Substances(poste)), Normaliser(Substances(Sql)));
        Assert.Contains("'Arrêté interministériel du 11 août 2021 (JO n° 61) : psychotropes à risque avéré d''abus'", Sql);
        // Même règle : substance trouvée dans la DCI (majuscules sans accents), puis LISTE I / II, sinon libre
        foreach (var regle in new[]
                 {
                     "WHEN upper(btrim(n.liste)) IN ('LISTE I', 'LISTE 1') THEN 'liste_i'",
                     "WHEN upper(btrim(n.liste)) IN ('LISTE II', 'LISTE 2') THEN 'liste_ii'",
                     "ELSE 'libre' END)",
                     "ORDER BY s.classe DESC LIMIT 1",
                     "translate(upper(coalesce(t, '')), 'ÀÂÄÁÃÇÉÈÊËÍÎÏÌÑÓÔÖÒÕÚÛÜÙÝŸ', 'AAAAACEEEEIIIINOOOOOUUUUYY')",
                 })
        {
            Assert.Contains(regle, poste);
            Assert.Contains(regle.Replace("n.liste", "p_liste"), Sql);
        }
        Assert.Contains("majuscule_sans_accent(n.dci) LIKE '%' || s.motif || '%'", poste);
        Assert.Contains("cloud_majuscule_sans_accent(p_dci) LIKE '%' || s.motif || '%'", Sql);
    }

    [Fact]
    public void Classeur_lu_comme_au_poste_en_json()
    {
        List<string[]> lignes = [["NOMENCLATURE NATIONALE"], ["N°ENREGISTREMENT", "DENOMINATION COMMUNE INTERNATIONALE", "NOM DE MARQUE", "FORME", "DOSAGE", "LISTE"]];
        for (var i = 0; i < 100; i++) lignes.Add([$"01/{i:000}", "PARACETAMOL", $"DOLI-{i}", "COMPRIME", "1 G", ""]);
        lignes.Add(["02/001", "PRÉGABALINE", "LYRIQA", "GELULE", "75 MG", "LISTE I"]);
        var json = ActionsReferentielProduits.LignesJson(Classeur(("Nomenclature Juin 2026", lignes),
            ("Retraits", new List<string[]> { new[] { "N°ENREGISTREMENT", "NOM DE MARQUE", "DCI" }, new[] { "03/001", "ANCIEN", "TRAMADOL" } })));
        Assert.NotNull(json);
        var lues = JsonSerializer.Deserialize<JsonElement[]>(json!)!;
        Assert.Equal(102, lues.Length);
        Assert.Equal("en_vigueur", lues[100].GetProperty("situation").GetString());
        Assert.Equal("PRÉGABALINE", lues[100].GetProperty("dci").GetString());
        Assert.Equal("LISTE I", lues[100].GetProperty("liste").GetString());
        Assert.Equal("retire", lues[101].GetProperty("situation").GetString());
        Assert.Equal("ANCIEN", lues[101].GetProperty("marque").GetString());

        // Moins de 100 médicaments en vigueur (contrôle du poste) ou fichier qui n'est pas un classeur : rien
        Assert.Null(ActionsReferentielProduits.LignesJson(Classeur(("Nomenclature", lignes.Take(50).ToList()))));
        Assert.Null(ActionsReferentielProduits.LignesJson(Encoding.UTF8.GetBytes("pas un classeur")));
    }

    [Fact]
    public void Recherche_paginee_filtres_bornes_et_aucun_style()
    {
        Assert.Contains("<PaginationEcran Page=\"@PageCourante\" Taille=\"@Taille\" Total=\"@Table.Total\"", Page);
        Assert.Contains("Nom=\"fpage\"", Page);
        Assert.Contains("ReferentielProduitsAsync(jeton, Texte, Classe, Situation, PageCourante, Taille", Page);
        Assert.Contains("OFFSET (v_page - 1) * v_taille LIMIT v_taille", Sql);
        // Listes déroulantes : valeurs bornées seulement (classe, situation), identiques à la base
        Assert.Equal(2, Regex.Matches(Page, "<select ").Count);
        Assert.Contains("private static readonly string[] Classes = [\"psychotrope\", \"stupefiant\", \"liste_i\", \"liste_ii\", \"libre\"];", Page);
        Assert.Contains("CHECK (classe IN ('psychotrope', 'stupefiant', 'liste_i', 'liste_ii', 'libre'))", Sql);
        Assert.Contains("private static readonly string[] Situations = [\"en_vigueur\", \"non_renouvele\", \"retire\"];", Page);
        Assert.Contains("CHECK (situation IN ('en_vigueur', 'non_renouvele', 'retire'))", Sql);
        Assert.DoesNotContain("style=", Page);
        Assert.DoesNotContain("style=", Actions);
    }

    /// <summary>Classeur .xlsx minimal (textes en ligne), une feuille par entrée.</summary>
    private static byte[] Classeur(params (string Nom, List<string[]> Lignes)[] feuilles)
    {
        using var flux = new MemoryStream();
        using (var zip = new ZipArchive(flux, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Ecrire(string chemin, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(chemin).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            const string nsr = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            var sheets = string.Concat(feuilles.Select((f, i) => $"<sheet name=\"{f.Nom}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>"));
            Ecrire("xl/workbook.xml", $"<workbook xmlns=\"{ns}\" xmlns:r=\"{nsr}\"><sheets>{sheets}</sheets></workbook>");
            var rels = string.Concat(feuilles.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"{nsr}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>"));
            Ecrire("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{rels}</Relationships>");
            for (var i = 0; i < feuilles.Length; i++)
            {
                var rows = string.Concat(feuilles[i].Lignes.Select(l => "<row>" + string.Concat(l.Select(c =>
                    $"<c t=\"inlineStr\"><is><t>{System.Security.SecurityElement.Escape(c)}</t></is></c>")) + "</row>"));
                Ecrire($"xl/worksheets/sheet{i + 1}.xml", $"<worksheet xmlns=\"{ns}\"><sheetData>{rows}</sheetData></worksheet>");
            }
        }
        return flux.ToArray();
    }
}
