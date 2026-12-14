using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Pharma.Cloud.Api.Depart;
using Pharma.Cloud.Api.Nomenclature;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Lot « export » (scripts centraux 132 et 133) : rappel mensuel de la nomenclature nationale à l'éditeur (envoi par l'API du central, sans
/// compte SMTP rien n'est lu), purge quotidienne des pages vues du stock du groupe (appelée par l'entretien), et texte de l'engagement de
/// confidentialité de l'intervenant : le gabarit du script 132 reprend EXACTEMENT les mots de docs/engagement-confidentialite-intervenant.md.
/// </summary>
public class RappelNomenclatureEtEngagementTests
{
    private sealed class FauxDepot(RappelNomenclatureAEnvoyer reponse) : IDepotRappelNomenclature
    {
        public int Lectures;
        public readonly List<bool> Notes = [];
        public Task<RappelNomenclatureAEnvoyer> AEnvoyerAsync(CancellationToken ct) { Lectures++; return Task.FromResult(reponse); }
        public Task NoterAsync(bool envoye, CancellationToken ct) { Notes.Add(envoye); return Task.CompletedTask; }
    }

    private sealed class FauxCourriel(Func<string, bool>? echoue = null) : IEnvoiCourriel
    {
        public readonly List<(string Adresse, string Objet, string Texte, NatureCourriel Nature)> Envoyes = [];
        public Task EnvoyerAsync(string adresse, string objet, string texte, CancellationToken ct) => EnvoyerAsync(adresse, objet, texte, NatureCourriel.Autre, ct);
        public Task EnvoyerAsync(string adresse, string objet, string texte, NatureCourriel nature, CancellationToken ct)
        {
            if (echoue?.Invoke(adresse) == true) throw new IOException("serveur muet");
            Envoyes.Add((adresse, objet, texte, nature));
            return Task.CompletedTask;
        }
    }

    private static readonly DateOnly Decembre = new(2026, 12, 1);
    private static RappelNomenclatureAEnvoyer AEnvoyer(params string[] adresses) => new(true, Decembre, adresses);

    private static string Racine()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "PharmaOfficine.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("racine du dépôt introuvable");
    }

    // ------------------------------------------------------------------ rappel de la nomenclature

    [Fact]
    public async Task Sans_compte_SMTP_rien_n_est_lu_ni_envoye()
    {
        var depot = new FauxDepot(AEnvoyer("editeur@exemple.invalid"));
        var rappel = new RappelNomenclature(depot, () => null, null, NullLogger.Instance);
        Assert.False(await rappel.PasserAsync(CancellationToken.None));
        Assert.Equal(0, depot.Lectures);
        Assert.Empty(depot.Notes);
    }

    [Fact]
    public async Task Rien_a_envoyer_rien_ne_part_et_rien_n_est_note()
    {
        var courriel = new FauxCourriel();
        var depot = new FauxDepot(new RappelNomenclatureAEnvoyer(false, Decembre, []));
        Assert.False(await new RappelNomenclature(depot, () => courriel, null, NullLogger.Instance).PasserAsync(CancellationToken.None));
        Assert.Empty(courriel.Envoyes);
        Assert.Empty(depot.Notes);
        // À envoyer mais aucune adresse d'éditeur : rien non plus
        Assert.False(await new RappelNomenclature(new FauxDepot(AEnvoyer()), () => courriel, null, NullLogger.Instance).PasserAsync(CancellationToken.None));
        Assert.Empty(courriel.Envoyes);
    }

    [Fact]
    public async Task Le_courriel_part_vers_chaque_editeur_et_l_envoi_est_note()
    {
        var courriel = new FauxCourriel();
        var depot = new FauxDepot(AEnvoyer("a@exemple.invalid", "b@exemple.invalid"));
        Assert.True(await new RappelNomenclature(depot, () => courriel, "https://portail.exemple.invalid/", NullLogger.Instance).PasserAsync(CancellationToken.None));
        Assert.Equal(["a@exemple.invalid", "b@exemple.invalid"], courriel.Envoyes.Select(e => e.Adresse));
        Assert.All(courriel.Envoyes, e =>
        {
            Assert.Equal(RappelNomenclature.Objet, e.Objet);
            Assert.Equal(NatureCourriel.Alerte, e.Nature);
            Assert.Contains("décembre 2026", e.Texte);
            Assert.Contains("--importer-nomenclature", e.Texte);
            Assert.Contains("https://portail.exemple.invalid/officines", e.Texte);
            Assert.DoesNotContain("@", e.Texte);
        });
        Assert.Equal([true], depot.Notes);
    }

    [Fact]
    public async Task Un_envoi_en_echec_est_note_non_envoye_pour_un_nouvel_essai()
    {
        var courriel = new FauxCourriel(a => true);
        var depot = new FauxDepot(AEnvoyer("a@exemple.invalid"));
        Assert.False(await new RappelNomenclature(depot, () => courriel, null, NullLogger.Instance).PasserAsync(CancellationToken.None));
        Assert.Equal([false], depot.Notes);
        // Un seul éditeur joint suffit pour fermer le rappel du mois
        var partiel = new FauxCourriel(a => a.StartsWith("a@", StringComparison.Ordinal));
        var depot2 = new FauxDepot(AEnvoyer("a@exemple.invalid", "b@exemple.invalid"));
        Assert.True(await new RappelNomenclature(depot2, () => partiel, null, NullLogger.Instance).PasserAsync(CancellationToken.None));
        Assert.Equal([true], depot2.Notes);
    }

    [Fact]
    public void Le_texte_sans_adresse_de_portail_ne_donne_que_la_marche_a_suivre()
    {
        var texte = RappelNomenclature.Texte(Decembre, null);
        Assert.DoesNotContain("Portail :", texte);
        Assert.Contains("Nomenclature décembre 2026", texte);
        Assert.Equal("décembre 2026", RappelNomenclature.Mois(Decembre));
    }

    [Fact]
    public void Le_service_est_enregistre_et_le_rappel_est_horaire()
    {
        Assert.Equal(TimeSpan.FromHours(1), RappelNomenclature.Intervalle);
        Assert.Contains("ServiceRappelNomenclature", File.ReadAllText(Path.Combine(Racine(), "src", "Pharma.Cloud.Api", "Program.cs")));
    }

    // ------------------------------------------------------------------ purge quotidienne des pages vues

    [Fact]
    public void L_entretien_quotidien_du_central_purge_les_pages_vues_du_stock_du_groupe()
    {
        var source = File.ReadAllText(Path.Combine(Racine(), "src", "Pharma.Cloud.Api", "Reseau", "EntretienJournalReseau.cs"));
        Assert.Contains("SELECT cloud_reseau_groupe_stock_vue_purger()", source);
        var boucle = source.IndexOf("protected override async Task ExecuteAsync", StringComparison.Ordinal);
        Assert.True(boucle > 0 && source.IndexOf("await PurgerPagesVuesStockAsync(db, journal, stoppingToken);", boucle, StringComparison.Ordinal) > boucle,
            "la purge est appelée dans la boucle de 24 heures");
        var script = File.ReadAllText(Path.Combine(Racine(), "database", "migration", "cloud", "133_purge_pages_vues_stock_groupe_et_rappel_nomenclature.sql"));
        Assert.Contains("interval '92 days'", script);
    }

    // ------------------------------------------------------------------ texte de l'engagement

    private static string Mots(string texte) => Regex.Replace(texte.Replace("**", ""), @"\s+", " ").Trim();

    [Fact]
    public void Le_gabarit_du_script_132_reprend_les_mots_du_document_valide()
    {
        var doc = File.ReadAllText(Path.Combine(Racine(), "docs", "engagement-confidentialite-intervenant.md")).Replace("\r\n", "\n");
        var lignes = doc.Split('\n').ToList();
        var debut = lignes.IndexOf("---");
        var fin = lignes.IndexOf("---", debut + 1);
        Assert.True(debut >= 0 && fin > debut, "le document garde ses deux lignes ---");
        var attendu = Mots(string.Join('\n', lignes.Skip(debut + 1).Take(fin - debut - 1).Where(l => !l.StartsWith('☐'))));

        var script = File.ReadAllText(Path.Combine(Racine(), "database", "migration", "cloud", "132_engagement_confidentialite_intervenant.sql")).Replace("\r\n", "\n");
        var m = Regex.Match(script, @"\$texte\$(.*?)\$texte\$", RegexOptions.Singleline);
        Assert.True(m.Success, "gabarit de la version 1 dans le script 132");
        Assert.Equal(attendu, Mots(m.Groups[1].Value));
        Assert.DoesNotContain("Points à faire valider", m.Groups[1].Value);
    }

    [Fact]
    public void Le_script_132_porte_les_quatre_champs_du_gabarit_et_la_garde_d_empreinte()
    {
        var script = File.ReadAllText(Path.Combine(Racine(), "database", "migration", "cloud", "132_engagement_confidentialite_intervenant.sql"));
        foreach (var champ in new[] { "[nom et prénom]", "[société]", "le [date et heure]", "[n°]" })
            Assert.Contains(champ, script);
        Assert.Contains("'texte_change'", script);
        Assert.Contains("encode(sha256(convert_to(", script);
    }
}
