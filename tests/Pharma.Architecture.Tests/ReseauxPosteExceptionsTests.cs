using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// « Go réseaux sur poste » (décision du titulaire du 2026-11-29, scripts local 192 et central 066) : exceptions de réglage par réseau et départ
/// d'un réseau depuis le poste. Le poste exige le droit « reseau.regler » et le pack G sur chaque route, le départ ressaisit le mot de passe de
/// l'employé, le central ne prend l'officine que dans le certificat, aucune liste d'adhésions n'est gardée sur le poste, les fonctions internes du
/// central restent fermées, les scripts ont leur retour, leur test et leur place dans l'init et dans les deux solutions.
/// </summary>
public class ReseauxPosteExceptionsTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    private static string Bloc(string source, string debut, string fin)
    {
        var i = source.IndexOf(debut, StringComparison.Ordinal);
        Assert.True(i >= 0, $"« {debut} » introuvable");
        var j = source.IndexOf(fin, i, StringComparison.Ordinal);
        Assert.True(j > i, $"« {fin} » introuvable après « {debut} »");
        return source[i..j];
    }

    [Fact]
    public void Routes_locales_droit_reseau_sur_chacune_pack_G_hors_services_de_base_et_nombre_de_routes()
    {
        var source = Lire("src", "Pharma.Api", "Endpoints", "ReseauEndpoints.cs");
        // Quatorze routes : réglages (2), groupe (2), mes réseaux, exceptions (3), quitter, communes, groupe/zone/consultations (5) ; chacune porte le droit et le pack
        Assert.Equal(24, Regex.Matches(source, @"g\.Map(Get|Put|Post|Delete)\(").Count); // 24 = + liste du stock du groupe, ses officines et pages vues (script central 130) ; 16 = + cascade et lieux (script central 067) ; 18 = + reprises et leur fermeture (retour du service, 2026-11-30) ; 19 = + réponse gardée du groupe (2026-11-30) ; 21 = + équivalent en stock et raison (script 202)
        // Pack G recentré (2026-12-11) : réglages (2), mes réseaux, exceptions (3), quitter et communes ouverts sans le pack G ; les 13 autres le gardent
        Assert.Equal(16, Regex.Matches(source, @"\.ExigerPack\(PacksOffre\.MultiOfficines\)").Count); // 16 = + stock du groupe (130)
        Assert.Equal(24, Regex.Matches(source, @"\.ExigerPermission\(Permissions\.Reseau(Regler|Consulter)\)").Count); // 24 = + stock du groupe (130)
        foreach (var route in new[] { "g.MapGet(\"/exceptions\"", "g.MapPut(\"/exceptions\"", "g.MapDelete(\"/exceptions\"", "g.MapPost(\"/quitter\"" })
        {
            var debut = source.IndexOf(route, StringComparison.Ordinal);
            Assert.True(debut > 0, route + " introuvable");
            var fin = source.IndexOf("g.Map", debut + route.Length, StringComparison.Ordinal);
            var bloc = source[debut..fin];
            Assert.DoesNotContain("ExigerPack", bloc);
            Assert.Contains("ExigerPermission(Permissions.ReseauRegler)", bloc);   // jamais le droit de simple consultation
            Assert.DoesNotContain("ReseauConsulter", bloc);
        }
        // Rejoindre reste au central : aucune route d'adhésion sur le poste
        Assert.DoesNotContain("/rejoindre", source);
        Assert.DoesNotContain("/adherer", source);
    }

    [Fact]
    public void Depart_ordre_des_controles_droit_cle_synchronisation_puis_mot_de_passe_puis_central()
    {
        var cas = Lire("src", "Pharma.Application", "Reseau", "ReseauxDuPoste.cs");
        var debut = cas.IndexOf("public sealed class QuitterReseau", StringComparison.Ordinal);
        Assert.True(debut > 0);
        var code = cas[debut..];
        var ordre = new[] { "droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler", "CleValide(reseau)", "ChercherStockGroupe.AdresseAsync", "verification.VerifierAsync", "client.QuitterAsync" }
            .Select(m => code.IndexOf(m, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, ordre);
        Assert.Equal(ordre.Order().ToList(), ordre);
        // Le mot de passe sert à la vérification et nulle part ailleurs : ni journal, ni message, ni alerte
        Assert.Contains("verification.VerifierAsync(utilisateurId, motDePasse, ", code);
        Assert.Equal(2, Regex.Matches(code, @"\bmotDePasse\b").Count);   // le paramètre et l'appel de vérification, rien d'autre
        Assert.DoesNotContain("[\"motDePasse\"]", code);
        Assert.DoesNotMatch(@"(?<!Champ)MotDePasse\s*=", code);
        // Le titulaire est prévenu quand quelqu'un d'autre quitte ; le central reste la seule vérité : aucune liste d'adhésions sur le poste
        Assert.Contains("!await droits.EstTitulaireAsync(utilisateurId", code);
        Assert.Contains("alertes.ReseauQuitteAsync", code);
        Assert.Contains("\"depuis\"] = \"poste\"", code);
        Assert.DoesNotContain("reseau_adhesion_poste", code);
    }

    [Fact]
    public void Notification_du_titulaire_sur_un_sujet_existant_sans_nouveau_sujet()
    {
        var source = Lire("src", "Pharma.Application", "Notifications", "Notifications.cs");
        var bloc = Bloc(source, "public Task<int> ReseauQuitteAsync", "public Task ReglagesImposesAsync");
        Assert.Contains("TypeNotification.Synchronisation", bloc);
        Assert.DoesNotContain("TypeNotification.Reseau", source);
    }

    [Fact]
    public void Central_route_de_depart_officine_du_certificat_jamais_de_la_demande_sans_donnee_de_stock()
    {
        var points = Lire("src", "Pharma.Cloud.Api", "PointsEntree.cs");
        var bloc = Bloc(points, "v1.MapPost(\"/reseau/quitter\"", ".RequireRateLimiting(\"officine\");");
        Assert.Contains("await AppelantAsync(ctx, ct)", bloc);
        Assert.Contains("appelant.Officine, appelant.EmpreinteCertificat", bloc);
        Assert.Contains("no-store", bloc);
        Assert.Contains("catch (ReponseCentraleVideException v) { return AnomalieBase", bloc);
        Assert.Contains("p.SqlState == \"42501\"", bloc);
        // Journal du serveur : pas de numéro d'employé, pas de nom de réseau (ni intitulé)
        Assert.DoesNotContain("d.Auteur", bloc);
        Assert.DoesNotMatch(@"\bd\.Reseau\b", bloc);
        var dto = typeof(Pharma.Shared.DemandeQuitterReseauCentralDto);
        Assert.DoesNotContain(dto.GetProperties(), p => p.PropertyType == typeof(Guid) || p.Name.Contains("Officine", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(Pharma.Shared.ReponseQuitterReseauCentralDto).GetProperties(), p => p.PropertyType == typeof(Guid));
        // SQL paramétré : le réseau et l'auteur partent en paramètres, jamais concaténés
        var poste = Lire("src", "Pharma.Cloud.Api", "Reseau", "ReseauPoste.cs");
        var depart = Bloc(poste, "public static async Task<ReponseQuitterReseauCentralDto> QuitterAsync", "private static string? Borne");
        Assert.Contains("cloud_poste_reseau_quitter($1, $2, $3)", depart);
        Assert.DoesNotContain("$\"", depart);
        Assert.Contains("PoserOfficineAsync(cnx, tx, officine, ct)", depart);
    }

    [Fact]
    public void Dtos_du_poste_sans_identifiant_d_officine_et_mot_de_passe_seulement_dans_la_demande_de_depart()
    {
        foreach (var t in new[] { typeof(Pharma.Shared.ExceptionReseauDto), typeof(Pharma.Shared.ReseauPosteDto), typeof(Pharma.Shared.ReponseQuitterReseauDto) })
            Assert.DoesNotContain(t.GetProperties(), p => p.PropertyType == typeof(Guid) || p.Name.Contains("Officine", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("MotDePasse"));
        Assert.Contains(typeof(Pharma.Shared.DemandeQuitterReseauDto).GetProperties(), p => p.Name == "MotDePasse");
        Assert.DoesNotContain(typeof(Pharma.Shared.DemandeQuitterReseauCentralDto).GetProperties(), p => p.Name.Contains("MotDePasse"));   // le central ne reçoit jamais le mot de passe
        // Pas d'exception pour la quantité exacte : la réponse reste « disponible oui/non »
        Assert.DoesNotContain(typeof(Pharma.Shared.ExceptionReseauDto).GetProperties(), p => p.Name.Contains("Niveau"));
    }

    [Fact]
    public void Script_central_066_fonctions_du_poste_accordees_a_l_api_seulement_et_gardes_de_rejeu_des_anciennes_definitions()
    {
        var sql = Lire("database", "migration", "cloud", "066_reseau_exceptions_poste.sql");
        Assert.Contains("GRANT EXECUTE ON FUNCTION cloud_poste_reseau_liste(text), cloud_poste_reseau_quitter(text, text, bigint) TO pharma_cloud_api;", sql);
        Assert.DoesNotContain("TO pharma_cloud_ecrans", sql);
        Assert.Contains("REVOKE ALL ON FUNCTION cloud_reseau_exception_change(), cloud_reseau_reglage(uuid, text), cloud_reseau_actif(uuid, text),", sql);
        // Chaque fonction du script (déclencheur, réglage, actif, recherche, état, faits, faits de plainte, liste, départ) est SECURITY DEFINER à chemin fixé
        Assert.Equal(9, Regex.Matches(sql, "SECURITY DEFINER SET search_path = public, pg_temp").Count);
    }

    [Fact]
    public void Anciennes_definitions_gardees_au_rejeu_et_retour_arriere_present()
    {
        var f062 = Lire("database", "migration", "cloud", "062_reseau_rs4_zone_entraide.sql");
        var f059 = Lire("database", "migration", "cloud", "059_reseau_corrections_votes_plaintes.sql");
        foreach (var (source, fonction) in new[] { (f062, "cloud_reseau_faits"), (f062, "cloud_poste_reseau_zone"), (f062, "cloud_poste_reseau_rs4_etat"), (f059, "cloud_reseau_faits_plainte") })
        {
            Assert.Contains($"proname = '{fonction}') THEN\n", source.Replace("\r\n", "\n"));
            Assert.Contains($"RAISE NOTICE '{fonction} : définition plus récente gardée';", source);
        }
        Assert.Contains("to_regprocedure('public.cloud_reseau_actif(uuid,text)') IS NOT NULL", f062);
        Assert.Contains("to_regprocedure('public.cloud_reseau_actif(uuid,text)') IS NOT NULL", f059);
        var retour = Lire("database", "migration", "cloud", "retour", "066_reseau_exceptions_poste_retour.sql");
        Assert.Contains("\\ir ../059_reseau_corrections_votes_plaintes.sql", retour);
        Assert.Contains("\\ir ../062_reseau_rs4_zone_entraide.sql", retour);
        Assert.True(retour.IndexOf("DROP FUNCTION IF EXISTS cloud_reseau_actif", StringComparison.Ordinal) < retour.IndexOf("\\ir ../062", StringComparison.Ordinal), "gardes levées avant le rejeu");
        foreach (var chemin in new[] { new[] { "database", "migration", "cloud", "tests", "066_reseau_exceptions_poste_tests.sql" }, ["database", "migration", "officine", "retour", "192_reseau_exception_retour.sql"], ["database", "migration", "officine", "tests", "192_reseau_exception_tests.sql"] })
            Assert.True(File.Exists(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin])), string.Join('/', chemin));
        Assert.Contains("Tests 066 : tous réussis (transaction annulée)", Lire("database", "migration", "cloud", "tests", "066_reseau_exceptions_poste_tests.sql"));
    }

    [Fact]
    public void Script_local_192_table_montante_cle_reseau_dans_l_init_et_le_miroir_central()
    {
        var migration = Lire("database", "migration", "officine", "192_reseau_exception.sql");
        Assert.Contains("'montante'", migration);
        Assert.Contains("cle_colonnes = '{reseau}'", migration);
        Assert.Contains("officine_id          uuid NOT NULL DEFAULT officine_courante()", migration);
        Assert.Contains("CREATE TABLE IF NOT EXISTS reseau_exception", migration);
        Assert.Contains("CREATE TABLE public.reseau_exception (", Lire("database", "init", "officine", "01_schema.sql"));
        Assert.Contains("('reseau_exception', 'montante', '{reseau}'", Lire("database", "init", "officine", "03_seed_referentiel.sql"));
        Assert.Contains("CREATE TABLE IF NOT EXISTS public.\"reseau_exception\"", Lire("database", "migration", "cloud", "002_tables_miroir.sql"));
        Assert.Single(Directory.GetFiles(Path.Combine(BaseJetableM4.RacineDepot(), "database", "migration", "officine"), "192_*.sql"));
    }

    [FactPostgres]
    public void Test_SQL_192_passe_sur_une_base_jetable_neuve_aller_retour_aller()
    {
        // Le test SQL du script 192 (database/migration/officine/tests, transaction annulée) rejoue le script, ses contraintes, la synchronisation, le retour arrière puis l'aller
        // sur une copie jetable « pharmacie_jetable_m4_… » créée par l'init (01_schema.sql et 03_seed_referentiel.sql), supprimée à la fin
        using var base_ = new BaseJetableM4();
        Assert.True(base_.Disponible, "Base jetable non créée (PostgreSQL injoignable ou sans droit CREATEDB).");
        var test = Path.Combine(BaseJetableM4.RacineDepot(), "database", "migration", "officine", "tests", "192_reseau_exception_tests.sql");
        var (code, erreurs) = base_.Lancer(["-f", BaseJetableM4.Chemin(test)]);
        Assert.True(code == 0, "Test SQL 192 en échec : " + erreurs);
    }

    [Fact]
    public void Ecran_du_poste_tableau_pagine_regler_quitter_avec_mot_de_passe_sans_garder_le_mot_de_passe()
    {
        var page = Lire("src", "Pharma.Desktop", "Composants", "Pages", "AdminReseau.razor");
        Assert.Contains("<Pagination Total=\"ReseauxFiltres.Count\"", page);
        Assert.Contains("data-champ=\"reseau_regler\"", page);
        Assert.Contains("data-champ=\"reseau_quitter\"", page);
        Assert.Contains("@if (r.Rejoint) { <button type=\"button\" class=\"lien-bouton danger\" data-champ=\"reseau_quitter\"", page);   // « Quitter » seulement pour un réseau rejoint
        Assert.Contains("<FenetreMotDePasseTitulaire Demande=\"demandeMdp\"", page);
        Assert.Contains("\"Votre mot de passe\"", page);                                         // l'employé connecté, pas seulement le titulaire
        Assert.Contains("class=\"tableau-cadre\" data-hauteur-min=\"120\"", page);               // seul le tableau défile (poste.js)
        // Saisie gardée : l'exception est conservée à l'écran après un refus ; le mot de passe n'est jamais mis dans un champ de la page
        Assert.Contains("erreurFiche = await Api.EnregistrerExceptionReseauAsync", page);
        Assert.DoesNotContain("private string? motDePasse", page);
        Assert.DoesNotContain("@bind=\"motDePasse\"", page);
        // Tous les réseaux, rejoints ou non : le tableau ne se limite plus aux réseaux rejoints
        Assert.Contains("(fEtat == \"rejoint\") == r.Rejoint", page);
        Assert.Contains("fEtat == \"\"", page);
    }

    [Fact]
    public void Nouveaux_fichiers_dans_les_deux_solutions()
    {
        var sln = Lire("PharmaOfficine.sln");
        var slnx = Lire("PharmaOfficine.slnx");
        foreach (var f in new[]
                 {
                     "database/migration/officine/192_reseau_exception.sql", "database/migration/officine/retour/192_reseau_exception_retour.sql", "database/migration/officine/tests/192_reseau_exception_tests.sql",
                     "database/migration/cloud/066_reseau_exceptions_poste.sql", "database/migration/cloud/retour/066_reseau_exceptions_poste_retour.sql", "database/migration/cloud/tests/066_reseau_exceptions_poste_tests.sql"
                 })
        {
            Assert.Contains(f, slnx);
            Assert.Contains(f.Replace('/', '\\'), sln);
        }
    }
}
