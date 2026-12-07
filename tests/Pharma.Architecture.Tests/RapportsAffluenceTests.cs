namespace Pharma.Architecture.Tests;

/// <summary>
/// Horaires d'affluence (2026-12-06) : rubrique de l'écran des rapports, route sous le droit des rapports ; la teinte des cases vient de la
/// feuille de styles (un seul ton), jamais d'un style en ligne, et le nombre reste écrit dans la case.
/// </summary>
public class RapportsAffluenceTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([RacineDepot(), "src", .. chemin]));

    [Fact]
    public void La_route_exige_le_droit_des_rapports()
    {
        var api = Lire("Pharma.Api", "Endpoints", "RapportsEndpoints.cs");
        var corps = api[api.IndexOf("\"/affluence\"", StringComparison.Ordinal)..];
        Assert.Contains(".ExigerPermission(Permissions.RapportsVentes)", corps[..corps.IndexOf("rapports.Map", StringComparison.Ordinal)]);
    }

    [Fact]
    public void La_rubrique_est_au_menu_des_rapports_et_ses_teintes_sont_dans_la_feuille_de_styles()
    {
        var ecran = Lire("Pharma.Desktop", "Composants", "Pages", "Rapports.razor");
        Assert.Contains("new(\"affluence\", \"Affluence\"),", ecran);
        Assert.Contains("class=\"affluence-@NiveauAffluence(m)\"", ecran);
        Assert.Contains("@(m > 0 ? Moyenne(m) : \"\")", ecran);
        var styles = Lire("Pharma.Desktop", "wwwroot", "css", "app.css");
        for (var n = 1; n <= 4; n++) Assert.Contains($".affluence-{n} {{ background: color-mix(in srgb, var(--graphique) ", styles);
    }

    [Fact]
    public void La_liste_des_patients_beneficiaires_exige_aussi_le_droit_de_l_historique_et_n_est_jamais_gardee_en_cache()
    {
        var api = Lire("Pharma.Api", "Endpoints", "RapportsEndpoints.cs");
        var corps = api[api.IndexOf("\"/remises-dons/patients\"", StringComparison.Ordinal)..];
        corps = corps[..corps.IndexOf("rapports.Map", StringComparison.Ordinal)];
        Assert.Contains(".ExigerPermission(Permissions.RapportsVentes)", corps);
        Assert.Contains(".ExigerPermission(Permissions.PatientsHistorique)", corps);
        Assert.Contains("CacheControl = \"no-store\"", corps);
        // La rubrique n'est au menu qu'avec le droit
        Assert.Contains(".. Session.A(\"patients.historique\") ? [new RubriqueRapport(\"beneficiaires\", \"Patients bénéficiaires\")]", Lire("Pharma.Desktop", "Composants", "Pages", "Rapports.razor"));
    }

    [Fact]
    public void Les_durees_de_service_restent_dans_l_officine_et_la_caisse_envoie_le_debut_de_la_vente()
    {
        // Script 220 : table à part, classée « jamais » (la table des ventes recopiée au central n'est pas modifiée)
        var racine = Path.Combine(RacineDepot(), "database");
        var script = File.ReadAllText(Path.Combine(racine, "migration", "officine", "220_durees_vente_attente.sql"));
        Assert.Contains("('vente_duree', 'jamais', '{vente_id}'", script);
        Assert.DoesNotContain("ALTER TABLE vente ", script);
        Assert.Contains("('vente_duree', 'jamais', '{vente_id}'", File.ReadAllText(Path.Combine(racine, "init", "officine", "03_seed_referentiel.sql")));
        Assert.True(File.Exists(Path.Combine(racine, "migration", "officine", "retour", "220_durees_vente_attente_retour.sql")));

        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("if (lignes.Count == 0) debutVente = null; else debutVente ??= DateTime.UtcNow;", caisse);
        Assert.Contains("DebutVente: debutVente,   // script 220", caisse);   // envoyé à l'encaissement
        Assert.Contains("DebutVente: debutVente);", caisse);                                        // gardé par la mise en attente
        Assert.Contains("debutVente = p.DebutVente ?? debutVente;", caisse);                        // rendu à la reprise

        var attente = Lire("Pharma.Infrastructure", "Caisse", "VentesEnAttenteSql.cs");
        Assert.Contains("attente_depuis = now(), mises_en_attente = mises_en_attente + 1", attente);   // remise en attente
        Assert.Contains("attente_depuis = NULL", attente);                                             // reprise : attente close et cumulée
        Assert.Contains("INSERT INTO vente_duree", Lire("Pharma.Infrastructure", "Caisse", "VentesEcritureSql.cs"));

        var api = Lire("Pharma.Api", "Endpoints", "RapportsEndpoints.cs");
        var corps = api[api.IndexOf("@/durees@".Replace('@', '"'), StringComparison.Ordinal)..];
        Assert.Contains(".ExigerPermission(Permissions.RapportsVentes)", corps[..corps.IndexOf("rapports.Map", StringComparison.Ordinal)]);
    }

    [Fact]
    public void Le_rapport_par_vendeur_est_reserve_au_titulaire_sur_l_ecran_et_sur_la_route()
    {
        var api = Lire("Pharma.Api", "Endpoints", "RapportsEndpoints.cs");
        var corps = api[api.IndexOf("@/vendeurs@".Replace('@', '"'), StringComparison.Ordinal)..];
        corps = corps[..corps.IndexOf("rapports.Map", StringComparison.Ordinal)];
        Assert.Contains(".ExigerPermission(Permissions.RapportsVentes)", corps);
        Assert.Contains(".ExigerTitulaire()", corps);
        var ecran = Lire("Pharma.Desktop", "Composants", "Pages", "Rapports.razor");
        Assert.Contains(".. Session.A(@role.titulaire@) ? [new RubriqueRapport(@vendeurs@, @Par vendeur@)]".Replace('@', '"'), ecran);
        // Le lien vers les patients d'un vendeur demande le droit de l'historique des patients
        Assert.Contains("@if (v.Beneficiaires > 0 && Session.A(#patients.historique#))".Replace('#', '"'), ecran);
        // Auteur d'une annulation : lu au journal des actions
        Assert.Contains("j.action = 'vente_annulee' AND j.table_cible = 'vente'", Lire("Pharma.Infrastructure", "Lecture", "VentesParVendeurSql.cs"));
    }

    private static string RacineDepot()
    {
        if (Environment.GetEnvironmentVariable("PHARMA_RACINE_DEPOT") is { Length: > 0 } racine) return racine;
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }
}
