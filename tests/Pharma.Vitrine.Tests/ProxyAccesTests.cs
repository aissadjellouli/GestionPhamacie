using System.Text.RegularExpressions;

namespace Pharma.Vitrine.Tests;

/// <summary>
/// Proxy inverse de référence devant la vitrine et le service patient (deploy/qarib/Caddyfile) : les secrets portés par des
/// en-têtes ne vont jamais au journal d'accès, et les morceaux de la photo d'une demande d'adhésion passent la limite de corps.
/// </summary>
public class ProxyAccesTests
{
    private static string Caddyfile()
    {
        var racine = Directory.GetParent(ApplicationWeb.Racine())!.Parent!.Parent!.FullName;
        return File.ReadAllText(Path.Combine(racine, "deploy", "qarib", "Caddyfile"));
    }

    [Theory]
    [InlineData("Cookie")]
    [InlineData("Authorization")]
    [InlineData("X-Depot")]
    public void Journal_d_acces_sans_l_en_tete(string enTete)
    {
        Assert.Matches(new Regex(@"^\s*request>headers>" + Regex.Escape(enTete) + @" delete\s*$", RegexOptions.Multiline), Caddyfile());
    }

    [Fact]
    public void Morceau_de_photo_de_demande_sous_la_limite_du_service_patient()
    {
        // Patient:Demandes:TailleMorceauMaxOctets est borné à 1 Mio (OptionsPatient) ; la limite de corps de /api/patient/* doit le laisser passer.
        var bloc = Regex.Match(Caddyfile(), @"handle /api/patient/\* \{.*?max_size (\d+)MB", RegexOptions.Singleline);
        Assert.True(bloc.Success, "limite de corps de /api/patient/* introuvable");
        Assert.True(int.Parse(bloc.Groups[1].Value) * 1_000_000 >= 1024 * 1024 + 64 * 1024, "limite de corps trop basse pour un morceau de 1 Mio");
    }
}
