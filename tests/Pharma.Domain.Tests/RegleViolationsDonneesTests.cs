using Pharma.Domain.Securite;

namespace Pharma.Domain.Tests;

/// <summary>Inventaire des violations de données (script 253) : notification à l'ANPDP sous 5 jours calendaires après la découverte.</summary>
public class RegleViolationsDonneesTests
{
    private static readonly DateOnly Decouverte = new(2026, 12, 14);

    [Fact]
    public void L_echeance_est_la_decouverte_plus_cinq_jours()
    {
        Assert.Equal(new DateOnly(2026, 12, 19), RegleViolationsDonnees.EcheanceNotification(Decouverte));
        Assert.Equal(new DateOnly(2027, 1, 2), RegleViolationsDonnees.EcheanceNotification(new DateOnly(2026, 12, 28)));   // à cheval sur l'année
    }

    [Theory]
    [InlineData(14, "a_notifier")]   // 5 jours restants
    [InlineData(16, "a_notifier")]   // 3 jours restants
    [InlineData(17, "proche")]       // 2 jours restants
    [InlineData(19, "proche")]       // dernier jour
    [InlineData(20, "en_retard")]    // échéance dépassée
    public void L_etat_suit_les_jours_restants(int jour, string attendu)
    {
        var echeance = RegleViolationsDonnees.EcheanceNotification(Decouverte);
        Assert.Equal(attendu, RegleViolationsDonnees.EtatNotification(false, echeance, new DateOnly(2026, 12, jour)));
    }

    [Fact]
    public void Une_violation_notifiee_n_est_jamais_en_retard()
    {
        var echeance = RegleViolationsDonnees.EcheanceNotification(Decouverte);
        Assert.Equal("notifiee", RegleViolationsDonnees.EtatNotification(true, echeance, new DateOnly(2027, 3, 1)));
        Assert.Equal(-1, RegleViolationsDonnees.JoursRestants(echeance, new DateOnly(2026, 12, 20)));
    }

    [Fact]
    public void Les_listes_sont_fermees()
    {
        Assert.Equal(["confidentialite", "integrite", "disponibilite"], RegleViolationsDonnees.Natures.Keys.ToArray());
        Assert.Equal(["officine", "editeur", "tiers"], RegleViolationsDonnees.Origines.Keys.ToArray());
        Assert.Equal(["notification_anpdp", "information_personnes", "mesure", "cloture"], RegleViolationsDonnees.Suivis.Keys.ToArray());
    }
}
