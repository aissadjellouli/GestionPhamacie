using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// H2-3 (« go all H2 » du 2026-12-11, script central 123) : remise par le titulaire léger (lots, péremptions, prix par boîte ; code de
/// l'action « echange », Q2), registre des échanges (balance, historique, page imprimable, Q8). Accès au titulaire seulement ; saisies
/// mises en forme pour la base ; chaque statut a son message ; wilaya jamais en code seul ; aucun style en ligne ; aucune écriture
/// depuis le registre.
/// </summary>
public class EchangesLegereEcransTests
{
    private static readonly Guid Officine = Guid.Parse("0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10");
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static string Source(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), "src", "Pharma.Cloud.Web", .. chemin]));
    private static string Registre => Source("Composants", "Pages", "EchangesLegere.razor");
    private static string Imprimable => Source("Composants", "Pages", "EchangeLegereImprimable.razor");
    private static string Demandes => Source("Composants", "Pages", "DemandesRecuesLegere.razor");
    private static string Sql => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "123_remise_registre_officine_legere.sql"));
    private static IFormCollection F(params (string, string)[] v) => new FormCollection(v.ToDictionary(x => x.Item1, x => new StringValues(x.Item2)));

    [Fact]
    public void Pages_et_remise_au_titulaire_seulement()
    {
        foreach (var c in new[] { $"/mes-officines/{Officine:D}/echanges", $"/mes-officines/{Officine:D}/echange-imprimable",
                                  $"/actions/mes-officines/{Officine:D}/demande-remettre" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        Assert.Equal("Échanges avec les confrères", FilAriane.Construire($"mes-officines/{Officine:D}/echanges", "Pharmacie L").Last().Libelle);
        Assert.Equal("Échange à imprimer", FilAriane.Construire($"mes-officines/{Officine:D}/echange-imprimable", "Pharmacie L").Last().Libelle);
        Assert.Contains("/echanges\")\" title=\"Échanges avec les confrères (registre et balance)\">Échanges</a>", Source("Composants", "Partages", "FicheLegereTitulaire.razor"));
    }

    [Fact]
    public void Remise_avec_le_code_de_l_action_echange()
    {
        Assert.NotNull(ActionsCode.Trouver(ActionsCode.Echange));
        Assert.Equal("action", ActionsCode.ObjetBase(ActionsCode.Echange));
        Assert.Contains("codes.EmpreinteAction(Codes.ActionsCode.Echange, f[\"code\"])", Source("Points", "ActionsDemandesRecues.cs"));
        Assert.Single(Regex.Matches(Demandes, @"<ChampCode Action=""echange"" Id=""code-remise"" Formulaire=""@FRemise"""));
        Assert.Contains("r := cloud_ecran_controler_code(t.session_id, 'action', p_empreinte_code);", Sql);
        Assert.Contains("\"/mes-officines/{id:guid}/demande-remettre\"", Source("Points", "ActionsDemandesRecues.cs"));
        Assert.Contains("}).RequireRateLimiting(\"code\");", Source("Points", "ActionsDemandesRecues.cs"));
    }

    [Fact]
    public void Lots_et_prix_saisis_mis_en_forme_pour_la_base()
    {
        var accordees = new Dictionary<int, int> { [1] = 2, [2] = 0, [3] = 1 };
        var f = F(("lot1", " LOT-A "), ("per1", "2031-01-31"), ("prix1", "150,5"), ("lot3", "B7"), ("per3", "2030-12-01"), ("prix3", "1 250.75"));
        Assert.Equal("[{\"rang\":1,\"lot\":\"LOT-A\",\"peremption\":\"2031-01-31\",\"quantite\":2},{\"rang\":3,\"lot\":\"B7\",\"peremption\":\"2030-12-01\",\"quantite\":1}]",
            ActionsDemandesRecues.LotsRemise(f, accordees));
        Assert.Equal("[{\"rang\":1,\"prix\":150.5},{\"rang\":3,\"prix\":1250.75}]", ActionsDemandesRecues.PrixRemise(f, accordees));
        Assert.Null(ActionsDemandesRecues.LotsRemise(F(("lot1", "A"), ("per1", "31/01/2031")), new Dictionary<int, int> { [1] = 1 }));
        Assert.Null(ActionsDemandesRecues.LotsRemise(F(("per1", "2031-01-31")), new Dictionary<int, int> { [1] = 1 }));
        Assert.Null(ActionsDemandesRecues.LotsRemise(F(("lot1", new string('x', 41)), ("per1", "2031-01-31")), new Dictionary<int, int> { [1] = 1 }));
        Assert.Null(ActionsDemandesRecues.LotsRemise(F(), new Dictionary<int, int> { [1] = 0 }));
        Assert.Null(ActionsDemandesRecues.PrixRemise(F(("prix1", "")), new Dictionary<int, int> { [1] = 1 }));
        foreach (var faux in new[] { "0", "-3", "1,005", "1000000", "abc", "1e3" })
            Assert.Null(ActionsDemandesRecues.Prix(faux));
        Assert.Equal(0.01m, ActionsDemandesRecues.Prix("0,01"));
        Assert.Equal(999_999.99m, ActionsDemandesRecues.Prix("999 999,99"));
    }

    [Fact]
    public void Chaque_statut_de_la_remise_a_son_message()
    {
        foreach (var s in new[] { "refuse", "inconnue", "service", "expiree", "fige", "relation", "lots", "prix" })
        {
            Assert.Equal("demande_recue_" + s, ActionsDemandesRecues.Cle(s));
            Assert.Contains($"'{s}'", Sql);
        }
        Assert.NotNull(Messages.Reussite("demande_recue_remise"));
        Assert.True(Messages.Erreurs.ContainsKey("echange_inconnu"));
    }

    [Fact]
    public void Montants_soldes_et_lignes_du_registre()
    {
        static string N(string s) => s.Replace(' ', ' ').Replace(' ', ' ');
        Assert.Equal("1 250,50 DA", N(ActionsEchangesLegere.Montant(1250.5m)));
        Assert.Equal("—", ActionsEchangesLegere.Montant(null));
        Assert.Equal("Pharmacie A vous doit 351,00 DA", N(ActionsEchangesLegere.Solde(351m, "Pharmacie A")));
        Assert.Equal("Vous devez 12,00 DA à Pharmacie A", N(ActionsEchangesLegere.Solde(-12m, "Pharmacie A")));
        Assert.Equal("Soldé", ActionsEchangesLegere.Solde(0m, "Pharmacie A"));
        var l = Assert.Single(ActionsEchangesLegere.Lignes("[{\"rang\": 1, \"produit\": \"DOLIPRANE\", \"num_enregistrement\": null, \"lot\": \"A\", \"peremption\": \"2031-01-31\", \"quantite\": 2, \"prix\": 150.5}]"));
        Assert.Equal(("DOLIPRANE", null, "A", "31/01/2031", 2, 150.5m, 301m), (l.Produit, l.NumEnregistrement, l.Lot, l.Peremption, l.Quantite, l.Prix, l.Montant));
        Assert.Empty(ActionsEchangesLegere.Lignes("pas du json"));
        Assert.Equal(new DateOnly(2026, 12, 1), ActionsEchangesLegere.Jour("2026-12-01"));
        Assert.Null(ActionsEchangesLegere.Jour("01/12/2026"));
        Assert.Contains("CHECK (sens IN ('donne', 'recu'))", Sql);
        Assert.Equal(["donne", "recu", "reglement"], ActionsEchangesLegere.Sens.Select(s => s.Cle));
    }

    [Fact]
    public void Registre_en_lecture_seule_pagine_filtre_cote_base_wilaya_avec_son_nom_aucun_style()
    {
        Assert.DoesNotContain("<form method=\"post\"", Registre);
        Assert.DoesNotContain("<form method=\"post\"", Imprimable);
        Assert.Equal(2, Regex.Matches(Registre, "<PaginationEcran ").Count);
        Assert.Contains("Depot.TitulaireLegereBalanceAsync(jeton, Id, Du, Au, PageCourante, Taille", Registre);
        Assert.Contains("Depot.TitulaireLegereEchangesAsync(jeton, Id, ConfrereChoisi, Sens, Du, Au, PageCourante, Taille", Registre);
        foreach (var s in new[] { Registre, Imprimable })
        {
            Assert.Contains("$\"{code} · {nom}\"", s);
            Assert.DoesNotContain("style=", s);
        }
        Assert.Contains("data-imprimer", Imprimable);
        Assert.Contains(".page-decharge .ne-pas-imprimer, .fil-ariane, .nav-laterale { display: none !important; }", Source("wwwroot", "css", "app.css"));
    }

    [Fact]
    public void Le_registre_ne_montre_ni_patient_ni_employe_et_l_editeur_n_y_a_pas_acces()
    {
        Assert.DoesNotContain("employe", Regex.Match(Sql, @"CREATE TABLE IF NOT EXISTS echange_legere \(.*?\);", RegexOptions.Singleline).Value);
        Assert.DoesNotContain("patient", Regex.Match(Sql, @"CREATE TABLE IF NOT EXISTS echange_legere \(.*?\);", RegexOptions.Singleline).Value);
        Assert.DoesNotContain("cloud_ecran_editeur", Sql);
    }
}
