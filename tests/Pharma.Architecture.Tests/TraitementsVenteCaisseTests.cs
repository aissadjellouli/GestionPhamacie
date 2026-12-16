namespace Pharma.Architecture.Tests;

/// <summary>
/// Durée et posologie de toute vente avec ordonnance (demande du titulaire du 2026-12-16 : « si pas de patient Chifa on la renseigne aussi » ;
/// remplies par défaut, corrigées d'après l'ordonnance, contrôle du nombre de boîtes, avertissement au vendeur) : câblage de la caisse,
/// rappel à l'encaissement, posologie sur le ticket ; calcul au serveur.
/// </summary>
public class TraitementsVenteCaisseTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", .. chemin])).Replace("\r\n", "\n");

    [Fact]
    public void Caisse_fenetre_duree_et_posologie_pour_toute_vente_avec_ordonnance()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("private bool TraitementsVisible => AvecOrdonnance && traitementsVente is { Count: > 0 };", caisse);
        Assert.Contains("private List<EntreeListeChifaDto> LignesTraitements() => AvecOrdonnance", caisse);
        Assert.Contains("data-champ=\"traitements_vente\"", caisse);
        Assert.Contains("@QuantiteTraitement(l.ProduitId, \"avertissement_traitement_ligne\")", caisse);   // 2026-12-16 : comparé au stock, tous lots
        // Mêmes cellules et mêmes choix que la liste CHIFA : une seule saisie pour les deux
        Assert.Equal(2, CompterOccurrences(caisse, "@CelluleDuree(l)"));
        Assert.Equal(2, CompterOccurrences(caisse, "@CellulePosologie(l)"));
        Assert.Contains("Api.TraitementsVenteAsync(new ListeChifaRequete(envoi, DureeEnvoyee, choixTraitements.Count == 0 ? null : choixTraitements.Values.ToList()))", caisse);
        // Recalculé avec le contrôle, après chaque calcul de la vente
        Assert.Contains("_ = ActualiserTraitementsAsync(++requeteTraitements, calcul, LignesTraitements());", caisse);
        Assert.Contains("if (AvecOrdonnance && traitementsVente is { Count: > 0 }) montrees.AddRange(traitementsVente);", caisse);
        Assert.Contains("api/caisse/traitements-vente", Lire("Pharma.Desktop", "Services", "ApiClient.cs"));
        Assert.Contains("\"/caisse/traitements-vente\"", Lire("Pharma.Api", "Endpoints", "ChifaEndpoints.cs"));
    }

    [Fact]
    public void Rappel_a_l_encaissement_jamais_bloquant()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        var encaisser = caisse[caisse.IndexOf("private async Task EncaisserAsync(string modePaiement)", StringComparison.Ordinal)..];
        var rappel = encaisser.IndexOf("try { rappel = await RappelTraitementsAsync(modePaiement); }", StringComparison.Ordinal);   // verrou posé avant (revue du 2026-12-16)
        Assert.True(rappel > 0);
        Assert.True(rappel < encaisser.IndexOf("var (vente, err) = await Api.EncaisserAsync(commande);", StringComparison.Ordinal));
        Assert.Contains("if (QuantitesAVerifier == 0 || rappelAccepte == SignatureRappel) return false;", caisse);
        Assert.Contains("data-champ=\"encaisser_quand_meme\"", caisse);
        Assert.Contains("rappelAccepte = SignatureRappel;", caisse);
    }

    [Fact]
    public void Encaissement_et_ticket_hors_Chifa()
    {
        var encaisser = Lire("Pharma.Application", "Caisse", "Encaisser.cs");
        Assert.Contains("Chifa.TraitementsVenteChifa.Preparer(commande.Traitements, venteChifa, commande.Ordonnance is not null,", encaisser);
        Assert.Contains("p.EstMedicament", encaisser);
        Assert.Contains("if (liste is null) t = t with { Lignes = await PosologiesAsync(t, venteId, ct) };", Lire("Pharma.Application", "Caisse", "Ticket.cs"));
        Assert.Contains("if (l.Posologie is { } posologie) P($\"  {posologie}\");", Lire("Pharma.Desktop", "Services", "ImprimanteTickets.cs"));
        Assert.Contains("if (l.Posologie is { } posologie)", Lire("Pharma.Infrastructure", "Impression", "DocumentsPdf.cs"));
        Assert.Contains("l.TauxTva, l.Posologie)).ToList(),", Lire("Pharma.Api", "Endpoints", "CaisseEndpoints.cs"));
        // Réglage rangé sous « Caisse et contrôle »
        var nav = Lire("Pharma.Desktop", "Composants", "Mise", "NavAdmin.razor");
        var caisse = nav.IndexOf("(\"Caisse et contrôle\"", StringComparison.Ordinal);
        var reglage = nav.IndexOf("new(\"Durées et posologies\", \"admin/traitements-chifa\"", StringComparison.Ordinal);
        Assert.True(caisse > 0 && reglage > caisse && reglage < nav.IndexOf("(\"Fiscal\"", StringComparison.Ordinal));
    }

    private static int CompterOccurrences(string texte, string motif)
    {
        var n = 0;
        for (var i = texte.IndexOf(motif, StringComparison.Ordinal); i >= 0; i = texte.IndexOf(motif, i + motif.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
