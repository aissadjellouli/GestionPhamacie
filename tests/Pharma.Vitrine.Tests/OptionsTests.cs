using Microsoft.AspNetCore.Builder;

namespace Pharma.Vitrine.Tests;

/// <summary>Réglages : valeurs par défaut sûres, bornes, clés publiques contrôlées au démarrage.</summary>
public class OptionsTests
{
    [Fact]
    public void Valeurs_par_defaut_sures()
    {
        var o = new OptionsVitrine();
        Assert.False(o.Ouverte);
        Assert.Equal("127.0.0.1", o.Public.Adresse);
        Assert.Equal("127.0.0.1", o.Ingestion.Adresse);
        Assert.Equal((5096, 5097), (o.Public.Port, o.Ingestion.Port));
        Assert.Empty(o.Ingestion.EmpreintesClients);
        Assert.Empty(o.ClesPubliques);
        Assert.Empty(o.ProxysDeConfiance);
        Assert.False(o.Ingestion.SanteSansCertificat);
        Assert.Equal((60, 1000, 20, 100, 6, 7), (o.Limites.ParMinute, o.Limites.ParJour, o.Limites.TailleMax, o.Limites.ResultatsMax, o.Fraicheur.GardesHeures, o.Fraicheur.AnnuaireJours));
        Assert.Equal(32L * 1024 * 1024, o.Ingestion.TailleDecompresseeMaxOctets);
    }

    [Fact]
    public void Https_du_port_public_reserve_au_developpement()
    {
        Assert.False(new OptionsVitrine().Public.HttpsDeveloppement);
        var o = new OptionsVitrine { Dossier = "x" };
        o.Public.HttpsDeveloppement = true;
        Assert.Empty(o.Controler(developpement: true));
        Assert.Contains(o.Controler(developpement: false), e => e.Contains("HttpsDeveloppement est réservé au développement", StringComparison.Ordinal));
    }

    [Fact]
    public void Essai_patient_simule_reserve_au_developpement()
    {
        Assert.Equal("", new OptionsVitrine().PatientEssai);
        var o = new OptionsVitrine { Dossier = "x", PatientEssai = "simule" };
        Assert.Empty(o.Controler(developpement: true));
        Assert.Contains(o.Controler(developpement: false), e => e.Contains("PatientEssai est réservé au développement", StringComparison.Ordinal));
        o.PatientEssai = "reel";
        Assert.Empty(o.Controler(developpement: true));
        Assert.Contains(o.Controler(developpement: false), e => e.Contains("PatientEssai est réservé au développement", StringComparison.Ordinal));
        o.PatientEssaiAdresse = "http://192.0.2.10:5098";
        Assert.Contains(o.Controler(developpement: true), e => e.Contains("PatientEssaiAdresse", StringComparison.Ordinal));
        o.PatientEssai = "autre";
        Assert.Contains(o.Controler(developpement: true), e => e.Contains("« simule » ou « reel » seulement", StringComparison.Ordinal));
    }

    [Fact]
    public void Dossier_obligatoire_hors_developpement_et_bornes_controlees()
    {
        var o = new OptionsVitrine();
        Assert.Contains(o.Controler(developpement: false), e => e.Contains("Dossier", StringComparison.Ordinal));
        Assert.Empty(o.Controler(developpement: true));
        o.Dossier = "x";
        o.Limites.TailleMax = 500;
        o.Public.Port = 5097;
        o.ProxysDeConfiance.Add("pas-une-adresse");
        var refus = o.Controler(developpement: false);
        Assert.Equal(3, refus.Count);
    }

    [Fact]
    public void Cle_publique_invalide_ou_identifiant_faux_refuse_au_demarrage()
    {
        using var cles = new Cles();
        var o = new OptionsVitrine { Dossier = Path.GetTempPath() };
        o.ClesPubliques.Add(new OptionsCle { Cle = Cles.Spki(cles.Principale), Id = "0000000000000000" });
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = AppContext.BaseDirectory });
        Assert.Throws<OptionsInvalidesException>(() => ServeurVitrine.Construire(builder, o, new OptionsConstruction()));
        o.ClesPubliques[0] = new OptionsCle { Cle = "pas-une-cle" };
        var builder2 = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = AppContext.BaseDirectory });
        Assert.Throws<OptionsInvalidesException>(() => ServeurVitrine.Construire(builder2, o, new OptionsConstruction()));
    }
}
