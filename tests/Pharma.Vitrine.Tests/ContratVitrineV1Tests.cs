using System.Security.Cryptography;
using System.Text;
using Pharma.Shared.Vitrine;
using Pharma.Vitrine.Ingestion;

namespace Pharma.Vitrine.Tests;

/// <summary>Contrat partagé « vitrine-v1 » (Pharma.Shared/Vitrine) : sérialisation canonique stable (réutilisée telle quelle par C2) et signature.</summary>
public class ContratVitrineV1Tests
{
    private static InstantaneVitrineV1 Petit() => new(
        "vitrine-v1", 1234, new DateTimeOffset(2026, 12, 1, 10, 40, 5, 678, TimeSpan.FromHours(1)), "ouverte", "Africa/Algiers",
        new ReferentielVitrineV1("050-054", [new WilayaVitrineV1("16", "Alger", "الجزائر")],
            [new CommuneVitrineV1(1601, "16", 1601, "Alger-Centre", null, 36.77, 3.06, false)]),
        [new FerieVitrineV1(new DateOnly(2026, 12, 25), "F", "ع", "H")],
        [new OfficineVitrineV1("k3m9q2xv7a4p", "Pharmacie \"A\" <&>", "12 rue Exemple", ["0210000000"], 1601, "ferme",
            [new JourVitrineV1(1, [[840, 1140], [480, 750]])],
            [new ExceptionVitrineV1(new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 26), "fermee", [])],
            new DateTimeOffset(2026, 12, 1, 8, 12, 0, TimeSpan.Zero))],
        [new GardeVitrineV1(null, "Pharmacie Exemple 2", "3 place Exemple", "0210000001", 1601, "nuit", "commune",
            new DateTimeOffset(2026, 11, 30, 19, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 1, 7, 0, 0, TimeSpan.Zero))],
        new MentionsVitrineV1(new MentionsEditeurV1("Éditeur d'essai & Cie", "SARL", null, "16/00-0000000 B 26", null, null, "021 00 00 00", "contact@exemple.dz"),
            new MentionsHebergeurV1("Hébergeur d'essai", null, null), new MentionsDroitsV1(null, "droits@exemple.dz"), 30));

    /// <summary>Octets figés : toute modification de cette chaîne casse la compatibilité avec le central (C2) et exige un « vitrine-v2 ».</summary>
    private const string Attendu =
        "{\"format\":\"vitrine-v1\",\"numero\":1234,\"genereLe\":\"2026-12-01T09:40:05Z\",\"etat\":\"ouverte\",\"fuseau\":\"Africa/Algiers\"," +
        "\"referentiel\":{\"version\":\"050-054\",\"wilayas\":[{\"code\":\"16\",\"nom\":\"Alger\",\"nomAr\":\"الجزائر\"}]," +
        "\"communes\":[{\"id\":1601,\"wilaya\":\"16\",\"daira\":1601,\"nom\":\"Alger-Centre\",\"nomAr\":null,\"lat\":36.77,\"lon\":3.06,\"approchee\":false}]}," +
        "\"feries\":[{\"jour\":\"2026-12-25\",\"fr\":\"F\",\"ar\":\"ع\",\"en\":\"H\"}]," +
        "\"officines\":[{\"id\":\"k3m9q2xv7a4p\",\"nom\":\"Pharmacie \\u0022A\\u0022 \\u003C\\u0026\\u003E\",\"adresse\":\"12 rue Exemple\",\"telephones\":[\"0210000000\"]," +
        "\"commune\":1601,\"feries\":\"ferme\",\"semaine\":[{\"jour\":1,\"plages\":[[480,750],[840,1140]]}]," +
        "\"exceptions\":[{\"du\":\"2026-12-24\",\"au\":\"2026-12-26\",\"nature\":\"fermee\",\"plages\":[]}],\"majLe\":\"2026-12-01T08:12:00Z\"}]," +
        "\"gardes\":[{\"officine\":null,\"nom\":\"Pharmacie Exemple 2\",\"adresse\":\"3 place Exemple\",\"telephone\":\"0210000001\",\"commune\":1601," +
        "\"type\":\"nuit\",\"zone\":\"commune\",\"debut\":\"2026-11-30T19:00:00Z\",\"fin\":\"2026-12-01T07:00:00Z\"}]," +
        "\"mentions\":{\"editeur\":{\"raisonSociale\":\"Éditeur d\\u0027essai \\u0026 Cie\",\"formeJuridique\":\"SARL\",\"adresse\":null,\"rc\":\"16/00-0000000 B 26\",\"nif\":null," +
        "\"directeur\":null,\"telephone\":\"021 00 00 00\",\"courriel\":\"contact@exemple.dz\"},\"hebergeur\":{\"nom\":\"Hébergeur d\\u0027essai\",\"adresse\":null,\"telephone\":null}," +
        "\"droits\":{\"adresse\":null,\"courriel\":\"droits@exemple.dz\"},\"journalProxyJours\":30}}";

    [Fact]
    public void Serialisation_canonique_figee_octet_pour_octet()
    {
        Assert.Equal(Attendu, Encoding.UTF8.GetString(FormatVitrineV1.Serialiser(Petit())));
    }

    [Fact]
    public void Serialisation_stable_relue_puis_reecrite_a_l_identique()
    {
        var octets = FormatVitrineV1.Serialiser(Petit());
        var relu = FormatVitrineV1.Lire(octets);
        Assert.True(FormatVitrineV1.EstCanonique(octets, relu));
        Assert.Equal(octets, FormatVitrineV1.Serialiser(relu));
        Assert.Equal(octets, FormatVitrineV1.Serialiser(Petit()));
    }

    [Fact]
    public void Mentions_vides_ecrites_en_null_et_relues_a_l_identique()
    {
        var vide = Petit() with { Mentions = MentionsVitrineV1.Vides };
        var texte = Encoding.UTF8.GetString(FormatVitrineV1.Serialiser(vide));
        Assert.EndsWith("\"mentions\":{\"editeur\":{\"raisonSociale\":null,\"formeJuridique\":null,\"adresse\":null,\"rc\":null,\"nif\":null,\"directeur\":null," +
            "\"telephone\":null,\"courriel\":null},\"hebergeur\":{\"nom\":null,\"adresse\":null,\"telephone\":null},\"droits\":{\"adresse\":null,\"courriel\":null}," +
            "\"journalProxyJours\":null}}", texte);
        var octets = Encoding.UTF8.GetBytes(texte);
        Assert.True(FormatVitrineV1.EstCanonique(octets, FormatVitrineV1.Lire(octets)));
        Assert.Empty(ControleContenu.Controler(Jeu.Instantane(mentions: MentionsVitrineV1.Vides)));
    }

    [Theory]
    [InlineData("\"mentions\":{", "\"mentions\":{\"inconnue\":1,")]                                // clé inconnue dans les mentions
    [InlineData("\"hebergeur\":{", "\"hebergeur\":{\"site\":\"x\",")]                                 // clé inconnue dans un sous-objet
    [InlineData(",\"journalProxyJours\":30", "")]                                                    // clé manquante
    [InlineData("\"journalProxyJours\":30", "\"journalProxyJours\":\"30\"")]                          // nombre en texte
    [InlineData("\"journalProxyJours\":30", "\"journalProxyJours\":30.5")]                             // entier attendu
    [InlineData("\"droits\":{\"adresse\":null,", "\"droits\":{")]                                    // champ du sous-objet manquant
    public void Lecture_stricte_des_mentions_refuse(string remplace, string par)
    {
        var texte = Encoding.UTF8.GetString(FormatVitrineV1.Serialiser(Petit()));
        Assert.Contains(remplace, texte, StringComparison.Ordinal);
        var octets = Encoding.UTF8.GetBytes(ReplaceFirst(texte, remplace, par));
        Assert.Throws<InstantaneIllisibleException>(() => FormatVitrineV1.Lire(octets));
    }

    [Fact]
    public void Controle_de_contenu_des_mentions_accepte_les_valeurs_normales_et_refuse_le_reste()
    {
        var base_ = Jeu.Instantane(mentions: Petit().Mentions);
        Assert.Empty(ControleContenu.Controler(base_));
        MentionsVitrineV1 Avec(Func<MentionsVitrineV1, MentionsVitrineV1> f) => f(base_.Mentions);
        string Erreur(MentionsVitrineV1 m) => Assert.Single(ControleContenu.Controler(base_ with { Mentions = m }));

        Assert.StartsWith("mentions.editeur.raisonSociale", Erreur(Avec(m => m with { Editeur = m.Editeur with { RaisonSociale = new string('x', 121) } })));
        Assert.StartsWith("mentions.editeur.raisonSociale", Erreur(Avec(m => m with { Editeur = m.Editeur with { RaisonSociale = "" } })));       // vide : null attendu
        Assert.StartsWith("mentions.editeur.adresse", Erreur(Avec(m => m with { Editeur = m.Editeur with { Adresse = "<b>rue</b>" } })));
        Assert.StartsWith("mentions.editeur.rc", Erreur(Avec(m => m with { Editeur = m.Editeur with { Rc = "ligne 1" + (char)10 + "ligne 2" } })));
        Assert.StartsWith("mentions.editeur.nif", Erreur(Avec(m => m with { Editeur = m.Editeur with { Nif = " 0000 " } })));                  // espaces en bord
        Assert.StartsWith("mentions.editeur.courriel", Erreur(Avec(m => m with { Editeur = m.Editeur with { Courriel = "sans-arobase" } })));
        Assert.StartsWith("mentions.editeur.courriel", Erreur(Avec(m => m with { Editeur = m.Editeur with { Courriel = "@exemple.dz" } })));
        Assert.StartsWith("mentions.hebergeur.nom", Erreur(Avec(m => m with { Hebergeur = m.Hebergeur with { Nom = new string('x', 121) } })));
        Assert.StartsWith("mentions.hebergeur.adresse", Erreur(Avec(m => m with { Hebergeur = m.Hebergeur with { Adresse = new string('x', 301) } })));
        Assert.StartsWith("mentions.droits.courriel", Erreur(Avec(m => m with { Droits = m.Droits with { Courriel = "droits" } })));
        Assert.StartsWith("mentions.droits.adresse", Erreur(Avec(m => m with { Droits = m.Droits with { Adresse = "a" + (char)0x202E + "b" } })));
        Assert.StartsWith("mentions.journalProxyJours", Erreur(Avec(m => m with { JournalProxyJours = 0 })));
        Assert.StartsWith("mentions.journalProxyJours", Erreur(Avec(m => m with { JournalProxyJours = 3651 })));
        // Bornes acceptées
        Assert.Empty(ControleContenu.Controler(base_ with { Mentions = Avec(m => m with { JournalProxyJours = 3650, Editeur = m.Editeur with { RaisonSociale = new string('x', 120) } }) }));
    }

    [Fact]
    public void Signature_couvre_les_mentions()
    {
        using var cles = new Cles();
        var octets = FormatVitrineV1.Serialiser(Petit());
        var sig = SignatureInstantane.Signer(octets, cles.Principale);
        var change = FormatVitrineV1.Serialiser(Petit() with { Mentions = Petit().Mentions with { JournalProxyJours = 31 } });
        Assert.NotEqual(octets, change);
        Assert.Equal(VerificationSignature.SignatureInvalide, SignatureInstantane.Verifier(change, Cles.Id(cles.Principale), sig, cles.Connues()));
    }

    [Fact]
    public void Tableaux_tries_quel_que_soit_l_ordre_d_entree()
    {
        var a = Jeu.Instantane(officines: [Jeu.Officine(Jeu.Id(2)), Jeu.Officine(Jeu.Id(1))]);
        var b = a with
        {
            Officines = [.. a.Officines.Reverse()],
            Referentiel = a.Referentiel with { Communes = [.. a.Referentiel.Communes.Reverse()], Wilayas = [.. a.Referentiel.Wilayas.Reverse()] },
        };
        Assert.Equal(FormatVitrineV1.Serialiser(a), FormatVitrineV1.Serialiser(b));
        var texte = Encoding.UTF8.GetString(FormatVitrineV1.Serialiser(b));
        Assert.True(texte.IndexOf(Jeu.Id(1), StringComparison.Ordinal) < texte.IndexOf(Jeu.Id(2), StringComparison.Ordinal));
    }

    [Fact]
    public void Forme_non_canonique_detectee()
    {
        var octets = FormatVitrineV1.Serialiser(Petit());
        var espaces = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(octets).Replace(",\"numero\"", ", \"numero\"", StringComparison.Ordinal));
        Assert.False(FormatVitrineV1.EstCanonique(espaces, FormatVitrineV1.Lire(espaces)));
    }

    [Theory]
    [InlineData("\"etat\":\"ouverte\",", "\"etat\":\"ouverte\",\"inconnue\":1,")] // propriété inconnue
    [InlineData("\"etat\":\"ouverte\",", "\"etat\":\"ouverte\",\"etat\":\"ouverte\",")] // propriété en double
    [InlineData("\"fuseau\":\"Africa/Algiers\",", "")] // propriété manquante
    [InlineData("\"nom\":\"Alger\",", "\"nom\":null,")] // nul interdit
    [InlineData("\"2026-12-01T09:40:05Z\"", "\"2026-12-01T10:40:05+01:00\"")] // date hors forme canonique
    [InlineData("\"numero\":1234", "\"numero\":\"1234\"")] // nombre en texte
    public void Lecture_stricte_refuse(string remplace, string par)
    {
        var texte = Encoding.UTF8.GetString(FormatVitrineV1.Serialiser(Petit()));
        Assert.Contains(remplace, texte, StringComparison.Ordinal);
        var octets = Encoding.UTF8.GetBytes(ReplaceFirst(texte, remplace, par));
        Assert.Throws<InstantaneIllisibleException>(() => FormatVitrineV1.Lire(octets));
    }

    private static string ReplaceFirst(string s, string a, string b)
    {
        var i = s.IndexOf(a, StringComparison.Ordinal);
        return s[..i] + b + s[(i + a.Length)..];
    }

    [Fact]
    public void Signature_bonne_verifiee_par_la_cle_publique()
    {
        using var cles = new Cles();
        var octets = FormatVitrineV1.Serialiser(Petit());
        var sig = SignatureInstantane.Signer(octets, cles.Principale);
        Assert.Equal(64, Convert.FromBase64String(sig).Length); // IEEE P1363
        Assert.Equal(VerificationSignature.Valide, SignatureInstantane.Verifier(octets, Cles.Id(cles.Principale), sig, cles.Connues()));
    }

    [Fact]
    public void Signature_mauvaise_si_un_octet_change()
    {
        using var cles = new Cles();
        var octets = FormatVitrineV1.Serialiser(Petit());
        var sig = SignatureInstantane.Signer(octets, cles.Principale);
        octets[^3] ^= 1;
        Assert.Equal(VerificationSignature.SignatureInvalide, SignatureInstantane.Verifier(octets, Cles.Id(cles.Principale), sig, cles.Connues()));
        Assert.Equal(VerificationSignature.SignatureInvalide, SignatureInstantane.Verifier(octets, Cles.Id(cles.Principale), "pas-du-base64", cles.Connues()));
    }

    [Fact]
    public void Cle_inconnue_et_cle_de_secours()
    {
        using var cles = new Cles();
        var octets = FormatVitrineV1.Serialiser(Petit());
        Assert.Equal(VerificationSignature.CleInconnue,
            SignatureInstantane.Verifier(octets, Cles.Id(cles.Etrangere), SignatureInstantane.Signer(octets, cles.Etrangere), cles.Connues()));
        Assert.Equal(VerificationSignature.Valide,
            SignatureInstantane.Verifier(octets, Cles.Id(cles.Secours), SignatureInstantane.Signer(octets, cles.Secours), cles.Connues()));
        // Signature de la clé de secours annoncée sous l'identifiant de la principale : refusée
        Assert.Equal(VerificationSignature.SignatureInvalide,
            SignatureInstantane.Verifier(octets, Cles.Id(cles.Principale), SignatureInstantane.Signer(octets, cles.Secours), cles.Connues()));
    }

    [Fact]
    public void Seule_une_cle_P256_est_acceptee()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.ThrowsAny<CryptographicException>(() => ClePubliqueVitrine.Depuis(Convert.ToBase64String(p384.ExportSubjectPublicKeyInfo()), "principale"));
        Assert.ThrowsAny<CryptographicException>(() => SignatureInstantane.Signer([1, 2, 3], p384));
        using var rsa = RSA.Create(2048);
        Assert.ThrowsAny<CryptographicException>(() => ClePubliqueVitrine.Depuis(Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()), "principale"));
    }

    [Fact]
    public void Identifiant_de_cle_calcule_et_stable()
    {
        using var cles = new Cles();
        var spki = cles.Principale.ExportSubjectPublicKeyInfo();
        var id = SignatureInstantane.IdentifiantCle(spki);
        Assert.Matches("^[0-9a-f]{16}$", id);
        Assert.Equal(id, ClePubliqueVitrine.Depuis(Convert.ToBase64String(spki), "principale").Id);
        Assert.NotEqual(id, Cles.Id(cles.Secours));
    }
}
