using Pharma.Cloud.Api.Depart;
using Pharma.Cloud.Api.Etat;

namespace Pharma.Cloud.Tests;

/// <summary>Variables du central sous le nom Tracodex (TRACODEX_CENTRAL_*), anciens noms PHARMA_CLOUD_* lus en secours (décision du 2026-11-29).</summary>
public class NomsVariablesCentralTests
{
    private static readonly Dictionary<string, string> Nouvelles = new()
    {
        ["TRACODEX_CENTRAL_SMTP_HOTE"] = "smtp.exemple.invalid", ["TRACODEX_CENTRAL_SMTP_PORT"] = "587",
        ["TRACODEX_CENTRAL_SMTP_UTILISATEUR"] = "envoi", ["TRACODEX_CENTRAL_SMTP_MOT_DE_PASSE"] = "secret-smtp-factice",
        ["TRACODEX_CENTRAL_SMTP_EXPEDITEUR"] = "envoi@exemple.invalid"
    };

    [Fact]
    public void Reglages_SMTP_lus_sous_les_nouveaux_noms()
    {
        var (reglages, manque) = ReglagesSmtpCentral.Lire(v => Nouvelles.GetValueOrDefault(v));
        Assert.Null(manque);
        Assert.Equal("smtp.exemple.invalid", reglages!.Hote);
        Assert.Equal(587, reglages.Port);
        Assert.DoesNotContain("secret-smtp-factice", reglages.ToString());
    }

    [Fact]
    public void Reglages_SMTP_le_nouveau_nom_l_emporte_sur_l_ancien_et_l_ancien_sert_de_secours()
    {
        var melange = new Dictionary<string, string>(Nouvelles)
        {
            ["PHARMA_CLOUD_SMTP_HOTE"] = "ancien.exemple.invalid",       // ignoré : le nouveau nom est posé
        };
        melange.Remove("TRACODEX_CENTRAL_SMTP_EXPEDITEUR");
        melange["PHARMA_CLOUD_SMTP_EXPEDITEUR"] = "ancien@exemple.invalid";   // seul l'ancien nom est posé : lu

        var (reglages, manque) = ReglagesSmtpCentral.Lire(v => melange.GetValueOrDefault(v));
        Assert.Null(manque);
        Assert.Equal("smtp.exemple.invalid", reglages!.Hote);
        Assert.Equal("ancien@exemple.invalid", reglages.Expediteur);
    }

    [Fact]
    public void Les_variables_annoncees_aux_utilisateurs_portent_le_nouveau_nom()
    {
        Assert.All(ReglagesSmtpCentral.Variables, v => Assert.StartsWith("TRACODEX_CENTRAL_SMTP_", v));
        Assert.Equal("TRACODEX_CENTRAL_ETAT_CONNEXION", PageEtatCentral.VariableConnexion);
    }
}
