namespace Pharma.Architecture.Tests;

/// <summary>
/// Caisse, zone produit élargie (2026-12-14) : les boutons Prestation, Attente, Instance et « En attente (n) » montent sur la ligne du
/// libellé « Produit, code-barres ou QR du volet », à droite ; la zone produit (#scan) est seule sur sa ligne, pleine largeur du panier.
/// Raccourcis, rappels de touches, message de renvoi, pastilles et liste déroulante gardés ; aucun style en ligne.
/// </summary>
public class ZoneProduitLargeCaisseTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));
    private static string Caisse => Lire("src", "Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
    private static string Css => Lire("src", "Pharma.Desktop", "wwwroot", "css", "app.css");

    /// <summary>Balisage de la ligne du libellé : de « entete-scan » à la zone produit (#scan).</summary>
    private static string EnteteScan()
    {
        var c = Caisse;
        var debut = c.IndexOf("<div class=\"entete-scan\">", StringComparison.Ordinal);
        var fin = c.IndexOf("<input id=\"scan\"", StringComparison.Ordinal);
        Assert.True(debut > 0 && fin > debut, "La ligne du libellé (entete-scan) doit précéder la zone produit");
        return c[debut..fin];
    }

    [Fact]
    public void Les_quatre_boutons_sont_sur_la_ligne_du_libelle_avant_la_zone_produit()
    {
        var entete = EnteteScan();
        Assert.Contains("<label for=\"scan\">", entete);
        Assert.Contains("<div class=\"actions-attente\">", entete);
        Assert.True(entete.IndexOf("<label for=\"scan\">", StringComparison.Ordinal) < entete.IndexOf("<div class=\"actions-attente\">", StringComparison.Ordinal),
            "Les boutons sont à droite du libellé");
        foreach (var attendu in new[] { "data-champ=\"prestation\"", "@onclick=\"OuvrirPrestationsAsync\"", "@onclick=\"DemanderMotifAttenteAsync\"",
                     "data-champ=\"instance\"", "@onclick=\"OuvrirInstanceAsync\"", "class=\"btn bouton-attentes\"", "@onclick=\"BasculerAttentesAsync\"",
                     "class=\"liste-attentes\"", "class=\"fond-attentes\"" })
            Assert.Contains(attendu, entete);
        // Une seule ligne de boutons dans la caisse : plus rien entre la zone produit et la fin de la ligne du panier
        Assert.Equal(1, Caisse.Split("class=\"actions-attente\"").Length - 1);
    }

    [Fact]
    public void Rappels_de_touches_message_de_renvoi_et_pastilles_gardes()
    {
        var entete = EnteteScan();
        Assert.Contains("<IconeMenu Cle=\"caisse:produit\" Classe=\"icone-zone\" />Produit, code-barres ou QR du volet <span class=\"touche-caisse\">F7</span>", entete);
        Assert.Contains(">3 *</span>", entete);
        Assert.Contains(">+ −</span>", entete);
        Assert.Contains("data-champ=\"renvoi_produit\">@SaisieZonePatient.MessageRenvoi</span>", entete);
        Assert.Contains("× @QuantiteSaisie au prochain produit", entete);
        Assert.Contains("En attente (@NombreLibres(attentes))", entete);
        Assert.Contains("<span class=\"attentes-pastilles\">", entete);
        Assert.Contains("@adp.VentesEnAttente.Count dispo</span>", entete);
        Assert.Contains("data-zone=\"attentes-servies\"", entete);
        // Zone produit : curseur et saisie inchangés
        Assert.Contains("<input id=\"scan\" data-champ=\"volet_chifa\" class=\"grand\" type=\"search\" placeholder=\"Scanner ou rechercher : nom, DCI, code-barres, QR du volet Chifa\" autofocus",
            Caisse);
    }

    [Fact]
    public void Textes_courts_a_1366_avec_nom_complet_et_infobulle()
    {
        var entete = EnteteScan();
        Assert.Contains("aria-label=\"Prestation\"><span aria-hidden=\"true\">+</span><span class=\"texte-long\" aria-hidden=\"true\">Prestation</span><span class=\"texte-court\" aria-hidden=\"true\">Prest.</span>", entete);
        Assert.Contains("aria-label=\"Instance\"><span aria-hidden=\"true\">⧗</span><span class=\"texte-long\" aria-hidden=\"true\">Instance</span><span class=\"texte-court\" aria-hidden=\"true\">Inst.</span>", entete);
        Assert.Contains("title=\"Vendre une prestation sans stock (prise de tension, glycémie, injection…)\"", entete);
        Assert.Contains("title=\"Le patient prend ces médicaments de liste I ou II sans ordonnance, rien payé ; il revient avec l’ordonnance (bon remis)\"", entete);
        var css = Css;
        Assert.Contains(".entete-scan .actions-attente { flex: 0 0 auto; margin-left: auto; gap: 6px; align-items: center; }", css);
        Assert.Contains(".actions-attente > .btn { height: 44px; white-space: nowrap; }", css);
        Assert.Contains("@media (max-width: 1450px) {\n  .caisse-a .entete-scan .actions-attente > .btn { padding: 0 8px; font-size: 13px; }\n  .entete-scan .texte-long { display: none; }\n  .entete-scan .texte-court { display: inline; }\n}",
            css.Replace("\r\n", "\n"));
        // Le libellé peut passer sur deux lignes : plus de « nowrap » qui le faisait déborder
        Assert.DoesNotContain(".ligne-scan label[for=\"scan\"] { white-space: nowrap; }", css);
    }

    [Fact]
    public void Boutons_en_relief_comme_les_entrees_de_menu_sauf_desactives()
    {
        var css = Css;
        Assert.Contains(".entete-scan .actions-attente > .btn:not(:disabled) { background: var(--menu-entree); border: 1px solid var(--accent); box-shadow: 0 2px 0 var(--accent);", css);
        Assert.Contains(".entete-scan .actions-attente > .btn:not(:disabled):is(:hover, :focus-visible) { background: var(--accent-clair); }", css);
        Assert.Contains(".entete-scan .actions-attente > .btn:not(:disabled):active { transform: translateY(1px); box-shadow: 0 1px 0 var(--accent); }", css);
    }

    [Fact]
    public void Champ_produit_au_style_du_champ_patient_et_boutons_patient_au_style_des_boutons_produit()
    {
        var css = Css;
        // Champ de la zone patient (#caisse-patient, enfant direct de la ligne patient) : règle commune des champs, 44 px de haut, marges de 14 px
        Assert.Contains(".ligne-scan #scan { height: 44px; padding: 0 14px; }", css);
        // Boutons de la ligne patient : relief des boutons de la zone produit ; « médecin exigé » (rouge) et boutons principaux exclus
        Assert.Contains(".ligne-patient > :is(.etiquette-caisse:not(.exige), .btn:not(.btn-principal, .btn-danger, :disabled)) { background: var(--menu-entree);\n  border: 1px solid var(--accent); box-shadow: 0 2px 0 var(--accent); color: var(--accent-texte); }",
            css.Replace("\r\n", "\n"));
        Assert.Contains(".ligne-patient > :is(.etiquette-caisse:not(.exige), .btn:not(.btn-principal, .btn-danger, :disabled)):active { transform: translateY(1px); box-shadow: 0 1px 0 var(--accent); }", css);
    }

    [Fact]
    public void Une_seule_forme_carree_et_zone_produit_dans_le_bandeau_de_la_zone_patient()
    {
        var css = Css.Replace("\r\n", "\n");
        // Champs identiques, étiquettes et boutons : 44 px, coins de 8 px (charte) ; plus de pilule de 34 px ni de bouton de 36 px
        Assert.Contains(".ligne-patient #caisse-patient, .ligne-scan #scan { height: 44px; padding: 0 14px; font-size: 15px; border-radius: 8px; }", css);
        Assert.Contains(".ligne-patient > :is(.etiquette-caisse, .btn), .entete-scan .actions-attente > .btn { height: 44px; border-radius: 8px; }", css);
        Assert.Contains(".ligne-patient > .champ input { height: 44px; }", css);
        Assert.Contains(".entete-scan { display: flex; align-items: center; gap: 10px; min-height: 44px; }", css);
        // Bandeau de la zone patient appliqué à la zone produit (libellé, boutons, champ), pas au tableau du panier
        Assert.Contains(".caisse-a > .ligne-patient { border-left: 4px solid var(--accent-texte); background: var(--surface-2); margin-bottom: 8px; }", css);
        Assert.Contains(".caisse-a .ligne-scan { box-sizing: border-box; padding: 6px 14px; background: var(--surface-2); border: 1px solid var(--bordure);\n  border-left: 4px solid var(--accent-texte); border-radius: 12px; }", css);
        Assert.Contains("@media (max-height: 800px) { .caisse-a .ligne-scan { padding-top: 4px; padding-bottom: 4px; } }", css);
    }

    [Fact]
    public void Aucun_style_en_ligne_sur_la_ligne_du_libelle()
    {
        Assert.DoesNotContain("style=\"", EnteteScan().Split("class=\"liste-attentes\"")[0]);
    }
}
