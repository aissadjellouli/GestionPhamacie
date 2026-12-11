using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf.IO;
using Pharma.Application.Caisse;
using Pharma.Application.Vitrine;
using Pharma.Infrastructure.Impression;
using Pharma.Shared.Qr;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Tracodex Qarib, chantier « Diffusion » : code QR généré localement (bibliothèque libre épinglée, aucun service en ligne), QR en bas du ticket de
/// caisse imprimé et PDF seulement quand le serveur de l'officine le fournit, route de l'affiche protégée par le droit « vitrine.regler », valeur
/// gardée au poste (script 209), logo et classement de la table dans l'installation neuve.
/// </summary>
public partial class DiffusionQaribTests
{
    private const string Url = "https://qarib.dz/#/officine/abcdefghij23";

    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    // ---------------------------------------------------------------- Code QR

    [Fact]
    public void Le_QR_d_une_adresse_de_fiche_est_une_version_3_avec_ses_trois_motifs_de_reperage()
    {
        var m = CodeQr.Modules(Url);
        Assert.Equal(29, m.GetLength(0));   // 40 caractères, correction « moyenne » : version 3
        Assert.Equal(m.GetLength(0), m.GetLength(1));
        foreach (var (x0, y0) in new[] { (0, 0), (22, 0), (0, 22) })
        {
            for (var i = 0; i < 7; i++)
            {
                Assert.True(m[y0, x0 + i] && m[y0 + 6, x0 + i] && m[y0 + i, x0] && m[y0 + i, x0 + 6], "bord du motif de repérage");
            }
            Assert.False(m[y0 + 1, x0 + 1] || m[y0 + 1, x0 + 5] || m[y0 + 5, x0 + 1] || m[y0 + 5, x0 + 5], "anneau clair du motif de repérage");
            Assert.True(m[y0 + 2, x0 + 2] && m[y0 + 3, x0 + 3] && m[y0 + 4, x0 + 4], "centre plein du motif de repérage");
        }
        // Même texte, même code ; texte différent, code différent
        Assert.Equal(CodeQr.Svg(Url), CodeQr.Svg(Url));
        Assert.NotEqual(CodeQr.Svg(Url), CodeQr.Svg("https://qarib.dz/"));
    }

    [Fact]
    public void Le_SVG_est_noir_sur_blanc_avec_sa_marge_silencieuse_et_sans_ressource_externe()
    {
        var svg = CodeQr.Svg(Url);
        Assert.Contains("viewBox=\"0 0 37 37\"", svg);   // 29 modules + 2 × 4 de marge
        Assert.Contains("fill=\"#ffffff\"", svg);
        Assert.Contains("fill=\"#000000\"", svg);
        Assert.DoesNotContain("href", svg);
        Assert.DoesNotContain("<script", svg);
        Assert.StartsWith("<svg", svg);
    }

    [Fact]
    public void Un_texte_vide_ou_trop_long_est_refuse()
    {
        Assert.Throws<ArgumentException>(() => CodeQr.Modules(""));
        Assert.Throws<ArgumentException>(() => CodeQr.Modules(new string('a', CodeQr.LongueurMax + 1)));
    }

    [Fact]
    public void Le_PNG_du_ticket_PDF_est_un_PNG_valide_noir_sur_blanc_avec_marge()
    {
        var png = (byte[])typeof(DocumentsPdf).Assembly.GetType("Pharma.Infrastructure.Impression.QrPng")!
            .GetMethod("Creer", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [Url, 6])!;
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        var cote = (29 + 8) * 6;
        // Blocs : IHDR (dimensions), IDAT (zlib), IEND ; CRC32 de chaque bloc vérifié
        var position = 8;
        var idat = new MemoryStream();
        var types = new List<string>();
        while (position < png.Length)
        {
            var longueur = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(position, 4));
            var type = Encoding.ASCII.GetString(png, position + 4, 4);
            types.Add(type);
            var corps = png.AsSpan(position + 4, 4 + longueur);
            Assert.Equal(Crc32(corps), BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(position + 8 + longueur, 4)));
            if (type == "IHDR")
            {
                Assert.Equal(cote, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(position + 8, 4)));
                Assert.Equal(cote, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(position + 12, 4)));
                Assert.Equal(8, png[position + 16]);   // 8 bits
                Assert.Equal(0, png[position + 17]);   // niveaux de gris
            }
            if (type == "IDAT") idat.Write(png.AsSpan(position + 8, longueur));
            position += 12 + longueur;
        }
        Assert.Equal(["IHDR", "IDAT", "IEND"], types);
        idat.Position = 0;
        using var brut = new MemoryStream();
        using (var z = new ZLibStream(idat, CompressionMode.Decompress)) z.CopyTo(brut);
        var pixels = brut.ToArray();
        Assert.Equal((cote + 1) * cote, pixels.Length);
        byte Pixel(int x, int y) => pixels[y * (cote + 1) + 1 + x];
        Assert.Equal(0xFF, Pixel(0, 0));                 // marge silencieuse blanche
        Assert.Equal(0x00, Pixel(4 * 6 + 3, 4 * 6 + 3)); // premier module du motif de repérage noir
    }

    private static uint Crc32(ReadOnlySpan<byte> octets)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in octets)
        {
            c ^= b;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFFu;
    }

    [Fact]
    public void La_bibliotheque_est_libre_epinglee_et_aucun_service_en_ligne_n_est_appele()
    {
        var props = Lire("Directory.Packages.props");
        Assert.Contains("<PackageVersion Include=\"Net.Codecrete.QrCodeGenerator\" Version=\"3.2.1\" />", props);   // version épinglée, licence MIT
        foreach (var projet in new[] { "src/Pharma.Shared/Pharma.Shared.csproj", "src/Pharma.Infrastructure/Pharma.Infrastructure.csproj" })
            Assert.Contains("<PackageReference Include=\"Net.Codecrete.QrCodeGenerator\" />", Lire(projet.Split('/')));
        foreach (var fichier in new[] { new[] { "src", "Pharma.Shared", "Qr", "CodeQr.cs" }, new[] { "src", "Pharma.Infrastructure", "Impression", "QrPng.cs" },
                     new[] { "src", "Pharma.Desktop", "Composants", "Mise", "VitrineAffiche.razor" }, new[] { "src", "Pharma.Cloud.Web", "Composants", "Pages", "VitrineAffiche.razor" } })
        {
            var source = Lire(fichier);
            Assert.DoesNotMatch(@"(?i)qrserver|chart\.googleapis|goqr|HttpClient|WebClient|https?://[a-z]+\.[a-z]+/chart", source);
        }
    }

    // ---------------------------------------------------------------- Ticket

    private static TicketVente Ticket() => new("T-000001", DateTime.UtcNow, "Dr Titulaire Fictif", "Caisse 1", "validee", null, null,
        [new LigneTicket("Produit fictif 500 mg comprimés", 1, 100, 100, 0)], 100m, 0, 0, 100m, "especes", "Pharmacie Fictive", "1 rue Fictive", "000", "123");

    [Theory]
    [InlineData(57)]
    [InlineData(58)]
    [InlineData(80)]
    public void Le_ticket_PDF_porte_le_QR_en_bas_seulement_quand_il_est_fourni(int largeur)
    {
        var sans = new DocumentsPdf().Ticket(Ticket(), null, largeur);
        var avec = new DocumentsPdf().Ticket(Ticket() with { Qr = new QrTicketVitrine(Url, "Pharmacies ouvertes et de garde près de chez vous", "نص عربي") }, null, largeur);
        // Une image de plus dans le PDF (le QR) ; sans QR, aucune image ajoutée
        Assert.Equal(Regex.Matches(Encoding.Latin1.GetString(sans), "/Image").Count + 1, Regex.Matches(Encoding.Latin1.GetString(avec), "/Image").Count);
        using var a = PdfReader.Open(new MemoryStream(avec), PdfDocumentOpenMode.Import);
        using var s = PdfReader.Open(new MemoryStream(sans), PdfDocumentOpenMode.Import);
        Assert.Equal(1, a.PageCount);
        Assert.Equal(largeur, a.Pages[0].Width.Millimeter, 0.5);
        Assert.True(a.Pages[0].Height.Millimeter > s.Pages[0].Height.Millimeter + 25, "le QR (au moins 32 mm) allonge le ticket");
    }

    [Fact]
    public void Le_ticket_imprime_met_le_QR_tout_en_bas_apres_la_garde_et_le_rouleau_de_57_et_58_mm_reste_lisible()
    {
        var source = Lire("src", "Pharma.Desktop", "Services", "ImprimanteTickets.cs");
        var garde = source.IndexOf("P(garde[i], gras: i == 0", StringComparison.Ordinal);
        var qr = source.IndexOf("if (t.Qr is { } qr) AjouterQr(", StringComparison.Ordinal);
        Assert.True(garde > 0 && qr > garde, "QR après les lignes de garde, tout en bas");
        Assert.Contains("FlowDirection = FlowDirection.RightToLeft", source);   // texte arabe de droite à gauche
        // Largeur du QR : 32 mm sur 57 et 58 mm, 40 mm sur 80 mm ; modules d'au moins 0,7 mm (203 points par pouce)
        var m = Regex.Match(source, @"LargeurQrMm\(int largeurRouleauMm\) => largeurRouleauMm < 70 \? (\d+) : largeurRouleauMm < 100 \? (\d+) : (\d+);");
        Assert.True(m.Success);
        Assert.Equal((32, 40), (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)));
        var modules = CodeQr.Modules(Url).GetLength(0) + 2 * CodeQr.Marge;
        Assert.True(32.0 / modules >= 0.7, "module trop petit sur le rouleau de 57 mm");
        Assert.True(32 <= 57 - 2 * 3, "QR plus large que la zone imprimable du rouleau de 57 mm");
    }

    [Fact]
    public void Le_QR_du_ticket_ne_depend_que_de_la_valeur_gardee_jamais_du_central_au_moment_du_ticket()
    {
        var ticket = Lire("src", "Pharma.Application", "Caisse", "Ticket.cs");
        var obtenir = ticket[ticket.IndexOf("class ObtenirTicket", StringComparison.Ordinal)..];
        Assert.Contains("RegleDiffusionVitrine.QrTicket(await diffusion.LireAsync(ct))", obtenir);
        Assert.DoesNotContain("IClientVitrine", obtenir);
        Assert.DoesNotContain("EtatAsync", obtenir);
        // Les trois conditions sont réunies à un seul endroit
        var regle = Lire("src", "Pharma.Application", "Vitrine", "DiffusionVitrine.cs");
        Assert.Contains("d is not { QrTicket: true, ServiceOuvert: true, Publiee: true }", regle);
        Assert.Contains("!IdPublicValide(d.IdPublic)", regle);
    }

    // ---------------------------------------------------------------- Routes, garde locale, central

    [Fact]
    public void La_route_de_l_affiche_exige_le_droit_vitrine_regler_et_l_etat_central_est_compatible()
    {
        var source = Lire("src", "Pharma.Api", "Endpoints", "VitrineEndpoints.cs");
        var debut = source.IndexOf("g.MapGet(\"/affiche\"", StringComparison.Ordinal);
        Assert.True(debut > 0);
        var fin = source.IndexOf(".ExigerPermission(Permissions.VitrineRegler);", debut, StringComparison.Ordinal);
        Assert.True(fin > debut);
        // Champs ajoutés à la route d'état du central : tous optionnels (un poste plus ancien ignore, un central plus ancien n'envoie rien)
        var dto = Lire("src", "Pharma.Shared", "DtosVitrine.cs");
        Assert.Matches(@"DateTimeOffset\? DernierEnvoi, string\? AdresseOfficielle = null, bool QrTicket = false, string\? TexteFr = null, string\? TexteAr = null, string\? IdPublic = null\);", dto);
        // Le central lit la diffusion par la fonction réservée au certificat de l'officine, sans erreur si le script 084 n'est pas passé
        var poste = Lire("src", "Pharma.Cloud.Api", "Vitrine", "VitrinePoste.cs");
        Assert.Contains("cloud_poste_vitrine_diffusion($1)", poste);
        Assert.Contains("to_regprocedure('public.cloud_poste_vitrine_diffusion(text)')", poste);
    }

    [Fact]
    public void La_tache_de_fond_garde_la_diffusion_et_n_est_pas_lancee_en_demonstration()
    {
        var programme = Lire("src", "Pharma.Api", "Program.cs");
        var demo = programme.IndexOf("else if (!demo.Actif)", StringComparison.Ordinal);
        var tache = programme.IndexOf("AddHostedService<Pharma.Api.Taches.ActualisationDiffusionVitrine>", StringComparison.Ordinal);
        Assert.True(demo > 0 && tache > demo, "tâche de fond lancée hors démonstration seulement");
        Assert.Contains("IDiffusionVitrineDepot, Vitrine.DiffusionVitrineSql", Lire("src", "Pharma.Infrastructure", "DependencyInjection.cs"));
        var sql = Lire("src", "Pharma.Infrastructure", "Vitrine", "DiffusionVitrineSql.cs");
        Assert.Contains("vitrine_diffusion_locale", sql);
        Assert.DoesNotContain("sync_", sql);   // table jamais synchronisée
    }

    [Fact]
    public void Script_209_classe_la_table_jamais_et_l_installation_neuve_la_connait_avec_son_retour_et_ses_tests()
    {
        var script = Lire("database", "migration", "officine", "209_vitrine_diffusion_locale.sql");
        Assert.Contains("('vitrine_diffusion_locale', 'jamais'", script);
        Assert.Contains("CREATE TABLE IF NOT EXISTS vitrine_diffusion_locale", script);
        Assert.Contains("CONSTRAINT ck_vitrine_diffusion_locale_qr CHECK (NOT qr_ticket OR adresse_officielle IS NOT NULL)", script);
        Assert.Contains("('vitrine_diffusion_locale', 'jamais'", Lire("database", "init", "officine", "03_seed_referentiel.sql"));
        var schema = Lire("database", "init", "officine", "01_schema.sql");
        Assert.Contains("CREATE TABLE public.vitrine_diffusion_locale", schema);
        Assert.Contains("vitrine_diffusion_locale_pkey", schema);
        Assert.Matches(@"001 à (209|2[123]\d)", schema);   // l'en-tête suit le dernier script numéroté (210 le 2026-12-01)
        Assert.True(File.Exists(Path.Combine(BaseJetableM4.RacineDepot(), "database", "migration", "officine", "retour", "209_vitrine_diffusion_locale_retour.sql")));
        Assert.True(File.Exists(Path.Combine(BaseJetableM4.RacineDepot(), "database", "migration", "officine", "tests", "209_vitrine_diffusion_locale_tests.sql")));
        foreach (var sln in new[] { "PharmaOfficine.sln", "PharmaOfficine.slnx" })
            foreach (var f in new[] { "209_vitrine_diffusion_locale.sql", "209_vitrine_diffusion_locale_retour.sql", "209_vitrine_diffusion_locale_tests.sql",
                         "084_vitrine_diffusion.sql", "084_vitrine_diffusion_retour.sql", "084_vitrine_diffusion_tests.sql" })
                Assert.Contains(f, Lire(sln));
        Assert.Contains("`vitrine_diffusion_locale` | jamais", Lire("docs", "synchronisation-inventaire.md"));
    }

    [Fact]
    public void Le_poste_propose_la_rubrique_affiche_dans_l_ecran_tracodex_qarib()
    {
        Assert.Contains("(\"affiche\", \"Affiche\")", Lire("src", "Pharma.Desktop", "Composants", "Mise", "NavAdmin.razor"));
        Assert.Contains("<VitrineAffiche />", Lire("src", "Pharma.Desktop", "Composants", "Pages", "AdminVitrine.razor"));
        var affiche = Lire("src", "Pharma.Desktop", "Composants", "Mise", "VitrineAffiche.razor");
        Assert.Contains("disabled=\"@(affiche is not { Disponible: true })\"", affiche);   // bouton désactivé sans adresse officielle
        Assert.Contains("Imprimer l’affiche", affiche);
        Assert.DoesNotContain("<input", affiche);   // aucune saisie
        // Le QR sert à faire installer Qarib (décision du 2026-12-09) : consigne en français et en arabe au-dessus du code, adresse marquée « via=qr »
        Assert.Contains("Scannez pour installer Tracodex Qarib (gratuit)", affiche);
        Assert.Contains("امسحوا الرمز لتثبيت تراكودكس قريب (مجاناً)", affiche);
        Assert.Equal("https://qarib.dz/#/officine/abcdefghij23?via=qr", Pharma.Shared.Qr.AdresseQarib.Url("https://qarib.dz", "abcdefghij23"));
        Assert.Equal(Pharma.Domain.Vitrine.AdresseQarib.MarqueQr, Pharma.Shared.Qr.AdresseQarib.MarqueQr);
        Assert.DoesNotContain("<textarea", affiche);
    }
}
