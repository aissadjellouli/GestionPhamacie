namespace Pharma.Architecture.Tests;

/// <summary>
/// Ventes en attente en temps réel entre postes (décisions du titulaire du 2026-11-29, docs/regles-metier.md) : flux d'événements du
/// serveur (signaux sans donnée), écoute du poste, relectures de secours espacées, vente en cours grisée sur les autres postes, « Libérer ».
/// </summary>
public class FluxPostesTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([ScriptsRejouablesTests.RacineDepot(), "src", .. chemin]));
    private static string Caisse() => Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");

    [Fact]
    public void Le_flux_ne_porte_que_la_sorte_et_la_version_jamais_de_donnee()
    {
        var flux = Lire("Pharma.Api", "Endpoints", "FluxPostes.cs");
        Assert.Contains("public const string Route = \"/api/caisse/evenements\";", flux);
        // Lambda (jamais la méthode privée : paramètres renommés par l'obfuscation, RoutesObfuscationTests), connexion exigée
        Assert.Matches(@"caisse\.MapGet\(""/evenements"", \(HttpContext ctx, DiffuseurCaisse diffuseur, ILoggerFactory journaux\) => OuvrirAsync\(ctx, diffuseur, journaux\)\)\s*\.ExigerConnexion\(\);", flux);
        Assert.Contains("$\"event: {kv.Key}\\ndata: {kv.Value.ToString(CultureInfo.InvariantCulture)}\\n\\n\"", flux);
        // Fermé au plus tard à l'expiration du jeton et toutes les 10 minutes : la reconnexion revérifie preuve, jeton, compte, poste
        Assert.Contains("fin.CancelAfter(Duree(ctx.User, DateTimeOffset.UtcNow));", flux);
        Assert.Contains("public static readonly TimeSpan DureeMax = TimeSpan.FromMinutes(10);", flux);
        Assert.Contains("diffuseur.Desabonner(abonnement);", flux);
        // Signal : record de deux champs, aucun autre
        var signaux = Lire("Pharma.Application", "Caisse", "SignauxCaisse.cs");
        Assert.Contains("public sealed record SignalCaisse(string Sorte, long Version);", signaux);
    }

    [Fact]
    public void Le_flux_n_est_jamais_relaye_par_un_serveur_en_veille()
    {
        var relais = Lire("Pharma.Api", "Securite", "RelaisVeille.cs");
        Assert.Contains("req.Path.StartsWithSegments(Pharma.Api.Endpoints.FluxPostes.Route, StringComparison.OrdinalIgnoreCase)) return false;", relais);
    }

    [Fact]
    public void Poste_le_flux_echappe_au_delai_de_30_s_et_a_la_barre_de_chargement()
    {
        var appels = Lire("Pharma.Desktop", "Services", "AppelsEnCours.cs");
        var envoi = appels[appels.IndexOf("protected override async Task<HttpResponseMessage> SendAsync", StringComparison.Ordinal)..];
        Assert.True(envoi.IndexOf("DelaisAppels.EstFlux(", StringComparison.Ordinal) < envoi.IndexOf("appels.Debut();", StringComparison.Ordinal),
            "Le flux doit être écarté avant d'être compté dans la barre de chargement");
        Assert.Contains("EstFlux(chemin) ? Timeout.InfiniteTimeSpan", appels);
        var ecoute = Lire("Pharma.Desktop", "Services", "EcouteCaisse.cs");
        Assert.Contains("HttpCompletionOption.ResponseHeadersRead", ecoute);
        Assert.Contains("silence.CancelAfter(Silence);", ecoute);
        // Attente du serveur au lancement (2026-12-02) : le flux démarre à l'ouverture des écrans (serveur joint, délai passé ou « Ouvrir sans attendre »)
        var app = Lire("Pharma.Desktop", "App.xaml.cs");
        Assert.Contains("() => fournisseur?.GetRequiredService<EcouteCaisse>().Demarrer());", app);
        Assert.Contains("_ = demarrage.LancerAsync();", app);
        Assert.Contains("@if (!Demarrage.Pret)", Lire("Pharma.Desktop", "Composants", "Pages", "Connexion.razor"));   // chargeur dans la page de connexion
    }

    [Fact]
    public void Relectures_de_secours_espacees_quand_le_flux_marche()
    {
        var caisse = Caisse();
        Assert.Contains("internal static bool RelectureAttentesDue(int tour, bool fluxActif) => !fluxActif || tour % 2 == 0;", caisse);
        Assert.Contains("Ecoute.Signal += SurSignalServeur;", caisse);
        Assert.Contains("Ecoute.Signal -= SurSignalServeur;", caisse);
        var barre = Lire("Pharma.Desktop", "Composants", "Mise", "BarreEtat.razor");
        Assert.Contains("internal static bool TourComplet(int tour, bool fluxActif) => tour % (fluxActif ? 8 : 4) == 0;", barre);
        Assert.Contains("Ecoute.Signal += SurSignal;", barre);
        Assert.Contains("Ecoute.Signal -= SurSignal;", barre);
    }

    [Fact]
    public void Vente_en_cours_grisee_sans_reprise_ni_annulation_et_hors_du_compteur()
    {
        var caisse = Caisse();
        Assert.Contains("En attente (@NombreLibres(attentes))", caisse);
        Assert.Contains("internal static int NombreLibres(IEnumerable<VenteEnAttenteDto> attentes) => attentes.Count(v => !v.EnCours);", caisse);
        Assert.Contains("return attentes.OrderBy(v => v.EnCours).ThenByDescending(v => v.Demande?.Servie == true).ThenByDescending(v => s.Contains(v.Id));", caisse);
        // Vente en cours : branche à part, avant « Reprendre » et × (seul « Libérer » pour le titulaire)
        var liste = caisse[caisse.IndexOf("@if (Session.A(\"role.titulaire\") && aLiberer == v.Id)", StringComparison.Ordinal)..];
        var branche = liste[..liste.IndexOf("else if (aAbandonner == v.Id)", StringComparison.Ordinal)];
        Assert.DoesNotContain("ReprendreDepuisListeAsync", branche);
        Assert.DoesNotContain("aAbandonner = v.Id", branche);
        Assert.Contains("LibererAsync(v)", branche);
        Assert.Contains(".liste-attentes .vente-attente.en-cours {", Lire("Pharma.Desktop", "wwwroot", "css", "app.css"));
    }

    [Fact]
    public void Liberer_reserve_au_titulaire_et_au_journal_des_actions()
    {
        var routes = Lire("Pharma.Api", "Endpoints", "CaisseEndpoints.cs");
        var route = routes[routes.IndexOf("caisse.MapPost(\"/attente/{id:long}/liberer\"", StringComparison.Ordinal)..];
        Assert.Contains(".ExigerTitulaire();", route[..route.IndexOf("caisse.Map", 10, StringComparison.Ordinal)]);
        Assert.Contains("\"vente_attente_liberee\" => \"Vente en attente libérée\"", Lire("Pharma.Desktop", "Services", "Libelles.cs"));
    }
}
