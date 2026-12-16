namespace Pharma.Architecture.Tests;

/// <summary>
/// Écran de vente réorganisé (2026-11-28, docs/regles-metier.md) : ordonnance repliable (repli automatique une fois tout traité),
/// bandeau « produit redevenu disponible » sur une ligne et masquable, pastille sur « En attente », ligne de panier compacte et
/// hauteur minimale du panier.
/// </summary>
public class CaisseOrdonnanceRepliableTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([RacineDepot(), "src", .. chemin]));
    private static string Caisse() => Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
    private static string Css() => Lire("Pharma.Desktop", "wwwroot", "css", "app.css");

    [Fact]
    public void Ordonnance_depliee_tant_qu_il_reste_a_traiter_puis_repliee_sauf_choix_du_caissier()
    {
        var caisse = Caisse();
        Assert.Contains("internal static bool OrdonnanceDeplieeAuto(bool? choix, int reconnus, int aTraiter) => choix ?? (reconnus == 0 || aTraiter > 0);", caisse);
        Assert.Contains("ordonnanceDeplieeChoisie = !OrdonnanceDepliee", caisse);
        // Nouvelle ordonnance : retour au repli automatique
        var lecture = caisse[caisse.IndexOf("image = nouvelle;", StringComparison.Ordinal)..];
        Assert.Contains("ordonnanceDeplieeChoisie = null;", lecture[..lecture.IndexOf("Api.EnvoyerScanOrdonnanceAsync", StringComparison.Ordinal)]);
        // Repliée : les lignes à traiter ne sont pas affichées
        Assert.Contains("@if (OrdonnanceDepliee && OrdonnanceATraiter > 0)", caisse);
        Assert.Contains("\"ordonnance-depliee\" : \"ordonnance-repliee\"", caisse);
    }

    [Fact]
    public void Bandeau_disponibilite_sur_une_ligne_masquable_jusqu_au_changement_de_contenu()
    {
        var caisse = Caisse();
        Assert.Contains("TexteDisponibilite(ad) != bandeauDispoMasque", caisse);
        Assert.Contains("@onclick=\"() => bandeauDispoMasque = TexteDisponibilite(ad)\"", caisse);
        Assert.Contains("class=\"info-bandeau compact bandeau-dispo\"", caisse);
        // Pastille sur « En attente », visible même bandeau masqué
        var bouton = caisse[caisse.IndexOf("class=\"btn bouton-attentes\"", StringComparison.Ordinal)..];
        Assert.Contains("pastille-dispo", bouton[..bouton.IndexOf("</button>", StringComparison.Ordinal)]);
        var css = Css();
        Assert.Contains(".bandeau-dispo-texte { flex: 1 1 auto; min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }", css);
    }

    [Fact]
    public void Panier_compact_avec_hauteur_minimale()
    {
        // Maquette A (2026-12-01) : panier en tableau (en-tête Produit / Lot · péremption / Qté / Prix / Montant), seules ses lignes défilent
        var caisse = Caisse();
        Assert.Contains("<div class=\"panier panier-a\" role=\"table\" aria-label=\"Panier\">", caisse);
        Assert.Contains("<div class=\"panier-lignes\" data-champ=\"lignes\">", caisse);
        Assert.Contains("<span role=\"columnheader\">Produit</span><span role=\"columnheader\">Lot · péremption</span>", caisse);
        var css = Css();
        Assert.Contains(".panier-a .panier-lignes { flex: 1 1 auto; min-height: 0; overflow-y: auto; overflow-x: hidden; }", css);
        Assert.Contains(".caisse-a .caisse-panier > .panier-a { flex: 1 1 auto; min-height: 0; }", css);
        // Produit, lot, quantité, prix et montant toujours sur la rangée du produit ; avertissements en dessous
        Assert.Contains(".panier-ligne:not(.rupture) { display: grid; grid-template-columns: minmax(0, 1fr) auto auto;", css);
        Assert.Contains(".panier-ligne:not(.rupture) > :not(.panier-produit):not(.quantite):not(.montant):not(.panier-lot):not(.panier-prix) { grid-column: 1 / -1; order: 1; }", css);
    }

    [Fact]
    public void Vue_agrandie_au_dessus_de_l_entete_et_de_la_barre_d_etat()
    {
        // Sans cette règle, la colonne de la vue reste au niveau 1 : barre de zoom et « Retour à la caisse » sous l'en-tête (niveau 20)
        Assert.Contains(".page.avec-menu > .contenu-rubrique.lecture-ouverte { z-index: 41; }", Css());
        Assert.Contains("<div class=\"contenu-rubrique @(imageAgrandie && image is not null ? \"lecture-ouverte\" : null)\">", Caisse());
        Assert.Contains("data-lecture=\"fermer\" @onclick=\"() => imageAgrandie = false\">← Retour à la caisse (Échap)</button>", Caisse());
    }

    [Fact]
    public void Vue_agrandie_page_entiere_par_defaut_largeur_et_zoom_de_25_a_400()
    {
        var caisse = Caisse();
        Assert.Contains("internal static double ZoomSuivant(double actuel, double pas) => Math.Clamp(actuel + pas, 0.25, 4);", caisse);
        Assert.Contains("(rotation, zoom, affichageLecture) = (0, 1, AffichagePage);", caisse);
        Assert.Contains("private string affichageLecture = AffichagePage;", caisse);
        foreach (var nom in new[] { "moins", "plus", "page", "fermer" })
            Assert.Contains($"data-lecture=\"{nom}\"", caisse);
        // « Page entière » : l'image tient dans la zone ; plus de container-type ni d'unités cqw / cqh (essai d'isolement, 2026-11-29)
        Assert.Contains("AffichagePage => \"width: 100%; height: 100%; object-fit: contain\"", caisse);
        Assert.DoesNotContain("container-type", Css());
        Assert.DoesNotContain("cqw;", caisse);
        Assert.DoesNotContain("cqh;", caisse);
    }

    [Fact]
    public void Echap_et_zoom_clavier_molette_geres_par_le_poste_ou_que_soit_le_curseur()
    {
        var js = Lire("Pharma.Desktop", "wwwroot", "js", "poste.js");
        var bloc = js[js.IndexOf("// Vue agrandie de l'ordonnance (Caisse, 2026-11-28)", StringComparison.Ordinal)..];
        Assert.Contains("if (e.key === 'Escape') b = bouton('fermer');", bloc);
        Assert.Contains("document.addEventListener('wheel'", bloc);
        Assert.Contains("{ passive: false }", bloc);
        // Le curseur n'est plus placé dans la recherche de la caisse, derrière la vue agrandie
        Assert.Contains("if (document.querySelector('.lecture-ordonnance')) return;", js);
    }

    [Fact]
    public void Lot_ecarte_signale_sur_la_ligne_du_produit_sans_bandeau_rouge()
    {
        var caisse = Caisse();
        Assert.DoesNotContain(": vente bloquée\"", caisse);
        Assert.DoesNotContain("Expliquer(reponse)", caisse);
        Assert.DoesNotContain("private Bandeau? bandeau;", caisse);
        // Une seule fois par produit (première ligne avec lot), texte court et détail en info-bulle
        Assert.Contains("@if (l.Ecartes.Count > 0 && lignes.First(x => x.ProduitId == l.ProduitId && x.Lot is not null) == l)", caisse);
        Assert.Contains("<span class=\"lot-ecarte\" role=\"status\" title=\"@TexteLotsEcartes(l.Ecartes, true)\">⊘ @TexteLotsEcartes(l.Ecartes, false)</span>", caisse);
        Assert.Contains("écarté : à retirer du stock\"", caisse);
        Assert.Contains(".panier-produit > .lot-ecarte { color: var(--urgent);", Css());
    }

    [Fact]
    public void Bandeaux_de_la_vente_encaissee_fermables_et_retires_apres_10_secondes_ou_a_la_saisie()
    {
        var caisse = Caisse();
        Assert.Contains("internal static readonly TimeSpan DureeBandeauxVente = TimeSpan.FromSeconds(10);", caisse);
        Assert.Contains("aria-label=\"Fermer le message de la vente\" @onclick=\"FermerBandeauxVente\"", caisse);
        Assert.Contains("aria-label=\"Fermer le message du ticket\" @onclick=\"() => messageTicket = null\"", caisse);
        // Saisie ou scan du produit suivant
        var saisie = caisse[caisse.IndexOf("private async Task RechercherApresSaisieAsync()", StringComparison.Ordinal)..];
        Assert.Contains("if (texte.Length > 0) RetirerBandeauxVenteSeuls();", saisie[..saisie.IndexOf("await Task.Delay(DelaiSaisie);", StringComparison.Ordinal)]);
        // Rendu à donner : le bandeau de la vente ne part qu'avec son ✕ (ni minuterie ni saisie)
        Assert.Contains("internal static bool BandeauVenteGardeJusquAuClic(VenteEncaisseeDto? vente) => vente is { Mode: \"especes\", Rendu: > 0 };", caisse);
        Assert.Contains("if (!BandeauVenteGardeJusquAuClic(venteFaite)) (venteFaite, venteRenvoyee) = (null, false);", caisse);
        // Minuterie lancée à l'encaissement, relancée après un ticket imprimé ; erreur d'impression gardée
        var fin = caisse[caisse.IndexOf("private async Task TerminerEncaissementAsync", StringComparison.Ordinal)..];
        var apresVente = fin[fin.IndexOf("venteFaite = derniereVente = vente;", StringComparison.Ordinal)..];
        Assert.Contains("ProgrammerFermetureBandeauxVente();", apresVente[..apresVente.IndexOf("Afficheur.Paiement", StringComparison.Ordinal)]);
        Assert.Contains("if (ticketImprime) ProgrammerFermetureBandeauxVente();", caisse);
        Assert.Contains("if (ticketImprime) messageTicket = null;   // erreur d'impression gardée", caisse);
        // La minuterie passe par la même règle
        var minuterie = caisse[caisse.IndexOf("private void ProgrammerFermetureBandeauxVente()", StringComparison.Ordinal)..];
        Assert.Contains("RetirerBandeauxVenteSeuls();", minuterie[..minuterie.IndexOf("TaskScheduler.Default", StringComparison.Ordinal)]);
    }

    [Fact]
    public void Ticket_de_la_derniere_vente_imprimable_apres_le_retrait_du_bandeau()
    {
        var caisse = Caisse();
        Assert.Contains("venteFaite = derniereVente = vente;", caisse);
        Assert.Contains("@if (venteFaite is null && derniereVente is { } dv)", caisse);
        Assert.Contains("@onclick=\"() => ImprimerTicketAsync(dv)\"", caisse);
        Assert.Contains("private async Task ImprimerTicketAsync() => await ImprimerTicketAsync(venteFaite);", caisse);
        // Vente annulée ou retour : plus proposée
        Assert.Contains("if (derniereVente is not null && derniereVente.Numero == annulationNumero) derniereVente = null;", caisse);
    }

    [Fact]
    public void Vente_au_produit_du_redevenu_disponible_en_tete_de_la_liste_en_attente()
    {
        var caisse = Caisse();
        // Bandeau : « Voir la vente » (liste des ventes de tous les postes)
        Assert.Contains("@if (VentesSignalees(attentes, ad) is { Count: > 0 } signalees)", caisse);
        // Rapprochement par produit dû (une vente reprise puis remise en attente change d'identifiant), et par identifiant
        Assert.Contains("dus.Where(d => produitsDispo.Contains(d.ProduitId))", caisse);
        Assert.Contains("x.PanierId == v.Id", caisse);
        // Alerte relue avec la liste « En attente »
        var charger = caisse[caisse.IndexOf("private async Task ChargerAttentesAsync()", StringComparison.Ordinal)..];
        Assert.Contains("await Api.AlertesDisponibiliteAsync() is (var a, null)) alertesDispo = a;", charger[..charger.IndexOf("\n    }", StringComparison.Ordinal)]);
        // Liste de tous les postes (2026-11-29) : plus de « autre poste » sans lien ; poste d'origine nommé, « Reprendre ici », pas d'abandon
        Assert.DoesNotContain("(en attente sur un autre poste)", caisse);
        Assert.Contains("@(v.AutrePoste ? $\" · sur {v.Poste}\" : \"\")", caisse);
        Assert.Contains("@(v.AutrePoste ? \"Reprendre ici\" : \"Reprendre\")", caisse);
        // Annulation (×) sur toutes les ventes, de n'importe quel poste, avec confirmation (2026-11-29)
        Assert.DoesNotContain("@if (!v.AutrePoste)", caisse);
        Assert.Contains("title=\"Annuler cette vente\" @onclick=\"() => aAbandonner = v.Id\">×</button>", caisse);
        Assert.Contains(">Oui, annuler</button>", caisse);
        // Liste : ventes signalées en tête et mises en avant, produit nommé
        Assert.Contains("@{ var dusDispo = VentesSignalees(attentes, alertesDispo); }", caisse);
        Assert.Contains("@foreach (var v in OrdreAttentes(attentes, dusDispo.Keys))", caisse);
        Assert.Contains("<div class=\"vente-attente @(dusDispo.ContainsKey(v.Id) || v.Demande?.Servie == true ? \"signalee\" : null) @(v.EnCours ? \"en-cours\" : null)\">", caisse);
        // Vente en cours sur un autre poste (2026-11-29) : en bas, après les ventes signalées
        Assert.Contains("return attentes.OrderBy(v => v.EnCours).ThenByDescending(v => v.Demande?.Servie == true).ThenByDescending(v => s.Contains(v.Id));", caisse);
        // Pastille « ventes en attente » de la barre : ouvre la liste
        Assert.Contains("\"caisse?attentes=1\"", Lire("Pharma.Desktop", "Services", "PastillesBarre.cs"));
        Assert.Contains("if (Attentes == 1) (attentesOuvertes, nettoyerAdresseAttentes) = (true, true);", caisse);
        Assert.Contains("Nav.NavigateTo(\"caisse\", replace: true);", caisse);
        Assert.Contains(".liste-attentes .vente-attente.signalee {", Css());
        // Liste relue à chaque ouverture et toutes les 30 secondes (ventes mises en attente ou reprises sur un autre poste)
        Assert.Contains("@onclick=\"BasculerAttentesAsync\"", caisse);
        Assert.Contains("@onclick=\"OuvrirAttentesAsync\"", caisse);
        Assert.Contains("public static readonly TimeSpan IntervalleAttentes = TimeSpan.FromSeconds(30);", caisse);
        Assert.Contains("_ = ActualiserAttentesAsync();", caisse);
        // Vente déjà reprise ailleurs : le message reste affiché après le rechargement de la liste
        Assert.Contains("if (e is not null) { await ChargerAttentesAsync(); erreurAttente = e; return; }", caisse);
        Assert.DoesNotContain("erreurAttente = e; await ChargerAttentesAsync();", caisse);
    }

    [Fact]
    public void Vente_reprise_reservee_encaissee_ou_annulee_supprimee_sinon_remise_sur_la_meme_vente()
    {
        // Script 176 (décisions du titulaire du 2026-11-29)
        var caisse = Caisse();
        Assert.Contains("repriseAttenteId = v.Id;", caisse);
        Assert.Contains("RepriseDe: repriseAttenteId, CleIdempotence: cleAttente);", caisse);   // remise en attente : même vente (clé du panier : revue n° 17)
        Assert.Contains("RepriseDe: v.Id));", caisse);                                  // contenu illisible : même vente, rien de perdu
        Assert.Contains("RepriseAttenteId: repriseAttenteId,\n        Cheque: ChequeEnvoye(modePaiement));", caisse.Replace("\r\n", "\n"));                // encaissée : supprimée par le serveur dans la transaction de la vente (revue)
        Assert.Contains("await TerminerRepriseAsync(id, annulee: true);", caisse);      // annulée (dernier produit) : supprimée, journalisée
        Assert.Contains("_ = ProlongerRepriseAsync();", caisse);
        Assert.Contains("public static readonly TimeSpan IntervalleProlongationReprise = TimeSpan.FromMinutes(5);", caisse);
        // Dernier produit d'une vente reprise : confirmation d'abord (bouton retirer et quantité à zéro)
        Assert.Contains("if (!confirme && DemanderConfirmationAnnulation(l, null)) return;", caisse);
        Assert.Contains("if (!confirme && DemanderConfirmationAnnulation(l, delta)) return;", caisse);
        Assert.Contains("Voulez-vous annuler cette vente ?", caisse);
        Assert.Contains("Oui, annuler la vente", caisse);
        Assert.Contains("Non, garder le produit", caisse);
        // Journal des actions : libellé lisible de l'annulation
        var libelles = Lire("Pharma.Desktop", "Services", "Libelles.cs");
        Assert.Contains("\"vente_attente_annulee\" => \"Vente en attente annulée\"", libelles);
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
