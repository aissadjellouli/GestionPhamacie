using System.Security.Cryptography;
using Pharma.Application.Commun;
using Pharma.Application.Offre;

namespace Pharma.Application.Tests.Offre;

/// <summary>
/// Jeton de vente ouverte (Q5, 2026-12-13) : en lecture seule, seule une vente ouverte avant le passage peut être terminée. Le jeton est signé
/// par le serveur, lié au poste, à l'employé et à la clé d'encaissement du panier, valable 4 heures, jamais accepté s'il a été émis à ou après le
/// début de la lecture seule.
/// </summary>
public class JetonVenteOuverteTests
{
    private sealed class HorlogeReglable(DateTime utc) : IHorloge
    {
        public DateTime Maintenant { get; set; } = utc;
        public DateTime MaintenantUtc => Maintenant;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(Maintenant);
    }

    /// <summary>Protection d'essai : un « chiffrement » réversible avec une clé propre au serveur simulé (un autre serveur = une autre clé).</summary>
    private sealed class ProtectionEssai(byte cle) : IProtectionJetons
    {
        public byte[] Proteger(byte[] clair) => [cle, .. clair.Select(b => (byte)(b ^ cle))];
        public byte[] Deproteger(byte[] protege) =>
            protege.Length == 0 || protege[0] != cle ? throw new CryptographicException("clé différente") : protege.Skip(1).Select(b => (byte)(b ^ cle)).ToArray();
    }

    private static readonly DateTime Midi = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Cle = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static (JetonsVenteOuverte Jetons, HorlogeReglable Horloge) Monter(byte cle = 7)
    {
        var horloge = new HorlogeReglable(Midi);
        return (new JetonsVenteOuverte(new ProtectionEssai(cle), horloge), horloge);
    }

    [Fact]
    public void Un_jeton_valable_est_accepte_pour_le_meme_poste_le_meme_employe_et_le_meme_panier()
    {
        var (jetons, horloge) = Monter();
        var jeton = jetons.Emettre(Cle, "CAISSE-1", 5);
        horloge.Maintenant = Midi.AddHours(3).AddMinutes(59);
        Assert.Equal(VerdictJetonVente.Valable, jetons.Verifier(jeton, Cle, "caisse-1", 5, Midi.AddHours(3)));
    }

    [Fact]
    public void Un_jeton_absent_est_refuse_c_est_une_nouvelle_vente()
    {
        var (jetons, _) = Monter();
        Assert.Equal(VerdictJetonVente.Absent, jetons.Verifier(null, Cle, "CAISSE-1", 5, null));
        Assert.Equal(VerdictJetonVente.Absent, jetons.Verifier("  ", Cle, "CAISSE-1", 5, null));
    }

    [Theory]
    [InlineData("n'importe quoi")]
    [InlineData("AAAA")]
    [InlineData("%%%")]
    public void Un_jeton_fabrique_est_refuse(string faux)
    {
        var (jetons, _) = Monter();
        Assert.Equal(VerdictJetonVente.Faux, jetons.Verifier(faux, Cle, "CAISSE-1", 5, null));
    }

    [Fact]
    public void Un_jeton_signe_par_un_autre_serveur_ou_modifie_est_refuse()
    {
        var (jetons, _) = Monter(7);
        var (autre, _) = Monter(9);
        var jeton = autre.Emettre(Cle, "CAISSE-1", 5);
        Assert.Equal(VerdictJetonVente.Faux, jetons.Verifier(jeton, Cle, "CAISSE-1", 5, null));
        var propre = jetons.Emettre(Cle, "CAISSE-1", 5);
        var altere = propre[..^2] + (propre[^1] == 'A' ? "BB" : "AA");
        Assert.NotEqual(VerdictJetonVente.Valable, jetons.Verifier(altere, Cle, "CAISSE-1", 5, null));
    }

    [Fact]
    public void Un_jeton_de_plus_de_4_heures_est_expire_et_celui_de_4_heures_pile_encore_valable()
    {
        var (jetons, horloge) = Monter();
        var jeton = jetons.Emettre(Cle, "CAISSE-1", 5);
        horloge.Maintenant = Midi.AddHours(4);
        Assert.Equal(VerdictJetonVente.Valable, jetons.Verifier(jeton, Cle, "CAISSE-1", 5, null));
        horloge.Maintenant = Midi.AddHours(4).AddSeconds(1);
        Assert.Equal(VerdictJetonVente.Expire, jetons.Verifier(jeton, Cle, "CAISSE-1", 5, null));
    }

    [Fact]
    public void Un_jeton_emis_a_ou_apres_le_debut_de_la_lecture_seule_est_refuse()
    {
        var (jetons, horloge) = Monter();
        var jeton = jetons.Emettre(Cle, "CAISSE-1", 5);
        horloge.Maintenant = Midi.AddMinutes(10);
        Assert.Equal(VerdictJetonVente.EmisApresLectureSeule, jetons.Verifier(jeton, Cle, "CAISSE-1", 5, Midi));              // même instant
        Assert.Equal(VerdictJetonVente.EmisApresLectureSeule, jetons.Verifier(jeton, Cle, "CAISSE-1", 5, Midi.AddMinutes(-1)));   // émis après
        Assert.Equal(VerdictJetonVente.Valable, jetons.Verifier(jeton, Cle, "CAISSE-1", 5, Midi.AddMinutes(5)));                 // émis avant
    }

    [Fact]
    public void Un_jeton_dans_le_futur_est_refuse()
    {
        var (jetons, horloge) = Monter();
        var jeton = jetons.Emettre(Cle, "CAISSE-1", 5, Midi.AddHours(1));
        horloge.Maintenant = Midi;
        Assert.Equal(VerdictJetonVente.Expire, jetons.Verifier(jeton, Cle, "CAISSE-1", 5, null));
    }

    [Fact]
    public void Un_jeton_ne_sert_qu_a_son_poste_son_employe_et_son_panier()
    {
        var (jetons, _) = Monter();
        var jeton = jetons.Emettre(Cle, "CAISSE-1", 5);
        Assert.Equal(VerdictJetonVente.AutrePoste, jetons.Verifier(jeton, Cle, "CAISSE-2", 5, null));
        Assert.Equal(VerdictJetonVente.AutreEmploye, jetons.Verifier(jeton, Cle, "CAISSE-1", 6, null));
        Assert.Equal(VerdictJetonVente.AutreVente, jetons.Verifier(jeton, Guid.NewGuid(), "CAISSE-1", 5, null));
        Assert.Equal(VerdictJetonVente.AutreVente, jetons.Verifier(jeton, null, "CAISSE-1", 5, null));
    }

    [Fact]
    public void Les_messages_sont_clairs_et_parlent_de_lecture_seule()
    {
        foreach (var v in Enum.GetValues<VerdictJetonVente>().Where(v => v != VerdictJetonVente.Valable))
            Assert.Contains("lecture seule", JetonsVenteOuverte.Message(v));
        Assert.Contains("4 heures", JetonsVenteOuverte.Message(VerdictJetonVente.Expire));
        Assert.Contains("aucune nouvelle vente", JetonsVenteOuverte.Message(VerdictJetonVente.Absent));
    }

    [Fact]
    public void Le_suivi_retient_le_premier_constat_et_l_oublie_quand_la_lecture_seule_cesse()
    {
        var suivi = new SuiviLectureSeule();
        Assert.Null(suivi.DebutUtc);
        suivi.Noter(true, Midi);
        suivi.Noter(true, Midi.AddHours(1));
        Assert.Equal(Midi, suivi.DebutUtc);
        suivi.Noter(false, Midi.AddHours(2));
        Assert.Null(suivi.DebutUtc);
    }
}
