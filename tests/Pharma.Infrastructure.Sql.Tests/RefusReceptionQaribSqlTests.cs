using System.Security.Cryptography;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;
using Pharma.Infrastructure.Patients.Qarib;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Refus à la réception (script 216) sur une vraie base : l'ordonnance est retenue pour le refus (état « à juger » conservé, prise de 2 minutes), rendue si le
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
        Assert.True(await refus.RetenirPourRefusAsync("RR-1", a));
        Assert.Equal("a_juger", await Etat("RR-1"));
        Assert.Equal(a, await PrisPar("RR-1"));
        // Même employé : toujours accordée ; un collègue : refusée, la prise de l'autre est intacte
        Assert.True(await refus.RetenirPourRefusAsync("RR-1", a));
        Assert.False(await refus.RetenirPourRefusAsync("RR-1", b));
        Assert.Equal(a, await PrisPar("RR-1"));
        // Rendue par un autre : sans effet ; rendue par son auteur : libre pour le collègue
        await refus.RendreApresRefusAsync("RR-1", b);
        Assert.Equal(a, await PrisPar("RR-1"));
        await refus.RendreApresRefusAsync("RR-1", a);
        Assert.Equal(0, await PrisPar("RR-1"));
        Assert.True(await refus.RetenirPourRefusAsync("RR-1", b));

        // Prise échue : accordée à un autre
        await copie.Donnees.ExecuterAsync("UPDATE patient_ordonnance_locale SET prise_jusqua = now() - interval '1 minute' WHERE dossier_id = 'RR-1'");
        Assert.True(await refus.RetenirPourRefusAsync("RR-1", a));
        Assert.Equal(a, await PrisPar("RR-1"));

        // Vraie prise d'un pharmacien (état « prise ») : refusée à tous, y compris à lui-même (il doit juger ou signaler)
        Assert.True((await sql.PrendreAsync("RR-2", b, 15, DateTime.UtcNow)).Accordee);
        Assert.False(await refus.RetenirPourRefusAsync("RR-2", a));
        Assert.False(await refus.RetenirPourRefusAsync("RR-2", b));
        Assert.Equal("prise", await Etat("RR-2"));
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
        Assert.True(await refus.RetenirPourRefusAsync("RE-2", b));
        var avant = await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_refus_reception_locale WHERE dossier_id = 'RE-2'");
        r = await refus.EnregistrerAsync("RE-2", a, "poste1", "surcharge", null, J());
        Assert.False(r.Effacee);
        Assert.True(await Enveloppe("RE-2"));
        Assert.Equal(b, await PrisPar("RE-2"));
        Assert.Equal(avant + 1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_refus_reception_locale WHERE dossier_id = 'RE-2'"));
        Assert.Equal(0, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_ordonnance_ouverture WHERE dossier_id = 'RE-2' AND action = 'effacement'"));

        // Retenu par soi-même : effacée
        Assert.True(await refus.RetenirPourRefusAsync("RE-3", a));
        r = await refus.EnregistrerAsync("RE-3", a, "poste1", "surcharge", null, J());
        Assert.True(r.Effacee);
        Assert.False(await Enveloppe("RE-3"));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_ordonnance_ouverture WHERE dossier_id = 'RE-3' AND action = 'effacement'"));
    }
}
