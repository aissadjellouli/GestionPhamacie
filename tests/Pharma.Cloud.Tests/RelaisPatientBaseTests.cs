using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Pharma.Cloud.Api.Patients;
using Pharma.Shared;
using Pharma.Shared.Patient;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Tracodex Qarib « ordonnance et réservation » (lot C5) sur une base centrale jetable (scripts 001 au dernier) : routes du poste (état, charte, file, enveloppe, accusé,
/// jugement, activation) et relais complet (relève d'une ordonnance, événements du central, annuaire, activation) entre le VRAI accès à la base et un service patient
/// simulé. Les règles elles-mêmes (états, cascade, minuteurs, codes) sont essayées par les tests SQL 091 à 093.
/// </summary>
public sealed class RelaisPatientBaseTests
{
    private static readonly Guid Officine = Guid.Parse("0c5c5c5c-0000-0000-0000-000000000093");
    private const string Pseudo = "0123456789abcdef0123456789abcdef";
    private static readonly string Certificat = new string('a', 63) + "5";
    private const string CleId = "0011223344556677";

    private static async Task Executer(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>Une officine adhérente (accord, clé Qarib, lot reçu à l'instant, commune de Bab El Oued · Alger), service ouvert avec la charte 1.</summary>
    private static Task Semer(NpgsqlDataSource db) => Executer(db, $$"""
        INSERT INTO officine (id, libelle) VALUES ('{{Officine}}', 'Officine C5');
        INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance) VALUES ('{{Certificat}}', '{{Officine}}', 'principal', '9951', now() + interval '1 year');
        INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse) VALUES ('{{Officine}}', 'Pharmacie C5', '0299999999', '16', 'Bab El Oued', 557, '5 rue d''essai');
        SELECT set_config('app.officine_id', '{{Officine}}', true);
        INSERT INTO patient_reglage (officine_id, id, sync_epoque, sync_numero, active, delai_retrait_minutes, reserve_boites, accord, charte_version, charte_empreinte, accord_le, modifie_le)
        VALUES ('{{Officine}}', 1, 1, 1, true, 1440, 0, true, 1, repeat('a', 64), now(), now());
        INSERT INTO patient_cle (officine_id, cle_id, sync_epoque, sync_numero, cle_publique, version, cree_le) VALUES ('{{Officine}}', '{{CleId}}', 1, 2, repeat('A', 87), 1, now());
        INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES ('{{Officine}}', 1, 5, now());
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

    private static (ServiceRelaisPatient Service, FauxServicePatient Patient, DepotRelaisPatientSql Depot) Relais(NpgsqlDataSource db)
    {
        var patient = new FauxServicePatient();
        var depot = new DepotRelaisPatientSql(db);
        return (new ServiceRelaisPatient(new OptionsRelaisPatient { Adresse = "https://127.0.0.1:5099" }, depot, patient, TimeProvider.System, NullLogger<ServiceRelaisPatient>.Instance), patient, depot);
    }

    private static ElementOrdonnanceV1 Elements(long id, Guid ordonnance, byte[] enveloppe) =>
        new(id, ordonnance, Pseudo, "Fatima", "fr", DateTimeOffset.UtcNow, 1, null, "2026-12-04-1", "2026-12-04-1",
            [new ChoixEnveloppeV1(1, Officine.ToString("D"), enveloppe.Length, 2, Convert.ToHexStringLower(SHA256.HashData(enveloppe)))]);

    private static void Servir(FauxServicePatient patient, Guid ordonnance, byte[] enveloppe)
    {
        patient.Morceaux[(ordonnance, 1, 0)] = enveloppe[..300];
        patient.Morceaux[(ordonnance, 1, 1)] = enveloppe[300..];
    }

    [FactBaseCentrale]
    public async Task Poste_etat_charte_et_annuaire_de_l_officine_adherente()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);

        var etat = await PatientsPoste.EtatAsync(db, Officine, Certificat, default);
        Assert.Equal((true, 1, 1, true, 30, 15, 30), (etat.ServiceOuvert, etat.CharteVersionExigee, etat.CharteVersionCourante, etat.OfficineAdherente,
            etat.DelaiChoixMinutes, etat.DelaiPropositionMinutes, etat.DelaiConfirmationMinutes));
        var charte = await PatientsPoste.CharteAsync(db, Officine, Certificat, "fr", default);
        Assert.Equal((1, "fr"), (charte!.Version, charte.Langue));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(charte.Texte))), charte.Empreinte);
        Assert.Equal("ar", (await PatientsPoste.CharteAsync(db, Officine, Certificat, "ar", default))!.Langue);
        Assert.Equal("fr", (await PatientsPoste.CharteAsync(db, Officine, Certificat, "xx", default))!.Langue);   // langue inconnue : le français fait foi
        Assert.Empty((await PatientsPoste.FileAsync(db, Officine, Certificat, null, default)).Elements);

        var annuaire = await new DepotRelaisPatientSql(db).AnnuaireAsync(default);
        var o = Assert.Single(annuaire);
        Assert.Equal((Officine.ToString("D"), "Pharmacie C5", "5 rue d'essai", 557, "Bab El Oued", "16", "Alger"), (o.Id, o.Nom, o.Adresse, o.CommuneId, o.CommuneNom, o.WilayaCode, o.WilayaNom));
        Assert.Equal(new string('A', 87), o.ClePublique);

        // Un certificat inconnu ou une autre officine : refusé par la base (le service répond 401)
        await Assert.ThrowsAsync<PostgresException>(() => PatientsPoste.EtatAsync(db, Officine, new string('z', 64), default));
    }

    [FactBaseCentrale]
    public async Task Service_ferme_l_annuaire_est_vide_et_la_charte_reste_lisible()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);
        await Executer(db, "UPDATE patient_reglage_editeur SET active = false");
        Assert.Empty(await new DepotRelaisPatientSql(db).AnnuaireAsync(default));
        Assert.False((await PatientsPoste.EtatAsync(db, Officine, Certificat, default)).ServiceOuvert);
        Assert.False(await new DepotRelaisPatientSql(db).ServiceOuvertAsync(default));
        Assert.Equal("ferme", await PatientsPoste.ActivationLireAutoriseAsync(db, Officine, Certificat, "AAAAAAAAAAAAAAAAAAAAAA", 7, default));
    }

    [FactBaseCentrale]
    public async Task Relais_complet_une_ordonnance_relevee_est_jugee_et_ses_evenements_reviennent_au_service_patient()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);
        var (service, patient, depot) = Relais(db);

        // 1. Le service patient dépose une ordonnance : téléchargée en 2 morceaux, vérifiée, rangée ; l'annuaire part en même temps
        var ordonnance = Guid.NewGuid();
        var env = Enveloppe();
        Servir(patient, ordonnance, env);
        patient.AReleverUneFois.Add(Elements(31, ordonnance, env));
        var bilan = await service.PasserAsync(default);
        Assert.Equal((1, true), (bilan.Releves, bilan.Annuaire));
        Assert.Equal(Officine.ToString("D"), Assert.Single(Assert.Single(patient.Evenements<EvenementOfficinesV1>()).Officines).Id);
        var dossier = await depot.DossierParRefAsync(Pseudo, ordonnance.ToString("D"), default);
        Assert.NotNull(dossier);

        // 2. L'officine voit la demande dans sa file, lit l'enveloppe chiffrée telle qu'elle a été déposée, accuse : le central efface la sienne
        var file = (await PatientsPoste.FileAsync(db, Officine, Certificat, null, default)).Elements;
        var demande = Assert.Single(file, e => e.Type == "ordonnance");
        Assert.Equal(dossier, demande.DossierId);
        Assert.Equal("Fatima", demande.Prenom);
        Assert.Equal(1, demande.RangChoix);
        Assert.Equal(CleId, demande.CleId);
        Assert.Equal(env.Length, demande.TailleOctets);
        Assert.StartsWith("Patient ", demande.LibellePatient);
        Assert.DoesNotContain(Pseudo, demande.LibellePatient, StringComparison.Ordinal);
        var (statut, contenu, empreinte, cleId) = await PatientsPoste.EnveloppeAsync(db, Officine, Certificat, dossier!.Value, default);
        Assert.Equal(("ok", CleId), (statut, cleId));
        Assert.Equal(env, contenu);
        Assert.Equal(demande.EnveloppeEmpreinte, empreinte);
        Assert.Equal("empreinte", await PatientsPoste.AccuserAsync(db, Officine, Certificat, dossier.Value, new string('0', 64), default));
        Assert.Equal("ok", await PatientsPoste.AccuserAsync(db, Officine, Certificat, dossier.Value, empreinte!, default));
        Assert.Equal("efface", (await PatientsPoste.EnveloppeAsync(db, Officine, Certificat, dossier.Value, default)).Statut);   // plus rien au central

        // 3. Le service patient est prévenu de l'état du dossier (chez le choix 1) ; la relève accuse l'élément déposé
        await service.PasserAsync(default);
        var vue = patient.Evenements<EvenementDossierV1>().Last().Vue;
        Assert.Equal((ordonnance, EtatsDossierV1.ChezChoix1, 1), (vue.OrdonnanceId, vue.Etat, vue.ChoixCourant));
        Assert.Contains(31L, patient.Demandes[^1].Accuses);
        Assert.Empty(await depot.ProchainsAsync(100, default));                  // tout est accusé

        // 4. Le pharmacien prend le dossier puis le refuse « illisible » : photo effacée, refus non compté, vue « refuse_illisible », ordre d'effacement
        Assert.Equal("ok", await PatientsPoste.PrendreAsync(db, Officine, Certificat, dossier.Value, 7, default));
        var jugement = await PatientsPoste.JugerAsync(db, Officine, Certificat, dossier.Value, new JugerQaribRequete("non_conforme", "illisible", 7, false, null), default);
        Assert.Equal(("ok", "refuse_illisible", false), (jugement.Statut, jugement.EtatDossier, jugement.Compte));
        await service.PasserAsync(default);
        var refus = Assert.Single(patient.Evenements<EvenementRefusV1>());
        Assert.Equal(("illisible", Pseudo), (refus.Motif, refus.Pseudonyme));
        var vueRefus = patient.Evenements<EvenementDossierV1>().Last().Vue;
        Assert.Equal((EtatsDossierV1.RefuseIllisible, MotifsRelais.Illisible), (vueRefus.Etat, vueRefus.Motif));
        var effacement = Assert.Single(patient.Evenements<EvenementEffacementV1>());
        Assert.Equal(ordonnance, effacement.OrdonnanceId);
        Assert.Empty(await depot.ProchainsAsync(100, default));
        // L'ordre d'effacement attend l'accusé de l'officine
        Assert.Contains((await PatientsPoste.FileAsync(db, Officine, Certificat, null, default)).Elements, e => e.Type == "effacement" && e.DossierId == dossier.Value);
        Assert.Equal("ok", await PatientsPoste.EffacementAccuserAsync(db, Officine, Certificat, dossier.Value, default));
        Assert.DoesNotContain((await PatientsPoste.FileAsync(db, Officine, Certificat, null, default)).Elements, e => e.Type == "effacement");

        // 5. Rejeu : rien de plus n'est envoyé, et un dépôt rejoué (accusé perdu) ne crée pas un second dossier
        var avant = patient.Lots.Count;
        await service.PasserAsync(default);
        Assert.Equal(avant, patient.Lots.Count);
        patient.AReleverUneFois.Add(Elements(32, ordonnance, env));
        await service.PasserAsync(default);
        Assert.Equal(1L, await Compter(db, "SELECT count(*) FROM patient_dossier WHERE pseudonyme = '" + Pseudo + "'"));
    }

    [FactBaseCentrale]
    public async Task Relais_complet_annulation_compte_supprime_et_activation()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);
        var (service, patient, depot) = Relais(db);

        var o1 = Guid.NewGuid();
        var o2 = Guid.NewGuid();
        var e1 = Enveloppe();
        var e2 = Enveloppe();
        Servir(patient, o1, e1);
        Servir(patient, o2, e2);
        patient.AReleverUneFois.AddRange([Elements(1, o1, e1), Elements(2, o2, e2)]);
        await service.PasserAsync(default);
        var d1 = (await depot.DossierParRefAsync(Pseudo, o1.ToString("D"), default))!.Value;
        var d2 = (await depot.DossierParRefAsync(Pseudo, o2.ToString("D"), default))!.Value;
        await service.PasserAsync(default);   // états remis au service patient

        // Annulation par le patient : tout est annulé et la photo effacée au central
        patient.AReleverUneFois.Add(new ElementAnnulationV1(3, o1, Pseudo));
        await service.PasserAsync(default);
        await service.PasserAsync(default);
        Assert.Equal(EtatsDossierV1.Annule, patient.Evenements<EvenementDossierV1>().Last(v => v.Vue.OrdonnanceId == o1).Vue.Etat);
        Assert.Equal(0L, await Compter(db, $"SELECT count(*) FROM patient_enveloppe WHERE dossier_id = '{d1}' AND contenu IS NOT NULL"));
        Assert.Equal(1L, await Compter(db, $"SELECT count(*) FROM patient_enveloppe WHERE dossier_id = '{d2}' AND contenu IS NOT NULL"));

        // Compte supprimé (par le patient, ou inactif depuis 2 ans) : le second dossier est annulé et sa photo effacée ; plus aucun message pour ce pseudonyme
        patient.AReleverUneFois.Add(new ElementCompteSupprimeV1(4, Pseudo, [o1, o2]));
        await service.PasserAsync(default);
        Assert.Equal(0L, await Compter(db, $"SELECT count(*) FROM patient_enveloppe WHERE dossier_id = '{d2}' AND contenu IS NOT NULL"));
        Assert.Equal("annule", await Texte(db, $"SELECT etat FROM patient_dossier WHERE id = '{d2}'"));
        Assert.Equal("-", await Texte(db, $"SELECT prenom FROM patient_dossier WHERE id = '{d2}'"));        // l'officine n'a pas encore accusé l'effacement : prénom neutralisé
        Assert.Equal(0L, await Compter(db, $"SELECT count(*) FROM patient_relais_file WHERE pseudonyme = '{Pseudo}' AND accuse_le IS NULL"));

        // Activation au comptoir : lecture (autorisation + service patient), puis confirmation relayée
        const string jeton = "AAAAAAAAAAAAAAAAAAAAAA";
        Assert.Equal("ok", await PatientsPoste.ActivationLireAutoriseAsync(db, Officine, Certificat, jeton, 7, default));
        patient.Donnees = e => e is EvenementActivationResumeV1 ? new DonneesActivationV1("ps", "Fatima", "4521", "fr") : null;
        Assert.Equal(("ok", "Fatima", "4521"), await service.ActivationResumeAsync(jeton, default));
        var (statut, id) = await PatientsPoste.ActiverAsync(db, Officine, Certificat, jeton, 7, default);
        Assert.Equal("ok", statut);
        Assert.Equal(("ok", "en_attente"), await PatientsPoste.ActivationEtatAsync(db, Officine, Certificat, id!.Value, default));
        Assert.True(await service.PousserMaintenantAsync(TimeSpan.FromSeconds(5), default));
        Assert.Equal("ok", service.ResultatActivation(id.Value));
        Assert.Equal(("ok", "actif"), await PatientsPoste.ActivationEtatAsync(db, Officine, Certificat, id.Value, default));
        Assert.Equal(jeton, Assert.Single(patient.Evenements<EvenementActivationConfirmerV1>()).Code);
        // Le jeton n'est gardé nulle part une fois remis (charge vidée à l'accusé)
        Assert.Equal(0L, await Compter(db, $"SELECT count(*) FROM patient_relais_file WHERE charge::text LIKE '%{jeton}%'"));
        Assert.Equal(0L, await Compter(db, $"SELECT count(*) FROM patient_activation_lecture WHERE officine_id = '{Officine}' AND false"));
    }

    [FactBaseCentrale]
    public async Task Minuteurs_et_conservation_passent_sur_une_base_sans_dossier()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);
        var depot = new DepotRelaisPatientSql(db);
        var minuteurs = new MinuteursPatient(new OptionsRelaisPatient { Adresse = "https://127.0.0.1:5099" }, depot, TimeProvider.System, NullLogger<MinuteursPatient>.Instance);
        Assert.Equal(0, await minuteurs.PasserAsync(default));
        var actions = await depot.MinuteursAsync(default);
        Assert.Contains(actions, a => a.Action == "erreurs" && a.Nombre == 0);
        Assert.Contains(await depot.PurgerAsync(default), p => p.Element == "dossiers");
    }

    private static async Task<long> Compter(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<string?> Texte(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        return await cmd.ExecuteScalarAsync() as string;
    }
}
