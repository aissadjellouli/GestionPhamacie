namespace Pharma.Architecture.Tests;

/// <summary>
/// Pharmacies de garde (lot RSG, scripts centraux 063 et 064, décisions du titulaire du 2026-11-29) : le poste lit seulement (jamais d'écriture
/// du tableau), l'officine vient du certificat, informations publiques seulement, ticket et afficheur lus en mémoire (jamais le central au moment
/// de l'impression), rappel par e-mail sans SMS, aucune donnée personnelle dans les journaux.
/// </summary>
public class GardesPosteTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void Routes_locales_en_lecture_seule_pour_tout_employe_connecte_sans_pack()
    {
        var source = Lire("src", "Pharma.Api", "Endpoints", "GardesEndpoints.cs");
        Assert.Contains("MapGroup(\"/gardes\")", source);
        Assert.Contains("g.MapGet(\"\"", source);
        Assert.Contains("g.MapGet(\"/jour\"", source);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(source, @"\.ExigerConnexion\(\)").Count);
        Assert.DoesNotContain("MapPost", source);
        Assert.DoesNotContain("MapPut", source);
        Assert.DoesNotContain("MapDelete", source);
        Assert.DoesNotContain("ExigerPack", source);   // ouvert à toute officine inscrite au central (décision Q14)
        Assert.Contains("api.MapGardes();", Lire("src", "Pharma.Api", "Endpoints", "PharmaEndpoints.cs"));
    }

    [Fact]
    public void Route_jour_lue_en_memoire_jamais_le_central()
    {
        var source = Lire("src", "Pharma.Api", "Endpoints", "GardesEndpoints.cs");
        var jour = source[source.IndexOf("g.MapGet(\"/jour\"", StringComparison.Ordinal)..source.IndexOf("private static GardesPosteDto VersDto", StringComparison.Ordinal)];
        Assert.Contains("c.DeLaMemoire()", jour);
        Assert.DoesNotContain("ExecuterAsync", jour);
    }

    [Fact]
    public void Route_centrale_en_lecture_seule_officine_du_certificat_jamais_de_la_demande()
    {
        var source = Lire("src", "Pharma.Cloud.Api", "PointsEntree.cs");
        var debut = source.IndexOf("v1.MapGet(\"/gardes\"", StringComparison.Ordinal);
        Assert.True(debut > 0, "route GET /api/v1/gardes introuvable");
        var bloc = source[debut..source.IndexOf(".RequireRateLimiting(\"officine\");", debut, StringComparison.Ordinal)];
        Assert.Contains("await AppelantAsync(ctx, ct)", bloc);
        Assert.Contains("appelant.Officine, appelant.EmpreinteCertificat", bloc);
        Assert.Contains("no-store", bloc);
        Assert.DoesNotContain("MapPost(\"/gardes\"", source);
        var poste = Lire("src", "Pharma.Cloud.Api", "Reseau", "GardesPoste.cs");
        Assert.Contains("cloud_poste_garde_etat($1)", poste);
        Assert.DoesNotContain("INSERT", poste);
        Assert.DoesNotContain("UPDATE", poste);
    }

    [Fact]
    public void Reponses_sans_identifiant_d_officine_ni_de_compte()
    {
        foreach (var t in new[] { typeof(Pharma.Shared.ReponseGardesCentralDto), typeof(Pharma.Shared.GardeJourCentralDto), typeof(Pharma.Shared.GardeMienneCentralDto),
                     typeof(Pharma.Shared.GardesPosteDto), typeof(Pharma.Shared.GardeJourDto), typeof(Pharma.Shared.GardeMienneDto), typeof(Pharma.Shared.RappelGardeDto) })
            Assert.DoesNotContain(t.GetProperties(), p => p.PropertyType == typeof(Guid) || p.Name.Contains("Officine", StringComparison.OrdinalIgnoreCase)
                || p.Name.Contains("Compte", StringComparison.OrdinalIgnoreCase));
        // Les gardes de l'officine ne portent ni nom ni adresse ni téléphone : seul le tableau du jour (public) en a
        Assert.DoesNotContain(typeof(Pharma.Shared.GardeMienneDto).GetProperties(), p => p.Name is "Nom" or "Adresse" or "Telephone");
    }

    [Fact]
    public void Fonction_centrale_accordee_a_l_api_des_postes_seulement_officine_du_certificat_retour_arriere_present()
    {
        var sql = Lire("database", "migration", "cloud", "063_pharmacies_de_garde.sql");
        var poste = sql[sql.IndexOf("CREATE OR REPLACE FUNCTION cloud_poste_garde_etat", StringComparison.Ordinal)..];
        Assert.Contains("SECURITY DEFINER SET search_path = public, pg_temp", poste);
        Assert.Contains("cloud_reseau_exiger_certificat(p_certificat)", poste);
        Assert.Contains("GRANT EXECUTE ON FUNCTION cloud_poste_garde_etat(text) TO pharma_cloud_api;", sql);
        Assert.DoesNotContain("GRANT EXECUTE ON FUNCTION cloud_poste_garde_etat(text) TO pharma_cloud_ecrans", sql);
        foreach (var nom in new[] { "063_pharmacies_de_garde_retour.sql", "064_gardes_import_liste_officielle_retour.sql" })
            Assert.True(File.Exists(Path.Combine(BaseJetableM4.RacineDepot(), "database", "migration", "cloud", "retour", nom)), nom);
        foreach (var nom in new[] { "063_pharmacies_de_garde_tests.sql", "064_gardes_import_liste_officielle_tests.sql" })
            Assert.True(File.Exists(Path.Combine(BaseJetableM4.RacineDepot(), "database", "migration", "cloud", "tests", nom)), nom);
        // Aucune table accordée directement, aucune fonction existante redéfinie
        Assert.DoesNotContain("GRANT SELECT", sql);
        Assert.DoesNotContain("GRANT INSERT", sql);
        Assert.DoesNotContain("CREATE OR REPLACE FUNCTION cloud_reseau_pharmacie_change", sql);
    }

    [Fact]
    public void Fonctions_des_ecrans_accordees_aux_ecrans_seulement_et_import_sans_droit_direct()
    {
        var sql = Lire("database", "migration", "cloud", "063_pharmacies_de_garde.sql") + Lire("database", "migration", "cloud", "064_gardes_import_liste_officielle.sql");
        var lignesGrant = string.Join("\n", sql.Split('\n').Where(l => l.TrimStart().StartsWith("GRANT", StringComparison.Ordinal)));
        Assert.DoesNotContain("pharma_cloud_api", lignesGrant.Replace("cloud_poste_garde_etat(text) TO pharma_cloud_api", ""));
        // Contrôles internes jamais accordés
        foreach (var interne in new[] { "cloud_garde_verifier", "cloud_garde_compte_couvre", "cloud_garde_zone_officine", "cloud_garde_trouver_officine", "cloud_garde_horodatage" })
            Assert.DoesNotContain(interne + "(", lignesGrant);
        // Chaque fonction d'écran passe par la session (acteur, éditeur ou titulaire ouvert)
        foreach (var fonction in System.Text.RegularExpressions.Regex.Matches(sql, @"CREATE OR REPLACE FUNCTION (cloud_ecran_[a-z_]+)\(").Select(m => m.Groups[1].Value).Distinct())
        {
            var debut = sql.IndexOf($"CREATE OR REPLACE FUNCTION {fonction}(", StringComparison.Ordinal);
            var fin = sql.IndexOf("END $$;", debut, StringComparison.Ordinal);
            var corps = sql[debut..fin];
            Assert.True(corps.Contains("cloud_ecran_editeur(") || corps.Contains("cloud_ecran_garde_acteur(") || corps.Contains("cloud_ecran_ouvrir_titulaire(") || fonction == "cloud_ecran_garde_acteur",
                $"{fonction} : session non contrôlée");
        }
    }

    [Fact]
    public void Ticket_et_afficheur_lisent_la_memoire_du_serveur_de_l_officine_jamais_le_central()
    {
        var ticket = Lire("src", "Pharma.Application", "Caisse", "Ticket.cs");
        Assert.Contains("Gardes.MemoireGardes", ticket);
        Assert.DoesNotContain("IClientGardes", ticket);
        Assert.Contains("t.Garde", Lire("src", "Pharma.Infrastructure", "Impression", "DocumentsPdf.cs"));
        Assert.Contains("t.Garde is { Count: > 0 }", Lire("src", "Pharma.Desktop", "Services", "ImprimanteTickets.cs"));
        var afficheur = Lire("src", "Pharma.Desktop", "Services", "AfficheurClient.cs");
        Assert.Contains("gardes?.EnCours()", afficheur);
        Assert.DoesNotContain("api/v1", afficheur);
        Assert.Contains("GardesMax = 3", afficheur);
        var service = Lire("src", "Pharma.Desktop", "Services", "GardesDuPoste.cs");
        Assert.Contains("GardesJourAsync", service);   // route « /jour » : mémoire seulement
        Assert.DoesNotContain("GardesAsync(true", service);
    }

    [Fact]
    public void Rappel_par_e_mail_sans_sms_sur_le_sujet_commandes_gardes_et_pastille_sur_le_poste()
    {
        var alertes = Lire("src", "Pharma.Application", "Notifications", "Notifications.cs");
        var debut = alertes.IndexOf("public Task<int> GardeAsync", StringComparison.Ordinal);
        Assert.True(debut > 0);
        var corps = alertes[debut..alertes.IndexOf("public Task ReglagesImposesAsync", debut, StringComparison.Ordinal)];
        Assert.Contains("TypeNotification.CommandesGardes", corps);
        Assert.DoesNotContain("TypeNotification.Synchronisation", corps);
        Assert.Contains("detail, null, null)", corps);   // ni HTML particulier ni SMS
        Assert.Contains("GardeAsync", Lire("src", "Pharma.Application", "Notifications", "AlertesSelonOffre.cs"));
        Assert.Contains("AddHostedService<Pharma.Api.Taches.ActualisationGardes>", Lire("src", "Pharma.Api", "Program.cs"));
        Assert.Contains("\"garde\"", Lire("src", "Pharma.Desktop", "Services", "PastillesBarre.cs"));
        Assert.Contains("patients/gardes", Lire("src", "Pharma.Desktop", "Services", "Domaines.cs"));
    }

    [Fact]
    public void Aucune_donnee_personnelle_dans_les_journaux_de_la_tache_et_de_la_base()
    {
        var tache = Lire("src", "Pharma.Api", "Taches", "ActualisationGardes.cs");
        foreach (var log in System.Text.RegularExpressions.Regex.Matches(tache, @"logger\.Log\w+\([^;]*;").Select(m => m.Value))
        {
            Assert.DoesNotContain(".Nom", log);
            Assert.DoesNotContain("Adresse", log);
            Assert.DoesNotContain("Telephone", log);
        }
        var depot = Lire("src", "Pharma.Infrastructure", "Gardes", "GardesRappelSql.cs");
        Assert.Contains("jsonb_build_object('cle', $1::text)", depot);   // clé = début et type, jamais un nom
    }
}
