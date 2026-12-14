using System.Reflection;
using System.Text.RegularExpressions;
using Pharma.Shared;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Tracodex Qarib conforme (décision du titulaire du 2026-12-13, docs/veille-reglementaire.md § 9) : Qarib ne donne JAMAIS de prix. Aucun prix ni montant
/// dans les DTO échangés pour Qarib (poste, central, relais du service patient), dans les écrans Qarib du poste, dans l'application patient ni sur le ticket
/// de préparation ; plus aucune entrée « retrait_qarib_prix » écrite au journal ; le central ne stocke plus de prix (script 137).
/// </summary>
public class QaribSansPrixTests
{
    private static string Racine => BaseJetableM4.RacineDepot();
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([Racine, .. chemin]));

    private static readonly Regex MotPrix = new("(Prix|Montant|Price|Amount)", RegexOptions.CultureInvariant);

    /// <summary>Types échangés pour Qarib : tout type de Pharma.Shared dont le nom contient « Qarib », et tout le contrat du relais (Pharma.Shared.Patient).</summary>
    private static IEnumerable<Type> TypesQarib() => typeof(TicketPreparationQarib).Assembly.GetTypes()
        .Where(t => t.IsPublic && (t.Name.Contains("Qarib", StringComparison.Ordinal) || t.Namespace == "Pharma.Shared.Patient"));

    [Fact]
    public void Aucun_DTO_Qarib_ne_porte_de_prix_ni_de_montant()
    {
        var types = TypesQarib().ToList();
        Assert.True(types.Count > 30, "les types Qarib doivent être trouvés");
        // Seule exception : le détail du pilotage local (officine seulement) montre le montant d'une VENTE, d'un retour ou d'une perte de la caisse,
        // jamais un prix Qarib (le montant des événements Qarib y est toujours vide depuis le 2026-12-13).
        string[] ventesDeLaCaisse = ["LigneStatQaribDto.Montant"];
        var fautifs = types.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => MotPrix.IsMatch(p.Name)).Select(p => $"{t.Name}.{p.Name}"))
            .Except(ventesDeLaCaisse).ToList();
        Assert.True(fautifs.Count == 0, "Prix ou montant dans un DTO Qarib : " + string.Join(", ", fautifs));
        Assert.Null(typeof(ApercuVenteDto).GetProperty("PrixQarib"));
        Assert.Null(typeof(TicketPreparationQarib).Assembly.GetType("Pharma.Shared.PrixQaribLigneDto"));
    }

    [Fact]
    public void Le_ticket_de_preparation_ne_montre_aucun_prix_et_dit_l_absence_d_engagement()
    {
        var t = new TicketPreparationQarib("Pharmacie d'essai", "Fatima", "0123456789ab", "AB12", new DateTime(2026, 12, 14, 18, 0, 0),
            [new("Doliprane 1000 mg", 2), new("Amoxicilline 500 mg", 1)]);
        var texte = string.Join("\n", t.Textes());
        Assert.DoesNotMatch(new Regex(@"\bDA\b|\d+[.,]\d{2}\b|[Tt]otal", RegexOptions.CultureInvariant), texte);
        Assert.Contains(TicketPreparationQarib.MentionSansEngagement, texte);
        Assert.Contains("prix décidés au comptoir", TicketPreparationQarib.MentionSansEngagement);
    }

    /// <summary>Écrans et services Qarib (poste, service patient, application patient). Pilotage Qarib n'y est pas : il montre les VENTES de la caisse.</summary>
    public static TheoryData<string> Ecrans()
    {
        var d = new TheoryData<string>();
        foreach (var f in Directory.GetFiles(Path.Combine(Racine, "src", "Pharma.Desktop", "Composants", "Qarib"), "*.razor")) d.Add(Path.GetRelativePath(Racine, f));
        foreach (var f in new[]
                 {
                     "src/Pharma.Desktop/Composants/Pages/PatientsQarib.razor", "src/Pharma.Desktop/Composants/Pages/PatientsQaribJugement.razor",
                     "src/Pharma.Desktop/Composants/Caisse/FenetreRetraitQarib.razor", "src/Pharma.Desktop/Services/QaribPoste.cs", "src/Pharma.Desktop/Services/QaribComplements.cs",
                     "src/Pharma.Vitrine/wwwroot/js/patient.js", "src/Pharma.Vitrine/wwwroot/js/api-patient.js", "src/Pharma.Vitrine/wwwroot/js/simule.js",
                     "src/Pharma.Patient/Ordonnances/Modeles.cs", "src/Pharma.Patient/Ordonnances/ServiceOrdonnances.cs", "src/Pharma.Patient/Relais/ServiceRelais.cs",
                     "src/Pharma.Cloud.Api/Patients/PatientsPoste.cs", "src/Pharma.Cloud.Web/Composants/Pages/PatientsStatistiques.razor",
                 })
            d.Add(f.Replace('/', Path.DirectorySeparatorChar));
        return d;
    }

    [Theory]
    [MemberData(nameof(Ecrans))]
    public void Aucun_ecran_ni_service_Qarib_ne_lit_ni_n_affiche_de_prix(string fichier)
    {
        var texte = File.ReadAllText(Path.Combine(Racine, fichier));
        // Code seulement (les commentaires et les textes « sans prix » restent permis) : propriété, membre JSON, format monétaire
        var interdit = new Regex(@"\.[Pp]rix\b|\b[Pp]rix[A-Z]\w*|\bprix\??:|""prix""|'prix'|\bMontant(Annonce)?\b\s*[,)=;]|Dinars\(|FORMATS_PRIX|'DZD'|""DZD""", RegexOptions.CultureInvariant);
        var trouves = texte.Split('\n').Select((l, i) => (l, i)).Where(x => interdit.IsMatch(x.l)).Select(x => $"{x.i + 1}: {x.l.Trim()}").ToList();
        Assert.True(trouves.Count == 0, fichier + " :\n" + string.Join("\n", trouves));
    }

    [Fact]
    public void Plus_aucune_entree_retrait_qarib_prix_n_est_ecrite_ni_aucun_prix_annonce_applique()
    {
        var src = Path.Combine(Racine, "src");
        var usages = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => File.ReadAllLines(f).Select(l => l.Trim()).Where(l => !l.StartsWith("//", StringComparison.Ordinal) && (l.Contains("ActionPrixRetraitQarib") || l.Contains("retrait_qarib_prix"))).Select(l => (f, l)))
            .ToList();
        // Seulement la constante gardée (lecture des anciennes entrées) et son libellé d'affichage au poste
        Assert.All(usages, u => Assert.True(u.Item2.StartsWith("public const string ActionPrixRetraitQarib", StringComparison.Ordinal) || u.f.EndsWith("Libelles.cs", StringComparison.Ordinal), $"{u.f} : {u.Item2}"));
        Assert.False(File.Exists(Path.Combine(src, "Pharma.Domain", "Ventes", "PrixAnnonceLigne.cs")));
        var vente = Lire("src", "Pharma.Domain", "Ventes", "Vente.cs");
        Assert.DoesNotContain("PrixAnnonce", vente);
        Assert.DoesNotContain("IPrixRetraitsQarib", Lire("src", "Pharma.Application", "DependencyInjection.cs"));
    }

    [Fact]
    public void Le_central_ne_stocke_et_ne_rend_plus_aucun_prix_script_137()
    {
        const string Nom = "137_qarib_sans_prix_psychotropes_exclus";
        var script = Lire("database", "migration", "cloud", Nom + ".sql");
        Assert.Contains("ALTER COLUMN prix_annonce DROP NOT NULL", script);
        Assert.Contains("TG_OP = 'INSERT' THEN NEW.prix_annonce := NULL", script);
        Assert.DoesNotContain("'prix'", script);   // aucun membre « prix » accepté ni rendu
        Assert.Contains("p.classe IN ('psychotrope', 'stupefiant')", script);
        Assert.Contains("SET NOT NULL", Lire("database", "migration", "cloud", "retour", Nom + "_retour.sql"));
        Assert.Contains("Tests du script central 137 : tous réussis", Lire("database", "migration", "cloud", "tests", Nom + "_tests.sql"));
        var init = Lire("database", "init", "cloud", "02_schema_central.sql");
        Assert.Contains("trg_patient_reservation_ligne_sans_prix", init);
    }
}
