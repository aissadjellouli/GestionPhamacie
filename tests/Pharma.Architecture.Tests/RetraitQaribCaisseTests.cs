using System.Text.RegularExpressions;
using Pharma.Application.Patients.Qarib;
using Pharma.Shared;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Tracodex Qarib, lot E3 : retrait d'une réservation par son code à la caisse et accusé d'effacement. Le retrait passe par l'encaissement ordinaire (aucun
/// contrôle contourné), est protégé par le droit « patients.retirer », ne journalise ni ne garde jamais le code, écrit sa file de rattrapage dans la transaction
/// de la vente et ne bloque jamais une vente quand le central ne répond pas.
/// </summary>
public partial class RetraitQaribCaisseTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    private static string Caisse => Lire("src", "Pharma.Desktop", "Composants", "Pages", "Caisse.razor");

    // ---------------------------------------------------------------- Droits et routes

    [Fact]
    public void La_route_d_ouverture_du_retrait_exige_le_droit_patients_retirer()
    {
        var f = Lire("src", "Pharma.Api", "Endpoints", "PatientsQaribEndpoints.cs");
        var i = f.IndexOf("\"/retrait/ouvrir\"", StringComparison.Ordinal);
        Assert.True(i > 0);
        var suite = f[i..];
        var fin = suite.IndexOf(".ExigerPermission(", StringComparison.Ordinal);
        Assert.True(fin > 0);
        Assert.StartsWith(".ExigerPermission(Permissions.PatientsRetirer)", suite[fin..]);
        Assert.DoesNotContain("g.Map", suite[..fin].Replace("g.MapPost(\"/retrait/ouvrir\"", ""));   // la porte est bien celle de CETTE route
    }

    [Fact]
    public void L_encaissement_d_un_retrait_exige_le_droit_patients_retirer_et_ne_contourne_aucun_controle()
    {
        var e = Lire("src", "Pharma.Application", "Caisse", "Encaisser.cs");
        var i = e.IndexOf("commande.ReservationQarib is { } reservationQarib", StringComparison.Ordinal);
        Assert.True(i > 0);
        var bloc = e[i..e.IndexOf("var session = ", i, StringComparison.Ordinal)];
        Assert.Contains("Permissions.PatientsRetirer", bloc);
        Assert.Contains("ReservationIdValide", bloc);
        // La réservation n'ouvre aucune porte : aucune branche de ConstruireAsync, des alertes ni du registre ne lit ReservationQarib
        var lectures = Regex.Matches(e, @"commande\.ReservationQarib").Count;
        Assert.Equal(2, lectures);   // test du contrôle (droit, forme) et transmission à l'enregistrement : rien d'autre
    }

    [Fact]
    public void L_API_locale_n_expose_aucune_route_qui_consomme_une_reservation_sans_vente()
    {
        var f = Lire("src", "Pharma.Api", "Endpoints", "PatientsQaribEndpoints.cs");
        Assert.DoesNotContain("consommer", f, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ConsommerRetrait", f);
    }

    // ---------------------------------------------------------------- Le code n'est ni journalisé ni gardé

    [Fact]
    public void Le_code_de_retrait_ne_passe_ni_par_l_adresse_ni_par_le_journal_ni_par_les_traces()
    {
        var client = Lire("src", "Pharma.Api", "Synchronisation", "ClientServeurCentralHttp.Qarib.cs");
        Assert.Contains("Racine + \"/retrait/ouvrir\"", client);                     // route sans paramètre
        Assert.DoesNotMatch(@"retrait/ouvrir[^""]*\?", client);
        Assert.DoesNotMatch(@"Racine \+ \$?""[^""]*\{code", client);

        var cas = Lire("src", "Pharma.Application", "Patients", "Qarib", "RetraitQarib.cs");
        Assert.DoesNotMatch(@"\[""code""\]", cas);                                  // aucun détail de journal nommé « code »
        Assert.DoesNotMatch(@"\[""saisie""\]", cas);
        Assert.DoesNotMatch(@"logger\.Log|ILogger", cas);                           // le cas d'usage ne trace rien : il ne peut pas fuir le code

        var api = Lire("src", "Pharma.Api", "Endpoints", "PatientsQaribEndpoints.cs");
        var i = api.IndexOf("/retrait/ouvrir", StringComparison.Ordinal);
        var bloc = api[i..api.IndexOf(".ExigerPermission(", i, StringComparison.Ordinal)];
        Assert.DoesNotMatch(@"Log(Information|Warning|Error|Debug|Trace)", bloc);
        Assert.Contains("no-store", bloc);                                          // jamais de cache de la réponse

        // Taches : ni code, ni référence, ni prénom dans les traces du rattrapage
        var tache = Lire("src", "Pharma.Api", "Taches", "RattrapageRetraitsQarib.cs");
        Assert.DoesNotMatch(@"Log\w+\([^;]*(Reference|Code|Prenom|Reservation)", tache);
    }

    [Fact]
    public void La_file_locale_ne_garde_que_la_reservation_la_vente_et_l_employe()
    {
        var sql = Lire("src", "Pharma.Infrastructure", "Caisse", "VentesEcritureSql.cs");
        Assert.Contains("INSERT INTO patient_retrait_local (reservation_id, vente_id, utilisateur_id) VALUES ($1, $2, $3)", sql);
        var schema = Lire("database", "init", "officine", "01_schema.sql");
        var i = schema.IndexOf("CREATE TABLE public.patient_retrait_local", StringComparison.Ordinal);
        Assert.True(i > 0);
        var table = schema[i..schema.IndexOf(");", i, StringComparison.Ordinal)];
        Assert.DoesNotContain("code", table.Replace("reservation_id", ""), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("prenom", table, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- Transaction de la vente et rattrapage

    [Fact]
    public void La_ligne_de_rattrapage_est_ecrite_dans_la_transaction_de_la_vente_apres_son_identifiant()
    {
        var sql = Lire("src", "Pharma.Infrastructure", "Caisse", "VentesEcritureSql.cs");
        var vente = sql.IndexOf("RETURNING id", sql.IndexOf("INSERT INTO vente (numero", StringComparison.Ordinal), StringComparison.Ordinal);
        var retrait = sql.IndexOf("INSERT INTO patient_retrait_local", StringComparison.Ordinal);
        var commande = sql[retrait..][..260];
        Assert.True(vente > 0 && retrait > vente, "la ligne de file suit l'insertion de la vente");
        Assert.Contains("cx, tx)", commande);   // même connexion, même transaction que la vente
        Assert.Contains("uq_patient_retrait_local_reservation", Lire("database", "init", "officine", "01_schema.sql"));
        Assert.Contains("déjà été encaissée", sql);   // une réservation ne s'encaisse qu'une fois
    }

    [Fact]
    public void Le_central_n_est_jamais_une_condition_de_la_vente()
    {
        var f = Lire("src", "Pharma.Api", "Endpoints", "CaisseEndpoints.cs");
        var i = f.IndexOf("PrevenirCentralDuRetraitAsync(requete", StringComparison.Ordinal);
        Assert.True(i > 0);
        // Appelé APRÈS l'encaissement, jamais avant
        Assert.True(f.IndexOf("encaisser.ExecuterAsync(", StringComparison.Ordinal) < i);
        var methode = f[f.IndexOf("private static async Task PrevenirCentralDuRetraitAsync", StringComparison.Ordinal)..];
        methode = methode[..methode.IndexOf("private static CommandeVente VersCommande", StringComparison.Ordinal)];
        Assert.Contains("CancelAfter(TimeSpan.FromSeconds(5))", methode);
        Assert.Contains("catch (Exception e)", methode);   // toute panne est avalée (et tracée sans donnée)
        Assert.DoesNotContain("throw", methode);
    }

    [Fact]
    public void Le_rattrapage_automatique_est_enregistre_au_demarrage_et_la_file_est_enregistree_en_injection()
    {
        Assert.Contains("RattrapageRetraitsQaribTache", Lire("src", "Pharma.Api", "Program.cs"));
        Assert.Contains("RattraperRetraitsQarib", Lire("src", "Pharma.Application", "DependencyInjection.cs"));
        Assert.Contains("OuvrirRetraitQarib", Lire("src", "Pharma.Application", "DependencyInjection.cs"));
        Assert.Contains("IRetraitsQaribDepot, Patients.Qarib.RetraitsQaribSql", Lire("src", "Pharma.Infrastructure", "DependencyInjection.cs"));
    }

    // ---------------------------------------------------------------- Accusé d'effacement

    [Fact]
    public void Le_client_du_central_porte_les_accuses_d_effacement_et_la_releve_les_traite_en_premier()
    {
        var client = Lire("src", "Pharma.Api", "Synchronisation", "ClientServeurCentralHttp.Qarib.cs");
        Assert.Contains("/effacement", client);
        Assert.Contains("e.Type == \"effacement\"", client);
        var releve = Lire("src", "Pharma.Application", "Patients", "Qarib", "ReleveQarib.cs");
        Assert.True(releve.IndexOf("EffacerSurOrdreAsync(adresse, ct)", StringComparison.Ordinal) < releve.IndexOf("client.ReleverAsync(adresse, ct)", StringComparison.Ordinal),
            "les ordres d'effacement passent avant les nouvelles demandes");
    }

    [Fact]
    public void Chaque_effacement_local_d_une_photo_previent_le_central_sans_jamais_bloquer_le_pharmacien()
    {
        var j = Lire("src", "Pharma.Application", "Patients", "Qarib", "JugementQarib.cs");
        Assert.Equal(3, Regex.Matches(j, @"AccuserEffacementAsync\(sync, certificat, client, horloge, dossierId, ct\)").Count);   // refus psychotrope, refus ordinaire, signalement
        var m = j[j.IndexOf("internal static async Task AccuserEffacementAsync", StringComparison.Ordinal)..];
        Assert.Contains("catch (Exception e) when (CentralVitrine.Motif(e, ct) is not null)", m);
    }

    // ---------------------------------------------------------------- Poste (caisse)

    [Fact]
    public void La_caisse_n_essaie_un_code_de_retrait_qu_avec_le_droit_apres_la_recherche_de_produit()
    {
        var c = Caisse;
        var i = c.IndexOf("FormeCodeRetraitQarib.Normaliser(code)", StringComparison.Ordinal);
        Assert.True(i > 0);
        var ligne = c[c.LastIndexOf('\n', i)..c.IndexOf('\n', i)];
        Assert.Contains("Session.A(\"patients.retirer\")", ligne);
        Assert.Contains("trouves.Count == 0", ligne);   // un produit ou un code-barres connu l'emporte toujours
        Assert.True(c.IndexOf("RechercherAuComptoirAsync(code)", StringComparison.Ordinal) < i);
    }

    [Fact]
    public void Le_panier_porte_la_reservation_seulement_tant_qu_il_n_est_pas_vide_et_l_oublie_apres_la_vente()
    {
        var c = Caisse;
        Assert.Contains("ReservationQarib: ReservationQaribActive ? reservationQarib : null", c);
        Assert.Contains("lignes.Any(l => l.Quantite > 0)", c[c.IndexOf("private bool ReservationQaribActive", StringComparison.Ordinal)..][..200]);
        var vider = c[c.IndexOf("private void ViderPanier()", StringComparison.Ordinal)..][..400];
        Assert.Contains("OublierRetraitQarib()", vider);
        // Mise en attente ou panier rendu après une panne : la liaison suit
        Assert.Contains("ReservationQaribActive ? reservationQarib : null, ReservationQaribActive ? prenomRetraitQarib : null", c);
        Assert.Contains("(reservationQarib, prenomRetraitQarib, lignesRetraitQarib) = (p.ReservationQarib, p.PrenomRetraitQarib, [])", c);
    }

    [Fact]
    public void Le_retrait_charge_les_produits_par_la_voie_ordinaire_du_panier_sans_prix_impose()
    {
        var c = Caisse;
        var m = c[c.IndexOf("private async Task ChargerRetraitQaribAsync()", StringComparison.Ordinal)..];
        m = m[..m.IndexOf("private void DetacherRetraitQarib", StringComparison.Ordinal)];
        Assert.Contains("await AjouterAsync(l.ProduitId, l.Nom, 0m, l.Quantite, viderSaisie: false)", m);   // aucun prix Qarib : le prix est celui de la caisse   // lots FEFO, stock, alertes : tout le contrôle habituel
        Assert.DoesNotContain("Api.Encaisser", m);
        Assert.DoesNotContain("lignes.Add(", m);
    }

    [Fact]
    public void La_fenetre_de_retrait_ne_montre_ni_nom_ni_telephone_ni_code()
    {
        var f = Lire("src", "Pharma.Desktop", "Composants", "Caisse", "FenetreRetraitQarib.razor");
        Assert.Contains("Retrait.Prenom", f);
        foreach (var interdit in new[] { "Telephone", "Téléphone", "NomComplet", "Retrait.Code", ".Code" })
            Assert.DoesNotContain(interdit, f.Replace("Charger", ""));
        Assert.Contains("role=\"dialog\"", f);
        Assert.Contains("aria-modal=\"true\"", f);
    }

    // ---------------------------------------------------------------- Mêmes règles de forme au poste et au serveur

    [Theory]
    [InlineData("ABCD2345")]
    [InlineData("abcd-2345")]
    [InlineData(" ab cd 23 45 ")]
    [InlineData("0O1IL234")]
    [InlineData("12345678")]
    [InlineData("ABCDU234")]
    [InlineData("ABCD234")]
    [InlineData("ABCD23456")]
    [InlineData("DOLIPRANE")]
    [InlineData("QARIB-ACT: abcdefghijklmnopqrstuv")]
    [InlineData("")]
    [InlineData(null)]
    public void Le_poste_et_le_serveur_normalisent_le_code_de_la_meme_facon(string? saisie) =>
        Assert.Equal(RegleRetraitQarib.NormaliserCode(saisie), FormeCodeRetraitQarib.Normaliser(saisie));
}
