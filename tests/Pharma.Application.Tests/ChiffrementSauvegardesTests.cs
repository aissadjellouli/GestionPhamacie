using System.Security.Cryptography;
using System.Text;
using Pharma.Application.Commun;
using Pharma.Application.Sauvegardes;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests;

/// <summary>
/// Chiffrement des sauvegardes (script 251) : format PHOSAV01 (AES-256-GCM par blocs, clé de fichier enveloppée RSA-OAEP-SHA256),
/// fichier de clé de restauration (mot de passe ET code de secours), refus d'un fichier altéré ou tronqué, cas d'usage.
/// </summary>
public class ChiffrementSauvegardesTests
{
    private const string MotDePasse = "Sauvegardes-Officine-2026";
    private const int IterationsEssai = 100_000;   // minimum accepté (vitesse des tests) ; 600 000 en service (CleRestauration.IterationsParDefaut)
    private static readonly DateTime Maintenant = new(2026, 12, 13, 9, 0, 0, DateTimeKind.Utc);

    private static readonly Lazy<CleRestaurationCreee> Cle = new(() => CleRestauration.Creer(MotDePasse, Maintenant, IterationsEssai));

    private static byte[] Chiffrer(byte[] clair, int tailleBloc = 4096)
    {
        using var source = new MemoryStream(clair);
        using var destination = new MemoryStream();
        ChiffrementSauvegarde.Chiffrer(source, destination, Cle.Value.ClePublique, tailleBloc);
        return destination.ToArray();
    }

    private static byte[] Dechiffrer(byte[] chiffre, string secret = MotDePasse)
    {
        using var cle = CleRestauration.Ouvrir(Cle.Value.FichierCle, secret);
        using var source = new MemoryStream(chiffre);
        using var destination = new MemoryStream();
        ChiffrementSauvegarde.Dechiffrer(source, destination, cle.ClePrivee);
        return destination.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4096)]          // exactement un bloc
    [InlineData(4096 * 3 + 17)] // plusieurs blocs, le dernier incomplet
    public void Aller_retour_rend_le_fichier_a_l_identique(int taille)
    {
        var clair = RandomNumberGenerator.GetBytes(taille);
        var chiffre = Chiffrer(clair);
        Assert.True(chiffre.AsSpan().StartsWith("PHOSAV01"u8));
        if (taille > 64) Assert.Equal(-1, chiffre.AsSpan().IndexOf(clair.AsSpan(0, 64)));   // rien du contenu en clair
        Assert.Equal(clair, Dechiffrer(chiffre));
    }

    [Fact]
    public void Code_de_secours_ouvre_la_cle_saisi_en_minuscules_avec_espaces_et_confusions()
    {
        var code = Cle.Value.CodeSecours;
        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{5}(-[0-9A-HJKMNP-TV-Z]{5}){4}$", code);
        var saisi = code.Replace("-", " ").ToLowerInvariant().Replace('0', 'o').Replace('1', 'l');
        var clair = Encoding.UTF8.GetBytes("ventes du jour");
        Assert.Equal(clair, Dechiffrer(Chiffrer(clair), saisi));
        using var ouverte = CleRestauration.Ouvrir(Cle.Value.FichierCle, saisi);
        Assert.Equal(CleRestauration.CodeSecours, ouverte.SecretUtilise);
        using var parMotDePasse = CleRestauration.Ouvrir(Cle.Value.FichierCle, MotDePasse);
        Assert.Equal(CleRestauration.MotDePasse, parMotDePasse.SecretUtilise);
    }

    [Theory]
    [InlineData("mauvais-mot-de-passe")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("AAAAA-AAAAA-AAAAA-AAAAA-AAAAA")]
    public void Mot_de_passe_ou_code_faux_refuse(string? secret)
    {
        var ex = Assert.Throws<RegleMetierException>(() => CleRestauration.Ouvrir(Cle.Value.FichierCle, secret));
        Assert.Equal(CleRestauration.RefusSecret, ex.Message);
    }

    [Fact]
    public void Fichier_de_cle_ne_contient_ni_cle_privee_ni_secret_en_clair()
    {
        var texte = Encoding.UTF8.GetString(Cle.Value.FichierCle);
        Assert.DoesNotContain(MotDePasse, texte);
        Assert.DoesNotContain(Cle.Value.CodeSecours, texte);
        using var ouverte = CleRestauration.Ouvrir(Cle.Value.FichierCle, MotDePasse);
        var prive = Convert.ToBase64String(ouverte.ClePrivee.ExportPkcs8PrivateKey());
        Assert.DoesNotContain(prive[..40], texte);
        Assert.Equal(Cle.Value.Empreinte, CleRestauration.LirePublique(Cle.Value.FichierCle).Empreinte);
    }

    [Fact]
    public void Fichier_de_cle_altere_refuse()
    {
        var f = (byte[])Cle.Value.FichierCle.Clone();
        var i = Encoding.UTF8.GetString(f).IndexOf("\"chiffre\"", StringComparison.Ordinal) + 14;
        f[i] = (byte)(f[i] == (byte)'A' ? 'B' : 'A');
        Assert.Throws<RegleMetierException>(() => CleRestauration.Ouvrir(f, MotDePasse));
    }

    [Theory]
    [InlineData("contenu")]
    [InlineData("en-tete")]
    [InlineData("tronque")]
    [InlineData("tronque-bloc-entier")]
    [InlineData("ajout")]
    public void Sauvegarde_alteree_ou_tronquee_refusee(string alteration)
    {
        var chiffre = Chiffrer(RandomNumberGenerator.GetBytes(4096 * 2 + 100));
        var abime = alteration switch
        {
            "contenu" => Inverser(chiffre, chiffre.Length - 200),
            "en-tete" => Inverser(chiffre, chiffre.Length - (4096 * 2 + 100) - 3 * 16 - 2),   // taille de bloc (dans l'en-tête)
            "tronque" => chiffre[..^10],
            "tronque-bloc-entier" => chiffre[..^(100 + 16)],   // dernier bloc retiré : l'avant-dernier n'est pas marqué « dernier »
            _ => [.. chiffre, 1, 2, 3]
        };
        var ex = Assert.Throws<RegleMetierException>(() => Dechiffrer(abime));
        Assert.True(ex.Message == ChiffrementSauvegarde.RefusAlteree || ex.Message == ChiffrementSauvegarde.RefusFormat, ex.Message);
    }

    [Fact]
    public void Sauvegarde_d_une_autre_cle_refusee_avec_un_message_clair()
    {
        var autre = CleRestauration.Creer(MotDePasse, Maintenant, IterationsEssai);
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("x"));
        using var chiffre = new MemoryStream();
        ChiffrementSauvegarde.Chiffrer(source, chiffre, autre.ClePublique, 4096);
        var ex = Assert.Throws<RegleMetierException>(() => Dechiffrer(chiffre.ToArray()));
        Assert.Contains("autre clé", ex.Message);
    }

    [Fact]
    public void Fichiers_reperes_par_extension_et_nom_en_clair()
    {
        Assert.True(ChiffrementSauvegarde.EstChiffre(@"E:\Sauvegardes\pharmacie_20261213_220000.dump.pochif"));
        Assert.False(ChiffrementSauvegarde.EstChiffre(@"E:\Sauvegardes\pharmacie_20261213_220000.dump"));
        Assert.Equal("ordonnance.pdf", ChiffrementSauvegarde.NomEnClair("ordonnance.pdf.pochif"));
        Assert.Null(CleRestauration.NormaliserCode("trop-court"));
    }

    [Fact]
    public void Fichier_chiffre_sur_disque_et_rien_ne_reste_si_le_dechiffrement_echoue()
    {
        var dossier = Directory.CreateTempSubdirectory("tracodex-chiffrement-").FullName;
        try
        {
            var clair = Path.Combine(dossier, "base.dump");
            File.WriteAllBytes(clair, RandomNumberGenerator.GetBytes(50_000));
            var chiffre = Path.Combine(dossier, "base.dump.pochif");
            ChiffrementSauvegarde.ChiffrerFichier(clair, chiffre, Cle.Value.ClePublique);
            using var cle = CleRestauration.Ouvrir(Cle.Value.FichierCle, MotDePasse);
            var rendu = Path.Combine(dossier, "rendu.dump");
            ChiffrementSauvegarde.DechiffrerFichier(chiffre, rendu, cle.ClePrivee);
            Assert.Equal(File.ReadAllBytes(clair), File.ReadAllBytes(rendu));

            var octets = File.ReadAllBytes(chiffre);
            File.WriteAllBytes(chiffre, Inverser(octets, octets.Length - 30));
            var abime = Path.Combine(dossier, "abime.dump");
            Assert.Throws<RegleMetierException>(() => ChiffrementSauvegarde.DechiffrerFichier(chiffre, abime, cle.ClePrivee));
            Assert.False(File.Exists(abime));
            Assert.Empty(Directory.GetFiles(dossier, "*.partiel"));
        }
        finally { Directory.Delete(dossier, true); }
    }

    private static byte[] Inverser(byte[] octets, int position)
    {
        var copie = (byte[])octets.Clone();
        copie[position] ^= 0x01;
        return copie;
    }

    // ---- Cas d'usage ----

    private sealed class ClesEnMemoire : ICleSauvegardeDepot
    {
        public CleSauvegardeActive? Active { get; set; }
        public List<CleSauvegardeActive> Retirees { get; } = [];
        public List<NouvelEssaiRestauration> Essais { get; } = [];
        public DateTime? PremiereSauvegarde { get; set; }
        public (DateTime? NonChiffree, DateTime? Essai) Alertes { get; set; }
        public Task<CleSauvegardeActive?> ActiveAsync(CancellationToken ct = default) => Task.FromResult(Active);
        public List<string> Journaux { get; } = [];
        public bool PanneNoterCopie { get; set; }
        public Task<long> EnregistrerAsync(byte[] clePublique, string empreinte, long titulaireId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            Journaux.Add(journal.Action);
            if (Active is not null) Retirees.Add(Active);
            Active = new CleSauvegardeActive((Active?.Id ?? 0) + 1, empreinte, clePublique, Maintenant, "Titulaire", null, null);
            return Task.FromResult(Active.Id);
        }
        public Task NoterCopieCentraleAsync(long id, DateTime utc, CancellationToken ct = default)
        {
            if (PanneNoterCopie) throw new InvalidOperationException("base indisponible");
            Active = Active! with { CopieCentraleLe = utc };
            return Task.CompletedTask;
        }
        public Task NoterCopiesConfirmeesAsync(long id, DateTime utc, CancellationToken ct = default) { Active = Active! with { CopiesConfirmeesLe = utc }; return Task.CompletedTask; }
        public Task<long> NoterEssaiAsync(NouvelEssaiRestauration essai, CancellationToken ct = default) { Essais.Add(essai); return Task.FromResult((long)Essais.Count); }
        public Task<(EssaiRestauration? Dernier, DateTime? DernierReussi)> EssaisAsync(CancellationToken ct = default) =>
            Task.FromResult<(EssaiRestauration?, DateTime?)>((null, Essais.Any(e => e.Reussi) ? Maintenant : null));
        public Task<DateTime?> PremiereSauvegardeReussieAsync(CancellationToken ct = default) => Task.FromResult(PremiereSauvegarde);
        public Task<(DateTime? NonChiffree, DateTime? Essai)> DernieresAlertesAsync(CancellationToken ct = default) => Task.FromResult(Alertes);
        public Task NoterAlerteNonChiffreeAsync(DateTime utc, CancellationToken ct = default) { Alertes = Alertes with { NonChiffree = utc }; return Task.CompletedTask; }
        public Task NoterAlerteEssaiAsync(DateTime utc, CancellationToken ct = default) { Alertes = Alertes with { Essai = utc }; return Task.CompletedTask; }
    }

    private sealed class CentralFactice(bool panne = false) : ICopieCleCentral
    {
        public List<(string Empreinte, byte[] Fichier)> Depots { get; } = [];
        public Task<string?> IndisponibleAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task DeposerAsync(string empreinte, byte[] fichierCle, CancellationToken ct = default)
        {
            if (panne) throw new HttpRequestException("injoignable");
            Depots.Add((empreinte, fichierCle));
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<CopieCleCentrale>> LireAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CopieCleCentrale>>(Depots.Select(d => new CopieCleCentrale(d.Empreinte, d.Fichier, Maintenant)).ToList());
    }

    private sealed class HorlogeUtc(DateTime utc) : IHorloge
    {
        public DateTime MaintenantUtc => utc;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(utc);
    }

    private static CreerCleRestauration Creation(ClesEnMemoire cles, JournalEspion journal, bool titulaire = true, ICopieCleCentral? central = null) =>
        new(cles, new DroitsFactices { Titulaire = titulaire }, MotDePasseTitulaireFactice.Verification(journal), journal, new HorlogeUtc(Maintenant), central);

    [Fact]
    public async Task Creation_de_la_cle_reservee_au_titulaire_avec_avertissement_accepte()
    {
        var cles = new ClesEnMemoire();
        var journal = new JournalEspion();
        await Assert.ThrowsAnyAsync<Exception>(() => Creation(cles, journal, titulaire: false)
            .ExecuterAsync(MotDePasse, MotDePasse, true, false, MotDePasseTitulaireFactice.Mot, 1));
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => Creation(cles, journal)
            .ExecuterAsync(MotDePasse, MotDePasse, false, false, MotDePasseTitulaireFactice.Mot, 1));
        Assert.Equal("compris", ex.Champ);
        await Assert.ThrowsAsync<RegleMetierException>(() => Creation(cles, journal)
            .ExecuterAsync("court", "court", true, false, MotDePasseTitulaireFactice.Mot, 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => Creation(cles, journal)
            .ExecuterAsync(MotDePasse, MotDePasse + "x", true, false, MotDePasseTitulaireFactice.Mot, 1));
        var faux = await Assert.ThrowsAsync<RegleMetierException>(() => Creation(cles, journal)
            .ExecuterAsync(MotDePasse, MotDePasse, true, false, "faux", 1));
        Assert.Equal(CreerCleRestauration.ChampMotDePasseTitulaire, faux.Champ);
        Assert.Null(cles.Active);
        Assert.DoesNotContain(CreerCleRestauration.Action, journal.Actions);
    }

    [Fact]
    public async Task Creation_garde_la_cle_publique_seulement_et_depose_la_copie_chiffree_au_central()
    {
        var (cles, journal, central) = (new ClesEnMemoire(), new JournalEspion(), new CentralFactice());
        var r = await Creation(cles, journal, central: central).ExecuterAsync(MotDePasse, MotDePasse, true, false, MotDePasseTitulaireFactice.Mot, 1);

        Assert.True(r.CopieCentrale);
        Assert.NotNull(cles.Active!.CopieCentraleLe);
        Assert.Equal(r.Empreinte, cles.Active.Empreinte);
        Assert.Equal(CleRestauration.LirePublique(r.FichierCle).ClePublique, cles.Active.ClePublique);
        Assert.Equal(r.FichierCle, central.Depots.Single().Fichier);          // le fichier chiffré, jamais la clé privée
        Assert.EndsWith(CleRestauration.ExtensionFichier, r.NomFichier);
        using (CleRestauration.Ouvrir(r.FichierCle, r.CodeSecours)) { }
        Assert.Equal([CreerCleRestauration.Action], cles.Journaux);              // journalisée avec l'enregistrement, dans la même transaction
        Assert.Contains("cle_sauvegarde_deposee_central", journal.Actions);

        // Clé en service : remplacement seulement si demandé ; l'ancienne est gardée
        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => Creation(cles, journal, central: central)
            .ExecuterAsync(MotDePasse, MotDePasse, true, false, MotDePasseTitulaireFactice.Mot, 1));
        Assert.Equal("remplacer", refus.Champ);
        await Creation(cles, journal, central: central).ExecuterAsync(MotDePasse, MotDePasse, true, true, MotDePasseTitulaireFactice.Mot, 1);
        Assert.Single(cles.Retirees);
    }

    [Fact]
    public async Task Central_injoignable_la_cle_est_creee_quand_meme_et_la_copie_reste_a_faire()
    {
        var cles = new ClesEnMemoire();
        var r = await Creation(cles, new JournalEspion(), central: new CentralFactice(panne: true))
            .ExecuterAsync(MotDePasse, MotDePasse, true, false, MotDePasseTitulaireFactice.Mot, 1);
        Assert.False(r.CopieCentrale);
        Assert.Contains("plus tard", r.MessageCentral);
        Assert.NotNull(cles.Active);
        Assert.Null(cles.Active.CopieCentraleLe);
    }

    [Fact]
    public async Task Une_panne_apres_l_enregistrement_ne_prive_jamais_le_titulaire_du_fichier_de_cle()
    {
        // Essai réel du 2026-12-14 : une erreur après l'enregistrement laissait une clé en service sans fichier ni code rendus
        var cles = new ClesEnMemoire { PanneNoterCopie = true };
        var r = await Creation(cles, new JournalEspion(), central: new CentralFactice())
            .ExecuterAsync(MotDePasse, MotDePasse, true, false, MotDePasseTitulaireFactice.Mot, 1);
        Assert.NotEmpty(r.FichierCle);
        Assert.Equal(CleRestauration.LongueurCode + 4, r.CodeSecours.Length);
        Assert.Equal(r.Empreinte, cles.Active!.Empreinte);
        using (CleRestauration.Ouvrir(r.FichierCle, MotDePasse)) { }
    }

    private sealed class StockageChiffreFactice : IStockageSauvegarde
    {
        public List<string> Fichiers { get; } = [];
        public List<(string Fichier, byte[] Cle)> Chiffrees { get; } = [];
        public List<string> EnClair { get; } = [];
        public List<string> GedChiffree { get; } = [];
        public bool DisqueDisponible(string dossier) => true;
        public Task<long> ExporterBaseAsync(string fichier, CancellationToken ct = default) { EnClair.Add(fichier); Fichiers.Insert(0, fichier); return Task.FromResult(10L); }
        public Task<long> ExporterBaseChiffreeAsync(string fichier, byte[] clePublique, CancellationToken ct = default)
        {
            Chiffrees.Add((fichier, clePublique));
            Fichiers.Insert(0, fichier);
            return Task.FromResult(10L);
        }
        public IReadOnlyList<string> Sauvegardes(string dossier) => Fichiers.ToList();
        public void Supprimer(string fichier) => Fichiers.Remove(fichier);
        public void Copier(string source, string destination) { }
        public int SupprimerAvant(string dossier, DateTime limite) => 0;
        public int CopierDocuments(string source, string destination, string exclure) => throw new InvalidOperationException("GED copiée en clair");
        public int CopierDocumentsChiffres(string source, string destination, string exclure, byte[] clePublique) { GedChiffree.Add(destination); return 2; }
        public int SupprimerDocumentsAvant(string dossier, DateTime limite, string exclure) => 0;
        public int RestaurerDocuments(string source, string destination) => 0;
    }

    [Fact]
    public async Task Avec_une_cle_la_base_et_la_GED_partent_chiffrees()
    {
        var cles = new ClesEnMemoire();
        await cles.EnregistrerAsync(Cle.Value.ClePublique, Cle.Value.Empreinte, 1, new JournalDansTransaction(CreerCleRestauration.Action, "cle_sauvegarde", null, new Dictionary<string, object?>(), null));
        var stockage = new StockageChiffreFactice();
        var r = await new LancerSauvegarde(new SauvegardesEnMemoire(), stockage, new AlertesTitulaireEspion(), new HorlogeFixe(new DateOnly(2026, 12, 13)),
            new Pharma.Application.Ged.ReglagesGed(@"C:\GED", 7), cles: cles).ExecuterAsync(true, null, new DateTime(2026, 12, 13, 22, 0, 0));
        Assert.Equal("reussie", r.Statut);
        Assert.EndsWith(".dump" + ChiffrementSauvegarde.Extension, r.Fichier);
        Assert.Equal(Cle.Value.ClePublique, stockage.Chiffrees.Single().Cle);
        Assert.Empty(stockage.EnClair);
        Assert.Single(stockage.GedChiffree);
        Assert.Contains("chiffrée", r.Message);
    }

    [Fact]
    public async Task Sans_cle_les_sauvegardes_continuent_non_chiffrees_et_le_disent()
    {
        var stockage = new StockageChiffreFactice();
        var r = await new LancerSauvegarde(new SauvegardesEnMemoire(), stockage, new AlertesTitulaireEspion(), new HorlogeFixe(new DateOnly(2026, 12, 13)),
            cles: new ClesEnMemoire()).ExecuterAsync(true, null, new DateTime(2026, 12, 13, 22, 0, 0));
        Assert.Equal("reussie", r.Statut);
        Assert.Single(stockage.EnClair);
        Assert.Contains("NON chiffrée", r.Message);
    }

    [Fact]
    public async Task Surveillance_previent_chaque_semaine_sans_cle_et_rappelle_l_essai_trimestriel()
    {
        var cles = new ClesEnMemoire { PremiereSauvegarde = Maintenant.AddDays(-100) };
        var alertes = new AlertesTitulaireEspion();
        var depot = new SauvegardesEnMemoire();
        var (nonChiffree, essai) = await new SurveillerChiffrementSauvegardes(depot, cles, alertes, new HorlogeUtc(Maintenant)).ExecuterAsync();
        Assert.True(nonChiffree);
        Assert.True(essai);
        Assert.Equal(2, alertes.Surveillances.Count);
        Assert.Contains("NON chiffrées", alertes.Surveillances[0].Message);

        // Le lendemain : rien (une fois par semaine)
        Assert.Equal((false, false), await new SurveillerChiffrementSauvegardes(depot, cles, alertes, new HorlogeUtc(Maintenant.AddDays(1))).ExecuterAsync());
        // Huit jours après : de nouveau
        Assert.Equal((true, true), await new SurveillerChiffrementSauvegardes(depot, cles, alertes, new HorlogeUtc(Maintenant.AddDays(8))).ExecuterAsync());

        // Clé créée et essai réussi : plus d'alerte
        await cles.EnregistrerAsync(Cle.Value.ClePublique, Cle.Value.Empreinte, 1, new JournalDansTransaction(CreerCleRestauration.Action, "cle_sauvegarde", null, new Dictionary<string, object?>(), null));
        cles.Essais.Add(new NouvelEssaiRestauration(1, "disque", "f", true, null, null, true, "ok"));
        Assert.Equal((false, false), await new SurveillerChiffrementSauvegardes(depot, cles, alertes, new HorlogeUtc(Maintenant.AddDays(20))).ExecuterAsync());
    }

    private sealed class TestRestaurationEspion : ITestRestauration
    {
        public byte[]? Recu { get; private set; }
        public Task<string> TesterAsync(string fichier, CancellationToken ct = default)
        {
            Recu = File.ReadAllBytes(fichier);
            return Task.FromResult("12 tables.");
        }
    }

    private sealed class StockageDisque(string fichier) : IStockageSauvegarde
    {
        public bool DisqueDisponible(string dossier) => true;
        public Task<long> ExporterBaseAsync(string f, CancellationToken ct = default) => throw new NotSupportedException();
        public IReadOnlyList<string> Sauvegardes(string dossier) => [fichier];
        public void Supprimer(string f) => throw new NotSupportedException();
        public void Copier(string source, string destination) => throw new NotSupportedException();
        public int SupprimerAvant(string dossier, DateTime limite) => 0;
        public int CopierDocuments(string source, string destination, string exclure) => 0;
        public int SupprimerDocumentsAvant(string dossier, DateTime limite, string exclure) => 0;
        public int RestaurerDocuments(string source, string destination) => 0;
    }

    private sealed class SecoursVide : ICopieSecoursDepot, IFichiersCopieSecours
    {
        public ReglagesCopieSecours Reglages() => new();
        public void EnregistrerReglages(ReglagesCopieSecours reglages) { }
        public EtatCopieSecours Etat() => new();
        public void EnregistrerEtat(EtatCopieSecours etat) { }
        public bool Accessible(string dossier) => false;
        public void Copier(string source, string destination) { }
        public long Taille(string fichier) => 0;
        public string Sha256(string fichier) => "";
        public string? EmpreinteNotee(string copie) => null;
        public void NoterEmpreinte(string copie, string sha256) { }
        public IReadOnlyList<string> Copies(string dossier) => [];
        public bool Existe(string fichier) => false;
        public void Supprimer(string copie) { }
    }

    [Fact]
    public async Task Essai_de_restauration_dechiffre_controle_teste_et_trace()
    {
        var dossier = Directory.CreateTempSubdirectory("tracodex-essai-").FullName;
        try
        {
            var contenu = RandomNumberGenerator.GetBytes(30_000);
            var clair = Path.Combine(dossier, "base.dump");
            File.WriteAllBytes(clair, contenu);
            var chiffre = Path.Combine(dossier, "pharmacie_20261213_220000.dump.pochif");
            ChiffrementSauvegarde.ChiffrerFichier(clair, chiffre, Cle.Value.ClePublique);
            File.Delete(clair);

            var (cles, journal, test, secours) = (new ClesEnMemoire(), new JournalEspion(), new TestRestaurationEspion(), new SecoursVide());
            EssayerRestauration Cas() => new(cles, new SauvegardesEnMemoire(), new StockageDisque(chiffre), secours, secours, test,
                new DroitsFactices { Titulaire = true }, journal);

            var sansCle = await Cas().ExecuterAsync("disque", null, null, 1);
            Assert.False(sansCle.Reussi);
            var faux = await Cas().ExecuterAsync("disque", Cle.Value.FichierCle, "faux", 1);
            Assert.False(faux.Reussi);
            Assert.Null(test.Recu);                                         // rien restauré sans la bonne clé

            var r = await Cas().ExecuterAsync("disque", Cle.Value.FichierCle, Cle.Value.CodeSecours, 1);
            Assert.True(r.Reussi, r.Message);
            Assert.Equal(contenu, test.Recu);
            Assert.Equal(3, cles.Essais.Count);
            Assert.Equal(CleRestauration.CodeSecours, cles.Essais[^1].SecretUtilise);
            Assert.Equal(Cle.Value.Empreinte, cles.Essais[^1].EmpreinteCle);
            Assert.Equal(3, journal.Actions.Count(a => a == "essai_restauration_sauvegarde"));

            // Fichier altéré : refusé avant toute restauration
            var octets = File.ReadAllBytes(chiffre);
            File.WriteAllBytes(chiffre, Inverser(octets, octets.Length - 40));
            var avant = test.Recu;
            var altere = await Cas().ExecuterAsync("disque", Cle.Value.FichierCle, MotDePasse, 1);
            Assert.False(altere.Reussi);
            Assert.Contains(ChiffrementSauvegarde.RefusAlteree, altere.Message);
            Assert.Same(avant, test.Recu);
        }
        finally { Directory.Delete(dossier, true); }
    }

    private sealed class TestRestaurationEnPanne : ITestRestauration
    {
        public Task<string> TesterAsync(string fichier, CancellationToken ct = default) => throw new NotSupportedException("base temporaire indisponible");
    }

    [Fact]
    public async Task Essai_en_echec_technique_est_note_quand_meme()
    {
        // Revue du 2026-12-14 : une erreur hors de la liste attendue (base temporaire, déchiffrement) remontait sans noter l'essai échoué
        var dossier = Directory.CreateTempSubdirectory("tracodex-essai-").FullName;
        try
        {
            var clair = Path.Combine(dossier, "pharmacie_20261213_220000.dump");
            File.WriteAllBytes(clair, RandomNumberGenerator.GetBytes(1000));
            var (cles, journal, secours) = (new ClesEnMemoire(), new JournalEspion(), new SecoursVide());
            var r = await new EssayerRestauration(cles, new SauvegardesEnMemoire(), new StockageDisque(clair), secours, secours, new TestRestaurationEnPanne(),
                new DroitsFactices { Titulaire = true }, journal).ExecuterAsync("disque", null, null, 1);
            Assert.False(r.Reussi);
            Assert.Contains("erreur technique", r.Message);
            Assert.False(Assert.Single(cles.Essais).Reussi);
            Assert.Contains("essai_restauration_sauvegarde", journal.Actions);
        }
        finally { Directory.Delete(dossier, true); }
    }
}
