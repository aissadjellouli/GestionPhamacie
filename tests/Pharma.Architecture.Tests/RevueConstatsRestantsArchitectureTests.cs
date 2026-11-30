namespace Pharma.Architecture.Tests;

/// <summary>Correctifs de la revue de code (2026-11-30), constats restants : contrôles sur les sources.</summary>
public class RevueConstatsRestantsArchitectureTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", .. chemin]));

    /// <summary>Revue n° 98 : les fournisseurs de journal par défaut (journal Application de Windows) sont retirés avant le journal fichier.</summary>
    [Fact]
    public void Revue98_seul_le_journal_fichier_masque_reste_dans_l_api()
    {
        var program = Lire("Pharma.Api", "Program.cs");
        var retrait = program.IndexOf("builder.Logging.ClearProviders();", StringComparison.Ordinal);
        var fichier = program.IndexOf("ILoggerProvider>(_ => new Pharma.Shared.Journalisation.JournalFichierProvider(", StringComparison.Ordinal);
        Assert.True(retrait >= 0 && fichier > retrait, "ClearProviders doit précéder le journal fichier");
        Assert.DoesNotContain("AddEventLog", program);
    }

    /// <summary>Revue n° 109 : les quatre refus de sécurité signalés sont en ProblemDetails, plus en ErreurDto maison.</summary>
    [Theory]
    [InlineData("SuperAdminSecurite.cs", "Réservé au super admin : connectez-vous")]
    [InlineData("PermissionFilter.cs", "ne donne accès qu’à la restauration")]
    [InlineData("PreuvePosteMiddleware.cs", "Cette connexion a été ouverte sur un autre poste")]
    [InlineData("ReseauSecurise.cs", "Trop de tentatives de connexion ou de codes")]
    public void Revue109_refus_de_securite_en_problem_details(string fichier, string message)
    {
        var texte = Lire("Pharma.Api", "Securite", fichier);
        var i = texte.IndexOf(message, StringComparison.Ordinal);
        Assert.True(i > 0, $"message introuvable dans {fichier}");
        var avant = texte[Math.Max(0, i - 200)..i];
        Assert.Contains("Results.Problem(", avant);
        Assert.DoesNotContain("ErreurDto(", avant);
    }

    /// <summary>Revue n° 111 : l'outil de l'éditeur est asynchrone de bout en bout (plus de GetAwaiter().GetResult()).</summary>
    [Fact]
    public void Revue111_outil_editeur_sans_attente_bloquante()
    {
        var programme = Lire("Pharma.Editeur", "Program.cs");
        Assert.Contains("public static async Task<int> Main(", programme);
        Assert.DoesNotContain(".GetAwaiter().GetResult()", programme);
        Assert.DoesNotContain(".Wait(", programme);
    }

    /// <summary>Revue n° 114 : un démarrage autorisé n'écrit plus la livraison sur la console ; les messages passent par ILogger après Build.</summary>
    [Fact]
    public void Revue114_messages_de_livraison_par_le_journal_de_l_hote()
    {
        var controle = Lire("Pharma.Api", "Securite", "ControleLivraisonDemarrage.cs");
        Assert.DoesNotContain("Console.WriteLine(", controle);
        var program = Lire("Pharma.Api", "Program.cs");
        Assert.Contains("foreach (var m in messagesLivraison) app.Logger.Log(m.Niveau, m.Modele, m.Valeurs);", program);
    }

    /// <summary>Revue n° 83 : enregistrer une rubrique (ou annoncer une date) recharge en gardant les modifications des autres rubriques.</summary>
    [Fact]
    public void Revue83_saisons_rechargees_sans_perdre_les_autres_rubriques()
    {
        var page = Lire("Pharma.Desktop", "Composants", "Pages", "AdminSaisons.razor");
        Assert.Equal(3, page.Split("await RechargerEnGardantAsync();").Length - 1);
        // ChargerAsync direct : au premier affichage et dans RechargerEnGardantAsync seulement
        Assert.Equal(2, page.Split("await ChargerAsync();").Length - 1);
    }

    /// <summary>Revue n° 81 : à la fermeture de session, la réception en cours est gardée en mémoire (jamais envoyée avec un jeton refusé).</summary>
    [Fact]
    public void Revue81_reception_gardee_a_la_fermeture_de_session()
    {
        var onglet = Lire("Pharma.Desktop", "Composants", "Achats", "OngletReceptions.razor");
        var i = onglet.IndexOf("private void MettreDeCoteADeconnexion()", StringComparison.Ordinal);
        var corps = onglet[i..onglet.IndexOf("private async Task SignalerAuSuivantAsync", i, StringComparison.Ordinal)];
        Assert.True(corps.IndexOf("Session.JetonRefuse", StringComparison.Ordinal) < corps.IndexOf("Api.MettreReceptionEnAttenteAsync", StringComparison.Ordinal));
        Assert.Contains("ReceptionGardee.Garder(demande, envoi);", corps);
        Assert.DoesNotContain("        ViderSaisie();", corps);   // vidée sur le fil de l'interface (InvokeAsync)
        Assert.Contains("await RendreReceptionGardeeAsync()", onglet);
        Assert.Contains("FermerPourRepli(string motif) => Fermer(motif, jetonRefuse: true);", Lire("Pharma.Desktop", "Services", "ApiClient.cs"));
    }}
