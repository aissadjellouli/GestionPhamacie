using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Lot « loi 25-11 », second volet (script central 139) : motif des journaux du central affiché dans les écrans, lectures tracées par la
/// base (E9) et avertissement sur l'hébergeur du serveur d'e-mail (C5).
/// </summary>
public class CarnetOperationsCentralTests
{
    private static string Lire(params string[] morceaux) => File.ReadAllText(Path.Combine([Depot.Racine(), .. morceaux]));

    [Theory]
    [InlineData(null, HebergementCourriel.Etat.NonRenseigne)]
    [InlineData("  ", HebergementCourriel.Etat.NonRenseigne)]
    [InlineData("smtp.gmail.com", HebergementCourriel.Etat.HorsAlgerieConnu)]
    [InlineData("SMTP.Office365.com.", HebergementCourriel.Etat.HorsAlgerieConnu)]
    [InlineData("email-smtp.eu-west-1.amazonaws.com", HebergementCourriel.Etat.HorsAlgerieConnu)]
    [InlineData("mail.exemple.dz", HebergementCourriel.Etat.DomaineAlgerien)]
    [InlineData("smtp.exemple.com", HebergementCourriel.Etat.NonConnu)]
    [InlineData("faux-gmail.com", HebergementCourriel.Etat.NonConnu)]   // seul le domaine exact ou ses sous-domaines comptent
    [InlineData("gmail.com.dz", HebergementCourriel.Etat.DomaineAlgerien)]
    public void Hebergeur_du_serveur_d_email_classe_sans_supposer(string? serveur, HebergementCourriel.Etat attendu) =>
        Assert.Equal(attendu, HebergementCourriel.Evaluer(serveur));

    [Fact]
    public void Avertissement_hors_d_Algerie_jamais_bloquant_et_absent_sans_serveur()
    {
        Assert.Null(HebergementCourriel.Avertissement(null));
        Assert.Contains("hors d'Algérie", HebergementCourriel.Avertissement("smtp.gmail.com"));
        Assert.Contains("registre des traitements", HebergementCourriel.Avertissement("smtp.gmail.com"));
        Assert.Contains("non connu pour être en Algérie", HebergementCourriel.Avertissement("smtp.exemple.com"));
        Assert.Contains("vérifiez", HebergementCourriel.Avertissement("mail.exemple.dz"));
        var page = Lire("src", "Pharma.Cloud.Web", "Composants", "Pages", "EnvoiCodes.razor");
        Assert.Contains("HebergementCourriel.Avertissement(Texte(\"smtp_serveur\"))", page);
        Assert.Contains("class=\"avertissement avertissement-hebergeur\"", page);
        // Aucun blocage : l'action d'enregistrement ne lit pas l'hébergeur
        Assert.DoesNotContain("HebergementCourriel", Lire("src", "Pharma.Cloud.Web", "Points", "ActionsEnvoiCodes.cs"));
        Assert.DoesNotContain("style=", page);
    }

    [Fact]
    public void Ecrans_du_journal_lisent_le_motif_et_le_texte_saisi_seulement_dans_son_propre_journal()
    {
        var depot = Lire("src", "Pharma.Cloud.Web", "Donnees", "DepotEcrans.cs");
        Assert.Contains("SELECT * FROM cloud_ecran_mon_journal_motif(", depot);
        Assert.Contains("SELECT * FROM cloud_ecran_titulaire_journal_motif(", depot);
        Assert.Equal("cloud_ecran_journal_securite_motif", Rubriques.Trouver("journal").Fonction);
        var script = Lire("database", "migration", "cloud", "139_carnet_operations_central_motif_lectures.sql");
        Assert.Contains("officine text, motif_operation text, motif_saisi text)", script);   // Mon journal
        Assert.Contains("resultat text, objet text, motif_operation text)", script);          // journal de l'officine : sans le texte saisi
        Assert.Contains("detail text, motif_operation text)", script);                        // journal de sécurité : sans texte libre
    }

    [Fact]
    public void Lectures_tracees_fonction_par_fonction_sans_texte_tape()
    {
        var script = Lire("database", "migration", "cloud", "139_carnet_operations_central_motif_lectures.sql");
        string[] tracees =
        [
            "cloud_ecran_legere_liste", "cloud_ecran_legere_fiche", "cloud_ecran_legere_demande_liste", "cloud_ecran_legere_passage_liste",
            "cloud_ecran_titulaire_legere_confreres", "cloud_ecran_titulaire_legere_relations", "cloud_ecran_titulaire_legere_echanges",
            "cloud_ecran_titulaire_legere_echange", "cloud_ecran_titulaire_legere_balance", "cloud_ecran_titulaire_legere_demandes",
            "cloud_ecran_titulaire_legere_demandes_envoyees", "cloud_ecran_titulaire_reseau_membres", "cloud_ecran_titulaire_reseau_plaintes",
            "cloud_ecran_titulaire_reseau_signalements", "cloud_ecran_editeur_reseau_dossiers", "cloud_ecran_editeur_reseau_fautes",
            "cloud_ecran_patient_signalements", "cloud_ecran_patient_recours", "cloud_ecran_patient_sanctions",
            "cloud_ecran_mon_journal_motif", "cloud_ecran_titulaire_journal_motif", "cloud_ecran_journal_securite_motif",
        ];
        foreach (var f in tracees)
        {
            var debut = script.IndexOf($"CREATE OR REPLACE FUNCTION {f}(", StringComparison.Ordinal);
            Assert.True(debut >= 0, f);
            var fin = script.IndexOf("END $$;", debut, StringComparison.Ordinal);
            var corps = script[debut..fin];
            Assert.Contains("PERFORM cloud_ecran_journaliser_lecture(", corps);
            // L'objet de la trace : numéro de page ou identifiant, jamais un paramètre de recherche (p_texte, p_recherche)
            var trace = corps[corps.IndexOf("PERFORM cloud_ecran_journaliser_lecture(", StringComparison.Ordinal)..];
            Assert.DoesNotContain("p_texte", trace);
            Assert.DoesNotContain("p_recherche", trace);
            Assert.DoesNotContain("LANGUAGE plpgsql STABLE", corps);   // la lecture écrit la trace
        }
    }
}
