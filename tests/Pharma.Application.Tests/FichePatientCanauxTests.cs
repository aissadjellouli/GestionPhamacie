using Pharma.Application.Achats;
using Pharma.Application.Caisse;
using Pharma.Domain.Ventes;
using Pharma.Application.Patients;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests;

/// <summary>Fiche du patient tenue avec ses canaux : les coordonnées de la fiche et du choix sont les mêmes (comme en base).</summary>
internal sealed class FicheEtChoixEnMemoire(DemandesPatientsEnMemoire choix, FichePatient fiche) : IPatients
{
    public FichePatient Fiche { get; private set; } = fiche;
    public int Ecritures { get; private set; }
    public Task<IReadOnlyList<PatientResume>> RechercherAsync(string t, int l, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PatientResume>>([]);
    public Task<Patient?> TrouverAsync(long id, CancellationToken ct = default) => Task.FromResult<Patient?>(null);
    public Task<long> CreerAsync(NouveauPatient p, long? creePar, CancellationToken ct = default) => Task.FromResult(99L);
    public Task<FichePatient?> FicheAsync(long id, CancellationToken ct = default) => Task.FromResult<FichePatient?>(id == Fiche.Id ? Fiche : null);
    public Task<bool> ModifierAsync(FichePatient f, CancellationToken ct = default)
    {
        Fiche = f;
        Ecritures++;
        choix.Choix[f.Id] = choix.Choix[f.Id] with { Telephone = f.Telephone, AdresseEmail = f.Email };
        return Task.FromResult(true);
    }

    /// <summary>Une seule écriture pour la fiche et ses canaux (comme le seul UPDATE de PatientsSql).</summary>
    public int EcrituresAvecCanaux { get; private set; }
    public Task<bool> ModifierAvecCanauxAsync(FichePatient f, CanauxPrevenirFiche c, DateTime quandUtc, CancellationToken ct = default)
    {
        Fiche = f;
        Ecritures++;
        EcrituresAvecCanaux++;
        choix.Choix[f.Id] = choix.Choix[f.Id] with
        {
            Telephone = f.Telephone, AdresseEmail = f.Email, Sms = c.Sms, Email = c.Email, Appel = c.Appel, Accord = c.Sms || c.Email
        };
        return Task.FromResult(true);
    }
}

/// <summary>
/// Fiche du patient et canaux pour le prévenir (décision du titulaire du 2026-12-15, D3) : les canaux choisis sont contrôlés avec les
/// NOUVELLES coordonnées avant tout enregistrement ; un canal refusé, et rien n'est enregistré, ni la fiche ni le choix.
/// </summary>
public class FichePatientCanauxTests
{
    private static readonly DateOnly Jour = new(2026, 12, 15);

    private static (DemandesPatientsEnMemoire Choix, FicheEtChoixEnMemoire Fiches, JournalEspion Journal, ModifierFichePatientEtChoix Service) Monter(
        string? telephone, bool sms = false, bool email = false, bool appel = false, string? adresse = null)
    {
        var choix = new DemandesPatientsEnMemoire();
        choix.Patient(10, sms, email, appel, telephone, adresse);
        var fiches = new FicheEtChoixEnMemoire(choix, new FichePatient(10, "ESSAI", "Fiche", null, telephone, adresse, null, null, false, 0, 0, null, null));
        var journal = new JournalEspion();
        var horloge = new HorlogeFixe(Jour);
        var service = new ModifierFichePatientEtChoix(new ModifierPatient(fiches, journal, horloge),
            new ChoixPrevenirPatient(choix, new DroitsFactices("caisse.vendre"), journal, horloge));
        return (choix, fiches, journal, service);
    }

    [Fact]
    public async Task Appel_coche_et_numero_vide_refuse_rien_n_est_enregistre()
    {
        var (choix, fiches, journal, service) = Monter("0550000000");

        var ex = await Assert.ThrowsAsync<RegleMetierException>(() =>
            service.ExecuterAsync(fiches.Fiche with { Telephone = null }, new CanauxFiche(false, false, true), 1));

        Assert.Contains("Appel impossible : numéro de téléphone manquant", ex.Message);
        Assert.Equal(0, fiches.Ecritures);   // le numéro n'est pas effacé
        Assert.Equal("0550000000", fiches.Fiche.Telephone);
        Assert.False(choix.Choix[10].Appel);
        Assert.Empty(journal.Actions);
    }

    [Fact]
    public async Task Fixe_pour_le_sms_refuse_avant_d_enregistrer_la_fiche()
    {
        var (choix, fiches, _, service) = Monter(null);

        var ex = await Assert.ThrowsAsync<RegleMetierException>(() =>
            service.ExecuterAsync(fiches.Fiche with { Telephone = "021123456" }, new CanauxFiche(true, false, false), 1));

        Assert.Contains("SMS impossible : le numéro ne peut pas recevoir de SMS", ex.Message);
        Assert.Equal(0, fiches.Ecritures);
        Assert.Null(fiches.Fiche.Telephone);
        Assert.False(choix.Choix[10].Sms);
    }

    [Fact]
    public async Task Adresse_valide_saisie_avec_l_e_mail_coche_fiche_et_choix_enregistres()
    {
        var (choix, fiches, journal, service) = Monter("0661000254", sms: true);

        await service.ExecuterAsync(fiches.Fiche with { Email = "essai.fiche@example.com" }, new CanauxFiche(true, true, false), 1);

        Assert.Equal("essai.fiche@example.com", fiches.Fiche.Email);
        Assert.True(choix.Choix[10] is { Sms: true, Email: true, Accord: true });
        Assert.Contains("patient_modifie", journal.Actions);
        Assert.Contains("consentement_sms_patient", journal.Actions);
    }

    [Fact]
    public async Task Mobile_remplace_par_un_fixe_avec_le_sms_coche_dans_le_meme_envoi_est_refuse()
    {
        var (_, fiches, _, service) = Monter("0661000254", sms: true);

        await Assert.ThrowsAsync<RegleMetierException>(() =>
            service.ExecuterAsync(fiches.Fiche with { Telephone = "021123456" }, new CanauxFiche(true, false, true), 1));
        Assert.Equal("0661000254", fiches.Fiche.Telephone);
    }

    [Fact]
    public async Task Canaux_inchanges_la_fiche_seule_est_enregistree_sans_controle_des_canaux()
    {
        var (choix, fiches, _, service) = Monter("0661000254", sms: true);

        await service.ExecuterAsync(fiches.Fiche with { Telephone = "021123456" }, null, 1);   // [À CONFIRMER] signalé, pas bloqué

        Assert.Equal("021123456", fiches.Fiche.Telephone);
        Assert.True(choix.Choix[10].Sms);
    }

    [Fact]
    public async Task Fiche_et_canaux_partent_dans_une_seule_ecriture()
    {
        var (choix, fiches, _, service) = Monter("0661000254");

        await service.ExecuterAsync(fiches.Fiche with { Prenom = "Nouveau" }, new CanauxFiche(true, false, true), 1);

        Assert.Equal(1, fiches.Ecritures);
        Assert.Equal(1, fiches.EcrituresAvecCanaux);
        Assert.True(choix.Choix[10] is { Sms: true, Appel: true, Accord: true });
    }

    [Theory]
    [InlineData(true, false, false, "SMS")]
    [InlineData(false, false, true, "appel")]
    public async Task Vider_le_numero_sans_toucher_aux_cases_est_refuse_si_un_canal_en_a_besoin(bool sms, bool email, bool appel, string canal)
    {
        var (choix, fiches, journal, service) = Monter("0661000254", sms, email, appel);

        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => service.ExecuterAsync(fiches.Fiche with { Telephone = "  " }, null, 1));

        Assert.Contains("Numéro retiré refusé", ex.Message);
        Assert.Contains(canal, ex.Message);
        Assert.Equal(0, fiches.Ecritures);
        Assert.Equal("0661000254", choix.Choix[10].Telephone);
        Assert.Empty(journal.Actions);
    }

    [Fact]
    public async Task Vider_l_adresse_sans_toucher_aux_cases_est_refuse_si_l_e_mail_est_choisi()
    {
        var (_, fiches, _, service) = Monter("0661000254", email: true, adresse: "essai.fiche@example.com");

        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => service.ExecuterAsync(fiches.Fiche with { Email = null }, null, 1));

        Assert.Contains("Adresse retirée refusée", ex.Message);
        Assert.Equal(0, fiches.Ecritures);
    }

    [Fact]
    public async Task Vider_le_numero_sans_canal_qui_en_a_besoin_reste_permis()
    {
        var (_, fiches, _, service) = Monter("0661000254", email: true, adresse: "essai.fiche@example.com");

        await service.ExecuterAsync(fiches.Fiche with { Telephone = null }, null, 1);

        Assert.Null(fiches.Fiche.Telephone);
    }
}
