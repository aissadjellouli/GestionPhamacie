using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>Revue n° 48 : fichiers de secrets créés directement avec leurs droits restreints (aucune base).</summary>
public sealed class FichiersProtegesTests : IDisposable
{
    private readonly string _dossier = Path.Combine(Path.GetTempPath(), "pharma_proteges_" + Guid.NewGuid().ToString("N"));

    public FichiersProtegesTests() => Directory.CreateDirectory(_dossier);

    public void Dispose() => Directory.Delete(_dossier, true);

    [Fact]
    public void Un_partiel_deja_present_est_remplace_jamais_reutilise()
    {
        var f = Path.Combine(_dossier, "secrets.dat.partiel");
        File.WriteAllText(f, "deposé avant");
        FichiersProteges.CreerProtege(f, [1, 2, 3]);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(f));
        if (OperatingSystem.IsWindows())
        {
            var droits = new FileInfo(f).GetAccessControl();
            Assert.True(droits.AreAccessRulesProtected);   // rien d'hérité du dossier
            Assert.Equal(System.Security.Principal.WindowsIdentity.GetCurrent().User,
                droits.GetOwner(typeof(System.Security.Principal.SecurityIdentifier)));
        }
    }

    [Fact]
    public void Compte_lecteur_inconnu_aucun_partiel_ne_reste()
    {
        if (!OperatingSystem.IsWindows()) return;
        var f = Path.Combine(_dossier, "secrets.dat.partiel");
        Assert.Throws<InvalidOperationException>(() => FichiersProteges.CreerProtege(f, [1], ["PC-INCONNU\\compte-qui-n-existe-pas-" + Guid.NewGuid().ToString("N")[..8]]));
        Assert.False(File.Exists(f));
    }
}
