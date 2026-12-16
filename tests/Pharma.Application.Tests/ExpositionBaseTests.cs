using Pharma.Application.SecuriteBase;

namespace Pharma.Application.Tests;

/// <summary>Contrôle au démarrage : base PostgreSQL ouverte au réseau (listen_addresses, pg_hba.conf).</summary>
public class ExpositionBaseTests
{
    private static RegleAccesBase Hote(string adresse, string? masque) => new("host", adresse, masque);

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("localhost, ::1")]
    public void Ecoute_locale_seulement_rien_a_signaler(string ecoute) =>
        Assert.Null(ExpositionBase.Avertissement(new(ecoute, [Hote("0.0.0.0", "0.0.0.0")])));

    [Fact]
    public void Lecture_impossible_rien_a_signaler() =>
        Assert.Null(ExpositionBase.Avertissement(new(null, null)));

    [Fact]
    public void Regle_ouverte_a_toute_adresse_signalee()
    {
        var message = ExpositionBase.Avertissement(new("*", [Hote("127.0.0.1", "255.255.255.255"), Hote("0.0.0.0", "0.0.0.0")]));
        Assert.NotNull(message);
        Assert.Contains("host 0.0.0.0/0", message);
    }

    [Fact]
    public void Second_serveur_en_32_et_boucle_locale_acceptes() =>
        Assert.Null(ExpositionBase.Avertissement(new("localhost,192.168.1.10",
        [
            new RegleAccesBase("local", null, null),
            Hote("127.0.0.1", "255.255.255.255"),
            Hote("::1", "ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff"),
            new RegleAccesBase("hostssl", "192.168.1.20", "255.255.255.255"),
            new RegleAccesBase("host", "samehost", null),
        ])));

    [Theory]
    [InlineData("all", null)]
    [InlineData("samenet", null)]
    [InlineData("192.168.1.0", "255.255.255.0")]
    [InlineData("::", "::")]
    [InlineData(".pharmacie.local", null)]
    [InlineData("127.0.0.1", "0.0.0.0")]
    [InlineData("127.0.0.1", "254.0.0.0")]
    [InlineData("::1", "::")]
    [InlineData("::1", "ffff:ffff:ffff:ffff:ffff:ffff:ffff:fffe")]
    public void Regles_larges(string adresse, string? masque) =>
        Assert.True(ExpositionBase.EstLarge(Hote(adresse, masque)));

    [Theory]
    [InlineData("127.0.0.1", "255.0.0.0")]
    [InlineData("127.0.0.1", "255.255.255.0")]
    [InlineData("192.168.1.20", "255.255.255.255")]
    [InlineData("serveur2", null)]
    public void Regles_etroites(string adresse, string? masque) =>
        Assert.False(ExpositionBase.EstLarge(Hote(adresse, masque)));

    [Theory]
    [InlineData("0.0.0.0", "0.0.0.0")]
    [InlineData("all", null)]
    [InlineData(".pharmacie.local", null)]
    public void Regle_reject_jamais_large(string adresse, string? masque) =>
        Assert.False(ExpositionBase.EstLarge(new RegleAccesBase("host", adresse, masque, "reject")));

    [Fact]
    public void Second_serveur_puis_reject_du_reste_rien_a_signaler() =>
        Assert.Null(ExpositionBase.Avertissement(new("*",
        [
            new RegleAccesBase("host", "127.0.0.1", "255.255.255.255", "scram-sha-256"),
            new RegleAccesBase("host", "192.168.1.20", "255.255.255.255", "scram-sha-256"),
            new RegleAccesBase("host", "0.0.0.0", "0.0.0.0", "reject"),
            new RegleAccesBase("host", "::", "::", "REJECT"),
        ])));

    [Fact]
    public void Regle_ouverte_par_mot_de_passe_signalee_malgre_un_reject_ailleurs()
    {
        var message = ExpositionBase.Avertissement(new("*",
        [
            new RegleAccesBase("host", "192.168.1.0", "255.255.255.0", "md5"),
            new RegleAccesBase("host", "0.0.0.0", "0.0.0.0", "reject"),
        ]));
        Assert.NotNull(message);
        Assert.Contains("host 192.168.1.0/24", message);
        Assert.DoesNotContain("0.0.0.0/0", message);
    }

    [Fact]
    public void Suffixe_de_domaine_signale()
    {
        var message = ExpositionBase.Avertissement(new("*", [new RegleAccesBase("host", ".pharmacie.local", null, "md5")]));
        Assert.NotNull(message);
        Assert.Contains("host .pharmacie.local", message);
    }

    [Fact]
    public void Regle_locale_jamais_large() =>
        Assert.False(ExpositionBase.EstLarge(new RegleAccesBase("local", "all", null)));

    [Fact]
    public void Ecoute_partout_et_regles_illisibles_signalee() =>
        Assert.NotNull(ExpositionBase.Avertissement(new("*", null)));

    [Fact]
    public void Ecoute_sur_une_adresse_precise_et_regles_illisibles_signalee()
    {
        // Revue du 2026-12-16 : une adresse précise et une règle 0.0.0.0/0 illisible ouvriraient la base sans alerte
        var a = ExpositionBase.Avertissement(new("localhost,192.168.1.10", null));
        Assert.NotNull(a);
        Assert.Contains("vérifiez pg_hba.conf et le pare-feu", a);
    }
}
