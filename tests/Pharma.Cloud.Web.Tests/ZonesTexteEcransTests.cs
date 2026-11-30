using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pharma.Cloud.Web.Composants.Partages;
using Pharma.Cloud.Web.Points;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// « Zones de saisie » (décision du titulaire du 2026-11-30) : les textes libres du central sont des zones de 4 lignes (ZoneTexte) qui
/// grandissent jusqu'à 8 lignes, avec un compteur « 123 / 500 » en attention dès 90 % ; mêmes limites qu'avant ; un seul paragraphe
/// (Entrée n'insère rien, le serveur web remet les retours à la ligne en espaces avant la base) ; saisie gardée après un refus.
/// </summary>
public class ZonesTexteEcransTests
{
    private static string Fichier(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), .. chemin]));
    private static string Composant(string chemin) => Fichier("src", "Pharma.Cloud.Web", "Composants", chemin + ".razor");

    // ------------------------------------------------------------------ pages : zones de texte, mêmes limites, saisie gardée

    [Theory]
    [InlineData("Pages/EntraideVotes", "texte-vote", "texte", null, 300, false, "Saisie.Texte(\"vote-proposer\", \"texte\")")]
    [InlineData("Pages/EntraideVotes", "texte-plainte", "texte", null, 500, false, "Saisie.Texte(\"plainte-porter\", \"texte\")")]
    [InlineData("Pages/EntraideVotes", "faits-faute", "faits", 10, 500, true, "Saisie.Texte(\"faute-grave\", \"faits\")")]
    [InlineData("Pages/EntraideVotes", "reponse", "valeur", null, 1000, true, "Saisie.Texte(\"vote-repondre\", \"valeur\")")]
    [InlineData("Pages/DossiersReseau", "texte", "texte", 5, 300, true, "Saisie.Texte(\"dossier-decision\", \"texte\")")]
    [InlineData("Pages/FautesReseau", "texte-faute", "texte", 5, 300, true, "Saisie.Texte(\"faute-decision\", \"texte\")")]
    [InlineData("Pages/ReferenceReferentiels", "source", "source", 5, 300, true, "Saisie.Texte(\"reference-publier\", \"source\")")]
    [InlineData("Pages/Comptes", "motif", "motif", 5, 300, true, "MotifPrerempli")]
    [InlineData("Pages/Gardes", "motif", "motif", null, 300, true, "Saisie.Texte(\"gardes-import-rejeter\", \"motif\")")]
    [InlineData("Partages/FormulaireAction", "motif", "motif", 5, 300, true, null)]
    public void Texte_libre_est_une_zone_de_texte_avec_les_memes_limites_et_sa_saisie_gardee(string chemin, string id, string nom, int? min, int max,
        bool requis, string? valeur)
    {
        var source = Composant(chemin);
        var attendu = $"<ZoneTexte Id=\"{id}\" Nom=\"{nom}\"" + (min is null ? "" : $" Min=\"{min}\"") + $" Max=\"{max}\"" + (requis ? " Requis=\"true\"" : "")
            + (valeur is null ? " />" : $" Valeur=\"@{valeur}\" />");
        Assert.Contains(attendu, source);
        Assert.DoesNotContain($"<input id=\"{id}\"", source);   // plus de champ d'une ligne pour ce texte
        Assert.Contains($"<label for=\"{id}\"", source);          // le libellé désigne toujours la zone
    }

    [Fact]
    public void Aucun_texte_libre_de_200_caracteres_ou_plus_ne_reste_dans_un_champ_d_une_ligne()
    {
        // Champs d'une ligne gardés : adresses, identifiants, noms (pharmacie, organisme, zone, libellé) et ressaisies de confirmation
        var uneLigne = new HashSet<string>(StringComparer.Ordinal)
            { "email", "serveur", "identifiant", "expediteur", "mot_de_passe", "adresse_essai", "pharmacie", "organisme", "zone", "libelle", "confirmation" };
        var dossier = Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants");
        var restants = new List<string>();
        foreach (var f in Directory.GetFiles(dossier, "*.razor", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), "<input [^>]*>"))
            {
                var max = Regex.Match(m.Value, "maxlength=\"(\\d+)\"");
                var nom = Regex.Match(m.Value, "name=\"([^\"]+)\"").Groups[1].Value;
                if (max.Success && int.Parse(max.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= 200 && !uneLigne.Contains(nom))
                    restants.Add($"{Path.GetFileName(f)} : {nom}");
            }
        Assert.True(restants.Count == 0, "Textes libres encore sur une ligne :\n" + string.Join('\n', restants));
    }

    // ------------------------------------------------------------------ composant ZoneTexte

    private static async Task<string> Rendre(Dictionary<string, object?> parametres)
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var rendu = new HtmlRenderer(services, NullLoggerFactory.Instance);
        return await rendu.Dispatcher.InvokeAsync(async () =>
            System.Net.WebUtility.HtmlDecode((await rendu.RenderComponentAsync<ZoneTexte>(ParameterView.FromDictionary(parametres))).ToHtmlString()));
    }

    [Fact]
    public async Task Zone_de_4_lignes_avec_limites_texte_garde_et_compteur_sous_la_zone()
    {
        var html = await Rendre(new() { ["Id"] = "faits-faute", ["Nom"] = "faits", ["Min"] = 10, ["Max"] = 500, ["Requis"] = true, ["Valeur"] = "Faits constatés" });

        var zone = Regex.Match(html, "<textarea [^>]*>").Value;
        Assert.Contains("id=\"faits-faute\"", zone);
        Assert.Contains("name=\"faits\"", zone);
        Assert.Contains("class=\"zone-texte\"", zone);
        Assert.Contains("rows=\"4\"", zone);
        Assert.Contains("minlength=\"10\"", zone);
        Assert.Contains("maxlength=\"500\"", zone);
        Assert.Matches(@"\srequired(\s|=|>)", zone);
        Assert.Contains("data-zone-texte", zone);
        Assert.Contains("aria-describedby=\"faits-faute-compteur\"", zone);
        // Texte gardé après un refus : remis dans la zone
        Assert.Contains(">Faits constatés</textarea>", html);
        // Compteur sous la zone, masqué sans script (ecrans.js l'affiche et le tient à jour), classes de la charte
        var compteur = Regex.Match(html, "<span id=\"faits-faute-compteur\"[^>]*>[^<]*</span>").Value;
        Assert.Contains("class=\"detail compteur-saisie\"", compteur);
        Assert.Contains("data-compteur-de=\"faits-faute\"", compteur);
        Assert.Contains(" hidden", compteur);
        Assert.Contains(">15 / 500</span>", compteur);
        Assert.True(html.IndexOf("</textarea>", StringComparison.Ordinal) < html.IndexOf("faits-faute-compteur\" class", StringComparison.Ordinal));
        Assert.DoesNotContain("style=", html);
    }

    [Fact]
    public async Task Zone_facultative_sans_minimum_ni_required_et_vide()
    {
        var html = await Rendre(new() { ["Id"] = "texte-plainte", ["Nom"] = "texte", ["Max"] = 500 });

        var zone = Regex.Match(html, "<textarea [^>]*>").Value;
        Assert.DoesNotContain("minlength", zone);
        Assert.DoesNotContain("required", zone);
        Assert.Contains("maxlength=\"500\"", zone);
        Assert.Contains("></textarea>", html);
        Assert.Contains(">0 / 500</span>", html);
    }

    // ------------------------------------------------------------------ un seul paragraphe : serveur web, script, base

    [Theory]
    [InlineData("Ligne 1\r\nLigne 2", "Ligne 1 Ligne 2")]
    [InlineData("Ligne 1\nLigne 2\rLigne 3", "Ligne 1 Ligne 2 Ligne 3")]
    [InlineData("  Faits\r\n\r\n", "Faits")]
    [InlineData("Sans retour", "Sans retour")]
    [InlineData("", "")]
    public void Retours_a_la_ligne_remplaces_chacun_par_une_espace(string saisi, string attendu) => Assert.Equal(attendu, TexteSaisi.UnParagraphe(saisi));

    [Fact]
    public void Retour_a_la_ligne_compte_un_caractere_comme_dans_le_navigateur()
    {
        // Le navigateur compte un retour à la ligne pour 1 caractère (maxlength) mais l'envoie en CR LF : la longueur envoyée à la base
        // redevient celle que le compteur affichait
        var saisi = new string('a', 299) + "\r\n";
        Assert.Equal(299, TexteSaisi.UnParagraphe(saisi)!.Length);
        Assert.Equal(300, TexteSaisi.UnParagraphe(new string('a', 150) + "\r\n" + new string('b', 149))!.Length);
        Assert.Null(TexteSaisi.UnParagraphe(null));
    }

    [Fact]
    public void Chaque_texte_libre_passe_sur_une_ligne_avant_la_base()
    {
        var ecrans = Fichier("src", "Pharma.Cloud.Web", "Points", "ActionsEcrans.cs");
        foreach (var appel in new[]
                 {
                     "categorie, TexteSaisi.UnParagraphe(texte),",                                 // raison d'une proposition de vote
                     "officine, v, TexteSaisi.UnParagraphe(valeur),",                              // réponse du membre visé
                     "faits, TexteSaisi.UnParagraphe(formulaire[\"texte\"].ToString()),",           // précisions de la plainte
                     "motif, TexteSaisi.UnParagraphe(faits),",                                     // faits de la faute grave
                     "faute, decision, TexteSaisi.UnParagraphe(texte),",                           // décision sur une faute grave
                     "dossier, decision, TexteSaisi.UnParagraphe(texte),",                         // décision sur un dossier
                 })
            Assert.Contains(appel, ecrans);
        // Motif des actions sensibles (FormulaireAction) : créer une officine, nouveau code, révoquer certificat et serveur
        Assert.Equal(4, Regex.Matches(ecrans, @"ActionsCode\.Editeur, code\), TexteSaisi\.UnParagraphe\(motif\)").Count);
        Assert.Contains("compte, TexteSaisi.UnParagraphe(f[\"motif\"].ToString()),", Fichier("src", "Pharma.Cloud.Web", "Points", "ActionsEnvoiCodes.cs"));
        Assert.Contains("id, TexteSaisi.UnParagraphe(motif),", Fichier("src", "Pharma.Cloud.Web", "Points", "ActionsGardes.cs"));
        Assert.Contains("TexteSaisi.UnParagraphe(source),", Fichier("src", "Pharma.Cloud.Web", "Points", "ActionsReseauEditeur.cs"));
    }

    [Fact]
    public void Script_commun_entree_sans_saut_de_ligne_hauteur_et_compteur_et_style_de_la_charte()
    {
        var js = Fichier("src", "Pharma.Cloud.Web", "wwwroot", "js", "ecrans.js");
        Assert.Contains("textarea[data-zone-texte]", js);
        Assert.Contains("if (e.key === \"Enter\" && !e.isComposing && zoneTexte(e)) e.preventDefault();", js);
        Assert.Contains("z.value.replace(/\\r\\n|[\\r\\n]/g, \" \")", js);
        Assert.Contains("var ATTENTION = 0.9;", js);
        Assert.Contains("c.classList.toggle(\"texte-attention\"", js);
        Assert.Contains("c.textContent = n + \" / \"", js);
        // Zones préparées APRÈS la remise de la saisie gardée (compteur et hauteur du texte remis), avant l'ajustement des tableaux
        var demarrer = js[js.IndexOf("function demarrer()", StringComparison.Ordinal)..];
        Assert.True(demarrer.IndexOf("remettreSaisie();", StringComparison.Ordinal) < demarrer.IndexOf("zonesTexte();", StringComparison.Ordinal));
        Assert.True(demarrer.IndexOf("zonesTexte();", StringComparison.Ordinal) < demarrer.IndexOf("ajuster();", StringComparison.Ordinal));

        var css = Fichier("src", "Pharma.Cloud.Web", "wwwroot", "css", "app.css");
        Assert.Contains("textarea.zone-texte { width: 100%; box-sizing: border-box; line-height: 22px; min-height: 110px; max-height: 198px; overflow-y: auto; }", css);
        Assert.Matches(@"textarea \{[^}]*resize: vertical;", css);   // sans script : redimensionnable
        Assert.Contains(".detail.texte-attention", css);
    }

    /// <summary>
    /// Preuve sur la base (scripts réels passés dans une base jetable) : un texte tapé avec Entrée (envoyé en CR LF) n'est jamais refusé.
    /// Les expressions évaluées sont d'abord retrouvées telles quelles dans le code des fonctions installées (aucune dérive possible).
    /// </summary>
    [FactBaseCentrale]
    public async Task Texte_tape_avec_entree_n_est_pas_refuse_par_la_base_une_fois_sur_une_ligne()
    {
        using var b = BaseCentraleJetable.Creer();
        Assert.NotNull(b);
        const string AvecEntree = "Ligne 1\r\nLigne 2";
        const string Espaces = @"\s+", Cntrl = "[<>[:cntrl:]]";
        foreach (var (fonction, parametre, reduction, controle, refuseSansServeurWeb) in new[]
                 {
                     ("cloud_ecran_titulaire_reseau_repondre_vote", "p_texte", @"[ \t]+", @"[<>\u0001-\u0009\u000B-\u001F]", true),
                     ("cloud_ecran_titulaire_reseau_proposer_vote", "p_texte", Espaces, Cntrl, false),
                     ("cloud_ecran_titulaire_reseau_porter_plainte", "p_texte", Espaces, Cntrl, false),
                     ("cloud_ecran_titulaire_reseau_faute_grave", "p_faits", Espaces, Cntrl, false),
                     ("cloud_ecran_editeur_reseau_faute_decider", "p_texte", Espaces, Cntrl, false),
                     ("cloud_ecran_editeur_reseau_decider", "p_texte", Espaces, Cntrl, false),
                     ("cloud_ecran_garde_import_rejeter", "p_motif", Espaces, Cntrl, false),
                     ("cloud_ecran_reference_publier", "p_source", Espaces, Cntrl, false),
                 })
        {
            var code = (string)(await b!.ScalaireAsync("SELECT string_agg(prosrc, ' ') FROM pg_proc WHERE proname = $1", fonction))!;
            Assert.Contains($"btrim(regexp_replace(coalesce({parametre}, ''), '{reduction}', ' ', 'g'))", code);
            Assert.Contains($"~ '{controle}'", code);
            var sql = $"SELECT btrim(regexp_replace(coalesce($1, ''), '{reduction}', ' ', 'g')) ~ '{controle}'";
            Assert.Equal(refuseSansServeurWeb, (bool)(await b.ScalaireAsync(sql, AvecEntree))!);
            Assert.False((bool)(await b.ScalaireAsync(sql, TexteSaisi.UnParagraphe(AvecEntree)!))!, fonction);
        }
        // Motif d'une action sensible (cloud_ecran_motif, fonction réelle) : 300 caractères au compteur dont un retour à la ligne
        var motif = new string('m', 150) + "\r\n" + new string('n', 149);
        Assert.Equal(DBNull.Value, await b!.ScalaireAsync("SELECT cloud_ecran_motif($1)", motif));        // CR LF compté 2 : 301, refusé
        Assert.Equal(new string('m', 150) + " " + new string('n', 149), await b.ScalaireAsync("SELECT cloud_ecran_motif($1)", TexteSaisi.UnParagraphe(motif)!));
    }
}
