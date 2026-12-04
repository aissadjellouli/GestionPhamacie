using System.Security.Cryptography;
using Npgsql;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;
using Pharma.Infrastructure.Patients.Qarib;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Tracodex Qarib, lot L1 (script 212) : réglage et accord (titulaire seul, refusé par la base pour un autre employé), clé publique (une seule en
/// service), enveloppes reçues (prise exclusive, jugement, refus qui efface la photo, purge à l'échéance), journal des ouvertures, classement des produits
/// (psychotrope, sensible), journal des actions dans la même transaction ; clé privée en fichier protégé (jamais en base).
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class QaribSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private static readonly DateTime Maintenant = DateTime.UtcNow;

    private static JournalDansTransaction J(string action) => new(action, "patient_reglage", null, new Dictionary<string, object?>(), null);

    private static DemandeRecue Demande(string dossier, string cleId, int rang = 1, DateTime? effacerAvant = null)
    {
        var env = RandomNumberGenerator.GetBytes(300);
        return new DemandeRecue(dossier, rang, cleId, "Patient 4F2A", "Fatima", env, Convert.ToHexStringLower(SHA256.HashData(env)), Maintenant, effacerAvant ?? Maintenant.AddDays(3),
            Maintenant.AddMinutes(30));
    }

    /// <summary>Protection factice : la clé privée n'est jamais lue ici que par le test lui-même.</summary>
    private sealed class ProtectionFactice : IProtectionDonnees
    {
        public string Description => "factice";
        public byte[] Proteger(byte[] clair, string usage) => clair.Select(b => (byte)(b ^ 0x5A)).ToArray();
        public byte[] Deproteger(byte[] protege, string usage) => protege.Select(b => (byte)(b ^ 0x5A)).ToArray();
    }

    [FactSql]
    public async Task Reglage_accord_et_cle_publique()
    {
        var sql = new QaribSql(copie.Source);
        var titulaire = await copie.Donnees.UtilisateurAsync();   // rôle de plus petit numéro : titulaire (rôle système)
        Assert.Equal(ReglageQarib.Vide, await sql.LireReglageAsync());
        Assert.Null(await sql.LireCleEnServiceAsync());

        // Jamais actif sans accord (contrainte), accord d'un non-titulaire refusé par la base
        await Assert.ThrowsAsync<PostgresException>(() => sql.EnregistrerReglageAsync(true, 1440, null, titulaire, J("r0")));
        await sql.EnregistrerReglageAsync(false, 720, 3, titulaire, J("patient_reglage"));
        var r = await sql.LireReglageAsync();
        Assert.Equal((false, 720, 3, false), (r.Active, r.DelaiRetraitMinutes, r.ReserveBoites, r.Accord));
        var employe = await EmployeAsync();
        var refus = await Assert.ThrowsAsync<PostgresException>(() => sql.EnregistrerAccordAsync(1, new string('a', 64), employe, J("a0")));
        Assert.Equal("P0001", refus.SqlState);
        Assert.False((await sql.LireReglageAsync()).Accord);
        await sql.EnregistrerAccordAsync(2, new string('a', 64), titulaire, J("patient_accord"));
        await sql.EnregistrerReglageAsync(true, 1440, null, titulaire, J("patient_reglage"));
        r = await sql.LireReglageAsync();
        Assert.Equal((true, true, 2, 1440, (int?)null), (r.Active, r.Accord, r.CharteVersion, r.DelaiRetraitMinutes, r.ReserveBoites));
        Assert.True(await sql.RetirerAccordAsync(titulaire, J("patient_accord_retire")));
        Assert.False(await sql.RetirerAccordAsync(titulaire, J("patient_accord_retire")));
        r = await sql.LireReglageAsync();
        Assert.Equal((false, false), (r.Active, r.Accord));
        Assert.NotNull(r.RetraitLeUtc);

        // Clé publique : la base contrôle la forme et l'identifiant ; une seule clé en service, l'ancienne est retirée
        var dossier = Path.Combine(Path.GetTempPath(), "pharma_qarib_" + Guid.NewGuid().ToString("N"));
        try
        {
            var magasin = new CleQaribFichier(dossier, new ProtectionFactice());
            var (id1, pub1) = magasin.Generer();
            Assert.True(magasin.Existe(id1));
            Assert.Equal(87, pub1.Length);
            await Assert.ThrowsAsync<PostgresException>(() => sql.EnregistrerCleAsync("0000000000000000", pub1, titulaire, J("c0")));   // identifiant qui ne vient pas de la clé
            await sql.EnregistrerCleAsync(id1, pub1, titulaire, J("patient_cle"));
            var (id2, pub2) = magasin.Generer();
            await sql.EnregistrerCleAsync(id2, pub2, titulaire, J("patient_cle"));
            var cles = await sql.ListerClesAsync();
            Assert.Equal([id2, id1], cles.Select(c => c.CleId));
            Assert.Null(cles[0].RetireeLeUtc);
            Assert.NotNull(cles[1].RetireeLeUtc);
            Assert.Equal(id2, (await sql.LireCleEnServiceAsync())!.CleId);
            Assert.Equal([2, 1], cles.Select(c => c.Version));

            // La clé privée est un fichier protégé : jamais le point de la clé publique en clair, jamais en base
            var fichier = Directory.GetFiles(dossier, "qarib-cle-*.dat");
            Assert.Equal(2, fichier.Length);
            magasin.Supprimer(id1);
            Assert.False(magasin.Existe(id1));
            Assert.True(magasin.Existe(id2));
        }
        finally { if (Directory.Exists(dossier)) Directory.Delete(dossier, true); }

        await using var cmd = copie.Verif.CreateCommand("SELECT count(*) FROM journal_audit WHERE action IN ('patient_reglage', 'patient_accord', 'patient_accord_retire', 'patient_cle')");
        Assert.Equal(6L, await cmd.ExecuteScalarAsync());   // une entrée par écriture réussie (les refus n'en écrivent pas)
    }

    [FactSql]
    public async Task Demandes_prise_jugement_refus_et_purge()
    {
        var sql = new QaribSql(copie.Source);
        var titulaire = await copie.Donnees.UtilisateurAsync();
        var autre = await EmployeAsync();
        var dossier = Path.Combine(Path.GetTempPath(), "pharma_qarib_" + Guid.NewGuid().ToString("N"));
        string cleId;
        try
        {
            var (id, pub) = new CleQaribFichier(dossier, new ProtectionFactice()).Generer();
            cleId = id;
            await sql.EnregistrerCleAsync(id, pub, titulaire, J("patient_cle"));
        }
        finally { if (Directory.Exists(dossier)) Directory.Delete(dossier, true); }

        Assert.True(await sql.RecevoirAsync(Demande("D-1", cleId), default));
        Assert.False(await sql.RecevoirAsync(Demande("D-1", cleId), default));   // déjà reçue : rien n'est réécrit
        Assert.True(await sql.RecevoirAsync(Demande("D-2", cleId, 2), default));
        Assert.True(await sql.RecevoirAsync(Demande("D-3", cleId, 3), default));
        Assert.True(await sql.RecevoirAsync(Demande("D-ECHU", cleId, 1, Maintenant.AddMinutes(1)), default));
        Assert.Equal(4, await sql.CompterEnveloppesAsync(cleId));

        var page = await sql.ListerAsync(RegleQarib.EtatAJuger, new DemandePage(1, 5));
        Assert.Equal(4, page.Total);
        Assert.Equal(2, (await sql.ListerAsync(null, new DemandePage(1, 5))).Lignes.Count(d => d.RangChoix == 1));
        var d1 = (await sql.LireAsync("D-1"))!;
        Assert.Equal(("Patient 4F2A", "Fatima", RegleQarib.EtatAJuger), (d1.Pseudonyme, d1.Prenom, d1.Etat));
        Assert.Null(await sql.LireAsync("inconnu"));
        var env = await sql.LireEnveloppeAsync("D-1");
        Assert.Equal((300, cleId), (env!.Value.Enveloppe.Length, env.Value.CleId));

        // Prise exclusive : l'autre employé attend la fin de la prise
        var p = await sql.PrendreAsync("D-1", titulaire, 15, Maintenant);
        Assert.True(p.Accordee);
        Assert.True(await sql.PriseParAsync("D-1", titulaire, Maintenant));
        Assert.False(await sql.PriseParAsync("D-1", autre, Maintenant));
        var refusee = await sql.PrendreAsync("D-1", autre, 15, Maintenant);
        Assert.False(refusee.Accordee);
        Assert.NotNull(refusee.PriseJusquaUtc);
        Assert.True((await sql.PrendreAsync("D-1", titulaire, 15, Maintenant.AddMinutes(5))).Accordee);   // renouvelée par le même employé
        Assert.True((await sql.PrendreAsync("D-1", autre, 15, Maintenant.AddMinutes(30))).Accordee);      // prise échue : reprise par l'autre
        Assert.False(await sql.RelacherAsync("D-1", titulaire));
        Assert.True(await sql.RelacherAsync("D-1", autre));
        Assert.Equal(RegleQarib.EtatAJuger, (await sql.LireAsync("D-1"))!.Etat);

        // Jugement conforme : seul celui qui tient la prise
        await sql.PrendreAsync("D-1", titulaire, 15, DateTime.UtcNow);
        Assert.False(await sql.MarquerConformeAsync("D-1", autre, new JournalDansTransaction("patient_jugement", "patient_ordonnance_locale", null, new Dictionary<string, object?>(), null)));
        Assert.True(await sql.MarquerConformeAsync("D-1", titulaire, new JournalDansTransaction("patient_jugement", "patient_ordonnance_locale", null, new Dictionary<string, object?>(), null)));
        var conforme = (await sql.LireAsync("D-1"))!;
        Assert.Equal((RegleQarib.EtatConforme, "conforme"), (conforme.Etat, conforme.Jugement));
        Assert.NotNull((await sql.LireEnveloppeAsync("D-1")));   // la photo reste jusqu'à l'échéance

        // Refus : la photo est effacée dans la même transaction, jugement et motif gardés ; un dossier effacé ne se reprend plus
        await sql.PrendreAsync("D-2", titulaire, 15, DateTime.UtcNow);
        Assert.True(await sql.RefuserAsync("D-2", titulaire, RegleQarib.MotifPsychotrope, new JournalDansTransaction("patient_jugement", "patient_ordonnance_locale", null,
            new Dictionary<string, object?> { ["motif"] = RegleQarib.MotifPsychotrope }, null)));
        var d2 = (await sql.LireAsync("D-2"))!;
        Assert.Equal((RegleQarib.EtatEffacee, "non_conforme", RegleQarib.MotifPsychotrope), (d2.Etat, d2.Jugement, d2.MotifRefus));
        Assert.Null(await sql.LireEnveloppeAsync("D-2"));
        Assert.False((await sql.PrendreAsync("D-2", titulaire, 15, DateTime.UtcNow)).Accordee);
        Assert.False(await sql.RefuserAsync("D-2", titulaire, RegleQarib.MotifExpiree, new JournalDansTransaction("x", null, null, new Dictionary<string, object?>(), null)));

        // Effacement immédiat et purge à l'échéance
        Assert.True(await sql.EffacerAsync("D-3"));
        Assert.False(await sql.EffacerAsync("D-3"));
        Assert.Equal(1, await sql.PurgerAsync(Maintenant.AddMinutes(2)));   // D-ECHU
        Assert.Equal(RegleQarib.EtatEffacee, (await sql.LireAsync("D-ECHU"))!.Etat);
        Assert.Equal(1, await sql.CompterEnveloppesAsync(cleId));           // D-1 seule garde sa photo

        // Journal des ouvertures : ajout seul, jugement et effacement tracés par la base
        await sql.EcrireOuvertureAsync("D-1", titulaire, "POSTE1", "ouverture");
        await using (var cmd = copie.Verif.CreateCommand("SELECT array_agg(action ORDER BY id) FROM patient_ordonnance_ouverture WHERE dossier_id IN ('D-1', 'D-2')"))
        {
            var actions = (string[])(await cmd.ExecuteScalarAsync())!;
            Assert.Equal(["jugement", "jugement", "effacement", "ouverture"], actions);
        }
        await using (var modif = copie.Verif.CreateCommand("UPDATE patient_ordonnance_ouverture SET poste = 'X'"))
            Assert.Equal("P0001", (await Assert.ThrowsAsync<PostgresException>(() => modif.ExecuteNonQueryAsync())).SqlState);
        await using (var supp = copie.Verif.CreateCommand("DELETE FROM patient_ordonnance_ouverture"))
            Assert.Equal("P0001", (await Assert.ThrowsAsync<PostgresException>(() => supp.ExecuteNonQueryAsync())).SqlState);

        // Journal des actions : un jugement conforme, un refus
        await using var j = copie.Verif.CreateCommand("SELECT count(*) FROM journal_audit WHERE action = 'patient_jugement'");
        Assert.Equal(2L, await j.ExecuteScalarAsync());
    }

    [FactSql]
    public async Task Classement_psychotrope_et_sensible_des_produits_du_catalogue()
    {
        var libre = await copie.Donnees.ProduitAsync();
        var psy = await copie.Donnees.ProduitAsync(psychotrope: true);
        var sensible = await copie.Donnees.ProduitAsync();
        await using (var cmd = copie.Verif.CreateCommand("UPDATE produit SET sensible = true WHERE id = $1"))
        {
            cmd.Parameters.AddWithValue(sensible);
            await cmd.ExecuteNonQueryAsync();
        }
        var lus = await new ClasseProduitsQaribSql(copie.Source).LireAsync([libre, psy, sensible, 999_999_999]);
        Assert.Equal(3, lus.Count);   // le produit inconnu est absent : l'application le refuse
        Assert.False(RegleQarib.PsychotropeOuSensible(lus.Single(p => p.Id == libre).Classe, lus.Single(p => p.Id == libre).Sensible));
        Assert.True(RegleQarib.PsychotropeOuSensible(lus.Single(p => p.Id == psy).Classe, lus.Single(p => p.Id == psy).Sensible));
        Assert.True(RegleQarib.PsychotropeOuSensible(lus.Single(p => p.Id == sensible).Classe, lus.Single(p => p.Id == sensible).Sensible));
    }

    private async Task<long> EmployeAsync()
    {
        await using var cmd = copie.Verif.CreateCommand("""
            INSERT INTO utilisateur (nom_complet, identifiant, mot_de_passe_hash, role_id)
            SELECT 'Vendeur Essai 212', 'vendeur212-' || substr(md5(random()::text), 1, 8), 'hash-essai', id FROM role WHERE NOT systeme ORDER BY id LIMIT 1
            RETURNING id
            """);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}
