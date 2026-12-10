using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Pharma.Cloud.Api.Patients;
using Pharma.Shared.Patient;

namespace Pharma.Cloud.Tests;

/// <summary>Horloge d'essai du relais patient.</summary>
internal sealed class HorlogePatient(DateTimeOffset depart) : TimeProvider
{
    private DateTimeOffset maintenant = depart;
    public override DateTimeOffset GetUtcNow() => maintenant;
    public void Avancer(TimeSpan d) => maintenant += d;
}

/// <summary>Service patient simulé : éléments à relever, morceaux d'enveloppes, événements reçus (tous « ok » sauf demande contraire).</summary>
internal sealed class FauxServicePatient : IClientRelaisPatient
{
    public List<ElementReleveV1> AReleverUneFois { get; } = [];
    public List<DemandeReleveV1> Demandes { get; } = [];
    public Dictionary<(Guid, int, int), byte[]> Morceaux { get; } = [];
    public List<LotEvenementsV1> Lots { get; } = [];
    public Dictionary<Type, (string Statut, string? Code)> Reponses { get; } = [];
    public Func<EvenementRelaisV1, DonneesActivationV1?>? Donnees { get; set; }
    public Exception? Panne { get; set; }
    public int Telechargements { get; private set; }

    public Task<ReponseReleveV1> ReleverAsync(DemandeReleveV1 demande, CancellationToken ct)
    {
        if (Panne is { } p) throw p;
        Demandes.Add(demande);
        var elements = AReleverUneFois.Where(e => !demande.Accuses.Contains(e.Id)).ToList();
        return Task.FromResult(new ReponseReleveV1(SignatureRelais.Format, elements, false));
    }

    public Task<byte[]?> MorceauAsync(Guid ordonnance, int ordre, int n, CancellationToken ct)
    {
        Telechargements++;
        return Task.FromResult(Morceaux.TryGetValue((ordonnance, ordre, n), out var m) ? m : null);
    }

    public Task<ReponseEvenementsV1> EvenementsAsync(LotEvenementsV1 lot, CancellationToken ct)
    {
        if (Panne is { } p) throw p;
        Lots.Add(lot);
        var resultats = lot.Evenements.Select(e =>
        {
            var (statut, code) = Reponses.TryGetValue(e.GetType(), out var r) ? r : ("ok", null);
            return new ResultatEvenementV1(e.Id, statut, statut == "ok" ? null : code, statut == "ok" ? Donnees?.Invoke(e) : null);
        }).ToList();
        return Task.FromResult(new ReponseEvenementsV1(SignatureRelais.Format, resultats));
    }

    public Task SanteAsync(CancellationToken ct) => Task.CompletedTask;

    public Dictionary<(Guid, int), byte[]> MorceauxDemande { get; } = [];

    public Task<byte[]?> MorceauDemandeAsync(Guid demande, int n, CancellationToken ct)
    {
        Telechargements++;
        return Task.FromResult(MorceauxDemande.TryGetValue((demande, n), out var m) ? m : null);
    }

    public IEnumerable<T> Evenements<T>() where T : EvenementRelaisV1 => Lots.SelectMany(l => l.Evenements).OfType<T>();
    /// <summary>Événements métier, sans les limites d'envoi que le relais remet à chaque cycle (script 098).</summary>
    public List<EvenementRelaisV1> Metier => Lots.SelectMany(l => l.Evenements).Where(e => e is not EvenementLimitesV1 and not EvenementInterrupteurV1).ToList();
}

/// <summary>Base centrale simulée : files, vues et appels enregistrés.</summary>
internal sealed class FauxDepotPatient : IDepotRelaisPatient
{
    public bool Ouvert { get; set; } = true;
    public List<LigneRelais> File { get; } = [];
    public Dictionary<Guid, string> Vues { get; } = [];
    public List<long> Accuses { get; } = [];
    public List<string> Appels { get; } = [];
    public string StatutRecevoir { get; set; } = "ok";
    public Dictionary<(string, string), Guid> Dossiers { get; } = [];
    public Dictionary<long, Guid> References { get; } = [];
    public List<(long Activation, string Resultat)> Activations { get; } = [];
    public List<OfficineAdherenteV1> Officines { get; } = [];
    public (string Reference, string Pseudonyme, string Prenom, string Langue, Guid[] Officines, string[] Cles, byte[][] Enveloppes, int Avertissement, Guid? Origine)? Recu { get; private set; }

    public Task<bool> ServiceOuvertAsync(CancellationToken ct) => Task.FromResult(Ouvert);
    public Task<IReadOnlyList<LigneRelais>> ProchainsAsync(int max, CancellationToken ct) => Task.FromResult<IReadOnlyList<LigneRelais>>(File.Where(l => !Accuses.Contains(l.Id)).Take(max).ToList());
    public Task<int> AccuserAsync(IReadOnlyCollection<long> ids, CancellationToken ct) { Accuses.AddRange(ids); return Task.FromResult(ids.Count); }

    public Task<ResultatReception> RecevoirAsync(string reference, string pseudonyme, string prenom, string langue, Guid[] officines, string[] cleIds, byte[][] enveloppes, int avertissement,
        Guid? origine, CancellationToken ct)
    {
        Recu = (reference, pseudonyme, prenom, langue, officines, cleIds, enveloppes, avertissement, origine);
        Appels.Add("recevoir");
        return Task.FromResult(new ResultatReception(StatutRecevoir, StatutRecevoir == "ok" ? Guid.NewGuid() : null));
    }

    public Task<Guid?> DossierParRefAsync(string pseudonyme, string reference, CancellationToken ct) => Task.FromResult(Dossiers.TryGetValue((pseudonyme, reference), out var d) ? d : (Guid?)null);
    public Task<string> AnnulerAsync(string pseudonyme, Guid dossier, CancellationToken ct) { Appels.Add("annuler"); return Task.FromResult("ok"); }
    public Task<string> AccordPropositionAsync(string pseudonyme, Guid dossier, bool accepte, CancellationToken ct) { Appels.Add("accord:" + accepte); return Task.FromResult("ok"); }
    public Task<string> AjouterOfficineAsync(string pseudonyme, Guid dossier, Guid officine, CancellationToken ct) { Appels.Add("ajout:" + officine); return Task.FromResult("ok"); }
    public Task<string> DeposerRecoursAsync(Guid reference, string pseudonyme, string decision, string? texte, CancellationToken ct) { Appels.Add("recours:" + decision); return Task.FromResult("ok"); }
    public Task<int> CompteSupprimeAsync(string pseudonyme, CancellationToken ct) { Appels.Add("compte_supprime"); return Task.FromResult(2); }
    public Task ResultatActivationAsync(long activation, string resultat, CancellationToken ct) { Activations.Add((activation, resultat)); return Task.CompletedTask; }
    public Task<string?> VueAsync(Guid dossier, CancellationToken ct) => Task.FromResult(Vues.TryGetValue(dossier, out var v) ? v : null);
    public Task<Guid?> RecoursReferenceAsync(long recours, CancellationToken ct) => Task.FromResult(References.TryGetValue(recours, out var r) ? r : (Guid?)null);
    public Task<IReadOnlyList<OfficineAdherenteV1>> AnnuaireAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<OfficineAdherenteV1>>(Officines.ToList());
    public (int ActivesMax, int JourMax) Limites { get; set; } = (3, 10);
    public Task<(int ActivesMax, int JourMax)> LimitesAsync(CancellationToken ct) => Task.FromResult(Limites);
    public Task<IReadOnlyList<(string Action, int Nombre)>> MinuteursAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<(string, int)>>([("choix_sans_reponse", 1), ("erreurs", 0)]);
    public Task<IReadOnlyList<(string Element, long Nombre)>> PurgerAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<(string, long)>>([("dossiers", 0)]);

    public string StatutDemande { get; set; } = "ok";
    public (Guid Id, Guid Lien, string Formule, string Champs, string CleId, byte[] Enveloppe, string Empreinte)? DemandeRecue { get; private set; }
    public List<Guid> LiensBloques { get; } = [];
    public DateTimeOffset? DemandeRecueLe { get; private set; }

    public Task<string> DemandeRecevoirAsync(Guid id, Guid lien, string formule, string champsJson, string version, string cleId, byte[] enveloppe, string empreinte,
        DateTimeOffset recueLe, CancellationToken ct)
    {
        DemandeRecue = (id, lien, formule, champsJson, cleId, enveloppe, empreinte);
        DemandeRecueLe = recueLe;
        Appels.Add("demande");
        return Task.FromResult(StatutDemande);
    }

    public Task<string> DemandeLienBloqueAsync(Guid lien, CancellationToken ct) { LiensBloques.Add(lien); return Task.FromResult("ok"); }
}

/// <summary>Relais du central vers le service patient (lot C5) : relève, événements, annuaire, activation, sur un service patient et une base simulés.</summary>
public sealed class RelaisPatientTests
{
    private const string Pseudo = "0123456789abcdef0123456789abcdef";
    private static readonly Guid OfficineA = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    private static readonly Guid OfficineB = Guid.Parse("a0000000-0000-0000-0000-000000000002");

    private static OptionsRelaisPatient Options() => new() { Adresse = "https://127.0.0.1:5099" };

    private static (ServiceRelaisPatient Service, FauxServicePatient Patient, FauxDepotPatient Depot, HorlogePatient Horloge) Monde(OptionsRelaisPatient? o = null)
    {
        var patient = new FauxServicePatient();
        var depot = new FauxDepotPatient();
        var horloge = new HorlogePatient(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
        var service = new ServiceRelaisPatient(o ?? Options(), depot, patient, horloge, NullLogger<ServiceRelaisPatient>.Instance);
        // Le moteur envoie l'annuaire dès le démarrage (annuaire vide ici) : les essais partent d'un service patient qui l'a déjà reçu
        service.AnnuaireSiBesoinAsync(true, default).GetAwaiter().GetResult();
        patient.Lots.Clear();
        return (service, patient, depot, horloge);
    }

    /// <summary>Enveloppe d'essai : version 1, identifiant de clé de l'officine (8 octets), puis du contenu quelconque (le central ne déchiffre jamais).</summary>
    private static byte[] Enveloppe(byte[] cleId, int taille = 300)
    {
        var e = new byte[taille];
        RandomNumberGenerator.Fill(e);
        e[0] = 1;
        cleId.CopyTo(e, 1);
        return e;
    }

    private static ChoixEnveloppeV1 Choix(int ordre, Guid officine, byte[] enveloppe, int morceaux) =>
        new(ordre, officine.ToString("D"), enveloppe.Length, morceaux, Convert.ToHexStringLower(SHA256.HashData(enveloppe)));

    private static void Servir(FauxServicePatient patient, Guid ordonnance, int ordre, byte[] enveloppe, int morceaux)
    {
        var taille = (enveloppe.Length + morceaux - 1) / morceaux;
        for (var n = 0; n < morceaux; n++) patient.Morceaux[(ordonnance, ordre, n)] = enveloppe.Skip(n * taille).Take(taille).ToArray();
    }

    private static ElementOrdonnanceV1 Ordonnance(long id, Guid ordonnance, params ChoixEnveloppeV1[] choix) =>
        new(id, ordonnance, Pseudo, "Fatima", "fr", DateTimeOffset.UtcNow, 2, null, "2026-12-04-1", "2026-12-04-3", choix.ToList());

    private static LigneRelais Ligne(long id, string type, Guid? dossier, string? pseudo, string charge) =>
        new(id, dossier, pseudo, type, JsonDocument.Parse(charge).RootElement.Clone(), new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero), 1);

    private static readonly byte[] CleUn = Convert.FromHexString("00112233445566aa");

    // ------------------------------------------------------------------------------------------------------------ relève

    [Fact]
    public async Task L_etat_de_l_interrupteur_part_au_changement_et_pas_a_chaque_cycle()
    {
        // « go fermeture qarib » (2026-12-08) : l'éditeur coupe l'interrupteur au central ; le service patient le sait au passage suivant
        var (service, patient, depot, _) = Monde();
        await service.PasserAsync(default);
        Assert.True(Assert.Single(patient.Evenements<EvenementInterrupteurV1>()).EnvoisOuverts);
        await service.PasserAsync(default);
        Assert.Single(patient.Evenements<EvenementInterrupteurV1>());   // inchangé : rien de plus
        depot.Ouvert = false;
        await service.PasserAsync(default);
        Assert.False(patient.Evenements<EvenementInterrupteurV1>().Last().EnvoisOuverts);
        depot.Ouvert = true;
        await service.PasserAsync(default);
        Assert.Equal([true, false, true], patient.Evenements<EvenementInterrupteurV1>().Select(e => e.EnvoisOuverts));
    }

    [Fact]
    public async Task Les_limites_d_envoi_partent_au_changement_et_pas_a_chaque_cycle()
    {
        // Script 098 : limites réglées par l'éditeur, remises au service patient quand elles changent (et au battement)
        var (service, patient, depot, _) = Monde();
        depot.Limites = (5, 12);
        await service.PasserAsync(default);
        var l = Assert.Single(patient.Evenements<EvenementLimitesV1>());
        Assert.Equal((5, 12), (l.OrdonnancesActivesMax, l.OrdonnancesJourMax));
        await service.PasserAsync(default);
        Assert.Single(patient.Evenements<EvenementLimitesV1>());   // inchangées : rien de plus
        depot.Limites = (1, 50);
        await service.PasserAsync(default);
        Assert.Equal((1, 50), patient.Evenements<EvenementLimitesV1>().Select(e => (e.OrdonnancesActivesMax, e.OrdonnancesJourMax)).Last());
    }

    [Fact]
    public async Task Une_ordonnance_relevee_est_telechargee_verifiee_rangee_puis_accusee_a_la_releve_suivante()
    {
        var (service, patient, depot, _) = Monde();
        var ordonnance = Guid.NewGuid();
        var cleB = Convert.FromHexString("ffeeddccbbaa9988");
        var envA = Enveloppe(CleUn, 301);
        var envB = Enveloppe(cleB, 250);
        Servir(patient, ordonnance, 1, envA, 3);
        Servir(patient, ordonnance, 2, envB, 1);
        patient.AReleverUneFois.Add(Ordonnance(41, ordonnance, Choix(1, OfficineA, envA, 3), Choix(2, OfficineB, envB, 1)));

        var bilan = await service.PasserAsync(default);
        Assert.Equal(1, bilan.Releves);
        var r = depot.Recu!.Value;
        Assert.Equal(ordonnance.ToString("D"), r.Reference);
        Assert.Equal((Pseudo, "Fatima", "fr"), (r.Pseudonyme, r.Prenom, r.Langue));
        Assert.Equal([OfficineA, OfficineB], r.Officines);
        Assert.Equal(["00112233445566aa", "ffeeddccbbaa9988"], r.Cles);   // identifiant de clé lu dans l'en-tête de chaque enveloppe
        Assert.Equal(envA, r.Enveloppes[0]);
        Assert.Equal(envB, r.Enveloppes[1]);
        Assert.Equal(3, r.Avertissement);                                // « 2026-12-04-3 » : dernier nombre de la version
        Assert.Null(r.Origine);
        Assert.Empty(patient.Demandes[0].Accuses);

        await service.PasserAsync(default);
        Assert.Equal([41L], patient.Demandes[1].Accuses);                // accusé APRÈS le rangement : le service efface alors ses morceaux
    }

    [Fact]
    public async Task Une_enveloppe_alteree_est_refusee_sans_etre_rangee_et_le_patient_voit_l_ordonnance_annulee()
    {
        var (service, patient, depot, _) = Monde();
        var ordonnance = Guid.NewGuid();
        var env = Enveloppe(CleUn);
        Servir(patient, ordonnance, 1, env, 1);
        patient.Morceaux[(ordonnance, 1, 0)][50] ^= 0xFF;                  // un octet change en route
        patient.AReleverUneFois.Add(Ordonnance(7, ordonnance, Choix(1, OfficineA, env, 1)));

        await service.PasserAsync(default);
        Assert.Empty(depot.Appels);
        var vue = Assert.Single(patient.Evenements<EvenementDossierV1>()).Vue;
        Assert.Equal((ordonnance, EtatsDossierV1.Annule), (vue.OrdonnanceId, vue.Etat));
        await service.PasserAsync(default);
        Assert.Contains(7L, patient.Demandes[^1].Accuses);                // refus définitif : accusé, jamais repris
    }

    [Fact]
    public async Task Une_enveloppe_qui_n_est_pas_de_version_1_ou_de_mauvaise_forme_est_refusee()
    {
        var (service, patient, depot, _) = Monde();
        var ordonnance = Guid.NewGuid();
        var env = Enveloppe(CleUn);
        env[0] = 2;
        Servir(patient, ordonnance, 1, env, 1);
        patient.AReleverUneFois.Add(Ordonnance(8, ordonnance, Choix(1, OfficineA, env, 1)));
        var mauvaisOrdre = Guid.NewGuid();
        var env2 = Enveloppe(CleUn);
        Servir(patient, mauvaisOrdre, 1, env2, 1);
        patient.AReleverUneFois.Add(Ordonnance(9, mauvaisOrdre, Choix(2, OfficineA, env2, 1)));   // l'ordre doit commencer à 1

        await service.PasserAsync(default);
        Assert.Empty(depot.Appels);
        Assert.Equal(2, patient.Evenements<EvenementDossierV1>().Count(e => e.Vue.Etat == EtatsDossierV1.Annule));
    }

    [Fact]
    public async Task Service_ferme_l_ordonnance_reste_chez_le_service_patient_sans_telechargement()
    {
        var (service, patient, depot, _) = Monde();
        depot.Ouvert = false;
        var ordonnance = Guid.NewGuid();
        var env = Enveloppe(CleUn);
        Servir(patient, ordonnance, 1, env, 1);
        patient.AReleverUneFois.Add(Ordonnance(5, ordonnance, Choix(1, OfficineA, env, 1)));
        await service.PasserAsync(default);
        await service.PasserAsync(default);
        Assert.Equal(0, patient.Telechargements);
        Assert.Empty(depot.Appels);
        Assert.All(patient.Demandes, d => Assert.Empty(d.Accuses));      // jamais accusée : le service patient la rend à la relève suivante
        depot.Ouvert = true;
        await service.PasserAsync(default);
        Assert.Equal(["recevoir"], depot.Appels);
    }

    [Theory]
    [InlineData("compte_suspendu")]
    [InlineData("compte_clos")]
    [InlineData("officine_inactive")]
    [InlineData("renvoi_refuse")]
    public async Task Un_refus_du_central_annule_l_ordonnance_chez_le_patient(string statut)
    {
        var (service, patient, depot, _) = Monde();
        depot.StatutRecevoir = statut;
        var ordonnance = Guid.NewGuid();
        var env = Enveloppe(CleUn);
        Servir(patient, ordonnance, 1, env, 1);
        patient.AReleverUneFois.Add(Ordonnance(6, ordonnance, Choix(1, OfficineA, env, 1)));
        await service.PasserAsync(default);
        Assert.Equal(EtatsDossierV1.Annule, Assert.Single(patient.Evenements<EvenementDossierV1>()).Vue.Etat);
    }

    [Fact]
    public async Task Une_ordonnance_annulee_ou_effacee_pendant_le_telechargement_est_accusee_sans_etre_rangee()
    {
        var (service, patient, depot, _) = Monde();
        var ordonnance = Guid.NewGuid();
        var env = Enveloppe(CleUn);
        patient.AReleverUneFois.Add(Ordonnance(3, ordonnance, Choix(1, OfficineA, env, 1)));   // aucun morceau servi : 404
        await service.PasserAsync(default);
        await service.PasserAsync(default);
        Assert.Empty(depot.Appels);
        Assert.Contains(3L, patient.Demandes[1].Accuses);
    }

    [Fact]
    public async Task Un_renvoi_apres_illisible_retrouve_le_dossier_d_origine_ou_est_refuse()
    {
        var (service, patient, depot, _) = Monde();
        var origine = Guid.NewGuid();
        var dossierOrigine = Guid.NewGuid();
        depot.Dossiers[(Pseudo, origine.ToString("D"))] = dossierOrigine;
        var ordonnance = Guid.NewGuid();
        var env = Enveloppe(CleUn);
        Servir(patient, ordonnance, 1, env, 1);
        patient.AReleverUneFois.Add(Ordonnance(11, ordonnance, Choix(1, OfficineA, env, 1)) with { RenvoiDe = origine });
        await service.PasserAsync(default);
        Assert.Equal(dossierOrigine, depot.Recu!.Value.Origine);

        var (service2, patient2, depot2, _) = Monde();
        Servir(patient2, ordonnance, 1, env, 1);
        patient2.AReleverUneFois.Add(Ordonnance(12, ordonnance, Choix(1, OfficineA, env, 1)) with { RenvoiDe = Guid.NewGuid() });
        await service2.PasserAsync(default);
        Assert.Empty(depot2.Appels);                                      // renvoi d'un dossier inconnu du central : refusé
        Assert.Equal(EtatsDossierV1.Annule, Assert.Single(patient2.Evenements<EvenementDossierV1>()).Vue.Etat);
    }

    [Fact]
    public async Task Annulation_proposition_ajout_recours_et_compte_supprime_sont_appliques_puis_accuses()
    {
        var (service, patient, depot, _) = Monde();
        var o = Guid.NewGuid();
        var dossier = Guid.NewGuid();
        depot.Dossiers[(Pseudo, o.ToString("D"))] = dossier;
        patient.AReleverUneFois.AddRange(
        [
            new ElementAnnulationV1(1, o, Pseudo),
            new ElementReponsePropositionV1(2, o, Pseudo, true, false),
            new ElementAjoutOfficineV1(3, o, Pseudo, OfficineB.ToString("D")),
            new ElementRecoursV1(4, Guid.NewGuid(), Pseudo, "suspension", DateTimeOffset.UtcNow, "texte"),
            new ElementCompteSupprimeV1(5, Pseudo, [o]),
            new ElementAnnulationV1(6, Guid.NewGuid(), Pseudo),            // dossier inconnu du central : rien à faire, accusé
        ]);
        await service.PasserAsync(default);
        Assert.Equal(["annuler", "accord:True", $"ajout:{OfficineB}", "recours:suspension", "compte_supprime"], depot.Appels);
        await service.PasserAsync(default);
        Assert.Equal([1L, 2, 3, 4, 5, 6], patient.Demandes[1].Accuses.Order());
    }

    [Fact]
    public async Task Un_pseudonyme_invalide_n_atteint_jamais_la_base()
    {
        var (service, patient, depot, _) = Monde();
        patient.AReleverUneFois.AddRange([new ElementCompteSupprimeV1(1, "pas un pseudonyme", []), new ElementRecoursV1(2, Guid.NewGuid(), "x'; DROP TABLE", "cloture", DateTimeOffset.UtcNow, null)]);
        await service.PasserAsync(default);
        Assert.Empty(depot.Appels);
    }

    [Fact]
    public async Task Une_panne_du_service_ne_perd_aucun_accuse()
    {
        var (service, patient, _, _) = Monde();
        patient.AReleverUneFois.Add(new ElementAnnulationV1(1, Guid.NewGuid(), Pseudo));
        await service.PasserAsync(default);
        patient.Panne = new RelaisPatientException(0, "HttpRequestException");
        await Assert.ThrowsAsync<RelaisPatientException>(() => service.PasserAsync(default));
        patient.Panne = null;
        await service.PasserAsync(default);
        Assert.Equal([1L], patient.Demandes[1].Accuses);                  // l'accusé de la relève réussie part à la première relève qui suit la panne
    }

    // ------------------------------------------------------------------------------------------------------------ événements

    private static string Vue(Guid ordonnance, string etat, string reservations = "[]", string manquants = "[]", string proposition = "null", string motif = "null", string choix = "null") =>
        $$"""{"ref":"{{ordonnance:D}}","etat":"{{etat}}","choixCourant":{{choix}},"motif":{{motif}},"reservations":{{reservations}},"manquants":{{manquants}},"proposition":{{proposition}}}""";

    [Fact]
    public async Task Le_code_en_clair_part_une_seule_fois_avec_la_vue_du_dossier_et_la_ligne_code_n_est_pas_accusee_seule()
    {
        var (service, patient, depot, _) = Monde();
        var dossier = Guid.NewGuid();
        var ordonnance = Guid.NewGuid();
        var reservation = Guid.NewGuid();
        depot.Vues[dossier] = Vue(ordonnance, "complement_en_proposition",
            $$"""[{"reservationId":"{{reservation}}","officineId":"{{OfficineA}}","rang":1,"limiteLe":"2026-12-05T10:00:00+00:00","lignes":[{"nom":"Médicament A","quantite":2,"prix":100.00}]}]""",
            """[{"nom":"Sans clé","quantite":1,"statut":"a_voir_comptoir"}]""", choix: "1");
        // Une ligne « code » seule (sa vue viendra au lot suivant) : jamais accusée, le code en clair ne reviendrait pas
        depot.File.Add(Ligne(10, "code", dossier, Pseudo, $$"""{"dossier":"{{dossier}}","reservation":"{{reservation}}","officine":"{{OfficineA}}","code":"K7M2Q9XA"}"""));
        await service.PasserAsync(default);
        Assert.Empty(patient.Metier);
        Assert.Empty(depot.Accuses);

        depot.File.Add(Ligne(11, "dossier", dossier, Pseudo, "{}"));
        await service.PasserAsync(default);
        var vue = Assert.Single(patient.Evenements<EvenementDossierV1>()).Vue;
        Assert.Equal((ordonnance, 11L, "complement_en_proposition", 1), (vue.OrdonnanceId, vue.Version, vue.Etat, vue.ChoixCourant));
        var r = Assert.Single(vue.Reservations);
        Assert.Equal((OfficineA.ToString("D"), 1, "K7M2Q9XA"), (r.OfficineId, r.Rang, r.Code));
        Assert.Equal(new LigneVueV1("Médicament A", 2, 100m), Assert.Single(r.Lignes));
        Assert.Equal(new ManquantVueV1("Sans clé", 1, "a_voir_comptoir"), Assert.Single(vue.Manquants));
        Assert.Equal([10L, 11L], depot.Accuses.Order());                  // la ligne « code » et la ligne « dossier » sont accusées ensemble
    }

    [Fact]
    public async Task Une_vue_sans_code_connu_part_avec_un_code_vide_que_le_service_complete_avec_celui_qu_il_a()
    {
        var (service, patient, depot, _) = Monde();
        var dossier = Guid.NewGuid();
        var reservation = Guid.NewGuid();
        depot.Vues[dossier] = Vue(Guid.NewGuid(), "retire",
            $$"""[{"reservationId":"{{reservation}}","officineId":"{{OfficineA}}","rang":1,"limiteLe":"2026-12-05T10:00:00+00:00","lignes":[{"nom":"Médicament A","quantite":2,"prix":100.00}]}]""");
        depot.File.Add(Ligne(12, "dossier", dossier, Pseudo, "{}"));
        await service.PasserAsync(default);
        Assert.Equal("", Assert.Single(Assert.Single(patient.Evenements<EvenementDossierV1>()).Vue.Reservations).Code);
    }

    [Fact]
    public async Task Plusieurs_lignes_dossier_du_meme_dossier_ne_donnent_qu_un_evenement_avec_la_derniere_version()
    {
        var (service, patient, depot, _) = Monde();
        var dossier = Guid.NewGuid();
        depot.Vues[dossier] = Vue(Guid.NewGuid(), "chez_choix_2", choix: "2");
        foreach (var id in new long[] { 20, 21, 22 }) depot.File.Add(Ligne(id, "dossier", dossier, Pseudo, "{}"));
        await service.PasserAsync(default);
        var vue = Assert.Single(patient.Evenements<EvenementDossierV1>()).Vue;
        Assert.Equal((22L, "chez_choix_2"), (vue.Version, vue.Etat));
        Assert.Equal([20L, 21, 22], depot.Accuses.Order());
    }

    [Fact]
    public async Task L_identifiant_d_evenement_est_stable_et_un_dossier_efface_est_simplement_accuse()
    {
        var (service, patient, depot, _) = Monde();
        var dossier = Guid.NewGuid();
        var absent = Guid.NewGuid();
        depot.Vues[dossier] = Vue(Guid.NewGuid(), "reserve");
        depot.File.Add(Ligne(30, "dossier", dossier, Pseudo, "{}"));
        depot.File.Add(Ligne(31, "dossier", absent, Pseudo, "{}"));        // dossier déjà purgé
        await service.PasserAsync(default);
        var evenement = Assert.Single(patient.Evenements<EvenementDossierV1>());
        Assert.Equal(ServiceRelaisPatient.GuidDepuis(30, 'D'), evenement.Id);
        Assert.NotEqual(ServiceRelaisPatient.GuidDepuis(30, 'D'), ServiceRelaisPatient.GuidDepuis(31, 'D'));
        Assert.NotEqual(ServiceRelaisPatient.GuidDepuis(30, 'D'), ServiceRelaisPatient.GuidDepuis(30, 'R'));
        Assert.Equal([30L, 31], depot.Accuses.Order());
    }

    [Fact]
    public async Task Messages_refus_sanctions_et_effacements_sont_traduits_en_evenements_du_contrat()
    {
        var (service, patient, depot, _) = Monde();
        var dossier = Guid.NewGuid();
        var ordonnance = Guid.NewGuid();
        depot.Vues[dossier] = Vue(ordonnance, "refuse_psychotrope", motif: "\"psychotrope_sensible\"");
        depot.File.AddRange(
        [
            Ligne(40, "message", dossier, Pseudo, """{"code":"refus_psychotrope_sensible","compte":true}"""),
            Ligne(41, "message", dossier, Pseudo, """{"code":"refus_illisible","compte":false,"renvoiPossible":true}"""),
            Ligne(42, "message", null, Pseudo, """{"code":"refus_rappel","restants":2}"""),                    // le service compte lui-même
            Ligne(43, "message", dossier, Pseudo, """{"code":"sans_reponse"}"""),
            Ligne(44, "sanction", null, Pseudo, """{"type":"suspension_signalement","fin":null}"""),
            Ligne(45, "sanction", null, Pseudo, """{"type":"blocage_signalement","fin":"2028-12-04T00:00:00+00:00"}"""),
            Ligne(46, "sanction", null, Pseudo, """{"type":"cloture","fin":"2027-12-04T00:00:00+00:00"}"""),  // le service ferme lui-même
            Ligne(47, "sanction_levee", null, Pseudo, """{"type":"suspension_signalement"}"""),
            Ligne(48, "effacement", dossier, Pseudo, $$"""{"dossier":"{{dossier}}","motif":"refus"}"""),
        ]);
        await service.PasserAsync(default);
        var refus = patient.Evenements<EvenementRefusV1>().ToList();
        Assert.Equal(["psychotrope_sensible", "illisible"], refus.Select(r => r.Motif));
        Assert.All(refus, r => Assert.Equal(Pseudo, r.Pseudonyme));
        Assert.Single(patient.Evenements<EvenementSuspensionV1>());
        Assert.Single(patient.Evenements<EvenementSignalementConfirmeV1>());
        Assert.Single(patient.Evenements<EvenementRetablissementV1>());
        var effacement = Assert.Single(patient.Evenements<EvenementEffacementV1>());
        Assert.Equal((ordonnance, "refus"), (effacement.OrdonnanceId, effacement.Motif));
        Assert.Equal(6, patient.Metier.Count);      // 2 refus, suspension, blocage, rétablissement, effacement ; rappel, sans_reponse et clôture : rien à dire
        Assert.Equal(Enumerable.Range(40, 9).Select(i => (long)i), depot.Accuses.Order());
    }

    [Fact]
    public async Task Une_reponse_de_recours_porte_l_identifiant_donne_par_le_service_patient()
    {
        var (service, patient, depot, _) = Monde();
        var reference = Guid.NewGuid();
        depot.References[77] = reference;
        depot.File.Add(Ligne(50, "recours", null, Pseudo, """{"recours":77,"decision":"accepte","reponse":"Recours accepté après vérification."}"""));
        depot.File.Add(Ligne(51, "recours", null, Pseudo, """{"recours":78,"decision":"rejete","reponse":"Recours inconnu du service."}"""));   // sans référence : rien à dire
        await service.PasserAsync(default);
        var e = Assert.Single(patient.Evenements<EvenementRecoursReponseV1>());
        Assert.Equal((reference, true, "Recours accepté après vérification."), (e.RecoursId, e.Accepte, e.Texte));
        Assert.Equal([50L, 51], depot.Accuses.Order());
    }

    [Fact]
    public async Task Un_evenement_refuse_par_le_service_est_journalise_accuse_et_compte_sans_bloquer_la_file()
    {
        var (service, patient, depot, _) = Monde();
        patient.Reponses[typeof(EvenementSuspensionV1)] = ("refuse", "compte_inconnu");
        depot.File.Add(Ligne(60, "sanction", null, Pseudo, """{"type":"suspension_signalement"}"""));
        var bilan = await service.PasserAsync(default);
        Assert.Equal((1, 1), (bilan.Evenements, bilan.Refuses));
        Assert.Equal([60L], depot.Accuses);
    }

    [Fact]
    public async Task Un_evenement_non_remis_n_est_pas_accuse_et_reste_dans_la_file()
    {
        var (service, patient, depot, _) = Monde();
        depot.File.Add(Ligne(70, "sanction", null, Pseudo, """{"type":"suspension_signalement"}"""));
        patient.Panne = new RelaisPatientException(503, "service_ferme");
        await Assert.ThrowsAsync<RelaisPatientException>(() => service.PasserAsync(default));
        Assert.Empty(depot.Accuses);
    }

    // ------------------------------------------------------------------------------------------------------------ activation

    private static string Activation(int id, string jeton) => $$"""{"activation":{{id}},"jeton":"{{jeton}}","officine":"{{OfficineA}}"}""";

    [Fact]
    public async Task La_confirmation_d_activation_part_avec_le_jeton_et_son_resultat_revient_au_central()
    {
        var (service, patient, depot, _) = Monde();
        depot.File.Add(Ligne(80, "activation", null, null, Activation(12, "AAAAAAAAAAAAAAAAAAAAAA")));
        depot.File.Add(Ligne(81, "activation", null, null, Activation(13, "BBBBBBBBBBBBBBBBBBBBBB")));
        await service.PasserAsync(default);
        Assert.Equal(["AAAAAAAAAAAAAAAAAAAAAA", "BBBBBBBBBBBBBBBBBBBBBB"], patient.Evenements<EvenementActivationConfirmerV1>().Select(e => e.Code));
        Assert.All(patient.Evenements<EvenementActivationConfirmerV1>(), e => Assert.Equal(OfficineA.ToString("D"), e.OfficineRef));
        Assert.Equal([(12L, "actif"), (13L, "actif")], depot.Activations);
        Assert.Equal("ok", service.ResultatActivation(12));

        var (s2, p2, d2, _) = Monde();
        d2.File.Add(Ligne(90, "activation", null, null, Activation(20, "AAAAAAAAAAAAAAAAAAAAAA")));
        p2.Reponses[typeof(EvenementActivationConfirmerV1)] = ("refuse", "code_expire");
        await s2.PasserAsync(default);
        Assert.Equal([(20L, "expire")], d2.Activations);
        Assert.Equal("code_expire", s2.ResultatActivation(20));

        var (s3, p3, d3, _) = Monde();
        d3.File.Add(Ligne(91, "activation", null, null, Activation(21, "AAAAAAAAAAAAAAAAAAAAAA")));
        p3.Reponses[typeof(EvenementActivationConfirmerV1)] = ("refuse", "code_utilise");
        await s3.PasserAsync(default);
        Assert.Equal([(21L, "refuse")], d3.Activations);
        Assert.Equal("code_utilise", s3.ResultatActivation(21));
        Assert.Null(s3.ResultatActivation(999));
    }

    [Fact]
    public async Task Une_ligne_d_activation_sans_jeton_est_simplement_accusee()
    {
        var (service, patient, depot, _) = Monde();
        depot.File.Add(Ligne(100, "activation", null, null, "{}"));       // jeton déjà vidé (accusé perdu)
        await service.PasserAsync(default);
        Assert.Empty(patient.Metier);
        Assert.Equal([100L], depot.Accuses);
    }

    [Fact]
    public async Task La_lecture_du_QR_rend_le_prenom_et_les_4_derniers_chiffres_ou_le_code_du_refus()
    {
        var (service, patient, _, _) = Monde();
        patient.Donnees = e => e is EvenementActivationResumeV1 ? new DonneesActivationV1("ps", "Fatima", "4521", "fr") : null;
        var (statut, prenom, quatre) = await service.ActivationResumeAsync("AAAAAAAAAAAAAAAAAAAAAA", default);
        Assert.Equal(("ok", "Fatima", "4521"), (statut, prenom, quatre));
        Assert.Equal("AAAAAAAAAAAAAAAAAAAAAA", Assert.Single(patient.Evenements<EvenementActivationResumeV1>()).Code);

        patient.Reponses[typeof(EvenementActivationResumeV1)] = ("refuse", "code_inconnu");
        Assert.Equal(("code_inconnu", null, null), await service.ActivationResumeAsync("ZZZZZZZZZZZZZZZZZZZZZZ", default));
    }

    // ------------------------------------------------------------------------------------------------------------ annuaire

    private static OfficineAdherenteV1 Officine(Guid id, string nom = "Pharmacie A", string? cle = null) =>
        new(id.ToString("D"), nom, "5 rue d'essai", 557, "Bab El Oued", "باب الوادي", "16", "Alger", "الجزائر", cle ?? new string('A', 87));

    [Fact]
    public async Task L_annuaire_est_envoye_s_il_change_ou_au_battement_et_les_officines_invalides_sont_ecartees()
    {
        var (service, patient, depot, horloge) = Monde();
        depot.Officines.Add(Officine(OfficineA));
        depot.Officines.Add(Officine(OfficineB, nom: new string('x', 130)));            // nom trop long : écartée, le service refuserait tout l'annuaire
        depot.Officines.Add(Officine(Guid.NewGuid(), cle: "trop courte"));
        Assert.True(await service.AnnuaireSiBesoinAsync(true, default));
        var envoi = Assert.Single(patient.Evenements<EvenementOfficinesV1>());
        var o = Assert.Single(envoi.Officines);
        Assert.Equal((OfficineA.ToString("D"), "16", "Alger"), (o.Id, o.WilayaCode, o.WilayaNom));

        Assert.False(await service.AnnuaireSiBesoinAsync(false, default));              // pas encore le prochain contrôle
        horloge.Avancer(TimeSpan.FromMinutes(6));
        Assert.False(await service.AnnuaireSiBesoinAsync(false, default));              // rien n'a changé, pas de battement
        depot.Officines.Add(Officine(Guid.NewGuid(), "Pharmacie C"));
        horloge.Avancer(TimeSpan.FromMinutes(6));
        Assert.True(await service.AnnuaireSiBesoinAsync(false, default));               // changement
        Assert.Equal(2, patient.Evenements<EvenementOfficinesV1>().Count());
        horloge.Avancer(TimeSpan.FromMinutes(61));
        Assert.True(await service.AnnuaireSiBesoinAsync(false, default));               // battement
        Assert.Equal(3, patient.Evenements<EvenementOfficinesV1>().Count());
    }

    [Fact]
    public async Task Un_annuaire_refuse_par_le_service_sera_renvoye_au_controle_suivant()
    {
        var (service, patient, depot, horloge) = Monde();
        depot.Officines.Add(Officine(OfficineA));
        patient.Reponses[typeof(EvenementOfficinesV1)] = ("refuse", "officines_invalides");
        Assert.False(await service.AnnuaireSiBesoinAsync(true, default));
        patient.Reponses.Clear();
        horloge.Avancer(TimeSpan.FromMinutes(6));
        Assert.True(await service.AnnuaireSiBesoinAsync(false, default));
    }

    [Fact]
    public async Task Un_service_ferme_donne_un_annuaire_vide_qui_desactive_les_officines_chez_le_service_patient()
    {
        var (service, patient, _, _) = Monde();
        Assert.True(await service.AnnuaireSiBesoinAsync(true, default));
        Assert.Empty(Assert.Single(patient.Evenements<EvenementOfficinesV1>()).Officines);
    }

    // ------------------------------------------------------------------------------------------------------------ petites règles

    [Theory]
    [InlineData("2026-12-04-1", 1)]
    [InlineData("2026-12-04-3", 3)]
    [InlineData("12", 12)]
    [InlineData("n'importe quoi", 1)]
    [InlineData("2026-12-04-0", 1)]
    [InlineData(null, 1)]
    public void Le_numero_de_version_de_l_avertissement_est_le_dernier_nombre_au_moins_1(string? version, int attendu) =>
        Assert.Equal(attendu, ServiceRelaisPatient.NumeroVersion(version));

    [Fact]
    public async Task Les_minuteurs_passent_et_ne_comptent_que_les_actions_faites()
    {
        var minuteurs = new MinuteursPatient(Options(), new FauxDepotPatient(), TimeProvider.System, NullLogger<MinuteursPatient>.Instance);
        Assert.Equal(1, await minuteurs.PasserAsync(default));
    }

    [Fact]
    public async Task Sans_adresse_le_relais_et_les_minuteurs_sont_inactifs_et_ne_lisent_rien()
    {
        var options = new OptionsRelaisPatient();
        Assert.False(options.Active);
        var appels = 0;
        var moteur = new MoteurRelaisPatient(options, () => { appels++; return null; }, TimeProvider.System, NullLogger<MoteurRelaisPatient>.Instance);
        var minuteurs = new MinuteursPatient(options, new FauxDepotPatient(), TimeProvider.System, NullLogger<MinuteursPatient>.Instance);
        await moteur.StartAsync(default);
        await minuteurs.StartAsync(default);
        await Task.Delay(200);
        await moteur.StopAsync(default);
        await minuteurs.StopAsync(default);
        Assert.Equal(0, appels);
        Assert.False(moteur.EstActif);
        Assert.False(minuteurs.EstActif);
    }

    [Fact]
    public async Task Une_configuration_invalide_ou_une_cle_absente_desactive_le_relais_sans_exception()
    {
        var invalide = new OptionsRelaisPatient { Adresse = "http://127.0.0.1:5099" };   // https exigé
        var moteur = new MoteurRelaisPatient(invalide, () => throw new InvalidOperationException("ne doit pas être appelée"), TimeProvider.System, NullLogger<MoteurRelaisPatient>.Instance);
        await moteur.StartAsync(default);
        await Task.Delay(200);
        await moteur.StopAsync(default);
        Assert.False(moteur.EstActif);

        var sansCle = new MoteurRelaisPatient(Options(), () => null, TimeProvider.System, NullLogger<MoteurRelaisPatient>.Instance);
        await sansCle.StartAsync(default);
        await Task.Delay(200);
        await sansCle.StopAsync(default);
        Assert.False(sansCle.EstActif);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public void Les_valeurs_absurdes_sont_refusees(int secondes)
    {
        var o = Options();
        o.ReleveSecondes = secondes;
        Assert.Throws<InvalidOperationException>(o.Verifier);
        var p = Options();
        p.AnnuaireBattementMinutes = 1;
        Assert.Throws<InvalidOperationException>(p.Verifier);
        var q = new OptionsRelaisPatient { Adresse = "ftp://x" };
        Assert.Throws<InvalidOperationException>(q.Verifier);
        new OptionsRelaisPatient().Verifier();   // installation par défaut : valide, inactive
    }
}
