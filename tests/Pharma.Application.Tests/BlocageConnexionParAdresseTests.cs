using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

/// <summary>
/// Revue de sécurité F3 : cinq mots de passe faux envoyés par n'importe qui ne doivent pas verrouiller le titulaire sur son propre poste.
/// Le blocage est propre à la paire « identifiant + adresse du client » ; le blocage est toujours inscrit au journal (alerte du titulaire).
/// </summary>
public class BlocageConnexionParAdresseTests
{
    private static (SeConnecter Cas, JournalEspion Journal, EssaisConnexion Essais) Monter()
    {
        var comptes = new ComptesEnMemoire(new Utilisateur { Id = 1, Identifiant = "titulaire", NomComplet = "Titulaire", MotDePasseHash = "hash:secret" });
        var journal = new JournalEspion();
        var essais = new EssaisConnexion();
        return (new SeConnecter(comptes, new VerificateurFactice(), new JetonsFactices(), essais, new HorlogeFixe(new DateOnly(2026, 11, 29)), journal), journal, essais);
    }

    [Fact]
    public async Task Un_attaquant_qui_se_trompe_cinq_fois_ne_bloque_pas_le_titulaire_depuis_son_adresse()
    {
        var (cas, journal, _) = Monter();
        for (var i = 1; i < EssaisConnexion.EssaisMax; i++)
            Assert.Null(await cas.ExecuterAsync("titulaire", "faux", adresse: "203.0.113.9"));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync("titulaire", "faux", adresse: "203.0.113.9"));
        // L'alerte du titulaire est conservée : le blocage est inscrit au journal
        Assert.Contains("connexion_bloquee", journal.Actions);
        // L'attaquant reste bloqué, même avec le bon mot de passe
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync("titulaire", "secret", adresse: "203.0.113.9"));
        // Le titulaire, depuis son poste, se connecte
        Assert.NotNull(await cas.ExecuterAsync("titulaire", "secret", adresse: "192.168.1.20"));
    }

    [Fact]
    public async Task Le_succes_d_une_adresse_ne_remet_pas_a_zero_le_compteur_d_une_autre()
    {
        var (cas, _, essais) = Monter();
        for (var i = 1; i < EssaisConnexion.EssaisMax; i++)
            Assert.Null(await cas.ExecuterAsync("titulaire", "faux", adresse: "203.0.113.9"));
        Assert.NotNull(await cas.ExecuterAsync("titulaire", "secret", adresse: "192.168.1.20"));
        Assert.Equal(1, essais.Nombre);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync("titulaire", "faux", adresse: "203.0.113.9"));
    }

    [Fact]
    public async Task Sans_adresse_le_blocage_reste_par_identifiant()
    {
        var (cas, _, _) = Monter();
        for (var i = 1; i < EssaisConnexion.EssaisMax; i++) Assert.Null(await cas.ExecuterAsync("titulaire", "faux"));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync("titulaire", "faux"));
    }

    [Fact]
    public void La_partition_est_identifiant_et_adresse_ou_identifiant_seul()
    {
        Assert.Equal("titulaire|10.0.0.1", EssaisConnexion.Partition("titulaire", " 10.0.0.1 "));
        Assert.Equal("titulaire", EssaisConnexion.Partition("titulaire", null));
        Assert.Equal("titulaire", EssaisConnexion.Partition("titulaire", "  "));
    }
}
