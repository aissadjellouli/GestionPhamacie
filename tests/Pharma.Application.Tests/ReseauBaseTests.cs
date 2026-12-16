using Pharma.Application.SecuriteBase;
using Pharma.Outils;

namespace Pharma.Application.Tests;

/// <summary>
/// preparer-principal (2026-12-16) : listen_addresses limité à ce PC et à l'adresse du serveur, règles trop larges de pg_hba.conf repérées
/// avec la même règle que le contrôle de l'API au démarrage.
/// </summary>
public class ReseauBaseTests
{
    [Theory]
    [InlineData("localhost", true)]
    [InlineData("localhost,192.168.1.20", true)]
    [InlineData("127.0.0.1, ::1, 192.168.1.20", true)]
    [InlineData("*", false)]
    [InlineData("localhost,192.168.1.30", false)]
    [InlineData("", false)]
    public void Ecoute_limitee_a_ce_pc_et_a_l_adresse_du_serveur(string ecoute, bool attendu) =>
        Assert.Equal(attendu, ReseauBase.EcouteLimitee(ecoute, "192.168.1.20"));

    [Fact]
    public void Ligne_de_pg_hba_file_rules_lue()
    {
        Assert.Equal(new ReseauBase.RegleHba(92, "host", "0.0.0.0", "0.0.0.0", "scram-sha-256"),
            ReseauBase.LireRegle("92|host|0.0.0.0|0.0.0.0|scram-sha-256"));
        Assert.Equal(new ReseauBase.RegleHba(3, "local", null, null, "trust"), ReseauBase.LireRegle("3|local|||trust"));
        Assert.Null(ReseauBase.LireRegle("illisible"));
        Assert.Equal(@"C:\Program Files\PostgreSQL\18\data\pg_hba.conf",
            ReseauBase.LireRegle(@"92|host|0.0.0.0|0.0.0.0|scram-sha-256|C:\Program Files\PostgreSQL\18\data\pg_hba.conf")!.Fichier);
        Assert.Null(ReseauBase.LireRegle("92|host|0.0.0.0|0.0.0.0|scram-sha-256|")!.Fichier);
    }

    [Theory]
    [InlineData(@"C:\Program Files\PostgreSQL\18\data\pg_hba.conf", true)]
    [InlineData("c:/program files/postgresql/18/data/PG_HBA.CONF", true)]
    [InlineData(@"C:\Program Files\PostgreSQL\18\data\conf.d\reseau.conf", false)]   // fichier inclus : jamais modifié
    [InlineData("", false)]
    public void Seules_les_regles_du_fichier_principal_sont_modifiees(string fichier, bool attendu)
    {
        // Revue du 2026-12-16 : le n° de ligne d'une règle incluse n'est pas celui du fichier principal
        var r = ReseauBase.LireRegle($"95|host|0.0.0.0|0.0.0.0|scram-sha-256|{fichier}")!;
        Assert.Equal(attendu, ReseauBase.DansFichier(r, @"C:\Program Files\PostgreSQL\18\data\pg_hba.conf"));
    }

    [Theory]
    [InlineData("host", "0.0.0.0", "0.0.0.0", "scram-sha-256")]
    [InlineData("host", "192.168.1.0", "255.255.255.0", "scram-sha-256")]
    [InlineData("hostssl", "all", null, "md5")]
    [InlineData("host", "samenet", null, "md5")]
    [InlineData("host", ".pharmacie.local", null, "md5")]
    [InlineData("host", "192.168.1.21", "255.255.255.255", "scram-sha-256")]
    [InlineData("host", "127.0.0.1", "255.255.255.255", "scram-sha-256")]
    [InlineData("host", "127.0.0.0", "255.0.0.0", "scram-sha-256")]
    [InlineData("host", "0.0.0.0", "0.0.0.0", "reject")]
    [InlineData("local", null, null, "scram-sha-256")]
    public void Meme_regle_que_le_controle_de_l_api(string type, string? adresse, string? masque, string methode) =>
        Assert.Equal(ExpositionBase.EstLarge(new RegleAccesBase(type, adresse, masque, methode)),
            ReseauBase.EstLarge(new ReseauBase.RegleHba(1, type, adresse, masque, methode)));
}
