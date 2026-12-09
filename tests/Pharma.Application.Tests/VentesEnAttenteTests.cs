using Pharma.Application.Caisse;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests;

internal sealed class AttenteEnMemoire : IVentesEnAttente
{
    /// <summary>Vente en attente factice ; ReprisePoste / Reservee : réservation de la reprise (script 176), Reservee = false : réservation passée.</summary>
    internal sealed class Panier
    {
        public long Id; public string Poste = ""; public string Contenu = ""; public string Libelle = ""; public string? ReprisePoste; public bool Reservee;
        public Guid? Cle;
    }
    public Guid? CleRecue { get; private set; }
    public List<Panier> Paniers { get; } = [];
    public Dictionary<long, MotifAttente?> Motifs { get; } = [];
    public int MaxRecu { get; private set; }
    public TimeSpan? DureeRecue { get; private set; }
    private static VenteEnAttente Vue(Panier p) => new(p.Id, p.Libelle, 1, 0, "E", DateTime.UtcNow, Poste: p.Poste,
        RepriseSur: p.Reservee ? p.ReprisePoste : null, RepriseDepuis: p.Reservee ? DateTime.UtcNow : null);
    public Task<IReadOnlyList<VenteEnAttente>> ListerAsync(string poste, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<VenteEnAttente>>(Paniers.Where(p => p.Poste == poste).Select(Vue).ToList());
    public Task<IReadOnlyList<VenteEnAttente>> ListerToutesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<VenteEnAttente>>(Paniers.Select(Vue).ToList());
    public Task<decimal?> LibererAsync(long id, string posteTenant, CancellationToken ct = default)
    {
        var p = Paniers.FirstOrDefault(x => x.Id == id && x.Reservee && x.ReprisePoste == posteTenant);
        if (p is null) return Task.FromResult<decimal?>(null);
        (p.ReprisePoste, p.Reservee) = (null, false);
        return Task.FromResult<decimal?>(1250m);
    }
    public Task<long> EnregistrerAsync(string poste, long u, string l, int n, decimal t, string c, MotifAttente? motif, CancellationToken ct = default,
        int maxParPoste = int.MaxValue, long? repriseDe = null, Guid? cle = null)
    {
        MaxRecu = maxParPoste;
        CleRecue = cle;
        // Script 201 : clé déjà enregistrée, la vente en attente existante est rendue (comme VentesEnAttenteSql)
        if (cle is not null && Paniers.FirstOrDefault(p => p.Cle == cle) is { } deja) return Task.FromResult(deja.Id);
        if (Paniers.Count(p => p.Poste == poste && p.Id != repriseDe) >= maxParPoste) throw new RegleMetierException(GererVentesEnAttente.MessageTropDAttente(maxParPoste));
        if (Paniers.FirstOrDefault(p => p.Id == repriseDe && p.ReprisePoste == poste) is { } remise)
        {
            (remise.Poste, remise.Contenu, remise.ReprisePoste, remise.Reservee) = (poste, c, null, false);
            if (motif is not null) Motifs[remise.Id] = motif;
            return Task.FromResult(remise.Id);
        }
        var id = Paniers.Count == 0 ? 1L : Paniers.Max(p => p.Id) + 1;
        Paniers.Add(new Panier { Id = id, Poste = poste, Contenu = c, Libelle = l, Cle = cle });
        Motifs[id] = motif;
        return Task.FromResult(id);
    }
    public Task<string?> ReprendreAsync(long id, string poste, TimeSpan duree, CancellationToken ct = default)
    {
        DureeRecue = duree;
        var p = Paniers.FirstOrDefault(x => x.Id == id && !x.Reservee);
        if (p is null) return Task.FromResult<string?>(null);
        (p.ReprisePoste, p.Reservee) = (poste, true);
        return Task.FromResult<string?>(p.Contenu);
    }
    public Task<bool> ProlongerAsync(long id, string poste, TimeSpan duree, CancellationToken ct = default)
    {
        var p = Paniers.FirstOrDefault(x => x.Id == id && x.ReprisePoste == poste);
        if (p is not null) p.Reservee = true;
        return Task.FromResult(p is not null);
    }
    public Task<decimal?> TerminerAsync(long id, string poste, CancellationToken ct = default) =>
        Task.FromResult(Paniers.RemoveAll(x => x.Id == id && x.ReprisePoste == poste) > 0 ? (decimal?)1250m : null);
    public Task<decimal?> SupprimerAsync(long id, string poste, CancellationToken ct = default) =>
        Task.FromResult(Paniers.RemoveAll(x => x.Id == id && !x.Reservee) > 0 ? (decimal?)1250m : null);
}

public class VentesEnAttenteTests
{
    [Fact]
    public async Task Nouvel_essai_avec_la_meme_cle_rend_la_vente_en_attente_deja_enregistree()
    {
        // Revue n° 17 (script 201) : réponse perdue puis « Réessayer » : une seule vente en attente
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var cle = Guid.NewGuid();
        var premier = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Mme B.", 2, 470, "{\"a\":1}", cle: cle);
        var second = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Mme B.", 2, 470, "{\"a\":1}", cle: cle);
        Assert.Equal(premier, second);
        Assert.Single(stock.Paniers);
        Assert.Equal(cle, stock.CleRecue);
        // Une autre clé (autre panier) crée bien une seconde vente en attente
        await gerer.MettreEnAttenteAsync("Caisse 1", 5, "M. C.", 1, 100, "{\"b\":2}", cle: Guid.NewGuid());
        Assert.Equal(2, stock.Paniers.Count);
    }

    [Fact]
    public async Task Cle_vide_refusee_et_nouvel_essai_de_la_vingtieme_rend_la_vente_au_lieu_d_un_refus()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.MettreEnAttenteAsync("Caisse 1", 5, "X", 1, 10, "{}", cle: Guid.Empty));
        for (var i = 0; i < GererVentesEnAttente.MaxParPoste - 1; i++) await gerer.MettreEnAttenteAsync("Caisse 1", 5, $"V{i}", 1, 10, "{}");
        var cle = Guid.NewGuid();
        var vingtieme = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "V20", 1, 10, "{}", cle: cle);
        Assert.Equal(vingtieme, await gerer.MettreEnAttenteAsync("Caisse 1", 5, "V20", 1, 10, "{}", cle: cle));
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.MettreEnAttenteAsync("Caisse 1", 5, "V21", 1, 10, "{}", cle: Guid.NewGuid()));
    }

    [Fact]
    public async Task Mise_en_attente_puis_reprise_une_seule_fois()
    {
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire());
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 2, 470, "{\"a\":1}");
        Assert.Equal("{\"a\":1}", await gerer.ReprendreAsync(id, "Caisse 1"));
        // Un collègue qui clique en même temps ne la récupère pas une seconde fois
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.ReprendreAsync(id, "Caisse 1"));
    }

    [Fact]
    public async Task Un_autre_poste_voit_et_reprend_la_vente_qui_passe_alors_en_cours_sur_les_autres_postes()
    {
        // Décisions du titulaire (2026-11-29) : toutes les ventes en attente se reprennent depuis n'importe quel poste ; reprise, elle
        // reste visible ailleurs, grisée « En cours sur … » (script 177), et n'est plus dans la liste du poste qui la tient
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire());
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 120, "{\"b\":2}");
        var vue = Assert.Single(await gerer.ListerAsync("Caisse 2"));
        Assert.Equal("Caisse 1", vue.Poste);
        Assert.False(vue.EnCours);
        Assert.Equal("{\"b\":2}", await gerer.ReprendreAsync(id, "Caisse 2"));
        var enCours = Assert.Single(await gerer.ListerAsync("Caisse 1"));
        Assert.Equal(("Caisse 2", true), (enCours.RepriseSur, enCours.EnCours));
        Assert.NotNull(enCours.RepriseDepuis);
        Assert.Empty(await gerer.ListerAsync("Caisse 2"));
        Assert.Empty(await gerer.ListerAsync(" caisse 2 "));
        // Déjà reprise : le poste d'origine ne la récupère pas une seconde fois
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.ReprendreAsync(id, "Caisse 1"));
        // Remise en attente depuis Caisse 2 : elle réapparaît partout, libre, rattachée à Caisse 2
        await gerer.MettreEnAttenteAsync("Caisse 2", 5, null, 1, 120, "{\"b\":2}", repriseDe: id);
        var remise = Assert.Single(await gerer.ListerAsync("Caisse 1"));
        Assert.Equal(("Caisse 2", false), (remise.Poste, remise.EnCours));
    }

    [Fact]
    public async Task Une_vente_en_attente_s_annule_depuis_n_importe_quel_poste_une_seule_fois()
    {
        // Décision du titulaire (2026-11-29) : × à côté de « Reprendre » sur toutes les ventes, avec confirmation
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire());
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 120, "{}");
        await gerer.SupprimerAsync(id, "Caisse 2", 5);
        Assert.Empty(await gerer.ListerAsync("Caisse 1"));
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.SupprimerAsync(id, "Caisse 1", 5));
    }

    [Fact]
    public async Task Panier_vide_poste_inconnu_ou_trop_de_ventes_refuses()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 0, 0, "{}"));
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.MettreEnAttenteAsync(" ", 5, null, 1, 0, "{}"));
        for (var i = 0; i < GererVentesEnAttente.MaxParPoste; i++) await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{}");
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{}"));
    }

    // ---- Script 176 : la reprise réserve la vente (décisions du titulaire du 2026-11-29) ----

    [Fact]
    public async Task Reprise_reservee_15_minutes_en_cours_partout_et_abandon_refuse_pendant_la_reprise()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{\"c\":3}");
        Assert.Equal("{\"c\":3}", await gerer.ReprendreAsync(id, "Caisse 2"));
        Assert.Equal(TimeSpan.FromMinutes(15), stock.DureeRecue);
        Assert.Equal(GererVentesEnAttente.DureeReservation, stock.DureeRecue);
        Assert.True(Assert.Single(await gerer.ListerAsync("Caisse 1")).EnCours);
        // La vente n'est pas supprimée : elle est tenue par Caisse 2 ; personne ne l'abandonne ni ne la reprend pendant ce temps
        Assert.Single(stock.Paniers);
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.SupprimerAsync(id, "Caisse 1", 5));
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.ReprendreAsync(id, "Caisse 3"));
        Assert.True(await gerer.ProlongerAsync(id, "Caisse 2"));
        Assert.False(await gerer.ProlongerAsync(id, "Caisse 3"));
    }

    [Fact]
    public async Task Vente_reprise_non_finalisee_revient_partout_avec_son_nom_d_origine_et_le_panier_modifie()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{\"c\":3}");
        await gerer.ReprendreAsync(id, "Caisse 2");
        // Remise en attente depuis Caisse 2 (bouton, sortie de la Caisse, changement d'utilisateur) : la même vente revient partout
        var remise = await gerer.MettreEnAttenteAsync("Caisse 2", 6, "Vente de 10:42", 2, 240, "{\"c\":4}", repriseDe: id);
        Assert.Equal(id, remise);
        var vue = Assert.Single(await gerer.ListerAsync("Caisse 3"));
        Assert.Equal(("Patient fictif", "Caisse 2"), (vue.Libelle, vue.Poste));
        Assert.Equal("{\"c\":4}", stock.Paniers.Single().Contenu);
    }

    [Fact]
    public async Task Poste_qui_ne_tient_plus_la_vente_la_remet_en_attente_comme_une_nouvelle_rien_n_est_perdu()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.ReprendreAsync(id, "Caisse 2");
        // Réservation passée (Caisse 2 muette) puis reprise par Caisse 3 : Caisse 2 ne la tient plus
        stock.Paniers.Single().Reservee = false;
        await gerer.ReprendreAsync(id, "Caisse 3");
        var nouvelle = await gerer.MettreEnAttenteAsync("Caisse 2", 6, "Vente de 10:42", 1, 120, "{\"x\":1}", repriseDe: id);
        Assert.NotEqual(id, nouvelle);
        Assert.Equal(2, stock.Paniers.Count);
    }

    [Fact]
    public async Task Vente_reprise_encaissee_ou_annulee_disparait_pour_de_bon()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.ReprendreAsync(id, "Caisse 2");
        Assert.False(await gerer.TerminerAsync(id, "Caisse 1"));   // seul le poste qui la tient la termine
        Assert.True(await gerer.TerminerAsync(id, "Caisse 2"));
        Assert.Empty(stock.Paniers);
        Assert.Empty(await gerer.ListerAsync("Caisse 1"));
    }

    [Fact]
    public async Task Les_annulations_sont_inscrites_au_journal_des_actions_avec_le_poste_et_le_montant_sans_le_nom_du_patient()
    {
        // Demande du titulaire (2026-11-29) : annulation par le × de la liste et par le retrait du dernier produit après reprise
        var journal = new JournalEspion();
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire(), journal: journal);
        var parListe = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.SupprimerAsync(parListe, "Caisse 2", 7);
        var parRetrait = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.ReprendreAsync(parRetrait, "Caisse 3");
        Assert.True(await gerer.TerminerAsync(parRetrait, "Caisse 3", annulee: true, utilisateurId: 8));
        // Encaissement : pas une annulation, rien au journal
        var encaissee = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.ReprendreAsync(encaissee, "Caisse 3");
        Assert.True(await gerer.TerminerAsync(encaissee, "Caisse 3"));

        Assert.Equal([GererVentesEnAttente.ActionAnnulee, GererVentesEnAttente.ActionAnnulee], journal.Actions);
        Assert.Equal(("Caisse 2", "liste"), ((string?)journal.Details[0]["poste"], (string?)journal.Details[0]["facon"]));
        Assert.Equal(("Caisse 3", "dernier_produit_retire"), ((string?)journal.Details[1]["poste"], (string?)journal.Details[1]["facon"]));
        Assert.DoesNotContain(journal.Details.SelectMany(d => d.Values), v => v is string s && s.Contains("Patient"));
        // Annulation sans employé connu : refusée (rien ne s'efface sans auteur)
        var sansAuteur = await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 120, "{}");
        await gerer.ReprendreAsync(sansAuteur, "Caisse 3");
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.TerminerAsync(sansAuteur, "Caisse 3", annulee: true));
    }

    // ---- Script 177, « Libérer » et flux des postes (décisions du titulaire du 2026-11-29) ----

    private sealed class HorlogeReglable : Pharma.Application.Commun.IHorloge
    {
        public DateTime MaintenantUtc { get; set; } = new(2026, 11, 29, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => DateOnly.FromDateTime(MaintenantUtc);
    }

    private sealed class SignauxEspion : ISignauxCaisse
    {
        public List<string> Recus { get; } = [];
        public void Signaler(string sorte) => Recus.Add(sorte);
    }

    [Fact]
    public async Task Liberer_refuse_tant_que_le_poste_qui_tient_la_vente_est_en_marche_puis_libere_et_journalise()
    {
        var horloge = new HorlogeReglable();
        var activite = new ActivitePostes(horloge);
        var diffuseur = new DiffuseurCaisse();
        var journal = new JournalEspion();
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock, journal: journal, enMarche: new PostesEnMarche(activite, diffuseur));
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, "Patient fictif", 1, 120, "{}");
        await gerer.ReprendreAsync(id, "Caisse 2");

        // Caisse 2 vue il y a 1 min : en marche, refus (elle est peut-être en train d'encaisser)
        activite.Noter("Caisse 2");
        horloge.MaintenantUtc += TimeSpan.FromMinutes(1);
        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => gerer.LibererAsync(id, "Caisse 1", 9));
        Assert.Contains("en marche", refus.Message);
        // Flux d'événements ouvert : en marche aussi, même sans requête récente
        horloge.MaintenantUtc += TimeSpan.FromMinutes(5);
        var flux = diffuseur.Abonner("Caisse 2")!;
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.LibererAsync(id, "Caisse 1", 9));
        diffuseur.Desabonner(flux);

        // Aucun signe depuis plus de 2 min, flux fermé : libérée, libre partout, inscrite au journal (sans le nom du patient)
        await gerer.LibererAsync(id, "Caisse 1", 9);
        Assert.False(Assert.Single(await gerer.ListerAsync("Caisse 3")).EnCours);
        Assert.Equal([GererVentesEnAttente.ActionLiberee], journal.Actions);
        Assert.Equal(("Caisse 1", "Caisse 2"), ((string?)journal.Details[0]["poste"], (string?)journal.Details[0]["poste_tenant"]));
        Assert.DoesNotContain(journal.Details.SelectMany(d => d.Values), v => v is string s && s.Contains("Patient"));
        // Plus en cours : rien à libérer
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.LibererAsync(id, "Caisse 1", 9));
    }

    [Fact]
    public async Task Liberer_sans_garde_fou_ou_sans_employe_est_refuse()
    {
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 120, "{}");
        await gerer.ReprendreAsync(id, "Caisse 2");
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.LibererAsync(id, "Caisse 1", 9));
        await Assert.ThrowsAsync<RegleMetierException>(() => gerer.LibererAsync(id, "Caisse 1", 0));
        Assert.True(stock.Paniers.Single().Reservee);
    }

    [Fact]
    public async Task Chaque_changement_de_la_liste_envoie_un_signal_sans_donnee_aux_postes()
    {
        var signaux = new SignauxEspion();
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire(), signaux: signaux);
        var a = await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 120, "{}");
        await gerer.ReprendreAsync(a, "Caisse 2");
        await gerer.ProlongerAsync(a, "Caisse 2");          // rien de visible ne change : pas de signal
        await gerer.MettreEnAttenteAsync("Caisse 2", 5, null, 1, 120, "{}", repriseDe: a);
        await gerer.ReprendreAsync(a, "Caisse 2");
        await gerer.TerminerAsync(a, "Caisse 2");
        var b = await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 120, "{}");
        await gerer.SupprimerAsync(b, "Caisse 1", 5);
        await gerer.ListerAsync("Caisse 1");                  // une lecture ne signale rien
        Assert.Equal(7, signaux.Recus.Count);
        Assert.All(signaux.Recus, s => Assert.Equal(SortesSignal.Attentes, s));
    }

    [Fact]
    public void Diffuseur_numerote_les_signaux_borne_les_abonnements_par_poste_et_ignore_une_sorte_inconnue()
    {
        var d = new DiffuseurCaisse();
        var premier = d.Abonner("Caisse 1")!;
        var second = d.Abonner("caisse 1")!;
        var troisieme = d.Abonner("Caisse 1")!;          // 3e du même poste : le plus ancien est fermé (reconnexion)
        Assert.Equal(2, d.Nombre);
        Assert.True(premier.Lecteur.Completion.IsCompleted);
        d.Signaler(SortesSignal.Attentes);
        d.Signaler("inconnue");
        d.Signaler(SortesSignal.Dispo);
        Assert.True(troisieme.Lecteur.TryRead(out var s1));
        Assert.True(troisieme.Lecteur.TryRead(out var s2));
        Assert.False(troisieme.Lecteur.TryRead(out _));
        Assert.Equal((SortesSignal.Attentes, 1L, SortesSignal.Dispo, 2L), (s1!.Sorte, s1.Version, s2!.Sorte, s2.Version));
        Assert.Equal(2, d.Version);
        Assert.True(second.Lecteur.TryRead(out _));
        Assert.True(d.EstAbonne(" CAISSE 1 "));
        d.Desabonner(second);
        d.Desabonner(troisieme);
        Assert.False(d.EstAbonne("Caisse 1"));
        Assert.Null(d.Abonner("  "));
        // Poste qui lit mal : seuls les plus récents sont gardés, jamais de blocage
        var lent = d.Abonner("Caisse 2")!;
        for (var i = 0; i < AbonnementCaisse.Capacite + 10; i++) d.Signaler(SortesSignal.Compteurs);
        var lus = 0;
        while (lent.Lecteur.TryRead(out _)) lus++;
        Assert.Equal(AbonnementCaisse.Capacite, lus);
    }

    [Fact]
    public async Task Guetteur_signale_seulement_ce_qui_a_change_depuis_son_dernier_passage()
    {
        var signaux = new SignauxEspion();
        var guetteur = new GuetteurSignaux(signaux);
        var stock = new AttenteEnMemoire();
        var gerer = new GererVentesEnAttente(stock);
        var id = await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 120, "{}");
        var compteurs = new Pharma.Application.Administration.CompteursBarre(0, 1, 2, 3, 4, false);
        Task<Pharma.Application.Administration.CompteursBarre> Lire(CancellationToken _) => Task.FromResult(compteurs);

        await guetteur.ExecuterAsync(stock, Lire);           // 1er passage : état noté, rien d'envoyé
        await guetteur.ExecuterAsync(stock, Lire);           // rien n'a changé
        Assert.Empty(signaux.Recus);

        // Reprise vue au passage suivant, puis réservation expirée (poste planté) : rien ne l'a signalée, le guetteur la voit
        await gerer.ReprendreAsync(id, "Caisse 2");
        await guetteur.ExecuterAsync(stock, Lire);
        stock.Paniers.Single().Reservee = false;
        await guetteur.ExecuterAsync(stock, Lire);
        Assert.Equal([SortesSignal.Attentes, SortesSignal.Attentes], signaux.Recus);

        // Produit redevenu disponible, puis traite échue : dispo, puis compteurs
        compteurs = compteurs with { ProduitsDisponibles = 2 };
        await guetteur.ExecuterAsync(stock, Lire);
        compteurs = compteurs with { TraitesAPayer = 5 };
        await guetteur.ExecuterAsync(stock, Lire);
        Assert.Equal([SortesSignal.Attentes, SortesSignal.Attentes, SortesSignal.Dispo, SortesSignal.Compteurs], signaux.Recus);

        // Plus d'abonné : état oublié, le passage suivant ne signale rien de périmé
        guetteur.Oublier();
        compteurs = compteurs with { VoletsChifa = 9 };
        await guetteur.ExecuterAsync(stock, Lire);
        Assert.Equal(4, signaux.Recus.Count);
    }

    [Fact]
    public async Task La_vente_reprise_remise_en_attente_ne_compte_pas_deux_fois_dans_la_borne_du_poste()
    {
        var gerer = new GererVentesEnAttente(new AttenteEnMemoire());
        var ids = new List<long>();
        for (var i = 0; i < GererVentesEnAttente.MaxParPoste; i++) ids.Add(await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{}"));
        await gerer.ReprendreAsync(ids[0], "Caisse 1");
        Assert.Equal(ids[0], await gerer.MettreEnAttenteAsync("Caisse 1", 5, null, 1, 0, "{\"y\":1}", repriseDe: ids[0]));
    }
}
