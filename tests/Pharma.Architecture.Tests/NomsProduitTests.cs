using System.Text.RegularExpressions;
using Pharma.Shared;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Nom du produit « Tracodex » (décision du titulaire du 2026-11-29) : lecture du nouveau nom d'abord, de l'ancien « PharmaOfficine » en secours
/// (dossiers et variables d'environnement), sans jamais déplacer un dossier ; noms de clés et de certificats déjà créés conservés.
/// </summary>
public sealed class NomsProduitTests : IDisposable
{
    private readonly string racine = Path.Combine(Path.GetTempPath(), "noms-produit-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(racine, recursive: true); } catch (IOException) { }
    }

    // ---- Variables d'environnement ----

    [Theory]
    [InlineData("TRACODEX_API", "PHARMA_API")]
    [InlineData("TRACODEX_POSTE", "PHARMA_POSTE")]
    [InlineData("TRACODEX_POSTE_REGLAGES", "PHARMA_POSTE_REGLAGES")]
    [InlineData("TRACODEX_POSTE_IDENTITE", "PHARMA_POSTE_IDENTITE")]
    [InlineData("TRACODEX_IMPRIMANTE_TICKETS", "PHARMA_IMPRIMANTE_TICKETS")]
    [InlineData("TRACODEX_IMPRIMANTE_ETIQUETTES", "PHARMA_IMPRIMANTE_ETIQUETTES")]
    [InlineData("TRACODEX_TICKET_LARGEUR_MM", "PHARMA_TICKET_LARGEUR_MM")]
    [InlineData("TRACODEX_CENTRAL_CONNEXION", "PHARMA_CLOUD_CONNEXION")]
    [InlineData("TRACODEX_CENTRAL_DOSSIER", "PHARMA_CLOUD_DOSSIER")]
    [InlineData("TRACODEX_CENTRAL_MOT_DE_PASSE", "PHARMA_CLOUD_MOT_DE_PASSE")]
    [InlineData("TRACODEX_CENTRAL_ADMIN_CONNEXION", "PHARMA_CLOUD_ADMIN_CONNEXION")]
    [InlineData("TRACODEX_CENTRAL_ECRANS_CONNEXION", "PHARMA_CLOUD_ECRANS_CONNEXION")]
    [InlineData("TRACODEX_CENTRAL_ETAT_CONNEXION", "PHARMA_CLOUD_ETAT_CONNEXION")]
    [InlineData("TRACODEX_CENTRAL_SMTP_HOTE", "PHARMA_CLOUD_SMTP_HOTE")]
    public void Chaque_variable_a_son_ancien_nom(string nouveau, string ancien)
    {
        Assert.Equal(ancien, NomsProduit.NomAncienVariable(nouveau));
    }

    [Fact]
    public void Variable_le_nouveau_nom_l_emporte_et_l_ancien_sert_de_secours()
    {
        var env = new Dictionary<string, string?> { ["TRACODEX_API"] = "http://nouveau/", ["PHARMA_API"] = "http://ancien/", ["PHARMA_POSTE"] = "CAISSE 1" };
        Assert.Equal("http://nouveau/", NomsProduit.Variable("TRACODEX_API", env.GetValueOrDefault));
        Assert.Equal("CAISSE 1", NomsProduit.Variable("TRACODEX_POSTE", env.GetValueOrDefault));   // seul l'ancien nom est posé : lu
        Assert.Null(NomsProduit.Variable("TRACODEX_POSTE_IDENTITE", env.GetValueOrDefault));
    }

    [Fact]
    public void Variable_vide_ou_blanche_comptee_comme_absente_et_l_ancien_nom_prend_le_relais()
    {
        var env = new Dictionary<string, string?> { ["TRACODEX_CENTRAL_DOSSIER"] = "", ["PHARMA_CLOUD_DOSSIER"] = @"D:\central" };
        Assert.Equal(@"D:\central", NomsProduit.Variable("TRACODEX_CENTRAL_DOSSIER", env.GetValueOrDefault));
        Assert.Null(NomsProduit.Variable("TRACODEX_CENTRAL_MOT_DE_PASSE", env.GetValueOrDefault));
    }

    [Fact]
    public void Variable_un_nom_sans_prefixe_produit_n_a_pas_d_ancien_nom()
    {
        Assert.Equal("AUTRE", NomsProduit.NomAncienVariable("AUTRE"));
        Assert.Equal("1", NomsProduit.Variable("AUTRE", n => n == "AUTRE" ? "1" : null));
    }

    [Fact]
    public void Variable_lit_l_environnement_du_processus()
    {
        var nom = "TRACODEX_ESSAI_" + Guid.NewGuid().ToString("N");
        var ancien = NomsProduit.NomAncienVariable(nom);
        Assert.Equal("PHARMA_ESSAI_" + nom["TRACODEX_ESSAI_".Length..], ancien);
        Environment.SetEnvironmentVariable(ancien, "secours");
        try
        {
            Assert.Equal("secours", NomsProduit.Variable(nom));
            Environment.SetEnvironmentVariable(nom, "nouveau");
            Assert.Equal("nouveau", NomsProduit.Variable(nom));
        }
        finally
        {
            Environment.SetEnvironmentVariable(nom, null);
            Environment.SetEnvironmentVariable(ancien, null);
        }
    }

    // ---- Dossiers ----

    private string Parent(string nom) => Directory.CreateDirectory(Path.Combine(racine, nom)).FullName;

    [Fact]
    public void Dossier_neuf_aucun_des_deux_n_existe_le_nouveau_nom_est_donne()
    {
        var parent = Parent("neuf");
        Assert.Equal(Path.Combine(parent, "Tracodex", "GED"), NomsProduit.Combiner(parent, "GED"));
    }

    [Fact]
    public void Ancien_dossier_seul_est_garde_sans_rien_deplacer_ni_creer()
    {
        var parent = Parent("ancien-seul");
        var ancien = Directory.CreateDirectory(Path.Combine(parent, "PharmaOfficine")).FullName;
        File.WriteAllText(Path.Combine(ancien, "secrets-serveur.dat"), "protege");

        Assert.Equal(Path.Combine(ancien, "GED"), NomsProduit.Combiner(parent, "GED"));
        Assert.Equal(ancien, NomsProduit.Resoudre(Path.Combine(parent, "Tracodex")));
        Assert.False(Directory.Exists(Path.Combine(parent, "Tracodex")));                 // aucun dossier créé
        Assert.True(File.Exists(Path.Combine(ancien, "secrets-serveur.dat")));           // aucun fichier déplacé
    }

    [Fact]
    public void Nouveau_dossier_present_il_l_emporte_meme_si_l_ancien_existe_aussi()
    {
        var parent = Parent("les-deux");
        Directory.CreateDirectory(Path.Combine(parent, "PharmaOfficine"));
        Directory.CreateDirectory(Path.Combine(parent, "Tracodex"));
        Assert.Equal(Path.Combine(parent, "Tracodex", "Poste"), NomsProduit.Combiner(parent, "Poste"));
    }

    [Fact]
    public void Chemin_sans_le_nom_du_produit_reste_tel_quel()
    {
        var parent = Parent("autre");
        Directory.CreateDirectory(Path.Combine(parent, "PharmaOfficine"));
        var chemin = Path.Combine(parent, "Autre", "GED");
        Assert.Equal(chemin, NomsProduit.Resoudre(chemin));
        Assert.Equal("", NomsProduit.Resoudre(""));
        // « Tracodex » doit être un dossier entier : « TracodexEssai » n'est pas le produit
        var voisin = Path.Combine(parent, "TracodexEssai", "GED");
        Assert.Equal(voisin, NomsProduit.Resoudre(voisin));
    }

    [Fact]
    public void Chemin_regle_avec_le_nouveau_nom_suit_l_ancien_dossier_s_il_existe_seul()
    {
        var parent = Parent("regle");
        var ancien = Directory.CreateDirectory(Path.Combine(parent, "PharmaOfficine")).FullName;
        Assert.Equal(Path.Combine(ancien, "GED", "Ordonnances"), NomsProduit.Resoudre(Path.Combine(parent, "Tracodex", "GED", "Ordonnances")));
        Assert.Equal(Path.Combine(ancien, "GED"), NomsProduit.Resoudre(Path.Combine(parent, "tracodex", "GED")));     // casse de Windows
    }

    [Fact]
    public void Avertissement_une_seule_fois_par_dossier_et_jamais_ecrit_pendant_la_resolution()
    {
        var parent = Parent("avertir");
        Directory.CreateDirectory(Path.Combine(parent, "PharmaOfficine"));
        var messages = new List<string>();

        NomsProduit.Vider(messages.Add);                                   // vide ce qui venait d'autres tests
        messages.Clear();
        NomsProduit.Combiner(parent, "GED");
        NomsProduit.Combiner(parent, "Poste");
        NomsProduit.Resoudre(Path.Combine(parent, "Tracodex"));
        Assert.Empty(messages);                                            // rien n'est écrit tant que le programme n'a pas vidé

        NomsProduit.Vider(messages.Add);
        var message = Assert.Single(messages);                             // un seul avertissement pour ce dossier
        Assert.Contains(Path.Combine(parent, "PharmaOfficine"), message);
        Assert.Contains("aucun déplacement automatique", message);

        NomsProduit.Combiner(parent, "GED");
        messages.Clear();
        NomsProduit.Vider(messages.Add);
        Assert.Empty(messages);                                            // déjà annoncé : pas de répétition
    }

    // ---- Noms conservés et noms visibles ----

    private static string Depot() => BaseJetableM4.RacineDepot();

    [Fact]
    public void Les_executables_visibles_portent_le_nom_du_produit_et_les_espaces_de_noms_ne_changent_pas()
    {
        var attendus = new Dictionary<string, string> { ["Pharma.Api"] = "Tracodex.Api", ["Pharma.Desktop"] = "Tracodex", ["Pharma.Editeur"] = "Tracodex.Editeur" };
        foreach (var (projet, assembly) in attendus)
        {
            var csproj = File.ReadAllText(Path.Combine(Depot(), "src", projet, projet + ".csproj"));
            Assert.Contains($"<AssemblyName>{assembly}</AssemblyName>", csproj);
            Assert.Contains($"<RootNamespace>{projet}</RootNamespace>", csproj);
        }
    }

    [Fact]
    public void Le_service_windows_de_l_api_s_appelle_Tracodex_API()
    {
        var program = File.ReadAllText(Path.Combine(Depot(), "src", "Pharma.Api", "Program.cs"));
        Assert.Contains("o.ServiceName = \"Tracodex API\"", program);
        Assert.DoesNotContain("PharmaOfficine API", program);
    }

    [Fact]
    public void Les_scripts_et_documents_de_mise_en_production_ne_citent_que_les_nouveaux_noms()
    {
        var scripts = Path.Combine(Depot(), "scripts");
        foreach (var f in Directory.EnumerateFiles(scripts, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".ps1") || f.EndsWith(".cmd")))
        {
            if (f.Contains(Path.Combine("scripts", "dev"))) continue;   // scripts de développement : anciens noms conservés
            // Les lignes de repli sur l'ancien dossier (PC de développement) et la recherche des anciennes règles de pare-feu gardent l'ancien nom
            var texte = string.Join('\n', File.ReadAllLines(f).Where(l => !l.Contains("anciennes", StringComparison.Ordinal)));
            Assert.DoesNotMatch(@"Program Files\\PharmaOfficine|NT SERVICE\\PharmaOfficine|""PharmaOfficine API|Pharma\.Api\.exe|Pharma\.Desktop\.exe", texte);
        }
        foreach (var doc in new[] { "manuel-mep.md", "mise-en-production.md" })
        {
            var texte = File.ReadAllText(Path.Combine(Depot(), "docs", doc));
            Assert.DoesNotMatch(@"Program Files\\PharmaOfficine|PharmaOfficine API|Pharma\.Api\.exe|Pharma\.Desktop\.exe|PHARMA_(API|POSTE|IMPRIMANTE|TICKET|CLOUD)", texte);
        }
    }

    [Fact]
    public void La_cle_de_l_offre_et_la_cle_des_postes_gardent_leur_nom_pour_ne_pas_perdre_l_activation()
    {
        var cle = File.ReadAllText(Path.Combine(Depot(), "src", "Pharma.Infrastructure", "Offre", "CleServeur.cs"));
        Assert.Contains("public const string Nom = \"PharmaOfficine-Serveur\"", cle);
        Assert.Contains("NE PAS RENOMMER", cle);
        var poste = File.ReadAllText(Path.Combine(Depot(), "src", "Pharma.Desktop", "Services", "IdentitePoste.cs"));
        Assert.Matches(new Regex(@"NE PAS RENOMMER[^\r\n]*\r?\n\s*var nom = ""PharmaOfficine-Poste-"""), poste);
    }

    [Fact]
    public void Les_noms_de_base_par_defaut_d_une_nouvelle_installation_sont_tracodex_et_tracodex_central()
    {
        var scripts = Path.Combine(Depot(), "scripts");
        foreach (var f in new[] { "basculer-pc-secours.ps1", "restaurer_pharmacie.ps1", Path.Combine("second-serveur", "copier-ged.ps1"), Path.Combine("second-serveur", "verifier-second-serveur.ps1") })
            Assert.Matches(@"\[string\]\$Base\s*=\s*""tracodex""", File.ReadAllText(Path.Combine(scripts, f)));
        Assert.Contains("-Base tracodex ", File.ReadAllText(Path.Combine(scripts, "..", "database", "init", "officine", "mettre_a_jour_base_officine.ps1")));
        Assert.Contains("-Base tracodex_central ", File.ReadAllText(Path.Combine(scripts, "..", "database", "init", "cloud", "00_creer_base_centrale.ps1")));
        // Les bases de développement et d'essai ne sont pas renommées
        Assert.Contains("Database=pharmacie_dev", File.ReadAllText(Path.Combine(scripts, "initialiser_base_locale.ps1")));
    }
}
