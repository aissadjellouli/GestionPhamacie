using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Tracodex Qarib (vitrine publique), lot V1 (script 207) : chaque route locale exige le droit « vitrine.regler », sans pack (décision Q19) ;
/// accord et retrait réservés au titulaire (ExigerTitulaireAsync) avec mot de passe ressaisi ; le droit est dans la matrice des droits (script,
/// init, titulaire) ; les trois tables partent au central et la note locale jamais ; aucun nom de marque dans le nom technique (D18).
/// </summary>
public partial class VitrinePosteTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void Chaque_route_locale_exige_le_droit_vitrine_regler_sans_pack()
    {
        var source = Lire("src", "Pharma.Api", "Endpoints", "VitrineEndpoints.cs");
        var routes = Route().Matches(source).Select(m => m.Index).ToList();
        Assert.Equal(11, routes.Count);
        for (var i = 0; i < routes.Count; i++)
        {
            var bloc = source[routes[i]..(i + 1 < routes.Count ? routes[i + 1] : source.Length)];
            Assert.Contains(".ExigerPermission(Permissions.VitrineRegler)", bloc);
        }
        Assert.DoesNotContain("ExigerPack", source);
        Assert.Contains("api.MapVitrine();", Lire("src", "Pharma.Api", "Endpoints", "PharmaEndpoints.cs"));
    }

    [Fact]
    public void Accord_et_retrait_reserves_au_titulaire_avec_mot_de_passe_dans_cet_ordre()
    {
        var source = Lire("src", "Pharma.Application", "Vitrine", "VitrineLocale.cs");
        foreach (var classe in new[] { "class DonnerAccordVitrine", "class RetirerAccordVitrine" })
        {
            var debut = source.IndexOf(classe, StringComparison.Ordinal);
            Assert.True(debut > 0, classe + " introuvable");
            var fin = source.IndexOf("\n}", debut, StringComparison.Ordinal);
            var bloc = source[debut..fin];
            var ordre = new[] { "Permissions.VitrineRegler", "droits.ExigerTitulaireAsync", "verification.VerifierAsync", "depot." + (classe.Contains("Donner") ? "EnregistrerAccordAsync" : "RetirerAccordAsync") }
                .Select(x => bloc.IndexOf(x, StringComparison.Ordinal)).ToList();
            Assert.DoesNotContain(-1, ordre);
            Assert.Equal(ordre.Order(), ordre);
        }
        // Synchronisation non activée : refusée avant de compter un essai de mot de passe
        var accord = source[source.IndexOf("class DonnerAccordVitrine", StringComparison.Ordinal)..];
        Assert.True(accord.IndexOf("CentralVitrine.AdresseAsync", StringComparison.Ordinal) < accord.IndexOf("verification.VerifierAsync", StringComparison.Ordinal));
    }

    [Fact]
    public void Le_droit_est_dans_la_matrice_des_droits_au_titulaire_par_defaut()
    {
        var script = Lire("database", "migration", "officine", "207_vitrine_publique.sql");
        Assert.Contains("VALUES ('vitrine.regler', 'Administration'", script);
        Assert.Contains("SELECT r.id, 'vitrine.regler' FROM role r WHERE r.code = 'titulaire'", script);
        var seed = Lire("database", "init", "officine", "03_seed_referentiel.sql");
        Assert.Contains("('vitrine.regler', 'Administration', 'Tracodex Qarib : horaires et fiche publique de l''officine', true)", seed);
        Assert.Contains("('titulaire', 'vitrine.regler')", seed);
        // Aucun autre rôle ne le reçoit d'office : le titulaire le délègue dans la matrice
        Assert.Single(Regex.Matches(seed, @"\('[a-z]+', 'vitrine\.regler'\)"));
        Assert.Equal("vitrine.regler", Pharma.Domain.Securite.Permissions.VitrineRegler);
    }

    [Fact]
    public void Les_trois_tables_partent_au_central_et_la_note_locale_jamais()
    {
        var seed = Lire("database", "init", "officine", "03_seed_referentiel.sql");
        Assert.Contains("('vitrine_publication', 'montante', '{id}', '{}',", seed);
        Assert.Contains("('vitrine_horaire', 'montante', '{jour,plage}', '{}',", seed);
        Assert.Contains("('vitrine_exception', 'montante', '{id}', '{note}',", seed);
        var miroir = Lire("database", "migration", "cloud", "002_tables_miroir.sql");
        var exception = miroir[miroir.IndexOf("CREATE TABLE IF NOT EXISTS public.\"vitrine_exception\"", StringComparison.Ordinal)..];
        exception = exception[..exception.IndexOf("ON CONFLICT", StringComparison.Ordinal)];
        Assert.DoesNotContain("\"note\"", exception);
        Assert.Contains("vitrine_publication", miroir);
        Assert.Contains("vitrine_horaire", miroir);
    }

    [Fact]
    public void Nom_technique_vitrine_et_nom_affiche_tracodex_qarib()
    {
        // D18 : la marque n'entre jamais dans les noms de tables, de droit ni de routes
        var script = Lire("database", "migration", "officine", "207_vitrine_publique.sql");
        Assert.DoesNotMatch(@"(?i)CREATE TABLE IF NOT EXISTS \w*qarib", script);
        var routes = Lire("src", "Pharma.Api", "Endpoints", "VitrineEndpoints.cs");
        Assert.Contains("api.MapGroup(\"/vitrine\")", routes);
        Assert.DoesNotMatch(@"(?i)Map(Get|Post|Put|Delete)\(""[^""]*qarib", routes);
    }

    [GeneratedRegex(@"g\.Map(Get|Post|Put|Delete)\(")]
    private static partial Regex Route();
}
