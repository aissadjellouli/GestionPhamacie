using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// H2-4 (« go all H2 » du 2026-12-11, script central 124) : règlements de l'officine légère avec ses confrères reliés et réponse aux
/// mouvements annoncés (Q4 : déclaré par l'un, confirmé par l'autre). Accès au titulaire seulement ; déclarer et confirmer avec le code de
/// l'action « echange » (Q2), contester avec une raison (ZoneTexte), annuler sans code ; montant mis en forme ; chaque statut a son
/// message ; listes fermées identiques à la base ; tableau paginé filtré côté base ; formulaires en fenêtre ; saisie gardée ; wilaya
/// jamais en code seul ; aucun style en ligne.
/// </summary>
public class ReglementsLegereEcransTests
{
    private static readonly Guid Officine = Guid.Parse("0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10");
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static string Source(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), "src", "Pharma.Cloud.Web", .. chemin]));
    private static string Page => Source("Composants", "Pages", "ReglementsLegere.razor");
    private static string Actions => Source("Points", "ActionsReglementsLegere.cs");
    private static string Sql => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "124_reglements_officine_legere.sql"));

    [Fact]
    public void Page_et_actions_au_titulaire_seulement()
    {
        foreach (var c in new[] { $"/mes-officines/{Officine:D}/reglements", $"/actions/mes-officines/{Officine:D}/reglement-declarer",
                                  $"/actions/mes-officines/{Officine:D}/mouvement-traiter" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        Assert.Equal("Règlements avec les confrères", FilAriane.Construire($"mes-officines/{Officine:D}/reglements", "Pharmacie L").Last().Libelle);
        Assert.Equal(2, Regex.Matches(Actions, @"if \(ctx\.Session\(\) is not \{ Editeur: false \}\) return Results\.Redirect\(""/acces-refuse""\);").Count);
        var fiche = Source("Composants", "Partages", "FicheLegereTitulaire.razor");
        Assert.Contains("/reglements\")\" title=\"Règlements avec les confrères\">Règlements</a>", fiche);
        Assert.Contains("MouvementsAConfirmer", fiche);
    }

    [Fact]
    public void Declarer_et_confirmer_avec_le_code_echange_contester_et_annuler_sans_code()
    {
        Assert.NotNull(ActionsCode.Trouver(ActionsCode.Echange));
        Assert.Contains("codes.EmpreinteAction(Codes.ActionsCode.Echange, f[\"code\"]), id, confrere", Actions);
        Assert.Contains("decision == \"confirmer\" ? codes.EmpreinteAction(Codes.ActionsCode.Echange, f[\"code\"]) : null", Actions);
        Assert.Equal(2, Regex.Matches(Actions, @"\}\)\.RequireRateLimiting\(""code""\);").Count);
        Assert.Single(Regex.Matches(Page, @"<ChampCode Action=""echange"" Id=""code-reglement"" Formulaire=""@FDeclarer"""));
        Assert.Single(Regex.Matches(Page, @"<ChampCode Action=""echange"" Id=""code-confirmer"" Formulaire=""@FConfirmer"""));
        Assert.Contains("<ZoneTexte Id=\"raison-contestation\" Nom=\"raison\" Max=\"300\"", Page);
        // Base : code exigé pour déclarer et pour confirmer seulement
        Assert.Equal(2, Regex.Matches(Sql, @"r := cloud_ecran_controler_code\(t\.session_id, 'action', p_empreinte_code\);").Count);
        Assert.Contains("IF p_decision = 'confirmer' THEN", Sql);
    }

    [Fact]
    public void Saisie_gardee_apres_un_refus()
    {
        Assert.Contains("Saisie.Texte(FDeclarer, \"montant\")", Page);
        Assert.Contains("Saisie.Texte(FDeclarer, \"reference\")", Page);
        Assert.Contains("Saisie.Choisi(FDeclarer, \"confrere\", cle)", Page);
        Assert.Contains("Saisie.Choisi(FDeclarer, \"sens\", cle)", Page);
        Assert.Contains("Valeur=\"@Saisie.Texte(FContester, \"raison\")\"", Page);
        Assert.Contains("<input type=\"hidden\" name=\"formulaire\" value=\"@FContester\" />", Page);
        Assert.Contains("&declarer=1&erreur={Cle(statut)}", Actions);
        Assert.Contains("&nature={nature}&mouvement={mouvement:D}&erreur={Cle(statut)}", Actions);
    }

    [Fact]
    public void Montant_saisi_mis_en_forme()
    {
        Assert.Equal(1500.5m, ActionsReglementsLegere.Montant(" 1 500,50 "));
        Assert.Equal(0.01m, ActionsReglementsLegere.Montant("0.01"));
        Assert.Equal(100_000_000m, ActionsReglementsLegere.Montant("100000000"));
        foreach (var faux in new[] { "", "0", "-5", "1,005", "100000000,01", "abc", "1e3", null })
            Assert.Null(ActionsReglementsLegere.Montant(faux));
        Assert.Contains("p_montant IS NULL OR p_montant <= 0 OR p_montant > 100000000 OR p_montant * 100 <> trunc(p_montant * 100) THEN 'montant'", Sql);
    }

    [Fact]
    public void Listes_fermees_identiques_a_la_base_et_libelles()
    {
        Assert.Equal(["recu", "verse"], ActionsReglementsLegere.Sens.Select(s => s.Cle));
        Assert.Equal(["especes", "cheque", "virement", "autre"], ActionsReglementsLegere.Modes.Select(s => s.Cle));
        Assert.Equal(["annonce", "confirme", "conteste", "annule"], ActionsReglementsLegere.Etats.Select(s => s.Cle));
        Assert.Contains("p_sens NOT IN ('recu', 'verse') THEN 'sens'", Sql);
        Assert.Contains("p_mode NOT IN ('especes', 'cheque', 'virement', 'autre') THEN 'mode'", Sql);
        Assert.Equal(("À confirmer", "info"), (ActionsReglementsLegere.LibelleEtat("annonce"), ActionsReglementsLegere.Pastille("annonce")));
        Assert.Equal(("Confirmé", "ok"), (ActionsReglementsLegere.LibelleEtat("valide"), ActionsReglementsLegere.Pastille("confirme")));
        Assert.Equal(("Contesté", "attention"), (ActionsReglementsLegere.LibelleEtat("contestee"), ActionsReglementsLegere.Pastille("conteste")));
        Assert.Equal(("Vous", "Le confrère"), (ActionsReglementsLegere.LibelleDeclarePar("legere"), ActionsReglementsLegere.LibelleDeclarePar("equipee")));
        Assert.Equal(("Règlement reçu", "Règlement versé", "Donné"),
            (ActionsEchangesLegere.LibelleLigne("reglement", "recu"), ActionsEchangesLegere.LibelleLigne("reglement", "verse"), ActionsEchangesLegere.LibelleLigne("echange", "donne")));
    }

    [Fact]
    public void Chaque_statut_a_son_message()
    {
        foreach (var s in new[] { "refuse", "service", "relation", "sens", "mode", "montant", "reference", "double", "inconnu", "fige", "decision", "raison" })
        {
            Assert.Equal("reglement_legere_" + s, ActionsReglementsLegere.Cle(s));
            Assert.Contains($"'{s}'", Sql);
        }
        Assert.Equal("reglement_legere_refuse", ActionsReglementsLegere.Cle("inattendu"));
        foreach (var ok in new[] { "reglement_legere_declare", "mouvement_legere_confirme", "mouvement_legere_conteste", "mouvement_legere_annule" })
            Assert.NotNull(Messages.Reussite(ok));
    }

    [Fact]
    public void Tableau_pagine_filtre_cote_base_fenetres_wilaya_avec_son_nom_aucun_style()
    {
        Assert.Single(Regex.Matches(Page, "<PaginationEcran "));
        Assert.Contains("Depot.TitulaireLegereReglementsAsync(jeton, Id, ConfrereChoisi, Etat, Du, Au, PageCourante, Taille, ct)", Page);
        Assert.Equal(2, Regex.Matches(Page, "<FenetreFiche ").Count);
        Assert.Contains("$\"{code} · {nom}\"", Page);
        Assert.DoesNotContain("style=", Page);
        var registre = Source("Composants", "Pages", "EchangesLegere.razor");
        Assert.Contains("Table.Valeur(l, \"argent_recu\")", registre);
        Assert.Contains("Table.Valeur(l, \"a_traiter\") is true", registre);
        Assert.DoesNotContain("style=", registre);
        Assert.Contains("\"SELECT * FROM cloud_ecran_titulaire_legere_reglements($1, $2, $3, $4, $5, $6, $7, $8)\"", Source("Donnees", "DepotEcrans.cs"));
    }
}
