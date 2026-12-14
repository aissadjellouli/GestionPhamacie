using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Pharma.Cloud.Api.Patients;
using Pharma.Shared;
using Pharma.Shared.Patient;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Tracodex Qarib, ticket de préparation et réservations non retirées (script central 096) sur une base centrale jetable : routes du poste (réservations d'un dossier ou de toute
/// l'officine, fin du code, annulation), relais vers le service patient (événement « non_retiree », vue « annulée : non retirée »), compteur (rappel puis suspension), ordonnance
/// refusée pendant la suspension, jamais le code entier au poste. Les règles elles-mêmes sont essayées par le test SQL 096.
/// </summary>
public sealed class ReservationsNonRetireesBaseTests
{
    private static readonly Guid Officine = Guid.Parse("0c5c5c5c-0000-0000-0000-000000000096");
    private const string Pseudo = "96aa56789abcdef0123456789abcdef9";
    private static readonly string Certificat = new string('a', 63) + "6";
    private const string CleId = "0011223344556696";

    private static async Task Executer(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<string?> Texte(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        return await cmd.ExecuteScalarAsync() as string;
    }

    private static async Task<long> Compter(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static Task Semer(NpgsqlDataSource db) => Executer(db, $$"""
        INSERT INTO officine (id, libelle) VALUES ('{{Officine}}', 'Officine 096');
        INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance) VALUES ('{{Certificat}}', '{{Officine}}', 'principal', '9961', now() + interval '1 year');
        INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse) VALUES ('{{Officine}}', 'Pharmacie 096', '0299999996', '16', 'Bab El Oued', 557, '6 rue d''essai');
        SELECT set_config('app.officine_id', '{{Officine}}', true);
        INSERT INTO patient_reglage (officine_id, id, sync_epoque, sync_numero, active, delai_retrait_minutes, reserve_boites, accord, charte_version, charte_empreinte, accord_le, modifie_le)
        VALUES ('{{Officine}}', 1, 1, 1, true, 1440, 0, true, 1, repeat('a', 64), now(), now());
        INSERT INTO patient_cle (officine_id, cle_id, sync_epoque, sync_numero, cle_publique, version, cree_le) VALUES ('{{Officine}}', '{{CleId}}', 1, 2, repeat('A', 87), 1, now());
        INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES ('{{Officine}}', 1, 5, now());
        INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement) VALUES ('{{Officine}}', 200, 1, 3, 'T0961');
        SELECT set_config('app.officine_id', '', true);
        INSERT INTO patient_charte (version, texte_fr, texte_ar, texte_en, empreinte_fr, empreinte_ar, empreinte_en)
        SELECT 1, t.fr, t.ar, t.en, encode(sha256(convert_to(t.fr, 'UTF8')), 'hex'), encode(sha256(convert_to(t.ar, 'UTF8')), 'hex'), encode(sha256(convert_to(t.en, 'UTF8')), 'hex')
        FROM (SELECT 'Charte Qarib : texte français d''essai.' AS fr, 'ميثاق قريب : نص تجريبي بالعربية.' AS ar, 'Qarib charter: English test text.' AS en) t;
        UPDATE patient_reglage_editeur SET case_r1 = true, case_r4 = true, case_r7 = true, case_juriste = true, case_anpdp = true, charte_version_exigee = 1;
        UPDATE patient_reglage_editeur SET active = true;
        """);

    private static byte[] Enveloppe()
    {
        var e = new byte[600];
        RandomNumberGenerator.Fill(e);
        e[0] = 1;
        Convert.FromHexString(CleId).CopyTo(e, 1);
        return e;
    }

    private static ElementOrdonnanceV1 Element(long id, Guid ordonnance, byte[] enveloppe) =>
        new(id, ordonnance, Pseudo, "Karim", "fr", DateTimeOffset.UtcNow, 1, null, "2026-12-04-1", "2026-12-04-1",
            [new ChoixEnveloppeV1(1, Officine.ToString("D"), enveloppe.Length, 2, Convert.ToHexStringLower(SHA256.HashData(enveloppe)))]);

    /// <summary>Dépose une ordonnance, la prend, la juge conforme et met de côté le produit 200 : rend le dossier et le code remis au patient (lu avant que le relais le vide).</summary>
    private static async Task<(Guid Ordonnance, Guid Dossier, string Code)> ReserverAsync(NpgsqlDataSource db, ServiceRelaisPatient service, FauxServicePatient patient, DepotRelaisPatientSql depot, long element)
    {
        var ordonnance = Guid.NewGuid();
        var env = Enveloppe();
        patient.Morceaux[(ordonnance, 1, 0)] = env[..300];
        patient.Morceaux[(ordonnance, 1, 1)] = env[300..];
        patient.AReleverUneFois.Add(Element(element, ordonnance, env));
        await service.PasserAsync(default);
        var dossier = (await depot.DossierParRefAsync(Pseudo, ordonnance.ToString("D"), default))!.Value;
        Assert.Equal("ok", await PatientsPoste.PrendreAsync(db, Officine, Certificat, dossier, 7, default));
        Assert.Equal("ok", (await PatientsPoste.JugerAsync(db, Officine, Certificat, dossier, new JugerQaribRequete("conforme", null, 7, false, null), default)).Statut);
        var lignes = await PatientsPoste.DesignerLignesAsync(db, Officine, Certificat, dossier, new DesignerLignesQaribRequete([new LigneQaribCentralRequete("Médicament A", 2, 200, true)], 7), default);
        Assert.Equal("ok", lignes.Statut);
        var code = (await Texte(db, $"SELECT charge ->> 'code' FROM patient_relais_file WHERE dossier_id = '{dossier}' AND type = 'code'"))!;
        return (ordonnance, dossier, code);
    }

    [FactBaseCentrale]
    public async Task Le_poste_lit_ses_reservations_avec_la_fin_du_code_seulement_puis_les_annule()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);
        var patient = new FauxServicePatient();
        var depot = new DepotRelaisPatientSql(db);
        var service = new ServiceRelaisPatient(new OptionsRelaisPatient { Adresse = "https://127.0.0.1:5099" }, depot, patient, TimeProvider.System, NullLogger<ServiceRelaisPatient>.Instance);

        var (ordonnance, dossier, code) = await ReserverAsync(db, service, patient, depot, 11);
        Assert.Equal(8, code.Length);

        // Réservations du dossier et de toute l'officine : prénom, fin du code (jamais le code), limite, ligne SANS prix (Qarib ne donne jamais de prix, script 137)
        var lues = await PatientsPoste.ReservationsAsync(db, Officine, Certificat, dossier, default);
        Assert.Equal("ok", lues.Statut);
        var r = Assert.Single(lues.Reservations);
        Assert.Equal((dossier, "principale", "Karim", code[^4..]), (r.DossierId, r.Role, r.Prenom, r.CodeFin));
        Assert.True(r.ExpireLe > DateTimeOffset.UtcNow.AddHours(20));
        var ligne = Assert.Single(r.Lignes);
        Assert.Equal((200L, 2), (ligne.ProduitId, ligne.Quantite));
        Assert.DoesNotContain(code, System.Text.Json.JsonSerializer.Serialize(lues), StringComparison.Ordinal);
        var toutes = await PatientsPoste.ReservationsAsync(db, Officine, Certificat, null, default);
        Assert.Equal(dossier, Assert.Single(toutes.Reservations).DossierId);
        Assert.Equal("aucune", (await PatientsPoste.ReservationsAsync(db, Officine, Certificat, Guid.NewGuid(), default)).Statut);

        // Annulation : « non retirée », patient prévenu (événement et vue), code invalidé, fin du code vidée
        var annulee = await PatientsPoste.AnnulerReservationAsync(db, Officine, Certificat, r.ReservationId, 7, default);
        Assert.Equal(("ok", "annule", "aucune"), (annulee.Statut, annulee.EtatDossier, annulee.Suite));
        Assert.Equal("annulee", (await PatientsPoste.AnnulerReservationAsync(db, Officine, Certificat, r.ReservationId, 7, default)).Statut);
        Assert.Equal("aucune", (await PatientsPoste.ReservationsAsync(db, Officine, Certificat, dossier, default)).Statut);
        Assert.Equal("annulee", (await PatientsPoste.RetraitOuvrirAsync(db, Officine, Certificat, code, default)).Statut);
        Assert.Equal(1L, await Compter(db, $"SELECT count(*) FROM patient_reservation WHERE dossier_id = '{dossier}' AND motif_fin = 'non_retiree' AND code_fin IS NULL"));
        await service.PasserAsync(default);
        var evt = Assert.Single(patient.Evenements<EvenementNonRetireeV1>());
        Assert.Equal((Pseudo, "aucune", 1), (evt.Pseudonyme, evt.Suite, evt.Nombre));
        var vue = patient.Evenements<EvenementDossierV1>().Last(v => v.Vue.OrdonnanceId == ordonnance).Vue;
        Assert.Equal((EtatsDossierV1.Annule, MotifsRelais.NonRetiree), (vue.Etat, vue.Motif));
        Assert.Empty(vue.Reservations);   // plus de code ni de ligne montrés au patient
        Assert.DoesNotContain(code, System.Text.Json.JsonSerializer.Serialize(patient.Lots), StringComparison.Ordinal);   // le code n'est pas rejoué après sa remise

        // Mauvais appels : employé invalide ou réservation d'une autre officine
        Assert.Equal("inconnu", (await PatientsPoste.AnnulerReservationAsync(db, Officine, Certificat, Guid.NewGuid(), 7, default)).Statut);
        Assert.Equal("format", (await PatientsPoste.AnnulerReservationAsync(db, Officine, Certificat, r.ReservationId, 0, default)).Statut);
    }

    [FactBaseCentrale]
    public async Task Cinq_reservations_non_retirees_suspendent_les_reservations_et_les_ordonnances_suivantes_sont_refusees()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);
        var patient = new FauxServicePatient();
        var depot = new DepotRelaisPatientSql(db);
        var service = new ServiceRelaisPatient(new OptionsRelaisPatient { Adresse = "https://127.0.0.1:5099" }, depot, patient, TimeProvider.System, NullLogger<ServiceRelaisPatient>.Instance);

        var suites = new List<string>();
        for (var i = 1; i <= 5; i++)
        {
            var (_, dossier, _) = await ReserverAsync(db, service, patient, depot, i * 10);
            var r = Assert.Single((await PatientsPoste.ReservationsAsync(db, Officine, Certificat, dossier, default)).Reservations);
            suites.Add((await PatientsPoste.AnnulerReservationAsync(db, Officine, Certificat, r.ReservationId, 7, default)).Suite!);
        }
        Assert.Equal(["aucune", "aucune", "rappel", "rappel", "suspension"], suites);
        await service.PasserAsync(default);
        var evenements = patient.Evenements<EvenementNonRetireeV1>().OrderBy(e => e.Nombre).ToList();
        Assert.Equal(["aucune", "aucune", "rappel", "rappel", "suspension"], evenements.Select(e => e.Suite));
        Assert.Equal([1, 2, 3, 4, 5], evenements.Select(e => e.Nombre));
        Assert.Equal([4, 3, 2, 1, 0], evenements.Select(e => e.Restants));
        var suspension = evenements[^1];
        Assert.InRange(suspension.Fin!.Value, DateTimeOffset.UtcNow.AddDays(29), DateTimeOffset.UtcNow.AddDays(31));   // 30 jours par défaut
        Assert.All(evenements.Take(4), e => Assert.Null(e.Fin));
        // Le compte n'est ni suspendu ni clos au central ; aucun refus d'ordonnance compté
        Assert.Equal(0L, await Compter(db, $"SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = '{Pseudo}'"));
        Assert.Equal(0L, await Compter(db, $"SELECT count(*) FROM patient_sanction WHERE pseudonyme = '{Pseudo}' AND type IN ('cloture', 'suspension_signalement', 'blocage_signalement', 'rappel', 'dernier')"));
        Assert.Equal(1L, await Compter(db, $"SELECT count(*) FROM patient_sanction WHERE pseudonyme = '{Pseudo}' AND type = 'suspension_reservations'"));

        // Une sixième ordonnance déposée pendant la suspension est refusée : le patient la voit « annulée », aucun dossier n'est créé
        var sixieme = Guid.NewGuid();
        var env = Enveloppe();
        patient.Morceaux[(sixieme, 1, 0)] = env[..300];
        patient.Morceaux[(sixieme, 1, 1)] = env[300..];
        patient.AReleverUneFois.Add(Element(60, sixieme, env));
        await service.PasserAsync(default);
        Assert.Equal(5L, await Compter(db, $"SELECT count(*) FROM patient_dossier WHERE pseudonyme = '{Pseudo}'"));
        Assert.Equal(EtatsDossierV1.Annule, patient.Evenements<EvenementDossierV1>().Last(v => v.Vue.OrdonnanceId == sixieme).Vue.Etat);
    }

    [FactBaseCentrale]
    public async Task L_echeance_d_une_reservation_est_comptee_comme_une_non_retiree_avec_le_meme_motif()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);
        var patient = new FauxServicePatient();
        var depot = new DepotRelaisPatientSql(db);
        var service = new ServiceRelaisPatient(new OptionsRelaisPatient { Adresse = "https://127.0.0.1:5099" }, depot, patient, TimeProvider.System, NullLogger<ServiceRelaisPatient>.Instance);
        var (ordonnance, dossier, _) = await ReserverAsync(db, service, patient, depot, 77);
        await Executer(db, $"UPDATE patient_reservation SET expire_le = now() - interval '1 minute' WHERE dossier_id = '{dossier}'");
        var minuteurs = new MinuteursPatient(new OptionsRelaisPatient { Adresse = "https://127.0.0.1:5099" }, depot, TimeProvider.System, NullLogger<MinuteursPatient>.Instance);
        await minuteurs.PasserAsync(default);
        Assert.Equal(1L, await Compter(db, $"SELECT count(*) FROM patient_reservation WHERE dossier_id = '{dossier}' AND etat = 'expiree' AND motif_fin = 'non_retiree'"));
        Assert.Equal("expire", await Texte(db, $"SELECT etat FROM patient_dossier WHERE id = '{dossier}'"));
        Assert.Equal("non_retiree", await Texte(db, $"SELECT motif_fin FROM patient_dossier WHERE id = '{dossier}'"));
        await service.PasserAsync(default);
        Assert.Equal("aucune", Assert.Single(patient.Evenements<EvenementNonRetireeV1>()).Suite);
        var vue = patient.Evenements<EvenementDossierV1>().Last(v => v.Vue.OrdonnanceId == ordonnance).Vue;
        Assert.Equal((EtatsDossierV1.Expire, MotifsRelais.NonRetiree), (vue.Etat, vue.Motif));
    }
}
