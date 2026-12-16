namespace Pharma.Architecture.Tests;

/// <summary>
/// Passerelle CHIFA-Officine, lot P1 (2026-12-01) : liste CHIFA de la vente (code CNAS, nom CNAS, quantité, durée) à la caisse, sur le ticket
/// imprimé et dans le ticket PDF. Câblage des écrans ; calcul au serveur ; aucun code-barres (lot P2).
/// </summary>
public class ListeChifaCaisseTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", .. chemin]));

    [Fact]
    public void Caisse_bloc_Liste_CHIFA_calcule_par_le_serveur_et_fenetre_dans_l_ordre_demande()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("data-champ=\"liste_chifa\"", caisse);
        Assert.Contains("Api.ListerVenteChifaAsync(new ListeChifaRequete(envoi, DureeEnvoyee, choixTraitements.Count == 0 ? null : choixTraitements.Values.ToList()))", caisse);
        var tete = caisse[caisse.IndexOf("<thead><tr><th scope=\"col\">Code CNAS</th>", StringComparison.Ordinal)..];
        Assert.True(tete.IndexOf("Nom CNAS", StringComparison.Ordinal) < tete.IndexOf("Quantité", StringComparison.Ordinal));
        Assert.True(tete.IndexOf("Quantité", StringComparison.Ordinal) < tete.IndexOf("Durée", StringComparison.Ordinal));
        Assert.Contains("LigneListeChifaDto.TexteSansCode", caisse);
        Assert.Contains("api/chifa/liste-vente", Lire("Pharma.Desktop", "Services", "ApiClient.cs"));
        Assert.Contains("\"/chifa/liste-vente\"", Lire("Pharma.Api", "Endpoints", "ChifaEndpoints.cs"));
    }

    [Fact]
    public void Tickets_imprime_et_PDF_portent_la_liste_CHIFA_sans_code_barres()
    {
        var imprime = Lire("Pharma.Desktop", "Services", "ImprimanteTickets.cs");
        Assert.Contains("t.ListeChifa is { Count: > 0 } listeChifa", imprime);
        Assert.Contains("P(l.Designation, gras: true);", imprime);
        var pdf = Lire("Pharma.Infrastructure", "Impression", "DocumentsPdf.cs");
        Assert.Contains("t.ListeChifa is { Count: > 0 } listeChifa", pdf);
        Assert.Contains("ListeChifaVente.QuantiteDuree(l)", pdf);
        Assert.DoesNotContain("AddBarcode", pdf, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("t.ListeChifa?.Select(ConversionsDto.Dto)", Lire("Pharma.Api", "Endpoints", "CaisseEndpoints.cs"));
        // Lot 2 du connecteur Chifa (script 261) : posologie imprimée sous la quantité, sur le ticket et le PDF
        Assert.Contains("if (l.TextePosologie is { } posologie) P($\"  {posologie}\");", Lire("Pharma.Desktop", "Services", "ImprimanteTickets.cs"));
        Assert.Contains("ListeChifaVente.TextePosologie(l) is { } posologie", Lire("Pharma.Infrastructure", "Impression", "DocumentsPdf.cs"));
    }
}
