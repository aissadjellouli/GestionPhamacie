using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;
using Pharma.Patient;
using Pharma.Patient.Api;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Securite;

namespace Pharma.Patient.Tests;

/// <summary>Saisies : téléphone, prénom, langue.</summary>
public class SaisiesTests
{
    [Theory]
    [InlineData("0551234567", "+213551234567")]
    [InlineData("05 51 23 45 67", "+213551234567")]
    [InlineData("05-51-23-45-67", "+213551234567")]
    [InlineData("+213 551 23 45 67", "+213551234567")]
    [InlineData("00213551234567", "+213551234567")]
    [InlineData("0661234567", "+213661234567")]
    [InlineData("0771234567", "+213771234567")]
    [InlineData("٠٥٥١٢٣٤٥٦٧", "+213551234567")]   // chiffres arabes
    [InlineData("  0551234567  ", "+213551234567")]
    public void Telephone_valide_est_normalise_en_E164(string saisie, string attendu)
    {
        Assert.True(Saisies.TryNormaliserTelephone(saisie, out var e164));
        Assert.Equal(attendu, e164);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0211234567")]            // fixe
    [InlineData("051234567")]             // trop court
    [InlineData("05512345678")]           // trop long
    [InlineData("+33612345678")]          // autre pays
    [InlineData("551234567")]             // sans 0 ni indicatif
    [InlineData("055123456a")]            // lettre
    [InlineData("0551234567; DROP TABLE compte")]
    [InlineData("+2130551234567")]        // zéro en trop après l'indicatif
    [InlineData("0000551234567")]
    public void Telephone_invalide_est_refuse(string? saisie) => Assert.False(Saisies.TryNormaliserTelephone(saisie, out _));

    [Fact]
    public void Telephone_trop_long_est_refuse_sans_erreur() => Assert.False(Saisies.TryNormaliserTelephone(new string('0', 500), out _));

    [Fact]
    public void Quatre_derniers_chiffres() => Assert.Equal("4567", Saisies.QuatreDerniers("+213551234567"));

    [Theory]
    [InlineData("Fatima", "Fatima")]
    [InlineData("  Jean   Pierre ", "Jean Pierre")]
    [InlineData("Aïcha", "Aïcha")]
    [InlineData("فاطمة", "فاطمة")]
    [InlineData("Mohamed-Amine", "Mohamed-Amine")]
    [InlineData("O'Brien", "O'Brien")]
    public void Prenom_valide(string saisie, string attendu)
    {
        Assert.True(Saisies.TryNormaliserPrenom(saisie, out var p));
        Assert.Equal(attendu, p);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0551234567")]
    [InlineData("Fatima2")]
    [InlineData("<script>")]
    [InlineData("-Fatima")]
    [InlineData("Fatima\nZohra")]
    public void Prenom_invalide(string? saisie) => Assert.False(Saisies.TryNormaliserPrenom(saisie, out _));

    [Fact]
    public void Prenom_de_41_caracteres_est_refuse() => Assert.False(Saisies.TryNormaliserPrenom(new string('a', 41), out _));

    [Fact]
    public void Prenom_de_40_caracteres_est_accepte() => Assert.True(Saisies.TryNormaliserPrenom(new string('a', 40), out _));

    [Theory]
    [InlineData("fr", true)]
    [InlineData("ar", true)]
    [InlineData("en", true)]
    [InlineData("de", false)]
    [InlineData(null, false)]
    public void Langues(string? langue, bool attendu) => Assert.Equal(attendu, Saisies.LangueConnue(langue));
}

/// <summary>Chiffrement du téléphone, empreintes et jetons.</summary>
public class CoffreClesTests
{
    private static CoffreCles Coffre() => CoffreCles.Depuis(CoffreCles.NouvelleCle(), CoffreCles.NouvelleCle());

    [Fact]
    public void Chiffrer_puis_dechiffrer_rend_le_numero_et_ne_contient_pas_le_clair()
    {
        var c = Coffre();
        var id = Guid.NewGuid();
        var chiffre = c.Chiffrer("+213551234567", id);
        Assert.Equal("+213551234567", c.Dechiffrer(chiffre, id));
        Assert.DoesNotContain("551234567", System.Text.Encoding.UTF8.GetString(chiffre));
        Assert.InRange(chiffre.Length, 30, 200);   // limites de la colonne telephone_chiffre
    }

    [Fact]
    public void Deux_chiffrements_du_meme_numero_different()
    {
        var c = Coffre();
        var id = Guid.NewGuid();
        Assert.NotEqual(c.Chiffrer("+213551234567", id), c.Chiffrer("+213551234567", id));
    }

    [Fact]
    public void Chiffre_lie_au_compte_ne_se_dechiffre_pas_pour_un_autre()
    {
        var c = Coffre();
        var chiffre = c.Chiffrer("+213551234567", Guid.NewGuid());
        Assert.ThrowsAny<CryptographicException>(() => c.Dechiffrer(chiffre, Guid.NewGuid()));
    }

    [Fact]
    public void Chiffre_modifie_est_refuse()
    {
        var c = Coffre();
        var id = Guid.NewGuid();
        var chiffre = c.Chiffrer("+213551234567", id);
        chiffre[^1] ^= 0x01;
        Assert.ThrowsAny<CryptographicException>(() => c.Dechiffrer(chiffre, id));
    }

    [Fact]
    public void Format_inconnu_ou_trop_court_est_refuse()
    {
        var c = Coffre();
        Assert.ThrowsAny<CryptographicException>(() => c.Dechiffrer([1, 2, 3], Guid.NewGuid()));
        var chiffre = c.Chiffrer("+213551234567", Guid.Empty);
        chiffre[0] = 9;
        Assert.ThrowsAny<CryptographicException>(() => c.Dechiffrer(chiffre, Guid.Empty));
    }

    [Fact]
    public void Autre_cle_ne_dechiffre_pas()
    {
        var id = Guid.NewGuid();
        var chiffre = Coffre().Chiffrer("+213551234567", id);
        Assert.ThrowsAny<CryptographicException>(() => Coffre().Dechiffrer(chiffre, id));
    }

    [Fact]
    public void Empreinte_est_stable_de_32_octets_et_depend_de_la_cle_et_du_numero()
    {
        var chiffrement = CoffreCles.NouvelleCle();
        var empreinte = CoffreCles.NouvelleCle();
        var a = CoffreCles.Depuis(chiffrement, empreinte);
        var b = CoffreCles.Depuis(chiffrement, empreinte);
        Assert.Equal(32, a.EmpreinteTelephone("+213551234567").Length);
        Assert.Equal(a.EmpreinteTelephone("+213551234567"), b.EmpreinteTelephone("+213551234567"));
        Assert.NotEqual(a.EmpreinteTelephone("+213551234567"), a.EmpreinteTelephone("+213551234568"));
        Assert.NotEqual(a.EmpreinteTelephone("+213551234567"), Coffre().EmpreinteTelephone("+213551234567"));
    }

    [Fact]
    public void Pseudonyme_de_32_hexadecimaux_stable_et_distinct_du_compte()
    {
        var c = Coffre();
        var id = Guid.NewGuid();
        var p = c.Pseudonyme(id);
        Assert.Matches("^[0-9a-f]{32}$", p);
        Assert.Equal(p, c.Pseudonyme(id));
        Assert.NotEqual(p, c.Pseudonyme(Guid.NewGuid()));
        Assert.DoesNotContain(id.ToString("N")[..8], p);
    }

    [Fact]
    public void Jetons_aleatoires_et_empreinte_sha256()
    {
        var a = CoffreCles.NouveauJeton();
        var b = CoffreCles.NouveauJeton();
        Assert.NotEqual(a, b);
        Assert.Equal(43, a.Length);                    // 256 bits en base64 sans remplissage
        Assert.Equal(22, CoffreCles.NouveauJeton(16).Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", a);
        Assert.Equal(32, CoffreCles.HacherJeton(a).Length);
        Assert.NotEqual(CoffreCles.HacherJeton(a), CoffreCles.HacherJeton(b));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("pas-du-base64!")]
    [InlineData("AAAA")]                               // trop courte
    public void Cle_invalide_est_refusee_sans_citer_sa_valeur(string? cle)
    {
        var e = Assert.Throws<OptionsInvalidesException>(() => CoffreCles.Depuis(cle, CoffreCles.NouvelleCle()));
        if (!string.IsNullOrEmpty(cle)) Assert.DoesNotContain(cle, e.Message);
    }

    [Fact]
    public void Les_deux_cles_doivent_etre_differentes()
    {
        var cle = CoffreCles.NouvelleCle();
        Assert.Throws<OptionsInvalidesException>(() => CoffreCles.Depuis(cle, cle));
    }

    [Fact]
    public void Les_cles_ne_sont_pas_dans_les_reglages_du_depot()
    {
        // Le fichier appsettings.json ne porte que des NOMS de variables, jamais une clé ni un mot de passe
        var racine = AppContext.BaseDirectory;
        for (var d = new DirectoryInfo(racine); d is not null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "src", "Pharma.Patient", "appsettings.json");
            if (!File.Exists(f)) continue;
            var texte = File.ReadAllText(f);
            Assert.Contains("PHARMA_QARIB_CLE_CHIFFREMENT", texte);
            Assert.DoesNotContain("Password", texte, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ConnectionStrings", texte);
            return;
        }
        Assert.Fail("appsettings.json introuvable");
    }
}

/// <summary>Réglages : valeurs du plan par défaut, bornes.</summary>
public class OptionsPatientTests
{
    [Fact]
    public void Valeurs_par_defaut_du_plan()
    {
        var o = new OptionsPatient();
        Assert.False(o.Ouvert);                                   // fermé à l'installation
        Assert.Equal("127.0.0.1", o.Public.Adresse);
        Assert.Equal(3, o.Sanctions.SeuilRappel);                 // T14
        Assert.Equal(4, o.Sanctions.SeuilDernierAvertissement);
        Assert.Equal(5, o.Sanctions.SeuilCloture);
        Assert.Equal(30, o.Sanctions.PeriodeJours);
        Assert.Equal(365, o.Sanctions.BlocageClotureJours);       // 1 an
        Assert.Equal(730, o.Sanctions.BlocageSignalementJours);   // 2 ans (T13)
        Assert.Equal(730, o.Inactivite.ComptesJours);             // § 13 Q1 : 2 ans
        Assert.Equal(30, o.Inactivite.PreavisJours);
        Assert.Empty(o.Controler());
    }

    [Fact]
    public void Le_fichier_appsettings_donne_les_memes_valeurs_que_le_code()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "src", "Pharma.Patient", "appsettings.json");
            if (!File.Exists(f)) continue;
            var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddJsonStream(File.OpenRead(f)).Build();
            var o = config.GetSection(OptionsPatient.Section).Get<OptionsPatient>()!;
            Assert.False(o.Ouvert);
            Assert.Empty(o.Controler());
            var defaut = new OptionsPatient();
            Assert.Equal(defaut.Sanctions.SeuilCloture, o.Sanctions.SeuilCloture);
            Assert.Equal(defaut.Sanctions.BlocageSignalementJours, o.Sanctions.BlocageSignalementJours);
            Assert.Equal(defaut.Inactivite.ComptesJours, o.Inactivite.ComptesJours);
            return;
        }
        Assert.Fail("appsettings.json introuvable");
    }

    public static TheoryData<Action<OptionsPatient>> Invalides() => new()
    {
        o => o.Public.Port = 70000,
        o => o.Public.Adresse = "pas-une-adresse",
        o => o.ProxysDeConfiance = ["x"],
        o => o.Sessions.InactiviteJours = 0,
        o => o.Sessions.DureeMaxJours = 1,
        o => o.Sessions.NomCookie = "session",
        o => o.Activation.ValiditeHeures = 0,
        o => o.Inactivite.PreavisJours = 800,
        o => o.Textes.VersionAvertissement = "",
        o => o.Sanctions.SeuilRappel = 5,
        o => o.Sanctions.SeuilCloture = 4,
        o => o.Sanctions.PeriodeJours = 0,
        o => o.Sanctions.BlocageClotureJours = 0,
        o => o.Limites.ParMinute = 0,
    };

    [Theory]
    [MemberData(nameof(Invalides))]
    public void Reglage_hors_bornes_est_refuse(Action<OptionsPatient> modifier)
    {
        var o = new OptionsPatient();
        modifier(o);
        Assert.NotEmpty(o.Controler());
    }

    [Fact]
    public void Proxy_de_confiance_vide_en_production_est_refuse_sauf_exposition_sans_proxy_declaree()
    {
        Assert.NotEmpty(new OptionsPatient().ControlerProxy(developpement: false));
        Assert.Empty(new OptionsPatient().ControlerProxy(developpement: true));
        Assert.Empty(new OptionsPatient { ProxysDeConfiance = ["10.0.0.1"] }.ControlerProxy(developpement: false));
        Assert.Empty(new OptionsPatient { ExposeSansProxy = true }.ControlerProxy(developpement: false));
        Assert.False(new OptionsPatient().ExposeSansProxy);
    }

    [Theory]
    [InlineData("Production", false, true)]
    [InlineData("Production", true, false)]
    [InlineData("Development", false, false)]
    public void Le_demarrage_refuse_une_liste_de_proxys_vide_en_production(string environnement, bool sansProxy, bool refuse)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environnement, ContentRootPath = AppContext.BaseDirectory });
        var source = Npgsql.NpgsqlDataSource.Create("Host=localhost;Database=inexistante");
        var construction = new OptionsConstruction { Coffre = CoffreCles.Depuis(CoffreCles.NouvelleCle(), CoffreCles.NouvelleCle()), Source = source, SansEntretien = true };
        var options = new OptionsPatient { ExposeSansProxy = sansProxy };
        options.Public.Port = 0;
        if (refuse)
        {
            var e = Assert.Throws<OptionsInvalidesException>(() => { ServeurPatient.Construire(builder, options, construction); });
            Assert.Contains("ProxysDeConfiance", e.Message);
            Assert.Contains("ExposeSansProxy", e.Message);
        }
        else
        {
            using var app = ServeurPatient.Construire(builder, options, construction);
            Assert.NotNull(app);
        }
    }
}

/// <summary>Politique des refus comptés : rappel au 3e, dernier avertissement au 4e, clôture au 5e ; seuils réglables.</summary>
public class PolitiqueRefusTests
{
    [Theory]
    [InlineData(1, SuiteRefus.Aucune)]
    [InlineData(2, SuiteRefus.Aucune)]
    [InlineData(3, SuiteRefus.Rappel)]
    [InlineData(4, SuiteRefus.DernierAvertissement)]
    [InlineData(5, SuiteRefus.Cloture)]
    [InlineData(9, SuiteRefus.Cloture)]
    public void Seuils_du_plan(int nombre, SuiteRefus attendu) => Assert.Equal(attendu, PolitiqueRefus.Evaluer(nombre, new OptionsSanctions()));

    [Fact]
    public void Seuils_reglables()
    {
        var o = new OptionsSanctions { SeuilRappel = 1, SeuilDernierAvertissement = 2, SeuilCloture = 3 };
        Assert.Equal(SuiteRefus.Rappel, PolitiqueRefus.Evaluer(1, o));
        Assert.Equal(SuiteRefus.DernierAvertissement, PolitiqueRefus.Evaluer(2, o));
        Assert.Equal(SuiteRefus.Cloture, PolitiqueRefus.Evaluer(3, o));
    }

    [Theory]
    [InlineData("psychotrope_sensible", true)]
    [InlineData("expiree", true)]
    [InlineData("incomplete", true)]
    [InlineData("falsification", true)]
    [InlineData("illisible", false)]
    public void Motifs_comptes(string motif, bool compte) => Assert.Equal(compte, MotifsRefus.EstCompte(motif));

    [Theory]
    [InlineData("illisible")]
    [InlineData("psychotrope_sensible")]
    [InlineData("expiree")]
    [InlineData("incomplete")]
    [InlineData("falsification")]
    public void Motifs_connus(string motif) => Assert.True(MotifsRefus.Connu(motif));

    [Theory]
    [InlineData(null)]
    [InlineData("autre")]
    [InlineData("")]
    public void Motifs_inconnus(string? motif) => Assert.False(MotifsRefus.Connu(motif));
}

/// <summary>Textes du patient : trois langues, aucune donnée de santé.</summary>
public class TextesTests
{
    [Theory]
    [InlineData("fr", "psychotrope")]
    [InlineData("en", "psychotropic")]
    public void Avertissement_psychotrope_dans_chaque_langue(string langue, string mot) => Assert.Contains(mot, Textes.Avertissement(langue));

    [Fact]
    public void Avertissement_arabe_non_vide_et_different() =>
        Assert.True(Textes.Avertissement("ar").Length > 10 && Textes.Avertissement("ar") != Textes.Avertissement("fr"));

    [Theory]
    [InlineData("refus", "illisible")]
    [InlineData("refus", "psychotrope_sensible")]
    [InlineData("refus", "expiree")]
    [InlineData("refus", "incomplete")]
    [InlineData("refus", "falsification")]
    [InlineData("rappel", null)]
    [InlineData("dernier_avertissement", null)]
    [InlineData("cloture", null)]
    [InlineData("cloture", "signalement")]
    [InlineData("suspension", "signalement")]
    [InlineData("retablissement", null)]
    [InlineData("inactivite", null)]
    public void Chaque_message_existe_dans_les_trois_langues(string type, string? motif)
    {
        var m = new LigneMessage(type, motif, 2, new DateTimeOffset(2027, 12, 5, 0, 0, 0, TimeSpan.Zero), Chemins.Depart);
        var textes = new[] { "fr", "ar", "en" }.Select(l => Textes.Message(m, l)).ToList();
        Assert.All(textes, t => Assert.False(string.IsNullOrWhiteSpace(t)));
        Assert.Equal(3, textes.Distinct().Count());
    }

    [Fact]
    public void Rappel_annonce_le_nombre_de_refus_restants()
    {
        var m = new LigneMessage("rappel", null, 2, null, Chemins.Depart);
        Assert.Contains("2", Textes.Message(m, "fr"));
        Assert.Contains("fermé", Textes.Message(m, "fr"));
    }

    [Fact]
    public void Cloture_donne_la_date_de_fin_en_heure_d_algerie()
    {
        var m = new LigneMessage("cloture", null, null, new DateTimeOffset(2027, 12, 5, 23, 30, 0, TimeSpan.Zero), Chemins.Depart);
        Assert.Contains("2027-12-06", Textes.Message(m, "fr"));   // 23:30 UTC = 00:30 +01:00 le lendemain
    }

    [Fact]
    public void Message_de_type_inconnu_est_vide() => Assert.Equal("", Textes.Message(new LigneMessage("x", null, null, null, Chemins.Depart), "fr"));
}

/// <summary>ProblemDetails : langue, codes, absence de détail technique.</summary>
public class ProblemesTests
{
    [Theory]
    [InlineData("parametres")]
    [InlineData("telephone_invalide")]
    [InlineData("numero_bloque")]
    [InlineData("non_connecte")]
    [InlineData("compte_non_actif")]
    [InlineData("version_obsolete")]
    [InlineData("service_ferme")]
    public void Titres_dans_les_trois_langues(string code)
    {
        var titres = new[] { "fr", "ar", "en" }.Select(l => Problemes.Titre(code, l)).ToList();
        Assert.Equal(3, titres.Distinct().Count());
    }

    [Fact]
    public void Code_inconnu_donne_le_titre_generique() => Assert.Equal("Erreur", Problemes.Titre("zzz", "fr"));

    [Fact]
    public void Detail_du_numero_bloque_ne_donne_pas_le_motif()
    {
        foreach (var l in new[] { "fr", "ar", "en" })
        {
            var d = Problemes.Detail("numero_bloque", l)!;
            Assert.DoesNotContain("signalement", d, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("clôture", d, StringComparison.OrdinalIgnoreCase);
        }
    }
}
