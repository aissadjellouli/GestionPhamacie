namespace Pharma.Architecture.Tests;

/// <summary>
/// Lot A « petits Chifa » (go du titulaire du 2026-12-01) : câblage des écrans. Vignettes à coller en grand dans la colonne de paiement
/// (vente CNAS ou CASNOS, nombre calculé par le serveur) et sur les deux tickets ; « Saisie dans Chifa par » à la caisse (envoyée avec
/// l'encaissement, journalisée) ; pastilles « +75 ans » (rouge) et « MC » à côté du patient de la vente et dans sa fiche.
/// </summary>
public class PetitsChifaCaisseTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([RacineDepot(), "src", .. chemin]));

    [Fact]
    public void Caisse_vignettes_en_grand_dans_la_colonne_de_paiement_pour_une_vente_Chifa()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        var paiement = caisse[caisse.IndexOf("<!-- Paiement : totaux", StringComparison.Ordinal)..];   // maquette A (2026-12-01) : colonne Paiement à droite
        Assert.Contains("@if (OrganismeChifa && apercu is { Vignettes: > 0 } apv)", paiement);
        Assert.Contains("data-champ=\"vignettes_vente\"", paiement);
        Assert.Contains("<span class=\"vignettes-nombre\">@apv.Vignettes</span>", paiement);
        Assert.Contains("a.Vignettes,", Lire("Pharma.Api", "Endpoints", "CaisseEndpoints.cs"));
    }

    [Fact]
    public void Tickets_imprime_et_PDF_portent_les_vignettes()
    {
        // Libellé traduit selon la langue du ticket (2026-12-13) : clé « vignettes » = « Vignettes à coller » en français
        Assert.Contains("if (t.Vignettes > 0) P($\"{L(\"vignettes\")} : {t.Vignettes}\");", Lire("Pharma.Desktop", "Services", "ImprimanteTickets.cs"));
        Assert.Contains("if (t.Vignettes > 0) Paire(totaux, L(\"vignettes\")", Lire("Pharma.Infrastructure", "Impression", "DocumentsPdf.cs"));
        Assert.Contains("[\"vignettes\"] = (\"Vignettes à coller\",", Lire("Pharma.Shared", "LibellesTicket.cs"));
        Assert.Contains("t.FaeChifa, t.MajorationLibelle, t.Vignettes, t.Qr is", Lire("Pharma.Api", "Endpoints", "CaisseEndpoints.cs"));
    }

    [Fact]
    public void Caisse_saisie_dans_Chifa_par_envoyee_avec_l_encaissement_et_libellee_au_journal()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("data-champ=\"saisie_chifa_par\"", caisse);
        Assert.Contains("@bind=\"saisieChifaParId\"", caisse);
        Assert.Contains("SaisieChifaParId: SaisieChifaVisible ? saisieChifaParId : null, RepriseAttenteId: repriseAttenteId);", caisse);
        Assert.Contains("private bool SaisieChifaVisible => volet is not null || (FactureeChifaEnvoyee && !FactureChifaEnAttente);", caisse);
        Assert.Contains("saisieChifaParId = null;", caisse[caisse.IndexOf("private void ViderPanier()", StringComparison.Ordinal)..]);
        Assert.Contains("d.Majoration10, d.SaisieChifaParId, d.FinDroit);", Lire("Pharma.Api", "Endpoints", "CaisseEndpoints.cs"));
        var libelles = Lire("Pharma.Desktop", "Services", "Libelles.cs");
        Assert.Contains("\"vente_chifa_saisie_par\" => \"Vente Chifa saisie dans Chifa par un autre employé\"", libelles);
        Assert.Contains("\"vente_chifa_saisie_par\" => $\"Ticket {T(\"ticket\")} · saisie dans Chifa par {T(\"saisi_par\")}\"", libelles);
        Assert.Contains("chifa_saisi_par = COALESCE($6, chifa_saisi_par)", Lire("Pharma.Infrastructure", "Caisse", "VentesEcritureSql.cs"));
    }

    [Fact]
    public void Pastilles_plus_de_75_ans_et_MC_a_la_vente_et_dans_la_fiche()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("@if (patient.PlusDe75Ans) { <span class=\"pastille urgent pastille-patient\" data-champ=\"pastille_75_ans\"", caisse);
        Assert.Contains("@if (patient.Chronique) { <span class=\"pastille pastille-mc pastille-patient\" data-champ=\"pastille_mc\"", caisse);   // violet de la maquette
        var fiche = Lire("Pharma.Desktop", "Composants", "Mise", "FenetreContact.razor");
        Assert.Contains("<span class=\"pastille urgent\" data-champ=\"pastille_75_ans\"", fiche);
        Assert.Contains("<span class=\"pastille pastille-mc\" data-champ=\"pastille_mc\"", fiche);
        Assert.Contains("i.Genre is \"pastille_urgent\" or \"pastille_info\"", fiche);
        Assert.Contains("PlusDe75Ans: p.PlusDe75Ans, Chronique: p.Chronique", Lire("Pharma.Api", "Endpoints", "PatientsEndpoints.cs"));
        Assert.Contains("p.date_naissance, p.est_chronique", Lire("Pharma.Infrastructure", "Patients", "PatientsSql.cs"));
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
