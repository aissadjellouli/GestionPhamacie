using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Les scripts d'installation désignent les comptes et groupes intégrés de Windows par leur SID (« *S-1-5-32-544 »), jamais par leur nom
/// anglais : « Administrators », « SYSTEM », « Users » ou « Everyone » n'existent pas sur un Windows français, et icacls s'arrête
/// (installer_proxy_qarib.ps1, essai en machines virtuelles du 2026-12-18).
/// </summary>
public class ComptesWindowsParSidTests
{
    private static readonly Regex NomAnglais = new(@"['""](Administrators|SYSTEM|Users|Everyone|Authenticated Users)(:\(|['""])", RegexOptions.Compiled);

    [Fact]
    public void Les_droits_icacls_des_scripts_d_installation_utilisent_des_SID()
    {
        var racine = ScriptsRejouablesTests.RacineDepot();
        var fautes = new List<string>();
        foreach (var dossier in new[] { "scripts", "deploy", "database" })
        {
            var chemin = Path.Combine(racine, dossier);
            if (!Directory.Exists(chemin)) continue;
            foreach (var f in Directory.EnumerateFiles(chemin, "*.ps1", SearchOption.AllDirectories))
            {
                var lignes = File.ReadAllLines(f);
                for (var i = 0; i < lignes.Length; i++)
                    if (lignes[i].Contains("icacls", StringComparison.OrdinalIgnoreCase) && NomAnglais.IsMatch(lignes[i]))
                        fautes.Add($"{Path.GetRelativePath(racine, f)}:{i + 1}");
            }
        }
        Assert.True(fautes.Count == 0, "Nom de compte anglais dans un icacls (utiliser le SID) : " + string.Join(", ", fautes));
    }

    /// <summary>
    /// Sous Windows PowerShell 5.1, <c>Get-Acl -LiteralPath HKLM:\…\Services\&lt;service&gt;</c> répond « n'existe pas » pour une clé présente
    /// (installer_central_services.ps1, essai du 2026-12-18) : les droits d'une clé de registre passent par l'API .NET
    /// (<c>[Microsoft.Win32.Registry]::LocalMachine.OpenSubKey(…).GetAccessControl()</c>).
    /// </summary>
    [Fact]
    public void Les_droits_d_une_cle_de_registre_ne_passent_pas_par_Get_Acl()
    {
        var racine = ScriptsRejouablesTests.RacineDepot();
        var acl = new Regex(@"\b(Get|Set)-Acl\b[^\r\n]*(HKLM:|\$cle)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        var fautes = new List<string>();
        foreach (var dossier in new[] { "scripts", "deploy", "database" })
        {
            var chemin = Path.Combine(racine, dossier);
            if (!Directory.Exists(chemin)) continue;
            foreach (var f in Directory.EnumerateFiles(chemin, "*.ps1", SearchOption.AllDirectories))
            {
                var lignes = File.ReadAllLines(f);
                for (var i = 0; i < lignes.Length; i++)
                    if (acl.IsMatch(lignes[i])) fautes.Add($"{Path.GetRelativePath(racine, f)}:{i + 1}");
            }
        }
        Assert.True(fautes.Count == 0, "Get-Acl ou Set-Acl sur une clé de registre (utiliser l'API .NET) : " + string.Join(", ", fautes));
    }
}
