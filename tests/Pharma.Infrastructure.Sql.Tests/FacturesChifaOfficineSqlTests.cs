using System.Data.OleDb;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Pharma.Application.Chifa;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Infrastructure.Chifa;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Test qui exige le fournisseur Access ACE.OLEDB.16.0 (Windows) pour fabriquer puis lire une base .mdb ; sinon IGNORÉ avec la raison.
/// </summary>
internal sealed class FactAceAttribute : FactAttribute
{
    public FactAceAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Fournisseur Access indisponible hors Windows, test ignoré.";
        else if (Type.GetTypeFromProgID("ADOX.Catalog") is null) Skip = "ADOX absent, test ignoré.";
        else if (!AceDisponible()) Skip = $"Fournisseur {LecteurCopieStockChifa.Fournisseur} absent, test ignoré.";
    }

    private static bool AceDisponible()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { return new OleDbEnumerator().GetElements().Rows.Cast<System.Data.DataRow>().Any(r => $"{r["SOURCES_NAME"]}" == LecteurCopieStockChifa.Fournisseur); }
        catch (Exception e) when (e is InvalidOperationException or OleDbException or PlatformNotSupportedException) { return false; }
    }
}

/// <summary>
/// Copie de STOCK.mdb FABRIQUÉE (aucune donnée réelle) : même structure que la base de CHIFA-Officine 3.0.4.7 (tables facture,
/// detail_facture, bordereau), créée par ADOX dans un dossier temporaire du test.
/// </summary>
internal static class StockMdbFabrique
{
    public static string Creer(string dossier)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        Directory.CreateDirectory(dossier);
        var fichier = Path.Combine(dossier, "STOCK.mdb");
        var chaine = $"Provider={LecteurCopieStockChifa.Fournisseur};Data Source={fichier};Jet OLEDB:Engine Type=5";
        dynamic catalogue = Activator.CreateInstance(Type.GetTypeFromProgID("ADOX.Catalog")!)!;
        catalogue.Create(chaine);
        catalogue.ActiveConnection.Close();
        using var cx = new OleDbConnection($"Provider={LecteurCopieStockChifa.Fournisseur};Data Source={fichier}");
        cx.Open();
        void Executer(string sql, params object?[] valeurs)
        {
            using var c = new OleDbCommand(sql, cx);
            foreach (var v in valeurs) c.Parameters.AddWithValue("?", v ?? DBNull.Value);
            c.ExecuteNonQuery();
        }
        Executer("""
            CREATE TABLE facture (num_fact TEXT(8), num_bord TEXT(6), date_fact DATETIME, date_soin DATETIME, maj_fae CURRENCY, mont_maj CURRENCY,
                mont_as CURRENCY, mont_ps CURRENCY, mont_fact CURRENCY, total_mont_ps CURRENCY, type_maj TEXT(50), caisse TEXT(10))
            """);
        Executer("""
            CREATE TABLE detail_facture (num_fact TEXT(8), num_enreg TEXT(5), prix CURRENCY, duree_trait SMALLINT, quantite SMALLINT, mont CURRENCY,
                mont_as CURRENCY, mont_ps CURRENCY)
            """);
        Executer("CREATE TABLE bordereau (num_bord TEXT(6), etat TEXT(1), caisse TEXT(10))");
        // Factures fabriquées : deux valides, trois ignorées (n° invalide, date absente, code CNAS invalide)
        void Facture(string? n, string? bord, DateTime? date, decimal total, string caisse) =>
            Executer("INSERT INTO facture VALUES (?, ?, ?, ?, 5, 0, ?, ?, ?, ?, 'Aucune Majoration', ?)",
                n, bord, date, date?.AddDays(-1), total * 0.2m, total * 0.8m, total, total * 0.8m + 5, caisse);
        Facture("00001926", "000926", new DateTime(2026, 11, 3), 300, "CNAS");
        Facture("00002926", null, new DateTime(2026, 11, 10), 100, "CASNOS");
        Facture("ESSAI", null, new DateTime(2026, 11, 10), 100, "CNAS");
        Facture("00003926", null, null, 100, "CNAS");
        Facture("00004926", null, new DateTime(2026, 11, 12), 100, "CNAS");
        Executer("INSERT INTO detail_facture VALUES ('00001926', '07607', 100, 30, 2, 200, 40, 160)");
        Executer("INSERT INTO detail_facture VALUES ('00001926', '00010', 100, 15, 1, 100, 20, 80)");
        Executer("INSERT INTO detail_facture VALUES ('00002926', '00010', 100, 15, 1, 100, 20, 80)");
        Executer("INSERT INTO detail_facture VALUES ('00004926', 'AB', 100, 15, 1, 100, 20, 80)");
        Executer("INSERT INTO bordereau VALUES ('000926', 'E', NULL)");
        return fichier;
    }

    /// <summary>
    /// Copie FABRIQUÉE aux colonnes en texte (date des soins, montant d'une ligne) ou en réel (quantité), pour les valeurs illisibles : date
    /// en texte, quantité hors bornes, montant illisible, n° en double.
    /// </summary>
    public static string CreerAvecAnomalies(string dossier)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        Directory.CreateDirectory(dossier);
        var fichier = Path.Combine(dossier, "STOCK.mdb");
        dynamic catalogue = Activator.CreateInstance(Type.GetTypeFromProgID("ADOX.Catalog")!)!;
        catalogue.Create($"Provider={LecteurCopieStockChifa.Fournisseur};Data Source={fichier};Jet OLEDB:Engine Type=5");
        catalogue.ActiveConnection.Close();
        using var cx = new OleDbConnection($"Provider={LecteurCopieStockChifa.Fournisseur};Data Source={fichier}");
        cx.Open();
        void Executer(string sql, params object?[] valeurs)
        {
            using var c = new OleDbCommand(sql, cx);
            foreach (var v in valeurs) c.Parameters.AddWithValue("?", v ?? DBNull.Value);
            c.ExecuteNonQuery();
        }
        Executer("""
            CREATE TABLE facture (num_fact TEXT(8), num_bord TEXT(6), date_fact DATETIME, date_soin TEXT(20), maj_fae CURRENCY, mont_maj CURRENCY,
                mont_as CURRENCY, mont_ps CURRENCY, mont_fact CURRENCY, total_mont_ps CURRENCY, type_maj TEXT(50), caisse TEXT(10))
            """);
        Executer("""
            CREATE TABLE detail_facture (num_fact TEXT(8), num_enreg TEXT(5), prix CURRENCY, duree_trait SMALLINT, quantite DOUBLE, mont TEXT(20),
                mont_as CURRENCY, mont_ps CURRENCY)
            """);
        Executer("CREATE TABLE bordereau (num_bord TEXT(6), etat TEXT(1), caisse TEXT(10))");
        void Facture(string n, DateTime date, string? soins, decimal total) =>
            Executer("INSERT INTO facture VALUES (?, NULL, ?, ?, 0, 0, ?, ?, ?, ?, 'Aucune Majoration', 'CNAS')", n, date, soins, total * 0.2m, total * 0.8m, total, total * 0.8m);
        Facture("00005926", new DateTime(2026, 11, 3), null, 100);           // reprise
        Facture("00005926", new DateTime(2026, 11, 3), null, 200);           // même n° : doublon
        Facture("00006926", new DateTime(2026, 11, 4), "03/11/2026", 100);   // date des soins en texte : jamais analysée, ignorée
        Facture("00007926", new DateTime(2026, 11, 4), null, 100);           // quantité hors bornes
        Facture("00008926", new DateTime(2026, 11, 5), null, 100);           // montant de ligne illisible
        Executer("INSERT INTO detail_facture VALUES ('00005926', '00010', 100, 15, 1, '100', 20, 80)");
        Executer("INSERT INTO detail_facture VALUES ('00007926', '00010', 100, 15, 1e12, '100', 20, 80)");
        Executer("INSERT INTO detail_facture VALUES ('00008926', '00010', 100, 15, 1, 'cent', 20, 80)");
        return fichier;
    }
}

/// <summary>Lecture d'une copie de STOCK.mdb fabriquée (lot B) : lecture seule, copie privée, fichier réglé jamais modifié.</summary>
public sealed class LecteurCopieStockChifaTests
{
    [FactAce]
    public async Task Lit_la_copie_sans_la_modifier_ni_la_verrouiller()
    {
        var dossier = Path.Combine(Path.GetTempPath(), "essai-stock-" + Guid.NewGuid().ToString("N"));
        try
        {
            var fichier = StockMdbFabrique.Creer(dossier);
            var avant = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(fichier)));
            var dateAvant = File.GetLastWriteTimeUtc(fichier);

            var copie = await new LecteurCopieStockChifa(fichier, NullLogger<LecteurCopieStockChifa>.Instance).LireAsync();

            Assert.Equal("STOCK.mdb", copie.Fichier);
            Assert.Equal(avant, copie.Sha256);
            Assert.Equal(3, copie.Ignorees);
            Assert.Equal(["00001926", "00002926"], copie.Factures.Select(f => f.Numero).Order());
            var f1 = copie.Factures.Single(f => f.Numero == "00001926");
            Assert.Equal(("000926", "E", "CNAS"), (f1.NumBordereau, f1.EtatBordereau, f1.Caisse));
            Assert.Equal(new DateOnly(2026, 11, 2), f1.DateSoins);
            Assert.Equal((300m, 245m, 5m), (f1.MontantOrdonnance, f1.TotalOrganisme, f1.Fae));
            Assert.Equal(["00010", "07607"], f1.Lignes.Select(l => l.CodeCnas));   // ordre stable : code CNAS
            Assert.Equal((2, 30, 160m), (f1.Lignes[1].Quantite, f1.Lignes[1].DureeJours!.Value, f1.Lignes[1].PartOrganisme));
            Assert.Null(copie.Factures.Single(f => f.Numero == "00002926").EtatBordereau);

            // Le fichier réglé n'a pas changé et aucun fichier de verrou n'a été laissé à côté
            Assert.Equal(avant, Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(fichier))));
            Assert.Equal(dateAvant, File.GetLastWriteTimeUtc(fichier));
            Assert.Equal(["STOCK.mdb"], Directory.GetFiles(dossier).Select(Path.GetFileName));
        }
        finally
        {
            try { Directory.Delete(dossier, true); } catch (IOException) { }
        }
    }

    [FactAce]
    public async Task Copie_absente_ou_structure_inattendue_refus_clair()
    {
        var absente = await Assert.ThrowsAsync<RegleMetierException>(() =>
            new LecteurCopieStockChifa(@"C:\introuvable\STOCK.mdb", NullLogger<LecteurCopieStockChifa>.Instance).LireAsync());
        Assert.Contains("introuvable", absente.Message);
        Assert.Contains("non réglée", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            new LecteurCopieStockChifa(" ", NullLogger<LecteurCopieStockChifa>.Instance).LireAsync())).Message);

        var dossier = Path.Combine(Path.GetTempPath(), "essai-stock-" + Guid.NewGuid().ToString("N"));
        try
        {
            var fichier = StockMdbFabrique.Creer(dossier);
            if (!OperatingSystem.IsWindows()) return;
            using (var cx = new OleDbConnection($"Provider={LecteurCopieStockChifa.Fournisseur};Data Source={fichier}"))
            {
                cx.Open();
                using var c = new OleDbCommand("ALTER TABLE facture DROP COLUMN total_mont_ps", cx);
                c.ExecuteNonQuery();
            }
            var e = Assert.Throws<RegleMetierException>(() => LecteurCopieStockChifa.LireFichier(fichier));
            Assert.Contains("facture.total_mont_ps", e.Message);
        }
        finally
        {
            try { Directory.Delete(dossier, true); } catch (IOException) { }
        }
    }

    [FactAce]
    public async Task Dossier_prive_supprime_apres_la_lecture_et_restes_anciens_purges()
    {
        var dossier = Path.Combine(Path.GetTempPath(), "essai-stock-" + Guid.NewGuid().ToString("N"));
        var racine = Path.Combine(dossier, "temp");
        try
        {
            var fichier = StockMdbFabrique.Creer(dossier);
            Directory.CreateDirectory(racine);
            var ancien = Directory.CreateDirectory(Path.Combine(racine, LecteurCopieStockChifa.PrefixeTemporaire + "ancien")).FullName;
            File.WriteAllText(Path.Combine(ancien, "copie.mdb"), "reste");
            Directory.SetLastWriteTimeUtc(ancien, DateTime.UtcNow.AddHours(-2));
            var recent = Directory.CreateDirectory(Path.Combine(racine, LecteurCopieStockChifa.PrefixeTemporaire + "recent")).FullName;
            var autre = Directory.CreateDirectory(Path.Combine(racine, "autre-dossier")).FullName;
            Directory.SetLastWriteTimeUtc(autre, DateTime.UtcNow.AddHours(-2));

            var copie = await new LecteurCopieStockChifa(fichier, NullLogger<LecteurCopieStockChifa>.Instance, racine).LireAsync();

            Assert.Equal(2, copie.Factures.Count);
            // Dossier privé de la lecture supprimé ; reste ancien purgé ; dossier récent (lecture en cours possible) et autre dossier gardés
            Assert.Equal([autre, recent], Directory.GetDirectories(racine).Order());
        }
        finally
        {
            try { Directory.Delete(dossier, true); } catch (IOException) { }
        }
    }

    [FactAce]
    public void Valeurs_illisibles_hors_bornes_ou_doublons_ignorees_sans_faire_echouer_la_lecture()
    {
        var dossier = Path.Combine(Path.GetTempPath(), "essai-stock-" + Guid.NewGuid().ToString("N"));
        try
        {
            var fichier = StockMdbFabrique.CreerAvecAnomalies(dossier);
            var (factures, ignorees, doublons) = LecteurCopieStockChifa.LireFichier(fichier);
            var f = Assert.Single(factures);
            Assert.Equal(("00005926", new DateOnly(2026, 11, 3)), (f.Numero, f.DateFacture));
            Assert.Equal(1, doublons);
            Assert.Equal(4, ignorees);   // date en texte, quantité hors bornes, montant illisible, doublon
        }
        finally
        {
            try { Directory.Delete(dossier, true); } catch (IOException) { }
        }
    }

    [FactAce]
    public void Fichier_abime_refus_clair_sans_chemin_du_serveur()
    {
        var dossier = Path.Combine(Path.GetTempPath(), "essai-stock-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dossier);
            var fichier = Path.Combine(dossier, "STOCK.mdb");
            File.WriteAllBytes(fichier, new byte[4096]);
            var e = Assert.Throws<RegleMetierException>(() => LecteurCopieStockChifa.LireFichier(fichier));
            Assert.DoesNotContain(dossier, e.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("STOCK.mdb", e.Message);
        }
        finally
        {
            try { Directory.Delete(dossier, true); } catch (IOException) { }
        }
    }
}

/// <summary>Règles de conversion du lecteur de STOCK.mdb (sans fournisseur Access).</summary>
public sealed class ConversionsCopieStockChifaTests
{
    [Fact]
    public void Date_native_seulement_jamais_de_texte_analyse()
    {
        Assert.Equal(new DateOnly(2026, 11, 3), LecteurCopieStockChifa.DateDe(new DateTime(2026, 11, 3, 10, 0, 0)));
        Assert.Throws<FormatException>(() => LecteurCopieStockChifa.DateDe("03/11/2026"));
        Assert.Throws<FormatException>(() => LecteurCopieStockChifa.DateDe("11/30/2026"));
        Assert.Throws<FormatException>(() => LecteurCopieStockChifa.DateDe("2026-11-03"));
        Assert.Throws<FormatException>(() => LecteurCopieStockChifa.DateDe(45000));
    }

    [Fact]
    public void Entier_hors_bornes_refuse()
    {
        Assert.Null(LecteurCopieStockChifa.EntierBorne(null));
        Assert.Equal(30, LecteurCopieStockChifa.EntierBorne(30));
        Assert.Throws<OverflowException>(() => LecteurCopieStockChifa.EntierBorne((long)int.MaxValue + 1));
        Assert.Throws<OverflowException>(() => LecteurCopieStockChifa.EntierBorne(-1));
    }

    [Fact]
    public void Ordre_des_lignes_sur_toutes_les_colonnes_empreinte_stable()
    {
        LigneFactureSignee[] lignes =
        [
            new("00010", 100, 1, 15, 100, 20, 80), new("00010", 100, 1, 30, 100, 20, 80), new("00010", 100, 1, 15, 100, 30, 70),
            new("07607", 50, 2, null, 100, 20, 80)
        ];
        FactureSignee F(IEnumerable<LigneFactureSignee> l) => new("00042126", new DateOnly(2026, 11, 20), null, null, null, "CNAS", 300, 60, 240, null, 0, 0, 240,
            LecteurCopieStockChifa.OrdonnerLignes(l));
        var reference = F(lignes).Empreinte();
        Assert.Equal(reference, F(lignes.Reverse()).Empreinte());
        Assert.Equal(reference, F([lignes[2], lignes[0], lignes[3], lignes[1]]).Empreinte());
    }
}

/// <summary>
/// Factures signées enregistrées en base (script 206) sur une copie jetable : lecture, relecture identique, facture changée, liste des
/// non traitées par mois, rapprochement avec une vente validée, exclusion et rétablissement, contrôle avant signature.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class FacturesChifaOfficineSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private static FactureSignee F(string n, DateOnly date, string? etat = null, int quantite = 2) =>
        new(n, date, date.AddDays(-1), "000926", etat, "CNAS", 300, 60, 240, "Aucune Majoration", 0, 5, 245,
            [new LigneFactureSignee("07607", 100, quantite, 30, 100m * quantite, 20m * quantite, 80m * quantite), new LigneFactureSignee("00010", 100, 1, 15, 100, 20, 80)]);

    private static CopieStockLue Copie(params FactureSignee[] f) => new("STOCK.mdb", 4096, DateTime.UtcNow, new string('b', 64), f, 0);

    [FactSql]
    public async Task Lecture_relecture_liste_rapprochement_et_exclusion()
    {
        var u = await copie.Donnees.UtilisateurAsync();
        var sql = new FacturesChifaOfficineSql(copie.Source);
        var nov = new DateOnly(2026, 11, 5);
        var oct = new DateOnly(2026, 10, 20);

        var l1 = await sql.EnregistrerAsync(Copie(F("99000126", nov), F("99000226", nov), F("99000326", oct)), u);
        Assert.Equal((3, 6, 3, 0), (l1.Factures, l1.Lignes, l1.Nouvelles, l1.Modifiees));
        Assert.Equal(l1.Id, (await sql.DerniereLectureAsync())!.Id);

        // Relecture identique : rien de nouveau ; bordereau clos sur une facture : modifiée, lignes réécrites
        var l2 = await sql.EnregistrerAsync(Copie(F("99000126", nov), F("99000226", nov, "E", quantite: 3), F("99000326", oct)), u);
        Assert.Equal((0, 1), (l2.Nouvelles, l2.Modifiees));
        var modifiee = (await sql.LireAsync("99000226"))!;
        Assert.Equal(("E", 4), (modifiee.EtatBordereau, modifiee.Boites));
        Assert.False(modifiee.AbsenteDerniereCopie);

        // Une facture absente de la copie suivante : gardée, signalée
        await sql.EnregistrerAsync(Copie(F("99000126", nov), F("99000226", nov, "E", quantite: 3)), u);
        Assert.True((await sql.LireAsync("99000326"))!.AbsenteDerniereCopie);

        // Mois de novembre, non traitées : 2 ; une vente validée du n° 99000126 la rapproche
        var nonTraitees = new FiltreFacturesChifaOfficine(null, "2026-11", FiltreFacturesChifaOfficine.NonTraitees);
        Assert.Equal(2, (await sql.ListerAsync(nonTraitees, new DemandePage(1, 10))).Total);
        var vente = await copie.Donnees.VenteValideeAsync(u, total: 300);
        await using (var c = copie.Verif.CreateCommand("UPDATE vente SET chifa_facture = '99000126' WHERE id = $1"))
        {
            c.Parameters.AddWithValue(vente);
            await c.ExecuteNonQueryAsync();
        }
        var page = await sql.ListerAsync(nonTraitees, new DemandePage(1, 10));
        Assert.Equal(["99000226"], page.Lignes.Select(f => f.Numero));
        Assert.Equal(vente, (await sql.LireAsync("99000126"))!.VenteId);
        Assert.Equal(1, (await sql.ListerAsync(nonTraitees with { Etat = FiltreFacturesChifaOfficine.Rapprochees }, new DemandePage(1, 10))).Total);
        Assert.Equal(new SyntheseChifaOfficine(1, 245), await sql.SyntheseAsync("2026-11"));
        Assert.Equal(1, (await sql.ListerAsync(new FiltreFacturesChifaOfficine("000226", null, FiltreFacturesChifaOfficine.Toutes), new DemandePage(1, 10))).Total);

        // Exclusion : jamais sur une facture rapprochée ; réversible ; gardée à la relecture
        Assert.False(await sql.ExclureAsync("99000126", "autre", "essai", u));
        Assert.True(await sql.ExclureAsync("99000226", "autre", "Facture d'essai", u));
        Assert.False(await sql.ExclureAsync("99000226", "autre", "Facture d'essai", u));
        await sql.EnregistrerAsync(Copie(F("99000126", nov), F("99000226", nov, "O", quantite: 3)), u);
        var exclue = (await sql.LireAsync("99000226"))!;
        Assert.Equal(("O", "Autre : Facture d'essai"), (exclue.EtatBordereau, exclue.Exclusion));
        Assert.Equal(0, (await sql.ListerAsync(nonTraitees, new DemandePage(1, 10))).Total);
        Assert.True(await sql.RetablirAsync("99000226"));
        Assert.False(await sql.RetablirAsync("99000226"));
        Assert.Equal(1, (await sql.ListerAsync(nonTraitees, new DemandePage(1, 10))).Total);

        // Lignes : nom CNAS de la nomenclature (script 204), rang dans l'ordre lu
        var lignes = await sql.LignesAsync("99000226");
        Assert.Equal([1, 2], lignes.Select(l => l.Rang));
        Assert.NotNull(lignes[0].NomCnas);
    }

    [FactSql]
    public async Task Doublon_de_numero_enregistre_une_fois_et_compte_dans_les_ignorees()
    {
        var u = await copie.Donnees.UtilisateurAsync();
        var nov = new DateOnly(2025, 6, 6);   // hors du mois des autres essais de la classe
        var l = await new FacturesChifaOfficineSql(copie.Source).EnregistrerAsync(
            new CopieStockLue("STOCK.mdb", 4096, DateTime.UtcNow, new string('c', 64), [F("99000926", nov), F("99000926", nov, quantite: 5)], 2), u);
        Assert.Equal((1, 2, 3), (l.Factures, l.Lignes, l.Ignorees));   // 2 ignorées par le lecteur + 1 doublon
    }

    [FactSql]
    public async Task Controle_avant_signature_stock_vendable_et_code_cnas()
    {
        var p = await copie.Donnees.ProduitAsync();
        await copie.Donnees.LotAsync(p, 3);
        await copie.Donnees.LotAsync(p, 5, bloque: true);
        await copie.Donnees.LotAsync(p, 7, peremption: DateOnly.FromDateTime(DateTime.Today));
        await using (var c = copie.Verif.CreateCommand("UPDATE produit SET remboursable = true, tarif_reference = 90 WHERE id = $1"))
        {
            c.Parameters.AddWithValue(p);
            await c.ExecuteNonQueryAsync();
        }
        var lu = Assert.Single(await new ProduitsControleChifaSql(copie.Source).LireAsync([p], DateOnly.FromDateTime(DateTime.Today)));
        Assert.Equal(3, lu.StockVendable);   // lot bloqué et lot périmé du jour écartés, comme Lot.EstVendable
        Assert.True(lu.Remboursable);
        Assert.Null(lu.CodeCnas);            // produit d'essai sans correspondance CNAS : écart « sans code CNAS » au contrôle
    }
}
