using System.Security.Cryptography;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;
using Pharma.Infrastructure.Patients.Qarib;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Refus à la réception (script 216) sur une vraie base : l'ordonnance est retenue pour le refus (état « à juger » conservé, retenue de 10 minutes), rendue si le
/// central refuse ; l'effacement de la photo ne touche que celle d'un dossier libre ou tenu par le même employé, et le refus le dit à l'appelant.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class RefusReceptionQaribSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private static readonly DateTime Maintenant = DateTime.UtcNow;
    private static JournalDansTransaction J() => new("patient_refus_reception", "patient_ordonnance_locale", null, new Dictionary<string, object?>(), null);

    private sealed class ProtectionFactice : IProtectionDonnees
    {
        public string Description => "factice";
        public byte[] Proteger(byte[] clair, string usage) => clair;
        public byte[] Deproteger(byte[] protege, string usage) => protege;
    }

    /// <summary>Clé en service puis une demande reçue par dossier (état « à juger », photo présente).</summary>
    private async Task<(QaribSql Sql, long A, long B)> PreparerAsync(params string[] dossiers)
    {
        var sql = new QaribSql(copie.Source);
        var a = await copie.Donnees.UtilisateurAsync();
        var b = await copie.Donnees.UtilisateurAsync();
        var repertoire = Path.Combine(Path.GetTempPath(), "pharma_qarib_" + Guid.NewGuid().ToString("N"));
        try
        {
            var (id, pub) = new CleQaribFichier(repertoire, new ProtectionFactice()).Generer();
            await sql.EnregistrerCleAsync(id, pub, a, new JournalDansTransaction("patient_cle", "patient_reglage", null, new Dictionary<string, object?>(), null));
            foreach (var d in dossiers)
            {
                var env = RandomNumberGenerator.GetBytes(300);
                Assert.True(await sql.RecevoirAsync(new DemandeRecue(d, 1, id, "Patient 4F2A", "Fatima", env, Convert.ToHexStringLower(SHA256.HashData(env)), Maintenant, Maintenant.AddDays(3), Maintenant.AddMinutes(30))));
            }
        }
        finally { if (Directory.Exists(repertoire)) Directory.Delete(repertoire, true); }
        return (sql, a, b);
    }

    private Task<string> Etat(string dossier) => copie.Donnees.LireAsync<string>("SELECT etat FROM patient_ordonnance_locale WHERE dossier_id = @d", ("d", dossier));
    private Task<long> PrisPar(string dossier) => copie.Donnees.LireAsync<long>("SELECT COALESCE(pris_par, 0) FROM patient_ordonnance_locale WHERE dossier_id = @d", ("d", dossier));
    private Task<bool> Enveloppe(string dossier) => copie.Donnees.LireAsync<bool>("SELECT enveloppe IS NOT NULL FROM patient_ordonnance_locale WHERE dossier_id = @d", ("d", dossier));

    [FactSql]
    public async Task Retenue_refusee_si_un_collegue_a_pris_accordee_si_libre_ou_prise_echue_et_rendue_par_son_auteur()
    {
        var (sql, a, b) = await PreparerAsync("RR-1", "RR-2");
        var refus = new RefusReceptionQaribSql(copie.Source);

        // Libre : accordée, l'état stocké reste « à juger » (aucun changement de schéma), la prise est posée
        Assert.True(await refus.RetenirPourRefusAsync("RR-1", a, "surcharge", null, "poste1"));
        Assert.Equal("a_juger", await Etat("RR-1"));
        Assert.Equal(a, await PrisPar("RR-1"));
        // La retenue ne vaut pas une prise : celui qui décline « sans ouvrir » ne peut pas ouvrir la photo
        Assert.False(await sql.PriseParAsync("RR-1", a, Maintenant));
        // Même employé : toujours accordée ; un collègue : refusée, la prise de l'autre est intacte
        Assert.True(await refus.RetenirPourRefusAsync("RR-1", a, "surcharge", null, "poste1"));
        Assert.False(await refus.RetenirPourRefusAsync("RR-1", b, "surcharge", null, "poste1"));
        Assert.Equal(a, await PrisPar("RR-1"));
        // Rendue par un autre : sans effet ; rendue par son auteur : libre pour le collègue
        await refus.RendreApresRefusAsync("RR-1", b);
        Assert.Equal(a, await PrisPar("RR-1"));
        await refus.RendreApresRefusAsync("RR-1", a);
        Assert.Equal(0, await PrisPar("RR-1"));
        Assert.True(await refus.RetenirPourRefusAsync("RR-1", b, "surcharge", null, "poste1"));

        // Prise échue : accordée à un autre
        await copie.Donnees.ExecuterAsync("UPDATE patient_ordonnance_locale SET prise_jusqua = now() - interval '1 minute' WHERE dossier_id = 'RR-1'");
        Assert.True(await refus.RetenirPourRefusAsync("RR-1", a, "surcharge", null, "poste1"));
        Assert.Equal(a, await PrisPar("RR-1"));

        // Vraie prise d'un pharmacien (état « prise ») : refusée à tous, y compris à lui-même (il doit juger ou signaler)
        Assert.True((await sql.PrendreAsync("RR-2", b, 15, DateTime.UtcNow)).Accordee);
        Assert.False(await refus.RetenirPourRefusAsync("RR-2", a, "surcharge", null, "poste1"));
        Assert.False(await refus.RetenirPourRefusAsync("RR-2", b, "surcharge", null, "poste1"));
        Assert.Equal("prise", await Etat("RR-2"));
    }

    [FactSql]
    public async Task La_retenue_de_refus_dure_dix_minutes()
    {
        var (_, a, _) = await PreparerAsync("RD-1");
        Assert.True(await new RefusReceptionQaribSql(copie.Source).RetenirPourRefusAsync("RD-1", a, "surcharge", null, "poste1"));
        var minutes = await copie.Donnees.LireAsync<double>("SELECT (extract(epoch FROM prise_jusqua - now()) / 60)::float8 FROM patient_ordonnance_locale WHERE dossier_id = 'RD-1'");
        Assert.InRange(minutes, 9.0, 10.0);
    }

    [FactSql]
    public async Task Le_filet_libere_seulement_les_retenues_de_refus_echues_et_une_seule_fois()
    {
        var (sql, a, b) = await PreparerAsync("LF-1", "LF-2", "LF-3", "LF-4");
        var refus = new RefusReceptionQaribSql(copie.Source);
        Assert.True(await refus.RetenirPourRefusAsync("LF-1", a, "surcharge", null, "poste1"));     // retenue de refus échue : à libérer
        Assert.True(await refus.RetenirPourRefusAsync("LF-2", b, "surcharge", null, "poste1"));     // retenue de refus non échue : intacte
        Assert.True((await sql.PrendreAsync("LF-3", b, 15, DateTime.UtcNow)).Accordee);   // vraie prise (état « prise ») échue : jamais touchée
        await copie.Donnees.ExecuterAsync("UPDATE patient_ordonnance_locale SET prise_jusqua = now() - interval '1 minute' WHERE dossier_id IN ('LF-1', 'LF-3')");

        var liberees = (await sql.LibererRefusEchusAsync(DateTime.UtcNow, "patient_refus_interrompu_libere")).Where(l => l.DossierId.StartsWith("LF-")).ToList();
        Assert.Equal([new RefusInterrompuQarib("LF-1", a)], liberees);
        Assert.Equal("a_juger", await Etat("LF-1"));
        Assert.Equal(0, await PrisPar("LF-1"));
        Assert.True(await Enveloppe("LF-1"));
        Assert.Equal(b, await PrisPar("LF-2"));
        Assert.Equal("prise", await Etat("LF-3"));
        Assert.Equal(b, await PrisPar("LF-3"));
        Assert.Equal(0, await PrisPar("LF-4"));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_ordonnance_locale WHERE dossier_id = 'LF-1' AND pris_le IS NULL AND prise_jusqua IS NULL"));

        // Journal d'audit écrit avec la libération (même transaction), au nom de l'employé qui retenait, une seule entrée
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM journal_audit WHERE action = 'patient_refus_interrompu_libere' AND details ->> 'dossier' = 'LF-1' AND utilisateur_id = " + a));
        Assert.Equal(0, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM journal_audit WHERE action = 'patient_refus_interrompu_libere' AND details ->> 'dossier' IN ('LF-2', 'LF-3', 'LF-4')"));

        // Deuxième passage (autre poste) : rien à libérer, donc aucune seconde alerte
        Assert.DoesNotContain(await sql.LibererRefusEchusAsync(DateTime.UtcNow, "patient_refus_interrompu_libere"), l => l.DossierId.StartsWith("LF-"));
        // Libérée : un collègue peut de nouveau la retenir
        Assert.True(await refus.RetenirPourRefusAsync("LF-1", b, "surcharge", null, "poste1"));
    }

    [FactSql]
    public async Task Effacement_seulement_si_pris_par_nul_ou_soi_et_le_refus_dit_si_la_photo_est_effacee()
    {
        var (_, a, b) = await PreparerAsync("RE-1", "RE-2", "RE-3");
        var refus = new RefusReceptionQaribSql(copie.Source);

        // Dossier libre : photo effacée, état « effacee », accusé à envoyer
        var r = await refus.EnregistrerAsync("RE-1", a, "poste1", "surcharge", null, J());
        Assert.True(r.Effacee);
        Assert.False(await Enveloppe("RE-1"));
        Assert.Equal("effacee", await Etat("RE-1"));

        // Retenu par un collègue : le refus est compté mais la photo n'est PAS effacée et aucun accusé n'est dû
        Assert.True(await refus.RetenirPourRefusAsync("RE-2", b, "surcharge", null, "poste1"));
        var avant = await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_refus_reception_locale WHERE dossier_id = 'RE-2'");
        r = await refus.EnregistrerAsync("RE-2", a, "poste1", "surcharge", null, J());
        Assert.False(r.Effacee);
        Assert.True(await Enveloppe("RE-2"));
        Assert.Equal(b, await PrisPar("RE-2"));
        Assert.Equal(avant + 1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_refus_reception_locale WHERE dossier_id = 'RE-2'"));
        Assert.Equal(0, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_ordonnance_ouverture WHERE dossier_id = 'RE-2' AND action = 'effacement'"));

        // Retenu par soi-même : effacée
        Assert.True(await refus.RetenirPourRefusAsync("RE-3", a, "surcharge", null, "poste1"));
        r = await refus.EnregistrerAsync("RE-3", a, "poste1", "surcharge", null, J());
        Assert.True(r.Effacee);
        Assert.False(await Enveloppe("RE-3"));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_ordonnance_ouverture WHERE dossier_id = 'RE-3' AND action = 'effacement'"));
    }

    // ---- Script 221 : raison gardée avec la retenue, refus enregistré par la relève ----

    private Task<string> Raison(string dossier) => copie.Donnees.LireAsync<string>(
        "SELECT COALESCE(refus_motif, '') || '|' || COALESCE(refus_commentaire, '') || '|' || COALESCE(refus_poste, '') FROM patient_ordonnance_locale WHERE dossier_id = @d", ("d", dossier));
    private Task<int> Refus(string dossier) => copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_refus_reception_locale WHERE dossier_id = @d", ("d", dossier));
    private static JournalDansTransaction JournalReleve(string dossier, string motif, string? poste) => DeclinerDemandeQarib.JournalRefus(dossier, motif, poste, parLaReleve: true);

    [FactSql]
    public async Task La_raison_est_gardee_pendant_la_retenue_et_videe_des_qu_elle_est_levee()
    {
        var (sql, a, b) = await PreparerAsync("RG-1", "RG-2", "RG-3", "RG-4");
        var refus = new RefusReceptionQaribSql(copie.Source);

        Assert.True(await refus.RetenirPourRefusAsync("RG-1", a, "autre", "Panne de courant", new string('P', 80)));
        Assert.Equal("autre|Panne de courant|" + new string('P', 64), await Raison("RG-1"));
        // Rendue (central injoignable ou refus non accepté) : plus de raison
        await refus.RendreApresRefusAsync("RG-1", a);
        Assert.Equal("||", await Raison("RG-1"));

        // Libérée par le filet : plus de raison
        Assert.True(await refus.RetenirPourRefusAsync("RG-2", a, "surcharge", null, "poste1"));
        await copie.Donnees.ExecuterAsync("UPDATE patient_ordonnance_locale SET prise_jusqua = now() - interval '1 minute' WHERE dossier_id = 'RG-2'");
        Assert.Contains(await sql.LibererRefusEchusAsync(DateTime.UtcNow, "patient_refus_interrompu_libere"), l => l.DossierId == "RG-2");
        Assert.Equal("||", await Raison("RG-2"));

        // Retenue échue puis ouverte par un collègue (état « prise ») : plus de raison
        Assert.True(await refus.RetenirPourRefusAsync("RG-3", a, "fermeture", null, null));
        await copie.Donnees.ExecuterAsync("UPDATE patient_ordonnance_locale SET prise_jusqua = now() - interval '1 minute' WHERE dossier_id = 'RG-3'");
        Assert.True((await sql.PrendreAsync("RG-3", b, 15, DateTime.UtcNow)).Accordee);
        Assert.Equal("||", await Raison("RG-3"));

        // Refus enregistré tout de suite : photo effacée, plus de raison
        Assert.True(await refus.RetenirPourRefusAsync("RG-4", a, "surcharge", null, "poste1"));
        Assert.True((await refus.EnregistrerAsync("RG-4", a, "poste1", "surcharge", null, J())).Effacee);
        Assert.Equal("||", await Raison("RG-4"));
    }

    [FactSql]
    public async Task La_releve_enregistre_un_refus_reste_en_cours_une_seule_fois_au_nom_de_l_employe_et_a_l_heure_de_la_retenue()
    {
        var (sql, a, b) = await PreparerAsync("RC-1", "RC-2", "RC-3");
        var refus = new RefusReceptionQaribSql(copie.Source);
        var (_, jourAvant, semaineAvant) = await refus.CompterAsync(a);

        // Refus resté en cours depuis 20 minutes (API arrêtée après l'accord du central) : la retenue est échue, la raison est toujours là
        Assert.True(await refus.RetenirPourRefusAsync("RC-1", a, "autre", "Panne de courant", "poste7"));
        await copie.Donnees.ExecuterAsync("UPDATE patient_ordonnance_locale SET pris_le = now() - interval '20 minutes', prise_jusqua = now() - interval '10 minutes' WHERE dossier_id = 'RC-1'");

        var c = await refus.ConfirmerRetenuAsync("RC-1", (m, p) => JournalReleve("RC-1", m, p));
        Assert.NotNull(c);
        Assert.Equal((a, jourAvant + 1, semaineAvant + 1), (c!.UtilisateurId, c.Jour, c.Semaine));
        // Le refus : employé, raison, commentaire et poste gardés ; daté de la retenue, pas de la relève
        Assert.Equal(1, await copie.Donnees.LireAsync<int>(
            "SELECT count(*)::int FROM patient_refus_reception_locale WHERE dossier_id = 'RC-1' AND utilisateur_id = " + a +
            " AND motif = 'autre' AND commentaire = 'Panne de courant' AND poste = 'poste7' AND refuse_le BETWEEN now() - interval '21 minutes' AND now() - interval '19 minutes'"));
        // Photo effacée, ligne sortie de la file, raison vidée, effacement tracé
        Assert.False(await Enveloppe("RC-1"));
        Assert.Equal("effacee", await Etat("RC-1"));
        Assert.Equal("||", await Raison("RC-1"));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_ordonnance_ouverture WHERE dossier_id = 'RC-1' AND action = 'effacement'"));
        // Journal d'audit au nom de l'employé, marqué « relève »
        Assert.Equal(1, await copie.Donnees.LireAsync<int>(
            "SELECT count(*)::int FROM journal_audit WHERE action = 'patient_refus_reception' AND details ->> 'dossier' = 'RC-1' AND details ->> 'enregistre_par' = 'releve' AND details ->> 'motif' = 'autre' AND utilisateur_id = " + a));

        // Second passage (ordre rendu de nouveau, autre poste) : rien, le refus n'est jamais compté deux fois
        Assert.Null(await refus.ConfirmerRetenuAsync("RC-1", (m, p) => JournalReleve("RC-1", m, p)));
        Assert.Equal(1, await Refus("RC-1"));

        // Ordonnance libre, ou ouverte par un pharmacien (vraie prise) : aucun refus à enregistrer, rien n'est touché
        Assert.Null(await refus.ConfirmerRetenuAsync("RC-2", (m, p) => JournalReleve("RC-2", m, p)));
        Assert.True((await sql.PrendreAsync("RC-3", b, 15, DateTime.UtcNow)).Accordee);
        Assert.Null(await refus.ConfirmerRetenuAsync("RC-3", (m, p) => JournalReleve("RC-3", m, p)));
        Assert.Equal(0, await Refus("RC-2") + await Refus("RC-3"));
        Assert.True(await Enveloppe("RC-2"));
        Assert.True(await Enveloppe("RC-3"));
        // Dossier inconnu : rien
        Assert.Null(await refus.ConfirmerRetenuAsync("RC-inconnu", (m, p) => JournalReleve("RC-inconnu", m, p)));
    }
}
