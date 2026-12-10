using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Pharma.Cloud.Api.Patients;
using Pharma.Shared.Patient;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Relais du central, premières demandes de la version légère (sous-lot 1f, script central 113) : relève de la demande et de sa pièce chiffrée
/// (taille, empreinte, version et clé de l'enveloppe contrôlées), lien bloqué, poussée des liens créés et annulés (empreintes seulement).
/// </summary>
public sealed class RelaisDemandesTests
{
    private const string Cle = "00112233445566aa";

    private static (ServiceRelaisPatient Service, FauxServicePatient Patient, FauxDepotPatient Depot) Monde()
    {
        var patient = new FauxServicePatient();
        var depot = new FauxDepotPatient();
        var service = new ServiceRelaisPatient(new OptionsRelaisPatient { Adresse = "https://127.0.0.1:5099" }, depot, patient,
            new HorlogePatient(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero)), NullLogger<ServiceRelaisPatient>.Instance);
        service.AnnuaireSiBesoinAsync(true, default).GetAwaiter().GetResult();
        patient.Lots.Clear();
        return (service, patient, depot);
    }

    private static byte[] Enveloppe(int taille = 3000, string cle = Cle)
    {
        var e = new byte[taille];
        RandomNumberGenerator.Fill(e);
        e[0] = 1;
        Convert.FromHexString(cle).CopyTo(e, 1);
        return e;
    }

    private static ElementDemandeTracodexV1 Demande(long id, Guid demande, byte[] enveloppe, int morceaux, string? empreinte = null, string cle = Cle, string formule = "legere") =>
        new(id, demande, Guid.NewGuid(), formule, new ChampsDemandeV1("Pharmacie Essai", "1 rue des Essais", "16", 1601, "0550000001", "Titulaire", null, "agrement", "AG-1"),
            "2026-12-10-1", DateTimeOffset.UtcNow, cle, enveloppe.Length, morceaux, empreinte ?? Convert.ToHexStringLower(SHA256.HashData(enveloppe)));

    private static void Servir(FauxServicePatient patient, Guid demande, byte[] enveloppe, int morceaux)
    {
        var taille = (enveloppe.Length + morceaux - 1) / morceaux;
        for (var n = 0; n < morceaux; n++) patient.MorceauxDemande[(demande, n)] = enveloppe.Skip(n * taille).Take(taille).ToArray();
    }

    private static LigneRelais Ligne(long id, string type, string charge) =>
        new(id, null, null, type, JsonDocument.Parse(charge).RootElement.Clone(), new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero), 1);

    [Fact]
    public async Task Demande_relevee_morceau_par_morceau_rangee_chiffree_et_accusee()
    {
        var (service, patient, depot) = Monde();
        var id = Guid.NewGuid();
        var env = Enveloppe();
        Servir(patient, id, env, 3);
        var element = Demande(7, id, env, 3);
        patient.AReleverUneFois.Add(element);
        await service.PasserAsync(default);
        Assert.Equal(id, depot.DemandeRecue!.Value.Id);
        Assert.Equal(env, depot.DemandeRecue.Value.Enveloppe);
        Assert.Equal(element.RecueLe, depot.DemandeRecueLe);   // script central 117 : date de réception transmise (lien échu, audit 1e point 7)
        Assert.Equal((Cle, "legere"), (depot.DemandeRecue.Value.CleId, depot.DemandeRecue.Value.Formule));
        Assert.Equal("Pharmacie Essai", JsonDocument.Parse(depot.DemandeRecue.Value.Champs).RootElement.GetProperty("officineNom").GetString());
        await service.PasserAsync(default);
        Assert.Contains(7L, patient.Demandes.Last().Accuses);
    }

    [Theory]
    [InlineData("empreinte")]
    [InlineData("cle")]
    [InlineData("version")]
    [InlineData("taille")]
    public async Task Piece_incoherente_jamais_rangee_mais_accusee(string defaut)
    {
        var (service, patient, depot) = Monde();
        var id = Guid.NewGuid();
        var env = Enveloppe();
        ElementDemandeTracodexV1 element;
        switch (defaut)
        {
            case "empreinte":
                Servir(patient, id, env, 2);
                element = Demande(8, id, env, 2, empreinte: new string('0', 64));
                break;
            case "cle":
                Servir(patient, id, env, 2);
                element = Demande(8, id, env, 2, cle: "ffeeddccbbaa9988");
                break;
            case "version":
                env[0] = 2;
                Servir(patient, id, env, 2);
                element = Demande(8, id, env, 2);
                break;
            default:
                Servir(patient, id, Enveloppe(5000), 2);
                element = Demande(8, id, env, 2);
                break;
        }
        patient.AReleverUneFois.Add(element);
        await service.PasserAsync(default);
        Assert.Null(depot.DemandeRecue);
        await service.PasserAsync(default);
        Assert.Contains(8L, patient.Demandes.Last().Accuses);
    }

    [Fact]
    public async Task Forme_hors_bornes_refusee_sans_rien_telecharger()
    {
        var (service, patient, depot) = Monde();
        var env = Enveloppe();
        patient.AReleverUneFois.Add(Demande(9, Guid.NewGuid(), env, 2, formule: "autre"));
        patient.AReleverUneFois.Add(Demande(10, Guid.NewGuid(), env, 17));
        await service.PasserAsync(default);
        Assert.Equal(0, patient.Telechargements);
        Assert.Null(depot.DemandeRecue);
    }

    [Fact]
    public async Task Demande_effacee_entre_temps_accusee_sans_rien_ranger()
    {
        var (service, patient, depot) = Monde();
        patient.AReleverUneFois.Add(Demande(11, Guid.NewGuid(), Enveloppe(), 2));   // aucun morceau servi : 404
        await service.PasserAsync(default);
        await service.PasserAsync(default);
        Assert.Null(depot.DemandeRecue);
        Assert.Contains(11L, patient.Demandes.Last().Accuses);
    }

    [Fact]
    public async Task Lien_bloque_remonte_a_la_base()
    {
        var (service, patient, depot) = Monde();
        var lien = Guid.NewGuid();
        patient.AReleverUneFois.Add(new ElementLienBloqueV1(12, lien, DateTimeOffset.UtcNow));
        await service.PasserAsync(default);
        Assert.Equal([lien], depot.LiensBloques);
    }

    [Fact]
    public async Task Lien_cree_et_annule_partent_au_service_patient_avec_les_empreintes_seulement()
    {
        var (service, patient, depot) = Monde();
        var lien = Guid.NewGuid();
        var expire = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
        depot.File.Add(Ligne(40, "demande_lien", JsonSerializer.Serialize(new
        {
            lien, jetonEmpreinte = new string('1', 64), codeEmpreinte = new string('2', 64), expireLe = expire, indice = "p***@exemple.dz", cleId = Cle,
            clePublique = new string('A', 87),
        })));
        depot.File.Add(Ligne(41, "demande_lien_annule", JsonSerializer.Serialize(new { lien })));
        depot.File.Add(Ligne(42, "demande_lien", "{\"lien\":\"pas-un-guid\"}"));
        await service.PasserAsync(default);
        var cree = Assert.Single(patient.Evenements<EvenementLienDemandeV1>());
        Assert.Equal((lien, new string('1', 64), new string('2', 64), expire, Cle), (cree.LienId, cree.JetonEmpreinte, cree.CodeEmpreinte, cree.ExpireLe, cree.CleId));
        Assert.Equal(ServiceRelaisPatient.GuidDepuis(40, 'L'), cree.Id);
        Assert.Equal(lien, Assert.Single(patient.Evenements<EvenementLienAnnuleV1>()).LienId);
        // Une charge illisible n'est pas envoyée mais accusée (rien à remettre) ; les deux autres sont accusées après la réponse du service
        Assert.Contains(40L, depot.Accuses);
        Assert.Contains(41L, depot.Accuses);
        Assert.Contains(42L, depot.Accuses);
    }

    [Fact]
    public void Les_identifiants_d_evenement_lien_et_annulation_sont_stables_et_distincts_des_autres()
    {
        var lettres = "ODEAPRSCTNLX";
        var ids = lettres.Select(l => ServiceRelaisPatient.GuidDepuis(40, l)).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(ServiceRelaisPatient.GuidDepuis(40, 'L'), ServiceRelaisPatient.GuidDepuis(40, 'L'));
    }

    [Fact]
    public void Le_contrat_relit_les_nouveaux_types_et_refuse_un_membre_inconnu()
    {
        ElementReleveV1 e = new ElementLienBloqueV1(3, Guid.NewGuid(), DateTimeOffset.UtcNow);
        var json = JsonSerializer.Serialize(e, JsonRelais.Options);
        Assert.Contains("\"type\":\"lien_bloque\"", json);
        Assert.IsType<ElementLienBloqueV1>(JsonSerializer.Deserialize<ElementReleveV1>(json, JsonRelais.Options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ElementReleveV1>(json.Replace("{\"type\"", "{\"intrus\":1,\"type\""), JsonRelais.Options));
        EvenementRelaisV1 a = new EvenementLienAnnuleV1(Guid.NewGuid(), Guid.NewGuid());
        Assert.IsType<EvenementLienAnnuleV1>(JsonSerializer.Deserialize<EvenementRelaisV1>(JsonSerializer.Serialize(a, JsonRelais.Options), JsonRelais.Options));
        // L'empreinte du code est la même des deux côtés, et dépend du lien
        var lien = Guid.NewGuid();
        Assert.Equal(EmpreinteCodeDemandeV1.Calculer(lien, "123456"), EmpreinteCodeDemandeV1.Calculer(lien, "123456"));
        Assert.NotEqual(EmpreinteCodeDemandeV1.Calculer(lien, "123456"), EmpreinteCodeDemandeV1.Calculer(Guid.NewGuid(), "123456"));
    }
}
