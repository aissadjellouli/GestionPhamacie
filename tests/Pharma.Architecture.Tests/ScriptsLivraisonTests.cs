using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Lot P1 bis de la protection du code (2026-11-27) : la livraison porte son propre dossier scripts\, limité aux scripts utiles en
/// officine (liste fermée de scripts\mep\creer_livraison.ps1), et leurs commentaires sont retirés par scripts\mep\nettoyer_livraison.ps1
/// sans que leurs instructions changent.
/// </summary>
public class ScriptsLivraisonTests
{
    /// <summary>Fichiers de scripts\ qui ne partent jamais en officine : PC des sources, développement, paquet d'essai, serveur central.</summary>
    private static readonly string[] NonLivres =
    [
        @"creer_paquet_essai.ps1",
        @"initialiser_base_locale.ps1",
        @"dev\essai_cloud_officine.ps1",
        @"dev\preparer_central_vs.ps1",
        @"dev\generer_init_central.ps1",   // init du central régénéré par le développeur (base jetable)
        @"dev\preparer_publication_vitrine.ps1",   // réglages de publication de la vitrine en dev (2026-12-10), jamais en officine
        @"dev\vm\creer_vm.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\generer_secrets.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\central.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\central-maj.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\central-officine.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\officine-maj.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\officine-nif.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\reseau-prive.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\second-serveur-cle.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\officine-synchro.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\poste.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\qarib.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\qarib-suite.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\reprise-bases.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\reprise-purge.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\second-serveur-1.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\serveur-principal.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\serveur-principal-suite.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\invite\titulaire-officine.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\lancer_dans_vm.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\reprise\construire_access.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\reprise\generer_bases_reprise.py",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\surveiller_vm.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"dev\vm\vm_communs.ps1",   // essai en machines virtuelles (docs\essai-machines-virtuelles.md), outil de développement
        @"mep\outils_mep.ps1",
        @"mep\creer_livraison.ps1",
        @"mep\dossier_technique_livraison.ps1",   // dossier technique de chaque version (conformité fiscale, F4), rangé chez l'éditeur
        @"mep\garde_livraison.ps1",
        @"mep\nettoyer_livraison.ps1",
        @"mep\obfusquer_livraison.ps1",
        @"mep\proteger_livraison.ps1",
        @"mep\signer_livraison.ps1",
        @"mep\verifier_vitrine.ps1",
        @"mep\verifier_service_patient.ps1",   // contrôle en lecture seule du service patient Qarib (machine de l'éditeur, 2026-12-13)
        @"mep\installer_vitrine_service.ps1",
        @"mep\installer_central_services.ps1",   // services Windows du serveur central (2026-12-14), jamais en officine
        @"mep\NettoyageSql.cs",
        @"paquet\autoriser_poste.cmd",
        @"paquet\demarrer.cmd",
        @"paquet\installer.ps1",
        @"paquet\LISEZMOI.txt",
    ];

    /// <summary>Scripts livrés dont la source est rangée avec l'init officine (database\init\officine) et non dans scripts\ : copiés dans scripts\mep de la livraison.</summary>
    internal static readonly string[] LivresDepuisInit = [@"mep\creer_base_officine.ps1", @"mep\mettre_a_jour_base_officine.ps1"];

    /// <summary>Chemin, dans le dépôt, de la source d'un script livré.</summary>
    internal static string SourceDepot(string livre) => LivresDepuisInit.Contains(livre, StringComparer.OrdinalIgnoreCase)
        ? Path.Combine(BaseJetableM4.RacineDepot(), "database", "init", "officine", Path.GetFileName(livre) == "creer_base_officine.ps1" ? "00_creer_base_officine.ps1" : Path.GetFileName(livre))
        : Path.Combine(BaseJetableM4.RacineDepot(), "scripts", livre);

    private static string DossierScripts => Path.Combine(BaseJetableM4.RacineDepot(), "scripts");

    private static List<string> Livres()
    {
        var texte = File.ReadAllText(Path.Combine(DossierScripts, "mep", "creer_livraison.ps1"));
        var liste = Regex.Match(texte, @"\$scriptsLivres = @\((?<corps>[^)]*)\)");
        Assert.True(liste.Success, "Liste $scriptsLivres introuvable dans creer_livraison.ps1.");
        return Regex.Matches(liste.Groups["corps"].Value, "\"(?<f>[^\"]+)\"").Select(m => m.Groups["f"].Value).ToList();
    }

    [Fact]
    public void Chaque_fichier_de_scripts_est_classe_livre_ou_non_livre()
    {
        var livres = Livres();
        var presents = Directory.GetFiles(DossierScripts, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(DossierScripts, f).Replace('/', '\\')).ToList();

        Assert.Equal(livres.Count, livres.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Empty(livres.Intersect(NonLivres, StringComparer.OrdinalIgnoreCase));
        var absents = livres.Concat(NonLivres).Except(presents, StringComparer.OrdinalIgnoreCase).Except(LivresDepuisInit, StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(absents.Count == 0, "Classés mais absents de scripts\\ : " + string.Join(", ", absents));
        var nonClasses = presents.Except(livres.Concat(NonLivres), StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(nonClasses.Count == 0,
            "Fichiers de scripts\\ à classer (livré : $scriptsLivres de creer_livraison.ps1 ; sinon : NonLivres de ce test) : " + string.Join(", ", nonClasses));
    }

    [Fact]
    public void Les_scripts_livres_n_appellent_aucun_script_non_livre()
    {
        var nomsNonLivres = NonLivres.Where(f => f.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)).Select(f => Path.GetFileName(f)).ToList();
        var ecarts = new List<string>();
        foreach (var s in Livres())
        {
            // Lignes d'instructions seulement : l'aide et les commentaires peuvent citer un script du PC des sources
            var instructions = File.ReadAllLines(SourceDepot(s))
                .Where(l => Regex.IsMatch(l, @"\$PSScriptRoot|^\s*[.&]\s"));
            ecarts.AddRange(from l in instructions from n in nomsNonLivres where l.Contains(n, StringComparison.OrdinalIgnoreCase) select $"{s} appelle {n}");
        }
        Assert.True(ecarts.Count == 0, string.Join("\n", ecarts));
    }

    [Fact]
    public void Le_nettoyage_retire_les_commentaires_des_scripts_livres_sans_changer_leurs_instructions()
    {
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!OperatingSystem.IsWindows() || !File.Exists(powershell)) return;

        var copie = Path.Combine(Path.GetTempPath(), $"pharma_scripts_livres_{Guid.NewGuid():N}");
        try
        {
            var livres = Livres();
            foreach (var s in livres)
            {
                var cible = Path.Combine(copie, "scripts", s);
                Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
                File.Copy(SourceDepot(s), cible);
            }

            // Le script contrôle lui-même : analyse sans erreur, instructions identiques avant et après, second nettoyage sans effet
            var (code, sortie) = Lancer(powershell, Path.Combine(DossierScripts, "mep", "nettoyer_livraison.ps1"), $"-Dossier \"{copie}\"");
            Assert.True(code == 0, sortie);
            Assert.Contains($"Scripts PowerShell sans commentaires : {livres.Count}", sortie);

            foreach (var s in livres)
            {
                var avant = File.ReadAllBytes(SourceDepot(s));
                var apres = File.ReadAllBytes(Path.Combine(copie, "scripts", s));
                Assert.True(apres.Length <= avant.Length, $"{s} a grossi au nettoyage.");
                Assert.True(Signature(avant) == Signature(apres), $"{s} : signature UTF-8 perdue ou ajoutée (Windows PowerShell 5.1 lit alors mal les accents).");
                var texteAvant = File.ReadAllText(SourceDepot(s));
                var texteApres = File.ReadAllText(Path.Combine(copie, "scripts", s));
                if (texteAvant.Contains(".SYNOPSIS", StringComparison.Ordinal)) Assert.Contains(".SYNOPSIS", texteApres, StringComparison.Ordinal);
                if (Regex.IsMatch(texteAvant, @"(?mi)^#Requires\b")) Assert.Matches(@"(?mi)^#Requires\b", texteApres);
                // Hors du bloc d'aide, plus aucune ligne qui ne soit qu'un commentaire
                var horsAide = Regex.Replace(texteApres, @"<#.*?#>", "", RegexOptions.Singleline);
                Assert.DoesNotMatch(@"(?mi)^[ \t]*#(?!Requires\b)", horsAide);
            }
        }
        finally
        {
            try { Directory.Delete(copie, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Nom de l'assembly publié : balise AssemblyName du projet (Tracodex.Api, Tracodex, Tracodex.Editeur), sinon le nom du projet.</summary>
    private static string NomAssembly(string projet)
    {
        var csproj = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", projet, projet + ".csproj"));
        return Regex.Match(csproj, @"<AssemblyName>(?<n>[^<]+)</AssemblyName>") is { Success: true } m ? m.Groups["n"].Value.Trim() : projet;
    }

    /// <summary>Projet et tous les projets qu'il référence, de proche en proche (noms des assemblys publiés avec lui).</summary>
    private static HashSet<string> Fermeture(string projet)
    {
        var vus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var aVoir = new Queue<string>([projet]);
        while (aVoir.Count > 0)
        {
            var p = aVoir.Dequeue();
            if (!vus.Add(p)) continue;
            var csproj = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", p, p + ".csproj"));
            foreach (Match m in Regex.Matches(csproj, @"<ProjectReference\s+Include=""[^""]*\\(?<nom>[^\\""]+)\.csproj"""))
                aVoir.Enqueue(m.Groups["nom"].Value);
        }
        return vus;
    }

    /// <summary>
    /// Lot P2 : tout assembly maison publié avec l'API ou le poste est dans la liste obfusquée de creer_livraison.ps1 (un projet ajouté
    /// partirait sinon en clair ; le script le refuse aussi à la fabrication), et l'outil est toujours appelé avec -licensed (jamais un
    /// fichier de la version d'essai, qui cesse de fonctionner après 14 jours).
    /// </summary>
    [Fact]
    public void La_livraison_obfusque_tous_nos_assemblys_avec_l_outil_en_version_complete()
    {
        var texte = File.ReadAllText(Path.Combine(DossierScripts, "mep", "obfusquer_livraison.ps1"));
        var liste = Regex.Match(texte, @"\$assemblysObfusques = @\((?<corps>[^)]*)\)");
        Assert.True(liste.Success, "Liste $assemblysObfusques introuvable dans obfusquer_livraison.ps1.");
        // La livraison d'officine et le paquet d'essai passent tous deux par ce script, sauf demande explicite (-SansObfuscation)
        foreach (var fabrication in new[] { Path.Combine("mep", "creer_livraison.ps1"), "creer_paquet_essai.ps1" })
        {
            var f = File.ReadAllText(Path.Combine(DossierScripts, fabrication));
            Assert.Contains("obfusquer_livraison.ps1", f);
            Assert.Contains("-ChercherOutil", f);
            Assert.Contains("$SansObfuscation", f);
        }
        var obfusques = Regex.Matches(liste.Groups["corps"].Value, "\"(?<f>[^\"]+)\"").Select(m => m.Groups["f"].Value).Order(StringComparer.Ordinal).ToList();

        var attendus = Fermeture("Pharma.Api").Select(p => $@"Api\{NomAssembly(p)}.dll")
            .Concat(Fermeture("Pharma.Desktop").Select(p => $@"Poste\{NomAssembly(p)}.dll")).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(attendus, obfusques);

        Assert.Matches(@"&\s*\$Obfuscateur\s+-licensed\b", texte);
        Assert.Contains("-obfuscate_public_types 0", texte);   // le public garde son nom : JSON échangé, composants d'écran
        Assert.Contains("-exclude_properties 1", texte);       // aucune propriété renommée : JSON des types non publics
        Assert.Contains("-mapping_file 1", texte);             // correspondances archivées hors livraison, pour décoder une trace
    }

    [Fact]
    public void Le_nettoyage_refuse_les_fichiers_de_l_outil_d_obfuscation_dans_une_livraison()
    {
        var texte = File.ReadAllText(Path.Combine(DossierScripts, "mep", "nettoyer_livraison.ps1"));
        foreach (var extension in new[] { ".nrmap", ".license", ".v3lic" }) Assert.Contains($"\"{extension}\"", texte);
    }

    /// <summary>
    /// Constat de revue du 2026-11-28 : une erreur de dossier ne doit jamais vider ni réécrire les sources. La garde commune refuse le dépôt,
    /// ses sous-dossiers et tout dossier qui le contient ; un dossier existant n'est vidé que s'il est une livraison déjà fabriquée.
    /// </summary>
    [Fact]
    public void Les_scripts_de_fabrication_refusent_tout_dossier_du_depot()
    {
        foreach (var fabrication in new[] { Path.Combine("mep", "creer_livraison.ps1"), Path.Combine("mep", "nettoyer_livraison.ps1"), "creer_paquet_essai.ps1" })
        {
            var f = File.ReadAllText(Path.Combine(DossierScripts, fabrication));
            Assert.Contains("garde_livraison.ps1", f);
            // La garde passe avant toute suppression
            var garde = f.IndexOf("= Assert-DossierHorsDepot", StringComparison.Ordinal);
            Assert.True(garde > 0, fabrication);
            var suppression = f.IndexOf("Remove-Item", StringComparison.Ordinal);
            Assert.True(suppression < 0 || garde < suppression, fabrication);
        }
        foreach (var fabrication in new[] { Path.Combine("mep", "creer_livraison.ps1"), "creer_paquet_essai.ps1" })
            Assert.Contains("Assert-DossierLivraison $Sortie", File.ReadAllText(Path.Combine(DossierScripts, fabrication)));

        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!OperatingSystem.IsWindows() || !File.Exists(powershell)) return;
        var racine = BaseJetableM4.RacineDepot();
        var horsDepot = Path.Combine(Path.GetTempPath(), $"pharma_garde_{Guid.NewGuid():N}");
        var essai = Path.Combine(horsDepot, "essai.ps1");
        Directory.CreateDirectory(Path.Combine(horsDepot, "autre"));
        try
        {
            File.WriteAllText(Path.Combine(horsDepot, "autre", "fichier.txt"), "x");
            string[] cas =
            [
                $"Assert-DossierHorsDepot '{racine}' '{racine}'",                                             // le dépôt
                $"Assert-DossierHorsDepot '{Path.Combine(racine, "scripts")}' '{racine}'",                    // un de ses dossiers
                $"Assert-DossierHorsDepot '{Path.Combine(racine, "src", "Pharma.Api")}' '{racine}'",
                $"Assert-DossierHorsDepot '{Path.Combine(racine, "dossier-absent", "livraison")}' '{racine}'", // dossier à créer dans le dépôt
                $"Assert-DossierHorsDepot '{Path.GetDirectoryName(racine)}' '{racine}'",                      // un dossier qui contient le dépôt
                $"Assert-DossierHorsDepot '{Path.Combine(horsDepot, "livraison")}' '{racine}'",               // hors dépôt : accepté
                $"Assert-DossierLivraison '{Path.Combine(horsDepot, "autre")}'",                              // non vide, pas une livraison
                $"Assert-DossierLivraison '{Path.Combine(horsDepot, "absent")}'",                             // absent : accepté
            ];
            var lignes = new List<string> { $". '{Path.Combine(DossierScripts, "mep", "garde_livraison.ps1")}'" };
            lignes.AddRange(cas.Select(c => "try { " + c + " | Out-Null; 'accepte' } catch { 'refuse' }"));
            File.WriteAllLines(essai, lignes, new System.Text.UTF8Encoding(true));
            var (code, sortie) = Lancer(powershell, essai, "");
            Assert.True(code == 0, sortie);
            Assert.Equal(["refuse", "refuse", "refuse", "refuse", "refuse", "accepte", "refuse", "accepte"],
                sortie.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        finally
        {
            try { Directory.Delete(horsDepot, recursive: true); } catch (IOException) { }
        }
    }

    // ---- Décision du titulaire du 2026-11-29 : « scripts illisibles » (logique dans l'outil compilé et obfusqué) ----

    /// <summary>
    /// Scripts livrés qui gardent une logique PowerShell, avec la raison. Liste fermée : tout autre script livré n'est qu'une ligne d'appel de
    /// l'outil (Tracodex.Api.exe outil &lt;commande&gt;). Un script converti sort de cette liste ; ne jamais y en ajouter un sans décision du titulaire.
    /// Depuis la conversion de certificat_https.ps1 et des scripts de second-serveur\ (2026-11-29), il ne reste que la garde et le contrôle du manifeste.
    /// </summary>
    private static readonly Dictionary<string, string> RestentEnPowerShell = new(StringComparer.OrdinalIgnoreCase)
    {
        ["garde_script.ps1"] = "garde du manifeste signé : elle doit s'exécuter avant tout et ne peut dépendre de l'outil qu'elle protège",
        ["verifier_livraison.ps1"] = "contrôle du manifeste par la garde (testé avec la garde) ; seule la pose des droits (-Proteger) passe par l'outil",
    };

    private static readonly System.Text.RegularExpressions.Regex LigneAppel = new(
        @"^\. \(Join-Path \$PSScriptRoot '(?<garde>[^']+)'\); & \(Get-OutilTracodex\) @\(ConvertTo-ArgumentsOutil '(?<commande>[^']+)' \$PSBoundParameters \$PSScriptRoot\); exit \$LASTEXITCODE$");

    /// <summary>Instructions d'un script : tout sauf l'aide en bloc, les commentaires, les lignes vides, [CmdletBinding] et le bloc param(…).</summary>
    private static List<string> Instructions(string texte)
    {
        var sansAide = Regex.Replace(texte, @"<#.*?#>", "", RegexOptions.Singleline);
        var sansParam = Regex.Replace(sansAide, @"(?s)(\[CmdletBinding[^\]]*\]\s*)?\bparam\s*\(.*?\n\)", "");
        return sansParam.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
    }

    private static Dictionary<string, string> CommandesDeLOutil()
    {
        var dossier = Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Outils");
        var commandes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(dossier, "*.cs", SearchOption.TopDirectoryOnly))
        {
            var texte = File.ReadAllText(f);
            foreach (var classe in Regex.Matches(texte, @"public sealed class (?<c>\w+)[^\n]*: CommandeOutil.*?(?=\npublic |\ninternal |\z)", RegexOptions.Singleline).Cast<Match>())
            {
                var nom = Regex.Match(classe.Value, "override string Nom => \"(?<n>[^\"]+)\"").Groups["n"].Value;
                var script = Regex.Match(classe.Value, "override string ScriptLivre => \"(?<s>[^\"]+)\"") is { Success: true } m ? m.Groups["s"].Value : nom + ".ps1";
                commandes[nom] = script;
            }
        }
        return commandes;
    }

    [Fact]
    public void Chaque_script_livre_est_une_simple_ligne_d_appel_de_l_outil_sauf_ceux_de_la_liste_fermee()
    {
        var ecarts = new List<string>();
        foreach (var s in Livres())
        {
            if (RestentEnPowerShell.ContainsKey(s)) continue;
            var instructions = Instructions(File.ReadAllText(SourceDepot(s)));
            if (instructions.Count != 1 || !LigneAppel.IsMatch(instructions[0])) { ecarts.Add($"{s} : plus qu'une ligne d'appel ({instructions.Count} instruction(s))"); continue; }
            var m = LigneAppel.Match(instructions[0]);
            var profondeur = s.Count(c => c == '\\');
            // Scripts rangés avec l'init (database\init\officine) : la garde est trois niveaux plus haut, creer_livraison.ps1 réécrit le chemin à la livraison
            var attendu = LivresDepuisInit.Contains(s, StringComparer.OrdinalIgnoreCase) ? @"..\..\..\scripts\garde_script.ps1"
                : profondeur == 0 ? "garde_script.ps1" : @"..\garde_script.ps1";
            Assert.Equal(attendu, m.Groups["garde"].Value);
        }
        Assert.True(ecarts.Count == 0, "Scripts livrés qui portent encore de la logique (à convertir dans Pharma.Outils, ou à justifier dans RestentEnPowerShell) :\n" + string.Join("\n", ecarts));
        // La liste fermée ne contient que des scripts livrés (un script retiré de la livraison sort de la liste)
        Assert.Empty(RestentEnPowerShell.Keys.Except(Livres(), StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Chaque_commande_de_l_outil_a_son_script_livre_et_inversement()
    {
        var commandes = CommandesDeLOutil();
        Assert.NotEmpty(commandes);
        var livres = Livres().Select(l => l.Replace('/', '\\')).ToList();
        // Chaque commande est appelée par un script livré existant
        foreach (var (nom, script) in commandes)
        {
            var chemin = livres.FirstOrDefault(l => Path.GetFileName(l).Equals(script, StringComparison.OrdinalIgnoreCase));
            Assert.True(chemin is not null, $"Commande « {nom} » : script livré {script} introuvable dans $scriptsLivres.");
            var texte = File.ReadAllText(SourceDepot(chemin));
            Assert.True(texte.Contains($"'{nom}'", StringComparison.Ordinal), $"Le script {script} n'appelle pas la commande « {nom} ».");
        }
        // Chaque script converti appelle une commande qui existe
        foreach (var s in livres.Where(l => !RestentEnPowerShell.ContainsKey(l)))
        {
            var m = LigneAppel.Match(Instructions(File.ReadAllText(SourceDepot(s))).FirstOrDefault() ?? "");
            Assert.True(m.Success && commandes.ContainsKey(m.Groups["commande"].Value), $"{s} : commande de l'outil introuvable.");
        }
        // Le registre de l'outil porte toutes les commandes trouvées dans les sources
        var registre = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Outils", "VerifierLivraison.cs"));
        foreach (var classe in new[] { "CreerBaseOfficine", "MettreAJourBaseOfficine", "SauvegardePharmacie", "RestaurerPharmacie", "MigrerSecretsServeur", "PasserApiCompteService", "CreerDossierJournaux", "BasculerPcSecours", "PoserDroitsLivraison",
            "CertificatHttps", "PreparerPrincipal", "OuvrirPortBase", "InitialiserSecondServeur", "BasculerSecondServeur", "RemettreEnSecond",
            "VerifierSecondServeur", "PartagerGed", "CopierGed", "AutoriserLectureCopieGed", "OuvrirIntervention", "FermerIntervention", "VerifierAdministrateurs" })
            Assert.Contains($"new {classe}()", registre);
        Assert.Equal(commandes.Count, Pharma.Outils.ProgrammeOutil.Commandes.Count);
    }

    [Fact]
    public void Les_scripts_convertis_gardent_leur_aide_et_leurs_parametres_et_l_outil_les_connait()
    {
        foreach (var commande in Pharma.Outils.ProgrammeOutil.Commandes)
        {
            var script = Livres().First(l => Path.GetFileName(l).Equals(commande.ScriptLivre, StringComparison.OrdinalIgnoreCase));
            var texte = File.ReadAllText(SourceDepot(script));
            // Chaque paramètre déclaré par le script est accepté par la commande (sinon l'outil le refuserait à l'appel)
            var param = Regex.Match(texte, @"(?s)\bparam\s*\((?<corps>.*?)\n\)");
            foreach (Match p in Regex.Matches(param.Groups["corps"].Value, @"\[(?:string|int|switch|string\[\])\]\s*\$(?<nom>\w+)"))
                if (commande.Nom != "droits_livraison")
                    Assert.True(commande.Parametres.Contains(p.Groups["nom"].Value, StringComparer.OrdinalIgnoreCase), $"{script} : paramètre -{p.Groups["nom"].Value} inconnu de la commande {commande.Nom}.");
            if (commande.Nom is not ("droits_livraison" or "sauvegarde_pharmacie")) Assert.Contains(".SYNOPSIS", texte);   // la sauvegarde de dépannage n'a qu'un en-tête de commentaires
        }
    }

    [Fact]
    public void L_outil_ne_lance_aucun_programme_par_une_chaine_de_commande_et_ne_met_aucun_secret_sur_la_ligne_de_commande()
    {
        var dossier = Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Outils");
        foreach (var f in Directory.GetFiles(dossier, "*.cs"))
        {
            var texte = File.ReadAllText(f);
            Assert.DoesNotContain("UseShellExecute = true", texte);
            Assert.DoesNotContain("cmd.exe", texte);
            Assert.DoesNotContain("powershell.exe", texte, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("-Command", texte);
            Assert.DoesNotMatch(@"ProcessStartInfo\([^,)]+,\s*[^)]", texte);   // jamais ProcessStartInfo(fichier, chaîne d'arguments)
            Assert.DoesNotMatch(@"(?<!\baction)\.Arguments =", texte);   // jamais ProcessStartInfo.Arguments (seule la ligne de la tâche planifiée, action.Arguments du Planificateur, est une chaîne : imposée par Windows, valeurs contrôlées)
            // Mot de passe : jamais dans une liste d'arguments (-W, --password, -p <mdp>), seulement par l'environnement du processus enfant
            Assert.DoesNotMatch(@"""--password|""-W""|PGPASSWORD=", texte);
        }
        Assert.Contains("info.ArgumentList.Add(a)", File.ReadAllText(Path.Combine(dossier, "Processus.cs")));
        Assert.Contains("[\"PGPASSWORD\"] = mdp", File.ReadAllText(Path.Combine(dossier, "Postgres.cs")));
    }

    private static bool Signature(byte[] octets) => octets.Length >= 3 && octets[0] == 0xEF && octets[1] == 0xBB && octets[2] == 0xBF;

    private static (int Code, string Sortie) Lancer(string powershell, string script, string arguments)
    {
        var info = new ProcessStartInfo(powershell, $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" {arguments}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        using var p = Process.Start(info)!;
        var erreur = p.StandardError.ReadToEndAsync();
        var sortie = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, sortie + erreur.GetAwaiter().GetResult());
    }
}
