using Pharma.Application.Patients.Qarib;

namespace Pharma.Application.Tests.Patients;

/// <summary>Tracodex Qarib, lot L1 : règles pures de la réception locale (contrôle de la demande du central, classement psychotrope ou sensible, bornes).</summary>
public class RegleQaribTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);

    private static (DemandeCentrale Demande, byte[] Enveloppe) Valide(Func<DemandeCentrale, DemandeCentrale>? modifier = null)
    {
        var env = new byte[200];
        var c = new DemandeCentrale("D-001", 1, "4269889431e31319", "Patient 4F2A", "Fatima", Maintenant.AddDays(3), Maintenant.AddMinutes(30), env.Length, new string('a', 64));
        return (modifier?.Invoke(c) ?? c, env);
    }

    [Fact]
    public void Une_demande_conforme_est_rangee_avec_ses_champs_normalises()
    {
        var (c, env) = Valide(x => x with { Prenom = "  Fatima   Zohra " });
        var (d, refus) = RegleQarib.ControlerDemande(c, env, Maintenant);
        Assert.Null(refus);
        Assert.Equal("Fatima Zohra", d!.Prenom);
        Assert.Equal(Maintenant, d.RecueLeUtc);
    }

    [Theory]
    [InlineData("dossier", "D 1;")]
    [InlineData("pseudonyme", "<b>x</b>")]
    [InlineData("prenom", "")]
    public void Un_champ_douteux_refuse_la_demande(string champ, string valeur)
    {
        var (c, env) = Valide(x => champ switch
        {
            "dossier" => x with { DossierId = valeur },
            "pseudonyme" => x with { Pseudonyme = valeur },
            _ => x with { Prenom = valeur }
        });
        Assert.Equal(champ, RegleQarib.ControlerDemande(c, env, Maintenant).Refus);
    }

    [Fact]
    public void Rang_cle_empreinte_taille_et_effacement_sont_controles()
    {
        var (c, env) = Valide();
        Assert.Equal("rang", RegleQarib.ControlerDemande(c with { RangChoix = 4 }, env, Maintenant).Refus);
        Assert.Equal("cle", RegleQarib.ControlerDemande(c with { CleId = "XYZ" }, env, Maintenant).Refus);
        Assert.Equal("empreinte", RegleQarib.ControlerDemande(c with { EmpreinteHex = "abc" }, env, Maintenant).Refus);
        Assert.Equal("taille", RegleQarib.ControlerDemande(c with { TailleOctets = 199 }, env, Maintenant).Refus);
        Assert.Equal("taille", RegleQarib.ControlerDemande(c with { TailleOctets = 10 }, new byte[10], Maintenant).Refus);
        // 7 jours au plus : 7 jours exactement passe, au-delà non ; échéance passée non plus
        Assert.Null(RegleQarib.ControlerDemande(c with { EffacerAvantUtc = Maintenant.AddDays(7) }, env, Maintenant).Refus);
        Assert.Equal("effacement", RegleQarib.ControlerDemande(c with { EffacerAvantUtc = Maintenant.AddDays(7).AddSeconds(1) }, env, Maintenant).Refus);
        Assert.Equal("effacement", RegleQarib.ControlerDemande(c with { EffacerAvantUtc = Maintenant }, env, Maintenant).Refus);
    }

    [Theory]
    [InlineData("libre", false, false)]
    [InlineData("liste_i", false, false)]
    [InlineData("liste_ii", false, false)]
    [InlineData("psychotrope", false, true)]
    [InlineData("stupefiant", false, true)]
    [InlineData("libre", true, true)]       // produit sensible (colonne produit.sensible)
    [InlineData("liste_i", true, true)]
    public void Psychotrope_ou_sensible_se_lit_dans_la_classe_et_le_drapeau_sensible_du_catalogue(string classe, bool sensible, bool attendu) =>
        Assert.Equal(attendu, RegleQarib.PsychotropeOuSensible(classe, sensible));

    [Theory]
    [InlineData("libre", false, false, true)]          // seul cas permis en attendant la liste officielle
    [InlineData("libre", true, false, false)]          // remboursable
    [InlineData("libre", false, true, false)]          // sensible
    [InlineData("liste_i", false, false, false)]
    [InlineData("liste_ii", false, false, false)]
    [InlineData("psychotrope", false, false, false)]
    [InlineData("stupefiant", false, false, false)]
    [InlineData("", false, false, false)]              // classe inconnue : refusé
    public void Sans_ordonnance_seulement_libre_non_remboursable_et_non_sensible(string classe, bool remboursable, bool sensible, bool attendu)
    {
        Assert.Equal(attendu, RegleQarib.ProduitSansOrdonnanceAutorise(classe, remboursable, sensible));
        if (attendu) Assert.False(RegleQarib.PsychotropeOuSensible(classe, sensible));   // jamais un psychotrope
    }

    [Theory]
    [InlineData(119, false)]
    [InlineData(120, true)]
    [InlineData(1440, true)]
    [InlineData(2880, true)]
    [InlineData(2881, false)]
    public void La_validite_d_une_reservation_va_de_2_h_a_48_h(int minutes, bool attendu) => Assert.Equal(attendu, RegleQarib.DelaiRetraitValide(minutes));

    [Fact]
    public void Seul_illisible_n_est_pas_compte_contre_le_patient()
    {
        Assert.False(RegleQarib.MotifCompte(RegleQarib.MotifIllisible));
        foreach (var m in RegleQarib.MotifsRefus.Where(m => m != RegleQarib.MotifIllisible)) Assert.True(RegleQarib.MotifCompte(m));
        Assert.Equal(5, RegleQarib.MotifsRefus.Count);
    }
}
