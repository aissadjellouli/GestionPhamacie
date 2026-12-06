using Pharma.Application.Patients.Qarib;

namespace Pharma.Application.Tests.Patients;

/// <summary>File Qarib : « Refus en cours par un collègue » seulement pour les AUTRES postes, tant que la retenue de refus de 10 minutes n'est pas échue.</summary>
public class DeclinaisonEnCoursQaribTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);

    private static DemandeQarib Demande(string etat, DateTime? jusqua, long? prisPar) =>
        new("D-001", 1, "Patient 4F2A", "Fatima", etat, Maintenant, null, Maintenant.AddDays(2), prisPar is null ? null : "Collègue", jusqua, null, null, prisPar);

    [Fact]
    public void Un_autre_poste_voit_le_refus_en_cours_tant_que_la_retenue_n_est_pas_echue()
    {
        var d = Demande(RegleQarib.EtatAJuger, Maintenant.AddSeconds(90), prisPar: 5);
        Assert.True(ListerFileQarib.DeclineParUnCollegue(d, 7, Maintenant));
    }

    [Fact]
    public void Celui_qui_decline_garde_son_ecran_normal()
    {
        var d = Demande(RegleQarib.EtatAJuger, Maintenant.AddSeconds(90), prisPar: 5);
        Assert.False(ListerFileQarib.DeclineParUnCollegue(d, 5, Maintenant));
    }

    [Fact]
    public void Retenue_echue_ou_absente_la_ligne_redevient_normale()
    {
        Assert.False(ListerFileQarib.DeclineParUnCollegue(Demande(RegleQarib.EtatAJuger, Maintenant.AddSeconds(-1), 5), 7, Maintenant));
        Assert.False(ListerFileQarib.DeclineParUnCollegue(Demande(RegleQarib.EtatAJuger, null, null), 7, Maintenant));
    }

    [Fact]
    public void Une_vraie_prise_n_est_pas_un_refus_en_cours()
    {
        Assert.False(ListerFileQarib.DeclineParUnCollegue(Demande(RegleQarib.EtatPrise, Maintenant.AddMinutes(10), 5), 7, Maintenant));
    }
}
